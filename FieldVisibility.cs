using System.Text.Json;

namespace WattStudio;

// Visibility never affects subscription, aggregation or storage.
sealed class FieldVisibility(bool defaultVisible = true)
{
    sealed record Rule(string? Source, Metric Field, bool Visible);
    Dictionary<Metric, bool> globals = [];
    Dictionary<(string, Metric), bool> overrides = [];
    public bool Visible(string sensor, Metric m) => Override(sensor, m) ?? Global(m);
    public bool Global(Metric m) => globals.GetValueOrDefault(m, defaultVisible);
    public bool? Override(string sensor, Metric m) => overrides.TryGetValue((sensor, m), out bool v) ? v : null;
    public void SetGlobal(Metric m, bool show) => globals[m] = show;
    public void SetOverride(string sensor, Metric m, bool? show)
    {
        if (show.HasValue) overrides[(sensor, m)] = show.Value;
        else overrides.Remove((sensor, m));
    }
    public void Reset() { globals.Clear(); overrides.Clear(); }
    public void Save(string path)
    {
        var rules = globals.Select(x => new Rule(null, x.Key, x.Value))
            .Concat(overrides.Select(x => new Rule(x.Key.Item1, x.Key.Item2, x.Value)));
        File.WriteAllText(path, JsonSerializer.Serialize(rules));
    }
    public void Load(string path)
    {
        if (new FileInfo(path).Length > 4_194_304) throw new InvalidDataException("Oversized preset.");
        var rules = JsonSerializer.Deserialize<Rule[]>(File.ReadAllText(path));
        if (rules == null || rules.Any(r => r?.Field?.Name == null || r.Field.Unit == null))
            throw new InvalidDataException("Invalid field preset.");
        Reset();
        foreach (var r in rules)
            if (r.Source == null) SetGlobal(r.Field, r.Visible);
            else SetOverride(r.Source, r.Field, r.Visible);
    }
}
