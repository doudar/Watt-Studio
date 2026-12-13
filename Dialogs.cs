using Avalonia.Platform.Storage;
using System.Diagnostics;

namespace WattStudio;

static class Dialogs
{
#if BROWSER
    public static Task<string[]> Open(StudioWindow owner, string title, string[] patterns, bool multiple = false, string? folder = null)
    {
        string? filter = patterns.Any(p => p is "*.fit" or "*.gpx" or "*.csv")
            ? null : string.Join(",", patterns.Select(pattern => pattern.TrimStart('*')));
        return BrowserFiles.PickAsync(filter);
    }

    public static Task<string?> Save(StudioWindow owner, string title, string fileName, string pattern)
    {
        // The browser will prompt for the destination or use its downloads folder.
        string leaf = Path.GetFileName(fileName);
        if (leaf is "" or "." or "..") leaf = "Watt-Studio" + Path.GetExtension(pattern);
        return Task.FromResult<string?>(Path.Combine("/exports", leaf));
    }

    public static void OpenPath(string path)
    {
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            BrowserFiles.OpenUrl(uri.AbsoluteUri);
        else
            BrowserFiles.Download(path);
    }

    public static Task Alert(StudioWindow owner, string title, string message) => Prompt(owner, title, message);

    public static async Task<bool> Prompt(StudioWindow owner, string title, string message, string? accept = null)
    {
        var dialog = new StudioWindow { Title = title, Width = 490, Height = 235, MinWidth = 260, MinHeight = 165 };
        var panel = new DockPanel { Margin = new Thickness(20) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10, Margin = new Thickness(0, 15, 0, 0) };
        var cancel = new Button { Content = accept == null ? "OK" : "Cancel" };
        cancel.Click += (_, _) => dialog.Close();
        buttons.Children.Add(cancel);
        bool accepted = false;
        if (accept != null)
        {
            var confirm = new Button { Content = accept, Classes = { "Primary" } };
            confirm.Click += (_, _) => { accepted = true; dialog.Close(); };
            buttons.Children.Add(confirm);
        }
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(new ScrollViewer { Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap } });
        dialog.Content = panel;
        await dialog.ShowDialog(owner);
        return accepted;
    }
#else
    public static async Task<string[]> Open(Window owner, string title, string[] patterns, bool multiple = false, string? folder = null)
    {
        var storage = owner.StorageProvider;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = multiple,
            FileTypeFilter = [new FilePickerFileType(string.Join(", ", patterns)) { Patterns = patterns }],
            SuggestedStartLocation = Directory.Exists(folder) ? await storage.TryGetFolderFromPathAsync(folder) : null
        });
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray();
    }

    public static async Task<string?> Save(Window owner, string title, string fileName, string pattern)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = fileName,
            ShowOverwritePrompt = true,
            DefaultExtension = Path.GetExtension(pattern).TrimStart('.'),
            FileTypeChoices = [new FilePickerFileType(pattern) { Patterns = [pattern] }]
        });
        return file?.TryGetLocalPath();
    }

    public static void OpenPath(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

    public static Task Alert(Window? owner, string title, string message) => Prompt(owner, title, message);

    public static async Task<bool> Prompt(Window? owner, string title, string message, string? accept = null, int seconds = 0)
    {
        var dialog = new Window
        {
            Title = title,
            Width = 455,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Topmost = seconds > 0
        };
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool accepted = false;
        var cancel = new Button { Content = accept == null ? "OK" : seconds > 0 ? "Restore previous" : "Cancel", IsDefault = true, IsCancel = true };
        cancel.Click += (_, _) => dialog.Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10, Children = { cancel } };
        if (accept != null)
        {
            var button = new Button { Content = accept, Classes = { "Primary" } };
            button.Click += (_, _) => { accepted = true; dialog.Close(); };
            buttons.Children.Add(button);
        }
        var label = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap };
        dialog.Content = new StackPanel { Margin = new Thickness(24), Spacing = 18, Children = { label, buttons } };
        dialog.Closed += (_, _) => result.TrySetResult(accepted);
        if (owner?.IsVisible == true) _ = dialog.ShowDialog(owner);
        else dialog.Show();
        if (seconds > 0)
        {
            var clock = Stopwatch.StartNew();
            while (!result.Task.IsCompleted)
            {
                int remaining = seconds - (int)clock.Elapsed.TotalSeconds;
                if (remaining <= 0) { dialog.Close(); break; }
                label.Text = $"{message}\n\nRestoring the previous receiver in {remaining} seconds.";
                await Task.WhenAny(result.Task, Task.Delay(250));
            }
        }
        return await result.Task;
    }
#endif
}
