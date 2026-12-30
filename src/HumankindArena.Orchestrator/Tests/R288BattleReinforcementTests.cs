using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Sim = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // A single accepted order and two separate player observations. The
    // current-hex checks belong to the second observation, never to the ticket.
    private sealed class JoinRead288
    {
        internal readonly GameActionCommandDto Cmd = new(){ActionId="join-test",ActionType="join_battle",
            Parameters=new(){["armyGuid"]="21",["battleGuid"]="55"}};
        internal readonly GameActionResultDto Ticket = new(){ActionId="join-test",ActionType="join_battle",
            OrderType="OrderJoinBattle",Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",
            PostOrderResponseValue=1,OutcomeKind=OrderOutcomeKind.PendingOrUnverified};
        internal readonly EmpireCompleteHumanView Before=Page(10),After=Page(13);
        internal BattleCompleteState Battle=>After.Military.ActiveBattles.Single();
        internal BattleReinforcementDto Row=>Battle.Reinforcements.Single();

        private static EmpireCompleteHumanView Page(int frame)=>new(){
            Meta=new(){EmpireIndex=0,Turn=3,SandboxFrame=frame,WorldWidth=6,WorldHeight=4,
                IsAlive=true,GameId="test",LoadId="load",EmpireGuid=20,BridgeVersion=ArenaRelease.Current,
                NumberOfMajorEmpires=4,SeatObservationSequence=frame+2,CapturedAtUtc=DateTimeOffset.UnixEpoch.AddDays(1).AddSeconds(frame)},
            Map=new(){HexTilesIncluded=true,ExploredHexTiles=[
                new(){TileIndex=8,Column=2,Row=1,VisibilityState="LiveVisible",VisibleArmyGuid=21},
                new(){TileIndex=9,Column=3,Row=1,VisibilityState="LiveVisible"}]},
            Military=new(){OwnArmyCount=1,OwnArmiesTotalCount=1,
                OwnArmies=[new(){ArmyGuid=21,OwnerEmpireIndex=0,TileIndex=8,Column=2,Row=1,IsLocked=false,State="Idle",
                    UnitsTotalCount=1,Units=[new(){UnitGuid=22}],OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false}}],
                ActiveBattles=[new(){BattleGuid=55,ViewerBattleSlot=0,BattleState="ContenderRound",CurrentRound=1,
                    AttackerEmpireIndex=0,DefenderEmpireIndex=1,AttackerMainArmyGuid=30,
                    ViewerTurn=new(){EmpireIndex=0,BattleState="ContenderRound",OwnGroupRole="Attacker",ViewerRole="Attacker",
                        OwnContenderVerified=true,VisibleArenaTiles=[9],VisibleReinforcementEdges=[9]},
                    Reinforcements=[new(){ArmyGuid=21,EmpireIndex=0,TileIndex=8,OwnCandidate=true,Role="Attacker",
                        IsVisibleToViewer=true,CanJoin=true,CanJoinHere=true,OrderCheckFrame=frame,
                        PositionJoinAllowed=true,PositionJoinCheckFrame=frame}]}]}
        };

        internal void Approach()
        {
            Cmd.ActionType=Ticket.ActionType="goto_and_join_battle";
            Cmd.Parameters["tileIndex"]="9";Cmd.Parameters["maxTurns"]="1";
            Cmd.Parameters["acceptDirectTransition"]="true";Ticket.OrderType="OrderGoToAndJoinBattle";
            Row.DestinationTileIndex=9;Row.CanJoinAtDestination=true;
        }

        internal (OrderOutcomeKind Outcome,string Feedback) Read()=>
            Sim.VerifySimulationStateDiffOutcome(0,Cmd,Ticket,Before,After);

        internal void Check(string order,string position)
        {
            var (kind,text)=Read();
            Assert(kind==OrderOutcomeKind.PendingOrUnverified && text.Contains("Joined=PendingOrUnverified") &&
                text.Contains("Do not resubmit.") && text.Contains("Three checks are distinct:") &&
                text.Contains("OrderCheck="+order+",") && text.Contains("PositionCheck="+position+",") &&
                text.Contains(Cmd.ActionType=="goto_and_join_battle"?"Move reinforcement order accepted (Valid/Valid).":
                    "Direct reinforcement order accepted (Valid/Valid).") &&
                !text.Contains("Valid/Valid@") && !text.Contains("before retrying") && !text.Contains(":join:") &&
                !text.Contains("OccupiedPosition") && !text.Contains("0x10") && !text.Contains("F10") &&
                !text.Contains("F14") && !text.Contains("joined battle") && text.Length<440,
                "Pending reinforcement text conflated dispatch, the current square or actual membership.");
        }
    }

    private static void RunBattleReinforcement288(Action<string,Action> run)
    {
        run("R288 battle reinforcement keeps accepted direct and combined orders separate from current checks",()=>{
            foreach(bool move in new[]{false,true}){
                var x=new JoinRead288();
                if(move)x.Approach();
                x.Row.CanJoin=x.Row.CanJoinHere=false;
                x.Row.PositionJoinAllowed=false;
                x.Row.PositionJoinFailure=new(){EnumType="BattleReinforcementFailureFlags",MaskHex="0x80",Names=["CannotIncludeRetreatingArmy"]};
                x.Check("False@F13","Blocked:CannotIncludeRetreatingArmy@F13");
                x.Row.CanJoin=x.Row.CanJoinHere=true;
                x.Check("True@F13","Blocked:CannotIncludeRetreatingArmy@F13");
                x.Row.CanJoin=x.Row.CanJoinHere=null;x.Row.OrderCheckFrame=null;
                x.Check("Unknown","Blocked:CannotIncludeRetreatingArmy@F13");
                x.Battle.Reinforcements.Clear();
                x.Check("Unknown","Unknown");
            }
        });
        run("R288 battle reinforcement requires each current frame independently and keeps masked occupancy unknown",()=>{
            var x=new JoinRead288();x.Check("True@F13","Allowed@F13");
            foreach(int? frame in new int?[]{10,14,null}){
                x.Row.OrderCheckFrame=frame;x.Check("Unknown","Allowed@F13");
                x.Row.OrderCheckFrame=13;x.Row.PositionJoinCheckFrame=frame;x.Check("True@F13","Unknown");
                x.Row.PositionJoinCheckFrame=13;
            }
            x.Row.CanJoin=false;x.Check("Unknown","Allowed@F13");
            x.Row.CanJoin=true;x.Row.PositionJoinFailure=new(){EnumType="BattleReinforcementFailureFlags",
                MaskHex="0x10",Names=["OccupiedPosition"]};
            x.Check("True@F13","Unknown");
            x.Row.PositionJoinAllowed=false;x.Check("True@F13","Unknown");
            x.Row.PositionJoinFailure=null;x.Row.PositionJoinAllowed=null;x.Check("True@F13","Unknown");
        });
        run("R288 battle reinforcement rejects ambiguous, stale, non-viewer or wrong-tile readings",()=>{
            foreach(var edit in new Action<JoinRead288>[]{
                x=>x.Row.OwnCandidate=false,x=>x.Row.IsVisibleToViewer=false,x=>x.Row.EmpireIndex=1,
                x=>x.Row.ArmyGuid=31,x=>x.Row.TileIndex=9,x=>x.Battle.Reinforcements.Add(x.Row),
                x=>x.After.Military.OwnArmies.Add(x.After.Military.OwnArmies[0]),
                x=>x.After.Military.OwnArmies.Clear(),x=>x.After.Military.OwnArmies[0].OwnerEmpireIndex=1,
                x=>x.After.Military.OwnArmies[0].Column=3,x=>x.Battle.IsFinished=true,
                x=>x.Battle.ViewerTurn.EmpireIndex=1,x=>x.Battle.ViewerTurn.OwnContenderVerified=false,
                x=>x.Battle.ViewerTurn.BattleState="Deployment",x=>x.After.Map.HexTilesIncluded=false,
                x=>x.After.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged",
                x=>x.After.Map.ExploredHexTiles.Add(x.After.Map.ExploredHexTiles[0])
            }){
                var x=new JoinRead288();edit(x);x.Check("Unknown","Unknown");
            }
        });
        run("R288 battle reinforcement never claims a valid dispatch from a bad ticket or unmatched scope",()=>{
            foreach(var edit in new Action<JoinRead288>[]{
                x=>x.Ticket.ActionId="other",x=>x.Ticket.ActionType="create_battle",
                x=>x.Ticket.OrderType="OrderGoToAndJoinBattle",x=>x.Ticket.IsTimeout=true,
                x=>x.Ticket.PostOrderResponseValue=0,x=>x.Ticket.PostOrderResponse="Invalid",
                x=>x.Ticket.FailureCode="Failed",x=>x.Ticket.EngineFailureFlags=["Blocked"],
                x=>x.After.Meta.LoadId="later",x=>x.After.Meta.EmpireIndex=3,x=>x.After.Meta.SandboxFrame=10
            }){
                var x=new JoinRead288();edit(x);var (kind,text)=x.Read();
                Assert(kind!=OrderOutcomeKind.Applied && !text.Contains("order accepted") &&
                    !text.Contains("Valid/Valid") && !text.Contains("OrderCheck=True"),"Unbound ticket or state passed.");
            }
        });
        run("R288 battle reinforcement summaries preserve the full warning but keep both checks in the receipt",()=>{
            foreach(bool move in new[]{false,true}){
                var x=new JoinRead288();
                if(move)x.Approach();
                const ulong id=ulong.MaxValue-1;
                string key=id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                x.Cmd.Parameters["armyGuid"]=key;
                foreach(var view in new[]{x.Before,x.After}){
                    view.Military.OwnArmies.Single().ArmyGuid=id;
                    view.Military.ActiveBattles.Single().Reinforcements.Single().ArmyGuid=id;
                    view.Map.ExploredHexTiles[0].VisibleArmyGuid=id;
                }
                x.Row.CanJoin=x.Row.CanJoinHere=false;
                string scope=ToolSessionContext.BuildTargetScopeKey(TurnToolCatalog.AllSpecs["army_upkeep"],
                    new(){["armyId"]=key,["battleId"]="55",["op"]=move?"move_reinforce":"reinforce"});
                const string warning="WARNING [PendingOrUnverified] ";
                var (verdict,feedback)=x.Read();
                string full=warning+feedback;
                var signed=ToolDeliveryProof.Capture(full,0,3,x.Before,x.After,"army_upkeep");
                string first=full.Split('\n')[0];
                var ctx=new ToolSessionContext(3,0,null!,null!,null!,null!);
                ctx.RecordToolOutcomeForRejectionFeedback("army_upkeep",scope,false,OrderAudit.Pending,full);
                string summary=ctx.CollectTopUnrecoverableRejections().Single();
                Assert(verdict==OrderOutcomeKind.PendingOrUnverified && key==scope &&
                    summary=="[PendingOrUnverified @ army_upkeep("+key+")] "+first && summary.Length<=180 &&
                    first.Length<=220 && first.Contains("Join unconfirmed. Do not resubmit.") &&
                    first.EndsWith("order accepted (Valid/Valid).",StringComparison.Ordinal) &&
                    full.Contains("\nThree checks are distinct: OrderCheck=False@F13, PositionCheck=Allowed@F13, Joined=PendingOrUnverified.") &&
                    signed!=null && signed.HasFullBody(full) && !signed.HasFullBody(first),
                    "Truncated warning, leaked partial snapshot checks or signed only a short summary.");
                var next=Batch2BaseView(0);next.Meta.Turn=4;next.Meta.BridgeVersion=ArenaRelease.Current;
                string opening=TurnPromptAssembler.Assemble(next,new ManualRepository(),
                    previousTurnRejections:ctx.CollectTopUnrecoverableRejections()).PromptMarkdown;
                Assert(opening.Split(summary,StringSplitOptions.None).Length==2,
                    "The next-turn summary dropped, clipped or repeated the pending reinforcement alert.");
            }
        });
        run("R288 battle reinforcement retains positive participation and native rejection",()=>{
            var x=new JoinRead288();
            x.Battle.Reinforcements.Clear();
            var u=x.After.Military.OwnArmies[0];u.ViewerBattleSlot=0;u.OwnCondition.IsLockedByBattle=true;u.IsLocked=true;
            x.Battle.Report=new(){Available=true,Units=[new(){ArmyGuid=21,UnitGuid=22,EmpireIndex=0,IsVisibleToViewer=true}]};
            var yes=x.Read();
            Assert(yes.Outcome==OrderOutcomeKind.Applied && yes.Feedback.Contains("Own army 21 joined battle 55.") &&
                !yes.Feedback.Contains("Joined=PendingOrUnverified"),"A joined army became pending.");
            x=new JoinRead288();x.Ticket.Succeeded=false;x.Ticket.OrderResponse=x.Ticket.PostOrderResponse="Invalid";
            x.Ticket.PostOrderResponseValue=0;
            var no=x.Read();
            Assert(no.Outcome==OrderOutcomeKind.Failed && !no.Feedback.Contains("order accepted"),"A native rejection appeared accepted.");
        });
    }
}
