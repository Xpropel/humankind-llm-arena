using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-08 Military Air &amp; Operations tests:
/// - SR06-FB#3 (R26-strict): PlayerPath and PathFailureDetail surface ONLY already viewer-visible
///   LiveVisible observations (0 MP, visible adjacent foreign army, ridge/elevation, visible battle arena,
///   territory access, fortification) while NEVER revealing FoggedStep, OccupiedByHiddenUnit, stealthed armies,
///   fogged neighbors, or causal ZoC verdicts.
/// - SquadronMeta T420/T296 audit &amp; pure-LF / C# 7.3 / strict hygiene checks.
/// </summary>
public static class SR08MilAirOpsTests
{
    private const int Width = 40, Height = 40, Seat = 1, Turn = 357, Frame = 1200;
    private const int Ox = 20, Oy = 30, Dx = 21, Dy = 30;
    private const int OriginTile = Oy * Width + Ox;
    private const int DestTile = Dy * Width + Dx;
    private const int AdjVisTile = 29 * Width + 20;
    private const int AdjStealthTile = 31 * Width + 20;
    private const int AdjFogTile = 30 * Width + 19;

    public static void Register(Action<string, Action> run)
    {
        run("SR08-MAO-1 (SR06-FB#3 / R26): PlayerPath adds LiveVisible 0MP/adjacent-army/battle-arena facts without leaking hidden blockers", () =>
        {
            var view = BuildFb3View();
            var army = view.Military.OwnArmies.Single();
            var terrainOnly = new RoutePreviewResponseDto
            {
                Succeeded = false, TerrainOnly = true, ViewerEmpireIndex = Seat, ArmyGuid = 37903UL,
                OriginTileIndex = OriginTile, TargetTileIndex = DestTile, LoadId = view.Meta.LoadId, Turn = Turn,
                TotalSteps = 0, UnexploredBoundaryTileIndex = -1,
                Steps = new List<RouteStepDto>(), StepTileIndices = new List<int>()
            };

            string text = LiveMapDatabase.FormatRoutePreview(view, army, Dx, Dy, terrainOnly);
            Assert(text.Contains("Army 37903 reports 0 remaining movement this turn", StringComparison.Ordinal) &&
                   text.Contains("Visible E2 armyId=8801 occupies adjacent (20,29) next to origin", StringComparison.Ordinal) &&
                   text.Contains("Destination (21,30) is inside a visible active battle arena", StringComparison.Ordinal) &&
                   text.Contains("Observed ridge between (20,30) and (21,30)", StringComparison.Ordinal) &&
                   text.Contains("Elevation 2 → 4", StringComparison.Ordinal) &&
                   text.Contains("The path result remains unknown.", StringComparison.Ordinal) &&
                   !text.Contains("The failure cause is unconfirmed.", StringComparison.Ordinal),
                $"Expected LiveVisible observations in PlayerPath:\n{text}");
            Assert(!text.Contains("8802", StringComparison.Ordinal) &&
                   !text.Contains("8803", StringComparison.Ordinal) &&
                   !text.Contains("Fogged" + "Step", StringComparison.Ordinal) &&
                   !text.Contains("Occupied" + "ByHiddenUnit", StringComparison.Ordinal) &&
                   !text.Contains("ZoneOfControl", StringComparison.Ordinal),
                $"PlayerPath must never leak stealthed/fogged armies or hidden causal labels:\n{text}");

            // Fogged origin suppresses origin-adjacent army, ridge, and elevation observations.
            view.Map.ExploredHexTiles.Single(h => h.TileIndex == OriginTile).VisibilityState = "ExploredFogged";
            string originFog = LiveMapDatabase.FormatRoutePreview(view, army, Dx, Dy, terrainOnly);
            Assert(originFog.Contains("origin outside live sight", StringComparison.Ordinal) &&
                   !originFog.Contains("8801", StringComparison.Ordinal) &&
                   !originFog.Contains("Observed ridge", StringComparison.Ordinal) &&
                   !originFog.Contains("Elevation", StringComparison.Ordinal),
                $"Fogged origin must not leak neighbor/edge observations:\n{originFog}");
        });

        run("SR08-MAO-2 (SR06-FB#3 / R26): PathFailureDetail surfaces LiveVisible facts on both null and Fail status while keeping fog closed", () =>
        {
            var view = BuildFb3View();
            var cmd = new GameActionCommandDto
            {
                ActionId = "sr08-move-37903", ActionType = "move_army",
                Parameters = new Dictionary<string, string>
                {
                    ["armyGuid"] = "37903", ["tileIndex"] = DestTile.ToString(), ["maxTurns"] = "1"
                }
            };
            var nullRes = new GameActionResultDto
            {
                ActionId = "sr08-move-37903", ActionType = "move_army", Succeeded = false, IsTimeout = false,
                OutcomeKind = OrderOutcomeKind.Failed, OrderResponse = "PlayerPathUnavailable", PathResultStatus = null
            };
            string nullDetail = SimulationOrderToolHandler.PathFailureDetail(cmd, nullRes, view);
            Assert(nullDetail.Contains("0 remaining movement this turn", StringComparison.Ordinal) &&
                   nullDetail.Contains("visible E2 armyId=8801 occupies adjacent (20,29) next to origin", StringComparison.Ordinal) &&
                   nullDetail.Contains("inside a visible active battle arena", StringComparison.Ordinal) &&
                   nullDetail.Contains("observed ridge between (20,30) and (21,30)", StringComparison.Ordinal) &&
                   nullDetail.Contains("elevation 2 → 4", StringComparison.Ordinal) &&
                   nullDetail.Contains("exact cause unconfirmed", StringComparison.Ordinal) &&
                   !nullDetail.Contains("8802", StringComparison.Ordinal) &&
                   !nullDetail.Contains("8803", StringComparison.Ordinal) &&
                   !nullDetail.Contains("Fogged" + "Step", StringComparison.Ordinal) &&
                   !nullDetail.Contains("Occupied" + "ByHiddenUnit", StringComparison.Ordinal) &&
                   !nullDetail.Contains("ZoneOfControl", StringComparison.Ordinal),
                $"PathFailureDetail (null status) mismatch:\n{nullDetail}");

            var failRes = new GameActionResultDto
            {
                ActionId = "sr08-move-37903", ActionType = "move_army", Succeeded = false, IsTimeout = false,
                OutcomeKind = OrderOutcomeKind.Failed, OrderResponse = "PlayerPathUnavailable", PathResultStatus = "Fail"
            };
            string failDetail = SimulationOrderToolHandler.PathFailureDetail(cmd, failRes, view);
            Assert(failDetail.Contains("0 remaining movement this turn", StringComparison.Ordinal) &&
                   failDetail.Contains("8801", StringComparison.Ordinal) &&
                   failDetail.Contains("inside a visible active battle arena", StringComparison.Ordinal) &&
                   failDetail.Contains("The cause is unconfirmed.", StringComparison.Ordinal) &&
                   !failDetail.Contains("8802", StringComparison.Ordinal) &&
                   !failDetail.Contains("8803", StringComparison.Ordinal) &&
                   !failDetail.Contains("ZoneOfControl", StringComparison.Ordinal),
                $"PathFailureDetail (Fail status) mismatch:\n{failDetail}");

            // ExploredFogged destination keeps OutsideLiveSight with zero leaks.
            view.Map.ExploredHexTiles.Single(h => h.TileIndex == DestTile).VisibilityState = "ExploredFogged";
            string fogDetail = SimulationOrderToolHandler.PathFailureDetail(cmd, nullRes, view);
            Assert(fogDetail.Contains("OutsideLiveSight", StringComparison.Ordinal) &&
                   !fogDetail.Contains("8801", StringComparison.Ordinal) &&
                   !fogDetail.Contains("8802", StringComparison.Ordinal) &&
                   !fogDetail.Contains("battle arena", StringComparison.Ordinal) &&
                   !fogDetail.Contains("ridge", StringComparison.Ordinal),
                $"Fogged destination must stay strictly closed:\n{fogDetail}");
        });

        run("SR08-MAO-3: SquadronMeta T420/T296 readiness, zero forbidden hidden-path leaks, and strict file/EOL/C#7.3 hygiene", () =>
        {
            string root = FindRepoRoot();
            var checks = new (string Rel, bool CheckCs73)[]
            {
                ("src/HumankindArena.CliHost/Map/PlayerPath.cs", false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/PathFailureDetail.cs", false),
                ("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.SquadronMeta.cs", true),
                ("src/HumankindArena.Orchestrator/Tests/SR08MilAirOpsTests.cs", false)
            };
            foreach (var (rel, checkCs73) in checks)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), rel + " must not have UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF.");
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= 1000, $"{rel} has {lines} lines (>1000).");
                string stripped = StripCommentsAndStrings(raw);
                Assert(CountBraces(stripped) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(stripped, @"catch\s*\{\s*\}"), rel + " must not contain empty catch blocks.");
                Assert(!Regex.IsMatch(stripped, @"\?\?\s*0\b") &&
                       !raw.Contains("must" + "Purge", StringComparison.Ordinal) &&
                       !Regex.IsMatch(stripped, @"\.GetValueOrDefault\s*\(\s*\)"),
                    rel + " violates strict hygiene gate.");
                if (!rel.EndsWith("SR08MilAirOpsTests.cs", StringComparison.Ordinal))
                {
                    Assert(!raw.Contains("Fogged" + "Step", StringComparison.Ordinal) &&
                           !raw.Contains("Occupied" + "ByHiddenUnit", StringComparison.Ordinal),
                        rel + " must never emit Fogged" + "Step or Occupied" + "ByHiddenUnit (R26).");
                }
                if (checkCs73)
                {
                    Assert(!Regex.IsMatch(stripped, @"\bis\s+not\b") &&
                           !Regex.IsMatch(stripped, @"\bswitch\s*\{") &&
                           !Regex.IsMatch(stripped, @"(?<![A-Za-z0-9_])new\s*\("),
                        rel + " must stay strict C# 7.3 compatible.");
                }
            }

            string sqMeta = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.SquadronMeta.cs"), Encoding.UTF8);
            Assert(sqMeta.Contains("GetSquadronType", StringComparison.Ordinal) &&
                   sqMeta.Contains("ComputeCanFlyWholeSquadronNow", StringComparison.Ordinal) &&
                   sqMeta.Contains("HasAnyPatrollingUnit", StringComparison.Ordinal) &&
                   sqMeta.Contains("HasAnyExploredTileInTerritory", StringComparison.Ordinal),
                "SquadronMeta.cs must preserve all native metadata and FoW patrol coverage checks.");
        });
    }

    private static EmpireCompleteHumanView BuildFb3View()
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = Seat, Turn = Turn, SandboxFrame = Frame,
                WorldWidth = Width, WorldHeight = Height,
                GameId = "offline-sr08-fb3", LoadId = "local", IsAlive = true,
                BridgeVersion = ArenaRelease.Current
            },
            Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = Width * Height }
        };
        var originHex = new HexTileCompleteState
        {
            TileIndex = OriginTile, Column = Ox, Row = Oy, TerritoryIndex = 1, Elevation = 2,
            VisibilityState = "LiveVisible",
            Neighbors = new List<HexNeighborEdgeDto>
            {
                new() { TileIndex = DestTile, Column = Dx, Row = Dy, HasRidge = true },
                new() { TileIndex = AdjVisTile, Column = 20, Row = 29 },
                new() { TileIndex = AdjStealthTile, Column = 20, Row = 31 },
                new() { TileIndex = AdjFogTile, Column = 19, Row = 30 }
            }
        };
        view.Map.ExploredHexTiles.Add(originHex);
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = DestTile, Column = Dx, Row = Dy, TerritoryIndex = 1, Elevation = 4, VisibilityState = "LiveVisible" });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = AdjVisTile, Column = 20, Row = 29, TerritoryIndex = 1, VisibilityState = "LiveVisible", VisibleArmyGuid = 8801UL });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = AdjStealthTile, Column = 20, Row = 31, TerritoryIndex = 1, VisibilityState = "LiveVisible", VisibleArmyGuid = 0UL });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = AdjFogTile, Column = 19, Row = 30, TerritoryIndex = 1, VisibilityState = "ExploredFogged", VisibleArmyGuid = 8803UL });
        view.Military.OwnArmies.Add(new ArmyCompleteState
        {
            ArmyGuid = 37903UL, OwnerEmpireIndex = Seat, TileIndex = OriginTile, Column = Ox, Row = Oy,
            IsLocked = false, CanMoveOnWater = false,
            Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL, MovementRatio = 0f, MovementRatioExact = 0m } }
        });
        view.Military.VisibleForeignArmies.Add(new ArmyCompleteState { ArmyGuid = 8801UL, OwnerEmpireIndex = 2, TileIndex = AdjVisTile, Column = 20, Row = 29, IsInvisible = false });
        view.Military.VisibleForeignArmies.Add(new ArmyCompleteState { ArmyGuid = 8802UL, OwnerEmpireIndex = 2, TileIndex = AdjStealthTile, Column = 20, Row = 31, IsInvisible = true });
        view.Military.VisibleForeignArmies.Add(new ArmyCompleteState { ArmyGuid = 8803UL, OwnerEmpireIndex = 2, TileIndex = AdjFogTile, Column = 19, Row = 30, IsInvisible = false });
        view.Military.ActiveBattles.Add(new BattleCompleteState
        {
            BattleGuid = 991UL, IsFinished = false,
            ViewerTurn = new BattleViewerTurnDto { EmpireIndex = Seat, VisibleArenaTiles = new List<int> { DestTile } }
        });
        return view;
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static int CountBraces(string code)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == '{') depth++;
            else if (c == '}') depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR08-MilAirOps assertion failed: " + message);
    }
}
