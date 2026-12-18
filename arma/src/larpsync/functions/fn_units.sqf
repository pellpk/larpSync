// dcs units as real arma ones, so ai can shoot them and they show up in ctab. only runs on the server
// dcs decides the damage, so arma hits get sent over there first
params ["_mode", ["_args", []]];

switch (_mode) do {

    case "init": {
        larpSync_units = createHashMap; // dcs key to [object, group, gun, wreck, shown position, shown dir, shown up]
        larpSync_airFiring = createHashMap; // true while its shooting (fn_combat sets this)
        larpSync_unitsAmmo = 0;
        addMissionEventHandler ["EachFrame", {["frame"] call larpSync_fnc_units}];
    };

    // drop flares
    case "cm": {
        _args params ["_v", ["_n", 1]];
        private _cm = _v getVariable "larpSync_cm";
        if (isNil "_cm") then {
            _cm = [];
            {
                private _turret = _x;
                {
                    if ("CMFlareLauncher" in ([configFile >> "CfgWeapons" >> _x, true] call BIS_fnc_returnParents)) exitWith {
                        private _modes = getArray (configFile >> "CfgWeapons" >> _x >> "modes");
                        private _fm = _modes param [0, "this"];
                        _cm = [_x, _turret, [_fm, _x] select (_fm == "this")];
                    };
                } forEach (_v weaponsTurret _turret);
                if (_cm isNotEqualTo []) exitWith {};
            } forEach ([[-1]] + allTurrets [_v, false]);
            _v setVariable ["larpSync_cm", _cm];
        };
        if (_cm isEqualTo []) exitWith {};
        _cm params ["_weapon", "_turret", "_fm"];
        private _u = [_v turretUnit _turret, driver _v] select (_turret isEqualTo [-1]);
        if (isNull _u) exitWith {};
        _v setVehicleAmmo 1;
        [_u, _weapon, _fm, _n] spawn {
            params ["_u", "_weapon", "_fm", "_n"];
            for "_i" from 1 to _n do {
                _u forceWeaponFire [_weapon, _fm];
                sleep 0.15;
            };
        };
    };

    case "gun": {
        _args params ["_v"];
        private _found = [];
        {
            private _turret = _x;
            {
                private _mag = (getArray (configFile >> "CfgWeapons" >> _x >> "magazines")) param [0, ""];
                private _a = configFile >> "CfgAmmo" >> getText (configFile >> "CfgMagazines" >> _mag >> "ammo");
                if ((getText (_a >> "simulation")) in ["shotBullet", "shotShell"] && {getNumber (_a >> "hit") >= 30}) exitWith {
                    private _modes = getArray (configFile >> "CfgWeapons" >> _x >> "modes");
                    private _fm = _modes param [0, "this"];
                    _found = [_x, _turret, [_fm, _x] select (_fm == "this")];
                };
            } forEach (_v weaponsTurret _turret);
            if (_found isNotEqualTo []) exitWith {};
        } forEach ([[-1]] + allTurrets [_v, false]);
        _found
    };

    case "frame": {
        if (isNil "larpSync_dcs") exitWith {};
        private _now = [time, serverTime] select isMultiplayer;
        private _dtf = diag_deltaTime;
        private _refill = time > larpSync_unitsAmmo;
        if (_refill) then {larpSync_unitsAmmo = time + 10};

        {
            private _key = _x;
            _y params ["_k", "_cls", "_side", "_pos", "_dir", "_up", "_vel", "_name", "_t", ["_agl", 1000], ["_life", 1], ["_dead", false], ["_gear", -1], ["_ab", 0], ["_lights", 0]];
            private _e = larpSync_units getOrDefault [_key, []];
            private _air = _cls isKindOf "Air";
            private _man = _cls isKindOf "CAManBase";

            // new unit
            if (_e isEqualTo []) then {
                if (_dead) then {continue};
                private _grp = createGroup [[east, west, independent, civilian] select ((_side max 0) min 3), true];
                private _o = objNull;
                if (_man) then {
                    _o = _grp createUnit [_cls, ASLToAGL _pos, [], 0, "CAN_COLLIDE"];
                } else {
                    _o = createVehicle [_cls, ASLToAGL _pos, [], 0, ["CAN_COLLIDE", "FLY"] select (_air && {_agl > 3})]; // its on the ground, so gear down
                    _o lock 2;
                    createVehicleCrew _o;
                    (crew _o) joinSilent _grp;
                };
                if (isNull _o) then {deleteGroup _grp; continue};
                _o setPosASL _pos;
                _o setVariable ["larpSync_proxy", true, true];
                _o setVariable ["larpSync_key", _key, true];
                _o setVariable ["cTab_groupId", _name, true];
                if (_name != "") then {_grp setGroupIdGlobal [_name]};
                _grp setBehaviourStrong "CARELESS";
                _grp setCombatMode "BLUE"; // only shoots when dcs does
                {
                    private _u = _x;
                    _u setVariable ["larpSync_proxy", true, true];
                    if (_u != _o) then {_u allowDamage false};
                    {_u disableAI _x} forEach ["MOVE", "PATH", "TARGET", "AUTOTARGET", "AUTOCOMBAT", "FSM", "ANIM", "RADIOPROTOCOL", "LIGHTS"];
                    _u setSpeaker "NoVoice"; // shut up
                    _u disableConversation true;
                    _u setVariable ["BIS_noCoreConversations", true, true];
                } forEach ([_o] + crew _o);
                if (!_man) then {
                    _o engineOn true;
                    _o setVehicleReportRemoteTargets false; // dont share what it sees
                };
                _o setVariable ["larpSync_air", _air];
                _o addEventHandler ["HandleDamage", {
                    params ["_o", "", "_dmg", "_source", "_ammo", "_hitIndex", "_instigator", "_hitPoint"];
                    private _old = [_o getHitIndex _hitIndex, damage _o] select (_hitIndex < 0);
                    // our own copy of a dcs weapon, dcs already did the damage
                    if (isNull _source && {isNull _instigator}) exitWith {_old};
                    if (_dmg <= _old || {_ammo == ""}) exitWith {_old};
                    private _key = _o getVariable ["larpSync_key", ""];
                    if (_o getVariable ["larpSync_air", false]) then {
                        // aircraft, send every hit (big explosions already got copied over)
                        if (_hitIndex < 0) then {
                            private _pw = larpSync_powerCache getOrDefault [_ammo, -1];
                            if (_pw < 0) then {_pw = [_ammo] call larpSync_fnc_combatPower; larpSync_powerCache set [_ammo, _pw]};
                            if (_pw <= 0) then {["report", ["hit", [_key, (_dmg - _old) * 4]]] call larpSync_fnc_combat};
                        };
                    } else {
                        // ground units, only tell dcs if it wouldve died
                        if (!(_o getVariable ["larpSync_killSent", false]) && {_dmg >= 0.95}
                            && {_hitIndex < 0 || {toLower _hitPoint in ["hithull", "hithead", "hitbody"]}}) then {
                            _o setVariable ["larpSync_killSent", true];
                            ["report", ["kill", [_key]]] call larpSync_fnc_combat;
                        };
                    };
                    _old
                }];
                _e = [_o, _grp, ["gun", [_o]] call larpSync_fnc_units, false, _pos];
                larpSync_units set [_key, _e];
            };

            _e params ["_o", "_grp", "_gun", "_wreck", "_shown"];
            if (_wreck) then {continue};

            // it died in dcs
            if (_dead || {!alive _o}) then {
                _e set [3, true];
                _o removeAllEventHandlers "HandleDamage";
                {_x allowDamage true} forEach ([_o] + crew _o);
                _o setDamage 1;
                larpSync_airFiring deleteAt _key;
                continue;
            };

            // smoke if its damaged
            private _dmg = ((1 - _life) * 0.9) min 0.9;
            if (!_man && {abs (_dmg - (_o getVariable ["larpSync_dmg", 0])) > 0.05}) then {
                _o setVariable ["larpSync_dmg", _dmg];
                _o setDamage [_dmg, false];
            };

            // move it to where dcs says it is, smoothly
            private _target = _pos vectorAdd (_vel vectorMultiply (((_now - _t) max 0) min 4));
            if (_air) then {
                // aircraft move every frame, and catch up over a few frames so they dont jump
                _shown = _shown vectorAdd (_vel vectorMultiply _dtf);
                _shown = if ((_shown distance _target) > 150) then {_target} else {
                    _shown vectorAdd ((_target vectorDiff _shown) vectorMultiply ((_dtf * 8) min 1))
                };
            } else {
                _shown = _shown vectorAdd (_vel vectorMultiply _dtf);
                _shown = if ((_shown distance _target) > 50) then {_target} else {
                    _shown vectorAdd ((_target vectorDiff _shown) vectorMultiply ((_dtf * 6) min 1))
                };
            };
            if (_agl < 15) then { // near the ground, so use arma's ground
                _shown = [_shown select 0, _shown select 1, (getTerrainHeightASL _shown) + (_agl max 0)];
            };
            _e set [4, _shown];
            if (_man) then {
                _o setPosASL _shown;
                _o setDir ((_dir select 0) atan2 (_dir select 1));
                _o setVelocity _vel;
            } else {
                // turn smoothly instead of snapping
                private _k = (_dtf * 12) min 1;
                private _sd = _e param [5, _dir];
                private _su = _e param [6, _up];
                _sd = vectorNormalized (_sd vectorAdd ((_dir vectorDiff _sd) vectorMultiply _k));
                _su = vectorNormalized (_su vectorAdd ((_up vectorDiff _su) vectorMultiply _k));
                if (_sd isEqualTo [0, 0, 0] || {_su isEqualTo [0, 0, 0]}) then {_sd = _dir; _su = _up};
                _e set [5, _sd];
                _e set [6, _su];
                // move it like normal so it doesnt look like a teleport
                _o setVelocityTransformation [_shown, _shown, _vel, _vel, _sd, _sd, _su, _su, 1];
            };
            if (_refill && {!_man}) then {_o setVehicleAmmo 1};

            // landing gear, ask again every few seconds because the ai likes to mess with it
            if (_air && {_gear >= 0} && {!isNull driver _o}) then {
                // start as soon as dcs does
                private _last = _o getVariable ["larpSync_gearLast", _gear];
                private _down = _o getVariable ["larpSync_gearDown", _gear > 0.5];
                if (_gear > 0.95 || {_gear > _last + 0.01}) then {_down = true};
                if (_gear < 0.05 || {_gear < _last - 0.01}) then {_down = false};
                _o setVariable ["larpSync_gearLast", _gear];
                if (_down isNotEqualTo (_o getVariable ["larpSync_gearDown", !_down]) || {time > (_o getVariable ["larpSync_gearAt", 0])}) then {
                    _o setVariable ["larpSync_gearDown", _down];
                    _o setVariable ["larpSync_gearAt", time + 4];
                    (driver _o) action [["LandGearUp", "LandGear"] select _down, _o];
                };
            };

            // lights
            if (_air && {_lights != (_o getVariable ["larpSync_lights", -1]) || {time > (_o getVariable ["larpSync_lightsAt", 0])}}) then {
                _o setVariable ["larpSync_lights", _lights];
                _o setVariable ["larpSync_lightsAt", time + 2];
                _o setCollisionLight ((_lights mod 2) == 1);
                _o setPilotLight (_lights >= 2);
            };

            // afterburner
            if (_air && {_o isKindOf "Plane"}) then {
                private _abOn = _ab > 0.3;
                if (_abOn isNotEqualTo (_o getVariable ["larpSync_ab", !_abOn]) || {time > (_o getVariable ["larpSync_abAt", 0])}) then {
                    _o setVariable ["larpSync_ab", _abOn];
                    _o setVariable ["larpSync_abAt", time + 1];
                    _o setAirplaneThrottle ([0.75, 1] select _abOn);
                };
            };

            // fire its gun
            if (_key in larpSync_airFiring && {_gun isNotEqualTo []}) then {
                _gun params ["_weapon", "_turret", "_fm"];
                private _u = [_o turretUnit _turret, driver _o] select (_turret isEqualTo [-1]);
                if (!isNull _u) then {_u forceWeaponFire [_weapon, _fm]};
            };
        } forEach larpSync_dcs;

        // gone from dcs, so delete it
        {
            if !(_x in larpSync_dcs) then {
                _y params ["_o", "_grp"];
                {if (_x != _o) then {deleteVehicle _x}} forEach crew _o;
                deleteVehicle _o;
                deleteGroup _grp;
                larpSync_units deleteAt _x;
                larpSync_airFiring deleteAt _x;
            };
        } forEach +larpSync_units;
    };
};
