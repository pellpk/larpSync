class CfgPatches {
    class rSync {
        name = "rSync";
        author = "rakostar";
        units[] = {};
        weapons[] = {};
        requiredVersion = 2.14;
        requiredAddons[] = {"A3_Data_F", "A3_Functions_F"};
    };
};

class CfgFunctions {
    class rSync {
        tag = "rSync";
        class main {
            file = "\rsync\functions";
            class settings { preInit = 1; };
            class init { postInit = 1; };
            class server {};
            class client {};
            class acre {};
        };
    };
};
