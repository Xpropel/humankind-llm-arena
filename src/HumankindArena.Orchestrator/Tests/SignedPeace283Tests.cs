using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSignedPeace283(Action<string,Action> run)
    {
        const string id="aaaaaaaa11114222a333444444444444",start="Synthetic opening";
        const string expected="\n[Earlier agreement result T31 E1 F54] You signed E2's EndWar proposal (SignTreaty). War -> Peace. The offer left your pending list. T32 F103 still shows Peace. Do not repeat this signature.\n";
        static LlmEndpointProfile Profile()=>new(){ProviderName="XS",Model="deepseek-v4.1-flash-1214",ReasoningEffort="max",
            RequireServedModelMatch=true,MaxOutputTokens=393216,Stream=false,ParallelToolCalls=true};
        static DateTimeOffset At(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n);
        static EmpireCompleteHumanView View(int step)
        {
            bool war=step==0;
            var v=new EmpireCompleteHumanView();
            var m=v.Meta;
            m.GameId="example";m.LoadId="same";m.BridgeVersion="0.6.20";m.IsAlive=true;m.IsReady=false;
            m.EmpireIndex=1;m.EmpireGuid=101;m.NumberOfMajorEmpires=4;m.WorldWidth=10;m.WorldHeight=9;
            m.FameLeaderboardEnabled=true;m.Turn=step==2?32:31;m.SandboxFrame=war?51:step==1?54:103;
            m.CapturedAtUtc=At(step==2?6:step+2);m.SeatObservationSequence=36+step;
            m.KnownFameStandings=[new(){EmpireIndex=1,IsSelf=true,IsAlive=true},new(){EmpireIndex=2,IsAlive=true}];
            v.Map.HexTilesIncluded=true;v.UnavailableSections.Clear();v.Diplomacy.GrievanceViewerEmpireIndex=1;
            string state=war?"War":"Peace";
            var r=new MajorDiplomaticRelationDto{OtherEmpireIndex=2,IsFullyKnown=true,OtherIsAlive=true,
                DiplomaticState=state,IsAtWar=war,TurnWhenStateBegun=war?23:31,WarStartingTurn=war?23:-1,
                WarInitiatorEmpireIndex=war?2:-1,MyWarSupport=war?82:0,TheirWarSupport=war?64:0,TheirWarSupportKnown=true,
                Conflict=new(){ViewerEmpireIndex=1,PartnerEmpireIndex=2,EffectiveState=state,RelationState=state}};
            if(war){
                r.PendingTreatyPropositions.Add(new(){TreatyType="EndWar",PropositionStatus="Proposed",
                    InitiatorEmpireIndex=2,SignerEmpireIndex=1,TurnProposed=31,Bribe=null,BribeExact=null});
                r.Conflict.Treaty=new(){Category="EndWar",Status="Proposed",InitiatorEmpireIndex=2,
                    SignerEmpireIndex=1,TurnProposed=31,Bribe=null,BribeExact=null};
            }
            r.AvailableActions.Add(new(){Action="SignTreaty",IsAvailable=war,CanAfford=true,
                FailureFlags=war?"None":"WrongTreatyStatus",DestinationState="Peace"});
            v.Diplomacy.MajorRelations=[r];v.Diplomacy.NumberOfWars=war?1:0;return v;
        }
        static MajorDiplomaticRelationDto Peer(EmpireCompleteHumanView v)=>v.Diplomacy.MajorRelations.Single();
        static EmpireTurnToolSession.SessionBudgetResolution Limit(int limit=570000)=>
            new(PromptBudgetPolicy.HighCapacity1M70,393216,limit,"EqualBudgetResearch");
        static List<LlmChatMessage> Chat(string text)=>[new(){Role="system",Content="Synthetic"},new(){Role="user",Content=text}];
        object[] tools=[new{type="function",function=new{name="diplomacy"}}];
        LlmStreamCallResult Envelope(LlmEndpointProfile profile,List<LlmChatMessage> messages)
        {
            string wire=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,messages,false,tools,"auto",true);
            return new(){Succeeded=true,HttpStatusCode=200,Attempts=1,WireMatches=true,StreamRequested=false,
                RequestedModel=profile.Model,ServedModel=profile.Model,MaxOutputTokens=profile.MaxOutputTokens,
                ReasoningEffort=profile.ReasoningEffort,FinishReason="tool_calls",RequestPayloadJson=wire,
                BudgetCheck=RequestBudgetCheck.Measure(Limit(),1000000,profile,wire)};
        }
        PeaceCase Example(bool alerts=false)
        {
            var p=Profile();var before=View(0);var after=View(1);
            var cmd=new GameActionCommandDto{ActionType="diplomatic_action",ActionId="one",
                Parameters={{"action","SignTreaty"},{"otherEmpireIndex","2"},{"review",BilateralOrderRules.Reply(1,Peer(before),"SignTreaty")}}};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderDiplomaticAction",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            var verdict=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,before,after);
            Assert(verdict.Outcome==OrderOutcomeKind.Applied && verdict.Feedback.Contains("War -> Peace."),"Bad peace fixture");
            ticket.OutcomeKind=verdict.Outcome;ticket.VerificationMessage=verdict.Feedback;
            var outcome=new ToolProcessOutcome(true,"SUCCESS: "+verdict.Feedback,[(cmd,ticket)],after);
            if(alerts)outcome=outcome.PrependReadAlert("- Synthetic reading").AppendTurnAlert("- Synthetic update");
            var call=new LlmToolCall{Id="one",Name="diplomacy",ArgumentsJson="{\"empireId\":2,\"action\":\"SignTreaty\"}"};
            var batch=Envelope(p,Chat("Wake")); batch.ToolCalls.Add(call);
            var source=new LlmCallAuditRecord{Turn=31,EmpireIndex=1,Round=2,SubPhase=2,SubPhaseIndex=2,PhaseKind="WakeUp",
                Succeeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,Attempts=1,ParseSucceeded=true,
                FinishReason="tool_calls",TimestampUtc=At(1),CallSequence=14,CommandCount=1,ActiveTools=["diplomacy"],
                RequestSha256=MarchReading.Digest(batch.RequestPayloadJson),ReturnedToolDigests=ProviderToolReceipt.Digests(batch),
                RequestedModel=p.Model,ServedModel=p.Model,BudgetCheck=batch.BudgetCheck};
            var row=new ToolCallAuditLine{ToolName=call.Name,ToolCallId=call.Id,ArgumentsJson=call.ArgumentsJson,
                ReceiptId=id,Succeeded=true,OrderRows=1,VerifiedActions=1,ProviderCallSequence=14,Round=2,
                EmpireIndex=1,Turn=31,TimestampUtc=At(4)};
            var f=new PeaceCase(p,before,outcome,source,batch,row);
            f.Record();return f;
        }
        void Stage(ExpiredPanelReads state,PeaceCase f,bool close=true,bool duplicate=false)
        {
            var t=new object();
            state.NewRequest(t,false,start,Chat(start),f.Before,31,1,f.Profile,Limit(),1000000,tools,start.Length);
            void Send()=>state.StagePeace(t,f.Profile,f.Call,f.Batch,f.Row,f.Before,f.Outcome,f.Outcome.Feedback.TrimEnd());
            Send();if(duplicate)Send();if(close)state.CloseStrike(1,t);
        }
        (string Text,ExpiredPanelReads.PeaceLink? Link) Open(ExpiredPanelReads state,LlmEndpointProfile p,EmpireCompleteHumanView next,
            bool normal=true,int seat=1,int limit=570000,string text=start,bool extra=false,int? offset=null)
        {
            var chat=Chat(text);var token=new object();
            if(extra)chat.Add(new(){Role="tool",Content="Synthetic"});
            state.NewRequest(token,normal,text,chat,next,next.Meta.Turn,seat,p,Limit(limit),1000000,tools,offset??text.Length);
            var link=state.AddPeace(token,next,seat,next.Meta.Turn,p,Limit(limit),1000000,tools,chat,ref text,offset??text.Length);
            Assert(chat[1].Content==text && chat.Count==(extra?3:2),"Unexpected message mutation");
            Assert(state.AddPeace(token,next,seat,next.Meta.Turn,p,Limit(limit),1000000,tools,chat,ref text,text.Length)==null,
                "Token reused");
            return (text,link);
        }
        void No(Action<PeaceCase> change,bool rerecord=true)
        {
            var f=Example();change(f);if(rerecord)f.Record();
            var db=new ExpiredPanelReads();Stage(db,f);
            var x=Open(db,f.Profile,View(2));
            Assert(x.Text==start && x.Link==null,"Unbound peace result");
        }

        run("R283 EndWar. Only the signer gets a new opening line and a verified payload link",()=>{
            foreach(bool alerts in new[]{false,true}){
                var f=Example(alerts);var db=new ExpiredPanelReads();
                Assert(SignedLevelReceipt.Capture(id,1,31,f.Before,f.Outcome)==null,"Double-counted as Alliance");
                Stage(db,f);
                Assert(Open(db,f.Profile,View(2),seat:2).Text==start,"Proposer got the signer's receipt");
                var x=Open(db,f.Profile,View(2));
                Assert(x.Text==start+expected && x.Link!=null && !x.Text.Contains(id) && !x.Text.Contains("SUCCESS:"),
                    "No exact historical line or replayed text");
                var link=x.Link ?? throw new InvalidOperationException("Missing receipt provenance.");
                var wire=Envelope(f.Profile,Chat(x.Text));
                Assert(link.Source(wire,f.Profile,true) is [id] && link.Source(wire,f.Profile,false)==null &&
                    link.Source(Envelope(f.Profile,Chat(start)),f.Profile,true)==null,"Wrong payload attributed");
                wire.WireMatches=false;Assert(link.Source(wire,f.Profile,true)==null,"Bad wire attributed");
                Assert(Open(db,f.Profile,View(2)).Link==null,"Repeated on another request");
            }
        });
        run("R283 EndWar. The signed body includes the real one-LF war update, never an unbound imitation",()=>{
            const string alert="- [War status changed] E2 is no longer at war with you. Current relationship Peace. Check city control and resource access.";
            var f=Example();
            var call=f.Batch.ToolCalls.Single();
            var ctx=new ToolSessionContext(31,1,new ArenaMatchConfig(),null!,null!,null!);
            ctx.SeedMidTurnAlertBaseline(f.Before);
            Assert(ctx.BuildSimultaneousMidTurnAlertIfChanged(f.Before)=="","Repeated war read emitted an alert");
            string update=ctx.BuildMidTurnAlert(f.After,false,new TurnEconomicChanges.Completed(call,f.Outcome,f.Before));
            Assert(update==alert && alert.Length==123 && ctx.BuildSimultaneousMidTurnAlertIfChanged(f.After)=="",
                "Expected exactly one post-order war-status update");
            string answer="SUCCESS: "+f.Ticket.VerificationMessage;
            f.Outcome=f.Outcome.AppendTurnAlert(update);f.Record();
            string body=f.Outcome.Feedback;
            var proof=f.Row.Delivery ?? throw new InvalidOperationException("Missing synthetic receipt");
            Assert(answer.Length==170 && body==answer+"\n"+alert && proof.BodyChars==294 &&
                proof.HasFullBody(body) && f.Outcome.ReadAlert==null &&
                f.Outcome.TurnAlert==ReadAlertBoundary.From("\n"+alert) &&
                proof.WithFramedOrder(call,f.Outcome,f.Before,1,31,body).OrderText==null &&
                !proof.HasFullBody(answer) && !proof.HasFullBody(answer+"\r\n"+alert),
                "Incorrect alert boundary or framed as an unrelated agreement");
            var db=new ExpiredPanelReads();Stage(db,f);
            var actual=Open(db,f.Profile,View(2));
            Assert(actual.Text==start+expected && actual.Link!=null && !actual.Text.Contains(alert),
                "Peace history lost or the notification was copied into the next prompt");

            // Re-sign each synthetic body. A matching full hash cannot supply the missing host boundary.
            No(x=>x.Outcome=x.Outcome with{Feedback=x.Outcome.Feedback+"\n"+alert});
            No(x=>x.Outcome=x.Outcome.AppendTurnAlert(alert) with{
                Feedback=x.Outcome.Feedback+"\n"+alert.Replace(" E2 "," E3 ",StringComparison.Ordinal)});
            No(x=>x.Outcome=x.Outcome.AppendTurnAlert(alert) with{Feedback=x.Outcome.Feedback+"\r\n"+alert});
            No(x=>x.Outcome=x.Outcome.AppendTurnAlert(alert+"\n- Confirmed SignTreaty with E3."));
            No(x=>{x.Outcome=x.Outcome.AppendTurnAlert(alert);x.Record();
                x.Row.Delivery=x.Row.Delivery! with{BodySha256=MarchReading.Digest(answer)};},false);
        });
        run("R283 EndWar. Exact transaction, offer, body and timestamps",()=>{
            No(f=>f.Ticket.OutcomeKind=OrderOutcomeKind.PendingOrUnverified);
            No(f=>f.Ticket.ActionId="other");No(f=>f.Ticket.PostOrderResponseValue=2);
            No(f=>f.Ticket.EngineFailureFlags=["WrongTreatyStatus"]);No(f=>f.Ticket.IsTimeout=true);
            No(f=>f.Cmd.Parameters["review"]=new string('A',64));No(f=>f.Cmd.Parameters["action"]="IgnoreTreaty");
            No(f=>f.Row.TargetKey="elsewhere");No(f=>f.Row.OrderRows=2);No(f=>f.Row.ReceiptId=null);No(f=>f.Row.PendingVerification=true);
            No(f=>f.Call.PhaseKind="Interactive");No(f=>f.Call.CallSequence++);No(f=>f.Call.WireMatches=false);
            No(f=>f.Call.ReturnedToolDigests=[new string('C',64)]);No(f=>f.Call.RequestSha256=null);
            No(f=>f.Call.TimestampUtc=At(2));No(f=>f.Row.TimestampUtc=At(2));No(f=>f.Call.Attempts=2);
            No(f=>f.Batch.ToolCalls.Add(f.Batch.ToolCalls[0]));
            No(f=>f.After.Meta.EmpireGuid++);No(f=>f.After.Meta.SeatObservationSequence=36);
            No(f=>f.After.Meta.CapturedAtUtc=f.Before.Meta.CapturedAtUtc);
            No(f=>f.Row.Delivery=f.Row.Delivery! with{BodySha256=new string('F',64)},false);
            No(f=>f.Row.Observation=f.Row.Observation! with{ActionIds=["not-this"]},false);
            No(f=>f.Outcome=f.Outcome with{Feedback="SUCCESS: "+f.Ticket.VerificationMessage+" extra"});
            No(f=>{f.Ticket.VerificationMessage+=" extra";f.Outcome=f.Outcome with{Feedback="SUCCESS: "+f.Ticket.VerificationMessage};});
            No(f=>f.Outcome=f.Outcome.AppendTurnAlert("- SUCCESS: duplicate"));
            No(f=>f.Outcome=f.Outcome.PrependReadAlert("- Confirmed SignTreaty with a different seat"));
            foreach(var raw in new[]{"{\"empireId\":3,\"action\":\"SignTreaty\"}",
                "{\"empireId\":2,\"empireId\":2,\"action\":\"SignTreaty\"}","{\"empireId\":2,\"action\":\"IgnoreTreaty\"}"})
                No(f=>{f.Row.ArgumentsJson=f.Batch.ToolCalls[0].ArgumentsJson=raw;f.Call.ReturnedToolDigests=ProviderToolReceipt.Digests(f.Batch);});
        });
        run("R283 EndWar. No inference from disappearing offers or an unrelated peace",()=>{
            No(f=>Peer(f.Before).PendingTreatyPropositions.Clear());
            No(f=>Peer(f.Before).PendingTreatyPropositions[0].SignerEmpireIndex=2);
            No(f=>Peer(f.Before).Conflict.Treaty.InitiatorEmpireIndex=1);
            No(f=>Peer(f.Before).Conflict.Treaty.Category="Alliance");
            No(f=>Peer(f.Before).Conflict.Treaty.BribeExact=1);
            No(f=>Peer(f.Before).AvailableActions[0].DestinationState="Alliance");
            No(f=>Peer(f.After).Conflict.Treaty=Peer(f.Before).Conflict.Treaty);
            No(f=>Peer(f.After).PendingTreatyPropositions.Add(Peer(f.Before).PendingTreatyPropositions[0]));
            No(f=>Peer(f.After).IsAtWar=true);No(f=>Peer(f.After).TurnWhenStateBegun=30);
            No(f=>Peer(f.After).Conflict.ViewerEmpireIndex=2);
            No(f=>f.After.Diplomacy.MajorRelations.Add(Peer(f.After)));
        });
        run("R283 EndWar. Suppress stale, duplicate and over-budget transfers without a second opportunity",()=>{
            void Block(Action<EmpireCompleteHumanView>? edit=null,bool ordinary=true,bool close=true,bool twice=false,
                bool changed=false,bool extra=false,string text=start,int limit=570000,int? offset=null){
                var f=Example();var db=new ExpiredPanelReads();Stage(db,f,close,twice);
                var next=View(2);edit?.Invoke(next);
                var x=Open(db,changed?Profile():f.Profile,next,ordinary,limit:limit,text:text,extra:extra,offset:offset);
                Assert(x.Text==text && x.Link==null && Open(db,f.Profile,View(2)).Link==null,"Unbound or deferred notice");
            }
            Block(ordinary:false);Block(close:false);Block(twice:true);Block(changed:true);Block(extra:true);
            Block(limit:1);Block(offset:1);Block(text:"[EARLIER AGREEMENT RESULT T1]");
            Block(v=>v.Meta.KnownFameStandings[1].IsAlive=false);
            Block(v=>v.Meta.EmpireGuid++);Block(v=>v.Meta.EmpireIndex=2);Block(v=>v.Meta.IsAlive=false);
            Block(v=>v.Meta.LoadId="reload");Block(v=>v.Meta.GameId="new");Block(v=>v.Meta.Turn++);
            Block(v=>v.Meta.Turn=31);Block(v=>v.Meta.IsReady=true);Block(v=>v.Meta.SeatObservationSequence=37);
            Block(v=>v.Meta.CapturedAtUtc=At(4));Block(v=>v.Meta.SandboxFrame=54);
            Block(v=>Peer(v).Conflict.RelationState="War");Block(v=>Peer(v).TurnWhenStateBegun=32);
            Block(v=>Peer(v).IsFullyKnown=false);Block(v=>Peer(v).AvailableActions[0].IsAvailable=true);
            Block(v=>Peer(v).PendingTreatyPropositions.Add(Peer(View(0)).PendingTreatyPropositions[0]));
        });
        run("R283 EndWar. Only an exact same-view mailbox can quote the heading without consuming the notice",()=>{
            const string heading="<!-- LAYER 3: DIPLOMATIC MESSAGES -->\n";
            const string notebook="<!-- LAYER 4: PERSISTENT CROSS-TURN STRATEGIC MEMORY NOTEBOOK -->";
            const string marker="[Earlier agreement result";
            string nl=Environment.NewLine,edge=nl+nl+"---"+nl+nl;
            foreach(bool broadcast in new[]{false,true})
            {
                var f=Example();var next=View(2);
                var inbox=new PlayerTelegramHistory(1,8,next.Meta.LoadId);
                var letter=new DiplomaticTelegramDto{Turn=31,SenderEmpireIndex=2,
                    RecipientEmpireIndex=broadcast?-1:1,IsPublicBroadcast=broadcast,
                    Subject=broadcast?marker.ToUpperInvariant():"Question",
                    Message=broadcast?"What does this mean?":"Quote\n"+marker+" T31 E1 F54]"};
                Assert(inbox.Deliver(letter)!=null,"Invalid letter fixture.");
                next.IncomingTelegrams=inbox.Read(new(){2},0);
                string mail=DiplomaticMailbox.Render(next,null,true,null,10000,null,true);
                Assert(DiplomaticMailbox.Scoped(next) && mail.Contains(marker,StringComparison.OrdinalIgnoreCase),
                    "Heading absent from synthetic mail.");
                string prompt=start+edge+heading+mail+edge+notebook+nl+"Personal notes"+nl;
                ExpiredPanelReads Ready(){
                    var state=new ExpiredPanelReads();Stage(state,f);return state;
                }
                var db=Ready();var got=Open(db,f.Profile,next,text:prompt);
                var link=got.Link ?? throw new InvalidOperationException("Mailbox quote blocked a signed peace.");
                Assert(got.Text==prompt+expected && !got.Text.Contains(id) &&
                    link.Source(Envelope(f.Profile,Chat(got.Text)),f.Profile,true) is [id] &&
                    link.Source(Envelope(f.Profile,Chat(prompt)),f.Profile,true)==null &&
                    Open(db,f.Profile,next,text:prompt).Link==null,"Lost, forged or repeated historical receipt.");
                var onlyQuote=Open(new ExpiredPanelReads(),f.Profile,next,text:prompt);
                Assert(onlyQuote.Link==null && onlyQuote.Text==prompt,"A letter created a receipt.");

                void Reject(string text,int? offset=null,int limit=570000)
                {
                    var state=Ready();var x=Open(state,f.Profile,next,text:text,offset:offset,limit:limit);
                    Assert(x.Link==null && x.Text==text && Open(state,f.Profile,View(2)).Link==null,
                        "Unverified quote or blocked opening used a receipt.");
                }
                Reject(marker+prompt);Reject(prompt+marker);Reject(prompt+expected);Reject(prompt+id);
                Reject(prompt.Replace(mail,mail+"!",StringComparison.Ordinal));
                Reject(prompt.Replace(notebook,"",StringComparison.Ordinal));
                Reject(prompt+edge+heading+mail+edge+notebook);
                Reject(prompt,prompt.Length-1);Reject(prompt,limit:1);

                var sys=Ready();var token=new object();var chat=Chat(prompt);chat[0].Content=marker;
                string original=prompt;
                sys.NewRequest(token,true,original,chat,next,32,1,f.Profile,Limit(),1000000,tools,original.Length);
                Assert(sys.AddPeace(token,next,1,32,f.Profile,Limit(),1000000,tools,chat,ref original,prompt.Length)==null &&
                    original==prompt && chat[1].Content==prompt,"System text granted a mailbox exception.");

                // Repeating the initial user message in continuation is not a fresh next-turn link.
                var rows=Chat(got.Text);
                for(int i=0;i<3;i++){
                    var call=new LlmToolCall{Id="probe"+i,Name="view_panel",ArgumentsJson="{\"tab\":\"cities\"}"};
                    rows.Add(new(){Role="assistant",ToolCalls=[call]});
                    rows.Add(new(){Role="tool",Name=call.Name,ToolCallId=call.Id,Content=new string('X',6000)});
                }
                var compact=Llm.ToolOutputContinuationCompactor.ApplyToolOutputsOnly(rows,4000,3000,30000,1,500);
                Assert(compact.CompactedEntries>0 && rows[1].Content==got.Text &&
                    link.Source(Envelope(f.Profile,rows),f.Profile,true)==null,"Continuation counted as a first delivery.");
                next.IncomingTelegrams.Single().MailboxLoadId="other";Reject(prompt);
            }
        });

        run("R283 EndWar. Wake permission, independent receipt stores and the next same-seat opportunity",()=>{
            var f=Example();var next=View(2);
            var action=TurnToolCatalog.AllSpecs["diplomacy"];
            var args=TurnToolCatalog.ParseArgumentsToStringMap("diplomacy",f.Row.ArgumentsJson);
            Assert(PlayerReplyScope.Allows(action,args,f.Before) && !PlayerReplyScope.Allows(action,args,f.After),
                "Closed treaty offered as a reply or incoming proposal not recognized.");
            var levels=new SignedLevelHistory();var exits=new RoundExitHistory();
            var sent=new WakeToolReceipts(levels,exits,1,31);
            sent.Observe("diplomacy",id,f.Before,f.Outcome,true,f.Row.ToolCallId,f.Call.CallSequence);
            sent.KeepUndelivered(true);
            var opening=new WakeToolReceipts(levels,exits,1,32);
            Assert(opening.Append(start,next,normalOpening:true)==start && opening.AgreementIds==null &&
                opening.BattleId==null,"Generic receipt stores duplicated the treaty.");
            var db=new ExpiredPanelReads();Stage(db,f);
            db.NewRequest(new object(),false,start,Chat(start),f.After,31,1,f.Profile,Limit(),1000000,tools,start.Length);
            Assert(Open(db,f.Profile,next).Link==null,"Intervening request did not retire the old opportunity.");
            var separate=new ExpiredPanelReads();Stage(separate,f);
            separate.NewRequest(new object(),false,start,Chat(start),f.After,31,2,f.Profile,Limit(),1000000,tools,start.Length);
            Assert(Open(separate,f.Profile,next).Text==start+expected,"Another seat consumed the signer's opportunity.");
        });
    }

    private sealed class PeaceCase(LlmEndpointProfile profile,EmpireCompleteHumanView first,ToolProcessOutcome outcome,
        LlmCallAuditRecord call,LlmStreamCallResult batch,ToolCallAuditLine row)
    {
        internal LlmEndpointProfile Profile=>profile;
        internal EmpireCompleteHumanView Before=>first;
        internal EmpireCompleteHumanView After=>Outcome.UpdatedView!;
        internal LlmCallAuditRecord Call=>call;
        internal LlmStreamCallResult Batch=>batch;
        internal ToolCallAuditLine Row=>row;
        internal GameActionResultDto Ticket=>Outcome.AuditedActions.Single().Res;
        internal GameActionCommandDto Cmd=>Outcome.AuditedActions.Single().Cmd;
        internal ToolProcessOutcome Outcome=outcome;
        internal void Record()
        {
            Row.Delivery=ToolDeliveryProof.Capture(Outcome.Feedback,1,31,Before,After,"diplomacy",Row.ArgumentsJson,action:Row.ToolCallId);
            Row.Observation=PlayerOrderObservation.Capture(1,31,Before,Outcome);
        }
    }
}
