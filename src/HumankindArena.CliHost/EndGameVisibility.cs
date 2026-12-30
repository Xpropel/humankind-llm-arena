using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// Older Bridge snapshots mirrored condition values into top-level fields.
// Filtering the list alone would still disclose a hidden timer or its trigger.
internal static class EndGameVisibility
{
    // Older archives kept the public pollution readings inside a summary object.
    // Never reuse its empire identifiers or sovereign counts for player displays.
    internal static LastHumanStandingProgressDto? ArchivedPollution(EmpireCompleteHumanView? view)
    {
        var end=view?.Meta?.EndGame;
        if (end?.LastHumanStanding?.PollutionTriggerEnabled!=true ||
            ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17) ||
            view!.Economy?.PollutionEnabled==false ||
            view.UnavailableSections?.Contains("Domain3.Economy")==true ||
            end.Conditions?.Any(c=>c!=null && !c.IsHidden && c.IsEnabled==true && c.TypeName=="Pollution")!=true)
            return null;
        return end.LastHumanStanding;
    }

    internal static bool HasEnabledPublicTurnLimit(EndGameStatusDto end) =>
        HasPublicTurnLimit(end) &&
        end.Conditions?.Any(c => c != null && !c.IsHidden &&
            string.Equals(c.TypeName, "TurnLimit", StringComparison.OrdinalIgnoreCase) &&
            c.IsEnabled == false) != true;

    // Matches EndGameController.SetEndGameCondition (conv.i4 truncate) vs
    // EndGameCondition_TurnLimit.GetTurnLimit (Mathf.CeilToInt) using float32 arithmetic ([ERRATA-5]).
    internal static bool TryComputeTurnLimitB8(
        int baseTurnLimit,
        float endGameTurnLimitMultiplier,
        out int truncatedLimit,
        out int ceilLimit)
    {
        truncatedLimit = 0;
        ceilLimit = 0;
        if (baseTurnLimit <= 0 || !float.IsFinite(endGameTurnLimitMultiplier) || endGameTurnLimitMultiplier <= 0f)
            return false;
        float product = (float)baseTurnLimit * endGameTurnLimitMultiplier;
        if (!float.IsFinite(product) || product <= 0f || product >= int.MaxValue)
            return false;
        truncatedLimit = (int)product;
        float ceiled = MathF.Ceiling(product);
        if (!float.IsFinite(ceiled) || ceiled >= int.MaxValue)
            return false;
        ceilLimit = (int)ceiled;
        return true;
    }

    internal static string? TryReadNoteValue(EndGameConditionDto? condition, string prefix)
    {
        if (condition?.ParameterNotes == null || string.IsNullOrEmpty(prefix)) return null;
        foreach (string? note in condition.ParameterNotes)
        {
            if (note != null && note.StartsWith(prefix, StringComparison.Ordinal) && note.Length > prefix.Length)
                return note[prefix.Length..].Trim();
        }
        return null;
    }

    internal static int? TryReadPositiveNoteInt(EndGameConditionDto? condition, string prefix)
    {
        string? raw = TryReadNoteValue(condition, prefix);
        return raw != null && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n > 0
            ? n
            : null;
    }

    internal static string VisibleSummary(EmpireCompleteHumanView? view, bool compact = false)
    {
        var end = view?.Meta?.EndGame;
        if (end == null || view!.UnavailableSections?.Contains("Domain1.Meta") == true)
            return string.Empty;

        var parts = new List<string>(5);
        if (HasEnabledPublicTurnLimit(end) && end.TurnLimit is int turnLimit && view.Meta.Turn >= 0)
        {
            int remaining = Math.Max(0, turnLimit - view.Meta.Turn);
            var tlCond = end.Conditions?.FirstOrDefault(c => c != null && !c.IsHidden && c.IsEnabled == true &&
                (string.Equals(c.TypeName, "TurnLimit", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(c.DefinitionName, "EndGameCondition_TurnLimit", StringComparison.OrdinalIgnoreCase)));
            int? ceilNote = TryReadPositiveNoteInt(tlCond, "EffectiveTurnLimitCeil=");
            string b8Tail = ceilNote is int ceilLimit && ceilLimit != turnLimit
                ? (compact
                    ? FormattableString.Invariant($" (B8:trunc={turnLimit}/ceil={ceilLimit})")
                    : FormattableString.Invariant($" (B8: controller trunc={turnLimit} vs GetTurnLimit ceil={ceilLimit})"))
                : (tlCond?.TurnLimit is int baseTl && baseTl > 0 && baseTl != turnLimit && !compact
                    ? " (B8: controller truncates (int)((float)base*mult) vs GetTurnLimit CeilToInt)"
                    : string.Empty);
            parts.Add(compact
                ? FormattableString.Invariant($"TurnsRem={remaining}{b8Tail}")
                : FormattableString.Invariant($"Turns remaining={remaining}{b8Tail}"));
        }

        bool hasElim = end.Conditions?.Any(c => c != null && !c.IsHidden && c.IsEnabled == true &&
            EndGameRuleText.IsEmpireEliminatedRule(c)) == true;
        bool elimScoped = hasElim && end.Conditions!.Any(c => c != null && !c.IsHidden && c.IsEnabled == true &&
            EndGameRuleText.IsEmpireEliminatedRule(c) &&
            EndGameRuleText.HasOptionalEmpireIndexes(c));
        bool elimB4Annotated = false;
        bool hasVassal = end.Conditions?.Any(c => c != null && !c.IsHidden && c.IsEnabled == true &&
            EndGameRuleText.IsVassalRule(c)) == true;

        if (hasElim || hasVassal)
        {
            var proximity = EndGameViewerProgress.ReadProximity(view);
            if (proximity.StandingsValid)
            {
                bool allMajorsKnown = proximity.KnownMajorEmpireCount == proximity.TotalMajorEmpireCount;
                if (hasElim)
                {
                    string ruleTail = elimScoped ? "scenario-scoped" : "EmpireEliminated requires <=1 living";
                    string b4Suffix = elimScoped
                        ? (compact ? " [B4:.Length]" : " [B4: OptionalEmpireIndexes uses .Length only -> MajorEmpires[0..len-1]]")
                        : string.Empty;
                    elimB4Annotated = elimScoped;
                    if (compact)
                    {
                        parts.Add((allMajorsKnown
                            ? FormattableString.Invariant($"Living={proximity.KnownLivingMajorCount}/{proximity.TotalMajorEmpireCount} (elim={proximity.KnownEliminatedMajorCount})")
                            : FormattableString.Invariant($"Living={proximity.KnownLivingMajorCount}/{proximity.KnownMajorEmpireCount} known ({proximity.TotalMajorEmpireCount - proximity.KnownMajorEmpireCount} unmet, elim={proximity.KnownEliminatedMajorCount})")) + b4Suffix);
                    }
                    else if (allMajorsKnown)
                    {
                        parts.Add(FormattableString.Invariant(
                            $"Living majors in public standings={proximity.KnownLivingMajorCount}/{proximity.TotalMajorEmpireCount} (eliminated={proximity.KnownEliminatedMajorCount}; {ruleTail})") + b4Suffix);
                    }
                    else
                    {
                        int unmet = proximity.TotalMajorEmpireCount - proximity.KnownMajorEmpireCount;
                        parts.Add(FormattableString.Invariant(
                            $"Living majors in known standings={proximity.KnownLivingMajorCount}/{proximity.KnownMajorEmpireCount} known ({proximity.TotalMajorEmpireCount} total, {unmet} unmet; known eliminated={proximity.KnownEliminatedMajorCount}; {ruleTail})") + b4Suffix);
                    }
                }

                if (hasVassal && proximity.DiplomacyAvailable)
                {
                    if (proximity.VerifiedLiegeEmpireIndex is int liege)
                    {
                        parts.Add(compact
                            ? FormattableString.Invariant($"You(E{view.Meta.EmpireIndex})=vassal of E{liege}")
                            : FormattableString.Invariant($"Your vassalage status: You (E{view.Meta.EmpireIndex}) are a direct vassal of E{liege}"));
                    }
                    else if (proximity.DirectVassalEmpireIndices.Count > 0)
                    {
                        string ties = string.Join(",", proximity.DirectVassalEmpireIndices.Select(i => "E" + i));
                        int otherLiving = Math.Max(0, proximity.SelfAlive
                            ? proximity.KnownLivingMajorCount - 1
                            : proximity.KnownLivingMajorCount);
                        if (compact)
                        {
                            parts.Add(allMajorsKnown
                                ? FormattableString.Invariant($"DirectVassals={proximity.DirectVassalEmpireIndices.Count}/{otherLiving} [{ties}]")
                                : FormattableString.Invariant($"DirectVassals={proximity.DirectVassalEmpireIndices.Count} [{ties}]"));
                        }
                        else if (allMajorsKnown)
                        {
                            parts.Add(FormattableString.Invariant(
                                $"Direct vassals={proximity.DirectVassalEmpireIndices.Count}/{otherLiving} other living majors (direct diplomatic ties=[{ties}])"));
                        }
                        else
                        {
                            int unmet = proximity.TotalMajorEmpireCount - proximity.KnownMajorEmpireCount;
                            parts.Add(FormattableString.Invariant(
                                $"Direct vassals={proximity.DirectVassalEmpireIndices.Count} (known other living={otherLiving}, {unmet} unmet; direct diplomatic ties=[{ties}])"));
                        }
                    }
                }
            }
        }

        var b4Other = end.Conditions?
            .Where(c => c != null && !c.IsHidden && c.IsEnabled == true &&
                EndGameRuleText.HasOptionalEmpireIndexesBugB4(c) &&
                EndGameRuleText.HasOptionalEmpireIndexes(c) &&
                !(elimB4Annotated && EndGameRuleText.IsEmpireEliminatedRule(c)))
            .Select(c => !string.IsNullOrWhiteSpace(c.TypeName) ? c.TypeName : c.DefinitionName)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (b4Other is { Count: > 0 })
        {
            string names = string.Join(",", b4Other);
            parts.Add(compact
                ? $"B4({names}):.Length-only"
                : $"B4({names}): OptionalEmpireIndexes uses .Length only (MajorEmpires[0..len-1])");
        }

        var archived=ArchivedPollution(view);
        if (archived!=null)
        {
            var stock=ConstructionDuration.ObservedAmount(archived.GlobalPollutionStockExact,archived.GlobalPollutionStock);
            var target=ConstructionDuration.ObservedAmount(archived.GlobalPollutionThresholdExact,archived.GlobalPollutionThreshold);
            if (stock>=0 && target>=0) parts.Add(FormattableString.Invariant($"Archived global pollution={stock:G29}/{target:G29}"));
        }
        return string.Join(" | ",parts);
    }

    internal static bool HasPublicTurnLimit(EndGameStatusDto end) =>
        end.IsEndless != true && end.TurnLimit > 0 && end.TurnLimit < int.MaxValue && end.Conditions?.Any(c => c != null && c.IsHidden &&
            (c.TurnLimit == end.TurnLimit || string.Equals(c.TypeName, "TurnLimit", StringComparison.OrdinalIgnoreCase))) != true;

    internal static bool HasPublicTrigger(EndGameStatusDto end) =>
        !string.IsNullOrWhiteSpace(end.TriggeredConditionType) &&
        (BridgeViewerSafetyRules.CanExposeFinalRankings(end.EndGameStatus) ||
         end.Conditions?.Any(c => c != null && c.IsHidden && (c.IsTriggered == true ||
             string.Equals(c.TypeName, end.TriggeredConditionType, StringComparison.OrdinalIgnoreCase))) != true);
}
