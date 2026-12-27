using Palette = WattStudio.Theme;

namespace WattStudio;

// The desktop owns multiple windows. In a tab we keep a stack of their
// contents, so returning from an analysis preserves the exact chart selection.
sealed partial class BrowserShell : StudioWindow
{
    readonly Grid layers = new();
    readonly Stack<StudioWindow> pages = new();
    static readonly Brush Workspace = Palette.Ink("EDECE7");
    const string Releases = "https://github.com/doudar/Watt-Studio/releases/latest";
    readonly string CompatibilityNotice = WebBluetooth.Notice();
    readonly string BluetoothProblem = WebBluetooth.Problem();
    bool CanRecordBluetooth => BluetoothProblem.Length == 0;
    bool picking;
    string sessionLabel = "";

    public BrowserShell()
    {
        Content = layers;
        Background = Workspace;
        Foreground = Palette.Text;
        FontSize = 14;
        layers.Children.Add(Landing());
        AttachedToVisualTree += (_, _) => BrowserFiles.Dropped += DropFiles;
        DetachedFromVisualTree += (_, _) => BrowserFiles.Dropped -= DropFiles;
    }

    internal void Push(StudioWindow view)
    {
        int depth = pages.Count;
        bool modal = view is not (CompareWindow or AnalysisWindow or EventWindow or LiveView);
        double idealWidth = double.IsFinite(view.Width) ? view.Width : 780;
        double idealHeight = double.IsFinite(view.Height) ? view.Height : 600;
        var previous = layers.Children[^1];
        var surface = new DockPanel { Background = Workspace };
        var nav = new DockPanel { LastChildFill = true };
        var back = ActionButton(modal ? "Close" : depth > 0 ? "Back" : "Home",
            () => { if (view.IsEnabled) view.OnRequestClose(); }, "Ghost");
        back.Name = "NavigateBack";
        back.Padding = new Thickness(12, 6);
        back.IsEnabled = view.CanClose;
        view.AvailabilityChanged += () => back.IsEnabled = view.CanClose;
        DockPanel.SetDock(back, modal ? Dock.Right : Dock.Left);
        nav.Children.Add(back);
        var pan = new Button { Classes = { "Compact" }, Content = "Right →", IsVisible = false };
        DockPanel.SetDock(pan, Dock.Right);
        nav.Children.Add(pan);
        var title = Label(depth == 0 && !modal && sessionLabel.Length > 0 ? sessionLabel : view.Title, 13, Palette.Sub);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.TextWrapping = TextWrapping.NoWrap;
        title.VerticalAlignment = VerticalAlignment.Center;
        title.Margin = new Thickness(10, 0);
        nav.Children.Add(title);
        var bar = new Border { Background = Palette.Panel, BorderBrush = Palette.Grid, BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(6, 4), Child = nav };
        DockPanel.SetDock(bar, Dock.Top);
        surface.Children.Add(bar);

        // Keep the navigation accessible even on a screen smaller than a plot.
        var scroll = new ScrollViewer
        {
            Content = view, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        // The charts handle horizontal drags themselves. Provide a touch target
        // to reach either end of a desktop view on a narrow screen.
        bool AtEnd() => scroll.Offset.X >= scroll.Extent.Width - scroll.Viewport.Width - 1;
        pan.Click += (_, _) =>
        {
            var x = AtEnd() ? 0 : scroll.Offset.X + scroll.Viewport.Width * .9;
            scroll.Offset = new Vector(x, scroll.Offset.Y);
        };
        scroll.ScrollChanged += (_, _) =>
        {
            pan.IsVisible = scroll.Extent.Width > scroll.Viewport.Width + 1;
            pan.Content = AtEnd() ? "← Left" : "Right →";
        };
        scroll.SizeChanged += (_, e) =>
        {
            view.Width = Math.Max(view.MinWidth, Math.Floor(e.NewSize.Width));
            view.Height = Math.Max(view.MinHeight, Math.Floor(e.NewSize.Height));
        };
        surface.Children.Add(scroll);
        var layer = new Border { Child = surface };
        if (modal)
        {
            layer.Background = Palette.Ink("641B1A16");
            layer.Padding = new Thickness(10);
            surface.MaxWidth = Math.Max(view.MinWidth, idealWidth);
            surface.MaxHeight = Math.Max(view.MinHeight, idealHeight) + 42;
        }
        else previous.IsVisible = false;

        // The inactive layer must not receive Tab, Space or keyboard shortcuts.
        previous.IsEnabled = false;
        pages.Push(view);
        layers.Children.Add(layer);
        view.Focusable = true;
        view.Focus();
        if (depth > 0 || modal)
            view.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape || pages.FirstOrDefault() != view || !view.CanClose) return;
                e.Handled = true;
                view.OnRequestClose();
            };
    }

    internal bool Pop(StudioWindow view)
    {
        if (!pages.TryPeek(out var top) || top != view) return false;
        pages.Pop();
        layers.Children.RemoveAt(layers.Children.Count - 1);
        var prior = layers.Children[^1];
        prior.IsVisible = true;
        prior.IsEnabled = true;
        if (pages.TryPeek(out var active)) active.Focus();
        else { sessionLabel = ""; importButton.Focus(); }
        return true;
    }

    async void PickFiles()
    {
        if (picking || pages.Count > 0) return;
        picking = true;
        try
        {
            var paths = await BrowserFiles.PickAsync();
            if (paths.Length > 0) await OpenFiles(paths);
        }
        catch (Exception ex) { await Dialogs.Alert(this, "Could not open files", ex.Message); }
        finally { picking = false; }
    }

    async void DropFiles(string[] paths)
    {
        if (paths.Length == 0) return;
        try { await OpenFiles(paths); }
        catch (Exception ex) { await Dialogs.Alert(this, "Could not open files", ex.Message); }
    }

    async Task OpenFiles(string[] paths)
    {
        if (pages.Count == 0)
        {
            var compare = new CompareWindow();
            sessionLabel = "Activity files";
            _ = compare.ShowDialog(this);
            await compare.Import(paths);
        }
        else if (pages.Peek() is CompareWindow existing) await existing.Import(paths);
        else
        {
            BrowserFiles.Cleanup(paths);
            await Dialogs.Alert(this, "Finish this step first", "Return to the comparison or home screen before dropping files.");
        }
    }

    async void RecordLive()
    {
        if (pages.Count != 0) return;
        var live = new LiveView();
        await live.ShowDialog(this);
    }

    void Compare(Activity[] sources, string label)
    {
        if (pages.Count != 0) return;
        var compare = new CompareWindow();
        sessionLabel = label;
        compare.AddActivities(sources);
        _ = compare.ShowDialog(this);
    }
}
