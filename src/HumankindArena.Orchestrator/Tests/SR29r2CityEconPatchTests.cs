using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-29r2 city-econ patch tests:
/// - G09: FormatQueueConstructionInsideBattleBanner filters strictly to VisibleArenaTiles overlap, omits ArenaSize=-1,
///   sorts deterministically by BattleGuid, and drops unverified overlap / tick predictions.
/// - G10: ConstructibleAction_RazeDistrict validated city_queue execution + synchronous LastConstructionInfo receipt.
/// - G13: docs/sr29_scenarios/verif_sr29r2_steal_trade_2turns.json structure &amp; G03 explicit Alive=true seats.
/// </summary>
public static class SR29r2CityEconPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR29r2-CEP-1: G09 ConstructionInsideBattle banner filters by VisibleArenaTiles, omits ArenaSize=-1, and stays order-invariant", () =>
        {
            var city = new SettlementCompleteState
            {
                SettlementGuid = 939UL, Name = "Burusa", Status = "City", TileIndex = 100,
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, DefinitionName = "Extension_Base_Food", TargetTileIndex = 101, FailureFlags = "ConstructionInsideBattle" }
                }
            };
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 2, Turn = 359, SandboxFrame = 1200, IsAlive = true, BridgeVersion = ArenaRelease.Current },
                Military = new MilitaryCompleteState { ActiveBattles = new List<BattleCompleteState>() },
                Settlements = new List<SettlementCompleteState> { city }
            };

            string empty = EnginePanelInspector.FormatQueueConstructionInsideBattleBanner(city, view);
            Assert(!empty.Contains("inside overlapping", StringComparison.Ordinal) &&
                   !empty.Contains("battleId=", StringComparison.Ordinal) &&
                   !empty.Contains("next simulation tick", StringComparison.Ordinal) &&
                   empty.Contains("no active battle remains in your live military roster", StringComparison.Ordinal) &&
                   empty.Contains("no visible battle arena overlap confirmed", StringComparison.Ordinal),
                $"empty_roster banner mismatch:\n{empty}");

            view.Military.ActiveBattles.AddRange(new[]
            {
                new BattleCompleteState { BattleGuid = 991001UL, BattleType = "Synthetic", BattleColumn = 1, BattleRow = 1, BattleTileIndex = 77, ArenaSize = 0, IsFinished = false },
                new BattleCompleteState { BattleGuid = 991002UL, BattleType = "Synthetic", BattleColumn = 1, BattleRow = 2, BattleTileIndex = 78, ArenaSize = -1, IsFinished = false }
            });
            string first = EnginePanelInspector.FormatQueueConstructionInsideBattleBanner(city, view);
            view.Military.ActiveBattles.Reverse();
            string reversed = EnginePanelInspector.FormatQueueConstructionInsideBattleBanner(city, view);
            Assert(first == reversed &&
                   !first.Contains("inside overlapping", StringComparison.Ordinal) &&
                   !first.Contains("battleId=", StringComparison.Ordinal) &&
                   !first.Contains("ArenaSize=-1", StringComparison.Ordinal) &&
                   !first.Contains("no active battle remains", StringComparison.Ordinal),
                $"Synthetic unrelated battles must stay excluded and order-invariant:\n{first}\n{reversed}");

            view.Military.ActiveBattles = new List<BattleCompleteState>
            {
                new() { BattleGuid = 500UL, BattleType = "Field", BattleColumn = 10, BattleRow = 10, ArenaSize = -1, IsFinished = false,
                        ViewerTurn = new BattleViewerTurnDto { VisibleArenaTiles = new List<int> { 101 } } },
                new() { BattleGuid = 400UL, BattleType = "Siege", BattleColumn = 9, BattleRow = 9, ArenaSize = 3, IsFinished = false,
                        ViewerTurn = new BattleViewerTurnDto { VisibleArenaTiles = new List<int> { 100 } } }
            };
            string matched = EnginePanelInspector.FormatQueueConstructionInsideBattleBanner(city, view);
            Assert(matched.Contains("inside overlapping", StringComparison.Ordinal) &&
                   matched.IndexOf("battleId=400", StringComparison.Ordinal) < matched.IndexOf("battleId=500", StringComparison.Ordinal) &&
                   matched.Contains("ArenaSize=3", StringComparison.Ordinal) &&
                   !matched.Contains("ArenaSize=-1", StringComparison.Ordinal),
                $"Matched battles must sort by BattleGuid and omit ArenaSize=-1:\n{matched}");
        });

        run("SR29r2-CEP-2: G10 ConstructibleAction_RazeDistrict plans on LiveVisible district and verifies synchronous LastConstructionInfo receipts", () =>
        {
            static EmpireCompleteHumanView RazeView(int frame, string vis, string distType, string distStatus, bool includeRaze = true,
                string? lastDef = null, int? lastTile = null, bool? mainFlag = null, bool keepDist = true, string itemDef = "ConstructibleAction_RazeDistrict")
            {
                var dists = keepDist ? new List<DistrictCompleteState>
                {
                    new() { DistrictGuid = 5501UL, TileIndex = 65, Column = 1, Row = 1, DistrictType = distType, Status = distStatus, RansackHealthRatio = 1f }
                } : new List<DistrictCompleteState>();
                var avail = includeRaze ? new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = itemDef, LocalizedName = itemDef, Category = "ConstructibleAction",
                        IsAvailable = true, IsPositionable = true, IsEmpireWideConstruction = false,
                        IsSharedParticipation = false, IsArtificialWonder = false, AllowsBoroughExtension = null, ProviderEmpireIndex = -1
                    }
                } : new List<AvailableConstructionDto>();
                return new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        GameId = "g10", LoadId = "l10", EmpireIndex = 1, Turn = 248, SandboxFrame = frame,
                        IsAlive = true, IsReady = false, NumberOfMajorEmpires = 4, WorldWidth = 64, WorldHeight = 40,
                        BridgeVersion = ArenaRelease.Current
                    },
                    UnavailableSections = new List<string>(),
                    Map = new MapVisionState
                    {
                        HexTilesIncluded = true,
                        ExploredTerritories = new List<TerritoryCompleteState> { new() { TerritoryIndex = 10, SettlementGuid = 7313UL, OwnerEmpireIndex = 1 } },
                        ExploredHexTiles = new List<HexTileCompleteState> { new() { TileIndex = 65, Column = 1, Row = 1, TerritoryIndex = 10, VisibilityState = vis } }
                    },
                    Settlements = new List<SettlementCompleteState>
                    {
                        new()
                        {
                            SettlementGuid = 7313UL, Name = "Assur", Status = "City", IsAbleToProduce = true,
                            MainTerritoryIndex = 10, TileIndex = 65, ObservedConstructionQueueLength = 0,
                            LastConstructionDefinitionName = lastDef, LastConstructionTileIndex = lastTile,
                            MainBoroughRazedFlag = mainFlag, Districts = dists, AvailableConstructions = avail
                        }
                    }
                };
            }

            var before = RazeView(100, "LiveVisible", "Ruin", "Active");
            var plan = EditableQueueToolHandler.MakeQueuePlan(before, "rz1", new Dictionary<string, string>
            {
                ["op"] = "top", ["cityId"] = "7313", ["item"] = "ConstructibleAction_RazeDistrict", ["x"] = "1", ["y"] = "1"
            }, research: false);
            Assert(plan.Orders.Count == 1 && plan.Orders[0].ActionType == "enqueue_construction" &&
                   plan.Orders[0].Parameters["constructibleName"] == "ConstructibleAction_RazeDistrict" &&
                   plan.Orders[0].Parameters["tileIndex"] == "65",
                "Valid LiveVisible district RazeDistrict must plan enqueue_construction.");

            var cmd = plan.Orders[0];
            Assert(EditableQueueToolHandler.MatchesQueueEdit(before, RazeView(101, "LiveVisible", "Ruin", "Active", lastDef: "ConstructibleAction_RazeDistrict", lastTile: 65, keepDist: false), new[] { cmd }, false),
                "Synchronous ruin removal with LastConstructionInfo must verify.");
            var beforeExt = RazeView(100, "LiveVisible", "Extension", "Active");
            Assert(EditableQueueToolHandler.MatchesQueueEdit(beforeExt, RazeView(101, "LiveVisible", "Extension", "Active", lastDef: "ConstructibleAction_RazeDistrict", lastTile: 65, mainFlag: true), new[] { cmd }, false),
                "Main borough CityFlags |= 128 with LastConstructionInfo must verify.");
            Assert(EditableQueueToolHandler.MatchesQueueEdit(beforeExt, RazeView(101, "LiveVisible", "Extension", "Damaged", lastDef: "ConstructibleAction_RazeDistrict", lastTile: 65), new[] { cmd }, false),
                "Damaged extension with LastConstructionInfo must verify.");
            Assert(!EditableQueueToolHandler.MatchesQueueEdit(before, RazeView(101, "LiveVisible", "Ruin", "Active", keepDist: false), new[] { cmd }, false),
                "Missing LastConstructionInfo must NOT verify.");

            foreach (var bad in new[]
            {
                (RazeView(100, "ExploredFogged", "Ruin", "Active"), "ConstructibleAction_RazeDistrict"),
                (RazeView(100, "LiveVisible", "Extension", "Active", itemDef: "ConstructibleAction_UpgradeAdminCenterVisualAffinity"), "ConstructibleAction_UpgradeAdminCenterVisualAffinity")
            })
            {
                string? code = null;
                try
                {
                    EditableQueueToolHandler.MakeQueuePlan(bad.Item1, "bad", new Dictionary<string, string>
                    {
                        ["op"] = "add", ["cityId"] = "7313", ["item"] = bad.Item2, ["x"] = "1", ["y"] = "1"
                    }, research: false);
                }
                catch (EditableQueueToolHandler.QueueInputException ex) { code = ex.Code; }
                Assert(code == "ActionSiteEvaluationRequired", $"Expected ActionSiteEvaluationRequired for {bad.Item2}, got {code}.");
            }
        });

        run("SR29r2-CEP-3: G13 verif_sr29r2_steal_trade_2turns.json validates cleanly with explicit Alive=true on all seats", () =>
        {
            string path = Path.Combine(FindRepoRoot(), "docs/sr29_scenarios/verif_sr29r2_steal_trade_2turns.json");
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var r = doc.RootElement;
            Assert(r.GetProperty("SourceTurn").GetInt32() == 247 &&
                   r.GetProperty("TimeoutSeconds").GetInt32() == 41700 &&
                   !r.GetProperty("Players").GetProperty("ManualBattles").GetBoolean() &&
                   !r.TryGetProperty("FormalResearchGate", out _) &&
                   r.GetProperty("AtHandoff").GetArrayLength() == 2 &&
                   r.GetProperty("Require").GetArrayLength() == 4 &&
                   r.GetProperty("Require").EnumerateArray().All(e => e.GetProperty("Alive").GetBoolean()),
                "verif_sr29r2_steal_trade_2turns.json schema check failed.");
        });

        run("SR29r2-CEP-4: modified/created SR-29r2 city-econ files satisfy EOL, BOM, line caps, braces, and purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int Cap, bool PureLf)[]
            {
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.MinorHelpers.cs", 980, true),
                ("src/HumankindArena.Contracts/SettlementStateModels.cs", 563, true),
                ("src/HumankindArena.Contracts/SettlementStateModels.Raze.cs", 40, true),
                ("src/HumankindLLMBridge/Extractors/OwnQueuePresentation.cs", 250, true),
                ("src/HumankindArena.Orchestrator/Tools/Queues/CityQueueHandler.cs", 300, false),
                ("src/HumankindArena.Orchestrator/Tools/Queues/QueueExecution.cs", 520, true),
                ("src/HumankindArena.Orchestrator/Tools/Queues/QueueEvidence.cs", 300, true),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.ActionSites.cs", 150, true),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/SettlementAndEconomyToolDefs.cs", 970, false),
                ("src/HumankindArena.Orchestrator/Tests/SR26CityEconPatchTests.cs", 220, true),
                ("src/HumankindArena.Orchestrator/Tests/SR29CityEconPatchTests.cs", 160, true),
                ("src/HumankindArena.Orchestrator/Tests/SR29r2CityEconPatchTests.cs", 260, true),
                ("docs/sr29_scenarios/verif_sr29r2_steal_trade_2turns.json", 120, true)
            };
            foreach (var (rel, cap, pureLf) in targets)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                if (pureLf) Assert(!raw.Contains('\r'), $"{rel} must remain pure LF.");
                else Assert(raw.Contains("\r\n", StringComparison.Ordinal), $"{rel} must preserve CRLF.");
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= cap, $"{rel} exceeded line cap: {lines}/{cap}.");
                if (rel.EndsWith(".cs", StringComparison.Ordinal))
                {
                    string code = StripCommentsAndStrings(raw);
                    Assert(code.Count(c => c == '{') == code.Count(c => c == '}'), $"{rel} has unbalanced braces.");
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), $"{rel} has ?? 0.");
                    Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant), $"{rel} has empty catch.");
                }
            }
        });
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(source, @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SR29r2CityEconPatchTests assertion failed: " + message);
    }
}
