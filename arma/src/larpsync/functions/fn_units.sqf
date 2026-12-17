/*
    larpSync units: DCS units as real Arma units (server only).

    Every DCS aircraft, vehicle and soldier on the map becomes a real Arma unit of the matching type, with an AI crew,
    that the server keeps where DCS says it is. Because they're real units on a real side:
        - Arma AI and players can see, lock and shoot them (air defence engages DCS jets, AT teams DCS tanks)
        - cTab tracks them on the BFT like any other friendly unit, under their DCS name
        - a DCS jet firing its gun fires its Arma copy's own gun (same rate, rounds, sound, tracers)

    Who decides damage: DCS owns its units. Arma hits on them are passed to DCS, and DCS's result (health, death)
    comes back and is shown here. Aircraft: every hit is passed on as damage. Ground units and soldiers: DCS scripts
    can't apply exact damage, so a hit is passed on once the Arma copy would have been destroyed by it, as a kill.
    Explosions larpSync itself makes for DCS weapons never count here (DCS already decided those).

    Called as [mode, args] call larpSync_fnc_units:
        "init"     server, postInit
        "frame"    server, every frame: create/move/remove, guns
        "gun"      any: [vehicle] -> [weapon, turret path, fire mode] of its main gun, or [] if none
*/
params ["_mode", ["_args", []]];

switch (_mode) do {

    case "init": {
        larpSync_units = createHashMap;        // DCS key -> [object, group, gun, wreck, shown position, shown dir, shown up]
        larpSync_airFiring = createHashMap;    // DCS key -> true while its gun is firing (set by fn_combat)
        larpSync_unitsAmmo = 0;
        addMissionEventHandler ["EachFrame", {["frame"] call larpSync_fnc_units}];
    };

    // drop countermeasures from an aircraft's own launcher: [vehicle, how many]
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

            // ---- new: a real unit (vehicles with an AI crew) on the DCS unit's side
            if (_e isEqualTo []) then {
                if (_dead) then {continue};
                private _grp = createGroup [[east, west, independent, civilian] select ((_side max 0) min 3), true];
                private _o = objNull;
                if (_man) then {
                    _o = _grp createUnit [_cls, ASLToAGL _pos, [], 0, "CAN_COLLIDE"];
                } else {
                    _o = createVehicle [_cls, ASLToAGL _pos, [], 0, ["CAN_COLLIDE", "FLY"] select (_air && {_agl > 3})];   // on the ground: gear already down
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
                _grp setCombatMode "BLUE";                    // never shoots on its own; DCS decides
                {
                    private _u = _x;
                    _u setVariable ["larpSync_proxy", true, true];
                    if (_u != _o) then {_u allowDamage false};
                    {_u disableAI _x} forEach ["MOVE", "PATH", "TARGET", "AUTOTARGET", "AUTOCOMBAT", "FSM", "ANIM", "RADIOPROTOCOL", "LIGHTS"];
                    _u setSpeaker "NoVoice";                  // no callouts or chat from copies of DCS units
                    _u disableConversation true;
                    _u setVariable ["BIS_noCoreConversations", true, true];
                } forEach ([_o] + crew _o);
                if (!_man) then {
                    _o engineOn true;
                    _o setVehicleReportRemoteTargets false;   // what its sensors see isn't shared with the side
                };
                _o setVariable ["larpSync_air", _air];
                _o addEventHandler ["HandleDamage", {
                    params ["_o", "", "_dmg", "_source", "_ammo", "_hitIndex", "_instigator", "_hitPoint"];
                    private _old = [_o getHitIndex _hitIndex, damage _o] select (_hitIndex < 0);
                    // larpSync's own copies of DCS weapons: DCS already decided what those did
                    if (isNull _source && {isNull _instigator}) exitWith {_old};
                    if (_dmg <= _old || {_ammo == ""}) exitWith {_old};
                    private _key = _o getVariable ["larpSync_key", ""];
                    if (_o getVariable ["larpSync_air", false]) then {
                        // aircraft: every hit, unless it was an explosion big enough to have been copied into DCS
                        if (_hitIndex < 0) then {
                            private _pw = larpSync_powerCache getOrDefault [_ammo, -1];
                            if (_pw < 0) then {_pw = [_ammo] call larpSync_fnc_combatPower; larpSync_powerCache set [_ammo, _pw]};
                            if (_pw <= 0) then {["report", ["hit", [_key, (_dmg - _old) * 4]]] call larpSync_fnc_combat};
                        };
                    } else {
                        // ground units and soldiers: a kill once Arma would have destroyed it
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

            // ---- destroyed in DCS: a wreck / body here (aircraft fall)
            if (_dead || {!alive _o}) then {
                _e set [3, true];
                _o removeAllEventHandlers "HandleDamage";
                {_x allowDamage true} forEach ([_o] + crew _o);
                _o setDamage 1;
                larpSync_airFiring deleteAt _key;
                continue;
            };

            // ---- damaged in DCS: smoke/fire on the model
            private _dmg = ((1 - _life) * 0.9) min 0.9;
            if (!_man && {abs (_dmg - (_o getVariable ["larpSync_dmg", 0])) > 0.05}) then {
                _o setVariable ["larpSync_dmg", _dmg];
                _o setDamage [_dmg, false];
            };

            // ---- follow DCS: last known position carried along its velocity, eased so nothing jumps
            private _target = _pos vectorAdd (_vel vectorMultiply (((_now - _t) max 0) min 4));
            if (_air) then {
                // aircraft: carried along their speed every frame, and any gap to where DCS says they are is closed
                // over a few frames instead of in one jump each time an update arrives (10 a second)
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
            if (_agl < 15) then {                           // on or near the ground: follow Arma's ground, not DCS's
                _shown = [_shown select 0, _shown select 1, (getTerrainHeightASL _shown) + (_agl max 0)];
            };
            _e set [4, _shown];
            if (_man) then {
                _o setPosASL _shown;
                _o setDir ((_dir select 0) atan2 (_dir select 1));
                _o setVelocity _vel;
            } else {
                // turn smoothly toward DCS's attitude rather than snapping to it on every update
                private _k = (_dtf * 12) min 1;
                private _sd = _e param [5, _dir];
                private _su = _e param [6, _up];
                _sd = vectorNormalized (_sd vectorAdd ((_dir vectorDiff _sd) vectorMultiply _k));
                _su = vectorNormalized (_su vectorAdd ((_up vectorDiff _su) vectorMultiply _k));
                if (_sd isEqualTo [0, 0, 0] || {_su isEqualTo [0, 0, 0]}) then {_sd = _dir; _su = _up};
                _e set [5, _sd];
                _e set [6, _su];
                // one movement step the engine (and every player's PC) treats as normal motion, not a teleport
                _o setVelocityTransformation [_shown, _shown, _vel, _vel, _sd, _sd, _su, _su, 1];
            };
            if (_refill && {!_man}) then {_o setVehicleAmmo 1};

            // ---- landing gear follows DCS (asked again every few seconds, in case the AI pilot moved it)
            if (_air && {_gear >= 0} && {!isNull driver _o}) then {
                // start moving it as soon as DCS does, not when DCS is halfway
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

            // ---- lights follow DCS
            if (_air && {_lights != (_o getVariable ["larpSync_lights", -1]) || {time > (_o getVariable ["larpSync_lightsAt", 0])}}) then {
                _o setVariable ["larpSync_lights", _lights];
                _o setVariable ["larpSync_lightsAt", time + 2];
                _o setCollisionLight ((_lights mod 2) == 1);
                _o setPilotLight (_lights >= 2);
            };

            // ---- afterburner follows DCS: full throttle lights it on Arma jets that have one
            if (_air && {_o isKindOf "Plane"}) then {
                private _abOn = _ab > 0.3;
                if (_abOn isNotEqualTo (_o getVariable ["larpSync_ab", !_abOn]) || {time > (_o getVariable ["larpSync_abAt", 0])}) then {
                    _o setVariable ["larpSync_ab", _abOn];
                    _o setVariable ["larpSync_abAt", time + 1];
                    _o setAirplaneThrottle ([0.75, 1] select _abOn);
                };
            };

            // ---- gun: the aircraft's own gun, fired the way a player's trigger does
            if (_key in larpSync_airFiring && {_gun isNotEqualTo []}) then {
                _gun params ["_weapon", "_turret", "_fm"];
                private _u = [_o turretUnit _turret, driver _o] select (_turret isEqualTo [-1]);
                if (!isNull _u) then {_u forceWeaponFire [_weapon, _fm]};
            };
        } forEach larpSync_dcs;

        // ---- gone from DCS (or the wreck timed out): remove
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
