using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    public static string FormatImmediateCityGainsTag(IReadOnlyList<PropertyBreakdownLineDto>? lines, bool showNoGainWhenEmpty = false, bool pollutionDisabled = false)
    {
        if (lines == null || lines.Count == 0)
            return showNoGainWhenEmpty ? " | **EngineGain=`None` (`Resource yields would not be affected by this Infrastructure right now`)**" : string.Empty;
        string compact = FormatCompactImmediateGains(lines, pollutionDisabled);
        if (!string.IsNullOrEmpty(compact))
            return $" | **EngineGain=`{compact}`**";
        return showNoGainWhenEmpty ? " | **EngineGain=`None` (`Resource yields would not be affected by this Infrastructure right now`)**" : string.Empty;
    }

    public static string FormatCompactImmediateGains(IReadOnlyList<PropertyBreakdownLineDto>? lines, bool pollutionDisabled = false)
    {
        if (lines == null || lines.Count == 0)
            return string.Empty;
        var parts = new List<string>(lines.Count);
        foreach (var l in lines)
        {
            if (l.BaseValueCode.HasValue)
            {
                string plain = FormatNativeLinePlain(l).Replace('`', '\'');
                if (pollutionDisabled && plain.Contains("Pollution", StringComparison.OrdinalIgnoreCase))
                    continue;
                parts.Add(plain);
                continue;
            }
            if (string.IsNullOrWhiteSpace(l.Label)) continue;
            string cleanedLabel = LateTelemetryInlineSummaries.CleanNativeMarkup(l.Label).Trim();
            if (cleanedLabel.Length == 0) continue;
            if (pollutionDisabled &&
                (cleanedLabel.Equals("PollutionNet", StringComparison.OrdinalIgnoreCase) ||
                 cleanedLabel.Equals("PollutionHealingNet", StringComparison.OrdinalIgnoreCase) ||
                 cleanedLabel.Equals("Pollution", StringComparison.OrdinalIgnoreCase)))
                continue;
            string prop = cleanedLabel switch
            {
                "GrowthNet" or "FoodProduced" or "FoodNet" => "Food",
                "FoodFromTerrain" => "Food (Terrain)",
                "ProductionNet" or "IndustryProduced" or "IndustryNet" => "Industry",
                "IndustryFromTerrain" => "Industry (Terrain)",
                "MoneyNet" or "MoneyProduced" => "Money",
                "MoneyFromTerrain" => "Money (Terrain)",
                "ScienceNet" or "ResearchNet" or "ScienceProduced" => "Science",
                "ScienceFromTerrain" => "Science (Terrain)",
                "InfluenceNet" or "CultureProduced" or "InfluenceProduced" => "Influence",
                "FaithNet" or "FaithProduced" => "Faith",
                "PublicOrder" or "PublicOrderProduced" or "PublicOrderTarget" or "StabilityTarget" => "Stability",
                "PollutionNet" => "Pollution/t",
                "PollutionHealingNet" => "Pollution Healing/t",
                "MilitiaVeterancyLevel" => "Militia Veterancy",
                "ExperienceGainOnUnitCreation" => "Unit Spawn XP",
                "StealthDetection" => "Stealth Detection",
                "ResourceAccessProduced" => "Resource Access Produced",
                "UnitCombatStrengthBonus" => "Unit Combat Strength",
                "AntiAirCombatStrength" => "Anti-Air Combat Strength",
                var other => other
            };
            parts.Add($"{l.Gain:+0.###;-0.###;0} {prop}");
        }
        return parts.Count > 0 ? string.Join(", ", parts) : string.Empty;
    }

    private static string FormatDistrictRowPlacementCounts(
        AvailableConstructionDto? construction,
        int resolvedHexCount,
        int shownSampleCount = -1)
    {
        if (construction == null || construction.ValidPlacementTilesTotalCount is not >=0) return string.Empty;
        if (construction.ValidPlacementTilesTotalCount == 0 && resolvedHexCount > 0)
            return $"; resolvedFromRevealedDeposits=`{resolvedHexCount}`";
        int snapshotCount = construction.ValidPlacementTiles != null ? construction.ValidPlacementTiles.Count : 0;
        bool sampleCapped = shownSampleCount >= 0 && shownSampleCount < resolvedHexCount;
        var parts = new List<string>(4) { $"engineValidTotal=`{construction.ValidPlacementTilesTotalCount}`" };
        if (!construction.ValidPlacementTilesTruncated.HasValue)
            parts.Add($"snapshot emitted=`{snapshotCount}`");
        else if (sampleCapped)
        {
            if (construction.ValidPlacementTilesTruncated==true)
                parts.Add($"snapshotHas=`{snapshotCount}` (snapshotTruncated=True, cap `{(construction.ValidPlacementTilesLimit is >0 ? construction.ValidPlacementTilesLimit.ToString() : "unknown")}`; full list via `map_city`)");
            else
                parts.Add($"all `{snapshotCount}` available via `map_city` (snapshotTruncated=False)");
        }
        else if (construction.ValidPlacementTilesTruncated==true)
        {
            parts.Add($"snapshot emitted=`{snapshotCount}` truncated=True (cap `{(construction.ValidPlacementTilesLimit is >0 ? construction.ValidPlacementTilesLimit.ToString() : "unknown")}`)");
        }
        else
        {
            parts.Add($"snapshot emitted=`{snapshotCount}` truncated=False");
        }
        if (resolvedHexCount >= 0 && construction.ValidPlacementTiles != null && resolvedHexCount < construction.ValidPlacementTiles.Count)
        {
            string unqueuedLabel = sampleCapped ? "freeUnqueuedAvailable" : "freeUnqueuedShown";
            parts.Add($"{unqueuedLabel}=`{resolvedHexCount}` (`{construction.ValidPlacementTiles.Count - resolvedHexCount}` already-queued/excluded from snapshot list)");
        }
        if (!string.IsNullOrWhiteSpace(construction.ValidPlacementTileOrder))
            parts.Add($"order=`{construction.ValidPlacementTileOrder}`");
        return "; " + string.Join(", ", parts);
    }

    // This tag identifies the native order family only. Availability and site validity
    // are independent readings and still have to be checked at submission.
    internal static bool StartsProject(AvailableConstructionDto? item) =>
        item is {IsEmpireWideConstruction:true,IsPositionable:true,IsAvailable:true} &&
        item.IsSharedParticipation!=true && item.Category!="EmpireWideConstructionParticipation" &&
        !string.IsNullOrWhiteSpace(item.DefinitionName);

    public static string FormatCatalogConstraintBadges(AvailableConstructionDto? c, string? existingRowText = null)
    {
        if (c == null) return string.Empty;
        string row = existingRowText ?? string.Empty;
        var tags = new List<string>(2);
        if (StartsProject(c))tags.Add("[op=start_shared]");
        string u = (c.Unicity ?? string.Empty).Trim();
        if (u.Length > 0 && !u.Equals("Any", StringComparison.OrdinalIgnoreCase) &&
            !u.Equals("None", StringComparison.OrdinalIgnoreCase) && !u.Equals("Multiple", StringComparison.OrdinalIgnoreCase))
        {
            (string badge, string scope) = u.Equals("OnePerTerritory", StringComparison.OrdinalIgnoreCase) ? ("[1/Terr]", "Territory")
                : u.Equals("OnePerEmpire", StringComparison.OrdinalIgnoreCase) ? ("[1/Empire]", "Empire")
                : u.Equals("OnePerWorld", StringComparison.OrdinalIgnoreCase) ? ("[1/World]", "World")
                : u.Equals("OnePerSettlement", StringComparison.OrdinalIgnoreCase) ? ("[1/City]", "City")
                : ($"[{u}]", string.Empty);
            bool dup = row.Contains(badge[1..^1], StringComparison.OrdinalIgnoreCase) || row.Contains(u, StringComparison.OrdinalIgnoreCase) ||
                (scope.Length > 0 && (row.Contains($"1 per {scope}", StringComparison.OrdinalIgnoreCase) || row.Contains($"one per {scope}", StringComparison.OrdinalIgnoreCase))) ||
                (badge == "[1/City]" && (row.Contains("1 per Settlement", StringComparison.OrdinalIgnoreCase) || row.Contains("one per Settlement", StringComparison.OrdinalIgnoreCase)));
            if (!dup) tags.Add(badge);
        }
        string vc = (c.VisibilityConstraint ?? string.Empty).Trim();
        string vs = (c.VisibilityStatus ?? string.Empty).Trim();
        string? vBadge = vc.Equals("True", StringComparison.OrdinalIgnoreCase)
            ? (vs.Length == 0 || vs.Equals("Visible", StringComparison.OrdinalIgnoreCase) ? "[NeedsLiveVision]" : $"[Vision:{vs}=True]")
            : vc.Equals("False", StringComparison.OrdinalIgnoreCase) && vs.Length > 0 ? $"[Vision:{vs}=False]" : null;
        if (vBadge != null && !row.Contains(vBadge[1..^1], StringComparison.OrdinalIgnoreCase)) tags.Add(vBadge);
        return tags.Count == 0 ? string.Empty : " " + string.Join(" ", tags);
    }

    private static string FormatSharedCatalogEtaTag(
        EmpireCompleteHumanView view, string defName, decimal? cost, decimal? invested, decimal? cityIndNet, bool verbose)
    {
        var ewc = FindOwnActiveSharedProject(view, defName);
        ReadNativeSharedProjectTiming(ewc, out bool isFrozen, out int? nativeTurns);
        if (isFrozen)
            return verbose ? "**FROZEN** (native shared project paused)" : "**FROZEN**";
        if (nativeTurns.HasValue)
            return verbose ? $"**`{nativeTurns.Value}`t** (native pooled ETA)" : $"**`{nativeTurns.Value}`t**";
        if (ConstructionQueueTiming.NoFiniteProjectClock(view,ewc,defName)) return "no finite project ETA";
        decimal? effectiveRate = (ewc != null ? ConstructionDuration.ObservedAmount(ewc.ProductionGainPerTurnExact, ewc.ProductionGainPerTurn) : null) ?? cityIndNet;
        string est = ConstructionQueueTiming.Label(ConstructionDuration.EstimateExact(cost, invested, effectiveRate));
        bool pool=ewc!=null && ConstructionDuration.ObservedAmount(ewc.ProductionGainPerTurnExact,ewc.ProductionGainPerTurn)!=null;
        string basis=pool?"at the observed project rate":cityIndNet.HasValue?"at this City's Industry alone":"(rate unknown)";
        return verbose ? $"**~`{est}`t** {basis}" : $"**~`{est}`t**";
    }

    private static string FormatSharedCatalogEtaInline(
        EmpireCompleteHumanView view, string defName, decimal? cost, decimal? invested, decimal? cityIndNet)
    {
        var ewc = FindOwnActiveSharedProject(view, defName);
        ReadNativeSharedProjectTiming(ewc, out bool isFrozen, out int? nativeTurns);
        if (isFrozen) return "FROZEN";
        if (nativeTurns.HasValue) return $"`{nativeTurns.Value}`t (native)";
        if (ConstructionQueueTiming.NoFiniteProjectClock(view,ewc,defName)) return "no finite project ETA";
        decimal? effectiveRate = (ewc != null ? ConstructionDuration.ObservedAmount(ewc.ProductionGainPerTurnExact, ewc.ProductionGainPerTurn) : null) ?? cityIndNet;
        string est = ConstructionQueueTiming.Label(ConstructionDuration.EstimateExact(cost, invested, effectiveRate));
        return $"~`{est}`t";
    }
}
