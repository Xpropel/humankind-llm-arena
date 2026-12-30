using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class CityModeCard
{
    // Missing is neither ON nor OFF. The same button can have opposite effects.
    public static bool Unknown(string ability,AffinityChoice choice)=>
        ability is AffinityChoices.Builder or AffinityChoices.Scientist && !choice.ToggledOn.HasValue;

    public static bool Ready(string ability,AffinityChoice choice)=>
        AffinityChoices.Ready(choice) && !Unknown(ability,choice);

    internal static bool Append(EmpireCompleteHumanView v,AffinityChoice q,List<string> parts)
    {
        var set=v.EraAndCulture.AffinityTargets;
        if(set.Ability is AffinityChoices.Builder or AffinityChoices.Scientist)
        {
            if(v.Settlements.Where(t=>t?.SettlementGuid==q.TargetId).Take(2).ToArray() is [var mc] && mc.Status=="City")
            {
                decimal? indB=CityReadings.Value(mc.LiveMeasures?.ExactYields?.ProductionNetBeforeAffinityBonus,mc.ProductionNetBeforeAffinityBonus), sciB=CityReadings.Value(mc.LiveMeasures?.ExactYields?.ScienceNetBeforeAffinityBonus,mc.ScienceNetBeforeAffinityBonus);
                string mode=set.Ability==AffinityChoices.Builder?"IndustryMode":"ScienceMode";
                string state=q.ToggledOn switch{true=>"ON",false=>"OFF",_=>"unknown"};
                parts.Add($"{mode} {state} at F{set.SandboxFrame}. Switch outcome unpreviewed");
                parts.Add($"queue input Ind={CityReadings.Text(ConstructionQueueTiming.ExactCityRate(mc))}/city Sci={CityReadings.Text(CityReadings.Science(mc))}/city Money={CityReadings.Text(CityReadings.Money(mc))}");
                parts.Add($"Same frame F{set.SandboxFrame}, current modifiers only | city Ind (base={CityReadings.Text(indB)}, with affinity={CityReadings.Text(CityReadings.IndustryAfter(mc))})"+
                    $"/Sci (base={CityReadings.Text(sciB)}, with affinity={CityReadings.Text(CityReadings.ScienceAfter(mc))})");
                parts.Add($"empire net Research={CityReadings.Text(DiplomacyNumbers.Science(v))}/Money={CityReadings.Text(DiplomacyNumbers.Money(v))}");
            }
            else return false;
            parts.Add(set.Ability==AffinityChoices.Scientist
                ? "ScienceMode stops construction even when the modifier output remains positive. Use queue input for construction and empire net for the budget."
                : "Use queue input for construction and empire net for the budget. Check the receipt for changes after switching.");
        }
        return true;
    }
}
