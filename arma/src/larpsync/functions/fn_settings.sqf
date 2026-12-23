// settings for the cba menu, without cba you set them in init.sqf
if !(isClass (configFile >> "CfgPatches" >> "cba_settings")) exitWith {};

[
    "larpSync_enabled", "CHECKBOX",
    ["Enabled", "Run the larpSync link on this server"],
    "larpSync", true, 1, {}, true
] call CBA_fnc_addSetting;

[
    "larpSync_port", "SLIDER",
    ["Port", "TCP port the larpSync apps connect to (default 50150, i recommend setting it to your arma server's port)"],
    "larpSync", [1024, 65535, 50150, 0], 1, {}, true
] call CBA_fnc_addSetting;

[
    "larpSync_remote", "CHECKBOX",
    ["Allow apps on other PCs", "Off: only an app on this PC can connect. On: the port is open to the network"],
    "larpSync", false, 1, {}, true
] call CBA_fnc_addSetting;

[
    "larpSync_key", "EDITBOX",
    ["Key", "Password for the apps."],
    "larpSync", "", 1, {}, true
] call CBA_fnc_addSetting;
