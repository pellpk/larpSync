/*
    larpSync client side: DCS weapons in flight, imitation gun effects and DCS F10 marks on this player's machine.
    DCS units themselves are real units the server moves (fn_units), so every player sees them through Arma's own
    network sync.
*/
addMissionEventHandler ["EachFrame", {
    ["draw"] call larpSync_fnc_combat;                       // DCS weapons in flight, guns firing
    ["clientTick"] call larpSync_fnc_world;                  // DCS F10 marks on the map
}];
