using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// Reconciles EndGameDefinition activation switches with live match GameOption overrides
/// (PollutionEnabled / VassalizationEnabled) without mutating preset switch lines or
/// hardcoding any game rules.
/// </summary>
internal static class EndGameEffectiveTriggers
{
    private static bool TryGetOption(MatchRulesSnapshotDto? rules, string key, out string value)
    {
        value = string.Empty;
        if (rules?.VisibleSessionOptions is not { Count: > 0 } opts) return false;
        foreach (var kv in opts)
        {
            if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                value = kv.Value?.Trim() ?? string.Empty;
                return true;
            }
        }
        return false;
    }

    private static bool IsFalseToken(string? val) =>
        string.Equals(val?.Trim(), "False", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(val?.Trim(), "0", StringComparison.Ordinal);

    internal static bool IsVassalizationDisabledBySession(MatchRulesSnapshotDto? rules) =>
        rules?.DiplomacyAndWarScore?.IsVassalizationDisabled == true ||
        (TryGetOption(rules, "GameOption_VassalizationEnabled", out var val) && IsFalseToken(val));

    internal static bool IsPollutionEndGameDisabledBySession(EmpireCompleteHumanView? view, MatchRulesSnapshotDto? rules) =>
        CurrentRulesPanel.IsPollutionEndGameDisabledWithActiveAtmosphere(view, rules) ||
        CurrentRulesPanel.IsPollutionFullyDisabled(view, rules) ||
        (TryGetOption(rules, "GameOption_PollutionEnabled", out var val) && IsFalseToken(val));

    private static bool IsPollutionCondition(string? typeName, string? definitionName) =>
        string.Equals(typeName, "Pollution", StringComparison.OrdinalIgnoreCase) ||
        (definitionName != null && definitionName.Contains("Pollution", StringComparison.OrdinalIgnoreCase));

    private static bool IsVassalCondition(string? typeName, string? definitionName) =>
        string.Equals(typeName, "AllEmpireVassalized", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(typeName, "AllPlayerVassalized", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(definitionName, "EndGameCondition_AllPlayerVassalized", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(definitionName, "EndGameCondition_AllEmpireVassalized", StringComparison.OrdinalIgnoreCase);

    internal static string? FormatEffectiveMatchEndTriggersLine(
        EmpireCompleteHumanView? view,
        MatchRulesSnapshotDto? rules,
        IReadOnlyList<EndGameConditionRuleDto>? conditions)
    {
        if (conditions is not { Count: > 0 }) return null;
        bool pollDisabled = IsPollutionEndGameDisabledBySession(view, rules);
        bool vassalDisabled = IsVassalizationDisabledBySession(rules);
        if (!pollDisabled && !vassalDisabled) return null;

        var active = new List<string>();
        var overridden = new List<string>();
        foreach (var c in conditions)
        {
            if (c == null || c.IsEnabled != true) continue;
            string name = !string.IsNullOrWhiteSpace(c.TypeName) ? c.TypeName : (!string.IsNullOrWhiteSpace(c.DefinitionName) ? c.DefinitionName : "unknown");
            if (pollDisabled && IsPollutionCondition(c.TypeName, c.DefinitionName))
            {
                overridden.Add($"{name} (GameOption_PollutionEnabled=False)");
            }
            else if (vassalDisabled && IsVassalCondition(c.TypeName, c.DefinitionName))
            {
                overridden.Add($"{name} (GameOption_VassalizationEnabled=False)");
            }
            else
            {
                active.Add(name);
            }
        }
        if (overridden.Count == 0) return null;
        string activeText = active.Count > 0 ? string.Join(", ", active) : "none";
        return $"- EffectiveMatchEndTriggers: active=[{activeText}] | sessionOverridden=[{string.Join(", ", overridden)}] (ActivationSwitches above reflect the EndGameDefinition preset before GameOption overrides)";
    }

    internal static string FormatSessionOptionOverrideNote(
        EmpireCompleteHumanView? view,
        MatchRulesSnapshotDto? rules,
        string key,
        string? val)
    {
        if (string.Equals(key, "GameOption_VassalizationEnabled", StringComparison.OrdinalIgnoreCase) && IsFalseToken(val))
        {
            return " [vassalization disabled in this session — overrides EndGameCondition AllEmpireVassalized even if ActivationSwitches lists it enabled]";
        }
        if (string.Equals(key, "GameOption_PollutionEnabled", StringComparison.OrdinalIgnoreCase) && IsFalseToken(val))
        {
            return CurrentRulesPanel.IsPollutionEndGameDisabledWithActiveAtmosphere(view, rules)
                ? " [disables Pollution EndGame trigger even if ActivationSwitches lists Pollution enabled; Atmosphere/Territory pollution tiers remain active]"
                : " [disables Pollution EndGame trigger even if ActivationSwitches lists Pollution enabled]";
        }
        return string.Empty;
    }

    internal static string? FormatViewSessionOverridesLine(EmpireCompleteHumanView? view)
    {
        var conds = view?.Meta?.EndGame?.Conditions;
        if (conds is not { Count: > 0 }) return null;
        bool pollEnabled = conds.Any(c => c != null && !c.IsHidden && c.IsEnabled == true && IsPollutionCondition(c.TypeName, c.DefinitionName));
        if (!pollEnabled) return null;
        if (EnginePanelInspector.IsPollutionEndGameDisabledWithActiveAtmosphere(view))
            return "- **Effective Session Overrides**: `Pollution` end-game trigger is overridden inactive by match pollution settings even though the EndGameDefinition switch above shows `enabled=True` (Atmosphere/Territory pollution tiers remain active). Check `view_panel(tab=\"rules\", targetId=\"speed_endgame\")` for full GameOption overrides (including `GameOption_VassalizationEnabled`).";
        if (EnginePanelInspector.IsPollutionDisabledInMatch(view))
            return "- **Effective Session Overrides**: `Pollution` end-game trigger is overridden inactive because pollution is disabled in this match even though the EndGameDefinition switch above shows `enabled=True`. Check `view_panel(tab=\"rules\", targetId=\"speed_endgame\")` for full GameOption overrides.";
        return null;
    }
}
