/*
    larpSync server settings. With CBA loaded they appear under Options > Addon Options > larpSync (server tab),
    so a server admin never has to touch a mission. Without CBA the defaults below are used, and a mission can
    still override them by setting the same variables in its init.sqf.
*/
if !(isClass (configFile >> "CfgPatches" >> "cba_settings")) exitWith {};

[
    "larpSync_enabled", "CHECKBOX",
    ["Enabled", "Run the larpSync link on this server"],
    "larpSync", true, 1, {}, true
] call CBA_fnc_addSetting;

[
    "larpSync_port", "SLIDER",
    ["Port", "TCP port the larpSync apps connect to (default 50150)"],
    "larpSync", [1024, 65535, 50150, 0], 1, {}, true
] call CBA_fnc_addSetting;

[
    "larpSync_remote", "CHECKBOX",
    ["Allow apps on other PCs", "Off: only an app on this PC can connect. On: the port is open to the network (set a key!)"],
    "larpSync", false, 1, {}, true
] call CBA_fnc_addSetting;

[
    "larpSync_key", "EDITBOX",
    ["Key", "Password the apps must send. Empty = no password"],
    "larpSync", "", 1, {}, true
] call CBA_fnc_addSetting;
