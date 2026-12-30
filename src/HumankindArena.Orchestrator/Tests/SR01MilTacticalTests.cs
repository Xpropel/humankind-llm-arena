using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-01 Military, Tactical Combat, Diff-Verification &amp; HighCapacity Display Cap tests:
/// - MR30-P2-2: defense-in-depth own-only PopCost guard on FormatArmyUnitRoster.
/// - MR30-P2-3(b): empty RequestBattlePreview refusal surfaces own attacking army MP.
/// - EngagementReceipts / ParticipantAftermath.DirectResult / EngagementEvidence:
///   District &amp; MainBorough instant-resolve and Draw receipts with strict fail-closed guards.
/// - HighCapacity-aware late-war display caps across BattleTurnPanel, AirProduction,
///   AirPatrolCoverageHelper, and LateWarTelemetryPanels.Compact while keeping legacy defaults.
/// </summary>
public static class SR01MilTacticalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR01-1 (MR30-P2-2): FormatArmyUnitRoster gates PopCost strictly by viewerEmpireIndex when known", () =>
        {
            var army = new ArmyCompleteState
            {
                ArmyGuid = 7001UL,
                OwnerEmpireIndex = 2,
                MovementSpeed = 4f,
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 8001UL,
                        DefinitionName = "Unit_Era6_LineInfantry",
                        LocalizedName = "Line Infantry",
                        CombatStrength = 48f,
                        CombatStrengthExact = 48m,
                        HealthRatio = 1f,
                        VeterancyLevel = 0f,
                        MovementRatio = 1f,
                        MovementRatioExact = 1m,
                        PopCost = 1
                    }
                }
            };

            string ownCompact = EnginePanelInspector.FormatArmyUnitRoster(army, compact: true, live: false, viewerEmpireIndex: 2);
            string ownFull = EnginePanelInspector.FormatArmyUnitRoster(army, compact: false, live: false, viewerEmpireIndex: 2);
            Assert(ownCompact.Contains(",PopCost=1", StringComparison.Ordinal) &&
                   ownFull.Contains(", PopCost=`1`", StringComparison.Ordinal),
                $"Matching viewerEmpireIndex must preserve PopCost:\n{ownCompact}\n{ownFull}");

            string foreignCompact = EnginePanelInspector.FormatArmyUnitRoster(army, compact: true, live: false, viewerEmpireIndex: 1);
            string foreignFull = EnginePanelInspector.FormatArmyUnitRoster(army, compact: false, live: false, viewerEmpireIndex: 1);
            Assert(!foreignCompact.Contains("PopCost", StringComparison.Ordinal) &&
                   !foreignFull.Contains("PopCost", StringComparison.Ordinal),
                $"Mismatched viewerEmpireIndex must omit PopCost:\n{foreignCompact}\n{foreignFull}");

            string invalidViewer = EnginePanelInspector.FormatArmyUnitRoster(army, compact: true, live: false, viewerEmpireIndex: -1);
            Assert(!invalidViewer.Contains("PopCost", StringComparison.Ordinal),
                $"Negative viewerEmpireIndex must fail closed on PopCost:\n{invalidViewer}");

            string legacyNull = EnginePanelInspector.FormatArmyUnitRoster(army, compact: true);
            Assert(legacyNull.Contains(",PopCost=1", StringComparison.Ordinal),
                $"Null viewerEmpireIndex (legacy 2-arg call) must stay backward-compatible:\n{legacyNull}");

            string root = FindRepoRoot();
            string milPanelSrc = ReadRepo(root, "src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs");
            Assert(milPanelSrc.Contains("viewerEmpireIndex: view.Meta.EmpireIndex", StringComparison.Ordinal),
                "RenderMilitaryPanel must pass viewerEmpireIndex: view.Meta.EmpireIndex to FormatArmyUnitRoster.");
        });

        run("SR01-2 (MR30-P2-3b): PreviewRefusalContext surfaces own attacking army MP on empty RequestBattlePreview refusal", () =>
        {
            EmpireCompleteHumanView MakeView(float? mpRatio, float? speed, int seat, int actorOwner)
            {
                var view = BuildBaseView(seat: seat, turn: 252, frame: 430, width: 10, height: 10);
                view.Map.HexTilesIncluded = true;
                view.Map.ExploredHexTiles.Add(new HexTileCompleteState
                {
                    TileIndex = 0, Column = 0, Row = 0, VisibilityState = "LiveVisible"
                });
                view.Map.ExploredHexTiles.Add(new HexTileCompleteState
                {
                    TileIndex = 2, Column = 2, Row = 0, VisibilityState = "LiveVisible", VisibleArmyGuid = 24568UL
                });
                var actor = new ArmyCompleteState
                {
                    ArmyGuid = 19367UL,
                    OwnerEmpireIndex = actorOwner,
                    TileIndex = 0, Column = 0, Row = 0,
                    IsLocked = false,
                    OwnCondition = new OwnArmyConditionDto { IsLockedByBattle = false },
                    Units = new List<UnitCompleteState>
                    {
                        new()
                        {
                            UnitGuid = 301UL,
                            MovementRatio = mpRatio,
                            MovementRatioExact = mpRatio.HasValue ? (decimal)mpRatio.Value : (decimal?)null
                        }
                    }
                };
                if (speed.HasValue) actor.MovementSpeed = speed.Value;
                else actor.MovementSpeed = float.NaN;
                view.Military.OwnArmies.Add(actor);
                view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 24568UL, OwnerEmpireIndex = 3, TileIndex = 2, Column = 2, Row = 0
                });
                return view;
            }

            string ReadContext(EmpireCompleteHumanView v)
            {
                var req = new BattlePreviewRequestDto
                {
                    ArmyGuid = 19367UL, TargetArmyGuid = 24568UL,
                    ExpectedGameId = v.Meta.GameId, ExpectedLoadId = v.Meta.LoadId, ExpectedTurn = v.Meta.Turn
                };
                var dto = new BattlePreviewDto
                {
                    ViewerEmpireIndex = v.Meta.EmpireIndex, AttackerEmpireIndex = v.Meta.EmpireIndex,
                    AttackerArmyGuid = 19367UL, AttackerTileIndex = 0,
                    Turn = v.Meta.Turn, GameId = v.Meta.GameId, LoadId = v.Meta.LoadId, ResultFrame = 430,
                    DefenderGuid = 24568UL, DefenderKind = "Army", DefenderEmpireIndex = 3, BattleTileIndex = 2,
                    Succeeded = true, IsValid = false, EngineValid = false, IsFinished = false,
                    RequestStatus = "Completed", UnavailableReason = "InvalidTarget"
                };
                return InspectionAndMetaToolHandler.PreviewRefusalContext(
                    v, req, dto, _ => Task.FromResult<EmpireCompleteHumanView?>(v), CancellationToken.None)
                    .GetAwaiter().GetResult();
            }

            string zeroMp = ReadContext(MakeView(mpRatio: 0f, speed: 4f, seat: 1, actorOwner: 1));
            Assert(zeroMp.Contains("MP=`0.0/4.0` (`0%`)", StringComparison.Ordinal) &&
                   zeroMp.Contains("0.0 MP remaining to approach", StringComparison.Ordinal) &&
                   !zeroMp.Contains("always impossible", StringComparison.OrdinalIgnoreCase),
                $"Zero-MP empty refusal must report own MP accurately:\n{zeroMp}");

            string halfMp = ReadContext(MakeView(mpRatio: 0.5f, speed: 4f, seat: 1, actorOwner: 1));
            Assert(halfMp.Contains("MP=`2.0/4.0` (`50%`)", StringComparison.Ordinal) &&
                   !halfMp.Contains("0.0 MP remaining", StringComparison.Ordinal),
                $"Partial-MP refusal must report own MP without zero-MP warning:\n{halfMp}");

            string zeroUnknownSpeed = ReadContext(MakeView(mpRatio: 0f, speed: null, seat: 1, actorOwner: 1));
            Assert(zeroUnknownSpeed.Contains("MP=0.0 (max speed unknown", StringComparison.Ordinal) &&
                   !zeroUnknownSpeed.Contains("/0.0", StringComparison.Ordinal),
                $"Zero MP with unknown max speed must not fabricate /0.0:\n{zeroUnknownSpeed}");

            string unknownMp = ReadContext(MakeView(mpRatio: null, speed: 4f, seat: 1, actorOwner: 1));
            Assert(!unknownMp.Contains("MP=", StringComparison.Ordinal),
                $"Missing movement reading must omit MP cleanly:\n{unknownMp}");

            string foreignActor = ReadContext(MakeView(mpRatio: 0f, speed: 4f, seat: 1, actorOwner: 3));
            Assert(!foreignActor.Contains("MP=", StringComparison.Ordinal),
                $"Foreign attacker must fail closed and never emit MP:\n{foreignActor}");
        });

        run("SR01-3: District/MainBorough EngagementReceipts, DirectResult Draw/Siege rules, and EngagementEvidence guards", () =>
        {
            const int me = 1, defender = 3, turn = 421, width = 80, height = 40, col = 74, row = 8;
            const int tile = row * width + col;
            const ulong actorGuid = 37901UL, targetGuid = 4411UL, cityGuid = 4409UL, battleGuid = 58101UL;
            string token = Guid.NewGuid().ToString("N");

            EmpireCompleteHumanView MakeEngagement(int frame, int owner, bool withAftermath, bool wasSiege, string result, string victoryType, string wasAmbush = "False", string? receipt = null)
            {
                var v = BuildBaseView(me, turn, frame, width, height);
                v.Map.HexTilesIncluded = true;
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState
                {
                    TileIndex = tile, Column = col, Row = row, TerritoryIndex = 12,
                    VisibilityState = "LiveVisible", DistrictName = wasSiege ? "Extension_MainBorough" : "Extension_Base_Food"
                });
                v.Map.ExploredTerritories.Add(new TerritoryCompleteState
                {
                    TerritoryIndex = 12, OwnerEmpireIndex = owner, SettlementGuid = cityGuid
                });
                v.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = actorGuid, OwnerEmpireIndex = me, TileIndex = tile, Column = col, Row = row,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL, MovementRatio = 0f, MovementRatioExact = 0m } }
                });
                if (withAftermath)
                {
                    var note = new TurnNotificationDto
                    {
                        NotificationId = 901, Turn = turn, ObservedAtTurn = turn, FirstSeenTurn = turn,
                        IsNewThisTurn = true, ViewerEmpireIndex = me, EngagementReceipt = receipt,
                        Category = "BattleAftermath", DataType = "BattleAftermathNotificationData",
                        Fields = new Dictionary<string, string>
                        {
                            ["BattleGUID"] = battleGuid.ToString(),
                            ["VictoryType"] = victoryType,
                            ["WasSiege"] = wasSiege ? "True" : "False",
                            ["WasAmbush"] = wasAmbush,
                            ["NumberOfRounds"] = "3",
                            ["AttackerEmpireIndex"] = me.ToString(),
                            ["DefenderEmpireIndex"] = defender.ToString(),
                            ["OwnGroupRole"] = "Attacker",
                            ["AttackerResult"] = result,
                            ["AttackerUnits"] = "4",
                            ["AttackerDeadUnits"] = "1"
                        }
                    };
                    v.EventsAndNotifications.RecentNotifications.Add(note);
                    v.EventsAndNotifications.NotificationCount = 1;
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
            GameActionResultDto Ticket(string? kind, ulong? city, string? receipt) => new()
            {
                Succeeded = true, IsTimeout = false, OrderType = "OrderCreateBattle", OrderResponse = "Valid", PostOrderResponse = "Valid",
                SubmittedTargetKind = kind, SubmittedTargetTile = tile, SubmittedVisibleSettlement = city,
                EngagementReceipt = receipt
            };

            var before = MakeEngagement(800, defender, withAftermath: false, wasSiege: true, result: "Draw", victoryType: "RoundLimit");
            var afterSiegeDraw = MakeEngagement(802, defender, withAftermath: true, wasSiege: true, result: "Draw", victoryType: "RoundLimit", receipt: token);
            var afterSiegeVictoryNoBanner = MakeEngagement(802, me, withAftermath: true, wasSiege: true, result: "Victory", victoryType: "Extermination", receipt: token);
            var afterDistrictDraw = MakeEngagement(802, defender, withAftermath: true, wasSiege: false, result: "Draw", victoryType: "RoundLimit", receipt: token);
            var afterSiegeAmbush = MakeEngagement(802, defender, withAftermath: true, wasSiege: true, result: "Draw", victoryType: "RoundLimit", wasAmbush: "True", receipt: token);

            // DirectResult rejects siege for Army/null tickets, accepts receipted MainBorough Draw and instant-resolve Victory.
            Assert(ParticipantAftermath.DirectResult(before, afterSiegeDraw, Ticket("Army", cityGuid, token), defender) == null,
                "DirectResult must still reject Siege=true when SubmittedTargetKind is Army.");
            Assert(ParticipantAftermath.DirectResult(before, afterSiegeDraw, Ticket(null, cityGuid, token), defender) == null,
                "DirectResult must still reject Siege=true when SubmittedTargetKind is null.");
            Assert(ParticipantAftermath.DirectResult(before, afterSiegeDraw, Ticket("MainBorough", cityGuid, token), defender)?.Result == "Draw",
                "DirectResult must accept receipted MainBorough Siege Draw.");
            Assert(ParticipantAftermath.DirectResult(before, afterSiegeAmbush, Ticket("MainBorough", cityGuid, token), defender) == null,
                "DirectResult must reject MainBorough aftermath when WasAmbush=True.");

            var openSiege = MakeEngagement(802, defender, withAftermath: true, wasSiege: true, result: "Draw", victoryType: "RoundLimit", receipt: token);
            openSiege.Military.ActiveSieges.Add(new SiegeSummaryDto { BattleGuid = battleGuid, SiegeGuid = 99UL });
            Assert(ParticipantAftermath.DirectResult(before, openSiege, Ticket("MainBorough", cityGuid, token), defender) == null,
                "DirectResult must reject MainBorough aftermath while ActiveSieges still holds BattleGuid.");

            // EngagementEvidence end-to-end verification.
            var drawRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, Ticket("MainBorough", cityGuid, token), before, afterSiegeDraw);
            Assert(drawRes.Outcome == OrderOutcomeKind.Applied && drawRes.Feedback.Contains("Draw", StringComparison.Ordinal),
                $"Receipted MainBorough Draw must verify Applied. Got: {drawRes.Outcome} | {drawRes.Feedback}");

            var vicRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, Ticket("MainBorough", cityGuid, token), before, afterSiegeVictoryNoBanner);
            Assert(vicRes.Outcome == OrderOutcomeKind.Applied && vicRes.Feedback.Contains("58101", StringComparison.Ordinal),
                $"Receipted instant-resolve MainBorough Victory must verify Applied. Got: {vicRes.Outcome} | {vicRes.Feedback}");

            var distDrawRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, Ticket("District", null, token), before, afterDistrictDraw);
            Assert(distDrawRes.Outcome == OrderOutcomeKind.Applied && distDrawRes.Feedback.Contains("Draw", StringComparison.Ordinal),
                $"Receipted outer District Draw must verify Applied. Got: {distDrawRes.Outcome} | {distDrawRes.Feedback}");

            // Negative guards: wrong receipt, unreceipted Draw, open siege, mismatched IsSiege banner.
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, Ticket("MainBorough", cityGuid, Guid.NewGuid().ToString("N")), before, afterSiegeDraw).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Mismatched EngagementReceipt must fail closed.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, Ticket("MainBorough", cityGuid, null), before, afterSiegeDraw).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Unreceipted MainBorough Draw without banner must fail closed.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, Ticket("MainBorough", cityGuid, token), before, openSiege).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Open siege must fail closed even with matching EngagementReceipt.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, Ticket("MainBorough", cityGuid, token), before, afterDistrictDraw).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "MainBorough ticket must reject WasSiege=false aftermath.");

            var badBanner = MakeEngagement(802, me, withAftermath: true, wasSiege: true, result: "Victory", victoryType: "Extermination", receipt: token);
            badBanner.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                NotificationId = 902, Turn = turn, ObservedAtTurn = turn, FirstSeenTurn = turn,
                IsNewThisTurn = true, ViewerEmpireIndex = me,
                Category = "BattleWon", DataType = "BattleWonNotificationData",
                Fields = new Dictionary<string, string>
                {
                    ["OtherEmpireIndex"] = defender.ToString(),
                    ["BattlePosition"] = $"({col},{row}#{tile})",
                    ["IsSiege"] = "False",
                    ["IsAmbush"] = "False"
                }
            });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, Ticket("MainBorough", cityGuid, token), before, badBanner).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Contradictory BattleWon IsSiege flag must fail closed even with matching EngagementReceipt.");

            string root = FindRepoRoot();
            string receiptsSrc = ReadRepo(root, "src/HumankindLLMBridge/Orders/EngagementReceipts.cs");
            string ordersSrc = ReadRepo(root, "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs");
            string aftermathSrc = ReadRepo(root, "src/PlayerScope/PlayerRules/ParticipantAftermath.cs");
            Assert(receiptsSrc.Contains("RecordDistrict", StringComparison.Ordinal) &&
                   receiptsSrc.Contains("SubmittedDistrict", StringComparison.Ordinal) &&
                   receiptsSrc.Contains("ArmySubmittedActors", StringComparison.Ordinal) &&
                   receiptsSrc.Contains("TryReadSingleMainCity", StringComparison.Ordinal) &&
                   ordersSrc.Contains("EngagementReceipts.RecordDistrict(", StringComparison.Ordinal),
                "EngagementReceipts and MilitaryAndCombatOrders must wire District/MainBorough receipts with collision poisoning.");
            Assert(!aftermathSrc.Contains("Amplitude.Mercury", StringComparison.Ordinal) &&
                   !aftermathSrc.Contains("UnityEngine", StringComparison.Ordinal) &&
                   !aftermathSrc.Contains("HarmonyLib", StringComparison.Ordinal),
                "ParticipantAftermath.cs must keep zero engine references.");
        });

        run("SR01-4: BattleTurnPanel, AirProduction, AirPatrolCoverageHelper, and LateWarTelemetryPanels.Compact scale cleanly with HighCapacity", () =>
        {
            var hi = PromptBudgetPolicy.HighCapacity1M70;
            var legacy = PromptBudgetPolicy.Legacy80K;

            // (a) BattleTurnPanel: 35 refused reinforcements (cap 30 legacy vs all 35 high-capacity) + 20 special terrain tiles (cap 16 legacy vs all 20 high-capacity).
            var battleView = BuildBaseView(seat: 0, turn: 420, frame: 500, width: 40, height: 20);
            battleView.Map.HexTilesIncluded = true;
            var battle = new BattleCompleteState
            {
                BattleGuid = 9001UL, BattleState = "Confirmation", IsFinished = false,
                AttackerEmpireIndex = 0, DefenderEmpireIndex = 1,
                BattleTileIndex = 10, BattleColumn = 10, BattleRow = 0,
                ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 0, ViewerRole = "Attacker", OwnGroupRole = "Attacker", OwnContenderVerified = true, BattleState = "Confirmation" },
                Report = new BattleReportDto { Available = true, Units = new List<BattleReportUnitDto>() },
                Reinforcements = new List<BattleReinforcementDto>(),
                VisibleTileTerrainTags = new List<BattleTileTerrainTagDto>()
            };
            for (int i = 0; i < 35; i++)
            {
                ulong aid = 5000UL + (ulong)i;
                battleView.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = aid, OwnerEmpireIndex = 0, TileIndex = 20 + i });
                battle.Reinforcements.Add(new BattleReinforcementDto
                {
                    ArmyGuid = aid, EmpireIndex = 0, TileIndex = 20 + i, OwnCandidate = true,
                    CanJoinHere = false, IsVisibleToViewer = true,
                    DirectJoinFailure = new EngineFlags { EnumType = "BattleReinforcementFailureFlags", MaskHex = "0x1", Names = new[] { "InvalidPosition" } }
                });
            }
            for (int i = 0; i < 20; i++)
            {
                battle.VisibleTileTerrainTags.Add(new BattleTileTerrainTagDto { TileIndex = 100 + i, Tags = new List<string> { "Forest" } });
            }
            battleView.Military.ActiveBattles.Add(battle);

            string btLegacy = EnginePanelInspector.RenderBattleTurnPanelForPolicy(battleView, "9001", legacy);
            string btHi = EnginePanelInspector.RenderBattleTurnPanelForPolicy(battleView, "9001", hi);
            Assert(btLegacy.Contains("(+5 more)", StringComparison.Ordinal) && !btLegacy.Contains("5034", StringComparison.Ordinal),
                $"Legacy BattleTurnPanel must cap refused IDs at 30:\n{btLegacy}");
            Assert(!btHi.Contains("(+5 more)", StringComparison.Ordinal) && btHi.Contains("5034", StringComparison.Ordinal),
                $"HighCapacity BattleTurnPanel must list all 35 refused IDs:\n{btHi}");

            string thLegacy = EnginePanelInspector.FormatOptionalBattleTileTerrainHints(battle, battleView, legacy);
            string thHi = EnginePanelInspector.FormatOptionalBattleTileTerrainHints(battle, battleView, hi);
            Assert(thLegacy.Contains("(+4 more)", StringComparison.Ordinal) && !thLegacy.Contains("tile=119", StringComparison.Ordinal),
                $"Legacy terrain hints must cap special tiles at 16:\n{thLegacy}");
            Assert(!thHi.Contains("(+4 more)", StringComparison.Ordinal) && thHi.Contains("tile=119", StringComparison.Ordinal),
                $"HighCapacity terrain hints must list all 20 special tiles:\n{thHi}");

            // (b) AirProduction: 5 outside airfields (cap 3 legacy vs all 5 high-capacity) + 5 placement candidates (cap 3 legacy vs all 5 high-capacity).
            var airView = BuildBaseView(seat: 0, turn: 420, frame: 500, width: 20, height: 10);
            airView.Military.AirportTileIndices = new List<int> { 10, 11, 12, 13, 14 };
            var mainCity = new SettlementCompleteState
            {
                SettlementGuid = 101UL, Name = "Capital", Status = "City",
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "AirUnit_Fighter", Category = "Air", IsAvailable = false, IsPositionable = false,
                        FullFailureFlags = "NoAirSpawnPointAvailable", FailureFlags = "NoAirSpawnPointAvailable"
                    },
                    new()
                    {
                        DefinitionName = "Extension_Base_Airfield", Category = "Air", IsAvailable = true, IsPositionable = true,
                        ValidPlacementTilesTotalCount = 5,
                        ValidPlacementTiles = Enumerable.Range(0, 5).Select(i => new DistrictPlacementOptionDto { TileIndex = 40 + i, Column = i, Row = 2 }).ToList()
                    }
                }
            };
            airView.Settlements.Add(mainCity);

            string airLegacy = EnginePanelInspector.RenderAirSiteSummaryAndProductionForPolicy(airView, legacy);
            string airHi = EnginePanelInspector.RenderAirSiteSummaryAndProductionForPolicy(airView, hi);
            Assert(airLegacy.Contains("+2 more", StringComparison.Ordinal) && !airLegacy.Contains("(4,2)", StringComparison.Ordinal),
                $"Legacy AirProduction must cap outside sites & candidates at 3:\n{airLegacy}");
            Assert(!airHi.Contains("+2 more", StringComparison.Ordinal) && airHi.Contains("(14,0)", StringComparison.Ordinal) && airHi.Contains("(4,2)", StringComparison.Ordinal),
                $"HighCapacity AirProduction must show all 5 outside sites and all 5 placement candidates:\n{airHi}");

            // (c) AirPatrolCoverageHelper: 28 uncovered own territories (cap 24 legacy vs all 28 high-capacity).
            var patrolView = BuildBaseView(seat: 0, turn: 420, frame: 500, width: 20, height: 10);
            for (int i = 1; i <= 28; i++)
                patrolView.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = i, OwnerEmpireIndex = 0 });
            var sbCovLegacy = new StringBuilder();
            var sbCovHi = new StringBuilder();
            LateWarTelemetryPanels.AppendUncoveredPatrolTerritories(sbCovLegacy, patrolView, new List<TerritoryAirPatrolDto>(), new HashSet<int>(), legacy);
            LateWarTelemetryPanels.AppendUncoveredPatrolTerritories(sbCovHi, patrolView, new List<TerritoryAirPatrolDto>(), new HashSet<int>(), hi);
            Assert(sbCovLegacy.ToString().Contains("(+4 more)", StringComparison.Ordinal) && !sbCovLegacy.ToString().Contains("Terr#28", StringComparison.Ordinal),
                $"Legacy uncovered patrol territories must cap at 24:\n{sbCovLegacy}");
            Assert(!sbCovHi.ToString().Contains("(+4 more)", StringComparison.Ordinal) && sbCovHi.ToString().Contains("Terr#28", StringComparison.Ordinal),
                $"HighCapacity uncovered patrol territories must list all 28:\n{sbCovHi}");

            // (d1) LateWarTelemetryPanels.Compact: 14 patrolled territories (cap 10 legacy vs all 14 high-capacity).
            var latePatrolView = BuildBaseView(seat: 0, turn: 420, frame: 500, width: 20, height: 10);
            var latePatrolDto = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 420, SandboxFrame = 500,
                TerritoryAirPatrols = new List<TerritoryAirPatrolDto>()
            };
            for (int i = 1; i <= 14; i++)
            {
                latePatrolDto.TerritoryAirPatrols.Add(new TerritoryAirPatrolDto
                {
                    TerritoryIndex = i, PatrollingUnitCount = 1, OwnPatrollingUnitGuids = new List<ulong> { 900UL + (ulong)i }, ForeignPatrollingUnitCount = 0
                });
            }
            var sbPatrolLegacy = new StringBuilder();
            var sbPatrolHi = new StringBuilder();
            LateWarTelemetryPanels.AppendCompactLateWarDetails(sbPatrolLegacy, latePatrolView, latePatrolDto, legacy);
            LateWarTelemetryPanels.AppendCompactLateWarDetails(sbPatrolHi, latePatrolView, latePatrolDto, hi);
            string patrolLegacy = sbPatrolLegacy.ToString();
            string patrolHi = sbPatrolHi.ToString();
            Assert(patrolLegacy.Contains("(+4 more)", StringComparison.Ordinal),
                $"Legacy compact late-war must cap patrol sample at 10:\n{patrolLegacy}");
            Assert(!patrolHi.Contains("(+4 more)", StringComparison.Ordinal) && patrolHi.Contains("14", StringComparison.Ordinal),
                $"HighCapacity compact late-war must list all 14 patrol territories:\n{patrolHi}");

            // (d2) LateWarTelemetryPanels.Compact: 6 fortified own districts (cap 4 legacy vs all 6 high-capacity), scoped for >= 0.6.20.
            var lateView = BuildBaseView(seat: 0, turn: 420, frame: 500, width: 20, height: 10);
            lateView.Map.HexTilesIncluded = true;
            lateView.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 1, Claimed = true, OwnerEmpireIndex = 0, SettlementGuid = 500UL
            });
            var lateCity = new SettlementCompleteState
            {
                SettlementGuid = 500UL, Name = "Fortress", Status = "City", MainTerritoryIndex = 1,
                Districts = new List<DistrictCompleteState>()
            };
            var lateDto = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 420, SandboxFrame = 500,
                DistrictCombatDetails = new List<DistrictCombatDetailDto>()
            };
            for (int i = 1; i <= 6; i++)
            {
                int tileIdx = 30 + i;
                ulong dg = 700UL + (ulong)i;
                lateView.Map.ExploredHexTiles.Add(new HexTileCompleteState
                {
                    TileIndex = tileIdx, Column = tileIdx % 20, Row = tileIdx / 20,
                    TerritoryIndex = 1, VisibilityState = "LiveVisible", VisibleDistrictGuid = dg
                });
                lateCity.Districts.Add(new DistrictCompleteState { DistrictGuid = dg, DefinitionName = "Extension_Fort", LocalizedName = $"Fort{i}", TileIndex = tileIdx });
                lateDto.DistrictCombatDetails.Add(new DistrictCombatDetailDto
                {
                    SettlementGuid = 500UL, DistrictGuid = dg, TileIndex = tileIdx, IsOwnedByViewer = true,
                    FortificationHealthRatioExact = 1m, FortificationBonusExact = 10m, AntiAirCombatStrengthExact = 0m,
                    BombardmentDamageMultiplierExact = 1m, HasTrainStation = false, AllowsShipping = false, IsHolySite = false
                });
            }
            lateView.Settlements.Add(lateCity);
            lateView.LateWarTelemetry = lateDto;

            var sbLateLegacy = new StringBuilder();
            var sbLateHi = new StringBuilder();
            LateWarTelemetryPanels.AppendCompactLateWarDetails(sbLateLegacy, lateView, lateDto, legacy);
            LateWarTelemetryPanels.AppendCompactLateWarDetails(sbLateHi, lateView, lateDto, hi);
            string lateLegacy = sbLateLegacy.ToString();
            string lateHi = sbLateHi.ToString();
            Assert(lateLegacy.Contains("+2 more", StringComparison.Ordinal),
                $"Legacy compact late-war must cap district labels at 4:\n{lateLegacy}");
            Assert(!lateHi.Contains("+2 more", StringComparison.Ordinal) && lateHi.Contains("Fort6(706)", StringComparison.Ordinal),
                $"HighCapacity compact late-war must list all 6 district labels:\n{lateHi}");
        });

        run("SR01-5: Modified and created files respect line caps, EOL invariants, zero BOM, balanced braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int MaxLines, bool ExpectCrlf, bool CheckNegOne)[]
            {
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", 945, true, false),
                ("src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs", 970, false, false),
                ("src/HumankindArena.CliHost/Panels/AirProduction.cs", 970, false, false),
                ("src/HumankindArena.CliHost/Panels/AirPatrolCoverageHelper.cs", 980, false, false),
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.Compact.cs", 980, false, false),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.BattlePreview.cs", 1000, false, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/EngagementEvidence.cs", 1000, false, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BattleOrderEvidence.cs", 1000, false, false),
                ("src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs", 1000, true, false),
                ("src/HumankindLLMBridge/Orders/EngagementReceipts.cs", 1000, false, false),
                ("src/PlayerScope/PlayerRules/ParticipantAftermath.cs", 1000, false, false),
                ("src/HumankindArena.Orchestrator/Tests/SR01MilTacticalTests.cs", 1000, false, false)
            };

            foreach (var (rel, maxLines, expectCrlf, _) in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    rel + " must not contain a UTF-8 BOM.");
                if (!expectCrlf)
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

        run("SR01-6 (SR01-P0-1): set_battle_ai_control and BattleTurnPanel warn that ForceAIControl never auto-confirms Confirmation", () =>
        {
            BattleCompleteState MakeBattle(string state, bool forceAi, bool? atkReady) => new()
            {
                BattleGuid = 5580UL, BattleState = state, IsFinished = false,
                AttackerEmpireIndex = 0, DefenderEmpireIndex = 2,
                BattleTileIndex = 10, BattleColumn = 10, BattleRow = 0,
                AttackerConfirmationReady = atkReady,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0, ViewerRole = "Attacker", OwnGroupRole = "Attacker",
                    OwnContenderVerified = true, PlayerControlEnabled = true,
                    BattleState = state, ForceAIControl = forceAi,
                    OwnConfirmationReady = atkReady, CanConfirmNow = atkReady == false,
                    CanSetAiControlNow = true
                },
                Report = new BattleReportDto { Available = true, Units = new List<BattleReportUnitDto>() }
            };
            EmpireCompleteHumanView Wrap(int frame, BattleCompleteState b)
            {
                var v = BuildBaseView(seat: 0, turn: 94, frame: frame, width: 40, height: 20);
                v.Military.ActiveBattles.Add(b);
                return v;
            }
            var cmd = new GameActionCommandDto
            {
                ActionId = "sr01b-ai-1", ActionType = "set_battle_ai_control",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "5580", ["enabled"] = "true" }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "sr01b-ai-1", ActionType = "set_battle_ai_control",
                Succeeded = true, IsTimeout = false, OrderType = "OrderBattleSetForcedAIControl",
                OrderResponse = "Valid", PostOrderResponse = "Valid"
            };

            var confRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                0, cmd, ticket, Wrap(10, MakeBattle("Confirmation", false, false)), Wrap(11, MakeBattle("Confirmation", true, false)));
            Assert(confRes.Outcome == OrderOutcomeKind.Applied &&
                   confRes.Feedback.Contains("never auto-confirms Confirmation", StringComparison.Ordinal) &&
                   confRes.Feedback.EndsWith("For this battle, use `battle_command` with action `confirm`.", StringComparison.Ordinal) &&
                   !confRes.Feedback.Contains("confirm_battle", StringComparison.Ordinal),
                $"set_battle_ai_control in unconfirmed Confirmation must warn and list only enabled confirmation actions:\n{confRes.Outcome} | {confRes.Feedback}");

            var alreadyConfRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                0, cmd, ticket, Wrap(10, MakeBattle("Confirmation", false, true)), Wrap(11, MakeBattle("Confirmation", true, true)));
            Assert(alreadyConfRes.Outcome == OrderOutcomeKind.Applied &&
                   alreadyConfRes.Feedback.Contains("Your confirmation is recorded for this battle.", StringComparison.Ordinal) &&
                   !alreadyConfRes.Feedback.Contains("never auto-confirms Confirmation", StringComparison.Ordinal),
                $"Already-confirmed Confirmation must not emit auto-confirm warning:\n{alreadyConfRes.Feedback}");

            var roundRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                0, cmd, ticket, Wrap(10, MakeBattle("ContenderRound", false, null)), Wrap(11, MakeBattle("ContenderRound", true, null)));
            Assert(roundRes.Outcome == OrderOutcomeKind.Applied &&
                   !roundRes.Feedback.Contains("never auto-confirms Confirmation", StringComparison.Ordinal),
                $"ContenderRound toggle must not emit Confirmation warning:\n{roundRes.Feedback}");

            string panelUnconf = EnginePanelInspector.RenderBattleTurnPanelForPolicy(
                Wrap(11, MakeBattle("Confirmation", true, false)), "5580", PromptBudgetPolicy.HighCapacity1M70);
            string panelConf = EnginePanelInspector.RenderBattleTurnPanelForPolicy(
                Wrap(11, MakeBattle("Confirmation", true, true)), "5580", PromptBudgetPolicy.HighCapacity1M70);
            Assert(panelUnconf.Contains("does NOT auto-confirm Confirmation", StringComparison.Ordinal) &&
                   !panelConf.Contains("does NOT auto-confirm Confirmation", StringComparison.Ordinal),
                $"BattleTurnPanel Confirmation note mismatch:\n[unconf] {panelUnconf}\n[conf] {panelConf}");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int turn, int frame, int width, int height) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, Turn = turn, SandboxFrame = frame,
            GameId = "sr01-mil-game", LoadId = "sr01-mil-load",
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
            throw new InvalidOperationException("SR01-MilTactical assertion failed: " + message);
    }
}
