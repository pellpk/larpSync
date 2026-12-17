/*
    larpSync world: map markers both ways, and Arma's time/weather to DCS.

    Called as [mode, args] call larpSync_fnc_world:
        "init"        server, postInit
        "tick"        server, every server loop
        "msg"         server: a line from an app  [app, array]
        "clientInit"  players, postInit
        "clientTick"  players, every frame

    Arma -> apps:
        ["mk", [[name, side (-1 everyone), kind, text, points, [a, b], dir, [r,g,b,a], filled], ...]]
            Player-placed map markers (incl. cTab/BCE ones) in global, side and command chat. Sent when they change.
            kind 0 icon (points = [x, y]), 1 line (points = [x1, y1, x2, y2, ...]), 2 ellipse, 3 rectangle.
        ["env", [year, month, day, hour, minute], overcast, fog, fog decay, fog base, rain]   every 10 seconds
    App -> Arma:
        ["dmk", [[id, [Arma sides that see it], coalition, text, [x, y], author], ...]]   DCS F10 map marks
*/
params ["_mode", ["_args", []]];

switch (_mode) do {

    case "init": {
        larpSync_mkNext = 0;
        larpSync_mkLast = [];
        larpSync_envNext = 0;
        larpSync_dmarks = [];
        larpSync_objNext = 0;
        larpSync_objLast = [];
        larpSync_objId = 0;
        larpSync_dstatics = createHashMap;       // DCS static name -> Arma object standing in for it
    };

    case "msg": {
        _args params ["_app", "_a"];
        if ((_a select 0) == "dmk") then {
            larpSync_dmarks = _a select 1;
            if (isMultiplayer) then {publicVariable "larpSync_dmarks"};
        };
        // DCS's own statics (FARPs, tents, HESCO...): [[name, Arma class, [x, y], dir, dead], ...], the whole list each time
        if ((_a select 0) == "ds") then {
            private _seen = [];
            {
                _x params ["_name", "_cls", "_xy", "_dir", "_dead"];
                _seen pushBack _name;
                private _o = larpSync_dstatics getOrDefault [_name, objNull];
                if (!isNull _o && {typeOf _o != _cls || {(_o distance2D _xy) > 2}}) then {deleteVehicle _o; _o = objNull};
                if (isNull _o) then {
                    if (!isClass (configFile >> "CfgVehicles" >> _cls)) then {continue};
                    _o = createVehicle [_cls, [_xy select 0, _xy select 1, 0], [], 0, "CAN_COLLIDE"];
                    _o setDir _dir;
                    _o setPosATL [_xy select 0, _xy select 1, 0];
                    _o setVectorUp surfaceNormal (getPosATL _o);
                    _o setVariable ["larpSync_dstatic", _name, true];
                    // destroyed in Arma: tell DCS to leave a wreck there too
                    _o addEventHandler ["Killed", {
                        params ["_o"];
                        if !(_o getVariable ["larpSync_dcsDead", false]) then {
                            "larpSync" callExtension ["send", [["sk", _o getVariable ["larpSync_dstatic", ""]]]];
                        };
                    }];
                    larpSync_dstatics set [_name, _o];
                };
                if (_dead && {alive _o}) then {_o setVariable ["larpSync_dcsDead", true]; _o setDamage 1};
            } forEach (_a select 1);
            {
                if !(_x in _seen) then {deleteVehicle _y; larpSync_dstatics deleteAt _x};
            } forEach +larpSync_dstatics;
        };
    };

    case "tick": {
        // ---- objects placed in Zeus or Eden (walls, HESCO, tents, containers...) -> DCS statics, every 5 seconds
        if (time > larpSync_objNext) then {
            larpSync_objNext = time + 5;
            private _list = [];
            {
                if (count _list >= 400) exitWith {};
                if (isNil {_x getVariable "larpSync_dstatic"} && {!(_x isKindOf "AllVehicles")}) then {
                    private _id = _x getVariable "larpSync_oid";
                    if (isNil "_id") then {larpSync_objId = larpSync_objId + 1; _id = larpSync_objId; _x setVariable ["larpSync_oid", _id]};
                    _list pushBack [_id, typeOf _x, getPosASL _x, round getDir _x, alive _x];
                };
            } forEach ((allMissionObjects "Static") + ((allMissionObjects "ThingX") select {
                // containers and some mods' barriers are "things", but so is every crate and bit of debris
                private _c = toLower typeOf _x;
                (["cargo", "container", "hesco", "barrier", "sandbag", "bagfence", "bagbunker", "tent", "camonet", "cncblock"] findIf {_x in _c}) >= 0
            }));
            if !(_list isEqualTo larpSync_objLast) then {
                larpSync_objLast = _list;
                "larpSync" callExtension ["send", [["os", _list]]];
            };
        };

        // ---- player map markers -> DCS
        if (time > larpSync_mkNext) then {
            larpSync_mkNext = time + 2;
            private _list = [];
            {
                private _m = _x;
                // "_USER_DEFINED #owner/id/channel" (Arma) and "..._DEFINED #owner/id/.../channel" (cTab/BCE)
                if !("_DEFINED #" in _m) then {continue};
                private _parts = (_m select [(_m find "#") + 1]) splitString "/";
                private _channel = parseNumber (_parts select -1);
                if !(_channel in [0, 1, 2]) then {continue};           // global, side, command; not group/vehicle/direct
                private _side = -1;
                if (_channel > 0) then {
                    private _owner = parseNumber (_parts select 0);
                    private _i = allPlayers findIf {owner _x == _owner};
                    if (_i < 0) then {continue};
                    _side = [east, west, independent, civilian] find (side group (allPlayers select _i));
                    if (_side < 0) then {continue};
                };
                private _kind = ["ICON", "POLYLINE", "ELLIPSE", "RECTANGLE"] find (markerShape _m);
                if (_kind < 0) then {continue};
                private _text = markerText _m;
                if (_text == "" && {_kind == 0}) then {_text = getText (configFile >> "CfgMarkers" >> markerType _m >> "name")};
                private _pts = if (_kind == 1) then {markerPolyline _m} else {(markerPos _m) select [0, 2]};
                if (_kind == 1 && {count _pts < 4}) then {continue};
                private _rgba = (getArray (configFile >> "CfgMarkerColors" >> markerColor _m >> "color")) apply {
                    if (_x isEqualType "") then {call compile _x} else {_x}
                };
                if (count _rgba < 4 || {!(_rgba isEqualTypeAll 0)}) then {_rgba = [0, 0, 0, 1]};
                _list pushBack [_m, _side, _kind, _text, _pts, markerSize _m, markerDir _m, _rgba, markerBrush _m != "Border"];
            } forEach allMapMarkers;
            if !(_list isEqualTo larpSync_mkLast) then {
                larpSync_mkLast = _list;
                "larpSync" callExtension ["send", [["mk", _list]]];
            };
        };

        // ---- time and weather -> DCS (fog follows live, the rest is used when the DCS mission loads)
        if (time > larpSync_envNext) then {
            larpSync_envNext = time + 10;
            fogParams params ["_fog", "_decay", "_base"];
            "larpSync" callExtension ["send", [["env", date, overcast, _fog, _decay, _base, rain]]];
        };
    };

    case "clientInit": {
        larpSync_dmarkShown = createHashMap;       // DCS mark id -> Arma marker name
        larpSync_dmarkNext = 0;
    };

    // ---- DCS F10 marks -> this player's map (and cTab, which draws map markers)
    case "clientTick": {
        if (time < larpSync_dmarkNext) exitWith {};
        larpSync_dmarkNext = time + 1;
        private _mySide = [east, west, independent, civilian] find (side group player);
        private _want = createHashMap;
        {
            _x params ["_id", "_sides", "_coal", "_text", "_pos", ["_author", ""]];
            if !(_mySide in _sides) then {continue};
            private _name = format ["larpSync_dcs_mark_%1", _id];
            private _label = [_text, format ["%1 (%2)", _text, _author]] select (_author != "");
            _want set [_name, true];
            if !(_name in larpSync_dmarkShown) then {
                createMarkerLocal [_name, _pos];
                _name setMarkerTypeLocal "mil_dot";
                _name setMarkerColorLocal (["ColorCIV", "ColorEAST", "ColorWEST"] select ((_coal max 0) min 2));
                larpSync_dmarkShown set [_name, true];
            };
            _name setMarkerPosLocal _pos;
            _name setMarkerTextLocal _label;
        } forEach (missionNamespace getVariable ["larpSync_dmarks", []]);
        {
            if !(_x in _want) then {deleteMarkerLocal _x; larpSync_dmarkShown deleteAt _x};
        } forEach (keys larpSync_dmarkShown);
    };
};
