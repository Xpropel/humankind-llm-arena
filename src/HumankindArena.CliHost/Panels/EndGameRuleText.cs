using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// Public rules for the supported Mercury build. These describe the configured conditions without
/// evaluating them, reading other players' state or running simulation code. In particular, Mercury's
/// AllPlayerVassalized check does not consume NumberOfConcurentTurnBeforeEnd (Q1), SpaceRace ignores
/// activation flags (B3), and OptionalEmpireIndexes on 4 subclasses uses .Length only (B4).
/// </summary>
internal static class EndGameRuleText
{
    private const string OptionalIndexesPrefix = "OptionalEmpireIndexes=";

    internal static bool IsVassalRule(EndGameConditionDto rule) =>
        rule.TypeName is "AllEmpireVassalized" or "AllPlayerVassalized";

    internal static bool IsSpaceRaceRule(EndGameConditionDto rule) =>
        rule.TypeName is "SpaceRace" || rule.DefinitionName is "EndGameCondition_SpaceRace";

    internal static bool IsEmpireEliminatedRule(EndGameConditionDto rule) =>
        rule.TypeName is "EmpireEliminated" || rule.DefinitionName is "EndGameCondition_EmpireEliminated";

    internal static bool HasOptionalEmpireIndexesBugB4(EndGameConditionDto rule) =>
        rule.TypeName is "DeedAccomplished" or "EmpireEliminated" or "SpecificDiplomaticRelation" or "ValueThreshold" ||
        rule.DefinitionName is "EndGameCondition_DeedAccomplished" or "EndGameCondition_EmpireEliminated" or
            "EndGameCondition_SpecificDiplomaticRelation" or "EndGameCondition_ValueTreshold";

    internal static bool HasOptionalEmpireIndexes(EndGameConditionDto rule) =>
        rule.ParameterNotes?.Any(note =>
            note != null &&
            note.StartsWith(OptionalIndexesPrefix, StringComparison.Ordinal) &&
            note.Length > OptionalIndexesPrefix.Length) == true;

    internal static string Describe(EndGameStatusDto end)
    {
        var rules = new List<string>();
        foreach (var rule in end.Conditions ?? new())
        {
            if (rule == null || rule.IsHidden) continue;
            if (IsSpaceRaceRule(rule))
            {
                string state = rule.IsEnabled == false
                    ? " (configured disabled, still active)"
                    : (rule.IsEnabled == null ? " (activation unknown, still active)" : string.Empty);
                rules.Add($"SpaceRace B3 warning{state}: both TriggerEndGameAtEndOfTurn(13) and SimulationEventRaised_EmpireWideConstructionStarted ignore EndGameConditionActivation[i] (IsValid() always false)");
                continue;
            }
            if (rule.IsEnabled != true) continue;
            if (IsEmpireEliminatedRule(rule))
            {
                bool scoped = HasOptionalEmpireIndexes(rule);
                rules.Add(scoped
                    ? "EmpireEliminated requires zero survivors in its scenario group (B4: OptionalEmpireIndexes uses .Length only — engine indexes Sandbox.MajorEmpires[0..len-1], not the specified indices)"
                    : "EmpireEliminated requires at most one living Major, counting vassals as alive");
            }
            else if (IsVassalRule(rule))
                rules.Add("AllEmpireVassalized requires one Major to hold all other living Majors as direct vassals, with no holding period (NumberOfConcurentTurnBeforeEnd unused; Q1: TryNotify suppresses approaching alert when aliveCount == 2)");
            else if (rule.TypeName == "Pollution")
                rules.Add("Pollution requires global stock >= the end-game threshold while pollution is active");
            else if (HasOptionalEmpireIndexesBugB4(rule) && HasOptionalEmpireIndexes(rule))
            {
                string label = !string.IsNullOrWhiteSpace(rule.TypeName) ? rule.TypeName : rule.DefinitionName;
                rules.Add($"{label} B4 warning: OptionalEmpireIndexes uses .Length only (engine indexes Sandbox.MajorEmpires[0..len-1], not the specified indices)");
            }
        }
        if (rules.Count == 0) return string.Empty;
        return string.Join(". ", rules.Distinct()) +
            ". Separately, an elimination leaving no human-controlled Major alive ends play immediately.";
    }
}
