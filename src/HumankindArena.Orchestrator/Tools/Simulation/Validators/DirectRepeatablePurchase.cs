using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Dispatch only. A later catalog reading cannot explain an earlier native rejection.
    // The catalog and queue can both show affordable prices for different operations.
    internal static string? DirectRepeatableConflict(GameActionCommandDto cmd, EmpireCompleteHumanView view,
        int seat, int turn)
    {
        const string locked = "UniqueConstructibleInConstruction";
        if (cmd?.ActionType != "buyout_available_construction" || string.IsNullOrWhiteSpace(cmd.ActionId) ||
            cmd.Parameters is not { Count: 3 } args || args.GetValueOrDefault("currency") != "Money" ||
            args.GetValueOrDefault("constructibleName") is not { Length: > 0 and <= 100 } name ||
            !FormationButtonChecks.Identifier(name) ||
            !ulong.TryParse(args.GetValueOrDefault("settlementGuid"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
            id == 0 || args["settlementGuid"] != id.ToString(CultureInfo.InvariantCulture) ||
            view?.Meta is not { BridgeVersion: "0.6.20", IsAlive: true, WorldSeed: null, EmpireGuid: > 0,
                SeatObservationSequence: > 0, SandboxFrame: >= 0 } m ||
            seat < 0 || seat >= m.NumberOfMajorEmpires || seat != m.EmpireIndex || turn < 1 || turn != m.Turn ||
            m.CapturedAtUtc == default || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            view.UnavailableSections is not { Count: 0 } || view.Settlements == null || view.Settlements.Any(s => s == null) ||
            view.Settlements.Where(s => s.SettlementGuid == id).Take(2).ToArray() is not [var city] ||
            city is not { Status: "City", CityFlags: "None", IsAbleToProduce: true } ||
            city.AvailableConstructions is not { } menu || menu.Any(c => c == null) ||
            menu.Where(c => c.DefinitionName == name).Take(2).ToArray() is not [var item] ||
            item is not { Category: "Repeatable", Unicity: "OnePerSettlement", ProviderEmpireIndex: -1,
                IsPositionable: false, IsSharedParticipation: false, IsEmpireWideConstruction: false,
                IsAvailable: false, FailureFlags: locked, FullFailureFlags: locked,
                BuyoutInputs: { SettlementStatus: "City", Captured: false } } || item.IsArtificialWonder == true ||
            CatalogQuote.TryGetDirectQuote(item, "Money") is not { FromUiTotal: true, TotalAmount: > 0m, EngineAffordable: true } ||
            CatalogBuyoutRules.ComputeDerivedBuyoutFailureFlags(item, "Money") is not [locked])
            return null;

        // Verify the observed length, construction identities, physical order and a single exact match.
        if (city.ConstructionQueue is not { Count: > 0 } rows || city.ObservedConstructionQueueLength != rows.Count ||
            QueueIdentity.For(view, id) == null || rows.Where((row, index) => row.QueueIndex != index).Any() ||
            rows.Where(row => row.DefinitionName == name).Take(2).ToArray() is not [var queued] ||
            queued is not { Category: "Repeatable", Unicity: "OnePerSettlement", TargetTileIndex: -1,
                FailureFlags: "None", Presentation: { Frozen: false, FailureFlags: "None" } })
            return null;

        string selection = queued.QueueIndex == 0
            ? "Recheck the head and its price. Omit available for a queued buyout."
            : "This row is behind the head. Only the current head can be bought from the queue.";
        return FormattableString.Invariant($"ERROR [DuplicateQueuedProject] F{m.SandboxFrame} cityId={id} {name} is queued at [{queued.QueueIndex}]. ") +
            $"No order sent. available=true requests a new copy. The catalog marks it affordable but reports {locked}. " +
            selection + FormattableString.Invariant($" Check view_panel(tab=\"cities\",targetId=\"{id}:queue\").");
    }
}
