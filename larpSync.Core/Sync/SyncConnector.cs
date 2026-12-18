using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using larpSync.Core.Arma;
using larpSync.Core.Dcs;
using larpSync.Core.Geo;
using larpSync.Core.Mapping;

namespace larpSync.Core;

public enum LinkState { Off, Connecting, Connected, Error }

public sealed class SyncSettings
{
    public string DcsHost { get; set; } = "127.0.0.1";
    public int DcsPort { get; set; } = 50051;
    public string ArmaHost { get; set; } = "127.0.0.1";
    public int ArmaPort { get; set; } = 50150;
    public string ArmaKey { get; set; } = "";
    public string Name { get; set; } = Environment.MachineName;
    // aircraft updates a second
    public int UpdatesPerSecond { get; set; } = 30;
    public double AirMarginKm { get; set; } = 60;
    public bool ArmaInfantryToDcs { get; set; } = true;
    // off because dcs doesnt have civilians, they'd show up as armed insurgents lmao
    public bool ArmaCiviliansToDcs { get; set; } = false;
    // what side independent is in dcs (0 neutral, 1 red, 2 blue)
    public int IndependentCoalition { get; set; } = 1;
    // if its null we use the one next to the app
    public string? TypeMapPath { get; set; }
    // if its null we find it ourselves
    public string? DcsSavedGames { get; set; }
}

public sealed record SyncStatus(
    LinkState Dcs, string DcsDetail,
    LinkState Arma, string ArmaDetail,
    string DcsVersion, string ArmaWorld, string ArmaMission,
    int UnitsToArma, int UnitsToDcs)
{
    public bool IsBekaa => ArmaWorld.Contains("bekaa", StringComparison.OrdinalIgnoreCase);
}

// moves units between dcs and arma, run it on the pc thats running dcs
public sealed class SyncConnector : IAsyncDisposable
{
    private readonly SyncSettings _s;
    private readonly TypeMap _map;
    // placed objects
    private readonly StaticMap _staticMap = StaticMap.Load();
    private volatile List<(int Id, string Class, ArmaVec Pos, double Dir, bool Dead)> _armaObjs = new();
    private readonly ConcurrentQueue<string> _staticKills = new();
    private string _dstaticsSent = "";
    private int _worldTick;
    private CancellationTokenSource? _cts;
    private Task? _task;

    private readonly DcsLink _dcs = new();
    private readonly ArmaLink _arma = new();
    private readonly ConcurrentDictionary<string, ArmaClassInfo> _classes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<ArmaUnit> _incoming = new();
    // arma units
    private readonly ConcurrentDictionary<int, ArmaUnit> _armaNow = new();
    private volatile bool _armaDirty;

    // what arma did, waiting to go to dcs
    private readonly ConcurrentQueue<ArmaBoom> _booms = new();
    private readonly ConcurrentQueue<string> _kills = new();
    private readonly WeaponMap _weapons;
    private readonly ConcurrentDictionary<string, double> _hits = new();
    private readonly ConcurrentQueue<(ArmaVec Pos, int Colour)> _smoke = new();
    private volatile List<ArmaSpot>? _spots;
    private volatile List<DcsLua.StrobeInfo>? _strobes;
    private volatile List<ArmaMarker>? _markers, _markersLast;
    private volatile ArmaEnv? _env;
    private (double Visibility, double Thickness) _fogSent = (-1, -1);
    private string _dcsMarksSent = "";
    private int _patchedLoad;
    private string _offeredLoad = "";
    private readonly Dictionary<string, string> _spPatched = new(StringComparer.OrdinalIgnoreCase); // missions we already patched, and what weather they got
    private volatile bool _sayRestart;

    private SyncStatus _status = new(LinkState.Off, "", LinkState.Off, "", "", "", "", 0, 0);

    public event Action<SyncStatus>? StatusChanged;
    public event Action<string>? Log;
    // mission has the wrong weather, so ask the user if they want it patched
    public event Action<string, string>? MissionPatchOffer;

    public SyncStatus Status => _status;
    public bool Running => _task is { IsCompleted: false };

    public SyncConnector(SyncSettings settings)
    {
        _s = settings;
        _map = TypeMap.Load(settings.TypeMapPath);
        _weapons = WeaponMap.Load(settings.TypeMapPath is { } tm ? Path.Combine(Path.GetDirectoryName(tm) ?? "", "weapons.json") : null);
        _arma.UnitKilled += id => _kills.Enqueue(id);
        _arma.LineReceived += OnArmaObjects;
        _arma.ClassReceived += c =>
        {
            _classes[c.Class] = c;
            _map.ClearCache(c.Class);
        };
        _arma.UnitReceived += u => _incoming.Enqueue(u);
        _arma.FastUnitReceived += u =>
        {
            if (!_armaNow.TryGetValue(u.Id, out ArmaUnit? old)) return;
            _armaNow[u.Id] = u with { Dead = old.Dead, Damage = old.Damage }; // only the full updates have these
            _armaDirty = true;
        };
        _arma.BatchFinished += (_, _) =>
        {
            List<ArmaUnit> list = new List<ArmaUnit>();
            while (_incoming.TryDequeue(out ArmaUnit? u)) list.Add(u);
            _armaNow.Clear();
            foreach (ArmaUnit u in list) _armaNow[u.Id] = u;
            _armaDirty = true;
        };
        _arma.Boom += b => { if (_booms.Count < 200) _booms.Enqueue(b); };
        _arma.UnitHit += (id, power) => _hits.AddOrUpdate(id, power, (_, old) => old + power);
        _arma.Smoke += (pos, colour) => _smoke.Enqueue((pos, colour));
        _arma.Spots += list => _spots = list;
        _arma.Markers += list =>
        {
            _markers = list;
            _markersLast = list;
        };
        _arma.Env += env => _env = env;
        _arma.Hello += h =>
        {
            Set(s => s with { ArmaWorld = h.World, ArmaMission = h.Mission });
            Write($"Arma: {h.AddonVersion}, map {h.World}, mission {h.Mission}" + (h.AcreVersion != "" ? $", ACRE {h.AcreVersion}" : ""));
        };
    }

    // connect, and keep reconnecting if it drops
    public Task StartAsync()
    {
        if (Running) return Task.CompletedTask;
        _cts = new CancellationTokenSource();
        _task = Task.Run(() => SuperviseAsync(_cts.Token));
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        if (_cts == null) return;
        _cts.Cancel();
        // if this throws, the app crashes when you disconnect
        try { if (_task != null) await _task; } catch { }
        try { if (_arma.Connected) _arma.SendClear(); } catch { }
        try { await _dcs.ClearStaticsAsync(); } catch { }
        try { await _arma.DisconnectAsync(); } catch { }
        try { _dcs.Dispose(); } catch { }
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
                        ? $"No larpSync server at {_s.ArmaHost}:{_s.ArmaPort} (is the mission running with @larpSync?)" : e.Message;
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
                    Arma = armaDown ? LinkState.Error : s.Arma,
                    ArmaDetail = armaDown ? "Connection to Arma lost" : s.ArmaDetail,
                    Dcs = armaDown ? s.Dcs : LinkState.Error,
                    DcsDetail = armaDown ? s.DcsDetail : DcsLink.Explain(e, _s.DcsHost, _s.DcsPort),
                });
                await _arma.DisconnectAsync();
                _dcs.Dispose();
                await Delay(3, ct);
            }
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        // probably a new mission, so send everything again
        _markers = _markersLast;
        _dstaticsSent = "";
        _fogSent = (-1, -1);
        _dcsMarksSent = "";
        _patchedLoad = 0;
        _armaDirty = true;

        // run these at the same time so they dont wait on each other
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task[] all = new[] { UnitsAsync(stop.Token), ArmaUnitsAsync(stop.Token), CombatAndWorldAsync(stop.Token), LasersAsync(stop.Token) };
        Task first = await Task.WhenAny(all); // one only stops if something broke
        stop.Cancel();
        try { await Task.WhenAll(all); } catch { }
        await first;
    }

    private TimeSpan Period => TimeSpan.FromSeconds(1.0 / Math.Clamp(_s.UpdatesPerSecond, 1, 30));

    private static async Task Rest(DateTime started, TimeSpan period, CancellationToken ct)
    {
        TimeSpan wait = period - (DateTime.UtcNow - started);
        if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
    }

    // send arma units to dcs
    private async Task ArmaUnitsAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            DateTime started = DateTime.UtcNow;
            if (_armaDirty)
            {
                _armaDirty = false;
                int n = await _dcs.SetStaticsAsync(ToStatics(_armaNow.Values.ToList()).Concat(ObjectStatics()).ToList(), ct);
                if (n != _status.UnitsToDcs) Set(s => s with { UnitsToDcs = n });
            }
            await Rest(started, Period, ct);
        }
    }

    // lasers get their own loop so nothing slows them down
    private async Task LasersAsync(CancellationToken ct)
    {
        List<DcsLua.Boom> noBooms = new List<DcsLua.Boom>();
        List<(string, double)> noHits = new List<(string, double)>();
        List<DcsLua.SmokeInfo> noSmoke = new List<DcsLua.SmokeInfo>();
        while (!ct.IsCancellationRequested)
        {
            try
            {
                List<DcsLua.StrobeInfo>? strobes = Interlocked.Exchange(ref _strobes, null);
                if (strobes != null) await _dcs.SetStrobesAsync(strobes, ct);
                List<ArmaSpot>? armaSpots = Interlocked.Exchange(ref _spots, null);
                if (armaSpots != null)
                {
                    List<DcsLua.SpotInfo> spots = armaSpots.Select(s =>
                    {
                        (double px, double pz) = Bekaa.ArmaToDcs(s.Point.X, s.Point.Y);
                        return new DcsLua.SpotInfo(s.Key, s.Kind, "larpSync_" + s.SourceId, px, s.Point.Z, pz, s.Code);
                    }).ToList();
                    await _dcs.CombatAsync(noBooms, noHits, noSmoke, spots, ct);
                }
                await Task.Delay(10, ct);
            }
            catch (Exception) when (ct.IsCancellationRequested) { }
            catch (Exception) { await Delay(1, ct); } // UnitsAsync will reconnect us
        }
    }

    private async Task UnitsAsync(CancellationToken ct)
    {
        (double MinX, double MaxX, double MinZ, double MaxZ) airBox = Bekaa.DcsBox(_s.AirMarginKm * 1000);
        (double MinX, double MaxX, double MinZ, double MaxZ) groundBox = Bekaa.DcsBox(1000);
        HashSet<string> typesSent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> airLast = new HashSet<string>();
        HashSet<string> groundLast = new HashSet<string>();
        DateTime nextGround = DateTime.MinValue;

        while (!ct.IsCancellationRequested)
        {
            if (!_arma.Connected) throw new IOException("Arma connection closed");
            DateTime started = DateTime.UtcNow;
            // aircraft every time, ground units 10 times a second
            bool ground = started >= nextGround;
            if (ground) nextGround = started.AddSeconds(0.1);
            List<DcsUnit> units = await _dcs.SnapAsync(airBox, groundBox, ground, ct);
            HashSet<string> airNow = new HashSet<string>();
            HashSet<string> groundNow = new HashSet<string>();
            foreach (DcsUnit u in units)
            {
                TypeEntry? entry = _map.ForDcs(u.Type);
                string kind = entry?.Kind ?? u.Kind;
                if (typesSent.Add(u.Type)) _arma.SendType(u.Type, kind, entry);
                (double x, double y) = Bekaa.ToArma(u.Lat, u.Lon);
                ArmaVec dir = Bekaa.DcsVectorToArma(u.Forward.X, u.Forward.Y, u.Forward.Z, u.Lat, u.Lon);
                ArmaVec up = Bekaa.DcsVectorToArma(u.Up.X, u.Up.Y, u.Up.Z, u.Lat, u.Lon);
                ArmaVec vel = Bekaa.DcsVectorToArma(u.Velocity.X, u.Velocity.Y, u.Velocity.Z, u.Lat, u.Lon);
                int side = u.Coalition switch { 2 => 1, 1 => 0, _ => 3 };
                _arma.SendUnit(new DcsUnitForArma(u.Id, u.Type, side, new ArmaVec(x, y, u.Alt), dir, up, vel, u.Name, u.Agl, u.Life, u.Gear, u.Afterburner, u.Lights));
                (u.Kind is "plane" or "heli" ? airNow : groundNow).Add(u.Id);
            }
            foreach (string id in airLast.Where(id => !airNow.Contains(id))) _arma.SendGone(id);
            airLast = airNow;
            if (ground)
            {
                foreach (string id in groundLast.Where(id => !groundNow.Contains(id))) _arma.SendGone(id);
                groundLast = groundNow;
            }
            int toArma = airLast.Count + groundLast.Count;
            if (toArma != _status.UnitsToArma) Set(s => s with { UnitsToArma = toArma });
            await Rest(started, Period, ct);
        }
    }

    private async Task CombatAndWorldAsync(CancellationToken ct)
    {
        HashSet<string> weaponTypesSent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void WeaponType(string t) { if (t != "" && weaponTypesSent.Add(t)) _arma.SendWeaponType(t, _weapons.ForDcs(t)); }
        bool weaponsShown = false, gunsFiring = false;
        DateTime nextWorld = DateTime.MinValue;
        while (!ct.IsCancellationRequested)
        {
            DateTime started = DateTime.UtcNow;

            // send dcs weapons to arma
            DcsCombat combat = await _dcs.CombatSnapAsync(ct);
            List<DcsWeaponForArma> flying = new List<DcsWeaponForArma>();
            foreach (DcsWeapon w in combat.Flying)
            {
                (double wx, double wy) = Bekaa.ToArma(w.Lat, w.Lon);
                if (!Bekaa.OnMap(wx, wy, _s.AirMarginKm * 1000)) continue;
                WeaponType(w.Type);
                flying.Add(new DcsWeaponForArma(w.Id, w.Category, new ArmaVec(wx, wy, w.Alt),
                    Bekaa.DcsVectorToArma(w.Velocity.X, w.Velocity.Y, w.Velocity.Z, w.Lat, w.Lon),
                    Bekaa.DcsVectorToArma(w.Forward.X, w.Forward.Y, w.Forward.Z, w.Lat, w.Lon), w.Type));
            }
            if (flying.Count > 0 || weaponsShown) _arma.SendWeapons(flying);
            weaponsShown = flying.Count > 0;
            foreach (DcsImpact i in combat.Impacts)
            {
                (double ix, double iy) = Bekaa.ToArma(i.Lat, i.Lon);
                if (!Bekaa.OnMap(ix, iy)) continue;
                bool wp = i.Type.Contains("M156", StringComparison.OrdinalIgnoreCase) || i.Type.Contains("WP", StringComparison.Ordinal)
                          || i.Type.Contains("SMOKE", StringComparison.OrdinalIgnoreCase) || i.Type.Contains("SMK", StringComparison.OrdinalIgnoreCase);
                WeaponType(i.Type);
                _arma.SendImpact(i.Id, i.Category, i.ExplosiveKg, new ArmaVec(ix, iy, i.Alt), i.Agl,
                    Bekaa.DcsVectorToArma(i.Velocity.X, i.Velocity.Y, i.Velocity.Z, i.Lat, i.Lon), wp, i.Type, i.HitArmaId, i.HitDcsId);
            }
            List<(string UnitId, int cal, int rps)> guns = combat.Guns.Select(g =>
            {
                (int cal, int rps) = Gun(g.Gun);
                return (g.UnitId, cal, rps);
            }).ToList();
            if (guns.Count > 0 || gunsFiring) _arma.SendGuns(guns);
            gunsFiring = guns.Count > 0;
            foreach (string id in combat.Dead) _arma.SendDead(id);
            // dcs killed an arma unit
            foreach (string id in combat.ArmaKilled) _arma.Send("dk", id);

            // send arma weapons to dcs
            await SendCombatToDcsAsync(ct);

            // markers, fog and time, once a second
            if (started >= nextWorld)
            {
                nextWorld = started.AddSeconds(1);
                await WorldAsync(ct);
            }
            await Rest(started, Period, ct);
        }
    }

    // calibre (mm) and fire rate
    private static (int Calibre, int Rps) Gun(string name)
    {
        string n = name.ToUpperInvariant();
        if (n.Contains("GAU-8") || n.Contains("GAU_8") || n.Contains("GAU8")) return (30, 65);
        if (n.Contains("M230")) return (30, 10);
        if (n.Contains("GSH-30") || n.Contains("GSH_30") || n.Contains("30MM") || n.Contains("DEFA") || n.Contains("ADEN")) return (30, 30);
        if (n.Contains("GAU-12") || n.Contains("GAU_12") || n.Contains("25MM")) return (25, 60);
        if (n.Contains("M61") || n.Contains("20MM") || n.Contains("M197") || n.Contains("GAU-4")) return (20, 100);
        if (n.Contains("GSH-23") || n.Contains("23MM")) return (23, 60);
        if (n.Contains("M134") || n.Contains("GAU-17") || n.Contains("7.62") || n.Contains("M60") || n.Contains("PKT")) return (8, 50);
        if (n.Contains("GAU-19") || n.Contains("M2") || n.Contains("12.7") || n.Contains("50")) return (13, 20);
        return (20, 50);
    }

    private async Task SendCombatToDcsAsync(CancellationToken ct)
    {
        List<DcsLua.Boom> booms = new List<DcsLua.Boom>();
        while (booms.Count < 30 && _booms.TryDequeue(out ArmaBoom? b))
        {
            (double bx, double bz) = Bekaa.ArmaToDcs(b.Pos.X, b.Pos.Y);
            booms.Add(new DcsLua.Boom(bx, bz, Math.Max(0, b.Agl), Math.Clamp(b.Power, 0.5, 1000)));
        }
        List<(string, double)> hits = new List<(string, double)>();
        foreach (string id in _hits.Keys.ToList())
            if (_hits.TryRemove(id, out double p)) hits.Add((id, Math.Clamp(p, 0.2, 50)));
        List<DcsLua.SmokeInfo> smoke = new List<DcsLua.SmokeInfo>();
        while (_smoke.TryDequeue(out (ArmaVec Pos, int Colour) sm))
        {
            (double sx, double sz) = Bekaa.ArmaToDcs(sm.Pos.X, sm.Pos.Y);
            smoke.Add(new DcsLua.SmokeInfo(sx, sz, sm.Colour));
        }
        List<string> kills = new List<string>();
        while (_kills.TryDequeue(out string? k)) kills.Add(k);
        if (booms.Count + hits.Count + smoke.Count + kills.Count > 0)
            await _dcs.CombatAsync(booms, hits, smoke, null, ct, kills);
    }

    private int Coalition(int armaSide) => armaSide switch { 0 => 1, 1 => 2, 2 => _s.IndependentCoalition, _ => 0 };

    // os is arma's objects, sk is a destroyed dcs object, st is strobes
    private void OnArmaObjects(object?[] a)
    {
        if (a.Length < 2 || a[0] is not string tag) return;
        if (tag == "sk" && a[1] is string name)
        {
            _staticKills.Enqueue(name);
            return;
        }
        if (a[1] is not object?[] list) return;
        double D(object? v) => v is double d ? d : v is IConvertible c ? Convert.ToDouble(c, CultureInfo.InvariantCulture) : 0;
        if (tag == "st")
        {
            List<DcsLua.StrobeInfo> strobes = new List<DcsLua.StrobeInfo>();
            foreach (object? e in list)
            {
                if (e is not object?[] { Length: >= 5 } s || !Bekaa.OnMap(D(s[2]), D(s[3]))) continue;
                (double x, double z) = Bekaa.ArmaToDcs(D(s[2]), D(s[3]));
                strobes.Add(new DcsLua.StrobeInfo(s[0] as string ?? "", D(s[1]) < 0 ? "" : "larpSync_" + (int)D(s[1]), x, z, Math.Max(0, D(s[4]))));
            }
            _strobes = strobes;
            return;
        }
        if (tag != "os") return;
        List<(int, string, ArmaVec, double, bool)> now = new List<(int, string, ArmaVec, double, bool)>();
        foreach (object? e in list)
        {
            if (e is not object?[] { Length: >= 5 } o || o[2] is not object?[] { Length: >= 3 } p) continue;
            now.Add(((int)D(o[0]), o[1] as string ?? "", new ArmaVec(D(p[0]), D(p[1]), D(p[2])), D(o[3]), o[4] is false));
        }
        _armaObjs = now;
        _armaDirty = true;
    }

    // send arma's objects to dcs
    private IEnumerable<DcsLua.Static> ObjectStatics()
    {
        foreach ((int id, string cls, ArmaVec pos, double dir, bool dead) in _armaObjs)
        {
            if (!Bekaa.OnMap(pos.X, pos.Y)) continue;
            string type = _staticMap.ToDcs(cls);
            if (type == "") continue;
            (double dx, double dz) = Bekaa.ArmaToDcs(pos.X, pos.Y);
            double heading = Bekaa.ArmaDirToDcsHeading(dir, pos.X, pos.Y) * Math.PI / 180;
            yield return new DcsLua.Static("larpSync_o" + id, type, 0, dx, dz, heading, dead);
        }
    }

    // send dcs objects to arma if anything changed
    private async Task DcsStaticsToArmaAsync(CancellationToken ct)
    {
        while (_staticKills.TryDequeue(out string? name)) await _dcs.KillStaticAsync(name, ct);
        if (++_worldTick % 5 != 0) return;
        List<object?[]> list = new List<object?[]>();
        foreach (DcsStatic s in await _dcs.DcsStaticsAsync(Bekaa.DcsBox(200), ct))
        {
            string cls = _staticMap.ToArma(s.Type);
            if (cls == "") continue;
            (double x, double y) = Bekaa.ToArma(s.Lat, s.Lon);
            if (!Bekaa.OnMap(x, y)) continue;
            ArmaVec f = Bekaa.DcsVectorToArma(s.FwdX, 0, s.FwdZ, s.Lat, s.Lon);
            double dir = (Math.Atan2(f.X, f.Y) * 180 / Math.PI + 360) % 360;
            list.Add(new object?[] { s.Name, cls, new[] { Math.Round(x, 1), Math.Round(y, 1) }, Math.Round(dir), s.Dead });
        }
        string sig = JsonSerializer.Serialize(list);
        if (sig == _dstaticsSent) return;
        _dstaticsSent = sig;
        _arma.Send("ds", list.ToArray());
    }

    private async Task WorldAsync(CancellationToken ct)
    {
        await DcsStaticsToArmaAsync(ct);

        // send arma markers to dcs
        List<ArmaMarker>? markers = Interlocked.Exchange(ref _markers, null);
        if (markers != null) await _dcs.SetMarksAsync(markers.Select(ToMarkDraw).OfType<DcsLua.MarkDraw>().ToList(), ct);

        // send dcs markers to arma
        List<DcsMarkForArma> marks = new List<DcsMarkForArma>();
        foreach (DcsMark p in await _dcs.MarkPanelsAsync(ct))
        {
            (double x, double y) = Bekaa.ToArma(p.Lat, p.Lon);
            if (!Bekaa.OnMap(x, y)) continue;
            int[] sides = p.Coalition switch
            {
                1 or 2 => new[] { p.Coalition == 2 ? 1 : 0 }.Concat(_s.IndependentCoalition == p.Coalition ? new[] { 2 } : Array.Empty<int>()).ToArray(),
                _ => new[] { 0, 1, 2, 3 },
            };
            marks.Add(new DcsMarkForArma(p.Id, sides, p.Coalition, p.Text, x, y, p.Author));
        }
        string sig = string.Join("|", marks.Select(m => $"{m.Id};{m.Coalition};{m.Text};{m.X:0};{m.Y:0};{m.Author}"));
        if (sig != _dcsMarksSent)
        {
            _dcsMarksSent = sig;
            _arma.SendDcsMarks(marks);
        }

        ArmaEnv? env = _env;
        if (env == null) return;

        // we can change fog whenever
        (double Visibility, double Thickness) fog = MissionPatch.Fog(env.Fog, env.FogDecay, env.FogBase);
        if (fog != _fogSent)
        {
            _fogSent = fog;
            await _dcs.SetFogAsync(fog.Visibility, fog.Thickness, ct);
        }

        HookStatus? hs = HookStatus.Read(_s.DcsSavedGames);

        // but not time or clouds, so offer to patch the mission
        if (_sayRestart)
        {
            _sayRestart = false;
            await _dcs.CallAsync("trigger.action.outText('larpSync: Arma\\'s time and weather are in the mission now. Restart the mission to get them.', 20) return 0", ct);
        }
        // skip if its from the mission editor, dcs runs those from a temp copy
        if (hs is { IsCurrent: true, Multiplayer: false } && hs.MissionFile != "" && File.Exists(hs.MissionFile)
            && !hs.MissionFile.Contains(@"\Temp\", StringComparison.OrdinalIgnoreCase)
            && $"{hs.LoadId}|{hs.MissionFile}" != _offeredLoad && env.Date.Length >= 5)
        {
            _offeredLoad = $"{hs.LoadId}|{hs.MissionFile}";
            string want = EnvSignature(env);
            _spPatched.TryGetValue(hs.MissionFile, out string? had);
            if (had != want)
            {
                string summary = $"{env.Date[3]:00}:{env.Date[4]:00}, {env.Date[2]}/{env.Date[1]}/{env.Date[0]}, overcast {Math.Round(env.Overcast * 100)}%";
                MissionPatchOffer?.Invoke(hs.MissionFile, summary);
            }
        }

        // only right after a mission loads (and only on a server)
        if (hs is not { IsCurrent: true, Server: true, Multiplayer: true, WantPatch: true } || hs.LoadId == _patchedLoad
            || hs.MissionFile == "" || !File.Exists(hs.MissionFile) || hs.Folder == "") return;
        _patchedLoad = hs.LoadId;
        try
        {
            string dir = Path.Combine(hs.Folder, "larpSync");
            string path = MissionPatch.Write(hs.MissionFile, Path.Combine(dir, "missions"), env);
            File.WriteAllText(Path.Combine(dir, "load.txt"), $"{hs.LoadId}|{path}");
            Write(env.Date.Length >= 5
                ? $"DCS: reloading the mission with Arma's time {env.Date[3]:00}:{env.Date[4]:00} and weather"
                : "DCS: reloading the mission with Arma's weather");
        }
        catch (Exception e) { Write("DCS: couldn't give the mission Arma's time and weather: " + e.Message); }
    }

    // round it so tiny changes dont need a restart
    private static string EnvSignature(ArmaEnv env) =>
        $"{env.Date[0]}-{env.Date[1]}-{env.Date[2]} {env.Date[3]}:{env.Date[4] / 15} {Math.Round(env.Overcast * 10)}";

    // keep a backup next to the mission
    public bool PatchSingleplayerMission(string missionFile)
    {
        ArmaEnv? env = _env;
        if (env == null || env.Date.Length < 5) return false;
        try
        {
            string backup = Path.ChangeExtension(missionFile, ".larpsync-backup.miz");
            if (!File.Exists(backup)) File.Copy(missionFile, backup);
            string tmpDir = Path.Combine(Path.GetTempPath(), "larpSync");
            string patched = MissionPatch.Write(missionFile, tmpDir, env);
            File.Copy(patched, missionFile, true);
            File.Delete(patched);
            _spPatched[missionFile] = EnvSignature(env);
            _sayRestart = true;
            Write($"DCS: wrote Arma's time and weather into {Path.GetFileName(missionFile)} (backup: {Path.GetFileName(backup)}). Restart the mission.");
            return true;
        }
        catch (Exception e)
        {
            Write("DCS: couldn't write Arma's time and weather into the mission: " + e.Message);
            return false;
        }
    }

    private DcsLua.MarkDraw? ToMarkDraw(ArmaMarker m)
    {
        int coal = m.Side < 0 ? -1 : Coalition(m.Side);
        double[] rgba = m.Rgba.Length >= 4 ? m.Rgba.Take(4).ToArray() : new[] { 0.0, 0, 0, 1 };
        (double, double) D(double x, double y) => Bekaa.ArmaToDcs(x, y);
        List<(double X, double Z)> pts = new List<(double X, double Z)>();
        double radius = 0;
        if (m.Points.Length < 2) return null;
        double cx = m.Points[0], cy = m.Points[1];
        switch (m.Kind)
        {
            case 0:
                pts.Add(D(cx, cy));
                break;
            case 1:
                for (int i = 0; i + 1 < m.Points.Length; i += 2) pts.Add(D(m.Points[i], m.Points[i + 1]));
                if (pts.Count < 2) return null;
                break;
            case 2:
                pts.Add(D(cx, cy));
                radius = (Math.Abs(m.SizeA) + Math.Abs(m.SizeB)) / 2;
                break;
            case 3:
                double a = m.Dir * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
                foreach ((double ox, double oy) in new[] { (-m.SizeA, m.SizeB), (m.SizeA, m.SizeB), (m.SizeA, -m.SizeB), (-m.SizeA, -m.SizeB) })
                    pts.Add(D(cx + ox * cos + oy * sin, cy - ox * sin + oy * cos));
                break;
            default:
                return null;
        }
        if (!Bekaa.OnMap(cx, cy)) return null;
        string sig = FormattableString.Invariant(
            $"{coal}|{m.Kind}|{m.Text}|{string.Join(",", m.Points)}|{m.SizeA}|{m.SizeB}|{m.Dir}|{string.Join(",", rgba)}|{m.Filled}");
        return new DcsLua.MarkDraw(m.Name, sig, coal, m.Kind, m.Text, pts, radius, rgba, m.Filled);
    }

    private const double LeadSeconds = 0.2;

    private IEnumerable<DcsLua.Static> ToStatics(List<ArmaUnit> units)
    {
        foreach (ArmaUnit u in units)
        {
            if (u.Kind is "plane" or "heli" or "boat") continue; // cant be statics
            if (u.Kind == "man" && !_s.ArmaInfantryToDcs) continue;
            if (u.Side == 3 && u.Kind == "man" && !_s.ArmaCiviliansToDcs) continue;
            if (u.Side < 0) continue;
            if (!Bekaa.OnMap(u.Pos.X, u.Pos.Y)) continue;
            int coal = Coalition(u.Side);
            string coalName = coal switch { 1 => "red", 2 => "blue", _ => "neutral" };
            _classes.TryGetValue(u.Type, out ArmaClassInfo? info);
            string type = _map.ToDcs(u.Type, u.Kind, coalName, info);
            if (type == "") continue;
            // dcs moves vehicles and soldiers itself, so put the rest where they should be by now
            bool glide = u.Kind is "car" or "apc" or "tank" or "man";
            double lead = glide ? 0 : LeadSeconds;
            ArmaVec pos = u.Velocity is { } v ? new ArmaVec(u.Pos.X + v.X * lead, u.Pos.Y + v.Y * lead, u.Pos.Z) : u.Pos;
            (double dx, double dz) = Bekaa.ArmaToDcs(pos.X, pos.Y);
            double vx = 0, vz = 0;
            if (glide && u.Velocity is { } vel)
            {
                (double ax, double az) = Bekaa.ArmaToDcs(pos.X + vel.X, pos.Y + vel.Y);
                vx = ax - dx;
                vz = az - dz;
            }
            double heading = Bekaa.ArmaDirToDcsHeading(u.Dir, u.Pos.X, u.Pos.Y) * Math.PI / 180;
            yield return new DcsLua.Static("larpSync_" + u.Id, type, coal, dx, dz, heading, u.Dead, u.Damage, glide, vx, vz);
        }
    }

    private void Set(Func<SyncStatus, SyncStatus> change)
    {
        SyncStatus next;
        lock (this)
        {
            next = change(_status);
            if (next == _status) return;
            _status = next;
        }
        StatusChanged?.Invoke(next);
    }

    private void Write(string line) => Log?.Invoke($"[{DateTime.Now:HH:mm:ss}] {line}");

    private static async Task Delay(int seconds, CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(seconds), ct); } catch (OperationCanceledException) { }
    }
}
