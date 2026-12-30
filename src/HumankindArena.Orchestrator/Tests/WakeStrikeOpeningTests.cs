using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal static partial class NonLethalTacticalImpact20Tests
{
    // Pure in-memory tests. This entry calls only the tactical DTO fixture builders.
    internal static void RunWakeStrikeOnly(Action<string,Action> run)
    {
        const string prompt="Current opening";
        const string line="\n[Past own attack T356 E0] Your attack_unit was recorded. Your unit had 100% HP at F330 and 53.5% at F340. Past readings only. They do not establish the battle result. Check current controls before new orders.\n";
        static DateTimeOffset Stamp(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n);
        static LlmEndpointProfile Profile()=>new(){ProviderName="XS",Model="deepseek-v4.1-flash-1214",ReasoningEffort="max",
            RequireServedModelMatch=true,MaxOutputTokens=393216,Stream=false,ParallelToolCalls=true};
        static EmpireCompleteHumanView Frame(int n)
        {
            var view=BuildTacticalFrame(n>0,ack:true);
            var m=view.Meta;
            m.BridgeVersion="0.6.20";m.EmpireGuid=71;m.IsReady=false;m.SeatObservationSequence=234+n;
            m.CapturedAtUtc=Stamp(n==2?6:2+n);view.UnavailableSections.Clear();
            var battle=view.Military.ActiveBattles.Single();battle.ArenaSize=3;
            battle.Report.Units[0].HealthRatio=n==0?1f:0.535f;
            if(n==2){m.Turn++;m.SandboxFrame+=25;view.Military.ActiveBattles.Clear();}
            return view;
        }
        static StrikeCase Fixture()
        {
            var input=Frame(0);var output=Frame(1);var cmd=BuildCommand(input,false);
            var ticket=BuildTicket(input,cmd,edit:x=>x["OwnIsDead"]=false);
            ticket.PostOrderResponseValue=1;
            var confirmed=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,input,output);
            Assert(confirmed.Outcome==OrderOutcomeKind.Applied,"Attack did not verify");
            ticket.OutcomeKind=confirmed.Outcome;ticket.VerificationMessage=confirmed.Feedback;
            var result=new ToolProcessOutcome(true,"SUCCESS: "+confirmed.Feedback,[(cmd,ticket)],output);
            var call=new LlmToolCall{Name="battle_command",Id=cmd.ActionId,
                ArgumentsJson="{\"action\":\"attack_unit\",\"battleId\":\"45641\",\"battleUnitId\":\"88\",\"x\":2,\"y\":0}"};
            var batch=new LlmStreamCallResult{Succeeded=true,ToolCalls=[call]};
            var source=new LlmCallAuditRecord{Succeeded=true,ParseSucceeded=true,WireMatches=true,
                StreamRequested=false,HttpStatusCode=200,FinishReason="tool_calls",CommandCount=1,CallSequence=9,
                Turn=356,EmpireIndex=0,Round=10,SubPhase=2,SubPhaseIndex=2,PhaseKind="WakeUp",ActiveTools=["battle_command"],
                RequestSha256=new string('A',64),ReturnedToolDigests=ProviderToolReceipt.Digests(batch),
                RequestedModel=Profile().Model,ServedModel=Profile().Model,TimestampUtc=Stamp(1),
                BudgetCheck=new("EqualBudgetResearch",570000,393216,1000000,250,null,100,null)};
            var row=new ToolCallAuditLine {ToolCallId=cmd.ActionId,ToolName=call.Name,ArgumentsJson=call.ArgumentsJson,
                Succeeded=true,Turn=356,EmpireIndex=0,ProviderCallSequence=9,Round=10,OrderRows=1,VerifiedActions=1,
                TimestampUtc=Stamp(4),ReceiptId="101112131415161718191a1b1c1d1e1f",
                Observation=PlayerOrderObservation.Capture(0,356,input,result),
                Delivery=ToolDeliveryProof.Capture(result.Feedback,0,356,input,output,call.Name,call.ArgumentsJson,action:call.Id)};
            return new(input,result,source,batch,row);
        }
        static string Next(ExpiredPanelReads db,LlmEndpointProfile p,EmpireCompleteHumanView view,
            object? token=null,bool ordinary=true,string text=prompt,int? offset=null,int chars=420000,
            int input=570000,bool extra=false,int? seat=null)
        {
            var messages=new List<LlmChatMessage>{new(){Role="system",Content="Synthetic only"},new(){Role="user",Content=text}};
            if(extra)messages.Add(new(){Role="tool",Content="No replay"});
            var budget=new EmpireTurnToolSession.SessionBudgetResolution(PromptBudgetPolicy.HighCapacity1M70 with{
                TargetUserPromptChars=chars},p.MaxOutputTokens,input,"EqualBudgetResearch");
            var result=db.NewRequest(token??new object(),ordinary,text,messages,view,view.Meta.Turn,
                seat??view.Meta.EmpireIndex,p,budget,1000000,[new{type="function",function=new{name="view_panel"}}],offset??text.Length);
            Assert(messages.Count==(extra?3:2) && messages[0].Content=="Synthetic only" && messages[1].Content==result &&
                (!extra || messages[2].Content=="No replay"),"Messages changed unexpectedly");
            return result;
        }
        static void Stage(ExpiredPanelReads db,LlmEndpointProfile p,StrikeCase f,bool close=true,bool twice=false)
        {
            object token=new();
            Assert(Next(db,p,f.Input,token,false)==prompt,"Not an opening");
            db.StageStrike(token,p,f.Source,f.Batch,f.Row,f.Input,f.Result);
            if(twice)db.StageStrike(token,p,f.Source,f.Batch,f.Row,f.Input,f.Result);
            if(close)db.CloseStrike(0,token);
        }
        static void Reject(Action<StrikeCase> mutate)
        {
            var f=Fixture();var p=Profile();var db=new ExpiredPanelReads();mutate(f);
            Stage(db,p,f);Assert(Next(db,p,Frame(2))==prompt,"Unbound strike");
        }
        run("ChronicleGuard277. Do not hide the previous own attack behind a chronicle quote",()=>{
            foreach(string marker in new[]{"[Past own attack T","[Own moves T","[Expired panel reads]"}){
                var v=Frame(2);var p=Profile();
                var r=ArchitectureUnitTests.ChronicleReceipt277(v,new string('n',330)+marker+new string('n',400),"end");
                var old=new ExpiredPanelReads();Stage(old,p,Fixture());
                Assert(Next(old,p,v,text:r.Full)==r.Full && Next(old,p,v,text:r.Ordinary)==r.Ordinary,
                    "Old strike veto or consumption changed.");
                var db=new ExpiredPanelReads();Stage(db,p,Fixture());
                Assert(r.Next==r.Ordinary && Next(db,p,v,text:r.Next)==r.Next+line &&
                    Next(db,p,v,text:r.Next)==r.Next,"Lost or repeated the genuine strike.");
            }
        });
        run("R273 own attack. One adjacent ordinary opening, own historical readings only",()=>{
            var f=Fixture();var p=Profile();var db=new ExpiredPanelReads();
            Assert(SimulationOrderToolHandler.WakeMove(f.Row.ReceiptId,f.Row.ToolCallId,9,0,356,f.Input,f.Result)==null,
                "Stationary attack entered movement history");
            Assert(SimulationOrderToolHandler.StationaryRead(f.Row,f.Input,f.Result) is {Before:1m,After:0.535m},
                "Missing exact read");
            Stage(db,p,f);
            Assert(Next(db,p,Frame(2),seat:1)==prompt && Next(new ExpiredPanelReads(),p,Frame(2))==prompt,
                "Wrong recipient");
            Assert(Next(db,p,Frame(2))==prompt+line && Next(db,p,Frame(2))==prompt,"Opening or repetition");
        });
        run("R273 own attack. The committed result and the single returned tool must agree",()=>{
            Reject(f=>f.Batch.ToolCalls.Add(f.Batch.ToolCalls[0]));
            Reject(f=>f.Source.ReturnedToolDigests=[new string('B',64)]);
            Reject(f=>f.Source.SubPhaseIndex=1);Reject(f=>f.Source.PhaseKind="Interactive");
            Reject(f=>f.Source.RequestSha256=null);Reject(f=>f.Source.BudgetCheck=null);
            Reject(f=>f.Source.WireMatches=false);Reject(f=>f.Source.CommandCount=0);
            Reject(f=>f.Source.TimestampUtc=f.Input.Meta.CapturedAtUtc);
            Reject(f=>f.Source.CallSequence++);Reject(f=>f.Source.ServedModel="different");
            Reject(f=>f.Row.OrderRows=2);Reject(f=>f.Row.VerifiedActions=0);
            Reject(f=>f.Row.ReceiptId=null);Reject(f=>f.Row.ToolCallId="other");
            Reject(f=>f.Row.PendingVerification=true);Reject(f=>f.Row.TimestampUtc=Stamp(2));
            Reject(f=>f.Row.Observation=null);Reject(f=>f.Row.Delivery=null);
            Reject(f=>f.Row.Delivery=f.Row.Delivery! with{InputObservation=11});
            Reject(f=>f.Row.Delivery=f.Row.Delivery! with{BodySha256=new string('C',64)});
            Reject(f=>f.Row.Observation=f.Row.Observation! with{ActionIds=["other"]});
            foreach(string args in new[]{"{}", "invalid", "{\"action\":\"move_attack\",\"battleId\":\"45641\",\"battleUnitId\":\"88\",\"x\":2,\"y\":0}",
                "{\"action\":\"attack_unit\",\"battleId\":\"45641\",\"battleUnitId\":\"88\",\"x\":1,\"y\":0}",
                "{\"action\":\"attack_unit\",\"battleId\":\"45641\",\"battleUnitId\":\"88\",\"x\":2,\"y\":0,\"x\":2}"})
                Reject(f=>{
                    f.Row.ArgumentsJson=f.Batch.ToolCalls[0].ArgumentsJson=args;
                    f.Source.ReturnedToolDigests=ProviderToolReceipt.Digests(f.Batch);
                });
            Reject(f=>{
                var (_,r)=f.Result.AuditedActions[0];
                r.VerificationMessage+=" extra";
                f.Result=f.Result with{Feedback="SUCCESS: "+r.VerificationMessage};
                f.Row.Delivery=ToolDeliveryProof.Capture(f.Result.Feedback,0,356,f.Input,f.Result.UpdatedView,
                    f.Row.ToolName,f.Row.ArgumentsJson,action:f.Row.ToolCallId);
            });
        });
        run("R273 own attack. Reject changed combat evidence, clocks and actors",()=>{
            Reject(f=>f.Result.AuditedActions[0].Res.PostOrderResponseValue=2);
            Reject(f=>f.Result.AuditedActions[0].Res.OutcomeKind=OrderOutcomeKind.PendingOrUnverified);
            Reject(f=>f.Result.AuditedActions[0].Res.ObservedTargetImpact!.AttackOrigin=1);
            Reject(f=>f.Result.AuditedActions[0].Res.ObservedTargetImpact!.OwnIsDead=true);
            Reject(f=>f.Result.AuditedActions[0].Res.ObservedTargetImpact!.ObservedAtFrame=341);
            Reject(f=>f.Result.AuditedActions[0].Res.ObservedTargetImpact!.PrimaryAttackDamage=0);
            Reject(f=>f.Result.UpdatedView.Meta.LoadId="another");
            Reject(f=>f.Result.UpdatedView.Military.ActiveBattles[0].Report.Units[0].IsVisibleToViewer=false);
            Reject(f=>f.Input.Map.HexTilesIncluded=false);
            Reject(f=>f.Result.UpdatedView.Meta.SeatObservationSequence=f.Input.Meta.SeatObservationSequence);
            Reject(f=>f.Result.UpdatedView.Military.ActiveBattles[0].BattleState="ContenderRound");
            Reject(f=>f.Result.UpdatedView.Military.ActiveBattles[0].Report.Units[0].ViewerTurn.MoveAttackCount=1);
            Reject(f=>f.Result.UpdatedView.Military.ActiveBattles[0].Report.Units[0].ViewerTurn.AttackCount=2);
            Reject(f=>f.Result.UpdatedView.Military.ActiveBattles[0].Report.Units[0].ArmyGuid=102);
            Reject(f=>f.Result.UpdatedView.Military.ActiveBattles[0].Report.Units[0].TileIndex=1);
            Reject(f=>f.Result.UpdatedView.Military.ActiveBattles[0].Report.Units[0].HealthRatio=0.5f);
            Reject(f=>f.Input.Military.ActiveBattles[0].ViewerTurn.ForceAIControl=true);
        });
        run("R273 own attack. A malformed follow-up retires only its own pending notice",()=>{
            var db=new ExpiredPanelReads();var p=Profile();var f=Fixture();object token=new();
            Next(db,p,f.Input,token,false);
            db.StageStrike(token,p,f.Source,f.Batch,f.Row,f.Input,f.Result);
            db.StageStrike(token,p,f.Source,null!,f.Row,f.Input,f.Result);
            db.CloseStrike(0,token);
            Assert(Next(db,p,Frame(2))==prompt,"Damaged wake leaked a pending notice");
            var valid=new ExpiredPanelReads();Stage(valid,p,Fixture());
            valid.StageStrike(token,p,f.Source,null!,f.Row,f.Input,f.Result);
            Assert(Next(valid,p,Frame(2))==prompt+line,"Unrelated request invalidated a good notice");
        });
        run("R273 own attack. No carry after a new request, scope mismatch or insufficient budget",()=>{
            void Block(Func<ExpiredPanelReads,LlmEndpointProfile,EmpireCompleteHumanView,string> attempt,
                bool close=true,bool twice=false)
            {
                var db=new ExpiredPanelReads();var p=Profile();Stage(db,p,Fixture(),close,twice);
                Assert(attempt(db,p,Frame(2))==prompt && Next(db,p,Frame(2))==prompt,"Stale result reused");
            }
            Block((d,p,v)=>Next(d,p,v),close:false);
            Block((d,p,v)=>Next(d,p,v),twice:true);
            Block((d,p,v)=>Next(d,Profile(),v));
            Block((d,p,v)=>Next(d,p,Frame(1),ordinary:false));
            Block((d,p,v)=>Next(d,p,v,ordinary:false));
            Block((d,p,v)=>Next(d,p,v,input:1));Block((d,p,v)=>Next(d,p,v,chars:24));
            Block((d,p,v)=>Next(d,p,v,offset:0));Block((d,p,v)=>Next(d,p,v,extra:true));
            Block((d,p,v)=>{v.Meta.Turn++;return Next(d,p,v);});
            Block((d,p,v)=>{v.Meta.GameId="different";return Next(d,p,v);});
            Block((d,p,v)=>{v.Meta.LoadId="different";return Next(d,p,v);});
            Block((d,p,v)=>{v.Meta.EmpireGuid++;return Next(d,p,v);});
            Block((d,p,v)=>{v.Meta.IsAlive=false;return Next(d,p,v);});
            Block((d,p,v)=>{v.Meta.IsReady=true;return Next(d,p,v);});
            Block((d,p,v)=>{v.Meta.SandboxFrame=340;return Next(d,p,v);});
            Block((d,p,v)=>{v.Meta.CapturedAtUtc=Stamp(4);return Next(d,p,v);});
            Block((d,p,v)=>{v.Meta.SeatObservationSequence=235;return Next(d,p,v);});
            var race=new ExpiredPanelReads();var p=Profile();var prior=Fixture();object token=new();
            Next(race,p,prior.Input,token,false);
            Next(race,p,Frame(1),ordinary:false);
            race.StageStrike(token,p,prior.Source,prior.Batch,prior.Row,prior.Input,prior.Result);
            race.CloseStrike(0,token);
            Assert(Next(race,p,Frame(2))==prompt,"Late close of previous wake");
            var db=new ExpiredPanelReads();var profile=Profile();Stage(db,profile,Fixture());
            Assert(Next(db,profile,Frame(2),text:prompt+line)==prompt+line &&
                Next(db,profile,Frame(2))==prompt,"Duplicated history");
        });
        run("WakeLoss274.A mailbox quote cannot impersonate a host history blocker",()=>{
            const string loss="\n[Past own attack T356 E0] After attack_unit, your report marked battleUnitId=88 Dead. HP was 53.5% at F330 and 0% at F340. Battle outcome unconfirmed. Check current controls.\n";
            const string heading="<!-- LAYER 3: DIPLOMATIC MESSAGES -->\n";
            const string notebook="<!-- LAYER 4: PERSISTENT CROSS-TURN STRATEGIC MEMORY NOTEBOOK -->";
            string nl=Environment.NewLine,edge=nl+nl+"---"+nl+nl;
            var profile=Profile();
            ExpiredPanelReads Ready(){
                var db=new ExpiredPanelReads();object token=new();
                var f=WakeStrikeLossFixture();
                Next(db,profile,f.Input,token,false);
                db.StageStrike(token,profile,f.Source,f.Batch,f.Row,f.Input,f.Result);
                db.CloseStrike(0,token);
                return db;
            }
            foreach(string marker in new[]{"[Past own attack T","[Own moves T","[Expired panel reads]"})
            foreach(bool broadcast in new[]{false,true}){
                var v=Frame(2);
                v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=1,OtherIsAlive=true,IsFullyKnown=true,DiplomaticState="Peace"}];
                var inbox=new HumankindArena.PlayerScope.PlayerTelegramHistory(0,8,v.Meta.LoadId);
                var letter=new DiplomaticTelegramDto{Turn=356,SenderEmpireIndex=1,RecipientEmpireIndex=broadcast?-1:0,
                    IsPublicBroadcast=broadcast,Subject=broadcast?marker:"Quoted notice",Message=broadcast?"Question":"Quoted\n"+marker};
                Assert(inbox.Deliver(letter)!=null,"Synthetic letter was not delivered.");
                v.IncomingTelegrams=inbox.Read(new(){1},0);
                string mail=DiplomaticMailbox.Render(v,null,true,null,10000,null,true);
                Assert(DiplomaticMailbox.Scoped(v) && mail.Contains(marker,StringComparison.Ordinal),"No quoted marker.");
                string input=prompt+edge+heading+mail+edge+notebook+nl;
                var db=Ready();
                string first=Next(db,profile,v,text:input);
                Assert(first==input+loss && Next(db,profile,v,text:input)==input,"Lost, rewritten or repeated history.");
                void Suppressed(string candidate,int chars=420000){
                    var guarded=Ready();
                    Assert(Next(guarded,profile,v,text:candidate,chars:chars)==candidate &&
                        Next(guarded,profile,Frame(2))==prompt,"A conflicting or blocked notice was used.");
                }
                Suppressed(input+loss);
                Suppressed(input+marker);
                Suppressed(marker+input);
                Suppressed(input+edge+heading+mail+edge+notebook);
                Suppressed(input.Replace(mail,mail+"!",StringComparison.Ordinal));
                Suppressed(input.Replace(notebook,"",StringComparison.Ordinal));
                Suppressed(input,input.Length+loss.Length-1);
                Assert(Next(Ready(),profile,v,text:input,chars:input.Length+loss.Length)==input+loss,"Exact budget.");
                Assert(Next(new ExpiredPanelReads(),profile,v,text:input)==input,"The quote itself created a notice.");
                if(!broadcast && marker=="[Past own attack T"){
                    var rows=new List<LlmChatMessage>{new(){Role="system",Content="Synthetic"},new(){Role="user",Content=first}};
                    for(int i=0;i<3;i++){
                        var call=new LlmToolCall{Id="sample"+i,Name="view_panel",ArgumentsJson="{\"tab\":\"cities\"}"};
                        rows.Add(new(){Role="assistant",ToolCalls=[call]});
                        rows.Add(new(){Role="tool",Name=call.Name,ToolCallId=call.Id,Content=new string('X',6000)});
                    }
                    var compacted=Llm.ToolOutputContinuationCompactor.ApplyToolOutputsOnly(rows,4000,3000,30000,1,500);
                    string wire=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,rows,false,null,null,true);
                    using var parsed=System.Text.Json.JsonDocument.Parse(wire);
                    Assert(compacted.CompactedEntries>0 && rows[1].Content==first &&
                        parsed.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()==input+loss,
                        "Compaction changed the initial user message.");
                }
                v.IncomingTelegrams.Single().MailboxLoadId="other";
                Suppressed(input);
            }
        });
        run("WakeLoss274.Only own history after one bound inspection",()=>{
            const string loss="\n[Past own attack T356 E0] After attack_unit, your report marked battleUnitId=88 Dead. HP was 53.5% at F330 and 0% at F340. Battle outcome unconfirmed. Check current controls.\n";
            string Exercise(Action<ToolCallAuditLine>? alter=null,bool inspect=true,string? rendered=null,
                bool close=true,bool repeat=false,bool extra=false,bool doubleId=false,bool menu=true,
                bool refresh=true,bool useLoss=true,bool nextOrdinary=true,bool withProgress=true,
                string target="battle:45641",bool useRow=true,bool wrongLoad=false,bool wrongSeat=false,
                bool conflict=false,bool generation=true,bool removeCall=false,bool onlyPrefix=false,int reSigned=0)
            {
                var privateHistory=new ExpiredPanelReads();
                var profile=Profile();
                var positive=WakeStrikeLossFixture(withProgress);
                var fallback=Fixture();
                var row=useLoss?positive.Row:fallback.Row;
                var input=useLoss?positive.Input:fallback.Input;
                var result=useLoss?positive.Result:fallback.Result;
                var source=useLoss?positive.Source:fallback.Source;
                var batch=useLoss?positive.Batch:fallback.Batch;
                var tc=new LlmToolCall{Name="view_panel",Id=doubleId?row.ToolCallId:"look",
                    ArgumentsJson=System.Text.Json.JsonSerializer.Serialize(new{tab="military",targetId=target})};
                string data=EnginePanelInspector.InspectPanel(input,"military","battle:45641",
                    null,null,null,null,highCapacity:true);
                Assert(PanelPages.ReadSelection(data,null,out var page,false),"Cannot reconstruct military panel.");
                string real=EmpireTurnToolSession.FramePlayerPanel(tc,input,page).TrimEnd();
                Assert(real.StartsWith("[Player view T356 E0 F330]\n") && real.Contains("45641"),
                    "Use the complete military panel and the live player prefix.");
                string text=reSigned switch{
                    1=>real[..^5],
                    2=>real.Replace("45641","45642"),
                    3=>real.Replace("Player view","Panel input"),
                    4=>real+"\r\nUnbound text.",
                    _=>real
                };
                rendered??=text;
                var panel=new ToolCallAuditLine {ToolCallId=tc.Id,ToolName=tc.Name,ArgumentsJson=tc.ArgumentsJson,
                    Succeeded=true,Turn=source.Turn,EmpireIndex=source.EmpireIndex,ProviderCallSequence=source.CallSequence,
                    Round=source.Round,TimestampUtc=Stamp(2).AddMilliseconds(50),OrderRows=0,VerifiedActions=0,
                    Delivery=ToolDeliveryProof.Capture(text,0,356,input,input,tc.Name,tc.ArgumentsJson,action:tc.Id)};
                if(inspect)batch.ToolCalls.Insert(0,tc);
                if(extra)batch.ToolCalls.Insert(0,new LlmToolCall{Id="other",Name="read_manual",ArgumentsJson="{}"});
                if(removeCall)batch.ToolCalls.RemoveAt(0);
                if(menu)source.ActiveTools=["view_panel","battle_command"];
                if(refresh)source.ReturnedToolDigests=ProviderToolReceipt.Digests(batch);
                alter?.Invoke(panel);
                object token=new();
                Next(privateHistory,profile,input,token,false);
                void Deliver()=>privateHistory.StageStrike(token,profile,source,batch,row,input,result,
                    useRow && inspect?panel:null,inspect?rendered:null);
                if(!onlyPrefix)Deliver();
                if(repeat)Deliver();
                if(close)privateHistory.CloseStrike(0,token);
                var future=Frame(2);
                if(wrongLoad)future.Meta.LoadId="not the prior load";
                string baseText=conflict?prompt+"\n[Expired panel reads]":prompt;
                var first=Next(privateHistory,generation?profile:Profile(),future,ordinary:nextOrdinary,
                    seat:wrongSeat?1:0,text:baseText);
                if(!wrongSeat)Assert(Next(privateHistory,profile,Frame(2))==prompt,"Loss reused on a later request.");
                return first[baseText.Length..];
            }
            Assert(Exercise()==loss && Exercise(inspect:false)==loss && Exercise(withProgress:false)==loss,
                "Verified loss missing or opponent details included.");
            foreach(var change in new Action<ToolCallAuditLine>[]{
                r=>r.ToolName="map_city",r=>r.ToolCallId="other",r=>r.ArgumentsJson="{}",
                r=>r.Succeeded=false,r=>r.ErrorCode="stale",r=>r.OrderRows=1,
                r=>r.ReceiptId="order",r=>r.VerifiedActions=1,r=>r.PendingVerification=true,
                r=>r.IsEndTurnGate=true,r=>r.DegradedSoftGatePass=true,r=>r.Turn++,r=>r.EmpireIndex++,
                r=>r.Round++,r=>r.ProviderCallSequence++,r=>r.TimestampUtc=Stamp(1),r=>r.TimestampUtc=Stamp(3),
                r=>r.Delivery=null,r=>r.Delivery=r.Delivery! with{BodySha256=new string('F',64)},
                r=>r.Delivery=r.Delivery! with{InputObservation=1},r=>r.Delivery=r.Delivery! with{ReturnedFrame=331},
                r=>r.Delivery=r.Delivery! with{ReturnedCapturedAtUtc=Stamp(1)}
            })Assert(Exercise(change)=="","Unbound inspection qualified a historical loss.");
            for(int mutation=1;mutation<=4;mutation++)
                Assert(Exercise(reSigned:mutation)=="","An incorrect re-signed panel reached the next turn.");
            Assert(Exercise(rendered:"different content") == "" && Exercise(close:false)=="" && Exercise(repeat:true)=="" &&
                Exercise(extra:true)=="" && Exercise(doubleId:true)=="" && Exercise(menu:false)=="" &&
                Exercise(refresh:false)=="" && Exercise(useLoss:false)=="" && Exercise(nextOrdinary:false)=="" &&
                Exercise(target:"battle:45642")=="" && Exercise(target:"battle:45641:attacks")=="" &&
                Exercise(useRow:false)=="" && Exercise(wrongLoad:true)=="" && Exercise(wrongSeat:true)=="" &&
                Exercise(conflict:true)=="" && Exercise(generation:false)=="" && Exercise(removeCall:true)=="" &&
                Exercise(onlyPrefix:true)=="","Crossed a tool, seat, match, delivery or request boundary.");
        });
    }

    private sealed class StrikeCase(EmpireCompleteHumanView input,ToolProcessOutcome result,
        LlmCallAuditRecord source,LlmStreamCallResult batch,ToolCallAuditLine row)
    {
        internal EmpireCompleteHumanView Input=>input;
        internal ToolProcessOutcome Result{get;set;}=result;
        internal LlmCallAuditRecord Source=>source;
        internal LlmStreamCallResult Batch=>batch;
        internal ToolCallAuditLine Row=>row;
    }
}
