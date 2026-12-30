using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Sim=HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunR295FogMoveMemory(Action<string,Action> run)
    {
        const string code="PlayerPathUnavailable";
        const string message="A complete player route could not be confirmed. No order sent.";
        const string expected="T127 F332. Goal (3,0), maxTurns=2. Fogged then. No order sent. Recheck sight or a visible waypoint.";
        const string prefix="[PlayerPathUnavailable @ move_army(33)] ";

        static EmpireCompleteHumanView Page(bool automatic=false)
        {
            var v=FieldView();var m=v.Meta;
            m.IsAlive=true;m.IsReady=false;m.EmpireGuid=77;m.WorldSeed=null;m.BridgeVersion="0.6.20";
            m.SeatObservationSequence=9;m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(3);
            var a=v.Military.OwnArmies.Single();a.UnitsTotalCount=a.Units.Count;
            a.IsAutoExplore=automatic;a.State="Idle";a.OwnCondition=new(){OwnRosterVerified=true};
            v.Map.ExploredHexTiles[0].VisibleArmyGuid=a.ArmyGuid;
            v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=1;
            return v;
        }
        (ToolSessionContext C,LlmToolCall Call,EmpireCompleteHumanView V,ToolProcessOutcome O) Fixture(
            bool automatic=false,bool huge=false)
        {
            var v=Page(automatic);
            int x=3,horizon=2;
            if(huge){
                var m=v.Meta;m.Turn=int.MaxValue-1;m.SandboxFrame=int.MaxValue-1;
                m.WorldWidth=v.Map.TotalWorldTiles=1000000;m.WorldHeight=1;
                x=999999;horizon=int.MaxValue;
                v.Map.ExploredHexTiles[3].Column=v.Map.ExploredHexTiles[3].TileIndex=x;
                v.Map.ExploredHexTiles[0].VisibleArmyGuid=v.Military.OwnArmies[0].ArmyGuid=ulong.MaxValue-1;
            }
            var ctx=new ToolSessionContext(v.Meta.Turn,1,new(),null!,null!,null!){CurrentRoundIndex=2};
            string id=v.Military.OwnArmies[0].ArmyGuid.ToString(CultureInfo.InvariantCulture);
            var call=new LlmToolCall{Id="scout",Name="move_army",
                ArgumentsJson=JsonSerializer.Serialize(new{armyId=id,x,y=0,maxTurns=horizon})};
            var cmd=new GameActionCommandDto{ActionType=call.Name,ActionId=call.Id,
                Parameters=new(){{"armyGuid",id},{"tileIndex",x.ToString(CultureInfo.InvariantCulture)},
                    {"maxTurns",horizon.ToString(CultureInfo.InvariantCulture)}}};
            var result=new GameActionResultDto{ActionType=call.Name,ActionId=call.Id,
                OutcomeKind=OrderOutcomeKind.Failed,OrderResponse=code,Message=message};
            string body=$"ERROR [{code}] "+message+Sim.PathFailureDetail(cmd,result,v);
            return (ctx,call,v,new(false,body,[(cmd,result)],v,code,id));
        }

        run("R295 fog memory keeps the denied goal in the next opening without changing the tool receipt",()=>{
            foreach(bool automatic in new[]{false,true}){
                var (ctx,call,v,o)=Fixture(automatic);
                string body=o.Feedback;
                ToolDeliveryProof Proof()=>ToolDeliveryProof.Capture(o.Feedback,1,127,v,o.UpdatedView,
                    call.Name,call.ArgumentsJson,action:call.Id)!;
                void Save(string text)=>ctx.RecordToolOutcomeForRejectionFeedback(call.Name,o.TargetKey,false,o.ErrorCode,text);
                string Opening(){
                    var next=Batch2BaseView(1);next.Meta.Turn=128;next.Meta.BridgeVersion="0.6.20";
                    return TurnPromptAssembler.Assemble(next,new ManualRepository(),
                        previousTurnRejections:ctx.CollectTopUnrecoverableRejections()).PromptMarkdown;
                }
                var proof=Proof();Save(body);
                string old=ctx.CollectTopUnrecoverableRejections().Single();
                Assert(body.Contains("showed (3,0) outside live sight") && old.StartsWith(prefix,StringComparison.Ordinal) &&
                    !old[..180].Contains("(3,0)") && !Opening().Contains(prefix+expected),
                    "The original carry-over did not reproduce the clipped goal.");
                string note=Sim.FogMoveMemory(call,v,o,ctx);
                Save(note);Save(note);
                Assert(note==expected && ctx.CollectTopUnrecoverableRejections().Single()==prefix+expected &&
                    (prefix+expected).Length<=180 && Opening().Split(prefix+expected,StringSplitOptions.None).Length==2,
                    "The next player opening lost or duplicated the historical target.");
                Assert(body==o.Feedback && proof==Proof() && proof.HasFullBody(body) && !proof.HasFullBody(note) &&
                    OrderAudit.Kind(o.AuditedActions.Single().Res)==OrderAudit.Rejected,
                    "The signed refusal or its disposition changed.");
                ctx.RecordToolOutcomeForRejectionFeedback("move_army","34",true,"","");
                Assert(ctx.CollectTopUnrecoverableRejections().Single()==prefix+expected,"Another army cleared the note.");
                ctx.RecordToolOutcomeForRejectionFeedback("move_army","33",true,"","");
                Assert(ctx.CollectTopUnrecoverableRejections().Count==0,"Success did not clear the same army.");
            }
        });

        run("R295 fog memory uses input sight only and preserves the existing slot limit",()=>{
            var (ctx,call,v,o)=Fixture();
            var next=Page();next.Meta.CapturedAtUtc=next.Meta.CapturedAtUtc.AddSeconds(1);
            next.Meta.SeatObservationSequence++;next.Map.ExploredHexTiles[3].VisibilityState="LiveVisible";
            next.Map.VisibleTileCount++;next.Map.ExploredHexTiles[3].NodeFlags="LaterInformation";
            v.Map.ExploredHexTiles[3].NodeFlags="HiddenHint";
            v.Map.ExploredHexTiles[3].DistrictName="HiddenDistrict";
            var read=o with{UpdatedView=next};
            var withTail=read.AppendTurnAlert("- **Updated this turn** Money=400");
            Assert(Sim.FogMoveMemory(call,v,read,ctx)==expected && Sim.FogMoveMemory(call,v,withTail,ctx)==expected,
                "A later same-frame observation or unrelated alert changed past sight.");
            var changed=withTail with{Feedback=withTail.Feedback.Replace("400","401",StringComparison.Ordinal)};
            Assert(Sim.FogMoveMemory(call,v,changed,ctx)==changed.Feedback,"A changed tail was accepted.");
            next.Meta.SandboxFrame++;
            Assert(Sim.FogMoveMemory(call,v,read,ctx)==expected,"A later frame rewrote the input.");
            for(int i=0;i<5;i++)ctx.RecordToolOutcomeForRejectionFeedback("view_panel",i.ToString(),false,"Panel","Prior error");
            ctx.RecordToolOutcomeForRejectionFeedback(call.Name,o.TargetKey,false,code,expected);
            var entries=ctx.CollectTopUnrecoverableRejections();
            Assert(entries.Count==5 && entries.All(s=>s.StartsWith("[Panel @",StringComparison.Ordinal)),
                "An optional note displaced a different error.");
        });

        run("R295 fog memory counts the full prefix even for long identifiers and clocks",()=>{
            var (ctx,call,v,o)=Fixture(huge:true);
            string text=Sim.FogMoveMemory(call,v,o,ctx);
            ctx.RecordToolOutcomeForRejectionFeedback(call.Name,o.TargetKey,false,code,text);
            string compact=ctx.CollectTopUnrecoverableRejections().Single();
            Assert(compact.Length<=180 && compact.StartsWith($"[{code} @ move_army({o.TargetKey})] T2147483646 ",StringComparison.Ordinal) &&
                compact.Contains("(999999,0) maxTurns=2147483647. Fogged then. No order sent.") &&
                compact.EndsWith("Recheck sight or a visible waypoint.",StringComparison.Ordinal),"A long key clipped the note.");
        });

        run("R295 fog memory rejects posted or unbound tickets and uncertain player readings",()=>{
            foreach(var change in new Action<GameActionResultDto>[]{
                t=>t.ActionId="other",t=>t.ActionType="attack",t=>t.OrderType="OrderGoTo",t=>t.OrderResponse="Invalid",
                t=>t.Message+=" changed",t=>t.Message="Player path request Stale. No order sent.",
                t=>t.PathResultStatus="Fail",t=>t.PostOrderResponse="Invalid",t=>t.PostOrderResponseValue=1,
                t=>t.IsTimeout=true,t=>t.Succeeded=true,t=>t.OutcomeKind=OrderOutcomeKind.PendingOrUnverified,
                t=>t.VerificationMessage="other",t=>t.SubmittedTargetTile=3,t=>t.ValidationFrame=332,
                t=>t.FailureCode="Other",t=>t.EngineFailureFlags=["Other"],t=>t.ValidationReadings=[new()]})
            {
                var (ctx,call,v,o)=Fixture();change(o.AuditedActions[0].Res);
                Assert(Sim.FogMoveMemory(call,v,o,ctx)==o.Feedback,"A noncanonical refusal was promoted.");
            }
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                p=>p.Meta.BridgeVersion="0.6.19",p=>p.Meta.EmpireIndex=2,p=>p.Meta.EmpireGuid=0,
                p=>p.Meta.Turn++,p=>p.Meta.CapturedAtUtc=default,p=>p.Meta.SeatObservationSequence=null,
                p=>p.UnavailableSections.Add("Missing"),p=>p.Map.HexTilesIncluded=false,
                p=>p.Map.ExploredHexTiles[3].VisibilityState="LiveVisible",
                p=>p.Map.ExploredHexTiles[3].VisibilityState="Detected",p=>p.Map.ExploredHexTiles[3].Column=2,
                p=>p.Map.ExploredHexTiles[2]=p.Map.ExploredHexTiles[3],p=>p.Map.ExploredTileCount--,
                p=>p.Military.OwnArmies[0].OwnerEmpireIndex=2,p=>p.Military.OwnArmies[0].OwnCondition.OwnRosterVerified=false,
                p=>p.Military.OwnArmies.Add(p.Military.OwnArmies[0])})
            {
                var (ctx,call,v,o)=Fixture();change(v);
                Assert(Sim.FogMoveMemory(call,v,o,ctx)==o.Feedback,"Missing identity or sight supplied evidence.");
            }
        });

        run("R295 fog memory declines wrong selectors, alerts, extra options and crossed clocks",()=>{
            foreach(string args in new[]{
                """{"armyId":"34","x":3,"y":0,"maxTurns":2}""","""{"armyId":"33","x":2,"y":0,"maxTurns":2}""",
                """{"armyId":"33","x":3,"y":1,"maxTurns":2}""","""{"armyId":"33","x":3,"y":0,"maxTurns":1}""",
                """{"armyId":"33","x":3,"y":0,"maxTurns":2,"acceptDirectTransition":false}""",
                """{"armyId":"33","x":3,"x":3,"y":0,"maxTurns":2}""","""{"armyId":33,"x":3,"y":0,"maxTurns":2}"""})
            {
                var (ctx,call,v,o)=Fixture();call.ArgumentsJson=args;
                Assert(Sim.FogMoveMemory(call,v,o,ctx)==o.Feedback,"Detached arguments changed history.");
            }
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                p=>p.Meta.LoadId="other",p=>p.Meta.EmpireGuid++,p=>p.Meta.EmpireIndex=2,p=>p.Meta.SandboxFrame--,
                p=>p.Meta.SeatObservationSequence--,p=>p.Meta.CapturedAtUtc=p.Meta.CapturedAtUtc.AddSeconds(-1)})
            {
                var (ctx,call,v,o)=Fixture();
                var next=Page();next.Meta.SeatObservationSequence++;next.Meta.CapturedAtUtc=next.Meta.CapturedAtUtc.AddSeconds(1);
                change(next);
                Assert(Sim.FogMoveMemory(call,v,o with{UpdatedView=next},ctx)==o.Feedback,"Wrong post-read identity.");
            }
            {
                var (ctx,call,v,o)=Fixture();
                bool Original(ToolProcessOutcome t)=>Sim.FogMoveMemory(call,v,t,ctx)==t.Feedback;
                Assert(Original(o with{TargetKey="other"}) && Original(o with{Feedback=o.Feedback+" Added."}) &&
                    Original(o.PrependReadAlert("- **Battle alert** Check the current battle.")) &&
                    Original(o with{AuditedActions=[o.AuditedActions[0],o.AuditedActions[0]]}),"Mixed evidence.");
                ctx.ReplyOnlyGuidance=true;Assert(Original(o),"Reply-only guidance.");ctx.ReplyOnlyGuidance=false;
                o.AuditedActions[0].Cmd.Parameters["acceptDirectTransition"]="false";
                Assert(Original(o),"A non-plain command changed the reminder.");
            }
        });
    }
}
