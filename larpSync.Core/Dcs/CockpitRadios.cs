using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace larpSync.Core.Dcs;

// modulation is 0 AM, 1 FM, 2 intercom, 3 off, 4 HAVE QUICK, 5 SATCOM, 6 MIDS, 7 SINCGARS
public sealed record CockpitRadio(int Number, string Name, double FrequencyMHz, int Modulation, double Volume)
{
    public bool Off => Modulation == 3 || FrequencyMHz <= 0;
    // is it on, and can acre tune it?
    public bool UsableInAcre => !Off && Modulation is 0 or 1 or 4 or 7 && FrequencyMHz >= 30 && FrequencyMHz <= 512;
}

// selected is 1 to 10, flares and chaff are -1 if we dont know
public sealed record CockpitInfo(string UnitName, string Aircraft, int Seat, int Selected, bool Ptt, bool CockpitPtt,
    IReadOnlyList<CockpitRadio> Radios, DateTime Received, int Flares = -1, int Chaff = -1)
{
    // have we heard from dcs in the last 3 seconds?
    public bool IsCurrent => DateTime.UtcNow - Received < TimeSpan.FromSeconds(3) && Aircraft != "";
}

// listens for larpSync-Export.lua on 9184 (srs uses 9084 so you can run both)
public sealed class CockpitRadios : IDisposable
{
    public const int Port = 9184;

    private UdpClient? _udp;
    private CancellationTokenSource? _cts;

    public event Action<CockpitInfo>? Updated;

    public CockpitInfo? Latest { get; private set; }

    // returns false if the port is taken
    public bool Start()
    {
        if (_udp != null) return true;
        try
        {
            _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, Port));
        }
        catch (SocketException) { return false; }
        _cts = new CancellationTokenSource();
        UdpClient udp = _udp;
        CancellationToken ct = _cts.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    UdpReceiveResult r = await udp.ReceiveAsync(ct);
                    CockpitInfo? info = Parse(Encoding.UTF8.GetString(r.Buffer));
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

    // returns null if it isnt a radio message
    public static CockpitInfo? Parse(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json.Trim());
            JsonElement r = doc.RootElement;
            List<CockpitRadio> radios = new List<CockpitRadio>();
            if (r.TryGetProperty("radios", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
            {
                int n = 0;
                foreach (JsonElement x in list.EnumerateArray())
                {
                    radios.Add(new CockpitRadio(n, Str(x, "name"), Num(x, "freq") / 1_000_000.0,
                        (int)Num(x, "modulation", 3), Num(x, "volume", 1)));
                    n++;
                }
            }
            bool cockpitPtt = r.TryGetProperty("capabilities", out JsonElement cap) && cap.ValueKind == JsonValueKind.Object
                              && cap.TryGetProperty("dcsPtt", out JsonElement d) && d.ValueKind == JsonValueKind.True;
            string unit = Str(r, "unit");
            if (Str(r, "name") == "Unknown") unit = ""; // not in an aircraft
            int flares = -1, chaff = -1;
            if (r.TryGetProperty("larpsyncCm", out JsonElement cm) && cm.ValueKind == JsonValueKind.Object)
            {
                flares = (int)Num(cm, "flare", -1);
                chaff = (int)Num(cm, "chaff", -1);
            }
            return new CockpitInfo(Str(r, "name"), unit, (int)Num(r, "seat"), (int)Num(r, "selected"),
                r.TryGetProperty("ptt", out JsonElement p) && p.ValueKind == JsonValueKind.True, cockpitPtt,
                radios, DateTime.UtcNow, flares, chaff);
        }
        catch { return null; }
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static double Num(JsonElement e, string name, double fallback = 0) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : fallback;

    public void Dispose()
    {
        _cts?.Cancel();
        _udp?.Dispose();
        _udp = null;
    }
}
