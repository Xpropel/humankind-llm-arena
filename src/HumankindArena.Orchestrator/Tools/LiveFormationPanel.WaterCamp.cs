using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

internal static partial class LiveFormationPanel
{
    // Only the selected formation and its current tile were checked. A path to
    // another tile cannot establish whether a combined order will be accepted.
    internal static bool WaterCampCheck(EmpireCompleteHumanView view,ArmyCompleteState a,FormationMenu menu)
    {
        const string flag="AtLeastOneSeafaringUnit";
        if (view?.Meta is not {IsAlive:true,WorldSeed:null,SandboxFrame:>=0,SeatObservationSequence:>0} m ||
            view.UnavailableSections is not {Count:0} || a?.IsOnWater!=true || a.OwnCondition?.OwnRosterVerified!=true ||
            !ReferenceEquals(FieldIdentity.Army(view,a.ArmyGuid),a) || a.Units?.Count!=a.UnitsTotalCount ||
            menu?.CurrentSettlementSite is not {CreateCamp:{} masks} site || site.Tile!=a.TileIndex ||
            site.Frame!=menu.Frame || menu.Frame<m.SandboxFrame || menu.Frame>(long)m.SandboxFrame+1 ||
            menu.Selection?.FromFrame!=m.SandboxFrame || menu.Selection.Air || menu.Selection.Formation!=a.ArmyGuid ||
            !menu.Selection.Matches(view) || !menu.Safe(menu.Selection) || !menu.InView(view) ||
            menu.Buttons.Where(b=>b.Name=="CreateCamp").Take(2).ToArray() is not [{Ready:false} button])return false;
        return button.OwnRestrictions.Contains(flag) && masks.Any(p=>p.Names.Contains(flag));
    }
}
