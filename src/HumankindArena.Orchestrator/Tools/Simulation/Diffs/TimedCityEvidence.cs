using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A debit alone cannot identify the city or the effect. Running statuses can be
    // extended, so compare the actual application stamp as well as the duration.
    private static (OrderOutcomeKind Outcome,string Feedback) TimedCityEvidence(
        string op, GameActionCommandDto cmd, GameActionResultDto result,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after)
    {
        if (IsTimeoutResult(result))
            return (OrderOutcomeKind.PendingOrUnverified,FormatTimeoutPending(cmd,result));
        if (!result.Succeeded)
            return (OrderOutcomeKind.Failed,FormatHardFailure(cmd,result));
        ulong.TryParse(cmd.Parameters.GetValueOrDefault("settlementGuid"),out var id);
        var initial=before.Settlements.FirstOrDefault(s=>id!=0 && s.SettlementGuid==id);
        var city=after.Settlements.FirstOrDefault(s=>s.SettlementGuid==id);
        string name=initial==null ? "" : CityActionQuote.For(initial,op)?.StatusDefinitionName??"";
        string pending=$"PENDING [Unverified]: `{op}` was submitted. Waiting for status evidence on cityId=`{id}`. Do not resubmit. Check for "+
            (string.IsNullOrWhiteSpace(name)?"a new timed effect.":$"`{name}`.");
        if (initial==null || city==null || string.IsNullOrWhiteSpace(name) ||
            after.Meta.SandboxFrame<=before.Meta.SandboxFrame || before.Meta.Turn!=after.Meta.Turn)
            return (OrderOutcomeKind.PendingOrUnverified,pending);
        bool Matches(ActiveStatusDto st)=>EnginePanelInspector.IsStatusCurrentlyActive(st) &&
            string.Equals(st.DefinitionName,name,StringComparison.Ordinal);
        var old=(initial.ActiveStatuses??new()).Where(Matches).ToList();
        var st=(city.ActiveStatuses??new()).FirstOrDefault(x=>Matches(x) && x.RemainingTurns>0 &&
            x.TurnWhenApplied==after.Meta.Turn &&
            !old.Any(prior=>prior.TurnWhenApplied>=x.TurnWhenApplied && prior.RemainingTurns>=x.RemainingTurns));
        if (st==null)
            return (OrderOutcomeKind.PendingOrUnverified,pending);

        var changes=new List<string>();
        string duration=st.InitialDuration>0?$"{st.RemainingTurns}/{st.InitialDuration}t":$"{st.RemainingTurns}t";
        string eventName=old.Count==0?"GainedStatus":"RenewedStatus";
        changes.Add($"{eventName}=[`{name}` ({duration})]");
        if ((BalanceReading.Money(after.Economy)-BalanceReading.Money(before.Economy)) is <0 or >0)
            changes.Add($"Money=`{before.Economy.MoneyStock:0.0##} -> {after.Economy.MoneyStock:0.0##}`");
        if ((BalanceReading.Influence(after.Economy)-BalanceReading.Influence(before.Economy)) is <0 or >0)
            changes.Add($"Influence=`{before.Economy.InfluenceStock:0.0##} -> {after.Economy.InfluenceStock:0.0##}`");
        if (CityReadings.Changed(CityReadings.Population(initial),CityReadings.Population(city)))
            changes.Add($"Pop=`{initial.Population:F0} -> {city.Population:F0}`");
        if (CityReadings.Changed(CityReadings.Faith(initial),CityReadings.Faith(city)))
            changes.Add($"Faith=`{CityReadings.Signed(CityReadings.Faith(initial))} -> {CityReadings.Signed(CityReadings.Faith(city))}/t`");
        if (CityReadings.Changed(CityReadings.Money(initial),CityReadings.Money(city)))
            changes.Add($"CityMoney=`{CityReadings.Signed(CityReadings.Money(initial))} -> {CityReadings.Signed(CityReadings.Money(city))}/t`");
        changes.Add($"Stability target=`{CityReadings.Text(CityReadings.Target(initial))}% -> {CityReadings.Text(CityReadings.Target(city))}%`");
        string observed=op=="procession" ? ProcessionFaith(cmd,result,before,after,initial,city,st):"";
        var note=observed.Length==0 && op=="procession" && CityReadings.Target(initial) is decimal target && target==CityReadings.Target(city) &&
            CityReadings.Faith(initial) is decimal faith && faith==CityReadings.Faith(city)
            ? EnginePanelInspector.FormatProcessionZeroFollowerWarning(after,city,true) : "";
        // A stable FaithNetFromDistricts field cannot certify a stable city total.
        // Keep the old wording for aligned readings and for the legacy protocol.
        if(note.Length>0 && (before.Meta.BridgeVersion=="0.6.20" || after.Meta.BridgeVersion=="0.6.20") &&
           !StableProcessionMeters(cmd,result,before,after,initial,city))
            note=" [Procession: Faith change unclear. Compare field and total in :overview.]";
        var label=MapIdentity.Name(city.Name,$"City_{id}");
        return (OrderOutcomeKind.Applied,$"{op} executed in **{label}** (`cityId={id}`) at T{st.TurnWhenApplied}. {string.Join(", ",changes)}.{note}{observed}");
    }

    private static bool StableProcessionMeters(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,SettlementCompleteState a,SettlementCompleteState b)
    {
        var x=before.Meta;var y=after.Meta;
        return BoundNativeChange(cmd,ticket,"OrderSettlementStartProcession",before,after) &&
            ConsistentNativeResult(ticket) && IdentifiedObservation(before) &&
            x.EmpireGuid!=0 && x.EmpireGuid==y.EmpireGuid && x.SeatObservationSequence<y.SeatObservationSequence &&
            x.CapturedAtUtc!=default && x.CapturedAtUtc<y.CapturedAtUtc &&
            x.CapturedAtUtc.Offset==TimeSpan.Zero && y.CapturedAtUtc.Offset==TimeSpan.Zero &&
            x.EmpireIndex<x.NumberOfMajorEmpires && x.NumberOfMajorEmpires==y.NumberOfMajorEmpires &&
            a.TileIndex==b.TileIndex && a.MainTerritoryIndex==b.MainTerritoryIndex &&
            before.Religion?.StateReligionIndex is >=0 && before.Religion.StateReligionIndex==after.Religion?.StateReligionIndex &&
            a.LiveMeasures?.FollowerCount==0 && b.LiveMeasures?.FollowerCount==0 &&
            a.LiveMeasures.ExactYields?.StabilityTarget is >=0 and <=100 &&
            a.LiveMeasures.ExactYields.StabilityTarget==b.LiveMeasures.ExactYields?.StabilityTarget &&
            a.StabilityTarget==(float?)a.LiveMeasures.ExactYields.StabilityTarget && a.StabilityTarget==b.StabilityTarget &&
            a.LiveMeasures.ExactYields.Faith is decimal n &&
            EnginePanelInspector.CurrentFaithAgreement(before,a,n) && EnginePanelInspector.CurrentFaithAgreement(after,b,n);
    }
}
