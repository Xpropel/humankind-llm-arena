using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A queue call may stop at a validation step before the fourth of five
    // commands. The two unsubmitted views are evidence, not an engine order.
    private sealed record RequestRow(string Name,string Site)
    {
        public string Label=>Name+Site;
    }
    private sealed record QueueSplit(int Turn,int Seat,int Round,int Sequence,int Frame,string Name,string City,
        string Stop,RequestRow[] Applied,RequestRow[] Remaining,bool Bound,bool Told);
    private readonly List<QueueSplit> splits=[];
    private readonly List<object> queueFollowups=[];
    private readonly HashSet<int> stoppedFrames=[];
    private readonly HashSet<(int Turn,int Seat,string Id)> provenSplits=[];
    private readonly HashSet<(int Turn,int Seat,string Id)> deliveredSplits=[];
    static RequestRow[] ReadRequested(J arg,bool research)
    {
        if(arg.S("op") is not ("add" or "top"))return [];
        string field=research?"techs":"items",single=research?"tech":"item";
        J[] items=arg.List(field).ToArray();
        if(items.Length==0){
            if(arg.P(field).Known() || arg.S(single)=="")return [];
            items=[arg];
        }else if(arg.P(single).Known())return [];
        var result=new List<RequestRow>();
        foreach(var current in items){
            string name=current.ValueKind==JsonValueKind.String?current.Value():current.S(single);
            if(name.Length==0 || name.Length>320 || name.Any(c=>char.IsControl(c) || c is '[' or ']' or '|'))return [];
            string site="";
            if(current.P("x").Known() || current.P("y").Known()){
                if(research || current.I("x")<0 || current.I("y")<0)return [];
                site=$" ({current.I("x")},{current.I("y")})";
            }
            result.Add(new(name,site));
        }
        return result.ToArray();
    }

    static bool StopReason(string code,string disposition)=>!string.IsNullOrWhiteSpace(code) &&
        disposition==(code=="QueueChanged"?"stale_view_unsubmitted":"not_submitted");
    static bool BoundStop(J first,J last,int t,int e,string tool,string id,int confirmed,int count,int frame)
    {
        bool research=tool=="research_queue";
        string action=research?"enqueue_technology":"enqueue_construction";
        string native=research?"OrderEnqueueTechnology":"OrderEnqueueConstructible";
        bool Links(J x)=>x.I("Turn")==t && x.I("Seat")==e && x.I("SandboxFrame")==frame &&
            x.S("ToolName")==tool && x.S("BatchId")==id+"_0" && x.S("ActionId")==id+"_"+confirmed &&
            x.I("ItemIndex")==confirmed+1 && x.I("BatchTotal")==count && x.S("ActionType")==action && x.S("NativeOrder")==native;
        return t>0 && e>=0 && frame>=0 && id!="" && confirmed>=0 && confirmed<count && Links(first) && Links(last) &&
            first.I("Seq")>0 && first.I("Seq")<last.I("Seq") && first.S("Stage")=="pre_action" &&
            first.S("Disposition")=="pre_action" && last.S("Stage")=="post_unsubmitted" &&
            last.S("Disposition") is "stale_view_unsubmitted" or "not_submitted" &&
            first.S("Sha256").Length==64 && first.S("Sha256").Same(last.S("Sha256"));
    }
    static bool Breakdown(string text,string error,RequestRow[] wanted,int sent)
    {
        if(sent<0 || wanted.Length<=sent || string.IsNullOrWhiteSpace(error) || !text.StartsWith("ERROR ["+error+"] ",StringComparison.Ordinal))
            return false;
        string start=text.Split('\n',2)[0].TrimEnd('\r');
        if(!start.Contains($"request {sent+1}/{wanted.Length} ({sent} confirmed)"+(wanted[sent].Name==""?"":" "+wanted[sent].Label)+".") ||
            !start.EndsWith($"Attempted {sent}/{wanted.Length}. Matched replies {sent}.",StringComparison.Ordinal))return false;
        if(wanted.Length==1)return true;
        var lines=text.Split('\n').Where(x=>x.StartsWith("BatchBreakdown: ",StringComparison.Ordinal)).ToArray();
        string passed=sent==0?"none":string.Join(", ",wanted.Take(sent).Select(x=>x.Label));
        string left=string.Join(", ",wanted.Skip(sent).Select(x=>x.Label));
        return lines.Length==1 && lines[0].StartsWith($"BatchBreakdown: [Applied]=[{passed}] | [Auto-enqueued prerequisites]=[",StringComparison.Ordinal) &&
            lines[0].Contains($"] | [Unsubmitted remaining]=[{left}] | [Stop reason]={error}: {wanted[sent].Label} — ") &&
            !lines[0].Contains("[Pending/unverified]",StringComparison.Ordinal);
    }

    void CheckQueueStop(int t,int e,int r,J tool,string body,string? delivery)
    {
        string name=tool.S("ToolName"),id=tool.S("ToolCallId");
        if(name is not ("city_queue" or "research_queue") || tool.B("Succeeded"))return;
        var arg=Parse(tool.S("ArgumentsJson"));var items=ReadRequested(arg,name=="research_queue");
        var relevant=views.Where(x=>x.I("Turn")==t && x.I("Seat")==e && x.S("ToolName")==name &&
            x.S("BatchId")==id+"_0").OrderBy(x=>x.I("Seq")).ToArray();
        if(!relevant.Any(x=>x.S("Stage")=="post_unsubmitted") || items.Length==0)return;
        int n=tool.I("OrderRows");int at=tool.At("Delivery.ReturnedFrame").D() is decimal f?(int)f:-1;
        var actual=orders.Where(x=>x.I("Turn")==t&&x.I("EmpireIndex")==e && x.S("ToolCallId")==id).ToArray();
        bool bound=n>=0 && n<items.Length && actual.Length==n && actual.Select((x,i)=>x.S("ActionId")==id+"_"+i &&
            x.I("Round")==r && x.S("ReceiptId")==tool.S("ReceiptId") && x.S("Outcome")=="Applied" &&
            SuccessfulOrder(x)).All(x=>x) && n==tool.I("VerifiedActions") && relevant.Length==(n+1)*2 &&
            relevant.Take(n*2).Select((x,i)=>x.S("ActionId")==id+"_"+(i/2) && x.S("Stage")== (i%2==0?"pre_action":"post_accept") &&
                x.I("BatchTotal")==items.Length && x.I("ItemIndex")==i/2+1).All(x=>x) &&
            (n==0 || relevant[^3].I("SandboxFrame")==at && relevant[^3].S("Sha256").Same(relevant[^2].S("Sha256"))) &&
            BoundStop(relevant[^2],relevant[^1],t,e,name,id,n,items.Length,at) &&
            StopReason(tool.S("ErrorCode"),relevant[^1].S("Disposition"));
        if(bound){
            foreach(var entry in relevant.TakeLast(2)){
                ReadView(entry.S("RelativePath"),t,e,at,entry.S("Sha256"),false);
                Require(stoppedFrames.Add(entry.I("Seq")),"Reused unsubmitted observation");
            }
            provenSplits.Add((t,e,id+"_0"));
        }
        bool told=delivery==null && VerifiedBody(tool.P("Delivery"),body)!=null && Breakdown(body,tool.S("ErrorCode"),items,n);
        if(bound && told)deliveredSplits.Add((t,e,id+"_0"));
        CheckValue("QueueStop",t,e,r,at,"NoPost","bound",bound?"bound":"different");
        CheckValue("QueueStop",t,e,r,at,"Reported","specific",told?"specific":"different",delivery);
        if(n>=0 && n<items.Length)splits.Add(new(t,e,r,tool.I("ProviderCallSequence"),at,name,arg.P("cityId").Value(),
            tool.S("ErrorCode"),items.Take(n).ToArray(),items.Skip(n).ToArray(),bound,told));
    }

    void QueueFollowups()
    {
        foreach(var split in splits){
            var next=tools.Where(x=>x.I("Turn")==split.Turn && x.I("EmpireIndex")==split.Seat && x.S("ToolName")==split.Name &&
                x.I("Round")>split.Round && x.I("ProviderCallSequence")>split.Sequence &&
                Parse(x.S("ArgumentsJson")).P("cityId").Value()==split.City).OrderBy(x=>x.I("ProviderCallSequence")).FirstOrDefault();
            var again=next.Known()?ReadRequested(Parse(next.S("ArgumentsJson")),split.Name=="research_queue"):[];
            var verified=outcomes.Where(o=>o.Turn==split.Turn && o.Seat==split.Seat && o.Tool==split.Name &&
                o.Sequence==next.I("ProviderCallSequence") && o.Round==next.I("Round")).ToArray();
            bool corrected=split.Bound && split.Told && again.Select(x=>x.Name).SequenceEqual(split.Remaining.Select(x=>x.Name)) &&
                !again.Intersect(split.Applied).Any() && next.B("Succeeded") && verified.Length==again.Length &&
                verified.All(Specific) && verified.All(x=>x.Issues==0) && verified.Select(o=>o.Ordinal).SequenceEqual(Enumerable.Range(0,again.Length));
            queueFollowups.Add(new{split.Turn,split.Seat,split.Round,split.Sequence,split.Frame,split.Name,split.City,split.Stop,
                split.Bound,split.Told,Applied=split.Applied.Select(x=>x.Label),Unsubmitted=split.Remaining.Select(x=>x.Label),
                FollowingRound=next.Known()?next.I("Round"):(int?)null,Subsequent=again.Select(x=>x.Label),
                SameRemainingDefinitionsWithVerifiedFeedback=corrected});
        }
    }
}
