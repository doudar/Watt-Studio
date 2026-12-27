#if BROWSER
using System.IO.Compression;
using System.Text.Json;
using Palette = WattStudio.Theme;

namespace WattStudio;

sealed class LiveView : StudioWindow
{
    sealed class Sensor(string id, string name, int wheel)
    {
        public readonly Meter Meter = new(new Source(name, id));
        public readonly int Wheel = wheel;
        public readonly TextBlock Name = Heading(name);
        public GattDecoder Decoder = new(wheel);
        public readonly TextBlock Status = Hint("");
        public readonly TextBlock Values = new() { FontFamily = Palette.Mono, FontSize = 13, TextWrapping = TextWrapping.Wrap };
        public readonly Button Retry = new() { Content = "Reconnect", Classes = { "Compact" } };
        public readonly Button Remove = new() { Content = "Remove", Classes = { "Ghost" } };
        public readonly Button Fields = new() { Content = "Fields", Classes = { "Compact" } };
        public readonly Button Drops = new() { Name = "BleDiagnostics", Content = "BLE drops", Classes = { "Compact" } };
        public bool Show = true;
        public bool Lost;
    }

    readonly List<Sensor> sensors = [];
    readonly Recorder recorder = new();
    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(180) };
    readonly FieldVisibility visibility = new(false);
    readonly Button add = new() { Content = "Add sensor", Name = "AddSensor" };
    readonly Button record = new() { Content = "Record", Name = "Record", Classes = { "Primary" } };
    readonly Button save = new() { Content = "Download ZIP", Name = "DownloadRecording" };
    readonly Button review = new() { Content = "Review recording", Name = "ReviewRecording", Classes = { "Primary" } };
    readonly Button fields = new() { Content = "Fields", Classes = { "Compact" } };
    readonly CheckBox all = new() { Content = "Show all BLE devices" };
    readonly TextBox wheel = new() { Text = "2105", MaxLength = 4, Width = 65 };
    readonly StackPanel options = new() { Spacing = 5, Margin = new Thickness(0, 8, 0, 0) };
    readonly StackPanel cards = new() { Spacing = 8 };
    readonly ChartPanes panes;
    readonly Plot graph = new() { Span = 60 };
    readonly TextBlock duration = new() { FontFamily = Palette.Mono, FontSize = 18, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock heading = Heading("SENSORS");
    readonly TextBlock help = Hint("");
    readonly TextBlock waiting = Hint("");
    readonly TextBlock note = Hint("");
    readonly Border emptyCard = Card(Hint("Add one sensor at a time. If a device is missing, try Show all BLE devices. Set the wheel size before adding a speed sensor."));
    readonly string folder = Path.Combine(Path.GetTempPath(), "watt-" + Guid.NewGuid().ToString("N"));
    Metric[] shown = [];
    Metric selected = Metric.Power;
    bool picking, stopped, customized;
    int nextWheel, fieldCount = -1;
    string problem = "", adapter = "", pickerHint = "";
    static TextBlock Heading(string text) => new() { Text = text, Classes = { "SectionTitle" } };
    static TextBlock Hint(string text) => new() { Text = text, Classes = { "Help" }, TextWrapping = TextWrapping.Wrap };
    static Border Card(Control child) => new() { Classes = { "Panel" }, Padding = new Thickness(14), Child = child };
    static StackPanel Line() => new() { Spacing = 8, Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    static void DockAt(DockPanel parent, Control child, Dock dock)
    {
        DockPanel.SetDock(child, dock);
        parent.Children.Add(child);
    }

    public LiveView()
    {
        Title = "Bluetooth recording";
        MinWidth = 720;
        MinHeight = 490;
        foreach (var m in new[] { Metric.Power, Metric.Cadence, Metric.Heart, Metric.Running, Metric.Steps,
            TelemetryMetrics.Speed, TelemetryMetrics.Battery, TelemetryMetrics.LeftPower, TelemetryMetrics.RightPower })
            visibility.SetGlobal(m, true);
        var layout = new DockPanel { Margin = new Thickness(16) };
        Content = layout;
        var toolbar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var buttons = Line();
        buttons.Children.Add(add);
        buttons.Children.Add(record);
        buttons.Children.Add(save);
        buttons.Children.Add(review);
        DockAt(toolbar, buttons, Dock.Right);
        toolbar.Children.Add(duration);
        DockAt(layout, toolbar, Dock.Top);
        note.Margin = new Thickness(0, 10, 0, 0);
        DockAt(layout, note, Dock.Bottom);
        var left = new DockPanel { Width = 268, Margin = new Thickness(0, 0, 12, 0) };
        var sensorsHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockAt(sensorsHeader, fields, Dock.Right);
        sensorsHeader.Children.Add(heading);
        DockAt(left, sensorsHeader, Dock.Top);
        options.Children.Add(all);
        var circumference = Line();
        circumference.Children.Add(Hint("Wheel circumference"));
        circumference.Children.Add(wheel);
        circumference.Children.Add(Hint("mm"));
        ToolTip.SetTip(wheel, "For the next sensor. Use 0 to disable wheel estimates.");
        options.Children.Add(circumference);
        DockAt(left, options, Dock.Bottom);
        var list = new StackPanel { Spacing = 8 };
        list.Children.Add(emptyCard);
        list.Children.Add(cards);
        left.Children.Add(new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        DockAt(layout, left, Dock.Left);

        var panel = new DockPanel();
        var title = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var paneCount = new Button { Name = "PaneCount", Classes = { "Compact" } };
        var metric = new Button { Name = "LiveMetric", Classes = { "Compact" }, MaxWidth = 245,
            Foreground = Palette.AccentText, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8, 0) };
        DockAt(title, Heading("TELEMETRY"), Dock.Left);
        DockAt(title, paneCount, Dock.Right);
        title.Children.Add(metric);
        DockAt(panel, title, Dock.Top);
        help.Margin = new Thickness(0, 10, 0, 0);
        DockAt(panel, help, Dock.Bottom);
        waiting.HorizontalAlignment = HorizontalAlignment.Center;
        waiting.VerticalAlignment = VerticalAlignment.Center;
        waiting.MaxWidth = 320;
        waiting.TextAlignment = TextAlignment.Center;
        var morePlots = new StackPanel();
        var chartScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel { Children = { new Grid { Children = { graph, waiting } }, morePlots } }
        };
        panel.Children.Add(chartScroll);
        panes = new(graph, metric, paneCount, chartScroll, morePlots, Rebuild, Update);
        layout.Children.Add(Card(panel));

        add.Click += (_, _) =>
        {
            if (!int.TryParse(wheel.Text, out nextWheel) || (nextWheel != 0 && nextWheel is < 500 or > 4000))
            {
                Warn("Use 500–4000 mm or enter 0 to disable wheel estimates.");
                return;
            }
            picking = true;
            pickerHint = "";
            note.Text = "";
            WebBluetooth.Choose(all.IsChecked == true);
            Update();
        };
        record.Click += (_, _) => ToggleRecording();
        save.Click += (_, _) => Download();
        review.Click += async (_, _) =>
        {
            // Keep the stopped recording and raw packets available after review.
            try
            {
                var comparison = new CompareWindow();
                comparison.InheritColors(recorder.Data);
                comparison.InheritView(panes, sensors.Where(s => !s.Show).Select(s => s.Meter.Source.Label));
                comparison.AddActivities(recorder.Data.Activities());
                await comparison.ShowDialog(this);
            }
            catch (Exception error) { Warn(error.Message); }
        };
        fields.Click += (_, _) => EditFields(null);
        clock.Tick += (_, _) => Tick();
        Opened += (_, _) =>
        {
            problem = WebBluetooth.Problem();
            BeginPreview();
            if (problem.Length == 0)
            {
                WebBluetooth.WatchAdapter();
                clock.Start();
            }
        };
        Closed += (_, _) =>
        {
            clock.Stop();
            WebBluetooth.Reset();
            foreach (var sensor in sensors) sensor.Meter.Dispose();
            recorder.Dispose();
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        };
    }

    void Warn(string message)
    {
        note.Foreground = Palette.Warning;
        note.Text = message;
    }
    void BeginPreview()
    {
        recorder.Begin(sensors.Select(s => s.Meter).ToArray());
        graph.Selection = null;
        Rebuild();
    }
    void AddCard(Sensor s)
    {
        ToolTip.SetTip(s.Name, s.Meter.Source.Name);
        var swatch = SensorColorPicker.Button(this, s.Meter.Source.Name,
            () => recorder.Data.ColorAt(sensors.IndexOf(s)), hex => recorder.Data.SetColor(sensors.IndexOf(s), hex));
        swatch.Margin = new Thickness(0, 0, 8, 0);
        s.Name.VerticalAlignment = VerticalAlignment.Center;
        s.Name.TextTrimming = TextTrimming.CharacterEllipsis;
        var title = new DockPanel();
        DockAt(title, ChartPanes.SensorToggle(s.Meter.Source.Name, s.Show, show =>
        {
            s.Show = show;
            Rebuild();
        }), Dock.Right);
        DockAt(title, swatch, Dock.Left);
        title.Children.Add(s.Name);
        var actions = Line();
        actions.Children.Add(s.Fields);
        actions.Children.Add(s.Drops);
        actions.Children.Add(s.Remove);
        cards.Children.Add(Card(new StackPanel { Spacing = 5, Children = { title, s.Status, s.Values, actions, s.Retry } }));
    }
    void Attach(string id, string name)
    {
        var found = sensors.Find(s => s.Meter.Source.Key == id);
        if (found != null)
        {
            found.Decoder = new(found.Wheel);
            found.Lost = false;
            found.Meter.Status = "Connecting…";
            return;
        }
        if (sensors.Count == 8 || recorder.Saving || stopped) { WebBluetooth.Remove(id); return; }
        string unique = name;
        int suffix = 2;
        while (sensors.Any(s => s.Meter.Source.Name == unique)) unique = $"{name} ({suffix++})";
        var sensor = new Sensor(id, unique, nextWheel);
        sensor.Remove.Click += (_, _) =>
        {
            if (recorder.Saving || stopped) return;
            WebBluetooth.Remove(id);
            sensor.Meter.Dispose();
            cards.Children.RemoveAt(sensors.IndexOf(sensor));
            sensors.Remove(sensor);
            BeginPreview();
        };
        sensor.Retry.Click += (_, _) =>
        {
            sensor.Retry.IsEnabled = false;
            WebBluetooth.Retry(id);
        };
        sensor.Fields.Click += (_, _) => EditFields(sensor);
        sensor.Drops.Click += async (_, _) => await new BleWindow(recorder, sensors.IndexOf(sensor)).ShowDialog(this);
        sensors.Add(sensor);
        BeginPreview();
        AddCard(sensor);
    }
    void Drain()
    {
        // All ages in this batch refer to the same instant, even if parsing
        // thousands of queued events takes long enough to look like a gap.
        long drainedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        string batch = WebBluetooth.Drain();
        if (batch == "") return;
        using var document = JsonDocument.Parse(batch);
        foreach (var item in document.RootElement.EnumerateArray())
        {
            string id = item.GetProperty("id").GetString()!;
            string message = item.GetProperty("text").GetString()!;
            string kind = item.GetProperty("kind").GetString()!;
            if (kind == "chosen") { picking = false; continue; }
            if (kind == "adapter") { adapter = message; continue; }
            if (kind == "unselected") { pickerHint = message; continue; }
            if (kind == "issue") { Warn(message); continue; }
            if (kind == "connecting") { adapter = pickerHint = ""; Attach(id, message); continue; }
            var sensor = sensors.Find(s => s.Meter.Source.Key == id);
            if (sensor == null) continue;
            var meter = sensor.Meter;
            if (kind == "data")
            {
                var frame = sensor.Decoder.Decode(item.GetProperty("uuid").GetGuid(),
                    Convert.FromHexString(item.GetProperty("value").GetString()!), item.GetProperty("instance").GetInt32());
                recorder.ReceiveAt(meter, frame, item.GetProperty("age").GetDouble(), drainedAt);
            }
            else if (kind is "ready" or "lost")
            {
                bool established = meter.Connected;
                meter.Connected = kind == "ready";
                sensor.Lost = !meter.Connected;
                meter.Status = message;
                sensor.Retry.IsEnabled = true;
                var link = meter.Connected ? BleLink.Ready
                    : established && item.GetProperty("disconnected").GetBoolean() ? BleLink.Disconnected : BleLink.Failed;
                recorder.Link(meter, link, item.GetProperty("age").GetDouble(), drainedAt);
            }
            else if (kind == "overflow")
                recorder.Link(meter, BleLink.Overflow, item.GetProperty("age").GetDouble(), drainedAt);
        }
    }
    void Tick()
    {
        try
        {
            Drain();
            recorder.Flush();
            Update();
        }
        catch (Exception error) { Warn("Live capture error. " + error.Message); }
    }
    IEnumerable<Metric> Available(Sensor? only = null)
    {
        foreach (var s in sensors)
            if (only == null || s == only)
                foreach (var m in s.Meter.Latest.Keys) yield return m;
    }
    async void EditFields(Sensor? sensor)
    {
        var picker = new FieldPicker(this, visibility, Available(sensor).Distinct(), sensor?.Meter.Source.Label);
        picker.Edited += () => { customized = true; fieldCount = -1; };
        await picker.ShowDialog(this);
        Rebuild();
    }

    void Rebuild()
    {
        fieldCount = -1;
        Update();
    }

    bool Visible(Sensor sensor, Metric m) => visibility.Visible(sensor.Meter.Source.Label, m);
    void UpdateFields()
    {
        var count = Available().Count();
        if (fieldCount == count) return;
        fieldCount = count;
        if (!customized)
            foreach (var s in sensors)
            {
                var available = s.Meter.Latest.Keys;
                if (!available.Any(m => Visible(s, m)) && available.FirstOrDefault() is Metric first)
                    visibility.SetGlobal(first, true);
            }
        // Keep pane choices stable when the only sensor for a field is hidden.
        // Prefer measurements over a battery level read before the first packet.
        shown = sensors.SelectMany(s => s.Meter.Latest.Keys.Where(m => Visible(s, m))).Distinct()
            .OrderBy(m => Array.IndexOf(Metric.Standard, m) switch { -1 => int.MaxValue, var i => i })
            .ThenBy(m => m == TelemetryMetrics.Battery)
            .ThenBy(m => m.Name).ToArray();
        fields.IsEnabled = count > 0;
        graph.Span = stopped ? 0 : 60;
        selected = panes.Configure(shown, (plot, field) =>
        {
            plot.Data = recorder.Data.For(field);
            plot.LiveUnit = field.Unit;
            plot.VisibleSeries = sensors.Select(s => s.Show && Visible(s, field) && s.Meter.Latest.ContainsKey(field)).ToArray();
        });
    }

    void Update()
    {
        bool saving = recorder.Saving;
        duration.Text = stopped ? $"RECORDED   {Palette.Time(recorder.Data.Rows.Count)}"
            : saving ? $"● REC   {Palette.Time((int)recorder.Seconds)}" : "LIVE PREVIEW";
        duration.Foreground = saving ? Palette.AccentText : Palette.Text;
        heading.Text = $"SENSORS   {sensors.Count} / 8";
        emptyCard.IsVisible = problem == "" && sensors.Count == 0;
        add.IsVisible = !saving && !stopped;
        options.IsVisible = add.IsVisible && problem == "";
        add.IsEnabled = problem == "" && !picking && sensors.Count < 8;
        all.IsEnabled = wheel.IsEnabled = add.IsEnabled;
        save.IsVisible = review.IsVisible = stopped;
        review.IsEnabled = recorder.Data.Metrics.Any();
        record.IsVisible = !stopped;
        record.Content = saving ? "Stop" : "Record";
        record.IsEnabled = saving || !picking && sensors.Any(s => s.Meter.Connected);
        UpdateFields();
        for (int i = 0; i < sensors.Count; ++i)
        {
            var s = sensors[i];
            var meter = s.Meter;
            var latest = meter.Latest;
            s.Name.Foreground = recorder.Data.ColorAt(i).Text;
            s.Fields.IsEnabled = latest.Count > 0;
            s.Remove.IsVisible = !saving && !stopped;
            s.Retry.IsVisible = s.Lost && !stopped;
            s.Status.Text = stopped ? "Last readings" : meter.Connected && !meter.Fresh ? "Connected · waiting for data" : meter.Status;
            s.Status.Foreground = !stopped && s.Lost ? Palette.Warning : !stopped && meter.Connected ? Palette.Success : Palette.Sub;
            s.Values.Text = string.Join("\n", shown.OrderBy(m => m != selected)
                .Where(m => Visible(s, m) && latest.ContainsKey(m)).Select(m =>
                {
                    var reading = latest[m];
                    string value = !stopped && (!meter.Connected || !reading.Fresh) && !m.Name.StartsWith("Battery")
                        ? "—" : $"{reading.Value:0.###} {m.Unit}";
                    return $"{m.Name}  {value}";
                }));
            s.Values.IsVisible = s.Values.Text?.Length > 0;
        }
        bool hasSource = graph.VisibleSeries?.Any(v => v) == true;
        waiting.IsVisible = !hasSource || recorder.Data.Rows.Count == 0;
        // Keep the primary pane's height while its empty state is visible.
        graph.Opacity = waiting.IsVisible ? 0 : 1;
        graph.IsHitTestVisible = !waiting.IsVisible;
        string prompt = picking ? "Choose a sensor in your browser’s Bluetooth picker."
            : adapter != "" ? adapter : pickerHint;
        waiting.Foreground = !picking && adapter != "" ? Palette.Warning : Palette.Sub;
        waiting.Text = problem != "" ? problem
            : !stopped && !saving && prompt != "" ? prompt
            : sensors.Count == 0 ? "Wake your Bluetooth sensors, then choose Add sensor to start a live preview."
            : fieldCount > 0 && shown.Length == 0 ? "No fields selected. Use Fields to show readings."
            : shown.Length > 0 && !hasSource ? "Select Show on a sensor that measures this field."
            : "Waiting for readings…";
        help.Text = stopped ? "Download the ZIP to keep this session and raw packets. Review recording opens the comparison tools."
            : saving ? "Recording all available fields. Keep this tab open and visible."
            : graph.Selection != null ? "Right-click the graph to return to the latest readings."
            : "Last 60 seconds  ·  Select a field to compare sensors. Side watts use reported balance.";
        if (problem != "") help.Text = "You can still import and compare recordings from the home screen.";
        else if (!stopped && !saving && !waiting.IsVisible && prompt != "") help.Text = prompt;
        panes.Update();
    }

    void ToggleRecording()
    {
        try
        {
            Drain();
            if (!recorder.Saving)
            {
                if (sensors.All(s => !s.Meter.Connected)) { Warn("Connect at least one sensor first."); return; }
                recorder.Begin(sensors.Select(s => s.Meter).ToArray(), folder);
                CanClose = false;
                WebBluetooth.Recording(true);
                note.Text = "";
            }
            else
            {
                clock.Stop();
                recorder.Flush(true);
                stopped = CanClose = true;
                WebBluetooth.Reset();
                WebBluetooth.Recording(true);
                if (!recorder.Data.Metrics.Any()) Warn("No measurements received. Check sensor availability before another recording.");
                if (recorder.DiagnosticsError != null) Warn("BLE report missing from ZIP. Use BLE drops to save a copy.");
            }
            graph.Selection = null;
            Rebuild();
        }
        catch (Exception ex)
        {
            CanClose = true;
            WebBluetooth.Recording(false);
            Warn("Recording error. " + ex.Message);
        }
    }
    bool downloaded;
    void Download()
    {
        if (!stopped || recorder.PathName == null) return;
        var path = Path.Combine("/exports", Path.GetFileNameWithoutExtension(recorder.PathName) + ".zip");
        try
        {
            ZipFile.CreateFromDirectory(folder, path, CompressionLevel.Fastest, includeBaseDirectory: false);
            BrowserFiles.Download(path);
            downloaded = true;
            WebBluetooth.Recording(false);
            note.Foreground = Palette.Success;
            note.Text = "ZIP prepared. Keep it to reopen the recording with all fields.";
        }
        catch (Exception ex) { Warn("Could not download this session. " + ex.Message); }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
    internal override async void OnRequestClose()
    {
        if (!CanClose) return;
        if (stopped && !downloaded && !await Dialogs.Prompt(this, "Leave recording?",
            "This recording exists only in the tab. Download the ZIP before leaving to keep your ride.", "Discard recording")) return;
        Close();
    }
}
#endif
