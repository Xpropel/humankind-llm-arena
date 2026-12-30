using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

// Only an exact Constructible grant can identify the research row for this
// building. A Resource grant can be unrelated to the building unlock.
internal static class ConstructionResearch
{
    public static string? Read(EmpireCompleteHumanView view,SettlementCompleteState city,string requested,string? listCity)
    {
        if(view?.Meta is not {EmpireIndex:>=0,Turn:>0,SandboxFrame:>=0} m ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            view.UnavailableSections is not {Count:0} || view.Settlements==null || city?.SettlementGuid is not >0 ||
            view.Settlements.Where(s=>s?.SettlementGuid==city.SettlementGuid).Take(2).ToArray() is not [var owned] ||
            !ReferenceEquals(city,owned) || city.Status!="City" || !city.IsAbleToProduce ||
            city.AvailableConstructions==null || city.AvailableConstructions.Any(x=>x==null ||
                string.Equals(x.DefinitionName,requested,StringComparison.OrdinalIgnoreCase)) ||
            !Key(requested) || view.Technology?.AllTechnologies is not {Count:>0} techs ||
            techs.Any(t=>t==null || t.NativeUnlocks==null || t.NativeUnlocks.Any(x=>x==null)) ||
            techs.SelectMany(t=>t.NativeUnlocks.Where(x=>x.UnlockType=="Constructible" &&
                string.Equals(x.UnlockElementName,requested,StringComparison.OrdinalIgnoreCase)).Select(x=>(t,x)))
                .Take(2).ToArray() is not [var grant] || grant.x.UnlockElementName!=requested ||
            !Key(grant.t.DefinitionName) ||
            techs.Count(t=>string.Equals(t.DefinitionName,grant.t.DefinitionName,StringComparison.OrdinalIgnoreCase))!=1)
            return null;
        var tech=grant.t;
        string state=tech.State switch{
            "Available" when !tech.IsEraLocked && !tech.IsPrerequisiteLocked=>"Available for research. Research is incomplete",
            "LockedByEra" when tech.IsEraLocked=>"Research is blocked by the era",
            "LockedByTechnology" when tech.IsPrerequisiteLocked=>"A research prerequisite is unmet",
            "Completed" when !tech.IsEraLocked && !tech.IsPrerequisiteLocked && tech.IsInQueue==false=>
                "Research is complete. The city menu still lacks this selection",
            _=>""};
        if(state=="")return null;
        string? title=tech.LocalizedName;
        string name=title is {Length:>0 and <=80} && title.All(c=>char.IsLetterOrDigit(c) || c is ' ' or '-' or '/' or '\'')
            ? " "+title:"";
        string source=$"Unlock tech={tech.DefinitionName} (State={tech.State})."+
            (name==""?"":$"{name} lists {requested}.");
        if(tech.State=="Completed" && listCity==city.SettlementGuid.ToString(CultureInfo.InvariantCulture) &&
            CanPointToPrerequisites(view,city,requested,tech.DefinitionName))
            return source+" Research and other cities' menus do not verify a site here. "+
                $"For prerequisites only, use view_panel(tab=\"cities\",targetId=\"{listCity}:prereqs:{requested}\")";
        string note=source+" "+state;
        var p=view.Technology;
        if(tech.State=="Available" && tech.IsInQueue==true && p.QueueObserved==true && p.QueueViewerEmpireIndex==m.EmpireIndex &&
            p.QueueSource=="Simulation.TechnologyQueue" && p.Queue is {Count:>0} q &&
            !q.Where((r,i)=>r==null || r.QueueIndex!=i || !Key(r.DefinitionName)).Any() &&
            q.Select(r=>r.DefinitionName).Distinct(StringComparer.OrdinalIgnoreCase).Count()==q.Count &&
            q.Where(r=>r.DefinitionName==tech.DefinitionName).Take(2).ToArray() is [var queued] &&
            tech.Gauge is {} gauge && gauge.Turn==m.Turn && gauge.ViewerEmpireIndex==m.EmpireIndex &&
            gauge.SandboxFrame==m.SandboxFrame && gauge.IndexInQueue==queued.QueueIndex &&
            gauge.TechnologyDefinitionName==tech.DefinitionName &&
            tech.CostExact is decimal cost && cost>0 && tech.Cost==(float)cost && tech.ResearchCostExact==cost &&
            tech.ResearchCost==(float)cost && queued.CostExact==cost && queued.Cost==(float)cost &&
            tech.InvestedScienceExact is decimal invested && invested>=0 && invested<cost &&
            queued.InvestedScienceExact==invested && queued.InvestedScience==(float)invested && tech.InvestedScience==(float)invested)
        {
            string N(decimal value)=>value.ToString("G29",CultureInfo.InvariantCulture);
            note+=$". Research queue [{queued.QueueIndex}] (position {queued.QueueIndex+1}), invested {N(invested)}/{N(cost)} Science";
        }
        return note+$". Recheck city {city.SettlementGuid} before placement";
    }

    // Only a suggestion. Never request a preview here or borrow another city's sites or permission.
    private static bool CanPointToPrerequisites(EmpireCompleteHumanView v,SettlementCompleteState city,string item,string tech)
    {
        var m=v.Meta;
        if(m.BridgeVersion!="0.6.20" || !m.IsAlive || m.EmpireGuid==0 || m.EmpireIndex>=m.NumberOfMajorEmpires ||
            m.SeatObservationSequence is not >0 || m.CapturedAtUtc==default ||
            !item.StartsWith("Extension_",StringComparison.Ordinal) ||
            city.ConstructionQueue==null || city.ObservedConstructionQueueLength!=city.ConstructionQueue.Count ||
            city.ConstructionQueue.Any(q=>q==null) || city.Districts?.Any(d=>d==null)!=false ||
            city.BuiltInfrastructures?.Any(b=>b==null || string.Equals(b.DefinitionName,item,StringComparison.OrdinalIgnoreCase))!=false ||
            v.Technology.QueueViewerEmpireIndex is int viewer && viewer!=m.EmpireIndex ||
            v.Technology.Queue?.Any(t=>t==null || string.Equals(t.DefinitionName,tech,StringComparison.OrdinalIgnoreCase))!=false)
            return false;

        bool elsewhere=false;
        foreach(var other in v.Settlements)
        {
            if(other==null)return false;
            if(ReferenceEquals(city,other) || other.AvailableConstructions==null)continue;
            var rows=other.AvailableConstructions.Where(r=>string.Equals(r?.DefinitionName,item,StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray();
            if(rows.Length==0)continue;
            if(other.Status!="City" || !other.IsAbleToProduce || !EmpirePreviewChecks.OwnsSettlement(v,other.SettlementGuid) ||
                rows is not [{Category:"ExtensionDistrict",Unicity:"OnePerTerritory",ProviderEmpireIndex:-1,
                    IsAvailable:true,IsPositionable:true,IsSharedParticipation:false,IsArtificialWonder:false,
                    IsEmpireWideConstruction:false,AllowsBoroughExtension:not null}] || rows[0].DefinitionName!=item)return false;
            elsewhere=true;
        }
        return elsewhere && EmpirePreviewChecks.CanQuery(v,new NativeEmpireQueryRequest {
            Kind=EmpirePreviewChecks.ConstructiblePrereqsKind,Viewer=m.EmpireIndex,GameId=m.GameId,LoadId=m.LoadId,
            Turn=m.Turn,SettlementGuid=city.SettlementGuid,DefinitionName=item});
    }

    private static bool Key(string? value)=>value is {Length:>0 and <=120} && char.IsAsciiLetter(value[0]) &&
        value.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_');
}
