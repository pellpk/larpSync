using System.Reflection;
using System.Text.Json;

namespace larpSync.Core;

/// <summary>
/// Which DCS static goes with which Arma object, both ways (statics.json: first match in the name wins).
/// The built-in list can be replaced by a statics.json next to the app.
/// </summary>
public sealed class StaticMap
{
    private readonly List<(string Match, string To)> _toDcs = new();
    private readonly List<(string Match, string To)> _toArma = new();
    private readonly Dictionary<string, string> _cacheDcs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _cacheArma = new(StringComparer.OrdinalIgnoreCase);

    public static StaticMap Load()
    {
        var map = new StaticMap();
        string json;
        string local = Path.Combine(AppContext.BaseDirectory, "statics.json");
        if (File.Exists(local)) json = File.ReadAllText(local);
        else
        {
            var asm = typeof(StaticMap).Assembly;
            string? name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("statics.json"));
            if (name == null) return map;
            using var s = asm.GetManifestResourceStream(name)!;
            using var r = new StreamReader(s);
            json = r.ReadToEnd();
        }
        using var doc = JsonDocument.Parse(json);
        void Read(string list, string to, List<(string, string)> into)
        {
            if (!doc.RootElement.TryGetProperty(list, out var a) || a.ValueKind != JsonValueKind.Array) return;
            foreach (var e in a.EnumerateArray())
                if (e.TryGetProperty("match", out var m) && e.TryGetProperty(to, out var t))
                    into.Add((m.GetString() ?? "", t.GetString() ?? ""));
        }
        Read("armaToDcs", "dcs", map._toDcs);
        Read("dcsToArma", "arma", map._toArma);
        return map;
    }

    /// <summary>DCS static type for an Arma class ("" none).</summary>
    public string ToDcs(string armaClass) => Find(armaClass, _toDcs, _cacheDcs);

    /// <summary>Arma class for a DCS static type ("" none).</summary>
    public string ToArma(string dcsType) => Find(dcsType, _toArma, _cacheArma);

    private static string Find(string name, List<(string Match, string To)> list, Dictionary<string, string> cache)
    {
        if (cache.TryGetValue(name, out var hit)) return hit;
        string found = "";
        foreach (var (m, to) in list)
            if (m != "" && name.Contains(m, StringComparison.OrdinalIgnoreCase)) { found = to; break; }
        cache[name] = found;
        return found;
    }
}
