using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void Audit18SiegeDispatch(Action<string, Action> Run)
    {
        Siege20Tests(Run);
        Run("Audit18.19 T356 raw pre-round -1 and player null are the same only in siege preparation", () =>
        {
            foreach (var state in new[] { "Siege", "SiegeContinued" })
            {
                Assert(BattlePhase.ProjectRound(state,-1) == null && BattlePhase.MatchesRound(state,-1,null), "Rejected known prep.");
                Assert(!BattlePhase.MatchesRound(state,null,null) && !BattlePhase.MatchesRound(state,-2,null) &&
                       !BattlePhase.MatchesRound(state,-1,0) && !BattlePhase.MatchesRound(state,0,null) &&
                       BattlePhase.MatchesRound(state,0,0) && !BattlePhase.MatchesRound(state,1,0), "Missing or changed native round accepted.");
            }
            Assert(BattlePhase.MatchesRound("Deployment",-1,-1) && BattlePhase.MatchesRound("Confirmation",-1,-1) &&
                   !BattlePhase.MatchesRound("Deployment",-1,null) && !BattlePhase.MatchesRound("ContenderRound",-1,-1) &&
                   BattlePhase.MatchesRound("ContenderRound",0,0) && !BattlePhase.MatchesRound("ContenderRound",1,0),
                   "Deployment and tactical rounds have different native preconditions.");
            Assert(V065Code("src/HumankindLLMBridge/Orders/PlayerBattleOrders.cs").Contains("BattlePhase.MatchesRound(b.BattleState, facts.CurrentRound, b.CurrentRound)") &&
                   V065Code("src/HumankindLLMBridge/Orders/TacticalOrders.cs").Contains("BattlePhase.MatchesRound(q.Phase, live.CurrentRound, q.Round)"),
                   "Both main-thread paths must check the projected selection.");
        });
        Run("T356 siege preparation retains own roster, queue and side in saved and projected reports", () =>
        {
            foreach (string state in new[] { "Siege", "SiegeContinued" })
            foreach (int? reportRound in new int?[] { -1, null })
            {
                var v=TacticalView(1);
                v.Meta.BridgeVersion=ArenaRelease.Current;
                var b=v.Military.ActiveBattles.Single();
                b.BattleState=b.ViewerTurn.BattleState=b.Report.SimulationBattleState=state;
                b.CurrentRound=null;
                b.MaximumRoundCount=18;
                b.Report.RoundCount=reportRound;
                b.ViewerTurn.OwnGroupRole="Attacker";
                b.Report.Attacker=new(){LeaderEmpireIndex=1};
                b.Report.Defender=new(){LeaderEmpireIndex=2};
                b.Report.Units[0].BattleUnitState="Reserve";
                b.Report.Units[0].IsUndeployed=true;
                b.ViewerTurn.OwnReserves.Add(new(){Units={88}});
                string Panel()=>EnginePanelInspector.InspectPanel(v,"military","battle:99:roster");
                string Echo()=>BattleActionPolicy.FormatEcho(BattleActionPolicy.Evaluate(b,1,true),b);
                var p=Panel();
                Assert(p.Contains("Own battleUnitId list for E1") && p.Contains("Your group is currently Attacker") &&
                       p.Contains("Own reserve queue (position=battleUnitId) 1=88"),p);
                Assert(Echo().Contains("Round=not active") && !Echo().Contains("Round=/"),Echo());
                Assert(TacticalRules.Select(v,99,88,2,TacticalRules.Attack)==null,
                    "Preparation display authorized a tactical attack.");
                b.Report.SimulationBattleState="Deployment";
                Assert(!Panel().Contains("Your group is currently") && !Panel().Contains("1=88"),"Stale phase.");
                b.Report.SimulationBattleState=state;
                b.CurrentRound=0;
                Assert(!Panel().Contains("Your group is currently") && !Panel().Contains("1=88"),"Real round zero matched prep.");
                b.Report.RoundCount=0;
                Assert(Panel().Contains("1=88") && Echo().Contains("Round=0/18"),Echo());
                b.BattleState=b.ViewerTurn.BattleState=b.Report.SimulationBattleState="ContenderRound";
                b.Report.RoundCount=b.CurrentRound=null;
                Assert(!Panel().Contains("1=88") && Echo().Contains("Round=unknown"),"Missing tactical read became a known round.");
            }
        });
        Run("Audit18.19 Handoff fingerprints preserve confirmed choices and exclude transient capture timers", () =>
        {
            var rows = Enumerable.Range(0,4).ToDictionary(i=>i,i=>FieldView(i));
            rows[1]=TacticalView(1);
            var v=rows[1];
            var b=v.Military.ActiveBattles[0];
            b.BattleState=b.ViewerTurn.BattleState="Siege";
            b.CurrentRound=null;
            v.Military.ActiveSieges.Add(new SiegeSummaryDto { BattleGuid=b.BattleGuid, ViewerRole="Besieger", SiegeState="WaitTurn" });
            string Hash() => ScenarioPlan.Fingerprint(rows);
            string blank=Hash();
            b.ViewerTurn.WantsToContinueSiege=false;
            string ready=Hash();
            string? native=NativeJourney.BattleSignature(rows);
            b.ViewerTurn.WantsToContinueSiege=true;
            string placed=Hash();
            Assert(blank!=ready && placed!=ready && placed!=blank && native!=NativeJourney.BattleSignature(rows),
                "Unobserved, unsubmitted and submitted orders collided.");
            var captures=OpeningArchive.SeatHashes(rows);
            b.ViewerTurn.ConfirmationElapsedSeconds=42;
            v.Meta.SandboxFrame++;
            Assert(placed==Hash() && captures[1]!=OpeningArchive.SeatHashes(rows)[1],
                "Incidental capture time changed the stable opening identity or was absent from file identity.");
            v.Military.ActiveSieges[0].CanLaunchAssault=true;
            Assert(placed!=Hash(), "Changed siege choice absent from the handoff.");
            Assert(File.ReadAllText(Path.Combine(TestProjectRoot,"tools","ScenarioBank","Src","BankPort.cs"))
                .Contains($"FingerprintVersion = {OpeningDecisions.Version}", StringComparison.Ordinal), "Scenario bank signature format drift.");
        });
        Run("Audit18.20 Explicit tactical handoff steps cannot delegate, impersonate or substitute", () =>
        {
            var step=new PreparationOrder { Seat=2, Turn=356, Tool="battle_command",
                Args=new() { ["battleId"]="45641", ["action"]="confirm" } };
            var cmd=new GameActionCommandDto { ActionType="confirm_battle", Parameters=new() { ["battleGuid"]="45641" } };
            Assert(step.IsValid(4,356) && !step.IsValid(4) && step.SameBattleChoice(cmd),"Explicit confirmation missing.");
            cmd.ActionType="instant_resolve_battle";
            Assert(!step.SameBattleChoice(cmd),"Implicit replacement accepted.");
            foreach(string action in new[]{"instant","ai","auto_deploy","", "end_unit","ack"})
            {
                step.Args["action"]=action;
                Assert(!step.IsValid(4,356),"Inferred operator action.");
            }
            step.Args["action"]="end_deployment";
            cmd.ActionType="battle_tactical";cmd.Parameters["operation"]="end_round";
            Assert(step.IsValid(4,356) && !step.SameBattleChoice(cmd),"Wrong phase accepted.");
            step.Args["action"]="end_round";
            Assert(step.IsValid(4,356) && step.SameBattleChoice(cmd),"Exact tactical action dropped.");
            cmd.Parameters["battleGuid"]="45642";
            Assert(!step.SameBattleChoice(cmd),"Wrong battle accepted.");
            step.Args["enabled"]="true";
            Assert(!step.IsValid(4,356),"Extra automation switch.");
        });
        Run("Audit18.19 T356 defending seat can endure while besieger has not acted, without inheriting attacker options", () =>
        {
            var view = new EmpireCompleteHumanView();
            view.Meta.EmpireIndex=2;
            view.Meta.BridgeVersion=ArenaRelease.Current;
            var b = new BattleCompleteState { BattleGuid=45641, AttackerEmpireIndex=1, DefenderEmpireIndex=2,
                BattleState="Siege", CurrentRound=null, MaximumRoundCount=18,
                ViewerTurn=new BattleViewerTurnDto { EmpireIndex=2, BattleState="Siege", CurrentTurn=0, OwnContenderVerified=true,
                    ViewerRole="Defender", OwnGroupRole="Defender", CanContinueSiegeNow=true, WantsToContinueSiege=false, CanSurrenderNow=true, CanAbandonSiegeNow=false },
                Report=new BattleReportDto { Available=true, RoundCount=-1 } };
            var siege = new SiegeSummaryDto { SiegeGuid=45642, BattleGuid=45641, SiegeState="WaitTurn", ViewerRole="Defender",
                BesiegerEmpireIndex=1, DefenderEmpireIndex=2, WaitingForBesiegerFirstAction=true,
                CanLaunchAssault=true, CanLaunchSortie=false, IsVisibleToViewer=true };
            view.Military.ActiveBattles.Add(b);
            view.Military.ActiveSieges.Add(siege);
            string Panel() => EnginePanelInspector.InspectPanel(view,"military","battle:45641:targets");
            var op = new PreparationOrder { Seat=2, Tool="siege_command",
                Args=new() { ["battleId"]="45641", ["action"]="continue" } };
            Assert(op.IsValid(4,356) && EmpireTurnToolSession.CombatInputAllowed(op.Tool,op.Args,view),
                "Operator could not reproduce the actual player selection.");
            op.Turn=356;
            Assert(!op.IsValid(4), "A prep turn outside the held branch could issue siege orders.");
            op.Args["action"]="assault";
            Assert(!EmpireTurnToolSession.CombatInputAllowed(op.Tool,op.Args,view), "Defender injected an attacker's choice.");
            op.Args["action"]="auto";
            Assert(!op.IsValid(4,356), "Unspecified action was guessed.");
            op.Args["action"]="continue";
            op.Args["battleId"]="0";
            Assert(!op.IsValid(4,356), "Missing battle was guessed.");
            op.Args["battleId"]="45641";
            var panel=Panel();
            Assert(panel.Contains("action=<continue|surrender>") && !panel.Contains("abandon") && !panel.Contains("assault") &&
                !panel.Contains("Round=0"), "Wrong defender options: "+panel);
            b.ViewerTurn.WantsToContinueSiege=true;
            Assert(Panel().Contains("action=<surrender>"), "Already submitted continue offered.");
            b.ViewerTurn.WantsToContinueSiege=false;
            b.ViewerTurn.CanContinueSiegeNow=null;
            b.ViewerTurn.CanSurrenderNow=null;
            Assert(!Panel().Contains("siege_command("), "Missing native permissions became actionable.");
            b.ViewerTurn.CanContinueSiegeNow=true;
            siege.SiegeDataStale=true;
            Assert(!Panel().Contains("siege_command(") && TacticalGuard.SiegeRole(siege,b,2)==null, "Stale siege was actionable.");
            siege.SiegeDataStale=false;
            Assert(TacticalGuard.SiegeRole(siege,b,1)==null && TacticalGuard.SiegeRole(siege,b,3)==null,
                "Wrong seat bound the siege.");
            view.Military.ActiveSieges.Add(siege);
            Assert(!Panel().Contains("siege_command(") && !EmpireTurnToolSession.CombatInputAllowed(op.Tool,op.Args,view),
                "Duplicate siege GUID offered an order.");
        });
    }
}
