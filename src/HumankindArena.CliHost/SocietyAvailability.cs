using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class ActionAvailabilityEvaluator
{
    public static bool IsIrreversibleCivic(CivicStateDto civic, EmpireCompleteHumanView? view) =>
        civic.IsReversible is bool reversible ? !reversible :
        view != null && !LiveSocietyReadout.Current(view) && OfficialEnglishLocalization.IsIrreversibleCivic(civic.DefinitionName);

    internal static string FoundingPopulation(ReligionCompleteState religion, decimal? total, EmpireCompleteHumanView? view)
    {
        string totalText = EnginePanelInspector.FormatPopulationReading(total);
        if (religion.FirstReligionPopulationThreshold is int threshold && threshold >= 0)
            return $"{totalText}/{threshold}";
        return religion.CanCreateFirstReligion.HasValue || view == null || LiveSocietyReadout.Current(view)
            ? totalText
            : $"{totalText}/10"; // Pre-flag recordings.
    }

    public static bool CanFoundPantheon(EmpireCompleteHumanView view) =>
        view.Religion.CanCreateFirstReligion ??
            (!LiveSocietyReadout.Current(view) &&
             EnginePanelInspector.ResolveNativeTotalPopulation(view) is decimal total &&
             view.Religion.FirstReligionPopulationThreshold is int threshold && threshold >= 0 &&
             total >= threshold);

    public static int ResolveMaxTenetTier(ReligionCompleteState religion, EmpireCompleteHumanView? view)
    {
        if (religion.MaxTenetTierIndex >= 0) return religion.MaxTenetTierIndex;
        // Partial modern snapshots cannot establish a ceiling. For old recordings use the last
        // defined tenet only when the complete tier table was not recorded at all.
        return religion.CanCreateFirstReligion.HasValue || religion.TenetTiers.Count != 0 || view == null || LiveSocietyReadout.Current(view)
            ? -1 : religion.Tenets.Select(t => t.TierIndex).DefaultIfEmpty(-1).Max();
    }

    public static bool IsTenetCandidate(TenetDto tenet, int tier) =>
        tier >= 0 && tenet.TierIndex == tier && tenet.IsAvailable && tenet.OwnerReligionIndex is not >=0
            && !string.IsNullOrWhiteSpace(tenet.DefinitionName)
            && (tier == 0 || tenet.NextTenetCheckKnown!=false && !V065RenderFacts.HasEngineFlags(tenet.ChooseFailureFlags))
            && (tier == 0 || tenet.NextTenetCheckKnown==true || tenet.RemainingTenets != 0);

    public static int ResolveTenetTierFollowerThreshold(ReligionCompleteState? religion, int tierIndex) =>
        ResolveTenetTierFollowerThreshold(religion, tierIndex, view: null);

    public static int ResolveTenetTierFollowerThreshold(ReligionCompleteState? religion, int tierIndex, EmpireCompleteHumanView? view)
    {
        if (religion == null) return ResolveUnknownTenetThreshold();
        var tier = ResolveTenetTierInfo(religion, tierIndex);
        if (tier?.FollowersThreshold is int level && level>=0) return level;
        var tenet = religion.Tenets.FirstOrDefault(t => t.TierIndex == tierIndex && t.FollowersThreshold >= 0);
        if (tenet?.FollowersThreshold is int threshold) return threshold;
        // Early recordings predate tier and founding data. Only their first tier is known.
        return view != null && !LiveSocietyReadout.Current(view) && tierIndex == 1 && !religion.CanCreateFirstReligion.HasValue &&
               religion.MaxTenetTierIndex < 0 && religion.TenetTiers.Count == 0 ? 25 : ResolveUnknownTenetThreshold();
    }

    /// <summary>@native-sentinel Returns -1 when follower threshold is unavailable.</summary>
    private static int ResolveUnknownTenetThreshold() => -1;
}
