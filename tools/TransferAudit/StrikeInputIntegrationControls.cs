using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Recording;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Every file below is synthetic. Keep the comparison endpoint in memory
    // and use the production request and reply checks even in this fixture.
    private sealed record StrikeExercise(string Input,string Output);
    private Trial(StrikeExercise fixture):this(fixture.Input,fixture.Output)
    {
        var data=JsonNode.Parse(m.GetRawText())!;
        data["RedactedConfig"]!["DefaultModelProfile"]!["BaseUrl"]=RequiredXsEndpoint;
        m=JsonSerializer.SerializeToElement(data);
    }

    static void StrikeInputIntegrationControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> edit,string output)
    {
        const string game="synthetic-sky",load="synthetic-load",run="exercise-strike",id="fixture-strike";
        const string receipt="00000000000000000000000000000012",action="missile_strike",tool="air_command";
        const string phase="Interactive",code="OperationUnavailable",kind="PreFlightValidation";
        const string reason="ERROR [OperationUnavailable]: Choose a currently visible destination or a visible target from your own map.";
        const string body=reason+"\nNo order sent. Check map_hex(x,y) for LiveVisible before striking.";
        const string seat="turns/turn_0005/empire_1/",pageFile="preflight/action_views/T0005_E1_C0001_S00.json.gz";
        const string ticketFile=seat+"execution_subphase_01.json",requestFile=seat+"call_01_request.json";
        const string replyFile=seat+"call_01_raw_response.json",openingFile=seat+"human_view.json.gz";
        const string operatorFile="operator_control/turn_0005.json";
        const string mode="EqualBudgetResearch",system="Synthetic offline exercise";
        const long first=4_294_967_350L;
        const int max=393216,limit=570784,window=1000000;
        static DateTimeOffset At(int n)=>DateTimeOffset.UnixEpoch.AddDays(10).AddSeconds(n);
        static J Data(object value)=>JsonSerializer.SerializeToElement(value);
        static byte[] Bytes(J value)=>Encoding.UTF8.GetBytes(value.GetRawText());
        static string Hash(byte[] value)=>Digest(value).ToLowerInvariant();
        var args=JsonSerializer.Serialize(new{op=action,squadronId="71",units="81",x=2,y=0});
        var digest=ToolDigest(id,tool,args);
        var parameters=new{squadronGuid="71",unitGuid="81",tileIndex="2"};
        var text=new{type="string"};var integer=new{type="integer"};
        var schema=new{type="object",properties=new{op=text,squadronId=text,units=text,x=integer,y=integer},
            required=new[]{"op","squadronId","units","x","y"},additionalProperties=false};
        var request=Data(new{model=RelayModel,stream=false,parallel_tool_calls=true,reasoning_effort="max",
            thinking=new{type="enabled"},max_tokens=max,
            messages=new[]{new{role="system",content=system},new{role="user",content="# [L2] Turn 5 Empire #1"}},
            tools=new[]{new{type="function",function=new{name=tool,parameters=schema}}}});
        var bytes=Bytes(request);
        int chars=request.P("tools").GetRawText().Length;
        var reply=Data(new{model=RelayModel,usage=new{prompt_tokens=190,completion_tokens=40,total_tokens=230},
            choices=new[]{new{finish_reason="tool_calls",message=new{role="assistant",
                tool_calls=new[]{new{id,type="function",function=new{name=tool,arguments=args}}}}}}});
        var manifest=Data(new{RunId=run,GameId=game,LastLoadId=load,Status="Paused",PluginVersion="0.6.20",
            NumberOfMajorEmpires=4,WorldWidth=3,WorldHeight=1,WorldWrap=true,ActionViewEncoding=ActionPageCodec.EncodingName,
            RedactedConfig=new{CompactActionViews=true,RequireModelDecisions=true,PlayerRoundsPerTurn=10,TacticalWakeUpRounds=5,
                DefaultModelProfile=new{ProviderName="XS",Model=RelayModel,RequireServedModelMatch=true,Stream=false,
                    ReasoningEffort="max",MaxOutputTokens=max,ParallelToolCalls=true},
                ContextBudget=new{ContextWindowTokens=window,EqualBudgetResearchMode=true,EnableHighCapacityPromptBudget=true,
                    OutputReserveTokens=max,TargetContextUtilizationRatio=0.9m,SystemAndToolSchemaReserveTokens=36000}}});
        var call=Data(new{Turn=5,EmpireIndex=1,CallSequence=1,SubPhase=1,SubPhaseIndex=1,Round=1,CallIndexWithinTurn=1,
            PhaseKind=phase,TimestampUtc=At(4),TotalElapsedMs=1000,Attempts=1,Succeeded=true,ParseSucceeded=true,
            StreamRequested=false,SseChunkCount=0,WireMatches=true,RequestedModel=RelayModel,ServedModel=RelayModel,
            FinishReason="tool_calls",HttpStatusCode=200,OutputCapExceeded=false,UsageReported=true,
            PromptUsageReported=true,CompletionUsageReported=true,PromptTokens=190,CompletionTokens=40,TotalTokens=230,
            ReasoningEffort="max",MaxOutputTokens=max,ParallelToolCallsWireSent=true,RequestSha256=Digest(bytes),
            CommandCount=1,ActiveToolCount=1,ActiveTools=new[]{tool},ExcludedTools=new{},ReturnedToolDigests=new[]{digest},
            SystemChars=system.Length,ToolSchemaChars=chars,EstimatedSystemAndToolTokens=(system.Length*10+29)/30+(chars*2+4)/5,
            EffectiveInputBudgetTokens=limit,EffectiveInputTokenCap=limit,EffectiveOutputReserveTokens=max,
            ConfiguredContextWindowTokens=window,ConfiguredTargetUtilizationRatio=0.9m,BudgetMode=mode,
            BudgetCheck=new{Enforced=true,Mode=mode,InputLimit=limit,OutputReserve=max,ContextWindow=window,ActualInput=190,
                CandidateUtf8Bytes=bytes.Length,EstimatedInputTokens=(bytes.Length*2+4)/5},
            DecisionView=new{Schema=1,Turn=5,Seat=1,Frame=24,SeatObservation=first,CapturedAtUtc=At(1)}});
        var result=new{ActionId=id,ActionType=action,Succeeded=false,IsTimeout=false,OrderType=kind,OrderResponse=code,
            OutcomeKind=0,Message=reason};
        var original=Data(new{Turn=5,EmpireIndex=1,Round=1,SubPhase=1,SubPhaseIndex=1,PhaseKind=phase,
            ReceiptId=receipt,ToolCallId=id,Request=new{ExpectedTurn=5,
                Commands=new[]{new{ActionId=id,ActionType=action,Parameters=parameters}}},
            Response=new{Turn=5,EmpireIndex=1,TotalCommands=1,SucceededCount=0,FailedCount=1,Results=new[]{result}}});
        var order=Data(new{Turn=5,EmpireIndex=1,Round=1,SubPhase=1,SubPhaseIndex=1,PhaseKind=phase,
            ReceiptId=receipt,ToolCallId=id,ActionId=id,ActionType=action,Parameters=parameters,TimestampUtc=At(7),
            OrderType=kind,OrderResponse=code,Succeeded=false,IsTimeout=false,Outcome="Rejected",Message=reason});

        J Page(long number,int second,string state)=>Data(new{
            Meta=new{Turn=5,EmpireIndex=1,EmpireGuid=19,GameId=game,LoadId=load,NumberOfMajorEmpires=4,IsAlive=true,
                IsReady=false,BridgeVersion="0.6.20",WorldWidth=3,WorldHeight=1,WorldWrap=true,SandboxFrame=24,
                SeatObservationSequence=number,ObservationSequence=number+32,CapturedAtUtc=At(second)},
            DiagnosticsWarnings=Array.Empty<string>(),UnavailableSections=Array.Empty<string>(),Settlements=Array.Empty<object>(),
            Military=new{OwnArmies=Array.Empty<object>(),OwnSquadrons=new[]{
                new{SquadronGuid=71,OwnerEmpireIndex=1,TileIndex=0,Column=0,Row=0,OwnRosterVerified=true,UnitCount=1,
                    Units=new[]{new{UnitGuid=81}}},
                new{SquadronGuid=72,OwnerEmpireIndex=1,TileIndex=1,Column=1,Row=0,OwnRosterVerified=true,UnitCount=1,
                    Units=new[]{new{UnitGuid=82}}}}},
            Map=new{HexTilesIncluded=true,TotalWorldTiles=3,ExploredTileCount=3,VisibleTileCount=2,DetectedTileCount=state=="Detected"?1:0,
                ExploredTerritories=Array.Empty<object>(),ExploredHexTiles=new[]{
                    new{TileIndex=0,Column=0,Row=0,VisibleSquadronGuid=71,VisibilityState="LiveVisible"},
                    new{TileIndex=1,Column=1,Row=0,VisibleSquadronGuid=72,VisibilityState="LiveVisible"},
                    new{TileIndex=2,Column=2,Row=0,VisibleSquadronGuid=0,VisibilityState=state}}}});
        var opening=Bytes(Page(first,1,"Detected"));
        var control=Data(new{GameId=game,LoadId=load,RunId=run,Turn=5,SandboxFrame=24,BarrierEnabled=true,
            Control=new[]{new{EmpireIndex=1,IsAlive=true,IsLlmControlled=true}},
            ArchiveSeatSha256=new[]{new{Seat=1,Sha256=Hash(opening)}},
            MetricOpening=new{Turn=5,Frame=24,Empires=new[]{new{EmpireIndex=1,IsAlive=true,IsReady=false,CityCount=0,
                ExploredTileCount=3,VisibleTileCount=2}}}});
        string root=Path.Combine(output,".strike-"+Guid.NewGuid().ToString("N"));
        Require(!Path.Exists(root),"Strike exercise path occupied");
        var fixture=new StrikeExercise(Path.Combine(root,"input"),Path.Combine(root,"reports"));
        string PathOf(string relative)=>Path.Combine(fixture.Input,relative);
        string[] folders=["","turns","turns/turn_0005",seat,"operator_control","preflight","preflight/action_views"];
        string[] files=["match_manifest.json","scenario_reference.json","llm_calls.jsonl","tool_calls.jsonl","action_audit.jsonl",
            requestFile,replyFile,operatorFile,openingFile,ticketFile,pageFile];
        void Save(string name,J value)=>File.WriteAllText(PathOf(name),value.GetRawText()+"\n");

        void Case(string label,string? expected=null)
        {
            long observed=label=="decision-reused"?first:first+1;
            int second=label switch{"decision-reused"=>1,"during-request"=>3,_=>6};
            string state=label=="detected"?"Detected":"ExploredFogged";
            var view=Page(observed,second,state);
            // Reseal substitutions so the identity checks must do the work.
            view=label switch{
                "parallel-read"=>Page(observed+1,second,"Detected"),
                "other-owner"=>edit(view,n=>n["Meta"]!["EmpireGuid"]=20),
                "wrong-wrap"=>edit(view,n=>n["Meta"]!["WorldWrap"]=false),
                "wrong-load"=>edit(view,n=>n["Meta"]!["LoadId"]="foreign"),
                "shared-unit"=>edit(view,n=>n["Military"]!["OwnSquadrons"]![1]!["Units"]![0]!["UnitGuid"]=81),
                _=>view};
            var raw=Bytes(view);
            var packed=ActionPageCodec.Encode(raw);
            var row=Data(new{ToolCallId=id,ToolName=tool,ArgumentsJson=args,Turn=5,EmpireIndex=1,Round=1,ProviderCallSequence=1,
                ReceiptId=receipt,OrderRows=1,TimestampUtc=At(8),Succeeded=false,PendingVerification=false,VerifiedActions=0,
                IsEndTurnGate=false,ErrorCode=code,StateDiffSummary=reason,
                PreflightInput=new{Schema=1,Slot=0,ActionType=action,ToolDigest=digest,RelativePath=pageFile,
                    Bytes=raw.Length,Sha256=Hash(raw),packed.Storage.StoredBytes,packed.Storage.StoredSha256},
                Delivery=new{Schema=1,BodyChars=body.Length,BodySha256=Digest(body),InputFrame=24,ReturnedFrame=24,
                    InputObservation=observed,ReturnedObservation=observed,InputCapturedAtUtc=At(second),ReturnedCapturedAtUtc=At(second)},
                Observation=new{Turn=5,EmpireIndex=1,GameId=game,LoadId=load,InputFrame=24,ActionIds=new[]{id},
                    Input=new{UnavailableSections=Array.Empty<string>(),Selections=new object?[]{null}}}});
            if(label=="legacy")row=edit(row,n=>n.AsObject().Remove("PreflightInput"));
            if(label=="logical-hash")row=edit(row,n=>n["PreflightInput"]!["Sha256"]=Hash(opening));
            Save("tool_calls.jsonl",row);
            File.WriteAllBytes(PathOf(pageFile),label=="truncated"?packed.Data[..^1]:packed.Data);
            var provider=label=="unmarked"?edit(call,n=>n.AsObject().Remove("DecisionView")):call;
            var envelope=label=="wrong-usage"?edit(reply,n=>n["usage"]!["total_tokens"]=231):reply;
            if(label is "transport-v1" or "transport-extra-status"){
                provider=edit(call,n=>{
                    n["TransportTraceVersion"]=1;
                    n["RequestId"]="synthetic-request";
                    n["PriorRetries"]=new JsonArray();
                    n["PriorHttpStatuses"]=label=="transport-extra-status"?new JsonArray(429):new JsonArray();
                    n["PriorConnectionFailures"]=new JsonObject();
                    n["FinalTransportStage"]="";
                    n["RelativePromptPath"]=seat+"call_01_prompt.md";
                    n["RelativeResponsePath"]=seat+"call_01_response.txt";
                    n["RelativeReasoningPath"]=seat+"call_01_reasoning.md";
                });
                envelope=edit(reply,n=>{
                    n["request_id"]="synthetic-request";
                    n["id"]="synthetic-response";
                });
            }
            Save("llm_calls.jsonl",provider);
            Save(replyFile,envelope);
            Save("action_audit.jsonl",label=="phase"?edit(order,n=>n["SubPhase"]=2):order);
            if(label=="missing-original")File.Delete(PathOf(ticketFile));
            else Save(ticketFile,label switch{
                "different-message"=>edit(original,n=>n["Response"]!["Results"]![0]!["Message"]=reason+" Changed"),
                "different-command"=>edit(original,n=>n["Request"]!["Commands"]![0]!["Parameters"]!["tileIndex"]="1"),
                "phase"=>edit(original,n=>n["SubPhase"]=2),
                _=>original});

            var trial=new Trial(fixture);
            trial.CompareOpening();
            trial.CompareMessages();
            var checksBefore=trial.checks.ToArray();
            var marked=trial.executionRequired;
            var verified=trial.executionVerified;
            int images=trial.decisionImages.Count,seen=trial.fieldViews.Count;
            var before=trial.ReceiptWindowReport();
            var after=Data(trial.WithPreflightInputs(before));
            var report=after.P("PreflightInputs");
            int matches=expected==null?0:1;
            bool outcome=label=="legacy"?after.GetRawText()==Data(before).GetRawText():
                report.B("DiagnosticOnly") && report.I("Declared")==1 && report.I("Matched")==matches &&
                report.I("Unbound")==1-matches && report.I("ExploredFogged")== (expected=="ExploredFogged"?1:0) &&
                report.I("Detected")== (expected=="Detected"?1:0) && report.I("LiveVisible")==0 &&
                report.I("ExecutionCredit")==0 && report.I("DeliveryCredit")==0 && report.I("ScoreCredit")==0 &&
                !report.GetRawText().Contains(id,StringComparison.Ordinal) && !report.GetRawText().Contains(receipt,StringComparison.Ordinal);
            if(expected!=null || label=="transport-extra-status")
            {
                var coverage=report.P("Coverage");
                outcome=outcome && coverage.I("RecordedRefusalRows")==1 && coverage.I("WithDeclaration")==1 &&
                    coverage.I("WithoutDeclaration")==0 && coverage.I("UnresolvedRows")==0 && coverage.I("OtherDeclarations")==0;
            }
            verify(outcome && marked==1 && verified==(label is "missing-original" or "different-command"?0:1) &&
                trial.executionRequired==marked && trial.executionVerified==verified && trial.executionPairs.Count==marked &&
                trial.checks.SequenceEqual(checksBefore) && trial.decisionImages.Count==images && trial.fieldViews.Count==seen &&
                trial.views.Length==0 && trial.checks.Any(c=>c.Stage=="ArgumentSchema" && c.Status=="Match") &&
                trial.checks.Any(c=>c.Stage=="FeedbackInRequest" && c.Status=="NoFollowingRequest") &&
                trial.wireMeasures.GetValueOrDefault(1)?.Binding==(label is "wrong-usage" or "transport-extra-status"?"NoVerifiedXsResponse":"Bound"),
                "317.preflight-integration."+label);
        }

        try
        {
            foreach(var folder in folders)Directory.CreateDirectory(PathOf(folder));
            Save("match_manifest.json",manifest);
            Save("scenario_reference.json",Data(new{GameId=game,LoadId=load}));
            Save(operatorFile,control);
            File.WriteAllBytes(PathOf(openingFile),ActionPageCodec.Encode(opening).Data);
            File.WriteAllBytes(PathOf(requestFile),bytes);
            Case("fogged","ExploredFogged");
            Case("detected","Detected");
            Case("transport-v1","ExploredFogged");
            Case("transport-extra-status");
            foreach(var label in new[]{"legacy","missing-original","different-message","different-command","phase",
                "wrong-usage","unmarked","parallel-read","decision-reused","during-request","other-owner",
                "wrong-wrap","wrong-load","shared-unit","logical-hash","truncated"})Case(label);
        }
        finally
        {
            foreach(var file in files)File.Delete(PathOf(file));
            foreach(var folder in folders.Reverse())
                if(Directory.Exists(PathOf(folder)))Directory.Delete(PathOf(folder));
            if(Directory.Exists(root))Directory.Delete(root);
        }
    }
}
