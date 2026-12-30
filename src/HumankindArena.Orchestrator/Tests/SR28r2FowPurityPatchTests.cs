using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Llm;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-28r2 F01/F03/F09/F16 verification tests (action-view resume integrity, EngineFailureFlags
/// rejection, Order 137 context logging, semantic entity compaction counts, and file hygiene).
/// </summary>
public static class SR28r2FowPurityPatchTests
{
    private const ulong BattleId = 8002UL;
    private const ulong UnitId = 8010UL;

    public static void Register(Action<string, Action> run)
    {
        run("SR28r2-F01-1: Action-view resume preserves seq/SHA integrity across all 9 replay cases and fails closed", () =>
        {
            string[] keys =
            {
                "continuous", "next_turn", "other_seat", "other_stage", "same_slot_new_frame",
                "same_slot_equal_body", "same_slot_later_round", "two_restarts", "dedup_before_restart"
            };
            foreach (string key in keys)
            {
                string parent = Path.Combine(Path.GetTempPath(), "sr28r2_f01_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(parent);
                try
                {
                    var cfg = new ArenaMatchConfig { RunName = "audit", RunsOutputDirectory = parent, RequireModelDecisions = true };
                    var rec = new MatchTelemetryRecorder(cfg);
                    string root = rec.RunDirectory;
                    void Put(int t, int e, int frame, string id, string stage = "pre_action")
                    {
                        var v = new EmpireCompleteHumanView();
                        v.Meta.Turn = t; v.Meta.EmpireIndex = e; v.Meta.GameId = "test"; v.Meta.LoadId = "l1"; v.Meta.SandboxFrame = frame;
                        rec.RecordActionView(t, e, "view_panel", "test", stage, v, id);
                    }
                    void Resume() { rec.FinalizeRun("PausedForPlayerInput", "review fixture"); rec = new MatchTelemetryRecorder(cfg, "", root); }
                    Put(100, 0, 501, "a");
                    if (key == "dedup_before_restart") Put(100, 0, 501, "dup");
                    if (key != "continuous") Resume();
                    Put(key == "next_turn" ? 101 : 100, key == "other_seat" ? 1 : 0,
                        key == "same_slot_equal_body" ? 501 : key == "same_slot_later_round" ? 901 : 502,
                        "b", key == "other_stage" ? "post_accept" : "pre_action");
                    if (key == "two_restarts") { Resume(); Put(100, 0, 507, "c"); }

                    var rows = File.ReadLines(Path.Combine(root, "action_view_index.jsonl"))
                        .Select(line => JsonSerializer.Deserialize<ActionViewIndexLine>(line)!).ToList();
                    Assert(rows.Select(r => r.Seq).Distinct().Count() == rows.Count, $"{key}: duplicate Seq detected.");
                    for (int i = 0; i < rows.Count; i++)
                    {
                        byte[] raw = File.ReadAllBytes(Path.Combine(root, rows[i].RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                        string sha = Convert.ToHexString(SHA256.HashData(raw)).ToLowerInvariant();
                        Assert(raw.Length == rows[i].Bytes && string.Equals(sha, rows[i].Sha256, StringComparison.OrdinalIgnoreCase),
                            $"{key}: row {i + 1} bytes/SHA mismatch.");
                    }
                    int paths = rows.Select(r => r.RelativePath).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                    if (key == "same_slot_equal_body") Assert(paths == 1, $"{key}: expected 1 path, got {paths}.");
                    if (key is "same_slot_new_frame" or "dedup_before_restart") Assert(paths == 2, $"{key}: expected 2 paths, got {paths}.");
                }
                finally { if (Directory.Exists(parent)) Directory.Delete(parent, recursive: true); }
            }

            AssertResumeFailsClosed("tampered_bytes", root =>
            {
                var row = JsonSerializer.Deserialize<ActionViewIndexLine>(File.ReadLines(Path.Combine(root, "action_view_index.jsonl")).First())!;
                File.WriteAllText(Path.Combine(root, row.RelativePath.Replace('/', Path.DirectorySeparatorChar)), "{}");
            });
            AssertResumeFailsClosed("missing_file", root =>
            {
                var row = JsonSerializer.Deserialize<ActionViewIndexLine>(File.ReadLines(Path.Combine(root, "action_view_index.jsonl")).First())!;
                File.Delete(Path.Combine(root, row.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
            });
            AssertResumeFailsClosed("path_traversal", root =>
            {
                string indexPath = Path.Combine(root, "action_view_index.jsonl");
                var row = JsonSerializer.Deserialize<ActionViewIndexLine>(File.ReadLines(indexPath).First())!;
                row.Seq = 2; row.RelativePath = "../escape.json";
                File.AppendAllText(indexPath, JsonSerializer.Serialize(row) + "\n");
            });
        });

        run("SR28r2-F03-1: TacticalReceipt and EndUnit closure reject non-empty EngineFailureFlags", () =>
        {
            foreach (var (name, flags, expected) in new (string, List<string>?, OrderOutcomeKind)[]
            {
                ("failure_flag", new() { "NoAttackPlayability" }, OrderOutcomeKind.PendingOrUnverified),
                ("flags_mixed", new() { "None", "InvalidPath" }, OrderOutcomeKind.PendingOrUnverified),
                ("flags_empty", new(), OrderOutcomeKind.Applied),
                ("flags_null", null, OrderOutcomeKind.Applied)
            })
            {
                var before = BuildEndUnitView(930, withBattle: true);
                var after = BuildEndUnitView(939, withBattle: false);
                var (cmd, ticket) = BuildEndUnitCall(before);
                ticket.EngineFailureFlags = flags;
                var res = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);
                Assert(res.Outcome == expected, $"F03 '{name}' expected {expected}, got {res.Outcome}: {res.Feedback}");
            }
            string receiptSrc = ReadRepo("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/TacticalReceipt.cs");
            Assert(receiptSrc.Contains("HasEngineFailureFlags(GameActionResultDto? ticket)", StringComparison.Ordinal) && receiptSrc.Contains("!HasEngineFailureFlags(ticket)", StringComparison.Ordinal), "TacticalReceipt.cs must gate TacticalTicket with !HasEngineFailureFlags(ticket).");
        });

        run("SR28r2-F09-1: ZeroRenderBattleAckShim logs Order 137 desktopSlot/contenders/isContender/syncReason", () =>
        {
            string shim = ReadRepo("src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs");
            string summary = ReadRepo("src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.BattleSummary.cs");
            Assert(shim.Contains("FormatOrder137ContextSuffix(item, battles, options)", StringComparison.Ordinal) && shim.Contains("ShimRetryBackoffMs = 3000;", StringComparison.Ordinal) && shim.Contains("ShimStuckOrderThresholdMs = 20000;", StringComparison.Ordinal), "ZeroRenderBattleAckShim.cs must append Order 137 suffix and keep MR05-AckShim-1 3000/20000.");
            Assert(summary.Contains("if (item == null || item.OrderId != BattleAckShimConstants.OrderIdResultAck) return string.Empty;", StringComparison.Ordinal) &&
                   summary.Contains("\" desktopSlot=\"", StringComparison.Ordinal) &&
                   summary.Contains("\" contenderEmpires=[\"", StringComparison.Ordinal) &&
                   summary.Contains("\" isContender=\"", StringComparison.Ordinal) &&
                   summary.Contains("\"ZeroRenderClientState17Sync\"", StringComparison.Ordinal) &&
                   summary.Contains("\"BattleAckShimState17Sync\"", StringComparison.Ordinal),
                "BattleSummary.cs must log desktopSlot, contenderEmpires, isContender, and explicit syncReason for Order 137.");
        });

        run("SR28r2-F16-1: Compaction retention reports normalized semantic entity counts alongside raw tag counts", () =>
        {
            var idle = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn1" },
                new() { Role = "assistant", Content = "ok", ToolCalls = new() { new() { Id = "c1", Name = "view_panel", ArgumentsJson = "{}" } } },
                new() { Role = "tool", ToolCallId = "c1", Name = "view_panel", Content = "army:7783 army 7783 army#7783 army=7783 city:949 city:0949 tile:000 tile:0" }
            };
            var idleRes = ToolOutputContinuationCompactor.ApplyToolOutputsOnlyWithRetention(idle);
            Assert(idleRes.Retention.PreVisibleObjectCount == 8 && idleRes.Retention.PostVisibleObjectCount == 8 &&
                   idleRes.Retention.PreSemanticEntityCount == 3 && idleRes.Retention.PostSemanticEntityCount == 3,
                $"Expected 8 raw tags / 3 semantic entities, got {idleRes.Retention}");

            var bigIds = new StringBuilder();
            for (int k = 0; k < 120; k++) bigIds.Append($"army:{1000 + k} army {1000 + k} city:0{2000 + k} ");
            var msgs = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn1" },
                new() { Role = "assistant", Content = "a0", ToolCalls = new() { new() { Id = "t0", Name = "view_panel", ArgumentsJson = "{}" } } },
                new() { Role = "tool", ToolCallId = "t0", Name = "view_panel", Content = "hdr\n" + bigIds + new string('x', 70_000) }
            };
            for (int r = 1; r <= 5; r++)
            {
                msgs.Add(new LlmChatMessage { Role = "assistant", Content = $"r{r}", ToolCalls = new() { new() { Id = $"t{r}", Name = "view_panel", ArgumentsJson = "{}" } } });
                msgs.Add(new LlmChatMessage { Role = "tool", ToolCallId = $"t{r}", Name = "view_panel", Content = $"unit:{r} ok" });
            }
            var compacted = ToolOutputContinuationCompactor.ApplyToolOutputsOnlyWithRetention(msgs);
            Assert(compacted.Metrics.CompactedEntries >= 1 &&
                   compacted.Retention.PreVisibleObjectCount > compacted.Retention.PostVisibleObjectCount &&
                   compacted.Retention.PreSemanticEntityCount > compacted.Retention.PostSemanticEntityCount &&
                   compacted.Retention.PostSemanticEntityCount < compacted.Retention.PreVisibleObjectCount,
                $"Expected semantic retention drop after compaction: {compacted.Retention}");
        });

        run("SR28r2-Hygiene-1: All 8 touched/new files satisfy pure LF, zero BOM, zero secrets, and line caps", () =>
        {
            string root = FindRepoRoot();
            string secretPrefix = "sk-" + "st-";
            foreach (var (rel, cap) in new[]
            {
                ("src/HumankindArena.Orchestrator/MatchTelemetryRecorder.cs", 955),
                ("src/HumankindArena.Orchestrator/MatchTelemetryRecorder.ActionViews.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/TacticalReceipt.cs", 600),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BattleOrderEvidence.cs", 500),
                ("src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs", 960),
                ("src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.BattleSummary.cs", 150),
                ("src/HumankindArena.Orchestrator/Llm/ToolOutputContinuationCompactor.cs", 970),
                ("src/HumankindArena.Orchestrator/Tests/SR28r2FowPurityPatchTests.cs", 250)
            })
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r') && !raw.Contains(secretPrefix, StringComparison.Ordinal), $"{rel} violated LF/secret hygiene.");
                int lines = raw.Split('\n').Length - (raw.EndsWith('\n') ? 1 : 0);
                Assert(lines <= cap, $"{rel} has {lines}L (cap {cap}L).");
            }
        });
    }

    private static void AssertResumeFailsClosed(string label, Action<string> corrupt)
    {
        string parent = Path.Combine(Path.GetTempPath(), "sr28r2_f01_neg_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(parent);
        try
        {
            var cfg = new ArenaMatchConfig { RunName = "audit", RunsOutputDirectory = parent, RequireModelDecisions = true };
            var rec = new MatchTelemetryRecorder(cfg);
            string root = rec.RunDirectory;
            var v = new EmpireCompleteHumanView();
            v.Meta.Turn = 100; v.Meta.EmpireIndex = 0; v.Meta.GameId = "test"; v.Meta.LoadId = "l1"; v.Meta.SandboxFrame = 501;
            rec.RecordActionView(100, 0, "view_panel", "test", "pre_action", v, "a");
            rec.FinalizeRun("PausedForPlayerInput", "review fixture");
            corrupt(root);
            bool threw = false;
            try { _ = new MatchTelemetryRecorder(cfg, "", root); }
            catch (InvalidDataException) { threw = true; }
            Assert(threw, $"Resume case '{label}' must throw InvalidDataException.");
        }
        finally { if (Directory.Exists(parent)) Directory.Delete(parent, recursive: true); }
    }

    private static (GameActionCommandDto Cmd, GameActionResultDto Ticket) BuildEndUnitCall(EmpireCompleteHumanView before)
    {
        var q = TacticalGuard.Select(before, BattleId, UnitId, -1, TacticalRules.EndUnit)!;
        return (
            new GameActionCommandDto { ActionId = "eu-8002", ActionType = "battle_tactical", Parameters = TacticalGuard.Bind(q, TacticalRules.EndUnit) },
            new GameActionResultDto { ActionId = "eu-8002", ActionType = "battle_tactical", Succeeded = true, OrderType = "OrderBattleEndUnitRound", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1 }
        );
    }

    private static EmpireCompleteHumanView BuildEndUnitView(int frame, bool withBattle)
    {
        var v = new EmpireCompleteHumanView { Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 148, IsAlive = true, IsReady = false, NumberOfMajorEmpires = 4, GameId = "sr28-game", LoadId = "sr28-load", BridgeVersion = ArenaRelease.Current, SandboxFrame = frame, WorldWidth = 80, WorldHeight = 40 } };
        v.Map.HexTilesIncluded = true;
        v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 2075, Column = 75, Row = 25, VisibilityState = "LiveVisible" });
        if (withBattle)
        {
            var b = new BattleCompleteState { BattleGuid = BattleId, BattleState = "ContenderRound", CurrentRound = 2, MaximumRoundCount = 6, AttackerEmpireIndex = 2, DefenderEmpireIndex = 0, EmpirePlayingIndex = 0, ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 0, BattleState = "ContenderRound", ViewerRole = "Defender", OwnGroupRole = "Defender", OwnContenderVerified = true, RequireManualBattles = true, PlayerControlEnabled = true, ForceAIControl = false, CurrentTurn = 0 }, Report = new BattleReportDto { Available = true, SimulationBattleState = "ContenderRound", RoundCount = 2 } };
            b.Report.Units.Add(new BattleReportUnitDto { BattleUnitGuid = UnitId, UnitGuid = 8006UL, ArmyGuid = 8001UL, EmpireIndex = 0, DefinitionName = "Unit_Pikeman", BattleUnitState = "Deployed", IsVisibleToViewer = true, IsDead = false, IsUndeployed = false, TileIndex = 2075, Column = 75, Row = 25, ViewerTurn = new() { IsDeployedAndIdle = true, IsTurnFinished = false, EndUnitOrderCount = 0 } });
            v.Military.ActiveBattles.Add(b);
        }
        else
            v.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto { NotificationId = 632, ViewerEmpireIndex = 0, ObservedAtTurn = 148, FirstSeenTurn = 148, IsNewThisTurn = true, DataType = "BattleAftermathNotificationData", Category = "BattleAftermath", Channel = "Warfare", Fields = new(StringComparer.Ordinal) { ["BattleGUID"] = "8002", ["VictoryType"] = "Attrition", ["WasSiege"] = "True", ["NumberOfRounds"] = "3", ["AttackerEmpireIndex"] = "2", ["DefenderEmpireIndex"] = "0", ["OwnGroupRole"] = "Defender", ["DefenderResult"] = "Defeat", ["DefenderUnits"] = "1", ["DefenderDeadUnits"] = "0" } });
        return v;
    }

    private static string ReadRepo(string rel) => File.ReadAllText(Path.Combine(FindRepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message); }
}
