using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static int? ReadAffinityCooldownTurns(EmpireCompleteHumanView view)
    {
        if (view.EraAndCulture?.AffinityStatus != null &&
            view.EraAndCulture.AffinityStatus.TryGetValue("CooldownTurns", out string? raw) &&
            int.TryParse(raw, out int turns) &&
            turns >= 0)
        {
            return turns;
        }
        return null;
    }

    private static (bool VerifiedOk, string Feedback)? TryVerifyLegacyAffinityDiff(
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,
        Dictionary<string, string> p,
        int empireIndex)
    {
        string ability = p.GetValueOrDefault("ability") ?? "unknown";
        ulong.TryParse(p.GetValueOrDefault("settlementGuid"), out ulong sGuid);
        var bCity = sGuid > 0
            ? before.Settlements.FirstOrDefault(s => s.SettlementGuid == sGuid)
            : before.Settlements.FirstOrDefault(s => s.Status.Equals("City", StringComparison.OrdinalIgnoreCase));
        var aCity = sGuid > 0
            ? after.Settlements.FirstOrDefault(s => s.SettlementGuid == sGuid)
            : after.Settlements.FirstOrDefault(s => s.Status.Equals("City", StringComparison.OrdinalIgnoreCase));

        if (aCity != null && ability.Equals("agrarian_steal_pop", StringComparison.OrdinalIgnoreCase))
        {
            string cName = MapIdentity.Name(aCity.Name, $"City_{aCity.SettlementGuid}");
            if (bCity == null || CityReadings.Population(bCity) is not decimal bPop ||
                CityReadings.Population(aCity) is not decimal aPop)
                return (false, $"Population change unavailable for {cName}.");
            if (aPop <= bPop)
            {
                return (false, $"Greener Pastures (`agrarian_steal_pop`) on **{cName}** was rejected by Sandbox (ability on cooldown, insufficient Influence, or no adjacent foreign/minor settlement population available to attract).");
            }
            string wpSummary = string.Join(", ", aCity.Workplaces.Select(w => $"{w.WorkplaceType} `{w.AssignedPopulation:F0}/{w.MaxSlots:F0}`"));
            return (true,
                $"Greener Pastures (`agrarian_steal_pop`, one-shot Population transfer) executed on **{cName}** (`cityId={aCity.SettlementGuid}`)! City Population `{bPop:0.###} -> {aPop:0.###}` (`+{aPop - bPop:0.###}` Pop attracted from adjacent territory settlements), Remaining Influence=`{after.Economy.InfluenceStock:F1}` | Updated Workplaces=[{wpSummary}] | City Yields: **EngineNetFoodGrowth=`{CityReadings.Signed(CityReadings.Growth(bCity))} -> {CityReadings.Signed(CityReadings.Growth(aCity))}/t`**, Ind=`{CityReadings.Text(CityReadings.Industry(aCity), "+0.0##;-0.0##;+0.0")}/t`, Sci=`{CityReadings.Text(CityReadings.Science(aCity), "+0.0##;-0.0##;+0.0")}/t`, Money=`{CityReadings.Signed(CityReadings.Money(aCity))}/t`.");
        }

        if (aCity != null && ability.Equals("militarist_raise_militia", StringComparison.OrdinalIgnoreCase))
        {
            string cName = MapIdentity.Name(aCity.Name, $"City_{aCity.SettlementGuid}");
            var spawned = after.Military.OwnArmies.FirstOrDefault(a =>
                a.ArmyGuid != 0 &&
                (a.OwnerEmpireIndex < 0 || a.OwnerEmpireIndex == empireIndex) &&
                before.Military.OwnArmies.All(ba => ba.ArmyGuid != a.ArmyGuid));
            if (spawned == null)
            {
                // Never treat population loss alone as proof of a spawned levy (starvation or concurrent loss can race).
                if (bCity != null && CityReadings.Population(aCity) < CityReadings.Population(bCity))
                    return null;
                return (false, $"Iron Reserves (`militarist_raise_militia`) on **{cName}** was rejected by Sandbox (insufficient City Population, ability on cooldown, or spawn plaza occupied).");
            }
            string armyTag = $" New Reservist Army `armyId={spawned.ArmyGuid}` @ `({spawned.Column},{spawned.Row})` (Units=`{spawned.Units.Count}`, Str=`{ViewerUnitFacts.Measure(spawned.CombatStrengthExact, spawned.CombatStrength)}`).";
            decimal? quotedPop = bCity?.RaiseReservistAction is {} ra ? ConstructionDuration.ObservedAmount(ra.PopulationCostExact, ra.PopulationCost) : null;
            decimal? bPop = bCity == null ? null : CityReadings.Population(bCity);
            decimal? aPop = CityReadings.Population(aCity);
            string costAudit = quotedPop.HasValue && bPop.HasValue && aPop.HasValue
                ? (bPop.Value - aPop.Value == quotedPop.Value
                    ? $", LevyPopCost=`{quotedPop.Value:0.###}` (verified)"
                    : $", LevyPopCost=`{quotedPop.Value:0.###}` (WARNING: observed delta `{aPop.Value - bPop.Value:+0.###;-0.###;0}` differs — check concurrent starvation/growth)")
                : (quotedPop.HasValue ? $", LevyPopCost=`{quotedPop.Value:0.###}`" : ", LevyPopCost=`unknown`");
            return (true,
                $"Iron Reserves (`militarist_raise_militia`, one-shot levy) executed on **{cName}**! City Population `{CityReadings.Text(bPop)} -> {CityReadings.Text(aPop)}`{costAudit}, EngineNetFoodGrowth=`{CityReadings.Signed(CityReadings.Growth(aCity))}/t`.{armyTag}");
        }

        if (aCity != null && ability.Contains("mode", StringComparison.OrdinalIgnoreCase))
        {
            string cName = MapIdentity.Name(aCity.Name, $"City_{aCity.SettlementGuid}");
            bool wantSci = ability.Contains("science", StringComparison.OrdinalIgnoreCase);
            bool bActive = bCity != null && (wantSci
                ? (bCity.ScienceModeActive || (bCity.CityFlags?.Contains("ScienceMode", StringComparison.OrdinalIgnoreCase) ?? false))
                : (bCity.IndustryModeActive || (bCity.CityFlags?.Contains("IndustryMode", StringComparison.OrdinalIgnoreCase) ?? false)));
            bool aActive = wantSci
                ? (aCity.ScienceModeActive || (aCity.CityFlags?.Contains("ScienceMode", StringComparison.OrdinalIgnoreCase) ?? false))
                : (aCity.IndustryModeActive || (aCity.CityFlags?.Contains("IndustryMode", StringComparison.OrdinalIgnoreCase) ?? false));
            string modeLabel = wantSci ? "ScienceMode" : "IndustryMode";
            if (bActive && aActive)
                return (false, $"Cannot turn OFF `{modeLabel}` on **{cName}** yet (`ModeState=ON` unchanged) — check the current city eligibility and minimum active time.");
            if (!bActive && !aActive)
                return (false, $"Could not activate `{modeLabel}` on **{cName}** (`ModeState=OFF` unchanged — verify active Culture Affinity matches `{ability}`).");
            string toggleState = aActive ? $"ModeState=ON (`{modeLabel}` ACTIVE)" : $"ModeState=OFF (`{modeLabel}` deactivated)";
            string cityYieldSummary;
            decimal? divertedSci = null;
            decimal? divertedMon = null;
            decimal? Diverted(Func<SettlementCompleteState, decimal?> read)
            {
                var value = read(aCity);
                return value is > 0m or < 0m || bCity == null ? value : read(bCity);
            }
            string Diversion(decimal? amount, string to) => amount.HasValue
                ? $"`{CityReadings.Signed(amount)}/t` diverted->{to}" : "diversion unavailable";
            if (aCity.LiveMeasures?.ExactYields != null)
            {
                var ind = ConstructionQueueTiming.ExactCityRate(aCity);
                var sci = CityReadings.ScienceAfter(aCity) ?? CityReadings.Science(aCity);
                cityYieldSummary = $"Ind=`{CityReadings.Signed(ind)}/t`, Sci=`{CityReadings.Signed(sci)}/t`, MoneyNet=`{CityReadings.Signed(CityReadings.Money(aCity))}/t`";
            }
            else if (aActive && !wantSci)
            {
                divertedSci = Diverted(CityReadings.Science);
                divertedMon = Diverted(CityReadings.Money);
                string indDelta = bCity != null ? $"`{CityReadings.Text(CityReadings.Industry(bCity), "+0.0##;-0.0##;+0.0")} -> {CityReadings.Text(CityReadings.Industry(aCity), "+0.0##;-0.0##;+0.0")}/t`" : $"`{CityReadings.Text(CityReadings.Industry(aCity), "+0.0##;-0.0##;+0.0")}/t`";
                cityYieldSummary = $"Ind={indDelta}, Sci=`0.0/t` to Empire ({Diversion(divertedSci, "Ind")}), Money=`0.0/t` to Empire ({Diversion(divertedMon, "Ind")})";
            }
            else if (aActive && wantSci)
            {
                var divertedInd = Diverted(CityReadings.Industry);
                divertedMon = Diverted(CityReadings.Money);
                string sciDelta = bCity != null ? $"`{CityReadings.Text(CityReadings.Science(bCity), "+0.0##;-0.0##;+0.0")} -> {CityReadings.Text(CityReadings.Science(aCity), "+0.0##;-0.0##;+0.0")}/t`" : $"`{CityReadings.Text(CityReadings.Science(aCity), "+0.0##;-0.0##;+0.0")}/t`";
                cityYieldSummary = $"Sci={sciDelta}, Ind=`0.0/t` to Queue ({Diversion(divertedInd, "Sci")}), Money=`0.0/t` to Empire ({Diversion(divertedMon, "Sci")})";
            }
            else
            {
                cityYieldSummary = $"Ind=`{CityReadings.Text(CityReadings.Industry(aCity), "+0.0##;-0.0##;+0.0")}/t`, Sci=`{CityReadings.Text(CityReadings.Science(aCity), "+0.0##;-0.0##;+0.0")}/t`, Money=`{CityReadings.Signed(CityReadings.Money(aCity))}/t`";
            }
            var empSciDiff = CityReadings.Value(after.Economy.ResearchNetExact, after.Economy.ResearchNet) - CityReadings.Value(before.Economy.ResearchNetExact, before.Economy.ResearchNet);
            var empMonDiff = CityReadings.Value(after.Economy.MoneyNetExact, after.Economy.MoneyNet) - CityReadings.Value(before.Economy.MoneyNetExact, before.Economy.MoneyNet);
            string multNote = aActive && !wantSci && ((empSciDiff + divertedSci) is > 0 or < 0 || (empMonDiff + divertedMon) is > 0 or < 0)
                ? " — Empire delta includes Empire-level `%` multipliers scaling on the removed City contribution"
                : string.Empty;
            return (true,
                $"Affinity mode `{ability}` on **{cName}** (`cityId={aCity.SettlementGuid}`) => **{toggleState}**! City Yields: {cityYieldSummary} | Empire Totals: Science=`{DiplomacyNumbers.Signed(DiplomacyNumbers.Science(before))} -> {DiplomacyNumbers.Signed(DiplomacyNumbers.Science(after))}/t` (`{DiplomacyNumbers.Signed(empSciDiff)}/t`), MoneyNet=`{DiplomacyNumbers.Signed(DiplomacyNumbers.Money(before))} -> {DiplomacyNumbers.Signed(DiplomacyNumbers.Money(after))}/t` (`{DiplomacyNumbers.Signed(empMonDiff)}/t`{multNote}).");
        }

        int? beforeCd = ReadAffinityCooldownTurns(before);
        int? afterCd = ReadAffinityCooldownTurns(after);
        bool cooldownActivated = afterCd is > 0 && (!beforeCd.HasValue || afterCd.Value > beforeCd.Value);
        string affCdTag = afterCd is > 0
            ? $" | Affinity Cooldown now `{afterCd.Value}` turns (1 use per cooldown cycle)"
            : string.Empty;

        if (ability.Equals("aesthete_culture_bomb", StringComparison.OrdinalIgnoreCase))
        {
            if (!int.TryParse(p.GetValueOrDefault("territoryIndex"), out int terrIdx) || terrIdx < 0)
                return null;
            var bTerr = before.Map?.ExploredTerritories?.FirstOrDefault(t => t.TerritoryIndex == terrIdx);
            var aTerr = after.Map?.ExploredTerritories?.FirstOrDefault(t => t.TerritoryIndex == terrIdx);
            bool cultureConverted = bTerr != null && aTerr != null &&
                aTerr.OwnerEmpireIndex == empireIndex &&
                aTerr.DominantCultureEmpireIndex == empireIndex &&
                bTerr.DominantCultureEmpireIndex != empireIndex;
            decimal? infDelta = BalanceReading.Influence(after.Economy) - BalanceReading.Influence(before.Economy);
            decimal? monDelta = BalanceReading.Money(after.Economy) - BalanceReading.Money(before.Economy);
            // Require verified cooldown activation plus target-territory conversion or positive Influence grant;
            // never return Applied unconditionally or from unrelated treasury spending.
            if (!cooldownActivated || aTerr == null || aTerr.OwnerEmpireIndex != empireIndex || (!cultureConverted && !(infDelta > 0m)))
                return null;
            string infDeltaTag = infDelta is < 0 or > 0 ? $" (`{infDelta:+0.0##;-0.0##}`)" : string.Empty;
            string monDeltaTag = monDelta is < 0 or > 0 ? $" (`{monDelta:+0.0##;-0.0##}`)" : string.Empty;
            return (true, $"Cultural Blitz (`aesthete_culture_bomb`) executed on `territoryId={terrIdx}`! Influence=`{before.Economy.InfluenceStock:F1} -> {after.Economy.InfluenceStock:F1}`{infDeltaTag}, Money=`{before.Economy.MoneyStock:F1} -> {after.Economy.MoneyStock:F1}`{monDeltaTag}{affCdTag}.");
        }

        // Fail closed for unrecognized affinity abilities without a dedicated state-diff rule.
        return null;
    }
}
