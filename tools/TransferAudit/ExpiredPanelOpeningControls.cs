using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    Trial(TransitControl fixture,J[] panelCalls,J syntheticManifest):this(fixture,panelCalls){
        m=syntheticManifest;game=m.S("GameId");load=m.S("LastLoadId");
    }

    // No filesystem. Synthetic provider and opening checks stand in for the
    // existing verified inputs. Every changed request is serialized and hashed again.
    static void ExpiredPanelOpeningControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> edit)
    {
        const string prefix="Examples only: SHOULD_NOT_ESCAPE";
        const string ending="\n[Expired panel reads] T6 ended before your last panel batch could run (2 skipped). This opening is T7 E2 F44 O17. Check current data only if needed.\n";
        string Utc(int sec)=>DateTimeOffset.UnixEpoch.AddSeconds(sec).ToString("O");
        J D(object o)=>JsonSerializer.SerializeToElement(o);
        J View(bool later)=>D(new{Meta=new{Turn=later?7:6,EmpireIndex=2,EmpireGuid=123,GameId="g",LoadId="l",
            WorldWidth=9,WorldHeight=8,WorldWrap=false,NumberOfMajorEmpires=4,IsAlive=true,IsReady=false,
            SandboxFrame=later?44:29,SeatObservationSequence=later?17:2,CapturedAtUtc=Utc(later?10:1),
            BridgeVersion="0.6.20"},Map=new{HexTilesIncluded=true},UnavailableSections=Array.Empty<string>()});
        string Args(string tab)=>D(new{tab}).GetRawText();
        J Tool(int seq,string key,string tab,int stamp){
            bool skipped=seq==13,opening=seq==15;
            int f=opening?44:34,o=opening?18:8;string clock=Utc(opening?13:4);
            string body=skipped?ExpiredPanelBody:"sample";
            return D(new{ProviderCallSequence=seq,TimestampUtc=Utc(stamp),Round=opening?1:skipped?3:2,Turn=opening?7:6,EmpireIndex=2,
                ToolName="view_panel",ToolCallId=key,ArgumentsJson=Args(tab),Succeeded=!skipped,OrderRows=0,VerifiedActions=0,
                ErrorCode=skipped?ExpiredPanelError:"",StateDiffSummary=body,IsEndTurnGate=false,PendingVerification=false,
                DurationMs=0,Delivery=new{Schema=1,BodyChars=body.Length,BodySha256=Digest(body),
                    InputFrame=skipped?(int?)null:f,InputObservation=skipped?(int?)null:o,InputCapturedAtUtc=skipped?null:clock,
                    ReturnedFrame=f,ReturnedObservation=o,ReturnedCapturedAtUtc=clock}});
        }
        var manifest=D(new{GameId="g",LastLoadId="l",RedactedConfig=new{PlayerRoundsPerTurn=60,TacticalWakeUpRounds=15,
            DefaultModelProfile=new{ProviderName="XS",Model=RelayModel,Stream=false,ParallelToolCalls=true,RequireServedModelMatch=true}}});
        var batch=new[]{Tool(11,"prior-read-A","empire",5),Tool(13,"skipped-read-B","military",8),
            Tool(13,"skipped-read-C","cities",9),Tool(15,"fresh-read-D","military",14)};
        J Envelope(int k){
            var list=new List<object>{new{role="system",content="sample system"},new{role="user",content=k==2?prefix+ending:prefix}};
            if(k==1){
                list.Add(new{role="assistant",content=(string?)null,tool_calls=new[]{new{index=0,id="prior-read-A",type="function",
                    function=new{name="view_panel",arguments=Args("empire")}}}});
                list.Add(new{role="tool",tool_call_id="prior-read-A",content="sample\npast clock"});
            }
            return D(new{model=RelayModel,stream=false,messages=list,tools=new[]{new{type="function",function=new{name="view_panel"}}}});
        }
        var seed=D(new{rows=batch,requests=new[]{Envelope(0),Envelope(1),Envelope(2)},before=View(false),after=View(true)});
        void Case(string name,Action<JsonNode>? change=null,bool ok=false){
            var data=change==null?seed:edit(seed,change);
            var rows=data.List("rows").ToArray();var docs=data.List("requests").ToArray();
            J Call(int i){
                int seq=11+i*2,phase=i==2?1:3;
                var digests=rows.Where(y=>y.I("ProviderCallSequence")==seq)
                    .Select(y=>ToolDigest(y.S("ToolCallId"),y.S("ToolName"),y.S("ArgumentsJson"))).ToArray();
                string bytes=docs[i].GetRawText();
                return D(new{Turn=i==2?7:6,EmpireIndex=2,CallSequence=seq,TimestampUtc=Utc(i==2?12:i==1?7:3),
                    Round=i==2?1:i+2,PhaseKind=i==2?"Interactive":"WakeUp",SubPhase=phase,SubPhaseIndex=phase,
                    CallIndexWithinTurn=i==2?1:122+i,StreamRequested=false,SseChunkCount=0,CommandCount=0,
                    WireMatches=true,ParseSucceeded=true,Succeeded=true,HttpStatusCode=200,FinishReason="tool_calls",
                    PromptTokens=2,CompletionTokens=1,ServedModel=RelayModel,RequestedModel=RelayModel,
                    RequestSha256=Digest(bytes),PromptChars=prefix.Length,CompactionApplied=false,ContinuationChars=0,
                    Attempts=1,TotalElapsedMs=8,PriorRetries=Array.Empty<object>(),PriorHttpStatuses=Array.Empty<int>(),
                    PriorConnectionFailures=new Dictionary<string,string>(),ActiveTools=new[]{"view_panel"},ReturnedToolDigests=digests,
                    BudgetCheck=new{Enforced=true,CandidateUtf8Bytes=Encoding.UTF8.GetByteCount(bytes)}});
            }
            var calls=new[]{Call(0),Call(1),Call(2)};
            switch(name){
                case "cross-seat":calls[2]=edit(calls[2],x=>x["EmpireIndex"]=1);break;
                case "retry":calls[1]=edit(calls[1],x=>x["Attempts"]=2);break;
                case "wrong-index":calls[1]=edit(calls[1],x=>x["CallIndexWithinTurn"]=120);break;
                case "source-command":calls[1]=edit(calls[1],x=>x["CommandCount"]=1);break;
                case "source-hash":calls[1]=edit(calls[1],x=>x["RequestSha256"]=Digest("other"));break;
                case "wrong-prefix":calls[2]=edit(calls[2],x=>x["PromptChars"]=prefix.Length+1);break;
                case "compacted":calls[2]=edit(calls[2],x=>x["CompactionApplied"]=true);break;
                case "history":calls[2]=edit(calls[2],x=>x["PreviousQueueReceiptId"]="old");break;
                case "failed-between":calls=calls.Append(D(new{CallSequence=14,Turn=7,EmpireIndex=2,Succeeded=false})).ToArray();break;
                case "duplicate-call":calls=calls.Append(calls[1]).ToArray();break;
                case "duplicate-hash":calls[1]=edit(calls[1],x=>{
                    var pair=x["ReturnedToolDigests"]!;pair[1]=pair[0]!.DeepClone();
                });break;
            }
            J[] actions=name=="posted"?[D(new{Turn=6,EmpireIndex=2,Round=3,SubPhaseIndex=3})]:[];
            var tr=new Trial(new TransitControl(actions,rows),calls,manifest);
            for(int i=0;i<3;i++){
                int seq=11+i*2;
                tr.mixedChecks.Add(new(seq,2,"RemoteHttp",true,true,true,true,i!=1 || name!="unsigned"));
                tr.transitProviders.Add(seq);
                tr.NoteWireSize(calls[i],docs[i]);
            }
            J At(int t)=>data.P(t==6?"before":"after");
            foreach(var t in new[]{6,7}){
                int frame=t==6?29:44;
                tr.openings[(t,2)]=frame;tr.signOpeningHashes[(t,2)]=Digest(At(t).GetRawText());
                tr.expectedPlayers.Add((t,2));
                tr.CheckValue("SeatCoverage",t,-1,0,frame,"Declared","bound","bound");
                foreach(var field in new[]{"Turn","Seat","Era","Faction","Fame","Stars","StarsRequired","MoneyStockExact",
                    "MoneyNetExact","InfluenceStockExact","InfluenceNetExact","Stability","ResearchNetExact",
                    "WorldWidth","WorldHeight","Explored","Visible"})tr.CheckValue("SeatToPrompt",t,2,1,frame,field,"1","1");
            }
            var original=tr.checks.ToArray();
            J RequestFor(J x)=>docs[(x.I("CallSequence")-11)/2];
            var report=D(tr.ExpiredPanelOpenings(RequestFor,(_,turn,_,_,_,_)=>At(turn),()=>name=="resumed"));
            var hits=report.List("Rows").ToArray();
            bool valid=ok?hits is [var h] && h.I("Sender")==13 && h.I("Receiver")==15 && h.I("Skipped")==2 &&
                h.I("LastReadObservation")==8 && h.I("OpeningObservation")==17 && h.I("FirstReadObservation")==18 &&
                h.I("NoticeChars")==ending.Length:hits.Length==0;
            verify(valid && tr.checks.SequenceEqual(original) && report.B("DiagnosticOnly") && report.I("ToolBodyCredit")==0 &&
                report.I("FeedbackCredit")==0 && report.I("ScoreCredit")==0 && report.I("OrderCredit")==0 &&
                !report.GetRawText().Contains("SHOULD_NOT_ESCAPE") && !report.GetRawText().Contains("skipped-read-B"),
                "expired-panel."+name);
        }
        Case("exact",ok:true);
        foreach(string key in new[]{"cross-seat","retry","wrong-index","source-command","source-hash","wrong-prefix",
            "compacted","history","failed-between","duplicate-call","duplicate-hash","posted","unsigned","resumed"})Case(key);
        JsonNode Skipped(JsonNode n)=>n["rows"]![1]!;
        JsonNode Page(JsonNode n)=>n["requests"]![2]!["messages"]![1]!;
        Case("first-missing",n=>n["rows"]!.AsArray().RemoveAt(1));
        Case("duplicate-id",n=>Skipped(n)["ToolCallId"]="skipped-read-C");
        Case("prior-reuse",n=>Skipped(n)["ToolCallId"]="prior-read-A");
        Case("receiver-reuse",n=>Skipped(n)["ToolCallId"]="fresh-read-D");
        Case("target-changed",n=>Skipped(n)["ToolName"]="map_hex");
        Case("one-finished",n=>Skipped(n)["Succeeded"]=true);
        Case("one-rejected",n=>Skipped(n)["ErrorCode"]="SeatNoLongerActive");
        Case("input",n=>Skipped(n)["Delivery"]!["InputFrame"]=34);
        Case("order",n=>Skipped(n)["OrderRows"]=1);
        Case("signed-extra",n=>Skipped(n)["Delivery"]!["OrderText"]=true);
        Case("time",n=>Skipped(n)["TimestampUtc"]=Utc(6));
        Case("prior-caption",n=>n["requests"]![1]!["messages"]![3]!["content"]="tampered");
        Case("stale",n=>Skipped(n)["Delivery"]!["ReturnedObservation"]=7);
        Case("streak",n=>{
            string body=ExpiredPanelBody+"\nThis exact read has failed 2 times in this player session.";
            var d=Skipped(n)["Delivery"]!;d["BodyChars"]=body.Length;d["BodySha256"]=Digest(body);
        });
        Case("reloaded",n=>n["after"]!["Meta"]!["LoadId"]="later");
        Case("other-empire",n=>n["before"]!["Meta"]!["EmpireGuid"]=124);
        Case("first-read",n=>n["rows"]![3]!["Delivery"]!["InputObservation"]=17);
        Case("previous-body",n=>Page(n)["content"]=prefix+ExpiredPanelBody+ending);
        Case("repeated",n=>Page(n)["content"]=prefix+ending+ending);
        Case("copied-into-notes",n=>Page(n)["content"]=prefix+ending+"note");
        Case("copied-into-system",n=>n["requests"]![2]!["messages"]![0]!["content"]=ending);
        Case("wrong-count",n=>Page(n)["content"]=prefix+ending.Replace("2 skipped","3 skipped"));
        Case("wrong-observation",n=>Page(n)["content"]=prefix+ending.Replace("O17","O18"));
        Case("wrong-turn",n=>Page(n)["content"]=prefix+ending.Replace("T7","T8"));
        Case("tool-echo",n=>Page(n)["tool_call_id"]="skipped-read-B");
    }
}
