using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunDeepRound04BWondersCityDepositsTests(Action<string, Action> Run)
    {
        Run("Round04B-1: WondersAndDeedsPanels strips rich-text markup without mid-word chops, renders WonderInfluenceThreshold / ProductionGainPerTurn / no debug cancellation / coastal terrain rules, reconciles NotEnoughWonderCulturalStock, and compacts all-claimed foreign wonders", () =>
        {
            // (a) Rich-text markup cleaning & word-boundary truncation.
            string cleaned = EnginePanelInspector.CleanWonderMarkup(
                "<c=FFFFFF><b>Holy Site</b></c>: +20 <color=#FFD700>[FaithColored]</color> and <link=foo>Stability</link>");
            Assert(!cleaned.Contains("<c=", StringComparison.Ordinal) &&
                   !cleaned.Contains("<b>", StringComparison.Ordinal) &&
                   !cleaned.Contains("</b>", StringComparison.Ordinal) &&
                   !cleaned.Contains("</c>", StringComparison.Ordinal) &&
                   !cleaned.Contains("<color=", StringComparison.Ordinal) &&
                   !cleaned.Contains("<link=", StringComparison.Ordinal) &&
                   cleaned.Contains("Holy Site", StringComparison.Ordinal) &&
                   cleaned.Contains("Faith", StringComparison.Ordinal) &&
                   cleaned.Contains("Stability", StringComparison.Ordinal),
                $"CleanWonderMarkup must strip all Unity/HTML rich-text tags cleanly. Got: '{cleaned}'");

            string longText = "Grants massive religious output across every adjacent territory and strengthens diplomatic stability across continental boundaries";
            string truncated = EnginePanelInspector.TruncateWonderTextAtWordBoundary(longText, 48);
            Assert(truncated.Length <= 48 && truncated.EndsWith("...", StringComparison.Ordinal) &&
                   !truncated.EndsWith("terr...", StringComparison.Ordinal) &&
                   truncated.Contains("across", StringComparison.Ordinal),
                $"TruncateWonderTextAtWordBoundary must break cleanly on word boundaries. Got: '{truncated}'");

            // (b) WonderInfluenceThreshold, RequiresCoastalWater/TerrainRequirementSummary, EWC ProductionGainPerTurn + CanCancelNow + ProductionTimeState,
            //     and NotEnoughWonderCulturalStock reconciliation (must NEVER emit "Current stock covers this threshold" alongside NotEnoughWonderCulturalStock).
            var v = Batch2BaseView(0);
            v.Meta.BridgeVersion = "0.6.17";
            v.Economy.InfluenceStock = 500f;
            v.Economy.InfluenceStockExact = 500m;
            v.WondersAndProjects.ClaimInfluenceExact = 400m;
            v.WondersAndProjects.WonderClaimInfluenceThreshold = 400f;
            v.WondersAndProjects.ClaimAnyWonderFailures = "NotEnoughWonderCulturalStock";
            v.WondersAndProjects.ClaimableWondersTotalCount = 0;

            var unclaimedCoastal = new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era2_Colossus",
                LocalizedName = "Colossus of Rhodes",
                EraIndex = 2,
                Status = "Unclaimed",
                ClaimedByEmpireIndex = -1,
                CanClaimNow = false,
                ClaimCheckKnown = true,
                ClaimFailureFlags = "NotEnoughWonderCulturalStock",
                WonderInfluenceThreshold = 400f,
                EngineProductionCost = 1200f,
                EngineProductionCostExact = 1200m,
                IsEngineProductionCostExact = true,
                ProductionCostSource = "EngineDefCost",
                FameOnFirstCompletion = 150f,
                FameSource = "FirstOwnerAddFame",
                PlacementRulesKnown = true,
                RequiresCoastalWater = true,
                TerrainRequirementSummary = "Authorized terrain: CoastalWater|Lake",
                PlacementRequirements = "<c=FFFFFF><b>Coastal Water</b></c> adjacent to Harbor",
                SpecialEffectsText = "<c=FFFFFF><b>Holy Site</b></c> +10 Faith",
                EffectLines = new List<string> { "<c=FFFFFF><b>Holy Site</b></c> grants +20 Stability and +15 Faith" }
            };
            v.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto> { unclaimedCoastal };

            var ownEwc = new EmpireWideConstructionDto
            {
                DefinitionName = "Extension_NationalProject_SpaceRace_Level1",
                LocalizedName = "Test Launch",
                ParticipationDefinitionName = "Participation_SpaceRace_Level1",
                EmpireIndex = 0,
                TileIndex = 120,
                Cost = 1000f,
                CostExact = 1000m,
                Invested = 250f,
                InvestedExact = 250m,
                ProgressPercent = 25,
                ProductionGainPerTurn = 84.5f,
                RawProductionTimer = 9,
                RemainingTurns = 9,
                ProductionTimeState = "Finite",
                IsFrozen = false,
                CanCancelNow = true,
                Status = "InConstruction",
                IsAllocated = true,
                PoolAllocationIndex = 2,
                ParticipantsObserved = true,
                ParticipatingSettlementGuids = new List<ulong> { v.Settlements[0].SettlementGuid },
                FailureFlags = "None"
            };
            var foreignEwc = new EmpireWideConstructionDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_TajMahal",
                LocalizedName = "Taj Mahal",
                EmpireIndex = 1,
                TileIndex = 220,
                IsAllocated = true,
                VisibleSiteOnly = true,
                Status = null,
                PoolAllocationIndex = -1
            };
            v.WondersAndProjects.EmpireWideConstructions = new List<EmpireWideConstructionDto> { ownEwc, foreignEwc };

            string panel = EnginePanelInspector.InspectPanel(v, "wonders", null);
            Assert(!panel.Contains("Current stock covers this threshold", StringComparison.Ordinal) &&
                   panel.Contains("NotEnoughWonderCulturalStock", StringComparison.Ordinal) &&
                   panel.Contains("ClaimThreshold=`400` Inf", StringComparison.Ordinal) &&
                   panel.Contains("CoastalWater", StringComparison.Ordinal) &&
                   panel.Contains("Holy Site", StringComparison.Ordinal) &&
                   !panel.Contains("<c=FFFFFF>", StringComparison.Ordinal) &&
                   !panel.Contains("<b>", StringComparison.Ordinal) &&
                   panel.Contains("Gain=`+84.5/t`", StringComparison.Ordinal) &&
                   !panel.Contains("CanCancel=", StringComparison.Ordinal),
                $"Wonders panel must strip markup, reconcile NotEnoughWonderCulturalStock, and render native threshold, terrain and gain without a debug cancellation action. Got:\n{panel}");

            // (c) AllArtificialWondersAlreadyClaimed with 0 claimable wonders compacts foreign claimed/built wonders while keeping own active wonder full!
            var compactView = Batch2BaseView(0);
            compactView.Meta.BridgeVersion = "0.6.17";
            compactView.WondersAndProjects.ClaimAnyWonderFailures = "AllArtificialWondersAlreadyClaimed";
            compactView.WondersAndProjects.ClaimableWondersTotalCount = 0;
            compactView.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto>
            {
                new()
                {
                    DefinitionName = "Extension_ArtificialWonder_Era1_Pyramids",
                    LocalizedName = "Pyramids of Giza",
                    EraIndex = 1,
                    Status = "Built",
                    IsBuilt = true,
                    ClaimedByEmpireIndex = 1,
                    ClaimerEmpireIndex = 1,
                    CurrentEmpireIndex = 1,
                    IsClaimedByViewer = false,
                    FameOnFirstCompletion = 100f,
                    FameSource = "FirstOwnerAddFame",
                    SpecialEffectsText = "ForeignVerboseSpecialEffectShouldBeOmitted",
                    EffectLines = new List<string> { "ForeignVerboseDescriptionShouldBeCompactedOutOfRow" }
                },
                new()
                {
                    DefinitionName = "Extension_ArtificialWonder_Era4_BigBen",
                    LocalizedName = "Big Ben",
                    EraIndex = 4,
                    Status = "InConstruction",
                    IsInConstruction = true,
                    ClaimedByEmpireIndex = 0,
                    ClaimerEmpireIndex = 0,
                    CurrentEmpireIndex = 0,
                    IsClaimedByViewer = true,
                    FameOnFirstCompletion = 200f,
                    FameSource = "FirstOwnerAddFame",
                    EngineProductionCost = 2400f,
                    EngineProductionCostExact = 2400m,
                    IsEngineProductionCostExact = true,
                    ProductionCostSource = "L1Ewc",
                    ProgressPercent = 60,
                    RemainingTurns = 4,
                    PlacementSettlementGuid = compactView.Settlements[0].SettlementGuid,
                    PlacementSettlementName = compactView.Settlements[0].Name,
                    EffectLines = new List<string> { "OwnActiveWonderDetailMustRemainVisible" }
                }
            };
            string compactPanel = EnginePanelInspector.InspectPanel(compactView, "wonders", null);
            Assert(compactPanel.Contains("Pyramids of Giza", StringComparison.Ordinal) &&
                   compactPanel.Contains("Claimed by Empire #1 (`Built`)", StringComparison.Ordinal) &&
                   !compactPanel.Contains("ForeignVerboseSpecialEffectShouldBeOmitted", StringComparison.Ordinal) &&
                   !compactPanel.Contains("ForeignVerboseDescriptionShouldBeCompactedOutOfRow", StringComparison.Ordinal) &&
                   compactPanel.Contains("Big Ben", StringComparison.Ordinal) &&
                   compactPanel.Contains("Progress=`60%`", StringComparison.Ordinal) &&
                   compactPanel.Contains("OwnActiveWonderDetailMustRemainVisible", StringComparison.Ordinal),
                $"AllArtificialWondersAlreadyClaimed must compact foreign wonders while keeping own active wonder details intact. Got:\n{compactPanel}");
        });

        Run("Round04B-2: SettlementPanels renders active Expansionist steal alert (never static TurnsToBeStolen), BuyoutLedger & CityBuildMenuFormatters render exact buyout/queue presentation fields, and EconomyAndTradePanels renders AllOutWarStabilityPenaltyExact + Pollution Disabled banner", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.BridgeVersion = "0.6.17";
            v.Meta.EmpireIndex = 0;
            var city = v.Settlements[0];
            city.Status = "City";
            city.IsAbleToProduce = true;
            city.TurnsToBeStolen = 5; // Static Settlement.TurnToSteal duration (never triggers active alert alone)
            city.IsActivelyBeingStolen = true;
            city.ActiveStealRemainingTurns = 3;

            var queued = new QueuedConstructionDto
            {
                QueueIndex = 0,
                DefinitionName = "Infrastructure_Granary",
                LocalizedName = "Granary",
                ProductionCost = 100f,
                ProductionCostExact = 100m,
                InvestedProduction = 40f,
                InvestedProductionExact = 40m,
                BuyoutMoneyCost = 240f,
                BuyoutMoneyExact = 240m,
                Presentation = new QueuePresentationDto
                {
                    Started = true,
                    Frozen = false,
                    ConstructionFrame = 12,
                    RemainingProductionTurns = 3,
                    ProductionGain = 20f,
                    ProductionGainExact = 20m,
                    ProductionInvestedExact = 40.5m,
                    ProductionCostExact = 100.25m,
                    MoneyAllowed = true,
                    MoneyAffordable = true
                }
            };
            city.ConstructionQueue = new List<QueuedConstructionDto> { queued };

            var buildItem = new AvailableConstructionDto
            {
                DefinitionName = "Infrastructure_Watermill",
                LocalizedName = "Watermill",
                Category = "SettlementImprovement",
                IsAvailable = true,
                FailureFlags = "None",
                ProductionCost = 180f,
                ProductionCostExact = 180m,
                MoneyCompletionExact = 65.5m,
                BuyoutWithMoneyCost = 520f,
                BuyoutMoneyExact = 520m,
                BuyoutInfluenceExact = 115.25m,
                BuyoutPopulationExact = 2m,
                CanBeBoughtOutWithMoney = true,
                CanBeBoughtOutWithInfluence = true,
                CanBeBoughtOutWithPopulation = true,
                CanAffordPopulationBuyout = false
            };
            city.AvailableConstructions = new List<AvailableConstructionDto> { buildItem };

            string cityPanel = EnginePanelInspector.InspectPanel(v, "cities", city.SettlementGuid.ToString());
            string summaryPanel = EnginePanelInspector.InspectPanel(v, "cities", "summary");
            string buyoutPanel = EnginePanelInspector.InspectPanel(v, "cities", $"{city.SettlementGuid}:buyout");
            string catalog = EnginePanelInspector.FormatCitySelectableBuildMenu(city, v);
            string compactCatalog = EnginePanelInspector.FormatCitySelectableBuildMenu(city, v, compactMode: true);

            Assert(cityPanel.Contains("**[BEING STOLEN by Expansionist: 3 turns left]**", StringComparison.Ordinal) &&
                   summaryPanel.Contains("**[BEING STOLEN by Expansionist: 3 turns left]**", StringComparison.Ordinal),
                $"Active Expansionist annexation must render red alert in both full and summary city panels.\nFull:\n{cityPanel}\nSummary:\n{summaryPanel}");

            Assert(buyoutPanel.Contains("UI progress 40.5/100.25 Ind", StringComparison.Ordinal) &&
                   cityPanel.Contains("UI progress 40.5/100.25 Ind", StringComparison.Ordinal),
                $"BuyoutLedger.NativeProgress must render QueuePresentation ProductionInvestedExact/ProductionCostExact.\nBuyout:\n{buyoutPanel}");

            Assert(catalog.Contains("MoneyCompletion=`65.5`", StringComparison.Ordinal) &&
                   catalog.Contains("InfBuyout=`115.25`", StringComparison.Ordinal) &&
                   catalog.Contains("PopBuyout=`2` (unaffordable)", StringComparison.Ordinal) &&
                   compactCatalog.Contains("MoneyCompletion=`65.5`", StringComparison.Ordinal) &&
                   compactCatalog.Contains("PopBuyout=`2` (unaffordable)", StringComparison.Ordinal),
                $"CityBuildMenuFormatters must surface MoneyCompletionExact, BuyoutInfluenceExact, and CanAffordPopulationBuyout.\nCatalog:\n{catalog}");

            // Static TurnsToBeStolen=5 without active annexation must NOT emit stolen alert; prohibited population buyout must NOT show PopBuyout.
            city.IsActivelyBeingStolen = false;
            city.ActiveStealRemainingTurns = null;
            city.TurnsToBeStolen = 5;
            buildItem.CanBeBoughtOutWithPopulation = false;
            string calmPanel = EnginePanelInspector.InspectPanel(v, "cities", city.SettlementGuid.ToString());
            string extrasNoPop = BuyoutLedger.FormatAvailableBuyoutExtras(buildItem);
            Assert(!calmPanel.Contains("BEING STOLEN", StringComparison.Ordinal) &&
                   !extrasNoPop.Contains("PopBuyout", StringComparison.Ordinal),
                "Static peacetime TurnsToBeStolen=5 with IsActivelyBeingStolen=false must not show alert and prohibited Pop buyout must stay hidden.");

            // Economy panel: AllOutWarStabilityPenaltyExact (non-zero vs 0/null) + (Pollution Disabled in this match).
            v.Economy.AllOutWarStabilityPenaltyExact = -18.5m;
            v.Economy.AllOutWarStabilityPenalty = -18.5f;
            v.Economy.PollutionEnabled = true;
            v.Economy.EmpirePollutionStock = 0f;
            v.Economy.EmpirePollutionNet = 0f;
            v.Economy.GlobalPollutionStock = 0f;
            v.Economy.GlobalPollutionNet = 0f;
            v.Economy.GlobalEndGamePollutionThreshold = 3200f;
            v.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0,
                ClimateAndTimeline = new ClimateAndTimelineDto { IsPollutionDisabled = true }
            };

            string econPanel = EnginePanelInspector.InspectPanel(v, "economy", null);
            Assert(econPanel.Contains("AllOutWarStabilityPenalty=`-18.5`", StringComparison.Ordinal) &&
                   econPanel.Contains("Global=`0/3200` (Pollution Disabled in this match)", StringComparison.Ordinal),
                $"Economy panel must surface AllOutWarStabilityPenaltyExact and clarify Pollution Disabled right beside Global=<stock>/<threshold>. Got:\n{econPanel}");

            // When AllOutWarStabilityPenaltyExact == 0 and pollution enabled, neither tag appears.
            v.Economy.AllOutWarStabilityPenaltyExact = 0m;
            v.Economy.AllOutWarStabilityPenalty = 0f;
            v.LateSocietyEconomy.ClimateAndTimeline.IsPollutionDisabled = false;
            string cleanEcon = EnginePanelInspector.InspectPanel(v, "economy", null);
            Assert(!cleanEcon.Contains("AllOutWarStabilityPenalty=", StringComparison.Ordinal) &&
                   !cleanEcon.Contains("(Pollution Disabled in this match)", StringComparison.Ordinal),
                $"Zero war penalty and active pollution must not emit extra tags. Got:\n{cleanEcon}");
        });

        Run("Round04B-3: DepositDevelopmentOptionDto full closure renders all 12 fields cleanly in SettlementPanels & EconomyAndTradePanels with zero available=?/buyout=?/instant Money=? noise", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.BridgeVersion = "0.6.17";
            var city = v.Settlements[0];
            city.Status = "City";
            v.Meta.WorldWidth=100; v.Meta.WorldHeight=10; v.Map.HexTilesIncluded=false;
            city.AvailableConstructions = new() { new() { DefinitionName="Extension_Base_Strategic03", IsAvailable=true, IsPositionable=true } };
            city.DepositDevelopmentOptions = new List<DepositDevelopmentOptionDto>
            {
                new()
                {
                    DepositIndex = 11, TileIndex = 412, Column = 12, Row = 4, TerritoryIndex = 2,
                    ResourceName = "Resource03", NormalizedResourceId = "Strategic03", LocalizedResourceName = "Saltpeter",
                    IsStrategic = true,
                    ExtractorDefinitionName = "Extension_Base_Strategic03", ExtractorLocalizedName = "Saltpeter Extractor",
                    ExtractionUnlocked = true, IsInSettlementCatalog = true, CatalogMatchCount = 1, SimulationCatalogMatchCount = 1,
                    IsAvailable = true, IsPlacementValid = true, AlreadyExtracted = false,
                    FailureFlags = "None", FullFailureFlags = "None",
                    MoneyInstantCost = 20f, MoneyTotalCost = 140f, MoneyTotalExact = 140m,
                    InfluenceTotalCost = 90f, InfluenceTotalExact = 90m,
                    PopulationCost = 1f,
                    CanBuyWithMoney = true, CanBuyWithInfluence = true, CanBuyWithPopulation = false,
                    CanAffordMoney = true, CanAffordMoneyInstant = true, CanAffordInfluence = false, CanAffordPopulation = false,
                    CanDevelopNow = true,
                    RecommendedAction = "StaleActionMustNotRenderWhenReady"
                },
                new()
                {
                    DepositIndex = 12, TileIndex = 415, Column = 15, Row = 4, TerritoryIndex = 2,
                    ResourceName = "Resource14", NormalizedResourceId = "Luxury14", LocalizedResourceName = "Incense",
                    IsStrategic = false,
                    ExtractorDefinitionName = "Extension_Base_Luxury", ExtractorLocalizedName = "Artisans Quarter",
                    ExtractionUnlocked = false, IsInSettlementCatalog = false, CatalogMatchCount = 0, SimulationCatalogMatchCount = 0,
                    AlreadyExtracted = false,
                    FailureFlags = "MissingTechnology", FullFailureFlags = "MissingTechnology",
                    CanBuyWithMoney = false, CanBuyWithInfluence = false, CanBuyWithPopulation = false,
                    CanDevelopNow = false, BlockReason = "TechLocked",
                    RecommendedAction = "StaleActionMustNotRenderWhenBlocked"
                },
                new()
                {
                    DepositIndex = 13, TileIndex = 418, Column = 18, Row = 4, TerritoryIndex = 2,
                    ResourceName = "Resource01", NormalizedResourceId = "Strategic01", LocalizedResourceName = "Copper",
                    IsStrategic = true,
                    ExtractorDefinitionName = "Extension_Base_Strategic01", ExtractorLocalizedName = "Copper Mine",
                    AlreadyExtracted = true, CanDevelopNow = false, BlockReason = "AlreadyExtracted"
                }
            };

            string cityPanel = EnginePanelInspector.InspectPanel(v, "cities", city.SettlementGuid.ToString());
            string econPanel = EnginePanelInspector.InspectPanel(v, "economy", null);

            foreach (string rendered in new[] { cityPanel, econPanel })
            {
                Assert(rendered.Contains("Saltpeter [Strategic03, Resource03, Strategic]", StringComparison.Ordinal) &&
                       rendered.Contains("Saltpeter Extractor (`Extension_Base_Strategic03`)", StringComparison.Ordinal) &&
                       !rendered.Contains("CanDevelopNow", StringComparison.Ordinal) &&
                       rendered.Contains("Money(allowed=yes, total=140, afford=yes, instant=20, affordInstant=yes)", StringComparison.Ordinal) &&
                       rendered.Contains("Influence(allowed=yes, total=90, afford=no)", StringComparison.Ordinal) &&
                       rendered.Contains("Population(allowed=no, cost=1, afford=no)", StringComparison.Ordinal) &&
                       rendered.Contains("Action: `city_queue(", StringComparison.Ordinal) &&
                       rendered.Contains("Incense [Luxury14, Resource14, Luxury]", StringComparison.Ordinal) &&
                       rendered.Contains("Artisans Quarter (`Extension_Base_Luxury`)", StringComparison.Ordinal) &&
                       !rendered.Contains("StaleActionMustNotRenderWhenReady", StringComparison.Ordinal) &&
                       rendered.Contains("BlockReason=`ExtractionLocked`", StringComparison.Ordinal) &&
                       rendered.Contains("FailureFlags=`MissingTechnology`", StringComparison.Ordinal) &&
                       !rendered.Contains("StaleActionMustNotRenderWhenBlocked", StringComparison.Ordinal) &&
                       !rendered.Contains("available=?", StringComparison.Ordinal) &&
                       !rendered.Contains("buyout=?", StringComparison.Ordinal) &&
                       !rendered.Contains("instant Money=?", StringComparison.Ordinal),
                    $"Deposit rendering must display all 12 fields cleanly with zero ?= noise.\nRendered:\n{rendered}");
            }
            Assert(cityPanel.Contains("Copper [Strategic01, Resource01, Strategic]", StringComparison.Ordinal) &&
                   cityPanel.Contains("ALREADY EXTRACTED", StringComparison.Ordinal) &&
                   econPanel.Contains("`1` already extracted", StringComparison.Ordinal),
                "Already-extracted deposit must render concisely in cities panel and as count in economy panel.");
        });

        Run("Round04B-4: Bridge source contracts verify IL-verified bindings, zero LocalEmpire / EffectMapper in Extractors, and <= 980 line cap on all Round 4B files", () =>
        {
            string wondersSrc = StripCSharpComments(V065Code("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.WondersProjects.cs"));
            string buyoutSrc = StripCSharpComments(V065Code("src/HumankindLLMBridge/Extractors/SettlementBuyoutFacts.cs"));
            string mapSrc = StripCSharpComments(V065Code("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs"));
            string depositSrc = StripCSharpComments(V065Code("src/HumankindLLMBridge/Extractors/DepositFacts.cs"));

            string pool = StripCSharpComments(V065Code("src/HumankindLLMBridge/SandboxWondersL1Access.cs"));
            string stages = StripCSharpComments(V065Code("src/HumankindLLMBridge/Extractors/NationalProjectFacts.cs"));
            Assert(wondersSrc.Contains("EnrichOwnEmpireWideConstructions") && wondersSrc.Contains("ReadNationalProjects") &&
                   wondersSrc.Contains("PopulateWonderPlacementStructures") && pool.Contains("TerrainTypes = Names") &&
                   pool.Contains("GetProductionGainPerTurnFor") && pool.Contains("OwnsLiveSettlement") &&
                   wondersSrc.Contains("ProductionGainPerTurnExact") && !wondersSrc.Contains("CanCancelNow") &&
                   !wondersSrc.Contains("ProductionTimeState =") && !wondersSrc.Contains("EmpireWideConstructionPoolAllocationIndex") &&
                   !wondersSrc.Contains("NextProjectDefinitionName") && stages.Contains("d.NextProject.ElementName") &&
                   stages.Contains("stage.NextProjectDefinitionName"), "Do not infer a successor from a family iteration or expose global slots.");
            Assert(!buyoutSrc.Contains("OrderCancelEmpireWideConstruction") && !buyoutSrc.Contains("ComputeProductionIncome") &&
                   buyoutSrc.Contains("GetSettlementPublicOrderGain") && !buyoutSrc.Contains("PublicOrderPositiveTrend") &&
                   !buyoutSrc.Contains("PublicOrderNegativeTrend") && !buyoutSrc.Contains("RequiresCoastalWater") &&
                   !buyoutSrc.Contains("TerrainRequirementSummary") && !buyoutSrc.Contains("ConstructiblesByLevel") &&
                   mapSrc.Contains("ReadNativePublicOrderGain") && !mapSrc.Contains("ApplyAvailableConstructionBuyoutFlags"),
                   "No debug cancel, duplicate buyout model, trend extrapolation or synthetic terrain summary.");

            Assert(depositSrc.Contains("ReadDepositPurchases", StringComparison.Ordinal) &&
                   !depositSrc.Contains("CanDevelopNow", StringComparison.Ordinal) &&
                   !depositSrc.Contains("BlockReason", StringComparison.Ordinal) &&
                   !depositSrc.Contains("RecommendedAction", StringComparison.Ordinal) &&
                   !depositSrc.Contains("develop_deposit(", StringComparison.Ordinal),
                "DepositFacts must return native readings only.");

            foreach (var (name, code) in new[]
                     {
                         ("SocietyWondersEventsExtractor.WondersProjects.cs", wondersSrc),
                         ("SettlementBuyoutFacts.cs", buyoutSrc),
                         ("MapAndSettlementExtractor.cs", mapSrc),
                         ("DepositFacts.cs", depositSrc)
                     })
            {
                Assert(!code.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                       !code.Contains("EffectMapper", StringComparison.Ordinal),
                    $"{name} must contain ZERO LocalEmpire or EffectMapper references.");
            }

            string[] ownedFiles =
            {
                "src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.WondersProjects.cs",
                "src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs",
                "src/HumankindLLMBridge/Extractors/SettlementBuyoutFacts.cs",
                "src/HumankindLLMBridge/Extractors/DepositFacts.cs",
                "src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.cs",
                "src/HumankindArena.CliHost/Panels/BuyoutLedger.cs",
                "src/HumankindArena.CliHost/Panels/SettlementDynamics.cs",
                "src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs",
                "src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs",
                "src/HumankindArena.CliHost/Panels/SettlementPanels.cs",
                "src/HumankindArena.Orchestrator/Tests/DeepRound04BWondersCityDepositsTests.cs"
            };
            foreach (string rel in ownedFiles)
            {
                Assert(V065FileExists(rel), $"Missing Round 4B file: {rel}");
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= 980, $"{rel} has {lines} lines (cap 980).");
            }
        });
    }
}
