using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.WebDashboard;

internal sealed partial class RunAnalyticsIndexer
{
    // ==================== FORMATTING & TRANSLATION HELPERS ====================
    private static string ParseBuyoutItemZh(string diff)
    {
        if (string.IsNullOrWhiteSpace(diff)) return "";
        // Format: Buyout completed in Carthage (`Research Quarter (`Extension_Base_Science`)`)! Paid=`1612.0` Money
        var mItem = Regex.Match(diff, @"completed in [^(`!]+\(`?([^(`!]+)", RegexOptions.IgnoreCase);
        if (mItem.Success)
        {
            string rawItem = mItem.Groups[1].Value.Trim();
            string low = rawItem.ToLowerInvariant();
            if (low.Contains("farmers quarter")) return "农业区";
            if (low.Contains("makers quarter")) return "工业区";
            if (low.Contains("market quarter")) return "商业区";
            if (low.Contains("research quarter")) return "科研区";
            if (low.Contains("commons quarter")) return "公共区";
            if (low.Contains("garrison")) return "驻防要塞";
            if (low.Contains("harbour") || low.Contains("harbor")) return "港口";
            if (low.Contains("hamlet")) return "村镇";
            if (low.Contains("artisans")) return "奢侈工坊";
            if (WonderZh.TryGetValue(rawItem, out var wz)) return wz;
            return Shorten(rawItem, 12);
        }
        var mCity = Regex.Match(diff, @"completed in ([^!(`]+)", RegexOptions.IgnoreCase);
        return mCity.Success ? mCity.Groups[1].Value.Trim() + "工程" : "";
    }

    private static string FormatAffinityAbilityZh(string ab)
    {
        if (ab.Contains("science", StringComparison.OrdinalIgnoreCase)) return "开启集体思维(产转科)";
        if (ab.Contains("industry", StringComparison.OrdinalIgnoreCase) || ab.Contains("builder", StringComparison.OrdinalIgnoreCase)) return "开启举国营造(科转产)";
        if (ab.Contains("aesthete", StringComparison.OrdinalIgnoreCase) || ab.Contains("cultur", StringComparison.OrdinalIgnoreCase)) return "美学文化爆破";
        if (ab.Contains("money", StringComparison.OrdinalIgnoreCase) || ab.Contains("merchant", StringComparison.OrdinalIgnoreCase)) return "商业亲和征税";
        if (ab.Contains("agrarian", StringComparison.OrdinalIgnoreCase) || ab.Contains("food", StringComparison.OrdinalIgnoreCase)) return "农业移民征召";
        if (ab.Contains("militarist", StringComparison.OrdinalIgnoreCase) || ab.Contains("iron", StringComparison.OrdinalIgnoreCase)) return "军事铁卫动员";
        if (ab.Contains("expansionist", StringComparison.OrdinalIgnoreCase)) return "扩张强行兼并";
        return $"亲和技能:{Shorten(ab, 10)}";
    }

    private static string ClassifyDistrictCategoryZh(string def)
    {
        string d = def.ToLowerInvariant();
        if (d.Contains("wonder")) return "奇观";
        if (d.Contains("holysite")) return "圣地";
        if (d.Contains("base_money")) return "商业区";
        if (d.Contains("base_science")) return "科研区";
        if (d.Contains("base_industry")) return "工业区";
        if (d.Contains("base_food")) return "农业区";
        if (d.Contains("harbour") || d.Contains("harbor")) return "港口";
        if (d.Contains("strategic") || d.Contains("luxury")) return "资源产区";
        if (d.Contains("publicorder")) return "公共区";
        if (d.Contains("military") || d.Contains("garrison")) return "驻防区";
        if (d.Contains("citycenter") || d.Contains("administrative")) return "城心";
        return "特色城区";
    }

    private static string FormatCivicTitleZh(string def, string fallback) =>
        CivicTitleZh.TryGetValue(def, out var zh) ? zh : fallback;

    private static string FormatCivicChoiceZh(string choice, string fallback)
    {
        string key = (choice ?? "").Trim();
        if (CivicChoiceZh.TryGetValue(key, out var zh)) return zh;
        return string.IsNullOrEmpty(key) ? fallback : key;
    }

    private static string FormatWonderZh(string raw) =>
        WonderZh.TryGetValue((raw ?? "").Trim(), out var zh) ? zh : (raw ?? "");

    private static string FormatResourceZh(string raw) =>
        ResourceZh.TryGetValue((raw ?? "").Trim(), out var zh) ? zh : (raw ?? "");

    private static string FormatTenetZh(string raw) =>
        TenetZh.TryGetValue(raw, out var zh) ? zh : raw.Replace("ReligionTenet_", "");

    private static string FormatOrientationZh(string orient, string axis, double val)
    {
        if (Math.Abs(val) < 1.5) return "温和中立";
        if (axis.Contains("Economic", StringComparison.OrdinalIgnoreCase)) return val < 0 ? "集体主义" : "个人主义";
        if (axis.Contains("Geopolitic", StringComparison.OrdinalIgnoreCase)) return val < 0 ? "本土主义" : "世界主义";
        if (axis.Contains("Order", StringComparison.OrdinalIgnoreCase)) return val < 0 ? "自由主义" : "权威主义";
        if (axis.Contains("Social", StringComparison.OrdinalIgnoreCase)) return val < 0 ? "传统主义" : "进步主义";
        return orient;
    }

    private static string FormatReligionDisplayName(
        int relIdx,
        Dictionary<int, ReligionSnap> rels,
        Dictionary<int, int> histFounders,
        Dictionary<int, EmpireAnalyticsSnap> emps)
    {
        if (relIdx == 0) return "万物有灵";
        if (relIdx == 1) return "国家无神论";
        if (relIdx == 2) return "城邦崇拜";
        if (rels.TryGetValue(relIdx, out var r) && r.AdoptedTenets.Any(x => x.Contains("Atheist", StringComparison.OrdinalIgnoreCase)))
            return "国家无神论";
        int fIdx = histFounders.TryGetValue(relIdx, out int hf) ? hf : (rels.TryGetValue(relIdx, out var r2) ? r2.FounderEmpireIndex : -1);
        if (fIdx >= 0 && emps.TryGetValue(fIdx, out var founder) && !string.IsNullOrWhiteSpace(founder.FactionName))
            return $"{founder.FactionName}教派";
        return $"教派 #{relIdx}";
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

    private static string FormatDiploStateZh(string st) =>
        DiploStateZh.TryGetValue(st ?? "", out var zh) ? zh : (st ?? "未知");

    private static string FormatAgreementZh(string agr) =>
        AgreementZh.TryGetValue(agr ?? "", out var zh) ? zh : (agr ?? "");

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
