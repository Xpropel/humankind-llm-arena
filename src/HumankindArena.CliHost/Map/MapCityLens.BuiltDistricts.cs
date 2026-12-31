using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// Partial helpers for <see cref="LiveMapDatabase.ExecuteMapCity"/> keeping MapCityLens.cs below the
/// 980-line hygiene cap: Tier-2 built-quarter formatting with <c>districtId=&lt;guid&gt;</c> and
/// zero-placeholder deposit development rows for already-extracted deposits.
/// </summary>
public static partial class LiveMapDatabase
{
    private static string FormatMapCityBuiltQuarterRow(
        EmpireCompleteHumanView view,
        SettlementCompleteState ownSettlement,
        DistrictCompleteState d,
        Dictionary<int, HexTileCompleteState> hexMap)
    {
        string dLabel = OfficialEnglishLocalization.FormatDefinitionLabel(d.LocalizedName, d.DefinitionName);
        int tIdx = hexMap.TryGetValue(d.TileIndex, out var dh) ? dh.TerritoryIndex : ownSettlement.MainTerritoryIndex;
        string idPart = d.DistrictGuid > 0UL
            ? $" (`districtId={d.DistrictGuid.ToString(CultureInfo.InvariantCulture)}`)"
            : string.Empty;
        var occForeign = view.Military.VisibleForeignArmies.FirstOrDefault(fa => fa.TileIndex == d.TileIndex);
        string occTag = occForeign != null
            ? $" | **ForeignArmyOnHex**: `targetId={occForeign.ArmyGuid}` (Owner=Empire #{occForeign.OwnerEmpireIndex}, Str=`{ViewerUnitFacts.Measure(occForeign.CombatStrengthExact, occForeign.CombatStrength)}`)"
            : string.Empty;
        string districtLiveExtra = string.Empty;
        if (d.HealthRatio >= 0f && d.HealthRatio < 0.999f)
            districtLiveExtra += $", HealthRatio=`{d.HealthRatio * 100f:F0}%`";
        if (d.FortificationLevel > 0.5f)
            districtLiveExtra += $", FortificationLevel=`{d.FortificationLevel:F0}`";
        if (!string.IsNullOrWhiteSpace(d.InactiveFlags) && !d.InactiveFlags.Equals("None", StringComparison.OrdinalIgnoreCase))
            districtLiveExtra += $", InactiveFlags=`{d.InactiveFlags}`";
        return $"- `({d.Column},{d.Row})` [Terr#{tIdx}] **{dLabel}**{idPart} | Status=`{d.Status}`, RansackResistance=`{(d.RansackHealthRatio.HasValue ? $"{d.RansackHealthRatio * 100f:0.###}%" : "?")}`{(d.IsFortified ? ", Fortified" : "")}{districtLiveExtra} | LiveOutput: `{FormatFimsCompact(d.Yields)}`{occTag}";
    }

    private static bool IsMatchingBuiltExtractorDistrict(DistrictCompleteState? built, DepositDevelopmentOptionDto d)
    {
        if (built == null || string.IsNullOrWhiteSpace(built.DefinitionName)) return false;
        string def = built.DefinitionName.Trim();
        if (!string.IsNullOrWhiteSpace(d.ExtractorDefinitionName) &&
            def.Equals(d.ExtractorDefinitionName.Trim(), StringComparison.OrdinalIgnoreCase))
            return true;
        if (built.ExtractResource.HasValue || built.IsWondrous.HasValue)
            return built.ExtractResource == true || built.IsWondrous == true;
        return def.StartsWith("Extension_Base_Strategic", StringComparison.OrdinalIgnoreCase) ||
               def.Equals("Extension_Base_Luxury", StringComparison.OrdinalIgnoreCase) ||
               def.StartsWith("Extension_Wondrous_Resource", StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatAlreadyExtractedMapCityDepositRow(
        SettlementCompleteState city,
        DepositDevelopmentOptionDto d,
        DistrictCompleteState? builtExtractor,
        int worldWidth,bool legacyLabels,string? inactive=null)
    {
        int col = d.Column;
        int row = d.Row;
        if ((col < 0 || row < 0) && worldWidth > 0 && d.TileIndex >= 0)
        {
            col = d.TileIndex % worldWidth;
            row = d.TileIndex / worldWidth;
        }
        string xy = col >= 0 && row >= 0 ? $"({col},{row})" : $"tile#{d.TileIndex}";

        string resTitle = CatalogQuote.DepositTitle(d);
        var resMeta = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(d.NormalizedResourceId) &&
            !string.Equals(d.NormalizedResourceId, resTitle, StringComparison.OrdinalIgnoreCase))
            resMeta.Add(d.NormalizedResourceId.Trim());
        if (!string.IsNullOrWhiteSpace(d.ResourceName) &&
            !string.Equals(d.ResourceName, resTitle, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(d.ResourceName, d.NormalizedResourceId, StringComparison.OrdinalIgnoreCase))
            resMeta.Add(d.ResourceName.Trim());
        if (d.IsStrategic.HasValue) resMeta.Add(d.IsStrategic.Value ? "Strategic" : "Luxury");
        string resLabel = resMeta.Count > 0 ? $"{resTitle} [{string.Join(", ", resMeta)}]" : resTitle;

        string extDef = !string.IsNullOrWhiteSpace(builtExtractor?.DefinitionName)
            ? builtExtractor!.DefinitionName.Trim()
            : (d.ExtractorDefinitionName?.Trim() ?? string.Empty);
        // A deposit's development option can still name the ordinary extractor after an upgrade.
        string? local = builtExtractor?.LocalizedName;
        if (string.IsNullOrWhiteSpace(local) && (builtExtractor == null ||
            string.Equals(extDef, d.ExtractorDefinitionName?.Trim(), StringComparison.Ordinal)))
            local = d.ExtractorLocalizedName;
        string extLoc = CatalogQuote.SystemTitle(local, extDef)?.Trim() ?? string.Empty;
        string extLabel = !string.IsNullOrEmpty(extLoc) && !string.Equals(extLoc, extDef, StringComparison.OrdinalIgnoreCase) && extDef.Length > 0
            ? $"{extLoc} (`{extDef}`)"
            : (extDef.Length > 0 ? $"`{extDef}`" : (extLoc.Length > 0 ? extLoc : "Extractor"));

        var meta = new List<string>(4);
        if (legacyLabels && d.DepositIndex >= 0) meta.Add($"depositId={d.DepositIndex.ToString(CultureInfo.InvariantCulture)}");
        if (city.SettlementGuid > 0UL) meta.Add($"cityId={city.SettlementGuid.ToString(CultureInfo.InvariantCulture)}");
        if (builtExtractor != null && builtExtractor.DistrictGuid > 0UL)
            meta.Add($"districtId={builtExtractor.DistrictGuid.ToString(CultureInfo.InvariantCulture)}");
        string metaPart = meta.Count > 0 ? $" ({string.Join(", ", meta)})" : string.Empty;

        return $"{xy} {resLabel} · {extLabel} · {inactive??"Already extracted"}{metaPart}";
    }

    internal static void AppendMapCityDepositSection(
        StringBuilder sb,
        SettlementCompleteState ownSettlement,
        EmpireCompleteHumanView view,
        int worldWidth)
    {
        if (ownSettlement?.DepositDevelopmentOptions is not { Count: > 0 } rows) return;

        var builtExtByTile = (ownSettlement.Districts ?? new List<DistrictCompleteState>())
            .Where(d => d != null && d.TileIndex >= 0 &&
                        string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase))
            .GroupBy(d => d.TileIndex)
            .ToDictionary(g => g.Key, g => g.First());

        sb.AppendLine("### Deposit Development");
        if(CampUpgradeQuote.DepositExpiry(view,ownSettlement) is {Length:>0} risk)sb.AppendLine(risk.TrimStart());
        sb.AppendLine("Use develop_deposit(op=\"buyout\", cityId, item, x, y, currency) for direct purchases. Power Investor uses op=\"invest\" and x,y.");
        foreach (var d in rows)
        {
            if (d == null) continue;
            DistrictCompleteState? builtOnTile = d.TileIndex >= 0 && builtExtByTile.TryGetValue(d.TileIndex, out var found)
                ? found
                : null;
            bool hasBuiltExtractor = builtOnTile != null && IsMatchingBuiltExtractorDistrict(builtOnTile, d);
            bool alreadyExtracted = d.AlreadyExtracted == true || (!d.AlreadyExtracted.HasValue && hasBuiltExtractor);

            if (alreadyExtracted)
                sb.AppendLine("- " + FormatAlreadyExtractedMapCityDepositRow(ownSettlement, d, hasBuiltExtractor ? builtOnTile : null, worldWidth,
                    ActionAvailabilityEvaluator.LegacyDepositLabels(view),InactiveExtraction.Label(view,ownSettlement,d)));
            else
                sb.AppendLine("- " + EnginePanelInspector.FormatRichDepositRow(ownSettlement, d, view));
        }
    }
}
