using HumankindArena.Orchestrator.Llm;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.Contracts;
using HumankindArena.CliHost;
using System.Text;
using System.Text.Json;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed class FailedWrite : MemoryStream
    {
        public override Task WriteAsync(byte[] buffer,int offset,int count,CancellationToken ct)=>
            Task.FromException(new IOException("test delivery incomplete"));
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,CancellationToken ct=default)=>
            ValueTask.FromException(new IOException("test delivery incomplete"));
    }

    public static void RunSR37TransferTests(Action<string,Action> run)
    {
        run("SR37-07/09 live directional receipts require the action and the map to agree",()=>
        {
            var b=FieldView();var f=FieldView();
            f.Meta.SandboxFrame++;
            b.Meta.BridgeVersion=f.Meta.BridgeVersion=ArenaRelease.Current;
            var start=b.Military.OwnArmies.Single(a=>a.ArmyGuid==33);
            var end=f.Military.OwnArmies.Single(a=>a.ArmyGuid==33);
            start.Row=start.Column=start.TileIndex=0;end.TileIndex=end.Column=2;end.Row=0;
            var cmd=new GameActionCommandDto{ActionType="move_army",ActionId="route",Parameters=new(){{"armyGuid","33"},{"tileIndex","2"}}};
            var r=new GameActionResultDto{ActionType="move_army",ActionId="route",Succeeded=true,OrderType="OrderGoTo",
                OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            bool Ok()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,r,b,f).Outcome==OrderOutcomeKind.Applied;
            Assert(Ok(),"Valid movement lost.");
            r.ActionId="stale";Assert(!Ok(),"Wrong action id accepted.");r.ActionId="route";
            r.PostOrderResponseValue=2;Assert(!Ok(),"Invalid response code accepted.");r.PostOrderResponseValue=1;
            r.EngineFailureFlags=["CannotMove"];Assert(!Ok(),"Native failure flag dropped.");r.EngineFailureFlags=null!;
            end.Column=1;Assert(!Ok(),"Coordinate drift misclassified.");end.Column=2;
            cmd.Parameters["tileIndex"]=(f.Meta.WorldWidth*f.Meta.WorldHeight).ToString();
            start.Units.ForEach(u=>u.MovementRatio=1);end.Units.ForEach(u=>u.MovementRatio=0);
            Assert(!Ok(),"Out-of-map receipt used an unrelated move.");
        });
        run("SR37-10 failed input writes do not certify AGY delivery",()=>
        {
            var bytes=new MemoryStream();
            const string input="army 12\n坐标 (7,9)\n";
            bool Push(Stream s)=>AgyCliChatHandler.WriteAndCloseStdinAsync(new StreamWriter(s,new UTF8Encoding(false)),input,default).GetAwaiter().GetResult();
            Assert(Push(bytes)&&bytes.ToArray().SequenceEqual(Encoding.UTF8.GetBytes(input)),"UTF-8 write failed.");
            Assert(!Push(new FailedWrite()),"A failed write became a delivery.");
        });
        run("SR37-11 local input proof binds messages, names, stdin and schema without body disclosure",()=>
        {
            const string src="""{"model":"gemini-helium-xhigh","max_tokens":300,"stream":false,"messages":[{"role":"user","content":"private-amount-1872"}],"tools":[{"type":"function","function":{"name":"map_hex"}}]}""";
            bool ok=AgyCliProtocol.TryParseOpenAiRequest(src,out var req,out _);
            Assert(ok,"Malformed control request.");
            var rendered=AgyCliProtocol.RenderPrompt(req);
            var line=AgyCliProtocol.BuildStdinNdjsonLine(rendered);
            var schema=AgyCliProtocol.BuildJsonSchemaJson(req.ActiveToolNames,req.ParallelToolCalls);
            var proof=AgyWriteReceipt.Capture(src,rendered,line,schema);
            Assert(proof.Matches(src) && !proof.Matches(src.Replace("1872","1873")) &&
                !proof.Matches(src.Replace("map_hex","map_pins")) &&
                !AgyWriteReceipt.Capture(src,rendered,line.TrimEnd(),schema).Matches(src) &&
                !AgyWriteReceipt.Capture(src,rendered,line,schema+" ").Matches(src) &&
                !JsonSerializer.Serialize(proof).Contains("private-amount"),"AGY input unbound or text copied.");
        });
        run("SR37-12 feedback proof matches the complete UTF-8 body and permits the next menu",()=>
        {
            var a=FieldView();var b=FieldView();b.Meta.SandboxFrame++;
            const string msg="move confirmed\n军团 687 @ (70,31) 🚩";
            var proof=ToolDeliveryProof.Capture(msg+"\n",1,a.Meta.Turn,a,b)!;
            Assert(proof.InputFrame==a.Meta.SandboxFrame && proof.ReturnedFrame==b.Meta.SandboxFrame &&
                proof.HasFullBody(msg) && proof.HasFullBody(msg+"\n[Current options]") && !proof.HasFullBody(msg+"0") &&
                !proof.HasFullBody(msg[..^2]) && !proof.HasFullBody(msg.Replace("687","688")) &&
                !JsonSerializer.Serialize(proof).Contains("confirmed"),"Feedback signature failed.");
            b.Meta.LoadId="another";
            Assert(ToolDeliveryProof.Capture(msg,1,a.Meta.Turn,a,b) is { InputFrame:null,ReturnedFrame:null } &&
                ToolDeliveryProof.Capture("  ",1,a.Meta.Turn,a,a)==null,"Missing scope credited.");
        });
        run("SR37-13 ordinary seat panels carry their own observation scope without relabelling notes",()=>
        {
            var v=FieldView();
            string Header(string tab)=>EmpireTurnToolSession.FramePlayerPanel(new(){Name="view_panel",ArgumentsJson=JsonSerializer.Serialize(new{tab})},v,"body");
            foreach(var tab in new[]{"empire","military","events","cultures","territories","cities"})
                Assert(Header(tab)==$"[Panel input T{v.Meta.Turn} E1 F{v.Meta.SandboxFrame}]\nbody","Incorrect panel origin "+tab);
            Assert(Header("messages")=="body" && Header("notes")=="body","Private history mislabeled.");
            v.Meta.LoadId="";Assert(Header("empire")=="body","Missing load claimed a current panel.");
        });
        run("SR37-14 equal player reads are annotated only on exact same-scope values",()=>
        {
            var v=FieldView();var f=new PlayerReadFeedback();
            var c=new LlmToolCall{Name="view_panel",ArgumentsJson="""{"tab":"empire","page":1}"""};
            string Read(int round,string value,bool success=true)=>f.Recheck(c,success,value,round,1,v.Meta.Turn,v,v);
            Assert(Read(1,"Stock=0")=="" && Read(1,"Stock=0")=="","Repeated in the same batch.");
            c.ArgumentsJson="""{"page":1,"tab":"empire"}""";
            v.Meta.SandboxFrame++;
            Assert(Read(2,"Stock=0").Contains("response 1") && Read(3,"Stock=1")=="","Wrong data equality.");
            v.Meta.LoadId="new";Assert(Read(4,"Stock=1")=="","Cross-load reuse.");
            Assert(Read(5,"Stock=1",false)=="" && Read(6,"Stock=1")=="","Failure left a positive marker.");
            c.ArgumentsJson="""{"tab":"notes"}""";
            Assert(Read(7,"test")=="" && Read(8,"test")=="","Annotated private content.");
        });
        run("SR37-15 failed card recovery uses visible owned rows and preserves blocking flags",()=>
        {
            var v=FieldView(3); var m=v.Meta;
            m.GameId="arena";m.LoadId="opening";m.Turn=1;m.SandboxFrame=64;
            var city=new SettlementCompleteState{SettlementGuid=745,Status="Camp"};
            city.AvailableConstructions.Add(new(){DefinitionName="LandUnit_Era0_Common_Tribesmen",
                IsAvailable=true,FullFailureFlags="NotEnoughPopulation",ProviderEmpireIndex=-1});
            city.AvailableConstructions.Add(new(){DefinitionName="UnknownIssuer",ProviderEmpireIndex=-2});
            city.AvailableConstructions.Add(new(){DefinitionName="Untrusted\nname",ProviderEmpireIndex=-1});
            v.Settlements.Clear();v.Settlements.Add(city);
            var req=new DefinitionInspectionRequestDto{DefinitionName="Extension_Base_Farmers",
                DefinitionType="constructible",ContextCityId="745"};
            var result=new DefinitionInspectionDto{GameId=m.GameId,LoadId=m.LoadId,Turn=m.Turn,
                SandboxFrame=65,ViewerEmpireIndex=m.EmpireIndex,DefinitionType=req.DefinitionType,
                DefinitionName=req.DefinitionName,FailureReason="DefinitionNotFound"};
            string Read()=>ConstructionLookupHint.For(req,result,v,"DefinitionNotFound");
            var advice=Read();
            Assert(advice.Contains("745:catalog") && advice.Contains("Tribesmen") &&
                advice.Contains("IsAvailable=True, FullFailureFlags=NotEnoughPopulation") &&
                !advice.Contains("UnknownIssuer") && !advice.Contains("Untrusted"),"Unscoped or misleading menu.");
            result.LoadId="other";Assert(Read()=="","Different load.");result.LoadId=m.LoadId;
            result.SandboxFrame=62;Assert(Read()=="","Stale card.");result.SandboxFrame=65;
            req.ContextCityId="746";Assert(Read()=="","Unowned menu.");req.ContextCityId="745";
            v.Settlements.Add(city);Assert(Read()=="","Ambiguous city.");
            v.Settlements.RemoveAt(1);result.Succeeded=true;Assert(Read()=="","Unrelated success.");
        });
        run("SR37-16 card schema and construction panel routes agree on name source and city context",()=>
        {
            var meta=JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["inspect_definition"].OpenAiDefinition);
            var routes=JsonSerializer.Serialize(EmpireNativeBreakdownPanels.AuditedNativeRequests);
            Assert(meta.Contains(":catalog") && meta.Contains("contextCityId") && meta.Contains("eligibility")
                && !meta.Contains("static definitions only"),"Ambiguous card options.");
            Assert(routes.Contains("contextCityId="),"The native route advertises the wrong parameter.");
        });
        run("SR37-18 a posted foundation needs one matching own site, cell and consistent native codes",()=>
        {
            var b=FieldView();var f=FieldView();f.Meta.SandboxFrame++;
            b.Meta.BridgeVersion=f.Meta.BridgeVersion=ArenaRelease.Current;
            foreach(var view in new[]{b,f})
            {
                var unit=view.Military.OwnArmies.Single(a=>a.ArmyGuid==33);
                unit.TileIndex=unit.Row=unit.Column=0;
                view.Settlements.Clear();
                view.Map.ExploredHexTiles.Clear();
                view.Map.ExploredHexTiles.Add(new(){TileIndex=0,Column=0,Row=0,TerritoryIndex=3,VisibilityState="LiveVisible"});
            }
            var site=new SettlementCompleteState{SettlementGuid=745,TileIndex=0,Row=0,Column=0,Status="Camp",MainTerritoryIndex=3};
            f.Settlements.Add(site);
            var order=new GameActionCommandDto{ActionId="site",ActionType="found_outpost",
                Parameters=new(){{"armyGuid","33"},{"tileIndex","0"},{"convertIntoCity","false"}}};
            var ack=new GameActionResultDto{ActionId="site",ActionType="found_outpost",OrderType="OrderArmySettle",
                Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            bool Posted()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,order,ack,b,f).Outcome==OrderOutcomeKind.Applied;
            Assert(Posted(),"Correct current receipt lost.");
            ack.PostOrderResponseValue=null;Assert(!Posted(),"Missing native code.");ack.PostOrderResponseValue=1;
            ack.EngineFailureFlags=["Failed"];Assert(!Posted(),"Failed order confirmed.");ack.EngineFailureFlags=[];
            ack.FailureCode="Mismatch";Assert(!Posted(),"Contradicting failure code.");ack.FailureCode=null;
            site.Column++;Assert(!Posted(),"Contradictory site cell.");site.Column--;
            site.MainTerritoryIndex++;Assert(!Posted(),"Mismatched site territory.");site.MainTerritoryIndex--;
            f.Map.ExploredHexTiles.Add(f.Map.ExploredHexTiles[0]);Assert(!Posted(),"Duplicate site cell.");
            f.Map.ExploredHexTiles.RemoveAt(1);
            f.Military.OwnArmies.RemoveAll(a=>a.ArmyGuid==33);Assert(Posted(),"Consumed founder required to survive.");
        });
        run("SR37-19 recovered timeouts retain redacted per-attempt timing and delivery uncertainty",()=>
        {
            const string ok="""{"id":"r","model":"qwen4-max","choices":[{"index":0,"message":{"role":"assistant","content":"OK"},"finish_reason":"stop"}],"usage":{"prompt_tokens":20,"completion_tokens":3}}""";
            var clock=new TestProviderDeadline();
            var fixture=new ProviderFixture(()=>throw clock.Expire("fixture-secret-not-to-log"),
                ()=>new(System.Net.HttpStatusCode.BadGateway){Content=new StringContent("private-retry-body")},
                ()=>new(System.Net.HttpStatusCode.OK){Content=new StringContent(ok)});
            using var client=new OpenAiStreamingClient(fixture,(_,_)=>Task.CompletedTask,clock.Start);
            var profile=new LlmEndpointProfile{Model="qwen4-max",ProviderName="XS",BaseUrl="https://example.invalid/v1",
                MaxRetries=3,Stream=false,ReasoningEffort="xhigh",MaxOutputTokens=65536,RequireServedModelMatch=true};
            var reply=client.CompleteStreamingAsync(profile,[new(){Content="test"}],CancellationToken.None,[new{}],"auto")
                .GetAwaiter().GetResult();
            var history=reply.PriorRetries;
            Assert(reply.Succeeded && reply.Attempts==3 && history.Count==2 && history[0].Attempt==1 &&
                history[0].Reason==RetryReason.TimeoutBeforeHeaders && history[0].HttpStatus==0 &&
                history[0].UpstreamUsageUnknown && history[1].HttpStatus==502 && history[1].Attempt==2 &&
                history[1].Reason==RetryReason.HttpStatus && history[1].UpstreamUsageUnknown && history.All(r=>r.AttemptMs>=0 && r.PlannedDelayMs>0)
                && reply.PriorConnectionFailures.Count==0 && reply.PriorHttpStatuses.SequenceEqual([502]),
                "Recovered timeout conflated with a refused connection.");
            var log=JsonSerializer.Serialize(history);
            Assert(!log.Contains("fixture-secret") && !log.Contains("private-retry-body") && !log.Contains("example.invalid"),
                "Transport details disclosed.");
        });
        run("SR37-20 no-city zero, occupied home and captured foreign use the game's stability denominator",()=>
        {
            var v=FieldView();v.Economy.Stability=0;
            if(v.Meta.EmpireInfo!=null)v.Meta.EmpireInfo.EmpireStabilityDefinitionName=null;
            v.Economy.CityCounts=new(){ViewerEmpireIndex=v.Meta.EmpireIndex,Turn=v.Meta.Turn,
                SandboxFrame=v.Meta.SandboxFrame,CityCount=0,OccupiedCityCount=0,CapturedCityCount=0};
            var c=v.Economy.CityCounts;
            string Note()=>EnginePanelInspector.StabilityScope(v);
            Assert(Note().Contains("no active stability band"),"Engine zero misread as unrest.");
            v.Economy.Stability=44;Assert(Note().Contains("conflicting"),"Inconsistent zero denominator.");
            c.CityCount=2;c.OccupiedCityCount=1;c.CapturedCityCount=2;
            Assert(Note().Contains("avg across 3 cities (2 controlled + 1 occupied)") && Note().Contains("tracked separately")
                && !Note().Contains("5 cities"),"Foreign captures were added to the denominator.");
            c.CapturedCityCount=null;Assert(Note().Contains("avg across 3 cities"),"Independent counter hid known denominator.");
            c.OccupiedCityCount=null;Assert(!Note().Contains("avg across"),"Null count became zero.");
            c.OccupiedCityCount=1.5m;Assert(!Note().Contains("avg across"),"Fractional count.");
            c.SandboxFrame--;Assert(Note().Contains("different observation"),"Mismatched frame.");
        });
        run("SR37-23 end-turn batch preserves a truthful storage warning for the following opening",()=>
        {
            var v=FieldView();var (nb,warnings)=EmpireStrategicMemoryStore.UpdateNotebookWithDiagnostics(null,v,1,
                pinMilestone:new string('x',276)+"🚩"+new string('y',17));
            Assert(warnings.Count==1 && nb.PinnedMilestones.Single().EndsWith("...") &&
                !nb.PinnedMilestones[0].Contains('\uFFFD') && nb.ShortenedPinTurn==1,
                "Long pin shortened without a record.");
            EmpireStrategicMemoryStore.UpsertDeduplicatedTurnChronicle(nb,1,new string('m',2388),false);
            EmpireStrategicMemoryStore.UpsertDeduplicatedTurnChronicle(nb,1,"Summary after the end turn",true);
            var restored=JsonSerializer.Deserialize<EmpireStrategicNotebookDto>(JsonSerializer.Serialize(nb))!;
            var body=StrategicNotebookPromptRenderer.RenderForPrompt(restored);
            Assert(body.Contains("Storage notice T1") && body.Contains("280 UTF-16") &&
                body.Contains("2400 UTF-16") && !body.Contains("Summary after the end turn"),
                "Storage notice lost on serialization.");
            restored.LastUpdatedTurn=2;
            Assert(!StrategicNotebookPromptRenderer.RenderForPrompt(restored).Contains("Storage notice"),"Obsolete warning.");
            var schema=JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["save_notes"].OpenAiDefinition);
            Assert(schema.Contains("280 UTF-16") && schema.Contains("2400") && schema.Contains("3200"),"Hard limits hidden.");
        });
        run("SR37-24 a city selector cannot silently run or disclose an unbound military query",()=>
        {
            var v=FieldView();v.Meta.GameId="arena";v.Meta.LoadId="test";
            string Hint(string id="actions:army:33",int seat=1,string? error=null)=>
                InspectionAndMetaToolHandler.CitySelectorRecovery(v,seat,v.Meta.Turn,id,error??MapIdentity.Missing);
            string text=Hint();
            Assert(text.StartsWith("ERROR:") && text.Contains("tab=\"military\",targetId=\"actions:army:33\"") &&
                text.Contains("<cityId>:actions"),"Missing exact recovery route.");
            Assert(!Hint("actions:army:99999").Contains("99999") && Hint("actions:army:33\nforeign")==MapIdentity.Missing &&
                Hint("33:actions")==MapIdentity.Missing && Hint(seat:0)==MapIdentity.Missing &&
                Hint(error:"other")=="other","Recovery crossed an unrelated selector.");
            v.Military.OwnArmies.Add(v.Military.OwnArmies.Single(a=>a.ArmyGuid==33));
            Assert(!Hint().Contains(":33"),"Ambiguous GUID hinted.");
        });
        run("SR37-25 upgrading a camp requires the same site on both player maps",()=>
        {
            var b=FieldView(); var f=FieldView();
            foreach(var v in new[]{b,f}){
                v.Meta.BridgeVersion=ArenaRelease.Current;
                v.Settlements=[new(){SettlementGuid=736,MainTerritoryIndex=30,TileIndex=0,Column=0,Row=0,Status="Camp"}];
                v.Map.HexTilesIncluded=true;
                v.Map.ExploredHexTiles=[new(){TileIndex=0,Column=0,Row=0,TerritoryIndex=30,VisibilityState="LiveVisible"}];
            }
            f.Meta.SandboxFrame++; var site=f.Settlements.Single();site.Status="City";
            var c=new GameActionCommandDto{ActionId="evolve",ActionType="evolve_outpost_to_city",Parameters=new(){{"settlementGuid","736"}}};
            var ack=new GameActionResultDto{ActionId=c.ActionId,ActionType=c.ActionType,OrderType="OrderSettlementEvolveToCity",
                Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            bool Changed()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,c,ack,b,f).Outcome==OrderOutcomeKind.Applied;
            Assert(Changed(),"Exact upgrade missed.");
            site.Status="Evolving";Assert(Changed(),"Started evolution missed.");
            site.Row=1;Assert(!Changed(),"Inconsistent city coordinates.");site.Row=0;
            ack.PostOrderResponseValue=2;Assert(!Changed(),"Bad engine code.");ack.PostOrderResponseValue=1;
            f.Map.ExploredHexTiles.Single().TerritoryIndex++;Assert(!Changed(),"Inconsistent land.");
            f.Map.ExploredHexTiles.Clear();Assert(!Changed(),"Unobserved location.");
        });
        run("SR37-26 split receipts require owned verified rosters and exact destination cells",()=>
        {
            var b=FieldView();var f=FieldView(); f.Meta.SandboxFrame++;
            foreach(var v in new[]{b,f}){
                v.Meta.BridgeVersion=ArenaRelease.Current;
                var src=v.Military.OwnArmies.Single(a=>a.ArmyGuid==33);
                src.Column=src.Row=src.TileIndex=0;src.UnitsTotalCount=src.Units.Count;
                src.OwnCondition=new(){OwnRosterVerified=true};
            }
            var army=f.Military.OwnArmies.Single(a=>a.ArmyGuid==33);
            var unit=army.Units.Single(u=>u.UnitGuid==31);army.Units.Remove(unit);army.UnitsTotalCount--;
            var received=new ArmyCompleteState{OwnerEmpireIndex=1,ArmyGuid=789,TileIndex=1,Column=1,Row=0,
                Units=[unit],UnitsTotalCount=1,OwnCondition=new(){OwnRosterVerified=true}};
            f.Military.OwnArmies.Add(received);
            var cmd=new GameActionCommandDto{ActionType="split_army",ActionId="test",
                Parameters=new(){{"armyGuid","33"},{"unitGuids","31"},{"tileIndex","1"}}};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderSplitArmy",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            bool Split()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,b,f).Outcome==OrderOutcomeKind.Applied;
            Assert(Split(),"True split lost.");
            ticket.PostOrderResponseValue=null;Assert(!Split(),"Missing native code.");ticket.PostOrderResponseValue=1;
            received.Column=0;Assert(!Split(),"Contradictory destination.");received.Column=1;
            received.OwnCondition.OwnRosterVerified=null;Assert(!Split(),"Missing own roster verification.");
            received.OwnCondition.OwnRosterVerified=true;
            b.Meta.LoadId=f.Meta.LoadId="";Assert(!Split(),"Unidentified observations.");
        });
        run("SR37-11 a 200 response with no local write receipt is not deliverable",()=>
        {
            const string json="""{"model":"gemini-helium-xhigh","choices":[{"finish_reason":"stop","message":{"role":"assistant","content":"ok"}}],"usage":{"prompt_tokens":1,"completion_tokens":1,"total_tokens":2}}""";
            var stub=new ProviderFixture(()=>new(System.Net.HttpStatusCode.OK){Content=new StringContent(json)});
            using var client=new OpenAiStreamingClient(stub);
            var profile=new LlmEndpointProfile{ProviderName="agy-cli",BaseUrl="https://agy-cli.local/v1",Model="gemini-helium-xhigh",
                RequireServedModelMatch=true,Stream=false,MaxRetries=1,MaxOutputTokens=65536};
            var reply=client.CompleteAsync(profile,[new(){Content="offline"}],CancellationToken.None).GetAwaiter().GetResult();
            Assert(!reply.Succeeded && reply.WireMatches==false && reply.FinalTransportStage=="LocalWriteMismatch"
                && reply.RawResponseJson.Length==0 && reply.ToolCalls.Count==0 && !reply.UsageReported,
                "Unproven AGY result released.");
        });
        run("SR37-27 final-batch event receipts reach the next notebook without private tool content",()=>
        {
            var v=FieldView(); var end=FieldView();end.Meta.SandboxFrame++;
            var cmd=new GameActionCommandDto{ActionId="private-action",ActionType="choose_narrative_event",
                Parameters=new(){{"eventGuid","786"},{"choiceIndex","1"}}};
            var res=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderMakeNarrativeEventChoice",OrderResponse="Valid",PostOrderResponse="Valid",
                PostOrderResponseValue=1,OutcomeKind=OrderOutcomeKind.Applied};
            var facts=new FinalBatchObservations();int turn=v.Meta.Turn;
            void Add(long seq)=>facts.Observe(seq,1,turn,"resolve_event",v,new(true,"private-note",[(cmd,res)],end));
            Add(93);
            var got=facts.For(93,end);
            Assert(got.Length==1 && facts.For(94,end).Length==0 && facts.For(93,v).Length==0,
                "Evidence leaked to an unrelated batch or older frame.");
            var (nb,_)=EmpireStrategicMemoryStore.UpdateNotebookWithDiagnostics(null,end,turn,turnNote:"done",
                isEndTurnSummary:true,finalBatch:got);
            string rendered=StrategicNotebookPromptRenderer.RenderForPrompt(JsonSerializer.Deserialize<EmpireStrategicNotebookDto>(
                JsonSerializer.Serialize(nb))!);
            Assert(rendered.Contains("resolve_event eventId=786 choice=1 verified=1") && !rendered.Contains("private-"),
                "Missing or unsafe event receipt.");
            nb.EmpireIndex++;Assert(!StrategicNotebookPromptRenderer.RenderForPrompt(nb).Contains("eventId=786"),"Wrong seat.");
            res.PostOrderResponseValue=null;Add(94);Assert(facts.For(94,end).Length==0,"Missing code confirmed.");
            res.PostOrderResponseValue=1;end.Meta.LoadId="other";Add(95);
            Assert(facts.For(95,end).Length==0,"Load crossing.");
        });
        run("SR37-28 queue native acknowledgement must be explicit before sending a second edit",()=>
        {
            var v=FieldView();v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.SeatObservationSequence=24;v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(24);
            var beforeFrame=v.Meta.SandboxFrame;
            var a=new GameActionCommandDto{ActionId="q1",ActionType="enqueue_technology",
                Parameters=new(){{"technologyName","Technology_Era1_01"},{"atTop","false"}}};
            var b=new GameActionCommandDto{ActionId="q2",ActionType="enqueue_technology",
                Parameters=new(){{"technologyName","Technology_Era1_02"},{"atTop","false"}}};
            var plan=new EditableQueueToolHandler.QueuePlan(true,0,"add",[a,b]);
            foreach(string variant in new[]{"no-post","missing-code","bad-code","error","flag","no-id","bad-frame"})
            {
                a.ActionId=variant=="no-id"?"":"q1";v.Meta.SandboxFrame=variant=="bad-frame"?-1:beforeFrame;
                int sends=0,reads=0;
                Task<GameActionResultDto> Dispatch(GameActionCommandDto c){
                    sends++;
                    return Task.FromResult(new GameActionResultDto{ActionId=c.ActionId,ActionType=c.ActionType,
                        Succeeded=true,OrderType="OrderEnqueueTechnology",OrderResponse="Valid",
                        PostOrderResponse=variant=="no-post"?"":"Valid",
                        PostOrderResponseValue=variant=="missing-code"?null:(byte)(variant=="bad-code"?2:1),
                        FailureCode=variant=="error"?"WrongTarget":null,
                        EngineFailureFlags=variant=="flag"?["Flag"]:null});
                }
                var outcome=EditableQueueToolHandler.ExecuteSteps(v,plan,(_,_)=>Task.CompletedTask,Dispatch,
                    _=>{reads++;return Task.FromResult<EmpireCompleteHumanView?>(v);},default).GetAwaiter().GetResult();
                Assert(!outcome.Succeeded && sends==(variant is "no-id" or "bad-frame"?0:1) &&
                    reads==0 && (sends==0 || outcome.ErrorCode=="PendingOrUnverified"),
                    "Unsafe next edit for "+variant);
            }
        });
        run("SR37-29 construction confirmations distinguish coordinates, non-spatial rows and moved cities",()=>
        {
            var b=FieldView();var f=FieldView();f.Meta.SandboxFrame++;
            foreach(var v in new[]{b,f})
                v.Settlements=[new(){SettlementGuid=736,TileIndex=0,Column=0,Row=0,MainTerritoryIndex=30,Status="City"}];
            var c=f.Settlements[0];
            var row=new QueuedConstructionDto{QueueIndex=0,ConstructionId=7,TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1};
            c.ConstructionQueue.Add(row);
            bool Same()=>EditableQueueToolHandler.ConstructionLocations(b,f,736);
            Assert(Same(),"Non-spatial sentinel lost.");
            row.TargetColumn=1;Assert(!Same(),"Mixed sentinel accepted.");
            row.TargetTileIndex=1;row.TargetRow=0;Assert(Same(),"Consistent spatial row lost.");
            row.TargetRow=1;Assert(!Same(),"Conflicting tile location.");row.TargetRow=0;
            c.Column=c.TileIndex=1;Assert(!Same(),"City moved across frames.");
            c.Column=c.TileIndex=0;c.MainTerritoryIndex++;Assert(!Same(),"Unrelated territory was accepted.");
        });
        run("SR37-30 visible research IDs can skip numbers and locked prerequisites stay distinct",()=>
        {
            var v=FieldView(3); v.Meta.IsAlive=true;v.Meta.WorldSeed=null;v.Meta.BridgeVersion=ArenaRelease.Current;
            var t=v.Technology; t.QueueSource="Simulation.TechnologyQueue";t.QueueObserved=true;t.QueueViewerEmpireIndex=3;
            t.Queue.Clear();t.QueueConstraints=[];t.AllTechnologies.Clear();
            t.AllTechnologies.Add(new(){DefinitionName="Technology_Era1_05",State="Available",IsInQueue=false});
            t.AllTechnologies.Add(new(){DefinitionName="Technology_Era1_07",State="LockedByTechnology",IsInQueue=false});
            t.AllTechnologies.Add(new(){DefinitionName="Technology_Era1_40",State="LockedByEra",IsInQueue=false,IsEraLocked=true});
            var spec=TurnToolCatalog.AllSpecs["research_queue"].OpenAiDefinition;
            string original=JsonSerializer.Serialize(spec);
            string Schema(){
                var parameters=System.Text.Json.Nodes.JsonNode.Parse(original)!["function"]!["parameters"]!.AsObject();
                DynamicActionSchemaPersonalizer.Enrich("research_queue",parameters,v);
                return parameters.ToJsonString();
            }
            var wire=Schema();
            Assert(wire.Contains("Available: Technology_Era1_05") && wire.Contains("Prerequisites required: Technology_Era1_07") &&
                !wire.Contains("Technology_Era1_06") && !wire.Contains("Technology_Era1_40") &&
                JsonSerializer.Serialize(spec)==original,"Invented ID, lost prerequisite or mutated template.");
            t.QueueViewerEmpireIndex=2;Assert(!Schema().Contains("Technology_Era1_05"),"Different player's queue.");
            t.QueueViewerEmpireIndex=3;t.AllTechnologies.Add(t.AllTechnologies[0]);
            Assert(!Schema().Contains("Technology_Era1_05"),"Ambiguous ID emitted.");
            t.AllTechnologies.RemoveAt(3);t.QueueObserved=false;
            Assert(!Schema().Contains("Technology_Era1_05"),"Unavailable queue emitted.");
        });
        run("SR37-21 map read audit only carries same-frame visible page coordinates",()=>
        {
            var v=FieldView();var m=v.Meta;v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[
                new(){TileIndex=0,Column=0,Row=0,TerritoryIndex=10,VisibilityState="LiveVisible",TerrainType="TerrainType_Forest",
                    VisibleArmyGuid=11,ResourceDepositName="private-value"},
                new(){TileIndex=1,Column=1,Row=0,TerritoryIndex=11,VisibilityState="ExploredFogged",TerrainType="hidden-name"}];
            // Build through the actual renderer. A non-final page without
            // the next-page marker is not a map page emitted by the host.
            string label=$"Map E1 T{m.Turn} frame {m.SandboxFrame}";
            const string first="- **(0,0)** [Terr#10]\n",last="- **(1,0)** [Terr#11]";
            Assert(PanelPages.TryRead(first+last,"1",out string page,first.Length,label) &&
                page==$"[{label} page 1/2 | next page=2]\n"+first,"Rendered first map page.");
            string malformed=$"[{label} page 1/2]\n"+first;
            foreach(string bad in new[]{malformed, page.Replace("next page=2","next page=3"),
                page.Replace("1/2","3/2"),page.Replace("1/2","1/1"),page.Replace("1/2","1/2x")})
                Assert(ToolDeliveryProof.Capture(bad,1,m.Turn,v,v,"map_hex")!.MapPage==null,
                    "An invalid header must not produce a page witness.");
            Assert(PanelPages.TryRead(first+last,"2",out string second,first.Length,label) &&
                ToolDeliveryProof.Capture(second,1,m.Turn,v,v,"map_hex")!.MapPage is {Requested:1,Ambiguous:0,Cells.Length:1} end &&
                end.Cells[0].Index==1,"Final page included an unrelated cell.");
            var proof=ToolDeliveryProof.Capture(page,1,m.Turn,v,v,"map_hex")!;
            Assert(proof.MapPage is {Requested:1,Ambiguous:0,Cells.Length:1} &&
                proof.MapPage.Cells[0].Terrain=="TerrainType_Forest" &&
                !JsonSerializer.Serialize(proof).Contains("private-value") && !JsonSerializer.Serialize(proof).Contains("hidden-name"),
                "Contents of an unrelated cell retained.");
            Assert(ToolDeliveryProof.Capture(page,2,m.Turn,v,v,"map_hex")!.MapPage==null &&
                ToolDeliveryProof.Capture(page,1,m.Turn,v,v,"save_notes")!.MapPage==null,"Wrong scope or tool.");
            string alert="- **[LIVE SIMULTANEOUS-TURN ACTIVE BATTLE ALERT]**: Confirm\n  - Telemetry: F\n\n";
            Assert(ToolDeliveryProof.Capture(alert+page,1,m.Turn,v,v,"map_hex")!.MapPage?.Requested==1 &&
                ToolDeliveryProof.Capture(page+"\n"+page,1,m.Turn,v,v,"map_hex")!.MapPage==null,"Lost alert or accepted duplicate map.");
            v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[0]);
            var again=ToolDeliveryProof.Capture(page,1,m.Turn,v,v,"map_hex")!.MapPage;
            Assert(again is {Ambiguous:1,Cells.Length:0},"Duplicate cell was selected.");
        });
        RunSR37Observations(run);
        run("SR37-24 ambiguous battle slots are not suggested as diplomatic contacts",()=>
        {
            var v=FieldView(3);v.Meta.NumberOfMajorEmpires=4;
            const int actor=72;
            v.Diplomacy.KnownMinorFactions.Clear();v.Diplomacy.MajorRelations.Clear();v.Military.VisibleForeignArmies.Clear();
            string Label()=>OfficialEnglishLocalization.FormatEmpireActorLabel(v,actor);
            Assert(Label().Contains("Unidentified faction") && !Label().Contains("72") &&
                Label().Contains("no diplomatic contact"),"Unknown combatant exposed a false diplomatic target.");
            v.Military.VisibleForeignArmies.Add(new(){ArmyGuid=991,OwnerEmpireIndex=actor,IsAnimal=true,IsMinorEmpireArmy=false});
            Assert(Label().Contains("Wildlife"),"Known wildlife class lost.");
            v.Military.VisibleForeignArmies.Clear();
            v.Diplomacy.KnownMinorFactions.Add(new(){MinorEmpireIndex=actor,Name="Known People"});
            Assert(Label().Contains("Minor #72"),"Verified people lost their contact ID.");
        });
    }
}
