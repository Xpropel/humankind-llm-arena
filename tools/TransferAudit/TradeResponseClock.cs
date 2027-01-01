using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Mirrors ClockedCivicResult for a final trade_buy in an interactive round
    // when the host appends the turn-response clock (and optional tactical expiry
    // notice) to the last tool message. Leaves ExactOrderResult untouched.
    static bool ClockedTradeResult(J source,J receiver,J[] stream,J sent,J next,J[] issued,J tool,
        J[] messages,string body,int limit)
    {
        int t=source.I("Turn"),e=source.I("EmpireIndex"),r=source.I("Round");
        if(issued.Length<1 || tool.S("ToolName")!="trade_buy" || !tool.B("Succeeded") ||
           tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 || tool.B("IsEndTurnGate") ||
           tool.S("ErrorCode")!="" || messages is not [var row] || limit is <4 or >100 ||
           t<=0 || e<0 || r<1 || r>limit-1 || body.Length==0 || body!=body.TrimEnd() ||
           body.Contains("[T"+t+" E"+e+" turn response ",StringComparison.Ordinal) ||
           !UniqueKeys(tool.P("Delivery")) ||
           source.I("SubPhaseIndex")!=1 || source.S("PhaseKind")!="Interactive" ||
           receiver.S("PhaseKind")!="Interactive" || source.S("ServedModel")=="" ||
           receiver.S("ServedModel")!=source.S("ServedModel") ||
           source.I("CallIndexWithinTurn")!=r || receiver.I("CallIndexWithinTurn")!=r+1 ||
           source.S("FinishReason")!="tool_calls" || !Valid(source) || !Valid(receiver) ||
           !OneToOne(issued,source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray()) ||
           !SameData(issued[^1],tool) || row.S("role")!="tool" || row.S("tool_call_id")!=tool.S("ToolCallId") ||
           row.P("name").Known() && row.S("name")!="trade_buy" ||
           TransitRecipient(source,receiver,tool,stream,issued.Length,body) is not {Immediate:true} ||
           !ContiguousToolResults(next,issued,1))return false;

        var before=sent.List("messages").LastOrDefault();
        var after=next.List("messages").ToArray();
        string id=tool.S("ToolCallId");
        int endFrame=tool.P("Delivery").I("ReturnedFrame");
        if(after.Length<2 || endFrame<0 || !UniqueKeys(row) ||
           !TradeBatchEcho(source,issued,after) || !SameData(after[^1],row) ||
           after.Count(m=>m.S("role")=="tool" && m.S("tool_call_id")==id)!=1)return false;

        string stem=FormattableString.Invariant($"\n\n[T{t} E{e} turn response ");
        string Tick(int n)=>stem+FormattableString.Invariant($"{n}/{limit}] {limit-n+1} response(s) left including this one.");
        string expired=FormattableString.Invariant($" Tactical instructions from frames before T{t} E{e} F{endFrame} have expired. Check current controls before acting.");
        if(r>=2){
            if(before.S("role")!="tool")return false;
            string prior=before.S("content");
            string prevTick=Tick(r);
            int at=prior.IndexOf(stem,StringComparison.Ordinal);
            if(at<0 || prior.LastIndexOf(stem,StringComparison.Ordinal)!=at ||
               !prior.AsSpan(at).StartsWith(prevTick,StringComparison.Ordinal))return false;
            string tail=prior[(at+prevTick.Length)..];
            if(tail.Length>0 && !Regex.IsMatch(tail,
                FormattableString.Invariant($@"\A Tactical instructions from frames before T{t} E{e} F[0-9]+ have expired\. Check current controls before acting\.(?: Your observed decisions at frame [0-9]+: [\s\S]{{1,400}})?\z"),
                RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1)))return false;
        }else if(before.S("role")!="user")return false;

        string content=row.S("content");
        string expected=body+Tick(r+1);
        return content==expected || content==expected+expired;
    }

    static bool ClockedAttachResult(J source,J receiver,J[] stream,J sent,J next,J[] issued,J tool,
        J[] messages,string body,int limit)
    {
        int t=source.I("Turn"),e=source.I("EmpireIndex"),r=source.I("Round");
        if(issued.Length<1 || tool.S("ToolName")!="attach_outpost" || !tool.B("Succeeded") ||
           tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 || tool.B("IsEndTurnGate") ||
           tool.S("ErrorCode")!="" || messages is not [var row] || limit is <4 or >100 ||
           t<=0 || e<0 || r<1 || r>limit-1 || body.Length==0 || body!=body.TrimEnd() ||
           body.Contains("[T"+t+" E"+e+" turn response ",StringComparison.Ordinal) ||
           !UniqueKeys(tool.P("Delivery")) ||
           source.I("SubPhaseIndex")!=1 || source.S("PhaseKind")!="Interactive" ||
           receiver.S("PhaseKind")!="Interactive" || source.S("ServedModel")=="" ||
           receiver.S("ServedModel")!=source.S("ServedModel") ||
           source.I("CallIndexWithinTurn")!=r || receiver.I("CallIndexWithinTurn")!=r+1 ||
           source.S("FinishReason")!="tool_calls" || !Valid(source) || !Valid(receiver) ||
           !OneToOne(issued,source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray()) ||
           !SameData(issued[^1],tool) || row.S("role")!="tool" || row.S("tool_call_id")!=tool.S("ToolCallId") ||
           row.P("name").Known() && row.S("name")!="attach_outpost" ||
           TransitRecipient(source,receiver,tool,stream,issued.Length,body) is not {Immediate:true} ||
           !ContiguousToolResults(next,issued,1))return false;

        var before=sent.List("messages").LastOrDefault();
        var after=next.List("messages").ToArray();
        string id=tool.S("ToolCallId");
        int endFrame=tool.P("Delivery").I("ReturnedFrame");
        if(after.Length<2 || endFrame<0 || !UniqueKeys(row) ||
           !TradeBatchEcho(source,issued,after) || !SameData(after[^1],row) ||
           after.Count(m=>m.S("role")=="tool" && m.S("tool_call_id")==id)!=1)return false;

        var sentTools=sent.List("tools").Select(x=>x.At("function.name").Value()).ToArray();
        var nextTools=next.List("tools").Select(x=>x.At("function.name").Value()).ToArray();
        var srcActive=source.List("ActiveTools").Select(x=>x.Value()).ToArray();
        var dstActive=receiver.List("ActiveTools").Select(x=>x.Value()).ToArray();
        var oldSet=new HashSet<string>(srcActive,StringComparer.Ordinal);
        var freshSet=new HashSet<string>(dstActive,StringComparer.Ordinal);
        if(sentTools.Length==0 || nextTools.Length==0 ||
           oldSet.Count!=srcActive.Length || freshSet.Count!=dstActive.Length ||
           !srcActive.SequenceEqual(sentTools,StringComparer.Ordinal) ||
           !dstActive.SequenceEqual(nextTools,StringComparer.Ordinal) ||
           RetirementPalette(source,receiver,oldSet,freshSet) is not {} palette)return false;

        string stem=FormattableString.Invariant($"\n\n[T{t} E{e} turn response ");
        string Tick(int n)=>stem+FormattableString.Invariant($"{n}/{limit}] {limit-n+1} response(s) left including this one.");
        string expired=FormattableString.Invariant($" Tactical instructions from frames before T{t} E{e} F{endFrame} have expired. Check current controls before acting.");
        if(r>=2){
            if(before.S("role")!="tool")return false;
            string prior=before.S("content");
            string prevTick=Tick(r);
            int at=prior.IndexOf(stem,StringComparison.Ordinal);
            if(at<0 || prior.LastIndexOf(stem,StringComparison.Ordinal)!=at ||
               !prior.AsSpan(at).StartsWith(prevTick,StringComparison.Ordinal))return false;
            string tail=prior[(at+prevTick.Length)..];
            if(tail.Length>0 && !Regex.IsMatch(tail,
                FormattableString.Invariant($@"\A Tactical instructions from frames before T{t} E{e} F[0-9]+ have expired\. Check current controls before acting\.(?: Your observed decisions at frame [0-9]+: [\s\S]{{1,400}})?\z"),
                RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1)))return false;
        }else if(before.S("role")!="user")return false;

        string content=row.S("content");
        string expected=body+palette+Tick(r+1);
        return content==expected || content==expected+expired;
    }

    static bool ClockedBuyoutResult(J source,J receiver,J[] stream,J sent,J next,J[] issued,J tool,
        J[] messages,string body,int limit)
    {
        int t=source.I("Turn"),e=source.I("EmpireIndex"),r=source.I("Round");
        if(issued.Length<1 || tool.S("ToolName")!="city_buyout" || !tool.B("Succeeded") ||
           tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 || tool.B("IsEndTurnGate") ||
           tool.S("ErrorCode")!="" || messages is not [var row] || limit is <4 or >100 ||
           t<=0 || e<0 || r<1 || r>limit-1 || body.Length==0 || body!=body.TrimEnd() ||
           body.Contains("[T"+t+" E"+e+" turn response ",StringComparison.Ordinal) ||
           !UniqueKeys(tool.P("Delivery")) ||
           source.I("SubPhaseIndex")!=1 || source.S("PhaseKind")!="Interactive" ||
           receiver.S("PhaseKind")!="Interactive" || source.S("ServedModel")=="" ||
           receiver.S("ServedModel")!=source.S("ServedModel") ||
           source.I("CallIndexWithinTurn")!=r || receiver.I("CallIndexWithinTurn")!=r+1 ||
           source.S("FinishReason")!="tool_calls" || !Valid(source) || !Valid(receiver) ||
           !OneToOne(issued,source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray()) ||
           !SameData(issued[^1],tool) || row.S("role")!="tool" || row.S("tool_call_id")!=tool.S("ToolCallId") ||
           row.P("name").Known() && row.S("name")!="city_buyout" ||
           TransitRecipient(source,receiver,tool,stream,issued.Length,body) is not {Immediate:true} ||
           !ContiguousToolResults(next,issued,1))return false;

        var before=sent.List("messages").LastOrDefault();
        var after=next.List("messages").ToArray();
        string id=tool.S("ToolCallId");
        int endFrame=tool.P("Delivery").I("ReturnedFrame");
        if(after.Length<2 || endFrame<0 || !UniqueKeys(row) ||
           !TradeBatchEcho(source,issued,after) || !SameData(after[^1],row) ||
           after.Count(m=>m.S("role")=="tool" && m.S("tool_call_id")==id)!=1)return false;

        var sentTools=sent.List("tools").Select(x=>x.At("function.name").Value()).ToArray();
        var nextTools=next.List("tools").Select(x=>x.At("function.name").Value()).ToArray();
        var srcActive=source.List("ActiveTools").Select(x=>x.Value()).ToArray();
        var dstActive=receiver.List("ActiveTools").Select(x=>x.Value()).ToArray();
        var oldSet=new HashSet<string>(srcActive,StringComparer.Ordinal);
        var freshSet=new HashSet<string>(dstActive,StringComparer.Ordinal);
        if(sentTools.Length==0 || nextTools.Length==0 ||
           oldSet.Count!=srcActive.Length || freshSet.Count!=dstActive.Length ||
           !srcActive.SequenceEqual(sentTools,StringComparer.Ordinal) ||
           !dstActive.SequenceEqual(nextTools,StringComparer.Ordinal) ||
           RetirementPalette(source,receiver,oldSet,freshSet) is not {} palette)return false;

        string stem=FormattableString.Invariant($"\n\n[T{t} E{e} turn response ");
        string Tick(int n)=>stem+FormattableString.Invariant($"{n}/{limit}] {limit-n+1} response(s) left including this one.");
        string expired=FormattableString.Invariant($" Tactical instructions from frames before T{t} E{e} F{endFrame} have expired. Check current controls before acting.");
        string passiveWait=FormattableString.Invariant($"\nAt T{t} E{e} F{endFrame}, no tactical input is due from you. Continue other actions if needed. If finished, use end_turn(summary=\"...\") last with your own nonempty summary. This records your intent. The game can ask you for further decisions this turn.");
        if(r>=2){
            if(before.S("role")!="tool")return false;
            string prior=before.S("content");
            string prevTick=Tick(r);
            int at=prior.IndexOf(stem,StringComparison.Ordinal);
            if(at<0 || prior.LastIndexOf(stem,StringComparison.Ordinal)!=at ||
               !prior.AsSpan(at).StartsWith(prevTick,StringComparison.Ordinal))return false;
            string priorTail=prior[(at+prevTick.Length)..];
            if(priorTail.EndsWith(DeniedLimitNotice,StringComparison.Ordinal))
                priorTail=priorTail[..^DeniedLimitNotice.Length];
            if(priorTail.Length>0 && !Regex.IsMatch(priorTail,
                FormattableString.Invariant($@"\A(?: Tactical instructions from frames before T{t} E{e} F[0-9]+ have expired\. Check current controls before acting\.(?: Your observed decisions at frame [0-9]+: [\s\S]{{1,400}})?)?(?:\nAt T{t} E{e} F[0-9]+, no tactical input is due from you\. Continue other actions if needed\. If finished, use end_turn\(summary=""\.\.\.""\) last with your own nonempty summary\. This records your intent\. The game can ask you for further decisions this turn\.)?\z"),
                RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1)))return false;
        }else if(before.S("role")!="user")return false;

        string content=row.S("content");
        string prefix=body+palette;
        if(!content.StartsWith(prefix,StringComparison.Ordinal))return false;
        if(DeniedClockBody(source,sent,content[prefix.Length..]) is not {} tail)return false;
        string tick=Tick(r+1);
        return tail==tick || tail==tick+expired || tail==tick+passiveWait || tail==tick+expired+passiveWait;
    }

    static bool TradeBatchEcho(J source,J[] issued,J[] messages)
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
        DateTimeOffset priorEnd=default;
        var last=issued[^1].P("Observation");
        for(int i=0;i<n;i++){
            var t=issued[i];var reply=messages[parent+i+1];var d=t.P("Delivery");var obs=t.P("Observation");
            string id=t.S("ToolCallId"),name=t.S("ToolName"),receipt=t.S("ReceiptId");
            bool isLast=i==n-1;
            int orderRows=t.I("OrderRows"),verified=t.I("VerifiedActions");
            if(!UniqueKeys(t) || !UniqueKeys(d) || !UniqueKeys(reply) ||
               !UniqueKeys(tools[i]) || !UniqueKeys(tools[i].P("function")) || !TypedEcho(tools[i],t) ||
               t.I("Turn")!=source.I("Turn") || t.I("EmpireIndex")!=source.I("EmpireIndex") ||
               t.I("Round")!=source.I("Round") || t.I("ProviderCallSequence")!=source.I("CallSequence") ||
               t.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || !t.B("Succeeded") ||
               t.S("ErrorCode")!="" || t.P("PendingVerification").ValueKind!=JsonValueKind.False ||
               !hashes[i].Same(ToolDigest(id,name,t.S("ArgumentsJson"))) ||
               d.I("InputFrame")<0 || d.I("ReturnedFrame")<d.I("InputFrame") ||
               d.I("InputObservation")<=0 || d.I("ReturnedObservation")<d.I("InputObservation") ||
               Stamp(d,"InputCapturedAtUtc") is not {} begin || Stamp(d,"ReturnedCapturedAtUtc") is not {} end || end<begin ||
               i>0 && (d.I("InputFrame")!=prior.I("ReturnedFrame") ||
                   d.I("InputObservation")<prior.I("ReturnedObservation") || begin<priorEnd) ||
               reply.S("role")!="tool" || reply.S("tool_call_id")!=id ||
               reply.P("name").Known() && reply.S("name")!=name ||
               messages.Count(m=>m.S("role")=="tool" && m.S("tool_call_id")==id)!=1 ||
               messages.Where(m=>m.S("role")=="assistant").SelectMany(m=>m.List("tool_calls")).Count(c=>c.S("id")==id)!=1)
                return false;
            if(orderRows==0){
                if(isLast || verified!=0 || obs.Known() || d.I("ReturnedFrame")!=d.I("InputFrame") ||
                   d.I("ReturnedObservation")!=d.I("InputObservation") || !links.Add(id))return false;
            }else if(orderRows==1){
                string key=name=="city_queue"?id+"_0":id;
                if(verified!=1 || !UniqueKeys(obs) || !QueueReceiptKey(receipt) || !receipts.Add(receipt) ||
                   !links.Add(key) || obs.S("GameId")=="" || obs.S("GameId")!=last.S("GameId") ||
                   obs.S("LoadId")=="" || obs.S("LoadId")!=last.S("LoadId") ||
                   obs.I("Turn")!=t.I("Turn") || obs.I("EmpireIndex")!=t.I("EmpireIndex") ||
                   obs.I("InputFrame")!=d.I("InputFrame") || obs.I("ReturnedFrame")!=d.I("ReturnedFrame") ||
                   obs.List("ActionIds").Select(x=>x.Value()).ToArray() is not [var action] || action!=key ||
                   d.I("ReturnedFrame")<=d.I("InputFrame") || d.I("ReturnedObservation")<=d.I("InputObservation") || end<=begin)
                    return false;
            }else return false;
            if(!isLast && (VerifiedBody(d,reply.S("content")) is not {Length:>0} prefix || prefix!=reply.S("content") ||
               string.IsNullOrWhiteSpace(prefix) || prefix.Contains("turn response ",StringComparison.Ordinal)))
                return false;
            prior=d;priorEnd=end;
        }
        return true;
    }
}
