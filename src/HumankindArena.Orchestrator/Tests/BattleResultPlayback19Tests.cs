using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunBattleResultPlayback19Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView ResultSeat(string version,string state,bool? active,int seat=0)
        {
            var v=TacticalView(seat);
            v.Meta.BridgeVersion=version;
            v.Meta.IsAlive=true;
            var b=v.Military.ActiveBattles.Single();
            var t=b.ViewerTurn;
            b.BattleState=t.BattleState=b.Report.SimulationBattleState=state;
            t.OwnContenderVerified=true;
            t.OwnGroupRole="Attacker";
            t.NativeResultPresentationActive=active;
            t.CanAcknowledgeResultNow=true;
            t.HasAcknowledgedPhase=false;
            return v;
        }

        Run("P07 native T9 and T67 result playback keeps the readings without a mandatory player callback",()=>
        {
            foreach(var row in new[]{(9,1137,1125UL,0,1),(67,13108,4865UL,1,5)})
            foreach(bool manual in new[]{false,true})
            {
                // The archived facts are native. The new controller observation
                // and the manual variant are independent, explicit test inputs.
                var v=ResultSeat(ArenaRelease.Current,"ResultAcknowledge",true);
                var b=v.Military.ActiveBattles.Single();
                var t=b.ViewerTurn;
                v.Meta.Turn=row.Item1;v.Meta.SandboxFrame=row.Item2;
                v.Meta.SandboxStateName="SandboxState_TurnFinish";
                v.Meta.IsControlledByHuman=true;v.Meta.IsReady=true;v.Meta.IsInBattle=false;
                v.Meta.IsLockedByMandatories=true;
                b.BattleGuid=row.Item3;b.IsFinished=false;
                t.CurrentTurn=row.Item4;b.CurrentRound=b.Report.RoundCount=row.Item5;
                t.RequireManualBattles=t.PlayerControlEnabled=manual;
                t.CanSetAiControlNow=t.CanSetAutoDeployNow=true;
                t.AutoDeploy=false;
                string id=b.BattleGuid.ToString(System.Globalization.CultureInfo.InvariantCulture);
                v.Meta.MandatoryTurnBlockers.Add(new(){Category="ActiveBattle",ReferenceId=id});
                Assert(!MandatoryDecisionService.BattleRequiresViewerCommandNow(v,b) &&
                    !MandatoryDecisionService.HasUnresolvedHardEngineLocks(v) &&
                    !MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v).Any(x=>x.Category=="ActiveBattle"),
                    "A native result became a late player decision.");
                Assert(!BattleActionPolicy.Evaluate(b,0,true).AllowedBattleCommands.Contains("ack") &&
                    !EmpireTurnToolSession.CombatInputAllowed("battle_command",new(){{"action","ack"},{"battleId",id}},v) &&
                    SimulationOrderToolHandler.ValidateBattleActionPreflight(v,new(){{"battleGuid",id}},
                        "acknowledge_battle_result")?.Contains("NativeResultAcknowledgement")==true,
                    "A player acknowledgement could compete with the presentation callback.");
                var p=TurnToolCatalog.EvaluateDynamicPalette(v,new HashSet<string>());
                EmpireTurnToolSession.CurrentCombatInput(p,v,false);
                var decision=BattleActionPolicy.Evaluate(b,0,true);
                Assert(!decision.AllowedBattleCommands.Contains("ai") &&
                    decision.AllowedBattleCommands.Contains("auto_deploy")==!manual &&
                    SimulationOrderToolHandler.ValidateBattleActionPreflight(v,new(){{"battleGuid",id},{"enabled","false"}},
                        "set_battle_ai_control")?.Contains("NativeResultAcknowledgement")==true,
                    "Combat delegation leaked into playback or the separate preference was lost.");
                int index=p.ActiveToolNames.IndexOf("battle_command");
                Assert(index<0 || !manual && !JsonSerializer.Serialize(p.OpenAiTools[index]).Contains("\"ack\""),
                    "Automatic result exposed an acknowledgement.");
                Assert(EnginePanelInspector.FormatBattleCommandRoutingHint(b,v).StartsWith(BattleActionPolicy.NativeResultText),
                    "Result still advertised a click.");
                string panel=EnginePanelInspector.InspectPanel(v,"military","battle:"+id);
                Assert(panel.Contains(BattleActionPolicy.NativeResultText) && panel.Contains("OwnPhaseAcknowledged=False") &&
                    !panel.Contains("ZeroRender") && !panel.Contains("PureSandboxHeadless") &&
                    t.CanAcknowledgeResultNow==true && t.HasAcknowledgedPhase==false,"Lost native data or disclosed render settings.");
                Assert(ScenarioRunner.InAutomaticBattlePhase(new Dictionary<int,EmpireCompleteHumanView>{{0,v}}),
                    "The handoff accepted an unfinished presentation result.");
            }
        });

        Run("Historical results preserve their own acknowledgement eligibility and lack of observation",()=>
        {
            foreach(string version in new[]{"0.6.17",ArenaRelease.Current})
            foreach(string state in new[]{"Result","ResultAcknowledge"})
            foreach(bool? active in new bool?[]{null,false,true})
            {
                var v=ResultSeat(version,state,active,1);
                var b=v.Military.ActiveBattles[0];var t=b.ViewerTurn;
                if (active==null)
                {
                    var json=JsonSerializer.Serialize(t,new JsonSerializerOptions{
                        DefaultIgnoreCondition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull});
                    Assert(!json.Contains("NativeResultPresentationActive"),"Inserted a historical observation.");
                    b.ViewerTurn=t=JsonSerializer.Deserialize<BattleViewerTurnDto>(json)!;
                }
                bool Owes()=>MandatoryDecisionService.BattleRequiresViewerCommandNow(v,b);
                bool HasAction()=>BattleActionPolicy.Evaluate(b,1,false).AllowedBattleCommands.Contains("ack");
                Assert(Owes()==(active!=true) && HasAction()==(active!=true),"Changed legacy result eligibility.");
                b.IsFinished=true;
                Assert(Owes()==(active!=true) && HasAction()==(active!=true),"Changed completed result eligibility.");
                t.HasAcknowledgedPhase=null;
                Assert(!Owes() && !HasAction(),"An unknown response became a button.");
                t.HasAcknowledgedPhase=true;
                Assert(!Owes() && !HasAction(),"Duplicate result request.");
                t.HasAcknowledgedPhase=false;t.CanAcknowledgeResultNow=null;
                Assert(!Owes() && !HasAction(),"A missing validator allowed an acknowledgement.");
                t.CanAcknowledgeResultNow=true;t.EmpireIndex=2;
                Assert(!Owes() && !HasAction(),"A foreign seat was allowed to acknowledge.");
            }
        });

        Run("Unstack and playback wait for handoff without suppressing the next own decision or independent report",()=>
        {
            var v=ResultSeat(ArenaRelease.Current,"Result",true);
            var group=new Dictionary<int,EmpireCompleteHumanView>{{0,v}};
            var b=v.Military.ActiveBattles.Single();var t=b.ViewerTurn;
            t.RequireManualBattles=true;
            foreach(string state in new[]{"Unstack","UnstackAcknowledge","DeploymentAcknowledge","ContenderRoundAcknowledge","Result","ResultAcknowledge"})
            {
                b.BattleState=t.BattleState=state;
                Assert(ScenarioRunner.InAutomaticBattlePhase(group) &&
                    !MandatoryDecisionService.BattleRequiresViewerCommandNow(v,b) &&
                    !BattleActionPolicy.Evaluate(b,0,true).AllowedBattleCommands.Contains("ack"),state);
            }
            t.EmpireIndex=1;
            Assert(!ScenarioRunner.InAutomaticBattlePhase(group),"Different viewer stalled handoff.");
            t.EmpireIndex=0;b.AttackerEmpireIndex=2;
            Assert(!ScenarioRunner.InAutomaticBattlePhase(group),"Public marker stalled handoff.");
            b.AttackerEmpireIndex=0;
            var report=new PendingReportAck{Viewer=0,Turn=v.Meta.Turn,Action="ack_artillery_strike_result",
                Phase="ResultAcknowledge",ReportId=new string('A',64),OwnParticipationVerified=true};
            v.Military.ReportAcknowledgements.Add(report);
            Assert(FieldOperationRules.CurrentAck(v,report) && PlayerMissionReports.Pending(v).Single()==report,
                "An independent report was consumed by battle playback.");
            t.NativeResultPresentationActive=null;t.DeploymentReady=false;
            foreach (string state in new[]{"Deployment","ContenderRound"})
            {
                b.BattleState=t.BattleState=state;
                Assert(!ScenarioRunner.InAutomaticBattlePhase(group) &&
                    MandatoryDecisionService.BattleRequiresViewerCommandNow(v,b),"Lost own "+state);
            }
        });

        Run("Automatic result playback cannot be credited to a racing, prior or fabricated acknowledgement",()=>
        {
            var before=ResultSeat(ArenaRelease.Current,"ResultAcknowledge",true,1);
            var after=ResultSeat(ArenaRelease.Current,"ResultAcknowledge",true,1);
            after.Meta.SandboxFrame++;
            var old=before.Military.ActiveBattles.Single().ViewerTurn;
            var next=after.Military.ActiveBattles.Single().ViewerTurn;
            next.HasAcknowledgedPhase=true;next.CanAcknowledgeResultNow=false;
            var cmd=new GameActionCommandDto{ActionId="ack",ActionType="acknowledge_battle_result",
                Parameters=new(){{"battleGuid","99"}}};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                OrderType="OrderBattleResultAcknowledge",Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid"};
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,before,after)
                .Outcome==OrderOutcomeKind.Applied;
            Assert(!Applied(),"Automatic result credited to a player.");
            old.NativeResultPresentationActive=false;
            Assert(!Applied(),"A controller transition made an ambiguous result look verified.");
            old.NativeResultPresentationActive=true;
            after.Military.ActiveBattles.Clear();
            Assert(!Applied(),"A disappearing native result credited to a player.");
        });
    }
}

