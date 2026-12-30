using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

// A verified observation of a lost home city never grants a settlement handle or an order.
public static class OccupiedCenterReadout
{
    public static IEnumerable<(int Tile, int X, int Y, string Fact)> ForPlayer(
        EmpireCompleteHumanView view, int viewer, int turn)
    {
        if (view?.Meta is not { IsAlive:true, SandboxFrame:>=0, WorldWidth:>0, WorldHeight:>0 } m ||
            viewer<0 || viewer>=m.NumberOfMajorEmpires || turn<0 || m.EmpireIndex!=viewer || m.Turn!=turn ||
            view.UnavailableSections?.Count!=0 || view.Map?.VisibleOccupiedCities is not { Count:>0 } rows ||
            !CityControlVisibility.Safe(view)) yield break;
        foreach (var row in rows)
        {
            if (row?.IsCaptured!=true || row.OriginalEmpireIndex!=viewer ||
                row.CenterTileIndex is not int tile || CityControlVisibility.Center(view,row)==null) continue;
            yield return (tile,tile%m.WorldWidth,tile/m.WorldWidth,$"Your city at tile {tile} is occupied.");
        }
    }
}
