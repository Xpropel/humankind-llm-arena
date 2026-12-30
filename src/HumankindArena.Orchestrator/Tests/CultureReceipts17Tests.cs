using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCultureReceipts17Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Era(string name,bool? confirmed,int frame)
        {
            var v=TacticalView();
            v.Meta.SandboxFrame=frame;
            v.Military.ActiveBattles.Clear();
            var era=v.EraAndCulture;
            era.CurrentEraIndex=2;era.CurrentFactionName="Current";
            era.NextFactionName=era.NextFactionChoice.NextFactionName=name;
            era.HasChosenNextFaction=era.NextFactionChoice.IsChosen=name.Length>0;
            era.IsNextFactionConfirmed=era.NextFactionChoice.IsConfirmed=confirmed;
            return v;
        }
        static (OrderOutcomeKind Outcome,string Feedback) Receipt(EmpireCompleteHumanView before,
            EmpireCompleteHumanView after,string op,string requested,bool? confirm=null)
        {
            var cmd=new GameActionCommandDto{ActionType=op,ActionId="test"};
            string type="OrderChangeFaction";
            if(op=="confirm_culture_change" || op=="cancel_culture_change")
            {
                type=op=="confirm_culture_change"?"OrderConfirmChangeFaction":"OrderCancelChangeFaction";
                cmd.Parameters["expectedCulture"]=requested;
            }
            else
            {
                cmd.Parameters["factionName"]=requested;
                if(confirm.HasValue)cmd.Parameters["confirm"]=confirm.Value?"true":"false";
            }
            var ticket=new GameActionResultDto {ActionId="test",ActionType=op,OrderType=type,
                OrderResponse="Valid",PostOrderResponse="Valid",Succeeded=true};
            return SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,before,after);
        }
        Run("Culture 19 handoff: only the same held seat can release its own fresh, named reservation",()=>
        {
            static void Reject(Action call)
            {
                try { call(); } catch(InvalidDataException){return;}
                throw new Exception("Invalid handoff culture transition was accepted.");
            }
            var reserve=new PreparationOrder{Seat=1,Tool="advance_era",Args=new(){{"culture","New"},{"defer","true"}}};
            var cancel=new PreparationOrder{Seat=1,Tool="culture_transition",Args=new(){{"op","cancel"},{"target","New"}}};
            ScenarioPlan Plan(params PreparationOrder[] steps)=>new(){SourceTitle="save",SourceTurn=24,TargetTurn=24,
                SourceFile="save.ctr",SourceSha256=new string('A',64),SeatCount=4,AtHandoff=steps.ToList()};
            var plan=Plan(reserve,cancel);
            plan.Validate();
            Plan(reserve).Validate();
            Reject(()=>Plan(cancel).Validate());
            Reject(()=>Plan(reserve,cancel,cancel).Validate());
            Reject(()=>Plan(reserve,cancel,reserve).Validate());
            var noFile=Plan(reserve);noFile.SourceFile=noFile.SourceSha256=null;
            Reject(()=>noFile.Validate());
            cancel.Seat=0;Reject(()=>plan.Validate());cancel.Seat=1;
            cancel.Args["target"]="Other";Reject(()=>plan.Validate());cancel.Args["target"]="New";
            cancel.Args["op"]="confirm";Reject(()=>plan.Validate());cancel.Args["op"]="cancel";
            reserve.Args["defer"]="false";Reject(()=>plan.Validate());reserve.Args["defer"]="true";
            reserve.Turn=23;Assert(!reserve.IsValid(4) && !reserve.IsValid(4,24),"Held reservation escaped its turn.");reserve.Turn=-1;
            EmpireCompleteHumanView Sample(int frame,bool reserved)
            {
                var v=Era(reserved?"New":"",false,frame);
                v.Meta.Turn=24;v.Meta.EmpireIndex=1;v.Meta.NumberOfMajorEmpires=4;v.Meta.BridgeVersion="0.6.19";
                v.Meta.GameId="match";v.Meta.LoadId="held";v.Meta.IsAlive=true;
                var e=v.EraAndCulture;
                e.IsNextEraUnlocked=true;e.HasNextFactionCatalog=true;
                e.NextEraCultureOptions=[new(){FactionName="New",IsAvailable=true,Status="Unlocked"}];
                var c=e.NextFactionChoice;
                c.CanCancel=c.CanConfirm=reserved;
                if(reserved)c.FirstObservedPendingTurn=v.Meta.Turn;
                return v;
            }
            var game=new GameOverviewDto {GameId="match",LoadId="held",Turn=24,SandboxFrame=34,
                PluginVersion="0.6.19",NumberOfMajorEmpires=4};
            var held=new PreparationOrder.PreparedCultures(game,plan);
            var before=Sample(35,false);
            var pending=Sample(36,true);
            var after=Sample(37,false);
            var group=Enumerable.Range(0,4).ToDictionary(i=>i,i=>{var v=Sample(35,i!=1);v.Meta.EmpireIndex=i;return v;});
            Assert(!plan.Check(group,true).Any() && Plan(reserve).Check(group).Any(),"A held group lost its reservation check.");
            group[1]=pending;
            Assert(plan.Check(group,true).Any() && plan.Check(group).Any() && !Plan(reserve).Check(group).Any(),
                "Pre-existing reservation reset or unconfirmed final state accepted.");
            Reject(()=>held.Review(cancel,pending,"cancel"));
            Reject(()=>held.Review(reserve,pending,"open"));
            before.EraAndCulture.NextEraCultureOptions[0].Status="LockedByOthers";
            Reject(()=>held.Review(reserve,before,"open"));before.EraAndCulture.NextEraCultureOptions[0].Status="Unlocked";
            var start=held.Review(reserve,before,"open")!;
            ToolProcessOutcome Reply(PreparationOrder order,string call,string native,EmpireCompleteHumanView view)
            {
                var action=SimulationOrderToolHandler.TranslateToBridgeCommand(call,order.Tool,new(order.Args),view).Cmd!;
                var ticket=new GameActionResultDto{ActionId=call,ActionType=action.ActionType,Succeeded=true,OrderType=native,
                    OrderResponse="Valid",PostOrderResponse="Valid",OutcomeKind=OrderOutcomeKind.Applied};
                return new(true,"",[(action,ticket)],view);
            }
            var posted=Reply(reserve,"open","OrderChangeFaction",pending);
            pending.Meta.SandboxFrame=35;Reject(()=>held.Confirm(start,posted));pending.Meta.SandboxFrame=36;
            pending.Meta.EmpireIndex=2;Reject(()=>held.Confirm(start,posted));pending.Meta.EmpireIndex=1;
            pending.EraAndCulture.NextFactionChoice.FirstObservedPendingTurn=23;Reject(()=>held.Confirm(start,posted));
            pending.EraAndCulture.NextFactionChoice.FirstObservedPendingTurn=24;
            posted.AuditedActions[0].Cmd.Parameters["confirm"]="true";Reject(()=>held.Confirm(start,posted));
            posted.AuditedActions[0].Cmd.Parameters["confirm"]="false";
            posted.AuditedActions.Add(posted.AuditedActions[0]);Reject(()=>held.Confirm(start,posted));posted.AuditedActions.RemoveAt(1);
            held.Confirm(start,posted);Reject(()=>held.Confirm(start,posted));
            var restarted=new PreparationOrder.PreparedCultures(game,plan);
            Reject(()=>restarted.Review(cancel,pending,"close"));
            pending.Meta.LoadId="other";Reject(()=>held.Review(cancel,pending,"close"));pending.Meta.LoadId="held";
            var release=held.Review(cancel,pending,"close")!;
            var done=Reply(cancel,"close","OrderCancelChangeFaction",after);
            done.AuditedActions[0].Cmd.Parameters["expectedCulture"]="Other";Reject(()=>held.Confirm(release,done));
            done.AuditedActions[0].Cmd.Parameters["expectedCulture"]="New";
            done.AuditedActions[0].Res.PostOrderResponse="Invalid";Reject(()=>held.Confirm(release,done));
            done.AuditedActions[0].Res.PostOrderResponse="Valid";
            held.Confirm(release,done);Reject(()=>held.Confirm(release,done));
            group[1]=after;
            Assert(!plan.Check(group).Any() && Plan(reserve).Check(group).Any(),"Failed to distinguish a reservation and a release.");
        });

        Run("A deferred transcend remains an unconfirmed choice of the current culture",()=>
        {
            var before=Era("",false,1);
            var after=Era("Current",false,2);
            var r=Receipt(before,after,"transcend_culture","Current",false);
            Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback.Contains("unconfirmed") &&
                !r.Feedback.Contains("EffectiveAtTurnEnd") && !r.Feedback.Contains("transition confirmed"),r.Feedback);
            foreach(var wrong in new[]{Era("Other",false,2),Era("Current",null,2),Era("Current",true,2),Era("Current",false,1)})
                Assert(Receipt(before,wrong,"transcend_culture","Current",false).Outcome==OrderOutcomeKind.PendingOrUnverified,
                    "A missing, wrong, stale or already confirmed culture was treated as a new reservation.");
            var changed=Era("Current",true,2);
            Assert(Receipt(before,changed,"transcend_culture","Current",true).Outcome==OrderOutcomeKind.Applied,
                "A confirmed transcend was not observed.");
        });
        Run("Matching a culture change requires the requested definition and a distinct named transition",()=>
        {
            var old=Era("",false,1);
            var pending=Era("New",false,2);
            Assert(Receipt(old,pending,"adopt_culture","New",false).Outcome==OrderOutcomeKind.Applied &&
                Receipt(old,Era("New",true,2),"evolve_culture","New",true).Outcome==OrderOutcomeKind.Applied,
                "Verified choices were ignored.");
            Assert(Receipt(old,pending,"adopt_culture","Other",false).Outcome!=OrderOutcomeKind.Applied &&
                Receipt(old,pending,"evolve_culture","New",true).Outcome!=OrderOutcomeKind.Applied &&
                Receipt(old,Era("New",true,2),"evolve_culture","New").Outcome!=OrderOutcomeKind.Applied,
                "A choice substituted for a different order.");
            var empty=Era("",false,2);
            empty.EraAndCulture.HasChosenNextFaction=true;
            Assert(Receipt(old,empty,"adopt_culture","New",false).Outcome!=OrderOutcomeKind.Applied,"Accepted an unnamed reservation.");
            var done=Era("New",true,3);
            Assert(Receipt(pending,done,"confirm_culture_change","New").Outcome==OrderOutcomeKind.Applied &&
                Receipt(pending,Era("",false,3),"cancel_culture_change","New").Outcome==OrderOutcomeKind.Applied &&
                Receipt(pending,done,"confirm_culture_change","Other").Outcome!=OrderOutcomeKind.Applied,"Incorrect transition.");
            done.EraAndCulture.NextFactionChoice.IsConfirmed=false;
            Assert(Receipt(pending,done,"confirm_culture_change","New").Outcome!=OrderOutcomeKind.Applied,"Conflicting confirmation accepted.");
        });
    }
}
