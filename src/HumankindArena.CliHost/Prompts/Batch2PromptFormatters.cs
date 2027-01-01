using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// Batch 2 (P0-B) prompt formatters. Every helper is a pure function of the already-extracted
/// <see cref="EmpireCompleteHumanView"/>: identical input always yields identical text (four-empire
/// symmetry, no hidden state, no I/O). All helpers are strictly conditional — they return an empty
/// string when the underlying engine data is absent, so legacy/archived human views and the existing
/// Batch 1 prompt assertions stay byte-identical. Missing engine values are rendered as "Unknown";
/// nothing is estimated or guessed. Foreign-only data is never rendered (viewer FoW contracts are
/// already enforced by the Bridge extractors).
/// </summary>
public static partial class TurnPromptAssembler
{
    // =============================================================================================
    // [L2.1] Pruned action tools / tool availability summary
    // =============================================================================================

    /// <summary>Maximum number of pruned-tool entries rendered by <see cref="FormatToolAvailabilitySummary"/>.</summary>
    public const int ToolAvailabilityMaxItems = 6;

    /// <summary>Hard character cap for the pruned-tool summary line.</summary>
    public const int ToolAvailabilityMaxChars = 600;

    /// <summary>
    /// [L2.1] Compact pruned-tool summary (≤6 entries, ≤600 chars, reason → next-step hint).
    /// Delegates to the canonical shared availability formatter
    /// <see cref="ActionAvailabilityEvaluator.FormatToolAvailabilitySummary(IReadOnlyDictionary{string, string}, EmpireCompleteHumanView, int, int)"/>
    /// (same fixed-tool/bridge-version filters, already-explained exclusions and reason→next-step hints as the
    /// dynamic tool palette) so prompt / map / panel vocabulary can never diverge. Entries already explained by
    /// a dedicated [L2] domain line are excluded there. Returns an empty string when nothing useful remains
    /// (legacy default path keeps the prompt identical).
    /// </summary>
    public static string FormatToolAvailabilitySummary(IReadOnlyDictionary<string, string>? excludedTools)
        => FormatToolAvailabilitySummary(excludedTools, null);

    /// <inheritdoc cref="FormatToolAvailabilitySummary(IReadOnlyDictionary{string, string})"/>
    /// <param name="excludedTools">Tool name → exclusion reason (from the dynamic tool palette).</param>
    /// <param name="view">Optional viewer state; passed through for context-aware pruning hints.</param>
    public static string FormatToolAvailabilitySummary(
        IReadOnlyDictionary<string, string>? excludedTools,
        EmpireCompleteHumanView? view)
        => ActionAvailabilityEvaluator.FormatToolAvailabilitySummary(
            excludedTools, view, ToolAvailabilityMaxItems, ToolAvailabilityMaxChars);

    /// <summary>Policy-aware tool availability summary; legacy 80K keeps 6/600, HighCapacity1M70 scales cleanly.</summary>
    public static string FormatToolAvailabilitySummary(
        IReadOnlyDictionary<string, string>? excludedTools,
        EmpireCompleteHumanView? view,
        PromptBudgetPolicy? policy)
    {
        var (maxItems, maxChars) = (policy ?? PromptBudgetPolicy.Legacy80K).ResolveToolAvailabilityLimits();
        return ActionAvailabilityEvaluator.FormatToolAvailabilitySummary(excludedTools, view, maxItems, maxChars);
    }

    // =============================================================================================
    // [L2.3] End-game rules / status / Last-Human-Standing public progress / final rankings
    // =============================================================================================

    private static string FormatEndGameDefinitionLabel(string definitionName)
    {
        string trimmed = definitionName.Trim();
        const string prefix = "EndGameDefinition_";
        if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[prefix.Length..];
        return trimmed.Length == 0 ? "Unknown" : trimmed;
    }

    private static string FormatEndGameConditionTag(EndGameConditionDto condition, LastHumanStandingProgressDto? lhs, string progress)
    {
        var parts = new List<string>(4);
        if (condition.TurnLimit > 0) parts.Add($"BaseTurnLimit={condition.TurnLimit}");
        bool isPollutionCondition =
            string.Equals(condition.TypeName, "Pollution", StringComparison.OrdinalIgnoreCase) ||
            (condition.DefinitionName != null && condition.DefinitionName.IndexOf("Pollution", StringComparison.OrdinalIgnoreCase) >= 0);
        if (isPollutionCondition && ConstructionDuration.ObservedAmount(lhs?.GlobalPollutionThresholdExact, lhs?.GlobalPollutionThreshold) is decimal limit)
        {
            // Patrol #95 (FB#6): Bridge v0.6.3 stored Pollution.FirstNotificationPollutionDelta (e.g. 300)
            // in ValueThreshold instead of the real GlobalEndGamePollutionThreshold (e.g. 30000).
            // Prefer the archived public threshold over the notification lead delta.
            parts.Add($"EndGameThreshold={limit:0.###}");
        }
        else if (ConstructionDuration.ObservedAmount(condition.ValueThresholdExact, condition.ValueThreshold) is decimal threshold)
        {
            string thresholdKind = string.IsNullOrWhiteSpace(condition.ThresholdType) ? "Threshold" : condition.ThresholdType;
            parts.Add($"{thresholdKind}={threshold:0.###}");
        }
        if (condition.EraLimit >= 0) parts.Add($"EraLimit={condition.EraLimit}");
        if (condition.EraStarLevelThresholdByCategory > 0) parts.Add($"StarLevelPerCategory={condition.EraStarLevelThresholdByCategory}");
        if (condition.RequiredTechnologies is { Count: > 0 })
        {
            var reqTechs = condition.RequiredTechnologies.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (reqTechs.Count > 0)
                parts.Add($"RequiredTechnologies=[{string.Join(", ", reqTechs)}]");
        }
        if (!EndGameRuleText.IsVassalRule(condition) && condition.NumberOfConcurentTurnBeforeEnd >= 0) parts.Add($"TurnsBeforeEnd={condition.NumberOfConcurentTurnBeforeEnd}");
        if (condition.IsMetKnown && condition.IsMet.HasValue) parts.Add($"IsMet={condition.IsMet}");
        if (condition.IsTriggered == true) parts.Add("TRIGGERED");
        if (!string.IsNullOrWhiteSpace(progress)) parts.Add(progress.Trim());

        string label = !string.IsNullOrWhiteSpace(condition.TypeName)
            ? condition.TypeName.Trim()
            : (!string.IsNullOrWhiteSpace(condition.DefinitionName) ? condition.DefinitionName.Trim() : "Unknown");
        return parts.Count == 0 ? label : $"{label}({string.Join(",", parts)})";
    }

    private static bool HasEndGameEngineData(EndGameStatusDto end)
    {
        return !string.IsNullOrWhiteSpace(end.DefinitionName)
            || !string.IsNullOrWhiteSpace(end.ActiveDefinitionName)
            || !string.IsNullOrWhiteSpace(end.EndGameStatus)
            || EndGameVisibility.HasPublicTurnLimit(end)
            || (end.Conditions != null && end.Conditions.Any(c => c != null && !c.IsHidden))
            || end.FinalRankingsAvailable;
    }

    /// <summary>
    /// [L2.3] Engine-truth end-game rule line: EndGameDefinition / EndGameStatus / TurnLimit / per-condition
    /// activation switches (an enabled condition is a RULE SWITCH, never progress or "met") and the
    /// viewer-safe Last-Human-Standing public progress. Returns "" for legacy views without engine data.
    /// </summary>
    internal static string FormatEndGameEngineRulesLine(EmpireCompleteHumanView view)
        => FormatEndGameEngineRulesLineCore(view, maxEnabledShown: 6, maxDisabledShown: 8);

    internal static string FormatEndGameEngineRulesLine(EmpireCompleteHumanView view, PromptBudgetPolicy? policy)
    {
        var effectivePolicy = policy ?? PromptBudgetPolicy.Legacy80K;
        return FormatEndGameEngineRulesLineCore(
            view,
            effectivePolicy.ResolveMaxEndGameEnabledShown(),
            effectivePolicy.ResolveMaxEndGameDisabledShown());
    }

    private static string FormatEndGameEngineRulesLineCore(EmpireCompleteHumanView view, int maxEnabledShown, int maxDisabledShown)
    {
        var end=view.Meta.EndGame;
        var archived=EndGameVisibility.ArchivedPollution(view);
        if (end == null || !HasEndGameEngineData(end)) return string.Empty;

        bool compactLive = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);
        var parts = new List<string>(10);
        string definitionName = !string.IsNullOrWhiteSpace(end.ActiveDefinitionName) ? end.ActiveDefinitionName : end.DefinitionName;
        if (!compactLive)
            parts.Add($"Definition=`{FormatEndGameDefinitionLabel(definitionName ?? string.Empty)}`");
        string status = end.EndGameStatus?.Trim() ?? string.Empty;
        parts.Add($"Status=`{(status.Length == 0 ? "Unknown" : status)}`");
        if (EndGameVisibility.HasPublicTurnLimit(end)) parts.Add($"TurnLimit=`{end.TurnLimit}`");
        if (end.IsEndless.HasValue && (!compactLive || end.IsEndless.Value)) parts.Add($"IsEndless={end.IsEndless}");
        if (EndGameVisibility.HasPublicTrigger(end)) parts.Add($"TriggeredCondition=`{end.TriggeredConditionType.Trim()}`");
        if (end.IsInPostEndGame.HasValue && (!compactLive || end.IsInPostEndGame.Value)) parts.Add($"IsInPostEndGame={end.IsInPostEndGame}");
        if (end.BlockContinueGame.HasValue && (!compactLive || end.BlockContinueGame.Value)) parts.Add($"BlockContinueGame={end.BlockContinueGame}");

        var enabled = new List<string>(8);
        var disabled = new List<string>(4);
        var unknown = new List<string>();
        if (end.Conditions != null)
        {
            foreach (var condition in end.Conditions)
            {
                if (condition == null || condition.IsHidden) continue;
                if (condition.IsEnabled == true)
                {
                    string progress = ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17) || condition.TypeName=="EmpireEliminated"
                        ? EndGameViewerProgress.Counter(view,condition) : (condition.ProgressText??"");
                    if (compactLive && progress.Contains("Known eliminations from standings=[]", StringComparison.Ordinal))
                        progress = string.Empty;
                    enabled.Add(FormatEndGameConditionTag(condition,archived,progress));
                }
                else (condition.IsEnabled.HasValue ? disabled : unknown).Add(!string.IsNullOrWhiteSpace(condition.TypeName) ? condition.TypeName.Trim() : "Unknown");
            }
        }
        if (enabled.Count > 0)
        {
            string enabledText = string.Join(compactLive ? ", " : "; ", enabled.Take(maxEnabledShown));
            if (enabled.Count > maxEnabledShown) enabledText += $"; +{enabled.Count - maxEnabledShown} more";
            parts.Add(compactLive
                ? $"Enabled=[{enabledText}] (switches, not progress)"
                : $"EnabledConditions=[{enabledText}] (enabled = rule switch only, NOT progress)");
        }
        else if (unknown.Count == 0 && disabled.Count > 0)
            parts.Add(compactLive ? "Enabled=[]" : "EnabledConditions=[]");
        else
            parts.Add(compactLive ? "Enabled=Unknown" : "EnabledConditions=Unknown (engine activation list unavailable)");
        if (unknown.Count > 0) parts.Add($"ActivationUnknown=[{string.Join(", ", unknown)}]");
        if (disabled.Count > 0) parts.Add($"{(compactLive ? "Disabled" : "DisabledConditions")}=[{string.Join(", ", disabled.Take(maxDisabledShown))}]");

        if (!compactLive)
        {
            var explanation = EndGameRuleText.Describe(end);
            if (explanation.Length > 0) parts.Add(explanation);
        }
        string summary=EndGameVisibility.VisibleSummary(view, compact: compactLive);
        if (summary.Length>0) parts.Add(summary);
        if (compactLive)
        {
            string overrideTag = EndGameEffectiveTriggers.FormatCompactPromptOverridesTag(view);
            string fullRulesPart = "Full rules: `view_panel(tab=\"rules\", targetId=\"speed_endgame\")`";
            if (overrideTag.Length > 0)
            {
                string withOverride = "- **End-Game Rules (engine truth)**: " + string.Join(" | ", parts) + " | " + overrideTag + " | " + fullRulesPart;
                if (withOverride.Length <= 318) parts.Add(overrideTag);
            }
            parts.Add(fullRulesPart);
        }

        return "- **End-Game Rules (engine truth)**: " + string.Join(" | ", parts);
    }

    /// <summary>
    /// [L2.3] Engine-authoritative final ranking. Emitted ONLY when <c>EndGameStatus == "EndGame"</c> and the
    /// engine filled the ranking arrays; before that the match outcome is never leaked into the prompt.
    /// </summary>
    internal static string FormatEndGameFinalRankingsLine(EndGameStatusDto? end)
    {
        if (end == null || !end.FinalRankingsAvailable) return string.Empty;
        if (!BridgeViewerSafetyRules.CanExposeFinalRankings(end.EndGameStatus)) return string.Empty;
        if (end.RankedEmpires == null || end.RankedEmpires.Count == 0) return string.Empty;

        var entries = new List<string>(end.RankedEmpires.Count);
        foreach (var ranked in end.RankedEmpires.OrderBy(r => r.Rank))
        {
            if (ranked == null) continue;
            string selfTag = ranked.IsSelf ? " **YOU**" : string.Empty;
            string nameTag = string.IsNullOrWhiteSpace(ranked.EmpireName) ? string.Empty : $" `{ranked.EmpireName}`";
            string fameTag = ConstructionDuration.ObservedAmount(ranked.FinalFameExact, ranked.FinalFame) is decimal points ? $"`{points:0.###}` Fame" : "Fame=Unknown";
            entries.Add($"#{ranked.Rank} E{ranked.EmpireIndex}{selfTag}{nameTag}: {fameTag}{(ranked.IsAlive == false ? ", eliminated" : "")}");
        }
        if (entries.Count == 0) return string.Empty;
        return "- **FINAL RANKINGS (engine authoritative — only exposed because `Status=EndGame`)**: " + string.Join("; ", entries);
    }

    // =============================================================================================
    // [L2.1]/[L2.4] Active sieges (participants get full fields; third parties get the public summary only)
    // =============================================================================================

    internal static bool HasEngineSiegeFields(SiegeSummaryDto siege)
    {
        return !string.IsNullOrWhiteSpace(siege.SiegeState)
            || !string.IsNullOrWhiteSpace(siege.ViewerRole)
            || siege.SiegeWorksMax > 0f
            || siege.SiegeWorksStock >= 0f;
    }

    private static string FormatSiegeStrengthTag(SiegeSummaryDto siege)
    {
        if (siege.BesiegersCombatStrength < 0f && siege.DefendersCombatStrength < 0f) return string.Empty;
        string besieger = siege.BesiegersCombatStrength >= 0f ? $"`{siege.BesiegersCombatStrength:0}`" : "Unknown";
        string defender = siege.DefendersCombatStrength >= 0f ? $"`{siege.DefendersCombatStrength:0}`" : "Unknown";
        return $"Strength: Besieger={besieger} vs Defender={defender}";
    }

    /// <summary>
    /// One compact siege telemetry line (no leading bullet). Participant rows include the actionable fields
    /// (`BattleGuid`/CanAssault/CanSortie/`SiegeEngineFailureFlags`); a third party only sees the public
    /// summary the human siege pin/tooltip exposes.
    /// </summary>
    internal static string FormatActiveSiegeTelemetryLine(SiegeSummaryDto siege)
    {
        if (siege == null) return string.Empty;
        string role = string.IsNullOrWhiteSpace(siege.ViewerRole) ? "Unknown" : siege.ViewerRole.Trim();
        bool participant = BridgeViewerSafetyRules.CanExposeSiegeFullFields(role);

        var parts = new List<string>(14);
        string name = !string.IsNullOrWhiteSpace(siege.SettlementName)
            ? MapIdentity.Name(siege.SettlementName)
            : (siege.SettlementGuid != 0UL ? $"Settlement#{siege.SettlementGuid}" : $"Siege#{siege.SiegeGuid}");
        string coord = siege.Column >= 0 && siege.Row >= 0 ? $"@({siege.Column},{siege.Row})" : string.Empty;
        parts.Add($"**{name}** {coord} role=`{role}` state=`{(string.IsNullOrWhiteSpace(siege.SiegeState) ? "Unknown" : siege.SiegeState.Trim())}`");
        if (participant && siege.BattleGuid != 0UL) parts.Add($"BattleId=`{siege.BattleGuid}`");
        else if (participant && siege.ViewerBattleSlot >= 0) parts.Add($"BattleIndex=`{siege.ViewerBattleSlot}`");

        // v0.6.5 (P0-1/RND-004): canonical works/militia/fatigue vocabulary shared with the panel and
        // map_hex. Militia=count/MilitiaMaximumSize, Fatigue=stock(/cap) are DIFFERENT engine quantities
        // (the old prompt used the militia size as the fatigue denominator).
        if (siege.SiegeWorksMax >= 0f || siege.SiegeWorksStock >= 0f)
        {
            if (siege.SiegeWorksStock == 0f && siege.SiegeWorksMax == 0f)
            {
                parts.Add(V065RenderFacts.FormatZeroSiegeWorksTag(siege, participant));
            }
            else
            {
                string stock = siege.SiegeWorksStock >= 0f ? V065RenderFacts.FormatEngineNumber(siege.SiegeWorksStock, "0.#") : "?";
                if (siege.SiegeWorksMax >= 0f)
                {
                    string max = V065RenderFacts.FormatEngineNumber(siege.SiegeWorksMax, "0.#");
                    string netTag = V065RenderFacts.IsEngineSentinel(siege.SiegeWorksNet)
                        ? string.Empty
                        : $" (Net={V065RenderFacts.FormatEngineNumber(siege.SiegeWorksNet, "+0.#;-0.#;0")}/t)";
                    parts.Add($"SiegeWorks=`{stock}/{max}`{netTag}");
                }
                else
                {
                    parts.Add($"SiegeWorksStock=`{stock}` (max=Unknown)");
                }
            }
        }
        if (siege.SettlementFortification >= 0f)
            parts.Add($"Fortification=`{V065RenderFacts.FormatEngineNumber(siege.SettlementFortification, "0.#")}`");
        string militiaTag = V065RenderFacts.FormatSiegeMilitiaTag(siege);
        if (militiaTag.Length > 0) parts.Add(militiaTag);
        if (participant)
        {
            // v0.6.7 (C-M4) + v0.6.8: engine siege-engines count is participant-only (no noisy SiegeEngines=Unknown for third parties).
            string enginesTag = V065RenderFacts.FormatSiegeEnginesTag(siege);
            if (enginesTag.Length > 0) parts.Add(enginesTag);
            string fatigueTag = V065RenderFacts.FormatSiegeFatigueTag(siege);
            if (fatigueTag.Length > 0) parts.Add(fatigueTag);
        }
        string improvementTag = V065RenderFacts.FormatSiegeFortificationNameTag(siege);
        if (improvementTag.Length > 0) parts.Add(improvementTag);
        string strengthTag = FormatSiegeStrengthTag(siege);
        if (strengthTag.Length > 0) parts.Add(strengthTag);
        string provenanceTag = V065RenderFacts.FormatSiegeProvenanceTag(siege);
        if (provenanceTag.Length > 0) parts.Add(provenanceTag);

        if (participant)
        {
            parts.Add($"CanAssault=`{siege.CanLaunchAssault?.ToString() ?? "Unknown"}`, CanSortie=`{siege.CanLaunchSortie?.ToString() ?? "Unknown"}`");
            if (siege.WaitingForBesiegerFirstAction == true) parts.Add("WaitingForBesiegerFirstAction=True");
            if (!string.IsNullOrWhiteSpace(siege.SiegeEngineFailureFlags) && !IsNoneFlag(siege.SiegeEngineFailureFlags))
                parts.Add($"SiegeEngineFailureFlags=`{ShortFailureFlags(siege.SiegeEngineFailureFlags)}`");
            if (siege.BesiegingArmyGuids != null && siege.BesiegingArmyGuids.Count > 0)
                parts.Add($"BesiegingArmies=`{siege.BesiegingArmyGuids.Count}`");
            if (siege.DefendingArmyGuids != null && siege.DefendingArmyGuids.Count > 0)
                parts.Add($"DefendingArmies=`{siege.DefendingArmyGuids.Count}`");
        }
        else
        {
            if (siege.BesiegerEmpireIndex >= 0 && siege.DefenderEmpireIndex >= 0)
                parts.Add($"E{siege.BesiegerEmpireIndex} vs E{siege.DefenderEmpireIndex} (third-party public view — no action inputs)");
        }
        return string.Join(" | ", parts);
    }

    /// <summary>
    /// [L2.4] Per-settlement ACTIVE SIEGE line. With engine siege fields present the participant sees the full
    /// telemetry; else the legacy Batch-1 text is kept verbatim (old Bridge snapshots stay compatible).
    /// </summary>
    internal static string FormatSettlementActiveSiegeLine(SiegeSummaryDto siege)
    {
        if (siege == null) return string.Empty;
        if (HasEngineSiegeFields(siege))
            return $"- **[ACTIVE SIEGE]** {FormatActiveSiegeTelemetryLine(siege)}";
        return $"- **[ACTIVE SIEGE]** Besieged by Empire #{siege.MainBesiegerEmpireIndex} (`BattleIndex={siege.ViewerBattleSlot}`, Militia=`{siege.MilitiaUnitsCount}`, SiegeEngines=`{siege.SiegeEnginesCount}`)!";
    }

    // =============================================================================================
    // [L2.9] Own-army upgrade / heal diagnostics
    // =============================================================================================

    /// <summary>
    /// [L2.9] Own-army upgrade/heal legality diagnostics (no leading bullet; caller prefixes it).
    /// Rendered only when there is a real upgrade decision to expose (candidate/ready units or engine
    /// blocker flags) or a damaged army whose heal is blocked; untouched armies add nothing.
    /// </summary>
    internal static string FormatArmyUpgradeHealDiagnosticsLine(ArmyCompleteState? army, EmpireCompleteHumanView? view = null)
    {
        if (army == null) return string.Empty;
        if (view != null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17))
            return EnginePanelInspector.FormatOwnArmyCareRowsWithReason(army, view, true).TrimStart(',', ' ');
        var parts = new List<string>(4);
        // v0.6.5 (P1-7 / RND-005): one aggregation over the SAME engine sources as the military panel —
        // army-level CanUpgradeAnyNow/UpgradeFailureFlags first, then per-unit UpgradeFailureFlags /
        // UpgradeBlockedReason joined (distinct) and per-unit Money cost summed. NEVER fabricates
        // `NoUpgradeAvailable`: when the engine exposes no reason we say "none readable" and point at the panel.
        var upgradeFacts = V065RenderFacts.EvaluateArmyUpgrade(army);
        bool hasUpgradeDecision = upgradeFacts.HasDecision;

        if (EnginePanelInspector.IsBridgeV063BrokenNoMilitaryUnitsUpgradeDiag(army))
        {
            var candUnits = army.Units.Where(u => u != null && (u.HasUpgrade == true || !string.IsNullOrWhiteSpace(u.UpgradeDefinitionName))).ToList();
            if (candUnits.Count > 0)
            {
                float? estCost = candUnits.All(u => u.UpgradeCost >= 0f) ? candUnits.Sum(u => u.UpgradeCost) : null;
                if (army.HasUpgradeRightHere == false)
                    parts.Add($"**Upgrade LOCKED** (flags=`UpgradeUnavailableAtPosition`, TotalCost=`{V065RenderFacts.FormatEngineNumber(estCost)}` Money)");
                else
                    parts.Add($"**Upgrade Candidates ({candUnits.Count} unit(s), Cost=`{V065RenderFacts.FormatEngineNumber(estCost)}` Money — verifies Money + Strategic access at execution)** => `army_upkeep(op=\"upgrade\")`");
            }
        }
        else if (hasUpgradeDecision)
        {
            string priceLabel = army.UpgradeBudgetLimited == true ? "individually affordable, subset only, FullSetCost" : "TotalCost";
            string costTag = upgradeFacts.SummedUnitCost >= 0f
                ? $", {priceLabel}=`{V065RenderFacts.FormatEngineNumber(upgradeFacts.SummedUnitCost)}` Money"
                : ", TotalCost=Unknown";
            if (upgradeFacts.IsReady)
            {
                int ready = Math.Max(0, upgradeFacts.ReadyUnits);
                int candidates = Math.Max(upgradeFacts.CandidateUnits, ready);
                string counts = candidates > 0 ? $"{ready}/{candidates} unit(s)" : "ready unit(s)";
                parts.Add($"**Upgrade READY ({counts})**{costTag} => `army_upkeep(op=\"upgrade\")`");
            }
            else
            {
                // Engine army flags are authoritative; else aggregate the per-unit blockers; never a fake
                // `NoUpgradeAvailable` (that pseudo-flag only means "this unit has no further upgrade target").
                string flags = upgradeFacts.BlockFlags.Length > 0
                    ? upgradeFacts.BlockFlags
                    : (upgradeFacts.UnitBlockers.Length > 0 ? upgradeFacts.UnitBlockers : "none-readable");
                int candCount = Math.Max(upgradeFacts.CandidateUnits, Math.Max(0, upgradeFacts.ReadyUnits));
                string candidates = candCount > 0 ? $", candidates=`{candCount}`" : string.Empty;
                string readyBlocked = upgradeFacts.ReadyUnits > 0 && !upgradeFacts.CanUpgradeAnyNow
                    ? $", ready=`{upgradeFacts.ReadyUnits}`(blocked)"
                    : string.Empty;
                parts.Add($"**Upgrade LOCKED**{candidates} (flags=`{flags}`{readyBlocked}{costTag})");
            }
        }

        bool armyDamaged = army.HealthRatio < 1f;
        if (!armyDamaged && army.Units != null)
        {
            foreach (var unit in army.Units)
            {
                if (unit != null && unit.HealthRatio < 1f) { armyDamaged = true; break; }
            }
        }
        if (armyDamaged && !string.IsNullOrWhiteSpace(army.HealFailureFlags) && !IsNoneFlag(army.HealFailureFlags))
        {
            if (EnginePanelInspector.IsBridgeBrokenHealDiag(army) &&
                view?.EraAndCulture?.CurrentEraIndex is int healEra && healEra >= 1 &&
                army.IsLocked == false &&
                EnginePanelInspector.IsArmyInOwnOrAlliedHealTerritory(army, view))
            {
                string dmg = EnginePanelInspector.FormatArmyDamagedUnitsSummary(army);
                string dmgTag = dmg.Length > 0 ? $", DamagedUnits=[{dmg}]" : string.Empty;
                parts.Add($"**Heal ELIGIBLE** (friendly Terr#{army.TerritoryIndex}{dmgTag} — call `army_upkeep(op=\"heal\")`; requires Money & unit Strategic resources)");
            }
            else
            {
                string healFlagsDisplay = EnginePanelInspector.FormatHumanizedHealFailureReason(army, view, ShortFailureFlags(army.HealFailureFlags));
                parts.Add($"**Heal LOCKED** (flags=`{healFlagsDisplay}`)");
            }
        }

        return parts.Count == 0 ? string.Empty : "**Upgrade / Heal Diagnostics (`army_upkeep`)**: " + string.Join("; ", parts);
    }

    // =============================================================================================
    // [L2.4] Settlement legality: city_admin ops / buy_territory / deposits / assignment policy
    // =============================================================================================

    private static string FormatSettlementActionCostTag(SettlementActionSummaryDto action)
    {
        var parts = new List<string>(3);
        decimal? money = ConstructionDuration.ObservedAmount(action.MoneyCostExact, action.MoneyCost);
        decimal? influence = ConstructionDuration.ObservedAmount(action.InfluenceCostExact, action.InfluenceCost);
        decimal? population = ConstructionDuration.ObservedAmount(action.PopulationCostExact, action.PopulationCost);
        if (money is > 0m) parts.Add($"{money.Value.ToString("0.###", CultureInfo.InvariantCulture)} Money");
        if (influence is > 0m) parts.Add($"{influence.Value.ToString("0.###", CultureInfo.InvariantCulture)} Inf");
        if (population is > 0m) parts.Add($"{population.Value.ToString("0.###", CultureInfo.InvariantCulture)} Pop");
        if (parts.Count == 0 && ConstructionDuration.ObservedAmount(action.CostExact, action.Cost) is decimal fallbackCost && fallbackCost > 0m)
        {
            string currency = string.IsNullOrWhiteSpace(action.CurrencyType)
                               || action.CurrencyType.Equals("None", StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : " " + action.CurrencyType;
            parts.Add($"{fallbackCost.ToString("0.###", CultureInfo.InvariantCulture)}{currency}");
        }
        return string.Join("+", parts);
    }

    /// <summary>
    /// [L2.4] Unified city_admin availability summary (compact labels, ≤8 shown). Only ops whose legality is
    /// proven interesting are rendered (READY / engine failure flags / explicit cooldown / current policy /
    /// revolution state); unknown fail-closed rows stay hidden. Returns "" when nothing is known.
    /// </summary>
    internal static string FormatCityAdminOpSummaryLine(SettlementCompleteState? settlement,EmpireCompleteHumanView? view=null)
        => FormatCityAdminOpSummaryLineCore(settlement, view, maxShown: 8);

    internal static string FormatCityAdminOpSummaryLine(SettlementCompleteState? settlement, EmpireCompleteHumanView? view, PromptBudgetPolicy? policy)
        => FormatCityAdminOpSummaryLineCore(settlement, view, (policy ?? PromptBudgetPolicy.Legacy80K).ResolveMaxCityAdminOpsShown());

    private static string FormatCityAdminOpSummaryLineCore(SettlementCompleteState? settlement, EmpireCompleteHumanView? view, int maxShown)
    {
        var actions = SettlementAdminProjection.Read(view,settlement);
        if (actions == null || actions.Count == 0) return string.Empty;

        var ready = new List<string>(6);
        var locked = new List<string>(6);
        var other = new List<string>(4);
        foreach (var action in actions)
        {
            if (action == null || string.IsNullOrWhiteSpace(action.OperationName)) continue;
            string op = action.OperationName.Trim();
            if (op is "cancel_project" or "cancel_camp") continue;
            if (op=="unclaim_wonder" && view!=null && LiveSocietyReadout.Current(view))continue;
            if (op.Equals("buy_territory", StringComparison.OrdinalIgnoreCase)) continue; // dedicated line below

            if (op.Equals("revolution", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrEmpty(action.ItemName)) other.Add($"revolution={action.ItemName} (automatic)");
                else if (action.IsToggledOn) other.Add("revolution=IN_PROGRESS");
                continue;
            }
            bool canDo = action.CanDoNow || action.IsAvailable;
            if (canDo && CityActionQuote.Read(view,settlement,op) is {Failure.Length:>0} check)
            {
                locked.Add($"{op}=LOCKED(`{check.Failure}`, {check.Costs}, {check.Detail})");
                continue;
            }
            string cooldown = action.RemainingCooldown > 0 ? $", cd=`{action.RemainingCooldown}`t" : string.Empty;
            if (canDo)
            {
                string cost = FormatSettlementActionCostTag(action);
                string detail = cost;
                if (op == "unclaim_wonder" && !string.IsNullOrWhiteSpace(action.ItemName))
                    detail = $"item={action.ItemName}";
                else if (op == "policy" && !string.IsNullOrWhiteSpace(action.ItemName))
                    detail = $"current={ShortLabel(action.ItemName)}";
                ready.Add(detail.Length > 0 ? $"{op}=READY({detail})" : $"{op}=READY");
            }
            else if (!string.IsNullOrWhiteSpace(action.FailureFlags) && !IsNoneFlag(action.FailureFlags))
            {
                string unlock = string.IsNullOrWhiteSpace(action.UnlockRequirement) ? string.Empty : $" (unlock: {ShortLabel(action.UnlockRequirement)})";
                locked.Add($"{op}=LOCKED(`{ShortFailureFlags(action.FailureFlags)}`{cooldown}){unlock}");
            }
            else if (action.RemainingCooldown > 0)
            {
                other.Add($"{op}=COOLDOWN(`{action.RemainingCooldown}`t)");
            }
            else if (op.Equals("policy", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(action.ItemName))
            {
                other.Add($"policy=Current({ShortLabel(action.ItemName)})");
            }
            else if (!string.IsNullOrWhiteSpace(action.UnlockRequirement))
            {
                other.Add($"{op}=LOCKED(unlock: {ShortLabel(action.UnlockRequirement)})");
            }
        }

        var merged = new List<string>(maxShown + 2);
        merged.AddRange(ready);
        merged.AddRange(locked);
        merged.AddRange(other);
        if (merged.Count == 0) return string.Empty;

        int omitted = Math.Max(0, merged.Count - maxShown);
        var sb = new StringBuilder(320);
        sb.Append("- **City Admin ops (`city_admin` — engine per-op legality; unknown rows omitted)**: ");
        sb.Append(string.Join("; ", merged.Take(maxShown)));
        if (omitted > 0) sb.Append($"; +{omitted} more (full detail in `view_panel(tab=\"cities\")`)");
        return sb.ToString();
    }

    /// <summary>
    /// [L2.4] buy_territory / PurchasableTerritories diagnostics. Distinguishes the empire-level
    /// `BuyNeighbourSettlementWithMoney` activation lock (NOT a price shortfall) from per-territory engine
    /// failure flags/costs (viewer-own candidates only).
    /// </summary>
    internal static string FormatBuyTerritoryDiagnosticsLine(SettlementCompleteState? settlement, TurnMetaAndVictoryState? meta)
        => FormatBuyTerritoryDiagnosticsLineCore(settlement, meta, maxShown: 6);

    internal static string FormatBuyTerritoryDiagnosticsLineForPolicy(SettlementCompleteState? settlement, TurnMetaAndVictoryState? meta, PromptBudgetPolicy? policy)
        => FormatBuyTerritoryDiagnosticsLineCore(settlement, meta, (policy ?? PromptBudgetPolicy.Legacy80K).ResolveMaxBuyTerritoryShown());

    private static string FormatBuyTerritoryDiagnosticsLineCore(SettlementCompleteState? settlement, TurnMetaAndVictoryState? meta, int maxShown)
    {
        var options = settlement?.PurchasableTerritories;
        if (options == null || options.Count == 0) return string.Empty;

        string globalFlags = string.Empty;
        if (meta?.BlockedEmpireActions != null)
        {
            foreach (var blocked in meta.BlockedEmpireActions)
            {
                if (blocked == null || string.IsNullOrWhiteSpace(blocked.ActionTypeName)) continue;
                if (blocked.ActionTypeName.IndexOf("BuyNeighbour", StringComparison.OrdinalIgnoreCase) < 0) continue;
                globalFlags = blocked.FailureFlags?.Trim() ?? string.Empty;
                break;
            }
        }

        bool allLocked = (!string.IsNullOrWhiteSpace(globalFlags) && !IsNoneFlag(globalFlags))
            || options.All(o => o != null && !o.CanBuyNow
                && !string.IsNullOrWhiteSpace(o.FailureFlags)
                && o.FailureFlags.Contains("ActionLocked", StringComparison.OrdinalIgnoreCase));
        var nonNullOptions = options.Where(o => o != null).ToList();
        var territories = nonNullOptions.Take(maxShown).Select(o => $"Terr#{o.TerritoryIndex}").ToList();
        string territoryMore = nonNullOptions.Count > maxShown
            ? $" (+{nonNullOptions.Count - maxShown} more; use view_panel(tab=\"cities\"))"
            : string.Empty;
        string territoryList = string.Join(", ", territories) + territoryMore;

        if (allLocked)
        {
            string flagText = !string.IsNullOrWhiteSpace(globalFlags) && !IsNoneFlag(globalFlags)
                ? ShortFailureFlags(globalFlags)
                : "ActionLocked";
            return $"- **buy_territory**: **LOCKED** (`BuyNeighbourSettlementWithMoney` = `{flagText}` — global empire action not unlocked; this is NOT a Money/Influence price shortfall, price is unevaluated while locked). Adjacent foreign territories: {territoryList}";
        }

        var entries = new List<string>(maxShown);
        int omitted = 0;
        foreach (var option in options.Where(o => o != null).OrderByDescending(o => o.CanBuyNow))
        {
            if (entries.Count >= maxShown)
            {
                omitted++;
                continue;
            }
            string cost = $", Cost=`{ExpansionQuote.Price(option.CostExact,option.Cost)}` Money";
            string flags = !option.CanBuyNow && !string.IsNullOrWhiteSpace(option.FailureFlags) && !IsNoneFlag(option.FailureFlags)
                ? $", Flags=`{ShortFailureFlags(option.FailureFlags)}`"
                : string.Empty;
            entries.Add($"Terr#{option.TerritoryIndex}(CanBuy=`{option.CanBuyNow}`{cost}{flags})");
        }
        var sb = new StringBuilder(256);
        sb.Append("- **buy_territory** (`city_admin(op=\"buy_territory\", cityId, territoryId)`): ");
        sb.Append(string.Join("; ", entries));
        if (omitted > 0) sb.Append($"; +{omitted} more");
        return sb.ToString();
    }

    internal static string FormatDepositDevelopmentDiagnosticsLine(SettlementCompleteState? settlement,
        EmpireCompleteHumanView? view=null)
    {
        if (settlement?.DepositDevelopmentOptions is not { Count:>0 } rows)return "";
        var lines=rows.Select(d=>ActionAvailabilityEvaluator.DepositLine(settlement,d,true,view));
        return ActionAvailabilityEvaluator.DepositPromptHeading(view,settlement)+string.Join(" | ",lines);
    }

    /// <summary>
    /// [L2.4] Real population assignment policy + workplace priority order (engine L1 data). Empty when the
    /// extractor did not provide the real policy (legacy dead field never rendered as authority).
    /// </summary>
    internal static string FormatPopulationAssignmentPolicyLine(SettlementCompleteState? settlement)
    {
        if (settlement == null) return string.Empty;
        string policyName=WorkforcePolicy.Name(settlement,false);
        var priorityOrder=WorkforcePolicy.Order(settlement);
        if (policyName.Length == 0 && (priorityOrder == null || priorityOrder.Count == 0)) return string.Empty;

        var parts = new List<string>(3);
        if (policyName.Length > 0)
        {
            string label = OfficialEnglishLocalization.ResolveOfficialTitle(policyName)
                ?? OfficialEnglishLocalization.FormatDefinitionLabel(null, policyName);
            parts.Add($"Policy={label}");
        }
        if (priorityOrder != null && priorityOrder.Count > 0)
        {
            var nonEmpty = priorityOrder.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
            if (nonEmpty.Count > 0)
            {
                string more = nonEmpty.Count > 8 ? $" > +{nonEmpty.Count - 8} more" : string.Empty;
                parts.Add($"PriorityOrder=[{string.Join(" > ", nonEmpty.Take(8))}{more}]");
            }
        }
        parts.Add("switch via `city_admin(op=\"policy\", cityId, priorityOrder)`");
        return "- **Population Assignment Policy (`city_workers`)**: " + string.Join(", ", parts);
    }

    // =============================================================================================
    // [L2.5] Technology prerequisites / state / reverse unlock map / engine research cost
    // =============================================================================================

    private static Dictionary<string, TechnologyNodeDto> BuildTechnologyMap(IReadOnlyList<TechnologyNodeDto>? nodes)
    {
        var map = new Dictionary<string, TechnologyNodeDto>(StringComparer.OrdinalIgnoreCase);
        if (nodes == null) return map;
        foreach (var node in nodes)
        {
            if (node == null || string.IsNullOrWhiteSpace(node.DefinitionName)) continue;
            if (!map.ContainsKey(node.DefinitionName)) map[node.DefinitionName] = node;
        }
        return map;
    }

    private static bool IsCompletedTechnologyState(string? state)
        => !string.IsNullOrWhiteSpace(state)
           && (state.Contains("Completed", StringComparison.OrdinalIgnoreCase)
               || state.Contains("Researched", StringComparison.OrdinalIgnoreCase));

    // Listed predecessors are alternatives. Actual queue links take precedence
    // over inferred dependencies. Some archived views only list unfinished nodes.
    internal static List<string> ResolveUnsatisfiedPrerequisites(
        TechnologyNodeDto? node,
        IReadOnlyDictionary<string, TechnologyNodeDto>? byName)
    {
        var result = new List<string>(4);
        if (node == null || node.PrerequisiteSatisfied==true || node.State is "Available" or "Completed" ||
            byName!=null && node.Prerequisites?.Any(p=>byName.TryGetValue(p,out var known) &&
                known!=null && IsCompletedTechnologyState(known.State))==true)return result;
        if (node.UnsatisfiedPrerequisites != null && node.UnsatisfiedPrerequisites.Count > 0)
        {
            foreach (var name in node.UnsatisfiedPrerequisites)
            {
                if (!string.IsNullOrWhiteSpace(name)) result.Add(name.Trim());
            }
            return result;
        }
        if (node.Prerequisites == null || node.Prerequisites.Count == 0 || byName == null) return result;

        var missing = new List<string>(4);
        foreach (var prerequisite in node.Prerequisites)
        {
            if (string.IsNullOrWhiteSpace(prerequisite)) continue;
            if (!byName.TryGetValue(prerequisite.Trim(), out var prerequisiteNode) || prerequisiteNode == null)
                return new List<string>(); // state unknown: do not guess
            if (string.IsNullOrWhiteSpace(prerequisiteNode.State)) return new List<string>();
            if (!IsCompletedTechnologyState(prerequisiteNode.State)) missing.Add(prerequisite.Trim());
        }
        return missing;
    }

    private static string FormatTechnologyName(string definitionName)
    {
        if (string.IsNullOrWhiteSpace(definitionName)) return "Unknown";
        string trimmed = definitionName.Trim();
        return OfficialEnglishLocalization.ResolveOfficialTitle(trimmed) ?? trimmed;
    }

    /// <summary>
    /// Suffix for a research-queue row: shows the engine prerequisites that are still unsatisfied (deduped
    /// with the queue ordering diagnostics). Empty when all prerequisites are satisfied or state is unknown.
    /// </summary>
    internal static string FormatQueuedTechPrerequisiteSuffix(QueuedTechnologyDto? queued, TechnologyCompleteState? technology)
    {
        if (queued == null || technology?.AllTechnologies == null) return string.Empty;
        string bound=ResearchQueueTiming.Dependencies(technology,queued.DefinitionName);
        if (bound.Length>0)return bound;
        var byName = BuildTechnologyMap(technology.AllTechnologies);
        if (!byName.TryGetValue(queued.DefinitionName ?? string.Empty, out var node) || node == null) return string.Empty;
        var missing = ResolveUnsatisfiedPrerequisites(node, byName);
        if (missing.Count == 0) return string.Empty;
        return $" | Req=[{string.Join(" OR ", missing.Select(FormatTechnologyName))}] (not completed)";
    }

    /// <summary>
    /// [L2.5] Engine technology prerequisite / unlock diagnostics: LockedByTechnology rows with their known
    /// unsatisfied prerequisites + engine research cost (Unknown when absent), plus reverse unlock-map entries
    /// (<c>UnlockedBy</c>/<c>UnlockedActions</c>/<c>UnlockedArmySlots</c>) when the extractor provided them.
    /// Returns "" when there is nothing new to add.
    /// </summary>
    internal static string FormatTechPrerequisiteDiagnosticsLine(TechnologyCompleteState? technology)
        => FormatTechPrerequisiteDiagnosticsLineCore(technology, maxLocked: 4, maxUnlocks: 2, maxActionsPerNode: 4);

    internal static string FormatTechPrerequisiteDiagnosticsLineForPolicy(TechnologyCompleteState? technology, PromptBudgetPolicy? policy)
    {
        var effectivePolicy = policy ?? PromptBudgetPolicy.Legacy80K;
        return FormatTechPrerequisiteDiagnosticsLineCore(
            technology,
            effectivePolicy.ResolveMaxTechLockedShown(),
            effectivePolicy.ResolveMaxTechUnlockShown(),
            effectivePolicy.ResolveMaxTechActionsPerNode());
    }

    private static string FormatTechPrerequisiteDiagnosticsLineCore(
        TechnologyCompleteState? technology,
        int maxLocked,
        int maxUnlocks,
        int maxActionsPerNode)
    {
        var nodes = technology?.AllTechnologies;
        if (nodes == null || nodes.Count == 0) return string.Empty;
        var byName = BuildTechnologyMap(nodes);

        var lockedEntries = new List<(int Era, string Text)>(6);
        foreach (var node in nodes)
        {
            if (node == null || string.IsNullOrWhiteSpace(node.DefinitionName)) continue;
            bool lockedByTechnology = string.Equals(node.State, "LockedByTechnology", StringComparison.OrdinalIgnoreCase)
                || node.IsPrerequisiteLocked;
            if (!lockedByTechnology) continue;
            var missing = ResolveUnsatisfiedPrerequisites(node, byName);
            if (missing.Count == 0) continue;

            string state = string.IsNullOrWhiteSpace(node.State) ? "Unknown" : node.State.Trim();
            string cost = ConstructionDuration.ObservedAmount(node.ResearchCostExact, node.ResearchCost) is decimal quote
                ? $"`{quote:0.###}` Sci"
                : (ResearchQueueTiming.Cost(node) is decimal basis ? $"`{basis:0.###}` Sci (base)" : "Unknown");
            string prerequisiteText = string.Join(" OR ", missing.Select(FormatTechnologyName));
            lockedEntries.Add((node.EraIndex,
                $"{FormatTechnologyName(node.DefinitionName)}: State=`{state}`, Req=[{prerequisiteText}], ResearchCost={cost}"));
        }

        var unlockEntries = new List<(int Era, string Text)>(3);
        foreach (var node in nodes)
        {
            if (node == null || string.IsNullOrWhiteSpace(node.DefinitionName)) continue;
            bool available = string.Equals(node.State, "Available", StringComparison.OrdinalIgnoreCase);
            if (!available) continue;
            var unlocks = new List<string>(4);
            if (node.UnlockedBy != null) unlocks.AddRange(node.UnlockedBy.Where(u => !string.IsNullOrWhiteSpace(u)));
            if (node.UnlockedActions != null) unlocks.AddRange(node.UnlockedActions.Where(u => !string.IsNullOrWhiteSpace(u)));
            unlocks.AddRange(PlayerUnlockFacts.Slots(node).Where(u => !string.IsNullOrWhiteSpace(u)));
            if (unlocks.Count == 0) continue;
            var distinctAll = unlocks.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            string moreUnlocks = distinctAll.Count > maxActionsPerNode
                ? $", +{distinctAll.Count - maxActionsPerNode} more; use view_panel(tab=\"research\")"
                : string.Empty;
            unlockEntries.Add((node.EraIndex,
                $"{FormatTechnologyName(node.DefinitionName)}: UnlocksActions=[{string.Join(", ", distinctAll.Take(maxActionsPerNode))}{moreUnlocks}]"));
        }

        if (lockedEntries.Count == 0 && unlockEntries.Count == 0) return string.Empty;

        var sb = new StringBuilder(384);
        sb.Append("- **Technology Prerequisites & Unlocks (engine facts; requirement chain + reverse unlock map)**: ");
        var parts = new List<string>(5);
        parts.AddRange(lockedEntries.OrderBy(e => e.Era).Take(maxLocked).Select(e => e.Text));
        parts.AddRange(unlockEntries.OrderBy(e => e.Era).Take(maxUnlocks).Select(e => e.Text));
        sb.Append(string.Join("; ", parts));
        int omitted = Math.Max(0, lockedEntries.Count - maxLocked) + Math.Max(0, unlockEntries.Count - maxUnlocks);
        if (omitted > 0) sb.Append($"; +{omitted} more (full tree in `view_panel(tab=\"research\")`)");
        return sb.ToString();
    }

    // =============================================================================================
    // Shared tiny helpers
    // =============================================================================================

    internal static bool IsNoneFlag(string? flags)
    {
        if (string.IsNullOrWhiteSpace(flags)) return true;
        string trimmed = flags.Trim();
        return trimmed.Equals("None", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Undefined", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("0", StringComparison.Ordinal);
    }

    /// <summary>Shortens an engine failure-flags string for compact prompt display.</summary>
    internal static string ShortFailureFlags(string? flags)
    {
        if (string.IsNullOrWhiteSpace(flags)) return "Unknown";
        string trimmed = flags.Trim();
        return trimmed.Length <= 90 ? trimmed : trimmed[..87] + "...";
    }

    /// <summary>Humanized short label for an engine definition name (keeps the raw name when unknown).</summary>
    internal static string ShortLabel(string? definitionName)
    {
        if (string.IsNullOrWhiteSpace(definitionName)) return "Unknown";
        string trimmed = definitionName.Trim();
        string? title = OfficialEnglishLocalization.ResolveOfficialTitle(trimmed);
        if (!string.IsNullOrWhiteSpace(title)) return title;
        string humanized = trimmed;
        const string prefix = "Technology_";
        if (humanized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) humanized = humanized[prefix.Length..];
        return humanized;
    }
}
