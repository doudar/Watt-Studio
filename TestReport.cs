using System.Net;
using System.Text;

namespace WattStudio;

sealed record ReportSection(string Title, string Help, string[] Headers)
{
    public List<string[]> Rows { get; } = [];
}

sealed partial class TestReport
{
    readonly Comparison data;
    readonly int first, end;
    public readonly TestLimits Limits;
    public readonly SensorAnalysis[] Results;
    public readonly List<ReportSection> Overview = [], Power = [];
    public readonly ReportSection ByIntensity, Inputs;
    public readonly ReportSection? Signal, Tracks;
    public readonly Finding[] Events;
    public string Unit => data.Metric.Unit;
    public string Title => Gps ? "GPS separation (m)" : InUnits((data.Metric.Developer ? "FIT  ·  " : "") + data.Metric.Name);
    public string Range => $"{data.Tick(first)} – {data.Tick(end - 1)}  ·  " + (data.Mode switch
    {
        Alignment.Clock => "UTC clock",
        Alignment.Elapsed => "Elapsed seconds",
        _ => "Point order"
    });
    public string Reference => data.Labels[data.Reference];
    bool Gps => data.Metric == Metric.Gps;
    IEnumerable<SensorAnalysis> Peers => Results.Where(s => s.Source != data.Reference);
    string Interval => data.Mode == Alignment.Clock
        ? $"{data.Chart.Start.AddSeconds(first):yyyy-MM-dd HH:mm:ss} - {data.Chart.Start.AddSeconds(end - 1):yyyy-MM-dd HH:mm:ss} UTC"
        : Range;
    string Position(int i) => data.Mode == Alignment.Clock && data.Chart.Start.AddSeconds(first).Date != data.Chart.Start.AddSeconds(end - 1).Date
        ? data.Chart.Start.AddSeconds(i).ToString("MM-dd HH:mm:ss") : data.Tick(i);
    string AxisName => data.Mode switch { Alignment.Clock => "UTC", Alignment.Elapsed => "Elapsed time", _ => "Point order" };
    string InUnits(string text) => string.IsNullOrWhiteSpace(Unit) ? text : $"{text} ({Unit})";
    string Tolerance => Gps || Limits.Relative == 0 ? $"Allowed error is {Limits.Tolerance} {Unit}."
        : $"Allowed error is the greater of {Limits.Tolerance} {Unit} and {Limits.Relative}% of the absolute reference reading.";
    string Description(SensorAnalysis sensor)
    {
        double bias = sensor.Basic.Bias;
        if (!double.IsFinite(bias)) return "There are no paired readings in this interval.";
        string amount = $"{F(Math.Abs(bias))} {Unit}".TrimEnd();
        string percent = Unit == "W" && double.IsFinite(sensor.Basic.Percent) ? $" ({F(Math.Abs(sensor.Basic.Percent))}%)" : "";
        string detail = bias == 0 ? "The paired means are equal."
            : $"Paired readings averaged {amount}{percent} {(bias > 0 ? "above" : "below")} the reference.";
        string gap = data.Mode == Alignment.Points ? sensor.LongestGap == 1 ? "point" : "points" : "s";
        if (sensor.LongestGap > 0) detail += $" The longest gap was {sensor.LongestGap} {gap}.";
        else if (double.IsFinite(sensor.Drift) && sensor.Drift != 0)
            detail += $" Bias {(sensor.Drift > 0 ? "rose" : "fell")} by {F(Math.Abs(sensor.Drift))} {Unit} between the first and last thirds.";
        return detail;
    }
    const int MaxReportedEvents = 100;
    ReportSection EventLog()
    {
        var log = new ReportSection(Events.Length == 1 ? "1 flagged event" : $"Flagged events ({Events.Length:N0})",
            (Events.Length > MaxReportedEvents ? $"Showing the first {MaxReportedEvents}. Export Events CSV for all events. " : "") +
            $"Start and last are inclusive ({AxisName}). Values are taken at the start of each event.",
            ["Sensor", "Event", "Start", "Last", "Bins", "Ref.", "Reading"]);
        foreach (var e in Events.Take(MaxReportedEvents))
        {
            var row = data.Chart.Rows[e.Start];
            log.Rows.Add([data.Labels[e.Source], e.Kind, Position(e.Start), Position(e.End - 1),
                (e.End - e.Start).ToString(), F(row[data.Reference]), F(row[e.Source])]);
        }
        return log;
    }
    string Thresholds => $"Within tolerance when |error| ≤ max({Limits.Tolerance} {Unit}, {Limits.Relative}% of |reference|). " +
        (data.Metric == Metric.Gps ? "" : $"Flag zeros above {Limits.ZeroAbove} {Unit}. ") +
        $"Spike threshold {Limits.Jump} {Unit}.";
    public string Conditions => Thresholds + (Power.Count > 0 ? $" FTP {Limits.Ftp} W." : "");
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
            Signal = new ReportSection("Signal quality",
                "Gaps are missing bins while the reference has data. A gap can reflect a slower recording rate. " +
                "Spikes are isolated error jumps against two stable neighbors. Drift compares bias in the last and first thirds of the selected range.",
                ["Sensor", "Ref bins", "Missing %", "Longest (" + bin + ")", "Zero bins", "Spikes", "Drift"]);
            foreach (var s in others)
            {
                errors.Rows.Add([Name(s), s.Basic.Matched.ToString(), F(s.InTolerance), F(s.Basic.Bias), F(s.Basic.Mae),
                    F(s.Rmse), F(s.P95), F(s.Lower), F(s.Upper), F(s.Correlation)]);
                Signal.Rows.Add([Name(s), s.Expected.ToString(), F(s.Missing), s.LongestGap.ToString(),
                    gps ? "—" : s.Zeros.ToString(), s.Spikes.ToString(), F(s.Drift)]);
            }
            Overview.Add(errors);
            Overview.Add(Signal);
        }
        Inputs = new ReportSection("Inputs", gps ? "Values are distances from the reference at paired coordinates." :
            "Unsmoothed values from the selected interval." + (others.Length == 0 ? " Add a second visible source to test agreement." : ""),
            ["Source", "Field", "Offset (" + bin + ")", "Bins", "Mean", "Peak"]);
        foreach (var s in Results)
            Inputs.Rows.Add([Name(s), data.Fields[s.Source]!.ToString(), shifts[s.Source].ToString(), s.Basic.Count.ToString(),
                F(s.Basic.Average), F(s.Basic.Peak)]);
        Overview.Add(Inputs);
        if (gps)
        {
            Tracks = new ReportSection("GPS track comparison",
                $"Separation uses paired fixes. Path difference compares lengths between the first and last shared fixes. {Tolerance}",
                ["Source", "Fixes", "Paired", "Mean (m)", "Peak (m)", "P95 (m)", "Within %", "Path diff. (m)"]);
            foreach (var s in Results)
            {
                int fixes = 0;
                for (int i = first; i < end; i++) if (data.Tracks[s.Source][i].HasValue) fixes++;
                Tracks.Rows.Add([Name(s), fixes.ToString(), s.Basic.Matched.ToString(), F(s.Basic.Average), F(s.Basic.Peak),
                    s.Source == data.Reference ? "—" : F(s.P95), s.Source == data.Reference ? "—" : F(s.InTolerance),
                    F(data.DistanceDelta(s.Source, first, end))]);
            }
            Overview.Add(Tracks);
        }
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
                peaks.Rows.Add([Name(s), Theme.Time(effort.Duration), F(effort.Mean), Position(effort.Start),
                    Position(effort.Start + effort.Duration - 1)]);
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
        using var ink = new ReportInk();
        var charts = new Charts(this, ink);
        using var file = new StringWriter();
        static string H(string s) => WebUtility.HtmlEncode(s);
        string Key(int source)
        {
            var color = data.Chart.ColorAt(source);
            return $"<i style=\"background:#{color.Hex}\"></i>{H(data.Labels[source])}";
        }
        void Graph(Figure figure)
        {
            file.WriteLine($"<figure><h3>{H(figure.Title)}</h3><p>{H(figure.Caption)}</p>" +
                $"<img alt=\"{H(figure.Title)}\" src=\"data:image/svg+xml;base64,{figure.Svg()}\"></figure>");
        }
        void Table(ReportSection section)
        {
            if (section.Rows.Count == 0) return;
            file.WriteLine($"<h2>{H(section.Title)}</h2><p>{H(section.Help)}</p><div class=\"scroll\"><table><thead><tr>");
            foreach (string name in section.Headers) file.WriteLine($"<th>{H(name)}</th>");
            file.WriteLine("</tr></thead><tbody>");
            foreach (var row in section.Rows)
            {
                file.WriteLine("<tr>");
                int source = Array.IndexOf(data.Labels, row[0]);
                file.WriteLine("<td>" + (source >= 0 ? Key(source) : H(row[0])) + "</td>");
                foreach (string cell in row.Skip(1)) file.WriteLine($"<td>{H(cell)}</td>");
                file.WriteLine("</tr>");
            }
            file.WriteLine("</tbody></table></div>");
        }
        file.WriteLine("""
            <!DOCTYPE html><html lang="en"><meta charset="utf-8"><title>Watt-Studio test report</title>
            <meta name="viewport" content="width=device-width,initial-scale=1">
            <style>
            body {max-width:980px;margin:2.5em auto;padding:0 1.25em;color:#1a1a18;font:15px/1.45 'Segoe UI',sans-serif;overflow-wrap:anywhere}
            h1 {border-top:4px solid #ff5405;padding-top:.5em;margin-bottom:.25em} h2 {margin:1.7em 0 .25em;font-size:1.35em}
            h3 {margin:0;font-size:1.07em} p {margin:.25em 0 .65em;white-space:pre-wrap;color:#535552}
            .scroll {overflow-x:auto} table {border-collapse:collapse;width:100%;font-size:.93em;font-variant-numeric:tabular-nums}
            th,td {border-bottom:1px solid #c9c8c2;padding:.45em;text-align:right;overflow-wrap:anywhere}
            th {background:#e9e8e3} tr:nth-child(even) {background:#f8f7f4}
            th:first-child,td:first-child {text-align:left;min-width:7em;max-width:16em}
            i {display:inline-block;width:.75em;height:.75em;margin-right:.5em;border-radius:2px;border:1px solid #0004}
            .legend {display:flex;gap:.6em 1.5em;flex-wrap:wrap;margin:1.25em 0;font-weight:600}
            figure {margin:1em 0;padding:1em;border:1px solid #d6d5cf;border-radius:6px;break-inside:avoid}
            figure p {font-size:.92em} img {display:block;width:100%;height:auto}
            .pairs {display:grid;grid-template-columns:1fr 1fr;gap:1em} .pairs figure {margin:0}
            .pairs p {min-height:3em} .peer {border-top:2px solid #e9e8e3;padding-top:1em}
            @media screen and (max-width:660px){.pairs{display:block} .pairs figure{margin-top:.5em} figure{padding:.6em} img{min-width:440px} figure{overflow-x:auto} .pairs img{min-width:220px}}
            @media print {body{margin:0;padding:0;font-size:9pt;print-color-adjust:exact} .scroll{overflow:visible}
            tr,.pairs {break-inside:avoid} h2,h3,p {break-after:avoid} figure {padding:.6em} table {font-size:8pt}}
            </style><body>
            """);
        file.WriteLine($"<h1>Watt-Studio &nbsp; / &nbsp; {H(Title)}</h1><p>Reference &nbsp; <strong>{H(Reference)}</strong> &nbsp; · &nbsp; {H(Interval)}</p>");
        file.WriteLine($"<p>{H(Conditions)} &nbsp; {Events.Length:N0} flagged {(Events.Length == 1 ? "event" : "events")}</p>");
        string legend = "<div class=\"legend\">" + string.Concat(Results.Select(s => $"<span>{Key(s.Source)}</span>")) + "</div>";
        file.WriteLine(legend);
        Graph(charts.Readings());
        if (!Gps && Peers.Any(s => s.Basic.Matched > 0)) Graph(charts.Differences());
        else if (Peers.Any() && Peers.All(s => s.Basic.Matched == 0)) file.WriteLine("<p>No paired readings in this interval.</p>");
        if (!string.IsNullOrWhiteSpace(notes)) file.WriteLine($"<h2>Test notes</h2><p>{H(notes)}</p>");
        foreach (var section in Overview) Table(section);
        if (!Gps)
        {
            foreach (var s in Peers.Where(s => s.Basic.Matched > 0))
            {
                file.WriteLine($"<h2 class=\"peer\">{Key(s.Source)} vs {H(Reference)}</h2><p>{H(Description(s))}</p><p>{H(PairSummary(s))}</p>");
                if (Peers.Count() > 1) Graph(charts.Differences(s.Source));
                file.WriteLine("<div class=\"pairs\">");
                Graph(charts.Pair(s, false));
                Graph(charts.Pair(s, true));
                file.WriteLine("</div>");
            }
            Table(ByIntensity);
        }
        if (Power.Count > 0)
        {
            Table(Power[0]);
            Table(Power[1]);
            if (Power[2].Rows.Count > 0)
            {
                file.WriteLine(legend);
                Graph(charts.Efforts());
                Table(Power[2]);
            }
        }
        Table(EventLog());
        file.WriteLine("</body></html>");
        File.WriteAllText(path, file.ToString(), new UTF8Encoding(false));
    }

    string PairSummary(SensorAnalysis s) => $"{s.Basic.Matched:N0} paired values  ·  Bias {F(s.Basic.Bias)} {Unit}  ·  " +
        $"95% limits {F(s.Lower)} to {F(s.Upper)} {Unit}  ·  Pearson r {F(s.Correlation)}";
}
