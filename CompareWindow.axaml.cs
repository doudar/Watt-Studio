using Palette = WattStudio.Theme;
#if !BROWSER
using Avalonia.Platform.Storage;
#endif
using Avalonia.Data;
using static WattStudio.ChartPanes;
using static WattStudio.Theme;

namespace WattStudio;

public partial class CompareWindow : StudioWindow
{
    readonly List<Activity> sources = [];
    readonly FieldVisibility visibility = new();
    readonly ChartPanes panes;
    readonly Dictionary<Metric, TestLimits> testLimits = [];
    string testNotes = "";
    Metric metric = Metric.Power;
    Alignment mode;
    int reference;
    bool busy;
    Comparison? data;
    bool Route => metric == Metric.Gps && !Graph.Difference;
    IEnumerable<Metric> AllFields => sources.SelectMany(a => a.Metrics).Distinct();
    Metric[] Choices => sources.SelectMany(a => a.Metrics.Where(m => visibility.Visible(a.Name, m)))
        .Distinct().OrderBy(m => Array.IndexOf(Metric.Standard, m) switch { -1 => int.MaxValue, var i => i })
        .ThenBy(m => m.Developer).ThenBy(m => m.Name).ToArray();
    bool Available(Activity a, Metric field) => Comparison.VisibleField(a, field, visibility) != null;
    public CompareWindow()
    {
        InitializeComponent();
        panes = new(Graph, SelectMetric, PaneCount, ChartScroll, MorePlots, Draw, Refresh);
        SensorPreferences.Watch(this, name => { if (Graph.Data.Names.Contains(name)) RefreshSources(); });
#if !BROWSER
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, DragOver);
        AddHandler(DragDrop.DropEvent, FileDrop);
#endif
        SizeChanged += (_, _) => TableScroll.MaxHeight = Math.Clamp(Bounds.Height - 515, 118, 295);
        Rebuild();
    }
    async void AddClick(object? sender, RoutedEventArgs e)
    {
        try { await Import(await Pick(this)); }
        catch (Exception ex) { await Dialogs.Alert(this, "Could not open files", ex.Message); }
    }
#if BROWSER
    internal static Task<string[]> Pick(StudioWindow window) =>
        Dialogs.Open(window, "Choose activities to compare", ["*.fit", "*.gpx", "*.csv", "*.jsonl", "*.zip"], multiple: true);
#else
    internal static Task<string[]> Pick(Window window) =>
        Dialogs.Open(window, "Choose activities to compare", ["*.fit", "*.gpx", "*.csv"], multiple: true);
    void DragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = !busy && e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
    async void FileDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.DataTransfer.TryGetFiles() is { } files)
            await Import(files.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray());
    }
#endif
    internal async Task Import(string[] paths)
    {
        if (paths.Length == 0) return;
#if BROWSER
        try { await ImportFiles(paths); }
        finally { BrowserFiles.Cleanup(paths); }
#else
        await ImportFiles(paths);
#endif
    }
    async Task ImportFiles(string[] paths)
    {
        if (busy) { Warn("Please wait for the current comparison to finish loading."); return; }
        SetBusy(true);
        List<string> issues = [];
        List<Activity> additions = [];
        bool openedEvents = false;
        try
        {
            foreach (string path in paths)
            {
                CountText.Text = "Reading " + Path.GetFileName(path);
                CountText.TextTrimming = TextTrimming.CharacterEllipsis;
                try
                {
                    if (await EventWindow.TryOpen(this, path)) { openedEvents = true; continue; }
                    if (sources.Count + additions.Count >= 8)
                        throw new InvalidDataException("Eight sources are already loaded.");
                    var incoming = await ComputeAsync(() => ActivityImport.Read(path));
                    if (incoming.Length + sources.Count + additions.Count > 8)
                        throw new InvalidDataException("This file would exceed eight sources.");
                    additions.AddRange(incoming);
                }
                catch (Exception ex) { issues.Add(Path.GetFileName(path) + " — " + ex.Message); }
            }
            AddActivities(additions);
        }
        finally { SetBusy(false); CountText.Text = $"Activities   ·   {sources.Count}"; }
        if (issues.Count > 0 && IsVisible) await Dialogs.Alert(this, "Files skipped", string.Join("\n", issues));
        if (openedEvents && sources.Count == 0) Close();
    }
    void SetBusy(bool value)
    {
        busy = value;
        IsEnabled = !value;
#if BROWSER
        CanClose = !value;
#endif
    }
    internal static async Task<T> ComputeAsync<T>(Func<T> compute)
    {
        if (!OperatingSystem.IsBrowser()) return await Task.Run(compute);
        // Let the single-threaded browser update the loading status between files.
        await Task.Delay(16);
        return compute();
    }
    Ride? initialColors;
    HashSet<string>? initiallyHidden;
    internal void InheritColors(Ride ride) => initialColors = ride;
    internal void InheritView(ChartPanes view, IEnumerable<string> hiddenNames)
    {
        panes.Inherit(view);
        initiallyHidden = hiddenNames.ToHashSet();
    }

    internal void AddActivities(IEnumerable<Activity> activities)
    {
        var additions = activities.ToArray();
        if (additions.Length == 0) return;
        int before = sources.Count;
        if (before + additions.Length > 8) throw new InvalidDataException("Choose at most eight sources.");
        foreach (var activity in additions)
        {
            string name = activity.Name;
            for (int n = 2; sources.Any(s => s.Name == name); n++) name = $"{activity.Name} ({n})";
            // Share immutable samples; display names and offsets belong to this comparison.
            var source = activity.Duplicate(name);
            source.Hidden = initiallyHidden?.Contains(name) == true;
            sources.Add(source);
        }
        initiallyHidden = null;
        var suggested = Comparison.Suggest(sources);
        if (before == 0 || suggested == Alignment.Points || (mode == Alignment.Clock && suggested != mode))
        {
            if (suggested != mode) foreach (var a in sources) a.Shift = 0;
            mode = suggested;
        }
        Rebuild();
    }
    void Rebuild()
    {
        reference = Math.Clamp(reference, 0, Math.Max(0, sources.Count - 1));
        var choices = Choices;
        if (!choices.Contains(metric) || sources.Count(a => Available(a, metric)) < 2)
            metric = choices.OrderByDescending(m => sources.Count(a => Available(a, m))).FirstOrDefault() ?? Metric.Power;
        Graph.Difference = false;
        Graph.Selection = null;
        if (sources.Count == 0) { mode = Alignment.Elapsed; testNotes = ""; }
        Draw();
    }
    void FieldsClick(object? sender, RoutedEventArgs e) => EditFields(null);
    async void EditFields(Activity? a)
    {
        await FieldPicker.EditAsync(this, visibility, a?.Metrics ?? AllFields, a?.Name);
        UpdateVisibility();
    }
    void UpdateVisibility()
    {
        var choices = Choices;
        if (!choices.Contains(metric)) metric = choices.FirstOrDefault() ?? Metric.Power;
        Draw();
    }
    void MapToggleClick(object? sender, RoutedEventArgs e)
    {
        Map.ShowMap = MapToggle.IsChecked == true;
        Refresh();
    }
    void Draw()
    {
        CountText.Text = $"Activities   ·   {sources.Count}";
        bool any = sources.Count > 0;
        DetailsButton.IsEnabled = sources.Any(a => !a.Hidden && (a.Details.Count > 0 ||
            a.Metrics.Any(m => m.Developer && visibility.Visible(a.Name, m))));
        AddButton.IsEnabled = sources.Count < 8;
        Align.IsEnabled = any;
        Align.Content = Dropdown(new TextBlock { Text = mode switch { Alignment.Clock => "Align by UTC clock", Alignment.Elapsed => "Align activity starts", _ => "Align by point order" } });
        AlignHint.Text = mode switch { Alignment.Clock => "Actual timestamps · one-second bins", Alignment.Elapsed => "First samples aligned at 00:00", _ => "One row per point. Time is not aligned." };
        FieldsButton.IsEnabled = AllFields.Any();
        var fields = Choices;
        // Keep the track checkboxes reachable after the last track is unchecked.
        if (metric == Metric.Gps && !fields.Contains(Metric.Gps) && AllFields.Contains(Metric.Gps))
            fields = [Metric.Gps, .. fields];
        metric = panes.Configure(fields, (plot, field) =>
        {
            var study = any ? Comparison.Build(sources, field, mode, reference, visibility) : null;
            if (plot == Graph)
            {
                if (field != data?.Metric || study?.Fields.Count(f => f != null) < 2) Graph.Difference = false;
                reference = study?.Reference ?? 0;
                data = study;
            }
            study?.Chart.InheritColors(initialColors ?? Graph.Data);
            plot.Study = study;
            plot.Data = study?.Chart ?? new Ride([], DateTimeOffset.Now);
            plot.VisibleSeries = study?.Fields.Select(f => f != null).ToArray();
            plot.Reference = study?.Reference ?? 0;
        }, metric);
        initialColors = null;
        if (Graph.Selection?.end > Graph.Data.Rows.Count) Graph.Selection = null;
        RefreshSources();
    }
    void RefreshSources()
    {
        Sources.Children.Clear();
        for (int i = 0; i < sources.Count; i++) Card(i);
        Refresh();
    }
    static TextBlock Label(string value, Brush color, double size = 13) => new()
    { Text = value, Foreground = color, FontSize = size, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    Button ControlButton(string label, Action action)
    {
        var b = new Button { Content = label, Classes = { "Ghost" }, MinWidth = 0, Padding = new Thickness(7, 3, 7, 3) };
        b.Click += (_, _) => action(); return b;
    }
    void Card(int i)
    {
        var a = sources[i];
        var stack = new StackPanel();
        var row = new DockPanel();
        var remove = ControlButton("×", () =>
        {
            sources.RemoveAt(i);
            if (reference > i) reference--;
            if (!a.Timed && sources.Count > 0 && sources.All(s => s.Timed)) { mode = Comparison.Suggest(sources); foreach (var remaining in sources) remaining.Shift = 0; }
            Rebuild();
        });
        remove.FontSize = 17; ToolTip.SetTip(remove, "Remove activity"); DockPanel.SetDock(remove, Dock.Right); row.Children.Add(remove);
        var duplicate = ControlButton("⧉", () =>
        {
            if (sources.Count >= 8) return;
            string copy = a.Name + " (2)";
            for (int k = 3; sources.Any(s => s.Name == copy); k++) copy = a.Name + " (" + k + ")";
            sources.Add(a.Duplicate(copy));
            Draw();
        });
        duplicate.Content = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse("M4 4 H13 V14 H4 Z M1 11 V1 H10"),
            Stroke = Palette.Text, StrokeThickness = 1.4, Width = 14, Height = 15
        };
        ToolTip.SetTip(duplicate, "Duplicate activity to compare two fields in this file");
        duplicate.IsEnabled = sources.Count < 8;
        DockPanel.SetDock(duplicate, Dock.Right); row.Children.Add(duplicate);
        var swatch = SensorColorPicker.Button(this, a.Name, () => Graph.Data.ColorAt(i), hex => Graph.Data.SetColor(i, hex));
        swatch.Margin = new Thickness(0, 0, 6, 0);
        row.Children.Add(swatch);
        var name = Label(a.Name, Graph.Data.ColorAt(i).Text, 14); name.MaxWidth = 124; name.FontWeight = FontWeight.SemiBold;
        var radio = new RadioButton
        {
            GroupName = "Source",
            Content = name,
            IsChecked = i == reference && Available(a, metric),
            IsEnabled = Available(a, metric),
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        ToolTip.SetTip(radio, a.Name + "   ·   Use as reference");
        radio.Click += (_, _) => { if (reference != i) { reference = i; Draw(); } };
        row.Children.Add(radio); stack.Children.Add(row);
        var desc = Label(a.Description, Sub, 12);
        ToolTip.SetTip(desc, a.Description);
        desc.Margin = new Thickness(0, 1, 0, 6);
        stack.Children.Add(desc);
        var field = data!.Fields[i];
        var channelRow = new DockPanel();
        var fields = ControlButton("Fields", () => EditFields(a));
        fields.Margin = new Thickness(4, 0, 0, 0);
        ToolTip.SetTip(fields, "Show or hide fields for " + a.Name);
        DockPanel.SetDock(fields, Dock.Right);
        channelRow.Children.Add(fields);
        stack.Children.Add(channelRow);
        if (metric == Metric.Gps)
        {
            bool hasGps = a.Metrics.Contains(metric);
            var track = new CheckBox
            {
                Content = hasGps ? $"{a.Points.Count(p => p.Position != null):N0} GPS fixes" : "No coordinates",
                IsChecked = hasGps && visibility.Visible(a.Name, Metric.Gps),
                IsEnabled = hasGps && !a.Hidden,
                VerticalAlignment = VerticalAlignment.Center
            };
            ToolTip.SetTip(track, "Show or hide this track");
            // Keep the quick toggles accessible if the last track is hidden.
            track.Click += (_, _) => { visibility.SetOverride(a.Name, Metric.Gps, track.IsChecked == true); Draw(); };
            channelRow.Children.Add(track);
        }
        else
        {
            var options = a.Metrics.Where(m => m != Metric.Gps && visibility.Visible(a.Name, m) && string.Equals(m.Unit, metric.Unit, StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Developer).ThenBy(x => x.Name).ToList();
            var button = new Button { Padding = new Thickness(7, 4), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
            bool hidden = field == null && a.Field(metric) != null;
            string title = field?.ToString() ?? (hidden ? "Hidden" : "Choose a field");
            if (field == Metric.Distance && a.DerivedDistance) title = "Distance from GPS (km)";
            button.IsEnabled = !a.Hidden && visibility.Visible(a.Name, metric) && (options.Count > 0 || a.Mapping.ContainsKey(metric));
            var fieldLabel = Label(button.IsEnabled ? title : hidden ? "Hidden" : "No compatible field", Text, 12);
            button.Content = button.IsEnabled ? Dropdown(fieldLabel) : fieldLabel;
            ToolTip.SetTip(button, title + " · Match an alternative field with the same unit");
            button.Click += (_, _) => Menu(button, options.Select(m => (m.ToString(), (Action)(() => { a.Mapping[metric] = m; Draw(); })))
                .Append(("Reset field match", () => { a.Mapping.Remove(metric); Draw(); }
            )));
            channelRow.Children.Add(button);
        }
        var actions = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var show = SensorToggle(a.Name, !a.Hidden, visible => { a.Hidden = !visible; Draw(); });
        DockPanel.SetDock(show, Dock.Right);
        actions.Children.Add(show);
        var offset = new StackPanel { Orientation = Orientation.Horizontal };
        var text = new TextBox { Text = a.Shift.ToString(), TextAlignment = TextAlignment.Center, Padding = new Thickness(2), Width = 56, MinWidth = 0, FontSize = 13 };
        ToolTip.SetTip(text, "Signed offset. Enter to apply.");
        void Update(int delta)
        {
            if (!int.TryParse(text.Text, out int val) || val is < -86400 or > 86400) { text.Text = a.Shift.ToString(); return; }
            int old = a.Shift;
            a.Shift = Math.Clamp(val + delta, -86400, 86400);
            Graph.Selection = null;
            try { Draw(); } catch (InvalidDataException ex) { a.Shift = old; Draw(); Warn(ex.Message); }
        }
        text.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Update(0); } };
        offset.Children.Add(Label(mode == Alignment.Points ? "Offset (pts)" : "Offset (s)", Sub, 12));
        offset.Children.Add(ControlButton("−", () => Update(-1)));
        offset.Children.Add(text); offset.Children.Add(ControlButton("+", () => Update(1)));
        offset.Children.Add(ControlButton("Set", () => Update(0)));
        foreach (var b in offset.Children.OfType<Button>()) b.Padding = new Thickness(4, 3);
        actions.Children.Add(offset);
        stack.Children.Add(actions);
        Sources.Children.Add(new Border { Classes = { "Panel" }, Child = stack, Margin = new Thickness(0, 0, 0, 9), Padding = new Thickness(12, 9, 10, 10) });
    }
    static void Menu(Button b, IEnumerable<(string title, Action action)> items)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.Bottom };
        foreach (var (title, action) in items)
        {
            var item = new MenuItem { Header = title.Replace("_", "__"), Padding = new Thickness(9, 5, 14, 5) };
            item.Click += (_, _) => action(); menu.Items.Add(item);
        }
        menu.ShowAt(b);
    }
    async void Warn(string message) => await Dialogs.Alert(this, "Activity comparison", message);
    async void MatchSignals()
    {
        if (data == null || sources.Count < 2 || mode == Alignment.Points || metric == Metric.Gps)
        { Warn("Choose a timed signal such as power, cadence or heart rate in at least two files."); return; }
        int[] prior = sources.Select(a => a.Shift).ToArray();
        SetBusy(true);
        try
        {
            var chart = data.Chart;
            int?[] suggested = await ComputeAsync(() => Enumerable.Range(0, sources.Count)
                .Select(i => i == reference ? 0 : SignalMatch.Estimate(chart, reference, i)).ToArray());
            for (int i = 0; i < sources.Count; i++)
                if (suggested[i] is int delta) sources[i].Shift = Math.Clamp(prior[i] + delta, -86400, 86400);
            Graph.Selection = null;
            Draw();
            int unmatched = suggested.Count(n => n == null);
            AlignHint.Text = unmatched > 0 ? $"No clear match for {unmatched} file(s). Their offsets are unchanged." : "Aligned using " + metric.Name + ". Check offsets below.";
        }
        catch (InvalidDataException ex)
        {
            for (int i = 0; i < sources.Count; i++) sources[i].Shift = prior[i];
            Draw(); Warn(ex.Message);
        }
        finally { SetBusy(false); }
    }
    void AlignmentClick(object? sender, RoutedEventArgs e)
    {
        void Set(Alignment value)
        {
            if (value != Alignment.Points && sources.Any(a => !a.Timed)) { Warn("An activity has missing timestamps. Use point order or remove that file."); return; }
            if (value == Alignment.Clock && sources.Max(a => a.End) - sources.Min(a => a.Start) > 604800) { Warn("The files span more than a week. Use elapsed time to compare."); return; }
            mode = value; foreach (var a in sources) a.Shift = 0;
            Graph.Selection = null; Draw();
        }
        Menu(Align, [("UTC clock", () => Set(Alignment.Clock)), ("Elapsed time", () => Set(Alignment.Elapsed)), ("Point order", () => Set(Alignment.Points)), ("Match current signal (±90 s)", MatchSignals), ("Reset offsets", () => Set(mode))]);
    }
    void OverlayClick(object? sender, RoutedEventArgs e) { Graph.Difference = false; Refresh(); }
    void DiffClick(object? sender, RoutedEventArgs e) { Graph.Difference = true; Refresh(); }
    void SmoothClick(object? sender, RoutedEventArgs e) => Menu(SmoothButton, new[] { 1, 3, 10, 30 }.Select(n => (n + (mode == Alignment.Points ? " points" : " seconds"), (Action)(() => { Graph.Smoothing = n; Refresh(); }))));
    void ResetClick(object? sender, RoutedEventArgs e) { Graph.Selection = null; Refresh(); }
    AnalysisWindow CreateAnalysis()
    {
        var (first, end) = Graph.Bounds;
        var limits = testLimits.GetValueOrDefault(metric, TestLimits.Default(metric));
        var window = new AnalysisWindow(data!, first, end, sources.Select(a => a.Shift).ToArray(), limits, testNotes);
        var candidates = Enumerable.Range(0, sources.Count)
            .Where(i => Comparison.MatchedField(sources[i], metric, visibility) != null).ToArray();
        window.ConfigureSensors(candidates, (index, show) =>
        {
            sources[index].Hidden = !show;
            Draw();
            return data!;
        });
        return window;
    }
    async void AnalysisClick(object? sender, RoutedEventArgs e)
    {
        if (data == null) return;
        var window = CreateAnalysis();
        await window.ShowDialog(this);
        testNotes = window.Notes.Text ?? "";
        testLimits[metric] = window.Report.Limits;
        if (window.FocusRange is { } focus)
        {
            Graph.Selection = focus;
            Graph.Difference = metric == Metric.Gps;
            Graph.Smoothing = 1;
            Refresh();
        }
    }
    async void ExportClick(object? sender, RoutedEventArgs e)
    {
        if (data == null) return;
        string? path = await Dialogs.Save(this, "Export comparison", "Watt-Studio comparison.csv", "*.csv");
        if (path == null) return;
        try
        {
            data.Export(path, Graph.Bounds.first, Graph.Bounds.end);
#if BROWSER
            BrowserFiles.Download(path);
#endif
        }
        catch (Exception ex) { Warn(ex.Message); }
    }
    async void DetailsClick(object? sender, RoutedEventArgs e) => await FieldDetails().ShowDialog(this);
    StudioWindow FieldDetails()
    {
        var sources = this.sources.Where(a => !a.Hidden).ToList();
        var properties = new List<string[]>();
        foreach (var m in Choices.Where(x => x.Developer && sources.Any(a => a.Metrics.Contains(x))))
        {
            var row = new string[sources.Count + 1]; row[0] = "Record · " + m;
            for (int i = 0; i < sources.Count; i++)
            {
                if (!visibility.Visible(sources[i].Name, m)) { row[i + 1] = "Hidden"; continue; }
                var vals = sources[i].Points.Where(p => p.Values.ContainsKey(m)).Select(p => p.Values[m]).ToArray();
                row[i + 1] = vals.Length == 0 ? "—" : $"{vals.Length} samples · avg {vals.Average():0.###}";
            }
            properties.Add(row);
        }
        foreach (string key in sources.SelectMany(s => s.Details.Keys).Distinct())
        {
            var developerField = AllFields.FirstOrDefault(m => m.Developer && key.EndsWith(" · " + m, StringComparison.Ordinal));
            bool Show(Activity a) => developerField == null || visibility.Visible(a.Name, developerField);
            int count = sources.Max(a => Show(a) ? a.Details.GetValueOrDefault(key)?.Count ?? 0 : 0);
            for (int k = 0; k < count; k++)
            {
                var row = new string[sources.Count + 1]; row[0] = key + (count > 1 ? " #" + (k + 1) : "");
                for (int i = 0; i < sources.Count; i++)
                    row[i + 1] = Show(sources[i]) ? sources[i].Details.GetValueOrDefault(key)?.ElementAtOrDefault(k) ?? "—" : "Hidden";
                properties.Add(row);
            }
        }
        var grid = new DataGrid
        {
            IsReadOnly = true, AutoGenerateColumns = false, ItemsSource = properties, CanUserResizeColumns = true,
            Background = Palette.Panel, Foreground = Palette.Text, HeadersVisibility = DataGridHeadersVisibility.Column,
            RowHeight = 32, ColumnHeaderHeight = 36, Margin = new Thickness(15)
        };
        for (int i = 0; i <= sources.Count; i++)
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = i == 0 ? "Source or field" : $"{i} · {sources[i - 1].Name}",
                Binding = new Binding($"[{i}]"), Width = DataGridLength.Auto, MinWidth = 150, MaxWidth = 420
            });
        return new StudioWindow
        {
            Title = "Source & developer fields  ·  Full activities", Content = grid, Width = 920, Height = 510,
            MinWidth = 480, MinHeight = 300, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
    }
    void Row(int index, params string[] values)
    {
        var row = new Grid { Height = index < 0 ? 28 : 36 };
        for (int c = 0; c < values.Length; c++)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c == 0 ? 2.5 : 1, GridUnitType.Star) });
            var cell = Label(values[c], index < 0 ? Sub : c == 0 ? Graph.Data.ColorAt(index).Text : Text, index < 0 ? 12 : 13);
            if (c != 0 && index >= 0) cell.FontFamily = Palette.Mono;
            cell.TextAlignment = c == 0 ? TextAlignment.Left : TextAlignment.Right; ToolTip.SetTip(cell, values[c]);
            Avalonia.Controls.Grid.SetColumn(cell, c); row.Children.Add(cell);
        }
        Table.Children.Add(new Border { Child = row, BorderThickness = new Thickness(0, index < 0 ? 0 : 1, 0, 0), BorderBrush = Palette.Grid });
    }
    void Refresh()
    {
        var (first, end) = Graph.Bounds;
        bool gps = metric == Metric.Gps;
        Table.Children.Clear();
        BaseView.Content = gps ? "Tracks" : "Overlay";
        Delta.Content = gps ? "Separation" : "Difference";
        int visible = data?.Fields.Count(f => f != null) ?? 0;
        Delta.IsEnabled = visible > 1;
        BaseView.Foreground = !Graph.Difference ? Mint : Sub; Delta.Foreground = Graph.Difference ? Mint : Sub;
        SmoothButton.Content = Dropdown(new TextBlock { Text = Graph.Smoothing + (mode == Alignment.Points ? " pts" : " s") });
        SmoothButton.IsEnabled = !Route || panes.ExtraPlots.Count > 0;
        Map.IsVisible = Route;
        MapToggle.IsVisible = Route;
        MapToggle.IsEnabled = visible > 0;
        ToolTip.SetTip(MapToggle, "OpenStreetMap receives your IP and approximate map area. Circle = start, square = end.");
        Graph.IsVisible = !Route;
        panes.Update();
        ResetRange.IsEnabled = Graph.Selection != null;
        ExportButton.IsEnabled = visible > 0 && end > first;
        AnalysisButton.IsEnabled = ExportButton.IsEnabled;
        if (Route && data != null) Map.Show(data, first, end);
        Hint.Text = Route ? "○ Start   □ End   ·   Scroll to zoom   ·   Drag to pan   ·   Right-click to fit" : "Drag for an interval  ·  Right-click to reset";
        ToolTip.SetTip(Hint, Hint.Text);
        Summary.Text = gps ? "GPS separation (m)" : "Comparison  ·  " + metric;
        Interval.Text = data != null ? $"{data.Tick(first)}  –  {data.Tick(end - 1)}" + (mode == Alignment.Clock ? " UTC" : "") : "";
        Footer.Text = gps ? "Path Δ compares track lengths between the first and last shared fixes. Select a time range in Separation." : "Δ = mean difference from reference   ·   MAE = mean absolute error   ·   Paired = shared samples";
        bool any = false, paired = false;
        if (gps) Row(-1, "Activity", "Fixes", "Mean", "Peak", "Path Δ", "Paired");
        else Row(-1, "Activity", "Avg", "Peak", "Last", "Δ", "MAE", "Paired");
        string F(double value) => double.IsFinite(value) ? value.ToString(metric == Metric.Distance || metric.Developer ? "0.###" : "0.0") : "—";
        for (int i = 0; i < sources.Count; i++)
        {
            if (data!.Fields[i] == null) continue;
            var stats = Graph.Data.Compare(i, reference, first, end);
            if (i != reference && stats.Matched > 0) paired = true;
            bool r = i == reference;
            string label = (r ? "●  " : "") + sources[i].Name;
            if (gps)
            {
                int fixes = data!.Tracks[i].Skip(first).Take(end - first).Count(x => x != null);
                any |= fixes > 0;
                Row(i, label, fixes.ToString(), r ? "—" : F(stats.Average), r ? "—" : F(stats.Peak), r ? "—" : F(data.DistanceDelta(i, first, end)), stats.Matched.ToString());
            }
            else
            {
                any |= stats.Count > 0;
                int k = end - 1; while (k >= first && double.IsNaN(Graph.Data.Rows[k][i])) k--;
                Row(i, label, F(stats.Average), F(stats.Peak), k >= first ? F(Graph.Data.Rows[k][i]) : "—", r ? "—" : F(stats.Bias), r ? "—" : F(stats.Mae), stats.Matched.ToString());
            }
        }
        Empty.IsVisible = !any || (!paired && Graph.Difference);
        Empty.Text = sources.Count == 0 ? "Add FIT, GPX or Watt-Studio CSV files to begin." : !any ? "No samples in this range. Choose another field or reset the range." : "No paired samples. Check the fields, reference and time alignment.";
        if (!paired && visible > 1 && any) Footer.Text = "No overlapping values for this reference. Check field matches or try elapsed time.";
        if (sources.Count > 0 && visible == 0) Empty.Text = sources.Any(a => a.Hidden)
            ? "No visible sensors for this field. Select Show on a sensor or choose another field."
            : "No visible samples. Use Fields to show data.";
    }
}
