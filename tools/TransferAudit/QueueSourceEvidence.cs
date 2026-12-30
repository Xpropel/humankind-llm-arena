using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // One record per original non-match. Never collapse cost into investment or
    // transfer the later reading into an earlier observation. No scoring path.
    sealed record QueueSourceRow(int CheckNumber,string Stage,string Field,string Original,string Source,
        decimal? NumericExpected,decimal? NumericSeen,object? Values);
    sealed record QueueSourcePage(ProjectViewKey Origin,int ProjectionDifferences,int SimulationDifferences,
        int Missing,int Excluded,QueueSourceRow[] Rows){public object? Science {get;init;}}
    readonly List<QueueSourcePage> queueSourcePages=[];
    int unscopedQueueRows;
    readonly Dictionary<(int Turn,int Seat,long Observation),string> queueSourceKeys=[];
    readonly HashSet<(int Turn,int Seat,long Observation)> ambiguousQueueKeys=[];

    // A negative reading, absent property or maximum sentinel is never zero.
    static decimal? UsableAmount(J x,int unit,bool raw)
    {
        if(x.ValueKind!=JsonValueKind.Number)return null;
        decimal? n=raw?NativeDecimal(x,unit):x.D();
        return n is >=0 && n<=(int.MaxValue-1m)/unit && decimal.Truncate(n.Value*unit)==n.Value*unit?n:null;
    }

    static bool QueueProjectMembers(J view,J sim,J parent,string definition,ProjectViewKey k,out int members)
    {
        var linked=parent.List("ParticipatingSettlementGuids").ToArray();members=linked.Length;
        var wanted=linked.Select(x=>x.Value()).ToHashSet(StringComparer.Ordinal);
        if(members<1 || members>256 || linked.Any(x=>x.ValueKind!=JsonValueKind.Number || !PositiveId(x.Value())) ||
           wanted.Count!=members)return false;
        var cities=view.List("Settlements").ToArray();var physical=sim.List("Settlements").ToArray();
        var ids=cities.Select(x=>x.P("SettlementGuid").Value()).ToArray();
        if(!UniquePositive(ids) || !ids.Order().SequenceEqual(physical.Select(x=>x.P("Id").Value()).Order()) ||
           !wanted.IsSubsetOf(ids))return false;
        foreach(string id in ids){
            var own=cities.Single(x=>x.P("SettlementGuid").Value()==id);
            var live=physical.Single(x=>x.P("Id").Value()==id);
            var shown=own.List("ConstructionQueue").Where(x=>x.S("DefinitionName").Equals(definition,StringComparison.OrdinalIgnoreCase)).ToArray();
            var items=live.P("Construction").List("Items").ToArray();
            var direct=items.Where(x=>x.S("Definition").Equals(definition,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(!wanted.Contains(id)){
                if(shown.Length!=0 || direct.Length!=0)return false;
                continue;
            }
            if(!HasRows(own,"ConstructionQueue") || !HasRows(live.P("Construction"),"Items") ||
               own.S("Status")!="City" || live.S("Status")!="City" || shown is not [var row] || direct is not [var local] ||
               row.S("Category")!="EmpireWideConstructionParticipation" || row.S("DefinitionName")!=definition ||
               local.S("Definition")!=definition || local.P("Shared").ValueKind!=JsonValueKind.True ||
               OrderedState(view,k.Turn,k.Seat,id) is not {} q || live.At("Construction.Count").D()!=q.Rows.Length ||
               items.Length!=q.Rows.Length ||
               q.Rows.Where((r,i)=>r.P("ConstructionId").Value()!=items[i].P("Id").Value() ||
                 r.S("DefinitionName")!=items[i].S("Definition") ||
                 !ExactQueueSite(items[i],r,view.At("Meta.WorldWidth").GetInt32(),view.At("Meta.WorldHeight").GetInt32())).Any())return false;
        }
        return true;
    }

    static (string,object?) CitySource(J view,J raw,ProjectViewKey k,string id,int slot,int scale,string metric)
    {
        var sim=raw.P("Simulation");var meta=view.P("Meta");
        if(OrderedState(view,k.Turn,k.Seat,id) is not {} order || !PositiveId(id) || slot<0 || slot>=order.Rows.Length ||
           view.List("Settlements").Where(t=>t.P("SettlementGuid").Value()==id).Take(2).ToArray() is not [var city] ||
           raw.List("OwnSites").Where(t=>t.P("Id").Value()==id).Take(2).ToArray() is not [var ai] ||
           sim.List("Settlements").Where(t=>t.P("Id").Value()==id).Take(2).ToArray() is not [var town] ||
           city.S("Status")!="City" || town.S("Status")!="City" || ai.S("Status")!="City")
            return ("NoCityIdentity",null);
        var queue=town.P("Construction");var native=queue.List("Items").ToArray();
        var mapped=ai.List("Constructions").ToArray();var rows=order.Rows;
        int width=meta.I("WorldWidth"),height=meta.I("WorldHeight"),stamp=queue.I("Updated");
        if(stamp<0 || stamp>k.SimulationFrame || native.Length!=rows.Length || mapped.Length!=rows.Length ||
           queue.I("Count")!=rows.Length || !BoundQueueItems(mapped,rows,false).All(x=>x) ||
           !UniquePositive(native.Select(r=>r.P("Id").Value())) || ai.I("TileIndex")!=city.I("TileIndex") ||
           !ExactSite(ai,city,width,height) || !ExactSite(town,city,width,height))return ("IdentityOrClockUnbound",null);
        const string shared="EmpireWideConstructionParticipation";
        for(int i=0;i<native.Length;i++){
            var row=rows[i];var item=native[i];
            if(row.P("ConstructionId").ValueKind!=JsonValueKind.Number || !UniqueKeys(row) ||
               string.IsNullOrWhiteSpace(row.S("Category")) || item.P("Id").ValueKind!=JsonValueKind.Number || item.P("Id").Value()!=row.P("ConstructionId").Value() ||
               item.S("Definition")!=row.S("DefinitionName") || !ExactQueueSite(item,row,width,height) ||
               item.P("Shared").ValueKind!=(row.S("Category")==shared?JsonValueKind.True:JsonValueKind.False))
                return ("IdentityOrClockUnbound",null);
        }
        var shown=rows[slot];var screen=shown.P("Presentation");
        bool pooled=shown.S("Category")==shared;
        if(metric=="Pool")return pooled?("ProjectCostSeparate",null):("UnboundPool",null);
        if(metric is not ("Cost" or "Invested"))return ("OtherCityField",null);
        var target=shown.P(metric=="Cost"?"ProductionCostExact":"InvestedProductionExact");
        decimal? displayed=UsableAmount(target,scale,false),projected=UsableAmount(mapped[slot].P(metric),scale,true),
            local=UsableAmount(native[slot].P(metric),scale,true),ui=UsableAmount(screen.P("Production"+metric+"Exact"),scale,false);
        var shapes=LocalSources(mapped[slot],native[slot],shown,metric);
        int f=screen.I("ConstructionQueueFrame");
        int? uiStamp=f>=0 && f<=k.SimulationFrame?f:null;
        string relation=uiStamp==null?"NoUiStamp":uiStamp!=stamp?"DifferentQueueStamp":ui==null?"NoUiAmount":
            local==null?"NoLocalAmount":ui!=local?"LocalUiDiffers":"LocalUiAgrees";
        var own=new{ConstructionId=shown.P("ConstructionId").Value(),QueueUpdated=stamp,UiUpdated=uiStamp,
            AiCity=projected,SimulationCity=local,CityUi=ui,PlayerQueue=displayed,UiReading=relation,Shapes=shapes};
        if(!pooled){
            string result=displayed==null || local==null?"CityAmountUnavailable":displayed!=local?"CityQueueDiffersFromSimulation":
                !Price39(shown,metric=="Cost"?"ProductionCost":"InvestedProduction",out _)?"CityDisplayMirrorUnbound":
                slot==0 && metric=="Invested" && city.P("CurrentProductionInvested").D()!=displayed?"CityHeadUnbound":
                uiStamp==stamp && ui!=null && ui!=local?"CityUiConflict":projected==null?"NoCityProjection":
                projected!=local?"CityProjectionDiffers":"CityAmountsAgree";
            return (result,own);
        }

        var amount=PooledAmount(raw,view,k.Seat,k.Frame,scale,id,slot,metric,"AsOf");
        if(!amount.Compared || displayed==null || !MemoryName(amount.Parent) || amount.Parent==shown.S("DefinitionName"))return ("UnboundProject",own);
        var sibling=PooledAmount(raw,view,k.Seat,k.Frame,scale,id,slot,metric=="Cost"?"Invested":"Cost","AsOf");
        bool Alias(string s)=>s.Equals(shown.S("DefinitionName"),StringComparison.OrdinalIgnoreCase) ||
            s.Equals(amount.Parent,StringComparison.OrdinalIgnoreCase);
        if(amount.Parent!=sibling.Parent || !sibling.Compared || !UniqueKeys(shown) ||
           view.P("WondersAndProjects").List("EmpireWideConstructions").Where(p=>p.I("EmpireIndex")==k.Seat &&
               (Alias(p.S("DefinitionName")) || Alias(p.S("ParticipationDefinitionName"))) &&
               p.S("Status") is "InConstruction" or "Freezed").Take(2).ToArray() is not [var p] ||
           p.P("VisibleSiteOnly").ValueKind!=JsonValueKind.False || p.P("ParticipantsObserved").ValueKind!=JsonValueKind.True ||
           p.P("IsAllocated").ValueKind!=JsonValueKind.True ||
           sim.List("Projects").Count(r=>Alias(r.At("Observed.Project").Value()) ||
               Alias(r.At("Observed.Participation").Value()))!=1)return ("UnboundProject",own);
        var direct=sim.List("Projects").Single(r=>r.At("Observed.Project").Value()==amount.Parent).P("Observed");
        decimal? parent=UsableAmount(direct.P(metric),scale,true),card=UsableAmount(p.P(metric+"Exact"),scale,false);
        if(shown.P("InvestedProductionExact").D() is not >=0 || shown.P("ProductionCostExact").D() is not >0 ||
           !Price39(shown,"InvestedProduction",out _) || !Price39(shown,"ProductionCost",out _))
            return ("UnboundProjectMirror",own);
        if(!QueueProjectMembers(view,sim,p,shown.S("DefinitionName"),k,out int contributors))return ("ProjectMembershipUnbound",own);
        int site=direct.I("Tile");
        string projectKey=Digest(amount.Parent+"|"+shown.S("DefinitionName")+"|"+site);
        var both=new{City=own,PlayerProject=card,SimulationProject=parent,ProjectTile=site,ProjectKey=projectKey,Contributors=contributors};
        string scope=parent==null || card==null?"ProjectAmountUnavailable":
            displayed!=parent || card!=parent || amount.Status!="ProjectTotalMatches"?"ProjectQueueDiffersFromSimulation":
            sibling.Status!="ProjectTotalMatches" || slot==0 &&
                city.P("CurrentProductionInvested").D()!=shown.P("InvestedProductionExact").D()?"RelatedProjectFieldDiffers":
            uiStamp!=stamp?"LocalUiClockUnbound":
            metric=="Cost" && shapes is {Projection:"MaxSentinel",City:"MaxSentinel",Presentation:"Null"}?
                "ProjectPricePresentLocalPriceUnavailable":local==null || projected==null || ui==null?"IncompleteLocalEvidence":
            local!=projected?"LocalProjectionMismatch":local!=ui?"LocalUiMismatch":
            local==parent?"BothLevelsSameAmount":"DistinctLevelsVerified";
        return (scope,both);
    }

    sealed record StudyItem(int Slot,int Index,int? AiSlotForSameTechnology,int Era,
        decimal? ProjectionInvested,decimal DepartmentInvested,decimal DisplayedInvested,
        decimal? ProjectionCost,decimal DepartmentCost,decimal DisplayedCost);
    // A position is not a technology. Report comparisons against the same
    // definition and era separately, never as a replacement for the check.
    sealed record ResearchIdentity(int DepartmentSlot,int? ProjectedSlot,bool SameSlot,
        bool? SameInvestment,bool? SameCost,int? DepartmentSlotOfProjectedItem);
    sealed record ResearchSeparation(string? QueueRelation,int UnmatchedProjection,int UnmatchedDepartment,
        int[] CrossItemCostDifferences,int[] CrossItemInvestmentDifferences,
        int[] SameItemCostDifferences,int[] SameItemInvestmentDifferences,ResearchIdentity[] Rows);

    static ResearchSeparation SeparateScience(ScienceRead pair)
    {
        var left=pair.Projected;var right=pair.Native;
        static Dictionary<(string,int),int> ByKey(ScienceCell[] rows)=>
            rows.Select((x,i)=>(x,i)).ToDictionary(p=>(p.x.Key,p.x.Era),p=>p.i);
        var ai=ByKey(left);var department=ByKey(right);
        static int? Locate(Dictionary<(string,int),int> index,ScienceCell x)=>
            index.TryGetValue((x.Key,x.Era),out int pos)?pos:null;
        // QueuePublication rejects duplicates. A missing peer stays null, including
        // zero-investment items that merely occupy the same queue position.
        var rows=right.Select((x,i)=>{
            int? j=Locate(ai,x);
            return new ResearchIdentity(i,j,j==i,j.HasValue?left[j.Value].Invested==x.Invested:null,
                j.HasValue?left[j.Value].Cost==x.Cost:null,i<left.Length?Locate(department,left[i]):null);
        }).ToArray();
        int[] Slots(Func<ResearchIdentity,bool> test)=>rows.Where(test).Select(x=>x.DepartmentSlot).ToArray();
        var peers=rows.Count(x=>x.ProjectedSlot.HasValue);
        return new(QueueRelation(pair),left.Length-peers,right.Length-peers,
            Slots(x=>x.DepartmentSlotOfProjectedItem.HasValue && !x.SameSlot &&
                left[x.DepartmentSlot].Cost!=right[x.DepartmentSlot].Cost),
            Slots(x=>x.DepartmentSlotOfProjectedItem.HasValue && !x.SameSlot &&
                left[x.DepartmentSlot].Invested!=right[x.DepartmentSlot].Invested),
            Slots(x=>x.SameCost==false),Slots(x=>x.SameInvestment==false),rows);
    }

    (string,object?) ResearchSource(J sample,J raw,J view,ProjectViewKey key,int scale)
    {
        var tech=view.P("Technology");var sim=raw.P("Simulation");
        int t=key.Turn,e=key.Seat,f=key.Frame;
        if(QueuePublication(sample,sample,e) is not {} pair || OrderedState(view,t,e,"") is not {} q ||
           !Price39(view.P("Economy"),"ResearchNet",out var rate) || !Price39(tech,"ResearchNet",out var net) ||
           tech.S("ResearchStockSource")!="Simulation.TechnologyQueue.CurrentResourceStock" || rate!=net ||
           q.Rows.Any(k=>!Price39(k,"InvestedScience",out _) || !Price39(k,"Cost",out _)))
            return ("NoDirectSciencePair",null);
        var review=ReadResearchBook(view,sim,t,e,f,scale);
        if(review.State!="Match")return (review.State=="Mismatch"?"CatalogConflict":"NoDirectCatalog",null);
        if(!SameScience(pair.Science,q.Rows,tech,e,scale) || q.Rows.Where((r,i)=>r.I("EraIndex")!=pair.Native[i].Era).Any())
            return ("QueueOrStockConflict",null);
        var entries=new List<StudyItem>();
        decimal Real(int n)=>n/(decimal)scale;
        for(int i=0;i<q.Rows.Length;i++){
            var row=q.Rows[i];var point=pair.Native[i];
            int ix=Array.FindIndex(pair.Projected,r=>r.Key==point.Key && r.Era==point.Era);
            entries.Add(new(i,pair.Science.P("Rows")[i].I("Index"),ix<0?null:ix,point.Era,
                ix<0?null:Real(pair.Projected[ix].Invested),Real(point.Invested),row.P("InvestedScienceExact").GetDecimal(),
                ix<0?null:Real(pair.Projected[ix].Cost),Real(point.Cost),row.P("CostExact").GetDecimal()));
        }
        var versions=revisions[(t,f)];int later=key.Revision+1;
        string context="NoLaterProof";int? verified=null;
        if(later<versions.Count && Stamp(view.P("Meta"),"CapturedAtUtc") is {} at &&
           QueuePublication(versions[later],sample,e) is {} second && second.R==later && second.F==f &&
           second.Start>at && second.Start>pair.End && SameData(pair.Science,second.Science) && SameData(pair.Book,second.Book)){
            verified=later;
            context=second.Native.SequenceEqual(second.Projected)?"MatchesAfterCapture":
                pair.Projected.SequenceEqual(second.Projected)?"StillDifferent":"ChangedAfterCapture";
        }
        string basis=ProjectionShape(pair.Projected,pair.Native)??"SameAsDepartment";
        return (basis,new{ProjectedCount=pair.Projected.Length,DepartmentCount=pair.Native.Length,DisplayedCount=q.Rows.Length,
            DepartmentStock=Real(pair.Stock),DisplayedStock=tech.P("ResearchStockExact").D(),pair.Updated,
            pair.CatalogStamp,Rows=entries,IdentityAlignment=SeparateScience(pair),LaterRevision=verified,LaterReading=context});
    }
    void NoteQueueSources(J sample,J owner,J view,string basis,string hash,bool first)
    {
        if(!observationProof.TryGetValue(hash,out var o) || !queueSampleRanges.TryGetValue(o,out var span) ||
           span.Start<0 || span.End<=span.Start || span.End>checks.Count)return;
        if(view.At("Meta.SeatObservationSequence").ValueKind==JsonValueKind.Number &&
           view.At("Meta.SeatObservationSequence").TryGetInt64(out long seq) && seq>0){
            var key=(o.Turn,o.Seat,seq);
            if(!queueSourceKeys.TryAdd(key,hash) && !queueSourceKeys[key].Same(hash))ambiguousQueueKeys.Add(key);
        }
        string suffix=first?"":"Repeat",source="NativeQueue"+suffix,simulation="SimulationConstruction"+suffix;
        var gaps=Enumerable.Range(span.Start,span.End-span.Start).Where(i=>checks[i].Status!="Match" &&
            (checks[i].Stage==source || checks[i].Stage==simulation)).ToArray();
        if(gaps.Length==0)return;
        int scale=sample.I("One");
        if(basis!="AsOf" || o.Clock!=basis || scale!=1000 || sample.I("Version")!=1 || sample.I("Process")<=0 ||
           string.IsNullOrWhiteSpace(sample.S("Token")) || !owner.B("IsAlive") || owner.At("Simulation.EconomicReadback").D()!=1 ||
           view.At("Meta.BridgeVersion").Value()!="0.6.20" || view.At("Meta.EmpireGuid").ValueKind!=JsonValueKind.Number ||
           !PositiveId(view.At("Meta.EmpireGuid").Value()) || !projectionByView.TryGetValue(hash,out var projected) || !projected.Equals(owner) ||
           ProjectViewSource(sample,owner,view,o.Turn,o.Seat,o.Frame,scale,basis,hash,first) is not {} k ||
           !directByView.TryGetValue(hash,out var proof) || proof.NativeSha256!=Digest(proof.Actual.GetRawText()) ||
           proof.Width<=0 || proof.Height<=0 || (long)proof.Width*proof.Height!=sample.I("Tiles") ||
           !UniqueKeys(owner.P("OwnSites")) || !UniqueKeys(owner.P("Research")) ||
           !UniqueKeys(view.P("WondersAndProjects")) || !UniqueKeys(view.P("Settlements")) || !UniqueKeys(view.P("Technology")) ||
           gaps.Any(i=>checks[i].Turn!=o.Turn || checks[i].Seat!=o.Seat || checks[i].Frame!=o.Frame || checks[i].Round!=0)){
            unscopedQueueRows+=gaps.Length;return;
        }
        var rows=new List<QueueSourceRow>();
        (string Status,object? Values)? research=null;
        foreach(int i in gaps){
            var r=checks[i];string key=r.Key;
            string state="OtherQueueField";object? values=null;
            if(r.Stage==source && key.StartsWith("Tech",StringComparison.Ordinal)){
                var group=research??=ResearchSource(sample,owner,view,k,scale);
                state=group.Status;
            }else{
                var parts=Regex.Match(key,r.Stage==source?@"\ASite([1-9][0-9]*)Q([0-9]+)\.(Invested|Cost)\z":
                    @"\A([1-9][0-9]*)\.([0-9]+)\.(Invested|Cost|Pool)\z",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
                if(parts.Success && int.TryParse(parts.Groups[2].Value,out int slot))
                    (state,values)=CitySource(view,owner,k,parts.Groups[1].Value,slot,scale,parts.Groups[3].Value);
            }
            rows.Add(new(i+1,r.Stage,key,r.Status,state,DecimalOf(r.Expected),DecimalOf(r.Seen),values));
        }
        var page=new QueueSourcePage(k,o.ProjectionDifferences,o.SimulationDifferences,o.Missing,o.Excluded,rows.ToArray())
            {Science=research?.Values};
        queueSourcePages.Add(page);RememberQueueCount(page,sample,owner,view);
    }

    object QueueSourceReport()
    {
        var grouped=queueSourcePages.ToLookup(x=>(x.Origin.Turn,x.Origin.Seat,x.Origin.Observation));
        var valid=queueSourcePages.Where(q=>!ambiguousQueueKeys.Contains((q.Origin.Turn,q.Origin.Seat,q.Origin.Observation)) &&
            grouped[(q.Origin.Turn,q.Origin.Seat,q.Origin.Observation)].Count()==1).ToArray();
        return new{DiagnosticOnly=true,ScoreCredit=0,
            Scope="Original nonmatches only. Queue stamps date the last change. City amounts and project totals are separate. Within a view count each ProjectKey once, never per contributing city. Science is keyed by technology and era. Later revisions never replace the selected view. No delivery or cause inferred.",
            UnboundClockRows=unscopedQueueRows+queueSourcePages.Except(valid).Sum(q=>q.Rows.Length),
            BoundClockRows=valid.Sum(q=>q.Rows.Length),Original=valid.SelectMany(q=>q.Rows).GroupBy(r=>r.Original)
                .ToDictionary(x=>x.Key,x=>x.Count()),Pages=valid};
    }
}
