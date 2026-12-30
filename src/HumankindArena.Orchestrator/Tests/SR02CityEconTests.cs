using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-02 city/economy/catalog HighCapacity wiring, truncation removal, and extractor hygiene suite:
/// - SR02-CE-1: SettlementPanels full unit-spawn slots and RenderCitiesPanelForPolicy HighCapacity build catalog.
/// - SR02-CE-2: EconomyAndTradePanels TopMilitaryUpkeep (PlayerLedger + legacy) and Named/Non-Settlement modifier HighCapacity scaling.
/// - SR02-CE-3: LiveMapDatabase.BuildPreClaimWonderTerrainCheck free and queued/overbuild sample scaling under HighCapacity.
/// - SR02-CE-4: InspectionAndMetaToolHandler.ReadDistrictCatalog and ReadPlacementPage unthrottled HighCapacity scaling.
/// - SR02-CE-5: EditableQueueToolHandler.FormatValidPlacementCandidatesSummary HighCapacity scaling.
/// - SR02-CE-6: Line caps, consistent EOL, zero BOM, balanced braces, strict purity, DistrictPlacementDetails ?? 0 removal, and SettlementExpansion catch logging.
/// </summary>
public static class SR02CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR02-CE-1: SettlementPanels renders all unit spawn slots in full mode and scales build catalog under HighCapacity policy", () =>
        {
            var view = MakeBaseView("0.6.20", worldWidth: 20, worldHeight: 20);
            var city = MakeCity(settlementGuid: 2001UL, name: "Hattusa", terrIdx: 0);
            view.Settlements.Add(city);
            view.Map.ExploredTerritories.Add(MakeOwnTerritory(0, 2001UL));

            string[] spawnTypes = { "Land", "Maritime", "Air", "Missile", "ReserveA", "ReserveB" };
            for (int i = 0; i < spawnTypes.Length; i++)
            {
                city.UnitSpawnSlots.Add(new UnitSpawnSlotDto
                {
                    UnitSpawnType = spawnTypes[i],
                    HasSpawnPoint = true,
                    TileIndex = 20 + i,
                    Column = i,
                    Row = 1,
                    IsSelected = i == 0,
                    CanSelectNow = true
                });
            }

            string[] realInfras =
            {
                "Infrastructure_Food_Family01_01", "Infrastructure_Food_Family02_01", "Infrastructure_Food_Family03_01",
                "Infrastructure_Food_Family04_01", "Infrastructure_Industry_Family01_01", "Infrastructure_Industry_Family02_01",
                "Infrastructure_Industry_Family03_01", "Infrastructure_Industry_Family04_01", "Infrastructure_Money_Family01_01",
                "Infrastructure_Money_Family02_01", "Infrastructure_Money_Family03_01", "Infrastructure_Money_Family04_01",
                "Infrastructure_PublicOrder_Family04_01", "Infrastructure_Science_Family01_01", "Infrastructure_Science_Family02_01",
                "Infrastructure_Science_Family03_01", "Infrastructure_Science_Family04_01", "Infrastructure_Money_Family05_01"
            };
            for (int i = 0; i < realInfras.Length; i++)
            {
                city.AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = realInfras[i],
                    LocalizedName = realInfras[i],
                    Category = "Infrastructure",
                    IsAvailable = true,
                    ProductionCost = 100f + i * 10f,
                    ExactTurnsToBuild = 1
                });
            }

            string fullLegacy = EnginePanelInspector.RenderCitiesPanelForPolicy(view, "2001", "", compactMode: false, pageNumber: 0, matchRules: null, policy: PromptBudgetPolicy.Legacy80K);
            string legacyP1 = EnginePanelInspector.RenderCitiesPanelForPolicy(view, "2001", "infra", compactMode: true, pageNumber: 1, matchRules: null, policy: PromptBudgetPolicy.Legacy80K);
            string hiCapP1 = EnginePanelInspector.RenderCitiesPanelForPolicy(view, "2001", "infra", compactMode: true, pageNumber: 1, matchRules: null, policy: PromptBudgetPolicy.HighCapacity1M70);

            Assert(fullLegacy.Contains("`ReserveA`", StringComparison.Ordinal) && fullLegacy.Contains("`ReserveB`", StringComparison.Ordinal),
                "Full cities panel must emit all 6 unit spawn slots instead of clipping to 4.");
            Assert(legacyP1.Contains("Page 1/2", StringComparison.Ordinal) &&
                   !legacyP1.Contains("Infrastructure_Money_Family05_01", StringComparison.Ordinal),
                "Legacy80K compact catalog must keep 15-item paging.");
            Assert(hiCapP1.Contains("Page 1/1", StringComparison.Ordinal) &&
                   hiCapP1.Contains("Infrastructure_Money_Family05_01", StringComparison.Ordinal),
                "HighCapacity1M70 cities panel must render all 18 infrastructures on Page 1/1.");
        });

        run("SR02-CE-2: EconomyAndTradePanels scales upkeep rollup (PlayerLedger + legacy) and Top-10 modifier breakdowns under HighCapacity", () =>
        {
            var liveView = MakeBaseView("0.6.20", worldWidth: 20, worldHeight: 20);
            var legacyView = MakeBaseView("0.6.16", worldWidth: 20, worldHeight: 20);
            foreach (var v in new[] { liveView, legacyView })
            {
                v.Economy.MoneyStock = 500f;
                v.Economy.MoneyStockExact = 500m;
                v.Economy.MoneyNet = 250f;
                v.Economy.MoneyNetExact = 250m;
                v.Economy.UnitCollectionUpkeep = 800f;
                v.Economy.UnitCollectionUpkeepExact = 800m;
                v.Economy.TradeUpkeep = 0f;
                v.Economy.TradeUpkeepExact = 0m;
                v.Settlements.Add(MakeCity(settlementGuid: 2100UL, name: "Nineveh", terrIdx: 0));
                for (int i = 1; i <= 8; i++)
                {
                    v.Military.OwnArmies.Add(new ArmyCompleteState
                    {
                        ArmyGuid = (ulong)(30000 + i),
                        OwnerEmpireIndex = 0,
                        Column = i,
                        Row = 2,
                        UnitsTotalCount = 1,
                        Upkeep = 100f - i,
                        UpkeepExact = 100m - i
                    });
                }
                for (int i = 1; i <= 12; i++)
                {
                    v.Economy.MoneyBreakdown.Add(new PropertyBreakdownLineDto
                    {
                        Label = $"SettleMod_{i:00}",
                        DescriptorName = $"SettleMod_{i:00}",
                        SourceType = "Settlement",
                        Operation = "Add",
                        Gain = 10f + i,
                        GainExact = 10m + i
                    });
                    v.Economy.MoneyBreakdown.Add(new PropertyBreakdownLineDto
                    {
                        Label = $"EmpMod_{i:00}",
                        DescriptorName = $"EmpMod_{i:00}",
                        SourceType = "MajorEmpire",
                        Operation = "Add",
                        Gain = 5f + i,
                        GainExact = 5m + i
                    });
                }
            }

            string liveLegacy = EnginePanelInspector.RenderEconomyPanelForPolicy(liveView, null, PromptBudgetPolicy.Legacy80K);
            string liveHiCap = EnginePanelInspector.RenderEconomyPanelForPolicy(liveView, null, PromptBudgetPolicy.HighCapacity1M70);
            Assert(liveLegacy.Contains(", +2 more", StringComparison.Ordinal) && !liveLegacy.Contains("armyId=30008", StringComparison.Ordinal),
                "Legacy PlayerLedger economy panel must keep Top 6 military upkeep rollup.");
            Assert(!liveHiCap.Contains(", +2 more", StringComparison.Ordinal) && liveHiCap.Contains("armyId=30008", StringComparison.Ordinal),
                "HighCapacity PlayerLedger economy panel must show all 8 positive-upkeep formations.");

            string oldLegacy = EnginePanelInspector.RenderEconomyPanelForPolicy(legacyView, null, PromptBudgetPolicy.Legacy80K);
            string oldHiCap = EnginePanelInspector.RenderEconomyPanelForPolicy(legacyView, null, PromptBudgetPolicy.HighCapacity1M70);
            string oldLegacyLedger = oldLegacy.Split('\n').FirstOrDefault(l => l.Contains("- **Empire Money Ledger Breakdown**:", StringComparison.Ordinal)) ?? string.Empty;
            string oldHiCapLedger = oldHiCap.Split('\n').FirstOrDefault(l => l.Contains("- **Empire Money Ledger Breakdown**:", StringComparison.Ordinal)) ?? string.Empty;
            Assert(oldLegacyLedger.Contains("SettleMod_12", StringComparison.Ordinal) &&
                   oldLegacyLedger.Contains("EmpMod_12", StringComparison.Ordinal) &&
                   oldLegacyLedger.Contains(", +2 more", StringComparison.Ordinal) &&
                   !oldLegacyLedger.Contains("SettleMod_01", StringComparison.Ordinal) &&
                   !oldLegacyLedger.Contains("EmpMod_01", StringComparison.Ordinal) &&
                   oldLegacy.Contains("- **Top Military Upkeep**", StringComparison.Ordinal) &&
                   !oldLegacy.Contains("armyId=30008", StringComparison.Ordinal),
                $"Legacy economy ledger must preserve Top 10 modifiers + '+2 more' suffix (ledger={oldLegacyLedger}).");
            Assert(!Regex.IsMatch(oldHiCapLedger, @"\+\d+ more", RegexOptions.CultureInvariant) &&
                   oldHiCapLedger.Contains("SettleMod_01", StringComparison.Ordinal) &&
                   oldHiCapLedger.Contains("EmpMod_01", StringComparison.Ordinal) &&
                   !Regex.IsMatch(oldHiCap, @"\+\d+ more", RegexOptions.CultureInvariant) &&
                   oldHiCap.Contains("armyId=30008", StringComparison.Ordinal),
                $"HighCapacity economy ledger must emit all 12 settlement modifiers, all 12 non-settlement modifiers, and all 8 upkeep formations (ledger={oldHiCapLedger}).");
        });

        run("SR02-CE-3: MapGeometryAndRules.BuildPreClaimWonderTerrainCheck scales free and queued sample lists under HighCapacity", () =>
        {
            var view = MakeBaseView("0.6.16", worldWidth: 16, worldHeight: 8);
            var city = MakeCity(settlementGuid: 2200UL, name: "Giza", terrIdx: 0);
            var terrSet = new HashSet<int> { 0 };
            var hexMap = new Dictionary<int, HexTileCompleteState>();
            for (int x = 1; x <= 8; x++)
            {
                int ti = 2 * 16 + x;
                var hx = MakeLandHex(ti, x, 2, 0);
                hexMap[ti] = hx;
                view.Map.ExploredHexTiles.Add(hx);
            }
            var wonder = new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era2_Pyramids",
                PlacementRequirements = "Forbidden terrain: Ocean|CoastalWater|Lake|CityTerrain; Not a mountain hex"
            };

            string legacyFree = LiveMapDatabase.BuildPreClaimWonderTerrainCheck(city, wonder, terrSet, hexMap, new HashSet<string>(), view.Meta);
            string hiCapFree = LiveMapDatabase.BuildPreClaimWonderTerrainCheck(city, wonder, terrSet, hexMap, new HashSet<string>(), view.Meta, maxFreeSamples: null, maxAltSamples: null, highCapacity: true);
            Assert(legacyFree.Contains("(6,2)[Terr#0], ...)", StringComparison.Ordinal) && !legacyFree.Contains("(8,2)[Terr#0]", StringComparison.Ordinal),
                "Default free wonder terrain check must cap at 6 sample hexes.");
            Assert(hiCapFree.Contains("(8,2)[Terr#0]", StringComparison.Ordinal) && !hiCapFree.Contains(", ...)", StringComparison.Ordinal),
                "HighCapacity free wonder terrain check must emit all 8 matching hexes.");

            for (int i = 0; i < 8; i++)
            {
                city.ConstructionQueue.Add(new QueuedConstructionDto
                {
                    QueueIndex = i,
                    DefinitionName = "Extension_Base_Industry",
                    TargetTileIndex = 2 * 16 + (i + 1)
                });
            }
            string legacyQueued = LiveMapDatabase.BuildPreClaimWonderTerrainCheck(city, wonder, terrSet, hexMap, new HashSet<string>(), view.Meta);
            string hiCapQueued = LiveMapDatabase.BuildPreClaimWonderTerrainCheck(city, wonder, terrSet, hexMap, new HashSet<string>(), view.Meta, maxFreeSamples: null, maxAltSamples: null, highCapacity: true);
            Assert(legacyQueued.Contains("(4,2)[Terr#0], ...", StringComparison.Ordinal) && !legacyQueued.Contains("(6,2)[Terr#0]", StringComparison.Ordinal),
                "Default queued wonder terrain check must cap at 4 sample hexes.");
            Assert(hiCapQueued.Contains("(8,2)[Terr#0]", StringComparison.Ordinal) && !hiCapQueued.Contains(", ...", StringComparison.Ordinal),
                "HighCapacity queued wonder terrain check must emit all 8 queued matching hexes.");
        });

        run("SR02-CE-4: LiveCityCatalog.ReadDistrictCatalog and ReadPlacementPage unthrottle under HighCapacity", () =>
        {
            var view = MakeBaseView("0.6.20", worldWidth: 20, worldHeight: 10);
            var city = MakeCity(settlementGuid: 2300UL, name: "Kish", terrIdx: 0);
            view.Settlements.Add(city);
            view.Map.ExploredTerritories.Add(MakeOwnTerritory(0, 2300UL));
            var sixSites = new List<DistrictPlacementOptionDto>();
            for (int x = 1; x <= 6; x++)
            {
                int ti = 2 * 20 + x;
                view.Map.ExploredHexTiles.Add(MakeLandHex(ti, x, 2, 0));
                sixSites.Add(new DistrictPlacementOptionDto { TileIndex = ti, Column = x, Row = 2, TerritoryIndex = 0 });
            }

            for (int d = 1; d <= 8; d++)
            {
                city.AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = $"Extension_Custom_C{d:00}",
                    Category = "Extension",
                    IsPositionable = true,
                    AllowsBoroughExtension = true,
                    IsAvailable = true,
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto>()
                });
            }

            int legacyCalls = 0;
            InspectionAndMetaToolHandler.ReadDistrictCatalog(view, "2300:districts", (_, _, _) =>
            {
                legacyCalls++;
                return System.Threading.Tasks.Task.FromResult<DistrictPlacementPreviewResponseDto?>(null);
            }, CancellationToken.None).GetAwaiter().GetResult();
            int hiCapCalls = 0;
            InspectionAndMetaToolHandler.ReadDistrictCatalog(view, "2300:districts", (_, _, _) =>
            {
                hiCapCalls++;
                return System.Threading.Tasks.Task.FromResult<DistrictPlacementPreviewResponseDto?>(null);
            }, CancellationToken.None, maxLiveChecks: null, highCapacity: true).GetAwaiter().GetResult();

            Assert(legacyCalls == 6, $"Default ReadDistrictCatalog must cap live checks at 6, got {legacyCalls}.");
            Assert(hiCapCalls == 8, $"HighCapacity ReadDistrictCatalog must check all 8 missing districts, got {hiCapCalls}.");

            foreach (var ac in city.AvailableConstructions)
            {
                ac.ValidPlacementTiles = new List<DistrictPlacementOptionDto>(sixSites);
                ac.ValidPlacementTilesTotalCount = sixSites.Count;
                ac.ValidPlacementTilesTruncated = false;
            }
            var legacyPage = InspectionAndMetaToolHandler.ReadPlacementPage(view, 0, 120, "2300:placements", "1", request: null, CancellationToken.None).GetAwaiter().GetResult();
            var hiCapPage = InspectionAndMetaToolHandler.ReadPlacementPage(view, 0, 120, "2300:placements", "1", request: null, CancellationToken.None, pageSize: null, maxSiteSamples: null, highCapacity: true).GetAwaiter().GetResult();
            Assert(legacyPage.Succeeded && legacyPage.Feedback.Contains("district survey 1/2", StringComparison.Ordinal) &&
                   legacyPage.Feedback.Contains("+2 more snapshot candidates", StringComparison.Ordinal),
                "Default ReadPlacementPage must preserve 5-per-page and 4-site sample caps.");
            Assert(hiCapPage.Succeeded && hiCapPage.Feedback.Contains("district survey 1/1", StringComparison.Ordinal) &&
                   !hiCapPage.Feedback.Contains("more snapshot candidates", StringComparison.Ordinal) &&
                   hiCapPage.Feedback.Contains("Extension_Custom_C08", StringComparison.Ordinal) &&
                   hiCapPage.Feedback.Contains("(6,2)", StringComparison.Ordinal),
                "HighCapacity ReadPlacementPage must render all 8 districts and all 6 candidates on survey 1/1.");
        });

        run("SR02-CE-5: CityQueueDiagnostics.FormatValidPlacementCandidatesSummary scales beyond 10 under HighCapacity", () =>
        {
            var city = MakeCity(settlementGuid: 2400UL, name: "Lagash", terrIdx: 0);
            var opts = Enumerable.Range(1, 12)
                .Select(x => new DistrictPlacementOptionDto { TileIndex = 20 + x, Column = x, Row = 1, TerritoryIndex = 0 })
                .ToList();

            string legacy = EditableQueueToolHandler.FormatValidPlacementCandidatesSummary(city, "Extension_Base_Food", opts);
            string hiCap = EditableQueueToolHandler.FormatValidPlacementCandidatesSummary(city, "Extension_Base_Food", opts, maxShow: null, constructible: null, highCapacity: true);

            Assert(legacy.Contains("showing 10 of 12", StringComparison.Ordinal) && !legacy.Contains("(12,1)", StringComparison.Ordinal),
                "Default candidate summary must preserve 10-item cap.");
            Assert(!hiCap.Contains("showing ", StringComparison.Ordinal) && hiCap.Contains("(12,1)[Terr#0, Free]", StringComparison.Ordinal),
                "HighCapacity candidate summary must emit all 12 placement options.");
        });

        run("SR02-CE-6: Hygiene, line caps, strict purity, DistrictPlacementDetails null check, and SettlementExpansion catch logging", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, bool ExpectLf)[] files =
            {
                ("src/HumankindArena.CliHost/Panels/SettlementPanels.cs", 970, false),
                ("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs", 860, false),
                ("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.Breakdowns.cs", 400, false),
                ("src/HumankindArena.CliHost/Panels/TreasuryReading.cs", 400, true),
                ("src/HumankindArena.CliHost/Map/MapGeometryAndRules.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/Tools/LiveCityCatalog.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tools/Queues/CityQueueDiagnostics.cs", 1000, false),
                ("src/HumankindLLMBridge/Extractors/DistrictPlacementDetails.cs", 1000, true),
                ("src/HumankindLLMBridge/Extractors/SettlementExpansion.cs", 970, true),
                ("src/HumankindArena.Orchestrator/Tests/SR02CityEconTests.cs", 1000, true)
            };

            foreach (var (rel, cap, expectLf) in files)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " must not have UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = CountLines(text);
                Assert(lines <= cap, $"{rel} exceeded cap ({lines} > {cap}).");
                if (expectLf) Assert(!text.Contains('\r'), rel + " must use pure LF.");
                else Assert(Regex.Matches(text, "\r\n").Count == text.Count(c => c == '\n'), rel + " must keep pure CRLF (no mixed EOL).");
                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.Singleline), rel + " has empty catch.");
                Assert(!code.Contains("?? int.MaxValue", StringComparison.Ordinal), rel + " uses ?? int.MaxValue.");
                if (!rel.EndsWith("SR02CityEconTests.cs", StringComparison.Ordinal))
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), rel + " contains ?? 0.");
            }

            string distDet = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/DistrictPlacementDetails.cs"));
            Assert(distDet.Contains("area.TileIndexes==null || count>area.TileIndexes.Length", StringComparison.Ordinal) &&
                   distDet.Contains("ReadDistrictExactProp(be, \"PublicOrderNet\")", StringComparison.Ordinal) &&
                   distDet.Contains("ReadDistrictExactProp(be, \"PollutionNet\")", StringComparison.Ordinal) &&
                   distDet.Contains("ReadDistrictExactProp(be, \"FortificationBonus\")", StringComparison.Ordinal) &&
                   distDet.Contains("ReadDistrictExactProp(be, \"StealthDetection\")", StringComparison.Ordinal),
                "DistrictPlacementDetails.cs must replace ?? 0 with explicit null/bounds check and retain all 4 *Exact reads.");

            string expText = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/SettlementExpansion.cs"));
            Assert(!Regex.IsMatch(StripCommentsAndStrings(expText), @"\bcatch\s*\{", RegexOptions.CultureInvariant) &&
                   expText.Contains("WarnRegionUnavailable(\"TryEvolutionQuote\", ex)", StringComparison.Ordinal) &&
                   expText.Contains("WarnRegionUnavailable(\"TryEvolution\", ex)", StringComparison.Ordinal) &&
                   expText.Contains("WarnRegionUnavailable(\"TryAttachment\", ex)", StringComparison.Ordinal) &&
                   Regex.Matches(expText, @"CaptureDiagnostics\.Unavailable\s*\(\s*\)\s*;").Count >= 5,
                "SettlementExpansion.cs must log exception root types via WarnRegionUnavailable while preserving >= 5 CaptureDiagnostics.Unavailable() calls.");
        });
    }

    private static EmpireCompleteHumanView MakeBaseView(string bridgeVersion, int worldWidth, int worldHeight) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = bridgeVersion,
            GameId = "sr02-test",
            LoadId = "sr02-load",
            Turn = 120,
            SandboxFrame = 42,
            WorldWidth = worldWidth,
            WorldHeight = worldHeight,
            WorldWrap = false,
            EmpireIndex = 0,
            NumberOfMajorEmpires = 4
        },
        Map = new MapVisionState
        {
            HexTilesIncluded = true,
            TotalWorldTiles = worldWidth * worldHeight,
            ExploredTerritories = new List<TerritoryCompleteState>(),
            ExploredHexTiles = new List<HexTileCompleteState>()
        },
        Economy = new EconomyAndResourcesState
        {
            MoneyBreakdown = new List<PropertyBreakdownLineDto>(),
            Resources = new List<EmpireResourceStateDto>()
        },
        Military = new MilitaryCompleteState
        {
            OwnArmies = new List<ArmyCompleteState>(),
            OwnSquadrons = new List<SquadronCompleteState>(),
            VisibleForeignArmies = new List<ArmyCompleteState>()
        },
        Settlements = new List<SettlementCompleteState>(),
        WondersAndProjects = new WondersAndProjectsState(),
        EraAndCulture = new EraAndCultureState(),
        Technology = new TechnologyCompleteState(),
        Diplomacy = new DiplomacyCompleteState(),
        EventsAndNotifications = new EventsAndNotificationsState()
    };

    private static SettlementCompleteState MakeCity(ulong settlementGuid, string name, int terrIdx) => new()
    {
        SettlementGuid = settlementGuid,
        Name = name,
        Status = "City",
        IsAbleToProduce = true,
        MainTerritoryIndex = terrIdx,
        AttachedTerritoryIndices = new List<int>(),
        Yields = new FimsDto { Food = 10f, Industry = 60f, Money = 20f, Science = 15f, Stability = 80f },
        AvailableConstructions = new List<AvailableConstructionDto>(),
        BuiltInfrastructures = new List<BuiltInfrastructureDto>(),
        ConstructionQueue = new List<QueuedConstructionDto>(),
        Districts = new List<DistrictCompleteState>(),
        UnitSpawnSlots = new List<UnitSpawnSlotDto>()
    };

    private static TerritoryCompleteState MakeOwnTerritory(int index, ulong settlementGuid) => new()
    {
        TerritoryIndex = index,
        Name = $"Terr_{index}",
        OwnerEmpireIndex = 0,
        SettlementGuid = settlementGuid,
        Claimed = true
    };

    private static HexTileCompleteState MakeLandHex(int tileIndex, int col, int row, int terrIdx) => new()
    {
        TileIndex = tileIndex,
        Column = col,
        Row = row,
        TerritoryIndex = terrIdx,
        VisibilityState = "LiveVisible",
        TerrainType = "TerrainType_Grassland",
        MovementType = "Ground",
        NodeFlags = "Stoppable",
        IsWater = false,
        Neighbors = new List<HexNeighborEdgeDto>()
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
            throw new InvalidOperationException("SR02-CityEcon assertion failed: " + message);
    }
}
