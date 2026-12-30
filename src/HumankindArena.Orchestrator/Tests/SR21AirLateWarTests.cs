using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-21 Air &amp; Late-War follow-up tests:
/// - SF-17 [P2]: FieldOperationsPanel guards negative/-1 and int.MaxValue sentinel timers on infiltrations, trade thefts, and ransacks;
/// - RouteFeedback [P2]: LiveMapDatabase.FormatNativePath never blames "outside live sight" when both endpoints are LiveVisible;
/// - Verifies pure LF, zero BOM, balanced delimiters, line caps, and strict purity across touched files.
/// </summary>
public static class SR21AirLateWarTests
{
    private const int Width = 10, Height = 10, Seat = 0, Turn = 203, Frame = 382;

    public static void Register(Action<string, Action> run)
    {
        run("SR21-AIR-1 (SF-17): FieldOperationsPanel masks negative and int.MaxValue sentinel timers", () =>
        {
            var view = BuildBaseView();
            int tile = 2 * Width + 3;
            view.Military.ActiveInfiltrations.Add(new ActiveInfiltrationDto
            {
                ArmyGuid = 7001UL, ArmyEmpireIndex = Seat, TileIndex = tile, Column = 3, Row = 2,
                InfiltrationType = "Sabotage", InfiltrationTurnsRemaining = -1, InfiltrationTurnsTotal = 3,
                EffectTurnsRemaining = int.MaxValue, EffectTurnsTotal = int.MaxValue, IsFinished = false
            });
            view.Military.ActiveTradeThefts.Add(new ActiveTradeTheftDto
            {
                AllocationVerified = true, StealerEmpireIndex = Seat, TileIndex = tile, Column = 3, Row = 2,
                IsStealing = true, SetupRemainingTurns = int.MaxValue
            });
            view.Military.ActiveRansacks.Add(new ActiveRansackDto
            {
                ArmyGuid = 7002UL, ArmyEmpireIndex = Seat, TileIndex = tile, Column = 3, Row = 2,
                RemainingTurns = 2, InitialDuration = int.MaxValue
            });

            string ops = EnginePanelInspector.InspectPanel(view, "military", "operations");
            Assert(ops.Contains("SetupLeft=unknown, EffectLeft=permanent/permanent", StringComparison.Ordinal) &&
                   ops.Contains("Stealing=True, SetupLeft=permanent", StringComparison.Ordinal) &&
                   ops.Contains("TurnsLeft=2/permanent", StringComparison.Ordinal) &&
                   !ops.Contains("2147483647", StringComparison.Ordinal) &&
                   !ops.Contains("SetupLeft=-1", StringComparison.Ordinal),
                $"SF-17 must mask negative and int.MaxValue timers:\n{ops}");

            // Normal finite timers stay byte-identical.
            view.Military.ActiveInfiltrations[0].InfiltrationTurnsRemaining = 1;
            view.Military.ActiveInfiltrations[0].EffectTurnsRemaining = 5;
            view.Military.ActiveInfiltrations[0].EffectTurnsTotal = 5;
            view.Military.ActiveTradeThefts[0].SetupRemainingTurns = 2;
            view.Military.ActiveRansacks[0].InitialDuration = 3;
            string normalOps = EnginePanelInspector.InspectPanel(view, "military", "operations");
            Assert(normalOps.Contains("SetupLeft=1/3, EffectLeft=5/5", StringComparison.Ordinal) &&
                   normalOps.Contains("Stealing=True, SetupLeft=2", StringComparison.Ordinal) &&
                   normalOps.Contains("TurnsLeft=2/3", StringComparison.Ordinal),
                $"Finite timers must stay unchanged:\n{normalOps}");
        });

        run("SR21-AIR-2 (RouteFeedback): FormatNativePath never blames outside live sight when both endpoints are LiveVisible", () =>
        {
            var view = BuildBaseView();
            int startTile = 2 * Width + 4;
            int adjTile = 2 * Width + 5;
            int farTile = 2 * Width + 8;
            view.Map.ExploredTileCount = view.Map.VisibleTileCount = 3;
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = startTile, Column = 4, Row = 2, VisibilityState = "LiveVisible",
                Neighbors = new List<HexNeighborEdgeDto> { new() { TileIndex = adjTile, Column = 5, Row = 2 } }
            });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = adjTile, Column = 5, Row = 2, VisibilityState = "LiveVisible"
            });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = farTile, Column = 8, Row = 2, VisibilityState = "LiveVisible"
            });
            var army = new ArmyCompleteState
            {
                ArmyGuid = 14525UL, OwnerEmpireIndex = Seat,
                TileIndex = startTile, Column = 4, Row = 2
            };
            view.Military.OwnArmies.Add(army);

            var render = typeof(LiveMapDatabase).GetMethod("FormatNativePath", BindingFlags.NonPublic | BindingFlags.Static)!;
            string RenderTerrainOnly(int destTile, int dx, int dy) =>
                (string)render.Invoke(null, new object?[]
                {
                    view, army, dx, dy,
                    new RoutePreviewResponseDto
                    {
                        LoadId = view.Meta.LoadId, Turn = Turn, ViewerEmpireIndex = Seat,
                        ArmyGuid = army.ArmyGuid, OriginTileIndex = startTile, TargetTileIndex = destTile,
                        TerrainOnly = true, Succeeded = false
                    }
                })!;

            string adj = RenderTerrainOnly(adjTile, 5, 2);
            Assert(adj.Contains("No confirmable LiveVisible route", StringComparison.Ordinal) &&
                   adj.Contains("no steps or path status were disclosed", StringComparison.Ordinal) &&
                   !adj.Contains("returned 0 steps", StringComparison.Ordinal) &&
                   !adj.Contains("Fail", StringComparison.Ordinal) && adj.Contains("No order sent.") &&
                   !adj.Contains("outside live sight", StringComparison.Ordinal),
                $"Adjacent LiveVisible->LiveVisible route must not blame outside live sight:\n{adj}");

            string far = RenderTerrainOnly(farTile, 8, 2);
            Assert(far.Contains("no steps or path status were disclosed", StringComparison.Ordinal) &&
                   !far.Contains("returned 0 steps", StringComparison.Ordinal) &&
                   !far.Contains("traversed", StringComparison.Ordinal) && !far.Contains("Fail", StringComparison.Ordinal) &&
                   !far.Contains("outside live sight", StringComparison.Ordinal),
                $"Non-adjacent endpoints cannot establish any intermediate tile or search failure:\n{far}");

            // When origin is fogged, outside-live-sight wording remains honest.
            view.Map.ExploredHexTiles[0].VisibilityState = "ExploredFogged";
            string fogOrigin = RenderTerrainOnly(adjTile, 5, 2);
            Assert(fogOrigin.Contains("origin outside live sight", StringComparison.Ordinal),
                $"Fogged origin must still note origin outside live sight:\n{fogOrigin}");
        });

        run("SR21-AIR-3: Touched SR-21 files obey pure LF, zero BOM, line caps, balanced delimiters, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var checks = new (string Rel, int MaxLines)[]
            {
                ("src/HumankindArena.CliHost/Panels/FieldOperationsPanel.cs", 970),
                ("src/HumankindArena.CliHost/Map/PlayerPath.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/SR21AirLateWarTests.cs", 1000)
            };
            string forbiddenPrefix = "sk-" + "st-";
            foreach (var (rel, maxLines) in checks)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), rel + " must not have UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF.");
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} has {lines} lines (>{maxLines}).");
                string stripped = StripCommentsAndStrings(raw);
                Assert(CountChars(stripped, '{', '}') == 0 && CountChars(stripped, '(', ')') == 0 && CountChars(stripped, '[', ']') == 0,
                    rel + " has unbalanced delimiters.");
                Assert(!Regex.IsMatch(stripped, @"catch\s*\{\s*\}") &&
                       !Regex.IsMatch(stripped, @"\?\?\s*0\b") &&
                       !raw.Contains("must" + "Purge", StringComparison.Ordinal) &&
                       !raw.Contains(forbiddenPrefix, StringComparison.Ordinal) &&
                       !Regex.IsMatch(stripped, @"\.GetValueOrDefault\s*\(\s*\)"),
                    rel + " violates strict hygiene gate.");
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = Seat, Turn = Turn, SandboxFrame = Frame,
            WorldWidth = Width, WorldHeight = Height,
            GameId = "offline-sr21-air", LoadId = "local", IsAlive = true,
            BridgeVersion = ArenaRelease.Current, NumberOfMajorEmpires = 4,
            FameLeaderboardEnabled = true
        },
        Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = Width * Height }
    };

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

    private static int CountChars(string code, char open, char close)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == open) depth++;
            else if (c == close) depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR21-AirLateWar assertion failed: " + message);
    }
}
