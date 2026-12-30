using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Sim = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Synthetic scoped DTOs. No bridge, recorder, model or asynchronous polling.
    private sealed class ManualMove287
    {
        internal const string Summary = "Own order 83 | F12 (3,3) MP 6/6, no prior target | F17 (3,2) MP 0/4 | "+
            "selected (7,1) active. Arrival unconfirmed. Continue action unavailable now.";
        internal const string Caution = " Map marker unconfirmed at the reported position. "+
            "Check the military panel and map_hex there before targeting. Do not repeat move_army to check progress.";
        internal const string Transition = " AutoExplore changed True -> False for army 83 (F12 -> F17). "+
            "It is already off. No disable order needed.";
        internal readonly GameActionCommandDto Cmd = new(){ActionId="sample-step",ActionType="move_army",
            Parameters=new(){["armyGuid"]="83",["tileIndex"]="17",["maxTurns"]="4"}};
        internal readonly GameActionResultDto Ticket = new(){ActionId="sample-step",ActionType="move_army",
            OrderType="OrderGoTo",Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",
            PostOrderResponseValue=1,PathResultStatus="Success",OutcomeKind=OrderOutcomeKind.PendingOrUnverified};
        internal readonly LlmToolCall Call = new(){Id="sample-step",Name="move_army",
            ArgumentsJson="""{"armyId":"83","x":7,"y":1,"maxTurns":4}"""};
        internal readonly EmpireCompleteHumanView A,B;
        internal ArmyCompleteState First=>A.Military.OwnArmies[0];
        internal ArmyCompleteState Last=>B.Military.OwnArmies[0];

        internal ManualMove287(bool marked=false,bool reserve=false)
        {
            A=Page(false,true,reserve);
            B=Page(true,marked,reserve);
        }

        private static EmpireCompleteHumanView Page(bool moved,bool marked,bool reserve)
        {
            var v=new EmpireCompleteHumanView();
            var m=v.Meta;
            m.BridgeVersion="0.6.20";m.GameId="sample-game";m.LoadId="sample-load";
            m.EmpireIndex=1;m.EmpireGuid=771;m.Turn=7;m.IsAlive=true;m.IsReady=false;m.NumberOfMajorEmpires=4;
            m.WorldSeed=null;m.WorldWidth=10;m.WorldHeight=6;m.WorldWrap=true;
            m.SandboxFrame=moved?17:12;m.SeatObservationSequence=moved?8:7;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
            int tile=moved?23:33,mp=moved?0:1;
            v.UnavailableSections=[];v.Map.HexTilesIncluded=true;v.Map.VisibleCollectibles=[];
            v.Map.TotalWorldTiles=v.Map.ExploredTileCount=v.Map.VisibleTileCount=60;
            v.Map.ExploredHexTiles=[];
            for(int i=0;i<60;i++)v.Map.ExploredHexTiles.Add(new(){TileIndex=i,Column=i%10,Row=i/10,
                TerritoryIndex=4,VisibilityState="LiveVisible",IsWater=i==33,NodeFlags="Stoppable",
                VisibleArmyGuid=i==tile && marked?83UL:reserve && i==35?93UL:reserve && i==36?95UL:0UL});
            var side=v.Military;
            side.VisibleForeignArmies=[];side.OwnSquadrons=[];side.ActiveBattles=[];
            side.OwnArmies=[new(){ArmyGuid=83,OwnerEmpireIndex=1,TileIndex=tile,Column=tile%10,Row=tile/10,
                TerritoryIndex=4,State="Idle",IsLocked=false,IsRetreating=false,IsAutoExplore=!moved,
                IsOnWater=!moved,CanMoveOnWater=true,MovementSpeed=moved?4:6,
                GoToDestinationTileIndex=moved?17:null,GoToDestinationTurn=moved?2:null,
                OwnCondition=new(){OwnRosterVerified=true,HasGoToAction=moved,CanFurtherGoToAction=false,
                    IsLockedByBattle=false,AwakeState="Awake"},UnitsTotalCount=1,
                Units=[new(){UnitGuid=84,DefinitionName="Probe",HealthRatio=1,MovementRatio=mp,MovementRatioExact=mp}]}];
            if(reserve){
                side.OwnArmies.Add(new(){ArmyGuid=93,OwnerEmpireIndex=1,TileIndex=35,Column=5,Row=3,
                    TerritoryIndex=4,State="Idle",IsLocked=true,IsAutoExplore=false,ViewerBattleSlot=0,
                    OwnCondition=new(){OwnRosterVerified=true,HasGoToAction=false,CanFurtherGoToAction=false,
                        IsLockedByBattle=true},UnitsTotalCount=1,Units=[new(){UnitGuid=94}]});
                side.VisibleForeignArmies.Add(new(){ArmyGuid=95,OwnerEmpireIndex=2,TileIndex=36,Column=6,Row=3,
                    TerritoryIndex=4,ViewerBattleSlot=0});
                side.ActiveBattles.Add(new(){BattleGuid=97,BattleType="Normal",BattleState="Confirmation",
                    BattleTileIndex=35,BattleColumn=5,BattleRow=3,ViewerBattleSlot=0,AttackerEmpireIndex=1,
                    DefenderEmpireIndex=2,AttackerMainArmyGuid=93,DefenderMainArmyGuid=95,
                    ViewerTurn=new(){EmpireIndex=1,OwnContenderVerified=true,ViewerRole="Attacker",
                        OwnGroupRole="Attacker",BattleState="Confirmation"},
                    Report=new(){Units=[new(){BattleUnitGuid=98,UnitGuid=94,ArmyGuid=93,EmpireIndex=1,IsVisibleToViewer=true}]},
                    Reinforcements=[new(){ArmyGuid=83,EmpireIndex=1,TileIndex=tile,OwnCandidate=true,Role="Attacker",
                        CanJoin=false,CanJoinHere=false,PositionJoinAllowed=false,DestinationTileIndex=-1,
                        OrderCheckFrame=m.SandboxFrame,PositionJoinCheckFrame=m.SandboxFrame,IsVisibleToViewer=true}]});
            }
            side.OwnArmyCount=side.OwnArmiesTotalCount=side.OwnArmies.Count;
            return v;
        }

        internal string Core()
        {
            var w=Sim.MarchWindow.Open(A,Cmd,Ticket) ?? throw new InvalidOperationException("missing sample window");
            w.Add(B);
            var result=Sim.VerifySimulationStateDiffOutcome(1,Cmd,Ticket,A,B);
            Assert(result.Outcome==OrderOutcomeKind.Applied,"unexpected sample outcome");
            var (march,text)=w.DescribeArrival(result.Feedback,B,Cmd,Ticket,Call);
            Assert(march==null && text==result.Feedback && !text.Contains('\n') &&
                text.StartsWith("Army `83` now at `(3,2)` in Terr#4 ",StringComparison.Ordinal) &&
                text.Contains("Disembarked Water->Land") && text.Contains("MultiTurnGoTo=`(7,1)`") &&
                text.Contains("Destination (7,1) remains active. Arrival is unconfirmed.") &&
                text.EndsWith(Transition,StringComparison.Ordinal),"a change of mode was mistaken for a sampled path");
            return Sim.WithMarchDetails(text,march,"");
        }

        // Same last formatter as the production move and MovementWire280Tests.
        internal string Append(string text)
        {
            var method=typeof(Sim).GetMethod("WithMovePair",System.Reflection.BindingFlags.NonPublic|
                System.Reflection.BindingFlags.Static) ?? throw new InvalidOperationException("missing move formatter");
            return (string)method.Invoke(null,new object[]{text,Cmd,Ticket,A,B})!;
        }
    }

    private static void RunManualMove287(Action<string,Action> run)
    {
        static void Bound(bool marked,bool reserve)
        {
            var x=new ManualMove287(marked,reserve);
            string core=x.Core();
            Assert(FoundingMovement.MoveOrderLine(x.A,x.B,83,17)=="","generic order pair was widened");
            string vm=x.Append(core);
            string expected=core+"\n"+ManualMove287.Summary+(marked?"":ManualMove287.Caution);
            Assert(vm==expected && !vm.Contains("reached.") && !vm.Contains("arrival confirmed",StringComparison.OrdinalIgnoreCase) &&
                !vm.Contains("Observed army 83 positions") && !vm.Contains("Observed MP "),
                "expected exactly two readings with independent speeds and the correct marker status");
            x.Ticket.VerificationMessage=vm;
            x.Ticket.OutcomeKind=OrderOutcomeKind.Applied;
            Assert(x.Append(core)==vm && x.Append(vm)==vm,"replay changed or duplicated the pair");
            string body="SUCCESS: "+vm;
            var proof=ToolDeliveryProof.Capture(body,1,7,x.A,x.B,x.Call.Name,x.Call.ArgumentsJson,action:x.Call.Id);
            Assert(proof is {MovePairVersion:1,March:null,InputFrame:12,ReturnedFrame:17,InputObservation:7,ReturnedObservation:8} &&
                proof.InputCapturedAtUtc==x.A.Meta.CapturedAtUtc && proof.ReturnedCapturedAtUtc==x.B.Meta.CapturedAtUtc &&
                proof.BodyChars==body.Length && proof.HasFullBody(body) && !proof.HasFullBody("SUCCESS: "+core) &&
                !proof.HasFullBody(body.Replace("MP 0/4","MP 1/4")) &&
                (marked || !proof.HasFullBody(body[..^ManualMove287.Caution.Length])),
                "unbound readings or synthetic March");
            Assert(!Sim.InitialMovePair(x.Cmd,x.Ticket,x.A,x.B,83,17),
                "a supplemental observation started a new history chain");
        }

        run("R287 manual order preserves both MP readings and qualifies an absent end marker",()=>Bound(false,false));
        run("R287 unjoined reinforcement candidate is distinct from a battle participant",()=>Bound(false,true));
        run("R287 exact own marker does not generate a missing-marker warning",()=>Bound(true,false));

        // Reuse an authentic clean first line against each altered input. This exercises the last
        // guard even when a real dispatch would already have stopped at the verification step.
        static void Denied(string label,Action<ManualMove287> change,bool reserve=false)
        {
            foreach(bool marked in new[]{false,true}){
                var x=new ManualMove287(marked,reserve);
                string text=x.Core();
                change(x);
                Assert(x.Append(text)==text,label+" passed the final guard, marked="+marked);
            }
        }

        run("R287 manual reading binds the command and native ticket",()=>{
            Denied("action id",x=>x.Ticket.ActionId="elsewhere");
            Denied("action kind",x=>x.Ticket.ActionType="further_actions");
            Denied("native order",x=>x.Ticket.OrderType="OrderGoToAndCreateBattle");
            Denied("not sent",x=>x.Ticket.Succeeded=false);
            Denied("timeout",x=>x.Ticket.IsTimeout=true);
            Denied("engine",x=>x.Ticket.EngineFailureFlags=["Blocked"]);
            Denied("code",x=>x.Ticket.FailureCode="Blocked");
            Denied("rejected",x=>x.Ticket.OutcomeKind=OrderOutcomeKind.Failed);
            Denied("pre",x=>x.Ticket.OrderResponse="Invalid");
            Denied("post",x=>x.Ticket.PostOrderResponse="Invalid");
            Denied("value",x=>x.Ticket.PostOrderResponseValue=2);
            Denied("path failed",x=>x.Ticket.PathResultStatus="Failed");
            Denied("path missing",x=>x.Ticket.PathResultStatus=null);
            Denied("different command",x=>x.Cmd.ActionType=x.Ticket.ActionType="further_actions");
            Denied("different army",x=>x.Cmd.Parameters["armyGuid"]="93");
            Denied("different selection",x=>x.Cmd.Parameters["tileIndex"]="16");
            Denied("noncanonical actor",x=>x.Cmd.Parameters["armyGuid"]="083");
            Denied("missing horizon",x=>x.Cmd.Parameters.Remove("maxTurns"));
            Denied("zero horizon",x=>x.Cmd.Parameters["maxTurns"]="0");
            Denied("noncanonical horizon",x=>x.Cmd.Parameters["maxTurns"]="04");
            Denied("other option",x=>x.Cmd.Parameters["acceptDirectTransition"]="true");
        });
        run("R287 manual reading binds own seat and both observations",()=>{
            Denied("seat",x=>x.B.Meta.EmpireIndex=2);
            Denied("actor owner",x=>x.First.OwnerEmpireIndex=2);
            Denied("empire",x=>x.B.Meta.EmpireGuid++);
            Denied("game",x=>x.B.Meta.GameId="other");
            Denied("load",x=>x.A.Meta.LoadId="other");
            Denied("turn",x=>x.B.Meta.Turn++);
            Denied("dead",x=>x.A.Meta.IsAlive=false);
            Denied("version",x=>x.A.Meta.BridgeVersion=x.B.Meta.BridgeVersion="0.6.19");
            Denied("scope",x=>x.B.Meta.WorldSeed=1);
            Denied("shape",x=>x.B.Meta.WorldWidth++);
            Denied("frame",x=>x.B.Meta.SandboxFrame=x.A.Meta.SandboxFrame);
            Denied("missing observation",x=>x.A.Meta.SeatObservationSequence=null);
            Denied("observation",x=>x.B.Meta.SeatObservationSequence=x.A.Meta.SeatObservationSequence);
            Denied("time",x=>x.B.Meta.CapturedAtUtc=x.A.Meta.CapturedAtUtc);
            Denied("partial",x=>x.A.UnavailableSections.Add("Military"));
        });
        run("R287 manual reading requires a new live route and an explicit exploration switch",()=>{
            Denied("unknown initial setting",x=>x.First.IsAutoExplore=null);
            Denied("unknown end setting",x=>x.Last.IsAutoExplore=null);
            Denied("still on",x=>x.Last.IsAutoExplore=true);
            Denied("old target",x=>x.First.GoToDestinationTileIndex=16);
            Denied("old turn",x=>x.First.GoToDestinationTurn=1);
            Denied("redirect",x=>{x.First.OwnCondition.HasGoToAction=true;x.First.GoToDestinationTileIndex=16;});
            Denied("unknown previous state",x=>x.First.OwnCondition.HasGoToAction=null);
            Denied("unknown state",x=>x.Last.OwnCondition.HasGoToAction=null);
            Denied("listed but inactive",x=>x.Last.OwnCondition.HasGoToAction=false);
            Denied("no target",x=>x.Last.GoToDestinationTileIndex=null);
            Denied("other target",x=>x.Last.GoToDestinationTileIndex=16);
            Denied("no estimate",x=>x.Last.GoToDestinationTurn=null);
            Denied("bad estimate",x=>x.Last.GoToDestinationTurn=-1);
            Denied("prior continue",x=>x.First.OwnCondition.CanFurtherGoToAction=true);
            Denied("can continue",x=>x.Last.OwnCondition.CanFurtherGoToAction=true);
            Denied("unknown continue",x=>x.Last.OwnCondition.CanFurtherGoToAction=null);
        });
        run("R287 identity, complete roster and battle evidence are independent of the marker",()=>{
            Denied("wrong id",x=>x.Last.ArmyGuid=89);
            Denied("roster unavailable",x=>x.First.OwnCondition.OwnRosterVerified=false);
            Denied("roster total",x=>x.B.Military.OwnArmiesTotalCount++);
            Denied("roster count",x=>x.A.Military.OwnArmyCount++);
            Denied("unit total",x=>x.Last.UnitsTotalCount++);
            Denied("unknown unit",x=>x.Last.Units[0].UnitGuid=null);
            Denied("substitution",x=>x.Last.Units[0].UnitGuid=85);
            Denied("shared member",x=>x.B.Military.OwnArmies[1].Units[0].UnitGuid=84,true);
            Denied("squadron",x=>x.A.Military.OwnSquadrons.Add(new(){Units=[new(){UnitGuid=84}]}));
            Denied("duplicate army",x=>x.B.Military.OwnArmies[1].ArmyGuid=83,true);
            Denied("lock",x=>x.Last.IsLocked=true);
            Denied("unknown lock",x=>x.First.IsLocked=null);
            Denied("battle lock",x=>x.First.OwnCondition.IsLockedByBattle=true);
            Denied("unknown battle lock",x=>x.Last.OwnCondition.IsLockedByBattle=null);
            Denied("retreat",x=>x.First.IsRetreating=true);
            Denied("not idle",x=>x.Last.State="Fighting");
            Denied("viewer slot",x=>x.Last.ViewerBattleSlot=0);
            Denied("engine slot",x=>x.First.NativeBattleIndex=0);
            Denied("main army",x=>x.B.Military.ActiveBattles[0].AttackerMainArmyGuid=83,true);
            Denied("main army on other side",x=>x.A.Military.ActiveBattles[0].DefenderMainArmyGuid=83,true);
            Denied("group",x=>x.A.Military.ActiveBattles[0].Report.Attacker=new(){ArmyGuid=83,LeaderEmpireIndex=1},true);
            Denied("battle army",x=>x.B.Military.ActiveBattles[0].Report.Units[0].ArmyGuid=83,true);
            Denied("battle member",x=>x.A.Military.ActiveBattles[0].Report.Units[0].UnitGuid=84,true);
        });
        run("R287 exact MP and unambiguous visible positions precede any manual reading",()=>{
            Denied("no initial MP",x=>x.First.Units[0].MovementRatioExact=null);
            Denied("divergent MP",x=>x.Last.Units[0].MovementRatio=.5f);
            Denied("speed",x=>x.First.MovementSpeed=0);
            Denied("unread map",x=>x.A.Map.HexTilesIncluded=false);
            Denied("hidden old position",x=>x.A.Map.ExploredHexTiles[33].VisibilityState="ExploredFogged");
            Denied("hidden position",x=>x.B.Map.ExploredHexTiles[23].VisibilityState="ExploredFogged");
            Denied("unseen destination",x=>x.A.Map.ExploredHexTiles[17].VisibilityState="ExploredFogged");
            Denied("lost destination",x=>x.B.Map.ExploredHexTiles[17].VisibilityState="Detected");
            Denied("duplicate cell",x=>x.B.Map.ExploredHexTiles.Add(x.B.Map.ExploredHexTiles[23]));
            Denied("territory",x=>x.A.Map.ExploredHexTiles[33].TerritoryIndex++);
            Denied("geometry",x=>x.B.Map.ExploredHexTiles[23].Column++);
            Denied("no initial marker",x=>x.A.Map.ExploredHexTiles[33].VisibleArmyGuid=0);
            Denied("foreign marker",x=>x.B.Map.ExploredHexTiles[23].VisibleArmyGuid=95);
            Denied("second marker",x=>x.B.Map.ExploredHexTiles[21].VisibleArmyGuid=83);
            Denied("same cell",x=>{var a=x.B.Military.OwnArmies[1];a.TileIndex=23;a.Column=3;a.Row=2;},true);
            Denied("foreign contact",x=>{var a=x.B.Military.VisibleForeignArmies[0];a.TileIndex=23;a.Column=3;a.Row=2;},true);
            Denied("reused id",x=>x.A.Military.VisibleForeignArmies[0].ArmyGuid=83,true);
            var gap=new ManualMove287();
            var original=gap.Core();
            gap.Last.Units[0].MovementRatioExact=.5m;
            gap.Last.Units[0].MovementRatio=.5f;
            Assert(gap.Append(original)==original,"missing marker with remaining MP received an unqualified summary");
        });
        run("R287 detached or repeated success text cannot generate order evidence",()=>{
            foreach(bool marked in new[]{false,true}){
                var x=new ManualMove287(marked);
                string line=x.Core();
                foreach(string other in new[]{
                    line.Replace("Army `83`","Army `85`"),
                    line.Replace("`(3,2)`","`(4,2)`"),
                    line.Replace("Terr#4","Terr#8"),
                    line.Replace("MultiTurnGoTo=`(7,1)`","MultiTurnGoTo=`(6,1)`"),
                    line.Replace("Destination (7,1)","Destination (6,1)"),
                    line.Replace("Arrival is unconfirmed.","Arrival is confirmed."),
                    line.Replace("F12 -> F17","F11 -> F17"),
                    line.Replace("True -> False","False -> True"),
                    line.Replace(ManualMove287.Transition,""),
                    line+ManualMove287.Transition,
                    line+"\nsecond line",
                    line+"\rtrailing text",
                    line+ManualMove287.Caution,
                    line+"\n"+ManualMove287.Summary})
                    Assert(line!=other && x.Append(other)==other,"unbound or preformatted text was extended");
            }
        });
        run("R287 an in-place switch is an observation only for the same complete owned group",()=>{
            foreach(string change in new[]{"none","partial","wrong-member","wrong-target","missing-flag","battle","two-owners","stale-clock","new-load"}){
                var x=new ManualMove287();
                x.Last.TileIndex=33;x.Last.Column=3;x.Last.Row=3;x.Last.IsOnWater=true;x.Last.MovementSpeed=6;
                x.B.Map.ExploredHexTiles[33].VisibleArmyGuid=83;
                switch(change){
                    case "partial": x.Last.UnitsTotalCount++; break;
                    case "wrong-member": x.Last.Units[0].UnitGuid=936; break;
                    case "wrong-target": x.Last.GoToDestinationTileIndex=18; break;
                    case "missing-flag": x.First.OwnCondition.OwnRosterVerified=null; break;
                    case "battle": x.Last.OwnCondition.IsLockedByBattle=true; break;
                    case "two-owners": x.B.Military.OwnArmies.Add(new(){ArmyGuid=81,OwnerEmpireIndex=1,
                        Units=[new(){UnitGuid=84}],UnitsTotalCount=1});break;
                    case "stale-clock": x.B.Meta.SeatObservationSequence=x.A.Meta.SeatObservationSequence;break;
                    case "new-load": x.B.Meta.LoadId="synthetic-next";break;
                }
                var r=Sim.VerifySimulationStateDiffOutcome(1,x.Cmd,x.Ticket,x.A,x.B);
                bool claimed=r.Feedback.Contains("AutoExplore changed",StringComparison.Ordinal);
                Assert(claimed==(change=="none"),"in-place switch proof "+change);
                if(claimed)Assert(r.Feedback.Contains("No displacement observed for this order.") &&
                    r.Feedback.Contains("Arrival is unconfirmed.") && !r.Feedback.Contains("Own order ") &&
                    !r.Feedback.Contains("caused",StringComparison.OrdinalIgnoreCase),"unsupported movement claim");
            }
        });
        run("R287 preserve concurrent economy observations without adding a detached route summary",()=>{
            foreach(bool marked in new[]{true,false}){
                foreach(int change in new[]{45,-5}){
                    var x=new ManualMove287(marked);
                    x.A.Economy.MoneyStock=26;
                    x.B.Economy.MoneyStock=26+change;
                    string original=x.Core();
                    Assert(original.Contains(" | Observed changes during movement [Money=") &&
                        original.Contains("Arrival is unconfirmed.") && original.EndsWith(ManualMove287.Transition,StringComparison.Ordinal),
                        "ordinary change or exploration observation lost");
                    Assert(x.Append(original)==original,"unverifiable compound receipt");
                }
                var sample=new ManualMove287(marked);
                string core=sample.Core();
                foreach(string bad in new[]{core.Replace("NewlyRevealedHexes=`+0`","NewlyRevealedHexes=`+7`"),
                    core.Replace("LiveCuriosityPins=`0`","LiveCuriosityPins=`1`"),
                    core.Replace(") Destination (",") unrelated. Destination (")}){
                    Assert(core!=bad && sample.Append(bad)==bad,"detached pin, reveal count or suffix");
                }
            }
        });
        run("R287 neither a stationary selection nor a completed move gets the transition summary",()=>{
            foreach(int tile in new[]{33,17}){
                var x=new ManualMove287();
                x.Last.TileIndex=tile;x.Last.Column=tile%10;x.Last.Row=tile/10;
                x.B.Map.ExploredHexTiles[tile].VisibleArmyGuid=83;
                if(tile==33){x.Last.IsOnWater=true;x.Last.MovementSpeed=6;}
                else{
                    x.Last.GoToDestinationTileIndex=null;x.Last.GoToDestinationTurn=null;
                    x.Last.OwnCondition.HasGoToAction=false;
                }
                var result=Sim.VerifySimulationStateDiffOutcome(1,x.Cmd,x.Ticket,x.A,x.B);
                Assert(result.Outcome==OrderOutcomeKind.Applied && result.Feedback.EndsWith(
                    ManualMove287.Transition,StringComparison.Ordinal) && x.Append(result.Feedback)==result.Feedback,
                    "mode change alone generated an in-transit comparison");
            }
        });
        run("R287 ordinary movement keeps its original renderer and marker check",()=>{
            foreach(bool marked in new[]{false,true}){
                var x=new ManualMove287(marked);
                x.First.IsAutoExplore=false;
                var result=Sim.VerifySimulationStateDiffOutcome(1,x.Cmd,x.Ticket,x.A,x.B);
                Assert(result.Outcome==OrderOutcomeKind.Applied && !result.Feedback.Contains("AutoExplore changed") &&
                    FoundingMovement.MoveOrderLine(x.A,x.B,83,17)==ManualMove287.Summary &&
                    x.Append(result.Feedback)==result.Feedback+"\n"+ManualMove287.Summary+(marked?"":ManualMove287.Caution),
                    "ordinary transition regressed");
            }
        });
    }
}
