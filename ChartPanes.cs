using Avalonia.Automation;

namespace WattStudio;

// The first plot drives the table and reports. All panes share the same time axis.
sealed class ChartPanes
{
    const int HeaderHeight = 36;
    readonly List<Plot> extras = [];
    public IReadOnlyList<Plot> ExtraPlots => extras;
    readonly Plot primary;
    readonly Button metricButton, countButton;
    readonly ScrollViewer scroll;
    readonly StackPanel stack;
    readonly Action rebuild, refresh;
    readonly bool allFields;
    Metric[] choices = [], preferred = [], order = [];
    int? requested;

    public ChartPanes(Plot graph, Button metric, Button count, ScrollViewer viewport, StackPanel more,
        Action rebuildCharts, Action refreshCharts, bool allFields = false)
    {
        this.allFields = allFields;
        requested = allFields ? null : 1;
        primary = graph;
        metricButton = metric;
        countButton = count;
        countButton.MinWidth = 92;
        scroll = viewport;
        stack = more;
        rebuild = rebuildCharts;
        refresh = refreshCharts;
        primary.Changed = refresh;
        primary.CursorMoved = SyncCursor;
        metric.Click += (_, _) => PickMetric(metric, 0);
        count.Click += (_, _) => PickCount();
        scroll.SizeChanged += (_, _) => Resize();
    }

    public void Inherit(ChartPanes other)
    {
        preferred = [.. other.order];
        requested = other.extras.Count + 1;
    }

    public void SetCount(int? count)
    {
        requested = count;
        rebuild();
        scroll.ScrollToHome();
    }

    public void Select(int index, Metric field)
    {
        int other = Array.IndexOf(order, field);
        if (other < 0 || index >= order.Length) return;
        // Choosing a field already on screen exchanges the two panes.
        preferred = [.. order];
        (preferred[index], preferred[other]) = (field, preferred[index]);
        rebuild();
        if (index == 0) scroll.ScrollToHome();
    }

    public Metric Configure(Metric[] fields, Action<Plot, Metric> configure, Metric? initial = null)
    {
        choices = fields;
        // A temporary field filter or a device still connecting shouldn't erase a choice.
        order = preferred.Intersect(fields).Union(fields.OrderBy(field => field != initial)).ToArray();
        int count = Math.Min(order.Length, requested ?? order.Length);
        var first = order.FirstOrDefault() ?? Metric.Power;
        metricButton.IsEnabled = count > 0;
        countButton.IsEnabled = count > 0;
        Caption(countButton, requested == null ? $"All panes ({count})" : CountLabel(Math.Max(1, count)), "Number of chart panes");
        Caption(metricButton, count == 0 ? "No fields" : first.ToString(), "Choose the main chart and comparison field");
        primary.LinkedTime = null;
        stack.Children.Clear();
        extras.Clear();
        configure(primary, first);
        for (int i = 1; i < count; i++)
        {
            var plot = new Plot { CursorMoved = SyncCursor };
            plot.Changed = () => { primary.Selection = plot.Selection; refresh(); };
            configure(plot, order[i]);
            extras.Add(plot);
            AddPane(plot, i, order[i]);
        }
        Resize();
        return first;
    }

    static string CountLabel(int count) => count == 1 ? "1 pane" : $"{count} panes";
    static string MetricLabel(int index, Metric field) => index > 0 && field == Metric.Gps
        ? "GPS separation (m)" : field.ToString();

    void PickCount()
    {
        var menu = new MenuFlyout { Placement = PlacementMode.Bottom };
        if (allFields) Option(menu, "All fields", requested == null, () => SetCount(null));
        foreach (int n in Enumerable.Range(1, choices.Length))
            Option(menu, CountLabel(n), requested != null && n == extras.Count + 1, () => SetCount(n));
        menu.ShowAt(countButton);
    }

    void PickMetric(Button anchor, int index)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.Bottom };
        foreach (var field in choices)
            Option(menu, MetricLabel(index, field), field == order[index], () => Select(index, field));
        menu.ShowAt(anchor);
    }

    static void Option(MenuFlyout menu, string label, bool selected, Action choose)
    {
        var item = new MenuItem
        {
            Header = label.Replace("_", "__"), ToggleType = MenuItemToggleType.Radio,
            IsChecked = selected, Padding = new Thickness(9, 5, 14, 5)
        };
        item.Click += (_, _) => choose();
        menu.Items.Add(item);
    }

    // The browser's bundled font has no triangle glyph.
    public static DockPanel Dropdown(TextBlock caption)
    {
        var icon = new PathIcon { Width = 9, Height = 5, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(7, 0, 0, 0), Data = StreamGeometry.Parse("M0 0 L9 0 L4.5 5 Z") };
        DockPanel.SetDock(icon, Dock.Right);
        return new DockPanel { Children = { icon, caption } };
    }

    static void Caption(Button button, string text, string help)
    {
        button.Content = Dropdown(new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis });
        ToolTip.SetTip(button, text + "  ·  " + help);
        AutomationProperties.SetName(button, help + ", " + text);
    }

    public static CheckBox SensorToggle(string name, bool shown, Action<bool> changed)
    {
        var toggle = new CheckBox
        {
            Name = "ShowSensor", Content = "Show", IsChecked = shown,
            VerticalAlignment = VerticalAlignment.Center, FontSize = 12
        };
        AutomationProperties.SetName(toggle, "Show " + name + " in charts and reports");
        ToolTip.SetTip(toggle, "Show or hide " + name + " in all panes and reports");
        toggle.Click += (_, _) => changed(toggle.IsChecked == true);
        return toggle;
    }

    void AddPane(Plot plot, int index, Metric field)
    {
        var picker = new Button { Classes = { "Compact" }, MaxWidth = 300, Foreground = Theme.AccentText };
        Caption(picker, MetricLabel(index, field), $"Choose the field for pane {index + 1}");
        picker.Click += (_, _) => PickMetric(picker, index);
        var promote = new Button { Content = "Make primary", Classes = { "Ghost" }, FontSize = 12 };
        promote.Click += (_, _) => Select(0, field);
        ToolTip.SetTip(promote, "Move this field to the first pane");
        stack.Children.Add(new Border
        {
            Height = HeaderHeight, BorderBrush = Theme.Grid, BorderThickness = new Thickness(0, 1, 0, 0),
            Child = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                Spacing = 6, Children = { picker, promote } }
        });
        var panel = new Grid { Children = { plot } };
        if (plot.VisibleSeries?.Any(v => v) == false)
            panel.Children.Add(new TextBlock
            {
                Text = "No visible sensors for this field.", IsHitTestVisible = false,
                Foreground = Theme.Sub, Background = Theme.Panel, Padding = new Thickness(12, 6),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            });
        stack.Children.Add(panel);
    }

    void Resize()
    {
        double height = Math.Max(100, scroll.Bounds.Height - 1);
        // Fit whole panes where possible, leaving enough room for axes and hover values.
        int sensors = extras.Prepend(primary).Max(p => p.VisibleSeries?.Count(v => v) ?? 0);
        int minimum = Math.Max(94, 36 + 19 * sensors);
        int visible = Math.Clamp((int)((height + HeaderHeight) / (minimum + HeaderHeight)), 1, extras.Count + 1);
        primary.Height = Math.Floor((height - (visible - 1) * HeaderHeight) / visible);
        foreach (var plot in extras) plot.Height = primary.Height;
    }

    void SyncCursor(Plot sender, int? point)
    {
        foreach (var plot in extras.Prepend(primary))
            if (plot != sender) { plot.LinkedTime = point; plot.InvalidateVisual(); }
    }

    public void Update()
    {
        primary.InvalidateVisual();
        foreach (var plot in extras)
        {
            plot.Selection = primary.Selection;
            plot.Span = primary.Span;
            plot.Smoothing = primary.Smoothing;
            plot.InvalidateVisual();
        }
    }
}
