using System.Diagnostics;
using System.Security.Cryptography;

namespace WattStudio;

sealed record DownloadedUpdate(UpdatePackage Package, string FileName)
{
    public static async Task<DownloadedUpdate> Download(HttpClient http, UpdatePackage package,
        IProgress<int> progress, CancellationToken token)
    {
        using var response = await http.GetAsync(package.Url, HttpCompletionOption.ResponseHeadersRead, token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long size && size != package.Size)
            throw new InvalidDataException("Installer size mismatch.");

        await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var folder = Directory.CreateTempSubdirectory("Watt-Studio-");
        string path = Path.Combine(folder.FullName, package.Name);
        var download = new DownloadedUpdate(package, path + ".partial");
        try
        {
            await using (var file = new FileStream(download.FileName, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 65536, useAsync: true))
            {
                byte[] buffer = new byte[65536];
                long received = 0;
                int last = 0;
                int count;
                while ((count = await source.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
                {
                    received += count;
                    if (received > package.Size) throw new InvalidDataException("Installer exceeds advertised size.");
                    await file.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                    int percent = (int)(100 * received / package.Size);
                    if (percent > last) progress.Report(last = percent);
                }
            }
            await download.Verify(token).ConfigureAwait(false);
            await download.MarkInternetDownload(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(download.FileName, path);
            return new(package, path);
        }
        catch
        {
            download.Delete();
            throw;
        }
    }

    // Check the file on disk both after writing it and immediately before opening it.
    public async Task Verify(CancellationToken token)
    {
        await using var file = new FileStream(FileName, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
        if (file.Length != Package.Size ||
            Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token).ConfigureAwait(false)) != Package.Sha256)
            throw new InvalidDataException("Installer verification failed.");
    }

    // Preserve the OS's normal checks for installers downloaded from the web.
    async Task MarkInternetDownload(CancellationToken token)
    {
        if (OperatingSystem.IsWindows())
            await File.WriteAllTextAsync(FileName + ":Zone.Identifier",
                $"[ZoneTransfer]\r\nZoneId=3\r\nHostUrl={Package.Url}\r\n", token).ConfigureAwait(false);
        else if (OperatingSystem.IsMacOS())
        {
            using var mark = Process.Start(new ProcessStartInfo("/usr/bin/xattr")
            {
                ArgumentList = { "-w", "com.apple.quarantine", $"0083;{DateTimeOffset.UtcNow.ToUnixTimeSeconds():x};Watt-Studio;", FileName }
            }) ?? throw new IOException("Could not tag the download.");
            await mark.WaitForExitAsync(token).ConfigureAwait(false);
            if (mark.ExitCode != 0) throw new IOException("Could not tag the download.");
        }
    }

    public void Delete()
    {
        try
        {
            File.Delete(FileName);
            Directory.Delete(Path.GetDirectoryName(FileName)!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
