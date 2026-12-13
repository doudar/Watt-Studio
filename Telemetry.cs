using System.Buffers.Binary;
using System.Diagnostics;
using static WattStudio.TelemetryMetrics;

namespace WattStudio;

// One device message. Missing scalars are absent, including unknown or invalid
// values. Keep the source bytes for inspecting vendor formats and parser errors.
sealed class TelemetryFrame
{
    public Dictionary<Metric, double> Values { get; init; } = [];
    public Location? Position { get; set; }
    public Dictionary<string, string> Details { get; init; } = [];
    public string Channel { get; init; } = "";
    public byte[] Raw { get; init; } = [];
    public double[] RrMilliseconds { get; set; } = [];

    public void Set(string name, string unit, double value) => Values[new(name, unit)] = value;
    public void Balance(double percent, bool referenced, bool right = false)
    {
        if (percent is < 0 or > 100) return;
        if (!referenced)
        {
            Set("Pedal balance (side unknown)", "%", percent);
            return;
        }
        double left = right ? 100 - percent : percent;
        Values[LeftBalance] = left;
        Values[RightBalance] = 100 - left;
        if (!Values.TryGetValue(Metric.Power, out double watts)) return;
        Values[LeftPower] = watts * left / 100;
        Values[RightPower] = watts - Values[LeftPower];
        Details["Side power"] = $"Derived from total power and reported {(right ? "right" : "left")} balance";
    }

    public void Intervals(double[] ms)
    {
        RrMilliseconds = ms;
        if (ms.Length > 0) Values[RR] = ms.Average();
    }
}

static class TelemetryMetrics
{
    public static readonly Metric Speed = new("Speed", "km/h"), Battery = new("Battery", "%"),
        LeftPower = new("Left power", "W"), RightPower = new("Right power", "W"),
        LeftBalance = new("Left balance", "%"), RightBalance = new("Right balance", "%"),
        Temperature = new("Temperature", "°C"), RR = new("RR interval", "ms"),
        Contact = new("Heart rate contact", "0/1");
}

// Event clocks are 16-bit and the counter may wrap in the same packet.
// Keep independent baselines for wheel and crank on every measurement channel.
sealed class Revolutions(int wheelMm)
{
    readonly Dictionary<(string channel, bool wheel), (uint count, int tick, long stamp, double distance)> events = [];

    public void Update(TelemetryFrame frame, bool wheel, uint count, int tick, int hz, bool wide = false)
    {
        var key = (frame.Channel, wheel);
        long now = Stopwatch.GetTimestamp();
        bool known = events.TryGetValue(key, out var previous);
        if (known && previous.count == count && previous.tick == tick) return;
        double distance = previous.distance;
        events[key] = (count, tick, now, distance);
        if (!known || Stopwatch.GetElapsedTime(previous.stamp, now).TotalSeconds >= 65536.0 / hz) return;
        int elapsed = (tick - previous.tick) & 65535;
        uint change = unchecked(count - previous.count) & (wide ? uint.MaxValue : 65535u);
        if (elapsed == 0 || change == 0) return;
        double rpm = (double)change * hz * 60 / elapsed;
        if (wheel)
        {
            if (rpm > 3000) return; // Reset, backwards movement or impossible count delta.
            frame.Set("Wheel rate", "rpm", rpm);
            if (wheelMm is < 500 or > 4000) return;
            distance += change * (double)wheelMm / 1e6;
            events[key] = (count, tick, now, distance);
            frame.Values[Speed] = rpm * wheelMm * 60 / 1e6;
            frame.Values[Metric.Distance] = distance;
            frame.Details["Wheel estimates"] = $"Speed and distance from {wheelMm} mm circumference since connection";
        }
        else if (rpm <= 350) frame.Values[Metric.Cadence] = rpm;
    }
}

// Little-endian GATT fields. Truncated reads abort the decoder without shifting
// into the wrong field. Raw bytes remain available for inspection.
ref struct Fields(ReadOnlySpan<byte> bytes)
{
    ReadOnlySpan<byte> remaining = bytes;
    public int Left => remaining.Length;
    ReadOnlySpan<byte> Take(int n)
    {
        if (Left < n) throw new InvalidDataException("Truncated measurement");
        var part = remaining[..n];
        remaining = remaining[n..];
        return part;
    }
    public int U8() => Take(1)[0];
    public int U16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
    public int I16() => BinaryPrimitives.ReadInt16LittleEndian(Take(2));
    public int U24() => U16() | U8() << 16;
    public int I24() => (U24() << 8) >> 8;
    public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
    public int I32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
}
