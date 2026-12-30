using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static (OrderOutcomeKind,string)? CheckExploreReceipt(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var unknown=(OrderOutcomeKind.PendingOrUnverified,
            "The selected army's exploration change is unconfirmed. Check the current military panel before any new order.");
        if (!BoundNativeChange(cmd,ticket,"OrderToggleAutoExplore",before,after) || !ConsistentNativeResult(ticket) ||
            cmd.ActionType!="toggle_auto_explore" || cmd.Parameters is not {Count:2} p ||
            !IdentifiedObservation(before) || !IdentifiedObservation(after) ||
            before.Meta.SeatObservationSequence is not >0 || after.Meta.SeatObservationSequence is not >0 ||
            after.Meta.SeatObservationSequence<=before.Meta.SeatObservationSequence ||
            before.Meta.CapturedAtUtc==default || before.Meta.CapturedAtUtc>=after.Meta.CapturedAtUtc ||
            before.Meta.WorldWidth!=after.Meta.WorldWidth || before.Meta.WorldHeight!=after.Meta.WorldHeight ||
            !ulong.TryParse(p.GetValueOrDefault("armyGuid"),System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,out var id) ||
            p.GetValueOrDefault("enabled") is not ("true" or "false") ||
            FieldIdentity.Army(before,id) is not {IsAutoExplore:bool prior} old ||
            FieldIdentity.Army(after,id) is not {IsAutoExplore:bool read} fresh ||
            id.ToString(System.Globalization.CultureInfo.InvariantCulture)!=p["armyGuid"] ||
            !ExploreLocation(before,old) || !ExploreLocation(after,fresh) ||
            read!=(p["enabled"]=="true"))return unknown;
        if (prior!=read)return null; // Preserve the ordinary confirmed readout and frontier diagnostics.
        // DepartmentOfTransportation also wakes an army on enabling. No such
        // second effect is part of a disable request.
        string? awake=old.OwnCondition?.AwakeState;
        if (read && ArmyReadinessOptions.Known(awake) && awake!="Awake" && fresh.OwnCondition?.AwakeState=="Awake")
            return (OrderOutcomeKind.Applied,$"Army {id} AutoExplore remained enabled. AwakeState={awake} -> Awake.");
        return (OrderOutcomeKind.PendingOrUnverified,$"Army {id} already showed AutoExplore={prior} before submission. "+
            $"The native order was accepted and the setting still reads {read}. No change confirmed. Do not repeat this order.");
    }

    private static bool ExploreLocation(EmpireCompleteHumanView view,ArmyCompleteState group)
    {
        int width=view.Meta.WorldWidth,height=view.Meta.WorldHeight,tile=group.TileIndex;
        if(width<=0 || height<=0 || tile<0 || tile>=(long)width*height ||
            group.Column!=tile%width || group.Row!=tile/width || group.TerritoryIndex<0)return false;
        if(view.Map?.HexTilesIncluded!=true)return true;
        return view.Map.ExploredHexTiles?.Where(x=>x?.TileIndex==tile).Take(2).ToArray() is [var here] &&
            here.Column==group.Column && here.Row==group.Row && here.TerritoryIndex==group.TerritoryIndex &&
            here.VisibilityState=="LiveVisible";
    }

    private static bool SameReadySelection(GameActionCommandDto cmd,EmpireCompleteHumanView view)
    {
        var p=cmd.Parameters;
        if(cmd.ActionType=="further_actions")
        {
            var group=ArmyReadinessOptions.Continuing(view);
            return group is { Length:>0 } && p.Count==2 &&
                p.GetValueOrDefault("armyIds")==string.Join(",",group.Select(a=>a.ArmyGuid)) &&
                p.GetValueOrDefault("origins")==string.Join(",",group.Select(a=>a.TileIndex));
        }
        if(cmd.ActionType!="change_army_awake_state" || p.Count!=5 ||
            !ulong.TryParse(p.GetValueOrDefault("armyGuid"),out ulong id))return false;
        var a=FieldIdentity.Army(view,id);
        string? old=a?.OwnCondition?.AwakeState;
        string? next=p.GetValueOrDefault("awakeState");
        return a!=null && a.IsLocked==false && a.OwnCondition?.IsLockedByBattle!=true &&
            ArmyReadinessOptions.Known(old) && old==p.GetValueOrDefault("expectedState") &&
            next!=old && ArmyReadinessOptions.Known(next) && FormationRoster.Select(view,false,id) is {} row &&
            p.GetValueOrDefault("observedRoster")==string.Join(",",row.Units) &&
            p.GetValueOrDefault("expectedOrigin")==a.TileIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    internal static bool RouteArmyConsumedByOwnAction(ArmyCompleteState previous, EmpireCompleteHumanView before, EmpireCompleteHumanView after)
    {
        if (after.Settlements.Count > before.Settlements.Count)
            return true;
        var prevUnits = previous.Units?.Where(u => u?.UnitGuid is ulong g && g != 0).Select(u => u.UnitGuid!.Value).ToHashSet();
        if (prevUnits == null || prevUnits.Count == 0) return false;
        var afterUnits = after.Military?.OwnArmies?
            .Where(a => a != null && a.OwnerEmpireIndex == after.Meta.EmpireIndex && a.ArmyGuid != previous.ArmyGuid && a.Units != null)
            .SelectMany(a => a.Units)
            .Where(u => u?.UnitGuid is ulong g && g != 0)
            .Select(u => u.UnitGuid!.Value)
            .ToHashSet();
        return afterUnits != null && prevUnits.All(afterUnits.Contains);
    }

    internal static bool ShouldContinueFurtherActionsSettlePoll(
        ArmyCompleteState[] selected,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,
        Dictionary<ulong, (int Tile, float? Mp, int StableCount)> tracker)
    {
        bool anyMoving = false;
        foreach (var prev in selected)
        {
            var cur = FieldIdentity.Army(after, prev.ArmyGuid);
            if (cur == null) continue;
            if (cur.IsLocked == true || cur.OwnCondition?.IsLockedByBattle == true) continue;
            float? mp = HumankindArena.CliHost.EnginePanelInspector.RemainingMovement(cur);
            if (cur.OwnCondition?.CanFurtherGoToAction == true)
            {
                tracker[prev.ArmyGuid] = (cur.TileIndex, mp, 0);
                anyMoving = true;
                continue;
            }
            if (cur.OwnCondition?.HasGoToAction == false || mp is <= 0.001f) continue;
            if (tracker.TryGetValue(prev.ArmyGuid, out var last) && last.Tile == cur.TileIndex &&
                ((!last.Mp.HasValue && !mp.HasValue) || (last.Mp.HasValue && mp.HasValue && Math.Abs(last.Mp.Value - mp.Value) < 0.01f)))
            {
                int nextStable = last.StableCount + 1;
                tracker[prev.ArmyGuid] = (cur.TileIndex, mp, nextStable);
                if (nextStable < 2) anyMoving = true;
            }
            else
            {
                tracker[prev.ArmyGuid] = (cur.TileIndex, mp, 0);
                anyMoving = true;
            }
        }
        return anyMoving;
    }

    private static (OrderOutcomeKind,string) ArmyReadinessEvidence(GameActionCommandDto cmd,GameActionResultDto receipt,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        bool group=cmd.ActionType=="further_actions";
        var wait=(OrderOutcomeKind.PendingOrUnverified,"The current army state is unconfirmed. Inspect the military panel before another order.");
        if (!receipt.Succeeded || IsTimeoutResult(receipt) || receipt.OrderResponse!="Valid" || receipt.PostOrderResponse!="Valid" ||
            receipt.OrderType!=(group?"OrderFurtherActions":"OrderChangeEntityAwakeState") ||
            receipt.ActionType!=cmd.ActionType || string.IsNullOrEmpty(cmd.ActionId) || cmd.ActionId!=receipt.ActionId ||
            !SameReadySelection(cmd,before) || before.Meta.BridgeVersion!=after.Meta.BridgeVersion ||
            after.Meta.SandboxFrame<=before.Meta.SandboxFrame || before.UnavailableSections.Count!=0 ||
            after.UnavailableSections.Count!=0 || !after.Meta.IsAlive)return wait;
        if(!group)
        {
            ulong id=ulong.Parse(cmd.Parameters["armyGuid"],System.Globalization.CultureInfo.InvariantCulture);
            var a=FieldIdentity.Army(after,id);
            var r=FormationRoster.Select(after,false,id);
            string observed=cmd.Parameters["awakeState"];
            if(a?.OwnCondition?.AwakeState!=observed || r==null || string.Join(",",r.Units)!=cmd.Parameters["observedRoster"])
                return wait;
            return (OrderOutcomeKind.Applied,$"Army {id} now has AwakeState={observed}. AutoExplore={a.IsAutoExplore?.ToString()??"unknown"}. HasGoToAction={a.OwnCondition.HasGoToAction?.ToString()??"unknown"}.");
        }
        var selected=ArmyReadinessOptions.Continuing(before)!;
        if (HumankindArena.CliHost.ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20))
            return CurrentContinuation(cmd,receipt,before,after,selected);
        foreach(var previous in selected)
        {
            var army=FieldIdentity.Army(after,previous.ArmyGuid);
            if(army==null)
            {
                if(!RouteArmyConsumedByOwnAction(previous,before,after))return wait;
                continue;
            }
            if(army.OwnCondition?.CanFurtherGoToAction!=false ||
                army.TileIndex==previous.TileIndex && army.OwnCondition.HasGoToAction!=false)return wait;
        }
        return (OrderOutcomeKind.Applied,$"The selected routes advanced or ended for {string.Join(",",selected.Select(a=>a.ArmyGuid))}. No end-turn order was submitted."+
            (ConsistentNativeResult(receipt)?RouteContinuation.Notice(before,after,selected):""));
    }

    // A whole-seat settlement count or union of unrelated rosters cannot identify a missing actor.
    private static (OrderOutcomeKind,string) CurrentContinuation(GameActionCommandDto cmd,GameActionResultDto receipt,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,ArmyCompleteState[] selected)
    {
        const string inspect=" Inspect view_panel(tab=\"military\") before another order. Do not resubmit automatically.";
        var a=before.Meta;var b=after.Meta;
        if (!BoundNativeChange(cmd,receipt,"OrderFurtherActions",before,after) || !ConsistentNativeResult(receipt) ||
            !IdentifiedObservation(before) || !a.IsAlive || !b.IsAlive || a.WorldSeed!=null || b.WorldSeed!=null ||
            a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid || a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires ||
            a.EmpireIndex>=a.NumberOfMajorEmpires || a.Turn<1 || a.CapturedAtUtc==default || a.CapturedAtUtc>=b.CapturedAtUtc ||
            a.SeatObservationSequence is not >0 || b.SeatObservationSequence is not >0 ||
            a.SeatObservationSequence>=b.SeatObservationSequence || !string.IsNullOrEmpty(receipt.PathResultStatus) &&
            receipt.PathResultStatus!="Success" || selected.Length==0 || !Complete(before) || !Complete(after))
            return (OrderOutcomeKind.PendingOrUnverified,"The route group or its observation is unconfirmed."+inspect);

        var missing=new List<ulong>();
        var retained=new List<string>();
        foreach(var old in selected)
        {
            if(!Current(old))missing.Add(old.ArmyGuid);
        }
        if(missing.Count>0)
            return (OrderOutcomeKind.PendingOrUnverified,
                $"Route outcomes unconfirmed for {missing.Count}/{selected.Length} selected armies. Check armyId={string.Join(",",missing.Take(6))}"+
                (missing.Count>6?" and the remaining routes.":".")+inspect+PendingReadings());
        string brief=retained.Count==0
            ? $"The selected routes advanced or ended for {string.Join(",",selected.Select(x=>x.ArmyGuid))}."
            : $"Own rosters F{a.SandboxFrame} -> F{b.SandboxFrame}. "+string.Join(" ",retained.Take(4))+
                (retained.Count>4?" Check the military panel for other armies.":"")+" Cause unconfirmed.";
        return (OrderOutcomeKind.Applied,brief+" No end-turn order was submitted."+RouteContinuation.Notice(before,after,selected));

        // This branch cannot turn a group into an applied order. Report only
        // two observed own positions per army when a single visible goal changed.
        string PendingReadings()
        {
            if(selected.Length is <2 or >6 || missing.Count!=1 || retained.Count!=0 ||
               a.BridgeVersion!="0.6.20" || a.WorldWidth<=0 || a.WorldHeight<=0 ||
               (long)a.WorldHeight*a.WorldWidth>int.MaxValue ||
               !Intact(before) || !Intact(after))return "";
            var goals=new HashSet<int>();
            var rows=new List<string>();
            bool changed=false;
            foreach(var old in selected)
            {
                if(!Clear(old) || !Roster(before,old) || !Marked(before,old) ||
                   old.OwnCondition?.HasGoToAction!=true || old.OwnCondition.CanFurtherGoToAction!=true ||
                   old.GoToDestinationTileIndex is not int goal || old.GoToDestinationTurn is not (>=0 and <int.MaxValue) ||
                   !Visible(goal) || !goals.Add(goal) || old.TileIndex==goal ||
                   FieldIdentity.Army(after,old.ArmyGuid) is not {} now || !Clear(now) ||
                   !Roster(after,now) || !SameMembers(old.Units,now) || !Marked(after,now) ||
                   now.TileIndex==old.TileIndex || now.OwnCondition?.CanFurtherGoToAction!=false ||
                   now.OwnCondition.HasGoToAction is not bool active)return "";
                string state;
                if(active)
                {
                    if(now.GoToDestinationTileIndex is not int next || now.GoToDestinationTurn is not (>=0 and <int.MaxValue) ||
                       now.TileIndex==next || now.TileIndex==goal || !Visible(next))return "";
                    bool differs=next!=goal;
                    if(differs!=(old.ArmyGuid==missing[0]) || differs && !goals.Add(next))return "";
                    changed|=differs;
                    state=differs?"GoTo active, destination differs.":"GoTo active, same destination.";
                }
                else
                {
                    if(old.ArmyGuid==missing[0] || now.GoToDestinationTileIndex!=null || now.GoToDestinationTurn!=null)return "";
                    state="GoTo inactive.";
                }
                rows.Add(FormattableString.Invariant($"Army {old.ArmyGuid} ({old.Column},{old.Row}) -> ({now.Column},{now.Row}). {state}"));
            }
            if(!changed)return "";
            string detail=FormattableString.Invariant($"\nOwn observations T{b.Turn} E{b.EmpireIndex} F{a.SandboxFrame} -> F{b.SandboxFrame}. ")+
                string.Join(" ",rows)+" Order effect and arrival remain unconfirmed.";
            return detail.Length<=512?detail:"";

            bool Visible(int tile)=>RouteDisclosure.CurrentCell(before,tile) && RouteDisclosure.CurrentCell(after,tile);
            static bool Clear(ArmyCompleteState x)=>x is {State:"Idle",IsLocked:false,IsAutoExplore:false,IsRetreating:false,
                NativeBattleIndex:null,ViewerBattleSlot:null,OwnCondition.IsLockedByBattle:false};
            static bool Intact(EmpireCompleteHumanView v)
            {
                var m=v.Military;
                if(m.ActiveBattles is not {Count:0} || m.VisibleForeignArmies==null ||
                   m.VisibleForeignArmyCount!=m.VisibleForeignArmies.Count ||
                   m.VisibleForeignArmiesTotalCount!=m.VisibleForeignArmies.Count)return false;
                var ids=new HashSet<ulong>();
                bool Members(List<UnitCompleteState> units,int count)=>count>0 && units.Count==count &&
                    units.All(u=>u?.UnitGuid is ulong id && id>0 && ids.Add(id) && !string.IsNullOrWhiteSpace(u.DefinitionName));
                return m.OwnArmies.All(x=>ids.Add(x.ArmyGuid) && x.OwnCondition?.OwnRosterVerified==true && Members(x.Units,x.UnitsTotalCount)) &&
                    m.OwnSquadrons.All(s=>s.SquadronGuid>0 && ids.Add(s.SquadronGuid) &&
                        s.OwnRosterVerified==true && Members(s.Units,s.UnitCount)) &&
                    m.VisibleForeignArmies.All(f=>f!=null && f.ArmyGuid!=0 && ids.Add(f.ArmyGuid) && f.OwnerEmpireIndex!=v.Meta.EmpireIndex);
            }
        }

        bool Current(ArmyCompleteState old)
        {
            if(old.GoToDestinationTileIndex is not int target || old.TileIndex==target ||
                !MovementCellsMatch(a,a,old,old,target) || !Roster(before,old))return false;
            var now=FieldIdentity.Army(after,old.ArmyGuid);
            if(now!=null)
                return Roster(after,now) && SameMembers(old.Units,now) &&
                    now.OwnCondition?.CanFurtherGoToAction==false &&
                    (now.OwnCondition.HasGoToAction==false && now.GoToDestinationTileIndex==null ||
                     now.OwnCondition.HasGoToAction==true && now.TileIndex!=old.TileIndex && now.GoToDestinationTileIndex==target);

            // A disappearing formation is not proof of settlement founding, loss or arrival.
            // Require a single existing own recipient at the listed destination and an exact union.
            if(after.Military?.OwnArmies is not {} rows || rows.Any(x=>x.ArmyGuid==old.ArmyGuid) ||
                after.Military.OwnSquadrons.Any(x=>x.SquadronGuid==old.ArmyGuid) ||
                after.Map?.ExploredHexTiles?.Any(x=>x==null || x.VisibilityState=="LiveVisible" &&
                    x.VisibleArmyGuid==old.ArmyGuid)!=false ||
                !Marked(before,old) || before.Military.OwnArmies.Where(x=>x.TileIndex==target).ToArray() is not [var prior] ||
                prior.OwnCondition?.HasGoToAction!=false || !Roster(before,prior) || !Marked(before,prior) ||
                FieldIdentity.Army(after,prior.ArmyGuid) is not {} next || next.TileIndex!=target ||
                rows.Count(x=>x.TileIndex==target)!=1 || !Roster(after,next) || !Marked(after,next) ||
                !SameMembers(old.Units.Concat(prior.Units),next))return false;
            retained.Add($"ArmyId={old.ArmyGuid} no longer listed. Its members are now in armyId={next.ArmyGuid} at ({next.Column},{next.Row}).");
            return true;
        }

        static bool Complete(EmpireCompleteHumanView v) =>
            v.Military?.OwnArmies is {} rows && rows.Count==v.Military.OwnArmyCount &&
            rows.Count==v.Military.OwnArmiesTotalCount &&
            rows.All(x=>x!=null && x.ArmyGuid>0 && x.OwnerEmpireIndex==v.Meta.EmpireIndex && x.Units!=null) &&
            v.Military.OwnSquadrons?.All(x=>x!=null && x.OwnerEmpireIndex==v.Meta.EmpireIndex && x.Units!=null)==true &&
            rows.Select(x=>x.ArmyGuid).Distinct().Count()==rows.Count;

        static bool SameMembers(IEnumerable<UnitCompleteState> source,ArmyCompleteState next) =>
            source.OrderBy(u=>u.UnitGuid).Select(u=>(u.UnitGuid,u.DefinitionName))
                .SequenceEqual(next.Units.OrderBy(u=>u.UnitGuid).Select(u=>(u.UnitGuid,u.DefinitionName)));

        static bool Roster(EmpireCompleteHumanView v,ArmyCompleteState army) =>
            army.OwnCondition?.OwnRosterVerified==true && army.Units?.Count==army.UnitsTotalCount &&
            MovementCellsMatch(v.Meta,v.Meta,army,army,army.TileIndex) &&
            FormationRoster.Select(v,false,army.ArmyGuid) is {} match &&
            army.Units.All(u=>!string.IsNullOrWhiteSpace(u.DefinitionName) && u.UnitGuid is ulong id &&
                !v.Military.OwnArmies.Any(x=>x.ArmyGuid==id) &&
                HumankindArena.CliHost.ViewerUnitFacts.TryLocate(v,id,out var owner,out _) && owner==army) &&
            v.Military.OwnSquadrons?.Any(s=>s!=null && (s.SquadronGuid==army.ArmyGuid ||
                s.Units?.Any(u=>u?.UnitGuid is ulong k && match.Units.Contains(k))==true))==false;

        static bool Marked(EmpireCompleteHumanView v,ArmyCompleteState army) =>
            RouteDisclosure.CurrentCell(v,army.TileIndex) &&
            FieldIdentity.Visible(v,army.TileIndex)?.VisibleArmyGuid==army.ArmyGuid &&
            v.Map.ExploredHexTiles.Count(x=>x.VisibilityState=="LiveVisible" && x.VisibleArmyGuid==army.ArmyGuid)==1 &&
            v.Military.OwnArmies.Count(x=>x.TileIndex==army.TileIndex)==1 &&
            v.Military.VisibleForeignArmies?.Any(x=>x?.TileIndex==army.TileIndex)==false;
    }
}
