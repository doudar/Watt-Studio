using static WattStudio.Theme;

namespace WattStudio;

partial class MainWindow
{
    readonly FieldVisibility visibility = new(false);
    readonly ChartPanes panes;
    readonly HashSet<string> hiddenSensors = [];
    Metric selected = Metric.Power;
    Metric[] fields = [];
    int channelCount;
    bool customized;
    bool FieldVisible(int i, Metric field) => session.Has(i, field) && visibility.Visible(session.Names[i], field);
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
    void ConfigureFields()
    {
        channelCount = CountChannels();
        int[] indices = Enumerable.Range(0, n).ToArray();
        // Some devices send battery status before their first measurement.
        var available = session.Metrics.OrderBy(m => m == TelemetryMetrics.Battery)
            .ThenBy(m => m == Metric.Power ? 0 : m == Metric.Heart ? 1 : m == Metric.Cadence ? 2 : 3)
            .ThenBy(m => m.Name).ToArray();
        // A sensor outside the three starter fields (e.g. a speed beacon)
        // should still have a useful card on first connection.
        if (!customized)
            foreach (int i in indices)
                if (!available.Any(m => FieldVisible(i, m)) && available.FirstOrDefault(m => session.Has(i, m)) is Metric first)
                    visibility.SetGlobal(first, true);
        // Keep pane choices and card readings intact when a trace is hidden.
        fields = available.Where(m => indices.Any(i => FieldVisible(i, m))).ToArray();
        selected = panes.Configure(fields, (plot, field) =>
        {
            plot.Data = session.For(field);
            plot.LiveUnit = field.Unit;
            plot.VisibleSeries = indices.Select(i => FieldVisible(i, field) && !hiddenSensors.Contains(session.Names[i])).ToArray();
        });
        var shown = Graph.VisibleSeries!;
        if (!shown.ElementAtOrDefault(Graph.Reference))
            Graph.Reference = Math.Max(0, Array.FindIndex(shown, x => x));
        if (shown.Count(x => x) < 2) Graph.Difference = false;
        StatsTitle.Text = fields.Length > 0 ? "COMPARISON   /   " + Caption(selected) + (selected.Unit == "" ? "" : "  (" + selected.Unit + ")") : "COMPARISON";
    }
    void AddReadings(StackPanel box, int i)
    {
        var readings = new Dictionary<Metric, TextBlock>();
        var color = session.ColorAt(i).Text;
        foreach (var m in fields.Where(m => FieldVisible(i, m)).OrderBy(m => m != selected))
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
        var actions = new DockPanel();
        var sensor = session.Names[i];
        var toggle = ChartPanes.SensorToggle(sensor, !hiddenSensors.Contains(sensor), show =>
        {
            if (show) hiddenSensors.Remove(sensor); else hiddenSensors.Add(sensor);
            Rebuild();
        });
        DockPanel.SetDock(toggle, Dock.Right);
        actions.Children.Add(toggle);
        void ActionButton(string name, Action callback)
        {
            var button = new Button
            {
                Classes = { "Ghost" },
                HorizontalAlignment = HorizontalAlignment.Left,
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
        if (!opened && meters[i].Source.Kind == "BLE")
        {
            var drops = new Button { Name = "BleDiagnostics", Content = "BLE drops", Classes = { "Compact" },
                Margin = new Thickness(0, 4, 0, 1) };
            ToolTip.SetTip(drops, "Check Bluetooth disconnects and power gaps, or save a diagnostic report");
            drops.Click += async (_, _) => await new BleWindow(recorder, i).ShowDialog(this);
            box.Children.Add(drops);
        }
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
