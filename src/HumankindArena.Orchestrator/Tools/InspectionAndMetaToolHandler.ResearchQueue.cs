using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    // RequestAllTechnologies is a separate read. Its positions do not bind a queue edit.
    internal static bool TreeQueueNeedsReview(EmpireCompleteHumanView view, AllTechnologiesSnapshotDto? tree)
    {
        if (view.Meta.BridgeVersion != "0.6.20" || tree == null ||
            !EnginePanelInspector.IsAllTechnologiesInScope(view, tree)) return false;
        if (tree.SandboxFrame != view.Meta.SandboxFrame || view.UnavailableSections is not { Count: 0 } ||
            view.Technology?.QueueSource != HumankindArena.PlayerScope.ResearchVisibility.Department ||
            !ResearchQueueTiming.Observed(view) || tree.Technologies == null) return true;
        var rows = view.Technology.Queue;
        var slots = new HashSet<int>();
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in tree.Technologies)
        {
            if (node == null || string.IsNullOrWhiteSpace(node.DefinitionName) ||
                !keys.Add(node.DefinitionName)) return true;
            int i = node.IndexInQueue;
            if (i < 0) continue;
            if (i >= rows.Count || !slots.Add(i) || rows[i] is not { } row ||
                row.QueueIndex != i || row.DefinitionName != node.DefinitionName ||
                row.EraIndex != node.EraIndex) return true;
            var m = view.Meta;
            if (!m.IsAlive || m.EmpireGuid == 0 || m.EmpireIndex < 0 || m.EmpireIndex >= m.NumberOfMajorEmpires ||
                m.SeatObservationSequence is not > 0 || m.CapturedAtUtc == default ||
                string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
                view.Economy?.FixedPointScale != 1000) continue;
            if (Comparable(row.CostExact) && Comparable(node.ResearchCostExact) &&
                row.CostExact != node.ResearchCostExact) return true;
            // Both are published TechnologyInfo ratios. Never infer invested Science from a percentage.
            if (Comparable(node.ResearchInvestedInPercentExact) &&
                view.Technology.AllTechnologies?.Where(n => n?.DefinitionName == row.DefinitionName)
                    .Take(2).ToArray() is [{ } own] && own.State == node.State && own.Gauge is { } gauge &&
                gauge.IndexInQueue == i && Comparable(gauge.ResearchInvestedInPercentExact) &&
                gauge.ResearchInvestedInPercentExact != node.ResearchInvestedInPercentExact &&
                HumankindArena.PlayerScope.ResearchVisibility.GaugeMatches(view, own, gauge)) return true;
        }
        return slots.Count != rows.Count;

        static bool Comparable(decimal? value) =>
            value is >= 0m && value <= (int.MaxValue - 1m) / 1000m &&
            decimal.Round(value.Value, 3) == value.Value;
    }
}
