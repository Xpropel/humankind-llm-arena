using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Only the submitted destination is known here. An enemy may have left
    // that cell by the next read. Never infer its new location or a fight.
    private static string? PendingApproach(ulong actor,ulong selected,int target,int seat,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,ArmyCompleteState start,ArmyCompleteState current)
    {
        if (seat<0 || actor==0 || target<0 || start.OwnerEmpireIndex!=seat || current.OwnerEmpireIndex!=seat ||
            before.Meta.EmpireIndex!=seat || after.Meta.EmpireIndex!=seat ||
            before.Military.OwnArmies.Count(a=>a.ArmyGuid==actor)!=1 ||
            after.Military.OwnArmies.Count(a=>a.ArmyGuid==actor)!=1 ||
            current.OwnCondition?.HasGoToAction==false || current.OwnCondition?.IsLockedByBattle==true ||
            !string.IsNullOrEmpty(ticket.EngagementReceipt) && before.Military.ActiveBattles.Concat(after.Military.ActiveBattles)
                .Any(b=>b.OwnEngagementReceipt==ticket.EngagementReceipt))return null;
        // TryOrderPath can omit a result when the route is not wholly visible.
        // An explicit failure cannot have dispatched this movement order.
        if (!string.IsNullOrEmpty(ticket.PathResultStatus) && ticket.PathResultStatus!="Success")return null;
        if (ticket.SubmittedTargetKind=="Army")
        {
            if (selected==0 || before.Military.OwnArmies.Any(a=>a.ArmyGuid==selected) ||
                before.Military.VisibleForeignArmies.Where(a=>a.ArmyGuid==selected).Take(2).ToArray() is not [var contact] ||
                contact.OwnerEmpireIndex<0 || contact.OwnerEmpireIndex==seat || contact.IsInvisible==true ||
                contact.TileIndex!=target || FieldOperationRules.Visible(before,target) is not { } cell ||
                cell.VisibleArmyGuid!=selected || contact.Column!=cell.Column || contact.Row!=cell.Row ||
                before.Map.ExploredHexTiles.Count(h=>h.TileIndex==target || h.VisibleArmyGuid==selected)!=1)return null;
        }
        string status=$"Approach queued for army {actor}. Combat has not been verified.";
        int w=after.Meta.WorldWidth,h=after.Meta.WorldHeight;
        bool Known(ArmyCompleteState a)=>a.Column>=0 && a.Row>=0 && a.Column<w && a.Row<h &&
            a.TileIndex==(long)a.Row*w+a.Column;
        if (w<=0 || h<=0 || w!=before.Meta.WorldWidth || h!=before.Meta.WorldHeight || target>=(long)w*h ||
            before.Meta.SandboxFrame<0 || before.UnavailableSections.Count!=0 || ticket.SubmittedTargetTile!=target ||
            current.OwnCondition?.HasGoToAction!=true || current.TileIndex==target || !Known(start) || !Known(current) ||
            string.IsNullOrWhiteSpace(after.Meta.GameId) || string.IsNullOrWhiteSpace(after.Meta.LoadId))return status;
        return status+$"\nOwn position F{before.Meta.SandboxFrame} ({start.Column},{start.Row}) -> "+
            $"F{after.Meta.SandboxFrame} ({current.Column},{current.Row}), ordered destination ({target%w},{target/w}). "+
            "Route active. Check the next battle alert before issuing another attack.";
    }
}
