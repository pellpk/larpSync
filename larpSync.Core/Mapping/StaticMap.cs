using System.Reflection;
using System.Text.Json;

namespace larpSync.Core;

// matches dcs objects with arma ones (statics.json)
public sealed class StaticMap
{
    private readonly List<(string Match, string To)> _toDcs = new();
    private readonly List<(string Match, string To)> _toArma = new();
    private readonly Dictionary<string, string> _cacheDcs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _cacheArma = new(StringComparer.OrdinalIgnoreCase);

    public static StaticMap Load()
    {
        StaticMap map = new StaticMap();
        string json;
        string local = Path.Combine(AppContext.BaseDirectory, "statics.json");
        if (File.Exists(local)) json = File.ReadAllText(local);
        else
        {
            Assembly asm = typeof(StaticMap).Assembly;
            string? name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("statics.json"));
            if (name == null) return map;
            using Stream s = asm.GetManifestResourceStream(name)!;
            using StreamReader r = new StreamReader(s);
            json = r.ReadToEnd();
        }
        using JsonDocument doc = JsonDocument.Parse(json);
        void Read(string list, string to, List<(string, string)> into)
        {
            if (!doc.RootElement.TryGetProperty(list, out JsonElement a) || a.ValueKind != JsonValueKind.Array) return;
            foreach (JsonElement e in a.EnumerateArray())
                if (e.TryGetProperty("match", out JsonElement m) && e.TryGetProperty(to, out JsonElement t))
                    into.Add((m.GetString() ?? "", t.GetString() ?? ""));
        }
        Read("armaToDcs", "dcs", map._toDcs);
        Read("dcsToArma", "arma", map._toArma);
        return map;
    }

    // returns "" if there isnt one
    public string ToDcs(string armaClass) => Find(armaClass, _toDcs, _cacheDcs);

    // returns "" if there isnt one
    public string ToArma(string dcsType) => Find(dcsType, _toArma, _cacheArma);

    private static string Find(string name, List<(string Match, string To)> list, Dictionary<string, string> cache)
    {
        if (cache.TryGetValue(name, out string? hit)) return hit;
        string found = "";
        foreach ((string m, string to) in list)
            if (m != "" && name.Contains(m, StringComparison.OrdinalIgnoreCase))
            {
                found = to;
                break;
            }
        cache[name] = found;
        return found;
    }
}
