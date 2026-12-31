using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    private const string PlacementValueLegend =
        "- Net=EngineNetDelta, Old=ExistingSite, Raw=TileRawEndowment, t=EngineBuildTime. Do not add components.";

    // The candidate list has already passed the placement guard. This is a presentation
    // choice for that one filtered page, never a reason to add or remove a site.
    private static bool[]? PlacementValueKeys(StringBuilder output, EmpireCompleteHumanView view,
        SettlementCompleteState city, CityPlacement? live, bool highCapacity, List<DistrictPlacementOptionDto> sites,
        IReadOnlyDictionary<int, HexTileCompleteState> hexes, IReadOnlyDictionary<int, DistrictCompleteState> built,
        HashSet<int> ruins)
    {
        const int minRows = 2 * DefaultMapCityPlacementPageSize;
        var m = view.Meta;
        if (!highCapacity || sites.Count < minRows || live == null || m.BridgeVersion != "0.6.20" ||
            !m.IsAlive || m.Turn < 1 || m.EmpireIndex < 0 || m.EmpireIndex >= m.NumberOfMajorEmpires ||
            m.CapturedAtUtc == default || m.SeatObservationSequence is not > 0 || m.WorldSeed != null ||
            m.WorldWidth <= 0 || m.WorldHeight <= 0 ||
            view.UnavailableSections is not { Count: 0 } || !view.Map.HexTilesIncluded ||
            view.Map.ExploredHexTiles?.Count != hexes.Count || city.Status != "City" || city.SettlementGuid == 0 ||
            view.Settlements.Count(c => c.SettlementGuid == city.SettlementGuid) != 1) return null;

        static bool Ordinary(AvailableConstructionDto? item) => item is
        {
            Category: "ExtensionDistrict", IsPositionable: true, IsAvailable: true, FailureFlags: "None",
            IsEmpireWideConstruction: false, IsSharedParticipation: false, IsArtificialWonder: false,
            IsHolySite: false, IsWondrous: false, ExtractResource: false, ProviderEmpireIndex: -1,
            AllowsBoroughExtension: not null
        };

        // ExecuteMapCity keeps live only when its seat, frame, city, queue and definition still match.
        var build = live.Build;
        if (!Ordinary(build) || build.ValidPlacementTileOrder != "EngineEvaluation" ||
            build.ValidPlacementTilesTruncated != false || build.ValidPlacementTilesLimit.HasValue ||
            build.ValidPlacementTilesTotalCount != build.ValidPlacementTiles.Count ||
            !Ordinary(CityPlacement.ResolveDefinition(city, build.DefinitionName, out _))) return null;
        var owned = view.Map.ExploredTerritories.GroupBy(t => t.TerritoryIndex)
            .Where(g => g.Key >= 0 && g.Count() == 1 && g.First().OwnerEmpireIndex == m.EmpireIndex &&
                g.First().SettlementGuid == city.SettlementGuid).Select(g => g.Key).ToHashSet();
        var seen = new HashSet<int>();
        var keys = new bool[sites.Count];
        int eligible = 0;
        for (int i = 0; i < sites.Count; i++)
        {
            var row = sites[i];
            int at = row.TileIndex;
            if (!seen.Add(at) || at < 0 || at >= (long)m.WorldWidth * m.WorldHeight ||
                row.Column != at % m.WorldWidth || row.Row != at / m.WorldWidth ||
                !owned.Contains(row.TerritoryIndex) || !hexes.TryGetValue(at, out var cell) ||
                cell.Column != row.Column || cell.Row != row.Row || cell.TerritoryIndex != row.TerritoryIndex)
                return null;
            if (at == live.Selected?.TileIndex || cell.VisibilityState != "LiveVisible" ||
                built.ContainsKey(at) || ruins.Contains(at) || !PlainPlacementValues(row)) continue;
            keys[i] = true;
            eligible++;
        }

        // Only fixed labels differ. Dynamic components, signs, precision and row order are identical.
        const string full = "EngineNetDelta: [] (ExistingSite:[]) | TileRawEndowment: [] | EngineBuildTime:";
        const string brief = "Net[] Old[] Raw[] | t=";
        long saved = (long)eligible * (full.Length - brief.Length) - PlacementValueLegend.Length - Environment.NewLine.Length;
        if (eligible < minRows || saved < 2048) return null;
        output.AppendLine(PlacementValueLegend);
        return keys;
    }

    private static bool PlainPlacementValues(DistrictPlacementOptionDto row)
    {
        static bool Finite(float? f) => f is float value && float.IsFinite(value);
        static bool Known(FimsDto? f) => f != null && Finite(f.Food) && Finite(f.Industry) && Finite(f.Money) &&
            Finite(f.Science) && Finite(f.Influence) && Finite(f.Faith) && Finite(f.Stability) &&
            (f.StealthDetection == null || Finite(f.StealthDetection));

        return row.Showable != false && row.BreakdownRequestStatus == null && row.BreakdownFailureFlags == null &&
            !row.HasExactEngineBreakdown && row.BreakdownDistrictGain == null && row.RelocationLoss == null &&
            string.IsNullOrEmpty(row.BonusResource) && string.IsNullOrEmpty(row.OverbuiltDistrictDefinitionName) &&
            !HasOverbuildLossData(row) && row.BuildTimeExact is decimal time && time >= 0 &&
            row.BuildTime == (float)time && Known(row.NativeNetDelta) && Known(row.NativeExistingSiteFims) &&
            Known(row.RawTileFims);
    }

    private static string PlacementValues(DistrictPlacementOptionDto row, FimsDto? fallback, bool brief) =>
        brief ? $"Net[{FormatFimsWithStability(row.NativeNetDelta, alwaysShowStability: true)}] " +
            $"Old[{FormatFimsWithStability(row.NativeExistingSiteFims)}] Raw[{FormatFimsCompact(row.RawTileFims)}]"
            : FormatNativePreviewDelta(row, fallback);
}
