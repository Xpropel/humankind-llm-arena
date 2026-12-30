using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Moves=HumankindArena.Orchestrator.EmpireTurnToolSession;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void MoveSegmentControls280(Action<string,Action> run)
    {
        // Same synthetic signed body in the host and TransferAudit controls. No file hand-off.
        const string prefix="Army `44` now at `(2,1)` in Terr#3 (MP=`1.0/4.0` (`25%`) [Observed MP 2 -> 1. "+
            "Base terrain costs alone may differ from the actual path. Check map_route before movement.], "+
            "MultiTurnGoTo=`(8,1)`, NewlyRevealedHexes=`+0`, LiveCuriosityPins=`0`) "+
            "Destination (8,1) remains active. Arrival is unconfirmed. ";
        const string end="\nOwn order 44 | F20 (1,1) MP 2/4, no prior target | F25 (2,1) MP 1/4 | "+
            "selected (8,1) active. Arrival unconfirmed. Continue action unavailable now.";
        const string lead=prefix+"Check military for progress without resending. Recheck after moves.";
        const string sent="SUCCESS: "+lead+end;
        const string tick="\n\n[T61 E1 turn response 10/80] 71 response(s) left including this one.";
        const string warning=" The previous request used at least 70% of the local input estimate limit. "+
            "Earlier reasoning and tool history count toward this limit. Prioritize outstanding decisions, "+
            "keep follow-ups focused, and use end_turn when ready. A long session can pause before you use every response.";


        const string id="go",key="00000000000000000000000000000019";
        const string args="""{"armyId":"44","x":8,"y":1,"maxTurns":2}""";
        const string prior="\n\n[T61 E1 turn response 9/80] 72 response(s) left including this one.";
        var profile=new LlmEndpointProfile{ProviderName="XS",Model="deepseek-v4.1-flash-1214",ReasoningEffort="max",
            MaxOutputTokens=393216,RequireServedModelMatch=true,Stream=false,ParallelToolCalls=true};
        var policy=PromptBudgetPolicy.FromExplicitEffectiveInputTokens(570784);
        var limits=new Moves.SessionBudgetResolution(policy,393216,570784,"EqualBudgetResearch");
        object[] tools=new[]{"map_route","move_army","view_panel"}.Select(n=>TurnToolCatalog.AllSpecs[n].OpenAiDefinition).ToArray();
        var before=FieldView(1);var after=FieldView(1);
        void Set(EmpireCompleteHumanView v,int frame)
        {
            var m=v.Meta;m.GameId="g";m.LoadId="l";m.EmpireIndex=1;m.Turn=61;m.SandboxFrame=frame;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame);m.SeatObservationSequence=frame;
            m.IsAlive=true;m.WorldSeed=null;m.BridgeVersion="0.6.20";v.UnavailableSections=[];
            v.Military.ActiveBattles.Clear();v.Meta.MandatoryTurnBlockers.Clear();
        }
        Set(before,20);Set(after,25);
        LlmToolCall first=new(){Id="probe",Name="map_route"},last=new(){Id=id,Name="move_army",ArgumentsJson=args};
        LlmStreamCallResult batch=new(){ToolCalls=[first,last]};
        LlmCallAuditRecord Audit(int n,string json,int count)
        {
            var b=RequestBudgetCheck.Measure(limits,1000000,profile,json)! with{ActualInput=count};
            return new(){CallSequence=n==9?41:46,Round=n,Turn=61,EmpireIndex=1,PhaseKind="Interactive",
                SubPhase=1,SubPhaseIndex=1,CallIndexWithinTurn=n,RequestedModel=profile.Model,ServedModel=profile.Model,
                ReasoningEffort="max",Succeeded=true,UsageReported=true,WireMatches=true,StreamRequested=false,
                PromptUsageReported=true,CompletionUsageReported=true,OutputCapExceeded=false,ParallelToolCallsWireSent=true,
                MaxOutputTokens=393216,FinishReason="tool_calls",HttpStatusCode=200,ParseSucceeded=true,PromptTokens=count,
                CompletionTokens=1,CompactionApplied=false,CompactionTruncatedChars=0,EffectiveInputTokenCap=570784,
                EffectiveInputBudgetTokens=570784,EffectiveOutputReserveTokens=393216,ConfiguredContextWindowTokens=1000000,
                BudgetMode="EqualBudgetResearch",ReturnedToolDigests=ProviderToolReceipt.Digests(batch),
                BudgetCheck=b,RequestSha256=MarchReading.Digest(json)};
        }
        ToolCallAuditLine Ticket()=>new(){
            ToolName=last.Name,ToolCallId=id,ArgumentsJson=args,Turn=61,Round=9,EmpireIndex=1,
            ReceiptId=key,ProviderCallSequence=41,Succeeded=true,OrderRows=1,VerifiedActions=1,
            Delivery=ToolDeliveryProof.Capture(sent,1,61,before,after,"move_army"),
            Observation=new(1,61,"g","l",20,25,[id],JsonSerializer.SerializeToElement(new{}),null)};
        // Real local serializer and actual formatter. The synthetic sender is
        // padded by bytes, not by the provider's reported prompt count.
        MoveSegmentStamp? Chain(int size,string mutation,bool add=false)
        {
            Set(after,25);
            List<LlmChatMessage> history=[new(){Role="system",Content="S"},new(){Role="user",Content="U"},
                new(){Role="assistant",ToolCalls=[new(){Id="old",Name="map_route"}]},
                new(){Role="tool",ToolCallId="old",Name="map_route",Content="Earlier"+prior}];
            string Wire(object[] specs)=>OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,history,false,specs,"auto",true);
            if(size>0)history[1].Content+=new string('x',size-Encoding.UTF8.GetByteCount(Wire(tools)));
            var source=Audit(9,Wire(tools),size==998870?510000:1000);
            if(size>0)Assert(source.BudgetCheck!.CandidateUtf8Bytes==size,"Prior request byte boundary");
            var row=Ticket();var trail=new MoveSegmentTrail();
            switch(mutation){
                case "heal":
                    row.ToolName="army_upkeep";row.ArgumentsJson="""{"op":"heal","armyIds":"44"}""";
                    source.ReturnedToolDigests![1]=ProviderToolReceipt.Digests(new(){ToolCalls=[new(){Id=id,Name=row.ToolName,ArgumentsJson=row.ArgumentsJson}]})[0];
                    break;
                case "digest":source.ReturnedToolDigests![1]=new string('A',64);break;
                case "receipt":row.ReceiptId=Guid.Empty.ToString("N");break;
                case "observation":row.Observation=row.Observation! with{ActionIds=["other"]};break;
                case "other-source":row.ProviderCallSequence=40;break;
                case "failed":row.Succeeded=false;break;
                case "clock":after.Meta.SeatObservationSequence=26;break;
                case "load":after.Meta.LoadId="next";break;
                case "stale":after.Meta.CapturedAtUtc=after.Meta.CapturedAtUtc.AddTicks(1);break;
                case "pending":row.PendingVerification=true;break;
                case "compacted":source.CompactionApplied=true;break;
                case "estimate":source.BudgetCheck=source.BudgetCheck! with{EstimatedInputTokens=399549};break;
                case "reuse":row.ReceiptId=null;break;
            }
            trail.Observe(source,row);
            history.Add(new(){Role="assistant",ToolCalls=[first,last]});
            history.Add(new(){Role="tool",ToolCallId=first.Id,Name=first.Name,Content="Read only"});
            var final=new LlmChatMessage{Role="tool",ToolCallId=id,Name=row.ToolName,Content=sent};history.Add(final);
            var extra=add?Moves.FormatNewlyMountedToolsNotice(new(){ActiveToolNames=["map_route","move_army"]},
                new(){ActiveToolNames=["map_route","move_army","army_upkeep"]}):null;
            if(extra!=null)final.Content+="\n"+extra;
            if(mutation=="before")final.Content+="\nextra";
            trail.Placed(history,extra);
            Moves.ReportRemainingResponses(history,after,1,61,10,80,false,true,source.BudgetCheck);
            if(mutation=="after")final.Content+=" ";
            if(mutation=="forged")final.HostClock=null;
            if(mutation=="tag")final.HostClock=(sent.Length+3,tick[2..]);
            if(mutation=="other-slot")final.ToolCallId="probe";
            if(mutation=="advisory")final.Content+=warning;
            if(mutation=="body")final.Content=final.Content!.Replace("Army","Unit",StringComparison.Ordinal);
            if(mutation=="another")history.Add(new(){Role="tool",Content=sent+tick});
            var nextTools=add?tools.Append(TurnToolCatalog.AllSpecs["army_upkeep"].OpenAiDefinition).ToArray():tools;
            if(mutation is "cue-kept" or "cue-denied"){
                // Same names and bytes of conversational messages. Exercise the
                // actual R280 menu fit decision, without fabricating a city fact.
                var cue=System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(nextTools[2]))!;
                cue["function"]!["description"]="Synthetic continuation with a panel cue.";
                var original=new DynamicToolPaletteSnapshot{OpenAiTools=nextTools.ToList()};
                var marked=new DynamicToolPaletteSnapshot{OpenAiTools=[nextTools[0],nextTools[1],cue]};
                var selected=original;
                int chars=0,tokens=0;
                var cost=Moves.MeasureSystemAndToolOverhead("S",marked.OpenAiTools);
                bool allow=mutation=="cue-kept";
                var budget=new PromptContextBudgetConfig{ContextWindowTokens=1000000,
                    SystemAndToolSchemaReserveTokens=cost.EstimatedSystemAndToolTokens-(allow?0:1)};
                Moves.FitSeatMenu("S",budget,profile,limits,history,marked,ref selected,ref chars,ref tokens);
                Assert(ReferenceEquals(selected,allow?marked:original) &&
                    tokens==(allow?cost.EstimatedSystemAndToolTokens:0) && chars==(allow?cost.ToolSchemaChars:0),
                    "The segment observer must leave menu admission to the existing budget gate.");
                nextTools=selected.OpenAiTools.ToArray();
            }
            var wire=Wire(nextTools);
            var result=new LlmStreamCallResult{RequestPayloadJson=wire,RequestedModel=profile.Model,ServedModel=profile.Model,
                ReasoningEffort="max",StreamRequested=false,ParallelToolCallsWireSent=true,MaxOutputTokens=393216};
            var next=Audit(10,wire,2000);
            switch(mutation){
                case "receiver":next.EmpireIndex=2;break;
                case "unparsed":next.ParseSucceeded=false;break;
                case "cross-phase":next.SubPhaseIndex=2;break;
                case "skipped":next.Round=next.CallIndexWithinTurn=11;break;
                case "cap":next.OutputCapExceeded=true;break;
                case "repeated":next.RequestSha256=source.RequestSha256;break;
                case "wire":next.WireMatches=false;break;
            }
            trail.Forward(result,history,after,mutation=="detached"?source.BudgetCheck! with{}:source.BudgetCheck,
                mutation=="limit"?81:80,mutation!="closed");
            var stamped=result.MoveTailCandidate?.Finish(next);
            Assert(Wire(nextTools)==wire && !JsonSerializer.Serialize(result).Contains("MoveTailCandidate",StringComparison.Ordinal),
                "Diagnostic mutated the next request or leaked private staging");
            var again=new LlmStreamCallResult();
            trail.Forward(again,history,after,source.BudgetCheck,80,true);
            Assert(again.MoveTailCandidate==null,"A staged identity must be consumed once.");
            if(stamped!=null){
                next.PreviousMoveSegments=stamped;
                var text=JsonSerializer.Serialize(next);
                Assert(!text.Contains("Army ",StringComparison.Ordinal) && !text.Contains("local input",StringComparison.Ordinal) &&
                    JsonSerializer.Deserialize<LlmCallAuditRecord>(text)!.PreviousMoveSegments==stamped,"Operator-only stamp round trip");
                using var doc=JsonDocument.Parse(wire);
                var arr=doc.RootElement.GetProperty("messages");
                var value=arr[arr.GetArrayLength()-1].GetProperty("content");
                Assert(value.GetString()==final.Content && Encoding.UTF8.GetByteCount(value.GetRawText())==stamped.JsonValueBytes,
                    "Wire content bytes must include JSON escapes and both quotes.");
            }
            return stamped;
        }
        run("R280 movement segments are measured after clock insertion and never modify the request",()=>{
            Assert(Chain(998871,"") is {Slot:2,Count:2,Frame:25,Observation:25,Body.Chars:523,Menu:null,
                Clock.Chars:70,Advisory.Chars:278,Delivered.Chars:871,Prior.Estimate:399549,Prior.Actual:1000} full &&
                full.Delivered.Sha256==MarchReading.Digest(sent+tick+warning),"The first estimate over the threshold must include the full notice.");
            Assert(Chain(998870,"") is {Prior.Estimate:399548,Prior.Actual:510000,Advisory:null,Delivered.Chars:593},
                "Billed input cannot trigger this notice.");
            Assert(Chain(0,"",true) is {Menu:{} palette,Advisory:null} && palette.Utf8Bytes>palette.Chars,
                "The palette notice includes non-ASCII punctuation.");
        });
        run("R280 movement segments use the final menu without claiming its schema reserve",()=>{
            var accepted=Chain(0,"cue-kept");
            var refused=Chain(0,"cue-denied");
            Assert(accepted is {Menu:null} && refused is {Menu:null} && accepted.Prior==refused.Prior &&
                accepted.Next.RequestSha!=refused.Next.RequestSha && accepted.Delivered==refused.Delivered &&
                accepted.Body==refused.Body && accepted.Clock==refused.Clock,"Menu and response text must be independent.");
        });
        run("R280 old call records do not acquire a movement stamp",()=>{
            var old=JsonSerializer.Deserialize<LlmCallAuditRecord>("{}")!;
            Assert(old.PreviousMoveSegments==null &&
                !JsonSerializer.Serialize(old).Contains("PreviousMoveSegments",StringComparison.Ordinal),
                "The new operator field must be omitted when there was no evidence.");
        });
        foreach(string problem in new[]{"heal","digest","receipt","observation","other-source","failed","clock","load","stale",
            "pending","compacted","estimate","reuse","before","after","forged","tag","other-slot","advisory","body","another",
            "receiver","unparsed","cross-phase","skipped","cap","repeated","wire","detached","limit","closed"})
            run("R280 movement segments reject "+problem,()=>Assert(Chain(0,problem)==null,"Unexpected stamp for "+problem));
    }
}
