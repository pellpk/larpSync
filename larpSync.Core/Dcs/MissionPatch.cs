using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using larpSync.Core.Arma;

namespace larpSync.Core.Dcs;

// copies a mission and puts arma's time and weather in, because dcs is shit and cant change it mid mission
public static class MissionPatch
{
    // returns where it saved the copy
    public static string Write(string mizPath, string outDir, ArmaEnv env)
    {
        Directory.CreateDirectory(outDir);
        string outPath = Path.Combine(outDir, Path.GetFileNameWithoutExtension(mizPath).Replace("_larpSync", "") + "_larpSync.miz");
        string tmp = outPath + ".tmp";
        using (ZipArchive src = ZipFile.OpenRead(mizPath))
        using (ZipArchive dst = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            foreach (ZipArchiveEntry e in src.Entries)
            {
                ZipArchiveEntry n = dst.CreateEntry(e.FullName, CompressionLevel.Optimal);
                using Stream r = e.Open();
                using Stream w = n.Open();
                if (e.FullName == "mission")
                {
                    string text;
                    using (StreamReader sr = new StreamReader(r, Encoding.UTF8)) text = sr.ReadToEnd();
                    byte[] bytes = Encoding.UTF8.GetBytes(Apply(text, env));
                    w.Write(bytes, 0, bytes.Length);
                }
                else r.CopyTo(w);
            }
        }
        File.Move(tmp, outPath, true);
        return outPath;
    }

    public static string Apply(string mission, ArmaEnv env)
    {
        int[] d = env.Date;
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

    // 2600 m keeps the clouds out of the valley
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
        StringBuilder sb = new StringBuilder("[\"clouds\"] = { [\"thickness\"] = 200, [\"density\"] = 0, ");
        if (preset != null) sb.Append("[\"preset\"] = \"").Append(preset).Append("\", ");
        sb.Append("[\"base\"] = 2600, [\"iprecptns\"] = 0, }");
        return sb.ToString();
    }

    // both in metres, 0 visibility means no fog
    public static (double Visibility, double Thickness) Fog(double fog, double decay, double baseAsl)
    {
        if (fog < 0.05) return (0, 0);
        double vis = 50 + 9950 * Math.Pow(1 - Math.Clamp(fog, 0, 1), 3);
        // arma's fog gets thinner the higher you go
        double thick = decay < 0.0005 ? 5000 : baseAsl + 2 / decay;
        return (Math.Round(vis), Math.Round(Math.Clamp(thick, 100, 5000)));
    }
}
