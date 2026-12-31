using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WattStudio;

sealed record UpdatePackage(string Name, string Url, long Size, string Sha256);

sealed record DesktopRelease(Version Version, UpdatePackage? Package)
{
    const string Releases = "https://github.com/doudar/Watt-Studio/releases";
    public static Version Installed { get; } = new(typeof(App).Assembly.GetName().Version!.ToString(3));
    public string NotesUrl => $"{Releases}/tag/v{Version}";

    public static async Task<DesktopRelease> Latest(HttpClient http, CancellationToken token)
    {
        var json = await http.GetStringAsync("https://api.github.com/repos/doudar/Watt-Studio/releases/latest", token)
            .ConfigureAwait(false);
        return Parse(json, RuntimeInformation.RuntimeIdentifier);
    }

    internal static DesktopRelease Parse(string json, string rid)
    {
        static JsonElement Field(JsonElement obj, string name) =>
            obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var value) ? value : default;
        static string? Text(JsonElement obj, string name) =>
            Field(obj, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var tag = Text(root, "tag_name");
        if (Field(root, "draft").ValueKind != JsonValueKind.False ||
            Field(root, "prerelease").ValueKind != JsonValueKind.False ||
            tag is not ['v', ..] || !System.Version.TryParse(tag.AsSpan(1), out var version) ||
            version.Build < 0 || version.Revision >= 0 || tag != $"v{version}")
            throw new InvalidDataException("Expected a stable Watt-Studio release tagged vX.Y.Z.");

        // CI adds each platform independently, sometimes after the release becomes Latest.
        var extension = rid switch
        {
            "win-x64" => "msi",
            "linux-x64" => "deb",
            "osx-x64" or "osx-arm64" => "pkg",
            _ => null
        };
        var assets = Field(root, "assets");
        if (extension == null || assets.ValueKind != JsonValueKind.Array) return new(version, null);
        string name = $"Watt-Studio-{version}-{rid}.{extension}";
        string url = $"{Releases}/download/{tag}/{name}";
        foreach (var asset in assets.EnumerateArray())
        {
            var size = Field(asset, "size");
            if (Text(asset, "name") == name && Text(asset, "browser_download_url") == url &&
                Text(asset, "state") == "uploaded" && size.ValueKind == JsonValueKind.Number &&
                size.TryGetInt64(out long bytes) && bytes is > 0 and <= 512 * 1024 * 1024 &&
                Text(asset, "digest") is string digest && Regex.IsMatch(digest, @"\Asha256:[a-f0-9]{64}\z"))
                return new(version, new UpdatePackage(name, url, bytes, digest[7..]));
        }
        return new(version, null);
    }
}
