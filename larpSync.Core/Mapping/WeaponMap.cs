using System.Text.Json;
using System.Text.Json.Serialization;

namespace larpSync.Core.Mapping;

/// <summary>DCS weapons to the Arma munitions that stand in for them, from weapons.json (editable, next to the app).</summary>
public sealed class WeaponMap
{
    private sealed class Entry
    {
        [JsonPropertyName("dcs")] public List<string> Dcs { get; set; } = new();
        [JsonPropertyName("arma")] public List<string> Arma { get; set; } = new();
    }

    private sealed class FileModel
    {
        [JsonPropertyName("entries")] public List<Entry> Entries { get; set; } = new();
    }

    private readonly List<Entry> _entries;
    private readonly Dictionary<string, List<string>> _cache = new(StringComparer.OrdinalIgnoreCase);

    private WeaponMap(List<Entry> entries) => _entries = entries;

    /// <summary>Loads weapons.json (default: next to the running app). Missing file: an empty map.</summary>
    public static WeaponMap Load(string? path = null)
    {
        path ??= Path.Combine(AppContext.BaseDirectory, "weapons.json");
        if (!File.Exists(path)) return new WeaponMap(new());
        var m = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(path));
        return new WeaponMap(m?.Entries ?? new());
    }

    /// <summary>Arma munition classes for a DCS weapon type, best first. Empty: none known.</summary>
    public IReadOnlyList<string> ForDcs(string dcsType)
    {
        lock (_cache)
        {
            if (_cache.TryGetValue(dcsType, out var hit)) return hit;
            string t = dcsType.ToUpperInvariant();
            var found = _entries.FirstOrDefault(e => e.Dcs.Any(d => t.Contains(d.ToUpperInvariant())))?.Arma ?? new List<string>();
            _cache[dcsType] = found;
            return found;
        }
    }
}
