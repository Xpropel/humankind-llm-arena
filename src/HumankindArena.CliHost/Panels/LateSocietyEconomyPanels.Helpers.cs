using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LateSocietyEconomyPanels
{
    private static string FormatPollutionLevel(int? level, string? levelName = null)
    {
        if (!level.HasValue) return "unknown";
        if (level.Value < 0)
            return !string.IsNullOrWhiteSpace(levelName) ? TextVal(levelName) : "None (below L0)";
        return level.Value.ToString(CultureInfo.InvariantCulture);
    }

    private static string FormatClimateDisabledTotalsNote(ClimateAndTimelineDto climate)
    {
        if (climate.IsPollutionDisabled != true) return string.Empty;
        return EnginePanelInspector.IsAtmospherePollutionActive(climate)
            ? " (EndGame trigger DISABLED; Atmosphere tiers active — does NOT trigger endgame)"
            : " (inactive — Pollution disabled in this match; does NOT trigger endgame)";
    }

    private static string FormatAtmosphereLevelStatusSuffix(ClimateAndTimelineDto climate)
    {
        string levelNameTag = !string.IsNullOrWhiteSpace(climate.AtmospherePollutionLevelName)
            ? $", LevelName=`{TextVal(climate.AtmospherePollutionLevelName)}`"
            : string.Empty;
        string statusNameTag = !string.IsNullOrWhiteSpace(climate.AtmospherePollutionStatusName)
            ? $", Status=`{TextVal(climate.AtmospherePollutionStatusName)}`"
            : string.Empty;
        return levelNameTag + statusNameTag;
    }

    private static string FormatAtmosphereNextAndEtaSuffix(ClimateAndTimelineDto climate)
    {
        string nextThrPart = climate.NextAtmospherePollutionThresholdExact.HasValue
            ? $", NextThreshold=`{Num(climate.NextAtmospherePollutionThresholdExact)}`"
            : string.Empty;
        string etaPart;
        if (climate.IsPollutionDisabled == true && !EnginePanelInspector.IsAtmospherePollutionActive(climate))
        {
            etaPart = climate.NextAtmospherePollutionThresholdExact.HasValue || climate.TurnsToNextAtmosphereThresholdExact.HasValue
                ? ", TurnsToNextThreshold=`inactive (pollution disabled)`"
                : string.Empty;
        }
        else if (climate.TurnsToNextAtmosphereThresholdExact.HasValue)
        {
            etaPart = $", TurnsToNextThreshold=`{Num(climate.TurnsToNextAtmosphereThresholdExact)}`";
        }
        else if (climate.NextAtmospherePollutionThresholdExact.HasValue)
        {
            etaPart = climate.WorldAtmospherePollutionNetExact is <= 0m && climate.WorldAtmospherePollutionStockExact.HasValue
                ? ", TurnsToNextThreshold=`no increase (net <= 0)`"
                : ", TurnsToNextThreshold=`unknown`";
        }
        else
        {
            etaPart = string.Empty;
        }
        return nextThrPart + etaPart;
    }

    private static void AppendAtmospherePollutionLadder(StringBuilder sb, ClimateAndTimelineDto climate)
    {
        if (climate.AtmospherePollutionTiers is not { Count: > 0 }) return;
        sb.AppendLine($"- **Atmosphere Pollution Ladder ({climate.AtmospherePollutionTiers.Count})**:");
        foreach (var tier in climate.AtmospherePollutionTiers)
        {
            if (tier == null) continue;
            string bonusTag = tier.TopPolluterFameBonusExact.HasValue
                ? $", TopPolluterFameBonus=`{Signed(tier.TopPolluterFameBonusExact)}`"
                : string.Empty;
            sb.AppendLine(
                $"  - L{tier.Level}: Name=`{TextVal(tier.LevelName)}`, Status=`{TextVal(tier.StatusName)}`, " +
                $"Threshold=`{Num(tier.ThresholdExact)}`{bonusTag}");
        }
    }

    private static string FormatTerritoryLivePollutionTag(TerritoryFaithDetailDto t) =>
        t.LivePollutionNetExact.HasValue || t.LivePollutionLevel.HasValue ||
        !string.IsNullOrWhiteSpace(t.LivePollutionStatus) || t.NextTerritoryPollutionThresholdExact.HasValue
            ? $", LivePollNet=`{Signed(t.LivePollutionNetExact)}`, " +
              $"LivePollLevel=`{FormatPollutionLevel(t.LivePollutionLevel)}`, " +
              $"LivePollStatus=`{TextVal(t.LivePollutionStatus)}`, " +
              $"NextTerrPollThreshold=`{Num(t.NextTerritoryPollutionThresholdExact)}`"
            : string.Empty;

    private static string FormatTransitSummaryForLateSociety(
        EmpireCompleteHumanView? view, List<TransitLineDto>? links)
    {
        var valid = (links ?? new List<TransitLineDto>()).Where(l => l != null).ToList();
        if (valid.Count < 6)
            return FormatTransitNetwork(view, links);
        int active = valid.Count(l => string.Equals(l.PathResultStatus?.Trim(), "Success", StringComparison.OrdinalIgnoreCase));
        int failed = valid.Count(l => string.Equals(l.PathResultStatus?.Trim(), "Fail", StringComparison.OrdinalIgnoreCase));
        int other = valid.Count - active - failed;
        string byKind = string.Join(", ", valid.GroupBy(l => TextVal(l.TransitKind))
            .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}={g.Count()}"));
        string statusPart = other > 0 ? $"{active} active, {failed} failed, {other} other" : $"{active} active, {failed} failed";
        return $"### Explored Transit Links ({valid.Count})\n" +
               $"- **Trade Transit Links**: {valid.Count} total ({statusPart}; {byKind}) — full transit breakdown via `view_panel(tab=\"economy\", targetId=\"transit\")` (or `transit:terr:<id>`).";
    }

    private static string FormatNationalProjectBonusNote(EmpireCompleteHumanView? view,NationalProjectBonusDto p)
    {
        if(view?.Meta==null || p.ProjectGuid is not >0 || string.IsNullOrWhiteSpace(p.NationalProjectFamily))return "";
        var matches=view.WondersAndProjects?.NationalProjects?.Where(n=>n.IsOwnEmpire &&
            n.EmpireIndex==view.Meta.EmpireIndex && n.Guid==p.ProjectGuid &&
            n.Family==p.NationalProjectFamily).Take(2).ToArray();
        if(matches?.Length!=1)return "";
        var observed=matches[0];
        return (observed.IterationCount>=0 ? $" | FamilyIterations={observed.IterationCount}" : "")+
            (observed.IsPlacedOnTerrain.HasValue ? $" | ActiveSite={observed.IsPlacedOnTerrain}" : "");
    }
}
