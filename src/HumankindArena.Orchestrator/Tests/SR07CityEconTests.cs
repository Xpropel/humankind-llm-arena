using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-07 City/Economy/Map verification suite:
/// - SR07-CE-1 (R15): DepositOrders tracks monotonic Stopwatch timestamps (quote, queue, review, dispatch, budgetMs)
///   and emits submitted=false pre-dispatch vs submitted=unknown/verify post-dispatch timeout, preserving MR17/R18 pins.
/// - SR07-CE-2 (BF#3): map_atlas(scope="unclaimed") explains excluded water-only/border-only unclaimed counts while
///   keeping pinned ocean exclusion tests intact, and scope="all" tags [LandObserved]/[WaterOnlyObserved]/[NoHexesObserved].
/// - SR07-CE-3 (BF#1): map_city previewItem for a Terraformation entry keeps ERROR [PlacementUnverified] NoDistrictMetadata
///   and explains it is Terraformation (not ExtensionDistrict).
/// - SR07-CE-4 (BF#2): map_city positionable placement preview emits IL-verified ValidateOrderEnqueueConstructible and
///   DistrictPlacementPolicies (AI hint, not hard blocker) note.
/// - SR07-CE-5 (BF#6): map_city queue banner surfaces ConstructionInsideBattle blocking battleId, diplomatic
///   CanJoinBattle access, and notes non-map items may still enqueue.
/// - SR07-CE-6: Line caps, exact EOL, zero BOM, balanced braces, and strict-gate purity.
/// </summary>
public static class SR07CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR07-CE-1 (R15): DepositOrders records monotonic timing tags and distinguishes submitted=false vs unknown/verify", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Orders/DepositOrders.cs"));
            Assert(src.Contains("Stopwatch.GetTimestamp()", StringComparison.Ordinal) &&
                   src.Contains("[R15Timing: quoteMs=", StringComparison.Ordinal) &&
                   src.Contains(", queueMs=", StringComparison.Ordinal) &&
                   src.Contains(", reviewMs=", StringComparison.Ordinal) &&
                   src.Contains(", dispatchMs=", StringComparison.Ordinal) &&
                   src.Contains(", budgetMs=\"+DefaultOrderTimeoutMs", StringComparison.Ordinal) &&
                   src.Contains("enteredPost ? \"unknown/verify\" : \"false\"", StringComparison.Ordinal) &&
                   src.Contains("DepositSyncDispatchUnavailable:", StringComparison.Ordinal) &&
                   src.Contains("upfrontChannelError", StringComparison.Ordinal) &&
                   !src.Contains("OrderBuyoutConstructionByGuid", StringComparison.Ordinal),
                "DepositOrders.cs must emit R15 monotonic timing with pre/post-dispatch submitted state while preserving R18-A03 pins.");
            Assert(Regex.Matches(src, @"IsPositionable!=\(tile>=0\)").Count >= 2 &&
                   Regex.Matches(src, @"IsDirectBuyoutChannelAllowedOnLiveSettlement\(").Count >= 2,
                "DepositOrders.cs must preserve MR17-Alpha-4 checks on both review and non-review paths.");
        });

        run("SR07-CE-2 (BF#3): map_atlas scope=unclaimed reports excluded water-only/border-only counts and tags scope=all cleanly", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "sr07-bf3", LoadId = "sr07-bf3-load", BridgeVersion = "0.6.20",
                    EmpireIndex = 0, Turn = 253, WorldWidth = 40, WorldHeight = 20, WorldWrap = true
                },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredTerritories = new List<TerritoryCompleteState>
                    {
                        new() { TerritoryIndex = 1, Name = "WaterOnly", OwnerEmpireIndex = -1, Claimed = false },
                        new() { TerritoryIndex = 2, Name = "BorderOnly", OwnerEmpireIndex = -1, Claimed = false },
                        new() { TerritoryIndex = 3, Name = "LandFree", OwnerEmpireIndex = -1, Claimed = false }
                    },
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new() { TileIndex = 41, Column = 1, Row = 1, TerritoryIndex = 1, IsWater = true, TerrainType = "TerrainType_Ocean", VisibilityState = "LiveVisible" },
                        new() { TileIndex = 82, Column = 2, Row = 2, TerritoryIndex = 3, IsWater = false, TerrainType = "TerrainType_Prairie", VisibilityState = "LiveVisible" }
                    }
                }
            };

            string unclaimed = LiveMapDatabase.ExecuteMapAtlas(view, "unclaimed", null);
            string all = LiveMapDatabase.ExecuteMapAtlas(view, "all", null);
            Assert(unclaimed.Contains("Terr#3", StringComparison.Ordinal) &&
                   !unclaimed.Contains("Terr#1", StringComparison.Ordinal) &&
                   !unclaimed.Contains("Terr#2", StringComparison.Ordinal) &&
                   unclaimed.Contains("1 water-only observed and 1 border-only unclaimed territory/territories excluded", StringComparison.Ordinal),
                $"scope=unclaimed must keep ocean/border-only rows out while stating exact excluded counts:\n{unclaimed}");
            Assert(all.Contains("Terr#1", StringComparison.Ordinal) && all.Contains("[WaterOnlyObserved]", StringComparison.Ordinal) &&
                   all.Contains("Terr#2", StringComparison.Ordinal) && all.Contains("[NoHexesObserved]", StringComparison.Ordinal) &&
                   all.Contains("Terr#3", StringComparison.Ordinal) && all.Contains("[LandObserved]", StringComparison.Ordinal),
                $"scope=all must label unclaimed territories by observed land/water/border state:\n{all}");

            // When zero land-observed unclaimed territories exist, empty message must still report excluded counts.
            view.Map.ExploredTerritories.RemoveAll(t => t.TerritoryIndex == 3);
            string emptyUnclaimed = LiveMapDatabase.ExecuteMapAtlas(view, "unclaimed", null);
            Assert(emptyUnclaimed.Contains("No unclaimed territory with observed land hexes matched this filter", StringComparison.Ordinal) &&
                   emptyUnclaimed.Contains("1 water-only observed and 1 border-only unclaimed", StringComparison.Ordinal),
                $"Empty scope=unclaimed must explain excluded water-only and border-only territories:\n{emptyUnclaimed}");
        });

        run("SR07-CE-3 (BF#1): map_city labels Terraformation entries truthfully while keeping NoDistrictMetadata prefix", () =>
        {
            var view = BuildCityView(6001UL, "Brasilia", bridgeVersion: "0.6.20");
            view.Settlements[0].AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Reforestation",
                LocalizedName = "Forest",
                Category = "Terraformation",
                IsAvailable = true,
                IsPositionable = true,
                IsEmpireWideConstruction = false,
                IsSharedParticipation = false,
                IsArtificialWonder = false,
                AllowsBoroughExtension = null
            });
            string output = LiveMapDatabase.ExecuteMapCity(view, "6001", "Extension_Base_Reforestation");
            Assert(output.StartsWith("ERROR [PlacementUnverified] NoDistrictMetadata.", StringComparison.Ordinal) &&
                   output.Contains("Terraformation constructible (not an ExtensionDistrict)", StringComparison.Ordinal) &&
                   output.Contains("Extension_Base_Reforestation", StringComparison.Ordinal),
                $"BF#1 Terraformation preview must keep error prefix and label Terraformation truthfully:\n{output}");
        });

        run("SR07-CE-4 (BF#2): map_city positionable preview cites bare-bool ValidateOrderEnqueueConstructible and AI-hint DistrictPlacementPolicies", () =>
        {
            var view = BuildCityView(6350UL, "Cahokia", bridgeVersion: "0.6.20");
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 45, Column = 5, Row = 1, TerritoryIndex = 10, IsWater = false,
                TerrainType = "TerrainType_Prairie", VisibilityState = "LiveVisible"
            });
            view.Settlements[0].AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_PublicOrder",
                LocalizedName = "Commons Quarter",
                Category = "District",
                IsAvailable = true,
                IsPositionable = true,
                IsEmpireWideConstruction = false,
                IsSharedParticipation = false,
                IsArtificialWonder = false,
                AllowsBoroughExtension = true,
                ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                {
                    new() { TileIndex = 45, Column = 5, Row = 1, TerritoryIndex = 10 }
                }
            });
            string output = LiveMapDatabase.ExecuteMapCity(view, "6350", "Extension_Base_PublicOrder");
            Assert(output.Contains("ValidateOrderEnqueueConstructible", StringComparison.Ordinal) &&
                   output.Contains("DistrictPlacementPolicies", StringComparison.Ordinal) &&
                   output.Contains("AI hints, NOT hard placement blockers", StringComparison.Ordinal),
                $"BF#2 preview must report IL-accurate ValidateOrderEnqueueConstructible and AI-hint policies:\n{output}");
        });

        run("SR07-CE-5 (BF#6): map_city queue banner reports ConstructionInsideBattle blocking battleId, JoinBattle access, and non-map note", () =>
        {
            var view = BuildCityView(6350UL, "Cahokia", bridgeVersion: "0.6.20");
            view.Settlements[0].ConstructionQueue.Add(new QueuedConstructionDto
            {
                QueueIndex = 0, ConstructionId = 10UL, DefinitionName = "Extension_Base_PublicOrder",
                TargetTileIndex = 45, TargetColumn = 5, TargetRow = 1, FailureFlags = "ConstructionInsideBattle"
            });
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 27063UL, BattleType = "Skirmish", BattleColumn = 70, BattleRow = 22,
                ArenaSize = 3, IsFinished = false, AttackerEmpireIndex = 3, DefenderEmpireIndex = 1,
                ViewerTurn = new BattleViewerTurnDto { VisibleArenaTiles = new List<int> { 45 } }
            });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3,
                ViewerAccess = new EmbassyAccessDto { CanJoinBattle = false }
            });
            string output = LiveMapDatabase.ExecuteMapCity(view, "6350", null);
            Assert(output.Contains("ConstructionInsideBattle", StringComparison.Ordinal) &&
                   output.Contains("battleId=27063", StringComparison.Ordinal) &&
                   output.Contains("E3: JoinBattle=False", StringComparison.Ordinal) &&
                   output.Contains("Non-map items", StringComparison.Ordinal),
                $"BF#6 map_city banner must show battleId, JoinBattle access, and non-map note:\n{output}");
        });

        run("SR07-CE-6: Line caps, exact EOL, zero BOM, balanced braces, and strict-gate purity", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, bool ExpectLf)[] files =
            {
                ("src/HumankindLLMBridge/Orders/DepositOrders.cs", 960, true),
                ("src/HumankindArena.CliHost/Map/MapAtlasLens.cs", 980, false),
                ("src/HumankindArena.CliHost/Map/MapCityLens.cs", 860, true),
                ("src/HumankindArena.Orchestrator/Tests/SR07CityEconTests.cs", 1000, true)
            };
            foreach (var (rel, cap, expectLf) in files)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " must not contain UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = CountLines(text);
                Assert(lines <= cap, $"{rel} exceeded cap ({lines} > {cap}).");
                if (expectLf) Assert(!text.Contains('\r'), rel + " must use pure LF.");
                else Assert(Regex.Matches(text, "\r\n").Count == text.Count(c => c == '\n'), rel + " must keep pure CRLF.");
                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.Singleline), rel + " has empty catch.");
                Assert(!code.Contains("?? int.MaxValue", StringComparison.Ordinal), rel + " uses ?? int.MaxValue.");
                Assert(!code.Contains(".GetValueOrDefault(", StringComparison.Ordinal), rel + " uses GetValueOrDefault().");
                if (!rel.EndsWith("SR07CityEconTests.cs", StringComparison.Ordinal))
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), rel + " contains ?? 0.");
            }
        });
    }

    private static EmpireCompleteHumanView BuildCityView(ulong guid, string name, string bridgeVersion) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "sr07-ce", LoadId = "sr07-ce-load", BridgeVersion = bridgeVersion,
            EmpireIndex = 0, Turn = 254, SandboxFrame = 300, WorldWidth = 40, WorldHeight = 20, WorldWrap = true
        },
        Map = new MapVisionState
        {
            HexTilesIncluded = true,
            ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 10, Name = "Home", OwnerEmpireIndex = 0, Claimed = true }
            }
        },
        Settlements = new List<SettlementCompleteState>
        {
            new()
            {
                SettlementGuid = guid, Name = name, Status = "City", MainTerritoryIndex = 10,
                AttachedTerritoryIndices = new List<int> { 10 }, IsAbleToProduce = true
            }
        },
        Military = new MilitaryCompleteState(),
        Diplomacy = new DiplomacyCompleteState()
    };

    private static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int count = text.Count(ch => ch == '\n');
        return text.EndsWith('\n') ? count : count + 1;
    }

    private static int CountBraces(string code)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}') depth--;
        }
        return depth;
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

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

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR07-CityEcon assertion failed: " + message);
    }
}
