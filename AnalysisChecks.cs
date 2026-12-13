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
        var html = File.ReadAllText("TestRides/report.html");
        Expect(html.Contains("&lt;script&gt;") && !html.Contains("<ref>"), "escape report text");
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
        MainWindow.Render(window, "analysis", 1024, 685);
        MainWindow.Render(window, "results", 1100, 850);
        window.Pages.SelectedItem = window.PlotTab;
        MainWindow.Render(window, "scatter", 1024, 685);
        window.Agreement.IsChecked = true;
        window.Agreement.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        MainWindow.Render(window, "agreement", 1024, 685);
        window.Pages.SelectedItem = window.PowerTab;
        MainWindow.Render(window, "efforts", 1024, 685);
        window.Pages.SelectedItem = window.EventsTab;
        MainWindow.Render(window, "events", 1024, 685);
        window.JumpButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Expect(window.FocusRange == (85, 109), "jump to missing data with context");
    }
}
