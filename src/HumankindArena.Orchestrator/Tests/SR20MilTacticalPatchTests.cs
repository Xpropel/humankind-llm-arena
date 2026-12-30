using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-20 tactical patch verification suite (distinct from Wave-1 SR20MilTacticalTests):
/// - SR20-MTP-1 (D11): EngagementEvidence strict PostOrderResponse == "Valid" + ResponseMismatch tag,
///   no_tile / wrong_kind rejection on live orders, TacticalReceipt strictness, and ActionAuditLine target mirror.
/// - SR20-MTP-2 (D12): Independent [DirectEngagementPreview] and [ApproachRoutePreview] split blocks
///   across all 4 controlled cases without breaking BattleApproachFeedback.Matches or fog gates.
/// - SR20-MTP-3 (D16): Native411MatrixBuilder.IlScan.cs 221 + 5 = 226 reconciliation ({132,134,135,138,153},
///   excluding 152/154, keeping 137 in BridgeDirect / bridgeDirectCount == 221).
/// - SR20-MTP-4: Pure LF, zero BOM, line caps, C# 7.3 purity, zero forbidden patterns, PY_COUNT == 0.
/// </summary>
public static class SR20MilTacticalPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR20-MTP-1 (D11): EngagementEvidence enforces PostOrderResponse == Valid, target tile/kind, TacticalReceipt strictness, and ActionAuditLine mirror", () =>
        {
            const int me = 0, foe = 1, w = 20, tile = 5 * w + 6, actorTile = 5 * w + 5;
            const ulong actor = 1458UL, target = 1637UL, battleId = 1660UL;
            const string receipt = "0123456789abcdef0123456789abcdef";

            static EmpireCompleteHumanView MakeView(int frame, bool withBattle, int turn = 17, string loadId = "sr20-l")
            {
                var v = new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        EmpireIndex = me, Turn = turn, SandboxFrame = frame, IsAlive = true,
                        NumberOfMajorEmpires = 4, WorldWidth = w, WorldHeight = 20,
                        GameId = "sr20-g", LoadId = loadId, BridgeVersion = ArenaRelease.Current
                    },
                    Map = new MapVisionState
                    {
                        HexTilesIncluded = true,
                        ExploredHexTiles = new List<HexTileCompleteState>
                        {
                            new HexTileCompleteState { TileIndex = tile, Column = 6, Row = 5, VisibilityState = "LiveVisible", VisibleArmyGuid = withBattle ? 0UL : target }
                        }
                    },
                    Military = new MilitaryCompleteState
                    {
                        OwnArmies = new List<ArmyCompleteState>
                        {
                            new ArmyCompleteState
                            {
                                ArmyGuid = actor, OwnerEmpireIndex = me, TileIndex = actorTile, Column = 5, Row = 5,
                                Units = new List<UnitCompleteState> { new UnitCompleteState { UnitGuid = 1UL, MovementRatio = 0f } }
                            }
                        },
                        VisibleForeignArmies = withBattle ? new List<ArmyCompleteState>() : new List<ArmyCompleteState>
                        {
                            new ArmyCompleteState { ArmyGuid = target, OwnerEmpireIndex = foe, TileIndex = tile, Column = 6, Row = 5 }
                        }
                    }
                };
                if (withBattle)
                {
                    v.Military.ActiveBattles.Add(new BattleCompleteState
                    {
                        BattleGuid = battleId, BattleState = "Confirmation", IsFinished = false, IsAmbush = false,
                        AttackerEmpireIndex = me, AttackerMainArmyGuid = actor,
                        DefenderEmpireIndex = foe, DefenderMainArmyGuid = target,
                        BattleTileIndex = tile, OwnEngagementReceipt = receipt,
                        ViewerTurn = new BattleViewerTurnDto { EmpireIndex = me, OwnContenderVerified = true }
                    });
                }
                return v;
            }

            static GameActionCommandDto MakeCmd(string id = "sr20-d11") => new()
            {
                ActionId = id, ActionType = "create_battle",
                Parameters = new Dictionary<string, string>
                {
                    ["attackerArmyGuid"] = actor.ToString(),
                    ["targetGuid"] = target.ToString(),
                    ["tileIndex"] = tile.ToString()
                }
            };

            static GameActionResultDto MakeTicket(
                string? post = "Valid", string? orderResp = "Valid", int? submittedTile = tile,
                string? submittedKind = "Army", string id = "sr20-d11", bool succeeded = true, bool timeout = false) => new()
            {
                ActionId = id, ActionType = "create_battle", OrderType = "OrderCreateBattle",
                Succeeded = succeeded, IsTimeout = timeout, OrderResponse = orderResp ?? string.Empty,
                PostOrderResponse = post, SubmittedTargetTile = submittedTile,
                SubmittedTargetKind = submittedKind, EngagementReceipt = receipt
            };

            var before = MakeView(10, false);
            var after = MakeView(12, true);
            var cmd = MakeCmd();

            var ok = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, MakeTicket(), before, after);
            Assert(ok.Outcome == OrderOutcomeKind.Applied && ok.Feedback.Contains("1660", StringComparison.Ordinal),
                $"Valid engagement ticket must verify Applied: {ok}");

            // Response mismatch / invalid / null / empty PostOrderResponse must fail closed with tag.
            foreach (var bad in new[] { "Invalid", null, "" })
            {
                var r = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, MakeTicket(post: bad), before, after);
                Assert(r.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                       r.Feedback.Contains("[EvidenceAnomaly:ResponseMismatch]", StringComparison.Ordinal),
                    $"PostOrderResponse='{bad}' must fail closed with ResponseMismatch: {r}");
            }
            var orderInv = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, MakeTicket(orderResp: "Invalid"), before, after);
            Assert(orderInv.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   orderInv.Feedback.Contains("[EvidenceAnomaly:ResponseMismatch]", StringComparison.Ordinal),
                $"OrderResponse='Invalid' with Succeeded=true must fail closed with ResponseMismatch: {orderInv}");

            // Target identity / frame / turn / load / timeout / requestId / non-success rejections.
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, MakeTicket(submittedTile: null), before, after).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "no_tile must fail closed.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, MakeTicket(submittedTile: tile + 1), before, after).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "wrong_tile must fail closed.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, MakeTicket(submittedKind: "District"), before, after).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "wrong_kind (District on Army foe) must fail closed.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, MakeTicket(submittedKind: null), before, after).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "null SubmittedTargetKind on Army foe must fail closed.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, MakeTicket(timeout: true), before, after).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "timeout must fail closed.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, MakeTicket(succeeded: false), before, after).Outcome == OrderOutcomeKind.Failed,
                "no_success must fail.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, MakeTicket(id: "wrong-id"), before, after).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "wrong_request_id must fail closed.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, MakeTicket(), before, MakeView(10, true)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "same_frame must fail closed.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, MakeTicket(), before, MakeView(12, true, turn: 18)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "next_turn must fail closed.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, MakeTicket(), before, MakeView(12, true, loadId: "other-load")).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "wrong_load must fail closed.");

            // ActionAuditLine JSON round-trip carries SubmittedTargetTile & SubmittedTargetKind, omits when null.
            var auditWithTarget = new ActionAuditLine
            {
                ActionId = "sr20-a1", ActionType = "create_battle", OrderType = "OrderCreateBattle",
                SubmittedTargetTile = tile, SubmittedTargetKind = "Army"
            };
            string jsonWith = JsonSerializer.Serialize(auditWithTarget);
            var back = JsonSerializer.Deserialize<ActionAuditLine>(jsonWith)!;
            Assert(back.SubmittedTargetTile == tile && back.SubmittedTargetKind == "Army",
                "ActionAuditLine must preserve SubmittedTargetTile and SubmittedTargetKind.");
            string jsonNull = JsonSerializer.Serialize(new ActionAuditLine { ActionId = "sr20-a2" });
            Assert(!jsonNull.Contains("SubmittedTargetTile", StringComparison.Ordinal) &&
                   !jsonNull.Contains("SubmittedTargetKind", StringComparison.Ordinal),
                "ActionAuditLine must omit null SubmittedTargetTile/SubmittedTargetKind.");

            // TacticalReceipt source pin: strict OrderResponse == "Valid" && PostOrderResponse == "Valid".
            string root = FindRepoRoot();
            string tacSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "TacticalReceipt.cs"));
            Assert(!tacSrc.Contains("PostOrderResponse is (null or \"\" or \"Valid\")", StringComparison.Ordinal) &&
                   !tacSrc.Contains("PostOrderResponse is not (null or \"\" or \"Valid\")", StringComparison.Ordinal),
                "TacticalReceipt.cs must require strict PostOrderResponse == \"Valid\".");
        });

        run("SR20-MTP-2 (D12): battle_preview splits [DirectEngagementPreview] and [ApproachRoutePreview] across all 4 controlled cases", () =>
        {
            static BattlePreviewRequestDto MakeReq(int maxTurns, bool? acceptHostile) => new()
            {
                ExpectedGameId = "g", ExpectedLoadId = "l", ExpectedTurn = 5,
                ArmyGuid = 10UL, TargetArmyGuid = 20UL,
                Approach = new RouteOptions { MaxTurns = maxTurns, AcceptHostileAtDestination = acceptHostile }
            };

            static BattlePreviewDto MakeApproachFail(int maxTurns, bool acceptHostile) => new()
            {
                ViewerEmpireIndex = 0, AttackerEmpireIndex = 0, AttackerArmyGuid = 10UL, AttackerTileIndex = 1,
                DefenderEmpireIndex = 1, DefenderKind = "Army", DefenderGuid = 20UL,
                BattleTileIndex = 2, BattleColumn = 2, BattleRow = 0,
                GameId = "g", LoadId = "l", Turn = 5,
                Succeeded = false, IsValid = false, EngineValid = null, IsFinished = null,
                RequestStatus = "Completed", PathResultStatus = "Fail",
                ApproachStatus = FieldApproachStatus.NoPath, UnavailableReason = "ApproachFail",
                EffectiveApproach = new RouteOptions { MaxTurns = maxTurns, AcceptHostileAtDestination = acceptHostile },
                DirectPreviewStatus = "Confirmed", DirectEngineValid = true, DirectIsFinished = false,
                DirectPreviewMessage = "Direct RequestBattlePreview succeeded at the current position. No order sent.",
                ApproachPreviewStatus = "Fail", ApproachFailureReason = "ApproachFail",
                ApproachFailureMessage = $"Approach path failed with native PathResultStatus=Fail (maxTurns={maxTurns}, acceptHostileAtDestination={acceptHostile})."
            };

            // (a) Same-frame direct OK + approach Fail: BattleApproachFeedback.Matches stays true and both blocks render.
            var reqA = MakeReq(2, false);
            var dtoA = MakeApproachFail(2, false);
            Assert(BattleApproachFeedback.Matches(0, reqA, dtoA),
                "Split D12 DTO must remain 100% compatible with BattleApproachFeedback.Matches.");
            string splitA = InspectionAndMetaToolHandler.FormatSplitPreviewBlocks(reqA, dtoA);
            Assert(splitA.Contains("[DirectEngagementPreview] Status=Confirmed DirectEngineValid=True DirectIsFinished=False", StringComparison.Ordinal) &&
                   splitA.Contains("[ApproachRoutePreview] Status=Fail maxTurns=2", StringComparison.Ordinal) &&
                   splitA.Contains("EntireRouteVisible preserved; no fog path revealed", StringComparison.Ordinal) &&
                   !splitA.Contains("IsValid=", StringComparison.Ordinal),
                $"Unexpected split output for case (a):\n{splitA}");

            // (b) Different route params keep distinct EffectiveApproach and [ApproachRoutePreview] readings.
            var reqB1 = MakeReq(1, false);
            var dtoB1 = MakeApproachFail(1, false);
            var reqB4 = MakeReq(4, true);
            var dtoB4 = MakeApproachFail(4, true);
            string splitB1 = InspectionAndMetaToolHandler.FormatSplitPreviewBlocks(reqB1, dtoB1);
            string splitB4 = InspectionAndMetaToolHandler.FormatSplitPreviewBlocks(reqB4, dtoB4);
            Assert(BattleApproachFeedback.Matches(0, reqB1, dtoB1) && BattleApproachFeedback.Matches(0, reqB4, dtoB4) &&
                   splitB1.Contains("maxTurns=1", StringComparison.Ordinal) && splitB1.Contains("acceptHostileAtDestination=False", StringComparison.Ordinal) &&
                   splitB4.Contains("maxTurns=4", StringComparison.Ordinal) && splitB4.Contains("acceptHostileAtDestination=True", StringComparison.Ordinal),
                "Case (b) must preserve separate route parameters per block.");

            // (c) Invisible / fogged target withholds both previews with zero fog path or verdict leak.
            var dtoC = new BattlePreviewDto
            {
                Succeeded = false, IsValid = false, UnavailableReason = "NotVisible",
                DirectPreviewStatus = "NotVisible", ApproachPreviewStatus = "NotVisible",
                DirectEngineValid = null, DirectIsFinished = null
            };
            string splitC = InspectionAndMetaToolHandler.FormatSplitPreviewBlocks(MakeReq(2, true), dtoC);
            Assert(splitC.Contains("[DirectEngagementPreview] Status=NotVisible", StringComparison.Ordinal) &&
                   splitC.Contains("[ApproachRoutePreview] Status=NotVisible", StringComparison.Ordinal) &&
                   !splitC.Contains("PathResultStatus=", StringComparison.Ordinal) &&
                   !splitC.Contains("DirectEngineValid=", StringComparison.Ordinal),
                $"Case (c) fogged target must withhold both blocks cleanly:\n{splitC}");

            // (d) Stale / expired target returns Stale in both blocks without target swap.
            var dtoD = new BattlePreviewDto
            {
                Succeeded = false, IsValid = false, UnavailableReason = "Stale",
                DirectPreviewStatus = "Stale", ApproachPreviewStatus = "Stale"
            };
            string splitD = InspectionAndMetaToolHandler.FormatSplitPreviewBlocks(MakeReq(2, true), dtoD);
            Assert(splitD.Contains("[DirectEngagementPreview] Status=Stale", StringComparison.Ordinal) &&
                   splitD.Contains("[ApproachRoutePreview] Status=Stale", StringComparison.Ordinal) &&
                   !splitD.Contains("DirectEngineValid=", StringComparison.Ordinal),
                $"Case (d) stale target must report Stale in both blocks:\n{splitD}");

            // Legacy DTO without split fields renders empty string (zero diff on Approach11).
            Assert(InspectionAndMetaToolHandler.FormatSplitPreviewBlocks(reqA, new BattlePreviewDto { UnavailableReason = "ApproachFail" }).Length == 0,
                "Legacy DTO without split status fields must render no split blocks.");
        });

        run("SR20-MTP-3 (D16): Native411MatrixBuilder.IlScan reconciles 221 + 5 = 226 with exact {132,134,135,138,153}", () =>
        {
            string root = FindRepoRoot();
            using var jsonDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "docs", "RouteProofMatrix-411.json")));
            Assert(jsonDoc.RootElement.GetProperty("bridgeDirectCount").GetInt32() == 221,
                "MR04-Gamma-1 bridgeDirectCount must stay 221.");

            string ilScanSrc = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "Native411MatrixBuilder.IlScan.cs"));
            string[] expectedEntries =
            {
                "[132] = \"OrderBattleEndUnstack\"",
                "[134] = \"OrderBattleUnstackAcknowledge\"",
                "[135] = \"OrderBattleDeploymentAcknowledge\"",
                "[138] = \"OrderBattleRoundAcknowledge\"",
                "[153] = \"OrderBattleUnitActionClientAcknowledge\""
            };
            foreach (string entry in expectedEntries)
                Assert(ilScanSrc.Contains(entry, StringComparison.Ordinal), $"Missing internal sync entry: {entry}");
            Assert(!ilScanSrc.Contains("[152] =", StringComparison.Ordinal) &&
                   !ilScanSrc.Contains("[154] =", StringComparison.Ordinal) &&
                   !ilScanSrc.Contains("[137] =", StringComparison.Ordinal) &&
                   ilScanSrc.Contains("offline-static-source", StringComparison.Ordinal) &&
                   ilScanSrc.Contains("cecil-il-dll-scan", StringComparison.Ordinal),
                "IlScan must exclude 152/154/137 from InternalSyncOnlyOrderIds and distinguish offline-static-source from cecil-il-dll-scan.");

            string shimSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "ZeroRenderBattleAckShim.cs"));
            foreach (string ctor in new[]
            {
                "new OrderBattleEndUnstack(",
                "new OrderBattleUnstackAcknowledge(",
                "new OrderBattleDeploymentAcknowledge(",
                "new OrderBattleResultAcknowledge(",
                "new OrderBattleRoundAcknowledge(",
                "new OrderBattleUnitActionClientAcknowledge"
            })
                Assert(shimSrc.Contains(ctor, StringComparison.Ordinal), $"ZeroRenderBattleAckShim.cs missing expected ctor {ctor}");
            Assert(!shimSrc.Contains("new OrderBattleUnitActionAcknowledge", StringComparison.Ordinal) &&
                   !shimSrc.Contains("new OrderBattleUnitActionServerAcknowledge", StringComparison.Ordinal),
                "ZeroRenderBattleAckShim.cs must never construct 152 or 154.");
        });

        run("SR20-MTP-4: SR-20 tactical patch files satisfy pure LF, zero BOM, line caps, C# 7.3 purity, zero forbidden fallbacks, and PY_COUNT == 0", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, bool Cs73)[] files =
            {
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/EngagementEvidence.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/TacticalReceipt.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/MatchTelemetryRecorder.cs", 1000, false),
                ("src/HumankindArena.Contracts/BattlePreviewModels.cs", 1000, true),
                ("src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs", 880, true),
                ("src/HumankindLLMBridge/Orders/BattlePreviewOrders.ApproachSplit.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.BattlePreview.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/BattlePreviewToolDefs.cs", 1000, false),
                ("tools/PlayerDataAudit/Native411MatrixBuilder.cs", 980, false),
                ("tools/PlayerDataAudit/Native411MatrixBuilder.IlScan.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tests/SR20MilTacticalPatchTests.cs", 1000, false)
            };
            foreach (var (rel, cap, cs73) in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"UTF-8 BOM detected in {rel}");
                string text = System.Text.Encoding.UTF8.GetString(bytes);
                Assert(!text.Contains('\r'), $"CR detected in {rel}");
                int lines = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
                Assert(lines <= cap, $"{rel} has {lines}L > cap {cap}L");
                if (cs73)
                {
                    string code = Regex.Replace(text, @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""", "", RegexOptions.Singleline);
                    Assert(!code.Contains("is not ", StringComparison.Ordinal) &&
                           !Regex.IsMatch(code, @"\bnew\s*\(\s*\)"),
                        $"C# 7.3 syntax violation in {rel}");
                }
            }
            string splitSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "BattlePreviewOrders.ApproachSplit.cs"));
            Assert(!splitSrc.Contains("?? 0", StringComparison.Ordinal) &&
                   !splitSrc.Contains("catch { }", StringComparison.Ordinal) &&
                   !splitSrc.Contains("catch {}", StringComparison.Ordinal) &&
                   splitSrc.Contains("FieldIdentity.Visible(before, target.TileIndex)", StringComparison.Ordinal) &&
                   splitSrc.Contains("CurrentDirect()", StringComparison.Ordinal),
                "BattlePreviewOrders.ApproachSplit.cs must enforce visibility + CurrentDirect with zero forbidden fallbacks.");
            int pyCount = Directory.EnumerateFiles(root, "*.py", SearchOption.AllDirectories)
                .Count(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                            !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
            Assert(pyCount == 0, $"Expected PY_COUNT == 0, found {pyCount}.");
        });

        run("SR20-MTP-5 (SR20-C FB#1): PathFailureDetail hints acceptHostileAtDestination=true on omitted goto_and_create_battle path failures", () =>
        {
            var cmd = new GameActionCommandDto
            {
                ActionId = "atk-1", ActionType = "goto_and_create_battle",
                Parameters = new Dictionary<string, string> { ["attackerArmyGuid"] = "100", ["maxTurns"] = "3", ["tileIndex"] = "42" }
            };
            var failRes = new GameActionResultDto
            {
                ActionId = "atk-1", ActionType = "goto_and_create_battle", Succeeded = false, IsTimeout = false,
                OutcomeKind = OrderOutcomeKind.Failed, OrderResponse = "PlayerPathUnavailable", PathResultStatus = "Fail"
            };
            string detailFail = SimulationOrderToolHandler.PathFailureDetail(cmd, failRes);
            Assert(detailFail.Contains("acceptHostileAtDestination=true", StringComparison.Ordinal) &&
                   detailFail.Contains("attack(mode=\"move\")", StringComparison.Ordinal) &&
                   detailFail.Contains("range:100:3", StringComparison.Ordinal),
                $"Expected acceptHostileAtDestination hint on Fail goto_and_create_battle: {detailFail}");

            var nullRes = new GameActionResultDto
            {
                ActionId = "atk-1", ActionType = "goto_and_create_battle", Succeeded = false, IsTimeout = false,
                OutcomeKind = OrderOutcomeKind.Failed, OrderResponse = "PlayerPathUnavailable", PathResultStatus = null
            };
            string detailNull = SimulationOrderToolHandler.PathFailureDetail(cmd, nullRes);
            Assert(detailNull.Contains("acceptHostileAtDestination=true", StringComparison.Ordinal) &&
                   detailNull.Contains("No automatic retry", StringComparison.Ordinal),
                $"Expected acceptHostileAtDestination hint on null-status PlayerPathUnavailable: {detailNull}");

            cmd.Parameters["acceptHostileAtDestination"] = "true";
            string detailExplicit = SimulationOrderToolHandler.PathFailureDetail(cmd, failRes);
            Assert(!detailExplicit.Contains("Omitting acceptHostileAtDestination", StringComparison.Ordinal),
                $"Explicit acceptHostileAtDestination must not claim omission: {detailExplicit}");
        });

        run("SR20-MTP-6 (SR20-C FB#3): BattleTurnPanel labels no-order-required and LiveVisible linked armies without inventing roles or leaking fog", () =>
        {
            const int me = 3, w = 20, tile = 5 * w + 6, slot = 0;
            const ulong bid = 7826UL, visArmy = 4100UL, fogArmy = 4200UL, stealthArmy = 4300UL;
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = me, Turn = 147, SandboxFrame = 100, IsAlive = true,
                    NumberOfMajorEmpires = 4, WorldWidth = w, WorldHeight = 20,
                    GameId = "sr20c-g", LoadId = "sr20c-l", BridgeVersion = ArenaRelease.Current
                },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new HexTileCompleteState { TileIndex = tile, Column = 6, Row = 5, VisibilityState = "LiveVisible" },
                        new HexTileCompleteState { TileIndex = tile + 1, Column = 7, Row = 5, VisibilityState = "ExploredFogged" }
                    }
                },
                Military = new MilitaryCompleteState
                {
                    ActiveBattles = new List<BattleCompleteState>
                    {
                        new BattleCompleteState
                        {
                            BattleGuid = bid, BattleState = "ContenderRound", ViewerBattleSlot = slot,
                            BattleTileIndex = tile, BattleColumn = 6, BattleRow = 5,
                            AttackerEmpireIndex = -1, DefenderEmpireIndex = -1, EmpirePlayingIndex = -1,
                            ArenaSize = -1, BattleUnits = new List<BattleUnitDto>(),
                            ViewerTurn = new BattleViewerTurnDto
                            {
                                EmpireIndex = me, BattleState = "ContenderRound",
                                ViewerRole = TacticalGuard.ViewerRoleAllyReinforcementCandidate,
                                OwnContenderVerified = false, OwnGroupRole = "Attacker",
                                PlayerControlEnabled = false, CurrentTurn = -1
                            }
                        }
                    },
                    VisibleForeignArmies = new List<ArmyCompleteState>
                    {
                        new ArmyCompleteState { ArmyGuid = visArmy, OwnerEmpireIndex = 1, TileIndex = tile, Column = 6, Row = 5, ViewerBattleSlot = slot, IsInvisible = false },
                        new ArmyCompleteState { ArmyGuid = fogArmy, OwnerEmpireIndex = 2, TileIndex = tile + 1, Column = 7, Row = 5, ViewerBattleSlot = slot, IsInvisible = false },
                        new ArmyCompleteState { ArmyGuid = stealthArmy, OwnerEmpireIndex = 2, TileIndex = tile, Column = 6, Row = 5, ViewerBattleSlot = slot, IsInvisible = true }
                    }
                }
            };
            string panel = HumankindArena.CliHost.EnginePanelInspector.InspectPanel(view, "military", $"battle:{bid}");
            Assert(panel.Contains("no order required", StringComparison.OrdinalIgnoreCase) &&
                   panel.Contains("side=Attacker", StringComparison.Ordinal) &&
                   panel.Contains($"E1 armyId={visArmy}", StringComparison.Ordinal) &&
                   panel.Contains("roles withheld by FoW", StringComparison.Ordinal) &&
                   !panel.Contains(fogArmy.ToString(), StringComparison.Ordinal) &&
                   !panel.Contains(stealthArmy.ToString(), StringComparison.Ordinal),
                $"Unexpected ally reinforcement panel:\n{panel}");
            string hint = HumankindArena.CliHost.EnginePanelInspector.FormatBattleCommandRoutingHint(view.Military.ActiveBattles[0], view);
            Assert(hint.Contains("no order required", StringComparison.OrdinalIgnoreCase),
                $"Routing hint must state no order required:\n{hint}");
        });
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "docs")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
