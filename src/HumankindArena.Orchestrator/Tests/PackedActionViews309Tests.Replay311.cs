using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchTelemetryRecorder
{
    internal static partial class PackedActionViews309Tests
    {
        private static void RegisterReplay311(Action<string,Action> run)
        {
            foreach(string mode in new[]
            {
                "start missing read","start empty scan","start second stop","start no new stop","start no pause clock",
                "start no evidence","start conflicting stops","start wrong load","start stale observation",
                "start future frame","start no gate","start missing decision","start swapped marker",
                "start ready attempt","start lost authority","start released","start full quota","start changed stamp",
                "mixed complete","mixed second pause","mixed failed tool","mixed failed order",
                "mixed missing tool","mixed wrong id","mixed no decision","mixed wrong actor",
                "mixed wrong battle","mixed stale clock","mixed different round","mixed invalid",
                "mixed cell order","mixed extra argument","mixed ready attempt","mixed exhausted","mixed missing return"
            })
                run("R311 held recovery "+mode,()=>HeldWake311("replay/"+mode));
            run("R311 held recovery marks only an unstarted wake with two absent reads",()=>
            {
                var ex=ArenaMatchRunner.AbsentSeatRead(3,0);
                bool Accept(Exception e,bool wake=true,bool late=false,bool started=false,bool cancel=false) =>
                    ArenaMatchRunner.MissingSeatBeforeCall(e,wake,late,started,new CancellationToken(cancel));
                Check(Accept(ex) && !Accept(ex,false) && !Accept(ex,late:true) && !Accept(ex,started:true) &&
                    !Accept(ex,cancel:true) && !Accept(new Exception(ex.Message)),"A non-wake failure acquired a stamp.");
            });
        }

        private static void Replay311(Sample s,PreparedBranch branch,GameOverviewDto game,
            TurnBarrierStatusDto barrier,string mode)
        {
            bool mixed=mode.StartsWith("mixed ",StringComparison.Ordinal);
            const int turn=3;
            var cfg=s.Config;
            var owner=s.Recorder;
            var profile=cfg.DefaultModelProfile;
            var at=game.CapturedAtUtc;
            var reference=File.ReadAllBytes(s.At(Reference311));
            TrialReplies Read()=>TrialReplies.LoadPaused(s.Dir,branch,game,barrier,cfg,_=>s.At("claim"));
            EmpireCompleteHumanView View(int frame,long obs,DateTimeOffset time)
            {
                var v=Page(frame);
                var m=v.Meta;
                m.Turn=turn;m.EmpireGuid=19;m.NumberOfMajorEmpires=2;m.IsAlive=true;m.IsReady=false;
                m.WorldWidth=10;m.WorldHeight=8;m.WorldWrap=true;m.BridgeVersion=ArenaRelease.Current;
                m.SeatObservationSequence=obs;m.CapturedAtUtc=time;
                m.KnownFameStandings=[new(){EmpireIndex=0,IsSelf=true}];
                v.Map=new(){HexTilesIncluded=true,TotalWorldTiles=80};
                return v;
            }
            LlmCallAuditRecord Call(EmpireCompleteHumanView v,int phase,int round,LlmToolCall tc,bool missing=false)
            {
                var ctx=new ToolSessionContext(turn,0,cfg,null!,null!,owner){CurrentRoundIndex=round};
                var result=new LlmStreamCallResult
                {
                    Succeeded=true,Attempts=1,StreamRequested=false,HttpStatusCode=200,PromptTokens=20,
                    CompletionTokens=8,FinishReason="tool_calls",RequestedModel=profile.Model,
                    ServedModel=profile.Model,ReasoningEffort=profile.ReasoningEffort,MaxOutputTokens=profile.MaxOutputTokens,
                    WireMatches=true,RequestPayloadJson="{}",ToolCalls=[tc],
                    DecisionCandidate=missing?null:DecisionPoint.Capture(ctx,v,v,phase,phase>1)
                };
                if(phase>1 && mode=="mixed missing tool")
                    result.ToolCalls.Add(new(){Id="extra",Name="view_panel",ArgumentsJson="""{"tab":"military"}"""});
                var parsed=new ParsedTurnDecision{ParseSucceeded=true};
                parsed.Commands.Add(new(){ActionId=tc.Id,ActionType=tc.Name});
                int index=EmpireTurnToolSession.ComputeCallIndexWithinTurn(phase,round,4,cfg.PlayerRoundsPerTurn,cfg.TacticalWakeUpRounds);
                var row=owner.RecordLlmCall(turn,phase,index,0,"Fixture","Fixture",1,"","",result,parsed,
                    round:round,subPhaseIndex:phase,phaseKind:phase==1?"Interactive":"WakeUp");
                Check((row.DecisionView==null)==missing,"Synthetic decision capture changed.");
                return row;
            }
            void Recover(TrialReplies previous)
            {
                owner=s.Restore();
                owner.RestoreOpeningCounts(turn,previous.EarlierCalls);
                Check(owner._manifest.Status=="Running" && owner._manifest.SameTurnWake==null &&
                    File.ReadAllBytes(s.At(Reference311)).SequenceEqual(reference),"The original handoff changed.");
            }
            if(mixed)
            {
                owner.RecordLlmCall(turn,1,1,0,"Fixture","Fixture",1,"","",new LlmStreamCallResult
                {
                    Attempts=1,StreamRequested=false,HttpStatusCode=503,FinalTransportStage="HttpStatus",
                    RequestedModel=profile.Model,ReasoningEffort=profile.ReasoningEffort,MaxOutputTokens=profile.MaxOutputTokens
                },new ParsedTurnDecision(),round:1,subPhaseIndex:1,phaseKind:"Interactive");
                owner.FinalizeRun("PausedProviderOutage","fixture");
                var first=Read();
                Check(first.Interrupted[0].Spent==1 && first.Waves==0,"The initial empty failure was not checked.");
                Recover(first);
            }
            var opening=View(11,2,at);
            var end=new LlmToolCall{Id="vote",Name="end_turn",ArgumentsJson="""{"summary":"Held."}"""};
            var vote=Call(opening,1,mixed?2:1,end,mode=="start missing decision");
            owner.RecordToolCall(new()
            {
                Turn=turn,Round=vote.Round,EmpireIndex=0,ToolName=end.Name,ToolCallId=end.Id,
                ProviderCallSequence=mode=="mixed failed tool"?1:vote.CallSequence,
                Succeeded=true,IsEndTurnGate=true,ArgumentsJson=end.ArgumentsJson,TimestampUtc=vote.TimestampUtc,
                Delivery=ToolDeliveryProof.Capture("Decision recorded",0,turn,opening,opening),
                GateDecision=mode=="start no gate"?null:new(1,"Interactive",true,0,[])
            });
            ArenaMatchRunner.EndTurnDecision.Save(s.Dir,opening.Meta,new()
            {
                EmpireIndex=0,CalledEndTurnCleanly=true,EndTurnCallId=mode=="start swapped marker"?"other":end.Id
            });
            if(mode is "start ready attempt" or "mixed ready attempt")
                _=ArenaMatchRunner.EndTurnDecision.Read(s.Dir,game,0)!.Claim(s.Dir);
            int scan=0;
            if(mixed)
            {
                var start=View(13,4,at.AddSeconds(1));
                var finish=View(14,5,at.AddSeconds(2));
                var tc=new LlmToolCall{Id="act",Name="battle_command",ArgumentsJson=mode=="mixed extra argument"
                    ? """{"battleId":"7","action":"end_round","x":2}"""
                    : """{"battleId":"7","action":"end_round"}"""};
                var reply=Call(start,2,1,tc,mode=="mixed no decision");
                // Separate two completed calls on machines with coarse UTC ticks.
                // The synthetic strategic clock is strictly after its decision page.
                if(reply.TimestampUtc<=vote.TimestampUtc)
                {
                    foreach(string journal in new[]{"llm_calls.jsonl","tool_calls.jsonl"})
                    {
                        var lines=File.ReadAllLines(s.At(journal));
                        int i=journal=="llm_calls.jsonl"?1:0;
                        var row=JsonNode.Parse(lines[i])!.AsObject();
                        row["TimestampUtc"]=reply.TimestampUtc.AddTicks(-1);
                        lines[i]=row.ToJsonString();
                        File.WriteAllLines(s.At(journal),lines);
                    }
                }
                var input=JsonSerializer.SerializeToElement(new
                {
                    UnavailableSections=Array.Empty<string>(),
                    Selections=new[]{new{OwnBattle=new
                    {
                        BattleGuid=7,EmpireIndex=mode=="mixed wrong actor"?1:0,CurrentTurn=2,CurrentRound=1,
                        BattleState="ContenderRound",OwnContenderVerified=true,OwnActing=true,PlayerControlEnabled=true,
                        RequireManualBattles=true,ForceAIControl=false,IsFinished=false
                    }}}
                });
                var order=new GameActionCommandDto
                {
                    ActionId=mode=="mixed wrong id"?"alternate":tc.Id,ActionType="battle_tactical",
                    Parameters=TacticalRules.Bind(new BattleCellRequest
                    {
                        BattleGuid=mode=="mixed wrong battle"?8UL:7UL,BattleTurn=2,
                        Round=mode=="mixed different round"?2:1,Phase="ContenderRound"
                    },TacticalRules.EndRound)
                };
                var ticket=new GameActionResultDto
                {
                    ActionType=order.ActionType,ActionId=order.ActionId,Succeeded=true,
                    OrderType=mode=="mixed cell order"?"OrderBattleMove":"OrderBattleEndRound",
                    OrderResponse=mode=="mixed invalid"?"Invalid":"Valid",PostOrderResponse="Valid",
                    PostOrderResponseValue=1,OutcomeKind=OrderOutcomeKind.Applied
                };
                owner.RecordActionView(turn,0,tc.Name,order.ActionType,"pre_action",start,order.ActionId);
                owner.RecordActionView(turn,0,tc.Name,order.ActionType,"post_settle",finish,order.ActionId);
                var delivery=ToolDeliveryProof.Capture("Round recorded",0,turn,start,finish)!;
                if(mode=="mixed stale clock")delivery=delivery with{ReturnedObservation=3};
                owner.CommitTool(new()
                {
                    Turn=turn,Round=1,EmpireIndex=0,ToolName=tc.Name,ToolCallId=tc.Id,ArgumentsJson=tc.ArgumentsJson,
                    ProviderCallSequence=reply.CallSequence,Succeeded=true,VerifiedActions=1,Delivery=delivery,
                    Observation=new(0,turn,game.GameId,game.LoadId,13,14,[order.ActionId],input,
                        mode=="mixed missing return"?null:input)
                },[(order,ticket)],2,"WakeUp");
                if(mode=="mixed failed order")
                    owner.RecordActionExecution(turn,1,0,new(){Commands=[order]},new(){Results=[ticket]},1,1,"Interactive");
                owner.KeepWakeScan(turn,++scan,[(0,ArenaMatchRunner.WakeUpWaveKind.Tactical,1)]);
            }
            if(mode=="start empty scan")owner.KeepWakeScan(turn,++scan,[]);
            if(mode is "start full quota" or "mixed exhausted")
                while(scan<ArenaMatchRunner.ReplyAllowance(cfg))owner.KeepWakeScan(turn,++scan,[]);
            if(!mixed && mode!="start no evidence")
            {
                var m=View(mode=="start future frame"?30:14,mode=="start stale observation"?2:5,DateTimeOffset.UtcNow).Meta;
                if(mode=="start wrong load")m.LoadId="another";
                owner.NoteUnstartedWake(m);
                if(mode=="start conflicting stops")owner.NoteUnstartedWake(m);
            }
            owner.FinalizeRun("PausedForPlayerInput","fixture");
            game.SandboxFrame=17;
            game.CapturedAtUtc=DateTimeOffset.UtcNow;
            barrier.SandboxFrame=18;
            if(mode=="start lost authority")barrier.ManualBattleWait!.Enabled=false;
            if(mode=="start released")barrier.Empires[0].HasSubmittedEndTurnForCurrentTurn=true;
            if(mode=="start no pause clock")
            {
                var header=s.Header();
                Check(header.Remove("EndedAtUtc"),"The fixture did not write a pause clock.");
                File.WriteAllText(s.At(Manifest),header.ToJsonString());
            }
            if(mode=="start changed stamp")
            {
                var header=s.Header();
                header["SameTurnWake"]!["BeforeFirst"]!["Observation"]=6;
                File.WriteAllText(s.At(Manifest),header.ToJsonString());
            }
            if(mode is "start second stop" or "start no new stop" or "mixed second pause")
            {
                Recover(Read());
                if(mode=="start second stop")owner.NoteUnstartedWake(View(16,6,DateTimeOffset.UtcNow).Meta);
                if(mode=="mixed second pause")owner.KeepWakeScan(turn,++scan,[]);
                owner.FinalizeRun("PausedForPlayerInput","fixture");
                game.CapturedAtUtc=DateTimeOffset.UtcNow;
            }
            byte[] before=File.ReadAllBytes(s.At(Manifest));
            if(mode is "start missing read" or "start empty scan" or "start second stop" or
                "mixed complete" or "mixed second pause")
            {
                var held=Read();
                Check(held.SchedulerWave==scan && held.Waves==(mixed?1:0) && held.TacticalWaves==(mixed?1:0) &&
                    held.RegularWaves==0 && held.SeatRegularWaves.Count==0 && held.Pending.Length==0 &&
                    held.Interrupted.Count==0 && !held.OfficialContinuation && held.EarlierCalls.Count==(mixed?3:1) &&
                    held.Input==(mixed?40:20),"A held turn renewed a budget or reopened an earlier decision.");
            }
            else Refuse<InvalidDataException>(()=>Read());
            Check(before.SequenceEqual(File.ReadAllBytes(s.At(Manifest))) &&
                reference.SequenceEqual(File.ReadAllBytes(s.At(Reference311))) && !File.Exists(s.At(ChangesName)),
                "Checking a held turn rewrote the recording or changed route.");
        }
    }
}
