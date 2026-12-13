using System.Diagnostics;
using System.Windows.Threading;
using System.Security.Principal;
using System.Runtime.InteropServices;
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace WattStudio;

sealed class Receivers : Window
{
    readonly StackPanel content = new() { Margin = new Thickness(23) };
    readonly bool blocked;
    public Receivers(bool hasBle)
    {
        Title = "Watt-Studio receivers";
        Style = (Style)FindResource(typeof(Window));
        Width = 560; SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        MaxHeight = SystemParameters.WorkArea.Height;
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content };
        blocked = hasBle;
        Refresh();
    }
    static TextBlock Text(string msg, int size = 14, Brush? color = null) => new()
    { Text = msg, TextWrapping = TextWrapping.Wrap, Foreground = color ?? Theme.Text, FontSize = size, Margin = new Thickness(0, 0, 0, 9) };
    void Refresh()
    {
        content.Children.Clear();
        content.Children.Add(Text("Bluetooth receiver", 21));
        content.Children.Add(Text("Windows uses one Bluetooth radio across all apps. Switching disconnects Bluetooth devices, including keyboards and mice. Have a wired input device available.", 14, Theme.Sub));
        var radios = Radio.List();
        var active = radios.FirstOrDefault(r => r.Active);
        if (radios.Length == 0) content.Children.Add(Text("No USB Bluetooth radios found. Windows manages the default adapter.", 14, Theme.Warning));
        foreach (var radio in radios)
        {
            var line = new DockPanel { Margin = new Thickness(0, 8, 0, 8) };
            var label = new StackPanel();
            label.Children.Add(Text(radio.Name, 15));
            var detail = Text(radio.Description, 13, radio.Active ? Theme.Success : Theme.Warning);
            detail.Margin = new Thickness(0);
            label.Children.Add(detail);
            if (!radio.Active && active != null)
            {
                var button = new Button { Content = "Switch…", IsEnabled = !blocked, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(button, Dock.Right);
                button.Click += async (_, _) => await Request(active, radio);
                line.Children.Add(button);
            }
            line.Children.Add(label);
            content.Children.Add(new Border { Child = line, Style = (Style)FindResource("Panel"), Padding = new Thickness(14, 3, 14, 3), Margin = new Thickness(0, 2, 0, 6), ToolTip = radio.Id });
        }
        if (blocked) content.Children.Add(Text("Remove live BLE sensors before switching.", 13, Theme.Warning));
        else if (radios.Length > 1) content.Children.Add(Text("Requires administrator approval. Confirm within 25 seconds to keep the change. Windows may be unable to start an adapter with a driver error.", 13, Theme.Sub));
        content.Children.Add(Text("ANT+ receiver", 18));
        content.Children.Add(Text("In Add sensor, choose Scan ANT+ to listen with an ANT USB Stick 2 or USB-m. You can use ANT+ alongside Bluetooth and DirCon.", 14, Theme.Sub));
        var close = new Button { Content = "Done", IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 88 };
        close.Click += (_, _) => Close();
        content.Children.Add(close);
    }
    async Task Request(Radio from, Radio to)
    {
        IsEnabled = false;
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
            start.ArgumentList.Add("--switch-radio");
            start.ArgumentList.Add(from.Id); start.ArgumentList.Add(to.Id);
            using var child = Process.Start(start);
            if (child != null) await child.WaitForExitAsync();
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Receiver switch"); }
        finally { IsEnabled = true; Refresh(); }
    }
    static bool Keep(Radio radio)
    {
        var w = new Window
        {
            Title = "Keep receiver?",
            Width = 450,
            SizeToContent = SizeToContent.Height,
            Topmost = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            Style = (Style)Application.Current.FindResource(typeof(Window))
        };
        var body = new StackPanel { Margin = new Thickness(24) };
        w.Content = body;
        body.Children.Add(Text("Keep " + radio.Name + "?", 18));
        var time = Text("", 14, Theme.Sub); body.Children.Add(time);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var revert = new Button { Content = "Restore previous", IsCancel = true, IsDefault = true };
        var keep = new Button { Content = "Keep receiver", Margin = new Thickness(10, 0, 0, 0) };
        keep.Click += (_, _) => w.DialogResult = true;
        revert.Click += (_, _) => w.DialogResult = false;
        buttons.Children.Add(revert); buttons.Children.Add(keep); body.Children.Add(buttons);
        var clock = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        void Update()
        {
            int seconds = 25 - (int)clock.Elapsed.TotalSeconds;
            if (seconds <= 0) w.DialogResult = false;
            else time.Text = $"Restoring the previous receiver in {seconds} seconds.";
        }
        timer.Tick += (_, _) => Update();
        Update(); timer.Start();
        try { return w.ShowDialog() == true; } finally { timer.Stop(); }
    }
    internal static async Task RunElevated(string from, string to)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return;
        using var guard = new Mutex(false, @"Local\Watt-Studio.BluetoothSwitch");
        try { if (!guard.WaitOne(0)) return; } catch (AbandonedMutexException) { }
        try
        {
            await SwitchRadio.Execute(from, to, (a, b) => MessageBox.Show(
                $"Switch this PC from {a.Name} to {b.Name}?\n\nAll Bluetooth devices will disconnect. If you do not confirm the new receiver in 25 seconds, Watt-Studio will try to restore {a.Name}.",
                "Switch Windows Bluetooth receiver", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes,
                Keep, Radio.List, SwitchRadio.Apply);
        }
        catch (Exception e) { MessageBox.Show(e.Message, "Receiver switch", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { guard.ReleaseMutex(); }
    }
}
