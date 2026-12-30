using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class LiveSocietyReadout
{
    public static bool Current(EmpireCompleteHumanView view) =>
        ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17);

    public static int? ObservedCultureTurn(EmpireCompleteHumanView view)
    {
        var first=view.EraAndCulture.NextFactionChoice?.FirstObservedPendingTurn;
        return first is >=0 && first<=view.Meta.Turn ? first : null;
    }

    public static string CultureActions(EmpireCompleteHumanView view)
    {
        var choice=view.EraAndCulture.NextFactionChoice;
        string name=ActionAvailabilityEvaluator.ResolvePendingCultureChoiceName(view);
        var calls=new List<string>();
        if (!string.IsNullOrWhiteSpace(name) && ActionAvailabilityEvaluator.HasPendingUnconfirmedCultureChoice(view))
        {
            string target=System.Text.Json.JsonSerializer.Serialize(name);
            if (choice?.CanConfirm==true) calls.Add($"`culture_transition(op=\"confirm\", target={target})` to confirm for turn end");
            if (choice?.CanCancel==true) calls.Add($"`culture_transition(op=\"cancel\", target={target})` to release the reservation");
        }
        return calls.Count>0 ? "Use "+string.Join(" or ",calls)+"." : "Refresh the cultures panel to check the reservation buttons.";
    }

    public static string CulturalTerritories(CultureAndCivicsState cc) =>
        cc?.CulturallyControlledTerritoryCount is int n && n>=0
            ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "unavailable";

    public static string Afford(bool? value) => value?.ToString() ?? "unknown";

    public static bool HasEnactedCivics(CultureAndCivicsState? cc) =>
        cc?.Civics != null && cc.Civics.Any(c => c != null && !string.IsNullOrWhiteSpace(c.ActiveChoiceName));

    public static bool IsEra0RepealNotApplicable(EmpireCompleteHumanView? view) =>
        view?.EraAndCulture?.CurrentEraIndex == 0 && !HasEnactedCivics(view.CultureAndCivics);

    public static decimal? Cost(CultureAndCivicsState cc,bool repeal=false)
    {
        decimal? exact=repeal?cc.CancelCivicInfluenceCostExact:cc.EnactCivicInfluenceCostExact;
        if (exact.HasValue)return exact>=0 ? exact : null;
        float? value=repeal?cc.CancelCivicInfluenceCost:cc.EnactCivicInfluenceCost;
        return value is >=0 and <int.MaxValue ? BalanceReading.Value(value.Value) : null;
    }

    public static string Price(CultureAndCivicsState cc,bool repeal=false) =>
        Cost(cc,repeal)?.ToString("G29",System.Globalization.CultureInfo.InvariantCulture) ?? "unknown";

    public static string FormatRulesCivicCosts(EmpireCompleteHumanView view)
    {
        var cc = view.CultureAndCivics;
        decimal? enactCost = Cost(cc, repeal: false);
        string enactText = enactCost.HasValue
            ? $"Enact {Price(cc)}, affordable {Afford(cc.CanAffordEnactCivic)}."
            : "Enact unknown.";
        decimal? repealCost = Cost(cc, repeal: true);
        string repealText = repealCost.HasValue
            ? $"Repeal {Price(cc, true)}, affordable {Afford(cc.CanAffordCancelCivic)}."
            : (IsEra0RepealNotApplicable(view) ? "Repeal N/A (no enacted civics)." : "Repeal unknown.");
        return $"Influence {Influence(view)}. {enactText} {repealText}";
    }

    public static string FormatPanelCivicCosts(EmpireCompleteHumanView view)
    {
        var cc = view.CultureAndCivics;
        decimal? enactCost = Cost(cc, repeal: false);
        string enactText = enactCost.HasValue
            ? $"**Next Single Civic Enact Cost**: `{Price(cc)}` Inf (`CanAfford={Afford(cc.CanAffordEnactCivic)}`; *recheck both prices after each decision*)"
            : "**Next Single Civic Enact Cost**: `unknown` Inf (*recheck both prices after each decision*)";
        decimal? repealCost = Cost(cc, repeal: true);
        string repealText = repealCost.HasValue
            ? $"**Repeal Cost**: `{Price(cc, true)}` Inf (`CanAfford={Afford(cc.CanAffordCancelCivic)}`)"
            : (IsEra0RepealNotApplicable(view)
                ? "**Repeal Cost**: `N/A` (no enacted civics)"
                : "**Repeal Cost**: `unknown` Inf");
        return $"{enactText} | {repealText}";
    }

    public static string FormatPromptCivicCosts(EmpireCompleteHumanView view)
    {
        var cc = view.CultureAndCivics;
        decimal? enactCost = Cost(cc, repeal: false);
        string enactText = enactCost.HasValue
            ? $"NextEnactCost=`{Price(cc)}` Inf (affordable={Afford(cc.CanAffordEnactCivic)}) [recheck after each civic]"
            : "NextEnactCost=`unknown` Inf [recheck after each civic]";
        decimal? repealCost = Cost(cc, repeal: true);
        string repealText = repealCost.HasValue
            ? $"RepealCost=`{Price(cc, true)}` Inf (affordable={Afford(cc.CanAffordCancelCivic)})"
            : (IsEra0RepealNotApplicable(view) ? "RepealCost=`N/A`" : "RepealCost=`unknown` Inf");
        return $"{enactText}, {repealText}";
    }

    public static string Influence(EmpireCompleteHumanView view) =>
        BalanceReading.Influence(view.Economy)?.ToString("G29",System.Globalization.CultureInfo.InvariantCulture) ?? "unknown";

    public static string Enactment(EmpireCompleteHumanView view,CivicStateDto c,bool compact)
    {
        var cc=view.CultureAndCivics;
        if (!c.CanEnactNow)return $"Status={c.Status} [{c.ActivateFailureFlags}]";
        if (Current(view) && c.Choices.Count==0)return "No choice index reported for this civic.";
        if (cc.CanAffordEnactCivic==false)
            return $"CanAfford=False, cost `{Price(cc)}` Inf (Stock=`{Influence(view)}`)";
        if (cc.CanAffordEnactCivic!=true)
            return "Eligible, affordability unknown. The game checks the price on enactment.";
        return compact?"**CAN ENACT NOW (`enact_civic`)**":"**READY TO ENACT (`enact_civic`)**";
    }

    // Only recordings without the new axes and ruler fields may use the legacy game scale.
    public static string Shift(CivicChoiceDto choice,bool live=false)
    {
        if (choice.ShiftDelta is not int delta || string.IsNullOrWhiteSpace(choice.ShiftAxis))
            return live ? "" : choice.IdeologicalShift ?? "";
        string axis=string.IsNullOrWhiteSpace(choice.LocalizedShiftAxis) || choice.LocalizedShiftAxis.StartsWith('%')
            ? choice.ShiftAxis : choice.LocalizedShiftAxis;
        return $"{axis} {delta:+0;-0;0}";
    }

    public static bool UsesGameRules(CultureAndCivicsState cc) =>
        cc.AxesUnlocked.HasValue || cc.IdeologicalAxes.Any(a => a.Sections != null);

    public static string Summary(CultureAndCivicsState cc, bool detailed, bool liveView = false)
    {
        if (cc.AxesUnlocked == false) return "Ideological axes are locked for this empire.";
        bool nativeRead = liveView || cc.CivicEffectsPopulatedByBridge == true ||
            cc.IdeologicalAxes.Any(a => a.Sections != null && a.Sections.Any(s => s.EffectLines is { Count: > 0 }));
        string combination = cc.CombinationUnlocked switch
        {
            false => "Combination locked",
            true when !string.IsNullOrWhiteSpace(cc.ActiveCombination) => "Combination=" + cc.ActiveCombination,
            _ => "Combination unavailable"
        };
        return combination + (detailed ? "\n" : " | ") +
            string.Join(detailed ? "\n" : "; ", cc.IdeologicalAxes.Select(ax => Axis(ax, detailed, nativeRead)));
    }

    private static string Span(IdeologySectionDto section) =>
        $"[{section.Minimum:+0;-0;0}..{section.Maximum:+0;-0;0}]";

    private static string Effect(IdeologySectionDto section, bool skipLegacyFallback)
    {
        if (section.EffectLines is { Count: > 0 })
        {
            var native = section.EffectLines
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Select(l => EnginePanelInspector.StripFlavorLoreParenthetical(l) ?? l.Trim())
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            return string.Join(", ", native);
        }
        if (skipLegacyFallback)
            return string.Empty;
        var lines = (section.PublicDescriptors ?? new List<string>()).Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => EnginePanelInspector.StripFlavorLoreParenthetical(
                OfficialEnglishLocalization.ResolveOfficialDescription(n, 160, includeFlavorLore: false)) ?? n)
            .Distinct();
        return string.Join(", ", lines);
    }

    public static bool IsAxisKey(string? key) =>
        key is { Length: <=100 } && key.Length>"IdeologicalAxis_".Length &&
        key.StartsWith("IdeologicalAxis_",StringComparison.Ordinal) &&
        key.All(c=>c=='_' || char.IsAsciiLetterOrDigit(c));

    public static string Axis(IdeologicalAxisDto ax, bool detailed, bool skipLegacyFallback = false)
    {
        string label = OfficialEnglishLocalization.ToPureEnglishName(ax.LocalizedAxisName, ax.AxisName);
        string text = $"{label} value={ax.Value}, orientation={ax.OrientationName}";
        if (!ax.IsActive) return text + " (inactive)";
        string key = detailed && IsAxisKey(ax.AxisName) && !label.Contains(ax.AxisName,StringComparison.Ordinal)
            ? $" | definitionName={ax.AxisName}" : "";
        var sections = ax.Sections;
        if (sections == null || sections.Count == 0) return text + " (thresholds unavailable)" + key;
        int current = sections.FindIndex(s => s.Minimum <= ax.Value && ax.Value <= s.Maximum &&
            s.SectionIndex == ax.SectionIndex && s.Orientation == ax.OrientationName);
        if (current < 0) return text + " (section unverified)" + key;
        var active = sections[current];
        text += $" {Span(active)}";
        string effect = Effect(active, skipLegacyFallback);
        if (effect.Length > 0) text += " | ActiveBonus=" + effect;
        if (current > 0)
        {
            int lower = sections[current - 1].Maximum;
            text += $", lower at {lower} ({lower - ax.Value:+0;-0;0})";
        }
        if (current + 1 < sections.Count)
        {
            int higher = sections[current + 1].Minimum;
            text += $", higher at {higher} ({higher - ax.Value:+0;-0;0})";
        }
        string adj = FormatAdjacentBandBonuses(sections, current, detailed, skipLegacyFallback);
        if (!detailed || sections.Count <= 1) return text + adj + key;
        var inactive = sections.Where((_, idx) => idx != current)
            .Select(s => $"{s.Orientation} {Span(s)}");
        return text + " | Inactive bands: " + string.Join(", ", inactive) + adj + FormatAllInactiveBandDetails(sections, current, skipLegacyFallback) + key;
    }

    private static string FormatAdjacentBandBonuses(List<IdeologySectionDto> sections, int current, bool detailed, bool skipLegacyFallback)
    {
        var parts = new List<string>(2);
        void Add(string dir, int idx)
        {
            if (idx < 0 || idx >= sections.Count) return;
            var s = sections[idx];
            if (!skipLegacyFallback && s.EffectLines is not { Count: > 0 }) return;
            string fx = Effect(s, skipLegacyFallback);
            string? desc = s.PublicDescriptors?.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
            if (fx.Length == 0 && (!detailed || string.IsNullOrEmpty(desc))) return;
            string body = fx.Length > 0 ? fx : "bonus unreported";
            string idTag = detailed && !string.IsNullOrEmpty(desc) ? $" [id={desc}]" : string.Empty;
            parts.Add($"{dir} ({s.Orientation} {Span(s)}): {body}{idTag}");
        }
        Add("lower", current - 1);
        Add("higher", current + 1);
        return parts.Count == 0 ? string.Empty : " | AdjacentBonuses: " + string.Join("; ", parts);
    }

    private static string FormatAllInactiveBandDetails(List<IdeologySectionDto> sections, int current, bool skipLegacyFallback)
    {
        var parts = new List<string>();
        for (int i = 0; i < sections.Count; i++)
        {
            if (i == current) continue;
            var s = sections[i];
            if (!skipLegacyFallback && s.EffectLines is not { Count: > 0 }) continue;
            string fx = Effect(s, skipLegacyFallback);
            string? desc = s.PublicDescriptors?.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
            if (fx.Length == 0 && string.IsNullOrEmpty(desc)) continue;
            string body = fx.Length > 0 ? fx : "bonus unreported";
            string idTag = !string.IsNullOrEmpty(desc) ? $" [id={desc}]" : string.Empty;
            parts.Add($"{s.Orientation} {Span(s)}: {body}{idTag}");
        }
        return parts.Count == 0 ? string.Empty : " | BandDetails: " + string.Join("; ", parts);
    }

    public static string Conversion(ReligionSummaryDto r,EmpireCompleteHumanView? view=null) =>
        r.ConversionKnown == false || view!=null && Current(view) && r.ConversionKnown!=true
            ? "Unknown" : r.CanConvertTo?.ToString() ?? "Unknown";

    public static bool CanAdopt(EmpireCompleteHumanView v,ReligionSummaryDto r) =>
        r.ReligionIndex>=0 && r.ReligionIndex!=v.Religion.StateReligionIndex && r.CanConvertTo==true &&
        (Current(v) ? r.ConversionKnown==true : r.ConversionKnown!=false) &&
        v.Religion.KnownReligions.Count(k=>k.ReligionIndex==r.ReligionIndex)==1;

    public static IEnumerable<ReligionSummaryDto> Religions(EmpireCompleteHumanView view)
    {
        var rel=view.Religion;
        // Contact was filtered at the Bridge. A known faith may have no local
        // followers, leader or translated name and still have a conversion button.
        return rel.KnownReligions.Where(r=>r.ReligionIndex>=0 && (Current(view) || r.CanConvertTo==true ||
            r.FollowersCount>0 || r.HolySitesCount>0 || r.ReligionIndex==rel.StateReligionIndex ||
            !string.IsNullOrWhiteSpace(r.Name) && !r.Name.Contains("Unknown",StringComparison.OrdinalIgnoreCase) && r.LeaderEmpireIndex>=0));
    }

    // DepartmentOfReligion tests the entire faith, not only the viewer's local
    // followers. Keep the native decision even if either counter is unavailable.
    public static string TenetReadings(EmpireCompleteHumanView view)
    {
        if (!Current(view) || view.UnavailableSections?.Contains("Domain7.Religion")!=false ||
            view.Meta?.SandboxFrame is not >=0 || view.Religion is not {StateReligionIndex:>=0} r ||
            r.KnownReligions?.Where(x=>x?.ReligionIndex==r.StateReligionIndex).Take(2).ToArray() is not [var summary] ||
            r.TenetTiers?.Where(y=>y?.CanChoose!=null).Take(2).ToArray() is not [var tier] ||
            tier.TierIndex<=0 || r.CurrentTierIndex is not int current || current<0 || tier.TierIndex-1!=current ||
            summary.Tier!=current || summary.LeaderEmpireIndex!=view.Meta.EmpireIndex)return "";
        static string Count(int? n)=>n is >=0 and <int.MaxValue ? n.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "unknown";
        string local=summary.ViewerFollowers.HasValue && r.FollowersCount.HasValue &&
            summary.ViewerFollowers!=r.FollowersCount ? "unknown" : Count(summary.ViewerFollowers??r.FollowersCount);
        return $"F{view.Meta.SandboxFrame} religionId={r.StateReligionIndex}, Tier {tier.TierIndex}. "+
            $"Religion-wide followers={Count(summary.FollowersCount)}, threshold={Count(tier.FollowersThreshold)}, "+
            $"followers in your empire={local}, CanChoose={tier.CanChoose}.";
    }

    public static string LocalReligion(ReligionSummaryDto r)
    {
        if (r.ViewerFollowers == null && r.ViewerInfluencedTerritories == null && r.ViewerHolySites == null)
            return "";
        static string N(int? value) => value is >= 0 ? value.Value.ToString() : "?";
        return $" | In your empire: followers={N(r.ViewerFollowers)}, influenced territories={N(r.ViewerInfluencedTerritories)}, holy sites={N(r.ViewerHolySites)}";
    }

    public static bool IsAtheism(ReligionCompleteState rel, ReligionSummaryDto summary,EmpireCompleteHumanView? view=null) =>
        rel.AtheistReligionIndex.HasValue ? rel.AtheistReligionIndex == summary.ReligionIndex :
        (view==null || !Current(view)) && summary.Tier < 0 && summary.LeaderEmpireIndex is not >=0;
}
