namespace WattStudio;

partial class MainWindow
{
    void CheckEarlierRides()
    {
        var paths = new[] { "CrankDelta", "MeterScope" }
            .Select(name => Path.Combine(Documents, name, "Recordings")).ToArray();
        var openedPaths = new List<string>();
        Verify(EarlierRideLink([], openedPaths.Add) == null, "no earlier ride link without old folders");
        foreach (var path in paths)
        {
            var single = EarlierRideLink([path], openedPaths.Add)!;
            Verify(single.Content is "Open earlier ride…" && single.Flyout == null, "one unbranded earlier ride link");
            single.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Verify(openedPaths.SequenceEqual(paths), "each earlier folder opens directly when found alone");
        openedPaths.Clear();
        var link = EarlierRideLink(paths, openedPaths.Add)!;
        Verify(link.Content is "Open earlier ride  ▾", "one welcome action for both earlier folders");
        var choices = ((MenuFlyout)link.Flyout!).ItemsSource!.Cast<MenuItem>().ToArray();
        Verify(choices.Length == 2 && !Equals(choices[0].Header, choices[1].Header), "earlier folder choices are distinct");
        foreach (var item in choices) item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Verify(openedPaths.SequenceEqual(paths), "menu keeps earlier recording locations intact");
        Verify(earlier.Length == 0 ? EarlierRideSlot.Content == null : EarlierRideSlot.Content is Button,
            "welcome screen includes at most one earlier ride shortcut");
    }

    void CheckUi()
    {
        Verify(fields.Contains(Metric.Power) && fields.Contains(Metric.Cadence) && fields.Contains(Metric.Heart), "starter charts");
        Verify(extraPlots.Count == fields.Length - 1, "all visible live fields charted");
        var picker = new FieldPicker(this, visibility, session.Metrics, null);
        Render(picker, "fields", 594, 622);
        Render(new FieldPicker(this, visibility, session.Metrics.Where(m => session.Has(0, m)), session.Names[0]), "overrides", 594, 622);
        Render(Inspector(0), "sensor-details", 754, 532);
        var discovered = new List<Metric> { Metric.Power };
        var liveList = new FieldPicker(this, visibility, discovered, null);
        discovered.Add(Metric.Heart);
        liveList.RefreshFields();
        Verify(liveList.FieldCount == 2, "field picker receives new metrics");
        var name = session.Names[0];
        visibility.SetGlobal(Metric.Power, false);
        visibility.SetOverride(name, Metric.Power, true);
        Rebuild();
        Verify(Graph.VisibleSeries!.SequenceEqual([true, false, false]), "individual source overrides global hidden power");
        var plot = extraPlots.First();
        plot.Selection = (10, 70); plot.Changed!();
        Verify(Graph.Selection == (10, 70) && extraPlots.All(p => p.Bounds == (10, 70)), "linked interval selection");
        plot.Selection = null; plot.Changed!();
        visibility.SetOverride(name, Metric.Power, null);
        Rebuild();
        Verify(!fields.Contains(Metric.Power) && selected != Metric.Power, "hidden field removed from charts and table");
        visibility.SetGlobal(Metric.Power, true);
        FocusField(Metric.Power);
        Verify(Graph.VisibleSeries!.All(v => v), "inherit visible power");
        customized = true;
        foreach (var m in fields) visibility.SetGlobal(m, false);
        Rebuild();
        Verify(fields.Length == 0 && Graph.VisibleSeries!.All(v => !v) && extraPlots.Count == 0
            && cards.All(c => c.readings.Count == 0) && Waiting.IsVisible, "hide all fields");
        foreach (var m in new[] { Metric.Power, Metric.Cadence, Metric.Heart }) visibility.SetGlobal(m, true);
        customized = false;
        Rebuild();
        Verify(fields.Length == 3 && !Graph.Difference && Graph.VisibleSeries!.All(v => v), "restore default field display");
    }
}
