using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-23r2 city/cache/placement/buyout closure tests (E16, E20, E25).
/// </summary>
public static class SR23r2CityCacheTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR23r2-E25-1: observation sequence, cache generation/epoch, and wonder frame invalidation contracts", () =>
        {
            string root = FindRepoRoot();
            string Read(string rel) => File.ReadAllText(Path.Combine(root, rel));
            string viewDto = Read("src/HumankindArena.Contracts/EmpireCompleteHumanView.cs");
            string playerObs = Read("src/HumankindLLMBridge/Extractors/PlayerObservation.cs");
            string costCache = Read("src/HumankindLLMBridge/Extractors/SandboxCostCache.cs");
            string syncHook = Read("src/HumankindLLMBridge/SnapshotSyncHook.cs");
            string singleSeat = Read("src/HumankindLLMBridge/SnapshotSyncHook.SingleSeat.cs");
            string enricher = Read("src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.cs");
            string enricherExec = Read("src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.Execution.cs");

            Assert(viewDto.Contains("public long? ObservationSequence { get; set; }", StringComparison.Ordinal),
                "TurnMetaAndVictoryState must expose nullable ObservationSequence.");
            Assert(playerObs.Contains("using System.Threading;", StringComparison.Ordinal) &&
                   playerObs.Contains("NextSequence()", StringComparison.Ordinal) &&
                   playerObs.Contains("CaptureSequence", StringComparison.Ordinal) &&
                   playerObs.Contains("ObservationSequence = current.CaptureSequence", StringComparison.Ordinal),
                "PlayerObservation must stamp monotonic CaptureSequence/ObservationSequence.");
            Assert(costCache.Contains("_scopeGeneration", StringComparison.Ordinal) &&
                   costCache.Contains("CurrentGeneration", StringComparison.Ordinal) &&
                   costCache.Contains("long minGeneration", StringComparison.Ordinal),
                "SandboxCostCache must track invalidation generations and expose minGeneration overload.");
            Assert(syncHook.Contains("_invalidationEpoch", StringComparison.Ordinal) &&
                   syncHook.Contains("_cachedOverviewSeq", StringComparison.Ordinal) &&
                   syncHook.Contains("cached.CaptureSequence > Volatile.Read(ref _invalidationEpoch)", StringComparison.Ordinal) &&
                   syncHook.Contains("matchesOverviewFrame", StringComparison.Ordinal) &&
                   syncHook.Contains("if (matchesLiveFrame || matchesOverviewFrame)", StringComparison.Ordinal) &&
                   syncHook.Contains("liveGame.SandboxFrame >= cached.View.Meta.SandboxFrame", StringComparison.Ordinal),
                "SnapshotSyncHook must guard cache reads with _invalidationEpoch while keeping SR19-FP-2 pins.");
            Assert(singleSeat.Contains("batchEpoch", StringComparison.Ordinal) &&
                   singleSeat.Contains("hit.CaptureSequence > batchEpoch", StringComparison.Ordinal),
                "SnapshotSyncHook.SingleSeat must reject cached views captured before batchEpoch.");
            Assert(enricher.Contains("public int SandboxFrame;", StringComparison.Ordinal) &&
                   enricher.Contains("public long? ObservationSequence;", StringComparison.Ordinal) &&
                   enricher.Contains("obsSeq.HasValue && cache.ObservationSequence != obsSeq", StringComparison.Ordinal) &&
                   enricher.Contains("ApplyPreviewResult", StringComparison.Ordinal) &&
                   enricher.Contains("ApplyCachedResults", StringComparison.Ordinal) &&
                   enricherExec.Contains("obsSeq.HasValue && existing.ObservationSequence != obsSeq", StringComparison.Ordinal),
                "WonderPlacementEnricher must track SandboxFrame and invalidate cached verdicts on ObservationSequence changes.");
        });

        run("SR23r2-E25-2: ConstructionQueueTiming isolates non-battle FailureFlags while preserving besieged text", () =>
        {
            var city = new SettlementCompleteState { SettlementGuid = 1900UL, Name = "NomadTown", Status = "City", IsAbleToProduce = true };
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 148, SandboxFrame = 928, BridgeVersion = ArenaRelease.Current },
                Settlements = new List<SettlementCompleteState> { city }
            };
            var horde = new QueuedConstructionDto
            {
                QueueIndex = 0,
                DefinitionName = "Unit_HunnicHorde",
                FailureFlags = "NomadicUnitCannotBeAddedToRegularArmy",
                ProductionCostExact = 100m,
                InvestedProductionExact = 80m,
                CurrentUiRemainingTurns = 1,
                Presentation = new QueuePresentationDto { RemainingProductionTurns = 1, ConstructionQueueFrame = 928, Frozen = false }
            };

            var blocked = ConstructionQueueTiming.For(horde, city, view);
            Assert(blocked.Blocked && blocked.QueueFlagBlocked &&
                   blocked.QueueBlockFlags == "NomadicUnitCannotBeAddedToRegularArmy" &&
                   blocked.Turns == null && blocked.UiTurns == 1 &&
                   blocked.Observation.Contains("NomadicUnitCannotBeAddedToRegularArmy", StringComparison.Ordinal) &&
                   blocked.Observation.Contains("raw UI ETA=1t (stale/unverified while blocked)", StringComparison.Ordinal) &&
                   !blocked.Observation.Contains("| UI 1t", StringComparison.Ordinal) &&
                   !blocked.Observation.Contains("[production paused]", StringComparison.Ordinal),
                $"Unexpected blocked queue timing: {blocked.Observation}");

            city.CityFlags = "Besieged";
            var besieged = ConstructionQueueTiming.For(horde, city, view);
            Assert(besieged.Besieged && besieged.Turns == null &&
                   besieged.Observation == " [besieged — city production paused/uncertain while under siege; pre-siege UI quote=1t incl. reserve]",
                $"Besieged observation changed unexpectedly: {besieged.Observation}");

            city.CityFlags = "";
            horde.FailureFlags = "ConstructionInsideBattle";
            var battlePause = ConstructionQueueTiming.For(horde, city, view);
            Assert(battlePause.Blocked && !battlePause.QueueFlagBlocked &&
                   battlePause.Observation == " | UI 1t [production paused]",
                $"Standard battle pause changed unexpectedly: {battlePause.Observation}");
        });

        run("SR23r2-E16-1: MapCityLens stamps Turn/Frame/ObsSeq and warns on upstream fog filtering", () =>
        {
            EmpireCompleteHumanView BuildView(int frame, long obsSeq, string visState, bool includeFoggedCandidate)
            {
                var tiles = new List<DistrictPlacementOptionDto> { new() { TileIndex = 857, TerritoryIndex = 42, Column = 17, Row = 10 } };
                if (includeFoggedCandidate)
                    tiles.Add(new DistrictPlacementOptionDto { TileIndex = 856, TerritoryIndex = 42, Column = 16, Row = 10 });
                var city = new SettlementCompleteState
                {
                    SettlementGuid = 7267UL,
                    Name = "Carthage",
                    Status = "City",
                    MainTerritoryIndex = 42,
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new()
                        {
                            DefinitionName = "Extension_Base_IndustryDistrict",
                            LocalizedName = "Maker's Quarter",
                            Category = "District",
                            IsAvailable = true,
                            IsPositionable = true,
                            ProductionCostExact = 120m,
                            VisibilityConstraint = "True",
                            VisibilityStatus = "Visible",
                            ValidPlacementTilesTotalCount = tiles.Count,
                            ValidPlacementTiles = tiles
                        }
                    }
                };
                return new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        EmpireIndex = 0, Turn = 358, SandboxFrame = frame,
                        ObservationSequence = obsSeq + 1000L, SeatObservationSequence = obsSeq,
                        WorldWidth = 64, BridgeVersion = ArenaRelease.Current
                    },
                    Map = new MapVisionState
                    {
                        HexTilesIncluded = true,
                        ExploredTerritories = new List<TerritoryCompleteState> { new() { TerritoryIndex = 42, OwnerEmpireIndex = 0 } },
                        ExploredHexTiles = new List<HexTileCompleteState>
                        {
                            new() { TileIndex = 856, TerritoryIndex = 42, Column = 16, Row = 10, VisibilityState = visState },
                            new() { TileIndex = 857, TerritoryIndex = 42, Column = 17, Row = 10, VisibilityState = "LiveVisible" }
                        }
                    },
                    Settlements = new List<SettlementCompleteState> { city }
                };
            }

            string f528 = LiveMapDatabase.ExecuteMapCity(BuildView(528, 201L, "LiveVisible", true), "7267", "Extension_Base_IndustryDistrict", false, false, null, 1);
            Assert(f528.Contains("Turn=`358`, Frame=`528`, SeatObsSeq=`201`", StringComparison.Ordinal) &&
                   !f528.Contains("ObsSeq=`1201`", StringComparison.Ordinal) &&
                   f528.Contains("TotalValidHexes=`2`", StringComparison.Ordinal) &&
                   f528.Contains("Placement Snapshot Freshness", StringComparison.Ordinal) &&
                   f528.Contains("map_city(cityId=\"7267\", previewItem=\"Extension_Base_IndustryDistrict\")", StringComparison.Ordinal),
                $"Unexpected F528 map_city output: {f528}");

            string f542Fog = LiveMapDatabase.ExecuteMapCity(BuildView(542, 202L, "ExploredFogged", true), "7267", "Extension_Base_IndustryDistrict", false, false, null, 1);
            Assert(f542Fog.Contains("Turn=`358`, Frame=`542`, SeatObsSeq=`202`", StringComparison.Ordinal) &&
                   !f542Fog.Contains("ObsSeq=`1202`", StringComparison.Ordinal) &&
                   f542Fog.Contains("TotalValidHexes=`1`", StringComparison.Ordinal) &&
                   f542Fog.Contains("ExcludedFogged=`1`", StringComparison.Ordinal),
                $"Unexpected F542 fogged output: {f542Fog}");

            string f542UpstreamOmitted = LiveMapDatabase.ExecuteMapCity(BuildView(542, 203L, "ExploredFogged", false), "7267", "Extension_Base_IndustryDistrict", false, false, null, 1);
            Assert(f542UpstreamOmitted.Contains("Turn=`358`, Frame=`542`, SeatObsSeq=`203`", StringComparison.Ordinal) &&
                   !f542UpstreamOmitted.Contains("ObsSeq=`1203`", StringComparison.Ordinal) &&
                   f542UpstreamOmitted.Contains("Placement Snapshot Freshness", StringComparison.Ordinal) &&
                   f542UpstreamOmitted.Contains("`ExcludedFogged=0` here does not guarantee fogged tiles do not exist", StringComparison.Ordinal),
                $"Unexpected F542 upstream-omitted output: {f542UpstreamOmitted}");
        });

        run("SR23r2-E20-1: DefinitionAllowsBuyout=false and missing Presentation fail closed across buyout surfaces", () =>
        {
            var econ = new EconomyAndResourcesState
            {
                FixedPointScale = 1000,
                MoneyStock = 50000f, MoneyStockExact = 50000m, MoneyStockRaw = 50000000,
                InfluenceStock = 5000f, InfluenceStockExact = 5000m, InfluenceStockRaw = 5000000,
                Resources = new List<EmpireResourceStateDto>
                {
                    new()
                    {
                        Name = "Resource_Strategic1", MapResourceName = "Resource01", IsStrategic = true,
                        IsDiscovered = true, HasAppeared = true, IsExtractionUnlocked = true, HaveGodAccess = false
                    }
                }
            };
            var nuke = new AvailableConstructionDto
            {
                DefinitionName = "Extension_NationalProject_NuclearTest_Level1",
                Category = "NationalProject",
                IsAvailable = true, IsPositionable = true, ProductionCostExact = 938m,
                BuyoutWithMoneyCost = 3283f, BuyoutMoneyExact = 3283m, OrderMoneyBuyoutExact = 3283m,
                CanAffordMoneyBuyout = true,
                BuyoutInputs = new CatalogBuyoutInputs
                {
                    SettlementStatus = "City", Captured = false, MoneyOnly = false, InfluenceOnly = false,
                    DefinitionAllowsBuyout = false, DefinitionAllowsPopulation = false,
                    BuyoutWithMoney = true, BuyoutWithInfluence = true, BuyoutWithPopulation = true,
                    MoneyActionEnabledByScenario = true, InfluenceActionEnabledByScenario = true, PopulationActionEnabledByScenario = true
                }
            };
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 356, BridgeVersion = ArenaRelease.Current },
                Economy = econ, Settlements = new List<SettlementCompleteState>()
            };

            Assert(CatalogQuote.Currency(nuke, "Money") == false &&
                   CatalogQuote.Currency(nuke, "Influence") == false &&
                   CatalogQuote.Currency(nuke, "Population") == false &&
                   !CatalogQuote.MoneyAllowed(nuke) && !CatalogQuote.CanPay(econ, nuke) &&
                   CatalogQuote.TryGetDirectQuote(nuke, "Money") == null &&
                   !CatalogBuyoutRules.IsDerivedBuyoutClickableNow(nuke, "Money") &&
                   CatalogQuote.Money(nuke) == "unavailable",
                "NuclearTest_Level1 with DefinitionAllowsBuyout=false must fail closed on every currency check.");

            string preview = CatalogQuote.Preview(view, nuke);
            Assert(preview.Contains("CanBeBoughtOut=false", StringComparison.Ordinal) &&
                   !preview.Contains("3283", StringComparison.Ordinal) &&
                   !preview.Contains("Catalog money buyout", StringComparison.Ordinal),
                $"NuclearTest_Level1 preview leaked raw quoted cost: {preview}");

            var queuedNoUi = new QueuedConstructionDto
            {
                QueueIndex = 0, DefinitionName = nuke.DefinitionName,
                BuyoutMoneyExact = 3283m, BuyoutMoneyCost = 3283f, Presentation = null
            };
            Assert(BuyoutLedger.HasMoneyPrice(queuedNoUi) &&
                   !BuyoutLedger.HasMoneyPrice(queuedNoUi, requirePresentation: true) &&
                   !BuyoutLedger.HasMoneyPrice(queuedNoUi, view),
                "Queued row with Presentation=null must fail closed on Bridge >=0.6.19 while keeping 1-arg legacy overload.");

            var campAc = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Strategic1", Category = "District", IsAvailable = true,
                BuyoutWithInfluenceCost = 100f, BuyoutInfluenceExact = 100m,
                BuyoutInputs = new CatalogBuyoutInputs
                {
                    SettlementStatus = "Camp", DefinitionAllowsBuyout = true, BuyoutWithInfluence = true,
                    MoneyOnly = false, InfluenceActionEnabledByScenario = true
                }
            };
            var campView = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 40, BridgeVersion = "0.6.16" },
                Economy = econ,
                Map = new MapVisionState
                {
                    ExploredTerritories = new List<TerritoryCompleteState>
                    {
                        new()
                        {
                            TerritoryIndex = 12, OwnerEmpireIndex = 0,
                            ExploredResourceDeposits = new List<ResourceDepositDto>
                            {
                                new()
                                {
                                    ResourceName = "Resource_Strategic1", IsStrategic = true, TileIndex = 50,
                                    TerritoryIndex = 12, ExtractorStateKnown = true, HasExtractor = false, OwnerEmpireIndex = 0
                                }
                            }
                        }
                    }
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new()
                    {
                        SettlementGuid = 500UL, Name = "Outpost", Status = "Camp", MainTerritoryIndex = 12,
                        AvailableConstructions = new List<AvailableConstructionDto> { campAc }
                    }
                }
            };
            var campAllowed = ActionAvailabilityEvaluator.EvaluateToolAvailability("develop_deposit", campView);
            Assert(campAllowed.IsAvailable && campAllowed.Reason == "HasAffordableUnextractedUnlockedOutpostDeposit",
                $"Positive control for develop_deposit failed: {campAllowed}");

            campAc.BuyoutInputs.DefinitionAllowsBuyout = false;
            var campBlocked = ActionAvailabilityEvaluator.EvaluateToolAvailability("develop_deposit", campView);
            Assert(!campBlocked.IsAvailable && campBlocked.Reason == "NoAffordableUnextractedUnlockedDepositInCompletedCamps",
                $"develop_deposit must reject camp card with DefinitionAllowsBuyout=false: {campBlocked}");
        });

        run("SR23r2-HYG-1: modified/created files satisfy EOL, BOM, line caps, braces, and fallback purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int Cap, bool PureLf, bool CheckNullZero)[]
            {
                ("src/HumankindArena.Contracts/EmpireCompleteHumanView.cs", 400, true, true),
                ("src/HumankindLLMBridge/Extractors/PlayerObservation.cs", 200, true, true),
                ("src/HumankindLLMBridge/Extractors/SandboxCostCache.cs", 400, true, true),
                ("src/HumankindLLMBridge/SnapshotSyncHook.cs", 945, true, true),
                ("src/HumankindLLMBridge/SnapshotSyncHook.SingleSeat.cs", 800, true, true),
                ("src/HumankindLLMBridge/Extractors/SettlementLegalityFacts.cs", 800, false, true),
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs", 1000, false, true),
                ("src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.cs", 700, true, true),
                ("src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.Execution.cs", 500, true, false),
                ("src/HumankindArena.CliHost/Panels/ConstructionQueueTiming.cs", 300, true, true),
                ("src/HumankindArena.CliHost/Map/MapCityLens.cs", 860, true, true),
                ("src/HumankindArena.CliHost/Panels/BuyoutLedger.cs", 1000, true, true),
                ("src/HumankindArena.CliHost/Panels/CatalogQuote.cs", 400, true, true),
                ("src/HumankindArena.CliHost/ActionAvailabilityEvaluator.cs", 970, false, true),
                ("src/HumankindArena.CliHost/Panels/SettlementPanels.cs", 970, false, true),
                ("src/HumankindArena.CliHost/Prompts/Sections/SettlementPromptSection.cs", 980, true, true),
                ("src/HumankindArena.Orchestrator/Tools/Queues/EditableQueueToolHandler.cs", 300, false, true),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Validators/SettlementAndEconomyValidator.cs", 700, false, true),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Translators/EconomyAndSocietyTranslator.cs", 850, false, true),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/OrderFailureLiveEcho.cs", 350, true, true),
                ("src/HumankindArena.Orchestrator/Scenarios/OpeningPanelChecks.cs", 250, true, true),
                ("src/HumankindArena.Orchestrator/Tests/SR23r2CityCacheTests.cs", 400, true, true)
            };
            foreach (var (rel, cap, pureLf, checkNullZero) in targets)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                if (pureLf) Assert(!raw.Contains('\r'), $"{rel} must remain pure LF.");
                else Assert(raw.Contains("\r\n", StringComparison.Ordinal), $"{rel} must preserve CRLF.");
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= cap, $"{rel} exceeded line cap: {lines}/{cap}.");
                string code = StripCommentsAndStrings(raw);
                Assert(code.Count(c => c == '{') == code.Count(c => c == '}'), $"{rel} has unbalanced braces.");
                if (checkNullZero)
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant),
                        $"{rel} contains forbidden null-coalesce zero.");
                Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant),
                    $"{rel} contains forbidden empty catch.");
            }
        });
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR23r2CityCacheTests assertion failed: " + message);
    }
}
