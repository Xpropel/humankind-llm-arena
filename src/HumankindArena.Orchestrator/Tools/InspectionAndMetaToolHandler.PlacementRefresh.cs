using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    internal sealed record PlacementRead(EmpireCompleteHumanView View, CityPlacement? Placement,
        string? Failure = null, string? FirstIssue = null, string? Context = null)
    {
        internal SelectedWonderSite.Result? WonderSite { get; init; }
        internal WonderMenuGate? UnsentWonder { get; init; }
    }

    private static AvailableConstructionDto? PreviewDefinition(SettlementCompleteState city,string item) =>
        PreviewDefinition(city,item,out _);

    private static AvailableConstructionDto? PreviewDefinition(SettlementCompleteState city,string item,out bool multiple)
    {
        return CityPlacement.ResolveDefinition(city,item,out multiple);
    }

    // A deposit may identify an extractor before the city lists it in the
    // build menu. This is evidence about the current menu, never a site quote.
    private static string DepositMenuContext(EmpireCompleteHumanView v,SettlementCompleteState city,
        string requested,int? x,int? y)
    {
        if (v.Map?.HexTilesIncluded!=true || v.Map.ExploredTerritories==null ||
            v.UnavailableSections is not {Count:0} || city.DepositDevelopmentOptions==null ||
            x.HasValue!=y.HasValue || v.Settlements.Count(s=>s?.SettlementGuid==city.SettlementGuid)!=1)
            return "";
        var verified=new List<DepositDevelopmentOptionDto>();
        foreach (var row in city.DepositDevelopmentOptions)
        {
            if (row==null || !string.Equals(row.ExtractorDefinitionName,requested,StringComparison.Ordinal) ||
                x.HasValue && (row.Column!=x || row.Row!=y) ||
                row.TileIndex<0 || row.DepositIndex<0 || row.CatalogMatchCount!=0 ||
                row.IsInSettlementCatalog!=false || row.SimulationCatalogMatchCount!=0 ||
                city.DepositDevelopmentOptions.Count(r=>r!=null && (r.TileIndex==row.TileIndex || r.DepositIndex==row.DepositIndex))!=1)continue;
            var deposit=InvestorGuard.Deposit(v,row.TileIndex);
            if (deposit==null || deposit.OwnerEmpireIndex!=v.Meta.EmpireIndex ||
                deposit.TerritoryIndex!=row.TerritoryIndex || deposit.ResourceName!=row.ResourceName ||
                deposit.DepositIndex!=row.DepositIndex || deposit.Column!=row.Column || deposit.Row!=row.Row)continue;
            var territories=v.Map.ExploredTerritories.Where(t=>t?.TerritoryIndex==row.TerritoryIndex).Take(2).ToList();
            if(territories.Count!=1 || territories[0].SettlementGuid!=city.SettlementGuid ||
                territories[0].OwnerEmpireIndex!=v.Meta.EmpireIndex)continue;
            verified.Add(row);
        }
        if(verified.Count==0 || x.HasValue && verified.Count!=1)return "";
        var coordinates=verified.OrderBy(d=>d.TileIndex).Take(12).Select(d=>
            $"({d.Column},{d.Row})"+(d.ExtractionUnlocked is bool unlocked?$" ExtractionUnlocked={unlocked}":""));
        string suffix=verified.Count>12?$" Showing 12 of {verified.Count}.":"";
        return $" Matching owned deposits ({verified.Count}) for this extractor. "+string.Join(", ",coordinates)+"."+
            suffix+" Each listed deposit has catalog matches snapshot=0, simulation=0."+
            " ExtractionUnlocked describes the resource. Placement and purchase remain unverified.";
    }

    private static string? ConstructionContext(SettlementCompleteState city,AvailableConstructionDto item)
    {
        static bool Flag(string? names,string flag) =>
            names?.Split([',','|',' '],StringSplitOptions.RemoveEmptyEntries).Contains(flag)==true;
        // Never blame another seat's battle or a nearby army for a failed read.
        if(Flag(item.FailureFlags,"ConstructionInsideBattle"))
            return "The selected item reports ConstructionInsideBattle.";
        if(Flag(item.FailureFlags,"SettlementBesieged"))
            return "The selected item reports SettlementBesieged.";
        if(city.ConstructionQueue.Any(q=>Flag(q.FailureFlags,"ConstructionInsideBattle")))
            return "This city's queue reports ConstructionInsideBattle on a queued row. The selected site's status remains unknown.";
        return null;
    }

    // The single-item, read-only map_city inspector is the only caller allowed to
    // acquire a new full player view and rerun the preview. No orders pass through here.
    internal static async Task<PlacementRead> TryHydrateLivePlacementPreviewAsync(
        EmpireCompleteHumanView view,int seat,int turn,string cityQuery,string previewItem,int? x,int? y,
        Func<int,DistrictPlacementPreviewRequestDto,CancellationToken,Task<DistrictPlacementPreviewResponseDto?>> request,
        Func<CancellationToken,Task<EmpireCompleteHumanView?>> refresh,CancellationToken ct)
    {
        if(seat!=view.Meta.EmpireIndex || turn!=view.Meta.Turn || seat<0)return new(view,null,"ScopeChanged");
        var (city,_,ambiguous)=LiveMapDatabase.ResolveMapCity(view,cityQuery);
        if(ambiguous || city==null)return new(view,null);
        var ac=PreviewDefinition(city,previewItem,out bool duplicates);
        // Preserve the normal map lens for non-district selections and wonders.
        if(ac==null)
        {
            // Only report a change if this request previously had a unique match.
            if(city.SettlementGuid==0 || view.Settlements.Count(s=>s?.SettlementGuid==city.SettlementGuid)!=1 ||
                city.AvailableConstructions==null || view.UnavailableSections==null ||
                view.UnavailableSections.Contains("Domain4.Settlements"))
                return new(view,null,"CatalogUnavailable");
            if(duplicates)return new(view,null,"MultipleCatalogMatches",Context:
                "Several entries match. "+LiveMapDatabase.DistrictMenu(view,city));
            // An unclaimed card can be inspected without a city placement cursor.
            if(view.WondersAndProjects.ArtificialWonders.Count(w=>
                string.Equals(w.DefinitionName,previewItem,StringComparison.OrdinalIgnoreCase))==1)
                return new(view,null){UnsentWonder=WonderMenuGate.Capture(view,cityQuery,previewItem,x,y,missingEntry:true)};
            return new(view,null,"NoCatalogMatch",Context:
                "No matching city menu entry. "+LiveMapDatabase.DistrictMenu(view,city,missingEntry:true)+
                DepositMenuContext(view,city,previewItem,x,y)+
                LiveMapDatabase.MissingCatalogFacts(view,city,previewItem,x==null && y==null ? cityQuery : null));
        }
        if(!EnginePanelInspector.RequiresMapHex(ac) ||
            ac.IsEmpireWideConstruction==true && PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
            return new(view,null);
        if(LiveMapDatabase.NoDistrictMetadata(view,ac) && !LiveMapDatabase.IsTerraformationConstructible(ac))return new(view,null,"NoDistrictMetadata",Context:
            "The menu entry has no district placement data. "+LiveMapDatabase.DistrictMenu(view,city));
        static HashSet<int> Owned(EmpireCompleteHumanView v,ulong id)=>v.Map.ExploredTerritories
            .Where(t=>t.SettlementGuid==id && t.OwnerEmpireIndex==v.Meta.EmpireIndex)
            .Select(t=>t.TerritoryIndex).ToHashSet();
        var territories=Owned(view,city.SettlementGuid);
        if(territories.Count==0 || !view.Map.HexTilesIncluded)return new(view,null,"SelectionUnavailable");
        HexTileCompleteState? Selected(EmpireCompleteHumanView v)
        {
            var cells=v.Map.ExploredHexTiles.Where(h=>h.Column==x && h.Row==y).Take(2).ToList();
            return cells.Count==1 && territories.Contains(cells[0].TerritoryIndex) &&
                PlayerViewBoundary.ExploredSite(cells[0]) ? cells[0] : null;
        }
        var target=x.HasValue ? Selected(view) : null;
        if(x.HasValue && target==null)return new(view,null,"SelectionUnavailable");
        string? first=null;
        int floor=view.Meta.SandboxFrame;
        var placement=await ReadCityPreview(view,city,ac,request,ct,x,y,reason=>first=reason,frame=>floor=frame);
        if(placement!=null)return new(view,placement);
        string? context=ConstructionContext(city,ac);
        if(first is not ("SnapshotBusy" or "FrameBehind" or "SnapshotUnavailable" or "SightChanged" or
            "MapEvidenceChanged" or "CatalogChanged") || !PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
            return new(view,null,first??"Unavailable",Context:context);

        ct.ThrowIfCancellationRequested();
        EmpireCompleteHumanView? latest;
        try { latest=await refresh(ct); }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception ex) when(ex is InvalidDataException or HttpRequestException or
            System.Text.Json.JsonException or OperationCanceledException) { latest=null; }
        ct.ThrowIfCancellationRequested();
        PlacementRead Stop(string failure)=>new(view,null,failure,first);
        if(latest==null || latest.Meta==null || latest.Map==null || !latest.Map.HexTilesIncluded)return Stop("RefreshUnavailable");
        if(!PlayerViewBoundary.SameFrameScope(view,latest) || view.Meta.BridgeVersion!=latest.Meta.BridgeVersion ||
            latest.Meta.IsAlive!=view.Meta.IsAlive || latest.Meta.SandboxFrame<floor)return Stop("ScopeChanged");

        var (current,_,multiple)=LiveMapDatabase.ResolveMapCity(latest,cityQuery);
        if(multiple || current==null || current.SettlementGuid!=city.SettlementGuid ||
            current.MainTerritoryIndex!=city.MainTerritoryIndex || current.Status!=city.Status ||
            !current.AttachedTerritoryIndices.Order().SequenceEqual(city.AttachedTerritoryIndices.Order()))
            return Stop("CityUnavailable");
        var item=PreviewDefinition(current,previewItem);
        if(item==null || item.DefinitionName!=ac.DefinitionName || item.IsPositionable!=true ||
            item.IsEmpireWideConstruction==true)return Stop("DefinitionChanged");
        if(item.IsAvailable!=ac.IsAvailable)
            return new(view,null,"DefinitionChanged",first,ConstructionContext(current,item));
        var previous=PlacementIdentity.For(view.Meta,city);
        var next=PlacementIdentity.For(latest.Meta,current);
        if(!previous.Valid(seat) || !next.Valid(seat) || !previous.Queue.SequenceEqual(next.Queue) ||
            !previous.QueueSites.SequenceEqual(next.QueueSites) ||
            !city.ConstructionQueue.Select(q=>q.DefinitionName).SequenceEqual(current.ConstructionQueue.Select(q=>q.DefinitionName)))
            return Stop("QueueChanged");

        if(!territories.SetEquals(Owned(latest,current.SettlementGuid)))return Stop("CityUnavailable");
        if(target!=null && (Selected(latest) is not { } site || target.TileIndex!=site.TileIndex ||
            target.TerritoryIndex!=site.TerritoryIndex))return Stop("SelectionMismatch");
        string? second=null;
        var checkedAgain=await ReadCityPreview(latest,current,item,request,ct,x,y,reason=>second=reason,
            allowUnlistedSnapshotOnly:true);
        return checkedAgain==null
            ? new(latest,null,second??"Unavailable",first,ConstructionContext(current,item))
            : new(latest,checkedAgain,null,first);
    }
}
