#ngl claude made this, have fun other chatbots

# larpSync.Core – what your app can call

Everything lives in the `larpSync.Core` library. Add it to your solution (right-click the solution →
**Add → Existing Project… → `larpSync.Core\larpSync.Core.csproj`**), then right-click your app project →
**Add → Project Reference… → tick larpSync.Core**. Put `using larpSync.Core;` at the top of `MainWindow.xaml.cs`.

> **Threads:** every event below fires on a background thread. Anything that touches a control must go
> inside `Dispatcher.Invoke(() => { ... });`.

---

## SyncConnector – moves units between DCS and Arma

Runs where DCS runs: on the pilot's PC in singleplayer (or when hosting), on the DCS server otherwise.
Once started it keeps (re)connecting by itself until you stop it.

```csharp
var sync = new SyncConnector(new SyncSettings
{
    ArmaHost = "127.0.0.1", ArmaPort = 50150, ArmaKey = "",   // from your text boxes
    // DcsHost / DcsPort default to 127.0.0.1:50051
});
sync.StatusChanged += s => Dispatcher.Invoke(() => { /* update dots, labels */ });
sync.Log += line => Dispatcher.Invoke(() => { /* add to the log */ });

await sync.StartAsync();   // returns straight away
await sync.StopAsync();    // also removes larpSync's units from both games
```

| Member | What it is |
|---|---|
| `SyncConnector(SyncSettings)` | Create it. Loads `typemap.json` (copied next to your .exe automatically). |
| `Task StartAsync()` | Start syncing in the background. Safe to call twice. |
| `Task StopAsync()` | Stop and clean up. |
| `bool Running` | True while started. |
| `SyncStatus Status` | The latest status (same thing the event gives you). |
| `event Action<SyncStatus> StatusChanged` | Fires whenever anything in the status changes. |
| `event Action<string> Log` | One log line, already starts with `[HH:mm:ss]`. |

### SyncSettings

| Property | Default | Meaning |
|---|---|---|
| `DcsHost`, `DcsPort` | `127.0.0.1`, `50051` | Where DCS-gRPC is. |
| `ArmaHost`, `ArmaPort` | `127.0.0.1`, `50150` | The Arma server running @larpSync. |
| `ArmaKey` | `""` | The key set in the server's CBA settings. |
| `Name` | PC name | Shows in the Arma server's log. |
| `UpdatesPerSecond` | `10` | How often aircraft positions are sent. |
| `AirMarginKm` | `60` | DCS aircraft this far outside the Arma map are still sent. |
| `ArmaInfantryToDcs` | `true` | Show Arma soldiers in DCS. |
| `ArmaCiviliansToDcs` | `false` | Show Arma civilians in DCS. |
| `IndependentCoalition` | `1` | DCS side for Arma's independents: 1 red, 2 blue, 0 neutral. |
| `TypeMapPath` | next to app | Use a different `typemap.json`. |

### SyncStatus (what `StatusChanged` gives you)

| Property | Use it for |
|---|---|
| `LinkState Dcs` | The DCS dot. `LinkState` is `Off`, `Connecting`, `Connected` or `Error`. |
| `string DcsDetail` | Tooltip/status text for DCS, e.g. "DCS-gRPC not reachable at 127.0.0.1:50051…". |
| `LinkState Arma` | The Arma dot. |
| `string ArmaDetail` | Tooltip/status text for Arma, e.g. "Wrong key". |
| `string DcsVersion` | DCS-gRPC version. |
| `string ArmaWorld`, `ArmaMission` | Map and mission on the Arma server. |
| `bool IsBekaa` | True if the Arma map is the Bekaa Valley (warn if false). |
| `int UnitsToArma` | Your "DCS Units in Arma" number. |
| `int UnitsToDcs` | Your "Arma Units in DCS" number. |

Sync dot: green when both `Dcs` and `Arma` are `Connected`.

---

## AcreConnector – the pilot's radio (ACRE2 through TeamSpeak)

Lets a DCS pilot talk and listen on ACRE2 radios. The Arma server gives the pilot a hidden stand-in soldier
carrying two real PRC-117F radios, and moves it to wherever the pilot's DCS aircraft is. The app plays the
part Arma normally plays for the ACRE TeamSpeak plugin on the pilot's PC.

Needs: TeamSpeak 3 with the ACRE2 plugin, in the **same TeamSpeak channel** as the Arma players, and
**Arma not running on the same PC** (only one program can talk to the ACRE plugin). The Arma server needs
ACRE2, CBA and @larpSync, and the DCS units must be reaching Arma (a `SyncConnector` running somewhere: the
pilot's PC in DCS singleplayer, the DCS server in DCS multiplayer). ACRE only works in Arma *multiplayer*
(a hosted or dedicated server), not Arma singleplayer.

| Member | What it does |
|---|---|
| `AcreConnector(AcreSettings)` | Make one. Nothing happens until `StartAsync`. |
| `Task StartAsync()` | Starts connecting and returns straight away. Keeps reconnecting by itself. |
| `Task StopAsync()` | Stops transmitting, disconnects; the Arma server removes the stand-in. |
| `void SetFrequency(int radio, double mhz)` | Tune radio 1 or 2 (30–512 MHz). Works any time, even before connecting. |
| `void SetVolume(int radio, double volume)` | 0..1. |
| `void SetEar(int radio, int ear)` | -1 left ear, 0 both, 1 right ear. |
| `bool StartTransmit(int radio)` | Push-to-talk **down** on radio 1 or 2. Returns false if that radio isn't ready yet. |
| `void StopTransmit()` | Push-to-talk **up**. |
| `AcreStatus Status` | The latest status. |
| `event Action<AcreStatus> StatusChanged` | Fires on any change (background thread: use `Dispatcher.Invoke`). |
| `event Action<string> Log` | Timestamped log lines, starting with "Radio:". |
| `bool Running` | True between `StartAsync` and `StopAsync`. |

### AcreSettings

| Property | Default | Meaning |
|---|---|---|
| `ArmaHost`, `ArmaPort`, `ArmaKey` | 127.0.0.1, 50150, "" | Same Arma server and key as the sync. |
| `PilotName` | "" | Your DCS player name; the server finds your aircraft by it. Empty = read it automatically: from the larpSync DCS hook (singleplayer and multiplayer), else from DCS-gRPC (singleplayer). A textbox for it is only a fallback. |
| `DcsSavedGames` | null | DCS's Saved Games folder, where the hook writes `larpSync\status.json`. Null = finds `Saved Games\DCS` (or `DCS.openbeta`). |
| `DcsHost`, `DcsPort` | 127.0.0.1, 50051 | DCS-gRPC, the second place it looks for the pilot name. |
| `Radio1MHz`, `Radio2MHz` | 60.0, 61.0 | Starting frequencies. |

### AcreStatus (what `StatusChanged` gives you)

| Property | Meaning |
|---|---|
| `Arma`, `TeamSpeak` | `LinkState` of each connection: your Arma and TS dots. |
| `Dcs` | `Connected` when the Arma server found your aircraft, `Error` when it can't (name doesn't match, or no sync running). |
| `Detail` | One line saying what's wrong, or what it's waiting for. Good for a tooltip or status text. |
| `PilotName` | The name in use: put it in `lblConnectedAs`. |
| `Aircraft` | What Arma shows your aircraft as (e.g. "A-10C"), "" if not found. |
| `Radio1`, `Radio2` | `AcreRadio`: `Number`, `Ready`, `FrequencyMHz`, `Volume`, `Ear`, `Receiving` (someone talking on it now), `Signal` (0..1). |
| `Transmitting` | 0 = not transmitting, else the radio number. |
| `Speakers` | Names of people you can hear right now. |

TeamSpeak channel: once connected, the app asks the ACRE plugin to move the pilot into the Arma server's
channel, exactly like Arma's ACRE does (and back again on disconnect). The pilot still joins the TeamSpeak
server himself.

The DCS hook (`dcs/Scripts/Hooks/larpSync-hook.lua`) goes in `Saved Games\DCS\Scripts\Hooks\` on every pilot's
PC (your installer's job). Every 2 seconds in a mission it writes `Saved Games\DCS\larpSync\status.json` with
`name`, `multiplayer`, `server`, `slot`, `side`, `mission` and `time`.

Push-to-talk tip: WPF key events only fire while your window has focus, and the pilot is in DCS. Start with
on-screen buttons (`PreviewMouseDown` → `StartTransmit`, `PreviewMouseUp` → `StopTransmit`); a global hotkey or
joystick button is a later job.

Signal: when Arma players transmit, ACRE's full terrain model decides who hears the pilot. For what the pilot
hears, ACRE decides which radios match (so mods like the MPU-5 and its ROIP bridge behave as in Arma), but the
strength is a distance and radio-horizon estimate, since ACRE's terrain model only runs on players' PCs.

## Smaller pieces you probably won't need directly

| Class | What it does |
|---|---|
| `larpSync.Core.Arma.ArmaLink` | The TCP link to the Arma server (auth with the key, messages both ways). |
| `larpSync.Core.Dcs.DcsLink` | The gRPC link to DCS-gRPC; runs larpSync's Lua in the mission. |
| `larpSync.Core.Dcs.DcsLua` | That Lua. |
| `larpSync.Core.Geo.Bekaa` | DCS ⇄ Arma coordinate conversion for the Bekaa map. |
| `larpSync.Core.Mapping.TypeMap` | Which Arma model shows which DCS type and back (`typemap.json`, editable). |
| `larpSync.Core.Sqf.SqfArray` | Reads/writes the SQF-array text both sides talk in. |

---

## Setting things up to test

- **DCS:** DCS-gRPC installed, and in `Saved Games\DCS\Config\dcs-grpc.lua`: `evalEnabled = true`.
- **Arma:** load `@larpSync` (server and players). The DLL only runs on the server; BattlEye must be off for now.
  Server settings are in **Options → Addon Options → larpSync** (needs CBA): port, key, "allow apps on other PCs".
- Without CBA, a mission can set `larpSync_port`, `larpSync_key`, `larpSync_remote` in its `init.sqf`.
