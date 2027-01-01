using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Sim=HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPendingBrief285(Action<string,Action> run,
        Func<int,int,int?,decimal,EmpireCompleteHumanView> page,Func<GameActionCommandDto> move,
        Func<GameActionResultDto> ticket)
    {
        const string prefix="WARNING [PendingOrUnverified] ";
        const string expected=prefix+"OrderGoTo result Valid/Valid. Effect unconfirmed. Do not resubmit yet. Pre-order alert.";
        const string tail="- **Updated this turn** Money=400";
        static ToolSessionContext Context()=>new(7,1,null!,null!,null!,null!);
        (LlmToolCall Call,EmpireCompleteHumanView Input,ToolProcessOutcome Result) Sample(string mode)
        {
            bool battle=mode=="battle";
            var first=page(10,8,battle?null:10,1);
            var last=page(11,9,battle?null:10,battle?1:.5m);
            var ctx=Context();
            ctx.SeedMidTurnAlertBaseline(page(9,8,10,1));
            first.Diplomacy.MajorRelations.Add(new(){OtherEmpireIndex=2,IsAtWar=true,DiplomaticState="War"});
            last.Diplomacy.MajorRelations.Add(new(){OtherEmpireIndex=2,IsAtWar=true,DiplomaticState="War"});
            string lead=ctx.BuildSimultaneousMidTurnAlertIfChanged(first);
            Assert(lead.Contains("LIVE SIMULTANEOUS-TURN WAR ALERT") && ToolDeliveryProof.NoticePart(lead+"\n\n",true),
                "Expected pre-order player alert.");
            var cmd=move();var res=ticket();
            ulong id=mode=="max"?ulong.MaxValue:31;
            string target=id.ToString(CultureInfo.InvariantCulture);
            foreach(var v in new[]{first,last}){
                var own=v.Military.OwnArmies.Single();
                own.ArmyGuid=id;
                v.Map.ExploredHexTiles.Single(h=>h.TileIndex==own.TileIndex).VisibleArmyGuid=id;
            }
            cmd.Parameters["armyGuid"]=target;
            var call=new LlmToolCall{Id=cmd.ActionId,Name=cmd.ActionType,
                ArgumentsJson="{\"armyId\":\""+target+"\",\"x\":4,\"y\":1,\"maxTurns\":2}"};
            if(battle){
                last.Military.ActiveBattles.Add(new(){BattleGuid=140,AttackerEmpireIndex=1,DefenderEmpireIndex=2,
                    BattleTileIndex=9,BattleColumn=1,BattleRow=1,BattleState="ContenderRound",
                    ViewerTurn=new(){EmpireIndex=1,ViewerRole="Attacker",OwnGroupRole="Attacker",
                        OwnContenderVerified=true,BattleState="ContenderRound"},
                    Report=new(){Available=true,SimulationBattleState="ContenderRound",
                        Units=[new(){ArmyGuid=44,EmpireIndex=1,UnitGuid=45,BattleUnitGuid=1045,IsVisibleToViewer=true}]}});
            }
            var observed=Sim.VerifySimulationStateDiffOutcome(1,cmd,res,first,last);
            Assert(observed.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                (battle?observed.Feedback.Contains("No new active battle verified for this army.") &&
                    observed.Feedback.Contains("[NEW ACTIVE BATTLE ALERT]"):observed.Feedback.Contains("Reroute unconfirmed.")),
                "Wrong pending result.");
            res.OutcomeKind=observed.Outcome;res.VerificationMessage=observed.Feedback;
            var result=new ToolProcessOutcome(false,prefix+observed.Feedback,[(cmd,res)],last,OrderAudit.Pending,target);
            result=result.PrependReadAlert(lead);
            if(mode=="tail")result=result.AppendTurnAlert(tail);
            return (call,first,result);
        }

        run("R285 alert before a partial move preserves warning in short projections only",()=>{
            foreach(var mode in new[]{"redirect","battle","tail","max"}){
                var (call,first,outcome)=Sample(mode);
                string full=outcome.Feedback;
                var stamp=ToolDeliveryProof.Capture(full,1,7,first,outcome.UpdatedView,call.Name,call.ArgumentsJson,action:call.Id)!;
                var ctx=Context();
                void Save(string text)=>ctx.RecordToolOutcomeForRejectionFeedback(call.Name,outcome.TargetKey,false,OrderAudit.Pending,text);
                Save(full);
                var old=ctx.CollectTopUnrecoverableRejections().Single();
                Assert(old.Contains("WAR ALERT") && !old.Contains("Do not resubmit yet."),"Leading notice did not hide the warning.");
                var brief=Sim.PendingMoveBrief(call,first,outcome,1,7);
                Save(brief);Save(brief);
                var visible=ctx.CollectTopUnrecoverableRejections().Single();
                Assert(brief==expected && !brief.Contains("battle",StringComparison.OrdinalIgnoreCase) &&
                    visible=="[PendingOrUnverified @ move_army("+outcome.TargetKey+")] "+brief &&
                    visible.Length<=180 && brief.Length<=220,"Clipped, misattributed or duplicated short warning.");
                Assert(full==outcome.Feedback && stamp.HasFullBody(full) && !stamp.HasFullBody(brief) &&
                    full.Contains("WAR ALERT") && full.Contains(prefix) &&
                    stamp==ToolDeliveryProof.Capture(full,1,7,first,outcome.UpdatedView,call.Name,call.ArgumentsJson,action:call.Id) &&
                    OrderAudit.VerifiedActions(outcome.AuditedActions.Select(p=>p.Res))==0 &&
                    OrderAudit.Kind(outcome.AuditedActions.Single().Res)==OrderAudit.Pending,"Changed signed body or disposition.");
                if(mode=="max"){
                    var next=Batch2BaseView(1);next.Meta.Turn=8;next.Meta.BridgeVersion="0.6.20";
                    string prompt=TurnPromptAssembler.Assemble(next,new ManualRepository(),
                        previousTurnRejections:ctx.CollectTopUnrecoverableRejections()).PromptMarkdown;
                    Assert(prompt.Split(visible,StringSplitOptions.None).Length==2,"Wrong next-opening summary budget.");
                }
                ctx.RecordToolOutcomeForRejectionFeedback("move_army","32",true,"","");
                Assert(ctx.CollectTopUnrecoverableRejections().Single()==visible,"Another actor cleared the warning.");
                ctx.RecordToolOutcomeForRejectionFeedback("move_army",outcome.TargetKey,true,"","");
                Assert(ctx.CollectTopUnrecoverableRejections().Count==0,"Same scope failed to clear.");
            }
        });
        run("R285 unbound alerts, commands, scopes and unrelated pending messages keep the original projection",()=>{
            foreach(string mode in new[]{"no-boundary","no-alert","prefix","spoof","suffix","changed-tail","nested",
                "changed-vm","not-pending","timeout","post","failed","pair","key","army","args","other-tool","other-id",
                "no-before","wrong-seat","turn","game","load","empire","clock","same-observation","same-frame",
                "unavailable","old-version","other-effect","invalid-state"}){
                var (call,first,o)=Sample("redirect");
                var (cmd,t)=o.AuditedActions.Single();
                var m=o.UpdatedView.Meta;
                switch(mode){
                    case "no-boundary":o=new(false,o.Feedback,o.AuditedActions,o.UpdatedView,o.ErrorCode,o.TargetKey);break;
                    case "no-alert":o=new(false,prefix+t.VerificationMessage,o.AuditedActions,o.UpdatedView,o.ErrorCode,o.TargetKey);break;
                    case "prefix":o=o with{Feedback=o.Feedback.Replace("WAR ALERT","FAK ALERT")};break;
                    case "spoof":o=o with{Feedback=o.Feedback.Replace(prefix,"SUCCESS: ")};break;
                    case "suffix":o=o with{Feedback=o.Feedback+"\n"+tail};break;
                    case "changed-tail":o=o.AppendTurnAlert(tail);o=o with{Feedback=o.Feedback.Replace("Money=400","Money=401")};break;
                    case "nested":o=o.PrependReadAlert("- "+prefix+"old");break;
                    case "changed-vm":t.VerificationMessage+="x";o=o with{Feedback=o.Feedback+"x"};break;
                    case "not-pending":t.OutcomeKind=OrderOutcomeKind.Applied;break;
                    case "timeout":t.IsTimeout=true;break;
                    case "post":t.PostOrderResponseValue=null;break;
                    case "failed":t.Succeeded=false;break;
                    case "pair":o.AuditedActions.Add((cmd,t));break;
                    case "key":o=o with{TargetKey="32"};break;
                    case "army":cmd.Parameters["armyGuid"]="32";break;
                    case "args":call.ArgumentsJson=call.ArgumentsJson.Replace("\"x\":4","\"x\":3");break;
                    case "other-tool":call.Name="army_upkeep";break;
                    case "other-id":call.Id="different";break;
                    case "game":m.GameId+="x";break;
                    case "load":m.LoadId+="x";break;
                    case "empire":m.EmpireGuid++;break;
                    case "clock":m.CapturedAtUtc=first.Meta.CapturedAtUtc;break;
                    case "same-observation":m.SeatObservationSequence=first.Meta.SeatObservationSequence;break;
                    case "same-frame":m.SandboxFrame=first.Meta.SandboxFrame;break;
                    case "unavailable":first.UnavailableSections.Add("Military");break;
                    case "old-version":first.Meta.BridgeVersion=m.BridgeVersion="0.6.19";break;
                    case "other-effect":o.UpdatedView.Military.OwnArmies[0].GoToDestinationTileIndex=11;break;
                    case "invalid-state":o=o with{Succeeded=true};break;
                }
                Assert(Sim.PendingMoveBrief(call,mode=="no-before"?null:first,o,
                    mode=="wrong-seat"?0:1,mode=="turn"?8:7)==o.Feedback,"Mixed up "+mode);
            }
        });
    }
}
