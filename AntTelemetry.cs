using System.Buffers.Binary;
using static WattStudio.TelemetryMetrics;

namespace WattStudio;

// A decoder belongs to one selected ANT+ source, not the shared USB scan.
// Each raw payload is an eight-byte broadcast page without the USB envelope.
sealed class AntTelemetry(int wheelMm)
{
    readonly Revolutions events = new(wheelMm);
    int beat = -1, lastBeat;
    int elapsed = -1, distance = -1;

    public TelemetryFrame Decode(AntReading reading, byte[] data)
    {
        int type = reading.Type, page = data[0];
        var frame = new TelemetryFrame
        {
            Channel = type is 11 or 17 ? $"ANT+ {type} · page {page}" : $"ANT+ {type}",
            Raw = data
        };
        if (reading.Watts is int w) frame.Values[Metric.Power] = w;
        if (type is 11 or 17 && page is 80 or 81 or 82) Common(frame, data);
        else switch (type)
            {
                case 11: Bike(frame, data); break;
                case 17: Trainer(frame, data); break;
                case 120: Heart(frame, data); break;
                case 121: // Combined speed and cadence has no page number.
                    events.Update(frame, false, U16(data, 2), U16(data, 0), 1024);
                    events.Update(frame, true, U16(data, 6), U16(data, 4), 1024);
                    break;
                case 122:
                case 123:
                    events.Update(frame, type == 123, U16(data, 6), U16(data, 4), 1024);
                    break;
            }
        return frame;
    }

    static ushort U16(byte[] data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset));

    static void Bike(TelemetryFrame f, byte[] p)
    {
        if (p[0] is 16 or 17 or 18 && p[3] != 255) f.Values[Metric.Cadence] = p[3];
        switch (p[0])
        {
            case 16:
                if (p[2] != 255) f.Balance(p[2] & 127, (p[2] & 128) != 0, right: true);
                break;
            case 17:
            case 18:
                string location = p[0] == 17 ? "wheel" : "crank";
                f.Set($"Accumulated {location} torque", "N·m", U16(p, 6) / 32.0);
                if (f.Values.ContainsKey(Metric.Power)) f.Details["Torque power"] = $"Derived from accumulated {location} torque and period";
                break;
            case 19:
                if (p[2] <= 200) f.Set("Left torque effectiveness", "%", p[2] / 2.0);
                if (p[3] <= 200) f.Set("Right torque effectiveness", "%", p[3] / 2.0);
                if (p[4] <= 200) f.Set(p[5] == 254 ? "Pedal smoothness" : "Left pedal smoothness", "%", p[4] / 2.0);
                if (p[5] <= 200) f.Set("Right pedal smoothness", "%", p[5] / 2.0);
                break;
        }
    }

    void Heart(TelemetryFrame f, byte[] p)
    {
        if (p[7] is > 0 and < 255) f.Values[Metric.Heart] = p[7];
        int stamp = U16(p, 4);
        // Repeated broadcasts of the same beat are common. Skipped beats
        // cannot supply a single RR interval.
        if (beat >= 0 && ((p[6] - beat) & 255) == 1)
        {
            int ticks = (stamp - lastBeat) & 65535;
            if (ticks > 0) f.Intervals([ticks * 1000.0 / 1024]);
        }
        beat = p[6];
        lastBeat = stamp;
        if ((p[0] & 127) == 7)
        {
            if (p[1] <= 100) f.Values[Battery] = p[1];
            Voltage(f, p[2], p[3]);
        }
    }

    static int Unwrap(int previous, byte next) => previous < 0 ? next : previous + ((next - previous) & 255);

    void Trainer(TelemetryFrame f, byte[] p)
    {
        switch (p[0])
        {
            case 16:
                int speed = U16(p, 4);
                if (speed != 65535)
                {
                    f.Values[Speed] = speed * 0.0036;
                    f.Details["Trainer speed"] = (p[7] & 8) != 0 ? "Virtual" : "Wheel";
                }
                if (p[6] is > 0 and < 255) f.Values[Metric.Heart] = p[6];
                if ((p[7] & 4) != 0)
                {
                    distance = Unwrap(distance, p[3]);
                    f.Values[Metric.Distance] = distance / 1000.0;
                }
                elapsed = Unwrap(elapsed, p[2]);
                f.Set("Elapsed time", "s", elapsed / 4.0);
                break;
            case 17:
                short incline = BinaryPrimitives.ReadInt16LittleEndian(p.AsSpan(4));
                if (incline != 32767) f.Set("Incline", "%", incline / 100.0);
                if (p[6] <= 200) f.Set("Resistance", "%", p[6] / 2.0);
                break;
            case 25:
                if (p[2] != 255) f.Values[Metric.Cadence] = p[2];
                f.Set("Trainer status", "", p[6] >> 4);
                break;
        }
    }

    static void Common(TelemetryFrame f, byte[] p)
    {
        switch (p[0])
        {
            case 80:
                f.Details["Hardware"] = p[3].ToString();
                f.Details["Manufacturer ID"] = U16(p, 4).ToString();
                f.Details["Model"] = U16(p, 6).ToString();
                break;
            case 81:
                f.Details["Software"] = p[3].ToString();
                uint serial = BinaryPrimitives.ReadUInt32LittleEndian(p.AsSpan(4));
                if (serial != uint.MaxValue) f.Details["Serial number"] = serial.ToString();
                break;
            case 82:
                Voltage(f, p[6], p[7]);
                break;
        }
    }

    static void Voltage(TelemetryFrame f, int fraction, int descriptor)
    {
        if ((descriptor & 15) != 15) f.Set("Battery voltage", "V", (descriptor & 15) + fraction / 256.0);
        int status = (descriptor >> 4) & 7;
        if (status is >= 1 and <= 5) f.Set("Battery status", "", status);
    }
}
