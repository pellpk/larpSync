# Installing rSync

Who needs what:

- **Arma server:** ACRE2 and @rSync
- **Arma players:** same as above and TeamSpeak 3
- **DCS pilots:** DCS with your desired map, TeamSpeak 3, and the rSync installer
- **DCS server** (only if you're flying DCS multiplayer): the rSync installer, plus one little hook file (server installer coming soon!)

- **[Current 100% supported map](https://steamcommunity.com/sharedfiles/filedetails/?id=3855590370)**

## Arma server
Load CBA, ACRE2, the [Bekaa map](https://steamcommunity.com/sharedfiles/filedetails/?id=3854750614) and @rSync. It needs to be a proper multiplayer server, dedicated is best.

Once it's up, log in as admin and go to Options > Addon Options > rSync. Turn on "Allow apps on other PCs" and set a key. The key is the password.

Set the port to your arma server's port (or an forwarded and open TCP port on your server)

Missions on Bekaa SHOULD!!! work

If you want to check it's running, stick this in the debug console: `"rSync" callExtension ["status", []]`. It should say it's listening.

## Arma players

Just load @rSync with the rest of the modpack. TeamSpeak and ACRE work like normal.

## DCS pilots

Install TeamSpeak 3 first, the installer drops the ACRE plugin into it.

Grab `rSync Installer vX.X.X.exe` from [Releases](../../releases) and run it. Leave all the boxes ticked. When it asks for your DCS folder, make sure it's your `Saved Games\DCS` folder!

Then hop in the TeamSpeak you were given. you can keep SRS running, as this should work with it.

**Flying singleplayer:** open rSync, put in the Arma server's IP and the key, leave "Sync DCS units from this PC" ticked, and hit Connect. Load your singleplayer mission on Syria.

**Flying on a DCS server:** open rSync, untick "Sync DCS units from this PC" and tick Auto-Connect. Join the server and grab a slot, and rSync connects to Arma by itself.

**Radios:** rSync follows what you do in the cockpit, so tune your radios in the jet like normal. Set your binds in the settings tab.

## DCS server

Only needed for the DCS MP server!

1. Download `rSync Server vX.X.X.zip` from [Releases](../../releases) and unzip it on the server PC.
2. Run `rSync Server.exe` and answer the questions.
3. Restart the DCS server and leave rSync Server open while it runs.

Pilots untick "Sync DCS units from this PC" and tick Auto-Connect.

Settings are in `rsync-server.json`. 
After a DCS update, restart rSync Server.

The DCS mission reloads once after it starts. That's rSync setting Arma's time and weather.

## Updating

From 0.5.0 on, rSync tells you when there's a new version, click Yes and it sorts itself out. You can also run "Update rSync" from the Start Menu. On anything older, just run the new installer over the top, your settings stay.

On the Arma side, swap @rSync on the server and in the modpack for the one from the new release. Keep the app and the mod on the same version.

## When it doesn't work

- **Can't connect to Arma:** double check the IP and key, that "Allow apps on other PCs" is on, and that 50150 is actually open on the server.
- **"DCS-gRPC not reachable" in singleplayer:** DCS has to be in a mission, and DCS-gRPC has to have been ticked in the installer. `Saved Games\DCS\Config\dcs-grpc.lua` should have `evalEnabled = true` in it.
- **No cockpit radios showing:** check `Saved Games\DCS\Scripts\Export.lua` has a line mentioning `rSync-Export.lua`. The installer adds it if the DCS box was ticked.
- **No ACRE / can't hear anyone:** make sure the ACRE plugin is enabled in TeamSpeak and your audio is set up.
