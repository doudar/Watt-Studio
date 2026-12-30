using System.Text.Json;

namespace WattStudio;

sealed record SessionHeader(string Utc, int Sensors, int Version = 1);
sealed record Column(int Sensor, Metric Field);
sealed record Note(int Sensor, string Key, string Text);
sealed record SessionRow(int Second, List<Column>? Added, Dictionary<int, double> Values, List<Note>? Notes);

sealed partial class Ride
{
    const int MaxChannels = 4096, MaxTelemetryCells = 30_000_000;
    const string FieldSeparator = " · ";
    public static readonly Metric Latitude = new("Latitude", "°"), Longitude = new("Longitude", "°");
    readonly HashSet<Column> fields = [];
    readonly Dictionary<Metric, Ride> charts = [];
    readonly Dictionary<int, Dictionary<string, string>> notes = [];
    public IEnumerable<Metric> Metrics => fields.Select(c => c.Field).Distinct();
    public bool Has(int index, Metric m) => fields.Contains(new(index, m));
    public IReadOnlyDictionary<string, string> Info(int index)
        => notes.TryGetValue(index, out var data) ? data : new Dictionary<string, string>();
    internal bool Note(int i, string key, string text)
    {
        if (!notes.TryGetValue(i, out var data)) notes[i] = data = [];
        if (data.TryGetValue(key, out var value) && text == value) return false;
        data[key] = text;
        return true;
    }
    static double[] Missing(int count) => Enumerable.Repeat(double.NaN, count).ToArray();
    public Ride For(Metric m)
    {
        if (m == Metric.Power) return this;
        if (!charts.TryGetValue(m, out var chart))
        {
            charts[m] = chart = new(Names, Start) { colors = Colors };
            while (chart.Rows.Count < Rows.Count) chart.Rows.Add(Missing(Names.Length));
        }
        return chart;
    }
    internal void Mark(int i, Metric m)
    {
        if (fields.Add(new(i, m))) For(m);
    }
    internal void Append()
    {
        Rows.Add(Missing(Names.Length));
        foreach (var chart in charts.Values) chart.Rows.Add(Missing(Names.Length));
    }
    public void ExportAll(string path, int first, int end)
    {
        var series = fields.OrderBy(c => c.Sensor).ThenBy(c => c.Field.Name)
            .Select(c => (c.Sensor, Title: Field($"{Names[c.Sensor]}{FieldSeparator}{c.Field}"), Data: For(c.Field))).ToArray();
        using var file = new StreamWriter(path, false, new System.Text.UTF8Encoding(true));
        file.WriteLine("UTC,Seconds," + string.Join(",", series.Select(c => c.Title)));
        for (int s = first; s < end; s++)
        {
            file.Write($"{Stamp(Start.AddSeconds(s))},{s}");
            foreach (var c in series)
            {
                file.Write(',');
                double n = c.Data.Rows[s][c.Sensor];
                if (double.IsFinite(n)) file.Write(n.ToString("R", CultureInfo.InvariantCulture));
            }
            file.WriteLine();
        }
    }
    static (string[] Names, Column[] Columns, bool AllFields) CsvColumns(string[] labels)
    {
        // A power-only label may itself contain " · " to distinguish devices
        // with the same name. In that case it still ends with the [transport].
        if (!labels.Any(s => !s.EndsWith(']') && s.Contains(FieldSeparator)))
        {
            if (labels.Length > 8) throw new InvalidDataException("Choose a recording with at most eight sensors.");
            return (labels, labels.Select((_, i) => new Column(i, Metric.Power)).ToArray(), false);
        }

        var names = new List<string>();
        var columns = new List<Column>();
        foreach (var label in labels)
        {
            int split = label.LastIndexOf(FieldSeparator, StringComparison.Ordinal);
            if (split <= 0 || label.EndsWith(']')) throw new InvalidDataException("Invalid All fields CSV header.");
            string name = label[..split], field = label[(split + FieldSeparator.Length)..];
            int paren = field.LastIndexOf("  (", StringComparison.Ordinal);
            string unit = "";
            if (paren >= 0)
            {
                if (!field.EndsWith(')') || paren + 4 >= field.Length)
                    throw new InvalidDataException("Invalid unit in All fields CSV header.");
                unit = field[(paren + 3)..^1];
                field = field[..paren];
            }
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(field))
                throw new InvalidDataException("Missing sensor or field name in CSV header.");
            int sensor = names.IndexOf(name);
            if (sensor < 0)
            {
                if (names.Count == 8) throw new InvalidDataException("Choose a recording with at most eight sensors.");
                sensor = names.Count;
                names.Add(name);
            }
            columns.Add(new(sensor, new Metric(field, unit)));
        }
        if (columns.Distinct().Count() != columns.Count)
            throw new InvalidDataException("Duplicate sensor and field in CSV header.");
        return (names.ToArray(), columns.ToArray(), true);
    }
    internal static string Sidecar(string path) => Path.Combine(Path.GetDirectoryName(path) ?? "", "Telemetry", Path.GetFileNameWithoutExtension(path) + ".jsonl");
    void ReadTelemetry(string path)
    {
        string file = Sidecar(path);
        if (!File.Exists(file)) return;
        try
        {
            using var input = File.OpenText(file);
            var header = JsonSerializer.Deserialize<SessionHeader>(input.ReadLine() ?? "");
            if (header != new SessionHeader(Stamp(Start), Names.Length))
                throw new InvalidDataException("The telemetry file does not match this session.");
            var columns = new List<Column>();
            int last = -1;
            while (input.ReadLine() is string line)
            {
                var record = JsonSerializer.Deserialize<SessionRow>(line);
                if (record == null || record.Second <= last || record.Values == null) throw new InvalidDataException("Invalid telemetry row.");
                if (record.Second >= Rows.Count) break; // A final sidecar flush can precede the main CSV.
                last = record.Second;
                foreach (var c in record.Added ?? [])
                {
                    if (c?.Field?.Name == null || c.Field.Unit == null || c.Field == Metric.Power ||
                        (uint)c.Sensor >= Names.Length || Has(c.Sensor, c.Field) || columns.Count >= MaxChannels ||
                        (!charts.ContainsKey(c.Field) && (long)(charts.Count + 1) * Rows.Count * Names.Length > MaxTelemetryCells))
                        throw new InvalidDataException("Invalid or oversized telemetry channel list.");
                    columns.Add(c);
                    Mark(c.Sensor, c.Field);
                }
                foreach (var (id, value) in record.Values)
                {
                    if ((uint)id >= columns.Count || !double.IsFinite(value)) throw new InvalidDataException("Invalid telemetry sample.");
                    var c = columns[id];
                    For(c.Field).Rows[last][c.Sensor] = value;
                }
                foreach (var n in record.Notes ?? [])
                {
                    if (n?.Key == null || n.Text == null || (uint)n.Sensor >= Names.Length) throw new InvalidDataException("Invalid sensor information.");
                    Note(n.Sensor, n.Key, n.Text);
                }
            }
        }
        catch (JsonException ex) { throw new InvalidDataException("Damaged telemetry in " + file, ex); }
    }

    public Activity[] Activities()
    {
        var result = new List<Activity>();
        for (int i = 0; i < Names.Length; i++)
        {
            var series = Metrics.Where(m => Has(i, m)).Select(m => (Key: m, Chart: For(m))).ToList();
            var a = new Activity(Names[i]) { Sport = "Watt-Studio" };
            foreach (var pair in Info(i)) a.Details[pair.Key] = [pair.Value];
            if (series.Count == 0 && a.Details.Count == 0) continue;
            for (int s = 0; s < Rows.Count; s++)
            {
                var p = new ActivityPoint(Start.ToUnixTimeSeconds() + s);
                foreach (var c in series) p.Set(c.Key, c.Chart.Rows[s][i]);
                if (p.Values.TryGetValue(Latitude, out var lat) && p.Values.TryGetValue(Longitude, out var lon))
                    p.Position = Location.From(lat, lon, 0);
                a.Add(p);
            }
            // An exported interval can contain only gaps for one of its sensors.
            if (a.Details.Count == 0 && !a.Points.Any(p => p.Values.Count != 0)) continue;
            a.Complete();
            result.Add(a);
        }
        if (result.Count == 0) throw new InvalidDataException("This session has no data to compare.");
        return result.ToArray();
    }
}
