### Gatekeeping is cringe. Let's make the world open source for all.

# larpSync (＾▽＾)
My attempt at syncing DCS and arma 3!
[Inspiration](https://www.youtube.com/watch?v=_coi16IVO7Y)

Atm built for my [custom map](https://steamcommunity.com/sharedfiles/filedetails/?id=3854750614) [Requires DCS: Syria]

hypothetically it could work with other maps, assuming DCS has a DLC map with that area in it

<p>
  <img src="docs/images/app-connect.png" width="260" alt="larpSync connect tab">
  <img src="docs/images/app-settings.png" width="260" alt="larpSync settings tab">
  <img src="docs/images/radio-panel.png" width="190" alt="larpSync radio panel">
</p>
<img src="docs/images/updater.png" width="300" alt="Update larpSync">

<sub>yes... i know rsync is the name of another tool... i just thought itd be funny... :(<sub>

## What is this mod?
this mod pretty much merges the two games xD

- DCS aircraft and vehicles appear in Arma, with model matching
- Arma units appear in DCS
- DCS radios sync to ACRE2 radios in Arma
- Works alongside SRS
- Keyboard and HOTAS push-to-talk
- DCS servers can send players straight to the Arma server
- DCS weaponry hit in Arma
- Map markers work both ways
- Time and Weather sync
- IR lasers, sparkle, flare, chaff and smoke sync
- Units show on maps (like cTab)

#### FYI: this mod turns on DCS-gRPC's Lua eval. Unless you know what you're doing, keep your host on the default (127.0.0.1)!
#### Please don't be stupid!!! make sure your key is long and dont share it publicly! I am not responsible if your server gets griefed!

## Install
Download @ [Releases](../../releases), Check out [INSTALL.md](INSTALL.md) for DCS, Arma server and Arma player setup.
Needs [This Mod on all clients and the server.](https://steamcommunity.com/sharedfiles/filedetails/?id=3855590370)

## Building
- App: open `larpSync/larpSync.slnx` in Visual Studio (.NET 8)
- Arma mod: `python tools/mkpbo.py`
- Installer: `installer/build-installer.ps1` (needs Inno Setup 7)

## Requirements (A3)
- For now, [Bekaa Valley, Lebanon](https://steamcommunity.com/sharedfiles/filedetails/?id=3854750614)
- ACRE2
- CBA
- ran on a dedicated server in Arma 3
- Teamspeak 3

## Requirements (DCS)
- If using Bekaa Valley, Syria is needed
- DCS-gRPC for server host (comes with installer)*
- SRS is recommended to be used alongside this mod for all Interflight/C2! 
- Teamspeak 3

*gRPC is needed if you are in singleplayer

## Currently Known Caveats
**This mod WILL be buggy! Please don't expect a perfect product!**
- Arma aircraft dont show in DCS atm
- Arma damage on DCS ground units can only count as a kill
- There isn't any civilian human models in DCS, so they dont exist in DCS.
- Model matching isnt 100% perfect
- DCS pilot IR lasers dont show in Arma
- Both missions are set up kinda separately
- With the weather sync, if it's changed in Zeus, it won't reflect in DCS
- DCS weather sync is only one way, from Arma to DCS
- no visible (non ir/sparkle) lasers in DCS

## Contributing
i wont lie to you, everything under larpSync.Core is a mess of spaghetti code and claude, i barely made it work lmfao
please do contribute (do know what you're doing, i will deny "claude do dis plz" requests), and i will not accept PRs that make the code worse, and i will not accept PRs that are not tested and working

Send your log in issues please!

## Credits
- [DCS-SimpleRadio Standalone](https://github.com/ciribob/DCS-SimpleRadioStandalone) (GPL-3.0): cockpit radio export, input handling, radio panel ui
- [DCS-gRPC](https://github.com/DCS-gRPC/rust-server) (AGPL-3.0)
- [ACRE2](https://github.com/IDI-Systems/acre2) (GPL-3.0) radio sounds
- [MahApps.Metro](https://github.com/MahApps/MahApps.Metro) (MIT): app UI styling

## License

GPL-3.0
