# rSync.Core – what your app can call

Everything lives in the `rSync.Core` library. Add it to your solution (right-click the solution →
**Add → Existing Project… → `rSync.Core\rSync.Core.csproj`**), then right-click your app project →
**Add → Project Reference… → tick rSync.Core**. Put `using rSync.Core;` at the top of `MainWindow.xaml.cs`.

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
await sync.StopAsync();    // also removes rSync's units from both games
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
| `ArmaHost`, `ArmaPort` | `127.0.0.1`, `50150` | The Arma server running @rSync. |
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

## AcreConnector – the pilot's radio (milestone 2, not built yet)

Same shape so you can wire the UI now; it currently just reports `Off`.

| Member | What it is |
|---|---|
| `AcreConnector(AcreSettings)` | `AcreSettings` has `ArmaHost`, `ArmaPort`, `ArmaKey`. |
| `Task StartAsync()`, `Task StopAsync()` | Start/stop. |
| `void SetFrequency(double mhz)` | The radio frequency. |
| `AcreStatus Status`, `event Action<AcreStatus> StatusChanged`, `event Action<string> Log` | As above. |

`AcreStatus`: `Arma`, `TeamSpeak`, `Dcs` (each a `LinkState`), `Detail`, `PilotName`, `Aircraft`,
`FrequencyMHz`, `Transmitting`, `Receiving`.

---

## Smaller pieces you probably won't need directly

| Class | What it does |
|---|---|
| `rSync.Core.Arma.ArmaLink` | The TCP link to the Arma server (auth with the key, messages both ways). |
| `rSync.Core.Dcs.DcsLink` | The gRPC link to DCS-gRPC; runs rSync's Lua in the mission. |
| `rSync.Core.Dcs.DcsLua` | That Lua. |
| `rSync.Core.Geo.Bekaa` | DCS ⇄ Arma coordinate conversion for the Bekaa map. |
| `rSync.Core.Mapping.TypeMap` | Which Arma model shows which DCS type and back (`typemap.json`, editable). |
| `rSync.Core.Sqf.SqfArray` | Reads/writes the SQF-array text both sides talk in. |

---

## Setting things up to test

- **DCS:** DCS-gRPC installed, and in `Saved Games\DCS\Config\dcs-grpc.lua`: `evalEnabled = true`.
- **Arma:** load `@rSync` (server and players). The DLL only runs on the server; BattlEye must be off for now.
  Server settings are in **Options → Addon Options → rSync** (needs CBA): port, key, "allow apps on other PCs".
- Without CBA, a mission can set `rSync_port`, `rSync_key`, `rSync_remote` in its `init.sqf`.
