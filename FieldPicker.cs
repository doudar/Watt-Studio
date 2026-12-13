using Microsoft.Win32;

namespace WattStudio;

// Live recordings and file comparisons use the same controls. A per-source
// choice is an exception to the global field rule, even for a hidden field.
sealed class FieldPicker : Window
{
    readonly FieldVisibility settings;
    readonly string? sensor;
    Metric[] fields = [];
    readonly IEnumerable<Metric> available;
    readonly StackPanel rows = new();
    readonly TextBlock count = new() { Foreground = Theme.Sub, FontSize = 12 };
    readonly TextBox search = new() { Margin = new Thickness(0, 4, 0, 8), MaxLength = 160 };
    readonly bool live;
    internal int FieldCount => fields.Length;
    internal event Action? Edited;

    public static void Show(Window owner, FieldVisibility settings, IEnumerable<Metric> fields, string? sensor = null)
        => new FieldPicker(owner, settings, fields, sensor).ShowDialog();

    internal FieldPicker(Window owner, FieldVisibility settings, IEnumerable<Metric> fields, string? sensor)
    {
        this.settings = settings;
        this.sensor = sensor;
        available = fields;
        live = owner is MainWindow;
        if (owner.IsVisible) Owner = owner;
        Title = "Watt-Studio   /   Display fields";
        Style = (Style)FindResource(typeof(Window));
        Width = 610; Height = Math.Min(662, SystemParameters.WorkArea.Height); MinWidth = 520; MinHeight = 445;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var layout = new DockPanel { Margin = new Thickness(20) };
        Content = layout;
        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top); layout.Children.Add(top);
        top.Children.Add(new TextBlock { Text = sensor ?? (live ? "All sensors" : "All activities"), FontSize = 21, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = sensor });
        top.Children.Add(new TextBlock
        {
            Text = sensor == null
            ? "Set the default display for each field. Individual choices take precedence."
            : "Use Auto to follow the global setting. Show and Hide apply only to this source.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Theme.Sub,
            Margin = new Thickness(0, 4, 0, 10)
        });
        top.Children.Add(new Label { Content = "_Search by field or unit", Target = search, FontSize = 12, Padding = new Thickness(0) });
        search.TextChanged += (_, _) => Render();
        Loaded += (_, _) => search.Focus();
        top.Children.Add(search);
        var controls = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var bulk = new StackPanel { Orientation = Orientation.Horizontal };
        void Bulk(string caption, bool? value)
        {
            var button = MakeButton(caption, "Compact", () =>
            {
                foreach (var m in Matches()) Set(m, value, false);
                Render();
            });
            button.ToolTip = "Apply to all search results";
            bulk.Children.Add(button);
        }
        Bulk("Show all", true); Bulk("Hide all", false);
        if (sensor != null) Bulk("All auto", null);
        controls.Children.Add(bulk); count.HorizontalAlignment = HorizontalAlignment.Right; count.VerticalAlignment = VerticalAlignment.Center;
        controls.Children.Add(count); top.Children.Add(controls);
        var bottom = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var done = MakeButton("Done", "Primary", Close); done.IsCancel = true;
        done.Margin = new Thickness(10, 0, 0, 0); DockPanel.SetDock(done, Dock.Right); bottom.Children.Add(done);
        if (sensor == null)
        {
            bottom.Children.Add(MakeButton("Load preset…", "Compact", () => Preset(false)));
            bottom.Children.Add(MakeButton("Save preset…", "Compact", () => Preset(true)));
        }
        bottom.Children.Add(new TextBlock { Text = live ? "Hidden fields still record." : "Source files stay unchanged.", Style = (Style)FindResource("Help"), HorizontalAlignment = HorizontalAlignment.Right });
        DockPanel.SetDock(bottom, Dock.Bottom); layout.Children.Add(bottom);
        layout.Children.Add(new Border
        {
            Style = (Style)FindResource("Panel"),
            Padding = new Thickness(10, 2, 6, 2),
            Child = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        });
        RefreshFields();
        if (live)
        {
            // Modal windows still pump the recorder dispatcher. A newly
            // discovered channel must be selectable without closing the list.
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (_, _) => RefreshFields();
            Loaded += (_, _) => timer.Start();
            Closed += (_, _) => timer.Stop();
        }
    }
    internal void RefreshFields()
    {
        var latest = available.Distinct().OrderBy(m => m.Developer).ThenBy(m => m.Name).ThenBy(m => m.Unit).ToArray();
        if (rows.Children.Count > 0 && fields.SequenceEqual(latest)) return;
        fields = latest;
        Render();
    }
    Button MakeButton(string caption, string style, Action click)
    {
        var button = new Button { Content = caption, Style = (Style)FindResource(style), Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
        button.Click += (_, _) => click();
        return button;
    }
    IEnumerable<Metric> Matches() => fields.Where(m => m.ToString().Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase));
    void Set(Metric metric, bool? show, bool recount = true)
    {
        if (sensor == null) settings.SetGlobal(metric, show == true);
        else settings.SetOverride(sensor, metric, show);
        Edited?.Invoke();
        if (recount) UpdateCount();
    }
    void UpdateCount()
    {
        var matches = Matches().ToArray();
        int shown = matches.Count(m => sensor == null ? settings.Global(m) : settings.Visible(sensor, m));
        count.Text = $"{shown} of {matches.Length} shown";
    }
    void Render()
    {
        rows.Children.Clear(); UpdateCount();
        foreach (var metric in Matches())
        {
            var row = new DockPanel { Margin = new Thickness(4, 9, 7, 9) };
            var label = new TextBlock { Text = metric.ToString(), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            if (sensor == null)
            {
                var toggle = new CheckBox { Content = label, IsChecked = settings.Global(metric) };
                toggle.Click += (_, _) => Set(metric, toggle.IsChecked);
                row.Children.Add(toggle);
            }
            else
            {
                var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                void Choice(string name, bool? value)
                {
                    var button = new RadioButton
                    {
                        Content = name,
                        IsChecked = settings.Override(sensor, metric) == value,
                        FontSize = 13,
                        Margin = new Thickness(12, 0, 0, 0)
                    };
                    button.Checked += (_, _) => Set(metric, value);
                    controls.Children.Add(button);
                }
                Choice(settings.Global(metric) ? "Auto · on" : "Auto · off", null); Choice("Show", true); Choice("Hide", false);
                DockPanel.SetDock(controls, Dock.Right); row.Children.Add(controls); row.Children.Add(label);
            }
            rows.Children.Add(new Border { Child = row, BorderBrush = Theme.Stripe, BorderThickness = new Thickness(0, 0, 0, 1) });
        }
        if (rows.Children.Count == 0)
            rows.Children.Add(new TextBlock { Text = fields.Length == 0 ? "No fields reported yet. Check the sensor connection." : "No matching fields.", Foreground = Theme.Sub, Margin = new Thickness(10) });
    }
    void Preset(bool save)
    {
        var ext = live ? ".livefields" : ".activityfields";
        FileDialog dialog = save ? new SaveFileDialog() : new OpenFileDialog();
        dialog.Filter = $"Watt-Studio {(live ? "sensor" : "activity")} fields (*{ext})|*{ext}";
        dialog.DefaultExt = ext; dialog.AddExtension = true;
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (save) settings.Save(dialog.FileName);
            else { settings.Load(dialog.FileName); Edited?.Invoke(); search.Clear(); Render(); }
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Field preset", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
}
