using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

internal static partial class LiveEmpirePreviewPanel
{
    // A reserved city filter must never become a successful read of the whole page.
    internal static bool IsCityRequest(string? tab,string? selector)
    {
        if(tab?.Trim().ToLowerInvariant() is not ("cities" or "settlements") || string.IsNullOrWhiteSpace(selector))
            return false;
        var parts=selector.Split(':',StringSplitOptions.TrimEntries);
        static bool Reserved(string name)=>name.ToLowerInvariant() is
            "outputs" or "district_fail" or "district_xy" or "prop" or "property_breakdown" or "fortification" or "prereqs" or
            "terraformation" or "district_props" or "merge_liberate";
        return Reserved(parts[0]) || parts.Length>=2 && Reserved(parts[1]);
    }

    // district_xy cannot ask the normal extension evaluator about an empire-wide site.
    // The scope check and the identity of this single selected tile must both hold.
    private static string? HolySiteHint(EmpireCompleteHumanView view,string selector)
    {
        if(!CityCoordinate(view,selector,out var q) || q==null || q.SettlementGuid is not ulong id ||
           q.TileIndices is not [var index] || view.Meta.WorldWidth<=0 ||
           view.Settlements.Where(s=>s?.SettlementGuid==id).Take(2).ToArray() is not [var city] ||
           city.AvailableConstructions?.Where(c=>c!=null && c.DefinitionName==q.DefinitionName)
               .Take(2).ToArray() is not [var item] ||
           !HumankindArena.CliHost.PlayerProjectCostPanel.HolySiteCard(item,view.Meta.EmpireIndex))return null;
        int x=index%view.Meta.WorldWidth,y=index/view.Meta.WorldWidth;
        if(SelectedWonderSite.Observe(view,city,item,x,y) is not {HolySite:true} stamp ||
           item.ValidPlacementTiles?.Where(t=>t!=null && (t.TileIndex==index || t.Column==x && t.Row==y))
               .Take(2).ToArray() is not [var tile] || tile.TileIndex!=index || tile.Column!=x || tile.Row!=y ||
           tile.TerritoryIndex!=stamp.Territory)return null;
        return FormattableString.Invariant($"This holy site uses the empire-wide placement preview. City catalog F{stamp.Input} lists ({x},{y}) as a candidate. District details and order acceptance are unconfirmed. Check map_city(cityId=\"{id}\",previewItem=\"{stamp.Item}\",x={x},y={y}).");
    }

    private static string CitySyntax(EmpireCompleteHumanView view,string selector)
    {
        var p=selector.Split(':',StringSplitOptions.TrimEntries);
        bool has=TryParsePositiveGuid(p[0],out ulong id) && EmpirePreviewChecks.OwnsSettlement(view,id);
        string city=has?id.ToString(CultureInfo.InvariantCulture):"<cityId>";
        string kind=p.Length>=2 && TryParsePositiveGuid(p[0],out _)?p[1]:p[0];
        string tip="Use the exact cityId from view_panel(tab=cities).";
        switch(kind.ToLowerInvariant())
        {
            case "district_xy": case "district_fail":
                return $"Use {city}:district_xy:<definition>:<x>,<y> for one coordinate or "+
                    $"{city}:district_fail:<definition>:<tileIndex>[,<tileIndex>...] for a list of game tile indices. "+
                    "A comma in district_fail separates indices. Only an observed site of the selected city can be queried.";
            case "outputs":
                var rows=has?view.Settlements.Single(s=>s.SettlementGuid==id).Workplaces:null;
                string bindings=rows==null?"":string.Join(", ",rows.Where(w=>w!=null &&
                    !string.IsNullOrEmpty(w.WorkplaceType)).Select(w=>w.WorkplaceType));
                return $"Use {city}:outputs:<sourceWorkplace>:<destinationWorkplace>:<count>. "+
                    "Both workplace names must be distinct. Supply a nonnegative whole number. "+
                    (bindings.Length==0?tip:"This city's workplace names are "+bindings+".");
            case "prop":
            case "property_breakdown":
                return $"Use {city}:prop:list or property_breakdown:{city}:<PropertyName> for one city, or prop:list / property_breakdown:<empireGuid>:<PropertyName> in economy/empire.";
            case "prereqs":
            case var _ when p.Length>1 && p[1].Equals("prereqs",StringComparison.OrdinalIgnoreCase):
                return "Choose your city in view_panel(tab=\"cities\"). Use view_panel(tab=\"cities\", targetId=\"<cityId>:prereqs:<Def>\") "+
                    "with the exact visible constructible ID. A luxury manufactory also needs the city's requirement or the public supremacy tooltip.";
            default:
                return tip+" Supply the required fields for each native preview.";
        }
    }

    private static bool CityCoordinate(EmpireCompleteHumanView view,string raw,out NativeEmpireQueryRequest? result)
    {
        result=null;
        var p=raw.Split(':',StringSplitOptions.TrimEntries);
        if(p.Length!=4 || !p[1].Equals("district_xy",StringComparison.OrdinalIgnoreCase) ||
            !TryParsePositiveGuid(p[0],out ulong id) || !IsCleanIdentifier(p[2]) ||
            !EmpirePreviewChecks.OwnsSettlement(view,id))return false;
        var xy=p[3].Split(',',StringSplitOptions.TrimEntries);
        if(xy.Length!=2 || !TryParseNonNegativeInt(xy[0],out int x) || !TryParseNonNegativeInt(xy[1],out int y) ||
            x>=view.Meta.WorldWidth || y>=view.Meta.WorldHeight || view.Map?.HexTilesIncluded!=true ||
            view.Map.ExploredHexTiles?.Where(h=>h!=null && h.Column==x && h.Row==y).Take(2).ToArray() is not [var cell] ||
            !PlayerViewBoundary.ExploredSite(cell) || cell.TileIndex<0 || cell.TileIndex%view.Meta.WorldWidth!=x ||
            cell.TileIndex/view.Meta.WorldWidth!=y)return false;
        // Send the observed native tile index only. Never interpret a district_fail list as XY.
        result=new NativeEmpireQueryRequest{Kind=EmpirePreviewChecks.DistrictFailuresKind,SettlementGuid=id,
            DefinitionName=p[2],TileIndices=[cell.TileIndex]};
        return true;
    }
}
