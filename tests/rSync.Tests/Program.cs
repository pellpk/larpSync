// Quick checks for rSync.Core without either game running:
//   1. the coordinate maths against known points
//   2. the type map loads and answers sensibly
//   3. a loopback through the real rSync_x64.dll: this program plays the Arma side (callExtension) and
//      connects to it with ArmaLink like the app does.
// Run:  dotnet run -- <path to rSync_x64.dll>
using System.Runtime.InteropServices;
using System.Text;
using rSync.Core.Arma;
using rSync.Core.Geo;
using rSync.Core.Mapping;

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
string dll = args.Length > 0 ? args[0] : "rSync_x64.dll";
NativeLibrary.SetDllImportResolver(typeof(Ext).Assembly, (name, _, _) => name == "rSync_x64" ? NativeLibrary.Load(dll) : IntPtr.Zero);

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
Call("send", "[\"hello\",\"rSync 0.2.0\",\"rakostar_bekaavalley\",\"test mission\",12.5,\"2.12.0\"]");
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

await link.DisconnectAsync();
await Task.Delay(200);
got.Clear(); { string l; while ((l = Call("poll")) != "") got.Add(l); }
Check("Arma sees the app leave", got.Any(g => g.EndsWith("|[\"bye\"]")), string.Join("  ", got));
Call("stop");

// ---- cockpit radios (SRS export format), parse + over UDP like DCS sends it
const string srsJson = """{"name":"Viper 1-1","unit":"F-16C_50","unitId":16777472,"seat":0,"selected":1,"ptt":true,"capabilities":{"dcsPtt":true,"dcsIFF":true},"radios":[{"name":"INTERCOM","freq":100,"modulation":2,"volume":1},{"name":"AN/ARC-164","freq":251000000,"modulation":0,"volume":0.8},{"name":"AN/ARC-222","freq":127500000,"modulation":0,"volume":0.5},{"name":"","freq":0,"modulation":3,"volume":1},{"name":"HF","freq":3000000,"modulation":0,"volume":1}]} """;
var ci = rSync.Core.Dcs.CockpitRadios.Parse(srsJson);
Check("cockpit: parses SRS export", ci != null && ci.Aircraft == "F-16C_50" && ci.Radios.Count == 5 && ci.Selected == 1 && ci.Ptt && ci.CockpitPtt, $"{ci?.Aircraft} {ci?.Radios.Count} radios");
Check("cockpit: UHF 251 usable", ci!.Radios[1].UsableInAcre && Math.Abs(ci.Radios[1].FrequencyMHz - 251) < 1e-9 && Math.Abs(ci.Radios[1].Volume - 0.8) < 1e-9);
Check("cockpit: off radio and HF not usable", !ci.Radios[3].UsableInAcre && ci.Radios[3].Off && !ci.Radios[4].UsableInAcre);
var spec = rSync.Core.Dcs.CockpitRadios.Parse("""{"name":"Unknown","unit":"Observer","radios":[]}""");
Check("cockpit: spectator is not an aircraft", spec != null && spec.Aircraft == "" && !spec.IsCurrent);
using (var cr = new rSync.Core.Dcs.CockpitRadios())
{
    rSync.Core.Dcs.CockpitInfo? got2 = null;
    cr.Updated += c => got2 = c;
    bool started = cr.Start();
    using var send = new System.Net.Sockets.UdpClient();
    var bytes = Encoding.UTF8.GetBytes(srsJson + "\n");
    send.Send(bytes, bytes.Length, "127.0.0.1", rSync.Core.Dcs.CockpitRadios.Port);
    for (int i = 0; i < 40 && got2 == null; i++) await Task.Delay(25);
    Check("cockpit: received over UDP 9184", started && got2?.IsCurrent == true, $"{got2?.Aircraft}");
}

Console.WriteLine(fails == 0 ? "\nALL PASSED" : $"\n{fails} FAILED");
return fails == 0 ? 0 : 1;

static class Ext
{
    [DllImport("rSync_x64", CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern int RVExtensionArgs(StringBuilder output, uint outputSize, string function, string[] argv, uint argc);
}
