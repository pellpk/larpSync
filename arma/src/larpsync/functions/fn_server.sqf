// starts the dll, reads what the apps send, and sends them arma's units
// side is 0 east, 1 west, 2 independent, 3 civilian, -1 other
sleep 1; // let init.sqf change the settings first
private _port = floor (missionNamespace getVariable ["larpSync_port", 50150]);
private _bind = ["127.0.0.1", "0.0.0.0"] select (missionNamespace getVariable ["larpSync_remote", false]);
private _key = missionNamespace getVariable ["larpSync_key", ""];
// the dll stays loaded after a #restart, so remember what we started it with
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
larpSync_dcs = createHashMap; // [key, class, side, pos, dir, up, vel, name, t, agl, health, dead, gear, afterburner, lights]
larpSync_state = [0, []];
larpSync_types = createHashMap; // dcs type to [kind, classes, keywords, stand-ins]
larpSync_resolved = createHashMap; // the arma class we picked for each dcs type
larpSync_clsSent = createHashMap;
larpSync_acre = createHashMap; // pilots' radio soldiers (fn_acre)
larpSync_nextId = missionNamespace getVariable ["larpSync_nextId", 0];
larpSync_fallback = createHashMapFromArray [ // vanilla stuff if nothing else is loaded, one for each side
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
private _group = { // kinds that are close enough to swap
    params ["_k"];
    if (_k in ["tank", "apc", "car", "static"]) then {"land"} else {_k}
};
private _buildIndex = { // every vehicle in the game, only made when we need it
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
    private _pick = { // first one thats loaded, try to match the side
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
private _forget = { // delete everything an app sent
    params ["_app"];
    private _p = _app + ":";
    {if ((_x find _p) == 0) then {larpSync_dcs deleteAt _x}} forEach (keys larpSync_dcs);
};

private _apps = 0;
private _nextPub = 0; private _nextSend = 0; private _nextStatus = 0; private _nextFast = 0; private _nextCombat = 0;
larpSync_movers = []; // vehicles to send fast updates for
larpSync_walkers = []; // same for infantry

while {true} do {
    // read what the apps sent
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
                if ((larpSync_dcs getOrDefault [_k, []]) param [11, false]) then {continue}; // already a wreck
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
                if !((larpSync_dcs getOrDefault [_k, []]) param [11, false]) then {larpSync_dcs deleteAt _k}; // leave wrecks for a bit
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
                larpSync_clsSent = createHashMap; // new app, so it needs all the classes again
                "larpSync" callExtension ["send", [["hello", _hello, worldName, missionName, call _now, _acre]]];
                diag_log format ["larpSync: app %1 connected", _app];
            };
            case "hello": {diag_log format ["larpSync: app %1 is %2", _app, _a]};
        };
    };

    // havent heard about it in 20 seconds? its gone
    private _t = call _now;
    {
        if (_t - (_y select 8) > 20) then {larpSync_dcs deleteAt _x};
    } forEach +larpSync_dcs;

    // pilots' radios, 10 times a second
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

    // how many apps are connected
    if (time > _nextStatus) then {
        _nextStatus = time + 1;
        ["status"] call larpSync_fnc_acre;
        _apps = (parseSimpleArray (("larpSync" callExtension ["status", []]) select 0)) param [1, 0];
    };

    // send arma's units, once a second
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
            // unconscious, so show him lying down in dcs
            private _down = _v == _x && {lifeState _x == "INCAPACITATED" || {_x getVariable ["ACE_isUnconscious", false]}};
            "larpSync" callExtension ["send", [["a", _id, _kind, _side, getPosASL _v, getDir _v, _cls, name _x, isPlayer _x, _down, velocity _v, (round ((damage _v) * 100)) / 100]]];
            if !(_kind in ["man", "plane", "heli", "boat", "static"]) then {_movers pushBack [_v, _id, _kind, _side, _cls]};
            if (_kind == "man") then {_walkers pushBack [_v, _id, _kind, _side, _cls]};
            _sent = _sent + 1;
        } forEach allUnits;
        // empty vehicles go on whatever side their config says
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
        // keep sending dead stuff for a few minutes so dcs shows the wreck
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

    // moving stuff gets sent 30 times a second
    if (_apps > 0 && {time > _nextFast}) then {
        _nextFast = (_nextFast + 1 / 30) max (time - 0.03);
        {
            _x params ["_v", "_id", "_kind", "_side", "_cls"];
            // send it once more when it stops, so it stops in dcs too
            private _moving = vectorMagnitude (velocity _v) > ([0.5, 0.2] select (_kind == "man"));
            if (!alive _v || {_kind == "man" && {vehicle _v != _v}} || {!_moving && {!(_v getVariable ["larpSync_moving", false])}}) then {continue};
            _v setVariable ["larpSync_moving", _moving];
            "larpSync" callExtension ["send", [["af", _id, _kind, _side, getPosASL _v, getDir _v, _cls, "", false, false, [[0, 0, 0], velocity _v] select _moving]]];
        } forEach (larpSync_movers + larpSync_walkers);
    };

    sleep 0.01;
};
