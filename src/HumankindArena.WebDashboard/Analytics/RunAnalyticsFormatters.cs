using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.WebDashboard;

internal sealed partial class RunAnalyticsIndexer
{
    // ==================== FORMATTING & TRANSLATION HELPERS ====================
    private static string ParseBuyoutItem(string diff)
    {
        if (string.IsNullOrWhiteSpace(diff)) return "";
        // Format: Buyout completed in Carthage (`Research Quarter (`Extension_Base_Science`)`)! Paid=`1612.0` Money
        var mItem = Regex.Match(diff, @"completed in [^(`!]+\(`?([^(`!]+)", RegexOptions.IgnoreCase);
        if (mItem.Success)
        {
            string rawItem = mItem.Groups[1].Value.Trim();
            string low = rawItem.ToLowerInvariant();
            if (low.Contains("farmers quarter")) return "Farmers Quarter";
            if (low.Contains("makers quarter")) return "Makers Quarter";
            if (low.Contains("market quarter")) return "Market Quarter";
            if (low.Contains("research quarter")) return "Research Quarter";
            if (low.Contains("commons quarter")) return "Commons Quarter";
            if (low.Contains("garrison")) return "Garrison";
            if (low.Contains("harbour") || low.Contains("harbor")) return "Harbor";
            if (low.Contains("hamlet")) return "Hamlet";
            if (low.Contains("artisans")) return "Artisans Quarter";
            if (WonderNames.TryGetValue(rawItem, out var wz)) return wz;
            return Shorten(rawItem, 12);
        }
        var mCity = Regex.Match(diff, @"completed in ([^!(`]+)", RegexOptions.IgnoreCase);
        return mCity.Success ? mCity.Groups[1].Value.Trim() + " project" : "";
    }

    private static string FormatAffinityAbility(string ab)
    {
        if (ab.Contains("science", StringComparison.OrdinalIgnoreCase)) return "Collective Minds (Industry to Science)";
        if (ab.Contains("industry", StringComparison.OrdinalIgnoreCase) || ab.Contains("builder", StringComparison.OrdinalIgnoreCase)) return "Land Raiser (Science to Industry)";
        if (ab.Contains("aesthete", StringComparison.OrdinalIgnoreCase) || ab.Contains("cultur", StringComparison.OrdinalIgnoreCase)) return "Cultural Blitz";
        if (ab.Contains("money", StringComparison.OrdinalIgnoreCase) || ab.Contains("merchant", StringComparison.OrdinalIgnoreCase)) return "Merchant taxation";
        if (ab.Contains("agrarian", StringComparison.OrdinalIgnoreCase) || ab.Contains("food", StringComparison.OrdinalIgnoreCase)) return "Agrarian migration";
        if (ab.Contains("militarist", StringComparison.OrdinalIgnoreCase) || ab.Contains("iron", StringComparison.OrdinalIgnoreCase)) return "Iron Reserves";
        if (ab.Contains("expansionist", StringComparison.OrdinalIgnoreCase)) return "Annex territory";
        return $"Affinity · {Shorten(ab, 10)}";
    }

    private static string ClassifyDistrictCategory(string def)
    {
        string d = def.ToLowerInvariant();
        if (d.Contains("wonder")) return "Wonder";
        if (d.Contains("holysite")) return "Holy Site";
        if (d.Contains("base_money")) return "Market Quarter";
        if (d.Contains("base_science")) return "Research Quarter";
        if (d.Contains("base_industry")) return "Makers Quarter";
        if (d.Contains("base_food")) return "Farmers Quarter";
        if (d.Contains("harbour") || d.Contains("harbor")) return "Harbor";
        if (d.Contains("strategic") || d.Contains("luxury")) return "Resource district";
        if (d.Contains("publicorder")) return "Commons Quarter";
        if (d.Contains("military") || d.Contains("garrison")) return "Garrison";
        if (d.Contains("citycenter") || d.Contains("administrative")) return "City center";
        return "Emblematic district";
    }

    private static string FormatCivicTitle(string def, string fallback) =>
        CivicTitleNames.TryGetValue(def, out var label) ? label : fallback;

    private static string FormatCivicChoice(string choice, string fallback)
    {
        string key = (choice ?? "").Trim();
        if (CivicChoiceNames.TryGetValue(key, out var label)) return label;
        return string.IsNullOrEmpty(key) ? fallback : key;
    }

    private static string FormatWonder(string raw) =>
        WonderNames.TryGetValue((raw ?? "").Trim(), out var label) ? label : (raw ?? "");

    private static string FormatResource(string raw) =>
        ResourceNames.TryGetValue((raw ?? "").Trim(), out var label) ? label : (raw ?? "");

    private static string FormatTenet(string raw) =>
        TenetNames.TryGetValue(raw, out var label) ? label : raw.Replace("ReligionTenet_", "");

    private static string FormatOrientation(string orient, string axis, double val)
    {
        if (Math.Abs(val) < 1.5) return "Neutral";
        if (axis.Contains("Economic", StringComparison.OrdinalIgnoreCase)) return val < 0 ? "Collectivism" : "Individualism";
        if (axis.Contains("Geopolitic", StringComparison.OrdinalIgnoreCase)) return val < 0 ? "Homeland" : "World";
        if (axis.Contains("Order", StringComparison.OrdinalIgnoreCase)) return val < 0 ? "Liberty" : "Authority";
        if (axis.Contains("Social", StringComparison.OrdinalIgnoreCase)) return val < 0 ? "Tradition" : "Progress";
        return orient;
    }

    private static string FormatReligionDisplayName(
        int relIdx,
        Dictionary<int, ReligionSnap> rels,
        Dictionary<int, int> histFounders,
        Dictionary<int, EmpireAnalyticsSnap> emps)
    {
        if (relIdx == 0) return "Animism";
        if (relIdx == 1) return "State Atheism";
        if (relIdx == 2) return "City-state worship";
        if (rels.TryGetValue(relIdx, out var r) && r.AdoptedTenets.Any(x => x.Contains("Atheist", StringComparison.OrdinalIgnoreCase)))
            return "State Atheism";
        int fIdx = histFounders.TryGetValue(relIdx, out int hf) ? hf : (rels.TryGetValue(relIdx, out var r2) ? r2.FounderEmpireIndex : -1);
        if (fIdx >= 0 && emps.TryGetValue(fIdx, out var founder) && !string.IsNullOrWhiteSpace(founder.FactionName))
            return $"{founder.FactionName} faith";
        return $"Faith #{relIdx}";
    }

    private static string NormalizeDiploState(string st)
    {
        if (string.IsNullOrWhiteSpace(st) || st.Equals("Unknown", StringComparison.OrdinalIgnoreCase) || st.Contains("Partial", StringComparison.OrdinalIgnoreCase))
            return "Unknown";
        if (st.Equals("War", StringComparison.OrdinalIgnoreCase)) return "War";
        if (st.Equals("Alliance", StringComparison.OrdinalIgnoreCase)) return "Alliance";
        if (st.Equals("NonAggression", StringComparison.OrdinalIgnoreCase)) return "NonAggression";
        return "Peace";
    }

    private static string FormatEmpShort(Dictionary<int, EmpireAnalyticsSnap> emps, int idx) =>
        emps.TryGetValue(idx, out var e) && !string.IsNullOrWhiteSpace(e.FactionName) ? e.FactionName : $"E{idx}";

    private static string FormatDiploState(string st) =>
        DiploStateNames.TryGetValue(st ?? "", out var label) ? label : (st ?? "Unknown");

    private static string FormatAgreement(string agr) =>
        AgreementNames.TryGetValue(agr ?? "", out var label) ? label : (agr ?? "");

    private static HashSet<string> ParseMajorAgreements(string raw)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(raw)) return set;
        foreach (var tok in raw.Trim('\'', '"', ' ').Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (MajorAgreements.Contains(tok)) set.Add(tok);
        }
        return set;
    }

    private static int _formatterParseErrors;
    private static string? _lastFormatterParseError;
    internal static int FormatterParseErrors => Volatile.Read(ref _formatterParseErrors);
    internal static string? LastFormatterParseError => Volatile.Read(ref _lastFormatterParseError);

    private static string ExtractJsonField(string rawArgs, string field)
    {
        if (string.IsNullOrWhiteSpace(rawArgs) || !rawArgs.StartsWith('{')) return "";
        try
        {
            using var doc = JsonDocument.Parse(rawArgs);
            if (doc.RootElement.TryGetProperty(field, out var prop))
                return prop.ValueKind == JsonValueKind.String ? (prop.GetString() ?? "") : prop.ToString();
        }
        catch (JsonException ex)
        {
            Interlocked.Increment(ref _formatterParseErrors);
            Volatile.Write(ref _lastFormatterParseError, ex.GetType().Name);
        }
        return "";
    }

    private static int ExtractJsonInt(string rawArgs, string field, int fb)
    {
        if (string.IsNullOrWhiteSpace(rawArgs) || !rawArgs.StartsWith('{')) return fb;
        try
        {
            using var doc = JsonDocument.Parse(rawArgs);
            if (doc.RootElement.TryGetProperty(field, out var prop))
            {
                if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out int v)) return v;
                if (prop.ValueKind == JsonValueKind.String && int.TryParse(prop.GetString(), out int sv)) return sv;
            }
        }
        catch (JsonException ex)
        {
            Interlocked.Increment(ref _formatterParseErrors);
            Volatile.Write(ref _lastFormatterParseError, ex.GetType().Name);
        }
        return fb;
    }

    private static string CleanDiff(string diff)
    {
        if (string.IsNullOrWhiteSpace(diff)) return "";
        string s = diff.Replace("SUCCESS:", "", StringComparison.OrdinalIgnoreCase).Replace("`", "").Replace("**", "").Trim();
        int nl = s.IndexOf('\n');
        if (nl > 0) s = s[..nl].Trim();
        return s.Length > 96 ? s[..96] + "…" : s;
    }

    private static string Shorten(string s, int max) =>
        string.IsNullOrEmpty(s) ? "" : (s.Length <= max ? s : s[..max] + "…");

    private static string TryGetStr(JsonElement e, string a, string b)
    {
        if (e.TryGetProperty(a, out var p) && p.ValueKind == JsonValueKind.String) return p.GetString() ?? "";
        if (e.TryGetProperty(b, out var p2) && p2.ValueKind == JsonValueKind.String) return p2.GetString() ?? "";
        return "";
    }

    private static int TryGetInt(JsonElement e, string a, string b, int fb)
    {
        if (e.TryGetProperty(a, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out int v)) return v;
        if (e.TryGetProperty(b, out var p2) && p2.ValueKind == JsonValueKind.Number && p2.TryGetInt32(out int v2)) return v2;
        return fb;
    }

    private static bool TryGetBool(JsonElement e, string a, string b, bool fb)
    {
        if (e.TryGetProperty(a, out var p) && (p.ValueKind == JsonValueKind.True || p.ValueKind == JsonValueKind.False)) return p.GetBoolean();
        if (e.TryGetProperty(b, out var p2) && (p2.ValueKind == JsonValueKind.True || p2.ValueKind == JsonValueKind.False)) return p2.GetBoolean();
        return fb;
    }

    private static string ReadStrSafe(ref Utf8JsonReader r)
    {
        if (r.TokenType == JsonTokenType.String) return r.GetString() ?? "";
        if (r.TokenType == JsonTokenType.Null) return "";
        if (r.TokenType == JsonTokenType.Number) return r.GetDouble().ToString();
        if (r.TokenType == JsonTokenType.True) return "true";
        if (r.TokenType == JsonTokenType.False) return "false";
        r.Skip();
        return "";
    }

    private static int ReadIntSafe(ref Utf8JsonReader r, int fallback)
    {
        if (r.TokenType == JsonTokenType.Number)
        {
            if (r.TryGetInt32(out int i)) return i;
            if (r.TryGetDouble(out double d)) return (int)Math.Round(d);
        }
        if (r.TokenType != JsonTokenType.Null && r.TokenType != JsonTokenType.String &&
            r.TokenType != JsonTokenType.True && r.TokenType != JsonTokenType.False)
            r.Skip();
        return fallback;
    }

    private static double ReadDoubleSafe(ref Utf8JsonReader r, double fallback)
    {
        if (r.TokenType == JsonTokenType.Number && r.TryGetDouble(out double d)) return d;
        if (r.TokenType != JsonTokenType.Null && r.TokenType != JsonTokenType.String &&
            r.TokenType != JsonTokenType.True && r.TokenType != JsonTokenType.False)
            r.Skip();
        return fallback;
    }
}
