using Avalonia.Automation;

namespace WattStudio;

partial class Picker : Window
{
    readonly Discovery scanner = new();
    internal const int MaxSensors = 8;
    sealed class Choice(Source source, bool compatible)
    {
        public Source Source = source;
        public bool Compatible = compatible;
        public readonly CheckBox Toggle = new() { HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center };
        public readonly TextBox Alias = new() { Width = 162, MaxLength = 45, Margin = new Thickness(0, 0, 10, 0) };
        public readonly TextBox Wheel = new() { Width = 82, MaxLength = 4, Text = source.WheelMm.ToString(CultureInfo.InvariantCulture) };
        public readonly StackPanel Settings = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        public readonly Border Row = new() { BorderBrush = WattStudio.Theme.Stripe, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(10, 6, 19, 6) };
        public bool IsSelected { get => Toggle.IsChecked == true; set => Toggle.IsChecked = value; }
        public void Initialize()
        {
            var panel = new DockPanel();
            Settings.Children.Add(Alias);
            Settings.Children.Add(Wheel);
            DockPanel.SetDock(Settings, Dock.Right);
            panel.Children.Add(Settings);
            panel.Children.Add(Toggle);
            Row.Child = panel;
            AutomationProperties.SetName(Alias, "Display name");
            AutomationProperties.SetName(Wheel, "Wheel circumference in millimetres");
            ToolTip.SetTip(Alias, "Leave blank to use the sensor name");
            ToolTip.SetTip(Wheel, "For wheel sensors, use 500–4000 mm. Use 0 to disable speed and distance estimates.");
        }
    }
    readonly Dictionary<string, Choice> devices = new(StringComparer.OrdinalIgnoreCase);
    readonly List<Choice> chosen = [];
    readonly int capacity;
    readonly HashSet<string> existing;
    bool closed;
    IDisposable? ant;
    internal IReadOnlyList<Source> Results { get; private set; } = [];
    internal Picker(IEnumerable<Meter> current)
    {
        InitializeComponent();
        existing = current.Select(m => m.Source.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        capacity = MaxSensors - current.Count();
        Manual.Expanded += ManualChanged;
        Manual.Collapsed += ManualChanged;
        UpdateSelection();
        if (!App.IsTesting) Opened += (_, _) => scanner.Start((s, ok) => Dispatcher.UIThread.Post(() => Found(s, ok)),
            issue => Dispatcher.UIThread.Post(() => Status.Text = issue));
        var active = !App.IsTesting && OperatingSystem.IsWindows() ? Radio.List().FirstOrDefault(r => r.Active) : null;
        if (active != null) Status.Text = "BLE via " + active.Name + "   ·   Scanning DirCon";
        Closed += (_, _) => { closed = true; scanner.Dispose(); ant?.Dispose(); };
        if (!App.IsTesting && current.Any(m => m.Source.AntId != 0)) StartAnt();
    }
    void AntClick(object? sender, RoutedEventArgs e) => StartAnt();
    internal void StartAnt()
    {
        if (ant != null) return;
        ScanAnt.IsEnabled = false;
        ScanAnt.Content = "ANT+ on";
        AntStatus.IsVisible = true;
        ant = AntHub.Subscribe(a => Dispatcher.UIThread.Post(() => AntFound(a)), (text, ready) => Dispatcher.UIThread.Post(() =>
        {
            AntStatus.Text = text;
            AntStatus.Foreground = ready ? WattStudio.Theme.Success : WattStudio.Theme.Warning;
        }));
    }
    internal void AntFound(AntReading a)
    {
        var label = AntReading.Profile(a.Type);
        Found(new($"{label} #{a.Number}", AntId: a.Number, AntType: a.Type), true);
    }
    static string Label(Source source) => string.IsNullOrWhiteSpace(source.Name)
        ? "Sensor " + source.Key[Math.Max(0, source.Key.Length - 4)..] : source.Name;

    // Keep the same container and settings when a new advertisement updates a row.
    void Found(Source src, bool ok)
    {
        if (closed || existing.Contains(src.Key)) return;
        if (!devices.TryGetValue(src.Key, out var item))
        {
            item = new Choice(src, ok);
            item.Initialize();
            devices.Add(src.Key, item);
            item.Toggle.IsCheckedChanged += (_, _) => Picked(item);
            Nearby.Children.Add(item.Row);
        }
        else
        {
            var choice = item;
            ok |= choice.Compatible;
            if (string.IsNullOrWhiteSpace(src.Name)) src = src with { Name = choice.Source.Name };
            if (src == choice.Source && ok == choice.Compatible) return;
            choice.Source = src;
            choice.Compatible = ok;
        }
        var label = Label(src);
        var signal = src.Rssi is short dbm ? $"    ·    {dbm} dBm" : "";
        string details = src.AntId != 0 ? $"ANT+    ·    #{src.AntId}" : $"{src.Kind}    ·    {src.Key}{signal}";
        string title = src.AntId != 0 ? AntReading.Profile(src.AntType) : label;
        ToolTip.SetTip(item.Toggle, src.AdvertisedAt is DateTimeOffset at
            ? $"{title}    ·    {details}\nFirst advertisement at {at.LocalDateTime:HH:mm:ss} local time"
            : $"{title}    ·    {details}");
        AutomationProperties.SetName(item.Toggle, $"{title} {details}");
        item.Toggle.Content = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = details, Foreground = WattStudio.Theme.Sub, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis }
            }
        };
        UpdateRow(item);
    }

    static readonly Brush CheckedRow = WattStudio.Theme.Ink("FFF0E6");
    void UpdateRow(Choice item)
    {
        item.Row.IsVisible = item.IsSelected || item.Compatible || Other.IsChecked == true;
        item.Settings.IsVisible = item.IsSelected;
        item.Row.Background = item.IsSelected ? CheckedRow : Brushes.Transparent;
        item.Row.IsEnabled = item.IsSelected || chosen.Count < capacity;
    }
    void OtherClick(object? sender, RoutedEventArgs e) => UpdateSelection();
    void HostChanged(object? sender, TextChangedEventArgs e) => UpdateSelection();
    void ManualChanged(object? sender, RoutedEventArgs e) => UpdateSelection();
    void Clear(object? sender, RoutedEventArgs e)
    {
        Host.Clear();
        foreach (var item in chosen.ToArray()) item.IsSelected = false;
        UpdateSelection();
    }
    void Picked(Choice item)
    {
        if (item.IsSelected && chosen.Count == capacity)
        {
            item.IsSelected = false;
            Error($"You can add up to {capacity} more sensors.");
            return;
        }
        if (item.IsSelected) chosen.Add(item);
        else chosen.Remove(item);
        UpdateSelection();
    }
    bool HasManual => Manual.IsExpanded && !string.IsNullOrWhiteSpace(Host.Text);
    void UpdateSelection()
    {
        if (ConnectButton == null) return;
        ErrorText.IsVisible = false;
        foreach (var item in devices.Values) UpdateRow(item);
        int count = chosen.Count;
        CountLabel.Text = $"{count} of {capacity} selected";
        ClearButton.IsVisible = count > 0;
        ConnectButton.IsEnabled = count > 0 || HasManual;
        ConnectButton.Content = count > 1 && !HasManual ? $"Connect {count} sensors" : "Connect";
    }
    bool Error(string text)
    {
        ErrorText.Text = text;
        ErrorText.IsVisible = true;
        return false;
    }
    void AddManual(object? sender, RoutedEventArgs e) => SelectManual();
    bool SelectManual()
    {
        string host = Host.Text?.Trim() ?? "";
        if (Uri.CheckHostName(host) == UriHostNameType.Unknown || !int.TryParse(Port.Text, out int port) || port is < 1 or > 65535)
            return Error("Enter a valid host and port.");
        var src = new Source(host, host, port);
        if (existing.Contains(src.Key)) return Error("This sensor is already connected.");
        if (!devices.TryGetValue(src.Key, out var item) || !item.IsSelected)
        {
            if (chosen.Count >= capacity) return Error("All eight slots are full. Uncheck a sensor to make room.");
            if (item == null) Found(src, true);
            item = devices[src.Key];
            item.IsSelected = true;
        }
        Host.Clear();
        item.Row.BringIntoView();
        return true;
    }
    bool CollectSelection()
    {
        Results = [];
        if (HasManual && !SelectManual()) return false;
        int count = chosen.Count;
        if (count == 0 || count > capacity) return Error($"Select up to {capacity} sensors.");
        var sources = new List<Source>(count);
        foreach (var item in chosen)
        {
            var choice = item;
            if (!int.TryParse(choice.Wheel.Text, out int mm) || mm != 0 && mm is < 500 or > 4000)
            {
                item.Row.BringIntoView();
                item.Wheel.Focus(); item.Wheel.SelectAll();
                return Error($"{Label(choice.Source)} needs a wheel circumference of 500–4000 mm, or 0 to disable estimates.");
            }
            string alias = choice.Alias.Text?.Trim() ?? "";
            sources.Add(choice.Source with { Name = alias == "" ? Label(choice.Source) : alias, WheelMm = mm });
        }
        Results = sources;
        return true;
    }
    void Cancel(object? sender, RoutedEventArgs e) => Close(false);
    void Connect(object? sender, RoutedEventArgs e)
    {
        if (CollectSelection()) Close(true);
    }
}
