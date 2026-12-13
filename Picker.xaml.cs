namespace WattStudio;

partial class Picker : Window
{
    readonly Discovery scanner = new();
    internal const int MaxSensors = 8;
    sealed class Choice(Source source, bool compatible)
    {
        public Source Source = source;
        public bool Compatible = compatible;
        public string Alias { get; set; } = "";
        public string Wheel { get; set; } = source.WheelMm.ToString(CultureInfo.InvariantCulture);
    }
    readonly Dictionary<string, ListBoxItem> devices = new(StringComparer.OrdinalIgnoreCase);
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
        UpdateSelection();
        Loaded += (_, _) => scanner.Start((s, ok) => Dispatcher.InvokeAsync(() => Found(s, ok)),
            issue => Dispatcher.InvokeAsync(() => Status.Text = issue));
        var active = Radio.List().FirstOrDefault(r => r.Active);
        if (active != null) Status.Text = "BLE via " + active.Name + "   ·   Scanning DirCon";
        Closed += (_, _) => { closed = true; scanner.Dispose(); ant?.Dispose(); };
        if (current.Any(m => m.Source.AntId != 0)) StartAnt();
    }
    void AntClick(object sender, RoutedEventArgs e) => StartAnt();
    internal void StartAnt()
    {
        if (ant != null) return;
        ScanAnt.IsEnabled = false;
        ScanAnt.Content = "ANT+ on";
        AntStatus.Visibility = Visibility.Visible;
        ant = AntHub.Subscribe(a => Dispatcher.InvokeAsync(() => AntFound(a)), (text, ready) => Dispatcher.InvokeAsync(() =>
        {
            AntStatus.Text = text;
            AntStatus.Foreground = ready ? Theme.Success : Theme.Warning;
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
            item = new ListBoxItem { Tag = new Choice(src, ok) };
            devices.Add(src.Key, item);
            Nearby.Items.Add(item);
        }
        else
        {
            var choice = (Choice)item.Tag;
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
        item.ToolTip = src.AdvertisedAt is DateTimeOffset at
            ? $"{title}    ·    {details}\nFirst advertisement at {at.LocalDateTime:HH:mm:ss} local time"
            : $"{title}    ·    {details}";
        System.Windows.Automation.AutomationProperties.SetName(item, $"{title} {details}");
        item.Content = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = details, Foreground = Theme.Sub, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis }
            }
        };
        UpdateRow(item);
    }

    void UpdateRow(ListBoxItem item)
    {
        // A checked device stays in sight even when the discovery filter changes.
        item.Visibility = item.IsSelected || ((Choice)item.Tag).Compatible || Other.IsChecked == true
            ? Visibility.Visible : Visibility.Collapsed;
        item.IsEnabled = item.IsSelected || Nearby.SelectedItems.Count < capacity;
    }
    void OtherClick(object sender, RoutedEventArgs e) => UpdateSelection();
    void HostChanged(object sender, TextChangedEventArgs e) => UpdateSelection();
    void ManualChanged(object sender, RoutedEventArgs e) => UpdateSelection();
    void Clear(object sender, RoutedEventArgs e)
    {
        Host.Clear();
        Nearby.UnselectAll();
    }
    void Picked(object sender, SelectionChangedEventArgs e)
    {
        if (Nearby.SelectedItems.Count > capacity)
        {
            foreach (ListBoxItem item in e.AddedItems) item.IsSelected = false;
            Error($"You can add up to {capacity} more sensors.");
            return;
        }
        UpdateSelection();
    }
    bool HasManual => Manual.IsExpanded && !string.IsNullOrWhiteSpace(Host.Text);
    void UpdateSelection()
    {
        if (!IsInitialized) return;
        ErrorText.Visibility = Visibility.Collapsed;
        foreach (var item in devices.Values) UpdateRow(item);
        int count = Nearby.SelectedItems.Count;
        CountLabel.Text = $"{count} of {capacity} selected";
        ClearButton.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ConnectButton.IsEnabled = count > 0 || HasManual;
        ConnectButton.Content = count > 1 && !HasManual ? $"Connect {count} sensors" : "Connect";
    }
    bool Error(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
        return false;
    }
    void AddManual(object sender, RoutedEventArgs e) => SelectManual();
    bool SelectManual()
    {
        string host = Host.Text.Trim();
        if (Uri.CheckHostName(host) == UriHostNameType.Unknown || !int.TryParse(Port.Text, out int port) || port is < 1 or > 65535)
            return Error("Enter a valid host and port.");
        var src = new Source(host, host, port);
        if (existing.Contains(src.Key)) return Error("This sensor is already connected.");
        if (!devices.TryGetValue(src.Key, out var item) || !item.IsSelected)
        {
            if (Nearby.SelectedItems.Count >= capacity) return Error("All eight slots are full. Uncheck a sensor to make room.");
            if (item == null) Found(src, true);
            item = devices[src.Key];
            item.IsSelected = true;
        }
        Host.Clear();
        Nearby.ScrollIntoView(item);
        return true;
    }
    bool CollectSelection()
    {
        Results = [];
        if (HasManual && !SelectManual()) return false;
        int count = Nearby.SelectedItems.Count;
        if (count == 0 || count > capacity) return Error($"Select up to {capacity} sensors.");
        var sources = new List<Source>(count);
        foreach (ListBoxItem item in Nearby.SelectedItems)
        {
            var choice = (Choice)item.Tag;
            if (!int.TryParse(choice.Wheel, out int mm) || mm != 0 && mm is < 500 or > 4000)
            {
                Nearby.ScrollIntoView(item);
                Nearby.UpdateLayout();
                if (item.Template?.FindName("Wheel", item) is TextBox wheel) { wheel.Focus(); wheel.SelectAll(); }
                return Error($"{Label(choice.Source)} needs a wheel circumference of 500–4000 mm, or 0 to disable estimates.");
            }
            string alias = choice.Alias.Trim();
            sources.Add(choice.Source with { Name = alias == "" ? Label(choice.Source) : alias, WheelMm = mm });
        }
        Results = sources;
        return true;
    }
    void Connect(object sender, RoutedEventArgs e)
    {
        if (CollectSelection()) DialogResult = true;
    }
}
