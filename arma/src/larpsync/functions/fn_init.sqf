/*
    larpSync: links an Arma 3 mission with DCS World through the larpSync app.

    The server runs the larpSync extension, which the apps connect to over TCP. DCS aircraft and vehicles arrive
    from the app and every player sees them as local stand-in models that follow them smoothly. Arma units go
    the other way once a second so the app can show them in DCS.

    Settings: CBA Addon Options > larpSync (see fn_settings.sqf), or in a mission's init.sqf:
        larpSync_enabled = true;    larpSync_port = 50150;    larpSync_remote = false;    larpSync_key = "";

    Debug console:  "larpSync" callExtension ["status", []]
*/
if (missionNamespace getVariable ["larpSync_enabled", true] isEqualTo false) exitWith {};

["init"] call larpSync_fnc_acre;
["init"] call larpSync_fnc_combat;
if (isServer) then {["init"] call larpSync_fnc_units; ["init"] call larpSync_fnc_world};
if (hasInterface) then {["clientInit"] call larpSync_fnc_world};
if (isServer) then {[] spawn larpSync_fnc_server};
if (hasInterface) then {[] spawn larpSync_fnc_client};
