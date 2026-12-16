using System.Collections.Concurrent;
using System.Security.Authentication;
using System.Text.Json;
using larpSync.Core.Acre;
using larpSync.Core.Arma;
using larpSync.Core.Dcs;

namespace larpSync.Core;

/// <summary>Settings for <see cref="AcreConnector"/>.</summary>
public sealed class AcreSettings
{
    public string ArmaHost { get; set; } = "127.0.0.1";
    public int ArmaPort { get; set; } = 50150;
    public string ArmaKey { get; set; } = "";
    /// <summary>
    /// Your DCS player name: the Arma server finds your aircraft by it. Leave empty to read it from DCS on
    /// this PC: from the larpSync DCS hook (singleplayer and multiplayer), else from DCS-gRPC (singleplayer).
    /// </summary>
    public string PilotName { get; set; } = "";
    /// <summary>DCS's Saved Games folder, where the hook writes larpSync\status.json. Null = find it.</summary>
    public string? DcsSavedGames { get; set; }
    /// <summary>Where to ask DCS-gRPC for the pilot name when there's no hook file.</summary>
    public string DcsHost { get; set; } = "127.0.0.1";
    public int DcsPort { get; set; } = 50051;
    /// <summary>
    /// Follow your cockpit radios (frequency, volume, selected radio, the aircraft's own mic switch) through the
    /// larpSync copy of SRS's export script. When DCS isn't sending them, the frequencies below are used.
    /// </summary>
    public bool UseCockpitRadios { get; set; } = true;
    /// <summary>Starting frequencies of radios 1-6 in MHz (30-512).</summary>
    public double[] FrequenciesMHz { get; set; } = { 60, 61, 62, 63, 64, 65 };
    /// <summary>Play radio beeps: keying, unkeying, and someone starting and stopping on your radios.</summary>
    public bool Beeps { get; set; } = true;
}

/// <summary>One of the pilot's six radios.</summary>
/// <param name="Ready">The Arma server has handed out this radio (ACRE gives it a real radio id).</param>
/// <param name="Volume">0..1.</param>
/// <param name="Ear">-1 left, 0 both, 1 right.</param>
/// <param name="Receiving">Someone is talking on it right now.</param>
/// <param name="Signal">0..1 strength of what's coming in (0 when nothing is).</param>
/// <param name="Name">The cockpit radio it follows (e.g. "AN/ARC-164"), "" when tuned by hand.</param>
/// <param name="Usable">False when the cockpit radio is off, missing, or outside ACRE's 30-512 MHz (HF, SATCOM...).</param>
/// <param name="Speaker">Who's talking on it right now ("" if nobody).</param>
public sealed record AcreRadio(int Number, bool Ready, double FrequencyMHz, double Volume, int Ear,
    bool Receiving, double Signal, string Name, bool Usable, string Speaker);

/// <summary>A snapshot of <see cref="AcreConnector"/>'s state, sent with every change.</summary>
/// <param name="Dcs">Connected when the Arma server found your aircraft (from the DCS sync).</param>
/// <param name="Transmitting">0 = not transmitting, else the radio number.</param>
/// <param name="Speakers">Names of the people you can hear right now.</param>
/// <param name="Cockpit">True while the radios follow your cockpit (DCS is sending them).</param>
/// <param name="Selected">The radio your cockpit has selected (1-6, 0 if unknown).</param>
public sealed record AcreStatus(
    LinkState Arma, LinkState TeamSpeak, LinkState Dcs, string Detail,
    string PilotName, string Aircraft, IReadOnlyList<AcreRadio> Radios,
    int Transmitting, IReadOnlyList<string> Speakers, bool Cockpit, int Selected);

/// <summary>
/// The DCS pilot's radio link into ACRE2 through TeamSpeak. It plays the part Arma normally plays for the ACRE
/// TeamSpeak plugin on this PC, and the Arma server gives the pilot a hidden stand-in carrying six PRC-117F
/// radios that follows the pilot's DCS aircraft. Needs TeamSpeak with the ACRE2 plugin, in the same TeamSpeak
/// channel as the Arma players, and Arma NOT running on this PC. Keeps reconnecting until <see cref="StopAsync"/>.
/// Events come on a background thread: use Dispatcher.Invoke in WPF.
/// </summary>
public sealed class AcreConnector : IAsyncDisposable
{
    private readonly AcreSettings _s;
    private readonly ArmaLink _arma = new();
    private readonly AcrePipe _ts = new();
    private CancellationTokenSource? _cts;
    private Task? _task;
    private readonly object _lock = new();

    // what the Arma server told us
    private string _proxyNetId = "";
    /// <summary>How many radios a pilot has.</summary>
    public const int RadioCount = 6;
    private readonly string[] _radioIds = Enumerable.Repeat("", RadioCount).ToArray();
    private bool _found;
    private string _aircraft = "";
    private string _problem = "";
    private string _pilot = "";
    private string[] _channel = { "", "", "" };
    private string _channelSent = "";

    // the pilot's radios
    private readonly double[] _freq = new double[RadioCount];
    private readonly double[] _volume = Enumerable.Repeat(1.0, RadioCount).ToArray();
    private readonly int[] _ear = new int[RadioCount];
    private int _transmitting;

    // cockpit radios (SRS export)
    private readonly CockpitRadios _cockpit = new();
    private bool _cockpitActive;
    private int _selected;
    private bool _cockpitTx;
    private readonly double[] _cockpitVolume = Enumerable.Repeat(1.0, RadioCount).ToArray();
    private readonly bool[] _usable = Enumerable.Repeat(true, RadioCount).ToArray();
    private readonly string[] _names = Enumerable.Repeat("", RadioCount).ToArray();
    private string _unitId = "";
    private string _grpcUnitId = "";
    private int _lastFlares = -1, _lastChaff = -1;
    private DateTime _nextGrpc = DateTime.MinValue;

    // TeamSpeak
    private int _myTsId = -1;
    private readonly ConcurrentDictionary<int, string> _tsClients = new();   // TS id -> netId (other ACRE players)
    private readonly ConcurrentDictionary<int, Speaker> _speakers = new();
    private readonly Dictionary<int, bool> _muted = new();
    private readonly HashSet<int> _receivingBefore = new();   // radios (0-5) that had someone on them last time

    private sealed class Speaker
    {
        public string NetId = "", RadioId = "", Name = "";
        public int Type;
        public DateTime LastAsk = DateTime.MinValue;
        public (int Radio, double Q)[] Heard = Array.Empty<(int, double)>();
    }

    private LinkState _armaState = LinkState.Off, _tsState = LinkState.Off;
    private string _armaDetail = "", _tsDetail = "";
    private AcreStatus? _last;

    /// <summary>Raised whenever anything in <see cref="Status"/> changes.</summary>
    public event Action<AcreStatus>? StatusChanged;
    /// <summary>A human-readable log line (already timestamped).</summary>
    public event Action<string>? Log;

    public AcreStatus Status => _last ?? BuildStatus();
    public bool Running => _task is { IsCompleted: false };

    public AcreConnector(AcreSettings settings)
    {
        _s = settings;
        for (int i = 0; i < RadioCount; i++)
            _freq[i] = i < settings.FrequenciesMHz.Length ? Math.Clamp(settings.FrequenciesMHz[i], 30, 512) : 60 + i;
        _arma.LineReceived += OnArmaLine;
        _arma.Disconnected += e => { if (Running) Say("Lost the Arma server" + (e != null ? $": {e.Message}" : "")); };
        _ts.Message += OnTsMessage;
        _cockpit.Updated += OnCockpit;
        _ts.Disconnected += _ => { };
    }

    // ------------------------------------------------------------------ public controls

    /// <summary>Starts connecting (returns straight away). Reconnects by itself every few seconds.</summary>
    public Task StartAsync()
    {
        if (Running) return Task.CompletedTask;
        _cts = new CancellationTokenSource();
        if (_s.UseCockpitRadios && !_cockpit.Start())
            Say($"Couldn't listen for cockpit radios on port {CockpitRadios.Port} (is another larpSync running?)");
        _task = Task.Run(() => RunAsync(_cts.Token));
        return Task.CompletedTask;
    }

    /// <summary>Stops transmitting, disconnects from TeamSpeak and Arma (Arma removes the stand-in).</summary>
    public async Task StopAsync()
    {
        // never throws: this runs from Disconnect and window closing, where an exception takes the whole app down
        try { StopTransmit(); } catch { }
        _cts?.Cancel();
        if (_task != null) { try { await _task; } catch { } }
        _task = null;
        try { _ts.Close(); } catch { }
        try { _cockpit.Dispose(); } catch { }
        try { await _arma.DisconnectAsync(); } catch { }
        _armaState = _tsState = LinkState.Off;
        try { Publish(); } catch { }
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    /// <summary>
    /// Changes the pilot name while connected ("" = read it from DCS again). The Arma server picks it up within a few
    /// seconds and renames the jet.
    /// </summary>
    public void SetPilotName(string name)
    {
        _s.PilotName = (name ?? "").Trim();
        if (_s.PilotName != "" && _s.PilotName != _pilot)
        {
            _pilot = _s.PilotName;
            Say($"Pilot name is now {_pilot}");
            if (_arma.Connected) TrySend("acre_join", _pilot, _unitId);
            Publish();
        }
    }

    /// <summary>Tunes radio 1-6 (MHz, 30-512). Ignored while the radios follow the cockpit.</summary>
    public void SetFrequency(int radio, double mhz)
    {
        int i = Index(radio);
        if (_cockpitActive) return;           // the cockpit is tuning the radios
        _freq[i] = Math.Clamp(mhz, 30, 512);
        if (_arma.Connected) TrySend("acre_freq", i + 1, _freq[i]);
        Publish();
    }

    /// <summary>Volume of radio 1-6, 0..1.</summary>
    public void SetVolume(int radio, double volume) { _volume[Index(radio)] = Math.Clamp(volume, 0, 1); Publish(); }

    /// <summary>Which ear radio 1-6 plays in: -1 left, 0 both, 1 right.</summary>
    public void SetEar(int radio, int ear) { _ear[Index(radio)] = Math.Sign(ear); Publish(); }

    /// <summary>
    /// Push-to-talk down on radio 1-6. Returns false (and does nothing) if that radio isn't ready yet or
    /// TeamSpeak isn't connected.
    /// </summary>
    public bool StartTransmit(int radio)
    {
        int i = Index(radio);
        if (!_ts.Connected || _radioIds[i] == "" || _proxyNetId == "" || !_usable[i]) return false;
        if (_transmitting == radio) return true;
        _ts.Send("startRadioSpeaking", _radioIds[i]);
        if (_transmitting == 0 && _s.Beeps) RadioBeeps.Play(_ts, RadioBeeps.Kind.TxStart, _ear[i], RadioVolume(i));
        _transmitting = radio;
        Publish();
        return true;
    }

    /// <summary>Push-to-talk released.</summary>
    public void StopTransmit()
    {
        if (_transmitting == 0) return;
        int i = Index(_transmitting);
        _transmitting = 0;
        if (_ts.Connected) _ts.Send("stopRadioSpeaking");
        if (_s.Beeps) RadioBeeps.Play(_ts, RadioBeeps.Kind.TxEnd, _ear[i], RadioVolume(i));
        Publish();
    }

    private static int Index(int radio) => Math.Clamp(radio, 1, RadioCount) - 1;

    // a radio's volume as the pilot hears it: larpSync's slider times the cockpit's own knob
    private double RadioVolume(int i) => _volume[i] * (_cockpitActive ? _cockpitVolume[i] : 1);

    // ------------------------------------------------------------------ main loop

    private async Task RunAsync(CancellationToken ct)
    {
        DateTime nextJoin = DateTime.MinValue, nextPing = DateTime.MinValue, nextId = DateTime.MinValue,
                 nextMute = DateTime.MinValue, nextTry = DateTime.MinValue;
        while (!ct.IsCancellationRequested)
        {
            var now = DateTime.UtcNow;
            if (!_arma.Connected && _armaState == LinkState.Connected)
            {
                _armaState = LinkState.Error;
                _armaDetail = "Lost the Arma server, reconnecting";
                lock (_lock) { _proxyNetId = ""; Array.Fill(_radioIds, ""); _found = false; }
                StopTransmit();
            }
            if (!_ts.Connected && _tsState == LinkState.Connected)
            {
                _tsState = LinkState.Error;
                _tsDetail = "Lost the ACRE plugin (TeamSpeak closed?), reconnecting";
                _speakers.Clear();
                Say(_tsDetail);
            }
            if (now >= nextTry)
            {
                nextTry = now.AddSeconds(4);
                if (!_arma.Connected) await ConnectArmaAsync(ct);
                if (!_ts.Connected) ConnectTs();
            }

            if (_arma.Connected && now >= nextJoin)
            {
                nextJoin = now.AddSeconds(3);
                var hook = HookStatus.Read(_s.DcsSavedGames);
                if (hook is { IsCurrent: true })
                {
                    // in singleplayer the hook's name is the DCS profile name, not the aircraft's callsign: let DCS-gRPC answer
                    if (_s.PilotName.Trim() == "" && hook.UnitId != "" && hook.Name != "" && hook.Name != _pilot) { Say($"Pilot name is now {hook.Name}"); _pilot = hook.Name; }
                    _unitId = hook.UnitId;
                }
                else _unitId = "";
                // singleplayer has no multiplayer slot, so the hook can't say which unit we're in: ask DCS itself
                if (_unitId == "" && now >= _nextGrpc)
                {
                    _nextGrpc = now.AddSeconds(10);
                    var (gid, gname) = await PlayerFromDcsAsync(ct);
                    _grpcUnitId = gid;
                    if (_s.PilotName.Trim() == "" && gname != "" && gname != _pilot) { Say($"Pilot name is now {gname} (from DCS)"); _pilot = gname; }
                }
                if (_unitId == "") _unitId = _grpcUnitId;
                if (_cockpitActive && _cockpit.Latest is { IsCurrent: false }) { CockpitStopped(); Say("Cockpit radios stopped (out of the aircraft?)"); }
                TrySend("acre_join", _pilot, _unitId);
            }
            if (_ts.Connected)
            {
                if (now >= nextPing) { nextPing = now.AddSeconds(1.5); _ts.Send("ping"); }
                if (_proxyNetId != "" && now >= nextId) { nextId = now.AddSeconds(3); _ts.Send("getClientID", _proxyNetId, "larpsync"); }
                var channel = string.Join(",", _channel);
                if (_channel[2] != "" && channel != _channelSent)
                {
                    // the same message Arma's ACRE sends: the plugin moves us into the Arma players' channel
                    // (and back to where we were when we disconnect)
                    _channelSent = channel;
                    _ts.Send("setTs3ChannelDetails", _channel[0], _channel[1], _channel[2]);
                    Say("Asked TeamSpeak to move into the Arma server's channel");
                }
                UpdateSpeakers(now, now >= nextMute);
                if (now >= nextMute) nextMute = now.AddSeconds(5);
            }
            else if (_transmitting != 0) _transmitting = 0;

            Publish();
            try { await Task.Delay(100, ct); } catch (OperationCanceledException) { }
        }
    }

    private async Task ConnectArmaAsync(CancellationToken ct)
    {
        try
        {
            _pilot = _s.PilotName.Trim();
            if (_pilot == "")
            {
                var hook = HookStatus.Read(_s.DcsSavedGames);
                if (hook is { IsCurrent: true }) { _pilot = hook.Name; _unitId = hook.UnitId; }
            }
            if (_pilot == "" || _unitId == "")
            {
                var (gid, gname) = await PlayerFromDcsAsync(ct);
                if (gid != "") { _grpcUnitId = gid; _unitId = gid; }
                if (gname != "" && _s.PilotName.Trim() == "") _pilot = gname;
            }
            if (_pilot == "") _pilot = await PilotNameFromDcsAsync(ct);
            if (_pilot == "")
            {
                _armaState = LinkState.Error;
                _armaDetail = "Waiting for your DCS name: get into a DCS mission (needs the larpSync DCS hook), or type it in";
                return;
            }
            _armaState = LinkState.Connecting;
            _armaDetail = $"Connecting to {_s.ArmaHost}:{_s.ArmaPort}";
            Publish();
            lock (_lock) { _proxyNetId = ""; Array.Fill(_radioIds, ""); _found = false; }
            await _arma.ConnectAsync(_s.ArmaHost, _s.ArmaPort, _s.ArmaKey, "acre", _pilot, ct);
            _arma.Send("acre_join", _pilot, _unitId);
            for (int i = 0; i < RadioCount; i++) _arma.Send("acre_freq", i + 1, _freq[i]);
            _armaState = LinkState.Connected;
            _armaDetail = "Waiting for the server to hand out radios";
            Say($"Connected to the Arma server as {_pilot}");
        }
        catch (AuthenticationException) { _armaState = LinkState.Error; _armaDetail = "Wrong Arma password"; Say(_armaDetail); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e)
        {
            _armaState = LinkState.Error;
            _armaDetail = $"No larpSync on {_s.ArmaHost}:{_s.ArmaPort} ({e.Message})";
        }
    }

    /// <summary>The DCS unit id and callsign of the player's aircraft, asked over DCS-gRPC ("" when it can't tell).</summary>
    private async Task<(string Id, string Name)> PlayerFromDcsAsync(CancellationToken ct)
    {
        try
        {
            using var dcs = new DcsLink();
            await dcs.ConnectAsync(_s.DcsHost, _s.DcsPort, ct);
            var json = await dcs.EvalAsync(
                "local u = world.getPlayer() if not u then return '' end return tostring(u:getID()) .. '|' .. (u:getPlayerName() or '')", ct);
            var text = JsonSerializer.Deserialize<string>(json) ?? "";
            int bar = text.IndexOf('|');
            if (bar < 1) return ("", "");
            return (text[..bar], text[(bar + 1)..]);
        }
        catch { return ("", ""); }
    }

    private async Task<string> PilotNameFromDcsAsync(CancellationToken ct)
    {
        try
        {
            using var dcs = new DcsLink();
            await dcs.ConnectAsync(_s.DcsHost, _s.DcsPort, ct);
            var json = await dcs.EvalAsync("local u = world.getPlayer() return u and u:getPlayerName() or ''", ct);
            var name = JsonSerializer.Deserialize<string>(json) ?? "";
            if (name != "") Say($"Read pilot name from DCS: {name}");
            return name;
        }
        catch { return ""; }
    }

    private void ConnectTs()
    {
        try
        {
            _ts.Connect();
            _tsState = LinkState.Connected;
            _tsDetail = "ACRE plugin connected";
            _myTsId = -1;
            _tsClients.Clear();
            _speakers.Clear();
            _channelSent = "";
            lock (_muted) _muted.Clear();
            _ts.Send("setSoundSystemMasterOverride", 0);
            _receivingBefore.Clear();
            RadioBeeps.Load(_ts);                    // ACRE's radio beeps, handed to the plugin like Arma does
            _ts.Send("updateSelf", 0, 0, 0, 0, 1, 0, 0);
            Say("Connected to the ACRE TeamSpeak plugin");
        }
        catch (TimeoutException)
        {
            _tsState = LinkState.Error;
            _tsDetail = "No ACRE plugin: start TeamSpeak 3 with ACRE2 (and close Arma on this PC)";
        }
        catch (Exception e)
        {
            _tsState = LinkState.Error;
            _tsDetail = $"ACRE plugin: {e.Message}";
        }
    }

    private void TrySend(params object?[] values)
    {
        try { _arma.Send(values); } catch { }
    }

    // ------------------------------------------------------------------ cockpit radios (SRS export)

    private void OnCockpit(CockpitInfo c)
    {
        if (!_s.UseCockpitRadios) return;
        if (!c.IsCurrent) { CockpitStopped(); return; }
        if (!_cockpitActive) Say($"Following your cockpit radios ({c.Aircraft})");
        _cockpitActive = true;
        _selected = c.Selected;
        for (int i = 0; i < RadioCount; i++)
        {
            var r = i + 1 < c.Radios.Count ? c.Radios[i + 1] : null;   // SRS radio 0 is the intercom
            _names[i] = r == null || r.Off ? "" : r.Name;
            _usable[i] = r is { UsableInAcre: true };
            _cockpitVolume[i] = r?.Volume ?? 1;
            if (r is { UsableInAcre: true } && Math.Abs(r.FrequencyMHz - _freq[i]) > 0.0005)
            {
                _freq[i] = r.FrequencyMHz;
                if (_arma.Connected) TrySend("acre_freq", i + 1, _freq[i]);
            }
        }
        // countermeasures: when the count drops, the Arma copy of the jet drops them too
        if (c.Flares >= 0 && c.Chaff >= 0)
        {
            int flares = _lastFlares > c.Flares ? _lastFlares - c.Flares : 0;
            int chaff = _lastChaff > c.Chaff ? _lastChaff - c.Chaff : 0;
            if ((flares > 0 || chaff > 0) && _arma.Connected) TrySend("acre_cm", flares, chaff);
            _lastFlares = c.Flares;
            _lastChaff = c.Chaff;
        }

        // the aircraft's own mic switch transmits on the selected radio
        if (c.CockpitPtt)
        {
            if (c.Ptt && !_cockpitTx) _cockpitTx = StartTransmit(c.Selected);
            else if (!c.Ptt && _cockpitTx) { _cockpitTx = false; StopTransmit(); }
        }
        if (_usable[Index(Math.Max(_transmitting, 1))] == false && _transmitting != 0) StopTransmit();
        Publish();
    }

    // back to hand-tuned radios
    private void CockpitStopped()
    {
        _cockpitActive = false;
        _selected = 0;
        Array.Fill(_usable, true);
        Array.Fill(_names, "");
        if (_cockpitTx) { _cockpitTx = false; StopTransmit(); }
    }

    // ------------------------------------------------------------------ Arma server messages

    private void OnArmaLine(object?[] a)
    {
        if (a.Length < 2 || a[1] is not double app || (int)app != _arma.AppId) return;
        switch (a[0] as string)
        {
            case "acre_proxy" when a.Length >= 8:
                lock (_lock)
                {
                    _proxyNetId = a[2] as string ?? "";
                    if (a[3] is object?[] r)
                        for (int i = 0; i < RadioCount && i < r.Length; i++)
                        {
                            var id = r[i] as string ?? "";
                            if (id != "" && _radioIds[i] == "") Say($"Radio {i + 1} ready ({id})");
                            _radioIds[i] = id;
                        }
                    bool found = a[4] is true;
                    if (found != _found) Say(found ? $"Arma found your aircraft ({a[5]})" : "Arma lost your aircraft");
                    _found = found;
                    _aircraft = a[5] as string ?? "";
                    _problem = a[7] as string ?? "";
                    if (a.Length > 8 && a[8] is object?[] ch && ch.Length >= 3)
                        _channel = new[] { ch[0] as string ?? "", ch[1] as string ?? "", ch[2] as string ?? "" };
                    _armaDetail = _problem != "" ? _problem
                        : _radioIds[0] == "" ? "Waiting for the server to hand out radios" : "Radios ready";
                }
                break;
            case "acre_rxr" when a.Length >= 4:
                var tx = a[2] as string ?? "";
                var heard = (a[3] as object?[] ?? Array.Empty<object?>())
                    .OfType<object?[]>()
                    .Where(x => x.Length >= 2 && x[0] is double && x[1] is double)
                    .Select(x => ((int)(double)x[0]!, (double)x[1]!))
                    .ToArray();
                var name = a.Length > 4 ? a[4] as string ?? "" : "";
                foreach (var s in _speakers.Values)
                    if (string.Equals(s.RadioId, tx, StringComparison.OrdinalIgnoreCase))
                    {
                        s.Heard = heard;
                        if (name != "") s.Name = name;
                    }
                break;
        }
    }

    // ------------------------------------------------------------------ TeamSpeak plugin messages

    private void OnTsMessage(string name, string[] p)
    {
        switch (name)
        {
            case "handleGetClientID" when p.Length >= 2 && int.TryParse(p[0], out var id):
                if (p[1] == _proxyNetId && _proxyNetId != "") _myTsId = id;
                else _tsClients[id] = p[1];
                break;
            case "remoteStartSpeaking" when p.Length >= 4 && int.TryParse(p[0], out var sid):
                // tsId, language, netId, type (0 direct, 1 radio...), radioId
                if (sid == _myTsId) break;
                _tsClients[sid] = p[2];
                _speakers[sid] = new Speaker
                {
                    NetId = p[2],
                    Type = int.TryParse(p[3], out var t) ? t : 0,
                    RadioId = p.Length > 4 ? p[4].ToLowerInvariant() : "",
                };
                break;
            case "remoteStopSpeaking" when p.Length >= 1 && int.TryParse(p[0], out var stopId):
                _speakers.TryRemove(stopId, out _);
                break;
        }
    }

    /// <summary>
    /// Every 100 ms: asks the Arma server which of our radios hear each radio speaker, tells the plugin how to
    /// play them (radio effect, volume, ear) and keeps everyone else muted, like ACRE in Arma does.
    /// </summary>
    private void UpdateSpeakers(DateTime now, bool fullMuteList)
    {
        var audible = new HashSet<int>();
        foreach (var (tsId, s) in _speakers)
        {
            if (s.Type == 1 && s.RadioId != "" && _arma.Connected && (now - s.LastAsk).TotalMilliseconds > 400)
            {
                s.LastAsk = now;
                TrySend("acre_rx", s.RadioId, s.NetId);
            }
            var heard = s.Heard.Where(h => _usable[Index(h.Radio)]).ToArray();
            if (s.Type == 1 && heard.Length > 0)
            {
                audible.Add(tsId);
                var args = new List<object> { "r", tsId, 0, heard.Length };
                foreach (var (radio, q) in heard)
                {
                    int i = Index(radio);
                    double vol = _volume[i] * (_cockpitActive ? _cockpitVolume[i] : 1);
                    args.AddRange(new object[] { vol, q, 0, 0, (double)_ear[i], 0.0, 0.0 });
                }
                _ts.Send("updateSpeakingData", args.ToArray());
            }
            else
            {
                _ts.Send("updateSpeakingData", "m", tsId, 0);
            }
        }

        // ACRE's clicks, per radio: someone came up on it, or went off it (not while you're talking on it yourself)
        var receiving = new HashSet<int>();
        foreach (var (tsId, sp) in _speakers)
            if (audible.Contains(tsId))
                foreach (var (radio, _) in sp.Heard) receiving.Add(Index(radio));
        if (_s.Beeps)
        {
            foreach (int r in receiving)
                if (!_receivingBefore.Contains(r)) RadioBeeps.Play(_ts, RadioBeeps.Kind.RxStart, _ear[r], RadioVolume(r));
            foreach (int r in _receivingBefore)
            {
                bool talkingOnIt = _transmitting != 0 && Index(_transmitting) == r;
                if (!receiving.Contains(r) && !talkingOnIt)
                    RadioBeeps.Play(_ts, RadioBeeps.Kind.RxEnd, _ear[r], RadioVolume(r));
            }
        }
        _receivingBefore.Clear();
        _receivingBefore.UnionWith(receiving);

        // mute every other ACRE player in the channel (you're in a jet, not next to them)
        var changes = new List<object>();
        lock (_muted)
        {
            foreach (var id in _tsClients.Keys)
            {
                if (id == _myTsId) continue;
                bool mute = !audible.Contains(id);
                if (fullMuteList || !_muted.TryGetValue(id, out var was) || was != mute)
                {
                    _muted[id] = mute;
                    changes.Add(id);
                    changes.Add(mute ? 1 : 0);
                }
            }
        }
        if (changes.Count > 0) _ts.Send("setMuted", changes.ToArray());
    }

    // ------------------------------------------------------------------ status

    private AcreStatus BuildStatus()
    {
        lock (_lock)
        {
            var radios = new AcreRadio[RadioCount];
            for (int i = 0; i < RadioCount; i++)
            {
                double best = 0;
                string who = "";
                if (_usable[i])
                    foreach (var sp in _speakers.Values)
                        foreach (var (r, q) in sp.Heard)
                            if (Index(r) == i && q > best) { best = q; who = sp.Name == "" ? "someone" : sp.Name; }
                radios[i] = new AcreRadio(i + 1, _radioIds[i] != "", _freq[i], _volume[i], _ear[i], best > 0, best,
                    _cockpitActive ? _names[i] : "", _usable[i] || !_cockpitActive, who);
            }
            var speakers = radios.Where(r => r.Speaker != "").Select(r => r.Speaker).Distinct().ToList();
            var dcs = _armaState != LinkState.Connected ? LinkState.Off : _found ? LinkState.Connected : LinkState.Error;
            string detail = _tsState != LinkState.Connected ? _tsDetail
                : _armaState != LinkState.Connected ? _armaDetail
                : _armaDetail;
            return new AcreStatus(_armaState, _tsState, dcs, detail, _pilot, _aircraft, radios, _transmitting, speakers,
                _cockpitActive, _cockpitActive ? _selected : 0);
        }
    }

    private void Publish()
    {
        var s = BuildStatus();
        if (_last != null && Same(_last, s)) return;
        _last = s;
        StatusChanged?.Invoke(s);
    }

    private static bool Same(AcreStatus a, AcreStatus b) =>
        a with { Speakers = Array.Empty<string>(), Radios = Array.Empty<AcreRadio>() }
            == b with { Speakers = Array.Empty<string>(), Radios = Array.Empty<AcreRadio>() }
        && a.Speakers.SequenceEqual(b.Speakers) && a.Radios.SequenceEqual(b.Radios);

    private void Say(string line) => Log?.Invoke($"[{DateTime.Now:HH:mm:ss}] Radio: {line}");
}
