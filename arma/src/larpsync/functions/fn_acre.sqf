/*
    larpSync ACRE2 link: gives every DCS pilot running the larpSync app a hidden "proxy" soldier on the Arma
    server. The proxy carries six real ACRE PRC-117F radios and is moved to the pilot's DCS aircraft, so
    Arma players hear the pilot through ACRE's own radio and signal model, and ACRE's own channel
    matching (including mods that replace it, like the MPU-5 with its ROIP bridge) decides what the
    pilot can hear.

    Called as [mode, args] call larpSync_fnc_acre. Modes:
        "init"   every machine, postInit: registers the radio-ID callback (needs ACRE + CBA)
        "radio"  every machine: ACRE handed out a radio ID for a proxy
        "msg"    server: a line from an app  [app, array]
        "bye"    server: an app left         [app]
        "tick"   server: once a second-ish   []

    App -> Arma:
        ["acre_join", "pilot name", "DCS unit id"]   (again every few seconds; matched to the DCS aircraft by unit
                                                     id, so back-seaters work too, else by name)
        ["acre_freq", radio 1-6, MHz]
        ["acre_rx", "transmitting radio id", "speaker netId"]
        ["acre_cm", flares dropped, chaff dropped]   (the pilot's jet just used countermeasures)
    Arma -> apps (every app gets every line; the app id says who it is for):
        ["acre_proxy", app, "proxy netId", [6 radio ids], found in DCS, "aircraft", [6 x MHz], "problem",
         ["TS channel name", "TS channel password", "server name"]]     (the app moves the pilot's TeamSpeak there)
        ["acre_rxr", app, "transmitting radio id", [[radio 1-6, signal 0..1], ...], "speaker name"]
*/
#define RADIO "ACRE_PRC117F"
#define COUNT 6
#define EMPTY_IDS ["", "", "", "", "", ""]
#define NOT_READY [false, false, false, false, false, false]
#define NO_FREQS [0, 0, 0, 0, 0, 0]

params ["_mode", ["_args", []]];

private _hasAcre = isClass (configFile >> "CfgPatches" >> "acre_main");

switch (_mode) do {

    case "init": {
        if (!_hasAcre || {isNil "CBA_fnc_addEventHandler"}) exitWith {};
        ["larpSync_acreRadio", {["radio", _this] call larpSync_fnc_acre}] call CBA_fnc_addEventHandler;
    };

    // ACRE's server gave out a unique radio class for one of our proxies. ACRE normally does the
    // bookkeeping below in its own client callback, which only runs for the local player, so we do it
    // ourselves on every machine.
    case "radio": {
        _args params ["_unit", "_class"];
        _class = toLower _class;
        if (isNil "acre_sys_data_radioData") exitWith {};
        if (isNil {acre_sys_data_radioData getVariable _class}) then {
            acre_sys_data_radioData setVariable [_class, call acre_main_fnc_fastHashCreate];
        };
        if (!isNil "acre_sys_server_objectIdRelationTable") then {
            acre_sys_server_objectIdRelationTable setVariable [_class, [_unit, _unit]];
        };
        if (!isServer || {isNull _unit}) exitWith {};

        if (!isNil "acre_sys_server_masterIdTable") then {
            acre_sys_server_masterIdTable setVariable [_class, [_unit, _unit]];
        };
        _unit removeItem RADIO;
        (backpackContainer _unit) addItemCargoGlobal [_class, 1];      // cargo ignores the backpack's weight limit
        private _app = _unit getVariable ["larpSync_app", ""];
        private _p = larpSync_acre getOrDefault [_app, createHashMap];
        private _radios = _p getOrDefault ["radios", EMPTY_IDS];
        private _slot = _radios find "";
        if (_slot < 0) exitWith {diag_log format ["larpSync: ACRE gave a spare radio %1 to %2", _class, _unit]};
        _radios set [_slot, _class];
        // Wait so every machine has created the radio's data before ACRE's data events for it arrive.
        [{
            params ["_class", "_unit", "_app", "_slot"];
            private _preset = [RADIO] call acre_sys_data_fnc_getRadioPresetName;
            [_class, _preset] call acre_sys_radio_fnc_initDefaultRadio;
            ["acre_acknowledgeId", [_class, _unit]] call CBA_fnc_localEvent;
            private _p = larpSync_acre getOrDefault [_app, createHashMap];
            (_p getOrDefault ["ready", NOT_READY]) set [_slot, true];
            ["tune", [_app, _slot]] call larpSync_fnc_acre;
            diag_log format ["larpSync: pilot %1 radio %2 is %3", _p getOrDefault ["name", ""], _slot + 1, _class];
        }, [_class, _unit, _app, _slot], 2] call CBA_fnc_waitAndExecute;
    };

    // put a proxy radio on the pilot's frequency (ACRE's "operational" overlay on the current channel,
    // the same thing the 117F's keypad does when you type a frequency in)
    case "tune": {
        _args params ["_app", "_slot"];
        private _p = larpSync_acre getOrDefault [_app, createHashMap];
        private _id = (_p getOrDefault ["radios", EMPTY_IDS]) select _slot;
        if (_id == "" || {!((_p getOrDefault ["ready", NOT_READY]) select _slot)}) exitWith {};
        private _f = (_p getOrDefault ["freqs", NO_FREQS]) select _slot;
        if (_f <= 0) exitWith {};
        private _opt = call acre_main_fnc_fastHashCreate;
        _opt setVariable ["frequencyTX", _f];
        _opt setVariable ["frequencyRX", _f];
        private _ch = [_id, "getCurrentChannel"] call acre_sys_data_fnc_dataEvent;
        if (isNil "_ch") then {_ch = 0};
        [_id, "setState", ["optChannelId", _ch]] call acre_sys_data_fnc_dataEvent;
        [_id, "setState", ["optChannelData", _opt]] call acre_sys_data_fnc_dataEvent;
    };

    case "msg": {
        _args params ["_app", "_a"];
        if (!_hasAcre) exitWith {
            "larpSync" callExtension ["send", [["acre_proxy", parseNumber _app, "", ["", ""], false, "", [0, 0], "ACRE2 is not loaded on the Arma server"]]];
        };
        switch (_a select 0) do {
            case "acre_join": {
                _a params ["", ["_name", ""], ["_unitId", ""]];
                private _p = larpSync_acre getOrDefault [_app, createHashMap];
                larpSync_acre set [_app, _p];
                _p set ["name", _name];
                _p set ["unitId", _unitId];
                _p set ["seen", time];
                private _u = _p getOrDefault ["unit", objNull];
                if (isNull _u) then {
                    private _g = createGroup [civilian, true];
                    _u = _g createUnit ["C_man_1", [0, 0, 0], [], 0, "CAN_COLLIDE"];
                    _u setPosASL [0, 0, -500];
                    _u allowDamage false;
                    _u setCaptive true;
                    _u disableAI "ALL";
                    _u hideObjectGlobal true;               // simulation stays on: without it players never get its position
                    removeBackpackGlobal _u;
                    _u addBackpackGlobal "B_Carryall_cbr";
                    _u setVariable ["larpSync_proxy", true, true];
                    _u setVariable ["larpSync_app", _app];
                    _p set ["unit", _u];
                    _p set ["radios", +EMPTY_IDS];
                    _p set ["ready", +NOT_READY];
                    _p set ["freqs", _p getOrDefault ["freqs", +NO_FREQS]];
                    for "_i" from 1 to COUNT do {
                        (backpackContainer _u) addItemCargoGlobal [RADIO, 1];
                        ["acre_getRadioId", [_u, RADIO, "larpSync_acreRadio"]] call CBA_fnc_localEvent;
                    };
                    diag_log format ["larpSync: made an ACRE proxy for pilot %1 (app %2)", _name, _app];
                };
                ["send", [_app]] call larpSync_fnc_acre;
            };
            case "acre_freq": {
                _a params ["", ["_n", 1], ["_mhz", 0]];
                private _p = larpSync_acre getOrDefault [_app, createHashMap];
                larpSync_acre set [_app, _p];
                private _f = _p getOrDefault ["freqs", +NO_FREQS];
                private _slot = ((round _n) - 1) max 0 min (COUNT - 1);
                _f set [_slot, (_mhz max 30) min 512];
                _p set ["freqs", _f];
                ["tune", [_app, _slot]] call larpSync_fnc_acre;
            };
            case "acre_cm": {
                _a params ["", ["_flares", 0], ["_chaff", 0]];
                private _p = larpSync_acre getOrDefault [_app, createHashMap];
                if !(_p getOrDefault ["found", false]) exitWith {};
                private _veh = ((larpSync_units getOrDefault [_p getOrDefault ["key", ""], []]) param [0, objNull]);
                // Arma launchers don't tell flares from chaff: one burst per salvo of either
                if (!isNull _veh) then {["cm", [_veh, ((_flares max _chaff) min 8)]] call larpSync_fnc_units};
            };
            case "acre_rx": {
                _a params ["", ["_tx", ""], ["_netId", ""]];
                ["rx", [_app, toLower _tx, _netId]] call larpSync_fnc_acre;
            };
        };
    };

    // Which of the pilot's radios hear a transmission, and how well. ACRE decides the channel match;
    // ACRE's terrain signal model only runs on players' PCs, so the strength here is a plain
    // distance / radio-horizon estimate (fine for aircraft, which see over most terrain).
    case "rx": {
        _args params ["_app", "_tx", "_netId"];
        private _p = larpSync_acre getOrDefault [_app, createHashMap];
        private _u = _p getOrDefault ["unit", objNull];
        private _out = [];
        if (!isNull _u && {_p getOrDefault ["found", false]}) then {
            private _radios = _p getOrDefault ["radios", EMPTY_IDS];
            private _ready = _p getOrDefault ["ready", NOT_READY];
            private _mine = [];
            {if (_x != "" && {_ready select _forEachIndex}) then {_mine pushBack _x}} forEach _radios;
            if (_mine isEqualTo []) exitWith {};
            private _match = (([[_tx], _mine, false] call acre_sys_modes_fnc_checkAvailability) param [0, ["", []]]) param [1, []];
            if (_match isEqualTo []) exitWith {};
            private _speaker = objectFromNetId _netId;
            private _txObj = [_tx] call acre_sys_radio_fnc_getRadioObject;
            if (isNil "_txObj" || {!(_txObj isEqualType objNull)} || {isNull _txObj}) then {_txObj = _speaker};
            if (isNull _txObj) exitWith {};
            private _data = [_tx, "getCurrentChannelData"] call acre_sys_data_fnc_dataEvent;
            private _mW = 5000;
            if (!isNil "_data") then {_mW = _data getVariable ["power", 5000]};
            private _txPos = getPosASL _txObj;
            private _rxPos = getPosASL _u;
            private _d = (_txPos distance _rxPos) / 1000;
            private _hTx = ((_txPos select 2) - (getTerrainHeightASL _txPos) + 2) max 1;
            private _hRx = ((_rxPos select 2) - (getTerrainHeightASL _rxPos) + 2) max 1;
            private _horizon = 4.12 * ((sqrt _hTx) + (sqrt _hRx));
            private _range = ((60 * sqrt (_mW / 5000)) max 1) min _horizon;
            private _q = (1 - ((_d / _range) ^ 4)) max 0 min 1;
            if (_q > 0.02) then {
                {_out pushBack [(_radios find _x) + 1, _q]} forEach _match;
            };
        };
        private _who = objectFromNetId _netId;
        "larpSync" callExtension ["send", [["acre_rxr", parseNumber _app, _tx, _out, [name _who, ""] select (isNull _who)]]];
    };

    case "send": {
        _args params ["_app"];
        private _p = larpSync_acre getOrDefault [_app, createHashMap];
        private _u = _p getOrDefault ["unit", objNull];
        private _radios = _p getOrDefault ["radios", EMPTY_IDS];
        private _ready = _p getOrDefault ["ready", NOT_READY];
        private _ids = [];
        {_ids pushBack ([_x, ""] select !(_ready param [_forEachIndex, false]))} forEach _radios;
        "larpSync" callExtension ["send", [["acre_proxy", parseNumber _app, [netId _u, ""] select (isNull _u),
            _ids,
            _p getOrDefault ["found", false], _p getOrDefault ["type", ""], _p getOrDefault ["freqs", NO_FREQS],
            ["", "your aircraft isn't reaching Arma (is the DCS sync running?)"] select !(_p getOrDefault ["found", false]),
            [                                              // ACRE's TeamSpeak channel, as ACRE itself sends it
                missionNamespace getVariable ["acre_sys_core_ts3ChannelName", ""],
                missionNamespace getVariable ["acre_sys_core_ts3ChannelPassword", ""],
                toString ((toArray serverName) select {_x < 127})
            ]]]];
    };

    // follow the pilot's DCS aircraft (by pilot name), tell each app how its proxy is doing
    case "tick": {
        {
            private _app = _x;
            private _p = _y;
            private _u = _p getOrDefault ["unit", objNull];
            if (isNull _u) then {continue};
            private _name = toLower (_p getOrDefault ["name", ""]);
            private _unitId = _p getOrDefault ["unitId", ""];
            private _hit = [];
            if (_unitId != "") then {                     // larpSync_dcs keys are "<sync app>:<DCS unit id>"
                private _tail = ":" + _unitId;
                private _n = count _tail;
                {
                    if (count _x > _n && {(_x select [count _x - _n]) == _tail}) exitWith {_hit = _y};
                } forEach larpSync_dcs;
            };
            if (_hit isEqualTo [] && {_name != ""}) then {
                {
                    if (toLower (_y select 7) == _name) exitWith {_hit = _y};
                } forEach larpSync_dcs;
            };
            if (_hit isNotEqualTo []) then {
                // ride along with the Arma copy of the aircraft, so every PC has the radios where the jet is
                private _veh = ((larpSync_units getOrDefault [_hit select 0, []]) param [0, objNull]);
                private _type = getText (configFile >> "CfgVehicles" >> (_hit select 1) >> "displayName");
                private _pilot = _p getOrDefault ["name", ""];
                if (!isNull _veh && {alive _veh}) then {
                    if (attachedTo _u != _veh) then {detach _u; _u attachTo [_veh, [0, 0, 0]]};
                    // the jet goes by the name the pilot set in larpSync (cTab, group name), not DCS's "New callsign"
                    if (_pilot != "" && {(_veh getVariable ["cTab_groupId", ""]) != _pilot}) then {
                        _veh setVariable ["cTab_groupId", _pilot, true];
                        (group _veh) setGroupIdGlobal [_pilot];
                    };
                } else {
                    if (!isNull attachedTo _u) then {detach _u};
                    _u setPosASL (_hit select 3);
                };
                if !(_p getOrDefault ["found", false]) then {
                    [format ["%1 joined in %2", _pilot, _type]] remoteExec ["systemChat", 0];
                };
                _p set ["found", true];
                _p set ["key", _hit select 0];
                _p set ["type", _type];
            } else {
                if (!isNull attachedTo _u) then {detach _u};
                if (_p getOrDefault ["found", false]) then {_u setPosASL [0, 0, -500]};
                _p set ["found", false];
                _p set ["type", ""];
            };
        } forEach larpSync_acre;
    };

    case "status": {
        {["send", [_x]] call larpSync_fnc_acre} forEach (keys larpSync_acre);
    };

    case "bye": {
        _args params ["_app"];
        private _p = larpSync_acre getOrDefault [_app, createHashMap];
        private _u = _p getOrDefault ["unit", objNull];
        if (!isNull _u) then {
            private _g = group _u;
            deleteVehicle _u;
            deleteGroup _g;
            diag_log format ["larpSync: removed the ACRE proxy for pilot %1", _p getOrDefault ["name", ""]];
        };
        larpSync_acre deleteAt _app;
    };
};
