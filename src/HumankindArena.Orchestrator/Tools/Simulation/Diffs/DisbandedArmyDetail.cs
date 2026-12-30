using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Called only after the order event and both rosters prove the army was
    // disbanded. Population cost is a member property, not a city transfer.
    internal static string DisbandedArmyDetail(EmpireCompleteHumanView a,EmpireCompleteHumanView b,
        GameActionCommandDto command,GameActionResultDto ticket,int viewer)
    {
        if(a?.Meta==null || b?.Meta==null || a.Meta.EmpireIndex!=viewer || viewer<0 ||
            !a.Meta.IsAlive || !b.Meta.IsAlive || !IdentifiedObservation(a) || !IdentifiedObservation(b) ||
            !PlayerViewBoundary.SameFrameScope(a,b) || a.Meta.WorldSeed.HasValue || b.Meta.WorldSeed.HasValue ||
            a.Meta.EmpireGuid==0 || a.Meta.EmpireGuid!=b.Meta.EmpireGuid ||
            a.Meta.BridgeVersion!="0.6.20" || b.Meta.BridgeVersion!=a.Meta.BridgeVersion ||
            a.Meta.SeatObservationSequence is not >0 || b.Meta.SeatObservationSequence is not >0 ||
            a.Meta.SeatObservationSequence>=b.Meta.SeatObservationSequence || a.Meta.CapturedAtUtc==default ||
            a.Meta.CapturedAtUtc>=b.Meta.CapturedAtUtc || a.Meta.SandboxFrame>=b.Meta.SandboxFrame ||
            a.UnavailableSections is not {Count:0} || b.UnavailableSections is not {Count:0} ||
            command?.ActionType!="disband_units" || command.Parameters is not {Count:2} ||
            ticket?.ObservedDisband is not {UnitsBefore:>=2 and <=256,ReleaseType:"Disbanded",UnitsRemaining:null} release ||
            !PlayerViewBoundary.MatchesDisband(viewer,a.Meta.Turn,command,ticket) || !ConsistentNativeResult(ticket) ||
            release.RemovedUnitGuids?.Length!=release.UnitsBefore || release.ArmyGuid==0 ||
            release.GameId!=a.Meta.GameId || release.LoadId!=a.Meta.LoadId ||
            command.Parameters.GetValueOrDefault("entityGuid")!=release.ArmyGuid.ToString(CultureInfo.InvariantCulture) ||
            FieldIdentity.Army(a,release.ArmyGuid) is not {} army || army.TileIndex!=release.TileIndex ||
            army.IsLocked!=false || army.IsMercenary || army.OwnCondition?.OwnRosterVerified!=true ||
            army.UnitsTotalCount!=release.UnitsBefore || army.Units?.Count!=release.UnitsBefore ||
            b.Military?.OwnArmies==null || b.Military.OwnSquadrons==null)return "";
        var ids=release.RemovedUnitGuids.Order().ToArray();
        if(ids[0]==0 || ids.Contains(release.ArmyGuid) || ids.Distinct().Count()!=ids.Length ||
            army.Units.Any(u=>u==null || !u.UnitGuid.HasValue) ||
            !army.Units.Select(u=>u.UnitGuid!.Value).Order().SequenceEqual(ids) ||
            !ulong.TryParse(command.Parameters.GetValueOrDefault("entityGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var parsed) ||
            parsed!=army.ArmyGuid || command.Parameters.GetValueOrDefault("unitGuids") is not string csv ||
            !csv.Split(',').Order(StringComparer.Ordinal).SequenceEqual(ids.Select(n=>n.ToString(CultureInfo.InvariantCulture)).Order(StringComparer.Ordinal)) ||
            b.Military.OwnArmies.Any(z=>z==null || z.ArmyGuid==army.ArmyGuid || z.OwnerEmpireIndex!=viewer ||
                z.Units==null || z.UnitsTotalCount!=z.Units.Count || z.Units.Any(u=>u?.UnitGuid is not ulong k || k==0 || ids.Contains(k))) ||
            b.Military.OwnSquadrons.Any(z=>z==null || z.OwnerEmpireIndex!=viewer || z.Units==null ||
                z.Units.Any(u=>u?.UnitGuid is not ulong k || k==0 || ids.Contains(k))))return "";
        string result=" Removed unit IDs ["+string.Join(", ",ids.Select(n=>n.ToString(CultureInfo.InvariantCulture)))+"].";
        if(a.Economy?.FixedPointScale is not >0 || b.Economy?.FixedPointScale!=a.Economy.FixedPointScale)return result;
        int scale=a.Economy.FixedPointScale.Value;
        bool Exact(float? displayed,decimal d)=>d>int.MinValue/(decimal)scale && d<int.MaxValue/(decimal)scale &&
            decimal.Truncate(d*scale)==d*scale && BalanceReading.Consistent(displayed,d);
        int pop=0;decimal fee=0;
        foreach(var unit in army.Units){
            if(unit.PopCost is not int population || population<0 || population>10000 ||
               unit.UpkeepExact is not decimal price || price<0 || !Exact(unit.Upkeep,price))return result;
            pop+=population;fee+=price;
        }
        if(army.UpkeepExact!=fee || !Exact(army.Upkeep,fee))return result;
        result+=FormattableString.Invariant($" Their listed upkeep was {fee:G29} per turn and population cost was {pop}. No city population change is inferred.");
        var p=a.Economy;var q=b.Economy;
        if(p.UnitCollectionUpkeepExact is not decimal start || start>0 || !Exact(p.UnitCollectionUpkeep,start) ||
            q.UnitCollectionUpkeepExact is not decimal end || end>0 || !Exact(q.UnitCollectionUpkeep,end) ||
            p.MoneyNetExact is not decimal from || !Exact(p.MoneyNet,from) ||
            q.MoneyNetExact is not decimal to || !Exact(q.MoneyNet,to))return result;
        return result+FormattableString.Invariant($" F{a.Meta.SandboxFrame} to F{b.Meta.SandboxFrame} observations. Unit upkeep expense {-start:G29} to {-end:G29} per turn. Net money {from:G29} to {to:G29} per turn. Other changes during these frames can affect the totals.");
    }
}
