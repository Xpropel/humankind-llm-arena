using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal static partial class NonLethalTacticalImpact20Tests
{
    // Pure synthetic DTOs. The batch owner can add its unrelated tool and
    // rebuild the request digests independently of these order boundaries.
    internal static (EmpireCompleteHumanView Input,ToolProcessOutcome Result,LlmCallAuditRecord Source,
        LlmStreamCallResult Batch,ToolCallAuditLine Row) WakeStrikeLossFixture(bool progress=true)
    {
        static DateTimeOffset Stamp(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n);
        EmpireCompleteHumanView Frame(bool after)
        {
            var view=BuildTacticalFrame(after,actorDead:after,ack:true);
            var m=view.Meta;m.BridgeVersion="0.6.20";m.EmpireGuid=71;m.IsReady=false;
            m.SeatObservationSequence=after?235:234;m.CapturedAtUtc=Stamp(after?3:2);
            view.UnavailableSections.Clear();
            var battle=view.Military.ActiveBattles.Single();battle.ArenaSize=3;
            battle.ViewerTurn.AutoDeploy=false;
            var actor=battle.Report.Units[0];actor.HealthRatio=after?0f:0.535f;
            actor.BattleUnitState=after?"Dead":"Deployed";actor.UnitsKilled=0;
            battle.Report.Units[1].HealthRatio=after?0.866f:1f;
            foreach(var card in battle.BattleUnits){
                card.State="Deployed";card.BattleSightOnly=false;
                if(card.EmpireIndex==0){card.OwnBattleUnitGuid=88;card.CombatHealthRatio=0.535f;}
                else card.CombatHealthRatio=after?0.866f:1f;
            }
            int n=after && progress?178:179;
            var era=view.EraAndCulture;era.CurrentEraIndex=4;era.EraStarsEarned=9;era.EraStarsRequired=7;
            era.EraStars=[new EraStarDto{DefinitionName="Fame_EraStar_Farmer",Orientation="Farmer",
                 LocalizedName="Agrarian Stars",MaxLevel=3,UnlockedLevel=1,CurrentScore=n,CurrentScoreExact=n,
                 NextThreshold=211,NextThresholdExact=211}];
            return view;
        }
        var input=Frame(false);var output=Frame(true);
        var cmd=BuildCommand(input,false);
        var ticket=BuildTicket(input,cmd,damage:0.134m,edit:x=>{
            x["SelectionFrame"]=330;x["ObservedAtFrame"]=331;x["OwnIsDead"]=true;});
        ticket.PostOrderResponseValue=1;
        var verified=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,input,output);
        Assert(verified.Outcome==OrderOutcomeKind.Applied,"Synthetic stationary loss failed order verification");
        ticket.OutcomeKind=verified.Outcome;ticket.VerificationMessage=verified.Feedback;
        var result=new ToolProcessOutcome(true,"SUCCESS: "+verified.Feedback,[(cmd,ticket)],output);
        var call=new LlmToolCall{Name="battle_command",Id=cmd.ActionId,
            ArgumentsJson="{\"action\":\"attack_unit\",\"battleId\":\"45641\",\"battleUnitId\":\"88\",\"x\":2,\"y\":0}"};
        var batch=new LlmStreamCallResult{Succeeded=true,ToolCalls=[call]};
        const string model="deepseek-v4.1-flash-1214";
        var source=new LlmCallAuditRecord{Succeeded=true,ParseSucceeded=true,WireMatches=true,
            StreamRequested=false,HttpStatusCode=200,FinishReason="tool_calls",CommandCount=1,CallSequence=9,
            Turn=356,EmpireIndex=0,Round=10,SubPhase=2,SubPhaseIndex=2,PhaseKind="WakeUp",ActiveTools=["battle_command"],
            RequestSha256=new string('A',64),ReturnedToolDigests=ProviderToolReceipt.Digests(batch),
            RequestedModel=model,ServedModel=model,TimestampUtc=Stamp(1),
            BudgetCheck=new("EqualBudgetResearch",570000,393216,1000000,250,null,100,null)};
        var row=new ToolCallAuditLine{ToolCallId=cmd.ActionId,ToolName=call.Name,ArgumentsJson=call.ArgumentsJson,
            Succeeded=true,Turn=356,EmpireIndex=0,ProviderCallSequence=9,Round=10,OrderRows=1,VerifiedActions=1,
            TimestampUtc=Stamp(4),ReceiptId="2122232425262728292a2b2c2d2e2f30",
            Observation=PlayerOrderObservation.Capture(0,356,input,result),
            Delivery=ToolDeliveryProof.Capture(result.Feedback,0,356,input,output,call.Name,call.ArgumentsJson,action:call.Id)};
        return (input,result,source,batch,row);
    }

    internal static void RunWakeStrikeLossOnly(Action<string,Action> run)
    {
        static (decimal Before,decimal After)? Read(ToolCallAuditLine row,EmpireCompleteHumanView input,ToolProcessOutcome result)=>
            SimulationOrderToolHandler.StationaryLossRead(row,input,result);
        static void Bind(ToolCallAuditLine row,EmpireCompleteHumanView input,ToolProcessOutcome result)
        {
            row.Observation=PlayerOrderObservation.Capture(0,356,input,result);
            row.Delivery=ToolDeliveryProof.Capture(result.Feedback,0,356,input,result.UpdatedView,
                row.ToolName,row.ArgumentsJson,action:row.ToolCallId);
        }
        static void Reject(string label,Action<ToolCallAuditLine,EmpireCompleteHumanView,ToolProcessOutcome> mutate,
            bool rebound=false)
        {
            var f=WakeStrikeLossFixture();mutate(f.Row,f.Input,f.Result);
            if(rebound)Bind(f.Row,f.Input,f.Result);
            Assert(Read(f.Row,f.Input,f.Result)==null,"Accepted loss "+label);
        }
        static void Forge(string label,Func<string,string> mutate)
        {
            var f=WakeStrikeLossFixture();var ticket=f.Result.AuditedActions.Single().Res;
            string text=mutate(ticket.VerificationMessage);
            Assert(text!=ticket.VerificationMessage,"No change in forged "+label);
            ticket.VerificationMessage=text;
            var result=f.Result with{Feedback="SUCCESS: "+text};
            Bind(f.Row,f.Input,result);
            Assert(Read(f.Row,f.Input,result)==null,"Accepted re-signed "+label);
        }
        static BattleCompleteState Battle(EmpireCompleteHumanView v)=>v.Military.ActiveBattles.Single();
        static BattleReportUnitDto Actor(EmpireCompleteHumanView v)=>Battle(v).Report.Units[0];
        static GameActionResultDto Ticket(ToolProcessOutcome z)=>z.AuditedActions.Single().Res;

        run("R274 stationary loss. Own endpoint, exact signed body and optional concurrent progress",()=>{
            foreach(bool progress in new[]{true,false}){
                var f=WakeStrikeLossFixture(progress);
                var lines=f.Result.Feedback.Split('\n');
                Assert(lines.Length==(progress?3:2) && lines[0].Contains("died in this exchange.") &&
                    lines[1].Contains("HP 53.5% -> 0%.") &&
                    (!progress || lines[2].Contains("179 -> 178/211") && lines[2].Contains("9/7")),"Fixture wording");
                Assert(Read(f.Row,f.Input,f.Result) is {Before:0.535m,After:0m},"Loss endpoints");
                Assert(SimulationOrderToolHandler.StationaryRead(f.Row,f.Input,f.Result)==null &&
                    SimulationOrderToolHandler.WakeMove(f.Row.ReceiptId,f.Row.ToolCallId,9,0,356,f.Input,f.Result)==null,
                    "Died in legacy movement or survivor history");
            }
        });
        run("R274 stationary loss. Reject a different seat, scope, action, or tool receipt",()=>{
            Reject("seat",(r,_,_)=>r.EmpireIndex++);
            Reject("turn",(r,_,_)=>r.Turn++);
            Reject("sequence",(r,_,_)=>r.ProviderCallSequence=0);
            Reject("ticket",(r,_,_)=>r.ReceiptId=Guid.Empty.ToString("N"));
            Reject("call",(r,_,_)=>r.ToolCallId="another");
            Reject("unverified",(r,_,_)=>r.VerifiedActions=0);
            Reject("pending",(r,_,_)=>r.PendingVerification=true);
            Reject("multiple",(r,_,_)=>r.OrderRows=2);
            Reject("gate",(r,_,_)=>r.IsEndTurnGate=true);
            Reject("digest",(r,_,_)=>r.Delivery=r.Delivery! with{BodySha256=new string('0',64)});
            Reject("clock",(r,_,_)=>r.Delivery=r.Delivery! with{InputObservation=2});
            Reject("stamp",(r,b,_)=>r.TimestampUtc=b.Meta.CapturedAtUtc);
            Reject("observation",(r,_,_)=>r.Observation=r.Observation! with{ActionIds=["other"]});
            Reject("excerpt",(r,_,_)=>r.Observation=r.Observation! with{Input=JsonSerializer.SerializeToElement(new{})});
            Reject("phase mix",(r,_,_)=>r.Observation=r.Observation! with{Returned=r.Observation!.Input});
            Reject("load",(_,_,z)=>z.UpdatedView.Meta.LoadId="different",true);
            Reject("empire",(_,_,z)=>z.UpdatedView.Meta.EmpireGuid++,true);
            Reject("observed twice",(_,b,z)=>z.UpdatedView.Meta.SeatObservationSequence=b.Meta.SeatObservationSequence,true);
            Reject("rewound",(_,b,z)=>z.UpdatedView.Meta.CapturedAtUtc=b.Meta.CapturedAtUtc,true);
            Reject("gap",(_,b,_)=>b.UnavailableSections.Add("Map"),true);
            Reject("arguments",(r,_,_)=>r.ArgumentsJson="invalid");
            Reject("axis",(r,_,_)=>r.ArgumentsJson=r.ArgumentsJson.Replace("\"x\":2","\"x\":1"),true);
            Reject("duplicate argument",(r,_,_)=>r.ArgumentsJson=r.ArgumentsJson[..^1]+",\"x\":2}",true);
        });
        run("R274 stationary loss. Require own event, unchanged battle, same unit and explicit death",()=>{
            Reject("native rejected",(_,_,z)=>Ticket(z).PostOrderResponseValue=2);
            Reject("ticket error",(_,_,z)=>Ticket(z).FailureCode="x");
            Reject("timeout",(_,_,z)=>Ticket(z).IsTimeout=true);
            Reject("unconfirmed",(_,_,z)=>Ticket(z).OutcomeKind=OrderOutcomeKind.PendingOrUnverified);
            Reject("ticket id",(_,_,z)=>Ticket(z).ActionId="other");
            Reject("missing event",(_,_,z)=>Ticket(z).ObservedTargetImpact=null!);
            Reject("another event",(_,_,z)=>Ticket(z).ObservedBattleMove=new());
            Reject("actor mismatch",(_,_,z)=>Ticket(z).ObservedTargetImpact.OwnUnitGuid=49);
            Reject("event alive",(_,_,z)=>Ticket(z).ObservedTargetImpact.OwnIsDead=false);
            Reject("unknown",(_,_,z)=>Ticket(z).ObservedTargetImpact.OwnIsDead=null);
            Reject("out of window",(_,_,z)=>Ticket(z).ObservedTargetImpact.ObservedAtFrame=341);
            Reject("earlier selection",(_,_,z)=>Ticket(z).ObservedTargetImpact.SelectionFrame=329);
            Reject("prior counter",(_,_,z)=>Ticket(z).ObservedTargetImpact.PriorAttackCount=3);
            Reject("wrong origin",(_,_,z)=>Ticket(z).ObservedTargetImpact.AttackOrigin=1);
            Reject("wrong order",(_,_,z)=>Ticket(z).ObservedTargetImpact.OrderType="OrderBattleMoveAndAttack");
            Reject("via",(_,_,z)=>Ticket(z).ObservedTargetImpact.Selection.PenultimateTileIndex=1);
            Reject("no damage",(_,_,z)=>Ticket(z).ObservedTargetImpact.PrimaryAttackDamage=0);
            Reject("side",(_,_,z)=>Battle(z.UpdatedView).ViewerTurn.OwnGroupRole="Defender",true);
            Reject("automatic",(_,b,_)=>Battle(b).ViewerTurn.ForceAIControl=true,true);
            Reject("unknown auto",(_,_,z)=>Battle(z.UpdatedView).ViewerTurn.AutoDeploy=null,true);
            Reject("different phase",(_,_,z)=>Battle(z.UpdatedView).BattleState="ContenderRound",true);
            Reject("another turn",(_,_,z)=>Battle(z.UpdatedView).ViewerTurn.CurrentTurn++,true);
            Reject("another round",(_,_,z)=>Battle(z.UpdatedView).CurrentRound++,true);
            Reject("end round",(_,_,z)=>Battle(z.UpdatedView).Report.OwnEndRoundCount++,true);
            Reject("member",(_,_,z)=>Actor(z.UpdatedView).UnitGuid++,true);
            Reject("army",(_,_,z)=>Actor(z.UpdatedView).ArmyGuid++,true);
            Reject("changed definition",(_,_,z)=>Actor(z.UpdatedView).DefinitionName+="X",true);
            Reject("unknown death",(_,_,z)=>Actor(z.UpdatedView).IsDead=false,true);
            Reject("hidden",(_,_,z)=>Actor(z.UpdatedView).IsVisibleToViewer=false,true);
            Reject("missing",(_,_,z)=>Battle(z.UpdatedView).Report.Units.RemoveAt(0),true);
            Reject("wrong state",(_,_,z)=>Actor(z.UpdatedView).BattleUnitState="Deployed",true);
            Reject("reserve",(_,_,z)=>Actor(z.UpdatedView).IsUndeployed=true,true);
            Reject("nonzero",(_,_,z)=>Actor(z.UpdatedView).HealthRatio=0.001f,true);
            Reject("unknown HP",(_,_,z)=>Actor(z.UpdatedView).HealthRatio=null,true);
            Reject("HP rounding",(_,b,_)=>{Actor(b).HealthRatio=0.535001f;Battle(b).BattleUnits[0].CombatHealthRatio=0.535001f;},true);
            Reject("unmoved counter",(_,_,z)=>Actor(z.UpdatedView).ViewerTurn.AttackCount=0,true);
            Reject("extra event",(_,_,z)=>Actor(z.UpdatedView).ViewerTurn.MoveAttackCount=1,true);
        });
        run("R274 stationary loss. No hidden, ambiguous, or stale positions",()=>{
            Reject("origin fog",(_,_,z)=>z.UpdatedView.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged",true);
            Reject("target fog",(_,_,z)=>z.UpdatedView.Map.ExploredHexTiles[2].VisibilityState="Detected",true);
            Reject("closing target gone",(_,_,z)=>Battle(z.UpdatedView).BattleUnits.Clear(),true);
            Reject("closing target hidden",(_,_,z)=>Battle(z.UpdatedView).BattleUnits[0].IsVisibleToViewer=false,true);
            Reject("tactical only",(_,b,_)=>Battle(b).ViewerTurn.BattleSightOnly.Add(0),true);
            Reject("not arena",(_,_,z)=>Battle(z.UpdatedView).ViewerTurn.VisibleArenaTiles.Remove(0),true);
            Reject("duplicate",(_,b,_)=>b.Map.ExploredHexTiles.Add(b.Map.ExploredHexTiles[0]),true);
            Reject("other tile",(_,_,z)=>Actor(z.UpdatedView).TileIndex=1,true);
            Reject("wrong card",(_,b,_)=>Battle(b).BattleUnits[0].OwnBattleUnitGuid=90,true);
            Reject("absent card",(_,b,_)=>Battle(b).BattleUnits.RemoveAt(0),true);
            Reject("other health",(_,b,_)=>Battle(b).BattleUnits[0].CombatHealthRatio=0.5f,true);
            Reject("stale card",(_,b,z)=>Battle(z.UpdatedView).BattleUnits.Add(Battle(b).BattleUnits[0]),true);
            Reject("false isolation",(_,b,z)=>Battle(z.UpdatedView).Report.Units.Add(Actor(b)),true);
            Reject("duplicate battle",(_,b,_)=>b.Military.ActiveBattles.Add(Battle(b)),true);
        });
        run("R274 stationary loss. Require the full recomputed core and suffix, even after re-signing",()=>{
            Forge("unconfirmed",s=>s.Replace("died in this exchange.","may have died."));
            Forge("incorrect damage",s=>s.Replace("0.134","0.131"));
            Forge("late HP",s=>s.Replace("53.5% -> 0%","53.5% -> 1%"));
            Forge("missing HP",s=>string.Join("\n",s.Split('\n').Where((_,i)=>i!=1)));
            Forge("missing progress",s=>s[..s.LastIndexOf('\n')]);
            Forge("foreign progress",s=>s.Replace("179 -> 178","179 -> 176"));
            Forge("leftover",s=>s+"\nextra");
            Forge("duplicated line",s=>s+s[s.LastIndexOf('\n')..]);
            Forge("trailing blank",s=>s+" ");
            Reject("score disagreement",(_,_,z)=>z.UpdatedView.EraAndCulture.EraStars[0].CurrentScore=177);
            Reject("prior mismatch",(_,b,_)=>b.EraAndCulture.EraStars[0].CurrentScoreExact=180);
            Reject("unknown threshold",(_,_,z)=>z.UpdatedView.EraAndCulture.EraStars[0].NextThresholdExact=null);
            Reject("ambiguous objective",(_,b,z)=>{
                b.EraAndCulture.EraStars.Add(b.EraAndCulture.EraStars[0]);
                z.UpdatedView.EraAndCulture.EraStars.Add(z.UpdatedView.EraAndCulture.EraStars[0]);});
            Reject("other orientation",(_,b,z)=>{
                b.EraAndCulture.EraStars[0].DefinitionName="X";
                z.UpdatedView.EraAndCulture.EraStars[0].DefinitionName="X";});
            Reject("changed era",(_,_,z)=>z.UpdatedView.EraAndCulture.CurrentEraIndex++);
            var f=WakeStrikeLossFixture();
            Assert(Read(f.Row,f.Input,f.Result.AppendTurnAlert("extra"))==null &&
                Read(f.Row,f.Input,f.Result.PrependReadAlert("extra"))==null,"Envelope reached a loss read");
        });
    }
}
