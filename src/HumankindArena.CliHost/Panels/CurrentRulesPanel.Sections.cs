using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class CurrentRulesPanel
{
    private static string UnavailableSectionNotice(EmpireCompleteHumanView view, string title)
    {
        string manualTopic = title switch
        {
            "stability_revolution" or "trade_resources" => "02",
            "combat_siege_air" => "03_military_movement_and_combat_commander",
            "diplomacy_war" or "minors" => "04",
            "culture_religion" => "05",
            "formulas" => "06",
            _ => "00_core_rules_charter"
        };
        return $"## Match rules: {title} | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}\n" +
               "Live match rulebook snapshot is unavailable (offline view or disconnected Bridge). No fallback game parameters are assumed.\n" +
               $"Hint: For general mechanics call `read_manual(topic=\"{manualTopic}\")`. Offline-readable `rules` targetIds from this snapshot: `summary`, `speed_endgame`, `eras_stars`, `pollution` (`live` requires a matching pinned `{EnginePanelInspector.LiveRulesSidecarFileName}` sidecar).";
    }
    private static string RenderSpeedAndEndGame(EmpireCompleteHumanView view, MatchRulesSnapshotDto? rules)
    {
        if (rules == null) return RenderSpeedAndEndGameFromView(view);
        var sb = new StringBuilder();
        sb.AppendLine($"## Match rules: speed_endgame | T{view.Meta.Turn} | E{view.Meta.EmpireIndex} | DB rev {IntValue(rules.DatabaseRevision)}");
        var gs = rules.GameSpeed;
        sb.AppendLine("### Game Speed Multipliers (all 22 live fields)");
        if (gs == null) sb.AppendLine("- GameSpeed definition: unknown");
        else
        {
            string label = !string.IsNullOrWhiteSpace(gs.LocalizedName) ? $"{gs.LocalizedName} ({gs.DefinitionName})" : (gs.DefinitionName ?? "unknown");
            sb.AppendLine($"- Definition: {label}");
            sb.AppendLine($"- DefaultGameSpeedMultiplier: {DecValue(gs.DefaultGameSpeedMultiplier)}");
            sb.AppendLine($"- ProductionCostMultiplier: {DecValue(gs.ProductionCostMultiplier)}");
            sb.AppendLine($"- MoneyInstantCostMultiplier: {DecValue(gs.MoneyInstantCostMultiplier)} (engine quirk B9: also scales Influence-currency merge_city cost when Money != Influence)");
            sb.AppendLine($"- InfluenceInstantCostMultiplier: {DecValue(gs.InfluenceInstantCostMultiplier)}");
            sb.AppendLine($"- PopulationInstantCostMultiplier: {DecValue(gs.PopulationInstantCostMultiplier)}");
            sb.AppendLine($"- TechnologyCostMultiplier: {DecValue(gs.TechnologyCostMultiplier)}");
            sb.AppendLine($"- GrowthGainMultiplier: {DecValue(gs.GrowthGainMultiplier)}");
            sb.AppendLine($"- EraStarCatchupMultiplier: {DecValue(gs.EraStarCatchupMultiplier)}");
            sb.AppendLine($"- EraStarRewardProgressMultiplier: {DecValue(gs.EraStarRewardProgressMultiplier)}");
            sb.AppendLine($"- StatusDurationMultiplier: {DecValue(gs.StatusDurationMultiplier)}");
            sb.AppendLine($"- NarrativeEventDurationMultiplier: {DecValue(gs.NarrativeEventDurationMultiplier)}");
            sb.AppendLine($"- ArmyActionCutForestDurationFactor: {DecValue(gs.ArmyActionCutForestDurationFactor)}");
            sb.AppendLine($"- MinorLifeTimeMultiplierForPattern: {DecValue(gs.MinorLifeTimeMultiplierForPattern)}");
            sb.AppendLine($"- MinorArmySpawnMultiplierForPattern: {DecValue(gs.MinorArmySpawnMultiplierForPattern)}");
            sb.AppendLine($"- EscaladingThreshold: {IntValue(gs.EscaladingThreshold)} | TreatyThreshold: {IntValue(gs.TreatyThreshold)} | BadgeTimeoutDuration: {IntValue(gs.BadgeTimeoutDuration)} | EliminationCountdownDuration: {IntValue(gs.EliminationCountdownDuration)}");
            sb.AppendLine($"- EndGameTurnLimitMultiplier: {FloatValue(gs.EndGameTurnLimitMultiplier)} | CalendarSpeedFactor: {FloatValue(gs.CalendarSpeedFactor)}");
            sb.AppendLine($"- RevolutionReference: {gs.RevolutionReferenceName ?? "unknown"} | PollutionDefinition: {FormatGameSpeedPollutionDefinition(gs, rules, view)}");
        }

        sb.AppendLine();
        sb.AppendLine("### End-Game Conditions (EndGameDefinition activation switches — enabled/disabled, not progress)");
        var eg = rules.EndGame;
        if (eg == null) sb.AppendLine("- EndGame rules: unknown");
        else
        {
            sb.AppendLine($"- Definition: {eg.DefinitionName ?? "unknown"} | IsEndless: {BoolState(eg.IsEndless)} | TurnLimit: {FormatEndGameTurnLimit(view, rules, eg)} | BlockContinueGame: {BoolState(eg.BlockContinueGame)}");
            if (eg.Conditions is { Count: > 0 })
            {
                var enabledNames = eg.Conditions.Where(c => c.IsEnabled == true).Select(c => c.TypeName ?? c.DefinitionName ?? "unknown").ToList();
                var disabledNames = eg.Conditions.Where(c => c.IsEnabled == false).Select(c => c.TypeName ?? c.DefinitionName ?? "unknown").ToList();
                var unknownNames = eg.Conditions.Where(c => !c.IsEnabled.HasValue).Select(c => c.TypeName ?? c.DefinitionName ?? "unknown").ToList();
                string unknownPart = unknownNames.Count > 0 ? $" | unknown=[{string.Join(", ", unknownNames)}]" : string.Empty;
                sb.AppendLine($"- ActivationSwitches: enabled=[{(enabledNames.Count > 0 ? string.Join(", ", enabledNames) : "none")}] | disabled=[{(disabledNames.Count > 0 ? string.Join(", ", disabledNames) : "none")}]{unknownPart}");
                string? effectiveLine = EndGameEffectiveTriggers.FormatEffectiveMatchEndTriggersLine(view, rules, eg.Conditions);
                if (!string.IsNullOrEmpty(effectiveLine)) sb.AppendLine(effectiveLine);
                string? srPresenceLine = EndGameEffectiveTriggers.FormatRulesPanelSpaceRacePresenceLine(eg);
                if (!string.IsNullOrEmpty(srPresenceLine)) sb.AppendLine(srPresenceLine);
                foreach (var c in eg.Conditions)
                {
                    var parts = new List<string> { $"enabled={BoolState(c.IsEnabled)}" };
                    if (c.TurnLimit.HasValue) parts.Add($"baseTurnLimit={c.TurnLimit.Value}");
                    if (c.EraLimit.HasValue) parts.Add($"eraLimit={c.EraLimit.Value} ({c.EraLimitTrigger ?? "unknown"})");
                    if (c.EraStarLevelThresholdByCategory.HasValue) parts.Add($"eraStarThreshold={c.EraStarLevelThresholdByCategory.Value}");
                    if (c.OptionalTurnBeforeTrigger.HasValue) parts.Add($"turnsBeforeTrigger={c.OptionalTurnBeforeTrigger.Value}");
                    if (c.ValueThresholdExact.HasValue) parts.Add($"threshold={DecValue(c.ValueThresholdExact)} ({c.ThresholdType ?? "unknown"})");
                    if (c.FirstNotificationPollutionDeltaExact.HasValue) parts.Add($"firstNotifyPollutionDelta={DecValue(c.FirstNotificationPollutionDeltaExact)}");
                    bool isPolCond = string.Equals(c.TypeName, "Pollution", StringComparison.OrdinalIgnoreCase) ||
                        (c.DefinitionName != null && c.DefinitionName.Contains("Pollution", StringComparison.OrdinalIgnoreCase));
                    if (isPolCond && rules.PollutionAndClimate != null)
                    {
                        var pol = rules.PollutionAndClimate;
                        parts.Add(IsPollutionEndGameDisabledWithActiveAtmosphere(view, rules)
                            ? "Pollution EndGame trigger: disabled; Atmosphere/Territory pollution tiers remain active"
                            : IsPollutionFullyDisabled(view, rules)
                                ? "pollutionSystem=DISABLED (inactive in this match)"
                                : $"effectiveThreshold={DecValue(pol.EffectiveEndGamePollutionThresholdExact)} (base={DecValue(pol.BaseEndGamePollutionThresholdExact)}, WorldSizeFactor={DecValue(pol.WorldSizeFactorExact)})");
                    }
                    var techNames = c.EndGameTechNames is { Count: > 0 }
                        ? c.EndGameTechNames
                        : view.Meta?.EndGame?.Conditions?
                            .FirstOrDefault(vc => vc != null && !vc.IsHidden &&
                                ((!string.IsNullOrWhiteSpace(c.TypeName) && string.Equals(vc.TypeName, c.TypeName, StringComparison.OrdinalIgnoreCase)) ||
                                 (!string.IsNullOrWhiteSpace(c.DefinitionName) && string.Equals(vc.DefinitionName, c.DefinitionName, StringComparison.OrdinalIgnoreCase))))
                            ?.RequiredTechnologies;
                    if (techNames is { Count: > 0 })
                    {
                        var cleanTechs = techNames.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                        if (cleanTechs.Count > 0) parts.Add($"techs={string.Join(", ", cleanTechs)}");
                    }
                    sb.AppendLine($"- {c.TypeName ?? c.DefinitionName ?? "unknown"}: {string.Join(" | ", parts)}{FormatEndGameConditionWarnings(view, rules, c)}");
                }
            }
            else
            {
                sb.AppendLine("- No public end-game conditions reported.");
            }
        }

        sb.AppendLine();
        sb.AppendLine("### Session Options (active gameplay rules)");
        if (rules.VisibleSessionOptions is { Count: > 0 })
        {
            foreach (var kv in rules.VisibleSessionOptions.OrderBy(k => k.Key, StringComparer.Ordinal))
                sb.AppendLine($"- {kv.Key} = {FormatSessionOptionValueAndNote(view, rules, kv.Key, kv.Value)}");
        }
        else sb.AppendLine("- Session options unavailable.");
        return sb.ToString().TrimEnd();
    }

    internal static string FormatEndGameTurnLimit(EmpireCompleteHumanView? view, MatchRulesSnapshotDto rules, EndGameRulesDto eg)
    {
        var tlCond = eg.Conditions?.FirstOrDefault(c => c != null &&
            (string.Equals(c.TypeName, "TurnLimit", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(c.DefinitionName, "EndGameCondition_TurnLimit", StringComparison.OrdinalIgnoreCase)));
        var viewTlCond = view?.Meta?.EndGame?.Conditions?.FirstOrDefault(c => c != null && !c.IsHidden &&
            (string.Equals(c.TypeName, "TurnLimit", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(c.DefinitionName, "EndGameCondition_TurnLimit", StringComparison.OrdinalIgnoreCase)));
        bool? tlEnabled = tlCond?.IsEnabled ?? viewTlCond?.IsEnabled;
        if (tlEnabled == false)
            return "none (TurnLimit end-game condition is disabled in this match)";

        int? liveLimit = eg.TurnLimit is int r && r > 0 ? r
            : (view?.Meta?.EndGame?.TurnLimit is int v && v > 0 ? v : null);
        if (liveLimit.HasValue)
        {
            int? baseTl = tlCond?.TurnLimit ?? viewTlCond?.TurnLimit;
            if (baseTl is int b && b > 0 && b != liveLimit.Value &&
                rules.GameSpeed?.EndGameTurnLimitMultiplier is float mult && float.IsFinite(mult) && mult > 0f)
            {
                return $"{liveLimit.Value} (base {b} x {FloatValue(mult)} speed multiplier)";
            }
            return liveLimit.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (eg.IsEndless == true || view?.Meta?.EndGame?.IsEndless == true)
            return "none (Endless mode — TurnLimit end-game condition is disabled in this match)";

        bool hasPublicConditions = (eg.Conditions is { Count: > 0 }) ||
            (view?.Meta?.EndGame?.Conditions?.Any(c => c != null && !c.IsHidden) == true);
        if (tlCond == null && viewTlCond == null && hasPublicConditions)
            return "none (TurnLimit end-game condition is disabled in this match)";

        if (tlEnabled == true && (tlCond?.TurnLimit ?? viewTlCond?.TurnLimit) is int enabledBase && enabledBase > 0)
        {
            return rules.GameSpeed?.EndGameTurnLimitMultiplier is float mult && float.IsFinite(mult) && mult > 0f
                ? $"base {enabledBase} x {FloatValue(mult)} speed multiplier (live effective limit unavailable)"
                : $"base {enabledBase} (speed-scaled effective limit unavailable)";
        }

        return "unknown";
    }

    private static string RenderErasAndStars(EmpireCompleteHumanView view, MatchRulesSnapshotDto? rules, EmpireLiveRulesDto? liveRules)
    {
        if (rules == null)
            return RenderErasAndStarsFromView(view, liveRules);

        var sb = new StringBuilder();
        var tl = rules.TimelineAndEras;
        int? globalEra = liveRules?.GlobalEraIndex ?? tl?.GlobalEraIndex;
        sb.AppendLine($"## Match rules: eras_stars | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
        if (tl == null)
        {
            sb.AppendLine("- Timeline & era rules unavailable.");
        return sb.ToString().TrimEnd();
        }

        sb.AppendLine($"- Timeline: {tl.TimelineDefinitionName ?? "unknown"} | StartingEra: {IntValue(tl.StartingEraIndex)} | EndingEra: {IntValue(tl.EndingEraIndex)} | GlobalEra: {IntValue(globalEra)}");
        if (IsFinalEraReached(view, rules))
            sb.AppendLine(ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20)
                ? $"- Viewer Era {view.EraAndCulture.CurrentEraIndex}: no next-era star requirement (final era reached; era stars still grant Fame)."
                : $"- Viewer Era {view.EraAndCulture.CurrentEraIndex}: final era reached (`required 0` means no further era advancement exists; era stars still grant Fame).");

        sb.AppendLine();
        sb.AppendLine("### Eras");
        if (tl.Eras is { Count: > 0 })
        {
            foreach (var era in tl.Eras)
            {
                string label = !string.IsNullOrWhiteSpace(era.LocalizedName) ? $"{era.LocalizedName} ({era.DefinitionName})" : (era.DefinitionName ?? "unknown");
                string techTiers = era.TechnologyCostRpnPerTier is { Count: > 0 }
                    ? string.Join(", ", era.TechnologyCostRpnPerTier.Select(kv => $"{kv.Key}:{kv.Value}"))
                    : "none";
                string finalEraNote = era.EraStarsRequiredExact == 0m && tl.EndingEraIndex.HasValue && era.EraIndex == tl.EndingEraIndex
                    ? " (final era — no further era advancement; era stars still grant Fame)"
                    : string.Empty;
                sb.AppendLine($"- Era {IntValue(era.EraIndex)} {label} | StarsRequired={DecValue(era.EraStarsRequiredExact)}{finalEraNote} | TheoreticalTurns={IntValue(era.TheoreticalTurnCount)} | GlobalThreshold={IntValue(era.BaseGlobalEraThreshold)}{LiveEraReadout.EraThresholdWarning(era)} | TechRpns=[{techTiers}]");
                if (era.DescriptorLines is { Count: > 0 })
                    sb.AppendLine($"  Effects: {string.Join("; ", era.DescriptorLines)}");
            }
        }
        else
        {
            sb.AppendLine("- No EraDefinitions reported.");
        }

        sb.AppendLine();
        sb.AppendLine("### Era Stars");
        sb.AppendLine(StarBasisHelp);
        sb.AppendLine("Use inspect_definition(definitionType=\"era\", definitionName=\"<exact star row ID>\") for a star. An exact BaseRpn or level formula ID returns the objective expression. For your objectives use view_panel(tab=\"cultures\", targetId=\"stars\").");
        if (tl.EraStars is { Count: > 0 })
        {
            foreach (var star in tl.EraStars)
            {
                string lvText = star.Levels is { Count: > 0 }
                    ? string.Join(", ", star.Levels.Select(l => $"L{l.LevelIndex}=" + (l.UseCustomDelta == true ? DecValue(l.CustomDeltaExact) : (l.DeltaRpnName ?? "unknown"))))
                    : "none";
                AppendStarRule(sb,view,rules,star,lvText);
            }
        }
        else
        {
            sb.AppendLine("- No EraStarDefinitions reported.");
        }

        if (tl.EraStarCatchups is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("### Era Star Catch-Up");
            foreach (var cu in tl.EraStarCatchups)
            {
                string aiText = cu.AiDifficultyParams is { Count: > 0 }
                    ? string.Join(", ", cu.AiDifficultyParams.Select(kv => $"{kv.Key}={DecValue(kv.Value)}"))
                    : "none";
                sb.AppendLine($"- {cu.DefinitionName ?? "unknown"} | HumanParam={DecValue(cu.HumanParamExact)} | ThresholdRpn={cu.ThresholdRpnName ?? "none"} | AI=[{aiText}]{CatchUpHint(view,rules,cu.ThresholdRpnName)}");
            }
        }

        if (tl.GameDifficulties is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("### Game Difficulty Descriptors");
            var (rowsToShow, omittedCount, activeLabel) = SelectActiveGameDifficulties(view, rules, tl.GameDifficulties);
            foreach (var d in rowsToShow)
            {
                sb.AppendLine($"- {d.DefinitionName ?? "unknown"} ({d.GameDifficulty ?? "unknown"}, {d.GameDifficultyType ?? "unknown"}) | Human=[{JoinOrNone(d.HumanDescriptorNames)}] | AI=[{JoinOrNone(d.AiDescriptorNames)}] | Minor=[{JoinOrNone(d.MinorDescriptorNames)}]");
            }
            if (omittedCount > 0)
            {
                sb.AppendLine($"- ({omittedCount} inactive difficulty preset{(omittedCount == 1 ? "" : "s")} omitted; active match difficulty: {activeLabel})");
            }
        }

        return sb.ToString().TrimEnd();
    }

    private static string StripDifficultyPrefix(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        string v = value.Trim();
        if (v.StartsWith("GameDifficulty_", StringComparison.OrdinalIgnoreCase))
            return v["GameDifficulty_".Length..];
        if (v.StartsWith("Difficulty_", StringComparison.OrdinalIgnoreCase))
            return v["Difficulty_".Length..];
        return v;
    }

    private static (List<GameDifficultyRuleDto> Rows, int OmittedCount, string ActiveLabel) SelectActiveGameDifficulties(
        EmpireCompleteHumanView view,
        MatchRulesSnapshotDto rules,
        List<GameDifficultyRuleDto> all)
    {
        var nonNull = all.Where(d => d != null).ToList();
        if (nonNull.Count <= 1)
            return (nonNull, 0, nonNull.FirstOrDefault()?.GameDifficulty ?? "unknown");

        var candidates = new List<string>(4);
        void AddCandidate(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            string t = raw.Trim();
            if (t.Equals("Unknown", StringComparison.OrdinalIgnoreCase) || t.Equals("None", StringComparison.OrdinalIgnoreCase))
                return;
            if (!candidates.Contains(t, StringComparer.OrdinalIgnoreCase))
                candidates.Add(t);
        }

        if (rules.VisibleSessionOptions != null)
        {
            if (rules.VisibleSessionOptions.TryGetValue("GameOption_GameDifficulty", out var opt1)) AddCandidate(opt1);
            if (rules.VisibleSessionOptions.TryGetValue("GameOption_Difficulty", out var opt2)) AddCandidate(opt2);
        }
        AddCandidate(view?.Meta?.Difficulty);

        foreach (string cand in candidates)
        {
            string candTail = StripDifficultyPrefix(cand);
            var matched = nonNull.Where(d =>
                string.Equals(d.DefinitionName?.Trim(), cand, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(d.GameDifficulty?.Trim(), cand, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(StripDifficultyPrefix(d.DefinitionName), candTail, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(StripDifficultyPrefix(d.GameDifficulty), candTail, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (matched.Count > 0)
            {
                string activeLabel = matched[0].GameDifficulty ?? StripDifficultyPrefix(matched[0].DefinitionName);
                return (matched, nonNull.Count - matched.Count, string.IsNullOrWhiteSpace(activeLabel) ? cand : activeLabel);
            }
        }

        return (nonNull, 0, "unknown");
    }

    private static string FormatBracketEffects(StabilityBracketRuleDto b) =>
        b.DescriptorLines is { Count: > 0 } ? string.Join("; ", b.DescriptorLines)
        : (b.DescriptorNames is { Count: > 0 } ? $"no active property modifiers ({string.Join(", ", b.DescriptorNames)})" : "none");

    private static string RenderStabilityAndRevolution(EmpireCompleteHumanView view, MatchRulesSnapshotDto? rules, EmpireLiveRulesDto? liveRules = null)
    {
        if (rules == null) return UnavailableSectionNotice(view, "stability_revolution");
        var sb = new StringBuilder();
        var st = rules.StabilityAndRevolution;
        sb.AppendLine($"## Match rules: stability_revolution | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
        if (st == null) { sb.AppendLine("- Stability & revolution rules unavailable."); AppendBankruptcyRuleSection(sb, view, rules, liveRules); return sb.ToString().TrimEnd(); }

        sb.AppendLine($"- GrowthStockLimit: {DecValue(st.GrowthStockLimitExact)} | ArmySettleCampInstantUnitCost: {IntValue(st.ArmySettleCampInstantUnitCost)}");

        sb.AppendLine();
        sb.AppendLine("### Settlement Public Order Brackets");
        if (st.SettlementPublicOrderBrackets is { Count: > 0 })
            foreach (var b in st.SettlementPublicOrderBrackets)
                sb.AppendLine($"- {b.DefinitionName ?? "unknown"} {FormatBracket(b.RangeMin, b.RangeMinType, b.RangeMax, b.RangeMaxType)} | Crisis={BoolState(b.GenerateSettlementCrisis)} | {FormatBracketEffects(b)}");
        else sb.AppendLine("- None reported.");

        sb.AppendLine();
        sb.AppendLine("### Empire Stability Brackets");
        if (st.EmpireStabilityBrackets is { Count: > 0 })
            foreach (var b in st.EmpireStabilityBrackets)
                sb.AppendLine($"- {b.DefinitionName ?? "unknown"} {FormatBracket(b.RangeMin, b.RangeMinType, b.RangeMax, b.RangeMaxType)} | {FormatBracketEffects(b)}");
        else sb.AppendLine("- None reported.");

        sb.AppendLine();
        sb.AppendLine("### Revolution Rules");
        if (st.Revolutions is { Count: > 0 })
        {
            foreach (var r in st.Revolutions)
            {
                string activeTag = r.IsActiveForGameSpeed == true ? " [ACTIVE]" : (r.IsActiveForGameSpeed == false ? " [inactive]" : "");
                sb.AppendLine($"- {r.DefinitionName ?? "unknown"}{activeTag} | PointThreshold={IntValue(r.RevolutionPointThreshold)} | Duration={IntValue(r.RevolutionDuration)}t | WarningTurns={IntValue(r.NumberOfTurnBeforeWarningRevolution)}t | CivicPenalty={IntValue(r.RevolutionCivicPointPenalty)} | PostRevDuration={IntValue(r.PostRevolutionDuration)}t");
                if (r.Steps is { Count: > 0 })
                    sb.AppendLine($"  Steps: {string.Join(", ", r.Steps.Select(s => $"Stability>={s.StabilityMinimum}: {s.RevolutionPointDelta:+#;-#;0}/t"))}");
                if (r.RevolutionEffectLines is { Count: > 0 })
                    sb.AppendLine($"  RevolutionEffect: {string.Join("; ", r.RevolutionEffectLines)}");
                if (r.PostRevolutionLines is { Count: > 0 })
                    sb.AppendLine($"  PostRevolutionEffect: {string.Join("; ", r.PostRevolutionLines)}");
            }
        }
        else sb.AppendLine("- None reported.");

        if (st.CrisisSpawners is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("### Settlement Crisis Spawners");
            foreach (var c in st.CrisisSpawners)
                sb.AppendLine($"- {c.DefinitionName ?? "unknown"} | PublicOrderThreshold={IntValue(c.CrisisPublicOrderThreshold)} | SpawnInterval={IntValue(c.MinTimeBetweenCrisisArmySpawn)}..{IntValue(c.MaxTimeBetweenCrisisArmySpawn)}t | MaxProgression={IntValue(c.MaximalCrisisTurnProgression)}t");
        }

        if (st.BaseDescriptors is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("### Live Base Settlement & Empire Descriptors");
            foreach (var kv in st.BaseDescriptors.OrderBy(k => k.Key, StringComparer.Ordinal))
                sb.AppendLine($"- {kv.Key}: {JoinOrNone(kv.Value, "; ")}");
        }

        AppendBankruptcyRuleSection(sb, view, rules, liveRules);
        return sb.ToString().TrimEnd();
    }

    private static string RenderPollution(EmpireCompleteHumanView view, MatchRulesSnapshotDto? rules)
    {
        if (rules == null)
            return RenderPollutionFromView(view);

        var sb = new StringBuilder();
        var p = rules.PollutionAndClimate;
        sb.AppendLine($"## Match rules: pollution | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
        if (p == null)
        {
            sb.AppendLine("- Pollution rules unavailable.");
        return sb.ToString().TrimEnd();
        }

        bool endGameDisabledWithAtmo = IsPollutionEndGameDisabledWithActiveAtmosphere(view, rules);
        bool fullyDisabled = IsPollutionFullyDisabled(view, rules);
        sb.AppendLine(endGameDisabledWithAtmo
            ? $"- Definition: {p.PollutionDefinitionName ?? "unknown"}{FormatPollutionDefinitionComparisonNote(rules)} | PollutionEndGameTrigger: disabled (Atmosphere/Territory tiers: active) | WorldSizeFactor: {DecValue(p.WorldSizeFactorExact)} | MajorEmpireCount: {IntValue(p.MajorEmpireCount)}"
            : $"- Definition: {p.PollutionDefinitionName ?? "unknown"}{FormatPollutionDefinitionComparisonNote(rules)} | Disabled: {BoolState(p.IsPollutionDisabled)} | WorldSizeFactor: {DecValue(p.WorldSizeFactorExact)} | MajorEmpireCount: {IntValue(p.MajorEmpireCount)}");
        sb.AppendLine("- PollutionEndGameDualSwitch: triggers only when GameOption_PollutionEnabled != \"False\" AND EndGameCondition_Pollution.IsEnabled == true.");
        var ctLive = ScopedClimateAndTimeline(view);
        decimal? liveGlobalStock = ctLive?.WorldAtmospherePollutionStockExact
            ?? ConstructionDuration.ObservedAmount(view.Economy.GlobalPollutionStockExact, view.Economy.GlobalPollutionStock);
        sb.AppendLine(endGameDisabledWithAtmo || fullyDisabled
            ? $"- {FormatInactiveEndGamePollutionThreshold(p.EffectiveEndGamePollutionThresholdExact, liveGlobalStock)} (base={DecValue(p.BaseEndGamePollutionThresholdExact)})"
            : $"- EndGamePollutionThreshold: effective={DecValue(p.EffectiveEndGamePollutionThresholdExact)} (base={DecValue(p.BaseEndGamePollutionThresholdExact)})");
        if (endGameDisabledWithAtmo)
        {
            sb.AppendLine("- Status: Pollution EndGame trigger: disabled; Atmosphere/Territory pollution tiers remain active.");
        }
        else if (fullyDisabled)
        {
            sb.AppendLine("- Status: Pollution is DISABLED in this match. Pollution cannot trigger the endgame. The engine can still record pollution stocks and levels.");
        }
        else
        {
            var polCond = rules.EndGame?.Conditions?.FirstOrDefault(c =>
                string.Equals(c.TypeName, "Pollution", StringComparison.OrdinalIgnoreCase) ||
                (c.DefinitionName != null && c.DefinitionName.Contains("Pollution", StringComparison.OrdinalIgnoreCase)));
            if (polCond != null)
                sb.AppendLine($"- EndGamePollutionCondition: enabled={BoolState(polCond.IsEnabled)} (effective threshold scales base by WorldSizeFactor={DecValue(p.WorldSizeFactorExact)}).");
        }

        sb.AppendLine();
        sb.AppendLine("### Atmosphere Pollution Tiers (world-size scaled)");
        AppendPollutionTiers(sb, p.AtmosphereTiers, ctLive?.AtmospherePollutionLevel,
            ctLive != null && !ctLive.NextAtmospherePollutionThresholdExact.HasValue, p.PollutionDefinitionName);

        sb.AppendLine();
        sb.AppendLine("### Territory Pollution Tiers");
        AppendPollutionTiers(sb, p.TerritoryTiers, activePolDef: p.PollutionDefinitionName, terrState: GetOwnTerritoryPollutionState(view, p.TerritoryTiers));
        sb.AppendLine(EmpireNativeBreakdownPanels.FormatRulesPollutionCrossLinks(view));

        return sb.ToString().TrimEnd();
    }

    private static void AppendPollutionTiers(StringBuilder sb, List<PollutionTierRuleDto>? tiers, int? activeLevel = null, bool noHigherThreshold = false, string? activePolDef = null, (Dictionary<int, int> CountsByTier, int ObservedOwn, int TotalOwn)? terrState = null)
    {
        if (tiers is not { Count: > 0 })
        {
            sb.AppendLine("- None reported.");
            return;
        }
        int maxIdx = tiers.Max(t => t.LevelIndex);
        foreach (var t in tiers)
        {
            string statusLabel = !string.IsNullOrWhiteSpace(t.LocalizedStatusName)
                ? $"{t.LocalizedStatusName} ({t.StatusName})"
                : (t.StatusName ?? "none");
            bool isCur = activeLevel is int lv && t.LevelIndex == lv;
            int tc = terrState is { } ts && ts.CountsByTier.TryGetValue(t.LevelIndex, out int n) ? n : 0;
            string curTag = (isCur ? (noHigherThreshold && activeLevel >= maxIdx ? " [CURRENT / MAX TIER REACHED]" : " [CURRENT]") : string.Empty) + (tc > 0 ? $" [ACTIVE: {tc} own terr]" : string.Empty);
            sb.AppendLine($"- Level {t.LevelIndex}{curTag}: effectiveThreshold={DecValue(t.EffectiveThresholdExact)} (base={DecValue(t.BaseThresholdExact)}) | TopPolluterFameBonus={DecValue(t.FameBonusForTopPolluterExact)} | AppliedStatus={statusLabel}{FormatPollutionTierStatusSuffix(t.StatusName, isCur || tc > 0, activePolDef)}");
            if (t.DescriptorLines is { Count: > 0 })
                sb.AppendLine($"  Effects: {string.Join("; ", t.DescriptorLines)}");
        }
        if (FormatOwnTerritoryPollutionFooter(terrState) is string terrNote) sb.AppendLine(terrNote);
        var sharedLabels = FindSharedPollutionStatusLabels(tiers.Select(t =>
            !string.IsNullOrWhiteSpace(t.LocalizedStatusName) ? t.LocalizedStatusName : t.StatusName));
        if (sharedLabels.Count > 0)
            sb.AppendLine($"- Note: The engine applies the shared status label \"{string.Join("\", \"", sharedLabels)}\" across tiers while severity differs by level; {(terrState.HasValue ? "active tiers are marked [ACTIVE: N own terr]." : "the active tier is marked [CURRENT].")}");
    }

    private static string RenderCombatSiegeAndAir(EmpireCompleteHumanView view, MatchRulesSnapshotDto? rules)
    {
        if (rules == null) return UnavailableSectionNotice(view, "combat_siege_air");
        var sb = new StringBuilder();
        var c = rules.CombatSiegeAndNukes;
        sb.AppendLine($"## Match rules: combat_siege_air | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
        if (c == null) return sb.AppendLine("- Combat/siege/nuke rules unavailable.").ToString().TrimEnd();

        sb.AppendLine($"- CaptureSiegeWorksLimit: {IntValue(c.CaptureSiegeWorksLimit)} | NuclearStrikeTurnDelay: {IntValue(c.NuclearStrikeTurnDelay)}t | SentryWakeUpDistance: {IntValue(c.SentryWakeUpDistance)}");
        sb.AppendLine($"- DamagedHealthRatio: {DecValue(c.DamagedHealthRatioExact)} | HeavilyDamagedHealthRatio: {DecValue(c.HeavilyDamagedHealthRatioExact)}");
        sb.AppendLine($"- NavalHighLowRangeThreshold: {IntValue(c.NavalHighLowRangeThreshold)} | MidBattleRetreatCombatStrengthMaximumShare: {FloatValue(c.MidBattleRetreatCombatStrengthMaximumShare)}");
        sb.AppendLine($"- ThirdPartyReinforcement: MaxJoinTime={IntValue(c.ThirdPartyReinforcementJoinMaxTime)}t | MaxDistance={IntValue(c.ThirdPartyReinforcementMaxDistanceToBattle)}");

        sb.AppendLine();
        sb.AppendLine("### Battle Arena & Turn Tables (keyed by ContenderUnitsCount)");
        if (c.BattleConfigTables is { Count: > 0 })
        {
            foreach (var t in c.BattleConfigTables)
            {
                string ranges = t.Ranges is { Count: > 0 }
                    ? string.Join(", ", t.Ranges.Select(r => r.RangeEnd < 0
                        ? $"[{r.RangeStart}+]->{r.Value}"
                        : $"[{r.RangeStart}..{r.RangeEnd}]->{r.Value}"))
                    : "none";
                sb.AppendLine($"- {t.Name ?? "unknown"} (min={IntValue(t.MinimumValue)}): {ranges}");
            }
        }
        else sb.AppendLine("- None reported.");

        if (c.CombatDamageIntervals is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("### Combat Strength Differential Damage Table (Ground / Naval / Air Dogfight / Anti-Air)");
            sb.AppendLine("- " + string.Join(", ", c.CombatDamageIntervals.Select(d =>
                $"{d.StrengthDelta:+#;-#;0}:{DecValue(d.MinDamageExact)}..{DecValue(d.MaxDamageExact)}")));
        }

        sb.AppendLine();
        sb.AppendLine("### Veterancy Levels");
        if (c.VeterancyLevels is { Count: > 0 })
        {
            foreach (var v in c.VeterancyLevels)
            {
                string fx = v.DescriptorLines is { Count: > 0 } ? string.Join("; ", v.DescriptorLines) : JoinOrNone(v.DescriptorNames);
                sb.AppendLine($"- Level {v.Level} ({v.DefinitionName ?? "unknown"}): {fx}");
            }
        }
        else sb.AppendLine("- None reported.");

        sb.AppendLine();
        sb.AppendLine("### River Movement Costs");
        if (c.Rivers is { Count: > 0 })
        {
            foreach (var r in c.Rivers)
                sb.AppendLine($"- {r.DefinitionName ?? "unknown"} | EntryCost={DecValue(r.EntryMovementCostExact)} | FollowRiverCost={DecValue(r.FollowRiverMovementCostExact)} | Abilities={r.RelatedMovementAbilities ?? "unknown"}");
        }
        else sb.AppendLine("- None reported.");

        if (c.CombatStatusDescriptors is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("### Combat & Unit Status Effects");
            foreach (var kv in c.CombatStatusDescriptors.OrderBy(k => k.Key, StringComparer.Ordinal))
                sb.AppendLine($"- {kv.Key}: {JoinOrNone(kv.Value, "; ")}");
        }

        return sb.ToString().TrimEnd();
    }

    private static string RenderDiplomacyAndWar(EmpireCompleteHumanView view, MatchRulesSnapshotDto? rules)
    {
        if (rules == null)
            return UnavailableSectionNotice(view, "diplomacy_war");

        var sb = new StringBuilder();
        var d = rules.DiplomacyAndWarScore;
        sb.AppendLine($"## Match rules: diplomacy_war | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
        if (d == null)
        {
            sb.AppendLine("- Diplomacy & war-score rules unavailable.");
        return sb.ToString().TrimEnd();
        }

        sb.AppendLine($"- DemandWarCost: {IntValue(d.DemandWarCost)} | CapturedCityTerritoryWarScoreValue: {IntValue(d.CapturedCityTerritoryWarScoreValue)} | PriceForTerritory: {IntValue(d.PriceForTerritory)} | MoneyPerWarScore: {IntValue(d.MoneyPerWarScore)}");
        sb.AppendLine($"- IsVassalizationDisabled: {BoolState(d.IsVassalizationDisabled)} | AllOutWarReminderCycle: {IntValue(d.AllOutWarPenaltyNotificationReminderCycle)}t | SubmissionCostRpn: {FormatSubmissionCostRpn(d.SubmissionCostRpnName, rules.Formulas)}");
        sb.AppendLine($"- WarSupport: default={IntValue(d.DefaultWarSupport)}, range=[{IntValue(d.MinWarSupport)}..{IntValue(d.MaxWarSupport)}] | BaseThresholds: FormalWar={FloatValue(d.BaseFormalWarSupportThreshold)}, SurpriseWar={FloatValue(d.BaseSurpriseWarSupportThreshold)}, LowNotify={FloatValue(d.BaseLowWarSupportNotificationThreshold)}");
        sb.AppendLine($"- BaseAllOutWarStabilityPenaltyMult: {FloatValue(d.BaseAllOutWarStabilityPenaltyMultiplier)} | BaseWarScoreGlobalMult: {FloatValue(d.BaseWarScoreGlobalMultiplier)} | BaseWhitePeaceWarScoreSaved: default={FloatValue(d.BaseWhitePeaceWarScoreSaved)}, Warmonger={FloatValue(d.BaseWhitePeaceWarScoreSavedWarmonger)}, Expansionist={FloatValue(d.BaseWhitePeaceWarScoreSavedExpansionist)}");

        if (d.DiplomaticStateDescriptors is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("### Diplomatic State Descriptors");
            foreach (var kv in d.DiplomaticStateDescriptors.OrderBy(k => k.Key, StringComparer.Ordinal))
                sb.AppendLine($"- {kv.Key}: {JoinOrNone(kv.Value, "; ")}");
        }

        if (d.Badges is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("### Diplomatic Badges (per-level stacking: L1..LN apply cumulatively)");
            foreach (var b in d.Badges)
            {
                sb.AppendLine($"- {b.DefinitionName ?? "unknown"} ({b.BadgeType ?? "unknown"}):");
                if (b.Levels is { Count: > 0 })
                {
                    foreach (var lv in b.Levels)
                        sb.AppendLine($"  L{lv.LevelIndex} ({lv.DescriptorName ?? "unknown"}): {JoinOrNone(lv.DescriptorLines, "; ")}");
                }
            }
        }

        return sb.ToString().TrimEnd();
    }

    private static string RenderCultureAndReligion(EmpireCompleteHumanView view, MatchRulesSnapshotDto? rules)
    {
        if (rules == null)
            return UnavailableSectionNotice(view, "culture_religion");

        var sb = new StringBuilder();
        var cr = rules.CultureAndReligion;
        sb.AppendLine($"## Match rules: culture_religion | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
        if (cr == null)
        {
            sb.AppendLine("- Culture & religion rules unavailable.");
        return sb.ToString().TrimEnd();
        }

        sb.AppendLine($"- TenetsAreExclusive: {BoolState(cr.TenetsAreExclusive)} | IsBeliefPropagationEnabled: {BoolState(cr.IsBeliefPropagationEnabled)}");

        sb.AppendLine();
        sb.AppendLine("### Cultural Osmosis");
        if (cr.CulturalOsmosis is { Count: > 0 })
        {
            foreach (var o in cr.CulturalOsmosis)
                sb.AppendLine($"- {o.DefinitionName ?? "unknown"} | PerTurnRpn={o.OsmosisPerTurnRpn ?? "none"} | ThresholdRpn={o.OsmosisThresholdRpn ?? "none"} | DiscardBoostRpn={o.ResearchBoostOnDiscardRpn ?? "none"} | ScienceToMoney={DecValue(o.ScienceToMoneyExact)} | TechSaleCooldown={IntValue(o.TechnologyForSaleCooldown)}t | CivicShakedownCooldown={IntValue(o.CivicsShakedownCooldown)}t");
        }
        else sb.AppendLine("- None reported.");

        sb.AppendLine();
        sb.AppendLine("### Cultural Proximity Brackets");
        if (cr.CulturalProximityBrackets is { Count: > 0 })
        {
            foreach (var p in cr.CulturalProximityBrackets)
            {
                string range = FormatFloatBracket(p.RangeMin, p.RangeMinType, p.RangeMax, p.RangeMaxType);
                sb.AppendLine($"- {OfficialEnglishLocalization.FormatCulturalProximityLabel(p.DefinitionName)} {range} | Embassy=[{JoinOrNone(p.EmbassyDescriptorLines, "; ")}] | Territory=[{JoinOrNone(p.TerritoryDescriptorLines, "; ")}]");
            }
        }
        else sb.AppendLine("- None reported.");

        sb.AppendLine();
        sb.AppendLine("### Belief & Religion Spread");
        if (cr.BeliefTypes is { Count: > 0 })
        {
            foreach (var b in cr.BeliefTypes)
            {
                string relPart = b.IsReligious == true
                    ? $" | FirstReligionPopThreshold={IntValue(b.FirstReligionPopulationThreshold)} | ReformationDuration={IntValue(b.ReformationDuration)}t"
                    : "";
                sb.AppendLine($"- {b.DefinitionName ?? "unknown"} (religious={BoolState(b.IsReligious)}) | PropPower={FloatValue(b.PropagationPower)} | Cutoff={FloatValue(b.PropagationDistanceCutoff)} | ExtraHold={FloatValue(b.AmountOfExtraHoldValueToConvertTerritory)} | Turns(Unclaimed={IntValue(b.NumberOfTurnToUnclaimedTerritory)}, Camp={IntValue(b.NumberOfTurnToConvertCamp)}, City={IntValue(b.NumberOfTurnToConvertCity)}, OwnCamp={IntValue(b.NumberOfTurnToConvertOwnCamp)}, OwnCity={IntValue(b.NumberOfTurnToConvertOwnCity)}){relPart}");
            }
        }
        else sb.AppendLine("- None reported.");

        sb.AppendLine();
        sb.AppendLine("### Tenet Tiers");
        if (cr.TenetTiers is { Count: > 0 })
        {
            foreach (var tt in cr.TenetTiers)
                sb.AppendLine($"- Tier {tt.Tier} ({tt.DefinitionName ?? "unknown"}) | FollowersThresholdRpn={tt.FollowersThresholdRpnName ?? "none"}");
        }
        else sb.AppendLine("- None reported.");

        return sb.ToString().TrimEnd();
    }

    private static string RenderTradeAndResources(EmpireCompleteHumanView view, MatchRulesSnapshotDto? rules)
    {
        if (rules == null)
            return UnavailableSectionNotice(view, "trade_resources");

        var sb = new StringBuilder();
        var tm = rules.TradeAndMinors;
        sb.AppendLine($"## Match rules: trade_resources | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
        if (tm == null)
        {
            sb.AppendLine("- Trade & resource rules unavailable.");
        return sb.ToString().TrimEnd();
        }

        sb.AppendLine("### Resource Licence Costs & Eras");
        if (tm.Resources is { Count: > 0 })
        {
            foreach (var r in tm.Resources)
            {
                string label = !string.IsNullOrWhiteSpace(r.LocalizedName) ? $"{r.LocalizedName} ({r.DefinitionName})" : (r.DefinitionName ?? "unknown");
                sb.AppendLine($"- {label} [{r.ResourceType ?? "unknown"}] | Era={IntValue(r.EraOfApparition)} | NeedUnlock={BoolState(r.NeedToBeUnlocked)} | TradeBaseLicenceCost={IntValue(r.TradeBaseLicenceCost)}");
            }
        }
        else sb.AppendLine("- None reported.");

        sb.AppendLine();
        sb.AppendLine("### Luxury Categories & Wondrous Effects");
        if (tm.LuxuryCategories is { Count: > 0 })
        {
            foreach (var lux in tm.LuxuryCategories)
            {
                string label = !string.IsNullOrWhiteSpace(lux.LocalizedName) ? $"{lux.LocalizedName} ({lux.DefinitionName})" : (lux.DefinitionName ?? "unknown");
                var resTypes = lux.ResourceTypes is { Count: > 0 }
                    ? lux.ResourceTypes.Select(rt =>
                    {
                        string? title = OfficialEnglishLocalization.ResolveOfficialTitle(rt);
                        return !string.IsNullOrWhiteSpace(title) && !title.Equals(rt, StringComparison.OrdinalIgnoreCase)
                            ? $"{title} ({rt})" : rt;
                    }).ToList()
                    : null;
                sb.AppendLine($"- {label} | Types=[{JoinOrNone(resTypes)}]");
                if (lux.DescriptorLines is { Count: > 0 })
                    sb.AppendLine($"  Standard: {string.Join("; ", lux.DescriptorLines)}");
                if (lux.WondrousDescriptorLines is { Count: > 0 })
                    sb.AppendLine($"  Wondrous: {string.Join("; ", lux.WondrousDescriptorLines)}");
            }
        }
        else sb.AppendLine("- None reported.");

        return sb.ToString().TrimEnd();
    }

    private static string RenderMinors(EmpireCompleteHumanView view, MatchRulesSnapshotDto? rules, EmpireLiveRulesDto? liveRules)
    {
        if (rules == null)
            return UnavailableSectionNotice(view, "minors");

        var sb = new StringBuilder();
        var tm = rules.TradeAndMinors;
        sb.AppendLine($"## Match rules: minors | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
        if (tm == null)
        {
            sb.AppendLine("- Minor faction & patronage rules unavailable.");
        return sb.ToString().TrimEnd();
        }

        if (tm.TotalMaxFactionCount == 0)
            sb.AppendLine("Note: Independent Peoples spawning is disabled in this match (TotalMaxFactionCount=0).");

        sb.AppendLine($"- GlobalMaxMinorFactionFactor: {FloatValue(tm.GlobalMaxMinorFactionFactor)} | TotalMaxFactionCount: {IntValue(tm.TotalMaxFactionCount)} | MaxSpawnsPerTurn: {IntValue(tm.MaxNumberOfFactionSpawnsPerTurn)}");

        var activeEra = liveRules?.ActiveMinorEraRule ?? tm.ActiveMinorEraRule;
        if (activeEra != null)
        {
            sb.AppendLine($"- ActiveMinorEra: {activeEra.DefinitionName ?? "unknown"} (Era={IntValue(activeEra.EraIndex)}, Density={FloatValue(activeEra.MinorFactionDensity)}, StartTurn={IntValue(activeEra.MinorFactionStartingTurn)}, PatronageBaseEraCost={IntValue(activeEra.PatronageBaseEraCost)}, PeacefulStartPop={IntValue(activeEra.PeacefulStartingCityPopulation)}, PeacefulEvolveTurns={IntValue(activeEra.PeacefulTimeBeforeEvolveToCity)}, ViolentStartPop={IntValue(activeEra.ViolentStartingCityPopulation)}, ViolentEvolveTurns={IntValue(activeEra.ViolentTimeBeforeEvolveToCity)}, CrisisPOThreshold={IntValue(activeEra.CrisisPublicOrderThreshold)})");
        }

        sb.AppendLine();
        sb.AppendLine("### Patronage Rules");
        if (tm.PatronageDefinitions is { Count: > 0 })
        {
            var seenTables = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pat in tm.PatronageDefinitions)
            {
                string patName = pat.DefinitionName ?? "unknown";
                string body = FormatPatronageRuleBody(pat);
                string sig = $"{IntValue(pat.NumberOfNonCenteredIdeologicalAxes)}\n{body}";
                if (seenTables.TryGetValue(sig, out string? identicalTo))
                {
                    sb.AppendLine($"- {patName} | Identical patronage table to `{identicalTo}` (duplicate omitted).");
                    continue;
                }
                seenTables[sig] = patName;
                sb.AppendLine($"- {patName} | NonCenteredIdeologyAxes={IntValue(pat.NumberOfNonCenteredIdeologicalAxes)}");
                if (body.Length > 0)
                    sb.Append(body);
            }
        }
        else sb.AppendLine("- None reported.");

        if (tm.MinorEraRules is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("### Minor Faction Era Spawner Rules");
            foreach (var me in tm.MinorEraRules)
                sb.AppendLine($"- Era {IntValue(me.EraIndex)} ({me.DefinitionName ?? "unknown"}): Density={FloatValue(me.MinorFactionDensity)} | StartTurn={IntValue(me.MinorFactionStartingTurn)} | MaxSpawnPct={FloatValue(me.MaxNumberOfMinorFactionSpawnInPercent)} | PatronageBaseCost={IntValue(me.PatronageBaseEraCost)} | NewContinents={BoolState(me.CanSpawnOnNewContinents)} | Islands={BoolState(me.CanSpawnOnIslands)}");
        }

        return sb.ToString().TrimEnd();
    }

    private static string FormatPatronageRuleBody(PatronageRuleDto pat)
    {
        var body = new StringBuilder();
        if (pat.Groups is { Count: > 0 })
        {
            foreach (var g in pat.Groups)
                body.AppendLine($"  Group {g.Index}: BulkCap={IntValue(g.SwayBulkCap)} | ShareCap={DecValue(g.SwayShareCapExact)} | Perm={g.Permission ?? "unknown"} | AutoLoseTreaty={BoolState(g.CanAutomaticalyEnactTreatyLost)} | {JoinOrNone(g.DescriptorLines, "; ")}");
        }
        if (pat.Treaties is { Count: > 0 })
        {
            foreach (var tr in pat.Treaties)
                body.AppendLine($"  Treaty {tr.Treaty ?? tr.DefinitionName ?? "unknown"} (Group {IntValue(tr.GroupIndex)}): CostRpn={tr.CostRpnName ?? "none"} | Perm={tr.Permission ?? "unknown"} | {JoinOrNone(tr.DescriptorLines, "; ")}");
        }
        if (pat.RpnReferences is { Count: > 0 })
            body.AppendLine($"  RPNs: {string.Join(", ", pat.RpnReferences.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"))}");
        return body.ToString();
    }

    public static string FormatSubmissionCostRpn(string? rpnName, Dictionary<string, LiveRpnFormulaDto>? formulas)
    {
        if (string.IsNullOrWhiteSpace(rpnName)) return "unknown";
        string key = rpnName.Trim();
        if (formulas == null || !formulas.TryGetValue(key, out var subRpn) || string.IsNullOrWhiteSpace(subRpn?.InfixFormula))
            return key;
        string expr = subRpn.InfixFormula.Trim();
        if (expr.StartsWith(key + " =", StringComparison.OrdinalIgnoreCase))
            expr = expr[(key.Length + 2)..].TrimStart();
        return string.Equals(key, "SubmissionCostRpn", StringComparison.OrdinalIgnoreCase) ? expr : $"{key} = {expr}";
    }

    private static readonly Regex CultureSpecificEraFormulaRegex = new(@"_Era\d+_([A-Za-z][A-Za-z0-9]+)_([A-Za-z][A-Za-z0-9_]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly HashSet<string> GenericEraFormulaSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        "Base", "Default", "Standard", "Tech", "Technology", "Unit", "District", "Extension", "City", "Army",
        "Minor", "Star", "Curiosity", "Global", "Era", "Project", "Wonder", "Resource", "Luxury", "Strategic",
        "Naval", "Air", "Land", "Battle", "Siege", "Trade", "Diplomacy", "Civic", "Religion", "Tenet", "Pollution", "Stability"
    };

    public static bool IsDeprecatedFormulaKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) &&
        (key.EndsWith("_Deprecated", StringComparison.OrdinalIgnoreCase) ||
         key.Contains("_Deprecated_", StringComparison.OrdinalIgnoreCase));

    public static bool IsCultureSpecificFormulaKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        if (key.Contains("Civilization_", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("Faction_", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("LegacyTrait_", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("Emblematic", StringComparison.OrdinalIgnoreCase))
            return true;
        var m = CultureSpecificEraFormulaRegex.Match(key);
        if (!m.Success) return false;
        string seg1 = m.Groups[1].Value;
        return !GenericEraFormulaSegments.Contains(seg1) &&
               !seg1.StartsWith("Tier", StringComparison.OrdinalIgnoreCase) &&
               !seg1.StartsWith("Level", StringComparison.OrdinalIgnoreCase);
    }

    private static string RenderFormulas(EmpireCompleteHumanView view, MatchRulesSnapshotDto? rules, string? filter)
    {
        if (rules == null)
            return UnavailableSectionNotice(view, "formulas");

        var sb = new StringBuilder();
        bool hasFilter = !string.IsNullOrWhiteSpace(filter);
        sb.AppendLine($"## Match rules: formulas | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}{(hasFilter ? $" | filter=`{filter}`" : "")}");
        if (rules.Formulas is not { Count: > 0 })
        {
            sb.AppendLine("- No live RPN formulas reported.");
        return sb.ToString().TrimEnd();
        }

        int deprecatedTotal = rules.Formulas.Values.Count(f => IsDeprecatedFormulaKey(f.Key));
        int activeTotal = rules.Formulas.Count - deprecatedTotal;
        IEnumerable<LiveRpnFormulaDto> items = hasFilter
            ? rules.Formulas.Values
            : rules.Formulas.Values.Where(f => !IsDeprecatedFormulaKey(f.Key));
        if (hasFilter)
        {
            string q = filter!.Trim();
            items = items.Where(f =>
                (f.Key != null && f.Key.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (f.Category != null && f.Category.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (f.InfixFormula != null && f.InfixFormula.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (IsDeprecatedFormulaKey(f.Key) && "deprecated".Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (IsCultureSpecificFormulaKey(f.Key) && "culture-specific".Contains(q, StringComparison.OrdinalIgnoreCase)));
        }

        var matched = items.OrderBy(f => string.IsNullOrWhiteSpace(f.Category) ? "Other" : f.Category, StringComparer.Ordinal)
            .ThenBy(f => f.Key ?? string.Empty, StringComparer.Ordinal).ToList();
        var groups = matched.GroupBy(f => string.IsNullOrWhiteSpace(f.Category) ? "Other" : f.Category).ToList();
        int matchedDeprecated = matched.Count(f => IsDeprecatedFormulaKey(f.Key));

        if (!hasFilter && deprecatedTotal > 0)
            sb.AppendLine($"Showing {matched.Count} of {activeTotal} live engine RPN formulas ({deprecatedTotal} deprecated formula(s) hidden by default — search `targetId=\"formulas:deprecated\"` to inspect).");
        else if (hasFilter && matchedDeprecated > 0)
            sb.AppendLine($"Showing {matched.Count} of {rules.Formulas.Count} live engine RPN formulas ({matchedDeprecated} [DEPRECATED] unused engine entry/entries; filter via `targetId=\"formulas:<keyword>\"`).");
        else if (hasFilter && deprecatedTotal > 0)
            sb.AppendLine($"Showing {matched.Count} of {activeTotal} live engine RPN formulas ({deprecatedTotal} deprecated hidden; filter via `targetId=\"formulas:<keyword>\"`).");
        else
            sb.AppendLine($"Showing {matched.Count} of {rules.Formulas.Count} live engine RPN formulas (filter via `targetId=\"formulas:<keyword>\"`).");

        if (!hasFilter && groups.Count > 0)
        {
            string catIndex = string.Join(", ", groups.Select(g =>
            {
                int cs = g.Count(f => IsCultureSpecificFormulaKey(f.Key));
                return cs > 0 ? $"{g.Key} ({g.Count()}, {cs} culture-specific)" : $"{g.Key} ({g.Count()})";
            }));
            sb.AppendLine($"Categories: {catIndex} — filter via `targetId=\"formulas:<category|keyword>\"`");
        }
        bool expansionDisabled = view?.Diplomacy?.ExpansionActive == false;
        foreach (var grp in groups)
        {
            sb.AppendLine();
            sb.AppendLine($"### {grp.Key}");
            foreach (var f in grp)
            {
                string tags = (IsDeprecatedFormulaKey(f.Key) ? " [DEPRECATED]" : "") +
                              (IsCultureSpecificFormulaKey(f.Key) ? " [culture-specific]" : "") +
                              (expansionDisabled && IsTogetherWeRuleExpansionFormulaKey(f.Key) ? " [Together We Rule DLC — inactive in this match]" : "");
                string vars = f.Variables is { Count: > 0 } ? $" [vars: {string.Join(", ", f.Variables)}]" : "";
                sb.AppendLine($"- `{f.Key}` = `{f.InfixFormula ?? "unknown"}`{tags}{vars}");
            }
        }
        return sb.ToString().TrimEnd();
    }

    private static string JoinOrNone(List<string>? items, string separator = ", ") =>
        items is { Count: > 0 } ? string.Join(separator, items) : "none";
}
