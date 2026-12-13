using Microsoft.Win32;
using System.Diagnostics;
using System.Windows.Threading;
using System.Windows.Input;
using static WattStudio.Theme;
using GridBox = System.Windows.Controls.Grid;

namespace WattStudio;

partial class MainWindow : Window
{
    readonly List<Meter> meters = [];
    readonly Recorder recorder = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    readonly List<(TextBlock reading, TextBlock state, Button remove)> cards = [];
    readonly List<TextBlock[]> cells = [];
    string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Watt-Studio", "Recordings");
    // Keep earlier rides in place, including their matching raw logs.
    readonly string[] earlier = new[] { "CrankDelta", "MeterScope" }
        .Select(app => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), app, "Recordings"))
        .Where(Directory.Exists).ToArray();
    int simulated;
    bool demo, review, opened;
    bool Recording => recorder.Saving;
    string? file;
    int n => Graph.Data.Names.Length;
    static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public MainWindow()
    {
        InitializeComponent();
        foreach (string path in earlier)
        {
            var link = new Button { Content = "Open " + Directory.GetParent(path)!.Name + " ride", Style = (Style)FindResource("Ghost") };
            link.Click += (_, _) => BrowseRides(path);
            EarlierButtons.Children.Add(link);
        }
        Graph.Changed = Refresh;
        timer.Tick += (_, _) => Tick();
        Closing += (_, _) =>
        {
            timer.Stop();
            if (Recording) Stop();
            foreach (var m in meters) m.Dispose();
            AntHub.Shutdown();
        };
        SizeChanged += (_, _) => StatsScroll.MaxHeight = Math.Clamp(ActualHeight - 530, 117, 268);
        ResetLive();
        timer.Start();
    }

    void ResetLive(int history = 0)
    {
        file = null;
        review = opened = false;
        simulated = 0;
        recorder.Begin(meters.ToArray(), history: history);
        Graph.Data = recorder.Data;
        Graph.Span = 0;
        Graph.Selection = null;
        if (n < 2) Graph.Difference = false;
        if (Graph.Reference >= n) Graph.Reference = 0;
        Tick();
        Rebuild();
    }
    CompareWindow? compare;
    void CompareClick(object sender, RoutedEventArgs e)
    {
        if (compare != null) { compare.Activate(); return; }
        var paths = CompareWindow.Pick(this);
        if (paths.Length == 0) return;
        compare = new CompareWindow { Owner = this };
        compare.Closed += (_, _) => compare = null;
        compare.Show();
        _ = compare.Import(paths);
    }
    void ReceiverClick(object sender, RoutedEventArgs e)
    {
        if (!Recording) new Receivers(meters.Any(m => m.Source.Address != 0)) { Owner = this }.ShowDialog();
    }
    void AddClick(object sender, RoutedEventArgs e)
    {
        if (Recording || review || demo || meters.Count >= 8) return;
        var picker = new Picker(meters) { Owner = this };
        if (picker.ShowDialog() != true || picker.Result is not Source src) return;
        string name = src.Name;
        int index = 2;
        while (meters.Any(m => m.Source.Label == src.Label)) src = src with { Name = name + " (" + (index++) + ")" };
        var meter = new Meter(src);
        meters.Add(meter);
        ResetLive();
        meter.Start(recorder.Receive);
    }
    void DemoClick(object sender, RoutedEventArgs e)
    {
        demo = true;
        foreach (string label in new[] { "Power pedals", "Smart trainer", "Crank meter" })
            meters.Add(new(new(label)));
        ResetLive(180);
    }
    void LeaveClick(object sender, RoutedEventArgs e)
    {
        if (Recording) return;
        if (demo && !opened)
        {
            demo = false;
            meters.Clear();
        }
        Graph.Reference = 0;
        Graph.Difference = false;
        ResetLive();
    }
    void RecordClick(object sender, RoutedEventArgs e)
    {
        if (Recording) { Stop(); return; }
        if (review) { ResetLive(); return; }
        if (meters.Count == 0) return;
        try { recorder.Begin(meters.ToArray(), folder); }
        catch (Exception ex) { Error("Could not start recording", ex); return; }
        Graph.Data = recorder.Data;
        Graph.Selection = null;
        simulated = 0;
        file = recorder.PathName;
        Rebuild();
        Tick();
    }
    void Stop()
    {
        try { recorder.Flush(true); }
        catch (Exception ex) { WriteError(ex); return; }
        review = true;
        Graph.Span = 0; Graph.Selection = null;
        Rebuild();
    }
    void WriteError(Exception ex)
    {
        try { recorder.Dispose(); } catch { }
        file = null;
        recorder.Pause();
        review = true;
        Rebuild();
        Error("Recording interrupted. Use Export CSV to save available data", ex);
    }
    void Tick()
    {
        if (review || n == 0) return;
        int before = Graph.Data.Rows.Count;
        if (demo)
            while (simulated <= (int)recorder.Seconds) recorder.Simulate(simulated++);
        try { recorder.Flush(); }
        catch (Exception ex) { WriteError(ex); return; }
        if (cards.Count != n || cells.Count != n) return;
        if (Graph.Data.Rows.Count != before) Refresh();
        UpdateCards();
    }
    void UpdateCards()
    {
        for (int i = 0; i < n; i++)
        {
            var (reading, state, remove) = cards[i];
            if (review)
            {
                var bounds = Graph.Bounds;
                double value = Graph.Data.Compare(i, Graph.Reference, bounds.first, bounds.end).Average;
                reading.Text = double.IsNaN(value) ? "—" : value.ToString("0.0");
                state.Text = "Average power   ·   " + (Graph.Data.Names[i].EndsWith(" [BLE]") ? "BLE" : Graph.Data.Names[i].EndsWith(" [DirCon]") ? "DirCon" : Graph.Data.Names[i].EndsWith(" [ANT+]") ? "ANT+" : "Demo");
                continue;
            }
            var m = meters[i];
            bool fresh = m.Fresh;
            reading.Text = fresh ? m.LastWatts.ToString() : "—";
            state.Text = demo ? "Simulated" : m.Source.Kind + "   ·   " + (fresh ? "Live" : m.Connected && m.LastAt != 0 ? "No signal" : m.Status);
            state.Foreground = fresh ? Sub : Theme.Colors[1];
            state.ToolTip = $"{m.Source.Key}   {m.Details}";
        }
        RecordButton.IsEnabled = Recording || review || meters.Any(m => m.Fresh || m.Connected);
    }
    void OpenClick(object sender, RoutedEventArgs e) => BrowseRides(Directory.Exists(folder) ? folder : earlier.FirstOrDefault() ?? folder);

    void BrowseRides(string initial)
    {
        if (Recording) return;
        var dlg = new OpenFileDialog { Filter = "Watt-Studio recording (*.csv)|*.csv", Title = "Open a Watt-Studio recording", InitialDirectory = initial };
        foreach (var path in earlier) dlg.CustomPlaces.Add(new FileDialogCustomPlace(path));
        if (Directory.Exists(folder)) dlg.CustomPlaces.Add(new FileDialogCustomPlace(folder));
        if (dlg.ShowDialog(this) != true) return;
        try { LoadRide(dlg.FileName); } catch (Exception ex) { Error("Could not open this recording", ex); }
    }
    void LoadRide(string path)
    {
        Graph.Data = Ride.Open(path);
        recorder.Pause();
        Graph.Reference = Graph.Span = 0;
        Graph.Selection = null;
        opened = review = true;
        file = path;
        Rebuild();
    }
    void ExportClick(object sender, RoutedEventArgs e)
    {
        var (first, end) = Graph.Bounds;
        if (end <= first) return;
        var dlg = new SaveFileDialog { Filter = "CSV file (*.csv)|*.csv", FileName = "Watt-Studio " + Graph.Data.Start.ToLocalTime().ToString("yyyy-MM-dd HH-mm-ss") + ".csv" };
        if (dlg.ShowDialog(this) != true) return;
        try { Graph.Data.Export(dlg.FileName, first, end); }
        catch (Exception ex) { Error("Could not export CSV", ex); }
    }
    void FolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex) { Error("Could not open recordings", ex); }
    }
    void Error(string title, Exception ex) => MessageBox.Show(this, ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    static TextBlock Label(string text, double size, Brush color, FontWeight? weight = null) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = color,
        FontWeight = weight ?? FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    static string Short(string name)
    {
        foreach (var suffix in new[] { " [BLE]", " [DirCon]", " [ANT+]", " [Demo]" })
            if (name.EndsWith(suffix)) return name[..^suffix.Length];
        return name;
    }
    void MakeCard(int i)
    {
        var box = new StackPanel();
        var line = new DockPanel();
        var dot = Label("●", 14, Theme.Colors[i]);
        dot.Margin = new Thickness(0, 0, 9, 0);
        line.Children.Add(dot);
        var remove = new Button
        {
            Content = "×",
            FontSize = 18,
            Style = (Style)FindResource("Ghost"),
            Padding = new Thickness(6, 0, 6, 1),
            ToolTip = "Disconnect meter",
            Visibility = Visible(!demo && !review && !Recording)
        };
        remove.Click += (_, _) =>
        {
            meters[i].Dispose(); meters.RemoveAt(i);
            if (Graph.Reference > i) Graph.Reference--;
            else if (Graph.Reference == i) Graph.Reference = 0;
            ResetLive();
        };
        DockPanel.SetDock(remove, Dock.Right); line.Children.Add(remove);
        var name = Label(Short(Graph.Data.Names[i]), 15, Text, FontWeights.SemiBold);
        name.ToolTip = Graph.Data.Names[i];
        line.Children.Add(name);
        box.Children.Add(line);
        var power = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1) };
        var reading = Label("—", 34, Theme.Colors[i], FontWeights.SemiBold);
        power.Children.Add(reading);
        var unit = Label("W", 16, Theme.Colors[i], FontWeights.SemiBold); unit.Margin = new Thickness(6, 11, 0, 0);
        power.Children.Add(unit);
        box.Children.Add(power);
        var state = Label("", 13, Sub);
        box.Children.Add(state);
        cards.Add((reading, state, remove));
        Cards.Children.Add(new Border { Style = (Style)FindResource("Panel"), Padding = new Thickness(16, 12, 12, 13), Child = box, Margin = new Thickness(0, 0, 0, 10) });
    }
    void MakeTableRow(int i)
    {
        bool header = i < 0;
        string[] cols = ["Reference", "Avg W", "Peak W", "Δ W", "Δ %", "MAE W", "Paired"];
        string[] tips = ["Select a meter as the reference", "Mean of available one-second values", "Highest one-second mean", "Mean watts minus the reference, paired seconds only", "Difference divided by the paired reference average", "Mean absolute error in watts", "Time with data from both meters"];
        var row = new GridBox { Height = header ? 29 : 38 };
        TextBlock[] items = new TextBlock[cols.Length];
        for (int c = 0; c < cols.Length; c++)
        {
            row.ColumnDefinitions.Add(new() { Width = new GridLength(c == 0 ? 2.55 : c == 6 ? 1.14 : 1, GridUnitType.Star) });
            var t = items[c] = Label(header ? cols[c] : "", header ? 12 : 14, header ? Sub : Text, FontWeights.SemiBold);
            t.TextAlignment = c == 0 ? TextAlignment.Left : TextAlignment.Right;
            t.ToolTip = tips[c];
            FrameworkElement element = t;
            if (!header && c == 0)
            {
                t.Text = Graph.Data.Names.Count(x => Short(x) == Short(Graph.Data.Names[i])) > 1 ? Graph.Data.Names[i] : Short(Graph.Data.Names[i]);
                t.Foreground = Theme.Colors[i];
                t.ToolTip = Graph.Data.Names[i];
                var radio = new RadioButton
                {
                    GroupName = "ReferenceMeter",
                    IsChecked = Graph.Reference == i,
                    Content = t,
                    VerticalAlignment = VerticalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Cursor = Cursors.Hand,
                    ToolTip = "Use as reference"
                };
                radio.Checked += (_, _) => { Graph.Reference = i; Refresh(); };
                element = radio;
            }
            GridBox.SetColumn(element, c);
            row.Children.Add(element);
        }
        Table.Children.Add(new Border { BorderBrush = Theme.Grid, BorderThickness = new Thickness(0, header ? 0 : 1, 0, 0), Child = row });
        if (!header) cells.Add(items);
    }
    void Rebuild()
    {
        Welcome.Visibility = Visible(n == 0);
        Dashboard.Visibility = Visible(n > 0);
        ReceiverButton.IsEnabled = OpenButton.IsEnabled = !Recording;
        AddButton.Visibility = Visible(!demo && !review && !Recording && n < 8);
        LeaveButton.Visibility = Visible(!Recording && demo && !opened);
        LeaveButton.Content = "Exit demo";
        Mode.Text = Recording ? (demo ? "DEMO REC" : "REC") : review ? "REVIEW" : demo ? "DEMO" : n == 0 ? "READY" : "LIVE";
        if (review && Graph.Data.Names.Any(x => x.EndsWith(" [Demo]"))) Mode.Text = "DEMO REVIEW";
        Mode.Foreground = Recording ? Theme.Colors[4] : demo && !opened ? Theme.Colors[1] : Sub;
        RecordButton.Content = Recording ? "■   Stop & save" : review ? (opened ? (meters.Count == 0 ? "Close ride" : "Back to live") : "New ride") : "●   Record";
        RecordButton.Background = Recording ? Theme.Colors[4] : Mint;
        Notice.Text = review ? file != null ? (opened ? "Opened  " : "Saved  ") + Path.GetFileName(file) : "Use Export CSV to keep your data."
            : Recording ? "Saving to Recordings as you ride." : demo ? "Simulated data. Record starts a new demo from zero." : "Record starts all meters together and saves automatically.";
        Notice.ToolTip = file;
        Cards.Children.Clear(); Table.Children.Clear(); cells.Clear(); cards.Clear();
        MakeTableRow(-1);
        for (int i = 0; i < n; i++) { MakeCard(i); MakeTableRow(i); }
        if (n < 2) Graph.Difference = false;
        Refresh();
        UpdateCards();
    }
    void Segments(StackPanel panel, string[] labels, int active, Action<int> change)
    {
        if (panel.Children.Count == 0)
        {
            for (int j = 0; j < labels.Length; j++)
            {
                int index = j;
                var b = new Button { Content = labels[j], Style = (Style)FindResource("Ghost"), Padding = new Thickness(11, 5, 11, 5) };
                b.Click += (_, _) => { change(index); Refresh(); };
                panel.Children.Add(b);
            }
        }
        for (int i = 0; i < labels.Length; i++)
        {
            var b = (Button)panel.Children[i];
            b.Background = i == active ? Ink("293B51") : Brushes.Transparent;
            b.Foreground = i == active ? Text : Sub;
            b.IsEnabled = panel != Views || i == 0 || n > 1;
        }
    }
    static string Format(double x, string fmt = "0.0") => double.IsFinite(x) ? x.ToString(fmt) : "—";
    void Refresh()
    {
        int[] smooth = [1, 3, 10, 30], spans = [60, 300, 0];
        Segments(Views, ["Power", "Difference"], Graph.Difference ? 1 : 0, k => Graph.Difference = k == 1);
        Segments(Smooth, ["1 s", "3 s", "10 s", "30 s"], Array.IndexOf(smooth, Graph.Smoothing), k => Graph.Smoothing = smooth[k]);
        Segments(Ranges, ["1 min", "5 min", "All"], Graph.Selection != null ? -1 : Array.IndexOf(spans, Graph.Span), k => { Graph.Span = spans[k]; Graph.Selection = null; });
        var (first, end) = Graph.Bounds;
        int seconds = Graph.Data.Rows.Count;
        TimerLabel.Text = $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}";
        Hint.Text = Graph.Selection != null ? $"{Time(first)} – {Time(end)}   ·   Right-click to reset" : "Drag to compare an interval";
        CompareHint.Text = "Choose a reference   ·   " + Time(end - first) + " visible";
        ExportButton.IsEnabled = seconds > 0 && !Recording;
        bool empty = true;
        for (int i = 0; i < n; i++)
        {
            var s = Graph.Data.Compare(i, Graph.Reference, first, end);
            var row = cells[i];
            bool r = i == Graph.Reference;
            if (s.Count > 0 && (!Graph.Difference || !r && s.Matched > 0)) empty = false;
            row[1].Text = Format(s.Average); row[2].Text = Format(s.Peak);
            row[3].Text = r ? "—" : Format(s.Bias, "+0.0;-0.0;0.0");
            row[4].Text = r ? "—" : Format(s.Percent, "+0.0;-0.0;0.0");
            row[5].Text = r ? "—" : Format(s.Mae);
            row[6].Text = Time(s.Matched);
        }
        Waiting.Visibility = Visible(empty);
        Waiting.Text = Graph.Difference ? "Waiting for overlapping readings…" : review ? "No readings in this interval" : "Waiting for power readings…";
        if (review) UpdateCards();
        Graph.InvalidateVisual();
    }
}
