using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // Bind a closed prefix for the historical setting diagnostic only. A pause
    // never substitutes for a Completed run, a native sample or an actual reply.
    sealed record ExplorePause(int First,int Last,int[] Seats);
    sealed record ExplorePauseFiles(Func<string,Stream> Open,Func<string,bool> Absent);
    ExplorePause? explorePause;
    bool explorePauseChecked;

    static bool PauseReadFailure(Exception ex)=>ex is IOException or UnauthorizedAccessException or
        System.Security.SecurityException or InvalidDataException or ArgumentException or InvalidOperationException or
        JsonException or NotSupportedException or OverflowException or CryptographicException;

    bool PausedExploreHistory(Outcome o)
    {
        if(live || preparation || m.S("Status")!="Paused" ||
           o.Turn<m.I("FirstRecordedTurn") || o.Turn>=m.I("LastRecordedTurn"))return false;
        if(!explorePauseChecked)BindExplorePause(new(OpenPauseFile,UnusedPausePath));
        return explorePause is {} segment && segment.First<=o.Turn && o.Turn<segment.Last &&
            segment.Seats.Contains(o.Seat);
    }

    // Child checks all descendants. Also refuse a linked run root or ancestor.
    // Only the fixed names below and numeric turn components reach the filesystem.
    string PausePath(string relative)
    {
        for(DirectoryInfo? p=new(path);p!=null;p=p.Parent)
            if((p.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Linked archive.");
        return Child(relative);
    }

    Stream OpenPauseFile(string relative)
    {
        string name=PausePath(relative);
        if((File.GetAttributes(name)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)
            throw new InvalidDataException("Invalid boundary file.");
        return new FileStream(name,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
    }

    bool UnusedPausePath(string relative)
    {
        string name=PausePath(relative);
        // An inaccessible directory or a dangling link is not evidence of absence.
        return !Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(name)!,Path.GetFileName(name)).Any();
    }

    void BindExplorePause(ExplorePauseFiles files)
    {
        if(explorePauseChecked)return;
        explorePauseChecked=true;
        try{explorePause=ReadExplorePause(files);}
        catch(Exception ex) when(PauseReadFailure(ex)){
            // Never emit paths, JSON, player data or exception messages.
            explorePause=null;
        }
    }

    ExplorePause? ReadExplorePause(ExplorePauseFiles files)
    {
        int first=m.I("FirstRecordedTurn"),last=m.I("LastRecordedTurn"),count=m.I("TotalTurnsCompleted");
        string run=m.S("RunId"),digest=m.S("BoundaryPauseSha256");
        if(live || preparation || !DecisionKeys(m) || m.S("Status")!="Paused" || !FieldFalse(m,"ConfirmedGameEnd") ||
           m.P("GameResult").ValueKind!=K.Null || first<1 || last<=first || last==int.MaxValue || count!=last-first+1 ||
           string.IsNullOrWhiteSpace(run) || string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) ||
           !UpperDigest(digest) || m.I("StandingsObservedTurn")!=last+1 ||
           m.I("TotalLlmCalls")!=calls.Length || m.I("TotalToolCalls")!=tools.Length ||
           m.I("TotalCommandsExecuted")!=orders.Length ||
           calls.Concat(tools).Concat(orders).Any(x=>x.I("Turn")<first || x.I("Turn")>last))return null;

        int next=last+1;
        string pause=$"operator_pauses/before_{next:D4}.json",control=$"operator_control/turn_{last:D4}.json";
        bool Clear()=>files.Absent(pause+".claimed") && files.Absent($"turns/turn_{next:D4}") &&
            files.Absent($"operator_control/turn_{next:D4}.json");
        if(!Clear())return null;

        // Hold only bounded headers temporarily. Do not restore rejections,
        // diplomatic proposals, saved notes, or any continuation state.
        J Header(string name,string expected)
        {
            using var stream=files.Open(name);
            long length=stream.Length;
            if(length<=0 || length>16*1024*1024)return default;
            byte[] data=new byte[(int)length];
            stream.ReadExactly(data);
            return stream.ReadByte()==-1 && Digest(data)==expected?Parse(data):default;
        }
        var mark=Header(pause,digest);
        var journals=mark.P("Journals");
        string prep=mark.S("PreparationId");
        int frame=mark.I("NextFrame");
        bool closing=mark.P("ClosingReceiptsSha256").ValueKind!=K.Undefined;
        if(!DecisionKeys(mark) || mark.EnumerateObject().Count()!=(closing?9:8) ||
           closing && !UpperDigest(mark.S("ClosingReceiptsSha256")) ||
           mark.S("RunId")!=run || mark.S("GameId")!=game || mark.S("LoadId")!=load ||
           string.IsNullOrWhiteSpace(prep) || mark.I("NextTurn")!=next || frame<1 ||
           m.I("StandingsObservedFrame")!=frame || !DecisionKeys(journals) || !WholeObject(journals,6))return null;

        // Never open a property name supplied by the archive. Hash the six
        // writer-defined files and bind the loaded rows to the same bytes.
        string[] names=["scenario_reference.json","turn_metrics.jsonl","llm_calls.jsonl","tool_calls.jsonl",
            "action_audit.jsonl",control];
        if(names.Any(n=>!UpperDigest(journals.S(n))))return null;
        var reference=Header(names[0],journals.S(names[0]));
        var final=Header(control,journals.S(control));
        if(!DecisionKeys(reference) || !reference.B("Verified") || reference.S("Id")!=prep ||
           reference.S("GameId")!=game || reference.S("LoadId")!=load || reference.I("Turn")!=first ||
           reference.I("StopTurn")<=next || reference.I("SandboxFrame")<0 ||
           !DecisionKeys(final) || final.I("Schema")!=1 || final.S("Mode")!="IndependentPlayerOpening" ||
           final.S("RunId")!=run || final.S("PreparationId")!=prep || final.S("GameId")!=game ||
           final.S("LoadId")!=load || final.I("Turn")!=last || final.I("SandboxFrame")<0)return null;
        int[] roster=reference.List("Players").Select(x=>x.ValueKind==K.Number && x.TryGetInt32(out int k)?k:-1).Order().ToArray();
        var seats=mark.List("Memories").Select(x=>DecisionKeys(x)?x.I("Seat"):-1).ToArray();
        if(roster.Length==0 || roster.Distinct().Count()!=roster.Length ||
           roster.Any(e=>e<0 || e>=m.I("NumberOfMajorEmpires")) || !seats.SequenceEqual(roster))return null;

        bool Lines(string name,J[]? loaded)
        {
            using var file=files.Open(name);
            // Hash the exact bytes that we inspect, including the original line endings.
            using var sha=SHA256.Create();
            using var input=new CryptoStream(file,sha,CryptoStreamMode.Read);
            using var reader=new StreamReader(input,new UTF8Encoding(false,true),false);
            int i=0,prior=-1;
            while(reader.ReadLine() is string line){
                if(loaded!=null){
                    if(i>=loaded.Length || loaded[i++].GetRawText()!=line)return false;
                    continue;
                }
                var metric=Parse(line);
                var following=metric.P("Following");
                int opened=metric.I("OpeningFrame");
                if(i>=count || !DecisionKeys(metric) || !DecisionKeys(following) || !metric.B("Played") ||
                   metric.I("Turn")!=first+i || metric.I("RoundCapAutoFinalizedSessions")!=0 ||
                   metric.S("EndGameStatus")=="EndGame" || following.S("Status")=="EndGame" ||
                   following.I("Turn")!=first+i+1 || opened<0 || opened<prior || following.I("Frame")<=opened ||
                   openings.Any(x=>x.Key.Item1==first+i && x.Value!=opened) ||
                   i==0 && opened!=reference.I("SandboxFrame") ||
                   i==count-1 && opened!=final.I("SandboxFrame"))return false;
                prior=following.I("Frame");i++;
            }
            return (loaded!=null ? i==loaded.Length : i==count && prior==frame) &&
                sha.Hash is {} bytes && Convert.ToHexString(bytes)==journals.S(name);
        }
        return Lines(names[1],null) && Lines(names[2],calls) && Lines(names[3],tools) && Lines(names[4],orders) && Clear()
            ?new(first,last,roster):null;
    }

    // A prior queue action can own a deduplicated page. Follow the first
    // indexed owner at the same seat, turn and frame, never a supplied alias.
    bool PausedExplorePage(J entry)
    {
        int t=entry.I("Turn"),e=entry.I("Seat"),seq=entry.I("Seq");
        string hash=entry.S("Sha256");
        var owners=views.Where(x=>x.I("Seat")==e && x.S("Sha256").Same(hash) && x.I("Seq")<=seq &&
            FieldFalse(x,"Deduplicated")).Take(2).ToArray();
        if(owners is not [var owner] || !DecisionKeys(owner) || owner.I("Turn")!=t ||
           owner.I("SandboxFrame")!=entry.I("SandboxFrame") || owner.I("Bytes")<=0 || owner.I("Bytes")!=entry.I("Bytes") ||
           owner.I("Seq")<=0 || views.Count(x=>x.I("Seq")==owner.I("Seq"))!=1 ||
           (owner.Equals(entry)?!FieldFalse(entry,"Deduplicated"):!entry.B("Deduplicated")) ||
           DecisionUtc(owner,"TimestampUtc") is not {} stored || !(stored<=DecisionUtc(entry,"TimestampUtc")))return false;
        string stage=owner.S("Stage");
        if(stage is not ("pre_action" or "post_accept" or "post_settle" or "post_pending" or "post_reject"))return false;
        string canonical=$"action_views/T{t:D4}_E{e}_seq{owner.I("Seq"):D4}_{stage}.json";
        return entry.S("RelativePath")==canonical && owner.S("RelativePath")==canonical;
    }
}
