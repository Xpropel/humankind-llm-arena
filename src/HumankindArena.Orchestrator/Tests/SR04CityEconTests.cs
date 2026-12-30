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
/// SR-04 City/Economy/Map verification suite:
/// - SR04-CE-1: MapCityLens wires WonderPlacementSiteRegistry.FormatMapCityEligibleCitiesLineForPolicy +
///   BuildPreClaimWonderTerrainCheck HighCapacity, and InspectionAndMetaToolHandler wires ResolvePanelHighCapacity(ctx).
/// - SR04-CE-2: SettlementAndEconomyOrders.EnrichBuyoutInvalidDiagnostics adds sync-thread checks 4/5/6
///   (IsValid, CheckTileNationalProjectNoOverlap, CanAffordPopulationCost) without nesting CityRead.Locked.
/// - SR04-CE-3: Cleaned 4 pre-existing = -1 locals (SettlementPanels:909, MapGeometryAndRules:412/647,
///   CityQueueDiagnostics:66) with behavioral checks preserving exact semantics.
/// - SR04-CE-4: Line caps, exact EOL (LF vs CRLF), zero BOM, balanced braces, and strict-gate purity.
/// </summary>
public static class SR04CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR04-CE-1: ExecuteMapCity scales eligible wonder cities/coords via FormatMapCityEligibleCitiesLineForPolicy and InspectionAndMetaToolHandler forwards HighCapacity", () =>
        {
            WonderPlacementSiteRegistry.ClearAllForTesting();
            try
            {
                var view = new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        GameId = "sr04-ce-game", LoadId = "sr04-ce-load", BridgeVersion = "0.6.16",
                        EmpireIndex = 0, Turn = 28, SandboxFrame = 77, WorldWidth = 40, WorldHeight = 24, WorldWrap = true
                    },
                    Map = new MapVisionState { HexTilesIncluded = true },
                    WondersAndProjects = new WondersAndProjectsState(),
                    Economy = new EconomyAndResourcesState(),
                    EraAndCulture = new EraAndCultureState { CurrentEraIndex = 2 },
                    Settlements = new List<SettlementCompleteState>()
                };
                var wonder = new ArtificialWonderDto
                {
                    DefinitionName = "Extension_ArtificialWonder_Era2_HangingGardens",
                    LocalizedName = "Hanging Gardens",
                    Status = "Available",
                    ClaimedByEmpireIndex = -1,
                    CanClaimNow = true,
                    ValidPlacementSitesKnown = true,
                    ValidPlacementSiteCount = 48
                };
                view.WondersAndProjects.ArtificialWonders.Add(wonder);

                var inspected = new SettlementCompleteState { SettlementGuid = 7099UL, Name = "EmptyCity", Status = "City" };
                view.Settlements.Add(inspected);

                var validTiles = new List<DistrictPlacementOptionDto>();
                var perSett = new List<WonderPlacementSiteDto>();
                for (int c = 0; c < 8; c++)
                {
                    ulong guid = (ulong)(7000 + c);
                    view.Settlements.Add(new SettlementCompleteState { SettlementGuid = guid, Name = $"SiteCity{c}", Status = "City" });
                    var indices = Enumerable.Range(0, 6).Select(k => (c + 1) * view.Meta.WorldWidth + 5 + k).ToList();
                    foreach (int ti in indices)
                        validTiles.Add(new DistrictPlacementOptionDto { TileIndex = ti, Column = ti % view.Meta.WorldWidth, Row = ti / view.Meta.WorldWidth, TerritoryIndex = c + 1 });
                    perSett.Add(new WonderPlacementSiteDto { SettlementGuid = guid, SettlementName = $"SiteCity{c}", ValidTileCount = 6, ValidTileIndices = indices });
                }

                WonderPlacementSiteRegistry.RecordFromPreview(
                    0, view.Meta.Turn, wonder.DefinitionName,
                    new WonderPlacementPreviewDto
                    {
                        EmpireIndex = 0, DefinitionName = wonder.DefinitionName, Succeeded = true,
                        ValidTileCount = validTiles.Count, ValidTiles = validTiles, PerSettlement = perSett
                    },
                    view.Meta.GameId, view.Meta.LoadId);

                string legacyOut = LiveMapDatabase.ExecuteMapCity(
                    view, "7099", wonder.DefinitionName, compact: false, freeOnly: false, live: null, page: 1, pageSize: null, highCapacity: false);
                string highCapOut = LiveMapDatabase.ExecuteMapCity(
                    view, "7099", wonder.DefinitionName, compact: false, freeOnly: false, live: null, page: 1, pageSize: null, highCapacity: true);

                Assert(legacyOut.Contains("+2 more own city/cities", StringComparison.Ordinal) &&
                       legacyOut.Contains("SiteCity0", StringComparison.Ordinal) &&
                       !legacyOut.Contains("SiteCity7", StringComparison.Ordinal),
                    $"Legacy ExecuteMapCity must retain 6-city cap; got:\n{legacyOut}");
                Assert(highCapOut.Contains("SiteCity7", StringComparison.Ordinal) &&
                       !highCapOut.Contains("+2 more own city/cities", StringComparison.Ordinal) &&
                       !highCapOut.Contains("(+2 more; use map_city", StringComparison.Ordinal),
                    $"HighCapacity ExecuteMapCity must show all 8 cities and all 6 coords; got:\n{highCapOut}");

                string root = FindRepoRoot();
                string mapCitySrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Map/MapCityLens.cs"));
                string handlerSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.cs"));
                Assert(mapCitySrc.Contains("WonderPlacementSiteRegistry.FormatMapCityEligibleCitiesLineForPolicy(", StringComparison.Ordinal) &&
                       mapCitySrc.Contains("highCapacity ? PromptBudgetPolicy.HighCapacity1M70 : PromptBudgetPolicy.Legacy80K", StringComparison.Ordinal) &&
                       mapCitySrc.Contains("maxFreeSamples: null, maxAltSamples: null, highCapacity: true", StringComparison.Ordinal),
                    "MapCityLens.cs must thread highCapacity into FormatMapCityEligibleCitiesLineForPolicy and BuildPreClaimWonderTerrainCheck.");
                Assert(handlerSrc.Contains("highCapacity: ResolvePanelHighCapacity(ctx)", StringComparison.Ordinal),
                    "InspectionAndMetaToolHandler.cs must pass ResolvePanelHighCapacity(ctx) into LiveMapDatabase.ExecuteMapCity.");
            }
            finally
            {
                WonderPlacementSiteRegistry.ClearAllForTesting();
            }
        });

        run("SR04-CE-2: SettlementAndEconomyOrders.EnrichBuyoutInvalidDiagnostics runs checks 4/5/6 on Sandbox sync thread without nesting CityRead.Locked", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs"));
            Assert(src.Contains("AccessTools.Method(BuyoutConstructibleHelperType, \"IsValid\", new[] { typeof(ConstructibleDefinition), LiberateSettlementSimType, typeof(int) })", StringComparison.Ordinal) &&
                   src.Contains("AccessTools.Method(BuyoutConstructibleHelperType, \"CheckTileNationalProjectNoOverlap\", new[] { typeof(int) })", StringComparison.Ordinal) &&
                   src.Contains("AccessTools.Method(BuyoutDeptTreasuryType, \"CanAffordPopulationCost\", new[] { LiberateSettlementSimType, typeof(ConstructibleDefinition) })", StringComparison.Ordinal) &&
                   src.Contains("AccessTools.Field(BuyoutMajorEmpireType, \"DepartmentOfTheTreasury\")", StringComparison.Ordinal),
                "SettlementAndEconomyOrders.cs must cache checks 4/5/6 reflection handles matching IL #89.");

            int start = src.IndexOf("private static GameActionResultDto EnrichBuyoutInvalidDiagnostics(", StringComparison.Ordinal);
            Assert(start > 0, "EnrichBuyoutInvalidDiagnostics not found.");
            string body = src.Substring(start);
            int syncStart = body.IndexOf("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal);
            int lockedStart = body.IndexOf("CityRead.Locked(", StringComparison.Ordinal);
            Assert(lockedStart > 0 && syncStart > lockedStart,
                "EnrichBuyoutInvalidDiagnostics must dispatch sync-thread checks AFTER CityRead.Locked completes.");

            string syncTail = body.Substring(syncStart);
            int catchIdx = syncTail.IndexOf("catch (Exception ex)", StringComparison.Ordinal);
            string syncBlock = catchIdx > 0 ? syncTail.Substring(0, catchIdx) : syncTail;
            Assert(!syncBlock.Contains("CityRead.Locked(", StringComparison.Ordinal) &&
                   syncBlock.Contains("ResolveOptionalTileIndex(p)", StringComparison.Ordinal) == false &&
                   body.Substring(0, syncStart).Contains("ResolveOptionalTileIndex(p)", StringComparison.Ordinal) &&
                   syncBlock.Contains("CompleteHumanStateExtractor.OwnsLiveSettlement(simCity, simEmp)", StringComparison.Ordinal) &&
                   syncBlock.Contains("ConstructibleIsValid=false(tile=", StringComparison.Ordinal) &&
                   syncBlock.Contains("CheckTileNationalProjectNoOverlap=false(tile=", StringComparison.Ordinal) &&
                   syncBlock.Contains("currency != \"Population\"", StringComparison.Ordinal) &&
                   syncBlock.Contains("CanAffordPopulationCost=false", StringComparison.Ordinal) &&
                   syncBlock.Contains("BuyoutSyncDispatchUnavailable", StringComparison.Ordinal),
                "EnrichBuyoutInvalidDiagnostics sync block must evaluate checks 4/5/6 cleanly without CityRead.Locked nesting.");
        });

        run("SR04-CE-3: Cleaned = -1 locals preserve exact behavior in TryGetRevealedHexDeposit, FormatQueueBankedIndustryDeltaEcho, and workforce starvation notes", () =>
        {
            var appeared = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Strategic01" };
            var hiddenTile = new HexTileCompleteState
            {
                TileIndex = 10, Column = 2, Row = 1, VisibilityState = "GodOmniscient",
                ResourceDepositName = "Strategic01", ResourceDepositIndex = 5
            };
            bool hiddenOk = LiveMapDatabase.TryGetRevealedHexDeposit(hiddenTile, appeared, out _, out _, out int hiddenDepIdx);
            Assert(!hiddenOk && hiddenDepIdx == 0,
                $"Unrevealed/spectator deposit must return false with depositIndex=0, got ok={hiddenOk}, depIdx={hiddenDepIdx}.");

            var revealedZeroTile = new HexTileCompleteState
            {
                TileIndex = 11, Column = 3, Row = 1, VisibilityState = "LiveVisible",
                ResourceDepositName = "Strategic01", ResourceDepositIndex = 0
            };
            bool zeroOk = LiveMapDatabase.TryGetRevealedHexDeposit(revealedZeroTile, appeared, out string rId, out _, out int zeroDepIdx);
            Assert(zeroOk && rId == "Strategic01" && zeroDepIdx == 0,
                $"Revealed deposit with genuine index 0 must still return true with depIdx=0, got ok={zeroOk}, id={rId}, depIdx={zeroDepIdx}.");

            var beforeCity = new SettlementCompleteState
            {
                SettlementGuid = 500UL,
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, ConstructionId = 101UL, DefinitionName = "Infra_A", LocalizedName = "Infra A", InvestedProductionExact = 25m, ProductionCostExact = 100m },
                    new() { QueueIndex = 1, ConstructionId = 102UL, DefinitionName = "Infra_B", LocalizedName = "Infra B", InvestedProductionExact = 40m, ProductionCostExact = 100m }
                }
            };
            var afterCity = new SettlementCompleteState
            {
                SettlementGuid = 500UL,
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, ConstructionId = 103UL, DefinitionName = "Infra_C", LocalizedName = "Infra C", InvestedProductionExact = 10m, ProductionCostExact = 100m },
                    new() { QueueIndex = 1, ConstructionId = 101UL, DefinitionName = "Infra_A", LocalizedName = "Infra A", InvestedProductionExact = 25m, ProductionCostExact = 100m }
                }
            };
            string deltaEcho = EditableQueueToolHandler.FormatQueueBankedIndustryDeltaEcho(beforeCity, afterCity);
            Assert(deltaEcho.Contains("Infra A", StringComparison.Ordinal) && !deltaEcho.Contains("Infra B", StringComparison.Ordinal),
                $"Banked industry delta echo must match reordered Infra_A and skip unmatched Infra_B; got: {deltaEcho}");

            var starvView = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 15, BridgeVersion = "0.6.20" },
                Settlements = new List<SettlementCompleteState>
                {
                    new()
                    {
                        SettlementGuid = 801UL, Name = "Alpha", Status = "City", Population = 3, GrowthNet = -2.5f,
                        Workplaces = new List<WorkplaceSlotDto> { new() { WorkplaceType = "Food", AssignedPopulation = 1f, MaxSlots = 2f } }
                    },
                    new()
                    {
                        SettlementGuid = 802UL, Name = "Beta", Status = "City", Population = 4, GrowthNet = -1.5f,
                        Workplaces = new List<WorkplaceSlotDto> { new() { WorkplaceType = "Food", AssignedPopulation = 1f, MaxSlots = 2f } }
                    }
                }
            };
            string workforce = EnginePanelInspector.RenderCitiesPanelForPolicy(starvView, null, "workforce");
            int crisisNotes = Regex.Matches(workforce, "Starvation Crisis").Count;
            Assert(crisisNotes == 2, $"Expected 2 starvation crisis notes across 2 starving cities, got {crisisNotes}:\n{workforce}");

            string root = FindRepoRoot();
            foreach (string rel in new[]
            {
                "src/HumankindArena.CliHost/Panels/SettlementPanels.cs",
                "src/HumankindArena.CliHost/Map/MapGeometryAndRules.cs",
                "src/HumankindArena.Orchestrator/Tools/Queues/CityQueueDiagnostics.cs"
            })
            {
                string code = StripCommentsAndStrings(File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar))));
                Assert(!Regex.IsMatch(code, @"(?<![><=!])=\s*-1\b"), rel + " still contains '= -1' assignment.");
            }
        });

        run("SR04-CE-4: Line caps, exact EOL, zero BOM, balanced braces, and strict-gate purity", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, bool ExpectLf, int MaxGvod)[] files =
            {
                ("src/HumankindArena.CliHost/Map/MapCityLens.cs", 860, true, 0),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.cs", 1000, true, 17),
                ("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs", 960, false, 0),
                ("src/HumankindArena.CliHost/Panels/SettlementPanels.cs", 970, false, 0),
                ("src/HumankindArena.CliHost/Map/MapGeometryAndRules.cs", 1000, false, 0),
                ("src/HumankindArena.Orchestrator/Tools/Queues/CityQueueDiagnostics.cs", 1000, false, 0),
                ("src/HumankindArena.Orchestrator/Tests/SR04CityEconTests.cs", 1000, true, 0)
            };

            foreach (var (rel, cap, expectLf, maxGvod) in files)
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
                Assert(Regex.Matches(code, @"\.GetValueOrDefault\(").Count <= maxGvod, rel + " introduced GetValueOrDefault().");
                if (!rel.EndsWith("SR04CityEconTests.cs", StringComparison.Ordinal))
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), rel + " contains ?? 0.");
            }
        });
    }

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
            throw new InvalidOperationException("SR04-CityEcon assertion failed: " + message);
    }
}
