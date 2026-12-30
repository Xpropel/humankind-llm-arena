using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void BattleEntry11Tests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Frame(int seat,string role)
        {
            var v=TacticalView(seat);v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.IsAlive=true;v.Meta.IsControlledByHuman=false;v.Meta.IsReady=false;
            var b=v.Military.ActiveBattles.Single();var t=b.ViewerTurn;
            b.AttackerEmpireIndex=role=="Attacker"?seat:(seat+1)%4;
            b.DefenderEmpireIndex=role=="Defender"?seat:(seat+2)%4;
            b.AttackerConfirmationReady=role=="Attacker"?false:null;
            b.DefenderConfirmationReady=role=="Defender"?false:null;
            b.BattleState=t.BattleState=b.Report.SimulationBattleState="Confirmation";
            b.CurrentRound=b.Report.RoundCount=-1;
            b.CanHumanInstantResolve=b.Report.CanHumanInstantResolve=true;
            t.OwnContenderVerified=true;t.ViewerRole=role;t.OwnGroupRole=role=="Attacker"?"Attacker":"Defender";
            t.CanConfirmNow=t.CanRequestInstantResolveNow=true;t.OwnConfirmationReady=false;
            return v;
        }
        static string? Pre(EmpireCompleteHumanView v,string key="instant_resolve_battle")=>
            SimulationOrderToolHandler.ValidateBattleActionPreflight(v,new(){{"battleGuid","99"}},key);
        static bool Offered(EmpireCompleteHumanView v,string key="instant")=>
            BattleActionPolicy.Evaluate(v.Military.ActiveBattles[0],v.Meta.EmpireIndex,true).AllowedBattleCommands.Contains(key);
        static GameActionCommandDto? Cmd(EmpireCompleteHumanView v,string what)=>
            SimulationOrderToolHandler.TranslateToBridgeCommand("chosen","battle_command",new(){{"battleId","99"},{"action",what}},v).Cmd;
        string[] roles=["Attacker","Defender","Reinforcement"];
        run("BattleEntry11 ordinary confirmation and instant are separate preferences for each verified player",()=>
        {
            foreach(int seat in Enumerable.Range(0,4))
            foreach(string role in roles)
            {
                var v=Frame(seat,role);
                Assert(Pre(v)==null && Pre(v,"confirm_battle")==null && Offered(v) && Offered(v,"confirm"),role+" choice missing.");
                var manual=Cmd(v,"confirm");var instant=Cmd(v,"instant");
                Assert(manual?.ActionType=="confirm_battle" && instant?.ActionType=="instant_resolve_battle" &&
                    manual.Parameters.Count==1 && manual.Parameters["battleGuid"]=="99" &&
                    instant.Parameters.Count==1 && instant.Parameters["battleGuid"]=="99","Vote substituted.");
                v.Military.ActiveBattles.Single().ViewerTurn.OwnConfirmationReady=true;
                Assert(Pre(v)!=null && Pre(v,"confirm_battle")!=null && !Offered(v) && !Offered(v,"confirm"),
                    "A cast preference was offered again.");
            }
        });
        run("BattleEntry11 the battle report can forbid instant without blocking regular confirmation",()=>
        {
            foreach(string role in roles)
            foreach(bool? flag in new bool?[]{false,null})
            {
                var v=Frame(1,role);
                var b=v.Military.ActiveBattles.Single();
                b.Report.CanHumanInstantResolve=flag;
                var d=BattleActionPolicy.Evaluate(b,1,true);
                Assert(!Offered(v) && Offered(v,"confirm") && Pre(v)!=null && Pre(v,"confirm_battle")==null &&
                    !BattleActionPolicy.FormatEcho(d).Contains("CanInstantResolve=True"),"A contrary or unread report enabled instant for "+role);
                b.Report=null;Assert(Offered(v) && Pre(v)==null,"A genuinely absent report became a negative flag.");
            }
        });
        run("BattleEntry11 a reinforcement cannot bypass the scenario restriction or substitute a leader vote",()=>
        {
            foreach(bool? flag in new bool?[]{false,null})
            {
                var v=Frame(3,"Reinforcement");var b=v.Military.ActiveBattles.Single();
                b.CanHumanInstantResolve=flag;
                Assert(!Offered(v) && Pre(v)!=null && Offered(v,"confirm") && Pre(v,"confirm_battle")==null,
                    "An ally gained instant permission in a restricted scenario.");
                b.CanHumanInstantResolve=true;b.AttackerConfirmationReady=b.DefenderConfirmationReady=true;
                Assert(Offered(v) && Pre(v)==null,"The ally's own uncast decision was taken from another seat.");
            }
        });
        run("BattleEntry11 a stale or missing participant reading cannot permit instant resolution",()=>
        {
            foreach(Action<BattleCompleteState> alter in new Action<BattleCompleteState>[]{
                b=>b.ViewerTurn.OwnContenderVerified=null,b=>b.ViewerTurn.OwnContenderVerified=false,
                b=>b.ViewerTurn.OwnGroupRole=null,b=>b.ViewerTurn.ViewerRole="Reinforcement",
                b=>b.ViewerTurn.CanRequestInstantResolveNow=null,b=>b.ViewerTurn.OwnConfirmationReady=null,
                b=>b.AttackerConfirmationReady=true,b=>b.ViewerTurn.EmpireIndex=3,b=>b.ViewerTurn.RequireManualBattles=true,
                b=>b.ViewerTurn.BattleState="Unstack",b=>b.BattleState="Unknown",b=>b.IsFinished=true,
                b=>b.ViewerTurn=null,b=>b.Report.Available=false})
            {
                var v=Frame(0,"Attacker");
                alter(v.Military.ActiveBattles.Single());
                Assert(Pre(v)!=null,"An unverified instant request passed.");
            }
            var duplicate=Frame(0,"Defender");
            duplicate.Military.ActiveBattles.Add(duplicate.Military.ActiveBattles.Single());
            Assert(Pre(duplicate)!=null,"Duplicate selection.");
        });
        run("BattleEntry11 a disabled instant button causes no dispatch and no fallback confirmation",()=>
        {
            var v=Frame(0,"Reinforcement");v.Military.ActiveBattles.Single().Report.CanHumanInstantResolve=false;
            var http=new ScriptedObservations();
            using var bridge=new BridgeApiClient(new HttpClient(http){BaseAddress=new Uri("http://replay.invalid/")});
            var ctx=new ToolSessionContext(v.Meta.Turn,0,new(){MapDiskSyncMode="Disabled"},bridge,null!,null!);
            var result=new SimulationOrderToolHandler().ExecuteAsync(ctx,new(){Id="one",Name="battle_command"},
                TurnToolCatalog.AllSpecs["battle_command"],new(){{"battleId","99"},{"action","instant"}},v,default)
                .GetAwaiter().GetResult();
            Assert(!result.Succeeded && http.Requests.Count==0 && result.AuditedActions.All(x=>
                x.Cmd.ActionType=="instant_resolve_battle" && x.Res.OrderType=="PreFlightValidation"),"Unexpected game request.");
        });
        run("BattleEntry11 manual reinforcement retains confirmation, deployment and its own tactical round",()=>
        {
            foreach(int seat in Enumerable.Range(0,4))
            {
                var v=Frame(seat,"Reinforcement");var b=v.Military.ActiveBattles.Single();var t=b.ViewerTurn;
                t.RequireManualBattles=true;
                bool Waiting()=>ManualBattleWindow.Published(v,b,seat,v.Meta.GameId,v.Meta.LoadId,v.Meta.Turn);
                Assert(Waiting() && Pre(v)!=null && !Offered(v) && Offered(v,"confirm") && Pre(v,"confirm_battle")==null,
                    "Manual confirmation was removed.");
                t.OwnConfirmationReady=true;t.CanRequestInstantResolveNow=t.CanConfirmNow=false;
                b.BattleState=t.BattleState=b.Report.SimulationBattleState="Deployment";t.DeploymentReady=false;
                Assert(Waiting() && Cmd(v,"end_deployment")?.Parameters["operation"]=="end_deployment" && !Offered(v),
                    "Allied deployment unavailable.");
                b.BattleState=t.BattleState=b.Report.SimulationBattleState="ContenderRound";
                b.CurrentRound=b.Report.RoundCount=0;b.EmpirePlayingIndex=seat;
                Assert(Waiting() && Cmd(v,"end_round")?.Parameters["operation"]=="end_round","Allied tactical round unavailable.");
                b.EmpirePlayingIndex=(seat+1)%4;
                Assert(!Waiting() && Cmd(v,"end_round")==null,"Acted for another player.");
            }
        });
        run("BattleEntry11 automatic synchronization, forced resolution and battle reload are never player actions",()=>
        {
            var v=Frame(1,"Defender");var b=v.Military.ActiveBattles.Single();
            foreach(string op in new[]{"OrderBattleDeploymentAcknowledge","OrderBattleEndUnstack","OrderBattleInstantResolve",
                "OrderBattleRoundAcknowledge","OrderBattleUnitActionAcknowledge","OrderBattleUnitActionClientAcknowledge",
                "OrderBattleUnstackAcknowledge","RequestBattleReload","force_instant","reload","end_unstack","ack_round"})
                Assert(Cmd(v,op)==null,"Unexpected route for "+op);
            foreach(string phase in new[]{"Unstack","UnstackAcknowledge","DeploymentAcknowledge","ContenderRoundAcknowledge"})
            {
                b.BattleState=b.ViewerTurn.BattleState=phase;
                Assert(!Offered(v,"ack") && !Offered(v) && !Offered(v,"confirm") && Pre(v)!=null &&
                    Pre(v,"acknowledge_battle_result")!=null &&
                    !MandatoryDecisionService.BattleRequiresViewerCommandNow(v,b),"Automatic phase became mandatory.");
            }
        });
        run("BattleEntry11 final dispatch checks the same contender and native scenario permission again",()=>
        {
            var selected=Frame(1,"Reinforcement").Military.ActiveBattles.Single();
            var now=Frame(1,"Reinforcement").Military.ActiveBattles.Single().ViewerTurn;
            now.ViewerRole=null;
            var check=typeof(BattleViewerProjection).GetMethod("CurrentInstantPreference");
            bool Valid(bool present=true,bool? enabled=true,bool human=false)=>check?.Invoke(null,
                [selected,1,now,present,enabled,human]) is true;
            Assert(Valid() && !Valid(true,false) && !Valid(true,null) && !Valid(false,null),"Scenario restriction drift.");
            now.CurrentTurn++;Assert(!Valid(),"Different tactical turn.");now.CurrentTurn--;
            now.OwnConfirmationReady=true;Assert(!Valid(),"Already voted.");now.OwnConfirmationReady=false;
            now.OwnGroupRole="Attacker";Assert(!Valid(),"Group changed.");now.OwnGroupRole="Defender";
            now.PlayerControlEnabled=false;Assert(!Valid(),"Lost control.");now.PlayerControlEnabled=true;
            now.RequireManualBattles=true;Assert(!Valid(),"Manual reservation ignored.");now.RequireManualBattles=false;
            now.CanRequestInstantResolveNow=false;Assert(!Valid(),"Stale validator.");now.CanRequestInstantResolveNow=true;
            now.EmpireIndex=2;Assert(!Valid(),"Different actor.");now.EmpireIndex=1;
            selected.Report=null;Assert(Valid(false,null),"Missing report invented a new ban.");
            string src=V065Code("src/HumankindLLMBridge/Orders/PlayerBattleOrders.cs");
            Assert(src.Contains("InstantPreferenceAllowed(facts.LiveBattle,guid)") &&
                src.Contains("CurrentInstantPreference(b,viewer,facts.ViewerTurn") &&
                src.Contains("OrderBattleSetInstantResolve(entity, viewer)") &&
                !src.Contains("new OrderBattleInstantResolve("),"Final dispatch guard missing.");
        });
    }
}
