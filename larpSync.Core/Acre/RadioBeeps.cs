using System.Reflection;
using System.Text.RegularExpressions;

namespace larpSync.Core.Acre;

// radio click sounds from acre2 (c) ACRE2Team, GPLv3
internal static class RadioBeeps
{
    public enum Kind { TxStart, TxEnd, RxStart, RxEnd }

    private static readonly string[] Classes = { "Acre_GenericBeep", "Acre_GenericClickOn", "Acre_GenericClickOff" };

    private static string ClassFor(Kind kind)
    {
        if (kind == Kind.TxStart) return "Acre_GenericBeep";
        if (kind == Kind.RxStart) return "Acre_GenericClickOn";
        return "Acre_GenericClickOff";
    }

    // send the sounds to the plugin, do this every time we connect
    public static void Load(AcrePipe pipe)
    {
        foreach (string name in Classes)
        {
            List<string> chunks = Chunks(name);
            for (int i = 0; i < chunks.Count; i++)
                pipe.Send("loadSound", name, i + 1, chunks.Count, chunks[i]);
        }
    }

    // -1 left, 0 both, 1 right
    public static void Play(AcrePipe pipe, Kind kind, int ear, double volume)
    {
        if (!pipe.Connected) return;
        double v = Math.Clamp(volume, 0, 1);
        pipe.Send("playLoadedSound", ClassFor(kind), ear * 2, 0, 0, 0, 1, 0, v, false);
    }

    // pull the sound out of the .b64 file
    private static List<string> Chunks(string name)
    {
        Assembly asm = typeof(RadioBeeps).Assembly;
        string? resource = null;
        foreach (string r in asm.GetManifestResourceNames())
        {
            if (r.EndsWith(name + ".b64"))
            {
                resource = r;
                break;
            }
        }
        List<string> list = new List<string>();
        if (resource == null) return list;
        using (Stream? s = asm.GetManifestResourceStream(resource))
        {
            if (s == null) return list;
            using (StreamReader reader = new StreamReader(s))
            {
                string text = reader.ReadToEnd();
                foreach (Match m in Regex.Matches(text, "\"([^\"]*)\"")) list.Add(m.Groups[1].Value);
            }
        }
        return list;
    }
}
