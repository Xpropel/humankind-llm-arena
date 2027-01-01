using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Count existing mismatches only. A repeat has its own raw row and can
    // share the first view's native revision. No sample is selected here.
    enum QueueReviewKind { Unresolved, SharedHead, TechnologyPrefix, CountDisagreement }
    sealed record QueueReviewEntry(ProjectViewKey Origin,QueueReviewKind Kind)
    {
        public bool SharedNonHead {get;init;}
    }
    sealed record QueueTotals(int Rows,int RepeatRows,int BoundRows,int DistinctBoundViews,int DistinctSeatRevisions);
    sealed record QueueReview(QueueTotals All,QueueTotals SharedHeadAmounts,QueueTotals TechnologyProjectionPrefix,
        QueueTotals SameFrameCountDisagreement,QueueTotals Unresolved,QueueTotals SharedNonHeadWithinUnresolved)
    {
        public int OtherUnresolvedRows=>Unresolved.Rows-SharedNonHeadWithinUnresolved.Rows;
        public bool DiagnosticOnly=>true;
        public int ScoreCredit=>0;
        public string Scope=>"NativeQueue and NativeQueueRepeat mismatch rows only. Repeat rows are included. " +
            "Bound rows have a unique view and as-of seat revision. Their evidence may still be incomplete. " +
            "Views and seat revisions are distinct within each group, not additive. Unbound rows are unresolved. " +
            "SharedNonHeadWithinUnresolved is a subset of the original unresolved rows. It compares local and " +
            "project amounts at the same nonzero slot. It does not verify current production, progress or a pause. " +
            "A count disagreement compares the department and the player queue. No attribution, delivery or score.";
    }

    // The full player view is available only while building its source page.
    // Keep a small, reference-bound observation, never the view or a later revision.
    sealed record QueueCountReading(QueueSourceRow Row,int Projected,int Shown,int Department,int Catalog,string Sequence);
    readonly Dictionary<QueueSourcePage,QueueCountReading> queueCountReadings=new(ReferenceEqualityComparer.Instance);

    void RememberQueueCount(QueueSourcePage page,J sample,J owner,J view)
    {
        var k=page.Origin;
        if(page.Rows.Where(r=>r.Field=="Tech.Count" && r.Original=="Mismatch").Take(2).ToArray() is not [var link] ||
           QueuePublication(sample,sample,k.Seat) is not {} pair || pair.Projected.Length==0 ||
           !UniqueKeys(pair.Science) || !UniqueKeys(pair.Book))return;
        var tech=view.P("Technology");int scale=sample.I("One");
        if(!tech.B("QueueObserved") || tech.I("QueueViewerEmpireIndex")!=k.Seat ||
           tech.S("QueueSource")!="Simulation.TechnologyQueue" || !HasRows(tech,"Queue") || !HasRows(tech,"QueueConstraints") ||
           tech.S("ResearchStockSource")!="Simulation.TechnologyQueue.CurrentResourceStock" ||
           tech.P("ResearchStockExact").D()!=pair.Stock/(decimal)scale ||
           tech.P("CurrentResearchStock").ValueKind!=JsonValueKind.Number ||
           !tech.P("CurrentResearchStock").TryGetSingle(out var stock) || stock!=(float)(pair.Stock/(decimal)scale) ||
           !Price39(tech,"ResearchNet",out var rate) || !Price39(view.P("Economy"),"ResearchNet",out var income) ||
           rate!=income || NativeDecimal(pair.Science.P("Rate"),scale)!=rate)return;
        var rows=tech.List("Queue").ToArray();
        if(rows.Length==0 || rows.Length>pair.Native.Length || rows.Length==pair.Projected.Length)return;
        if(rows.Length==pair.Native.Length){
            // ResearchSource only populates Science after reading the full native
            // catalog, the ordered player queue and both independent amounts.
            if(page.Science==null || link.Source!="ProjectedPrefix" || QueueRelation(pair)!="ProjectedPrefix")return;
        }else{
            // A shorter explicitly observed player queue contradicts two equal
            // native readings and a complete matching catalog. Require every
            // visible position to equal the department prefix. No missing arrays,
            // unknown stock, queue links or ambiguous identities qualify.
            if(!pair.Projected.SequenceEqual(pair.Native) || tech.List("QueueConstraints").Any() ||
               ReadResearchBook(view,owner.P("Simulation"),k.Turn,k.Seat,k.Frame,scale).State!="Match")return;
            for(int i=0;i<rows.Length;i++){
                var a=rows[i];var b=pair.Native[i];
                if(a.I("QueueIndex")!=i || a.S("DefinitionName")!=b.Key || a.I("EraIndex")!=b.Era ||
                   !Price39(a,"Cost",out var price) || price!=b.Cost/(decimal)scale ||
                   !Price39(a,"InvestedScience",out var paid) || paid!=b.Invested/(decimal)scale)return;
            }
        }
        queueCountReadings[page]=new(link,pair.Projected.Length,rows.Length,pair.Native.Length,
            pair.Book.List("Rows").Count(),Digest(string.Join("\n",pair.Native.Select(x=>x.Key))));
    }

    // Called inside the original shared investment audit, after its unique
    // view, observation, digest, sample, seat and raw span checks.
    void ReviewQueuePage(Dictionary<int,QueueReviewEntry> review,QueueSourcePage page,(int Start,int End) span,
        ILookup<int,QueueSourceRow> numbers,IEnumerable<Discrepancy> facts,ILookup<(string Stage,string Key),Check> index)
    {
        var k=page.Origin;string suffix=k.FirstComparedAtFrame?"":"Repeat",stage="NativeQueue"+suffix;
        var rows=page.Rows.Where(x=>x.Stage==stage && x.Original=="Mismatch").ToArray();
        if(rows.Length==0)return;
        Check? Unique(string type,string field)=>
            index[(type,field)].Take(2).ToArray() is [var c] && c.Turn==k.Turn && c.Seat==k.Seat &&
            c.Frame==k.Frame && c.Round==0?c:null;
        foreach(var link in rows){
            int n=link.CheckNumber;
            if(n<=span.Start || n>span.End || numbers[n].Count()!=1 ||
               Unique(stage,link.Field) is not {Status:"Mismatch"} c || !ReferenceEquals(c,checks[n-1]) ||
               link.NumericExpected!=DecimalOf(c.Expected) || link.NumericSeen!=DecimalOf(c.Seen))continue;
            review[n]=new(k,QueueReviewKind.Unresolved);
            if(c.Key!="Tech.Count" || !queueCountReadings.TryGetValue(page,out var read) || !ReferenceEquals(read.Row,link) ||
               c.Expected!=Number(read.Projected) || c.Seen!=Number(read.Shown) ||
               facts.Where(x=>x.Stage==stage && x.Field==c.Key).Take(2).ToArray() is not [var d] ||
               d.Clock!="AsOf" || d.Turn!=k.Turn || d.Seat!=k.Seat || d.Frame!=k.Frame || d.Revision!=k.Revision ||
               d.Projection!=c.Expected || d.Shown!=c.Seen || d.Simulation!=Number(read.Department) ||
               Unique("SimulationTechnology"+suffix,"VisibleTechnologies") is not {Status:"Match"} book ||
               book.Expected!=Number(read.Catalog) || book.Seen!=book.Expected ||
               Unique("SimulationQueue"+suffix,"Count") is not {} direct ||
               direct.Expected!=d.Simulation || direct.Seen!=d.Shown)continue;
            if(read.Department==read.Shown && direct.Status=="Match" && d.Result=="SimulationAgreesWithPlayer" &&
               d.QueueReading?.Basis=="ProjectedPrefix" && d.SameScienceQueue is {State:"QueueAndCatalogMatch"} q &&
               q.Sequence==read.Sequence && q.ProjectionLength==read.Projected && q.SharedPrefix==read.Projected &&
               q.PlayerLength==read.Shown && q.NativeLength==read.Department && q.MatchedRows==read.Shown)
                review[n]=new(k,QueueReviewKind.TechnologyPrefix);
            else if(read.Department==read.Projected && read.Department>read.Shown && direct.Status=="Mismatch" &&
                    d.Result=="SimulationAgreesWithProjection")
                review[n]=new(k,QueueReviewKind.CountDisagreement);
        }
    }

    (SharedConflictCounts Shared,QueueReview Queue) QueueReviews(int raw)=>QueueReviews(raw,out _);

    (SharedConflictCounts Shared,QueueReview Queue) QueueReviews(int raw,out TechnologyOrderReport orderOnly)
    {
        var review=new Dictionary<int,QueueReviewEntry>();
        var shared=SharedInvestmentReview(raw,review);
        var items=new List<(bool Repeat,QueueReviewEntry? Reading)>();
        for(int i=0;i<checks.Count;i++){
            var c=checks[i];
            if(c.Status=="Mismatch" && c.Stage is ("NativeQueue" or "NativeQueueRepeat"))
                items.Add((c.Stage=="NativeQueueRepeat",review.GetValueOrDefault(i+1)));
        }
        QueueTotals Count(QueueReviewKind? kind=null,bool nonHead=false){
            var unit=items.Where(x=>(kind==null || (x.Reading?.Kind??QueueReviewKind.Unresolved)==kind) &&
                (!nonHead || x.Reading?.SharedNonHead==true)).ToArray();
            var keys=unit.Where(x=>x.Reading!=null).Select(x=>x.Reading!.Origin).ToArray();
            return new(unit.Length,unit.Count(x=>x.Repeat),keys.Length,
                keys.Select(x=>x.ViewSha256).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                keys.Select(x=>(x.Turn,x.Seat,x.Frame,x.Revision)).Distinct().Count());
        }
        var totals=new QueueReview(Count(),Count(QueueReviewKind.SharedHead),Count(QueueReviewKind.TechnologyPrefix),
            Count(QueueReviewKind.CountDisagreement),Count(QueueReviewKind.Unresolved),
            Count(QueueReviewKind.Unresolved,nonHead:true));
        orderOnly=TechnologyOrders(review,totals.Unresolved.Rows);
        return (shared,totals);
    }
}
