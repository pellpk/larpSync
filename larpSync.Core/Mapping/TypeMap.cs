using System.Text.Json;
using System.Text.Json.Serialization;

namespace larpSync.Core.Mapping;

public sealed class TypeEntry
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = "car";
    // the first one gets used in dcs
    [JsonPropertyName("dcs")] public List<string> Dcs { get; set; } = new();
    // best one first
    [JsonPropertyName("arma")] public List<string> Arma { get; set; } = new();
    // lowercase words to find modded vehicles with
    [JsonPropertyName("keys")] public List<string> Keys { get; set; } = new();
    // use these if nothing better is loaded
    [JsonPropertyName("standin")] public List<string> Standin { get; set; } = new();
    [JsonPropertyName("toDcsOnly")] public bool ToDcsOnly { get; set; }
}

public sealed record ArmaClassInfo(string Class, string DisplayName, string Kind, IReadOnlyList<string> Parents);

// matches dcs units with arma ones (typemap.json)
public sealed class TypeMap
{
    private sealed class FileModel
    {
        [JsonPropertyName("entries")] public List<TypeEntry> Entries { get; set; } = new();
        [JsonPropertyName("fallback")] public FallbackModel Fallback { get; set; } = new();
    }

    private sealed class FallbackModel
    {
        [JsonPropertyName("dcs")] public Dictionary<string, Dictionary<string, string>> Dcs { get; set; } = new();
    }

    private readonly List<TypeEntry> _entries;
    private readonly Dictionary<string, Dictionary<string, string>> _dcsFallback;
    private readonly Dictionary<string, TypeEntry?> _byDcs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _toDcsCache = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<TypeEntry> Entries => _entries;

    private TypeMap(FileModel m)
    {
        _entries = m.Entries;
        _dcsFallback = m.Fallback.Dcs;
    }

    public static TypeMap Load(string? path = null)
    {
        path ??= Path.Combine(AppContext.BaseDirectory, "typemap.json");
        FileModel m = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(path)) ?? throw new InvalidDataException("empty typemap");
        return new TypeMap(m);
    }

    // returns null if we dont know it
    public TypeEntry? ForDcs(string dcsType)
    {
        lock (_byDcs)
        {
            if (_byDcs.TryGetValue(dcsType, out TypeEntry? hit)) return hit;
            hit = _entries.FirstOrDefault(e => !e.ToDcsOnly && e.Dcs.Contains(dcsType, StringComparer.OrdinalIgnoreCase));
            _byDcs[dcsType] = hit;
            return hit;
        }
    }

    // try the class, then the name, then anything close. returns "" if nothing fits
    public string ToDcs(string armaClass, string kind, string coalition, ArmaClassInfo? info = null)
    {
        string cacheKey = armaClass + "|" + coalition;
        lock (_toDcsCache)
        {
            if (_toDcsCache.TryGetValue(cacheKey, out string? hit)) return hit;
            string result = Find(armaClass, kind, info) ?? Fallback(kind, coalition);
            _toDcsCache[cacheKey] = result;
            return result;
        }
    }

    public void ClearCache(string? armaClass = null)
    {
        lock (_toDcsCache)
        {
            if (armaClass == null)
            {
                _toDcsCache.Clear();
                return;
            }
            foreach (string? k in _toDcsCache.Keys.Where(k => k.StartsWith(armaClass + "|", StringComparison.OrdinalIgnoreCase)).ToList())
                _toDcsCache.Remove(k);
        }
    }

    private string? Find(string armaClass, string kind, ArmaClassInfo? info)
    {
        List<string> names = new List<string> { armaClass };
        if (info != null) names.AddRange(info.Parents);
        foreach (string name in names)
            foreach (TypeEntry e in _entries)
                if (e.Dcs.Count > 0 && e.Arma.Contains(name, StringComparer.OrdinalIgnoreCase)) return e.Dcs[0];

        string text = (armaClass + " | " + (info?.DisplayName ?? "")).ToLowerInvariant();
        string group = Group(kind);
        foreach (TypeEntry e in _entries)
            if (e.Dcs.Count > 0 && Group(e.Kind) == group && e.Keys.Any(k => text.Contains(k))) return e.Dcs[0];
        return null;
    }

    private string Fallback(string kind, string coalition) =>
        _dcsFallback.TryGetValue(kind, out Dictionary<string, string>? bySide) && bySide.TryGetValue(coalition, out string? t) ? t : "";

    // kinds that are close enough to swap
    public static string Group(string kind) => kind is "tank" or "apc" or "car" or "static" ? "land" : kind;
}
