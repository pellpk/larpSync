using System.Text.Json;
using Grpc.Core;
using Grpc.Net.Client;
using RurouniJones.Dcs.Grpc.V0.Custom;
using RurouniJones.Dcs.Grpc.V0.Metadata;

namespace larpSync.Core.Dcs;

// fwdx and fwdz are the way its facing
public sealed record DcsStatic(string Name, string Type, double Lat, double Lon, double Alt, double FwdX, double FwdZ, bool Dead);

// coalition is 0 neutral, 1 red, 2 blue, and the vectors are x north, y up, z east
// gear is 1 down, 0 up, -1 no idea, and lights is 1 navigation, 2 landing, 3 both
public sealed record DcsUnit(string Id, string Type, int Coalition, string Kind, double Lat, double Lon, double Alt, double Agl,
    (double X, double Y, double Z) Forward, (double X, double Y, double Z) Up, (double X, double Y, double Z) Velocity, string Name,
    double Life = 1, double Gear = -1, double Afterburner = 0, int Lights = 0);

// category is 1 missile, 2 rocket, 3 bomb
public sealed record DcsWeapon(string Id, string Type, int Category, double Lat, double Lon, double Alt,
    (double X, double Y, double Z) Velocity, (double X, double Y, double Z) Forward);

// what it hit, -1 or "" if nothing
public sealed record DcsImpact(string Id, string Type, int Category, double ExplosiveKg, double Lat, double Lon, double Alt,
    double Agl, (double X, double Y, double Z) Velocity, int HitArmaId = -1, string HitDcsId = "");

// coalition is -1 everyone, 0 neutral, 1 red, 2 blue
public sealed record DcsMark(int Id, int Coalition, string Text, double Lat, double Lon, string Author);

public sealed record DcsCombat(List<DcsWeapon> Flying, List<DcsImpact> Impacts, List<(string UnitId, string Gun)> Guns,
    List<string> Dead, List<string> ArmaKilled);

// connection to dcs (runs lua inside the mission through grpc)
public sealed class DcsLink : IDisposable
{
    private GrpcChannel? _channel;
    private CustomService.CustomServiceClient? _custom;

    public string Version { get; private set; } = "";

    public async Task ConnectAsync(string host, int port, CancellationToken ct = default)
    {
        Dispose();
        _channel = GrpcChannel.ForAddress($"http://{host}:{port}");
        MetadataService.MetadataServiceClient meta = new MetadataService.MetadataServiceClient(_channel);
        GetVersionResponse v = await meta.GetVersionAsync(new GetVersionRequest(), deadline: DateTime.UtcNow.AddSeconds(5), cancellationToken: ct);
        Version = v.Version;
        _custom = new CustomService.CustomServiceClient(_channel);
        await EvalAsync(DcsLua.Init, ct);
    }

    // returns json
    public async Task<string> EvalAsync(string lua, CancellationToken ct = default)
    {
        CustomService.CustomServiceClient c = _custom ?? throw new InvalidOperationException("not connected to DCS");
        EvalResponse r = await c.EvalAsync(new EvalRequest { Lua = lua }, deadline: DateTime.UtcNow.AddSeconds(5), cancellationToken: ct);
        return r.Json;
    }

    // did the mission restart? put our lua back and try again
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

    public async Task<List<DcsUnit>> SnapAsync((double MinX, double MaxX, double MinZ, double MaxZ) air,
        (double MinX, double MaxX, double MinZ, double MaxZ) ground, bool includeGround, CancellationToken ct = default)
    {
        string json = await CallAsync(DcsLua.Snap(air.MinX, air.MaxX, air.MinZ, air.MaxZ,
            ground.MinX, ground.MaxX, ground.MinZ, ground.MaxZ, includeGround), ct);
        List<DcsUnit> list = new List<DcsUnit>();
        using JsonDocument doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list; // empty lua tables come back as {} because why not
        foreach (JsonElement u in doc.RootElement.EnumerateArray())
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

    // grab everything since the last call
    public async Task<DcsCombat> CombatSnapAsync(CancellationToken ct = default)
    {
        string json = await CallAsync(DcsLua.WSnap, ct);
        DcsCombat r = new DcsCombat(new(), new(), new(), new(), new());
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() < 4) return r;
        static IEnumerable<JsonElement> Items(JsonElement e) =>
            e.ValueKind == JsonValueKind.Array ? e.EnumerateArray() : Enumerable.Empty<JsonElement>();
        static double D(JsonElement a, int i) => i < a.GetArrayLength() && a[i].ValueKind == JsonValueKind.Number ? a[i].GetDouble() : 0;
        static string S(JsonElement a, int i) => i < a.GetArrayLength() ? (a[i].ValueKind == JsonValueKind.String ? a[i].GetString() ?? "" : a[i].ToString()) : "";
        foreach (JsonElement w in Items(root[0]))
            if (w.ValueKind == JsonValueKind.Array && w.GetArrayLength() >= 12)
                r.Flying.Add(new DcsWeapon(S(w, 0), S(w, 1), (int)D(w, 2), D(w, 3), D(w, 4), D(w, 5),
                    (D(w, 6), D(w, 7), D(w, 8)), (D(w, 9), D(w, 10), D(w, 11))));
        foreach (JsonElement w in Items(root[1]))
            if (w.ValueKind == JsonValueKind.Array && w.GetArrayLength() >= 11)
                r.Impacts.Add(new DcsImpact(S(w, 0), S(w, 1), (int)D(w, 2), D(w, 3), D(w, 4), D(w, 5), D(w, 6), D(w, 7),
                    (D(w, 8), D(w, 9), D(w, 10)), int.TryParse(S(w, 11), out int hit) ? hit : -1,
                    w.GetArrayLength() > 12 ? S(w, 12) : ""));
        foreach (JsonElement g in Items(root[2]))
            if (g.ValueKind == JsonValueKind.Array && g.GetArrayLength() >= 2) r.Guns.Add((S(g, 0), S(g, 1)));
        foreach (JsonElement d in Items(root[3])) r.Dead.Add(d.ValueKind == JsonValueKind.String ? d.GetString() ?? "" : d.ToString());
        if (root.GetArrayLength() > 4)
            foreach (JsonElement d in Items(root[4])) r.ArmaKilled.Add(d.ValueKind == JsonValueKind.String ? d.GetString() ?? "" : d.ToString());
        return r;
    }

    // send what arma did over to dcs
    public Task CombatAsync(IReadOnlyList<DcsLua.Boom> booms, IReadOnlyList<(string UnitId, double Power)> hits,
        IReadOnlyList<DcsLua.SmokeInfo> smoke, IReadOnlyList<DcsLua.SpotInfo>? spots, CancellationToken ct = default,
        IReadOnlyList<string>? kills = null) =>
        CallAsync(DcsLua.Combat(booms, hits, smoke, spots, kills), ct);

    public Task SetStrobesAsync(IEnumerable<DcsLua.StrobeInfo> strobes, CancellationToken ct = default) => CallAsync(DcsLua.Strobes(strobes), ct);

    public Task SetMarksAsync(IEnumerable<DcsLua.MarkDraw> marks, CancellationToken ct = default) => CallAsync(DcsLua.Marks(marks), ct);

    public async Task<List<DcsStatic>> DcsStaticsAsync((double MinX, double MaxX, double MinZ, double MaxZ) box, CancellationToken ct = default)
    {
        string json = await CallAsync(DcsLua.DcsStatics(box.MinX, box.MaxX, box.MinZ, box.MaxZ), ct);
        List<DcsStatic> r = new List<DcsStatic>();
        using JsonDocument doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return r;
        foreach (JsonElement m in doc.RootElement.EnumerateArray())
        {
            if (m.ValueKind != JsonValueKind.Array || m.GetArrayLength() < 8) continue;
            double D(int i) => m[i].ValueKind == JsonValueKind.Number ? m[i].GetDouble() : 0;
            string S(int i) => m[i].ValueKind == JsonValueKind.String ? m[i].GetString() ?? "" : "";
            r.Add(new DcsStatic(S(0), S(1), D(2), D(3), D(4), D(5), D(6), m[7].ValueKind == JsonValueKind.True));
        }
        return r;
    }

    public Task KillStaticAsync(string name, CancellationToken ct = default) => CallAsync(DcsLua.KillStatic(name), ct);

    public async Task<List<DcsMark>> MarkPanelsAsync(CancellationToken ct = default)
    {
        string json = await CallAsync(DcsLua.Panels, ct);
        List<DcsMark> r = new List<DcsMark>();
        using JsonDocument doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return r;
        foreach (JsonElement m in doc.RootElement.EnumerateArray())
        {
            if (m.ValueKind != JsonValueKind.Array || m.GetArrayLength() < 6) continue;
            double D(int i) => m[i].ValueKind == JsonValueKind.Number ? m[i].GetDouble() : 0;
            string S(int i) => m[i].ValueKind == JsonValueKind.String ? m[i].GetString() ?? "" : "";
            r.Add(new DcsMark((int)D(0), (int)D(1), S(2), D(3), D(4), S(5)));
        }
        return r;
    }

    // 0 visibility means no fog
    public Task SetFogAsync(double visibility, double thickness, CancellationToken ct = default) =>
        CallAsync(DcsLua.Fog(visibility, thickness), ct);

    // returns how many are showing
    public async Task<int> SetStaticsAsync(IEnumerable<DcsLua.Static> statics, CancellationToken ct = default)
    {
        string json = await CallAsync(DcsLua.Statics(statics), ct);
        using JsonDocument doc = JsonDocument.Parse(json);
        return doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() >= 2
            ? (int)doc.RootElement[1].GetDouble() : 0;
    }

    public Task ClearStaticsAsync(CancellationToken ct = default) => EvalAsync(DcsLua.Clear, ct);

    public void Dispose()
    {
        _channel?.Dispose();
        _channel = null;
        _custom = null;
    }

    // dcs updates wipe the line that starts grpc, so check its still there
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
