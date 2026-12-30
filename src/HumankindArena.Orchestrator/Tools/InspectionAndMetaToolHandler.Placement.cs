using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    internal static string? ResolveQueuedSiteCard(
        EmpireCompleteHumanView view, string? cityId, string? previewItem, int x, int y, CityPlacement? live)
    {
        if (live != null)
            return LiveMapDatabase.QueuedSiteCard(view, cityId, previewItem, x, y, live);
        string? card = LiveMapDatabase.QueuedSiteCard(view, cityId, previewItem, x, y, null);
        if (card != null || string.IsNullOrWhiteSpace(previewItem))
            return card;
        // Offline/snapshot fallback (live == null): if the item is still in AvailableConstructions
        // (e.g., a repeatable district already queued at (x,y)), bind a Selected=null placement scope
        // strictly for QueuedSiteCard inspection without fabricating a placement yield tooltip.
        var (city, _, ambiguous) = LiveMapDatabase.ResolveMapCity(view, cityId);
        if (ambiguous || city is not { Status: "City", SettlementGuid: > 0 })
            return null;
        var entry = CityPlacement.ResolveDefinition(city, previewItem.Trim(), out bool duplicate);
        if (duplicate || entry == null)
            return null;
        var scope = PlacementIdentity.For(view.Meta, city);
        if (!scope.Valid(view.Meta.EmpireIndex))
            return null;
        return LiveMapDatabase.QueuedSiteCard(view, cityId, previewItem, x, y,
            new CityPlacement(city.SettlementGuid, scope, entry, null, null));
    }

    // Single observation only. The order path calls this method directly. It must never
    // refresh an existing order plan, switch selections or retry a failed placement.
    internal static async Task<CityPlacement?> ReadCityPreview(EmpireCompleteHumanView view,
        SettlementCompleteState city,AvailableConstructionDto ac,
        Func<int,DistrictPlacementPreviewRequestDto,CancellationToken,Task<DistrictPlacementPreviewResponseDto?>> request,
        CancellationToken ct,int? x=null,int? y=null,Action<string>? onFailure=null,Action<int>? onResultFrame=null,
        bool allowUnlistedSnapshotOnly=false)
    {
        // Empire-wide projects use ReadNationalPlacement; per-city national projects intersect with AISnapshots in ApplyLivePlacementPreviewTiles.
        if(!view.Settlements.Contains(city) || city.SettlementGuid==0 || !city.AvailableConstructions.Contains(ac) ||
            !EnginePanelInspector.RequiresMapHex(ac) ||
            ac.IsEmpireWideConstruction==true && PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) ||
            PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) && ac.IsPositionable!=true ||
            x.HasValue!=y.HasValue || !view.Map.HexTilesIncluded)return Failed("SelectionUnavailable");
        if(LiveMapDatabase.NoDistrictMetadata(view,ac) && !LiveMapDatabase.IsTerraformationConstructible(ac))return Failed("NoDistrictMetadata");
        var m=view.Meta;
        if(x.HasValue && (x<0 || y<0 || x>=m.WorldWidth || y>=m.WorldHeight))return Failed("SelectionUnavailable");
        if(x.HasValue && PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion))
        {
            var selectedSites=view.Map.ExploredHexTiles.Where(h=>h.Column==x && h.Row==y &&
                PlayerViewBoundary.ExploredSite(h)).Take(2).ToArray();
            if(selectedSites.Length!=1 || view.Map.ExploredTerritories.Count(t=>
                t.TerritoryIndex==selectedSites[0].TerritoryIndex && t.OwnerEmpireIndex==m.EmpireIndex &&
                t.SettlementGuid==city.SettlementGuid)!=1)return Failed("SelectionUnavailable");
        }
        var scope=PlacementIdentity.For(m,city);
        if(!scope.Valid(m.EmpireIndex))return Failed("SelectionUnavailable");
        var q=new DistrictPlacementPreviewRequestDto
        {
            SettlementGuid=city.SettlementGuid,DistrictDefinitionName=ac.DefinitionName,
            Scope=scope,BreakdownColumn=x,BreakdownRow=y
        };
        ct.ThrowIfCancellationRequested();
        var answer=await request(m.EmpireIndex,q,ct);
        ct.ThrowIfCancellationRequested();
        CityPlacement? Failed(string reason)
        {
            onFailure?.Invoke(reason);
            return null;
        }
        if(answer==null)return Failed("Unavailable");
        if(!scope.Same(PlacementIdentity.For(view.Meta,city)) || !PlayerViewBoundary.Matches(m.EmpireIndex,q,answer))
            return Failed("Stale");
        if(!answer.Succeeded)
        {
            // Only forward coarse codes from an empty failure bound to the exact request.
            // An old unqualified Stale cannot tell us what changed and must not be retried.
            string? issue=answer.ObservationIssue;
            return Failed(answer.RequestStatus switch
            {
                "DispatchUnavailable" when issue=="SnapshotBusy" => issue,
                "Timeout" or "DispatchUnavailable" or "RequestFailed" or "Incomplete" => answer.RequestStatus,
                "Stale" when issue is "SnapshotBusy" or "SnapshotUnavailable" or "FrameBehind" or
                    "SightChanged" or "ScopeChanged" or "CityUnavailable" or "QueueChanged" or
                    "DefinitionChanged" or "SelectionMismatch" => issue,
                "Stale" => "Stale",
                _ => "Unavailable"
            });
        }
        if(!string.IsNullOrEmpty(answer.ObservationIssue))return Failed("Incomplete");
        onResultFrame?.Invoke(answer.ResultFrame);
        if(answer.ValidTiles==null || answer.ValidTiles.Any(z=>z==null) ||
            answer.ValidTiles.Select(t=>t.TileIndex).Distinct().Count()!=answer.ValidTiles.Count)return Failed("Incomplete");
        var tiles=ProjectLivePlacementTiles(view,answer.ValidTiles,city.SettlementGuid);
        // Do not label a list that changed between observations as complete.
        if(tiles.Count!=answer.ValidTiles.Count)return Failed("MapEvidenceChanged");
        if(answer.SnapshotOnlyTiles is {Count:>0} extra)
        {
            // Only locations independently present in this exact player's city catalog and map.
            // On a freshly refreshed same-turn read, a stale AI-snapshot site absent from a
            // native L1 catalog remains strictly informational (never selectable or queueable)
            // while duplicates and coordinate/territory mismatches still fail closed.
            if(ac.ValidPlacementTiles==null)return Failed("CatalogChanged");
            var known=ac.ValidPlacementTiles.ToLookup(t=>t.TileIndex);
            var ids=tiles.Select(t=>t.TileIndex).ToHashSet();
            var hexes=LiveMapDatabase.BuildHexLookup(view);
            var owned=view.Map.ExploredTerritories.Where(t=>t.OwnerEmpireIndex==m.EmpireIndex &&
                t.SettlementGuid==city.SettlementGuid).Select(t=>t.TerritoryIndex).ToHashSet();
            foreach(var t in extra)
            {
                if(t==null || !ids.Add(t.TileIndex))return Failed("Incomplete");
                if(!owned.Contains(t.TerritoryIndex) || !hexes.TryGetValue(t.TileIndex,out var h) ||
                    !PlayerViewBoundary.ExploredSite(h) || h.Column!=t.Column || h.Row!=t.Row ||
                    h.TerritoryIndex!=t.TerritoryIndex)return Failed("MapEvidenceChanged");
                var matches=known[t.TileIndex];
                int matchCount=0;
                bool matchedCoords=false;
                foreach(var p in matches)
                {
                    matchCount++;
                    if(p!=null && p.Column==t.Column && p.Row==t.Row && p.TerritoryIndex==t.TerritoryIndex)
                        matchedCoords=true;
                }
                if(matchCount>1 || (matchCount==1 && !matchedCoords))return Failed("CatalogChanged");
                if(matchCount==0 && !allowUnlistedSnapshotOnly)return Failed("CatalogChanged");
            }
        }
        var copy=ac.CopyForPlacement();
        if (PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion) &&
            (answer.EngineFimsSortedTileIndices is {Count:>0} ||
                tiles.Any(t=>!LiveMapDatabase.ValidPlacementTooltip(t,x,y))))return Failed("Incomplete");
        ApplyLivePlacementPreviewTiles(copy,tiles,answer.EngineFimsSortedTileIndices);
        var selected=x.HasValue?tiles.FirstOrDefault(t=>t.Column==x && t.Row==y):null;
        return new(city.SettlementGuid,scope,copy,answer.Boroughs,selected)
            {SnapshotOnlyTiles=answer.SnapshotOnlyTiles};
    }

    internal static List<DistrictPlacementOptionDto> ProjectLivePlacementTiles(
        EmpireCompleteHumanView view, List<DistrictPlacementOptionDto> rows, ulong? cityId = null)
    {
        if (!view.Map.HexTilesIncluded && view.Map.ExploredHexTiles?.Count is not > 0) return new();
        var hexes = LiveMapDatabase.BuildHexLookup(view);
        var owned = view.Map.ExploredTerritories.Where(t => t.OwnerEmpireIndex == view.Meta.EmpireIndex &&
            t.SettlementGuid == cityId).Select(t => t.TerritoryIndex).ToHashSet();
        return rows.Where(t => hexes.TryGetValue(t.TileIndex, out var hex) &&
            (!cityId.HasValue || (owned.Contains(t.TerritoryIndex) && t.TerritoryIndex == hex.TerritoryIndex)) &&
            hex.Column == t.Column && hex.Row == t.Row &&
            (cityId.HasValue ? PlayerViewBoundary.ExploredSite(hex) : hex.VisibilityState=="LiveVisible") &&
            (!PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) ||
             PlayerViewBoundary.SafePlacementComponents(t,hex,hexes,view))).ToList();
    }

    internal static bool IsNationalProjectDefinition(AvailableConstructionDto? ac) =>
        ac != null &&
        (string.Equals(ac.Category, "NationalProject", StringComparison.OrdinalIgnoreCase) ||
         string.IsNullOrWhiteSpace(ac.Category) && !ac.IsEmpireWideConstruction.HasValue &&
             ac.DefinitionName?.StartsWith("Extension_NationalProject_", StringComparison.OrdinalIgnoreCase)==true);
    /// <summary>
    /// Replaces stale AI-snapshot ValidPlacementTiles (which omit ReplacesBuilt overbuild candidates and can contain
    /// only already-queued coordinates via DistrictPlacementSnapshot.ValidateCurrentConstruction) with the authoritative
    /// live Sandbox RequestDistrictPlacementEvaluation candidate list and exact PlacementPin breakdowns.
    /// For National Projects, strictly preserves only tiles present in AISnapshots' CheckRadius-filtered set so
    /// EvaluateDistrictPlacement never injects out-of-ExclusionRadius tiles.
    /// </summary>
    internal static void ApplyLivePlacementPreviewTiles(
        AvailableConstructionDto ac,
        List<DistrictPlacementOptionDto>? freshValidTiles, IReadOnlyList<int>? ranked = null)
    {
        if (ac == null || freshValidTiles == null)
            return;

        lock (ac)
        {
            if (IsNationalProjectDefinition(ac))
            {
                if (ac.ValidPlacementTiles == null || ac.ValidPlacementTiles.Count == 0)
                    return;

                var allowedTiles = ac.ValidPlacementTiles.Select(t => t.TileIndex).ToHashSet();
                var intersected = freshValidTiles
                    .Where(t => allowedTiles.Contains(t.TileIndex))
                    .GroupBy(t => t.TileIndex)
                    .Select(g => g.First())
                    .ToList();
                // Preserve the project's original count and source. A generic
                // placement evaluation can only narrow the actual selection.
                ac.ValidPlacementTiles = intersected;
                return;
            }

            var byTile = freshValidTiles.GroupBy(t => t.TileIndex).ToDictionary(g => g.Key, g => g.First());
            bool sorted = ranked != null && ranked.Count > 0 && ranked.Count == byTile.Count &&
                          ranked.Distinct().Count() == ranked.Count && ranked.All(byTile.ContainsKey);
            ac.ValidPlacementTiles = sorted ? ranked!.Select(id => byTile[id]).ToList() : byTile.Values.ToList();
            ac.ValidPlacementTileOrder = sorted ? "EngineFimsSorted" : "EngineEvaluation";
            ac.ValidPlacementTilesTotalCount = byTile.Count;
            ac.ValidPlacementTilesTruncated = ac.ValidPlacementTiles.Count < byTile.Count;
            ac.ValidPlacementTilesLimit = null;
        }
    }
}
