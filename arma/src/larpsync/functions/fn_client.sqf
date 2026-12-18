// stuff that runs on every player's pc
addMissionEventHandler ["EachFrame", {
    ["draw"] call larpSync_fnc_combat; // dcs weapons and guns
    ["clientTick"] call larpSync_fnc_world; // dcs markers on the map
}];
