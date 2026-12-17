using System.Text.Json;

namespace larpSync.Core.Dcs;

/// <summary>
/// What the larpSync DCS hook (Scripts\Hooks\larpSync-hook.lua) last wrote to Saved Games\DCS\larpSync\status.json.
/// </summary>
/// <param name="Name">Your DCS player name ("" when not in a mission).</param>
/// <param name="UnitId">The DCS unit you're in (same id the sync sends to Arma), "" if none.</param>
/// <param name="Seat">0 front seat, 1 back seat...</param>
/// <param name="ArmaAddress">"host:port" from the DCS server's larpSync-AutoConnect hook, "" if none.</param>
/// <param name="MissionFile">The .miz DCS has loaded.</param>
/// <param name="LoadId">Counts mission loads; on a DCS server, with <paramref name="WantPatch"/> the hook asks for
/// that load to be replaced by a copy with Arma's time and weather (see <see cref="MissionPatch"/>).</param>
/// <param name="Folder">The Saved Games\DCS folder this was read from.</param>
public sealed record HookStatus(string Name, bool Multiplayer, bool Server, string UnitId, int Seat, int Side,
    string Mission, string ArmaAddress, string ArmaKey, DateTime Written, string MissionFile = "", int LoadId = 0,
    bool WantPatch = false, string Folder = "")
{
    /// <summary>Written in the last 15 seconds (DCS is running a mission with the hook).</summary>
    public bool IsCurrent => DateTime.UtcNow - Written < TimeSpan.FromSeconds(15);

    /// <summary>Reads the newest status.json (Saved Games\DCS or DCS.openbeta, or <paramref name="savedGames"/>). Null if none.</summary>
    public static HookStatus? Read(string? savedGames = null)
    {
        try
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var dirs = savedGames != null ? new[] { savedGames } : new[]
            {
                Path.Combine(home, "Saved Games", "DCS"),
                Path.Combine(home, "Saved Games", "DCS.openbeta"),
            };
            var file = dirs.Select(d => new FileInfo(Path.Combine(d, "larpSync", "status.json")))
                .Where(f => f.Exists).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            if (file == null) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file.FullName));
            var r = doc.RootElement;
            string S(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            int I(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
            bool B(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
            return new HookStatus(S("name").Trim(), B("multiplayer"), B("server"), S("unitId"), I("seat"), I("side"),
                S("mission"), S("armaAddress"), S("armaKey"), file.LastWriteTimeUtc, S("missionFile"), I("loadId"), B("wantPatch"),
                file.Directory?.Parent?.FullName ?? "");
        }
        catch { return null; }
    }
}
