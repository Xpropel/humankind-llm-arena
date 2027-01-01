using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Sim = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPartialMove285(Action<string,Action> run)
    {
        const string pending="OrderGoTo result Valid/Valid. Effect unconfirmed. Do not resubmit yet.";
        const string cost="Movement cost cannot be compared across these rosters.";
        static GameActionCommandDto Move()=>new(){ActionId="turn",ActionType="move_army",
            Parameters=new(){["armyGuid"]="31",["tileIndex"]="12",["maxTurns"]="2"}};
        static GameActionResultDto Ticket()=>new(){ActionId="turn",ActionType="move_army",Succeeded=true,
            OrderType="OrderGoTo",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
        static UnitCompleteState Member(ulong id,decimal value)=>new(){UnitGuid=id,DefinitionName="Probe",
            MovementRatio=(float)value,MovementRatioExact=value,HealthRatio=1};
        static ArmyCompleteState Selected(EmpireCompleteHumanView v)=>v.Military.OwnArmies.Single(a=>a.ArmyGuid==31);
        static EmpireCompleteHumanView Page(int frame,int tile,int? goal,decimal mp)
        {
            var v=new EmpireCompleteHumanView();
            var m=v.Meta;
            m.Turn=7;m.EmpireIndex=1;m.EmpireGuid=333;m.IsAlive=true;m.NumberOfMajorEmpires=4;
            m.GameId="g";m.LoadId="l";m.SandboxFrame=frame;m.SeatObservationSequence=frame;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame);m.BridgeVersion="0.6.20";
            m.WorldWidth=8;m.WorldHeight=4;
            var a=new ArmyCompleteState{ArmyGuid=31,OwnerEmpireIndex=1,State="Idle",Column=tile%8,Row=tile/8,
                TileIndex=tile,IsLocked=false,IsAutoExplore=false,IsRetreating=false,MovementSpeed=4,
                GoToDestinationTileIndex=goal,GoToDestinationTurn=goal.HasValue?1:null,
                OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false,HasGoToAction=goal.HasValue,
                    CanFurtherGoToAction=false},UnitsTotalCount=2,Units=[Member(101,mp),Member(102,1)]};
            v.Military.OwnArmies=[a];v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=1;
            v.Map.HexTilesIncluded=true;v.Map.TotalWorldTiles=32;v.Map.ExploredTileCount=v.Map.VisibleTileCount=6;
            for(int i=8;i<=13;i++)v.Map.ExploredHexTiles.Add(new(){TileIndex=i,Column=i%8,Row=1,
                VisibilityState="LiveVisible",NodeFlags="Stoppable",VisibleArmyGuid=i==tile?31UL:0UL});
            return v;
        }
        static (OrderOutcomeKind Outcome,string Feedback) Read(EmpireCompleteHumanView first,
            EmpireCompleteHumanView last,GameActionResultDto? reply=null) =>
            Sim.VerifySimulationStateDiffOutcome(1,Move(),reply??Ticket(),first,last);

        static MarchReading? Capture(EmpireCompleteHumanView first,EmpireCompleteHumanView last)
        {
            var cmd=Move();var ticket=Ticket();
            var call=new LlmToolCall{Id=cmd.ActionId,Name=cmd.ActionType,
                ArgumentsJson="""{"armyId":"31","x":4,"y":1,"maxTurns":2}"""};
            var window=Sim.MarchWindow.Open(first,cmd,ticket)!;
            window.Add(last);
            return window.Finish(last,cmd,ticket,call);
        }
        RunPendingBrief285(run,Page,Move,Ticket);
        RunStationaryMove307(run,Page,Move,Ticket);

        run("R285 displacement and reduced allowance cannot confirm a redirect away from an old active goal",()=>{
            var first=Page(10,8,10,1);
            var last=Page(11,9,10,.5m);
            var result=Read(first,last);
            Assert(result.Outcome==OrderOutcomeKind.PendingOrUnverified && result.Feedback.StartsWith(pending) &&
                result.Feedback.Contains("Army 31 F10 (0,1) -> F11 (1,1). Requested (4,1).") &&
                result.Feedback.Contains("GoTo before on, goal (2,1). Now on, goal (2,1). Reroute unconfirmed.") &&
                !result.Feedback.Contains("stopped short") && !result.Feedback.Contains(cost),"old goal credited");
            int stable=0;
            var zero=Page(11,9,10,0);
            Assert(!Sim.ShouldContinueMoveArmySettlePoll(Selected(zero),12,7,8,1f,0,ref stable,true) &&
                Read(first,zero).Outcome==OrderOutcomeKind.PendingOrUnverified && Capture(first,zero)==null,
                "zero movement and old route ended the first poll without a matching march");
            Selected(last).GoToDestinationTurn=0;
            Assert(Read(first,last)==result,"zero path estimate inferred arrival");
            foreach(bool? active in new bool?[]{null,false}){
                Selected(last).OwnCondition!.HasGoToAction=active;
                var unclear=Read(first,last);
                Assert(unclear.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                    unclear.Feedback.Contains(active==false?"Now off, goal (2,1)":"Now unknown, goal (2,1)"),
                    "old listed goal treated as active");
            }
            Selected(last).OwnCondition!.CanFurtherGoToAction=true;
            Assert(Read(first,last).Feedback.Contains("Now unknown, goal (2,1)"),"contradictory route flags");
            var ended=Read(first,Page(12,10,null,0));
            Assert(ended.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                ended.Feedback.Contains("F12 (2,1). Requested (4,1).") &&
                ended.Feedback.Contains("Now off, goal unlisted."),"old arrival credited to the new order");
            var third=Read(first,Page(12,10,13,.25m));
            Assert(third.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                third.Feedback.Contains("Now on, goal (5,1)."),"a third goal substituted for the request");
            var matching=Page(13,11,12,.25m);
            Assert(Capture(first,matching) is {Target:12,Positions.Length:2},"valid replacement path");
            var later=Read(first,matching);
            Assert(later.Outcome==OrderOutcomeKind.Applied && later.Feedback.Contains("Arrival is unconfirmed."),
                "later matching route lost");
        });

        run("R285 different members can lower both exact and mirrored minima without a cost to the original units",()=>{
            var first=Page(10,8,null,1);
            foreach(bool exact in new[]{true,false}){
                var last=Page(11,9,null,1);var a=Selected(last);
                a.Units.Add(Member(103,0));a.UnitsTotalCount++;
                if(!exact)foreach(var u in a.Units)u.MovementRatioExact=null;
                var result=Read(first,last);
                Assert(result.Outcome==OrderOutcomeKind.PendingOrUnverified && result.Feedback.StartsWith(pending) &&
                    result.Feedback.Contains(cost) && !result.Feedback.Contains("movement spent") &&
                    Capture(first,last)==null && !result.Feedback.Contains("103") && result.Feedback.Contains("Now off, goal unlisted."),
                    "new member credited as movement spent");
                a.Units.RemoveAt(1);a.UnitsTotalCount--;
                Assert(Read(first,last)==result,"same count with a replacement");
                a.Units[1].UnitGuid=101;
                Assert(Read(first,last)==result,"duplicate member");
            }
            var b=Page(11,9,null,.5m);var actor=Selected(b);
            b.Military.OwnSquadrons.Add(new(){SquadronGuid=47,OwnerEmpireIndex=1,UnitCount=1,Units=[Member(101,0)]});
            Assert(Read(first,b).Feedback.Contains(cost),"member also in a squadron");
            b.Military.OwnSquadrons.Clear();
            actor.Units.Reverse();
            Assert(Read(first,b).Outcome==OrderOutcomeKind.Applied,"member order is immaterial");
            actor.UnitsTotalCount++;
            Assert(Read(first,b).Feedback.Contains(cost),"incomplete roster");
            actor.UnitsTotalCount--;actor.OwnCondition!.OwnRosterVerified=false;
            Assert(Read(first,b).Feedback.Contains(cost),"explicitly unverified roster");
            actor.OwnCondition.OwnRosterVerified=true;
            b.Military.OwnArmies.Add(new(){ArmyGuid=45,OwnerEmpireIndex=1,TileIndex=9,Column=1,Row=1,
                Units=[Member(104,0)],UnitsTotalCount=1});
            b.Military.OwnArmyCount=b.Military.OwnArmiesTotalCount=2;
            Assert(Read(first,b).Outcome==OrderOutcomeKind.Applied,"another formation on this tile is distinct");
            b.Military.OwnArmies[1].Units[0].UnitGuid=101;
            Assert(Read(first,b).Feedback.Contains(cost),"member also in a second formation");
        });

        run("R285 valid route, arrival, battle and distinct new destination keep their existing paths",()=>{
            var first=Page(10,8,10,1);
            var redirected=Read(first,Page(11,8,12,1));
            Assert(redirected.Outcome==OrderOutcomeKind.Applied && redirected.Feedback.Contains("redirected") &&
                redirected.Feedback.Contains("No displacement") && redirected.Feedback.Contains("Arrival is unconfirmed."),
                "stationary new order");
            var arrived=Read(first,Page(11,12,null,0));
            Assert(arrived.Outcome==OrderOutcomeKind.Applied && arrived.Feedback.Contains("(4,1)") &&
                !arrived.Feedback.Contains(pending),"requested arrival");
            var other=Read(Page(10,8,null,1),Page(11,9,10,.5m));
            Assert(other.Outcome==OrderOutcomeKind.Applied &&
                other.Feedback.Contains("active GoTo=(2,1) differs from requested (4,1)"),"SR18 partial");
            var legacyFirst=Page(10,8,null,1);var legacyLast=Page(11,9,null,.5m);
            foreach(var actor in new[]{Selected(legacyFirst),Selected(legacyLast)}){
                actor.OwnCondition!.OwnRosterVerified=null;actor.UnitsTotalCount=-1;
            }
            Assert(Read(legacyFirst,legacyLast).Outcome==OrderOutcomeKind.Applied,"legacy compact roster");
            var locked=Page(11,9,null,.5m);Selected(locked).OwnCondition!.IsLockedByBattle=true;
            var combat=Read(first,locked);
            Assert(combat.Outcome==OrderOutcomeKind.Applied && combat.Feedback.Contains("specific battle unconfirmed"),
                "independent lock lost");
            var still=Read(first,Page(11,8,10,1));
            Assert(still.Outcome==OrderOutcomeKind.PendingOrUnverified && !still.Feedback.StartsWith(pending),
                "stationary old goal entered the new movement branch");
        });

        run("R285 pending movement retains acceptance without a receipt of effect or a rejected order",()=>{
            var first=Page(10,8,10,1);var last=Page(11,9,10,.5m);
            var ticket=Ticket();
            var result=Read(first,last,ticket);
            Assert(result.Outcome==OrderOutcomeKind.PendingOrUnverified && ticket.Succeeded &&
                ticket.OrderResponse=="Valid" && ticket.PostOrderResponse=="Valid" && ticket.PostOrderResponseValue==1,
                "native post status lost");
            ticket.OutcomeKind=result.Outcome;ticket.VerificationMessage=result.Feedback;
            string body="WARNING [PendingOrUnverified] "+result.Feedback;
            var outcome=new ToolProcessOutcome(false,body,[(Move(),ticket)],last,"PendingOrUnverified","31");
            var ctx=new ToolSessionContext(7,1,null!,null!,null!,null!);
            bool observed=true;
            var final=EmpireTurnToolSession.FinalizeSequentialToolView(ctx,false,first,outcome,ref observed);
            var row=final.Outcome.AuditedActions.Single().Res;
            bool pendingOrder=OrderAudit.Kind(row)==OrderAudit.Pending;
            Assert(pendingOrder && OrderAudit.VerifiedActions([row])==0 && !observed &&
                ctx.NeedsFreshViewBeforeNextMutation && ReferenceEquals(last,final.NextView) &&
                EmpireTurnToolSession.DeferredActionNotice(pendingOrder).Contains("Do not resubmit pending orders."),
                "pending became a rejection or success");
            ctx.RecordToolOutcomeForRejectionFeedback("move_army","31",false,"PendingOrUnverified",body);
            Assert(ctx.CollectTopUnrecoverableRejections().Single().Contains(pending) &&
                body.Length<=420 && !body.Contains("retry"),"lost caution in short history");
            var memory=new FinalBatchObservations();
            memory.Observe(1,1,7,"move_army",first,outcome);
            Assert(memory.For(1,last).Length==0,"unverified order entered the next-turn receipt");
        });

        run("R285 movement attribution uses only a bound ticket and two readings of the selected army",()=>{
            var first=Page(10,8,10,1);var last=Page(11,9,10,0);
            var result=Read(first,last);
            var h=last.Map.ExploredHexTiles.Single(t=>t.TileIndex==12);
            h.VisibilityState="ExploredFogged";h.DistrictName="unpublished";h.VisibleArmyGuid=999;
            last.Military.VisibleForeignArmies.Add(new(){ArmyGuid=999,OwnerEmpireIndex=2,TileIndex=12,Column=4,Row=1});
            Assert(Read(first,last)==result && !result.Feedback.Contains("999") &&
                !result.Feedback.Contains("unpublished"),"read a destination occupant");
            var ticket=Ticket();ticket.ActionId="other";
            Assert(!Read(first,last,ticket).Feedback.Contains(pending),"unbound ticket");
            ticket=Ticket();ticket.PostOrderResponseValue=null;
            Assert(!Read(first,last,ticket).Feedback.Contains(pending),"missing native confirmation");
            ticket=Ticket();ticket.Succeeded=false;ticket.OrderResponse="Invalid";
            Assert(Read(first,last,ticket).Outcome==OrderOutcomeKind.Failed,"actual rejection lost");
            last.Meta.SeatObservationSequence=first.Meta.SeatObservationSequence;
            var stale=Read(first,last);
            Assert(stale.Outcome==OrderOutcomeKind.PendingOrUnverified && stale.Feedback.Contains("order is uncertain") &&
                !stale.Feedback.Contains("F11"),"reused observation");
            last.Meta.LoadId="other";
            Assert(!Read(first,last).Feedback.Contains(pending),"different session");
            last=Page(11,9,10,0);last.Meta.EmpireIndex=2;
            Assert(!Read(first,last).Feedback.Contains(pending),"different player");
            last=Page(11,9,10,0);last.Military.OwnArmies.Add(Selected(last));
            Assert(!Read(first,last).Feedback.Contains(pending),"duplicate army");
        });
    }
}
