using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;
using TacticRequest=HumankindArena.Orchestrator.ExpiredPanelReads.TacticalRequest;

namespace HumankindArena.Orchestrator;

internal static partial class NonLethalTacticalImpact20Tests
{
    // Reuse the in-memory report builders only. No transport or files.
    private sealed class TacticCase
    {
        internal const string TacticId="22000000000000000000000000000002", RoundId="11000000000000000000000000000001";
        internal const string Start="Live controls";
        internal const string RoundTail="\n[Earlier battle result T356 E0 F330] battleId=777 end_round confirmed for battleTurn=0 round=1. Observed phase=ContenderRound battleTurn=0 round=1. Historical only. Check the current controls before acting.\n";
        internal const string Attack="\n[Earlier own tactic T356 E0 F340] Battle 45641 recorded your attack_unit with battleUnitId=88 in battleTurn=0 round=1. Historical only. Check current controls.\n";
        internal static readonly string Move=Attack.Replace("attack_unit","move_unit",StringComparison.Ordinal);
        internal readonly ExpiredPanelReads History=new();
        internal readonly LlmEndpointProfile Profile=new(){ProviderName="XS",Model="deepseek-v4.1-flash-1214",
            MaxOutputTokens=393216,ReasoningEffort="max",RequireServedModelMatch=true,Stream=false,ParallelToolCalls=true};
        internal readonly DynamicToolPaletteSnapshot Menu=new(){ActiveToolNames=["battle_command"],
            OpenAiTools=[new{type="function",function=new{name="battle_command"}}]};
        internal readonly EmpireTurnToolSession.SessionBudgetResolution Policy=
            new(PromptBudgetPolicy.HighCapacity1M70,393216,570000,"EqualBudgetResearch");
        internal readonly EmpireCompleteHumanView Current;
        internal readonly LlmStreamCallResult Batch;
        internal readonly LlmCallAuditRecord Call;
        internal readonly ToolCallAuditLine[] Rows;
        internal readonly EmpireCompleteHumanView[] Inputs;
        internal readonly ToolProcessOutcome[] Results;
        internal readonly TacticRequest Producer;
        internal readonly bool Pair;
        internal string? Companion;
        internal string Text;
        internal List<LlmChatMessage> Messages=[];
        internal GameActionResultDto Ticket=>Results[^1].AuditedActions.Single().Res;
        internal BattleCompleteState Initial=>Inputs[^1].Military.ActiveBattles[0];
        internal BattleCompleteState Final=>Results[^1].UpdatedView.Military.ActiveBattles[0];
        internal static DateTimeOffset At(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n);
        internal static DecisionViewStamp Stamp(int frame)=>new(1,356,0,frame,frame+10,At(frame));

        private static EmpireCompleteHumanView Page(int frame,bool move,bool defender)
        {
            bool post=frame==340;
            var v=BuildTacticalFrame(post,moving:move,ack:post);
            var m=v.Meta;
            m.EmpireGuid=92;
            m.BridgeVersion="0.6.20";
            m.IsReady=true;
            m.SandboxFrame=frame;
            m.SeatObservationSequence=frame+10;
            m.CapturedAtUtc=At(frame);
            var b=v.Military.ActiveBattles.Single();
            b.ArenaSize=3;
            if(defender)
            {
                b.AttackerEmpireIndex=b.Report.AttackerEmpireIndex=1;
                b.DefenderEmpireIndex=b.Report.DefenderEmpireIndex=0;
                b.ViewerTurn.ViewerRole=b.ViewerTurn.OwnGroupRole="Defender";
            }
            if(move)b.Report.Units[0].ViewerTurn.MoveAttackCount=0;
            b.BattleUnits[0].OwnBattleUnitGuid=88;
            if(frame>340)b.CurrentRound=b.Report.RoundCount=2;
            return v;
        }

        internal static BattleCompleteState Another(bool after)
        {
            var b=BuildTacticalFrame(false).Military.ActiveBattles.Single();
            b.BattleGuid=777;
            b.ArenaSize=1;
            b.Report.Units.Clear();
            b.BattleUnits.Clear();
            b.ViewerTurn.VisibleArenaTiles=[3];
            if(after){b.EmpirePlayingIndex=1;b.Report.OwnEndRoundCount=1;}
            return b;
        }

        static List<LlmChatMessage> Chat(string user)=>[new(){Role="system",Content="Synthetic."},new(){Role="user",Content=user}];
        internal string Serialize(List<LlmChatMessage> messages)=>
            OpenAiStreamingClient.BuildChatCompletionsPayloadJson(Profile,messages,false,Menu.OpenAiTools,"auto",true);

        internal TacticCase(bool pair=false,bool move=false,bool defender=false)
        {
            Pair=pair;
            Text=Start+(pair?RoundTail:"");
            Companion=pair?RoundId:null;
            Current=Page(350,move,defender);
            var pre=Page(330,move,defender);
            var post=Page(340,move,defender);
            var first=Page(320,move,defender);
            if(pair)
            {
                first.Military.ActiveBattles.Add(Another(false));
                pre.Military.ActiveBattles.Add(Another(true));
                post.Military.ActiveBattles.Add(Another(true));
            }
            Inputs=pair?[first,pre]:[pre];
            Rows=new ToolCallAuditLine[Inputs.Length];
            Results=new ToolProcessOutcome[Inputs.Length];
            var tactic=new LlmToolCall{Id="own-action",Name="battle_command",ArgumentsJson=move
                ? """{"action":"move_unit","battleId":"45641","battleUnitId":"88","x":1,"y":0}"""
                : """{"action":"attack_unit","battleId":"45641","battleUnitId":"88","x":2,"y":0}"""};
            var end=new LlmToolCall{Id="separate-round",Name="battle_command",
                ArgumentsJson="""{"action":"end_round","battleId":"777"}"""};
            string payload=Serialize(Chat("Previous decision"));
            var budget=RequestBudgetCheck.Measure(Policy,1000000,Profile,payload);
            Batch=new(){Succeeded=true,HttpStatusCode=200,WireMatches=true,Attempts=1,StreamRequested=false,
                RequestedModel=Profile.Model,ServedModel=Profile.Model,ReasoningEffort=Profile.ReasoningEffort,
                MaxOutputTokens=Profile.MaxOutputTokens,ParallelToolCallsWireSent=true,BudgetCheck=budget,
                RequestPayloadJson=payload,ToolCalls=pair?[end,tactic]:[tactic],FinishReason="tool_calls"};
            Call=new(){Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,Attempts=1,StreamRequested=false,
                WireMatches=true,Turn=356,EmpireIndex=0,SubPhase=3,SubPhaseIndex=3,Round=4,PhaseKind="WakeUp",
                ActiveToolCount=1,ActiveTools=["battle_command"],CallSequence=12,CommandCount=Inputs.Length,
                RequestSha256=MarchReading.Digest(payload),ReturnedToolDigests=ProviderToolReceipt.Digests(Batch),
                RequestedModel=Profile.Model,ServedModel=Profile.Model,TimestampUtc=At(315),DecisionView=Stamp(310),
                BudgetCheck=budget,FinishReason="tool_calls"};
            var tracker=EmpireTurnToolSession.BattleCommandBatchTracker.Create(Batch.ToolCalls);
            for(int k=0;k<Inputs.Length;k++)
            {
                var input=Inputs[k];
                var tool=Batch.ToolCalls[k];
                bool ending=tool==end;
                var output=ending?pre:post;
                string op=ending?TacticalRules.EndRound:move?TacticalRules.Move:TacticalRules.Attack;
                var q=TacticalRules.Select(input,ending?777UL:45641UL,ending?0UL:88UL,ending?-1:move?1:2,op)!;
                var cmd=new GameActionCommandDto{ActionId=tool.Id,ActionType="battle_tactical",Parameters=TacticalGuard.Bind(q,op)};
                var ticket=ending || move ? new GameActionResultDto{ActionId=tool.Id,ActionType=cmd.ActionType,
                    OrderType=ending?"OrderBattleEndRound":"OrderBattleMove",OrderResponse="Valid",PostOrderResponse="Valid",
                    Succeeded=true} : BuildTicket(input,cmd,edit:x=>x["OwnIsDead"]=false);
                ticket.PostOrderResponseValue=1;
                if(ending)ticket.ObservedEndRound=q;
                else if(move)ticket.ObservedBattleMove=new(){OrderType=ticket.OrderType,ActionId=cmd.ActionId,
                    Selection=q,OwnUnitGuid=44,DestinationTile=1,SelectionFrame=331,ObservedAtFrame=336};
                var verified=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,input,output);
                Assert(verified.Outcome==OrderOutcomeKind.Applied,"Fixture did not verify "+op);
                ticket.OutcomeKind=verified.Outcome;
                ticket.VerificationMessage=verified.Feedback;
                var result=tracker.RecordOutcome(tool,new(true,"SUCCESS: "+verified.Feedback,[(cmd,ticket)],output),output);
                Results[k]=result;
                Rows[k]=new(){Succeeded=true,ToolCallId=tool.Id,ToolName=tool.Name,ArgumentsJson=tool.ArgumentsJson,
                    ProviderCallSequence=12,VerifiedActions=1,OrderRows=1,Turn=356,EmpireIndex=0,Round=4,
                    ReceiptId=ending?RoundId:TacticId,TimestampUtc=At(ending?331:342),
                    Delivery=ToolDeliveryProof.Capture(result.Feedback,0,356,input,output,tool.Name,tool.ArgumentsJson,action:tool.Id),
                    Observation=PlayerOrderObservation.Capture(0,356,input,result)};
            }
            Producer=Open(3,4,first);
        }

        internal TacticRequest Open(int phase,int round,EmpireCompleteHumanView? page=null,int seat=0)
        {
            var view=page??Current;
            var token=new TacticRequest(History,seat,view.Meta.Turn,phase,round);
            History.NewRequest(token,false,Start,Chat(Start),view,view.Meta.Turn,seat,Profile,Policy,1000000,
                Menu.OpenAiTools,Start.Length);
            return token;
        }

        internal void Commit(bool close=true,bool repeat=false)
        {
            var committed=new Dictionary<string,string>();
            for(int k=0;k<Inputs.Length;k++)
            {
                committed[Rows[k].ToolCallId]=Results[k].Feedback;
                Producer.Observe(Profile,Call,Batch,Rows[k],Inputs[k],Results[k],committed);
            }
            if(repeat)Producer.Observe(Profile,Call,Batch,Rows[^1],Inputs[^1],Results[^1],committed);
            if(close)History.CloseStrike(0,Producer);
        }

        internal TacticRequest? Offer(int phase=5,int round=1,int limit=570000,int chars=420000,
            LlmEndpointProfile? profile=null,int? offset=null)
        {
            var next=Open(phase,round);
            Messages=Chat(Text);
            string prior=Text;
            var result=next.Offer(Current,profile??Profile,Policy with{EffectiveInputBudgetTokens=limit,
                Policy=Policy.Policy with{TargetUserPromptChars=chars}},1000000,Menu,Messages,Companion,
                offset??Start.Length,ref Text);
            Assert(Messages.Count==2 && Messages[0].Content=="Synthetic." && Messages[1].Content==Text &&
                (result!=null || Text==prior),"Unexpected change to the original prompt");
            return result;
        }

        internal LlmCallAuditRecord Receiver() => new()
        {
            Turn=356,EmpireIndex=0,SubPhase=5,SubPhaseIndex=5,PhaseKind="WakeUp",Round=1,CallSequence=14,
            TimestampUtc=At(360),RequestSha256=MarchReading.Digest(Serialize(Messages)),DecisionView=Stamp(350),
            PreviousRoundReceiptId=Companion,StreamRequested=false,Attempts=1,HttpStatusCode=200,
            RequestedModel=Profile.Model,ServedModel=Profile.Model,Succeeded=true,ParseSucceeded=true,
            WireMatches=true,ActiveTools=["battle_command"],ActiveToolCount=1,
            BudgetCheck=RequestBudgetCheck.Measure(Policy,1000000,Profile,Serialize(Messages))
        };
    }

    internal static void RunWakeTactic313(Action<string,Action> run)
    {
        const string tag="R313WakeTactic ";
        foreach(string kind in new[]{"attack","move","pair"})
            run(tag+kind+" carries one exact historical line across skipped waves",()=>{
                var f=new TacticCase(pair:kind=="pair",move:kind=="move",defender:kind!="attack");
                var levels=new SignedLevelHistory();
                var rounds=new RoundExitHistory();
                var sent=new WakeToolReceipts(levels,rounds,0,356);
                for(int i=0;i<f.Rows.Length;i++)
                    sent.Observe("battle_command",f.Rows[i].ReceiptId,f.Inputs[i],f.Results[i],true,f.Rows[i].ToolCallId,12);
                sent.KeepUndelivered(true);
                var next=new WakeToolReceipts(levels,rounds,0,356);
                Assert(next.Append(TacticCase.Start,f.Current)==f.Text && next.BattleId==f.Companion,
                    "Existing round receipt or unrelated action changed.");
                var original=f.Rows.Select(x=>x.Delivery).ToArray();
                f.Commit();
                f.Open(4,1,seat:1);
                var proof=f.Offer();
                Assert(proof!=null && f.Text==TacticCase.Start+(kind=="move"?TacticCase.Move:TacticCase.Attack)+
                    (f.Pair?TacticCase.RoundTail:"") && !f.Text.Contains("own-action",StringComparison.Ordinal) &&
                    !f.Text.Contains(TacticCase.TacticId,StringComparison.Ordinal) &&
                    f.Rows.Select(x=>x.Delivery).SequenceEqual(original),"Unexpected historical body");
                var row=f.Receiver();
                row.PreviousTacticalReceiptId=proof!.Finish(f.History,row);
                Assert(row.PreviousTacticalReceiptId==TacticCase.TacticId && row.PreviousRoundReceiptId==f.Companion &&
                    proof.Finish(f.History,row)==null,"Receipt claimed twice or attributed to the other order");
                next.Delivered();
                f.Open(6,1);
                Assert(rounds.For(f.Current,0,356)==null && f.Offer(7)==null,"Repeated history");
            });

        run(tag+"fully bound earlier action supplies no current facts after the battle leaves the list",()=>{
            var f=new TacticCase(move:true,defender:true);
            f.Commit();
            f.Current.Military.ActiveBattles=[TacticCase.Another(false)];
            Assert(f.Offer()!=null && f.Text==TacticCase.Start+TacticCase.Move,
                "A new battle was confused with the source of the earlier move");
        });

        run(tag+"a different fight cannot supply missing control or identify a missing actor",()=>{
            foreach(var edit in new Action<BattleCompleteState>[]{
                b=>b.ViewerTurn.OwnContenderVerified=null,b=>b.Report.Available=false,b=>b.IsFinished=true,
                b=>b.EmpirePlayingIndex=1,b=>b.BattleUnits.Add(new(){OwnBattleUnitGuid=88}),
                b=>b.Report.Units.Add(new(){UnitGuid=44})})
            {
                var f=new TacticCase(move:true);
                f.Commit();
                var other=TacticCase.Another(false);
                edit(other);
                f.Current.Military.ActiveBattles=[other];
                Assert(f.Offer()==null,"Conflicting current battle information was accepted");
            }
        });

        static void Reject(Action<TacticCase> edit,bool pair=false,bool move=false)
        {
            var f=new TacticCase(pair,move);
            edit(f);
            f.Commit();
            Assert(f.Offer()==null,"Unbound historical notice: "+edit.Method.Name);
        }
        run(tag+"requires unique matching order, clocks, native stamp and report",()=>{
            foreach(var edit in new Action<TacticCase>[]{
                f=>f.Rows[0].VerifiedActions=0,f=>f.Rows[0].PendingVerification=true,f=>f.Rows[0].ReceiptId=null,
                f=>f.Rows[0].Delivery=f.Rows[0].Delivery! with{BodyChars=9},f=>f.Rows[0].Observation=null,
                f=>f.Rows[0].Observation!.ActionIds[0]="other",f=>f.Rows[0].ToolCallId="wrong-id",
                f=>f.Rows[0].ArgumentsJson="{}",f=>f.Rows[0].TimestampUtc=TacticCase.At(337),
                f=>f.Call.Round++,f=>f.Call.SubPhaseIndex++,f=>f.Call.WireMatches=false,
                f=>f.Call.ReturnedToolDigests![0]=new string('9',64),f=>f.Call.DecisionView=null,
                f=>f.Call.RequestSha256=null,f=>f.Call.TimestampUtc=TacticCase.At(331),
                f=>f.Results[0].UpdatedView.Meta.LoadId="other",f=>f.Results[0].UpdatedView.Meta.EmpireGuid++,
                f=>f.Results[0].UpdatedView.Meta.SeatObservationSequence=f.Inputs[0].Meta.SeatObservationSequence,
                f=>f.Results[0].UpdatedView.UnavailableSections.Add("Domain9.Military"),
                f=>f.Ticket.IsTimeout=true,f=>f.Ticket.PostOrderResponseValue=null,
                f=>f.Ticket.OutcomeKind=OrderOutcomeKind.PendingOrUnverified,
                f=>f.Ticket.ObservedTargetImpact=null,f=>f.Ticket.ObservedTargetImpact.OwnIsDead=null,
                f=>f.Ticket.ObservedTargetImpact.ObservedAtFrame=341,f=>f.Ticket.ObservedTargetImpact.OwnUnitGuid++,
                f=>f.Ticket.ObservedTargetImpact.Selection.To=1,f=>f.Ticket.VerificationMessage+="!",
                f=>f.Final.Report.Units[0].ViewerTurn.AttackCount=2,f=>f.Initial.Report.Units[1].IsVisibleToViewer=false,
                f=>f.Final.Report.Units[0].IsDead=true,f=>f.Final.Report.Units[0].ArmyGuid++,
                f=>f.Final.BattleUnits[0].OwnBattleUnitGuid=99,f=>f.Initial.BattleUnits[0].EmpireIndex=1,
                f=>f.Final.Report.Units.Add(f.Final.Report.Units[0]),f=>f.Final.CurrentRound++,
                f=>f.Final.ViewerTurn.OwnGroupRole="Defender",f=>f.Final.ViewerTurn.ForceAIControl=true,
                f=>f.Initial.ViewerTurn.OwnContenderVerified=null,f=>f.Final.Report.Available=false,
                f=>f.Final.Report.OwnEndRoundCount++,f=>f.Final.ViewerTurn.RequireManualBattles=false,
                f=>f.Final.BattleState=f.Final.ViewerTurn.BattleState=f.Final.Report.SimulationBattleState="ContenderRound"})
                Reject(edit);
            Reject(f=>f.Ticket.ObservedBattleMove.DestinationTile=0,move:true);
            Reject(f=>f.Ticket.ObservedBattleMove=null,move:true);
            Reject(f=>f.Final.Report.Units[0].TileIndex=0,move:true);
        });

        run(tag+"batch binds the exact leading round, the second attack and each full signed suffix",()=>{
            foreach(var edit in new Action<TacticCase>[]{
                f=>f.Rows[0].ReceiptId=TacticCase.TacticId,f=>f.Rows[0].ProviderCallSequence=11,
                f=>f.Results[0].AuditedActions[0].Res.ObservedEndRound=null,f=>f.Rows[0].OrderRows=2,
                f=>f.Rows[0].Delivery=f.Rows[1].Delivery,f=>f.Rows[0].TimestampUtc=TacticCase.At(341),
                f=>f.Rows[1].ToolCallId=f.Rows[0].ToolCallId,f=>f.Batch.ToolCalls.Reverse(),
                f=>f.Inputs[1]=JsonSerializer.Deserialize<EmpireCompleteHumanView>(JsonSerializer.Serialize(f.Inputs[1]))!,
                f=>f.Companion=null,f=>f.Text+="\n",f=>f.Text=f.Text.Replace("777","888",StringComparison.Ordinal)})
                Reject(edit,pair:true);
            foreach(int k in new[]{0,1})
                Reject(f=>{
                    var x=f.Results[k];
                    string changed=x.Feedback.Replace("Executed","Unverified",StringComparison.Ordinal);
                    f.Results[k]=x with{Feedback=changed};
                    f.Rows[k].Delivery=ToolDeliveryProof.Capture(changed,0,356,f.Inputs[k],x.UpdatedView);
                },pair:true);
            Reject(_=>{},pair:true,move:true);
        });

        run(tag+"matching hashes cannot turn a forged action or an extra notice into a receipt",()=>{
            foreach(var swap in new[]{
                """{"action":"attack_unit","battleId":"45641","battleUnitId":"88","x":1,"y":0}""",
                """{"action":"attack_unit","battleId":"45641","battleUnitId":"88","x":2,"y":"0"}""",
                """{"action":"attack_unit","battleId":"45641","battleUnitId":"88","x":2,"y":0,"x":2}""",
                """{"action":"move_unit","battleId":"45641","battleUnitId":"88","x":2,"y":0}"""})
                Reject(f=>{
                    f.Batch.ToolCalls[0].ArgumentsJson=f.Rows[0].ArgumentsJson=swap;
                    f.Call.ReturnedToolDigests=ProviderToolReceipt.Digests(f.Batch);
                });
            Reject(f=>{
                var ticket=f.Ticket;
                ticket.VerificationMessage+="\nAdditional notice";
                string text="SUCCESS: "+ticket.VerificationMessage;
                f.Results[0]=f.Results[0] with{Feedback=text};
                f.Rows[0].Delivery=ToolDeliveryProof.Capture(text,0,356,f.Inputs[0],f.Results[0].UpdatedView);
            });
        });

        run(tag+"recipient requires the same participant, seat, game, load, scope and current battle menu",()=>{
            foreach(var edit in new Action<TacticCase>[]{
                f=>f.Current.Meta.EmpireIndex++,f=>f.Current.Meta.Turn++,f=>f.Current.Meta.EmpireGuid++,
                f=>f.Current.Meta.GameId="other",f=>f.Current.Meta.LoadId="other",f=>f.Current.Meta.WorldWidth++,
                f=>f.Current.Meta.SandboxFrame=340,f=>f.Current.Meta.SeatObservationSequence=350,
                f=>f.Current.Meta.CapturedAtUtc=TacticCase.At(342),f=>f.Current.Meta.IsAlive=false,
                f=>f.Current.Map.HexTilesIncluded=false,f=>f.Current.Map.ExploredTileCount++,
                f=>f.Current.UnavailableSections.Add("Domain9.Military"),
                f=>f.Current.Military.ActiveBattles.Clear(),f=>f.Current.Military.ActiveBattles.Add(f.Current.Military.ActiveBattles[0]),
                f=>f.Current.Military.ActiveBattles[0].ViewerTurn.ViewerRole="Defender",
                f=>f.Current.Military.ActiveBattles[0].Report.Units[0].IsVisibleToViewer=false,
                f=>f.Current.Military.ActiveBattles[0].Report.Units[0].UnitGuid++,
                f=>f.Current.Military.ActiveBattles[0].BattleGuid=999,
                f=>f.Menu.ActiveToolNames.Clear(),f=>f.Menu.OpenAiTools.Clear(),
                f=>f.Text="[Earlier own tactic T",f=>f.Text+="\n[Earlier queue result]",f=>f.Companion=TacticCase.RoundId})
                Reject(edit);
        });

        run(tag+"one eligible request only, without budget pressure or deferred delivery",()=>{
            foreach(var fail in new Func<TacticCase,TacticRequest?>[]{
                f=>f.Offer(3),f=>f.Offer(round:2),f=>f.Offer(limit:1),f=>f.Offer(chars:20),
                f=>f.Offer(profile:new TacticCase().Profile),f=>f.Offer(offset:0)})
            {
                var f=new TacticCase();
                f.Commit();
                Assert(fail(f)==null && f.Offer(6)==null,"An ineligible wake retained an offer");
            }
            var repeated=new TacticCase();
            repeated.Commit(repeat:true);
            Assert(repeated.Offer()==null,"A duplicated slot yielded a reminder");
            var late=new TacticCase();
            late.Commit(close:false);
            late.Open(4,1);
            late.History.CloseStrike(0,late.Producer);
            Assert(late.Offer()==null,"A late close overrode the latest request");
            var ordinary=new TacticCase();
            ordinary.Commit();
            ordinary.History.NewRequest(new object(),false,"unrelated",[],ordinary.Current,356,0,
                ordinary.Profile,ordinary.Policy,1000000,ordinary.Menu.OpenAiTools,9);
            Assert(ordinary.Offer()==null,"An intervening request retained the earlier notice");
            var quoted=new TacticCase();
            quoted.Commit();
            quoted.Text+=TacticCase.Attack;
            Assert(quoted.Offer(offset:quoted.Text.Length)==null,"A pre-existing marker was repeated");
        });

        run(tag+"the ledger reference requires the actual first successful request and unchanged tail",()=>{
            foreach(var edit in new Action<LlmCallAuditRecord>[]{
                r=>r.PreviousRoundReceiptId=null,r=>r.PreviousQueueReceiptId=TacticCase.RoundId,
                r=>r.PreviousAgreementReceiptIds=[TacticCase.RoundId],r=>r.RequestSha256=new string('A',64),
                r=>r.DecisionView=null,r=>r.DecisionView=TacticCase.Stamp(351),r=>r.EmpireIndex=2,r=>r.Turn++,
                r=>r.Round=2,r=>r.SubPhase++,r=>r.SubPhaseIndex++,r=>r.PhaseKind="Interactive",
                r=>r.CallSequence=11,r=>r.WireMatches=false,r=>r.ParseSucceeded=false,r=>r.Succeeded=false,
                r=>r.ServedModel="other",r=>r.Attempts=2,r=>r.OutputCapExceeded=true})
            {
                var f=new TacticCase(pair:true);
                f.Commit();
                var proof=f.Offer();
                var row=f.Receiver();
                edit(row);
                Assert(proof!=null && proof.Finish(f.History,row)==null,"An altered receiver claimed the source");
            }
            var stale=new TacticCase();
            stale.Commit();
            var old=stale.Offer();
            stale.Open(6,1);
            Assert(old!=null && old.Finish(stale.History,stale.Receiver())==null,"Replaced token remained live");
            Assert(!JsonSerializer.Serialize(new LlmCallAuditRecord()).Contains("PreviousTacticalReceiptId",StringComparison.Ordinal),
                "An absent reference changed an older ledger");
        });
    }
}
