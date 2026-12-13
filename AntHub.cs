using System.Buffers.Binary;
using System.Diagnostics;

namespace WattStudio;

// Each meter has independent rolling accumulators. A lost message changes
// the interval over which power is averaged, not the scale of the result.
sealed class AntDecoder
{
    readonly Dictionary<(int number, byte page), (byte count, int time, int torque, long at)> history = [];
    public AntReading? Decode(byte message, ReadOnlySpan<byte> body)
    {
        if (AntReading.Decode(message, body) is not AntReading value) return null;
        if (value.Type != 11 || body[1] is not (17 or 18)) return value;
        var key = (value.Number, body[1]);
        int period = BinaryPrimitives.ReadUInt16LittleEndian(body[5..]);
        int torque = BinaryPrimitives.ReadUInt16LittleEndian(body[7..]);
        long now = Stopwatch.GetTimestamp();
        bool known = history.TryGetValue(key, out var prev);
        if (known && prev.count == body[2]) return value;
        history[key] = (body[2], period, torque, now);
        if (!known || Stopwatch.GetElapsedTime(prev.at, now).TotalSeconds > 8) return value;
        int elapsed = (period - prev.time) & 65535;
        int change = (torque - prev.torque) & 65535;
        if (elapsed == 0) return value;
        double watts = 128 * Math.PI * change / elapsed;
        return watts > 6000 ? value : value with { Watts = (int)Math.Round(watts) };
    }
}

static class AntHub
{
    sealed record Listener(Action<AntReading, byte[]> OnData, Action<string, bool> OnStatus) : IDisposable
    {
        public void Dispose() { lock (gate) listeners.Remove(this); }
    }
    static readonly object gate = new();
    static readonly List<Listener> listeners = [];
    static Task? worker;
    static string status = "Opening ANT+ stick…";
    static bool ready;
    static bool closing;
    static Listener[] Active { get { lock (gate) return listeners.ToArray(); } }
    public static IDisposable Subscribe(Action<AntReading> data, Action<string, bool> report)
        => Subscribe((reading, _) => data(reading), report);

    static IDisposable Subscribe(Action<AntReading, byte[]> data, Action<string, bool> report)
    {
        var item = new Listener(data, report);
        lock (gate)
        {
            listeners.Add(item);
            report(status, ready);
            worker ??= Task.Run(Run);
        }
        return item;
    }
    static void State(string text, bool ok = false)
    {
        lock (gate)
        {
            status = text; ready = ok;
            foreach (var l in listeners) l.OnStatus(text, ok);
        }
    }
    static void Run()
    {
        while (true)
        {
            lock (gate)
            {
                if (closing || listeners.Count == 0) { worker = null; ready = false; status = "Opening ANT+ stick…"; return; }
            }
            try
            {
                using var usb = new AntUsb();
                usb.Open();
                usb.Scan();
                State(usb.Model + "   ·   Listening", true);
                var decoder = new AntDecoder();
                long used = Stopwatch.GetTimestamp();
                while (true)
                {
                    lock (gate)
                    {
                        if (closing) break;
                        if (listeners.Count > 0) used = Stopwatch.GetTimestamp();
                        else if (Stopwatch.GetElapsedTime(used).TotalMilliseconds > 800) break;
                    }
                    if (usb.Read() is not (var id, var packet)) continue;
                    if (decoder.Decode(id, packet) is AntReading reading)
                        foreach (var l in Active) l.OnData(reading, packet);
                }
            }
            catch (Exception e)
            {
                State(e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException
                    ? "Garmin ANT+ driver missing. Install its x64 libusb0 driver." : e.Message);
                for (int i = 0; i < 30; i++)
                {
                    lock (gate) { if (closing || listeners.Count == 0) break; }
                    Thread.Sleep(100);
                }
            }
        }
    }
    public static void Shutdown()
    {
        Task? running;
        lock (gate) { closing = true; running = worker; }
        running?.Wait(1200);
    }
    public static IDisposable Listen(Meter meter, Action<Meter, TelemetryFrame> receive, CancellationToken ct)
    {
        var decoder = new AntTelemetry(meter.Source.WheelMm);
        return Subscribe((reading, packet) =>
        {
            if (ct.IsCancellationRequested || reading.Number != meter.Source.AntId || reading.Type != meter.Source.AntType) return;
            meter.Connected = true;
            receive(meter, decoder.Decode(reading, packet[1..9]));
        }, (status, ready) =>
        {
            meter.Details = status;
            meter.Status = ready ? "Waiting for data" : "Stick unavailable";
            if (!ready)
            {
                meter.Connected = false;
                decoder = new AntTelemetry(meter.Source.WheelMm);
            }
        });
    }
}
