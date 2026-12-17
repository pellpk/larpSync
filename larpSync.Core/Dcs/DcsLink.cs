using System.Text.Json;
using Grpc.Core;
using Grpc.Net.Client;
using RurouniJones.Dcs.Grpc.V0.Custom;
using RurouniJones.Dcs.Grpc.V0.Metadata;

namespace larpSync.Core.Dcs;

/// <summary>One of DCS's own static objects. FwdX/FwdZ: which way it faces (DCS x north, z east).</summary>
public sealed record DcsStatic(string Name, string Type, double Lat, double Lon, double Alt, double FwdX, double FwdZ, bool Dead);

/// <summary>A DCS unit from one snapshot, still in DCS terms.</summary>
/// <param name="Coalition">0 neutral, 1 red, 2 blue.</param>
/// <param name="Kind">plane, heli, boat, man, tank, apc or car (the type map can refine it).</param>
/// <param name="Alt">Metres above sea level.</param>
/// <param name="Agl">Metres above DCS ground.</param>
/// <param name="Forward">DCS frame vectors: x north, y up, z east.</param>
/// <param name="Life">0..1, how much health it has left.</param>
/// <param name="Gear">Planes: landing gear 1 down .. 0 up, -1 unknown.</param>
/// <param name="Afterburner">Planes: afterburner flame 0 off .. 1 full.</param>
/// <param name="Lights">Aircraft: 1 navigation/strobe lights on, 2 taxi/landing lights on, 3 both.</param>
public sealed record DcsUnit(string Id, string Type, int Coalition, string Kind, double Lat, double Lon, double Alt, double Agl,
    (double X, double Y, double Z) Forward, (double X, double Y, double Z) Up, (double X, double Y, double Z) Velocity, string Name,
    double Life = 1, double Gear = -1, double Afterburner = 0, int Lights = 0);

/// <summary>A DCS weapon in flight. Category: 1 missile, 2 rocket, 3 bomb.</summary>
public sealed record DcsWeapon(string Id, string Type, int Category, double Lat, double Lon, double Alt,
    (double X, double Y, double Z) Velocity, (double X, double Y, double Z) Forward);

/// <summary>Where a DCS weapon hit. ExplosiveKg from its warhead (0 if DCS doesn't say).</summary>
/// HitArmaId: the larpSync id of the Arma unit whose DCS copy it hit (-1 none). HitDcsId: the DCS unit it hit ("" none).
public sealed record DcsImpact(string Id, string Type, int Category, double ExplosiveKg, double Lat, double Lon, double Alt,
    double Agl, (double X, double Y, double Z) Velocity, int HitArmaId = -1, string HitDcsId = "");

/// <summary>An F10 map mark a DCS player placed. Coalition: -1 all, 0 neutral, 1 red, 2 blue.</summary>
public sealed record DcsMark(int Id, int Coalition, string Text, double Lat, double Lon, string Author);

/// <summary>
/// Everything combat from one call: weapons flying, impacts, guns firing (unit id, gun name), deaths, and the larpSync ids
/// of Arma units whose DCS copy was destroyed.
/// </summary>
public sealed record DcsCombat(List<DcsWeapon> Flying, List<DcsImpact> Impacts, List<(string UnitId, string Gun)> Guns,
    List<string> Dead, List<string> ArmaKilled);

/// <summary>
/// The gRPC link to DCS-gRPC inside DCS (default port 50051). Uses Eval to run larpSync's Lua in the mission.
/// </summary>
public sealed class DcsLink : IDisposable
{
    private GrpcChannel? _channel;
    private CustomService.CustomServiceClient? _custom;

    public string Version { get; private set; } = "";

    /// <summary>Connects, reads the DCS-gRPC version and installs larpSync's Lua in the mission.</summary>
    public async Task ConnectAsync(string host, int port, CancellationToken ct = default)
    {
        Dispose();
        _channel = GrpcChannel.ForAddress($"http://{host}:{port}");
        var meta = new MetadataService.MetadataServiceClient(_channel);
        var v = await meta.GetVersionAsync(new GetVersionRequest(), deadline: DateTime.UtcNow.AddSeconds(5), cancellationToken: ct);
        Version = v.Version;
        _custom = new CustomService.CustomServiceClient(_channel);
        await EvalAsync(DcsLua.Init, ct);
    }

    /// <summary>Runs Lua in the mission and returns its result as JSON.</summary>
    public async Task<string> EvalAsync(string lua, CancellationToken ct = default)
    {
        var c = _custom ?? throw new InvalidOperationException("not connected to DCS");
        var r = await c.EvalAsync(new EvalRequest { Lua = lua }, deadline: DateTime.UtcNow.AddSeconds(5), cancellationToken: ct);
        return r.Json;
    }

    /// <summary>Like <see cref="EvalAsync"/>, but if the mission was restarted it installs the Lua again and retries.</summary>
    public async Task<string> CallAsync(string lua, CancellationToken ct = default)
    {
        string json = await EvalAsync(lua, ct);
        if (json.Contains("noinit"))
        {
            await EvalAsync(DcsLua.Init, ct);
            json = await EvalAsync(lua, ct);
        }
        return json;
    }

    /// <summary>All units inside the given boxes (DCS map metres).</summary>
    public async Task<List<DcsUnit>> SnapAsync((double MinX, double MaxX, double MinZ, double MaxZ) air,
        (double MinX, double MaxX, double MinZ, double MaxZ) ground, bool includeGround, CancellationToken ct = default)
    {
        string json = await CallAsync(DcsLua.Snap(air.MinX, air.MaxX, air.MinZ, air.MaxZ,
            ground.MinX, ground.MaxX, ground.MinZ, ground.MaxZ, includeGround), ct);
        var list = new List<DcsUnit>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;   // empty Lua tables come back as {}
        foreach (var u in doc.RootElement.EnumerateArray())
        {
            if (u.ValueKind != JsonValueKind.Array || u.GetArrayLength() < 18) continue;
            double D(int i) => u[i].ValueKind == JsonValueKind.Number ? u[i].GetDouble() : 0;
            list.Add(new DcsUnit(u[0].GetString() ?? "", u[1].GetString() ?? "", (int)D(2), u[3].GetString() ?? "car",
                D(4), D(5), D(6), D(7), (D(8), D(9), D(10)), (D(11), D(12), D(13)), (D(14), D(15), D(16)), u[17].GetString() ?? "",
                u.GetArrayLength() > 18 ? D(18) : 1, u.GetArrayLength() > 19 ? D(19) : -1, u.GetArrayLength() > 20 ? D(20) : 0,
                u.GetArrayLength() > 21 ? (int)D(21) : 0));
        }
        return list;
    }

    /// <summary>Weapons in flight, impacts, guns firing and deaths since the last call.</summary>
    public async Task<DcsCombat> CombatSnapAsync(CancellationToken ct = default)
    {
        string json = await CallAsync(DcsLua.WSnap, ct);
        var r = new DcsCombat(new(), new(), new(), new(), new());
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() < 4) return r;
        static IEnumerable<JsonElement> Items(JsonElement e) =>
            e.ValueKind == JsonValueKind.Array ? e.EnumerateArray() : Enumerable.Empty<JsonElement>();
        static double D(JsonElement a, int i) => i < a.GetArrayLength() && a[i].ValueKind == JsonValueKind.Number ? a[i].GetDouble() : 0;
        static string S(JsonElement a, int i) => i < a.GetArrayLength() ? (a[i].ValueKind == JsonValueKind.String ? a[i].GetString() ?? "" : a[i].ToString()) : "";
        foreach (var w in Items(root[0]))
            if (w.ValueKind == JsonValueKind.Array && w.GetArrayLength() >= 12)
                r.Flying.Add(new DcsWeapon(S(w, 0), S(w, 1), (int)D(w, 2), D(w, 3), D(w, 4), D(w, 5),
                    (D(w, 6), D(w, 7), D(w, 8)), (D(w, 9), D(w, 10), D(w, 11))));
        foreach (var w in Items(root[1]))
            if (w.ValueKind == JsonValueKind.Array && w.GetArrayLength() >= 11)
                r.Impacts.Add(new DcsImpact(S(w, 0), S(w, 1), (int)D(w, 2), D(w, 3), D(w, 4), D(w, 5), D(w, 6), D(w, 7),
                    (D(w, 8), D(w, 9), D(w, 10)), int.TryParse(S(w, 11), out int hit) ? hit : -1,
                    w.GetArrayLength() > 12 ? S(w, 12) : ""));
        foreach (var g in Items(root[2]))
            if (g.ValueKind == JsonValueKind.Array && g.GetArrayLength() >= 2) r.Guns.Add((S(g, 0), S(g, 1)));
        foreach (var d in Items(root[3])) r.Dead.Add(d.ValueKind == JsonValueKind.String ? d.GetString() ?? "" : d.ToString());
        if (root.GetArrayLength() > 4)
            foreach (var d in Items(root[4])) r.ArmaKilled.Add(d.ValueKind == JsonValueKind.String ? d.GetString() ?? "" : d.ToString());
        return r;
    }

    /// <summary>Puts Arma's explosions, hits, smoke and laser/IR spots into DCS.</summary>
    public Task CombatAsync(IReadOnlyList<DcsLua.Boom> booms, IReadOnlyList<(string UnitId, double Power)> hits,
        IReadOnlyList<DcsLua.SmokeInfo> smoke, IReadOnlyList<DcsLua.SpotInfo>? spots, CancellationToken ct = default,
        IReadOnlyList<string>? kills = null) =>
        CallAsync(DcsLua.Combat(booms, hits, smoke, spots, kills), ct);

    /// <summary>Blinks exactly these IR strobes.</summary>
    public Task SetStrobesAsync(IEnumerable<DcsLua.StrobeInfo> strobes, CancellationToken ct = default) => CallAsync(DcsLua.Strobes(strobes), ct);

    /// <summary>Makes the F10 map show exactly these Arma markers.</summary>
    public Task SetMarksAsync(IEnumerable<DcsLua.MarkDraw> marks, CancellationToken ct = default) => CallAsync(DcsLua.Marks(marks), ct);

    /// <summary>F10 marks players placed in DCS.</summary>
    /// <summary>DCS's own static objects inside a DCS box (not the ones larpSync placed).</summary>
    public async Task<List<DcsStatic>> DcsStaticsAsync((double MinX, double MaxX, double MinZ, double MaxZ) box, CancellationToken ct = default)
    {
        string json = await CallAsync(DcsLua.DcsStatics(box.MinX, box.MaxX, box.MinZ, box.MaxZ), ct);
        var r = new List<DcsStatic>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return r;
        foreach (var m in doc.RootElement.EnumerateArray())
        {
            if (m.ValueKind != JsonValueKind.Array || m.GetArrayLength() < 8) continue;
            double D(int i) => m[i].ValueKind == JsonValueKind.Number ? m[i].GetDouble() : 0;
            string S(int i) => m[i].ValueKind == JsonValueKind.String ? m[i].GetString() ?? "" : "";
            r.Add(new DcsStatic(S(0), S(1), D(2), D(3), D(4), D(5), D(6), m[7].ValueKind == JsonValueKind.True));
        }
        return r;
    }

    /// <summary>Leaves a wreck of a DCS static (destroyed in Arma).</summary>
    public Task KillStaticAsync(string name, CancellationToken ct = default) => CallAsync(DcsLua.KillStatic(name), ct);

    public async Task<List<DcsMark>> MarkPanelsAsync(CancellationToken ct = default)
    {
        string json = await CallAsync(DcsLua.Panels, ct);
        var r = new List<DcsMark>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return r;
        foreach (var m in doc.RootElement.EnumerateArray())
        {
            if (m.ValueKind != JsonValueKind.Array || m.GetArrayLength() < 6) continue;
            double D(int i) => m[i].ValueKind == JsonValueKind.Number ? m[i].GetDouble() : 0;
            string S(int i) => m[i].ValueKind == JsonValueKind.String ? m[i].GetString() ?? "" : "";
            r.Add(new DcsMark((int)D(0), (int)D(1), S(2), D(3), D(4), S(5)));
        }
        return r;
    }

    /// <summary>Sets DCS fog (visibility 0 = none). Does nothing on DCS versions without the fog scripting API.</summary>
    public Task SetFogAsync(double visibility, double thickness, CancellationToken ct = default) =>
        CallAsync(DcsLua.Fog(visibility, thickness), ct);

    /// <summary>Makes DCS show exactly these static objects. Returns how many are shown.</summary>
    public async Task<int> SetStaticsAsync(IEnumerable<DcsLua.Static> statics, CancellationToken ct = default)
    {
        string json = await CallAsync(DcsLua.Statics(statics), ct);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() >= 2
            ? (int)doc.RootElement[1].GetDouble() : 0;
    }

    /// <summary>Removes every static larpSync placed in DCS.</summary>
    public Task ClearStaticsAsync(CancellationToken ct = default) => EvalAsync(DcsLua.Clear, ct);

    public void Dispose()
    {
        _channel?.Dispose();
        _channel = null;
        _custom = null;
    }

    /// <summary>
    /// DCS updates put back their own Scripts\MissionScripting.lua, which drops the line that starts DCS-gRPC.
    /// The installer writes down where DCS is installed (dcs-install.txt next to larpSync.exe), so check it.
    /// </summary>
    public static string MissionScriptingHint()
    {
        try
        {
            string note = Path.Combine(AppContext.BaseDirectory, "dcs-install.txt");
            if (!File.Exists(note)) return "";
            string dir = File.ReadAllText(note).Trim();
            string file = Path.Combine(dir, "Scripts", "MissionScripting.lua");
            if (!File.Exists(file)) return "";
            if (File.ReadAllText(file).Contains("grpc-mission.lua")) return "";
            return " " + file + " no longer starts DCS-gRPC (DCS updates reset that file). Run the larpSync installer again to put the line back.";
        }
        catch { return ""; }
    }

    /// <summary>A short human explanation for a gRPC failure.</summary>
    public static string Explain(Exception e, string host, int port) => e switch
    {
        RpcException { StatusCode: StatusCode.Unavailable } =>
            $"DCS-gRPC not reachable at {host}:{port}. Is DCS running a mission with DCS-gRPC installed?" + MissionScriptingHint(),
        RpcException { StatusCode: StatusCode.DeadlineExceeded } =>
            "DCS did not answer in time (paused, loading, or still in the menus?)",
        RpcException r when r.Status.Detail.Contains("eval", StringComparison.OrdinalIgnoreCase) =>
            "DCS-gRPC refused Eval. Set evalEnabled = true in Saved Games\\DCS\\Config\\dcs-grpc.lua",
        RpcException r => $"DCS-gRPC error: {r.Status.Detail}",
        _ => e.Message,
    };
}
