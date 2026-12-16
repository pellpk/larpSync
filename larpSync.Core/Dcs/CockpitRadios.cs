using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace larpSync.Core.Dcs;

/// <summary>One radio in your cockpit, as SRS's export script reads it.</summary>
/// <param name="Number">1-10 (0 is the intercom, which larpSync doesn't use).</param>
/// <param name="Name">e.g. "AN/ARC-164".</param>
/// <param name="FrequencyMHz">What the radio is tuned to.</param>
/// <param name="Modulation">0 AM, 1 FM, 2 intercom, 3 off/not fitted, 4 HAVE QUICK, 5 SATCOM, 6 MIDS, 7 SINCGARS.</param>
/// <param name="Volume">0..1, from the cockpit volume knob.</param>
public sealed record CockpitRadio(int Number, string Name, double FrequencyMHz, int Modulation, double Volume)
{
    /// <summary>Off or not fitted in this aircraft.</summary>
    public bool Off => Modulation == 3 || FrequencyMHz <= 0;
    /// <summary>Can be an ACRE radio: on, and inside the PRC-117F's 30-512 MHz (no HF, SATCOM or MIDS).</summary>
    public bool UsableInAcre => !Off && Modulation is 0 or 1 or 4 or 7 && FrequencyMHz >= 30 && FrequencyMHz <= 512;
}

/// <summary>Your cockpit's radios, sent ~5 times a second by the larpSync copy of SRS's export script.</summary>
/// <param name="UnitName">The DCS unit's name from the mission (not your player name).</param>
/// <param name="Aircraft">DCS type, e.g. "F-16C_50".</param>
/// <param name="Selected">The radio the cockpit's radio switch / SRS's selection points at (1-10).</param>
/// <param name="Ptt">The aircraft's own mic switch is pressed (only on aircraft where <paramref name="CockpitPtt"/>).</param>
/// <param name="CockpitPtt">This aircraft has a mic switch SRS can read.</param>
/// <param name="Flares">Flares left (-1 unknown).</param>
/// <param name="Chaff">Chaff left (-1 unknown).</param>
public sealed record CockpitInfo(string UnitName, string Aircraft, int Seat, int Selected, bool Ptt, bool CockpitPtt,
    IReadOnlyList<CockpitRadio> Radios, DateTime Received, int Flares = -1, int Chaff = -1)
{
    /// <summary>Heard from DCS in the last 3 seconds and you're in an aircraft.</summary>
    public bool IsCurrent => DateTime.UtcNow - Received < TimeSpan.FromSeconds(3) && Aircraft != "";
}

/// <summary>
/// Listens for the larpSync copy of SRS's DCS export (Scripts\larpSync\larpSync-Export.lua) on 127.0.0.1:9184.
/// SRS itself keeps using 9084, so both run side by side. Events come on a background thread.
/// </summary>
public sealed class CockpitRadios : IDisposable
{
    public const int Port = 9184;

    private UdpClient? _udp;
    private CancellationTokenSource? _cts;

    /// <summary>A new update from DCS.</summary>
    public event Action<CockpitInfo>? Updated;

    /// <summary>The latest update (null before the first one).</summary>
    public CockpitInfo? Latest { get; private set; }

    /// <summary>Starts listening. Returns false if the port is taken (another larpSync running?).</summary>
    public bool Start()
    {
        if (_udp != null) return true;
        try
        {
            _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, Port));
        }
        catch (SocketException) { return false; }
        _cts = new CancellationTokenSource();
        var udp = _udp;
        var ct = _cts.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var r = await udp.ReceiveAsync(ct);
                    var info = Parse(Encoding.UTF8.GetString(r.Buffer));
                    if (info == null) continue;
                    Latest = info;
                    Updated?.Invoke(info);
                }
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch { }
            }
        });
        return true;
    }

    /// <summary>Reads one SRS export message (JSON). Returns null if it isn't one.</summary>
    public static CockpitInfo? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json.Trim());
            var r = doc.RootElement;
            var radios = new List<CockpitRadio>();
            if (r.TryGetProperty("radios", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                int n = 0;
                foreach (var x in list.EnumerateArray())
                {
                    radios.Add(new CockpitRadio(n, Str(x, "name"), Num(x, "freq") / 1_000_000.0,
                        (int)Num(x, "modulation", 3), Num(x, "volume", 1)));
                    n++;
                }
            }
            bool cockpitPtt = r.TryGetProperty("capabilities", out var cap) && cap.ValueKind == JsonValueKind.Object
                              && cap.TryGetProperty("dcsPtt", out var d) && d.ValueKind == JsonValueKind.True;
            var unit = Str(r, "unit");
            if (Str(r, "name") == "Unknown") unit = "";   // SRS's export says "Unknown" when you're not in an aircraft
            int flares = -1, chaff = -1;
            if (r.TryGetProperty("larpsyncCm", out var cm) && cm.ValueKind == JsonValueKind.Object)
            {
                flares = (int)Num(cm, "flare", -1);
                chaff = (int)Num(cm, "chaff", -1);
            }
            return new CockpitInfo(Str(r, "name"), unit, (int)Num(r, "seat"), (int)Num(r, "selected"),
                r.TryGetProperty("ptt", out var p) && p.ValueKind == JsonValueKind.True, cockpitPtt,
                radios, DateTime.UtcNow, flares, chaff);
        }
        catch { return null; }
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static double Num(JsonElement e, string name, double fallback = 0) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : fallback;

    public void Dispose()
    {
        _cts?.Cancel();
        _udp?.Dispose();
        _udp = null;
    }
}
