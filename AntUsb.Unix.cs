#if !WINDOWS
using System.Runtime.InteropServices;

namespace WattStudio;

sealed partial class AntUsb
{
    public static string MissingDriver => OperatingSystem.IsMacOS()
        ? "ANT+ needs libusb. Install libusb with Homebrew."
        : "ANT+ needs the system libusb-1.0 runtime.";
    const string Usb = "libusb-1.0.so.0";
    nint context;

    static AntUsb()
    {
        if (!OperatingSystem.IsMacOS()) return;
        NativeLibrary.SetDllImportResolver(typeof(AntUsb).Assembly, (name, _, _) =>
        {
            if (name != Usb) return 0;
            foreach (string dir in new[] { "/opt/homebrew/lib", "/usr/local/lib", "/opt/local/lib" })
                if (NativeLibrary.TryLoad(Path.Combine(dir, "libusb-1.0.0.dylib"), out var lib)) return lib;
            throw new DllNotFoundException(MissingDriver);
        });
    }

    [DllImport(Usb)] static extern int libusb_init(out nint context);
    [DllImport(Usb)] static extern void libusb_exit(nint context);
    [DllImport(Usb)] static extern nint libusb_get_device_list(nint context, out nint devices);
    [DllImport(Usb)] static extern void libusb_free_device_list(nint devices, int unref);
    [DllImport(Usb)] static extern int libusb_get_device_descriptor(nint device, [Out] byte[] descriptor);
    [DllImport(Usb)] static extern int libusb_open(nint device, out nint handle);
    [DllImport(Usb)] static extern void libusb_close(nint handle);
    [DllImport(Usb)] static extern int libusb_claim_interface(nint handle, int number);
    [DllImport(Usb)] static extern int libusb_release_interface(nint handle, int number);
    [DllImport(Usb)] static extern int libusb_bulk_transfer(nint handle, byte endpoint, [In, Out] byte[] data,
        int length, out int transferred, int timeout);

    static IOException Failure(string action, int code) => new(code switch
    {
        -3 => "ANT+ USB access denied. Check permissions for the Garmin stick.",
        -4 => "ANT+ stick disconnected.",
        -6 => "ANT+ stick busy. Close other ANT+ apps.",
        _ => $"ANT+ {action} failed (libusb {code})."
    });

    public void Open()
    {
        int result = libusb_init(out var initialized);
        if (result != 0) throw Failure("startup", result);
        context = initialized;
        var count = libusb_get_device_list(context, out var list);
        if (count < 0) throw Failure("enumeration", (int)count);
        try
        {
            byte[] descriptor = new byte[18];
            for (int i = 0; i < count; i++)
            {
                nint device = Marshal.ReadIntPtr(list, i * IntPtr.Size);
                if (libusb_get_device_descriptor(device, descriptor) != 0 || BitConverter.ToUInt16(descriptor, 8) != 0x0fcf) continue;
                int product = BitConverter.ToUInt16(descriptor, 10);
                if (product is not (0x1008 or 0x1009)) continue;
                Model = product == 0x1008 ? "ANT USB Stick 2" : "ANT USB-m";
                result = libusb_open(device, out var opened);
                if (result != 0) throw Failure("open", result);
                handle = opened;
                result = libusb_claim_interface(handle, 0);
                if (result != 0) throw Failure("claim", result);
                claimed = true;
                return;
            }
            throw new IOException("Plug in an ANT USB Stick 2 or USB-m.");
        }
        finally { libusb_free_device_list(list, 1); }
    }

    void Send(byte[] packet, byte id)
    {
        int rc = libusb_bulk_transfer(handle, 0x01, packet, packet.Length, out int n, 600);
        if (rc != 0 || n != packet.Length) throw Failure($"write {id:X2}", rc);
    }

    int Receive()
    {
        int rc = libusb_bulk_transfer(handle, 0x81, buffer, buffer.Length, out int n, 250);
        // Timeouts can include the first fragment of a valid frame.
        if (rc != 0 && rc != -7) throw Failure("read", rc);
        return n;
    }

    void Release()
    {
        if (claimed) libusb_release_interface(handle, 0);
        if (handle != 0) libusb_close(handle);
        if (context != 0) libusb_exit(context);
        context = 0;
    }
}
#endif
