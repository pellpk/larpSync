### Gatekeeping is cringe. Let's make the world open source for all.

# rSync (＾▽＾)
My attempt at syncing DCS and arma 3!
[Inspiration](https://www.youtube.com/watch?v=_coi16IVO7Y)

Atm built for my [custom map](https://steamcommunity.com/sharedfiles/filedetails/?id=3854750614) [Requires DCS: Syria]

hypothetically it could work with other maps, assuming DCS has a DLC map with that area in it

## What it does
- DCS aircraft and vehicles appear in Arma, with model matching
- Arma units appear in DCS
- DCS radios sync to ACRE2 radios in Arma
- Works alongside SRS
- Keyboard and HOTAS push-to-talk
- DCS servers can send players straight to the Arma server

## Install
Download @ [Releases](../../releases), Check out [INSTALL.txt](INSTALL.txt) for DCS, Arma server and Arma player setup.

## Building
- App: open `CAS-Sync/rSync.slnx` in Visual Studio (.NET 8)
- Arma mod: `python tools/mkpbo.py`
- Installer: `installer/build-installer.ps1` (needs Inno Setup 7)

## Credits
- [DCS-SimpleRadio Standalone](https://github.com/ciribob/DCS-SimpleRadioStandalone) (GPL-3.0): cockpit radio export, input handling, radio panel layout
- [DCS-gRPC](https://github.com/DCS-gRPC/rust-server) (AGPL-3.0)
- [ACRE2](https://github.com/IDI-Systems/acre2) (GPL-3.0)

## Contributing
i wont lie to you, everything under rSync.Core is a mess of spaghetti code and claude, i barely made it work lmfao
please do contribute (do know what you're doing, i will deny "claude do dis plz" requests), and i will not accept PRs that make the code worse, and i will not accept PRs that are not tested and working

## License

GPL-3.0
