#if BROWSER
using OwnerWindow = WattStudio.StudioWindow;
#else
using OwnerWindow = Avalonia.Controls.Window;
#endif

namespace WattStudio;

public partial class EventWindow : StudioWindow
{
    public EventWindow() => InitializeComponent();
    internal EventWindow(string path, EventCsv report) : this()
    {
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Heading.Text = $"Flagged events ({report.Rows.Count:N0})";
        FileName.Text = Path.GetFileName(path);
        string axis = report.Mode switch
        {
            Alignment.Clock => "UTC clock",
            Alignment.Elapsed => "Elapsed seconds",
            _ => "Point order"
        };
        string unit = report.Unit == "" ? "" : $"     ·     Readings in {report.Unit}";
        Context.Text = $"Reference   {report.Reference}     ·     {axis}{unit}";
        ToolTip.SetTip(Context, Context.Text);
        EventList.ItemsSource = report.Rows;
    }

    internal static async Task<bool> TryOpen(OwnerWindow owner, string path)
    {
        if (!Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase)) return false;
        var report = await CompareWindow.ComputeAsync(() => EventCsv.TryRead(path));
        if (report == null) return false;
        if (owner.IsVisible) await new EventWindow(path, report).ShowDialog(owner);
        return true;
    }
}
