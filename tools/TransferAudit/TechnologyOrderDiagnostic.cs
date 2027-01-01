using static Source;

internal sealed partial class Trial
{
    // A selected revision can contain the same technologies in two different orders.
    // Keep each original check number, including the non-comparable equal numbers.
    sealed record TechnologyOrderObservation(int Turn,int Seat,int Frame,int Revision,int Observation,
        int Items,int EqualPrefix,int Moved,int EraDifferences,int CostDifferences,int InvestmentDifferences,
        int[] MismatchChecks,int[] DifferentQueueItemChecks,QueueLater? Later,string? SameViewReceiptChannel);

    sealed record TechnologyOrderReport(int OriginalUnresolvedRows,TechnologyOrderObservation[] Rows)
    {
        public bool DiagnosticOnly=>true;
        public int ScoreCredit=>0;
        public int HistoricalChanges=>0;
        public int TechnologyOrderOnlyWithinUnresolved=>Rows.Sum(x=>x.MismatchChecks.Length);
        public int Definitions=>Rows.Sum(x=>x.Moved);
        public int Eras=>Rows.Sum(x=>x.EraDifferences);
        public int Costs=>Rows.Sum(x=>x.CostDifferences);
        public int Investments=>Rows.Sum(x=>x.InvestmentDifferences);
        public int DifferentQueueItems=>Rows.Sum(x=>x.DifferentQueueItemChecks.Length);
        public string Scope=>"Primary NativeQueue observations only. The department, catalog and player agree. " +
            "The AI projection has the same definitions, eras, costs and investments in a different order. " +
            "Check numbers are one-based. DifferentQueueItem checks are separate from mismatches. " +
            "Later observations and existing receipt channels are context only. MoveHeadOnly covers the head. " +
            "No age, cause, delivery or score is inferred. Unresolved counts remain unchanged.";
    }

    TechnologyOrderReport TechnologyOrders(IReadOnlyDictionary<int,QueueReviewEntry> review,int unresolved)
    {
        if(unresolved==0 || !queueCrosschecks.Any(x=>x.Relation=="OrderOnly"))return new(unresolved,[]);
        var observations=queueCrosschecks.ToLookup(x=>x.View,StringComparer.OrdinalIgnoreCase);
        var facts=discrepancies.Where(x=>x.Stage=="NativeQueue" && x.Field.StartsWith("Tech",StringComparison.Ordinal))
            .ToLookup(x=>x.PlayerViewSha256,StringComparer.OrdinalIgnoreCase);
        var rows=new List<TechnologyOrderObservation>();
        foreach(var page in queueSourcePages){
            var k=page.Origin;
            if(!k.FirstComparedAtFrame || page.Science==null ||
               observations[k.ViewSha256].Take(2).ToArray() is not [{Relation:"OrderOnly"} note] ||
               note.Turn!=k.Turn || note.Seat!=k.Seat || note.Frame!=k.Frame || note.Revision!=k.Revision ||
               note.Observation!=k.Observation || note.Native!=k.SimulationSha256 || note.Moved<2 ||
               !observationProof.TryGetValue(k.ViewSha256,out var original) ||
               !queueSampleRanges.TryGetValue(original,out var span) || span.Start<0 || span.End>checks.Count ||
               span.Start>=span.End || !directByView.TryGetValue(k.ViewSha256,out var witness) ||
               !projectionByView.TryGetValue(k.ViewSha256,out var owner) ||
               !owner.P("Simulation").Equals(witness.Actual) || witness.Scale!=1000 ||
               witness.NativeSha256!=note.Native || !witness.Snapshot.List("Seats").Contains(owner) ||
               QueuePublication(witness.Snapshot,witness.Snapshot,k.Seat) is not {} pair ||
               pair.F!=k.Frame || pair.R!=k.Revision || pair.Updated!=note.Updated || pair.CatalogStamp!=note.BookUpdated ||
               pair.Native.Length!=note.DepartmentCount || pair.Projected.Length!=note.ProjectedCount ||
               pair.Native.Length!=pair.Projected.Length || QueueRelation(pair)!="OrderOnly")continue;
            var evidence=facts[k.ViewSha256].ToArray();
            if(evidence.Length!=note.Findings || evidence.Any(x=>x.Turn!=k.Turn || x.Seat!=k.Seat ||
               x.Frame!=k.Frame || x.Revision!=k.Revision || x.Clock!="AsOf" || x.QueueReading?.Basis!="OrderOnly"))continue;
            var row=CheckTechnologyOrder(page,note,pair,span,review,evidence);
            if(row!=null)rows.Add(row);
        }
        return new(unresolved,rows.ToArray());
    }

    TechnologyOrderObservation? CheckTechnologyOrder(QueueSourcePage page,QueueCrosscheck note,ScienceRead pair,
        (int Start,int End) span,IReadOnlyDictionary<int,QueueReviewEntry> review,Discrepancy[] evidence)
    {
        var k=page.Origin;
        var links=page.Rows.Where(x=>x.Stage=="NativeQueue" && x.Field.StartsWith("Tech",StringComparison.Ordinal)).ToArray();
        var slots=SeparateScience(pair);
        var left=pair.Projected;var right=pair.Native;
        if(slots.UnmatchedDepartment!=0 || slots.UnmatchedProjection!=0 ||
           slots.Rows.Any(x=>x.SameInvestment!=true || x.SameCost!=true) ||
           slots.Rows.Count(x=>!x.SameSlot)!=note.Moved || slots.Rows.TakeWhile(x=>x.SameSlot).Count()!=note.EqualPrefix ||
           links.Length!=4*note.Moved || links.Any(x=>x.Source!="OrderOnly") ||
           links.Any(x=>x.CheckNumber<=span.Start || x.CheckNumber>span.End))return null;

        var byKey=checks.Skip(span.Start).Take(span.End-span.Start)
            .Where(x=>x.Stage is "NativeQueue" or "SimulationQueue" or "SimulationTechnology")
            .ToLookup(x=>(x.Stage,x.Key));
        Check? Unique(string stage,string field)=>byKey[(stage,field)].Take(2).ToArray() is [var c] &&
            c.Turn==k.Turn && c.Seat==k.Seat && c.Frame==k.Frame && c.Round==0?c:null;
        bool Match(string stage,string key,string value)=>Unique(stage,key) is {Status:"Match"} c &&
            c.Expected==value && c.Seen==value;
        if(!Match("NativeQueue","Tech.Count",Number(right.Length)) ||
           !Match("SimulationTechnology","VisibleTechnologies",Number(pair.Book.List("Rows").Count())) ||
           !Match("SimulationQueue","Count",Number(right.Length)) || !Match("SimulationQueue","DistinctIndices","1") ||
           !Match("SimulationQueue","Stock",Number(pair.Stock/1000m)) ||
           !Match("SimulationQueue","Rate",Number(pair.Science.I("Rate")/1000m)))return null;

        var source=links.ToLookup(x=>x.Field);
        var facts=evidence.ToLookup(x=>x.Field);
        var differences=new List<int>();var excluded=new List<int>();
        for(int i=0;i<right.Length;i++){
            var a=left[i];var b=right[i];
            string key="TechQ"+i+".",native="Tech"+i+".";
            if(!Match("NativeQueue",key+"Index",Number(i)) || !Match("SimulationQueue",native+"Position",Number(i)) ||
               !Field("Definition",a.Key,b.Key) || !Field("Era",Number(a.Era),Number(b.Era)) ||
               !Field("Cost",Number(a.Cost/1000m),Number(b.Cost/1000m)) ||
               !Field("Invested",Number(a.Invested/1000m),Number(b.Invested/1000m)))return null;
            bool Field(string field,string expected,string shown)
            {
                if(!Match("SimulationQueue",native+field,shown))return false;
                string path=key+field;
                if(a.Key==b.Key)return Match("NativeQueue",path,shown);
                string status=expected==shown?"DifferentQueueItem":"Mismatch";
                if(Unique("NativeQueue",path) is not {} c || c.Status!=status || c.Expected!=expected || c.Seen!=shown ||
                   source[path].Take(2).ToArray() is not [var link] || link.Original!=status ||
                   !ReferenceEquals(checks[link.CheckNumber-1],c) || link.NumericExpected!=DecimalOf(expected) ||
                   link.NumericSeen!=DecimalOf(shown))return false;
                if(status=="DifferentQueueItem"){
                    excluded.Add(link.CheckNumber);
                    return !facts[path].Any();
                }
                // Only the original queue review may admit a bound unresolved row.
                if(!review.TryGetValue(link.CheckNumber,out var old) || old.Kind!=QueueReviewKind.Unresolved ||
                   !ReferenceEquals(old.Origin,k) || facts[path].Take(2).ToArray() is not [var d] ||
                   d.Projection!=a.Key || d.Shown!=b.Key || d.Simulation!=b.Key)return false;
                differences.Add(link.CheckNumber);
                if(field=="Definition")return d.Result=="SimulationAgreesWithPlayer";
                return d.Result=="DifferentTechnology" && d.SameTechnology is {Status:"IndependentMatch"} peer &&
                    peer.Technology==b.Key && peer.Measure==field && peer.Era==b.Era &&
                    peer.PlayerPosition==i && peer.SimulationPosition==i && peer.ProjectionPosition==slots.Rows[i].ProjectedSlot &&
                    peer.SimulationFrame==k.SimulationFrame && peer.FixedPointScale==1000 &&
                    peer.Player==peer.Independent && peer.Player==peer.ProjectedForSameTechnology && Number(peer.Player)==shown;
            }
        }
        if(differences.Count!=note.Findings)return null;
        string? channel=null;
        if(queueReadings.TryGetValue(note.View,out var kept) && kept is [var receipt] &&
           receipt.Issued>0 && receipt.Received>receipt.Issued && transitProviders.Contains(receipt.Issued) &&
           transitProviders.Contains(receipt.Received) && receipt.Paid==right[0].Invested/1000m &&
           receipt.Cost==right[0].Cost/1000m &&
           (receipt.Channel=="MoveHeadOnly" && receipt.Items==1 && receipt.Earlier is >=0 ||
            receipt.Channel is ("ReorderedQueue" or "FinalEnqueueQueue") && receipt.Items==right.Length &&
            receipt.Earlier==null))
            channel=receipt.Channel;
        return new(k.Turn,k.Seat,k.Frame,k.Revision,note.Observation,right.Length,note.EqualPrefix,note.Moved,
            left.Zip(right).Count(x=>x.First.Era!=x.Second.Era),slots.CrossItemCostDifferences.Length,
            slots.CrossItemInvestmentDifferences.Length,differences.ToArray(),excluded.ToArray(),note.Later,channel);
    }
}
