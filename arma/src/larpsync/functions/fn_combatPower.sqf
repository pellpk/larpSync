/*
    Explosion power (kg, DCS's scale) of an Arma round, from its config. 0 = too small to copy into DCS
    (bullets, 40 mm grenades). Mk82 ~66, 155 mm ~19, Javelin ~12, 82 mm mortar ~5, RPG-7 ~5.
*/
params ["_ammo"];
private _c = configFile >> "CfgAmmo" >> _ammo;
private _p = ((getNumber (_c >> "indirectHit")) * (getNumber (_c >> "indirectHitRange")) / 200) max ((getNumber (_c >> "hit")) / 100);
[0, _p] select (_p >= 3)
