using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public sealed class PlacementTooltipPreview
{
    public int TileIndex { get; init; }
    public int Column { get; init; }
    public int Row { get; init; }
    public int TerritoryIndex { get; init; }
    public float? NetFood { get; init; }
    public float? NetIndustry { get; init; }
    public float? NetMoney { get; init; }
    public float? NetScience { get; init; }
    public float? NetInfluence { get; init; }
    public float? NetFaith { get; init; }
    public float? StabilityDelta { get; init; }
    public float? ResultingStabilityTarget { get; init; }
    public int? MatchingAdjacentQuarters { get; init; }
    public string TerrainNote { get; init; } = string.Empty;
    public float? CompositeScore { get; init; }
    public string FormattedTooltip { get; init; } = string.Empty;

    public bool HasExactEngineBreakdown { get; init; }
    public int? FimsTier { get; init; }
    public int? TotalEligibleCount { get; init; }
    public int OmittedCount { get; init; }
}

/// <summary>Read the active construction definition and engine cursor. Do not
/// manufacture tile yields, city totals or a strategic utility score.</summary>
public static class HumanTooltipCalculator
{
    public static bool RequiresPlacementTile(AvailableConstructionDto c)=>EnginePanelInspector.RequiresMapHex(c);

    public static bool OnePerTerritory(AvailableConstructionDto c, bool liveView = false) =>
        OnePerTerritory(c.Unicity, c.DefinitionName, liveView || c.IsPositionable.HasValue);

    public static bool OnePerTerritory(AvailableConstructionDto c, EmpireCompleteHumanView? view) =>
        OnePerTerritory(c, view != null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17));

    public static bool OnePerTerritory(string? rule, string? name, bool liveView = false) =>
        !string.IsNullOrEmpty(rule)
            ? rule == "OnePerTerritory"
            : (!liveView && IsOnePerTerritoryDistrict(name));

    public static bool OnePerTerritory(SettlementCompleteState s, string name, EmpireCompleteHumanView? view = null)
    {
        bool Match(string? a) => string.Equals(a, name, StringComparison.OrdinalIgnoreCase);
        bool liveView = (view != null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17)) ||
                        s.AvailableConstructions.Any(c => c.IsPositionable.HasValue);
        IEnumerable<SettlementCompleteState> scope = view?.Settlements is { Count: > 0 }
            ? view.Settlements.Where(st => st != null)
            : new[] { s };
        var rules = scope.SelectMany(st =>
                st.Districts.Where(d => Match(d.DefinitionName)).Select(d => d.Unicity)
                    .Concat(st.ConstructionQueue.Where(q => Match(q.DefinitionName)).Select(q => q.Unicity))
                    .Concat(st.AvailableConstructions.Where(c => Match(c.DefinitionName)).Select(c => c.Unicity)))
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct()
            .Take(2)
            .ToArray();
        if (rules.Length == 1) return rules[0] == "OnePerTerritory";
        if (rules.Length > 1) return false;
        return !liveView && IsOnePerTerritoryDistrict(name);
    }

    public static bool LiveVision(AvailableConstructionDto? c)=>
        c?.VisibilityConstraint=="True" && c.VisibilityStatus=="Visible";

    public static string Rules(AvailableConstructionDto c)
    {
        var facts=new List<string>();
        if(!string.IsNullOrEmpty(c.Unicity))facts.Add("Unicity="+c.Unicity);
        if(c.AllowsBoroughExtension.HasValue)facts.Add("AllowsBoroughExtension="+c.AllowsBoroughExtension.Value);
        if(c.VisibilityConstraint=="Any")facts.Add("TileVisibilityPrerequisite=Any");
        else if(c.VisibilityConstraint is "True" or "False" && !string.IsNullOrEmpty(c.VisibilityStatus))
            facts.Add("TileVisibilityPrerequisite="+c.VisibilityStatus+" ("+c.VisibilityConstraint+")");
        return facts.Count>0?"Current placement definition | "+string.Join(" | ",facts):"Current placement definition unavailable.";
    }

    // Replay compatibility for archives without native construction metadata.
    public static bool IsOnePerTerritoryDistrict(string? definitionName)
    {
        string d = definitionName ?? string.Empty;
        // Exact HUMANKIND ConstructibleDefinition.Unicity == UnicityFlags.OnePerTerritory (4):
        // Hamlet (VillageCenter), Harbor, Airport, TrainStation, and Emblematic Quarters (Extension_Era*).
        // Note: Garrison (Extension_Base_Military) has Unicity=Any (0) and is NOT capped at 1 per Territory.
        return d.Equals("Extension_Base_VillageCenter", StringComparison.OrdinalIgnoreCase) ||
               d.Equals("Extension_Base_Harbour", StringComparison.OrdinalIgnoreCase) ||
               d.Equals("Extension_Base_Airport", StringComparison.OrdinalIgnoreCase) ||
               d.Equals("Extension_Base_TrainStation", StringComparison.OrdinalIgnoreCase) ||
               d.StartsWith("Extension_Era", StringComparison.OrdinalIgnoreCase);
    }

    public static List<DistrictPlacementOptionDto> ResolveEffectivePlacementTiles(
        SettlementCompleteState settlement, AvailableConstructionDto constructible,
        List<TerritoryCompleteState>? territories,int worldWidth,Dictionary<int,HexTileCompleteState>? hexByTile=null)
    {
        if(hexByTile==null || worldWidth<1)return new();
        return LiveMapDatabase.ResolvePureEngineValidPlacementOptions(settlement,constructible,
            territories??new(),hexByTile,worldWidth);
    }

    private static float? SumSeatSafeComponent(DistrictPlacementOptionDto tile, Func<FimsDto, float?> selector)
    {
        float sum = 0f;
        bool any = false;
        void Add(FimsDto? f)
        {
            if (f == null) return;
            float? v = selector(f);
            if (!v.HasValue || !float.IsFinite(v.Value)) return;
            sum += v.Value;
            any = true;
        }
        Add(tile.BreakdownDistrictGain);
        Add(tile.SynergyOnDistrictGain);
        Add(tile.SynergyOnNeighbourGain);
        return any ? sum : null;
    }

    // Keep the public helper for existing integrations. The list preserves the
    // engine's order. Unknown values are omitted rather than ranked.
    public static List<PlacementTooltipPreview> RankDistrictPlacementTiles(
        SettlementCompleteState settlement,AvailableConstructionDto constructible,
        Dictionary<int,HexTileCompleteState> hexByTile,int worldWidth,int worldHeight,bool worldWrap,
        int topK=6,List<TerritoryCompleteState>? territories=null)
    {
        var result=new List<PlacementTooltipPreview>();
        if(topK<=0)return result;
        var eligible = new List<DistrictPlacementOptionDto>();
        foreach(var tile in ResolveEffectivePlacementTiles(settlement,constructible,territories,worldWidth,hexByTile))
        {
            var legacyGain=tile.OverallFims??tile.SettlementGain;
            bool hasLegacy=tile.HasExactEngineBreakdown && legacyGain!=null;
            bool hasSeatSafe=!hasLegacy && LiveMapDatabase.HasSeatSafeComponentBreakdown(tile);
            if((!hasLegacy && !hasSeatSafe) || tile.TileIndex<0 || tile.TileIndex>=(long)worldHeight*worldWidth ||
                !hexByTile.TryGetValue(tile.TileIndex,out var hex) || hex.VisibilityState!="LiveVisible" ||
                hex.Column!=tile.Column || hex.Row!=tile.Row || hex.TerritoryIndex!=tile.TerritoryIndex)continue;
            eligible.Add(tile);
        }
        int totalEligible = eligible.Count;
        int omitted = Math.Max(0, totalEligible - topK);
        int takeCount = Math.Min(totalEligible, topK);
        for (int i = 0; i < takeCount; i++)
        {
            var tile = eligible[i];
            var legacyGain = tile.OverallFims ?? tile.SettlementGain;
            string overflowSuffix = omitted > 0 && i == takeCount - 1
                ? $" (+{omitted} more; use map_city(cityId=\"{settlement.SettlementGuid}\", previewItem=\"{constructible.DefinitionName}\"))"
                : string.Empty;
            if (legacyGain != null)
            {
                result.Add(new PlacementTooltipPreview{
                    TileIndex=tile.TileIndex,Column=tile.Column,Row=tile.Row,TerritoryIndex=tile.TerritoryIndex,
                    HasExactEngineBreakdown=true,FimsTier=tile.FimsTier,
                    TotalEligibleCount=totalEligible,OmittedCount=omitted,
                    NetFood=legacyGain.Food,NetIndustry=legacyGain.Industry,NetMoney=legacyGain.Money,
                    NetScience=legacyGain.Science,NetInfluence=legacyGain.Influence,NetFaith=legacyGain.Faith,StabilityDelta=legacyGain.Stability,
                    FormattedTooltip=$"EngineNetDelta F/I/M/S {legacyGain.Food?.ToString("0.###") ?? "unknown"}/{legacyGain.Industry?.ToString("0.###") ?? "unknown"}/{legacyGain.Money?.ToString("0.###") ?? "unknown"}/{legacyGain.Science?.ToString("0.###") ?? "unknown"}, "+
                        $"Influence {legacyGain.Influence?.ToString("0.###") ?? "unknown"}, Faith {legacyGain.Faith?.ToString("0.###") ?? "unknown"}, Stability {legacyGain.Stability?.ToString("0.###") ?? "unknown"}{overflowSuffix}"
                });
            }
            else
            {
                result.Add(new PlacementTooltipPreview{
                    TileIndex=tile.TileIndex,Column=tile.Column,Row=tile.Row,TerritoryIndex=tile.TerritoryIndex,
                    HasExactEngineBreakdown=true,FimsTier=tile.FimsTier,
                    TotalEligibleCount=totalEligible,OmittedCount=omitted,
                    NetFood=SumSeatSafeComponent(tile, f => f.Food),
                    NetIndustry=SumSeatSafeComponent(tile, f => f.Industry),
                    NetMoney=SumSeatSafeComponent(tile, f => f.Money),
                    NetScience=SumSeatSafeComponent(tile, f => f.Science),
                    NetInfluence=SumSeatSafeComponent(tile, f => f.Influence),
                    NetFaith=SumSeatSafeComponent(tile, f => f.Faith),
                    StabilityDelta=SumSeatSafeComponent(tile, f => f.Stability),
                    FormattedTooltip=$"{LiveMapDatabase.FormatSeatSafeComponentBreakdown(tile, compact: false)}{overflowSuffix}"
                });
            }
        }
        return result;
    }

    public static string InferInfrastructureEffectHint(string? definitionName, string? category, bool allowLegacyDb = true) =>
        string.IsNullOrWhiteSpace(definitionName) ? "" :
        (allowLegacyDb
            ? OfficialEnglishLocalization.ResolveOfficialDescription(definitionName)
            : OfficialEnglishLocalization.ResolveOfficialLocalizationText(definitionName, 150, includeWonderExotics: false)) ?? "";
}
