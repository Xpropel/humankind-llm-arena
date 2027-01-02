using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-11 Beta verification suite:
/// - BattlefieldVisibility third-party clearing of IsCityBreached, MilitiaFatigueMaxSpeedScaled,
///   SiegeAssaultReason, and TurnsUntilMilitiaLoss (both ActiveSieges and Settlement.ActiveSiege).
/// - Batch2PanelRendering.Siege rendering of Breached, speed-scaled Fatigue (67), unknown cap when null
///   (never hardcoded 100), TurnsUntilMilitiaLoss gated on Net > 0, SiegeAssaultReason, and CoastalSiege note.
/// - ClosedSiegeEvidence rejecting SiegeContinued(20), Besieged/ActiveSiege remnants, and null rows.
/// - BattleOrderEvidence MR10 P2-4 fail-closed null ActiveBattles rows across all All(...) guards.
/// - MR10 P2-3 UX fixes in ResearchTreePanel, BattleTurnPanel (:terrain header dedup + (x,y) coords),
///   and MilitaryNativeBreakdownPanel (pre-air era context without fabricating defaults).
/// </summary>
public static class MR11SiegePanelsAndEvidenceTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR11-Siege-1: BattlefieldVisibility clears all 4 new siege fields for third parties while keeping participant values", () =>
        {
            const int width = 40;
            const int tile = 10 * width + 12;

            SiegeSummaryDto MakeSiege(ulong siegeGuid, ulong battleGuid, int besieger, int defender) => new()
            {
                SiegeGuid = siegeGuid,
                BattleGuid = battleGuid,
                SettlementGuid = 500UL,
                SettlementName = "Carthage",
                SiegeState = "WaitTurn",
                TileIndex = tile,
                Column = 12,
                Row = 10,
                BesiegerEmpireIndex = besieger,
                DefenderEmpireIndex = defender,
                ViewerRole = besieger == 2 || defender == 2 ? "Besieger" : "ThirdPartyVisible",
                IsVisibleToViewer = true,
                MilitiaFatigueStock = 25f,
                MilitiaFatigueNet = 15f,
                MilitiaFatigueMax = 67f,
                MilitiaFatigueMaxSpeedScaled = true,
                IsCityBreached = true,
                SiegeAssaultReason = "CityBreached",
                TurnsUntilMilitiaLoss = 3
            };

            var thirdPartyView = BuildBaseView(seat: 2, width: width, height: 30, turn: 120, frame: 500);
            thirdPartyView.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = tile,
                Column = 12,
                Row = 10,
                VisibilityState = "LiveVisible"
            });
            var activeSiege = MakeSiege(901UL, 9001UL, besieger: 0, defender: 1);
            var citySiege = MakeSiege(902UL, 9002UL, besieger: 0, defender: 1);
            thirdPartyView.Military.ActiveSieges.Add(activeSiege);
            thirdPartyView.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 500UL,
                Name = "Carthage",
                Status = "City",
                TileIndex = tile,
                ActiveSiege = citySiege
            });

            BattlefieldVisibility.Project(thirdPartyView);

            foreach (var row in new[] { thirdPartyView.Military.ActiveSieges.Single(), thirdPartyView.Settlements[0].ActiveSiege })
            {
                Assert(row.IsCityBreached == null &&
                       row.MilitiaFatigueMaxSpeedScaled == null &&
                       row.SiegeAssaultReason == null &&
                       row.TurnsUntilMilitiaLoss == null &&
                       row.MilitiaFatigueMax == null &&
                       row.MilitiaFatigueStock == null &&
                       row.MilitiaFatigueNet == null,
                    "Third-party projection must clear IsCityBreached, MilitiaFatigueMaxSpeedScaled, SiegeAssaultReason, TurnsUntilMilitiaLoss, and fatigue numbers.");
            }

            var participantView = BuildBaseView(seat: 0, width: width, height: 30, turn: 120, frame: 500);
            participantView.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = tile,
                Column = 12,
                Row = 10,
                VisibilityState = "LiveVisible"
            });
            var ownSiege = MakeSiege(901UL, 9001UL, besieger: 0, defender: 1);
            ownSiege.ViewerRole = "Besieger";
            participantView.Military.ActiveSieges.Add(ownSiege);
            BattlefieldVisibility.Project(participantView);

            var kept = participantView.Military.ActiveSieges.Single();
            Assert(kept.IsCityBreached == true &&
                   kept.MilitiaFatigueMaxSpeedScaled == true &&
                   kept.SiegeAssaultReason == "CityBreached" &&
                   kept.TurnsUntilMilitiaLoss == 3 &&
                   kept.MilitiaFatigueMax == 67f,
                "Participant projection must retain all 4 siege fields intact.");
        });

        run("MR11-Siege-2: Batch2PanelRendering.Siege renders Breached, speed-scaled 67, unknown cap, Net-gated ETA, SiegeAssaultReason, and CoastalSiege", () =>
        {
            var view = BuildBaseView(seat: 0, width: 40, height: 30, turn: 120, frame: 500);
            var fastSiege = new SiegeSummaryDto
            {
                SiegeGuid = 7701UL,
                BattleGuid = 8801UL,
                SettlementGuid = 501UL,
                SettlementName = "Tyre",
                SiegeState = "WaitTurn",
                TileIndex = 10 * 40 + 12,
                Column = 12,
                Row = 10,
                BesiegerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerRole = "Besieger",
                IsVisibleToViewer = true,
                SiegeDataSource = "Merged",
                MilitiaMaximumSize = 4f,
                CurrentMilitiaCount = 4,
                MilitiaFatigueStock = 25f,
                MilitiaFatigueNet = 15f,
                MilitiaFatigueMax = 67f,
                MilitiaFatigueMaxSpeedScaled = true,
                TurnsUntilMilitiaLoss = 3,
                IsCityBreached = true,
                SiegeAssaultReason = "CityBreached",
                CanLaunchAssault = true,
                CanLaunchSortie = false,
                SiegeEngineFailureFlags = "CoastalSiege"
            };
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 8801UL,
                BattleType = "Siege",
                BattleState = "Siege",
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 0, BattleState = "Siege", OwnContenderVerified = true }
            });

            string fastLine = EnginePanelInspector.FormatSiegeLine(fastSiege, view);
            Assert(fastLine.Contains("Breached=`True`", StringComparison.Ordinal) &&
                   fastLine.Contains("DefenderFatigue=`25/67`", StringComparison.Ordinal) &&
                   fastLine.Contains("[speed-scaled]", StringComparison.Ordinal) &&
                   fastLine.Contains("TurnsUntilMilitiaLoss=`3`", StringComparison.Ordinal) &&
                   fastLine.Contains("SiegeAssaultReason=`CityBreached`", StringComparison.Ordinal) &&
                   fastLine.Contains("SiegeEngineFailureFlags=`CoastalSiege`", StringComparison.Ordinal) &&
                   fastLine.Contains("water tiles skip siege engines", StringComparison.Ordinal) &&
                   fastLine.Contains("BestNavalTransportDefinition", StringComparison.Ordinal) &&
                   fastLine.Contains("militia/embarked/seafaring", StringComparison.Ordinal),
                $"Speed-scaled breached coastal siege line malformed:\n{fastLine}");

            // Speed-scaled cap must still print /67 even if SiegeDataSource and MilitiaMaximumSize are absent.
            fastSiege.SiegeDataSource = string.Empty;
            fastSiege.MilitiaMaximumSize = null;
            string bareScaled = EnginePanelInspector.FormatSiegeLine(fastSiege, view);
            Assert(bareScaled.Contains("DefenderFatigue=`25/67`", StringComparison.Ordinal) &&
                   bareScaled.Contains("[speed-scaled]", StringComparison.Ordinal),
                $"Speed-scaled siege line without SiegeDataSource must still show /67:\n{bareScaled}");

            // Null MilitiaFatigueMax must render unknown (never hardcoded 100).
            fastSiege.SiegeDataSource = "Merged";
            fastSiege.MilitiaFatigueMax = null;
            fastSiege.MilitiaFatigueMaxSpeedScaled = null;
            fastSiege.IsCityBreached = false;
            string unknownCap = EnginePanelInspector.FormatSiegeLine(fastSiege, view);
            Assert(unknownCap.Contains("DefenderFatigue=`25/unknown`", StringComparison.Ordinal) &&
                   unknownCap.Contains("Breached=`False`", StringComparison.Ordinal) &&
                   !unknownCap.Contains("/100", StringComparison.Ordinal) &&
                   !unknownCap.Contains("100%", StringComparison.Ordinal),
                $"Null MilitiaFatigueMax must render unknown without hardcoded 100:\n{unknownCap}");

            // TurnsUntilMilitiaLoss must be suppressed when Net is null, 0, or negative.
            foreach (float? badNet in new float?[] { null, 0f, -5f })
            {
                fastSiege.MilitiaFatigueNet = badNet;
                fastSiege.TurnsUntilMilitiaLoss = 4;
                string suppressed = EnginePanelInspector.FormatSiegeLine(fastSiege, view);
                Assert(!suppressed.Contains("TurnsUntilMilitiaLoss", StringComparison.Ordinal),
                    $"TurnsUntilMilitiaLoss must be omitted when Net={badNet}:\n{suppressed}");
            }

            // Null IsCityBreached prints Unknown; null SiegeAssaultReason omitted.
            fastSiege.IsCityBreached = null;
            fastSiege.SiegeAssaultReason = null;
            string unkBreach = EnginePanelInspector.FormatSiegeLine(fastSiege, view);
            Assert(unkBreach.Contains("Breached=`Unknown`", StringComparison.Ordinal) &&
                   !unkBreach.Contains("SiegeAssaultReason", StringComparison.Ordinal),
                $"Null IsCityBreached/SiegeAssaultReason malformed:\n{unkBreach}");

            // Third party must never render participant-only breach/reason/ETA/coastal details.
            var thirdParty = new SiegeSummaryDto
            {
                SiegeGuid = 0UL,
                BattleGuid = 0UL,
                SettlementGuid = 501UL,
                SettlementName = "Tyre",
                SiegeState = "WaitTurn",
                TileIndex = 10 * 40 + 12,
                Column = 12,
                Row = 10,
                BesiegerEmpireIndex = 1,
                DefenderEmpireIndex = 2,
                ViewerRole = "ThirdPartyVisible",
                IsVisibleToViewer = true,
                IsCityBreached = true,
                SiegeAssaultReason = "CityBreached",
                TurnsUntilMilitiaLoss = 3,
                SiegeEngineFailureFlags = "CoastalSiege"
            };
            string thirdLine = EnginePanelInspector.FormatSiegeLine(thirdParty, view);
            Assert(!thirdLine.Contains("Breached=", StringComparison.Ordinal) &&
                   !thirdLine.Contains("SiegeAssaultReason", StringComparison.Ordinal) &&
                   !thirdLine.Contains("TurnsUntilMilitiaLoss", StringComparison.Ordinal) &&
                   !thirdLine.Contains("CoastalSiege", StringComparison.Ordinal) &&
                   !thirdLine.Contains("BestNavalTransportDefinition", StringComparison.Ordinal),
                $"Third-party siege line leaked participant-only details:\n{thirdLine}");
        });

        run("MR11-Siege-3: ClosedSiegeEvidence rejects SiegeContinued(20), Besieged/ActiveSiege remnants, and null rows", () =>
        {
            const int width = 20;
            const int tile = 23;

            static EmpireCompleteHumanView BuildSiegeView(int frame, bool active, string state = "Siege")
            {
                var v = BuildBaseView(seat: 1, width: width, height: 10, turn: 55, frame: frame);
                v.Meta.IsAlive = true;
                v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1, IsSelf = true, IsAlive = true });
                v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 2, IsAlive = true });
                if (active)
                {
                    v.Military.ActiveBattles.Add(new BattleCompleteState
                    {
                        BattleGuid = 900UL,
                        BattleType = "Siege",
                        BattleState = state,
                        AttackerEmpireIndex = 1,
                        DefenderEmpireIndex = 2,
                        AttackerMainArmyGuid = 700UL,
                        ViewerBattleSlot = 0,
                        ViewerTurn = new BattleViewerTurnDto
                        {
                            EmpireIndex = 1,
                            BattleState = state,
                            OwnContenderVerified = true,
                            ViewerRole = "Attacker",
                            OwnGroupRole = "Attacker"
                        }
                    });
                    v.Military.ActiveSieges.Add(new SiegeSummaryDto
                    {
                        BattleGuid = 900UL,
                        SiegeGuid = 901UL,
                        ViewerRole = "Besieger",
                        BesiegerEmpireIndex = 1,
                        DefenderEmpireIndex = 2,
                        TileIndex = tile,
                        Column = tile % width,
                        Row = tile / width,
                        SettlementGuid = 4040UL,
                        SiegeState = "WaitTurn",
                        CanLaunchAssault = true,
                        WaitingForBesiegerFirstAction = false
                    });
                }
                return v;
            }

            static TurnNotificationDto PutPayload(TurnNotificationDto n, string key, object val)
            {
                n.Payload[key] = val;
                n.Fields[key] = Convert.ToString(val, CultureInfo.InvariantCulture)!;
                return n;
            }

            static EmpireCompleteHumanView BuildClosedAfter(string victoryType = "Extermination", string? cityFlags = null, SiegeSummaryDto? remnantSiege = null, string? aftermathBattleState = null)
            {
                var after = BuildSiegeView(frame: 505, active: false);
                after.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 4040UL,
                    Name = "CapturedCity",
                    TileIndex = tile,
                    CityFlags = cityFlags,
                    ActiveSiege = remnantSiege
                });
                var aftermath = new TurnNotificationDto
                {
                    NotificationId = 801,
                    Category = "BattleAftermath",
                    DataType = "BattleAftermathNotificationData",
                    ViewerEmpireIndex = 1,
                    Turn = 55,
                    ObservedAtTurn = 55,
                    FirstSeenTurn = 55,
                    IsNewThisTurn = true,
                    PayloadComplete = true,
                    Summary = "Battle aftermath"
                };
                PutPayload(aftermath, "BattleGUID", 900UL);
                PutPayload(aftermath, "AttackerEmpireIndex", 1);
                PutPayload(aftermath, "DefenderEmpireIndex", 2);
                PutPayload(aftermath, "OwnGroupRole", "Attacker");
                PutPayload(aftermath, "AttackerResult", "Victory");
                PutPayload(aftermath, "AttackerUnits", 2);
                PutPayload(aftermath, "AttackerDeadUnits", 0);
                PutPayload(aftermath, "VictoryType", victoryType);
                PutPayload(aftermath, "NumberOfRounds", 1);
                PutPayload(aftermath, "WasSiege", true);
                PutPayload(aftermath, "WasAmbush", false);
                if (aftermathBattleState != null)
                    PutPayload(aftermath, "BattleState", aftermathBattleState);
                after.EventsAndNotifications.RecentNotifications.Add(aftermath);

                var cityNotice = new TurnNotificationDto
                {
                    NotificationId = 802,
                    Category = "CityOwnerChanged",
                    DataType = "CityOwnerChangedNotificationData",
                    ViewerEmpireIndex = 1,
                    Turn = 55,
                    ObservedAtTurn = 55,
                    FirstSeenTurn = 55,
                    IsNewThisTurn = true
                };
                PutPayload(cityNotice, "CityGUID", 4040UL);
                PutPayload(cityNotice, "NewEmpireIndex", 1);
                PutPayload(cityNotice, "TileIndex", tile);
                after.EventsAndNotifications.RecentNotifications.Add(cityNotice);
                after.EventsAndNotifications.NotificationCount = after.EventsAndNotifications.RecentNotifications.Count;
                return after;
            }

            var cmd = new GameActionCommandDto
            {
                ActionId = "siege-assault-1",
                ActionType = "manage_siege",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "900", ["decision"] = "assault" }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "siege-assault-1",
                ActionType = "manage_siege",
                Succeeded = true,
                OrderType = "OrderBattleLaunchCityAssault",
                OrderResponse = "Valid",
                PostOrderResponse = "Valid",
                PostOrderResponseValue = 1
            };

            var before = BuildSiegeView(frame: 500, active: true);
            var cleanAfter = BuildClosedAfter();
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, cleanAfter).Outcome == OrderOutcomeKind.Applied,
                "Clean closed siege assault capture must verify Applied.");

            // (a) Before state already SiegeContinued(20).
            var beforeContinued = BuildSiegeView(frame: 500, active: true, state: "SiegeContinued");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, beforeContinued, cleanAfter).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "ClosedSiegeEvidence must reject before.BattleState == SiegeContinued.");

            // (b) After still contains SiegeContinued battle marker at same tile (even BattleGuid=0).
            var afterContinuedMarker = BuildClosedAfter();
            afterContinuedMarker.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 0UL,
                BattleType = "Siege",
                BattleState = "SiegeContinued",
                BattleTileIndex = tile
            });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterContinuedMarker).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "ClosedSiegeEvidence must reject SiegeContinued battle on the siege tile.");

            // (c) Captured city still carries Besieged CityFlag.
            var afterBesieged = BuildClosedAfter(cityFlags: "Captured, Besieged");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterBesieged).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "ClosedSiegeEvidence must reject captured city still carrying CityFlags=Besieged.");

            // (d) Captured city still carries ActiveSiege remnant.
            var afterRemnantSiege = BuildClosedAfter(remnantSiege: new SiegeSummaryDto { SiegeGuid = 901UL, BattleGuid = 900UL, TileIndex = tile });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterRemnantSiege).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "ClosedSiegeEvidence must reject captured city still carrying ActiveSiege.");

            // (e) Aftermath notification signals SiegeContinued.
            var afterNotifContinued = BuildClosedAfter(aftermathBattleState: "SiegeContinued");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterNotifContinued).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "ClosedSiegeEvidence must reject BattleAftermath carrying BattleState=SiegeContinued.");
            var afterVictoryContinued = BuildClosedAfter(victoryType: "SiegeContinued");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterVictoryContinued).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "ClosedSiegeEvidence must reject BattleAftermath carrying VictoryType=SiegeContinued.");

            // (f) Null row in ActiveBattles or ActiveSieges fails closed.
            var afterNullBattle = BuildClosedAfter();
            afterNullBattle.Military.ActiveBattles.Add(null!);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterNullBattle).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "ClosedSiegeEvidence must fail closed on null ActiveBattles row.");
            var afterNullSiege = BuildClosedAfter();
            afterNullSiege.Military.ActiveSieges.Add(null!);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterNullSiege).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "ClosedSiegeEvidence must fail closed on null ActiveSieges row.");
        });

        run("MR11-P2-4: BattleOrderEvidence fails closed on null ActiveBattles rows across all absence guards", () =>
        {
            var before = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 350);
            before.Meta.IsAlive = true;
            before.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 5064UL,
                BattleState = "Confirmation",
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 2,
                AttackerConfirmationReady = false,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    BattleState = "Confirmation",
                    OwnContenderVerified = true,
                    OwnConfirmationReady = false,
                    OwnGroupRole = "Attacker",
                    ViewerRole = "Attacker"
                }
            });

            EmpireCompleteHumanView MakeAfter(bool includeNullBattle)
            {
                var after = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 351);
                after.Meta.IsAlive = true;
                if (includeNullBattle)
                    after.Military.ActiveBattles.Add(null!);
                var notice = new TurnNotificationDto
                {
                    NotificationId = 901,
                    Category = "BattleAftermath",
                    DataType = "BattleAftermathNotificationData",
                    ViewerEmpireIndex = 0,
                    Turn = 93,
                    ObservedAtTurn = 93,
                    FirstSeenTurn = 93,
                    IsNewThisTurn = true,
                    PayloadComplete = true,
                    Summary = "Battle aftermath"
                };
                notice.Payload["BattleGUID"] = 5064UL;
                notice.Fields["BattleGUID"] = "5064";
                notice.Payload["AttackerEmpireIndex"] = 0;
                notice.Fields["AttackerEmpireIndex"] = "0";
                notice.Payload["DefenderEmpireIndex"] = 2;
                notice.Fields["DefenderEmpireIndex"] = "2";
                notice.Payload["OwnGroupRole"] = "Attacker";
                notice.Fields["OwnGroupRole"] = "Attacker";
                notice.Payload["AttackerResult"] = "Victory";
                notice.Fields["AttackerResult"] = "Victory";
                notice.Payload["AttackerUnits"] = 1;
                notice.Fields["AttackerUnits"] = "1";
                notice.Payload["AttackerDeadUnits"] = 0;
                notice.Fields["AttackerDeadUnits"] = "0";
                notice.Payload["VictoryType"] = "Elimination";
                notice.Fields["VictoryType"] = "Elimination";
                notice.Payload["NumberOfRounds"] = 1;
                notice.Fields["NumberOfRounds"] = "1";
                notice.Payload["WasSiege"] = false;
                notice.Fields["WasSiege"] = "False";
                notice.Payload["WasAmbush"] = false;
                notice.Fields["WasAmbush"] = "False";
                after.EventsAndNotifications.RecentNotifications.Add(notice);
                after.EventsAndNotifications.NotificationCount = 1;
                return after;
            }

            var cmd = new GameActionCommandDto
            {
                ActionId = "cfm-1",
                ActionType = "confirm_battle",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "5064" }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "cfm-1",
                ActionType = "confirm_battle",
                OrderType = "OrderBattleConfirmation",
                Succeeded = true,
                OrderResponse = "Valid",
                PostOrderResponse = "Valid",
                PostOrderResponseValue = 1
            };

            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, MakeAfter(includeNullBattle: false)).Outcome == OrderOutcomeKind.Applied,
                "confirm_battle closure with clean empty ActiveBattles must verify Applied.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, MakeAfter(includeNullBattle: true)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "confirm_battle closure must fail closed when ActiveBattles contains null.");

            string src = File.ReadAllText(Path.Combine(FindRepoRoot(), "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BattleOrderEvidence.cs".Replace('/', Path.DirectorySeparatorChar)));
            Assert(!Regex.IsMatch(src, @"Any\s*\(\s*b\s*=>\s*b\?\.\s*BattleGuid\s*==\s*id\s*\)\s*==\s*false"),
                "BattleOrderEvidence.cs must not contain Any(b => b?.BattleGuid == id) == false.");
            int allCount = Regex.Matches(src, @"All\s*\(\s*b\s*=>\s*b\s*!=\s*null\s*&&\s*b\.BattleGuid\s*!=\s*id\s*\)\s*==\s*true").Count;
            Assert(allCount >= 7, $"Expected >= 7 fail-closed All(b != null && b.BattleGuid != id) == true guards in BattleOrderEvidence.cs, found {allCount}.");
        });

        run("MR11-P2-3: ResearchTreePanel fallback Counts note & single Frame=, BattleTurnPanel :terrain dedup & (x,y), MilitaryNativeBreakdownPanel Era-3 context", () =>
        {
            // (a) ResearchTreePanel: deduplicated Frame= on sidecar, plus Counts note in fallback mode.
            var techView = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 75);
            techView.EraAndCulture = new EraAndCultureState { CurrentEraIndex = 2, CurrentEraName = "Classical Era" };
            techView.Technology = new TechnologyCompleteState
            {
                CompletedCount = 1,
                AvailableCount = 2,
                QueueObserved = true,
                Queue = new List<QueuedTechnologyDto>
                {
                    new() { QueueIndex = 0, DefinitionName = "Technology_Era2_Conquest", LocalizedName = "Conquest", EraIndex = 2 }
                },
                AllTechnologies = new List<TechnologyNodeDto>
                {
                    new() { DefinitionName = "Technology_Era1_Carpentry", EraIndex = 1, State = "Completed" },
                    new() { DefinitionName = "Technology_Era2_Conquest", EraIndex = 2, State = "Available", IsInQueue = true },
                    new() { DefinitionName = "Technology_Era2_Philosophy", EraIndex = 2, State = "Available", IsInQueue = false },
                    new() { DefinitionName = "Technology_Era3_Chivalry", EraIndex = 3, State = "LockedByTechnology" }
                }
            };
            var tree = new AllTechnologiesSnapshotDto
            {
                GameId = techView.Meta.GameId,
                LoadId = techView.Meta.LoadId,
                Turn = techView.Meta.Turn,
                EmpireIndex = techView.Meta.EmpireIndex,
                SandboxFrame = techView.Meta.SandboxFrame,
                Technologies = new List<TechnologyTreeNodeDto>
                {
                    new() { DefinitionName = "Technology_Era1_Carpentry", EraIndex = 1, State = "Completed", IndexInQueue = -1 },
                    new() { DefinitionName = "Technology_Era2_Conquest", EraIndex = 2, State = "Available", IndexInQueue = 0 },
                    new() { DefinitionName = "Technology_Era2_Philosophy", EraIndex = 2, State = "Available", IndexInQueue = -1 },
                    new() { DefinitionName = "Technology_Era3_Chivalry", EraIndex = 3, State = "LockedByTechnology", IndexInQueue = 1 }
                }
            };

            string sidecarText = EnginePanelInspector.FormatTechTreePanel(techView, tree, EnginePanelInspector.TechTreeSidecarFileName);
            Assert(CountOccurrences(sidecarText, "Frame=") == 1 &&
                   sidecarText.Contains("PinnedSidecar:", StringComparison.Ordinal) &&
                   sidecarText.Contains("Frame=75", StringComparison.Ordinal),
                $"Sidecar research:tree must print Frame= exactly once:\n{sidecarText}");
            string liveText = EnginePanelInspector.FormatTechTreePanel(techView, tree);
            Assert(CountOccurrences(liveText, "Frame=") == 1,
                $"Live research:tree must keep Frame= exactly once:\n{liveText}");

            string fallbackText = EnginePanelInspector.FormatOfflineTechTreeFallback(techView);
            Assert(fallbackText.Contains("- Counts note: Available=2 (1 unqueued + 1 also queued) vs Queued=1 (entries carrying [Q#i]; Queued overlaps Available/Locked and is not added to Total=4).", StringComparison.Ordinal),
                $"Offline research fallback must explain Available vs Queued overlap:\n{fallbackText}");

            var summaryOnlyView = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 75);
            summaryOnlyView.Technology = new TechnologyCompleteState { AvailableCount = 2, QueueObserved = false };
            string summaryOnlyText = EnginePanelInspector.FormatOfflineTechTreeFallback(summaryOnlyView);
            Assert(summaryOnlyText.Contains("- Counts note: Queued lists entries carrying [Q#i]", StringComparison.Ordinal) &&
                   !summaryOnlyText.Contains("Queued=0", StringComparison.Ordinal),
                $"Unobserved queue fallback must keep Counts note without claiming Queued=0:\n{summaryOnlyText}");

            // (b) BattleTurnPanel: :terrain omits duplicated battle header block and includes (x,y) beside tile=<idx>.
            var battleView = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 42);
            int t1 = 10 * 40 + 12;
            battleView.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = t1,
                Column = 12,
                Row = 10,
                TerrainType = "TerrainType_Grassland",
                Elevation = 2,
                VisibilityState = "LiveVisible"
            });
            battleView.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 81001UL,
                BattleType = "Field",
                BattleState = "ContenderRound",
                IsAmbush = false,
                BattleArenaConfigKind = "Ground",
                CurrentRound = 1,
                MaximumRoundCount = 12,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                BattleTileIndex = t1,
                BattleColumn = 12,
                BattleRow = 10,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    BattleState = "ContenderRound",
                    PlayerControlEnabled = true,
                    OwnContenderVerified = true,
                    OwnGroupRole = "Attacker",
                    ForceAIControl = false,
                    AutoDeploy = false,
                    CanSetAiControlNow = true,
                    CanSetAutoDeployNow = true,
                    VisibleArenaTiles = new List<int> { t1 }
                },
                VisibleTileTerrainTags = new List<BattleTileTerrainTagDto>
                {
                    new() { TileIndex = t1, RawTileTypeFlags = 6, Tags = new List<string> { "River", "Forest" } }
                },
                Report = new BattleReportDto { Available = true, RoundCount = 1, IsAmbush = false, Units = new List<BattleReportUnitDto>() }
            });
            string terrain = EnginePanelInspector.InspectPanel(battleView, "military", "battle:81001:terrain");
            Assert(terrain.Contains("## Battle 81001", StringComparison.Ordinal) &&
                   terrain.Contains("Current leaders: attacking E0, defending E1.", StringComparison.Ordinal) &&
                   terrain.Contains($"tile={t1} (12,10):River+Forest", StringComparison.Ordinal) &&
                   !terrain.Contains("Current tactical OwnRole=", StringComparison.Ordinal) &&
                   !terrain.Contains("Current live toggles |", StringComparison.Ordinal) &&
                   !terrain.Contains("AllowedControls (permission flags", StringComparison.Ordinal) &&
                   !terrain.Contains("Engine instant resolution=", StringComparison.Ordinal),
                $"battle:<id>:terrain must dedup status header and emit (x,y) beside tile=<idx>:\n{terrain}");
            Assert(EnginePanelInspector.FormatOptionalBattleTileTerrainHints(battleView.Military.ActiveBattles[0]).Contains($"tile={t1}:River+Forest", StringComparison.Ordinal),
                "1-arg FormatOptionalBattleTileTerrainHints must preserve tile=<idx> without coords when view is null.");

            // (c) MilitaryNativeBreakdownPanel: pre-air era context when Era < Industrial and 0 airfields/silos.
            var era3View = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 42);
            era3View.EraAndCulture = new EraAndCultureState { CurrentEraIndex = 3, CurrentEraName = "Medieval Era" };
            string era3Text = EnginePanelInspector.FormatAirInfrastructureCounts(era3View);
            Assert(era3Text == "Aerodromes=`0` (pre-air era / none built), AirportSpawnSites=`0` (pre-air era / none built)",
                $"Era 3 with 0 airfields/silos must include pre-air era context: '{era3Text}'");

            var era0Observed = BuildBaseView(seat: 0, width: 40, height: 30, turn: 5, frame: 10);
            era0Observed.EraAndCulture = new EraAndCultureState { CurrentEraIndex = 0, CurrentEraName = "Neolithic Era" };
            Assert(EnginePanelInspector.FormatAirInfrastructureCounts(era0Observed).Contains("pre-air era / none built", StringComparison.Ordinal),
                "Observed Era 0 with CurrentEraName must include pre-air era context.");

            var eraDefault = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 42);
            Assert(EnginePanelInspector.FormatAirInfrastructureCounts(eraDefault) == "Aerodromes=`0` (none built), AirportSpawnSites=`0` (none built)",
                "Unpopulated default EraAndCultureState must not fabricate pre-air era label.");

            var era5View = BuildBaseView(seat: 0, width: 40, height: 30, turn: 200, frame: 42);
            era5View.EraAndCulture = new EraAndCultureState { CurrentEraIndex = 5, CurrentEraName = "Industrial Era" };
            Assert(EnginePanelInspector.FormatAirInfrastructureCounts(era5View) == "Aerodromes=`0` (none built), AirportSpawnSites=`0` (none built)",
                "Era 5 Industrial must not be labeled pre-air era.");

            var era3WithSilo = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 42);
            era3WithSilo.EraAndCulture = new EraAndCultureState { CurrentEraIndex = 3, CurrentEraName = "Medieval Era" };
            era3WithSilo.Military.MissileSiloTileIndices.Add(969);
            Assert(EnginePanelInspector.FormatAirInfrastructureCounts(era3WithSilo) == "Aerodromes=`0` (none built), AirportSpawnSites=`0` (none built)",
                "Era 3 with non-zero silo count must not say pre-air era.");

            var era3NullSilos = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 42);
            era3NullSilos.EraAndCulture = new EraAndCultureState { CurrentEraIndex = 3, CurrentEraName = "Medieval Era" };
            era3NullSilos.Military.MissileSiloTileIndices = null!;
            Assert(EnginePanelInspector.FormatAirInfrastructureCounts(era3NullSilos) == "Aerodromes=`0` (none built), AirportSpawnSites=`0` (none built)",
                "Era 3 with unobserved MissileSiloTileIndices must fail closed without pre-air era claim.");

            var era3Unlocked = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 42);
            era3Unlocked.EraAndCulture = new EraAndCultureState { CurrentEraIndex = 3, CurrentEraName = "Medieval Era" };
            era3Unlocked.Technology.AllTechnologies.Add(new TechnologyNodeDto
            {
                DefinitionName = "Technology_Era5_15",
                EraIndex = 5,
                State = "Completed",
                UnlockedConstructibles = new List<string> { "Extension_Base_Airfield" }
            });
            Assert(EnginePanelInspector.FormatAirInfrastructureCounts(era3Unlocked) == "Aerodromes=`0` (none built), AirportSpawnSites=`0` (none built)",
                "Completed airfield tech must suppress pre-air era label even if era index < 5.");
        });

        run("MR11-Hygiene: All MR-11 Beta files stay <= 950 lines", () =>
        {
            string root = FindRepoRoot();
            string[] files =
            {
                "src/PlayerScope/BridgeGuard/BattlefieldVisibility.cs",
                "src/HumankindArena.CliHost/Panels/Batch2PanelRendering.Siege.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/ClosedSiegeEvidence.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BattleOrderEvidence.cs",
                "src/HumankindArena.CliHost/Panels/ResearchTreePanel.cs",
                "src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs",
                "src/HumankindArena.CliHost/Panels/MilitaryNativeBreakdownPanel.cs",
                "src/HumankindArena.Orchestrator/Tests/MR11SiegePanelsAndEvidenceTests.cs"
            };
            foreach (string rel in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing file: {rel}");
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount > 0 && lineCount <= 950, $"{rel} has {lineCount} lines (> 950).");
            }
        });
    }

    private static int CountOccurrences(string text, string token)
    {
        int count = 0;
        int idx = 0;
        while ((idx = text.IndexOf(token, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += token.Length;
        }
        return count;
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int width, int height, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "mr11-game",
            LoadId = "mr11-load",
            Turn = turn,
            EmpireIndex = seat,
            SandboxFrame = frame,
            WorldWidth = width,
            WorldHeight = height,
            BridgeVersion = "0.6.20"
        },
        Map = new MapVisionState { TotalWorldTiles = width * height },
        Economy = new EconomyAndResourcesState(),
        EraAndCulture = new EraAndCultureState(),
        Religion = new ReligionCompleteState(),
        Technology = new TechnologyCompleteState(),
        Military = new MilitaryCompleteState(),
        Settlements = new List<SettlementCompleteState>(),
        Diplomacy = new DiplomacyCompleteState()
    };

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

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR11 assertion failed: " + message);
    }
}
