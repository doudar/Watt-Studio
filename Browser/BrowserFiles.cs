using System.IO.Compression;
using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;

namespace WattStudio;

// Browser-only, ephemeral paths. No drive access, upload, or persistent ride cache.
static partial class BrowserFiles
{
    const int MaxBytes = 128 * 1024 * 1024;
    const int Chunk = 1024 * 1024;
    const string Root = "/imports/";
    const string Activities = ".fit,.gpx,.csv,.zip,.jsonl";
    sealed record Selection(int id, string name, long size);
    internal static event Action<string[]>? Dropped;

    [JSImport("globalThis.wattFiles.pick")]
    private static partial Task<string> Pick(string accept, bool multiple);
    [JSImport("globalThis.wattFiles.listen")]
    static partial void Listen([JSMarshalAs<JSType.Function<JSType.String>>] Action<string> onDrop);
    [JSImport("globalThis.wattFiles.read")]
    private static partial Task<JSObject> Read(int id, int start, int count);
    [JSImport("globalThis.wattFiles.release")]
    static partial void Release(int id);
    [JSImport("globalThis.wattFiles.download")]
    static partial void Save(string name, byte[] data);
    [JSImport("globalThis.wattFiles.openUrl")]
    internal static partial void OpenUrl(string url);

    internal static void Initialize(BrowserShell shell)
    {
        Directory.CreateDirectory("/exports");
        Listen(async json =>
        {
            try { Dropped?.Invoke(await Stage(json)); }
            catch (Exception ex) { await Dialogs.Alert(shell, "Could not open files", ex.Message); }
        });
    }

    internal static async Task<string[]> PickAsync(string? accept = null)
        => await Stage(await Pick(accept ?? Activities, accept == null), accept ?? Activities);

    static async Task<string[]> Stage(string json, string accept = Activities)
    {
        var files = JsonSerializer.Deserialize<Selection[]>(json) ?? [];
        var paths = new List<string>();
        string batch = Root + Guid.NewGuid().ToString("N");
        try
        {
            if (files.Length == 0) return [];
            if (files.Length > 16 || files.Sum(f => f.size) > MaxBytes)
                throw new InvalidDataException("Select up to eight activities and their telemetry files, totaling at most 128 MB per import.");
            var extensions = accept.Split(',');
            foreach (var f in files)
                if (!extensions.Contains(Path.GetExtension(f.name), StringComparer.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Unsupported file. Choose {accept.Replace(",", ", ")}.");
            var sidecars = files.Where(f => Extension(f) == ".jsonl").ToList();
            if (files.Length - sidecars.Count > 8)
                throw new InvalidDataException("Choose up to eight activities at once.");
            long remaining = MaxBytes;
            foreach (var f in files.Where(f => Extension(f) != ".jsonl"))
            {
                // Give each input an isolated folder, even for identical base names.
                string folder = Path.Combine(batch, f.id.ToString());
                Directory.CreateDirectory(folder);
                var path = Path.Combine(folder, Leaf(f.name));
                await Copy(f, path);
                if (Extension(f) == ".zip")
                {
                    path = Unpack(path, folder, ref remaining);
                }
                else
                {
                    remaining -= f.size;
                    if (Extension(f) == ".csv")
                    {
                        var companion = sidecars.FirstOrDefault(x => string.Equals(
                            Path.GetFileNameWithoutExtension(x.name), Path.GetFileNameWithoutExtension(f.name),
                            StringComparison.OrdinalIgnoreCase));
                        if (companion != null)
                        {
                            string dst = Ride.Sidecar(path);
                            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                            await Copy(companion, dst);
                            remaining -= companion.size;
                            sidecars.Remove(companion);
                        }
                    }
                }
                if (remaining < 0) throw new InvalidDataException("Expanded activities exceed 128 MB.");
                paths.Add(path);
            }
            if (sidecars.Count != 0)
                throw new InvalidDataException("Select each telemetry JSONL together with its matching session CSV, or open a Watt-Studio ZIP.");
            return paths.ToArray();
        }
        catch
        {
            if (Directory.Exists(batch)) Directory.Delete(batch, true);
            throw;
        }
        finally { foreach (var f in files) Release(f.id); }
    }

    static string Extension(Selection f) => Path.GetExtension(f.name).ToLowerInvariant();
    static string Leaf(string name)
    {
        if (name is "" or "." or ".." || name.IndexOfAny(['/', '\\', '\0']) >= 0)
            throw new InvalidDataException("Invalid filename.");
        return name;
    }
    static async Task Copy(Selection f, string path)
    {
        using var output = File.Create(path);
        for (int offset = 0; offset < f.size; offset += Chunk)
        {
            using var chunk = await Read(f.id, offset, Chunk);
            var bytes = chunk.GetPropertyAsByteArray("bytes")!;
            if (bytes.Length != Math.Min(f.size - offset, Chunk))
                throw new IOException("The selected file changed. Choose the file again.");
            output.Write(bytes);
        }
    }

    // Only copy the two known session members, never arbitrary archive paths.
    static string Unpack(string archive, string folder, ref long remaining)
    {
        using (var zip = ZipFile.OpenRead(archive))
        {
            var recordings = zip.Entries.Where(e => e.FullName == e.Name &&
                e.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (recordings.Length != 1)
                throw new InvalidDataException("Choose a Watt-Studio ZIP with one session CSV at its root.");
            var csv = recordings[0];
            string path = Path.Combine(folder, Leaf(csv.Name));
            string sidecar = Ride.Sidecar(path);
            var extra = zip.GetEntry("Telemetry/" + Path.GetFileName(sidecar));
            Extract(csv, path, ref remaining);
            if (extra != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(sidecar)!);
                Extract(extra, sidecar, ref remaining);
            }
            return path;
        }
    }

    static void Extract(ZipArchiveEntry entry, string destination, ref long remaining)
    {
        if (entry.Length > remaining) throw new InvalidDataException("Expanded activities exceed 128 MB.");
        using var input = entry.Open();
        using var output = File.Create(destination);
        var buffer = new byte[65536];
        int count;
        while ((count = input.Read(buffer)) != 0)
        {
            remaining -= count;
            if (remaining < 0) throw new InvalidDataException("Expanded activities exceed 128 MB.");
            output.Write(buffer, 0, count);
        }
    }

    internal static void Cleanup(string[] paths)
    {
        foreach (string path in paths)
        {
            var batch = Directory.GetParent(path)?.Parent;
            if (batch?.Parent?.FullName == "/imports" && Guid.TryParseExact(batch.Name, "N", out _) && batch.Exists)
                batch.Delete(true);
        }
    }

    internal static void Download(string path)
    {
        Save(Path.GetFileName(path), File.ReadAllBytes(path));
        File.Delete(path);
    }
}
