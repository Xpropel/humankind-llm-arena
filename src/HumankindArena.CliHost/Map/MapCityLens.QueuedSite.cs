using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    // A queue flag is neither authorization for a second placement nor a yield preview.
    public static string? QueueSiteStatus(EmpireCompleteHumanView? view,QueuedConstructionDto row)
    {
        if (row.TargetTileIndex<0 || view==null ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))return null;
        return "QueueFlags="+(string.IsNullOrWhiteSpace(row.FailureFlags)?"?":row.FailureFlags);
    }

    // The ordinary construction card and the placement pin are different UI targets.
    // Require the selected city, exact cell, observed queue and original placement scope.
    // Never call a placement evaluator on a queued site merely to obtain a tooltip.
    public static string? QueuedSiteCard(EmpireCompleteHumanView v,string? cityInput,string? requested,int x,int y,
        CityPlacement? live)
    {
        var m=v.Meta;
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) || live?.Selected!=null ||
            string.IsNullOrWhiteSpace(requested) || m.EmpireIndex<0 || m.SandboxFrame<0 ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections?.Count!=0 || v.Map?.HexTilesIncluded!=true ||
            v.Map.ExploredHexTiles==null || v.Map.ExploredTerritories==null ||
            x<0 || y<0 || x>=m.WorldWidth || y>=m.WorldHeight || (long)y*m.WorldWidth+x>int.MaxValue)return null;
        var (city,_,ambiguous)=ResolveMapCity(v,cityInput);
        if (ambiguous || city is not {Status:"City",SettlementGuid:>0,ConstructionQueue:{Count:>0} queue} ||
            city.ObservedConstructionQueueLength!=queue.Count || QueueIdentity.For(v,city.SettlementGuid)==null ||
            queue.Where((q,i)=>q.QueueIndex!=i).Any())return null;
        var entry=CityPlacement.ResolveDefinition(city,requested.Trim(),out var duplicate);
        if (duplicate || (live!=null ? !live.Current(v,city,entry) : entry!=null))return null;
        string definition=live?.Build.DefinitionName??requested.Trim();
        int tile=y*m.WorldWidth+x;
        var sites=queue.Where(q=>q.TargetTileIndex==tile ||
            q.TargetTileIndex>=0 && q.TargetColumn==x && q.TargetRow==y).Take(2).ToArray();
        if (sites is not [var row] || row.TargetTileIndex!=tile || row.TargetColumn!=x || row.TargetRow!=y ||
            !FormationButtonChecks.Identifier(row.DefinitionName))return null;
        var cells=v.Map.ExploredHexTiles?.Where(h=>h!=null && (h.TileIndex==tile || h.Column==x && h.Row==y)).Take(2).ToArray();
        if (cells is not [var cell] || cell.TileIndex!=tile || cell.Column!=x || cell.Row!=y ||
            cell.VisibilityState is not ("LiveVisible" or "ExploredFogged" or "Detected") || cell.TerritoryIndex<0 ||
            v.Map.ExploredTerritories?.Where(t=>t?.TerritoryIndex==cell.TerritoryIndex).Take(2).ToArray() is not [var land] ||
            land.OwnerEmpireIndex!=m.EmpireIndex || land.SettlementGuid!=city.SettlementGuid ||
            city.MainTerritoryIndex!=cell.TerritoryIndex && city.AttachedTerritoryIndices?.Contains(cell.TerritoryIndex)!=true)return null;
        string tag=$"T{m.Turn} F{m.SandboxFrame} cityId={city.SettlementGuid} [{row.QueueIndex}] ({x},{y})";
        if (!string.Equals(definition,row.DefinitionName,StringComparison.OrdinalIgnoreCase))
            return live==null?null:$"{tag} has a different queued definition. No placement tooltip was confirmed for the requested item.";
        string heading=$"{tag} {row.DefinitionName} is already queued. No new placement tooltip was confirmed.";
        string summary=QueueSiteStatus(v,row)!;
        if (row.Presentation is {} ui)
        {
            summary+=$" UIFlags={(string.IsNullOrWhiteSpace(ui.FailureFlags)?"?":ui.FailureFlags)} Frozen={ui.Frozen} Started={ui.Started}";
            if(row.Category=="EmpireWideConstructionParticipation" &&
                (ui.ProductionCostExact is >=0m || ui.ProductionInvestedExact is >=0m))
                summary+=" (local participation UI)";
            if(ui.ProductionCostExact is decimal cost && cost>=0m)summary+=" ProductionCost="+cost.ToString("G29",CultureInfo.InvariantCulture);
            if(ui.ProductionInvestedExact is decimal stock && stock>=0m)summary+=" Invested="+stock.ToString("G29",CultureInfo.InvariantCulture);
            if(ui.ProductionTurns is int total && total>=0 && total<int.MaxValue)summary+=$" ProductionTurns={total}";
            if(ui.RemainingProductionTurns is int remaining && remaining>=0 && remaining<int.MaxValue)summary+=$" RemainingProductionTurns={remaining}";
        }
        return heading+"\nOwn queue observation · "+summary;
    }

    internal static string? ResolveMapCityEffectDescription(
        EmpireCompleteHumanView view,
        string? definitionName,
        int maxChars,
        AvailableConstructionDto? ac = null)
    {
        if (ac?.EffectLines is { Count: > 0 })
        {
            var native = ac.EffectLines
                .Select(OfficialEnglishLocalization.SanitizeLiveEffectLine)
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Select(l => l!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (native.Count > 0)
            {
                string joined = string.Join("; ", native);
                return joined.Length <= maxChars ? joined : joined[..(maxChars - 3)].TrimEnd() + "...";
            }
        }
        return ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20)
            ? OfficialEnglishLocalization.ResolveOfficialLocalizationText(definitionName, maxChars, includeWonderExotics: false)
            : OfficialEnglishLocalization.ResolveOfficialDescription(definitionName, maxChars);
    }

    internal static string FormatPlacementCatalogPreview(
        EmpireCompleteHumanView view,
        AvailableConstructionDto ac,
        List<QueuedConstructionDto> sameDefQueued)
    {
        string raw = CatalogQuote.Preview(view, ac);
        if (sameDefQueued.Count == 0)
            return raw;
        int minIdx = sameDefQueued.Min(q => q.QueueIndex);
        string prefix = $"New copy (0 Ind invested; excludes queued #{minIdx} remaining cost/buyout): ";
        if (raw.Length == 0)
            return "- " + prefix + "catalog cost/buyout below applies to a fresh copy.";
        return raw.StartsWith("- ", StringComparison.Ordinal)
            ? "- " + prefix + raw.Substring(2)
            : prefix + raw;
    }
}
