using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    private sealed record InstantStudy(string Name,decimal Start,decimal End,decimal Prior,decimal Cost,int OldCount,int Count)
    {
        public string Caption=>$"Completed {Name} immediately. Science stock {Number(Start)} -> {Number(End)}, spent {Number(Cost-Prior)}. "+
            $"Progress {Number(Prior)} -> {Number(Cost)}/{Number(Cost)}. Completed technologies {OldCount} -> {Count}. No queue row remains.";
    }

    static InstantStudy? InstantReading(ActionWitness w)
    {
        var p=w.Parameters;var req=w.Args;var rec=w.Primary;
        string name=p.S("technologyName");
        if(w.T<1 || w.Seat<0 || w.Kind!="enqueue_technology" || w.Order!="OrderEnqueueTechnology" ||
            rec.S("OrderType")!=w.Order || rec.S("ActionType")!=w.Kind || !SuccessfulOrder(rec) ||
            !MemoryName(name) || !UniqueKeys(p) || !UniqueKeys(req) || p.EnumerateObject().Count()!=2 ||
            req.S("op") is not ("add" or "top") || p.S("atTop")!=(req.S("op")=="top"?"true":"false") ||
            !ReadRequested(req,true).Any(q=>q.Name==name))return null;
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        if(a.S("BridgeVersion")!="0.6.20" || new[]{"BridgeVersion","GameId","LoadId"}.Any(k=>a.S(k)=="" || a.S(k)!=b.S(k)) ||
            a.P("WorldSeed").Known() || b.P("WorldSeed").Known() || a.I("SandboxFrame")<0 ||
            a.I("SandboxFrame")>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
            a.I("SeatObservationSequence")<=0 || a.I("SeatObservationSequence")>=b.I("SeatObservationSequence") ||
            a.P("CapturedAtUtc") is not {ValueKind:JsonValueKind.String} one || !one.TryGetDateTimeOffset(out var first) ||
            b.P("CapturedAtUtc") is not {ValueKind:JsonValueKind.String} two || !two.TryGetDateTimeOffset(out var last) || last<=first)
            return null;
        bool Empty(J v,out J[] nodes,out decimal balance){
            var rows=PlayerScience(v,w.T,w.Seat,out nodes,out balance);var t=v.P("Technology");
            return rows is {Length:0} && HasRows(t,"QueueConstraints") && !t.List("QueueConstraints").Any() &&
                nodes.Select(x=>x.S("DefinitionName")).Distinct(StringComparer.OrdinalIgnoreCase).Count()==nodes.Length &&
                nodes.All(x=>x.P("IsInQueue").ValueKind==JsonValueKind.False && Price39(x,"InvestedScience",out _));
        }
        if(!Empty(w.Before,out var old,out var x) || !Empty(w.After,out var items,out var y) ||
            old.Length!=items.Length || x<=y || w.Before.P("Technology").I("CompletedCount")+1!=w.After.P("Technology").I("CompletedCount"))return null;
        var restored=items.ToDictionary(n=>n.S("DefinitionName"),StringComparer.Ordinal);
        foreach(var n in old){
            string id=n.S("DefinitionName");
            if(!restored.TryGetValue(id,out var v) || n.I("EraIndex")!=v.I("EraIndex") || n.I("EraIndex")<0)return null;
            if(id!=name && ((n.S("State")=="Completed")!=(v.S("State")=="Completed") ||
                n.P("InvestedScienceExact").D()!=v.P("InvestedScienceExact").D()))return null;
        }
        var start=old.SingleOrDefault(r=>r.S("DefinitionName")==name);
        if(!restored.TryGetValue(name,out var end) || start.S("State")!="Available" || end.S("State")!="Completed" ||
            !Price39(start,"Cost",out var price) || price<=0 ||
            !Price39(start,"ResearchCost",out var ask) || price!=ask ||
            !Price39(end,"Cost",out var final) || price!=final ||
            !Price39(end,"ResearchCost",out var due) || price!=due ||
            !Price39(start,"InvestedScience",out var spent) || price<=spent ||
            end.P("InvestedScienceExact").D()!=price || x-y!=price-spent)return null;
        return new(name,x,y,spent,price,old.Count(n=>n.S("State")=="Completed"),items.Count(n=>n.S("State")=="Completed"));
    }

    static TargetAssessment InstantTarget(ActionWitness w,SimulationWitness a,SimulationWitness b)
    {
        if(InstantReading(w) is not {} effect || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame))
            return Unread("ImmediateResearchUnbound");
        bool noTree=false;
        int index=-1;
        foreach(var pair in new[]{(Sample:a,View:w.Before,Stock:effect.Start),(Sample:b,View:w.After,Stock:effect.End)}){
            var sample=pair.Sample;var sim=sample.Actual;var science=sim.P("Science");
            if(!HasRows(science,"Rows") || science.I("Updated")<0 || science.I("Updated")>sim.I("Frame") ||
                NativeDecimal(science.P("Stock"),sample.Scale) is not decimal stock)return Unread("MissingResearchSnapshot");
            if(science.List("Rows").Any() || stock!=pair.Stock)return Observed(false,"ImmediateQueueAndStock");
            if(sim.P("TechnologyReadback").ValueKind==JsonValueKind.Undefined &&
                sim.P("TechnologyBook").ValueKind==JsonValueKind.Undefined){noTree=true;continue;}
            var check=ReadResearchBook(pair.View,sim,w.T,w.Seat,sample.Frame,sample.Scale);
            if(check.State=="Mismatch")return Observed(false,"ImmediateTechnologyList");
            if(check.State!="Match")return Unread("NoBoundTechnologyBook");
            var match=sim.P("TechnologyBook").List("Rows").Single(r=>r.S("Definition")==effect.Name);
            if(index>=0 && index!=match.I("Index"))return Observed(false,"TechnologyIndexChanged");
            index=match.I("Index");
        }
        if(noTree)return index<0?new("ContextOnly","StockAndQueueWithoutTechnologyList"):Unread("MixedTechnologyBook");
        return Observed(true,"ImmediateTechnologyAndStock");
    }

    static bool InstantLine(InstantStudy effect,int frame,string body)
    {
        string prefix="Confirmed enqueue_technology in frame "+frame+". Observations=";
        var found=body.Split('\n').Select(x=>x.TrimEnd('\r')).Where(x=>
            x.StartsWith(prefix,StringComparison.Ordinal) ||
            x.Contains("Completed "+effect.Name+" immediately.",StringComparison.Ordinal)).ToArray();
        return found.Length==1 && Enumerable.Range(1,3).Any(count=>found[0]==prefix+count+". "+effect.Caption);
    }

    static bool PendingScienceReply(J args,string body,int frame,string update)
    {
        var selected=ReadRequested(args,true);int total=selected.Length;
        if(total<2 || total>50 || selected.Any(q=>!MemoryName(q.Name)) ||
            selected.Select(q=>q.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=total)return false;
        string op=args.S("op"),key=selected[0].Name,tail=string.Join(", ",selected.Skip(1).Select(q=>q.Name));
        string rest=total==2?"Item 2":$"Items 2-{total}";
        string marker=$"WARNING [PendingOrUnverified] research {op} request 1/{total} (0 confirmed; 1 pending/unverified) {key}. "+
            $"Confirmed 0 items. 1 submitted item(s) pending/unverified (verify before retrying). Stopped at item 1/{total} {key} (submitted): ";
        var lines=body.Replace("\r\n","\n").TrimEnd('\n').Split('\n');
        if(lines.Length!=4 || update=="" || lines[3]!=update || lines[2]!="Current queue unconfirmed. Read the player panel before editing again.")return false;
        foreach(int n in Enumerable.Range(1,3)){
            string msg=$"Accepted. Queue still unchanged at frame {frame}. Observations={n}. Check the latest queue. No further orders sent.";
            if(lines[0]==marker+msg+$" {rest} not submitted. Review the latest research queue before deciding next steps. Attempted 1/{total}. Matched replies 1." &&
                lines[1]=="BatchBreakdown: [Applied]=[none] | [Auto-enqueued prerequisites]=[none] | "+
                $"[Pending/unverified]=[{key}] | [Unsubmitted remaining]=[{tail}] | [Stop reason]=PendingOrUnverified: {key} — {msg} "+
                "(do not replay applied items; submit only remaining unsubmitted intents)")return true;
        }
        return false;
    }

    static string CompletionUpdate(ActionWitness w,InstantStudy effect)
    {
        var a=w.Before.P("Economy");var b=w.After.P("Economy");
        if(a.I("CityCountingTowardCap")<0 || a.I("CityCap")<0 || b.I("CityCountingTowardCap")<0 || b.I("CityCap")<0)return "";
        string extra=a.I("CityCap")!=b.I("CityCap") || a.I("CityCountingTowardCap")!=b.I("CityCountingTowardCap")
            ?$", CityCap={b.I("CityCountingTowardCap")}/{b.I("CityCap")}":"";
        return "- **Updated this turn** ScienceStock="+effect.End.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+
            ", TechsCompleted="+effect.Count+extra;
    }

    void PendingScience(J tool,J a,J primary,string body,string? delivery)
    {
        if(!SuccessfulOrder(a) || !SuccessfulOrder(primary) || primary.I("OutcomeKind")!=2 || tool.B("Succeeded") ||
            tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=0 || tool.S("ErrorCode")!="PendingOrUnverified")return;
        int t=a.I("Turn"),e=a.I("EmpireIndex"),r=a.I("Round");
        string id=a.S("ActionId");if(id=="" || id!=primary.S("ActionId"))return;
        var p=a.P("Parameters");var args=Parse(tool.S("ArgumentsJson"));var requested=ReadRequested(args,true);
        if(requested.Length==0 || requested[0].Name!=p.S("technologyName"))return;
        var ordered=views.Where(x=>x.I("Turn")==t && x.I("Seat")==e && x.S("ActionId")==id).OrderBy(x=>x.I("Seq")).ToArray();
        if(ordered.Length!=2 || ordered.Any(x=>x.S("ToolName")!="research_queue" || x.S("ActionType")!=a.S("ActionType") ||
            x.S("BatchId")!=id || x.I("ItemIndex")!=1 || x.I("BatchTotal")!=requested.Length ||
            x.S("NativeOrder")!=a.S("OrderType") || x.List("AutoQueuedPrerequisites").Any()))return;
        var pre=ordered[0];var post=ordered[1];var d=tool.P("Delivery");
        int begin=pre.I("SandboxFrame"),end=post.I("SandboxFrame");
        if(pre.S("Stage")!="pre_action" || pre.S("Disposition")!="pre_action" || post.S("Stage")!="post_pending" ||
            post.S("Disposition")!="submitted_unverified" || pre.I("Seq")>=post.I("Seq") || begin<0 || end<=begin ||
            d.I("InputFrame")!=begin || d.I("ReturnedFrame")!=end)return;
        J Read(J row)=>ReadView(row.S("RelativePath"),t,e,row.I("SandboxFrame"),row.S("Sha256"),false);
        var b=Read(pre);var f=Read(post);
        if(b.P("Meta").I("SeatObservationSequence")!=d.I("InputObservation") ||
            f.P("Meta").I("SeatObservationSequence")!=d.I("ReturnedObservation"))return;
        var w=new ActionWitness(t,e,a.I("SubPhaseIndex"),r,end,a.S("ActionType"),a.S("OrderType"),p,args,b,f,body,delivery){Primary=primary};
        if(InstantReading(w) is not {} effect)return;
        string delta=CompletionUpdate(w,effect);
        bool told=PendingScienceReply(args,body,end,delta);
        // Keep the original PendingOrUnverified disposition. This is a
        // retrospective detection of an incomplete historical receipt.
        CheckValue("PendingScienceEffect",t,e,r,end,"Spent."+effect.Name,Number(effect.Cost-effect.Prior),Number(effect.Start-effect.End));
        CheckValue("PendingScienceFeedback",t,e,r,end,"CompletionNotReported","Confirmed","Pending",
            delivery??(told?"PendingOnly":"UnverifiedNotice"));
        CheckValue("PendingScienceTail",t,e,r,end,"Unsubmitted",(requested.Length-1).ToString(),
            told?(requested.Length-1).ToString():"",delivery);
        var check=directByView.TryGetValue(pre.S("Sha256"),out var x) && directByView.TryGetValue(post.S("Sha256"),out var y)?
            InstantTarget(w,x,y):Unread("NoScopedSimulationPair");
        CheckValue("PendingScienceNative",t,e,r,end,check.Evidence,"Direct",check.State,check.State);
    }
}
