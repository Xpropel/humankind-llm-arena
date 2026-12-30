using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    /// The new site, map cell and surviving founder are three representations of the destination.
    /// A consumed founder is allowed. A duplicate, foreign or contradictory survivor is not.
    private static bool SettlementCellAgrees(EmpireCompleteHumanView before, EmpireCompleteHumanView after,
        ArmyCompleteState start, SettlementCompleteState site, int target)
    {
        if (after.Military?.OwnArmies == null || after.Map?.ExploredHexTiles == null ||
            !MovementCellsMatch(before.Meta, after.Meta, start, start, target) ||
            site.TileIndex != target || site.Column != target % after.Meta.WorldWidth ||
            site.Row != target / after.Meta.WorldWidth || site.MainTerritoryIndex < 0) return false;

        var cells = after.Map.ExploredHexTiles.Where(x => x?.TileIndex == target).Take(2).ToArray();
        if (cells is not [var hex] || hex.Row != site.Row || hex.Column != site.Column ||
            hex.TerritoryIndex != site.MainTerritoryIndex) return false;
        var survivors = after.Military.OwnArmies.Where(a => a?.ArmyGuid == start.ArmyGuid).Take(2).ToArray();
        return survivors.Length == 0 || survivors is [var surviving] && surviving.TileIndex == target &&
            MovementCellsMatch(before.Meta, after.Meta, start, surviving, target);
    }
}
