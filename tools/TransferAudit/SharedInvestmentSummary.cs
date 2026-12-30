using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record SharedConflictCounts(int RawConflicts,int ExplainedSharedInvestments,
        int IncludedRepeatRows,int RemainingRawConflictsToReview)
    {
        public bool DiagnosticOnly=>true;
        public int ScoreCredit=>0;
        public string Scope=>"Raw check rows, including separately bound repeats. No project, payment or delivery count. Original conflicts and gates are unchanged.";
    }
    // Address exactly one existing raw check by its source-page number and view.
    // The project index binds actual city readings to the queue stamp. The source
    // page separately checks the complete contributor set and the price mirrors.
    SharedConflictCounts SharedInvestmentReview(int raw,Dictionary<int,QueueReviewEntry>? review=null)
    {
        if(raw==0 || queueSourcePages.Count==0 || review==null && projectViewCells.Count==0)return new(raw,0,0,raw);
        var pages=queueSourcePages.ToLookup(x=>(x.Origin.Turn,x.Origin.Seat,x.Origin.Observation));
        var byView=queueSourcePages.ToLookup(p=>p.Origin.ViewSha256,StringComparer.OrdinalIgnoreCase);
        var numbers=queueSourcePages.SelectMany(p=>p.Rows).ToLookup(x=>x.CheckNumber);
        var cells=projectViewCells.Where(c=>c.Slot==0).ToLookup(c=>c.View.ViewSha256,StringComparer.OrdinalIgnoreCase);
        var facts=discrepancies.ToLookup(x=>x.PlayerViewSha256,StringComparer.OrdinalIgnoreCase);
        int explained=0,repeats=0;
        foreach(var page in queueSourcePages){
            var k=page.Origin;string hash=k.ViewSha256;
            var key=(k.Turn,k.Seat,k.Observation);
            if((review==null || !page.Rows.Any(x=>x.Original=="Mismatch")) && !cells.Contains(hash) ||
               pages[key].Count()!=1 || byView[hash].Count()!=1 ||
               ambiguousQueueKeys.Contains(key) || !queueSourceKeys.TryGetValue(key,out string? bound) || !bound.Same(hash) ||
               !observationProof.TryGetValue(hash,out var obs) || obs.Clock!="AsOf" || !obs.SimulationAligned ||
               obs.Turn!=k.Turn || obs.Seat!=k.Seat || obs.Frame!=k.Frame ||
               !queueSampleRanges.TryGetValue(obs,out var span) || span.Start<0 || span.End>checks.Count || span.End<=span.Start ||
               !directByView.TryGetValue(hash,out var w) || w.Scale!=1000 || w.Turn!=k.Turn || w.Viewer!=k.Seat ||
               w.Frame!=k.Frame || w.NativeSha256!=k.SimulationSha256 || !PublishedAt(k.SimulationFrame,k.Frame) ||
               w.Actual.I("Frame")!=k.SimulationFrame || w.Actual.I("Seat")!=k.Seat ||
               w.Snapshot.S("Game")!=game || w.Snapshot.S("Load")!=load || w.Snapshot.I("One")!=w.Scale ||
               w.Snapshot.I("Revision")!=k.Revision || !revisions.TryGetValue((k.Turn,k.Frame),out var group) ||
               k.Revision<0 || k.Revision>=group.Count || !group[k.Revision].Equals(w.Snapshot) ||
               !projectionByView.TryGetValue(hash,out var owner) || !owner.P("Simulation").Equals(w.Actual))continue;
            string suffix=k.FirstComparedAtFrame?"":"Repeat",stage="NativeQueue"+suffix;
            var index=checks.Skip(span.Start).Take(span.End-span.Start).Where(c=>c.Stage==stage ||
                c.Stage=="SimulationProject"+suffix || c.Stage=="SimulationConstruction"+suffix ||
                review!=null && (c.Stage=="SimulationQueue"+suffix || c.Stage=="SimulationTechnology"+suffix)).ToLookup(c=>(c.Stage,c.Key));
            if(review!=null)ReviewQueuePage(review,page,span,numbers,facts[hash],index);
            bool Exact(string type,string field,string state,string expected,string seen,QueueSourceRow? link=null)
            {
                if(index[(type,field)].Take(2).ToArray() is not [var c] || c.Turn!=k.Turn || c.Seat!=k.Seat ||
                   c.Frame!=k.Frame || c.Round!=0 || c.Status!=state || c.Expected!=expected || c.Seen!=seen)return false;
                if(link==null)return true;
                int n=link.CheckNumber;
                return n>span.Start && n<=span.End && numbers[n].Count()==1 && ReferenceEquals(checks[n-1],c) &&
                    link.Original==state && link.NumericExpected==DecimalOf(expected) && link.NumericSeen==DecimalOf(seen);
            }
            foreach(var city in cells[hash].GroupBy(c=>c.City)){
                string id=city.Key,name="Site"+id+"Q0.",field=name+"Invested",slot=id+".0.";
                if(!PositiveId(id) || city.Count()!=2 || city.Any(c=>c.View!=k) ||
                   city.Where(c=>c.Field=="Invested").ToArray() is not [{Head:{} h} paid] ||
                   city.Where(c=>c.Field=="Cost").ToArray() is not [{Head:null} cost] ||
                   page.Rows.Where(r=>r.Stage==stage && r.Field==field).Take(2).ToArray() is not [var amount] ||
                   page.Rows.Where(r=>r.Stage==stage && r.Field==name+"Cost").Take(2).ToArray() is not [var price] ||
                   facts[hash].Where(d=>d.Stage==stage && d.Field==field).Take(2).ToArray() is not [var fact] ||
                   fact.Turn!=k.Turn || fact.Seat!=k.Seat || fact.Frame!=k.Frame || fact.Revision!=k.Revision ||
                   fact.Clock!="AsOf" || fact.Result!="ProjectTotalMatches" ||
                   fact.QueueReading is not {Basis:"DistinctLevelsVerified"} q ||
                   q.Invested!=paid.Reading.Sources || q.Cost!=cost.Reading.Sources ||
                   fact.Projection!=paid.Reading.Projection || fact.Shown!=paid.Reading.Shown ||
                   fact.Simulation!=paid.Reading.Simulation ||
                   !Exact(stage,field,"Mismatch",fact.Projection,fact.Shown,amount) ||
                   !Exact(stage,name+"Cost","NoSource","",cost.Reading.Shown,price) ||
                   !Exact(stage,name+"Id","Match",h.ConstructionId,h.ConstructionId) ||
                   !Exact("SimulationConstruction"+suffix,slot+"Pool","ProjectCostSeparate","shared","shared") ||
                   !Exact("SimulationProject"+suffix,slot+"Cost","Match","agree","agree") ||
                   !Exact("SimulationProject"+suffix,slot+"Invested","Match","agree","agree") ||
                   !SharedHeadAmounts(w,id,h,paid.Reading,cost.Reading,amount,price))continue;
                if(review!=null && review.TryGetValue(amount.CheckNumber,out var row))
                    review[amount.CheckNumber]=row with{Kind=QueueReviewKind.SharedHead};
                ++explained;if(!k.FirstComparedAtFrame)++repeats;
            }
        }
        return new(raw,explained,repeats,raw-explained);
    }
    static bool SharedHeadAmounts(SimulationWitness w,string city,StampedHead head,ProjectAmount paid,
        ProjectAmount cost,QueueSourceRow amount,QueueSourceRow price)
    {
        if(amount.Source!="DistinctLevelsVerified" || price.Source!="ProjectPricePresentLocalPriceUnavailable" ||
           AmountScope(paid)!="DistinctLevelsVerified" || AmountScope(cost)!="ProjectOnlyNoLocalReading" ||
           cost.Sources is not {Projection:"MaxSentinel",City:"MaxSentinel",Presentation:"Null"} ||
           !MemoryName(paid.Parent) || cost.Parent!=paid.Parent || !PositiveId(head.ConstructionId) ||
           head.QueueUpdated<0 || head.QueueUpdated>w.Actual.I("Frame") || head.LocalParticipation!=paid.Local ||
           head.CurrentProductionInvested!=paid.Shown || head.NativeProjectTotal!=paid.Simulation ||
           DecimalOf(paid.Local) is not decimal local || DecimalOf(paid.Shown) is not decimal total ||
           DecimalOf(cost.Shown) is not decimal quoted || local<0 || total<=local || total>quoted ||
           w.Actual.List("Settlements").Where(s=>s.P("Id").Value()==city).Take(2).ToArray() is not [var town] ||
           town.At("Construction.Updated").D()!=head.QueueUpdated ||
           town.P("Construction").List("Items").FirstOrDefault() is not {ValueKind:JsonValueKind.Object} item ||
           !item.B("Shared") || item.P("Id").Value()!=head.ConstructionId || !MemoryName(item.S("Definition")) ||
           item.P("Cost").D()!=int.MaxValue || NativeDecimal(item.P("Invested"),w.Scale)!=local ||
           w.Actual.List("Projects").Where(p=>p.At("Observed.Project").Value()==paid.Parent).Take(2).ToArray() is not [var pool])
            return false;
        var parent=pool.P("Observed");var members=pool.List("Contributors").Select(c=>c.Value()).ToArray();
        string part=item.S("Definition");int tile=parent.I("Tile");
        if(!parent.B("VerifiedSlot") || parent.I("Seat")!=w.Viewer || parent.S("Participation")!=part ||
           tile<0 || tile>=(long)w.Width*w.Height || !members.Contains(city) || !UniquePositive(members) ||
           NativeDecimal(parent.P("Invested"),w.Scale)!=total || NativeDecimal(parent.P("Cost"),w.Scale)!=quoted)
            return false;
        var ids=new HashSet<string>();
        foreach(string member in members){
            if(Identified(w.Actual,"Settlements",member).P("Construction").List("Items")
                .Where(x=>x.S("Definition")==part).Take(2).ToArray() is not [var link] ||
                !link.B("Shared") || !PositiveId(link.P("Id").Value()) || !ids.Add(link.P("Id").Value()))return false;
        }
        string projectKey=Digest(paid.Parent+"|"+part+"|"+tile);
        // Source values are existing in-memory, numeric companion fields. No archive is reopened.
        bool Pair(QueueSourceRow row,decimal? participant,decimal project)
        {
            if(row.Values==null)return false;
            J pair=JsonSerializer.SerializeToElement(row.Values),own=pair.P("City");
            bool Local(string key)=>participant.HasValue?own.P(key).D()==participant:own.P(key).ValueKind==JsonValueKind.Null;
            return pair.S("ProjectKey")==projectKey && pair.I("Contributors")==members.Length && pair.I("ProjectTile")==tile &&
                pair.P("PlayerProject").D()==project && pair.P("SimulationProject").D()==project &&
                own.S("ConstructionId")==head.ConstructionId && own.I("QueueUpdated")==head.QueueUpdated &&
                own.I("UiUpdated")==head.QueueUpdated && own.P("PlayerQueue").D()==project &&
                Local("AiCity") && Local("SimulationCity") && Local("CityUi");
        }
        return Pair(amount,local,total) && Pair(price,null,quoted);
    }
}
