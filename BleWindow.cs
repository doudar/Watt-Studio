using Palette = WattStudio.Theme;

namespace WattStudio;

sealed class BleWindow : StudioWindow
{
    readonly Recorder recorder;
    readonly int index;
    readonly TextBlock status = Label(13, Palette.Sub, true);
    readonly TextBlock[] numbers = Enumerable.Range(0, 4).Select(_ => Label(24, Palette.Text, true)).ToArray();
    readonly TextBlock stream = Label(13, Palette.Sub), battery = Label(13, Palette.Sub);
    readonly TextBlock finding = Label(16, Palette.Text, true), next = Label(14, Palette.Text);
    readonly TextBlock timeline = Label(13, Palette.Text);
    readonly TextBlock help = Label(12, Palette.Sub);

    static TextBlock Label(int size, Brush color, bool bold = false, string text = "") => new()
    {
        FontSize = size, Foreground = color, TextWrapping = TextWrapping.Wrap, Text = text,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal
    };

    public BleWindow(Recorder recorder, int index)
    {
        this.recorder = recorder;
        this.index = index;
        Title = "Watt-Studio   /   BLE diagnostics";
        Width = 760; Height = 630; MinWidth = 515; MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var layout = new DockPanel();
        Content = new Border { Padding = new Thickness(20, 16), Background = this.FindResource("Workspace") as Brush, Child = layout };
        var actions = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var done = new Button { Content = "Done", IsCancel = true, Margin = new Thickness(10, 0, 0, 0) };
        done.Click += (_, _) => Close();
        DockPanel.SetDock(done, Dock.Right);
        actions.Children.Add(done);
        var save = new Button { Content = "Save report", Name = "SaveBleReport", Classes = { "Primary" } };
        save.Click += async (_, _) => await Save();
        DockPanel.SetDock(save, Dock.Right);
        actions.Children.Add(save);
        help.VerticalAlignment = VerticalAlignment.Center;
        help.Margin = new Thickness(0, 0, 12, 0);
        help.Text = recorder.DiagnosticsError != null ? "Automatic report failed. Save a copy here."
            : recorder.PathName == null ? "Preview resets when you add or remove a sensor or start recording."
            : OperatingSystem.IsBrowser() ? "The ZIP includes a report for all BLE sensors in Diagnostics."
            : "Stop & save writes a report for all BLE sensors to Recordings / Diagnostics.";
        actions.Children.Add(help);
        DockPanel.SetDock(actions, Dock.Bottom);
        layout.Children.Add(actions);

        var body = new StackPanel { Spacing = 10 };
        layout.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = body });
        var header = new DockPanel();
        status.VerticalAlignment = VerticalAlignment.Center;
        status.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(status, Dock.Right);
        header.Children.Add(status);
        var name = Label(21, Palette.Text, true, $"{index + 1}   {recorder.Data.Names[index]}");
        ToolTip.SetTip(name, recorder.Data.Names[index]);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.TextWrapping = TextWrapping.NoWrap;
        header.Children.Add(name);
        body.Children.Add(header);

        var metrics = new UniformGrid { Columns = 4 };
        string[] titles = ["Disconnects", "Power gaps", "Longest gap", "Power age"];
        for (int i = 0; i < numbers.Length; ++i)
        {
            var block = new StackPanel { Spacing = 3, Children = { Label(13, Palette.Sub, true, titles[i]), numbers[i] } };
            metrics.Children.Add(new Border { BorderBrush = Palette.Grid, BorderThickness = new Thickness(i == 0 ? 0 : 1, 0, 0, 0),
                Padding = new Thickness(12, 0), Child = block });
        }
        body.Children.Add(new Border { Classes = { "Panel" }, Padding = new Thickness(0, 12), Child = metrics });
        body.Children.Add(Label(12, Palette.Sub, text: BleReport.Rule));
        body.Children.Add(new Border { Classes = { "Panel" }, Padding = new Thickness(14, 12),
            Child = new StackPanel { Spacing = 6, Children =
            {
                Label(12, Palette.AccentText, true, "LATEST FINDING"), finding, next, Label(12, Palette.Sub, text: BleReport.Limits)
            }}});
        body.Children.Add(new StackPanel { Spacing = 4, Children = { stream, battery } });
        body.Children.Add(new Border { Height = 1, Background = Palette.Grid });
        body.Children.Add(Label(13, Palette.Sub, true, "TIMELINE   /   NEWEST FIRST"));
        timeline.LineHeight = 21;
        body.Children.Add(timeline);

        if (!Refresh())
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (_, _) => Refresh();
            Opened += (_, _) => timer.Start();
            Closed += (_, _) => timer.Stop();
        }
    }

    bool Refresh()
    {
        var r = recorder.Diagnostics(index);
        string mode = r.Finished ? "At stop" : recorder.Saving ? "Recording" : "Preview";
        status.Text = $"{mode}   ·   {Palette.Time((int)r.Duration)}   ·   {r.Status}";
        numbers[0].Text = r.Disconnects.ToString();
        numbers[1].Text = r.Gaps.ToString();
        numbers[2].Text = r.Gap;
        numbers[3].Text = r.Last;
        numbers[0].Foreground = r.Disconnects > 0 ? Palette.Warning : Palette.Text;
        numbers[1].Foreground = r.Gaps > 0 ? Palette.Warning : Palette.Text;
        finding.Text = r.Finding;
        next.Text = r.NextTest;
        stream.Text = $"{r.Stream}   ·   Setup failures {r.Failures}   ·   Decode errors {r.DecodeErrors}";
        battery.Text = r.Battery + (r.Scan == "" ? "" : "   ·   " + r.Scan);
        timeline.Text = string.Join("\n", r.Events.Reverse().Take(25).Select(e => $"{e.Elapsed}     {e.Description}"));
        if (r.Events.Length == 0) timeline.Text = "Waiting for the first event…";
        if (r.Events.Length > 25) timeline.Text += "\nSave the report for more events.";
        return r.Finished;
    }

    async Task Save()
    {
        var snapshot = recorder.Diagnostics(index);
        try
        {
            var path = await Dialogs.Save(this, "Save BLE diagnostics",
                $"Watt-Studio BLE sensor {snapshot.Sensor} {snapshot.Start:yyyy-MM-dd HH-mm-ss}.txt", "*.txt");
            if (path == null) return;
            File.WriteAllText(path, snapshot.Text());
#if BROWSER
            BrowserFiles.Download(path);
#endif
            help.Text = $"Report saved for sensor {snapshot.Sensor}. Device names and addresses are omitted.";
        }
        catch (Exception ex) { await Dialogs.Alert(this, "Could not save BLE diagnostics", ex.Message); }
    }
}
