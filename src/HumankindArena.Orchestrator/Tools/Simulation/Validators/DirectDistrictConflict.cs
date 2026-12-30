using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Both direct district validators call ConstructibleHelper.IsValid. CheckTilePrerequisite
    // rejects IsInQueue before location tests. The only evidence used here is this city's
    // synchronized private queue. A missing match proves nothing about a different site.
    private static string? DirectDistrictConflict(EmpireCompleteHumanView v,SettlementCompleteState city,
        string name,string rawTile,string currency)
    {
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) || v.Meta.EmpireIndex<0 ||
            v.Meta.SandboxFrame<0 || v.UnavailableSections?.Count!=0 || !v.Map.HexTilesIncluded ||
            city.Status!="City" || city.ConstructionQueue is not {Count:>0} queue ||
            city.ObservedConstructionQueueLength!=queue.Count || QueueIdentity.For(v,city.SettlementGuid)==null ||
            !int.TryParse(rawTile,NumberStyles.None,CultureInfo.InvariantCulture,out var tile) ||
            !PurchaseSite(v,city.SettlementGuid,tile) || tile/v.Meta.WorldWidth>=v.Meta.WorldHeight ||
            city.AvailableConstructions.Where(a=>a.DefinitionName==name).Take(2).ToArray() is not [var item] ||
            item.ProviderEmpireIndex!= -1 || item.IsPositionable!=true ||
            // Only native DistrictDefinition rows have this nullable field. False also proves the type.
            !item.AllowsBoroughExtension.HasValue ||
            queue.Where(q=>q.TargetTileIndex==tile).Take(2).ToArray() is not [var queued] ||
            queued.TargetColumn!=tile%v.Meta.WorldWidth || queued.TargetRow!=tile/v.Meta.WorldWidth)
            return null;
        string match=queued.DefinitionName==name ? "Same item" : "Different item";
        string menu=CatalogFunding.Read(v,item,currency);
        if(menu.Length>0 && currency=="Population")menu+=" PopulationStock="+PurchaseNumber(CityReadings.Population(city));
        string rule=queued.DefinitionName==name
            ? "available=true cannot buy queued work."+
              (queued.QueueIndex>0 ? " This row is behind the head. Neither its name nor x,y can buy it." : "")
            : "available=true cannot place a district on a site queued for another item.";
        return $"ERROR [DuplicateQueuedHex] F{v.Meta.SandboxFrame} cityId={city.SettlementGuid} "+
            $"({queued.TargetColumn},{queued.TargetRow}) is occupied by queue [{queued.QueueIndex}]. {match}. "+
            "No order sent. Other calls are separate. "+rule+$" Check view_panel(tab=\"cities\",targetId=\"{city.SettlementGuid}:queue\")."+
            (menu.Length==0?"":" Catalog "+menu+". Affordability does not confirm site validity.");
    }
}
