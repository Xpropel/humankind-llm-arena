using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    internal static (OrderOutcomeKind Outcome,string Feedback) UnconfirmedRouteState(GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        ArmyCompleteState start,ArmyCompleteState finish,int target)
    {
        int width=after.Meta.WorldWidth;
        string observation=$"Army {finish.ArmyGuid} observed at ({finish.Column},{finish.Row}). "+
            $"The destination ({target%width},{target/width}) is listed. ";
        string caution="Arrival and continued movement are unconfirmed. Inspect current orders before retrying.";
        if(finish.OwnCondition?.HasGoToAction!=true)
            observation+=finish.OwnCondition?.HasGoToAction==false ? "GoTo off. " : "GoTo status unknown. ";
        // Some earlier observation formats have no action flag. A new
        // destination and lower allowance on exactly the same units can
        // demonstrate a cost incurred. They cannot establish ongoing travel.
        if(start.OwnCondition?.HasGoToAction==null && finish.OwnCondition?.HasGoToAction==null &&
            start.GoToDestinationTileIndex!=target && start.TileIndex==finish.TileIndex &&
            BoundNativeChange(cmd,ticket,"OrderGoTo",before,after) && SameMovementRoster(start,finish) &&
            HasLowerMovement(start,finish))
            return (OrderOutcomeKind.Applied,observation+"Movement allowance decreased. "+caution);
        return (OrderOutcomeKind.PendingOrUnverified,observation+caution);
    }
    private static bool SameMovementRoster(ArmyCompleteState left,ArmyCompleteState right)
    {
        if(left.Units is not {Count:>0} || right.Units?.Count!=left.Units.Count ||
            left.Units.Any(u=>u?.UnitGuid is not >0) || right.Units.Any(u=>u?.UnitGuid is not >0))return false;
        var ids=left.Units.Select(u=>u.UnitGuid).Order().ToArray();
        return ids.Distinct().Count()==ids.Length && ids.SequenceEqual(right.Units.Select(u=>u.UnitGuid).Order());
    }

    // This is an immediate player readout. Keep the command result, the selected
    // tile, the independent GoTo flag and the availability of a further step distinct.
    private static (string Field,string Recheck) MovedRouteReadback(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,ArmyCompleteState? first,ArmyCompleteState last,
        int? selected,string listed)
    {
        const string oldAdvice="Read your army again before issuing another order";
        string field=$"MultiTurnGoTo=`{listed}`";
        var legacy=(field,oldAdvice);
        var a=before.Meta;var b=after.Meta;
        if(selected is not int target || first==null || first.TileIndex==last.TileIndex || first.TileIndex==target ||
            cmd.ActionType!="move_army" || !BoundNativeChange(cmd,ticket,"OrderGoTo",before,after) ||
            cmd.Parameters?.GetValueOrDefault("armyGuid")!=first.ArmyGuid.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
            cmd.Parameters.GetValueOrDefault("tileIndex")!=target.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
            !ConsistentNativeResult(ticket) || ticket.PathResultStatus is not (null or "" or "Success") ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(after,0,6,20) || !IdentifiedObservation(before) ||
            a.WorldSeed!=null || b.WorldSeed!=null || !a.IsAlive || !b.IsAlive || a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid ||
            a.Turn<=0 || a.CapturedAtUtc==default || b.CapturedAtUtc<=a.CapturedAtUtc ||
            a.SeatObservationSequence is not >0 || b.SeatObservationSequence is not >0 ||
            b.SeatObservationSequence<=a.SeatObservationSequence || !MovementCellsMatch(a,b,first,last,target) ||
            !SameMovementRoster(first,last) || !Clear(before,first) || !Clear(after,last))return legacy;

        // At the requested tile the old label could say None for a live
        // action with no listed target, or show a stale tile as a route.
        var flags=last.OwnCondition!;
        if(last.TileIndex==target){
            bool? active=flags.HasGoToAction;
            if(active==false && flags.CanFurtherGoToAction==true)active=null;
            if(last.GoToDestinationTileIndex is >=0){
                string state=active switch {true=>"active",false=>"off",_=>"unknown"};
                return ($"GoTo({state})=`{listed}`",oldAdvice);
            }
            if(active==true)return ("GoTo active, goal=?",oldAdvice);
            if(active==null)return ("GoTo unknown",oldAdvice);
            if(last.GoToDestinationTurn>=0)return ("GoTo off, goal=?",oldAdvice);
            return legacy;
        }

        // Only a new active route. A redirection, an unverified marker or
        // a changed allowance alone must not trigger this advice.
        if(first.OwnCondition is not {HasGoToAction:false,CanFurtherGoToAction:false} ||
            first.GoToDestinationTileIndex!=null || first.GoToDestinationTurn!=null ||
            last.GoToDestinationTileIndex!=target || flags is not {HasGoToAction:true,CanFurtherGoToAction:false} ||
            !RouteDisclosure.CurrentCell(before,target) || !RouteDisclosure.CurrentCell(after,target))return legacy;
        bool empty=last.MovementSpeed is >0 and <=float.MaxValue &&
            last.Units.All(u=>u is {MovementRatioExact:0,MovementRatio:0});
        return (field,empty?"0 MP each. Check military without resending":
            "Check military for progress without resending");

        static bool Clear(EmpireCompleteHumanView v,ArmyCompleteState army) =>
            army is {State:"Idle",IsAutoExplore:false,IsRetreating:false,IsLocked:false,
                OwnCondition:{OwnRosterVerified:true,IsLockedByBattle:false}} &&
            army.NativeBattleIndex is not >=0 && army.ViewerBattleSlot is not >=0 &&
            army.Units.Count==army.UnitsTotalCount && FieldIdentity.Army(v,army.ArmyGuid)==army &&
            RouteDisclosure.CurrentCell(v,army.TileIndex) && FieldIdentity.Visible(v,army.TileIndex)?.VisibleArmyGuid==army.ArmyGuid &&
            v.Map.ExploredHexTiles.Count(h=>h.VisibilityState=="LiveVisible" && h.VisibleArmyGuid==army.ArmyGuid)==1 &&
            v.Military.OwnArmies.Count==v.Military.OwnArmiesTotalCount &&
            v.Military.OwnArmies.All(x=>x==army || x!=null && x.TileIndex!=army.TileIndex && Apart(x.Units,army)) &&
            v.Military.OwnSquadrons?.All(x=>x!=null && Apart(x.Units,army))==true &&
            v.Military.VisibleForeignArmies?.All(x=>x!=null && x.TileIndex!=army.TileIndex && x.ArmyGuid!=army.ArmyGuid)==true;

        static bool Apart(IEnumerable<UnitCompleteState>? other,ArmyCompleteState army) =>
            other?.All(u=>u?.UnitGuid is >0 && !army.Units.Any(x=>x.UnitGuid==u.UnitGuid))==true;
    }

    // Here the army moved, but neither arrival nor a new route to the requested
    // tile was observed. The only corroboration would be a lower formation minimum.
    private static string? PartialMoveConflict(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        ArmyCompleteState first,ArmyCompleteState last,int target)
    {
        if(!ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20))return null;
        bool previous=first.OwnCondition?.HasGoToAction==true &&
            first.GoToDestinationTileIndex is int goal && goal>=0 && goal!=target &&
            (last.GoToDestinationTileIndex==goal || last.TileIndex==goal);
        bool comparable=SameMovementRoster(first,last) && Unique(before,first) && Unique(after,last);
        if(!previous && comparable)return null;

        const string status="OrderGoTo accepted (Valid/Valid). Effect unconfirmed. Do not resubmit.";
        const string inspect=" Recheck view_panel(tab=\"military\").";
        var a=before.Meta;var b=after.Meta;
        if(a.SeatObservationSequence is long old && b.SeatObservationSequence is long now && now<=old ||
            a.CapturedAtUtc!=default && b.CapturedAtUtc!=default && b.CapturedAtUtc<=a.CapturedAtUtc)
            return status+" Observation order is uncertain."+inspect;
        int width=a.WorldWidth;
        string Listed(ArmyCompleteState army)
        {
            string action=army.OwnCondition switch
            {
                {HasGoToAction:true}=>"on",
                {HasGoToAction:false,CanFurtherGoToAction:not true}=>"off",
                _=>"unknown"
            };
            string tile=army.GoToDestinationTileIndex is int t && t>=0 ? $"({t%width},{t/width})" : "unlisted";
            return $"{action}, goal {tile}";
        }
        return $"{status} Army {first.ArmyGuid} F{a.SandboxFrame} ({first.Column},{first.Row}) -> "+
            $"F{b.SandboxFrame} ({last.Column},{last.Row}). Requested ({target%width},{target/width}). "+
            $"GoTo before {Listed(first)}. Now {Listed(last)}."+
            (previous?" Reroute unconfirmed.":"")+
            (comparable?"":" Movement cost cannot be compared across these rosters.")+inspect;

        // Older compact own rows can omit both the count and the verification flag.
        // In that case still require unique positive member IDs at both endpoints.
        static bool Unique(EmpireCompleteHumanView v,ArmyCompleteState army) =>
            army.OwnCondition?.OwnRosterVerified!=false &&
            (army.UnitsTotalCount==army.Units.Count ||
                army.UnitsTotalCount==-1 && army.OwnCondition?.OwnRosterVerified==null) &&
            army.Units.All(u=>u.UnitGuid is ulong id &&
                ViewerUnitFacts.TryLocate(v,id,out var owner,out _) && owner==army &&
                v.Military.OwnSquadrons?.Any(s=>s?.Units?.Any(x=>x?.UnitGuid==id)==true)==false);
    }

    // Verify the identity of both ends before interpreting movement points, arrival or a queued route.
    internal static bool MovementCellsMatch(TurnMetaAndVictoryState b, TurnMetaAndVictoryState f,
        ArmyCompleteState start, ArmyCompleteState finish,int target)
    {
        int w=b.WorldWidth,h=b.WorldHeight;
        if(w<=0 || h<=0 || w!=f.WorldWidth || h!=f.WorldHeight || target<0 || target>=(long)w*h)return false;
        bool InBounds(ArmyCompleteState a)=>a.OwnerEmpireIndex==b.EmpireIndex &&
            a.TileIndex>=0 && a.TileIndex<(long)w*h && a.Column==a.TileIndex%w && a.Row==a.TileIndex/w &&
            (a.GoToDestinationTileIndex is not int dest || dest<0 || dest<(long)w*h);
        return start.ArmyGuid!=0 && start.ArmyGuid==finish.ArmyGuid && InBounds(start) && InBounds(finish);
    }
}
