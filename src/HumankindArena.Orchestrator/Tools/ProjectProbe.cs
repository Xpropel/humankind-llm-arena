using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    // A second preview may read only the same selected project. Never retry
    // a command or use tiles/diagnostic text from a failed reply.
    private sealed record ProjectProbe(WonderPlacementPreviewDto? Value,string? Error,string? Retried);

    private static async Task<ProjectProbe> ReadProjectSites(EmpireCompleteHumanView view,
        SettlementCompleteState city,AvailableConstructionDto item,int seat,PlacementScope scope,
        Func<int,WonderPlacementPreviewRequestDto,CancellationToken,Task<WonderPlacementPreviewDto?>> read,
        CancellationToken ct)
    {
        var m=view.Meta;
        ulong id=city.SettlementGuid;
        string definition=item.DefinitionName;
        var clock=(m.CapturedAtUtc,m.SeatObservationSequence,m.ObservationSequence);
        var alive=m.IsAlive;
        var category=item.Category;
        var allowed=item.IsAvailable;
        var center=city.MainTerritoryIndex;
        var state=city.Status;
        var areas=city.AttachedTerritoryIndices?.Order().ToArray();
        var viewer=(m.BridgeVersion,m.EmpireGuid,m.NumberOfMajorEmpires,m.WorldWidth,m.WorldHeight,m.WorldWrap);
        var policy=(item.ProviderEmpireIndex,item.IsArtificialWonder,item.IsHolySite,item.IsSharedParticipation,
            item.FailureFlags,item.FullFailureFlags);
        var queue=city.ConstructionQueue.Select(q=>(q.QueueIndex,q.DefinitionName,q.Category)).ToArray();
        // Pin the player's copy only. Never accept a view that could switch to archive rules after await.
        if(m.WorldWidth<=0 || m.WorldHeight<=0 || m.WorldSeed!=null ||
           view.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} cells,ExploredTerritories:{} lands} map ||
           cells.Any(t=>t==null) || lands.Any(t=>t==null) ||
           cells.Select(t=>t.TileIndex).Distinct().Count()!=cells.Count ||
           lands.Select(t=>t.TerritoryIndex).Distinct().Count()!=lands.Count)
            return new(null,"ProjectScopeUnavailable",null);
        var sites=cells.Select(t=>(t.TileIndex,t.Column,t.Row,t.TerritoryIndex,t.VisibilityState)).ToArray();
        var owners=lands.Select(t=>(t.TerritoryIndex,t.OwnerEmpireIndex,t.SettlementGuid)).ToArray();
        bool Stable()=>
            ReferenceEquals(view.Meta,m) && clock==(m.CapturedAtUtc,m.SeatObservationSequence,m.ObservationSequence) &&
            viewer==(m.BridgeVersion,m.EmpireGuid,m.NumberOfMajorEmpires,m.WorldWidth,m.WorldHeight,m.WorldWrap) &&
            PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion) &&
            m.EmpireIndex==seat && m.IsAlive==alive && m.WorldSeed==null &&
            ReferenceEquals(view.Map,map) && map.ExploredHexTiles==cells && map.ExploredTerritories==lands &&
            cells.All(t=>t!=null) && lands.All(t=>t!=null) &&
            sites.SequenceEqual(cells.Select(t=>(t.TileIndex,t.Column,t.Row,t.TerritoryIndex,t.VisibilityState))) &&
            owners.SequenceEqual(lands.Select(t=>(t.TerritoryIndex,t.OwnerEmpireIndex,t.SettlementGuid))) &&
            view.Settlements!=null && view.Settlements.All(s=>s!=null) &&
            view.Settlements.Select(s=>s.SettlementGuid).Distinct().Count()==view.Settlements.Count &&
            view.Settlements.Contains(city) && city.SettlementGuid==id && city.Status==state &&
            city.MainTerritoryIndex==center && areas!=null && city.AttachedTerritoryIndices!=null &&
            areas.SequenceEqual(city.AttachedTerritoryIndices.Order()) &&
            city.ConstructionQueue!=null && city.ConstructionQueue.All(q=>q!=null) &&
            queue.SequenceEqual(city.ConstructionQueue.Select(q=>(q.QueueIndex,q.DefinitionName,q.Category))) &&
            policy==(item.ProviderEmpireIndex,item.IsArtificialWonder,item.IsHolySite,item.IsSharedParticipation,
                item.FailureFlags,item.FullFailureFlags) &&
            scope.Same(PlacementIdentity.For(m,city)) &&
            item.DefinitionName==definition && item.Category==category && item.IsAvailable==allowed &&
            item.IsPositionable==true && item.IsEmpireWideConstruction==true &&
            city.AvailableConstructions!=null && city.AvailableConstructions.All(c=>c!=null) && city.AvailableConstructions.Contains(item) &&
            view.WondersAndProjects?.ArtificialWonders?.All(w=>w!=null)==true &&
            view.Map?.HexTilesIncluded==true && PlayerViewBoundary.EmpirePlacementSelection(view,id,definition);

        string? retried=null;
        ProjectProbe Stop(string error)=>new(null,error,retried);
        for(int attempt=0;attempt<2;attempt++)
        {
            ct.ThrowIfCancellationRequested();
            if(attempt>0 && (!Stable() || view.UnavailableSections is not {Count:0}))return Stop("ProjectSelectionChanged");
            var req=new WonderPlacementPreviewRequestDto {SettlementGuid=id,DefinitionName=definition,
                LoadId=scope.Load,ExpectedTurn=scope.Turn};
            var reply=await read(seat,req,ct);
            ct.ThrowIfCancellationRequested();
            if(req.DefinitionName!=definition || req.SettlementGuid!=id || req.LoadId!=scope.Load ||
               req.ExpectedTurn!=scope.Turn || !Stable() || attempt>0 && view.UnavailableSections is not {Count:0})
                return Stop("ProjectSelectionChanged");
            if(reply==null)return Stop("ProjectReplyUnavailable");
            if(reply.EmpireIndex!=seat || reply.Turn!=scope.Turn || reply.LoadId!=scope.Load ||
               reply.SettlementGuid!=id || reply.DefinitionName!=definition)return Stop("ProjectReplyMismatch");

            if(reply.RequestStatus!="Completed" || !reply.Succeeded)
            {
                if(reply.Succeeded || reply.ResultFrame.HasValue || reply.ValidTileCount.HasValue ||
                   reply.ValidTiles is not {Count:0} || reply.ValidTileIndices is not {Count:0} ||
                   reply.PerSettlement is not {Count:0} || reply.EngineFimsSortedTileIndices is {Count:>0} ||
                   reply.ValidTilesTruncated || reply.ExclusionRadius.HasValue ||
                   reply.RequestStatus=="DispatchUnavailable" && (reply.Warnings is not {Count:0} ||
                   reply.Message is not ("" or "Placement request unavailable or stale.")))
                    return Stop("ProjectUnconfirmedPayload");
                string reason=reply.RequestStatus switch
                {
                    "DispatchUnavailable"=>"ProjectDispatchUnavailable",
                    "Unavailable"=>"ProjectEvaluatorUnavailable",
                    "Timeout"=>"ProjectEvaluationTimeout",
                    "Stale"=>"ProjectPreviewStale",
                    "Incomplete"=>"ProjectPreviewIncomplete",
                    _=>"ProjectEvaluationUnconfirmed"
                };
                if(attempt!=0 || reason!="ProjectDispatchUnavailable" || allowed!=true || !alive ||
                   m.SeatObservationSequence is not >0 || m.CapturedAtUtc==default ||
                   view.UnavailableSections is not {Count:0})return Stop(reason);
                retried=reason;
                continue;
            }
            if(reply.ResultFrame<scope.Frame)return Stop("ProjectFrameBehind");
            if(reply.ValidTilesTruncated)return Stop("ProjectSitesTruncated");
            if(!PlayerViewBoundary.WonderSitesInScope(view,reply))return Stop("ProjectSitesUnverified");
            return new(reply,null,retried);
        }
        return Stop("ProjectEvaluationUnconfirmed");
    }
}
