using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed class ReadyStub : HttpMessageHandler
    {
        internal int Sends;
        internal bool Ready;
        internal string Ticket="Timeout";
        internal bool BrokenBarrier;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage msg, CancellationToken ct)
        {
            static HttpResponseMessage Reply(object value) => new() {Content=new StringContent(JsonSerializer.Serialize(value))};
            if (msg.RequestUri!.AbsolutePath == "/api/v1/turn-barrier/status")
                return Reply(new TurnBarrierStatusDto
                {
                    Turn=BrokenBarrier ? 4 : 5, BarrierEnabled=true,
                    Config=new(){HoldTurnUntilLlmReady=true,SuppressNativeAiBrainOnLlmEmpires=true,
                        EnableTacticalBattles=true, LlmControlledEmpireIndices=[0,1]},
                    Empires=[new(){EmpireIndex=0,IsAlive=true,IsLlmControlled=true,IsEngineReady=Ready},
                        new(){EmpireIndex=1,IsAlive=true,IsLlmControlled=true}]
                });
            if (msg.RequestUri.AbsolutePath == "/api/v1/game/overview")
                return Reply(new GameOverviewDto {GameId="g",LoadId="l",Turn=5,IsInGame=true});
            Assert(msg.RequestUri.AbsolutePath=="/api/v1/empires/0/actions" && msg.Method==HttpMethod.Post,
                "The turn runner must never dispatch another player's input.");
            Sends++;
            if (Ticket=="Lost") throw new TaskCanceledException("transport");
            var req=JsonSerializer.Deserialize<GameActionBatchRequest>(await msg.Content!.ReadAsStringAsync(ct))!;
            var cmd=req.Commands.Single();
            Assert(req.ExpectedTurn==5 && cmd.ActionType=="end_turn" && cmd.Parameters.Count==0 && cmd.ActionId=="model-id",
                "One explicit model input must produce one corresponding order.");
            return Reply(new GameActionBatchResponse
            {
                EmpireIndex=0,Turn=5,TotalCommands=1,FailedCount=1,
                Results=[new(){ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderResponse=Ticket,IsTimeout=Ticket=="Timeout",
                    OutcomeKind=Ticket=="Timeout"?OrderOutcomeKind.PendingOrUnverified:OrderOutcomeKind.Failed,Message="verbatim"}]
            });
        }
    }

    private static void RunPureRunner17Tests(Action<string,Action> Run)
    {
        RunBatchDiagnostics274(Run);
        static void Refused(Action f)
        {
            try { f(); }
            catch (InvalidDataException) {return;}
            catch (IOException) {return;}
            catch (Exception ex) when (ex.GetType().Name=="PlayerInputRequiredException"){return;}
            throw new InvalidOperationException("Expected a held decision.");
        }

        Run("20 only exact tools from this seat and response can enter dispatch", ()=>
        {
            var end=new LlmToolCall {Name="end_turn",Id="a",ArgumentsJson="""{"summary":"checked"}"""};
            var read=new LlmToolCall {Name="view_panel",Id="b",ArgumentsJson="""{"tab":"military"}"""};
            var other=new LlmToolCall {Name="army_upkeep",Id="c",ArgumentsJson="{}"};
            string[] own=["view_panel","end_turn"];
            string[] playable=["view_panel","army_upkeep","end_turn"];
            Assert(EmpireTurnToolSession.ValidateOfferedCalls([read,end],own,out var first,out var s)==null &&
                first==end && s=="checked","Allowed inspection or explicit end was lost.");
            Assert(EmpireTurnToolSession.ValidateOfferedCalls([read,other,end],playable,out _,out _)==null,
                "The input check must leave parameter and engine checks to the tool handler.");
            Assert(EmpireTurnToolSession.ValidateOfferedCalls([read,other,end],PlayerTrial.Names,out var denied,out var reply)!=null &&
                denied==null && reply==string.Empty,"A read-only trial allowed a mixed batch.");
            foreach(var name in new[]{"army_upkeep","army_action","view_panel "," View_Panel","END_TURN","missing",""})
            {
                other.Name=name;
                var reason=EmpireTurnToolSession.ValidateOfferedCalls([read,other,end],own,out var terminal,out var summary);
                Assert(reason?.Contains("InvalidToolBatch")==true && !reason.Contains("army_upkeep") && terminal==null &&
                    summary.Length==0,"An absent or malformed name authorized a prefix, revealed a hidden tool or prepared an end.");
            }
            Assert(EmpireTurnToolSession.ValidateOfferedCalls([read,end],["view_panel"],out _,out _)!=null &&
                EmpireTurnToolSession.ValidateOfferedCalls([read],["view_panel","view_panel"],out _,out _)!=null,
                "An absent terminal or ambiguous menu reached dispatch.");
        });

        Run("17 turn input must be complete, unambiguous and explicitly terminal", ()=>
        {
            var end=new LlmToolCall {Name="end_turn",Id="a",ArgumentsJson="{\"summary\":\"done\"}"};
            var read=new LlmToolCall {Name="view_panel",Id="b",ArgumentsJson="{\"tab\":\"military\"}"};
            var result=new LlmStreamCallResult{Succeeded=true,ToolCalls=[read,end],FinishReason="tool_calls"};
            Assert(EmpireTurnToolSession.HasCompleteCallEnvelope(result) &&
                EmpireTurnToolSession.ValidateRoundCalls(result.ToolCalls,out var accepted,out var summary)==null &&
                accepted==end && summary=="done","A valid final call must be honored.");
            foreach (string reason in new[]{"length","","content_filter","error"})
            {
                result.FinishReason=reason;
                Assert(!EmpireTurnToolSession.HasCompleteCallEnvelope(result),"A truncated completion dispatched a valid prefix.");
            }
            result.FinishReason="stop";
            result.ToolCalls.Add(read);
            Assert(!EmpireTurnToolSession.HasCompleteCallEnvelope(result),"Duplicate provider call IDs were accepted.");
            Assert(EmpireTurnToolSession.ValidateRoundCalls([end,end],out _,out _)!=null &&
                EmpireTurnToolSession.ValidateRoundCalls([end,read],out _,out _)!=null,
                "Terminal calls must never be sorted, duplicated or overwritten.");
            foreach(string json in new[]{"{","{}","[]","{\"summary\":null}","{\"summary\":false}","{\"summary\":\" \"}",
                "{\"summary\":\"a\",\"summary\":\"b\"}","{\"summary\":\"a\",\"other\":true}"})
            {
                end.ArgumentsJson=json;
                Assert(EmpireTurnToolSession.ValidateRoundCalls([end],out var denied,out _ )!=null && denied==null,
                    "A malformed terminal call inherited an earlier summary.");
            }
        });

        Run("17 turn budget never authorizes a choice or bypasses an unresolved decision", ()=>
        {
            var config=new ArenaMatchConfig{PlayerRoundsPerTurn=1,RequireModelDecisions=false};
            var r=new EmpireTurnSessionResult{TotalRounds=1,PromptTokens=100};
            Assert(!ArenaMatchRunner.CanFinishInReplyPhase(config,r),"A budget cap became a new strategic turn.");
            r.FinalEndBlockedByLiveDecision=true;
            Assert(ArenaMatchRunner.CanFinishInReplyPhase(config,r),"A blocked player lost access to a mandatory reply.");
            var v=BuildBaseEra1View();
            Assert(EmpireTurnToolSession.HasDecisionFrame(v),"Complete player input was unavailable.");
            v.UnavailableSections.Add("Domain12.EventsAndNotifications");
            Assert(!EmpireTurnToolSession.HasDecisionFrame(v),"An unavailable event list was treated as empty.");
            v.UnavailableSections.Clear();
            v.Settlements[0].ConstructionQueue.Clear();
            v.Technology.Queue.Clear();
            Assert(MandatoryDecisionService.EvaluateEndTurnGate(v,1,"done").AllowedToEndTurn &&
                !MandatoryDecisionService.HasUnresolvedHardEngineLocks(v),"Idle queues overrode the player.");
            v.EventsAndNotifications.PendingNarrativeEvents.Add(new(){EventGuid=123,Title="pending",
                Choices=[new(){ChoiceIndex=1,IsAvailable=true}]});
            Assert(!MandatoryDecisionService.EvaluateEndTurnGate(v,100,"done").AllowedToEndTurn &&
                MandatoryDecisionService.HasUnresolvedHardEngineLocks(v) &&
                typeof(MandatoryDecisionService).GetMethod("BuildDeterministicEngineLockFallbackCommands")==null,
                "A mandatory decision was silently settled.");
            string runner=V065Code("src/HumankindArena.Orchestrator/ArenaMatchRunner.cs");
            Assert(!runner.Contains("SyncAndProjectAll") && !runner.Contains("InjectIncomingDemands"),
                "The runner must not reconstruct a player's receipts from another player's snapshot.");
            Assert(!runner.Contains("ExecuteActionsAsync") && !runner.Contains("update_strategic_scratchpad"),
                "A startup or polling loop sent an unrequested player command.");
        });

        Run("17 a battle response can be available without being mandatory for the player", ()=>
        {
            var v=V065BattleView(0);
            v.Meta.BridgeVersion="0.6.17";
            var b=new BattleCompleteState{BattleGuid=77,BattleState="Confirmation",AttackerEmpireIndex=0,DefenderEmpireIndex=1,
                ViewerTurn=new(){EmpireIndex=0,BattleState="Confirmation",ViewerRole="Attacker",OwnContenderVerified=true,
                    CanConfirmNow=true,ForceAIControl=false,CanSetAiControlNow=false}};
            v.Military.ActiveBattles=[b];
            bool Required()=>MandatoryDecisionService.HasUnresolvedHardEngineLocks(v);
            Assert(!Required() && MandatoryDecisionService.EvaluateAll(v).Any(i=>i.IsAdvisoryOnly &&
                i.ShortPromptLine.Contains("confirmation status is unknown")) &&
                EnginePanelInspector.EvaluateLiveBattleDecision(b,0,true).AllowedBattleCommands.Contains("confirm"),
                "An available button was turned into an obligation or silently removed.");
            b.AttackerConfirmationReady=false;
            Assert(Required(),"A verified outstanding response was missed.");
            b.ViewerTurn.EmpireIndex=1;
            Assert(!Required(),"Another player's confirmation created a hard lock.");
            b.ViewerTurn.EmpireIndex=0;
            b.ViewerTurn.CanConfirmNow=null;
            Assert(!Required(),"Unknown button status became a required order.");
            b.ViewerTurn.CanConfirmNow=true;
            b.AttackerConfirmationReady=true;
            Assert(!Required(),"A completed confirmation was requested again.");
            b.BattleState=b.ViewerTurn.BattleState="ContenderRound";
            b.ViewerTurn.PlayerControlEnabled=true;
            b.ViewerTurn.CurrentTurn=1;
            b.CurrentRound=0;
            b.EmpirePlayingIndex=1;
            Assert(!Required(),"The opponent's tactical phase required a player action.");
            b.EmpirePlayingIndex=0;
            Assert(Required(),"The player's own tactical phase was skipped.");
            b.ViewerTurn.ForceAIControl=true;
            Assert(!Required(),"Delegated play prompted a second decision.");
        });

        Run("17 end_turn is once per decision even after rejection, timeout, cancellation or resume", ()=>
        {
            var root=Directory.CreateTempSubdirectory("runner-");
            try
            {
                var config=new ArenaMatchConfig{RunsOutputDirectory=root.FullName,RequireModelDecisions=false};
                var log=new MatchTelemetryRecorder(config);
                var stub=new ReadyStub();
                using var bridge=new BridgeApiClient(new HttpClient(stub){BaseAddress=new Uri("http://seat.invalid/")});
                using var client=new OpenAiStreamingClient();
                var runner=new ArenaMatchRunner(config,bridge,client,new ManualRepository());
                var game=new GameOverviewDto{GameId="g",LoadId="l",Turn=5,IsInGame=true};
                var me=new TurnMetaAndVictoryState{GameId="g",LoadId="l",Turn=5,EmpireIndex=0};
                var result=new EmpireTurnSessionResult{EmpireIndex=0,EndTurnCallId="model-id"};
                void Send(params int[] seats)=>runner.SubmitPlayerEndsAsync(game,seats,log,CancellationToken.None)
                    .GetAwaiter().GetResult();
                void Save()=>ArenaMatchRunner.EndTurnDecision.Save(log.RunDirectory,me,result);
                Refused(()=>Send(0));
                Refused(Save);
                result.CalledEndTurnCleanly=true; result.ProviderFailed=true;
                Refused(Save);
                result.ProviderFailed=false; result.ReplyExpired=true;
                Refused(Save);
                result.ReplyExpired=false;
                Save();
                game.LoadId="other"; Refused(()=>Send(0)); game.LoadId="l";
                Refused(()=>Send(0,1));
                stub.BrokenBarrier=true; Refused(()=>Send(0)); stub.BrokenBarrier=false;
                Assert(stub.Sends==0,"A missing decision, stale load or wrong turn released a barrier.");
                Send(0);
                Refused(()=>Send(0));
                var first=ArenaMatchRunner.EndTurnDecision.Read(log.RunDirectory,game,0)!;
                Refused(()=>first.Claim(log.RunDirectory));
                stub.Ready=true;
                Send(0);
                Assert(stub.Sends==1,"A timeout was resubmitted.");
                stub.Ready=false;
                stub.Ticket="Rejected";
                Save();
                Refused(()=>Send(0));
                Refused(()=>Send(0));
                Assert(stub.Sends==2,"A rejection was retried without a new player decision.");
                stub.Ticket="Lost";
                Save();
                Refused(()=>Send(0));
                Refused(()=>Send(0));
                Assert(stub.Sends==3,"A lost response caused another order.");
                var audit=File.ReadAllLines(Path.Combine(log.RunDirectory,"action_audit.jsonl"))
                    .Select(x=>JsonSerializer.Deserialize<ActionAuditLine>(x)!).ToArray();
                Assert(audit.Length==2 && audit.All(x=>!x.Succeeded && x.Message=="verbatim") &&
                    audit[0].OrderResponse=="Timeout" && audit[0].IsTimeout && audit[1].OrderResponse=="Rejected",
                    "The runner rewrote original tickets or invented an audit row for a skipped duplicate.");
            }
            finally {root.Delete(true);}
        });
    }
}
