#if BROWSER
using PickerOwner = WattStudio.StudioWindow;
#else
using PickerOwner = Avalonia.Controls.Window;
#endif

namespace WattStudio;

// Live recordings and file comparisons use the same controls. A per-source
// choice is an exception to the global field rule, even for a hidden field.
sealed class FieldPicker : StudioWindow
{
    readonly FieldVisibility settings;
    readonly string? sensor;
    Metric[] fields = [];
    readonly IEnumerable<Metric> available;
    readonly StackPanel rows = new();
    readonly TextBlock count = new() { Foreground = WattStudio.Theme.Sub, FontSize = 12 };
    readonly TextBox search = new() { Margin = new Thickness(0, 4, 0, 8), MaxLength = 160 };
    readonly bool live;
    internal int FieldCount => fields.Length;
    internal event Action? Edited;

    public static Task EditAsync(PickerOwner owner, FieldVisibility settings, IEnumerable<Metric> fields, string? sensor = null)
        => new FieldPicker(owner, settings, fields, sensor).ShowDialog(owner);

    internal FieldPicker(PickerOwner owner, FieldVisibility settings, IEnumerable<Metric> fields, string? sensor)
    {
        this.settings = settings;
        this.sensor = sensor;
        available = fields;
        Title = "Watt-Studio   /   Display fields";
        Width = 610; MinWidth = 520; MinHeight = 445;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
#if BROWSER
        live = owner is not CompareWindow;
        Height = 662;
#else
        live = owner is MainWindow;
        Height = Math.Min(662, owner.Screens.ScreenFromWindow(owner) is { } screen ? screen.WorkingArea.Height / screen.Scaling - 40 : 662);
        ShowInTaskbar = false;
#endif
        var layout = new DockPanel();
        Content = new Border
        {
            Background = owner.FindResource("Workspace") as Brush ?? WattStudio.Theme.Ink("EDECE7"),
            Padding = new Thickness(20),
            Child = layout
        };
        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top); layout.Children.Add(top);
        top.Children.Add(new TextBlock { Text = sensor ?? (live ? "All sensors" : "All activities"), FontSize = 21, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        top.Children.Add(new TextBlock
        {
            Text = sensor == null
            ? "Set the default display for each field. Individual choices take precedence."
            : "Use Auto to follow the global setting. Show and Hide apply only to this source.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = WattStudio.Theme.Sub,
            Margin = new Thickness(0, 4, 0, 10)
        });
        top.Children.Add(new Label { Content = "_Search by field or unit", Target = search, FontSize = 12, Padding = new Thickness(0) });
        search.TextChanged += (_, _) => RenderFields();
        Loaded += (_, _) => search.Focus();
        top.Children.Add(search);
        var controls = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var bulk = new StackPanel { Orientation = Orientation.Horizontal };
        void Bulk(string caption, bool? value)
        {
            var button = MakeButton(caption, "Compact", () =>
            {
                foreach (var m in Matches()) Set(m, value, false);
                RenderFields();
            });
            ToolTip.SetTip(button, "Apply to all search results");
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
        bottom.Children.Add(new TextBlock { Text = live ? "Hidden fields still record." : "Source files stay unchanged.", Classes = { "Help" }, HorizontalAlignment = HorizontalAlignment.Right });
        DockPanel.SetDock(bottom, Dock.Bottom); layout.Children.Add(bottom);
        layout.Children.Add(new Border
        {
            Classes = { "Panel" },
            Padding = new Thickness(10, 2, 6, 2),
            Child = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        });
        RefreshFields();
#if !BROWSER
        if (App.IsTesting) return;
#endif
        if (live)
        {
            // Modal windows still pump the recorder dispatcher. A newly
            // discovered channel must be selectable without closing the list.
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (_, _) => RefreshFields();
            Loaded += (_, _) => timer.Start();
            Unloaded += (_, _) => timer.Stop();
        }
    }
    internal void RefreshFields()
    {
        var latest = available.Distinct().OrderBy(m => m.Developer).ThenBy(m => m.Name).ThenBy(m => m.Unit).ToArray();
        if (rows.Children.Count > 0 && fields.SequenceEqual(latest)) return;
        fields = latest;
        RenderFields();
    }
    Button MakeButton(string caption, string style, Action click)
    {
        var button = new Button { Content = caption, Classes = { style }, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
        button.Click += (_, _) => click();
        return button;
    }
    IEnumerable<Metric> Matches() => fields.Where(m => m.ToString().Contains(search.Text?.Trim() ?? "", StringComparison.OrdinalIgnoreCase));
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
    void RenderFields()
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
                    button.IsCheckedChanged += (_, _) => { if (button.IsChecked == true) Set(metric, value); };
                    controls.Children.Add(button);
                }
                Choice(settings.Global(metric) ? "Auto · on" : "Auto · off", null); Choice("Show", true); Choice("Hide", false);
                DockPanel.SetDock(controls, Dock.Right); row.Children.Add(controls); row.Children.Add(label);
            }
            rows.Children.Add(new Border { Child = row, BorderBrush = WattStudio.Theme.Stripe, BorderThickness = new Thickness(0, 0, 0, 1) });
        }
        if (rows.Children.Count == 0)
            rows.Children.Add(new TextBlock { Text = fields.Length == 0 ? "No fields reported yet. Check the sensor connection." : "No matching fields.", Foreground = WattStudio.Theme.Sub, Margin = new Thickness(10) });
    }
    async void Preset(bool save)
    {
        var ext = live ? ".livefields" : ".activityfields";
        var title = "Watt-Studio " + (live ? "sensor" : "activity") + " fields";
        try
        {
            if (save)
            {
                string? path = await Dialogs.Save(this, title, "Fields" + ext, "*" + ext);
                if (path == null) return;
                settings.Save(path);
#if BROWSER
                BrowserFiles.Download(path);
#endif
            }
            else
            {
                string[] paths = await Dialogs.Open(this, title, ["*" + ext]);
                if (paths.Length == 0) return;
#if BROWSER
                try { settings.Load(paths[0]); }
                finally { BrowserFiles.Cleanup(paths); }
#else
                settings.Load(paths[0]);
#endif
                Edited?.Invoke();
                search.Clear();
                RenderFields();
            }
        }
        catch (Exception ex) { await Dialogs.Alert(this, "Field preset", ex.Message); }
    }
}
