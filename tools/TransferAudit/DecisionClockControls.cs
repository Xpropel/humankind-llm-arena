using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only synthetic JSON. Stand in for the two existing byte-verification boundaries,
    // then exercise the actual provider/ledger, timing and view-identity comparison.
    static void DecisionClockControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> edit)
    {
        void Check(bool ok,string name)=>verify(ok,"decision-clock."+name);
        const long observation=4_294_967_919L;
        const string sentinel="SYNTHETIC_HIDDEN_TEXT";
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        string At(int s)=>DateTimeOffset.UnixEpoch.AddHours(2).AddSeconds(s).ToString("O");
        var manifest=Data(new{GameId="fixture-game",LastLoadId="fixture-load",
            RedactedConfig=new{PlayerRoundsPerTurn=47,TacticalWakeUpRounds=8}});
        var request=Data(new{model=RelayModel,stream=false,messages=new[]{
            new{role="system",content="test"},new{role="user",content=sentinel}}});
        var raw=request.GetRawText();
        J Page(int f=12,long n=observation,int s=3,int e=1,int turn=6)=>Data(new{
            Meta=new{GameId="fixture-game",LoadId="fixture-load",Turn=turn,EmpireIndex=e,
                EmpireGuid=88,IsAlive=true,SandboxFrame=f,SeatObservationSequence=n,CapturedAtUtc=At(s)},
            UnavailableSections=Array.Empty<string>(),Private=sentinel});
        J Call(int seq=2,int phase=1,int r=1)=>Data(new{
            CallSequence=seq,Turn=6,EmpireIndex=1,Round=r,SubPhase=phase,SubPhaseIndex=phase,
            PhaseKind=phase==1?"Interactive":"WakeUp",CallIndexWithinTurn=(phase-1)*47+r,
            Attempts=1,Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,StreamRequested=false,
            WireMatches=true,SseChunkCount=0,RequestedModel=RelayModel,ServedModel=RelayModel,
            TimestampUtc=At(seq==1?5:10),TotalElapsedMs=1000,FinishReason="tool_calls",
            PromptTokens=20,CompletionTokens=10,OutputCapExceeded=false,RequestSha256=Digest(raw),
            BudgetCheck=new{Enforced=true,CandidateUtf8Bytes=Encoding.UTF8.GetByteCount(raw)},
            ReturnedToolDigests=new[]{ToolDigest("t"+seq,"view_panel","{}")},
            DecisionView=new{Schema=1,Turn=6,Seat=1,Frame=12,SeatObservation=observation,CapturedAtUtc=At(3)}});
        J Tool(int seq,int r,int s,long n)=>Data(new{Turn=6,EmpireIndex=1,Round=r,
            ProviderCallSequence=seq,ToolCallId="t"+seq,ToolName="view_panel",ArgumentsJson="{}",
            Delivery=new{Schema=1,InputFrame=12,InputObservation=n,InputCapturedAtUtc=At(s),
                ReturnedFrame=12,ReturnedObservation=n,ReturnedCapturedAtUtc=At(s)}});
        var baseline=Call();
        var seen=Page();
        Trial Build(J c,J? opening=null,J[]? stages=null,string mode="",J? prior=null)
        {
            stages??=[];
            var index=stages.Select((v,i)=>Data(new{Turn=v.P("Meta").I("Turn"),Seat=v.P("Meta").I("EmpireIndex"),
                Seq=i+1,SandboxFrame=v.P("Meta").I("SandboxFrame"),TimestampUtc=At(13),
                Sha256=Digest(v.GetRawText()).ToLowerInvariant()})).ToArray();
            if(mode=="bad-echo")index[0]=edit(index[0],n=>n["SeatObservationSequence"]=2);
            var current=Tool(2,c.I("Round"),mode=="early-input"?2:12,mode=="early-input"?observation-1:observation+10);
            if(mode=="other-seat")current=edit(current,n=>n["EmpireIndex"]=3);
            if(mode=="reused-id")current=edit(current,n=>n["ToolCallId"]="t1");
            if(mode=="early-output")current=edit(current,n=>{
                var d=n["Delivery"]!;
                d["InputObservation"]=null;d["InputCapturedAtUtc"]=null;
                d["ReturnedObservation"]=observation-1;d["ReturnedCapturedAtUtc"]=At(2);
            });
            var batch=new List<J>();
            if(prior.HasValue)batch.Add(Tool(1,1,mode=="expired"?6:3,mode=="expired"?observation+1:observation));
            if(mode!="pending")batch.Add(current);
            J[] logged=prior.HasValue ? new[]{prior.Value,c} : new[]{c};
            var trial=new Trial(new TransitControl([],batch.ToArray()),logged,index,manifest);
            if(mode!="no-provider")trial.transitProviders.Add(2);
            trial.mixedChecks.Add(new(2,1,"RemoteHttp",true,true,true,true,mode!="failed-passage"));
            if(mode!="no-wire")trial.NoteWireSize(c,request);
            if(opening is {} v0){
                string hash=Digest(v0.GetRawText());
                int frame=v0.P("Meta").I("SandboxFrame");
                trial.openings[(6,1)]=frame;
                if(mode!="no-key")trial.signOpeningHashes[(6,1)]=hash;
                trial.RememberDecisionView(v0,hash,true,6,1,frame);
            }
            if(mode!="unvisited")foreach(var v in stages){
                var a=v.P("Meta");
                trial.RememberDecisionView(v,Digest(v.GetRawText()).ToLowerInvariant(),false,
                    a.I("Turn"),a.I("EmpireIndex"),a.I("SandboxFrame"));
            }
            return trial;
        }
        void Expect(string test,string state,Trial trial,string? source=null)
        {
            var row=trial.DecisionComparison(trial.calls[^1]);
            Check(row==new DecisionFinding(2,state,source),test);
        }

        Expect("opening","SameRead",Build(baseline,seen),"Opening");
        Expect("indexed-later","SameRead",Build(baseline,null,[seen]),"Action");
        Expect("deduplicated","SameRead",Build(baseline,seen,[seen,seen]),"Both");
        Expect("same-frame-other","SameFrameOtherRead",Build(baseline,Page(12,observation-1,1)));
        Expect("same-frame-later","SameFrameOtherRead",Build(baseline,null,[Page(12,observation+1,11)]));
        Expect("no-nearest","NoFrame",Build(baseline,Page(11,observation-1,1)));
        Expect("other-turn-seat","NoFrame",Build(baseline,null,[Page(e:0),Page(turn:7)]));
        Expect("unvisited","ArchiveIncomplete",Build(baseline,null,[seen],"unvisited"));
        Expect("missing-key","ArchiveIncomplete",Build(baseline,seen,mode:"no-key"));
        Expect("partial-echo","ArchiveIncomplete",Build(baseline,null,[seen],"bad-echo"));
        Expect("same-time-new-sequence","ArchiveConflict",Build(baseline,Page(n:observation-1)));
        Expect("same-sequence-new-time","ArchiveConflict",Build(baseline,Page(s:2)));
        Expect("frame-only-change","ArchiveConflict",Build(baseline,Page(f:11)));
        Expect("reversed-sequence","ArchiveConflict",Build(baseline,Page(n:observation-1,s:4)));
        Expect("different-digests","ArchiveConflict",Build(baseline,seen,[edit(seen,n=>n["Private"]="alternate")]));
        Expect("other-owner","ArchiveConflict",Build(baseline,seen,[edit(Page(13,observation+1,11),n=>n["Meta"]!["EmpireGuid"]=42)]));
        Expect("superseded","ClockConflict",Build(baseline,seen,[Page(13,observation+1,6)]));
        Expect("earlier-input","ClockConflict",Build(baseline,seen,mode:"early-input"));
        Expect("earlier-return","ClockConflict",Build(baseline,seen,mode:"early-output"));
        // Remove only a tool endpoint's clocks, keeping the provider, marker and opening bound.
        // No current result can precede the selection, and no earlier result can follow it.
        Trial Legacy(bool current,object? delivery,bool opening=true,int frame=12)
        {
            var call=edit(Call(r:current?1:2),n=>n["DecisionView"]!["Frame"]=frame);
            var trial=Build(call,opening?Page(f:frame):null,prior:current?null:Call(1));
            trial.tools[0]=edit(trial.tools[0],n=>n["Delivery"]=JsonSerializer.SerializeToNode(delivery));
            return trial;
        }
        Expect("old-prior-return","ClockConflict",Legacy(false,new{Schema=1,InputFrame=12,ReturnedFrame=13}));
        Expect("old-prior-input","ClockConflict",Legacy(false,new{Schema=1,InputFrame=13}));
        Expect("old-current-input","ClockConflict",Legacy(true,new{Schema=1,InputFrame=11,ReturnedFrame=12}));
        Expect("old-current-return","ClockConflict",Legacy(true,new{Schema=1,ReturnedFrame=11}));
        Expect("old-forward-prior","SameRead",Legacy(false,new{Schema=1,InputFrame=11,ReturnedFrame=12}),"Opening");
        Expect("old-forward-current","SameRead",Legacy(true,new{Schema=1,InputFrame=12,ReturnedFrame=13}),"Opening");
        Expect("old-zero-is-earlier","ClockConflict",Legacy(true,new{Schema=1,InputFrame=0}));
        Expect("old-zero-prior","SameRead",Legacy(false,new{Schema=1,ReturnedFrame=0}),"Opening");
        Expect("old-zero-equal","SameRead",Legacy(true,new{Schema=1,InputFrame=0,ReturnedFrame=0},frame:0),"Opening");
        Expect("old-bounds-no-proof","NoFrame",Legacy(true,new{Schema=1,InputFrame=12},opening:false));
        Expect("old-partial-time","ClockConflict",Legacy(true,new{Schema=1,InputFrame=12,InputCapturedAtUtc=At(12)}));
        Expect("old-partial-observation","ClockConflict",Legacy(false,new{Schema=1,ReturnedFrame=12,ReturnedObservation=observation}));
        foreach(bool current in new[]{false,true}){
            string which=current?"current":"prior";
            Expect("old-no-delivery-"+which,"SameRead",Legacy(current,null),"Opening");
            Expect("old-no-frame-"+which,"SameRead",Legacy(current,new{Schema=1}),"Opening");
            Expect("old-null-frame-"+which,"SameRead",Legacy(current,new{Schema=1,InputFrame=(int?)null,ReturnedFrame=(int?)null}),"Opening");
            foreach(var (name,value) in new (string,object)[]{("sentinel",-1),("negative",-2),("text","12"),
                ("fraction",12.5m),("overflow",2147483648L),("flag",false)})
                Expect("old-invalid-"+which+"-"+name,"ClockConflict",Legacy(current,
                    current?(object)new{Schema=1,InputFrame=value}:new{Schema=1,ReturnedFrame=value}));
        }
        foreach(string k in new[]{"no-wire","no-provider","failed-passage","pending","other-seat","reused-id"})
            Expect(k,"UnverifiedRequest",Build(baseline,seen,mode:k));

        J Change(Action<JsonNode> mutate)=>edit(baseline,n=>mutate(n["DecisionView"]!));
        void Alter(string key,Action<JsonNode> f,string expected="InvalidMarker")=>
            Expect(key,expected,Build(Change(f),seen));
        Alter("version",j=>j["Schema"]=2);
        Alter("alias",j=>{j.AsObject().Remove("SeatObservation");j["ObservationSequence"]=observation;});
        Alter("extra",j=>j["Metadata"]=sentinel);
        Alter("wrong-turn",j=>j["Turn"]=7,"ScopeConflict");
        Alter("wrong-seat",j=>j["Seat"]=0,"ScopeConflict");
        Alter("no-frame",j=>j["Frame"]=-1);
        Alter("zero",j=>j["SeatObservation"]=0);
        Alter("fraction",j=>j["SeatObservation"]=1.5m);
        Alter("overflow",j=>j["SeatObservation"]=ulong.MaxValue);
        Alter("typed",j=>j["SeatObservation"]=observation.ToString());
        Alter("not-utc",j=>j["CapturedAtUtc"]="1970-01-01T03:00:03+01:00");
        Alter("zone-missing",j=>j["CapturedAtUtc"]="1970-01-01T02:00:03");
        Alter("fraction-lost",j=>j["CapturedAtUtc"]="1970-01-01T02:00:03.00000001Z");
        Alter("default",j=>j["CapturedAtUtc"]="0001-01-01T00:00:00Z");
        Alter("future",j=>j["CapturedAtUtc"]=At(10),"ClockConflict");
        Alter("in-flight",j=>j["CapturedAtUtc"]=At(9),"UnverifiedTime");
        Expect("typed-z","SameRead",Build(Change(j=>j["CapturedAtUtc"]="1970-01-01T02:00:03Z"),seen),"Opening");
        void CallEdit(string key,Action<JsonNode> editCall,string expected)=>
            Expect(key,expected,Build(edit(baseline,editCall),seen));
        CallEdit("legacy",j=>j.AsObject().Remove("DecisionView"),"Unmarked");
        CallEdit("null",j=>j["DecisionView"]=null,"InvalidMarker");
        CallEdit("renamed",j=>{j["decisionView"]=j["DecisionView"]!.DeepClone();j.AsObject().Remove("DecisionView");},"InvalidMarker");
        CallEdit("both-names",j=>j[" decisionview "]=j["DecisionView"]!.DeepClone(),"InvalidMarker");
        CallEdit("underscore",j=>j["decision_view"]=true,"InvalidMarker");
        CallEdit("wrong-index",j=>j["CallIndexWithinTurn"]=7,"UnverifiedRequest");
        CallEdit("wrong-phase",j=>j["SubPhase"]=4,"UnverifiedRequest");
        CallEdit("failed",j=>j["Succeeded"]=false,"UnverifiedRequest");
        CallEdit("no-wire-match",j=>j["WireMatches"]=false,"UnverifiedRequest");
        CallEdit("digest",j=>j["RequestSha256"]=new string('A',64),"UnverifiedRequest");
        CallEdit("invalid-time",j=>j["TimestampUtc"]=true,"ClockConflict");
        CallEdit("no-duration",j=>j["TotalElapsedMs"]=null,"ClockConflict");
        CallEdit("offset-bound",j=>j["TotalElapsedMs"]=7000,"UnverifiedTime");
        Expect("offset-inside","SameRead",Build(edit(baseline,j=>j["TotalElapsedMs"]=6999.99m),seen),"Opening");
        var rawCall=baseline.GetRawText();
        foreach(var field in new[]{"DecisionView","SeatObservation"}){
            string token="\""+field+"\":";
            var doubled=Parse(rawCall.Replace(token,token+"null,"+token));
            Check(!UniqueKeys(doubled),"ledger-rejects-"+field);
            Expect("repeat-"+field,"InvalidMarker",Build(doubled,seen));
        }

        foreach(var field in new[]{"GameId","LoadId","Turn","EmpireIndex","SeatObservationSequence",
            "CapturedAtUtc","EmpireGuid","IsAlive"})
            Expect("archive-"+field,"ArchiveIncomplete",Build(baseline,edit(seen,n=>n["Meta"]![field]=null)));
        Expect("gaps","ArchiveIncomplete",Build(baseline,edit(seen,n=>n["UnavailableSections"]=new JsonArray("gap"))));
        Expect("consecutive-same-read","SameRead",Build(Call(r:2),seen,prior:Call(1)),"Opening");
        Expect("wake-stride","SameRead",Build(Call(phase:2),seen,prior:Call(1)),"Opening");
        Expect("round-gap","ClockConflict",Build(Call(r:3),seen,prior:Call(1)));
        Expect("older-than-prior-result","ClockConflict",Build(Call(r:2),seen,mode:"expired",prior:Call(1)));
        var newer=edit(Call(1),j=>{j["DecisionView"]!["SeatObservation"]=observation+1;j["DecisionView"]!["CapturedAtUtc"]=At(4);});
        Expect("older-than-prior-selection","ClockConflict",Build(Call(r:2),seen,prior:newer));

        var tr=Build(baseline,seen,[seen,seen]);
        int initial=tr.checks.Count;
        var doc=Data(tr.DecisionViewReport());
        Check(doc.B("DiagnosticOnly") && doc.I("ScoreCredit")==0 && doc.I("DeliveryCredit")==0 &&
              doc.P("Counts").I("SameRead")==1 && doc.List("Rows").Count()==1 &&
              tr.decisionImages.Count==2 && tr.checks.Count==initial && tr.timings.Count==0 &&
              tr.directByView.Count==0 && doc.GetRawText()==Data(tr.DecisionViewReport()).GetRawText(),"isolated");
        Check(!new[]{sentinel,manifest.S("GameId"),manifest.S("LastLoadId"),observation.ToString(),At(3),
              baseline.S("RequestSha256"),Digest(seen.GetRawText())}.Any(v=>doc.GetRawText().Contains(v,StringComparison.OrdinalIgnoreCase)),
              "no-sensitive-output");
    }
}
