using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static bool ConsistentNativeResult(GameActionResultDto ticket) =>
        ticket.PostOrderResponseValue == 1 && !HasEngineFailureFlags(ticket) && string.IsNullOrEmpty(ticket.FailureCode);

    private static bool IdentifiedObservation(EmpireCompleteHumanView view) =>
        view.Meta.SandboxFrame >= 0 && !string.IsNullOrWhiteSpace(view.Meta.GameId) &&
        !string.IsNullOrWhiteSpace(view.Meta.LoadId);

    private static bool SiteObservation(EmpireCompleteHumanView view, SettlementCompleteState site)
    {
        int w=view.Meta.WorldWidth,h=view.Meta.WorldHeight,tile=site.TileIndex;
        if(w<=0 || h<=0 || tile<0 || tile>=(long)w*h || site.Column!=tile%w || site.Row!=tile/w ||
            site.MainTerritoryIndex<0 || view.Map?.HexTilesIncluded!=true || view.Map.ExploredHexTiles==null ||
            view.Settlements.Count(s=>s?.TileIndex==tile)!=1)return false;
        var cells=view.Map.ExploredHexTiles.Where(c=>c?.TileIndex==tile).Take(2).ToArray();
        return cells is [var hex] && hex.Column==site.Column && hex.Row==site.Row &&
            hex.TerritoryIndex==site.MainTerritoryIndex && hex.VisibilityState=="LiveVisible";
    }
}
