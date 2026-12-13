/*
    rSync client side: every player draws the DCS units as local stand-in models. Positions come in about
    5-10 times a second; in between each model keeps flying along its velocity and eases onto the latest
    position, so nothing jumps.
*/
waitUntil {!isNil "rSync_state" || {time > 60}};
rSync_proxies = createHashMap;                            // DCS unit key -> [object, shown position]

addMissionEventHandler ["EachFrame", {
    private _st = missionNamespace getVariable ["rSync_state", []];
    if (_st isEqualTo []) exitWith {};
    private _now = [time, serverTime] select isMultiplayer;
    private _dtf = diag_deltaTime;
    private _seen = createHashMap;
    {
        _x params ["_id", "_cls", "_side", "_pos", "_dir", "_up", "_vel", "_name", "_t", ["_agl", 1000]];
        _seen set [_id, true];
        private _e = rSync_proxies getOrDefault [_id, []];
        private _o = _e param [0, objNull];
        if (isNull _o || {typeOf _o != _cls}) then {
            if (!isNull _o) then {deleteVehicle _o};
            _o = _cls createVehicleLocal [0, 0, 1000];
            _o enableSimulation false;
            _o allowDamage false;
            _o setVariable ["rSync_proxy", true];
            _e = [_o, _pos];
            rSync_proxies set [_id, _e];
        };
        // where it should be now: last known position carried along its velocity (at most 4 s ahead)
        private _target = _pos vectorAdd (_vel vectorMultiply (((_now - _t) max 0) min 4));
        private _shown = (_e select 1) vectorAdd (_vel vectorMultiply _dtf);
        if ((_shown distance _target) > 300) then {
            _shown = _target;
        } else {
            _shown = _shown vectorAdd ((_target vectorDiff _shown) vectorMultiply ((_dtf * 6) min 1));
        };
        if (_agl < 15) then {                               // on or near the ground: follow Arma's ground, not DCS's
            _shown = [_shown select 0, _shown select 1, (getTerrainHeightASL _shown) + (_agl max 0)];
        };
        _e set [1, _shown];
        _o setPosASL _shown;
        _o setVectorDirAndUp [_dir, _up];
    } forEach (_st select 1);
    {
        if !(_x in _seen) then {
            deleteVehicle ((rSync_proxies get _x) select 0);
            rSync_proxies deleteAt _x;
        };
    } forEach (keys rSync_proxies);
}];
