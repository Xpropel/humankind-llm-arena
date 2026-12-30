using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>
/// C# port of tools/PlayerDataAudit/review_native_routes.py (Block III):
/// offline provenance review of a PlayerDataAudit --native CSV against pinned native_route_sources.json.
/// Never grants permissions and never classifies a Request as read-only by its base class.
/// </summary>
public static class ReviewNativeRoutesPort
{
    public static readonly string[] Header =
    {
        "Kind", "NativeClass", "StaticEvidence", "BridgeConstructors", "PostInSameMethodNotAReceipt", "BridgeReferences",
        "UIConstructors", "CursorOrPresentationConstructors", "DebugOrEditorConstructors", "BuiltInAIConstructors", "OtherConstructors",
        "UIOrCursorReferences", "NativeValidation", "NativeProcessing", "NativeEvaluation", "EditorOrder",
        "GodModeOnlyUISites", "DebugMethodSites", "OtherUISitesForReview", "AsyncEffectPreviewSites"
    };

    public static readonly IReadOnlyDictionary<string, int> Expected =
        new Dictionary<string, int>(StringComparer.Ordinal) { ["Order"] = 313, ["Request"] = 98 };

    public const string RuleHash = "a1c2051feef99602ee7afb241e69b0e346aa5a379e78e0fcf273646de5f35993";
    public const string LegacyPythonRuleHash = "2b7a89447e943a5bf5b70dccf30ae4f20879b24c70ea591da704a207c6090da4";
    public const string LegacyPythonReviewCodeSha256 = "401d14139f1fa899928e6a722d4dce5fbbf67e2769eb1e6e9c5574d858b30495";
    public const string ManifestHash = "058a5a57914f6e9e932c8e2d79fe63eb22cdf2c802ed5063564e117e86afddcf";

    private static readonly Regex ClosureRegex = new(
        @"^(HumankindLLMBridge\.[A-Za-z_][A-Za-z0-9_]*/<>c__DisplayClass)[0-9]+(_[0-9]+\.<[A-Za-z_][A-Za-z0-9_]*>(?:b__[0-9]+|g__[A-Za-z_][A-Za-z0-9_]*\|[0-9]+))\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex LocalFnRegex = new(
        @"^(HumankindLLMBridge\.[A-Za-z_][A-Za-z0-9_]*\.<[A-Za-z_][A-Za-z0-9_]*>g__[A-Za-z_][A-Za-z0-9_]*\|)[0-9]+(_[0-9]+)\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex ControlCharRegex = new(@"[\x00-\x1f\x7f]", RegexOptions.CultureInvariant);
    private static readonly Regex SiteRegex = new(@"^.+@IL_[0-9A-Fa-f]{4,8}\z", RegexOptions.CultureInvariant);
    private static readonly Regex ReasonCodeRegex = new(@"^[a-z_]+\z", RegexOptions.CultureInvariant);
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly JsonWriterOptions CompactRaw = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Indented = false };
    private static readonly JsonWriterOptions PrettyRaw = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Indented = true };

    public sealed record ManifestEntry(string Stamp, bool Built, string[] Owners);
    public sealed record ManifestTable(int Schema, string BaselineBuild, string BaselineSha256, Dictionary<string, int> Denominators, Dictionary<string, ManifestEntry> Types);
    public sealed record SourcePartition(HashSet<string> Ui, HashSet<string> God, HashSet<string> Debug, string Group);
    public sealed record KindStats(Dictionary<string, int> Groups, Dictionary<string, int> Decisions, Dictionary<string, int> CrossTags, Dictionary<string, int> ByBuild);
    public sealed record RowsetResult(List<string[]> Annotated, List<string[]> Sites, List<string[]> Mixed, Dictionary<string, KindStats> Stats, List<string> Veto, List<string> Moved, List<string> Renumbered);
    public sealed record ReviewResult(string ReferenceBuild, string ReviewedReferenceSha256, string InputSha256, Dictionary<string, int> UnconstructedOrderUiBreakdown, Dictionary<string, KindStats> ByKind, List<string> BridgePresenceChanged, List<string> BridgeOwnersChanged, List<string> BridgeDisplayClassRenumbering, bool RecheckRequired, Dictionary<string, string> OutputSha256);

    private static void Check(bool ok, string code) { if (!ok) throw new InvalidDataException(code); }
    public static string Sha256Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    private static byte[] NormalizeLf(byte[] raw)
    {
        var list = new List<byte>(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] == (byte)'\r' && i + 1 < raw.Length && raw[i + 1] == (byte)'\n') continue;
            list.Add(raw[i]);
        }
        return list.ToArray();
    }

    public static HashSet<string> Labels(string raw) =>
        string.IsNullOrEmpty(raw) ? new HashSet<string>(StringComparer.Ordinal) : new HashSet<string>(raw.Split(" | "), StringComparer.Ordinal);

    private static bool IsUnsafeCell(string cell)
    {
        string trimmed = cell.TrimStart();
        return trimmed.Length > 0 && (trimmed[0] == '=' || trimmed[0] == '+' || trimmed[0] == '-' || trimmed[0] == '@');
    }

    public static string Stamp(IReadOnlyDictionary<string, string> row)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, CompactRaw))
        {
            w.WriteStartArray();
            w.WriteStringValue(row[Header[0]]);
            w.WriteStringValue(row[Header[1]]);
            for (int k = 6; k < Header.Length; k++)
            {
                w.WriteStartArray();
                foreach (string s in Labels(row[Header[k]]).OrderBy(x => x, StringComparer.Ordinal))
                    w.WriteStringValue(s);
                w.WriteEndArray();
            }
            w.WriteEndArray();
        }
        return Sha256Hex(ms.ToArray());
    }

    public static string[] Origin(IReadOnlyDictionary<string, string> row)
    {
        var list = new List<string>();
        foreach (string p in Labels(row["BridgeConstructors"]))
        {
            int idx = p.LastIndexOf("@IL_", StringComparison.Ordinal);
            list.Add(idx >= 0 ? p.Substring(0, idx) : p);
        }
        list.Sort(StringComparer.Ordinal);
        return list.ToArray();
    }

    public static Dictionary<(string Kind, string A, string B), int> Owners(IEnumerable<string> origins)
    {
        var counts = new Dictionary<(string Kind, string A, string B), int>();
        foreach (string name in origins)
        {
            var m = ClosureRegex.Match(name);
            (string Kind, string A, string B) id;
            if (m.Success) id = ("closure", m.Groups[1].Value, m.Groups[2].Value);
            else
            {
                m = LocalFnRegex.Match(name);
                id = m.Success ? ("local", m.Groups[1].Value, m.Groups[2].Value) : ("plain", name, string.Empty);
            }
            counts[id] = counts.TryGetValue(id, out int prev) ? prev + 1 : 1;
        }
        return counts;
    }

    private static bool OwnerCountsEqual(Dictionary<(string, string, string), int> a, Dictionary<(string, string, string), int> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out int v) && v == kv.Value);

    public static ManifestTable DigestTable(string path)
    {
        byte[] raw = NormalizeLf(File.ReadAllBytes(path));
        Check(Sha256Hex(raw) == ManifestHash, "manifest_mismatch");
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        int schema = root.GetProperty("Schema").GetInt32();
        var denoms = root.GetProperty("Denominators").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32(), StringComparer.Ordinal);
        var types = new Dictionary<string, ManifestEntry>(StringComparer.Ordinal);
        foreach (var p in root.GetProperty("Types").EnumerateObject())
        {
            var arr = p.Value.EnumerateArray().ToArray();
            types[p.Name] = new ManifestEntry(arr[0].GetString() ?? string.Empty, arr[1].GetBoolean(), arr[2].EnumerateArray().Select(x => x.GetString() ?? string.Empty).ToArray());
        }
        Check(schema == 1 && denoms.Count == 2 && denoms.TryGetValue("Order", out int od) && od == 313 &&
              denoms.TryGetValue("Request", out int rq) && rq == 98 && types.Count == 411, "wrong_manifest");
        return new ManifestTable(schema, root.GetProperty("BaselineBuild").GetString() ?? string.Empty,
            root.GetProperty("BaselineSha256").GetString() ?? string.Empty, denoms, types);
    }

    public static (List<Dictionary<string, string>> Rows, string InputSha) ReadCsv(string path, ManifestTable table)
    {
        byte[] raw = File.ReadAllBytes(path);
        Check(raw.Length > 0 && raw.Length <= 16 * 1024 * 1024, "unexpected_input_size");
        var parsed = ReviewFieldsPort.ReadCsvStrict(StrictUtf8.GetString(raw));
        Check(parsed.Count > 0 && (parsed[0].SequenceEqual(Header, StringComparer.Ordinal) ||
            parsed[0].SequenceEqual(AuditReportLabels.LegacyNative, StringComparer.Ordinal)), "unexpected_header");
        var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        var kindCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int r = 1; r < parsed.Count; r++)
        {
            string[] data = parsed[r];
            Check(data.Length == Header.Length, "column_count");
            foreach (string v in data)
                Check(v.Length <= 32766 && !ControlCharRegex.IsMatch(v) && !IsUnsafeCell(v), "unsafe_or_multiline_cell");
            var row = new Dictionary<string, string>(Header.Length, StringComparer.Ordinal);
            for (int c = 0; c < Header.Length; c++) row[Header[c]] = data[c];
            string name = row["NativeClass"], kind = row["Kind"];
            Check(!result.ContainsKey(name) && table.Types.ContainsKey(name) && Expected.ContainsKey(kind), "unknown_or_duplicate_type");
            Check(table.Types[name].Stamp == Stamp(row), "native_callers_changed");
            string ed = row["EditorOrder"];
            Check((ed == "False" || ed == "True") && (ed == "True") == name.StartsWith("EditorOrder", StringComparison.Ordinal), "invalid_editor_flag");
            foreach (string key in new[] { "BridgeConstructors" }.Concat(Header.Skip(6).Take(5)).Concat(Header.Skip(16)))
            {
                string rawSites = row[key];
                if (string.IsNullOrEmpty(rawSites)) continue;
                string[] parts = rawSites.Split(" | ");
                var set = new HashSet<string>(parts, StringComparer.Ordinal);
                Check(set.Count == parts.Length && set.All(s => SiteRegex.IsMatch(s)), "invalid_constructor_site");
            }
            Check(string.IsNullOrEmpty(row[Header[4]]) || !string.IsNullOrEmpty(row["BridgeConstructors"]), "post_without_constructor");
            result[name] = row;
            kindCounts[kind] = kindCounts.TryGetValue(kind, out int kc) ? kc + 1 : 1;
        }
        Check(result.Count == table.Types.Count && Expected.All(kv => kindCounts.TryGetValue(kv.Key, out int kc) && kc == kv.Value), "type_set_changed");
        return (result.Values.OrderBy(x => x["Kind"], StringComparer.Ordinal).ThenBy(x => x["NativeClass"], StringComparer.Ordinal).ToList(), Sha256Hex(raw));
    }

    public static SourcePartition Source(IReadOnlyDictionary<string, string> row)
    {
        string name = row["NativeClass"];
        var ui = Labels(row["UIConstructors"]);
        ui.UnionWith(Labels(row["CursorOrPresentationConstructors"]));
        var god = Labels(row[Header[16]]);
        var debug = Labels(row[Header[17]]);
        bool editor = row["EditorOrder"] == "True";
        var rem = new HashSet<string>(ui, StringComparer.Ordinal);
        rem.ExceptWith(god);
        rem.ExceptWith(debug);
        var expectedRem = editor ? new HashSet<string>(StringComparer.Ordinal) : rem;
        Check(god.IsSubsetOf(ui) && debug.IsSubsetOf(ui) && Labels(row[Header[18]]).SetEquals(expectedRem), "conflicting_site_partition");
        string group = editor ? "Editor" : ui.Count > 0 && god.SetEquals(ui) ? "All UI sites require GodMode" : god.Count > 0 ? "Mixed access" : ui.Count > 0 ? "Other UI or cursor" : "No UI or cursor";
        if (group == "All UI sites require GodMode") Check(NativeRouteRulesPort.GodOnly.Contains(name), "unexpected_exclusive_site");
        if (group == "Mixed access") Check(NativeRouteRulesPort.Mixed.ContainsKey(name), "unexpected_mixed_site");
        return new SourcePartition(ui, god, debug, group);
    }

    public static (string Tag, string Path, string Why) Decision(IReadOnlyDictionary<string, string> row, string group, bool originallyBuilt)
    {
        string name = row["NativeClass"];
        if (row["Kind"] == "Request")
        {
            if (name == "RequestSimulationEventEffectsMultipleEvaluations" &&
                (!originallyBuilt || !Origin(row).SequenceEqual(new[] { "HumankindLLMBridge.OrderExecutor.InspectCurrentLegacyTooltip" }, StringComparer.Ordinal)))
                return ("Evaluation requires review", "No general evaluation", "Verify the acting seat's entire menu of earned legacy traits and its order.");
            if (name == "StealthTerritoryDetectionDetailsRequest" &&
                (!originallyBuilt || !OwnerCountsEqual(Owners(Origin(row)), Owners(new[] { "HumankindLLMBridge.OrderExecutor/<>c__DisplayClass95_0.<InspectTerritoryStealthPreview>b__0" }))))
                return ("Territory pin requires review", "No general evaluation", "Verify the territory pin available to this seat.");
            if (NativeRouteRulesPort.Requests.TryGetValue(name, out var rq)) return rq;
            Check(originallyBuilt, "request_missing_review");
            return ("Request constructor requires review", "Check this seat's entry point", "The bridge constructs this request. A request, handler or evaluator alone cannot establish visibility, safety, read-only behavior or permission.");
        }
        if (group == "Editor") return ("Editor", "Access prohibited", "This native type belongs to the editor. Research seats cannot use debug or editing tools.");
        if (group == "All UI sites require GodMode")
            return ("GodMode", "Access prohibited", "All observed UI constructor sites require GodMode." + (name == "OrderBattleInstantResolve" ? " The normal instant option records a personal preference via OrderBattleSetInstantResolve." : string.Empty));
        if (NativeRouteRulesPort.Restricted.TryGetValue(name, out var rWhy)) return ("Debug or tutorial", "Access prohibited", rWhy);
        if (NativeRouteRulesPort.Auto.TryGetValue(name, out var aWhy)) return ("Automatic acknowledgement or sync", "Handled by the game", aWhy);
        if (NativeRouteRulesPort.Session.TryGetValue(name, out var sWhy)) return ("Host or session", "Unavailable to player tools", sWhy);
        if (name == "OrderChangeNotificationStatus")
        {
            if (originallyBuilt && Origin(row).SequenceEqual(new[] { "HumankindLLMBridge.OrderExecutor.DismissBattlePin" }, StringComparer.Ordinal))
                return ("Dismiss a specific battle report", "acknowledge_report", "Only the recipient can dismiss a battle report pin. Verify the full notification, unique battle and temporary report token for this seat. Only Dismissed may be written. General status, read flags, narrative events and other seats are excluded.");
            return ("Manual and automatic notifications", "Direct status writes prohibited", "Dismissal, marking as read and automatic events share a status write. Validation checks only that the notification ID exists. It cannot replace resolve_event or report acknowledgement.");
        }
        if (NativeRouteRulesPort.Equivalents.TryGetValue(name, out var eq)) return ("Explicit alternative", eq.Path, eq.Why);
        if (name == "OrderGoToAndSettle")
            return ("Player route identified", "goto_and_settle", "The visible-tile route and PostRememberedSettlement are mutually exclusive. The latter requires an explored tile outside current vision, a complete owned army and the native combined cursor. If unconfirmed, send no order and reveal no hidden route or reason.");
        if (name == "OrderBattleContinueSiege")
            return ("Indirect UI timing requires review", "siege_command continue", "The toggle exits the battle cursor. Unbind 0045–0069 constructs the order while awaiting the besieger's first action. Successful validation does not authorize submission at other times.");
        if (NativeRouteRulesPort.Receipts.TryGetValue(name, out var rcWhy))
            return ("Restricted acknowledgement", "Prefer the native presentation callback", rcWhy + " Construction alone does not establish a need for player input.");
        if (NativeRouteRulesPort.Mixed.TryGetValue(name, out var mx)) return ("Player route identified", mx.Path, mx.Why);
        if (NativeRouteRulesPort.Manual.TryGetValue(name, out var mn)) return ("Player route identified", mn.Path, mn.Why);
        if (originallyBuilt) return ("Bridge and UI constructors require review", "Static candidate", "Verify the caller, participation or ownership, target in the same frame and native receipt.");
        Check(group == "No UI or cursor", "missing_ui_review");
        if (NativeRouteRulesPort.SystemInternal.Contains(name)) return ("Engine lifecycle", "Handled by the game", "Internal AI, server or turn synchronization requires no additional player input.");
        if (!string.IsNullOrEmpty(row["DebugOrEditorConstructors"]) || row["OtherConstructors"].Contains("Automation.", StringComparison.Ordinal))
            return ("Debug or test outside the UI", "Access prohibited", "Developer tools or tests construct this order. No evidence of an ordinary player trigger.");
        if (!string.IsNullOrEmpty(row["BuiltInAIConstructors"])) return ("Built-in AI", "Unavailable", "An AI-only call cannot establish player permission.");
        if (!string.IsNullOrEmpty(row["OtherConstructors"])) return ("Interop requires review", "Unavailable", "No player invocation found. A generic helper cannot authorize access.");
        return ("No direct constructor", "Review required", "No constructor site found in the current assemblies. Reflection or external bindings remain possible.");
    }

    public static string ClassifySite(string name, string point, string group, HashSet<string> god, HashSet<string> debug, string kind)
    {
        if (group == "Editor") return "Editor";
        if (god.Contains(point)) return "Direct GodMode check";
        if (debug.Contains(point)) return "Debug flag";
        if (NativeRouteRulesPort.Restricted.ContainsKey(name) || point.Contains("Presentation.DefaultCursor.SpawnArmy@", StringComparison.Ordinal)) return "Upstream restriction or tutorial";
        if (NativeRouteRulesPort.Auto.ContainsKey(name) || NativeRouteRulesPort.Receipts.ContainsKey(name)) return "Native sync or presentation";
        if (NativeRouteRulesPort.Session.ContainsKey(name)) return "Host or session";
        if (name == "OrderBattleContinueSiege") return "Window close triggers the action. Verify vote timing.";
        if (name == "OrderCancelChangeFaction" && point.Contains("FindInitiallyFocusedCardIndex", StringComparison.Ordinal)) return "UI initialization callback";
        if (name == "OrderChangeNotificationStatus")
        {
            if (point.Contains("UI.BattleAftermathPinsSubset.DismissBattleAftermath@", StringComparison.Ordinal)) return "Dismiss button for this seat's report pin";
            if (point.Contains("Dismiss", StringComparison.Ordinal) || point.Contains("MarkAsRead", StringComparison.Ordinal)) return "Dismiss or mark as read. Direct writes prohibited.";
            return "Linked UI state. Direct writes prohibited.";
        }
        if (name == "OrderEmpireReady" && point.Contains("UponCompletion", StringComparison.Ordinal)) return "Native completion callback";
        if (NativeRouteRulesPort.Mixed.ContainsKey(name) || NativeRouteRulesPort.Manual.ContainsKey(name)) return "Ordinary player route identified";
        if (name == "OrderDeclareAnyWar") return "Implicit choice. Keep explicit alternatives.";
        if (kind == "Request") return NativeRouteRulesPort.Requests.TryGetValue(name, out var rq) ? rq.Tag : "Request constructor requires review";
        return "Constructor requires review";
    }

    private static void Inc(Dictionary<string, int> d, string k) => d[k] = d.TryGetValue(k, out int v) ? v + 1 : 1;
    private static int GetCount(Dictionary<string, int> d, string k) => d.TryGetValue(k, out int v) ? v : 0;

    public static RowsetResult Rowset(IReadOnlyList<Dictionary<string, string>> rows, ManifestTable table)
    {
        var annotated = new List<string[]>(rows.Count);
        var sites = new List<string[]>();
        var mixed = new List<string[]>();
        var stats = Expected.Keys.ToDictionary(k => k, _ => new KindStats(new(StringComparer.Ordinal), new(StringComparer.Ordinal), new(StringComparer.Ordinal), new(StringComparer.Ordinal)), StringComparer.Ordinal);
        var veto = new List<string>();
        var moved = new List<string>();
        var renumbered = new List<string>();
        foreach (var q in rows)
        {
            string name = q["NativeClass"], kind = q["Kind"];
            bool built = !string.IsNullOrEmpty(q["BridgeConstructors"]);
            var part = Source(q);
            var refEntry = table.Types[name];
            var (tag, path, why) = Decision(q, part.Group, refEntry.Built);
            bool drift = built != refEntry.Built;
            if (drift) veto.Add(name);
            string status = drift ? "Bridge constructor added or removed. Review required." : "Constructor origins match the reviewed reference";
            string[] current = Origin(q);
            if (!drift && !current.SequenceEqual(refEntry.Owners, StringComparer.Ordinal))
            {
                if (OwnerCountsEqual(Owners(current), Owners(refEntry.Owners))) { status = "Only enclosing method numbers changed"; renumbered.Add(name); }
                else { status = "Bridge constructor callers or counts changed. Review required."; moved.Add(name); }
            }
            string rawBuild = built ? "Bridge constructor present" : "No bridge constructor";
            var st = stats[kind];
            Inc(st.Groups, part.Group); Inc(st.Decisions, tag); Inc(st.ByBuild, rawBuild);
            (string Key, bool On)[] flags =
            {
                ("NativeClass", true), ("Bridge constructor present", built), ("Post in the same method", !string.IsNullOrEmpty(q[Header[4]])), ("UI or cursor site", part.Ui.Count > 0),
                ("Editor", part.Group == "Editor"), ("Has a GodMode site", part.God.Count > 0), ("All UI sites require GodMode", part.Group == "All UI sites require GodMode"),
                ("Editor with a GodMode site", part.Group == "Editor" && part.God.Count > 0), ("Mixed access", part.Group == "Mixed access"),
                ("Has a debug method", part.Debug.Count > 0), ("Has asynchronous effect mapping", !string.IsNullOrEmpty(q[Header[19]])),
                ("Non-editor UI with no bridge constructor", !built && part.Ui.Count > 0 && part.Group != "Editor"),
                ("No UI or bridge constructor", !built && part.Ui.Count == 0), ("Bridge constructor without UI", built && part.Ui.Count == 0)
            };
            foreach (var f in flags) if (f.On) Inc(st.CrossTags, f.Key);
            var uiLabels = Labels(q["UIConstructors"]);
            var bySite = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string pt in part.Ui.OrderBy(x => x, StringComparer.Ordinal))
            {
                string tr = ClassifySite(name, pt, part.Group, part.God, part.Debug, kind);
                Inc(bySite, tr);
                sites.Add(new[] { kind, name, part.Group, uiLabels.Contains(pt) ? "UI" : "Cursor or presentation", pt, part.God.Contains(pt) ? "1" : "0", part.Debug.Contains(pt) ? "1" : "0", tr });
            }
            string linkage = string.Join(" | ", Header.Skip(6).Take(5).Select(k => q[k]).Where(v => !string.IsNullOrEmpty(v)));
            if (string.IsNullOrEmpty(linkage)) linkage = "None found";
            annotated.Add(new[] { kind, name, part.Group, rawBuild, status, tag, path, why, linkage, q["BridgeConstructors"], q[Header[4]], q["NativeValidation"], q["NativeProcessing"], q["NativeEvaluation"], q["UIOrCursorReferences"], q[Header[19]] });
            if (part.Group == "Mixed access")
                mixed.Add(new[] { name, rawBuild, GetCount(bySite, "Direct GodMode check").ToString(CultureInfo.InvariantCulture), GetCount(bySite, "Upstream restriction or tutorial").ToString(CultureInfo.InvariantCulture), GetCount(bySite, "Native completion callback").ToString(CultureInfo.InvariantCulture), GetCount(bySite, "Ordinary player route identified").ToString(CultureInfo.InvariantCulture), tag, path, why });
        }
        foreach (var kv in Expected)
        {
            var st = stats[kv.Key];
            Check(st.Groups.Values.Sum() == kv.Value && st.Decisions.Values.Sum() == kv.Value && st.ByBuild.Values.Sum() == kv.Value, "double_counted_type");
            Check(GetCount(st.CrossTags, "Editor with a GodMode site") + GetCount(st.CrossTags, "All UI sites require GodMode") + GetCount(st.CrossTags, "Mixed access") == GetCount(st.CrossTags, "Has a GodMode site"), "double_counted_god");
        }
        Check(mixed.Select(r => r[0]).ToHashSet(StringComparer.Ordinal).SetEquals(NativeRouteRulesPort.Mixed.Keys), "mixed_set");
        return new RowsetResult(annotated, sites, mixed, stats, veto, moved, renumbered);
    }

    private static void WriteSafeCsv(string path, string headerCsv, List<string[]> rows)
    {
        foreach (var row in rows)
            Check(row.All(c => !IsUnsafeCell(c)), "unsafe_output_cell");
        ReviewFieldsPort.WriteCsvFile(path, headerCsv.Split(','), rows, createNew: true);
    }

    private static void WriteSortedDict(Utf8JsonWriter w, string name, Dictionary<string, int> d)
    {
        w.WritePropertyName(name);
        w.WriteStartObject();
        foreach (var kv in d.OrderBy(x => x.Key, StringComparer.Ordinal)) w.WriteNumber(kv.Key, kv.Value);
        w.WriteEndObject();
    }

    public static ReviewResult Generate(string sourcePath, string destDir, string? toolsDir = null)
    {
        string baseDir = toolsDir ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tools", "PlayerDataAudit"));
        Check(Sha256Hex(NormalizeLf(File.ReadAllBytes(Path.Combine(baseDir, "NativeRouteRulesPort.cs")))) == RuleHash, "unreviewed_rules");
        var table = DigestTable(Path.Combine(baseDir, "native_route_sources.json"));
        var (rows, digest) = ReadCsv(sourcePath, table);
        var rs = Rowset(rows, table);
        var missing = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var r in rs.Annotated)
            if (r[0] == "Order" && r[3] == "No bridge constructor" && r[2] != "No UI or cursor" && r[2] != "Editor") Inc(missing, r[5]);
        Check(missing.Values.Sum() == GetCount(rs.Stats["Order"].CrossTags, "Non-editor UI with no bridge constructor"), "ui_gap_partition");
        if (Directory.Exists(destDir)) throw new IOException("destination_exists");
        Directory.CreateDirectory(destDir);
        WriteSafeCsv(Path.Combine(destDir, "reviewed.csv"), "Kind,NativeClass,SourceGroup,BridgeEvidence,BaselineComparison,NativePurpose,EntryPointOrRestriction,EvidenceAndLimits,NativeConstructionSites,BridgeConstructionSites,PostInSameMethodOnly,NativeValidation,NativeProcessing,NativeEvaluation,UIOrCursorReferences,AsyncEffectMapping", rs.Annotated);
        WriteSafeCsv(Path.Combine(destDir, "ui-sites.csv"), "Kind,NativeClass,SourceGroup,Source,SiteLabel,DirectGodModeCheck,DebugMethod,UsageEvidence", rs.Sites);
        WriteSafeCsv(Path.Combine(destDir, "mixed.csv"), "NativeClass,BridgeEvidence,DirectGodModeLabels,UpstreamRestrictionLabels,NativeCompletionLabels,OrdinaryRouteLabels,NativePurpose,EntryPoint,EvidenceAndLimits", rs.Mixed);
        var outSha = Directory.GetFiles(destDir, "*.csv").OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).ToDictionary(f => Path.GetFileName(f), f => Sha256Hex(File.ReadAllBytes(f)), StringComparer.Ordinal);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, PrettyRaw))
        {
            w.WriteStartObject();
            w.WritePropertyName("BridgeDisplayClassRenumbering"); w.WriteStartArray(); foreach (var s in rs.Renumbered) w.WriteStringValue(s); w.WriteEndArray();
            w.WritePropertyName("BridgeOwnersChanged"); w.WriteStartArray(); foreach (var s in rs.Moved) w.WriteStringValue(s); w.WriteEndArray();
            w.WritePropertyName("BridgePresenceChanged"); w.WriteStartArray(); foreach (var s in rs.Veto) w.WriteStringValue(s); w.WriteEndArray();
            w.WritePropertyName("ByKind"); w.WriteStartObject();
            foreach (var kv in rs.Stats.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                w.WritePropertyName(kv.Key); w.WriteStartObject();
                WriteSortedDict(w, "ByBuild", kv.Value.ByBuild); WriteSortedDict(w, "CrossTags", kv.Value.CrossTags);
                WriteSortedDict(w, "Decisions", kv.Value.Decisions); WriteSortedDict(w, "Groups", kv.Value.Groups);
                w.WriteEndObject();
            }
            w.WriteEndObject();
            w.WriteBoolean("GrantsPermission", false);
            w.WriteString("InputSha256", digest);
            w.WritePropertyName("OriginalDenominators"); w.WriteStartObject(); w.WriteNumber("Order", 313); w.WriteNumber("Request", 98); w.WriteEndObject();
            w.WritePropertyName("OutputSha256"); w.WriteStartObject(); foreach (var kv in outSha) w.WriteString(kv.Key, kv.Value); w.WriteEndObject();
            w.WriteBoolean("RecheckRequired", rs.Veto.Count > 0 || rs.Moved.Count > 0);
            w.WriteString("ReferenceBuild", table.BaselineBuild);
            w.WriteString("LegacyPythonReviewCodeSha256", LegacyPythonReviewCodeSha256);
            w.WriteString("LegacyPythonRulesSha256", LegacyPythonRuleHash);
            w.WriteString("ReviewCodeSha256", Sha256Hex(NormalizeLf(File.ReadAllBytes(Path.Combine(baseDir, "ReviewNativeRoutesPort.cs")))));
            w.WriteString("ReviewedReferenceSha256", table.BaselineSha256);
            w.WriteString("ReviewedRulesSha256", RuleHash);
            w.WriteBoolean("RuntimeVerified", false);
            w.WriteNumber("Schema", 1);
            w.WriteBoolean("SiteLabelsAreNotUniqueInvocations", true);
            WriteSortedDict(w, "UnconstructedOrderUiBreakdown", missing);
            w.WriteEndObject();
        }
        File.WriteAllBytes(Path.Combine(destDir, "summary.json"), ms.ToArray().Concat(new[] { (byte)'\n' }).ToArray());
        return new ReviewResult(table.BaselineBuild, table.BaselineSha256, digest, missing, rs.Stats, rs.Veto, rs.Moved, rs.Renumbered, rs.Veto.Count > 0 || rs.Moved.Count > 0, outSha);
    }

    public static int RunCli(string[] args)
    {
        if (args.Length != 2) { Console.Error.WriteLine("Usage: <native_csv> <output_directory>"); return 2; }
        try
        {
            var r = Generate(args[0], args[1]);
            Console.WriteLine("Static provenance only. No change to access or runtime coverage.");
            return r.RecheckRequired ? 3 : 0;
        }
        catch (Exception ex)
        {
            string reason = ex is InvalidDataException && ReasonCodeRegex.IsMatch(ex.Message) ? ex.Message : "invalid_input_or_existing_destination";
            Console.Error.WriteLine($"Review stopped ({reason}). Keep the original inventory and recheck the source.");
            return 2;
        }
    }

    public static int RunSelfTest(string repoRoot)
    {
        static void Assert(bool ok, string msg) { if (!ok) throw new InvalidOperationException("ReviewNativeRoutesPort self-test failed: " + msg); }
        static Dictionary<string, string> Syn(string name, string kind = "Order", string ui = "UI.Panel.Action@IL_0004", string god = "", string debug = "", string bridge = "")
        {
            var r = Header.ToDictionary(h => h, _ => string.Empty, StringComparer.Ordinal);
            r["Kind"] = kind; r["NativeClass"] = name; r["UIConstructors"] = ui; r["BridgeConstructors"] = bridge;
            r["EditorOrder"] = name.StartsWith("EditorOrder", StringComparison.Ordinal) ? "True" : "False";
            r[Header[16]] = god; r[Header[17]] = debug;
            if (r["EditorOrder"] == "False")
            {
                var rem = Labels(ui); rem.ExceptWith(Labels(god)); rem.ExceptWith(Labels(debug));
                r[Header[18]] = string.Join(" | ", rem);
            }
            return r;
        }
        string tools = Path.Combine(repoRoot, "tools", "PlayerDataAudit");
        var table = DigestTable(Path.Combine(tools, "native_route_sources.json"));
        Assert(table.BaselineBuild == "v0.6.20-R18" && table.Types.Count == 411, "manifest metadata");
        Assert(Sha256Hex(NormalizeLf(File.ReadAllBytes(Path.Combine(tools, "NativeRouteRulesPort.cs")))) == RuleHash, "rule hash");
        Assert(table.Types.Keys.Count(n => n.StartsWith("EditorOrder", StringComparison.Ordinal)) == 67, "editor count");
        Assert(NativeRouteRulesPort.GodOnly.Count == 11 && NativeRouteRulesPort.Mixed.Count == 6 && NativeRouteRulesPort.Receipts.Count == 5, "rule counts");
        var allOrders = new HashSet<string>(NativeRouteRulesPort.GodOnly, StringComparer.Ordinal);
        allOrders.UnionWith(NativeRouteRulesPort.Auto.Keys); allOrders.UnionWith(NativeRouteRulesPort.Session.Keys);
        allOrders.UnionWith(NativeRouteRulesPort.Equivalents.Keys); allOrders.UnionWith(NativeRouteRulesPort.Manual.Keys);
        allOrders.UnionWith(NativeRouteRulesPort.Restricted.Keys); allOrders.UnionWith(NativeRouteRulesPort.SystemInternal);
        allOrders.UnionWith(NativeRouteRulesPort.Receipts.Keys); allOrders.UnionWith(NativeRouteRulesPort.Mixed.Keys);
        Assert(allOrders.All(table.Types.ContainsKey) && NativeRouteRulesPort.Requests.Keys.All(table.Types.ContainsKey), "rule keys in manifest");
        Assert(!NativeRouteRulesPort.Mixed.Keys.Any(NativeRouteRulesPort.GodOnly.Contains), "mixed disjoint god");
        Assert(!NativeRouteRulesPort.Auto.Keys.Any(NativeRouteRulesPort.Manual.ContainsKey), "auto disjoint manual");
        Assert(NativeRouteRulesPort.Auto.Keys.Concat(NativeRouteRulesPort.Restricted.Keys).Concat(NativeRouteRulesPort.GodOnly).All(x => !table.Types[x].Built), "unbuilt rules");
        Assert(NativeRouteRulesPort.Manual.Keys.Concat(NativeRouteRulesPort.Receipts.Keys).All(x => table.Types[x].Built), "built rules");
        Assert(Decision(Syn("RequestBattleReload", "Request"), "Other UI or cursor", false).Tag == "Reload changes game state", "reload denied");
        bool unseenFail = false;
        try { Decision(Syn("RequestUnseen", "Request"), "No UI or cursor", false); } catch (InvalidDataException) { unseenFail = true; }
        Assert(unseenFail, "unseen request must fail");
        Assert(Decision(Syn("OrderChangeNotificationStatus", bridge: "HumankindLLMBridge.OrderExecutor.DismissBattlePin@IL_0079"), "Other UI or cursor", true).Path == "acknowledge_report", "pin route");
        Assert(Decision(Syn("OrderChangeNotificationStatus", bridge: "Other.Unsafe@IL_0001"), "Other UI or cursor", true).Path == "Direct status writes prohibited", "pin unsafe");
        string fn = "HumankindLLMBridge.OrderExecutor/<>c__DisplayClass311_1.<ExecutePlayerBattleOrder>b__4";
        string lf = "HumankindLLMBridge.OrderExecutor.<Run>g__Check|12_0";
        Assert(OwnerCountsEqual(Owners(new[] { fn }), Owners(new[] { fn.Replace("311", "313", StringComparison.Ordinal) })), "closure renumber");
        Assert(OwnerCountsEqual(Owners(new[] { lf, lf }), Owners(new[] { lf.Replace("|12_", "|99_", StringComparison.Ordinal), lf.Replace("|12_", "|99_", StringComparison.Ordinal) })), "local fn renumber");
        Assert(!OwnerCountsEqual(Owners(new[] { lf }), Owners(new[] { "HumankindLLMBridge.OrderExecutor/<>c__DisplayClass12_0.<Run>g__Check|0" })), "local != closure");
        var a = Syn("OrderX", bridge: "Bridge.Post@IL_0012"); var b = Syn("OrderX", bridge: "Bridge.Post@IL_0056");
        Assert(Stamp(a) == Stamp(b) && Origin(a).SequenceEqual(Origin(b), StringComparer.Ordinal), "offset invariant");
        string dir = Path.Combine(Path.GetTempPath(), "pda_rnr_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            AuditReportChecks.CheckNativeHeaders(dir);
            var row = Syn("OrderOne");
            var mini = new ManifestTable(1, "test", "0", new() { ["Order"] = 1, ["Request"] = 0 }, new() { ["OrderOne"] = new(Stamp(row), false, Array.Empty<string>()) });
            string bad = Path.Combine(dir, "bad.csv");
            row["StaticEvidence"] = "=BAD()";
            ReviewFieldsPort.WriteCsvFile(bad, Header, new[] { Header.Select(h => row[h]).ToArray() }, false);
            bool badCell = false;
            try { ReadCsv(bad, mini); } catch (InvalidDataException ex) { badCell = ex.Message == "unsafe_or_multiline_cell"; }
            Assert(badCell, "formula cell rejected");
            string tam = Path.Combine(dir, "tam.json"); File.WriteAllText(tam, "{\"Schema\":1}");
            bool badMan = false;
            try { DigestTable(tam); } catch (InvalidDataException ex) { badMan = ex.Message == "manifest_mismatch"; }
            Assert(badMan, "tampered manifest rejected");
        }
        finally { Directory.Delete(dir, true); }
        return 0;
    }
}
