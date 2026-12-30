global using System.Globalization;
using Microsoft.VisualBasic.FileIO;
using System.Diagnostics;
using System.Text;

namespace WattStudio;

readonly record struct Reading(double Value, long At, long Count, long First, double MaxGap)
{
    public double Age => Stopwatch.GetElapsedTime(At).TotalSeconds;
    public double Hz => At > First ? (Count - 1) / Stopwatch.GetElapsedTime(First, At).TotalSeconds : 0;
    public bool Fresh => Age < 3;
}

sealed class Meter(Source source) : IDisposable
{
    public Source Source { get; } = source;
    readonly CancellationTokenSource stop = new();
    public volatile string Status = "Connecting…";
    public volatile string Details = "";
    public volatile bool Connected;
    public long LastAt;
    public volatile int LastWatts;
#if !BROWSER
    IDisposable? ant;
#endif
    readonly object sync = new();
    readonly Dictionary<Metric, Reading> latest = [];
    readonly Dictionary<string, string> info = [];
    readonly Dictionary<string, string> packets = [];
    public IReadOnlyDictionary<Metric, Reading> Latest { get { lock (sync) return new Dictionary<Metric, Reading>(latest); } }
    public IReadOnlyDictionary<string, string> Info
    {
        get
        {
            lock (sync)
            {
                var copy = new Dictionary<string, string>(info);
                foreach (var pair in packets) copy[pair.Key] = pair.Value;
                return copy;
            }
        }
    }
    internal Dictionary<string, string> Metadata() { lock (sync) return new(info); }
    internal void Update(TelemetryFrame frame, long now)
    {
        lock (sync)
        {
            foreach (var (name, text) in frame.Details) info[name] = text;
            if (frame.Raw.Length > 0) packets["Raw · " + frame.Channel] = Convert.ToHexString(frame.Raw);
            foreach (var (key, value) in frame.Values)
            {
                if (!double.IsFinite(value)) continue;
                if (key == Metric.Power) LastWatts = (int)Math.Round(value);
                latest[key] = latest.TryGetValue(key, out var prev)
                    ? new(value, now, prev.Count + 1, prev.First, Math.Max(prev.MaxGap, Stopwatch.GetElapsedTime(prev.At, now).TotalSeconds))
                    : new(value, now, 1, now, 0);
            }
            if (frame.Values.Count > 0) Interlocked.Exchange(ref LastAt, now);
        }
    }
#if !BROWSER
    public void Start(Action<Meter, TelemetryFrame> receive, Action<Meter, BleLink>? link = null)
    {
        var token = stop.Token;
        if (Source.AntId != 0)
        {
            ant = AntHub.Listen(this, receive, token);
            return;
        }
        _ = Task.Run(async () =>
        {
            void State(string profile)
            {
                if (token.IsCancellationRequested) return;
                // Windows reports the first stream and then the full subscription list.
                bool first = !Connected;
                Details = profile;
                Connected = true;
                Status = "Waiting for data";
                if (first && Source.Address != 0) link?.Invoke(this, BleLink.Ready);
            }
            void Sample(TelemetryFrame w)
            {
                if (!token.IsCancellationRequested) receive(this, w);
            }
            while (!token.IsCancellationRequested)
            {
                try
                {
                    Status = "Connecting…";
                    if (Source.Address != 0) await Power.Ble(Source, Sample, State, token);
                    else await Power.DirCon(Source, Sample, State, token);
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    bool established = Connected;
                    Connected = false;
                    Interlocked.Exchange(ref LastAt, 0);
                    Details = ex is OperationCanceledException ? "Connection timed out" : ex.Message;
                    Status = "Retrying…";
                    if (Source.Address != 0 && !token.IsCancellationRequested)
                        link?.Invoke(this, !established ? BleLink.Failed :
                            ex is BleDisconnectedException ? BleLink.Disconnected : BleLink.Interrupted);
                    await Task.Delay(4000, token);
                }
            }
        }, token);
    }
    public void Dispose() { stop.Cancel(); ant?.Dispose(); }
#else
    public void Dispose() => stop.Cancel();
#endif
    public bool Fresh => Interlocked.Read(ref LastAt) is long t && t != 0 && Stopwatch.GetElapsedTime(t).TotalSeconds < 3;
}

record Stats(int Count, double Average, double Peak, int Matched, double Bias, double Percent, double Mae);

sealed partial class Ride(string[] names, DateTimeOffset start)
{
    public string[] Names { get; } = names;
    public DateTimeOffset Start { get; } = start;
    public List<double[]> Rows { get; } = [];
    public Stats Compare(int i, int reference, int first, int end)
    {
        double sum = 0, peak = double.NegativeInfinity, diff = 0, absolute = 0, baseline = 0;
        int n = 0, paired = 0;
        for (int s = first; s < end; ++s)
        {
            double w = Rows[s][i], r = Rows[s][reference];
            if (double.IsNaN(w)) continue;
            n++; sum += w; peak = Math.Max(peak, w);
            if (double.IsNaN(r)) continue;
            paired++; diff += w - r; baseline += r; absolute += Math.Abs(w - r);
        }
        return new(n, sum / n, n == 0 ? double.NaN : peak, paired, diff / paired,
            baseline == 0 ? double.NaN : 100 * diff / baseline, absolute / paired);
    }
    internal static string Field(string s)
    {
        s = s.Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ');
        if ("=+-@".Contains(s.TrimStart().FirstOrDefault())) s = "'" + s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }
    public string Header => "UTC,Seconds," + string.Join(",", Names.Select(Field));
    public static string Stamp(DateTimeOffset date) => date.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
    public string Line(int i) => $"{Stamp(Start.AddSeconds(i))},{i}," + string.Join(",", Rows[i].Select(x =>
        double.IsNaN(x) ? "" : x.ToString("0.######", CultureInfo.InvariantCulture)));
    public void Export(string path, int first, int end)
    {
        using var output = new StreamWriter(path, false, new UTF8Encoding(true));
        output.WriteLine(Header);
        for (int s = first; s < end; s++) output.WriteLine(Line(s));
    }
    public static Ride Open(string path)
    {
        using var input = new TextFieldParser(path, Encoding.UTF8) { HasFieldsEnclosedInQuotes = true };
        input.SetDelimiters(",");
        var head = input.ReadFields();
        if (head == null || head.Length < 3 || head[0] != "UTC" || head[1] != "Seconds")
            throw new InvalidDataException("Choose a Watt-Studio recording or an All fields or Power only export.");
        if (head.Length - 2 > MaxChannels) throw new InvalidDataException("Too many CSV channels.");
        var (names, columns, allFields) = CsvColumns(head[2..]);
        Ride? ride = null;
        int offset = 0;
        while (!input.EndOfData)
        {
            var row = input.ReadFields();
            if (row == null || row.Length != head.Length || !int.TryParse(row[1], out var second) || second < 0
                || !DateTimeOffset.TryParse(row[0], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
                throw new InvalidDataException("Invalid session row.");
            if (ride == null)
            {
                ride = new(names, date);
                offset = second;
                if (allFields)
                    foreach (var c in columns) ride.Mark(c.Sensor, c.Field);
            }
            if (second - offset != ride.Rows.Count) throw new InvalidDataException("Missing or out-of-order CSV rows.");
            if ((long)ride.charts.Count * (ride.Rows.Count + 1) * names.Length > MaxTelemetryCells)
                throw new InvalidDataException("Oversized CSV telemetry.");
            ride.Append();
            for (int i = 0; i < columns.Length; i++)
            {
                var field = row[i + 2];
                if (field == "") continue;
                var (sensor, metric) = columns[i];
                if (!double.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                    || !double.IsFinite(value) || (metric == Metric.Power && value is < -32768 or > 32767))
                    throw new InvalidDataException($"Invalid {metric.Name} reading at second {second}.");
                if (!allFields) ride.Mark(sensor, metric);
                ride.For(metric).Rows[^1][sensor] = value;
            }
        }
        if (ride == null) throw new InvalidDataException("The selected file has no readings.");
        if (!allFields) ride.ReadTelemetry(path);
        return ride;
    }
}
