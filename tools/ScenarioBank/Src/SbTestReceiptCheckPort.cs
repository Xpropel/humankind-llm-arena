using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_receipt_check.py exercising ReceiptCheckPort.
/// Verifies linked-batch reconciliation, legacy count-only fallback, unverified-target
/// rejection, end-turn gate/release separation, and temp-dir Inspect() with UTF-8 BOM.
/// </summary>
public static class SbTestReceiptCheckPort
{
    public static int RunSelfTest(string repoRoot)
    {
        _ = repoRoot;
        int passed = 0;

        TestOneCompletedCallWithDifferentOutcomes();
        passed++;
        TestIncompleteLegacyRecordAndMissingReceipts();
        passed++;
        TestGateAndReleaseAreSeparate();
        passed++;
        TestInspectFromTempDirectoryWithBomAndMissingLogs();
        passed++;
        TestAdditionalNegativeDiscrepancyCodes();
        passed++;

        Console.WriteLine($"SbTestReceiptCheckPort self-test: {passed}/5 passed");
        return 0;
    }

    private static JsonElement ParseEl(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static JsonElement El(JsonObject obj)
    {
        using var doc = JsonDocument.Parse(obj.ToJsonString(ScenarioJson.CompactJson));
        return doc.RootElement.Clone();
    }

    private static void TestOneCompletedCallWithDifferentOutcomes()
    {
        string rid = new('a', 32);
        var meta = El(new JsonObject
        {
            ["TotalToolCalls"] = 1,
            ["TotalCommandsExecuted"] = 2,
            ["PendingOrders"] = 1,
            ["AppliedOrders"] = 1
        });
        var tool = El(new JsonObject
        {
            ["Turn"] = 356,
            ["Round"] = 16,
            ["EmpireIndex"] = 2,
            ["ReceiptId"] = rid,
            ["ToolCallId"] = "call",
            ["OrderRows"] = 2,
            ["VerifiedActions"] = 1,
            ["PendingVerification"] = true
        });
        var applied = El(new JsonObject
        {
            ["Turn"] = 356,
            ["Round"] = 16,
            ["EmpireIndex"] = 2,
            ["ReceiptId"] = rid,
            ["ToolCallId"] = "call",
            ["Outcome"] = "Applied",
            ["ActionId"] = "1",
            ["PhaseKind"] = "Interactive"
        });
        var pending = El(new JsonObject
        {
            ["Turn"] = 356,
            ["Round"] = 16,
            ["EmpireIndex"] = 2,
            ["ReceiptId"] = rid,
            ["ToolCallId"] = "call",
            ["Outcome"] = "PendingOrUnverified",
            ["ActionId"] = "2",
            ["PhaseKind"] = "Interactive"
        });

        var ok = ReceiptCheckPort.Reconcile(meta, new[] { tool }, new[] { applied, pending });
        ScenarioJson.Check(ok.Balanced && ok.Mode == "Linked" && ok.Receipts == 1 && ok.VerifiedByTool == 1 && ok.VerifiedByOrder == 1,
            "linked batch with mixed Applied/PendingOrUnverified must balance");
        ScenarioJson.Check(ok.Discrepancies.Count == 0 && ok.UnverifiedTargetsMarkedApplied == 0,
            "balanced linked batch must have zero discrepancies");

        var wrongSize = ReceiptCheckPort.Reconcile(meta, new[] { tool }, new[] { applied });
        ScenarioJson.Check(!wrongSize.Balanced && wrongSize.Discrepancies.ContainsKey("ReceiptSizeMismatch"),
            "missing second order must trigger ReceiptSizeMismatch");

        var crossSeat = El(new JsonObject
        {
            ["Turn"] = 356,
            ["Round"] = 16,
            ["EmpireIndex"] = 1,
            ["ReceiptId"] = rid,
            ["ToolCallId"] = "call",
            ["Outcome"] = "PendingOrUnverified",
            ["ActionId"] = "2",
            ["PhaseKind"] = "Interactive"
        });
        var seatRep = ReceiptCheckPort.Reconcile(meta, new[] { tool }, new[] { applied, crossSeat });
        ScenarioJson.Check(!seatRep.Balanced && seatRep.Discrepancies.ContainsKey("ReceiptCrossedSeatTurnOrCall"),
            "cross-seat order must trigger ReceiptCrossedSeatTurnOrCall");

        var dupAction = El(new JsonObject
        {
            ["Turn"] = 356,
            ["Round"] = 16,
            ["EmpireIndex"] = 2,
            ["ReceiptId"] = rid,
            ["ToolCallId"] = "call",
            ["Outcome"] = "PendingOrUnverified",
            ["ActionId"] = "1",
            ["PhaseKind"] = "Interactive"
        });
        var dupRep = ReceiptCheckPort.Reconcile(meta, new[] { tool }, new[] { applied, dupAction });
        ScenarioJson.Check(!dupRep.Balanced && dupRep.Discrepancies.ContainsKey("RepeatedAction"),
            "duplicate ActionId in receipt batch must trigger RepeatedAction");

        var unverifiedApplied = El(new JsonObject
        {
            ["Turn"] = 356,
            ["Round"] = 16,
            ["EmpireIndex"] = 2,
            ["ReceiptId"] = rid,
            ["ToolCallId"] = "call",
            ["Outcome"] = "Applied",
            ["ActionId"] = "1",
            ["PhaseKind"] = "Interactive",
            ["VerificationMessage"] = "The target outcome is unverified."
        });
        var unvRep = ReceiptCheckPort.Reconcile(meta, new[] { tool }, new[] { unverifiedApplied, pending });
        ScenarioJson.Check(!unvRep.Balanced && unvRep.UnverifiedTargetsMarkedApplied == 1 &&
                           unvRep.Discrepancies.ContainsKey("TargetUnverifiedButApplied"),
            "unverified target marked Applied must be flagged");
    }

    private static void TestIncompleteLegacyRecordAndMissingReceipts()
    {
        var old = El(new JsonObject
        {
            ["PhaseKind"] = "Interactive",
            ["Outcome"] = "Applied",
            ["VerificationMessage"] = "The target outcome is unverified."
        });
        var report = ReceiptCheckPort.Reconcile(
            ParseEl("{}"),
            new[] { El(new JsonObject { ["VerifiedActions"] = 2 }) },
            new[] { old });
        ScenarioJson.Check(!report.Balanced && report.Mode == "LegacyCountsOnly",
            "legacy report without ReceiptId must fail as LegacyCountsOnly");
        ScenarioJson.Check(report.UnverifiedTargetsMarkedApplied == 1,
            "legacy unverified target count must equal 1");
        ScenarioJson.Check(report.VerifiedByTool - report.VerifiedByOrder == 1,
            "legacy verified gap must equal 1");

        var missingOrders = El(new JsonObject
        {
            ["OrderRows"] = 1,
            ["VerifiedActions"] = 0,
            ["ReceiptId"] = new string('b', 32)
        });
        var missRep = ReceiptCheckPort.Reconcile(ParseEl("{}"), new[] { missingOrders }, Array.Empty<JsonElement>());
        ScenarioJson.Check(!missRep.Balanced && missRep.Discrepancies.ContainsKey("ReceiptSizeMismatch"),
            "tool receipt with zero matching order rows must fail");
    }

    private static void TestGateAndReleaseAreSeparate()
    {
        var rows = new[]
        {
            El(new JsonObject { ["IsEndTurnGate"] = true, ["ToolName"] = "end_turn" }),
            El(new JsonObject { ["OrderRows"] = 0, ["VerifiedActions"] = 0 })
        };
        var orders = new[]
        {
            El(new JsonObject { ["Outcome"] = "TurnControl", ["PhaseKind"] = "BarrierRelease" })
        };

        var ok = ReceiptCheckPort.Reconcile(El(new JsonObject { ["TurnControlRows"] = 1 }), rows, orders);
        ScenarioJson.Check(ok.Balanced && ok.Mode == "Linked", "gate and BarrierRelease must balance with TurnControlRows=1");

        var bad = ReceiptCheckPort.Reconcile(El(new JsonObject { ["TurnControlRows"] = 0 }), rows, orders);
        ScenarioJson.Check(!bad.Balanced && bad.Discrepancies.ContainsKey("ManifestMismatch.TurnControlRows"),
            "TurnControlRows=0 mismatch must fail");
    }

    private static void TestInspectFromTempDirectoryWithBomAndMissingLogs()
    {
        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_test_rcpt_");
        Directory.CreateDirectory(tmp);
        try
        {
            string rid = new('c', 32);
            var bom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
            string manifestJson = new JsonObject
            {
                ["TotalToolCalls"] = 1,
                ["TotalCommandsExecuted"] = 1,
                ["VerifiedQueueMembers"] = 1
            }.ToJsonString(ScenarioJson.CompactJson);
            string toolLine = new JsonObject
            {
                ["Turn"] = 12,
                ["Round"] = 1,
                ["EmpireIndex"] = 0,
                ["ReceiptId"] = rid,
                ["ToolCallId"] = "tc-1",
                ["OrderRows"] = 1,
                ["VerifiedActions"] = 1,
                ["PendingVerification"] = false
            }.ToJsonString(ScenarioJson.CompactJson);
            string orderLine = new JsonObject
            {
                ["Turn"] = 12,
                ["Round"] = 1,
                ["EmpireIndex"] = 0,
                ["ReceiptId"] = rid,
                ["ToolCallId"] = "tc-1",
                ["ActionId"] = "act-1",
                ["Outcome"] = "VerifiedQueueMember",
                ["PhaseKind"] = "WakeUp"
            }.ToJsonString(ScenarioJson.CompactJson);

            File.WriteAllText(Path.Combine(tmp, "match_manifest.json"), manifestJson, bom);
            File.WriteAllText(Path.Combine(tmp, "tool_calls.jsonl"), toolLine + "\n\n", bom);
            File.WriteAllText(Path.Combine(tmp, "action_audit.jsonl"), orderLine + "\n", bom);

            var ok = ReceiptCheckPort.Inspect(tmp);
            ScenarioJson.Check(ok.Balanced && ok.Mode == "Linked" && ok.ToolRows == 1 && ok.OrderRows == 1 && ok.VerifiedByOrder == 1,
                "Inspect must reconcile BOM-encoded manifest and JSONL with blank lines");

            File.Delete(Path.Combine(tmp, "action_audit.jsonl"));
            var missing = ReceiptCheckPort.Inspect(tmp);
            ScenarioJson.Check(!missing.Balanced && missing.OrderRows == 0 &&
                               missing.Discrepancies.ContainsKey("ManifestMismatch.TotalCommandsExecuted"),
                "Inspect with missing action_audit.jsonl must report discrepancy");
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    private static void TestAdditionalNegativeDiscrepancyCodes()
    {
        string rid = new('d', 32);
        var outsideReceipt = El(new JsonObject
        {
            ["Outcome"] = "TurnControl",
            ["PhaseKind"] = "BarrierRelease",
            ["ReceiptId"] = rid
        });
        var repOutside = ReceiptCheckPort.Reconcile(ParseEl("{}"), Array.Empty<JsonElement>(), new[] { outsideReceipt });
        ScenarioJson.Check(!repOutside.Balanced && repOutside.Discrepancies.ContainsKey("UnexpectedReceiptOutsideTool"),
            "BarrierRelease carrying a ReceiptId must be rejected");

        var gateClaimingOrder = El(new JsonObject
        {
            ["IsEndTurnGate"] = true,
            ["OrderRows"] = 1,
            ["VerifiedActions"] = 1
        });
        var repGate = ReceiptCheckPort.Reconcile(ParseEl("{}"), new[] { gateClaimingOrder }, Array.Empty<JsonElement>());
        ScenarioJson.Check(!repGate.Balanced && repGate.Discrepancies.ContainsKey("EndGateClaimedOrder"),
            "end_turn gate claiming orders must be rejected");

        var orphanAction = El(new JsonObject { ["OrderRows"] = 0, ["VerifiedActions"] = 1 });
        var repOrphan = ReceiptCheckPort.Reconcile(ParseEl("{}"), new[] { orphanAction }, Array.Empty<JsonElement>());
        ScenarioJson.Check(!repOrphan.Balanced && repOrphan.Discrepancies.ContainsKey("ActionWithoutOrder"),
            "zero-order row claiming VerifiedActions must be rejected");

        var badHexOrder = El(new JsonObject
        {
            ["Turn"] = 1,
            ["Round"] = 1,
            ["EmpireIndex"] = 0,
            ["PhaseKind"] = "Operator",
            ["ReceiptId"] = "NOTHEX",
            ["Outcome"] = "Applied",
            ["ActionId"] = "1"
        });
        var repHex = ReceiptCheckPort.Reconcile(ParseEl("{}"), Array.Empty<JsonElement>(), new[] { badHexOrder });
        ScenarioJson.Check(!repHex.Balanced && repHex.Discrepancies.ContainsKey("MissingOrderReceipt"),
            "non-hex32 ReceiptId must trigger MissingOrderReceipt");

        var reusedTool1 = El(new JsonObject { ["Turn"] = 1, ["Round"] = 1, ["EmpireIndex"] = 0, ["ReceiptId"] = rid, ["ToolCallId"] = "a", ["OrderRows"] = 1, ["VerifiedActions"] = 1 });
        var reusedTool2 = El(new JsonObject { ["Turn"] = 1, ["Round"] = 1, ["EmpireIndex"] = 0, ["ReceiptId"] = rid, ["ToolCallId"] = "b", ["OrderRows"] = 1, ["VerifiedActions"] = 0 });
        var ord = El(new JsonObject { ["Turn"] = 1, ["Round"] = 1, ["EmpireIndex"] = 0, ["ReceiptId"] = rid, ["ToolCallId"] = "a", ["ActionId"] = "x", ["Outcome"] = "Applied", ["PhaseKind"] = "Interactive" });
        var repReuse = ReceiptCheckPort.Reconcile(ParseEl("{}"), new[] { reusedTool1, reusedTool2 }, new[] { ord });
        ScenarioJson.Check(!repReuse.Balanced && repReuse.Discrepancies.ContainsKey("MissingOrReusedToolReceipt"),
            "reused ReceiptId across two tool calls must be rejected");

        var unmatchedOrder = El(new JsonObject { ["Turn"] = 1, ["Round"] = 1, ["EmpireIndex"] = 0, ["ReceiptId"] = new string('e', 32), ["ToolCallId"] = "z", ["ActionId"] = "y", ["Outcome"] = "Rejected", ["PhaseKind"] = "Interactive" });
        var repUnmatched = ReceiptCheckPort.Reconcile(ParseEl("{}"), new[] { El(new JsonObject { ["OrderRows"] = 0, ["VerifiedActions"] = 0 }) }, new[] { unmatchedOrder });
        ScenarioJson.Check(!repUnmatched.Balanced && repUnmatched.Discrepancies.ContainsKey("UnmatchedReceipts"),
            "order receipt with no matching tool row must trigger UnmatchedReceipts");
    }
}
