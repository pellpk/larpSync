using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using rSync.Core.Geo;
using rSync.Core.Mapping;
using rSync.Core.Sqf;

namespace rSync.Core.Arma;

/// <summary>An Arma unit as the Arma server reports it (once a second for each unit, each vehicle once).</summary>
/// <param name="Kind">"man", "car", "apc", "tank", "heli", "plane", "boat" or "static".</param>
/// <param name="Side">0 east (red), 1 west (blue), 2 independent, 3 civilian, -1 other.</param>
/// <param name="Dir">Direction in degrees from Arma grid north.</param>
public sealed record ArmaUnit(int Id, string Kind, int Side, ArmaVec Pos, double Dir, string Type, string Name, bool IsPlayer);

/// <summary>A DCS unit as Arma should show it: everything already in Arma's frame.</summary>
/// <param name="Id">Any string that stays the same for this unit (the DCS unit id).</param>
/// <param name="DcsType">The DCS type name; Arma picks the model from what <see cref="ArmaLink.SendType"/> said.</param>
/// <param name="Side">0 east (red), 1 west (blue), 2 independent, 3 civilian.</param>
/// <param name="Agl">Height above DCS ground in metres; under 15 m Arma puts it on Arma's own ground.</param>
public sealed record DcsUnitForArma(string Id, string DcsType, int Side, ArmaVec Pos, ArmaVec Dir, ArmaVec Up,
    ArmaVec Velocity, string Name, double Agl);

/// <summary>What the Arma server said when we connected.</summary>
public sealed record ArmaHello(string AddonVersion, string World, string Mission, string AcreVersion);

/// <summary>
/// The TCP link to the rSync extension running inside the Arma server. Messages are SQF arrays, one per line.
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
    /// <summary>A ["cls", ...] line: what an Arma class is (sent once per class before its first unit).</summary>
    public event Action<ArmaClassInfo>? ClassReceived;
    /// <summary>A ["tick", ...] line: Arma finished sending a batch of units (time, count).</summary>
    public event Action<double, int>? BatchFinished;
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
            throw new IOException("the Arma server did not answer like rSync");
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
                    case "a" when a.Length >= 9 && a[4] is object?[] p && p.Length >= 3:
                        UnitReceived?.Invoke(new ArmaUnit(ToInt(a[1]), a[2] as string ?? "", ToInt(a[3]),
                            new ArmaVec(ToD(p[0]), ToD(p[1]), ToD(p[2])), ToD(a[5]), a[6] as string ?? "", a[7] as string ?? "", a[8] is true));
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
        Send("u", u.Id, u.DcsType, u.Side, u.Pos.ToArray(), u.Dir.ToArray(), u.Up.ToArray(), u.Velocity.ToArray(), u.Name, Math.Round(u.Agl, 2));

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
    private static int ToInt(object? o) => o is double d ? (int)d : 0;
}
