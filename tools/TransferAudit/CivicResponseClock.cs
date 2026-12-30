using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only the signed tool prefix is an order receipt. A clock written by the
    // host after dispatch is admissible solely as a fully reconstructed suffix.
    // CompareMessages already matched the two request digests and the tool menu.
    static bool ClockedCivicResult(J source,J receiver,J[] stream,J sent,J next,J[] issued,J tool,
        J[] messages,string body,int limit)
    {
        int t=source.I("Turn"),e=source.I("EmpireIndex"),r=source.I("Round");
        if(issued.Length<1 || tool.S("ToolName")!="enact_civic" || !tool.B("Succeeded") ||
           tool.I("OrderRows")!=1 || tool.B("IsEndTurnGate") || tool.S("ErrorCode")!="" ||
           messages is not [var row] || limit is <4 or >100 || t<=0 || e<0 || r<2 || r>limit-3 ||
           body.Length==0 || body!=body.TrimEnd() || body.Contains("[T"+t+" E"+e+" turn response ",StringComparison.Ordinal) ||
           !UniqueKeys(tool.P("Delivery")) || tool.At("Delivery.OrderText").I("Schema")!=1 ||
           tool.At("Delivery.OrderText").S("Action")!="activate_civic" ||
           source.I("SubPhaseIndex")!=1 || source.S("PhaseKind")!="Interactive" ||
           receiver.S("PhaseKind")!="Interactive" || source.S("ServedModel")=="" ||
           receiver.S("ServedModel")!=source.S("ServedModel") ||
           source.I("CallIndexWithinTurn")!=r || receiver.I("CallIndexWithinTurn")!=r+1 ||
           source.S("FinishReason")!="tool_calls" || !Valid(source) || !Valid(receiver) ||
           !OneToOne(issued,source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray()) ||
           !SameData(issued[^1],tool) || row.S("role")!="tool" || row.S("tool_call_id")!=tool.S("ToolCallId") ||
           row.P("name").Known() && row.S("name")!="enact_civic" ||
           TransitRecipient(source,receiver,tool,stream,issued.Length,body) is not {Immediate:true} ||
           !ContiguousToolResults(next,issued,1))return false;

        // Reject later mentions, stale ticks, additional host notices and duplicated IDs.
        var before=sent.List("messages").LastOrDefault();
        var after=next.List("messages").ToArray();
        string id=tool.S("ToolCallId");
        if(after.Length<2 || before.S("role")!="tool" || !UniqueKeys(row) ||
           !CivicBatchEcho(source,issued,after) || !SameData(after[^1],row) ||
           after.Count(m=>m.S("role")=="tool" && m.S("tool_call_id")==id)!=1)return false;
        string stem=FormattableString.Invariant($"\n\n[T{t} E{e} turn response ");
        string Tick(int n)=>stem+FormattableString.Invariant($"{n}/{limit}] {limit-n+1} response(s) left including this one.");
        string prior=before.S("content");
        return prior.EndsWith(Tick(r),StringComparison.Ordinal) &&
            prior.IndexOf(stem,StringComparison.Ordinal)==prior.Length-Tick(r).Length &&
            row.S("content")==body+Tick(r+1);
    }

    // Only the last result carries the next-turn-response counter. Validate all
    // preceding order receipts as context, without awarding them delivery credit.
    static bool CivicBatchEcho(J source,J[] issued,J[] messages)
    {
        int n=issued.Length;
        if(n<1 || messages.Length<=n)return false;
        int parent=messages.Length-n-1;
        var assistant=messages[parent];
        var tools=assistant.List("tool_calls").ToArray();
        if(assistant.S("role")!="assistant" || tools.Length!=n || !UniqueKeys(assistant))return false;
        if(n==1)return TypedEcho(tools[0],issued[0]);
        var links=new HashSet<string>(StringComparer.Ordinal);
        var receipts=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hashes=source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        if(hashes.Length!=n || !UniqueKeys(source))return false;
        J prior=default;
        var last=issued[^1].P("Observation");
        for(int i=0;i<n;i++){
            var t=issued[i];var reply=messages[parent+i+1];var d=t.P("Delivery");var obs=t.P("Observation");
            string id=t.S("ToolCallId"),name=t.S("ToolName"),receipt=t.S("ReceiptId");
            string key=name=="city_queue"?id+"_0":id;
            if(!UniqueKeys(t) || !UniqueKeys(d) || !UniqueKeys(obs) || !UniqueKeys(reply) ||
               !UniqueKeys(tools[i]) || !UniqueKeys(tools[i].P("function")) || !TypedEcho(tools[i],t) ||
               t.I("Turn")!=source.I("Turn") || t.I("EmpireIndex")!=source.I("EmpireIndex") ||
               t.I("Round")!=source.I("Round") || t.I("ProviderCallSequence")!=source.I("CallSequence") ||
               t.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || t.I("OrderRows")!=1 ||
               t.I("VerifiedActions")!=1 || !t.B("Succeeded") || t.S("ErrorCode")!="" ||
               t.P("PendingVerification").ValueKind!=JsonValueKind.False || !QueueReceiptKey(receipt) ||
               !receipts.Add(receipt) || !links.Add(key) || !hashes[i].Same(ToolDigest(id,name,t.S("ArgumentsJson"))) ||
               obs.S("GameId")=="" || obs.S("GameId")!=last.S("GameId") || obs.S("LoadId")=="" ||
               obs.S("LoadId")!=last.S("LoadId") || obs.I("Turn")!=t.I("Turn") ||
               obs.I("EmpireIndex")!=t.I("EmpireIndex") || obs.I("InputFrame")!=d.I("InputFrame") ||
               obs.I("ReturnedFrame")!=d.I("ReturnedFrame") ||
               obs.List("ActionIds").Select(x=>x.Value()).ToArray() is not [var action] || action!=key ||
               d.I("InputFrame")<0 || d.I("ReturnedFrame")<=d.I("InputFrame") ||
               d.I("InputObservation")<=0 || d.I("ReturnedObservation")<=d.I("InputObservation") ||
               Stamp(d,"InputCapturedAtUtc") is not {} begin || Stamp(d,"ReturnedCapturedAtUtc") is not {} end || begin>=end ||
               i>0 && (d.I("InputFrame")!=prior.I("ReturnedFrame") ||
                   d.I("InputObservation")!=prior.I("ReturnedObservation") ||
                   d.S("InputCapturedAtUtc")!=prior.S("ReturnedCapturedAtUtc")) ||
               reply.S("role")!="tool" || reply.S("tool_call_id")!=id ||
               reply.P("name").Known() && reply.S("name")!=name ||
               messages.Count(m=>m.S("role")=="tool" && m.S("tool_call_id")==id)!=1 ||
               messages.Where(m=>m.S("role")=="assistant").SelectMany(m=>m.List("tool_calls")).Count(c=>c.S("id")==id)!=1)
                return false;
            if(i<n-1 && (name is not ("city_queue" or "city_buyout") || d.P("OrderText").Known() ||
               d.P("MovementAlert").Known() || d.P("ReadAlert").Known() || d.P("PanelAlert").Known() ||
               VerifiedBody(d,reply.S("content")) is not {Length:>0} prefix || prefix!=reply.S("content") ||
               string.IsNullOrWhiteSpace(prefix) || prefix.Contains("turn response ",StringComparison.Ordinal)))return false;
            prior=d;
        }
        return true;
    }
}
