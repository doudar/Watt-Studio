namespace WattStudio;

#if BROWSER
// A browser tab has one top level. Shared studio views are ordinary controls
// stacked by BrowserShell, with the same asynchronous lifetime as desktop dialogs.
public class StudioWindow : UserControl
{
    BrowserShell? host;
    TaskCompletionSource? completion;
    bool canClose = true;
    public string Title { get; set; } = "";
    public WindowStartupLocation WindowStartupLocation { get; set; }
    public bool ShowInTaskbar { get; set; }
    public event EventHandler? Opened;
    public event EventHandler? Closed;
    internal event Action? AvailabilityChanged;
    internal bool CanClose
    {
        get => canClose;
        set { canClose = value; AvailabilityChanged?.Invoke(); }
    }
    internal virtual void OnRequestClose()
    {
        if (CanClose) Close();
    }

    public Task ShowDialog(StudioWindow owner)
    {
        if (completion != null) throw new InvalidOperationException("This window is already open.");
        host = owner as BrowserShell ?? owner.host ?? throw new InvalidOperationException("Open the parent view first.");
        var pending = completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Push(this);
        Opened?.Invoke(this, EventArgs.Empty);
        return pending.Task;
    }

    public void Close()
    {
        if (completion is not { } pending || host == null || !host.Pop(this)) return;
        completion = null;
        host = null;
        Closed?.Invoke(this, EventArgs.Empty);
        pending.TrySetResult();
    }
}
#else
public class StudioWindow : Window { }
#endif
