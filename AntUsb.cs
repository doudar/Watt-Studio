using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Buffers.Binary;

namespace WattStudio;

sealed partial class AntUsb : IDisposable
{
#if WINDOWS
    // libusb-win32 ships with the Garmin/Dynastream Windows ANT USB driver.
    public const string MissingDriver = "Garmin ANT+ driver missing. Install its x64 libusb0 driver.";
    const string Lib = "libusb0.dll";
    [DllImport(Lib)] static extern void usb_init();
    [DllImport(Lib)] static extern int usb_find_busses();
    [DllImport(Lib)] static extern int usb_find_devices();
    [DllImport(Lib)] static extern nint usb_get_busses();
    [DllImport(Lib)] static extern nint usb_open(nint dev);
    [DllImport(Lib)] static extern int usb_close(nint handle);
    [DllImport(Lib)] static extern int usb_claim_interface(nint handle, int index);
    [DllImport(Lib)] static extern int usb_release_interface(nint handle, int index);
    [DllImport(Lib)] static extern int usb_bulk_write(nint handle, int endpoint, byte[] data, int size, int timeout);
    [DllImport(Lib)] static extern int usb_bulk_read(nint handle, int endpoint, [Out] byte[] data, int size, int timeout);
    [DllImport(Lib)] static extern nint usb_strerror();
    static string Error => Marshal.PtrToStringAnsi(usb_strerror()) ?? "USB error";
#endif
    nint handle;
    bool claimed;
    readonly byte[] buffer = new byte[512];
    readonly AntFrames incoming = new();
    readonly Queue<(byte id, byte[] data)> frames = new();
    public string Model { get; private set; } = "";
#if WINDOWS
    public void Open()
    {
        usb_init();
        usb_find_busses();
        usb_find_devices();
        // Both lists begin with two pointers followed by a 512-byte path.
        int offset = 2 * IntPtr.Size + 512;
        for (nint bus = usb_get_busses(); bus != 0; bus = Marshal.ReadIntPtr(bus))
            for (nint dev = Marshal.ReadIntPtr(bus, offset); dev != 0; dev = Marshal.ReadIntPtr(dev))
            {
                int descriptor = offset + IntPtr.Size;
                if (Marshal.ReadInt16(dev, descriptor + 8) != 0x0fcf) continue;
                int product = Marshal.ReadInt16(dev, descriptor + 10);
                if (product is not (0x1008 or 0x1009)) continue;
                Model = product == 0x1008 ? "ANT USB Stick 2" : "ANT USB-m";
                handle = usb_open(dev);
                if (handle == 0) throw new IOException("ANT+ stick unavailable. Close other ANT+ apps. " + Error);
                if (usb_claim_interface(handle, 0) < 0)
                    throw new IOException("ANT+ interface busy. Close other ANT+ apps. " + Error);
                claimed = true;
                return;
            }
        throw new IOException("Plug in an ANT USB Stick 2 or USB-m with the Garmin driver.");
    }
    void Send(byte[] p, byte id)
    {
        if (usb_bulk_write(handle, 0x01, p, p.Length, 600) != p.Length) throw new IOException($"ANT+ USB write failed ({id:X2}). " + Error);
    }
    int Receive()
    {
        int n = usb_bulk_read(handle, 0x81, buffer, buffer.Length, 250);
        if (n < 0 && n != -116 && n != -110) throw new IOException($"ANT+ read failed ({n}). " + Error);
        return n;
    }
    void Release()
    {
        if (claimed) usb_release_interface(handle, 0);
        if (handle != 0) usb_close(handle);
    }
#endif
    void Write(byte id, params byte[] data) => Send(AntFrames.Packet(id, data), id);
    public (byte id, byte[] data)? Read()
    {
        if (frames.Count == 0)
        {
            int n = Receive();
            if (n > 0) incoming.Feed(buffer.AsSpan(0, n), (id, data) => frames.Enqueue((id, data)));
        }
        return frames.TryDequeue(out var f) ? f : null;
    }
    void Command(byte id, params byte[] bytes)
    {
        Write(id, bytes);
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 1800)
        {
            if (Read() is not (0x40, var data) || data.Length < 3 || data[1] != id) continue;
            if (data[2] != 0) throw new IOException($"Stick rejected ANT+ command {id:X2} ({data[2]:X2}).");
            return;
        }
        throw new IOException($"ANT+ stick timed out ({id:X2}). Close competing apps and reconnect it.");
    }
    public void Scan()
    {
        Write(0x4a, 0);
        Thread.Sleep(550);
        Command(0x46, 0, 0xb9, 0xa5, 0x21, 0xfb, 0xbd, 0x72, 0xc3, 0x45);
        Command(0x42, 0, 0, 0);
        Command(0x51, 0, 0, 0, 0, 0);
        Command(0x45, 0, 57);
        Command(0x66, 0, 1);
        Command(0x5b, 0, 1);
    }
    public void Dispose()
    {
        if (claimed)
        {
            try { Write(0x4c, 0); } catch (IOException) { }
        }
        Release();
        claimed = false;
        handle = 0;
    }
}

sealed class AntFrames
{
    readonly List<byte> bytes = [];
    public static byte[] Packet(byte id, byte[] data)
    {
        byte[] packet = [0xa4, (byte)data.Length, id, .. data, 0];
        for (int i = 0; i < packet.Length - 1; i++) packet[^1] ^= packet[i];
        return packet;
    }
    public void Feed(ReadOnlySpan<byte> input, Action<byte, byte[]> frame)
    {
        bytes.AddRange(input);
        while (bytes.Count >= 4)
        {
            if (bytes[0] != 0xa4 || bytes[1] > 64) { bytes.RemoveAt(0); continue; }
            int size = bytes[1] + 4;
            if (bytes.Count < size) return;
            byte sum = 0;
            for (int i = 0; i < size; i++) sum ^= bytes[i];
            if (sum != 0) { bytes.RemoveAt(0); continue; }
            frame(bytes[2], bytes.GetRange(3, size - 4).ToArray());
            bytes.RemoveRange(0, size);
        }
    }
}

readonly record struct AntReading(int Type, int Number, int? Watts)
{
    public static string Profile(int type) => type switch
    {
        11 => "Power",
        17 => "FE-C trainer",
        120 => "Heart rate",
        121 => "Speed & cadence",
        122 => "Cadence",
        123 => "Speed",
        _ => $"Type {type}"
    };
    public static AntReading? Decode(byte message, ReadOnlySpan<byte> body)
    {
        if (message is not (0x4e or 0x4f) || body.Length < 14 || (body[9] & 0x80) == 0) return null;
        int type = body[12] & 0x7f;
        if (type is not (11 or 17 or 120 or 121 or 122 or 123)) return null;
        int number = BinaryPrimitives.ReadUInt16LittleEndian(body[10..]);
        if (number == 0) return null;
        var page = body.Slice(1, 8);
        int? watts = null;
        if (type == 11 && page[0] == 16)
        {
            int w = BinaryPrimitives.ReadUInt16LittleEndian(page[6..]);
            if (w != 65535) watts = w;
        }
        if (type == 17 && page[0] == 25)
        {
            int w = BinaryPrimitives.ReadUInt16LittleEndian(page[5..]) & 4095;
            if (w != 4095) watts = w;
        }
        return new(type, number, watts);
    }
}
