using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/receipt_check.py (Block IV):
/// reads only completion counters and order receipts to verify balanced reconciliation.
/// </summary>
public static class ReceiptCheckPort
{
    private static readonly Regex ReceiptHex32 = new(@"\A[0-9a-f]{32}\z", RegexOptions.CultureInvariant);

    public sealed record ReceiptReport(
        string Mode,
        bool Balanced,
        int ToolRows,
        int OrderRows,
        int Receipts,
        int VerifiedByTool,
        int VerifiedByOrder,
        int UnverifiedTargetsMarkedApplied,
        Dictionary<string, int> Discrepancies);

    private static List<JsonElement> ReadRows(string path)
    {
        var list = new List<JsonElement>();
        if (!File.Exists(path)) return list;
        string text = Encoding.UTF8.GetString(File.ReadAllBytes(path));
        if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        foreach (string line in text.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0) continue;
            byte[] lineBytes = Encoding.UTF8.GetBytes(trimmed);
            _ = ScenarioJson.ReadStrictObjectFromBytes(lineBytes, rejectDuplicateKeys: true);
            using var doc = JsonDocument.Parse(lineBytes);
            list.Add(doc.RootElement.Clone());
        }
        return list;
    }

    private static string? OptStr(JsonElement e, string key) =>
        e.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static int? OptInt(JsonElement e, string key) =>
        e.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out int v) ? v : null;

    private static int IntOrZero(JsonElement e, string key) => OptInt(e, key) is int v ? v : 0;

    private static bool IsTruthy(JsonElement e, string key)
    {
        if (!e.TryGetProperty(key, out var p)) return false;
        return p.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.Number => p.TryGetDouble(out double d) && d != 0.0,
            JsonValueKind.String => !string.IsNullOrEmpty(p.GetString()),
            JsonValueKind.Array => p.GetArrayLength() > 0,
            JsonValueKind.Object => p.EnumerateObject().Any(),
            _ => false
        };
    }

    private static bool Same(JsonElement a, JsonElement b)
    {
        foreach (string k in new[] { "ToolCallId", "Turn", "Round", "EmpireIndex" })
        {
            bool ha = a.TryGetProperty(k, out var pa) && pa.ValueKind != JsonValueKind.Null;
            bool hb = b.TryGetProperty(k, out var pb) && pb.ValueKind != JsonValueKind.Null;
            if (ha != hb) return false;
            if (ha && !ControlAuditPort.JsonEqual(pa, pb)) return false;
        }
        return true;
    }

    private static (string Kind, string Value) ActionKey(JsonElement e)
    {
        if (!e.TryGetProperty("ActionId", out var p) || p.ValueKind == JsonValueKind.Null)
            return ("N", string.Empty);
        if (p.ValueKind == JsonValueKind.String)
            return ("S", p.GetString() ?? string.Empty);
        return ("J", p.GetRawText());
    }

    private static int Verified(IReadOnlyList<JsonElement> group) =>
        group.Count(o => OptStr(o, "Outcome") == "Applied") +
        (group.Any(o => OptStr(o, "Outcome") == "VerifiedQueueMember") ? 1 : 0);

    public static ReceiptReport Reconcile(JsonElement manifest, IReadOnlyList<JsonElement> tools, IReadOnlyList<JsonElement> orders)
    {
        var issues = new Dictionary<string, int>(StringComparer.Ordinal);
        void Check(bool ok, string reason) { if (!ok) issues[reason] = issues.TryGetValue(reason, out int v) ? v + 1 : 1; }

        var outcomes = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var o in orders)
        {
            string oc = OptStr(o, "Outcome") ?? string.Empty;
            outcomes[oc] = outcomes.TryGetValue(oc, out int ov) ? ov + 1 : 1;
        }
        int OutcomeCount(string k) => outcomes.TryGetValue(k, out int v) ? v : 0;

        (string Key, int Count)[] checks =
        {
            ("TotalToolCalls", tools.Count), ("TotalCommandsExecuted", orders.Count),
            ("AppliedOrders", OutcomeCount("Applied")), ("VerifiedQueueMembers", OutcomeCount("VerifiedQueueMember")),
            ("RejectedOrders", OutcomeCount("Rejected")), ("PendingOrders", OutcomeCount("PendingOrUnverified")),
            ("TurnControlRows", OutcomeCount("TurnControl")), ("NonGameRows", OutcomeCount("NotGameOrder"))
        };
        foreach (var (key, n) in checks)
            if (manifest.TryGetProperty(key, out var mp))
                Check(mp.ValueKind == JsonValueKind.Number && mp.TryGetInt32(out int mv) && mv == n, "ManifestMismatch." + key);

        bool linked = tools.Any(r => r.TryGetProperty("OrderRows", out var orw) && orw.ValueKind != JsonValueKind.Null) ||
                      orders.Any(r => !string.IsNullOrEmpty(OptStr(r, "ReceiptId")));
        int expected = tools.Sum(t => IntOrZero(t, "VerifiedActions"));
        var groups = new Dictionary<string, List<JsonElement>>(StringComparer.Ordinal);
        var legacy = new Dictionary<(int, int, int, int), List<JsonElement>>();
        int unverifiable = 0;

        foreach (var order in orders)
        {
            string msg = (OptStr(order, "VerificationMessage") ?? string.Empty).ToLowerInvariant();
            if (OptStr(order, "Outcome") == "Applied" && msg.Contains("target outcome is unverified", StringComparison.Ordinal))
            {
                unverifiable++;
                Check(false, "TargetUnverifiedButApplied");
            }
            string pk = OptStr(order, "PhaseKind") ?? string.Empty;
            if (pk != "Interactive" && pk != "WakeUp" && pk != "Operator")
            {
                Check(string.IsNullOrEmpty(OptStr(order, "ReceiptId")), "UnexpectedReceiptOutsideTool");
                continue;
            }
            if (linked)
            {
                string receipt = OptStr(order, "ReceiptId") ?? string.Empty;
                Check(ReceiptHex32.IsMatch(receipt), "MissingOrderReceipt");
                if (!groups.TryGetValue(receipt, out var list)) { list = new List<JsonElement>(); groups[receipt] = list; }
                list.Add(order);
            }
            else
            {
                var lk = (IntOrZero(order, "Turn"), IntOrZero(order, "EmpireIndex"), IntOrZero(order, "SubPhaseIndex"), IntOrZero(order, "Round"));
                if (!legacy.TryGetValue(lk, out var list)) { list = new List<JsonElement>(); legacy[lk] = list; }
                list.Add(order);
            }
        }

        int observed = linked ? groups.Values.Sum(Verified) : legacy.Values.Sum(Verified);
        if (linked)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in tools)
            {
                string? key = OptStr(row, "ReceiptId");
                int? n = OptInt(row, "OrderRows");
                if (IsTruthy(row, "IsEndTurnGate"))
                {
                    Check(string.IsNullOrEmpty(key) && (!n.HasValue || n.Value == 0) && !IsTruthy(row, "VerifiedActions"), "EndGateClaimedOrder");
                    continue;
                }
                if (n == 0 && string.IsNullOrEmpty(key))
                {
                    Check(!IsTruthy(row, "VerifiedActions"), "ActionWithoutOrder");
                    continue;
                }
                if (string.IsNullOrEmpty(key) || used.Contains(key) || !n.HasValue || n.Value < 1)
                {
                    Check(false, "MissingOrReusedToolReceipt");
                    continue;
                }
                used.Add(key);
                var batch = groups.TryGetValue(key, out var found) ? found : new List<JsonElement>();
                Check(n.Value == batch.Count, "ReceiptSizeMismatch");
                Check(batch.All(r => Same(row, r)), "ReceiptCrossedSeatTurnOrCall");
                var actionIds = batch.Select(ActionKey).ToHashSet();
                Check(actionIds.Count == batch.Count, "RepeatedAction");
                Check(Verified(batch) == IntOrZero(row, "VerifiedActions"), "VerificationMismatch");
                Check(batch.Any(r => OptStr(r, "Outcome") == "PendingOrUnverified") == IsTruthy(row, "PendingVerification"), "PendingMismatch");
            }
            Check(used.SetEquals(groups.Keys), "UnmatchedReceipts");
        }
        Check(observed == expected, "VerifiedActionCountMismatch");
        return new ReceiptReport(linked ? "Linked" : "LegacyCountsOnly", issues.Count == 0,
            tools.Count, orders.Count, groups.Count, expected, observed, unverifiable,
            issues.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal));
    }

    public static ReceiptReport Inspect(string runDir)
    {
        using var mDoc = ControlAuditPort.ReadManifestShared(Path.Combine(runDir, "match_manifest.json"));
        return Reconcile(mDoc.RootElement, ReadRows(Path.Combine(runDir, "tool_calls.jsonl")), ReadRows(Path.Combine(runDir, "action_audit.jsonl")));
    }

    public static int RunSelfTest(string repoRoot)
    {
        _ = repoRoot;
        static void Assert(bool ok, string msg) { if (!ok) throw new InvalidOperationException("ReceiptCheckPort self-test failed: " + msg); }
        static JsonElement El(string json) { using var d = JsonDocument.Parse(json); return d.RootElement.Clone(); }

        string rid = new string('a', 32);
        var meta = El("{\"TotalToolCalls\":1,\"TotalCommandsExecuted\":2,\"PendingOrders\":1,\"AppliedOrders\":1}");
        var tool = El($"{{\"Turn\":356,\"Round\":16,\"EmpireIndex\":2,\"ReceiptId\":\"{rid}\",\"ToolCallId\":\"call\",\"OrderRows\":2,\"VerifiedActions\":1,\"PendingVerification\":true}}");
        var a = El($"{{\"Turn\":356,\"Round\":16,\"EmpireIndex\":2,\"ReceiptId\":\"{rid}\",\"ToolCallId\":\"call\",\"Outcome\":\"Applied\",\"ActionId\":\"1\",\"PhaseKind\":\"Interactive\"}}");
        var b = El($"{{\"Turn\":356,\"Round\":16,\"EmpireIndex\":2,\"ReceiptId\":\"{rid}\",\"ToolCallId\":\"call\",\"Outcome\":\"PendingOrUnverified\",\"ActionId\":\"2\",\"PhaseKind\":\"Interactive\"}}");
        Assert(Reconcile(meta, new[] { tool }, new[] { a, b }).Balanced, "balanced linked batch");
        Assert(!Reconcile(meta, new[] { tool }, new[] { a }).Balanced, "size mismatch");
        Assert(!Reconcile(meta, new[] { tool }, new[] { a, El($"{{\"Turn\":356,\"Round\":16,\"EmpireIndex\":1,\"ReceiptId\":\"{rid}\",\"ToolCallId\":\"call\",\"Outcome\":\"PendingOrUnverified\",\"ActionId\":\"2\",\"PhaseKind\":\"Interactive\"}}") }).Balanced, "cross-seat");
        Assert(!Reconcile(meta, new[] { tool }, new[] { a, El($"{{\"Turn\":356,\"Round\":16,\"EmpireIndex\":2,\"ReceiptId\":\"{rid}\",\"ToolCallId\":\"call\",\"Outcome\":\"PendingOrUnverified\",\"ActionId\":\"1\",\"PhaseKind\":\"Interactive\"}}") }).Balanced, "dup ActionId");
        var unv = El($"{{\"Turn\":356,\"Round\":16,\"EmpireIndex\":2,\"ReceiptId\":\"{rid}\",\"ToolCallId\":\"call\",\"Outcome\":\"Applied\",\"ActionId\":\"1\",\"PhaseKind\":\"Interactive\",\"VerificationMessage\":\"The target outcome is unverified.\"}}");
        var unvRep = Reconcile(meta, new[] { tool }, new[] { unv, b });
        Assert(!unvRep.Balanced && unvRep.UnverifiedTargetsMarkedApplied == 1, "unverified target marked applied");

        var old = El("{\"PhaseKind\":\"Interactive\",\"Outcome\":\"Applied\",\"VerificationMessage\":\"The target outcome is unverified.\"}");
        var leg = Reconcile(El("{}"), new[] { El("{\"VerifiedActions\":2}") }, new[] { old });
        Assert(!leg.Balanced && leg.UnverifiedTargetsMarkedApplied == 1 && leg.VerifiedByTool - leg.VerifiedByOrder == 1, "legacy incomplete");
        Assert(!Reconcile(El("{}"), new[] { El($"{{\"OrderRows\":1,\"VerifiedActions\":0,\"ReceiptId\":\"{new string('b', 32)}\"}}") }, Array.Empty<JsonElement>()).Balanced, "missing orders");

        var gateRows = new[] { El("{\"IsEndTurnGate\":true,\"ToolName\":\"end_turn\"}"), El("{\"OrderRows\":0,\"VerifiedActions\":0}") };
        var relOrders = new[] { El("{\"Outcome\":\"TurnControl\",\"PhaseKind\":\"BarrierRelease\"}") };
        Assert(Reconcile(El("{\"TurnControlRows\":1}"), gateRows, relOrders).Balanced, "gate/release balanced");
        Assert(!Reconcile(El("{\"TurnControlRows\":0}"), gateRows, relOrders).Balanced, "gate/release mismatch");
        return 0;
    }
}
