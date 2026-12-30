using System.Security.Cryptography;

namespace WattStudio;

partial class MainWindow
{
    sealed class MockInstaller(byte[] bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var content = new ByteArrayContent(bytes);
            // Exercise stream limits even when the server omits Content-Length.
            content.Headers.ContentLength = null;
            return Task.FromResult(new HttpResponseMessage { Content = content });
        }
    }

    sealed class DownloadProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    static async Task CheckUpdateDownload()
    {
        byte[] bytes = new byte[128 * 1024];
        bytes[^1] = 42;
        var package = new UpdatePackage("fixture.msi", "https://example.invalid/fixture.msi",
            bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        using var http = new HttpClient(new MockInstaller(bytes));
        var reports = new List<int>();
        var progress = new DownloadProgress(reports.Add);
        var staged = await DownloadedUpdate.Download(http, package, progress, CancellationToken.None);
        try
        {
            Verify(reports.Count > 1 && reports[0] is > 0 and < 100 && reports[^1] == 100 &&
                reports.SequenceEqual(reports.Distinct().Order()), "installer download progress");
            await staged.Verify(CancellationToken.None);
            if (OperatingSystem.IsWindows())
                Verify(File.ReadAllText(staged.FileName + ":Zone.Identifier").Contains("ZoneId=3"), "installer internet zone");
            var changed = (byte[])bytes.Clone();
            changed[0]++;
            await File.WriteAllBytesAsync(staged.FileName, changed);
            try { await staged.Verify(CancellationToken.None); Verify(false, "reject changed installer before opening"); }
            catch (InvalidDataException) { }
        }
        finally { staged.Delete(); }
        Verify(!Directory.Exists(Path.GetDirectoryName(staged.FileName)), "remove staged installer and directory");

        foreach (var invalid in new[] {
            package with { Size = bytes.Length - 1 }, package with { Size = bytes.Length + 1 },
            package with { Sha256 = new string('0', 64) } })
        {
            try { (await DownloadedUpdate.Download(http, invalid, progress, CancellationToken.None)).Delete(); }
            catch (InvalidDataException) { continue; }
            Verify(false, "reject oversized, truncated or corrupt installer");
        }

        using var cancel = new CancellationTokenSource();
        var interrupt = new DownloadProgress(_ => cancel.Cancel());
        try { (await DownloadedUpdate.Download(http, package, interrupt, cancel.Token)).Delete(); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return; }
        Verify(false, "cancel an in-progress installer download");
    }
}
