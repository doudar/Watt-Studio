using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Palette = WattStudio.Theme;

namespace WattStudio;

sealed partial class BrowserShell
{
    Button importButton = null!;

    static Button ActionButton(string text, Action action, string? style = null)
    {
        var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch };
        if (style != null) button.Classes.Add(style);
        button.Click += (_, _) => action();
        return button;
    }

    static TextBlock Label(string text, double size, Brush? color = null, FontWeight weight = FontWeight.Normal) => new()
    {
        Text = text, FontSize = size, Foreground = color ?? Palette.Text, FontWeight = weight,
        TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
    };

    static Border Card(Control child) => new()
    {
        Child = child, Classes = { "Panel" }, Padding = new Thickness(22, 20), CornerRadius = new CornerRadius(8)
    };

    Control Landing()
    {
        var root = new DockPanel();
        using var logo = AssetLoader.Open(new Uri($"avares://{typeof(BrowserShell).Assembly.GetName().Name}/Brand.png"));
        var identity = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        identity.Children.Add(new Image { Width = 38, Height = 38, Source = new Bitmap(logo) });
        var wordmark = new StackPanel();
        var name = Label("Watt-Studio", 21, weight: FontWeight.Bold);
        var full = Label("Wattage Analysis & Trainer Testing Studio", 12, Palette.Sub);
        wordmark.Children.Add(name); wordmark.Children.Add(full); identity.Children.Add(wordmark);
        var desktop = ActionButton("Get desktop app", () => BrowserFiles.OpenUrl(Releases));
        desktop.Name = "DownloadDesktop";
        desktop.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(desktop, "Download Watt-Studio for Windows, macOS or Linux");
        DockPanel.SetDock(desktop, Dock.Right);
        var header = new Border
        {
            Background = Palette.Ink("E1E0DA"), BorderBrush = Palette.Grid,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new DockPanel { MaxWidth = 1180, Children = { desktop, identity } }
        };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var demo = SampleRide();
        var contents = new StackPanel { MaxWidth = 1030, VerticalAlignment = VerticalAlignment.Center };
        var title = Label("Compare power meters", 38, weight: FontWeight.Bold);
        contents.Children.Add(title);
        var intro = Label("Line up readings from up to eight sensors, check for dropouts and measure differences against a reference.", 16, Palette.Sub);
        intro.Margin = new Thickness(0, 7, 0, 24);
        contents.Children.Add(intro);
        if (!string.IsNullOrWhiteSpace(CompatibilityNotice))
            contents.Children.Add(BrowserNotice(CompatibilityNotice));
        var panels = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto") };
        var actions = StartPanel();
        var preview = DemoPanel(demo);
        panels.Children.Add(actions);
        panels.Children.Add(preview);
        contents.Children.Add(panels);

        var privacy = Label("Files stay in your browser. Export your results before closing the tab. Optional OpenStreetMap tiles load online.", 13, Palette.Sub);
        privacy.Margin = new Thickness(0, 17, 0, 0);
        contents.Children.Add(privacy);
        var scroller = new ScrollViewer
        {
            Content = contents, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        root.Children.Add(scroller);
        void Fit(double width)
        {
            bool narrow = width < 460, stacked = width < 820;
            name.FontSize = narrow ? 17 : 21;
            full.IsVisible = width >= 560;
            desktop.Content = narrow ? "Desktop app" : "Get desktop app";
            header.Padding = narrow ? new Thickness(12, 9) : new Thickness(24, 13);
            title.FontSize = narrow ? 25 : stacked ? 31 : 38;
            intro.FontSize = narrow ? 14 : 16;
            contents.Margin = narrow ? new Thickness(12, 20) : new Thickness(27, 32);
            panels.ColumnDefinitions = new ColumnDefinitions(stacked ? "*" : "4*,6*");
            Grid.SetColumn(preview, stacked ? 0 : 1);
            Grid.SetRow(preview, stacked ? 1 : 0);
            preview.Margin = stacked ? new Thickness(0, 14, 0, 0) : new Thickness(18, 0, 0, 0);
            actions.Padding = preview.Padding = new Thickness(narrow ? 15 : 22);
        }
        Fit(1000);
        root.SizeChanged += (_, e) => Fit(e.NewSize.Width);
        return root;
    }

    Border BrowserNotice(string message)
    {
        // The landing view stays mounted while another screen is open. Dismissing
        // the notice therefore lasts for this visit without storing a preference.
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto") };
        var banner = new Border
        {
            Name = "CompatibilityBanner", Background = Palette.Ink("FFF2E6"),
            BorderBrush = Palette.Accent, BorderThickness = new Thickness(3, 0, 0, 0),
            CornerRadius = new CornerRadius(5), Padding = new Thickness(14, 9, 9, 10),
            Margin = new Thickness(0, 0, 0, 16), Child = grid
        };
        var heading = Label("Browser support", 14, Palette.AccentText, FontWeight.SemiBold);
        var text = Label(message, 14);
        text.Margin = new Thickness(0, 3, 0, 0);
        Grid.SetRow(text, 1);
        var dismiss = ActionButton("Dismiss", () =>
        {
            banner.IsVisible = false;
            importButton.Focus();
        }, "Ghost");
        dismiss.Name = "DismissCompatibility";
        dismiss.VerticalAlignment = VerticalAlignment.Center;
        dismiss.MinHeight = 36;
        dismiss.Margin = new Thickness(10, 0, 0, 0);
        Grid.SetColumn(dismiss, 1);
        Grid.SetRowSpan(dismiss, 2);
        grid.Children.Add(heading);
        grid.Children.Add(text);
        grid.Children.Add(dismiss);
        grid.SizeChanged += (_, e) =>
        {
            // On a phone the button shares the heading row, leaving the full
            // width available for the explanation below.
            bool compact = e.NewSize.Width < 540;
            Grid.SetRowSpan(dismiss, compact ? 1 : 2);
            Grid.SetColumnSpan(text, compact ? 2 : 1);
        };
        return banner;
    }

    Border StartPanel()
    {
        var body = new StackPanel { Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        body.Children.Add(Label("Activity files", 20, weight: FontWeight.SemiBold));
        body.Children.Add(Label("Drop FIT, GPX or Watt-Studio CSV files here. For recorded sessions, include the matching JSONL file or use a session ZIP.", 14, Palette.Sub));
        importButton = ActionButton("Import files", PickFiles, "Primary");
        importButton.Name = "ImportFiles";
        importButton.MinHeight = 42;
        body.Children.Add(importButton);
        body.Children.Add(new Border { Background = Palette.Grid, Height = 1, Margin = new Thickness(0, 10) });
        body.Children.Add(Label("Live sensors", 20, weight: FontWeight.SemiBold));
        bool available = CanRecordBluetooth;
        body.Children.Add(Label(available
            ? "Pair nearby sensors in a browser that supports Web Bluetooth. Use the desktop app for ANT+ and DirCon."
            : "Web Bluetooth is unavailable here. Use the desktop app for Bluetooth, ANT+ and DirCon.", 14, Palette.Sub));
        var record = available
            ? ActionButton("Record via Bluetooth", RecordLive)
            : ActionButton("How to record live", ShowRecordingHelp);
        record.Name = available ? "RecordLive" : "RecordingHelp";
        record.MinHeight = 42;
        body.Children.Add(record);
        return Card(body);
    }

    async void ShowRecordingHelp()
    {
        string reason = string.IsNullOrWhiteSpace(BluetoothProblem) ? "" : BluetoothProblem + "\n\n";
        await Dialogs.Alert(this, "How to record live", reason +
            "Open Watt-Studio over HTTPS in desktop Chrome with Bluetooth enabled. Wake your sensor, select Record via Bluetooth, then Add sensor. Choose your device and select Record.\n\n" +
            "For ANT+ or DirCon, download the desktop app from the top of the home screen.");
    }

    Border DemoPanel(Activity[] samples)
    {
        var preview = new DockPanel();
        var heading = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 6) };
        heading.Children.Add(Label("Demo ride", 20, weight: FontWeight.SemiBold));
        heading.Children.Add(Label("12 minutes of simulated intervals on three sensors", 14, Palette.Sub));
        var legend = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
        var data = Comparison.Build(samples, Metric.Power, Alignment.Elapsed, 0);
        var graph = new Plot { Data = data.Chart, Smoothing = 3, MinHeight = 195 };
        for (int i = 0; i < samples.Length; i++)
        {
            var key = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 15, 3) };
            var line = new Border { Width = 14, Height = 5, VerticalAlignment = VerticalAlignment.Center };
            int index = i;
            void Paint()
            {
                var color = data.Chart.ColorAt(index);
                line.Background = color.Stroke;
                line.BorderThickness = new Thickness(color.NeedsOutline ? 1 : 0);
                line.BorderBrush = color.Text;
            }
            Paint();
            SensorPreferences.Watch(line, name =>
            {
                if (name == samples[index].Name) { Paint(); graph.InvalidateVisual(); }
            });
            key.Children.Add(line);
            key.Children.Add(Label(samples[i].Name, 13, Palette.Sub));
            legend.Children.Add(key);
        }
        heading.Children.Add(legend);
        DockPanel.SetDock(heading, Dock.Top); preview.Children.Add(heading);
        var explore = ActionButton("Explore demo", () => Compare(SampleRide(), "Demo ride · Simulated data"));
        explore.Name = "ExploreDemo";
        explore.MinHeight = 40;
        explore.Margin = new Thickness(0, 10, 0, 0);
        DockPanel.SetDock(explore, Dock.Bottom); preview.Children.Add(explore);
        // The preview supports the same interval and reset gestures as Compare.
        ToolTip.SetTip(explore, "Open the simulated recordings for detailed comparison");
        preview.Children.Add(graph);
        return Card(preview);
    }
}
