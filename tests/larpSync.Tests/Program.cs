// Quick checks for larpSync.Core without either game running:
//   1. the coordinate maths against known points
//   2. the type map loads and answers sensibly
//   3. a loopback through the real larpSync_x64.dll: this program plays the Arma side (callExtension) and
//      connects to it with ArmaLink like the app does.
// Run:  dotnet run -- <path to larpSync_x64.dll>
using System.Runtime.InteropServices;
using System.Text;
using larpSync.Core.Arma;
using larpSync.Core.Geo;
using larpSync.Core.Mapping;

int fails = 0;
void Check(string what, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what} {detail}");
    if (!ok) fails++;
}

// ---- 1. coordinates (reference values from pyproj)
var (ax, ay) = Bekaa.ToArma(33.85, 35.975);
Check("lat/lon -> Arma", Math.Abs(ax - 10239.962) < 0.01 && Math.Abs(ay - 10239.988) < 0.01, $"({ax:F3}, {ay:F3})");
var (dx, dz) = Bekaa.ToDcs(33.85, 35.975);
Check("lat/lon -> DCS", Math.Abs(dz - 2909.022) < 0.01 && Math.Abs(dx - (-130223.612)) < 0.01, $"(x {dx:F3}, z {dz:F3})");
var (lat, lon) = Bekaa.ToLatLon(3454.644, 4495.107);
Check("Arma -> lat/lon", Math.Abs(lat - 33.80) < 1e-6 && Math.Abs(lon - 35.90) < 1e-6, $"({lat:F7}, {lon:F7})");
double rot = Bekaa.DcsToArmaRotation(33.85, 35.975);
Check("DCS north vs Arma north", Math.Abs(rot) < 5, $"({rot:F3} deg)");
double back = Bekaa.ArmaDirToDcsHeading(90 + rot, 10240, 10240);
Check("Arma dir -> DCS heading", Math.Abs(back - 90) < 0.05, $"({back:F3})");

// ---- 2. type map
var map = TypeMap.Load(args.Length > 1 ? args[1] : null);
Check("type map loads", map.Entries.Count > 100, $"({map.Entries.Count} entries)");
Check("F-16C_50 -> AG_F16C", map.ForDcs("F-16C_50")?.Arma.FirstOrDefault() == "AG_F16C");
Check("rhs_t72bb_tv -> T-72B", map.ToDcs("rhs_t72bb_tv", "tank", "red") == "T-72B");
Check("unknown CUP T-72 by keyword", map.ToDcs("CUP_O_T72_RU", "tank", "red", new ArmaClassInfo("CUP_O_T72_RU", "T-72", "tank", Array.Empty<string>())) == "T-72B");
Check("unknown car -> fallback", map.ToDcs("C_Hatchback_01_F", "car", "neutral") == "VAZ Car");

// ---- 3. loopback through the DLL
string dll = args.Length > 0 ? args[0] : "larpSync_x64.dll";
NativeLibrary.SetDllImportResolver(typeof(Ext).Assembly, (name, _, _) => name == "larpSync_x64" ? NativeLibrary.Load(dll) : IntPtr.Zero);

string Call(string f, params string[] a)
{
    var sb = new StringBuilder(20480);
    Ext.RVExtensionArgs(sb, (uint)sb.Capacity, f, a, (uint)a.Length);
    return sb.ToString();
}
string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

Check("extension starts", Call("start", "50199", Q("127.0.0.1"), Q("sekrit")).StartsWith("listening"), Call("status"));

await using (var bad = new ArmaLink())
{
    bool refused = false;
    try { await bad.ConnectAsync("127.0.0.1", 50199, "wrong", "sync", "test"); }
    catch (System.Security.Authentication.AuthenticationException) { refused = true; }
    Check("wrong key refused", refused);
}

Check("nested message doesnt crash", !larpSync.Core.Sqf.SqfArray.TryParse(new string('[', 200000), out _));

var link = new ArmaLink();
ArmaHello? hello = null; ArmaUnit? unit = null; ArmaClassInfo? cls = null;
link.Hello += h => hello = h;
link.UnitReceived += u => unit = u;
link.ClassReceived += c => cls = c;
await link.ConnectAsync("127.0.0.1", 50199, "sekrit", "sync", "test");
Check("right key accepted", link.Connected, $"(app id {link.AppId})");

var got = new List<string>();
for (int i = 0; i < 50 && got.Count < 2; i++)
{
    await Task.Delay(50);
    string l; while ((l = Call("poll")) != "") got.Add(l);
}
Check("Arma sees the app join", got.Any(g => g.EndsWith("|[\"join\"]")), string.Join("  ", got));
Check("Arma sees the app's hello", got.Any(g => g.Contains("[\"hello\",\"sync\",\"test\"")));

// Arma side sends hello, a class and a unit, like fn_server.sqf does
Call("send", "[\"hello\",\"larpSync 0.2.0\",\"rakostar_bekaavalley\",\"test mission\",12.5,\"2.12.0\"]");
Call("send", "[\"cls\",\"rhs_t72bb_tv\",\"T-72B (obr. 1984g)\",\"tank\",[\"rhs_t72bb_tv\",\"rhs_t72ba_tv\",\"Tank_F\"]]");
Call("send", "[\"a\",7,\"tank\",0,[10000,9000,950.5],123.4,\"rhs_t72bb_tv\",\"Sgt Bloggs\",true]");
for (int i = 0; i < 40 && unit == null; i++) await Task.Delay(50);
Check("app gets Arma's hello", hello?.World == "rakostar_bekaavalley" && hello.AcreVersion == "2.12.0", $"{hello}");
Check("app gets class info", cls?.Parents.Count == 3, $"{cls?.Class} {cls?.DisplayName}");
Check("app gets Arma unit", unit != null && unit.Id == 7 && Math.Abs(unit.Pos.Z - 950.5) < 1e-6 && unit.IsPlayer, $"{unit}");

// app sends a type and a unit to Arma
link.SendType("F-16C_50", "plane", map.ForDcs("F-16C_50"));
link.SendUnit(new DcsUnitForArma("16777472", "F-16C_50", 1, new ArmaVec(1, 2, 3), new ArmaVec(0, 1, 0), new ArmaVec(0, 0, 1), new ArmaVec(0, 200, 0), "Viper 1-1 \"quoted\"", 1500));
got.Clear();
for (int i = 0; i < 40 && got.Count < 2; i++)
{
    await Task.Delay(50);
    string l; while ((l = Call("poll")) != "") got.Add(l);
}
Check("Arma gets the type", got.Any(g => g.Contains("[\"type\",\"F-16C_50\",\"plane\",[\"AG_F16C\"]")), got.FirstOrDefault() ?? "");
Check("Arma gets the unit (string id, quotes doubled)", got.Any(g => g.Contains("[\"u\",\"16777472\",\"F-16C_50\",1,[1,2,3]") && g.Contains("\"Viper 1-1 \"\"quoted\"\"\"")), got.LastOrDefault() ?? "");

// ---- combat: Arma -> app (explosion, hit, smoke, lasers) and app -> Arma (weapons, impact, guns, dead)
ArmaBoom? boom = null; (string, double)? hitd = null; (ArmaVec, int)? smokeGot = null; List<ArmaSpot>? spotsGot = null;
link.Boom += b => boom = b;
link.UnitHit += (id, p) => hitd = (id, p);
link.Smoke += (p, c) => smokeGot = (p, c);
link.Spots += l => spotsGot = l;
Call("send", "[\"boom\",[100,200,950.5],0.5,66]");
Call("send", "[\"hitd\",\"16777472\",0.6]");
Call("send", "[\"smoke\",[10,20,30],1]");
Call("send", "[\"lz\",[[\"L2:5\",0,[1,2,3],[10,20,30],1688,42],[\"I2:7\",1,[1,2,3],[11,21,31],0,-1]]]");
for (int i = 0; i < 40 && (boom == null || spotsGot == null || smokeGot == null || hitd == null); i++) await Task.Delay(25);
Check("app gets Arma explosion", boom != null && Math.Abs(boom.Power - 66) < 1e-9 && Math.Abs(boom.Pos.Z - 950.5) < 1e-9, $"{boom}");
Check("app gets hit on DCS unit", hitd?.Item1 == "16777472" && Math.Abs(hitd.Value.Item2 - 0.6) < 1e-9, $"{hitd}");
Check("app gets smoke", smokeGot?.Item2 == 1, $"{smokeGot}");
Check("app gets laser + IR spots", spotsGot?.Count == 2 && spotsGot[0].Code == 1688 && spotsGot[0].SourceId == 42 && spotsGot[1].Kind == 1, spotsGot == null ? "" : string.Join(" ", spotsGot));

link.SendWeapons(new[] { new DcsWeaponForArma("7", 3, new ArmaVec(1, 2, 3), new ArmaVec(0, 0, -100), new ArmaVec(0, 0, -1), "GBU_12") });
link.SendImpact("7", 3, 87, new ArmaVec(1, 2, 3), 0.5, new ArmaVec(0, 0, -100), false, "GBU_12", 42);
link.SendGuns(new[] { ("16777472", 30, 65) });
link.SendDead("16777472");
got.Clear();
for (int i = 0; i < 40 && got.Count < 4; i++)
{
    await Task.Delay(50);
    string l; while ((l = Call("poll")) != "") got.Add(l);
}
Check("Arma gets weapons in flight", got.Any(g => g.Contains("[\"wl\",[[\"7\",3,[1,2,3],[0,0,-100],[0,0,-1],\"GBU_12\"]]]")), got.FirstOrDefault() ?? "");
Check("Arma gets impact", got.Any(g => g.Contains("[\"wx\",\"7\",3,87,[1,2,3],0.5,[0,0,-100],false,\"GBU_12\",42]")));
Check("Arma gets guns firing", got.Any(g => g.Contains("[\"guns\",[[\"16777472\",30,65]]]")));
Check("Arma gets dead", got.Any(g => g.Contains("[\"dead\",\"16777472\"]")), string.Join("  ", got));

// DCS Lua for combat builds (syntax checked separately)
var lua = larpSync.Core.Dcs.DcsLua.Combat(new[] { new larpSync.Core.Dcs.DcsLua.Boom(1, 2, 0, 66) }, new[] { ("16777472", 0.6) },
    new[] { new larpSync.Core.Dcs.DcsLua.SmokeInfo(1, 2, 1) }, new[] { new larpSync.Core.Dcs.DcsLua.SpotInfo("L2:5", 0, "larpSync_42", 1, 2, 3, 1688) });
Check("DCS combat call", lua.Contains("larpSync.boom({{1,2,0,66}})") && lua.Contains("larpSync.spots({{\"L2:5\",0,\"larpSync_42\",1,2,3,1688}})"), lua);

// ---- fast updates for moving vehicles
ArmaUnit? fast = null;
link.FastUnitReceived += u => fast = u;
Call("send", "[\"af\",7,\"tank\",0,[10010,9000,950.5],90,\"rhs_t72bb_tv\",\"\",false,false,[10,0,0]]");
for (int i = 0; i < 40 && fast == null; i++) await Task.Delay(25);
Check("app gets fast vehicle update", fast?.Id == 7 && fast.Velocity?.X == 10 && fast.Pos.X == 10010, $"{fast}");

// ---- weapon map, kills
var wmap = larpSync.Core.Mapping.WeaponMap.Load(Path.Combine(AppContext.BaseDirectory, "weapons.json"));
Check("weapon map: GBU-12", wmap.ForDcs("GBU_12").FirstOrDefault() == "Bo_GBU12_LGB", string.Join(",", wmap.ForDcs("GBU_12")));
Check("weapon map: APKWS before Hydra", wmap.ForDcs("HYDRA_70_APKWS").FirstOrDefault() == "M_PG_AT", string.Join(",", wmap.ForDcs("HYDRA_70_APKWS")));
Check("weapon map: unknown", wmap.ForDcs("SOMETHING_NEW").Count == 0);
string? killed = null;
link.UnitKilled += id => killed = id;
Call("send", "[\"kill\",\"16777472\"]");
for (int i = 0; i < 40 && killed == null; i++) await Task.Delay(25);
Check("app gets Arma kill of a DCS unit", killed == "16777472", killed ?? "");
var killLua = larpSync.Core.Dcs.DcsLua.Combat(Array.Empty<larpSync.Core.Dcs.DcsLua.Boom>(), Array.Empty<(string, double)>(),
    Array.Empty<larpSync.Core.Dcs.DcsLua.SmokeInfo>(), null, new[] { "16777472" });
Check("DCS kill call", killLua.Contains("larpSync.kill({\"16777472\"})"), killLua);

// ---- map markers, time/weather
List<ArmaMarker>? mkGot = null; ArmaEnv? envGot = null;
link.Markers += l => mkGot = l;
link.Env += e => envGot = e;
Call("send", "[\"mk\",[[\"_USER_DEFINED #2/1/1\",1,0,\"TGT\",[100,200],[1,1],0,[1,0,0,1],true],[\"_USER_DEFINED #2/2/0\",-1,1,\"\",[0,0,10,10,20,0],[1,1],0,[0,0,0,1],true]]]");
Call("send", "[\"env\",[2035,6,24,21,30],0.6,0.3,0.01,900,0]");
for (int i = 0; i < 40 && (mkGot == null || envGot == null); i++) await Task.Delay(25);
Check("app gets Arma markers", mkGot?.Count == 2 && mkGot[0].Text == "TGT" && mkGot[0].Side == 1 && mkGot[1].Points.Length == 6, mkGot == null ? "" : string.Join(" ", mkGot.Select(m => m.Name)));
Check("app gets Arma time/weather", envGot?.Date.SequenceEqual(new[] { 2035, 6, 24, 21, 30 }) == true && Math.Abs(envGot.Fog - 0.3) < 1e-9, $"{envGot}");
link.SendDcsMarks(new[] { new DcsMarkForArma(12, new[] { 1, 2 }, 2, "SAM \"site\"", 1000.26, 2000, "Hawg 1") });
got.Clear();
for (int i = 0; i < 40 && got.Count < 1; i++) { await Task.Delay(50); string l; while ((l = Call("poll")) != "") got.Add(l); }
Check("Arma gets DCS F10 marks", got.Any(g => g.Contains("[\"dmk\",[[12,[1,2],2,\"SAM \"\"site\"\"\",[1000.3,2000],\"Hawg 1\"]]]")), string.Join("  ", got));

const string miz = "mission = { [\"date\"] = { [\"Day\"] = 1, [\"Year\"] = 2016, [\"Month\"] = 6, }, [\"weather\"] = { [\"clouds\"] = { [\"thickness\"] = 200, [\"density\"] = 0, [\"preset\"] = \"Preset1\", [\"base\"] = 300, [\"iprecptns\"] = 0, }, }, [\"start_time\"] = 28800, }";
var patched = larpSync.Core.Dcs.MissionPatch.Apply(miz, new ArmaEnv(new[] { 2035, 6, 24, 21, 30 }, 0.8, 0, 0, 0, 0.5));
Check("mission gets Arma's time", patched.Contains("[\"start_time\"] = 77400") && patched.Contains("[\"Day\"] = 24, [\"Year\"] = 2035, [\"Month\"] = 6"), patched);
Check("mission gets Arma's clouds", patched.Contains("RainyPreset1") && !patched.Contains("= \"Preset1\""), "");
var fogNone = larpSync.Core.Dcs.MissionPatch.Fog(0, 0, 0);
var fogThick = larpSync.Core.Dcs.MissionPatch.Fog(0.5, 0.01, 900);
Check("fog mapping", fogNone.Visibility == 0 && fogThick.Visibility > 1000 && fogThick.Visibility < 1500 && fogThick.Thickness == 1100, $"{fogThick}");
var marksLua = larpSync.Core.Dcs.DcsLua.Marks(new[] { new larpSync.Core.Dcs.DcsLua.MarkDraw("m1", "s", -1, 0, "TGT", new[] { (1.0, 2.0) }, 0, new[] { 1.0, 0, 0, 1 }, true) });
Check("DCS marks call", marksLua.Contains("larpSync.marks({{\"m1\",\"s\",-1,0,\"TGT\",{{1,2}},0,{1,0,0,1},true}})"), marksLua);

await link.DisconnectAsync();
await Task.Delay(200);
got.Clear(); { string l; while ((l = Call("poll")) != "") got.Add(l); }
Check("Arma sees the app leave", got.Any(g => g.EndsWith("|[\"bye\"]")), string.Join("  ", got));
Call("stop");

// ---- cockpit radios (SRS export format), parse + over UDP like DCS sends it
const string srsJson = """{"name":"Viper 1-1","unit":"F-16C_50","unitId":16777472,"seat":0,"selected":1,"ptt":true,"capabilities":{"dcsPtt":true,"dcsIFF":true},"radios":[{"name":"INTERCOM","freq":100,"modulation":2,"volume":1},{"name":"AN/ARC-164","freq":251000000,"modulation":0,"volume":0.8},{"name":"AN/ARC-222","freq":127500000,"modulation":0,"volume":0.5},{"name":"","freq":0,"modulation":3,"volume":1},{"name":"HF","freq":3000000,"modulation":0,"volume":1}]} """;
var ci = larpSync.Core.Dcs.CockpitRadios.Parse(srsJson);
Check("cockpit: parses SRS export", ci != null && ci.Aircraft == "F-16C_50" && ci.Radios.Count == 5 && ci.Selected == 1 && ci.Ptt && ci.CockpitPtt, $"{ci?.Aircraft} {ci?.Radios.Count} radios");
Check("cockpit: UHF 251 usable", ci!.Radios[1].UsableInAcre && Math.Abs(ci.Radios[1].FrequencyMHz - 251) < 1e-9 && Math.Abs(ci.Radios[1].Volume - 0.8) < 1e-9);
Check("cockpit: off radio and HF not usable", !ci.Radios[3].UsableInAcre && ci.Radios[3].Off && !ci.Radios[4].UsableInAcre);
var spec = larpSync.Core.Dcs.CockpitRadios.Parse("""{"name":"Unknown","unit":"Observer","radios":[]}""");
Check("cockpit: spectator is not an aircraft", spec != null && spec.Aircraft == "" && !spec.IsCurrent);
using (var cr = new larpSync.Core.Dcs.CockpitRadios())
{
    larpSync.Core.Dcs.CockpitInfo? got2 = null;
    cr.Updated += c => got2 = c;
    bool started = cr.Start();
    using var send = new System.Net.Sockets.UdpClient();
    var bytes = Encoding.UTF8.GetBytes(srsJson + "\n");
    send.Send(bytes, bytes.Length, "127.0.0.1", larpSync.Core.Dcs.CockpitRadios.Port);
    for (int i = 0; i < 40 && got2 == null; i++) await Task.Delay(25);
    Check("cockpit: received over UDP 9184", started && got2?.IsCurrent == true, $"{got2?.Aircraft}");
}

Console.WriteLine(fails == 0 ? "\nALL PASSED" : $"\n{fails} FAILED");
return fails == 0 ? 0 : 1;

static class Ext
{
    [DllImport("larpSync_x64", CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern int RVExtensionArgs(StringBuilder output, uint outputSize, string function, string[] argv, uint argc);
}
