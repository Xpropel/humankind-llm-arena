using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static void AppendEconomyPollutionLadderAndTerritories(
        StringBuilder stringBuilder, EmpireCompleteHumanView view, bool lateSocSeatOk)
    {
        if (!lateSocSeatOk) return;
        if (view.LateSocietyEconomy?.ClimateAndTimeline is { } climate)
        {
            bool hasLadderInfo = !string.IsNullOrWhiteSpace(climate.AtmospherePollutionLevelName) ||
                !string.IsNullOrWhiteSpace(climate.AtmospherePollutionStatusName) ||
                climate.NextAtmospherePollutionThresholdExact.HasValue ||
                climate.TurnsToNextAtmosphereThresholdExact.HasValue ||
                climate.AtmospherePollutionTiers is { Count: > 0 };
            if (hasLadderInfo)
            {
                string? trimmedLevelName = !string.IsNullOrWhiteSpace(climate.AtmospherePollutionLevelName)
                    ? climate.AtmospherePollutionLevelName.Trim()
                    : null;
                string curStatus = !string.IsNullOrWhiteSpace(climate.AtmospherePollutionStatusName)
                    ? $" / Status=`{climate.AtmospherePollutionStatusName.Trim()}`"
                    : string.Empty;
                string currentPart;
                if (climate.AtmospherePollutionLevel is int curLevelVal)
                {
                    if (curLevelVal < 0)
                    {
                        string belowLabel = trimmedLevelName ?? "None (below L0)";
                        currentPart = $"Current=`{belowLabel}`{curStatus}";
                    }
                    else
                    {
                        string curName = trimmedLevelName ?? "unknown";
                        currentPart = $"Current=`L{curLevelVal}` (`{curName}`{curStatus})";
                    }
                }
                else
                {
                    string curName = trimmedLevelName ?? "unknown";
                    currentPart = $"Current=`Lunknown` (`{curName}`{curStatus})";
                }
                int maxTierLevel = climate.AtmospherePollutionTiers is { Count: > 0 }
                    ? climate.AtmospherePollutionTiers.Max(t => t.Level)
                    : int.MinValue;
                bool isMaxTierReached = !climate.NextAtmospherePollutionThresholdExact.HasValue &&
                    climate.AtmospherePollutionTiers is { Count: > 0 } &&
                    climate.AtmospherePollutionLevel is int curMaxLv &&
                    curMaxLv >= maxTierLevel;
                string nextPart;
                if (climate.NextAtmospherePollutionThresholdExact.HasValue)
                {
                    string etaText;
                    if (climate.IsPollutionDisabled == true && !IsAtmospherePollutionActive(climate))
                        etaText = "inactive (pollution disabled)";
                    else if (climate.TurnsToNextAtmosphereThresholdExact is decimal eta)
                        etaText = $"`{Math.Ceiling(eta):0}`t (exact=`{eta:0.###}`t)";
                    else if (climate.WorldAtmospherePollutionNetExact is <= 0m && climate.WorldAtmospherePollutionStockExact.HasValue)
                        etaText = "no increase (net <= 0)";
                    else
                        etaText = "unknown";
                    nextPart = $" | NextThreshold=`{climate.NextAtmospherePollutionThresholdExact.Value:0.###}` | NativeETA={etaText}";
                }
                else if (isMaxTierReached)
                {
                    nextPart = $" | NextThreshold=MaxTierReached (none — already above L{maxTierLevel} threshold)";
                }
                else
                {
                    nextPart = string.Empty;
                }
                string tiersPart = climate.AtmospherePollutionTiers is { Count: > 0 }
                    ? " | Ladder=[" + string.Join("; ", climate.AtmospherePollutionTiers.Select(t =>
                    {
                        string tLbl = !string.IsNullOrWhiteSpace(t.LevelName) ? t.LevelName.Trim() : $"L{t.Level}";
                        string tStatus = !string.IsNullOrWhiteSpace(t.StatusName) ? $"/{t.StatusName.Trim()}" : string.Empty;
                        string tThr = t.ThresholdExact.HasValue ? t.ThresholdExact.Value.ToString("0.###", CultureInfo.InvariantCulture) : "unknown";
                        string curTag = climate.AtmospherePollutionLevel is int curLv && t.Level == curLv
                            ? (isMaxTierReached ? " [CURRENT / MAX TIER REACHED]" : " [CURRENT]")
                            : string.Empty;
                        return $"L{t.Level} {tLbl}{tStatus}@{tThr}{curTag}";
                    })) + "]"
                    : string.Empty;
                var sharedStatusLabels = climate.AtmospherePollutionTiers is { Count: > 0 }
                    ? CurrentRulesPanel.FindSharedPollutionStatusLabels(climate.AtmospherePollutionTiers.Select(t => t?.StatusName))
                    : new List<string>();
                string sharedNote = sharedStatusLabels.Count > 0
                    ? $" (note: the engine applies the shared status label \"{string.Join("\", \"", sharedStatusLabels)}\" across tiers while severity differs by level; the active tier is marked [CURRENT])"
                    : string.Empty;
                stringBuilder.AppendLine($"  - *Atmosphere Pollution Ladder*: {currentPart}{nextPart}{tiersPart}{sharedNote}");
            }
        }
        if (view.LateSocietyEconomy?.ReligionBarriersAndTerritories?.TerritoryFaithDetails is { Count: > 0 } terrDetails)
        {
            var ownTerrSet = (view.Map?.ExploredTerritories ?? new List<TerritoryCompleteState>())
                .Where(t => t != null && t.OwnerEmpireIndex == view.Meta.EmpireIndex)
                .Select(t => t.TerritoryIndex)
                .ToHashSet();
            var liveOwnTerrs = terrDetails
                .Where(t => t != null && t.TerritoryIndex is int tid && ownTerrSet.Contains(tid) &&
                    (t.LivePollutionNetExact.HasValue || t.LivePollutionLevel.HasValue ||
                     !string.IsNullOrWhiteSpace(t.LivePollutionStatus) || t.NextTerritoryPollutionThresholdExact.HasValue))
                .OrderBy(t => t.TerritoryIndex)
                .ToList();
            if (liveOwnTerrs.Count > 0)
            {
                string terrParts = string.Join("; ", liveOwnTerrs.Select(t =>
                {
                    string netTxt = t.LivePollutionNetExact.HasValue ? t.LivePollutionNetExact.Value.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture) : "unknown";
                    string lvlTxt = t.LivePollutionLevel.HasValue
                        ? (t.LivePollutionLevel.Value < 0 ? "None (below L0)" : t.LivePollutionLevel.Value.ToString(CultureInfo.InvariantCulture))
                        : "unknown";
                    string stTxt = !string.IsNullOrWhiteSpace(t.LivePollutionStatus) ? $", Status=`{t.LivePollutionStatus.Trim()}`" : string.Empty;
                    string nextTxt = t.NextTerritoryPollutionThresholdExact.HasValue ? $", NextThr=`{t.NextTerritoryPollutionThresholdExact.Value:0.###}`" : string.Empty;
                    return $"Terr#{t.TerritoryIndex}: Net=`{netTxt}/t`, Level=`{lvlTxt}`{stTxt}{nextTxt}";
                }));
                stringBuilder.AppendLine($"  - *Own Territory Live Pollution*: {terrParts}");
            }
        }
    }

    private static string? FormatLuxuryResourceEffectsForEconomy(EmpireResourceStateDto item, bool bridgePopulatedResourceEffects, bool allowLegacyDb = true)
    {
        bool hasFlat = item.FlatEffectLines is { Count: > 0 };
        bool hasScaled = item.ScaledEffectLines is { Count: > 0 };
        if (hasFlat || hasScaled)
        {
            var segments = new List<string>(2);
            if (hasFlat)
            {
                var flat = item.FlatEffectLines
                    .Where(l => !string.IsNullOrWhiteSpace(l))
                    .Select(l => l.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (flat.Count > 0) segments.Add($"FirstAccess(Flat): {string.Join("; ", flat)}");
            }
            if (hasScaled)
            {
                var scaled = item.ScaledEffectLines
                    .Where(l => !string.IsNullOrWhiteSpace(l))
                    .Select(l => l.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (scaled.Count > 0) segments.Add($"PerCopy(Scaled): {string.Join("; ", scaled)}");
            }
            if (segments.Count > 0) return string.Join(" | ", segments);
        }
        return ResolveCompactLuxuryEffect(item, bridgePopulatedResourceEffects, allowLegacyDb: allowLegacyDb);
    }

    private static void AppendEconomyPollutionRulesNote(StringBuilder stringBuilder, EmpireCompleteHumanView view)
    {
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17))
        {
            stringBuilder.AppendLine("  - *Pollution Rules*: `view_panel(tab=\"rules\", targetId=\"speed_endgame\")` & `view_panel(tab=\"rules\", targetId=\"pollution\")`.");
            return;
        }
        stringBuilder.AppendLine("  - *Pollution Mechanics*: No passive global decay or separate sink table (`Nature Reserve` / reforestation add negative healing; endgame compares `GlobalPollutionStock >= GlobalEndGamePollutionThreshold` when enabled — see `view_panel(tab=\"rules\", targetId=\"speed_endgame\")` & `view_panel(tab=\"rules\", targetId=\"pollution\")`).");
    }
}
