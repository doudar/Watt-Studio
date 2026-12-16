namespace WattStudio;

public partial class CompareWindow
{
    static void CheckAnalysis()
    {
        static Activity Make(string name, params double[] watts)
        {
            var a = new Activity(name);
            for (int i = 0; i < watts.Length; i++)
            {
                var point = new ActivityPoint(i);
                point.Set(Metric.Power, watts[i]);
                a.Add(point);
            }
            a.Complete();
            return a;
        }
        static bool Near(double x, double y) => Math.Abs(x - y) < .00001;
        const double gap = double.NaN;
        var limits = new TestLimits(2, 0, 40, 50, 200);
        var baseline = Make("Reference", 100, 200, 300, 400, 500);
        var meter = Make("Watch", 101, 202, 303, 404, 505);
        var data = Comparison.Build([baseline, meter], Metric.Power, Alignment.Elapsed, 0);
        var stats = new SensorAnalysis(data, 1, 0, 5, limits);
        Expect(stats.InTolerance == 40 && Near(stats.Rmse, Math.Sqrt(11)) && stats.P95 == 5, "threshold, RMSE, P95");
        Expect(Near(stats.Lower, 3 - 1.96 * Math.Sqrt(2.5)) && Near(stats.Upper, 3 + 1.96 * Math.Sqrt(2.5)), "limits");
        Expect(Near(stats.Correlation, 1) && Near(stats.Drift, 4), "correlation and drift");
        Expect(stats.Bands.Count == 5 && stats.Bands.Sum(b => b.Count) == 5, "reference bin edges");
        Expect(new SensorAnalysis(data, 1, 0, 5, limits with { Relative = 1 }).InTolerance == 100, "relative threshold inclusive");
        Expect(stats.Efforts.Last() == new BestEffort(5, 0, 303) && Near(stats.Work, 1.515), "contiguous effort and kJ");
        Expect(stats.Zones.SequenceEqual([1, 0, 0, 1, 0, 3]), "FTP percentages");
        Expect(new SensorAnalysis(Comparison.Build([baseline], Metric.Power, Alignment.Points, 0), 0, 0, 5, limits)
            .Efforts.Count == 0, "untimed data excluded from duration metrics");

        baseline = Make("Test <ref>", 100, 100, 100, 100, 100, 100, gap, 100, 100, 100, 100, 100);
        meter = Make("=Watch, one", 100, 190, 100, gap, gap, 100, gap, 0, 0, 100, 100, gap);
        data = Comparison.Build([baseline, meter], Metric.Power, Alignment.Elapsed, 0);
        var report = new TestReport(data, 0, 12, limits, [0, 0]);
        stats = report.Results[1];
        Expect(stats.Expected == 11 && Near(stats.Missing, 300.0 / 11) && stats.LongestGap == 2, "reference coverage");
        Expect(stats.Spikes == 1 && stats.Zeros == 2 && report.Events.Length == 4, "events and grouped runs");
        Expect(double.IsNaN(stats.Correlation) && stats.Efforts.Count == 1, "constant signal and rolling gaps");
        Expect(double.IsNaN(new SensorAnalysis(data, 1, 3, 5, limits).Lower), "no pair");
        Expect(double.IsNaN(new SensorAnalysis(data, 1, 0, 1, limits).Upper), "one pair");
        report.ExportEvents("TestRides/events.csv");
        report.ExportHtml("TestRides/report.html", "<script>Test & report</script>");
        report.ExportPdf("TestRides/report.pdf", "Intervals and dropouts. Test °C · Δ and ≤ signs.");
        Expect(File.ReadAllBytes("TestRides/report.pdf").AsSpan().StartsWith("%PDF-"u8), "standalone PDF");
        var html = File.ReadAllText("TestRides/report.html");
        Expect(html.Contains("&lt;script&gt;") && !html.Contains("<ref>"), "escape report text");
        Expect(html.Contains("Bland-Altman") && html.Contains("Difference from reference") && html.Contains("Flagged events (4)") &&
            html.Contains("data:image/svg+xml;base64,") && html.Contains("Isolated spike"), "graphs and event log embedded in report");
        var events = File.ReadAllLines("TestRides/events.csv");
        Expect(events.Length == 5 && events[1].StartsWith("\"'=Watch, one\""), "event export and spreadsheet safety");
        var target = Enumerable.Range(0, 900).Select(i => Math.Round(180 + (i / 60 % 4) * 38 + Math.Sin(i * .13) * 9)).ToArray();
        baseline = Make("Bench trainer", target);
        var crank = Make("Crank spider", target.Select((p, i) => i is >= 95 and <= 98 ? gap :
            Math.Round(1.012 * p + 3 * Math.Cos(i * .5) + (i == 200 ? 72 : 0))).ToArray());
        var pedals = Make("Dual pedals", target.Select((p, i) => i is 410 or 411 ? 0 :
            Math.Round(1.021 * p + Math.Sin(i * .47) * 2 + i * .003)).ToArray());
        data = Comparison.Build([baseline, crank, pedals], Metric.Power, Alignment.Elapsed, 0);
        var window = new AnalysisWindow(data, 0, 900, [0, 0, 0], TestLimits.Default(Metric.Power), "Bench test");
        window.Report.ExportPdf("TestRides/bench.pdf", "Simulated bench test. Warm-up followed by one-minute steps.");
        window.Report.ExportHtml("TestRides/bench.html", "Simulated bench test. Warm-up followed by one-minute steps.");
        MainWindow.Render(window, "analysis", 1024, 685);
        MainWindow.Render(window, "results", 1100, 850);
        window.Pages.SelectedItem = window.PlotTab;
        MainWindow.Render(window, "scatter", 1024, 685);
        window.Agreement.IsChecked = true;
        window.Agreement.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        MainWindow.Render(window, "agreement", 1024, 685);
        window.Pages.SelectedItem = window.PowerTab;
        MainWindow.Render(window, "efforts", 1024, 685);
        window.Pages.SelectedItem = window.EventsTab;
        MainWindow.Render(window, "events", 1024, 685);
        window.JumpButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Expect(window.FocusRange == (85, 109), "jump to missing data with context");
        CheckReportCases();
    }

    static void CheckReportCases()
    {
        static Activity Source(string name, Func<int, double> sample, int length = 60)
        {
            var source = new Activity(name);
            for (int i = 0; i < length; i++)
            {
                var point = new ActivityPoint(i);
                point.Set(Metric.Power, sample(i));
                source.Add(point);
            }
            source.Complete();
            return source;
        }
        var sensors = new[] { Source("Hidden source", _ => 999), Source("Crank", i => i < 30 ? 120 : double.NaN),
            Source("Reference", i => i < 30 ? double.NaN : 140) };
        var settings = new FieldVisibility();
        settings.SetOverride(sensors[0].Name, Metric.Power, false);
        var unpaired = Comparison.Build(sensors, Metric.Power, Alignment.Points, 2, settings);
        var limits = TestLimits.Default(Metric.Power);
        unpaired.Chart.SetColor(1, "C325AC");
        try
        {
            var report = new TestReport(unpaired, 10, 40, limits, [0, 0, 0]);
            report.ExportHtml("TestRides/no-pairs.html", "Points only.");
            report.ExportPdf("TestRides/no-pairs.pdf", "Points only.");
            var html = File.ReadAllText("TestRides/no-pairs.html");
            Expect(html.Contains("Point 11") && html.Contains("Point 40") && html.Contains("#C325AC") &&
                html.Contains("No paired readings") && !html.Contains("Hidden source") && !html.Contains("Power zones") &&
                !html.Contains("Bland-Altman"), "selected interval, custom colour, visibility and unpaired point data");
        }
        finally { unpaired.Chart.SetColor(1, null); }
        var single = Comparison.Build([sensors[2]], Metric.Power, Alignment.Clock, 0);
        var one = new TestReport(single, 40, 41, limits, [0]);
        one.ExportPdf("TestRides/single.pdf", "One second of data.");
        one.ExportHtml("TestRides/single.html", "");
        var singleHtml = File.ReadAllText("TestRides/single.html");
        Expect(!singleHtml.Contains("Difference from reference") && singleHtml.Contains("Best sustained power"), "single-source export");
        // Exercise long labels, page breaks, a point gap and an isolated spike inside a long interval.
        var eight = Enumerable.Range(0, 8).Select(i =>
            Source($"Test {i + 1} · Épreuve - long equipment label for sensor {i + 1}",
                t => i == 1 && t % 30 == 5 ? double.NaN : i == 2 && t == 403 ? 405 : 155 + i + t % 10, 3660)).ToArray();
        var many = Comparison.Build(eight, Metric.Power, Alignment.Elapsed, 0);
        var book = new TestReport(many, 0, 3660, limits, new int[8]);
        book.ExportPdf("TestRides/long.pdf", new string('Z', 400) + "\n" + string.Join("\n", Enumerable.Repeat("Long notes for the test.", 64)));
        Expect(book.Events.Length > 100, "many-event report");
        book.ExportHtml("TestRides/long.html", "");
        Expect(File.ReadAllText("TestRides/long.html").Contains("Showing the first 100"), "long event log links to full CSV");
        TestReport.CheckTrace();
    }
}

sealed partial class TestReport
{
    internal static void CheckTrace()
    {
        var rows = Enumerable.Range(0, 100000).Select(i => new[] { i == 13 ? 1d : i == 15 ? 700d : i == 17 ? double.NaN : 120d }).ToList();
        var trace = new Trace(rows, 5, rows.Count - 1, 0);
        if (trace.Points.Count > 5600 || trace.Low != 1 || trace.High != 700 || trace.Points[0].Index != 5 ||
            trace.Points[^1].Index != rows.Count - 2 || trace.Points.First(p => p.Index > 17).LastGap != 17)
            throw new InvalidOperationException("Graph sampling lost a gap, endpoint or extremum.");
    }
}
