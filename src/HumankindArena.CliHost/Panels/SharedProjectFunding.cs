using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// Tie a contribution to one currently allocated project. Production in a
// paused city or a queue tail is not a recurring contribution. Preserve an
// authoritative project rate even if the per-city breakdown is incomplete.
internal sealed record SharedProjectFunding(decimal? Rate,int Count,string Tag,bool Frozen,bool Native)
{
    internal static bool HasMembership(EmpireCompleteHumanView v,EmpireWideConstructionDto p)=>
        // Older archives have no observed queue lengths or native row IDs.
        v.Settlements?.Any(c=>c?.ObservedConstructionQueueLength!=null)==true ||
        ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,19) &&
        (p.IsAllocated || p.ParticipantsObserved.HasValue || p.VisibleSiteOnly==true);

    internal static SharedProjectFunding Read(EmpireCompleteHumanView v,EmpireWideConstructionDto p)
    {
        EnginePanelInspector.ReadNativeSharedProjectTiming(p,out bool frozen,out int? nativeTime);
        var rate=ConstructionDuration.ObservedAmount(p.ProductionGainPerTurnExact,p.ProductionGainPerTurn);
        if(frozen)rate=null;
        SharedProjectFunding Unknown()=>new(rate,-1,", participating cities unverified",frozen,rate.HasValue);
        string token=p.ParticipationDefinitionName;
        if(v.Meta==null || v.Meta.EmpireIndex!=p.EmpireIndex || p.VisibleSiteOnly==true ||
            string.IsNullOrWhiteSpace(token) || !ReferenceEquals(p,EnginePanelInspector.FindOwnActiveSharedProject(v,token)))
            return new(null,-1,"",false,false);
        if(!p.IsAllocated || p.ParticipantsObserved!=true || p.ParticipatingSettlementGuids==null ||
            v.Settlements==null || v.Settlements.Any(c=>c==null))return Unknown();
        var names=p.ParticipatingSettlementGuids.ToHashSet();
        if(names.Contains(0UL) || names.Count!=p.ParticipatingSettlementGuids.Count)return Unknown();
        var active=new List<string>();var blocked=new List<string>();var behind=new List<string>();
        decimal sum=0;bool complete=true;
        foreach(var c in v.Settlements){
            bool included=names.Contains(c.SettlementGuid);
            var items=c.ConstructionQueue?.Where(q=>q?.DefinitionName==token).Take(2).ToArray();
            if(!included){
                if(items is {Length:>0})return Unknown();
                continue;
            }
            if(v.Settlements.Count(s=>s.SettlementGuid==c.SettlementGuid)!=1 || c.Status!="City" ||
                items is not [var row] || c.ConstructionQueue==null ||
                c.ObservedConstructionQueueLength!=c.ConstructionQueue.Count ||
                c.ConstructionQueue.Where((q,i)=>q==null || q.QueueIndex!=i || q.ConstructionId==0).Any() ||
                c.ConstructionQueue.Select(q=>q.ConstructionId).Distinct().Count()!=c.ConstructionQueue.Count)
                return Unknown();
            string cityName=MapIdentity.Name(c.Name,$"City_{c.SettlementGuid}");
            if(row.QueueIndex!=0){behind.Add(cityName);continue;}
            bool siege=c.CityFlags?.Split(',',StringSplitOptions.TrimEntries).Contains("Besieged",StringComparer.OrdinalIgnoreCase)==true;
            if(frozen || !c.IsAbleToProduce || siege || row.Presentation?.Frozen==true ||
                !string.IsNullOrWhiteSpace(row.FailureFlags) && !row.FailureFlags.Equals("None",StringComparison.OrdinalIgnoreCase)){
                blocked.Add(cityName);continue;
            }
            decimal? value=ConstructionQueueTiming.ExactCityRate(c);
            active.Add($"{cityName}({CityReadings.SignedRate(value)})");
            if(value is not >=0 || value.Value>decimal.MaxValue-sum)complete=false;
            else sum+=value.Value;
        }
        if(active.Count+blocked.Count+behind.Count!=names.Count)return Unknown();
        bool known=rate.HasValue;
        if(!known && complete && active.Count>0)rate=sum;
        if(active.Count==0 && rate>0)return Unknown();
        string members=active.Count>0?$", ActiveAt[0]=[{string.Join(", ",active)}]":", ActiveAt[0]=NONE";
        if(blocked.Count>0)members+=$", PausedAt[0]=[{string.Join(", ",blocked)}]";
        if(behind.Count>0)members+=$", PausedBehind[0]=[{string.Join(", ",behind)}]";
        if(frozen)members+=" (frozen)";
        else if(active.Count>0){
            members+=rate.HasValue?$", {(known?"project rate":"sum of active cities")}={CityReadings.SignedRate(rate)} Ind/t":
                ", combined rate unknown (missing city rate)";
            if(!nativeTime.HasValue && rate>0 && !p.RawProductionTimer.HasValue &&
                p.TimerState() is not ("NoFiniteEstimate" or "Frozen") && p.RemainingTurns!=int.MaxValue &&
                ConstructionDuration.EstimateExact(ConstructionDuration.ProjectCost(p),ConstructionDuration.ProjectInvestment(p),rate) is int eta && eta>0)
                members+=$" (~{eta}t pooled)";
        }
        return new(rate,active.Count,members,frozen,known);
    }
}
