// finds the sound for a dcs gun, returns [[sound files], seconds between shots]
params ["_vehicle", "_cal"];
private _cfgW = configFile >> "CfgWeapons";

// use the aircraft's own cannon (20 mm and up)
private _weapon = "";
{
    private _mag = (getArray (_cfgW >> _x >> "magazines")) param [0, ""];
    private _ammo = getText (configFile >> "CfgMagazines" >> _mag >> "ammo");
    private _a = configFile >> "CfgAmmo" >> _ammo;
    if ((getText (_a >> "simulation")) in ["shotBullet", "shotShell"] && {getNumber (_a >> "hit") >= 30}) exitWith {_weapon = _x};
} forEach (getArray (configFile >> "CfgVehicles" >> _vehicle >> "weapons"));
if (_weapon == "") then {_weapon = ["Twin_Cannon_20mm", "Gatling_30mm_Plane_CAS_01_F"] select (_cal >= 27)};

private _w = _cfgW >> _weapon;
private _modeName = (getArray (_w >> "modes")) param [0, "this"];
private _m = [_w >> _modeName, _w] select (_modeName == "this");
private _every = (getNumber (_m >> "reloadTime")) max 0.05;

private _files = [];
private _addFile = {
    params ["_f"];
    if (_f isEqualType "" && {_f != ""}) then {
        if (_f select [0, 1] == "\") then {_f = _f select [1]};
        if !("." in (_f select [(count _f) - 5])) then {_f = _f + ".wss"};
        _files pushBackUnique _f;
    };
};
// newer weapons
{
    {
        private _shader = configFile >> "CfgSoundShaders" >> _x;
        if ("close" in toLower _x || {"shot" in toLower _x}) then {
            {[_x select 0] call _addFile} forEach (getArray (_shader >> "samples"));
        };
    } forEach (getArray (configFile >> "CfgSoundSets" >> _x >> "soundShaders"));
} forEach (getArray (_m >> "StandardSound" >> "soundSetShot"));
// older weapons
if (_files isEqualTo []) then {
    {
        private _s = getArray (_m >> "StandardSound" >> _x);
        if (_s isNotEqualTo []) then {[_s select 0] call _addFile};
    } forEach ["begin1", "begin2", "begin3", "sound"];
    if (_files isEqualTo []) then {[(getArray (_m >> "sound")) param [0, ""]] call _addFile};
};
[_files, _every]
