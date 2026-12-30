using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The next request has the same seat and subphase.
    // Retain the join only. No copy of the request, body or telemetry is stored.
    sealed record MajorEcho(TransitEcho Echo,string Battle);
    readonly Dictionary<J,MajorEcho> majorFieldEchoes=[];
    const string MajorBattleMenu="\n[Dynamic Palette Update — Newly Mounted Tool(s) Now Active in Your Function List for the Next Round: \u0060battle_command\u0060]";

    static MajorEcho? DetectMajorEcho(J source,J receiver,J[] stream,J sent,J next,
        J[] issued,J tool,J[] replies,string body,int limit)=>
        BoundMajorEnvelope(source,receiver,stream,sent,next,issued,tool,replies,body,limit,null);

    static MajorEcho? BoundMajorEnvelope(J source,J receiver,J[] stream,J sent,J next,
        J[] issued,J tool,J[] replies,string body,int limit,Trial? context)
    {
        int t=source.I("Turn"),e=source.I("EmpireIndex"),r=source.I("Round");
        int frame=tool.P("Delivery").I("ReturnedFrame");
        bool Complete(J c,int n)=>Valid(c) && UniqueKeys(c) && c.S("PhaseKind")=="Interactive" &&
            c.I("SubPhaseIndex")==1 && c.I("SubPhase")==1 && c.I("Round")==n && c.I("CallIndexWithinTurn")==n;
        if(t<1 || e is <0 or >3 || frame<0 || r<2 || limit is <6 or >100 || r>limit-4 ||
           issued.Length<1 || !issued[^1].Equals(tool) || !UniqueKeys(tool) || tool.S("ToolName")!="attack" ||
           tool.I("OrderRows")!=1 || !Complete(source,r) || !Complete(receiver,r+1) ||
           source.S("ServedModel")!=receiver.S("ServedModel") || source.S("RequestSha256").Same(receiver.S("RequestSha256")) ||
           !OneToOne(issued,source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray()) ||
           !CivicPanelMenu(source,sent,out var old) || !CivicPanelMenu(receiver,next,out var current) ||
           !old.Contains("attack") || !old.Add("battle_command") || !old.SetEquals(current) ||
           TransitRecipient(source,receiver,tool,stream,issued.Length,body) is not {Immediate:true} verified ||
           !ContiguousToolResults(next,issued,1) || replies is not [var reply] || !UniqueKeys(reply))return null;
        string id=tool.S("ToolCallId");
        var messages=next.List("messages").ToArray();
        if((issued.Length==1 ? !CivicBatchEcho(source,issued,messages)
                : context==null || !context.MajorFieldPrefix(source,receiver,issued,messages)) ||
           !SameData(messages[^1],reply) ||
           reply.S("role")!="tool" || reply.S("tool_call_id")!=id ||
           reply.P("name").Known() && reply.S("name")!="attack" ||
           messages.Count(q=>q.S("role")=="tool" && q.S("tool_call_id")==id)!=1 ||
           messages.Where(q=>q.S("role")=="assistant").SelectMany(q=>q.List("tool_calls")).Count(q=>q.S("id")==id)!=1 ||
           VerifiedBody(tool.P("Delivery"),reply.S("content"))!=body)return null;
        var previous=sent.List("messages").LastOrDefault();
        string tail=reply.S("content")[body.Length..];
        string battle=Match(tail,@" ActiveBattle ([1-9][0-9]{0,19})\.\z");
        if(!PositiveId(battle) || !UniqueKeys(previous) || !previous.S("content").Contains(
            $"\n\n[T{t} E{e} turn response {r}/{limit}] {limit-r+1} response(s) left including this one.",StringComparison.Ordinal) ||
           !TextRetirementClock(previous,tail,t,e,r,frame,battle,MajorBattleMenu,false))return null;
        return new(verified,battle);
    }
}
