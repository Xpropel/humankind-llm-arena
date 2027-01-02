using HumankindArena.Contracts;
using System.Globalization;
using System.Text;

namespace HumankindArena.CliHost;

internal static class RetainedBattleResults
{
    private static IEnumerable<RetainedBattleResult> Rows(EmpireCompleteHumanView view)
    {
        if (view?.Military?.RetainedBattleResults?.Count is not >0 || !BattleResultHistory.Safe(view))yield break;
        var live=ParticipantAftermath.Recent(view).Select(x=>x.Id).ToHashSet();
        foreach (var row in view.Military.RetainedBattleResults.OrderBy(r=>r.NotificationId))
            if (!live.Contains(row.BattleGuid))yield return row;
    }

    private static string Label(RetainedBattleResult row)
    {
        if (row.VictoryType=="None" && row.GroupResult is "Victory" or "Defeat" or "Draw" or "None")
            return $"outcome unconfirmed (native {row.GroupResult}, None)";
        return ParticipantAftermath.DescribeUnlinkedOutcome(row.GroupResult,row.VictoryType);
    }

    private static string PinStatus(EmpireCompleteHumanView view, ulong battleGuid) =>
        PlayerMissionReports.Pending(view).Any(a => a.ResultBattleGuid == battleGuid && a.Action == BattlePin.Action)
            ? "pending" : "not_pending_in_current_view";

    internal static string FormatSiegeCitySeparation(EmpireCompleteHumanView? view, bool wasSiege, ulong battleGuid)
    {
        if (!wasSiege || view == null) return string.Empty;
        string seatSeq = view.Meta?.SeatObservationSequence is long sq ? $"SeatObsSeq={sq}; " : string.Empty;
        string snap = $"{seatSeq}Snapshot=T{view.Meta?.Turn}/F{view.Meta?.SandboxFrame}";
        var linked = battleGuid == 0 ? null : LiveMapDatabase.GetSafeActiveSieges(view)
            .FirstOrDefault(s => s != null && s.BattleGuid == battleGuid && s.SettlementGuid != 0);
        if (linked == null)
            return $" [CityOutcome=unlinked_no_native_city_ref; CityControl=inspect_cities_panel; SiegeStage=separate; Owner/Occupier/Militia/OwnershipChange=unconfirmed_by_battle_report; {snap}]";
        var ownCity = view.Settlements?.FirstOrDefault(c => c != null && c.SettlementGuid == linked.SettlementGuid);
        string owner = ownCity != null ? $"E{view.Meta!.EmpireIndex}" : (linked.DefenderEmpireIndex >= 0 ? $"E{linked.DefenderEmpireIndex}(siege_defender)" : "unknown");
        string orig = linked.OriginalOwnerEmpireIndex >= 0 ? $"E{linked.OriginalOwnerEmpireIndex}" : "unknown";
        string status = ownCity != null && !string.IsNullOrWhiteSpace(ownCity.Status) ? ownCity.Status : "unknown";
        string militia = ownCity != null ? ownCity.MilitiaCount.ToString(CultureInfo.InvariantCulture) :
            (linked.CurrentMilitiaCount?.ToString(CultureInfo.InvariantCulture) ?? linked.MilitiaUnitsCount?.ToString(CultureInfo.InvariantCulture) ?? "unknown");
        string siegeStage = string.IsNullOrWhiteSpace(linked.SiegeState) ? "ActiveSiege" : linked.SiegeState;
        string besieger = linked.BesiegerEmpireIndex >= 0 ? $"E{linked.BesiegerEmpireIndex}" : "unknown";
        return $" [LinkedCity={linked.SettlementGuid}; SiegeStage={siegeStage}; Besieger={besieger}; Owner={owner}; OriginalOwner={orig}; Status={status}; Militia={militia}; OwnershipChange=not_proven_by_battle_report; {snap}]";
    }

    private static string Summary(EmpireCompleteHumanView view, RetainedBattleResult row)
    {
        string losses=row.OwnUnits==null?"unknown":row.OwnUnits.Count(u=>u.IsDead==true).ToString(CultureInfo.InvariantCulture);
        return $"Battle {row.BattleGuid} closed | {Label(row)}, role={row.OwnGroupRole}, rounds={row.NumberOfRounds}, siege={row.WasSiege}, "+
            $"your losses={losses}/{row.NumberOfOwnUnits}. Your report #{row.NotificationId} observed at T{row.ObservedAtTurn} frame {row.ObservedAtFrame}. [Source=ArchivedAftermath; AckPin={PinStatus(view, row.BattleGuid)}]"+
            FormatSiegeCitySeparation(view, row.WasSiege == true, row.BattleGuid);
    }

    internal static void Append(StringBuilder sb,EmpireCompleteHumanView view,bool brief)
    {
        var rows=Rows(view).ToArray();
        if (brief && rows.Length>0)
        {
            sb.AppendLine("- Previous turn battle reports in military. "+string.Join(", ",rows.Select(r=>$"battle:{r.BattleGuid} {Label(r)}")));
            return;
        }
        foreach (var r in rows)sb.AppendLine("- "+Summary(view, r));
    }

    internal static string? Detail(EmpireCompleteHumanView view,ulong id)
    {
        var r=Rows(view).SingleOrDefault(r=>r.BattleGuid==id);
        if (r==null)return null;
        var sb=new StringBuilder(Summary(view, r));
        sb.AppendLine(" Historical report. No active command.");
        if (r.OwnUnits!=null)
            foreach (var unit in r.OwnUnits)
                sb.AppendLine($"- Your unit {unit.UnitGuid}, health " +
                    (unit.HealthRatioBefore?.ToString(CultureInfo.InvariantCulture)??"unknown")+" → "+
                    unit.HealthRatioAfter?.ToString(CultureInfo.InvariantCulture)+$", dead={unit.IsDead}");
        return sb.ToString();
    }
}
