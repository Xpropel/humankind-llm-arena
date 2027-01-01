using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunBattleRange312Tests(Action<string,Action> run)
    {
        const string unit="battle:99:unit:88",moves=unit+":moves";
        const string error="BattleCellUnavailable";
        const string start="ERROR [BattleCellUnavailable] No current movement range confirmed. "+
            "No destination checked. Do not infer a blocker or repeat this range on this frame. Check ";
        static EmpireCompleteHumanView Page(int seat=1)
        {
            var v=TacticalView(seat);
            v.Meta.IsAlive=true;v.Meta.BridgeVersion="0.6.20";v.Meta.SeatObservationSequence=17;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddDays(5);
            var b=v.Military.ActiveBattles.Single();
            b.ArenaSize=3;b.ViewerBattleSlot=0;b.Report.SimulationBattleState=b.BattleState;
            b.ViewerTurn.OwnContenderVerified=true;b.ViewerTurn.OwnGroupRole="Attacker";
            b.ViewerTurn.RequireManualBattles=true;b.BattleUnits[0].OwnBattleUnitGuid=88;
            return v;
        }
        static BattleCellResult Range(BattleCellRequest q,int frame=332)=>new()
        {
            Selection=q,Succeeded=true,SandboxFrame=frame,Reachable=[1]
        };
        static ToolProcessOutcome Read(EmpireCompleteHumanView v,string selector,
            Func<BattleCellRequest,BattleCellResult?> answer,int expected=1)
        {
            int calls=0;
            var result=LiveBattleCellPanel.ReadAsync(v,v.Meta.EmpireIndex,v.Meta.Turn,selector,null,(q,_)=>
            {
                calls++;
                Assert(q.Viewer==v.Meta.EmpireIndex && q.Unit==88 && q.BattleGuid==99 &&
                    (selector!=unit && selector!=moves || calls!=1 || q.To==-1),"Wrong range selection.");
                return Task.FromResult(answer(q));
            },default,null,(_,_)=>throw new InvalidOperationException("Unexpected batch.")).GetAwaiter().GetResult();
            Assert(calls==expected && result.AuditedActions.Count==0 && ReferenceEquals(result.UpdatedView,v) &&
                result.TargetKey=="military","A range hint must not repeat, submit or replace the observation.");
            return result;
        }
        static void Unknown(ToolProcessOutcome r,string selector,bool bound=true)
        {
            string expected=start+(bound?"battle:99:roster.":"the military panel.")+
                (selector==unit?" (reason=no_usable_cursor)":"")+" No order sent.";
            Assert(!r.Succeeded && r.ErrorCode==error && r.Feedback==expected,
                "An unconfirmed range disclosed a response, suggested a repeat or claimed a cell check.");
        }

        run("R312 range failures keep both selectors read-only and bind the signed input frame",()=>
        {
            foreach(string selector in new[]{unit,moves})
            foreach(int seat in Enumerable.Range(0,4))
            {
                var v=Page(seat);
                var r=Read(v,selector,_=>null);
                Unknown(r,selector);
                var call=new LlmToolCall{Id="range",Name="view_panel",ArgumentsJson=
                    System.Text.Json.JsonSerializer.Serialize(new{tab="military",targetId=selector})};
                var body=EmpireTurnToolSession.FramePlayerPanel(call,v,r.Feedback);
                var proof=ToolDeliveryProof.Capture(body,seat,127,v,r.UpdatedView,call.Name,call.ArgumentsJson);
                Assert(body==$"[Player view T127 E{seat} F332]\n"+r.Feedback &&
                    proof is {InputFrame:332,ReturnedFrame:332,InputObservation:17,ReturnedObservation:17} &&
                    proof.HasFullBody(body) && !proof.HasFullBody(r.Feedback),"Changed delivery boundary.");
            }
        });
        run("R312 range failures never infer a path, attack restriction or fresh frame from an unsafe cursor",()=>
        {
            foreach(string selector in new[]{unit,moves})
            foreach(var change in new Action<BattleCellResult>[]{
                c=>c.SandboxFrame--,c=>c.Selection=new(){Viewer=3,Unit=333,To=1},c=>c.Succeeded=false,
                c=>c.Action="move_unit",c=>c.Reachable=[1,1],c=>c.Reachable=[3],c=>c.Reachable=[0],
                c=>c.Path=[3],c=>c.ActorRestriction="OTHER_SEAT",c=>c.Reachable=null!,
                c=>{c.Succeeded=false;c.SandboxFrame=98765;c.ActorRestriction="InvalidPath";c.Reachable=[];}
            })
            {
                var r=Read(Page(),selector,q=>{var cursor=Range(q);change(cursor);return cursor;});
                Unknown(r,selector);
            }
        });
        run("R312 range failures withhold roster links after a changed read or request",()=>
        {
            foreach(string selector in new[]{unit,moves})
            foreach(var change in new Action<EmpireCompleteHumanView,BattleCellRequest>[]{
                (v,_)=>v.Meta.SeatObservationSequence++,(v,_)=>v.Meta.SandboxFrame++,
                (v,_)=>v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddTicks(1),
                (v,_)=>v.Meta.LoadId="other",(v,_)=>v.Meta.EmpireIndex=3,
                (v,_)=>v.Military.ActiveBattles[0].EmpirePlayingIndex=2,
                (v,_)=>v.Military.ActiveBattles[0].Report.Units[0].CanMove=false,
                (v,_)=>v.Military.ActiveBattles.Clear(),(_,q)=>q.Unit++,(_,q)=>q.BattleGuid++
            })
            {
                var v=Page();
                var r=Read(v,selector,q=>{change(v,q);return null;});
                Unknown(r,selector,false);
            }
        });
        run("R312 range failures preserve the stricter same-frame requirement for checked moves",()=>
        {
            Unknown(Read(Page(),moves,q=>Range(q,333)),moves);
            var candidates=Read(Page(),unit,q=>Range(q,333));
            Assert(candidates.Succeeded && candidates.Feedback.Contains("Visible reachable cells per engine cursor.") &&
                !candidates.Feedback.Contains(":moves") && !candidates.Feedback.Contains("move_unit"),
                "A valid later range must stay a candidate list.");
            var verified=Read(Page(),moves,q=>q.To<0 ? Range(q) :
                new BattleCellResult{Succeeded=true,Selection=q,SandboxFrame=332,Action=TacticalRules.Move,Path=[1]},2);
            Assert(verified.Succeeded && verified.Feedback.Contains("(1,0) move_unit | path (1,0)") &&
                verified.Feedback.EndsWith("Confirmed moves 1/1 on this page. Never infer a blocker from an unconfirmed cell. "+
                    "Do not retry unconfirmed cells on this frame. Refresh battle:99:roster after changes. Read only. No order sent.",
                    StringComparison.Ordinal),"Changed verified movement page.");
        });
        run("R312 range failures distinguish zero open candidates from an unconfirmed single-cell check",()=>
        {
            var empty=Read(Page(),moves,q=>new(){Selection=q,SandboxFrame=332,Succeeded=true,Reachable=[2]});
            Assert(!empty.Succeeded && empty.Feedback=="ERROR [BattleCellUnavailable] No visible open movement candidate returned. "+
                "Check the unit roster before another selection. No order sent.","An occupied candidate became a range failure.");
            var later=Read(Page(),moves,q=>q.To<0?Range(q):null,2);
            Assert(!later.Succeeded && later.Feedback.Contains("(1,0) unconfirmed") &&
                later.Feedback.Contains("Confirmed moves 0/1") && !later.Feedback.Contains("No destination checked."),
                "A checked destination was described as unqueried.");
        });
        run("R312 range failures keep unavailable actors, deployment and visible attack restrictions separate",()=>
        {
            foreach(var change in new Action<BattleReportUnitDto>[]{
                u=>u.CanMove=false,u=>u.IsDead=true,u=>u.ViewerTurn.IsTurnFinished=true,u=>u.EmpireIndex=2
            })
            {
                var v=Page();change(v.Military.ActiveBattles[0].Report.Units[0]);
                var unavailable=Read(v,moves,_=>throw new InvalidOperationException("Unexpected range."),0);
                Assert(!unavailable.Succeeded && unavailable.Feedback.Contains("No preview requested.") &&
                    !unavailable.Feedback.Contains("No destination checked."),"Ineligible unit reached the range cursor.");
            }
            var placement=Page();var b=placement.Military.ActiveBattles[0];
            b.BattleState=b.ViewerTurn.BattleState=b.Report.SimulationBattleState="Deployment";
            b.ViewerTurn.DeploymentReady=false;b.ViewerTurn.ViewerDeploymentTiles=[0,1];
            var denied=Read(placement,unit,_=>null);
            Assert(!denied.Succeeded && denied.Feedback.Contains("Placement cursor unconfirmed") &&
                !denied.Feedback.Contains("movement range"),"Deployment fell into combat guidance.");
            var target=Read(Page(),unit+":2:0",q=>new(){Selection=q,SandboxFrame=332,ActorRestriction="TooFar"});
            Assert(target.Succeeded && target.Feedback.Contains("The visible target is out of range for this action.") &&
                target.Feedback.Contains("No attack offered. No order sent."),"A checked attack restriction was lost.");
        });
    }
}
