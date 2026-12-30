using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    private static void AppendCityWideCatalogEntry(StringBuilder sb, EmpireCompleteHumanView view,
        SettlementCompleteState ownSettlement, AvailableConstructionDto ac)
    {
        string turns = ConstructionQueueTiming.CatalogTime(ac, ConstructionQueueTiming.ExactCityRate(ownSettlement));
        string? desc = ResolveMapCityEffectDescription(view, ac.DefinitionName, 220, ac);
        bool isInfraItem = ac.DefinitionName.StartsWith("Infrastructure_", StringComparison.OrdinalIgnoreCase);
        bool bridgeHasInfraGains = isInfraItem && ownSettlement.AvailableConstructions.Any(x => x.ImmediateCityGainLines != null && x.ImmediateCityGainLines.Count > 0);
        string gainPreviewTag = EnginePanelInspector.FormatImmediateCityGainsTag(ac.ImmediateCityGainLines, showNoGainWhenEmpty: ac.ImmediateCityGainsAvailable ?? bridgeHasInfraGains);
        sb.AppendLine($"### Non-Positionable City Construction Preview —{OfficialEnglishLocalization.FormatDefinitionLabel(ac.LocalizedName, ac.DefinitionName)}");
        sb.AppendLine($"- **Cost**: `{ConstructionQueueTiming.CatalogCost(ac)}` Ind (**`{turns}` turn(s)**, city rate `{ConstructionQueueTiming.RateText(ownSettlement)}` Ind/t) | **MoneyBuyout**: `{CatalogQuote.Money(ac)}` Money | **PopCost**: `{ConstructionQueueTiming.PopulationCost(ac)}`{gainPreviewTag}");
        string catalogPreview=CatalogQuote.Preview(view,ac);
        if(catalogPreview!="")sb.AppendLine(catalogPreview);
        sb.AppendLine($"- **Official Engine Effect**: {(string.IsNullOrWhiteSpace(desc) ? "City-wide permanent modifier / unit spawn (omit `x`,`y` when queueing in `city_queue`)." : desc)}");
        sb.AppendLine("- **Queueing Rule**: Non-positionable Infrastructures, Units, and Public Ceremonies apply city-wide without occupying a map hex —omit `x` and `y` in `city_queue`.");
    }

    // A non-spatial participation card has no private build timer of its own.
    // Keep the parent progress separate from currency eligibility and queue orders.
    private static void AppendSharedParticipation(StringBuilder sb,EmpireCompleteHumanView v,
        SettlementCompleteState city,AvailableConstructionDto item)
    {
        sb.AppendLine("### Shared project participation");
        string token=item.DefinitionName;
        var m=v.Meta;
        bool Key(string? name)=>name is {Length:>0 and <=180} && name.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_');
        bool Exact(decimal? n,float? shown)=>n is >=0m and <=((int.MaxValue-1m)/1000) &&
            decimal.Truncate(n.Value*1000)==n.Value*1000 && (shown==null || shown==(float)n);
        bool Same(string? s)=>string.Equals(token,s,StringComparison.OrdinalIgnoreCase);
        if(m is not {IsAlive:true,EmpireIndex:>=0,Turn:>0,SandboxFrame:>=0,SeatObservationSequence:>0,
              WorldSeed:null,EmpireGuid:>0} || m.EmpireIndex>=m.NumberOfMajorEmpires || m.CapturedAtUtc==default ||
           string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) || v.UnavailableSections is not {Count:0} ||
           v.Economy?.FixedPointScale!=1000 || city.Status!="City" || city.SettlementGuid==0 ||
           v.Settlements?.Count(x=>x?.SettlementGuid==city.SettlementGuid)!=1 ||
           item is not {IsAvailable:true,IsSharedParticipation:true,IsEmpireWideConstruction:false,
               IsPositionable:false,IsArtificialWonder:false,Category:"EmpireWideConstructionParticipation"} ||
           !Key(token) || item.ProviderEmpireIndex != -1 && item.ProviderEmpireIndex!=m.EmpireIndex ||
           city.AvailableConstructions?.Count(x=>Same(x?.DefinitionName))!=1 ||
           EnginePanelInspector.FindOwnActiveSharedProject(v,token) is not {IsAllocated:true,
               VisibleSiteOnly:false,ParticipantsObserved:true,ParticipatingSettlementGuids:{} members} p ||
           p.ParticipationDefinitionName!=token || !Key(p.DefinitionName) || Same(p.DefinitionName) ||
           v.WondersAndProjects.EmpireWideConstructions.Count(x=>x!=null && x.EmpireIndex==m.EmpireIndex &&
              x.IsAllocated &&
              (Same(x.ParticipationDefinitionName) || Same(x.DefinitionName) ||
               string.Equals(x.DefinitionName,p.DefinitionName,StringComparison.OrdinalIgnoreCase)))!=1 ||
           SharedProjectFunding.Read(v,p) is not {Count:>=0} funding ||
           !Exact(p.CostExact,p.Cost) || !Exact(p.InvestedExact,p.Invested) || !Exact(p.InvestedExact,p.InvestedResource) ||
           v.Settlements.Where(c=>members.Contains(c.SettlementGuid)).Any(c=>
               c.ConstructionQueue.Any(q=>Same(q.DefinitionName) && (q.DefinitionName!=token || q.Category!=item.Category ||
                   q.InvestedProductionExact!=p.InvestedExact || q.ProductionCostExact!=p.CostExact))))
        {
            sb.AppendLine("- Project link or progress unverified. Recheck this city's build catalog and the wonders panel.");
            return;
        }
        sb.AppendLine(FormattableString.Invariant($"- {p.DefinitionName} | Shared project total {p.InvestedExact:G29}/{p.CostExact:G29} Ind. Count once across cities. This city's cumulative contribution is unknown."));
        bool available=city.IsAbleToProduce && !OccupationReading.Captured(city) && p.Status=="InConstruction" &&
            p.IsFrozen==false && !funding.Frozen && item.FailureFlags=="None" && item.FullFailureFlags=="None" &&
            !members.Contains(city.SettlementGuid) && city.ConstructionQueue is {} queue &&
            city.ObservedConstructionQueueLength==queue.Count && queue.Select((q,i)=>q is {ConstructionId:>0} &&
               q.QueueIndex==i && !string.IsNullOrWhiteSpace(q.DefinitionName) && !Same(q.DefinitionName)).All(x=>x) &&
            queue.Select(q=>q.ConstructionId).Distinct().Count()==queue.Count;
        if(available)
            sb.AppendLine(FormattableString.Invariant($"- To queue participation use `city_queue(cityId=\"{city.SettlementGuid}\", op=\"shared\", item=\"{token}\")`. Omit x and y."));
        else sb.AppendLine(FormattableString.Invariant($"- Recheck `view_panel(tab=\"cities\", targetId=\"{city.SettlementGuid}:queue\")` before joining."));
        string quote=CatalogQuote.Preview(v,item);
        if(quote!="")sb.AppendLine(quote);
        if(ResolveMapCityEffectDescription(v,token,220,item) is {Length:>0} description)
            sb.AppendLine("- **Official Engine Effect**: "+description);
    }
}
