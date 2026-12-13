/*
    rSync server settings. With CBA loaded they appear under Options > Addon Options > rSync (server tab),
    so a server admin never has to touch a mission. Without CBA the defaults below are used, and a mission can
    still override them by setting the same variables in its init.sqf.
*/
if !(isClass (configFile >> "CfgPatches" >> "cba_settings")) exitWith {};

[
    "rSync_enabled", "CHECKBOX",
    ["Enabled", "Run the rSync link on this server"],
    "rSync", true, 1, {}, true
] call CBA_fnc_addSetting;

[
    "rSync_port", "SLIDER",
    ["Port", "TCP port the rSync apps connect to (default 50150)"],
    "rSync", [1024, 65535, 50150, 0], 1, {}, true
] call CBA_fnc_addSetting;

[
    "rSync_remote", "CHECKBOX",
    ["Allow apps on other PCs", "Off: only an app on this PC can connect. On: the port is open to the network (set a key!)"],
    "rSync", false, 1, {}, true
] call CBA_fnc_addSetting;

[
    "rSync_key", "EDITBOX",
    ["Key", "Password the apps must send. Empty = no password"],
    "rSync", "", 1, {}, true
] call CBA_fnc_addSetting;
