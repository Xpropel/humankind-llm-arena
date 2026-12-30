using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunLiveBattleInterfaceTests(Action<string, Action> Run)
    {
        Run("Preview responses must match the viewer, match, turn, target and target kind", () =>
        {
            var request = new BattlePreviewRequestDto
                { ExpectedGameId = "A", ExpectedLoadId="L", ExpectedTurn = 5, ArmyGuid = 18, TargetArmyGuid = 73 };
            var response = new BattlePreviewDto
            {
                Succeeded = true, IsValid = true, ViewerEmpireIndex = 1, GameId = "A", Turn = 5, AttackerEmpireIndex = 1,
                AttackerArmyGuid = 18, DefenderGuid = 73, DefenderKind = "Army", BattleTileIndex = 0,
                LoadId="L",ResultFrame=1,RequestStatus="Completed",DefenderEmpireIndex=2,
                EngineValid=true,IsFinished=false,Attacker=new(){EmpireIndex=1},Defender=new(){EmpireIndex=2}
            };
            bool Matches() => PlayerViewBoundary.Matches(1, request, response);
            Assert(Matches(), "A reply in scope should reach the player.");
            response.Turn++;
            Assert(!Matches(), "Discard late replies.");
            response.Succeeded = false;
            Assert(!Matches(), "A late rejection must not leak target diagnostics into a new turn.");
            response.Succeeded = true;
            response.Turn--;
            response.GameId = "B";
            Assert(!Matches(), "A different game may reuse the same army ids.");
            response.GameId = "A";
            response.DefenderGuid = 74;
            Assert(!Matches(), "A different enemy cannot satisfy this request.");
            response.DefenderGuid = 73;
            response.DefenderKind = "District";
            Assert(!Matches(), "A district cannot satisfy an army selector.");
            request.TargetArmyGuid = 0;
            request.TargetTileIndex = 0;
            Assert(Matches(), "Tile zero is a valid selector.");
            response.BattleTileIndex = 1;
            Assert(!Matches(), "A different tile cannot satisfy this request.");
            request.TargetTileIndex = -1;
            request.TargetGuid = 100;
            response.DefenderSettlementGuid = 100;
            Assert(!Matches(),"A city cannot replace the selected district.");
            request.TargetGuid=0;request.TargetSettlementGuid=100;
            Assert(!Matches(),"Only the specified city's main borough can answer a city selector.");
            response.DefenderKind="MainBorough";Assert(Matches(),"The exact main borough is valid.");
            response.LoadId="other";Assert(!Matches(),"Different load of the same game.");
        });

        Run("Live deployment, withdrawal and acknowledgement are bound to the player and phase", () =>
        {
            var selected = BattleViewerProjection.VisibleDeploymentArea(new[] { 0, 9, -1, 5, 5, 12, 3 }, 6, 12, t => t != 9);
            Assert(selected.SequenceEqual(new[] { 0, 5 }), "Exclude hidden, duplicate, invalid and unused cells.");
            Assert(BattleViewerProjection.VisibleDeploymentArea(new[] { 1 }, 2, 12, _ => true) == null,
                "An invalid engine count is unknown.");
            var view = BuildBaseEra1View();
            var battle = new BattleCompleteState
            {
                BattleGuid = 8, AttackerEmpireIndex = 0, DefenderEmpireIndex = 2, AttackerRetreatFailures = "None",
                ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 0, ViewerDeploymentTiles = selected }
            };
            view.Military.ActiveBattles.Add(battle);
            BattleActionDecision Phase(string phase, bool? retreat = null, bool? surrender = null)
            {
                battle.BattleState = battle.ViewerTurn.BattleState = phase;
                BattleViewerProjection.BindWithdrawalOptions(battle, 0, retreat, surrender);
                return BattleActionPolicy.Evaluate(battle, 0, false);
            }
            var decision = Phase("Deployment", false, false);
            Assert(!decision.AllowedBattleCommands.Contains("retreat") && !decision.AllowedBattleCommands.Contains("surrender"),
                "The engine rejects retreat and surrender during deployment.");
            string Inspect() => EnginePanelInspector.InspectPanel(view, "military", "battle:8");
            Assert(Inspect().Contains("Own visible deployment area: (0,0) (5,0)"), "Only selected viewer tiles should be listed.");
            battle.ViewerTurn.ConfirmationElapsedSeconds = 6;
            battle.ViewerTurn.ConfirmationTimeLimitSeconds = 30;
            battle.ViewerTurn.OwnContenderVerified=true;
            battle.ViewerTurn.OwnConfirmationReady=false;
            decision = Phase("Confirmation", true, false);
            Assert(decision.AllowedBattleCommands.Contains("retreat") && !decision.AllowedBattleCommands.Contains("surrender") &&
                   Inspect().Contains("elapsed=6s limit=30s") && !Inspect().Contains("visible deployment area"),
                "Use only the applicable clock and current phase commands.");
            battle.AttackerRetreatFailures = "Locked";
            Assert(!Phase("ContenderRound", false, false).AllowedBattleCommands.Contains("retreat"), "Own side retreat flags are authoritative.");
            battle.ViewerTurn.HasAcknowledgedPhase = true;
            Assert(!Phase("ResultAcknowledge").AllowedBattleCommands.Contains("ack"), "No duplicate acknowledgement.");
            battle.ViewerTurn.HasAcknowledgedPhase = false;
            Assert(!Phase("ResultAcknowledge").AllowedBattleCommands.Contains("ack"),"Await the native ack validator.");
            battle.ViewerTurn.CanAcknowledgeResultNow=true;
            Assert(Phase("ResultAcknowledge").AllowedBattleCommands.Contains("ack"), "An outstanding result can be acknowledged.");
            Assert(battle.BombardPreview == null, "Never infer a per-target result from the current battle.");
        });

        Run("Battle inspection follows current phase, acting side and own unit report across snapshots", () =>
        {
            var view = BuildBaseEra1View();
            var battle = new BattleCompleteState
            {
                BattleGuid = 81, AttackerEmpireIndex = 0, DefenderEmpireIndex = 1,
                BattleState = "ContenderRound", EmpirePlayingIndex = 0, CurrentRound = 2, MaximumRoundCount = 3,
                BattleTileIndex = 0, BattleColumn = 0, BattleRow = 0,
                ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 0, CurrentTurn = 1, BattleState = "ContenderRound", ForceAIControl = false },
                Report = new BattleReportDto { Available = true, RoundCount = 2 }
            };
            for (ulong id = 1; id <= 6; id++)
                battle.Report.Units.Add(new BattleReportUnitDto
                {
                    BattleUnitGuid = id, EmpireIndex = 0, BattleUnitState = "Deployed", IsVisibleToViewer = true,
                    CanMove = true, CanAttack = true,
                    ViewerTurn = new BattleViewerUnitTurnDto { IsTurnFinished = false, MovementRatio = 0.5f, IsDeployedAndIdle = true }
                });

            battle.Report.Units.Add(new BattleReportUnitDto { EmpireIndex = 1, BattleUnitGuid = 777, IsVisibleToViewer = true });
            battle.Report.Units.Add(new BattleReportUnitDto { EmpireIndex = 0, BattleUnitGuid = 888, IsVisibleToViewer = false });
            battle = JsonSerializer.Deserialize<BattleCompleteState>(JsonSerializer.Serialize(battle))!;
            view.Military.ActiveBattles.Add(battle);
            string Inspect() => EnginePanelInspector.InspectPanel(view, "military", "battle:81");
            string initial = Inspect();
            Assert(initial.Contains("ActingSide=own") && initial.Contains(" @ (0,0)") &&
                   initial.Contains("MovementRatio=0.5 CanMove=True CanAttack=True") && initial.Contains("battleUnitId=6") &&
                   !initial.Contains("battleUnitId=777") && !initial.Contains("battleUnitId=888"),
                "All own visible report rows must be queryable, including tile zero. " + initial);

            battle.EmpirePlayingIndex = 1;
            battle.ViewerTurn.ForceAIControl = true;
            battle.Report.Units[0].ViewerTurn.IsTurnFinished = true;
            battle.Report.Units[0].ViewerTurn.MovementRatio = 0;
            battle.Report.Units[0].CanMove = false;
            battle.Report.Units[1].ViewerTurn = null!;
            string next = Inspect();
            Assert(initial.Contains("OwnForceAIControl=False") && next.Contains("OwnForceAIControl=True") &&
                   next.Contains("ActingSide=opponent") && next.Contains("MovementRatio=0 CanMove=False") &&
                   next.Contains("TurnFinished=True") && next.Contains("TurnStatus=unknown"),
                "Changes in actor, movement and unknown engine fields must survive inspection.");
            battle.ViewerTurn.BattleState = "Deployment";
            Assert(Inspect().Contains("changed during observation"), "Mismatched phases cannot provide current command hints.");
            battle.BattleState = "Deployment";
            battle.ViewerTurn.DeploymentReady = false;
            Assert(Inspect().Contains("OwnDeploymentReady=False") && !Inspect().Contains("CanAttack="),
                "Deployment is distinct from an active unit turn.");
            battle.ViewerTurn.DeploymentReady = true;
            Assert(Inspect().Contains("OwnDeploymentReady=True"), "Current deployment readiness must refresh.");
            view.Meta.EmpireIndex = 1;
            Assert(Inspect().Contains("No matching participant"), "A different participant must not reuse this viewer's turn.");
            view.Meta.EmpireIndex = 3;
            Assert(Inspect() == EnginePanelInspector.InspectPanel(view, "military", "battle:82"),
                "A third party cannot distinguish a private battle from an unknown id.");
            string facts = V065Code("src/HumankindLLMBridge/Extractors/BattleReportFacts.cs");
            Assert(facts.Contains("isOwn && row.FillOk ? BattleReportL1Reader.ReadViewerUnitTurn") &&
                   facts.Contains("CanMove = isOwn ? (bool?)row.CanMove : null") && facts.Contains("CanAttack = isOwn ? (bool?)row.CanAttack : null"),
                "Private unit flags must be filtered at the source.");
        });

        Run("Battle command hints require a matching siege and actual live actions", () =>
        {
            var view = BuildBaseEra1View();
            var battle = new BattleCompleteState
            {
                BattleGuid = 83, BattleState = "Siege", BattleType = "Siege", AttackerEmpireIndex = 1, DefenderEmpireIndex = 0
            };
            view.Military.ActiveBattles.Add(battle);
            string Hint() => EnginePanelInspector.FormatBattleCommandRoutingHint(battle, view);
            Assert(!Hint().Contains("action="), "An absent siege record must never grant siege actions.");
            var siege = new SiegeSummaryDto
            {
                BattleGuid = 83, SiegeState = "Siege", BesiegerEmpireIndex = 1, DefenderEmpireIndex = 0,
                ViewerRole = BattleActionPolicy.ViewerRoleDefender, WaitingForBesiegerFirstAction = true
            };
            view.Military.ActiveSieges.Add(siege);
            Assert(!Hint().Contains("action="), "An empty list of legal siege actions must not offer continue.");
            siege.CanLaunchSortie = true;
            Assert(Hint().Contains("action=<sortie>"), "A live sortie must appear when the game makes it available.");
        });
    }
}
