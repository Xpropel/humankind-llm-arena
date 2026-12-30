using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Reporting only, after reference selection and scoring. No seat data, notices,
    // absolute timestamps or credentials are exposed in the diagnostic output.
    sealed record ClockEdge(int Turn,int Seat,int Frame,int Calls,int Revisions,string Root,
        string SeatWindow="Unavailable",int? Revision=null,decimal? PriorEndMs=null,
        decimal? BeginMs=null,decimal? EndMs=null,decimal? EnterMs=null,decimal? LeaveMs=null);

    static ClockEdge ClockBoundary(IReadOnlyList<J> group,int turn,int seat,int frame,
        DateTimeOffset capture,int queries)
    {
        var invalid=new ClockEdge(turn,seat,frame,queries,group.Count,"Inconclusive");
        if(turn<=0 || seat is <0 or >3 || frame<0 || queries<1 || capture==default || group.Count<2 ||
           RevisionFor(group,capture)!=-1)return invalid;
        long t=capture.UtcDateTime.Ticks;
        decimal Ms(long mark)=>(mark-t)/10000m;
        int index=-1;
        long previous=0,prior=0,begin=0,end=0;
        var initial=group[0];
        // Never choose a later observation based on its content.
        for(int i=0;i<group.Count;i++){
            var r=group[i];
            if(r.I("Version")!=1 || r.I("DetailSchema")!=3 || r.I("TimingReadback")!=1 ||
               r.I("Turn")!=turn || r.I("Frame")!=frame || r.I("Revision")!=i ||
               r.I("Tiles")<=0 || r.I("Tiles")!=initial.I("Tiles") || r.I("One")<1 || r.I("One")!=initial.I("One") ||
               r.I("Process")<1 || r.I("Process")!=initial.I("Process") ||
               new[]{"Token","Game","Load"}.Any(k=>r.S(k)=="" || r.S(k)!=initial.S(k)) ||
               Stamp(r,"BeganUtc") is not {} open || Stamp(r,"Utc") is not {} finish ||
               finish<open || open.UtcDateTime.Ticks<=previous)return invalid;
            long start=open.UtcDateTime.Ticks,stop=finish.UtcDateTime.Ticks;
            if(index<0 && stop>t){index=i;prior=previous;begin=start;end=stop;}
            previous=stop;
        }
        if(index<0 || index>0 && begin>t)return invalid;
        var root=invalid with{
            Root=begin>t?"BeforeFirstBatch":index==0?"FirstBatchOverlap":"LaterRevisionOverlap",
            Revision=index,PriorEndMs=index>0?Ms(prior):null,BeginMs=Ms(begin),EndMs=Ms(end)};
        return DescribeSeatTiming(root,group[index],seat,frame,t,begin,end);
    }

    static ClockEdge DescribeSeatTiming(ClockEdge root,J row,int seat,int frame,long t,long begin,long end)
    {
        decimal Ms(long mark)=>(mark-t)/10000m;
        var win=row.P("DiagnosticSeatWindow");
        if(!win.Known())return root;
        var bad=root with{SeatWindow="Invalid"};
        if(!WholeObject(win,4) || win.I("Schema")!=1 || !win.B("DiagnosticOnly") ||
           win.List("EnteredUtcTicks").ToArray() is not {Length:4} entered ||
           win.List("FinishedUtcTicks").ToArray() is not {Length:4} finished ||
           row.List("Seats").ToArray() is not {Length:4} arms ||
           !arms.Select(x=>x.I("Seat")).Order().SequenceEqual(new[]{0,1,2,3}) ||
           arms.Where(x=>x.I("Seat")==seat).ToArray() is not [var mine] ||
           mine.P("Simulation").I("Seat")!=seat || !PublishedAt(mine.P("Simulation").I("Frame"),frame) ||
           ReadSampleCost(row.P("DiagnosticSampleCost")) is not {} cost ||
           ReadPayloadCost(cost,row.P("DiagnosticPayloadWindow"),row.P("Revision"))==null)return bad;
        var offsets=row.P("DiagnosticSampleCost").List("Offsets").ToArray();
        var order=new (long Entry,long Exit,long From,long To)[4];
        for(int i=0;i<4;i++){
            if(!CostTick(entered[i],out long a) || !CostTick(finished[i],out long b) ||
               !CostTick(offsets[i][0],out long lo) || !CostTick(offsets[i][7],out long hi) ||
               a<begin || b<=a || b>end || hi<=lo)return bad;
            order[i]=(a,b,lo,hi);
        }
        // Windows are indexed by seat; poll order is not necessarily numeric.
        long lastUtc=begin,lastOffset=0;
        foreach(var span in order.OrderBy(s=>s.Entry)){
            if(span.Entry<lastUtc || span.From<lastOffset)return bad;
            lastUtc=span.Exit;lastOffset=span.To;
        }
        var interval=order[seat];
        string kind=t<interval.Entry?"BeforeSeat":t>interval.Exit?"AfterSeat":
            t==interval.Entry || t==interval.Exit?"SeatBoundary":"InsideSeat";
        return root with{SeatWindow=kind,EnterMs=Ms(interval.Entry),LeaveMs=Ms(interval.Exit)};
    }

    object ClockBoundaries()
    {
        // One row for duplicate references to the same input clock, even if
        // a panel and an action used different service paths.
        var pending=new Dictionary<(int Turn,int Seat,int Frame,DateTimeOffset Time),int>();
        foreach(var item in timings){
            J hit=JsonSerializer.SerializeToElement(item);
            if(hit.S("Disposition")!="Ambiguous" || hit.I("Count")<2 || hit.P("Selected").D()!=-1 ||
               hit.P("DiagnosticOnly").D()!=-1 || Stamp(hit,"Captured") is not {} at)continue;
            var key=(hit.I("Turn"),hit.I("Seat"),hit.I("Frame"),at);
            pending[key]=pending.GetValueOrDefault(key)+1;
        }
        var rows=new List<ClockEdge>();
        foreach(var x in pending.OrderBy(p=>p.Key.Turn).ThenBy(p=>p.Key.Seat).ThenBy(p=>p.Key.Frame).ThenBy(p=>p.Key.Time)){
            var q=x.Key;
            if(revisions.TryGetValue((q.Turn,q.Frame),out var group))
                rows.Add(ClockBoundary(group,q.Turn,q.Seat,q.Frame,q.Time,x.Value));
            else rows.Add(new(q.Turn,q.Seat,q.Frame,x.Value,0,"Inconclusive"));
        }
        return new{DiagnosticOnly=true,NewDirectCredit=0,NewReceiptCredit=0,
            Scope="Ambiguous multi-revision windows only. Milliseconds relative to the same player's read. Seat marks never replace whole-sample cutoffs or establish effects.",
            Rows=rows};
    }
}
