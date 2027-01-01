using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only generated names reach Child. A failed read or hash check never changes the stem.
    sealed class ArchiveCallFiles(J row,string stem)
    {
        public string RequestPath=>stem+"_request.json";
        public J VerifiedRequest(Func<string,byte[]> read)
        {
            var data=read(RequestPath);
            Require(row.S("RequestSha256").Same(Digest(data)),"Request digest mismatch");
            var d=Parse(data);
            Require(d.P("stream").ValueKind==JsonValueKind.False && d.S("model")==row.S("RequestedModel") &&
                UniqueKeys(d),"Envelope mismatch");
            return d;
        }
        public J RawResponse(Func<string,byte[]> read)=>Parse(read(stem+"_raw_response.json"));
    }

    // CallIndexWithinTurn is a display slot. The recorder can reuse it in a later phase.
    // Index the existing ledger elements, never request bytes, provider replies or file contents.
    sealed class ArchiveCallIndex
    {
        readonly ILookup<int,J> bySequence;
        readonly ILookup<(int Turn,int Seat,int Index),J> bySlot;
        static (int Turn,int Seat,int Index) Slot(J row)=>
            (row.I("Turn"),row.I("EmpireIndex"),row.I("CallIndexWithinTurn"));
        public ArchiveCallIndex(J[] rows)
        {
            bySequence=rows.ToLookup(c=>c.I("CallSequence"));
            bySlot=rows.ToLookup(Slot);
        }

        static readonly (string Key,string Tail)[] Paths=[
            ("RelativePromptPath","_prompt.md"),("RelativeRequestPath","_request.json"),
            ("RelativeResponsePath","_response.txt"),("RelativeReasoningPath","_reasoning.md"),
            ("RelativeRawResponsePath","_raw_response.json"),("RelativeMetaPath","_meta.json")];
        static readonly HashSet<string> BoundKeys=new(Paths.Select(p=>p.Key).Concat(
            ["Turn","EmpireIndex","CallIndexWithinTurn","CallSequence","RequestSha256"]),StringComparer.OrdinalIgnoreCase);

        static string Resolve(J row,string plain,string numbered,bool repeated,out bool legacy)
        {
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var field in row.EnumerateObject())
                if(BoundKeys.TryGetValue(field.Name.Trim(),out var name))
                    Require(name==field.Name && seen.Add(name),"Ambiguous archived call field");

            // Match whole portable writer paths. Never parse a leaf from an untrusted directory.
            bool Matches(string stem)=>Paths.All(p=>!seen.Contains(p.Key) ||
                row.S(p.Key)==stem+p.Tail || row.S(p.Key)==(stem+p.Tail).Replace('/','\\'));
            legacy=!Paths.Any(p=>seen.Contains(p.Key));
            if(legacy){
                Require(!repeated,"Ambiguous legacy call index");
                return plain;
            }
            Require(seen.Contains("RelativePromptPath") || seen.Contains("RelativeRequestPath"),
                "Missing request path binding");
            if(Matches(plain))return plain;
            Require(Matches(numbered),"Unbound archived call path");
            return numbered;
        }

        public ArchiveCallFiles Bind(J c,Func<string,byte[]> read,Func<string,bool> exists)
        {
            var slot=Slot(c);
            int seq=c.I("CallSequence");
            Require(slot.Turn>0 && slot.Seat>=0 && slot.Index>0 && seq>0,"Invalid archived call identity");
            string plain=FormattableString.Invariant($"turns/turn_{slot.Turn:D4}/empire_{slot.Seat}/call_{slot.Index:D2}");
            var peers=bySlot[slot].ToArray();
            var occupied=new HashSet<string>(StringComparer.Ordinal);
            string? stem=null;
            foreach(var row in peers){
                int n=row.I("CallSequence");
                Require(n>0 && bySequence[n].Count()==1,"Ambiguous provider sequence");
                string numbered=FormattableString.Invariant($"{plain}_seq{n:D6}");
                string name=Resolve(row,plain,numbered,peers.Length>1,out bool legacy);
                Require(occupied.Add(name),"Reused archived call path");
                if(n!=seq)continue;
                Require(c.Equals(row) || c.GetRawText()==row.GetRawText(),"Call differs from ledger");
                if(legacy)Require(!exists(numbered+"_meta.json") && !exists(numbered+"_request.json") &&
                    !exists(numbered+"_raw_response.json"),"Ambiguous legacy archive");
                stem=name;
            }
            if(stem==null)throw new InvalidDataException("Call missing from ledger");
            if(stem!=plain || peers.Length>1){
                // The recorder publishes the same record twice, indented and compact.
                // Bind both sides of a collision even when their request bytes are identical.
                J meta=Parse(read(stem+"_meta.json"));
                Require(UniqueKeys(meta) && JsonSerializer.SerializeToUtf8Bytes(meta).AsSpan()
                    .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(c)),"Archived call metadata mismatch");
            }
            return new(c,stem);
        }
    }

    // Failure-side packaging is optional and never proves delivery. Resolve the
    // numbered metadata inside the same read boundary as the request. Never try
    // a different filename when the selected archive is missing or inconsistent.
    static (string State,int Count) InspectAttemptInput(J failed,int count,string success,
        Func<ArchiveCallFiles> resolve,Func<string,bool> exists,Func<string,byte[]> read,Func<J,bool> verify)
    {
        try{
            string relative=resolve().RequestPath;
            if(!exists(relative))return ("NotArchived",0);
            byte[] data=read(relative);
            if(!Digest(data).Same(failed.S("RequestSha256")))return ("HashMismatch",0);
            return verify(Parse(data))?(success,count):("UnverifiedBatch",0);
        }catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException or InvalidDataException){
            return ("Unreadable",0);
        }
    }

    (string State,int Count) OptionalAttemptInput(J failed,int count,string success,Func<J,bool> verify)=>
        InspectAttemptInput(failed,count,success,()=>FilesForCall(failed),rel=>File.Exists(Child(rel)),ReadCallFile,verify);

    ArchiveCallIndex? archiveCalls;
    byte[] ReadCallFile(string relative)=>ReadPublishedBytes(Child(relative));
    ArchiveCallFiles FilesForCall(J c)
    {
        Require(!File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint),"Linked trial root");
        return (archiveCalls??=new(calls)).Bind(c,ReadCallFile,rel=>File.Exists(Child(rel)));
    }
}
