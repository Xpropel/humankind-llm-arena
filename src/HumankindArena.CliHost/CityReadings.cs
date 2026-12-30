using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>Own-city readings. Preserve native decimals. Older archives may only contain a Single.</summary>
public static class CityReadings
{
    public static decimal? Value(decimal? exact, float? old)
    {
        if (exact.HasValue) return exact;
        return old is float n && float.IsFinite(n) && decimal.TryParse(n.ToString("R", CultureInfo.InvariantCulture),
            NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    public static string Text(decimal? value, string format = "0.###") =>
        value?.ToString(format, CultureInfo.InvariantCulture) ?? "?";

    public static string Exploration(float? ratio)=>ratio is >=0 and <=1
        ? (ratio.Value*100).ToString("F0",CultureInfo.InvariantCulture)+"%" : "?";

    public static string WorkplaceValue(float? value,string format="0.###") =>
        value.HasValue && float.IsFinite(value.Value) ? value.Value.ToString(format,CultureInfo.InvariantCulture) : "?";

    // A nullable LINQ Sum treats missing values as zero. Totals are meaningful
    // only when each observed specialist count is a non-negative whole number.
    public static (int Assigned,int Slots,int Vacancies)? Workforce(IEnumerable<WorkplaceSlotDto>? rows)
    {
        if (rows==null)return null;
        long assigned=0,slots=0,open=0;
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var row in rows)
        {
            if (row==null || string.IsNullOrWhiteSpace(row.WorkplaceType) || !names.Add(row.WorkplaceType) ||
                row.AssignedPopulation is not float n || row.MaxSlots is not float limit ||
                !(n>=0 && n<int.MaxValue && n==MathF.Truncate(n)) ||
                !(limit>=0 && limit<int.MaxValue && limit==MathF.Truncate(limit)))return null;
            assigned+=(int)n;
            slots+=(int)limit;
            open+=Math.Max(0,(int)limit-(int)n);
            if (assigned>int.MaxValue || slots>int.MaxValue)return null;
        }
        return names.Count==0 ? null : ((int)assigned,(int)slots,(int)open);
    }

    public static decimal? Population(SettlementCompleteState city) =>
        Value(city.LiveMeasures?.ExactYields?.Population, city.Population);
    public static decimal? Capacity(SettlementCompleteState city) =>
        Value(city.LiveMeasures?.ExactYields?.PopulationLimit, city.PopulationLimit);
    public static decimal? Food(SettlementCompleteState city) =>
        Value(city.LiveMeasures?.ExactYields?.FoodProduced, city.FoodProduced ?? city.Yields?.Food);
    public static decimal? Consumption(SettlementCompleteState city) =>
        Value(city.LiveMeasures?.ExactYields?.PopulationConsumption, city.PopulationConsumption);
    public static decimal? Growth(SettlementCompleteState city) => city.LiveMeasures?.Growth is { } raw
        ? raw.Net : Value(null, city.GrowthNet);
    public static bool Changed(decimal? first, decimal? second) =>
        first.HasValue && second.HasValue && first.Value != second.Value;

    public static decimal? Money(SettlementCompleteState city) =>
        Value(city.LiveMeasures?.ExactYields?.Money, city.Yields?.Money);
    public static decimal? Industry(SettlementCompleteState city) =>
        Value(city.LiveMeasures?.ExactYields?.Industry, city.Yields?.Industry);
    public static decimal? Science(SettlementCompleteState city) =>
        Value(city.LiveMeasures?.ExactYields?.Science, city.Yields?.Science);
    public static decimal? Faith(SettlementCompleteState city) =>
        Value(city.LiveMeasures?.ExactYields?.Faith, city.Yields?.Faith);
    public static decimal? Stability(SettlementCompleteState city) =>
        Value(city.LiveMeasures?.ExactYields?.StabilityCurrent, city.StabilityCurrent);
    public static decimal? Target(SettlementCompleteState city) =>
        Value(city.LiveMeasures?.ExactYields?.StabilityTarget, city.StabilityTarget);
    public static decimal? Fortification(SettlementCompleteState city) =>
        Value(city.LiveMeasures?.ExactYields?.Fortification, city.Fortification);

    public static int? Residents(SettlementCompleteState city) =>
        Population(city) is decimal n && n is >= 0 and <= int.MaxValue ? (int)decimal.Floor(n) : null;

    public static int? OverCap(SettlementCompleteState city) =>
        Residents(city) is int n && Capacity(city) is decimal cap && cap is >= 0 and <= int.MaxValue
            ? Math.Max(0, n - (int)decimal.Floor(cap)) : null;

    public static string PopulationText(SettlementCompleteState city) =>
        Text(Population(city)) + "/" + Text(Capacity(city));
    public static decimal? IndustryAfter(SettlementCompleteState city) =>
        Value(city.LiveMeasures?.ProductionNetAfterAffinityBonusesExact, city.LiveMeasures?.ProductionNetAfterAffinityBonuses);
    public static decimal? ScienceAfter(SettlementCompleteState city) =>
        Value(city.LiveMeasures?.ScienceNetAfterAffinityBonusesExact, city.LiveMeasures?.ScienceNetAfterAffinityBonuses);
    public static string Signed(decimal? value) => Text(value, "+0.0##;-0.0##;0.0");

    public static string SignedRate(decimal? amount) => Text(amount, "+0.0##;-0.0##;+0.0");

    public static string Upkeep(SettlementCompleteState city) =>
        Consumption(city) is decimal n ? "-" + Math.Abs(n).ToString("0.0##", CultureInfo.InvariantCulture) : "?";
}
