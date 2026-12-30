using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// Shared Unity rich-text / icon-token cleaner for native preview panels and 1-line inline
/// summaries of live <see cref="LateWarTelemetryDto"/> / <see cref="LateSocietyEconomyTelemetryDto"/>.
/// Preserves native 0/false/negative distinct from null ("unknown"); silent when absent or wrong seat.
/// </summary>
public static class LateTelemetryInlineSummaries
{
    private static readonly Regex BreakTagRegex = new(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex UnityRichTextTagRegex = new(
        @"</?(?:c|color|b|i|u|s|size|sprite|indent|align|alpha|line-height|pos|space|voffset|mspace|mark|sub|sup|style|font|material|noparse)(?:=[^>\r\n]*)?\s*/?>|<#[0-9A-Fa-f]{3,8}>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SpriteTagRegex = new(
        @"<sprite(?:=[^>\r\n]*|\s+[^>\r\n]*)?\s*/?>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex HorizontalSpacesRegex = new(
        @"[ \t]{2,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex BracketTokenRegex = new(@"\[([A-Za-z][A-Za-z0-9_]*)\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex EraTokenPrefixRegex = new(@"^Era\d+_", RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex SymbolPascalBoundaryRegex = new(@"(?<=[a-z])(?=[A-Z])|(?<=[A-Za-z])(?=\d)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex DuplicateIconLabelRegex = new(
        @"\b(Food|Industry|Money|Science|Influence|Faith|Stability|Combat Strength|War Support|Population|Fame|Turn|Leverage|Resource|Pollution|Fortification|Health|Movement|Stealth Detection|Stealth|Anti-Air)\s+\1(s)?\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, string> BracketTokenMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Bulletpoint"] = string.Empty, ["Bullet"] = string.Empty,
        ["FoodColored"] = "Food", ["Food"] = "Food",
        ["IndustryColored"] = "Industry", ["Industry"] = "Industry",
        ["MoneyColored"] = "Money", ["Money"] = "Money",
        ["ScienceColored"] = "Science", ["Science"] = "Science",
        ["InfluenceColored"] = "Influence", ["Influence"] = "Influence",
        ["CultureColored"] = "Influence", ["Culture"] = "Influence",
        ["FaithColored"] = "Faith", ["Faith"] = "Faith",
        ["PublicOrderColored"] = "Stability", ["PublicOrder"] = "Stability",
        ["StabilityColored"] = "Stability", ["Stability"] = "Stability",
        ["CombatStrength"] = "Combat Strength", ["CombatStrengthColored"] = "Combat Strength", ["Strength"] = "Combat Strength",
        ["Morale"] = "War Support", ["MoraleColored"] = "War Support", ["WarSupport"] = "War Support",
        ["PopulationColored"] = "Population", ["Population"] = "Population",
        ["Fame"] = "Fame", ["FameColored"] = "Fame",
        ["Turn"] = "Turn", ["TurnColored"] = "Turn",
        ["Leverage"] = "Leverage", ["LeverageColored"] = "Leverage",
        ["Pollution"] = "Pollution", ["PollutionColored"] = "Pollution",
        ["Fortification"] = "Fortification", ["FortificationColored"] = "Fortification",
        ["Health"] = "Health", ["HealthColored"] = "Health", ["HitPoints"] = "Health",
        ["Movement"] = "Movement", ["MovementColored"] = "Movement",
        ["Stealth"] = "Stealth", ["StealthColored"] = "Stealth", ["StealthDetection"] = "Stealth Detection",
        ["AntiAir"] = "Anti-Air", ["AntiAirStrength"] = "Anti-Air", ["AntiAirCombatStrength"] = "Anti-Air",
        ["ResourceAll"] = "Resource"
    };

    /// <summary>
    /// Formats Amplitude UI symbol / sprite bracket tokens (e.g. <c>EmpireSymbol_Era3_Mississippi</c>,
    /// <c>EmpireSymbol_Player</c>, <c>Sprite_*</c>, <c>Icon_*</c>) into readable English labels without
    /// touching localization keys or unrelated bracket tags.
    /// </summary>
    public static bool TryFormatSpriteOrSymbolToken(string? token, out string formatted)
    {
        formatted = string.Empty;
        if (string.IsNullOrWhiteSpace(token)) return false;
        string t = token.Trim();

        if (t.Equals("EmpireSymbol", StringComparison.OrdinalIgnoreCase) ||
            t.Equals("EmpireSymbol_Player", StringComparison.OrdinalIgnoreCase) ||
            t.Equals("EmpireSymbol_Self", StringComparison.OrdinalIgnoreCase) ||
            t.Equals("EmpireSymbol_Current", StringComparison.OrdinalIgnoreCase))
        {
            formatted = "your empire";
            return true;
        }

        static string HumanizeSuffix(string raw)
        {
            string body = EraTokenPrefixRegex.Replace(raw.Trim('_'), string.Empty).Replace('_', ' ');
            body = SymbolPascalBoundaryRegex.Replace(body, " ");
            return WhitespaceRegex.Replace(body, " ").Trim();
        }

        foreach (var (prefix, suffixLabel) in new (string Prefix, string Suffix)[]
                 {
                     ("EmpireSymbol_", " emblem"),
                     ("CultureSymbol_", " emblem"),
                     ("FactionSymbol_", " emblem"),
                     ("MinorFactionSymbol_", " emblem"),
                     ("ReligionSymbol_", " symbol"),
                     ("IdeologySymbol_", ""),
                     ("UnitSymbol_", ""),
                     ("DistrictSymbol_", ""),
                     ("ResourceSymbol_", ""),
                     ("Sprite_", ""),
                     ("Icon_", "")
                 })
        {
            if (t.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && t.Length > prefix.Length)
            {
                string human = HumanizeSuffix(t[prefix.Length..]);
                if (human.Length == 0) return false;
                formatted = human + suffixLabel;
                return true;
            }
        }

        if (t.Equals("ReligionSymbol", StringComparison.OrdinalIgnoreCase)) { formatted = "Religion"; return true; }
        if (t.Equals("CultureSymbol", StringComparison.OrdinalIgnoreCase)) { formatted = "Culture emblem"; return true; }
        return false;
    }

    /// <summary>
    /// Replaces raw Amplitude <c>&lt;sprite...&gt;</c> tags and bracketed UI symbol/sprite placeholders
    /// (such as <c>[EmpireSymbol_Era3_Mississippi]</c>) while leaving unrelated tags, <c>%Key</c> tokens,
    /// and structural notification brackets untouched.
    /// </summary>
    public static string SanitizeSpriteAndSymbolTags(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
        bool hasBracket = text.IndexOf('[') >= 0;
        bool hasSprite = text.IndexOf("<sprite", StringComparison.OrdinalIgnoreCase) >= 0;
        if (!hasBracket && !hasSprite) return text;

        bool changed = false;
        string s = text;
        if (hasSprite)
        {
            string stripped = SpriteTagRegex.Replace(s, " ");
            if (!ReferenceEquals(stripped, s) && !string.Equals(stripped, s, StringComparison.Ordinal))
            {
                s = stripped;
                changed = true;
            }
        }
        if (hasBracket)
        {
            s = BracketTokenRegex.Replace(s, match =>
            {
                if (!TryFormatSpriteOrSymbolToken(match.Groups[1].Value, out string mapped))
                    return match.Value;
                changed = true;
                bool lead = match.Index > 0 && (char.IsLetterOrDigit(s[match.Index - 1]) || s[match.Index - 1] == '%');
                int afterIdx = match.Index + match.Length;
                bool trail = afterIdx < s.Length && char.IsLetterOrDigit(s[afterIdx]);
                return (!lead && !trail) ? mapped : (lead ? " " : string.Empty) + mapped + (trail ? " " : string.Empty);
            });
        }
        if (!changed) return text;
        return HorizontalSpacesRegex.Replace(s, " ").Trim();
    }

    /// <summary>
    /// Strips Unity rich-text tags and maps HUMANKIND bracket icon tokens to plain English labels.
    /// Preserves <c>%Key</c> tokens for <see cref="V065RenderFacts"/> redaction.
    /// </summary>
    public static string CleanNativeMarkup(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        string s = UnityRichTextTagRegex.Replace(SpriteTagRegex.Replace(BreakTagRegex.Replace(raw, " "), " "), string.Empty);
        s = BracketTokenRegex.Replace(s, match =>
        {
            string token = match.Groups[1].Value;
            string mapped;
            if (BracketTokenMap.TryGetValue(token, out string? found)) mapped = found;
            else if (TryFormatSpriteOrSymbolToken(token, out string symbol)) mapped = symbol;
            else if (token.Length > 7 && token.EndsWith("Colored", StringComparison.OrdinalIgnoreCase)) mapped = token[..^7];
            else return match.Value;
            if (mapped.Length == 0) return " ";
            bool lead = match.Index > 0 && (char.IsLetterOrDigit(s[match.Index - 1]) || s[match.Index - 1] == '%');
            int afterIdx = match.Index + match.Length;
            bool trail = afterIdx < s.Length && char.IsLetterOrDigit(s[afterIdx]);
            return (!lead && !trail) ? mapped : (lead ? " " : string.Empty) + mapped + (trail ? " " : string.Empty);
        });
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            if (c is '\r' or '\n' or '\t') sb.Append(' ');
            else if (!char.IsControl(c)) sb.Append(c);
        }
        return DuplicateIconLabelRegex.Replace(WhitespaceRegex.Replace(sb.ToString(), " ").Trim(), "$1$2");
    }

    private static bool MatchesViewerSeat(EmpireCompleteHumanView? view, int? telemetryViewer) =>
        !telemetryViewer.HasValue || view?.Meta == null || view.Meta.EmpireIndex < 0 ||
        telemetryViewer.Value == view.Meta.EmpireIndex;

    private static string Num(decimal? value) =>
        value.HasValue ? value.Value.ToString("0.######", CultureInfo.InvariantCulture) : "unknown";

    private static string IntVal(int? value) =>
        value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "unknown";

    public static string FormatMilitaryLateWarSummary(EmpireCompleteHumanView? view)
    {
        var data = view?.LateWarTelemetry;
        if (data == null || !MatchesViewerSeat(view, data.ViewerEmpireIndex))
            return string.Empty;

        string patrols = data.TerritoryAirPatrols != null
            ? data.TerritoryAirPatrols.Count(p => p != null &&
                (p.PatrollingUnitCount > 0 || p.OwnPatrollingUnitGuids is { Count: > 0 } || p.ForeignPatrollingUnitCount > 0))
                .ToString(CultureInfo.InvariantCulture)
            : "unknown";
        string airFields = IntVal(data.OwnAirInfrastructure?.AirFieldsInProgressCount);
        string agentCap = data.OwnAgentCap != null
            ? $"{Num(data.OwnAgentCap.AgentCountingTowardHardCap)}/{Num(data.OwnAgentCap.AgentHardCap)}"
            : "unknown";
        string agentCapNote = view?.Diplomacy?.ExpansionActive == false
            ? " (Diplomacy expansion disabled)"
            : string.Empty;
        string sightings = data.OwnStealthIntelSightings != null
            ? data.OwnStealthIntelSightings.Count(s => s != null).ToString(CultureInfo.InvariantCulture)
            : "unknown";
        string statusEntities = data.OwnArmyStatuses != null
            ? data.OwnArmyStatuses.Count(e => e?.Statuses is { Count: > 0 }).ToString(CultureInfo.InvariantCulture)
            : "unknown";

        return $"- **Late-War Telemetry**: AirPatrols=`{patrols}`, AirFieldsInProgress=`{airFields}`, " +
               $"AgentCap=`{agentCap}`{agentCapNote}, StealthIntelSightings=`{sightings}` records of stealth armies reported to you, ActiveStatusEntities=`{statusEntities}` " +
               "(`view_panel(tab=\"military\", targetId=\"late_war\" | \"patrols\" | \"stealth_intel\")`).";
    }

    public static string FormatSettlementLateAlert(EmpireCompleteHumanView? view, ulong settlementGuid)
    {
        if (view == null || settlementGuid == 0UL)
            return string.Empty;

        var parts = new List<string>(5);
        var war = view.LateWarTelemetry;
        if (war != null && MatchesViewerSeat(view, war.ViewerEmpireIndex))
        {
            var surv = war.OwnSettlementSurveillance?.FirstOrDefault(s => s != null && s.SettlementGuid == settlementGuid);
            if (surv != null)
            {
                if (surv.IsManipulated == true)
                    parts.Add("Manipulated=`true`");
                if (surv.CrisisActive == true)
                {
                    string nextMig = surv.CrisisTurnsBeforeNextMigration.HasValue
                        ? $"{surv.CrisisTurnsBeforeNextMigration.Value.ToString(CultureInfo.InvariantCulture)}t"
                        : "unknown";
                    parts.Add($"CrisisActive=`true` (NextMigration=`{nextMig}`)");
                }
            }
        }

        var soc = view.LateSocietyEconomy;
        if (soc != null && MatchesViewerSeat(view, soc.ViewerEmpireIndex))
        {
            var ct = soc.OwnSettlementCultureAndTrade?.FirstOrDefault(s => s != null && s.SettlementGuid == settlementGuid);
            if (ct != null)
            {
                if (ct.CulturalOsmosisScoreExact is decimal osm && osm != 0m)
                    parts.Add($"CulturalOsmosisScore=`{Num(osm)}`");
                bool hasLand = (ct.LandTradeRoadsCount is int lr && lr != 0) ||
                               (!ct.LandTradeRoadsCount.HasValue && ct.LandTradeRoadsCountExact is decimal lre && lre != 0m);
                bool hasNaval = (ct.NavalTradeRoadsCount is int nr && nr != 0) ||
                                (!ct.NavalTradeRoadsCount.HasValue && ct.NavalTradeRoadsCountExact is decimal nre && nre != 0m);
                if (hasLand || hasNaval)
                {
                    string landStr = ct.LandTradeRoadsCount.HasValue ? IntVal(ct.LandTradeRoadsCount) : Num(ct.LandTradeRoadsCountExact);
                    string navalStr = ct.NavalTradeRoadsCount.HasValue ? IntVal(ct.NavalTradeRoadsCount) : Num(ct.NavalTradeRoadsCountExact);
                    parts.Add($"TradeRoads(Land=`{landStr}`, Naval=`{navalStr}`)");
                }
            }
        }

        return parts.Count == 0 ? string.Empty : $"- **Late-Game City Alert**: {string.Join(" | ", parts)}.";
    }

    public static string FormatDiplomacyLateSummary(EmpireCompleteHumanView? view, int otherEmpireIndex)
    {
        if (view == null || otherEmpireIndex < 0)
            return string.Empty;

        var war = view.LateWarTelemetry;
        var exh = war != null && MatchesViewerSeat(view, war.ViewerEmpireIndex)
            ? war.DiplomaticExhaustionAndLogs?.FirstOrDefault(r => r != null && r.OtherEmpireIndex == otherEmpireIndex)
            : null;
        var soc = view.LateSocietyEconomy;
        var prox = soc != null && MatchesViewerSeat(view, soc.ViewerEmpireIndex)
            ? soc.CulturalProximity?.FirstOrDefault(p => p != null && p.OtherEmpireIndex == otherEmpireIndex)
            : null;
        if (exh == null && prox == null)
            return string.Empty;

        var parts = new List<string>(8);
        if (exh != null)
        {
            int? curTurn = view.Meta?.Turn;
            if (exh.TimeoutEndTurn is int end)
            {
                bool expired = end >= 0 && curTurn is int ct && ct >= 0 && end <= ct && exh.NumberOfTurnsBeforeCanProposeAgain is not > 0;
                parts.Add(expired
                    ? $"TimeoutEndTurn=T{IntVal(end)} (expired) [ProposalCooldownEnds: proposal cooldown elapsed; not an expiring treaty] [EmbassyProposalCooldown: target=E{IntVal(otherEmpireIndex)}; native timer does not name proposal type (unknown/unlinked); respondable=false; not an incoming/pending offer]"
                    : end >= 0
                        ? $"TimeoutEndTurn=`{IntVal(end)}` [ProposalCooldownEnds: can propose again after this turn; not an expiring treaty] [EmbassyProposalCooldown: target=E{IntVal(otherEmpireIndex)}; native timer does not name proposal type (unknown/unlinked); respondable=false; not an incoming/pending offer]"
                        : $"TimeoutEndTurn=`unknown` [ProposalCooldownEnds: proposal cooldown turn unknown; not an expiring treaty] [EmbassyProposalCooldown: target=E{IntVal(otherEmpireIndex)}; native timer does not name proposal type (unknown/unlinked); respondable=false; not an incoming/pending offer]");
            }
            else if (exh.NumberOfTurnsBeforeCanProposeAgain is int cd && cd > 0)
                parts.Add($"ProposeCooldown=`{IntVal(cd)}t` [EmbassyProposalCooldown: target=E{IntVal(otherEmpireIndex)}; native timer does not name proposal type (unknown/unlinked); respondable=false; not an incoming/pending offer]");
            if (exh.AllOutWarTurnsAtZeroWarSupport is int zws && zws > 0) parts.Add($"ZeroWSTurns=`{IntVal(zws)}`");
            if (exh.AllOutWarWhitePeaceRefusedCount is int wpr && wpr > 0) parts.Add($"WhitePeaceRefused=`{IntVal(wpr)}`");
            if (exh.AllOutWarSurrenderRefusedCount is int sr && sr > 0) parts.Add($"SurrenderRefused=`{IntVal(sr)}`");
            if (exh.AllOutWarTurnsWithoutMoral is int ownNm && ownNm > 0) parts.Add($"OwnNoMoraleTurns=`{IntVal(ownNm)}`");
            if (exh.AllOutWarOtherTurnsWithoutMoral is int othNm && othNm > 0) parts.Add($"OtherNoMoraleTurns=`{IntVal(othNm)}`");
        }
        if (prox != null)
        {
            string def = CleanNativeMarkup(prox.ProximityDefinitionName);
            string? title = def.Length > 0 ? OfficialEnglishLocalization.ResolveOfficialTitle(def) : null;
            bool hasTitle = !string.IsNullOrWhiteSpace(title) && !string.Equals(title, def, StringComparison.OrdinalIgnoreCase);
            string proxLbl = hasTitle && prox.ProximityValueExact.HasValue ? $"{title} ({Num(prox.ProximityValueExact)}, {def})"
                : hasTitle ? $"{title} ({def})"
                : def.Length > 0 && prox.ProximityValueExact.HasValue ? $"{def} ({Num(prox.ProximityValueExact)})"
                : def.Length > 0 ? def : prox.ProximityValueExact.HasValue ? Num(prox.ProximityValueExact) : "unknown";
            parts.Add($"CulturalProximity=`{proxLbl}`");
        }
        if (exh != null)
        {
            string logCount = exh.RecentLogEntries != null ? IntVal(exh.RecentLogEntries.Count) : "unknown";
            parts.Add($"LogEntries=`{logCount}`");
            return $"- **Late-Game Diplomacy**: {string.Join(", ", parts)} (`view_panel(tab=\"diplomacy\", targetId=\"{IntVal(otherEmpireIndex)}:exhaustion\")`).";
        }
        return $"- **Late-Game Diplomacy**: {string.Join(", ", parts)}.";
    }

    public static string FormatEconomyLateSocietySummary(EmpireCompleteHumanView? view)
    {
        var soc = view?.LateSocietyEconomy;
        if (soc == null || !MatchesViewerSeat(view, soc.ViewerEmpireIndex))
            return string.Empty;

        string globalEra = IntVal(soc.ClimateAndTimeline?.GlobalEraIndex);
        string atmPart = soc.ClimateAndTimeline?.AtmospherePollutionLevel is int atmLvl
            ? $", AtmospherePollutionLevel=`{(atmLvl < 0 ? (!string.IsNullOrWhiteSpace(soc.ClimateAndTimeline?.AtmospherePollutionLevelName) ? soc.ClimateAndTimeline!.AtmospherePollutionLevelName!.Trim() : "None (below L0)") : atmLvl.ToString(CultureInfo.InvariantCulture))}`"
            : string.Empty;
        string transitCount = soc.ExploredTransitLinks != null
            ? soc.ExploredTransitLinks.Count(t => t != null).ToString(CultureInfo.InvariantCulture)
            : "unknown";
        string blockingCount = soc.ReligionBarriersAndTerritories?.KnownBlockingEmpireIndices != null
            ? soc.ReligionBarriersAndTerritories.KnownBlockingEmpireIndices.Count.ToString(CultureInfo.InvariantCulture)
            : "unknown";

        return $"- **Late-Game Society & Economy**: GlobalEra=`{globalEra}`{atmPart}, " +
               $"ExploredTransitLinks=`{transitCount}`, KnownBlockingReligions=`{blockingCount}` " +
               "(`view_panel(tab=\"economy\", targetId=\"late_society\" | \"climate\" | \"transit\")`).";
    }

    /// <summary>
    /// Native permanent-status duration sentinel (<c>int.MaxValue</c> / <c>2147483647</c>). Raw IL proofs:
    /// <list type="bullet">
    /// <item><c>il_dumps/09c_battle_siege.il.txt:37</c> (<c>Battle.ApplySettlementEconomicsPenaltyIfNeeded</c>,
    /// RVA <c>0xB7838</c>) passes <c>ldc.i4 2147483647</c> (<c>int.MaxValue</c>) for permanent statuses such as
    /// <c>EconomicalSiege</c>.</item>
    /// <item><c>il_dumps/SR02_status_and_era1_2.il.txt:455-598</c> (<c>StatusManager::EndTurnPass_UpdateTimers</c>
    /// IL_0060..IL_006C) skips countdown strictly on <c>Duration == 2147483647</c> (<c>beq</c>);
    /// <c>StatusInfo::get_HasDuration()</c> IL_000D..IL_0019 returns <c>false</c> iff
    /// <c>Duration == 2147483647 || Duration &lt; 0</c>.</item>
    /// <item><c>il_dumps/SR08_ransack_nuclear_trade_cutforest.il.txt:5190-5237</c> (<c>R23</c>) re-verifies
    /// <c>StatusInfo::get_HasDuration()</c> and lists 24 non-AI <c>TryAddStatus</c>/<c>AddStatus</c> callers
    /// passing <c>ldc.i4 2147483647</c>.</item>
    /// </list>
    /// Finite large integers (such as 1,000,000,000 or 2,147,483,646) are NOT permanent sentinels in
    /// <c>Firstpass.dll</c> and format as finite durations. Negative durations do NOT skip countdown in
    /// <c>EndTurnPass_UpdateTimers</c>, so they render as <c>"unknown"</c> rather than <c>"permanent"</c>.
    /// Shared across status panels (<see cref="LateTelemetryInlineSummaries"/> and <see cref="LateWarTelemetryPanels"/>).
    /// </summary>
    internal const int PermanentStatusDurationSentinel = int.MaxValue;

    /// <summary>Mirrors native <c>StatusInfo::get_HasDuration()</c>: false when <c>RemainingTurns</c> is <c>int.MaxValue</c> or negative.</summary>
    public static bool HasNativeStatusDuration(ActiveStatusDto? st) =>
        st != null && st.RemainingTurns != PermanentStatusDurationSentinel && st.RemainingTurns >= 0;

    internal static bool IsPermanentStatusDuration(ActiveStatusDto st) =>
        st.RemainingTurns == PermanentStatusDurationSentinel;

    private static string CleanStatusToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string sanitized = V065RenderFacts.SanitizeRenderedText(raw, out _);
        var sb = new StringBuilder(sanitized.Length);
        bool prevSpace = false;
        foreach (char c in sanitized)
        {
            if (c is '\r' or '\n' or '\t')
            {
                if (!prevSpace && sb.Length > 0) { sb.Append(' '); prevSpace = true; }
                continue;
            }
            if (char.IsControl(c)) continue;
            sb.Append(c);
            prevSpace = c == ' ';
        }
        return sb.ToString().Trim();
    }

    /// <summary>
    /// Formats a native <c>StatusState</c> token. Clarifies <c>TimedOut</c> as <c>TimedOut (expiring/inactive)</c>
    /// (IL-proven: <c>StatusManager.EndTurnPass_UpdateTimers</c> removes effects immediately on timeout and purges
    /// the entry on the next end-turn pass) while preserving active states like <c>Running</c> verbatim.
    /// </summary>
    public static string FormatActiveStatusState(string? rawState)
    {
        string cleaned = CleanStatusToken(rawState);
        if (cleaned.Length == 0) return string.Empty;
        return string.Equals(cleaned, "TimedOut", StringComparison.OrdinalIgnoreCase)
            ? "TimedOut (expiring/inactive)"
            : cleaned;
    }

    /// <summary>
    /// Formats an active status duration (permanent sentinel vs remaining/initial turns).
    /// Returns <c>"unknown"</c> when <paramref name="st"/> is null or has a negative sentinel/uninitialized
    /// <see cref="ActiveStatusDto.RemainingTurns"/> instead of fabricating a finite turn count.
    /// </summary>
    public static string FormatActiveStatusDuration(ActiveStatusDto? st)
    {
        if (st == null) return "unknown";
        if (IsPermanentStatusDuration(st))
            return "permanent";
        if (!HasNativeStatusDuration(st))
            return "unknown";
        if (st.InitialDuration == PermanentStatusDurationSentinel)
            return $"{st.RemainingTurns.ToString(CultureInfo.InvariantCulture)}t (permanent initial)";
        return st.InitialDuration > 0
            ? $"{st.RemainingTurns.ToString(CultureInfo.InvariantCulture)}/{st.InitialDuration.ToString(CultureInfo.InvariantCulture)}t"
            : $"{st.RemainingTurns.ToString(CultureInfo.InvariantCulture)}t";
    }

    /// <summary>
    /// Formats a single active status entry with localized display name, duration, optional applied turn,
    /// clarified <c>State</c>, and trailing exact engine <c>DefinitionName</c> tag (<c>[def=`Status_*`]</c>)
    /// so every rendered active status is directly inspectable via <c>inspect_definition(definitionType="status")</c>
    /// without breaking existing prefix assertions.
    /// </summary>
    public static string FormatActiveStatusDisplay(
        ActiveStatusDto? st,
        bool includeAppliedTurn = true,
        bool includeDefinitionTag = true)
    {
        if (st == null) return string.Empty;
        string rawDef = CleanStatusToken(st.DefinitionName);
        string label = CleanStatusToken(V065RenderFacts.FormatDisplayName(st.LocalizedName, st.DefinitionName, "unknown"));
        if (label.Length == 0) label = "unknown";
        string duration = FormatActiveStatusDuration(st);
        bool hasLocalized = !string.IsNullOrWhiteSpace(st.LocalizedName) &&
                            !string.Equals(st.LocalizedName.Trim(), st.DefinitionName?.Trim(), StringComparison.OrdinalIgnoreCase);
        string applied = includeAppliedTurn
            ? (st.TurnWhenApplied >= 0
                ? $", Applied=T{st.TurnWhenApplied.ToString(CultureInfo.InvariantCulture)}"
                : ", Applied=unknown")
            : string.Empty;
        string cat = includeAppliedTurn && !hasLocalized && !string.IsNullOrWhiteSpace(st.CategoryName)
            ? $", Cat={CleanStatusToken(st.CategoryName)}"
            : string.Empty;
        string stateText = FormatActiveStatusState(st.State);
        string statePart = stateText.Length > 0 ? $", State={stateText}" : string.Empty;
        string defTag = includeDefinitionTag && rawDef.Length > 0 &&
                        !string.Equals(rawDef, "Unknown", StringComparison.OrdinalIgnoreCase) &&
                        !label.Contains(rawDef, StringComparison.OrdinalIgnoreCase)
            ? $" [def=`{rawDef}`]"
            : string.Empty;
        return $"{label} ({duration}{applied}{cat}{statePart}){defTag}";
    }

    /// <summary>Builds a deterministic grouping signature that separates distinct <c>DefinitionName</c>s, durations, and states.</summary>
    public static string BuildActiveStatusGroupKey(string? entityKind, IReadOnlyList<ActiveStatusDto>? statuses)
    {
        string kind = CleanStatusToken(entityKind);
        if (statuses == null || statuses.Count == 0) return kind;
        var keyParts = new List<string>(statuses.Count);
        foreach (var st in statuses)
        {
            if (st == null) continue;
            string lbl = CleanStatusToken(V065RenderFacts.FormatDisplayName(st.LocalizedName, st.DefinitionName, "unknown"));
            string def = CleanStatusToken(st.DefinitionName);
            string stName = CleanStatusToken(st.State);
            bool perm = IsPermanentStatusDuration(st);
            string remKey = st.RemainingTurns < 0 ? "unk" : st.RemainingTurns.ToString(CultureInfo.InvariantCulture);
            string initKey = st.InitialDuration < 0 ? "unk" : st.InitialDuration.ToString(CultureInfo.InvariantCulture);
            keyParts.Add(perm
                ? $"{lbl}|{def}|perm|{stName}"
                : $"{lbl}|{def}|{remKey}|{initKey}|{stName}");
        }
        return $"{kind}||{string.Join(";", keyParts)}";
    }

    /// <summary>Formats distinct exact engine status <c>DefinitionName</c>s as a compact bracket tag (empty if none).</summary>
    public static string FormatActiveStatusDefinitionTag(IReadOnlyList<ActiveStatusDto>? statuses)
    {
        if (statuses == null || statuses.Count == 0) return string.Empty;
        var defs = new List<string>(statuses.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var st in statuses)
        {
            if (st == null) continue;
            string def = CleanStatusToken(st.DefinitionName);
            if (def.Length > 0 && !string.Equals(def, "Unknown", StringComparison.OrdinalIgnoreCase) && seen.Add(def))
                defs.Add($"`{def}`");
        }
        return defs.Count > 0 ? $" [def={string.Join(", ", defs)}]" : string.Empty;
    }

    /// <summary>
    /// Formats a compact grouped active-status line while preserving the exact prefix
    /// <c>&lt;Title&gt; (&lt;duration&gt;, State=&lt;state&gt;): &lt;count&gt; &lt;Entities&gt;</c>
    /// and surfacing exact <c>def=`Status_*`</c> IDs plus <c>TimedOut (expiring/inactive)</c> clarity inside the row.
    /// </summary>
    public static string FormatGroupedActiveStatusLine(
        IReadOnlyList<ActiveStatusDto>? statuses,
        int entityCount,
        string pluralEntityKind,
        IEnumerable<ulong>? sampleGuids,
        int maxSampleGuids = 5)
    {
        var dispParts = new List<string>();
        var defNames = new List<string>();
        var seenDefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (statuses != null)
        {
            foreach (var st in statuses)
            {
                if (st == null) continue;
                string lbl = CleanStatusToken(V065RenderFacts.FormatDisplayName(st.LocalizedName, st.DefinitionName, "unknown"));
                if (lbl.Length == 0) lbl = "unknown";
                string dur = FormatActiveStatusDuration(st);
                string stName = FormatActiveStatusState(st.State);
                dispParts.Add(stName.Length > 0 ? $"{lbl} ({dur}, State={stName})" : $"{lbl} ({dur})");
                string def = CleanStatusToken(st.DefinitionName);
                if (def.Length > 0 && !string.Equals(def, "Unknown", StringComparison.OrdinalIgnoreCase) && seenDefs.Add(def))
                    defNames.Add($"`{def}`");
            }
        }
        string display = dispParts.Count > 0 ? string.Join("; ", dispParts) : "unknown";
        string defsPrefix = defNames.Count > 0 ? $"def={string.Join(", ", defNames)}, " : string.Empty;
        var guidList = sampleGuids?.Take(Math.Max(1, maxSampleGuids))
            .Select(g => g.ToString(CultureInfo.InvariantCulture)).ToList() ?? new List<string>();
        string sample = guidList.Count > 0 ? string.Join(", ", guidList) : "none";
        string more = entityCount > maxSampleGuids ? ", ..." : string.Empty;
        return $"- **Active Statuses (Grouped)**: {display}: {entityCount.ToString(CultureInfo.InvariantCulture)} {pluralEntityKind} " +
               $"[{defsPrefix}sample guids: {sample}{more}, full list via `targetId=\"late_war:statuses\"`]";
    }
}
