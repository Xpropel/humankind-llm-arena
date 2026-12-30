using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound12CBuyoutCandidatesAndWorkforceYieldTests
{
    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR12C-1: Empty-queue 818:buyout lists selectable constructible Money/Influence/Pop direct buyout prices, respects Labor Charter PopBuyout=DISABLED, preserves 0 vs null, and keeps every priced group", () =>
        {
            var view = MakeBaseView(empireIndex: 1, turn: 356);
            view.Economy.MoneyStock = 28220f;
            view.Economy.MoneyStockExact = 28220m;
            view.Economy.InfluenceStock = 1200f;
            view.Economy.InfluenceStockExact = 1200m;
            view.Meta.BlockedEmpireActions = new List<BlockedEmpireActionDto>
            {
                new() { ActionTypeName = "BuyoutWithPopulation", FailureFlags = "ActionProhibited" }
            };
            view.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new()
                {
                    DefinitionName = "Technology_Era5_01",
                    LocalizedName = "Encyclopedia",
                    EraIndex = 5,
                    State = "Completed",
                    PublicEffects = new List<NarrativeEffectDto>
                    {
                        new()
                        {
                            Kind = "SimulationEventEffect_ProhibitAction",
                            DefinitionNames = new List<string> { "BuyoutWithPopulation" }
                        }
                    }
                }
            };

            var city = new SettlementCompleteState
            {
                SettlementGuid = 818,
                Name = "Assur",
                Status = "City",
                Population = 72,
                ConstructionQueue = new List<QueuedConstructionDto>(),
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "Extension_Base_Industry",
                        LocalizedName = "Makers Quarter",
                        Category = "Extension",
                        IsAvailable = true,
                        IsPositionable = true,
                        ProductionCost = 1240f,
                        ProductionCostExact = 1240m,
                        BuyoutInputs = new CatalogBuyoutInputs
                        {
                            SettlementStatus = "City", Captured = false,
                            DefinitionAllowsBuyout = true, DefinitionAllowsPopulation = true,
                            MoneyOnly = false, InfluenceOnly = false,
                            BuyoutWithMoney = true, BuyoutWithInfluence = true, BuyoutWithPopulation = false,
                            BuyConstructionWithInfluence = true
                        },
                        UiBuyoutPrices = new CatalogBuyoutPrices
                        {
                            MoneyCost = 0m,
                            InfluenceInstantCost = 0m,
                            PopulationInstantCost = 0m,
                            TotalBuyoutWithMoneyCost = 3890m,
                            TotalBuyoutWithInfluenceCost = 1420m,
                            TotalBuyoutWithPopulationCost = 4m
                        },
                        CanAffordMoneyBuyout = true,
                        CanAffordInfluenceBuyout = false
                    },
                    new()
                    {
                        DefinitionName = "Infrastructure_Industry_Family02_03",
                        LocalizedName = "Coal Plant",
                        Category = "SettlementImprovement",
                        IsAvailable = true,
                        IsPositionable = false,
                        ProductionCost = 2400f,
                        ProductionCostExact = 2400m,
                        BuyoutInputs = new CatalogBuyoutInputs
                        {
                            SettlementStatus = "City", Captured = false,
                            DefinitionAllowsBuyout = true, DefinitionAllowsPopulation = true,
                            MoneyOnly = false, InfluenceOnly = false,
                            BuyoutWithMoney = true, BuyoutWithInfluence = false, BuyoutWithPopulation = false,
                            BuyConstructionWithInfluence = false
                        },
                        UiBuyoutPrices = new CatalogBuyoutPrices
                        {
                            MoneyCost = 0m,
                            TotalBuyoutWithMoneyCost = 7120m
                        },
                        CanAffordMoneyBuyout = true
                    },
                    new()
                    {
                        DefinitionName = "Unit_Era6_Tank",
                        LocalizedName = "Tank",
                        Category = "Unit",
                        IsAvailable = true,
                        IsPositionable = false,
                        ProductionCost = 1800f,
                        ProductionCostExact = 1800m,
                        PopulationInstantCost = 2f,
                        PopulationInstantExact = 2m,
                        CanBeBoughtOutWithMoney = true,
                        CanBeBoughtOutWithPopulation = true, // Legacy flag; must still be suppressed by ActionProhibited!
                        BuyoutMoneyExact = 5400m,
                        BuyoutWithMoneyCost = 5400f,
                        BuyoutPopulationExact = 3m,
                        UiBuyoutPrices = new CatalogBuyoutPrices
                        {
                            MoneyCost = 0m,
                            PopulationInstantCost = 2m,
                            TotalBuyoutWithMoneyCost = 5400m,
                            TotalBuyoutWithPopulationCost = 5m
                        },
                        CanAffordMoneyBuyout = true,
                        CanAffordPopulationBuyout = true
                    },
                    new()
                    {
                        DefinitionName = "Infrastructure_Locked_Example",
                        LocalizedName = "Locked Mill",
                        Category = "SettlementImprovement",
                        IsAvailable = false,
                        IsPositionable = false,
                        ProductionCostExact = 500m,
                        CanBeBoughtOutWithMoney = true,
                        BuyoutMoneyExact = 1500m,
                        BuyoutWithMoneyCost = 1500f
                    },
                    new()
                    {
                        DefinitionName = "Extension_Forbidden_Buyout",
                        LocalizedName = "Unbuyable District",
                        Category = "Extension",
                        IsAvailable = true,
                        IsPositionable = true,
                        ProductionCostExact = 900m,
                        FullFailureFlags = "CanNeverBeBoughtOut",
                        CanBeBoughtOutWithMoney = true,
                        BuyoutMoneyExact = 2700m,
                        BuyoutWithMoneyCost = 2700f
                    }
                }
            };
            view.Settlements = new List<SettlementCompleteState> { city };

            string panel = EnginePanelInspector.InspectPanel(view, "cities", "818:buyout");
            Assert(panel.Contains("- Empty queue.", StringComparison.Ordinal) &&
                   panel.Contains("Selectable Direct-Buyout Prices", StringComparison.Ordinal) &&
                   panel.Contains("*Districts*", StringComparison.Ordinal) &&
                   panel.Contains("*Infrastructures*", StringComparison.Ordinal) &&
                   panel.Contains("*Units/Projects*", StringComparison.Ordinal) &&
                   panel.Contains("(`Extension_Base_Industry`) | Ind=1240 | Money=3890 [Affordable] | Influence=1420 [Short 220] | PopBuyout=DISABLED | [map x,y required]", StringComparison.Ordinal) &&
                   panel.Contains("(`Infrastructure_Industry_Family02_03`) | Ind=2400 | Money=7120 [Affordable] | PopBuyout=DISABLED | [city-wide]", StringComparison.Ordinal) &&
                   panel.Contains("(`Unit_Era6_Tank`) | Ind=1800 | StartPop=2 | Money=5400 [Affordable] | PopBuyout=DISABLED | [city-wide]", StringComparison.Ordinal) &&
                   !panel.Contains("Pop=5", StringComparison.Ordinal) &&
                   !panel.Contains("Pop=4", StringComparison.Ordinal) &&
                   !panel.Contains("Infrastructure_Locked_Example", StringComparison.Ordinal) &&
                   !panel.Contains("Extension_Forbidden_Buyout", StringComparison.Ordinal),
                $"Empty-queue 818:buyout must render grouped selectable direct buyout quotes and enforce PopBuyout=DISABLED:\n{panel}");

            // When BuyoutWithPopulation is NOT prohibited, live Population buyout price & native 0 Money price render cleanly,
            // while null UI total stays excluded (never converted to 0).
            view.Meta.BlockedEmpireActions.Clear();
            city.AvailableConstructions[0].BuyoutInputs!.BuyoutWithPopulation = true;
            city.AvailableConstructions[0].CanAffordPopulationBuyout = true;
            city.AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Infrastructure_Free_Buyout",
                LocalizedName = "Free Grant",
                Category = "SettlementImprovement",
                IsAvailable = true,
                IsPositionable = false,
                ProductionCostExact = 100m,
                CanBeBoughtOutWithMoney = true,
                UiBuyoutPrices = new CatalogBuyoutPrices { TotalBuyoutWithMoneyCost = 0m },
                CanAffordMoneyBuyout = true
            });
            city.AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Infrastructure_Unknown_UiTotal",
                LocalizedName = "Unknown Price Infra",
                Category = "SettlementImprovement",
                IsAvailable = true,
                IsPositionable = false,
                ProductionCostExact = 200m,
                CanBeBoughtOutWithMoney = true,
                UiBuyoutPrices = new CatalogBuyoutPrices { TotalBuyoutWithMoneyCost = null }
            });

            string panelPopAllowed = EnginePanelInspector.InspectPanel(view, "cities", "818:buyout");
            Assert(panelPopAllowed.Contains("(`Extension_Base_Industry`) | Ind=1240 | Money=3890 [Affordable] | Influence=1420 [Short 220] | Pop=4 [Affordable] | [map x,y required]", StringComparison.Ordinal) &&
                   panelPopAllowed.Contains("(`Unit_Era6_Tank`) | Ind=1800 | StartPop=2 | Money=5400 [Affordable] | Pop=5 [Affordable] | [city-wide]", StringComparison.Ordinal) &&
                   panelPopAllowed.Contains("Free Grant (`Infrastructure_Free_Buyout`) | Ind=100 | Money=0 [Affordable] | [city-wide]", StringComparison.Ordinal) &&
                   !panelPopAllowed.Contains("PopBuyout=DISABLED", StringComparison.Ordinal) &&
                   !panelPopAllowed.Contains("Infrastructure_Unknown_UiTotal", StringComparison.Ordinal),
                $"Permitted Pop buyout & native 0 Money quote must render cleanly without converting null UI total to 0:\n{panelPopAllowed}");

            // All three groups must survive the final text paginator, including the six formerly dropped entries.
            city.AvailableConstructions.Clear();
            for (int i = 1; i <= 6; i++)
            {
                city.AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = $"Extension_Test_D{i}",
                    LocalizedName = $"District {i}",
                    Category = "Extension",
                    IsAvailable = true,
                    IsPositionable = true,
                    ProductionCostExact = 100m * i,
                    CanBeBoughtOutWithMoney = true,
                    BuyoutMoneyExact = 300m * i,
                    BuyoutWithMoneyCost = 300f * i,
                    CanAffordMoneyBuyout = true
                });
                city.AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = $"Infrastructure_Test_I{i}",
                    LocalizedName = $"Infra {i}",
                    Category = "SettlementImprovement",
                    IsAvailable = true,
                    IsPositionable = false,
                    ProductionCostExact = 100m * i,
                    CanBeBoughtOutWithMoney = true,
                    BuyoutMoneyExact = 250m * i,
                    BuyoutWithMoneyCost = 250f * i,
                    CanAffordMoneyBuyout = true
                });
                city.AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = $"Unit_Test_U{i}",
                    LocalizedName = $"Unit {i}",
                    Category = "Unit",
                    IsAvailable = true,
                    IsPositionable = false,
                    ProductionCostExact = 100m * i,
                    CanBeBoughtOutWithMoney = true,
                    BuyoutMoneyExact = 200m * i,
                    BuyoutWithMoneyCost = 200f * i,
                    CanAffordMoneyBuyout = true
                });
            }
            string catalog = EnginePanelInspector.InspectPanel(view, "cities", "818:buyout");
            int itemRows = catalog.Split('\n').Count(l => l.TrimEnd('\r').StartsWith("    - ", StringComparison.Ordinal));
            Assert(catalog.Contains("18 priced available", StringComparison.Ordinal) && itemRows==18 &&
                new[]{"*Districts*", "*Infrastructures*", "*Units/Projects*"}.All(x=>catalog.Contains(x)) &&
                city.AvailableConstructions.All(c=>catalog.Split(c.DefinitionName).Length==2),
                $"Missing or duplicated quote among 18 entries. Count={itemRows}.");
        });

        runTest("DeepR12C-2: Queued <cityId>:buyout localizes queue label while preserving DefinitionName ID and appends selectable direct buyout candidates when present", () =>
        {
            var view = MakeBaseView(empireIndex: 1, turn: 356);
            view.Economy.MoneyStock = 28220f;
            view.Economy.MoneyStockExact = 28220m;
            var city = new SettlementCompleteState
            {
                SettlementGuid = 818,
                Name = "Assur",
                Status = "City",
                Population = 72,
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new()
                    {
                        QueueIndex = 0,
                        DefinitionName = "Infrastructure_Synthetic_Lab",
                        LocalizedName = "Synthetic Lab",
                        TargetTileIndex = -1,
                        BuyoutMoneyExact = 5200m,
                        BuyoutMoneyCost = 5200f,
                        Presentation = new QueuePresentationDto
                        {
                            Started = true,
                            MoneyAllowed = true,
                            MoneyAffordable = true,
                            PopulationAllowed = false,
                            PopulationAffordable = false
                        }
                    }
                },
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "Infrastructure_Watermill",
                        LocalizedName = "Watermill",
                        Category = "SettlementImprovement",
                        IsAvailable = true,
                        IsPositionable = false,
                        ProductionCostExact = 180m,
                        CanBeBoughtOutWithMoney = true,
                        BuyoutMoneyExact = 520m,
                        BuyoutWithMoneyCost = 520f,
                        CanAffordMoneyBuyout = true
                    }
                }
            };
            view.Settlements = new List<SettlementCompleteState> { city };

            string panel = EnginePanelInspector.InspectPanel(view, "cities", "818:buyout");
            Assert(panel.Contains("- index=0 Synthetic Lab (`Infrastructure_Synthetic_Lab`) | Money 5200 (balance after 23020)", StringComparison.Ordinal) &&
                   panel.Contains("Selectable Direct-Buyout Prices", StringComparison.Ordinal) &&
                   panel.Contains("(`Infrastructure_Watermill`) | Ind=180 | Money=520 [Affordable] | [city-wide]", StringComparison.Ordinal),
                $"Queued buyout must localize label while keeping def ID and showing selectable direct buyouts:\n{panel}");

            // Unlocalized synthetic definition still preserves exact def ID without fabricating an English name.
            city.ConstructionQueue[0].DefinitionName = "Extension_Unlocalized_Test99";
            city.ConstructionQueue[0].LocalizedName = null;
            city.AvailableConstructions.Clear();
            string panelUnlocalized = EnginePanelInspector.InspectPanel(view, "cities", "818:buyout");
            Assert(panelUnlocalized.Contains("- index=0 `Extension_Unlocalized_Test99` | Money 5200 (balance after 23020)", StringComparison.Ordinal) &&
                   !panelUnlocalized.Contains("No priced selectable constructibles", StringComparison.Ordinal),
                $"Unlocalized queued def must keep def ID cleanly and omit redundant empty-candidate line on active queue:\n{panelUnlocalized}");
        });

        runTest("DeepR12C-3: Empty-queue buyout with empty or unpriced/unpermitted AvailableConstructions states honestly with zero fabricated costs", () =>
        {
            var view = MakeBaseView(empireIndex: 1, turn: 356);
            view.Economy.MoneyStock = 28220f;
            view.Economy.MoneyStockExact = 28220m;
            var city = new SettlementCompleteState
            {
                SettlementGuid = 818,
                Name = "Assur",
                Status = "City",
                Population = 72,
                ConstructionQueue = new List<QueuedConstructionDto>(),
                AvailableConstructions = new List<AvailableConstructionDto>()
            };
            view.Settlements = new List<SettlementCompleteState> { city };

            string emptyCatalog = EnginePanelInspector.InspectPanel(view, "cities", "818:buyout");
            Assert(emptyCatalog.Contains("- Empty queue.", StringComparison.Ordinal) &&
                   emptyCatalog.Contains("No priced selectable constructibles in snapshot.", StringComparison.Ordinal) &&
                   !emptyCatalog.Contains("Money=", StringComparison.Ordinal) &&
                   !emptyCatalog.Contains("Influence=", StringComparison.Ordinal),
                $"Empty queue + empty AvailableConstructions must state honestly with zero fabricated prices:\n{emptyCatalog}");

            // Populate only non-actionable / unpermitted / unpriced entries: still zero fabricated quotes.
            city.AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Extension_NoPermissionPriceOnly",
                    LocalizedName = "No Perm District",
                    IsAvailable = true,
                    IsPositionable = true,
                    ProductionCostExact = 938m,
                    BuyoutWithMoneyCost = 3283f,
                    CanBeBoughtOutWithMoney = null
                },
                new()
                {
                    DefinitionName = "Extension_LockedButPriced",
                    LocalizedName = "Locked District",
                    IsAvailable = false,
                    IsPositionable = true,
                    ProductionCostExact = 500m,
                    BuyoutWithMoneyCost = 1500f,
                    CanBeBoughtOutWithMoney = true
                },
                new()
                {
                    DefinitionName = "Extension_CanNeverBuy",
                    LocalizedName = "Never Buy",
                    IsAvailable = true,
                    IsPositionable = true,
                    FullFailureFlags = "CanNeverBeBoughtOut",
                    CanBeBoughtOutWithMoney = true,
                    BuyoutWithMoneyCost = 1000f
                },
                new()
                {
                    DefinitionName = "Infrastructure_NullPrice",
                    LocalizedName = "Null Price",
                    IsAvailable = true,
                    IsPositionable = false,
                    CanBeBoughtOutWithMoney = true,
                    UiBuyoutPrices = new CatalogBuyoutPrices { TotalBuyoutWithMoneyCost = null }
                }
            };

            string unpricedOnly = EnginePanelInspector.InspectPanel(view, "cities", "818:buyout");
            Assert(unpricedOnly.Contains("- Empty queue.", StringComparison.Ordinal) &&
                   unpricedOnly.Contains("No priced selectable constructibles in snapshot.", StringComparison.Ordinal) &&
                   !unpricedOnly.Contains("3283", StringComparison.Ordinal) &&
                   !unpricedOnly.Contains("1500", StringComparison.Ordinal) &&
                   !unpricedOnly.Contains("1000", StringComparison.Ordinal),
                $"Unpermitted, locked, prohibited, or null-priced entries must never fabricate buyout rows:\n{unpricedOnly}");
        });

        runTest("DeepR12C-4: SettlementInputs <cityId>:workforce formats explicit yield units, (FULL)/(Open=N) markers, and base-before-% summary while preserving ? on null GainPerPopulation", () =>
        {
            var view = MakeBaseView(empireIndex: 1, turn: 356);
            var city = new SettlementCompleteState
            {
                SettlementGuid = 818,
                Name = "Assur",
                Status = "City",
                Population = 95,
                PopulationLimit = 135,
                GrowthNet = 18f,
                PopulationAssignmentPolicyName = "Balanced",
                WorkplacePriorityOrder = new List<string> { "Food", "Industry", "Money", "Science" },
                Workplaces = new List<WorkplaceSlotDto>
                {
                    new() { WorkplaceType = "Food", AssignedPopulation = 17, MaxSlots = 17, GainPerPopulation = 10 },
                    new() { WorkplaceType = "Industry", AssignedPopulation = 50, MaxSlots = 55, GainPerPopulation = 8 },
                    new() { WorkplaceType = "Money", AssignedPopulation = 24, MaxSlots = 36, GainPerPopulation = 7 },
                    new() { WorkplaceType = "Science", AssignedPopulation = 4, MaxSlots = 27, GainPerPopulation = 6 }
                }
            };
            view.Settlements = new List<SettlementCompleteState> { city };

            string panel = EnginePanelInspector.InspectPanel(view, "cities", "818:workforce");
            Assert(panel.Contains("Food 17/17 | Open=0 | Per worker=10 | Base=170 (+10 Food/t each, +170 Food/t base) (FULL)", StringComparison.Ordinal) &&
                   panel.Contains("Industry 50/55 | Open=5 | Per worker=8 | Base=400 (+8 Industry/t each, +400 Industry/t base) (Open=5)", StringComparison.Ordinal) &&
                   panel.Contains("Money 24/36 | Open=12 | Per worker=7 | Base=168 (+7 Money/t each, +168 Money/t base) (Open=12)", StringComparison.Ordinal) &&
                   panel.Contains("Science 4/27 | Open=23 | Per worker=6 | Base=24 (+6 Science/t each, +24 Science/t base) (Open=23)", StringComparison.Ordinal) &&
                   panel.Contains("- Slot yields (base before city % modifiers): Food +10/t (FULL), Industry +8/t (Open=5), Money +7/t (Open=12), Science +6/t (Open=23)", StringComparison.Ordinal),
                $"Workforce must render explicit yield units, (FULL)/(Open=N) tags, and base-before-% slot summary:\n{panel}");

            // Null GainPerPopulation must preserve ? (never fabricate 0), and 0/0 MaxSlots==0 must omit (FULL).
            city.Workplaces[2].AssignedPopulation = 0;
            city.Workplaces[2].MaxSlots = 0;
            city.Workplaces[3].GainPerPopulation = null;
            string withNullGain = EnginePanelInspector.InspectPanel(view, "cities", "818:workforce");
            Assert(withNullGain.Contains("Science 4/27 | Open=23 | Per worker=? | Base=? (Open=23)", StringComparison.Ordinal) &&
                   !withNullGain.Contains("0 Science/t", StringComparison.Ordinal) &&
                   withNullGain.Contains("Science ?/t (Open=23)", StringComparison.Ordinal) &&
                   withNullGain.Contains("Money 0/0 | Open=0 | Per worker=7 | Base=0 (+7 Money/t each, 0 Money/t base)", StringComparison.Ordinal) &&
                   !withNullGain.Contains("Money 0/0 | Open=0 | Per worker=7 | Base=0 (+7 Money/t each, 0 Money/t base) (FULL)", StringComparison.Ordinal),
                $"Null GainPerPopulation must preserve ? and 0/0 slots must not be marked (FULL):\n{withNullGain}");

            // Explicit native 0 GainPerPopulation stays distinct from null (?).
            city.Workplaces[3].GainPerPopulation = 0f;
            string withZeroGain = EnginePanelInspector.InspectPanel(view, "cities", "818:workforce");
            Assert(withZeroGain.Contains("Science 4/27 | Open=23 | Per worker=0 | Base=0 (0 Science/t each, 0 Science/t base) (Open=23)", StringComparison.Ordinal) &&
                   withZeroGain.Contains("Science 0/t (Open=23)", StringComparison.Ordinal),
                $"Explicit native 0 GainPerPopulation must render 0 cleanly and stay distinct from null:\n{withZeroGain}");

            // When no open category has known GainPerPopulation, marginal reallocation summary stays omitted.
            city.Workplaces[1].AssignedPopulation = 55; // Industry now FULL
            city.Workplaces[3].GainPerPopulation = null; // Science is the only open category and its gain is unknown
            string unknownOpenGain = EnginePanelInspector.InspectPanel(view, "cities", "818:workforce");
            Assert(!unknownOpenGain.Contains("Slot yields (base before city % modifiers):", StringComparison.Ordinal),
                $"Summary must not emit when no open slot has known live GainPerPopulation:\n{unknownOpenGain}");
        });

        runTest("DeepR12C-5: Existing SettlementInputsTests and DeepR8C-5 starvation workforce contracts remain 100% compatible", () =>
        {
            var view = MakeBaseView(empireIndex: 0, turn: 115);
            var city = new SettlementCompleteState
            {
                SettlementGuid = 101,
                Name = "Harappa",
                Status = "City",
                Population = 42,
                Workplaces = new List<WorkplaceSlotDto>
                {
                    new() { WorkplaceType = "Food", MaxSlots = 15, AssignedPopulation = 15, GainPerPopulation = 8 },
                    new() { WorkplaceType = "Industry", MaxSlots = 12, AssignedPopulation = 12, GainPerPopulation = 6 },
                    new() { WorkplaceType = "Money", MaxSlots = 6, AssignedPopulation = 6, GainPerPopulation = 6 },
                    new() { WorkplaceType = "Science", MaxSlots = 5, AssignedPopulation = 5, GainPerPopulation = 6 }
                }
            };
            view.Settlements = new List<SettlementCompleteState> { city };

            string fullText = EnginePanelInspector.InspectPanel(view, "cities", "101:workforce");
            Assert(fullText.Contains("Assigned=38 | Idle=4 | Vacancies=0 | Idle fitting open slots=0", StringComparison.Ordinal) &&
                   fullText.Contains("Food 15/15 | Open=0 | Per worker=8 | Base=120", StringComparison.Ordinal) &&
                   fullText.Contains("(FULL)", StringComparison.Ordinal) &&
                   !fullText.Contains("Slot yields (base before city % modifiers):", StringComparison.Ordinal) &&
                   !fullText.Contains("Trade roads=", StringComparison.Ordinal) &&
                   !fullText.Contains("Build Catalog", StringComparison.Ordinal),
                $"SettlementInputsTests compatibility broken when all slots are FULL:\n{fullText}");

            city.Workplaces[0].MaxSlots = 17;
            string openedText = EnginePanelInspector.InspectPanel(view, "cities", "101:workforce");
            Assert(openedText.Contains("Idle fitting open slots=2", StringComparison.Ordinal) &&
                   openedText.Contains("Food 15/17 | Open=2 | Per worker=8 | Base=120 (+8 Food/t each, +120 Food/t base) (Open=2)", StringComparison.Ordinal) &&
                   openedText.Contains("- Slot yields (base before city % modifiers): Food +8/t (Open=2), Industry +6/t (FULL), Money +6/t (FULL), Science +6/t (FULL)", StringComparison.Ordinal),
                $"Opening Food slots must keep Idle fitting open slots=2 and emit live base slot summary:\n{openedText}");

            // DeepR8C-5 starvation compatibility: Food FULL under FoodPriority still emits Starvation Crisis (Food Slots FULL).
            city.Workplaces[0].MaxSlots = 15;
            city.Workplaces[3].MaxSlots = 28;
            city.GrowthNet = -240.087f;
            city.PopulationAssignmentPolicyName = "FoodPriority";
            city.WorkplacePriorityOrder = new List<string> { "Food", "Industry", "Money", "Science" };
            string starvingText = EnginePanelInspector.InspectPanel(view, "cities", "101:workforce");
            Assert(starvingText.Contains("Starvation Crisis (Food Slots FULL)", StringComparison.Ordinal) &&
                   starvingText.Contains("Slot yields (base before city % modifiers):", StringComparison.Ordinal),
                $"Starvation Crisis (Food Slots FULL) note must remain intact alongside slot yield summary:\n{starvingText}");
        });

        runTest("DeepR12C-6: Round 12C source hygiene, strict line caps (<= 980), zero LocalEmpire/EffectMapper, and zero hardcoded Labor Charter strings", () =>
        {
            string root = FindRepoRoot();
            string ReadCode(string relPath) => StripCSharpComments(File.ReadAllText(Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar))));

            string buyoutCode = ReadCode("src/HumankindArena.CliHost/Panels/BuyoutLedger.cs");
            Assert(buyoutCode.Contains("OfficialEnglishLocalization.FormatDefinitionLabel(q.LocalizedName, q.DefinitionName)", StringComparison.Ordinal) &&
                   buyoutCode.Contains("No priced selectable constructibles in snapshot", StringComparison.Ordinal) &&
                   !buyoutCode.Contains("Labor Charter", StringComparison.Ordinal) &&
                   !buyoutCode.Contains("LocalEmpire", StringComparison.Ordinal) &&
                   !buyoutCode.Contains("EffectMapper", StringComparison.Ordinal),
                "BuyoutLedger.cs must localize queued labels, stay zero-hardcoded, and contain zero LocalEmpire/EffectMapper.");

            string[] owned =
            {
                "src/HumankindArena.CliHost/Panels/BuyoutLedger.cs",
                "src/HumankindArena.CliHost/Panels/CatalogQuote.cs",
                "src/HumankindArena.CliHost/Panels/SettlementInputs.cs",
                "src/HumankindArena.Orchestrator/Tests/DeepRound12CBuyoutCandidatesAndWorkforceYieldTests.cs"
            };
            foreach (string relPath in owned)
            {
                string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Round 12C owned file: {relPath}");
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount > 0 && lineCount <= 980, $"{relPath} has {lineCount} lines (cap 980).");
                if (!relPath.EndsWith("Tests.cs", StringComparison.Ordinal))
                {
                    string code = ReadCode(relPath);
                    Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal) &&
                           !code.Contains("EffectMapper", StringComparison.Ordinal),
                        $"{relPath} executable code must contain ZERO LocalEmpire or EffectMapper references.");
                }
            }
        });
    }

    private static EmpireCompleteHumanView MakeBaseView(int empireIndex = 1, int turn = 356) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            Turn = turn,
            GameId = "t356-r12c",
            LoadId = "load-r12c",
            BridgeVersion = "0.6.17",
            WorldWidth = 76,
            WorldHeight = 43,
            WorldWrap = true,
            EmpireIndex = empireIndex,
            NumberOfMajorEmpires = 4,
            EmpireName = "Assyrians",
            IsAlive = true
        },
        Map = new() { HexTilesIncluded = true },
        EraAndCulture = new EraAndCultureState
        {
            CurrentEraIndex = 6,
            CurrentFactionName = "Civilization_Era6_Americans",
            CurrentFactionLocalizedName = "Americans"
        },
        Economy = new EconomyAndResourcesState
        {
            MoneyStock = 28220f,
            MoneyStockExact = 28220m,
            MoneyNet = 1200f,
            MoneyNetExact = 1200m,
            InfluenceStock = 1200f,
            InfluenceStockExact = 1200m,
            InfluenceNet = 150f,
            ResearchNet = 2400f,
            CityCap = 10,
            CityCountingTowardCap = 3
        }
    };

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                Directory.Exists(Path.Combine(dir.FullName, "manuals")))
            {
                return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Run unit-test from a build inside its source checkout.");
    }

    private static string StripCSharpComments(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0;
        while (i < source.Length)
        {
            char c = source[i];
            if (c == '@' && i + 1 < source.Length && source[i + 1] == '"')
            {
                sb.Append(c).Append('"');
                i += 2;
                while (i < source.Length)
                {
                    sb.Append(source[i]);
                    if (source[i] == '"')
                    {
                        if (i + 1 < source.Length && source[i + 1] == '"')
                        {
                            sb.Append('"');
                            i += 2;
                            continue;
                        }
                        i++;
                        break;
                    }
                    i++;
                }
                continue;
            }
            if (c == '"' || c == '\'')
            {
                char quote = c;
                sb.Append(c);
                i++;
                while (i < source.Length)
                {
                    sb.Append(source[i]);
                    if (source[i] == '\\' && i + 1 < source.Length)
                    {
                        sb.Append(source[i + 1]);
                        i += 2;
                        continue;
                    }
                    if (source[i] == quote)
                    {
                        i++;
                        break;
                    }
                    i++;
                }
                continue;
            }
            if (c == '/' && i + 1 < source.Length && source[i + 1] == '/')
            {
                i += 2;
                while (i < source.Length && source[i] != '\n') i++;
                continue;
            }
            if (c == '/' && i + 1 < source.Length && source[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                i = Math.Min(source.Length, i + 2);
                continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }
}
