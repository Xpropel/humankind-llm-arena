using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class CurrentRulesPanel
{
    /// <summary>
    /// Formats engine-verified end-game condition bug warnings (B3, B7, B8, Q1) for rules/speed_endgame
    /// without growing CurrentRulesPanel.Sections.cs past its strict 890-line ceiling.
    /// Hidden conditions on the viewer snapshot are never inspected or disclosed.
    /// </summary>
    internal static string FormatEndGameConditionWarnings(
        EmpireCompleteHumanView? view,
        MatchRulesSnapshotDto? rules,
        EndGameConditionRuleDto? condition)
    {
        if (condition == null) return string.Empty;
        var warnings = new List<string>(3);

        if (IsSpaceRaceCondition(condition.TypeName, condition.DefinitionName))
        {
            string state = condition.IsEnabled == false
                ? "configured disabled, still active"
                : (condition.IsEnabled == null ? "activation unknown, still active" : "active");
            warnings.Add(
                $"B3 warning ({state}): both TriggerEndGameAtEndOfTurn(13) and SimulationEventRaised_EmpireWideConstructionStarted ignore EndGameConditionActivation[i]; IsValid() always false");
        }
        else if (IsTurnLimitCondition(condition.TypeName, condition.DefinitionName) && condition.IsEnabled == true)
        {
            var viewCond = FindVisibleViewCondition(view, condition.TypeName, condition.DefinitionName);
            string? firstDelay = EndGameVisibility.TryReadNoteValue(viewCond, "FirstNotificationDelay=");
            string? secondDelay = EndGameVisibility.TryReadNoteValue(viewCond, "SecondNotificationDelay=");
            string delayDetail = firstDelay != null || secondDelay != null
                ? $" (first={firstDelay ?? "unknown"}, second={secondDelay ?? "unknown"})"
                : string.Empty;
            warnings.Add(
                $"B7 (SecondNotificationDelayBug): engine reads FirstNotificationDelay twice in TryNotify, so branch 2 (LastNotification) is dead code even when First == Second{delayDetail}");

            string? b8Warning = FormatTurnLimitB8Warning(view, rules, condition, viewCond);
            if (!string.IsNullOrEmpty(b8Warning))
                warnings.Add(b8Warning);
        }
        else if (IsVassalCondition(condition.TypeName, condition.DefinitionName) && condition.IsEnabled == true &&
                 !IsHiddenInView(view, condition.TypeName, condition.DefinitionName))
        {
            // Matches EndGameRuleText.Describe Q1 wording so rules:speed_endgame exposes it offline too.
            warnings.Add(
                "NumberOfConcurentTurnBeforeEnd unused; Q1: TryNotify suppresses approaching alert when aliveCount == 2");
            if (EndGameEffectiveTriggers.IsVassalizationDisabledBySession(rules))
                warnings.Add(
                    "overridden inactive by GameOption_VassalizationEnabled=False (vassalization disabled in this session; cannot trigger endgame)");
        }

        return warnings.Count == 0 ? string.Empty : " | [" + string.Join("; ", warnings) + "]";
    }

    private static string? FormatTurnLimitB8Warning(
        EmpireCompleteHumanView? view,
        MatchRulesSnapshotDto? rules,
        EndGameConditionRuleDto condition,
        EndGameConditionDto? viewCond)
    {
        int? baseTl = condition.TurnLimit is int cb && cb > 0
            ? cb
            : (viewCond?.TurnLimit is int vb && vb > 0 ? (int?)vb : null);
        float? mult = rules?.GameSpeed?.EndGameTurnLimitMultiplier is float m && float.IsFinite(m) && m > 0f
            ? (float?)m
            : null;
        int? liveLimit = rules?.EndGame?.TurnLimit is int rl && rl > 0
            ? rl
            : (view?.Meta?.EndGame?.TurnLimit is int vl && vl > 0 ? (int?)vl : null);
        int? ceilNote = EndGameVisibility.TryReadPositiveNoteInt(viewCond, "EffectiveTurnLimitCeil=");

        if (baseTl is int b && mult is float mf &&
            EndGameVisibility.TryComputeTurnLimitB8(b, mf, out int truncLimit, out int ceilLimit))
        {
            if (truncLimit != ceilLimit)
            {
                string liveTail = liveLimit is int live && live != truncLimit
                    ? FormattableString.Invariant($", live={live}")
                    : string.Empty;
                return FormattableString.Invariant(
                    $"B8 MISMATCH: EndGameController.SetEndGameCondition truncates (int)((float){b}*{FloatValue(mf)})={truncLimit}, while EndGameCondition_TurnLimit.GetTurnLimit CeilToInt={ceilLimit}{liveTail}");
            }
            if (ceilNote is int cn && liveLimit is int lt && cn != lt)
                return FormattableString.Invariant(
                    $"B8 MISMATCH: controller trunc={lt} vs GetTurnLimit ceil={cn}");
            return null;
        }

        if (ceilNote is int noteCeil && liveLimit is int observedLive && noteCeil != observedLive)
            return FormattableString.Invariant(
                $"B8 MISMATCH: controller trunc={observedLive} vs GetTurnLimit ceil={noteCeil}");

        return null;
    }

    private static bool IsSpaceRaceCondition(string? typeName, string? definitionName) =>
        string.Equals(typeName, "SpaceRace", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(definitionName, "EndGameCondition_SpaceRace", StringComparison.OrdinalIgnoreCase);

    private static bool IsTurnLimitCondition(string? typeName, string? definitionName) =>
        string.Equals(typeName, "TurnLimit", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(definitionName, "EndGameCondition_TurnLimit", StringComparison.OrdinalIgnoreCase);

    private static bool IsVassalCondition(string? typeName, string? definitionName) =>
        string.Equals(typeName, "AllEmpireVassalized", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(typeName, "AllPlayerVassalized", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(definitionName, "EndGameCondition_AllPlayerVassalized", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(definitionName, "EndGameCondition_AllEmpireVassalized", StringComparison.OrdinalIgnoreCase);

    private static bool MatchesCondition(EndGameConditionDto vc, string? typeName, string? definitionName) =>
        (!string.IsNullOrWhiteSpace(typeName) && string.Equals(vc.TypeName, typeName, StringComparison.OrdinalIgnoreCase)) ||
        (!string.IsNullOrWhiteSpace(definitionName) && string.Equals(vc.DefinitionName, definitionName, StringComparison.OrdinalIgnoreCase));

    private static bool IsHiddenInView(
        EmpireCompleteHumanView? view,
        string? typeName,
        string? definitionName) =>
        view?.Meta?.EndGame?.Conditions?.Any(vc => vc != null && vc.IsHidden && MatchesCondition(vc, typeName, definitionName)) == true;

    private static EndGameConditionDto? FindVisibleViewCondition(
        EmpireCompleteHumanView? view,
        string? typeName,
        string? definitionName) =>
        view?.Meta?.EndGame?.Conditions?.FirstOrDefault(vc => vc != null && !vc.IsHidden && MatchesCondition(vc, typeName, definitionName));
}
