#if BROWSER
using System.Buffers.Binary;
using System.Runtime.InteropServices.JavaScript;

namespace WattStudio;

// The shared recorder needs the user-facing identity only. Web Bluetooth's
// origin-specific device token stays in memory and is never put in the ZIP.
sealed record Source(string Name, string Key)
{
    public string Kind => "BLE";
    public string Label => $"{Name} [BLE]";
}

static class Power
{
    static readonly byte[] baseUuid = new Guid("00000000-0000-1000-8000-00805f9b34fb").ToByteArray();
    public static int Code(Guid uuid)
    {
        Span<byte> bytes = stackalloc byte[16];
        uuid.TryWriteBytes(bytes);
        return bytes[2..].SequenceEqual(baseUuid.AsSpan(2)) ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : -1;
    }
}

static partial class WebBluetooth
{
    [JSImport("globalThis.wattBle.problem")] internal static partial string Problem();
    [JSImport("globalThis.wattBle.notice")] internal static partial string Notice();
    [JSImport("globalThis.wattBle.watchAdapter")] internal static partial void WatchAdapter();
    [JSImport("globalThis.wattBle.choose")] internal static partial void Choose(bool all);
    [JSImport("globalThis.wattBle.drain")] internal static partial string Drain();
    [JSImport("globalThis.wattBle.retry")] internal static partial void Retry(string id);
    [JSImport("globalThis.wattBle.remove")] internal static partial void Remove(string id);
    [JSImport("globalThis.wattBle.setRecording")] internal static partial void Recording(bool active);
    [JSImport("globalThis.wattBle.reset")] internal static partial void Reset();
}
#endif
