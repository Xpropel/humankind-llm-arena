using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static bool ValidImprovementRemoval(EmpireCompleteHumanView view, GameActionCommandDto cmd, out ulong city)
    {
        city = 0;
        var p = cmd.Parameters;
        return PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) &&
            p.Count == 4 && p.GetValueOrDefault("confirm") == "true" &&
            ulong.TryParse(p.GetValueOrDefault("settlementGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out city) &&
            p.TryGetValue("improvementName",out var name) &&
            p.TryGetValue(InfrastructureSelection.Field,out var expected) && !string.IsNullOrEmpty(expected) &&
            expected == InfrastructureSelection.Bind(view,city,name);
    }

    private static (OrderOutcomeKind Outcome,string Feedback) ImprovementReceipt(GameActionCommandDto cmd,
        GameActionResultDto ticket, EmpireCompleteHumanView before, EmpireCompleteHumanView after)
    {
        const string pending = "Removal could not be verified. Refresh the city's completed improvements before another order.";
        if (string.IsNullOrWhiteSpace(cmd.ActionId) || ticket.ActionId != cmd.ActionId || ticket.ActionType != cmd.ActionType ||
            ticket.OrderType != "OrderRemoveSettlementImprovement" || ticket.OrderResponse != "Valid" ||
            ticket.PostOrderResponse is not (null or "" or "Valid") || string.IsNullOrEmpty(before.Meta.LoadId) ||
            string.IsNullOrEmpty(before.Meta.GameId) || after.Meta.SandboxFrame <= before.Meta.SandboxFrame ||
            !PlayerViewBoundary.SameFrameScope(before,after) || !ValidImprovementRemoval(before,cmd,out var city))
            return (OrderOutcomeKind.PendingOrUnverified,pending);
        var old = InfrastructureSelection.Find(before,city);
        var now = InfrastructureSelection.Find(after,city);
        var name = cmd.Parameters["improvementName"];
        if (old == null || now == null || old.TileIndex != now.TileIndex || old.FoundationTurn != now.FoundationTurn)
            return (OrderOutcomeKind.PendingOrUnverified,pending);
        // Removal can make the previous tier current. Both lists must be fully
        // observed. Other families and the order within them must be unchanged.
        static IEnumerable<(string,string)> Rows(IEnumerable<BuiltInfrastructureDto> rows) =>
            rows.OrderBy(b=>b.FamilyName,StringComparer.Ordinal).Select(b=>(b.FamilyName,b.DefinitionName));
        return Rows(old.BuiltInfrastructures.Where(b=>b.DefinitionName != name)).SequenceEqual(Rows(now.BuiltInfrastructures))
            ? (OrderOutcomeKind.Applied,$"Removed {name} from cityId={city}.")
            : (OrderOutcomeKind.PendingOrUnverified,pending);
    }
}
