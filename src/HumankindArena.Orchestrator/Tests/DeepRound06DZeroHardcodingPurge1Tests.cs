using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static void RunDeepRound06DTests(Action<string, Action> run)
    {
        run("DeepR6D-1: EffectHumanizer purges hardcoded StrategicFallbackNames / 4-empire assumption and cleans redundant yield+district echoes", () =>
        {
            // (a) Redundant bracket icon + plain property echoes before named quarters are cleaned without losing real yields.
            string cleanedFarmers = OfficialEnglishLocalization.CleanMarkup("[FoodColored] Farmers Quarter");
            string cleanedMakers = OfficialEnglishLocalization.CleanMarkup("+1 [IndustryColored] on [IndustryColored] Makers Quarter");
            string cleanedEcho = OfficialEnglishLocalization.CleanRedundantDistrictYieldEcho(
                "+1 Food (Food Farmers Quarter), +1 Industry (Industry Makers Quarter), +1 Money (Money Market Quarter), +1 Science (Science Research Quarter), +5 Stability (Stability Commons Quarter)");
            Assert(cleanedFarmers == "Farmers Quarter",
                $"Expected 'Farmers Quarter', got '{cleanedFarmers}'.");
            Assert(cleanedMakers == "+1 Industry on Makers Quarter",
                $"Expected '+1 Industry on Makers Quarter', got '{cleanedMakers}'.");
            Assert(cleanedEcho == "+1 Food (Farmers Quarter), +1 Industry (Makers Quarter), +1 Money (Market Quarter), +1 Science (Research Quarter), +5 Stability (Commons Quarter)",
                $"Redundant property-name echoes were not cleaned: '{cleanedEcho}'.");
            Assert(OfficialEnglishLocalization.CleanMarkup("+2 [FoodColored]") == "+2 Food",
                "Real yield labels not followed by a quarter title must remain intact.");

            // (b) FormatResourceAccessCountProperty must never fabricate hardcoded Strategic names or 1..8 classification when dictionary lacks the key.
            var emptyDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string unknownRes = OfficialEnglishLocalization.FormatResourceAccessCountProperty("05", emptyDict);
            Assert(unknownRes == "Resource Access (Resource05)" && !unknownRes.Contains("Saltpetre") && !unknownRes.Contains("Strategic"),
                $"Empty lookup must not fabricate Strategic/Saltpetre: '{unknownRes}'.");

            var customModDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["%Luxury05Title"] = "Amber",
                ["%Strategic19Title"] = "Titanium"
            };
            string modLux = OfficialEnglishLocalization.FormatResourceAccessCountProperty("05", customModDict);
            string modStrat = OfficialEnglishLocalization.FormatResourceAccessCountProperty("19", customModDict);
            Assert(modLux == "Amber Luxury Access (Luxury05)", $"Expected live Luxury05 mapping, got '{modLux}'.");
            Assert(modStrat == "Titanium Strategic Access (Strategic19)", $"Expected live Strategic19 mapping, got '{modStrat}'.");

            // (c) IsIndependentMinorEmpireIndex must NOT assume a hardcoded 4-major-empire game when NumberOfMajorEmpires is unset (0).
            var v = BuildBaseEra1View();
            v.Meta.NumberOfMajorEmpires = 0;
            v.Diplomacy.KnownMinorFactions.Clear();
            v.Diplomacy.MajorRelations.Clear();
            Assert(!OfficialEnglishLocalization.IsIndependentMinorEmpireIndex(v, 5),
                "Unset NumberOfMajorEmpires must not misclassify E5 as a minor faction via hardcoded >= 4.");
            v.Meta.NumberOfMajorEmpires = 4;
            Assert(!OfficialEnglishLocalization.IsIndependentMinorEmpireIndex(v, 5),
                "A slot outside the major empires cannot distinguish a people from the lesser empire.");
            v.Military.VisibleForeignArmies=[new(){OwnerEmpireIndex=5,ArmyGuid=48,IsMinorEmpireArmy=true,IsAnimal=false}];
            Assert(OfficialEnglishLocalization.IsIndependentMinorEmpireIndex(v, 5),
                "A visible army with a verified native minor owner lost its identity.");

            // (d) ResolveWonderPlacementHint must not guess terrain from bare def name when DTO is null.
            Assert(OfficialEnglishLocalization.ResolveWonderPlacementHint(null, "Extension_ArtificialWonder_Era1_HangingGardens") == string.Empty,
                "Null wonder DTO must not fabricate hardcoded placement requirements from definition name.");
        });

        run("DeepR6D-2: StatusDurationParser derives effective turns strictly from live MatchRules.GameSpeed.StatusDurationMultiplier (null when absent)", () =>
        {
            bool baseOk = OfficialEnglishLocalization.TryResolveStatusDuration(
                "NarrativeEvent_Regular08", "Status_City_Learning05",
                out int rawBase, out _, out _);
            if (baseOk)
            {
                // Without live MatchRules, speed-scaled status must report effectiveTurns=null (never assume 0.5x / 1x / 2x).
                bool noRulesOk = OfficialEnglishLocalization.TryResolveEffectiveStatusDuration(
                    "NarrativeEvent_Regular08", "Status_City_Learning05", null,
                    out int? effNull, out int b0, out bool ign0, out bool frc0);
                Assert(noRulesOk && b0 == rawBase && !ign0 && !frc0 && effNull == null,
                    $"Missing MatchRules must leave effectiveTurns=null, got eff={effNull}, base={b0}.");

                // With live StatusDurationMultiplier = 0.5m, 1.5m, 0.75m: exact IL truncation (int)Math.Truncate(base * mult).
                var fastRules = new MatchRulesSnapshotDto { GameSpeed = new GameSpeedRulesDto { StatusDurationMultiplier = 0.5m } };
                var slowRules = new MatchRulesSnapshotDto { GameSpeed = new GameSpeedRulesDto { StatusDurationMultiplier = 1.5m } };
                var customRules = new MatchRulesSnapshotDto { GameSpeed = new GameSpeedRulesDto { StatusDurationMultiplier = 0.75m } };

                OfficialEnglishLocalization.TryResolveEffectiveStatusDuration("NarrativeEvent_Regular08", "Status_City_Learning05", fastRules, out int? effFast, out _, out _, out _);
                OfficialEnglishLocalization.TryResolveEffectiveStatusDuration("NarrativeEvent_Regular08", "Status_City_Learning05", slowRules, out int? effSlow, out _, out _, out _);
                OfficialEnglishLocalization.TryResolveEffectiveStatusDuration("NarrativeEvent_Regular08", "Status_City_Learning05", customRules, out int? effCustom, out _, out _, out _);
                Assert(effFast == (int)Math.Truncate(rawBase * 0.5m) &&
                       effSlow == (int)Math.Truncate(rawBase * 1.5m) &&
                       effCustom == (int)Math.Truncate(rawBase * 0.75m),
                    $"Unexpected live-scaled durations for base={rawBase}: fast={effFast}, slow={effSlow}, custom={effCustom}.");
            }

            // Unknown status always fails cleanly with effectiveTurns=null.
            bool missingOk = OfficialEnglishLocalization.TryResolveEffectiveStatusDuration(
                "NarrativeEvent_Unknown999", "Status_Unknown999",
                new MatchRulesSnapshotDto { GameSpeed = new GameSpeedRulesDto { StatusDurationMultiplier = 2.0m } },
                out int? effMissing, out _, out _, out _);
            Assert(!missingOk && effMissing == null, "Unknown status must return false and null effectiveTurns.");
        });

        run("DeepR6D-3: AirProduction uses live facility/aircraft definitions and seat-scoped OwnAirInfrastructure (UseAirportResourceAccess)", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.EmpireIndex = 1;
            v.Meta.WorldWidth = 10;
            v.Meta.WorldHeight = 10;
            v.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 501, Name = "Skyport", Status = "City", IsAbleToProduce = true,
                    UnitSpawnSlots = new List<UnitSpawnSlotDto>
                    {
                        new() { UnitSpawnType = "Air", HasSpawnPoint = true, TileIndex = 23, UnlockSource = "Extension_Mod_SkyDock" }
                    },
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new() { DefinitionName = "Extension_Mod_SkyDock", Category = "District", IsPositionable = true, IsAvailable = true, ProductionCost = 400f, ValidPlacementTilesTotalCount = 0 },
                        new() { DefinitionName = "ModJet_Alpha", Category = "AirUnit", IsPositionable = false, IsAvailable = true, ProductionCost = 300f }
                    }
                }
            };
            v.Military.OwnSquadrons = new List<SquadronCompleteState>
            {
                new()
                {
                    SquadronGuid = 9001, OwnerEmpireIndex = 1, Column = 3, Row = 2, TileIndex = 23,
                    OwnRosterVerified = true, UnitCount = 1,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 9002, DefinitionName = "ModJet_Alpha" } }
                }
            };
            v.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new() { DefinitionName = "Tech_Mod_Flight", LocalizedName = "Mod Flight", EraIndex = 5, State = "Completed", UnlockedConstructibles = new List<string> { "Extension_Mod_SkyDock", "ModJet_Alpha" } }
            };
            v.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 1,
                OwnAirInfrastructure = new OwnAirInfrastructureDto
                {
                    AirFieldsInProgressCount = 1,
                    AirFieldsInProgressTileIndices = new List<int> { 24 },
                    UseAirportResourceAccess = new List<ResourceAccessDetailDto>
                    {
                        new() { Resource = "Oil", ResourceDefinitionName = "Resource_Strategic06", MinimalLevelAccessExact = 2m, OptimalLevelAccessExact = 4m }
                    }
                }
            };

            string panel = EnginePanelInspector.InspectPanel(v, "military", "air");
            Assert(panel.Contains("Tech_Mod_Flight") && panel.Contains("Extension_Mod_SkyDock") && panel.Contains("ModJet_Alpha"),
                $"AirProduction must discover live modded air facilities and aircraft from snapshot. Got:\n{panel}");
            Assert(panel.Contains("Live airport resource requirements: Oil (min=2, opt=4)") &&
                   panel.Contains("Airfields in progress: 1 @ (4,2)"),
                $"AirProduction must forward live UseAirportResourceAccess and AirFieldsInProgress. Got:\n{panel}");

            // Seat isolation: wrong ViewerEmpireIndex must suppress OwnAirInfrastructure telemetry.
            v.LateWarTelemetry.ViewerEmpireIndex = 2;
            string foreignSeatPanel = EnginePanelInspector.InspectPanel(v, "military", "air");
            Assert(!foreignSeatPanel.Contains("Live airport resource requirements:") &&
                   !foreignSeatPanel.Contains("Airfields in progress:"),
                $"AirProduction must not render foreign-seat OwnAirInfrastructure telemetry. Got:\n{foreignSeatPanel}");
        });

        run("DeepR6D-4: ActionAvailabilityEvaluator & Helpers purge hardcoded /10, 25, <1f, <5f, and Era<1 blocks on live views", () =>
        {
            // (a) Modern live view pick_tenet founding / next-tier must NEVER fabricate /10 or 25.
            var liveRel = BuildBaseEra1View();
            liveRel.Meta.BridgeVersion = "0.6.17";
            liveRel.Religion.StateReligionIndex = -1;
            liveRel.Religion.CanCreateFirstReligion = false;
            liveRel.Religion.FirstReligionPopulationThreshold = null;
            liveRel.Economy.TotalCitiesPopulation = 5;
            liveRel.Economy.TotalArmiesPopulation = 3;
            var (canFound, foundReason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet", liveRel);
            Assert(!canFound && foundReason.Contains("TotalPop=8") && !foundReason.Contains("/10"),
                $"Modern live view must not fabricate /10 founding threshold: {foundReason}");

            liveRel.Religion.StateReligionIndex = 0;
            liveRel.Religion.KnownReligions.Add(new ReligionSummaryDto { ReligionIndex = 0, Name = "TestFaith", LeaderEmpireIndex = 0, Tier = 0, FollowersCount = 12 });
            liveRel.Religion.TenetTiers.Clear();
            liveRel.Religion.Tenets.Add(new TenetDto { DefinitionName = "Tenet_T1", TierIndex = 1, IsAvailable = true, OwnerReligionIndex = -1 });
            var (canNext, nextReason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet", liveRel);
            Assert(!canNext && nextReason.Contains("RequirementsUnknown") && !nextReason.Contains("25"),
                $"Modern live view must not fabricate 25-follower threshold: {nextReason}");

            // (b) Legacy trade_buy must not falsely report ZeroMoney for positive fractional MoneyStock (0.5f), while 0f still reports ZeroMoney.
            var tradeView = BuildBaseEra1View();
            tradeView.Meta.BridgeVersion = "0.6.5";
            tradeView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, DiplomaticState = "Peace", ActiveAgreements = string.Empty,
                ExternalTrade = new TradePartnerStateDto
                {
                    Offers = new List<TradedResourceOfferDto> { new() { ResourceName = "Luxury01", AvailableCount = 1, PurchasedCount = 0, IncreaseTradeFailures = "None" } }
                }
            });
            tradeView.Economy.MoneyStock = 0.5f;
            var (canFracTrade, fracReason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("trade_buy", tradeView);
            Assert(canFracTrade && fracReason == "Ready", $"0.5 Money must not be blocked as ZeroMoney: {fracReason}");
            tradeView.Economy.MoneyStock = 0f;
            var (canZeroTrade, zeroReason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("trade_buy", tradeView);
            Assert(!canZeroTrade && zeroReason == "ZeroMoney", $"0 Money must report ZeroMoney: {zeroReason}");

            // (c) Legacy HasActionableMerchantPowerInvestorDeposit must not block 2f Money via hardcoded < 5f threshold.
            var merchView = BuildBaseEra1View();
            merchView.Meta.BridgeVersion = "0.6.5";
            merchView.EraAndCulture.AffinityOrientation = "Merchant";
            merchView.Economy.InfluenceStock = 0f;
            merchView.Economy.MoneyStock = 2f;
            merchView.Settlements[0].DepositDevelopmentOptions = new List<DepositDevelopmentOptionDto>
            {
                new() { AlreadyExtracted = true, ExtractionUnlocked = true, ResourceName = "Luxury01", DepositIndex = 1, TileIndex = 5 }
            };
            Assert(ActionAvailabilityEvaluator.HasActionableMerchantPowerInvestorDeposit(merchView),
                "2 Money (positive) must not be rejected by a hardcoded < 5f threshold.");

            // (d) Custom Era 0 scenario with live Available tech must not be falsely blocked by NeolithicNoTechTree.
            var era0TechView = BuildBaseEra1View();
            era0TechView.Meta.BridgeVersion = "0.6.17";
            era0TechView.EraAndCulture.CurrentEraIndex = 0;
            era0TechView.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new() { DefinitionName = "Tech_Custom_Era0", State = "Available", IsInQueue = false }
            };
            Assert(ActionAvailabilityEvaluator.HasAnyResearchableTechnology(era0TechView) &&
                   ActionAvailabilityEvaluator.EvaluateToolAvailability("research_queue", era0TechView).IsAvailable,
                "Custom Era 0 scenario with Available tech must keep research_queue available.");
        });

        run("DeepR6D-5: Live R5 818:buyout explains PopBuyout=DISABLED (ActionProhibited) from live Tech PublicEffects and clarifies Money buyout is unaffected", () =>
        {
            var v = BuildBaseEra1View();
            v.Economy.MoneyStock = 28220f;
            v.Meta.BlockedEmpireActions = new List<BlockedEmpireActionDto>
            {
                new() { ActionTypeName = "BuyoutWithPopulation", FailureFlags = "ActionProhibited" }
            };
            v.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new()
                {
                    DefinitionName = "Technology_Era5_01", LocalizedName = "Encyclopedia", EraIndex = 5, State = "Completed",
                    PublicEffects = new List<NarrativeEffectDto>
                    {
                        new() { Kind = "SimulationEventEffect_ProhibitAction", DefinitionNames = new List<string> { "BuyoutWithPopulation" } }
                    }
                }
            };
            v.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 818, Name = "Assur", Status = "City", Population = 72,
                    ConstructionQueue = new List<QueuedConstructionDto>
                    {
                        new()
                        {
                            QueueIndex = 0, DefinitionName = "Infrastructure_Science_Family02_03",
                            BuyoutMoneyExact = 5200m, BuyoutMoneyCost = 5200f,
                            Presentation = new QueuePresentationDto
                            {
                                Started = true, MoneyAllowed = true, MoneyAffordable = true,
                                PopulationAllowed = false, PopulationAffordable = false
                            }
                        }
                    }
                }
            };

            string panelWithTech = EnginePanelInspector.InspectPanel(v, "cities", "818:buyout");
            Assert(panelWithTech.Contains("PopBuyout=DISABLED (ActionProhibited") &&
                   panelWithTech.Contains("Technology_Era5_01") &&
                   panelWithTech.Contains("disables Population buyout only, Money/Influence buyout unaffected") &&
                   panelWithTech.Contains("5200 (balance after 23020)"),
                $"818:buyout must explain ActionProhibited from live PublicEffects while showing Money buyout unaffected. Got:\n{panelWithTech}");

            // Without a matching tech in AllTechnologies, must still explain ActionProhibited honestly without hardcoding any tech ID.
            v.Technology.AllTechnologies.Clear();
            string panelGeneric = EnginePanelInspector.InspectPanel(v, "cities", "818:buyout");
            Assert(panelGeneric.Contains("PopBuyout=DISABLED (ActionProhibited") &&
                   panelGeneric.Contains("empire action BuyoutWithPopulation prohibited") &&
                   !panelGeneric.Contains("Technology_Era5_01") &&
                   panelGeneric.Contains("Money/Influence buyout unaffected"),
                $"818:buyout without prohibiting tech in AllTechnologies must explain cleanly without hardcoding. Got:\n{panelGeneric}");
        });

        run("DeepR6D-6: Live R5 818:actions distinguishes no-resource-cost ops from cost-unknown and clarifies sacrifice CannotBuildRequiredDistrict vs Holy Sites", () =>
        {
            var v = BuildBaseEra1View();
            v.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 818, Name = "Assur", Status = "City", Population = 72,
                    Districts = new List<DistrictCompleteState>
                    {
                        new() { DefinitionName = "Extension_HolySite_01", DistrictType = "Extension" },
                        new() { DefinitionName = "Extension_HolySite_02", DistrictType = "Extension" },
                        new() { DefinitionName = "Extension_HolySite_03", DistrictType = "Extension" }
                    },
                    SacrificeAction = new SettlementActionDto
                    {
                        ActionName = "SacrificePopulation", IsAvailable = false,
                        PopulationCostExact = 1m, MoneyCostExact = 0m, InfluenceCostExact = 0m,
                        FailureFlags = "CannotBuildRequiredDistrict"
                    },
                    SettlementActionSummaries = new List<SettlementActionSummaryDto>
                    {
                        new() { OperationName = "sacrifice", ActionName = "SacrificePopulation", AvailabilityKnown = true, CanDoNow = false, FailureFlags = "CannotBuildRequiredDistrict", PopulationCostExact = 1m, MoneyCostExact = 0m, InfluenceCostExact = 0m },
                        new() { OperationName = "liberate", ActionName = "LiberateSettlement", AvailabilityKnown = true, CanDoNow = false, FailureFlags = "IsCapital" },
                        new() { OperationName = "change_capital", ActionName = "ChangeCapital", AvailabilityKnown = true, CanDoNow = false, FailureFlags = "IsCapital" },
                        new() { OperationName = "policy", ActionName = "SetAssignmentPolicyDefinition", ItemName = "Balanced", AvailabilityKnown = true, CanDoNow = true },
                        new() { OperationName = "revolution", ActionName = "RevolutionState" },
                        new() { OperationName = "unclaim_wonder", ActionName = "UnclaimArtificialWonder" },
                        new() { OperationName = "custom_priced_op", ActionName = "CustomAction", AvailabilityKnown = true, CanDoNow = false }
                    }
                }
            };

            string actions = EnginePanelInspector.InspectPanel(v, "cities", "818:actions");
            Assert(actions.Contains("- liberate | unavailable | no resource cost") &&
                   actions.Contains("- change_capital | unavailable | no resource cost") &&
                   actions.Contains("- policy | available | Balanced | no resource cost") &&
                   actions.Contains("- revolution | unknown | read-only status (no resource cost)") &&
                   actions.Contains("- unclaim_wonder | unknown | no resource cost"),
                $"Zero-currency city admin actions must report no resource cost instead of cost unknown. Got:\n{actions}");
            Assert(actions.Contains("- custom_priced_op | unavailable | cost unknown"),
                $"Unobserved currency-bearing action must still honestly report cost unknown. Got:\n{actions}");
            Assert(actions.Contains("CannotBuildRequiredDistrict (requires a Sacrificial district — SacrificialDistrictDefinition, not a generic Holy Site; none built or buildable here)"),
                $"sacrifice CannotBuildRequiredDistrict must clarify SacrificialDistrictDefinition vs generic Holy Sites. Got:\n{actions}");

            // MissingRequiredDistrict (city CAN build a sacrificial district, just hasn't yet) must distinguish buildable-in-catalog.
            v.Settlements[0].SacrificeAction!.FailureFlags = "MissingRequiredDistrict";
            v.Settlements[0].SettlementActionSummaries[0].FailureFlags = "MissingRequiredDistrict";
            string actionsMissing = EnginePanelInspector.InspectPanel(v, "cities", "818:actions");
            Assert(actionsMissing.Contains("MissingRequiredDistrict (requires a built Sacrificial district — SacrificialDistrictDefinition, not a generic Holy Site; buildable in catalog)"),
                $"sacrifice MissingRequiredDistrict must clarify buildable-in-catalog distinction. Got:\n{actionsMissing}");
        });

        run("DeepR6D-7: Live R5 818:sites and 818:damage reconcile non-admin quarters vs all extensions (incl. plazas) vs explored settlement tiles (Extension + Exploitation)", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.EmpireIndex = 0;
            v.Meta.WorldWidth = 20;
            v.Meta.WorldHeight = 20;
            v.Map.HexTilesIncluded = true;
            v.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 10, OwnerEmpireIndex = 0, SettlementGuid = 818, Name = "AssurTerr" }
            };
            var city = new SettlementCompleteState
            {
                SettlementGuid = 818, Name = "Assur", Status = "City",
                OwnDistrictsTotalCount = 2, // 2 non-admin built quarters (excludes Main Plaza)
                ExtensionDistrictsCount = 3 // 2 quarters + 1 Main Plaza
            };
            // 3 Extension tiles (1 Main Plaza + 2 Quarters) + 2 Exploitation tiles = 5 explored settlement district tiles
            for (int i = 0; i < 5; i++)
            {
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState
                {
                    TileIndex = i, Column = i, Row = 0, TerritoryIndex = 10, VisibilityState = "LiveVisible"
                });
                bool isExt = i < 3;
                city.Districts.Add(new DistrictCompleteState
                {
                    TileIndex = i, Column = i, Row = 0,
                    DistrictType = isExt ? "Extension" : "Exploitation",
                    DefinitionName = i == 0 ? "Extension_Base_CityCenter" : (isExt ? $"Extension_Quarter_{i}" : "Exploitation_Tile"),
                    IsAdministrative = i == 0,
                    HealthRatio = i == 1 ? 0.5f : 1f,
                    RansackHealthRatio = 1f
                });
            }
            v.Settlements = new List<SettlementCompleteState> { city };

            string sites = EnginePanelInspector.InspectPanel(v, "cities", "818:sites");
            string damage = EnginePanelInspector.InspectPanel(v, "cities", "818:damage");
            string expectedHeader = "Non-admin built quarters=2 | all Extension districts (incl. plazas)=3 | explored settlement district tiles=5 (3 Extension + 2 Exploitation) | damaged or inactive=1";
            Assert(sites.Contains(expectedHeader) && damage.Contains(expectedHeader),
                $"Sites/damage header must reconcile non-admin quarters, all extensions, and Extension+Exploitation explored tiles.\nSites:\n{sites}\nDamage:\n{damage}");
            Assert(!sites.Contains("explored matches=") && !damage.Contains("explored matches="),
                "Unexplained jargon 'explored matches=' must be purged.");
        });
    }
}
