using Avalonia.Browser;
using Avalonia.Controls.ApplicationLifetimes;

namespace WattStudio;

public partial class App : Application
{
    internal static bool IsTesting => false;

    public static Task Main() => AppBuilder.Configure<App>()
        .WithInterFont().StartBrowserAppAsync("out");

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is ISingleViewApplicationLifetime web)
        {
            var shell = new BrowserShell();
            web.MainView = shell;
            BrowserFiles.Initialize(shell);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
