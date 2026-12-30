using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Caller already checked scope, dispatch and both response strings. We can report two own
    // readings, even when no token uniquely links this order to an engagement. No continuity claim.
    private static bool PriorApproachTile(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,ArmyCompleteState start,
        ArmyCompleteState current,ArmyCompleteState contact,int tile)
    {
        if (cmd.ActionType!="goto_and_create_battle" || start.GoToDestinationTileIndex!=tile ||
            current.GoToDestinationTileIndex!=tile || tile<0 || string.IsNullOrWhiteSpace(cmd.ActionId) ||
            ticket.ActionType!=cmd.ActionType || ticket.ActionId!=cmd.ActionId ||
            ticket.PostOrderResponseValue!=1 || ticket.SubmittedTargetKind!="Army" ||
            ticket.SubmittedTargetTile!=tile || ticket.SubmittedVisibleSettlement>0 ||
            !string.IsNullOrEmpty(ticket.PathResultStatus) && ticket.PathResultStatus!="Success" ||
            ticket.EngineFailureFlags is {Count:>0} || !string.IsNullOrEmpty(ticket.FailureCode) ||
            ticket.ValidationReadings is {Count:>0} || ticket.ValidationStatus!=null || ticket.ValidationFrame!=null ||
            !int.TryParse(cmd.Parameters.GetValueOrDefault("maxTurns"),System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,out int turns) || turns<=0 ||
            before.Meta.EmpireGuid!=after.Meta.EmpireGuid || before.Meta.CapturedAtUtc>=after.Meta.CapturedAtUtc ||
            before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence ||
            contact.ArmyGuid==start.ArmyGuid || contact.IsInvisible==true || contact.OwnerEmpireIndex<0 ||
            before.Military.OwnArmies.Any(a=>a==null || a.ArmyGuid==contact.ArmyGuid) ||
            before.Military.VisibleForeignArmies.Any(a=>a==null) ||
            before.Military.VisibleForeignArmies.Count(a=>a.ArmyGuid==contact.ArmyGuid || a.TileIndex==tile)!=1 ||
            before.Map.ExploredHexTiles.Any(h=>h==null) ||
            FieldIdentity.VisibleForeignArmy(before,tile)!=contact || FieldIdentity.Visible(before,tile) is not {} target ||
            target.Column!=contact.Column || target.Row!=contact.Row ||
            before.Map.ExploredHexTiles.Count(h=>h.TileIndex==tile || h.VisibleArmyGuid==contact.ArmyGuid)!=1)return false;
        bool Active(EmpireCompleteHumanView v,ArmyCompleteState a)=>
            v.Meta is {BridgeVersion:"0.6.20",WorldSeed:null,IsReady:false,IsAlive:true,EmpireGuid:>0,
                Turn:>0,SandboxFrame:>=0,SeatObservationSequence:>0} m && m.CapturedAtUtc!=default &&
            m.CapturedAtUtc.Offset==TimeSpan.Zero && v.UnavailableSections is {Count:0} &&
            v.Military.ActiveBattles is {Count:0} && v.Military.ActiveSieges is {Count:0} &&
            v.Military.OwnArmies.Count==v.Military.OwnArmiesTotalCount && v.Military.OwnArmies.Count==v.Military.OwnArmyCount &&
            a is {IsLocked:false,IsRetreating:false,IsAutoExplore:false,ViewerBattleSlot:null,NativeBattleIndex:null,
                OwnCondition:{OwnRosterVerified:true,IsLockedByBattle:false,HasGoToAction:true}} &&
            a.TileIndex!=tile && v.Map?.ExploredHexTiles?.All(h=>h!=null)==true &&
            FieldIdentity.Visible(v,a.TileIndex) is {} cell && cell.VisibleArmyGuid==a.ArmyGuid &&
            cell.Column==a.Column && cell.Row==a.Row &&
            v.Map.ExploredHexTiles.Count(h=>h.TileIndex==a.TileIndex || h.VisibleArmyGuid==a.ArmyGuid)==1;
        return Active(before,start) && Active(after,current) &&
            FormationRoster.Select(before,false,start.ArmyGuid) is {} first && first.Units.Length==start.UnitsTotalCount &&
            FormationRoster.Select(after,false,current.ArmyGuid) is {} last && last.Units.Length==current.UnitsTotalCount &&
            first.Units.SequenceEqual(last.Units);
    }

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
