using System.Collections.Concurrent;
using rSync.Core.Arma;
using rSync.Core.Dcs;
using rSync.Core.Geo;
using rSync.Core.Mapping;

namespace rSync.Core;

/// <summary>State of one connection, for the status lights.</summary>
public enum LinkState { Off, Connecting, Connected, Error }

/// <summary>Settings for <see cref="SyncConnector"/>.</summary>
public sealed class SyncSettings
{
    public string DcsHost { get; set; } = "127.0.0.1";
    public int DcsPort { get; set; } = 50051;
    public string ArmaHost { get; set; } = "127.0.0.1";
    public int ArmaPort { get; set; } = 50150;
    public string ArmaKey { get; set; } = "";
    /// <summary>Shown to the Arma server in its log.</summary>
    public string Name { get; set; } = Environment.MachineName;
    /// <summary>DCS position updates per second for aircraft (ground units update once a second).</summary>
    public int UpdatesPerSecond { get; set; } = 10;
    /// <summary>How far outside the Arma map DCS aircraft are still sent (km).</summary>
    public double AirMarginKm { get; set; } = 60;
    /// <summary>Show Arma infantry in DCS (as static soldiers).</summary>
    public bool ArmaInfantryToDcs { get; set; } = true;
    /// <summary>Show Arma civilians in DCS.</summary>
    public bool ArmaCiviliansToDcs { get; set; } = false;
    /// <summary>DCS coalition for Arma's independent side: 1 red, 2 blue, 0 neutral.</summary>
    public int IndependentCoalition { get; set; } = 1;
    /// <summary>typemap.json to use (default: the one next to the app).</summary>
    public string? TypeMapPath { get; set; }
}

/// <summary>A snapshot of <see cref="SyncConnector"/>'s state, sent with every change.</summary>
public sealed record SyncStatus(
    LinkState Dcs, string DcsDetail,
    LinkState Arma, string ArmaDetail,
    string DcsVersion, string ArmaWorld, string ArmaMission,
    int UnitsToArma, int UnitsToDcs)
{
    /// <summary>True when the Arma server is running the Bekaa Valley map.</summary>
    public bool IsBekaa => ArmaWorld.Contains("bekaa", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Moves units between DCS and Arma: DCS aircraft and vehicles appear in Arma (via the rSync mod), Arma
/// units appear in DCS as static objects. Runs where DCS runs: in singleplayer on the pilot's PC, otherwise on
/// the DCS server. Keeps reconnecting by itself until <see cref="StopAsync"/>.
/// Events come on a background thread: use Dispatcher.Invoke in WPF.
/// </summary>
public sealed class SyncConnector : IAsyncDisposable
{
    private readonly SyncSettings _s;
    private readonly TypeMap _map;
    private CancellationTokenSource? _cts;
    private Task? _task;

    private readonly DcsLink _dcs = new();
    private readonly ArmaLink _arma = new();
    private readonly ConcurrentDictionary<string, ArmaClassInfo> _classes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<ArmaUnit> _incoming = new();
    private volatile List<ArmaUnit>? _batch;

    private SyncStatus _status = new(LinkState.Off, "", LinkState.Off, "", "", "", "", 0, 0);

    /// <summary>Raised whenever anything in <see cref="Status"/> changes.</summary>
    public event Action<SyncStatus>? StatusChanged;
    /// <summary>A human-readable log line (already timestamped).</summary>
    public event Action<string>? Log;

    public SyncStatus Status => _status;
    public bool Running => _task is { IsCompleted: false };

    public SyncConnector(SyncSettings settings)
    {
        _s = settings;
        _map = TypeMap.Load(settings.TypeMapPath);
        _arma.ClassReceived += c => { _classes[c.Class] = c; _map.ClearCache(c.Class); };
        _arma.UnitReceived += u => _incoming.Enqueue(u);
        _arma.BatchFinished += (_, _) =>
        {
            var list = new List<ArmaUnit>();
            while (_incoming.TryDequeue(out var u)) list.Add(u);
            _batch = list;
        };
        _arma.Hello += h =>
        {
            Set(s => s with { ArmaWorld = h.World, ArmaMission = h.Mission });
            Write($"Arma: {h.AddonVersion}, map {h.World}, mission {h.Mission}" + (h.AcreVersion != "" ? $", ACRE {h.AcreVersion}" : ""));
        };
    }

    /// <summary>Starts syncing in the background. Returns straight away; watch <see cref="StatusChanged"/>.</summary>
    public Task StartAsync()
    {
        if (Running) return Task.CompletedTask;
        _cts = new CancellationTokenSource();
        _task = Task.Run(() => SuperviseAsync(_cts.Token));
        return Task.CompletedTask;
    }

    /// <summary>Stops, removes rSync's statics from DCS and the DCS units from Arma.</summary>
    public async Task StopAsync()
    {
        if (_cts == null) return;
        _cts.Cancel();
        try { if (_task != null) await _task; } catch (OperationCanceledException) { }
        try { if (_arma.Connected) _arma.SendClear(); } catch { }
        try { await _dcs.ClearStaticsAsync(); } catch { }
        await _arma.DisconnectAsync();
        _dcs.Dispose();
        _cts = null;
        Set(s => s with { Dcs = LinkState.Off, DcsDetail = "", Arma = LinkState.Off, ArmaDetail = "", UnitsToArma = 0, UnitsToDcs = 0 });
        Write("Stopped");
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private async Task SuperviseAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                Set(s => s with { Dcs = LinkState.Connecting, DcsDetail = $"Connecting to DCS-gRPC at {_s.DcsHost}:{_s.DcsPort}" });
                await _dcs.ConnectAsync(_s.DcsHost, _s.DcsPort, ct);
                Set(s => s with { Dcs = LinkState.Connected, DcsDetail = $"DCS-gRPC {_dcs.Version}", DcsVersion = _dcs.Version });
                Write($"DCS: connected to DCS-gRPC {_dcs.Version}");
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                string why = DcsLink.Explain(e, _s.DcsHost, _s.DcsPort);
                Set(s => s with { Dcs = LinkState.Error, DcsDetail = why });
                Write("DCS: " + why);
                await Delay(5, ct);
                continue;
            }

            try
            {
                Set(s => s with { Arma = LinkState.Connecting, ArmaDetail = $"Connecting to {_s.ArmaHost}:{_s.ArmaPort}" });
                _classes.Clear();
                await _arma.ConnectAsync(_s.ArmaHost, _s.ArmaPort, _s.ArmaKey, "sync", _s.Name, ct);
                Set(s => s with { Arma = LinkState.Connected, ArmaDetail = $"Connected to {_s.ArmaHost}:{_s.ArmaPort}" });
                Write($"Arma: connected to {_s.ArmaHost}:{_s.ArmaPort}");
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                string why = e is System.Security.Authentication.AuthenticationException ? "Wrong key" :
                    e is System.Net.Sockets.SocketException or OperationCanceledException
                        ? $"No rSync server at {_s.ArmaHost}:{_s.ArmaPort} (is the mission running with @rSync?)" : e.Message;
                Set(s => s with { Arma = LinkState.Error, ArmaDetail = why });
                Write("Arma: " + why);
                _dcs.Dispose();
                await Delay(5, ct);
                continue;
            }

            try
            {
                await RunAsync(ct);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                Write("Link lost: " + e.Message);
                bool armaDown = !_arma.Connected;
                Set(s => s with
                {
                    Arma = armaDown ? LinkState.Error : s.Arma, ArmaDetail = armaDown ? "Connection to Arma lost" : s.ArmaDetail,
                    Dcs = armaDown ? s.Dcs : LinkState.Error, DcsDetail = armaDown ? s.DcsDetail : DcsLink.Explain(e, _s.DcsHost, _s.DcsPort),
                });
                await _arma.DisconnectAsync();
                _dcs.Dispose();
                await Delay(3, ct);
            }
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var airBox = Bekaa.DcsBox(_s.AirMarginKm * 1000);
        var groundBox = Bekaa.DcsBox(1000);
        int hz = Math.Clamp(_s.UpdatesPerSecond, 1, 30);
        var period = TimeSpan.FromSeconds(1.0 / hz);
        var typesSent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var airLast = new HashSet<string>();
        var groundLast = new HashSet<string>();
        long tick = 0;

        while (!ct.IsCancellationRequested)
        {
            if (!_arma.Connected) throw new IOException("Arma connection closed");
            var started = DateTime.UtcNow;
            bool ground = tick % hz == 0;

            // ---- DCS -> Arma
            var units = await _dcs.SnapAsync(airBox, groundBox, ground, ct);
            var airNow = new HashSet<string>();
            var groundNow = new HashSet<string>();
            foreach (var u in units)
            {
                var entry = _map.ForDcs(u.Type);
                string kind = entry?.Kind ?? u.Kind;
                if (typesSent.Add(u.Type)) _arma.SendType(u.Type, kind, entry);
                var (x, y) = Bekaa.ToArma(u.Lat, u.Lon);
                var dir = Bekaa.DcsVectorToArma(u.Forward.X, u.Forward.Y, u.Forward.Z, u.Lat, u.Lon);
                var up = Bekaa.DcsVectorToArma(u.Up.X, u.Up.Y, u.Up.Z, u.Lat, u.Lon);
                var vel = Bekaa.DcsVectorToArma(u.Velocity.X, u.Velocity.Y, u.Velocity.Z, u.Lat, u.Lon);
                int side = u.Coalition switch { 2 => 1, 1 => 0, _ => 3 };
                _arma.SendUnit(new DcsUnitForArma(u.Id, u.Type, side, new ArmaVec(x, y, u.Alt), dir, up, vel, u.Name, u.Agl));
                (u.Kind is "plane" or "heli" ? airNow : groundNow).Add(u.Id);
            }
            foreach (var id in airLast.Where(id => !airNow.Contains(id))) _arma.SendGone(id);
            airLast = airNow;
            if (ground)
            {
                foreach (var id in groundLast.Where(id => !groundNow.Contains(id))) _arma.SendGone(id);
                groundLast = groundNow;
            }

            // ---- Arma -> DCS, whenever Arma finished a batch (once a second)
            int toDcs = _status.UnitsToDcs;
            var batch = Interlocked.Exchange(ref _batch, null);
            if (batch != null) toDcs = await _dcs.SetStaticsAsync(ToStatics(batch), ct);

            int toArma = airLast.Count + groundLast.Count;
            if (toArma != _status.UnitsToArma || toDcs != _status.UnitsToDcs)
                Set(s => s with { UnitsToArma = toArma, UnitsToDcs = toDcs });

            tick++;
            var wait = period - (DateTime.UtcNow - started);
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
        }
    }

    private IEnumerable<DcsLua.Static> ToStatics(List<ArmaUnit> units)
    {
        foreach (var u in units)
        {
            if (u.Kind is "plane" or "heli" or "boat") continue;          // statics can't fly; no water here
            if (u.Kind == "man" && !_s.ArmaInfantryToDcs) continue;
            if (u.Side == 3 && !_s.ArmaCiviliansToDcs) continue;
            if (u.Side < 0) continue;
            if (!Bekaa.OnMap(u.Pos.X, u.Pos.Y)) continue;
            int coal = u.Side switch { 0 => 1, 1 => 2, 2 => _s.IndependentCoalition, _ => 0 };
            string coalName = coal switch { 1 => "red", 2 => "blue", _ => "neutral" };
            _classes.TryGetValue(u.Type, out var info);
            string type = _map.ToDcs(u.Type, u.Kind, coalName, info);
            if (type == "") continue;
            var (dx, dz) = Bekaa.ArmaToDcs(u.Pos.X, u.Pos.Y);
            double heading = Bekaa.ArmaDirToDcsHeading(u.Dir, u.Pos.X, u.Pos.Y) * Math.PI / 180;
            yield return new DcsLua.Static("rSync_" + u.Id, type, coal, dx, dz, heading);
        }
    }

    private void Set(Func<SyncStatus, SyncStatus> change)
    {
        SyncStatus next;
        lock (this) { next = change(_status); if (next == _status) return; _status = next; }
        StatusChanged?.Invoke(next);
    }

    private void Write(string line) => Log?.Invoke($"[{DateTime.Now:HH:mm:ss}] {line}");

    private static async Task Delay(int seconds, CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(seconds), ct); } catch (OperationCanceledException) { }
    }
}
