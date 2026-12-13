using System.Text.Json;
using Grpc.Core;
using Grpc.Net.Client;
using RurouniJones.Dcs.Grpc.V0.Custom;
using RurouniJones.Dcs.Grpc.V0.Metadata;

namespace rSync.Core.Dcs;

/// <summary>A DCS unit from one snapshot, still in DCS terms.</summary>
/// <param name="Coalition">0 neutral, 1 red, 2 blue.</param>
/// <param name="Kind">plane, heli, boat, man, tank, apc or car (the type map can refine it).</param>
/// <param name="Alt">Metres above sea level.</param>
/// <param name="Agl">Metres above DCS ground.</param>
/// <param name="Forward">DCS frame vectors: x north, y up, z east.</param>
public sealed record DcsUnit(string Id, string Type, int Coalition, string Kind, double Lat, double Lon, double Alt, double Agl,
    (double X, double Y, double Z) Forward, (double X, double Y, double Z) Up, (double X, double Y, double Z) Velocity, string Name);

/// <summary>
/// The gRPC link to DCS-gRPC inside DCS (default port 50051). Uses Eval to run rSync's Lua in the mission.
/// </summary>
public sealed class DcsLink : IDisposable
{
    private GrpcChannel? _channel;
    private CustomService.CustomServiceClient? _custom;

    public string Version { get; private set; } = "";

    /// <summary>Connects, reads the DCS-gRPC version and installs rSync's Lua in the mission.</summary>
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
                D(4), D(5), D(6), D(7), (D(8), D(9), D(10)), (D(11), D(12), D(13)), (D(14), D(15), D(16)), u[17].GetString() ?? ""));
        }
        return list;
    }

    /// <summary>Makes DCS show exactly these static objects. Returns how many are shown.</summary>
    public async Task<int> SetStaticsAsync(IEnumerable<DcsLua.Static> statics, CancellationToken ct = default)
    {
        string json = await CallAsync(DcsLua.Statics(statics), ct);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() >= 2
            ? (int)doc.RootElement[1].GetDouble() : 0;
    }

    /// <summary>Removes every static rSync placed in DCS.</summary>
    public Task ClearStaticsAsync(CancellationToken ct = default) => EvalAsync(DcsLua.Clear, ct);

    public void Dispose()
    {
        _channel?.Dispose();
        _channel = null;
        _custom = null;
    }

    /// <summary>A short human explanation for a gRPC failure.</summary>
    public static string Explain(Exception e, string host, int port) => e switch
    {
        RpcException { StatusCode: StatusCode.Unavailable } =>
            $"DCS-gRPC not reachable at {host}:{port}. Is DCS running a mission with DCS-gRPC installed?",
        RpcException { StatusCode: StatusCode.DeadlineExceeded } =>
            "DCS did not answer in time (paused, loading, or still in the menus?)",
        RpcException r when r.Status.Detail.Contains("eval", StringComparison.OrdinalIgnoreCase) =>
            "DCS-gRPC refused Eval. Set evalEnabled = true in Saved Games\\DCS\\Config\\dcs-grpc.lua",
        RpcException r => $"DCS-gRPC error: {r.Status.Detail}",
        _ => e.Message,
    };
}
