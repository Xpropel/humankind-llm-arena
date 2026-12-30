using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPatrolTests_47_53(Action<string, Action> Run)
    {
        Run("47. Patrol #8 (#357, #359): Dynamic use_affinity Pruning on Cooldown/Ineligible Cities & Settlement Procession Affordability Pre-Flight + Cost Diff", () =>
        {
            var view = BuildBaseEra1View();
            view.EraAndCulture.CurrentEraIndex = 3;
            view.EraAndCulture.AffinityOrientation = "Farmer";
            view.EraAndCulture.AffinityStatus = new Dictionary<string, string>
            {
                ["Orientation"] = "Farmer",
                ["Ability"] = "agrarian_steal_pop (Greener Pastures)",
                ["CooldownTurns"] = "7",
                ["InfluenceCost"] = "200",
                ["FailureFlags"] = "ActionNotReady"
            };
            var (availCd, reasonCd) = ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity", view);
            Assert(!availCd && reasonCd.Contains("AffinityOnCooldown(7t)"),
                $"use_affinity must be dynamically pruned when CooldownTurns=7. Got: avail={availCd}, reason={reasonCd}");

            var (promptCd, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(promptCd.Contains("use_affinity` dynamically hidden (`AffinityOnCooldown(7t)`)"),
                "[L2.3] must annotate why use_affinity is hidden while on cooldown.");

            view.EraAndCulture.AffinityStatus["CooldownTurns"] = "0";
            view.EraAndCulture.AffinityStatus["FailureFlags"] = "None";
            view.EraAndCulture.AffinityStatus["CityEligibility"] = "790:ProhibitedByDiplomaticRelation; 2026:NoPopulationToSteal";
            var (availNoTgt, reasonNoTgt) = ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity", view);
            Assert(!availNoTgt && reasonNoTgt.Contains("NoEligibleAffinityCityTarget"),
                $"use_affinity must be dynamically pruned when 0 cities are Ready. Got: avail={availNoTgt}, reason={reasonNoTgt}");

            view.EraAndCulture.AffinityStatus["CityEligibility"] = "790:ProhibitedByDiplomaticRelation; 2238:Ready";
            var (availOk, _) = ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity", view);
            Assert(availOk, "use_affinity must mount when at least 1 city is Ready and CooldownTurns==0.");

            // #359: Procession pre-flight must catch InsufficientMoney even when stale ProcessionAction.IsAvailable==true!
            view.Economy.MoneyStock = 30.1f;
            view.Settlements[0].SettlementGuid = 1930;
            view.Settlements[0].Name = "Carthage";
            view.Settlements[0].ProcessionAction = new SettlementActionDto
            {
                ActionName = "Procession",
                IsAvailable = true,
                Cost = 60f,
                CurrencyType = "Money",
                FailureFlags = "None"
            };
            string? procErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "p1",
                ActionType = "settlement_procession",
                Parameters = new Dictionary<string, string> { ["settlementGuid"] = "1930" }
            }, view);
            Assert(procErr != null && procErr.Contains("InsufficientMoney") && procErr.Contains("60") && procErr.Contains("30.1"),
                $"settlement_procession with 30.1 < 60 Money must return InsufficientMoney pre-flight. Got: {procErr}");

            // #359: StateDiffVerifier echoes spent Money & Stability for settlement_procession
            var beforeP = BuildBaseEra1View();
            beforeP.Economy.MoneyStock = 170.1f;
            beforeP.Settlements[0].SettlementGuid = 846;
            beforeP.Settlements[0].Name = "Kerma";
            var afterP = BuildBaseEra1View();
            afterP.Economy.MoneyStock = 30.1f;
            afterP.Settlements[0].SettlementGuid = 846;
            afterP.Settlements[0].Name = "Kerma";
            beforeP.Meta.Turn=afterP.Meta.Turn=80;
            afterP.Meta.SandboxFrame=beforeP.Meta.SandboxFrame+1;
            beforeP.Settlements[0].ProcessionAction=new(){StatusDefinitionName="Test_Festival",IsAvailable=true};
            afterP.Settlements[0].ActiveStatuses.Add(new(){DefinitionName="Test_Festival",TurnWhenApplied=80,RemainingTurns=2});
            afterP.Settlements[0].StabilityCurrent = 100f;
            afterP.Settlements[0].StabilityTarget = 100f;
            var verifyMethod = typeof(SimulationOrderToolHandler).GetMethod("VerifySimulationStateDiff", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var procTuple = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                0,
                new GameActionCommandDto { ActionId = "p2", ActionType = "settlement_procession", Parameters = new Dictionary<string, string> { ["settlementGuid"] = "846" } },
                new GameActionResultDto { Succeeded = true },
                beforeP,
                afterP
            })!;
            Assert(procTuple.VerifiedOk && procTuple.Feedback.Contains("Money=`170.1 -> 30.1`"),
                $"settlement_procession diff must echo spent Money. Got: {procTuple.Feedback}");
        });

        Run("48. Patrol #9 (#362, #363, #364, #365): Pre-Claim Wonder Terrain Check, map_route DeepWater/CLOUD Hazard Flags & TechnologyForSale Boost Research Tooltip", () =>
        {
            var view = BuildBaseEra1View();
            view.EraAndCulture.CurrentEraIndex = 2;
            view.Meta.WorldWidth = 76;
            view.Meta.WorldHeight = 43;
            view.Settlements[0].SettlementGuid = 805;
            view.Settlements[0].Name = "Babylon";
            view.Settlements[0].MainTerritoryIndex = 43;
            view.Settlements[0].AttachedTerritoryIndices = new List<int> { 43 };
            view.Settlements[0].TileIndex = 10 * 76 + 60;
            view.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 43, Name = "BabylonTerr", OwnerEmpireIndex = 0, TotalTileCount = 10, ExploredRatio = 1f }
            };
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 10 * 76 + 60, Column = 60, Row = 10, TerritoryIndex = 43, TerrainType = "TerrainType_Grassland", IsWater = false, NodeFlags = "Stoppable" },
                new() { TileIndex = 10 * 76 + 61, Column = 61, Row = 10, TerritoryIndex = 43, TerrainType = "TerrainType_Grassland", IsWater = false, NodeFlags = "Stoppable" },
                new() { TileIndex = 19 * 76 + 74, Column = 74, Row = 19, TerritoryIndex = 12, TerrainType = "TerrainType_Ocean", IsWater = true, MovementType = "DeepWater", NodeFlags = "Stoppable" }
            };
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era2_ColossusOfRhodes",
                LocalizedName = "Colossus of Rhodes",
                Status = "Unclaimed",
                ClaimedByEmpireIndex = -1,
                CanClaimNow = true
            });
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era2_TempleOfArtemis",
                LocalizedName = "Temple of Artemis",
                Status = "Unclaimed",
                ClaimedByEmpireIndex = -1,
                CanClaimNow = true
            });

            // #362: Pre-claim Wonder terrain check detects 0 Coastal Water hexes for Colossus & >=1 walkable land hex for Temple of Artemis
            string colPreview = LiveMapDatabase.ExecuteMapCity(view, "805", "Extension_ArtificialWonder_Era2_ColossusOfRhodes", compact: true);
            Assert(colPreview.Contains("HasMatchingOwnHex=False"),
                $"Colossus pre-claim check in landlocked city must report HasMatchingOwnHex=False. Got:\n{colPreview}");
            string artPreview = LiveMapDatabase.ExecuteMapCity(view, "805", "Extension_ArtificialWonder_Era2_TempleOfArtemis", compact: true);
            Assert(artPreview.Contains("HasMatchingOwnHex=True") && artPreview.Contains("(61,10)"),
                $"Temple of Artemis pre-claim check must find walkable land hex (61,10). Got:\n{artPreview}");

            // #363: map_route with enginePreview must flag DeepWater hazard & Unexplored [CLOUD] steps without leaking unexplored terrain
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 2764,
                OwnerEmpireIndex = 0,
                Column = 60,
                Row = 10,
                TileIndex = 10 * 76 + 60,
                CanMoveOnWater = true,
                CanLostAtSea = true,
                MovementSpeed = 4
            });
            var enginePreview = new RoutePreviewResponseDto
            {
                Succeeded = true,
                ArmyGuid = 2764,
                TotalSteps = 3,
                TurnsRequired = 2,
                StepTileIndices = new List<int> { 10 * 76 + 61, 19 * 76 + 74, 22 * 76 + 5 }
            };
            string routeOut = LiveMapDatabase.FormatRoutePreview(view, view.Military.OwnArmies[^1], 5, 22, enginePreview);
            Assert(routeOut.Contains("DEEP WATER / LOST-AT-SEA HAZARD") &&
                   routeOut.Contains("(74,19)[DeepWater]") &&
                   routeOut.Contains("TRUNCATED AT UNEXPLORED FRONTIER") &&
                   !routeOut.Contains("(5,22)[CLOUD]") &&
                   !routeOut.Contains("UnexploredCloudSteps") && !routeOut.Contains("Engine Turns Required"),
                $"Legacy previews must retain observed DeepWater hazards while withholding the hidden route. Got:\n{routeOut}");

            // #364: TechnologyForSale osmosis warns that discard = Boost Research (+Science), and StateDiffVerifier explains it when tech completes!
            view.CultureAndCivics.ActiveOsmosisEvents.Add(new CulturalOsmosisDto
            {
                PoolAllocationIndex = 1,
                TerritoryIndex = -1,
                InfluencerEmpireIndex = 3,
                OsmosisType = "TechnologyForSale",
                Details = "Item=Technology_Era2_09, AcceptCost=30.3"
            });
            var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(prompt.Contains("Boost Research") && prompt.Contains("instantaneous free `+Science` boost"),
                "[L2.1] TechnologyForSale osmosis must document Boost Research (+Science) behavior of discard.");

            var beforeO = BuildBaseEra1View();
            beforeO.Technology.CompletedCount = 20;
            beforeO.CultureAndCivics.ActiveOsmosisEvents.Add(new CulturalOsmosisDto { PoolAllocationIndex = 1, InfluencerEmpireIndex = 3, OsmosisType = "TechnologyForSale", Details = "Item=Technology_Era2_09" });
            var afterO = BuildBaseEra1View();
            afterO.Technology.CompletedCount = 21;
            var verifyMethod = typeof(SimulationOrderToolHandler).GetMethod("VerifySimulationStateDiff", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var osmTuple = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                0,
                new GameActionCommandDto { ActionId = "o2", ActionType = "resolve_osmosis_event", Parameters = new Dictionary<string, string> { ["decision"] = "discard" } },
                new GameActionResultDto { Succeeded = true },
                beforeO,
                afterO
            })!;
            Assert(osmTuple.VerifiedOk && osmTuple.Feedback.Contains("Boost Research"),
                $"resolve_osmosis_event discard completing a tech must explain Boost Research. Got: {osmTuple.Feedback}");
        });

        Run("49. Patrol #10 (#366, #367, #368): Maxed Era Star 3/3 suppresses bogus NextReward, TradePopup exact upkeep forecast, trade_buy buy/cancel scope key split", () =>
        {
            var view = BuildBaseEra1View();
            view.EraAndCulture.CurrentEraIndex = 2;
            view.EraAndCulture.EraStars = new List<EraStarDto>
            {
                // Simulate legacy Bridge v0.5.3 payload where ExtraThreshold=30 & post-max FameReward=550 leak through at Level 3/3
                new()
                {
                    DefinitionName = "Fame_EraStar_Scientist",
                    LocalizedName = "Scientist Stars",
                    Orientation = "Scientist",
                    UnlockedLevel = 3,
                    MaxLevel = 3,
                    CurrentScore = 26f,
                    NextThreshold = 30f,
                    AllThresholds = new List<float?> { 18f, 22f, 26f },
                    FameReward = 550f,
                    IsLocked = false
                },
                new()
                {
                    DefinitionName = "Fame_EraStar_Builder",
                    LocalizedName = "Builder Stars",
                    Orientation = "Builder",
                    UnlockedLevel = 0,
                    MaxLevel = 3,
                    CurrentScore = 17f,
                    NextThreshold = 18f,
                    AllThresholds = new List<float?> { 18f, 28f, 38f },
                    FameReward = 100f,
                    IsLocked = false
                }
            };

            // #366: Neither [L2.3] nor view_panel(cultures) may show bogus 26/30 or +550 Fame when UnlockedLevel == MaxLevel (3/3)
            var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(prompt.Contains("Scientist: Lvl `3/3` (Score=`26`, MAXED)") &&
                   !prompt.Contains("26/30") &&
                   !prompt.Contains("+550") &&
                   prompt.Contains("Builder: Lvl `0/3` (`17/18`") &&
                   prompt.Contains("NextFame=`+100`"),
                $"[L2.3] must display Scientist 3/3 as MAXED without bogus 26/30 or +550 Fame. Got:\n{prompt}");

            string culturesPanel = EnginePanelInspector.InspectPanel(view, "cultures", null);
            Assert(culturesPanel.Contains("Level `3/3` (MAXED)") &&
                   culturesPanel.Contains("No further tier or Fame reward in current Era") &&
                   !culturesPanel.Contains("26 / 30") &&
                   !culturesPanel.Contains("+550") &&
                   culturesPanel.Contains("Level `0/3` | Score `17 / 18` | Next Reward `+100` Fame"),
                $"view_panel(cultures) must suppress bogus Next Reward on maxed 3/3 star. Got:\n{culturesPanel}");

            // #367: ExternalTrade exact engine IncreaseResourceUpkeep / DecreaseResourceUpkeep forecast mirrors TradePopup.ComputeForecastUpkeep
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherEmpireName = "Khmer",
                OtherFactionName = "Civilization_Era3_KhmerEmpire",
                DiplomaticState = "Alliance",
                ActiveAgreements = "AllResourceTrade",
                ExternalTrade = new TradePartnerStateDto
                {
                    RoadStatus = "Active",
                    TradeFailureFlags = "None",
                    IsLuxuryTradeAllowed = true,
                    IsStrategicTradeAllowed = true,
                    CurrentUpkeep = 0f,
                    UpkeepPreview = 47.2f,
                    IncreaseResourceUpkeep = 18.9f,
                    DecreaseResourceUpkeep = 0f,
                    BuyAllLuxuriesUpkeep = 148.2f,
                    BuyAllStrategicsUpkeep = 58.5f,
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new() { ResourceType = "Resource13", ResourceName = "Luxury13", LocalizedName = "Coffee", AvailableCount = 1, PurchasedCount = 0, AffordableCount = 1, MoneyCost = 22.5f, IncreaseTradeFailures = "None", DecreaseTradeFailures = "InvalidAmountSelected" }
                    }
                }
            });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 0,
                OtherEmpireName = "Carthage",
                OtherFactionName = "Civilization_Era2_Carthage",
                DiplomaticState = "Alliance",
                ActiveAgreements = "AllResourceTrade",
                ExternalTrade = new TradePartnerStateDto
                {
                    RoadStatus = "Active",
                    TradeFailureFlags = "None",
                    IsLuxuryTradeAllowed = true,
                    IsStrategicTradeAllowed = true,
                    CurrentUpkeep = 25.1f,
                    UpkeepPreview = 8.0f,
                    IncreaseResourceUpkeep = 34.4f,
                    DecreaseResourceUpkeep = 17.5f,
                    BuyAllLuxuriesUpkeep = 25.1f,
                    BuyAllStrategicsUpkeep = 44.8f,
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new() { ResourceType = "Resource12", ResourceName = "Luxury12", LocalizedName = "Sage", AvailableCount = 2, PurchasedCount = 1, AffordableCount = 1, MoneyCost = 17.5f, IncreaseTradeFailures = "None", DecreaseTradeFailures = "None" }
                    }
                }
            });

            string dipPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "2") + "\n" +
                              EnginePanelInspector.InspectPanel(view, "diplomacy", "0");
            Assert(dipPanel.Contains("NextNewTypeLinkUpkeep=`-18.9/t` (`+18.9/t` vs current)") &&
                   dipPanel.Contains("ForecastLinkUpkeep=`-18.9/t` (`+18.9/t` vs current)") &&
                   dipPanel.Contains("ExtraCopyUpkeep=`+0.0/t`") &&
                   dipPanel.Contains("CancelAllLinkUpkeep=`-17.5/t` (saves `7.6/t` in link upkeep only"),
                $"view_panel(diplomacy) must forward exact ExternalTradeInfo upkeep forecast fields. Got:\n{dipPanel}");

            // #367: StateDiffVerifier trade_resource reports PartnerLinkUpkeep & MoneyNet delta immediately after buy
            var beforeBuy = BuildBaseEra1View();
            beforeBuy.Economy.MoneyStock = 500f;
            beforeBuy.Economy.MoneyNet = 34.9f;
            beforeBuy.Meta.KnownFameStandings.Add(new() { EmpireIndex = 2 });
            beforeBuy.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 2, ExternalTrade = new TradePartnerStateDto { CurrentUpkeep = 0f } });
            var afterBuy = BuildBaseEra1View();
            beforeBuy.Diplomacy.MajorRelations.Last().ExternalTrade.Offers.Add(new()
                { ResourceType = "Resource13", ResourceName = "Luxury13", PurchasedCount = 0 });
            afterBuy.Economy.MoneyStock = 477.5f;
            afterBuy.Economy.MoneyNet = 16.0f;
            afterBuy.Meta.KnownFameStandings.Add(new() { EmpireIndex = 2 });
            afterBuy.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 2, ExternalTrade = new TradePartnerStateDto
                { CurrentUpkeep = 18.9f, Offers = { new() { ResourceType = "Resource13", ResourceName = "Luxury13", PurchasedCount = 1 } } } });
            var verifyMethod = typeof(SimulationOrderToolHandler).GetMethod("VerifySimulationStateDiff", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var buyTuple = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                1,
                new GameActionCommandDto { ActionId = "tb1", ActionType = "trade_resource", Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "2", ["resourceType"] = "Resource13", ["count"] = "1" } },
                new GameActionResultDto { Succeeded = true },
                beforeBuy,
                afterBuy
            })!;
            Assert(buyTuple.VerifiedOk &&
                   buyTuple.Feedback.Contains("MoneyNet=`+34.9 -> +16.0/t`") &&
                   buyTuple.Feedback.Contains("PartnerLinkUpkeep(E2)=`-0.0 -> -18.9/t`"),
                $"trade_resource diff must report MoneyNet and PartnerLinkUpkeep delta. Got: {buyTuple.Feedback}");

            // #368: trade_buy op='buy' and op='reduce' must produce distinct target scope keys so same-turn cancel is never blocked by OncePerTargetLimit
            Assert(TurnToolCatalog.TryGetSpec("trade_buy", out var tradeBuySpec) && tradeBuySpec != null, "trade_buy spec must exist.");
            string buyKey = ToolSessionContext.BuildTargetScopeKey(tradeBuySpec!, new Dictionary<string, string> { ["empireId"] = "2", ["resource"] = "Resource13" });
            string buyExplicitKey = ToolSessionContext.BuildTargetScopeKey(tradeBuySpec!, new Dictionary<string, string> { ["empireId"] = "2", ["op"] = "buy", ["resource"] = "Resource13" });
            string cancelKey = ToolSessionContext.BuildTargetScopeKey(tradeBuySpec!, new Dictionary<string, string> { ["empireId"] = "2", ["op"] = "reduce", ["count"] = "0", ["resource"] = "Resource13" });
            Assert(buyKey == "" && buyExplicitKey == "trade_buy:buy:2:Resource13" && cancelKey == "trade_buy:reduce:2:Resource13" && buyExplicitKey != cancelKey,
                $"trade_buy buy/cancel scope keys must be distinct (buy='{buyKey}', cancel='{cancelKey}').");
        });

        Run("50. Patrol #13 (#371): map_city exact PlacementPin FIMS + Stability delta (Farmers -10, Commons +15 Synergy) & legacy all-zero breakdown fallback", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.WorldWidth = 76;
            view.Meta.WorldHeight = 43;
            view.Settlements[0].SettlementGuid = 2238;
            view.Settlements[0].Name = "Bibracte";
            view.Settlements[0].MainTerritoryIndex = 34;
            view.Settlements[0].AttachedTerritoryIndices = new List<int> { 34 };
            view.Settlements[0].TileIndex = 15 * 76 + 42;
            view.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 34, Name = "BibracteTerr", OwnerEmpireIndex = 0, TotalTileCount = 20, ExploredRatio = 1f }
            };
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 15 * 76 + 43, Column = 43, Row = 15, TerritoryIndex = 34, TerrainType = "TerrainType_Prairie", VisibilityState = "Visible", BaseFims = new FimsDto { Food = 5, Industry = 1 } },
                new() { TileIndex = 15 * 76 + 44, Column = 44, Row = 15, TerritoryIndex = 34, TerrainType = "TerrainType_Grassland", VisibilityState = "Visible", BaseFims = new FimsDto { Food = 3 } }
            };
            view.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>
            {
                // Bridge v0.5.5 synchronous EvaluateDistrictPlacement: Farmers Quarter (+6 Food, -10 Stability) & legacy all-zero tile fallback
                new()
                {
                    DefinitionName = "Extension_Base_Food",
                    LocalizedName = "Farmers Quarter",
                    IsAvailable = true,
                    ProductionCost = 415f,
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                    {
                        new()
                        {
                            TileIndex = 15 * 76 + 43,
                            Column = 43,
                            Row = 15,
                            TerritoryIndex = 34,
                            HasExactEngineBreakdown = true,
                            RawTileFims = new FimsDto { Food = 5, Industry = 1 },
                            SettlementGain = new FimsDto { Food = 6, Stability = -10 },
                            ExploitationGain = new FimsDto { Food = 5 },
                            SynergyOnDistrictGain = new FimsDto { Food = 1 },
                            SynergyOnNeighbourGain = new FimsDto { Food=0, Industry=0, Money=0, Science=0, Faith=0 }
                        },
                        new()
                        {
                            TileIndex = 15 * 76 + 44,
                            Column = 44,
                            Row = 15,
                            TerritoryIndex = 34,
                            HasExactEngineBreakdown = true, // Simulate legacy v0.5.4 all-zero async breakdown
                            RawTileFims = new FimsDto { Food = 3 },
                            SettlementGain = new FimsDto { Food=0, Industry=0, Money=0, Science=0, Faith=0 },
                            ExploitationGain = new FimsDto { Food=0, Industry=0, Money=0, Science=0, Faith=0 },
                            SynergyOnDistrictGain = new FimsDto { Food=0, Industry=0, Money=0, Science=0, Faith=0 },
                            SynergyOnNeighbourGain = new FimsDto { Food=0, Industry=0, Money=0, Science=0, Faith=0 }
                        }
                    }
                },
                // Bridge v0.5.5 synchronous EvaluateDistrictPlacement: Commons Quarter (+15 Stability from 3 adjacent districts)
                new()
                {
                    DefinitionName = "Extension_Base_PublicOrder",
                    LocalizedName = "Commons Quarter",
                    IsAvailable = true,
                    ProductionCost = 415f,
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                    {
                        new()
                        {
                            TileIndex = 15 * 76 + 43,
                            Column = 43,
                            Row = 15,
                            TerritoryIndex = 34,
                            HasExactEngineBreakdown = true,
                            RawTileFims = new FimsDto { Food = 5, Industry = 1 },
                            SettlementGain = new FimsDto { Stability = 15 },
                            ExploitationGain = new FimsDto { Food=0, Industry=0, Money=0, Science=0, Faith=0 },
                            SynergyOnDistrictGain = new FimsDto { Stability = 15 },
                            SynergyOnNeighbourGain = new FimsDto { Food=0, Industry=0, Money=0, Science=0, Faith=0 }
                        }
                    }
                }
            };

            string foodPreview = LiveMapDatabase.ExecuteMapCity(view, "2238", "Extension_Base_Food", compact: true);
            Assert(foodPreview.Contains("`(43,15)`") &&
                   foodPreview.Contains("EngineNetDelta: [F:+6, Stab:-10] (Exploit:[F:+5], Synergy:[F:+1 + 0])") &&
                   foodPreview.Contains("`(44,15)`") &&
                   foodPreview.Contains("TileRawEndowment: [F:+3]") &&
                   !foodPreview.Contains("EngineNetDelta: [0]"),
                $"map_city must display exact Farmers Quarter Stab:-10 and fall back on legacy all-zero breakdown. Got:\n{foodPreview}");

            string commonsPreview = LiveMapDatabase.ExecuteMapCity(view, "2238", "Extension_Base_PublicOrder", compact: true);
            Assert(commonsPreview.Contains("EngineNetDelta: [Stab:+15] (Exploit:[0], Synergy:[Stab:+15 + 0])"),
                $"map_city must display Commons Quarter Stability synergy in BOTH EngineNetDelta and Synergy. Got:\n{commonsPreview}");
        });

        Run("51. Patrol #14 (#372, #373, #374, #375): Shared Wonder pooled ETA, Osmosis Defiant StabilityBreakdown clamp echo, frontiers Land/DeepWater split & untruncated read_manual(05)", () =>
        {
            // #372: Multi-city shared Wonder ETA must use pooled ActiveAt[0] Industry across contributing cities (Kerma 237.5 + Carthage 143.9 = 381.4 -> ceil(794/381.4)=3t, NOT 4t!)
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 0;
            view.Meta.WorldWidth = 76;
            view.Meta.WorldHeight = 43;
            view.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 846,
                    Name = "Kerma",
                    Status = "City",
                    IsAbleToProduce = true,
                    Yields = new FimsDto { Industry = 237.5f },
                    ConstructionQueue = new List<QueuedConstructionDto>
                    {
                        new() { QueueIndex = 0, DefinitionName = "Extension_ArtificialWonderParticipation_Era3_GreatZimbabwe", LocalizedName = "Great Zimbabwe", ProductionCost = 2147484f, TurnsRemainingEstimate = 4f }
                    }
                },
                new()
                {
                    SettlementGuid = 1930,
                    Name = "Carthage",
                    Status = "City",
                    IsAbleToProduce = true,
                    Yields = new FimsDto { Industry = 143.9f },
                    ConstructionQueue = new List<QueuedConstructionDto>
                    {
                        new() { QueueIndex = 0, DefinitionName = "Extension_ArtificialWonderParticipation_Era3_GreatZimbabwe", LocalizedName = "Great Zimbabwe", ProductionCost = 2147484f, TurnsRemainingEstimate = 6f }
                    }
                }
            };
            view.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                EmpireIndex = 0,
                DefinitionName = "Extension_ArtificialWonder_Era3_GreatZimbabwe",
                ParticipationDefinitionName = "Extension_ArtificialWonderParticipation_Era3_GreatZimbabwe",
                LocalizedName = "Great Zimbabwe",
                Cost = 5600f,
                InvestedResource = 4806f,
                Status = "InConstruction",
                TileIndex = 10 * 76 + 10
            });

            string citiesPanel = EnginePanelInspector.InspectPanel(view, "cities", null);
            Assert(citiesPanel.Contains("`~3`t pooled across 2 cities @ +381.4/t"),
                $"view_panel(cities) must show pooled ETA ~3t @ +381.4/t across 2 cities. Got:\n{citiesPanel}");
            string liveQ = EditableQueueToolHandler.FormatLiveCityQueueTimeline(view.Settlements[0], view);
            Assert(liveQ.Contains("**`3`t** pooled 2c @+381.4/t"),
                $"city_queue timeline must show pooled ETA 3t @+381.4/t. Got:\n{liveQ}");
            string wondersPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(wondersPanel.Contains("Combined=+381.4 Ind/t] (~3t pooled)"),
                $"view_panel(wonders) must include pooled ETA ~3t alongside Combined Ind/t. Got:\n{wondersPanel}");

            // #373: CivicsShakedown discard reports Effect_Status_City_Defiant=-50 and uncapped StabilityBreakdown sum explaining 100% -> 97% clamp
            var beforeOsm = BuildBaseEra1View();
            beforeOsm.CultureAndCivics.ActiveOsmosisEvents.Add(new CulturalOsmosisDto { PoolAllocationIndex = 0, InfluencerEmpireIndex = 3, OsmosisType = "CivicsShakedown", Details = "Civic=Civics_Economy03, Choice=0" });
            beforeOsm.Settlements[0].Name = "Tik'al";
            beforeOsm.Settlements[0].StabilityTarget = 100f;
            beforeOsm.Settlements[0].StabilityBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Settlement", Gain = 147f }
            };
            var afterOsm = BuildBaseEra1View();
            afterOsm.Settlements[0].Name = "Tik'al";
            afterOsm.Settlements[0].StabilityTarget = 97f;
            afterOsm.Settlements[0].ActiveStatuses = new List<ActiveStatusDto> { new() { DefinitionName = "Status_City_Defiant", RemainingTurns = 10 } };
            afterOsm.Settlements[0].StabilityBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Settlement", Gain = 147f },
                new() { Label = "Effect_Status_City_Defiant", Gain = -50f }
            };
            var verifyMethod = typeof(SimulationOrderToolHandler).GetMethod("VerifySimulationStateDiff", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var osmRes = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                0,
                new GameActionCommandDto { ActionId = "o1", ActionType = "resolve_osmosis_event", Parameters = new Dictionary<string, string> { ["decision"] = "discard" } },
                new GameActionResultDto { Succeeded = true },
                beforeOsm,
                afterOsm
            })!;
            Assert(osmRes.VerifiedOk &&
                   osmRes.Feedback.Contains("`Effect_Status_City_Defiant`=-50") &&
                   osmRes.Feedback.Contains("reported Target=`97%`") && !osmRes.Feedback.Contains("uncapped sum=") &&
                   !osmRes.Feedback.Contains("clamps StabilityTarget to [0%, 100%]"),
                $"resolve_osmosis_event discard must report Effect_Status_City_Defiant=-50 and uncapped StabilityBreakdown sum. Got: {osmRes.Feedback}");

            // #374: map_pins(type='frontiers') distinguishes Land vs CoastalWater vs DeepWater Ocean (never calls DeepWater 'Walkable'!)
            var fView = BuildBaseEra1View();
            fView.EraAndCulture.CurrentEraIndex = 2;
            fView.Meta.WorldWidth = 76;
            fView.Meta.WorldHeight = 43;
            fView.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 2764, Column = 60, Row = 10, TileIndex = 10 * 76 + 60, CanMoveOnWater = true, CanLostAtSea = true });
            fView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 19 * 76 + 73, Column = 73, Row = 19, TerritoryIndex = 12, TerrainType = "TerrainType_Ocean", IsWater = true, MovementType = "DeepWater", NodeFlags = "Stoppable" }
            };
            string pinsOut = LiveMapDatabase.ExecuteMapPins(fView, "frontiers", 2764UL);
            Assert(pinsOut.Contains("Land=`0`, CoastalWater=`0`, DeepWaterOcean=`1`") &&
                   pinsOut.Contains("0` walkable Land frontiers remain") &&
                   pinsOut.Contains("DeepWater Ocean — LostAtSea hazard until Era 4 Three-Masted Ship") &&
                   !pinsOut.Contains("Walkable Exploration Frontier Gateways"),
                $"map_pins(frontiers) must distinguish DeepWater Ocean from walkable Land frontiers. Got:\n{pinsOut}");

            // #375: read_manual(topic='05') must NOT truncate Chapter 05 Section 4 (Cultural Wonders & Competitive Deeds)
            var manualRepo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var ch05 = manualRepo.ReadChapter("05");
            Assert(ch05 != null && ch05.MarkdownContent.Contains("Cultural Wonders & Competitive Deeds") && ch05.MarkdownContent.Contains("Competitive Fame Deeds"),
                "Manual chapter 05 must contain full Section 4 Cultural Wonders & Competitive Deeds.");
            var handler = new InspectionAndMetaToolHandler();
            var ctx = new ToolSessionContext(155, 0, new ArenaMatchConfig(), null!, manualRepo, null!);
            Assert(TurnToolCatalog.TryGetSpec("read_manual", out var rmSpec) && rmSpec != null, "read_manual spec must exist.");
            var rmOutcome = handler.ExecuteAsync(ctx, new LlmToolCall { Id = "rm1", Name = "read_manual" }, rmSpec!, new Dictionary<string, string> { ["topic"] = "05" }, fView, CancellationToken.None).GetAwaiter().GetResult();
            Assert(rmOutcome.Succeeded &&
                   rmOutcome.Feedback.Contains("Competitive Fame Deeds") &&
                   rmOutcome.Feedback.Contains("WonderClaimInfluenceThreshold") &&
                   !rmOutcome.Feedback.Contains("truncated to token budget"),
                $"read_manual(05) must deliver full Chapter 05 without mid-sentence truncation! Len={rmOutcome.Feedback.Length}");
        });

        Run("52. Patrol #15 (#376, #377, v0.5.6 placement-preview): Explicit city_queue move preserving invested Industry, Holy Site 0 Fame vs Wonder +100 Fame & placement-preview DTO", () =>
        {
            // #376: Harappa T155 scenario — [0] Library (279/480) + [1] Farmers -> replace([Aqueduct, Library]) must NOT delete Library!
            var existingHarappa = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Infrastructure_Science_Family04_01", TargetTileIndex = -1, InvestedProduction = 279f, ProductionCost = 480f },
                new() { QueueIndex = 1, DefinitionName = "Extension_Base_Food", TargetTileIndex = 1183, InvestedProduction = 0f, ProductionCost = 415f }
            };
            for (int i=0;i<existingHarappa.Count;i++) existingHarappa[i].ConstructionId=(ulong)(i+1);
            var harappa = ExplicitQueueView();
            harappa.Settlements[0].ConstructionQueue=existingHarappa;
            RejectQueueInput(harappa,false,new() { ["cityId"]="791",["op"]="replace",
                ["items"]="[{\"item\":\"Infrastructure_PublicOrder_Family02_02\"},{\"item\":\"Infrastructure_Science_Family04_01\"}]" });
            var swap = EditableQueueToolHandler.MakeQueuePlan(harappa,"swap",
                new() { ["cityId"]="791",["op"]="move",["from"]="1",["to"]="0" },false).Orders.Single();
            Assert(swap.ActionType=="reorder_construction" && swap.Parameters["fromIndex"]=="1" &&
                   swap.Parameters["toIndex"]=="0" && existingHarappa[0].InvestedProduction==279,
                "Native move must not remove and re-add the existing Library.");

            // #377: unreported Holy Site Fame vs measured Cultural Wonder CompletionFame=+100 in [L1.5], [L2.8], and view_panel(wonders)
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 3;
            view.Meta.WorldWidth = 76;
            view.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                EmpireIndex = 3,
                DefinitionName = "Extension_HolySite_Shintoism",
                LocalizedName = "Great Torii",
                Cost = 1200f,
                InvestedResource = 292f,
                Status = "InConstruction",
                TileIndex = 13 * 76 + 41
            });
            view.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                EmpireIndex = 3,
                DefinitionName = "Extension_ArtificialWonder_Era3_GreatZimbabwe",
                LocalizedName = "Great Zimbabwe",
                Cost = 5600f,
                InvestedResource = 1000f,
                Status = "InConstruction",
                TileIndex = 10 * 76 + 10
            });

            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_GreatZimbabwe", Status = "InConstruction",
                LocalizedName = "Great Zimbabwe", ClaimedByEmpireIndex = 3, FameOnFirstCompletion = 100,
                FameSource = "FirstOwnerAddFame"
            });
            string wPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(wPanel.Contains("Great Torii") && wPanel.Contains("CompletionFame=`Unknown`") && !wPanel.Contains("CompletionFame=`0` (Holy Site") &&
                   wPanel.Contains("Great Zimbabwe") && wPanel.Contains("CompletionFame=`+100`"),
                $"view_panel(wonders) must explicitly distinguish unreported Holy Site Fame vs measured Cultural Wonder CompletionFame=+100. Got:\n{wPanel}");

            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt, _) = TurnPromptAssembler.Assemble(view, repo);
            Assert(prompt.Contains("Cultural Wonders grant completion Fame while Holy Sites typically grant `0` direct completion Fame") &&
                   prompt.Contains("CompletionFame=Unknown") &&
                   prompt.Contains("CompletionFame=`+100` (engine)"),
                "[L1.5] and [L2.8] must explicitly clarify unknown Holy Site completion Fame vs confirmed Cultural Wonder +100 Fame.");

            // v0.5.6 on-demand placement-preview DTO + HasUsableEngineBreakdown check
            var previewResp = new DistrictPlacementPreviewResponseDto
            {
                Succeeded = true,
                Message = "Evaluated 1 valid tile(s) in 12ms.",
                ValidTiles = new List<DistrictPlacementOptionDto>
                {
                    new() { TileIndex = 1183, Column = 43, Row = 15, HasExactEngineBreakdown = true, SettlementGain = new FimsDto { Food = 6, Stability = -10 } }
                }
            };
            string roundTrip = System.Text.Json.JsonSerializer.Serialize(previewResp);
            var parsed = System.Text.Json.JsonSerializer.Deserialize<DistrictPlacementPreviewResponseDto>(roundTrip);
            Assert(parsed != null && parsed.Succeeded && parsed.ValidTiles.Count == 1 &&
                   LiveMapDatabase.HasUsableEngineBreakdown(parsed.ValidTiles[0]) &&
                   !LiveMapDatabase.HasUsableEngineBreakdown(new DistrictPlacementOptionDto { HasExactEngineBreakdown = true, SettlementGain = new FimsDto() }),
                "DistrictPlacementPreviewResponseDto must round-trip cleanly and HasUsableEngineBreakdown must reject all-zero payloads.");
        });

        Run("53. Patrol #16 (#378): City Admin Actions (procession/inquisition/banish/sacrifice) official tooltips, Faith + ActiveStatus diff echo & manual accuracy", () =>
        {
            var view = BuildBaseEra1View();
            view.Settlements[0].SettlementGuid = 2184;
            view.Settlements[0].Name = "Lakamha'";
            view.Settlements[0].Status = "City";
            view.Settlements[0].ProcessionAction = new SettlementActionDto { ActionName = "Procession", StatusDefinitionName="Status_Settlement_Procession", EffectDurationTurns=7, IsAvailable = true, Cost = 50f, CurrencyType = "Money" };
            view.Settlements[0].InquisitionAction = new SettlementActionDto { ActionName = "Inquisition", StatusDefinitionName="Status_Settlement_Inquisition", IsAvailable = true, Cost = 2f, CurrencyType = "Population" };
            view.Settlements[0].BanishAction = new SettlementActionDto { ActionName = "Banish", StatusDefinitionName="Status_Settlement_Banished", IsAvailable = true, Cost = 1f, CurrencyType = "Population" };
            view.Settlements[0].SacrificeAction = new SettlementActionDto { ActionName = "Sacrifice", StatusDefinitionName="Status_City_Celebration20", IsAvailable = true, Cost = 1f, CurrencyType = "Population" };

            // (a) view_panel(cities) surfaces official en-US tooltips + timed status + 0 Influence for all 4 timed city_admin actions
            string citiesPanel = EnginePanelInspector.InspectPanel(view, "cities", "2184");
            Assert(citiesPanel.Contains("procession(Cost=50 Money") &&
                   citiesPanel.Contains("Stability and Faith") &&
                   citiesPanel.Contains("Status=`Status_Settlement_Procession` (7t)") && !citiesPanel.Contains("0 Influence]") &&
                   citiesPanel.Contains("inquisition(Cost=2 Population") &&
                   citiesPanel.Contains("`Status_Settlement_Inquisition`") &&
                   citiesPanel.Contains("banish(Cost=1 Population") &&
                   citiesPanel.Contains("`Status_Settlement_Banished`") &&
                   citiesPanel.Contains("sacrifice(Cost=1 Population") &&
                   citiesPanel.Contains("`Status_City_Celebration20`"),
                $"view_panel(cities) must render official tooltips and timed statuses for procession/inquisition/banish/sacrifice. Got:\n{citiesPanel}");

            // (b) city_admin tool catalog spec concisely documents procession/inquisition/banish/sacrifice effects
            Assert(TurnToolCatalog.TryGetSpec("city_admin", out var adminSpec) && adminSpec != null &&
                   adminSpec.ShortDescription.Contains("live cost and duration") && !adminSpec.ShortDescription.Contains("10t") &&
                   adminSpec.ShortDescription.Contains("inquisition") &&
                   adminSpec.ShortDescription.Contains("banish") &&
                   adminSpec.ShortDescription.Contains("sacrifice"),
                $"city_admin tool spec must concisely summarize timed city actions. Got: {adminSpec?.ShortDescription}");

            // (c) StateDiffVerifier echoes Faith (+39.0 -> +49.0/t) & GainedStatus Status_Settlement_Procession (9/10t) alongside Money & Stability
            var beforeProc = BuildBaseEra1View();
            beforeProc.Economy.MoneyStock = 500f;
            beforeProc.Settlements[0].SettlementGuid = 2184;
            beforeProc.Settlements[0].Name = "Lakamha'";
            beforeProc.Settlements[0].Yields = new FimsDto { Faith = 39f, Money = 20f };
            beforeProc.Settlements[0].StabilityCurrent = 96f;
            beforeProc.Settlements[0].StabilityTarget = 96f;

            var afterProc = BuildBaseEra1View();
            beforeProc.Settlements[0].ProcessionAction=view.Settlements[0].ProcessionAction;
            beforeProc.Meta.Turn=afterProc.Meta.Turn=156;
            afterProc.Meta.SandboxFrame=beforeProc.Meta.SandboxFrame+1;
            afterProc.Economy.MoneyStock = 450f;
            afterProc.Settlements[0].SettlementGuid = 2184;
            afterProc.Settlements[0].Name = "Lakamha'";
            afterProc.Settlements[0].Yields = new FimsDto { Faith = 49f, Money = 20f };
            afterProc.Settlements[0].StabilityCurrent = 96f;
            afterProc.Settlements[0].StabilityTarget = 100f;
            afterProc.Settlements[0].ActiveStatuses = new List<ActiveStatusDto>
            {
                new() { DefinitionName = "Status_Settlement_Procession", RemainingTurns = 9, InitialDuration = 10, TurnWhenApplied = 156 }
            };

            var verifyMethod = typeof(SimulationOrderToolHandler).GetMethod("VerifySimulationStateDiff", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var procTuple = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                2,
                new GameActionCommandDto { ActionId = "pr1", ActionType = "settlement_procession", Parameters = new Dictionary<string, string> { ["settlementGuid"] = "2184" } },
                new GameActionResultDto { Succeeded = true },
                beforeProc,
                afterProc
            })!;
            Assert(procTuple.VerifiedOk &&
                   procTuple.Feedback.Contains("Money=`500.0 -> 450.0`") &&
                   procTuple.Feedback.Contains("Faith=`+39.0 -> +49.0/t`") &&
                   procTuple.Feedback.Contains("GainedStatus=[`Status_Settlement_Procession` (9/10t)]"),
                $"settlement_procession diff must echo Money, Faith delta, and gained Status_Settlement_Procession. Got: {procTuple.Feedback}");

            // (d) Manual Chapter 02 accurately documents procession (10t Status_Settlement_Procession, +Stability & +Faith, 0 Influence)
            var manualRepo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var ch02 = manualRepo.ReadChapter("02");
            Assert(ch02 != null &&
                   ch02.MarkdownContent.Contains("Status_Settlement_Procession") &&
                   ch02.MarkdownContent.Contains("Status_Settlement_Inquisition") &&
                   ch02.MarkdownContent.Contains("Status_Settlement_Banished") &&
                   ch02.MarkdownContent.Contains("Status_City_Celebration20") &&
                   ch02.MarkdownContent.Contains("no religious missionary/proselytize Influence-generating button") &&
                   !ch02.MarkdownContent.Contains("only adds a separate temporary `+5` Stability buff"),
                "Manual Chapter 02 must accurately document all 4 timed city_admin actions and clarify 0 Influence / no missionary button.");
        });

    }
}
