/*
    larpSync server side: starts the extension, reads what the apps send, picks an Arma model for each DCS
    type, shares the DCS units with every player, and sends Arma's units to the apps once a second.

    App -> Arma (one SQF array per line; the extension puts "<app id>|" in front of each):
        ["join"] / ["bye"]                         added by the extension when an app connects / leaves
        ["hello", "role", "name", "version"]
        ["type", "DCS type", "kind", [Arma classes], [keywords], [stand-ins]]     once per DCS type
        ["u", "id", "DCS type", side, [x,y,zASL], [dir], [up], [velocity], "name", height above ground, health 0..1,
            landing gear 1 down .. 0 up (-1 unknown), afterburner 0..1, lights 1 navigation + 2 landing]
        ["gone", "id"]
        ["clear"]
        ["acre_join", ...] / ["acre_freq", ...] / ["acre_rx", ...]     pilot radio, see fn_acre.sqf
        ["wl", ...] / ["wx", ...] / ["guns", ...] / ["dead", ...] / ["dk", ...]   weapons and damage, see fn_combat.sqf
    Arma -> apps:
        ["hello", "larpSync <mod version>", worldName, missionName, time, "ACRE version"]
        ["cls", "class", "display name", "kind", [parent classes]]       once per class (again when an app joins)
        ["a", id, "man|car|apc|tank|heli|plane|boat|static", side, [x,y,zASL], dir, "class", "name", isPlayer, dead]
        ["tick", time, units sent]
    side: 0 east (red), 1 west (blue), 2 independent, 3 civilian, -1 other.

    Picking a model for a DCS type: the first loaded class from the app's list (preferring one of the same
    side), else any loaded vehicle whose class or display name contains one of the keywords (that is how
    CUP and other mods get picked up), else the first loaded stand-in, else a vanilla vehicle of the same kind.
*/
sleep 1;                                                    // let the mission's init.sqf change the settings first
private _port = floor (missionNamespace getVariable ["larpSync_port", 50150]);
private _bind = ["127.0.0.1", "0.0.0.0"] select (missionNamespace getVariable ["larpSync_remote", false]);
private _key = missionNamespace getVariable ["larpSync_key", ""];
// The DLL stays loaded until the server process quits, so a #restart after changing the settings would keep the
// old port/address/key. uiNamespace lives as long as the process too: it remembers what the DLL was started with.
private _want = [_port, _bind, _key];
private _had = uiNamespace getVariable ["larpSync_started", []];
if (_had isNotEqualTo [] && {_had isNotEqualTo _want}) then {
    "larpSync" callExtension ["stop", []];
    diag_log "larpSync: settings changed since the extension started, restarting it";
};
private _r = "larpSync" callExtension ["start", _want];
if (((_r select 0) find "listening") == 0) then {uiNamespace setVariable ["larpSync_started", _want]};
diag_log format ["larpSync: extension says %1", _r];
if ((_r select 0) isEqualTo "") exitWith {
    diag_log "larpSync: the larpSync_x64.dll extension did not load (missing, blocked by BattlEye, or not allowed by the server)";
};
if (_bind == "0.0.0.0" && {_key == ""}) then {
    diag_log "larpSync: WARNING the port is open to the network and no key is set; anyone who can reach it can connect";
};

private _now = {[time, serverTime] select isMultiplayer};
private _acre = getText (configFile >> "CfgPatches" >> "acre_main" >> "versionStr");
private _hello = "larpSync " + getText (configFile >> "CfgPatches" >> "larpSync" >> "versionStr");
diag_log format ["larpSync: this is %1", _hello];
larpSync_dcs = createHashMap;                                // "app:id" -> [key, class, side, pos, dir, up, vel, name, t, agl, health, dead, gear, afterburner, lights]
larpSync_state = [0, []];
larpSync_types = createHashMap;                              // DCS type -> [kind, classes, keywords, stand-ins]
larpSync_resolved = createHashMap;                           // "DCS type|side" -> Arma class
larpSync_clsSent = createHashMap;
larpSync_acre = createHashMap;                               // app -> pilot proxy, see fn_acre.sqf
larpSync_nextId = missionNamespace getVariable ["larpSync_nextId", 0];
larpSync_fallback = createHashMapFromArray [             // vanilla, always loaded; by side 0..3
    ["plane",  ["O_Plane_CAS_02_dynamicLoadout_F", "B_Plane_CAS_01_dynamicLoadout_F", "I_Plane_Fighter_03_dynamicLoadout_F", "C_Plane_Civil_01_F"]],
    ["heli",   ["O_Heli_Light_02_unarmed_F", "B_Heli_Transport_01_F", "I_Heli_Transport_02_F", "C_Heli_Light_01_civil_F"]],
    ["tank",   ["O_MBT_02_cannon_F", "B_MBT_01_cannon_F", "I_MBT_03_cannon_F", "O_MBT_02_cannon_F"]],
    ["apc",    ["O_APC_Wheeled_02_rcws_v2_F", "B_APC_Wheeled_01_cannon_F", "I_APC_Wheeled_03_cannon_F", "O_APC_Wheeled_02_rcws_v2_F"]],
    ["car",    ["O_MRAP_02_F", "B_MRAP_01_F", "I_MRAP_03_F", "C_Offroad_01_F"]],
    ["static", ["O_HMG_01_high_F", "B_HMG_01_high_F", "I_HMG_01_high_F", "O_HMG_01_high_F"]],
    ["man",    ["O_Soldier_F", "B_Soldier_F", "I_Soldier_F", "C_man_1"]],
    ["boat",   ["O_Boat_Armed_01_hmg_F", "B_Boat_Armed_01_minigun_F", "I_Boat_Armed_01_minigun_F", "C_Boat_Civil_01_F"]]
];

private _kindOf = {
    params ["_c"];
    if (_c isKindOf "CAManBase") exitWith {"man"};
    if (_c isKindOf "Helicopter") exitWith {"heli"};
    if (_c isKindOf "Plane") exitWith {"plane"};
    if (_c isKindOf "Ship") exitWith {"boat"};
    if (_c isKindOf "StaticWeapon") exitWith {"static"};
    if (_c isKindOf "Tank") exitWith {"tank"};
    if (_c isKindOf "Wheeled_APC_F") exitWith {"apc"};
    if (_c isKindOf "LandVehicle") exitWith {"car"};
    ""
};
private _group = {                                          // kinds that may stand in for each other
    params ["_k"];
    if (_k in ["tank", "apc", "car", "static"]) then {"land"} else {_k}
};
private _buildIndex = {                                     // every placeable vehicle, built the first time keywords are needed
    larpSync_index = [];
    {
        private _c = configName _x;
        if (_c isKindOf "AllVehicles" && {!(_c isKindOf "CAManBase")}) then {
            private _k = [_c] call _kindOf;
            if (_k != "") then {
                larpSync_index pushBack [toLower _c, toLower getText (_x >> "displayName"), [_k] call _group, getNumber (_x >> "side"), _c];
            };
        };
    } forEach ("getNumber (_x >> 'scope') == 2" configClasses (configFile >> "CfgVehicles"));
    diag_log format ["larpSync: indexed %1 vehicle classes for model matching", count larpSync_index];
};
private _resolve = {
    params ["_type", "_side"];
    private _rk = format ["%1|%2", _type, _side];
    private _hit = larpSync_resolved getOrDefault [_rk, ""];
    if (_hit != "") exitWith {_hit};
    (larpSync_types getOrDefault [_type, ["plane", [], [], []]]) params ["_kind", "_exact", "_keys", "_stand"];
    private _pick = {                                       // first loaded class, preferring the unit's side
        params ["_list"];
        private _ok = _list select {
            isClass (configFile >> "CfgVehicles" >> _x) && {getNumber (configFile >> "CfgVehicles" >> _x >> "scope") >= 1}
        };
        if (_ok isEqualTo []) exitWith {""};
        private _i = _ok findIf {getNumber (configFile >> "CfgVehicles" >> _x >> "side") == _side};
        _ok select (_i max 0)
    };
    private _c = [_exact] call _pick;
    if (_c == "" && {_keys isNotEqualTo []}) then {
        if (isNil "larpSync_index") then {call _buildIndex};
        private _g = [_kind] call _group;
        private _m = larpSync_index select {
            private _n = _x select 0;
            private _d = _x select 1;
            (_x select 2) == _g && {(_keys findIf {(_n find _x) >= 0 || {(_d find _x) >= 0}}) >= 0}
        };
        if (_m isNotEqualTo []) then {
            private _i = _m findIf {(_x select 3) == _side};
            _c = (_m select (_i max 0)) select 4;
        };
    };
    if (_c == "") then {_c = [_stand] call _pick};
    if (_c == "") then {
        _c = (larpSync_fallback getOrDefault [_kind, larpSync_fallback get "plane"]) select ((_side max 0) min 3);
    };
    larpSync_resolved set [_rk, _c];
    diag_log format ["larpSync: DCS %1 (side %2) shown as %3", _type, _side, _c];
    _c
};
private _forget = {                                         // drop everything one app sent
    params ["_app"];
    private _p = _app + ":";
    {if ((_x find _p) == 0) then {larpSync_dcs deleteAt _x}} forEach (keys larpSync_dcs);
};

private _apps = 0;
private _nextPub = 0; private _nextSend = 0; private _nextStatus = 0; private _nextFast = 0; private _nextCombat = 0;
larpSync_movers = [];                                        // [vehicle, id, kind, side, class] for the fast updates
larpSync_walkers = [];                                       // same for infantry on foot

while {true} do {
    // ---- what the apps sent
    for "_i" from 1 to 400 do {
        private _raw = ("larpSync" callExtension ["poll", []]) select 0;
        if (_raw isEqualTo "") exitWith {};
        private _bar = _raw find "|";
        if (_bar < 1) then {continue};
        private _app = _raw select [0, _bar];
        private _a = parseSimpleArray (_raw select [_bar + 1]);
        if (_a isEqualTo []) then {continue};
        switch (_a select 0) do {
            case "u": {
                _a params ["", "_id", "_type", "_side", "_pos", "_dir", "_up", "_vel", ["_name", ""], ["_agl", 1000], ["_life", 1], ["_gear", -1], ["_ab", 0], ["_lights", 0]];
                private _k = format ["%1:%2", _app, _id];
                if ((larpSync_dcs getOrDefault [_k, []]) param [11, false]) then {continue};     // already a wreck
                larpSync_dcs set [_k, [_k, [_type, _side] call _resolve, _side, _pos, _dir, _up, _vel, _name, call _now, _agl, _life, false, _gear, _ab, _lights]];
            };
            case "type": {
                _a params ["", "_type", ["_kind", "plane"], ["_exact", []], ["_keys", []], ["_stand", []]];
                larpSync_types set [_type, [_kind, _exact, _keys apply {toLower _x}, _stand]];
                private _p = _type + "|";
                {if ((_x find _p) == 0) then {larpSync_resolved deleteAt _x}} forEach (keys larpSync_resolved);
            };
            case "gone": {
                private _k = format ["%1:%2", _app, _a select 1];
                if !((larpSync_dcs getOrDefault [_k, []]) param [11, false]) then {larpSync_dcs deleteAt _k};   // wrecks stay a while
            };
            case "wtype";
            case "wl";
            case "wx";
            case "guns";
            case "dk";
            case "dead": {["msg", [_app, _a]] call larpSync_fnc_combat};
            case "dmk";
            case "ds": {["msg", [_app, _a]] call larpSync_fnc_world};
            case "clear": {[_app] call _forget};
            case "bye": {[_app] call _forget; ["bye", [_app]] call larpSync_fnc_acre; diag_log format ["larpSync: app %1 left", _app]};
            case "acre_join";
            case "acre_freq";
            case "acre_rx";
            case "acre_cm": {["msg", [_app, _a]] call larpSync_fnc_acre};
            case "join": {
                larpSync_clsSent = createHashMap;            // the new app needs every class described again
                "larpSync" callExtension ["send", [["hello", _hello, worldName, missionName, call _now, _acre]]];
                diag_log format ["larpSync: app %1 connected", _app];
            };
            case "hello": {diag_log format ["larpSync: app %1 is %2", _app, _a]};
        };
    };

    // ---- DCS units nobody has updated for 20 s are gone
    private _t = call _now;
    {
        if (_t - (_y select 8) > 20) then {larpSync_dcs deleteAt _x};
    } forEach +larpSync_dcs;

    // ---- ACRE radios for the DCS pilots, 10 times a second (the units themselves are moved by fn_units)
    if (time > _nextPub) then {
        _nextPub = time + 0.1;
        larpSync_state = [_t, values larpSync_dcs];
        ["tick"] call larpSync_fnc_acre;
    };
    if (time > _nextCombat) then {
        _nextCombat = time + 0.05;
        ["tick"] call larpSync_fnc_combat;
        ["tick"] call larpSync_fnc_world;
    };
    ["lasers"] call larpSync_fnc_combat;

    // ---- how many apps are connected
    if (time > _nextStatus) then {
        _nextStatus = time + 1;
        ["status"] call larpSync_fnc_acre;
        _apps = (parseSimpleArray (("larpSync" callExtension ["status", []]) select 0)) param [1, 0];
    };

    // ---- Arma's units to the apps, once a second (each vehicle once, with its crew inside)
    if (_apps > 0 && {time > _nextSend}) then {
        _nextSend = time + 1;
        private _done = [];
        private _sent = 0;
        private _movers = [];
        private _walkers = [];
        {
            private _v = vehicle _x;
            if (!alive _x || {_v in _done} || {_x getVariable ["larpSync_proxy", false]}) then {continue};
            _done pushBack _v;
            private _id = _v getVariable ["larpSync_id", -1];
            if (_id < 0) then {
                larpSync_nextId = larpSync_nextId + 1;
                _id = larpSync_nextId;
                _v setVariable ["larpSync_id", _id];
            };
            larpSync_byId set [_id, _v];
            private _cls = typeOf _v;
            private _kind = [_cls] call _kindOf;
            if (_kind == "") then {_kind = "car"};
            if !(_cls in larpSync_clsSent) then {
                larpSync_clsSent set [_cls, true];
                "larpSync" callExtension ["send", [["cls", _cls, getText (configOf _v >> "displayName"), _kind,
                    [configOf _v, true] call BIS_fnc_returnParents]]];
            };
            private _side = [east, west, independent, civilian] find (side group _x);
            _v setVariable ["larpSync_side", _side];
            // down (unconscious, ACE or vanilla revive): DCS shows him lying like a casualty until he's up again
            private _down = _v == _x && {lifeState _x == "INCAPACITATED" || {_x getVariable ["ACE_isUnconscious", false]}};
            "larpSync" callExtension ["send", [["a", _id, _kind, _side, getPosASL _v, getDir _v, _cls, name _x, isPlayer _x, _down, velocity _v, (round ((damage _v) * 100)) / 100]]];
            if !(_kind in ["man", "plane", "heli", "boat", "static"]) then {_movers pushBack [_v, _id, _kind, _side, _cls]};
            if (_kind == "man") then {_walkers pushBack [_v, _id, _kind, _side, _cls]};
            _sent = _sent + 1;
        } forEach allUnits;
        // empty vehicles (e.g. dropped by Zeus as targets): on the side their config says
        {
            if (!alive _x || {_x in _done} || {crew _x isNotEqualTo []} || {!(_x isKindOf "LandVehicle")}
                || {_x getVariable ["larpSync_proxy", false]}) then {continue};
            private _id = _x getVariable ["larpSync_id", -1];
            if (_id < 0) then {
                larpSync_nextId = larpSync_nextId + 1;
                _id = larpSync_nextId;
                _x setVariable ["larpSync_id", _id];
            };
            larpSync_byId set [_id, _x];
            private _cls = typeOf _x;
            private _kind = [_cls] call _kindOf;
            if (_kind in ["", "man"]) then {_kind = "car"};
            if !(_cls in larpSync_clsSent) then {
                larpSync_clsSent set [_cls, true];
                "larpSync" callExtension ["send", [["cls", _cls, getText (configOf _x >> "displayName"), _kind,
                    [configOf _x, true] call BIS_fnc_returnParents]]];
            };
            private _side = (getNumber (configOf _x >> "side")) max 0 min 3;
            _x setVariable ["larpSync_side", _side];
            "larpSync" callExtension ["send", [["a", _id, _kind, _side, getPosASL _x, getDir _x, _cls, "", false, false, velocity _x, (round ((damage _x) * 100)) / 100]]];
            _sent = _sent + 1;
        } forEach vehicles;
        larpSync_movers = _movers;
        larpSync_walkers = _walkers;
        // destroyed vehicles (5 minutes) and dead soldiers (3 minutes) that were sent while alive, so DCS shows them
        {
            private _id = _x getVariable ["larpSync_id", -1];
            if (_id < 0) then {continue};
            if ((_x getVariable ["larpSync_diedAt", -1]) < 0) then {_x setVariable ["larpSync_diedAt", time]};
            if (time - (_x getVariable ["larpSync_diedAt", time]) > ([300, 180] select (_x isKindOf "CAManBase"))) then {continue};
            private _cls = typeOf _x;
            private _kind = [_cls] call _kindOf;
            if (_kind == "") then {_kind = "car"};
            "larpSync" callExtension ["send", [["a", _id, _kind, _x getVariable ["larpSync_side", 3], getPosASL _x, getDir _x, _cls, "", false, true]]];
            _sent = _sent + 1;
        } forEach allDead;
        "larpSync" callExtension ["send", [["tick", _t, _sent]]];
    };

    // ---- moving ground vehicles and infantry 30 times a second in between
    if (_apps > 0 && {time > _nextFast}) then {
        _nextFast = (_nextFast + 1 / 30) max (time - 0.03);
        {
            _x params ["_v", "_id", "_kind", "_side", "_cls"];
            // once more when it stops, so DCS stops it there too and doesn't wait for the next full update
            private _moving = vectorMagnitude (velocity _v) > ([0.5, 0.2] select (_kind == "man"));
            if (!alive _v || {_kind == "man" && {vehicle _v != _v}} || {!_moving && {!(_v getVariable ["larpSync_moving", false])}}) then {continue};
            _v setVariable ["larpSync_moving", _moving];
            "larpSync" callExtension ["send", [["af", _id, _kind, _side, getPosASL _v, getDir _v, _cls, "", false, false, [[0, 0, 0], velocity _v] select _moving]]];
        } forEach (larpSync_movers + larpSync_walkers);
    };

    sleep 0.01;
};
