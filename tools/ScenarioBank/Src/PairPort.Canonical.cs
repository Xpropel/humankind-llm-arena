using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

public static partial class PairPort
{
    private static readonly char[] FloatMarkers = { '.', 'e', 'E' };

    private static string CasefoldKey(string s) =>
        s.Replace("ß", "ss", StringComparison.Ordinal).Replace("ẞ", "ss", StringComparison.Ordinal).ToLowerInvariant();

    internal static string CanonicalJson(JsonNode? node)
    {
        var sb = new StringBuilder();
        WriteCanonical(sb, node);
        return sb.ToString();
    }

    private static int CompareRunes(string a, string b)
    {
        var ea = a.EnumerateRunes();
        var eb = b.EnumerateRunes();
        while (true)
        {
            bool ha = ea.MoveNext(), hb = eb.MoveNext();
            if (!ha || !hb) return ha == hb ? 0 : (ha ? 1 : -1);
            int cmp = ea.Current.Value.CompareTo(eb.Current.Value);
            if (cmp != 0) return cmp;
        }
    }

    private static void WriteCanonical(StringBuilder sb, JsonNode? node)
    {
        if (node == null) { sb.Append("null"); return; }
        if (node is JsonObject obj)
        {
            sb.Append('{');
            bool first = true;
            foreach (var kv in obj.OrderBy(p => p.Key, Comparer<string>.Create(CompareRunes)))
            {
                if (!first) sb.Append(',');
                first = false;
                WritePyString(sb, kv.Key);
                sb.Append(':');
                WriteCanonical(sb, kv.Value);
            }
            sb.Append('}');
            return;
        }
        if (node is JsonArray arr)
        {
            sb.Append('[');
            for (int i = 0; i < arr.Count; i++)
            {
                if (i > 0) sb.Append(',');
                WriteCanonical(sb, arr[i]);
            }
            sb.Append(']');
            return;
        }
        var v = (JsonValue)node;
        var kind = v.GetValueKind();
        if (kind == JsonValueKind.String) WritePyString(sb, v.GetValue<string>());
        else if (kind == JsonValueKind.Number) WritePyNumber(sb, v);
        else if (kind == JsonValueKind.True) sb.Append("true");
        else if (kind == JsonValueKind.False) sb.Append("false");
        else sb.Append("null");
    }

    private static void WritePyString(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (char ch in s)
        {
            if (ch == '"') sb.Append("\\\"");
            else if (ch == '\\') sb.Append("\\\\");
            else if (ch == '\b') sb.Append("\\b");
            else if (ch == '\f') sb.Append("\\f");
            else if (ch == '\n') sb.Append("\\n");
            else if (ch == '\r') sb.Append("\\r");
            else if (ch == '\t') sb.Append("\\t");
            else if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
            else sb.Append(ch);
        }
        sb.Append('"');
    }

    private static void WritePyNumber(StringBuilder sb, JsonValue v)
    {
        string raw = v.ToJsonString();
        if (raw.IndexOfAny(FloatMarkers) < 0) { sb.Append(raw); return; }
        double d = double.Parse(raw, NumberStyles.Float, CultureInfo.InvariantCulture);
        Require(double.IsFinite(d), "Non-finite JSON number");
        if (d == 0.0) { sb.Append(double.IsNegative(d) ? "-0.0" : "0.0"); return; }
        string g = d.ToString("G", CultureInfo.InvariantCulture);
        bool neg = g[0] == '-';
        if (neg) g = g[1..];
        int eIdx = g.IndexOf('E');
        int exp = eIdx >= 0 ? int.Parse(g[(eIdx + 1)..], CultureInfo.InvariantCulture) : 0;
        string mant = eIdx >= 0 ? g[..eIdx] : g;
        int dotIdx = mant.IndexOf('.');
        string digits = dotIdx >= 0 ? mant.Remove(dotIdx, 1) : mant;
        int leadPos = dotIdx >= 0 ? dotIdx : digits.Length;
        int firstNonZero = 0;
        while (firstNonZero < digits.Length && digits[firstNonZero] == '0') firstNonZero++;
        digits = digits[firstNonZero..].TrimEnd('0');
        exp += leadPos - firstNonZero - 1;
        if (neg) sb.Append('-');
        if (exp >= -4 && exp < 16)
        {
            if (exp < 0) sb.Append("0.").Append('0', -exp - 1).Append(digits);
            else if (exp + 1 >= digits.Length) sb.Append(digits).Append('0', exp + 1 - digits.Length).Append(".0");
            else sb.Append(digits.AsSpan(0, exp + 1)).Append('.').Append(digits.AsSpan(exp + 1));
        }
        else
        {
            sb.Append(digits[0]);
            if (digits.Length > 1) sb.Append('.').Append(digits.AsSpan(1));
            sb.Append(exp >= 0 ? "e+" : "e-").Append(Math.Abs(exp).ToString("D2", CultureInfo.InvariantCulture));
        }
    }
}
