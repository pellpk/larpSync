using System.Collections.Concurrent;
using System.Security.Authentication;
using System.Text.Json;
using larpSync.Core.Acre;
using larpSync.Core.Arma;
using larpSync.Core.Dcs;

namespace larpSync.Core;

public sealed class AcreSettings
{
    public string ArmaHost { get; set; } = "127.0.0.1";
    public int ArmaPort { get; set; } = 50150;
    public string ArmaKey { get; set; } = "";
    // if its empty we read it from dcs
    public string PilotName { get; set; } = "";
    // if its null we find it ourselves
    public string? DcsSavedGames { get; set; }
    // grab the pilot name from here if the hook isnt running
    public string DcsHost { get; set; } = "127.0.0.1";
    public int DcsPort { get; set; } = 50051;
    // copy the cockpit radios
    public bool UseCockpitRadios { get; set; } = true;
    // radios 1 to 6 (30 to 512 MHz)
    public double[] FrequenciesMHz { get; set; } = { 60, 61, 62, 63, 64, 65 };
    public bool Beeps { get; set; } = true;
}

// volume and signal go from 0 to 1, ear is -1 left, 0 both, 1 right
public sealed record AcreRadio(int Number, bool Ready, double FrequencyMHz, double Volume, int Ear,
    bool Receiving, double Signal, string Name, bool Usable, string Speaker);

// selected and transmitting are radio numbers, 0 is none
public sealed record AcreStatus(
    LinkState Arma, LinkState TeamSpeak, LinkState Dcs, string Detail,
    string PilotName, string Aircraft, IReadOnlyList<AcreRadio> Radios,
    int Transmitting, IReadOnlyList<string> Speakers, bool Cockpit, int Selected);

// pretends to be arma so the acre teamspeak plugin works without it (so you cant have arma open on the same pc)
public sealed class AcreConnector : IAsyncDisposable
{
    private readonly AcreSettings _s;
    private readonly ArmaLink _arma = new();
    private readonly AcrePipe _ts = new();
    private CancellationTokenSource? _cts;
    private Task? _task;
    private Task? _pingTask;
    private readonly object _lock = new();

    // what the arma server told us
    private string _proxyNetId = "";
    public const int RadioCount = 6;
    private readonly string[] _radioIds = Enumerable.Repeat("", RadioCount).ToArray();
    private bool _found;
    private string _aircraft = "";
    private string _problem = "";
    private string _pilot = "";
    private string[] _channel = { "", "", "" };
    private string _channelSent = "";

    private readonly double[] _freq = new double[RadioCount];
    private readonly double[] _volume = Enumerable.Repeat(1.0, RadioCount).ToArray();
    private readonly int[] _ear = new int[RadioCount];
    private int _transmitting;

    // cockpit radios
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

    // teamspeak
    private int _myTsId = -1;
    private readonly ConcurrentDictionary<int, string> _tsClients = new(); // teamspeak id to acre id
    private readonly ConcurrentDictionary<int, Speaker> _speakers = new();
    private readonly Dictionary<int, bool> _muted = new();
    private readonly HashSet<int> _receivingBefore = new(); // radios someone was talking on last time

    private sealed class Speaker
    {
        public string NetId = "", RadioId = "", Name = "";
        public int Type;
        public DateTime LastAsk = DateTime.MinValue;
        public (int Radio, double Q)[] Heard = Array.Empty<(int, double)>();
    }

    // when to do each thing next
    private DateTime _nextTry, _nextJoin, _nextId, _nextMute;

    private LinkState _armaState = LinkState.Off, _tsState = LinkState.Off;
    private string _armaDetail = "", _tsDetail = "";
    private AcreStatus? _last;

    public event Action<AcreStatus>? StatusChanged;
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

    // stuff the app calls

    // connect, and keep reconnecting if it drops
    public Task StartAsync()
    {
        if (Running) return Task.CompletedTask;
        _cts = new CancellationTokenSource();
        if (_s.UseCockpitRadios && !_cockpit.Start())
            Say($"Couldn't listen for cockpit radios on port {CockpitRadios.Port} (is another larpSync running?)");
        _task = Task.Run(() => RunAsync(_cts.Token));
        _pingTask = Task.Run(() => PingLoop(_cts.Token));
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        // if this throws, the app crashes when you disconnect
        try { StopTransmit(); } catch { }
        _cts?.Cancel();
        if (_task != null) { try { await _task; } catch { } }
        if (_pingTask != null) { try { await _pingTask; } catch { } }
        _task = null;
        _pingTask = null;
        try { _ts.Close(); } catch { }
        try { _cockpit.Dispose(); } catch { }
        try { await _arma.DisconnectAsync(); } catch { }
        _armaState = _tsState = LinkState.Off;
        try { Publish(); } catch { }
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    // leave empty to use the dcs name again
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

    public void SetFrequency(int radio, double mhz)
    {
        int i = Index(radio);
        if (_cockpitActive) return;
        _freq[i] = Math.Clamp(mhz, 30, 512);
        if (_arma.Connected) TrySend("acre_freq", i + 1, _freq[i]);
        Publish();
    }

    // 0 to 1
    public void SetVolume(int radio, double volume)
    {
        _volume[Index(radio)] = Math.Clamp(volume, 0, 1);
        Publish();
    }

    // -1 left, 0 both, 1 right
    public void SetEar(int radio, int ear)
    {
        _ear[Index(radio)] = Math.Sign(ear);
        Publish();
    }

    // returns false if the radio isnt ready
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

    // app slider times the cockpit knob
    private double RadioVolume(int i) => _volume[i] * (_cockpitActive ? _cockpitVolume[i] : 1);

    // main loop
    private async Task RunAsync(CancellationToken ct)
    {
        _nextTry = DateTime.MinValue;
        _nextJoin = DateTime.MinValue;
        _nextId = DateTime.MinValue;
        _nextMute = DateTime.MinValue;
        while (!ct.IsCancellationRequested)
        {
            DateTime now = DateTime.UtcNow;
            CheckConnections();
            await ReconnectAsync(now, ct);
            await SendPilotAsync(now, ct);
            UpdateTeamSpeak(now);
            Publish();
            try { await Task.Delay(100, ct); } catch (OperationCanceledException) { }
        }
    }

    // keeps the acre plugin awake, has its own loop so it doesnt get stuck waiting for arma
    private async Task PingLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (_ts.Connected) _ts.Send("ping");
            try { await Task.Delay(1500, ct); } catch (OperationCanceledException) { }
        }
    }

    // did arma or teamspeak drop?
    private void CheckConnections()
    {
        if (!_arma.Connected && _armaState == LinkState.Connected)
        {
            _armaState = LinkState.Error;
            _armaDetail = "Lost the Arma server, reconnecting";
            lock (_lock)
            {
                _proxyNetId = "";
                Array.Fill(_radioIds, "");
                _found = false;
            }
            StopTransmit();
        }
        if (!_ts.Connected && _tsState == LinkState.Connected)
        {
            _tsState = LinkState.Error;
            _tsDetail = "Lost the ACRE plugin (TeamSpeak closed?), reconnecting";
            _speakers.Clear();
            Say(_tsDetail);
        }
    }

    // try again every 4 seconds
    private async Task ReconnectAsync(DateTime now, CancellationToken ct)
    {
        if (now < _nextTry) return;
        _nextTry = now.AddSeconds(4);
        if (!_arma.Connected) await ConnectArmaAsync(ct);
        if (!_ts.Connected) ConnectTs();
    }

    // tell arma who we are and what we're flying, every 3 seconds
    private async Task SendPilotAsync(DateTime now, CancellationToken ct)
    {
        if (!_arma.Connected || now < _nextJoin) return;
        _nextJoin = now.AddSeconds(3);
        await UpdatePilotAsync(now, ct);
        if (_cockpitActive && _cockpit.Latest is { IsCurrent: false })
        {
            CockpitStopped();
            Say("Cockpit radios stopped (out of the aircraft?)");
        }
        TrySend("acre_join", _pilot, _unitId);
    }

    // grab our name and unit id from the hook, or from dcs if the hook doesnt know
    private async Task UpdatePilotAsync(DateTime now, CancellationToken ct)
    {
        HookStatus? hook = HookStatus.Read(_s.DcsSavedGames);
        if (hook is { IsCurrent: true })
        {
            // in singleplayer the hook gives the wrong name, so get it from grpc
            if (_s.PilotName.Trim() == "" && hook.UnitId != "" && hook.Name != "" && hook.Name != _pilot)
            {
                Say($"Pilot name is now {hook.Name}");
                _pilot = hook.Name;
            }
            _unitId = hook.UnitId;
        }
        else _unitId = "";

        // no slots in singleplayer, so ask dcs what we're flying
        if (_unitId == "" && now >= _nextGrpc)
        {
            _nextGrpc = now.AddSeconds(10);
            (string gid, string gname) = await PlayerFromDcsAsync(ct);
            _grpcUnitId = gid;
            if (_s.PilotName.Trim() == "" && gname != "" && gname != _pilot)
            {
                Say($"Pilot name is now {gname} (from DCS)");
                _pilot = gname;
            }
        }
        if (_unitId == "") _unitId = _grpcUnitId;
    }

    // everything we send to the acre plugin
    private void UpdateTeamSpeak(DateTime now)
    {
        if (!_ts.Connected)
        {
            _transmitting = 0;
            return;
        }
        if (_proxyNetId != "" && now >= _nextId)
        {
            _nextId = now.AddSeconds(3);
            _ts.Send("getClientID", _proxyNetId, "larpsync");
        }
        JoinChannel();
        UpdateSpeakers(now, now >= _nextMute);
        if (now >= _nextMute) _nextMute = now.AddSeconds(5);
    }

    // move us into the arma players' channel (it moves us back when we disconnect)
    private void JoinChannel()
    {
        string channel = string.Join(",", _channel);
        if (_channel[2] == "" || channel == _channelSent) return;
        _channelSent = channel;
        _ts.Send("setTs3ChannelDetails", _channel[0], _channel[1], _channel[2]);
        Say("Asked TeamSpeak to move into the Arma server's channel");
    }

    private async Task ConnectArmaAsync(CancellationToken ct)
    {
        try
        {
            _pilot = _s.PilotName.Trim();
            if (_pilot == "")
            {
                HookStatus? hook = HookStatus.Read(_s.DcsSavedGames);
                if (hook is { IsCurrent: true })
                {
                    _pilot = hook.Name;
                    _unitId = hook.UnitId;
                }
            }
            if (_pilot == "" || _unitId == "")
            {
                (string gid, string gname) = await PlayerFromDcsAsync(ct);
                if (gid != "")
                {
                    _grpcUnitId = gid;
                    _unitId = gid;
                }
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
            lock (_lock)
            {
                _proxyNetId = "";
                Array.Fill(_radioIds, "");
                _found = false;
            }
            await _arma.ConnectAsync(_s.ArmaHost, _s.ArmaPort, _s.ArmaKey, "acre", _pilot, ct);
            _arma.Send("acre_join", _pilot, _unitId);
            for (int i = 0; i < RadioCount; i++) _arma.Send("acre_freq", i + 1, _freq[i]);
            _armaState = LinkState.Connected;
            _armaDetail = "Waiting for the server to hand out radios";
            Say($"Connected to the Arma server as {_pilot}");
        }
        catch (AuthenticationException)
        {
            _armaState = LinkState.Error;
            _armaDetail = "Wrong Arma password";
            Say(_armaDetail);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e)
        {
            _armaState = LinkState.Error;
            _armaDetail = $"No larpSync on {_s.ArmaHost}:{_s.ArmaPort} ({e.Message})";
        }
    }

    // grab the player's unit id and callsign
    private async Task<(string Id, string Name)> PlayerFromDcsAsync(CancellationToken ct)
    {
        try
        {
            using DcsLink dcs = new DcsLink();
            await dcs.ConnectAsync(_s.DcsHost, _s.DcsPort, ct);
            string json = await dcs.EvalAsync(
                "local u = world.getPlayer() if not u then return '' end return tostring(u:getID()) .. '|' .. (u:getPlayerName() or '')", ct);
            string text = JsonSerializer.Deserialize<string>(json) ?? "";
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
            using DcsLink dcs = new DcsLink();
            await dcs.ConnectAsync(_s.DcsHost, _s.DcsPort, ct);
            string json = await dcs.EvalAsync("local u = world.getPlayer() return u and u:getPlayerName() or ''", ct);
            string name = JsonSerializer.Deserialize<string>(json) ?? "";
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
            RadioBeeps.Load(_ts);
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

    // cockpit radios

    private void OnCockpit(CockpitInfo c)
    {
        if (!_s.UseCockpitRadios) return;
        if (!c.IsCurrent)
        {
            CockpitStopped();
            return;
        }
        if (!_cockpitActive) Say($"Following your cockpit radios ({c.Aircraft})");
        _cockpitActive = true;
        _selected = c.Selected;
        for (int i = 0; i < RadioCount; i++)
        {
            CockpitRadio? r = i + 1 < c.Radios.Count ? c.Radios[i + 1] : null; // radio 0 is the intercom
            _names[i] = r == null || r.Off ? "" : r.Name;
            _usable[i] = r is { UsableInAcre: true };
            _cockpitVolume[i] = r?.Volume ?? 1;
            if (r is { UsableInAcre: true } && Math.Abs(r.FrequencyMHz - _freq[i]) > 0.0005)
            {
                _freq[i] = r.FrequencyMHz;
                if (_arma.Connected) TrySend("acre_freq", i + 1, _freq[i]);
            }
        }
        // did we use any? drop them in arma too
        if (c.Flares >= 0 && c.Chaff >= 0)
        {
            int flares = _lastFlares > c.Flares ? _lastFlares - c.Flares : 0;
            int chaff = _lastChaff > c.Chaff ? _lastChaff - c.Chaff : 0;
            if ((flares > 0 || chaff > 0) && _arma.Connected) TrySend("acre_cm", flares, chaff);
            _lastFlares = c.Flares;
            _lastChaff = c.Chaff;
        }

        // mic switch on the stick
        if (c.CockpitPtt)
        {
            if (c.Ptt && !_cockpitTx) _cockpitTx = StartTransmit(c.Selected);
            else if (!c.Ptt && _cockpitTx)
            {
                _cockpitTx = false;
                StopTransmit();
            }
        }
        if (_usable[Index(Math.Max(_transmitting, 1))] == false && _transmitting != 0) StopTransmit();
        Publish();
    }

    private void CockpitStopped()
    {
        _cockpitActive = false;
        _selected = 0;
        Array.Fill(_usable, true);
        Array.Fill(_names, "");
        if (_cockpitTx)
        {
            _cockpitTx = false;
            StopTransmit();
        }
    }

    // messages from arma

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
                            string id = r[i] as string ?? "";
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
                string tx = a[2] as string ?? "";
                (int, double)[] heard = (a[3] as object?[] ?? Array.Empty<object?>())
                    .OfType<object?[]>()
                    .Where(x => x.Length >= 2 && x[0] is double && x[1] is double)
                    .Select(x => ((int)(double)x[0]!, (double)x[1]!))
                    .ToArray();
                string name = a.Length > 4 ? a[4] as string ?? "" : "";
                foreach (Speaker s in _speakers.Values)
                    if (string.Equals(s.RadioId, tx, StringComparison.OrdinalIgnoreCase))
                    {
                        s.Heard = heard;
                        if (name != "") s.Name = name;
                    }
                break;
        }
    }

    // messages from teamspeak

    private void OnTsMessage(string name, string[] p)
    {
        switch (name)
        {
            case "handleGetClientID" when p.Length >= 2 && int.TryParse(p[0], out int id):
                if (p[1] == _proxyNetId && _proxyNetId != "") _myTsId = id;
                else _tsClients[id] = p[1];
                break;
            case "remoteStartSpeaking" when p.Length >= 4 && int.TryParse(p[0], out int sid):
                // tsId, language, netId, type (1 is radio), radioId
                if (sid == _myTsId) break;
                _tsClients[sid] = p[2];
                _speakers[sid] = new Speaker
                {
                    NetId = p[2],
                    Type = int.TryParse(p[3], out int t) ? t : 0,
                    RadioId = p.Length > 4 ? p[4].ToLowerInvariant() : "",
                };
                break;
            case "remoteStopSpeaking" when p.Length >= 1 && int.TryParse(p[0], out int stopId):
                _speakers.TryRemove(stopId, out _);
                break;
        }
    }

    // work out who we can hear and mute everyone else
    private void UpdateSpeakers(DateTime now, bool fullMuteList)
    {
        HashSet<int> audible = PlaySpeakers(now);
        PlayClicks(audible);
        MuteEveryoneElse(audible, fullMuteList);
    }

    // play everyone on our radios, returns who we can hear
    private HashSet<int> PlaySpeakers(DateTime now)
    {
        HashSet<int> audible = new HashSet<int>();
        foreach ((int tsId, Speaker s) in _speakers)
        {
            if (s.Type == 1 && s.RadioId != "" && _arma.Connected && (now - s.LastAsk).TotalMilliseconds > 400)
            {
                s.LastAsk = now;
                TrySend("acre_rx", s.RadioId, s.NetId);
            }
            (int Radio, double Q)[] heard = s.Heard.Where(h => _usable[Index(h.Radio)]).ToArray();
            if (s.Type == 1 && heard.Length > 0)
            {
                audible.Add(tsId);
                List<object> args = new List<object> { "r", tsId, 0, heard.Length };
                foreach ((int radio, double q) in heard)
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
        return audible;
    }

    // click when someone starts or stops talking
    private void PlayClicks(HashSet<int> audible)
    {
        HashSet<int> receiving = new HashSet<int>();
        foreach ((int tsId, Speaker sp) in _speakers)
            if (audible.Contains(tsId))
                foreach ((int radio, double _) in sp.Heard) receiving.Add(Index(radio));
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
    }

    // mute everyone else, we're in a jet
    private void MuteEveryoneElse(HashSet<int> audible, bool fullMuteList)
    {
        List<object> changes = new List<object>();
        lock (_muted)
        {
            foreach (int id in _tsClients.Keys)
            {
                if (id == _myTsId) continue;
                bool mute = !audible.Contains(id);
                if (fullMuteList || !_muted.TryGetValue(id, out bool was) || was != mute)
                {
                    _muted[id] = mute;
                    changes.Add(id);
                    changes.Add(mute ? 1 : 0);
                }
            }
        }
        if (changes.Count > 0) _ts.Send("setMuted", changes.ToArray());
    }

    // status

    private AcreStatus BuildStatus()
    {
        lock (_lock)
        {
            AcreRadio[] radios = new AcreRadio[RadioCount];
            for (int i = 0; i < RadioCount; i++)
            {
                double best = 0;
                string who = "";
                if (_usable[i])
                    foreach (Speaker sp in _speakers.Values)
                        foreach ((int r, double q) in sp.Heard)
                            if (Index(r) == i && q > best)
                            {
                                best = q;
                                who = sp.Name == "" ? "someone" : sp.Name;
                            }
                radios[i] = new AcreRadio(i + 1, _radioIds[i] != "", _freq[i], _volume[i], _ear[i], best > 0, best,
                    _cockpitActive ? _names[i] : "", _usable[i] || !_cockpitActive, who);
            }
            List<string> speakers = radios.Where(r => r.Speaker != "").Select(r => r.Speaker).Distinct().ToList();
            LinkState dcs = _armaState != LinkState.Connected ? LinkState.Off : _found ? LinkState.Connected : LinkState.Error;
            string detail = _tsState != LinkState.Connected ? _tsDetail
                : _armaState != LinkState.Connected ? _armaDetail
                : _armaDetail;
            return new AcreStatus(_armaState, _tsState, dcs, detail, _pilot, _aircraft, radios, _transmitting, speakers,
                _cockpitActive, _cockpitActive ? _selected : 0);
        }
    }

    private void Publish()
    {
        AcreStatus s = BuildStatus();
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
