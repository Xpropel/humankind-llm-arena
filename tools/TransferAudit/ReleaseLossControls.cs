using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static string LossAt(int seconds)=>DateTimeOffset.UnixEpoch.AddDays(1).AddSeconds(seconds).ToString("O");

    // Synthetic openings, decisions, provider proofs and a physically ordered
    // action chain. Every file reader below is an in-memory fixture.
    static J LossDuringReleaseCase(bool two=false,bool survivor=false)
    {
        var doc=JsonNode.Parse(LossCase(gate:true,two:two||survivor).GetRawText())!;
        var metric=doc["Metrics"]![0]!;
        metric["BeforeRelease"]!["Empires"]=metric["Empires"]!.DeepClone();
        var following=metric["Following"]!;
        following["Frame"]=26;
        if(survivor)following["Empires"]![2]!["IsAlive"]=true;
        metric["TimestampUtc"]=LossAt(28);
        var m=doc["Manifest"]!;
        m["FirstRecordedTurn"]=7;m["TotalTurnsCompleted"]=1;
        m["PluginVersion"]="0.6.20";doc["Opening"]!["PluginVersion"]="0.6.20";
        m["LatestStandings"]=following["Empires"]!.DeepClone();
        m["FinalStandings"]=new JsonArray();m["StandingsObservedFrame"]=26;m["StandingsObservedTurn"]=8;
        m["StartedAtUtc"]=LossAt(0);m["EndedAtUtc"]=LossAt(29);
        m["RedactedConfig"]!["PlayerRoundsPerTurn"]=80;m["RedactedConfig"]!["TacticalWakeUpRounds"]=12;
        var calls=new JsonArray();var gates=new JsonArray();var orders=new JsonArray();
        var markers=new JsonArray();var entries=new JsonArray();var wires=new JsonArray();
        string previous=new('0',64);
        for(int seat=0;seat<(two||survivor?3:2);seat++){
            int seq=11+seat;
            string id="SYNTHETIC_DECISION_"+seat;
            string token=$"11111111-2222-3333-4444-{seat+1:D12}";
            var envelope=JsonSerializer.SerializeToElement(new{model=RelayModel,stream=false,
                messages=new[]{new{role="system",content="fixture"},new{role="user",content="HIDDEN_FIXTURE_"+seat}},
                tools=new[]{new{type="function",function=new{name="end_turn",
                    parameters=new{type="object",properties=new{},additionalProperties=false}}}}});
            wires.Add(JsonNode.Parse(envelope.GetRawText()));
            calls.Add(JsonSerializer.SerializeToNode(new{Turn=7,EmpireIndex=seat,Round=1,SubPhase=1,
                SubPhaseIndex=1,PhaseKind="Interactive",CallIndexWithinTurn=1,CallSequence=seq,
                Attempts=1,Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,
                StreamRequested=false,SseChunkCount=0,RequestedModel=RelayModel,ServedModel=RelayModel,
                ActiveTools=new[]{"end_turn"},FinishReason="tool_calls",TotalElapsedMs=1000,TimestampUtc=LossAt(4),
                PromptTokens=30,CompletionTokens=4,OutputCapExceeded=false,RequestSha256=Digest(envelope.GetRawText()),
                BudgetCheck=new{Enforced=true,CandidateUtf8Bytes=Encoding.UTF8.GetByteCount(envelope.GetRawText())},
                ReturnedToolDigests=new[]{ToolDigest(id,"end_turn","{}")},
                DecisionView=new{Schema=1,Turn=7,Seat=seat,Frame=12,SeatObservation=4,CapturedAtUtc=LossAt(2)}}));
            string reply=$"End request recorded for T7 E{seat}. Engine readiness is checked separately.";
            var gate=doc["Tools"]![0]!.DeepClone();
            gate["EmpireIndex"]=seat;gate["ProviderCallSequence"]=seq;gate["ToolCallId"]=id;
            gate["TimestampUtc"]=LossAt(5);gate["StateDiffSummary"]=reply;gate["Observation"]=null;
            gate["Delivery"]!["InputCapturedAtUtc"]=LossAt(2);
            gate["Delivery"]!["ReturnedCapturedAtUtc"]=LossAt(2);
            gate["Delivery"]!["BodyChars"]=reply.Length;gate["Delivery"]!["BodySha256"]=Digest(reply);
            gates.Add(gate);
            markers.Add(JsonSerializer.SerializeToNode(new{Turn=7,Seat=seat,GameId="fixture",LoadId="branch",Id=token,CallId=id}));
            if(seat==0 || survivor && seat==2){
                var post=doc["Orders"]![0]!.DeepClone();
                post["ActionId"]=id;post["EmpireIndex"]=seat;post["TimestampUtc"]=LossAt(seat==0?9:23);
                post["SubPhaseIndex"]=-1;post["Round"]=-1;post["Parameters"]=new JsonObject();
                post["ReceiptId"]=null;post["ToolCallId"]=null;post["PrevHash"]=previous;
                previous=ReleaseActionDigest(JsonSerializer.SerializeToElement(post));
                post["Hash"]=previous;orders.Add(post);
            }else{
                int f=seat==1?15:18;
                entries.Add(JsonSerializer.SerializeToNode(new{Schema=1,Mode="EliminatedDuringRelease",RunId="example",
                    GameId="fixture",LoadId="branch",Turn=7,Seat=seat,DecisionId=token,PreviousSeat=0,PreviousActionHash=previous,
                    BeforeReleaseFrame=13,BeforeReadyBarrierFrame=14,RecheckFrame=f,OverviewFrame=f+1,BarrierFrame=f+2,
                    FirstAlive=true,FirstControlled=true,FirstSubmitted=false,FirstEngineReady=false,RecheckAlive=false,
                    RecheckControlled=true,RecheckSubmitted=false,OverviewAlive=false,ControlAlive=false,Controlled=true,
                    HasSubmittedEndTurnForCurrentTurn=false,CapturedAtUtc=LossAt(f+1),RecordedAtUtc=LossAt(f+2)}));
            }
        }
        m["TotalLlmCalls"]=calls.Count;m["TotalToolCalls"]=gates.Count;
        m["TurnControlRows"]=orders.Count;m["TotalCommandsExecuted"]=orders.Count;
        doc["Calls"]=calls;doc["Tools"]=gates;doc["Orders"]=orders;doc["Markers"]=markers;
        doc["Claims"]=new JsonArray();doc["During"]=entries;doc["Wires"]=wires;
        return JsonSerializer.SerializeToElement(doc);
    }

    static (Trial Test,ReleaseLossResult Result) InspectLossFixture(J data,string cut="")
    {
        var tr=new Trial(new LossArchive(data));
        var op=data.P("Opening");var turns=data.List("Metrics").ToArray();
        var active=op.List("Control").Where(x=>x.B("IsAlive") && x.B("IsLlmControlled")).Select(x=>x.I("EmpireIndex")).ToArray();
        var ready=tr.orders.Where(a=>a.S("Outcome")=="TurnControl" && a.S("ActionType")=="end_turn").ToArray();
        J Marker(int t,int seat)=>data.List("Markers").FirstOrDefault(x=>x.I("Seat")==seat && x.I("Turn")==t);
        UnsentDecision Unsent(int t,int seat)=>new(data.B("Attempted"),Marker(t,seat));
        tr.ReleaseControllers(turns[0],op,turns,active,ready,[],true,Unsent);
        foreach(int e in active){
            tr.expectedPlayers.Add((7,e));tr.openings.Add((7,e),10);
            var stage=tr.calls.Where(c=>c.I("Turn")==7 && c.I("EmpireIndex")==e).ToArray();
            var tools=tr.tools.Where(x=>x.I("Turn")==7 && x.I("EmpireIndex")==e).ToArray();
            var posts=ready.Where(x=>x.I("EmpireIndex")==e).ToArray();
            var phases=EndOfTurnPhases(7,e,10,stage,tools,posts,false,true);
            tr.gateProofs.Add(new(7,e,10,tools.Count(x=>x.S("ToolName")=="end_turn" && x.B("Succeeded")),
                posts.Length,phases==null?"Unbound":"Linked",phases??[]));
            foreach(string key in new[]{"SingleReadyOrder","BoundEndTurnAndWakes","Ledger","SessionMarker","Submitted","EngineReady"}){
                if(posts.Length==0 && key is not ("SingleReadyOrder" or "BoundEndTurnAndWakes"))continue;
                if(key==cut)continue;
                tr.CheckValue("TurnRelease",7,e,0,10,key,"verified",phases!=null?"verified":"invalid");
            }
            if(stage.Length==0 || tools.Length==0)continue;
            var source=stage[0];int seq=source.I("CallSequence");
            var request=data.List("Wires").ElementAt(e);
            if(cut!="provider")tr.transitProviders.Add(seq);
            tr.mixedChecks.Add(new(seq,e,"RemoteHttp",true,true,true,true,cut!="passage"));
            tr.NoteWireSize(source,request);
            tr.CompareArgumentSchema(tools[0],request);
            if(cut!="chosen")tr.CheckValue("ChosenTool",7,e,1,-1,"end_turn","1","1");
        }
        var before=tr.checks.ToArray();var gates=tr.gateProofs.ToArray();
        var result=tr.ReviewReleaseLosses(data.List("During").ToArray(),turns,data.List("Claims").ToArray(),
            new(_=>op,Marker,Unsent));
        Require(before.SequenceEqual(tr.checks) && gates.SequenceEqual(tr.gateProofs),"Release diagnostic changed the check ledger.");
        return (tr,result);
    }

    static void DuringReleaseControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        var normal=LossDuringReleaseCase();
        var two=LossDuringReleaseCase(two:true);
        var survivor=LossDuringReleaseCase(survivor:true);
        void Compare(bool ok,string name)=>check(ok,"during-release."+name);
        void Reject(J data,string name,string cut=""){
            var r=InspectLossFixture(data,cut).Result;
            Compare(r.Rows.Length==0 && r.State!="CorroboratedUnpostedDecision",name);
        }
        var (trial,one)=InspectLossFixture(normal);
        Compare(one is {DiagnosticOnly:true,ScoreCredit:0,OrderCredit:0,ExemptionCredit:0,
            JournalIndependentlyAuthenticated:false,NativeEliminationVerified:false,State:"CorroboratedUnpostedDecision"} &&
            one.Rows is [{Turn:7,Seat:1,PreviousSeat:0,RecheckFrame:15,OverviewFrame:16,BarrierFrame:17,FollowingFrame:26}],
            "single-unposted");
        Compare(trial.gateProofs is [{State:"Linked",ReadyOrders:1},{State:"Unbound",ReadyOrders:0}] &&
            trial.checks.Count(x=>x.Status=="Mismatch" && x.Stage=="TurnRelease")==2 &&
            trial.checks.Any(x=>x.Key=="Controllers" && x.Status=="Mismatch" && x.Expected=="2" && x.Seen=="1") &&
            trial.checks.All(x=>x.Stage!="ReleaseExemption") && trial.orders.Length==1,"original-conflicts-unchanged");
        Compare(InspectLossFixture(two).Result.Rows is [{Seat:1,PreviousSeat:0},{Seat:2,PreviousSeat:0}],
            "two-losses-one-predecessor");
        Compare(InspectLossFixture(survivor).Result.Rows is [{Seat:1,PreviousSeat:0}],"another-post-follows");
        var ended=edit(normal,n=>{
            var m=n["Manifest"]!;var following=n["Metrics"]![0]!["Following"]!;
            following["Turn"]=7;following["Status"]="EndGame";
            m["StandingsObservedTurn"]=7;m["ConfirmedGameEnd"]=true;
            m["FinalStandings"]=following["Empires"]!.DeepClone();
            m["GameResult"]=new JsonObject{["Turn"]=7,["SandboxFrame"]=26,["GameId"]="fixture",["LoadId"]="branch"};
        });
        Compare(InspectLossFixture(ended).Result.Rows is [{Seat:1,PreviousSeat:0}],"same-turn-terminal");
        Reject(edit(ended,n=>n["Manifest"]!["GameResult"]!["SandboxFrame"]=27),"wrong-terminal-frame");
        Reject(edit(ended,n=>n["Manifest"]!["FinalStandings"]![1]!["IsAlive"]=true),"terminal-contradiction");
        string exported=JsonSerializer.Serialize(one);
        Compare(new[]{"HIDDEN_FIXTURE","SYNTHETIC_DECISION","branch","fixture","PreviousActionHash",
            "DecisionId",normal.List("Orders").Single().S("Hash")}.All(value=>!exported.Contains(value)),
            "no-private-fields");
        var good=Encoding.UTF8.GetBytes(normal.List("During").Single().GetRawText()+"\r\n");
        Compare(ReadLossLines(good) is [{ValueKind:JsonValueKind.Object}] &&
            ReadLossLines(good[..^1])==null && ReadLossLines([])==null && ReadLossLines([10])==null,"journal-boundary");

        var action=Parse("{\"z\":1.200,\"a\":[true,null,false,{\"Hash\":\"inner\"}],\"Hash\":\"outer\",\"E\":1E+3,\"Q\":\"\\n\\u0001\\\"\"}");
        const string canonical="{\"E\":1e+3,\"Q\":\"\\n\\u0001\\\"\",\"a\":[true,null,false,{\"Hash\":\"inner\"}],\"z\":1.2}";
        Compare(ReleaseActionDigest(action)==Digest(canonical).ToLowerInvariant(),"canonical-hash");
        var ordinary=JsonSerializer.SerializeToElement(new{Turn=7,EmpireIndex=1,SubPhase=99,SubPhaseIndex=2,
            PhaseKind="WakeUp",Round=1,Request=new{ExpectedTurn=7,Commands=new[]{new{ActionType="move_army"}}},
            Response=new{Turn=7,EmpireIndex=1,EmpireMarkedReady=false,Results=new[]{new{ActionType="move_army"}}}});
        Compare(NoReadyExecution(ordinary,7,1) && !NoReadyExecution(edit(ordinary,n=>n["SubPhase"]=2),7,2) &&
            !NoReadyExecution(edit(ordinary,n=>n["Request"]!["Commands"]![0]!["ActionType"]="end_turn"),7,1) &&
            !NoReadyExecution(edit(ordinary,n=>n["Response"]!["Results"]![0]!["OrderType"]="OrderEmpireReady"),7,1),
            "ordinary-and-hidden-ready");

        foreach(string cut in new[]{"provider","passage","chosen","Ledger","SessionMarker","Submitted","EngineReady",
            "SingleReadyOrder","BoundEndTurnAndWakes"})Reject(normal,"missing-"+cut,cut);
        foreach(string key in new[]{"FirstAlive","FirstControlled","FirstSubmitted","FirstEngineReady","RecheckAlive",
            "RecheckControlled","RecheckSubmitted","OverviewAlive","ControlAlive","Controlled","HasSubmittedEndTurnForCurrentTurn"}){
            Reject(edit(normal,n=>n["During"]![0]![key]=!normal.List("During").Single().B(key)),"invert-"+key);
            Reject(edit(normal,n=>n["During"]![0]![key]=null),"null-"+key);
            Reject(edit(normal,n=>n["During"]![0]!.AsObject().Remove(key)),"absent-"+key);
        }
        int mutation=0;
        foreach(var (field,value) in new (string,object)[]{
            ("Schema",2),("Mode","EliminatedBeforeRelease"),("RunId","copy"),("GameId","elsewhere"),
            ("LoadId","other"),("Turn",8),("Seat",2),("Seat","1"),("PreviousSeat",1),
            ("PreviousActionHash",Digest("unrelated")),("PreviousActionHash",new string('0',64)),
            ("BeforeReleaseFrame",12),("BeforeReadyBarrierFrame",13),("RecheckFrame",14),
            ("RecheckFrame",17),("OverviewFrame",18),("BarrierFrame",27),("DecisionId",Guid.Empty.ToString()),
            ("CapturedAtUtc",LossAt(9)),("CapturedAtUtc","1970-01-02T01:00:16+01:00"),
            ("RecordedAtUtc",LossAt(15)),("RecordedAtUtc",LossAt(28)),("Extra",true)})
            Reject(edit(normal,n=>n["During"]![0]![field]=JsonSerializer.SerializeToNode(value)),"wire-"+field+"-"+(++mutation));
        foreach(var (name,change) in new (string,Action<JsonNode>)[]{
            ("running",n=>n["Manifest"]!["Status"]="Running"),
            ("count",n=>n["Manifest"]!["TotalCommandsExecuted"]=2),
            ("field-lost",n=>n["During"]=new JsonArray()),
            ("duplicate",n=>n["During"]!.AsArray().Add(n["During"]![0]!.DeepClone())),
            ("early",n=>n["Claims"]=JsonNode.Parse(LossCase().P("Claims").GetRawText())),
            ("opening-dead",n=>n["Opening"]!["Control"]![1]!["IsAlive"]=false),
            ("archive-other",n=>n["Opening"]!["ArchiveSeatSha256"]![1]!["Sha256"]=Digest("other")),
            ("held-dead",n=>n["Metrics"]![0]!["BeforeRelease"]!["Empires"]![1]!["IsAlive"]=false),
            ("still-active",n=>n["Metrics"]![0]!["Following"]!["Empires"]![1]!["IsAlive"]=true),
            ("absent-following",n=>n["Metrics"]![0]!["Following"]=null),
            ("resurrected",n=>n["Manifest"]!["LatestStandings"]![1]!["IsAlive"]=true),
            ("later-call",n=>{var copy=n["Calls"]![1]!.DeepClone();copy["Turn"]=8;n["Calls"]!.AsArray().Add(copy);n["Manifest"]!["TotalLlmCalls"]=3;}),
            ("invalid-attempt",n=>n["Attempted"]=true),
            ("missing-marker",n=>n["Markers"]!.AsArray().RemoveAt(1)),
            ("other-decision",n=>n["Markers"]![1]!["Id"]="aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
            ("earlier-marker",n=>n["Markers"]![0]!["CallId"]="replacement"),
            ("cross-wire",n=>n["Wires"]![1]=n["Wires"]![0]!.DeepClone()),
            ("old-stamp",n=>n["Calls"]![1]!["DecisionView"]!["Frame"]=9),
            ("later-stamp",n=>n["Calls"]![1]!["DecisionView"]!["Frame"]=14),
            ("missing-stamp",n=>n["Calls"]![1]!["DecisionView"]=null),
            ("gate-time",n=>n["Tools"]![1]!["TimestampUtc"]=LossAt(11)),
            ("bad-digest",n=>n["Calls"]![1]!["ReturnedToolDigests"]![0]=Digest("different")),
            ("prior-body",n=>n["Tools"]![0]!["Delivery"]!["BodySha256"]=Digest("different")),
            ("lost-body",n=>n["Tools"]![1]!["StateDiffSummary"]="unverified"),
            ("prior-gate",n=>n["Tools"]![0]!["GateDecision"]!["Allowed"]=false),
            ("claim",n=>n["Tools"]![1]!["ReceiptId"]="unexpected"),
            ("order-rows",n=>n["Tools"]![1]!["OrderRows"]=1),
            ("ledger-edit",n=>n["Orders"]![0]!["Message"]="changed"),
            ("hash",n=>n["Orders"]![0]!["PrevHash"]=Digest("different"))})
            Reject(edit(normal,change),name);
        Reject(edit(two,n=>n["During"]!.AsArray().RemoveAt(1)),"two-partial");
        Reject(edit(two,n=>n["During"]![1]!["RecheckFrame"]=16),"two-backwards");
        Reject(edit(two,n=>n["During"]![1]!["CapturedAtUtc"]=LossAt(16)),"two-overlap");
        Reject(edit(two,n=>n["During"]![1]!["DecisionId"]=n["During"]![0]!["DecisionId"]!.DeepClone()),"two-shared-decision");
        Reject(edit(survivor,n=>n["During"]![0]!["RecordedAtUtc"]=LossAt(23)),"other-post-first");

        // Recompute hashes so ledger integrity alone cannot explain rejection.
        foreach(string kind in new[]{"Rejected","PendingOrUnverified","TurnControl"}){
            var genuine=edit(normal,n=>{
                var post=n["Orders"]![0]!.DeepClone();
                post["TimestampUtc"]=LossAt(10);post["EmpireIndex"]=1;
                post["PrevHash"]=n["Orders"]![0]!["Hash"]!.DeepClone();
                post["ActionId"]=n["Markers"]![1]!["CallId"]!.DeepClone();
                post["Outcome"]=kind;post["Succeeded"]=kind=="TurnControl";
                post["Hash"]=ReleaseActionDigest(JsonSerializer.SerializeToElement(post));
                n["Orders"]!.AsArray().Add(post);n["Manifest"]!["TotalCommandsExecuted"]=2;
                n["Manifest"]!["TurnControlRows"]=kind=="TurnControl"?2:1;
            });
            Compare(ReleaseChain(genuine.List("Orders").ToArray()),"rebuilt-"+kind);
            Reject(genuine,"already-sent-"+kind);
        }
        Reject(edit(normal,n=>{
            var post=n["Orders"]![0]!;
            post["PostOrderResponseValue"]=2;
            var digest=ReleaseActionDigest(JsonSerializer.SerializeToElement(post));
            post["Hash"]=digest;n["During"]![0]!["PreviousActionHash"]=digest;
        }),"prior-invalid-rehashed");
    }
}
