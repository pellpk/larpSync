using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using larpSync.Core.Geo;
using larpSync.Core.Mapping;
using larpSync.Core.Sqf;

namespace larpSync.Core.Arma;

/// <summary>An Arma unit as the Arma server reports it (once a second for each unit, each vehicle once).</summary>
/// <param name="Kind">"man", "car", "apc", "tank", "heli", "plane", "boat" or "static".</param>
/// <param name="Side">0 east (red), 1 west (blue), 2 independent, 3 civilian, -1 other.</param>
/// <param name="Dir">Direction in degrees from Arma grid north.</param>
/// <param name="Dead">A destroyed vehicle (sent for a few minutes so DCS can show the wreck).</param>
/// <param name="Velocity">m/s in Arma's frame (null if Arma didn't send it).</param>
public sealed record ArmaUnit(int Id, string Kind, int Side, ArmaVec Pos, double Dir, string Type, string Name, bool IsPlayer,
    bool Dead = false, ArmaVec? Velocity = null, double Damage = 0);

/// <summary>An explosion in Arma worth copying into DCS. Power in kg (DCS explosion size).</summary>
public sealed record ArmaBoom(ArmaVec Pos, double Agl, double Power);

/// <summary>A laser designator (Kind 0, Code) or IR pointer (Kind 1) in Arma. SourceId: the larpSync id of the unit/vehicle using it.</summary>
public sealed record ArmaSpot(string Key, int Kind, ArmaVec Origin, ArmaVec Point, int Code, int SourceId);

/// <summary>A DCS unit as Arma should show it: everything already in Arma's frame.</summary>
/// <param name="Id">Any string that stays the same for this unit (the DCS unit id).</param>
/// <param name="DcsType">The DCS type name; Arma picks the model from what <see cref="ArmaLink.SendType"/> said.</param>
/// <param name="Side">0 east (red), 1 west (blue), 2 independent, 3 civilian.</param>
/// <param name="Agl">Height above DCS ground in metres; under 15 m Arma puts it on Arma's own ground.</param>
/// <param name="Life">0..1 health left (Arma shows damage smoke/fire).</param>
public sealed record DcsUnitForArma(string Id, string DcsType, int Side, ArmaVec Pos, ArmaVec Dir, ArmaVec Up,
    ArmaVec Velocity, string Name, double Agl, double Life = 1, double Gear = -1, double Afterburner = 0, int Lights = 0);

/// <summary>A player-placed Arma map marker (incl. cTab/BCE markers) for DCS.</summary>
/// <param name="Side">Arma side that can see it (0 east, 1 west, 2 independent, 3 civilian), -1 everyone.</param>
/// <param name="Kind">0 icon, 1 line, 2 ellipse, 3 rectangle.</param>
/// <param name="Points">Icon/ellipse/rectangle: the centre [x, y]. Line: [x1, y1, x2, y2, ...].</param>
/// <param name="SizeA">Ellipse/rectangle half-size along x (before rotating by <paramref name="Dir"/>).</param>
/// <param name="Rgba">Marker colour, 0..1.</param>
public sealed record ArmaMarker(string Name, int Side, int Kind, string Text, double[] Points, double SizeA, double SizeB,
    double Dir, double[] Rgba, bool Filled);

/// <summary>Arma's time and weather. Date: year, month, day, hour, minute. Fog/overcast/rain 0..1; FogBase in metres ASL.</summary>
public sealed record ArmaEnv(int[] Date, double Overcast, double Fog, double FogDecay, double FogBase, double Rain);

/// <summary>A DCS F10 map mark for Arma's map. Sides: the Arma sides that may see it.</summary>
public sealed record DcsMarkForArma(int Id, int[] Sides, int Coalition, string Text, double X, double Y, string Author);

/// <summary>A DCS weapon in flight, in Arma's frame. Category: 1 missile, 2 rocket, 3 bomb. Type: the DCS weapon
/// type (announce it once with <see cref="ArmaLink.SendWeaponType"/>).</summary>
public sealed record DcsWeaponForArma(string Id, int Category, ArmaVec Pos, ArmaVec Velocity, ArmaVec Dir, string Type = "");

/// <summary>What the Arma server said when we connected.</summary>
public sealed record ArmaHello(string AddonVersion, string World, string Mission, string AcreVersion);

/// <summary>
/// The TCP link to the larpSync extension running inside the Arma server. Messages are SQF arrays, one per line.
/// Events are raised on a background thread: in a WPF app, use Dispatcher.Invoke before touching the UI.
/// </summary>
public sealed class ArmaLink : IAsyncDisposable
{
    private TcpClient? _tcp;
    private StreamWriter? _writer;
    private readonly object _writeLock = new();
    private CancellationTokenSource? _cts;

    /// <summary>Any line from Arma, already parsed (first element is the message name).</summary>
    public event Action<object?[]>? LineReceived;
    /// <summary>An ["a", ...] line: one Arma unit.</summary>
    public event Action<ArmaUnit>? UnitReceived;
    /// <summary>A moving ground vehicle, 10 times a second between the once-a-second batches.</summary>
    public event Action<ArmaUnit>? FastUnitReceived;
    /// <summary>A ["cls", ...] line: what an Arma class is (sent once per class before its first unit).</summary>
    public event Action<ArmaClassInfo>? ClassReceived;
    /// <summary>A ["tick", ...] line: Arma finished sending a batch of units (time, count).</summary>
    public event Action<double, int>? BatchFinished;
    /// <summary>An explosion in Arma (artillery, AT, bombs...) to copy into DCS.</summary>
    public event Action<ArmaBoom>? Boom;
    /// <summary>Gunfire hit a DCS unit's model in Arma (helicopters): DCS unit id, power in kg.</summary>
    public event Action<string, double>? UnitHit;
    /// <summary>Arma destroyed the copy of this DCS ground unit / soldier.</summary>
    public event Action<string>? UnitKilled;
    /// <summary>The full current list of laser designators and IR pointers in Arma (about twice a second).</summary>
    public event Action<List<ArmaSpot>>? Spots;
    /// <summary>A smoke grenade/shell in Arma: position, colour (0 green, 1 red, 2 white, 3 orange, 4 blue).</summary>
    public event Action<ArmaVec, int>? Smoke;
    /// <summary>All player map markers (sent when any of them changes).</summary>
    public event Action<List<ArmaMarker>>? Markers;
    /// <summary>Arma's time and weather, every 10 seconds.</summary>
    public event Action<ArmaEnv>? Env;
    /// <summary>Arma said hello (version, world, mission, ACRE version).</summary>
    public event Action<ArmaHello>? Hello;
    /// <summary>The connection dropped (or failed to read).</summary>
    public event Action<Exception?>? Disconnected;

    public bool Connected => _tcp?.Connected == true;
    /// <summary>The id the extension gave this connection.</summary>
    public int AppId { get; private set; }

    /// <summary>
    /// Connects to the extension and authenticates. Throws <see cref="AuthenticationException"/> if the key is
    /// wrong, <see cref="SocketException"/> if nothing is listening.
    /// </summary>
    /// <param name="role">"sync" or "acre".</param>
    public async Task ConnectAsync(string host, int port, string key, string role, string name, CancellationToken ct = default)
    {
        await DisconnectAsync();
        var tcp = new TcpClient { NoDelay = true };
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            await tcp.ConnectAsync(host, port, timeout.Token);
        }
        var stream = tcp.GetStream();
        var reader = new StreamReader(stream, new UTF8Encoding(false));
        var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        writer.WriteLine(SqfArray.Write("auth", key, role, name));

        string? reply;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            reply = await reader.ReadLineAsync(timeout.Token);
        }
        if (reply == null || !SqfArray.TryParse(reply, out var a) || a.Length < 2 || a[0] as string != "auth")
        {
            tcp.Dispose();
            throw new IOException("the Arma server did not answer like larpSync");
        }
        if (a[1] as string != "ok")
        {
            tcp.Dispose();
            throw new AuthenticationException("the Arma server refused the key");
        }
        AppId = a.Length > 2 ? ToInt(a[2]) : 0;
        _tcp = tcp;
        _writer = writer;
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => ReadLoop(reader, _cts.Token));
        Send("hello", role, name, "0.2.0");
    }

    private async Task ReadLoop(StreamReader reader, CancellationToken ct)
    {
        Exception? error = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line == null) break;
                if (!SqfArray.TryParse(line, out var a) || a.Length == 0) continue;
                LineReceived?.Invoke(a);
                switch (a[0] as string)
                {
                    case "a" or "af" when a.Length >= 9 && a[4] is object?[] p && p.Length >= 3:
                        var unit = new ArmaUnit(ToInt(a[1]), a[2] as string ?? "", ToInt(a[3]),
                            new ArmaVec(ToD(p[0]), ToD(p[1]), ToD(p[2])), ToD(a[5]), a[6] as string ?? "", a[7] as string ?? "", a[8] is true,
                            a.Length > 9 && a[9] is true, a.Length > 10 && a[10] is object?[] { Length: >= 3 } v ? Vec(v) : null,
                            a.Length > 11 ? ToD(a[11]) : 0);
                        if ((string)a[0]! == "a") UnitReceived?.Invoke(unit); else FastUnitReceived?.Invoke(unit);
                        break;
                    case "boom" when a.Length >= 4 && a[1] is object?[] bp:
                        Boom?.Invoke(new ArmaBoom(Vec(bp), ToD(a[2]), ToD(a[3])));
                        break;
                    case "hitd" when a.Length >= 3:
                        UnitHit?.Invoke(a[1] as string ?? ToInt(a[1]).ToString(), ToD(a[2]));
                        break;
                    case "kill" when a.Length >= 2:
                        UnitKilled?.Invoke(a[1] as string ?? ToInt(a[1]).ToString());
                        break;
                    case "smoke" when a.Length >= 3 && a[1] is object?[] sp:
                        Smoke?.Invoke(Vec(sp), ToInt(a[2]));
                        break;
                    case "lz" when a.Length >= 2 && a[1] is object?[] list:
                        Spots?.Invoke(list.OfType<object?[]>().Where(x => x.Length >= 6)
                            .Select(x => new ArmaSpot(x[0] as string ?? "", ToInt(x[1]), Vec(x[2] as object?[]), Vec(x[3] as object?[]),
                                ToInt(x[4]), ToInt(x[5]))).ToList());
                        break;
                    case "mk" when a.Length >= 2 && a[1] is object?[] mk:
                        Markers?.Invoke(mk.OfType<object?[]>().Where(x => x.Length >= 9).Select(x =>
                        {
                            var size = x[5] as object?[] ?? Array.Empty<object?>();
                            return new ArmaMarker(x[0] as string ?? "", ToInt(x[1]), ToInt(x[2]), x[3] as string ?? "",
                                (x[4] as object?[] ?? Array.Empty<object?>()).Select(ToD).ToArray(),
                                size.Length > 0 ? ToD(size[0]) : 1, size.Length > 1 ? ToD(size[1]) : 1, ToD(x[6]),
                                (x[7] as object?[] ?? Array.Empty<object?>()).Select(ToD).ToArray(), x[8] is true);
                        }).ToList());
                        break;
                    case "env" when a.Length >= 7 && a[1] is object?[] date:
                        Env?.Invoke(new ArmaEnv(date.Select(ToInt).ToArray(), ToD(a[2]), ToD(a[3]), ToD(a[4]), ToD(a[5]), ToD(a[6])));
                        break;
                    case "cls" when a.Length >= 5:
                        var parents = (a[4] as object?[] ?? Array.Empty<object?>()).OfType<string>().ToArray();
                        ClassReceived?.Invoke(new ArmaClassInfo(a[1] as string ?? "", a[2] as string ?? "", a[3] as string ?? "", parents));
                        break;
                    case "tick" when a.Length >= 3:
                        BatchFinished?.Invoke(ToD(a[1]), ToInt(a[2]));
                        break;
                    case "hello" when a.Length >= 4:
                        Hello?.Invoke(new ArmaHello(a[1] as string ?? "", a[2] as string ?? "", a[3] as string ?? "",
                            a.Length > 5 ? a[5] as string ?? "" : ""));
                        break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { error = e; }
        if (!ct.IsCancellationRequested) Disconnected?.Invoke(error);
    }

    /// <summary>Sends one line (an SQF array built from the values).</summary>
    public void Send(params object?[] values)
    {
        var w = _writer ?? throw new InvalidOperationException("not connected to Arma");
        var line = SqfArray.Write(values);
        lock (_writeLock) w.WriteLine(line);
    }

    /// <summary>Tells Arma which models can show a DCS type. Send once per type before its first unit.</summary>
    public void SendType(string dcsType, string kind, TypeEntry? entry) =>
        Send("type", dcsType, kind, entry?.Arma ?? new List<string>(), entry?.Keys ?? new List<string>(), entry?.Standin ?? new List<string>());

    /// <summary>Tells Arma where a DCS unit is now. Send each unit 5-10 times a second for smooth movement.</summary>
    public void SendUnit(DcsUnitForArma u) =>
        Send("u", u.Id, u.DcsType, u.Side, u.Pos.ToArray(), u.Dir.ToArray(), u.Up.ToArray(), u.Velocity.ToArray(), u.Name, Math.Round(u.Agl, 2),
            Math.Round(u.Life, 2), Math.Round(u.Gear, 2), Math.Round(u.Afterburner, 2), u.Lights);

    /// <summary>All DCS weapons in flight right now (send every update; Arma drops the ones that are missing).</summary>
    public void SendWeapons(IEnumerable<DcsWeaponForArma> list) =>
        Send("wl", list.Select(w => (object?)new object?[] { w.Id, w.Category, w.Pos.ToArray(), w.Velocity.ToArray(), w.Dir.ToArray(), w.Type }).ToList());

    /// <summary>Which Arma munitions can stand in for a DCS weapon type, best first. Send once per type.</summary>
    public void SendWeaponType(string dcsType, IEnumerable<string> armaAmmo) =>
        Send("wtype", dcsType, armaAmmo.Select(a => (object?)a).ToList());

    /// <summary>A DCS weapon hit here: Arma fires its own copy of the weapon into the same spot along the same path
    /// (at <paramref name="armaTarget"/>, the larpSync id of the Arma unit DCS hit, if any; -1 none).</summary>
    public void SendImpact(string id, int category, double explosiveKg, ArmaVec pos, double agl, ArmaVec velocity, bool smoke,
        string type = "", int armaTarget = -1, string dcsTarget = "") =>
        Send("wx", id, category, Math.Round(explosiveKg, 2), pos.ToArray(), Math.Round(agl, 1), velocity.ToArray(), smoke, type, armaTarget,
            dcsTarget);

    /// <summary>The DCS aircraft firing their guns right now: (unit id, calibre mm, rounds per second).</summary>
    public void SendGuns(IEnumerable<(string UnitId, int Calibre, int Rps)> guns) =>
        Send("guns", guns.Select(g => (object?)new object?[] { g.UnitId, g.Calibre, g.Rps }).ToList());

    /// <summary>All DCS F10 map marks Arma players should see (send when they change).</summary>
    public void SendDcsMarks(IEnumerable<DcsMarkForArma> marks) =>
        Send("dmk", marks.Select(m => (object?)new object?[]
        {
            m.Id, m.Sides.Select(s => (object?)s).ToList(), m.Coalition, m.Text, new object?[] { Math.Round(m.X, 1), Math.Round(m.Y, 1) }, m.Author,
        }).ToList());

    /// <summary>A DCS unit died: Arma turns its model into a wreck.</summary>
    public void SendDead(string id) => Send("dead", id);

    /// <summary>Tells Arma a DCS unit is gone (Arma also drops units it hasn't heard about for 20 s).</summary>
    public void SendGone(string id) => Send("gone", id);

    /// <summary>Removes every DCS unit this app sent from Arma.</summary>
    public void SendClear() => Send("clear");

    public async Task DisconnectAsync()
    {
        _cts?.Cancel();
        _cts = null;
        lock (_writeLock) { _writer?.Dispose(); _writer = null; }
        _tcp?.Dispose();
        _tcp = null;
        await Task.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync();

    private static double ToD(object? o) => o is double d ? d : 0;
    private static ArmaVec Vec(object?[]? p) => p is { Length: >= 3 } ? new ArmaVec(ToD(p[0]), ToD(p[1]), ToD(p[2])) : new ArmaVec(0, 0, 0);
    private static int ToInt(object? o) => o is double d ? (int)d : 0;
}
