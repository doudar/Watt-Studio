using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace WattStudio;

partial class MainWindow
{
    sealed class MockUpdates : HttpMessageHandler
    {
        public bool Offline, Pending;
        public Version Version = DesktopRelease.Installed;
        public readonly byte[] Bytes = new byte[1_000_000];
        public int Checks, Downloads;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (Offline) throw new HttpRequestException("Offline");
            var rid = RuntimeInformation.RuntimeIdentifier;
            string extension = OperatingSystem.IsWindows() ? "msi" : OperatingSystem.IsMacOS() ? "pkg" : "deb";
            string name = $"Watt-Studio-{Version}-{rid}.{extension}";
            string url = $"https://github.com/doudar/Watt-Studio/releases/download/v{Version}/{name}";
            if (request.RequestUri?.AbsoluteUri == url)
            {
                Downloads++;
                return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(Bytes) });
            }
            Verify(request.RequestUri?.AbsoluteUri == "https://api.github.com/repos/doudar/Watt-Studio/releases/latest" &&
                request.Headers.UserAgent.ToString().StartsWith("Watt-Studio/"), "stable release request");
            Checks++;
            string digest = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Bytes));
            var asset = new { name, state = "uploaded", size = Bytes.Length, digest, browser_download_url = url };
            var json = JsonSerializer.Serialize(new {
                tag_name = $"v{Version}", draft = false, prerelease = false, assets = Pending ? [] : new[] { asset }
            });
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(json) });
        }
    }

    static async Task CheckUpdateFlow()
    {
        var server = new MockUpdates { Offline = true };
        var w = new MainWindow(server) { folder = Path.GetFullPath("TestRides") };
        w.timer.Stop();
        w.Show();
        await w.CheckForUpdates(automatic: true);
        Verify(!w.UpdateBanner.IsVisible, "startup check silent offline");
        await w.CheckForUpdates();
        Verify(w.UpdateBanner.IsVisible && w.UpdateAction.Content is "Retry", "manual check offers retry offline");
        server.Offline = false;
        await w.CheckForUpdates(automatic: true);
        Verify(!w.UpdateBanner.IsVisible && server.Checks == 1, "no update for same version");
        await w.CheckForUpdates();
        Verify(w.UpdateTitle.Text!.Contains("up to date"), "manual check confirms current version");
        var current = DesktopRelease.Installed;
        server.Version = new(0, 0, 0);
        await w.CheckForUpdates(automatic: true);
        Verify(!w.UpdateBanner.IsVisible && w.available == null, "never offer a downgrade");
        server.Version = new(current.Major, current.Minor, current.Build + 1);
        server.Pending = true;
        await w.CheckForUpdates();
        Verify(w.ReleaseNotes.IsVisible && w.UpdateAction.Content is "Check again", "installer still building");
        server.Pending = false;
        await w.CheckForUpdates(automatic: true);
        if (RuntimeInformation.RuntimeIdentifier is not ("win-x64" or "linux-x64" or "osx-arm64" or "osx-x64"))
        {
            Verify(w.ReleaseNotes.Content is "View release" && w.available?.Package == null, "unsupported platform fallback");
            w.Close();
            return;
        }
        Verify(w.UpdateAction.Content is "Download update" && server.Downloads == 0, "startup offers download without fetching it");
        Render(w, "update");
        await w.DownloadUpdate(w.available!.Package!);
        Verify(w.UpdateAction.Content is "Open installer" && server.Downloads == 1, "separate verified install action");
        w.DismissUpdateClick(w, new());
        server.Offline = true;
        w.UpdatesClick(w, new());
        Verify(w.UpdateBanner.IsVisible && w.UpdateAction.Content is "Open installer", "reopen staged download offline");
        w.DemoClick(w, new());
        Render(w, "update-ready", 980, 650);
        w.RecordClick(w, new());
        bool launched = false;
        await w.OpenInstaller(_ => launched = true);
        Verify(w.Recording && !launched && !w.UpdateBanner.IsVisible && !w.UpdatesButton.IsEnabled, "no installer during recording");
        w.Stop();
        Verify(w.UpdateBanner.IsVisible && w.UpdatesButton.IsEnabled, "update returns after saving");
        var path = w.staged!.FileName;
        File.WriteAllText(path, "changed");
        await w.OpenInstaller(_ => launched = true);
        Verify(!launched && !File.Exists(path) && w.UpdateAction.Content is "Download update", "discard changed package before launch");
        server.Offline = false;
        await w.DownloadUpdate(w.available.Package!);
        path = w.staged!.FileName;
        server.Bytes[0]++;
        await w.CheckForUpdates();
        Verify(!File.Exists(path) && w.staged == null && w.UpdateAction.Content is "Download update", "changed release digest invalidates download");
        await w.DownloadUpdate(w.available!.Package!);
        path = w.staged!.FileName;
        await w.OpenInstaller(_ => throw new IOException());
        Verify(w.IsVisible && w.staged != null, "stay open on launcher failure");
        await w.OpenInstaller(file => launched = file == path);
        Verify(launched && File.Exists(path), "handoff verified package to system installer");
        if (w.IsVisible) w.Close();
        w.staged!.Delete();
    }

    static void CheckReleaseMetadata()
    {
        const string releases = "https://github.com/doudar/Watt-Studio/releases";
        string hash = new('a', 64);
        string Fixture(string suffix = "win-x64.msi")
        {
            string name = $"Watt-Studio-2.1.10-{suffix}";
            return $$"""
                {"tag_name":"v2.1.10","draft":false,"prerelease":false,"assets":[
                  {"name":"Watt-Studio.html"},
                  {"name":"{{name}}","state":"uploaded","size":1234,"digest":"sha256:{{hash}}",
                   "browser_download_url":"{{releases}}/download/v2.1.10/{{name}}"}
                ]}
                """;
        }

        Verify(DesktopRelease.Installed.Revision == -1 && DesktopRelease.Installed.Build >= 0, "three-part installed version");
        foreach (var suffix in new[] { "win-x64.msi", "linux-x64.deb", "osx-x64.pkg", "osx-arm64.pkg" })
        {
            var release = DesktopRelease.Parse(Fixture(suffix), suffix.Split('.')[0]);
            string name = $"Watt-Studio-2.1.10-{suffix}";
            Verify(release.Version > new Version(2, 1, 9) && release.NotesUrl == $"{releases}/tag/v2.1.10" &&
                release.Package == new UpdatePackage(name, $"{releases}/download/v2.1.10/{name}", 1234, hash),
                "select verified installer for " + suffix);
        }

        var json = Fixture();
        foreach (string rid in new[] { "linux-x64", "win-arm64" })
            Verify(DesktopRelease.Parse(json, rid).Package == null, "missing or unsupported platform " + rid);
        foreach (var (from, to) in new[] {
            ("uploaded", "starter"), ("1234", "0"), ("1234", "536870913"), ("digest", "missing"),
            (hash, hash[..63]), (hash, new string('z', 64)), ("sha256:", "sha512:"),
            ("github.com", "github.com.example.org"), ("https:", "http:"), ("/download/v2.1.10/", "/download/v2.1.9/"),
            ("win-x64.msi", "win-x64.exe") })
        {
            var release = DesktopRelease.Parse(json.Replace(from, to), "win-x64");
            Verify(release.Package == null && release.Version == new Version(2, 1, 10), "release link only for " + to);
        }
        foreach (string invalid in new[] {
            "{", "[]", json.Replace("\"draft\":false", "\"draft\":true"), json.Replace("\"prerelease\":false", "\"prerelease\":true"),
            json.Replace("v2.1.10", "v2.1.10-beta"), json.Replace("v2.1.10", "2.1.10"), json.Replace("v2.1.10", "v2.1"),
            json.Replace("v2.1.10", "v2.1.10.0"), json.Replace("v2.1.10", "v2.1.010") })
        {
            try { DesktopRelease.Parse(invalid, "win-x64"); }
            catch (Exception ex) when (ex is InvalidDataException or JsonException) { continue; }
            Verify(false, "reject invalid or unstable release");
        }
    }
}
