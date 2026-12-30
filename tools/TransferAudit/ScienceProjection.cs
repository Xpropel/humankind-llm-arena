using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Diagnostic only. No changes to ResolveFact, the as-of row, delivery or scores.
    sealed record ScienceTrail(string Kind,int Scale,int Slot,int ProjectedSlot,int TechnologyIndex,
        int ProjectedRaw,int ProjectedForIdentityRaw,int PlayerRaw,int PreviousStockRaw,int StockRaw,
        int PriorFrame,int PriorRevision,int FirstFrame,int FirstRevision,int QueueUpdated,int BookUpdated,
        int MatchingFrame,int MatchingRevision,int DivergentSamples,int LaterSamples,long AfterCaptureTicks,
        string FirstScienceSha256,string MatchingProjectionSha256);

    sealed record ScienceRead(int F,int R,int Updated,int CatalogStamp,int Stock,J Book,J Science,
        ScienceCell[] Native,ScienceCell[] Projected,DateTimeOffset Start,DateTimeOffset End);

    // LoadSamples has already checked sample and viewer identity, sequence and duplicate keys.
    // The visible native catalog is read directly, never reconstructed from the player's queue.
    static ScienceRead? ScienceSlice(J row,J basis,int seat)
    {
        int frame=row.I("Frame"),revision=row.I("Revision"),scale=row.I("One");
        if(frame<0 || revision<0 || row.I("Turn")!=basis.I("Turn") || scale<=0 || scale!=basis.I("One") ||
            row.S("Game")!=basis.S("Game") || row.S("Load")!=basis.S("Load") || row.I("Tiles")!=basis.I("Tiles") ||
            row.S("Token")!=basis.S("Token") || row.I("Process")!=basis.I("Process") || row.I("Version")!=1 ||
            TechnologyVersion(row)!=1 || Stamp(row,"BeganUtc") is not {} start || Stamp(row,"Utc") is not {} end ||
            end<start || row.List("Seats").Where(s=>s.I("Seat")==seat).Take(2).ToArray() is not [var actor])return null;
        var sim=actor.P("Simulation");var science=sim.P("Science");var book=sim.P("TechnologyBook");
        int stamp=science.I("Updated"),catalog=book.I("Updated");
        if(sim.I("Seat")!=seat || !PublishedAt(sim.I("Frame"),frame) || stamp<0 || stamp>sim.I("Frame") ||
            book.I("Viewer")!=seat || catalog<0 || catalog>sim.I("Frame") || !HasRows(book,"Rows") ||
            !HasRows(science,"Rows") || !HasRows(actor,"Research") ||
            NativeDecimal(science.P("Rate"),scale)==null || NativeDecimal(science.P("Stock"),scale) is not >=0)return null;
        var tree=book.List("Rows").ToArray();
        if(ScienceCells(science.P("Rows"),true) is not {} native ||
            ScienceCells(actor.P("Research"),false) is not {} projected || projected.Length!=native.Length ||
            tree.Length is <1 or >4096 || tree.Count(r=>r.B("Queued"))!=native.Length ||
            tree.Any(r=>!MemoryName(r.S("Definition")) || r.I("Index") is <0 or int.MaxValue ||
                r.P("Queued").ValueKind is not (JsonValueKind.True or JsonValueKind.False)) ||
            tree.Select(r=>r.S("Definition")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=tree.Length ||
            tree.Select(r=>r.I("Index")).Distinct().Count()!=tree.Length)return null;
        foreach(var rowNow in science.List("Rows")){
            var entry=tree.SingleOrDefault(x=>x.I("Index")==rowNow.I("Index"));
            if(!entry.B("Queued") || entry.S("State") is "" or "Completed" || entry.S("Definition")!=rowNow.S("Definition") ||
                entry.I("EraIndex")!=rowNow.I("EraIndex") || entry.I("Cost")!=rowNow.I("Cost") ||
                entry.I("Invested")!=rowNow.I("Invested"))return null;
        }
        return new(frame,revision,stamp,catalog,science.I("Stock"),book,science,native,projected,start,end);
    }

    ScienceTrail? ScienceProjectionTrail(J sample,J raw,J view,int seat,string field,string basis)
    {
        if(basis!="AsOf" || !field.StartsWith("TechQ",StringComparison.Ordinal))return null;
        var m=Regex.Match(field,@"\ATechQ(0|[1-9][0-9]*)\.Invested\z",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        if(!m.Success || !int.TryParse(m.Groups[1].Value,out int pos))return null;
        int turn=sample.I("Turn"),frame=sample.I("Frame"),scale=sample.I("One");
        var meta=view.P("Meta");var t=view.P("Technology");
        if(seat<0 || turn<=0 || sample.I("Process")<=0 || sample.S("Token")=="" || sample.S("Game")=="" ||
            sample.S("Load")=="" || meta.S("GameId")!=sample.S("Game") || meta.S("LoadId")!=sample.S("Load") ||
            (long)meta.I("WorldWidth")*meta.I("WorldHeight")!=sample.I("Tiles") || meta.I("SandboxFrame")!=frame ||
            meta.I("SeatObservationSequence")<=0 || meta.P("WorldSeed").Known() ||
            Stamp(meta,"CapturedAtUtc") is not {} captured || !revisions.TryGetValue((turn,frame),out var group) ||
            RevisionFor(group,captured)!=sample.I("Revision") || ScienceSlice(sample,sample,seat) is not {} s ||
            pos>=s.Native.Length || s.Native[pos].Invested==s.Projected[pos].Invested ||
            OrderedState(view,turn,seat,"") is not {} order || view.P("Economy").I("FixedPointScale")!=scale ||
            t.S("ResearchStockSource")!="Simulation.TechnologyQueue.CurrentResourceStock" ||
            t.P("CurrentResearchStock").D()!=t.P("ResearchStockExact").D() ||
            !SameScience(s.Science,order.Rows,t,seat,scale) ||
            !Price39(t,"ResearchNet",out var net) || !Price39(view.P("Economy"),"ResearchNet",out var econ) || net!=econ)return null;
        var actor=sample.List("Seats").Single(a=>a.I("Seat")==seat);
        if(!actor.Equals(raw) || ReadResearchBook(view,actor.P("Simulation"),turn,seat,frame,scale).State!="Match" ||
            order.Rows.Where((r,i)=>r.I("EraIndex")!=s.Native[i].Era ||
                !Price39(r,"Cost",out _) || !Price39(r,"InvestedScience",out _)).Any())return null;

        // The entire sequence must be a pure permutation or a single stale amount.
        int at=Array.FindIndex(s.Projected,a=>a.Key==s.Native[pos].Key);
        if(at<0)return null;
        bool shift=at!=pos;
        if(ProjectionShape(s.Projected,s.Native)!=(shift?"OrderOnly":"InvestedOnly") ||
            !shift && s.Native.Where((a,i)=>i!=pos && a!=s.Projected[i]).Any())return null;

        // Walk adjacent recorded samples only, retaining every revision. A changed
        // simulation, an intermediate third value, a clock overlap or a missing
        // source blocks the explanation. Do not claim anything about unseen frames.
        var timeline=revisions.Where(x=>x.Key.turn==turn).OrderBy(x=>x.Key.frame).SelectMany(x=>x.Value).ToArray();
        int k=Array.FindIndex(timeline,r=>r.I("Frame")==frame && r.I("Revision")==s.R);
        if(k<1 || !timeline[k].Equals(sample))return null;
        static bool Next(ScienceRead a,ScienceRead b)=>a.End<b.Start &&
            (a.F==b.F ? b.R==a.R+1 : b.F>a.F && b.R==0);
        bool Unchanged(ScienceRead x)=>x.Science.GetRawText()==s.Science.GetRawText() && x.Book.GetRawText()==s.Book.GetRawText();
        int i=k;var first=s;ScienceRead? prior=null;
        while(i>0){
            if(ScienceSlice(timeline[i-1],sample,seat) is not {} prev || !Next(prev,first))return null;
            if(!Unchanged(prev)){prior=prev;break;}
            if(!prev.Projected.SequenceEqual(s.Projected))return null;
            first=prev;i--;
        }
        if(prior==null || prior.Updated>=s.Updated || s.Updated<prior.F+1 || !prior.Native.SequenceEqual(prior.Projected))return null;
        int idx=s.Science.List("Rows").ElementAt(pos).I("Index");
        if(shift){
            if(!prior.Native.SequenceEqual(s.Projected) || prior.Stock!=s.Stock ||
                prior.Book.GetRawText()!=s.Book.GetRawText())return null;
        }else{
            var old=prior.Book.List("Rows").SingleOrDefault(x=>x.I("Index")==idx);
            if(s.Native.Length!=1 || prior.Native.Length!=0 || s.Stock!=0 || prior.Stock<=0 ||
                s.CatalogStamp!=s.Updated || prior.CatalogStamp>=s.CatalogStamp || s.Native[pos].Cost<=prior.Stock ||
                prior.Stock!=s.Native[pos].Invested || s.Projected[pos].Invested!=0 || old.B("Queued") ||
                old.S("Definition")!=s.Native[pos].Key || old.I("EraIndex")!=s.Native[pos].Era ||
                old.I("Cost")!=s.Native[pos].Cost || old.I("Invested")!=0 || old.S("State") is "" or "Completed")return null;
        }
        var last=s;
        for(int j=k+1;j<timeline.Length;j++){
            if(ScienceSlice(timeline[j],sample,seat) is not {} later || !Next(last,later) ||
                later.Start<=captured || !Unchanged(later))return null;
            if(later.Projected.SequenceEqual(s.Native)){
                var projected=timeline[j].List("Seats").Single(x=>x.I("Seat")==seat).P("Research");
                return new(shift?"PreviousOrderThenAligned":"StockToItemThenAligned",scale,pos,at,idx,
                    s.Projected[pos].Invested,s.Projected[at].Invested,s.Native[pos].Invested,prior.Stock,s.Stock,
                    prior.F,prior.R,first.F,first.R,s.Updated,s.CatalogStamp,later.F,later.R,j-i,j-k,
                    (later.Start-captured).Ticks,Digest(first.Science.GetRawText()),Digest(projected.GetRawText()));
            }
            if(!later.Projected.SequenceEqual(s.Projected))return null;
            last=later;
        }
        return null;
    }
}
