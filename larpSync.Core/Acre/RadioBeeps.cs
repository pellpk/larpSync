using System.Reflection;
using System.Text.RegularExpressions;

namespace larpSync.Core.Acre;

/// <summary>
/// ACRE2's own radio sounds, played the way ACRE plays them: each one is sent once to the ACRE TeamSpeak plugin
/// ("loadSound", in base64 chunks) and then triggered with "playLoadedSound" at the radio's volume, in its ear.
/// The sound files are ACRE2's (sys_sounds), (c) ACRE2Team, GPLv3, unchanged.
/// </summary>
internal static class RadioBeeps
{
    /// <summary>The PRC-117F's sounds: PTT down, PTT up, and someone starting and stopping on the radio.</summary>
    public enum Kind { TxStart, TxEnd, RxStart, RxEnd }

    private static readonly string[] Classes = { "Acre_GenericBeep", "Acre_GenericClickOn", "Acre_GenericClickOff" };

    private static string ClassFor(Kind kind)
    {
        if (kind == Kind.TxStart) return "Acre_GenericBeep";
        if (kind == Kind.RxStart) return "Acre_GenericClickOn";
        return "Acre_GenericClickOff";
    }

    /// <summary>Hands the plugin every sound (call after each connect to the plugin).</summary>
    public static void Load(AcrePipe pipe)
    {
        foreach (string name in Classes)
        {
            List<string> chunks = Chunks(name);
            for (int i = 0; i < chunks.Count; i++)
                pipe.Send("loadSound", name, i + 1, chunks.Count, chunks[i]);
        }
    }

    /// <summary>Plays one sound. Ear: -1 left, 0 both, 1 right. Volume 0..1.</summary>
    public static void Play(AcrePipe pipe, Kind kind, int ear, double volume)
    {
        if (!pipe.Connected) return;
        double v = Math.Clamp(volume, 0, 1);
        // class, position (ear * 2, 0, 0), direction (0, 1, 0), volume, not a world sound
        pipe.Send("playLoadedSound", ClassFor(kind), ear * 2, 0, 0, 0, 1, 0, v, false);
    }

    // ACRE's .b64 files are SQF: ACRE_B64_FILE = ["chunk", "chunk", ..., ""]; ACRE sends every element as one chunk
    private static List<string> Chunks(string name)
    {
        Assembly asm = typeof(RadioBeeps).Assembly;
        string? resource = null;
        foreach (string r in asm.GetManifestResourceNames())
        {
            if (r.EndsWith(name + ".b64")) { resource = r; break; }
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
