namespace WattStudio;

public partial class App : Application
{
    async void RunChecks()
    {
        try
        {
            var window = new MainWindow();
            await window.Check();
            File.WriteAllText("test-result.txt", "Passed");
            Shutdown(0);
        }
        catch (Exception ex)
        {
            File.WriteAllText("test-result.txt", ex.ToString());
            Shutdown(1);
        }
    }
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--switch-radio", var from, var to])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            await Receivers.RunElevated(from, to);
            Shutdown();
            return;
        }
        if (e.Args.Length == 1 && e.Args[0] == "--self-test")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            RunChecks();
            return;
        }
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }
}
