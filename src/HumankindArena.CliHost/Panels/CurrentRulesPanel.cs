using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // Same reader for each seat. This panel receives no global overview, archive path or fallback config.
    private static string RenderCurrentRules(EmpireCompleteHumanView view) => CurrentRulesPanel.Format(view);
    private static string RenderCurrentRules(EmpireCompleteHumanView view, string? section, string? sidecarDirectory) =>
        CurrentRulesPanel.Format(view, null, null, section, sidecarDirectory);
}

/// <summary>
/// Live match rulebook panel (<c>view_panel(tab="rules", targetId="&lt;section&gt;")</c>).
/// Renders 100% engine-forwarded live match rules, viewer Tier-4 multipliers, descriptors, and RPN formulas
/// with zero hardcoded game parameters. Missing/unobserved readings stay <c>unknown</c> (distinct from 0/false/negative).
/// </summary>
public static partial class CurrentRulesPanel
{
    public static readonly IReadOnlyList<string> SectionNames = new[]
    {
        "summary",
        "speed_endgame",
        "eras_stars",
        "stability_revolution",
        "pollution",
        "combat_siege_air",
        "diplomacy_war",
        "culture_religion",
        "trade_resources",
        "minors",
        "formulas",
        "live"
    };

    public static string Format(EmpireCompleteHumanView view) => Format(view, null, null, null, null);

    public static string Format(
        EmpireCompleteHumanView view,
        MatchRulesSnapshotDto? matchRules,
        EmpireLiveRulesDto? liveRules,
        string? section = null) => Format(view, matchRules, liveRules, section, null);

    public static string Format(
        EmpireCompleteHumanView view,
        MatchRulesSnapshotDto? matchRules,
        EmpireLiveRulesDto? liveRules,
        string? section,
        string? offlineSidecarDirectory)
    {
        var scopedMatch = IsMatchInScope(view, matchRules) ? matchRules : null;
        var scopedLive = IsLiveRulesInScope(view, liveRules) ? liveRules : null;
        string? liveSidecarSource = null;
        bool ignoredLiveSidecar = false;

        var (canonical, formulaFilter) = ParseSectionSelector(section);
        if (canonical == "live" && scopedLive == null && !string.IsNullOrWhiteSpace(offlineSidecarDirectory))
        {
            if (EnginePanelInspector.TryLoadOfflineSidecar<EmpireLiveRulesDto>(
                    offlineSidecarDirectory, EnginePanelInspector.LiveRulesSidecarFileName, out var sidecar, out var sourceName))
            {
                if (IsLiveRulesInScope(view, sidecar) && IsLiveRulesSidecarPinned(view, sidecar!))
                {
                    scopedLive = sidecar;
                    liveSidecarSource = sourceName;
                }
                else
                {
                    ignoredLiveSidecar = true;
                }
            }
        }
        return canonical switch
        {
            "summary" => RenderSummary(view, scopedMatch, scopedLive),
            "speed_endgame" => RenderSpeedAndEndGame(view, scopedMatch),
            "eras_stars" => RenderErasAndStars(view, scopedMatch, scopedLive),
            "stability_revolution" => RenderStabilityAndRevolution(view, scopedMatch, scopedLive),
            "pollution" => RenderPollution(view, scopedMatch),
            "combat_siege_air" => RenderCombatSiegeAndAir(view, scopedMatch),
            "diplomacy_war" => RenderDiplomacyAndWar(view, scopedMatch),
            "culture_religion" => RenderCultureAndReligion(view, scopedMatch),
            "trade_resources" => RenderTradeAndResources(view, scopedMatch),
            "minors" => RenderMinors(view, scopedMatch, scopedLive),
            "formulas" => RenderFormulas(view, scopedMatch, formulaFilter),
            "live" => RenderLiveRules(view, scopedLive, liveSidecarSource, ignoredLiveSidecar),
            _ => RenderUnknownSection(view, section!)
        };
    }

    private static bool IsMatchInScope(EmpireCompleteHumanView view, MatchRulesSnapshotDto? matchRules)
    {
        if (matchRules == null || view?.Meta==null ||
            (matchRules.ExtractedTurn.HasValue && matchRules.ExtractedTurn!=view.Meta.Turn) ||
            (matchRules.LoadId!=null && (matchRules.LoadId!=view.Meta.LoadId || matchRules.ExtractedTurn!=view.Meta.Turn ||
              matchRules.SandboxFrame is not >=0 || matchRules.SandboxFrame<view.Meta.SandboxFrame)))return false;
        string viewGameId = view?.Meta?.GameId ?? string.Empty;
        string ruleGameId = matchRules.GameId ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(viewGameId) && !string.IsNullOrWhiteSpace(ruleGameId) &&
            !string.Equals(viewGameId, ruleGameId, StringComparison.Ordinal))
            return false;
        return true;
    }

    private static bool IsLiveRulesSidecarPinned(EmpireCompleteHumanView view, EmpireLiveRulesDto sidecar) =>
        view?.Meta != null &&
        !string.IsNullOrWhiteSpace(sidecar.GameId) &&
        string.Equals(sidecar.GameId, view.Meta.GameId, StringComparison.Ordinal) &&
        !string.IsNullOrWhiteSpace(sidecar.LoadId) &&
        string.Equals(sidecar.LoadId, view.Meta.LoadId, StringComparison.Ordinal) &&
        sidecar.Turn.HasValue && sidecar.Turn.Value == view.Meta.Turn &&
        sidecar.SandboxFrame.HasValue && sidecar.SandboxFrame.Value >= 0 &&
        sidecar.SandboxFrame.Value >= view.Meta.SandboxFrame;

    private static bool IsLiveRulesInScope(EmpireCompleteHumanView view, EmpireLiveRulesDto? liveRules)
    {
        if (liveRules == null || view?.Meta == null) return false;
        if (liveRules.EmpireIndex != view.Meta.EmpireIndex ||
            (liveRules.Turn.HasValue && liveRules.Turn!=view.Meta.Turn) ||
            (liveRules.LoadId!=null && (liveRules.LoadId!=view.Meta.LoadId || liveRules.Turn!=view.Meta.Turn ||
             liveRules.SandboxFrame is not >=0 || liveRules.SandboxFrame<view.Meta.SandboxFrame))) return false;
        string viewGameId = view.Meta.GameId ?? string.Empty;
        string liveGameId = liveRules.GameId ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(viewGameId) && !string.IsNullOrWhiteSpace(liveGameId) &&
            !string.Equals(viewGameId, liveGameId, StringComparison.Ordinal))
            return false;
        return true;
    }

    public static bool SupportsSection(string? raw)=>SectionNames.Contains(ParseSectionSelector(raw).Canonical);

    internal static (string Canonical, string? FormulaFilter) ParseSectionSelector(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return ("summary", null);
        string trimmed = raw.Trim();
        string low = trimmed.ToLowerInvariant();
        if (low.StartsWith("formulas:", StringComparison.Ordinal))
            return ("formulas", trimmed["formulas:".Length..].Trim());
        if (low.StartsWith("rpn:", StringComparison.Ordinal))
            return ("formulas", trimmed["rpn:".Length..].Trim());

        string mapped = low switch
        {
            "summary" or "index" or "overview" => "summary",
            "speed_endgame" or "speed" or "game_speed" or "endgame" or "end_game" or "victory" or "options" => "speed_endgame",
            "eras_stars" or "era_stars" or "fame_stars" or "fame" or "progression" or "eras" or "era" or "stars" or "timeline" => "eras_stars",
            "stability_revolution" or "stability" or "revolution" or "public_order" or "growth" => "stability_revolution",
            "pollution" or "climate" => "pollution",
            "combat_siege_air" or "combat_military" or "military" or "combat" or "siege" or "nukes" or "air" or "battle" => "combat_siege_air",
            "diplomacy_war" or "diplomacy" or "war" or "warscore" or "war_score" => "diplomacy_war",
            "culture_religion" or "culture" or "religion" or "osmosis" or "tenets" => "culture_religion",
            "trade_resources" or "trade_economy" or "trade" or "economy" or "resources" or "luxuries" => "trade_resources",
            "minors" or "minor" or "patronage" or "independents" => "minors",
            "formulas" or "formula" or "rpn" => "formulas",
            "live" or "live_rules" or "multipliers" or "cooldowns" => "live",
            _ => low
        };
        return (mapped, null);
    }

    private static string RenderUnknownSection(EmpireCompleteHumanView view, string requested)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"## Match rules — unknown section `{requested}` | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
        sb.AppendLine($"Valid sections (`view_panel(tab=\"rules\", targetId=\"<section>\")`): {string.Join(", ", SectionNames.Select(s => $"`{s}`"))}.");
        sb.AppendLine("You may also filter formulas via `targetId=\"formulas:<keyword>\"`.");
        return sb.ToString().TrimEnd();
    }

    private static string RenderSummary(
        EmpireCompleteHumanView view,
        MatchRulesSnapshotDto? matchRules,
        EmpireLiveRulesDto? liveRules)
    {
        var m = view.Meta;
        var era = view.EraAndCulture;
        var e = view.Economy;
        var cc = view.CultureAndCivics;
        var religion = view.Religion;
        var sb = new StringBuilder();

        sb.AppendLine($"## Current rules and prices | T{m.Turn} | E{m.EmpireIndex}");
        sb.AppendLine($"Game speed multiplier {NonNegFloat(m.GameSpeedMultiplier > 0 ? m.GameSpeedMultiplier : null)}. Values reflect this observation.");
        if (view.UnavailableSections?.Count > 0)
        {
            sb.AppendLine("Some sections are unavailable. Refresh before relying on prices or eligibility.");
            return sb.ToString().TrimEnd();
        }

        AppendSummaryEndGameConditions(sb, view, matchRules);
        bool isFinalEra = IsFinalEraReached(view, matchRules);
        bool live0620 = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);
        sb.AppendLine(isFinalEra
            ? (live0620
                ? $"Era {era.CurrentEraIndex} (final era reached), stars earned {NonNegFloat(era.EraStarsEarned)}, no next-era star requirement (final era reached; era stars still grant Fame), next era unlocked {BoolState(era.IsNextEraUnlocked)}, currently unlocked options {CountValue(era.UnlockedFactionCount)}."
                : $"Era {era.CurrentEraIndex} (final era reached), stars earned {NonNegFloat(era.EraStarsEarned)}, required 0 (no further era advancement exists; era stars still grant Fame), next era unlocked {BoolState(era.IsNextEraUnlocked)}, currently unlocked options {CountValue(era.UnlockedFactionCount)}.")
            : $"Era {era.CurrentEraIndex}, stars earned {NonNegFloat(era.EraStarsEarned)}, required {NonNegFloat(era.EraStarsRequired)}, next era unlocked {BoolState(era.IsNextEraUnlocked)}, currently unlocked options {CountValue(era.UnlockedFactionCount)}.");
        foreach (var row in era.EraStars)
        {
            string goal = row.MaxLevel > 0 && row.UnlockedLevel >= row.MaxLevel ? "complete" :
                $"score {EraProgress.ScoreText(row)}, next goal {EraProgress.TargetText(row)}, reward {EraProgress.Reward(row)} Fame";
            sb.AppendLine($"- {FormatEraStarOrientationLabel(row)} {row.UnlockedLevel}/{NonNegFloat(row.MaxLevel)} | {goal}");
        }
        sb.AppendLine($"City count toward cap {NonNegFloat(e.CityCountingTowardCap)}/{NonNegFloat(e.CityCap)}.");
        sb.AppendLine(e.PublicOrderCrisisThreshold >= 0 && e.PublicOrderEcstaticThreshold > e.PublicOrderCrisisThreshold
            ? $"Public order: Unrest at or below {NonNegFloat(e.PublicOrderCrisisThreshold)}%, Jubilation above {NonNegFloat(e.PublicOrderEcstaticThreshold)}%."
            : "Public order thresholds unknown.");
        sb.AppendLine(LiveSocietyReadout.FormatRulesCivicCosts(view));
        sb.AppendLine($"Axes unlocked {BoolState(cc.AxesUnlocked)}. See view_panel(tab=\"civics\") for live sections and bonuses.");
        sb.AppendLine($"Founding population threshold {CountValue(religion.FirstReligionPopulationThreshold)}, eligible now {BoolState(religion.CanCreateFirstReligion)}, exclusive tenets after founding {BoolState(religion.TenetsExclusive)}.");
        foreach (var t in religion.TenetTiers.Where(t => t.TierIndex > 0).OrderBy(t => t.TierIndex))
            sb.AppendLine($"- Tier {t.TierIndex}: followers required {CountValue(t.FollowersThreshold)}, remaining options {CountValue(t.NumberOfRemainingTenets)}.");
        if (view.WondersAndProjects.ArtificialWonders.Any(w => w.CanClaimNow))
            sb.AppendLine($"Current wonder claim quote {EnginePanelInspector.WonderPrice(EnginePanelInspector.ClaimThreshold(view.WondersAndProjects))} Influence. Check each wonder for eligibility.");

        if (liveRules != null)
        {
            sb.AppendLine();
            sb.AppendLine($"### Viewer Live Multipliers (Tier-4 | E{liveRules.EmpireIndex} | GlobalEra={IntValue(liveRules.GlobalEraIndex)})");
            if (liveRules.EvaluatedMultipliers is { Count: > 0 })
            {
                foreach (var kv in liveRules.EvaluatedMultipliers.OrderBy(k => k.Key, StringComparer.Ordinal))
                    sb.AppendLine($"- {kv.Key}: {DecValue(kv.Value)}");
            }
            else
            {
                sb.AppendLine("- No live Tier-4 multipliers reported.");
            }
            if (liveRules.ActiveMinorEraRule != null)
            {
                var me = liveRules.ActiveMinorEraRule;
                sb.AppendLine($"- ActiveMinorEra: {me.DefinitionName ?? "unknown"} (Era={IntValue(me.EraIndex)}, PatronageBaseEraCost={IntValue(me.PatronageBaseEraCost)}, StartTurn={IntValue(me.MinorFactionStartingTurn)})");
            }
            if (liveRules.ExtendedRules != null)
            {
                var ext = liveRules.ExtendedRules;
                string baseCount = ext.EmpireBaseProperties != null ? ext.EmpireBaseProperties.Count.ToString(CultureInfo.InvariantCulture) : "unknown";
                string cdCount = ext.LiveCooldowns != null ? ext.LiveCooldowns.Count.ToString(CultureInfo.InvariantCulture) : "unknown";
                string flagCount = ext.LiveFlags != null ? ext.LiveFlags.Count.ToString(CultureInfo.InvariantCulture) : "unknown";
                sb.AppendLine($"- ExtendedLiveRules: {baseCount} Empire base properties, {cdCount} cooldowns, {flagCount} flags, BattleAutoDeployment={BoolState(ext.BattleAutoDeployment)} (detail: view_panel(tab=\"rules\", targetId=\"live\")).");
            }
        }

        if (matchRules != null)
        {
            sb.AppendLine();
            sb.AppendLine("### Live Match Rulebook Snapshot");
            var gs = matchRules.GameSpeed;
            string speedLabel = gs != null && !string.IsNullOrWhiteSpace(gs.LocalizedName)
                ? $"{gs.LocalizedName} ({gs.DefinitionName})"
                : (gs?.DefinitionName ?? "unknown");
            int? globalEra = liveRules?.GlobalEraIndex ?? matchRules.TimelineAndEras?.GlobalEraIndex;
            sb.AppendLine($"- Speed: {speedLabel} | DefaultMult={DecValue(gs?.DefaultGameSpeedMultiplier)} | ProdMult={DecValue(gs?.ProductionCostMultiplier)} | TechMult={DecValue(gs?.TechnologyCostMultiplier)} | GrowthMult={DecValue(gs?.GrowthGainMultiplier)}");
            sb.AppendLine($"- Timeline: {matchRules.TimelineAndEras?.TimelineDefinitionName ?? "unknown"} | Eras {IntValue(matchRules.TimelineAndEras?.StartingEraIndex)}..{IntValue(matchRules.TimelineAndEras?.EndingEraIndex)} | GlobalEra={IntValue(globalEra)} | GrowthStockLimit={DecValue(matchRules.StabilityAndRevolution?.GrowthStockLimitExact)}");
            sb.AppendLine($"- Live catalog: {(matchRules.Formulas != null ? matchRules.Formulas.Count.ToString(CultureInfo.InvariantCulture) : "unknown")} RPN formulas, {(matchRules.RuleDescriptors != null ? matchRules.RuleDescriptors.Count.ToString(CultureInfo.InvariantCulture) : "unknown")} rule descriptors, {(matchRules.VisibleSessionOptions != null ? matchRules.VisibleSessionOptions.Count.ToString(CultureInfo.InvariantCulture) : "unknown")} session options (DB rev {IntValue(matchRules.DatabaseRevision)}).");
        }

        sb.AppendLine();
        if (matchRules == null)
        {
            sb.AppendLine("Rulebook sections (`view_panel(tab=\"rules\", targetId=\"<section>\")`): " +
                "`speed_endgame`, `eras_stars`, `pollution` (live view facts available offline; full multipliers/formulas require live Bridge) | " +
                "`stability_revolution`, `combat_siege_air`, `diplomacy_war`, `culture_religion`, `trade_resources`, `minors`, `formulas` (require live Bridge connection).");
        }
        else
        {
            sb.AppendLine("Rulebook sections (`view_panel(tab=\"rules\", targetId=\"<section>\")`): " +
                string.Join(", ", SectionNames.Where(s => s != "summary").Select(s => $"`{s}`")) + ".");
        }
        return sb.ToString().TrimEnd();
    }

    internal static bool IsFinalEraReached(EmpireCompleteHumanView view, MatchRulesSnapshotDto? matchRules)
    {
        var era = view?.EraAndCulture;
        if (era == null)
            return false;
        int? timeline=matchRules?.TimelineAndEras?.EndingEraIndex ??
            view!.LateSocietyEconomy?.ClimateAndTimeline?.EndingEraIndex;
        if (timeline is >=0) return era.CurrentEraIndex >= timeline;
        if (era.EraStarsRequired != 0)
            return false;
        var active=view!.Meta?.EndGame?.Conditions?.Where(c=>c!=null && !c.IsHidden && c.IsEnabled==true &&
            c.TypeName=="EraLimit" && c.EraLimit>=0).Select(c=>c.EraLimit).Distinct().Take(2).ToList();
        if (active is {Count:>0})return active.Count==1 && era.CurrentEraIndex>=active[0];
        if (view.Meta?.EndGameEraLimit is int disclosed && disclosed>0 &&
            view.Meta.EndGame?.Conditions?.Any(c=>c?.TypeName=="EraLimit")!=true)
            return era.CurrentEraIndex >= disclosed;
        // A temporarily empty choice list cannot establish the timeline's last era.
        return false;
    }

    private static void AppendSummaryEndGameConditions(
        StringBuilder sb,
        EmpireCompleteHumanView view,
        MatchRulesSnapshotDto? matchRules)
    {
        var m = view.Meta;
        var e = view.Economy;
        var enabled = new List<string>();
        var disabled = new List<string>();
        var unknownSwitch = new List<string>();

        static void AddUnique(List<string> list, string? name)
        {
            if (!string.IsNullOrWhiteSpace(name) && !list.Contains(name, StringComparer.OrdinalIgnoreCase))
                list.Add(name);
        }

        var viewPublic = m.EndGame?.Conditions?.Where(x => x != null && !x.IsHidden).ToList();
        if (viewPublic is { Count: > 0 })
        {
            foreach (var c in viewPublic)
            {
                string name = string.IsNullOrWhiteSpace(c.TypeName) ? c.DefinitionName : c.TypeName;
                if (c.IsEnabled == true) AddUnique(enabled, name);
                else if (c.IsEnabled == false) AddUnique(disabled, name);
                else AddUnique(unknownSwitch, name);
            }
        }
        else if (matchRules?.EndGame?.Conditions is { Count: > 0 })
        {
            foreach (var c in matchRules.EndGame.Conditions)
            {
                if (c == null) continue;
                string name = string.IsNullOrWhiteSpace(c.TypeName) ? c.DefinitionName : c.TypeName;
                if (c.IsEnabled == true) AddUnique(enabled, name);
                else if (c.IsEnabled == false) AddUnique(disabled, name);
                else AddUnique(unknownSwitch, name);
            }
        }

        if (enabled.Count == 0 && disabled.Count == 0 && unknownSwitch.Count == 0)
        {
            sb.AppendLine("Public end conditions unavailable");
        }
        else
        {
            var switchParts = new List<string>
            {
                "enabled=[" + (enabled.Count > 0 ? string.Join(", ", enabled) : "none") + "]"
            };
            if (disabled.Count > 0)
                switchParts.Add("disabled=[" + string.Join(", ", disabled) + "]");
            if (unknownSwitch.Count > 0)
                switchParts.Add("unknown=[" + string.Join(", ", unknownSwitch) + "]");
            sb.AppendLine("Public end conditions (EndGameDefinition activation switches, not progress): " + string.Join(" | ", switchParts));
        }

        if (viewPublic is { Count: > 0 })
        {
            foreach (var rc in viewPublic)
            {
                if (rc.IsEnabled != true || rc.RequiredTechnologies is not { Count: > 0 }) continue;
                var reqTechs = rc.RequiredTechnologies.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (reqTechs.Count > 0)
                {
                    string condName = !string.IsNullOrWhiteSpace(rc.TypeName) ? rc.TypeName : rc.DefinitionName;
                    sb.AppendLine($"End-game required technologies ({condName}): {string.Join(", ", reqTechs)}");
                }
            }
        }

        if (m.EndGame != null && EndGameVisibility.HasPublicTurnLimit(m.EndGame))
            sb.AppendLine($"Turn limit {m.EndGame.TurnLimit}");

        bool pollutionEndGameDisabledWithAtmosphere = IsPollutionEndGameDisabledWithActiveAtmosphere(view, matchRules);
        bool pollutionDisabled = IsPollutionFullyDisabled(view, matchRules);

        if (pollutionEndGameDisabledWithAtmosphere)
        {
            string atmoInline = FormatInlineLiveAtmosphereTag(view);
            sb.AppendLine("Pollution EndGame trigger: disabled; Atmosphere/Territory pollution tiers remain active" + atmoInline + ".");
        }
        else if (pollutionDisabled)
        {
            sb.AppendLine("Pollution end condition: disabled in this match (pollution system disabled).");
        }
        else if (disabled.Contains("Pollution", StringComparer.OrdinalIgnoreCase))
        {
            sb.AppendLine("Pollution end condition: disabled in EndGameDefinition.");
        }
        else if (enabled.Contains("Pollution", StringComparer.OrdinalIgnoreCase))
        {
            decimal? pollutionLimit = ConstructionDuration.ObservedAmount(e.GlobalEndGamePollutionThresholdExact, e.GlobalEndGamePollutionThreshold)
                ?? matchRules?.PollutionAndClimate?.EffectiveEndGamePollutionThresholdExact;
            if (pollutionLimit.HasValue)
            {
                var pol = matchRules?.PollutionAndClimate;
                string factorDetail = pol != null && (pol.BaseEndGamePollutionThresholdExact.HasValue || pol.WorldSizeFactorExact.HasValue)
                    ? $" (effective = base {DecValue(pol.BaseEndGamePollutionThresholdExact)} x WorldSizeFactor {DecValue(pol.WorldSizeFactorExact)})"
                    : string.Empty;
                sb.AppendLine($"Pollution threshold {pollutionLimit.Value.ToString("0.###", CultureInfo.InvariantCulture)}{factorDetail}");
            }
            else
            {
                sb.AppendLine("Pollution threshold unknown");
            }
        }
    }

    private static string FormatInlineLiveAtmosphereTag(EmpireCompleteHumanView view)
    {
        var lse = view.LateSocietyEconomy;
        var ct = lse?.ClimateAndTimeline;
        if (ct == null || ct.AtmospherePollutionLevel is not int lvl)
            return string.Empty;
        if (lse!.ViewerEmpireIndex.HasValue && view.Meta.EmpireIndex >= 0 && lse.ViewerEmpireIndex.Value != view.Meta.EmpireIndex)
            return string.Empty;
        string levelName = !string.IsNullOrWhiteSpace(ct.AtmospherePollutionLevelName)
            ? " " + ct.AtmospherePollutionLevelName.Trim()
            : string.Empty;
        string levelTag = lvl < 0
            ? (!string.IsNullOrWhiteSpace(ct.AtmospherePollutionLevelName) ? ct.AtmospherePollutionLevelName.Trim() : "None (below L0)")
            : $"L{lvl.ToString(CultureInfo.InvariantCulture)}{levelName}";
        string statusName = !string.IsNullOrWhiteSpace(ct.AtmospherePollutionStatusName) ? ct.AtmospherePollutionStatusName.Trim() : (lvl < 0 ? "None" : "unknown");
        decimal? globalStock = ct.WorldAtmospherePollutionStockExact ?? ConstructionDuration.ObservedAmount(view.Economy.GlobalPollutionStockExact, view.Economy.GlobalPollutionStock);
        string globalText = globalStock.HasValue ? globalStock.Value.ToString("0.###", CultureInfo.InvariantCulture) : "unknown";
        return $" — Atmosphere={levelTag} (Status={statusName}, Global={globalText}; detail: view_panel(tab=\"rules\", targetId=\"pollution\"))";
    }

    public static bool IsTogetherWeRuleExpansionFormulaKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return false;
        string k = key.Trim();
        return k.Contains("Leverage", StringComparison.OrdinalIgnoreCase) ||
               k.Contains("Consulat", StringComparison.OrdinalIgnoreCase) ||
               k.Contains("Embassy", StringComparison.OrdinalIgnoreCase) ||
               k.Contains("Congress", StringComparison.OrdinalIgnoreCase) ||
               k.Contains("WorldOrganisation", StringComparison.OrdinalIgnoreCase) ||
               k.Contains("WorldOrganization", StringComparison.OrdinalIgnoreCase) ||
               k.Contains("Agent", StringComparison.OrdinalIgnoreCase) ||
               k.StartsWith("CrisisVote_", StringComparison.OrdinalIgnoreCase) ||
               k.StartsWith("CivicVote_", StringComparison.OrdinalIgnoreCase) ||
               k.StartsWith("IdeologicalConsensus_", StringComparison.OrdinalIgnoreCase) ||
               k.StartsWith("Fame_EraStar_Diplomat_", StringComparison.OrdinalIgnoreCase) ||
               k.StartsWith("ArmyAction_ArmyDecoy_", StringComparison.OrdinalIgnoreCase) ||
               k.StartsWith("ArmyAction_DisorganizeArmy_", StringComparison.OrdinalIgnoreCase) ||
               k.StartsWith("ArmyAction_ManipulateCity_", StringComparison.OrdinalIgnoreCase) ||
               k.StartsWith("ArmyAction_TrackArmy_", StringComparison.OrdinalIgnoreCase) ||
               k.StartsWith("ArmyAction_WatchCity_", StringComparison.OrdinalIgnoreCase);
    }

    public static string FormatGameSpeedPollutionDefinition(GameSpeedRulesDto gs, MatchRulesSnapshotDto? rules) =>
        FormatGameSpeedPollutionDefinition(gs, rules, view: null);

    public static string FormatGameSpeedPollutionDefinition(GameSpeedRulesDto gs, MatchRulesSnapshotDto? rules, EmpireCompleteHumanView? view)
    {
        if (string.IsNullOrWhiteSpace(gs.PollutionDefinitionName)) return "unknown";
        string defName = gs.PollutionDefinitionName.Trim();
        string? activePolDef = rules?.PollutionAndClimate?.PollutionDefinitionName?.Trim();
        string mismatch = !string.IsNullOrWhiteSpace(activePolDef) && !string.Equals(activePolDef, defName, StringComparison.OrdinalIgnoreCase)
            ? $" [GameSpeed template; active PollutionManager={activePolDef}]" : string.Empty;
        if (IsPollutionEndGameDisabledWithActiveAtmosphere(view, rules))
            return $"{defName} (Pollution EndGame trigger: disabled; Atmosphere/Territory pollution tiers remain active){mismatch}";
        if (IsPollutionFullyDisabled(view, rules) && !string.Equals(defName, "PollutionDefinition_Disabled", StringComparison.OrdinalIgnoreCase))
            return $"{defName} (overridden -> PollutionDefinition_Disabled){mismatch}";
        return $"{defName}{mismatch}";
    }

    internal static string FormatPollutionDefinitionComparisonNote(MatchRulesSnapshotDto? rules)
    {
        string? gsDef = rules?.GameSpeed?.PollutionDefinitionName?.Trim();
        string? activeDef = rules?.PollutionAndClimate?.PollutionDefinitionName?.Trim();
        return string.IsNullOrWhiteSpace(gsDef) || string.IsNullOrWhiteSpace(activeDef) || string.Equals(gsDef, activeDef, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : $" (active PollutionManager def; differs from GameSpeed template `{gsDef}` shown in `rules:speed_endgame`)";
    }

    internal static string FormatPollutionTierStatusSuffix(string? statusName, bool isActiveTier, string? activePolDef = null)
    {
        if (string.IsNullOrWhiteSpace(statusName) || !statusName.Trim().EndsWith("_Disabled", StringComparison.OrdinalIgnoreCase)) return string.Empty;
        string src = !string.IsNullOrWhiteSpace(activePolDef) ? $" under `{activePolDef.Trim()}`" : string.Empty;
        return isActiveTier ? $" [active tier matches; `_Disabled` is the engine status ID suffix{src}]" : $" [`_Disabled` is the engine status ID suffix{src}]";
    }

    public static string FormatSessionOptionValueAndNote(
        EmpireCompleteHumanView? view,
        MatchRulesSnapshotDto? rules,
        string key,
        string? val)
    {
        if (string.Equals(key, "GameOption_EndGameConditionsActivation", StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrWhiteSpace(val))
        {
            return "(preset defaults — see active ActivationSwitches above)";
        }
        string renderedVal = val ?? "unknown";
        return renderedVal + FormatSessionOptionReconciliationNote(view, rules, key, val);
    }

    public static string FormatSessionOptionReconciliationNote(
        EmpireCompleteHumanView? view,
        MatchRulesSnapshotDto? rules,
        string key,
        string? val)
    {
        if (string.Equals(key, "GameOption_Pollution", StringComparison.OrdinalIgnoreCase))
        {
            if (IsPollutionEndGameDisabledWithActiveAtmosphere(view, rules))
                return " [Pollution EndGame trigger: disabled; Atmosphere/Territory pollution tiers remain active]";
            if (IsPollutionFullyDisabled(view, rules))
                return " [inactive — overridden by GameOption_PollutionEnabled=False]";
        }
        if (string.Equals(key, "GameOption_InternationalEnabled", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(val?.Trim(), "True", StringComparison.OrdinalIgnoreCase) &&
            view?.Diplomacy?.ExpansionActive == false)
        {
            return " [inactive — Together We Rule DLC not enabled in this match]";
        }
        return EndGameEffectiveTriggers.FormatSessionOptionOverrideNote(view, rules, key, val);
    }

    internal static bool IsPollutionEndGameDisabledWithActiveAtmosphere(EmpireCompleteHumanView? view, MatchRulesSnapshotDto? rules)
    {
        if (EnginePanelInspector.IsPollutionEndGameDisabledWithActiveAtmosphere(view))
            return true;
        if (view == null || rules?.PollutionAndClimate?.IsPollutionDisabled != true)
            return false;
        return EnginePanelInspector.IsAtmospherePollutionActive(ScopedClimateAndTimeline(view));
    }

    internal static bool IsPollutionFullyDisabled(EmpireCompleteHumanView? view, MatchRulesSnapshotDto? rules)
    {
        if (IsPollutionEndGameDisabledWithActiveAtmosphere(view, rules))
            return false;
        return EnginePanelInspector.IsPollutionDisabledInMatch(view) ||
               rules?.PollutionAndClimate?.IsPollutionDisabled == true;
    }

    private static LateSocietyEconomyTelemetryDto? ScopedLateSociety(EmpireCompleteHumanView view)
    {
        var late = view?.LateSocietyEconomy;
        if (late == null) return null;
        if (late.ViewerEmpireIndex.HasValue && view!.Meta != null && view.Meta.EmpireIndex >= 0 && late.ViewerEmpireIndex.Value != view.Meta.EmpireIndex) return null;
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view!, 0, 6, 19) && view!.Meta != null && (late.Turn != view.Meta.Turn || late.SandboxFrame != view.Meta.SandboxFrame)) return null;
        return late;
    }

    private static ClimateAndTimelineDto? ScopedClimateAndTimeline(EmpireCompleteHumanView view) => ScopedLateSociety(view)?.ClimateAndTimeline;

    internal static (Dictionary<int, int> CountsByTier, int ObservedOwn, int TotalOwn)? GetOwnTerritoryPollutionState(EmpireCompleteHumanView view, List<PollutionTierRuleDto>? tiers)
    {
        var late = ScopedLateSociety(view);
        if (view.Meta == null || view.Meta.EmpireIndex < 0 || late?.ViewerEmpireIndex != view.Meta.EmpireIndex) return null;
        if (late.ReligionBarriersAndTerritories?.TerritoryFaithDetails is not { Count: > 0 } details) return null;
        var ownTerrs = (view.Map?.ExploredTerritories ?? new List<TerritoryCompleteState>())
            .Where(t => t != null && t.TerritoryIndex >= 0 && t.OwnerEmpireIndex == view.Meta.EmpireIndex).Select(t => t.TerritoryIndex).ToHashSet();
        if (ownTerrs.Count == 0) return null;
        var validLevels = tiers?.Where(t => t != null).Select(t => t.LevelIndex).ToHashSet();
        var counts = new Dictionary<int, int>(); var seen = new HashSet<int>();
        foreach (var d in details)
        {
            if (d?.TerritoryIndex is not int tid || !ownTerrs.Contains(tid) || !d.LivePollutionLevel.HasValue || !seen.Add(tid)) continue;
            int lv = d.LivePollutionLevel.Value;
            if (lv >= 0 && (validLevels == null || validLevels.Contains(lv))) counts[lv] = counts.TryGetValue(lv, out int c) ? c + 1 : 1;
        }
        return seen.Count > 0 ? (counts, seen.Count, ownTerrs.Count) : null;
    }

    internal static string? FormatOwnTerritoryPollutionFooter((Dictionary<int, int> CountsByTier, int ObservedOwn, int TotalOwn)? state) =>
        state is not { } s || s.CountsByTier.Count > 0 ? null
            : (s.TotalOwn > s.ObservedOwn
                ? $"- Territory tier status: none active ({s.ObservedOwn}/{s.TotalOwn} own territories observed below tier thresholds; {s.TotalOwn - s.ObservedOwn} unobserved)."
                : $"- Territory tier status: none active (all {s.ObservedOwn} observed own territory/territories below tier thresholds).");

    private static string RenderSpeedAndEndGameFromView(EmpireCompleteHumanView view)
    {
        var m = view.Meta;
        var eg = m.EndGame;
        var sb = new StringBuilder();
        sb.AppendLine($"## Match rules: speed_endgame | T{m.Turn} | E{m.EmpireIndex} (view-resident facts)");
        sb.AppendLine("### Game Speed & Match Meta");
        sb.AppendLine($"- GameSpeedMultiplier: {NonNegFloat(m.GameSpeedMultiplier > 0 ? m.GameSpeedMultiplier : null)} | Difficulty: {(string.IsNullOrWhiteSpace(m.Difficulty) ? "unknown" : m.Difficulty)} | World: {m.WorldWidth}x{m.WorldHeight} (Wrap={BoolState(m.WorldWrap)}) | MajorEmpires: {CountValue(m.NumberOfMajorEmpires > 0 ? m.NumberOfMajorEmpires : null)}");
        if (m.EliminationCountdownDuration.HasValue)
            sb.AppendLine($"- EliminationCountdownDuration: {IntValue(m.EliminationCountdownDuration)}");

        sb.AppendLine();
        sb.AppendLine("### End-Game Conditions (EndGameDefinition activation switches — enabled/disabled, not progress)");
        if (eg != null)
        {
            string defName = !string.IsNullOrWhiteSpace(eg.ActiveDefinitionName) ? eg.ActiveDefinitionName
                : (!string.IsNullOrWhiteSpace(eg.DefinitionName) ? eg.DefinitionName : "unknown");
            string turnLimit;
            if (EndGameVisibility.HasPublicTurnLimit(eg))
            {
                turnLimit = IntValue(eg.TurnLimit);
            }
            else if (eg.IsEndless == true)
            {
                turnLimit = "none (Endless)";
            }
            else
            {
                var publicViewConds = eg.Conditions?.Where(c => c != null && !c.IsHidden).ToList();
                var tlCond = publicViewConds?.FirstOrDefault(c =>
                    string.Equals(c.TypeName, "TurnLimit", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(c.DefinitionName, "EndGameCondition_TurnLimit", StringComparison.OrdinalIgnoreCase));
                turnLimit = (tlCond != null && tlCond.IsEnabled == false) ||
                            (tlCond == null && publicViewConds is { Count: > 0 })
                    ? "none (TurnLimit condition disabled)"
                    : "unknown";
            }
            sb.AppendLine($"- Definition: {defName} | IsEndless: {BoolState(eg.IsEndless)} | TurnLimit: {turnLimit}");
        }
        AppendSummaryEndGameConditions(sb, view, null);
        var publicConds = eg?.Conditions?.Where(c => c != null && !c.IsHidden).ToList();
        if (publicConds is { Count: > 0 })
        {
            foreach (var c in publicConds)
            {
                var parts = new List<string> { $"enabled={BoolState(c.IsEnabled)}" };
                if (c.TurnLimit.HasValue) parts.Add($"baseTurnLimit={c.TurnLimit.Value}");
                if (c.EraLimit.HasValue) parts.Add($"eraLimit={c.EraLimit.Value}");
                if (c.EraStarLevelThresholdByCategory.HasValue) parts.Add($"eraStarThreshold={c.EraStarLevelThresholdByCategory.Value}");
                if (c.OptionalTurnBeforeTrigger.HasValue) parts.Add($"turnsBeforeTrigger={c.OptionalTurnBeforeTrigger.Value}");
                if (ConstructionDuration.ObservedAmount(c.ValueThresholdExact, c.ValueThreshold) is decimal th)
                    parts.Add($"threshold={DecValue(th)}" + (!string.IsNullOrWhiteSpace(c.ThresholdType) ? $" ({c.ThresholdType})" : string.Empty));
                if (c.RequiredTechnologies is { Count: > 0 })
                {
                    var techs = c.RequiredTechnologies.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    if (techs.Count > 0) parts.Add($"techs={string.Join(", ", techs)}");
                }
                sb.AppendLine($"- {(!string.IsNullOrWhiteSpace(c.TypeName) ? c.TypeName : c.DefinitionName ?? "unknown")}: {string.Join(" | ", parts)}");
            }
        }
        sb.AppendLine();
        sb.AppendLine("Note: Live match rulebook snapshot is unavailable (offline view or disconnected Bridge); rulebook-only fields (all 22 GameSpeed multipliers, Session Options, RPN formulas) are unavailable.");
        return sb.ToString().TrimEnd();
    }

    private static string RenderErasAndStarsFromView(EmpireCompleteHumanView view, EmpireLiveRulesDto? liveRules)
    {
        var m = view.Meta;
        var era = view.EraAndCulture;
        var ct = ScopedClimateAndTimeline(view);
        int? globalEra = liveRules?.GlobalEraIndex ?? ct?.GlobalEraIndex;
        var sb = new StringBuilder();
        sb.AppendLine($"## Match rules: eras_stars | T{m.Turn} | E{m.EmpireIndex} (view-resident facts)");
        sb.AppendLine($"- Timeline: {ct?.TimelineDefinitionName ?? "unknown"} | StartingEra: {IntValue(ct?.StartingEraIndex)} | EndingEra: {IntValue(ct?.EndingEraIndex)} | GlobalEra: {IntValue(globalEra)}");
        bool isFinalEra = IsFinalEraReached(view, null);
        string culture = !string.IsNullOrWhiteSpace(era.CurrentFactionLocalizedName)
            ? $"{era.CurrentFactionLocalizedName} ({era.CurrentFactionName})"
            : (string.IsNullOrWhiteSpace(era.CurrentFactionName) ? "unknown" : era.CurrentFactionName);
        bool live0620 = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);
        sb.AppendLine(isFinalEra
            ? (live0620
                ? $"- Viewer Era {era.CurrentEraIndex} ({culture}, Affinity={era.AffinityOrientation ?? "unknown"}): no next-era star requirement (final era reached; era stars still grant Fame) | StarsEarned={NonNegFloat(era.EraStarsEarned)} | NextEraUnlocked={BoolState(era.IsNextEraUnlocked)} | UnlockedOptions={CountValue(era.UnlockedFactionCount)}"
                : $"- Viewer Era {era.CurrentEraIndex} ({culture}, Affinity={era.AffinityOrientation ?? "unknown"}): final era reached (`required 0` means no further era advancement; era stars still grant Fame) | StarsEarned={NonNegFloat(era.EraStarsEarned)} | NextEraUnlocked={BoolState(era.IsNextEraUnlocked)} | UnlockedOptions={CountValue(era.UnlockedFactionCount)}")
            : $"- Viewer Era {era.CurrentEraIndex} ({culture}, Affinity={era.AffinityOrientation ?? "unknown"}): StarsEarned={NonNegFloat(era.EraStarsEarned)} | Required={NonNegFloat(era.EraStarsRequired)} | NextEraUnlocked={BoolState(era.IsNextEraUnlocked)} | UnlockedOptions={CountValue(era.UnlockedFactionCount)}");
        if (era.EraStars is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("### Viewer Era Stars");
            foreach (var row in era.EraStars)
            {
                string goal = row.MaxLevel > 0 && row.UnlockedLevel >= row.MaxLevel
                    ? "complete"
                    : $"score {EraProgress.ScoreText(row)}, next goal {EraProgress.TargetText(row)}, reward {EraProgress.Reward(row)} Fame";
                sb.AppendLine($"- {FormatEraStarOrientationLabel(row)} {row.UnlockedLevel}/{NonNegFloat(row.MaxLevel)} | {goal}");
            }
        }
        sb.AppendLine();
        sb.AppendLine("Note: Live match rulebook snapshot is unavailable (offline view or disconnected Bridge); rulebook-only fields (EraDefinitions catalog, tech-tier RPN formulas, catch-up parameters, difficulty descriptors) are unavailable.");
        return sb.ToString().TrimEnd();
    }

    private static string RenderPollutionFromView(EmpireCompleteHumanView view)
    {
        var m = view.Meta;
        var e = view.Economy;
        var ct = ScopedClimateAndTimeline(view);
        bool? disabled = ct?.IsPollutionDisabled ?? (e.PollutionEnabled.HasValue ? !e.PollutionEnabled.Value : (bool?)null);
        decimal? globalStock = ConstructionDuration.ObservedAmount(e.GlobalPollutionStockExact, e.GlobalPollutionStock) ?? ct?.WorldAtmospherePollutionStockExact;
        decimal? globalNet = ConstructionDuration.ObservedAmount(e.GlobalPollutionNetExact, e.GlobalPollutionNet) ?? ct?.WorldAtmospherePollutionNetExact;
        decimal? endGameThreshold = ConstructionDuration.ObservedAmount(e.GlobalEndGamePollutionThresholdExact, e.GlobalEndGamePollutionThreshold) ?? ct?.EndGamePollutionThresholdExact;
        decimal? lowThreshold = ConstructionDuration.ObservedAmount(e.GlobalLowPollutionThresholdExact, e.GlobalLowPollutionThreshold);
        decimal? ownStock = ConstructionDuration.ObservedAmount(e.EmpirePollutionStockExact, e.EmpirePollutionStock);
        decimal? ownNet = ConstructionDuration.ObservedAmount(e.EmpirePollutionNetExact, e.EmpirePollutionNet);

        bool pollutionEndGameDisabledWithAtmosphere = EnginePanelInspector.IsPollutionEndGameDisabledWithActiveAtmosphere(view);
        bool pollutionFullyDisabled = !pollutionEndGameDisabledWithAtmosphere &&
            (EnginePanelInspector.IsPollutionDisabledInMatch(view) || disabled == true);
        var sb = new StringBuilder();
        sb.AppendLine($"## Match rules: pollution | T{m.Turn} | E{m.EmpireIndex} (view-resident facts)");
        sb.AppendLine(pollutionEndGameDisabledWithAtmosphere
            ? $"- PollutionEndGameTrigger: disabled (Atmosphere/Territory tiers: active) | WorldSizeFactor: {DecValue(ct?.AtmosphereWorldSizeFactorExact)} | MajorEmpireCount: {CountValue(m.NumberOfMajorEmpires > 0 ? m.NumberOfMajorEmpires : null)}"
            : $"- PollutionEnabled: {BoolState(e.PollutionEnabled)} | Disabled: {BoolState(disabled)} | WorldSizeFactor: {DecValue(ct?.AtmosphereWorldSizeFactorExact)} | MajorEmpireCount: {CountValue(m.NumberOfMajorEmpires > 0 ? m.NumberOfMajorEmpires : null)}");
        sb.AppendLine("- PollutionEndGameDualSwitch: triggers only when GameOption_PollutionEnabled != \"False\" AND EndGameCondition_Pollution.IsEnabled == true.");
        string endGameThresholdText = pollutionEndGameDisabledWithAtmosphere || pollutionFullyDisabled
            ? FormatInactiveEndGamePollutionThreshold(endGameThreshold, globalStock)
            : $"EndGamePollutionThreshold={DecValue(endGameThreshold)}";
        sb.AppendLine($"- GlobalPollution: Stock={DecValue(globalStock)} | Net={DecValue(globalNet)}/t | {endGameThresholdText} | LowThreshold={DecValue(lowThreshold)}");
        if (ownStock.HasValue || ownNet.HasValue)
            sb.AppendLine($"- OwnPollution: Stock={DecValue(ownStock)} | Net={DecValue(ownNet)}/t");
        if (pollutionEndGameDisabledWithAtmosphere)
        {
            sb.AppendLine("- Status: Pollution EndGame trigger: disabled; Atmosphere/Territory pollution tiers remain active.");
        }
        else if (pollutionFullyDisabled)
        {
            sb.AppendLine("- Status: Pollution is DISABLED in this match. Pollution cannot trigger the endgame.");
        }
        if (!pollutionFullyDisabled)
        {
            if (!pollutionEndGameDisabledWithAtmosphere)
            {
                var polCond = m.EndGame?.Conditions?.FirstOrDefault(c => c != null && !c.IsHidden &&
                    (string.Equals(c.TypeName, "Pollution", StringComparison.OrdinalIgnoreCase) ||
                     (c.DefinitionName != null && c.DefinitionName.Contains("Pollution", StringComparison.OrdinalIgnoreCase))));
                if (polCond != null)
                    sb.AppendLine($"- EndGamePollutionCondition: enabled={BoolState(polCond.IsEnabled)}");
            }
            if (ct != null)
            {
                string? curLevelName = !string.IsNullOrWhiteSpace(ct.AtmospherePollutionLevelName)
                    ? ct.AtmospherePollutionLevelName.Trim()
                    : (ct.AtmospherePollutionLevel is int matchLv && ct.AtmospherePollutionTiers != null
                        ? ct.AtmospherePollutionTiers.FirstOrDefault(t => t != null && t.Level == matchLv && !string.IsNullOrWhiteSpace(t.LevelName))?.LevelName?.Trim()
                        : null);
                string levelText = ct.AtmospherePollutionLevel is int lv
                    ? (lv < 0
                        ? "None (below L0)"
                        : (!string.IsNullOrWhiteSpace(curLevelName) ? $"L{lv} ({curLevelName})" : $"L{lv}"))
                    : "unknown";
                string statusText = !string.IsNullOrWhiteSpace(ct.AtmospherePollutionStatusName)
                    ? ct.AtmospherePollutionStatusName
                    : (ct.AtmospherePollutionLevel is < 0 ? "None" : "unknown");
                int maxTierLv = ct.AtmospherePollutionTiers is { Count: > 0 }
                    ? ct.AtmospherePollutionTiers.Max(t => t.Level)
                    : int.MinValue;
                bool maxTierReached = !ct.NextAtmospherePollutionThresholdExact.HasValue &&
                    ct.AtmospherePollutionTiers is { Count: > 0 } &&
                    ct.AtmospherePollutionLevel is int curLv &&
                    curLv >= maxTierLv;
                string nextThresholdText = maxTierReached ? "MaxTierReached" : DecValue(ct.NextAtmospherePollutionThresholdExact);
                string turnsToNextText = maxTierReached
                    ? $"none (already above L{maxTierLv} threshold)"
                    : DecValue(ct.TurnsToNextAtmosphereThresholdExact);
                sb.AppendLine($"- AtmosphereState: Started={BoolState(ct.HasWorldPollutionStarted)} | Level={levelText} | Status={statusText} | NextThreshold={nextThresholdText} | TurnsToNext={turnsToNextText}");
            }
        }
        if (ct?.AtmospherePollutionTiers is { Count: > 0 })
        {
            int maxAtmoLv = ct.AtmospherePollutionTiers.Max(t => t.Level);
            bool atmoMaxReached = !ct.NextAtmospherePollutionThresholdExact.HasValue &&
                ct.AtmospherePollutionLevel is int activeCheck && activeCheck >= maxAtmoLv;
            sb.AppendLine();
            sb.AppendLine("### Atmosphere Pollution Tiers (world-size scaled)");
            foreach (var t in ct.AtmospherePollutionTiers)
            {
                string curTag = ct.AtmospherePollutionLevel is int activeLv && t.Level == activeLv
                    ? (atmoMaxReached ? " [CURRENT / MAX TIER REACHED]" : " [CURRENT]")
                    : string.Empty;
                sb.AppendLine($"- Level {t.Level} ({t.LevelName ?? "unknown"}){curTag}: effectiveThreshold={DecValue(t.ThresholdExact)} | TopPolluterFameBonus={DecValue(t.TopPolluterFameBonusExact)} | AppliedStatus={t.StatusName ?? "none"}{FormatPollutionTierStatusSuffix(t.StatusName, ct.AtmospherePollutionLevel is int chkLv && t.Level == chkLv)}");
            }
            var sharedLabels = FindSharedPollutionStatusLabels(ct.AtmospherePollutionTiers.Select(t => t?.StatusName));
            if (sharedLabels.Count > 0)
                sb.AppendLine($"- Note: The engine applies the shared status label \"{string.Join("\", \"", sharedLabels)}\" across tiers while severity differs by level; the active tier is marked [CURRENT].");
        }
        sb.AppendLine();
        sb.AppendLine(EmpireNativeBreakdownPanels.FormatRulesPollutionCrossLinks(view));
        sb.AppendLine("Note: Effective scaled atmosphere tiers and live stock/net above come from the turn snapshot; the live Bridge match rulebook snapshot is unavailable here (offline view or uncached rulebook), so rulebook-only fields (base unscaled thresholds, territory pollution tier descriptors, RPN formulas) are unavailable.");
        return sb.ToString().TrimEnd();
    }

    internal static string FormatInactiveEndGamePollutionThreshold(decimal? threshold, decimal? globalStock)
    {
        string value = DecValue(threshold);
        string clause = globalStock.HasValue && threshold.HasValue && globalStock.Value > threshold.Value
            ? $"even though Global > {value}"
            : $"even if Global > {value}";
        return $"EndGamePollutionThreshold={value} (inactive) (TRIGGER DISABLED / inactive under current match rules — does NOT end game {clause})";
    }

    private static string RenderLiveRules(
        EmpireCompleteHumanView view,
        EmpireLiveRulesDto? liveRules,
        string? sidecarSourceName = null,
        bool ignoredOutOfScopeSidecar = false)
    {
        var sb = new StringBuilder();
        string sourceTag = !string.IsNullOrWhiteSpace(sidecarSourceName) ? $" [offline sidecar: {sidecarSourceName}]" : string.Empty;
        sb.AppendLine($"## Match rules: live | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}{sourceTag}");
        if (liveRules == null)
        {
            sb.AppendLine("Live viewer empire rules snapshot is unavailable (offline view or stale/out-of-scope seat). No fallback values are assumed.");
            if (ignoredOutOfScopeSidecar)
                sb.AppendLine($"- Note: ignored out-of-scope or stale `{EnginePanelInspector.LiveRulesSidecarFileName}` sidecar.");
            return sb.ToString().TrimEnd();
        }
        sb.AppendLine($"- Viewer: E{liveRules.EmpireIndex} | Turn={IntValue(liveRules.Turn)} | Frame={IntValue(liveRules.SandboxFrame)} | GlobalEra={IntValue(liveRules.GlobalEraIndex)}");
        string moneyDeficitWarn = TreasuryReading.FormatMoneyDeficitEscalationWarning(
            BalanceReading.Money(view.Economy),
            TreasuryReading.TryReadConsecutiveDeficitTurns(liveRules, view, "ConsecutiveTurnEndedInMoneyDeficit"));
        if (moneyDeficitWarn.Length > 0)
            sb.AppendLine($"- Warning: {moneyDeficitWarn}");
        string infDeficitWarn = TreasuryReading.FormatInfluenceDeficitEscalationWarning(
            BalanceReading.Influence(view.Economy),
            TreasuryReading.TryReadConsecutiveDeficitTurns(liveRules, view, "ConsecutiveTurnEndedInInfluenceDeficit"));
        if (infDeficitWarn.Length > 0)
            sb.AppendLine($"- Warning: {infDeficitWarn}");
        var ext = liveRules.ExtendedRules;
        sb.AppendLine();
        sb.AppendLine("### Empire Base Live Rules (incl. internal engine properties)");
        if (ext?.EmpireBaseProperties is { Count: > 0 })
            foreach (var kv in ext.EmpireBaseProperties.OrderBy(k => k.Key, StringComparer.Ordinal))
                sb.AppendLine($"- {kv.Key}: {DecValue(kv.Value)}");
        else
            sb.AppendLine("- None reported.");
        sb.AppendLine();
        sb.AppendLine("### MajorEmpire Evaluated Live Multipliers");
        if (liveRules.EvaluatedMultipliers is { Count: > 0 })
            foreach (var kv in liveRules.EvaluatedMultipliers.OrderBy(k => k.Key, StringComparer.Ordinal))
                sb.AppendLine($"- {kv.Key}: {DecValue(kv.Value)}");
        else
            sb.AppendLine("- None reported.");
        if (ext != null)
        {
            sb.AppendLine();
            sb.AppendLine("### Own Live Cooldowns & Flags");
            sb.AppendLine($"- BattleAutoDeployment: {BoolState(ext.BattleAutoDeployment)}");
            if (ext.LiveCooldowns is { Count: > 0 })
                foreach (var kv in ext.LiveCooldowns.OrderBy(k => k.Key, StringComparer.Ordinal))
                    sb.AppendLine($"- {kv.Key}: {IntValue(kv.Value)}{(string.Equals(kv.Key, "DemilitarizeTerritoryCooldown", StringComparison.Ordinal) ? " (ticks in `BeginTurnPass_DemilitarizedTerritoryUpdate`, NOT end-of-turn `TurnEnd_CollectAffinityGauges`)" : string.Empty)}");
            if (ext.LiveFlags is { Count: > 0 })
                foreach (var kv in ext.LiveFlags.OrderBy(k => k.Key, StringComparer.Ordinal))
                    sb.AppendLine($"- {kv.Key}: {(string.IsNullOrWhiteSpace(kv.Value) ? "unknown" : kv.Value)}");
        }
        return sb.ToString().TrimEnd();
    }

    internal static List<string> FindSharedPollutionStatusLabels(IEnumerable<string?> statusLabels)
    {
        var counts = new Dictionary<string, (string Display, int Count)>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        foreach (string? raw in statusLabels)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string trimmed = raw.Trim();
            if (trimmed.Equals("none", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("unknown", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!counts.TryGetValue(trimmed, out var acc))
            {
                counts[trimmed] = (trimmed, 1);
                order.Add(trimmed);
            }
            else
            {
                counts[trimmed] = (acc.Display, acc.Count + 1);
            }
        }
        return order.Where(k => counts[k].Count >= 2).Select(k => counts[k].Display).ToList();
    }

    private static string FormatEraStarOrientationLabel(EraStarDto row) =>
        !string.IsNullOrWhiteSpace(row.LocalizedOrientation)
            ? row.LocalizedOrientation.Trim()
            : (!string.IsNullOrWhiteSpace(row.Orientation) ? row.Orientation.Trim() : "unknown");

    internal static string NonNegFloat(float? x) =>
        x is >= 0 && float.IsFinite(x.Value) ? x.Value.ToString("0.###", CultureInfo.InvariantCulture) : "unknown";

    internal static string FloatValue(float? x) =>
        x.HasValue && float.IsFinite(x.Value) ? x.Value.ToString("0.####", CultureInfo.InvariantCulture) : "unknown";

    internal static string DecValue(decimal? x) =>
        x.HasValue ? x.Value.ToString("0.####", CultureInfo.InvariantCulture) : "unknown";

    internal static string IntValue(int? n) =>
        n.HasValue ? n.Value.ToString(CultureInfo.InvariantCulture) : "unknown";

    internal static string CountValue(int? n) =>
        n.HasValue && n.Value >= 0 ? n.Value.ToString(CultureInfo.InvariantCulture) : "unknown";

    internal static string BoolState(bool? b) =>
        b.HasValue ? (b.Value ? "yes" : "no") : "unknown";

    internal static string FormatBracket(int? min, string? minType, int? max, string? maxType)
        => PlayerRuleRanges.Integer(min,minType,max,maxType);

    internal static string FormatFloatBracket(float? min, string? minType, float? max, string? maxType)
        => PlayerRuleRanges.Fraction(min,minType,max,maxType);
}
