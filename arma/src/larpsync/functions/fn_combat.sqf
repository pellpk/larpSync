// all the weapons, damage, lasers and smoke going between dcs and arma
params ["_mode", ["_args", []]];

switch (_mode) do {

    case "init": {
        larpSync_powerCache = createHashMap;
        // only the shooter's pc reports it, so we dont get it twice
        if (isNil "larpSync_projectileEH") then {
            larpSync_projectileEH = addMissionEventHandler ["ProjectileCreated", {
                private _p = _this;
                private _parents = getShotParents _p;
                if (_parents isEqualTo [] || {isNull (_parents select 0)} || {!local (_parents select 0)}) exitWith {};
                private _ammo = typeOf _p;
                private _pw = larpSync_powerCache getOrDefault [_ammo, -1];
                if (_pw < 0) then {_pw = [_ammo] call larpSync_fnc_combatPower; larpSync_powerCache set [_ammo, _pw]};
                if (_pw <= 0) exitWith {};
                _p setVariable ["larpSync_power", _pw];
                _p addEventHandler ["Explode", {
                    params ["_p", "_pos"];
                    ["report", ["boom", [_pos, _p getVariable ["larpSync_power", 3]]]] call larpSync_fnc_combat;
                }];
            }];
        };
        if (isServer) then {
            larpSync_weap = [time, []]; // dcs weapons in the air
            larpSync_wammo = createHashMap; // dcs weapon to arma ammo, "" if we dont have one
            larpSync_byId = createHashMap; // id to arma unit
            larpSync_guns = createHashMap; // unit id to [calibre, rounds per second, carry]
            larpSync_wstate = [0, [], []]; // what we send to players
            larpSync_boomCount = 0;
            larpSync_hitAcc = createHashMap; // gun damage we havent sent yet
            larpSync_nextHits = 0;
            larpSync_nextScan = 0;
            larpSync_nextSmoke = 0;
            larpSync_strobes = [];
            larpSync_nextStrobeScan = 0;
            larpSync_nextStrobe = 0;
            larpSync_strobesSent = [];
            larpSync_lzSent = false;
            larpSync_dcsBlasts = []; // dcs weapons that blew up in the last 30 seconds
            larpSync_strafe = []; // dcs gun runs in the last 10 seconds
            larpSync_strafeAt = 0;
            "larpSync_report" addPublicVariableEventHandler {["report", _this select 1] call larpSync_fnc_combat};
        };
    };

    case "report": {
        if (!isServer) exitWith {
            larpSync_report = _args;
            publicVariableServer "larpSync_report";
        };
        _args params ["_what", "_data"];
        switch (_what) do {
            case "boom": {
                _data params ["_pos", "_pw"];
                if (larpSync_boomCount > 40) exitWith {}; // 40 a second max
                larpSync_boomCount = larpSync_boomCount + 1;
                private _agl = (_pos select 2) - (getTerrainHeightASL _pos);
                "larpSync" callExtension ["send", [["boom", _pos, _agl max 0, _pw]]];
            };
            case "hit": {
                _data params ["_key", "_pw"];
                larpSync_hitAcc set [_key, (larpSync_hitAcc getOrDefault [_key, 0]) + _pw];
            };
            case "kill": {
                _data params ["_key"];
                "larpSync" callExtension ["send", [["kill", _key select [(_key find ":") + 1]]]];
            };
        };
    };

    case "msg": {
        _args params ["_app", "_a"];
        switch (_a select 0) do {
            case "wtype": {
                _a params ["", "_type", ["_list", []]];
                private _i = _list findIf {isClass (configFile >> "CfgAmmo" >> _x)};
                larpSync_wammo set [_type, ["", _list select _i] select (_i >= 0)];
            };
            case "wl": {
                larpSync_weap = [time, (_a select 1) apply {
                    _x params ["_id", "_cat", "_pos", "_vel", "_dir", ["_type", ""]];
                    [_id, _cat, _pos, _vel, _dir, larpSync_wammo getOrDefault [_type, ""], _app]
                }];
            };
            case "wx": {
                _a params ["", "_id", "_cat", "_kg", "_pos", "_agl", "_vel", ["_smoke", false], ["_type", ""], ["_target", -1], ["_dcsTarget", ""]];
                // the ground isnt the same height in both games, so move the hit onto arma's ground
                _pos = [_pos select 0, _pos select 1, (getTerrainHeightASL _pos) + ((_agl max 0) min 5000)];
                // find the arma weapon, or something that blows up about the same
                private _ammo = larpSync_wammo getOrDefault [_type, ""];
                if (_ammo == "") then {_ammo = switch (true) do {
                    case (_kg <= 0): {["Rocket_04_HE_F", "Missile_AGM_02_F", "Rocket_04_HE_F", "Bo_Mk82"] select ((_cat max 0) min 3)};
                    case (_kg < 3): {"Rocket_04_HE_F"};
                    case (_kg < 30): {"Missile_AGM_02_F"};
                    case (_kg < 60): {"larpSync_Bomb_250"};
                    case (_kg < 150): {"Bo_Mk82"};
                    case (_kg < 300): {"larpSync_Bomb_1000"};
                    default {"larpSync_Bomb_2000"};
                }};
                // spawn it just before the target so it actually hits it
                private _speed = (vectorMagnitude _vel) max 150;
                private _d = [[0, 0, -1], vectorNormalized _vel] select (vectorMagnitude _vel > 1);
                private _aim = _pos;
                private _t = larpSync_byId getOrDefault [_target, objNull];
                if (isNull _t && {_dcsTarget != ""} && {!isNil "larpSync_units"}) then {
                    // it hit a dcs unit, so aim at our copy of it
                    private _tail = ":" + _dcsTarget;
                    private _n = count _tail;
                    {
                        if (count _x > _n && {(_x select [count _x - _n]) == _tail}) exitWith {_t = _y select 0};
                    } forEach larpSync_units;
                };
                if (!isNull _t && {alive _t} && {(_t distance2D _pos) < 30}) then {
                    _aim = AGLToASL (_t modelToWorld (boundingCenter _t));
                };
                // remember where it went off, in case dcs says it killed something
                private _r = [12, 6 + 3 * (_kg ^ (1 / 3))] select (_kg > 0);
                larpSync_dcsBlasts pushBack [time, _aim, _r];
                private _from = _aim vectorDiff (_d vectorMultiply 8);
                private _b = createVehicle [_ammo, [0, 0, 3000], [], 0, "CAN_COLLIDE"];
                _b setVariable ["larpSync_dcs", true];
                _b setPosASL _from;
                _b setVectorDir _d;
                _b setVelocity (_d vectorMultiply _speed);
                // missed somehow? just blow it up where dcs said
                [_b, _aim] spawn {
                    params ["_b", "_aim"];
                    sleep 0.4;
                    if (!isNull _b) then {_b setPosASL _aim; triggerAmmo _b};
                };
                if (_smoke) then {
                    private _s = createVehicle ["SmokeShellArty", [0, 0, 3000], [], 0, "CAN_COLLIDE"];
                    _s setVariable ["larpSync_dcs", true];
                    _s setPosASL _pos;
                };
            };
            case "guns": {
                private _now = createHashMap;
                {
                    _x params ["_id", ["_cal", 20], ["_rps", 50]];
                    private _old = larpSync_guns getOrDefault [_id, [0, 0, 0]];
                    _now set [_id, [_cal, _rps, _old select 2]];
                } forEach (_a select 1);
                larpSync_guns = _now;
            };
            case "dk": {
                private _id = parseNumber (_a select 1);
                private _o = larpSync_byId getOrDefault [_id, objNull];
                if (isNull _o || {!alive _o}) exitWith {};
                private _p = getPosASL _o;
                private _why = "";
                if ((larpSync_dcsBlasts findIf {time - (_x select 0) < 15 && {(_p distance (_x select 1)) < (_x select 2)}}) >= 0) then {
                    _why = "a DCS weapon went off next to it";
                } else {
                    private _i = larpSync_strafe findIf {
                        _x params ["_t", "_from", "_fwd"];
                        private _rel = _p vectorDiff _from;
                        private _along = _rel vectorDotProduct _fwd;
                        time - _t < 10 && {_along > 0} && {_along < 3000}
                            && {(vectorMagnitude (_rel vectorDiff (_fwd vectorMultiply _along))) < 25}
                    };
                    if (_i >= 0) then {_why = "a DCS gun run went over it"};
                };
                if (_why == "") exitWith {};
                diag_log format ["larpSync: %1 died in DCS and %2, so it dies here too", typeOf _o, _why];
                {_x setDamage 1} forEach (crew _o);
                _o setDamage 1;
            };
            case "dead": {
                private _tail = ":" + (_a select 1);
                private _n = count _tail;
                {
                    if (count _x > _n && {(_x select [count _x - _n]) == _tail}) then {
                        _y set [11, true]; // its a wreck
                        _y set [8, ([time, serverTime] select isMultiplayer) + 100]; // keep it for 2 minutes
                    };
                } forEach larpSync_dcs;
            };
        };
    };

    case "tick": {
        private _now = [time, serverTime] select isMultiplayer;
        larpSync_boomCount = 0 max (larpSync_boomCount - 2);

        // real aircraft fire their own gun (fn_air), everything else gets fake bullets and a fake sound
        private _firing = [];
        private _airFiring = createHashMap;
        private _logStrafe = time > larpSync_strafeAt;
        if (_logStrafe) then {
            larpSync_strafeAt = time + 0.2;
            larpSync_strafe = larpSync_strafe select {time - (_x select 0) < 10};
            larpSync_dcsBlasts = larpSync_dcsBlasts select {time - (_x select 0) < 30};
        };
        {
            private _id = _x;
            _y params ["_cal", "_rps", "_carry"];
            private _tail = ":" + _id;
            private _n = count _tail;
            private _e = [];
            {if (count _x > _n && {(_x select [count _x - _n]) == _tail}) exitWith {_e = _y}} forEach larpSync_dcs;
            if (_e isEqualTo []) then {continue};
            if (_logStrafe) then {larpSync_strafe pushBack [time, _e select 3, vectorNormalized (_e select 4)]};
            if ((_e select 0) in larpSync_units) then {_airFiring set [_e select 0, true]; continue};
            _firing pushBack [_e select 0, _cal];
            _e params ["", "", "", "_pos", "_dir", "_up", "_vel", "", "_t"];
            private _ammo = ["B_20mm", "Gatling_30mm_HE_Plane_CAS_01_F"] select (_cal >= 27);
            // every single round would kill the network, so max 20 a second with the same damage
            private _spawn = (_rps min 20) * 0.05 + _carry;
            private _count = floor _spawn;
            _y set [2, _spawn - _count];
            private _at = _pos vectorAdd (_vel vectorMultiply ((_now - _t) max 0 min 1));
            private _muzzle = _at vectorAdd (_dir vectorMultiply 9);
            for "_i" from 1 to _count do {
                private _d = vectorNormalized (_dir vectorAdd [random 0.012 - 0.006, random 0.012 - 0.006, random 0.012 - 0.006]);
                private _b = createVehicle [_ammo, [0, 0, 3000], [], 0, "CAN_COLLIDE"];
                _b setVariable ["larpSync_dcs", true];
                _b setPosASL _muzzle;
                _b setVectorDir _d;
                _b setVelocity (_vel vectorAdd (_d vectorMultiply 1000));
            };
        } forEach larpSync_guns;
        larpSync_airFiring = _airFiring;

        // add up gun hits on helicopters, and send them when its enough for a boom
        if (time > larpSync_nextHits) then {
            larpSync_nextHits = time + 0.5;
            {
                if (_y >= 0.3) then {
                    "larpSync" callExtension ["send", [["hitd", _x select [(_x find ":") + 1], _y]]];
                    larpSync_hitAcc deleteAt _x;
                };
            } forEach +larpSync_hitAcc;
        };

        // tell every player about dcs weapons and guns, 10 times a second
        if (_now - (larpSync_wstate select 0) >= 0.1) then {
            private _w = [[], larpSync_weap select 1] select (time - (larpSync_weap select 0) < 2);
            larpSync_wstate = [_now, _w, _firing];
            if (isMultiplayer) then {publicVariable "larpSync_wstate"};
        };

        // send ir strobes to dcs
        if (time > larpSync_nextStrobeScan) then {
            larpSync_nextStrobeScan = time + 2;
            larpSync_strobes = [];
            {
                if (isClass (configFile >> (_x select 0) >> (_x select 1))) then {larpSync_strobes append (allMissionObjects (_x select 1))};
            } forEach [["CfgVehicles", "ACE_IR_Strobe_Effect"], ["CfgVehicles", "NVG_TargetBase"], ["CfgAmmo", "IRStrobeBase"]];
        };
        if (time > larpSync_nextStrobe) then {
            larpSync_nextStrobe = time + 0.25;
            private _list = [];
            {
                if (isNull _x || {count _list >= 60}) then {continue};
                private _on = attachedTo _x;
                private _p = getPosASL _x;
                private _id = [vehicle _on getVariable ["larpSync_id", -1], -1] select (isNull _on);
                _list pushBack [netId _x + str (_forEachIndex), _id, (round ((_p select 0) * 10)) / 10, (round ((_p select 1) * 10)) / 10,
                    (round (((_p select 2) - (getTerrainHeightASL _p)) * 10)) / 10];
            } forEach larpSync_strobes;
            if (_list isNotEqualTo larpSync_strobesSent) then {
                larpSync_strobesSent = _list;
                "larpSync" callExtension ["send", [["st", _list]]];
            };
        };

        // send smoke to dcs
        if (time > larpSync_nextSmoke) then {
            larpSync_nextSmoke = time + 2;
            {
                if !(_x getVariable ["larpSync_sent", false]) then {
                    _x setVariable ["larpSync_sent", true];
                    if (_x getVariable ["larpSync_dcs", false]) then {continue};
                    private _c = toLower typeOf _x;
                    private _colour = switch (true) do {
                        case ("green" in _c): {0};
                        case ("red" in _c): {1};
                        case ("orange" in _c || {"yellow" in _c}): {3};
                        case ("blue" in _c || {"purple" in _c}): {4};
                        default {2};
                    };
                    "larpSync" callExtension ["send", [["smoke", getPosASL _x, _colour]]];
                };
            } forEach (allMissionObjects "SmokeShell");
        };
    };

    case "lasers": {
        // send lasers to dcs, 30 times a second so they move smoothly
        if (time > larpSync_nextScan) then {
            larpSync_nextScan = (larpSync_nextScan + 1 / 30) max (time - 0.03);
            private _list = [];
            private _ace = isClass (configFile >> "CfgPatches" >> "ace_laser");
            {
                private _u = _x;
                private _lt = laserTarget _u;
                if (!isNull _lt) then {
                    private _v = vehicle _u;
                    private _code = [1688, _v getVariable ["ace_laser_code", _u getVariable ["ace_laser_code", 1111]]] select _ace;
                    _list pushBack [format ["L%1", netId _u], 0, eyePos _u, getPosASL _lt, _code,
                        (_v getVariable ["larpSync_id", _u getVariable ["larpSync_id", -1]])];
                };
                // ir pointers, either arma's own or the IZLID (which is a pistol for some reason)
                private _irOn = isPlayer _u && {_u isIRLaserOn (currentWeapon _u)};
                if (!_irOn && {isPlayer _u} && {currentWeapon _u == "WORM_IZLIDB"} && {_u getVariable ["WORM_IZLID_hasLaserOn", false]}) then {
                    _irOn = true;
                    if (currentWeaponMode _u == "Pulse") then {
                        private _t0 = _u getVariable ["WORM_IZLID_laserStartTime", -1];
                        if (_t0 >= 0 && {((([time, serverTime] select isMultiplayer) - _t0) mod 1.5) >= 1}) then {_irOn = false};
                    };
                };
                if (_irOn) then {
                    private _from = eyePos _u;
                    private _to = _from vectorAdd ((_u weaponDirection (currentWeapon _u)) vectorMultiply 3000);
                    private _hit = lineIntersectsSurfaces [_from, _to, _u, vehicle _u, true, 1, "VIEW", "FIRE"];
                    private _pt = if (_hit isEqualTo []) then {terrainIntersectAtASL [_from, _to]} else {(_hit select 0) select 0};
                    if (_pt isEqualTo [0, 0, 0]) then {_pt = _to}; // they're pointing at the sky
                    _list pushBack [format ["I%1", netId _u], 1, _from, _pt, 0, (vehicle _u) getVariable ["larpSync_id", -1]];
                };
            } forEach allUnits;
            {
                private _lt = laserTarget [_x, [0]];
                if (!isNull _lt) then {
                    private _code = [1688, _x getVariable ["ace_laser_code", 1111]] select _ace;
                    _list pushBack [format ["L%1", netId _x], 0, getPosASL _x, getPosASL _lt, _code, _x getVariable ["larpSync_id", -1]];
                };
            } forEach allUnitsUAV;
            // gunners lasing from vehicles
            {
                private _v = _x;
                if !(_v in allUnitsUAV) then {
                    {
                        private _lt = laserTarget [_v, _x];
                        if (!isNull _lt) then {
                            private _code = [1688, _v getVariable ["ace_laser_code", 1111]] select _ace;
                            _list pushBack [format ["L%1_%2", netId _v, _x joinString "_"], 0, getPosASL _v, getPosASL _lt, _code,
                                _v getVariable ["larpSync_id", -1]];
                        };
                    } forEach (allTurrets [_v, false]);
                };
            } forEach (vehicles select {alive _x && {(crew _x) findIf {isPlayer _x} > -1}});
            // send an empty list when they stop, so dcs removes them
            if (_list isNotEqualTo [] || {larpSync_lzSent}) then {
                "larpSync" callExtension ["send", [["lz", _list]]];
            };
            larpSync_lzSent = _list isNotEqualTo [];
        };
    };

    case "proxy": {
        _args params ["_key", "_o"];
        // hits on dcs helicopters go to the server, then to dcs
        if (_o isKindOf "Helicopter") then {
            _o setVariable ["larpSync_key", _key];
            _o addEventHandler ["HitPart", {
                private _total = 0;
                private _o = objNull;
                {
                    _x params ["_target", "_shooter", "", "", "", "", "_ammo"];
                    if (local _shooter || {local (vehicle _shooter)}) then {
                        _o = _target;
                        _total = _total + ((_ammo param [0, 0]) / 400);
                    };
                } forEach _this;
                if (_total > 0) then {
                    ["report", ["hit", [_o getVariable ["larpSync_key", ""], _total]]] call larpSync_fnc_combat;
                };
            }];
        };
    };

    case "draw": {
        private _st = missionNamespace getVariable ["larpSync_wstate", [0, [], []]];
        _st params ["_t", "_weapons", "_firing"];
        private _now = [time, serverTime] select isMultiplayer;
        private _dt = (_now - _t) max 0 min 1;

        // show dcs weapons flying
        if (isNil "larpSync_wmodels") then {larpSync_wmodels = createHashMap};
        private _seen = createHashMap;
        {
            _x params ["_id", "_cat", "_pos", "_vel", "_dir", ["_wammo", ""], ["_app", ""]];
            private _key = format ["%1:%2", _app, _id];
            _seen set [_key, true];
            private _o = larpSync_wmodels getOrDefault [_key, objNull];
            if (isNull _o) then {
                private _ammo = [_wammo, ["Missile_AGM_02_F", "Missile_AGM_02_F", "Rocket_04_HE_F", "Bo_Mk82"] select ((_cat max 0) min 3)] select (_wammo == "");
                private _model = getText (configFile >> "CfgAmmo" >> _ammo >> "model");
                if (_model == "") then {
                    _model = getText (configFile >> "CfgAmmo" >> (["Missile_AGM_02_F", "Missile_AGM_02_F", "Rocket_04_HE_F", "Bo_Mk82"] select ((_cat max 0) min 3)) >> "model");
                };
                if !(".p3d" in toLower _model) then {_model = _model + ".p3d"};
                _o = createSimpleObject [_model, _pos, true];
                _o setVariable ["larpSync_cat", _cat];
                larpSync_wmodels set [_key, _o];
            };
            private _p = _pos vectorAdd (_vel vectorMultiply _dt);
            _o setPosASL _p;
            private _d = [_dir, vectorNormalized _vel] select (vectorMagnitude _vel > 5);
            private _up = (_d vectorCrossProduct [0, 0, 1]) vectorCrossProduct _d;
            if (vectorMagnitude _up < 0.01) then {_up = [0, 1, 0]};
            _o setVectorDirAndUp [_d, vectorNormalized _up];
            if (_cat in [1, 2]) then { // smoke trail
                drop [["\A3\data_f\ParticleEffects\Universal\Universal", 16, 7, 48], "", "Billboard", 1, 3,
                    _p vectorDiff (_d vectorMultiply 2), [0, 0, 0.5], 0, 1.275, 1, 0, [1, 4],
                    [[0.8, 0.8, 0.8, 0.5], [0.9, 0.9, 0.9, 0]], [1], 0, 0, "", "", ""];
            };
        } forEach _weapons;
        {
            if !(_x in _seen) then {deleteVehicle (larpSync_wmodels get _x); larpSync_wmodels deleteAt _x};
        } forEach (keys larpSync_wmodels);

        // gun sound and muzzle flash
        if (isNil "larpSync_gunNext") then {larpSync_gunNext = createHashMap; larpSync_soundQueue = []; larpSync_gunSounds = createHashMap};
        {
            _x params ["_key", "_cal"];
            private _e = (missionNamespace getVariable ["larpSync_proxies", createHashMap]) getOrDefault [_key, []];
            private _o = _e param [0, objNull];
            if (isNull _o) then {continue};
            private _muzzle = (getPosASL _o) vectorAdd ((vectorDir _o) vectorMultiply 9);
            drop [["\A3\data_f\ParticleEffects\Universal\Universal", 16, 13, 1], "", "Billboard", 1, 0.04,
                _muzzle, [0, 0, 0], 0, 1.275, 1, 0, [2.5, 4], [[1, 0.8, 0.5, 1], [1, 0.5, 0.2, 0]], [1], 0, 0, "", "", ""];
            private _snd = larpSync_gunSounds getOrDefault [typeOf _o + str _cal, []];
            if (_snd isEqualTo []) then {
                _snd = [typeOf _o, _cal] call larpSync_fnc_combatGunSound;
                larpSync_gunSounds set [typeOf _o + str _cal, _snd];
            };
            _snd params ["_files", "_every"];
            if (_files isEqualTo []) then {continue};
            if (time >= (larpSync_gunNext getOrDefault [_key, 0])) then {
                larpSync_gunNext set [_key, time + _every];
                private _delay = (positionCameraToWorld [0, 0, 0]) distance (ASLToAGL _muzzle) / 343;
                larpSync_soundQueue pushBack [time + _delay, selectRandom _files, _muzzle];
            };
        } forEach _firing;
        if (larpSync_soundQueue isNotEqualTo []) then {
            private _later = [];
            {
                _x params ["_at", "_file", "_pos"];
                if (time >= _at) then {
                    playSound3D [_file, objNull, false, _pos, 5, 1, 4000, 0, true];
                } else {_later pushBack _x};
            } forEach larpSync_soundQueue;
            larpSync_soundQueue = _later;
        };
    };
};
