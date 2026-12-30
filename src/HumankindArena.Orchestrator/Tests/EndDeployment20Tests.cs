using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void EndDeployment20Tests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Frame(bool returned=false,string role="Attacker",string phase="Deployment")
        {
            var v=TacticalView(1);var b=v.Military.ActiveBattles[0];var t=b.ViewerTurn;
            v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.IsAlive=true;
            v.Meta.IsReady=true;v.Meta.SandboxFrame=returned?337:332;
            b.AttackerEmpireIndex=role=="Attacker"?1:3;b.DefenderEmpireIndex=role=="Defender"?1:2;
            b.BattleState=t.BattleState=b.Report.SimulationBattleState=phase;
            b.CurrentRound=b.Report.RoundCount=phase=="ContenderRound"?0:-1;
            t.ViewerRole=role;t.OwnGroupRole=role=="Defender"?"Defender":"Attacker";
            t.OwnContenderVerified=true;t.RequireManualBattles=true;t.DeploymentReady=returned;
            t.ViewerDeploymentTiles=[0,1];
            return v;
        }
        static BattleCompleteState B(EmpireCompleteHumanView v)=>v.Military.ActiveBattles.Single();
        static GameActionCommandDto Command(EmpireCompleteHumanView a,string op=TacticalRules.EndPlacement)
        {
            var q=TacticalRules.Select(a,99,op==TacticalRules.EndPlacement?0UL:88UL,
                op is TacticalRules.Move or TacticalRules.Swap?1:-1,op,op==TacticalRules.Reorder?2:0);
            return new(){ActionId="chosen",ActionType="battle_tactical",Parameters=TacticalRules.Bind(q,op)};
        }
        static GameActionResultDto Ticket(EmpireCompleteHumanView a,bool observed=true,Action<JsonObject>? edit=null)
        {
            var cmd=Command(a);
            var sample=JsonSerializer.SerializeToNode(new {cmd.ActionId,Selection=TacticalRules.Resolve(a,cmd.Parameters),
                SelectionFrame=333,ObservedAtFrame=335,B(a).ViewerTurn.OwnGroupRole,DeploymentReady=true,
                EmpireIndex=a.Meta.EmpireIndex,EventType="EndDeployment"})!.AsObject();
            edit?.Invoke(sample);
            return JsonSerializer.Deserialize<GameActionResultDto>(JsonSerializer.Serialize(new {
                cmd.ActionId,cmd.ActionType,OrderType="OrderBattleEndDeployment",OrderResponse="Valid",PostOrderResponse="Valid",
                PostOrderResponseValue=1,Succeeded=true,ObservedEndDeployment=observed?sample:null
            }))!;
        }
        static OrderOutcomeKind Outcome(EmpireCompleteHumanView a,EmpireCompleteHumanView z,GameActionResultDto ticket,
            GameActionCommandDto? cmd=null)=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1,cmd??Command(a),ticket,a,z).Outcome;
        static bool Bound(GameActionCommandDto cmd,GameActionResultDto t)=>PlayerViewBoundary.Matches(1,
            new GameActionBatchRequest{ExpectedTurn=127,Commands=[cmd]},
            new GameActionBatchResponse{EmpireIndex=1,Turn=127,TotalCommands=1,SucceededCount=1,Results=[t]});

        run("Deployment20 both players and an actual reinforcement keep their personal end-deployment choice",()=>
        {
            foreach(string role in new[]{"Attacker","Defender","Reinforcement"})
            foreach(string phase in new[]{"Deployment","DeploymentAcknowledge","ContenderRound"})
            {
                var a=Frame(false,role);var z=Frame(true,role,phase);var ticket=Ticket(a);
                Assert(Bound(Command(a),ticket) && Outcome(a,z,ticket)==OrderOutcomeKind.Applied,
                    "Lost "+role+" in "+phase);
                if(role!="Reinforcement")
                {
                    B(z).ViewerTurn.OwnGroupRole=B(a).ViewerTurn.OwnGroupRole=role=="Attacker"?"Defender":"Attacker";
                    Assert(Outcome(a,z,Ticket(a))==OrderOutcomeKind.Applied,"A sortie was mistaken for a different participant.");
                }
            }
        });
        run("Deployment20 ready alone or a simultaneous global update is insufficient",()=>
        {
            var a=Frame();var z=Frame(true);
            Assert(Outcome(a,z,Ticket(a,false))==OrderOutcomeKind.PendingOrUnverified,"Missing processor evidence.");
            foreach(var change in new Action<GameActionResultDto>[]{
                t=>t.OrderType="OrderBattleDeploymentAcknowledge",t=>t.OrderType="OrderBattleEndRound",
                t=>t.OrderResponse="Invalid",t=>t.ActionId="early",t=>t.ActionType="confirm_battle",
                t=>t.PostOrderResponse="Invalid",t=>t.PostOrderResponseValue=null,t=>t.PostOrderResponseValue=0,
                t=>t.ObservedEndRound=new(),t=>t.ObservedDisband=new(),t=>t.ObservedLicenseChange=new(),
                t=>t.ObservedPingAcknowledgement="wrong",t=>t.EngagementReceipt="invalid",t=>t.IsTimeout=true})
            {
                var r=Ticket(a);change(r);
                Assert(!Bound(Command(a),r) && Outcome(a,z,r)!=OrderOutcomeKind.Applied,"Stale, mixed or wrong order.");
            }
            a.Meta.BridgeVersion=z.Meta.BridgeVersion="0.6.17";
            Assert(Outcome(a,z,Ticket(a,false))==OrderOutcomeKind.Applied,"Legacy replay unexpectedly changed.");
        });
        run("Deployment20 another actor, phase or callback identity is rejected at the transport boundary",()=>
        {
            var a=Frame();var z=Frame(true);var cmd=Command(a);
            foreach(var change in new Action<JsonObject>[]{
                x=>x["ActionId"]="old",x=>x["EmpireIndex"]=-1,x=>x["EmpireIndex"]=2,x=>x["OwnGroupRole"]="observer",
                x=>x["EventType"]="EndEmpireRound",x=>x["DeploymentReady"]=false,x=>x["DeploymentReady"]=null,
                x=>x["ObservedAtFrame"]=332,x=>x["SelectionFrame"]=null,x=>x["Selection"]!["BattleGuid"]=103,
                x=>x["Selection"]!["Round"]=0,x=>x["Selection"]!["BattleTurn"]=1,x=>x["Selection"]!["Viewer"]=0,
                x=>x["Selection"]!["Turn"]=126,x=>x["Selection"]!["Target"]="other",x=>x["Selection"]!["Unit"]=88})
            {
                var r=Ticket(a,edit:change);
                Assert(!Bound(cmd,r) && Outcome(a,z,r)!=OrderOutcomeKind.Applied,"A mixed processor receipt crossed the boundary.");
            }
            var duplicate=Ticket(a);cmd.Parameters["ignore"]="1";Assert(!Bound(cmd,duplicate),"Unmatched order arguments.");
        });
        run("Deployment20 a proof from a previous load, selection or another immutable frame stays pending",()=>
        {
            var a=Frame();var z=Frame(true);
            foreach(var change in new Action<JsonObject>[]{
                x=>x["SelectionFrame"]=331,x=>x["ObservedAtFrame"]=338,x=>x["OwnGroupRole"]="Defender",
                x=>x["Selection"]!["GameId"]="other",x=>x["Selection"]!["LoadId"]="other"})
                Assert(Outcome(a,z,Ticket(a,edit:change))==OrderOutcomeKind.PendingOrUnverified,"Different load, group or frame.");
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.SandboxFrame=332,v=>v.Meta.Turn++,v=>v.Meta.LoadId="other",v=>B(v).ViewerTurn.CurrentTurn++,
                v=>B(v).ViewerTurn.ForceAIControl=true,v=>B(v).ViewerTurn.OwnContenderVerified=null,
                v=>B(v).ViewerTurn.OwnGroupRole="Defender",v=>B(v).ViewerTurn.DeploymentReady=null,
                v=>B(v).ViewerTurn.PlayerControlEnabled=false,v=>B(v).IsFinished=true,v=>v.Military.ActiveBattles.Clear(),
                v=>v.Military.ActiveBattles.Add(B(v))})
            {
                z=Frame(true);change(z);
                Assert(Outcome(a,z,Ticket(a))!=OrderOutcomeKind.Applied,"Different or unverified return frame.");
            }
        });
        static (EmpireCompleteHumanView a,EmpireCompleteHumanView z,GameActionCommandDto cmd,GameActionResultDto ticket)
            Maneuver(string op)
        {
            var a=Frame(phase:"ContenderRound");var z=Frame(true,phase:"ContenderRound");
            foreach(var v in new[]{a,z})
            {
                var b=B(v);var unit=b.Report.Units[0];
                bool moved=v==z;
                if(op is TacticalRules.Deploy or TacticalRules.Reorder)
                {
                    var queue=new ReserveQueue{EntryAvailable=true,Reorderable=[88,89],Units=moved?[89,88]:[88,89]};
                    b.ViewerTurn.OwnReserves.Add(queue);
                    b.Report.Units.Add(new(){EmpireIndex=1,UnitGuid=45,BattleUnitGuid=89,IsVisibleToViewer=true,
                        IsUndeployed=true,BattleUnitState="Reserve",ViewerTurn=new()});
                    if(moved && op==TacticalRules.Deploy)
                    {
                        queue.Units=[89];queue.Reorderable=[89];unit.TileIndex=unit.Column=1;
                    }
                    else {unit.IsUndeployed=true;unit.BattleUnitState="Reserve";unit.TileIndex=unit.Column=-1;}
                }
                else
                {
                    if (moved)unit.TileIndex=unit.Column=1;
                    if (op==TacticalRules.Swap)b.Report.Units.Add(new(){EmpireIndex=1,UnitGuid=45,BattleUnitGuid=89,
                        TileIndex=moved?0:1,Column=moved?0:1,Row=0,IsVisibleToViewer=true,BattleUnitState="Deployed",ViewerTurn=new()});
                }
            }
            var cmd=Command(a,op);
            var ticket=new GameActionResultDto {ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OrderType=op switch {
                    TacticalRules.Move=>"OrderBattleMove",TacticalRules.Swap=>"OrderBattleMoveSwap",
                    TacticalRules.Deploy=>"OrderBattleUnitConfirmDeployment",TacticalRules.Reorder=>"OrderBattleChangeReserveUnitOrder",
                    _=>throw new ArgumentException(nameof(op))}};
            return(a,z,cmd,ticket);
        }
        run("Deployment20 moves, swaps, reserve changes and entry use the matching personal native order",()=>
        {
            foreach(var op in new[]{TacticalRules.Move,TacticalRules.Swap,TacticalRules.Deploy,TacticalRules.Reorder})
            {
                var (a,z,c,t)=Maneuver(op);
                Assert(Outcome(a,z,t,c)==OrderOutcomeKind.Applied,"Lost actual "+op);
                t.OrderType="OrderBattleEndDeployment";
                Assert(Outcome(a,z,t,c)==OrderOutcomeKind.PendingOrUnverified,"Credited wrong order on "+op);
            }
        });
        run("Deployment20 stale movement, delegation and replacement of a swap partner do not verify the order",()=>
        {
            foreach(var op in new[]{TacticalRules.Move,TacticalRules.Swap,TacticalRules.Deploy,TacticalRules.Reorder})
            foreach(var alter in new Action<BattleCompleteState>[]{
                b=>b.ViewerTurn.OwnGroupRole="Defender",b=>b.Report.RoundCount++,b=>b.ViewerTurn.ForceAIControl=true,
                b=>b.Report.SimulationBattleState="Deployment",b=>b.ViewerTurn.OwnContenderVerified=null})
            {
                var (a,z,c,t)=Maneuver(op);alter(B(z));
                Assert(Outcome(a,z,t,c)!=OrderOutcomeKind.Applied,"Stale "+op);
            }
            var swap=Maneuver(TacticalRules.Swap);
            B(swap.z).Report.Units.Single(u=>u.BattleUnitGuid==89).UnitGuid++;
            Assert(Outcome(swap.a,swap.z,swap.ticket,swap.cmd)!=OrderOutcomeKind.Applied,"Replacement unit.");
        });
        run("Deployment20 the exact execution observer and journal contain no foreign rows or global readiness",()=>
        {
            var wire=typeof(GameActionResultDto).GetProperty("ObservedEndDeployment")?.PropertyType;
            Assert(wire!=null && typeof(ActionAuditLine).GetProperty("ObservedEndDeployment")?.PropertyType==wire &&
                wire.GetProperties().Select(p=>p.Name).ToHashSet().SetEquals(new[]{"ActionId","Selection","SelectionFrame",
                    "ObservedAtFrame","OwnGroupRole","EventType","EmpireIndex","DeploymentReady"}),"Wrong evidence shape.");
            var text=V065Code("src/HumankindLLMBridge/Orders/OwnDeploymentEndObserver.cs");
            Assert(text.Contains("IBattleOrderProcessor.ProcessOrderBattleEndDeployment") &&
                text.Contains("ReferenceEquals(w.Order,__0)") && text.Contains("BattleReportActionTypes.EndDeployment") &&
                !text.Contains("PostAndWaitOrder") && !text.Contains("LocalEmpire"),"Observer must be read only.");
        });
    }
}
