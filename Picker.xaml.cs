namespace WattStudio;

partial class Picker : Window
{
    readonly Discovery scanner = new();
    readonly Dictionary<string, (Source source, bool compatible)> devices = new();
    readonly HashSet<string> existing;
    bool closed;
    IDisposable? ant;
    internal Source? Result;
    internal Picker(IEnumerable<Meter> current)
    {
        InitializeComponent();
        existing = current.Select(m => m.Source.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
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
    void Found(Source src, bool ok)
    {
        if (closed || existing.Contains(src.Key)) return;
        if (devices.TryGetValue(src.Key, out var old))
        {
            ok |= old.compatible;
            if (string.IsNullOrWhiteSpace(src.Name)) src = src with { Name = old.source.Name };
            if ((src, ok) == old) return;
        }
        devices[src.Key] = (src, ok);
        if (ok || Other.IsChecked == true) Refresh();
    }
    void OtherClick(object sender, RoutedEventArgs e) => Refresh();
    void Refresh()
    {
        var selected = (Nearby.SelectedItem as ListBoxItem)?.Tag as Source;
        Nearby.Items.Clear();
        foreach (var (src, ok) in devices.Values.OrderByDescending(d => d.compatible))
        {
            if (!ok && Other.IsChecked != true) continue;
            var label = string.IsNullOrWhiteSpace(src.Name) ? "Sensor" : src.Name;
            string signal = src.Rssi is short dbm ? $"    ·    {dbm} dBm (ad)" : "";
            string text = src.AntId != 0 ? $"ANT+    ·    {AntReading.Profile(src.AntType)}    ·    #{src.AntId}" : $"{src.Kind}    ·    {label}{signal}    ·    {src.Key}";
            string tip = src.Rssi.HasValue && src.AdvertisedAt is DateTimeOffset at
                ? $"{text}\nFirst advertisement at {at.LocalDateTime:HH:mm:ss} local time" : text;
            var item = new ListBoxItem { Tag = src, ToolTip = tip, Content = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis } };
            Nearby.Items.Add(item);
            if (selected?.Key == src.Key) Nearby.SelectedItem = item;
        }
    }
    void Picked(object sender, SelectionChangedEventArgs e)
    {
        if (Nearby.SelectedIndex >= 0) Host.Clear();
    }
    void HostChanged(object sender, TextChangedEventArgs e)
    {
        if (Host.Text.Length > 0) Nearby.SelectedIndex = -1;
    }
    void Connect(object sender, RoutedEventArgs e)
    {
        var src = (Nearby.SelectedItem as ListBoxItem)?.Tag as Source;
        var host = Manual.IsExpanded ? Host.Text.Trim() : "";
        if (src == null)
        {
            if (Uri.CheckHostName(host) == UriHostNameType.Unknown || !int.TryParse(Port.Text, out var port) || port is < 1 or > 65535)
            { Status.Text = "Choose a device above or enter a valid host and port."; return; }
            src = new(host, host, port);
        }
        if (existing.Contains(src.Key)) { Status.Text = "This sensor is already in your list."; return; }
        var label = Alias.Text.Trim();
        if (label == "") label = string.IsNullOrWhiteSpace(src.Name) ? "Sensor " + src.Key[Math.Max(0, src.Key.Length - 4)..] : src.Name;
        if (!int.TryParse(Wheel.Text, out int mm) || mm != 0 && mm is < 500 or > 4000)
        {
            Status.Text = "Wheel circumference must be 500–4000 mm, or 0 to disable estimates.";
            Wheel.Focus();
            return;
        }
        Result = src with { Name = label, WheelMm = mm };
        DialogResult = true;
    }
}
