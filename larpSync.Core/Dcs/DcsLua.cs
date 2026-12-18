using System.Globalization;
using System.Reflection;
using System.Text;

namespace larpSync.Core.Dcs;

// lua that runs inside the dcs mission
public static class DcsLua
{
    // lua is now in larpSync.lua!
    public static readonly string Init = LoadLua();

    private static string LoadLua()
    {
        Assembly asm = typeof(DcsLua).Assembly;
        using (Stream? file = asm.GetManifestResourceStream("larpSync.lua"))
        {
            if (file == null) throw new FileNotFoundException("larpSync.lua isn't in the dll");
            using (StreamReader reader = new StreamReader(file))
            {
                return reader.ReadToEnd();
            }
        }
    }

    // returns "noinit" if the mission restarted
    public static string Snap(double ax0, double ax1, double az0, double az1, double gx0, double gx1, double gz0, double gz1, bool ground) =>
        $"if not larpSync then return \"noinit\" end return larpSync.snap({N(ax0)},{N(ax1)},{N(az0)},{N(az1)},{N(gx0)},{N(gx1)},{N(gz0)},{N(gz1)},{(ground ? "true" : "false")})";

    // coalition is 0 neutral, 1 red, 2 blue, and glide is for things that move
    public sealed record Static(string Name, string Type, int Coalition, double X, double Z, double HeadingRad, bool Dead = false,
        double Damage = 0, bool Glide = false, double Vx = 0, double Vz = 0);

    public static string Statics(IEnumerable<Static> list)
    {
        StringBuilder sb = new StringBuilder("if not larpSync then return \"noinit\" end return larpSync.statics({");
        bool first = true;
        foreach (Static s in list)
        {
            if (!first) sb.Append(',');
            sb.Append('{').Append(Str(s.Name)).Append(',').Append(Str(s.Type)).Append(',').Append(s.Coalition)
              .Append(',').Append(N(s.X)).Append(',').Append(N(s.Z)).Append(',').Append(N(s.HeadingRad))
              .Append(',').Append(s.Dead ? "true" : "false").Append(',').Append(N(s.Damage))
              .Append(',').Append(s.Glide ? "true" : "false").Append(',').Append(N(s.Vx)).Append(',').Append(N(s.Vz)).Append('}');
            first = false;
        }
        return sb.Append("})").ToString();
    }

    public const string WSnap = "if not larpSync or not larpSync.wsnap then return \"noinit\" end return larpSync.wsnap()";

    // power is in kg
    public sealed record Boom(double X, double Z, double Agl, double Power);
    // kind is 0 for a laser, 1 for an ir pointer
    public sealed record SpotInfo(string Key, int Kind, string Source, double X, double Y, double Z, int Code);
    // colour is 0 green, 1 red, 2 white, 3 orange, 4 blue
    public sealed record SmokeInfo(double X, double Z, int Colour);

    // if spots is null we leave the lasers alone
    public static string Combat(IReadOnlyList<Boom> booms, IReadOnlyList<(string UnitId, double Power)> hits,
        IReadOnlyList<SmokeInfo> smoke, IReadOnlyList<SpotInfo>? spots, IReadOnlyList<string>? kills = null)
    {
        StringBuilder sb = new StringBuilder("if not larpSync or not larpSync.boom then return \"noinit\" end ");
        if (booms.Count > 0)
            sb.Append("larpSync.boom({").Append(string.Join(",", booms.Select(b => $"{{{N(b.X)},{N(b.Z)},{N(b.Agl)},{N(b.Power)}}}"))).Append("}) ");
        if (hits.Count > 0)
            sb.Append("larpSync.hit({").Append(string.Join(",", hits.Select(h => $"{{{Str(h.UnitId)},{N(h.Power)}}}"))).Append("}) ");
        if (kills is { Count: > 0 })
            sb.Append("larpSync.kill({").Append(string.Join(",", kills.Select(Str))).Append("}) ");
        if (smoke.Count > 0)
            sb.Append("larpSync.smoke({").Append(string.Join(",", smoke.Select(s => $"{{{N(s.X)},{N(s.Z)},{s.Colour}}}"))).Append("}) ");
        if (spots != null)
            sb.Append("larpSync.spots({").Append(string.Join(",", spots.Select(s =>
                $"{{{Str(s.Key)},{s.Kind},{Str(s.Source)},{N(s.X)},{N(s.Y)},{N(s.Z)},{s.Code}}}"))).Append("}) ");
        return sb.Append("return 0").ToString();
    }

    // source is who's wearing it, "" if its on the ground
    public sealed record StrobeInfo(string Key, string Source, double X, double Z, double Agl);

    public static string Strobes(IEnumerable<StrobeInfo> list) =>
        "if not larpSync or not larpSync.strobes then return \"noinit\" end return larpSync.strobes({" +
        string.Join(",", list.Select(s => $"{{{Str(s.Key)},{Str(s.Source)},{N(s.X)},{N(s.Z)},{N(s.Agl)}}}")) + "})";

    // kind is 0 mark, 1 line, 2 circle, 3 quad, and coalition -1 means everyone
    public sealed record MarkDraw(string Name, string Signature, int Coalition, int Kind, string Text,
        IReadOnlyList<(double X, double Z)> Points, double Radius, double[] Rgba, bool Filled);

    public static string Marks(IEnumerable<MarkDraw> list)
    {
        StringBuilder sb = new StringBuilder("if not larpSync or not larpSync.marks then return \"noinit\" end return larpSync.marks({");
        sb.Append(string.Join(",", list.Select(m =>
            $"{{{Str(m.Name)},{Str(m.Signature)},{m.Coalition},{m.Kind},{Str(m.Text)}," +
            $"{{{string.Join(",", m.Points.Select(p => $"{{{N(p.X)},{N(p.Z)}}}"))}}},{N(m.Radius)}," +
            $"{{{string.Join(",", m.Rgba.Select(N))}}},{(m.Filled ? "true" : "false")}}}")));
        return sb.Append("})").ToString();
    }

    public const string Panels = "if not larpSync or not larpSync.panels then return \"noinit\" end return larpSync.panels()";

    public static string DcsStatics(double minX, double maxX, double minZ, double maxZ) =>
        $"if not larpSync or not larpSync.dstatics then return \"noinit\" end return larpSync.dstatics({N(minX)},{N(maxX)},{N(minZ)},{N(maxZ)})";

    public static string KillStatic(string name) =>
        "if not larpSync or not larpSync.killStatic then return 0 end return larpSync.killStatic(" + Str(name) + ")";

    // in metres, 0 visibility means no fog
    public static string Fog(double visibility, double thickness) =>
        $"if not larpSync or not larpSync.fog then return \"noinit\" end return larpSync.fog({N(visibility)},{N(thickness)})";

    public const string Clear = "if larpSync then return larpSync.clear() end return 0";

    private static string N(double d) => d.ToString("0.###", CultureInfo.InvariantCulture);

    // make it safe to put in lua
    public static string Str(string s)
    {
        StringBuilder sb = new StringBuilder("\"");
        foreach (char c in s)
        {
            if (c == '"' || c == '\\') sb.Append('\\').Append(c);
            else if (c < 32) sb.Append(' ');
            else sb.Append(c);
        }
        return sb.Append('"').ToString();
    }
}
