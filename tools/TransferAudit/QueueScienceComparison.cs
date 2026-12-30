using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The projection is a second public representation. Its age is unknown.
    // Preserve every original finding, endpoint, score and recipient.
    sealed record QueueCrosscheck(int Turn,int Seat,int Frame,int Revision,int Observation,int Findings,
        string View,string Native,string Relation,int ProjectedCount,int DepartmentCount,int EqualPrefix,int Moved,
        decimal? ProjectedHead,decimal DepartmentHead,decimal Cost,int Updated,int BookUpdated,QueueLater? Later);
    sealed record QueueLater(string Basis,int Frame,int Revision,int DepartmentCount,int CheckedSamples);
    readonly List<QueueCrosscheck> queueCrosschecks=[];
    readonly Dictionary<J,TransitEcho> researchReceivers=[];
    sealed record QueueReceipt(string Channel,int Issued,int Received,int Items,decimal Paid,decimal Cost,decimal? Earlier);
    readonly Dictionary<string,List<QueueReceipt>> queueReadings=new(StringComparer.OrdinalIgnoreCase);

    // Bind the independent department queue to each visible native book row,
    // including era, identifier, cost and investment. No inference from cost alone.
    static ScienceRead? QueuePublication(J row,J basis,int seat)
    {
        int f=row.I("Frame"),r=row.I("Revision"),scale=row.I("One");
        if(f<0 || r<0 || seat<0 || scale<=0 || scale!=basis.I("One") || row.I("Turn")!=basis.I("Turn") ||
            row.S("Game")!=basis.S("Game") || row.S("Load")!=basis.S("Load") || row.I("Tiles")!=basis.I("Tiles") ||
            row.S("Token")!=basis.S("Token") || row.I("Process")!=basis.I("Process") || row.I("Version")!=1 ||
            TechnologyVersion(row)!=1 || Stamp(row,"BeganUtc") is not {} start || Stamp(row,"Utc") is not {} end || start>end ||
            row.List("Seats").Where(e=>e.I("Seat")==seat).Take(2).ToArray() is not [var own] || !own.B("IsAlive"))return null;
        var sim=own.P("Simulation");var q=sim.P("Science");var book=sim.P("TechnologyBook");
        int stamp=q.I("Updated"),table=book.I("Updated");
        if(sim.I("Seat")!=seat || !PublishedAt(sim.I("Frame"),f) || stamp<0 || stamp>sim.I("Frame") ||
            book.I("Viewer")!=seat || table<0 || table>sim.I("Frame") || !HasRows(book,"Rows") ||
            !ResearchList(q,scale,out var items) || ScienceCells(q.P("Rows"),true) is not {} native ||
            ScienceCells(own.P("Research"),false) is not {} projected || projected.Length>native.Length)return null;
        var rows=book.List("Rows").ToArray();
        if(rows.Length is <1 or >4096 || rows.Count(x=>x.B("Queued"))!=items.Length ||
            rows.Any(x=>!MemoryName(x.S("Definition")) || x.I("Index") is <0 or int.MaxValue ||
                x.P("Queued").ValueKind is not (JsonValueKind.True or JsonValueKind.False)) ||
            rows.Select(x=>x.S("Definition")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=rows.Length ||
            rows.Select(x=>x.I("Index")).Distinct().Count()!=rows.Length)return null;
        var nodes=rows.Where(x=>x.B("Queued")).ToDictionary(x=>x.I("Index"));
        foreach(var item in items){
            if(!nodes.TryGetValue(item.I("Index"),out var n) || n.S("State") is "" or "Completed" ||
                n.S("Definition")!=item.S("Definition") || n.I("EraIndex")!=item.I("EraIndex") ||
                n.I("Cost")!=item.I("Cost") || n.I("Invested")!=item.I("Invested"))return null;
        }
        return new(f,r,stamp,table,q.I("Stock"),book,q,native,projected,start,end);
    }

    static string? QueueRelation(ScienceRead s)
    {
        var a=s.Projected;var b=s.Native;
        if(b.Length==0 || a.Length>b.Length)return null;
        if(a.Length==0)return "EmptyProjection";
        string? shape=ProjectionShape(a,b);
        if(shape is "ProjectedPrefix" or "OrderOnly")return shape;
        if(a[0].Invested>=b[0].Invested || a[0] with{Invested=b[0].Invested}!=b[0] ||
           !a.Skip(1).SequenceEqual(b.Skip(1).Take(a.Length-1)))return null;
        return a.Length==b.Length?"LowerHeadInvestment":"ShorterWithLowerHead";
    }

    // Stop at the first missing, overlapping, non-monotone or changed observation.
    // A later append may extend the queue, but never change an earlier item.
    // The result describes recorded samples only. It is never a second as-of selector.
    QueueLater? QueueAlignment(J sample,ScienceRead first,int seat,DateTimeOffset captured,string kind)
    {
        var last=first;
        int checkedSamples=0;
        var timeline=revisions.Where(x=>x.Key.turn==sample.I("Turn") && x.Key.frame>=first.F)
            .OrderBy(x=>x.Key.frame).SelectMany(x=>x.Value).Skip(first.R+1);
        foreach(var row in timeline){
            if(QueuePublication(row,sample,seat) is not {} next || next.Start<=captured || next.Start<=last.End ||
               (last.F==next.F?next.R!=last.R+1:next.F<=last.F || next.R!=0) ||
               next.Updated<last.Updated || next.CatalogStamp<last.CatalogStamp || next.Stock!=last.Stock ||
               next.Native.Length<last.Native.Length || !last.Native.SequenceEqual(next.Native.Take(last.Native.Length)) ||
               !last.Science.List("Rows").Select(x=>x.I("Index")).SequenceEqual(
                   next.Science.List("Rows").Take(last.Native.Length).Select(x=>x.I("Index"))) ||
               next.Native.Length>last.Native.Length && next.Updated<=last.Updated ||
               next.Projected.Length<last.Projected.Length)return null;
            checkedSamples++;
            if(next.Native.SequenceEqual(next.Projected))
                return new(next.F==first.F?"SameFrameLater":"LaterFrame",next.F,next.R,next.Native.Length,checkedSamples);
            if(kind=="OrderOnly"){
                if(!next.Projected.SequenceEqual(first.Projected))return null;
            }else if(next.Projected.Length>0){
                var paid=next.Projected[0].Invested;
                if(paid!=next.Native[0].Invested && paid!=(first.Projected.FirstOrDefault().Invested) ||
                    last.Projected.Length!=0 && paid<last.Projected[0].Invested ||
                    next.Projected[0] with{Invested=next.Native[0].Invested}!=next.Native[0] ||
                    !next.Projected.Skip(1).SequenceEqual(next.Native.Skip(1).Take(next.Projected.Length-1)))return null;
            }
            last=next;
        }
        return null;
    }

    void NoteQueueCrosscheck(J sample,J raw,J view,string hash,int offset)
    {
        var items=discrepancies.Skip(offset).Where(x=>x.Stage=="NativeQueue" && x.Field.StartsWith("Tech",StringComparison.Ordinal)).ToArray();
        if(items.Length==0 || items.Any(x=>x.Clock!="AsOf" || x.QueueReading==null ||
            x.Result is not ("DifferentTechnology" or "SimulationAgreesWithPlayer") || !x.PlayerViewSha256.Same(hash)))return;
        var meta=view.P("Meta");var tech=view.P("Technology");
        int t=meta.I("Turn"),e=meta.I("EmpireIndex"),f=meta.I("SandboxFrame"),r=sample.I("Revision"),scale=sample.I("One");
        if(!directByView.TryGetValue(hash,out var anchor) || !projectionByView.TryGetValue(hash,out var projected) ||
            !anchor.Snapshot.Equals(sample) || !raw.Equals(projected) || !raw.P("Simulation").Equals(anchor.Actual) ||
            anchor.Viewer!=e || anchor.Turn!=t || anchor.Frame!=f || anchor.Scale!=scale || sample.I("Turn")!=t ||
            sample.I("Frame")!=f || sample.S("Game")!=meta.S("GameId") || sample.S("Load")!=meta.S("LoadId") ||
            sample.S("Token")=="" || sample.I("Process")<=0 || meta.I("SeatObservationSequence")<=0 || meta.P("WorldSeed").Known() ||
            items.Any(d=>d.Turn!=t || d.Seat!=e || d.Frame!=f || d.Revision!=r) ||
            Stamp(meta,"CapturedAtUtc") is not {} captured || !revisions.TryGetValue((t,f),out var group) ||
            r<0 || r>=group.Count || RevisionFor(group,captured)!=r || !group[r].Equals(sample) ||
            QueuePublication(sample,sample,e) is not {} pair || QueueRelation(pair) is not {} label ||
            OrderedState(view,t,e,"") is not {} q || !SameScience(pair.Science,q.Rows,tech,e,scale) ||
            tech.S("ResearchStockSource")!="Simulation.TechnologyQueue.CurrentResourceStock" ||
            !Price39(tech,"ResearchNet",out var net) || !Price39(view.P("Economy"),"ResearchNet",out var rate) || net!=rate ||
            ReadResearchBook(view,anchor.Actual,t,e,f,scale).State!="Match" ||
            q.Rows.Any(k=>!Price39(k,"InvestedScience",out _) || !Price39(k,"Cost",out _)))return;
        var left=pair.Projected;var right=pair.Native;
        int equal=left.Zip(right).TakeWhile(k=>k.First==k.Second).Count();
        int shifted=left.Zip(right).Count(k=>k.First.Key!=k.Second.Key);
        queueCrosschecks.Add(new(t,e,f,r,meta.I("SeatObservationSequence"),items.Length,hash,anchor.NativeSha256,label,
            left.Length,right.Length,equal,shifted,left.Length>0 && left[0].Key==right[0].Key?left[0].Invested/(decimal)scale:null,
            right[0].Invested/(decimal)scale,right[0].Cost/(decimal)scale,pair.Updated,pair.CatalogStamp,
            QueueAlignment(sample,pair,e,captured,label)));
    }
}
