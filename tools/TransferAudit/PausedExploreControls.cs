using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static readonly string[] PausedExploreInjections=[
        "running","held-opening","outage","ended","result","missing-end","missing-seal","bad-seal","seal-case",
        "manifest-count","same-horizon","no-receiver","foreign-turn","foreign-run","foreign-game","foreign-load",
        "wrong-frame","wrong-next","wrong-prep","duplicate-key","unknown-key","invalid-json","invalid-optional",
        "missing-boundary","linked-boundary","claimed","late-claim","later-opening","later-control","denied-directory",
        "unverified","wrong-start","expired","missing-seat","duplicate-seat","unsorted-memory","seat-as-text",
        "wrong-controller","wrong-controller-frame","extra-file","missing-key","path-alias","rooted","missing-ledger",
        "changed-journal","forged-digest","truncated","reordered","cap","unplayed","ended-turn","next-skip","next-rewind",
        "next-frame","missing-view","bad-view-path","bad-view-ref","unowned","owner-hash","owner-seat","owner-size",
        "owner-later","bad-count","later-call","replaced-ledger","off-roster","bad-opening"];

    // Assemble only synthetic metadata. New JSON mutations get fresh seals so
    // structural checks must reject them independently of digest comparison.
    static (J Manifest,ExplorePauseFiles Files) PausedExploreFixture(J original,string mode,
        List<J> calls,List<J> tools,List<J> orders,List<J> pages,Func<J,Action<JsonNode>,J> edit)
    {
        J D(object value)=>JsonSerializer.SerializeToElement(value);
        byte[] Bytes(string value)=>Encoding.UTF8.GetBytes(value);
        byte[] Data(object value)=>JsonSerializer.SerializeToUtf8Bytes(value);
        int Frame(int t)=>190+90*(t-11);
        int first=mode is "same-horizon" or "no-receiver"?10:11;
        int last=first==10?11:mode=="received-last"?12:13;
        int next=last+1;
        string pause=$"operator_pauses/before_{next:D4}.json";
        string control=$"operator_control/turn_{last:D4}.json";

        for(int i=0;i<pages.Count;i++){
            var p=pages[i];
            if(p.I("Seat")!=2)continue;
            string canonical=$"action_views/T0011_E2_seq{p.I("Seq"):D4}_{p.S("Stage")}.json";
            pages[i]=edit(p,n=>{
                n["Deduplicated"]=false;n["Bytes"]=128;n["RelativePath"]=canonical;
                if(i==0 && mode=="bad-view-path")n["RelativePath"]="../a";
                if(i==0 && mode=="bad-view-ref")n["RelativePath"]="action_views/T0011_E2_seq0010_pre_action.json";
                if(i==0 && mode=="unowned")n["Deduplicated"]=true;
            });
        }
        if(mode.StartsWith("owner",StringComparison.Ordinal)){
            const string shared="action_views/T0011_E2_seq0010_post_accept.json";
            var source=edit(pages[0],n=>{
                n["Seq"]=10;n["Stage"]="post_accept";n["RelativePath"]=shared;n["ActionId"]="queue_0";
                n["ToolName"]="city_queue";n["ActionType"]="enqueue_construction";
                if(mode=="owner-hash")n["Sha256"]=Digest("moved");
                if(mode=="owner-seat")n["Seat"]=1;
                if(mode=="owner-size")n["Bytes"]=127;
                if(mode=="owner-later")n["TimestampUtc"]=DateTimeOffset.UnixEpoch.AddDays(9).ToString("O");
            });
            pages[0]=edit(pages[0],n=>{n["RelativePath"]=shared;n["Deduplicated"]=true;});
            pages.Insert(0,source);
        }
        if(mode=="later-call")calls.Add(D(new{Turn=next,EmpireIndex=0,CallSequence=8}));
        var metrics=new List<string>();
        for(int t=first;t<=last;t++){
            var metric=D(new{Turn=t,Played=true,RoundCapAutoFinalizedSessions=0,OpeningFrame=Frame(t),
                EndGameStatus="Playing",Following=new{Turn=t+1,Frame=Frame(t+1),Status="Playing"}});
            if(t==first)metric=edit(metric,n=>{
                if(mode=="cap")n["RoundCapAutoFinalizedSessions"]=1;
                if(mode=="unplayed")n["Played"]=false;
                if(mode=="ended-turn")n["Following"]!["Status"]="EndGame";
                if(mode=="next-skip")n["Following"]!["Turn"]=t+2;
                if(mode=="next-rewind")n["Following"]!["Frame"]=Frame(t);
            });
            if(t==last && mode=="next-frame")metric=edit(metric,n=>n["Following"]!["Frame"]=Frame(next)+1);
            if(t==12 && mode=="bad-opening")metric=edit(metric,n=>n["OpeningFrame"]=Frame(12)+1);
            metrics.Add(metric.GetRawText());
        }
        if(mode=="truncated")metrics.RemoveAt(metrics.Count-1);
        if(mode=="reordered")metrics.Reverse();

        var reference=new{Verified=mode!="unverified",Id="setup",GameId="g",LoadId="l",
            Turn=mode=="wrong-start"?first-1:first,StopTurn=mode=="expired"?next:next+2,SandboxFrame=Frame(first),
            Players=mode is "missing-seat" or "off-roster"?new[]{1,3}:new[]{1,2,3}};
        var held=new{Schema=1,Mode="IndependentPlayerOpening",RunId="run",GameId="g",LoadId="l",
            PreparationId=mode=="wrong-controller"?"wrong":"setup",Turn=last,
            SandboxFrame=Frame(last)+(mode=="wrong-controller-frame"?1:0)};
        byte[] Rows(List<J> rows)=>Bytes(string.Concat(rows.Select(r=>r.GetRawText()+"\r\n")));
        var files=new Dictionary<string,byte[]>(StringComparer.Ordinal){
            ["scenario_reference.json"]=Data(reference),[control]=Data(held),
            ["turn_metrics.jsonl"]=Bytes(string.Join("\n",metrics)+"\n"),
            ["llm_calls.jsonl"]=Rows(calls),["tool_calls.jsonl"]=Rows(tools),["action_audit.jsonl"]=Rows(orders)
        };
        if(mode=="replaced-ledger")files["tool_calls.jsonl"]=Rows(tools.AsEnumerable().Reverse().ToList());
        var hashes=files.ToDictionary(x=>x.Key,x=>Digest(x.Value),StringComparer.Ordinal);
        if(mode=="extra-file")hashes["external.json"]=Digest("other");
        if(mode=="missing-key")hashes.Remove("llm_calls.jsonl");
        if(mode is "path-alias" or "rooted"){
            hashes.Remove(control);
            hashes[mode=="rooted"?"/unexpected":"../unexpected"]=Digest(files[control]);
        }
        if(mode=="changed-journal")files["llm_calls.jsonl"]=Bytes("{}");
        if(mode=="forged-digest")hashes[control]=new string('A',64);
        var boundary=D(new{RunId="run",GameId="g",LoadId="l",PreparationId="setup",NextTurn=next,NextFrame=Frame(next),
            Memories=new[]{new{Seat=1},new{Seat=2},new{Seat=3}},Journals=hashes});
        boundary=edit(boundary,n=>{
            if(mode!="legacy-boundary")n["ClosingReceiptsSha256"]=mode=="invalid-optional"?"":Digest("checkpoint");
            if(mode=="foreign-run")n["RunId"]="different";
            if(mode=="foreign-game")n["GameId"]="different";
            if(mode=="foreign-load")n["LoadId"]="different";
            if(mode=="wrong-next")n["NextTurn"]=next+1;
            if(mode=="wrong-frame")n["NextFrame"]=Frame(next)-1;
            if(mode=="wrong-prep")n["PreparationId"]="other";
            if(mode=="duplicate-seat")n["Memories"]![2]!["Seat"]=2;
            if(mode=="unsorted-memory"){n["Memories"]![0]!["Seat"]=2;n["Memories"]![1]!["Seat"]=1;}
            if(mode=="seat-as-text")n["Memories"]![1]!["Seat"]="2";
            if(mode=="off-roster")n["Memories"]!.AsArray().RemoveAt(1);
            if(mode=="unknown-key")n["extra"]=true;
        });
        string raw=boundary.GetRawText();
        if(mode=="duplicate-key")raw="{\"NextTurn\":0,"+raw[1..];
        files[pause]=Bytes(mode=="invalid-json"?"{":raw);
        if(mode=="missing-ledger")files.Remove("action_audit.jsonl");
        var manifest=edit(original,n=>{
            n["Status"]=mode switch{"running"=>"Running","outage"=>"PausedProviderOutage",_=>"Paused"};
            n["NumberOfMajorEmpires"]=4;n["RunId"]="run";n["ConfirmedGameEnd"]=mode=="ended";n["GameResult"]=null;
            if(mode=="missing-end")n.AsObject().Remove("ConfirmedGameEnd");
            if(mode=="result")n["GameResult"]=new JsonObject();
            n["FirstRecordedTurn"]=mode=="foreign-turn"?first+1:first;n["LastRecordedTurn"]=last;
            n["TotalTurnsCompleted"]=last-first+1+(mode=="manifest-count"?1:0);
            n["TotalLlmCalls"]=calls.Count+(mode=="bad-count"?1:0);n["TotalToolCalls"]=tools.Count;
            n["TotalCommandsExecuted"]=orders.Count;n["StandingsObservedTurn"]=next;n["StandingsObservedFrame"]=Frame(next);
            string sha=Digest(files[pause]);
            if(mode!="missing-seal")n["BoundaryPauseSha256"]=mode switch{
                "bad-seal"=>Digest("other"),"seal-case"=>sha.ToLowerInvariant(),_=>sha};
        });
        int checkedClaims=0;
        Stream Open(string name){
            if(name==pause && mode=="linked-boundary")throw new InvalidDataException("Linked boundary.");
            if(name==pause && mode=="missing-boundary" || name=="action_audit.jsonl" && mode=="missing-ledger")
                throw new FileNotFoundException();
            if(!files.TryGetValue(name,out var bytes))throw new Exception("Unapproved boundary input");
            return new MemoryStream(bytes,false);
        }
        bool Absent(string name){
            if(mode=="denied-directory")throw new UnauthorizedAccessException();
            if(name==pause+".claimed")return mode!="claimed" && (mode!="late-claim" || ++checkedClaims==1);
            if(name==$"turns/turn_{next:D4}")return mode!="later-opening";
            if(name==$"operator_control/turn_{next:D4}.json")return mode!="later-control";
            throw new Exception("Unapproved boundary check");
        }
        return (manifest,new(Open,Absent));
    }
}
