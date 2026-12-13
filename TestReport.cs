using System.Net;
using System.Text;

namespace WattStudio;

sealed record ReportSection(string Title, string Help, string[] Headers)
{
    public List<string[]> Rows { get; } = [];
}

sealed class TestReport
{
    readonly Comparison data;
    readonly int first, end;
    public readonly TestLimits Limits;
    public readonly SensorAnalysis[] Results;
    public readonly List<ReportSection> Overview = [], Power = [];
    public readonly ReportSection ByIntensity;
    public readonly Finding[] Events;
    public string Unit => data.Metric.Unit;
    public string Title => data.Metric == Metric.Gps ? "GPS separation (m)" : data.Metric.ToString();
    public string Range => $"{data.Tick(first)} – {data.Tick(end - 1)}  ·  " + (data.Mode switch
    {
        Alignment.Clock => "UTC clock",
        Alignment.Elapsed => "Elapsed seconds",
        _ => "Point order"
    });
    public string Reference => data.Labels[data.Reference];
    public string Conditions => $"Within tolerance when |error| ≤ max({Limits.Tolerance} {Unit}, {Limits.Relative}% of |reference|). " +
        (data.Metric == Metric.Gps ? "" : $"Flag zeros above {Limits.ZeroAbove} {Unit}. ") +
        $"Spike threshold {Limits.Jump} {Unit}." + (Power.Count > 0 ? $" FTP {Limits.Ftp} W." : "");
    internal static string F(double value) => !double.IsFinite(value) ? "—" :
        value != 0 && Math.Abs(value) is < .001 or > 999999 ? value.ToString("G4") : value.ToString("0.###");

    public TestReport(Comparison data, int first, int end, TestLimits limits, int[] shifts)
    {
        this.data = data;
        this.first = first;
        this.end = end;
        Limits = limits;
        Results = Enumerable.Range(0, data.Labels.Length).Where(i => data.Fields[i] != null)
            .Select(i => new SensorAnalysis(data, i, first, end, limits)).ToArray();
        var others = Results.Where(s => s.Source != data.Reference).ToArray();
        Events = others.SelectMany(s => s.Events).OrderBy(e => e.Start).ThenBy(e => e.Source).ToArray();
        string Name(SensorAnalysis s) => data.Labels[s.Source];
        bool gps = data.Metric == Metric.Gps;
        string bin = data.Mode == Alignment.Points ? "points" : "s";
        if (others.Length > 0)
        {
            var errors = new ReportSection("Agreement  ·  " + Unit,
                "Only observed pairs count. Bias is sensor minus reference. P95 is the nearest-rank 95th percentile of absolute error. " +
                "The 95% limits are bias ± 1.96 sample standard deviations. Pearson r requires variation in both signals.",
                ["Sensor", "Pairs", "Within %", "Bias", "MAE", "RMSE", "P95", "Low 95%", "High 95%", "r"]);
            var gaps = new ReportSection("Signal quality",
                "Gaps are missing bins while the reference has data. A gap can reflect a slower recording rate. " +
                "Spikes are isolated error jumps against two stable neighbors. Drift compares bias in the last and first thirds of the selected range.",
                ["Sensor", "Ref bins", "Missing %", "Longest (" + bin + ")", "Zero bins", "Spikes", "Drift"]);
            foreach (var s in others)
            {
                errors.Rows.Add([Name(s), s.Basic.Matched.ToString(), F(s.InTolerance), F(s.Basic.Bias), F(s.Basic.Mae),
                    F(s.Rmse), F(s.P95), F(s.Lower), F(s.Upper), F(s.Correlation)]);
                gaps.Rows.Add([Name(s), s.Expected.ToString(), F(s.Missing), s.LongestGap.ToString(),
                    gps ? "—" : s.Zeros.ToString(), s.Spikes.ToString(), F(s.Drift)]);
            }
            Overview.Add(errors);
            Overview.Add(gaps);
        }
        var fields = new ReportSection("Inputs", gps ? "Values are distances from the reference at paired coordinates." :
            "Unsmoothed values from the selected interval." + (others.Length == 0 ? " Add a second visible source to test agreement." : ""),
            ["Source", "Field", "Offset (" + bin + ")", "Bins", "Mean", "Peak"]);
        foreach (var s in Results)
            fields.Rows.Add([Name(s), data.Fields[s.Source]!.ToString(), shifts[s.Source].ToString(), s.Basic.Count.ToString(),
                F(s.Basic.Average), F(s.Basic.Peak)]);
        Overview.Add(fields);
        ByIntensity = new("Error by reference value  ·  " + Unit,
            "Five equal-width ranges across the observed reference values. The upper edge is exclusive except in the last range. Only occupied ranges are shown.",
            ["Sensor", "From", "To", "Pairs", "Bias", "MAE"]);
        foreach (var s in others)
            foreach (var b in s.Bands)
                ByIntensity.Rows.Add([Name(s), F(b.Low), F(b.High), b.Count.ToString(), F(b.Bias), F(b.Mae)]);
        if (data.Metric.Unit != "W" || data.Mode == Alignment.Points) return;
        var work = new ReportSection("Power and energy", "Measured seconds only. Work is the sum of one-second watts divided by 1,000.",
            ["Source", "Seconds", "Mean W", "Work kJ"]);
        var zones = new ReportSection($"Power zones  ·  FTP {limits.Ftp} W",
            "Time by percentage of FTP. Each upper boundary is inclusive. Missing seconds are excluded.",
            ["Source", "≤55%", "55–75%", "75–90%", "90–105%", "105–120%", ">120%"]);
        var peaks = new ReportSection("Best sustained power",
            "Highest mean power over complete contiguous windows. Start and last are inclusive.",
            ["Source", "Duration", "Mean W", "Start", "Last"]);
        foreach (var s in Results)
        {
            work.Rows.Add([Name(s), s.Basic.Count.ToString(), F(s.Basic.Average), F(s.Work)]);
            zones.Rows.Add([Name(s), .. s.Zones.Select(Theme.Time)]);
            foreach (var effort in s.Efforts)
                peaks.Rows.Add([Name(s), Theme.Time(effort.Duration), F(effort.Mean), data.Tick(effort.Start),
                    data.Tick(effort.Start + effort.Duration - 1)]);
        }
        Power.AddRange([work, zones, peaks]);
    }

    public void ExportEvents(string path)
    {
        using var writer = new StreamWriter(path, false, new UTF8Encoding(true));
        writer.WriteLine("Sensor,Reference,Field,Unit,Event,Alignment,Start,Last,Bins,Reference at start,Sensor at start");
        string Stamp(int i) => data.Mode == Alignment.Clock ? Ride.Stamp(data.Chart.Start.AddSeconds(i))
            : (data.Origin + i + (data.Mode == Alignment.Points ? 1 : 0)).ToString(CultureInfo.InvariantCulture);
        static string Value(double v) => double.IsFinite(v) ? v.ToString("R", CultureInfo.InvariantCulture) : "";
        foreach (var e in Events)
        {
            var row = data.Chart.Rows[e.Start];
            writer.WriteLine(string.Join(",", Ride.Field(data.Labels[e.Source]), Ride.Field(Reference),
                Ride.Field(data.Fields[e.Source]!.Name), Ride.Field(Unit), e.Kind, data.Mode.ToString(),
                Stamp(e.Start), Stamp(e.End - 1), e.End - e.Start, Value(row[data.Reference]), Value(row[e.Source])));
        }
    }
    public void ExportHtml(string path, string notes)
    {
        using var file = new StreamWriter(path, false, new UTF8Encoding(false));
        static string H(string s) => WebUtility.HtmlEncode(s);
        file.WriteLine("""
            <!DOCTYPE html><html lang="en"><meta charset="utf-8"><title>Watt-Studio test report</title>
            <style>
            body {max-width:1100px;margin:3em auto;padding:0 2em;color:#1a1a18;font:14px/1.4 'Segoe UI',sans-serif}
            h1 {border-top:4px solid #ff5405;padding-top:.4em} h2 {margin:2em 0 .25em;font-size:1.2em}
            table {border-collapse:collapse;width:100%;font-size:.95em;font-variant-numeric:tabular-nums}
            th,td {border-bottom:1px solid #c9c8c2;padding:.45em;text-align:right;overflow-wrap:anywhere}
            th {background:#e1e0da} tr:nth-child(even) {background:#f8f7f4}
            th:first-child,td:first-child {text-align:left} p {white-space:pre-wrap;overflow-wrap:anywhere}
            @media print {body{margin:0;padding:0;font-size:10pt} tr {break-inside:avoid} h2,p {break-after:avoid}}
            </style><body>
            """);
        file.WriteLine($"<h1>Watt-Studio &nbsp; / &nbsp; {H(Title)}</h1><p>Reference &nbsp; <strong>{H(Reference)}</strong> &nbsp; · &nbsp; {H(Range)}</p>");
        if (data.Mode == Alignment.Clock)
            file.WriteLine($"<p>{Ride.Stamp(data.Chart.Start.AddSeconds(first))} – {Ride.Stamp(data.Chart.Start.AddSeconds(end - 1))}</p>");
        file.WriteLine($"<p>{H(Conditions)} &nbsp; · &nbsp; {Events.Length} flagged events</p>");
        if (!string.IsNullOrWhiteSpace(notes)) file.WriteLine($"<h2>Test notes</h2><p>{H(notes)}</p>");
        foreach (var section in Overview.Append(ByIntensity).Concat(Power).Where(s => s.Rows.Count != 0))
        {
            file.WriteLine($"<h2>{H(section.Title)}</h2><p>{H(section.Help)}</p><table><thead><tr>");
            foreach (string name in section.Headers) file.WriteLine($"<th>{H(name)}</th>");
            file.WriteLine("</tr></thead><tbody>");
            foreach (var row in section.Rows)
            {
                file.WriteLine("<tr>");
                foreach (string cell in row) file.WriteLine($"<td>{H(cell)}</td>");
                file.WriteLine("</tr>");
            }
            file.WriteLine("</tbody></table>");
        }
        file.WriteLine("</body></html>");
    }
}
