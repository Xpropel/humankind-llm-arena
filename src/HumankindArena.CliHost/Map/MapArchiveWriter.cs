using System.Globalization;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };


    // =========================================================================
    // 1. Host-Only God-View Master Map Export (STRICTLY ISOLATED FROM LLMs)
    // =========================================================================
    public static void WriteGodViewArchive(string? runDir, SpectatorGodViewDto? godView, int turn)
    {
        if (string.IsNullOrWhiteSpace(runDir) || godView?.Overview == null)
            return;

        string godDir = Path.Combine(runDir, "maps", "god_view");
        Directory.CreateDirectory(godDir);

        var ov = godView.Overview;
        if (ov.WorldWidth is not int w || ov.WorldHeight is not int h || w<=0 || h<=0 ||
            (long)w*h>int.MaxValue || ov.Turn!=turn) return;
        int totalTiles = w * h;

        // Build unified God hex lookup (uses v0.4.0 AllGodHexTiles if present, or union across views)
        var hexByTile = new Dictionary<int, HexTileCompleteState>(Math.Max(256, totalTiles));
        if (godView.AllGodHexTiles != null && godView.AllGodHexTiles.Count > 0)
        {
            foreach (var gx in godView.AllGodHexTiles)
                hexByTile[gx.TileIndex] = gx;
        }
        else
        {
            foreach (var ev in godView.MajorEmpireViews)
            {
                if (ev.Map?.ExploredHexTiles == null) continue;
                foreach (var hx in ev.Map.ExploredHexTiles)
                    hexByTile[hx.TileIndex] = hx;
            }
        }

        // Write readable God-View Master Atlas Markdown (Turn 1 base + latest live state)
        var md = new StringBuilder(32768);
        md.AppendLine($"# GOD-VIEW OMNISCIENT WORLD MAP (HOST & SPECTATOR ONLY — Turn {turn})");
        md.AppendLine($"- **WorldSeed**: `{ov.WorldSeed}` | **Dimensions**: `{w} x {h}` (`{totalTiles}` hexes, East-West Wrap=`{ov.WorldWrap}`)");
        md.AppendLine($"- **Major Empires**: `{ov.NumberOfMajorEmpires}` | **Minor Factions**: `{ov.NumberOfMinorEmpires}` | **Hexes Captured**: `{hexByTile.Count}/{totalTiles}`");
        md.AppendLine();
        md.AppendLine("## 1. All World Territories & True Omniscient Resource Deposits (Including Unrevealed Future-Era Deposits)");
        foreach (var t in godView.AllTerritories.OrderBy(x => x.TerritoryIndex))
        {
            string tName = MapIdentity.Name(t.Name, $"Territory_{t.TerritoryIndex}");
            string kind = t.IsOcean==true ? "Ocean" : t.IsOcean==false
                ? (t.IsCoastal==true ? "Land(Coastal)" : t.IsCoastal==false ? "Land(Inland)" : "Land") : "Unknown";
            string owner = t.OwnerEmpireIndex >= 0
                ? $"Empire #{t.OwnerEmpireIndex} ({MapIdentity.Name(t.SettlementName)} [{t.SettlementStatus}])"
                : MapIdentity.Owner(t);
            string deps = t.ExploredResourceDeposits != null && t.ExploredResourceDeposits.Count > 0
                ? string.Join(", ", t.ExploredResourceDeposits.Select(d =>
                {
                    string rTitle = OfficialEnglishLocalization.ResolveOfficialTitle(d.ResourceName, d.LocalizedResourceName) ?? d.ResourceName;
                    string rId = OfficialEnglishLocalization.NormalizeInternalResourceId(d.ResourceName);
                    return $"{rTitle}[{rId}]@({d.Column},{d.Row}){(!d.ExtractorStateKnown || d.HasExtractor == null ? "[UNKNOWN]" : d.HasExtractor == true ? "[EXTRACTED]" : "[RAW]")}";
                }))
                : "None";
            md.AppendLine($"- **Terr#{t.TerritoryIndex} `{tName}`** [{kind}, Center=({t.VisualCenterColumn},{t.VisualCenterRow}), Hexes={t.TotalTileCount?.ToString()??"?"}] | Owner: {owner} | Districts={t.NumberOfDistricts?.ToString()??"?"} | TrueDeposits: {deps}");
        }

        File.WriteAllText(Path.Combine(godDir, "god_world_atlas_latest.md"), md.ToString(), Encoding.UTF8);

        var compactGodPayload = new
        {
            Turn = turn,
            ov.WorldSeed,
            ov.WorldWidth,
            ov.WorldHeight,
            ov.WorldWrap,
            TotalTiles = totalTiles,
            Territories = godView.AllTerritories,
            Curiosities = godView.AllCuriosities,
            HexCellCount = hexByTile.Count,
            HexCells = hexByTile.Values.OrderBy(x => x.TileIndex).Select(hx => new
            {
                hx.TileIndex,
                Coord = new[] { hx.Column, hx.Row },
                hx.TerritoryIndex,
                Terrain = StripPrefix(hx.TerrainType, "TerrainType_"),
                hx.Elevation,
                hx.RidgeBitmask,
                hx.IsWater,
                hx.HasRiver,
                hx.IsChokePoint,
                BaseFims = hx.BaseFims,
                Deposit = string.IsNullOrEmpty(hx.ResourceDepositName) ? null : OfficialEnglishLocalization.NormalizeInternalResourceId(hx.ResourceDepositName),
                District = string.IsNullOrEmpty(hx.DistrictName) ? null : hx.DistrictName,
                ArmyGuid = hx.VisibleArmyGuid
            })
        };

        string latestJsonPath = Path.Combine(godDir, "god_world_map_latest.json");
        File.WriteAllText(latestJsonPath, JsonSerializer.Serialize(compactGodPayload, PrettyJson), Encoding.UTF8);

        string staticPath = Path.Combine(godDir, "god_static_topography_turn0001.json");
        if (turn <= 2 || !File.Exists(staticPath))
        {
            File.Copy(latestJsonPath, staticPath, overwrite: true);
        }
    }

    // =========================================================================
    // 2. Per-Empire 3-Layer Live Player Map Sync (Strictly FoW & HasAppeared Isolated)
    // =========================================================================
    public static void SyncEmpirePlayerMap(string? runDir, EmpireCompleteHumanView view)
    {
        if (string.IsNullOrWhiteSpace(runDir))
            return;

        string empDir = Path.Combine(runDir, "maps", $"empire_{view.Meta.EmpireIndex}");
        Directory.CreateDirectory(empDir);

        File.WriteAllText(
            Path.Combine(empDir, "01_political_and_color_atlas.md"),
            ExecuteMapAtlas(view, "all", null),
            Encoding.UTF8);

        var footprintsSb = new StringBuilder(16384);
        footprintsSb.AppendLine($"# Empire #{view.Meta.EmpireIndex} — Layer 2: Settlement Spatial Footprints & Through-Fog Pins (Turn {view.Meta.Turn})");
        footprintsSb.AppendLine();
        foreach (var s in view.Settlements)
        {
            footprintsSb.AppendLine(ExecuteMapCity(view, s.SettlementGuid.ToString(CultureInfo.InvariantCulture), null));
            footprintsSb.AppendLine();
        }
        footprintsSb.AppendLine(ExecuteMapPins(view, "all", null));
        File.WriteAllText(
            Path.Combine(empDir, "02_settlement_footprints_and_pins.md"),
            footprintsSb.ToString(),
            Encoding.UTF8);

        var appearedSet = BuildAppearedResourceSet(view);
        var hexMap = BuildHexLookup(view);
        var ownTerritories = view.Map.ExploredTerritories
            .Where(t => BridgeViewerSafetyRules.IsEntityOwnedByViewer(view.Meta.EmpireIndex, t.OwnerEmpireIndex))
            .Select(t => t.TerritoryIndex).ToHashSet();
        var cellsPayload = new
        {
            view.Meta.Turn,
            view.Meta.EmpireIndex,
            view.Meta.WorldWidth,
            view.Meta.WorldHeight,
            view.Meta.WorldWrap,
            TotalTiles = view.Meta.WorldWidth * view.Meta.WorldHeight,
            ExploredTileCount = view.Map.ExploredTileCount,
            VisibleTileCount = view.Map.VisibleTileCount,
            UnexploredNotice = "All (x,y) coordinates omitted from Cells are under Unexplored Cloud (UNEXPLORED).",
            Cells = hexMap.Values.OrderBy(x => x.TileIndex).Select(hx =>
                FormatCellJsonRecord(hx, view, hexMap, appearedSet, ownTerritories.Contains(hx.TerritoryIndex)))
        };
        File.WriteAllText(
            Path.Combine(empDir, "03_explored_hex_cells.json"),
            JsonSerializer.Serialize(cellsPayload, PrettyJson),
            Encoding.UTF8);
    }

    private static object FormatCellJsonRecord(
        HexTileCompleteState hx,
        EmpireCompleteHumanView view,
        Dictionary<int, HexTileCompleteState> hexMap,
        HashSet<string> appearedSet,
        bool ownTerritory)
    {
        string normVis = NormalizeHexVisibilityState(hx.VisibilityState);
        bool isLive = IsLiveHexState(hx.VisibilityState);
        bool improvementsKnown = ownTerritory || isLive;
        string? dep = TryGetRevealedHexDeposit(hx, appearedSet, out string resourceId, out _, out _) ? resourceId : null;
        return new
        {
            Coord = new[] { hx.Column, hx.Row },
            hx.TileIndex,
            hx.TerritoryIndex,
            VisibilityState = normVis,
            Terrain = StripPrefix(hx.TerrainType, "TerrainType_"),
            hx.Elevation,
            hx.HasRiver,
            hx.HigherThanNeighbours,
            hx.IsChokePoint,
            hx.IsWater,
            MovementCost = improvementsKnown ? hx.MovementCost : null,
            ImprovementsKnown = improvementsKnown,
            Stoppable = hx.NodeFlags != null && hx.NodeFlags.Contains("Stoppable", StringComparison.OrdinalIgnoreCase),
            BaseFims = hx.BaseFims,
            Deposit = dep,
            District = improvementsKnown && !string.IsNullOrEmpty(hx.DistrictName) ? hx.DistrictName : null,
            LiveArmyGuid = isLive && hx.VisibleArmyGuid > 0 ? (ulong?)hx.VisibleArmyGuid : null,
            Neighbors = GetOrComputeNeighbors(hx, hexMap, view.Meta.WorldWidth, view.Meta.WorldHeight, view.Meta.WorldWrap)
                .Select(n => new
                {
                    n.Direction,
                    Coord = new[] { n.Column, n.Row },
                    Explored = hexMap.ContainsKey(n.TileIndex),
                    n.HasRidge, n.IsExploitable, n.FlowsToNeighbour, n.CrossesRiver, n.RiverDownstreamMask
                })
        };
    }
}
