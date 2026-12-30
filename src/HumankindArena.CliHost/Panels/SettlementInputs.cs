using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    internal static string FormatCityCounts(EmpireCityCountsDto counts) =>
        $"UI controlled cities={CityReadings.Text(counts.CityCount,"G29")}, settlements={CityReadings.Text(counts.SettlementCount,"G29")}, " +
        $"in construction={CityReadings.Text(counts.CityInConstructionCount,"G29")}, occupied home={CityReadings.Text(counts.OccupiedCityCount,"G29")}, " +
        $"captured foreign={CityReadings.Text(counts.CapturedCityCount,"G29")}. City-cap usage is separate.";

    private static (int Assigned, int Slots, int Vacancies)? KnownWorkforce(List<WorkplaceSlotDto> jobs) =>
        jobs.Count == 4 && CityReadings.Workforce(jobs) is {} totals && jobs.All(w =>
            w.WorkplaceType is ("Food" or "Industry" or "Money" or "Science") && w.AssignedPopulation <= w.MaxSlots)
            ? totals : null;

    private static int? WorkforceIdle(SettlementCompleteState city, int assigned) =>
        CityReadings.Residents(city) is int residents && assigned <= residents &&
        (city.UiInputs == null || city.UiInputs.AssignedPopulation == assigned) &&
        (city.LiveMeasures?.UnemployedPopulation is not float idle || idle == residents - assigned)
            ? residents - assigned : null;

    // This narrow view stays independent of the build catalog and long modifier lists.
    private static string RenderWorkforce(List<SettlementCompleteState> cities)
    {
        if (cities.Count == 0) return "No controlled settlement matches that target. Use a cityId from your settlements.";
        var sb = new StringBuilder("## Workforce by settlement\n");
        foreach (var s in cities)
        {
            string name = MapIdentity.Name(s.Name, $"City_{s.SettlementGuid}");
            sb.AppendLine($"### {name} (cityId={s.SettlementGuid}, {s.Status})");
            sb.AppendLine($"- Population {CityReadings.PopulationText(s)} | Growth stock {GrowthBox(s)} | Net food {FoodNet(s, "+0.###;-0.###;0")}/t | Stability {CityReadings.Text(CityReadings.Stability(s))}% -> {CityReadings.Text(CityReadings.Target(s))}%");
            AppendSettlementInputs(sb, s);
            var jobs = s.Workplaces;
            if (jobs == null || jobs.Count == 0)
            {
                sb.AppendLine("- Workplace rows unavailable for this settlement.");
                continue;
            }
            sb.AppendLine("- "+WorkforcePolicy.PolicyLine(s));
            if(WorkforcePolicy.Allocation(s) is {Length:>0} rule)sb.AppendLine("- "+rule);
            if (KnownWorkforce(jobs) is not {} observed || WorkforceIdle(s, observed.Assigned) is not int idle)
                sb.AppendLine("- Workplace rows are incomplete or disagree with population. Idle and assignable counts unknown.");
            else
                sb.AppendLine($"- Assigned={observed.Assigned} | Idle={idle} | Vacancies={observed.Vacancies} | Idle fitting open slots={Math.Min(idle,observed.Vacancies)}");
            sb.AppendLine("- Base output is assigned workers × gain per worker, before city modifiers. It is already part of city production.");
            bool hasStaffedWithGain = false;
            bool hasOpenWithGain = false;
            var slotSummaryParts = new List<string>(jobs.Count);
            foreach (var w in jobs)
            {
                if (w == null) continue;
                string typeName = string.IsNullOrWhiteSpace(w.WorkplaceType) ? "Yield" : w.WorkplaceType.Trim();
                bool hasAssigned = w.AssignedPopulation is float assignedVal && float.IsFinite(assignedVal);
                bool hasMax = w.MaxSlots is float maxVal && float.IsFinite(maxVal);
                bool hasGain = w.GainPerPopulation is float gainVal && float.IsFinite(gainVal);
                float? openRaw = hasMax && hasAssigned ? w.MaxSlots!.Value - w.AssignedPopulation!.Value : (float?)null;
                float? open = openRaw.HasValue ? (openRaw.Value < 0f ? 0f : openRaw.Value) : (float?)null;
                float? baseOutput = hasGain && hasAssigned ? w.GainPerPopulation!.Value * w.AssignedPopulation!.Value : (float?)null;
                if (baseOutput.HasValue && !float.IsFinite(baseOutput.Value)) baseOutput = null;

                string statusTag = open.HasValue
                    ? (open.Value == 0f && w.MaxSlots!.Value > 0f
                        ? " (FULL)"
                        : (open.Value > 0f ? $" (Open={CityReadings.WorkplaceValue(open)})" : string.Empty))
                    : string.Empty;
                string unitDetail = hasGain
                    ? $" ({CityReadings.WorkplaceValue(w.GainPerPopulation, "+0.###;-0.###;0")} {typeName}/t each, {CityReadings.WorkplaceValue(baseOutput, "+0.###;-0.###;0")} {typeName}/t base)"
                    : string.Empty;

                sb.AppendLine($"  - {w.WorkplaceType} {CityReadings.WorkplaceValue(w.AssignedPopulation)}/{CityReadings.WorkplaceValue(w.MaxSlots)} | Open={CityReadings.WorkplaceValue(open)} | Per worker={CityReadings.WorkplaceValue(w.GainPerPopulation)} | Base={CityReadings.WorkplaceValue(baseOutput)}{unitDetail}{statusTag}");

                if (hasGain && hasAssigned && w.AssignedPopulation!.Value > 0f)
                    hasStaffedWithGain = true;
                if (hasGain && open is > 0f)
                    hasOpenWithGain = true;

                string summaryGain = hasGain
                    ? $"{CityReadings.WorkplaceValue(w.GainPerPopulation, "+0.###;-0.###;0")}/t"
                    : "?/t";
                slotSummaryParts.Add($"{typeName} {summaryGain}{statusTag}");
            }
            if (hasStaffedWithGain && hasOpenWithGain && slotSummaryParts.Count > 0)
                sb.AppendLine($"- Slot yields (base before city % modifiers): {string.Join(", ", slotSummaryParts)}");
        }
        return sb.ToString().TrimEnd();
    }

    internal static string FormatAffinityInputs(SettlementCompleteState s)
    {
        if (!s.ScienceModeActive && !s.IndustryModeActive && !s.MoneyModeActive)
            return string.Empty;
        var facts = new List<string>();
        if (s.UiInputs is { AffinityModeRemainingActiveDuration: >= 0 and < int.MaxValue } ui)
            facts.Add($"Remaining turns={ui.AffinityModeRemainingActiveDuration}");
        if (CityReadings.Value(s.LiveMeasures?.ExactYields?.ProductionNetBeforeAffinityBonus, s.ProductionNetBeforeAffinityBonus) is decimal ind)
            facts.Add($"Industry before affinity={ind:0.###}/t");
        if (CityReadings.Value(s.LiveMeasures?.ExactYields?.ScienceNetBeforeAffinityBonus, s.ScienceNetBeforeAffinityBonus) is decimal sci)
            facts.Add($"Science before affinity={sci:0.###}/t");
        return facts.Count > 0
            ? "Affinity mode | " + string.Join(" | ", facts) + ". Pre-bonus figures are for comparison only."
            : string.Empty;
    }

    private static void AppendSettlementInputs(StringBuilder sb, SettlementCompleteState s)
    {
        AppendSettlementMeasures(sb, s);
        if (CityReadings.Value(s.LiveMeasures?.ExactYields?.MaxPopulationGainedPerTurn, s.MaxPopulationGainedPerTurn) is decimal maxGain && maxGain >= 0m)
            sb.AppendLine($"- Maximum population gained per turn={maxGain:0.###}");
        var ui = s.UiInputs;
        string affinityInputs = FormatAffinityInputs(s);
        if (affinityInputs.Length > 0) sb.AppendLine("- " + affinityInputs);
        if (ui == null) return;
        var rows = new List<string>();
        if (ui.AssignedPopulation >= 0) rows.Add($"Assigned population={ui.AssignedPopulation}");
        if (ui.ExtensionDistrictsInConstructionCount >= 0) rows.Add($"Extensions in construction={ui.ExtensionDistrictsInConstructionCount}");
        if (ui.TradeRoadCount >= 0) rows.Add($"Trade roads={ui.TradeRoadCount}");
        if (ui.DistanceWithCapital >= 0 && ui.DistanceWithCapital < int.MaxValue) rows.Add($"Capital distance={ui.DistanceWithCapital}");
        if (!string.IsNullOrWhiteSpace(ui.FortificationImprovementDefinitionName))
            rows.Add($"Fortification improvement={ui.FortificationImprovementDefinitionName}");
        if (rows.Count > 0) sb.AppendLine("- Settlement UI | " + string.Join(" | ", rows));
        var blocks = new List<string>();
        void AddBlock(string action, string? flags)
        {
            if (!string.IsNullOrWhiteSpace(flags) && flags != "None" && flags != "0")
                blocks.Add($"{action}={flags}");
        }
        if (s.Status == "City")
        {
            AddBlock("Attach territory", ui.CanAttachAnyTerritoryFailures);
            AddBlock("Absorb city", ui.CanAbsorbAnyCitiesFailures);
        }
        else if (s.Status == "Camp") AddBlock("Attach to city", ui.CanBeAttachedToAnyCityFailures);
        if (blocks.Count > 0) sb.AppendLine("- Aggregate UI restrictions | " + string.Join(" | ", blocks));
    }
}
