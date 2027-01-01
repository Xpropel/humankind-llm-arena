using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Sim=HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCounterFog314(Action<string,Action> run,Func<ulong,VisibleDenial307> sample)
    {
        const string lead="- **Updated this turn** Fame=18";
        const string note="T127 F332. Goal (3,0), maxTurns=3. Fogged then. No order sent. Recheck sight or a visible waypoint. Prior alert.";
        static string History(VisibleDenial307 s,bool main=true)=>new EarlierMoveGoal().Reminder(
            s.Call,s.Input,s.Outcome,s.Ctx,s.Tool,s.Outcome.Feedback,s.Outcome.Feedback,null,main);
        VisibleDenial307 Make(ulong army=33,bool after=false,int turns=3)
        {
            var s=sample(army);
            s.Input.Meta.OwnFame=17;s.Input.Meta.OwnFameExact=17;
            s.Ctx.SeedMidTurnAlertBaseline(s.Input);
            s.Input.Meta.OwnFame=18;s.Input.Meta.OwnFameExact=18;
            string update=s.Ctx.BuildSimultaneousMidTurnAlertIfChanged(s.Input);
            Assert(update==lead,"The fixture must produce exactly one independent counter update.");
            var o=s.Outcome;
            if(turns!=3)
            {
                s.Input.Meta.SandboxFrame=1_000_000;
                o.UpdatedView.Meta.SandboxFrame=1_000_001;
                var (cmd,ticket)=o.AuditedActions.Single();
                cmd.Parameters["maxTurns"]=turns.ToString(CultureInfo.InvariantCulture);
                s.Tool.ArgumentsJson=s.Call.ArgumentsJson=JsonSerializer.Serialize(
                    new{armyId=s.Tool.TargetKey,x=3,y=0,maxTurns=turns});
                o=o with {Feedback=$"ERROR [{o.ErrorCode}] "+ticket.Message+Sim.PathFailureDetail(cmd,ticket,s.Input)};
            }
            o=o.PrependReadAlert(update);
            o.UpdatedView.Meta.OwnFame=after?19:18;
            o.UpdatedView.Meta.OwnFameExact=after?19:18;
            if(after)o=o.AppendTurnAlert(s.Ctx.BuildSimultaneousMidTurnAlertIfChanged(o.UpdatedView));
            return s.Sign(o);
        }

        run("R314 counter fog preserves the original signed rejection and the next opening",()=>{
            var s=Make();var o=s.Outcome;var proof=s.Tool.Delivery;string raw=o.Feedback;
            void Save(string text)=>s.Ctx.RecordToolOutcomeForRejectionFeedback(
                s.Call.Name,s.Tool.TargetKey,false,s.Tool.ErrorCode,text);
            string Slot()=>s.Ctx.CollectTopUnrecoverableRejections().Single();
            string header=$"[{s.Tool.ErrorCode} @ move_army({s.Tool.TargetKey})] ";
            Save(raw);
            Assert(Slot()==header+lead && Sim.FogMoveMemory(s.Call,s.Input,o,s.Ctx)==raw,
                "Expected the old first-line slot to contain the counter only.");
            string summary=History(s);
            Save(summary);Save(summary);
            var next=Batch2BaseView(1);next.Meta.Turn=128;next.Meta.BridgeVersion="0.6.20";
            string prompt=TurnPromptAssembler.Assemble(next,new ManualRepository(),
                previousTurnRejections:s.Ctx.CollectTopUnrecoverableRejections()).PromptMarkdown;
            Assert(summary==note && Slot()==header+note && Slot().Length<=180 &&
                prompt.Split(header+note,StringSplitOptions.None).Length==2 &&
                proof!=null && proof==s.Tool.Delivery && proof.HasFullBody(raw) && !proof.HasFullBody(summary) &&
                raw==o.Feedback && OrderAudit.Kind(o.AuditedActions.Single().Res)==OrderAudit.Rejected &&
                OrderAudit.VerifiedActions(o.AuditedActions.Select(x=>x.Res))==0,
                "A counter hid the target, changed delivery, or credited an order.");
            s.Ctx.RecordToolOutcomeForRejectionFeedback("move_army","34",true,"","");
            Assert(Slot()==header+note,"An unrelated army cleared this slot.");
            s.Ctx.RecordToolOutcomeForRejectionFeedback("move_army",s.Tool.TargetKey,true,"","");
            Assert(s.Ctx.CollectTopUnrecoverableRejections().Count==0,"A later success did not clear the slot.");
        });

        run("R314 counter fog keeps the input time without consulting hidden details or changing old reminders",()=>{
            var s=Make(after:true);var goal=s.Input.Map.ExploredHexTiles[3];
            Assert(s.Outcome.UpdatedView.Map.ExploredHexTiles[3].VisibilityState=="LiveVisible" && History(s)==note,
                "A later sighting overwrote the historical reading.");
            goal.TerrainType="PrivateTerrain";goal.NodeFlags="PrivateFlag";goal.DistrictName="PrivateDistrict";
            goal.VisibleArmyGuid=912;goal.IsWater=true;
            Assert(History(s)==note && History(s,false)==s.Outcome.Feedback,"Hidden details or a wake changed the reminder.");
            var clean=sample(33);
            Assert(History(clean)==note.Replace(" Prior alert.","") && clean.Read()==clean.Outcome.Feedback,
                "An ordinary unprefixed fog history changed.");
            var longest=Make(ulong.MaxValue,turns:int.MaxValue);
            string shortText=History(longest);
            Assert(shortText=="T127 (3,0) maxTurns=2147483647. Fogged then. No order sent. Recheck sight. Prior alert." &&
                ($"[{longest.Tool.ErrorCode} @ move_army({longest.Tool.TargetKey})] "+shortText).Length<=180,
                "The scoped reminder was clipped.");
        });

        run("R314 counter fog rejects ambiguous or unbound alert envelopes",()=>{
            var s=sample(33);var o=s.Outcome;var signed=o.PrependReadAlert(lead);
            foreach(var changed in new[]{
                o with {Feedback=lead+"\n\n"+o.Feedback},
                signed with {Feedback=signed.Feedback.Replace("Fame=18","Fame=19")},
                signed with {Feedback=signed.Feedback.Replace("maxTurns=3","maxTurns=4")},
                signed with {Feedback=signed.Feedback+" extra"},
                o.PrependReadAlert("- **Battle alert** Review deployment."),
                o.PrependReadAlert(lead+"\n- Another notice."),
                o.PrependReadAlert(lead+", EndGame=unknown"),
                o.PrependReadAlert(lead+" range:44:2"),
                signed.AppendTurnAlert("- Own army 44 at (1,0) on input F555."),
                signed.AppendTurnAlert("- No order sent.")})
                Assert(History(s.Sign(changed))==changed.Feedback,"A changed or mixed receipt displaced the original.");
        });

        run("R314 counter fog requires exact order, actor, clock, map and body bindings",()=>{
            foreach(var edit in new Action<VisibleDenial307>[]{
                s=>s.Ctx.ReplyOnlyGuidance=true,s=>s.Ctx.MarkRefreshFailed(),s=>s.Tool.Round++,s=>s.Tool.EmpireIndex++,
                s=>s.Input.Meta.BridgeVersion="0.6.19",s=>s.Input.Meta.ObservationSequence=null,
                s=>s.Outcome.UpdatedView.Meta.SeatObservationSequence=s.Input.Meta.SeatObservationSequence,
                s=>s.Outcome.UpdatedView.Meta.CapturedAtUtc=s.Input.Meta.CapturedAtUtc,
                s=>s.Outcome.UpdatedView.Meta.LoadId="changed",s=>s.Input.Map.ExploredHexTiles[3].VisibilityState="Detected",
                s=>s.Input.Map.ExploredHexTiles[1].Column=3,s=>s.Input.Map.ExploredHexTiles[0].VisibleArmyGuid=0,
                s=>s.Outcome.UpdatedView.Military.OwnArmies[0].Units[0].UnitGuid=991,
                s=>s.Outcome.AuditedActions.Single().Res.PostOrderResponse="Invalid",
                s=>s.Outcome.AuditedActions.Single().Res.ActionId="other",
                s=>s.Outcome.AuditedActions.Single().Res.PathResultStatus="Fail",
                s=>s.Outcome.AuditedActions.Single().Cmd.Parameters["maxTurns"]="1",
                s=>s.Tool.Delivery=s.Tool.Delivery! with {BodySha256="wrong"},
                s=>s.Tool.Delivery=s.Tool.Delivery! with {PanelAlert=new(1,"other",0,null,new(1,"other"))},
                s=>s.Tool.Delivery=s.Tool.Delivery! with {RouteAlert=new(1,"other",new(1,"other"),new(1,"other"))},
                s=>s.Tool.Delivery=s.Tool.Delivery! with {MovePairVersion=null}})
            {
                var s=Make();edit(s);
                Assert(History(s)==s.Outcome.Feedback,"A conflicting observation became a goal reminder.");
            }
        });
    }

    private sealed record VisibleDenial307(ToolSessionContext Ctx,LlmToolCall Call,
        EmpireCompleteHumanView Input,ToolProcessOutcome Outcome,ToolCallAuditLine Tool)
    {
        internal string Read(bool primary=true,string? delivered=null,string? prior=null)=>
            Sim.VisibleMoveMemory(Call,Input,Outcome,Ctx,Tool,delivered??Outcome.Feedback,
                prior??Outcome.Feedback,primary);

        internal VisibleDenial307 Sign(ToolProcessOutcome outcome)
        {
            Tool.Delivery=ToolDeliveryProof.Capture(outcome.Feedback,Ctx.EmpireIndex,Ctx.Turn,
                Input,outcome.UpdatedView,Call.Name,Call.ArgumentsJson,action:Call.Id);
            return this with{Outcome=outcome};
        }
    }

    private static void RunVisibleMove307(Action<string,Action> run)
    {
        const string code="PlayerPathUnavailable";
        const string message="A complete player route could not be confirmed. No order sent.";
        const string prefix="[PlayerPathUnavailable @ move_army(33)] ";
        const string expected="T127 F332. Goal (3,0) was LiveVisible. No order sent. Cause unknown. "+
            "Read range:33:1 for candidates, then check with map_route.";

        static EmpireCompleteHumanView Page(bool later,ulong army)
        {
            var v=FieldView();
            var m=v.Meta;
            m.IsAlive=true;m.IsReady=false;m.BridgeVersion="0.6.20";m.EmpireGuid=77;
            m.SandboxFrame=later?335:332;m.ObservationSequence=later?52:46;
            m.SeatObservationSequence=later?10:9;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(later?40:39);
            var own=v.Military.OwnArmies.Single();
            own.ArmyGuid=army;own.State="Idle";own.MovementSpeed=4;own.UnitsTotalCount=own.Units.Count;
            own.IsAutoExplore=false;own.IsLocked=false;own.IsRetreating=false;
            own.OwnCondition=new(){OwnRosterVerified=true,HasGoToAction=false,CanFurtherGoToAction=false,
                IsLockedByBattle=false};
            foreach(var unit in own.Units){unit.MovementRatio=1;unit.MovementRatioExact=1;}
            v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=1;
            v.Map.ExploredHexTiles[0].VisibleArmyGuid=army;
            v.Map.ExploredHexTiles[3].VisibilityState="LiveVisible";
            v.Map.ExploredHexTiles[3].NodeFlags="None";v.Map.VisibleTileCount=4;
            return v;
        }

        static VisibleDenial307 Sample(int target=3,ulong army=33,string sight="LiveVisible",bool border=false)
        {
            var v=Page(false,army);var after=Page(true,army);
            v.Map.ExploredHexTiles[target].VisibilityState=sight;
            if(sight!="LiveVisible")v.Map.VisibleTileCount--;
            if(border)
            {
                v.Map.ExploredHexTiles[target].TerritoryIndex=6;
                v.Map.ExploredTerritories.Add(new(){TerritoryIndex=6,OwnerEmpireIndex=2});
                v.Diplomacy.MajorRelations.Add(new(){OtherEmpireIndex=2,ViewerAccess=new(){
                    ViewerEmpireIndex=1,PartnerEmpireIndex=2,CanCrossTerritory=false}});
            }
            var ctx=new ToolSessionContext(127,1,new(),null!,null!,null!){CurrentRoundIndex=2};
            string id=army.ToString(CultureInfo.InvariantCulture);
            var call=new LlmToolCall{Id="probe",Name="move_army",
                ArgumentsJson=JsonSerializer.Serialize(new{armyId=id,x=target,y=0,maxTurns=3})};
            var cmd=new GameActionCommandDto{ActionId=call.Id,ActionType=call.Name,Parameters=new()
                {{"armyGuid",id},{"tileIndex",target.ToString(CultureInfo.InvariantCulture)},{"maxTurns","3"}}};
            var ticket=new GameActionResultDto{ActionId=call.Id,ActionType=call.Name,OrderResponse=code,
                Message=message,OutcomeKind=OrderOutcomeKind.Failed};
            var read=PlainMoveRead.Capture(ctx,v,call.Id,cmd);
            string full=$"ERROR [{code}] "+message+Sim.PathFailureDetail(cmd,ticket,v)+read?.Hint(ctx,v,call.Id,cmd,ticket);
            var o=new ToolProcessOutcome(false,full,[(cmd,ticket)],after,code,id);
            var tool=new ToolCallAuditLine{ProviderCallSequence=7,Turn=127,EmpireIndex=1,Round=2,
                ToolCallId=call.Id,ToolName=call.Name,ArgumentsJson=call.ArgumentsJson,ErrorCode=code,
                TargetKey=ToolSessionContext.BuildTargetScopeKey(TurnToolCatalog.AllSpecs[call.Name],new()
                    {{"armyId",id},{"x",cmd.Parameters["tileIndex"]},{"y","0"},{"maxTurns","3"}}),
                StateDiffSummary=full[..Math.Min(220,full.Length)]};
            return new VisibleDenial307(ctx,call,v,o,tool).Sign(o);
        }

        RunCounterFog314(run,id=>Sample(army:id,sight:"ExploredFogged"));
        run("R307 visible goal remembers only the scoped read in the next prompt",()=>{
            var s=Sample();var original=s.Outcome.Feedback;
            var proof=s.Tool.Delivery;string excerpt=s.Tool.StateDiffSummary;
            var ledger=new EarlierMoveGoal();
            string prior=ledger.Record(s.Call,s.Input,s.Outcome,s.Ctx,original,true);
            Assert(prior==original && original.Contains("Optional read-only map_route(") &&
                original.Contains("range:33:3") && !(prefix+original)[..180].Contains("(3,0)"),
                "The fixture did not reproduce the clipped visible goal.");
            string note=s.Read(prior:prior);
            void Save()=>s.Ctx.RecordToolOutcomeForRejectionFeedback(s.Call.Name,s.Tool.TargetKey,false,code,note);
            Save();Save();
            string reminder=s.Ctx.CollectTopUnrecoverableRejections().Single();
            Assert(note==expected && reminder==prefix+expected && reminder.Length<=180,
                "Lost the requested position, sight at input or read-only checks.");
            var next=Batch2BaseView(1);next.Meta.Turn=128;next.Meta.BridgeVersion="0.6.20";
            string Prompt()=>TurnPromptAssembler.Assemble(next,new ManualRepository(),
                previousTurnRejections:s.Ctx.CollectTopUnrecoverableRejections()).PromptMarkdown;
            Assert(Prompt().Split(reminder,StringSplitOptions.None).Length==2 &&
                proof!=null && proof==s.Tool.Delivery && proof.HasFullBody(original) && !proof.HasFullBody(note) &&
                s.Tool.StateDiffSummary==excerpt && s.Outcome.Feedback==original &&
                OrderAudit.Kind(s.Outcome.AuditedActions.Single().Res)==OrderAudit.Rejected &&
                OrderAudit.VerifiedActions(s.Outcome.AuditedActions.Select(x=>x.Res))==0,
                "The signed body, excerpt or rejected status changed.");
            s.Ctx.RecordToolOutcomeForRejectionFeedback("move_army","34",true,"","");
            Assert(s.Ctx.CollectTopUnrecoverableRejections().Single()==reminder,"Cleared a different actor.");
            s.Ctx.RecordToolOutcomeForRejectionFeedback("move_army","33",true,"","");
            Assert(s.Ctx.CollectTopUnrecoverableRejections().Count==0 && !Prompt().Contains(reminder),
                "The same actor did not clear its error slot.");
        });

        run("R307 visible goal distinguishes a marked destination and exact optional guidance",()=>{
            var marked=Sample(target:2);
            Assert(!marked.Outcome.Feedback.Contains("Optional read-only map_route(") &&
                marked.Read()==expected.Replace("(3,0)","(2,0)"),"The marker implied an obstacle or invented a hint.");
            var plain=Sample();var border=Sample(border:true);
            Assert(plain.Read()==expected && border.Read()==expected &&
                border.Outcome.Feedback.Contains("Border flags alone") &&
                !plain.Outcome.Feedback.Contains("Border flags alone"),"The public border note changed the verdict.");
            var later=plain.Outcome.UpdatedView;
            later.Map.ExploredHexTiles[3].VisibilityState="ExploredFogged";later.Map.VisibleTileCount--;
            Assert(plain.Read()==expected,"Later visibility erased the earlier observation.");
            later.Map.HexTilesIncluded=false;later.Map.ExploredHexTiles.Clear();
            Assert(plain.Read()==expected,"The returned page supplied the destination.");
            var maximal=Sample(army:ulong.MaxValue);
            string maxId=ulong.MaxValue.ToString(CultureInfo.InvariantCulture);
            string shortNote=maximal.Read();
            Assert(shortNote==$"(3,0) visible then. No order sent. Cause unknown. range:{maxId}:1 candidates, then map_route." &&
                ($"[{code} @ move_army({maxId})] "+shortNote).Length<=180,"Clipped the longest scoped reminder.");
        });

        run("R307 visible goal never replaces fog history or a missing sight reading",()=>{
            var fog=Sample(sight:"ExploredFogged");var ledger=new EarlierMoveGoal();
            string old=ledger.Record(fog.Call,fog.Input,fog.Outcome,fog.Ctx,fog.Outcome.Feedback,true);
            Assert(old.Contains("Fogged then.") && fog.Read(prior:old)==old && fog.Read()==fog.Outcome.Feedback,
                "Fog history was overwritten with visible sight.");
            var detected=Sample(sight:"Detected");
            Assert(detected.Read()==detected.Outcome.Feedback,"Detection became live sight.");
            var s=Sample();
            Assert(s.Read(false)==s.Outcome.Feedback && s.Read(prior:"existing")=="existing" &&
                Sim.FogMoveMemory(s.Call,s.Input,s.Outcome,s.Ctx)==s.Outcome.Feedback,
                "A secondary call or another history slot was changed.");
            var later=Page(true,33);later.Meta.Turn++;later.Map.ExploredHexTiles[3].VisibilityState="ExploredFogged";
            var fresh=new EarlierMoveGoal();
            string original=fresh.Record(s.Call,s.Input,s.Outcome,s.Ctx,s.Outcome.Feedback,true);
            Assert(s.Read(prior:original)==expected && fresh.Opening(null,later,1,128)==null,
                "A visible request entered the earlier fog ledger.");
        });

        run("R307 visible goal requires a complete signed body and independently bounded notices",()=>{
            var s=Sample();var o=s.Outcome;
            const string before="- **LIVE SIMULTANEOUS-TURN WAR ALERT** Review diplomacy.";
            const string after="- **Updated this turn** Money=400";
            var both=o.PrependReadAlert(before).AppendTurnAlert(after);
            var exact=s.Sign(both);
            Assert(exact.Read()==expected+" Prior alert." && (prefix+exact.Read()).Length==180 &&
                exact.Outcome.Feedback==both.Feedback,"An authenticated independent alert changed the rejection.");
            Assert(s.Sign(o.AppendTurnAlert(after)).Read()==expected,"Lost a bounded trailing notice.");
            int start=o.Feedback.IndexOf(" Optional read-only map_route(",StringComparison.Ordinal);
            foreach(var changed in new[]{
                o with {Feedback=o.Feedback[..start]},o with {Feedback=o.Feedback.Replace("x=3","x=4")},
                o with {Feedback=o.Feedback.Replace("LiveVisible","Detected")},
                o with {Feedback=o.Feedback+" "},o with {Feedback=o.Feedback+o.Feedback},
                o with {Feedback=before+"\n\n"+o.Feedback},o with {Feedback=o.Feedback+"\n"+after},
                both with {Feedback=both.Feedback.Replace("WAR ALERT","WAR OTHER")},
                both with {Feedback=both.Feedback.Replace("Money=400","Money=401")},
                o.PrependReadAlert("- ERROR [Other] Another order."),o.PrependReadAlert("- range:4:1"),
                o.PrependReadAlert("- Own army 44 at (5,0) on input F332."),
                o.AppendTurnAlert("- No order sent."),o.AppendTurnAlert("- WARNING [Other] changed")})
                Assert(s.Sign(changed).Read()==changed.Feedback,"Replaced a partial, mixed or unbound receipt.");
            var mismatch=Sample();
            Assert(mismatch.Read(delivered:mismatch.Outcome.Feedback+" extra")==mismatch.Outcome.Feedback,
                "Promoted an unsigned extension.");
            var proof=mismatch.Tool.Delivery!;
            foreach(var altered in new[]{proof with{BodySha256="wrong"},proof with{BodyChars=1},
                proof with{InputFrame=331},proof with{ReturnedFrame=336},proof with{InputObservation=8},
                proof with{ReturnedObservation=11},proof with{InputCapturedAtUtc=null},proof with{ReturnedCapturedAtUtc=null},
                proof with{InputCapturedAtUtc=proof.InputCapturedAtUtc?.ToOffset(TimeSpan.FromHours(1))},
                proof with{ReturnedCapturedAtUtc=proof.ReturnedCapturedAtUtc?.ToOffset(TimeSpan.FromHours(-2))}})
            {
                mismatch.Tool.Delivery=altered;
                Assert(mismatch.Read()==mismatch.Outcome.Feedback,"Accepted a different digest or observation.");
            }
        });

        run("R307 visible goal rejects crossed tools, responses, selectors and posted orders",()=>{
            static void Reject(VisibleDenial307 s)=>Assert(s.Read()==s.Outcome.Feedback,"Accepted an unbound selection.");
            foreach(var edit in new Action<ToolCallAuditLine>[]{
                t=>t.ProviderCallSequence=null,t=>t.Round++,t=>t.EmpireIndex++,t=>t.Turn++,
                t=>t.ToolName="map_route",t=>t.ToolCallId="other",t=>t.ArgumentsJson="{}",t=>t.TargetKey="34",
                t=>t.PendingVerification=true,t=>t.IsEndTurnGate=true,t=>t.VerifiedActions=1,t=>t.Succeeded=true,
                t=>t.ErrorCode="Invalid",t=>t.Delivery=null})
            {var s=Sample();edit(s.Tool);Reject(s);}
            foreach(var edit in new Action<GameActionResultDto>[]{
                t=>t.ActionType="goto_and_settle",t=>t.ActionId="other",t=>t.Message+=" changed",
                t=>t.OrderResponse="Invalid",t=>t.OrderType="OrderGoTo",t=>t.PostOrderResponse="Invalid",
                t=>t.PostOrderResponseValue=2,t=>t.EngineFailureFlags=[],t=>t.ValidationReadings=[],
                t=>t.Succeeded=true,t=>t.OutcomeKind=OrderOutcomeKind.PendingOrUnverified,t=>t.IsTimeout=true,
                t=>t.VerificationMessage="pending",t=>t.FailureCode="other",t=>t.PathResultStatus="Fail",
                t=>t.ValidationFrame=332,t=>t.SubmittedTargetTile=3,t=>t.EngagementReceipt="other"})
            {var s=Sample();edit(s.Outcome.AuditedActions.Single().Res);Reject(s);}
            foreach(var edit in new Action<GameActionCommandDto>[]{
                c=>c.ActionId="other",c=>c.ActionType="attack_target",c=>c.Parameters["armyGuid"]="34",
                c=>c.Parameters["tileIndex"]="2",c=>c.Parameters["maxTurns"]="03",
                c=>c.Parameters["acceptDirectTransition"]="true",c=>c.Parameters.Remove("tileIndex")})
            {var s=Sample();edit(s.Outcome.AuditedActions.Single().Cmd);Reject(s);}
            foreach(string json in new[]{"""{"armyId":"33","x":2,"y":0,"maxTurns":3}""",
                """{"armyId":"34","x":3,"y":0,"maxTurns":3}""","""{"armyId":33,"x":3,"y":0,"maxTurns":3}""",
                """{"armyId":"33","x":3,"y":0,"maxTurns":3,"x":3}""",
                """{"armyId":"33","x":3,"y":0,"maxTurns":3,"extra":true}""",
                """{"armyId":"33","x":3,"y":0,"maxTurns":4}"""})
            {var s=Sample();s.Tool.ArgumentsJson=s.Call.ArgumentsJson=json;Reject(s);}
            var two=Sample();two.Outcome.AuditedActions.Add(two.Outcome.AuditedActions.Single());Reject(two);
        });

        run("R307 visible goal requires fresh own observations and one current actor and cell",()=>{
            foreach(var edit in new Action<VisibleDenial307>[]{
                s=>s.Ctx.ReplyOnlyGuidance=true,s=>s.Ctx.AfterReady=true,s=>s.Ctx.MarkRefreshFailed(),
                s=>s.Ctx.CurrentRoundIndex++,s=>s.Input.Meta.EmpireIndex++,s=>s.Input.Meta.Turn++,
                s=>s.Input.Meta.GameId="",s=>s.Input.Meta.WorldSeed=5,s=>s.Input.Meta.IsReady=true,
                s=>s.Input.Meta.BridgeVersion="0.6.19",s=>s.Input.UnavailableSections.Add("Map"),
                s=>s.Input.Meta.CapturedAtUtc=s.Input.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(2)),
                s=>s.Input.Meta.ObservationSequence=null,s=>s.Outcome.UpdatedView.Meta.ObservationSequence=46,
                s=>s.Outcome.UpdatedView.Meta.SeatObservationSequence=9,s=>s.Outcome.UpdatedView.Meta.SandboxFrame=332,
                s=>s.Outcome.UpdatedView.Meta.CapturedAtUtc=s.Input.Meta.CapturedAtUtc,
                s=>s.Outcome.UpdatedView.Meta.LoadId="different",s=>s.Outcome.UpdatedView.Meta.EmpireGuid++,
                s=>s.Outcome.UpdatedView.Meta.IsAlive=false,s=>s.Outcome.UpdatedView.Meta.Turn++,
                s=>s.Input.Map.ExploredTileCount++,s=>s.Input.Map.ExploredHexTiles[3].Column=1,
                s=>s.Input.Map.ExploredHexTiles[0].VisibleArmyGuid=0,s=>s.Input.Map.ExploredHexTiles[1].VisibleArmyGuid=33,
                s=>s.Input.Map.ExploredHexTiles[1].Column=3,s=>s.Input.Map.ExploredHexTiles[1].TileIndex=3,
                s=>s.Input.Military.OwnArmies[0].OwnCondition.OwnRosterVerified=false,
                s=>s.Input.Military.OwnArmies[0].UnitsTotalCount++,s=>s.Input.Military.OwnArmies[0].IsAutoExplore=true,
                s=>s.Input.Military.OwnArmies[0].GoToDestinationTileIndex=3,
                s=>s.Input.Military.OwnArmies[0].IsLocked=true,s=>s.Input.Military.OwnArmies[0].OwnerEmpireIndex=2,
                s=>s.Input.Military.OwnArmies.Add(s.Input.Military.OwnArmies[0]),
                s=>s.Outcome.UpdatedView.Military.OwnArmies[0].Units[0].UnitGuid=null,
                s=>s.Outcome.UpdatedView.Military.OwnArmies[0].Units[0].UnitGuid=0,
                s=>s.Outcome.UpdatedView.Military.OwnArmies[0].Units[0].UnitGuid=501})
            {
                var s=Sample();edit(s);
                Assert(s.Sign(s.Outcome).Read()==s.Outcome.Feedback,"A missing or changed field supplied evidence.");
            }
        });
    }
}
