using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static (OrderOutcomeKind,string) CursorEvidence(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var pending=(OrderOutcomeKind.PendingOrUnverified,
            "The cursor order has no matching visible result yet. Check the selected formation before another order.");
        var q=ArmyCursorCommands.Bound(cmd,before);
        if(q==null || !ticket.Succeeded || IsTimeoutResult(ticket) || ticket.ActionType!=cmd.ActionType ||
            string.IsNullOrWhiteSpace(cmd.ActionId) || ticket.ActionId!=cmd.ActionId ||
            ticket.OrderResponse!="Valid" || ticket.PostOrderResponse!="Valid" ||
            ticket.PathResultStatus!="Success" || before.Meta.BridgeVersion!=after.Meta.BridgeVersion ||
            before.UnavailableSections.Count!=0 || after.UnavailableSections.Count!=0 ||
            after.Meta.SandboxFrame<=before.Meta.SandboxFrame || !after.Meta.IsAlive)return pending;
        string name=q.Cursor switch
        {
            "Move"=>"OrderSplitAndGoTo","Transfer"=>"OrderGoToAndMerge",_=>"OrderGoToAnd"+q.Cursor
        };
        if(ticket.OrderType!=name || ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) &&
            (!ConsistentNativeResult(ticket) || !IdentifiedObservation(before) ||
             !PlayerViewBoundary.SameFrameScope(before,after)))return pending;
        int tile=q.Target!.Value, seat=q.Source.Viewer;
        ulong source=q.Source.Formation;
        var original=q.Source.Units;
        var selected=q.SelectedUnits;
        var owned=after.Military.OwnArmies;
        if(owned==null || owned.Any(r=>r==null || r.OwnerEmpireIndex!=seat || r.ArmyGuid==0 || r.Units==null ||
            r.Units.Count!=r.UnitsTotalCount || r.Units.Any(u=>u?.UnitGuid==null || u.UnitGuid==0)) ||
            owned.Select(a=>a.ArmyGuid).Distinct().Count()!=owned.Count ||
            owned.SelectMany(a=>a.Units).GroupBy(u=>u.UnitGuid).Any(g=>g.Count()!=1))return pending;
        static bool Same(ArmyCompleteState? a,IEnumerable<ulong> members)=>a!=null &&
            a.Units.Select(x=>x.UnitGuid!.Value).Order().SequenceEqual(members.Order());
        var army=FieldIdentity.Army(after,source);
        if(q.Cursor is "Move" or "Transfer")
        {
            if(ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) &&
                !CursorRosterContinuity(before,after,source,q.Receiver?.Formation,selected,tile))return pending;
            var remaining=original.Except(selected).ToArray();
            if(q.Receiver is {} to)
            {
                var recipient=FieldIdentity.Army(after,to.Formation);
                if((remaining.Length==0?army==null:Same(army,remaining)) &&
                    recipient?.TileIndex==tile && Same(recipient,to.Units.Concat(selected)))
                    return (OrderOutcomeKind.Applied,$"{name} confirmed. Army {to.Formation} at tile {tile} received the selected units.");
                if(recipient?.TileIndex==tile && Same(recipient,to.Units))
                {
                    if(remaining.Length==0 && army!=null && Same(army,original) &&
                        army.GoToDestinationTileIndex==tile)
                        return (OrderOutcomeKind.Applied,$"{name} confirmed. Army {source} is moving to merge into army {to.Formation} at tile {tile}.");
                    if(remaining.Length>0 && Same(army,remaining))
                    {
                        var separate=owned.SingleOrDefault(a=>Same(a,selected));
                        if(separate!=null && before.Military.OwnArmies.All(a=>a.ArmyGuid!=separate.ArmyGuid) &&
                            separate.GoToDestinationTileIndex==tile)
                            return (OrderOutcomeKind.Applied,$"{name} confirmed. New army {separate.ArmyGuid} is moving to merge into army {to.Formation} at tile {tile}.");
                    }
                }
                return pending;
            }
            if(remaining.Length==0?army!=null:!Same(army,remaining))return pending;
            var moved=owned.SingleOrDefault(a=>Same(a,selected));
            if(moved==null && q.Cursor=="Move" && ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) &&
                ObservedNomadicArrival(before,after,source,selected.ToArray(),tile) is {} verifiedArrival)
                return (OrderOutcomeKind.Applied,verifiedArrival);
            if(moved!=null && before.Military.OwnArmies.All(a=>a.ArmyGuid!=moved.ArmyGuid) &&
                (moved.TileIndex==tile || moved.GoToDestinationTileIndex==tile))
            {
                string status=moved.TileIndex==tile?"arrived at":"is moving to";
                string feedback=$"{name} confirmed. New army {moved.ArmyGuid} {status} tile {tile}.";
                if(q.Cursor=="Move" && moved.TileIndex!=tile && selected is [var member] &&
                    q.Source.FromFrame==before.Meta.SandboxFrame && ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20))
                    feedback+=SplitTransitNote(before,after,source,member,moved,tile,feedback.Length);
                return (OrderOutcomeKind.Applied,feedback);
            }
            return pending;
        }
        if(!Same(army,original) || army==null)return pending;
        if(army.TileIndex!=tile)
            return army.GoToDestinationTileIndex==tile ? (OrderOutcomeKind.PendingOrUnverified,
                $"Army {source} has a route to tile {tile}. {q.Cursor} has not been observed there.") : pending;
        if(q.Cursor=="Ransack")return RansackChange(before,after,source,tile,false,true);
        bool Seen(EmpireCompleteHumanView v)=>q.Cursor switch
        {
            "StealTerritory"=>FieldIdentity.Army(v,source) is {State:"StealingTerritory"} a && a.TileIndex==tile,
            "StealTrade"=>v.Military.ActiveTradeThefts.Count(x=>x.StealerEmpireIndex==seat &&
                x.TileIndex==tile && x.AllocationVerified && (x.IsStealing || x.SetupRemainingTurns>0))==1,
            _=>v.Military.ActiveInfiltrations.Count(x=>x.ArmyEmpireIndex==seat && x.ArmyGuid==source &&
                x.TileIndex==tile && x.InfiltrationType==q.Cursor && !x.IsFinished)==1
        };
        if(!Seen(before) && Seen(after))
            return (OrderOutcomeKind.Applied,$"{name} confirmed. Found a new {q.Cursor} operation at tile {tile}.");
        return pending;
    }

    // Append only after the original ticket, source remainder and selected
    // roster are confirmed. This observation cannot change the order verdict.
    private static string SplitTransitNote(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        ulong source,ulong member,ArmyCompleteState army,int destination,int firstLength)
    {
        var a=before.Meta;var b=after.Meta;
        if(a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid || a.WorldSeed!=null || b.WorldSeed!=null ||
            a.EmpireIndex>=a.NumberOfMajorEmpires || a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires ||
            a.SeatObservationSequence is not >0 || b.SeatObservationSequence is not >0 ||
            b.SeatObservationSequence<=a.SeatObservationSequence || a.CapturedAtUtc==default || b.CapturedAtUtc<=a.CapturedAtUtc ||
            army.State!="Idle" || army.IsLocked!=false || army.IsAutoExplore!=false || army.IsRetreating ||
            army.OwnCondition is not {OwnRosterVerified:true,IsLockedByBattle:false,HasGoToAction:true,CanFurtherGoToAction:false} ||
            army.GoToDestinationTileIndex!=destination ||
            !ViewerUnitFacts.TryLocate(before,member,out var parent,out var prior) ||
            parent.ArmyGuid!=source || parent.IsRetreating || parent.OwnCondition?.IsLockedByBattle!=false ||
            parent.TileIndex==army.TileIndex || army.Units is not [var current] || current.UnitGuid!=member ||
            prior.MovementRatioExact is not decimal start || start is <=0 or >1 || prior.MovementRatio!=(float)start ||
            current.MovementRatioExact is not decimal left || left<=0 || left>=start || current.MovementRatio!=(float)left)
            return "";
        static bool Marker(EmpireCompleteHumanView v,int tile,ulong expected)
        {
            var cells=v.Map.ExploredHexTiles;
            return cells!=null && cells.Count(h=>h?.TileIndex==tile)==1 &&
                FieldIdentity.Visible(v,tile)?.VisibleArmyGuid==expected &&
                (expected==0 || cells.Count(h=>h?.VisibilityState=="LiveVisible" && h.VisibleArmyGuid==expected)==1);
        }
        bool Conflict(EmpireCompleteHumanView v)=>v.Military.VisibleForeignArmies?.Any(x=>x==null ||
            x.ArmyGuid==army.ArmyGuid || x.TileIndex==army.TileIndex)!=false;
        if(after.Map.ExploredHexTiles?.Any(h=>h==null)!=false || Conflict(before) || Conflict(after) ||
            before.Map.ExploredHexTiles.Any(h=>h.VisibilityState=="LiveVisible" && h.VisibleArmyGuid==army.ArmyGuid) ||
            before.Military.OwnArmies.Any(x=>x.TileIndex==army.TileIndex) ||
            !Marker(before,parent.TileIndex,source) || !Marker(after,parent.TileIndex,source) ||
            !Marker(before,army.TileIndex,0) || !Marker(before,destination,0) || !Marker(after,destination,0) ||
            after.Military.OwnArmies.Count(x=>x.TileIndex==army.TileIndex)!=1)return "";
        bool flagged=Marker(after,army.TileIndex,army.ArmyGuid);
        if(!flagged && (!Marker(after,army.TileIndex,0) ||
            after.Map.ExploredHexTiles.Any(h=>h.VisibilityState=="LiveVisible" && h.VisibleArmyGuid==army.ArmyGuid)))return "";
        string note=flagged
            ? FormattableString.Invariant($"\nF{b.SandboxFrame} unit {member} left {source}. Army {army.ArmyGuid} in transit at tile {army.TileIndex}. It cannot use continue_routes now. Check military next turn.")
            : FormattableString.Invariant($"\nF{b.SandboxFrame} unit {member} left {source}. Roster shows army {army.ArmyGuid} in transit at tile {army.TileIndex}. No map marker. Recheck military next turn.");
        return "SUCCESS: ".Length+firstLength+note.Length<=200?note:"";
    }
}
