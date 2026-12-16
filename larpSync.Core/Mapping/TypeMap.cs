using System.Text.Json;
using System.Text.Json.Serialization;

namespace larpSync.Core.Mapping;

/// <summary>One model pairing from typemap.json. Kinds: plane, heli, tank, apc, car, static, man, boat.</summary>
public sealed class TypeEntry
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = "car";
    /// <summary>DCS type names. The first one is used when an Arma unit is shown in DCS.</summary>
    [JsonPropertyName("dcs")] public List<string> Dcs { get; set; } = new();
    /// <summary>Arma classes of the real model, best mod first (base classes work too for Arma-to-DCS).</summary>
    [JsonPropertyName("arma")] public List<string> Arma { get; set; } = new();
    /// <summary>Lower-case words looked for in class and display names of any loaded mod (e.g. CUP).</summary>
    [JsonPropertyName("keys")] public List<string> Keys { get; set; } = new();
    /// <summary>Look-alikes used in Arma when no real model is loaded. Never used for Arma-to-DCS.</summary>
    [JsonPropertyName("standin")] public List<string> Standin { get; set; } = new();
    /// <summary>Only used to pick a DCS type for Arma units.</summary>
    [JsonPropertyName("toDcsOnly")] public bool ToDcsOnly { get; set; }
}

/// <summary>What the Arma server tells us about an Arma vehicle class (sent once per class).</summary>
public sealed record ArmaClassInfo(string Class, string DisplayName, string Kind, IReadOnlyList<string> Parents);

/// <summary>
/// Pairs DCS types with Arma models, both ways, from typemap.json (an editable file shipped next to the app).
/// </summary>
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

    /// <summary>Loads typemap.json (default: next to the running app).</summary>
    public static TypeMap Load(string? path = null)
    {
        path ??= Path.Combine(AppContext.BaseDirectory, "typemap.json");
        var m = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(path)) ?? throw new InvalidDataException("empty typemap");
        return new TypeMap(m);
    }

    /// <summary>The entry describing a DCS type, or null if the map doesn't know it.</summary>
    public TypeEntry? ForDcs(string dcsType)
    {
        lock (_byDcs)
        {
            if (_byDcs.TryGetValue(dcsType, out var hit)) return hit;
            hit = _entries.FirstOrDefault(e => !e.ToDcsOnly && e.Dcs.Contains(dcsType, StringComparer.OrdinalIgnoreCase));
            _byDcs[dcsType] = hit;
            return hit;
        }
    }

    /// <summary>
    /// The DCS type to show an Arma unit as. Looks for the class or one of its parents in the map, then for a
    /// keyword in its class or display name, then falls back to a generic type of the same kind and coalition.
    /// Returns "" when there is nothing sensible (e.g. boats).
    /// </summary>
    /// <param name="coalition">"red", "blue" or "neutral".</param>
    public string ToDcs(string armaClass, string kind, string coalition, ArmaClassInfo? info = null)
    {
        string cacheKey = armaClass + "|" + coalition;
        lock (_toDcsCache)
        {
            if (_toDcsCache.TryGetValue(cacheKey, out var hit)) return hit;
            string result = Find(armaClass, kind, info) ?? Fallback(kind, coalition);
            _toDcsCache[cacheKey] = result;
            return result;
        }
    }

    /// <summary>Forget cached answers (call after new class info arrives).</summary>
    public void ClearCache(string? armaClass = null)
    {
        lock (_toDcsCache)
        {
            if (armaClass == null) { _toDcsCache.Clear(); return; }
            foreach (var k in _toDcsCache.Keys.Where(k => k.StartsWith(armaClass + "|", StringComparison.OrdinalIgnoreCase)).ToList())
                _toDcsCache.Remove(k);
        }
    }

    private string? Find(string armaClass, string kind, ArmaClassInfo? info)
    {
        var names = new List<string> { armaClass };
        if (info != null) names.AddRange(info.Parents);
        foreach (var name in names)                                   // most specific class first
            foreach (var e in _entries)
                if (e.Dcs.Count > 0 && e.Arma.Contains(name, StringComparer.OrdinalIgnoreCase)) return e.Dcs[0];

        string text = (armaClass + " | " + (info?.DisplayName ?? "")).ToLowerInvariant();
        string group = Group(kind);
        foreach (var e in _entries)
            if (e.Dcs.Count > 0 && Group(e.Kind) == group && e.Keys.Any(k => text.Contains(k))) return e.Dcs[0];
        return null;
    }

    private string Fallback(string kind, string coalition) =>
        _dcsFallback.TryGetValue(kind, out var bySide) && bySide.TryGetValue(coalition, out var t) ? t : "";

    /// <summary>Kinds that may stand in for each other when matching by keyword.</summary>
    public static string Group(string kind) => kind is "tank" or "apc" or "car" or "static" ? "land" : kind;
}
