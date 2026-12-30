using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal static partial class MilitaryReadAudit
{
    private sealed record ForestReport(bool? armyAllowed,int visibleRows,int unknownTileEligibility,
        ForestCandidate[] candidates);
    private sealed record ForestCandidate(int x,int y,bool atOrigin,bool routeQueried,bool? routeVerified,
        int? nativeSteps,int? duration,bool handoffChecksPassed);

    private static IEnumerable<CutForestTargetPreviewDto> EligibleForest(CutForestPreviewDto preview) =>
        preview.Targets.Where(t=>preview.ArmyFailureFlags=="None" && t.CanCut==true && t.FailureFlags=="None");

    private static bool ForestStable(EmpireCompleteHumanView first,EmpireCompleteHumanView now,
        NativeCombatQueryRequest q,NativeCombatQueryResponse raw)
    {
        if (!CombatPreviewChecks.SafeResponse(first,now,q,raw) || raw.CutForest?.Targets==null)return false;
        var seen=new HashSet<int>();
        foreach(var t in raw.CutForest.Targets)
        {
            if (!seen.Add(t.TileIndex) || !PreparationOrder.SameFieldDestination(first,now,t.TileIndex) ||
                FieldIdentity.Visible(first,t.TileIndex) is not {} h || t.Column!=h.Column || t.Row!=h.Row ||
                first.Map.ExploredHexTiles.Count(c=>c.TileIndex==t.TileIndex)!=1 ||
                now.Map.ExploredHexTiles.Count(c=>c.TileIndex==t.TileIndex)!=1 ||
                t.CanCut is bool ok && ok!=(t.FailureFlags=="None"))return false;
        }
        return true;
    }

    private static ForestReport ForestEvidence(EmpireCompleteHumanView first,EmpireCompleteHumanView frame,
        EmpireCompleteHumanView last,FormationSelection source,CutForestPreviewDto preview,
        Dictionary<int,(RoutePreviewRequestDto Query,RoutePreviewResponseDto? Response)> routes)
    {
        var candidates=new List<ForestCandidate>();
        foreach(var t in EligibleForest(preview))
        {
            bool here=source.Tile==t.TileIndex;
            bool queried=routes.TryGetValue(t.TileIndex,out var pair);
            bool? route=queried ? PreparationOrder.SameTurnFieldRoute(first,frame,pair.Query,pair.Response) &&
                PreparationOrder.SameTurnFieldRoute(frame,last,pair.Query,pair.Response) : null;
            bool passed=(here || route==true) && PreparationOrder.FieldSourceCurrent(first,source.Formation,t.TileIndex,!here) &&
                PreparationOrder.FieldSourceCurrent(frame,source.Formation,t.TileIndex,!here) &&
                PreparationOrder.FieldSourceCurrent(last,source.Formation,t.TileIndex,!here);
            candidates.Add(new(t.Column!.Value,t.Row!.Value,here,queried,route,
                route==true?pair.Response?.TotalSteps:null,t.Duration,passed));
        }
        // Report all eligible observations. Sorting by an actual path length
        // changes only the display and never selects a destination for an order.
        return new(string.IsNullOrWhiteSpace(preview.ArmyFailureFlags)?null:preview.ArmyFailureFlags=="None",
            preview.Targets.Count,preview.Targets.Count(t=>!t.CanCut.HasValue),
            candidates.OrderByDescending(c=>c.routeVerified==true).ThenBy(c=>c.nativeSteps).ThenBy(c=>c.y)
                .ThenBy(c=>c.x).ToArray());
    }
}
