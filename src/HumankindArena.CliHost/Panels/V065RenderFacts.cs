using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// v0.6.5 shared pure render facts. One canonical vocabulary for the three surfaces that display the
/// same engine data (turn prompt / view_panel / map lenses) so the model can never see two different
/// readings of one siege, upgrade set or attack target:
///
///  - siege militia size vs fatigue (new <see cref="SiegeSummaryDto.MilitiaMaximumSize"/> /
///    <see cref="SiegeSummaryDto.SiegeDataSource"/> / <see cref="SiegeSummaryDto.SiegeDataStale"/>),
///  - army upgrade READY/LOCKED aggregation from the SAME engine sources
///    (<see cref="ArmyCompleteState.CanUpgradeAnyNow"/> / <see cref="ArmyCompleteState.UpgradeFailureFlags"/> /
///    per-unit <see cref="UnitCompleteState.UpgradeFailureFlags"/> / <see cref="UnitCompleteState.UpgradeBlockedReason"/>),
///  - foreign-army attack-preview preflight facts,
///  - affinity target legality lists,
///  - unavailable native number / raw localization key → <c>Unknown</c> fallback.
///
/// All helpers are pure functions of the already-extracted DTO (deterministic, no I/O, viewer-safe:
/// foreign private data is never read here beyond what the Bridge already desensitized).
/// </summary>
internal static class V065RenderFacts
{
    // The bridge verifies the native raw FixedPoint before converting to Single.
    // Large finite balances and near-boundary values must remain distinguishable.
    public static bool IsEngineSentinel(float value) => !float.IsFinite(value);
    public static bool IsEngineSentinel(int value) => value is int.MaxValue or int.MinValue;

    public static string FormatEngineNumber(float value, string format = "F0", string unknown = "Unknown") =>
        IsEngineSentinel(value) ? unknown : value.ToString(format, CultureInfo.InvariantCulture);

    /// <summary>Sentinel-aware int number.</summary>
    public static string FormatEngineNumber(int value, string unknown = "Unknown") =>
        IsEngineSentinel(value) ? unknown : value.ToString(CultureInfo.InvariantCulture);

    // Nullable 0.6.17 readings already passed the FixedPoint.Raw check in the Bridge.
    public static bool IsEngineSentinel(float? value) => value is not float n || !float.IsFinite(n);
    public static string FormatEngineNumber(float? value, string format = "F0", string unknown = "Unknown") =>
        value is float n && float.IsFinite(n) ? n.ToString(format, CultureInfo.InvariantCulture) : unknown;

    private static readonly Regex RawLocalizationKeyRegex =
        new(@"(?<![0-9A-Za-z_])%[A-Za-z][A-Za-z0-9_]{2,}", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Replacing numeric substrings here would corrupt valid IDs and exact readings.
    // Only unresolved localization tokens are a text-level concern.
    public static string SanitizeRenderedText(string? text, out int replacementCount)
    {
        if (string.IsNullOrEmpty(text))
        {
            replacementCount = 0;
            return text ?? string.Empty;
        }
        int replaced = 0;
        string sanitized = RawLocalizationKeyRegex.Replace(text, _ =>
        {
            replaced++;
            return "Unknown";
        });
        replacementCount = replaced;
        return sanitized;
    }

    /// <summary>
    /// Renders the fallback warning appended once when <see cref="SanitizeRenderedText"/> replaced anything
    /// (task contract: unresolved raw keys show <c>Unknown</c> + explicit warning).
    /// </summary>
    public static string SanitizeWithWarning(string? text)
    {
        string sanitized = SanitizeRenderedText(text, out int replaced);
        if (replaced <= 0)
            return sanitized;
        return sanitized.TrimEnd() +
               $"\n- *⚠ Renderer fallback: {replaced} unresolved localization key(s) displayed as `Unknown`.*";
    }

    /// <summary>
    /// Viewer-safe display name: prefers the localized/engine title, then the definition name, and never
    /// echoes a raw <c>%LocalizationKey</c> (falls back to <c>Unknown</c> + raw key note).
    /// </summary>
    public static string FormatDisplayName(string? rawLocalized, string? definitionName, string fallback = "Unknown")
    {
        string raw = rawLocalized?.Trim() ?? string.Empty;
        string def = definitionName?.Trim() ?? string.Empty;
        if (raw.Length > 0 && !raw.StartsWith("%", StringComparison.Ordinal))
        {
            string resolved = OfficialEnglishLocalization.ToPureEnglishName(raw, def.Length > 0 ? def : null);
            if (!string.IsNullOrWhiteSpace(resolved))
                return resolved;
        }
        if (def.Length > 0)
        {
            string? title = OfficialEnglishLocalization.ResolveOfficialTitle(def);
            if (!string.IsNullOrWhiteSpace(title))
                return title;
            string label = OfficialEnglishLocalization.FormatDefinitionLabel(null, def);
            if (!string.IsNullOrWhiteSpace(label))
                return label;
        }
        // v0.6.7 (C-L1): never echo the raw `%Key` token itself — the prompt/panel last-line
        // SanitizeWithWarning pass would replace that token a SECOND time, producing
        // "Unknown (raw l10n key `Unknown`)". The key is withheld and stays `Unknown`.
        if (raw.StartsWith("%", StringComparison.Ordinal))
            return "Unknown (raw l10n key withheld)";
        return string.IsNullOrWhiteSpace(raw) ? fallback : raw;
    }

    // =============================================================================================
    // Truncation / asymmetric caps: one "N more, total M" vocabulary
    // =============================================================================================

    /// <summary>Renders a <c>+N more ... (total=M)</c> suffix; empty when nothing was omitted.</summary>
    public static string FormatOmittedSuffix(int omitted, int total, string noun, string? retrievalHint = null)
    {
        if (omitted <= 0)
            return string.Empty;
        string totalTag = total >= 0 && total > omitted ? $", total={total}" : string.Empty;
        string hint = string.IsNullOrWhiteSpace(retrievalHint) ? string.Empty : $" — {retrievalHint}";
        return $"(+{omitted} more {noun}{totalTag}{hint})";
    }

    /// <summary>True list total when the extractor supplied it; otherwise the rendered list count (legacy safe).</summary>
    public static int ResolveTotalCount(int reportedTotal, int listCount) =>
        reportedTotal >= 0 ? reportedTotal : listCount;

    // =============================================================================================
    // Siege: militia size vs fatigue, fortification name, data provenance (prompt/panel/map shared)
    // =============================================================================================

    /// <summary>
    /// IL-verified (<c>SiegeUnitHelper.GetSiegeEngineFailureFlags</c>): <c>SiegeEngineNotAvailableAnymore</c>
    /// means built-on-site siege engines are obsoleted by modern Artillery units (<c>BestSiegeUnitDefinition == null</c>,
    /// <c>MaxSiegeWorks == 0</c>), so waiting builds 0 siege engines and only advances Defender/Militia Fatigue.
    /// </summary>
    public static bool HasSiegeEngineObsoletedFlag(SiegeSummaryDto? siege) =>
        siege != null &&
        !string.IsNullOrWhiteSpace(siege.SiegeEngineFailureFlags) &&
        siege.SiegeEngineFailureFlags.Contains("SiegeEngineNotAvailableAnymore", StringComparison.OrdinalIgnoreCase);

    /// <summary>Canonical label when SiegeWorks stock and max are both 0 (never misleading "net +6/t, max 0").</summary>
    public static string FormatZeroSiegeWorksTag(SiegeSummaryDto siege, bool participant) =>
        participant && HasSiegeEngineObsoletedFlag(siege)
            ? "Works=0/0 (no on-site siege engine buildable — obsoleted by Artillery; waiting only builds Defender Fatigue)"
            : "Works=0/0 (no siege engine cost target)";

    /// <summary>
    /// v0.6.7 (C-M4): canonical siege-engines count tag (<c>BuiltSiegeEngines=0</c> is a real, meaningful value:
    /// a brand-new siege may legitimately have zero built engines; distinct from army Artillery units). Rendered
    /// whenever the v0.6.5+ engine siege surface is present (legacy snapshots keep the historical "hidden unless &gt; 0"
    /// behavior so an old DTO default 0 is never turned into a fabricated reading). A negative engine value stays Unknown.
    /// </summary>
    public static string FormatSiegeEnginesTag(SiegeSummaryDto? siege)
    {
        if (siege == null) return string.Empty;
        if (!HasV065SiegeFields(siege))
            return siege.SiegeEnginesCount > 0 ? $"BuiltSiegeEngines=`{siege.SiegeEnginesCount}`" : string.Empty;
        return siege.SiegeEnginesCount >= 0 ? $"BuiltSiegeEngines=`{siege.SiegeEnginesCount}`" : "BuiltSiegeEngines=`Unknown`";
    }

    /// <summary>
    /// Legacy snapshots (empty <see cref="SiegeSummaryDto.SiegeDataSource"/>) stored the militia SIZE in
    /// <see cref="SiegeSummaryDto.MilitiaFatigueMax"/>; v0.6.5 snapshots carry the canonical
    /// <see cref="SiegeSummaryDto.MilitiaMaximumSize"/> and keep MilitiaFatigueMax as the fatigue cap.
    /// </summary>
    private static bool HasV065SiegeFields(SiegeSummaryDto siege) =>
        !string.IsNullOrWhiteSpace(siege.SiegeDataSource) || siege.MilitiaMaximumSize >= 0;

    /// <summary>Canonical militia (current count, maximum size); maximum is -1 when unknown.</summary>
    public static (int Count, float Max) ResolveSiegeMilitia(SiegeSummaryDto siege)
    {
        int count = siege.CurrentMilitiaCount is int cur && cur >= 0
            ? cur
            : (siege.MilitiaUnitsCount is int units && units >= 0 ? units : -1);
        float max;
        if (siege.MilitiaMaximumSize >= 0)
            max = siege.MilitiaMaximumSize.Value;
        else if (!HasV065SiegeFields(siege) && siege.MilitiaFatigueMax >= 0f && !IsEngineSentinel(siege.MilitiaFatigueMax))
            max = (int)Math.Round(siege.MilitiaFatigueMax.Value); // legacy snapshots: MilitiaFatigueMax carried the SIZE
        else
            max = -1;
        return (count, max);
    }

    /// <summary>Canonical militia tag: <c>Militia=count/max</c> (or count-only when the size is unknown).</summary>
    public static string FormatSiegeMilitiaTag(SiegeSummaryDto siege)
    {
        var (count, max) = ResolveSiegeMilitia(siege);
        if (count < 0)
            return string.Empty;
        string type=(siege.ViewerRole is "Besieger" or "Defender") &&
            !string.IsNullOrWhiteSpace(siege.MilitiaDefinitionName)
            ? " · "+OfficialEnglishLocalization.FormatDefinitionLabel(siege.MilitiaLocalizedName,siege.MilitiaDefinitionName):"";
        return (max>=0?$"Militia=`{count}/{max}`":$"Militia=`{count}`")+type;
    }

    /// <summary>
    /// Canonical defender/militia FATIGUE tag (participants only): stock (+cap when the v0.6.5 fatigue cap is known)
    /// plus IL-exact <c>Drain</c>/<c>Recovery</c>/<c>0/t</c> per turn (<c>09c_battle_siege.il.txt:863-878</c>:
    /// <c>stock - net</c>) and <c>Math.Ceiling(stock / net)</c> turns until militia loss when <c>net &gt; 0</c>.
    /// Empty on legacy snapshots that only carried the militia size in MilitiaFatigueMax.
    /// </summary>
    public static string FormatSiegeFatigueTag(SiegeSummaryDto siege)
    {
        if (siege.MilitiaFatigueStock < 0f || IsEngineSentinel(siege.MilitiaFatigueStock))
            return string.Empty;
        float stockVal = siege.MilitiaFatigueStock!.Value;
        string stock = FormatEngineNumber(stockVal, "0.#");
        bool hasCap = HasV065SiegeFields(siege) && siege.MilitiaFatigueMax >= 0f && !IsEngineSentinel(siege.MilitiaFatigueMax);
        string capTag = hasCap
            ? $"/{FormatEngineNumber(siege.MilitiaFatigueMax, "0.#")}"
            : string.Empty;
        string netTag = string.Empty;
        if (!IsEngineSentinel(siege.MilitiaFatigueNet))
        {
            float netVal = siege.MilitiaFatigueNet!.Value;
            if (netVal > 0f)
            {
                int? turnsToLoss = SiegeSummaryDto.ComputeTurnsUntilMilitiaLoss(stockVal, netVal);
                string turnsGloss = turnsToLoss is int turns
                    ? $", ~{turns.ToString(CultureInfo.InvariantCulture)}t to militia loss"
                    : string.Empty;
                netTag = $" (Drain=`{FormatEngineNumber(netVal, "0.#")}/t`, subtracted from stock{turnsGloss})";
            }
            else if (netVal < 0f)
            {
                netTag = $" (Recovery=`{FormatEngineNumber(-netVal, "0.#")}/t`, added to stock)";
            }
            else
            {
                netTag = " (0/t)";
            }
        }
        return $"DefenderFatigue=`{stock}{capTag}`{netTag}";
    }

    /// <summary>
    /// Canonical localized fortification-improvement tag (<c>FortificationImprovement=`Stone Walls`</c>):
    /// uses the engine localized name, then the resolved definition title, and never echoes a raw definition
    /// name (map_hex previously printed <c>Infrastructure_Military_Family01_02</c>).
    /// </summary>
    public static string FormatSiegeFortificationNameTag(SiegeSummaryDto siege)
    {
        string name = FormatDisplayName(
            siege.FortificationLocalizedName,
            siege.FortificationImprovementDefinitionName,
            fallback: string.Empty);
        if (string.IsNullOrWhiteSpace(name) || name == "Unknown")
            return string.Empty;
        return $"FortificationImprovement=`{name}`";
    }

    /// <summary>
    /// Canonical provenance tag: prints the Bridge source with a STALE marker ONLY when <see cref="SiegeSummaryDto.SiegeDataStale"/>
    /// is true (L1 fallback / ZeroRender staleness). Fresh <c>SiegeData=Merged</c> internal provenance is suppressed to avoid noise.
    /// </summary>
    public static string FormatSiegeProvenanceTag(SiegeSummaryDto siege)
    {
        if (siege == null || !siege.SiegeDataStale)
            return string.Empty;
        string src = siege.SiegeDataSource?.Trim() ?? string.Empty;
        if (src.Length == 0)
            return string.Empty;
        return $"SiegeData=`{src}:STALE`";
    }

    // =============================================================================================
    // Army upgrade: READY / LOCKED aggregation from the same engine sources for prompt + panel
    // =============================================================================================

    /// <summary>Aggregated own-army upgrade facts (fail-closed; -1/-empty = unknown).</summary>
    public sealed class ArmyUpgradeFacts
    {
        public bool CanUpgradeAnyNow { get; init; }
        public int CandidateUnits { get; init; } = -1;
        public int ReadyUnits { get; init; } = -1;
        public float SummedUnitCost { get; init; } = -1f;
        public string BlockFlags { get; init; } = string.Empty;
        public string UnitBlockers { get; init; } = string.Empty;

        public bool HasEngineDiagnostics { get; init; }
        public bool IsReady => HasEngineDiagnostics && CanUpgradeAnyNow;
        public bool HasDecision => CandidateUnits > 0 || HasEngineDiagnostics;
    }

    /// <summary>
    /// Single aggregation used by BOTH the [L2.9] prompt line and the military panel:
    /// engine army-level counts/flags first, then per-unit <c>UpgradeFailureFlags</c> /
    /// <c>UpgradeBlockedReason</c> joined (distinct) and per-unit Money cost summed. Never fabricates
    /// <c>NoUpgradeAvailable</c> — an unknown reason simply renders "no per-unit blocker readable".
    /// </summary>
    public static ArmyUpgradeFacts EvaluateArmyUpgrade(ArmyCompleteState? army)
    {
        if (army == null)
            return new ArmyUpgradeFacts();

        var candidates = (army.Units ?? new List<UnitCompleteState>())
            .Where(u => u != null && (u.HasUpgrade == true || u.CanUpgradeNow == true || !string.IsNullOrWhiteSpace(u.UpgradeDefinitionName)))
            .ToList();
        int readyUnits = candidates.Count(u => u.CanUpgradeNow == true);
        float summedCost = -1f;
        if (candidates.Count > 0 && candidates.All(u => u.UpgradeCost >= 0f && !IsEngineSentinel(u.UpgradeCost)))
            summedCost = candidates.Sum(u => u.UpgradeCost!.Value);

        var blockers = new List<string>(3);
        int meaningfulCandidates = 0;
        foreach (var unit in candidates)
        {
            string raw = !string.IsNullOrWhiteSpace(unit.UpgradeBlockedReason)
                ? unit.UpgradeBlockedReason
                : unit.UpgradeFailureFlags ?? string.Empty;
            string shortReason = ShortFlag(raw, 48);
            bool realBlocker = shortReason.Length > 0 && !shortReason.Equals("NoUpgradeAvailable", StringComparison.OrdinalIgnoreCase);
            if (unit.CanUpgradeNow == true || realBlocker)
                meaningfulCandidates++;
            if (!realBlocker)
                continue;
            if (!blockers.Contains(shortReason, StringComparer.OrdinalIgnoreCase))
                blockers.Add(shortReason);
        }

        bool engineCounters = army.UpgradeCandidateUnitCount >= 0 || army.UpgradeReadyUnitCount >= 0
                              || army.CanUpgradeAnyNow == true || HasEngineFlags(army.UpgradeFailureFlags)
                              || army.UpgradeTotalCost >= 0f || army.HasUpgradeRightHere == true;
        int candidateCount = army.UpgradeCandidateUnitCount >= 0
            ? army.UpgradeCandidateUnitCount.Value
            : (meaningfulCandidates > 0 ? meaningfulCandidates : -1);
        int readyCount = army.UpgradeReadyUnitCount >= 0
            ? army.UpgradeReadyUnitCount.Value
            : (meaningfulCandidates > 0 ? readyUnits : -1);

        return new ArmyUpgradeFacts
        {
            CanUpgradeAnyNow = army.CanUpgradeAnyNow == true,
            CandidateUnits = candidateCount,
            ReadyUnits = readyCount,
            SummedUnitCost = army.UpgradeTotalCost >= 0f && !IsEngineSentinel(army.UpgradeTotalCost)
                ? army.UpgradeTotalCost.Value
                : summedCost,
            BlockFlags = HasEngineFlags(army.UpgradeFailureFlags) && !IsNoUpgradeAvailableFlag(army.UpgradeFailureFlags)
                ? ShortFlag(army.UpgradeFailureFlags, 72)
                : string.Empty,
            UnitBlockers = string.Join("|", blockers),
            HasEngineDiagnostics = engineCounters
        };
    }

    /// <summary>True when the army data proves at least one unit is upgradeable at the current position.</summary>
    public static bool IsArmyUpgradeReady(ArmyCompleteState? army) =>
        army != null && (army.CanUpgradeAnyNow == true || EvaluateArmyUpgrade(army).IsReady);

    /// <summary>True when engine upgrade failure flags are present (non-empty / not "None").</summary>
    public static bool HasEngineFlags(string? flags) =>
        !string.IsNullOrWhiteSpace(flags) && !flags.Trim().Equals("None", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the only engine upgrade flag is the "no upgrade path" pseudo-flag (not a blocker).</summary>
    public static bool IsNoUpgradeAvailableFlag(string? flags) =>
        !string.IsNullOrWhiteSpace(flags) &&
        flags.Trim().Equals("NoUpgradeAvailable", StringComparison.OrdinalIgnoreCase);

    /// <summary>Compact first-N flag tokens, preserving the engine spelling.</summary>
    public static string ShortFlag(string? flags, int maxChars)
    {
        string raw = flags?.Trim() ?? string.Empty;
        if (raw.Length == 0)
            return string.Empty;
        string[] parts = raw.Split(new[] { '|', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length > 3)
            raw = string.Join("|", parts.Take(3)) + $"…(+{parts.Length - 3})";
        return raw.Length <= maxChars ? raw : raw[..(maxChars - 1)] + "…";
    }

    // =============================================================================================
    // Foreign-army attack-preview preflight facts (P0-4 / SRC-006) - annotation only, never a gate proof
    // =============================================================================================

    /// <summary>True when the Bridge v0.6.5 attack-preflight facts for this foreign army were extracted.</summary>
    public static bool HasAttackPreflightFacts(ArmyCompleteState? foreignArmy)
    {
        if (foreignArmy == null)
            return false;
        return foreignArmy.MinDistanceToOwnArmy >= 0 ||
               !string.IsNullOrWhiteSpace(foreignArmy.Domain) ||
               foreignArmy.IsAtWarWithViewer.HasValue ||
               foreignArmy.IsAdjacentToViewerArmy.HasValue || foreignArmy.CanBeAttackedByViewer.HasValue ||
               foreignArmy.CanBeAttackPreviewTarget.HasValue ||
               !string.IsNullOrWhiteSpace(foreignArmy.AttackPreviewUnavailableReason);
    }

    /// <summary>
    /// Distinguish the seat's visible geometry and empire permission from a pair-specific preview.
    /// </summary>
    public static string FormatAttackPreflightTag(ArmyCompleteState? foreignArmy)
    {
        if (!HasAttackPreflightFacts(foreignArmy))
            return string.Empty;
        var details = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(foreignArmy!.Domain))
            details.Add(foreignArmy.Domain.Trim());
        if (foreignArmy.CanBeAttackedByViewer is bool attackable) details.Add($"EngineAttackable={attackable}");
        if (foreignArmy.IsAtWarWithViewer == true)
            details.Add("AtWar");
        if (foreignArmy.IsAdjacentToViewerArmy is bool adjacent)
            details.Add($"AdjacentOwnArmy={adjacent}");
        if (foreignArmy.MinDistanceToOwnArmy >= 0)
            details.Add($"nearestOwnHexDistance={foreignArmy.MinDistanceToOwnArmy}");
        string detailTag = details.Count > 0 ? $"({string.Join(",", details)})" : string.Empty;
        if (foreignArmy.CanBeAttackPreviewTarget == true)
            return $"Atk=CANDIDATE{detailTag}";
        string reason = foreignArmy.AttackPreviewUnavailableReason?.Trim() ?? string.Empty;
        return reason.Length > 0 && foreignArmy.CanBeAttackPreviewTarget == false ?
            $"Atk=BLOCKED({reason}{detailTag})" : $"Atk=UNKNOWN{detailTag} DirectOrder=unknown";
    }

    // =============================================================================================
    // Affinity target legality lists (use_affinity target echo parity: prompt + cultures panel)
    // =============================================================================================

    /// <summary>
    /// Viewer-safe "available target" list for the current affinity ability, resolved from the
    /// <see cref="EraAndCultureState.AffinityStatus"/> engine facts the Bridge already extracts:
    ///  - Farmer/Militarist/Builder/Scientist: own-City eligibility rows (<c>CityEligibility</c>) resolved to
    ///    city names with Ready/blocker state,
    ///  - Aesthete: own claimed territories (engine rule: Cultural Blitz targets OWN claimed territory),
    ///  - Expansionist: own unlocked land armies (annex is army-targeted),
    ///  - Merchant: deposit coordinates come from `develop_deposit`/[L2.4] (handled there) + cooldown/budget.
    /// Always includes cooldown/budget facts and the engine FailureFlags when exposed.
    /// </summary>
    public static string FormatAffinityTargetAvailability(EmpireCompleteHumanView? view) =>
        FormatAffinityTargetAvailabilityCore(view, int.MaxValue, 6, 5);

    public static string FormatAffinityTargetAvailabilityForPolicy(EmpireCompleteHumanView? view, PromptBudgetPolicy? policy) =>
        policy?.IsHighCapacity == true
            ? FormatAffinityTargetAvailabilityCore(view, int.MaxValue, int.MaxValue, int.MaxValue)
            : FormatAffinityTargetAvailabilityCore(view, int.MaxValue, 6, 5);

    private static string FormatAffinityTargetAvailabilityCore(
        EmpireCompleteHumanView? view,
        int targetLimit,
        int legacyTerritoryLimit,
        int legacyArmyLimit)
    {
        var ec = view?.EraAndCulture;
        if (view == null || ec == null)
            return string.Empty;
        if (ec.AffinityTargets != null)
            return AffinityChoicePanel.Render(view, targetLimit);
        string orientation = ec.AffinityOrientation?.Trim() ?? string.Empty;
        if (orientation.Length == 0 || (!LiveSocietyReadout.Current(view) && ec.CurrentEraIndex < 1))
            return string.Empty;
        var status = ec.AffinityStatus;
        if (status == null || status.Count == 0)
            return string.Empty;

        var parts = new List<string>(3);
        var targets = new List<string>(3);

        void AddStatus(string key, string label)
        {
            if (status.TryGetValue(key, out string? val) && !string.IsNullOrWhiteSpace(val) &&
                !val.Equals("None", StringComparison.OrdinalIgnoreCase))
                parts.Add($"{label}=`{val.Trim()}`");
        }

        AddStatus("CooldownTurns", "CooldownTurns");
        AddStatus("InfluenceCost", "InfluenceCost");
        AddStatus("MoneyCost", "MoneyCost");
        AddStatus("PopCost", "PopCost");

        bool cityTargeted = orientation.Equals("Farmer", StringComparison.OrdinalIgnoreCase) ||
                            orientation.Equals("Agrarian", StringComparison.OrdinalIgnoreCase) ||
                            orientation.Equals("Militarist", StringComparison.OrdinalIgnoreCase) ||
                            orientation.Equals("Warmonger", StringComparison.OrdinalIgnoreCase) ||
                            orientation.Equals("Builder", StringComparison.OrdinalIgnoreCase) ||
                            orientation.Equals("Scientist", StringComparison.OrdinalIgnoreCase);
        if (cityTargeted && status.TryGetValue("CityEligibility", out string? eligibility) &&
            !string.IsNullOrWhiteSpace(eligibility))
        {
            foreach (string token in eligibility.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int colon = token.IndexOf(':');
                if (colon <= 0)
                    continue;
                string guidRaw = token[..colon].Trim();
                string state = token[(colon + 1)..].Trim();
                if (!ulong.TryParse(guidRaw, out ulong cityGuid))
                    continue;
                var city = view.Settlements?.FirstOrDefault(s => s != null && s.SettlementGuid == cityGuid);
                string cityName = city != null
                    ? MapIdentity.Name(city.Name, $"City_{cityGuid}")
                    : $"cityId={cityGuid}";
                bool ready = state.Equals("Ready", StringComparison.OrdinalIgnoreCase) ||
                             state.EndsWith(":Ready", StringComparison.OrdinalIgnoreCase);
                string formattedState = state.Contains("NotEnoughWonderCulturalStock", StringComparison.OrdinalIgnoreCase)
                    ? HumanizeAffinityFailureFlags(state, view, compact: true)
                    : ShortFlag(state, 44);
                targets.Add(ready ? $"{cityName}(cityId={cityGuid}):READY" : $"{cityName}(cityId={cityGuid}):{formattedState}");
            }
        }
        else if (orientation.Equals("Aesthete", StringComparison.OrdinalIgnoreCase) ||
                 orientation.Equals("Cultural", StringComparison.OrdinalIgnoreCase))
        {
            var allOwnTerrs = (view.Map?.ExploredTerritories ?? new List<TerritoryCompleteState>())
                .Where(t => t != null && t.OwnerEmpireIndex == view.Meta.EmpireIndex)
                .OrderBy(t => t.TerritoryIndex)
                .ToList();
            bool unboundedTerrs = legacyTerritoryLimit == int.MaxValue;
            int terrCap = legacyTerritoryLimit < 0 ? 0 : legacyTerritoryLimit;
            IEnumerable<TerritoryCompleteState> shownTerrs = unboundedTerrs ? allOwnTerrs : allOwnTerrs.Take(terrCap);
            foreach (var t in shownTerrs)
                targets.Add($"Terr#{t.TerritoryIndex}(territoryId={t.TerritoryIndex}, OWN)");
            if (!unboundedTerrs && allOwnTerrs.Count > terrCap)
                targets.Add($"+{allOwnTerrs.Count - terrCap} more; use view_panel(tab=\"empire\") or map_atlas");
            if (targets.Count == 0)
                parts.Add("Targets=NONE(no own claimed territory)");
        }
        else if (orientation.Equals("Expansionist", StringComparison.OrdinalIgnoreCase))
        {
            var allAnnexArmies = (view.Military?.OwnArmies ?? new List<ArmyCompleteState>())
                .Where(a => a != null && a.IsLocked == false && a.CombatStrength > 0.1f && !a.IsOnWater)
                .ToList();
            bool unboundedArmies = legacyArmyLimit == int.MaxValue;
            int armyCap = legacyArmyLimit < 0 ? 0 : legacyArmyLimit;
            IEnumerable<ArmyCompleteState> shownArmies = unboundedArmies ? allAnnexArmies : allAnnexArmies.Take(armyCap);
            foreach (var a in shownArmies)
                targets.Add($"armyId={a.ArmyGuid}@({a.Column},{a.Row})");
            if (!unboundedArmies && allAnnexArmies.Count > armyCap)
                targets.Add($"+{allAnnexArmies.Count - armyCap} more; use view_panel(tab=\"military\")");
            if (targets.Count == 0)
                parts.Add("Targets=NONE(no unlocked land army)");
            AddStatus("IsStealingTerritory", "IsStealingTerritory");
        }
        else if (orientation.Equals("Merchant", StringComparison.OrdinalIgnoreCase))
        {
            if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,16))return InvestmentPanel.Summary(view);
            AddStatus("OwnDepositMoneyGain", "OwnDepositMoneyGain");
            AddStatus("TradeRoutes", "TradeRoutes");
            targets.Add("deposit target: use `develop_deposit(op=\"invest\",x,y)` (candidates in [L2.4]/`map_pins`)");
        }
        else if (orientation.Equals("Diplomat", StringComparison.OrdinalIgnoreCase))
        {
            targets.Add("leverage target: use `consulate_action` (embassy agreements) — no direct territory target");
        }

        if (status.TryGetValue("FailureFlags", out string? rawEmpFlags) &&
            !string.IsNullOrWhiteSpace(rawEmpFlags) &&
            !rawEmpFlags.Equals("None", StringComparison.OrdinalIgnoreCase))
        {
            parts.Add($"EngineFlags=`{HumanizeAffinityFailureFlags(rawEmpFlags.Trim(), view, compact: true)}`");
        }
        string targetText = targets.Count > 0 ? $"Targets=[{string.Join("; ", targets)}]" : "Targets=NotExposed";
        string stateText = parts.Count > 0 ? $" ({string.Join(", ", parts)})" : string.Empty;
        return $"{targetText}{stateText}";
    }

    /// <summary>
    /// Patrol #141 (FB#3): Humanizes Amplitude's <c>AffinityActionFailureFlags.NotEnoughWonderCulturalStock</c>
    /// (IL-verified in <c>AffinityActionHelper.GetStealPopulationFailureFlags</c> as
    /// <c>!DepartmentOfCulture.CanAffordWithInfluence(cost)</c> — Amplitude's internal enum name for insufficient
    /// Influence stock, NOT a Cultural Wonder prerequisite). Preserves the raw token for auditability.
    /// </summary>
    public static string HumanizeAffinityFailureFlags(
        string? rawFlags,
        EmpireCompleteHumanView? view = null,
        bool compact = false)
    {
        string raw = rawFlags?.Trim() ?? string.Empty;
        if (raw.Length == 0 || !raw.Contains("NotEnoughWonderCulturalStock", StringComparison.OrdinalIgnoreCase))
            return raw;

        string? costStr = null;
        if (view?.EraAndCulture?.AffinityStatus != null &&
            view.EraAndCulture.AffinityStatus.TryGetValue("InfluenceCost", out string? ic) &&
            !string.IsNullOrWhiteSpace(ic))
        {
            costStr = ic.Trim();
        }

        string replacement;
        if (view?.Economy != null && !string.IsNullOrEmpty(costStr))
        {
            string stockStr = view.Economy.InfluenceStock?.ToString("0.#", CultureInfo.InvariantCulture)??"unknown";
            replacement = compact
                ? $"InsufficientInfluence({stockStr}/{costStr} Inf; raw=NotEnoughWonderCulturalStock)"
                : $"InsufficientInfluence(needs {costStr} Inf vs your stock {stockStr} Inf; raw=NotEnoughWonderCulturalStock — Amplitude's internal enum name for Influence, NOT a Cultural Wonder requirement)";
        }
        else if (view?.Economy != null)
        {
            string stockStr = view.Economy.InfluenceStock?.ToString("0.#", CultureInfo.InvariantCulture)??"unknown";
            replacement = compact
                ? $"InsufficientInfluence(stock={stockStr} Inf; raw=NotEnoughWonderCulturalStock)"
                : $"InsufficientInfluence(stock={stockStr} Inf; raw=NotEnoughWonderCulturalStock — Amplitude's internal enum name for Influence, NOT a Cultural Wonder requirement)";
        }
        else
        {
            replacement = compact
                ? "InsufficientInfluence(raw=NotEnoughWonderCulturalStock)"
                : "InsufficientInfluence(raw=NotEnoughWonderCulturalStock — Amplitude's internal enum name for Influence, NOT a Cultural Wonder requirement)";
        }

        return raw.Replace("NotEnoughWonderCulturalStock", replacement, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Patrol #141 (FB#3): Applies <see cref="HumanizeAffinityFailureFlags"/> per city entry inside
    /// <c>AffinityStatus["CityEligibility"]</c> (e.g. <c>824:NotEnoughWonderCulturalStock</c>).
    /// </summary>
    public static string HumanizeAffinityCityEligibility(
        string? eligibility,
        EmpireCompleteHumanView? view = null,
        bool compact = true)
    {
        if (string.IsNullOrWhiteSpace(eligibility))
            return eligibility ?? string.Empty;
        if (!eligibility.Contains("NotEnoughWonderCulturalStock", StringComparison.OrdinalIgnoreCase))
            return eligibility;
        var tokens = eligibility.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var mapped = new List<string>(tokens.Length);
        foreach (string tok in tokens)
        {
            int colon = tok.IndexOf(':');
            if (colon <= 0)
            {
                mapped.Add(HumanizeAffinityFailureFlags(tok, view, compact));
                continue;
            }
            string cid = tok[..colon].Trim();
            string st = tok[(colon + 1)..].Trim();
            mapped.Add($"{cid}:{HumanizeAffinityFailureFlags(st, view, compact)}");
        }
        return string.Join("; ", mapped);
    }
}
