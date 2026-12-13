using System.Diagnostics;
using System.Security.Principal;
using System.Runtime.InteropServices;
#if WINDOWS
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
#endif

namespace WattStudio;

sealed class Receivers : Window
{
    readonly StackPanel content = new() { Margin = new Thickness(23) };
    readonly bool blocked;
    public Receivers(bool hasBle)
    {
        Title = "Watt-Studio receivers";
        Width = 560; SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        MaxHeight = 720;
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content };
        blocked = hasBle;
        Refresh();
    }
    static TextBlock Text(string msg, int size = 14, Brush? color = null) => new()
    { Text = msg, TextWrapping = TextWrapping.Wrap, Foreground = color ?? WattStudio.Theme.Text, FontSize = size, Margin = new Thickness(0, 0, 0, 9) };
    void Refresh()
    {
        content.Children.Clear();
        content.Children.Add(Text("Bluetooth receiver", 21));
        if (!OperatingSystem.IsWindows())
        {
            content.Children.Add(Text(OperatingSystem.IsMacOS()
                ? "Allow Bluetooth and local network access in System Settings. macOS selects the Bluetooth adapter."
                : "Watt-Studio uses the default BlueZ Bluetooth adapter. Enable Bluetooth in system settings.", 14, WattStudio.Theme.Sub));
        }
        else
        {
            content.Children.Add(Text("Windows uses one Bluetooth radio across all apps. Switching disconnects Bluetooth devices, including keyboards and mice. Have a wired input device available.", 14, WattStudio.Theme.Sub));
            var radios = Radio.List();
            var active = radios.FirstOrDefault(r => r.Active);
            if (radios.Length == 0) content.Children.Add(Text("No USB Bluetooth radios found. Windows manages the default adapter.", 14, WattStudio.Theme.Warning));
            foreach (var radio in radios)
            {
                var line = new DockPanel { Margin = new Thickness(0, 8, 0, 8) };
                var label = new StackPanel();
                label.Children.Add(Text(radio.Name, 15));
                var detail = Text(radio.Description, 13, radio.Active ? WattStudio.Theme.Success : WattStudio.Theme.Warning);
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
                ToolTip.SetTip(line, radio.Id);
                content.Children.Add(new Border { Child = line, Classes = { "Panel" }, Padding = new Thickness(14, 3, 14, 3), Margin = new Thickness(0, 2, 0, 6) });
            }
            if (blocked) content.Children.Add(Text("Remove live BLE sensors before switching.", 13, WattStudio.Theme.Warning));
            else if (radios.Length > 1) content.Children.Add(Text("Requires administrator approval. Confirm within 25 seconds to keep the change. Windows may be unable to start an adapter with a driver error.", 13, WattStudio.Theme.Sub));
        }
        content.Children.Add(Text("ANT+ receiver", 18));
        content.Children.Add(Text("In Add sensor, choose Scan ANT+ to listen with an ANT USB Stick 2 or USB-m. You can use ANT+ alongside Bluetooth and DirCon.", 14, WattStudio.Theme.Sub));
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
        catch (Exception ex) { await Dialogs.Alert(this, "Receiver switch", ex.Message); }
        finally { IsEnabled = true; Refresh(); }
    }
    internal static async Task RunElevated(string from, string to)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return;
        using var guard = new Mutex(false, @"Local\Watt-Studio.BluetoothSwitch");
        try { if (!guard.WaitOne(0)) return; } catch (AbandonedMutexException) { }
        try
        {
            await SwitchRadio.Execute(from, to, (a, b) => Dialogs.Prompt(null, "Switch Windows Bluetooth receiver",
                $"Switch this PC from {a.Name} to {b.Name}?\n\nAll Bluetooth devices will disconnect. If you do not confirm the new receiver in 25 seconds, Watt-Studio will try to restore {a.Name}.",
                "Switch receiver"),
                radio => Dialogs.Prompt(null, "Keep receiver?", $"Keep {radio.Name}?", "Keep receiver", 25), Radio.List, SwitchRadio.Apply);
        }
        catch (Exception e) { await Dialogs.Alert(null, "Receiver switch", e.Message); }
        finally { guard.ReleaseMutex(); }
    }
}
