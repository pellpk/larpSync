# Installing rSync

rSync has three parts, and who needs what depends on how you play:

| Who | Needs |
|---|---|
| **Arma server** | CBA, ACRE2, the Bekaa map, **@rSync** |
| **Arma players** | The same modpack (incl. **@rSync**) + TeamSpeak 3 |
| **DCS pilots** | DCS: Syria, TeamSpeak 3, the **rSync app** (installer) |
| **DCS server** (multiplayer only) | The **rSync app** with DCS-gRPC, + the auto-connect hook |

Two ways to fly:
- **Singleplayer DCS:** each pilot's own PC syncs their DCS with the Arma server. Simplest, good for 1-2 pilots.
- **DCS multiplayer server:** the DCS server syncs everything with the Arma server, and pilots just join it. Use this for more than one or two pilots.

---

## 1. Arma server

1. **Mods.** Load CBA, ACRE2, the [Bekaa Valley map](https://steamcommunity.com/sharedfiles/filedetails/?id=3854750614) and **@rSync** (from the release). It has to be a multiplayer server; a dedicated server is best.
2. **Settings.** In the game, as admin: *Options > Addon Options > rSync* (server tab):
   - **Enabled:** on
   - **Allow apps on other PCs:** on (otherwise only an app on the server itself can connect)
   - **Key:** set a password. Anyone with it can connect an rSync app to your server.
   - **Port:** 50150 unless you need another one
3. **Port forwarding / firewall.** Open **TCP 50150** (or your port) on the server.
4. **Mission.** Any mission on the Bekaa map works; rSync needs nothing placed in the editor.

**Check it:** in the debug console, run `"rSync" callExtension ["status", []]`. It should say it's listening.

## 2. Arma players

Load **@rSync** with the rest of the modpack (it's needed on clients too: it draws DCS weapons, smoke and F10 marks). Use TeamSpeak and ACRE as normal.

## 3. DCS pilots

1. **Install TeamSpeak 3 first** (the installer puts the ACRE plugin into it).
2. **Run `rSync Installer vX.X.X.exe`** from [Releases](../../releases).
   - If Windows says *"Windows protected your PC"*: **More info > Run anyway**.
   - Leave the boxes ticked. It installs:
     - the rSync app
     - the DCS scripts (rSync hook + cockpit radio export) into `Saved Games\DCS`
     - DCS-gRPC (only needed for singleplayer, harmless otherwise)
     - the ACRE2 TeamSpeak plugin (skipped if you already have it)
   - On the DCS page, check it points at your `Saved Games\DCS` folder (the one with Config, Mods and Scripts in it).
3. **Join the TeamSpeak** you were given.
4. **Keep SRS** if you use it; rSync runs alongside it.
5. **Don't run Arma on the same PC** as DCS.

### Flying singleplayer
1. Open rSync, put in the Arma server's **IP** and **key**, keep **"Sync DCS units from this PC"** ticked, and hit **Connect**.
2. Start a singleplayer mission on **Syria, in the Bekaa Valley**.
3. Your jet should show up in Arma within a few seconds, and your cockpit radios in ACRE.

### Flying on a DCS multiplayer server
1. Open rSync, **untick "Sync DCS units from this PC"** and **tick Auto-Connect**.
2. Join the DCS server. When you take a slot, the server tells rSync where the Arma server is and it connects by itself.

### Radios and push-to-talk
- rSync follows your cockpit radios: tune in the jet and ACRE follows. Only VHF/UHF (30-512 MHz, AM/FM) radios go to ACRE.
- Set a push-to-talk for each radio in rSync's **Settings** tab (keyboard or HOTAS). The cockpit's own PTT works too.
- **Open Radio** shows a small panel with your radios, volumes and who's talking.

## 4. DCS multiplayer server

1. **On the DCS server PC**, run the rSync installer with **DCS-gRPC** ticked, pointing it at the server's `Saved Games\DCS` folder.
2. **Auto-connect for pilots:** copy `dcs-server\rSync-AutoConnect.lua` from the rSync install folder (`%LOCALAPPDATA%\Programs\rSync`) into the server's `Saved Games\DCS\Scripts\Hooks\`. Open it and fill in:
   ```lua
   local ARMA_HOST = "1.2.3.4"   -- the Arma server's public IP
   local ARMA_PORT = "50150"
   local ARMA_KEY  = "your key"
   ```
3. **Run rSync on the server** with **"Sync DCS units from this PC"** ticked, put in the Arma server's IP and key, and **Connect**. Leave it running while the DCS server runs.
4. Start the mission (Syria, Bekaa area).

**Time and weather:** when the DCS server loads a mission, rSync gives it Arma's time of day, date and clouds by reloading it once, in the first couple of minutes. That's normal. Fog follows Arma live.

## Updating

- **rSync app:** from 0.5.0 on, rSync tells you when there's an update; click **Yes**. Or run **Update rSync** from the Start Menu. (Older versions: install the new one over the top; settings are kept.)
- **Arma:** replace **@rSync** on the server and in the modpack with the one from the new release. The app and the mod should be from the same release.

## If something doesn't work

- **rSync can't connect to Arma:** check the IP, the key, that "Allow apps on other PCs" is on, and that TCP 50150 is open on the Arma server.
- **"DCS-gRPC not reachable"** (singleplayer): is DCS running a mission? Was DCS-gRPC ticked in the installer? `Saved Games\DCS\Config\dcs-grpc.lua` should have `evalEnabled = true`.
- **No cockpit radios in rSync:** the DCS box in the installer adds a line to `Saved Games\DCS\Scripts\Export.lua`. Check it's there (it mentions `rSync-Export.lua`).
- **Can't hear anyone / no ACRE:** is the ACRE plugin enabled in TeamSpeak (*Tools > Options > Addons*)? Are you in the right TeamSpeak channel?
- **Logs:** rSync's log is in `%LOCALAPPDATA%\rSync\logs` (also under **Show Log** in the app). DCS's is `Saved Games\DCS\Logs\dcs.log` (search for `rSync`). Arma's is the server's `.rpt` (search for `rSync`).
