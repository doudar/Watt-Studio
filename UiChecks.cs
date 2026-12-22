using Avalonia.VisualTree;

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

    void CheckSensorColors()
    {
        Verify(Enumerable.Range(0, n).Select(i => session.ColorAt(i).Hex)
            .SequenceEqual(["E12535", "165DE2", "F5C400"]), "default sensor order");
        var yellow = session.ColorAt(2);
        Verify(yellow.NeedsOutline && yellow.Text.Color != yellow.Stroke.Color, "readable yellow labels and trace");
        Verify(SensorColor.Parse("#ABC") == null && SensorColor.Parse("#12345G") == null
            && SensorColor.Parse("FF123456") == null, "reject malformed and alpha colors");
        var cadence = session.For(Metric.Cadence);
        session.SetColor(0, "#12ab34");
        try
        {
            Rebuild();
            var color = session.ColorAt(0);
            Verify(color.Hex == "12AB34" && color.Stroke.Color == Color.Parse("#12AB34"), "normalized sensor color");
            Verify(cadence.ColorAt(0).Hex == color.Hex && Graph.Data.ColorAt(0).Hex == color.Hex
                && panes.ExtraPlots.All(p => p.Data.ColorAt(0).Hex == color.Hex), "color shared by existing field charts");
            var buttons = Cards.GetVisualDescendants().OfType<Button>().Where(b => b.Name == "SensorColorButton").ToArray();
            Verify(buttons.Length == n && buttons[0].Content is Border { Background: ISolidColorBrush chip }
                && chip.Color == color.Stroke.Color, "one color swatch per sensor with exact stroke");
            Verify(cells[0][0].Foreground is ISolidColorBrush text && text.Color == color.Text.Color,
                "reference table uses readable sensor text");
            Verify(new Ride([.. session.Names], session.Start).ColorAt(0).Hex == color.Hex, "same sensor restores its override");
            var reordered = new Ride([session.Names[2], session.Names[0]], session.Start);
            reordered.InheritColors(session);
            Verify(reordered.ColorAt(0).Hex == yellow.Hex && reordered.ColorAt(1).Hex == color.Hex
                && reordered.For(Metric.Cadence).ColorAt(0).Hex == yellow.Hex,
                "default and custom colors stay with retained sensors after reorder and removal");
            session.SetColor(0, "FFFFFF");
            var white = session.ColorAt(0);
            Verify(white.NeedsOutline && white.Stroke.Color == Color.Parse("#FFFFFF")
                && white.Text.Color is { R: < 118, G: < 118, B: < 118 }, "white trace keeps an outline and dark labels");
        }
        finally
        {
            session.SetColor(0, null);
            Rebuild();
        }
        Verify(cadence.ColorAt(0).Hex == "E12535" && new Ride([.. session.Names], session.Start).ColorAt(0).Hex == "E12535"
            && session.ColorAt(1).Hex == "165DE2", "reset restores default across fields without changing peers");
    }

    void CheckDashboardPanes()
    {
        void ShowSensor(int i, bool show)
        {
            var toggle = Cards.Children[i].GetVisualDescendants().OfType<CheckBox>().Single();
            toggle.IsChecked = show;
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        panes.SetCount(2);
        panes.Select(1, Metric.Cadence);
        Verify(Graph.Data == session && panes.ExtraPlots.Single().Data == session.For(Metric.Cadence),
            "independent metric selection in second pane");
        Graph.Difference = true;
        ShowSensor(0, false);
        Verify(Graph.Reference == 1 && !Table.Children[1].IsVisible && Graph.VisibleSeries!.SequenceEqual([false, true, true])
            && panes.ExtraPlots.Single().VisibleSeries!.SequenceEqual([false, true, true]), "hide reference across panes and table");
        ShowSensor(1, false);
        Verify(!Graph.Difference && Graph.Reference == 2 && !Views.Children[1].IsEnabled, "difference needs two visible sensors");
        ShowSensor(2, false);
        Verify(Waiting.IsVisible && !Graph.VisibleSeries!.Contains(true) && fields.Length == 3 && session.Rows[0].All(double.IsFinite),
            "hiding every sensor retains fields and raw readings");
        for (int i = 0; i < n; ++i) ShowSensor(i, true);
        Verify(!Waiting.IsVisible && Graph.VisibleSeries!.All(v => v) && Table.Children.All(row => row.IsVisible),
            "show sensors again without reloading");

        panes.SetCount(1);
        panes.Select(0, Metric.Heart);
        Verify(selected == Metric.Heart && Graph.Reference == 1 && Graph.Data == session.For(Metric.Heart),
            "one heart rate pane follows its only sensor");
        panes.Select(0, Metric.Power);
        Render(this, "power-pane", 1440, 960);
        Verify(panes.ExtraPlots.Count == 0 && Graph.Data == session && ((Control)Graph).Bounds.Height >= ChartScroll.Bounds.Height - 2,
            "one power pane fills the chart viewport");
        panes.SetCount(null);
    }

    void CheckUi()
    {
        Verify(fields.Contains(Metric.Power) && fields.Contains(Metric.Cadence) && fields.Contains(Metric.Heart), "starter charts");
        Verify(panes.ExtraPlots.Count == fields.Length - 1, "all visible live fields charted");
        CheckSensorColors();
        CheckDashboardPanes();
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
        var plot = panes.ExtraPlots.First();
        plot.Selection = (10, 70); plot.Changed!();
        Verify(Graph.Selection == (10, 70) && panes.ExtraPlots.All(p => p.Bounds == (10, 70)), "linked interval selection");
        plot.Selection = null; plot.Changed!();
        visibility.SetOverride(name, Metric.Power, null);
        Rebuild();
        Verify(!fields.Contains(Metric.Power) && selected != Metric.Power, "hidden field removed from charts and table");
        visibility.SetGlobal(Metric.Power, true);
        Rebuild();
        panes.Select(0, Metric.Power);
        Verify(Graph.VisibleSeries!.All(v => v), "inherit visible power");
        customized = true;
        foreach (var m in fields) visibility.SetGlobal(m, false);
        Rebuild();
        Verify(fields.Length == 0 && Graph.VisibleSeries!.All(v => !v) && panes.ExtraPlots.Count == 0
            && cards.All(c => c.readings.Count == 0) && Waiting.IsVisible, "hide all fields");
        foreach (var m in new[] { Metric.Power, Metric.Cadence, Metric.Heart }) visibility.SetGlobal(m, true);
        customized = false;
        Rebuild();
        Verify(fields.Length == 3 && !Graph.Difference && Graph.VisibleSeries!.All(v => v), "restore default field display");
    }
}
