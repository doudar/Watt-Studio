namespace WattStudio;

partial class MainWindow
{
    readonly HttpClient updateHttp;
    CancellationTokenSource? updateJob;
    DesktopRelease? available;
    DownloadedUpdate? staged;
    bool showUpdate, keepDownload;

    void CancelUpdates()
    {
        updateJob?.Cancel();
        if (!keepDownload) staged?.Delete();
        updateHttp.Dispose();
    }

    void ShowUpdate(string title, string status, string? action, bool visible = true)
    {
        showUpdate = visible;
        UpdateBanner.IsVisible = visible && !Recording;
        UpdateTitle.Text = title;
        UpdateStatus.Text = status;
        ReleaseNotes.IsVisible = available != null;
        ReleaseNotes.Content = available?.Package == null ? "View release" : "Release notes";
        ShowPackage.IsVisible = !OperatingSystem.IsWindows() && staged != null && action != null;
        UpdateAction.Content = action;
        UpdateAction.IsVisible = action != null;
        UpdateDismiss.Content = action == null ? "Cancel" : available == null ? "Dismiss" : "Later";
        UpdateProgress.IsVisible = false;
    }

    void ShowAvailable(string? message = null)
    {
        var release = available!;
        string current = $"Installed version {DesktopRelease.Installed}";
        string verified = OperatingSystem.IsWindows()
            ? "Download verified. Save your work before closing Watt-Studio."
            : "Download verified. Close Watt-Studio before continuing in the installer.";
        var (status, action) = release.Package switch
        {
            null => ($"{current}. No verified installer is available for this system yet.", "Check again"),
            _ when staged != null => (verified, "Open installer"),
            var package => ($"{current}  ·  {package.Size / 1e6:0.#} MB", "Download update")
        };
        ShowUpdate($"Watt-Studio {release.Version} is available", message ?? status, action);
    }

    async void UpdatesClick(object? sender, RoutedEventArgs e)
    {
        if (staged != null && updateJob == null && !showUpdate) ShowAvailable();
        else await CheckForUpdates();
    }

    async Task CheckForUpdates(bool automatic = false)
    {
        if (Recording) return;
        if (updateJob != null)
        {
            // A manual check can join the silent startup request.
            UpdateBanner.IsVisible = showUpdate = true;
            return;
        }
        var previous = staged == null ? null : available;
        available = null;
        ShowUpdate("Checking for updates…", $"Installed version {DesktopRelease.Installed}", null, !automatic);
        using var job = updateJob = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            var latest = await DesktopRelease.Latest(updateHttp, job.Token);
            job.Token.ThrowIfCancellationRequested();
            if (staged != null && staged.Package != latest.Package)
            {
                if (!keepDownload) staged.Delete();
                staged = null;
                keepDownload = false;
            }
            if (latest.Version > DesktopRelease.Installed)
            {
                available = latest;
                ShowAvailable();
            }
            else ShowUpdate("Watt-Studio is up to date", $"Installed version {DesktopRelease.Installed}", "Check again", showUpdate);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            available = previous;
            if (staged != null && showUpdate) ShowAvailable("Couldn’t check again. Your verified download is still available.");
            else ShowUpdate("Couldn’t check for updates", "Check your connection or try again later.", "Retry", showUpdate);
        }
        finally { updateJob = null; }
    }

    void DismissUpdateClick(object? sender, RoutedEventArgs e)
    {
        updateJob?.Cancel();
        showUpdate = UpdateBanner.IsVisible = false;
    }

    void NotesClick(object? sender, RoutedEventArgs e)
    {
        if (available == null) return;
        try { Dialogs.OpenPath(available.NotesUrl); }
        catch { UpdateStatus.Text = $"Open {available.NotesUrl} in your browser."; }
    }

    void ShowPackageClick(object? sender, RoutedEventArgs e)
    {
        if (staged == null) return;
        string folder = Path.GetDirectoryName(staged.FileName)!;
        keepDownload = true;
        try { Dialogs.OpenPath(folder); }
        catch { UpdateStatus.Text = $"Installer folder: {folder}"; }
    }

    async void UpdateActionClick(object? sender, RoutedEventArgs e)
    {
        if (Recording || updateJob != null) return;
        if (available?.Package == null) await CheckForUpdates();
        else if (staged == null) await DownloadUpdate(available.Package);
        else if (!OperatingSystem.IsWindows() || await Dialogs.Prompt(this, "Close Watt-Studio and update?",
            "This closes Watt-Studio and all comparison windows. Save your work first. " +
            "Follow the prompts in the system installer to finish the update.", "Close and install"))
            await OpenInstaller(Dialogs.OpenPath);
    }

    async Task DownloadUpdate(UpdatePackage package)
    {
        using var job = updateJob = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        ShowUpdate($"Downloading Watt-Studio {available!.Version}", "Starting download…", null);
        UpdateProgress.Value = 0;
        UpdateProgress.IsVisible = true;
        var progress = new Progress<int>(percent =>
        {
            if (updateJob != job) return;
            UpdateProgress.Value = percent;
            UpdateStatus.Text = percent == 100 ? "Verifying download…" : $"{percent}% of {package.Size / 1e6:0.#} MB";
        });
        try
        {
            staged = await DownloadedUpdate.Download(updateHttp, package, progress, job.Token);
            job.Token.ThrowIfCancellationRequested();
            ShowAvailable();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            staged?.Delete();
            staged = null;
            if (showUpdate) ShowAvailable(ex is InvalidDataException
                ? "Verification failed. The file was discarded. Try downloading again."
                : "Download failed. Check your connection and free disk space, then try again.");
        }
        finally { updateJob = null; }
    }

    async Task OpenInstaller(Action<string> open)
    {
        if (Recording || updateJob != null || staged == null) return;
        using var job = updateJob = new CancellationTokenSource();
        ShowUpdate($"Watt-Studio {available!.Version}", "Verifying installer…", null);
        try
        {
            await staged.Verify(job.Token);
            job.Token.ThrowIfCancellationRequested();
            // A recording can begin while the disk check is in flight.
            if (Recording) { ShowAvailable(); return; }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (job.IsCancellationRequested) return;
            staged.Delete();
            staged = null;
            keepDownload = false;
            if (showUpdate) ShowAvailable("Couldn’t verify the installer. Download it again.");
            return;
        }
        finally { updateJob = null; }

        try { open(staged.FileName); }
        catch
        {
            ShowAvailable("Couldn’t open the installer. Try again or download it from Release notes.");
            return;
        }
        keepDownload = true;
        if (OperatingSystem.IsWindows()) Close();
        // A desktop launcher may open a package viewer or have no handler for .deb.
        else ShowAvailable("Close Watt-Studio before installing. If setup didn’t open, choose Show folder.");
    }
}
