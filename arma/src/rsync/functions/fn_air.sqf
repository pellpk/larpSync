/*
    rSync air: DCS aircraft as real Arma aircraft (server only).

    Every DCS plane/helicopter becomes a real, crewed Arma vehicle of the matching type that the server keeps exactly
    where DCS says it is. Because it's a real vehicle on a real side:
        - Arma AI (air defence, AA soldiers, other aircraft) can see, lock and shoot it
        - damage to it goes to DCS instead of breaking the Arma copy
        - cTab tracks it on the BFT like any other friendly aircraft, under its DCS callsign
        - when the DCS pilot fires his gun, the Arma copy fires its own gun (same rate, rounds, sound, tracers)

    Called as [mode, args] call rSync_fnc_air:
        "init"     server, postInit
        "frame"    server, every frame: create/move/remove the aircraft, fire guns
        "fire"     server: [DCS key, firing]  start/stop the gun
        "gun"      any: [vehicle] -> [weapon, turret path, fire mode] of its main gun, or [] if none
*/
params ["_mode", ["_args", []]];

switch (_mode) do {

    case "init": {
        rSync_air = createHashMap;          // DCS key -> [vehicle, group, [weapon, turret, mode], dead]
        rSync_airFiring = createHashMap;    // DCS key -> true while its gun is firing
        rSync_airAmmo = 0;
        addMissionEventHandler ["EachFrame", {["frame"] call rSync_fnc_air}];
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

    case "fire": {
        _args params ["_key", "_on"];
        if (_on) then {rSync_airFiring set [_key, true]} else {rSync_airFiring deleteAt _key};
    };

    case "frame": {
        if (isNil "rSync_dcs") exitWith {};
        private _now = [time, serverTime] select isMultiplayer;
        private _refill = time > rSync_airAmmo;
        if (_refill) then {rSync_airAmmo = time + 10};

        {
            private _key = _x;
            _y params ["_k", "_cls", "_side", "_pos", "_dir", "_up", "_vel", "_name", "_t", ["_agl", 1000], ["_life", 1], ["_dead", false]];
            if !(_cls isKindOf "Air") then {continue};
            private _e = rSync_air getOrDefault [_key, []];

            // ---- new: a real crewed aircraft on the DCS unit's side
            if (_e isEqualTo []) then {
                if (_dead) then {continue};
                private _v = createVehicle [_cls, ASLToAGL _pos, [], 0, "FLY"];
                _v setPosASL _pos;
                _v setVariable ["rSync_proxy", true, true];
                _v setVariable ["rSync_key", _key, true];
                _v setVariable ["cTab_groupId", _name, true];
                _v lock 2;
                createVehicleCrew _v;
                private _grp = createGroup [[east, west, independent, civilian] select ((_side max 0) min 3), true];
                (crew _v) joinSilent _grp;
                if (_name != "") then {_grp setGroupIdGlobal [_name]};
                _grp setBehaviourStrong "CARELESS";
                _grp setCombatMode "BLUE";                    // never shoots on its own, only when DCS fires
                {
                    private _u = _x;
                    _u setVariable ["rSync_proxy", true, true];
                    _u allowDamage false;
                    {_u disableAI _x} forEach ["MOVE", "PATH", "TARGET", "AUTOTARGET", "AUTOCOMBAT", "FSM"];
                } forEach crew _v;
                _v engineOn true;
                // damage goes to DCS, the copy itself never breaks. Explosions big enough to be copied into DCS
                // already hurt the jet there, so only the rest (gunfire, small missiles) is reported here.
                _v addEventHandler ["HandleDamage", {
                    params ["_v", "", "_dmg", "", "_ammo", "_hitIndex"];
                    private _old = [_v getHitIndex _hitIndex, damage _v] select (_hitIndex < 0);
                    if (_hitIndex < 0 && {_dmg > _old} && {_ammo != ""}) then {
                        private _pw = rSync_powerCache getOrDefault [_ammo, -1];
                        if (_pw < 0) then {_pw = [_ammo] call rSync_fnc_combatPower; rSync_powerCache set [_ammo, _pw]};
                        if (_pw <= 0) then {
                            ["report", ["hit", [_v getVariable ["rSync_key", ""], (_dmg - _old) * 4]]] call rSync_fnc_combat;
                        };
                    };
                    _old
                }];
                _e = [_v, _grp, ["gun", [_v]] call rSync_fnc_air, false];
                rSync_air set [_key, _e];
            };

            _e params ["_v", "_grp", "_gun", "_wreck"];
            if (_wreck) then {continue};

            // ---- shot down in DCS: let it fall as a wreck
            if (_dead || {!alive _v}) then {
                _e set [3, true];
                _v removeAllEventHandlers "HandleDamage";
                {_x allowDamage true} forEach crew _v;
                _v allowDamage true;
                _v setDamage 1;
                rSync_airFiring deleteAt _key;
                continue;
            };

            // ---- follow DCS (extrapolated to now from the last update)
            private _dt = (_now - _t) max 0 min 1;
            _v setPosASL (_pos vectorAdd (_vel vectorMultiply _dt));
            _v setVectorDirAndUp [_dir, _up];
            _v setVelocity _vel;
            if (_refill) then {_v setVehicleAmmo 1};

            // ---- gun: the aircraft's own gun, fired the same way a player's trigger does
            if (_key in rSync_airFiring && {_gun isNotEqualTo []}) then {
                _gun params ["_weapon", "_turret", "_fm"];
                private _u = [_v turretUnit _turret, driver _v] select (_turret isEqualTo [-1]);
                if (!isNull _u) then {_u forceWeaponFire [_weapon, _fm]};
            };
        } forEach rSync_dcs;

        // ---- gone from DCS (or the wreck timed out): remove
        {
            if !(_x in rSync_dcs) then {
                _y params ["_v", "_grp"];
                {deleteVehicle _x} forEach crew _v;
                deleteVehicle _v;
                deleteGroup _grp;
                rSync_air deleteAt _x;
                rSync_airFiring deleteAt _x;
            };
        } forEach +rSync_air;
    };
};
