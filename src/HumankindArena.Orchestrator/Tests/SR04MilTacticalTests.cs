using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-04 Military &amp; Tactical Combat Stage-1 closure tests:
/// - R02: Strict instant-resolve correlation, contradiction overrides receipt, token reuse poisoning, queued approach wording.
/// - R03: Partial move_army separates movement progress from interruption cause (zero blame on unrelated battles/generic locks).
/// - R13: BattleTurnPanel &amp; BattleOrderEvidence Confirmation guidance strictly from per-battle confirmed bit and legal actions.
/// - SR03-P2-1: ZeroRenderBattleAckShim stepped Order 153 retry backoff while keeping &lt;= 960L and MR05/MR07/MR11/MR12 pins.
/// </summary>
public static class SR04MilTacticalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR04-1 (R02): EngagementEvidence rejects contradictory site/defender/ambush receipts and poisons reused tokens", () =>
        {
            const int me = 0, defender = 2, turn = 205, col = 10, row = 4, w = 40;
            const int tile = row * w + col;
            const int wrongTile = row * w + (col + 5);
            const ulong actorGuid = 37901UL, targetGuid = 44200UL, battleGuid = 58101UL;
            string token = Guid.NewGuid().ToString("N");

            EmpireCompleteHumanView MakeView(int frame, bool withAftermath, string? receipt = null, string wasAmbush = "False",
                string? extraDefArmy = null, string? extraPos = null, bool withBannerAtTile = false, int bannerTile = tile,
                bool bannerSiege = false, bool wasSiege = false)
            {
                var v = BuildBaseView(me, turn, frame, w, 20);
                v.Map.HexTilesIncluded = true;
                v.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 7, OwnerEmpireIndex = defender, SettlementGuid = 900UL });
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState
                {
                    TileIndex = tile, Column = col, Row = row, TerritoryIndex = 7,
                    VisibilityState = "LiveVisible", VisibleArmyGuid = targetGuid, DistrictName = "Extension_CityCenter"
                });
                v.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = actorGuid, OwnerEmpireIndex = me, TileIndex = tile - 1, Column = col - 1, Row = row,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL, MovementRatio = 0f, MovementRatioExact = 0m } }
                });
                v.Military.VisibleForeignArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = targetGuid, OwnerEmpireIndex = defender, TileIndex = tile, Column = col, Row = row
                });
                if (withAftermath)
                {
                    var fields = new Dictionary<string, string>
                    {
                        ["BattleGUID"] = battleGuid.ToString(),
                        ["VictoryType"] = "Extermination",
                        ["WasSiege"] = wasSiege ? "True" : "False",
                        ["WasAmbush"] = wasAmbush,
                        ["NumberOfRounds"] = "3",
                        ["AttackerEmpireIndex"] = me.ToString(),
                        ["DefenderEmpireIndex"] = defender.ToString(),
                        ["OwnGroupRole"] = "Attacker",
                        ["AttackerResult"] = "Victory",
                        ["AttackerUnits"] = "4",
                        ["AttackerDeadUnits"] = "1"
                    };
                    if (extraDefArmy != null) fields["DefenderMainArmyGUID"] = extraDefArmy;
                    if (extraPos != null) fields["BattlePosition"] = extraPos;
                    v.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
                    {
                        NotificationId = 901, Turn = turn, ObservedAtTurn = turn, FirstSeenTurn = turn,
                        IsNewThisTurn = true, ViewerEmpireIndex = me, EngagementReceipt = receipt,
                        Category = "BattleAftermath", DataType = "BattleAftermathNotificationData",
                        Fields = fields
                    });
                    if (withBannerAtTile)
                    {
                        v.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
                        {
                            NotificationId = 902, Turn = turn, ObservedAtTurn = turn, FirstSeenTurn = turn,
                            IsNewThisTurn = true, ViewerEmpireIndex = me,
                            Category = "BattleWon", DataType = "BattleWonNotificationData",
                            Fields = new Dictionary<string, string>
                            {
                                ["OtherEmpireIndex"] = defender.ToString(),
                                ["BattlePosition"] = $"({bannerTile % w},{bannerTile / w}#{bannerTile})",
                                ["IsSiege"] = bannerSiege ? "True" : "False",
                                ["IsAmbush"] = "False"
                            }
                        });
                    }
                    v.EventsAndNotifications.NotificationCount = v.EventsAndNotifications.RecentNotifications.Count;
                }
                return v;
            }

            var cmd = new GameActionCommandDto
            {
                ActionType = "create_battle",
                Parameters = new Dictionary<string, string>
                {
                    ["attackerArmyGuid"] = actorGuid.ToString(),
                    ["targetGuid"] = targetGuid.ToString(),
                    ["targetTileIndex"] = tile.ToString()
                }
            };
            var ticket = new GameActionResultDto
            {
                Succeeded = true, IsTimeout = false, OrderType = "OrderCreateBattle", OrderResponse = "Valid", PostOrderResponse = "Valid",
                SubmittedTargetKind = "Army", SubmittedTargetTile = tile, EngagementReceipt = token
            };

            var before = MakeView(100, withAftermath: false);
            var afterOk = MakeView(102, withAftermath: true, receipt: token, withBannerAtTile: true, bannerTile: tile);
            var okRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ticket, before, afterOk);
            Assert(okRes.Outcome == OrderOutcomeKind.Applied && okRes.Feedback.Contains("58101", StringComparison.Ordinal),
                $"Matching site & receipt must verify Applied: {okRes.Outcome} | {okRes.Feedback}");

            // Contradicting BattleWon banner site overrides local EngagementReceipt -> PendingOrUnverified.
            var afterWrongSite = MakeView(102, withAftermath: true, receipt: token, withBannerAtTile: true, bannerTile: wrongTile);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ticket, before, afterWrongSite).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "WrongSite BattleWon banner must override EngagementReceipt and stay PendingOrUnverified.");

            // Contradicting DefenderMainArmyGUID overrides local EngagementReceipt -> PendingOrUnverified.
            var afterWrongDef = MakeView(102, withAftermath: true, receipt: token, extraDefArmy: "99999");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ticket, before, afterWrongDef).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "WrongDefenderArmy must override EngagementReceipt and stay PendingOrUnverified.");

            // WasAmbush=True rejects army receipt.
            var afterAmbush = MakeView(102, withAftermath: true, receipt: token, wasAmbush: "True");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ticket, before, afterAmbush).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "WasAmbush=True must reject army EngagementReceipt.");

            // Active battle still carrying the same receipt prevents premature closed-result claim.
            var afterStillOpen = MakeView(102, withAftermath: true, receipt: token);
            afterStillOpen.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = battleGuid, AttackerEmpireIndex = me, DefenderEmpireIndex = defender,
                OwnEngagementReceipt = token, IsFinished = false
            });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ticket, before, afterStillOpen).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Open battle carrying same EngagementReceipt must fail closed.");

            // District ClosedDistrictResult rejects contradicting BattlePosition on raw notification.
            var distBefore = MakeView(100, withAftermath: false);
            distBefore.Military.VisibleForeignArmies.Clear();
            distBefore.Map.ExploredHexTiles[0].VisibleArmyGuid = 0UL;
            var distAfter = MakeView(102, withAftermath: true, receipt: token, wasSiege: true,
                extraPos: $"({wrongTile % w},{wrongTile / w}#{wrongTile})");
            distAfter.Military.VisibleForeignArmies.Clear();
            var distCmd = new GameActionCommandDto
            {
                ActionType = "create_battle",
                Parameters = new Dictionary<string, string>
                {
                    ["attackerArmyGuid"] = actorGuid.ToString(), ["targetGuid"] = "900", ["targetTileIndex"] = tile.ToString()
                }
            };
            var distTicket = new GameActionResultDto
            {
                Succeeded = true, IsTimeout = false, OrderType = "OrderCreateBattle", OrderResponse = "Valid", PostOrderResponse = "Valid",
                SubmittedTargetKind = "MainBorough", SubmittedTargetTile = tile, SubmittedVisibleSettlement = 900UL,
                EngagementReceipt = token
            };
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, distCmd, distTicket, distBefore, distAfter).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Contradicting BattlePosition on MainBorough aftermath must fail closed.");

            // Queued GoToAndCreateBattle explicitly states combat is unverified.
            var gotoCmd = new GameActionCommandDto
            {
                ActionType = "goto_and_create_battle",
                Parameters = new Dictionary<string, string>
                {
                    ["attackerArmyGuid"] = actorGuid.ToString(), ["targetGuid"] = targetGuid.ToString(), ["targetTileIndex"] = tile.ToString()
                }
            };
            var gotoTicket = new GameActionResultDto
            {
                Succeeded = true, IsTimeout = false, OrderType = "OrderGoToAndCreateBattle", OrderResponse = "Valid", PostOrderResponse = "Valid",
                SubmittedTargetKind = "Army", SubmittedTargetTile = tile
            };
            var gotoAfter = MakeView(101, withAftermath: false);
            gotoAfter.Military.OwnArmies[0].GoToDestinationTileIndex = tile;
            var gotoRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, gotoCmd, gotoTicket, before, gotoAfter);
            Assert(gotoRes.Outcome == OrderOutcomeKind.Applied &&
                   gotoRes.Feedback.Contains("Approach queued", StringComparison.Ordinal) &&
                   gotoRes.Feedback.Contains("Combat has not been verified", StringComparison.Ordinal),
                $"Queued approach must never claim combat started: {gotoRes.Outcome} | {gotoRes.Feedback}");

            // Source pin: EngagementReceipts permanently poisons a token reused across two distinct BattleGUIDs.
            string receiptsSrc = ReadRepo(FindRepoRoot(), "src/HumankindLLMBridge/Orders/EngagementReceipts.cs");
            Assert(receiptsSrc.Contains("BoundNotificationBattle", StringComparison.Ordinal) &&
                   receiptsSrc.Contains("TryBindTokenToBattle(", StringComparison.Ordinal) &&
                   receiptsSrc.Contains("DistrictSubmittedActors", StringComparison.Ordinal),
                "EngagementReceipts.cs must bind tokens to a single BattleGUID and poison cross-mode actor reuse.");
        });

        run("SR04-2 (R03): StateDiffVerifier separates partial move progress from interruption cause", () =>
        {
            const int me = 1, w = 20;
            EmpireCompleteHumanView MoveView(int frame, int tile, float mp, bool lockBattle = false, bool genericLock = false)
            {
                var v = BuildBaseView(me, 100, frame, w, 10);
                v.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 33UL, OwnerEmpireIndex = me, TileIndex = tile, Column = tile % w, Row = tile / w,
                    IsLocked = genericLock, GoToDestinationTileIndex = -1,
                    OwnCondition = new OwnArmyConditionDto { IsLockedByBattle = lockBattle },
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL, MovementRatio = mp, MovementRatioExact = (decimal)mp } }
                });
                return v;
            }
            var cmd = new GameActionCommandDto
            {
                ActionId = "sr04-mv",
                ActionType = "move_army",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "33", ["tileIndex"] = "3", ["maxTurns"] = "1" }
            };
            var ok = new GameActionResultDto
            {
                ActionId = "sr04-mv", ActionType = "move_army", Succeeded = true, IsTimeout = false,
                OrderType = "OrderGoTo", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
            };
            var before = MoveView(100, 0, 1.0f);

            // Unrelated third-party battle does NOT blame battle/ambush.
            var thirdParty = MoveView(101, 1, 1.0f);
            thirdParty.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 2234UL, AttackerEmpireIndex = 2, DefenderEmpireIndex = 3, BattleTileIndex = 12
            });
            var tpRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ok, before, thirdParty);
            Assert(tpRes.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   !tpRes.Feedback.Contains("battle/ambush", StringComparison.Ordinal),
                $"Unrelated third-party battle must not claim combat interruption: {tpRes.Outcome} | {tpRes.Feedback}");

            // Another own army's battle at another tile does NOT blame battle/ambush.
            var ownOther = MoveView(101, 1, 1.0f);
            ownOther.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 2235UL, AttackerEmpireIndex = me, AttackerMainArmyGuid = 777UL,
                DefenderEmpireIndex = 3, BattleTileIndex = 15
            });
            var ooRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ok, before, ownOther);
            Assert(ooRes.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   !ooRes.Feedback.Contains("battle/ambush", StringComparison.Ordinal),
                $"Other own army's battle must not claim combat interruption: {ooRes.Outcome} | {ooRes.Feedback}");

            // Direct own army battle match reports joined new active battle.
            var ownJoin = MoveView(101, 2, 1.0f);
            ownJoin.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 2236UL, AttackerEmpireIndex = me, AttackerMainArmyGuid = 33UL,
                DefenderEmpireIndex = 3, BattleTileIndex = 2
            });
            var joinRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ok, before, ownJoin);
            Assert(joinRes.Outcome == OrderOutcomeKind.Applied &&
                   joinRes.Feedback.Contains("this army joined a new active battle", StringComparison.Ordinal),
                $"Direct own battle must report joined new active battle: {joinRes.Outcome} | {joinRes.Feedback}");

            // IsLockedByBattle without matched battle row separates progress from unconfirmed specific battle.
            var bLock = MoveView(101, 1, 1.0f, lockBattle: true);
            var bLockRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ok, before, bLock);
            Assert(bLockRes.Outcome == OrderOutcomeKind.Applied &&
                   bLockRes.Feedback.Contains("specific battle unconfirmed", StringComparison.Ordinal) &&
                   !bLockRes.Feedback.Contains("battle/ambush", StringComparison.Ordinal),
                $"IsLockedByBattle alone must keep specific battle unconfirmed: {bLockRes.Outcome} | {bLockRes.Feedback}");

            // Generic IsLocked alone stays PendingOrUnverified (SR-20 SF-04) and does NOT blame battle/ambush.
            var gLock = MoveView(101, 1, 1.0f, genericLock: true);
            var gLockRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ok, before, gLock);
            Assert(gLockRes.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   gLockRes.Feedback.Contains("IsLocked=True; interruption cause unconfirmed", StringComparison.Ordinal) &&
                   !gLockRes.Feedback.Contains("battle/ambush", StringComparison.Ordinal),
                $"Generic IsLocked alone must stay PendingOrUnverified without blaming battle/ambush: {gLockRes.Outcome} | {gLockRes.Feedback}");

            // Lower MP alone separates movement progress from unconfirmed cause.
            var lessMp = MoveView(101, 1, 0.5f);
            var mpRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ok, before, lessMp);
            Assert(mpRes.Outcome == OrderOutcomeKind.Applied &&
                   mpRes.Feedback.Contains("movement spent; interruption cause unconfirmed", StringComparison.Ordinal) &&
                   !mpRes.Feedback.Contains("ZoC/obstacle/ambush/battle", StringComparison.Ordinal),
                $"Less MP alone must keep interruption cause unconfirmed: {mpRes.Outcome} | {mpRes.Feedback}");
        });

        run("SR04-3 (R13): BattleTurnPanel and BattleOrderEvidence derive Confirmation guidance from per-battle legality", () =>
        {
            BattleCompleteState MakeBattle(bool forceAi, bool? confirmed, bool canConfirm, bool canInstant = false, bool canRetreat = false) => new()
            {
                BattleGuid = 5580UL, BattleState = "Confirmation", IsFinished = false,
                AttackerEmpireIndex = 0, DefenderEmpireIndex = 2,
                BattleTileIndex = 10, BattleColumn = 10, BattleRow = 0,
                AttackerConfirmationReady = confirmed,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0, ViewerRole = "Attacker", OwnGroupRole = "Attacker",
                    OwnContenderVerified = true, PlayerControlEnabled = true,
                    BattleState = "Confirmation", ForceAIControl = forceAi,
                    OwnConfirmationReady = confirmed, CanConfirmNow = canConfirm,
                    CanRequestInstantResolveNow = canInstant, CanRetreatNow = canRetreat,
                    CanSetAiControlNow = true
                },
                Report = new BattleReportDto { Available = true, Units = new List<BattleReportUnitDto>() }
            };
            EmpireCompleteHumanView Wrap(int frame, BattleCompleteState b)
            {
                var v = BuildBaseView(0, 94, frame, 40, 20);
                v.Military.ActiveBattles.Add(b);
                return v;
            }
            var cmd = new GameActionCommandDto
            {
                ActionId = "sr04-ai", ActionType = "set_battle_ai_control",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "5580", ["enabled"] = "true" }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "sr04-ai", ActionType = "set_battle_ai_control",
                Succeeded = true, IsTimeout = false, OrderType = "OrderBattleSetForcedAIControl",
                OrderResponse = "Valid", PostOrderResponse = "Valid"
            };

            // (a) Already confirmed -> no auto-confirm warning or confirm/instant/retreat prompts.
            string panelConf = EnginePanelInspector.RenderBattleTurnPanelForPolicy(
                Wrap(11, MakeBattle(true, true, false)), "5580", PromptBudgetPolicy.HighCapacity1M70);
            Assert(!panelConf.Contains("does NOT auto-confirm Confirmation", StringComparison.Ordinal),
                $"Confirmed panel must not warn:\n{panelConf}");

            // (b) Unknown confirmation -> says unavailable/unknown + refresh, never urges confirm/instant/retreat.
            string panelUnk = EnginePanelInspector.RenderBattleTurnPanelForPolicy(
                Wrap(11, MakeBattle(true, null, false)), "5580", PromptBudgetPolicy.HighCapacity1M70);
            var evUnk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                0, cmd, ticket, Wrap(10, MakeBattle(false, null, false)), Wrap(11, MakeBattle(true, null, false)));
            Assert(panelUnk.Contains("eligibility is unavailable", StringComparison.Ordinal) &&
                   !panelUnk.Contains("Submit `confirm`", StringComparison.Ordinal) &&
                   evUnk.Feedback.Contains("eligibility is unknown", StringComparison.Ordinal) &&
                   !evUnk.Feedback.Contains("`battle_command`", StringComparison.Ordinal) &&
                   !evUnk.Feedback.Contains("confirm_battle", StringComparison.Ordinal),
                $"Unknown confirmation must advise refresh without urging actions:\n{panelUnk}\n---\n{evUnk.Feedback}");

            // (c) Manual confirmation is the only available resolution. Use the same public key in both places.
            string panelManual = EnginePanelInspector.RenderBattleTurnPanelForPolicy(
                Wrap(11, MakeBattle(true, false, canConfirm: true)), "5580", PromptBudgetPolicy.HighCapacity1M70);
            var evManual = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                0, cmd, ticket, Wrap(10, MakeBattle(false, false, canConfirm: true)), Wrap(11, MakeBattle(true, false, canConfirm: true)));
            Assert(panelManual.Contains("`confirm`", StringComparison.Ordinal) &&
                   !panelManual.Contains("`instant`", StringComparison.Ordinal) &&
                   !panelManual.Contains("`retreat`", StringComparison.Ordinal) &&
                   evManual.Feedback.Contains("`confirm`", StringComparison.Ordinal) &&
                   !evManual.Feedback.Contains("`instant`", StringComparison.Ordinal) &&
                   !evManual.Feedback.Contains("`retreat`", StringComparison.Ordinal) &&
                   !evManual.Feedback.Contains("instant_resolve_battle", StringComparison.Ordinal) &&
                   !evManual.Feedback.Contains("retreat_battle", StringComparison.Ordinal) &&
                   !evManual.Feedback.Contains("confirm_battle", StringComparison.Ordinal),
                $"Confirm-only must not mention disabled instant/retreat:\n{panelManual}\n---\n{evManual.Feedback}");

            // (d) Validator says NO (no confirm/instant/retreat allowed) -> says none available + refresh.
            string panelNo = EnginePanelInspector.RenderBattleTurnPanelForPolicy(
                Wrap(11, MakeBattle(true, false, canConfirm: false)), "5580", PromptBudgetPolicy.HighCapacity1M70);
            var evNo = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                0, cmd, ticket, Wrap(10, MakeBattle(false, false, canConfirm: false)), Wrap(11, MakeBattle(true, false, canConfirm: false)));
            Assert(panelNo.Contains("No confirm/instant/retreat action is currently available", StringComparison.Ordinal) &&
                   evNo.Feedback.Contains("No confirmation action is currently available", StringComparison.Ordinal) &&
                   !evNo.Feedback.Contains("`battle_command`", StringComparison.Ordinal),
                $"Disabled Confirmation must state none available:\n{panelNo}\n---\n{evNo.Feedback}");
        });

        R291BattleFeedbackTests.Register(run);

        run("SR04-4 (SR03-P2-1): ZeroRenderBattleAckShim gates Order 153 retries with stepped backoff while preserving MR05/MR07/MR11/MR12 pins", () =>
        {
            string shim = ReadRepo(FindRepoRoot(), "src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs");
            Assert(shim.Contains("ShimRetryBackoffMs = 3000;", StringComparison.Ordinal) &&
                   shim.Contains("ShimStuckOrderThresholdMs = 20000;", StringComparison.Ordinal) &&
                   shim.Contains("Order 153 retry threshold reached", StringComparison.Ordinal) &&
                   shim.Contains("ComputeOrder153RetryDelayMs(", StringComparison.Ordinal) &&
                   shim.Contains("Order153NextAllowedMs.Clear();", StringComparison.Ordinal) &&
                   shim.Contains("Order153PostsByDedup.Clear();", StringComparison.Ordinal) &&
                   shim.Contains("nowUtcMs < nextAllowedMs", StringComparison.Ordinal),
                "ZeroRenderBattleAckShim.cs must gate Order 153 retries with stepped backoff and reset on load switch.");
        });

        run("SR04-5: Modified and created SR-04 files obey line caps, EOL invariants, zero BOM, balanced braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int MaxLines)[]
            {
                ("src/HumankindLLMBridge/Orders/EngagementReceipts.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/EngagementEvidence.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/StateDiffVerifier.cs", 1000),
                ("src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs", 970),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BattleOrderEvidence.cs", 1000),
                ("src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs", 960),
                ("src/HumankindArena.Orchestrator/Tests/SR01MilTacticalTests.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/SR04MilTacticalTests.cs", 1000)
            };

            foreach (var (rel, maxLines) in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    rel + " must not contain a UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF line endings.");
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} has {lines} lines (cap {maxLines}).");
                string stripped = StripCommentsAndStrings(raw);
                Assert(CountBraces(stripped) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(stripped, @"catch\s*\{\s*\}"), rel + " must not contain empty catch blocks.");
                Assert(!Regex.IsMatch(stripped, @"\?\?\s*0\b") && !Regex.IsMatch(stripped, @"\?\?\s*int\.MaxValue\b"),
                    rel + " must not contain ?? 0 or ?? int.MaxValue.");
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int turn, int frame, int width, int height) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, Turn = turn, SandboxFrame = frame,
            GameId = "sr04-mil-game", LoadId = "sr04-mil-load",
            BridgeVersion = ArenaRelease.Current,
            WorldWidth = width, WorldHeight = height, WorldWrap = true,
            NumberOfMajorEmpires = 4, IsAlive = true,
            KnownFameStandings = Enumerable.Range(0, 4).Select(i => new FameStandingDto
            {
                EmpireIndex = i, IsSelf = i == seat, IsAlive = true, EmpireName = $"Empire{i}", Rank = i + 1
            }).ToList()
        }
    };

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static int CountBraces(string code)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == '{') depth++;
            else if (c == '}') depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR04-MilTactical assertion failed: " + message);
    }
}
