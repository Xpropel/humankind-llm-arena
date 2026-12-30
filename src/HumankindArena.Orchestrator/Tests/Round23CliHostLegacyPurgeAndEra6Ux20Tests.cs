using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 23 Track 2 verification suite:
/// Pillar 1 — Legacy mercurydatabases.assetbundle split &amp; live >=0.6.20 zero-legacy-DB proof, prefix purge,
///            OnePerTerritory live gate &amp; SocietyAvailability fail-closed checks;
/// Pillar 2 — IL-verified Pollution semantics (EndGame trigger disabled vs active Atmosphere Pollution Tiers);
/// Pillar 3 — Era 5-6 prompt budget starvation fixes across all 7 silent compactions ([L2.9],[L2.8],[L2.6],[L2.7],[L2.3],[L2.4],[L2.2]);
/// Pillar 4 — 12 real DeepSeek T147 + T356 Era 6 UX &amp; late-game panel hygiene fixes.
/// </summary>
public static class Round23CliHostLegacyPurgeAndEra6Ux20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static EmpireCompleteHumanView BuildLive0620Era6View(int seat = 1, int turn = 356)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", GameId = "r23_live_test", LoadId = "r23_load_1",
                EmpireIndex = seat, EmpireName = "Soviets", Turn = turn, SandboxFrame = 9100,
                WorldWidth = 76, WorldHeight = 43, WorldWrap = true, NumberOfMajorEmpires = 4,
                IsAlive = true, OwnFame = 13100f, OwnFameExact = 13100m, FameLeaderboardEnabled = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Americans", CurrentFactionName = "Civilization_Era6_Americans", Fame = 12400f, FameExact = 12400m, EraIndex = 6, IsAlive = true },
                    new() { EmpireIndex = seat, EmpireName = "Soviets", CurrentFactionName = "Civilization_Era6_Soviets", Fame = 13100f, FameExact = 13100m, EraIndex = 6, IsSelf = true, IsAlive = true },
                    new() { EmpireIndex = 2, EmpireName = "Egyptians", CurrentFactionName = "Civilization_Era6_Egyptians", Fame = 9800f, FameExact = 9800m, EraIndex = 5, IsAlive = true },
                    new() { EmpireIndex = 3, EmpireName = "Japanese", CurrentFactionName = "Civilization_Era6_Japanese", Fame = 10900f, FameExact = 10900m, EraIndex = 6, IsAlive = true }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 6, CurrentFactionName = "Civilization_Era6_Soviets", CurrentFactionLocalizedName = "Soviets",
                AffinityOrientation = "Expansionist", EraStarsEarned = 21, EraStarsRequired = 7,
                EraStars = new List<EraStarDto>
                {
                    new() { DefinitionName = "EraStar_Builder", LocalizedName = "Builder", Orientation = "Builder", CurrentScore = 50f, UnlockedLevel = 3, MaxLevel = 3, NextThreshold = 50f },
                    new() { DefinitionName = "EraStar_Scientist", LocalizedName = "Scientist", Orientation = "Scientist", CurrentScore = 35f, UnlockedLevel = 3, MaxLevel = 3, NextThreshold = 35f },
                    new() { DefinitionName = "EraStar_Merchant", LocalizedName = "Merchant", Orientation = "Merchant", CurrentScore = -2147483f, UnlockedLevel = 3, MaxLevel = 3, NextThreshold = 200000f }
                }
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 18500f, MoneyStockExact = 18500m, MoneyNet = 420f, MoneyNetExact = 420m,
                InfluenceStock = 1400f, InfluenceStockExact = 1400m, InfluenceNet = 185f, InfluenceNetExact = 185m,
                ResearchNet = 960f, ResearchNetExact = 960m, FaithTotal = 80f, FaithTotalExact = 80m,
                Resources = new List<EmpireResourceStateDto>
                {
                    new() { Name = "Strategic05", MapResourceName = "Resource_Strategic05", LocalizedName = "Oil", IsStrategic = true, HasAppeared = true, IsDiscovered = true, IsExtractionUnlocked = true, TotalAccessCount = 4, ProducedAccessCount = 3, DepositsInOwnTerritories = 4, ExtractedInOwnTerritories = 3 },
                    new() { Name = "Luxury01", MapResourceName = "Resource_Luxury01", LocalizedName = "Silk", IsStrategic = false, HasAppeared = true, IsDiscovered = true, IsExtractionUnlocked = true, TotalAccessCount = 2, ProducedAccessCount = 2, DepositsInOwnTerritories = 2, ExtractedInOwnTerritories = 2, EffectLines = new List<string> { "+4 Stability on Cities" }, WondrousDefinitionName = "Extension_Wondrous_Luxury01", WondrousEffectLines = new List<string> { "+10% Money on all Cities" } }
                }
            },
            Technology = new TechnologyCompleteState
            {
                AllTechnologies = new List<TechnologyNodeDto> { new() { DefinitionName = "Technology_Era6_Fusion", LocalizedName = "Nuclear Fusion", EraIndex = 6, State = "Available", Cost = 4200f, InvestedScience = 1200f, IsInQueue = true } }
            },
            CultureAndCivics = new CultureAndCivicsState
            {
                CivicEffectsPopulatedByBridge = true, EnactCivicInfluenceCost = 350f, EnactCivicInfluenceCostExact = 350m, CanAffordEnactCivic = true,
                IdeologicalAxes = new List<IdeologicalAxisDto>
                {
                    new() { AxisName = "IdeologicalAxis_Order", LocalizedAxisName = "Order", Value = 6, OrientationName = "Authority", SectionIndex = 3, IsActive = true, Sections = new List<IdeologySectionDto> { new() { Orientation = "Authority", SectionIndex = 3, Minimum = 3, Maximum = 6, EffectLines = new List<string> { "+5 Stability on Cities" } } } }
                },
                Civics = new List<CivicStateDto>
                {
                    new()
                    {
                        DefinitionName = "Civics_Economy01", LocalizedName = "Land Rights", Status = "Available", CanEnactNow = true, IsReversible = true,
                        Choices = new List<CivicChoiceDto>
                        {
                            new() { ChoiceIndex = 0, Name = "Civics_Economy01_Choice01", LocalizedName = "Communal Land", EffectLines = new List<string> { "+2 Food per Farmers Quarter" } },
                            new() { ChoiceIndex = 1, Name = "Civics_Economy01_Choice02", LocalizedName = "Inherited Land", EffectLines = new List<string>() }
                        }
                    }
                }
            },
            Religion = new ReligionCompleteState
            {
                StateReligionIndex = 0, StateReligionName = "Solarism", StateReligionHolySiteCount = 1, StateReligionHolySiteCap = 2, TenetsEffectsPopulatedByBridge = true,
                Tenets = new List<TenetDto>
                {
                    new() { DefinitionName = "Tenet_Tier1_01", LocalizedName = "Sacred Fires", TierIndex = 1, OwnerReligionIndex = 0, IsAvailable = false, EffectLines = new List<string> { "+2 Faith on Commons Quarter" } },
                    new() { DefinitionName = "Tenet_Tier2_01", LocalizedName = "Sun Temples", TierIndex = 2, OwnerReligionIndex = -1, IsAvailable = true, EffectLines = new List<string> { "+5 Stability per Holy Site" } }
                }
            },
            WondersAndProjects = new WondersAndProjectsState
            {
                WonderClaimInfluenceThreshold = 3200f,
                ClaimInfluenceExact = 3200m,
                ArtificialWonders = new List<ArtificialWonderDto>
                {
                    new() { DefinitionName = "Extension_ArtificialWonder_EiffelTower", LocalizedName = "Eiffel Tower", EraIndex = 5, Status = "Built", ClaimedByEmpireIndex = seat, EffectLines = new List<string> { "+1 Industry per Population on all Cities" } }
                },
                NationalProjectDefinitions = new List<NationalProjectDefinitionDto>
                {
                    new()
                    {
                        ViewerEmpireIndex = seat, Family = "NationalProjectFamily_SatelliteLaunch",
                        DefinitionName = "Extension_NationalProject_SatelliteLaunch_Level1",
                        NationalProjectLevel = 1, NeedToBeUnlocked = true, IsUnlocked = true, IsForbidden = false,
                        CanBuildProjectSite = true, HasNextProject = true,
                        NextProjectDefinitionName = "Extension_NationalProject_SatelliteLaunch_Level2",
                        ProductionCostExact = 4500m, ExclusionRadius = 2
                    },
                    new()
                    {
                        ViewerEmpireIndex = seat, Family = "NationalProjectFamily_SatelliteLaunch",
                        DefinitionName = "Extension_NationalProject_SatelliteLaunch_Level2",
                        NationalProjectLevel = 2, NeedToBeUnlocked = true, IsUnlocked = false, IsForbidden = false,
                        CanBuildProjectSite = false, HasNextProject = false,
                        ProductionCostExact = 7500m, ExclusionRadius = 2
                    }
                }
            },
            Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 818UL, Name = "Moscow", Status = "City", IsCapital = true,
                    MainTerritoryIndex = 10, Column = 12, Row = 14, TileIndex = 14 * 76 + 12,
                    Population = 24f, PopulationLimit = 30f, IsAbleToProduce = true,
                    StabilityCurrent = 86f, StabilityTarget = 88f,
                    BuiltInfrastructuresObserved = true, OwnDistrictsTotalCount = 3, CurrentProductionInvested = 200m,
                    Yields = new FimsDto { Food = 120f, Industry = 340f, Money = 210f, Science = 280f, Influence = 45f, Faith = 30f, Stability = 86f, Pollution = 18f },
                    Districts = new List<DistrictCompleteState>
                    {
                        new() { DistrictGuid = 9001UL, DefinitionName = "Extension_CityCenter", DistrictType = "CityCenter", TileIndex = 14 * 76 + 12, Column = 12, Row = 14 },
                        new() { DistrictGuid = 9002UL, DefinitionName = "Modded_Cathedral_Altar", LocalizedName = "Grand Sanctuary", DistrictType = "Extension", ConstructibleType = "HolySite", IsHolySite = true, TileIndex = 14 * 76 + 13, Column = 13, Row = 14 }
                    },
                    ConstructionQueue = new List<QueuedConstructionDto>
                    {
                        new() { QueueIndex = 0, DefinitionName = "Infrastructure_Era6_SAM", LocalizedName = "SAM Battery", TargetTileIndex = -1, ProductionCost = 1200f, ProductionCostExact = 1200m, InvestedProduction = 400f, InvestedProductionExact = 400m }
                    },
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new()
                        {
                            DefinitionName = "Infrastructure_Era6_SAM", LocalizedName = "SAM Battery", Category = "Infrastructure",
                            IsPositionable = false, IsAvailable = true, ProductionCost = 1200f, ProductionCostExact = 1200m,
                            EffectLines = new List<string> { "+25% Air Defense strength in City territory" }
                        },
                        new()
                        {
                            DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter", Category = "District",
                            IsPositionable = true, IsAvailable = true, ProductionCost = 900f, ProductionCostExact = 900m,
                            EffectLines = new List<string> { "+3 Industry per adjacent Makers Quarter" },
                            ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                            {
                                new() { TileIndex = 14 * 76 + 14, Column = 14, Row = 14, TerritoryIndex = 10 }
                            },
                            ValidPlacementTilesTotalCount = 1
                        },
                        new()
                        {
                            DefinitionName = "Extension_NationalProject_SatelliteLaunch_Level1", LocalizedName = "Satellite Launch", Category = "NationalProject",
                            IsPositionable = true, IsAvailable = true, ProductionCost = 4500f, ProductionCostExact = 4500m,
                            ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                            {
                                new() { TileIndex = 14 * 76 + 14, Column = 14, Row = 14, TerritoryIndex = 10 }
                            },
                            ValidPlacementTilesTotalCount = 1
                        }
                    }
                }
            },
            Military = new MilitaryCompleteState
            {
                OwnArmies = new List<ArmyCompleteState>
                {
                    new()
                    {
                        ArmyGuid = 5001UL, OwnerEmpireIndex = seat, Column = 12, Row = 15, TileIndex = 15 * 76 + 12,
                        TerritoryIndex = 10, CombatStrength = 180f, CombatStrengthExact = 180m, MovementSpeed = 6f,
                        Units = new List<UnitCompleteState>
                        {
                            new() { UnitGuid = 6001UL, DefinitionName = "Unit_Era6_Tank", LocalizedName = "Tank", CombatStrength = 60f, HealthRatio = 1f, MovementRatio = 1f }
                        }
                    }
                },
                VisibleForeignArmies = new List<ArmyCompleteState>()
            },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = seat,
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = 0, OtherEmpireName = "Americans", OtherFactionName = "Civilization_Era6_Americans",
                        OtherEraIndex = 6, OtherIsAlive = true, IsFullyKnown = true, DiplomaticState = "Peace", IsAtWar = false,
                        CanLaunchNuclearStrike = true,
                        AvailableActions = new List<DiplomaticActionOptionDto>
                        {
                            new() { Action = "DeclareFormalWar", IsAvailable = true, CanAfford = true, InfluenceCostExact = 0m }
                        },
                        ExternalTrade = new()
                        {
                            Offers = new List<TradedResourceOfferDto>
                            {
                                new() { ResourceName = "Luxury02", ResourceType = "Resource_Luxury02", LocalizedName = "Incense", IsStrategic = false, AvailableCount = 2, AffordableCount = 2 }
                            }
                        }
                    }
                }
            },
            Map = new()
            {
                HexTilesIncluded = true,
                ExploredTileCount = 1200,
                VisibleTileCount = 450,
                ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new() { TerritoryIndex = 10, OwnerEmpireIndex = seat, SettlementGuid = 818UL, SettlementStatus = "City" }
                },
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new() { TileIndex = 14 * 76 + 12, Column = 12, Row = 14, TerritoryIndex = 10, VisibilityState = "LiveVisible", TerrainType = "Grassland" },
                    new() { TileIndex = 14 * 76 + 13, Column = 13, Row = 14, TerritoryIndex = 10, VisibilityState = "LiveVisible", TerrainType = "Grassland", DistrictName = "Modded_Cathedral_Altar" },
                    new() { TileIndex = 14 * 76 + 14, Column = 14, Row = 14, TerritoryIndex = 10, VisibilityState = "LiveVisible", TerrainType = "Grassland" }
                }
            },
            EventsAndNotifications = new EventsAndNotificationsState
            {
                HasPendingNarrativeChoice = true,
                NarrativeListComplete = true,
                PendingNarrativeEvents = new List<NarrativeEventDto>
                {
                    new()
                    {
                        EventGuid = 4401UL, DefinitionName = "NarrativeEvent_Test_01", Title = "Space Milestone",
                        ViewerEmpireIndex = seat, ObservedAtTurn = turn, ObservedLoadId = "r23_load_1", TriggerTurn = turn,
                        LocalizationArgs = new List<string>(),
                        Choices = new List<NarrativeChoiceDto>
                        {
                            new()
                            {
                                ChoiceIndex = 0, Title = "Launch", IsAvailable = true, FailureFlags = "None",
                                EffectLines = null, IdeologyEffectSummary = null,
                                Effects = new List<NarrativeEffectDto>
                                {
                                    new() { Kind = "SimulationEventEffect_ApplyStatus", DefinitionNames = new List<string> { "Status_Empire_SpaceRace" } }
                                }
                            }
                        }
                    }
                }
            }
        };
        return view;
    }

    public static void Register(Action<string, Action> run)
    {
        run("R23-P1-1: Live >=0.6.20 full prompt & all panels NEVER load LegacyMercuryDbTables (IsLegacyMercuryDbLoaded==false)", () =>
        {
            OfficialEnglishLocalization.ResetLegacyMercuryDbForTest();
            Assert(!OfficialEnglishLocalization.IsLegacyMercuryDbLoaded, "ResetLegacyMercuryDbForTest must clear loaded flag.");
            long accessesBefore = OfficialEnglishLocalization.LegacyMercuryDbAccessCount;

            var view = BuildLive0620Era6View();
            var manuals = new ManualRepository();

            string prompt = TurnPromptAssembler.Assemble(view, manuals).PromptMarkdown;
            Assert(prompt.Length > 500, "Live 0.6.20 prompt must render.");

            string[] tabs = { "empire", "economy", "cities", "civics", "religion", "wonders", "diplomacy", "military", "notifications", "rules" };
            foreach (string tab in tabs)
            {
                string rendered = EnginePanelInspector.InspectPanel(view, tab, null);
                Assert(!string.IsNullOrWhiteSpace(rendered), $"Panel {tab} must render non-empty text.");
            }
            string cityDetail = EnginePanelInspector.InspectPanel(view, "cities", "818");
            string dipCongress = EnginePanelInspector.InspectPanel(view, "diplomacy", "congress");
            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            string mapCity = LiveMapDatabase.ExecuteMapCity(view, "818", previewItem: "Extension_Base_Industry");
            string mapHex = LiveMapDatabase.ExecuteMapHex(view, 12, 14, null, null, 2);
            string textOnly = OfficialEnglishLocalization.ResolveOfficialLocalizationText("Extension_Base_Industry", 120) ?? string.Empty;
            _ = (cityDetail, dipCongress, airPanel, mapCity, mapHex, textOnly);

            Assert(!OfficialEnglishLocalization.IsLegacyMercuryDbLoaded &&
                   OfficialEnglishLocalization.LegacyMercuryDbAccessCount == accessesBefore,
                $"Rendering a live >=0.6.20 view across prompt, all panels, and map lenses MUST NEVER load LegacyMercuryDbTables " +
                $"(IsLoaded={OfficialEnglishLocalization.IsLegacyMercuryDbLoaded}, Delta={OfficialEnglishLocalization.LegacyMercuryDbAccessCount - accessesBefore}).");
        });

        run("R23-P1-2: EraProgress live gate, Civic populatedByBridge, LiveSocietyReadout, Physical Holy Site & Irreligion alignment", () =>
        {
            OfficialEnglishLocalization.ResetLegacyMercuryDbForTest();
            long accessesBefore = OfficialEnglishLocalization.LegacyMercuryDbAccessCount;

            var view = BuildLive0620Era6View();
            // Add a Wonder marked IsHolySite=true + ConstructibleType=ArtificialWonder (must NOT count as physical non-Wonder Holy Site!)
            view.Settlements[0].Districts.Add(new DistrictCompleteState
            {
                DistrictGuid = 9003UL, DefinitionName = "Extension_ArtificialWonder_AngkorWat",
                LocalizedName = "Angkor Wat", DistrictType = "Extension",
                IsHolySite = true, ConstructibleType = "ArtificialWonder",
                TileIndex = 14 * 76 + 11, Column = 11, Row = 14
            });
            view.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                EmpireIndex = 1, DefinitionName = "Modded_Active_Shrine", LocalizedName = "Sun Shrine",
                ConstructibleType = "HolySite", IsHolySite = true, IsArtificialWonder = false, Status = "InConstruction",
                TileIndex = 14 * 76 + 15, Cost = 600f, Invested = 100f
            });

            string relPanel = EnginePanelInspector.InspectPanel(view, "religion", null);
            Assert(relPanel.Contains("Physical Holy Site Districts", StringComparison.Ordinal) &&
                   relPanel.Contains("Grand Sanctuary", StringComparison.Ordinal) &&
                   relPanel.Contains("Sun Shrine", StringComparison.Ordinal) &&
                   !relPanel.Contains("Angkor Wat", StringComparison.Ordinal) &&
                   !relPanel.Contains("Extension_ArtificialWonder_AngkorWat", StringComparison.Ordinal),
                $"Religion panel must classify physical non-Wonder Holy Sites natively without counting Wonders:\n{relPanel}");

            // Drive Irreligion lock via EmpireMiscFlags (IsAtheist=true, without Civics_Religion06 enacted)
            view.Religion.IsAtheist = true;
            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository()).PromptMarkdown;
            Assert(prompt.Contains("State Atheism", StringComparison.Ordinal) &&
                   !prompt.Contains("Civics_Religion06", StringComparison.Ordinal),
                $"[L2.7] must describe native State Atheism lock without fabricating Civics_Religion06:\n{prompt}");

            string civPanel = EnginePanelInspector.InspectPanel(view, "civics", null);
            Assert(civPanel.Contains("Civics_Economy01_Choice01", StringComparison.Ordinal) &&
                   civPanel.Contains("+2 Food per Farmers Quarter", StringComparison.Ordinal) &&
                   civPanel.Contains("Civics_Economy01_Choice02", StringComparison.Ordinal) &&
                   civPanel.Contains("[inspect_definition(definitionType=\"civic\", definitionName=\"Civics_Economy01\", choiceName=\"Civics_Economy01_Choice02\")]", StringComparison.Ordinal),
                $"Civics panel must render live Bridge choices without legacy fallback on empty EffectLines:\n{civPanel}");

            string summary = LiveSocietyReadout.Summary(view.CultureAndCivics, detailed: false, liveView: true);
            Assert(summary.Contains("+5 Stability on Cities", StringComparison.Ordinal),
                $"LiveSocietyReadout must emit native section EffectLines:\n{summary}");

            // EraProgress live gate: NeedsPrehistoricTraitChoice event effect token is NOT passed to ExpandNarrativeEffectToken
            view.EraAndCulture.NeedsPrehistoricTraitChoice = true;
            view.EventsAndNotifications.PendingNarrativeEvents.Add(new NarrativeEventDto
            {
                EventGuid = 4402UL, DefinitionName = "NarrativeEvent_Prehistoric_01", Title = "Legacy Pick",
                ViewerEmpireIndex = view.Meta.EmpireIndex, ObservedAtTurn = view.Meta.Turn, ObservedLoadId = view.Meta.LoadId, TriggerTurn = view.Meta.Turn,
                LocalizationArgs = new List<string>(),
                Choices = new List<NarrativeChoiceDto>
                {
                    new()
                    {
                        ChoiceIndex = 0, Title = "Pick", IsAvailable = true, FailureFlags = "None",
                        EffectLines = null, IdeologyEffectSummary = null,
                        Effects = new List<NarrativeEffectDto>
                        {
                            new() { Kind = "SimulationEventEffect_AddEmpirePermanentFactionTrait", DefinitionNames = new List<string> { "FactionTrait_Era0_Storytellers" } }
                        }
                    }
                }
            });
            string eraLines = string.Join("\n", EraProgress.LegacyChoices(view, detailed: true));
            Assert(eraLines.Contains("FactionTrait_Era0_Storytellers", StringComparison.Ordinal) &&
                   eraLines.Contains("LegacyTrait", StringComparison.Ordinal),
                $"EraProgress live view must emit native legacy trait effect without loading LegacyMercuryDb:\n{eraLines}");

            Assert(!OfficialEnglishLocalization.IsLegacyMercuryDbLoaded &&
                   OfficialEnglishLocalization.LegacyMercuryDbAccessCount == accessesBefore,
                "Live >=0.6.20 society/religion/era rendering must not load LegacyMercuryDbTables.");
        });

        run("R23-P1-3: Native ExtractResource/IsWondrous/ExtractorResourceName replace Extension_Base_Strategic/Luxury prefix hardcoding on live views", () =>
        {
            var view = BuildLive0620Era6View();
            var city = view.Settlements[0];
            view.Technology.AllTechnologies.Add(new TechnologyNodeDto
            {
                DefinitionName = "Technology_Mod_Petrochem", LocalizedName = "Petrochemistry", EraIndex = 6, State = "Available",
                UnlockedConstructibles = new List<string> { "Mod_Derrick_Oil" }
            });
            var oilRes = view.Economy.Resources.First(r => r.Name == "Strategic05");
            oilRes.UnlockInfo = "TechnologyDefinition|Technology_Mod_Petrochem|";

            city.AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Mod_Derrick_Oil", LocalizedName = "Deep Oil Derrick", Category = "Extension",
                IsPositionable = true, IsAvailable = true, ExtractResource = true, IsWondrous = false,
                ExtractorResourceName = "Strategic05", ExtractorPoiConstraint = "Resource_Strategic05",
                ProductionCostExact = 750m
            });
            city.AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Mod_Grand_Silk_Works", LocalizedName = "Imperial Silk Works", Category = "Extension",
                IsPositionable = true, IsAvailable = true, ExtractResource = true, IsWondrous = true,
                ExtractorResourceName = "Luxury01", ProductionCostExact = 1600m,
                ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                {
                    new() { TileIndex = 14 * 76 + 14, Column = 14, Row = 14, TerritoryIndex = 10 }
                },
                ValidPlacementTilesTotalCount = 1
            });
            city.Districts.Add(new DistrictCompleteState
            {
                DistrictGuid = 9050UL, DefinitionName = "Mod_Derrick_Oil", LocalizedName = "Deep Oil Derrick",
                DistrictType = "Extension", ExtractResource = true, IsWondrous = false,
                ExtractorResourceName = "Strategic05", TileIndex = 14 * 76 + 14, Column = 14, Row = 14
            });
            city.DepositDevelopmentOptions.Add(new DepositDevelopmentOptionDto
            {
                TileIndex = 14 * 76 + 14, Column = 14, Row = 14, TerritoryIndex = 10,
                ResourceName = "Strategic05", LocalizedResourceName = "Oil",
                ExtractorDefinitionName = "Mod_Derrick_Oil", CanDevelopNow = false, AlreadyExtracted = true
            });

            var tech = PlayerUnlockFacts.Extractor(view, "Mod_Derrick_Oil", null);
            Assert(tech != null && tech.DefinitionName == "Technology_Mod_Petrochem",
                $"PlayerUnlockFacts.Extractor must resolve non-prefixed extractor via native ExtractorResourceName/DepositDevelopmentOptions (got {tech?.DefinitionName ?? "null"}).");

            string menu = EnginePanelInspector.InspectPanel(view, "cities", "818:districts");
            Assert(!menu.Contains("Mod_Derrick_Oil", StringComparison.Ordinal) &&
                   menu.Contains("Mod_Grand_Silk_Works", StringComparison.Ordinal) &&
                   !menu.Contains("previewItem=\"Mod_Grand_Silk_Works\"", StringComparison.Ordinal),
                $"City districts menu must suppress zero-site native extractor via ExtractResource=true and exclude native wondrous extractor from overbuild legend:\n{menu}");

            string hexLbl = LiveMapDatabase.FormatHexDistrictLabel(null, "Mod_Derrick_Oil", legacyForeign: false, district: city.Districts.Last());
            Assert(hexLbl.Contains("Oil", StringComparison.OrdinalIgnoreCase) || hexLbl.Contains("Extractor", StringComparison.OrdinalIgnoreCase),
                $"FormatHexDistrictLabel must resolve non-prefixed native extractor metadata cleanly (got '{hexLbl}').");
        });

        run("R23-P1-4: HumanTooltipCalculator.OnePerTerritory live gate & SocietyAvailability fail-closed null-view guard", () =>
        {
            var liveView = BuildLive0620Era6View();
            var legacyView = BuildLive0620Era6View();
            legacyView.Meta.BridgeVersion = "0.6.15";

            // Live 0.6.20 item with Unicity="Any" must NOT trigger legacy hardcoded OnePerTerritory list even for Extension_Base_Harbour
            var harbourLive = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Harbour", IsPositionable = true, Unicity = "Any"
            };
            Assert(!HumanTooltipCalculator.OnePerTerritory(harbourLive, liveView),
                "Live >=0.6.20 view with Unicity=Any must NOT fall back to legacy hardcoded IsOnePerTerritoryDistrict.");

            var customOnePerTerr = new AvailableConstructionDto
            {
                DefinitionName = "Mod_Unique_Outpost_Tower", IsPositionable = true, Unicity = "OnePerTerritory"
            };
            Assert(HumanTooltipCalculator.OnePerTerritory(customOnePerTerr, liveView),
                "Live >=0.6.20 view with native Unicity=OnePerTerritory must return true.");

            var harbourLegacy = new AvailableConstructionDto { DefinitionName = "Extension_Base_Harbour", IsPositionable = null, Unicity = null };
            Assert(HumanTooltipCalculator.OnePerTerritory(harbourLegacy, legacyView),
                "Legacy <0.6.20 archive with null Unicity/IsPositionable must retain legacy fallback.");

            // SocietyAvailability must fail closed on null view
            var civic = new CivicStateDto { DefinitionName = "Civics_Religion06", IsReversible = null };
            Assert(!ActionAvailabilityEvaluator.IsIrreversibleCivic(civic, null),
                "ActionAvailabilityEvaluator.IsIrreversibleCivic must fail closed (false) when view is null and IsReversible is null.");
            var emptyRel = new ReligionCompleteState { MaxTenetTierIndex = -1, Tenets = new List<TenetDto> { new() { TierIndex = 2 } } };
            Assert(ActionAvailabilityEvaluator.ResolveMaxTenetTier(emptyRel, null) == -1,
                "ActionAvailabilityEvaluator.ResolveMaxTenetTier must fail closed (-1) when view is null.");
            Assert(ActionAvailabilityEvaluator.ResolveTenetTierFollowerThreshold(emptyRel, 1, null) == -1,
                "ActionAvailabilityEvaluator.ResolveTenetTierFollowerThreshold must fail closed (-1) when view is null.");
        });

        run("R23-P2-1: IL-verified Pollution semantics — IsPollutionDisabled=true with active AtmospherePollutionTiers vs truly disabled", () =>
        {
            var activeAtmoView = BuildLive0620Era6View();
            activeAtmoView.Economy.PollutionEnabled = false;
            activeAtmoView.Economy.EmpirePollutionNet = 85f;
            activeAtmoView.Economy.EmpirePollutionNetExact = 85m;
            activeAtmoView.Economy.GlobalPollutionStock = 6400f;
            activeAtmoView.Economy.GlobalPollutionStockExact = 6400m;
            activeAtmoView.Economy.GlobalPollutionNet = 220f;
            activeAtmoView.Economy.GlobalPollutionNetExact = 220m;
            activeAtmoView.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = activeAtmoView.Meta.EmpireIndex,
                Turn = activeAtmoView.Meta.Turn,
                SandboxFrame = activeAtmoView.Meta.SandboxFrame,
                ClimateAndTimeline = new ClimateAndTimelineDto
                {
                    IsPollutionDisabled = true,
                    HasWorldPollutionStarted = true,
                    WorldAtmospherePollutionStockExact = 6400m,
                    WorldAtmospherePollutionNetExact = 220m,
                    AtmospherePollutionLevel = 1,
                    AtmospherePollutionLevelName = "Low Pollution",
                    NextAtmospherePollutionThresholdExact = 10000m,
                    TurnsToNextAtmosphereThresholdExact = 17m,
                    EndGamePollutionThresholdExact = 30000m,
                    AtmospherePollutionTiers = new List<AtmospherePollutionTierDto>
                    {
                        new() { Level = 0, LevelName = "None", ThresholdExact = 0m },
                        new() { Level = 1, LevelName = "Low Pollution", ThresholdExact = 5000m },
                        new() { Level = 2, LevelName = "High Pollution", ThresholdExact = 10000m }
                    }
                }
            };

            Assert(!EnginePanelInspector.IsPollutionDisabledInMatch(activeAtmoView),
                "IsPollutionDisabledInMatch must return false when seat-matched AtmospherePollutionTiers are active.");
            Assert(EnginePanelInspector.IsPollutionEndGameDisabledWithActiveAtmosphere(activeAtmoView),
                "IsPollutionEndGameDisabledWithActiveAtmosphere must return true when EndGame is disabled but atmosphere tiers are active.");

            string prompt = TurnPromptAssembler.Assemble(activeAtmoView, new ManualRepository()).PromptMarkdown;
            string econPanel = EnginePanelInspector.InspectPanel(activeAtmoView, "economy", null);
            string cityPanel = EnginePanelInspector.InspectPanel(activeAtmoView, "cities", "818");

            Assert(prompt.Contains("EndGame trigger DISABLED; Atmosphere tiers active", StringComparison.Ordinal) &&
                   !prompt.Contains("[DISABLED in this match]", StringComparison.Ordinal),
                $"[L2.3] must distinguish EndGame disabled from active Atmosphere tiers:\n{prompt}");
            Assert(econPanel.Contains("EndGame trigger DISABLED; Atmosphere tiers active", StringComparison.Ordinal) &&
                   econPanel.Contains("17", StringComparison.Ordinal),
                $"Economy panel must preserve active Atmosphere tiers & TurnsToNextAtmosphereThresholdExact (17):\n{econPanel}");
            Assert(cityPanel.Contains("Poll=", StringComparison.Ordinal) || cityPanel.Contains("Pollution", StringComparison.Ordinal),
                $"City panel must keep pollution deltas visible when atmosphere tiers are active:\n{cityPanel}");

            // Truly disabled match (no world pollution started, no atmosphere tiers)
            var disabledView = BuildLive0620Era6View();
            disabledView.Economy.PollutionEnabled = false;
            disabledView.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = disabledView.Meta.EmpireIndex,
                Turn = disabledView.Meta.Turn,
                SandboxFrame = disabledView.Meta.SandboxFrame,
                ClimateAndTimeline = new ClimateAndTimelineDto
                {
                    IsPollutionDisabled = true,
                    HasWorldPollutionStarted = false,
                    AtmospherePollutionTiers = new List<AtmospherePollutionTierDto>()
                }
            };
            Assert(EnginePanelInspector.IsPollutionDisabledInMatch(disabledView),
                "IsPollutionDisabledInMatch must stay true when no atmosphere tiers are active.");
        });

        run("R23-P3-1: [L2.9] Era 6 prompt budget — foreign sub-budget guarantees >=5 armies, spatial +N syncs exact count, all 3 majors fit", () =>
        {
            var view = BuildLive0620Era6View(seat: 1, turn: 420);
            view.Military.OwnArmies.Clear();
            for (int i = 0; i < 32; i++)
            {
                view.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 5000UL + (ulong)i, OwnerEmpireIndex = 1,
                    Column = 10 + (i % 16), Row = 12 + (i / 16), TileIndex = (12 + (i / 16)) * 76 + (10 + (i % 16)),
                    TerritoryIndex = 10, MovementSpeed = 6f, CombatStrength = 210f, CombatStrengthExact = 210m,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 6000UL + (ulong)i, DefinitionName = "Unit_Era6_Tank", LocalizedName = "Tank", CombatStrength = 70f, HealthRatio = 1f, MovementRatio = 0.8f }
                    }
                });
            }
            view.Military.VisibleForeignArmies.Clear();
            for (int i = 0; i < 27; i++)
            {
                bool hostileClose = i < 6;
                view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 8000UL + (ulong)i, OwnerEmpireIndex = hostileClose ? 0 : (i % 2 == 0 ? 2 : 3),
                    Column = hostileClose ? 14 + i : 50 + (i % 15), Row = hostileClose ? 13 : 28 + (i / 15),
                    TileIndex = (hostileClose ? 13 : 28) * 76 + (hostileClose ? 14 + i : 50),
                    TerritoryIndex = 20, CombatStrength = 190f + i, CombatStrengthExact = 190m + i, HealthRatio = 0.9f,
                    IsAtWarWithViewer = hostileClose, MinDistanceToOwnArmy = hostileClose ? 2 + i : 30 + i,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 8500UL + (ulong)i, DefinitionName = "Unit_Era6_LineInfantry", LocalizedName = "Riflemen", CombatStrength = 60f, HealthRatio = 0.9f }
                    }
                });
            }
            view.Military.VisibleForeignArmyCount = 27;
            view.Military.VisibleForeignArmiesTotalCount = 27;

            // 3 met major empires with rich verbose action lists
            view.Diplomacy.MajorRelations.Clear();
            foreach (var (idx, name, state, atWar) in new[] { (0, "Americans", "War", true), (2, "Egyptians", "Peace", false), (3, "Japanese", "Alliance", false) })
            {
                var rel = new MajorDiplomaticRelationDto
                {
                    OtherEmpireIndex = idx, OtherEmpireName = name, OtherFactionName = $"Civilization_Era6_{name}",
                    OtherEraIndex = 6, OtherIsAlive = true, IsFullyKnown = true, DiplomaticState = state, IsAtWar = atWar,
                    MyWarSupport = 75f, TheirWarSupport = 42f,
                    AvailableActions = new List<DiplomaticActionOptionDto>()
                };
                foreach (string act in new[] { "ProposeCulturalAgreement", "ProposeEconomicalAgreement", "ProposeInformationAgreement", "ProposeMilitaryAgreement", "ProposeResearchAgreement", "ProposeGift" })
                {
                    rel.AvailableActions.Add(new DiplomaticActionOptionDto
                    {
                        Action = act, IsAvailable = true, CanAfford = true, InfluenceCostExact = 0m,
                        DestinationAgreements = "OpenBorders, TradeAllResources, SharedMap, CulturalExchange, NonAggressionPact"
                    });
                }
                view.Diplomacy.MajorRelations.Add(rel);
            }

            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository()).PromptMarkdown;
            int shownForeignRows = Regex.Matches(prompt, @"targetId=""80\d\d""").Count;
            Assert(shownForeignRows >= 5,
                $"[L2.9] must guarantee at least 5 closest/hostile foreign armies even with 32 own & 27 foreign armies (shown={shownForeignRows}).");
            int expectedOmitted = 27 - shownForeignRows;
            Assert(prompt.Contains($"VisibleForeign=`27` (+{expectedOmitted} more in `view_panel(tab=\"military\")`)", StringComparison.Ordinal),
                $"Spatial summary +N more must match exact omitted count (27 - {shownForeignRows} = {expectedOmitted}):\n{prompt}");
            Assert(prompt.Contains("omitted: targetId=", StringComparison.Ordinal),
                "[L2.9] omitted foreign tail must list skipped targetIds.");
            Assert(prompt.Contains("Americans", StringComparison.Ordinal) &&
                   prompt.Contains("Egyptians", StringComparison.Ordinal) &&
                   prompt.Contains("Japanese", StringComparison.Ordinal),
                "[L2.9] compacted diplomacy options must fit all 3 met major empires cleanly.");
        });

        run("R23-P3-2: Era 6 starvation fixes across [L2.8], [L2.6], [L2.7], [L2.3], [L2.4], [L2.2]", () =>
        {
            var view = BuildLive0620Era6View(seat: 1, turn: 420);

            // [L2.8] 14 built wonders + unlocked SatelliteLaunch & SpaceRace projects
            view.WondersAndProjects.ArtificialWonders.Clear();
            for (int i = 1; i <= 14; i++)
            {
                view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
                {
                    DefinitionName = $"Extension_ArtificialWonder_W{i:D2}", LocalizedName = $"Ancient Wonder {i:D2}",
                    EraIndex = (i % 5) + 1, Status = "Built", ClaimedByEmpireIndex = i % 4,
                    EffectLines = new List<string> { $"+{i * 5} Stability and +{i * 2} Faith on all Cities in the empire" }
                });
            }
            view.WondersAndProjects.NationalProjectDefinitions.Add(new NationalProjectDefinitionDto
            {
                ViewerEmpireIndex = 1, Family = "NationalProjectFamily_SpaceRace",
                DefinitionName = "Extension_NationalProject_SpaceRace_Level1",
                NationalProjectLevel = 1, IsUnlocked = true, IsForbidden = false, HasNextProject = false,
                ProductionCostExact = 9000m, ExclusionRadius = 3
            });
            view.Settlements[0].AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Extension_NationalProject_SpaceRace_Level1", LocalizedName = "Space Race", Category = "NationalProject",
                IsPositionable = true, IsAvailable = true, ProductionCostExact = 9000m
            });

            // [L2.6] 16 enacted civics + 1 pending civic
            view.CultureAndCivics.Civics.Clear();
            for (int i = 1; i <= 16; i++)
            {
                view.CultureAndCivics.Civics.Add(new CivicStateDto
                {
                    DefinitionName = $"Civics_Enacted_{i:D2}", LocalizedName = $"Enacted Law {i:D2}",
                    Status = "Enacted", ActiveChoiceName = $"Civics_Enacted_{i:D2}_Choice01",
                    LocalizedActiveChoiceName = $"Adopted Policy {i:D2}",
                    Choices = new List<CivicChoiceDto>
                    {
                        new() { ChoiceIndex = 0, Name = $"Civics_Enacted_{i:D2}_Choice01", LocalizedName = $"Adopted Policy {i:D2}", EffectLines = new List<string> { "+10% Industry on Cities with over 20 Population and high Stability" } }
                    }
                });
            }
            view.CultureAndCivics.Civics.Add(new CivicStateDto
            {
                DefinitionName = "Civics_Pending_Nuclear", LocalizedName = "Nuclear Doctrine", Status = "Available",
                CanEnactNow = true,
                Choices = new List<CivicChoiceDto>
                {
                    new() { ChoiceIndex = 0, Name = "Civics_Pending_Nuclear_C1", LocalizedName = "Deterrence", EffectLines = new List<string> { "+10 War Support" } }
                }
            });

            // [L2.7] 5 adopted tenets with long descriptions
            view.Religion.Tenets.Clear();
            for (int i = 1; i <= 5; i++)
            {
                view.Religion.Tenets.Add(new TenetDto
                {
                    DefinitionName = $"Tenet_T{i}", LocalizedName = $"Tenet Alpha {i}", TierIndex = i, OwnerReligionIndex = 0,
                    EffectLines = new List<string> { $"+{i * 3} Science on Research Quarters, +{i * 2} Faith on Holy Sites, and +{i * 5} Stability on all Cities following this religion across your empire" }
                });
            }

            // [L2.3] Strategic resources + Merchant Int32 overflow
            view.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Strategic06", LocalizedName = "Aluminium", IsStrategic = true, HasAppeared = true, IsDiscovered = true, TotalAccessCount = 3, ProducedAccessCount = 3 });
            view.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Strategic07", LocalizedName = "Uranium", IsStrategic = true, HasAppeared = true, IsDiscovered = true, TotalAccessCount = 2, ProducedAccessCount = 2 });

            // [L2.4] Mild food deficit deadband (GrowthLoss = 0)
            var city = view.Settlements[0];
            city.GrowthNet = -3f;
            city.GrowthStock = 15f;
            city.GrowthLimit = 40f;
            city.LiveMeasures = new SettlementLiveMeasuresDto
            {
                GrowthGainOrLoss = 0f,
                GrowthGain = 0f,
                GrowthLoss = 0f
            };

            // [L2.2] 8 distinct StatusCategoryCanceled notices for Moscow
            for (int i = 0; i < 8; i++)
            {
                view.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
                {
                    NotificationId = 900 + i, ViewerEmpireIndex = 1, Turn = 420, FirstSeenTurn = 420, ObservedAtTurn = 420,
                    IsNewThisTurn = true, PayloadComplete = true,
                    DataType = "NotificationData_StatusCategoryCanceled", Category = "StatusCategoryCanceled", Channel = "City",
                    Summary = $"StatusCategoryCanceled [StatusName=Status_Ceremony_{i}, Settlement=Moscow]",
                    Fields = new Dictionary<string, string> { ["StatusName"] = $"Status_Ceremony_{i}", ["SettlementGuid"] = "818", ["SettlementName"] = "Moscow" }
                });
            }

            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository()).PromptMarkdown;

            int projIdx = prompt.IndexOf("NationalProjectFamily_SatelliteLaunch", StringComparison.Ordinal);
            int spaceIdx = prompt.IndexOf("NationalProjectFamily_SpaceRace", StringComparison.Ordinal);
            int builtIdx = prompt.IndexOf("Ancient Wonder 01", StringComparison.Ordinal);
            Assert(projIdx >= 0 && spaceIdx >= 0 && (builtIdx < 0 || projIdx < builtIdx),
                "[L2.8] must hoist SatelliteLaunch & SpaceRace National Projects ABOVE already-built Wonders.");

            int pendIdx = prompt.IndexOf("Civics_Pending_Nuclear", StringComparison.Ordinal);
            int enacIdx = prompt.IndexOf("Civics_Enacted_01", StringComparison.Ordinal);
            Assert(pendIdx >= 0 && (enacIdx < 0 || pendIdx < enacIdx),
                "[L2.6] must hoist unlocked/pending Civics ABOVE enacted Civics.");

            for (int i = 1; i <= 5; i++)
                Assert(prompt.Contains($"Tenet Alpha {i}", StringComparison.Ordinal),
                    $"[L2.7] Tenet Alpha {i} must survive as its own compact bullet.");

            int stratIdx = prompt.IndexOf("Strategic05", StringComparison.Ordinal);
            int starIdx = prompt.IndexOf("Era Star Categories", StringComparison.Ordinal);
            Assert(stratIdx >= 0 && prompt.Contains("Strategic06", StringComparison.Ordinal) && prompt.Contains("Strategic07", StringComparison.Ordinal) &&
                   (starIdx < 0 || stratIdx < starIdx),
                "[L2.3] must hoist Strategic Resources above Era Stars.");
            Assert(prompt.Contains("FixedPoint", StringComparison.Ordinal) || prompt.Contains("overflow", StringComparison.OrdinalIgnoreCase),
                "[L2.3] must annotate native FixedPoint Int32 wraparound on negative maxed Merchant star.");

            int deadbandHits = Regex.Matches(prompt, @"mild deficit below starvation curve").Count;
            Assert(deadbandHits <= 1,
                $"[L2.4] must not duplicate '(GrowthLoss=0: mild deficit below starvation curve ...)' back-to-back (hits={deadbandHits}).");

            int rawStatusCancelLines = Regex.Matches(prompt, @"Status canceled in Moscow \(id \d\)").Count;
            Assert(rawStatusCancelLines < 8 && prompt.Contains("StatusCategoryCanceled", StringComparison.Ordinal),
                $"[L2.2] must group repeated StatusCategoryCanceled notices by city (rawLines={rawStatusCancelLines}).");
        });

        run("R23-P4-A: diplomacy/congress dispatch, CanLaunchNuclearStrike directional clarity + vassal tribute, NationalProjects & AirProduction", () =>
        {
            var view = BuildLive0620Era6View();
            view.Diplomacy.InternationalCongress = new InternationalVoteStateDto
            {
                SnapshotKnown = true,
                ViewerEmpireIndex = 1,
                IsCivicVoteUnlocked = true,
                IsCrisisVoteUnlocked = true,
                ActiveCrisisVotesCount = 1
            };
            view.Diplomacy.VassalEmpireIndices = new List<int> { 2 };
            view.Diplomacy.LiegeTributeReceivedFromVassalsExact = 145.5m;

            string congressPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "congress");
            Assert(congressPanel.Contains("International Congress", StringComparison.OrdinalIgnoreCase),
                $"view_panel(diplomacy, congress) must dispatch directly to FormatInternationalCongressPanel:\n{congressPanel}");

            string dipPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            Assert(dipPanel.Contains("CanLaunchNuclearStrike=`True`", StringComparison.Ordinal) &&
                   dipPanel.Contains("YOU diplomatically permitted to strike them", StringComparison.Ordinal) &&
                   dipPanel.Contains("145.5", StringComparison.Ordinal),
                $"Diplomacy panel must preserve CanLaunchNuclearStrike=`True` with directional clarity and show non-zero vassal tribute:\n{dipPanel}");

            string wondersPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(!wondersPanel.Contains("No project history reported.", StringComparison.Ordinal) &&
                   wondersPanel.Contains("ProductionCost=4500", StringComparison.Ordinal) &&
                   wondersPanel.Contains("ExclusionRadius=2", StringComparison.Ordinal),
                $"Wonders/NationalProjects panel must emit ProductionCost/ExclusionRadius and never say 'No project history reported.' when definitions exist:\n{wondersPanel}");

            view.Settlements[0].AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Airfield", LocalizedName = "Aerodrome", Category = "Air",
                IsPositionable = true, IsAvailable = true, ValidPlacementTilesTotalCount = 0, ProductionCostExact = 1100m
            });
            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(airPanel.Contains("Aerodrome", StringComparison.Ordinal) &&
                   airPanel.Contains("Extension_Base_Airfield", StringComparison.Ordinal) &&
                   airPanel.Contains("Extension_Base_Airport", StringComparison.Ordinal) &&
                   airPanel.Contains("not tech-locked", StringComparison.Ordinal),
                $"Air panel must unify Aerodrome/Airfield/Airport terminology and distinguish 0 valid territory/tile sites from tech lock:\n{airPanel}");
        });

        run("R23-P4-B: Clean SAM/Infra truncation, MapDynamicInputs City vs Camp, MapCityLens New-copy prefix, SiegeWorks & Wonder shortfall", () =>
        {
            var view = BuildLive0620Era6View();

            var longInfraEffects = new List<string>
            {
                "+25% Air Defense Combat Strength on City; Intercepts incoming Air Strikes within 4 hexes; Reduces Nuclear Strike damage by 30%; Grants +10 Stability and +5 Fortification on every Garrison district in this City"
            };
            string? formatted = EnginePanelInspector.FormatCatalogItemDescription("Infrastructure_Era6_SAM", 120, longInfraEffects, allowLegacyDb: false);
            Assert(!string.IsNullOrWhiteSpace(formatted) &&
                   !formatted!.Contains("Interc...", StringComparison.Ordinal) &&
                   !formatted.Contains("Reduc...", StringComparison.Ordinal) &&
                   !formatted.Contains("Stabili...", StringComparison.Ordinal),
                $"SAM/Infrastructure description must truncate at clause/word boundary, never mid-word: '{formatted}'");

            var emptyTile = new DistrictPlacementOptionDto { TileIndex = 14 * 76 + 14, Column = 14, Row = 14, HasExactEngineBreakdown = false };
            string cityFallback = LiveMapDatabase.FormatPlacementBreakdown(emptyTile, 14, 14, false, view.Settlements[0]);
            Assert(!cityFallback.Contains("OutpostRelocationLoss", StringComparison.Ordinal) &&
                   cityFallback.Contains("Engine placement tooltip", StringComparison.Ordinal),
                $"City unavailable placement tooltip must NOT append OutpostRelocationLoss:\n{cityFallback}");

            var camp = new SettlementCompleteState { SettlementGuid = 999UL, Name = "Frontier", Status = "Camp" };
            string campFallback = LiveMapDatabase.FormatPlacementBreakdown(emptyTile, 14, 14, false, camp);
            Assert(campFallback.Contains("OutpostRelocationLoss", StringComparison.Ordinal),
                $"Camp unavailable placement tooltip should keep OutpostRelocationLoss note:\n{campFallback}");

            view.Settlements[0].ConstructionQueue.Insert(0, new QueuedConstructionDto
            {
                QueueIndex = 0, DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter",
                TargetTileIndex = 14 * 76 + 13, TargetColumn = 13, TargetRow = 14,
                ProductionCostExact = 900m, InvestedProductionExact = 550m
            });
            view.Settlements[0].ConstructionQueue[1].QueueIndex = 1;
            string mapCityPreview = LiveMapDatabase.ExecuteMapCity(view, "818", previewItem: "Extension_Base_Industry");
            Assert(mapCityPreview.Contains("New copy (0 Ind invested; excludes queued #0 remaining cost/buyout):", StringComparison.Ordinal),
                $"map_city preview with queued #0 copy must prefix with 'New copy (0 Ind invested; excludes queued #0 remaining cost/buyout):':\n{mapCityPreview}");

            view.Meta.EmpireInfo = new EmpireInfoExtraDto
            {
                AvailableSiegeUnits = new List<EmpireAvailableSiegeUnitDto>
                {
                    new() { UnitDefinitionName = "Unit_Siege_Howitzer", LocalizedName = "Howitzer", CostExact = 40m }
                }
            };
            string empireFacts = string.Join("\n", V065FollowupRenderFacts.BuildEmpireInfoExtraLines(view.Meta.EmpireInfo, compact: false, view: view));
            Assert(empireFacts.Contains("Howitzer(Cost=40 SiegeWorks)", StringComparison.Ordinal),
                $"AvailableSiegeUnits must label cost in SiegeWorks:\n{empireFacts}");

            string wondersPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository()).PromptMarkdown;
            Assert(wondersPanel.Contains("shortfall=1800", StringComparison.Ordinal) &&
                   prompt.Contains("shortfall=1800", StringComparison.Ordinal),
                $"Wonders panel & [L2.8] must display Claim threshold shortfall when stock (1400) < threshold (3200):\n{wondersPanel}");
        });

        run("R23-P4-C: ResourceReceipts aggregation/FrozenOutpostAccess, Peace WarScoreCost & non-Money AcceptDemands, ActionLocked suppression, Battle/SettlementIndex hygiene", () =>
        {
            var view = BuildLive0620Era6View();

            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 2949UL, Name = "Kazan", Status = "City", Column = 20, Row = 14, MainTerritoryIndex = 11 });
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 7313UL, Name = "Omsk", Status = "City", Column = 25, Row = 14, MainTerritoryIndex = 12 });
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 7275UL, Name = "Alamak", Status = "Camp", Column = 30, Row = 14, MainTerritoryIndex = 13 });
            var oil = view.Economy.Resources.First(r => r.Name == "Strategic05");
            oil.TotalAccessCount = 4;
            oil.Receipt = new ResourceReceiptDto
            {
                Cities = 4, Outposts = 0, Foreign = 0,
                AccessesFromCities = new List<SettlementResourceSourceDto>
                {
                    new() { SettlementGuid = 2949UL, Value = 1 },
                    new() { SettlementGuid = 2949UL, Value = 1 },
                    new() { SettlementGuid = 7313UL, Value = 1 },
                    new() { SettlementGuid = 7313UL, Value = 1 }
                },
                AccessesFromOutposts = new List<SettlementResourceSourceDto>
                {
                    new() { SettlementGuid = 7275UL, Value = 2, Frozen = true }
                }
            };
            string econPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econPanel.Contains("OwnTerrAccessUnits(AI)", StringComparison.Ordinal) &&
                   econPanel.Contains("FrozenOutpostAccess=`2` (excluded from active TotalAccess)", StringComparison.Ordinal) &&
                   econPanel.Contains("Cities=[2949:2, 7313:2]", StringComparison.Ordinal) &&
                   !econPanel.Contains("2949:1, 2949:1", StringComparison.Ordinal),
                $"Economy/ResourceReceipts must clarify OwnTerrAccessUnits(AI), emit FrozenOutpostAccess, and aggregate duplicate city IDs:\n{econPanel}");

            view.Diplomacy.Demands.Add(new DemandDto
            {
                Index = 0, InitiatorEmpireIndex = 0, TargetEmpireIndex = 1,
                GrievanceType = "Oppressors", Status = "Valid", TargetGainType = "Territory", TargetTerritoryIndex = 10, TurnCreated = 350
            });
            var rel0 = view.Diplomacy.MajorRelations[0];
            rel0.AvailableActions.Add(new DiplomaticActionOptionDto
            {
                Action = "AcceptDemands", IsAvailable = true, CanAfford = true, InfluenceCostExact = 0m
            });
            string dipPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "0");
            Assert(dipPanel.Contains("WarScoreCost=`N/A (Peace)`", StringComparison.Ordinal) &&
                   !dipPanel.Contains("`AcceptDemands`(Money=unknown", StringComparison.Ordinal),
                $"Peace demand must show WarScoreCost=`N/A (Peace)` and non-Money AcceptDemands must omit Money=unknown:\n{dipPanel}");

            view.Diplomacy.Demands[0].TargetGainType = "Money";
            view.Diplomacy.Demands[0].MoneyValueExact = 500m;
            string moneyClause = EnginePanelInspector.FormatDiplomaticMoneyClause(rel0.AvailableActions.Last(), rel0, view: view);
            Assert(moneyClause.Contains("Money=unknown", StringComparison.Ordinal),
                $"Money-term AcceptDemands must keep Money=unknown when exact money cost is unset (got '{moneyClause}').");

            var city = view.Settlements[0];
            city.SettlementActionSummaries.Add(new SettlementActionSummaryDto
            {
                OperationName = "buy_territory", CanDoNow = false, IsAvailable = false,
                FailureFlags = "ActionLocked", CostExact = 0m, CurrencyType = "Money"
            });
            city.PurchasableTerritories.Add(new BuyTerritoryOptionDto { TerritoryIndex = 41, TargetEmpireIndex = 0, CanBuyNow = false, FailureFlags = "ActionLocked", CostExact = 0m });
            city.PurchasableTerritories.Add(new BuyTerritoryOptionDto { TerritoryIndex = 42, TargetEmpireIndex = 0, CanBuyNow = true, FailureFlags = "None", CostExact = 2400m });
            city.ProcessionAction = new SettlementActionDto { ActionName = "Procession", IsAvailable = false, FailureFlags = "ActionLocked", Cost = 200f, CurrencyType = "Money" };
            string cityPanel = EnginePanelInspector.InspectPanel(view, "cities", "818");
            Assert(cityPanel.Contains("buy_territory=LOCKED(`ActionLocked`, price unevaluated while ActionLocked)", StringComparison.Ordinal) &&
                   cityPanel.Contains("Terr#41(Owner=E0, price unevaluated while ActionLocked, CanBuy=False", StringComparison.Ordinal) &&
                   cityPanel.Contains("procession[`ActionLocked`, price unevaluated while ActionLocked", StringComparison.Ordinal),
                $"ActionLocked must suppress unevaluated Cost across city_admin summary, mixed PurchasableTerritories, and Procession:\n{cityPanel}");

            var battle = new BattleCompleteState
            {
                BattleGuid = 47366UL, BattleType = "", BattleState = "PreBattle", IsFinished = false,
                AttackerEmpireIndex = 0, DefenderEmpireIndex = 2, BattleColumn = 22, BattleRow = 18
            };
            for (int i = 0; i < 6; i++)
            {
                battle.Reinforcements.Add(new BattleReinforcementDto
                {
                    ArmyGuid = 9100UL + (ulong)i, EmpireIndex = 1, OwnCandidate = true,
                    IsVisibleToViewer = true, CanJoinHere = null, DestinationTileIndex = -1
                });
            }
            view.Military.ActiveBattles.Add(battle);
            string milPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(milPanel.Contains("Type=`Unknown`", StringComparison.Ordinal) &&
                   !milPanel.Contains("Type=``", StringComparison.Ordinal) &&
                   milPanel.Contains("6 non-joining own armies (`DirectJoin=Unknown`)", StringComparison.Ordinal),
                $"Unconfirmed visible battle must render Type=`Unknown` and compact >=5 non-joining own armies:\n{milPanel}");

            string citiesIdx = EnginePanelInspector.SettlementIndex(view);
            Assert(citiesIdx.Contains("Avoid targetId=\"full\" across 4 settlements", StringComparison.Ordinal),
                $"SettlementIndex must steer away from targetId=\"full\" when settlementCount >= 4:\n{citiesIdx}");
        });
    }
}
