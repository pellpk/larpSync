using System.Text.Json;
using System.Text.Json.Serialization;

namespace larpSync.Core.Mapping;

// matches dcs weapons with arma ones (weapons.json)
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

    public static WeaponMap Load(string? path = null)
    {
        path ??= Path.Combine(AppContext.BaseDirectory, "weapons.json");
        if (!File.Exists(path)) return new WeaponMap(new());
        FileModel? m = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(path));
        return new WeaponMap(m?.Entries ?? new());
    }

    // best one first, empty if there isnt one
    public IReadOnlyList<string> ForDcs(string dcsType)
    {
        lock (_cache)
        {
            if (_cache.TryGetValue(dcsType, out List<string>? hit)) return hit;
            string t = dcsType.ToUpperInvariant();
            List<string> found = _entries.FirstOrDefault(e => e.Dcs.Any(d => t.Contains(d.ToUpperInvariant())))?.Arma ?? new List<string>();
            _cache[dcsType] = found;
            return found;
        }
    }
}
