/*
    rSync server side: starts the extension, reads what the apps send, picks an Arma model for each DCS
    type, shares the DCS units with every player, and sends Arma's units to the apps once a second.

    App -> Arma (one SQF array per line; the extension puts "<app id>|" in front of each):
        ["join"] / ["bye"]                         added by the extension when an app connects / leaves
        ["hello", "role", "name", "version"]
        ["type", "DCS type", "kind", [Arma classes], [keywords], [stand-ins]]     once per DCS type
        ["u", "id", "DCS type", side, [x,y,zASL], [dir], [up], [velocity], "name", height above ground]
        ["gone", "id"]
        ["clear"]
        ["acre_join", ...] / ["acre_freq", ...] / ["acre_rx", ...]     pilot radio, see fn_acre.sqf
    Arma -> apps:
        ["hello", "rSync 0.3.0", worldName, missionName, time, "ACRE version"]
        ["cls", "class", "display name", "kind", [parent classes]]       once per class (again when an app joins)
        ["a", id, "man|car|apc|tank|heli|plane|boat|static", side, [x,y,zASL], dir, "class", "name", isPlayer]
        ["tick", time, units sent]
    side: 0 east (red), 1 west (blue), 2 independent, 3 civilian, -1 other.

    Picking a model for a DCS type: the first loaded class from the app's list (preferring one of the same
    side), else any loaded vehicle whose class or display name contains one of the keywords (that is how
    CUP and other mods get picked up), else the first loaded stand-in, else a vanilla vehicle of the same kind.
*/
sleep 1;                                                    // let the mission's init.sqf change the settings first
private _port = floor (missionNamespace getVariable ["rSync_port", 50150]);
private _bind = ["127.0.0.1", "0.0.0.0"] select (missionNamespace getVariable ["rSync_remote", false]);
private _key = missionNamespace getVariable ["rSync_key", ""];
private _r = "rSync" callExtension ["start", [_port, _bind, _key]];
diag_log format ["rSync: extension says %1", _r];
if ((_r select 0) isEqualTo "") exitWith {
    diag_log "rSync: the rSync_x64.dll extension did not load (missing, blocked by BattlEye, or not allowed by the server)";
};
if (_bind == "0.0.0.0" && {_key == ""}) then {
    diag_log "rSync: WARNING the port is open to the network and no key is set; anyone who can reach it can connect";
};

private _now = {[time, serverTime] select isMultiplayer};
private _acre = getText (configFile >> "CfgPatches" >> "acre_main" >> "versionStr");
rSync_dcs = createHashMap;                                // "app:id" -> [key, class, side, pos, dir, up, vel, name, t, agl]
rSync_state = [0, []];
rSync_types = createHashMap;                              // DCS type -> [kind, classes, keywords, stand-ins]
rSync_resolved = createHashMap;                           // "DCS type|side" -> Arma class
rSync_clsSent = createHashMap;
rSync_acre = createHashMap;                               // app -> pilot proxy, see fn_acre.sqf
rSync_nextId = missionNamespace getVariable ["rSync_nextId", 0];
rSync_fallback = createHashMapFromArray [             // vanilla, always loaded; by side 0..3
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
    rSync_index = [];
    {
        private _c = configName _x;
        if (_c isKindOf "AllVehicles" && {!(_c isKindOf "CAManBase")}) then {
            private _k = [_c] call _kindOf;
            if (_k != "") then {
                rSync_index pushBack [toLower _c, toLower getText (_x >> "displayName"), [_k] call _group, getNumber (_x >> "side"), _c];
            };
        };
    } forEach ("getNumber (_x >> 'scope') == 2" configClasses (configFile >> "CfgVehicles"));
    diag_log format ["rSync: indexed %1 vehicle classes for model matching", count rSync_index];
};
private _resolve = {
    params ["_type", "_side"];
    private _rk = format ["%1|%2", _type, _side];
    private _hit = rSync_resolved getOrDefault [_rk, ""];
    if (_hit != "") exitWith {_hit};
    (rSync_types getOrDefault [_type, ["plane", [], [], []]]) params ["_kind", "_exact", "_keys", "_stand"];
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
        if (isNil "rSync_index") then {call _buildIndex};
        private _g = [_kind] call _group;
        private _m = rSync_index select {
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
        _c = (rSync_fallback getOrDefault [_kind, rSync_fallback get "plane"]) select ((_side max 0) min 3);
    };
    rSync_resolved set [_rk, _c];
    diag_log format ["rSync: DCS %1 (side %2) shown as %3", _type, _side, _c];
    _c
};
private _forget = {                                         // drop everything one app sent
    params ["_app"];
    private _p = _app + ":";
    {if ((_x find _p) == 0) then {rSync_dcs deleteAt _x}} forEach (keys rSync_dcs);
};

private _apps = 0;
private _nextPub = 0; private _nextSend = 0; private _nextStatus = 0;

while {true} do {
    // ---- what the apps sent
    for "_i" from 1 to 400 do {
        private _raw = ("rSync" callExtension ["poll", []]) select 0;
        if (_raw isEqualTo "") exitWith {};
        private _bar = _raw find "|";
        if (_bar < 1) then {continue};
        private _app = _raw select [0, _bar];
        private _a = parseSimpleArray (_raw select [_bar + 1]);
        if (_a isEqualTo []) then {continue};
        switch (_a select 0) do {
            case "u": {
                _a params ["", "_id", "_type", "_side", "_pos", "_dir", "_up", "_vel", ["_name", ""], ["_agl", 1000]];
                private _k = format ["%1:%2", _app, _id];
                rSync_dcs set [_k, [_k, [_type, _side] call _resolve, _side, _pos, _dir, _up, _vel, _name, call _now, _agl]];
            };
            case "type": {
                _a params ["", "_type", ["_kind", "plane"], ["_exact", []], ["_keys", []], ["_stand", []]];
                rSync_types set [_type, [_kind, _exact, _keys apply {toLower _x}, _stand]];
                private _p = _type + "|";
                {if ((_x find _p) == 0) then {rSync_resolved deleteAt _x}} forEach (keys rSync_resolved);
            };
            case "gone": {rSync_dcs deleteAt (format ["%1:%2", _app, _a select 1])};
            case "clear": {[_app] call _forget};
            case "bye": {[_app] call _forget; ["bye", [_app]] call rSync_fnc_acre; diag_log format ["rSync: app %1 left", _app]};
            case "acre_join";
            case "acre_freq";
            case "acre_rx": {["msg", [_app, _a]] call rSync_fnc_acre};
            case "join": {
                rSync_clsSent = createHashMap;            // the new app needs every class described again
                "rSync" callExtension ["send", [["hello", "rSync 0.3.0", worldName, missionName, call _now, _acre]]];
                diag_log format ["rSync: app %1 connected", _app];
            };
            case "hello": {diag_log format ["rSync: app %1 is %2", _app, _a]};
        };
    };

    // ---- DCS units nobody has updated for 20 s are gone
    private _t = call _now;
    {
        if (_t - (_y select 8) > 20) then {rSync_dcs deleteAt _x};
    } forEach +rSync_dcs;

    // ---- share them with every player, 10 times a second
    if (time > _nextPub) then {
        _nextPub = time + 0.1;
        rSync_state = [_t, values rSync_dcs];
        ["tick"] call rSync_fnc_acre;
        if (isMultiplayer) then {publicVariable "rSync_state"};
    };

    // ---- how many apps are connected
    if (time > _nextStatus) then {
        _nextStatus = time + 1;
        ["status"] call rSync_fnc_acre;
        _apps = (parseSimpleArray (("rSync" callExtension ["status", []]) select 0)) param [1, 0];
    };

    // ---- Arma's units to the apps, once a second (each vehicle once, with its crew inside)
    if (_apps > 0 && {time > _nextSend}) then {
        _nextSend = time + 1;
        private _done = [];
        private _sent = 0;
        {
            private _v = vehicle _x;
            if (!alive _x || {_v in _done} || {_x getVariable ["rSync_proxy", false]}) then {continue};
            _done pushBack _v;
            private _id = _v getVariable ["rSync_id", -1];
            if (_id < 0) then {
                rSync_nextId = rSync_nextId + 1;
                _id = rSync_nextId;
                _v setVariable ["rSync_id", _id];
            };
            private _cls = typeOf _v;
            private _kind = [_cls] call _kindOf;
            if (_kind == "") then {_kind = "car"};
            if !(_cls in rSync_clsSent) then {
                rSync_clsSent set [_cls, true];
                "rSync" callExtension ["send", [["cls", _cls, getText (configOf _v >> "displayName"), _kind,
                    [configOf _v, true] call BIS_fnc_returnParents]]];
            };
            private _side = [east, west, independent, civilian] find (side group _x);
            "rSync" callExtension ["send", [["a", _id, _kind, _side, getPosASL _v, getDir _v, _cls, name _x, isPlayer _x]]];
            _sent = _sent + 1;
        } forEach allUnits;
        "rSync" callExtension ["send", [["tick", _t, _sent]]];
    };

    sleep 0.05;
};
