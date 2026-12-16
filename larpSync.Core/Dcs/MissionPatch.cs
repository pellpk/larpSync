using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using larpSync.Core.Arma;

namespace larpSync.Core.Dcs;

/// <summary>
/// Makes a copy of a DCS mission (.miz) with Arma's date, time of day and clouds. DCS can't change those once a
/// mission is running, so the DCS server loads this copy right after the original (see larpSync-hook.lua).
/// </summary>
public static class MissionPatch
{
    /// <summary>Writes the patched copy into <paramref name="outDir"/> and returns its path.</summary>
    public static string Write(string mizPath, string outDir, ArmaEnv env)
    {
        Directory.CreateDirectory(outDir);
        string outPath = Path.Combine(outDir, Path.GetFileNameWithoutExtension(mizPath).Replace("_larpSync", "") + "_larpSync.miz");
        string tmp = outPath + ".tmp";
        using (var src = ZipFile.OpenRead(mizPath))
        using (var dst = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            foreach (var e in src.Entries)
            {
                var n = dst.CreateEntry(e.FullName, CompressionLevel.Optimal);
                using var r = e.Open();
                using var w = n.Open();
                if (e.FullName == "mission")
                {
                    string text;
                    using (var sr = new StreamReader(r, Encoding.UTF8)) text = sr.ReadToEnd();
                    var bytes = Encoding.UTF8.GetBytes(Apply(text, env));
                    w.Write(bytes, 0, bytes.Length);
                }
                else r.CopyTo(w);
            }
        }
        File.Move(tmp, outPath, true);
        return outPath;
    }

    /// <summary>Changes the mission file's text: start time, date and clouds.</summary>
    public static string Apply(string mission, ArmaEnv env)
    {
        var d = env.Date;
        if (d.Length >= 5)
        {
            int seconds = Math.Clamp(d[3], 0, 23) * 3600 + Math.Clamp(d[4], 0, 59) * 60;
            mission = Regex.Replace(mission, @"(\[""start_time""\]\s*=\s*)[\d.]+", m => m.Groups[1].Value + seconds);
            mission = Regex.Replace(mission, @"\[""date""\]\s*=\s*\{[^{}]*\}",
                $"[\"date\"] = {{ [\"Day\"] = {d[2]}, [\"Year\"] = {d[0]}, [\"Month\"] = {d[1]}, }}");
        }
        mission = Regex.Replace(mission, @"\[""clouds""\]\s*=\s*\{[^{}]*\}", Clouds(env.Overcast, env.Rain));
        return mission;
    }

    // Arma overcast (0..1) and rain to a DCS cloud preset. Base 2600 m is above the Bekaa valley floor (~900 m).
    private static string Clouds(double overcast, double rain)
    {
        string? preset = overcast switch
        {
            < 0.15 => null,
            < 0.35 => "Preset2",
            < 0.55 => "Preset6",
            < 0.75 => "Preset11",
            _ => rain > 0.2 ? "RainyPreset1" : "Preset23",
        };
        var sb = new StringBuilder("[\"clouds\"] = { [\"thickness\"] = 200, [\"density\"] = 0, ");
        if (preset != null) sb.Append("[\"preset\"] = \"").Append(preset).Append("\", ");
        sb.Append("[\"base\"] = 2600, [\"iprecptns\"] = 0, }");
        return sb.ToString();
    }

    /// <summary>The DCS fog for Arma's fog: (visibility m, thickness m); visibility 0 = no fog.</summary>
    public static (double Visibility, double Thickness) Fog(double fog, double decay, double baseAsl)
    {
        if (fog < 0.05) return (0, 0);
        double vis = 50 + 9950 * Math.Pow(1 - Math.Clamp(fog, 0, 1), 3);
        // Arma fog thins out exponentially above its base; about 2/decay above it is clear. No decay = fog everywhere.
        double thick = decay < 0.0005 ? 5000 : baseAsl + 2 / decay;
        return (Math.Round(vis), Math.Round(Math.Clamp(thick, 100, 5000)));
    }
}
