using System.Net.Http;
using Avalonia.Media.Imaging;

namespace WattStudio;

// Only the currently displayed viewport can queue requests. There is no
// route prefetch, and offline views never call the network or disk cache.
readonly record struct Tile(int Z, int X, int Y);
sealed class TileCache(HttpClient http, string? directory)
{
    public static readonly TileCache Shared = new(
        new HttpClient { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 2_097_152 },
        OperatingSystem.IsBrowser() ? null :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Watt-Studio", "OSM"));
    readonly SemaphoreSlim limit = new(2);
    static Bitmap Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return new Bitmap(stream);
    }
    public async Task<Bitmap?> Get(Tile tile, CancellationToken token)
    {
        await limit.WaitAsync(token).ConfigureAwait(false);
        Bitmap? old = null;
        try
        {
            // The browser supplies its own HTTP cache and identifying headers.
            string? path = directory == null ? null : Path.Combine(directory, $"{tile.Z}-{tile.X}-{tile.Y}.png");
            try
            {
                if (path != null && File.Exists(path))
                {
                    old = Decode(await File.ReadAllBytesAsync(path, token).ConfigureAwait(false));
                    if (File.GetLastWriteTimeUtc(path) > DateTime.UtcNow) return old;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { /* Try the network for unreadable entries. */ }
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://tile.openstreetmap.org/{tile.Z}/{tile.X}/{tile.Y}.png");
            if (!OperatingSystem.IsBrowser())
            {
                request.Headers.UserAgent.ParseAdd("Watt-Studio/2.0 (+https://github.com/doudar/Watt-Studio)");
                request.Version = System.Net.HttpVersion.Version20;
            }
            using var response = await http.SendAsync(request, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return old;
            var bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            var result = Decode(bytes);
            old?.Dispose();
            var cache = response.Headers.CacheControl;
            if (directory != null && path != null && cache?.NoStore != true && cache?.NoCache != true)
            {
                var ttl = cache?.MaxAge ?? (response.Content.Headers.Expires - DateTimeOffset.UtcNow) ?? TimeSpan.FromDays(7);
                try
                {
                    Directory.CreateDirectory(directory);
                    await File.WriteAllBytesAsync(path, bytes, token).ConfigureAwait(false);
                    // Use the modification time as the expiry instant for this cache entry.
                    File.SetLastWriteTimeUtc(path, DateTime.UtcNow + ttl);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return result;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            token.ThrowIfCancellationRequested();
            return old;
        }
        finally { limit.Release(); }
    }
}

sealed partial class TrackView
{
    internal TileCache Provider { get; init; } = TileCache.Shared;
    const double Earth = 40075016.686;
    Point mid;
    bool showMap;
    CancellationTokenSource? requests;
    readonly Dictionary<Tile, Bitmap?> tiles = [];
    readonly HashSet<Tile> fetching = [];
    string tileStatus = "";
    public bool ShowMap
    {
        get => showMap;
        set
        {
            if (showMap == value) return;
            showMap = value;
            ResetTiles();
            InvalidateVisual();
        }
    }
    internal static Point Project(Location p, double origin)
    {
        double lat = Math.Clamp(p.Lat, -85.05112878, 85.05112878) * Math.PI / 180;
        return new((origin + (p.Lon - origin + 540) % 360 - 180 + 180) / 360,
            .5 - Math.Asinh(Math.Tan(lat)) / (2 * Math.PI));
    }
    double MetresPerPixel => Earth / Math.Cosh(2 * Math.PI * Math.Clamp(.5 - mid.Y + pan.Y / (scale * zoom), -.5, .5)) / (scale * zoom);
    void ResetTiles()
    {
        requests?.Cancel(); requests?.Dispose(); requests = null;
        fetching.Clear(); ClearTiles(); tileStatus = "";
    }
    void ClearTiles()
    {
        foreach (var image in tiles.Values) image?.Dispose();
        tiles.Clear();
    }
    async Task RequestTile(Tile tile, CancellationToken token)
    {
        try
        {
            await Task.Delay(240, token);
            if (!showMap) return;
            var image = OperatingSystem.IsBrowser()
                ? await Provider.Get(tile, token)
                : await Task.Run(() => Provider.Get(tile, token), token);
            if (token.IsCancellationRequested) { image?.Dispose(); return; }
            tiles[tile] = image;
            InvalidateVisual();
        }
        catch (OperationCanceledException) { }
        finally { if (!token.IsCancellationRequested) fetching.Remove(tile); }
    }
    void DrawTiles(DrawingContext dc)
    {
        double width = scale * zoom;
        int z = (int)Math.Clamp(Math.Round(Math.Log2(width / 256)), 0, 19);
        int n = 1 << z;
        var size = width / n;
        double left = Center.X + pan.X - mid.X * width, top = Center.Y + pan.Y - mid.Y * width;
        bool failed = false;
        requests ??= new();
        for (int y = Math.Max(0, (int)Math.Floor(-top / size)); y < n && top + y * size < Bounds.Height; y++)
        {
            for (int x = (int)Math.Floor(-left / size); left + x * size < Bounds.Width; x++)
            {
                var tile = new Tile(z, (x % n + n) % n, y);
                if (tiles.TryGetValue(tile, out var bitmap))
                {
                    if (bitmap == null) failed = true;
                    else dc.DrawImage(bitmap, new Rect(left + x * size, top + y * size, size + .45, size + .45));
                }
                else if (fetching.Add(tile)) _ = RequestTile(tile, requests.Token);
            }
        }
        tileStatus = failed ? "Map unavailable in places · tracks remain visible" : fetching.Count > 0 ? "Loading map…" : "";
    }
    static readonly Brush creditInk = WattStudio.Theme.Ink("386274");
    Rect Credit => new(Math.Max(0, Bounds.Width - 205), Math.Max(0, Bounds.Height - 24), 205, 24);
    void Attribution(DrawingContext dc)
    {
        if (!ShowMap) return;
        dc.DrawRectangle(WattStudio.Theme.Panel, null, Credit);
        Text(dc, "© OpenStreetMap contributors", Credit.X + 9, Credit.Y + 4, creditInk);
        if (tileStatus != "")
        {
            dc.DrawRectangle(WattStudio.Theme.Panel, null, new Rect(5, 5, 286, 24));
            Text(dc, tileStatus, 12, 9, WattStudio.Theme.Sub, 279);
        }
    }
}
