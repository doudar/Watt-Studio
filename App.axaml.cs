using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;

namespace WattStudio;

public partial class App : Application
{
    internal static bool IsTesting { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        var app = AppBuilder.Configure<App>().WithInterFont();
        IsTesting = args is ["--self-test"];
        if (IsTesting)
            app.UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
        else
            app.UsePlatformDetect();
        return app.StartWithClassicDesktopLifetime(args);
    }
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (desktop.Args is ["--self-test"])
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Dispatcher.UIThread.Post(async () =>
                {
                    try
                    {
                        await new MainWindow().Check();
                        File.WriteAllText("test-result.txt", "Passed");
                        desktop.Shutdown(0);
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine(ex);
                        File.WriteAllText("test-result.txt", ex.ToString());
                        desktop.Shutdown(1);
                    }
                });
            }
            else if (OperatingSystem.IsWindows() && desktop.Args is ["--switch-radio", var from, var to])
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Dispatcher.UIThread.Post(async () =>
                {
                    await Receivers.RunElevated(from, to);
                    desktop.Shutdown();
                });
            }
            else desktop.MainWindow = new MainWindow();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
