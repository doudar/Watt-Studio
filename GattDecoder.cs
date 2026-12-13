using System.Diagnostics;
using System.Text;
using static WattStudio.TelemetryMetrics;

namespace WattStudio;

// Shared decoder for native GATT and the same characteristics tunneled over DirCon.
sealed class GattDecoder(int wheelMm)
{
    readonly Revolutions revolutions = new(wheelMm);
    readonly Dictionary<Metric, (int priority, long time)> active = [];
    internal static readonly Dictionary<int, string> Identity = new()
    {
        [0x2a29] = "Manufacturer",
        [0x2a24] = "Model",
        [0x2a25] = "Serial number",
        [0x2a26] = "Firmware",
        [0x2a27] = "Hardware",
        [0x2a28] = "Software"
    };

    static readonly string[] bikeLocations = ["Other", "Top of shoe", "In shoe", "Hip", "Front wheel",
        "Left crank", "Right crank", "Left pedal", "Right pedal", "Front hub", "Rear dropout",
        "Chainstay", "Rear wheel", "Rear hub", "Chest", "Spider", "Chain ring"];
    static readonly string[] heartLocations = ["Other", "Chest", "Wrist", "Finger", "Hand", "Ear lobe", "Foot"];

    public TelemetryFrame Decode(Guid characteristic, byte[] bytes, int instance = 1)
    {
        string channel = characteristic.ToString() + (instance == 1 ? "" : $" #{instance}");
        var frame = new TelemetryFrame { Channel = channel, Raw = bytes };
        int id = Power.Code(characteristic);
        var fields = new Fields(bytes);
        try
        {
            switch (id)
            {
                case 0x2a63: Cycling(frame, ref fields, true); break;
                case 0x2a5b: Cycling(frame, ref fields, false); break;
                case 0x2a37: HeartRate(frame, ref fields); break;
                case 0x2a19:
                    int level = fields.U8();
                    if (level <= 100) frame.Values[instance == 1 ? Battery : new($"Battery {instance}", "%")] = level;
                    break;
                case 0x2ad2: IndoorBike(frame, ref fields); break;
                case 0x2ad1: Rower(frame, ref fields); break;
                case 0x2ad0: Climber(frame, ref fields, false); break;
                case 0x2acf: Climber(frame, ref fields, true); break;
                case 0x2ace: CrossTrainer(frame, ref fields); break;
                case 0x2acd: Treadmill(frame, ref fields); break;
                case 0x2a53: Running(frame, ref fields); break;
                case 0x2a67: LocationSpeed(frame, ref fields); break;
                case >= 0x2a6c and <= 0x2a7b: EnvironmentData(frame, ref fields, id); break;
                case 0x2a38:
                case 0x2a5d:
                    var sites = id == 0x2a38 ? heartLocations : bikeLocations;
                    int site = fields.U8();
                    frame.Details[id == 0x2a38 ? "Heart rate location" : "Sensor location"]
                        = site < sites.Length ? sites[site] : $"Location {site}";
                    break;
                default:
                    if (Identity.TryGetValue(id, out var key))
                        frame.Details[key] = Encoding.UTF8.GetString(bytes).TrimEnd('\0').Trim();
                    break;
            }
        }
        catch (InvalidDataException error)
        {
            // The mandatory CPS power prefix is independent of all extension
            // flags. Keep it even when a pedal truncates an optional block.
            bool keep = frame.Values.TryGetValue(Metric.Power, out double watts) && id == 0x2a63;
            frame.Values.Clear();
            if (keep) frame.Values[Metric.Power] = watts;
            frame.Position = null;
            frame.Details.Clear();
            frame.Details["Decode"] = error.Message + (keep ? " · kept watts only" : "");
        }
        SelectChannels(frame, id);
        return frame;
    }

    // Keep independent fields for secondary sources. A silent profile loses
    // priority after the same three seconds used by the live display.
    void SelectChannels(TelemetryFrame frame, int id)
    {
        foreach (var key in frame.Values.Keys.ToArray())
        {
            int priority;
            if (key == Metric.Power) priority = id == 0x2a63 ? 0 : 1;
            else if (key == Metric.Heart) priority = id == 0x2a37 ? 0 : 1;
            else if (key == Metric.Cadence) priority = id switch { 0x2a5b => 0, 0x2a63 => 1, _ => 2 };
            else if (key == Speed || key == Metric.Distance)
                priority = id switch { 0x2a63 => 4, 0x2a5b => 3, 0x2a53 => 2, 0x2a67 => 1, _ => 0 };
            else continue;
            long now = Stopwatch.GetTimestamp();
            if (active.TryGetValue(key, out var best) && best.priority < priority
                && Stopwatch.GetElapsedTime(best.time, now).TotalSeconds < 3)
            {
                var origin = id switch { 0x2a63 => "CPS", 0x2a5b => "CSC", 0x2a53 => "RSC", 0x2a67 => "GPS", _ => "FTMS" };
                frame.Values[new($"{origin} {key.Name}", key.Unit)] = frame.Values[key];
                frame.Values.Remove(key);
            }
            else active[key] = (priority, now);
        }
    }

    void Cycling(TelemetryFrame frame, ref Fields r, bool power)
    {
        // CSC shares the wheel / crank structure, except for flag positions
        // and the wheel timebase. CPS pedal balance is LEFT only with bit 1.
        int flags = power ? r.U16() : (r.U8() & 3) << 4;
        if (power) SetWatts(frame, Metric.Power, r.I16());
        if ((flags & 1) != 0) frame.Balance(r.U8() / 2.0, (flags & 2) != 0);
        if ((flags & 4) != 0) frame.Set((flags & 8) == 0 ? "Accumulated wheel torque" : "Accumulated crank torque", "N·m", r.U16() / 32.0);
        uint wheel = 0;
        int wheelTime = 0, crank = 0, crankTime = 0;
        if ((flags & 16) != 0)
        {
            wheel = r.U32();
            wheelTime = r.U16();
            frame.Set("Wheel revolutions", "rev", wheel);
        }
        if ((flags & 32) != 0)
        {
            crank = r.U16();
            crankTime = r.U16();
            frame.Set("Crank revolutions", "rev", crank);
        }
        if ((flags & 64) != 0)
        {
            frame.Set("Maximum force", "N", r.I16());
            frame.Set("Minimum force", "N", r.I16());
        }
        if ((flags & 128) != 0)
        {
            frame.Set("Maximum torque", "N·m", r.I16() / 32.0);
            frame.Set("Minimum torque", "N·m", r.I16() / 32.0);
        }
        if ((flags & 256) != 0)
        {
            int angles = r.U24();
            frame.Set("Maximum force angle", "°", angles & 4095);
            frame.Set("Minimum force angle", "°", angles >> 12);
        }
        if ((flags & 512) != 0) frame.Set("Top dead spot", "°", r.U16());
        if ((flags & 1024) != 0) frame.Set("Bottom dead spot", "°", r.U16());
        if ((flags & 2048) != 0) frame.Set("Accumulated energy", "kJ", r.U16());
        if ((flags & 4096) != 0) frame.Details["Offset compensation"] = "In progress";
        if ((flags & 16) != 0) revolutions.Update(frame, true, wheel, wheelTime, power ? 2048 : 1024, true);
        if ((flags & 32) != 0) revolutions.Update(frame, false, (uint)crank, crankTime, 1024);
    }

    static void HeartRate(TelemetryFrame frame, ref Fields r)
    {
        int flags = r.U8();
        int bpm = (flags & 1) == 0 ? r.U8() : r.U16();
        if (bpm is > 0 and < 65535) frame.Values[Metric.Heart] = bpm;
        if ((flags & 4) != 0) frame.Values[Contact] = (flags >> 1) & 1;
        if ((flags & 8) != 0) frame.Set("Energy expended", "kJ", r.U16());
        if ((flags & 16) == 0) return;
        if (r.Left == 0 || r.Left % 2 != 0) throw new InvalidDataException("Truncated RR interval");
        var rr = new double[r.Left / 2];
        for (int i = 0; i < rr.Length; ++i) rr[i] = r.U16() * 1000.0 / 1024;
        frame.Intervals(rr);
    }

    static void SetWatts(TelemetryFrame f, Metric m, int w)
    {
        // Some devices send signed extrema as unavailable. A real zero or
        // signed negative power is a valid measurement and must survive.
        if (w is not (short.MinValue or short.MaxValue)) f.Values[m] = w;
    }

    static void SpeedFields(TelemetryFrame f, ref Fields r, int flags)
    {
        if ((flags & 1) == 0 && r.U16() is int speed && speed != 65535) f.Values[Speed] = speed / 100.0;
        if ((flags & 2) != 0 && r.U16() is int avg && avg != 65535) f.Set("Average speed", "km/h", avg / 100.0);
    }

    static void IndoorBike(TelemetryFrame f, ref Fields r)
    {
        int flags = r.U16();
        SpeedFields(f, ref r, flags);
        if ((flags & 4) != 0 && r.U16() is int rpm && rpm != 65535) f.Values[Metric.Cadence] = rpm / 2.0;
        if ((flags & 8) != 0 && r.U16() is int avg && avg != 65535) f.Set("Average cadence", "rpm", avg / 2.0);
        if ((flags & 16) != 0) f.Values[Metric.Distance] = r.U24() / 1000.0;
        if ((flags & 32) != 0) Resistance(f, ref r, flags >> 6);
        if ((flags & 64) != 0) SetWatts(f, Metric.Power, r.I16());
        if ((flags & 128) != 0) SetWatts(f, new("Average power", "W"), r.I16());
        Training(f, ref r, flags >> 8);
    }

    static void Resistance(TelemetryFrame f, ref Fields r, int tailFlags)
    {
        // Some trainers use the original 16-bit FTMS resistance layout.
        // Count all advertised trailing fields before choosing a width.
        int after = 0;
        ReadOnlySpan<int> widths = [2, 2, 5, 1, 1, 2, 2];
        for (int bit = 0; bit < widths.Length; ++bit)
            if ((tailFlags & (1 << bit)) != 0) after += widths[bit];
        f.Set("Resistance level", "", r.Left - after == 1 ? r.U8() : r.I16());
    }

    static void Training(TelemetryFrame f, ref Fields r, int flags)
    {
        if ((flags & 1) != 0)
        {
            int total = r.U16(), hour = r.U16(), minute = r.U8();
            if (total != 65535) f.Set("Energy", "kcal", total);
            if (hour != 65535) f.Set("Energy per hour", "kcal/h", hour);
            if (minute != 255) f.Set("Energy per minute", "kcal/min", minute);
        }
        if ((flags & 2) != 0 && r.U8() is int bpm && bpm is > 0 and < 255) f.Values[Metric.Heart] = bpm;
        if ((flags & 4) != 0 && r.U8() is int met && met != 255) f.Set("Metabolic equivalent", "MET", met / 10.0);
        if ((flags & 8) != 0) f.Set("Elapsed time", "s", r.U16());
        if ((flags & 16) != 0) f.Set("Remaining time", "s", r.U16());
    }

    static void LocationSpeed(TelemetryFrame f, ref Fields r)
    {
        int flags = r.U16();
        if ((flags & 1) != 0) f.Values[Speed] = r.U16() * 0.036;
        if ((flags & 2) != 0) f.Values[Metric.Distance] = r.U24() / 10000.0;
        if ((flags & 4) != 0)
        {
            f.Position = Location.From(r.I32() * 1e-7, r.I32() * 1e-7, 0);
            f.Set("Position status", "", (flags >> 7) & 3);
        }
        if ((flags & 8) != 0) f.Values[Metric.Altitude] = r.I24() / 100.0;
        if ((flags & 16) != 0) f.Set("Heading", "°", r.U16() / 100.0);
        if ((flags & 32) != 0) f.Set("Rolling time", "s", r.U8());
        if ((flags & 64) != 0)
            f.Details["Sensor UTC"] = $"{r.U16():0000}-{r.U8():00}-{r.U8():00} {r.U8():00}:{r.U8():00}:{r.U8():00}";
    }

    static void EnvironmentData(TelemetryFrame f, ref Fields r, int id)
    {
        switch (id)
        {
            case 0x2a6c: f.Values[Metric.Altitude] = r.I24() / 100.0; break;
            case 0x2a6d: f.Set("Air pressure", "hPa", r.U32() / 1000.0); break;
            case 0x2a6e: f.Values[Temperature] = r.I16() / 100.0; break;
            case 0x2a6f: f.Set("Humidity", "%", r.U16() / 100.0); break;
            case 0x2a70: f.Set("True wind speed", "m/s", r.U16() / 100.0); break;
            case 0x2a71: f.Set("True wind direction", "°", r.U16() / 100.0); break;
            case 0x2a72: f.Set("Apparent wind speed", "m/s", r.U16() / 100.0); break;
            case 0x2a73: f.Set("Apparent wind direction", "°", r.U16() / 100.0); break;
            case 0x2a74: f.Set("Gust factor", "", r.U8() / 10.0); break;
            case 0x2a75: f.Set("Pollen concentration", "/m³", r.U24()); break;
            case 0x2a76: f.Set("UV index", "", r.U8()); break;
            case 0x2a77: f.Set("Irradiance", "W/m²", r.U16() / 10.0); break;
            case 0x2a78: f.Set("Rainfall", "mm", r.U16()); break;
            case 0x2a79: f.Set("Wind chill", "°C", (sbyte)r.U8()); break;
            case 0x2a7a: f.Set("Heat index", "°C", (sbyte)r.U8()); break;
            case 0x2a7b: f.Set("Dew point", "°C", (sbyte)r.U8()); break;
        }
    }

    static void Running(TelemetryFrame f, ref Fields r)
    {
        int flags = r.U8();
        f.Values[Speed] = r.U16() * 3.6 / 256;
        f.Values[Metric.Steps] = r.U8();
        if ((flags & 1) != 0) f.Set("Stride length", "m", r.U16() / 100.0);
        if ((flags & 2) != 0) f.Values[Metric.Distance] = r.U32() / 10000.0;
        f.Set("Running", "0/1", (flags >> 2) & 1);
    }

    static void Treadmill(TelemetryFrame f, ref Fields r)
    {
        int flags = r.U16();
        SpeedFields(f, ref r, flags);
        if ((flags & 4) != 0) f.Values[Metric.Distance] = r.U24() / 1000.0;
        if ((flags & 8) != 0)
        {
            f.Set("Incline", "%", r.I16() / 10.0);
            f.Set("Ramp angle", "°", r.I16() / 10.0);
        }
        if ((flags & 16) != 0)
        {
            f.Set("Ascent", "m", r.U16() / 10.0);
            f.Set("Descent", "m", r.U16() / 10.0);
        }
        // Older FTMS treadmills use a single byte in tenths of a minute/km.
        ReadOnlySpan<int> widths = [5, 1, 1, 2, 2, 4];
        int after = 0;
        for (int i = 0; i < widths.Length; i++) if ((flags & (128 << i)) != 0) after += widths[i];
        bool legacy = r.Left - after == ((flags >> 5) & 1) + ((flags >> 6) & 1);
        if ((flags & 32) != 0) f.Set("Pace", "s/km", legacy ? r.U8() * 6 : r.U16() * 2);
        if ((flags & 64) != 0) f.Set("Average pace", "s/km", legacy ? r.U8() * 6 : r.U16() * 2);
        Training(f, ref r, flags >> 7);
        if ((flags & 4096) != 0)
        {
            f.Set("Belt force", "N", r.I16());
            SetWatts(f, Metric.Running, r.I16());
        }
    }

    static void Rower(TelemetryFrame f, ref Fields r)
    {
        int flags = r.U16();
        if ((flags & 1) == 0)
        {
            f.Set("Stroke rate", "spm", r.U8() / 2.0);
            f.Set("Strokes", "", r.U16());
        }
        if ((flags & 2) != 0) f.Set("Average stroke rate", "spm", r.U8() / 2.0);
        if ((flags & 4) != 0) f.Values[Metric.Distance] = r.U24() / 1000.0;
        if ((flags & 8) != 0) f.Set("Pace", "s/500m", r.U16());
        if ((flags & 16) != 0) f.Set("Average pace", "s/500m", r.U16());
        if ((flags & 32) != 0) SetWatts(f, Metric.Power, r.I16());
        if ((flags & 64) != 0) SetWatts(f, new("Average power", "W"), r.I16());
        if ((flags & 128) != 0) Resistance(f, ref r, (flags >> 6) & ~3);
        Training(f, ref r, flags >> 8);
    }

    static void CrossTrainer(TelemetryFrame f, ref Fields r)
    {
        int flags = r.U24();
        SpeedFields(f, ref r, flags);
        if ((flags & 4) != 0) f.Values[Metric.Distance] = r.U24() / 1000.0;
        if ((flags & 8) != 0)
        {
            f.Set("Step rate", "spm", r.U16());
            f.Set("Average step rate", "spm", r.U16());
        }
        if ((flags & 16) != 0) f.Set("Strides", "", r.U16() / 10.0);
        if ((flags & 32) != 0)
        {
            f.Set("Ascent", "m", r.U16());
            f.Set("Descent", "m", r.U16());
        }
        if ((flags & 64) != 0)
        {
            f.Set("Incline", "%", r.I16() / 10.0);
            f.Set("Ramp angle", "°", r.I16() / 10.0);
        }
        if ((flags & 128) != 0) Resistance(f, ref r, flags >> 8);
        if ((flags & 256) != 0) SetWatts(f, Metric.Power, r.I16());
        if ((flags & 512) != 0) SetWatts(f, new("Average power", "W"), r.I16());
        Training(f, ref r, flags >> 10);
        f.Set("Reverse movement", "0/1", (flags >> 15) & 1);
    }

    static void Climber(TelemetryFrame f, ref Fields r, bool step)
    {
        int flags = r.U16();
        if ((flags & 1) == 0)
        {
            f.Set("Floors", "", r.U16());
            if (step) f.Set("Steps", "", r.U16());
        }
        if ((flags & 2) != 0) f.Set("Step rate", "spm", r.U16());
        if ((flags & 4) != 0) f.Set("Average step rate", "spm", r.U16());
        if ((flags & 8) != 0) f.Set("Ascent", "m", r.U16());
        if (!step && (flags & 16) != 0) f.Set("Strides", "", r.U16());
        Training(f, ref r, flags >> (step ? 4 : 5));
    }
}
