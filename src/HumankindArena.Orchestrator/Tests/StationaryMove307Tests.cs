using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Sim=HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunStationaryMove307(Action<string,Action> run,
        Func<int,int,int?,decimal,EmpireCompleteHumanView> page,Func<GameActionCommandDto> move,
        Func<GameActionResultDto> ticket)
    {
        const string prefix="WARNING [PendingOrUnverified] ";
        const string status="OrderGoTo result Valid/Valid. Effect unconfirmed. Do not resubmit yet.";
        const string lead=status+" Army 31 target (4,1).";
        const string expected=lead+"\nInput maxTurns=2. F10 and F11 both showed (0,1) [tile 8], idle on land. "+
            "Same roster (3 units), full MP 4/4, none embarked. GoTo off, no listed destination, continue unavailable, "+
            "no battle lock. Cause unknown. Recheck view_panel(tab=\"military\",targetId=\"31\").";
        static ArmyCompleteState Actor(EmpireCompleteHumanView v)=>v.Military.OwnArmies.Single(a=>a.ArmyGuid==31);
        static HexTileCompleteState Cell(EmpireCompleteHumanView v,int tile)=>v.Map.ExploredHexTiles.Single(h=>h.TileIndex==tile);
        EmpireCompleteHumanView View(int frame,int tile=8,int? goal=null)
        {
            var v=page(frame,tile,goal,1m);
            var a=Actor(v);
            a.Domain="Land";a.Flags="RoadMode";a.TerritoryIndex=3;Cell(v,tile).TerritoryIndex=3;
            a.Units.Add(new(){UnitGuid=103,DefinitionName="Probe",MovementRatioExact=1m,MovementRatio=1f});
            a.UnitsTotalCount=a.Units.Count;
            return v;
        }
        GameActionResultDto Valid()
        {
            var t=ticket();t.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;t.PathResultStatus="Success";
            return t;
        }
        (OrderOutcomeKind Outcome,string Feedback) Read(EmpireCompleteHumanView a,EmpireCompleteHumanView b,
            GameActionCommandDto? c=null,GameActionResultDto? t=null)=>
            Sim.VerifySimulationStateDiffOutcome(1,c??move(),t??Valid(),a,b);

        run("R307 stationary move requires consistent optional capture clocks and UTC on both pages",()=>{
            void Check(long? first,long? last,int startOffset,int endOffset,bool show)
            {
                var a=View(10);var b=View(11);
                a.Meta.ObservationSequence=first;b.Meta.ObservationSequence=last;
                a.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(startOffset));
                b.Meta.CapturedAtUtc=b.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(endOffset));
                var result=Read(a,b);
                Assert(result.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                    (show ? result.Feedback==expected :
                        result.Feedback.Contains("OrderGoTo returned Valid/Valid") && !result.Feedback.Contains(status)),
                    "Unexpected stationary clock decision.");
            }
            Check(null,null,0,0,true);
            Check(50,57,0,0,true);
            Check(null,57,0,0,false);
            Check(50,null,0,0,false);
            Check(-1,57,0,0,false);
            Check(0,57,0,0,false);
            Check(50,50,0,0,false);
            Check(50,49,0,0,false);
            Check(50,57,1,0,false);
            Check(50,57,0,-1,false);
        });

        run("R307 stationary move keeps the entire scoped warning at the 180 character opening limit",()=>{
            void Check(ulong army,bool wide,int length,string label,string continuation)
            {
                string id=army.ToString(CultureInfo.InvariantCulture);
                var a=View(10);var b=View(11);
                foreach(var v in new[]{a,b})
                {
                    var own=Actor(v);
                    own.ArmyGuid=army;Cell(v,8).VisibleArmyGuid=army;
                    if(!wide)continue;
                    // Sparse synthetic map. The goal is the last tile and is not in the player's view.
                    v.Meta.WorldWidth=v.Meta.WorldHeight=10001;
                    v.Map.TotalWorldTiles=100020001;
                    own.Column=8;own.Row=0;
                    foreach(var h in v.Map.ExploredHexTiles){h.Column=h.TileIndex;h.Row=0;}
                }
                var c=move();c.Parameters["armyGuid"]=id;
                if(wide)c.Parameters["tileIndex"]="100020000";
                var result=Read(a,b,c);
                string line=prefix+status+" "+label;
                string body=prefix+result.Feedback;
                var args=new Dictionary<string,string>{{"armyId",id},{"x",wide?"10000":"4"},
                    {"y",wide?"10000":"1"},{"maxTurns","2"}};
                string scope=ToolSessionContext.BuildTargetScopeKey(TurnToolCatalog.AllSpecs["move_army"],args);
                var ctx=new ToolSessionContext(7,1,null!,null!,null!,null!);
                ctx.RecordToolOutcomeForRejectionFeedback("move_army",scope,false,OrderAudit.Pending,body);
                string note=ctx.CollectTopUnrecoverableRejections().Single();
                Assert(result.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                    body.StartsWith(line+"\n"+continuation+"Input maxTurns=2.",StringComparison.Ordinal) &&
                    body.EndsWith($"Recheck view_panel(tab=\"military\",targetId=\"{id}\").",StringComparison.Ordinal) &&
                    note==$"[PendingOrUnverified @ move_army({id})] "+line && note.Length==length && length<=180,
                    "Lost the actor, goal or pending verdict in the scoped reminder.");
                var next=Batch2BaseView(1);next.Meta.Turn=8;next.Meta.BridgeVersion="0.6.20";
                string prompt=TurnPromptAssembler.Assemble(next,new ManualRepository(),
                    previousTurnRejections:ctx.CollectTopUnrecoverableRejections()).PromptMarkdown;
                Assert(prompt.Split(note,StringSplitOptions.None).Length==2,"Clipped or duplicated the next opening.");
                ctx.RecordToolOutcomeForRejectionFeedback("move_army","32",true,"","");
                Assert(ctx.CollectTopUnrecoverableRejections().Single()==note,"Cleared another actor's warning.");
                ctx.RecordToolOutcomeForRejectionFeedback("move_army",scope,true,"","");
                Assert(ctx.CollectTopUnrecoverableRejections().Count==0,"Did not clear the same actor's warning.");
            }
            string max=ulong.MaxValue.ToString(CultureInfo.InvariantCulture);
            Check(123456789012UL,false,180,"Army 123456789012 target (4,1).","");
            Check(1234567890123UL,false,168,"Army target (4,1).","Army 1234567890123. ");
            Check(ulong.MaxValue,false,175,"Army target (4,1).",$"Army {max}. ");
            Check(ulong.MaxValue,true,178,"Army goal #100020000.",$"Army {max} target (10000,10000). ");
        });

        run("R307 stationary move preserves pre-order alerts for long army IDs",()=>{
            var a=View(10);var b=View(11);var ctx=new ToolSessionContext(7,1,null!,null!,null!,null!);
            ctx.SeedMidTurnAlertBaseline(View(9));
            foreach(var v in new[]{a,b})
            {
                Actor(v).ArmyGuid=ulong.MaxValue;Cell(v,8).VisibleArmyGuid=ulong.MaxValue;
                v.Diplomacy.MajorRelations.Add(new(){OtherEmpireIndex=2,IsAtWar=true,DiplomaticState="War"});
            }
            var alert=ctx.BuildSimultaneousMidTurnAlertIfChanged(a);
            string id=ulong.MaxValue.ToString(CultureInfo.InvariantCulture);
            var c=move();c.Parameters["armyGuid"]=id;var t=Valid();
            var call=new LlmToolCall{Id=c.ActionId,Name=c.ActionType,
                ArgumentsJson="{\"armyId\":\""+id+"\",\"x\":4,\"y\":1,\"maxTurns\":2}"};
            var result=Read(a,b,c,t);t.VerificationMessage=result.Feedback;
            var o=new ToolProcessOutcome(false,prefix+result.Feedback,[(c,t)],b,OrderAudit.Pending,id)
                .PrependReadAlert(alert).AppendTurnAlert("- **Updated this turn** Money=400");
            string body=o.Feedback;
            var stamp=ToolDeliveryProof.Capture(body,1,7,a,b,call.Name,call.ArgumentsJson,action:c.ActionId)!;
            string brief=Sim.PendingMoveBrief(call,a,o,1,7);
            Assert(result.Outcome==OrderOutcomeKind.PendingOrUnverified && alert.Length>0 &&
                body.Contains(alert) && body.Contains(prefix+status+" Army target (4,1).\nArmy "+id+". ") &&
                brief==prefix+status+" Pre-order alert." && stamp.HasFullBody(body) && !stamp.HasFullBody(brief) &&
                o.Feedback==body && OrderAudit.VerifiedActions([t])==0,"Changed the signed body or pending warning.");
            var edited=o with{Feedback=body.Replace("Army "+id+". ","Army 32. ")};
            Assert(Sim.PendingMoveBrief(call,a,edited,1,7)==edited.Feedback,"Accepted another actor's alert body.");
        });

        run("R307 stationary move reports two readings without a route, a cause or effect credit",()=>{
            var a=View(10);var b=View(11);
            Actor(b).Units.Reverse();
            var c=move();var t=Valid();var result=Read(a,b,c,t);
            Assert(result.Outcome==OrderOutcomeKind.PendingOrUnverified && result.Feedback==expected &&
                result.Feedback.Length+prefix.Length<=400 && t.Succeeded && t.PostOrderResponseValue==1,
                "A stationary pair must retain the accepted ticket and the exact caution.");
            // Neither an obscured goal nor changes to unreported data may change the observation.
            var goal=Cell(b,12);
            goal.VisibilityState="ExploredFogged";goal.DistrictName="Hidden";goal.VisibleArmyGuid=999;
            Assert(Read(a,b,c,t)==result,"Destination data changed the receipt.");
            b.Map.ExploredHexTiles.Remove(goal);
            Assert(Read(a,b,c,t)==result,"Destination inspection was required for an input coordinate.");
            t.VerificationMessage=result.Feedback;
            var ctx=new ToolSessionContext(7,1,null!,null!,null!,null!);
            var o=new ToolProcessOutcome(false,prefix+result.Feedback,[(c,t)],b,OrderAudit.Pending,"31");
            bool observed=true;
            var final=EmpireTurnToolSession.FinalizeSequentialToolView(ctx,false,a,o,ref observed);
            ctx.RecordToolOutcomeForRejectionFeedback("move_army","31",false,OrderAudit.Pending,o.Feedback);
            string reminder=ctx.CollectTopUnrecoverableRejections().Single();
            Assert(!observed && ctx.NeedsFreshViewBeforeNextMutation && ReferenceEquals(final.NextView,b) &&
                OrderAudit.Kind(t)==OrderAudit.Pending && OrderAudit.VerifiedActions([t])==0 &&
                reminder=="[PendingOrUnverified @ move_army(31)] "+prefix+lead && reminder.Length<=180,
                "Pending status, mandatory refresh or compact reminder was lost.");
            var memory=new FinalBatchObservations();
            memory.Observe(1,1,7,"move_army",a,o);
            Assert(memory.For(1,b).Length==0,"No verified move may enter final-batch history.");
        });

        run("R307 undisclosed paths leave the first order unverified even if a new choice reaches the same goal",()=>{
            var a=View(10);var b=View(11);var c=move();var t=Valid();
            t.PathResultStatus=null;
            var first=Read(a,b,c,t);
            Assert(first.Outcome==OrderOutcomeKind.PendingOrUnverified && first.Feedback==expected &&
                first==Read(a,b) && t.PathResultStatus==null && OrderAudit.VerifiedActions([t])==0,
                "A missing path changed the observations, attributed a cause or awarded progress.");
            Cell(b,12).VisibilityState="ExploredFogged";Cell(b,12).VisibleArmyGuid=777;
            Assert(Read(a,b,c,t)==first,"Undisclosed target details influenced the result.");
            b.Map.ExploredHexTiles.Remove(Cell(b,12));
            Assert(Read(a,b,c,t)==first,"The selected goal required a target reading.");
            t.VerificationMessage=first.Feedback;
            var o=new ToolProcessOutcome(false,prefix+first.Feedback,[(c,t)],b,OrderAudit.Pending,"31");
            var ctx=new ToolSessionContext(7,1,null!,null!,null!,null!);
            bool observed=true;
            EmpireTurnToolSession.FinalizeSequentialToolView(ctx,false,a,o,ref observed);
            Assert(!observed && ctx.NeedsFreshViewBeforeNextMutation,"Missing path skipped the refresh.");
            // A fresh decision can have the same goal. Its ticket and views are independent.
            var next=move();var ticket2=Valid();next.ActionId=ticket2.ActionId="new-selection";
            var reread=View(12);var reached=View(13,12);
            var second=Read(reread,reached,next,ticket2);
            ticket2.OutcomeKind=second.Outcome;
            Assert(second.Outcome==OrderOutcomeKind.Applied && !second.Feedback.Contains(status) &&
                OrderAudit.Kind(t)==OrderAudit.Pending && OrderAudit.VerifiedActions([t,ticket2])==1 &&
                t.VerificationMessage==first.Feedback && Read(a,b,c,t)==first,
                "The later order was lost or credited to the pending ticket.");
            var stillActive=Valid();stillActive.PathResultStatus=null;
            var active=Read(View(12,8,12),View(13,8,12),t:stillActive);
            Assert(active.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                active.Feedback.Contains("already queued before this order") && !active.Feedback.Contains(lead),
                "A route already listed at decision time was reported as new or idle.");
        });

        run("R307 stationary move preserves signed pre-order alerts and the short pending projection",()=>{
            var ctx=new ToolSessionContext(7,1,null!,null!,null!,null!);
            ctx.SeedMidTurnAlertBaseline(View(9));
            var a=View(10);var b=View(11);
            foreach(var v in new[]{a,b})
                v.Diplomacy.MajorRelations.Add(new(){OtherEmpireIndex=2,IsAtWar=true,DiplomaticState="War"});
            var alert=ctx.BuildSimultaneousMidTurnAlertIfChanged(a);
            var c=move();var t=Valid();
            var call=new LlmToolCall{Id=c.ActionId,Name=c.ActionType,
                ArgumentsJson="""{"armyId":"31","x":4,"y":1,"maxTurns":2}"""};
            var result=Read(a,b,c,t);
            t.VerificationMessage=result.Feedback;
            var o=new ToolProcessOutcome(false,prefix+result.Feedback,[(c,t)],b,OrderAudit.Pending,"31")
                .PrependReadAlert(alert).AppendTurnAlert("- **Updated this turn** Money=400");
            string full=o.Feedback;
            var stamp=ToolDeliveryProof.Capture(full,1,7,a,b,call.Name,call.ArgumentsJson,action:c.ActionId)!
                .WithMovementAlert(call,o,a,1,7,full);
            var brief=Sim.PendingMoveBrief(call,a,o,1,7);
            Assert(result.Feedback==expected && alert.Length>0 && full.Contains(alert) && full.Contains(prefix+expected) &&
                brief==prefix+status+" Pre-order alert." && stamp.HasFullBody(full) && !stamp.HasFullBody(brief) &&
                stamp.MovementAlert==null && stamp.March==null && o.Feedback==full,"Replaced the receipt or implied progress.");
            var edited=o with{Feedback=full.Replace("full MP","spent MP")};
            Assert(Sim.PendingMoveBrief(call,a,edited,1,7)==edited.Feedback,"Projected an edited body.");
            t.PathResultStatus=null;
            Assert(Read(a,b,c,t)==result && Sim.PendingMoveBrief(call,a,o,1,7)==brief && stamp.HasFullBody(o.Feedback),
                "A pre-order alert suppressed the observation when no path status was disclosed.");
            const string old="OrderGoTo accepted (Valid/Valid). Effect unconfirmed. Do not resubmit.";
            var prior=o with{Feedback=full.Replace(status,old)};
            var priorStamp=ToolDeliveryProof.Capture(prior.Feedback,1,7,a,b,call.Name,call.ArgumentsJson,action:c.ActionId)!;
            t.VerificationMessage=result.Feedback.Replace(status,old);
            Assert(status.Length==old.Length && priorStamp.HasFullBody(prior.Feedback) && !priorStamp.HasFullBody(full) &&
                !stamp.HasFullBody(prior.Feedback) && Sim.PendingMoveBrief(call,a,prior,1,7)==prior.Feedback,
                "Rewrote a historical body or confused two equal-length receipts.");
            t.VerificationMessage=result.Feedback;
            call.ArgumentsJson=call.ArgumentsJson.Replace("\"x\":4","\"x\":5");
            Assert(Sim.PendingMoveBrief(call,a,o,1,7)==full,"Projected a crossed selection.");
        });

        run("R307 stationary move keeps arrival, queue changes, a retained goal and native refusal distinct",()=>{
            var a=View(10);var queued=View(11,8,12);
            var fresh=Read(a,queued);
            Assert(fresh.Outcome==OrderOutcomeKind.Applied && fresh.Feedback.Contains("queued") &&
                fresh.Feedback.Contains("No displacement observed") && !fresh.Feedback.Contains(lead),"Lost new queue.");
            var prior=Read(View(10,8,12),queued);
            Assert(prior.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                prior.Feedback.Contains("already queued before this order"),"Reconfirmed an existing queue.");
            Actor(queued).OwnCondition.HasGoToAction=false;
            var listed=Read(a,queued);
            Assert(listed.Outcome==OrderOutcomeKind.PendingOrUnverified && listed.Feedback.Contains("is listed.") &&
                !listed.Feedback.Contains(lead),"Conflated a listed destination and an empty route.");
            Assert(Read(a,View(11,12)).Outcome==OrderOutcomeKind.Applied,"Lost arrival.");
            var invalid=Valid();invalid.Succeeded=false;invalid.OutcomeKind=OrderOutcomeKind.Failed;
            invalid.OrderResponse=invalid.PostOrderResponse="Invalid";invalid.PostOrderResponseValue=2;
            var refused=Read(a,View(11),t:invalid);
            Assert(refused.Outcome==OrderOutcomeKind.Failed && !refused.Feedback.Contains(status),"Lost refusal.");
        });

        run("R307 stationary move rejects changed members, movement, transport, battle and uncertain readings",()=>{
            int test=0;
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                v=>Actor(v).OwnCondition.OwnRosterVerified=false,v=>Actor(v).UnitsTotalCount++,
                v=>Actor(v).Units[0].UnitGuid=201,v=>Actor(v).Units[0].UnitGuid=102,
                v=>Actor(v).Units[0].MovementRatioExact=null,v=>Actor(v).Units[0].MovementRatio=.5f,
                v=>Actor(v).Units[1].MovementRatioExact=.999m,v=>Actor(v).MovementSpeed=3,
                v=>Actor(v).Units[0].IsEmbarked=true,v=>Actor(v).IsOnWater=true,v=>Actor(v).Domain="Water",
                v=>Cell(v,8).IsWater=true,v=>Actor(v).State="Moving",v=>Actor(v).IsAutoExplore=true,
                v=>Actor(v).IsRetreating=true,v=>Actor(v).IsLocked=true,v=>Actor(v).ViewerBattleSlot=0,
                v=>Actor(v).OwnCondition.IsLockedByBattle=true,v=>Actor(v).OwnCondition.BattleRole="MainParticipant",
                v=>v.Military.ActiveBattles.Add(new(){BattleGuid=3,DefenderMainArmyGuid=31}),
                v=>v.Military.OwnSquadrons.Add(new(){SquadronGuid=7,Units=[new(){UnitGuid=101}]}),
                v=>Actor(v).OwnCondition.HasGoToAction=null,v=>Actor(v).OwnCondition.HasGoToAction=true,
                v=>Actor(v).OwnCondition.CanFurtherGoToAction=true,v=>Actor(v).GoToDestinationTurn=0,
                v=>Actor(v).GoToDestinationTileIndex=11,v=>Cell(v,8).VisibleArmyGuid=0,
                v=>Cell(v,9).VisibleArmyGuid=31,v=>Cell(v,8).VisibilityState="ExploredFogged",
                v=>Cell(v,8).TerritoryIndex++,v=>v.Meta.LoadId="other",v=>v.Meta.GameId="other",
                v=>v.Meta.EmpireGuid++,v=>v.Meta.EmpireIndex++,v=>v.Meta.Turn++,v=>v.Meta.BridgeVersion="0.6.19",
                v=>v.Meta.SeatObservationSequence=null,v=>v.Meta.CapturedAtUtc=default,
                v=>v.UnavailableSections.Add("Military")})
            foreach(bool before in new[]{true,false}){
                var a=View(10);var b=View(11);
                change(before?a:b);
                var t=Valid();t.PathResultStatus=null;
                Assert(!Read(a,b).Feedback.Contains(lead) && !Read(a,b,t:t).Feedback.Contains(lead),
                    "Invalid endpoint "+(++test));
            }
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.SandboxFrame=10,v=>v.Meta.SeatObservationSequence=10,
                v=>v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(10)}){
                var b=View(11);change(b);
                Assert(!Read(View(10),b).Feedback.Contains(lead),"Stale sample "+(++test));
            }
        });

        run("R307 stationary move requires a plain request and a consistent accepted ticket",()=>{
            var a=View(10);var b=View(11);
            foreach(var change in new Action<GameActionResultDto>[]{
                t=>t.ActionId="other",t=>t.ActionType="attack_target",t=>t.OrderType="OrderGoToAndSettle",
                t=>t.OrderResponse="Invalid",t=>t.PostOrderResponseValue=null,t=>t.PostOrderResponse="Invalid",
                t=>t.PathResultStatus="",t=>t.PathResultStatus="Fail",t=>t.IsTimeout=true,
                t=>t.ValidationFrame=11,t=>t.EngineFailureFlags=["Conflict"],t=>t.FailureCode="Conflict",
                t=>t.SubmittedTargetTile=12,t=>t.EngagementReceipt="other"}){
                foreach(var path in new string?[]{"Success",null}){
                    var t=Valid();t.PathResultStatus=path;change(t);
                    Assert(!Read(a,b,t:t).Feedback.Contains(lead),"Used a conflicting ticket.");
                }
            }
            foreach(var change in new Action<GameActionCommandDto>[]{
                c=>c.Parameters.Remove("maxTurns"),c=>c.Parameters["maxTurns"]="0",c=>c.Parameters["maxTurns"]="02",
                c=>c.Parameters["armyGuid"]="031",c=>c.Parameters["tileIndex"]="012",
                c=>c.Parameters["acceptDirectTransition"]="true"}){
                var c=move();change(c);
                Assert(!Read(a,b,c).Feedback.Contains(lead),"Unbound movement selection.");
            }
        });
    }
}
