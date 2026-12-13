namespace WattStudio;

enum Alignment { Clock, Elapsed, Points }

sealed class Comparison
{
    public required Ride Chart;
    public required Location?[][] Tracks;
    public required Alignment Mode;
    public required Metric Metric;
    public required string[] Labels;
    public required Metric?[] Fields;
    public int Reference;
    public long Origin;
    public string Tick(int i) => Mode switch
    {
        Alignment.Points => "Point " + (Origin + i + 1),
        Alignment.Clock => DateTimeOffset.FromUnixTimeSeconds(Origin + i).ToString("HH:mm:ss"),
        _ => (Origin + i < 0 ? "−" : "") + Theme.Time((int)Math.Abs(Origin + i))
    };
    public static Alignment Suggest(IReadOnlyList<Activity> sources)
    {
        if (sources.Any(a => !a.Timed)) return Alignment.Points;
        return sources.Max(a => a.End) - sources.Min(a => a.Start) <= 604800 && sources.Max(a => a.Start) <= sources.Min(a => a.End) ? Alignment.Clock : Alignment.Elapsed;
    }
    public static Comparison Build(IReadOnlyList<Activity> sources, Metric metric, Alignment mode, int reference)
    {
        bool index = mode == Alignment.Points;
        if (!index && sources.Any(a => !a.Timed)) throw new InvalidDataException("At least one file has missing timestamps. Use point order.");
        long First(Activity a) => (mode == Alignment.Clock ? a.Start : 0) + a.Shift;
        long first = sources.Min(First);
        long last = sources.Max(a => First(a) + (index ? a.Points.Count - 1 : a.End - a.Start));
        if (last - first > 604800) throw new InvalidDataException("These activities span more than seven days. Align by elapsed time instead.");
        int length = (int)(last - first) + 1;
        int count = sources.Count;
        var labels = sources.Select(a => a.Name).ToArray();
        var chart = new Ride(labels, mode == Alignment.Clock ? DateTimeOffset.FromUnixTimeSeconds(first) : DateTimeOffset.UnixEpoch);
        bool gps = metric == Metric.Gps;
        var tracks = new Location?[count][];
        for (int i = 0; i < length; i++)
        {
            var row = new double[count]; Array.Fill(row, double.NaN); chart.Rows.Add(row);
        }
        for (int col = 0; col < count; col++)
        {
            var a = sources[col];
            var key = a.Field(metric);
            if (gps) tracks[col] = new Location?[length];
            if (key == null) continue;
            int prior = -1, n = 0;
            for (int j = 0; j < a.Points.Count; j++)
            {
                var point = a.Points[j];
                int i = (int)(First(a) - first + (index ? j : point.Time!.Value - a.Start));
                if (gps)
                {
                    if (point.Position != null) tracks[col][i] = point.Position;
                    continue;
                }
                if (!point.Values.TryGetValue(key, out double val)) continue;
                if (i != prior) { prior = i; n = 0; }
                var row = chart.Rows[i];
                if (n == 0 || key == Metric.Distance) row[col] = val;
                else row[col] += (val - row[col]) / (n + 1);
                n++;
            }
        }
        if (gps)
            for (int i = 0; i < length; i++)
                if (tracks[reference][i] is Location r)
                    for (int col = 0; col < count; col++)
                        if (tracks[col][i] is Location l) chart.Rows[i][col] = Location.Metres(l, r);
        return new Comparison { Chart = chart, Tracks = tracks, Mode = mode, Metric = metric, Labels = labels, Fields = sources.Select(s => s.Field(metric)).ToArray(), Reference = reference, Origin = first };
    }
    public void Export(string path, int start, int end)
    {
        using var file = new StreamWriter(path, false, new System.Text.UTF8Encoding(true));
        bool map = Metric == Metric.Gps;
        var headers = Labels.SelectMany((name, i) => map ? new[] { name + " Latitude", name + " Longitude", name + " Separation (m)" } : new[] { name + " " + (Fields[i] ?? Metric) });
        file.WriteLine((Mode == Alignment.Clock ? "UTC" : Mode == Alignment.Points ? "Point" : "Seconds") + "," + string.Join(",", headers.Select(Ride.Field)));
        static string Value(double? n) => n.HasValue && double.IsFinite(n.Value) ? n.Value.ToString("0.########", CultureInfo.InvariantCulture) : "";
        for (int i = start; i < end; i++)
        {
            file.Write(Mode == Alignment.Clock ? Ride.Stamp(Chart.Start.AddSeconds(i)) : (Origin + i + (Mode == Alignment.Points ? 1 : 0)).ToString(CultureInfo.InvariantCulture));
            for (int j = 0; j < Labels.Length; j++)
            {
                if (map) file.Write("," + Value(Tracks[j][i]?.Lat) + "," + Value(Tracks[j][i]?.Lon));
                file.Write("," + Value(Chart.Rows[i][j]));
            }
            file.WriteLine();
        }
    }
}
