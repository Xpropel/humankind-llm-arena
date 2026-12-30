using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>Pure DTO render helpers for embassy, gift, religion, empire-info, mercenary, battle report, and collectible fields.</summary>
public static partial class V065FollowupRenderFacts
{
    private const int MaxRows = 3;
    private static bool IsKnown(float value) => value >= 0f && !V065RenderFacts.IsEngineSentinel(value);
    private static bool IsKnown(int value) => value >= 0 && !V065RenderFacts.IsEngineSentinel(value);
    private static string Num(float value, string format = "0.#") => V065RenderFacts.FormatEngineNumber(value, format);
    private static string Num(int value) => V065RenderFacts.FormatEngineNumber(value);

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (string? value in values)
        {
            string trimmed = value?.Trim() ?? string.Empty;
            if (trimmed.Length > 0)
                return trimmed;
        }
        return string.Empty;
    }

    private static string Clamp(string text, int maxChars) =>
        string.IsNullOrEmpty(text) || text.Length <= maxChars ? text : text[..(maxChars - 1)] + "…";

    private static string FormatCleanEngineFlags(string? flags)
    {
        string raw = flags?.Trim() ?? string.Empty;
        if (raw.Length == 0)
            return string.Empty;
        string[] parts = raw.Split(new[] { '|', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length > 0 ? string.Join(", ", parts) : raw;
    }

    // =============================================================================================
    // Diplomacy: viewer-embassy leverage / bribe / grievance-opportunity surface
    // (MajorDiplomaticRelationDto.LeverageActions / BribeCosts / GrievanceOpportunities +
    //  InstantMoraleGainByLeverageActionReduceWar / RenounceGrievanceLeveragePoint)
    // =============================================================================================

    private static string FormatLeverageActionRow(LeverageActionDto action,bool? usable,bool live)
    {
        var parts = new List<string>(5)
        {
            FirstNonEmpty(action.Name, action.AppliedStatusName, "LeverageAction")
        };
        if (!action.IsAvailable)
        {
            parts.Add(V065RenderFacts.HasEngineFlags(action.FailureFlags)
                ? $"BLOCKED({FormatCleanEngineFlags(action.FailureFlags)})"
                : "BLOCKED");
        }
        else
        {
            parts.Add(usable==false?"engine enabled, payment or availability unconfirmed":"READY");
        }
        if (ConsulateChoice.Cost(action) is decimal cost)
            parts.Add($"Cost={cost}LP");
        if (ConsulateChoice.Effect(action) is decimal effect)
            parts.Add($"Value={effect:+0.############################;-0.############################;0}");
        if (action.DurationTurns >= 0)
            parts.Add($"Dur={action.DurationTurns}t");
        if (!live && action.CooldownRemainingTurns>=0)
            parts.Add($"Cd={action.CooldownRemainingTurns}t");
        return $"{parts[0]}({string.Join(",", parts.Skip(1))})";
    }

    private static string FormatBribeRow(BribeCostDto bribe, bool verbose)
    {
        string name = FirstNonEmpty(bribe.Name, bribe.Index >= 0 ? $"#{bribe.Index}" : string.Empty);
        if (name.Length == 0 || DiplomacyNumbers.Read(bribe.CostExact,bribe.Cost) is not decimal price)
            return string.Empty;
        string kind = verbose && !string.IsNullOrWhiteSpace(bribe.CostKind) ? $"{bribe.CostKind.Trim()}:" : string.Empty;
        return $"{kind}{name}={price.ToString("G29",CultureInfo.InvariantCulture)} Money";
    }

    internal static string FormatGrievanceOpportunityRow(GrievanceOpportunityDto opportunity, bool verbose, bool live, EmpireCompleteHumanView? view = null)
    {
        string action = FirstNonEmpty(opportunity.Action, "GrievanceAction");
        string index = opportunity.GrievanceIndex >= 0 ? $" g#{opportunity.GrievanceIndex}" : string.Empty;
        string type = FirstNonEmpty(opportunity.GrievanceType, opportunity.Category);
        var parts = new List<string>(4) { $"{action}{index}" };
        if (type.Length > 0)
            parts.Add(type);
        if (opportunity.IsAvailable && opportunity.NumberOfUsableGrievances != 0)
            parts.Add("READY");
        else if (V065RenderFacts.HasEngineFlags(opportunity.FailureFlags))
            parts.Add($"BLOCKED({FormatCleanEngineFlags(opportunity.FailureFlags)})");
        else
            parts.Add("BLOCKED");
        EnginePanelInspector.AppendGrievanceCostAndLeverage(parts, opportunity, action, verbose, live, view);
        if (opportunity.MaxDuration is int duration)
            parts.Add($"Observed=T{opportunity.TurnObserved} MaxDuration={duration}");
        else if (!live && opportunity.CooldownTurns >= 0)
            parts.Add($"Expires={opportunity.CooldownTurns}t");
        if (opportunity.HasMoralPreview && opportunity.MoralGain is float mine && opportunity.OtherMoralGain is float theirs && float.IsFinite(mine) && float.IsFinite(theirs))
        {
            static string Signed(float value,decimal? exact) => exact.HasValue
                ? exact.Value.ToString("+0.############################;-0.############################;0", CultureInfo.InvariantCulture)
                : value.ToString("+0.###;-0.###;0",CultureInfo.InvariantCulture);
            parts.Add($"WarSupport per action: mine={Signed(mine,opportunity.MoralGainExact)} theirs={Signed(theirs,opportunity.OtherMoralGainExact)}");
        }
        else if (verbose) parts.Add("WarSupport=unknown");
        if (verbose && opportunity.NumberOfUsableGrievances >= 0)
            parts.Add($"Usable={opportunity.NumberOfUsableGrievances}");
        return $"{parts[0]}({string.Join(",", parts.Skip(1))})";
    }

    /// <summary>
    /// One compact line for the [L2.9] relation row / view_panel(diplomacy): viewer-embassy leverage actions,
    /// bribe prices and grievance opportunities (first rows + explicit <c>+N more</c>) plus the
    /// reduce-war-morale / renounce-grievance scalars. Empty when the Bridge did not extract any of them.
    /// Prompt mode keeps ONLY currently usable options (so a peaceful relation does not spend [L2.9] budget on
    /// greyed-out engine blockers); the full panel shows every row incl. its blocker flags.
    /// </summary>
    public static string FormatDiplomacyEmbassyOptions(MajorDiplomaticRelationDto? relation, bool verbose, EmpireCompleteHumanView? view = null) =>
        FormatDiplomacyEmbassyOptionsForCapacity(relation, verbose, view, highCapacity: false);

    public static string FormatDiplomacyEmbassyOptionsForCapacity(MajorDiplomaticRelationDto? relation, bool verbose, EmpireCompleteHumanView? view, bool highCapacity)
    {
        if (relation == null)
            return string.Empty;
        var parts = new List<string>(5);
        bool unclipped = verbose || highCapacity;

        var leverageAll = view?.Diplomacy?.ExpansionActive == false
            ? new List<LeverageActionDto>()
            : (relation.LeverageActions ?? new List<LeverageActionDto>()).Where(ConsulateChoice.VisibleItem).ToList();
        bool Enabled(LeverageActionDto row)=>view==null || !LiveSocietyReadout.Current(view)?row.IsAvailable:
            view.Diplomacy.ExpansionActive==true && view.Diplomacy.HasConsulate && ConsulateChoice.AvailableFor(relation,row);
        var leverageShown = unclipped ? (verbose ? leverageAll : leverageAll.Where(Enabled).ToList()) : leverageAll.Where(Enabled).Take(MaxRows).ToList();
        if (leverageShown.Count > 0)
        {
            string rows = string.Join("; ", leverageShown.Select(row=>FormatLeverageActionRow(row,Enabled(row),view!=null && LiveSocietyReadout.Current(view))));
            int omittedLeverage = (verbose ? leverageAll.Count : leverageAll.Count(Enabled)) - leverageShown.Count;
            parts.Add($"Leverage=[{rows}{V065RenderFacts.FormatOmittedSuffix(omittedLeverage, verbose ? leverageAll.Count : leverageAll.Count(Enabled), "action(s)")}]");
        }
        else if (!verbose && leverageAll.Count > 0)
        {
            parts.Add($"LeverageActions={leverageAll.Count}(none usable now)");
        }

        var bribeRows = (relation.BribeCosts ?? new List<BribeCostDto>())
            .Where(row => row != null)
            .Select(row => FormatBribeRow(row, verbose))
            .Where(row => row.Length > 0)
            .ToList();
        if (bribeRows.Count > 0)
        {
            int bribeShown = unclipped ? bribeRows.Count : 2;
            string rows = string.Join("; ", bribeRows.Take(bribeShown));
            parts.Add($"Bribes=[{rows}{V065RenderFacts.FormatOmittedSuffix(bribeRows.Count - Math.Min(bribeRows.Count, bribeShown), bribeRows.Count, "price(s)")}] (counter-offer fees for CounterTreaty/CounterAgreement; no standalone bribe verb)");
        }

        var grievancesAll = (relation.GrievanceOpportunities ?? new List<GrievanceOpportunityDto>())
            .Where(row => row != null && (view == null || DiplomaticViewerRules.MatchesGrievance(view, relation.OtherEmpireIndex, row)))
            .ToList();
        var grievanceShown = verbose
            ? grievancesAll
            : (highCapacity ? grievancesAll.Where(row => row.IsAvailable).ToList() : grievancesAll.Where(row => row.IsAvailable).Take(2).ToList());
        if (grievanceShown.Count > 0 && (!verbose || view == null))
        {
            string rows = string.Join("; ", grievanceShown.Select(row => FormatGrievanceOpportunityRow(row, verbose, view != null && LiveSocietyReadout.Current(view), view)));
            int grievanceTotal = verbose ? grievancesAll.Count : grievancesAll.Count(row => row.IsAvailable);
            parts.Add($"GrievanceOps=[{rows}{V065RenderFacts.FormatOmittedSuffix(grievanceTotal - grievanceShown.Count, grievanceTotal, "opportunity(ies)")}]");
        }

        EnginePanelInspector.AppendEmbassyLeverageScalars(parts, relation, view);

        if (parts.Count == 0)
            return string.Empty;
        return unclipped ? string.Join(" | ", parts) : Clamp(string.Join(" | ", parts), 300);
    }

    /// <summary>
    /// Gift metadata tag for the pending-gift block (view_panel(diplomacy)): editable Money/Influence maxima
    /// (only when the viewer is the initiator — the engine writes -1 otherwise) and the entity options with
    /// their engine name/type/inclusion/failure flags. Unknown/absent rows are dropped, never faked.
    /// </summary>
    public static string FormatGiftMetadataTag(GiftPropositionDto? gift)
    {
        if (gift == null)
            return string.Empty;
        var parts = new List<string>(3);

        var limits = new List<string>(2);
        if (gift.IsInitiator && DiplomacyNumbers.Read(gift.MoneyMaxExact,gift.MoneyMax,gift.MoneyMaxExact.HasValue) is decimal money)
            limits.Add($"MoneyMax={money.ToString("G29",CultureInfo.InvariantCulture)}");
        if (gift.IsInitiator && DiplomacyNumbers.Read(gift.InfluenceMaxExact,gift.InfluenceMax,gift.InfluenceMaxExact.HasValue) is decimal influence)
            limits.Add($"InfluenceMax={influence.ToString("G29",CultureInfo.InvariantCulture)}");
        if (limits.Count > 0)
            parts.Add($"Limits=({string.Join(",", limits)})");

        var entities = (gift.AvailableEntities ?? new List<GiftEntityOptionDto>())
            .Where(entity => entity != null)
            .ToList();
        if (entities.Count > 0)
        {
            var rows = entities.Select(entity =>
            {
                string name = !string.IsNullOrWhiteSpace(entity.EntityName)
                    ? MapIdentity.Name(entity.EntityName, "Entity")
                    : (entity.EntityGuid > 0UL ? $"guid={entity.EntityGuid}" : "Entity");
                var sub = new List<string>(3);
                if (!string.IsNullOrWhiteSpace(entity.GiftType))
                    sub.Add(entity.GiftType.Trim());
                sub.Add(entity.IsIncluded ? "Included" : "Excluded");
                if (V065RenderFacts.HasEngineFlags(entity.FailureFlags))
                    sub.Add($"Flags={FormatCleanEngineFlags(entity.FailureFlags)}");
                return $"{name}({string.Join(",", sub)})";
            });
            parts.Add($"Entities=[{string.Join("; ", rows)}]");
        }

        return string.Join(" | ", parts);
    }

    /// <summary>
    /// [L2.9] pending-gift metadata line (one bullet per actionable gift): the gift hard lock itself is
    /// owned by <see cref="MandatoryDecisionService"/>; this only adds the engine limits + entity choices so the
    /// model is no longer asked to accept/refuse blind.
    /// </summary>
    public static List<string> BuildPendingGiftPromptLines(DiplomacyCompleteState? diplomacy, EmpireCompleteHumanView view)
    {
        var lines = new List<string>(3);
        if (diplomacy?.PendingGifts == null || diplomacy.PendingGifts.Count == 0 || view == null)
            return lines;
        var allGifts = diplomacy.PendingGifts
            .Where(gift => gift != null && ActionAvailabilityEvaluator.IsActionablePendingGift(view, gift))
            .ToList();
        foreach (var gift in allGifts.OrderBy(g=>g.InitiatorEmpireIndex).ThenBy(g=>g.OtherEmpireIndex))
        {
            string direction = gift.IsInitiator
                ? $"OUTBOUND to E{gift.OtherEmpireIndex}"
                : $"INBOUND from E{gift.InitiatorEmpireIndex}";
            string metadata = FormatGiftMetadataTag(gift);
            string mandatory = !gift.IsInitiator && gift.OtherEmpireIndex == view.Meta.EmpireIndex &&
                               (string.Equals(gift.Status, "Proposed", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(gift.Status, "Countered", StringComparison.OrdinalIgnoreCase))
                ? " **[Same-Turn Mandatory: `AcceptGift` | `RefuseGift`]**"
                : string.Empty;
            if (LiveSocietyReadout.Current(view) && !gift.IsInitiator && gift.OtherEmpireIndex==view.Meta.EmpireIndex)
                mandatory=" "+EnginePanelInspector.GiftReplies(view,gift.InitiatorEmpireIndex);
            var includedGuids = (gift.AvailableEntities ?? new List<GiftEntityOptionDto>())
                .Where(e => e != null && e.IsIncluded && e.EntityGuid != 0)
                .Select(e => e.EntityGuid.ToString(CultureInfo.InvariantCulture))
                .ToList();
            string assetsTag = includedGuids.Count > 0 ? $" | IncludedAssets=[{string.Join(",", includedGuids)}]" : string.Empty;
            lines.Add($"- **Pending Gift at T{gift.ProposedAtTurn}** ({direction}, Status=`{gift.Status}`, Money=`{DiplomacyNumbers.Amount(gift.MoneyExact,gift.MoneyCurrent)}`, Influence=`{DiplomacyNumbers.Amount(gift.InfluenceExact,gift.InfluenceCurrent)}`{(metadata.Length > 0 ? $" | {metadata}" : string.Empty)}{assetsTag}){mandatory}");
        }
        return lines;
    }

    // =============================================================================================
    // Religion: tenet tiers / previous tenet / per-religion scale
    // =============================================================================================

    /// <summary>Next actionable tenet tier from the extracted engine <see cref="TenetTierInfoDto"/> rows.</summary>
    public static TenetTierInfoDto? ResolveNextTenetTier(ReligionCompleteState? religion)
    {
        // Founding uses a different order and engine flag, never the next-tier "NoStateReligion" veto.
        if (religion is { StateReligionIndex: < 0, CanCreateFirstReligion: not null }) return null;
        var tiers = (religion?.TenetTiers ?? new List<TenetTierInfoDto>())
            .Where(tier => tier != null && tier.TierIndex >= 0)
            .OrderBy(tier => tier.TierIndex)
            .ToList();
        if (tiers.Count == 0)
            return null;
        var choosable = tiers.FirstOrDefault(tier => tier.CanChoose == true);
        if (choosable != null)
            return choosable;

        // v0.6.7 (C-H3): the old fallback returned the lowest tier carrying ANY engine flag — after founding a
        // religion that is Tier 0 ("TenetTierUnavailable", already passed), so the whole panel/prompt showed
        // "Tier=0/TenetTierUnavailable" forever instead of the next tier with a follower threshold.
        // Derive the current tier from the viewer-own DTO and prefer the NEXT tier; only fall back to a later
        // tier (never to a passed one) and finally to any tier carrying a non-"TenetTierUnavailable" blocker.
        int currentTier = ActionAvailabilityEvaluator.ResolveCurrentTenetTier(religion);
        int nextTier = currentTier + 1;
        if (religion?.MaxTenetTierIndex >= 0 && nextTier > religion.MaxTenetTierIndex) return null;
        var next = tiers.FirstOrDefault(tier => tier.TierIndex == Math.Max(nextTier, 0) && HasUsableTierFacts(tier));
        if (next != null)
            return next;
        var forward = tiers.FirstOrDefault(tier => tier.TierIndex >= Math.Max(nextTier, 0) && HasUsableTierFacts(tier));
        if (forward != null)
            return forward;
        return tiers.FirstOrDefault(tier => tier.TierIndex >= Math.Max(nextTier, 0) && HasNonUnavailableBlockFlag(tier))
            ?? tiers.FirstOrDefault(tier => HasNonUnavailableBlockFlag(tier))
            ?? tiers.FirstOrDefault(tier => V065RenderFacts.HasEngineFlags(tier.FailureFlags));
    }

    /// <summary>v0.6.7 (C-H3): tier row carries a usable engine threshold / remaining count.</summary>
    private static bool HasUsableTierFacts(TenetTierInfoDto tier) =>
        tier.FollowersThreshold >= 0 || tier.NumberOfRemainingTenets >= 0;

    /// <summary>
    /// v0.6.7 (C-H3): tier carries a real blocker (not only the "not the next tier" marker) — used to pick the
    /// most informative row when the engine threshold columns are unavailable.
    /// </summary>
    private static bool HasNonUnavailableBlockFlag(TenetTierInfoDto tier)
    {
        string flags = tier.FailureFlags ?? string.Empty;
        if (!V065RenderFacts.HasEngineFlags(flags)) return false;
        return !flags.Trim().Equals("TenetTierUnavailable", StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatTenetTierCore(TenetTierInfoDto tier, bool verbose)
    {
        var parts = new List<string>(4);
        if (tier.FollowersThreshold >= 0)
            parts.Add($"FollowersThreshold={tier.FollowersThreshold}");
        if (tier.NumberOfRemainingTenets >= 0)
            parts.Add(tier.NumberOfTenets >= 0
                ? $"PoolTenetsRemaining={tier.NumberOfRemainingTenets}/{tier.NumberOfTenets}"
                : $"PoolTenetsRemaining={tier.NumberOfRemainingTenets}");
        else if (verbose && tier.NumberOfTenets >= 0)
            parts.Add($"PoolTenetsTotal={tier.NumberOfTenets}");
        if (verbose && !string.IsNullOrWhiteSpace(tier.TierDefinitionName))
            parts.Add($"Def={tier.TierDefinitionName.Trim()}");
        if (V065RenderFacts.HasEngineFlags(tier.FailureFlags))
            parts.Add($"Flags={V065RenderFacts.ShortFlag(tier.FailureFlags, 60)}");
        return $"Tier={tier.TierIndex}{(parts.Count > 0 ? $"({string.Join(",", parts)})" : string.Empty)}";
    }

    /// <summary>
    /// [L2.7]/[L2.3] religion progression lines (0-2): next tenet tier threshold/remaining/blocker from the
    /// engine tier table and the viewer-empire state-religion scale. Empty for legacy snapshots.
    /// </summary>
    public static List<string> BuildReligionProgressLines(ReligionCompleteState? religion)
    {
        var lines = new List<string>(2);
        if (religion == null)
            return lines;

        var tier = ResolveNextTenetTier(religion);
        if (tier != null)
        {
            string state = tier.CanChoose == true
                ? $"{FormatTenetTierCore(tier, verbose: false)}, CanChoose=`True`"
                : $"{FormatTenetTierCore(tier, verbose: false)}";
            lines.Add($"- **Tenet Tier Progress (engine `TenetTierInfo`)** (`pick_tenet`): {state}");
        }

        var scale = new List<string>(4);
        if (religion.FollowersCount >= 0)
            scale.Add($"EmpireFollowers={religion.FollowersCount}");
        if (religion.StateReligionTotalFollowersCount >= 0)
            scale.Add($"GlobalReligionFollowers={religion.StateReligionTotalFollowersCount}");
        if (religion.InfluencedTerritoryCount >= 0)
            scale.Add($"InfluencedTerrs={religion.InfluencedTerritoryCount}");
        if (religion.NumberOfEmpires >= 0)
            scale.Add($"EmpiresFollowing={religion.NumberOfEmpires}");
        if (scale.Count > 0)
            lines.Add($"- **State Religion Scale (viewer empire)**: {string.Join(", ", scale)}");
        return lines;
    }

    /// <summary>Viewer-empire state-religion scale tag for a panel/prompt header (unknown fields omitted).</summary>
    public static string FormatReligionScaleTag(ReligionCompleteState? religion)
    {
        if (religion == null)
            return string.Empty;
        var parts = new List<string>(4);
        if (religion.FollowersCount >= 0)
            parts.Add($"EmpireFollowers=`{religion.FollowersCount}`");
        if (religion.StateReligionTotalFollowersCount >= 0)
            parts.Add($"GlobalReligionFollowers=`{religion.StateReligionTotalFollowersCount}`");
        if (religion.InfluencedTerritoryCount >= 0)
            parts.Add($"InfluencedTerrs=`{religion.InfluencedTerritoryCount}`");
        if (religion.NumberOfEmpires >= 0)
            parts.Add($"EmpiresFollowing=`{religion.NumberOfEmpires}`");
        return parts.Count == 0 ? string.Empty : ", " + string.Join(", ", parts);
    }

    /// <summary>
    /// One panel line for the next engine tenet tier (threshold / remaining picks / CanChoose / blocker).
    /// Empty when the Bridge did not extract the tier table.
    /// </summary>
    public static string FormatNextTenetTierPanelLine(ReligionCompleteState? religion)
    {
        var tier = ResolveNextTenetTier(religion);
        if (tier == null)
            return string.Empty;
        return $"- **Next Tenet Tier (engine `TenetTierInfo`)**: {FormatTenetTierCore(tier, verbose: true)}, CanChoose=`{tier.CanChoose?.ToString() ?? "unknown"}`";
    }

    /// <summary>
    /// Engine tenet-tier facts for a panel tier header: the extracted follower threshold / remaining picks /
    /// engine blocker replace the legacy hard-coded thresholds when the Bridge supplied them.
    /// </summary>
    public static string FormatTenetTierPanelDetail(ReligionCompleteState? religion, int tierIndex)
    {
        var tier = (religion?.TenetTiers ?? new List<TenetTierInfoDto>())
            .FirstOrDefault(row => row != null && row.TierIndex == tierIndex);
        if (tier == null)
            return string.Empty;
        var parts = new List<string>(5);
        if (tier.FollowersThreshold >= 0)
            parts.Add($"EngineFollowersThreshold=`{tier.FollowersThreshold}`");
        if (tier.NumberOfRemainingTenets >= 0)
        {
            int curTier = religion is { StateReligionIndex: >= 0, IsAtheist: not true, IsSecular: not true }
                ? ActionAvailabilityEvaluator.ResolveCurrentTenetTier(religion)
                : -1;
            string slotTag = curTier >= 0 && tierIndex <= curTier ? " (Your Tier slot: ALREADY FILLED)" : string.Empty;
            parts.Add($"GlobalPoolRemaining=`{tier.NumberOfRemainingTenets}`{slotTag}");
        }
        if (tier.CanChoose.HasValue) parts.Add(tier.CanChoose.Value ? "CanChoose=`True`" : "CanChoose=`False`");
        if (V065RenderFacts.HasEngineFlags(tier.FailureFlags))
            parts.Add($"Flags=`{V065RenderFacts.ShortFlag(tier.FailureFlags, 60)}`");
        if (!string.IsNullOrWhiteSpace(tier.TierDefinitionName))
            parts.Add($"TierDef=`{tier.TierDefinitionName.Trim()}`");
        return string.Join(", ", parts);
    }

    /// <summary>Extracted follower threshold for a tier (preferred over the legacy hard-coded table); -1 = unknown.</summary>
    public static int ResolveTenetTierFollowersThreshold(ReligionCompleteState? religion, int tierIndex)
    {
        var tier = (religion?.TenetTiers ?? new List<TenetTierInfoDto>())
            .FirstOrDefault(row => row != null && row.TierIndex == tierIndex);
        return tier?.FollowersThreshold is int threshold && threshold>=0 ? threshold : -1;
    }

    /// <summary>Legacy predecessor label. No current prerequisite is derived from it.</summary>
    public static string FormatTenetPrereqTag(TenetDto? tenet)
    {
        if (tenet == null)
            return string.Empty;
        string previousName = tenet.PreviousTenetName?.Trim() ?? string.Empty;
        bool indexed = tenet.PreviousTenetIndex is int prior && IsKnown(prior);
        if (previousName.Length == 0 && !indexed)
            return string.Empty;
        string label = previousName.Length > 0
            ? OfficialEnglishLocalization.FormatDefinitionLabel(null, previousName).Trim()
            : $"Tenet#{tenet.PreviousTenetIndex}";
        if (label.Length == 0)
            label = $"Tenet#{tenet.PreviousTenetIndex}";
        // FormatDefinitionLabel may already backtick-quote an unresolved definition token; avoid double quoting.
        string quotedLabel = label.StartsWith("`", StringComparison.Ordinal) ? label : $"`{label}`";
        string indexTag = indexed ? $" (idx={tenet.PreviousTenetIndex})" : string.Empty;
        return $", PrevTenet={quotedLabel}{indexTag}";
    }

    /// <summary>Per-religion scale tag (influenced territories / dioceses / follower empires) for one religion row.</summary>
    public static string FormatReligionSummaryScaleTag(ReligionSummaryDto? religion)
    {
        if (religion == null)
            return string.Empty;
        var parts = new List<string>(3);
        if (religion.InfluencedTerritoryCount >= 0)
            parts.Add($"InfluencedTerrs=`{religion.InfluencedTerritoryCount}`");
        if (religion.DioceseCount >= 0)
            parts.Add($"Dioceses=`{religion.DioceseCount}`");
        if (religion.NumberOfEmpires >= 0)
            parts.Add($"EmpiresFollowing=`{religion.NumberOfEmpires}`");
        return parts.Count == 0 ? string.Empty : ", " + string.Join(", ", parts);
    }

    // =============================================================================================
    // Viewer-owned EmpireInfo UI facts (Meta.EmpireInfo / EmpireInfoExtraDto)
    // =============================================================================================

    private static string FormatCurrentTechnologyTag(CurrentTechnologyInfoDto? technology, bool verbose)
    {
        if (technology == null)
            return string.Empty;
        string name = FirstNonEmpty(technology.TechnologyDefinitionName, technology.LocalizedName);
        if (name.Length == 0 &&
            string.IsNullOrWhiteSpace(technology.TechnologyState) &&
            !ConstructionDuration.ObservedAmount(technology.ResearchCostExact, technology.ResearchCost).HasValue)
            return string.Empty;
        var parts = new List<string>(6);
        if (name.Length > 0)
            parts.Add($"`{name}`");
        if (!string.IsNullOrWhiteSpace(technology.TechnologyState))
            parts.Add($"State={technology.TechnologyState.Trim()}");
        if (ConstructionDuration.ObservedAmount(technology.ResearchCostExact, technology.ResearchCost) is decimal cost)
            parts.Add($"Cost={cost:0.###}");
        if (ConstructionDuration.ObservedAmount(technology.ResearchInvestedInPercentExact, technology.ResearchInvestedInPercent) is decimal invested)
            parts.Add($"Invested={invested * 100m:0.###}%");
        if (verbose && CityReadings.Value(technology.ResearchGainInPercentExact,
                technology.ResearchGainInPercent >= 0 ? technology.ResearchGainInPercent : null) is decimal gain)
            parts.Add($"Gain={gain * 100m:0.###}%");
        if (technology.NumberOfRemainingResearchTurn is >= 0 and < int.MaxValue)
            parts.Add($"ETA={technology.NumberOfRemainingResearchTurn}t");
        if (technology.TechnologyEraIndex is int techEra && IsKnown(techEra))
            parts.Add($"Era={technology.TechnologyEraIndex}");
        if (verbose && technology.IndexInQueue is int index && IsKnown(index))
            parts.Add($"QueueIndex={technology.IndexInQueue}");
        var unlocks = PlayerUnlockFacts.Current(technology).Where(u => !string.IsNullOrWhiteSpace(u)).ToList();
        if (unlocks.Count > 0)
            parts.Add($"Unlocks=[{string.Join("; ", unlocks)}]");
        var prereqs = (technology.PrerequisiteTechnologyNames ?? new List<string>()).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (prereqs.Count > 0)
            parts.Add($"Prereqs=[{string.Join(",", prereqs)}]");
        return parts.Count == 0 ? string.Empty : string.Join(", ", parts);
    }

    /// <summary>
    /// 0-3 compact lines rendered from the viewer-owned <see cref="EmpireInfoExtraDto"/>; only non-default
    /// values appear (a bridge/legacy view with an empty DTO renders nothing). <paramref name="compact"/> is used
    /// by the turn prompt, full detail by view_panel(economy).
    /// </summary>
    public static List<string> BuildEmpireInfoExtraLines(EmpireInfoExtraDto? info, bool compact, EmpireCompleteHumanView? view = null, bool highCapacity = false)
    {
        var lines = new List<string>(3);
        if (info == null)
            return lines;

        var ui = new List<string>(6);
        var agents = ConstructionDuration.ObservedAmount(info.CurrentAgentCountExact, info.CurrentAgentCount);
        var slots = ConstructionDuration.ObservedAmount(info.OverallAgentCountExact, info.OverallAgentCount);
        if (agents.HasValue || slots.HasValue)
            ui.Add(FormatAgentSlotsSummary(agents, slots, view));
        if (ConstructionDuration.ObservedAmount(info.StrategicResourceAccessCountExact, info.StrategicResourceAccessCount) is decimal strategic)
            ui.Add($"StrategicAccess={strategic:0.###}");
        if (ConstructionDuration.ObservedAmount(info.LuxuryResourceAccessCountExact, info.LuxuryResourceAccessCount) is decimal luxury)
            ui.Add($"LuxuryAccess={luxury:0.###}");
        bool stabilityAlreadyInMacro = compact && view?.Economy?.Stability is float es && float.IsFinite(es);
        if (!stabilityAlreadyInMacro && CityReadings.Value(info.EmpireStabilityExact, info.EmpireStability >= 0 ? info.EmpireStability : null) is decimal order)
            ui.Add(FormatEmpireStabilityEntry(order, info.EmpireStabilityDefinitionName, compact));
        if (IsKnown(info.CapitalSettlementIndex))
            ui.Add(FormatCapitalSettlementEntry(info.CapitalSettlementIndex, view));
        if (info.ChangeCapitalRemainingCooldown is >= 0 and < int.MaxValue)
            ui.Add($"ChangeCapitalCd={info.ChangeCapitalRemainingCooldown}t");
        if (ConstructionDuration.ObservedAmount(info.RevolutionTimerExact, info.RevolutionTimer) is decimal timer)
            ui.Add($"RevolutionIn={timer:0.###}t");
        if (ui.Count > 0)
            lines.Add(Clamp($"- **Empire UI Facts (`EmpireInfo`)**: {string.Join(", ", ui)}", compact ? 330 : 520));

        if (!compact)
        {
            var research = new List<string>(2);
            if (ConstructionDuration.ObservedAmount(info.ResearchStockExact, info.ResearchStock) is decimal stock)
                research.Add($"ResearchStock=`{stock:0.###}`");
            string currentTech = FormatCurrentTechnologyTag(info.CurrentTechnologyInfo, verbose: true);
            if (currentTech.Length > 0)
                research.Add($"CurrentTech={currentTech}");
            if (research.Count > 0)
                lines.Add(Clamp($"- **Empire Research (`EmpireInfo`)**: {string.Join(" | ", research)}", 560));
        }

        var unlock = new List<string>(3);
        var allSiegeUnits = (info.AvailableSiegeUnits ?? new List<EmpireAvailableSiegeUnitDto>()).Where(unit => unit != null).ToList();
        bool capSiegeUnits = compact && !highCapacity;
        var siegeUnits = (capSiegeUnits ? allSiegeUnits.Take(MaxRows) : allSiegeUnits)
            .Select(unit =>
            {
                string name = FirstNonEmpty(unit.LocalizedName, unit.UnitDefinitionName, "SiegeUnit");
                return ConstructionDuration.ObservedAmount(unit.CostExact, unit.Cost) is decimal cost ? $"{name}(Cost={cost:0.###} SiegeWorks)" : name;
            })
            .ToList();
        if (siegeUnits.Count > 0)
        {
            string suMore = capSiegeUnits && allSiegeUnits.Count > siegeUnits.Count ? $"; +{allSiegeUnits.Count - siegeUnits.Count} more in view_panel(tab=\"economy\")" : string.Empty;
            unlock.Add($"AvailableSiegeUnits=[{string.Join("; ", siegeUnits)}{suMore}]");
        }
        if (!compact)
        {
            var allArmySlots = (info.ArmyUnitSlotUnlockInfos ?? new List<EmpireArmyUnitSlotUnlockDto>()).Where(slot => slot != null).ToList();
            var armySlots = allArmySlots.Select(slot =>
            {
                string eraPrefix = slot.EraIndex is int era && IsKnown(era) ? $"Era {era}: " : string.Empty;
                string elemName = slot.UnlockedByDatatableElementName?.Trim() ?? string.Empty;
                string subName = slot.UnlockedBySubElementName?.Trim() ?? string.Empty;
                string source = elemName.Length > 0
                    ? OfficialEnglishLocalization.FormatDefinitionLabel(null, elemName)
                    : (!string.IsNullOrWhiteSpace(slot.UnlockedByDatatableElementType) ? slot.UnlockedByDatatableElementType.Trim() : "slot");
                return subName.Length > 0 ? $"{eraPrefix}{source} / {subName}" : $"{eraPrefix}{source}";
            }).ToList();
            if (armySlots.Count > 0)
                unlock.Add($"ArmySlotUnlocks=[{string.Join("; ", armySlots)}]");

            var allCatchup = (info.EraStarCatchupInfos ?? new List<EraStarCatchupInfoDto>()).Where(row => row != null).ToList();
            var catchup = allCatchup.Select(row =>
            {
                string rawName = FirstNonEmpty(row.EraStarCatchupDefinitionName, "CatchUp");
                string label = rawName.Equals("Fame_EraStar_Catchup", StringComparison.OrdinalIgnoreCase)
                    ? (OfficialEnglishLocalization.ResolveOfficialTitle(rawName) is { Length: > 0 } t && !t.Equals(rawName, StringComparison.OrdinalIgnoreCase) ? $"{t} (`{rawName}`)" : $"Competitive Spirit (`{rawName}`)")
                    : OfficialEnglishLocalization.FormatDefinitionLabel(null, rawName);
                var catchupParts = new List<string>(5) { label };
                if (ConstructionDuration.ObservedAmount(row.ScoreExact, row.Score) is decimal score) catchupParts.Add($"Score={score:0.###}");
                if (ConstructionDuration.ObservedAmount(row.ThresholdExact, row.Threshold) is decimal threshold) catchupParts.Add($"Threshold={threshold:0.###}");
                if (ConstructionDuration.ObservedAmount(row.PointsPerTurnExact, row.PointsPerTurn) is decimal pointsperturn) catchupParts.Add($"+{pointsperturn:0.###}/t");
                if (row.Level >= 0) catchupParts.Add($"Level={row.Level}");
                return string.Join("/", catchupParts);
            }).ToList();
            if (catchup.Count > 0)
                unlock.Add($"EraStarCatchup=[{string.Join("; ", catchup)}]");
        }
        if (unlock.Count > 0)
        {
            string unlockLine = $"- **Empire Unlocks & Siege Units (`EmpireInfo`)**: {string.Join(" | ", unlock)}";
            lines.Add(capSiegeUnits ? Clamp(unlockLine, 360) : unlockLine);
        }

        return lines;
    }

    private static string FormatAgentSlotsSummary(decimal? agents, decimal? slots, EmpireCompleteHumanView? view)
    {
        string baseText = $"Agents=`{CityReadings.Text(agents)}/{CityReadings.Text(slots)}`";
        if (!slots.HasValue)
            return baseText;

        decimal? hardCap = null;
        if (view != null)
        {
            var war = view.LateWarTelemetry;
            bool seatMatches = war != null && (!war.ViewerEmpireIndex.HasValue || view.Meta == null ||
                view.Meta.EmpireIndex < 0 || war.ViewerEmpireIndex.Value == view.Meta.EmpireIndex);
            if (seatMatches && war!.OwnAgentCap?.AgentHardCap is decimal cap && cap >= 0m)
                hardCap = cap;
            else
                hardCap = ConstructionDuration.ObservedAmount(view.Economy?.AgentHardCapExact, view.Economy?.AgentHardCap);
        }

        bool expansionInactive = view?.Diplomacy?.ExpansionActive == false;
        if (slots.Value == 0m)
        {
            var notes = new List<string>(3) { "active slots" };
            if (hardCap is > 0m)
                notes.Add($"AgentHardCap=`{CityReadings.Text(hardCap)}`");
            if (expansionInactive)
                notes.Add("espionage/consulate slots inactive");
            return $"{baseText} ({string.Join("; ", notes)})";
        }

        if (hardCap is > 0m && slots.Value != hardCap.Value)
            return $"{baseText} (active slots; AgentHardCap=`{CityReadings.Text(hardCap)}`)";

        return baseText;
    }

    public static List<string> BuildMercenaryLines(EconomyAndResourcesState? economy, int viewerEmpireIndex)
    {
        var lines = new List<string>();
        var contracts = (economy?.MercenaryInfos ?? new List<MercenaryInfoDto>())
            .Where(contract => MercenaryScope.Party(contract,viewerEmpireIndex))
            .GroupBy(contract=>contract.ArmyGuid).Where(group=>group.Count()==1).Select(group=>group.Single())
            .OrderBy(contract => contract.NumberOfTurnRemaining >= 0 ? contract.NumberOfTurnRemaining : int.MaxValue)
            .ToList();
        foreach (var contract in contracts)
        {
            string Party(int id) => id < 0 ? "unknown" : id == viewerEmpireIndex ? "YOU" : $"E{id}";
            var parts = new List<string>(5) { $"armyId=`{contract.ArmyGuid}`", $"Renter={Party(contract.RenterEmpireIndex)}", $"Lender={Party(contract.LenderEmpireIndex)}" };
            if (contract.OriginalLenderEmpireIndex >= 0 && contract.OriginalLenderEmpireIndex != contract.LenderEmpireIndex) parts.Add($"OriginalLender={Party(contract.OriginalLenderEmpireIndex)}");
            if (contract.NumberOfTurnRemaining is >= 0 and < int.MaxValue) parts.Add($"Remaining={contract.NumberOfTurnRemaining}t");
            if (contract.TurnWhenRentingStarted is >= 0 and < int.MaxValue) parts.Add($"Started=T{contract.TurnWhenRentingStarted}");
            if (contract.BattleThirdPartyReinforcement is bool joined) parts.Add($"ThirdPartyJoin={joined}");
            lines.Add($"- **Mercenary Contract** | {string.Join(", ", parts)}");
        }
        return lines;
    }

    /// <summary>Own-army mercenary contract duration tag (mirrors <see cref="ArmyCompleteState.MercenaryDurationInTurns"/>).</summary>
    public static string FormatArmyMercenaryTag(ArmyCompleteState? army)
    {
        if (army == null || army.MercenaryDurationInTurns is null or <= 0 or int.MaxValue)
            return string.Empty;
        return $", MercenaryContract=`{army.MercenaryDurationInTurns}`t";
    }

    // =============================================================================================
    // Battle report / reinforcements / bombard preview
    // =============================================================================================

    /// <summary>Visible (viewer-filtered) per-unit report rows only — never counts hidden rows.</summary>
    private static List<BattleReportUnitDto> VisibleReportUnits(BattleReportDto? report) =>
        (report?.Units ?? new List<BattleReportUnitDto>())
            .Where(unit => unit != null && unit.IsVisibleToViewer)
            .ToList();

    /// <summary>
    /// Compact [L2.1] battle telemetry suffix from the extracted <see cref="BattleCompleteState.Report"/> /
    /// <see cref="BattleCompleteState.Reinforcements"/> mounts: round count, engine kill attribution of the
    /// viewer-visible report units, third-party waiting flag, visible reinforcement count, and the explicit
    /// "bombard preview not available" marker (the read-only extractor never fabricates a preview).
    /// Empty when the Bridge attached none of them.
    /// </summary>
    public static string FormatBattleReportPromptSuffix(BattleCompleteState? battle, int viewerEmpireIndex)
    {
        if (battle == null)
            return string.Empty;
        var parts = new List<string>(4);

        var report = battle.Report;
        if (report != null && report.Available)
        {
            var sub = new List<string>(5);
            if (report.RoundCount is int round && IsKnown(round))
                sub.Add($"Rounds={report.RoundCount}");
            if (report.MaximumRoundPerTurn >= 0)
                sub.Add($"MaxRoundPerTurn={report.MaximumRoundPerTurn}");
            bool incomplete=report.Warnings?.Contains(BattleReportReadings.PartialRoster)==true;
            if (incomplete)sub.Add("OwnRoster=Incomplete");
            var units = VisibleReportUnits(report);
            if (units.Count > 0)
            {
                // Missing attributions cannot be included as zeros, even for one unit.
                string kills=!incomplete && units.All(unit=>unit.UnitsKilled is float n && IsKnown(n))
                    ? ViewerUnitFacts.Number(units.Sum(unit=>unit.UnitsKilled)) : "Unknown";
                int dead = units.Count(unit => unit.IsDead);
                sub.Add($"VisibleUnits={units.Count}{(dead > 0 ? $"/Dead={dead}" : string.Empty)}/Kills={kills}");
            }
            if (report.WaitingForThirdPartyReinforcement == true)
                sub.Add("Waiting3rdParty=True");
            if (report.IsAmbush == true)
                sub.Add("Ambush=True");
            var reportSupports = report.ExternalSupports ?? new List<BattleExternalSupportDto>();
            if (report.SupportRosterAvailable==true)
                sub.Add(report.SupportRosterComplete==true
                    ? $"OwnSupports={reportSupports.Count(x=>x.IsVisibleToViewer && x.EmpireIndex==viewerEmpireIndex)}"
                    : "OwnSupports=Incomplete");
            if (sub.Count > 0)
                parts.Add($"Report=({string.Join(",", sub)})");
        }

        var reinforcements = (battle.Reinforcements ?? new List<BattleReinforcementDto>())
            .Where(row => viewerEmpireIndex >= 0 && row != null && row.IsVisibleToViewer && row.EmpireIndex == viewerEmpireIndex)
            .ToList();
        if (reinforcements.Count > 0)
        {
            int canJoin = reinforcements.Count(row => row.EmpireIndex == viewerEmpireIndex && row.CanJoin == true);
            int unverified = reinforcements.Count(row => row.EmpireIndex == viewerEmpireIndex && row.OwnCandidate &&
                row.CanJoin != true && (!row.CanJoinHere.HasValue || row.DestinationTileIndex >= 0 && !row.CanJoinAtDestination.HasValue));
            int thirdParty = reinforcements.Count(row => row.IsThirdParty);
            string overlapNote = unverified > 0 && thirdParty > 0 ? "; subsets overlap OwnVisible" : string.Empty;
            parts.Add($"Reinforcements=(OwnVisible={reinforcements.Count},CanJoin={canJoin}{(unverified > 0 ? $",OwnJoinUnknown={unverified}" : "")}{(thirdParty > 0 ? $",ThirdPartyRole={thirdParty}" : string.Empty)}{overlapNote})");
        }

        bool viewerParticipant = battle.AttackerEmpireIndex == viewerEmpireIndex || battle.DefenderEmpireIndex == viewerEmpireIndex;
        if (viewerParticipant && battle.BombardPreview == null)
            parts.Add("BombardPreview=OnDemand(view_panel military bombard:<op>:<ownFormationId>:<unitId(s)>:<x>:<y>)");

        return parts.Count == 0 ? string.Empty : ", " + Clamp(string.Join(", ", parts), 340);
    }

    public static List<string> BuildBattleReportPanelLines(BattleCompleteState? battle, int viewerEmpireIndex, int worldWidth) =>
        BuildBattleReportPanelLinesCore(battle, viewerEmpireIndex, worldWidth, view: null, highCapacity: false);

    public static List<string> BuildBattleReportPanelLines(BattleCompleteState? battle, int viewerEmpireIndex, int worldWidth, bool highCapacity) =>
        BuildBattleReportPanelLinesCore(battle, viewerEmpireIndex, worldWidth, view: null, highCapacity: highCapacity);

    public static List<string> BuildBattleReportPanelLines(BattleCompleteState? battle, EmpireCompleteHumanView? view, bool highCapacity)
    {
        int viewerEmpireIndex = view?.Meta?.EmpireIndex is int seat && seat >= 0 ? seat : -1;
        int worldWidth = view?.Meta?.WorldWidth is int w && w > 0 ? w : ResolveWorldWidthFromBattle(battle);
        return BuildBattleReportPanelLinesCore(battle, viewerEmpireIndex, worldWidth, view, highCapacity: highCapacity);
    }

    private static List<string> BuildBattleReportPanelLinesCore(BattleCompleteState? battle, int viewerEmpireIndex, int worldWidth, EmpireCompleteHumanView? view, bool highCapacity = false)
    {
        var lines = new List<string>(4);
        if (battle == null) return lines;

        var report = battle.Report;
        if (report != null && report.Available)
        {
            var summary = new List<string>(5);
            if (!string.IsNullOrWhiteSpace(report.SimulationBattleState)) summary.Add($"State=`{report.SimulationBattleState.Trim()}`");
            summary.Add(FormatBattleReportRoundSegment(battle, report));
            if (report.AttackerEmpireIndex >= 0) summary.Add($"Attacker={FormatBattleReportActorLabel(view, report.AttackerEmpireIndex)}");
            if (report.DefenderEmpireIndex >= 0) summary.Add($"Defender={FormatBattleReportActorLabel(view, report.DefenderEmpireIndex)}");
            if (FormatBattleReportInitHex(report, worldWidth) is string initHex) summary.Add(initHex);
            if (report.WaitingForThirdPartyReinforcement == true) summary.Add("**WaitingForThirdPartyReinforcement=`True`**");
            if (report.IsAmbush == true) summary.Add("Ambush=`True`");
            if (report.Warnings?.Contains(BattleReportReadings.PartialRoster)==true) summary.Add(BattleReportReadings.PartialRoster);
            if (!battle.CanHumanInstantResolve.HasValue ||
                (report.CanHumanInstantResolve.HasValue && report.CanHumanInstantResolve.Value != battle.CanHumanInstantResolve.Value))
                summary.Add($"CanHumanInstantResolve=`{report.CanHumanInstantResolve?.ToString() ?? "Unknown"}`");
            if (report.BattleActionCount >= 0) summary.Add($"Actions=`{report.BattleActionCount}`");
            if (report.Attacker != null && report.Attacker.ThirdPartyReinforcementEmpireIndexes.Count > 0) summary.Add($"OriginalAttackerGroupThirdParties=[{string.Join(",", report.Attacker.ThirdPartyReinforcementEmpireIndexes.Select(index => FormatBattleReportActorLabel(view, index)))}]");
            if (report.Defender != null && report.Defender.ThirdPartyReinforcementEmpireIndexes.Count > 0) summary.Add($"OriginalDefenderGroupThirdParties=[{string.Join(",", report.Defender.ThirdPartyReinforcementEmpireIndexes.Select(index => FormatBattleReportActorLabel(view, index)))}]");
            lines.Add($"  - **Engine Battle Report**: {string.Join(", ", summary)}");

            var units = VisibleReportUnits(report);
            if (units.Count > 0)
            {
                IEnumerable<BattleReportUnitDto> shownUnits = highCapacity ? units : units.Take(8);
                string rows = string.Join("; ", shownUnits.Select(unit =>
                {
                    string name = FirstNonEmpty(OfficialEnglishLocalization.ResolveOfficialTitle(unit.DefinitionName, unit.LocalizedName), unit.DefinitionName, $"unitId={unit.UnitGuid}");
                    var detail = new List<string>(4);
                    if (unit.HealthRatio is >=0 and <=1) detail.Add($"HP={ViewerUnitFacts.Number(unit.HealthRatio * 100f)}%");
                    if (unit.AttackDamage is >=0) detail.Add($"Dmg={ViewerUnitFacts.Number(unit.AttackDamage)}");
                    if (unit.UnitsKilled is >=0) detail.Add($"Kills={ViewerUnitFacts.Number(unit.UnitsKilled)}");
                    if (unit.IsDead) detail.Add("DEAD");
                    if (unit.AtSea==true) detail.Add("AtSea");
                    return $"{FormatBattleReportActorLabel(view, unit.EmpireIndex)}:{name}({string.Join(",", detail)})";
                }));
                string rosterRef = battle.BattleGuid != 0UL ? $" — full roster: `view_panel(tab=\"military\", targetId=\"battle:{battle.BattleGuid}:roster\")`" : string.Empty;
                string more = !highCapacity && units.Count > 8 ? $" (+{units.Count - 8} more visible unit(s){rosterRef})" : rosterRef;
                lines.Add($"  - **Report Units (viewer-visible)**: {rows}{more}");
            }

            var supports = (report.ExternalSupports ?? new List<BattleExternalSupportDto>())
                .Where(support => report.SupportRosterAvailable==true && support != null && support.EmpireIndex==viewerEmpireIndex && support.IsVisibleToViewer)
                .ToList();
            if (supports.Count > 0)
            {
                string supportRows = string.Join("; ", supports.Select(support =>
                {
                    string name = (support.IsSquadron?"squadronId=":"armyId=")+support.EntityGuid;
                    string type = string.IsNullOrWhiteSpace(support.SupportType) ? "ExternalSupport" : support.SupportType.Trim();
                    return $"{type} {FormatBattleReportActorLabel(view, support.EmpireIndex)}:{name}(Units={support.UnitCount},Str={ViewerUnitFacts.Measure(support.CombatStrengthExact,support.CombatStrength)})";
                }));
                lines.Add($"  - **Own external support candidates**: {supportRows}");
            }
        }

        var reinforcements = (battle.Reinforcements ?? new List<BattleReinforcementDto>())
            .Where(row => viewerEmpireIndex >= 0 && row != null && row.IsVisibleToViewer && row.EmpireIndex == viewerEmpireIndex)
            .ToList();
        if (reinforcements.Count > 0)
        {
            static (bool IsThirdParty, string Reason)? CollapsibleRefusalReason(BattleReinforcementDto r) =>
                r.OwnCandidate && r.CanJoinHere == false && r.DestinationTileIndex < 0 &&
                BattleReinforcementDtoExtensions.PublicJoinRefusal(r.DirectJoinFailure)
                    ? (r.IsThirdParty, r.DirectJoinFailure!.Names[0]) : null;
            static (bool IsThirdParty, string Key)? CollapsibleUnconfirmedGroup(BattleReinforcementDto r) =>
                r.OwnCandidate && r.DestinationTileIndex < 0 &&
                (r.CanJoinHere == null || (r.CanJoinHere == false && !BattleReinforcementDtoExtensions.PublicJoinRefusal(r.DirectJoinFailure)))
                    ? (r.IsThirdParty, r.CanJoinHere == null ? "DirectJoin=Unknown" : "CannotDirectJoin") : null;
            var refusalGroups = new Dictionary<(bool IsThirdParty, string Reason), List<BattleReinforcementDto>>();
            var refusalOrder = new List<(bool IsThirdParty, string Reason)>();
            var unconfirmedGroups = new Dictionary<(bool IsThirdParty, string Key), List<BattleReinforcementDto>>();
            var unconfirmedOrder = new List<(bool IsThirdParty, string Key)>();
            foreach (var row in reinforcements)
            {
                if (CollapsibleRefusalReason(row) is { } reasonKey)
                {
                    if (!refusalGroups.TryGetValue(reasonKey, out var grp)) { refusalGroups[reasonKey] = grp = new(); refusalOrder.Add(reasonKey); }
                    grp.Add(row);
                }
                else if (CollapsibleUnconfirmedGroup(row) is { } uncKey)
                {
                    if (!unconfirmedGroups.TryGetValue(uncKey, out var grp)) { unconfirmedGroups[uncKey] = grp = new(); unconfirmedOrder.Add(uncKey); }
                    grp.Add(row);
                }
            }
            var collapsed = new HashSet<(bool IsThirdParty, string Reason)>(refusalOrder.Where(r => refusalGroups[r].Count >= 5));
            var collapsedUnc = new HashSet<(bool IsThirdParty, string Key)>(unconfirmedOrder.Where(r => unconfirmedGroups[r].Count >= 5));
            var inlineRows = new List<string>();
            foreach (var row in reinforcements)
            {
                if (CollapsibleRefusalReason(row) is { } rr && collapsed.Contains(rr)) continue;
                if (CollapsibleUnconfirmedGroup(row) is { } ur && collapsedUnc.Contains(ur)) continue;
                string role = string.IsNullOrWhiteSpace(row.Role) ? (row.IsThirdParty ? "ThirdParty" : "Reinforcement") : row.Role.Trim();
                var detail = new List<string>(3) { role };
                if (row.DistanceToBattle >= 0) detail.Add($"marker hex dist={row.DistanceToBattle}");
                if (!row.OwnCandidate) detail.Add("CanJoin=" + (row.CanJoin?.ToString() ?? "Unknown"));
                else
                {
                    detail.Add(ReinforcementReadout.Direct(row));
                    if (row.PositionJoinAllowed == false && BattleReinforcementDtoExtensions.PublicJoinRefusal(row.PositionJoinFailure))
                        detail.Add($"PositionBlocked={row.PositionJoinFailure!.Names[0]}");
                    if (row.DestinationTileIndex >= 0) detail.Add("JoinAtPosition=" + (row.CanJoinAtDestination?.ToString() ?? "Unknown"));
                }
                inlineRows.Add($"armyId=`{row.ArmyGuid}`({FormatBattleReportActorLabel(view, row.EmpireIndex)},{string.Join(",", detail)})");
            }
            bool hasHeader = inlineRows.Count > 0;
            if (hasHeader) lines.Add($"  - **Reinforcement Candidates (viewer-visible)**: {string.Join("; ", inlineRows)}");
            foreach (var reasonKey in refusalOrder.Where(collapsed.Contains))
            {
                var grp = refusalGroups[reasonKey];
                IEnumerable<BattleReinforcementDto> shown = highCapacity ? grp : grp.Take(30);
                string ids = string.Join(", ", shown.Select(r => r.ArmyGuid.ToString(CultureInfo.InvariantCulture)));
                string more = !highCapacity && grp.Count > 30 ? $", ... (+{grp.Count - 30} more)" : string.Empty;
                string tpPrefix = reasonKey.IsThirdParty ? "third-party " : string.Empty;
                string text = $"{grp.Count} {tpPrefix}armies cannot direct-join (`{reasonKey.Reason}`): [{ids}{more}]";
                lines.Add(hasHeader ? $"  - {text}" : $"  - **Reinforcement Candidates (viewer-visible)**: {text}");
                hasHeader = true;
            }
            foreach (var uncKey in unconfirmedOrder.Where(collapsedUnc.Contains))
            {
                var grp = unconfirmedGroups[uncKey];
                IEnumerable<BattleReinforcementDto> shown = highCapacity ? grp : grp.Take(30);
                string ids = string.Join(", ", shown.Select(r => r.ArmyGuid.ToString(CultureInfo.InvariantCulture)));
                string more = !highCapacity && grp.Count > 30 ? $", ... (+{grp.Count - 30} more)" : string.Empty;
                string tpPrefix = uncKey.IsThirdParty ? "third-party " : string.Empty;
                string text = $"{grp.Count} non-joining {tpPrefix}own armies (`{uncKey.Key}`): [{ids}{more}]";
                lines.Add(hasHeader ? $"  - {text}" : $"  - **Reinforcement Candidates (viewer-visible)**: {text}");
                hasHeader = true;
            }
        }

        bool viewerParticipant = battle.AttackerEmpireIndex == viewerEmpireIndex || battle.DefenderEmpireIndex == viewerEmpireIndex;
        if (viewerParticipant && battle.BombardPreview == null)
            lines.Add("  - Bombard preview on demand: call `view_panel(tab=\"military\", targetId=\"bombard:<op>:<ownFormationId>:<unitId(s)>:<x>:<y>\")`");
        return lines;
    }
}
