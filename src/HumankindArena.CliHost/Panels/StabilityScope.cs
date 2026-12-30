using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // DepartmentOfTheInterior.UpdateEmpireStability divides by Cities.Count +
    // OccupiedCities.Count. CapturedCities is a separate collection, not a third term.
    // An empty denominator writes zero and removes the active stability definition.
    public static string StabilityScope(EmpireCompleteHumanView view)
    {
        if (!CityControlVisibility.Bound(view)) return "City counts are from a different observation. ";
        if (view.Economy?.CityCounts is not { } c) return "";
        static bool Valid(decimal? x) => x is >= 0 and <= int.MaxValue && decimal.Truncate(x.Value) == x.Value;
        static string N(decimal x) => x.ToString("G29", CultureInfo.InvariantCulture);
        if (!Valid(c.CityCount) || !Valid(c.OccupiedCityCount))
            return c.OccupiedCityCount > 0 && Valid(c.OccupiedCityCount)
                ? $"includes {N(c.OccupiedCityCount.Value)} occupied, total city count unknown. "
                : "City count for this average unknown. ";
        decimal controlled = c.CityCount!.Value, occupied = c.OccupiedCityCount!.Value;
        if (controlled + occupied == 0)
        {
            if (view.Economy.Stability != 0 || !string.IsNullOrWhiteSpace(view.Meta?.EmpireInfo?.EmpireStabilityDefinitionName))
                return "No cities in denominator. Check conflicting stability readings before inferring a state. ";
            return "No cities in average. Engine zero means no active stability band. Thresholds are rules only. ";
        }
        if (occupied == 0 && !(c.CapturedCityCount > 0)) return "";
        return $"avg across {N(controlled + occupied)} cities ({N(controlled)} controlled + {N(occupied)} occupied). " +
               (c.CapturedCityCount > 0 ? "Captured foreign cities are tracked separately. " : "");
    }
}
