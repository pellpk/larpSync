# Installing rSync

Who needs what:

- **Arma server:** ACRE2 and @rSync
- **Arma players:** same as above and TeamSpeak 3
- **DCS pilots:** DCS with your desired map, TeamSpeak 3, and the rSync installer
- **DCS server** (only if you're flying DCS multiplayer): the rSync installer, plus one little hook file (server installer coming soon!)

- **[Current 100% supported map](https://steamcommunity.com/sharedfiles/filedetails/?id=3855590370)**

You can fly DCS singleplayer, where your own PC does the syncing, or off a DCS multiplayer server, where the server does it for everyone. Singleplayer is easiest for one or two pilots. More than that, use a server.

## Arma server
#### [Will be changed on full release!]
Load CBA, ACRE2, the [Bekaa map](https://steamcommunity.com/sharedfiles/filedetails/?id=3854750614) and @rSync. It needs to be a proper multiplayer server, dedicated is best.

Once it's up, log in as admin and go to Options > Addon Options > rSync. Turn on "Allow apps on other PCs" and set a key. The key is the password. anyone who has it can hook an rSync app up to your server. Leave the port on 50150 unless you know what you're doing.

Then open TCP 50150 on the server (firewall / port forward, whatever your host needs).

Any mission on the Bekaa map works, you don't need to place anything in the editor. (though eden placed buildings dont sync atm)

If you want to check it's running, stick this in the debug console: `"rSync" callExtension ["status", []]`. It should say it's listening.

## Arma players

Just load @rSync with the rest of the modpack. Everyone needs it, not only the server, because it's what draws the DCS bombs, smoke and map marks on your end. TeamSpeak and ACRE work like normal.

## DCS pilots

Install TeamSpeak 3 first, the installer drops the ACRE plugin into it.

Grab `rSync Installer vX.X.X.exe` from [Releases](../../releases) and run it. Leave all the boxes ticked. When it asks for your DCS folder, make sure it's your `Saved Games\DCS` folder!

Then hop in the TeamSpeak you were given. Keep SRS running if you use it, rSync sits alongside it fine.

**Flying singleplayer:** open rSync, put in the Arma server's IP and the key, leave "Sync DCS units from this PC" ticked, and hit Connect. Load your singleplayer mission on Syria. Give it a few seconds and your jet should be in Arma and your radios in ACRE.

**Flying on a DCS server:** open rSync, untick "Sync DCS units from this PC" and tick Auto-Connect. Join the server and grab a slot, and rSync connects to Arma by itself.

**Radios:** rSync follows what you do in the cockpit, so tune your radios in the jet like normal. Only VHF and UHF radios (30-512 MHz) make it over to ACRE. You can set push-to-talk for each radio in the Settings tab (keyboard or HOTAS), and the jet's own PTT works too. "Open Radio Panel" gives you a little window with your radios and who's talking.

## DCS server
#### [Will be changed on full release!]

Only needed if you're running DCS multiplayer.

1. Run the rSync installer on the server PC with DCS-gRPC ticked, and point it at the server's `Saved Games\DCS` folder.
2. In the rSync install folder (`%LOCALAPPDATA%\Programs\rSync`) there's `dcs-server\rSync-AutoConnect.lua`. Copy it into the server's `Saved Games\DCS\Scripts\Hooks\`, open it, and put in the Arma server's IP, port and key at the top. That's what tells pilots' rSync where to connect.
3. Open rSync on the server, leave "Sync DCS units from this PC" ticked, put in the Arma IP and key, and Connect. Leave it running as long as the DCS server is up.
4. Start your mission.

Heads up: when the DCS server loads a mission, it'll reload once within the first couple of minutes. That's rSync giving it Arma's time of day and clouds, since DCS can't change those mid-mission.

## Updating

From 0.5.0 on, rSync tells you when there's a new version, click Yes and it sorts itself out. You can also run "Update rSync" from the Start Menu. On anything older, just run the new installer over the top, your settings stay.

On the Arma side, swap @rSync on the server and in the modpack for the one from the new release. Keep the app and the mod on the same version.

## When it doesn't work

- **Can't connect to Arma:** double check the IP and key, that "Allow apps on other PCs" is on, and that 50150 is actually open on the server.
- **"DCS-gRPC not reachable" in singleplayer:** DCS has to be in a mission, and DCS-gRPC has to have been ticked in the installer. `Saved Games\DCS\Config\dcs-grpc.lua` should have `evalEnabled = true` in it.
- **No cockpit radios showing:** check `Saved Games\DCS\Scripts\Export.lua` has a line mentioning `rSync-Export.lua`. The installer adds it if the DCS box was ticked.
- **No ACRE / can't hear anyone:** make sure the ACRE plugin is enabled in TeamSpeak and your audio is set up.
