class CfgPatches {
    class larpSync {
        name = "larpSync";
        author = "rakostar";
        versionStr = "0.8.1";                  // sent to the apps in "hello": change it with every Workshop update
        version = 0.81;
        units[] = {};
        weapons[] = {};
        requiredVersion = 2.16;
        requiredAddons[] = {"A3_Data_F", "A3_Functions_F", "A3_Weapons_F"};
    };
};

class CfgFunctions {
    class larpSync {
        tag = "larpSync";
        class main {
            file = "\larpsync\functions";
            class settings {};
            class init { postInit = 1; };
            class server {};
            class client {};
            class acre {};
            class combat {};
            class combatPower {};
            class combatGunSound {};
            class units {};
            class world {};
        };
    };
};

// CBA only shows settings that are added from its own pre-init hook
class Extended_PreInit_EventHandlers {
    class larpSync {
        init = "call larpSync_fnc_settings";
    };
};

class CfgAmmo {
    class Bo_Mk82;
    class larpSync_Bomb_250: Bo_Mk82 {
        indirectHit = 700;
        indirectHitRange = 9;
    };
    class larpSync_Bomb_1000: Bo_Mk82 {
        indirectHit = 1600;
        indirectHitRange = 16;
    };
    class larpSync_Bomb_2000: Bo_Mk82 {
        hit = 9000;
        indirectHit = 2200;
        indirectHitRange = 22;
    };
};
