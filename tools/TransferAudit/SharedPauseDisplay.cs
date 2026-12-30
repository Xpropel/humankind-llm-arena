using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Shared.Pause historically expects the tag on an ordinary row behind a shared head.
    // Classify only the signed tool body already extracted by CompareMessages. Never count
    // a recipient, an independent effect, a project's funding or a second payment here.
    sealed record SharedPauseDisplay(string Scope,string? Notice=null,string? RowOne=null,
        bool? HeaderFound=null,bool? ShiftFound=null,bool? OrdinaryRowTagFound=null,
        bool DiagnosticOnly=true,int ScoreCredit=0);

    SharedPauseDisplay ReadSharedPause(ActionWitness w,J offered,J joined)
    {
        var ticket=w.Primary;string key=ticket.S("ActionId"),city=w.Parameters.S("settlementGuid");
        var m=w.Before.P("Meta");var n=w.After.P("Meta");
        if(w.Delivery!=null || w.Phase!=1 || w.Kind!="participate_shared_project" ||
            w.Order!="OrderParticipateToEmpireWideConstruction" || ticket.I("OutcomeKind")!=1 ||
            !SuccessfulOrder(ticket) || ticket.S("ActionType")!=w.Kind || ticket.S("OrderType")!=w.Order ||
            !WholeObject(w.Args,3) || !WholeObject(w.Parameters,2) || !SharedIntent(w.Args,w.Parameters) ||
            orders.Where(x=>x.S("ActionId")==key && x.I("Turn")==w.T && x.I("EmpireIndex")==w.Seat)
                .Take(2).ToArray() is not [var order] || !SuccessfulOrder(order) ||
            !QueueReceiptKey(order.S("ReceiptId")) || orders.Count(x=>x.S("ReceiptId").Same(order.S("ReceiptId")))!=1 ||
            tools.Where(x=>x.S("ReceiptId").Same(order.S("ReceiptId"))).Take(2).ToArray() is not [var tool] ||
            key!=tool.S("ToolCallId")+"_0" || !OwnSingleActionBound(w,order,tool,0,1,"city_queue") ||
            !FieldFalse(tool,"IsEndTurnGate") || tool.S("ErrorCode")!="" ||
            !DraftCancellationClock(tool,w.Before,w.After) || n.I("SandboxFrame")!=w.Frame ||
            !attemptLinks.TryGetValue(order,out var links) || links is not [{Slot:0,Count:1,State:"ExactToolBody"} link] ||
            link.Call!=tool.I("ProviderCallSequence") || link.Digest!=Digest(tool.S("ReceiptId")) ||
            VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body ||
            ticket.S("VerificationMessage")!=order.S("VerificationMessage"))return new("UnboundReceipt");

        // Expose the three literal predicates separately even when a newer, stronger
        // reconstruction cannot be made. A missing or duplicate row has no marker verdict.
        const string heading="Shared Participation Paused Prior Head",shift="from `[0]` to `[1]`";
        const string ordinary="Queued behind shared `[0]` — 0 Ind/t";
        var rows=w.Body.Split('\n').Where(x=>x.TrimStart().StartsWith("- `[",StringComparison.Ordinal)).ToArray();
        var second=rows.Where(x=>x.TrimStart().StartsWith("- `[1]` ",StringComparison.Ordinal)).Take(2).ToArray();
        SharedPauseDisplay Parts(string scope,string? noticeText=null,string? rowText=null)=>
            new(scope,noticeText,rowText,w.Body.Contains(heading),w.Body.Contains(shift),
                second is [var one]?one.Contains(ordinary):null);
        var stages=views.Where(x=>x.S("ActionId")==key && x.I("Turn")==w.T && x.I("Seat")==w.Seat)
            .OrderBy(x=>x.I("Seq")).Take(3).ToArray();
        if(stages is not [var pre,var post] || pre.I("Seq")<=0 || pre.I("Seq")>=post.I("Seq") ||
            pre.S("Stage")!="pre_action" || pre.S("Disposition")!="pre_action" || post.S("Stage")!="post_accept" ||
            post.S("Disposition")!="confirmed" || pre.I("SandboxFrame")!=m.I("SandboxFrame") || post.I("SandboxFrame")!=w.Frame ||
            stages.Any(x=>x.S("BatchId")!=key || x.I("BatchTotal")!=1 || x.I("ItemIndex")!=1 ||
                x.S("ToolName")!="city_queue" || x.S("ActionType")!=w.Kind || x.S("NativeOrder")!=w.Order))
            return Parts("UnboundBatch");
        int width=m.I("WorldWidth"),height=m.I("WorldHeight");
        bool Current(J v)=>v.At("Meta.BridgeVersion").Value()=="0.6.20" && v.P("Meta").B("IsAlive") &&
            v.List("Settlements").Count(c=>c.P("SettlementGuid").Value()==city && c.S("Status")=="City")==1 &&
            HasRows(v,"UnavailableSections") && !v.List("UnavailableSections").Any() &&
            v.At("Economy.FixedPointScale").D()==1000;
        if(!Current(w.Before) || !Current(w.After) || !PositiveId(m.P("EmpireGuid").Value()) ||
            new[]{"GameId","LoadId","EmpireGuid","WorldWidth","WorldHeight"}.Any(k=>!SameData(m.P(k),n.P(k))) ||
            OrderedState(w.Before,w.T,w.Seat,city) is not {} prior || OrderedState(w.After,w.T,w.Seat,city) is not {} now ||
            prior.Rows.Length==0 || now.Rows.Length!=prior.Rows.Length+1 ||
            !prior.Rows.Zip(now.Rows.Skip(1)).All(p=>SameQueueItem(p.First,p.Second,false)) ||
            !SharedChange(offered,joined,city,w.Parameters.S("constructibleName"),w.Seat) ||
            !FitsShared(now.Rows[0],joined))return Parts("UnboundShift");

        var head=now.Rows[0];var old=prior.Rows[0];var moved=now.Rows[1];
        string former=old.S("DefinitionName"),added=head.S("DefinitionName");
        bool Single(J[] entries,string name,int count)=>entries.Count(q=>q.S("DefinitionName").Same(name))==count;
        J Parent(J v,J site){
            var all=v.P("WondersAndProjects").List("EmpireWideConstructions").Where(x=>x.I("EmpireIndex")==w.Seat).ToArray();
            if(all.Where(x=>x.S("ParticipationDefinitionName").Same(former)).Take(2).ToArray() is not [var p] ||
                p.S("ParticipationDefinitionName")!=former || p.S("Status") is not ("InConstruction" or "Freezed") ||
                !p.B("IsAllocated") || !FieldFalse(p,"VisibleSiteOnly") || !p.B("ParticipantsObserved") ||
                !MemoryName(p.S("DefinitionName")) || p.I("TileIndex")<0 || p.I("TileIndex")>=(long)width*height ||
                all.Count(x=>x.S("DefinitionName").Same(p.S("DefinitionName")) || x.I("TileIndex")==p.I("TileIndex") ||
                    x.S("ProjectReference").Same(p.S("ProjectReference")))!=1 ||
                all.Count(x=>x.S("ParticipationDefinitionName").Same(added) || x.I("TileIndex")==site.I("TileIndex") ||
                    x.S("DefinitionName").Same(site.S("DefinitionName")) || x.S("ProjectReference").Same(site.S("ProjectReference")))!=1 ||
                !UniquePositive(p.List("ParticipatingSettlementGuids").Select(x=>x.ValueKind==JsonValueKind.Number?x.Value():"")) ||
                !p.List("ParticipatingSettlementGuids").Any(x=>x.Value()==city) ||
                p.S("ProjectReference").Length!=64 || !p.S("ProjectReference").All(char.IsAsciiHexDigit) ||
                p.S("ProjectReference").Same(site.S("ProjectReference")) || p.I("TileIndex")==site.I("TileIndex") ||
                p.S("DefinitionName").Same(site.S("DefinitionName")))return default;
            return p;
        }
        var p0=Parent(w.Before,offered);var p1=Parent(w.After,joined);
        if(!Single(prior.Rows,former,1) || !Single(now.Rows,former,1) || !Single(prior.Rows,added,0) ||
            !Single(now.Rows,added,1) || !FitsShared(old,p0) || !p1.Known() ||
            new[]{"ProjectReference","DefinitionName","TileIndex","CostExact","InvestedExact"}.Any(k=>!SameData(p0.P(k),p1.P(k))) ||
            moved.S("Category")!=old.S("Category") || moved.P("ProductionCostExact").D()!=old.P("ProductionCostExact").D() ||
            moved.P("InvestedProductionExact").D()!=old.P("InvestedProductionExact").D() ||
            UsableAmount(moved.P("InvestedProductionExact"),1000,false) is not decimal paid ||
            UsableAmount(moved.P("ProductionCostExact"),1000,false) is not decimal cost || paid>=cost)
            return Parts("UnboundPriorProject");

        string vm=ticket.S("VerificationMessage");
        const string header="SUCCESS Queue edits confirmed. Attempted 1/1. Matched replies 1.";
        string start=header+"\n"+vm+"\n";
        int tile=joined.I("TileIndex"),timer=joined.I("NumberOfRemainingProductionTurns");
        if(tile<0 || tile>=(long)width*height || !MemoryName(joined.S("DefinitionName")) ||
            UsableAmount(joined.P("ProductionGainPerTurnExact"),1000,false) is not decimal rate ||
            UsableAmount(joined.P("InvestedExact"),1000,false) is not decimal done ||
            UsableAmount(joined.P("CostExact"),1000,false) is not decimal price || done>=price)
            return Parts("UnboundNewProject");
        string duration=timer is >0 and <int.MaxValue && timer==joined.I("RemainingTurns") &&
            FieldFalse(joined,"IsFrozen") && rate>0?$"{timer}t":"unavailable";
        string siteText=$"Shared site | F{m.I("SandboxFrame")} -> F{w.Frame} | E{w.Seat} | city {city} | "+
            $"{joined.S("DefinitionName")} at ({tile%width},{tile/width}) | InConstruction | invested {Number(done)}/{Number(price)} | "+
            $"participants {joined.List("ParticipatingSettlementGuids").Count()} | rate {Number(rate)}/t | timer {duration} | "+
            $"city row {head.P("ConstructionId").Value()} at [0].";
        string lead=$"Confirmed {w.Kind} in frame {w.Frame}. Observations=";
        if(vm.Split('\n') is not [var first,var secondLine] || secondLine!=siteText ||
            !first.StartsWith(lead,StringComparison.Ordinal) || !first.EndsWith('.') ||
            first.Length<=lead.Length+1 || !PositiveId(first[lead.Length..^1]) ||
            !w.Body.StartsWith(start,StringComparison.Ordinal) || w.Body.Split(header).Length!=2 ||
            !PrintedRowIdentities(w.Body,now.Rows,false,width,height))return Parts("UnboundDisplay");
        string Label(int i,string name){
            string prefix=$"  - `[{i}]` ",end=$" (`{name}`)";
            int at=rows[i].IndexOf(end,StringComparison.Ordinal);
            if(at<=prefix.Length || !rows[i].StartsWith(prefix,StringComparison.Ordinal))return "";
            string title=rows[i][prefix.Length..at];
            return title.Length<=200 && !title.Any(char.IsControl) && !title.Contains('`') ? title+end : "";
        }
        string fresh=Label(0,added),previous=Label(1,former);
        if(fresh=="" || previous=="")return Parts("UnboundDisplay");
        string notice=$"**{heading}**: Inserting {fresh} at `[0]` shifted {previous} "+
            $"(Shared project total {Number(paid)} -> {Number(paid)}/{Number(cost)} Ind. City contribution unknown.) "+
            $"{shift} (this city pauses participation while behind the head). To resume it first, use "+
            $"`city_queue(cityId=\"{city}\", op=\"move\", from=0, to={now.Rows.Length-1})` "+
            "(or `op=\"remove\", index=0` to stop this city's participation).";
        string rest=w.Body[start.Length..];
        string note=rest.StartsWith(notice+"\n- **",StringComparison.Ordinal) &&
            w.Body.Split(heading).Length==2 && w.Body.Split(shift).Length==2 ? "ExactCityPause" :
            rest.StartsWith("- **",StringComparison.Ordinal) && !w.Body.Contains(heading) ? "Absent" : "OtherOrAmbiguous";
        string row=rows[1];string marker="Unverified";
        if(PrintedFinalRow(w.Body,head,false,width,height) && PrintedFinalRow(w.Body,moved,false,width,height)){
            string amount=$" | `{Number(paid)}/{Number(cost)}` Ind | ";
            string prefix=$"  - `[1]` {previous} ";
            if(row.StartsWith(prefix,StringComparison.Ordinal) && row.Split(amount) is [var left,_] && left.Length>=prefix.Length)
                marker=left[prefix.Length..] switch {
                    "[**PAUSED SHARED — behind `[0]`, 0 Ind/t until moved to `[0]`**]"=>"SharedBehind",
                    "[**PAUSED SHARED — EMPIRE-WIDE STALLED: 0 Cities funding at `[0]`, `+0.0 Ind/t`!**]"=>"StalledLabel",
                    "[**PAUSED SHARED** 0/t here]"=>"SharedShort",
                    "[SHARED · local production paused]"=>"ProductionPaused",
                    "[SHARED · local contribution uncertain]"=>"ContributionUncertain",
                    "[Queued behind shared `[0]` — 0 Ind/t until `[0]` finishes]"=>"Ordinary",
                    _=>"Other"
                };
        }
        return Parts("SignedBodyOnly",note,marker);
    }
}
