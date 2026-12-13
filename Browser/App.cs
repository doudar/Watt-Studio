using Avalonia.Browser;
using Avalonia.Controls.ApplicationLifetimes;
using System.Runtime.InteropServices.JavaScript;

namespace WattStudio;

public partial class App : Application
{
    internal static bool IsTesting => false;

    [JSImport("globalThis.wattAsset")]
    private static partial string ResolveAsset(string name);

    public static Task Main()
    {
        var options = new BrowserPlatformOptions();
        if (JSHost.GlobalThis.HasProperty("wattAsset"))
            options.FrameworkAssetPathResolver = ResolveAsset;
        return AppBuilder.Configure<App>().WithInterFont().StartBrowserAppAsync("out", options);
    }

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
