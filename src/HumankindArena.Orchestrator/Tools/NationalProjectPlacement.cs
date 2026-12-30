using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    // A national project has an empire-wide placement evaluator and a
    // project-specific radius. Never use the generic district cursor as a substitute.
    internal static async Task<PlacementRead?> ReadNationalPlacement(EmpireCompleteHumanView view,int seat,int turn,
        string cityQuery,string itemName,int? x,int? y,
        Func<int,WonderPlacementPreviewRequestDto,CancellationToken,Task<WonderPlacementPreviewDto?>> read,
        CancellationToken ct)
    {
        var m=view.Meta;
        if (m.EmpireIndex!=seat || seat<0 || m.Turn!=turn || !PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion))return null;
        var (city,_,ambiguous)=LiveMapDatabase.ResolveMapCity(view,cityQuery);
        if (ambiguous || city==null || city.SettlementGuid==0)return null;
        var item=PreviewDefinition(city,itemName);
        if (item==null || item.IsEmpireWideConstruction==false ||
            item.IsEmpireWideConstruction!=true && item.Category!="NationalProject")return null;
        bool national=item.Category=="NationalProject";
        ulong id=city.SettlementGuid;
        string name=item.DefinitionName;
        PlacementRead Unknown(string reason)=>new(view,null,reason,Context:
            national ? EnginePanelInspector.NationalProjectPlacement(view,item,id)+" Current national project sites are unverified."
                : "Select a current project in this city's construction menu.");
        if (city.ConstructionQueue==null || city.ConstructionQueue.Any(q=>q==null) ||
            view.Settlements.Any(s=>s==null) || city.AvailableConstructions.Any(c=>c==null) ||
            view.WondersAndProjects?.ArtificialWonders?.All(w=>w!=null)!=true)
            return new PlacementRead(view,null,"ProjectScopeUnavailable");
        if (!PlayerViewBoundary.EmpirePlacementSelection(view,id,name))
            return national ? Unknown("ProjectSelectionUnavailable") : new PlacementRead(view,null)
                {UnsentWonder=WonderMenuGate.Capture(view,cityQuery,itemName,x,y)};
        if (national && itemName!=name || item.IsEmpireWideConstruction!=true || item.IsPositionable!=true ||
            view.Settlements.Count(s=>s.SettlementGuid==id)!=1 || !view.Map.HexTilesIncluded ||
            x.HasValue!=y.HasValue || x.HasValue && (x<0 || y<0 || x>=m.WorldWidth || y>=m.WorldHeight))
            return Unknown("ProjectSelectionUnavailable");
        var scope=PlacementIdentity.For(m,city);
        if (!scope.Valid(seat))return Unknown("ProjectScopeUnavailable");
        var stamp=SelectedWonderSite.Observe(view,city,item,x,y);
        var probe=await ReadProjectSites(view,city,item,seat,scope,read,ct);
        PlacementRead Unconfirmed(string reason)=>reason=="ProjectSelectionChanged"
            ? new PlacementRead(view,null,reason,FirstIssue:probe.Retried)
            : Unknown(reason) with {FirstIssue=probe.Retried};
        if(probe.Value is not {} response)
            return Unconfirmed(probe.Error??"ProjectEvaluationUnconfirmed");

        if (!national)
        {
            var current=item.CopyForPlacement();
            ApplyLivePlacementPreviewTiles(current,response.ValidTiles);
            var tile=x.HasValue ? current.ValidPlacementTiles.SingleOrDefault(t=>t.Column==x && t.Row==y) : null;
            var placement=new CityPlacement(id,scope,current,null,tile);
            if(stamp!=null && stamp!=SelectedWonderSite.Observe(view,city,item,x,y))
                return Unconfirmed("ProjectSelectionChanged");
            return new PlacementRead(view,placement,FirstIssue:probe.Retried){
                WonderSite=stamp!=null && tile!=null && response.ResultFrame is int at && response.ValidTileCount is int count
                    ?new SelectedWonderSite.Result(stamp,at,count):null
            };
        }

        var snapshot=item.ValidPlacementTiles;
        if (snapshot==null || snapshot.Any(t=>t==null) || snapshot.Select(t=>t.TileIndex).Distinct().Count()!=snapshot.Count)
            return Unconfirmed("ProjectSnapshotUnavailable");
        var prior=ProjectLivePlacementTiles(view,snapshot,id);
        if (prior.Count!=snapshot.Count)return Unconfirmed("ProjectMapChanged");
        var keys=prior.Select(t=>(t.TileIndex,t.TerritoryIndex,t.Column,t.Row)).ToHashSet();
        var verified=response.ValidTiles.Where(t=>keys.Contains((t.TileIndex,t.TerritoryIndex,t.Column,t.Row))).ToList();
        var included=verified.Select(t=>t.TileIndex).ToHashSet();
        var snapshotOnly=prior.Where(t=>!included.Contains(t.TileIndex)).Select(t=>new SnapshotPlacementSiteDto{
            TileIndex=t.TileIndex,TerritoryIndex=t.TerritoryIndex,Column=t.Column,Row=t.Row}).ToList();
        var copy=item.CopyForPlacement();
        copy.ValidPlacementTiles=verified;
        // Preserve the original count on the catalogue. The read-only lens lists
        // a separately identified intersection, without turning either side into permission.
        var selected=x.HasValue ? verified.SingleOrDefault(t=>t.Column==x && t.Row==y) : null;
        string note=$"National project placement for {name} in cityId={id} | frame={response.ResultFrame} "+
            $"NativeSites={response.ValidTileCount} ExclusionRadius={response.ExclusionRadius?.ToString()??"unknown"} "+
            $"MatchedSnapshotSites={verified.Count} SnapshotOnly={snapshotOnly.Count}. "+
            "Only locations present in both readings are listed as candidates. City availability is separate.";
        return new(view,new CityPlacement(id,scope,copy,null,selected){SnapshotOnlyTiles=snapshotOnly},FirstIssue:probe.Retried,Context:note);
    }
}
