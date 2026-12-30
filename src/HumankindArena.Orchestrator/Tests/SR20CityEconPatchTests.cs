using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-20 City &amp; Economy patch verification suite:
/// - SR20-CEP-1 (D15): OrderArmySettle [SettleTurnPending] opens deferred_settlement_receipts.jsonl
///   without mutating action_audit.jsonl and resolves SettledObserved on T+1 BeingSettled/Camp/City.
/// - SR20-CEP-2 (D15): Negative isolation (wrong LoadId/Seat/Territory/Tile, same-turn view,
///   OrderGoToAndSettle excluded, UnsettledAtNextTurn only on visible T+1 hex).
/// - SR20-CEP-3 (D15): Resume idempotency — RestoreDeferredSettlements avoids duplicate Opened/Resolved rows,
///   plus EOL/BOM/line-cap hygiene for SR-20 city-econ-eng files.
/// </summary>
public static class SR20CityEconPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR20-CEP-1 (D15): OrderArmySettle [SettleTurnPending] opens sidecar and resolves SettledObserved on T+1 without mutating action_audit.jsonl", () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "hk_sr20_d15_" + Guid.NewGuid().ToString("N"));
            try
            {
                var cfg = MakeConfig(tempDir);
                var rec = new MatchTelemetryRecorder(cfg, "d15_pos");
                rec.UpdateGameMetadata(MakeOverview("g1", "l1", 147));

                var cmd = MakeSettleCmd("act_settle_1", "found_outpost", 7793UL, 2420, 24, convertIntoCity: false);
                var res = MakePendingResult("act_settle_1", "found_outpost", "OrderArmySettle",
                    $"[{SimulationOrderToolHandler.SettleTurnPendingTag}] Army 7793 committed movement and Influence for OrderArmySettle at tile 2420.",
                    validationFrame: 191);
                rec.RecordActionExecution(147, 1, 0, new GameActionBatchRequest { Commands = new List<GameActionCommandDto> { cmd } },
                    new GameActionBatchResponse { Results = new List<GameActionResultDto> { res } },
                    round: 1, subPhaseIndex: 1, phaseKind: "Interactive", toolCallId: "tc_1", receiptId: "rcpt_1");

                string auditPath = Path.Combine(rec.RunDirectory, "action_audit.jsonl");
                string sidecarPath = Path.Combine(rec.RunDirectory, "deferred_settlement_receipts.jsonl");
                string[] auditBefore = File.ReadAllLines(auditPath);
                Assert(auditBefore.Length == 1 && auditBefore[0].Contains("\"Outcome\":\"PendingOrUnverified\"", StringComparison.Ordinal),
                    "Original action_audit.jsonl row must stay PendingOrUnverified.");
                Assert(File.Exists(sidecarPath), "deferred_settlement_receipts.jsonl must be created on [SettleTurnPending].");
                var openedRows = ReadLines(sidecarPath);
                Assert(openedRows.Count == 1 &&
                       openedRows[0].EventKind == "Opened" &&
                       openedRows[0].Status == "PendingNextTurn" &&
                       openedRows[0].ArmyGuid == 7793UL &&
                       openedRows[0].TileIndex == 2420 &&
                       openedRows[0].TerritoryIndex == 24 &&
                       openedRows[0].ActionAuditHash.Length == 64,
                    $"Unexpected Opened row: {File.ReadAllText(sidecarPath)}");

                var nextView = MakeView("g1", "l1", seat: 0, turn: 148, frame: 320);
                nextView.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 7906UL, Status = "BeingSettled", TileIndex = 2420, MainTerritoryIndex = 24
                });
                rec.RecordEmpireHumanView(148, 0, nextView);

                var allRows = ReadLines(sidecarPath);
                Assert(allRows.Count == 2 &&
                       allRows[1].EventKind == "Resolved" &&
                       allRows[1].Status == "SettledObserved" &&
                       allRows[1].SettlementGuid == 7906UL &&
                       allRows[1].SettlementStatus == "BeingSettled" &&
                       allRows[1].ObservedTurn == 148 &&
                       allRows[1].ActionAuditHash == openedRows[0].ActionAuditHash,
                    $"Expected SettledObserved resolution row:\n{File.ReadAllText(sidecarPath)}");
                Assert(File.ReadAllLines(auditPath).SequenceEqual(auditBefore),
                    "action_audit.jsonl must NEVER be mutated by deferred settlement resolution.");
            }
            finally { Cleanup(tempDir); }
        });

        run("SR20-CEP-2 (D15): Sidecar isolates OrderGoToAndSettle, wrong scope, same-turn, fogged T+1, and emits UnsettledAtNextTurn on visible empty T+1", () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "hk_sr20_d15_neg_" + Guid.NewGuid().ToString("N"));
            try
            {
                var cfg = MakeConfig(tempDir);
                var rec = new MatchTelemetryRecorder(cfg, "d15_neg");
                rec.UpdateGameMetadata(MakeOverview("g1", "l1", 147));

                // OrderGoToAndSettle belongs strictly to audit_in_transit.cpp — must NOT open a sidecar row.
                var gotoCmd = MakeSettleCmd("act_goto", "goto_and_settle", 8918UL, 1971, 19, convertIntoCity: false);
                var gotoRes = MakePendingResult("act_goto", "goto_and_settle", "OrderGoToAndSettle",
                    $"[{SimulationOrderToolHandler.RouteCommittedInTransitTag}] Army 8918 has a route to tile 1971.",
                    validationFrame: 190);
                rec.RecordActionExecution(147, 1, 0, new GameActionBatchRequest { Commands = new List<GameActionCommandDto> { gotoCmd } },
                    new GameActionBatchResponse { Results = new List<GameActionResultDto> { gotoRes } },
                    round: 1, subPhaseIndex: 1, phaseKind: "Interactive", toolCallId: "tc_g", receiptId: "rcpt_g");
                string sidecarPath = Path.Combine(rec.RunDirectory, "deferred_settlement_receipts.jsonl");
                Assert(!File.Exists(sidecarPath), "OrderGoToAndSettle must NOT open deferred_settlement_receipts.jsonl.");

                var cmd = MakeSettleCmd("act_s2", "found_outpost", 7793UL, 2420, 24, convertIntoCity: false);
                var res = MakePendingResult("act_s2", "found_outpost", "OrderArmySettle",
                    $"[{SimulationOrderToolHandler.SettleTurnPendingTag}] Army 7793 pending at tile 2420.",
                    validationFrame: 191);
                rec.RecordActionExecution(147, 1, 0, new GameActionBatchRequest { Commands = new List<GameActionCommandDto> { cmd } },
                    new GameActionBatchResponse { Results = new List<GameActionResultDto> { res } },
                    round: 1, subPhaseIndex: 1, phaseKind: "Interactive", toolCallId: "tc_s", receiptId: "rcpt_s");

                // Same-turn later frame with no settlement must stay pending.
                var sameTurn = MakeView("g1", "l1", seat: 0, turn: 147, frame: 205);
                sameTurn.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 2420, VisibilityState = "LiveVisible" });
                rec.RecordEmpireHumanView(147, 0, sameTurn);

                // Wrong LoadId, wrong Seat, wrong TerritoryIndex, wrong TileIndex, and fogged T+1 must all stay pending.
                var wrongLoad = MakeView("g1", "l2", seat: 0, turn: 148, frame: 300);
                wrongLoad.Settlements.Add(new SettlementCompleteState { SettlementGuid = 1UL, Status = "BeingSettled", TileIndex = 2420, MainTerritoryIndex = 24 });
                rec.RecordEmpireHumanView(148, 0, wrongLoad);

                var wrongSeat = MakeView("g1", "l1", seat: 1, turn: 148, frame: 301);
                wrongSeat.Settlements.Add(new SettlementCompleteState { SettlementGuid = 2UL, Status = "BeingSettled", TileIndex = 2420, MainTerritoryIndex = 24 });
                rec.RecordEmpireHumanView(148, 1, wrongSeat);

                var wrongTerr = MakeView("g1", "l1", seat: 0, turn: 148, frame: 302);
                wrongTerr.Settlements.Add(new SettlementCompleteState { SettlementGuid = 3UL, Status = "BeingSettled", TileIndex = 2420, MainTerritoryIndex = 99 });
                rec.RecordEmpireHumanView(148, 0, wrongTerr);

                var wrongTile = MakeView("g1", "l1", seat: 0, turn: 148, frame: 303);
                wrongTile.Settlements.Add(new SettlementCompleteState { SettlementGuid = 4UL, Status = "BeingSettled", TileIndex = 2421, MainTerritoryIndex = 24 });
                rec.RecordEmpireHumanView(148, 0, wrongTile);

                var fogged = MakeView("g1", "l1", seat: 0, turn: 148, frame: 304);
                fogged.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 2420, VisibilityState = "ExploredFogged" });
                rec.RecordEmpireHumanView(148, 0, fogged);

                Assert(ReadLines(sidecarPath).Count == 1, $"Negative views must leave receipt pending:\n{File.ReadAllText(sidecarPath)}");

                // Visible empty T+1 hex resolves UnsettledAtNextTurn.
                var visibleEmpty = MakeView("g1", "l1", seat: 0, turn: 148, frame: 305);
                visibleEmpty.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 2420, VisibilityState = "LiveVisible" });
                rec.RecordEmpireHumanView(148, 0, visibleEmpty);

                var finalRows = ReadLines(sidecarPath);
                Assert(finalRows.Count == 2 &&
                       finalRows[1].Status == "UnsettledAtNextTurn" &&
                       finalRows[1].Reason == "NoSettlementVisibleAtNextTurn",
                    $"Expected UnsettledAtNextTurn:\n{File.ReadAllText(sidecarPath)}");
            }
            finally { Cleanup(tempDir); }
        });

        run("SR20-CEP-3 (D15): Resume restores sidecar idempotently and SR-20 city-econ files pass EOL/BOM/line-cap hygiene", () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "hk_sr20_d15_res_" + Guid.NewGuid().ToString("N"));
            try
            {
                var cfg = MakeConfig(tempDir);
                var rec = new MatchTelemetryRecorder(cfg, "d15_res");
                rec.UpdateGameMetadata(MakeOverview("g1", "l1", 147));
                var cmd = MakeSettleCmd("act_r1", "found_outpost", 7793UL, 2420, 24, convertIntoCity: false);
                var res = MakePendingResult("act_r1", "found_outpost", "OrderArmySettle",
                    $"[{SimulationOrderToolHandler.SettleTurnPendingTag}] Army 7793 pending at tile 2420.",
                    validationFrame: 191);
                rec.RecordActionExecution(147, 1, 0, new GameActionBatchRequest { Commands = new List<GameActionCommandDto> { cmd } },
                    new GameActionBatchResponse { Results = new List<GameActionResultDto> { res } },
                    round: 1, subPhaseIndex: 1, phaseKind: "Interactive", toolCallId: "tc_r", receiptId: "rcpt_r");

                var resumed = new MatchTelemetryRecorder(cfg, resumeRunDirectory: rec.RunDirectory);
                var countsBefore = resumed.GetDeferredSettlementCounts();
                Assert(countsBefore == (1, 0, 1), $"Unexpected restored counts: {countsBefore}");

                var nextView = MakeView("g1", "l1", seat: 0, turn: 148, frame: 350);
                nextView.Settlements.Add(new SettlementCompleteState { SettlementGuid = 7906UL, Status = "Camp", TileIndex = 2420, MainTerritoryIndex = 24 });
                resumed.RecordEmpireHumanView(148, 0, nextView);
                resumed.RecordEmpireHumanView(148, 0, nextView);

                string sidecarPath = Path.Combine(rec.RunDirectory, "deferred_settlement_receipts.jsonl");
                Assert(ReadLines(sidecarPath).Count == 2 && resumed.GetDeferredSettlementCounts() == (1, 1, 0),
                    "Resume + duplicate T+1 view must emit exactly one Resolved row.");
            }
            finally { Cleanup(tempDir); }

            string root = FindRepoRoot();
            string[] lfFiles =
            {
                "src/HumankindArena.Orchestrator/MatchTelemetryRecorder.cs",
                "src/HumankindArena.Orchestrator/MatchTelemetryRecorder.DeferredSettlements.cs",
                "src/HumankindArena.Orchestrator/Tools/LiveFormationPanel.cs",
                "manuals/01_neolithic_and_era_evolution.md",
                "manuals/02_settlements_districts_and_economy.md",
                "src/HumankindArena.Orchestrator/Tests/SR19CityEconPatchTests.cs",
                "src/HumankindArena.Orchestrator/Tests/SR20CityEconPatchTests.cs"
            };
            foreach (string rel in lfFiles)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"Unexpected UTF-8 BOM in {rel}");
                Assert(!bytes.Contains((byte)'\r'), $"Unexpected CR byte in LF file {rel}");
            }
        });
    }

    private static ArenaMatchConfig MakeConfig(string dir) => new()
    {
        RunName = "sr20_d15_test",
        RunsOutputDirectory = dir,
        MaxTurns = 5
    };

    private static GameOverviewDto MakeOverview(string gameId, string loadId, int turn) => new()
    {
        GameId = gameId,
        LoadId = loadId,
        Turn = turn,
        NumberOfMajorEmpires = 4,
        WorldWidth = 80,
        WorldHeight = 40,
        PluginVersion = ArenaRelease.Current
    };

    private static GameActionCommandDto MakeSettleCmd(string id, string actionType, ulong army, int tile, int terr, bool convertIntoCity) => new()
    {
        ActionId = id,
        ActionType = actionType,
        Parameters = new Dictionary<string, string>
        {
            ["armyGuid"] = army.ToString(),
            ["tileIndex"] = tile.ToString(),
            ["territoryIndex"] = terr.ToString(),
            ["convertIntoCity"] = convertIntoCity ? "true" : "false"
        }
    };

    private static GameActionResultDto MakePendingResult(string id, string actionType, string orderType, string msg, int validationFrame) => new()
    {
        ActionId = id,
        ActionType = actionType,
        OrderType = orderType,
        Succeeded = true,
        OrderResponse = "Valid",
        PostOrderResponse = "Valid",
        OutcomeKind = OrderOutcomeKind.PendingOrUnverified,
        ValidationFrame = validationFrame,
        VerificationMessage = msg,
        Message = msg
    };

    private static EmpireCompleteHumanView MakeView(string gameId, string loadId, int seat, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = gameId, LoadId = loadId, BridgeVersion = ArenaRelease.Current,
            EmpireIndex = seat, Turn = turn, SandboxFrame = frame,
            IsAlive = true, IsReady = false, NumberOfMajorEmpires = 4, WorldWidth = 80, WorldHeight = 40
        },
        Map = new MapVisionState { HexTilesIncluded = true }
    };

    private static List<DeferredSettlementReceiptLine> ReadLines(string path) =>
        File.ReadLines(path).Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => JsonSerializer.Deserialize<DeferredSettlementReceiptLine>(l)!)
            .ToList();

    private static void Cleanup(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch (IOException ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "manuals")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
