using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using larpSync.Core.Geo;
using larpSync.Core.Mapping;
using larpSync.Core.Sqf;

namespace larpSync.Core.Arma;

// side is 0 east, 1 west, 2 independent, 3 civilian, -1 other
public sealed record ArmaUnit(int Id, string Kind, int Side, ArmaVec Pos, double Dir, string Type, string Name, bool IsPlayer,
    bool Dead = false, ArmaVec? Velocity = null, double Damage = 0);

// power is in kg
public sealed record ArmaBoom(ArmaVec Pos, double Agl, double Power);

// kind is 0 for a laser, 1 for an ir pointer
public sealed record ArmaSpot(string Key, int Kind, ArmaVec Origin, ArmaVec Point, int Code, int SourceId);

// agl is height above the ground, life goes from 0 to 1
public sealed record DcsUnitForArma(string Id, string DcsType, int Side, ArmaVec Pos, ArmaVec Dir, ArmaVec Up,
    ArmaVec Velocity, string Name, double Agl, double Life = 1, double Gear = -1, double Afterburner = 0, int Lights = 0);

// kind is 0 icon, 1 line, 2 ellipse, 3 rectangle, and side -1 means everyone can see it
public sealed record ArmaMarker(string Name, int Side, int Kind, string Text, double[] Points, double SizeA, double SizeB,
    double Dir, double[] Rgba, bool Filled);

// date is year, month, day, hour, minute
public sealed record ArmaEnv(int[] Date, double Overcast, double Fog, double FogDecay, double FogBase, double Rain);

// sides is who can see it
public sealed record DcsMarkForArma(int Id, int[] Sides, int Coalition, string Text, double X, double Y, string Author);

// category is 1 missile, 2 rocket, 3 bomb
public sealed record DcsWeaponForArma(string Id, int Category, ArmaVec Pos, ArmaVec Velocity, ArmaVec Dir, string Type = "");

public sealed record ArmaHello(string AddonVersion, string World, string Mission, string AcreVersion);

// connection to the arma server
public sealed class ArmaLink : IAsyncDisposable
{
    private TcpClient? _tcp;
    private StreamWriter? _writer;
    private readonly object _writeLock = new();
    private CancellationTokenSource? _cts;

    // runs for every line arma sends
    public event Action<object?[]>? LineReceived;
    public event Action<ArmaUnit>? UnitReceived;
    // moving vehicles get sent more often
    public event Action<ArmaUnit>? FastUnitReceived;
    // info about an arma class, only sent once
    public event Action<ArmaClassInfo>? ClassReceived;
    // arma is done sending units
    public event Action<double, int>? BatchFinished;
    public event Action<ArmaBoom>? Boom;
    // dcs unit id and power in kg
    public event Action<string, double>? UnitHit;
    // dcs unit id
    public event Action<string>? UnitKilled;
    // this is always the full list
    public event Action<List<ArmaSpot>>? Spots;
    // colour is 0 green, 1 red, 2 white, 3 orange, 4 blue
    public event Action<ArmaVec, int>? Smoke;
    // this is always the full list
    public event Action<List<ArmaMarker>>? Markers;
    // every 10 seconds
    public event Action<ArmaEnv>? Env;
    public event Action<ArmaHello>? Hello;
    public event Action<Exception?>? Disconnected;

    public bool Connected => _tcp?.Connected == true;
    public int AppId { get; private set; }

    // role is either "sync" or "acre", throws if the key is wrong
    public async Task ConnectAsync(string host, int port, string key, string role, string name, CancellationToken ct = default)
    {
        await DisconnectAsync();
        TcpClient tcp = new TcpClient { NoDelay = true };
        using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            await tcp.ConnectAsync(host, port, timeout.Token);
        }
        NetworkStream stream = tcp.GetStream();
        StreamReader reader = new StreamReader(stream, new UTF8Encoding(false));
        StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };

        string? hello;
        using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            hello = await reader.ReadLineAsync(timeout.Token);
        }
        if (hello == null || !SqfArray.TryParse(hello, out object?[]? h) || h.Length < 2 || h[0] as string != "salt" || h[1] is not string salt)
        {
            tcp.Dispose();
            throw new IOException("the Arma server did not answer like larpSync");
        }
        // prove we know the key without sending it
        byte[] proof = HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(salt));
        writer.WriteLine(SqfArray.Write("auth", Convert.ToHexString(proof).ToLowerInvariant(), role, name));

        string? reply;
        using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            reply = await reader.ReadLineAsync(timeout.Token);
        }
        if (reply == null || !SqfArray.TryParse(reply, out object?[]? a) || a.Length < 2 || a[0] as string != "auth")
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
                string? line = await reader.ReadLineAsync(ct);
                if (line == null) break;
                if (!SqfArray.TryParse(line, out object?[]? a) || a.Length == 0) continue;
                LineReceived?.Invoke(a);
                switch (a[0] as string)
                {
                    case "a" or "af" when a.Length >= 9 && a[4] is object?[] p && p.Length >= 3:
                        ArmaUnit unit = new ArmaUnit(ToInt(a[1]), a[2] as string ?? "", ToInt(a[3]),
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
                            object?[] size = x[5] as object?[] ?? Array.Empty<object?>();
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
                        string[] parents = (a[4] as object?[] ?? Array.Empty<object?>()).OfType<string>().ToArray();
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

    public void Send(params object?[] values)
    {
        StreamWriter w = _writer ?? throw new InvalidOperationException("not connected to Arma");
        string line = SqfArray.Write(values);
        lock (_writeLock) w.WriteLine(line);
    }

    // tell arma what models to use, only needs sent once
    public void SendType(string dcsType, string kind, TypeEntry? entry) =>
        Send("type", dcsType, kind, entry?.Arma ?? new List<string>(), entry?.Keys ?? new List<string>(), entry?.Standin ?? new List<string>());

    public void SendUnit(DcsUnitForArma u) =>
        Send("u", u.Id, u.DcsType, u.Side, u.Pos.ToArray(), u.Dir.ToArray(), u.Up.ToArray(), u.Velocity.ToArray(), u.Name, Math.Round(u.Agl, 2),
            Math.Round(u.Life, 2), Math.Round(u.Gear, 2), Math.Round(u.Afterburner, 2), u.Lights);

    // send all of them every time, arma deletes any that are missing
    public void SendWeapons(IEnumerable<DcsWeaponForArma> list) =>
        Send("wl", list.Select(w => (object?)new object?[] { w.Id, w.Category, w.Pos.ToArray(), w.Velocity.ToArray(), w.Dir.ToArray(), w.Type }).ToList());

    // best one first, only needs sent once
    public void SendWeaponType(string dcsType, IEnumerable<string> armaAmmo) =>
        Send("wtype", dcsType, armaAmmo.Select(a => (object?)a).ToList());

    // armaTarget is the unit it hit, -1 if it missed
    public void SendImpact(string id, int category, double explosiveKg, ArmaVec pos, double agl, ArmaVec velocity, bool smoke,
        string type = "", int armaTarget = -1, string dcsTarget = "") =>
        Send("wx", id, category, Math.Round(explosiveKg, 2), pos.ToArray(), Math.Round(agl, 1), velocity.ToArray(), smoke, type, armaTarget,
            dcsTarget);

    // unit id, calibre in mm, rounds per second
    public void SendGuns(IEnumerable<(string UnitId, int Calibre, int Rps)> guns) =>
        Send("guns", guns.Select(g => (object?)new object?[] { g.UnitId, g.Calibre, g.Rps }).ToList());

    public void SendDcsMarks(IEnumerable<DcsMarkForArma> marks) =>
        Send("dmk", marks.Select(m => (object?)new object?[]
        {
            m.Id, m.Sides.Select(s => (object?)s).ToList(), m.Coalition, m.Text, new object?[] { Math.Round(m.X, 1), Math.Round(m.Y, 1) }, m.Author,
        }).ToList());

    public void SendDead(string id) => Send("dead", id);

    public void SendGone(string id) => Send("gone", id);

    public void SendClear() => Send("clear");

    public async Task DisconnectAsync()
    {
        _cts?.Cancel();
        _cts = null;
        lock (_writeLock)
        {
            _writer?.Dispose();
            _writer = null;
        }
        _tcp?.Dispose();
        _tcp = null;
        await Task.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync();

    private static double ToD(object? o) => o is double d ? d : 0;
    private static ArmaVec Vec(object?[]? p) => p is { Length: >= 3 } ? new ArmaVec(ToD(p[0]), ToD(p[1]), ToD(p[2])) : new ArmaVec(0, 0, 0);
    private static int ToInt(object? o) => o is double d ? (int)d : 0;
}
