using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunDeepRound02CEconomyCitiesPolishTests(Action<string, Action> Run)
    {
        Run("DeepRound02C-1: Empty city queues render QueueHeadInvested=none (queue empty) while non-empty missing readings stay Unknown", () =>
        {
            var view = Batch2BaseView(0);
            var city = view.Settlements.Single();
            city.CurrentProductionStock = 343.92f;
            city.CurrentProductionInvested = null;
            city.ConstructionQueue = new List<QueuedConstructionDto>();

            string emptyStocks = ConstructionQueueTiming.ProductionStocks(city);
            Assert(emptyStocks == "Reserve=`343.92`, QueueHeadInvested=`none (queue empty)`",
                $"Idle city with empty queue must render none (queue empty). Got: `{emptyStocks}`");

            city.ConstructionQueue = null!;
            string nullQueueStocks = ConstructionQueueTiming.ProductionStocks(city);
            Assert(nullQueueStocks == "Reserve=`343.92`, QueueHeadInvested=`none (queue empty)`",
                $"Settlement with null queue must render none (queue empty). Got: `{nullQueueStocks}`");

            city.ConstructionQueue = new List<QueuedConstructionDto>();
            string citiesPanel = EnginePanelInspector.InspectPanel(view, "cities", null);
            string indexPanel = EnginePanelInspector.SettlementIndex(view);
            Assert(citiesPanel.Contains("QueueHeadInvested=`none (queue empty)`", StringComparison.Ordinal) &&
                   indexPanel.Contains("QueueHeadInvested=`none (queue empty)`", StringComparison.Ordinal) &&
                   !citiesPanel.Contains("QueueHeadInvested=`Unknown`", StringComparison.Ordinal),
                $"Idle city panels must render QueueHeadInvested=`none (queue empty)`.\nCities:\n{citiesPanel}\nIndex:\n{indexPanel}");

            // Non-empty queue with genuinely unobserved invested amount must remain fail-closed Unknown
            city.ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Unit_Era1_Warrior", ProductionCost = 90f }
            };
            city.CurrentProductionInvested = null;
            Assert(ConstructionQueueTiming.ProductionStocks(city) == "Reserve=`343.92`, QueueHeadInvested=`Unknown`",
                "Non-empty queue with missing QueueHeadInvested must remain fail-closed Unknown.");

            // Explicit zero on a non-empty queue stays 0 (distinct from Unknown / empty)
            city.CurrentProductionInvested = 0m;
            Assert(ConstructionQueueTiming.ProductionStocks(city) == "Reserve=`343.92`, QueueHeadInvested=`0`",
                "Explicit 0 QueueHeadInvested must stay 0.");
        });

        Run("DeepRound02C-2: Economy breakdowns collapse >=3 zero rows, preserve small/non-zero/unknown rows, clarify [Percent] UnitemizedDifference, and contain no stale version strings", () =>
        {
            var view = BuildBaseEra1View();
            view.Economy.MoneyNet = 650f;
            view.Economy.UnitCollectionUpkeep = 10f;
            view.Economy.TradeUpkeep = 40f;

            // (a) Small breakdown with 2 zero rows stays uncollapsed
            view.Economy.MoneyBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = 500f, GainExact = 500m },
                new() { Label = "MinorRelation_Base", Gain = 0f, GainExact = 0m },
                new() { Label = "Silver Tongues", Gain = 0f, GainExact = 0m }
            };
            string smallEcon = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(!smallEcon.Contains("Zero-value modifiers", StringComparison.Ordinal) &&
                   smallEcon.Contains("MinorRelation_Base: `0`", StringComparison.Ordinal) &&
                   smallEcon.Contains("Silver Tongues: `0`", StringComparison.Ordinal) &&
                   smallEcon.Contains("UnitemizedDifference=`+200.0/t` (net minus settlement modifiers plus recorded upkeeps)", StringComparison.Ordinal),
                $"Small breakdown (2 zero rows, no [Percent]) must remain uncollapsed and standard.\n{smallEcon}");

            // (b) >=3 zero rows collapse into a single summary line while keeping non-zero, unknown, and [Percent] clarification
            view.Economy.MoneyBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = 500f, GainExact = 500m },
                new() { Label = "EmpireMoneyBonus", Operation = "Percent", Gain = 0.25f, GainExact = 0.25m },
                new() { Label = "UnobservedEntry", Operation = "Add", Gain = null, GainExact = null }
            };
            for (int i = 0; i < 18; i++)
                view.Economy.MoneyBreakdown.Add(new PropertyBreakdownLineDto { Label = "Silver Tongues", Operation = "Add", Gain = 0f, GainExact = 0m });
            for (int i = 0; i < 4; i++)
                view.Economy.MoneyBreakdown.Add(new PropertyBreakdownLineDto { Label = "MinorRelation_Base", Gain = 0f, GainExact = 0m });

            // All-zero breakdown with >=3 zero rows
            view.Economy.InfluenceBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Silver Tongues", Gain = 0f, GainExact = 0m },
                new() { Label = "Silver Tongues", Gain = 0f, GainExact = 0m },
                new() { Label = "Silver Tongues", Gain = 0f, GainExact = 0m }
            };

            string largeEcon = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(largeEcon.Contains("Settlement [Add]: `+500`", StringComparison.Ordinal) &&
                   largeEcon.Contains("EmpireMoneyBonus [Percent]: `+0.25`", StringComparison.Ordinal) &&
                   largeEcon.Contains("UnobservedEntry [Add]: `unknown`", StringComparison.Ordinal) &&
                   largeEcon.Contains("Zero-value modifiers (22): Silver Tongues [Add] (x18), MinorRelation_Base (x4)", StringComparison.Ordinal) &&
                   largeEcon.Contains("- **Influence Breakdown (Engine Native Modifiers)**: Zero-value modifiers (3): Silver Tongues (x3)", StringComparison.Ordinal) &&
                   largeEcon.Contains("UnitemizedDifference=`+200.0/t` (net minus settlement modifiers plus recorded upkeeps; includes un-itemized [Percent] / empire-level scaling)", StringComparison.Ordinal),
                $"Collapsed zero-value rows or [Percent] UnitemizedDifference clarification mismatch:\n{largeEcon}");

            // (c) Zero stale hardcoded version strings on Era 0 economy fallback & Outpost Camp panel + product source
            var era0 = BuildBaseEra1View();
            era0.EraAndCulture.CurrentEraIndex = 0;
            era0.Military.OwnArmies.Clear();
            string era0Econ = EnginePanelInspector.InspectPanel(era0, "economy", null);
            Assert(era0Econ.Contains("Era 0 Neolithic Food Note", StringComparison.Ordinal) &&
                   era0Econ.Contains("Army.GrowthStock", StringComparison.Ordinal) &&
                   !era0Econ.Contains("v0.6.8", StringComparison.OrdinalIgnoreCase) &&
                   !era0Econ.Contains("v0.6.9", StringComparison.OrdinalIgnoreCase),
                $"Era 0 economy note must not contain stale v0.6.8/v0.6.9 strings:\n{era0Econ}");

            var campView = BuildBaseEra1View();
            campView.Meta.BridgeVersion = "0.5.7";
            campView.EraAndCulture.AffinityOrientation = "Aesthete";
            campView.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 4122UL, Name = "Madirod", Status = "Camp", IsAbleToProduce = false,
                    MainTerritoryIndex = 20, AttachedTerritoryIndices = new List<int> { 20 }
                }
            };
            string campPanel = EnginePanelInspector.InspectPanel(campView, "cities", null);
            Assert(campPanel.Contains("Outpost Camp", StringComparison.Ordinal) &&
                   !campPanel.Contains("v0.5.7", StringComparison.OrdinalIgnoreCase) &&
                   !campPanel.Contains("v0.5.8", StringComparison.OrdinalIgnoreCase),
                $"Outpost Camp panel must not contain stale v0.5.7/v0.5.8 strings:\n{campPanel}");

            string econCode = V065Code("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs");
            string settCode = V065Code("src/HumankindArena.CliHost/Panels/SettlementPanels.cs");
            Assert(!econCode.Contains("v0.6.8", StringComparison.OrdinalIgnoreCase) &&
                   !econCode.Contains("scheduled for", StringComparison.OrdinalIgnoreCase) &&
                   !settCode.Contains("v0.5.7", StringComparison.OrdinalIgnoreCase),
                "Executable panel source must not retain stale hardcoded v0.6.8 / v0.5.7 version prose.");
        });

        Run("DeepRound02C-3: Leverage/grievance failure flags never truncate mid-word and negative AffordableCount is annotated cleanly", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 0;
            view.Meta.Turn = 356;
            view.Meta.NumberOfMajorEmpires = 4;
            view.Meta.KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = 0, IsSelf = true },
                new() { EmpireIndex = 1, IsSelf = false }
            };
            view.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new() { Name = "Luxury01", LocalizedName = "Dye", MapResourceName = "Resource_Luxury01", IsStrategic = false, HasAppeared = true, IsDiscovered = true },
                new() { Name = "Strategic01", LocalizedName = "Copper", MapResourceName = "Resource_Strategic01", IsStrategic = true, HasAppeared = true, IsDiscovered = true }
            };
            view.Diplomacy.GrievanceViewerEmpireIndex = 0;
            view.Diplomacy.Grievances = new List<GrievanceDto>
            {
                new()
                {
                    Index = 7, Status = "Active", AggrievedEmpireIndex = 0, OffenderEmpireIndex = 1,
                    TurnCreated = 356, GrievanceType = "Conflict", LinkedDemandIndex = -1
                }
            };
            var rel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherEmpireName = "Egyptians",
                OtherFactionName = "Civilization_Era1_Egypt",
                OtherEraIndex = 5,
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "Peace",
                IsAtWar = false,
                LeverageActions = new List<LeverageActionDto>
                {
                    new()
                    {
                        Name = "LeverageReduceWarScore",
                        IsAvailable = false,
                        FailureFlags = "InitiatorHasNoFunctionalConsulat, NotEnoughLeveragePoints",
                        LeveragePointCostExact = 5m,
                        ValueExact = -10m,
                        DurationTurns = 5
                    }
                },
                GrievanceOpportunities = new List<GrievanceOpportunityDto>
                {
                    new()
                    {
                        GrievanceIndex = 7,
                        Action = "CreateDemand",
                        GrievanceType = "Conflict",
                        IsAvailable = false,
                        FailureFlags = "InitiatorHasNoFunctionalConsulat, NotEnoughLeveragePoints",
                        TurnObserved = 356
                    }
                },
                ExternalTrade = new TradePartnerStateDto
                {
                    RoadStatus = "Active",
                    TradeFailureFlags = "None",
                    IsLuxuryTradeAllowed = true,
                    IsStrategicTradeAllowed = true,
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new()
                        {
                            ResourceName = "Luxury01",
                            LocalizedName = "Dye",
                            ResourceType = "Resource_Luxury01",
                            IsStrategic = false,
                            AvailableCount = 2,
                            PurchasedCount = 7,
                            AffordableCount = -5,
                            SharedCount = 0,
                            MoneyCost = 100f,
                            IncreaseTradeFailures = "NoMoreResourcesToBuy",
                            DecreaseTradeFailures = "None"
                        },
                        new()
                        {
                            ResourceName = "Strategic01",
                            LocalizedName = "Copper",
                            ResourceType = "Resource_Strategic01",
                            IsStrategic = true,
                            AvailableCount = 5,
                            PurchasedCount = 1,
                            AffordableCount = 4,
                            SharedCount = 0,
                            MoneyCost = 80f,
                            IncreaseTradeFailures = "None",
                            DecreaseTradeFailures = "None"
                        }
                    }
                }
            };
            view.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto> { rel };

            string dipPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "1");
            Assert(dipPanel.Contains("BLOCKED(InitiatorHasNoFunctionalConsulat, NotEnoughLeveragePoints)", StringComparison.Ordinal) &&
                   !dipPanel.Contains("NotEn…", StringComparison.Ordinal) &&
                   dipPanel.Contains("CreateDemand g#7(Conflict,BLOCKED(InitiatorHasNoFunctionalConsulat, NotEnoughLeveragePoints)", StringComparison.Ordinal),
                $"Leverage/grievance failure flags must not be truncated mid-word:\n{dipPanel}");

            Assert(dipPanel.Contains("Affordable=`-5` (short-supplied deficit)", StringComparison.Ordinal) &&
                   dipPanel.Contains("Affordable=`4`, PurchaseCost=", StringComparison.Ordinal) &&
                   dipPanel.Contains("negative `Affordable` = short-supplied deficit where `Bought > Avail`", StringComparison.Ordinal) &&
                   dipPanel.Contains("PartnerSupply", StringComparison.Ordinal) &&
                   dipPanel.Contains("max(0, Avail - Bought)", StringComparison.Ordinal),
                $"Diplomacy trade rows and legend must clarify negative AffordableCount cleanly:\n{dipPanel}");

            string tradePanel = EnginePanelInspector.InspectPanel(view, "trade", "1");
            Assert(tradePanel.Contains("Affordable=-5 (short-supplied deficit)", StringComparison.Ordinal) &&
                   tradePanel.Contains("Affordable=4 Price=", StringComparison.Ordinal) &&
                   tradePanel.Contains("negative = short-supplied deficit where Bought exceeds Avail", StringComparison.Ordinal),
                $"Trade panel rows and legend must clarify negative AffordableCount cleanly:\n{tradePanel}");
        });

        Run("DeepRound02C-4: Agents=0/0 clarifies active slots vs AgentHardCap with seat safety and expansion state", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 0;
            view.Meta.EmpireInfo = new EmpireInfoExtraDto
            {
                CurrentAgentCount = 0f,
                CurrentAgentCountExact = 0m,
                OverallAgentCount = 0f,
                OverallAgentCountExact = 0m
            };
            view.Diplomacy.ExpansionActive = false;
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0,
                Turn = view.Meta.Turn,
                OwnAgentCap = new AgentCapSummaryDto { AgentHardCap = 4m, AgentCountingTowardHardCap = 0m }
            };

            string econInactive = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econInactive.Contains("Agents=`0/0` (active slots; AgentHardCap=`4`; espionage/consulate slots inactive)", StringComparison.Ordinal),
                $"Economy panel must clarify Agents=0/0 vs AgentHardCap=4 when expansion is inactive:\n{econInactive}");

            view.Diplomacy.ExpansionActive = true;
            string econActive = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econActive.Contains("Agents=`0/0` (active slots; AgentHardCap=`4`)", StringComparison.Ordinal) &&
                   !econActive.Contains("espionage/consulate slots inactive", StringComparison.Ordinal),
                $"Economy panel must clarify Agents=0/0 vs AgentHardCap=4 when expansion is active:\n{econActive}");

            // Wrong-seat LateWarTelemetry must NOT leak foreign AgentHardCap
            view.LateWarTelemetry.ViewerEmpireIndex = 2;
            view.LateWarTelemetry.OwnAgentCap.AgentHardCap = 999m;
            view.Economy.AgentHardCap = null;
            view.Economy.AgentHardCapExact = null;
            string econWrongSeat = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econWrongSeat.Contains("Agents=`0/0` (active slots)", StringComparison.Ordinal) &&
                   !econWrongSeat.Contains("999", StringComparison.Ordinal),
                $"Wrong-seat LateWarTelemetry must never leak foreign AgentHardCap:\n{econWrongSeat}");

            // Fallback to Economy.AgentHardCapExact when LateWarTelemetry is absent
            view.LateWarTelemetry = null!;
            view.Economy.AgentHardCapExact = 3m;
            string econFallback = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econFallback.Contains("Agents=`0/0` (active slots; AgentHardCap=`3`)", StringComparison.Ordinal),
                $"Economy.AgentHardCapExact fallback must reconcile Agents=0/0:\n{econFallback}");

            // Empire panel passes view for full AgentHardCap parity with economy panel
            string empirePanel = EnginePanelInspector.InspectPanel(view, "empire", null);
            Assert(empirePanel.Contains("Agents=`0/0` (active slots; AgentHardCap=`3`)", StringComparison.Ordinal),
                $"Empire panel must reconcile Agents=0/0 with AgentHardCap=3:\n{empirePanel}");

            // Legacy 2-arg null-view callers still clarify active slots cleanly
            string legacyTwoArg = string.Join("\n", V065FollowupRenderFacts.BuildEmpireInfoExtraLines(view.Meta.EmpireInfo, compact: false));
            Assert(legacyTwoArg.Contains("Agents=`0/0` (active slots)", StringComparison.Ordinal),
                $"Direct 2-arg null-view BuildEmpireInfoExtraLines must still clarify Agents=`0/0` (active slots):\n{legacyTwoArg}");

            // Partial unknown slots stay Agents=`0/?`
            view.Meta.EmpireInfo.OverallAgentCount = null;
            view.Meta.EmpireInfo.OverallAgentCountExact = null;
            string econPartial = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econPartial.Contains("Agents=`0/?`", StringComparison.Ordinal),
                $"Partial reading must remain Agents=`0/?`:\n{econPartial}");
        });

        Run("DeepRound02C-5: Multi-city cities/full deduplicates per-city boilerplate while single-city stays verbatim and cities/summary + full:overview stay compact", () =>
        {
            static int CountOccurrences(string text, string needle)
            {
                int count = 0, idx = 0;
                while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
                {
                    count++;
                    idx += needle.Length;
                }
                return count;
            }

            var view = BuildBaseEra1View();
            view.Economy.CityCap = 6;
            view.Economy.CityCountingTowardCap = 4;
            view.Settlements = new List<SettlementCompleteState>();
            for (int i = 0; i < 4; i++)
            {
                ulong guid = 791UL + (ulong)i;
                var city = new SettlementCompleteState
                {
                    SettlementGuid = guid,
                    Name = $"City{i}",
                    Status = "City",
                    IsCapital = i == 0,
                    IsAbleToProduce = true,
                    Column = 10 + i * 3,
                    Row = 10,
                    MainTerritoryIndex = 3 + i,
                    AttachedTerritoryIndices = new List<int> { 3 + i },
                    Population = i == 1 ? 12f : 6f,
                    PopulationLimit = 10f,
                    GrowthStock = 40f,
                    GrowthLimit = 100f,
                    GrowthNet = 10f,
                    FoodProduced = 30f,
                    PopulationConsumption = 20f,
                    StabilityCurrent = 75f,
                    StabilityTarget = 80f,
                    CurrentPublicOrderState = "Settled",
                    TargetPublicOrderState = "Settled",
                    Fortification = 25f,
                    MilitiaCount = 2,
                    CurrentProductionStock = 150f + i,
                    CurrentProductionInvested = i == 0 ? 30m : null,
                    Yields = new FimsDto { Food = 30f, Industry = 28f + i, Money = 14f, Science = 25f, Faith = 5f, Influence = 12f },
                    StabilityBreakdown = new List<PropertyBreakdownLineDto>
                    {
                        new() { Label = "Base", Gain = 80f, GainExact = 80m }
                    },
                    FoodBreakdown = new List<PropertyBreakdownLineDto>
                    {
                        new() { Label = "GameEffect_Settlement", Gain = 10f, GainExact = 10m }
                    },
                    ProcessionAction = new SettlementActionDto
                    {
                        ActionName = "Procession", IsAvailable = false, FailureFlags = "ActionNotReady", Cost = 50f, CurrencyType = "Money"
                    },
                    ConstructionQueue = i == 0
                        ? new List<QueuedConstructionDto>
                        {
                            new() { QueueIndex = 0, DefinitionName = "Unit_Era1_Warrior", LocalizedName = "Warrior", ProductionCost = 90f, InvestedProduction = 30f, TurnsRemainingEstimate = 3f }
                        }
                        : new List<QueuedConstructionDto>(),
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new() { DefinitionName = "Infrastructure_Food_Family01_02", LocalizedName = "Granary", Category = "Infrastructure", IsAvailable = true, ProductionCost = 210f }
                    }
                };
                view.Settlements.Add(city);
            }

            string fullMulti = EnginePanelInspector.InspectPanel(view, "cities", null);
            Assert(CountOccurrences(fullMulti, "*Narrow Section Filters*") == 1,
                $"Multi-city cities/full must emit *Narrow Section Filters* ONCE (got {CountOccurrences(fullMulti, "*Narrow Section Filters*")}).");
            Assert(CountOccurrences(fullMulti, "`ActionNotReady` = already active/on cooldown") == 1,
                $"Multi-city cities/full must emit city_admin failure legend ONCE (got {CountOccurrences(fullMulti, "`ActionNotReady` = already active/on cooldown")}).");
            Assert(CountOccurrences(fullMulti, "Unavailable City Admin Actions") == 4 &&
                   fullMulti.Contains("City0", StringComparison.Ordinal) &&
                   fullMulti.Contains("City3", StringComparison.Ordinal),
                "Multi-city cities/full must still list all cities and their unavailable actions.");

            // Single-city view stays verbatim (keeps cityId-specific filter + inline legend)
            string singleCity = EnginePanelInspector.InspectPanel(view, "cities", "791");
            Assert(singleCity.Contains("targetId=\"791:catalog\"", StringComparison.Ordinal) &&
                   singleCity.Contains("`ActionNotReady` = already active/on cooldown", StringComparison.Ordinal),
                $"Single-city panel must preserve cityId-specific filter and inline legend:\n{singleCity}");

            // Compact multi-city summary via targetId="summary" and targetId="full:overview"
            string summary = EnginePanelInspector.InspectPanel(view, "cities", "summary");
            string fullOverview = EnginePanelInspector.InspectPanel(view, "cities", "full:overview");
            foreach (string viewText in new[] { summary, fullOverview })
            {
                Assert(viewText.Contains("[Filter=summary]", StringComparison.Ordinal) &&
                       viewText.Contains("City0", StringComparison.Ordinal) &&
                       viewText.Contains("City1", StringComparison.Ordinal) &&
                       viewText.Contains("City2", StringComparison.Ordinal) &&
                       viewText.Contains("City3", StringComparison.Ordinal) &&
                       viewText.Contains("OVERPOP +2", StringComparison.Ordinal) &&
                       viewText.Contains("FoodNet=", StringComparison.Ordinal) &&
                       viewText.Contains("Ind=", StringComparison.Ordinal) &&
                       viewText.Contains("Stability=", StringComparison.Ordinal) &&
                       viewText.Contains("QueueHeadInvested=`none (queue empty)`", StringComparison.Ordinal) &&
                       !viewText.Contains("(Engine Native Modifiers)", StringComparison.Ordinal) &&
                       !viewText.Contains("Stability Breakdown", StringComparison.Ordinal) &&
                       !viewText.Contains("Selectable Build Catalog", StringComparison.Ordinal),
                    $"Compact summary view mismatch:\n{viewText}");
            }
            Assert(!fullOverview.Contains("Settlement HUD Legend", StringComparison.Ordinal) &&
                   fullOverview.Length < fullMulti.Length,
                $"full:overview ({fullOverview.Length} chars) must omit HUD legend and stay smaller than full ({fullMulti.Length} chars).");
        });

        Run("DeepRound02C-6: Every edited Round 2C panel file and test file stays <= 980 lines", () =>
        {
            string[] files =
            {
                "src/HumankindArena.CliHost/Panels/ConstructionQueueTiming.cs",
                "src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs",
                "src/HumankindArena.CliHost/Panels/TradeNetworkPanel.cs",
                "src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs",
                "src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.cs",
                "src/HumankindArena.CliHost/Panels/SettlementPanels.cs",
                "src/HumankindArena.Orchestrator/Tests/DeepRound02CEconomyCitiesPolishTests.cs"
            };
            foreach (string file in files)
            {
                int lines = V065LineCount(file);
                Assert(lines <= 980, $"File {file} exceeded 980-line ceiling ({lines} lines).");
            }
        });
    }
}
