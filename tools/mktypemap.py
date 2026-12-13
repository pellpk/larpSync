"""Builds ArmaDCS.Core/Mapping/typemap.json and checks every Arma class against the configs read from the PC
(/tmp/cv_index.json) and every DCS type against pydcs. Entries are tried in order, so specific ones come first.
Fields: kind (plane|heli|tank|apc|car|static|man|boat), dcs (first = the type used for Arma->DCS),
arma (the real model, best mod first), keys (lowercase words found in class names / display names of other mods
such as CUP), standin (look-alikes used when no real model is loaded), toDcsOnly (only used for Arma->DCS)."""
import json, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from query import idx, scope

E = []
def e(kind, dcs, arma=(), keys=(), standin=(), toDcsOnly=False):
    d = {"kind": kind, "dcs": list(dcs), "arma": list(arma), "keys": list(keys), "standin": list(standin)}
    if toDcsOnly: d["toDcsOnly"] = True
    E.append(d)

# ---------------- planes
e("plane", ["F-16C_50", "F-16C bl.50", "F-16C bl.52d", "F-16A", "F-16A MLU"], ["AG_F16C"], ["f-16", "f16", "viper"], ["I_Plane_Fighter_04_F", "B_Plane_Fighter_01_F"])
e("plane", ["FA-18C_hornet", "F/A-18C", "F/A-18A"], ["FIR_FA18E", "FIR_FA18F", "FLAN_EA18G", "FIR_EA18G_Blank"], ["fa-18", "fa18", "f/a-18", "ea-18", "hornet", "growler"], ["B_Plane_Fighter_01_F"])
e("plane", ["A-10A"], ["RHS_A10", "USAF_A10", "B_Plane_CAS_01_dynamicLoadout_F"], ["a-10", "a10", "thunderbolt"])
e("plane", ["A-10C_2", "A-10C"], ["USAF_A10", "RHS_A10", "B_Plane_CAS_01_dynamicLoadout_F"], ["a-10", "a10", "thunderbolt"])
e("plane", ["F-15C", "F-15E", "F-15ESE"], [], ["f-15", "f15", "strike eagle"], ["USAF_F22", "B_Plane_Fighter_01_F"])
e("plane", ["F-15C"], ["USAF_F22", "rhsusf_f22"], ["f-22", "f22", "raptor"], toDcsOnly=True)
e("plane", ["F-16C_50"], ["USAF_F35A"], ["f-35", "f35", "lightning ii"], toDcsOnly=True)
e("plane", ["F-14B", "F-14A", "F-14A-135-GR", "F-14A-95-GR", "F-14A-135-GR-Early", "F-14BU"], [], ["f-14", "f14", "tomcat"], ["FIR_FA18F", "B_Plane_Fighter_01_F"])
e("plane", ["F-4E-45MC", "F-4E", "QF-4E"], [], ["f-4e", "f-4 ", "phantom"], ["FIR_FA18F", "B_Plane_Fighter_01_F"])
e("plane", ["F-5E-3", "F-5E", "F-5E-3_FC"], [], ["f-5e", "f-5 ", "tiger ii"], ["rhs_l159_cdf_b_CDF", "I_Plane_Fighter_03_dynamicLoadout_F"])
e("plane", ["AV8BNA"], [], ["av-8", "av8", "harrier"], ["I_Plane_Fighter_03_dynamicLoadout_F"])
e("plane", ["M-2000C", "Mirage 2000-5"], [], ["mirage 2000", "m2000", "m-2000"], ["I_Plane_Fighter_04_F"])
e("plane", ["Mirage-F1EE", "Mirage-F1CE", "Mirage-F1BE", "Mirage-F1C", "Mirage-F1EQ", "Mirage-F1EH", "Mirage-F1M-EE", "Mirage-F1M-CE"], [], ["mirage f1", "mirage-f1"], ["I_Plane_Fighter_04_F"])
e("plane", ["JF-17"], [], ["jf-17", "jf17"], ["I_Plane_Fighter_04_F"])
e("plane", ["AJS37"], [], ["ajs37", "ajs-37", "viggen"], ["I_Plane_Fighter_04_F"])
e("plane", ["Tornado GR4", "Tornado IDS"], [], ["tornado"], ["B_Plane_Fighter_01_F"])
e("plane", ["MiG-29S", "MiG-29A", "MiG-29G", "MiG-29 Fulcrum"], ["rhs_mig29s_vvs", "rhs_mig29sm_vvs"], ["mig-29", "mig29", "fulcrum"], ["O_Plane_Fighter_02_F"])
e("plane", ["Su-27", "Su-30", "Su-33", "J-11A"], [], ["su-27", "su27", "su-30", "su30", "su-33", "su33", "su-35", "su35", "flanker", "j-11"], ["rhs_mig29sm_vvs", "O_Plane_Fighter_02_F"])
e("plane", ["Su-27"], ["RHS_T50_vvs_051", "RHS_T50_vvs_052", "RHS_T50_vvs_053"], ["t-50", "su-57", "su57", "felon"], toDcsOnly=True)
e("plane", ["Su-34"], [], ["su-34", "su34", "fullback"], ["rhs_mig29sm_vvs", "O_Plane_Fighter_02_F"])
e("plane", ["Su-24M", "Su-24MR"], [], ["su-24", "su24", "fencer"], ["O_Plane_CAS_02_dynamicLoadout_F"])
e("plane", ["Su-25T", "Su-25", "Su-25TM"], ["RHS_Su25SM_vvs", "rhsgref_cdf_su25", "rhsgref_cdf_b_su25"], ["su-25", "su25", "frogfoot"], ["O_Plane_CAS_02_dynamicLoadout_F"])
e("plane", ["Su-17M4"], [], ["su-17", "su17", "fitter"], ["O_Plane_CAS_02_dynamicLoadout_F"])
e("plane", ["MiG-21Bis"], [], ["mig-21", "mig21", "fishbed"], ["I_Plane_Fighter_04_F"])
e("plane", ["MiG-23MLD", "MiG-27K"], [], ["mig-23", "mig23", "mig-27", "mig27", "flogger"], ["rhs_mig29s_vvs", "O_Plane_Fighter_02_F"])
e("plane", ["MiG-25PD", "MiG-25RBT", "MiG-31"], [], ["mig-25", "mig25", "mig-31", "mig31", "foxbat", "foxhound"], ["rhs_mig29sm_vvs", "O_Plane_Fighter_02_F"])
e("plane", ["L-39ZA", "L-39C"], ["rhs_l39_cdf", "rhs_l39_cdf_b_cdf"], ["l-39", "l39", "albatros"], ["I_Plane_Fighter_03_dynamicLoadout_F"])
e("plane", ["L-39ZA"], ["rhs_l159_CDF", "rhs_l159_cdf_b_CDF"], ["l-159", "l159"], toDcsOnly=True)
e("plane", ["C-130J-30", "C-130", "KC130"], ["USAF_C130J", "RHS_C130J", "USAF_AC130U"], ["c-130", "c130", "hercules"])
e("plane", ["C-17A"], ["USAF_C17"], ["c-17", "c17", "globemaster"])
e("plane", ["KC-135", "KC135MPRS"], ["usaf_kc135"], ["kc-135", "kc135", "stratotanker"])
e("plane", ["E-3A", "A-50", "KJ-2000", "E-2C"], [], ["e-3", "awacs", "sentry", "a-50", "hawkeye"], ["usaf_kc135", "disco_A330_AWACS"])
e("plane", ["IL-76MD", "IL-78M"], [], ["il-76", "il76", "il-78"], ["USAF_C17"])
e("plane", ["An-26B", "An-30M"], [], ["an-26", "an26", "an-30"], ["JK_B_C212_200_F", "RHS_C130J"])
e("plane", ["Tu-95MS", "Tu-142"], ["RHS_TU95MS_vvs_old"], ["tu-95", "tu95", "tu-142", "bear"])
e("plane", ["B-52H", "B-1B", "Tu-160", "Tu-22M3"], [], ["b-52", "b52", "b-1b", "lancer", "tu-160", "tu-22"], ["RHS_TU95MS_vvs_old", "USAF_C17"])
e("plane", ["MQ-9 Reaper"], ["USAF_MQ9"], ["mq-9", "mq9", "reaper"], ["B_UAV_02_dynamicLoadout_F"])
e("plane", ["RQ-1A Predator", "WingLoong-I"], [], ["rq-1", "predator", "wing loong"], ["USAF_MQ9", "B_UAV_02_dynamicLoadout_F"])
e("plane", ["RQ-1A Predator"], ["USAF_RQ4A", "B_UAV_02_dynamicLoadout_F", "O_UAV_02_dynamicLoadout_F", "B_UAV_05_F"], ["rq-4", "global hawk"], toDcsOnly=True)
e("plane", ["F-117A"], [], ["f-117", "f117", "nighthawk"], ["B_Plane_Fighter_01_Stealth_F"])

# ---------------- helicopters
e("heli", ["UH-60A", "SH-60B"], ["vtx_UH60M", "vtx_MH60M", "RHS_UH60M", "RHS_UH60M2", "B_Heli_Transport_01_F"], ["uh-60", "uh60", "mh-60", "mh60", "hh-60", "black hawk", "blackhawk", "sh-60", "seahawk"])
e("heli", ["AH-64D_BLK_II", "AH-64D", "AH-64A"], ["RHS_AH64D", "RHS_AH64DGrey"], ["ah-64", "ah64", "apache"], ["B_Heli_Attack_01_dynamicLoadout_F"])
e("heli", ["AH-1W"], ["RHS_AH1Z", "RHS_AH1Z_wd"], ["ah-1", "ah1z", "ah1w", "super cobra", "viper"], ["B_Heli_Attack_01_dynamicLoadout_F"])
e("heli", ["UH-1H"], ["rhs_uh1h_hidf", "rhs_uh1h_hidf_unarmed", "RHS_UH1Y", "RHS_UH1Y_UNARMED"], ["uh-1", "uh1", "huey"], ["B_Heli_Light_01_F"])
e("heli", ["CH-47Fbl1", "CH-47D"], ["RHS_CH_47F", "RHS_CH_47F_light", "PGS_MH47G_Block_1", "B_Heli_Transport_03_F"], ["ch-47", "ch47", "mh-47", "mh47", "chinook"])
e("heli", ["CH-53E"], ["rhsusf_CH53E_USMC"], ["ch-53", "ch53", "super stallion"], ["RHS_CH_47F"])
e("heli", ["Mi-24V"], ["RHS_Mi24V_vvs", "RHS_Mi24P_vvs", "rhsgref_cdf_b_Mi24D", "rhsgref_cdf_Mi24D"], ["mi-24", "mi24", "mi-35", "mi35", "hind"], ["O_Heli_Attack_02_dynamicLoadout_F"])
e("heli", ["Mi-24P"], ["RHS_Mi24P_vvs", "RHS_Mi24V_vvs", "rhsgref_cdf_b_Mi24D", "rhsgref_cdf_Mi24D"], ["mi-24", "mi24", "mi-35", "mi35", "hind"], ["O_Heli_Attack_02_dynamicLoadout_F"])
e("heli", ["Mi-8MT"], ["RHS_Mi8MTV3_vvs", "RHS_Mi8AMT_vvs", "RHS_Mi8mt_vvs", "rhsgref_cdf_reg_Mi8amt", "rhsgref_cdf_b_reg_Mi8amt", "rhsgref_ins_Mi8amt"], ["mi-8", "mi8", "mi-17", "mi17", "hip"], ["O_Heli_Light_02_unarmed_F"])
e("heli", ["Mi-28N"], ["rhs_mi28n_vvs"], ["mi-28", "mi28", "havoc"], ["O_Heli_Attack_02_dynamicLoadout_F"])
e("heli", ["Ka-50_3", "Ka-50"], ["RHS_Ka52_vvs"], ["ka-50", "ka50", "ka-52", "ka52", "black shark", "alligator"], ["O_Heli_Attack_02_dynamicLoadout_F"])
e("heli", ["Mi-26"], [], ["mi-26", "mi26"], ["RHS_Mi8MTV3_vvs", "O_Heli_Transport_04_F"])
e("heli", ["Ka-27"], [], ["ka-27", "ka27", "helix"], ["rhs_ka60_grey", "O_Heli_Light_02_unarmed_F"])
e("heli", ["Ka-27"], ["rhs_ka60_grey", "rhs_ka60_c"], ["ka-60", "kasatka"], toDcsOnly=True)
e("heli", ["OH58D", "OH-58D"], [], ["oh-58", "oh58", "kiowa"], ["RHS_MELB_MH6M", "B_Heli_Light_01_F"])
e("heli", ["OH58D"], ["RHS_MELB_MH6M", "RHS_MELB_AH6M", "RHS_MELB_H6M", "B_Heli_Light_01_F", "B_Heli_Light_01_dynamicLoadout_F"], ["mh-6", "ah-6", "little bird"], toDcsOnly=True)
e("heli", ["SA342M", "SA342L", "SA342Mistral", "SA342Minigun"], [], ["sa342", "sa 342", "gazelle"], ["RHS_MELB_H6M", "B_Heli_Light_01_F"])
e("heli", ["SH-3W"], [], ["sh-3", "sea king"], ["RHS_UH60M"])
e("heli", ["CHAP_TigerUHT"], [], ["tiger uht", "eurocopter tiger"], ["B_Heli_Attack_01_dynamicLoadout_F"])

# ---------------- air defence
e("tank", ["ZSU-23-4 Shilka"], ["rhs_zsu234_aa", "pook_ZSU_base", "rhsgref_cdf_b_zsu234", "rhsgref_ins_zsu234"], ["zsu-23-4", "zsu234", "shilka"], ["O_APC_Tracked_02_AA_F"])
e("static", ["ZU-23 Emplacement", "ZU-23 Emplacement Closed", "ZU-23 Closed Insurgent", "ZU-23 Insurgent"], ["RHS_ZU23_MSV", "pook_ZU23_base", "pook_ZU23_base_IND"], ["zu-23", "zu23"], ["O_static_AA_F"])
e("car", ["Ural-375 ZU-23", "Ural-375 ZU-23 Insurgent"], ["RHS_Ural_Zu23_MSV_01", "rhsgref_ins_ural_Zu23"], ["ural zu-23", "ural_zu23"], ["RHS_Ural_MSV_01"])
e("car", ["HL_ZU-23", "tt_ZU-23"], [], [], ["O_G_Offroad_01_AT_F", "O_G_Offroad_01_armed_F"])
e("tank", ["2S6 Tunguska"], ["pook_SA19_root"], ["tunguska", "2s6", "sa-19"], ["O_APC_Tracked_02_AA_F"])
e("apc", ["Osa 9A33 ln"], ["pook_SA8_OPFOR", "pook_SA8_BLUFOR", "pook_SA8_IND"], ["9a33", "9k33", "sa-8", "gecko"], ["O_APC_Wheeled_02_rcws_v2_F"])
e("tank", ["Tor 9A331"], ["pook_9K331_Root", "pook_9K331_Root_BLUFOR", "pook_9K331_Root_IND"], ["9a331", "9k331", "sa-15", "gauntlet"], ["O_APC_Tracked_02_AA_F"])
e("tank", ["CHAP_TorM2"], ["pook_9K332_Root", "pook_9K331_Root"], ["tor-m2", "9k332"], ["O_APC_Tracked_02_AA_F"])
e("tank", ["SA-11 Buk LN 9A310M1"], ["pook_9K37_Root", "pook_9K37_Root_BLUFOR", "pook_9K37_Root_IND"], ["9a310", "9k37", "buk", "sa-11"], ["O_APC_Tracked_02_AA_F"])
e("tank", ["SA-11 Buk SR 9S18M1"], ["pook_9S36_Root", "pook_9S36_Root_BLUFOR", "pook_9S36_Root_IND"], ["9s18", "9s36"], ["O_Radar_System_02_F"])
e("tank", ["SA-11 Buk CC 9S470M1"], [], ["9s470"], ["rhs_prp3_msv", "rhs_bmp1_msv"])
e("tank", ["Kub 2P25 ln"], [], ["2p25", "kub", "sa-6", "2k12"], ["pook_9K37_Root", "O_APC_Tracked_02_AA_F"])
e("tank", ["Kub 1S91 str"], [], ["1s91", "straight flush"], ["pook_9S36_Root", "pook_1S32_Base"])
e("apc", ["Strela-1 9P31"], [], ["9p31", "strela-1", "sa-9"], ["rhsgref_BRDM2_ATGM_msv", "O_APC_Wheeled_02_rcws_v2_F"])
e("tank", ["Strela-10M3"], [], ["strela-10", "9k35", "sa-13"], ["rhs_zsu234_aa", "O_APC_Tracked_02_AA_F"])
e("car", ["S-300PS 5P85C ln"], ["pook_5P85S_Base", "pook_5P85S_Base_BLUFOR", "pook_5P85S_Base_IND"], ["5p85c", "5p85s"], ["O_SAM_System_04_F"])
e("car", ["S-300PS 5P85D ln"], ["pook_5P85D_Base", "pook_5P85D_Base_BLUFOR", "pook_5P85D_Base_IND"], ["5p85d"], ["O_SAM_System_04_F"])
e("static", ["S-300PS 40B6M tr"], ["pook_30N6E_mast"], ["30n6", "40v6", "flap lid"], ["O_Radar_System_02_F"])
e("car", ["S-300PS 5H63C 30H6_tr"], ["pook_30N6E_Base", "pook_30N6E2_Base"], ["30n6"], ["O_Radar_System_02_F"])
e("static", ["S-300PS 64H6E sr"], ["pook_64N6E_base"], ["64n6", "big bird"], ["O_Radar_System_02_F"])
e("static", ["S-300PS 40B6MD sr"], ["pook_76N6_radar_OPFOR", "pook_76N6_radar"], ["76n6", "clam shell"], ["O_Radar_System_02_F"])
e("static", ["S-300PS 40B6MD sr_19J6", "RLS_19J6"], ["pook_96L6E_radar_OPFOR", "pook_96L6E_radar"], ["96l6", "19j6", "tin shield"], ["O_Radar_System_02_F"])
e("car", ["S-300PS 54K6 cp"], [], ["54k6"], ["pook_MAZ7910_base", "rhs_gaz66_r142_msv"])
e("static", ["S_75M_Volhov", "S-200_Launcher"], ["pook_SA2_static_root", "pook_SA2_static_root_BLUFOR", "pook_SA2_static_root_IND"], ["s-75", "sa-2", "volkhov"], ["O_SAM_System_04_F"])
e("static", ["SNR_75V", "RPC_5N62V"], ["pook_SNR75_radar_base", "pook_SNR75_radar_base_BLUFOR", "pook_SNR75_radar_base_IND"], ["snr-75", "snr75", "fan song"], ["O_Radar_System_02_F"])
e("static", ["5p73 s-125 ln"], ["pook_SA3_static_root", "pook_SA3_static_root_BLUFOR", "pook_SA3_static_root_IND"], ["5p73", "s-125", "sa-3", "goa"], ["O_SAM_System_04_F"])
e("static", ["snr s-125 tr"], ["pook_SA3_radar_base", "pook_SA3_radar_base_BLUFOR", "pook_SA3_radar_base_IND"], ["low blow"], ["O_Radar_System_02_F"])
e("car", ["p-19 s-125 sr"], ["pook_P19_Base", "pook_P19_Base_BLUFOR", "pook_P19_Base_IND"], ["p-19", "flat face"], ["pook_P12_root", "O_Radar_System_02_F"])
e("car", ["P14_SR", "Dog Ear radar"], [], ["p-14", "dog ear"], ["pook_P12_root", "O_Radar_System_02_F"])
e("static", ["1L13 EWR"], ["pook_Nebo_SV_radar", "pook_Nebo_SV_RUS"], ["1l13", "nebo-sv", "box spring"], ["O_Radar_System_02_F"])
e("static", ["55G6 EWR"], ["pook_Nebo_UE_radar", "pook_Nebo_UE_RUS"], ["55g6", "55zh6", "nebo-ue", "tall rack"], ["O_Radar_System_02_F"])
e("static", ["FPS-117", "FPS-117 Dome", "FPS-117 ECS"], ["pook_RADOME_BLUFOR_S"], ["fps-117"], ["B_Radar_System_01_F"])
e("static", ["Patriot ln"], ["pook_MIM104_PAC2_Base", "pook_MIM104_PAC3_Base", "B_SAM_System_03_F"], ["mim-104", "patriot"], ["B_SAM_System_03_F"])
e("static", ["Patriot str"], ["POOK_ANMPQ53_Base", "B_Radar_System_01_F"], ["mpq-53", "mpq-65"], ["B_Radar_System_01_F"])
e("car", ["Patriot cp", "Patriot ECS", "Patriot AMG", "Patriot EPP"], [], [], ["rhsusf_M1078A1P2_B_D_CP_fmtv_usarmy", "B_Truck_01_box_F"])
e("static", ["Hawk ln"], ["pook_MIM23_root", "pook_MIM23_root_OPFOR", "pook_MIM23_root_IND"], ["mim-23", "hawk ln"], ["B_SAM_System_03_F"])
e("static", ["Hawk sr"], ["pook_ANMPQ50_root", "pook_ANMPQ50_root_OPFOR"], ["mpq-50"], ["B_Radar_System_01_F"])
e("static", ["Hawk tr"], ["pook_ANMPQ61_root", "pook_ANMPQ61_root_OPFOR"], ["mpq-61", "mpq-46"], ["B_Radar_System_01_F"])
e("static", ["Hawk cwar"], ["pook_ANMPQ62_root", "pook_ANMPQ62_root_OPFOR"], ["mpq-62", "mpq-55"], ["B_Radar_System_01_F"])
e("static", ["Hawk pcp"], ["pook_BCP_root", "pook_BCP_root_OPFOR"], [], ["B_Truck_01_box_F"])
e("static", ["NASAMS_LN_B", "NASAMS_LN_C"], ["pook_NASAMS_battery_BASE", "pook_NASAMS_BASE"], ["nasams"], ["B_SAM_System_01_F"])
e("static", ["NASAMS_Radar_MPQ64F1"], ["pook_ANMPQ64_base"], ["mpq-64", "sentinel"], ["B_Radar_System_01_F"])
e("car", ["NASAMS_Command_Post"], [], [], ["rhsusf_M1078A1P2_B_D_CP_fmtv_usarmy", "B_Truck_01_box_F"])
e("car", ["HEMTT_C-RAM_Phalanx"], ["pook_CRAM_BASE"], ["c-ram", "phalanx", "centurion"], ["B_AAA_System_01_F"])
e("car", ["M1097 Avenger"], [], ["avenger"], ["rhsusf_m1025_d", "B_LSV_01_AT_F"])
e("tank", ["M48 Chaparral"], [], ["chaparral"], ["rhsusf_m113d_usarmy", "B_APC_Tracked_01_AA_F"])
e("tank", ["Vulcan"], [], ["m163", "vulcan"], ["rhsusf_m113d_usarmy", "B_APC_Tracked_01_AA_F"])
e("tank", ["Gepard", "Roland ADS"], [], ["gepard", "roland"], ["B_APC_Tracked_01_AA_F"])
e("tank", ["M6 Linebacker"], ["RHS_M6", "RHS_M6_wd"], ["linebacker"], ["B_APC_Tracked_01_AA_F"])
e("static", ["rapier_fsa_launcher", "rapier_fsa_optical_tracker_unit", "rapier_fsa_blindfire_radar"], [], ["rapier"], ["B_SAM_System_01_F"])
e("apc", ["HQ-7_LN_SP", "HQ-7_STR_SP"], [], ["hq-7"], ["pook_SA8_OPFOR", "O_APC_Wheeled_02_rcws_v2_F"])
e("car", ["CHAP_PantsirS1"], [], ["pantsir", "sa-22"], ["pook_SA19_root", "O_APC_Tracked_02_AA_F"])
e("static", ["S-60_Type59_Artillery"], ["pook_S60_base", "pook_S60_base_BLUFOR", "pook_S60_base_IND"], ["s-60", "s60"], ["O_static_AA_F"])
e("static", ["KS-19"], ["pook_KS19_base"], ["ks-19", "ks19"], ["O_static_AA_F"])
e("static", ["SON_9"], ["pook_SON9_base", "pook_SON9_base_BLUFOR", "pook_SON9_base_IND"], ["son-9", "son9", "fire can"], ["O_Radar_System_02_F"])
e("tank", ["ZSU_57_2"], ["pook_ZSU57_base", "pook_ZSU57_base_BLUFOR", "pook_ZSU57_base_IND"], ["zsu-57", "zsu57"], ["rhs_zsu234_aa"])
e("man", ["SA-18 Igla manpad", "SA-18 Igla-S manpad", "Igla manpad INS", "SA-18 Igla comm", "SA-18 Igla-S comm"], ["rhs_msv_aa", "rhs_vdv_aa", "O_Soldier_AA_F"], [], [])
e("man", ["Soldier stinger", "Stinger comm", "Stinger comm dsr"], ["rhsusf_army_ocp_aa", "B_Soldier_AA_F"], [], [])

# ---------------- armour
e("tank", ["T-72B3"], ["rhs_t72be_tv", "rhs_t72bd_tv"], ["t-72b3", "t72b3"], ["rhs_t72bb_tv", "O_MBT_02_cannon_F"])
e("tank", ["T-72B"], ["rhs_t72ba_tv", "rhs_t72bb_tv", "rhsgref_cdf_b_t72ba_tv", "rhsgref_ins_t72ba", "rhssaf_army_t72s"], ["t-72", "t72"], ["O_MBT_02_cannon_F"])
e("tank", ["T-80UD", "T-80B"], ["rhs_t80ue1", "rhs_t80u", "rhs_t80b", "rhs_t80bv", "rhsgref_cdf_b_t80u_tv"], ["t-80", "t80"], ["O_MBT_02_cannon_F"])
e("tank", ["T-90", "CHAP_T90M"], ["rhs_t90a_tv", "rhs_t90sm_tv"], ["t-90", "t90"], ["O_MBT_02_cannon_F"])
e("tank", ["T-90"], ["rhs_t14_tv"], ["t-14", "armata"], toDcsOnly=True)
e("tank", ["CHAP_T64BV", "CHAP_T84OplotM"], [], ["t-64", "t64", "t-84", "oplot"], ["rhs_t80u", "O_MBT_02_cannon_F"])
e("tank", ["T-55", "T62M", "TYPE-59", "T-34-85", "PT_76"], [], ["t-55", "t55", "t-62", "t62", "type 59", "t-34"], ["rhs_t72ba_tv", "O_MBT_02_cannon_F"])
e("tank", ["M1A2C_SEP_V3", "M-1 Abrams"], ["rhsusf_m1a2sep2d_usarmy", "rhsusf_m1a2sep1d_usarmy", "rhsusf_m1a1aimd_usarmy"], ["m1a1", "m1a2", "abrams"], ["B_MBT_01_cannon_F"])
e("tank", ["Merkava_Mk4"], ["B_MBT_01_cannon_F", "B_MBT_01_TUSK_F"], ["merkava"], [])
e("tank", ["Leopard-2", "Leopard-2A5", "leopard-2A4", "leopard-2A4_trs", "Leopard1A3"], ["I_MBT_03_cannon_F"], ["leopard"], ["rhsusf_m1a1aimd_usarmy"])
e("tank", ["Challenger2", "Leclerc", "M-60", "Chieftain_mk3", "ZTZ96B"], [], ["challenger", "leclerc", "m60", "chieftain", "ztz"], ["rhsusf_m1a1aimd_usarmy", "B_MBT_01_cannon_F"])
e("tank", ["BMP-1"], ["rhs_bmp1p_msv", "rhs_bmp1_msv", "rhsgref_cdf_b_bmp1", "rhsgref_ins_bmp1"], ["bmp-1", "bmp1"], ["O_APC_Tracked_02_cannon_F"])
e("tank", ["BMP-2"], ["rhs_bmp2_msv", "rhs_bmp2e_msv", "rhsgref_cdf_b_bmp2", "rhsgref_ins_bmp2"], ["bmp-2", "bmp2"], ["O_APC_Tracked_02_cannon_F"])
e("tank", ["BMP-3", "CHAP_BMP3_ERA"], ["rhs_bmp3m_msv", "rhs_bmp3mera_msv"], ["bmp-3", "bmp3"], ["O_APC_Tracked_02_cannon_F"])
e("tank", ["BMD-1", "BTR_D"], ["rhs_bmd1", "rhs_bmd1p", "rhs_bmd2"], ["bmd-1", "bmd1", "bmd-2", "bmd2", "btr-d"], ["O_APC_Tracked_02_cannon_F"])
e("tank", ["MTLB"], [], ["mt-lb", "mtlb"], ["rhs_bmp1_msv", "O_APC_Tracked_02_cannon_F"])
e("apc", ["BTR-82A", "BTR-80"], ["rhs_btr80a_msv", "rhs_btr80_msv"], ["btr-80", "btr80", "btr-82", "btr82"], ["O_APC_Wheeled_02_rcws_v2_F"])
e("apc", ["BTR-70"], ["rhs_btr70_msv", "rhsgref_cdf_b_btr70"], ["btr-70", "btr70"], ["rhs_btr80_msv"])
e("apc", ["BTR-60"], ["rhs_btr60_msv", "rhsgref_cdf_b_btr60"], ["btr-60", "btr60"], ["rhs_btr70_msv"])
e("apc", ["BRDM-2", "BRDM-2_malyutka"], ["rhsgref_BRDM2_msv", "rhsgref_BRDM2_ATGM_msv", "rhsgref_BRDM2_b"], ["brdm"], ["O_APC_Wheeled_02_rcws_v2_F"])
e("tank", ["M-2 Bradley"], ["RHS_M2A3", "RHS_M2A2"], ["bradley", "m2a2", "m2a3"], ["B_APC_Tracked_01_rcws_F"])
e("tank", ["M-113"], ["rhsusf_m113d_usarmy", "rhsusf_m113_usarmy", "rhsgref_hidf_m113a3_m2"], ["m113", "m-113"], ["B_APC_Tracked_01_rcws_F"])
e("apc", ["M1126 Stryker ICV", "CHAP_M1130"], ["rhsusf_stryker_m1126_m2_d", "rhsusf_stryker_m1126_m2_wd"], ["stryker", "m1126"], ["B_APC_Wheeled_01_cannon_F"])
e("apc", ["M1134 Stryker ATGM"], ["rhsusf_stryker_m1134_d", "rhsusf_stryker_m1134_wd"], ["m1134"], ["rhsusf_stryker_m1126_m2_d"])
e("apc", ["M1128 Stryker MGS"], [], ["m1128"], ["B_AFV_Wheeled_01_cannon_F", "rhsusf_stryker_m1126_m2_d"])
e("apc", ["LAV-25"], [], ["lav-25", "lav25"], ["rhsusf_stryker_m1126_m2_d", "B_APC_Wheeled_01_cannon_F"])
e("tank", ["AAV7"], [], ["aav7", "aav-7", "amtrac"], ["B_APC_Tracked_01_rcws_F"])
e("tank", ["MCV-80", "Marder"], [], ["warrior", "marder"], ["B_APC_Tracked_01_rcws_F"])
e("apc", ["TPZ", "VAB_Mephisto", "Cobra"], [], ["fuchs", "vab", "cobra"], ["B_APC_Wheeled_01_cannon_F"])
e("car", ["M1043 HMMWV Armament"], ["rhsusf_m1043_d_m2", "rhsusf_m1151_m2_v1_usarmy_d", "rhsusf_m1025_d_m2"], ["hmmwv", "humvee", "m1043", "m1151"], ["B_MRAP_01_hmg_F"])
e("car", ["M1045 HMMWV TOW"], ["rhsusf_m1045_d", "rhsusf_m1045_w"], ["m1045"], ["B_MRAP_01_F"])
e("car", ["Hummer"], ["rhsusf_m998_d_4dr", "rhsusf_m1025_d", "rhsusf_m1151_usarmy_d"], ["hmmwv", "humvee", "m998", "m1025"], ["B_MRAP_01_F"])
e("car", ["CHAP_MATV"], ["rhsusf_m1240a1_usarmy_d", "rhsusf_m1240a1_m2_usarmy_d"], ["m-atv", "matv", "m1240"], ["B_MRAP_01_F"])
e("car", ["MaxxPro_MRAP"], [], ["maxxpro"], ["rhsusf_M1232_usarmy_d", "B_MRAP_01_F"])
e("car", ["Tigr_233036"], ["rhs_tigr_msv", "rhs_tigr_m_msv"], ["tigr", "gaz-2330"], ["O_MRAP_02_F"])
e("car", ["UAZ-469"], ["RHS_UAZ_MSV_01", "rhsgref_ins_uaz", "rhsgref_cdf_reg_uaz"], ["uaz"], ["O_G_Offroad_01_F", "C_Offroad_01_F"])
e("car", ["Ural-4320T", "Ural-375", "Ural-4320-31", "Ural ATsP-6", "Ural-375 PBU", "Ural-4320 APA-5D"], ["RHS_Ural_MSV_01", "RHS_Ural_Open_MSV_01", "rhsgref_ins_ural"], ["ural"], ["O_Truck_02_covered_F"])
e("car", ["ATZ-10", "ATZ-5", "ATMZ-5", "TZ-22_KrAZ", "ATZ-60_Maz", "ural_atz5_civil"], ["RHS_Ural_Fuel_MSV_01", "rhs_kraz255b1_fuel_msv"], [], ["O_Truck_02_fuel_F"])
e("car", ["KAMAZ Truck", "kamaz_tent_civil"], ["rhs_kamaz5350_msv"], ["kamaz"], ["O_Truck_03_covered_F"])
e("car", ["GAZ-66", "gaz-66_civil"], ["rhs_gaz66_msv"], ["gaz-66", "gaz66"], ["O_Truck_02_covered_F"])
e("car", ["ZIL-131 KUNG", "ZiL-131 APA-80", "ZIL-4331", "zil-131_civil", "ZIL-135"], ["rhs_zil131_msv", "rhsgref_ins_zil131"], ["zil-131", "zil131"], ["O_Truck_02_covered_F"])
e("car", ["KrAZ6322"], ["rhs_kraz255b1_flatbed_msv"], ["kraz"], ["O_Truck_03_covered_F"])
e("car", ["M 818", "CHAP_M1083"], ["rhsusf_M1078A1P2_D_fmtv_usarmy", "rhsusf_M1078A1P2_WD_fmtv_usarmy"], ["m818", "m-818", "fmtv", "m1078", "m1083"], ["B_Truck_01_covered_F"])
e("car", ["M978 HEMTT Tanker", "HEMTT TFFT"], ["rhsusf_M978A4_usarmy_d", "rhsusf_M977A4_usarmy_d"], ["hemtt", "m977", "m978"], ["B_Truck_01_fuel_F"])
e("car", ["Land_Rover_101_FC", "Land_Rover_109_S3"], [], ["land rover", "landrover"], ["C_Offroad_01_F"])
e("car", ["VAZ Car"], [], [], ["C_Hatchback_01_F"])
e("car", ["IKARUS Bus", "LAZ Bus", "LiAZ Bus", "Trolley bus"], [], ["ikarus", "liaz"], ["C_Van_01_transport_F"])
e("car", ["GAZ-3307", "GAZ-3308", "MAZ-6303"], [], [], ["C_Truck_02_transport_F", "O_Truck_02_covered_F"])

# ---------------- artillery
e("tank", ["SAU Gvozdika"], ["rhs_2s1_tv", "rhsgref_cdf_b_2s1"], ["2s1", "gvozdika"], ["O_MBT_02_arty_F"])
e("tank", ["SAU Akatsia"], ["rhs_2s3_tv"], ["2s3", "akatsiya", "akatsia"], ["O_MBT_02_arty_F"])
e("tank", ["SAU Msta"], [], ["2s19", "msta"], ["O_MBT_02_arty_F", "rhs_2s3_tv"])
e("tank", ["SAU 2-C9"], [], ["2s9", "nona"], ["rhs_sprut_vdv", "rhs_bmd2"])
e("tank", ["M-109", "SpGH_Dana", "T155_Firtina", "PLZ05"], ["rhsusf_m109d_usarmy", "rhsusf_m109_usarmy"], ["m109", "m-109", "paladin"], ["B_MBT_01_arty_F"])
e("car", ["Grad-URAL", "Grad_FDDM"], ["RHS_BM21_MSV_01", "rhsgref_ins_BM21"], ["bm-21", "bm21", "grad"], ["I_Truck_02_MRL_F"])
e("car", ["Uragan_BM-27", "Smerch", "Smerch_HE", "CHAP_TOS1A"], [], ["uragan", "smerch", "bm-27", "bm-30", "tos-1"], ["RHS_BM21_MSV_01", "I_Truck_02_MRL_F"])
e("tank", ["MLRS", "MLRS FDDM"], ["B_MBT_01_mlrs_F"], ["m270", "mlrs"], [])
e("car", ["CHAP_M142_GMLRS_M30", "CHAP_M142_GMLRS_M31", "CHAP_M142_ATACMS_M39A1", "CHAP_M142_ATACMS_M48"], ["rhsusf_M142_usarmy_D", "rhsusf_M142_usarmy_WD"], ["himars", "m142"], ["B_MBT_01_mlrs_F"])
e("static", ["2B11 mortar"], ["rhs_2b14_82mm_msv"], ["2b11", "2b14", "podnos"], ["O_Mortar_01_F"])
e("static", ["L118_Unit"], [], ["l118", "light gun"], ["RHS_M119_D"])
e("static", ["L118_Unit"], ["RHS_M119_D", "RHS_M119_WD", "rhs_D30_msv"], ["m119", "d-30", "d30"], toDcsOnly=True)
e("static", ["2B11 mortar"], ["RHS_M252_D", "RHS_M252_WD", "B_Mortar_01_F", "O_Mortar_01_F", "I_Mortar_01_F"], ["m252", "mortar"], toDcsOnly=True)
e("car", ["Scud_B", "CHAP_9K720_HE", "CHAP_9K720_Cluster"], ["rhs_9k79"], ["scud", "iskander", "9k720", "9k79", "tochka"], ["O_Truck_03_device_F"])

# ---------------- infantry
e("man", ["Soldier M4", "Soldier M4 GRG", "JTAC"], ["rhsusf_army_ocp_rifleman", "B_Soldier_F"], [], [])
e("man", ["Soldier M249"], ["rhsusf_army_ocp_autorifleman", "B_Soldier_AR_F"], [], [])
e("man", ["Paratrooper AKS-74", "Paratrooper RPG-16"], ["rhs_vdv_rifleman", "O_Soldier_F"], [], [])
e("man", ["Infantry AK", "Soldier AK", "Infantry AK ver2", "Infantry AK ver3", "Soldier RPG"], ["rhs_msv_rifleman", "O_Soldier_F"], [], [])
e("man", ["Infantry AK Ins"], ["rhsgref_ins_rifleman", "O_G_Soldier_F"], [], [])

fallback = {
    # Arma classes per kind, indexed by Arma side 0 east, 1 west, 2 independent, 3 civilian (vanilla, always loaded)
    "arma": {
        "plane":  ["O_Plane_CAS_02_dynamicLoadout_F", "B_Plane_CAS_01_dynamicLoadout_F", "I_Plane_Fighter_03_dynamicLoadout_F", "C_Plane_Civil_01_F"],
        "heli":   ["O_Heli_Light_02_unarmed_F", "B_Heli_Transport_01_F", "I_Heli_Transport_02_F", "C_Heli_Light_01_civil_F"],
        "tank":   ["O_MBT_02_cannon_F", "B_MBT_01_cannon_F", "I_MBT_03_cannon_F", "O_MBT_02_cannon_F"],
        "apc":    ["O_APC_Wheeled_02_rcws_v2_F", "B_APC_Wheeled_01_cannon_F", "I_APC_Wheeled_03_cannon_F", "O_APC_Wheeled_02_rcws_v2_F"],
        "car":    ["O_MRAP_02_F", "B_MRAP_01_F", "I_MRAP_03_F", "C_Offroad_01_F"],
        "static": ["O_HMG_01_high_F", "B_HMG_01_high_F", "I_HMG_01_high_F", "O_HMG_01_high_F"],
        "man":    ["O_Soldier_F", "B_Soldier_F", "I_Soldier_F", "C_man_1"],
        "boat":   ["O_Boat_Armed_01_hmg_F", "B_Boat_Armed_01_minigun_F", "I_Boat_Armed_01_minigun_F", "C_Boat_Civil_01_F"],
    },
    # DCS types per kind for Arma units, by DCS coalition
    "dcs": {
        "plane":  {"red": "Su-25T", "blue": "A-10C", "neutral": "Yak-52"},
        "heli":   {"red": "Mi-8MT", "blue": "UH-60A", "neutral": "UH-1H"},
        "tank":   {"red": "T-72B", "blue": "M-1 Abrams", "neutral": "T-55"},
        "apc":    {"red": "BTR-80", "blue": "M1126 Stryker ICV", "neutral": "BRDM-2"},
        "car":    {"red": "UAZ-469", "blue": "Hummer", "neutral": "VAZ Car"},
        "static": {"red": "ZU-23 Emplacement", "blue": "Soldier M249", "neutral": "ZU-23 Insurgent"},
        "man":    {"red": "Infantry AK", "blue": "Soldier M4", "neutral": "Infantry AK Ins"},
        "boat":   {"red": "", "blue": "", "neutral": ""},
    },
}

# ---------- checks
dcs_types = json.load(open("/tmp/dcs_types.json"))
known_dcs = set(dcs_types["planes"]) | set(dcs_types["helis"]) | {t for v in dcs_types["vehicles"].values() for t in v}
bad = []
for i, d in enumerate(E):
    for c in d["arma"] + d["standin"]:
        if c.lower() not in idx or scope(c) < 1:
            bad.append(f"arma class {c} (entry {i})")
    for t in d["dcs"]:
        if t not in known_dcs and t != "OH-58D":
            bad.append(f"dcs type {t!r} (entry {i})")
for kind, lst in fallback["arma"].items():
    for c in lst:
        if c.lower() not in idx or scope(c) < 1: bad.append(f"fallback {c}")
for kind, m in fallback["dcs"].items():
    for t in m.values():
        if t and t not in known_dcs: bad.append(f"fallback dcs {t}")
print("entries", len(E), "| problems:", len(bad)); print("\n".join(bad))
if "--write" in sys.argv:
    out = {"version": 1, "note": "Edit freely. Entries are tried top to bottom. See tools/mktypemap.py for field meanings.", "entries": E, "fallback": fallback}
    json.dump(out, open(sys.argv[-1], "w"), indent=1)
    print("written", sys.argv[-1])
