using Microsoft.Win32;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using static WattStudio.Theme;

namespace WattStudio;

public partial class CompareWindow : Window
{
    readonly List<Activity> sources = [];
    readonly FieldVisibility visibility = new();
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
        Graph.Changed = Refresh;
        SizeChanged += (_, _) => TableScroll.MaxHeight = Math.Clamp(ActualHeight - 515, 118, 295);
        Rebuild();
    }
    internal static string[] Pick(Window window)
    {
        var dialog = new OpenFileDialog { Title = "Choose activities to compare", Multiselect = true, Filter = "Activities (*.fit, *.gpx, *.csv)|*.fit;*.gpx;*.csv|FIT files|*.fit|GPX files|*.gpx|Watt-Studio recordings|*.csv" };
        return dialog.ShowDialog(window) == true ? dialog.FileNames : [];
    }
    async void AddClick(object sender, RoutedEventArgs e) => await Import(Pick(this));
    async void FileDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) await Import(files);
    }
    internal async Task Import(string[] paths)
    {
        if (busy || paths.Length == 0) return;
        busy = true;
        List<string> issues = [];
        int before = sources.Count;
        IsEnabled = false;
        try
        {
            foreach (string path in paths)
            {
                CountText.Text = "Reading " + Path.GetFileName(path);
                CountText.TextTrimming = TextTrimming.CharacterEllipsis;
                if (sources.Count >= 8) { issues.Add("Eight sources are already loaded."); break; }
                try
                {
                    var incoming = await Task.Run(() => ActivityImport.Read(path));
                    if (incoming.Length + sources.Count > 8) throw new InvalidDataException("This file would exceed eight sources.");
                    foreach (var item in incoming)
                    {
                        string original = item.Name;
                        int n = 2;
                        while (sources.Any(s => s.Name == item.Name)) item.Name = original + " (" + (n++) + ")";
                        sources.Add(item);
                    }
                }
                catch (Exception ex) { issues.Add(Path.GetFileName(path) + " — " + ex.Message); }
            }
            if (sources.Count > before)
            {
                var suggested = Comparison.Suggest(sources);
                if (before == 0 || suggested == Alignment.Points || (mode == Alignment.Clock && suggested != mode))
                {
                    if (suggested != mode) foreach (var a in sources) a.Shift = 0;
                    mode = suggested;
                }
                Rebuild();
            }
        }
        finally { busy = false; IsEnabled = true; CountText.Text = $"Activities   ·   {sources.Count}"; }
        if (issues.Count > 0 && IsVisible) MessageBox.Show(this, string.Join("\n", issues), "Files skipped", MessageBoxButton.OK, MessageBoxImage.Information);
    }
    void Rebuild()
    {
        reference = Math.Clamp(reference, 0, Math.Max(0, sources.Count - 1));
        var choices = Choices;
        if (!choices.Contains(metric) || sources.Count(a => Available(a, metric)) < 2)
            metric = choices.OrderByDescending(m => sources.Count(a => Available(a, m))).FirstOrDefault() ?? Metric.Power;
        reference = AvailableReference();
        Graph.Difference = false;
        Graph.Selection = null;
        if (sources.Count == 0) { mode = Alignment.Elapsed; testNotes = ""; }
        Draw();
    }
    int AvailableReference()
    {
        if (sources.Count == 0 || Available(sources[reference], metric)) return reference;
        return Math.Max(0, sources.FindIndex(a => Available(a, metric)));
    }
    void FieldsClick(object sender, RoutedEventArgs e) => EditFields(null);
    void EditFields(Activity? a)
    {
        FieldPicker.Show(this, visibility, a?.Metrics ?? AllFields, a?.Name);
        UpdateVisibility();
    }
    void UpdateVisibility()
    {
        if (!Choices.Contains(metric) && Choices.FirstOrDefault() is Metric next) Choose(next);
        else Draw();
    }
    void MapToggleClick(object sender, RoutedEventArgs e)
    {
        Map.ShowMap = MapToggle.IsChecked == true;
        Refresh();
    }
    void Draw()
    {
        CountText.Text = $"Activities   ·   {sources.Count}";
        bool any = sources.Count > 0;
        DetailsButton.IsEnabled = sources.Any(a => a.Details.Count > 0) || Choices.Any(m => m.Developer);
        AddButton.IsEnabled = sources.Count < 8;
        Align.IsEnabled = any;
        Align.Content = mode switch { Alignment.Clock => "Align by UTC clock   ▾", Alignment.Elapsed => "Align activity starts   ▾", _ => "Align by point order   ▾" };
        AlignHint.Text = mode switch { Alignment.Clock => "Actual timestamps · one-second bins", Alignment.Elapsed => "First samples aligned at 00:00", _ => "One row per point. Time is not aligned." };
        FieldsButton.IsEnabled = AllFields.Any();
        SelectMetric.IsEnabled = Choices.Length > 0;
        SelectMetric.Content = new TextBlock { Text = SelectMetric.IsEnabled ? metric + "   ▾" : "Choose fields", TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 238 };
        SelectMetric.ToolTip = metric.ToString();
        reference = AvailableReference();
        data = any ? Comparison.Build(sources, metric, mode, reference, visibility) : null;
        Graph.VisibleSeries = data?.Fields.Select(f => f != null).ToArray();
        if (data?.Fields.Count(f => f != null) < 2) Graph.Difference = false;
        Graph.Study = data;
        Graph.Data = data?.Chart ?? new Ride([], DateTimeOffset.Now);
        Graph.Reference = reference;
        if (Graph.Selection?.end > Graph.Data.Rows.Count) Graph.Selection = null;
        Sources.Children.Clear();
        for (int i = 0; i < sources.Count; i++) Card(i);
        Refresh();
    }
    static TextBlock Label(string value, Brush color, double size = 13) => new()
    { Text = value, Foreground = color, FontSize = size, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    Button ControlButton(string label, Action action)
    {
        var b = new Button { Content = label, Style = (Style)FindResource("Ghost"), Padding = new Thickness(7, 3, 7, 3) };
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
        remove.FontSize = 17; remove.ToolTip = "Remove activity"; DockPanel.SetDock(remove, Dock.Right); row.Children.Add(remove);
        var duplicate = ControlButton("⧉", () =>
        {
            if (sources.Count >= 8) return;
            string copy = a.Name + " (2)";
            for (int k = 3; sources.Any(s => s.Name == copy); k++) copy = a.Name + " (" + k + ")";
            sources.Add(a.Duplicate(copy));
            Draw();
        });
        duplicate.Content = new TextBlock { Text = "\uE8C8", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13 };
        duplicate.ToolTip = "Duplicate activity to compare two fields in this file";
        duplicate.IsEnabled = sources.Count < 8;
        DockPanel.SetDock(duplicate, Dock.Right); row.Children.Add(duplicate);
        var name = Label(a.Name, Theme.SeriesText[i], 14); name.MaxWidth = 146; name.FontWeight = FontWeights.SemiBold;
        var radio = new RadioButton
        {
            GroupName = "Source",
            Content = name,
            IsChecked = i == reference,
            IsEnabled = Available(a, metric),
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            ToolTip = a.Name + "   ·   Use as reference"
        };
        radio.Checked += (_, _) => { reference = i; Draw(); };
        row.Children.Add(radio); stack.Children.Add(row);
        var desc = Label(a.Description, Sub, 12); desc.ToolTip = a.Description; desc.Margin = new Thickness(0, 1, 0, 6); stack.Children.Add(desc);
        var field = data!.Fields[i];
        var channelRow = new DockPanel();
        var fields = ControlButton("Fields", () => EditFields(a));
        fields.Margin = new Thickness(4, 0, 0, 0);
        fields.ToolTip = "Show or hide fields for " + a.Name;
        DockPanel.SetDock(fields, Dock.Right);
        channelRow.Children.Add(fields);
        stack.Children.Add(channelRow);
        if (metric == Metric.Gps)
        {
            bool hasGps = a.Metrics.Contains(metric);
            var track = new CheckBox
            {
                Content = hasGps ? $"{a.Points.Count(p => p.Position != null):N0} GPS fixes" : "No coordinates",
                IsChecked = field != null,
                IsEnabled = hasGps,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Show or hide this track"
            };
            // Keep the quick toggles accessible if the last track is hidden.
            track.Click += (_, _) => { visibility.SetOverride(a.Name, Metric.Gps, track.IsChecked == true); Draw(); };
            channelRow.Children.Add(track);
        }
        else
        {
            var options = a.Metrics.Where(m => m != Metric.Gps && visibility.Visible(a.Name, m) && string.Equals(m.Unit, metric.Unit, StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Developer).ThenBy(x => x.Name).ToList();
            var button = new Button { Padding = new Thickness(7, 4, 7, 4), HorizontalContentAlignment = HorizontalAlignment.Left };
            bool hidden = field == null && a.Field(metric) != null;
            string title = field?.ToString() ?? (hidden ? "Hidden" : "Choose a field");
            if (field == Metric.Distance && a.DerivedDistance) title = "Distance from GPS (km)";
            button.IsEnabled = visibility.Visible(a.Name, metric) && (options.Count > 0 || a.Mapping.ContainsKey(metric));
            var fieldLabel = Label(button.IsEnabled ? title + "  ▾" : hidden ? "Hidden" : "No compatible field", Text, 12);
            button.Content = fieldLabel;
            button.ToolTip = title + " · Match an alternative field with the same unit";
            button.Click += (_, _) => Menu(button, options.Select(m => (m.ToString(), (Action)(() => { a.Mapping[metric] = m; Draw(); })))
                .Append(("Reset field match", () => { a.Mapping.Remove(metric); Draw(); }
            )));
            channelRow.Children.Add(button);
        }
        var offset = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var text = new TextBox { Text = a.Shift.ToString(), TextAlignment = TextAlignment.Center, Padding = new Thickness(2), Width = 62, FontSize = 13, ToolTip = "Signed offset. Enter to apply." };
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
        stack.Children.Add(offset);
        Sources.Children.Add(new Border { Style = (Style)FindResource("Panel"), Child = stack, Margin = new Thickness(0, 0, 0, 9), Padding = new Thickness(12, 9, 10, 10) });
    }
    static void Menu(Button b, IEnumerable<(string title, Action action)> items)
    {
        var menu = new ContextMenu { PlacementTarget = b, Placement = PlacementMode.Bottom, MaxHeight = 440 };
        foreach (var (title, action) in items)
        {
            var item = new MenuItem { Header = title.Replace("_", "__"), Padding = new Thickness(9, 5, 14, 5) };
            item.Click += (_, _) => action(); menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
    void Warn(string message) => MessageBox.Show(this, message, "Activity comparison", MessageBoxButton.OK, MessageBoxImage.Information);
    async void MatchSignals()
    {
        if (data == null || sources.Count < 2 || mode == Alignment.Points || metric == Metric.Gps)
        { Warn("Choose a timed signal such as power, cadence or heart rate in at least two files."); return; }
        int[] prior = sources.Select(a => a.Shift).ToArray();
        IsEnabled = false;
        busy = true;
        try
        {
            var chart = data.Chart;
            int?[] suggested = await Task.Run(() => Enumerable.Range(0, sources.Count)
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
        finally { IsEnabled = true; busy = false; }
    }
    void AlignmentClick(object sender, RoutedEventArgs e)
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
    void Choose(Metric next)
    {
        metric = next;
        Graph.Difference = false;
        reference = AvailableReference();
        Draw();
    }
    void MetricClick(object sender, RoutedEventArgs e) => Menu(SelectMetric, Choices.Select(m => (m.ToString(), (Action)(() => Choose(m)))));
    void OverlayClick(object sender, RoutedEventArgs e) { Graph.Difference = false; Refresh(); }
    void DiffClick(object sender, RoutedEventArgs e) { Graph.Difference = true; Refresh(); }
    void SmoothClick(object sender, RoutedEventArgs e) => Menu(SmoothButton, new[] { 1, 3, 10, 30 }.Select(n => (n + (mode == Alignment.Points ? " points" : " seconds"), (Action)(() => { Graph.Smoothing = n; Refresh(); }))));
    void ResetClick(object sender, RoutedEventArgs e) { Graph.Selection = null; Refresh(); }
    void AnalysisClick(object sender, RoutedEventArgs e)
    {
        if (data == null) return;
        var (first, end) = Graph.Bounds;
        var limits = testLimits.GetValueOrDefault(metric, TestLimits.Default(metric));
        var window = new AnalysisWindow(data, first, end, sources.Select(a => a.Shift).ToArray(), limits, testNotes)
        { Owner = this };
        window.ShowDialog();
        testNotes = window.Notes.Text;
        testLimits[metric] = window.Report.Limits;
        if (window.FocusRange is { } focus)
        {
            Graph.Selection = focus;
            Graph.Difference = metric == Metric.Gps;
            Graph.Smoothing = 1;
            Refresh();
        }
    }
    void ExportClick(object sender, RoutedEventArgs e)
    {
        if (data == null) return;
        var dialog = new SaveFileDialog { Filter = "Comparison CSV|*.csv", FileName = "Watt-Studio comparison.csv" };
        if (dialog.ShowDialog(this) != true) return;
        try { data.Export(dialog.FileName, Graph.Bounds.first, Graph.Bounds.end); } catch (Exception ex) { Warn(ex.Message); }
    }
    void DetailsClick(object sender, RoutedEventArgs e)
    {
        var properties = new System.Data.DataTable();
        properties.Columns.Add("Source or field");
        for (int i = 0; i < sources.Count; i++) properties.Columns.Add($"{i + 1} · {sources[i].Name}");
        foreach (var m in Choices.Where(x => x.Developer))
        {
            var row = properties.NewRow(); row[0] = "Record · " + m;
            for (int i = 0; i < sources.Count; i++)
            {
                if (!visibility.Visible(sources[i].Name, m)) { row[i + 1] = "Hidden"; continue; }
                var vals = sources[i].Points.Where(p => p.Values.ContainsKey(m)).Select(p => p.Values[m]).ToArray();
                row[i + 1] = vals.Length == 0 ? "—" : $"{vals.Length} samples · avg {vals.Average():0.###}";
            }
            properties.Rows.Add(row);
        }
        foreach (string key in sources.SelectMany(s => s.Details.Keys).Distinct())
        {
            var developerField = AllFields.FirstOrDefault(m => m.Developer && key.EndsWith(" · " + m, StringComparison.Ordinal));
            bool Show(Activity a) => developerField == null || visibility.Visible(a.Name, developerField);
            int count = sources.Max(a => Show(a) ? a.Details.GetValueOrDefault(key)?.Count ?? 0 : 0);
            for (int k = 0; k < count; k++)
            {
                var row = properties.NewRow(); row[0] = key + (count > 1 ? " #" + (k + 1) : "");
                for (int i = 0; i < sources.Count; i++)
                    row[i + 1] = Show(sources[i]) ? sources[i].Details.GetValueOrDefault(key)?.ElementAtOrDefault(k) ?? "—" : "Hidden";
                properties.Rows.Add(row);
            }
        }
        var grid = new DataGrid { IsReadOnly = true, ItemsSource = properties.DefaultView, Background = Theme.Panel, Foreground = Brushes.Black, HeadersVisibility = DataGridHeadersVisibility.Column, RowHeight = 32, ColumnHeaderHeight = 36, MaxColumnWidth = 420, Margin = new Thickness(15) };
        new Window { Style = (Style)FindResource(typeof(Window)), Title = "Source & developer fields  ·  Full activities", Owner = this, Content = grid, Width = 920, Height = 510, WindowStartupLocation = WindowStartupLocation.CenterOwner }.ShowDialog();
    }
    void Row(int index, params string[] values)
    {
        var row = new Grid { Height = index < 0 ? 28 : 36 };
        for (int c = 0; c < values.Length; c++)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c == 0 ? 2.5 : 1, GridUnitType.Star) });
            var cell = Label(values[c], index < 0 ? Sub : c == 0 ? Theme.SeriesText[index] : Text, index < 0 ? 12 : 13);
            if (c != 0 && index >= 0) cell.FontFamily = Theme.Mono;
            cell.TextAlignment = c == 0 ? TextAlignment.Left : TextAlignment.Right; cell.ToolTip = values[c];
            System.Windows.Controls.Grid.SetColumn(cell, c); row.Children.Add(cell);
        }
        Table.Children.Add(new Border { Child = row, BorderThickness = new Thickness(0, index < 0 ? 0 : 1, 0, 0), BorderBrush = Theme.Grid });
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
        SmoothButton.Content = Graph.Smoothing + (mode == Alignment.Points ? " pts" : " s") + "   ▾";
        SmoothButton.IsEnabled = !Route;
        Map.Visibility = Route ? Visibility.Visible : Visibility.Collapsed;
        MapToggle.Visibility = Route ? Visibility.Visible : Visibility.Collapsed;
        MapToggle.IsEnabled = visible > 0;
        MapToggle.ToolTip = "OpenStreetMap receives your IP and approximate map area. Circle = start, square = end.";
        Graph.Visibility = Route ? Visibility.Collapsed : Visibility.Visible;
        Graph.InvalidateVisual();
        Reset.IsEnabled = Graph.Selection != null;
        ExportButton.IsEnabled = visible > 0 && end > first;
        AnalysisButton.IsEnabled = ExportButton.IsEnabled;
        if (Route && data != null) Map.Show(data, first, end);
        Hint.Text = Route ? "○ Start   □ End   ·   Scroll to zoom   ·   Drag to pan   ·   Right-click to fit" : "Drag for an interval  ·  Right-click to reset";
        Hint.ToolTip = Hint.Text;
        Summary.Text = gps ? "GPS separation (m)" : "Comparison" + (metric.Unit == "" ? "" : "  ·  " + metric.Unit);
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
        Empty.Visibility = !any || (!paired && Graph.Difference) ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = sources.Count == 0 ? "Add FIT, GPX or Watt-Studio CSV files to begin." : !any ? "No samples in this range. Choose another field or reset the range." : "No paired samples. Check the fields, reference and time alignment.";
        if (!paired && visible > 1 && any) Footer.Text = "No overlapping values for this reference. Check field matches or try elapsed time.";
        if (sources.Count > 0 && visible == 0) Empty.Text = "No visible samples. Use Fields to show data.";
    }
}
