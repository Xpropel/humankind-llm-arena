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

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-23r2 Diplomacy / Battle Aftermath closure suite (diplo-era-eng, #939):
    /// - SR23r2-DE-1 (E07): Initiator E1 sees IL-verified allow_ally text (targets counterparty E3,
    ///   no third-party vassal/ally parameter) and request-only receipt with zero private draft leak.
    /// - SR23r2-DE-2 (E07): Counterparty E3 with ForcedOtherToSurrenderProposition (Winner=3, Loser=1,
    ///   EmpireToFill=3, ReceivesEdits=true) mounts surrender_terms; ReceivesEdits=false stays read-only;
    ///   third-party vassal E2 sees zero SurrenderProposition.
    /// - SR23r2-DE-3 (E13): Open retreat receipt emits RetreatInitiated / Aftermath=unverified without
    ///   claiming completion, pin dismissal, or turn release.
    /// - SR23r2-DE-4 (E13): RetainedBattleResults distinguishes pending vs not_pending_in_current_view
    ///   AckPin without claiming dismissed; PlayerMissionReports separates pin dismissal from
    ///   OrderBattleResultAcknowledge and BarrierRelease; StateDiffVerifier vs TacticalReceipt tags stay distinct.
    /// - SR23r2-DE-5: Line caps, uniform EOL, zero BOM, and zero secrets across SR-23r2 diplo-era-eng files.
    /// </summary>
    public static class SR23r2DiploAftermathTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR23r2-DE-1 (E07): Initiator E1 sees IL-true allow_ally semantics and request-only receipt", () =>
            {
                var before = BuildWarView(viewer: 1, peer: 3, turn: 357, frame: 390);
                var after = BuildWarView(viewer: 1, peer: 3, turn: 357, frame: 394);
                before.Diplomacy.MajorRelations[0].AvailableActions.Add(new DiplomaticActionOptionDto
                {
                    Action = "AllowToForceOtherToSurrenderToAlly", IsAvailable = true, CanAfford = true, FailureFlags = "None"
                });

                string panel = EnginePanelInspector.InspectPanel(before, "diplomacy", "3");
                Assert(panel.Contains("takes no third-party ally/vassal ID", StringComparison.Ordinal) &&
                       panel.Contains("Winner=E3, Loser=YOU, EmpireToFill=E3", StringComparison.Ordinal) &&
                       panel.Contains("does not grant an editor to a third-party vassal/ally", StringComparison.Ordinal),
                    "Initiator diplomacy panel must report exact IL semantics for allow_ally:\n" + panel);

                var cmd = new GameActionCommandDto
                {
                    ActionId = "sr23r2-allow-ally",
                    ActionType = "configure_surrender_terms",
                    Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "3", ["op"] = "allow_ally" }
                };
                var ticket = new GameActionResultDto { Succeeded = true, OrderType = "OrderDiplomaticAction", OrderResponse = "Valid", PostOrderResponse = "Valid" };
                var (outcome, fb) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, after);
                Assert(outcome == OrderOutcomeKind.PendingOrUnverified &&
                       fb.Contains("AllowToForceOtherToSurrenderToAlly requested", StringComparison.Ordinal) &&
                       fb.Contains("targets E3 directly", StringComparison.Ordinal) &&
                       !fb.Contains("243.75", StringComparison.Ordinal),
                    $"Initiator allow_ally receipt mismatch: {outcome} | {fb}");
            });

            run("SR23r2-DE-2 (E07): Counterparty E3 mounts ForcedOtherToSurrenderProposition; vassal E2 sees none", () =>
            {
                var targetView = BuildWarView(viewer: 3, peer: 1, turn: 357, frame: 448);
                targetView.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto
                {
                    OfferReference = "ref-e3-forced",
                    WinnerEmpireIndex = 3,
                    LoserEmpireIndex = 1,
                    EmpireToFill = 3,
                    EditorSlot = "ForcedOtherToSurrenderProposition",
                    ReceivesEdits = true,
                    Status = "None",
                    IncludedTermsComplete = true,
                    SubmissionWarCostExact = 243.75m
                });
                var (avail, reason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("surrender_terms", targetView);
                Assert(avail && reason == "ActiveSurrenderProposition",
                    $"Target seat E3 must mount surrender_terms on ForcedOtherToSurrenderProposition, got {avail}/{reason}");
                Assert(DiplomaticViewerRules.CanReadSurrender(3, 3, 1, 3, "None") &&
                       !DiplomaticViewerRules.CanReadSurrender(1, 3, 1, 3, "None") &&
                       !DiplomaticViewerRules.CanReadSurrender(2, 3, 1, 3, "None"),
                    "CanReadSurrender must expose draft only to editor E3 (never E1 or vassal E2).");

                var lockedView = BuildWarView(viewer: 3, peer: 1, turn: 357, frame: 449);
                lockedView.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto
                {
                    OfferReference = "ref-e3-forced-ro",
                    WinnerEmpireIndex = 3,
                    LoserEmpireIndex = 1,
                    EmpireToFill = 3,
                    EditorSlot = "ForcedOtherToSurrenderProposition",
                    ReceivesEdits = false,
                    Status = "None",
                    IncludedTermsComplete = true
                });
                var sel = new SurrenderSelection { Other = 1, Op = "force" };
                Assert(sel.Check(lockedView)?.Contains("other draft", StringComparison.OrdinalIgnoreCase) == true,
                    "When ReceivesEdits=false, forced slot must stay read-only.");
            });

            run("SR23r2-DE-3 (E13): Initiated retreat receipt stays explicitly RetreatInitiated / Aftermath=unverified", () =>
            {
                var before = BuildBattleView(turn: 358, frame: 510, state: "ContenderRound", round: 1, retreatInProgress: false);
                var after = BuildBattleView(turn: 358, frame: 520, state: "ContenderRound", round: 1, retreatInProgress: true);
                var cmd = new GameActionCommandDto
                {
                    ActionId = "sr23r2-retreat-46096",
                    ActionType = "retreat_battle",
                    Parameters = new Dictionary<string, string> { ["battleGuid"] = "46096" }
                };
                var ticket = new GameActionResultDto
                {
                    ActionId = "sr23r2-retreat-46096",
                    ActionType = "retreat_battle",
                    OrderType = "OrderBattleRetreat",
                    Succeeded = true,
                    OrderResponse = "Valid",
                    PostOrderResponse = "Valid",
                    PostOrderResponseValue = 1
                };
                var (outcome, fb) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);
                Assert(outcome == OrderOutcomeKind.Applied &&
                       fb.Contains("started withdrawing from battle 46096", StringComparison.Ordinal) &&
                       fb.Contains("[Stage=RetreatInitiated; Aftermath=unverified; ReportPin=pending_check; AckOrder=not_issued; TurnRelease=separate]", StringComparison.Ordinal),
                    $"Initiated retreat receipt missing 5-stage tag: {outcome} | {fb}");
            });

            run("SR23r2-DE-4 (E13): RetainedBattleResults, PlayerMissionReports, PinDismissed, and BattleResultAcknowledged stay distinct", () =>
            {
                var view = BuildBattleView(turn: 96, frame: 1077, state: "Result", round: 12, retreatInProgress: false);
                view.Military.ActiveBattles.Clear();
                view.Military.RetainedBattleResults.Add(new RetainedBattleResult
                {
                    BattleGuid = 5064UL,
                    NotificationId = 12,
                    ObservedAtTurn = 95,
                    ObservedAtFrame = 1050,
                    ViewerEmpireIndex = 0,
                    GameId = "sr23r2-g",
                    LoadId = "sr23r2-l",
                    OwnGroupRole = "Defender",
                    VictoryType = "Attrition",
                    GroupResult = "Victory",
                    NumberOfRounds = 12,
                    WasSiege = true,
                    WasAmbush = false,
                    NumberOfOwnUnits = 6
                });
                string detailNoPin = EnginePanelInspector.InspectPanel(view, "military", "battle:5064");
                Assert(detailNoPin.Contains("[Source=ArchivedAftermath; AckPin=not_pending_in_current_view]", StringComparison.Ordinal) &&
                       !detailNoPin.Contains("dismissed", StringComparison.OrdinalIgnoreCase),
                    "Archived aftermath without pending pin must not claim dismissed:\n" + detailNoPin);

                string token = new string('A', 64);
                view.EventsAndNotifications.NotificationCount = 1;
                view.EventsAndNotifications.UnreadableNotificationCount = 0;
                view.EventsAndNotifications.NotificationsTruncated = false;
                view.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
                {
                    NotificationId = 12,
                    ViewerEmpireIndex = 0,
                    ObservedAtTurn = 96,
                    FirstSeenTurn = 96,
                    IsNewThisTurn = true,
                    Category = "BattleAftermath",
                    DataType = "BattleAftermathNotificationData",
                    Status = "None",
                    Flags = "None",
                    Fields = new Dictionary<string, string>
                    {
                        ["BattleGUID"] = "5064", ["AttackerEmpireIndex"] = "2", ["DefenderEmpireIndex"] = "0",
                        ["DefenderResult"] = "Victory", ["VictoryType"] = "Attrition",
                        ["NumberOfRounds"] = "12", ["WasSiege"] = "True", ["WasAmbush"] = "False",
                        ["DefenderUnits"] = "6", ["DefenderDeadUnits"] = "1"
                    },
                    Payload = new Dictionary<string, object>()
                });
                view.Military.ReportAcknowledgements.Add(new PendingReportAck
                {
                    Viewer = 0, Turn = 96, ResultBattleGuid = 5064UL, Phase = "None",
                    ReportId = token, OwnParticipationVerified = true, Action = BattlePin.Action
                });
                string reportsPanel = PlayerMissionReports.Panel(view);
                Assert(reportsPanel.Contains("Dismiss your result pin for battle 5064 (notification Phase=None; dismisses notification pin only, distinct from OrderBattleResultAcknowledge and BarrierRelease)", StringComparison.Ordinal),
                    "PlayerMissionReports must distinguish pin dismissal from OrderBattleResultAcknowledge and BarrierRelease:\n" + reportsPanel);

                var afterDismiss = BuildBattleView(turn: 96, frame: 1080, state: "Result", round: 12, retreatInProgress: false);
                afterDismiss.Military.ActiveBattles.Clear();
                afterDismiss.EventsAndNotifications.NotificationCount = 1;
                afterDismiss.EventsAndNotifications.UnreadableNotificationCount = 0;
                afterDismiss.EventsAndNotifications.NotificationsTruncated = false;
                afterDismiss.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
                {
                    NotificationId = 12, ViewerEmpireIndex = 0, ObservedAtTurn = 96, FirstSeenTurn = 96,
                    IsNewThisTurn = true, Category = "BattleAftermath", DataType = "BattleAftermathNotificationData",
                    Status = "Dismissed", Flags = "None",
                    Fields = new Dictionary<string, string>(view.EventsAndNotifications.RecentNotifications[0].Fields),
                    Payload = new Dictionary<string, object>()
                });
                var pinCmd = new GameActionCommandDto { ActionId = "sr23r2-pin", ActionType = BattlePin.Action, Parameters = new Dictionary<string, string> { ["reportId"] = token } };
                var pinRes = new GameActionResultDto { ActionId = "sr23r2-pin", ActionType = BattlePin.Action, OrderType = "OrderChangeNotificationStatus", Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid" };
                var (pinOut, pinMsg) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, pinCmd, pinRes, view, afterDismiss);
                Assert(pinOut == OrderOutcomeKind.Applied &&
                       pinMsg.Contains("[Stage=PinDismissed; DistinctFrom=OrderBattleResultAcknowledge,TurnRelease]", StringComparison.Ordinal),
                    $"Pin dismissal receipt mismatch: {pinOut} | {pinMsg}");

                var bBefore = BuildBattleView(turn: 96, frame: 1081, state: "ResultAcknowledge", round: 12, retreatInProgress: false);
                bBefore.Military.ActiveBattles[0].ViewerTurn!.CanAcknowledgeResultNow = true;
                bBefore.Military.ActiveBattles[0].ViewerTurn!.HasAcknowledgedPhase = false;
                bBefore.Military.ActiveBattles[0].ViewerTurn!.NativeResultPresentationActive = false;
                var bAfter = BuildBattleView(turn: 96, frame: 1085, state: "ResultAcknowledge", round: 12, retreatInProgress: false);
                bAfter.Military.ActiveBattles.Clear();
                var ackCmd = new GameActionCommandDto { ActionId = "sr23r2-ack", ActionType = "acknowledge_battle_result", Parameters = new Dictionary<string, string> { ["battleGuid"] = "46096" } };
                var ackRes = new GameActionResultDto { ActionId = "sr23r2-ack", ActionType = "acknowledge_battle_result", OrderType = "OrderBattleResultAcknowledge", Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1 };
                var (ackOut, ackMsg) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, ackCmd, ackRes, bBefore, bAfter);
                Assert(ackOut == OrderOutcomeKind.Applied &&
                       ackMsg.Contains("[Stage=BattleResultAcknowledged; DistinctFrom=ack_battle_aftermath,TurnRelease]", StringComparison.Ordinal),
                    $"BattleResultAcknowledged receipt mismatch: {ackOut} | {ackMsg}");
            });

            run("SR23r2-DE-5: Line caps, EOL parity, zero BOM, and zero secrets on SR-23r2 diplo-era-eng files", () =>
            {
                string root = FindRepoRoot();
                var targets = new (string Rel, int MaxLines, bool ExpectCrlf)[]
                {
                    ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", 945, true),
                    ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SurrenderEvidence.cs", 500, false),
                    ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/OwnRetreatReceipt.cs", 500, false),
                    ("src/HumankindArena.CliHost/Panels/RetainedBattleResults.cs", 500, false),
                    ("src/HumankindArena.CliHost/Panels/PlayerMissionReports.cs", 500, false),
                    ("src/HumankindArena.Orchestrator/Tools/Simulation/StateDiffVerifier.cs", 980, false),
                    ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/TacticalReceipt.cs", 600, false),
                    ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BattleOrderEvidence.cs", 500, false),
                    ("src/HumankindArena.Orchestrator/Tests/SR23DiploEraPatchTests.cs", 350, false),
                    ("src/HumankindArena.Orchestrator/Tests/SR23r2DiploAftermathTests.cs", 350, false)
                };
                var secret = new Regex(@"sk-" + @"st-");
                foreach (var (rel, maxLines, expectCrlf) in targets)
                {
                    byte[] raw = File.ReadAllBytes(Path.Combine(root, rel));
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " has UTF-8 BOM.");
                    string txt = Utf8NoBom.GetString(raw);
                    Assert(expectCrlf ? (txt.Contains('\r') && !txt.Replace("\r\n", string.Empty).Contains('\n')) : !txt.Contains('\r'),
                        $"{rel} EOL mismatch (expectCrlf={expectCrlf}).");
                    int count = txt.Split('\n').Length - (txt.EndsWith('\n') ? 1 : 0);
                    Assert(count <= maxLines, $"{rel} has {count}L > {maxLines}L cap.");
                    Assert(!secret.IsMatch(txt), rel + " matched secret prefix.");
                }
            });
        }

        private static EmpireCompleteHumanView BuildWarView(int viewer, int peer, int turn, int frame) => new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", GameId = "sr23r2-g", LoadId = "sr23r2-l",
                EmpireIndex = viewer, Turn = turn, SandboxFrame = frame, NumberOfMajorEmpires = 4, IsAlive = true,
                KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = viewer, IsSelf = true }, new() { EmpireIndex = peer } }
            },
            Economy = new EconomyAndResourcesState { MoneyStock = 1000f, MoneyStockExact = 1000m, InfluenceStock = 1000f, InfluenceStockExact = 1000m },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = viewer,
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = peer, OtherEmpireName = $"Peer{peer}", IsFullyKnown = true, OtherIsAlive = true,
                        IsAtWar = true, DiplomaticState = "War", WarScoreStatus = "Direct",
                        MyWarSupport = 12.5f, TheirWarSupportKnown = true, TheirWarSupport = 0f,
                        AvailableActions = new List<DiplomaticActionOptionDto>()
                    }
                }
            }
        };

        private static EmpireCompleteHumanView BuildBattleView(int turn, int frame, string state, int round, bool retreatInProgress)
        {
            var v = BuildWarView(viewer: 0, peer: 2, turn: turn, frame: frame);
            v.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 46096UL,
                BattleType = "Normal",
                BattleState = state,
                CurrentRound = round,
                IsFinished = false,
                AttackerEmpireIndex = 2,
                DefenderEmpireIndex = 0,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    BattleState = state,
                    ViewerRole = "Defender",
                    OwnGroupRole = "Defender",
                    OwnContenderVerified = true,
                    PlayerControlEnabled = true,
                    CurrentTurn = turn,
                    CanRetreatNow = !retreatInProgress,
                    OwnRetreatInProgress = retreatInProgress
                }
            });
            return v;
        }

        private static string FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "docs", "RouteProofMatrix-411.csv"))) return dir;
                dir = Path.GetDirectoryName(dir) ?? string.Empty;
            }
            throw new DirectoryNotFoundException("Could not locate repo root containing docs/RouteProofMatrix-411.csv.");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
