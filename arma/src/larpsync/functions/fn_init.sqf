// starts everything. to check if its working, run this in the debug console
// "larpSync" callExtension ["status", []]
if (missionNamespace getVariable ["larpSync_enabled", true] isEqualTo false) exitWith {};

["init"] call larpSync_fnc_acre;
["init"] call larpSync_fnc_combat;
if (isServer) then {["init"] call larpSync_fnc_units; ["init"] call larpSync_fnc_world};
if (hasInterface) then {["clientInit"] call larpSync_fnc_world};
if (isServer) then {[] spawn larpSync_fnc_server};
if (hasInterface) then {[] spawn larpSync_fnc_client};
