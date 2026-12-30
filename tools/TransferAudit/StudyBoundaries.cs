using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The last recorded player view and the next opening are two different
    // observations. Neither certifies delivery nor a rate at turn resolution.
    sealed record StudyStamp(int Turn,int Seat,int Frame,long Observation,int Revision,int SimulationFrame,
        int QueueUpdated,int BookUpdated,int Items,decimal Stock,decimal Rate,string ViewSha256,string NativeSha256);
    sealed record StudyMoment(StudyStamp Stamp,DateTimeOffset Capture,DateTimeOffset Began,ulong Empire,bool Wrap);
    sealed record OwnStudyChange(int Index,int Era,decimal Earlier,decimal Later,decimal Cost);
    sealed record StudyBoundary(StudyStamp LastRecorded,StudyStamp NextOpening,OwnStudyChange FormerHead,
        OwnStudyChange NextHead);
    readonly Dictionary<string,StudyMoment> studyMoments=new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> repeatedStudyMoments=new(StringComparer.OrdinalIgnoreCase);

    void NoteStudyMoment(J sample,J own,J view,string basis,string hash)
    {
        var m=view.P("Meta");var tech=view.P("Technology");var sim=own.P("Simulation");
        var q=sim.P("Science");var book=sim.P("TechnologyBook");
        int t=sample.I("Turn"),f=sample.I("Frame"),e=own.I("Seat"),r=sample.I("Revision"),unit=sample.I("One");
        if(basis!="AsOf" || t<1 || e<0 || f<0 || r<0 || unit!=1000 || (string.IsNullOrWhiteSpace(hash) || !UpperDigest(hash.ToUpperInvariant())) ||
           sample.I("Process")<=0 || sample.I("Version")!=1 || sample.S("Token")=="" || TechnologyVersion(sample)!=1 ||
           m.I("EmpireIndex")!=e || m.I("Turn")!=t || m.I("SandboxFrame")!=f || m.S("BridgeVersion")!="0.6.20" ||
           m.S("GameId")=="" || m.S("GameId")!=sample.S("Game") || m.S("LoadId")=="" || m.S("LoadId")!=sample.S("Load") ||
           !own.B("IsAlive") || m.P("WorldSeed").Known() || m.P("WorldWrap").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
           m.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !m.P("EmpireGuid").TryGetUInt64(out ulong empire) || empire==0 ||
           m.P("SeatObservationSequence").ValueKind!=JsonValueKind.Number || !m.P("SeatObservationSequence").TryGetInt64(out long seq) || seq<1 ||
           !directByView.TryGetValue(hash,out var direct) || direct.Turn!=t || direct.Viewer!=e || direct.Frame!=f || direct.Scale!=unit ||
           !direct.Snapshot.Equals(sample) || !direct.Actual.Equals(sim) || direct.NativeSha256!=Digest(sim.GetRawText()) ||
           direct.Width<=0 || direct.Height<=0 || direct.Width!=m.I("WorldWidth") || direct.Height!=m.I("WorldHeight") ||
           (long)direct.Width*direct.Height!=sample.I("Tiles") ||
           sample.List("Seats").Where(x=>x.I("Seat")==e).Take(2).ToArray() is not [var actor] || !actor.Equals(own) ||
           Stamp(m,"CapturedAtUtc") is not {} at || Stamp(sample,"BeganUtc") is not {} start ||
           Stamp(sample,"Utc") is not {} end || start>end || end>at || !revisions.TryGetValue((t,f),out var versions) ||
           r>=versions.Count || !versions[r].Equals(sample) || RevisionFor(versions,at)!=r ||
           q.I("Updated")<0 || q.I("Updated")>sim.I("Frame") || !UniqueKeys(q) || !UniqueKeys(book) ||
           !UniqueKeys(tech) || view.At("Economy.FixedPointScale").D()!=unit ||
           !Price39(tech,"ResearchNet",out var rate) || !Price39(view.P("Economy"),"ResearchNet",out var other) || rate!=other ||
           !ResearchList(q,unit,out var rows) || ReadResearchBook(view,sim,t,e,f,unit).State!="Match" ||
           OrderedState(view,t,e,"") is not {} ordered || !SameScience(q,ordered.Rows,tech,e,unit) ||
           PlayerScience(view,t,e,out var nodes,out var stock)==null ||
           ordered.Rows.Where((row,i)=>row.I("EraIndex")!=rows[i].I("EraIndex")).Any() ||
           nodes.Any(x=>!Price39(x,"ResearchCost",out var cost) || cost!=x.P("CostExact").D()))return;
        var stamp=new StudyStamp(t,e,f,seq,r,sim.I("Frame"),q.I("Updated"),book.I("Updated"),rows.Length,
            stock,rate,hash,direct.NativeSha256);
        if(!studyMoments.TryAdd(hash,new(stamp,at,start,empire,m.B("WorldWrap"))))repeatedStudyMoments.Add(hash);
    }

    StudyBoundary? AcrossStudyOpening(StudyMoment before,StudyMoment after)
    {
        var a=before.Stamp;var b=after.Stamp;
        if(a.Seat!=b.Seat || a.Turn+1!=b.Turn || a.Frame>=b.Frame || a.SimulationFrame>=b.SimulationFrame ||
           a.Observation>=b.Observation || before.Capture>=after.Began || before.Empire!=after.Empire ||
           before.Wrap!=after.Wrap || a.Items!=b.Items+1 || b.Items==0 || a.QueueUpdated>=b.QueueUpdated ||
           a.BookUpdated>=b.BookUpdated || repeatedStudyMoments.Contains(a.ViewSha256) || repeatedStudyMoments.Contains(b.ViewSha256) ||
           !directByView.TryGetValue(a.ViewSha256,out var x) || !directByView.TryGetValue(b.ViewSha256,out var y) ||
           x.Width!=y.Width || x.Height!=y.Height || x.Scale!=y.Scale ||
           new[]{"Game","Load","Token","Process"}.Any(k=>!SameData(x.Snapshot.P(k),y.Snapshot.P(k))))return null;
        var earlier=x.Actual.At("Science.Rows").EnumerateArray().ToArray();
        var later=y.Actual.At("Science.Rows").EnumerateArray().ToArray();
        var old=x.Actual.At("TechnologyBook.Rows").EnumerateArray().ToDictionary(n=>n.I("Index"));
        var current=y.Actual.At("TechnologyBook.Rows").EnumerateArray().ToDictionary(n=>n.I("Index"));
        int completed=earlier[0].I("Index");
        bool SameItem(J p,J q)=>p.I("Index")==q.I("Index") && p.S("Definition")==q.S("Definition") &&
            p.I("EraIndex")==q.I("EraIndex");
        if(old.Count!=current.Count || old.Any(pair=>!current.TryGetValue(pair.Key,out var other) ||
           !SameItem(pair.Value,other) || (other.S("State")=="Completed")!=(pair.Key==completed || pair.Value.S("State")=="Completed")) ||
           earlier.Where((r,i)=>!old.TryGetValue(r.I("Index"),out var item) || !SameItem(r,item) ||
                i>0 && (!SameItem(r,later[i-1]) || r.I("Cost")!=later[i-1].I("Cost") ||
                i>1 && r.I("Invested")!=later[i-1].I("Invested"))).Any() ||
           !current.TryGetValue(completed,out var done) || !SameItem(earlier[0],done) || done.B("Queued") ||
           done.S("State")!="Completed" || done.I("Cost")!=earlier[0].I("Cost") || done.I("Invested")!=done.I("Cost") ||
           later[0].I("Invested")<earlier[1].I("Invested"))return null;
        OwnStudyChange Difference(J p,J q)=>new(p.I("Index"),p.I("EraIndex"),p.I("Invested")/(decimal)x.Scale,
            q.I("Invested")/(decimal)x.Scale,p.I("Cost")/(decimal)x.Scale);
        return new(a,b,Difference(earlier[0],done),Difference(earlier[1],later[0]));
    }

    object StudyBoundaries()
    {
        var rows=new List<StudyBoundary>();int pairs=0;
        var bySeat=sampledViews.ToLookup(x=>(x.turn,x.seat));
        foreach(var ((t,e),seal) in signOpeningHashes.OrderBy(k=>k.Key.Item1).ThenBy(k=>k.Key.Item2)){
            var own=bySeat[(t-1,e)].ToArray();
            if(own.Length==0)continue;
            pairs++;
            if(!studyMoments.TryGetValue(seal,out var opening) || ambiguousQueueKeys.Contains((t,e,opening.Stamp.Observation)) ||
               opening.Stamp.Turn!=t || opening.Stamp.Seat!=e ||
               !openings.TryGetValue((t,e),out int frame) || frame!=opening.Stamp.Frame ||
               !sampledViews.Contains((t,e,frame,seal)))continue;
            int last=own.Max(x=>x.frame);
            var final=own.Where(x=>x.frame==last).Select(x=>studyMoments.GetValueOrDefault(x.digest)).ToArray();
            if(final.Any(x=>x==null || ambiguousQueueKeys.Contains((t-1,e,x.Stamp.Observation)) || x.Stamp.Turn!=t-1 || x.Stamp.Seat!=e || x.Stamp.Frame!=last))continue;
            var ordered=final.Select(x=>x!).OrderBy(x=>x.Stamp.Observation).ToArray();
            if(ordered.Zip(ordered.Skip(1)).Any(x=>x.First.Stamp.Observation>=x.Second.Stamp.Observation ||
               x.First.Capture>=x.Second.Capture || x.First.Stamp.Revision>x.Second.Stamp.Revision))continue;
            if(AcrossStudyOpening(ordered[^1],opening) is {} facts)rows.Add(facts);
        }
        return new{DiagnosticOnly=true,ScoreCredit=0,ObservedBoundaries=pairs,
            Scope="Last recorded player view to the sealed next opening. One formerly queued head is now complete. Investments are paired by technology, never across different heads. No rate, cause or delivery is inferred.",
            Rows=rows};
    }
}
