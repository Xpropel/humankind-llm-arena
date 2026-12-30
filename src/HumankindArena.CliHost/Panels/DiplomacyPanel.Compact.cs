using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static readonly string[] MechanicalBonusKeywords =
    {
        "State Religion", "Atheism", "buy out", "Stability", "Food", "Industry", "Money",
        "Science", "Influence", "Faith", "Combat Strength", "Movement", "Population",
        "District", "Territory", "City", "Unit", "War Support", "Pollution", "Fame",
        "Specialist", "Slot", "Cost", "Yield", "Resource", "Supremacy", "Bonus", "Upkeep"
    };

    /// <summary>
    /// Strips trailing pure-flavor parenthetical prose (including mid-word truncated lore ending
    /// in <c>...</c> / <c>…</c>) while preserving mechanical modifiers and short technical tags.
    /// </summary>
    public static string? StripFlavorLoreParenthetical(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string s = text.Trim();

        // 1. Handle an unclosed trailing lore parenthetical cut off mid-sentence by maxChars truncation
        //    (e.g. "+2 Food on each City (Seasoned food adds flavor, but salt's grea...").
        int lastOpen = s.LastIndexOf('(');
        if (lastOpen > 0 && s.IndexOf(')', lastOpen) < 0 &&
            (s.EndsWith("...", StringComparison.Ordinal) || s.EndsWith("…", StringComparison.Ordinal)))
        {
            string frag = s[(lastOpen + 1)..].TrimEnd('.', '…', ' ');
            if (!LooksMechanicalParenthetical(frag))
            {
                string before = s[..lastOpen].TrimEnd(' ', ',', ';', ':');
                if (before.Length >= 4) s = before;
            }
        }

        // 2. Handle a closed trailing lore parenthetical "(...)".
        if (s.EndsWith(')'))
        {
            int open = s.LastIndexOf('(');
            if (open > 0)
            {
                string inside = s[(open + 1)..^1].Trim();
                if (inside.Length >= 20 && !LooksMechanicalParenthetical(inside))
                {
                    string before = s[..open].TrimEnd(' ', ',', ';', ':');
                    if (before.Length >= 4) s = before;
                }
            }
        }

        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    private static bool LooksMechanicalParenthetical(string inside)
    {
        if (string.IsNullOrWhiteSpace(inside)) return false;
        if (inside.Any(char.IsDigit) || inside.IndexOfAny(new[] { '+', '%' }) >= 0)
            return true;
        // Single technical identifier / PascalCase engine condition tag (e.g. "NotOnOriginalContinent", "Tag_City_Coastal")
        if (!inside.Contains(' ') && (inside.Contains('_') || inside.Count(char.IsUpper) >= 2))
            return true;
        foreach (string kw in MechanicalBonusKeywords)
        {
            if (inside.Contains(kw, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    public static bool HasMechanicalBonusText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (text.Any(char.IsDigit) || text.IndexOfAny(new[] { '+', '%' }) >= 0)
            return true;
        foreach (string kw in MechanicalBonusKeywords)
        {
            if (text.Contains(kw, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Resolves a Luxury resource's pure gameplay per-copy effect without flavor lore prose.
    /// Returns <c>null</c> when only flavor text (zero mechanical effect) is available.
    /// </summary>
    public static string? ResolveCompactLuxuryEffect(string normId, string? resourceType, bool allowLegacyDb = true)
    {
        string? raw = allowLegacyDb
            ? (OfficialEnglishLocalization.ResolveOfficialDescription(normId, 160, includeFlavorLore: false)
                ?? OfficialEnglishLocalization.ResolveOfficialDescription(resourceType, 160, includeFlavorLore: false))
            : (OfficialEnglishLocalization.ResolveOfficialLocalizationText(normId, 160, includeWonderExotics: false)
                ?? OfficialEnglishLocalization.ResolveOfficialLocalizationText(resourceType, 160, includeWonderExotics: false));
        string? cleaned = StripFlavorLoreParenthetical(raw);
        return HasMechanicalBonusText(cleaned) ? cleaned : null;
    }

    /// <summary>
    /// Prefers Bridge-evaluated <see cref="EmpireResourceStateDto.EffectLines"/> when populated;
    /// falls back to static AssetBundle lookup only on archived views where Bridge did not populate resource effects.
    /// </summary>
    public static string? ResolveCompactLuxuryEffect(EmpireResourceStateDto? resource, bool bridgePopulatedAny = false, bool allowLegacyDb = true)
    {
        if (resource == null) return null;
        if (resource.EffectLines is { Count: > 0 })
        {
            var native = resource.EffectLines
                .Where(l => !string.IsNullOrWhiteSpace(l) && !OfficialEnglishLocalization.IsInternalBookkeepingFormulaLine(l))
                .Select(l => OfficialEnglishLocalization.CleanRedundantDistrictYieldEcho(StripFlavorLoreParenthetical(l) ?? l.Trim()))
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            return native.Count > 0 ? string.Join("; ", native) : null;
        }
        if (resource.IsStrategic || bridgePopulatedAny || !allowLegacyDb)
            return null;
        return ResolveCompactLuxuryEffect(resource.Name, resource.MapResourceName, allowLegacyDb: true);
    }

    /// <summary>
    /// Collapses city-less rebel/raider minor treaty lists when every treaty is uniformly blocked by
    /// the exact same <c>NoCity</c> failure flag and zero treaties are enacted.
    /// </summary>
    public static string? TryFormatUniformBlockedMinorTreaties(MinorFactionRelationDto mf)
    {
        if (mf.EnactTreatyFailures == null || mf.EnactTreatyFailures.Count <= 1 || mf.LiveTreatyQuotes == false)
            return null;
        bool legacyNoCity = IsNoCityLegacyBlockedMinor(mf);
        if (!legacyNoCity && mf.EnactedTreaties is { Count: > 0 })
            return null;

        string? commonFlags = null;
        for (int i = 0; i < mf.EnactTreatyFailures.Count; i++)
        {
            string raw = mf.EnactTreatyFailures[i] ?? string.Empty;
            int eq = raw.IndexOf('=');
            if (eq <= 0) return null;
            string flags = raw[(eq + 1)..].Trim();
            if (flags.Length == 0 ||
                flags.Equals("None", StringComparison.OrdinalIgnoreCase) ||
                flags.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ||
                !flags.Contains("NoCity", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            if (commonFlags == null) commonFlags = flags;
            else if (!string.Equals(commonFlags, flags, StringComparison.Ordinal)) return null;
        }

        return commonFlags != null
            ? (legacyNoCity
                ? $"NewEnactTreaties=[All {mf.EnactTreatyFailures.Count} new enactments blocked: flags=`{commonFlags}` — costs suppressed (NoCity); existing native treaties preserved below]"
                : $"EnactTreaties=[All {mf.EnactTreatyFailures.Count} treaties blocked: flags=`{commonFlags}`]")
            : null;
    }

    private static bool HasNoCityPatronizeFlag(MinorFactionRelationDto mf) =>
        !string.IsNullOrWhiteSpace(mf.PatronizeFailures) &&
        mf.PatronizeFailures
            .Split(new[] { ',', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(f => string.Equals(f, "NoCity", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// True when a city-less <c>NoCity</c> minor carries legacy patronage/treaty rows (e.g. rebels or a minor
    /// retaining stale <c>EnactedTreaties</c>/<c>MyPatronageStock</c> after losing its settlements; per
    /// <c>FillEnactMinorEmpireTreatyFailures</c> IL_0051..IL_0069, <c>Settlements.Count == 0</c> always blocks
    /// with <c>FailureFlags.NoCity</c>). Separate from <see cref="IsCitylessRebelMinor"/> so zero-treaty pins hold.
    /// </summary>
    public static bool IsNoCityLegacyBlockedMinor(MinorFactionRelationDto? m)
    {
        if (m == null || IsCitylessRebelMinor(m)) return false;
        if (m.TerritoryIndices is { Count: > 0 }) return false;
        if (m.CampRequests is { Count: > 0 }) return false;
        return HasNoCityPatronizeFlag(m);
    }

    private static string FormatNoCityLegacyTreatySummary(MinorFactionRelationDto m)
    {
        string? uniform = TryFormatUniformBlockedMinorTreaties(m);
        if (!string.IsNullOrEmpty(uniform)) return uniform;
        if (m.EnactTreatyFailures == null || m.EnactTreatyFailures.Count == 0) return string.Empty;
        return $"NewEnactTreaties=[Blocked by NoCity — costs suppressed; {m.EnactTreatyFailures.Count} new enactments unavailable]";
    }

    /// <summary>
    /// True when a known minor faction is a cityless rebel/roaming band (<c>PatronizeFailures</c> contains
    /// <c>NoCity</c> or <c>HomeStatus == "POI"</c>, with no territories, no enacted treaties, and no active camp requests).
    /// </summary>
    public static bool IsCitylessRebelMinor(MinorFactionRelationDto? m)
    {
        if (m == null) return false;
        if (m.TerritoryIndices is { Count: > 0 }) return false;
        if (m.EnactedTreaties is { Count: > 0 } || m.EnactedTreatiesCount > 0) return false;
        if (m.CampRequests is { Count: > 0 }) return false;
        string pf = m.PatronizeFailures?.Trim() ?? string.Empty;
        bool hasNoCity = string.Equals(pf, "NoCity", StringComparison.OrdinalIgnoreCase) ||
            pf.Contains("NoCity", StringComparison.OrdinalIgnoreCase);
        bool isPoi = string.Equals(m.HomeStatus?.Trim(), "POI", StringComparison.OrdinalIgnoreCase);
        return hasNoCity || (isPoi && (pf.Length == 0 || !string.Equals(pf, "None", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Trims leading/trailing whitespace from a minor faction name (e.g. engine rebel strings like
    /// <c>" Rebels from the Brazilians "</c>) and resolves to pure English.
    /// </summary>
    public static string FormatMinorNameTrimmed(MinorFactionRelationDto? m)
    {
        if (m == null) return "Minor";
        return OfficialEnglishLocalization.ToPureEnglishName(m.Name?.Trim(), $"Minor_{m.MinorEmpireIndex}").Trim();
    }

    /// <summary>
    /// Formats a minor faction's lifecycle status and remaining life. For cityless rebels
    /// (<see cref="IsCitylessRebelMinor"/>), replaces misleading <c>Status=`Young`</c> / <c>RemainingLife=`0`</c>
    /// with an explicit cityless-rebel status noting that no city lifecycle or decay timer applies.
    /// </summary>
    public static string FormatMinorStatusDisplay(MinorFactionRelationDto? m, bool includeEra = true)
    {
        if (m == null) return "Status=`unknown`";
        if (IsCitylessRebelMinor(m))
        {
            string homePart = !string.IsNullOrWhiteSpace(m.HomeStatus)
                ? $" / HomeStatus={m.HomeStatus.Trim()}"
                : string.Empty;
            string eraPart = includeEra ? $", Era=`{FormatMinorEraLabel(m.EraIndex)}`" : string.Empty;
            return $"Status=`Cityless Rebel (NoCity{homePart} — no city lifecycle or decay timer)`{eraPart}";
        }
        string lifeUnit = includeEra ? " turns" : "t";
        string eraSegment = includeEra ? $", Era=`{FormatMinorEraLabel(m.EraIndex)}`" : string.Empty;
        return $"Status=`{m.Status}`{eraSegment}, RemainingLife=`{DiplomacyNumbers.Amount(m.RemainingLifeTurnsExact, m.RemainingLifeTurns, m.RemainingLifeTurnsExact.HasValue)}`{lifeUnit}";
    }

    private static string FormatMinorEraLabel(int eraIndex) =>
        eraIndex >= 0 ? eraIndex.ToString(CultureInfo.InvariantCulture) : "unknown";

    /// <summary>
    /// For cityless rebel/roaming minors (<see cref="IsCitylessRebelMinor"/>), suppresses the unusable
    /// patronage tier table, investment levels, decline lifetime rule, and phantom zero-pool rows, emitting
    /// a single factual availability line plus any uniform <c>NoCity</c> treaty block summary.
    /// </summary>
    public static bool TryFormatCitylessRebelPatronageDetail(MinorFactionRelationDto? m, out string detail)
    {
        if (IsCitylessRebelMinor(m))
        {
            string pf = string.IsNullOrWhiteSpace(m!.PatronizeFailures) ? "NoCity" : m.PatronizeFailures.Trim();
            string treaties = FormatEnactTreatyStatusList(m);
            string treatySuffix = !string.IsNullOrEmpty(treaties) ? $" | {treaties}" : string.Empty;
            detail = $"- **Patronage & Treaties**: Unavailable (`PatronizeFailures={pf}`; cityless rebel/roaming band — combat-only){treatySuffix}";
            return true;
        }
        if (IsNoCityLegacyBlockedMinor(m))
        {
            string pf = string.IsNullOrWhiteSpace(m!.PatronizeFailures) ? "NoCity" : m.PatronizeFailures.Trim();
            var surviving = new List<string>(5);
            if (DiplomacyNumbers.Read(m.MyPatronageStockExact, m.MyPatronageStock, true) is decimal stock && stock > 0m)
                surviving.Add($"MyPatronageStock=`{stock.ToString("G29", CultureInfo.InvariantCulture)}`");
            if (m.PatronageLevelApplied >= 0)
                surviving.Add($"PatronageLevelApplied=`{m.PatronageLevelApplied}`");
            if (DiplomacyNumbers.Read(m.TotalPatronageExact, m.TotalPatronage, true) is decimal pool && pool > 0m)
                surviving.Add($"AllEmpiresPool=`{pool.ToString("G29", CultureInfo.InvariantCulture)}`");
            if (m.EnactedTreaties is { Count: > 0 })
                surviving.Add($"ActiveTreaties=[{string.Join(", ", m.EnactedTreaties)}]");
            else if (m.EnactedTreatiesCount > 0)
                surviving.Add($"ActiveTreatiesCount=`{m.EnactedTreatiesCount}`");
            if (m.ActiveTreatyYields != null)
                AppendActiveTreatyYieldsPart(surviving, m, ignoreNoCity: true);
            string survivingPart = surviving.Count > 0
                ? $" | **Surviving Native Stock & Treaties (retained verbatim; engine validity not overridden)**: {string.Join(", ", surviving)}"
                : string.Empty;
            string treaties = FormatNoCityLegacyTreatySummary(m);
            string treatySuffix = !string.IsNullOrEmpty(treaties) ? $" | {treaties}" : string.Empty;
            detail = $"- **Current Actionability: NONE — NoCity** (no city settlement; new patronage/treaty orders unavailable: `PatronizeFailures={pf}`){survivingPart}{treatySuffix}";
            return true;
        }
        detail = string.Empty;
        return false;
    }

    /// <summary>
    /// Formats <c>KnownPatrons</c> sorted descending (highest stock = #1, tie-break by Net desc then EmpireIndex asc).
    /// Suppresses phantom zero-stock/zero-net viewer rows when the patronage pool is empty (<c>TotalPatronage &lt;= 0</c>)
    /// and omits entirely on cityless rebels.
    /// </summary>
    public static string? FormatKnownPatronsPart(MinorFactionRelationDto? mf)
    {
        if (mf == null || IsCitylessRebelMinor(mf) || mf.KnownPatronLeaderboard is not { Count: > 0 })
            return null;

        static string Exact(decimal n) => n.ToString("G29", CultureInfo.InvariantCulture);
        static string Signed(decimal n) => n.ToString("+0.############################;-0.############################;0", CultureInfo.InvariantCulture);

        var valid = mf.KnownPatronLeaderboard.Where(p => p != null && p.EmpireIndex >= 0).ToList();
        if (valid.Count == 0) return null;

        decimal? totalPool = DiplomacyNumbers.Read(mf.TotalPatronageExact, mf.TotalPatronage, true);
        bool viewerActiveInvest = mf.HasActiveViewerPatronage == true ||
            mf.MoneyInvestmentLevel > 0 || mf.InfluenceInvestmentLevel > 0 ||
            mf.MyPatronageNetExact > 0m;
        bool allZeroAndInactive = valid.All(p =>
            p.PatronageStockExact is null or <= 0m &&
            (!p.IsViewer || (p.PatronageNetExact is null or 0m && p.HasActivePatronage != true && !viewerActiveInvest)));
        if (allZeroAndInactive && totalPool is <= 0m)
            return "KnownPatrons=none (AllEmpiresPool=0)";
        if (allZeroAndInactive && totalPool == null &&
            valid.All(p => p.PatronageStockExact == 0m && (!p.IsViewer || p.PatronageNetExact is null or 0m)))
            return "KnownPatrons=none";

        var sorted = valid
            .OrderBy(p => p.PatronageStockExact.HasValue ? 0 : 1)
            .ThenByDescending(p => p.PatronageStockExact)
            .ThenBy(p => p.EmpireIndex)
            .ToList();
        var rows = new List<string>(sorted.Count);
        for (int i = 0; i < sorted.Count; i++)
        {
            var p = sorted[i];
            string who = p.IsViewer ? "YOU" : $"E{p.EmpireIndex}";
            string stock = p.PatronageStockExact.HasValue ? Exact(p.PatronageStockExact.Value) : "unknown";
            string net = p.IsViewer && p.PatronageNetExact.HasValue ? $",Net={Signed(p.PatronageNetExact.Value)}/t" : "";
            string lvl = p.IsViewer && p.PatronageLevelApplied is >= 0 ? $",L{p.PatronageLevelApplied}" : "";
            rows.Add($"#{i + 1}:{who}(Stock={stock}{net}{lvl})");
        }
        return rows.Count > 0 ? $"KnownPatrons=[{string.Join(", ", rows)}]" : null;
    }

    /// <summary>
    /// Formats the summary header bullet for a known minor faction in the Independent Peoples panel.
    /// Cityless rebels omit dead patronage stock/pool/share/permission fields and show their rebel status cleanly.
    /// </summary>
    public static string FormatMinorPanelHeaderLine(MinorFactionRelationDto mf)
    {
        string mName = FormatMinorNameTrimmed(mf);
        string contactFlags = string.IsNullOrWhiteSpace(mf.PatronizeFailures) ? "unknown" : mf.PatronizeFailures.Trim();
        string nextHint = FormatMinorContactStepHint(mf);
        string statusDisplay = FormatMinorStatusDisplay(mf, includeEra: true);
        if (IsCitylessRebelMinor(mf))
        {
            return $"- **`minorId={mf.MinorEmpireIndex}` {mName}** | Peaceful=`{mf.IsPeaceful?.ToString() ?? "unknown"}`, {statusDisplay}, Terrs=[], Contact/PatronizeFlags=`{contactFlags}`{nextHint}";
        }
        if (IsNoCityLegacyBlockedMinor(mf))
        {
            return $"- **`minorId={mf.MinorEmpireIndex}` {mName}** | Actionability=`NONE (NoCity — new patronage/treaty orders unavailable)`, Peaceful=`{mf.IsPeaceful?.ToString() ?? "unknown"}`, Era=`{FormatMinorEraLabel(mf.EraIndex)}`, Terrs=[], Contact/PatronizeFlags=`{contactFlags}`{nextHint}";
        }
        return $"- **`minorId={mf.MinorEmpireIndex}` {mName}** | Peaceful=`{mf.IsPeaceful?.ToString() ?? "unknown"}`, {statusDisplay}, Terrs=[{string.Join(",", mf.TerritoryIndices)}] | MyPatronageStock=`{DiplomacyNumbers.Amount(mf.MyPatronageStockExact, mf.MyPatronageStock, true)}` (AllEmpiresPool=`{DiplomacyNumbers.Amount(mf.TotalPatronageExact, mf.TotalPatronage, true)}` [sum of all empires' stocks, NOT a cap], Net=`{DiplomacyNumbers.Signed(DiplomacyNumbers.Read(mf.MyPatronageNetExact, mf.MyPatronageNet, true))}/t`, Share=`{DiplomacyNumbers.Share(mf)}`), Permission=`{mf.CurrentPermission}`, Contact/PatronizeFlags=`{contactFlags}`{nextHint}";
    }

    /// <summary>
    /// Formats the embedded diplomacy-panel minor header line: preserves the exact cityless-rebel prefix
    /// while dropping the dead MyPatronageStock/AllEmpiresPool/Permission tail for cityless rebel bands.
    /// </summary>
    public static string FormatEmbeddedDiplomacyMinorHeaderLine(MinorFactionRelationDto mf)
    {
        string mName = FormatMinorNameTrimmed(mf);
        string contactFlags = string.IsNullOrWhiteSpace(mf.PatronizeFailures) ? "unknown" : mf.PatronizeFailures.Trim();
        string nextHint = FormatMinorContactStepHint(mf);
        if (IsCitylessRebelMinor(mf))
        {
            return $"- **`minorId={mf.MinorEmpireIndex}` {mName}** | Peaceful=`{mf.IsPeaceful?.ToString() ?? "unknown"}`, [Cityless Rebel — Patronage/Treaties unavailable], Era=`{FormatMinorEraLabel(mf.EraIndex)}`, Terrs=[], Contact/PatronizeFlags=`{contactFlags}`{nextHint}";
        }
        if (IsNoCityLegacyBlockedMinor(mf))
        {
            return $"- **`minorId={mf.MinorEmpireIndex}` {mName}** | Actionability=`NONE (NoCity — new patronage/treaty orders unavailable)`, Peaceful=`{mf.IsPeaceful?.ToString() ?? "unknown"}`, Era=`{FormatMinorEraLabel(mf.EraIndex)}`, Terrs=[], Contact/PatronizeFlags=`{contactFlags}`{nextHint}";
        }
        return $"- **`minorId={mf.MinorEmpireIndex}` {mName}** | Peaceful=`{mf.IsPeaceful?.ToString() ?? "unknown"}`, {DemandResponses.FormatMinorLifecycleHeaderPart(mf)}, Terrs=[{string.Join(",", mf.TerritoryIndices)}] | MyPatronageStock=`{DiplomacyNumbers.Amount(mf.MyPatronageStockExact, mf.MyPatronageStock, true)}` (AllEmpiresPool=`{DiplomacyNumbers.Amount(mf.TotalPatronageExact, mf.TotalPatronage, true)}` [sum of all empires' stocks, NOT a cap], Net=`{DiplomacyNumbers.Signed(DiplomacyNumbers.Read(mf.MyPatronageNetExact, mf.MyPatronageNet, true))}/t`, Share=`{DiplomacyNumbers.Share(mf)}`), Permission=`{mf.CurrentPermission}`, Contact/PatronizeFlags=`{contactFlags}`{nextHint}";
    }

    private static string FormatOfferUpkeepPreview(
        EmpireCompleteHumanView view,
        TradePartnerStateDto et,
        TradedResourceOfferDto o,
        bool currentTrade,
        bool hasExactForecast,
        bool saneInc,
        bool saneDec,
        decimal? increase,
        decimal? decrease,
        decimal? currentPrice,
        string? hoistedAddForecast,
        string? hoistedDropForecast)
    {
        if (currentTrade)
        {
            if (o.PurchasedCount > 0 && o.Received() > 0 && saneDec && hasExactForecast)
            {
                string rowDrop = DiplomacyNumbers.Forecast(decrease);
                return !string.Equals(rowDrop, hoistedDropForecast, StringComparison.Ordinal)
                    ? $" | LinkUpkeepAfterRemovingType=`{rowDrop}` (forecast for removing this entire type)"
                    : string.Empty;
            }
            if (o.PurchasedCount == 0 && o.AvailableCount > 0 && hasExactForecast && saneInc)
            {
                string rowAdd = DiplomacyNumbers.Forecast(increase);
                if (string.Equals(rowAdd, hoistedAddForecast, StringComparison.Ordinal))
                    return string.Empty;
                decimal? incDelta = increase - currentPrice;
                string deltaPart = incDelta.HasValue
                    ? $" (`{incDelta.Value.ToString("+0.############################;-0.############################;0", CultureInfo.InvariantCulture)}/t` vs current)"
                    : string.Empty;
                return $" | ForecastLinkUpkeep=`{rowAdd}`{deltaPart}";
            }
            return string.Empty;
        }

        if (!hasExactForecast || !saneInc) return string.Empty;
        if (o.PurchasedCount == 0 && o.AvailableCount > 0)
        {
            decimal? incDelta = increase - currentPrice;
            string part = $" | ForecastLinkUpkeep=`-{increase:0.0}/t`";
            if (incDelta.HasValue)
                part += $" (`{incDelta.Value.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture)}/t` vs current)";
            return part;
        }
        if (o.PurchasedCount > 0 && o.AvailableCount == 0 &&
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 16))
        {
            return " | LinkUpkeepContribution=`0.0/t` (0 delivered — excluded from `NumberOfDifferentResourceTraded` while `Avail=0`; cancelling saves `0.0/t` now and prevents auto-resumption if supply returns)";
        }
        if (o.PurchasedCount > 0 && saneDec && currentPrice is decimal curPrice && decrease is decimal decPrice)
        {
            decimal decSave = curPrice - decPrice;
            string extraTag = o.AvailableCount > o.PurchasedCount
                ? "ExtraCopyUpkeep=`+0.0/t` (type already active); "
                : string.Empty;
            string lostBonusNote = o.IsStrategic
                ? "excludes Strategic prerequisite access & any Empire Trait/Wonder/Infra scaling per Strategic Access"
                : "excludes lost stacking Per-Copy Bonuses";
            return $" | {extraTag}CancelAllLinkUpkeep=`-{et.DecreaseResourceUpkeep:0.0}/t` (saves `{Math.Max(0m, decSave):0.0}/t` in link upkeep only — {lostBonusNote})";
        }
        return string.Empty;
    }

    private static void AppendExternalTradeSection(
        StringBuilder sb,
        EmpireCompleteHumanView view,
        MajorDiplomaticRelationDto r,
        ref bool emittedTradeInstruction,
        ref bool emittedTradeLegend,
        HashSet<string> seenEmpireResourceAccessIds,
        HashSet<string> seenLuxuryBonusResourceIds)
    {
        var et = r.ExternalTrade!;
        sb.AppendLine($"- [Trade] For both directions and shared licenses see view_panel(tab=\"trade\", targetId=\"{r.OtherEmpireIndex}\"). For own territory flows use targetId=\"internal\".");
        if (LiveSocietyReadout.Current(view) && !emittedTradeInstruction)
        {
            sb.AppendLine("  - `trade_buy` requires `op`. For one resource use `op=buy` with a higher TOTAL `count` or `buyAllAffordable=true`. Use `op=reduce` with a smaller total. Use `count=0` to end that license.");
            emittedTradeInstruction = true;
        }

        bool tradeDisabled = IsTradeLinkDisabled(et);
        decimal? increase = tradeDisabled ? null : DiplomacyNumbers.Upkeep(et.IncreaseResourceUpkeepExact, et.IncreaseResourceUpkeep);
        decimal? decrease = tradeDisabled ? null : DiplomacyNumbers.Upkeep(et.DecreaseResourceUpkeepExact, et.DecreaseResourceUpkeep);
        decimal? currentPrice = DiplomacyNumbers.Upkeep(et.CurrentUpkeepExact, et.CurrentUpkeep);
        decimal? preview = tradeDisabled ? null : DiplomacyNumbers.Upkeep(et.UpkeepPreviewExact, et.UpkeepPreview);
        bool saneInc = increase.HasValue;
        bool saneDec = decrease.HasValue;
        bool sanePrev = preview.HasValue;
        bool hasExactForecast = !tradeDisabled && ((saneInc && et.IncreaseResourceUpkeep > 0.001f) || (saneDec && et.DecreaseResourceUpkeep > 0.001f) || (sanePrev && et.UpkeepPreview > 0.001f));
        string firstRouteNote = string.Equals(et.RoadStatus, "None", StringComparison.OrdinalIgnoreCase) && et.CurrentUpkeep <= 0.001f
            ? "; **opening your 1st route with this partner establishes a new trade link and immediately incurs this full link upkeep**"
            : string.Empty;
        string forecastHeader = hasExactForecast && saneInc && currentPrice is decimal headerCurPrice && increase is decimal headerIncPrice
            ? $", NextNewTypeLinkUpkeep=`-{et.IncreaseResourceUpkeep:0.0}/t` (`+{Math.Max(0m, headerIncPrice - headerCurPrice):0.0}/t` vs current), DropTypeLinkUpkeep=`{(saneDec ? $"-{et.DecreaseResourceUpkeep:0.0}/t" : "--")}` (*link upkeep scales superlinearly — escalating per added type — with distinct actively-delivered [`Avail > 0`] resource types from this partner; `NextNewTypeLinkUpkeep` reflects the next +1 distinct type only and recomputes upward after each new type; extra copies of an active type add `+0.0/t`, and `0`-delivered [`Avail=0`] licenses incur **`0.0/t`** upkeep until supply resumes{firstRouteNote}*)"
            : (tradeDisabled
                ? ", ForecastUpkeep=`-- (No trade link)`"
                : " (*partner link upkeep scales superlinearly — escalating per added type — with distinct actively-delivered [`Avail > 0`] resource types from this partner; extra copies add `+0.0/t`, and `0`-delivered [`Avail=0`] licenses incur **`0.0/t`** upkeep until supply resumes*)");

        string activeAgr = r.ActiveAgreements ?? string.Empty;
        string tradeTierTag = (et.IsStrategicTradeAllowed ||
                               activeAgr.Contains("FreeTrade", StringComparison.OrdinalIgnoreCase) ||
                               activeAgr.Contains("AllResourceTrade", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(r.DiplomaticState, "Alliance", StringComparison.OrdinalIgnoreCase))
            ? (activeAgr.Contains("FreeTrade", StringComparison.OrdinalIgnoreCase)
                ? "FreeTrade (Luxury + Strategic permitted — max economic tier)"
                : "AllResourceTrade / Alliance (Luxury + Strategic permitted)")
            : (et.IsLuxuryTradeAllowed ? "LuxuryTrade (Luxury only — escalate via ProposeEconomicalAgreement for Strategic)" : "NoTrade");

        bool currentTrade = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 16);
        string? hoistedAddForecast = null;
        string? hoistedDropForecast = null;
        if (currentTrade)
        {
            tradeTierTag = $"{r.CurrentLevels?.Economical ?? "unknown"} (Luxury={et.IsLuxuryTradeAllowed}, Strategic={et.IsStrategicTradeAllowed})";
            hasExactForecast = increase.HasValue || decrease.HasValue || preview.HasValue;
            if (hasExactForecast)
            {
                bool hasDeliveredPurchased = et.Offers.Any(o => o.PurchasedCount > 0 && o.Received() > 0);
                bool hasUnpurchasedAvailable = et.Offers.Any(o => o.PurchasedCount == 0 && o.AvailableCount > 0);
                hoistedAddForecast = saneInc ? DiplomacyNumbers.Forecast(increase) : null;
                hoistedDropForecast = saneDec ? DiplomacyNumbers.Forecast(decrease) : null;
                string addDeltaTag = saneInc && increase.HasValue && currentPrice.HasValue && hasUnpurchasedAvailable
                    ? $" (`{(increase.Value - currentPrice.Value).ToString("+0.############################;-0.############################;0", CultureInfo.InvariantCulture)}/t` vs current)"
                    : string.Empty;
                string dropClause = hasDeliveredPurchased && hoistedDropForecast != null
                    ? $", LinkUpkeepAfterRemovingType=`{hoistedDropForecast}` (shared partner forecast for removing any single delivered purchased type)"
                    : $", DropTypeLinkUpkeep=`{DiplomacyNumbers.Forecast(decrease)}` (per-link projections for adding or removing one type)";
                forecastHeader = $", NextNewTypeLinkUpkeep=`{DiplomacyNumbers.Forecast(increase)}`{addDeltaTag}{dropClause}";
            }
            else
            {
                forecastHeader = ", ForecastUpkeep=`unavailable`";
            }
        }

        bool canBuyNow = currentTrade
            ? et.Offers.Any(CanAddOneLicense)
            : et.Offers.Any(o => o.AvailableCount > o.PurchasedCount && string.Equals(o.IncreaseTradeFailures, "None", StringComparison.OrdinalIgnoreCase));
        bool canCancelNow = et.Offers.Any(o => o.PurchasedCount > 0 && string.Equals(o.DecreaseTradeFailures, "None", StringComparison.OrdinalIgnoreCase));
        string baseUpkeepTag = !tradeDisabled && DiplomacyNumbers.Upkeep(et.BaseUpkeepExact, et.BaseUpkeep).HasValue && et.BaseUpkeep > 0.01f ? $", RouteBaseUpkeep=`-{et.BaseUpkeep:0.0}/t`" : string.Empty;
        string buyAllLux = !tradeDisabled && et.IsLuxuryTradeAllowed && DiplomacyNumbers.Upkeep(et.BuyAllLuxuriesUpkeepExact, et.BuyAllLuxuriesUpkeep).HasValue ? $"-{et.BuyAllLuxuriesUpkeep:0.0}/t" : "--";
        string buyAllStrat = !tradeDisabled && et.IsStrategicTradeAllowed && DiplomacyNumbers.Upkeep(et.BuyAllStrategicsUpkeepExact, et.BuyAllStrategicsUpkeep).HasValue ? $"-{et.BuyAllStrategicsUpkeep:0.0}/t" : "--";
        string curUpkeepStr = DiplomacyNumbers.Upkeep(et.CurrentUpkeepExact, et.CurrentUpkeep).HasValue ? $"-{et.CurrentUpkeep:0.0}/t" : "unavailable";
        if (currentTrade)
        {
            var basis = DiplomacyNumbers.Upkeep(et.BaseUpkeepExact, et.BaseUpkeep);
            baseUpkeepTag = basis.HasValue ? $", RouteBaseUpkeep=`{DiplomacyNumbers.Forecast(basis)}`" : "";
            buyAllLux = !tradeDisabled && et.IsLuxuryTradeAllowed
                ? DiplomacyNumbers.Forecast(DiplomacyNumbers.Upkeep(et.BuyAllLuxuriesUpkeepExact, et.BuyAllLuxuriesUpkeep)) : "--";
            buyAllStrat = !tradeDisabled && et.IsStrategicTradeAllowed
                ? DiplomacyNumbers.Forecast(DiplomacyNumbers.Upkeep(et.BuyAllStrategicsUpkeepExact, et.BuyAllStrategicsUpkeep)) : "--";
            curUpkeepStr = DiplomacyNumbers.Forecast(currentPrice);
        }

        string upkeepSignNote = currentTrade && increase.HasValue && currentPrice.HasValue
            ? " (negative = cost, shown positive in trade tab. A positive delta means higher expense)"
            : currentPrice is > 0m ? " (outflow; shown positive in trade tab)" : string.Empty;
        sb.AppendLine($"- **External Trade Link**: TradeTier=`{tradeTierTag}`, Road=`{et.RoadStatus}`, LinkFlags=`{et.TradeFailureFlags}`, CanBuyNow=`{canBuyNow}`, CanCancelNow=`{canCancelNow}`, LuxuryAllowed=`{et.IsLuxuryTradeAllowed}` (BuyAllUpkeep=`{buyAllLux}`), StrategicAllowed=`{et.IsStrategicTradeAllowed}` (BuyAllUpkeep=`{buyAllStrat}`), CurrentUpkeep=`{curUpkeepStr}`{upkeepSignNote}{baseUpkeepTag}{forecastHeader}");
        string crisisLine = FormatTradeCrisisRuleLine(r.OtherEmpireIndex, et);
        if (!string.IsNullOrEmpty(crisisLine))
            sb.AppendLine(crisisLine);
        if (et.Offers.Count > 0)
            sb.AppendLine("  - *Trade Quirks*: Reducing/cancelling licenses grants 0% refund (B12). Category buy-all triggers engine payout bug B1 on >=2 resources or vassal sellers — prefer per-resource trade_buy. Buy-all trade logs emit DiplomaticParameter=65: category trade (engine log parameter unavailable — B1).");

        bool market=ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19);
        bool linkInterrupted = et.RoadStatus is "Suspended" or "Destroyed";
        var boughtOffers = et.Offers.Where(o => o.PurchasedCount > 0).ToList();
        if (boughtOffers.Count > 0)
        {
            string boughtList = string.Join(", ", boughtOffers.Select(o =>
            {
                string title = OfficialEnglishLocalization.ResolveOfficialTitle(o.ResourceName, o.LocalizedName) ?? o.ResourceName;
                string shortTag = market ? LicenseSourceFlags(o) :
                    o.Received() < o.PurchasedCount || o.PurchasedCount > o.AvailableCount
                    ? $" [{DeliveryText(view, o)}]" : string.Empty;
                return $"{title}(`{o.ResourceType}`) x{o.PurchasedCount}{shortTag}";
            }));
            string typeWord = boughtOffers.Count == 1 ? "type" : "types";
            bool measuredDelivery = boughtOffers.All(o => o.Received().HasValue);
            bool legacyEstimate = !measuredDelivery && !ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 16);
            int deliveredTypeCount = boughtOffers.Count(o => legacyEstimate ? o.AvailableCount > 0 : o.Received() > 0);
            int zeroDeliveredTypeCount = boughtOffers.Count - deliveredTypeCount;
            string typeBreakdown = linkInterrupted
                ? $"{boughtOffers.Count} distinct {typeWord}, road {et.RoadStatus} — licenses do not imply delivery"
                : legacyEstimate && zeroDeliveredTypeCount > 0
                ? $"{boughtOffers.Count} distinct {typeWord} [legacy estimate · `{deliveredTypeCount}` actively delivered & billed, `{zeroDeliveredTypeCount}` zero-delivered at `0.0/t` upkeep]"
                : measuredDelivery && zeroDeliveredTypeCount > 0
                ? $"{boughtOffers.Count} distinct {typeWord} [`{deliveredTypeCount}` delivered, `{zeroDeliveredTypeCount}` zero-delivered]"
                : $"{boughtOffers.Count} distinct {typeWord}";
            string status = linkInterrupted ? "Interrupted " : market ? "" : "Active ";
            sb.AppendLine($"  - **{status}Purchased Licenses ({boughtOffers.Sum(o => o.PurchasedCount)} total copies across {typeBreakdown}, Total Link Upkeep=`{curUpkeepStr}`)**: {boughtList} — to reduce a license use `op=reduce` with one resource and the TOTAL to keep. Use `count=0` to end it.");
        }

        var sharedOffers = et.Offers.Where(o => o.SharedDelivery().HasValue).ToList();
        if (sharedOffers.Count > 0)
        {
            string sharedList = string.Join(", ", sharedOffers.Select(o =>
            {
                string title = OfficialEnglishLocalization.ResolveOfficialTitle(o.ResourceName, o.LocalizedName) ?? o.ResourceName;
                var sd = o.SharedDelivery()!.Value;
                return $"{title}(`{o.ResourceType}`) `{sd.Delivered}/{sd.Expected}`{LicenseSourceFlags(o)}";
            }));
            sb.AppendLine($"  - **Shared Resource Exchanges ({sharedOffers.Count} type(s))**: {sharedList}");
        }

        string offlineWarScoreHint = view.Meta is { EmpireIndex: >= 0 } meta
            ? FormatOfflineWarScoreDetailHint(meta.EmpireIndex, r)
            : string.Empty;
        if (offlineWarScoreHint.Length > 0)
            sb.AppendLine(offlineWarScoreHint);

        if (et.Offers.Count == 0) return;

        var exportOnlyOffers = new List<TradedResourceOfferDto>();
        var activeRows = new List<TradedResourceOfferDto>(et.Offers.Count);
        foreach (var o in et.Offers)
        {
            if (currentTrade && o.AvailableCount == 0 && o.PurchasedCount == 0 && o.SharedCount == 0 &&
                !o.SharedDelivery().HasValue && o.OtherPurchasedCount > 0)
                exportOnlyOffers.Add(o);
            else
                activeRows.Add(o);
        }

        if (activeRows.Count > 0 && !emittedTradeLegend)
        {
            if (market)
                sb.AppendLine("  - *Trade Columns Legend* • `Avail` = partner supply, `Bought` = licenses, `Affordable` = additional copies in this quote (treasury-only count; ignores BuyFlags). A negative count means `Bought > Avail`. Check the receipt for frozen, short or leeched copies.");
            else
                sb.AppendLine("  - *Trade Columns Legend*: `Avail` = partner's current total exportable copies (`PartnerSupply`); `Bought` = active licenses you already hold from this partner (if partner supply later drops, e.g. from lost extractors or dropped Merchant re-exports, `Bought` may exceed `Avail` with `NoMoreResourcesToBuy`/`NoExtractor`; additional purchasable copies = `max(0, Avail - Bought)`; `Affordable` = treasury-only count; ignores BuyFlags; negative `Affordable` = short-supplied deficit where `Bought > Avail`).");
            emittedTradeLegend = true;
        }

        bool live0620 = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);
        bool bridgePopulatedResourceEffects = live0620 || view.Economy?.Resources?.Any(er => er?.EffectLines is { Count: > 0 }) == true;
        foreach (var o in activeRows)
        {
            string normId = OfficialEnglishLocalization.NormalizeInternalResourceId(o.ResourceName);
            string oName = OfficialEnglishLocalization.FormatDefinitionLabel(
                OfficialEnglishLocalization.ResolveOfficialTitle(o.ResourceName, o.LocalizedName), normId);
            string kind = o.IsStrategic ? "Strat" : "Lux";
            var ledgerRows = view.Economy?.Resources?.Where(er => ResourceLedger.Visible(view, er) &&
                er.Name == o.ResourceName && (string.IsNullOrWhiteSpace(er.MapResourceName) ||
                er.MapResourceName == o.ResourceType)).Take(2).ToList();
            var ownResAccess = ledgerRows?.Count == 1 ? ledgerRows[0] : null;
            string? resFx = !o.IsStrategic && seenLuxuryBonusResourceIds.Add(normId)
                ? (ownResAccess != null
                    ? ResolveCompactLuxuryEffect(ownResAccess, bridgePopulatedResourceEffects, allowLegacyDb: !live0620)
                    : (live0620 ? null : ResolveCompactLuxuryEffect(normId, o.ResourceType, allowLegacyDb: true)))
                : null;
            string accessTag = ResourceLedger.Revealed(ownResAccess) &&
                seenEmpireResourceAccessIds.Add(ownResAccess!.Name.Trim())
                ? $" [ResourceId={ownResAccess.Name}, EmpireTotalAccess={ResourceLedger.Total(ownResAccess)}]" : "";
            string fxPart = o.IsStrategic
                ? $" | Strategic Access (`{o.ResourceName}`)" + accessTag
                : ((!string.IsNullOrWhiteSpace(resFx) ? $" | Per-Copy Bonus: {resFx}" : string.Empty) + accessTag);
            string upkeepPreviewPart = FormatOfferUpkeepPreview(
                view, et, o, currentTrade, hasExactForecast, saneInc, saneDec,
                increase, decrease, currentPrice, hoistedAddForecast, hoistedDropForecast);
            bool hasSharedDelivery = o.SharedDelivery().HasValue;
            string shortSupplyRowTag = o.PurchasedCount <= 0 || hasSharedDelivery ? "" :
                market ? $"{LicenseSourceFlags(o)} [{DeliveryText(view, o)}]" :
                (o.PurchasedCount > o.AvailableCount || o.Received() < o.PurchasedCount) && !linkInterrupted
                    ? $" [**SHORT-SUPPLIED: {DeliveryText(view, o)}**]"
                    : $" [{DeliveryText(view, o)}]";
            string sharedDeliveryTag = hasSharedDelivery ? $" [{DeliveryText(view, o)}]" : "";
            bool buyFlagBlocked = o.AffordableCount > 0 &&
                !string.IsNullOrWhiteSpace(o.IncreaseTradeFailures) &&
                !string.Equals(o.IncreaseTradeFailures.Trim(), "None", StringComparison.OrdinalIgnoreCase);
            string affordableNote = !market && o.AffordableCount < 0
                ? " (short-supplied deficit)"
                : (buyFlagBlocked ? " (blocked by BuyFlags)" : string.Empty);
            sb.AppendLine($"  - Trade `{o.ResourceType}` {oName} [{kind}]: Avail=`{o.AvailableCount}`, Bought=`{o.PurchasedCount}`{shortSupplyRowTag}, Shared=`{o.SharedCount}`{sharedDeliveryTag}, Affordable=`{o.AffordableCount}`{affordableNote}{ZeroSetupNote(view,r.OtherEmpireIndex,et,o)}, PurchaseCost=`{DiplomacyNumbers.UnitPrice(o)}` Money (one-time) per copy{upkeepPreviewPart} | BuyFlags=`{o.IncreaseTradeFailures}`, CancelFlags=`{o.DecreaseTradeFailures}`{fxPart}");
        }

        if (exportOnlyOffers.Count > 0)
        {
            string exports = string.Join(", ", exportOnlyOffers.Select(o =>
            {
                string title = OfficialEnglishLocalization.ResolveOfficialTitle(o.ResourceName, o.LocalizedName) ?? o.ResourceName;
                return $"{title} (`{o.ResourceType}`) x{o.OtherPurchasedCount}";
            }));
            sb.AppendLine($"  - **Partner Imports From You (`Avail=0`, `Bought=0`, `OtherPurchasedCount > 0`)**: {exports}");
        }
    }

    /// <summary>
    /// Explains hardcoded engine log parameter <c>65</c> written by <c>OrderBuyAllTradeResourceAccesses</c>
    /// on <c>ResourceTrade</c> log entries without mapping <c>65</c> to a <c>ResourceType</c> enum.
    /// </summary>
    public static string? FormatBuyAllTradeLogParameterNote(string? logEntryType, int? diplomaticParameter, string? diplomaticParameterName = null)
    {
        if (diplomaticParameter != 65 || !string.IsNullOrWhiteSpace(diplomaticParameterName))
            return null;
        if (!string.Equals(logEntryType?.Trim(), "ResourceTrade", StringComparison.OrdinalIgnoreCase))
            return null;
        return "category trade (engine log parameter unavailable — B1)";
    }

    public static string FormatOfflineWarScoreDetailHint(int viewerSeat, MajorDiplomaticRelationDto? r)
    {
        if (r == null || viewerSeat < 0 || r.OtherEmpireIndex < 0)
            return string.Empty;
        bool atWar = r.IsAtWar == true || string.Equals(r.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase);
        if (!atWar || !string.Equals(r.WarScoreStatus, "Direct", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        return $"- *War Score breakdown (live-only)*: offline snapshots omit itemized war-score buckets (`diplomacy:{r.OtherEmpireIndex}:warscore` is live-only); call `POST /api/v1/empires/{viewerSeat}/diplomacy-details` with `Kind=\"warscore\"` live.";
    }

    public static string FormatDiplomaticMoneyClause(
        DiplomaticActionOptionDto action,
        MajorDiplomaticRelationDto? relation = null,
        bool quoted = false,
        string separator = ",",
        EmpireCompleteHumanView? view = null)
    {
        if(action.Action=="AcceptDemands" && relation!=null &&
            IncludesIncomingConversion(view,relation.OtherEmpireIndex))
            return AcceptanceWarning(view,relation.OtherEmpireIndex)+separator;
        string amount = DiplomaticMoney(action);
        if (!string.Equals(amount, "unknown", StringComparison.Ordinal))
            return quoted ? $"Money=`{amount}`{separator}" : $"Money={amount}{separator}";
        if (IsCashTransferDiplomaticAction(action.Action, relation, view))
            return quoted ? $"Money=`unknown`{separator}" : $"Money=unknown{separator}";
        return string.Empty;
    }

    private static bool IsCashTransferDiplomaticAction(
        string? action,
        MajorDiplomaticRelationDto? relation,
        EmpireCompleteHumanView? view = null)
    {
        if (string.IsNullOrWhiteSpace(action)) return false;
        string a = action.Trim();
        if (string.Equals(a, "ProposeGift", StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.Equals(a, "AcceptDemands", StringComparison.OrdinalIgnoreCase))
        {
            if (relation == null) return true;
            if (view != null)
            {
                if (DemandBundle.Payment(view, relation.OtherEmpireIndex) is { } pay)
                    return pay.MoneyDueOnAcceptance > 0m;
                int me = view.Meta.EmpireIndex;
                int other = relation.OtherEmpireIndex;
                var incoming = ViewerDemandRows(view, other)
                    .Where(d => d.InitiatorEmpireIndex == other && d.TargetEmpireIndex == me)
                    .ToList();
                if (incoming.Count > 0)
                {
                    return incoming.Any(d =>
                        string.Equals(d.TargetGainType, "Money", StringComparison.OrdinalIgnoreCase) ||
                        d.MoneyValueExact is > 0m ||
                        d.MoneyValue is > 0f);
                }
                return false;
            }
            return true;
        }
        if (string.Equals(a, "SignAgreement", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "CounterAgreement", StringComparison.OrdinalIgnoreCase))
        {
            return relation?.PendingAgreementProposition != null &&
                string.Equals(relation.PendingAgreementProposition.Status, "Countered", StringComparison.OrdinalIgnoreCase);
        }
        if (string.Equals(a, "SignTreaty", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "CounterTreaty", StringComparison.OrdinalIgnoreCase))
        {
            return relation?.PendingTreatyPropositions?.Any(p =>
                p != null && string.Equals(p.PropositionStatus, "Countered", StringComparison.OrdinalIgnoreCase)) == true;
        }
        return false;
    }

    internal static string FormatPatronageGroupsInline(MinorFactionRelationDto mf)
    {
        if (mf.PatronageGroups == null || mf.PatronageGroups.Count == 0) return string.Empty;
        var items = new List<string>(mf.PatronageGroups.Count);
        foreach (var group in mf.PatronageGroups)
        {
            string criteria = group.Level == 0 ? "base" : GroupThreshold(group);
            if (criteria.Length > 0)
                items.Add($"L{group.Level} ({criteria})" + (group.Treaties.Count > 0 ? $" [{string.Join(", ", group.Treaties)}]" : ""));
        }
        return string.Join(", ", items);
    }

    internal static string? AppendHoistedMinorPatronageHeader(StringBuilder sb, EmpireCompleteHumanView view)
    {
        var settled = view.Diplomacy.KnownMinorFactions.Where(mf => !IsCitylessRebelMinor(mf) && !IsNoCityLegacyBlockedMinor(mf)).ToList();
        if (settled.Count == 0) return null;
        sb.AppendLine(FormatMinorLifecycleRuleLine());
        if (DiplomacyNumbers.Read(view.Economy?.InfluenceStockExact, view.Economy?.InfluenceStock, true) is decimal inf)
            sb.AppendLine($"- YourInfluenceStock=`{inf:0.0###########################}` Inf");
        var groupCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var mf in settled)
        {
            string g = FormatPatronageGroupsInline(mf);
            if (g.Length > 0)
                groupCounts[g] = groupCounts.TryGetValue(g, out int c) ? c + 1 : 1;
        }
        string? sharedGroups = groupCounts
            .Where(kv => kv.Value >= 2)
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Key)
            .FirstOrDefault();
        if (!string.IsNullOrEmpty(sharedGroups))
            sb.AppendLine($"- **Shared Patronage Levels** (applies to minors below unless overridden): {sharedGroups}");
        return sharedGroups;
    }

    public static string FormatCompactEmbeddedMinorSummary(MinorFactionRelationDto mf)
    {
        if (IsCitylessRebelMinor(mf)) return string.Empty;
        if (IsNoCityLegacyBlockedMinor(mf))
        {
            var noCityParts = new List<string>(4) { "Actionability=`NONE (NoCity — new orders blocked)`" };
            if (DiplomacyNumbers.Read(mf.MyPatronageStockExact, mf.MyPatronageStock, true) is decimal st && st > 0m)
                noCityParts.Add($"SurvivingStock=`{st.ToString("G29", CultureInfo.InvariantCulture)}`");
            if (mf.PatronageLevelApplied >= 0)
                noCityParts.Add($"Applied=`L{mf.PatronageLevelApplied}`");
            if (mf.EnactedTreaties is { Count: > 0 })
                noCityParts.Add($"ActiveTreaties=[{string.Join(", ", mf.EnactedTreaties)}]");
            else if (mf.EnactedTreatiesCount > 0)
                noCityParts.Add($"ActiveTreatiesCount=`{mf.EnactedTreatiesCount}`");
            return $"  - *Overview*: {string.Join(" | ", noCityParts)}";
        }
        var parts = new List<string>(6);
        parts.Add($"Invest(M/I)=`L{mf.MoneyInvestmentLevel?.ToString() ?? "?"}/L{mf.InfluenceInvestmentLevel?.ToString() ?? "?"}`");
        if (mf.PatronageLevelApplied >= 0)
        {
            string next = NextPatronageLevel(mf);
            parts.Add($"Applied=`L{mf.PatronageLevelApplied}`" + (next.Length > 0 ? $" ({next})" : ""));
        }
        if (mf.EnactedTreatiesKnown && mf.EnactedTreaties is { Count: > 0 })
            parts.Add("Active treaties=[" + string.Join(", ", mf.EnactedTreaties) + "]");
        else if (mf.EnactedTreatiesCount > 0)
            parts.Add($"EnactedTreaties={mf.EnactedTreatiesCount}");
        string? patrons = FormatKnownPatronsPart(mf);
        if (!string.IsNullOrEmpty(patrons)) parts.Add(patrons);
        if (mf.ExternalTrade?.Offers is { Count: > 0 } offers)
        {
            int bought = offers.Count(o => o.PurchasedCount > 0);
            parts.Add($"MinorTrade=`{offers.Count}` offers (Bought=`{bought}`, {TradeOfferCounts(offers)})");
        }
        return parts.Count > 0 ? $"  - *Overview*: {string.Join(" | ", parts)}" : string.Empty;
    }

    private static bool CanAddOneLicense(TradedResourceOfferDto row)=>
        row.PurchasedCount is >=0 and <int.MaxValue && TradeSelection.CanAdjust(row,row.PurchasedCount+1);

    private static string TradeOfferCounts(List<TradedResourceOfferDto> offers,bool current=true)
    {
        int supplied=offers.Count(o=>o.PurchasedCount>=0 && o.AvailableCount>o.PurchasedCount);
        // Counts refer to independent single-copy choices at this balance.
        // No claim that one can buy the entire basket for this price.
        string line=$"TypesWithExtraSupply=`{supplied}`";
        return current?line+$", TypesYouCanBuyNow=`{offers.Count(CanAddOneLicense)}` (one more copy, separately)":line;
    }

    private static void AppendCompactOverviewExternalTradeSummary(
        StringBuilder sb,
        EmpireCompleteHumanView view,
        MajorDiplomaticRelationDto r)
    {
        var et = r.ExternalTrade!;
        bool tradeDisabled = IsTradeLinkDisabled(et);
        bool currentTrade = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 16);
        decimal? increase = tradeDisabled ? null : DiplomacyNumbers.Upkeep(et.IncreaseResourceUpkeepExact, et.IncreaseResourceUpkeep);
        decimal? decrease = tradeDisabled ? null : DiplomacyNumbers.Upkeep(et.DecreaseResourceUpkeepExact, et.DecreaseResourceUpkeep);
        decimal? currentPrice = DiplomacyNumbers.Upkeep(et.CurrentUpkeepExact, et.CurrentUpkeep);
        string curUpkeepStr = currentTrade
            ? DiplomacyNumbers.Forecast(currentPrice)
            : (currentPrice.HasValue ? $"-{et.CurrentUpkeep:0.0}/t" : "unavailable");

        string activeAgr = r.ActiveAgreements ?? string.Empty;
        string tradeTierTag = currentTrade
            ? $"{r.CurrentLevels?.Economical ?? "unknown"} (Lux={et.IsLuxuryTradeAllowed}, Strat={et.IsStrategicTradeAllowed})"
            : (et.IsStrategicTradeAllowed || activeAgr.Contains("FreeTrade", StringComparison.OrdinalIgnoreCase) ||
               activeAgr.Contains("AllResourceTrade", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(r.DiplomaticState, "Alliance", StringComparison.OrdinalIgnoreCase)
                ? "AllResource/FreeTrade"
                : (et.IsLuxuryTradeAllowed ? "LuxuryTrade" : "NoTrade"));

        bool canBuyNow = currentTrade
            ? et.Offers.Any(CanAddOneLicense)
            : et.Offers.Any(o => o.AvailableCount > o.PurchasedCount && string.Equals(o.IncreaseTradeFailures, "None", StringComparison.OrdinalIgnoreCase));
        bool canCancelNow = et.Offers.Any(o => o.PurchasedCount > 0 && string.Equals(o.DecreaseTradeFailures, "None", StringComparison.OrdinalIgnoreCase));

        var boughtOffers = et.Offers.Where(o => o.PurchasedCount > 0).ToList();
        var sharedOffers = et.Offers.Where(o => o.SharedDelivery().HasValue).ToList();
        int exportOnly = et.Offers.Count(o => o.AvailableCount == 0 && o.PurchasedCount == 0 && o.SharedCount == 0 &&
            !o.SharedDelivery().HasValue && o.OtherPurchasedCount > 0);
        string offerCounts=TradeOfferCounts(et.Offers,currentTrade);

        string forecastPart = string.Empty;
        if (!tradeDisabled && (increase.HasValue || decrease.HasValue))
        {
            string addDelta = increase.HasValue && currentPrice.HasValue && et.Offers.Any(o => o.PurchasedCount == 0 && o.AvailableCount > 0)
                ? $" (`{(increase.Value - currentPrice.Value).ToString("+0.############################;-0.############################;0", CultureInfo.InvariantCulture)}/t` vs current)"
                : string.Empty;
            string incStr = currentTrade ? DiplomacyNumbers.Forecast(increase) : (increase.HasValue ? $"-{et.IncreaseResourceUpkeep:0.0}/t" : "--");
            string decStr = currentTrade ? DiplomacyNumbers.Forecast(decrease) : (decrease.HasValue ? $"-{et.DecreaseResourceUpkeep:0.0}/t" : "--");
            string dropClause = currentTrade && boughtOffers.Any(o => o.Received() > 0) && decrease.HasValue
                ? $", LinkUpkeepAfterRemovingType=`{decStr}`"
                : $", DropTypeLinkUpkeep=`{decStr}`";
            forecastPart = $", NextNewTypeLinkUpkeep=`{incStr}`{addDelta}{dropClause}";
        }

        string countSummary = $"Offers=`{et.Offers.Count}` (Bought=`{boughtOffers.Count}` types/{boughtOffers.Sum(o => o.PurchasedCount)} copies, {offerCounts}" +
            (sharedOffers.Count > 0 ? $", Shared=`{sharedOffers.Count}`" : string.Empty) +
            (exportOnly > 0 ? $", ExportsToPartner=`{exportOnly}`" : string.Empty) + ")";
        string upkeepSignNote = currentTrade && increase.HasValue && currentPrice.HasValue
            ? " (negative = cost, shown positive in trade tab. A positive delta means higher expense)"
            : currentPrice is > 0m ? " (outflow; shown positive in trade tab)" : string.Empty;
        sb.AppendLine($"- **External Trade Summary**: Tier=`{tradeTierTag}`, Road=`{et.RoadStatus}`, LinkFlags=`{et.TradeFailureFlags}`, CanBuyNow=`{canBuyNow}`, CanCancelNow=`{canCancelNow}`, CurrentUpkeep=`{curUpkeepStr}`{upkeepSignNote}{forecastPart} | {countSummary} — full table: `view_panel(tab=\"trade\", targetId=\"{r.OtherEmpireIndex}\")` or `view_panel(tab=\"diplomacy\", targetId=\"{r.OtherEmpireIndex}\")`");

        string crisisLine = FormatTradeCrisisRuleLine(r.OtherEmpireIndex, et);
        if (!string.IsNullOrEmpty(crisisLine))
            sb.AppendLine(crisisLine);
        if (boughtOffers.Count > 0)
        {
            bool market = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 19);
            string boughtList = string.Join(", ", boughtOffers.Select(o =>
            {
                string title = OfficialEnglishLocalization.ResolveOfficialTitle(o.ResourceName, o.LocalizedName) ?? o.ResourceName;
                string flag = market ? LicenseSourceFlags(o) :
                    (o.Received() < o.PurchasedCount || o.PurchasedCount > o.AvailableCount ? $" [{DeliveryText(view, o)}]" : string.Empty);
                return $"{title}(`{o.ResourceType}`) x{o.PurchasedCount}{flag}";
            }));
            sb.AppendLine($"  - **Purchased Licenses**: {boughtList}");
        }
        if (sharedOffers.Count > 0)
        {
            string sharedList = string.Join(", ", sharedOffers.Select(o =>
            {
                string title = OfficialEnglishLocalization.ResolveOfficialTitle(o.ResourceName, o.LocalizedName) ?? o.ResourceName;
                var sd = o.SharedDelivery()!.Value;
                return $"{title}(`{o.ResourceType}`) `{sd.Delivered}/{sd.Expected}`{LicenseSourceFlags(o)}";
            }));
            sb.AppendLine($"  - **Shared Exchanges**: {sharedList}");
        }
        string offlineWarScoreHint = view.Meta is { EmpireIndex: >= 0 } meta
            ? FormatOfflineWarScoreDetailHint(meta.EmpireIndex, r)
            : string.Empty;
        if (offlineWarScoreHint.Length > 0)
            sb.AppendLine(offlineWarScoreHint);
    }
}
