using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // In simultaneous turns, unrelated units may also be recruited or lost.
    // Require both affected rosters and bind them to this order's selected IDs.
    private static (OrderOutcomeKind,string) TransferEvidence(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after)
    {
        var pending=(OrderOutcomeKind.PendingOrUnverified,
            "Selected unit transfer unconfirmed. Inspect both army rosters. Do not resubmit automatically.");
        bool split=cmd.ActionType=="split_army";
        var p=cmd.Parameters;
        bool current=ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20);
        if (current && (!IdentifiedObservation(before) || !ConsistentNativeResult(ticket)))return pending;
        if (!ticket.Succeeded || IsTimeoutResult(ticket) || ticket.OrderType!=(split?"OrderSplitArmy":"OrderTransferUnits") ||
            ticket.OrderResponse!="Valid" || ticket.PostOrderResponse!="Valid" || ticket.ActionType!=cmd.ActionType ||
            string.IsNullOrWhiteSpace(cmd.ActionId) || ticket.ActionId!=cmd.ActionId ||
            before.UnavailableSections.Count!=0 || after.UnavailableSections.Count!=0 ||
            before.Meta.BridgeVersion!=after.Meta.BridgeVersion || after.Meta.SandboxFrame<=before.Meta.SandboxFrame ||
            CheckMovementSelection(before,p,cmd.ActionType)!=null ||
            !ulong.TryParse(p.GetValueOrDefault(split?"armyGuid":"sourceArmyGuid"),out ulong source) ||
            !FieldOperationRules.TryUnits(p.GetValueOrDefault("unitGuids"),out var selected))return pending;

        HashSet<ulong>? Roster(EmpireCompleteHumanView view,ulong id)
        {
            var army=FieldOperationRules.Army(view,id);
            if (army?.Units==null || army.Units.Count!=army.UnitsTotalCount ||
                army.OwnCondition?.OwnRosterVerified==false ||
                current && (army.OwnCondition?.OwnRosterVerified!=true ||
                 !MovementCellsMatch(view.Meta,view.Meta,army,army,army.TileIndex)))return null;
            var ids=new HashSet<ulong>();
            foreach (var unit in army.Units)
            {
                if (unit?.UnitGuid is not ulong guid || !ids.Add(guid) ||
                    !ViewerUnitFacts.TryLocate(view,guid,out var owner,out _) || owner!=army)return null;
            }
            if (view.Military.OwnSquadrons?.Any(s=>s!=null && (s.SquadronGuid==id ||
                s.Units?.Any(u=>u?.UnitGuid is ulong key && ids.Contains(key))==true))==true)return null;
            return ids;
        }
        var remaining=Roster(before,source);
        if (remaining==null || !remaining.IsSupersetOf(selected))return pending;
        remaining.ExceptWith(selected);
        if (remaining.Count==0)
        {
            if (after.Military.OwnArmies.Any(a=>a.ArmyGuid==source))return pending;
        }
        else if (Roster(after,source)?.SetEquals(remaining)!=true)return pending;

        if (!ViewerUnitFacts.TryLocate(after,selected[0],out var destination,out _))return pending;
        ulong receiver=destination.ArmyGuid;
        var received=Roster(after,receiver);
        if (received==null || receiver==source)return pending;
        if (split)
        {
            if (!int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int tile) ||
                destination.TileIndex!=tile || before.Military.OwnArmies.Any(a=>a.ArmyGuid==receiver))return pending;
            if (!received.SetEquals(selected))
            {
                // Exact placement of the selection and an exact split receipt
                // are separate facts. Extra members may have another cause.
                if (received.IsSupersetOf(selected) &&
                    ArmyTransferObservation.Select(after,cmd,before) is {ReceiverListedAtInput:false,Receiver:{} seen} &&
                    seen.ArmyGuid==receiver)
                    return (OrderOutcomeKind.PendingOrUnverified,
                        $"Selected units are together in your army {receiver} at ({destination.Column},{destination.Row}) " +
                        $"with {seen.Members.Length-selected.Length} other unit(s). Split effect unverified. " +
                        "Inspect both rosters. Do not resubmit automatically.");
                return pending;
            }
        }
        else
        {
            if (!ulong.TryParse(p.GetValueOrDefault("targetArmyGuid"),out var intended) || receiver!=intended ||
                Roster(before,intended) is not {} original)return pending;
            var expected=new HashSet<ulong>(original);
            expected.UnionWith(selected);
            if (!received.SetEquals(expected))
            {
                // DepartmentOfDefense::ProcessOrderTransferUnits calls AddGrowthToNomadicArmy(target, source.GrowthStock)
                // when the source army is emptied into a nomadic target, which can spawn new nomadic unit(s).
                var targetBefore=FieldOperationRules.Army(before,intended);
                if (remaining.Count!=0 || targetBefore?.IsNomadic!=true || !destination.IsNomadic ||
                    !received.IsSupersetOf(expected) || !VerifiedNomadicGrowthExtras(before,destination,received,expected))
                    return pending;
            }
        }
        return (OrderOutcomeKind.Applied,
            $"Army {source} transferred [{string.Join(",",selected)}] to {(split?"new ":"")}army {receiver} "+
            $"at ({destination.Column},{destination.Row}). Current unit counts {remaining.Count} and {received.Count}.");
    }

    private static bool VerifiedNomadicGrowthExtras(EmpireCompleteHumanView before, ArmyCompleteState destination,
        HashSet<ulong> received, HashSet<ulong> expected)
    {
        if (before.Military?.OwnArmies==null)return false;
        var priorGuids=new HashSet<ulong>();
        foreach (var army in before.Military.OwnArmies)
        {
            if (army?.Units==null || army.Units.Count!=army.UnitsTotalCount ||
                army.OwnCondition?.OwnRosterVerified==false)return false;
            foreach (var u in army.Units)
            {
                if (u?.UnitGuid is not ulong guid || guid==0 || !priorGuids.Add(guid))return false;
            }
        }
        if (before.Military.OwnSquadrons!=null)
        {
            foreach (var sq in before.Military.OwnSquadrons)
            {
                if (sq?.Units==null)continue;
                foreach (var u in sq.Units)
                {
                    if (u?.UnitGuid is ulong guid && guid!=0)priorGuids.Add(guid);
                }
            }
        }
        bool anyExtra=false;
        foreach (ulong uid in received)
        {
            if (expected.Contains(uid))continue;
            anyExtra=true;
            if (uid==0 || priorGuids.Contains(uid) ||
                destination.Units.Count(u=>u?.UnitGuid==uid)!=1)return false;
        }
        return anyExtra;
    }
    // The removal event proves the selected member. The economic observations share a time window only.
    private static string SingleDisbandDetail(EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong id)
    {
        if (!PlayerViewBoundary.SameFrameScope(before,after) ||
            before.Meta.SeatObservationSequence is not >0 ||
            after.Meta.SeatObservationSequence is not >0 ||
            before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence ||
            before.Military.OwnArmies.Where(a=>a?.ArmyGuid==id).ToArray() is not [var source] ||
            source.Units?.ToArray() is not [var member] || member?.UnitGuid is not ulong unit ||
            member.PopCost is not (>=0 and <=10000) ||
            member.UpkeepExact is not decimal fee || fee<0 || fee>int.MaxValue ||
            source.UpkeepExact!=fee || !BalanceReading.Consistent(member.Upkeep,fee) ||
            !BalanceReading.Consistent(source.Upkeep,fee))return "";
        var first=before.Economy;var last=after.Economy;
        if (first?.FixedPointScale is not >0 || first.FixedPointScale!=last?.FixedPointScale ||
            first.UnitCollectionUpkeepExact is not decimal cost || last.UnitCollectionUpkeepExact is not decimal current ||
            cost is <int.MinValue or >0 || current is <int.MinValue or >0 ||
            !BalanceReading.Consistent(first.UnitCollectionUpkeep,cost) ||
            !BalanceReading.Consistent(last.UnitCollectionUpkeep,current) ||
            first.MoneyNetExact is not decimal previous || last.MoneyNetExact is not decimal net ||
            !BalanceReading.Consistent(first.MoneyNet,previous) || !BalanceReading.Consistent(last.MoneyNet,net))return "";
        string text=FormattableString.Invariant($" Unit {unit} had upkeep {fee:G29} per turn and population cost {member.PopCost}.");
        text+=FormattableString.Invariant($" F{before.Meta.SandboxFrame} to F{after.Meta.SandboxFrame} observations. Unit upkeep expense {-cost:G29} to {-current:G29} per turn. Net money {previous:G29} to {net:G29} per turn.");
        int territory=source.TerritoryIndex;
        if (territory>=0 && before.Settlements?.Where(x=>x!=null && x.MainTerritoryIndex==territory).ToArray() is [var old] &&
            after.Settlements?.Where(x=>x!=null && x.MainTerritoryIndex==territory).ToArray() is [var now] &&
            old.SettlementGuid>0 && old.SettlementGuid==now.SettlementGuid && old.Status=="City" && now.Status=="City" &&
            old.CityFlags=="None" && now.CityFlags=="None" && old.TileIndex>=0 && old.TileIndex==now.TileIndex &&
            old.Population is float a && now.Population is float b && a>=0 && b>=0 && a<=int.MaxValue &&
            b<=int.MaxValue && MathF.Truncate(a)==a && MathF.Truncate(b)==b)
            text+=FormattableString.Invariant($" City {old.SettlementGuid} population {a:0} to {b:0}.");
        return text+" Other changes during these frames can affect the totals.";
    }

    // A transfer, lost battle or incomplete snapshot can remove the same
    // formation. Require the native removal and an independent own-roster update.
    private static (OrderOutcomeKind,string)? RosterEvidence(int me, GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if (cmd.ActionType is not ("disband_units" or "disband_air_units"))return null;
        var wait=(OrderOutcomeKind.PendingOrUnverified,
            "Disbanding is unconfirmed. Inspect the current military roster before issuing another order.");
        if (!PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) ||
            !PlayerViewBoundary.MatchesDisband(me,before.Meta.Turn,cmd,ticket) ||
            before.Meta.BridgeVersion!=after.Meta.BridgeVersion || after.Meta.SandboxFrame<=before.Meta.SandboxFrame ||
            before.UnavailableSections.Count!=0 || after.UnavailableSections.Count!=0 ||
            !before.Meta.IsAlive || !after.Meta.IsAlive)return wait;
        var r=ticket.ObservedDisband;
        if (cmd.ActionType=="disband_air_units")
        {
            if (r.SquadronGuid is not ulong squadron || r.GameId!=before.Meta.GameId || r.LoadId!=before.Meta.LoadId ||
                FormationRoster.AirDisbandSource(before,squadron) is not {} source || source.Tile!=r.TileIndex ||
                source.Units.Length!=r.UnitsBefore || !r.RemovedUnitGuids.All(source.Units.Contains) ||
                after.Military?.OwnArmies==null || after.Military.OwnSquadrons==null)return wait;
            var left=source.Units.Except(r.RemovedUnitGuids).ToArray();
            // Every removed ID must be absent from both own rosters. A transfer,
            // a duplicated survivor or an incomplete formation proves nothing.
            if (after.Military.OwnArmies.Any(a=>a==null || a.OwnerEmpireIndex!=me || a.ArmyGuid==squadron ||
                a.Units==null || a.UnitsTotalCount!=a.Units.Count ||
                a.Units.Any(u=>u?.UnitGuid is not ulong key || key==0 || source.Units.Contains(key))))return wait;
            foreach (var s in after.Military.OwnSquadrons)
            {
                if (s==null || FormationRoster.Select(after,true,s.SquadronGuid) is not {} current ||
                    s.SquadronGuid!=squadron && current.Units.Intersect(source.Units).Any())return wait;
            }
            if (left.Length==0)
            {
                if (after.Military.OwnSquadrons.Any(s=>s.SquadronGuid==squadron))return wait;
                return (OrderOutcomeKind.Applied,$"Verified removal of all {source.Units.Length} selected unit(s) from squadron {squadron}.");
            }
            var remaining=FormationRoster.Select(after,true,squadron);
            if (remaining==null || remaining.Tile!=source.Tile || !left.SequenceEqual(remaining.Units))return wait;
            return (OrderOutcomeKind.Applied,$"Verified removal of {r.RemovedUnitGuids.Length} unit(s) from squadron {squadron}. "+
                $"Remaining unit IDs [{string.Join(", ",left)}].");
        }
        ulong id=r.ArmyGuid;
        if (r.LoadId!=before.Meta.LoadId || r.GameId!=before.Meta.GameId ||
            FieldIdentity.Army(before,id) is not {} prior || prior.TileIndex!=r.TileIndex || prior.IsLocked!=false ||
            cmd.ActionType=="disband_units" && prior.IsMercenary || prior.Units==null ||
            prior.UnitsTotalCount!=prior.Units.Count || prior.Units.Count!=r.UnitsBefore)return wait;
        var original=new HashSet<ulong>();
        foreach (var unit in prior.Units)
            if (unit?.UnitGuid is not ulong key || key==0 || !original.Add(key) ||
                !ViewerUnitFacts.TryLocate(before,key,out var army,out var member) || army!=prior || member!=unit)return wait;
        var removed=r.RemovedUnitGuids.ToHashSet();
        if (!original.IsSupersetOf(removed) || before.Military.OwnSquadrons==null ||
            before.Military.OwnSquadrons.Any(s=>s?.Units==null || s.Units.Any(u=>u?.UnitGuid is ulong x && original.Contains(x))))return wait;
        var rows=after.Military?.OwnArmies;
        if (rows==null || after.Military?.OwnSquadrons==null ||
            rows.Any(a=>a==null || a.OwnerEmpireIndex!=me || a.Units==null || a.UnitsTotalCount!=a.Units.Count ||
                a.Units.Any(u=>u?.UnitGuid is not ulong key || key==0 || removed.Contains(key))) ||
            after.Military.OwnSquadrons.Any(s=>s==null || s.OwnerEmpireIndex!=me || s.Units==null ||
                s.Units.Any(u=>u?.UnitGuid is not ulong key || key==0 || original.Contains(key))))return wait;
        original.ExceptWith(removed);
        if (original.Count==0)
        {
            if (rows.Any(a=>a.ArmyGuid==id) || r.ReleaseType!="Disbanded")return wait;
            return (OrderOutcomeKind.Applied,$"Verified removal of {removed.Count} unit(s). Army {id} was disbanded."+
                (removed.Count==1?SingleDisbandDetail(before,after,id):DisbandedArmyDetail(before,after,cmd,ticket,me)));
        }
        var next=FieldIdentity.Army(after,id);
        if (next==null || next.TileIndex!=prior.TileIndex || next.Units.Count!=r.UnitsRemaining ||
            original.Any(key=>!ViewerUnitFacts.TryLocate(after,key,out var owner,out _) || owner!=next))return wait;
        return (OrderOutcomeKind.Applied,$"Verified removal of {removed.Count} unit(s) from army {id}. "+
            $"Remaining in this army {next.Units.Count}.");
    }
}
