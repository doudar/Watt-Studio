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
    public static Metric? VisibleField(Activity source, Metric metric, FieldVisibility? visibility) =>
        source.Hidden ? null : MatchedField(source, metric, visibility);

    public static Metric? MatchedField(Activity source, Metric metric, FieldVisibility? visibility)
    {
        // A manual match cannot reveal a hidden channel through a visible alias,
        // nor override a hidden source for the selected comparison.
        if (visibility?.Visible(source.Name, metric) == false) return null;
        var field = source.Field(metric);
        return field != null && visibility?.Visible(source.Name, field) != false ? field : null;
    }
    public static Comparison Build(IReadOnlyList<Activity> sources, Metric metric, Alignment mode, int reference, FieldVisibility? visibility = null)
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
        var fields = sources.Select(a => VisibleField(a, metric, visibility)).ToArray();
        if (fields[reference] == null) reference = Math.Max(0, Array.FindIndex(fields, f => f != null));
        var tracks = new Location?[count][];
        for (int i = 0; i < length; i++)
        {
            var row = new double[count]; Array.Fill(row, double.NaN); chart.Rows.Add(row);
        }
        for (int col = 0; col < count; col++)
        {
            var a = sources[col];
            var key = fields[col];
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
        return new Comparison { Chart = chart, Tracks = tracks, Mode = mode, Metric = metric, Labels = labels, Fields = fields, Reference = reference, Origin = first };
    }
    // Compare paths between coincident endpoints. Keep intermediate fixes at
    // each source's own sampling rate, and never join separate GPS segments.
    public double DistanceDelta(int source, int start, int end)
    {
        bool Paired(int i) => Tracks[source][i].HasValue && Tracks[Reference][i].HasValue;
        while (start < end && !Paired(start)) start++;
        while (start < end && !Paired(end - 1)) end--;
        if (end - start < 2) return double.NaN;
        double Length(Location?[] fixes)
        {
            double metres = 0;
            Location previous = fixes[start]!.Value;
            for (int i = start + 1; i < end; i++)
            {
                if (fixes[i] is not Location next) continue;
                if (previous.Segment == next.Segment) metres += Location.Metres(previous, next);
                previous = next;
            }
            return metres;
        }
        return Length(Tracks[source]) - Length(Tracks[Reference]);
    }
    public void Export(string path, int start, int end)
    {
        using var file = new StreamWriter(path, false, new System.Text.UTF8Encoding(true));
        bool map = Metric == Metric.Gps;
        var columns = Enumerable.Range(0, Labels.Length).Where(i => Fields[i] != null).ToArray();
        var headers = columns.SelectMany(i => map ? new[] { Labels[i] + " Latitude", Labels[i] + " Longitude", Labels[i] + " Separation (m)" } : new[] { Labels[i] + " " + Fields[i] });
        file.WriteLine((Mode == Alignment.Clock ? "UTC" : Mode == Alignment.Points ? "Point" : "Seconds") + "," + string.Join(",", headers.Select(Ride.Field)));
        static string Value(double? n) => n.HasValue && double.IsFinite(n.Value) ? n.Value.ToString("0.########", CultureInfo.InvariantCulture) : "";
        for (int i = start; i < end; i++)
        {
            file.Write(Mode == Alignment.Clock ? Ride.Stamp(Chart.Start.AddSeconds(i)) : (Origin + i + (Mode == Alignment.Points ? 1 : 0)).ToString(CultureInfo.InvariantCulture));
            foreach (int j in columns)
            {
                if (map) file.Write("," + Value(Tracks[j][i]?.Lat) + "," + Value(Tracks[j][i]?.Lon));
                file.Write("," + Value(Chart.Rows[i][j]));
            }
            file.WriteLine();
        }
    }
}
