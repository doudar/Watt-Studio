using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
#if BROWSER
using System.Runtime.InteropServices.JavaScript;
#endif

namespace WattStudio;

sealed class SensorColor
{
    public static readonly SensorColor[] Defaults =
    [
        new("E12535"), new("165DE2"), new("F5C400"), new("13834F"),
        new("873AC0"), new("F46A09"), new("008996"), new("33313F")
    ];

    public string Hex { get; }
    public SolidColorBrush Stroke { get; }
    public SolidColorBrush Text { get; }
    public bool NeedsOutline { get; }

    public static SensorColor? Parse(string? input)
    {
        var hex = input?.Trim();
        if (hex?.StartsWith('#') == true) hex = hex[1..];
        return hex is { Length: 6 } && hex.All(char.IsAsciiHexDigit) ? new(hex.ToUpperInvariant()) : null;
    }

    SensorColor(string hex)
    {
        Hex = hex;
        Stroke = Theme.Ink(hex);
        // Preserve the chosen stroke, even for white. Use a darker shade for
        // labels on the light panels and for the edges of low-contrast lines.
        var c = Stroke.Color;
        NeedsOutline = Luminance(c) > .37;
        while (Luminance(c) > .145)
            c = Color.FromRgb((byte)(c.R * .92), (byte)(c.G * .92), (byte)(c.B * .92));
        Text = c == Stroke.Color ? Stroke : new SolidColorBrush(c);
    }

    static double Luminance(Color c)
    {
        static double Linear(double v) => v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4);
        return .2126 * Linear(c.R / 255d) + .7152 * Linear(c.G / 255d) + .0722 * Linear(c.B / 255d);
    }
}

sealed partial class Ride
{
    SensorPalette? colors;
    SensorPalette Colors => colors ??= new(Names);
    public SensorColor ColorAt(int index) => Colors.At(index);
    public void SetColor(int index, string? hex) => Colors.Set(index, hex);
    public void InheritColors(Ride previous) => colors = new(Names, previous.Colors);
}

// Keep default slots stable when a sensor is removed or a chart is rebuilt.
// Only explicit overrides follow a label into a new session.
sealed class SensorPalette
{
    readonly string[] names;
    readonly int[] slots;
    readonly string?[] keys;

    public SensorPalette(string[] names, SensorPalette? previous = null)
    {
        this.names = names;
        keys = new string?[names.Length];
        slots = new int[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            int old = previous == null ? -1 : Array.IndexOf(previous.names, names[i]);
            slots[i] = old < 0 ? -1 : previous!.slots[old];
        }
        int next = 0;
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] >= 0) continue;
            while (slots.Contains(next)) next++;
            slots[i] = next++;
        }
    }

    // Persist a digest so the settings file doesn't contain sensor names or filenames.
    string Key(int i) => keys[i] ??= Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(names[i])));

    public SensorColor At(int i) => SensorPreferences.Get(Key(i)) ?? SensorColor.Defaults[slots[i] % SensorColor.Defaults.Length];
    public void Set(int i, string? hex) => SensorPreferences.Set(Key(i), names[i], hex);
}

[JsonSerializable(typeof(Dictionary<string, string>), TypeInfoPropertyName = "Colors")]
sealed partial class SensorSettingsJson : JsonSerializerContext { }

static partial class SensorPreferences
{
    static readonly Dictionary<string, SensorColor> overrides = Load();
    static event Action<string>? Changed;
    public static void Watch(Control view, Action<string> update)
    {
        view.AttachedToVisualTree += (_, _) => Changed += update;
        view.DetachedFromVisualTree += (_, _) => Changed -= update;
    }

    public static SensorColor? Get(string key) => overrides.GetValueOrDefault(key);
    public static void Set(string key, string name, string? hex)
    {
        if (hex == null) overrides.Remove(key);
        else if (SensorColor.Parse(hex) is { } color) overrides[key] = color;
        else throw new ArgumentException("Expected a six-digit RGB color.", nameof(hex));
        if (!App.IsTesting)
        {
            try
            {
                var values = overrides.ToDictionary(p => p.Key, p => p.Value.Hex);
                Save(JsonSerializer.Serialize(values, SensorSettingsJson.Default.Colors));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Session only. */ }
        }
        Changed?.Invoke(name);
    }

    static Dictionary<string, SensorColor> Load()
    {
        var result = new Dictionary<string, SensorColor>();
        if (App.IsTesting) return result;
        try
        {
            var json = Read();
            if (!string.IsNullOrEmpty(json) && JsonSerializer.Deserialize(json, SensorSettingsJson.Default.Colors) is { } stored)
                foreach (var (key, value) in stored)
                    if (key.Length == 64 && SensorColor.Parse(value) is { } color) result[key] = color;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { /* Use defaults. */ }
        return result;
    }

#if BROWSER
    [JSImport("globalThis.wattFiles.loadColors")] private static partial string Read();
    [JSImport("globalThis.wattFiles.saveColors")] private static partial void Save(string json);
#else
    static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Watt-Studio");
    static string FileName => Path.Combine(Folder, "sensor-colors.json");
    static string Read() => File.Exists(FileName) ? File.ReadAllText(FileName) : "";
    static void Save(string json)
    {
        Directory.CreateDirectory(Folder);
        var temp = FileName + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, FileName, overwrite: true);
    }
#endif
}
