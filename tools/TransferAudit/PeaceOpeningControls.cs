using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    Trial(TransitControl fixture,J[] receipts,J[] index,J manifest):this(fixture,receipts,manifest){views=index;}

    // Reuse the bilateral simulation fixture, including the unpublished price.
    // No request, tool result, view or sidecar is read from the filesystem.
    static void PeaceOpeningControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit,
        ActionWitness original,SimulationWitness before,SimulationWitness after)
    {
        const string id="11111111111141118111111111111111",prefix="Synthetic seat E1. Private text.";
        const string suffix="\n[Earlier agreement result T9 E1 F15] You signed E0's EndWar proposal (SignTreaty). War -> Peace. The offer left your pending list. T10 F40 still shows Peace. Do not repeat this signature.\n";
        const string banner="\n- [War status changed] E0 is no longer at war with you. Current relationship Peace. Check city control and resource access.";
        J D(object value)=>JsonSerializer.SerializeToElement(value);
        string At(int n)=>DateTimeOffset.UnixEpoch.AddHours(1).AddSeconds(n).ToString("O");
        J View(J v,bool start)=>edit(v,n=>{
            var m=n["Meta"]!;m["EmpireGuid"]=101;m["WorldWrap"]=true;m["IsReady"]=true;m["NumberOfMajorEmpires"]=4;
            m["KnownFameStandings"]=JsonNode.Parse(D(new[]{new{EmpireIndex=1,IsSelf=true,IsAlive=true},
                new{EmpireIndex=0,IsSelf=false,IsAlive=true}}).GetRawText());
            n["Map"]=new JsonObject{["HexTilesIncluded"]=true};
            n["Diplomacy"]!["GrievanceViewerEmpireIndex"]=1;
            var link=n["Diplomacy"]!["MajorRelations"]![0]!["Conflict"]!;
            link["EffectiveState"]=start?"War":"Peace";link["RelationState"]=start?"War":"Peace";
            if(start)link["Treaty"]!["TurnRefused"]=null;
        });
        var pre=View(original.Before,true);var post=View(original.After,false);
        var opening=edit(post,n=>{
            var z=n["Meta"]!;z["Turn"]=10;z["SandboxFrame"]=40;z["SeatObservationSequence"]=23;
            z["IsReady"]=false;z["CapturedAtUtc"]=At(40);
        });
        var w=original with{Before=pre,After=post,Phase=2};
        var native=ClosureTarget(w,before,after) with{Pre=Digest(pre.GetRawText()),Post=Digest(post.GetRawText()),
            NativeBefore=before.NativeSha256,NativeAfter=after.NativeSha256};
        var line=ReviewedPeaceLine(w,ReadClosure(w)!)!;
        var order=edit(original.Primary,n=>{
            n["Turn"]=9;n["EmpireIndex"]=1;n["Round"]=4;n["SubPhaseIndex"]=2;n["SubPhase"]=24;
            n["PhaseKind"]="WakeUp";n["ReceiptId"]=id;n["ToolCallId"]="sample";n["Outcome"]="Applied";
            n["Parameters"]=JsonNode.Parse(w.Parameters.GetRawText());n["VerificationMessage"]=line[9..];
        });
        var sidecar=edit(order,n=>{
            n["Request"]=JsonNode.Parse(D(new{ExpectedTurn=9,Commands=new[]{order}}).GetRawText());
            n["Response"]=JsonNode.Parse(D(new{Turn=9,EmpireIndex=1,TotalCommands=1,
                Results=new[]{edit(order,a=>a["OutcomeKind"]=1)}}).GetRawText());
        });
        J Pick(bool start){
            var treaty=new{Category="EndWar",Status="Proposed",InitiatorEmpireIndex=0,SignerEmpireIndex=1,
                TurnProposed=9,TurnRefused=(int?)null};
            return D(new{UnavailableSections=Array.Empty<string>(),Selections=new[]{new{ActionId="sample",OtherEmpireIndex=0,
                DiplomaticState=start?"War":"Peace",IsAtWar=start,Treaty=start?treaty:null}}});
        }
        var baseManifest=D(new{Status="Completed",GameId="mock",LastLoadId="mock-load",RedactedConfig=new{
            RequireManualBattles=true,ContextBudget=new{EqualBudgetResearchMode=true},
            PlayerRoundsPerTurn=80,TacticalWakeUpRounds=12,DefaultModelProfile=new{
                ProviderName="XS",Model=RelayModel,Stream=false,ParallelToolCalls=true,RequireServedModelMatch=true}}});
        J Index(bool start)=>D(new{Turn=9,Seat=1,Seq=start?10:12,SandboxFrame=start?12:15,
            Stage=start?"pre_action":"post_settle",ActionId="sample",ToolName="diplomacy",ActionType=w.Kind,
            RelativePath=start?"a":"b",Sha256=start?native.Pre:native.Post});
        string args=w.Args.GetRawText();
        void Case(string name,string expected,string? tail=suffix,string? issued=null){
            var manifest=baseManifest;
            string signed=issued??line+banner;
            var tool=D(new{ToolName="diplomacy",ProviderCallSequence=13,Turn=9,EmpireIndex=1,Round=4,
                TimestampUtc=At(16),ReceiptId=id,ToolCallId="sample",ArgumentsJson=args,Succeeded=true,OrderRows=1,
                PendingVerification=false,DegradedSoftGatePass=false,IsEndTurnGate=false,VerifiedActions=1,
                Observation=new{GameId="mock",LoadId="mock-load",Turn=9,EmpireIndex=1,InputFrame=12,ReturnedFrame=15,
                    ActionIds=new[]{"sample"},Input=Pick(true),Returned=Pick(false)},
                Delivery=new{Schema=1,InputFrame=12,ReturnedFrame=15,InputObservation=12,ReturnedObservation=15,
                    InputCapturedAtUtc=At(12),ReturnedCapturedAtUtc=At(15),BodyChars=signed.Length,BodySha256=Digest(signed)}});
            if(name=="other-selection")tool=edit(tool,x=>x["Observation"]!["Input"]!["Selections"]![0]!["Treaty"]!["SignerEmpireIndex"]=0);
            if(name=="other-observation")tool=edit(tool,x=>x["Delivery"]!["ReturnedObservation"]=16);
            string info=name=="mail"?prefix+"[Earlier agreement result":prefix;
            J Doc(bool first)=>D(new{model=RelayModel,stream=false,tools=new[]{new{type="function",function=new{name="diplomacy"}}},
                messages=new[]{new{role="system",content=!first && name=="system"?suffix:"Example"},
                    new{role="user",content=first?"Decision":info+tail}}});
            var docs=new[]{Doc(true),Doc(false)};
            J Call(int i){
                bool first=i==0;int phase=first?2:1;
                string raw=docs[i].GetRawText();
                return D(new{Turn=first?9:10,EmpireIndex=1,Round=first?4:1,SubPhaseIndex=phase,SubPhase=phase,
                    PhaseKind=first?"WakeUp":"Interactive",CallSequence=first?13:17,CallIndexWithinTurn=first?84:1,
                    TimestampUtc=At(first?10:42),Attempts=1,Succeeded=true,HttpStatusCode=200,FinishReason="tool_calls",
                    StreamRequested=false,SseChunkCount=0,ParseSucceeded=true,WireMatches=true,CommandCount=1,
                    PromptTokens=100,CompletionTokens=7,ServedModel=RelayModel,RequestedModel=RelayModel,RequestSha256=Digest(raw),
                    PromptChars=first?8:info.Length,ContinuationChars=0,CompactionApplied=false,TotalElapsedMs=800,
                    PriorRetries=Array.Empty<object>(),PriorHttpStatuses=Array.Empty<int>(),PriorConnectionFailures=new Dictionary<string,string>(),
                    ActiveToolCount=1,ActiveTools=new[]{"diplomacy"},ReturnedToolDigests=new[]{ToolDigest(first?"sample":"next","diplomacy",args)},
                    BudgetMode="EqualBudgetResearch",EffectiveInputBudgetTokens=570784,EffectiveInputTokenCap=570784,
                    ConfiguredContextWindowTokens=1000000,EffectiveOutputReserveTokens=393216,
                    BudgetCheck=new{Enforced=true,Mode="EqualBudgetResearch",ContextWindow=1000000,
                        InputLimit=570784,OutputReserve=393216,ActualInput=100,CandidateUtf8Bytes=Encoding.UTF8.GetByteCount(raw)},
                    PreviousAgreementReceiptIds=first || name is "old" or "old-conflict" or "unclaimed"?null:new[]{id}});
            }
            var src=Call(0);var next=Call(1);var open=opening;
            switch(name){
                case "manual-off":manifest=edit(manifest,n=>n["RedactedConfig"]!["RequireManualBattles"]=false);break;
                case "equal-off":manifest=edit(manifest,n=>n["RedactedConfig"]!["ContextBudget"]!["EqualBudgetResearchMode"]=false);break;
                case "missing-mode":manifest=edit(manifest,n=>n["RedactedConfig"]!.AsObject().Remove("ContextBudget"));break;
                case "source-legacy":src=edit(src,n=>n["BudgetMode"]="Legacy80K");break;
                case "legacy":next=edit(next,n=>n["BudgetMode"]="Legacy80K");break;
                case "inner-legacy":next=edit(next,n=>n["BudgetCheck"]!["Mode"]="Legacy80K");break;
                case "no-limit":next=edit(next,n=>n["BudgetCheck"]!.AsObject().Remove("InputLimit"));break;
                case "no-policy":next=edit(next,n=>n.AsObject().Remove("BudgetMode"));break;
                case "low-capacity":next=edit(next,n=>{
                    n["EffectiveInputBudgetTokens"]=32000;n["EffectiveInputTokenCap"]=32000;
                    n["BudgetCheck"]!["InputLimit"]=32000;
                });break;
                case "wrong-capacity":next=edit(next,n=>n["EffectiveInputTokenCap"]=80000);break;
                case "wrong-usage":next=edit(next,n=>n["BudgetCheck"]!["ActualInput"]=105);break;
                case "null-relation":open=edit(open,n=>n["Diplomacy"]!["MajorRelations"]!.AsArray().Add((JsonNode?)null));break;
                case "rank-leak":open=edit(open,n=>{
                    n["Meta"]!["FameLeaderboardEnabled"]=false;
                    n["Meta"]!["KnownFameStandings"]![1]!["Fame"]=999;
                });break;
                case "dup-seat":case "out-of-range":case "self-claim":case "null-seat":
                    open=edit(open,n=>{
                        var rows=n["Meta"]!["KnownFameStandings"]!.AsArray();
                        JsonObject Add(int e,bool self)=>new(){["EmpireIndex"]=e,["IsAlive"]=true,["IsSelf"]=self};
                        rows.Add(Add(name=="out-of-range"?4:2,name=="self-claim"));
                        if(name=="dup-seat")rows.Add(Add(2,false));
                        if(name=="null-seat")rows.Add((JsonNode?)null);
                    });break;
                case "wrong-step":src=edit(src,n=>n["CallIndexWithinTurn"]=24);break;
                case "reordered":next=edit(next,n=>n["CallIndexWithinTurn"]=2);break;
                case "cross-seat":next=edit(next,n=>n["EmpireIndex"]=2);break;
                case "stale":next=edit(next,n=>n["Turn"]=11);break;
                case "other-load":open=edit(open,n=>n["Meta"]!["LoadId"]="other");break;
                case "other-identity":open=edit(open,n=>n["Meta"]!["EmpireGuid"]=102);break;
                case "time-overlap":open=edit(open,n=>n["Meta"]!["CapturedAtUtc"]=At(16));break;
                case "same-clock":open=edit(open,n=>n["Meta"]!["SeatObservationSequence"]=15);break;
                case "ready":open=edit(open,n=>n["Meta"]!["IsReady"]=true);break;
                case "new-peace":open=edit(open,n=>n["Diplomacy"]!["MajorRelations"]![0]!["TurnWhenStateBegun"]=10);break;
                case "new-offer":open=edit(open,n=>n["Diplomacy"]!["MajorRelations"]![0]!["PendingTreatyPropositions"]!.AsArray().Add(new JsonObject()));break;
                case "wrong-id":next=edit(next,n=>n["PreviousAgreementReceiptIds"]![0]=new string('c',32));break;
                case "retry":next=edit(next,n=>n["Attempts"]=2);break;
                case "request-hash":next=edit(next,n=>n["RequestSha256"]=Digest("other"));break;
                case "signed-id":next=edit(next,n=>n["PreviousQueueReceiptId"]=id);break;
                case "wrong-offset":next=edit(next,n=>n["PromptChars"]=prefix.Length-1);break;
            }
            var history=new List<J>{src,next};
            if(name=="terminal")history.RemoveAt(1);
            foreach(int seq in new[]{14,15,16})
                if(seq!=15 || name!="gap")history.Add(D(new{CallSequence=seq,EmpireIndex=seq==14 && name=="intervening"?1:0,Turn=9,Succeeded=false}));
            if(name=="duplicate")history.Add(D(new{CallSequence=20,EmpireIndex=2,PreviousAgreementReceiptIds=new[]{id}}));
            var tr=new Trial(new TransitControl([order],[tool]),history.OrderBy(v=>v.I("CallSequence")).ToArray(),[Index(true),Index(false)],manifest);
            var x=new Outcome(9,1,4,13,0,w.Kind,"diplomacy",15,"Match","Match","NoFollowingRequest","NoFollowingRequest",
                true,1,1,0,12,new(9,1,12,"AsOf",true,0,0,0,0),new(9,1,15,"AsOf",true,0,0,0,0));
            if(name is "old-conflict" or "scored-conflict")x=x with{Issues=2};
            tr.directTargets.Add((x,name=="no-native"?native with{NativeAfter=null}:native));tr.byAction[(9,1,"sample")]=[x];
            tr.evidenceBySeat[(9,1)]=new[]{(row:sidecar,digest:Digest(sidecar.GetRawText()))}.ToLookup(p=>id);
            tr.expectedPlayers.Add((9,1));tr.expectedPlayers.Add((10,1));
            tr.openings[(10,1)]=40;tr.signOpeningHashes[(10,1)]=Digest(open.GetRawText());
            foreach(string key in new[]{"SingleReadyOrder","BoundEndTurnAndWakes","Ledger","SessionMarker","Submitted","EngineReady"})
                tr.CheckValue("TurnRelease",9,1,0,1,key,"1","1");
            foreach(string key in new[]{"Controllers","NoRoundCap","Barrier","NextTurn","NextFrame"})
                tr.CheckValue("TurnTransition",9,-1,0,1,key,"1","1");
            foreach(string k in new[]{"Turn","Seat","Era","Faction","Fame","Stars","StarsRequired","MoneyStockExact","MoneyNetExact",
                    "InfluenceStockExact","InfluenceNetExact","Stability","ResearchNetExact","WorldWidth","WorldHeight","Explored","Visible"})
                tr.CheckValue("SeatToPrompt",10,1,1,40,k,"1","1");
            foreach(var c in new[]{src,next}){
                int seq=c.I("CallSequence");
                tr.mixedChecks.Add(new(seq,1,"RemoteHttp",true,true,true,true,name!="provider" || seq!=17));
                tr.transitProviders.Add(seq);tr.NoteWireSize(c,docs[seq==13?0:1]);
            }
            if(name=="no-barrier")tr.checks.RemoveAll(y=>y.Key=="Barrier");
            var originalChecks=tr.checks.ToArray();
            var report=D(tr.PeaceHistoryReport(c=>docs[c.I("CallSequence")==13?0:1],
                (source,_,_,_,_,gz)=>gz?open:source=="a"?pre:post,()=>name=="resumed"));
            check(report.List("Rows").ToArray() is [var hit] && hit.S("Status")==expected &&
                hit.I("SourceIssues")==x.Issues && tr.checks.SequenceEqual(originalChecks) &&
                report.B("DiagnosticOnly") && report.I("ScoreCredit")==0 && report.I("ToolBodyCredit")==0 &&
                report.I("FeedbackCredit")==0 && report.I("HistoricalChanges")==0 && tr.wakeDeliveries.Count==0 &&
                !report.GetRawText().Contains(id) && !report.GetRawText().Contains("Private text"),"PeaceOpening."+name);
        }
        foreach(string k in new[]{"manual-off","equal-off","missing-mode","source-legacy"})Case(k,"UnboundSignature");
        foreach(string k in new[]{"legacy","inner-legacy","no-limit","no-policy","low-capacity","wrong-capacity","wrong-usage"})
            Case(k,"UnboundReceiver");
        foreach(string k in new[]{"null-relation","rank-leak","dup-seat","out-of-range","self-claim","null-seat"})
            Case(k,"OpeningNotEstablished");
        Case("old-conflict","NotReported","");Case("scored-conflict","UnboundSourceConflicts");
        Case("signed+alert","VerifiedOpeningReminder");Case("signed","VerifiedOpeningReminder",issued:line);
        Case("old","NotReported","");Case("unclaimed","UnclaimedText");Case("missing","ClaimWithoutSuffix","");
        Case("terminal","TerminalHorizon");Case("resumed","ContinuationNotAssessed");Case("intervening","MisplacedClaim");Case("cross-seat","OtherSeatClaim");
        Case("gap","UnboundSequence");Case("wrong-step","UnboundSignature");Case("wrong-id","UnboundClaim");Case("duplicate","AmbiguousClaim");
        Case("signed-id","AmbiguousClaim");Case("wrong-offset","UnresolvedPrefix");Case("mail","AmbiguousBoundary");
        Case("no-native","UnboundSource");Case("no-barrier","UnboundTurn");
        Case("system","AmbiguousBoundary");Case("extra-prefix","UnresolvedPrefix","\nadditional"+suffix);
        foreach(string k in new[]{"retry","provider","request-hash"})Case(k,"UnboundReceiver");
        foreach(string k in new[]{"reordered","stale"})Case(k,"NotNextOpening");
        foreach(string k in new[]{"other-load","other-identity","time-overlap","same-clock","ready","new-peace","new-offer"})
            Case(k,"OpeningNotEstablished");
        foreach(string k in new[]{"other-selection","other-observation"})Case(k,"UnboundOrderOrBody");
        Case("changed-alert","UnboundOrderOrBody",issued:line+banner.Replace("E0","E2"));
        Case("changed-terms","UnboundOrderOrBody",issued:line+" Paid 0.");
        foreach(string k in new[]{"T9","E1","F15","E0","SignTreaty","Peace.","T10","F40","Do not repeat"})
            Case("edit-"+k,"ClaimTextConflict",suffix.Replace(k,"changed"));
        Case("double","ClaimTextConflict",suffix+suffix);Case("truncated","ClaimTextConflict",suffix.TrimEnd());
    }
}
