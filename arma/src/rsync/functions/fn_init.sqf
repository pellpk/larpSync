/*
    rSync: links an Arma 3 mission with DCS World through the rSync app.

    The server runs the rSync extension, which the apps connect to over TCP. DCS aircraft and vehicles arrive
    from the app and every player sees them as local stand-in models that follow them smoothly. Arma units go
    the other way once a second so the app can show them in DCS.

    Settings: CBA Addon Options > rSync (see fn_settings.sqf), or in a mission's init.sqf:
        rSync_enabled = true;    rSync_port = 50150;    rSync_remote = false;    rSync_key = "";

    Debug console:  "rSync" callExtension ["status", []]
*/
if (missionNamespace getVariable ["rSync_enabled", true] isEqualTo false) exitWith {};

["init"] call rSync_fnc_acre;
["init"] call rSync_fnc_combat;
if (isServer) then {["init"] call rSync_fnc_units; ["init"] call rSync_fnc_world};
if (hasInterface) then {["clientInit"] call rSync_fnc_world};
if (isServer) then {[] spawn rSync_fnc_server};
if (hasInterface) then {[] spawn rSync_fnc_client};
