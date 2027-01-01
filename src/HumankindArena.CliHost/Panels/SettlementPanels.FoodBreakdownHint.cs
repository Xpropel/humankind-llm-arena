using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    public static string FormatFoodGrowthBreakdownLabel(
        EmpireCompleteHumanView? view,
        SettlementCompleteState? settlement)
    {
        const string emDash = "\u2014";
        string baseLabel =
            $"Net Food Growth Breakdown (sums to EngineNetFoodGrowth {emDash} already included above; " +
            "GameEffect_Settlement bundles settlement FoodProduced [Tile/Job, Infrastructure & Civic Food modifiers] minus PopUpkeep & ArmyFoodUpkeep";
        if (settlement != null &&
            settlement.SettlementGuid > 0UL &&
            view != null &&
            PlayerPropertyCatalog.Current(view) &&
            PlayerPropertyCatalog.Read(view, settlement.SettlementGuid)
                .Contains(nameof(settlement.GrowthNet), nameof(settlement.FoodProduced)))
        {
            string cityId = settlement.SettlementGuid.ToString(CultureInfo.InvariantCulture);
            return baseLabel +
                $"; unpack FoodProduced modifiers via `view_panel(tab=\"cities\", targetId=\"property_breakdown:{cityId}:GrowthNet:FoodProduced\")`)";
        }
        return baseLabel + ")";
    }
}
