using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static readonly Regex WonderAnyMarkupTagRegex = new(
        @"</?[A-Za-z][A-Za-z0-9_-]*(?:=[^>\r\n]*)?\s*/?>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex WonderTerrainTypePrefixRegex = new(
        @"\bTerrainType_(?=[A-Za-z])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex WonderFlavorParenRegex = new(
        @"\s*\(([^()]*)\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsWonderHiddenOrMasked(ArtificialWonderDto? w)
    {
        if (w == null || string.IsNullOrWhiteSpace(w.DefinitionName)) return true;
        if (w.DefinitionName.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ||
            w.DefinitionName.Equals("Hidden", StringComparison.OrdinalIgnoreCase) ||
            w.DefinitionName.StartsWith("Hidden_", StringComparison.OrdinalIgnoreCase))
            return true;
        return string.Equals(w.Status, "Hidden", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(w.Status, "Masked", StringComparison.OrdinalIgnoreCase);
    }

    public static string? ResolveWonderEffectDescription(
        ArtificialWonderDto? w,
        int maxChars,
        bool stripFlavorParentheticals = false,
        bool bridgePopulatedAny = false,
        bool allowLegacyDb = true)
    {
        if (w == null || IsWonderHiddenOrMasked(w))
            return null;
        if (w.EffectLines is { Count: > 0 })
        {
            var lines = w.EffectLines
                .Where(l => !OfficialEnglishLocalization.IsInternalBookkeepingFormulaLine(l))
                .Select(CleanWonderMarkup)
                .Select(s => stripFlavorParentheticals ? StripWonderFlavorParentheticals(s) : s)
                .Select(OfficialEnglishLocalization.CleanRedundantDistrictYieldEcho)
                .Where(s => s.Length > 0);
            string joined = string.Join(", ", lines);
            return string.IsNullOrWhiteSpace(joined) ? null : joined;
        }
        if (bridgePopulatedAny)
            return null;
        string raw = CleanWonderMarkup(allowLegacyDb
            ? OfficialEnglishLocalization.ResolveOfficialDescription(
                w.DefinitionName,
                maxChars,
                includeFlavorLore: !stripFlavorParentheticals)
            : OfficialEnglishLocalization.ResolveOfficialLocalizationText(
                w.DefinitionName,
                maxChars,
                includeWonderExotics: true));
        return stripFlavorParentheticals ? StripWonderFlavorParentheticals(raw) : raw;
    }

    public static string CleanWonderMarkup(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string cleaned = LateTelemetryInlineSummaries.CleanNativeMarkup(raw);
        cleaned = WonderAnyMarkupTagRegex.Replace(cleaned, string.Empty);
        return Regex.Replace(cleaned, @"\s+", " ").Trim();
    }

    public static string HumanizeWonderTerrainTokens(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return WonderTerrainTypePrefixRegex.Replace(text, string.Empty);
    }

    public static string StripWonderFlavorParentheticals(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        string stripped = WonderFlavorParenRegex.Replace(text, m =>
        {
            string inner = m.Groups[1].Value.Trim();
            if (inner.Length == 0) return string.Empty;
            bool hasMechanics = inner.IndexOfAny(new[] { '0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '+', '%', '=' }) >= 0 ||
                inner.Contains("Extension_", StringComparison.OrdinalIgnoreCase) ||
                inner.Contains("Technology_", StringComparison.OrdinalIgnoreCase) ||
                inner.Contains("Civics_", StringComparison.OrdinalIgnoreCase) ||
                inner.Contains("Effect_", StringComparison.OrdinalIgnoreCase);
            if (hasMechanics) return m.Value;
            int wordCount = inner.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            return wordCount >= 4 ? string.Empty : m.Value;
        });
        return Regex.Replace(stripped, @"\s+", " ").Trim().TrimEnd(';', ',');
    }

    private static string StripDuplicateClaimAnyFromDiag(string diagTag, string? globalAny)
    {
        if (string.IsNullOrEmpty(diagTag) || string.IsNullOrWhiteSpace(globalAny)) return diagTag;
        string prefix = diagTag.StartsWith(" | ", StringComparison.Ordinal) ? " | " : string.Empty;
        string body = prefix.Length > 0 ? diagTag[prefix.Length..] : diagTag;
        string dupToken = $"ClaimAny=LOCKED(`{globalAny}`)";
        var parts = body.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !string.Equals(p.Trim(), dupToken, StringComparison.Ordinal))
            .ToList();
        return parts.Count == 0 ? string.Empty : prefix + string.Join(", ", parts);
    }

    private static readonly HashSet<string> DanglingWonderTailWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "and", "at", "by", "for", "from", "in", "of", "on", "or", "per", "the", "to", "with"
    };

    public static string TruncateWonderTextAtWordBoundary(string text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxChars) return text;
        int limit = Math.Max(1, maxChars - 3);
        int minCut = Math.Max(1, limit / 2);
        int scanStart = Math.Min(limit, text.Length - 1);
        int cut = -1;
        // Prefer clean clause boundaries ('; ' or ', ') before falling back to sentence/word boundaries,
        // avoiding mid-clause fragments like "+1..." or "on...".
        for (int i = scanStart; i >= minCut; i--)
        {
            char ch = text[i];
            if ((ch == ';' || ch == ',') && (i + 1 >= text.Length || text[i + 1] == ' '))
            {
                cut = i;
                break;
            }
        }
        if (cut < 0)
        {
            for (int i = scanStart; i >= minCut; i--)
            {
                char ch = text[i];
                if (ch == ' ' || (ch == '.' && (i + 1 >= text.Length || text[i + 1] == ' ')))
                {
                    cut = i;
                    break;
                }
            }
        }
        string slice = (cut > 0 ? text[..cut] : text[..limit]).TrimEnd(' ', ',', ';', ':', '-', '.');
        if (cut > 0 && text[cut] == ' ')
        {
            while (slice.Length > 0)
            {
                int prevSpace = slice.LastIndexOf(' ');
                if (prevSpace <= 0) break;
                string tail = slice[(prevSpace + 1)..];
                bool hardDangling = tail.Length > 0 && (tail[0] is '+' or '-' or '×' or '*' or '/' or '=' || char.IsDigit(tail[0]));
                if (!hardDangling && (prevSpace < minCut || !DanglingWonderTailWords.Contains(tail))) break;
                slice = slice[..prevSpace].TrimEnd(' ', ',', ';', ':', '-', '.');
            }
        }
        if (string.IsNullOrEmpty(slice)) slice = text[..limit].TrimEnd(' ', ',', ';', ':', '-', '.');
        return slice + "...";
    }

    private static string RenderWondersPanel(EmpireCompleteHumanView view)
    {
        var wp = view.WondersAndProjects;
        var sb = new StringBuilder(4096);
        // Batch 2 (P0-B) capability gate: engine-truth rendering only when the attached Bridge populates the
        // new wonder/EWC fields (>=0.6.1 or DTO evidence); legacy/archived views keep the Batch 1 wording.
        bool engineWonderFields = SupportsWonderEngineFields(view);
        var ownBlockingWonder = wp.ArtificialWonders.FirstOrDefault(w =>
            w.ClaimedByEmpireIndex == view.Meta.EmpireIndex &&
            !string.Equals(w.Status, "Built", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(w.Status, "Destroyed", StringComparison.OrdinalIgnoreCase));
        var claimPrice = ClaimThreshold(wp);
        var influence = BalanceReading.Influence(view.Economy);
        bool? enoughInfForClaim = claimPrice.HasValue && influence.HasValue ? influence >= claimPrice : null;
        // v0.6.5 (P1-7/RND-002): report the TRUE claimable total even when the extractor list is capped.
        int claimableNowCount = V065RenderFacts.ResolveTotalCount(wp.ClaimableWondersTotalCount, wp.ArtificialWonders.Count(w => w.CanClaimNow));
        bool engineReportsNotEnoughStock =
            (!string.IsNullOrWhiteSpace(wp.ClaimAnyWonderFailures) &&
             wp.ClaimAnyWonderFailures.Contains("NotEnoughWonderCulturalStock", StringComparison.OrdinalIgnoreCase)) ||
            (claimableNowCount == 0 && wp.ArtificialWonders.Any(w =>
                w.ClaimedByEmpireIndex is not >=0 && !w.CanClaimNow &&
                !string.IsNullOrWhiteSpace(w.ClaimFailureFlags) &&
                w.ClaimFailureFlags.Contains("NotEnoughWonderCulturalStock", StringComparison.OrdinalIgnoreCase)));
        bool? effectiveEnoughInf = engineReportsNotEnoughStock ? false : enoughInfForClaim;
        string claimStatusTag = ownBlockingWonder != null
            ? $"ClaimableNow=0 — New Claims Blocked by Your Own Unfinished Wonder: {OfficialEnglishLocalization.FormatDefinitionLabel(ownBlockingWonder.LocalizedName, ownBlockingWonder.DefinitionName)} (`{ownBlockingWonder.Status}`)"
            : !effectiveEnoughInf.HasValue ? $"ClaimableNow={claimableNowCount} | Influence comparison unavailable"
            : (effectiveEnoughInf == false
                ? $"ClaimableNow={claimableNowCount} | `NotEnoughWonderCulturalStock` = needs `{WonderPrice(claimPrice)}` Influence"
                : (claimableNowCount > 0
                    ? $"ClaimableNow={claimableNowCount}, Influence sufficient to claim an eligible Wonder"
                    : "ClaimableNow=0 — no Wonders currently claimable (all current/prior-Era Wonders already claimed (Claimed, InConstruction, or Built); future-Era Wonders era-locked)"));
        string costHdrLabel = claimableNowCount > 0
            ? $"Next Wonder Claim Cost=`{WonderPrice(claimPrice)}` Inf (shared empire-wide claim cost for ANY unclaimed wonder across all eras; escalates per wonder already claimed)"
            : $"Wonder Claim Threshold=`{WonderPrice(claimPrice)}` Inf (no claim currently purchasable) [shared empire-wide claim cost across all eras]";
        bool allWondersClaimed = claimableNowCount == 0 &&
            !string.IsNullOrWhiteSpace(wp.ClaimAnyWonderFailures) &&
            wp.ClaimAnyWonderFailures.Contains("AllArtificialWondersAlreadyClaimed", StringComparison.OrdinalIgnoreCase);
        bool headerHasClaimAnyLocked = HasEngineFlagText(wp.ClaimAnyWonderFailures);
        static string FormatWonderStatusCounts(List<ArtificialWonderDto> wonders)
        {
            int built = 0, inConstr = 0, claimedUnplaced = 0, unclaimed = 0;
            foreach (var w in wonders)
            {
                if (w == null || IsWonderHiddenOrMasked(w)) continue;
                if (string.Equals(w.Status, "Destroyed", StringComparison.OrdinalIgnoreCase)) continue;
                if (w.IsBuilt || string.Equals(w.Status, "Built", StringComparison.OrdinalIgnoreCase))
                    built++;
                else if (w.IsInConstruction || string.Equals(w.Status, "InConstruction", StringComparison.OrdinalIgnoreCase))
                    inConstr++;
                else if (w.ClaimedByEmpireIndex >= 0 || w.ClaimerEmpireIndex >= 0 ||
                         string.Equals(w.Status, "Claimed", StringComparison.OrdinalIgnoreCase))
                    claimedUnplaced++;
                else
                    unclaimed++;
            }
            return built + inConstr + claimedUnplaced + unclaimed == 0
                ? string.Empty
                : $"{built} Built / {inConstr} InConstruction / {claimedUnplaced} Claimed (unplaced) / {unclaimed} unclaimed";
        }
        string wonderCountsBreakdown = claimableNowCount == 0 ? FormatWonderStatusCounts(wp.ArtificialWonders) : string.Empty;
        if (allWondersClaimed)
        {
            string lockFlags = wp.ClaimAnyWonderFailures.Trim();
            sb.AppendLine("## Cultural Wonders, Shared Projects & Competitive Deeds");
            string breakdownSuffix = wonderCountsBreakdown.Length > 0 ? $" — {wonderCountsBreakdown}" : string.Empty;
            sb.AppendLine($"- All Artificial Wonders have been claimed (ClaimAny=LOCKED({lockFlags})){breakdownSuffix}");
        }
        else
        {
            // Batch 2 (P0-B): engine-global claim reason from L1 CanClaimAnyArtificialWonder (e.g. NoCity /
            // NotEnoughWonderCulturalStock / OtherArtificialWonderInConstruction / AllArtificialWondersAlreadyClaimed).
            if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17))
            {
                decimal? claimShortfall = claimPrice.HasValue && influence.HasValue && influence.Value < claimPrice.Value
                    ? claimPrice.Value - influence.Value : null;
                string shortfallPart = claimShortfall.HasValue ? $" (shortfall={WonderPrice(claimShortfall)} Inf)" : string.Empty;
                costHdrLabel="Wonder claim threshold " + WonderPrice(claimPrice) + shortfallPart;
                claimStatusTag=$"ClaimableNow={claimableNowCount}" + (engineReportsNotEnoughStock
                    ? (enoughInfForClaim == false
                        ? " | Current stock below this threshold"
                        : " | Engine reports NotEnoughWonderCulturalStock (engine claim check takes precedence over threshold reading)")
                    : enoughInfForClaim switch
                    {
                        true => " | Current stock covers this threshold",
                        false => " | Current stock below this threshold",
                        _ => " | Influence comparison unavailable"
                    });
            }
            if (headerHasClaimAnyLocked)
            {
                string claimAnyScopeNote = ownBlockingWonder != null
                    ? " (blocks claiming a 2nd Wonder only — does NOT block placing, funding, or unclaiming your active claimed Wonder below)"
                    : string.Empty;
                claimStatusTag += $" | ClaimAny=LOCKED(`{wp.ClaimAnyWonderFailures}`){claimAnyScopeNote}";
            }
            sb.AppendLine($"## Cultural Wonders, Shared Projects & Competitive Deeds ({costHdrLabel}, Your Influence Stock=`{WonderPrice(influence, "0.0##")}` | {claimStatusTag})");
            if (wonderCountsBreakdown.Length > 0)
                sb.AppendLine($"- Wonder status breakdown: {wonderCountsBreakdown}");
        }
        if (WonderRelease(view) is string release)sb.AppendLine(release);
        if (wp.ArtificialWonders.Any(x=>x!=null && CulturalWonderLookup.Listed(view,x.DefinitionName)))
            sb.AppendLine("- Inspect a listed Extension_ArtificialWonder_ ID with inspect_definition(definitionType=constructible, definitionName=<ID>). Check CanClaimNow separately.");
        if (ownBlockingWonder != null)
        {
            var ownEwc = wp.EmpireWideConstructions.FirstOrDefault(ew =>
                ew.EmpireIndex == view.Meta.EmpireIndex &&
                ew.Cost >= 0f &&
                string.Equals(ew.DefinitionName, ownBlockingWonder.DefinitionName, StringComparison.OrdinalIgnoreCase));
            int wW = Math.Max(1, view.Meta.WorldWidth);
            // v0.6.7 (C-H4): own rows prefer the canonical engine Invested amount; never mirror a stale
            // legacy InvestedResource pair into a fabricated progress reading.
            string siteProgress = ownEwc != null
                ? ConstructionDuration.ProjectProgress(ownEwc)
                : string.Empty;
            string siteNote = ownEwc != null && ownEwc.TileIndex >= 0
                ? $" @ `({ownEwc.TileIndex % wW},{ownEwc.TileIndex / wW})` (`{siteProgress}` Ind)"
                : (ownBlockingWonder.BuiltTileIndex > 0 ? $" @ `({ownBlockingWonder.BuiltTileIndex % wW},{ownBlockingWonder.BuiltTileIndex / wW})`" : string.Empty);
            string? partDef = ownEwc?.ParticipationDefinitionName;
            string funding = string.IsNullOrWhiteSpace(partDef) ? "Inspect the active project for its participation name" :
                $"An eligible city can fund it via `city_queue(cityId, op=\"shared\", item=\"{partDef}\")`";
            string nextStep = ownBlockingWonder.Status.Equals("InConstruction", StringComparison.OrdinalIgnoreCase)
                ? $"Already placed on map{siteNote}. Removing a participation row leaves the site in place. The claim slot reopens on completion. {funding}"
                : $"Choose a site in `map_city(cityId, previewItem=\"{ownBlockingWonder.DefinitionName}\")` and place it via `city_queue(cityId, op=\"start_shared\", item=\"{ownBlockingWonder.DefinitionName}\", x, y)`. Review the refreshed queue before funding";
            sb.AppendLine($"- **Your Active Claimed Wonder** (`OtherArtificialWonderAlreadyClaimed`/`OtherArtificialWonderInConstruction`, 1-per-empire cap; zero cooldown on completion): {OfficialEnglishLocalization.FormatDefinitionLabel(ownBlockingWonder.LocalizedName, ownBlockingWonder.DefinitionName)} (`Status={ownBlockingWonder.Status}`) — {nextStep.TrimEnd('.')}.");
            // Batch 2 (P0-B): real engine build progress / remaining turns / frozen / EWC failure flags.
            // (Engine-capable bridge only; legacy views keep their exact Batch 1 output.)
            if (engineWonderFields)
            {
                string ownWonderProgress = FormatWonderProgressTag(view, ownBlockingWonder);
                if (!string.IsNullOrEmpty(ownWonderProgress))
                    sb.AppendLine($"  - **Your Wonder Build Progress**: {ownWonderProgress.TrimStart(' ', '|')}");
                string ownWonderClaimDiag = FormatWonderClaimDiagnosticsTag(view, ownBlockingWonder);
                if (!string.IsNullOrEmpty(ownWonderClaimDiag))
                    sb.AppendLine($"  - **Your Wonder Claim/Unclaim Diagnostics**: {ownWonderClaimDiag.TrimStart(' ', '|')}");
            }
        }
        if (!allWondersClaimed)
        {
            if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17))
            {
                string stockNote = enoughInfForClaim switch
                {
                    true when !engineReportsNotEnoughStock => $"Claim with Influence Stock (shared empire-wide `WonderClaimInfluenceThreshold`=`{WonderPrice(claimPrice)}` Inf across all Eras).",
                    false => $"Current stock is below the shared claim threshold of {WonderPrice(claimPrice)} Influence.",
                    _ => "Check the current claim flags for each wonder."
                };
                sb.AppendLine($"- *Engine Rule*: {stockNote} Base completion Fame is awarded on first completion; check claim/release flags, placement sites, and fund placed projects via `city_queue(cityId, op=\"shared\", item=\"<ParticipationDefName>\")`.");
            }
            else
            {
                string stockRulePart = !effectiveEnoughInf.HasValue
                    ? "Check current eligibility on the individual wonder."
                    : effectiveEnoughInf.Value
                    ? $"Cultural Wonders are claimed directly with your **Influence Stock** — `WonderClaimInfluenceThreshold` (`{WonderPrice(claimPrice)}` Inf) is a **single shared empire-wide claim price identical for EVERY unclaimed Cultural Wonder across all Eras** (escalating solely per Wonder already claimed by your empire; individual Wonders differ in Industry build cost, not Influence claim cost)."
                    : $"Cultural Wonders are claimed directly with your **Influence Stock** (`NotEnoughWonderCulturalStock` means `InfluenceStock < {WonderPrice(claimPrice)}` Inf; there is no separate currency, and this single empire-wide claim price is identical for EVERY unclaimed Cultural Wonder across all Eras, escalating solely per Wonder already claimed by your empire).";
                const string legacyTail = " plus `+20` Stability and its unique bonus. Each empire may have at most **1** active (`Claimed` or `InConstruction`) Cultural Wonder at a time (`OtherArtificialWonderInConstruction` on an `Unclaimed` row means **YOUR** empire already has a different Wonder in progress — that Wonder is still unclaimed by anyone and becomes claimable once your current Wonder completes). `city_admin(op=\"unclaim_wonder\")` is ONLY valid while `Status=Claimed` (before map placement, with no Influence refund); once placed (`Status=InConstruction`), a Cultural Wonder cannot be unclaimed — contribute Industry from any City via `city_queue(cityId, op=\"shared\", item=\"<ParticipationDefName>\")`.";
                sb.AppendLine($"- *Engine Rule*: {stockRulePart} Completing a Cultural Wonder awards its listed base Fame when the game reports a first-owner award{legacyTail}");
            }
        }
        bool compactAllClaimedForeign = allWondersClaimed;
        if (compactAllClaimedForeign)
            sb.AppendLine("- *All Wonders Claimed*: Foreign wonders (already claimed (Claimed, InConstruction, or Built)) are compacted to 1-line rows (own claimed/conquered wonders keep full active effects/progress; inspect any wonder via `inspect_definition(definitionType=\"constructible\", definitionName=\"...\")`).");
        bool useNativeClaimCards = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17);
        string? commonClaimFlags = null;
        if (useNativeClaimCards && wp.ArtificialWonders.Count >= 4)
        {
            var topFlags = wp.ArtificialWonders
                .Where(x => x != null && x.ClaimCheckKnown.HasValue && !string.IsNullOrWhiteSpace(x.ClaimFailureFlags))
                .GroupBy(x => x.ClaimFailureFlags.Trim(), StringComparer.Ordinal)
                .Select(g => (Flags: g.Key, Count: g.Count()))
                .OrderByDescending(g => g.Count)
                .ThenByDescending(g => g.Flags.Length)
                .ThenBy(g => g.Flags, StringComparer.Ordinal)
                .FirstOrDefault();
            if (topFlags.Count >= 3)
            {
                commonClaimFlags = topFlags.Flags;
                sb.AppendLine($"- *Common Wonder ClaimFlags* (omitted on the {topFlags.Count}/{wp.ArtificialWonders.Count} matching rows below; differing flags shown inline): `{commonClaimFlags}`");
            }
        }
        bool bridgePopulatedWonderEffects = wp.ArtificialWonders.Any(x => x?.EffectLines is { Count: > 0 });
        var (hoistedEffectClauses, wonderHoistedTags) = HoistCommonWonderEffectClauses(sb, view, wp.ArtificialWonders, compactAllClaimedForeign);
        foreach (var w in wp.ArtificialWonders)
        {
            // Batch 2 (P0-B): engine Era from L1 ArtificialWonderDefinition.EraPrerequisite (no name parsing).
            // Legacy bridge keeps the historical name/era parsing. Era 0 / negative = not extracted (engine
            // eras start at 1) -> render Unknown on an engine-capable bridge, never guess.
            int wEra = engineWonderFields ? w.EraIndex : ActionAvailabilityEvaluator.ResolveWonderEraIndex(w);
            bool blockedByOwnWonder = w.ClaimedByEmpireIndex is not >=0 &&
                                      !w.CanClaimNow &&
                                      (w.ClaimFailureFlags?.Contains("OtherArtificialWonderInConstruction", StringComparison.OrdinalIgnoreCase) ?? false);
            string st = w.ClaimedByEmpireIndex >= 0
                ? $"Claimed by Empire #{w.ClaimedByEmpireIndex} (`{w.Status}`)"
                : (w.CanClaimNow
                    ? (w.ValidPlacementSitesKnown==true && w.ValidPlacementSiteCount>=0
                        ? (w.ValidPlacementSiteCount > 0
                            ? $"**CLAIMABLE NOW (`claim_wonder`; placement READY {w.ValidPlacementSiteCount} site(s))**"
                            : "CLAIMABLE [**PLACEMENT BLOCKED — 0 engine-valid placement sites**]")
                        : "CLAIMABLE (placement **NotEvaluated** — check before spending Influence)")
                    : (blockedByOwnWonder
                        ? $"Unclaimed — still available to claim once YOUR active Cultural Wonder finishes [`{w.ClaimFailureFlags}`]"
                        : $"Unclaimed [`{w.ClaimFailureFlags}`]"));
            if (w.CanClaimNow && useNativeClaimCards && !w.ClaimCheckKnown.HasValue && w.ClaimedByEmpireIndex is not >=0)
                st="CanClaimNow=unreported. Confirm your claim before map_city(cityId=\"<id>\",previewItem=\"<def>\").";
            if (w.ClaimCheckKnown==false)st="Claim eligibility unavailable";
            if (w.ClaimedByEmpireIndex is not >=0 && w.Status is "Claimed" or "Built" or "Destroyed" or "InConstruction")
                st=w.Status+" (owner undisclosed or no current owner)";
            if (useNativeClaimCards && w.ClaimCheckKnown.HasValue)
            {
                bool omitFlags = commonClaimFlags != null &&
                    string.Equals(w.ClaimFailureFlags?.Trim(), commonClaimFlags, StringComparison.Ordinal);
                st = WonderClaimCard(view, w, omitClaimFlags: omitFlags);
            }
            string eraTag = engineWonderFields
                ? (wEra >= 1 ? $"Era {wEra}" : "Era Unknown")
                : $"Era {wEra}";
            bool isOwnWonder = w.IsClaimedByViewer ||
                               w.ClaimedByEmpireIndex == view.Meta.EmpireIndex ||
                               w.CurrentEmpireIndex == view.Meta.EmpireIndex;
            bool isForeignClaimedOrBuilt = !isOwnWonder &&
                (w.ClaimedByEmpireIndex >= 0 || w.CurrentEmpireIndex >= 0 || w.IsBuilt || w.IsInConstruction ||
                 w.Status is "Claimed" or "Built" or "Destroyed" or "InConstruction");
            if (compactAllClaimedForeign && isForeignClaimedOrBuilt)
            {
                sb.AppendLine($"- {OfficialEnglishLocalization.FormatDefinitionLabel(w.LocalizedName, w.DefinitionName)} ({eraTag}){FormatWonderFameTag(w)} | {st}");
                continue;
            }
            if (IsWonderCompletedOrDestroyed(w))
            {
                string builtDesc = FormatWonderEffectTextWithHoisting(
                    w, 1200, stripFlavorParentheticals: true,
                    bridgePopulatedAny: bridgePopulatedWonderEffects,
                    allowLegacyDb: !ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20),
                    hoistedEffectClauses, wonderHoistedTags) ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(w.SpecialEffectsText))
                {
                    string cleanSpecial = StripWonderFlavorParentheticals(CleanWonderMarkup(w.SpecialEffectsText));
                    if (cleanSpecial.Length > 0 && (string.IsNullOrWhiteSpace(builtDesc) || !builtDesc.Contains(cleanSpecial, StringComparison.OrdinalIgnoreCase)))
                        builtDesc = string.IsNullOrWhiteSpace(builtDesc) ? cleanSpecial : $"{cleanSpecial}; {builtDesc}";
                }
                if (!string.IsNullOrWhiteSpace(builtDesc))
                    builtDesc = TruncateWonderTextAtWordBoundary(HumanizeWonderTerrainTokens(builtDesc), 1200);
                string builtFamePart = w.FirstOwnerFameBaseAmount.HasValue || ResolveWonderFameValue(w).HasValue
                    ? FormatWonderFameTag(w) : string.Empty;
                string builtEffectPart = string.IsNullOrWhiteSpace(builtDesc) ? string.Empty : $" | {builtDesc}";
                sb.AppendLine($"- {OfficialEnglishLocalization.FormatDefinitionLabel(w.LocalizedName, w.DefinitionName)} ({eraTag}){builtFamePart} | {st}{builtEffectPart}");
                continue;
            }
            string fameTag, costTag, placeTag, claimDiagTag, progressTag;
            string claimThreshTag = !IsWonderCompletedOrDestroyed(w) && w.ClaimedByEmpireIndex is not >=0 &&
                w.WonderInfluenceThreshold is float wt && float.IsFinite(wt) && wt >= 0f
                ? $", ClaimThreshold=`{wt:0.###}` Inf"
                : string.Empty;
            if (engineWonderFields)
            {
                // Engine truth only: Fame from the structured FirstOwner AddFame DTO, cost from the L1 /
                // definition cost API, placement from the structured L4 prerequisites. No +100 Fame /
                // Era cost / name->terrain heuristics. Unknown stays Unknown.
                fameTag = FormatWonderFameTag(w);
                costTag = FormatWonderCostTag(w);
                // Placement requirements only matter before the wonder is sited (Claimed/Unclaimed rows).
                bool placementRelevant = !w.IsInConstruction && !IsWonderCompletedOrDestroyed(w);
                placeTag = placementRelevant ? FormatWonderPlacementTag(w) : string.Empty;
                if (placementRelevant && w.PlacementRulesKnown != false)
                {
                    if (w.Prerequisites == null)
                    {
                        bool placeEmpty = string.IsNullOrWhiteSpace(placeTag) ||
                            string.Equals(placeTag, "Placement requirements unavailable", StringComparison.OrdinalIgnoreCase) ||
                            placeTag.Contains("No terrain constraints reported", StringComparison.OrdinalIgnoreCase);
                        if (!string.IsNullOrWhiteSpace(w.TerrainRequirementSummary))
                        {
                            string summaryText = w.TerrainRequirementSummary.Trim();
                            if (placeEmpty)
                                placeTag = " | Placement: " + summaryText;
                            else if (!placeTag.Contains(summaryText, StringComparison.OrdinalIgnoreCase))
                                placeTag += " | " + summaryText;
                        }
                        if (w.RequiresCoastalWater == true && !placeTag.Contains("Coastal", StringComparison.OrdinalIgnoreCase))
                        {
                            placeTag = string.IsNullOrWhiteSpace(placeTag) ||
                                string.Equals(placeTag, "Placement requirements unavailable", StringComparison.OrdinalIgnoreCase)
                                ? " | Placement: Requires Coastal Water"
                                : placeTag + " | Requires Coastal Water";
                        }
                    }
                    else if (w.RequiresCoastalWater == true && !placeTag.Contains("Coastal", StringComparison.OrdinalIgnoreCase))
                    {
                        placeTag += " | Requires Coastal Water";
                    }
                }
                if (!string.IsNullOrWhiteSpace(placeTag))
                {
                    string cleanedPlace = HumanizeWonderTerrainTokens(CleanWonderMarkup(placeTag));
                    placeTag = cleanedPlace.StartsWith("|", StringComparison.Ordinal) ? " " + cleanedPlace : " | " + cleanedPlace;
                }
                if (!string.IsNullOrWhiteSpace(w.SpecialEffectsText))
                {
                    string cleanSpecial = HumanizeWonderTerrainTokens(CleanWonderMarkup(w.SpecialEffectsText));
                    if (cleanSpecial.Length > 0) placeTag += " | " + cleanSpecial;
                }
                claimDiagTag = FormatWonderClaimDiagnosticsTag(view, w);
                if (headerHasClaimAnyLocked && w.ClaimedByEmpireIndex is not >=0 && !w.CanClaimNow)
                    claimDiagTag = StripDuplicateClaimAnyFromDiag(claimDiagTag, wp.ClaimAnyWonderFailures);
                progressTag = FormatWonderProgressTag(view, w);
            }
            else
            {
                // Legacy bridge (< 0.6.1) degradation: historical Batch 1 rendering verbatim.
                fameTag = FormatWonderFameTag(w);
                costTag = FormatWonderCostTag(w);
                string placeHint = HumanizeWonderTerrainTokens(CleanWonderMarkup(OfficialEnglishLocalization.ResolveWonderPlacementHint(w)));
                placeTag = !string.IsNullOrWhiteSpace(placeHint) ? $" | Placement: {placeHint}" : string.Empty;
                claimDiagTag = string.Empty;
                progressTag = string.Empty;
            }
            string? desc = FormatWonderEffectTextWithHoisting(
                w, 1200, stripFlavorParentheticals: false,
                bridgePopulatedAny: bridgePopulatedWonderEffects,
                allowLegacyDb: !ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20),
                hoistedEffectClauses, wonderHoistedTags);
            if (!string.IsNullOrWhiteSpace(desc))
                desc = TruncateWonderTextAtWordBoundary(desc, 1200);
            sb.AppendLine($"- {OfficialEnglishLocalization.FormatDefinitionLabel(w.LocalizedName, w.DefinitionName)} ({eraTag}){fameTag}{costTag}{claimThreshTag} | {st}{claimDiagTag}{progressTag}{placeTag}{(string.IsNullOrWhiteSpace(desc) ? "" : $" — {desc}")}");
        }
        var activeEwcs = wp.EmpireWideConstructions
            .Where(ew => !string.IsNullOrWhiteSpace(ew.DefinitionName) &&
                         !ew.DefinitionName.Equals("Unknown", StringComparison.OrdinalIgnoreCase) &&
                         (ew.Cost >= 0f || (ew.EmpireIndex != view.Meta.EmpireIndex && ew.IsAllocated &&
                          (ew.VisibleSiteOnly==true || ew.Status == "Visible") && ew.TileIndex >= 0)) &&
                         !string.Equals(ew.Status, "Finished", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (activeEwcs.Count > 0)
        {
            int wW = Math.Max(1, view.Meta.WorldWidth);
            sb.AppendLine("### Active Shared / Wonder Constructions");
            foreach (var ew in activeEwcs)
            {
                string coord = ew.TileIndex >= 0 ? $" @ ({ew.TileIndex % wW},{ew.TileIndex / wW})" : string.Empty;
                string partDef = ew.ParticipationDefinitionName;
                bool isOwnEwc = ew.EmpireIndex == view.Meta.EmpireIndex;
                // Batch 2 (P0-B): engine progress is the primary source for OWN rows; the Batch 1 queue-scan is
                // kept only as an explicitly Estimated fallback when the new fields are absent (legacy bridge).
                string engineProgress = FormatEwcProgressTag(view, ew);
                bool engineProgressKnown = ew.EmpireIndex == view.Meta.EmpireIndex
                                           && (ew.ProgressLabel()!=null
                                               || ew.TimerState()!=null || ew.RemainingTurns.HasValue && ew.RemainingTurns != -1
                                               || ew.ProductionGainPerTurn >= 0f
                                               || ew.IsFrozen==true
                                               || HasEngineFlagText(ew.FailureFlags));
                string engineParticipants = engineProgressKnown ? FormatEwcParticipantsFromGuids(view, ew) : string.Empty;
                string heuristicParticipants = isOwnEwc ? FormatSharedConstructionParticipantsTag(view, ew) : string.Empty;
                string progressPart;
                if (isOwnEwc)
                {
                    if (engineProgressKnown)
                    {
                        progressPart = " | " + engineProgress + engineParticipants;
                        // Queue-scan ETA stays available only as a clearly-labeled estimate when a pooled ETA
                        // actually exists; when empty (e.g. engine RawProductionTimer already supplies ETA), omit
                        // the "(queue ETA Estimated: ...)" wrapper and surface PausedBehind[0] alone if present.
                        string queueDetail = heuristicParticipants.TrimStart(',', ' ');
                        if (!string.IsNullOrWhiteSpace(queueDetail) &&
                            queueDetail.IndexOf("ActiveAt[0]=NONE", StringComparison.Ordinal) < 0)
                        {
                            bool hasPooledEta = queueDetail.IndexOf("t pooled)", StringComparison.Ordinal) >= 0;
                            if (hasPooledEta)
                                progressPart += $" (queue ETA Estimated: {queueDetail})";
                            else
                            {
                                int pausedIdx = queueDetail.IndexOf("PausedBehind[0]=[", StringComparison.Ordinal);
                                if (pausedIdx >= 0)
                                    progressPart += $" ({queueDetail[pausedIdx..]})";
                            }
                        }
                    }
                    else if (!string.IsNullOrEmpty(heuristicParticipants))
                    {
                        // Legacy snapshot without the v0.6.5 engine progress surface: keep the historical
                        // queue-scan contributor block (own row only — never foreign data).
                        progressPart = heuristicParticipants;
                    }
                    // v0.6.7 (C-H4): own rows use the canonical engine Invested amount when the legacy ratio
                    // fields are absent; unknown progress stays Unknown (never a fabricated 0/Cost pair).
                    else if (ConstructionDuration.ProjectInvestment(ew) is decimal investment &&
                             ConstructionDuration.ProjectCost(ew) is decimal projectCost)
                        progressPart = $" | `{investment:0.###}/{projectCost:0.###}` Ind";
                    else
                        progressPart = " | Progress=Unknown";
                }
                else
                {
                    // v0.6.7 (C-H4): foreign EWC progress is FoW-private — never render an invested/cost pair
                    // (the v0.6.5 panel leaked the legacy 0/Cost reading). Owner/status/tile stay public.
                    progressPart = " | Progress=Unknown (foreign row, FoW)";
                }
                string joinHint = isOwnEwc && !string.IsNullOrWhiteSpace(partDef)
                    ? $" => Contribute from an eligible City via `city_queue(cityId, op=\"shared\", item=\"{partDef}\")`" + FormatSharedProjectCityEligibility(view, ew)
                    : string.Empty;
                if (isOwnEwc && ew.ParticipantsObserved == true && ew.ParticipatingSettlementGuids != null)
                    foreach (ulong guid in ew.ParticipatingSettlementGuids)
                        if (SharedProjectExit.Find(view,guid,partDef,true) == ew)
                            joinHint += $" | Withdraw this city via `city_queue(cityId=\"{guid}\", op=\"leave_shared\", item=\"{partDef}\")`";
                var linkedWonder = FindWonderForDefinition(view, ew.DefinitionName);
                var completionFame = ResolveWonderFameValue(linkedWonder);
                string baseFame=FirstOwnerFameLabel(linkedWonder,isOwnEwc && linkedWonder?.IsClaimedByViewer==true);
                string fameTag = baseFame.Length>0 ? ", "+baseFame :
                    completionFame.HasValue ? $", CompletionFame=`+{completionFame:0.###}`" :
                    isOwnEwc ? ", CompletionFame=`Unknown`" : string.Empty;
                string placedInTag = isOwnEwc && linkedWonder != null && linkedWonder.IsClaimedByViewer && linkedWonder.PlacementSettlementGuid != 0UL
                    ? $", PlacedIn=`{MapIdentity.Name(linkedWonder.PlacementSettlementName, linkedWonder.PlacementSettlementGuid.ToString())}`"
                    : string.Empty;
                bool currentWonder=isOwnEwc && view.Meta.BridgeVersion=="0.6.20" && ew.IsArtificialWonder==true;
                if(currentWonder && engineProgressKnown)progressPart+=SharedQueueRead.Detail(view,ew);
                bool stalled=currentWonder
                    ? ew is {IsFrozen:false,ProductionGainPerTurnExact:0m,ParticipantsObserved:true} && SharedQueueRead.SingleParent(view,ew) &&
                      view.UnavailableSections is {Count:0} && IsOwnSharedConstructionStalled(view,ew)
                    : isOwnEwc && (engineProgressKnown ? (ew.IsFrozen==true || HasEngineFlagText(ew.FailureFlags))
                                                        : IsOwnSharedConstructionStalled(view,ew));
                string stalledPrefix=stalled?"**[STALLED — 0 Cities Actively Funding]** ":string.Empty;
                sb.AppendLine($"- {stalledPrefix}{OfficialEnglishLocalization.FormatDefinitionLabel(ew.LocalizedName, ew.DefinitionName)}{coord} (Owner=E{ew.EmpireIndex}, `{ew.Status ?? (ew.VisibleSiteOnly==true ? "visible site" : "state unreported")}`{placedInTag}{fameTag}{progressPart}){joinHint}");
            }
        }
        sb.AppendLine("- Note: Unclaim refunds 0 Influence; cannot unclaim once InConstruction (ArtificialWonderTooLateToUnclaim=1024). SpaceRace note (quirk B3): `EndGameCondition_SpaceRace` triggers even if disabled in rules (see EndGame rules; engine ignores disabled toggle). Absent from EndGameDefinition_LastHumanStanding unless listed in rules:speed_endgame." + EndGameEffectiveTriggers.FormatLiveSpaceRaceWondersSuffix(view));
        string national=NationalProjectsOverview(view,compact:false);
        if (national.Length>0)sb.AppendLine(national);
        if (wp.CompetitiveDeeds.Count > 4)
        {
            AppendCompetitiveDeedsSummary(sb, view, wp.CompetitiveDeeds);
        }
        else if (wp.CompetitiveDeeds.Count > 0)
        {
            AppendCompetitiveDeedsSection(sb, view, wp.CompetitiveDeeds);
        }
        sb.AppendLine(EmpireNativeBreakdownPanels.FormatWondersNativePreviewPointer(view));
        return sb.ToString().TrimEnd();
    }

    private static void AppendCompetitiveDeedsSummary(StringBuilder sb, EmpireCompleteHumanView view, List<CompetitiveDeedDto> deeds)
    {
        int total = 0, openToYou = 0, claimedByYou = 0, claimedByOthers = 0, unknown = 0;
        foreach (var d in deeds)
        {
            if (d == null) continue;
            total++;
            if (d.IsSpecified == false)
                openToYou++;
            else if (d.WonByViewer == true)
                claimedByYou++;
            else if (d.CanBeWonByViewer == true)
                openToYou++;
            else if (d.CanBeWonByViewer == false)
                claimedByOthers++;
            else if (d.IsCompleted == true)
            {
                if (d.WinnerEmpireIndex == view.Meta.EmpireIndex) claimedByYou++;
                else claimedByOthers++;
            }
            else if (d.IsCompleted == false)
                openToYou++;
            else
                unknown++;
        }
        string unknownPart = unknown > 0 ? $", Eligibility unknown=`{unknown}`" : string.Empty;
        sb.AppendLine("### Competitive Fame Deeds (Summary)");
        sb.AppendLine($"- Total=`{total}` deeds: Open to you=`{openToYou}`, Claimed=`{claimedByYou}`, Claimed by others=`{claimedByOthers}`{unknownPart}. Call view_panel(tab=\"deeds\") for the full {total}-deed list, targets, and Fame rewards.");
    }

    /// <summary>
    /// Patrol #113 (FB#100): Dedicated <c>view_panel(tab="deeds")</c> view returning ONLY Competitive Fame Deeds
    /// without re-dumping the 30-row Cultural Wonders catalog (use <c>tab="wonders"</c> for Wonders &amp; Shared Projects).
    /// </summary>
    private static string RenderDeedsPanel(EmpireCompleteHumanView view)
    {
        var state=view.WondersAndProjects;
        var sb=new StringBuilder(2048);
        sb.AppendLine("## Competitive Fame Deeds");
        if(state?.CompetitiveDeedsEnabled==false)sb.AppendLine("This scenario disables competitive deeds.");
        else if(state?.CompetitiveDeedsObserved==false)sb.AppendLine("The competitive deed panel is unavailable.");
        else if(state?.CompetitiveDeeds?.Count>0)AppendCompetitiveDeedsSection(sb,view,state.CompetitiveDeeds,false);
        else sb.AppendLine("No competitive deeds reported in this observation.");
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Summarizes which own Cities are actively funding an Empire-Wide Construction (participation row at queue [0],
    /// summing 100% of each active City's Industry) vs. queued behind another item at [1+] (paused, 0 Ind/t).
    /// Uses strictly unmodified engine Settlement queue and IndustryNet data.
    /// </summary>
    public static string FormatSharedConstructionParticipantsTag(EmpireCompleteHumanView view, EmpireWideConstructionDto ew)
    {
        if (view?.Settlements == null || ew == null || ew.EmpireIndex != view.Meta.EmpireIndex)
            return string.Empty;

        string partDef = ew.ParticipationDefinitionName;

        if (string.IsNullOrWhiteSpace(partDef)) return string.Empty;
        if(SharedProjectFunding.HasMembership(view,ew))return SharedProjectFunding.Read(view,ew).Tag;
        var activeList = new List<string>();
        var pausedList = new List<string>();
        decimal? combinedActiveInd = null;

        foreach (var city in view.Settlements)
        {
            if (!city.Status.Equals("City", StringComparison.OrdinalIgnoreCase) || city.ConstructionQueue == null)
                continue;
            var slot = city.ConstructionQueue.FirstOrDefault(q => q.DefinitionName == partDef);
            if (slot == null)
                continue;

            string cName = MapIdentity.Name(city.Name, $"City_{city.SettlementGuid}");
            if (slot.QueueIndex == 0)
            {
                activeList.Add($"{cName}({ConstructionQueueTiming.RateText(city)}/t)");
                if (ConstructionQueueTiming.ExactCityRate(city) is decimal cityRate)
                    combinedActiveInd = combinedActiveInd is decimal curRate ? curRate + cityRate : cityRate;
            }
            else
            {
                pausedList.Add($"{cName}(@[{slot.QueueIndex}], 0/t until head)");
            }
        }

        decimal? effectiveRate = ConstructionDuration.ObservedAmount(ew.ProductionGainPerTurnExact, ew.ProductionGainPerTurn) ?? combinedActiveInd;
        ReadNativeSharedProjectTiming(ew, out bool isFrozen, out int? nativeTurns);
        var estimate = isFrozen
            ? null
            : (nativeTurns ?? ConstructionDuration.EstimateExact(
                ConstructionDuration.ProjectCost(ew),
                ConstructionDuration.ProjectInvestment(ew),
                effectiveRate));
        string pooledEta = isFrozen
            ? " (frozen)"
            : (estimate > 0 && !ew.RawProductionTimer.HasValue && ew.TimerState() is not ("NoFiniteEstimate" or "Frozen") && ew.RemainingTurns != int.MaxValue
                ? $" (~{estimate}t pooled)"
                : string.Empty);
        string activePart = activeList.Count > 0
            ? $", ActiveAt[0]=[{string.Join(", ", activeList)} => Combined={CityReadings.SignedRate(effectiveRate)} Ind/t]{pooledEta}"
            : ", ActiveAt[0]=NONE (+0.0 Ind/t)";
        string pausedPart = pausedList.Count > 0
            ? $", PausedBehind[0]=[{string.Join(", ", pausedList)}]"
            : string.Empty;
        return activePart + pausedPart;
    }

    public static bool IsOwnSharedConstructionStalled(EmpireCompleteHumanView view, EmpireWideConstructionDto ew)
    {
        if (view?.Settlements == null || ew == null || ew.EmpireIndex != view.Meta.EmpireIndex)
            return false;
        if (string.IsNullOrWhiteSpace(ew.ParticipationDefinitionName) || ew.Status is "Finished" or "Cancelled" or "BoughtOut")
            return false;

        if(SharedProjectFunding.HasMembership(view,ew)){
            var current=SharedProjectFunding.Read(view,ew);
            return !current.Frozen && current.Count==0;
        }
        var part=ew.ParticipationDefinitionName;
        return !view.Settlements.Any(c=>string.Equals(c?.Status,"City",StringComparison.OrdinalIgnoreCase) &&
            c?.ConstructionQueue?.FirstOrDefault(q=>q?.QueueIndex==0)?.DefinitionName==part);
    }

    private static List<string> ExtractCleanWonderEffectClauses(ArtificialWonderDto w, bool stripFlavorParentheticals)
    {
        var clauses = new List<string>();
        if (w == null || IsWonderHiddenOrMasked(w) || w.EffectLines is not { Count: > 0 })
            return clauses;
        foreach (string raw in w.EffectLines)
        {
            if (OfficialEnglishLocalization.IsInternalBookkeepingFormulaLine(raw)) continue;
            string cleaned = CleanWonderMarkup(raw);
            if (stripFlavorParentheticals) cleaned = StripWonderFlavorParentheticals(cleaned);
            cleaned = HumanizeWonderTerrainTokens(OfficialEnglishLocalization.CleanRedundantDistrictYieldEcho(cleaned)).Trim();
            if (cleaned.Length == 0) continue;
            foreach (string part in cleaned.Split(new[] { "; " }, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = part.Trim();
                if (trimmed.Length > 0 && !clauses.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                    clauses.Add(trimmed);
            }
        }
        return clauses;
    }

    private static (HashSet<string>? HoistedClauses, Dictionary<ArtificialWonderDto, string> WonderTags) HoistCommonWonderEffectClauses(
        StringBuilder sb,
        EmpireCompleteHumanView view,
        List<ArtificialWonderDto> wonders,
        bool compactAllClaimedForeign)
    {
        var wonderTags = new Dictionary<ArtificialWonderDto, string>();
        if (wonders == null || wonders.Count < 3)
            return (null, wonderTags);

        var renderedClauses = new List<(ArtificialWonderDto Wonder, List<string> Clauses)>();
        var clauseCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var canonicalClause = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var w in wonders)
        {
            if (w == null || IsWonderHiddenOrMasked(w) || w.EffectLines is not { Count: > 0 }) continue;
            bool isOwnWonder = w.IsClaimedByViewer ||
                               w.ClaimedByEmpireIndex == view.Meta.EmpireIndex ||
                               w.CurrentEmpireIndex == view.Meta.EmpireIndex;
            bool isForeignClaimedOrBuilt = !isOwnWonder &&
                (w.ClaimedByEmpireIndex >= 0 || w.CurrentEmpireIndex >= 0 || w.IsBuilt || w.IsInConstruction ||
                 w.Status is "Claimed" or "Built" or "Destroyed" or "InConstruction");
            if (compactAllClaimedForeign && isForeignClaimedOrBuilt) continue;

            var clauses = ExtractCleanWonderEffectClauses(w, stripFlavorParentheticals: IsWonderCompletedOrDestroyed(w));
            if (clauses.Count == 0) continue;
            renderedClauses.Add((w, clauses));
            foreach (string c in clauses)
            {
                clauseCounts[c] = clauseCounts.TryGetValue(c, out int prev) ? prev + 1 : 1;
                if (!canonicalClause.ContainsKey(c)) canonicalClause[c] = c;
            }
        }

        var hoistedOrdered = clauseCounts
            .Where(kv => kv.Value >= 3)
            .OrderByDescending(kv => kv.Value)
            .ThenByDescending(kv => kv.Key.Length)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => canonicalClause[kv.Key])
            .ToList();
        if (hoistedOrdered.Count == 0)
            return (null, wonderTags);

        var hoistedSet = new HashSet<string>(hoistedOrdered, StringComparer.OrdinalIgnoreCase);
        var comboWonders = new Dictionary<string, (List<string> Clauses, List<ArtificialWonderDto> Wonders)>(StringComparer.OrdinalIgnoreCase);
        var comboOrder = new List<string>();
        foreach (var (w, clauses) in renderedClauses)
        {
            var matched = hoistedOrdered.Where(hc => clauses.Contains(hc, StringComparer.OrdinalIgnoreCase)).ToList();
            if (matched.Count == 0) continue;
            string comboKey = string.Join("\x1F", matched);
            if (!comboWonders.TryGetValue(comboKey, out var entry))
            {
                entry = (matched, new List<ArtificialWonderDto>());
                comboWonders[comboKey] = entry;
                comboOrder.Add(comboKey);
            }
            entry.Wonders.Add(w);
        }

        if (comboOrder.Count == 1)
        {
            var only = comboWonders[comboOrder[0]];
            string tag = only.Clauses.Any(c => c.Contains("Holy Site", StringComparison.OrdinalIgnoreCase))
                ? "[+CommonHolySiteFx]"
                : "[+CommonWonderFx]";
            foreach (var w in only.Wonders) wonderTags[w] = tag;
            sb.AppendLine($"- *Common Wonder Effects* (`{tag}`, shared by {only.Wonders.Count} wonders below; omitted inline): {string.Join("; ", only.Clauses)}");
        }
        else if (comboOrder.Count > 1)
        {
            var headerParts = new List<string>(comboOrder.Count);
            for (int i = 0; i < comboOrder.Count; i++)
            {
                var entry = comboWonders[comboOrder[i]];
                string tag = $"[+CommonFx{i + 1}]";
                foreach (var w in entry.Wonders) wonderTags[w] = tag;
                headerParts.Add($"`{tag}` ({entry.Wonders.Count}w): {string.Join("; ", entry.Clauses)}");
            }
            sb.AppendLine("- *Common Wonder Effects* (shared by >=3 wonders below; omitted inline): " + string.Join(" || ", headerParts));
        }
        return (hoistedSet, wonderTags);
    }

    private static string? FormatWonderEffectTextWithHoisting(
        ArtificialWonderDto w,
        int maxChars,
        bool stripFlavorParentheticals,
        bool bridgePopulatedAny,
        bool allowLegacyDb,
        HashSet<string>? hoistedClauses,
        Dictionary<ArtificialWonderDto, string> wonderHoistedTags)
    {
        if (hoistedClauses == null || w.EffectLines is not { Count: > 0 })
            return ResolveWonderEffectDescription(w, maxChars, stripFlavorParentheticals, bridgePopulatedAny, allowLegacyDb);

        var remaining = ExtractCleanWonderEffectClauses(w, stripFlavorParentheticals)
            .Where(c => !hoistedClauses.Contains(c))
            .ToList();
        wonderHoistedTags.TryGetValue(w, out string? tag);
        if (remaining.Count == 0) return tag;
        string body = string.Join(", ", remaining);
        return string.IsNullOrEmpty(tag) ? body : $"{body} {tag}";
    }
}
