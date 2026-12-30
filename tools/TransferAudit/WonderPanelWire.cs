using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record WonderWire(J From,J To,int Position,int Batch,string? BodyHash,RetiredStamp? At,WonderFigures? Amounts);
    readonly Dictionary<J,WonderWire> wonderWires=[];
    static bool WonderTab(J tool)
    {
        if(tool.S("ToolName")!="view_panel" || tool.S("TargetKey")!="wonders")return false;
        try{
            var a=Parse(tool.S("ArgumentsJson"));
            return WholeObject(a,1) && a.S("tab")=="wonders";
        }catch(JsonException){return false;}
    }

    // Read the amounts actually present on ONE active own wonder line. Never
    // supply a missing amount from a second line, the opening view or a later call.
    static WonderFigures? WonderPanelFigures(string body,int t,int e,RetiredStamp at)
    {
        const string active="### Active Shared / Wonder Constructions";
        const string mark="Project total counts once. Local UI invested/cost (Ind, ? unknown, q queue stamp) · ";
        string text=body.Replace("\r\n","\n");
        if(t<=0 || e is <0 or >3 || text.Length is <80 or >65536 ||
           text.IndexOfAny(['\r','\0','\u2028','\u2029'])>=0 || text.Split("[Panel ").Length!=3 ||
           text.Contains("[Superseded") || text.Contains("[Rechecked.") ||
           !text.StartsWith($"[Panel input T{t} E{e} F{at.Frame}]\n[Panel page 1/1]\n## Cultural Wonders, Shared Projects & Competitive Deeds",StringComparison.Ordinal) ||
           text.Split(active).Length!=2 || text.Split("Project total counts once.").Length!=2 ||
           text.Split("Local UI invested/cost").Length!=2)return null;
        var lines=text.Split('\n');int start=Array.IndexOf(lines,active);
        if(start<3)return null;
        var section=lines.Skip(start+1).TakeWhile(s=>s.StartsWith("- ",StringComparison.Ordinal) && !s.StartsWith("- Note:",StringComparison.Ordinal)).ToArray();
        if(section.Where(x=>x.Contains(mark,StringComparison.Ordinal)).ToArray() is not [var line] ||
           section.Count(x=>x.Contains($"(Owner=E{e}, ",StringComparison.Ordinal))!=1 ||
           line.Length>8192 || line.Any(char.IsControl) || line.Split("(Owner=").Length!=2 ||
           line.Split("Progress=").Length!=2 || line.Split("Local UI ").Length!=2 || line.Split(" slot=").Length!=2 ||
           line.Split(" q=").Length!=2 || line.Split(" (L1 SettlementParticipations, 1 own city)").Length!=2 ||
           line.Split(" => Contribute from an eligible City via ").Length!=2)return null;
        const RegexOptions flags=RegexOptions.NonBacktracking|RegexOptions.CultureInvariant;
        const string number=@"([0-9]+(?:\.[0-9]+)?)";
        var header=Regex.Match(line,@"\A- [^\x60\r\n]+ \(\x60([A-Za-z0-9_]+)\x60\) @ \(([0-9]+),([0-9]+)\) \(Owner=E"+e+@", \x60InConstruction\x60",flags);
        var amount=Regex.Match(line,@" \| Progress=\x60"+number+@"%\x60 \(client display of native ratio\) \(\x60"+number+"/"+number+@"\x60 Ind\)",flags);
        var join=Regex.Match(line,@"\) => Contribute from an eligible City via \x60city_queue\(cityId, op=""shared"", item=""([A-Za-z0-9_]+)""\)\x60",flags);
        string clock=FormattableString.Invariant($" | T{t} E{e} F{at.Frame} O{at.Observation}. ")+mark;
        int offset=line.IndexOf(clock,StringComparison.Ordinal);
        int l1=line.IndexOf(" (L1 SettlementParticipations, 1 own city)",StringComparison.Ordinal);
        if(!header.Success || !amount.Success || !join.Success || amount.Index<header.Length ||
           offset<=amount.Index+amount.Length || join.Index<=offset+clock.Length ||
           Regex.Matches(line,@"\x60[0-9.?]+/[0-9.?]+\x60 Ind",flags).Count!=1 ||
           l1<amount.Index+amount.Length || l1>=offset)return null;
        string parent=header.Groups[1].Value,part=join.Groups[1].Value;
        if(!MemoryName(parent) || !MemoryName(part) || parent.Same(part) ||
           !int.TryParse(header.Groups[2].Value,out int x) || !int.TryParse(header.Groups[3].Value,out int y) ||
           header.Groups[2].Value!=Number(x) || header.Groups[3].Value!=Number(y) ||
           DecimalOf(amount.Groups[1].Value) is not decimal pct || pct is <0 or >100 ||
           DecimalOf(amount.Groups[2].Value) is not decimal paid || !WonderFixed(paid) || paid<=0 ||
           DecimalOf(amount.Groups[3].Value) is not decimal price || !WonderFixed(price) || price<=paid ||
           amount.Groups[1].Value!=Number(pct) || amount.Groups[2].Value!=Number(paid) || amount.Groups[3].Value!=Number(price))return null;
        var local=Regex.Match(line[(offset+clock.Length)..join.Index],
            @"\AcityId=([1-9][0-9]*) slot=0 0/\? q=([0-9]+)\. Cumulative city contributions unknown\.\z",flags);
        if(!local.Success || !PositiveId(local.Groups[1].Value) ||
           !int.TryParse(local.Groups[2].Value,out int stamp) || stamp==int.MaxValue ||
           stamp>(long)at.Frame+1 || Number(stamp)!=local.Groups[2].Value)return null;
        return new(WonderIdentity(parent,part,x,y),local.Groups[1].Value,0,stamp,paid,price,0,pct);
    }

    // Same source digest list, exact assistant echo and contiguous ordered tool
    // results. An unsigned prefix/suffix, retried receiver or another seat fails.
    static bool WonderBatch(J from,J to,J[] stream,J next,J[] issued,HashSet<string> menu,HashSet<string> repeated,out int first)
    {
        first=-1;int seq=from.I("CallSequence");
        var hashes=from.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        if(issued.Length is 0 or >128 || !UniqueKeys(from) || !UniqueKeys(to) ||
           !UpperDigest(from.S("RequestSha256")) || !UpperDigest(to.S("RequestSha256")) ||
           from.S("RequestSha256")==to.S("RequestSha256") || from.S("PhaseKind")!="Interactive" ||
           from.S("ServedModel")=="" || from.S("ServedModel")!=to.S("ServedModel") ||
           !OneToOne(issued,hashes) || !ContiguousToolResults(next,issued,1) ||
           stream.FirstOrDefault(x=>x.I("CallSequence")>seq).I("CallSequence")!=to.I("CallSequence"))return false;
        var ids=issued.Select(x=>x.S("ToolCallId")).ToHashSet(StringComparer.Ordinal);
        var all=next.List("messages").ToArray();
        int at=Array.FindIndex(all,x=>x.S("role")=="assistant" && x.List("tool_calls").Any(z=>ids.Contains(z.S("id"))));
        if(at<0 || at+issued.Length>=all.Length || all.Count(x=>x.S("role")=="tool" &&
           ids.Contains(x.S("tool_call_id")))!=issued.Length)return false;
        var typed=all[at].List("tool_calls").ToArray();
        if(typed.Length!=issued.Length)return false;
        for(int i=0;i<issued.Length;i++){
            var tool=issued[i];string key=tool.S("ToolCallId"),name=tool.S("ToolName");
            var reply=all[at+1+i];
            if(repeated.Contains(key) || !DefNext(from,to,tool,true,true,true) ||
               !Binds(tool,from.I("Turn"),from.I("EmpireIndex"),from.I("Round"),hashes,menu) ||
               !hashes[i].Same(ToolDigest(key,name,tool.S("ArgumentsJson"))) || !TypedEcho(typed[i],tool) ||
               reply.S("role")!="tool" || reply.S("tool_call_id")!=key ||
               reply.P("name").Known() && reply.S("name")!=name)return false;
        }
        first=at+1;
        return true;
    }

    static WonderWire? SignedWonder(J from,J to,J tool,J reply,int position,int batch)
    {
        var d=tool.P("Delivery");string body=reply.S("content");
        if(!WonderTab(tool) || !UniqueKeys(reply) || !UniqueKeys(tool) || !tool.B("Succeeded") || tool.S("ErrorCode")!="" ||
           !FieldFalse(tool,"IsEndTurnGate") || !FieldFalse(tool,"PendingVerification") ||
           tool.I("OrderRows")!=0 || tool.I("VerifiedActions")!=0 || tool.P("ReceiptId").Known() ||
           tool.P("Observation").Known() || d.P("PanelAlert").Known() || d.P("ReadAlert").Known() ||
           d.P("MovementAlert").Known() || d.P("OrderText").Known() || !UpperDigest(d.S("BodySha256")) ||
           reply.S("role")!="tool" || reply.S("tool_call_id")!=tool.S("ToolCallId") ||
           body.Length is 0 or >65536 || VerifiedBody(d,body)!=body)return null;
        var at=CivicPanelClock(d,"Input");
        if(at==null || CivicPanelClock(d,"Returned")!=at)return new(from,to,position,batch,d.S("BodySha256"),null,null);
        return new(from,to,position,batch,d.S("BodySha256"),at,WonderPanelFigures(body,tool.I("Turn"),tool.I("EmpireIndex"),at.Value));
    }

    void NoteWonderWire(J from,J to,J[] stream,J next,J[] issued,HashSet<string> menu,HashSet<string> repeated)
    {
        if(!WonderBatch(from,to,stream,next,issued,menu,repeated,out int first))return;
        var replies=next.List("messages").ToArray();
        for(int i=0;i<issued.Length;i++)
            if(SignedWonder(from,to,issued[i],replies[first+i],i+1,issued.Length) is {} wire)
                wonderWires.TryAdd(issued[i],wire);
    }
}
