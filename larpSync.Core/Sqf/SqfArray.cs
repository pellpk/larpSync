using System.Globalization;
using System.Text;

namespace larpSync.Core.Sqf;

// reads and writes sqf arrays
public static class SqfArray
{
    // arma never sends more than about 5 arrays inside each other
    private const int MaxDepth = 50;

    // Write("u", 17, true) turns into ["u",17,true]
    public static string Write(params object?[] values)
    {
        StringBuilder sb = new StringBuilder();
        WriteValue(sb, values);
        return sb.ToString();
    }

    private static void WriteValue(StringBuilder sb, object? v)
    {
        switch (v)
        {
            case null: sb.Append("nil"); break;
            case string s: sb.Append('"').Append(s.Replace("\"", "\"\"").Replace('\n', ' ').Replace('\r', ' ')).Append('"'); break;
            case bool b: sb.Append(b ? "true" : "false"); break;
            case double d: sb.Append(Num(d)); break;
            case float f: sb.Append(Num(f)); break;
            case int or long or uint or short or byte: sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture)); break;
            case System.Collections.IEnumerable e:
                sb.Append('[');
                bool first = true;
                foreach (object? item in e)
                {
                    if (!first) sb.Append(',');
                    WriteValue(sb, item);
                    first = false;
                }
                sb.Append(']');
                break;
            default: sb.Append(Num(Convert.ToDouble(v, CultureInfo.InvariantCulture))); break;
        }
    }

    private static string Num(double d) =>
        double.IsFinite(d) ? d.ToString("0.######", CultureInfo.InvariantCulture) : "0";

    // throws if its broken
    public static object?[] Parse(string text)
    {
        int i = 0;
        Skip(text, ref i);
        object? v = ParseValue(text, ref i, 0);
        if (v is not object?[] arr) throw new FormatException("not an SQF array: " + text);
        return arr;
    }

    public static bool TryParse(string text, out object?[] values)
    {
        try
        {
            values = Parse(text);
            return true;
        }
        catch (FormatException)
        {
            values = Array.Empty<object?>();
            return false;
        }
    }

    private static void Skip(string t, ref int i) { while (i < t.Length && char.IsWhiteSpace(t[i])) i++; }

    private static object? ParseValue(string t, ref int i, int depth)
    {
        if (depth > MaxDepth) throw new FormatException("too many arrays inside each other");
        Skip(t, ref i);
        if (i >= t.Length) throw new FormatException("unexpected end");
        char c = t[i];
        if (c == '[')
        {
            i++;
            List<object?> list = new List<object?>();
            Skip(t, ref i);
            if (i < t.Length && t[i] == ']')
            {
                i++;
                return list.ToArray();
            }
            while (true)
            {
                list.Add(ParseValue(t, ref i, depth + 1));
                Skip(t, ref i);
                if (i >= t.Length) throw new FormatException("unclosed array");
                if (t[i] == ',')
                {
                    i++;
                    continue;
                }
                if (t[i] == ']')
                {
                    i++;
                    return list.ToArray();
                }
                throw new FormatException($"unexpected '{t[i]}' at {i}");
            }
        }
        if (c == '"' || c == '\'')
        {
            char q = c;
            i++;
            StringBuilder sb = new StringBuilder();
            while (true)
            {
                if (i >= t.Length) throw new FormatException("unclosed string");
                if (t[i] == q)
                {
                    // two quotes in a row is just one quote
                    if (i + 1 < t.Length && t[i + 1] == q)
                    {
                        sb.Append(q);
                        i += 2;
                        continue;
                    }
                    i++;
                    return sb.ToString();
                }
                sb.Append(t[i++]);
            }
        }
        int start = i;
        while (i < t.Length && t[i] != ',' && t[i] != ']' && !char.IsWhiteSpace(t[i])) i++;
        string tok = t[start..i];
        if (tok == "true") return true;
        if (tok == "false") return false;
        if (tok is "nil" or "any" or "<null>") return null;
        if (double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d;
        throw new FormatException($"bad value '{tok}' at {start}");
    }
}
