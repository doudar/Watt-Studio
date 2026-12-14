using static WattStudio.Theme;

namespace WattStudio;

partial class MainWindow
{
    readonly FieldVisibility visibility = new(false);
    readonly List<Plot> extraPlots = [];
    Metric selected = Metric.Power;
    Metric? preferred;
    Metric[] fields = [];
    int channelCount;
    bool customized;
    bool Shown(int i, Metric field) => session.Has(i, field) && visibility.Visible(session.Names[i], field);
    int CountChannels() => session.Metrics.Sum(m => Enumerable.Range(0, n).Count(i => session.Has(i, m)));
    static string Caption(Metric m) => m == TelemetryMetrics.LeftPower || m == TelemetryMetrics.RightPower ? m.Name + " (derived)" : m.Name;
    void FieldsClick(object? sender, RoutedEventArgs e) => EditFields(null);
    async void EditFields(int? index)
    {
        var fieldsForSource = session.Metrics.Where(m => index == null || session.Has(index.Value, m));
        var picker = new FieldPicker(this, visibility, fieldsForSource, index.HasValue ? session.Names[index.Value] : null);
        picker.Edited += () => customized = true;
        await picker.ShowDialog(this);
        Rebuild();
    }
    void MetricClick(object? sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { Placement = PlacementMode.Bottom, MaxHeight = 420 };
        foreach (var m in fields)
        {
            var item = new MenuItem { Header = m.ToString().Replace("_", "__"), ToggleType = MenuItemToggleType.Radio, IsChecked = m == selected, Padding = new Thickness(8, 5, 14, 5) };
            item.Click += (_, _) => FocusField(m);
            menu.Items.Add(item);
        }
        if (fields.Length > 0) menu.Items.Add(new Separator());
        var choose = new MenuItem { Header = "Choose fields…" };
        choose.Click += FieldsClick; menu.Items.Add(choose);
        menu.Open(LiveMetric);
    }
    void FocusField(Metric m)
    {
        preferred = selected = m;
        Rebuild();
        ChartScroll.ScrollToHome();
    }
    void ConfigureFields()
    {
        channelCount = CountChannels();
        int[] indices = Enumerable.Range(0, n).ToArray();
        var available = session.Metrics.OrderBy(m => m == Metric.Power ? 0 : m == Metric.Heart ? 1 : m == Metric.Cadence ? 2 : 3)
            .ThenBy(m => m.Name).ToArray();
        // A sensor outside the three starter fields (e.g. a speed beacon)
        // should still have a useful card on first connection.
        if (!customized)
            foreach (int i in indices)
                if (!available.Any(m => Shown(i, m)) && available.FirstOrDefault(m => session.Has(i, m)) is Metric first)
                    visibility.SetGlobal(first, true);
        fields = available.Where(m => indices.Any(i => Shown(i, m))).ToArray();
        // Some devices send battery status before their first measurement.
        // Prefer a measured signal until the user explicitly picks a field.
        selected = preferred != null && fields.Contains(preferred)
            ? preferred : fields.FirstOrDefault(m => m != TelemetryMetrics.Battery) ?? fields.FirstOrDefault() ?? Metric.Power;
        Graph.Data = session.For(selected);
        Graph.LiveUnit = selected.Unit;
        Graph.VisibleSeries = indices.Select(i => Shown(i, selected)).ToArray();
        if (!Graph.VisibleSeries.ElementAtOrDefault(Graph.Reference))
            Graph.Reference = Math.Max(0, Array.FindIndex(Graph.VisibleSeries, x => x));
        if (Graph.VisibleSeries.Count(x => x) < 2) Graph.Difference = false;
        LiveMetric.Content = new TextBlock
        {
            Text = fields.Length > 0 ? selected + "   ▾" : "Fields   ▾",
            MaxWidth = 140,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        ToolTip.SetTip(LiveMetric, fields.Length > 0 ? selected + " · Choose the comparison field" : "Choose fields");
        StatsTitle.Text = fields.Length > 0 ? "COMPARISON   /   " + Caption(selected) + (selected.Unit == "" ? "" : "  (" + selected.Unit + ")") : "COMPARISON";
        MorePlots.Children.Clear(); extraPlots.Clear();
        Graph.CursorMoved = SyncCursor;
        foreach (var m in fields.Where(m => m != selected))
        {
            var header = new Button
            {
                Content = Caption(m) + "  (" + m.Unit + ")   ↑",
                HorizontalAlignment = HorizontalAlignment.Left,
                Classes = { "Ghost" },
                Padding = new Thickness(4, 3, 5, 3),
            };
            ToolTip.SetTip(header, "Compare this field in the main chart and table");
            header.Click += (_, _) => FocusField(m);
            MorePlots.Children.Add(new Border { Child = header, BorderBrush = WattStudio.Theme.Grid, BorderThickness = new Thickness(0, 1, 0, 0) });
            var plot = new Plot { Data = session.For(m), VisibleSeries = indices.Select(i => Shown(i, m)).ToArray(), LiveUnit = m.Unit };
            plot.CursorMoved = SyncCursor;
            plot.Changed = () => { Graph.Selection = plot.Selection; Refresh(); };
            extraPlots.Add(plot); MorePlots.Children.Add(plot);
        }
        ResizeCharts();
    }
    void SyncCursor(Plot sender, int? point)
    {
        foreach (var plot in extraPlots.Prepend(Graph))
            if (plot != sender) { plot.LinkedTime = point; plot.InvalidateVisual(); }
    }
    void ChartSizeChanged(object? sender, SizeChangedEventArgs e) => ResizeCharts();
    void ResizeCharts()
    {
        var height = Math.Max(100, ChartScroll.Bounds.Height - 1);
        // Fit whole graphs in the viewport. Keep the traces readable on small screens.
        int visible = Math.Min(extraPlots.Count + 1, Math.Max(1, (int)((height + 28) / 185)));
        Graph.Height = Math.Floor((height - (visible - 1) * 28) / visible);
        foreach (var plot in extraPlots) plot.Height = Graph.Height;
    }
    void UpdatePlots()
    {
        foreach (var plot in extraPlots)
        {
            plot.Selection = Graph.Selection;
            plot.Span = Graph.Span;
            plot.Smoothing = Graph.Smoothing;
            plot.InvalidateVisual();
        }
    }
    void AddReadings(StackPanel box, int i)
    {
        var readings = new Dictionary<Metric, TextBlock>();
        var color = session.ColorAt(i).Text;
        foreach (var m in fields.Where(m => Shown(i, m)).OrderBy(m => m != selected))
        {
            bool primary = readings.Count == 0;
            var line = new DockPanel { Margin = new Thickness(0, primary ? 3 : 0, 0, 1) };
            var value = Label("—", primary ? 21 : 14, color, FontWeight.SemiBold);
            value.FontFamily = Mono; readings.Add(m, value);
            DockPanel.SetDock(value, Dock.Right); line.Children.Add(value);
            var title = Label(Caption(m), 12, Sub); ToolTip.SetTip(title, Caption(m)); title.Margin = new Thickness(0, 0, 4, 0);
            line.Children.Add(title);
            box.Children.Add(line);
        }
        var state = Label("", 12, Sub); state.Margin = new Thickness(0, 4, 0, 2); box.Children.Add(state);
        cards.Add((readings, state));
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        void ActionButton(string name, Action callback)
        {
            var button = new Button
            {
                Classes = { "Ghost" },
                Padding = new Thickness(4, 2, 5, 2),
                FontSize = 12,
                Content = name,
                Margin = new Thickness(0, 0, 6, 0)
            };
            button.Click += (_, _) => callback();
            actions.Children.Add(button);
        }
        ActionButton("Fields", () => EditFields(i));
        ActionButton("Details", () => ShowDetails(i));
        box.Children.Add(actions);
    }
    static string ValueText(Metric m, double x) => Format(x, m == Ride.Latitude || m == Ride.Longitude ? "0.######" : m == Metric.Distance ? "0.###" : "0.#") + " " + m.Unit;
    void UpdateCards()
    {
        for (int i = 0; i < n; i++)
        {
            var (readings, state) = cards[i];
            if (review)
            {
                var (first, end) = Graph.Bounds;
                foreach (var (m, label) in readings)
                {
                    var stats = session.For(m).Compare(i, i, first, end);
                    label.Text = stats.Count == 0 ? "—" : ValueText(m, stats.Average);
                    ToolTip.SetTip(label, $"Mean of {stats.Count} values in the visible interval");
                }
                state.Text = readings.Count == 0 ? "No visible fields" : "Interval averages";
                continue;
            }
            var meter = meters[i];
            var latest = meter.Latest;
            var color = session.ColorAt(i).Text;
            foreach (var (m, label) in readings)
            {
                if (!latest.TryGetValue(m, out var reading)) { label.Text = "—"; continue; }
                bool stale = !reading.Fresh;
                label.Text = stale && m != TelemetryMetrics.Battery ? "—" : ValueText(m, reading.Value) + (stale ? " *" : "");
                label.Foreground = stale ? Warning : color;
                ToolTip.SetTip(label, $"{Caption(m)} · Last {ValueText(m, reading.Value)} · {reading.Age:0.0} s ago");
            }
            state.Text = demo ? "Simulated" : meter.Source.Kind + "   ·   " +
                (meter.Fresh ? "Live" : meter.Connected && latest.Count > 0 ? "No recent data" : meter.Status);
            state.Foreground = demo ? Sub : meter.Fresh ? Success : Warning;
            ToolTip.SetTip(state, $"{meter.Source.Key}   {meter.Details}");
        }
        RecordButton.IsEnabled = Recording || review || meters.Any(m => m.Fresh || m.Connected);
    }
}
