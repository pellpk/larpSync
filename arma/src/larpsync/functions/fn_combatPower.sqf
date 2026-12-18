// how big the explosion is in kg, 0 if its too small to bother sending
params ["_ammo"];
private _c = configFile >> "CfgAmmo" >> _ammo;
private _p = ((getNumber (_c >> "indirectHit")) * (getNumber (_c >> "indirectHitRange")) / 200) max ((getNumber (_c >> "hit")) / 100);
[0, _p] select (_p >= 3)
