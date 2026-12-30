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
    // A summary can carry territories and player maps. Neither is an omniscient grid.
    // Validate the exact index set before creating a file or allocating by dimensions.
    public static bool CompleteGodViewGrid(SpectatorGodViewDto? sample, int turn)
    {
        if (turn < 0 || sample is not { HexTilesIncluded: true, AllGodHexTiles: {} tiles,
                Overview: { IsInGame: true, SandboxFrame: >= 0, WorldWidth: int w, WorldHeight: int h } ov } ||
            ov.Turn != turn || string.IsNullOrWhiteSpace(ov.GameId) || string.IsNullOrWhiteSpace(ov.LoadId) ||
            ov.CapturedAtUtc == default || w <= 0 || h <= 0 || (long)w * h != tiles.Count ||
            sample.AllTerritories == null || sample.AllCuriosities == null ||
            sample.AllTerritories.Any(t => t == null || t.ExploredResourceDeposits?.Any(d => d == null) == true) ||
            sample.DiagnosticsWarnings?.Any(s => s?.StartsWith("GodView.AllTerritories:", StringComparison.Ordinal) == true) == true)
            return false;
        var seen = new bool[tiles.Count];
        foreach (var tile in tiles)
        {
            if (tile == null || tile.VisibilityState != "GodOmniscient" ||
                tile.TileIndex < 0 || tile.TileIndex >= seen.Length || seen[tile.TileIndex] ||
                tile.Column != tile.TileIndex % w || tile.Row != tile.TileIndex / w)
                return false;
            seen[tile.TileIndex] = true;
        }
        return true;
    }

    // Each published name points to a complete file, even if a reader is holding
    // the previous version open or the operating system refuses the rename.
    private static void PublishMapText(string path, string content)
    {
        string draft = Path.Combine(Path.GetDirectoryName(path)!, "." + Guid.NewGuid().ToString("N") + ".tmp");
        var stream = new FileStream(draft, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            using (var writer = new StreamWriter(stream, Encoding.UTF8))
                writer.Write(content);
            File.Move(draft, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(draft); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine("[MapArchive] Could not remove an unpublished map draft.");
            }
            throw;
        }
    }

    public static void WriteGodViewArchive(string? runDir, SpectatorGodViewDto? godView, int turn)
    {
        if (string.IsNullOrWhiteSpace(runDir) || godView == null || !CompleteGodViewGrid(godView, turn))
            return;

        string godDir = Path.Combine(runDir, "maps", "god_view");
        var ov = godView.Overview;
        int w = ov.WorldWidth!.Value, h = ov.WorldHeight!.Value;
        int totalTiles = godView.AllGodHexTiles.Count;
        var tiles = godView.AllGodHexTiles;

        // Write readable God-View Master Atlas Markdown (Turn 1 base + latest live state)
        var md = new StringBuilder(32768);
        md.AppendLine($"# GOD-VIEW OMNISCIENT WORLD MAP (HOST & SPECTATOR ONLY — Turn {turn})");
        md.AppendLine($"- **Frame**: {ov.SandboxFrame} | **Captured UTC**: {ov.CapturedAtUtc:O}");
        md.AppendLine($"- **WorldSeed**: `{ov.WorldSeed}` | **Dimensions**: `{w} x {h}` (`{totalTiles}` hexes, East-West Wrap=`{ov.WorldWrap}`)");
        md.AppendLine($"- **Major Empires**: `{ov.NumberOfMajorEmpires}` | **Minor Factions**: `{ov.NumberOfMinorEmpires}` | **Hexes Captured**: `{tiles.Count}/{totalTiles}`");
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

        var compactGodPayload = new
        {
            Turn = turn,
            ov.SandboxFrame,
            ov.CapturedAtUtc,
            ov.WorldSeed,
            ov.WorldWidth,
            ov.WorldHeight,
            ov.WorldWrap,
            TotalTiles = totalTiles,
            Territories = godView.AllTerritories,
            Curiosities = godView.AllCuriosities,
            HexCellCount = tiles.Count,
            HexCells = tiles.OrderBy(x => x.TileIndex).Select(hx => new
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

        // Finish both renderings before replacing anything. Publish the canonical
        // map last. Each derivative carries the source frame, even across an interrupted refresh.
        string json = JsonSerializer.Serialize(compactGodPayload, PrettyJson);
        string atlas = md.ToString();
        Directory.CreateDirectory(godDir);
        string staticPath = Path.Combine(godDir, "god_static_topography_turn0001.json");
        if (turn <= 2 || !File.Exists(staticPath))
            PublishMapText(staticPath, json);
        PublishMapText(Path.Combine(godDir, "god_world_atlas_latest.md"), atlas);
        PublishMapText(Path.Combine(godDir, "god_world_map_latest.json"), json);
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
