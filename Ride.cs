global using System.Globalization;
using Microsoft.VisualBasic.FileIO;
using System.Diagnostics;
using System.Text;

namespace WattStudio;

sealed class Meter(Source source) : IDisposable
{
    public Source Source { get; } = source;
    readonly CancellationTokenSource stop = new();
    public volatile string Status = "Connecting…";
    public volatile string Details = "";
    public volatile bool Connected;
    public long LastAt;
    public volatile int LastWatts;
    IDisposable? ant;
    public void Start(Action<Meter, int> receive)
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
                Details = profile;
                Connected = true;
                Status = "Waiting for power";
            }
            void Sample(int w)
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
                    Connected = false;
                    Interlocked.Exchange(ref LastAt, 0);
                    Details = ex is OperationCanceledException ? "Connection timed out" : ex.Message;
                    Status = "Retrying…";
                    await Task.Delay(4000, token);
                }
            }
        }, token);
    }
    public bool Fresh => Interlocked.Read(ref LastAt) is long t && t != 0 && Stopwatch.GetElapsedTime(t).TotalSeconds < 3;
    public void Dispose() { stop.Cancel(); ant?.Dispose(); }
}

record Stats(int Count, double Average, double Peak, int Matched, double Bias, double Percent, double Mae);

sealed class Ride(string[] names, DateTimeOffset start)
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
        if (head == null || head.Length is < 3 or > 10 || head[0] != "UTC" || head[1] != "Seconds")
            throw new InvalidDataException("Choose a Watt-Studio session CSV from the Recordings folder.");
        Ride? ride = null;
        int offset = 0;
        while (!input.EndOfData)
        {
            var row = input.ReadFields();
            if (row == null || row.Length != head.Length || !int.TryParse(row[1], out var second) || second < 0
                || !DateTimeOffset.TryParse(row[0], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
                throw new InvalidDataException("Invalid session row.");
            if (ride == null) { ride = new(head[2..], date); offset = second; }
            if (second - offset != ride.Rows.Count) throw new InvalidDataException("Missing or out-of-order CSV rows.");
            var values = new double[head.Length - 2];
            for (int i = 0; i < values.Length; i++)
            {
                var field = row[i + 2];
                if (field == "") values[i] = double.NaN;
                else if (!double.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])
                         || !(values[i] is >= -32768 and <= 32767)) throw new InvalidDataException("Invalid watts.");
            }
            ride.Rows.Add(values);
        }
        return ride ?? throw new InvalidDataException("The selected file has no readings.");
    }
}

sealed class Recorder : IDisposable
{
    readonly object gate = new();
    readonly Queue<(int index, double time, int watts)> pending = new();
    long epoch;
    double[] sums = [];
    int[] counts = [];
    Meter[] channels = [];
    StreamWriter? aligned, raw;
    public Ride Data { get; private set; } = new([], DateTimeOffset.Now);
    public string? PathName { get; private set; }
    public bool Saving => aligned != null;
    public double Seconds => Stopwatch.GetElapsedTime(epoch).TotalSeconds;
    public void Begin(Meter[] meters, string? folder = null, int history = 0)
    {
        var start = DateTimeOffset.Now.AddSeconds(-history);
        var ride = new Ride(meters.Select(m => m.Source.Label).ToArray(), start);
        string? file = null;
        if (folder != null)
        {
            Directory.CreateDirectory(Path.Combine(folder, "Raw"));
            string name = (meters[0].Source.Kind == "Demo" ? "Demo " : "Ride ") + start.ToString("yyyy-MM-dd HH-mm-ss-fff") + ".csv";
            file = Path.Combine(folder, name);
            try
            {
                aligned = Writer(file);
                raw = Writer(Path.Combine(folder, "Raw", name));
                aligned.WriteLine(ride.Header);
                raw.WriteLine("UTC,Elapsed_ms,Meter_number,Watts");
                aligned.Flush(); raw.Flush();
            }
            catch { Dispose(); throw; }
        }
        lock (gate)
        {
            channels = meters;
            pending.Clear();
            epoch = Stopwatch.GetTimestamp() - history * Stopwatch.Frequency;
            PathName = file;
            Data = ride;
            sums = new double[meters.Length];
            counts = new int[meters.Length];
        }
    }
    static StreamWriter Writer(string path) => new(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(true));
    public void Receive(Meter meter, int watts)
    {
        lock (gate)
        {
            meter.LastWatts = watts;
            Interlocked.Exchange(ref meter.LastAt, Stopwatch.GetTimestamp());
            int i = Array.IndexOf(channels, meter);
            if (i >= 0) pending.Enqueue((i, Seconds, watts));
        }
    }
    public void Simulate(int sec)
    {
        double target = (sec % 180) switch { < 30 => 135, < 70 => 227, < 90 => 155, < 126 => 270, < 140 => 184, < 153 => 355, _ => 110 };
        double baseW = target + Math.Sin(sec * .29) * 8 + Math.Sin(sec * .086) * 12 + Math.Sin(sec * 1.86) * 5;
        for (int i = 0; i < channels.Length; i++)
        {
            int w = (int)Math.Round(baseW * (1 + (i == 0 ? 0 : i == 1 ? .034 : -.04)) + Math.Cos(sec * 2.4 + i) * 4);
            channels[i].LastWatts = w;
            Interlocked.Exchange(ref channels[i].LastAt, Stopwatch.GetTimestamp());
            pending.Enqueue((i, sec + .001, w));
        }
    }
    public void Flush(bool finish = false)
    {
        (int index, double time, int watts)[] samples;
        int end;
        lock (gate)
        {
            end = (int)Seconds;
            samples = pending.ToArray();
            pending.Clear();
            if (finish) channels = [];
        }
        foreach (var (i, t, w) in samples)
        {
            while (Data.Rows.Count < (int)t) Commit();
            sums[i] += w; counts[i]++;
            raw?.WriteLine($"{Ride.Stamp(Data.Start.AddSeconds(t))},{(long)(t * 1000)},{i + 1},{w}");
        }
        while (Data.Rows.Count < end) Commit();
        if (finish && counts.Any(n => n > 0)) Commit();
        raw?.Flush(); aligned?.Flush();
        if (finish) Dispose();
    }
    void Commit()
    {
        var row = new double[sums.Length];
        for (int i = 0; i < sums.Length; i++) row[i] = sums[i] / counts[i];
        Data.Rows.Add(row);
        Array.Clear(sums); Array.Clear(counts);
        aligned?.WriteLine(Data.Line(Data.Rows.Count - 1));
    }
    public void Pause()
    {
        lock (gate)
        {
            channels = [];
            pending.Clear();
        }
    }
    public void Dispose()
    {
        var a = aligned; var r = raw; aligned = raw = null;
        try { a?.Dispose(); } finally { r?.Dispose(); }
    }
}
