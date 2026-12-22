using Avalonia.VisualTree;
using Palette = WattStudio.Theme;
using static WattStudio.TestReport;

namespace WattStudio;

public partial class AnalysisWindow : StudioWindow
{
    Comparison data = null!;
    readonly int first, end;
    readonly int[] shifts = [];
    readonly List<TextBox> values = [];
    internal TestReport Report { get; private set; } = null!;
    internal (int start, int end)? FocusRange;
    readonly bool watts, gps;
    bool changed;
    public AnalysisWindow() => InitializeComponent();
    internal AnalysisWindow(Comparison study, int start, int stop, int[] offsets, TestLimits limits, string notes) : this()
    {
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        data = study;
        first = start; end = stop;
        shifts = offsets;
        Report = new(data, first, end, limits, shifts);
        Notes.Text = notes;
        Heading.Text = "Test analysis   /   " + Report.Title;
        watts = Report.Power.Count > 0;
        gps = data.Metric == Metric.Gps;
        void Input(string label, double value, bool show = true)
        {
            var box = new TextBox { Text = value.ToString(), FontFamily = Palette.Mono, Padding = new Thickness(6, 4, 6, 4) };
            values.Add(box);
            if (!show) return;
            box.PropertyChanged += (_, change) =>
            {
                if (change.Property != TextBox.TextProperty) return;
                changed = true;
                Status.Foreground = Palette.AccentText;
                Status.Text = "Apply changes to recalculate. Saving also applies these values.";
            };
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Recalculate(); } };
            var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            panel.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Palette.Sub, Margin = new Thickness(0, 0, 0, 4) });
            panel.Children.Add(box);
            Inputs.Children.Add(panel);
        }
        Input("Tolerance " + Report.Unit, limits.Tolerance);
        Input("Tolerance %", limits.Relative, !gps);
        Input("Flag zeros above", limits.ZeroAbove, !gps);
        Input("Spike size", limits.Jump);
        Input("FTP (W)", limits.Ftp, watts);
        Display();
    }
    internal void ConfigureSensors(int[] candidates, Func<int, bool, Comparison> show)
    {
        var panel = new StackPanel { Spacing = 9, MaxWidth = 340 };
        panel.Children.Add(new TextBlock { Text = "Include in reports and charts", FontWeight = FontWeight.SemiBold });
        var toggles = new Dictionary<int, CheckBox>();
        void Update()
        {
            ReportSensors.Content = ChartPanes.Dropdown(new TextBlock { Text = $"Sensors ({Report.Results.Length})" });
            foreach (var (i, toggle) in toggles)
            {
                toggle.IsChecked = data.Fields[i] != null;
                toggle.IsEnabled = toggle.IsChecked != true || Report.Results.Length > 1;
                toggle.Content = new TextBlock
                {
                    Text = data.Labels[i] + (i == data.Reference ? "  ·  Reference" : ""),
                    Foreground = data.Chart.ColorAt(i).Text, TextTrimming = TextTrimming.CharacterEllipsis
                };
            }
        }
        foreach (int i in candidates)
        {
            var toggle = new CheckBox();
            toggle.Click += (_, _) =>
            {
                data = show(i, toggle.IsChecked == true);
                Report = new(data, first, end, Report.Limits, shifts);
                Update();
                Display();
            };
            toggles.Add(i, toggle);
            panel.Children.Add(toggle);
        }
        panel.Children.Add(new TextBlock { Text = "Keep at least one sensor selected.", Classes = { "Help" } });
        ReportSensors.Flyout = new Flyout { Content = panel, Placement = PlacementMode.Bottom };
        ReportSensors.IsVisible = true;
        Update();
    }
    void Apply(object? sender, RoutedEventArgs e) => Recalculate();
    bool Recalculate()
    {
        if (!changed) return true;
        var numbers = new double[values.Count];
        for (int i = 0; i < values.Count; i++)
        {
            if (!double.TryParse(values[i].Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double n) ||
                !double.IsFinite(n) || n < 0 || (i is 3 or 4 && n == 0))
            {
                Status.Foreground = Palette.AccentText;
                Status.Text = "Use nonnegative numbers. Spike size and FTP must be greater than zero.";
                values[i].Focus();
                return false;
            }
            numbers[i] = n;
        }
        Report = new(data, first, end, new(numbers[0], numbers[1], numbers[2], numbers[3], numbers[4]), shifts);
        changed = false;
        Display();
        return true;
    }

    static void Tables(StackPanel panel, IEnumerable<ReportSection> sections)
    {
        panel.Children.Clear();
        foreach (var section in sections)
        {
            panel.Children.Add(new TextBlock { Text = section.Title, FontWeight = FontWeight.SemiBold, FontSize = 15 });
            panel.Children.Add(new TextBlock
            {
                Text = section.Help,
                FontSize = 12,
                Foreground = Palette.Sub,
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Left,
                MaxWidth = 810,
                Margin = new Thickness(0, 4, 0, 8)
            });
            var table = new Grid { Margin = new Thickness(0, 0, 0, 18) };
            for (int c = 0; c < section.Headers.Length; c++)
                table.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = new GridLength(c == 0 ? 1.9 : 1, GridUnitType.Star),
                    MinWidth = c == 0 ? 142 : 76
                });
            void Row(string[] items, int index)
            {
                table.RowDefinitions.Add(new RowDefinition { Height = new GridLength(31) });
                for (int c = 0; c < items.Length; c++)
                {
                    var cell = new TextBlock
                    {
                        Text = items[c],
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        TextAlignment = c == 0 ? TextAlignment.Left : TextAlignment.Right,
                        Padding = new Thickness(9, 6, 9, 3),
                        FontSize = index == 0 ? 12 : 13,
                        FontWeight = index == 0 ? FontWeight.SemiBold : FontWeight.Normal,
                        Background = index == 0 ? Palette.Stripe : index % 2 == 0 ? Palette.Field : Palette.Panel
                    };
                    if (index != 0 && c != 0) cell.FontFamily = Palette.Mono;
                    ToolTip.SetTip(cell, items[c]);
                    Grid.SetRow(cell, index); Grid.SetColumn(cell, c); table.Children.Add(cell);
                }
            }
            Row(section.Headers, 0);
            for (int r = 0; r < section.Rows.Count; r++) Row(section.Rows[r], r + 1);
            panel.Children.Add(table);
        }
    }
    sealed record PlotOption(string Label, SensorAnalysis Analysis);
    sealed record EventRow(Finding Issue, string Sensor, string Kind, string Start, string Last, int Bins, string Baseline, string Value);
    void Display()
    {
        Context.Text = $"Reference   {Report.Reference}     ·     {Report.Range}";
        ToolTip.SetTip(Context, Context.Text);
        if (!changed)
        {
            Status.Foreground = Palette.Sub;
            Status.Text = Report.Conditions;
        }
        Tables(Summary, Report.Overview);
        Tables(Bands, [Report.ByIntensity]);
        Tables(Power, Report.Power);
        var active = Pages.SelectedItem as TabItem;
        Csv.IsEnabled = Report.Events.Length > 0;
        EventsTab.Header = $"Events ({Report.Events.Length:N0})";
        EventsTab.IsVisible = Csv.IsEnabled;
        EventList.ItemsSource = Report.Events.Take(10000).Select(e => new EventRow(e, data.Labels[e.Source], e.Kind,
            data.Tick(e.Start), data.Tick(e.End - 1), e.End - e.Start,
            F(data.Chart.Rows[e.Start][data.Reference]), F(data.Chart.Rows[e.Start][e.Source]))).ToArray();
        if (!changed && Report.Events.Length > 10000) Status.Text += " Showing the first 10,000 events. Save CSV for all events.";
        if (Csv.IsEnabled) EventList.SelectedIndex = 0;
        PowerTab.IsVisible = watts;
        var pairs = Report.Results.Where(s => !gps && s.Source != data.Reference && s.Basic.Matched > 0)
            .Select(s => new PlotOption(data.Labels[s.Source], s)).ToArray();
        var previous = PlotSource.SelectedItem as PlotOption;
        PlotTab.IsVisible = BandsTab.IsVisible = pairs.Length > 0;
        PlotSource.ItemsSource = pairs;
        PlotSource.SelectedItem = pairs.FirstOrDefault(s => s.Label == previous?.Label) ?? pairs.FirstOrDefault();
        if (active?.IsVisible != true) Pages.SelectedIndex = 0;
    }
    void ChangePlot(object? sender, SelectionChangedEventArgs e) => DrawPlot();
    void SelectPlot(object? sender, RoutedEventArgs e) => DrawPlot();
    void DrawPlot()
    {
        if (PlotSource.SelectedItem is not PlotOption item) return;
        var sensor = item.Analysis;
        bool agreement = Agreement.IsChecked == true;
        Plot.Set(data, first, end, sensor, agreement);
        PlotHelp.Text = agreement ?
            $"X   Pair mean     ·     Y   Sensor − reference     ·     Bias {F(sensor.Basic.Bias)}     ·     Dashed 95% limits {F(sensor.Lower)} to {F(sensor.Upper)} {Report.Unit}" :
            $"X   Reference     ·     Y   Sensor     ·     Line of equality     ·     {sensor.Basic.Matched:N0} paired values ({Report.Unit})     ·     r = {F(sensor.Correlation)}";
    }
    void EventClick(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual item && item.FindAncestorOfType<DataGridRow>(includeSelf: true) is not null)
            JumpClick(sender, e);
    }
    void JumpClick(object? sender, RoutedEventArgs e)
    {
        if (EventList.SelectedItem is not EventRow item) return;
        FocusRange = (Math.Max(0, item.Issue.Start - 10), Math.Min(data.Chart.Rows.Count, item.Issue.End + 10));
        Close();
    }
    enum Export { Events, Html, Pdf }
    async void SaveEvents(object? sender, RoutedEventArgs e) => await Save(Export.Events);
    async void SaveReport(object? sender, RoutedEventArgs e) => await Save(Export.Html);
    async void SavePdf(object? sender, RoutedEventArgs e) => await Save(Export.Pdf);
    async Task Save(Export format)
    {
        if (!Recalculate() || (format == Export.Events && !Csv.IsEnabled)) return;
        var (title, filename, pattern) = format switch
        {
            Export.Pdf => ("Save PDF report", "Watt-Studio report.pdf", "*.pdf"),
            Export.Html => ("Save HTML report", "Watt-Studio report.html", "*.html"),
            _ => ("Save event list", "Watt-Studio events.csv", "*.csv")
        };
        try
        {
            string? path = await Dialogs.Save(this, title, filename, pattern);
            if (path == null) return;
            switch (format)
            {
                case Export.Pdf: Report.ExportPdf(path, Notes.Text ?? ""); break;
                case Export.Html: Report.ExportHtml(path, Notes.Text ?? ""); break;
                default: Report.ExportEvents(path); break;
            }
#if BROWSER
            BrowserFiles.Download(path);
#endif
        }
        catch (Exception ex) { await Dialogs.Alert(this, "Could not save", ex.Message); }
    }
}
