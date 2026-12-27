using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace WattStudio;

sealed class Recorder : IDisposable
{
    readonly object gate = new();
    readonly Queue<(int index, double time, TelemetryFrame frame)> pending = new();
    readonly Dictionary<Column, (double sum, int count)> bucket = [];
    readonly Dictionary<Column, int> ids = [];
    readonly List<Column> added = [];
    readonly List<Note> notes = [];
    long epoch;
    Meter[] channels = [];
    BleTracker[] diagnostics = [];
    double? stoppedAt;
    public string? DiagnosticsError { get; private set; }
    StreamWriter? aligned, raw, telemetry, packets;
    public Ride Data { get; private set; } = new([], DateTimeOffset.Now);
    public string? PathName { get; private set; }
    public bool Saving => aligned != null;
    public double Seconds => Stopwatch.GetElapsedTime(epoch).TotalSeconds;

    public void Begin(Meter[] meters, string? folder = null, int history = 0)
    {
        var start = DateTimeOffset.Now.AddSeconds(-history);
        var names = meters.Select(m => m.Source.Label).ToArray();
        for (int i = 0; i < names.Length; i++)
            if (meters.Count(other => other.Source.Label == names[i]) > 1)
                names[i] = $"{meters[i].Source.Name} · {meters[i].Source.Key} [{meters[i].Source.Kind}]";
        var ride = new Ride(names, start);
        ride.InheritColors(Data);
        string? file = null;
        if (folder != null)
        {
            Directory.CreateDirectory(Path.Combine(folder, "Raw"));
            Directory.CreateDirectory(Path.Combine(folder, "Telemetry"));
            string name = (meters[0].Source.Kind == "Demo" ? "Demo " : "Ride ") + start.ToString("yyyy-MM-dd HH-mm-ss-fff") + ".csv";
            file = Path.Combine(folder, name);
            try
            {
                aligned = Writer(file);
                raw = Writer(Path.Combine(folder, "Raw", name));
                telemetry = Writer(Ride.Sidecar(file));
                packets = Writer(Path.Combine(folder, "Raw", "Packets " + name));
                aligned.WriteLine(ride.Header);
                raw.WriteLine("UTC,Elapsed_ms,Meter_number,Watts");
                telemetry.WriteLine(JsonSerializer.Serialize(new SessionHeader(Ride.Stamp(start), meters.Length)));
                packets.WriteLine("UTC,Elapsed_ms,Sensor_number,Channel,Hex,RR_ms_in_order");
                FlushFiles();
            }
            catch { Dispose(); throw; }
        }
        lock (gate)
        {
            channels = meters;
            stoppedAt = null;
            DiagnosticsError = null;
            diagnostics = meters.Select((m, i) => m.Source.Kind == "BLE" ? new BleTracker(i, m) : null)
                .OfType<BleTracker>().ToArray();
            pending.Clear();
            bucket.Clear(); ids.Clear(); added.Clear(); notes.Clear();
            epoch = Stopwatch.GetTimestamp() - history * Stopwatch.Frequency;
            PathName = file;
            Data = ride;
            for (int i = 0; i < meters.Length; ++i)
            {
                var meter = meters[i];
                var init = new TelemetryFrame { Details = meter.Metadata() };
                // Battery may only be read at connection, before the user presses Record.
                if (meter.Source.Kind != "Demo")
                {
                    foreach (var (m, reading) in meter.Latest)
                    {
                        if (m.Unit != "%" || !m.Name.StartsWith("Battery", StringComparison.Ordinal)) continue;
                        init.Values[m] = reading.Value;
                        init.Details["Initial " + m.Name] = $"Last read {reading.Age:0} s before session start";
                    }
                }
                if (init.Details.Count > 0) pending.Enqueue((i, 0, init));
            }
        }
    }
    static StreamWriter Writer(string path) => new(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(true));
    public void Receive(Meter meter, int watts) => Receive(meter, new TelemetryFrame { Values = { [Metric.Power] = watts } });
    public void Receive(Meter meter, TelemetryFrame frame) => ReceiveAt(meter, frame, 0);
    long Arrival(double ageMilliseconds, long? drainedAt) => Math.Max(epoch, (drainedAt ?? Stopwatch.GetTimestamp())
        - (long)(ageMilliseconds * Stopwatch.Frequency / 1000));
    internal void Link(Meter meter, BleLink state, double ageMilliseconds = 0, long? drainedAt = null)
    {
        lock (gate)
        {
            int i = Array.IndexOf(channels, meter);
            if (i < 0) return;
            double time = Stopwatch.GetElapsedTime(epoch, Arrival(ageMilliseconds, drainedAt)).TotalSeconds;
            foreach (var tracker in diagnostics) tracker.Link(i, state, time);
        }
    }
    internal BleReport Diagnostics(int index)
    {
        lock (gate) return diagnostics.First(t => t.SensorIndex == index).Report(Data.Start, stoppedAt ?? Seconds, stoppedAt.HasValue);
    }
    // Web Bluetooth callbacks can precede the UI's next drain by several seconds
    // on a throttled tab. Preserve the relative packet time for aligned and raw logs.
    internal void ReceiveAt(Meter meter, TelemetryFrame frame, double ageMilliseconds, long? drainedAt = null)
    {
        lock (gate)
        {
            if (frame.Position is Location fix)
            {
                frame.Values[Ride.Latitude] = fix.Lat;
                frame.Values[Ride.Longitude] = fix.Lon;
            }
            long stamp = Arrival(ageMilliseconds, drainedAt);
            meter.Update(frame, stamp);
            int i = Array.IndexOf(channels, meter);
            if (i < 0) return;
            double time = Stopwatch.GetElapsedTime(epoch, stamp).TotalSeconds;
            foreach (var tracker in diagnostics) tracker.Receive(i, meter.Source.Kind, frame, time);
            pending.Enqueue((i, time, frame));
        }
    }
    public void Simulate(int sec)
    {
        double target = (sec % 180) switch { < 30 => 135, < 70 => 227, < 90 => 155, < 126 => 270, < 140 => 184, < 153 => 355, _ => 110 };
        double baseW = target + Math.Sin(sec * .29) * 8 + Math.Sin(sec * .086) * 12 + Math.Sin(sec * 1.86) * 5;
        for (int i = 0; i < channels.Length; i++)
        {
            int w = (int)Math.Round(baseW * (1 + (i == 0 ? 0 : i == 1 ? .034 : -.04)) + Math.Cos(sec * 2.4 + i) * 4);
            var f = new TelemetryFrame { Channel = "Demo" };
            f.Values[Metric.Power] = w;
            f.Values[Metric.Cadence] = Math.Round(82 + 7 * Math.Sin(sec / 24d) + i * .4);
            if (i == 0)
            {
                double left = 49 + 1.5 * Math.Sin(sec * .08);
                f.Values[TelemetryMetrics.LeftBalance] = left;
                f.Values[TelemetryMetrics.RightBalance] = 100 - left;
                f.Values[TelemetryMetrics.LeftPower] = w * left / 100;
                f.Values[TelemetryMetrics.RightPower] = w * (1 - left / 100);
                f.Details["Side power"] = "Derived from total watts and simulated left balance";
                if (sec % 60 == 0) f.Values[TelemetryMetrics.Battery] = 86;
            }
            if (i == 1)
            {
                f.Values[Metric.Heart] = Math.Round(112 + 32 * Math.Sin(sec / 95d) + Math.Sin(sec * .15) * 2);
                f.Values[TelemetryMetrics.Speed] = 30 + 5 * Math.Sin(sec * .05);
                f.Values[Metric.Altitude] = 120 + 40 * Math.Sin(sec * .031);
                f.Values[Metric.Distance] = .008 * sec + .02 * (1 - Math.Cos(sec * .05));
            }
            channels[i].Update(f, epoch + sec * Stopwatch.Frequency);
            pending.Enqueue((i, sec + .001, f));
        }
    }
    public void Flush(bool finish = false)
    {
        (int index, double time, TelemetryFrame frame)[] samples;
        int end;
        lock (gate)
        {
            if (finish) stoppedAt ??= Seconds;
            end = (int)(stoppedAt ?? Seconds);
            samples = pending.ToArray();
            pending.Clear();
            if (finish) channels = [];
        }
        foreach (var (i, t, f) in samples)
        {
            while (Data.Rows.Count < (int)t) Commit();
            foreach (var (key, value) in f.Details)
                if (Data.Note(i, key, value)) notes.Add(new(i, key, value));
            foreach (var (m, value) in f.Values)
            {
                if (!double.IsFinite(value)) continue;
                var c = new Column(i, m);
                if (!Data.Has(i, m))
                {
                    Data.Mark(i, m);
                    if (m != Metric.Power) { ids[c] = ids.Count; added.Add(c); }
                }
                var old = bucket.GetValueOrDefault(c);
                if (m == Metric.Distance || m == Ride.Latitude || m == Ride.Longitude || m == TelemetryMetrics.Battery)
                    bucket[c] = (value, 1);
                else if (m == TelemetryMetrics.RR && f.RrMilliseconds.Length > 0)
                    bucket[c] = (old.sum + f.RrMilliseconds.Sum(), old.count + f.RrMilliseconds.Length);
                else bucket[c] = (old.sum + value, old.count + 1);
                if (m == Metric.Power) raw?.WriteLine(FormattableString.Invariant($"{Ride.Stamp(Data.Start.AddSeconds(t))},{(long)(t * 1000)},{i + 1},{value}"));
            }
            if (packets != null && (f.Raw.Length > 0 || f.RrMilliseconds.Length > 0))
            {
                string rr = string.Join(" ", f.RrMilliseconds.Select(x => x.ToString("R", CultureInfo.InvariantCulture)));
                packets.WriteLine($"{Ride.Stamp(Data.Start.AddSeconds(t))},{(long)(t * 1000)},{i + 1},{Ride.Field(f.Channel)},{Convert.ToHexString(f.Raw)},{rr}");
            }
        }
        while (Data.Rows.Count < end) Commit();
        if (finish && (bucket.Count != 0 || notes.Count != 0)) Commit();
        FlushFiles();
        if (finish)
        {
            Dispose();
            if (diagnostics.Length > 0 && PathName != null) SaveDiagnostics(PathName);
        }
    }
    void SaveDiagnostics(string path)
    {
        // Never turn an optional report failure into a failed ride save.
        try
        {
            string folder = Path.Combine(Path.GetDirectoryName(path) ?? "", "Diagnostics");
            Directory.CreateDirectory(folder);
            using var output = Writer(Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + ".txt"));
            foreach (var tracker in diagnostics) output.WriteLine(Diagnostics(tracker.SensorIndex).Text());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticsError = ex.Message;
        }
    }
    void Commit()
    {
        int s = Data.Rows.Count;
        Data.Append();
        Dictionary<int, double> extra = [];
        foreach (var (c, b) in bucket)
        {
            var v = b.sum / b.count;
            Data.For(c.Field).Rows[s][c.Sensor] = v;
            if (c.Field != Metric.Power) extra[ids[c]] = v;
        }
        if (extra.Count != 0 || notes.Count != 0)
            telemetry?.WriteLine(JsonSerializer.Serialize(new SessionRow(s, added.Count > 0 ? added : null, extra, notes.Count > 0 ? notes : null)));
        bucket.Clear(); added.Clear(); notes.Clear();
        aligned?.WriteLine(Data.Line(s));
    }
    void FlushFiles() { raw?.Flush(); packets?.Flush(); telemetry?.Flush(); aligned?.Flush(); }
    public void Pause()
    {
        lock (gate) { stoppedAt ??= Seconds; channels = []; pending.Clear(); }
    }
    public void Dispose()
    {
        using var a = aligned;
        using var r = raw;
        using var t = telemetry;
        using var p = packets;
        aligned = raw = telemetry = packets = null;
    }
}
