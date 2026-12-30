using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-28 city-econ feedback closure tests (SR27-B FB#1: found_outpost dynamic UnitCost/border-status doc,
/// LiveFormationPanel TerritoryAlreadyClaimed vs map_hex Unclaimed reconciliation, and map_hex header note).
/// </summary>
public static class SR28CityEconPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR28-CEP-1: SR27-B FB#1 found_outpost schema cites ArmySettleCampInstantUnitCost & TerritoryAlreadyClaimed without hardcoded 4", () =>
        {
            string json = JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["found_outpost"].OpenAiDefinition);
            Assert(json.Contains("ArmySettleCampInstantUnitCost", StringComparison.Ordinal) &&
                   json.Contains("Unclaimed hex label is border status only", StringComparison.Ordinal) &&
                   json.Contains("TerritoryAlreadyClaimed", StringComparison.Ordinal) &&
                   !Regex.IsMatch(json, @"\b4[- ]unit|UnitCost\s*=\s*4\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
                $"found_outpost schema must cite dynamic rule & border-status caveat with zero hardcoded 4:\n{json}");
        });

        run("SR28-CEP-2: SR27-B FB#1 LiveFormationPanel reconciles TerritoryAlreadyClaimed with map_hex Unclaimed cleanly (FoW-safe)", () =>
        {
            static List<EngineFlags> Flags(params string[] names) => new()
            {
                new()
                {
                    EnumType = "ArmyActionFailureFlags_Part1",
                    MaskHex = names.Length == 0 ? "0x0" : $"0x{((1UL << names.Length) - 1UL):x}",
                    Names = names
                },
                new() { EnumType = "ArmyActionFailureFlags_Part2", MaskHex = "0x0", Names = Array.Empty<string>() }
            };

            string RunPanel(int? owner, bool? claimed, string? status, string[] siteFlags, string[] btnFlags, decimal? unitCost)
            {
                int tile = 29 * 64 + 61;
                var v = new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        GameId = "g", LoadId = "l", EmpireIndex = 3, Turn = 147, SandboxFrame = 200,
                        IsAlive = true, IsReady = false, NumberOfMajorEmpires = 4,
                        WorldWidth = 64, WorldHeight = 40, WorldWrap = true, BridgeVersion = ArenaRelease.Current
                    },
                    Economy = new EconomyAndResourcesState
                    {
                        MoneyStock = 100f, MoneyStockExact = 100m,
                        InfluenceStock = 50f, InfluenceStockExact = 50m
                    },
                    Map = new MapVisionState
                    {
                        HexTilesIncluded = true,
                        ExploredTerritories = new List<TerritoryCompleteState>
                        {
                            new() { TerritoryIndex = 24, Name = "Dalim", OwnerEmpireIndex = owner, Claimed = claimed, SettlementStatus = status }
                        },
                        ExploredHexTiles = new List<HexTileCompleteState>
                        {
                            new() { TileIndex = tile, Column = 61, Row = 29, TerritoryIndex = 24, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Grassland" }
                        }
                    },
                    Military = new MilitaryCompleteState
                    {
                        OwnArmies = new List<ArmyCompleteState>
                        {
                            new()
                            {
                                ArmyGuid = 3636UL, OwnerEmpireIndex = 3, TileIndex = tile, Column = 61, Row = 29, TerritoryIndex = 24,
                                UnitsTotalCount = 1, Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL } }
                            }
                        }
                    }
                };
                var q = FormationRoster.Select(v, false, 3636UL)!;
                var menu = new FormationMenu
                {
                    Selection = q, Frame = q.FromFrame,
                    CurrentSettlementSite = new CurrentSettlementSiteDto
                    {
                        Tile = q.Tile, Frame = q.FromFrame, CreateCamp = Flags(siteFlags), FoundCity = Flags()
                    },
                    Buttons = new List<FormationButton>
                    {
                        new()
                        {
                            Name = "CreateCamp", Ready = false, FailureFlags = Flags(btnFlags),
                            OwnRestrictions = btnFlags, UnitCostExact = unitCost
                        }
                    }
                };
                var res = LiveFormationPanel.ReadAsync(v, 3, 147, "actions:army:3636", null,
                    (_, _) => Task.FromResult<FormationMenu?>(menu), default).GetAwaiter().GetResult();
                Assert(res.Succeeded, $"LiveFormationPanel failed unexpectedly: {res.Feedback}");
                return res.Feedback;
            }

            // Exact SR27-B combined case: NotEnoughUnits|TerritoryAlreadyClaimed while border shows Unclaimed.
            string combined = RunPanel(-1, false, null, ["NotEnoughUnits", "TerritoryAlreadyClaimed"], ["NotEnoughUnits"], 4m);
            Assert(combined.Contains("NotEnoughUnits; army units=1; general button UnitCost=4; shortfall=3", StringComparison.Ordinal) &&
                   combined.Contains("TerritoryAlreadyClaimed vs map_hex Unclaimed: Terr#24", StringComparison.Ordinal) &&
                   combined.Contains("BeingSettled claim is not yet visible or synced", StringComparison.Ordinal) &&
                   combined.Contains("do not retry found_outpost here", StringComparison.Ordinal) &&
                   !combined.Contains("Owner=E", StringComparison.Ordinal),
                $"Combined SR27-B case mismatch:\n{combined}");

            // Viewer-known owner case reports Owner/Status directly.
            string owned = RunPanel(1, true, "Camp", ["TerritoryAlreadyClaimed"], ["TerritoryAlreadyClaimed"], null);
            Assert(owned.Contains("TerritoryAlreadyClaimed (viewer map Terr#24 Owner=E1, Status=Camp; do not retry found_outpost here)", StringComparison.Ordinal) &&
                   !owned.Contains("vs map_hex Unclaimed", StringComparison.Ordinal),
                $"Owned territory case mismatch:\n{owned}");

            // Claimed with unknown owner stays FoW-safe.
            string claimedUnknown = RunPanel(-1, true, null, ["TerritoryAlreadyClaimed"], ["TerritoryAlreadyClaimed"], null);
            Assert(claimedUnknown.Contains("TerritoryAlreadyClaimed (viewer map Terr#24 Claimed, owner unknown; do not retry found_outpost here)", StringComparison.Ordinal) &&
                   !claimedUnknown.Contains("Owner=E", StringComparison.Ordinal),
                $"Claimed-unknown case mismatch:\n{claimedUnknown}");

            // Negative control: NotEnoughUnits alone emits zero TerritoryAlreadyClaimed text.
            string unitsOnly = RunPanel(-1, false, null, ["NotEnoughUnits"], ["NotEnoughUnits"], 3m);
            Assert(unitsOnly.Contains("general button UnitCost=3; shortfall=2", StringComparison.Ordinal) &&
                   !unitsOnly.Contains("TerritoryAlreadyClaimed", StringComparison.Ordinal),
                $"NotEnoughUnits-only negative control mismatch:\n{unitsOnly}");
        });

        run("SR28-CEP-3: map_hex preserves Unclaimed(suitability unknown) and discloses border-status caveat", () =>
        {
            int tile = 29 * 64 + 61;
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "g", LoadId = "l", EmpireIndex = 3, Turn = 147, SandboxFrame = 200,
                    WorldWidth = 64, WorldHeight = 40, WorldWrap = true, BridgeVersion = ArenaRelease.Current
                },
                Map = new MapVisionState
                {
                    ExploredTerritories = new List<TerritoryCompleteState>
                    {
                        new() { TerritoryIndex = 24, Name = "Dalim", OwnerEmpireIndex = -1, Claimed = false }
                    },
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new() { TileIndex = tile, Column = 61, Row = 29, TerritoryIndex = 24, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Grassland" }
                    }
                }
            };
            string output = LiveMapDatabase.ExecuteMapHex(view, 61, 29, null, null, 0);
            Assert(output.Contains("Terr#24 (Dalim) Unclaimed(suitability unknown)", StringComparison.Ordinal) &&
                   output.Contains("`Unclaimed` is a border-status label only", StringComparison.Ordinal) &&
                   output.Contains("TerritoryAlreadyClaimed", StringComparison.Ordinal) &&
                   output.Contains("ArmySettleCampInstantUnitCost", StringComparison.Ordinal),
                $"map_hex output missing border-status caveat or broke Unclaimed label:\n{output}");
        });

        run("SR28-CEP-4: modified/created SR-28 city-econ files satisfy EOL, BOM, line caps, braces, and purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int Cap, bool PureLf)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Catalog/SettlementAndEconomyToolDefs.cs", 970, false),
                ("src/HumankindArena.Orchestrator/Tools/LiveFormationPanel.cs", 300, true),
                ("src/HumankindArena.CliHost/Map/MapHexAndPinsLens.cs", 970, false),
                ("src/HumankindArena.Orchestrator/Tests/SR28CityEconPatchTests.cs", 220, true)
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
                string code = StripCommentsAndStrings(raw);
                Assert(code.Count(c => c == '{') == code.Count(c => c == '}'), $"{rel} has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), $"{rel} has ?? 0.");
                Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant), $"{rel} has empty catch.");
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
        if (!condition) throw new InvalidOperationException("SR28CityEconPatchTests assertion failed: " + message);
    }
}
