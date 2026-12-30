using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

// Immutable values, not references to a mutable player DTO. Compare each read to
// the last observation delivered to this player, including decreases and resets.
internal readonly record struct PlayerCounters(
    decimal? Money, decimal? Influence, decimal? Fame, decimal? Research, int Completed,
    string Queue, int Era, int Stars, int Required, int? Cities, int? Cap, string End, string Missing)
{
    internal static PlayerCounters Read(EmpireCompleteHumanView v) =>
        new(BalanceReading.Money(v.Economy), BalanceReading.Influence(v.Economy), TreasuryReading.Amount(v.Meta.OwnFame,v.Meta.OwnFameExact),
            ResearchQueueTiming.ObservedStock(v.Technology), v.Technology.CompletedCount,
            v.Technology.QueueObserved==false ? "(unavailable)" : v.Technology.Queue?.FirstOrDefault()?.DefinitionName ?? "(empty)",
            v.EraAndCulture.CurrentEraIndex, v.EraAndCulture.EraStarsEarned, v.EraAndCulture.EraStarsRequired,
            v.Economy?.CityCountingTowardCap, v.Economy?.CityCap, v.Meta.EndGame?.EndGameStatus ?? "",
            string.Join(", ", v.UnavailableSections ?? new()));

    internal string ChangesFrom(PlayerCounters previous)
    {
        if (Missing.Length != 0) return $"Unavailable this frame: {Missing}. Missing values are unknown.";
        var changes = new List<string>();
        void Add(string label, float old, float value)
        {
            if (old != value) changes.Add($"{label}={value:0.###}");
        }
        // A partial reading advanced the baseline without displaying balances.
        // On the first complete reading, state current amounts without inferring a delta.
        bool restored=previous.Missing.Length!=0;
        if (restored) changes.Add("sections restored");
        if (restored || Money!=previous.Money) changes.Add($"Money={Money?.ToString("G29")??"unknown"}");
        if (restored || Influence!=previous.Influence) changes.Add($"Influence={Influence?.ToString("G29")??"unknown"}");
        if (Fame!=previous.Fame) changes.Add($"Fame={Fame?.ToString("G29")??"unknown"}");
        if (Research!=previous.Research) changes.Add($"ScienceStock={Research?.ToString("0.###")??"unknown"}");
        Add("TechsCompleted", previous.Completed, Completed);
        if (previous.Queue != Queue) changes.Add($"Research={Queue}");
        if (previous.Era != Era || previous.Stars != Stars || previous.Required != Required)
            changes.Add($"Era={Era}, Stars={Stars}" + (Required > 0 ? $"/{Required}" : ""));
        if (previous.Cities != Cities || previous.Cap != Cap)
            changes.Add($"CityCap={(Cities.HasValue ? $"{Cities.Value}" : "unknown")}/{(Cap.HasValue ? $"{Cap.Value}" : "unknown")}");
        if (previous.End != End) changes.Add("EndGame=" + (string.IsNullOrEmpty(End) ? "unknown" : End));
        return string.Join(", ", changes);
    }

    internal static Dictionary<int, (int EraStarsCount, int EraStarsRequired)> LiveStandings(
        EmpireCompleteHumanView v, IReadOnlyDictionary<int, (int EraStarsCount, int EraStarsRequired)>? legacy = null)
    {
        var result = new Dictionary<int, (int, int)>();
        foreach (var row in v.Meta.KnownFameStandings ?? new())
        {
            if (row == null || !DiplomaticViewerRules.KnowsMajor(v.Meta, row.EmpireIndex)) continue;
            if (row.EraStarsCount >= 0)
                result[row.EmpireIndex] = (row.EraStarsCount, row.EraStarsRequired);
            else if (!PlayerViewBoundary.SupportsCurrentInputs(v.Meta.BridgeVersion) &&
                     legacy != null && legacy.TryGetValue(row.EmpireIndex, out var old))
                result[row.EmpireIndex] = old;
        }
        result[v.Meta.EmpireIndex] = (v.EraAndCulture.EraStarsEarned, v.EraAndCulture.EraStarsRequired);
        return result;
    }
}
