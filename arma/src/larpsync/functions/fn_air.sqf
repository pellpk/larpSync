// dcs aircraft as real arma ones, so ai can shoot them and they show up in ctab. only runs on the server
params ["_mode", ["_args", []]];

switch (_mode) do {

    case "init": {
        larpSync_air = createHashMap; // dcs key to [vehicle, group, [weapon, turret, mode], dead]
        larpSync_airFiring = createHashMap; // true while its shooting
        larpSync_airAmmo = 0;
        addMissionEventHandler ["EachFrame", {["frame"] call larpSync_fnc_air}];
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
        if (_on) then {larpSync_airFiring set [_key, true]} else {larpSync_airFiring deleteAt _key};
    };

    case "frame": {
        if (isNil "larpSync_dcs") exitWith {};
        private _now = [time, serverTime] select isMultiplayer;
        private _refill = time > larpSync_airAmmo;
        if (_refill) then {larpSync_airAmmo = time + 10};

        {
            private _key = _x;
            _y params ["_k", "_cls", "_side", "_pos", "_dir", "_up", "_vel", "_name", "_t", ["_agl", 1000], ["_life", 1], ["_dead", false]];
            if !(_cls isKindOf "Air") then {continue};
            private _e = larpSync_air getOrDefault [_key, []];

            // new aircraft
            if (_e isEqualTo []) then {
                if (_dead) then {continue};
                private _v = createVehicle [_cls, ASLToAGL _pos, [], 0, "FLY"];
                _v setPosASL _pos;
                _v setVariable ["larpSync_proxy", true, true];
                _v setVariable ["larpSync_key", _key, true];
                _v setVariable ["cTab_groupId", _name, true];
                _v lock 2;
                createVehicleCrew _v;
                private _grp = createGroup [[east, west, independent, civilian] select ((_side max 0) min 3), true];
                (crew _v) joinSilent _grp;
                if (_name != "") then {_grp setGroupIdGlobal [_name]};
                _grp setBehaviourStrong "CARELESS";
                _grp setCombatMode "BLUE"; // only shoots when dcs does
                {
                    private _u = _x;
                    _u setVariable ["larpSync_proxy", true, true];
                    _u allowDamage false;
                    {_u disableAI _x} forEach ["MOVE", "PATH", "TARGET", "AUTOTARGET", "AUTOCOMBAT", "FSM"];
                } forEach crew _v;
                _v engineOn true;
                // send the damage to dcs instead. big explosions already got copied over, so skip those
                _v addEventHandler ["HandleDamage", {
                    params ["_v", "", "_dmg", "", "_ammo", "_hitIndex"];
                    private _old = [_v getHitIndex _hitIndex, damage _v] select (_hitIndex < 0);
                    if (_hitIndex < 0 && {_dmg > _old} && {_ammo != ""}) then {
                        private _pw = larpSync_powerCache getOrDefault [_ammo, -1];
                        if (_pw < 0) then {_pw = [_ammo] call larpSync_fnc_combatPower; larpSync_powerCache set [_ammo, _pw]};
                        if (_pw <= 0) then {
                            ["report", ["hit", [_v getVariable ["larpSync_key", ""], (_dmg - _old) * 4]]] call larpSync_fnc_combat;
                        };
                    };
                    _old
                }];
                _e = [_v, _grp, ["gun", [_v]] call larpSync_fnc_air, false];
                larpSync_air set [_key, _e];
            };

            _e params ["_v", "_grp", "_gun", "_wreck"];
            if (_wreck) then {continue};

            // it died in dcs, so let it fall
            if (_dead || {!alive _v}) then {
                _e set [3, true];
                _v removeAllEventHandlers "HandleDamage";
                {_x allowDamage true} forEach crew _v;
                _v allowDamage true;
                _v setDamage 1;
                larpSync_airFiring deleteAt _key;
                continue;
            };

            // move it to where dcs says it is
            private _dt = (_now - _t) max 0 min 1;
            _v setPosASL (_pos vectorAdd (_vel vectorMultiply _dt));
            _v setVectorDirAndUp [_dir, _up];
            _v setVelocity _vel;
            if (_refill) then {_v setVehicleAmmo 1};

            // fire its gun
            if (_key in larpSync_airFiring && {_gun isNotEqualTo []}) then {
                _gun params ["_weapon", "_turret", "_fm"];
                private _u = [_v turretUnit _turret, driver _v] select (_turret isEqualTo [-1]);
                if (!isNull _u) then {_u forceWeaponFire [_weapon, _fm]};
            };
        } forEach larpSync_dcs;

        // gone from dcs, so delete it
        {
            if !(_x in larpSync_dcs) then {
                _y params ["_v", "_grp"];
                {deleteVehicle _x} forEach crew _v;
                deleteVehicle _v;
                deleteGroup _grp;
                larpSync_air deleteAt _x;
                larpSync_airFiring deleteAt _x;
            };
        } forEach +larpSync_air;
    };
};
