using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

// Narrow current advice without changing the shared protocol or replaying a receipt.
public static class DeploymentMenu
{
    private static bool Applies(EmpireCompleteHumanView view,BattleCompleteState battle) =>
        view.Meta.BridgeVersion=="0.6.20" && battle.BattleState==BattlePhase.StateDeployment &&
        TacticalRules.IsOurPhase(battle,view.Meta.EmpireIndex);

    public static BattleActionDecision For(EmpireCompleteHumanView view,BattleCompleteState battle,int seat)
    {
        var decision=EnginePanelInspector.EvaluateLiveBattleDecision(battle,seat,siegeCommandAvailable:true);
        if (view.Meta.EmpireIndex==seat)Restrict(view,battle,decision.AllowedBattleCommands);
        return decision;
    }

    internal static void Restrict(EmpireCompleteHumanView view,BattleCompleteState battle,List<string> actions)
    {
        if (!Applies(view,battle) || !actions.Any(x=>x is TacticalRules.Move or TacticalRules.Swap))return;
        if (battle.Report?.Units?.Any(u=>TacticalRules.CanSelect(battle,u,view.Meta.EmpireIndex,TacticalRules.Move) &&
            Missing(view,battle,u.TileIndex)==null)==true)return;
        actions.RemoveAll(x=>x is TacticalRules.Move or TacticalRules.Swap);
    }

    // The placement area is shared by the group. A unit's own cell is never its destination.
    // Compact reply scans carry filtered battle sight only. Dispatch always rechecks the full map.
    public static bool Visible(EmpireCompleteHumanView view,BattleCompleteState battle,int tile)
    {
        var t=battle.ViewerTurn;
        var m=view.Meta;
        if (tile<0 || m.WorldWidth<=0 || tile>=(long)m.WorldWidth*m.WorldHeight ||
            t?.VisibleArenaTiles==null || t.EmpireIndex!=m.EmpireIndex)return false;
        if (view.Map?.HexTilesIncluded==true)
            return view.Map.ExploredHexTiles!=null && TacticalRules.LiveCell(view,battle,tile);
        return t.VisibleArenaTiles.Contains(tile) ||
            t.BattleSightOnly?.Contains(tile)==true && BattleCellVisibility.Current(battle,m.EmpireIndex);
    }

    public static string? Missing(EmpireCompleteHumanView view,BattleCompleteState battle,int from=-1)
    {
        if (!Applies(view,battle))return null;
        var area=battle.ViewerTurn.ViewerDeploymentTiles;
        if (area==null)return "Deployment area unavailable.";
        if (area.Count==0)return "No visible deployment cells listed.";
        if (area.Any(tile=>tile!=from && Visible(view,battle,tile)))return null;
        return from>=0 ? "No other placement cell confirmed for this unit." : "No visible placement cell confirmed.";
    }

    public static string SelectionProblem(EmpireCompleteHumanView view,ulong id,ulong actor,int tile,string action)
    {
        if (action is TacticalRules.Move or TacticalRules.Swap &&
            TacticalRules.Find(view,id) is {} b && Applies(view,b) && TacticalRules.LiveCell(view,b,tile) &&
            TacticalRules.Select(view,id,actor,-1,"inspect") is {} query &&
            Missing(view,b,query.From) is {} reason)
        {
            string observation=view.Meta.SeatObservationSequence is long n ? $"SeatObsSeq={n}, " : "";
            return $"{reason} Check battle:{id}:roster for current actions. No order sent. [{observation}Frame=F{view.Meta.SandboxFrame}]";
        }
        return TacticalRules.SelectionProblem(view,id,actor,tile,action);
    }
}
