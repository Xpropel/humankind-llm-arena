using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunArmyCursor17Tests(Action<string,Action> Run)
    {
        ArmyDiagnostic11Tests(Run);
        static ArmyCompleteState Army(ulong id,int tile,int seat,params ulong[] ids) => new()
        {
            ArmyGuid=id,TileIndex=tile,Column=tile,Row=0,OwnerEmpireIndex=seat,
            UnitsTotalCount=ids.Length,Units=ids.Select(n=>new UnitCompleteState {UnitGuid=n}).ToList()
        };
        static EmpireCompleteHumanView Sample(int seat=1,int frame=22)
        {
            var v=TacticalView(seat);
            v.Meta.SandboxFrame=frame;
            v.Meta.IsAlive=true;
            v.Map.ExploredHexTiles=Enumerable.Range(0,5).Select(i=>new HexTileCompleteState {
                TileIndex=i,Column=i,Row=0,VisibilityState="LiveVisible"}).ToList();
            v.Military.OwnArmies=[Army(11,0,seat,4,7,9),Army(12,3,seat,13)];
            v.Military.VisibleForeignArmies.Clear();
            v.Military.ActiveBattles.Clear();
            return v;
        }
        static Dictionary<string,string> Args(string cursor="Move",bool submit=true)
        {
            var d=new Dictionary<string,string> {["armyId"]="11",["x"]=cursor=="Transfer"?"3":"2",["y"]="0",
                ["units"]=cursor is "Move" or "Transfer" ? "7,4":"4,7,9",["cursor"]=cursor,["ranged"]="false",["penultimate"]="-1"};
            if(cursor=="Transfer")d.Add("targetArmyId","12");
            if(submit)d.Add("acceptConditions","None");
            return d;
        }
        static GameActionCommandDto? Cmd(EmpireCompleteHumanView v,Dictionary<string,string> args) =>
            SimulationOrderToolHandler.TranslateToBridgeCommand("one","army_cursor_order",args,v).Cmd;
        static EngineFlags Flags(string type)=>new(){EnumType=type,Names=[],MaskHex="0x0"};
        static ArmyCursorAnswer Receive(ArmyCursorSelection q)=>new()
        {
            Selection=q,Frame=q.Source.FromFrame+1,RequestStatus="Completed",ActionAtPosition=q.Cursor,
            ForcedAction="None",PathResult="Success",Conditions=[Flags("PathArmyActionConditionFlags")],
            ArmyFailures=[Flags("ArmyActionFailureFlags_Part1"),Flags("ArmyActionFailureFlags_Part2")],
            PathFailures=[Flags("PathArmyActionFailureFlags")],
            Steps=[new(){Tile=1,TurnIndex=0,Transition="EnteringRiver",TransitionCost=1.123m,TransitionCostRaw=1123},
                new(){Tile=2,TurnIndex=1,Transition="None"}]
        };
        Run("Cursor17. Four players use the same nine native selections, inspection and submission are separate",()=>
        {
            Assert(TurnToolCatalog.AllSpecs["army_cursor_preview"].Cardinality==ToolCardinalityKind.ReadOnlyInspection &&
                EmpireTurnToolSession.ParallelSafeReadOnlyTools.Contains("army_cursor_preview") &&
                !EmpireTurnToolSession.ParallelSafeReadOnlyTools.Contains("army_cursor_order") &&
                !new SimulationOrderToolHandler().HandledTools.Contains("army_cursor_preview") &&
                new InspectionAndMetaToolHandler().HandledTools.Contains("army_cursor_preview"),"Mixed inspection and mutation.");
            foreach(int seat in Enumerable.Range(0,4))
            {
                var v=Sample(seat);
                foreach(var cursor in new[]{"Move","Transfer","Ransack","StealTrade","StealTerritory","WatchCity","ManipulateCity","DisruptDistrict","ExploitDistrict"})
                {
                    var err=ArmyCursorCommands.Read(Args(cursor,false),v,false,out var q);
                    var cmd=Cmd(v,Args(cursor));
                    Assert(q!=null && err==null && cmd!=null && cmd.ActionType=="army_cursor_order" &&
                        SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v)==null &&
                        q.Corresponds(ArmyCursorCommands.Bound(cmd,v)) &&
                        ActionAvailabilityEvaluator.EvaluateToolAvailability("army_cursor_order",v).IsAvailable,
                        $"Selection did not survive translation for {cursor} / {seat}. "+err);
                }
            }
        });
        Run("Cursor17. No implicit actor, fields, substituted route, malformed unit list or unconfirmed effects",()=>
        {
            var v=Sample();
            foreach(var cursor in new[]{"Move","Transfer","WatchCity"})
            {
                foreach(var key in Args(cursor).Keys)
                {
                    if (key is "penultimate" or "ranged") continue;
                    var a=Args(cursor);a.Remove(key);
                    Assert(Cmd(v,a)==null,"Missing parameter accepted. "+key);
                }
                var omitted=Args(cursor);
                omitted.Remove("penultimate");
                omitted.Remove("ranged");
                Assert(Cmd(v,omitted)!=null,"Omitting optional penultimate/ranged was rejected for "+cursor);
            }
            foreach(var pair in new[]{("units","7,7"),("units","4,9,7"),("units","7,13"),("x","2z"),("y","-1"),
                ("ranged","0"),("ranged","true"),("penultimate","0"),("maxTurns","1"),("targetArmyId","12"),
                ("acceptConditions","WillBreakSiege||"),("cursor","1"),("cursor","Attack"),("cursor","Move|Transfer")})
            {
                var a=Args();a[pair.Item1]=pair.Item2;
                Assert(Cmd(v,a)==null,"Unexpected cursor field. "+pair);
            }
            var order=Cmd(v,Args("Transfer"))!;
            Assert(order.Parameters["unitGuids"]=="7,4" && order.Parameters["targetArmyGuid"]=="12",
                "Player unit order or receiver changed.");
            var after=Sample();
            after.Military.OwnArmies[1].TileIndex=2;
            Assert(ArmyCursorCommands.Bound(order,after)==null,"Moved receiver accepted.");
            after=Sample();after.Military.OwnArmies[1].OwnerEmpireIndex=2;
            Assert(Cmd(after,Args("Transfer"))==null,"Foreign receiver accepted.");
            after=Sample();after.Military.OwnArmies[0].Units[1].UnitGuid=50;
            Assert(ArmyCursorCommands.Bound(order,after)==null,"Replaced unit accepted.");
            after=Sample();after.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
            Assert(Cmd(after,Args())==null,"Stale endpoint accepted.");
        });
        Run("Cursor17. Replies bind every step, seat and mask, including high bits, zeros and unknown cost",()=>
        {
            var v=Sample();
            var q=ArmyCursorCommands.Bound(Cmd(v,Args())!,v)!;
            var reply=Receive(q);
            reply.ArmyFailures[1].Names=["CannotUseAbilityAtSea"];
            reply.ArmyFailures[1].MaskHex="0x8000000000000000";
            string? Show()=>ArmyCursorCommands.Describe(v,q,reply);
            var text=Show();
            Assert(text!=null && text.Contains("8000000000000000") && text.Contains("1.123") &&
                text.Contains("cost unknown") && !text.Contains("use army_cursor_order"),"Failed check rendered as a valid move.");
            reply=Receive(q);reply.ArmyFailures[0].Names=["TargetIsADecoy"];reply.ArmyFailures[0].MaskHex="0x1";
            Assert(Show()==null,"Hidden cause displayed.");
            reply=Receive(q);reply.Steps[1].Tile=1;
            Assert(Show()==null,"Path to a different destination accepted.");
            reply=Receive(q);reply.Frame=21;Assert(Show()==null,"Stale cursor accepted.");
            reply=Receive(q);reply.ActionAtPosition="Attack";Assert(Show()==null,"Unexpected action substituted.");
            reply=Receive(q);reply.Selection=ArmyCursorCommands.Bound(Cmd(Sample(2),Args())!,Sample(2))!;
            Assert(Show()==null,"Another player supplied the answer.");
            reply=Receive(q);v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            Assert(Show()==null,"Hidden intermediate tile exposed.");
        });
        Run("Cursor17. Match order type, exact units and endpoint before accepting an applied result",()=>
        {
            var before=Sample();var after=Sample(frame:23);
            var cmd=Cmd(before,Args())!;
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderSplitAndGoTo",OrderResponse="Valid",PostOrderResponse="Valid",PathResultStatus="Success"};
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,before,after).Outcome==OrderOutcomeKind.Applied;
            Assert(!Applied(),"A receipt alone counted as a new roster.");
            after.Military.OwnArmies=[Army(11,0,1,9),Army(12,3,1,13),Army(99,2,1,4,7)];
            Assert(Applied(),"Observed new army did not match selected units.");
            ticket.OrderType="OrderGoTo";Assert(!Applied(),"Substitute order accepted.");
            ticket.OrderType="OrderGoToAndMerge";
            cmd=Cmd(before,Args("Transfer"))!;
            Assert(!Applied(),"Detached units treated as delivered.");
            after.Military.OwnArmies=[Army(11,0,1,9),Army(12,3,1,13,7,4)];
            Assert(Applied(),"Correct receiver not recognized.");
            after=Sample(frame:23);
            cmd=Cmd(before,Args("Ransack"))!;ticket.OrderType="OrderGoToAndRansack";
            after.Military.OwnArmies[0].GoToDestinationTileIndex=2;
            Assert(!Applied(),"A queued move was presented as an active operation.");
            after.Military.OwnArmies[0].TileIndex=2;
            after.Military.ActiveRansacks=[new(){ArmyEmpireIndex=1,ArmyGuid=11,TileIndex=2}];
            Assert(!Applied(),"An unallocated cursor shell was credited as an active ransack.");
            before.Military.OwnArmies[0].State="Idle";
            after.Military.OwnArmies[0].Column=2;
            after.Military.OwnArmies[0].State="Ransacking";
            var active=after.Military.ActiveRansacks.Single();
            active.Column=2; active.Row=0; active.InitialDuration=10; active.RemainingTurns=10;
            Assert(Applied(),"The selected operation did not appear in receipts.");
            active.RemainingTurns=0;
            Assert(!Applied(),"A depleted timer without a completion ticket was accepted.");
            active.RemainingTurns=10;
            ticket.IsTimeout=true;
            Assert(!Applied(),"An uncertain ticket cannot become a confirmed order.");
        });
    }
}
