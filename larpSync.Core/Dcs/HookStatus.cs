using System.Text.Json;

namespace larpSync.Core.Dcs;

// reads what larpSync-hook.lua wrote to status.json
public sealed record HookStatus(string Name, bool Multiplayer, bool Server, string UnitId, int Seat, int Side,
    string Mission, string ArmaAddress, string ArmaKey, DateTime Written, string MissionFile = "", int LoadId = 0,
    bool WantPatch = false, string Folder = "")
{
    // was it written in the last 15 seconds?
    public bool IsCurrent => DateTime.UtcNow - Written < TimeSpan.FromSeconds(15);

    // returns null if there isnt one
    public static HookStatus? Read(string? savedGames = null)
    {
        try
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string[] dirs = savedGames != null ? new[] { savedGames } : new[]
            {
                Path.Combine(home, "Saved Games", "DCS"),
                Path.Combine(home, "Saved Games", "DCS.openbeta"),
            };
            FileInfo? file = dirs.Select(d => new FileInfo(Path.Combine(d, "larpSync", "status.json")))
                .Where(f => f.Exists).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            if (file == null) return null;
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file.FullName));
            JsonElement r = doc.RootElement;
            string S(string n) => r.TryGetProperty(n, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            int I(string n) => r.TryGetProperty(n, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
            bool B(string n) => r.TryGetProperty(n, out JsonElement v) && v.ValueKind == JsonValueKind.True;
            return new HookStatus(S("name").Trim(), B("multiplayer"), B("server"), S("unitId"), I("seat"), I("side"),
                S("mission"), S("armaAddress"), S("armaKey"), file.LastWriteTimeUtc, S("missionFile"), I("loadId"), B("wantPatch"),
                file.Directory?.Parent?.FullName ?? "");
        }
        catch { return null; }
    }
}
