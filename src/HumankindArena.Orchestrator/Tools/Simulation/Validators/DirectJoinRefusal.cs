using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The order check and the current-square position check are independent.
    // Only act on a contemporaneous, concordant refusal for the selected own
    // army. This says nothing about a destination or a different battle.
    internal static string? DirectJoinRefusal(EmpireCompleteHumanView view,BattleCompleteState battle,
        BattleReinforcementDto selected)
    {
        if(view.Meta is not {} m || !PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion) ||
           m.Turn<=0 || m.SandboxFrame<0 || m.EmpireIndex<0 || string.IsNullOrWhiteSpace(m.GameId) ||
           string.IsNullOrWhiteSpace(m.LoadId) || view.UnavailableSections is not {Count:0} ||
           battle.BattleGuid==0 || battle.IsFinished || battle.ViewerTurn is not {} viewer ||
           viewer.EmpireIndex!=m.EmpireIndex || viewer.BattleState!=battle.BattleState ||
           viewer.OwnContenderVerified!=true || selected.ArmyGuid==0 || !selected.OwnCandidate ||
           !selected.IsVisibleToViewer || selected.EmpireIndex!=m.EmpireIndex || selected.TileIndex<0 ||
           selected.CanJoinHere!=false || selected.PositionJoinAllowed!=false ||
           selected.OrderCheckFrame!=m.SandboxFrame || selected.PositionJoinCheckFrame!=m.SandboxFrame ||
           view.Military.ActiveBattles.Where(b=>b.BattleGuid==battle.BattleGuid).Take(2).ToArray() is not [var only] ||
           !ReferenceEquals(only,battle) || battle.Reinforcements.Where(x=>x.ArmyGuid==selected.ArmyGuid).Take(2).ToArray() is not [var row] ||
           !ReferenceEquals(row,selected) || view.Military.OwnArmies.Where(a=>a.ArmyGuid==row.ArmyGuid).Take(2).ToArray() is not [var army] ||
           army.OwnerEmpireIndex!=m.EmpireIndex || army.TileIndex!=row.TileIndex)return null;
        string reason=BattleReinforcementDtoExtensions.PublicJoinRefusal(row.PositionJoinFailure)
            ?" ("+row.PositionJoinFailure.Names[0]+")":"";
        return $"ERROR [DirectJoinBlocked] Army {row.ArmyGuid}, battle {battle.BattleGuid} at T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame}. "+
            $"OrderCheck=False. PositionCheck=Blocked{reason}. No order sent. "+
            "Direct reinforcement requires a new positive check at your army's position. "+
            $"Refresh battle:{battle.BattleGuid} after conditions change. A visible edge alone does not prove a route or admission.";
    }
}
