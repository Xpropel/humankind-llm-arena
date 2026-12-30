using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void Siege20Tests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Frame(int seat=2,bool returned=false)
        {
            var v=TacticalView(seat);
            var b=v.Military.ActiveBattles.Single();
            var t=b.ViewerTurn;
            v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.IsAlive=true;
            v.Meta.Turn=356;v.Meta.SandboxFrame=returned?53:52;v.Meta.IsReady=null;
            b.AttackerEmpireIndex=1;b.DefenderEmpireIndex=2;
            b.BattleState=t.BattleState=b.Report.SimulationBattleState="Siege";
            b.BattleType="Siege";b.CurrentRound=null;b.Report.RoundCount=-1;
            t.ViewerRole=t.OwnGroupRole=seat==1?"Attacker":"Defender";
            t.OwnContenderVerified=true;t.CanContinueSiegeNow=!returned;t.WantsToContinueSiege=returned;
            t.CanSurrenderNow=seat==2;t.CanAbandonSiegeNow=seat==1;
            v.Military.ActiveSieges.Add(new(){SiegeGuid=100,BattleGuid=b.BattleGuid,SiegeState="WaitTurn",
                BesiegerEmpireIndex=1,DefenderEmpireIndex=2,ViewerRole=seat==1?"Besieger":"Defender",
                CanLaunchAssault=seat==1,CanLaunchSortie=seat==2,IsVisibleToViewer=true,
                WaitingForBesiegerFirstAction=seat==2 || !returned});
            return v;
        }
        static SiegeSummaryDto Siege(EmpireCompleteHumanView v)=>v.Military.ActiveSieges.Single();
        static BattleCompleteState Battle(EmpireCompleteHumanView v)=>v.Military.ActiveBattles.Single();
        static List<string> Actions(EmpireCompleteHumanView v)=>
            EnginePanelInspector.EvaluateLiveSiegeDecision(Siege(v),v).AllowedSiegeCommands;
        static string? Pre(EmpireCompleteHumanView v)=>SimulationOrderToolHandler.ValidateBattleActionPreflight(
            v,new(){{"battleGuid","99"},{"decision","continue"}},"manage_siege");
        static bool Allowed(EmpireCompleteHumanView v)=>EmpireTurnToolSession.CombatInputAllowed(
            "siege_command",new(){{"battleId","99"},{"action","continue"}},v);
        static GameActionCommandDto Cmd(EmpireCompleteHumanView v)=>SimulationOrderToolHandler.TranslateToBridgeCommand(
            "wait-1","siege_command",new(){{"battleId","99"},{"action","continue"}},v).Cmd!;
        static GameActionResultDto Ticket()=>new(){ActionId="wait-1",ActionType="manage_siege",
            OrderType="OrderBattleContinueSiege",Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",
            PostOrderResponseValue=1};
        static OrderOutcomeKind Verify(EmpireCompleteHumanView a,EmpireCompleteHumanView z,
            GameActionResultDto? ticket=null,GameActionCommandDto? cmd=null)=>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(a.Meta.EmpireIndex,
                cmd??Cmd(a),ticket??Ticket(),a,z).Outcome;
        run("Siege20 each verified leader may continue or endure before the besieger acts without a mandatory vote",()=>
        {
            foreach(int seat in new[]{1,2})
            {
                var v=Frame(seat);
                var cmd=Cmd(v);
                Assert(Pre(v)==null && Actions(v).Contains("continue") && Allowed(v) &&
                    cmd.ActionType=="manage_siege" && cmd.Parameters.Count==2 &&
                    cmd.Parameters["decision"]=="continue" && cmd.Parameters["battleGuid"]=="99",
                    "The participant's one explicit order was lost or changed.");
                Assert(!MandatoryDecisionService.BattleRequiresViewerCommandNow(v,Battle(v)),
                    "An optional wait blocked turn completion.");
            }
        });
        run("Siege20 a closed or unavailable native first-action window disallows a separate vote only",()=>
        {
            foreach(int seat in new[]{1,2})
            foreach(bool? waiting in new bool?[]{false,null})
            {
                var v=Frame(seat);Siege(v).WaitingForBesiegerFirstAction=waiting;
                var allowed=Actions(v);
                Assert(!allowed.Contains("continue") && !Allowed(v) && Pre(v)?.Contains("SiegeActionNotAllowed")==true &&
                    allowed.Order().SequenceEqual(seat==1?new[]{"abandon","assault"}:new[]{"sortie","surrender"}),
                    "The looser validator displaced the UI gate or removed another choice.");
                string hint=EnginePanelInspector.FormatCurrentSiegeOptions(Siege(v),v);
                Assert(hint.Contains("requires no order") && !MandatoryDecisionService.BattleRequiresViewerCommandNow(v,Battle(v)),
                    "A passive wait has no order to send.");
            }
            var old=Frame();old.Meta.BridgeVersion="0.6.17";Siege(old).WaitingForBesiegerFirstAction=false;
            Assert(Actions(old).Contains("continue"),"A v17 archive was silently rewritten.");
        });
        run("Siege20 require the exact own side, active contender, window and no previous preference",()=>
        {
            foreach(Action<EmpireCompleteHumanView> alter in new Action<EmpireCompleteHumanView>[]{
                v=>Battle(v).ViewerTurn.OwnGroupRole="Attacker",v=>Battle(v).ViewerTurn.ViewerRole="Reinforcement",
                v=>Battle(v).ViewerTurn.CurrentTurn=-1,v=>Battle(v).ViewerTurn.OwnContenderVerified=null,
                v=>Battle(v).ViewerTurn.WantsToContinueSiege=null,v=>Battle(v).ViewerTurn.WantsToContinueSiege=true,
                v=>Battle(v).ViewerTurn.CanContinueSiegeNow=null,v=>Battle(v).ViewerTurn.CanContinueSiegeNow=false,
                v=>Siege(v).SiegeGuid=0,v=>Siege(v).SiegeDataStale=true,v=>Siege(v).BattleGuid=900,
                v=>v.Meta.EmpireIndex=3,v=>Battle(v).ViewerTurn.EmpireIndex=1})
            {
                var v=Frame();alter(v);
                Assert(!Allowed(v) && !Actions(v).Contains("continue") && Pre(v)!=null,"Inadequate evidence became an order.");
            }
        });
        run("Siege20 final submission rechecks the live identity and action window after the menu was built",()=>
        {
            var a=Frame();
            var method=typeof(TacticalGuard).GetMethod("CurrentContinuation");
            bool Can(BattleViewerTurnDto t,bool? live)=>method?.Invoke(null,[Siege(a),Battle(a),2,t,live]) is true;
            var fresh=Battle(Frame()).ViewerTurn;fresh.ViewerRole=null;
            Assert(Can(fresh,true) && !Can(fresh,false) && !Can(fresh,null),"Transient eligibility was reused.");
            foreach(Action<BattleViewerTurnDto> alter in new Action<BattleViewerTurnDto>[]{
                t=>t.CurrentTurn++,t=>t.EmpireIndex=3,t=>t.OwnGroupRole="Attacker",t=>t.OwnContenderVerified=false,
                t=>t.CanContinueSiegeNow=false,t=>t.WantsToContinueSiege=true,t=>t.BattleState="Confirmation"})
            {
                var t=Battle(Frame()).ViewerTurn;alter(t);Assert(!Can(t,true),"Live participant changed.");
            }
            var post=V065Code("src/HumankindLLMBridge/Orders/PlayerBattleOrders.cs");
            var merge=V065Code("src/HumankindLLMBridge/Extractors/SiegeDataMerge.cs");
            Assert(post.Contains("TacticalGuard.CurrentContinuation(") && post.Contains("LiveSiegeWaiting(") &&
                merge.Contains("BattleRoundReader.NativeBattleGuid(simBattle)") && !merge.Contains("ReadSiegeMergeEntityGuid(simBattle)") &&
                merge.Contains("ReferenceEquals(FiSiegeMergeSiegeBattle"),"Wrong GUID type or no final live link.");
        });
        run("Siege20 a matched receipt verifies this seat's change without requiring an opponent's action",()=>
        {
            foreach(int seat in new[]{1,2})
            {
                var a=Frame(seat);var z=Frame(seat,true);
                Assert(Verify(a,z)==OrderOutcomeKind.Applied && !Allowed(z),"Own preference not preserved.");
                var b=Battle(z);b.BattleState=b.ViewerTurn.BattleState="SiegeContinued";
                Siege(z).WaitingForBesiegerFirstAction=false;b.ViewerTurn.CanContinueSiegeNow=null;
                Assert(Verify(a,z)==OrderOutcomeKind.Applied,"Native transition lost the actor's preference.");
                b.ViewerTurn.WantsToContinueSiege=false;
                Assert(Verify(a,z)!=OrderOutcomeKind.Applied,"Closing the UI window was treated as this actor's input.");
            }
        });
        run("Siege20 stale receipts, unrelated changes and ambiguous frames cannot prove continuation",()=>
        {
            var a=Frame();var z=Frame(2,true);
            foreach(Action<GameActionResultDto> alter in new Action<GameActionResultDto>[]{
                t=>t.ActionId="earlier",t=>t.ActionType="confirm_battle",t=>t.OrderType="OrderBattleConfirmation",
                t=>t.PostOrderResponseValue=null,t=>t.PostOrderResponse="Invalid",t=>t.OrderResponse="Invalid"})
            {
                var ticket=Ticket();alter(ticket);
                Assert(Verify(a,z,ticket)!=OrderOutcomeKind.Applied,"Unrelated or incomplete ticket.");
            }
            var cmd=Cmd(a);cmd.Parameters["operation"]="continue";
            Assert(Verify(a,z,cmd:cmd)!=OrderOutcomeKind.Applied,"Conflicting command shape.");
            foreach(Action<EmpireCompleteHumanView> alter in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.Turn++,v=>v.Meta.LoadId="other",v=>v.Meta.SandboxFrame--,v=>v.Meta.IsReady=true,
                v=>Siege(v).SiegeGuid++,v=>Siege(v).SiegeDataStale=true,v=>Siege(v).DefenderEmpireIndex=0,
                v=>Battle(v).ViewerTurn.CurrentTurn++,v=>Battle(v).ViewerTurn.OwnGroupRole="Attacker",
                v=>Battle(v).ViewerTurn.CanContinueSiegeNow=true,v=>Battle(v).ViewerTurn.OwnContenderVerified=null,
                v=>v.Military.ActiveSieges.Add(Siege(v)),v=>v.Military.ActiveBattles.Clear(),v=>v.Military.ActiveSieges.Clear()})
            {
                z=Frame(2,true);alter(z);
                Assert(Verify(a,z)!=OrderOutcomeKind.Applied,"Ambiguous participant, clock or siege.");
            }
        });
        run("Siege20 operator evidence preserves the first-action window and only this participant's selection",()=>
        {
            var a=Frame();var z=Frame(2,true);var command=Cmd(a);
            JsonElement View(EmpireCompleteHumanView v)=>JsonSerializer.SerializeToElement(
                BattleOrderObservation.Select(v,command,a)).GetProperty("OwnBattle");
            var before=View(a).GetProperty("OwnSiege");var after=View(z).GetProperty("OwnSiege");
            Assert(before.GetProperty("WaitingForBesiegerFirstAction").GetBoolean() &&
                !before.GetProperty("WantsToContinueSiege").GetBoolean() &&
                after.GetProperty("WantsToContinueSiege").GetBoolean() &&
                after.EnumerateObject().Count()==4,"Missing preference or extra detail.");
            Siege(z).SiegeGuid++;
            Assert(View(z).GetProperty("OwnSiege").ValueKind==JsonValueKind.Null,"A different siege filled the journal.");
        });
    }
}
