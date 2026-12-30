using System;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    /// <summary>Choose the first non-blank native response without masking it with an empty post response.</summary>
    internal static string ResolveFailureCode(GameActionResultDto result, bool contactReadBusy = false)
    {
        if (contactReadBusy) return "ContactReadBusy";
        foreach (var candidate in new[] { result?.PostOrderResponse, result?.OrderResponse, result?.FailureCode })
            if (!string.IsNullOrWhiteSpace(candidate)) return candidate.Trim();
        return "Unavailable";
    }

    /// <summary>Only explicit bridge-side meta routes may treat NotGameOrder as applied.</summary>
    internal static bool IsMetaOrderSuccess(GameActionResultDto result, string actionType)
    {
        return !IsMapPing(actionType) && actionType != EntityRename.Action &&
            actionType != "remove_settlement_improvement" && result?.Succeeded == true &&
            string.Equals(result.OrderResponse, "NotGameOrder", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(result.OrderType, "DiplomaticTelegram", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(result.OrderType, "EmpireMemoryScratchpad", StringComparison.OrdinalIgnoreCase));
    }
}
