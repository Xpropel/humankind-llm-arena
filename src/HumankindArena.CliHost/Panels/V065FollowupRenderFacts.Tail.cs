using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>Battle-unit detail, collectible, territory, and resource helpers for <see cref="V065FollowupRenderFacts"/>.</summary>
public static partial class V065FollowupRenderFacts
{
    /// <summary>Conditional per-unit battle detail tag for the visible-unit row (engine values, -1 = omitted).</summary>
    public static string FormatBattleUnitDetailTag(BattleUnitDto? unit)
    {
        if (unit == null || !unit.IsVisibleToViewer)
            return string.Empty;
        var parts = new List<string>(4);
        if (unit.CombatHealthRatio is float hp && hp >= 0f)
            parts.Add($"HP={Num(hp * 100f, "F0")}%");
        if (unit.AttackDamage is float damage && damage >= 0f)
            parts.Add($"Dmg={Num(damage)}");
        if (unit.UnitsKilled is float kills && kills >= 0f)
            parts.Add($"Kills={Num(kills)}");
        if (unit.IsDead)
            parts.Add("DEAD");
        return parts.Count == 0 ? string.Empty : $"({string.Join(",", parts)})";
    }

    // =============================================================================================
    // Collectible / territory / resource availability bits
    // =============================================================================================

    /// <summary>Status tags for a visible collectible row (canonical name change / collected marker).</summary>
    public static string FormatCollectibleStatusTag(CuriosityDto? collectible)
    {
        if (collectible == null)
            return string.Empty;
        var parts = new List<string>(2);
        if (collectible.IsCollected)
            parts.Add("COLLECTED");
        string definitionName = collectible.DefinitionName?.Trim() ?? string.Empty;
        string collectibleType = collectible.CollectibleType?.Trim() ?? string.Empty;
        if (definitionName.Length > 0 && !definitionName.Equals(collectibleType, StringComparison.OrdinalIgnoreCase))
            parts.Add($"Definition={OfficialEnglishLocalization.FormatDefinitionLabel(null, definitionName)}");
        return parts.Count == 0 ? string.Empty : " [" + string.Join(",", parts) + "]";
    }

    /// <summary>
    /// One line for visible curiosities that are NOT collectible right now (era-gated / engine-unavailable).
    /// Uses the canonical <see cref="CuriosityDto.DefinitionName"/> + visibility bits; empty when none.
    /// </summary>
    public static string FormatNonActionableCuriositiesLine(EmpireCompleteHumanView view, IReadOnlyList<CuriosityDto> actionable)
    {
        var visible = view?.Map?.VisibleCollectibles;
        if (visible == null || visible.Count == 0)
            return string.Empty;
        bool hexTilesIncluded = view?.Map?.HexTilesIncluded == true;
        var hexByTile = view?.Map?.ExploredHexTiles != null && view.Map.ExploredHexTiles.Count > 0
            ? LiveMapDatabase.BuildHexLookup(view)
            : null;
        var actionableKeys = new HashSet<(int TileIndex, int Index)>();
        foreach (var item in actionable ?? Array.Empty<CuriosityDto>())
            actionableKeys.Add((item.TileIndex, item.CollectibleIndex));
        var others = visible
            .Where(item => item != null &&
                           !actionableKeys.Contains((item.TileIndex, item.CollectibleIndex)) &&
                           LiveMapDatabase.TryVerifyViewerCuriosity(view, item, hexByTile, hexTilesIncluded))
            .ToList();
        if (others.Count == 0)
            return string.Empty;
        string rows = string.Join("; ", others.Select(item =>
        {
            string name = FirstNonEmpty(item.DefinitionName, item.CollectibleType, "Curiosity");
            string state = item.IsAvailableToCollect switch { true => "EraGated/NotCollectibleNow", false => "NotAvailable", null => "AvailabilityUnknown" };
            return $"({item.Column},{item.Row}) {OfficialEnglishLocalization.FormatDefinitionLabel(null, name)} [{state}]";
        }));
        return $"- *Other visible collectibles not collectible now (era/availability gate): {rows}*";
    }

    /// <summary>
    /// Territory public-status tag from the v0.6.5 <c>TerritoryInfo</c> fields: claimed / patrolled /
    /// administrative center / demilitarized / round-house. Empty (and therefore legacy byte-compatible) when
    /// every field is at its fail-closed default.
    /// </summary>
    public static string FormatTerritoryStatusTag(TerritoryCompleteState? territory, int worldWidth) =>
        FormatTerritoryStatusTagCore(territory, worldWidth);

    /// <summary>
    /// Resource availability tag from the v0.6.5 <c>ResourceInfo</c> fields (wondrous / god access / unlock
    /// requirement + engine failure flags). Unknown/default fields render nothing. <paramref name="compact"/>
    /// keeps the unlock source short for the [L2.3] ledger.
    /// </summary>
    public static string FormatResourceAvailabilityTag(EmpireResourceStateDto? resource, bool compact)
    {
        if (resource == null || resource.HaveGodAccess==true || !resource.HasAppeared)
            return string.Empty;
        var parts = new List<string>(3);
        if (resource.IsWondrous==true)
            parts.Add("Wondrous");
        else if (!resource.IsStrategic)
        {
            bool empireRequirements = resource.IsWondrous==false && resource.HasResourceSupremacy == true &&
                resource.WondrousTechnologyResearched == true && !(resource.WondrousOwnerEmpireIndex >= 0);
            if (!compact)
                parts.Add((resource.WondrousOwnerEmpireIndex is >= 0 ? "OwnManufactory=" : "Wondrous=") + (resource.IsWondrous?.ToString() ?? "unknown") +
                    (empireRequirements ? " (technology and supremacy met, check city and placement)" : string.Empty));
            else if (empireRequirements)
                parts.Add("ManufactoryReady (check city and placement)");
        }
        string unlockInfo = resource.UnlockInfo?.Trim() ?? string.Empty;
        if (resource.IsResourceUnlocked==false)
            parts.Add($"NeedsUnlock({(unlockInfo.Length==0 ? "source unknown":unlockInfo)})");
        else if (!compact)
        {
            parts.Add("ResourceUnlocked="+(resource.IsResourceUnlocked?.ToString()??"unknown"));
            if (resource.NeedToBeUnlocked==true && unlockInfo.Length>0)parts.Add("UnlockSource="+unlockInfo);
        }
        if (V065RenderFacts.HasEngineFlags(resource.ResourceFailureFlags))
            parts.Add($"ResourceFlags={resource.ResourceFailureFlags}");
        return parts.Count == 0 ? string.Empty : " | " + string.Join(", ", parts);
    }
}
