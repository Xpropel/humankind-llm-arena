using System.Security.Cryptography;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.Recording;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPreflightCapture317Tests(Action<string,Action> run)
    {
        const string code="OperationUnavailable";
        const string request="""{"model":"synthetic","messages":[{"role":"user","content":"test"}]}""";
        const string index="action_view_index.jsonl";
        const string preflight="preflight/action_views";
        static string Digest(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        static EmpireCompleteHumanView Page()
        {
            var page=FieldView();
            var m=page.Meta;
            m.BridgeVersion="0.6.20";m.IsAlive=true;m.IsReady=false;m.EmpireGuid=44;m.WorldSeed=null;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddDays(8);
            m.SeatObservationSequence=8;m.ObservationSequence=39;
            page.Map.DetectedTileCount=2;
            page.Military.OwnArmies.Clear();
            page.Military.VisibleForeignArmies.Clear();
            foreach(var sq in page.Military.OwnSquadrons)sq.SquadronState="Idle";
            page.Military.OwnSquadrons[1].Units[0].OwnAbilityTags=["MissileStrike","NuclearStrike"];
            page.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            PlayerViewBoundary.Check(page,m.EmpireIndex,m.GameId,m.Turn);
            return page;
        }

        void Fixture(string mode,string op,bool publish,int slot)
        {
            var root=Directory.CreateTempSubdirectory("preflight317-");
            try
            {
                bool packed=mode!="plain";
                var config=new ArenaMatchConfig{RunsOutputDirectory=root.FullName,RunName="preflight",EmpireCount=4,
                    CompactActionViews=packed,DefaultModelProfile=new(){ProviderName="fixture",Model="synthetic"}};
                var log=new MatchTelemetryRecorder(config);
                string At(string name)=>Path.Combine(log.RunDirectory,name);
                if(packed)
                {
                    log.EnablePackedActionViews();
                    File.WriteAllText(At("scenario_reference.json"),"""{"GameId":"unit-test","LoadId":"current"}""");
                }
                var page=Page();var m=page.Meta;
                log.UpdateGameMetadata(new(){IsInGame=true,GameId=m.GameId,LoadId=m.LoadId,Turn=m.Turn,
                    PluginVersion=m.BridgeVersion,WorldWidth=m.WorldWidth,WorldHeight=m.WorldHeight,WorldWrap=m.WorldWrap,
                    NumberOfMajorEmpires=m.NumberOfMajorEmpires,SandboxFrame=m.SandboxFrame});
                var wire=new ScriptedObservations();
                using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
                bridge.BindLiveMatch(new(){IsInGame=true,GameId=m.GameId,LoadId=m.LoadId,PluginVersion=m.BridgeVersion,
                    Turn=m.Turn,NumberOfMajorEmpires=m.NumberOfMajorEmpires});
                bridge.BindPlayerTurn(m.Turn);
                var ctx=new ToolSessionContext(m.Turn,m.EmpireIndex,config,bridge,null!,log){CurrentRoundIndex=1};
                var call=new LlmToolCall{Id="fixture-final",Name="air_command",ArgumentsJson=JsonSerializer.Serialize(
                    new{op,squadronId=op=="air_strike"?"700":"701",units=op=="air_strike"?"71,72":"73",
                        x=mode=="unknown"?4:3,y=0})};
                var first=new LlmToolCall{Id="fixture-first",Name="view_panel",ArgumentsJson="""{"tab":"military"}"""};
                var reply=new LlmStreamCallResult
                {
                    RequestedModel="synthetic",ServedModel="synthetic",MaxOutputTokens=config.DefaultModelProfile.MaxOutputTokens,
                    ReasoningEffort=config.DefaultModelProfile.ReasoningEffort,Succeeded=true,StreamRequested=false,
                    HttpStatusCode=200,Attempts=1,TotalElapsedMs=200,WireMatches=true,FinishReason="tool_calls",RequestPayloadJson=request,
                    ToolCalls=slot==1?[first,call]:[call],DecisionCandidate=MatchTelemetryRecorder.DecisionPoint.Capture(ctx,page,page,1,false)
                };
                var source=log.RecordLlmCall(m.Turn,1,1,m.EmpireIndex,"E1","sample",1,"sys","test",reply,
                    new ParsedTurnDecision{ParseSucceeded=true},palette:new(){ActiveToolNames=["view_panel","air_command"]},
                    round:1,subPhaseIndex:1,phaseKind:"Interactive");
                Assert(source.DecisionView is {SeatObservation:8} && source.CallSequence==1 && source.WireMatches==true,
                    "The synthetic provider input was not bound.");
                var history=EmpireTurnToolSession.SanitizeToolCallsForHistory(reply.ToolCalls);
                var batch=new ToolDeliveryProof.FirstPanelFailure.Batch(history);
                var feedback=new Dictionary<string,string>();
                if(slot==1)feedback.Add(first.Id,"Earlier result");
                // The provider saw an earlier observation in the same frame.
                if(mode!="repeat read")
                {
                    m.CapturedAtUtc=mode=="prior read"?source.TimestampUtc.AddTicks(-1):source.TimestampUtc.AddTicks(1);
                    m.SeatObservationSequence=9;m.ObservationSequence=40;
                }
                var result=new SimulationOrderToolHandler().ExecuteAsync(ctx,call,TurnToolCatalog.AllSpecs[call.Name],
                    TurnToolCatalog.ParseArgumentsToStringMap(call.Name,call.ArgumentsJson),page,default).GetAwaiter().GetResult();
                const string note="\nNo order sent. Check map_hex(x,y) for LiveVisible before striking.";
                Assert(result.Feedback==result.AuditedActions.Single().Res.Message+(mode=="unknown"?"":note),
                    "The preflight and its signed sight reminder diverged.");
                if(mode=="extra reminder")result=result with {Feedback=result.Feedback+note};
                if(mode=="missing reminder")result=result with {Feedback=result.AuditedActions.Single().Res.Message};
                var checkedRefusal=log.CheckPreflightRefusal(ctx,call,page,result);
                if(mode=="alert")result=result.PrependReadAlert("- Synthetic simultaneous turn notice");
                bool fresh=true;
                result=EmpireTurnToolSession.FinalizeSequentialToolView(ctx,false,page,result,ref fresh).Outcome;
                Assert(!result.Succeeded && result.ErrorCode==code && result.AuditedActions.Count==1 &&
                    result.AuditedActions[0].Res.OrderType=="PreFlightValidation" &&
                    result.AuditedActions[0].Res.OrderResponse==code && ReferenceEquals(result.UpdatedView,page) &&
                    wire.Requests.Count==0 && ctx.NeedsFreshViewBeforeNextMutation && !fresh,"Unexpected preflight dispatch.");
                string body=EmpireTurnToolSession.FramePlayerPanel(call,page,result.Feedback);
                feedback.Add(call.Id,body);
                var row=new ToolCallAuditLine{Turn=m.Turn,EmpireIndex=m.EmpireIndex,Round=1,ProviderCallSequence=source.CallSequence,
                    ToolCallId=call.Id,ToolName=call.Name,ArgumentsJson=call.ArgumentsJson,ErrorCode=code,TargetKey=result.TargetKey,
                    Delivery=ToolDeliveryProof.Capture(body,m.EmpireIndex,m.Turn,page,result.UpdatedView,call.Name,call.ArgumentsJson,
                        action:call.Id),Observation=PlayerOrderObservation.Capture(m.EmpireIndex,m.Turn,page,result)};
                string rel=FormattableString.Invariant($"preflight/action_views/T0127_E1_C0001_S{slot:D2}.json.gz");
                string path=At(rel);
                var ticket=result.AuditedActions[0].Res;
                switch(mode)
                {
                    case "seat":m.EmpireIndex=0;break;
                    case "load":m.LoadId="other";break;
                    case "game":m.GameId="other";break;
                    case "seed":m.WorldSeed=1;break;
                    case "view":page.Map.ExploredHexTiles[3].VisibilityState="LiveVisible";break;
                    case "unsafe":page.Map.ExploredHexTiles[3].VisibilityState="GodOmniscient";break;
                    case "incomplete":page.UnavailableSections.Add("Domain9.Military");break;
                    case "mutable":
                        var tile=page.Map.ExploredHexTiles[3];
                        tile.VisibilityState=tile.VisibilityState=="ExploredFogged"?"Detected":"ExploredFogged";
                        break;
                    case "no anchor":source.DecisionView=null;break;
                    case "too fast":source.TotalElapsedMs=double.MaxValue;break;
                    case "clock":m.SeatObservationSequence++;break;
                    case "returned":row.Delivery=row.Delivery! with {ReturnedObservation=10};break;
                    case "timestamp":row.Delivery=row.Delivery! with {InputCapturedAtUtc=m.CapturedAtUtc.AddTicks(1)};break;
                    case "other page":result=result with {UpdatedView=Page()};break;
                    case "other slot":history.Reverse();break;
                    case "ambiguous":history[0].Id=call.Id;break;
                    case "prefix":feedback.Remove(first.Id);break;
                    case "provider":source.WireMatches=false;break;
                    case "batch":Array.Reverse(source.ReturnedToolDigests!);break;
                    case "origin":row.ProviderCallSequence++;break;
                    case "decision":source.DecisionView=source.DecisionView! with {SeatObservation=10};break;
                    case "wake":source.SubPhaseIndex=2;break;
                    case "name":row.ToolName="army_action";break;
                    case "arguments":row.ArgumentsJson="{}";break;
                    case "command":result.AuditedActions[0].Cmd.Parameters["tileIndex"]="0";break;
                    case "extra":result.AuditedActions.Add(result.AuditedActions[0]);break;
                    case "refresh":ctx.MarkRefreshFailed();break;
                    case "reason":ticket.Message+=" Changed";break;
                    case "engine":ticket.PostOrderResponse="Invalid";break;
                    case "other rejection":ticket.OrderType="OrderNuclearStrike";break;
                    case "timeout":ticket.IsTimeout=true;break;
                    case "pending":row.PendingVerification=true;break;
                    case "body":row.Delivery=row.Delivery! with {BodySha256=new string('0',64)};break;
                    case "observation":row.Observation=row.Observation! with {ReturnedFrame=m.SandboxFrame};break;
                    case "raw alert":
                        result=result with {Feedback="Unbound notice\n\n"+body};
                        feedback[call.Id]=result.Feedback;
                        row.Delivery=ToolDeliveryProof.Capture(result.Feedback,m.EmpireIndex,m.Turn,page,page);
                        break;
                    case "collision":Directory.CreateDirectory(At(preflight));File.WriteAllText(path,"reserved");break;
                    case "sibling":Directory.CreateDirectory(At(preflight));File.WriteAllText(path[..^3],"reserved");break;
                    case "blocked":File.WriteAllText(At("preflight"),"reserved");break;
                }
                string before=JsonSerializer.Serialize(row);
                var signed=JsonSerializer.Serialize(source);
                var original=JsonSerializer.Serialize(result);
                bool needsRefresh=ctx.NeedsFreshViewBeforeNextMutation;
                log.CapturePreflightInput(ctx,source,batch,call,page,result,row,feedback,checkedRefusal);
                Assert(!before.Contains("PreflightInput",StringComparison.Ordinal) &&
                    JsonSerializer.Serialize(JsonSerializer.Deserialize<ToolCallAuditLine>(before))==before &&
                    row.PreflightInput.HasValue==publish && !File.Exists(At(index)) && !Directory.Exists(At("action_views")) &&
                    !File.Exists(At("action_view_index.pending")) && JsonSerializer.Serialize(source)==signed &&
                    JsonSerializer.Serialize(result)==original && wire.Requests.Count==0 && ctx.NeedsFreshViewBeforeNextMutation==needsRefresh,
                    "The optional archive changed the provider, player, rejection or action journal for "+mode);
                if(publish)
                {
                    var field=row.PreflightInput!.Value;
                    var raw=JsonSerializer.SerializeToUtf8Bytes(page,PlayerArchiveJson.Write);
                    var gzip=File.ReadAllBytes(path);
                    Assert(field.EnumerateObject().Count()==9 && field.GetProperty("Schema").GetInt32()==1 &&
                        field.GetProperty("Slot").GetInt32()==slot && field.GetProperty("ActionType").GetString()==op &&
                        field.GetProperty("RelativePath").GetString()==rel &&
                        field.GetProperty("ToolDigest").GetString()==source.ReturnedToolDigests![slot] &&
                        field.GetProperty("Bytes").GetInt32()==raw.Length && field.GetProperty("Sha256").GetString()==Digest(raw) &&
                        field.GetProperty("StoredBytes").GetInt32()==gzip.Length &&
                        field.GetProperty("StoredSha256").GetString()==Digest(gzip) &&
                        raw.SequenceEqual(ActionPageCodec.Read(path,new(gzip.Length,Digest(gzip)),raw.Length,Digest(raw))),
                        "The page did not retain the exact tool input.");
                }
                else
                {
                    Assert(before==JsonSerializer.Serialize(row) &&
                        (mode=="collision"?File.ReadAllText(path)=="reserved":!File.Exists(path)) &&
                        (mode!="sibling" || File.ReadAllText(path[..^3])=="reserved") &&
                        (mode!="blocked" || File.ReadAllText(At("preflight"))=="reserved"),
                        "An unbound input was published or a reserved name overwritten.");
                }
                if(!publish && mode is not ("plain" or "blocked" or "collision" or "sibling"))return;
                log.CommitTool(row,result.AuditedActions,1,"Interactive");
                var committed=JsonSerializer.Deserialize<ToolCallAuditLine>(File.ReadLines(At("tool_calls.jsonl")).Single())!;
                var rejected=JsonSerializer.Deserialize<ActionAuditLine>(File.ReadLines(At("action_audit.jsonl")).Single())!;
                Assert(committed.PreflightInput?.GetRawText()==row.PreflightInput?.GetRawText() &&
                    !committed.Succeeded && committed.ErrorCode==code && committed.VerifiedActions==0 &&
                    committed.OrderRows==1 && committed.ReceiptId!=null && committed.ReceiptId==rejected.ReceiptId &&
                    rejected.Outcome=="Rejected" && rejected.OrderType=="PreFlightValidation" &&
                    rejected.OrderResponse==code && rejected.Message==ticket.Message && !File.Exists(At(index)) &&
                    File.ReadLines(At("llm_calls.jsonl")).Count()==1 && wire.Requests.Count==0 &&
                    !Directory.EnumerateFiles(log.RunDirectory,"*.tmp",SearchOption.AllDirectories).Any(),
                    "The original tool commit or its single local rejection changed.");
            }
            finally
            {
                if(root.Parent?.FullName!=Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())) ||
                    !root.Name.StartsWith("preflight317-",StringComparison.Ordinal) || root.LinkTarget!=null)
                    throw new InvalidDataException("Unexpected preflight fixture root.");
                root.Delete(true);
            }
        }

        run("PreflightCapture317 recording reserve",()=>
        {
            const long cap=100*RecordingSpace.GiB;
            var full=new RecordingSpace.Capacity(10*RecordingSpace.GiB,cap);
            var room=new RecordingSpace.Capacity(10*RecordingSpace.GiB+65536+24,cap);
            Assert(!MatchTelemetryRecorder.RoomForPreflight(null,24) &&
                !MatchTelemetryRecorder.RoomForPreflight(new(-1,cap),24) &&
                !MatchTelemetryRecorder.RoomForPreflight(full,24) &&
                !MatchTelemetryRecorder.RoomForPreflight(room,0) &&
                !MatchTelemetryRecorder.RoomForPreflight(room,25) &&
                MatchTelemetryRecorder.RoomForPreflight(room,24),"Insufficient headroom for an optional player page.");
        });
        foreach(string op in new[]{"air_strike","missile_strike","nuclear_strike"})
            run("PreflightCapture317 exact input for "+op,()=>Fixture("bound",op,true,op=="air_strike"?0:1));
        run("PreflightCapture317 authenticated leading notice",()=>Fixture("alert","nuclear_strike",true,1));
        run("PreflightCapture317 unknown cell without a sight reminder",()=>Fixture("unknown","nuclear_strike",true,1));
        foreach(string test in new[]{"plain","seat","load","game","seed","view","unsafe","incomplete","clock","returned",
            "timestamp","other page","other slot","ambiguous","prefix","provider","batch","origin","decision","wake",
            "name","arguments","command","extra","refresh","reason","engine","other rejection","timeout","pending",
            "body","observation","raw alert","extra reminder","missing reminder","collision","sibling","blocked",
            "mutable","no anchor","prior read","repeat read","too fast"})
            run("PreflightCapture317 refuses "+test,()=>Fixture(test,"nuclear_strike",false,1));
    }
}
