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
        "类型", "原生类", "静态证据", "桥构造", "同方法存在发单调用（非回执）", "桥引用", "玩家界面构造",
        "光标或表现层构造", "调试或编辑器构造", "内置AI构造", "其他构造", "界面或光标引用", "原生校验",
        "原生处理", "原生评估", "编辑器订单", "仅上帝模式可达的界面构造点", "带调试标记的方法构造点",
        "其他界面构造点（待核非权限）", "效果提示异步构造点"
    };

    public static readonly IReadOnlyDictionary<string, int> Expected =
        new Dictionary<string, int>(StringComparer.Ordinal) { ["Order"] = 313, ["Request"] = 98 };

    public const string RuleHash = "14393281959fe4d8e4abe26e9b24dcd747fc22379029f225b7e02bc6ad0dcc90";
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
        foreach (string p in Labels(row["桥构造"]))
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
        Check(parsed.Count > 0 && parsed[0].SequenceEqual(Header, StringComparer.Ordinal), "unexpected_header");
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
            string name = row["原生类"], kind = row["类型"];
            Check(!result.ContainsKey(name) && table.Types.ContainsKey(name) && Expected.ContainsKey(kind), "unknown_or_duplicate_type");
            Check(table.Types[name].Stamp == Stamp(row), "native_callers_changed");
            string ed = row["编辑器订单"];
            Check((ed == "False" || ed == "True") && (ed == "True") == name.StartsWith("EditorOrder", StringComparison.Ordinal), "invalid_editor_flag");
            foreach (string key in new[] { "桥构造" }.Concat(Header.Skip(6).Take(5)).Concat(Header.Skip(16)))
            {
                string rawSites = row[key];
                if (string.IsNullOrEmpty(rawSites)) continue;
                string[] parts = rawSites.Split(" | ");
                var set = new HashSet<string>(parts, StringComparer.Ordinal);
                Check(set.Count == parts.Length && set.All(s => SiteRegex.IsMatch(s)), "invalid_constructor_site");
            }
            Check(string.IsNullOrEmpty(row[Header[4]]) || !string.IsNullOrEmpty(row["桥构造"]), "post_without_constructor");
            result[name] = row;
            kindCounts[kind] = kindCounts.TryGetValue(kind, out int kc) ? kc + 1 : 1;
        }
        Check(result.Count == table.Types.Count && Expected.All(kv => kindCounts.TryGetValue(kv.Key, out int kc) && kc == kv.Value), "type_set_changed");
        return (result.Values.OrderBy(x => x["类型"], StringComparer.Ordinal).ThenBy(x => x["原生类"], StringComparer.Ordinal).ToList(), Sha256Hex(raw));
    }

    public static SourcePartition Source(IReadOnlyDictionary<string, string> row)
    {
        string name = row["原生类"];
        var ui = Labels(row["玩家界面构造"]);
        ui.UnionWith(Labels(row["光标或表现层构造"]));
        var god = Labels(row[Header[16]]);
        var debug = Labels(row[Header[17]]);
        bool editor = row["编辑器订单"] == "True";
        var rem = new HashSet<string>(ui, StringComparer.Ordinal);
        rem.ExceptWith(god);
        rem.ExceptWith(debug);
        var expectedRem = editor ? new HashSet<string>(StringComparer.Ordinal) : rem;
        Check(god.IsSubsetOf(ui) && debug.IsSubsetOf(ui) && Labels(row[Header[18]]).SetEquals(expectedRem), "conflicting_site_partition");
        string group = editor ? "编辑器" : ui.Count > 0 && god.SetEquals(ui) ? "全界面直接上帝" : god.Count > 0 ? "混合入口" : ui.Count > 0 ? "其他UI或光标" : "非UI";
        if (group == "全界面直接上帝") Check(NativeRouteRulesPort.GodOnly.Contains(name), "unexpected_exclusive_site");
        if (group == "混合入口") Check(NativeRouteRulesPort.Mixed.ContainsKey(name), "unexpected_mixed_site");
        return new SourcePartition(ui, god, debug, group);
    }

    public static (string Tag, string Path, string Why) Decision(IReadOnlyDictionary<string, string> row, string group, bool originallyBuilt)
    {
        string name = row["原生类"];
        if (row["类型"] == "Request")
        {
            if (name == "RequestSimulationEventEffectsMultipleEvaluations" &&
                (!originallyBuilt || !Origin(row).SequenceEqual(new[] { "HumankindLLMBridge.OrderExecutor.InspectCurrentLegacyTooltip" }, StringComparer.Ordinal)))
                return ("求值路径待核", "禁止通用求值", "必须核对本席已获传承菜单及完整顺序。");
            if (name == "StealthTerritoryDetectionDetailsRequest" &&
                (!originallyBuilt || !OwnerCountsEqual(Owners(Origin(row)), Owners(new[] { "HumankindLLMBridge.OrderExecutor/<>c__DisplayClass95_0.<InspectTerritoryStealthPreview>b__0" }))))
                return ("地针路径待核", "禁止通用求值", "必须核对本席可用的领土地针。");
            if (NativeRouteRulesPort.Requests.TryGetValue(name, out var rq)) return rq;
            Check(originallyBuilt, "request_missing_review");
            return ("请求构造待验", "按本席入口复核", "桥有构造。不能仅凭 Request、处理器或求值函数认定只读、可见、安全或已开放。");
        }
        if (group == "编辑器") return ("编辑器", "禁止开放", "编辑器原生类型。调试和编辑工具不属于实验席。");
        if (group == "全界面直接上帝")
            return ("上帝模式", "禁止开放", "所有已见界面构造均需上帝模式。" + (name == "OrderBattleInstantResolve" ? "普通 instant 为个人偏好 OrderBattleSetInstantResolve。" : string.Empty));
        if (NativeRouteRulesPort.Restricted.TryGetValue(name, out var rWhy)) return ("调试或教学", "禁止开放", rWhy);
        if (NativeRouteRulesPort.Auto.TryGetValue(name, out var aWhy)) return ("自动回执或同步", "原生自动处理", aWhy);
        if (NativeRouteRulesPort.Session.TryGetValue(name, out var sWhy)) return ("主持或会话", "玩家工具不开放", sWhy);
        if (name == "OrderChangeNotificationStatus")
        {
            if (originallyBuilt && Origin(row).SequenceEqual(new[] { "HumankindLLMBridge.OrderExecutor.DismissBattlePin" }, StringComparer.Ordinal))
                return ("受限战报收起", "acknowledge_report", "只允许本席收到的战后图钉。核对完整通知、唯一战斗和本席的临时报告凭证，原生仅写 Dismissed。无通用状态、已读、叙事、标志或其他玩家的选项。");
            return ("手动与自动通知", "禁止直接写状态", "手动收起、标为已读及自动事件共用状态写入。校验仅核通知编号存在，不能代替 resolve_event 或报告确认。");
        }
        if (NativeRouteRulesPort.Equivalents.TryGetValue(name, out var eq)) return ("另有显式路径", eq.Path, eq.Why);
        if (name == "OrderGoToAndSettle")
            return ("已定位玩家路径", "goto_and_settle", "原可见地格路径与 PostRememberedSettlement 互斥。后者要求本席已探索、当前不可见、完整属军和原生组合光标。无法确认时不发单，不返回隐藏地格的路径或原因。");
        if (name == "OrderBattleContinueSiege")
            return ("间接界面时机待核", "siege_command continue", "开关只退出战斗游标。Unbind 0045–0069 在等待围攻方首次行动时构造。校验通过不代表随时可提交。");
        if (NativeRouteRulesPort.Receipts.TryGetValue(name, out var rcWhy))
            return ("已有受限回执", "原生展示回调优先", rcWhy + " 已有构造不证明需要玩家输入。");
        if (NativeRouteRulesPort.Mixed.TryGetValue(name, out var mx)) return ("已定位玩家路径", mx.Path, mx.Why);
        if (NativeRouteRulesPort.Manual.TryGetValue(name, out var mn)) return ("已定位玩家路径", mn.Path, mn.Why);
        if (originallyBuilt) return ("桥与界面构造待验", "静态候选", "需核具体调用方、参战或所有权、同帧目标和原生回执。");
        Check(group == "非UI", "missing_ui_review");
        if (NativeRouteRulesPort.SystemInternal.Contains(name)) return ("引擎生命周期", "原生自动处理", "内部 AI、服务器或回合同步，无新增的玩家输入。");
        if (!string.IsNullOrEmpty(row["调试或编辑器构造"]) || row["其他构造"].Contains("Automation.", StringComparison.Ordinal))
            return ("非UI调试或测试", "禁止开放", "存在开发工具或测试构造，无普通触发证据。");
        if (!string.IsNullOrEmpty(row["内置AI构造"])) return ("内置 AI", "不开放", "AI 专用调用不能作为普通玩家权限的依据。");
        if (!string.IsNullOrEmpty(row["其他构造"])) return ("互操作待核", "不开放", "未见实际玩家调用，不能凭通用辅助方法开放。");
        return ("无直接构造", "需复核", "当前程序集未见构造点，不排除反射或外部绑定。");
    }

    public static string ClassifySite(string name, string point, string group, HashSet<string> god, HashSet<string> debug, string kind)
    {
        if (group == "编辑器") return "编辑器";
        if (god.Contains(point)) return "直接上帝门控";
        if (debug.Contains(point)) return "调试标记";
        if (NativeRouteRulesPort.Restricted.ContainsKey(name) || point.Contains("Presentation.DefaultCursor.SpawnArmy@", StringComparison.Ordinal)) return "上级受限或教程";
        if (NativeRouteRulesPort.Auto.ContainsKey(name) || NativeRouteRulesPort.Receipts.ContainsKey(name)) return "原生同步或展示";
        if (NativeRouteRulesPort.Session.ContainsKey(name)) return "主持或会话";
        if (name == "OrderBattleContinueSiege") return "关闭窗口触发，投票时机待核";
        if (name == "OrderCancelChangeFaction" && point.Contains("FindInitiallyFocusedCardIndex", StringComparison.Ordinal)) return "界面初始化回调";
        if (name == "OrderChangeNotificationStatus")
        {
            if (point.Contains("UI.BattleAftermathPinsSubset.DismissBattleAftermath@", StringComparison.Ordinal)) return "本席战报图钉收起按钮";
            if (point.Contains("Dismiss", StringComparison.Ordinal) || point.Contains("MarkAsRead", StringComparison.Ordinal)) return "收起或已读，禁止裸写";
            return "关联界面状态，禁止裸写";
        }
        if (name == "OrderEmpireReady" && point.Contains("UponCompletion", StringComparison.Ordinal)) return "原生完成回调";
        if (NativeRouteRulesPort.Mixed.ContainsKey(name) || NativeRouteRulesPort.Manual.ContainsKey(name)) return "已定位普通路径";
        if (name == "OrderDeclareAnyWar") return "隐式选择，保留显式替代";
        if (kind == "Request") return NativeRouteRulesPort.Requests.TryGetValue(name, out var rq) ? rq.Tag : "请求构造待验";
        return "构造待核";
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
            string name = q["原生类"], kind = q["类型"];
            bool built = !string.IsNullOrEmpty(q["桥构造"]);
            var part = Source(q);
            var refEntry = table.Types[name];
            var (tag, path, why) = Decision(q, part.Group, refEntry.Built);
            bool drift = built != refEntry.Built;
            if (drift) veto.Add(name);
            string status = drift ? "桥构造变化，原结论需复核" : "构造来源与审定版一致";
            string[] current = Origin(q);
            if (!drift && !current.SequenceEqual(refEntry.Owners, StringComparer.Ordinal))
            {
                if (OwnerCountsEqual(Owners(current), Owners(refEntry.Owners))) { status = "仅闭包外层方法编号变化"; renumbered.Add(name); }
                else { status = "桥构造方法或数量变化，需复核"; moved.Add(name); }
            }
            string rawBuild = built ? "有桥构造" : "无桥构造";
            var st = stats[kind];
            Inc(st.Groups, part.Group); Inc(st.Decisions, tag); Inc(st.ByBuild, rawBuild);
            (string Key, bool On)[] flags =
            {
                ("原生类", true), ("有桥构造", built), ("同方法共现", !string.IsNullOrEmpty(q[Header[4]])), ("有UI或光标", part.Ui.Count > 0),
                ("编辑器", part.Group == "编辑器"), ("含上帝构造点", part.God.Count > 0), ("全界面直接上帝", part.Group == "全界面直接上帝"),
                ("编辑器含上帝标记", part.Group == "编辑器" && part.God.Count > 0), ("混合入口", part.Group == "混合入口"),
                ("有调试方法标记", part.Debug.Count > 0), ("有异步映射", !string.IsNullOrEmpty(q[Header[19]])),
                ("未构造非编辑器界面", !built && part.Ui.Count > 0 && part.Group != "编辑器"),
                ("无界面且无桥构造", !built && part.Ui.Count == 0), ("有桥无UI", built && part.Ui.Count == 0)
            };
            foreach (var f in flags) if (f.On) Inc(st.CrossTags, f.Key);
            var uiLabels = Labels(q["玩家界面构造"]);
            var bySite = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string pt in part.Ui.OrderBy(x => x, StringComparer.Ordinal))
            {
                string tr = ClassifySite(name, pt, part.Group, part.God, part.Debug, kind);
                Inc(bySite, tr);
                sites.Add(new[] { kind, name, part.Group, uiLabels.Contains(pt) ? "UI" : "光标或表现层", pt, part.God.Contains(pt) ? "1" : "0", part.Debug.Contains(pt) ? "1" : "0", tr });
            }
            string linkage = string.Join(" | ", Header.Skip(6).Take(5).Select(k => q[k]).Where(v => !string.IsNullOrEmpty(v)));
            if (string.IsNullOrEmpty(linkage)) linkage = "未见";
            annotated.Add(new[] { kind, name, part.Group, rawBuild, status, tag, path, why, linkage, q["桥构造"], q[Header[4]], q["原生校验"], q["原生处理"], q["原生评估"], q["界面或光标引用"], q[Header[19]] });
            if (part.Group == "混合入口")
                mixed.Add(new[] { name, rawBuild, GetCount(bySite, "直接上帝门控").ToString(CultureInfo.InvariantCulture), GetCount(bySite, "上级受限或教程").ToString(CultureInfo.InvariantCulture), GetCount(bySite, "原生完成回调").ToString(CultureInfo.InvariantCulture), GetCount(bySite, "已定位普通路径").ToString(CultureInfo.InvariantCulture), tag, path, why });
        }
        foreach (var kv in Expected)
        {
            var st = stats[kv.Key];
            Check(st.Groups.Values.Sum() == kv.Value && st.Decisions.Values.Sum() == kv.Value && st.ByBuild.Values.Sum() == kv.Value, "double_counted_type");
            Check(GetCount(st.CrossTags, "编辑器含上帝标记") + GetCount(st.CrossTags, "全界面直接上帝") + GetCount(st.CrossTags, "混合入口") == GetCount(st.CrossTags, "含上帝构造点"), "double_counted_god");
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
            if (r[0] == "Order" && r[3] == "无桥构造" && r[2] != "非UI" && r[2] != "编辑器") Inc(missing, r[5]);
        Check(missing.Values.Sum() == GetCount(rs.Stats["Order"].CrossTags, "未构造非编辑器界面"), "ui_gap_partition");
        if (Directory.Exists(destDir)) throw new IOException("destination_exists");
        Directory.CreateDirectory(destDir);
        WriteSafeCsv(Path.Combine(destDir, "reviewed.csv"), "类型,原生类,互斥分组,构造证据,与基线比较,原生用途,操作边界或对应入口,依据和限制,原生构造位置,桥构造位置,同方法出现发单调用（不证明发单）,原生校验,原生处理,原生评估,界面或光标引用,异步映射", rs.Annotated);
        WriteSafeCsv(Path.Combine(destDir, "ui-sites.csv"), "类型,原生类,互斥分组,来源,构造点标签,直接上帝,方法带调试标记,使用依据", rs.Sites);
        WriteSafeCsv(Path.Combine(destDir, "mixed.csv"), "原生类,桥构造,直接上帝标签,上游受限标签,原生完成回调标签,普通路径标签,原生用途,对应入口,依据和限制", rs.Mixed);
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
                WriteSortedDict(w, "处理结论", kv.Value.Decisions); WriteSortedDict(w, "按构造", kv.Value.ByBuild);
                WriteSortedDict(w, "标签交叉", kv.Value.CrossTags); WriteSortedDict(w, "类型分组", kv.Value.Groups);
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
            r["类型"] = kind; r["原生类"] = name; r["玩家界面构造"] = ui; r["桥构造"] = bridge;
            r["编辑器订单"] = name.StartsWith("EditorOrder", StringComparison.Ordinal) ? "True" : "False";
            r[Header[16]] = god; r[Header[17]] = debug;
            if (r["编辑器订单"] == "False")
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
        Assert(Decision(Syn("RequestBattleReload", "Request"), "其他UI或光标", false).Tag == "系统重载有写入", "reload denied");
        bool unseenFail = false;
        try { Decision(Syn("RequestUnseen", "Request"), "非UI", false); } catch (InvalidDataException) { unseenFail = true; }
        Assert(unseenFail, "unseen request must fail");
        Assert(Decision(Syn("OrderChangeNotificationStatus", bridge: "HumankindLLMBridge.OrderExecutor.DismissBattlePin@IL_0079"), "其他UI或光标", true).Path == "acknowledge_report", "pin route");
        Assert(Decision(Syn("OrderChangeNotificationStatus", bridge: "Other.Unsafe@IL_0001"), "其他UI或光标", true).Path == "禁止直接写状态", "pin unsafe");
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
            var row = Syn("OrderOne");
            var mini = new ManifestTable(1, "test", "0", new() { ["Order"] = 1, ["Request"] = 0 }, new() { ["OrderOne"] = new(Stamp(row), false, Array.Empty<string>()) });
            string bad = Path.Combine(dir, "bad.csv");
            row["静态证据"] = "=BAD()";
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
