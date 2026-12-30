using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// ArmyInfo summarizes the status already applied to the army. Exposed
// unit properties can be nonzero even while the army is still on land.
public static class OwnSeaReadout
{
    private static string Timer(int? n)=>n is >=0 and <int.MaxValue?n.Value.ToString(CultureInfo.InvariantCulture):"unknown";
    private static string Ratio(float? n)=>n is float v && float.IsFinite(v) && v>=0 ?
        v.ToString("R",CultureInfo.InvariantCulture):"unknown";

    internal static string Afloat(EmpireCompleteHumanView? view,ArmyCompleteState army)
    {
        if (!army.IsOnWater)return "";
        bool current=ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20);
        var tile=view?.Map?.ExploredHexTiles?.FirstOrDefault(h=>h?.TileIndex==army.TileIndex);
        bool coastal=tile!=null && tile.IsWater && (tile.MovementType=="ShallowWater" || tile.TerrainType=="TerrainType_CoastalWater");
        if (!current)return coastal ? ", OnShallowWater (Safe, IsLostAtSea=`False`)" : ", OnWater, IsLostAtSea=`False`";
        // Water and the risk capability are formation facts. The applied state
        // comes from a separate, optional ArmyInfo row.
        string water=coastal && tile!.VisibilityState=="LiveVisible" && tile.VisibleArmyGuid==army.ArmyGuid &&
            army.ArmyGuid!=0 && tile.Column==army.Column && tile.Row==army.Row ? "OnShallowWater":"OnWater";
        return $", {water}, IsLostAtSea=`{army.IsLostAtSea?.ToString()??"unknown"}`";
    }

    internal static string Warning(EmpireCompleteHumanView v,TurnNotificationDto n)
    {
        const string missing=" (Warning recorded. Current IsLostAtSea=unknown. Check military.)";
        // Join an old warning to a current status only through its own explicit asset.
        // Neither a past tile nor the current occupant establishes this identity.
        if (!SocietyVisibility.BoundNotice(v.Meta,n) || v.Meta.SandboxFrame<0 || v.Meta.SeatObservationSequence is not >0 ||
            v.Meta.WorldSeed.HasValue || string.IsNullOrEmpty(v.Meta.GameId) || string.IsNullOrEmpty(v.Meta.LoadId) ||
            v.UnavailableSections is not {Count:0} || n.Status is not ("Read" or "None") ||
            string.IsNullOrEmpty(n.Flags) || n.Flags.Contains("Obsolete",StringComparison.Ordinal) ||
            n.PayloadComplete!=true || n.Fields==null || n.Payload==null ||
            !n.Fields.TryGetValue("ArmyGUID",out string? text) || !n.Payload.TryGetValue("ArmyGUID",out object? raw) ||
            !ulong.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
            id==0 || text!=id.ToString(CultureInfo.InvariantCulture) ||
            !(raw is ulong direct && direct==id || raw is System.Text.Json.JsonElement json &&
              json.ValueKind==System.Text.Json.JsonValueKind.Number && json.TryGetUInt64(out var wire) && wire==id) ||
            v.EventsAndNotifications?.RecentNotifications?.Where(x=>x?.NotificationId==n.NotificationId)
                .Take(2).ToArray() is not [var same] || !ReferenceEquals(n,same) ||
            FieldIdentity.Army(v,id) is not {OwnCondition.OwnRosterVerified:true,IsLostAtSea:bool active,
                Units:{Count:>0} units} a || a.UnitsTotalCount!=units.Count ||
            units.Any(x=>x?.UnitGuid is not >0) || units.Select(x=>x.UnitGuid).Distinct().Count()!=units.Count ||
            v.Military.OwnArmies.Any(other=>other!=a && (other?.Units==null ||
                other.Units.Any(u=>u==null || units.Any(x=>x.UnitGuid==u.UnitGuid)))))return missing;
        return $" (Warning recorded. F{v.Meta.SandboxFrame} IsLostAtSea={active}. "+
            (active?"Check current damage and timer in military.)":"Crossing safety unconfirmed.)");
    }

    public static string Describe(EmpireCompleteHumanView? v,ArmyCompleteState? a,bool compact=false)
    {
        if(v?.Meta is not {Turn:>0,SandboxFrame:>=0,EmpireIndex:>=0,WorldSeed:null,SeatObservationSequence:>0} m ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections is not {Count:0} || !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) ||
            a?.ArmyGuid is not >0 || a.OwnerEmpireIndex!=m.EmpireIndex || !a.CanLostAtSea && a.IsLostAtSea!=true ||
            a.OwnCondition?.OwnRosterVerified!=true || a.Units is not {Count:>0} units || a.UnitsTotalCount!=units.Count ||
            v.Military?.OwnArmies is not {} roster || roster.Any(z=>z==null) ||
            roster.Where(z=>z.ArmyGuid==a.ArmyGuid).Take(2).ToArray() is not [var owner] || !ReferenceEquals(owner,a) ||
            units.Any(u=>u?.UnitGuid is not >0) || units.Select(u=>u.UnitGuid).Distinct().Count()!=units.Count ||
            roster.Any(z=>z!=a && (z.Units==null || z.Units.Any(u=>u==null || units.Any(x=>x.UnitGuid==u.UnitGuid)))))return "";
        string trigger=a.IsLostAtSea?.ToString()??"unknown";
        string header=$"Sea risk F{m.SandboxFrame} | IsLostAtSea={trigger} | current army LostAtSeaDamageRatio={Ratio(a.LostAtSeaDamageRatio)}"+
            $" | TurnsBeforeDyingInDeepWater={Timer(a.TurnsBeforeDyingInDeepWater)}";
        string values=string.Join(", ",units.Select(u=>$"{u.UnitGuid}={Ratio(u.OwnCondition?.LostAtSeaDamageRatio)}/{Timer(u.OwnCondition?.TurnsBeforeDyingInDeepWater)}"));
        string detail=$" | Unit ID=damage ratio/timer (if affected) {values}.";
        string rule=" Timer 0 means no spare damage ticks at current values. It does not mean the unit is already lost.";
        return header+detail+(compact?
            " Army value alone cannot predict a crossing.":
            " Unit ratios are fractions of max HP per damage tick (1 means 100%). Ending at high sea can apply the status. "+
            "A zero current army ratio cannot establish a safe crossing.")+
            (a.TurnsBeforeDyingInDeepWater==0 || units.Any(u=>u.OwnCondition?.TurnsBeforeDyingInDeepWater==0)?rule:"");
    }
}