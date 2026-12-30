using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>Operator comparison over the viewer projection, never an additional player read.
/// Allocation slots and signed action references are not stable across a reload.</summary>
internal static class OpeningProjectEvidence
{
    internal static object? Describe(WondersAndProjectsState? state, int seat)
    {
        if (state==null) return null;
        return new
        {
            Wonders=state.ArtificialWonders?.OrderBy(x=>x.DefinitionName,StringComparer.Ordinal)
                .Select(x=>new {x.DefinitionName,x.Status,x.IsClaimedByViewer,x.ClaimedByEmpireIndex,
                    x.ClaimerEmpireIndex,x.CurrentEmpireIndex,x.EraAtWhichItWasClaimed,x.IsBuilt,
                    x.BuiltTileIndex,x.IsInConstruction,x.PlacementSettlementGuid,x.IsFrozen}),
            Shared=state.EmpireWideConstructions?.OrderBy(x=>x.EmpireIndex)
                .ThenBy(x=>x.DefinitionName,StringComparer.Ordinal).ThenBy(x=>x.TileIndex)
                .Select(x=>new {x.EmpireIndex,x.DefinitionName,x.TileIndex,x.Status,x.VisibleSiteOnly,
                    Own=x.EmpireIndex==seat && x.VisibleSiteOnly!=true ? new
                    {
                        x.InvestedExact,x.IsFrozen,x.ParticipantsObserved,
                        Participants=x.ParticipantsObserved==true ?
                            x.ParticipatingSettlementGuids?.OrderBy(id=>id) : null
                    } : null}),
            National=state.NationalProjects?.Where(x=>x.IsOwnEmpire && x.EmpireIndex==seat)
                .OrderBy(x=>x.Family,StringComparer.Ordinal).ThenBy(x=>x.TileIndex)
                .Select(x=>new {x.Family,x.Level,x.IterationCount,x.TileIndex,x.IsPlacedOnTerrain,
                    x.CurrentTileIndex,x.LastCompletionTileIndex})
        };
    }
}
