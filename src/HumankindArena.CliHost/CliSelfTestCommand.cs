using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

internal static partial class Program
{
    private static async Task<int> CmdSelfTestAsync(string[] opts)
    {
        string? outPath = null;
        for (int i = 0; i < opts.Length - 1; i++)
        {
            if (opts[i] == "--out")
            {
                outPath = opts[i + 1];
            }
        }
        EmpireCompleteHumanView view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.9",
                GameId = "selftest-match-001",
                Turn = 68,
                SandboxFrame = 1420,
                SandboxStateName = "SandboxState_TurnInProgress",
                GameSpeedMultiplier = 1f,
                WorldWidth = 100,
                WorldHeight = 60,
                WorldWrap = true,
                EmpireIndex = 0,
                EmpireGuid = 10001uL,
                EmpireName = "Alpha Republic",
                PersonaName = "Strategist-Alpha",
                IsAlive = true,
                IsControlledByHuman = false,
                IsReady = false,
                IsLockedByMandatories = true,
                IsInBattle = true,
                OwnFame = 1840f,
                OwnFameRank = 2,
                FameGainBonus = 0.1f,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new FameStandingDto
                    {
                        EmpireIndex = 1,
                        EmpireName = "Iron Imperium",
                        CurrentFactionName = "Faction_Era2_Romans",
                        EraIndex = 2,
                        Fame = 2010f,
                        Rank = 1,
                        IsAlive = true,
                        IsSelf = false
                    },
                    new FameStandingDto
                    {
                        EmpireIndex = 0,
                        EmpireName = "Alpha Republic",
                        CurrentFactionName = "Faction_Era2_Greeks",
                        EraIndex = 2,
                        Fame = 1840f,
                        Rank = 2,
                        IsAlive = true,
                        IsSelf = true
                    },
                    new FameStandingDto
                    {
                        EmpireIndex = 2,
                        EmpireName = "Verdant League",
                        CurrentFactionName = "Faction_Era2_Carthaginians",
                        EraIndex = 2,
                        Fame = 1520f,
                        Rank = 3,
                        IsAlive = true,
                        IsSelf = false
                    }
                },
                MandatoryTurnBlockers = new List<MandatoryBlockerDto>
                {
                    new MandatoryBlockerDto
                    {
                        Category = "NarrativeEvent",
                        ReferenceId = "900011",
                        Description = "Pending narrative event requires a decision."
                    },
                    new MandatoryBlockerDto
                    {
                        Category = "ActiveBattle",
                        ReferenceId = "770042",
                        Description = "Active battle (Confirmation) involving empire 0."
                    }
                },
                // Batch 2 (P0-B) fixture: engine end-game rules (activation switches, not progress) and the
                // viewer-empire blocked-action flags surface. Read-only; the self-test only renders the prompt.
                EndGame = new EndGameStatusDto
                {
                    DefinitionName = "EndGameDefinition_LastHumanStanding",
                    ActiveDefinitionName = "EndGameDefinition_LastHumanStanding",
                    EndGameStatus = "NotEnded",
                    TurnLimit = 300,
                    Conditions = new List<EndGameConditionDto>
                    {
                        new EndGameConditionDto
                        {
                            DefinitionName = "EndGameCondition_LastHumanStanding",
                            TypeName = "LastHumanStanding",
                            IsEnabled = true
                        },
                        new EndGameConditionDto
                        {
                            DefinitionName = "EndGameCondition_Pollution",
                            TypeName = "Pollution",
                            IsEnabled = true,
                            ValueThreshold = 250f,
                            ThresholdType = "Pollution"
                        }
                    },
                    LastHumanStanding = new LastHumanStandingProgressDto
                    {
                        SovereignMajorEmpireCount = 2,
                        TotalMajorEmpireCount = 3,
                        VassalizedEmpireIndices = new List<int> { 2 },
                        PollutionTriggerEnabled = true,
                        GlobalPollutionStock = 180f,
                        GlobalPollutionThreshold = 250f
                    }
                },
                BlockedEmpireActions = new List<BlockedEmpireActionDto>
                {
                    new BlockedEmpireActionDto
                    {
                        ActionTypeName = "BuyNeighbourSettlementWithMoney",
                        FailureFlags = "ActionNotUnlocked"
                    }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 2,
                CurrentEraName = "Era2_Classical",
                CurrentFactionName = "Faction_Era2_Greeks",
                CurrentFactionLocalizedName = "Greeks",
                AffinityOrientation = "Scientist",
                EraStarsEarned = 5,
                EraStarsRequired = 7,
                IsNextEraUnlocked = false,
                CulturalEraStarFameMultiplier = 1.5f,
                LegacyTraitNames = new List<string> { "Legacy_Era1_Egyptians", "Legacy_Era2_Greeks" },
                EraStars = new List<EraStarDto>
                {
                    new EraStarDto
                    {
                        DefinitionName = "EraStar_Scientist",
                        Orientation = "Scientist",
                        UnlockedLevel = 2,
                        MaxLevel = 3,
                        CurrentScore = 7f,
                        NextThreshold = 9f,
                        FameReward = 300f
                    },
                    new EraStarDto
                    {
                        DefinitionName = "EraStar_Builder",
                        Orientation = "Builder",
                        UnlockedLevel = 2,
                        MaxLevel = 3,
                        CurrentScore = 11f,
                        NextThreshold = 15f,
                        FameReward = 200f
                    },
                    new EraStarDto
                    {
                        DefinitionName = "EraStar_Agrarian",
                        Orientation = "Farmer",
                        UnlockedLevel = 1,
                        MaxLevel = 3,
                        CurrentScore = 18f,
                        NextThreshold = 26f,
                        FameReward = 150f
                    },
                    new EraStarDto
                    {
                        DefinitionName = "EraStar_Expansionist",
                        Orientation = "Expansionist",
                        UnlockedLevel = 0,
                        MaxLevel = 3,
                        CurrentScore = 4f,
                        NextThreshold = 6f,
                        FameReward = 100f
                    }
                },
                // Batch 3 (P1) fixture: consolidated pending next-Era culture choice (chosen, NOT confirmed).
                // Legacy HasChosenNextFaction/IsNextFactionConfirmed are kept in sync exactly like the Bridge
                // extractor does, so the [L2.1] hard lock + cultures panel state machine are exercised offline.
                HasChosenNextFaction = true,
                NextFactionName = "Faction_Era3_Medieval",
                IsNextFactionConfirmed = false,
                NextFactionChoice = new NextFactionChoiceDto
                {
                    NextFactionName = "Faction_Era3_Medieval",
                    NextFactionDisplayName = "Medieval Culture",
                    IsChosen = true,
                    IsConfirmed = false,
                    CanConfirm = true,
                    CanCancel = true,
                    PendingSinceTurn = 68
                }
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 485f,
                MoneyNet = 42.5f,
                UnitCollectionUpkeep = 24f,
                InfluenceStock = 310f,
                InfluenceNet = 36f,
                CulturalInfluenceCityCapUpkeep = 0f,
                ResearchNet = 94f,
                SwayStock = 15f,
                Stability = 74f,
                CityCap = 3,
                CityCountingTowardCap = 2,
                CanAttachCamps = true,
                TotalCitiesPopulation = 21,
                TotalArmiesPopulation = 6,
                Resources = new List<EmpireResourceStateDto>
                {
                    new EmpireResourceStateDto
                    {
                        Name = "Resource_Copper",
                        IsStrategic = true,
                        IsDiscovered = true,
                        IsExtractionUnlocked = true,
                        TotalAccessCount = 2f,
                        DepositsInOwnTerritories = 2,
                        ExtractedInOwnTerritories = 2
                    },
                    new EmpireResourceStateDto
                    {
                        Name = "Resource_Iron",
                        IsStrategic = true,
                        IsDiscovered = true,
                        IsExtractionUnlocked = true,
                        TotalAccessCount = 1f,
                        DepositsInOwnTerritories = 2,
                        ExtractedInOwnTerritories = 1
                    },
                    new EmpireResourceStateDto
                    {
                        Name = "Resource_Silk",
                        IsStrategic = false,
                        IsDiscovered = true,
                        IsExtractionUnlocked = true,
                        TotalAccessCount = 2f,
                        DepositsInOwnTerritories = 1,
                        ExtractedInOwnTerritories = 1,
                        BuyableAccesses = 1
                    }
                }
            },
            Settlements = new List<SettlementCompleteState>
            {
                new SettlementCompleteState
                {
                    SettlementGuid = 500101uL,
                    Name = "Athens",
                    Status = "City",
                    IsCapital = true,
                    IsAbleToProduce = true,
                    MainTerritoryIndex = 12,
                    AttachedTerritoryIndices = new List<int> { 12, 14 },
                    FoodProduced = 52f,
                    GrowthNet = 14f,
                    Population = 13f,
                    PopulationLimit = 18f,
                    StabilityCurrent = 78f,
                    StabilityTarget = 82f,
                    CurrentPublicOrderState = "Settled",
                    Yields = new FimsDto
                    {
                        Food = 52f,
                        Industry = 68f,
                        Money = 34f,
                        Science = 62f,
                        Faith = 12f,
                        Stability = 78f
                    },
                    Workplaces = new List<WorkplaceSlotDto>
                    {
                        new WorkplaceSlotDto
                        {
                            WorkplaceType = "Food",
                            AssignedPopulation = 3f,
                            MaxSlots = 5f,
                            GainPerPopulation = 6f
                        },
                        new WorkplaceSlotDto
                        {
                            WorkplaceType = "Industry",
                            AssignedPopulation = 4f,
                            MaxSlots = 5f,
                            GainPerPopulation = 7f
                        },
                        new WorkplaceSlotDto
                        {
                            WorkplaceType = "Money",
                            AssignedPopulation = 2f,
                            MaxSlots = 4f,
                            GainPerPopulation = 6f
                        },
                        new WorkplaceSlotDto
                        {
                            WorkplaceType = "Science",
                            AssignedPopulation = 4f,
                            MaxSlots = 5f,
                            GainPerPopulation = 8f
                        }
                    },
                    AttachableTerritories = new List<AttachableTerritoryDto>
                    {
                        new AttachableTerritoryDto
                        {
                            TerritoryIndex = 19,
                            AttachCost = 180f,
                            CanAttachNow = true,
                            FailureFlags = "None"
                        }
                    },
                    ConstructionQueue = new List<QueuedConstructionDto>
                    {
                        new QueuedConstructionDto
                        {
                            QueueIndex = 0,
                            DefinitionName = "District_Era2_Greeks_Amphitheatron",
                            ProductionCost = 240f,
                            InvestedProduction = 160f,
                            TurnsRemainingEstimate = 2f,
                            BuyoutMoneyCost = 290f
                        }
                    },
                    // Batch 2 (P0-B) fixture: real assignment policy, 13-op city_admin summaries and per-deposit
                    // develop_deposit diagnostics (READY / LOCKED / ALREADY), rendered by [L2.4] / view_panel(cities).
                    PopulationAssignmentPolicyName = "PopulationAssignmentPolicy_Balanced",
                    WorkplacePriorityOrder = new List<string> { "Food", "Industry", "Science", "Money" },
                    SettlementActionSummaries = new()
                    {
                        new() { OperationName = "procession", ActionName = "SettlementProcession", CanDoNow = true, IsAvailable = true, MoneyCost = 60f, CurrencyType = "Money" },
                        new() { OperationName = "inquisition", ActionName = "InquisitionOnSettlement", CanDoNow = false, FailureFlags = "ActionNotReady", RemainingCooldown = 2, CooldownDuration = 3 },
                        new() { OperationName = "buy_territory", ActionName = "BuyNeighbourSettlementWithMoney", CanDoNow = false, FailureFlags = "ActionLocked" },
                        new() { OperationName = "policy", ActionName = "SetAssignmentPolicy", CanDoNow = false, ItemName = "PopulationAssignmentPolicy_Balanced" },
                        new() { OperationName = "revolution", ActionName = "ChangeRevolutionState", CanDoNow = false, IsToggledOn = false }
                    },
                    DepositDevelopmentOptions = new()
                    {
                        new() { DepositIndex = 17, TileIndex = 14 * 100 + 55, Column = 55, Row = 14, TerritoryIndex = 12, ResourceName = "Resource17", NormalizedResourceId = "Strategic03", LocalizedResourceName = "Saltpeter", IsStrategic = true, ExtractorDefinitionName = "Extension_Base_Strategic03", ExtractionUnlocked = true, IsInSettlementCatalog = true, IsAvailable = true, CanDevelopNow = true, InfluenceInstantCost = 40f, InfluenceBuyoutCost = 70f, InfluenceTotalCost = 110f, RecommendedAction = "develop_deposit(x=55,y=14)" },
                        new() { DepositIndex = 21, TileIndex = 14 * 100 + 61, Column = 61, Row = 14, TerritoryIndex = 12, ResourceName = "Resource21", NormalizedResourceId = "Luxury21", LocalizedResourceName = "Incense", ExtractorDefinitionName = "Extension_Base_Luxury", IsInSettlementCatalog = true, CanDevelopNow = false, BlockReason = "TechLocked", FullFailureFlags = "MissingTechnology", FailureFlags = "MissingTechnology", RecommendedAction = "research Technology_Era1_01" }
                    },
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new()
                        {
                            DefinitionName = "District_MakersQuarter", Category = "District", IsAvailable = true, ProductionCost = 195f,
                            FailureFlags = "None", FullFailureFlags = "ActionLocked|MissingTechnology", MinimalPopulation = 3,
                            CanBeBoughtOutWithInfluence = true, CanBeBoughtOutWithMoney = true, CanAffordInfluenceBuyout = true,
                            InfluenceInstantCost = 30f, InfluenceBuyoutCost = 55f, InfluenceTotalCost = 85f,
                            ValidPlacementTilesTotalCount = 2, ValidPlacementTilesLimit = -1, ValidPlacementTileOrder = "EngineTerritoryOrder",
                            RequiredResources = new() { new() { ResourceName = "Iron", ResourceDefinitionName = "Resource03", IsStrategic = true, MinimalLevelAccess = 1f, OptimalLevelAccess = 2f } },
                            ValidPlacementTiles = new()
                            {
                                new() { TileIndex = 1455, Column = 55, Row = 14, TerritoryIndex = 12, FimsTier = 2, BuildTime = 2f, BonusResource = "Resource03", RawTileFims = new FimsDto { Industry = 14f } },
                                new() { TileIndex = 1456, Column = 56, Row = 14, TerritoryIndex = 12, RawTileFims = new FimsDto { Industry = 11f } }
                            }
                        },
                        new AvailableConstructionDto
                        {
                            DefinitionName = "Unit_Era2_Greeks_Hoplite",
                            Category = "Unit",
                            IsAvailable = true,
                            ProductionCost = 160f
                        }
                    },
                    // Batch 3 (P1) fixture: viewer-own persistent spawn slots + engine-offered candidate pins
                    // (rendered by view_panel(cities); old-Bridge snapshots leave these defaults fail-closed).
                    UnitSpawnSlots = new List<UnitSpawnSlotDto>
                    {
                        new() { UnitSpawnType = "Land", HasSpawnPoint = true, TileIndex = 14 * 100 + 55, Column = 55, Row = 14, IsSelected = true, CanSelectNow = true, IsValidForSelection = true, HasAvailableUnitToBuild = true },
                        new() { UnitSpawnType = "Maritime", HasSpawnPoint = false, TileIndex = -1, Column = -1, Row = -1, FailureFlags = "NoNavalSpawnPointAvailable" }
                    },
                    AvailableSpawns = new List<AvailableSpawnDto>
                    {
                        new() { TileIndex = 14 * 100 + 55, Column = 55, Row = 14, UnitSpawnType = "Land", FailureFlags = "None", IsSelected = true, CanSelectNow = true },
                        new() { TileIndex = 14 * 100 + 57, Column = 57, Row = 14, UnitSpawnType = "Land", FailureFlags = "None", CanSelectNow = true }
                    }
                },
                new SettlementCompleteState
                {
                    SettlementGuid = 500202uL,
                    Name = "Corinth Outpost",
                    Status = "Camp",
                    IsCapital = false,
                    IsAbleToProduce = false,
                    MainTerritoryIndex = 19,
                    FoodProduced = 14f,
                    GrowthNet = 6f,
                    Population = 2f,
                    PopulationLimit = 4f,
                    StabilityCurrent = 100f,
                    StabilityTarget = 100f,
                    CurrentPublicOrderState = "Ecstatic",
                    Yields = new FimsDto
                    {
                        Food = 14f,
                        Industry = 12f
                    },
                    EvolveCityAction = new SettlementActionDto
                    {
                        ActionName = "EvolveToCity",
                        IsAvailable = true,
                        Cost = 260f,
                        CurrencyType = "Influence",
                        FailureFlags = "None"
                    }
                }
            },
            Technology = new TechnologyCompleteState
            {
                CompletedCount = 14,
                AvailableCount = 5,
                ResearchNet = 94f,
                Queue = new List<QueuedTechnologyDto>
                {
                    new QueuedTechnologyDto
                    {
                        QueueIndex = 0,
                        DefinitionName = "Technology_Era2_Philosophy",
                        EraIndex = 2,
                        Cost = 380f,
                        InvestedScience = 210f,
                        TurnsRemainingEstimate = 2f
                    }
                },
                AllTechnologies = new()
                {
                    new() { DefinitionName = "Technology_Era2_OrganizedWarfare", EraIndex = 2, State = "Available", IsInQueue = false, Cost = 420f, ResearchCost = 420f, Prerequisites = new() { "Technology_Era2_Philosophy" } },
                    new() { DefinitionName = "Technology_Era2_ImperialPower", EraIndex = 2, State = "Available", IsInQueue = false, Cost = 460f, ResearchCost = 460f, UnlockedBy = new() { "BuyoutWithInfluence" }, UnlockedActions = new() { "ProposeTradeAgreement" } },
                    // Batch 2 (P0-B) fixture: engine prerequisite chain + reverse unlock map diagnostics.
                    new() { DefinitionName = "Technology_Era2_Philosophy", EraIndex = 2, State = "LockedByEra", Cost = 380f, ResearchCost = 380f, IsEraLocked = true },
                    new() { DefinitionName = "Technology_Era2_CodeOfLaws", EraIndex = 2, State = "LockedByTechnology", Cost = 390f, ResearchCost = 390f, IsPrerequisiteLocked = true, Prerequisites = new() { "Technology_Era2_Philosophy" } }
                }
            },
            CultureAndCivics = new CultureAndCivicsState
            {
                EnactCivicInfluenceCost = 150f,
                CanAffordEnactCivic = true,
                Civics = new List<CivicStateDto>
                {
                    new CivicStateDto
                    {
                        DefinitionName = "Civic_ArmyComposition",
                        Status = "Unlocked",
                        CanEnactNow = true,
                        Choices = new List<CivicChoiceDto>
                        {
                            new CivicChoiceDto
                            {
                                ChoiceIndex = 0,
                                Name = "Conscription",
                                IdeologicalShift = "Authority"
                            },
                            new CivicChoiceDto
                            {
                                ChoiceIndex = 1,
                                Name = "ProfessionalSoldiers",
                                IdeologicalShift = "Liberty"
                            }
                        }
                    }
                }
            },
            Religion = new ReligionCompleteState
            {
                StateReligionIndex = 0,
                StateReligionName = "Hellenic Polytheism",
                StateReligionHolySiteCount = 2,
                Tenets = new List<TenetDto>
                {
                    new TenetDto
                    {
                        DefinitionName = "Tenet_Tier2_SeekWisdom",
                        TierIndex = 2,
                        IsAvailable = true
                    }
                }
            },
            Map = new MapVisionState
            {
                TotalWorldTiles = 6000,
                ExploredTileCount = 1840,
                VisibleTileCount = 410,
                ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new TerritoryCompleteState
                    {
                        TerritoryIndex = 23,
                        Name = "Thrace",
                        OwnerEmpireIndex = -1,
                        AnyClaimableTile = true,
                        VisualCenterTileIndex = 1762,
                        VisualCenterColumn = 62,
                        VisualCenterRow = 17,
                        SettleInfluenceCost = 140f
                    }
                },
                VisibleCollectibles = new List<CuriosityDto>
                {
                    new CuriosityDto
                    {
                        CollectibleIndex = 41,
                        CollectibleType = "Curiosity_Science",
                        TileIndex = 1765,
                        Column = 65,
                        Row = 17,
                        TerritoryIndex = 23
                    }
                }
            },
            Military = new MilitaryCompleteState
            {
                TotalCombatStrength = 142f,
                ArmyMaximumSize = 4f,
                OwnArmyCount = 1,
                VisibleForeignArmyCount = 1,
                OwnArmies = new List<ArmyCompleteState>
                {
                    new ArmyCompleteState
                    {
                        ArmyGuid = 610011uL,
                        OwnerEmpireIndex = 0,
                        TileIndex = 1558,
                        Column = 58,
                        Row = 15,
                        TerritoryIndex = 14,
                        CombatStrength = 142f,
                        HealthRatio = 0.95f,
                        State = "InBattle",
                        ViewerBattleSlot = 0,
                        CanUpgradeAnyNow = true,
                        UpgradeReadyUnitCount = 2,
                        UpgradeCandidateUnitCount = 2,
                        UpgradeTotalCost = 240f,
                        UpgradeFailureFlags = "None",
                        HealFailureFlags = "ArmyInBattle",
                        HasUpgradeRightHere = true,
                        Units = new List<UnitCompleteState>
                        {
                            new UnitCompleteState
                            {
                                UnitGuid = 620001uL,
                                DefinitionName = "Unit_Era2_Greeks_Hoplite",
                                CombatStrength = 38f,
                                HealthRatio = 1f,
                                MovementRatio = 0.5f,
                                HasUpgrade = true,
                                CanUpgradeNow = true,
                                UpgradeDefinitionName = "Unit_Era3_Greeks_Phalangite",
                                UpgradeCost = 120f
                            },
                            new UnitCompleteState
                            {
                                UnitGuid = 620002uL,
                                DefinitionName = "Unit_Era2_Greeks_Hoplite",
                                CombatStrength = 38f,
                                HealthRatio = 0.9f,
                                MovementRatio = 0.5f
                            }
                        }
                    }
                },
                VisibleForeignArmies = new List<ArmyCompleteState>
                {
                    new ArmyCompleteState
                    {
                        ArmyGuid = 690022uL,
                        OwnerEmpireIndex = 1,
                        TileIndex = 1559,
                        Column = 59,
                        Row = 15,
                        TerritoryIndex = 14,
                        CombatStrength = 118f,
                        HealthRatio = 0.88f,
                        Units = new List<UnitCompleteState>
                        {
                            new UnitCompleteState(),
                            new UnitCompleteState(),
                            new UnitCompleteState()
                        }
                    }
                },
                ActiveBattles = new List<BattleCompleteState>
                {
                    new BattleCompleteState
                    {
                        BattleGuid = 770042uL,
                        ViewerBattleSlot = 0,
                        BattleType = "Standard",
                        BattleState = "Confirmation",
                        IsFinished = false,
                        AttackerEmpireIndex = 1,
                        DefenderEmpireIndex = 0,
                        AttackerMainArmyGuid = 690022uL,
                        DefenderMainArmyGuid = 610011uL
                    }
                },
                // Batch 2 (P0-B) fixture: the viewer is the besieger here, so [L2.1] / view_panel(military) may
                // render the full siege surface (works/fatigue/flags) plus the siege_command routing hint.
                ActiveSieges = new()
                {
                    new() { SiegeGuid = 880001uL, BattleGuid = 770043uL, ViewerBattleSlot = 1, SettlementGuid = 500202uL, SettlementName = "Corinth Outpost", SiegeState = "Assault", TileIndex = 15 * 100 + 56, Column = 56, Row = 15, BesiegerEmpireIndex = 0, DefenderEmpireIndex = 1, OriginalOwnerEmpireIndex = 1, ViewerRole = "Besieger", SettlementFortification = 42f, SiegeWorksStock = 60f, SiegeWorksNet = 8f, SiegeWorksMax = 100f, CanLaunchAssault = true, SiegeEngineFailureFlags = "None", CurrentMilitiaCount = 2, MilitiaFatigueStock = 4f, MilitiaFatigueNet = -1f, MilitiaFatigueMax = 10f, BesiegersCombatStrength = 150f, DefendersCombatStrength = 70f, FortificationImprovementDefinitionName = "Improvement_Walls", FortificationLocalizedName = "Walls", IsVisibleToViewer = true, BesiegerArmyGuid = 610011uL, BesiegingArmyGuids = new() { 610011uL }, DefendingArmyGuids = new() { 690022uL } }
                }
            },
            Diplomacy = new DiplomacyCompleteState
            {
                NumberOfWars = 1,
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new MajorDiplomaticRelationDto
                    {
                        OtherEmpireIndex = 1,
                        OtherEmpireName = "Iron Imperium",
                        OtherFactionName = "Faction_Era2_Romans",
                        DiplomaticState = "War",
                        MyWarSupport = 68f,
                        TheirWarSupport = 41f,
                        MyWarScore = 35f,
                        ActiveAgreements = "None",
                        AvailableActions = new List<DiplomaticActionOptionDto>
                        {
                            new DiplomaticActionOptionDto
                            {
                                Action = "ProposeEndWarTreaty",
                                IsAvailable = true
                            }
                        }
                    },
                    new MajorDiplomaticRelationDto
                    {
                        OtherEmpireIndex = 2,
                        OtherEmpireName = "Verdant League",
                        OtherFactionName = "Faction_Era2_Carthaginians",
                        DiplomaticState = "Peace",
                        MyWarSupport = 48f,
                        TheirWarSupport = 44f,
                        ActiveAgreements = "Economical,Cultural",
                        AvailableActions = new List<DiplomaticActionOptionDto>
                        {
                            new DiplomaticActionOptionDto
                            {
                                Action = "ProposeAllianceTreaty",
                                IsAvailable = true
                            }
                        }
                    }
                },
                Grievances = new List<GrievanceDto>
                {
                    new GrievanceDto
                    {
                        Index = 0,
                        AggrievedEmpireIndex = 0,
                        OffenderEmpireIndex = 1,
                        GrievanceType = "BorderSkirmish",
                        Status = "Active",
                        RemainingTurns = 7
                    }
                },
                KnownMinorFactions = new List<MinorFactionRelationDto>
                {
                    new MinorFactionRelationDto
                    {
                        MinorEmpireIndex = 8,
                        Name = "Delphi",
                        Status = "Alive",
                        IsPeaceful = true,
                        RemainingLifeTurns = 24f,
                        MyPatronageStock = 65f,
                        TotalPatronage = 90f
                    }
                }
            },
            WondersAndProjects = new WondersAndProjectsState
            {
                WonderClaimInfluenceThreshold = 300f,
                ClaimAnyWonderFailures = "None",
                ArtificialWonders = new()
                {
                    // Batch 2 (P0-B) fixture: structured engine Fame/cost/placement (no hardcoded +100 guess).
                    new() { DefinitionName = "ArtificialWonder_ColossusOfRhodes", EraIndex = 2, Status = "Available", CanClaimNow = true, FameOnFirstCompletion = 250f, FameSource = "FirstOwnerAddFame", EngineProductionCost = 1200f, IsEngineProductionCostExact = true, ProductionCostSource = "EngineDefCost", WonderInfluenceThreshold = 300f, ValidPlacementSitesKnown = true, ValidPlacementSiteCount = 3, ValidPlacementCityCount = 1, RequiresCoastalWater = true, TerrainRequirementSummary = "CoastalWater/Lake", Column = 62, Row = 17 }
                },
                EmpireWideConstructions = new()
                {
                    new() { DefinitionName = "Extension_EmpireWide_SharedProject_Era2", LocalizedName = "Shared Project", ParticipationDefinitionName = "Participation_SharedProject_Era2", EmpireIndex = 0, TileIndex = 1558, Cost = 500f, InvestedResource = 250f, Invested = 250f, InvestedPercent = 0.5f, ProgressPercent = 50, ProductionGainPerTurn = 12f, RemainingTurns = -2, IsFrozen = true, FailureFlags = "None", Status = "InConstruction", ParticipatingSettlementGuids = new() { 500101uL } }
                },
                NationalProjects = new()
                {
                    new() { Guid = 990001uL, Family = "NationalProject_Forest", EmpireIndex = 0, Level = 2, TileIndex = 1558, IsPlacedOnTerrain = false, ExclusionRadius = 2, CurrentTileIndex = 1558, LastCompletionTileIndex = 1658, IterationCount = 1, PoolAllocationIndex = 0, EmpireWideConstructionPoolAllocationIndex = 0, IsOwnEmpire = true }
                }
            },
            EventsAndNotifications = new EventsAndNotificationsState
            {
                HasPendingNarrativeChoice = true,
                PendingNarrativeEvents = new List<NarrativeEventDto>
                {
                    new NarrativeEventDto
                    {
                        EventGuid = 900011uL,
                        DefinitionName = "NarrativeEvent_PhilosopherDispute",
                        Title = "Debate in the Agora",
                        Description = "Scholars request state patronage to formalize logic schools.",
                        Choices = new List<NarrativeChoiceDto>
                        {
                            new NarrativeChoiceDto
                            {
                                ChoiceIndex = 0,
                                Title = "Fund the Academy",
                                Description = "+10% Science, -100 Money",
                                IsAvailable = true
                            },
                            new NarrativeChoiceDto
                            {
                                ChoiceIndex = 1,
                                Title = "Enforce Tradition",
                                Description = "+10 Stability, +Tradition",
                                IsAvailable = true
                            }
                        }
                    }
                },
                RecentNotifications = new List<TurnNotificationDto>
                {
                    new TurnNotificationDto
                    {
                        NotificationId = 101,
                        Turn = 68,
                        Channel = "DomesticMilestone",
                        Category = "ConstructionComplete",
                        Priority = "Medium",
                        Status = "None",
                        Summary = "ConstructionComplete [Settlement=Athens, Constructible=District_ResearchQuarter]"
                    },
                    new TurnNotificationDto
                    {
                        NotificationId = 102,
                        Turn = 68,
                        Channel = "MilitaryAndStealth",
                        Category = "BattleStarted",
                        Priority = "High",
                        Status = "None",
                        Summary = "BattleStarted [BattleGUID=770042, Attacker=1, Defender=0]"
                    },
                    new TurnNotificationDto
                    {
                        NotificationId = 103,
                        Turn = 68,
                        Channel = "DiplomacyAndWorldNews",
                        Category = "GrievanceCreated",
                        Priority = "Medium",
                        Status = "None",
                        Summary = "GrievanceCreated [Offender=1, Type=BorderSkirmish]"
                    },
                    new TurnNotificationDto
                    {
                        NotificationId = 104,
                        Turn = 68,
                        Channel = "EconomyAndTrade",
                        Category = "TradeRouteEstablished",
                        Priority = "Low",
                        Status = "Read",
                        Summary = "TradeRouteEstablished [Partner=2, Resource=Resource_Silk]"
                    },
                    new TurnNotificationDto
                    {
                        NotificationId = 105,
                        Turn = 68,
                        Channel = "EcologyAndEndGame",
                        Category = "ForestRegrowth",
                        Priority = "Low",
                        Status = "Read",
                        Summary = "ForestRegrowth [Territory=12]"
                    }
                }
            },
            IncomingTelegrams = new List<DiplomaticTelegramDto>
            {
                new DiplomaticTelegramDto
                {
                    TelegramId = 12L,
                    Turn = 67,
                    SenderEmpireIndex = 2,
                    SenderEmpireName = "Verdant League",
                    RecipientEmpireIndex = 0,
                    IsPublicBroadcast = false,
                    Subject = "Joint Containment of Iron Imperium",
                    Message = "If you hold the river line at Territory 14, we can sign an Alliance next turn and cut off their Silk trade."
                }
            },
            MemoryScratchpad = new EmpireMemoryScratchpadDto
            {
                EmpireIndex = 0,
                UpdatedTurn = 67,
                StrategicGoals = "1) Earn 2 more Classical Era Stars (Scientist Lv3 + Builder Lv3) before advancing to Medieval.\n2) Hold Territory 14 against Iron Imperium and drain their War Support to 0.\n3) Claim Colossus of Rhodes once Influence reaches 300.",
                GrudgeAndPromiseLedger = "- Empire #1 (Iron Imperium): Surprise border raid at T64; currently at War.\n- Empire #2 (Verdant League): Reliable Silk trade partner; proposed Alliance on T67.",
                RecentTurnNotes = new List<string> { "[T66] Completed Research Quarter in Athens; Science net reached 94/t.", "[T67] Hoplite stack intercepted Iron Imperium vanguard at Territory 14." }
            }
        };
        ManualRepository repo = new ManualRepository();
        var (promptMd, breakdown) = TurnPromptAssembler.Assemble(view, repo);
        Console.WriteLine("[SELFTEST: 4-LAYER PROMPT ASSEMBLY] PASS");
        Console.WriteLine($"  Layer 1 (Core Charter + Tier 2 Pointers): ~{breakdown.Layer1CharterTokens} tokens");
        Console.WriteLine($"  Layer 2 (P0/P1/P2 Complete Human View):   ~{breakdown.Layer2StateAndFeedTokens} tokens");
        Console.WriteLine($"  Layer 3 (Diplomatic Telegrams + Notes):   ~{breakdown.Layer3DiplomacyAndNotesTokens} tokens");
        Console.WriteLine($"  Layer 4 (Scratchpad + Action Reference):  ~{breakdown.Layer4MemoryAndActionsTokens} tokens");
        Console.WriteLine($"  TOTAL: {breakdown.TotalChars:N0} chars (~{breakdown.TotalEstimatedTokens:N0} tokens)");
        Console.WriteLine("  Recommended Tier 2 Topics: " + string.Join(", ", breakdown.RecommendedTier2Topics));

        // Batch 3 (P1) fixture integration (offline): the new spawn-slot / pending-next-Era-culture facts must
        // flow through the prompt hard lock and the human-UI panels, and the inspect_definition DTOs must
        // round-trip with fail-closed defaults. No engine / Bridge call is involved.
        string batch3CitiesPanel = EnginePanelInspector.InspectPanel(view, "cities", null);
        string batch3CulturesPanel = EnginePanelInspector.InspectPanel(view, "cultures", null);
        bool batch3FixtureOk = batch3CitiesPanel.Contains("Unit Spawn Slots", StringComparison.Ordinal) &&
                               batch3CitiesPanel.Contains("[READY]", StringComparison.Ordinal) &&
                               batch3CitiesPanel.Contains("[SELECTED]", StringComparison.Ordinal) &&
                               batch3CulturesPanel.Contains("PENDING CONFIRMATION", StringComparison.Ordinal) &&
                               batch3CulturesPanel.Contains("culture_transition", StringComparison.Ordinal) &&
                               promptMd.Contains("Pending Culture Confirmation", StringComparison.Ordinal);
        if (!batch3FixtureOk)
        {
            Console.Error.WriteLine("[SELFTEST: BATCH3 SPAWN/CULTURE PANELS + DTO] FAIL");
            Console.Error.WriteLine("  cities panel spawn rows: " + batch3CitiesPanel.Contains("Unit Spawn Slots", StringComparison.Ordinal));
            Console.Error.WriteLine("  cultures panel pending:  " + batch3CulturesPanel.Contains("PENDING CONFIRMATION", StringComparison.Ordinal));
            Console.Error.WriteLine("  prompt culture lock:     " + promptMd.Contains("Pending Culture Confirmation", StringComparison.Ordinal));
            return 2;
        }
        DefinitionInspectionDto batch3Inspection = new DefinitionInspectionDto
        {
            Succeeded = true,
            Source = DefinitionInspectionCodes.SourceEngine,
            CacheStatus = "Hit",
            DefinitionType = DefinitionInspectionCodes.DefinitionTypeConstructible,
            DefinitionName = "Extension_FarmersQuarter",
            ViewerEmpireIndex = 0,
            Groups = new List<DefinitionEffectGroupDto>
            {
                new() { Context = "Definition", SimpleEffectLines = new List<string> { "+1 Food" } }
            }
        };
        string batch3InspectionJson = JsonSerializer.Serialize(batch3Inspection, JsonWriteOptions);
        DefinitionInspectionDto? batch3InspectionRoundTrip =
            JsonSerializer.Deserialize<DefinitionInspectionDto>(batch3InspectionJson, JsonReadOptions);
        DefinitionInspectionDto batch3InspectionDefault = new DefinitionInspectionDto();
        DefinitionInspectionRequestDto batch3InspectionRequest = new DefinitionInspectionRequestDto();
        bool batch3DtoOk = batch3InspectionRoundTrip != null &&
                           batch3InspectionRoundTrip.Succeeded &&
                           batch3InspectionRoundTrip.Groups.Count == 1 &&
                           !batch3InspectionDefault.Succeeded &&
                           batch3InspectionDefault.ViewerEmpireIndex == -1 &&
                           batch3InspectionDefault.Groups.Count == 0 &&
                           batch3InspectionRequest.DefinitionType.Length == 0 &&
                           batch3InspectionRequest.MaxLines == null &&
                           DefinitionInspectionCodes.IsKnownFailureReason(DefinitionInspectionCodes.FailureReasonTimedOut);
        if (!batch3DtoOk)
        {
            Console.Error.WriteLine("[SELFTEST: BATCH3 SPAWN/CULTURE PANELS + DTO] FAIL (definition-inspection DTO round-trip)");
            return 2;
        }
        Console.WriteLine($"[SELFTEST: BATCH3 SPAWN/CULTURE PANELS + DTO] PASS ({DefinitionInspectionCodes.AllFailureReasons.Count} canonical inspect reasons, {Encoding.UTF8.GetByteCount(batch3InspectionJson)} bytes JSON)");

        if (!string.IsNullOrEmpty(outPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
            await File.WriteAllTextAsync(outPath, promptMd, Encoding.UTF8);
            Console.WriteLine("Saved sample 4-layer prompt to " + outPath);
        }
        GameActionBatchRequest sampleBatch = new GameActionBatchRequest
        {
            ExpectedTurn = 68,
            Commands = new List<GameActionCommandDto>
            {
                new GameActionCommandDto
                {
                    ActionId = "a1",
                    ActionType = "choose_narrative_event",
                    Parameters = new Dictionary<string, string>
                    {
                        ["eventGuid"] = "900011",
                        ["choiceIndex"] = "0"
                    }
                },
                new GameActionCommandDto
                {
                    ActionId = "a2",
                    ActionType = "set_battle_ai_control",
                    Parameters = new Dictionary<string, string> { ["battleGuid"] = "770042", ["enabled"] = "true" }
                },
                new GameActionCommandDto
                {
                    ActionId = "a3",
                    ActionType = "enqueue_construction",
                    Parameters = new Dictionary<string, string>
                    {
                        ["settlementGuid"] = "500101",
                        ["constructibleName"] = "District_MakersQuarter",
                        ["tileIndex"] = "1455"
                    }
                },
                new GameActionCommandDto
                {
                    ActionId = "a4",
                    ActionType = "diplomatic_action",
                    Parameters = new Dictionary<string, string>
                    {
                        ["otherEmpireIndex"] = "2",
                        ["action"] = "ProposeAllianceTreaty"
                    }
                },
                new GameActionCommandDto
                {
                    ActionId = "a5",
                    ActionType = "send_diplomatic_telegram",
                    Parameters = new Dictionary<string, string>
                    {
                        ["recipientEmpireIndex"] = "2",
                        ["subject"] = "Alliance Accepted",
                        ["message"] = "Sending formal Alliance proposal now."
                    }
                },
                new GameActionCommandDto
                {
                    ActionId = "a6",
                    ActionType = "update_strategic_scratchpad",
                    Parameters = new Dictionary<string, string> { ["turnNote"] = "Delegated T68 river battle to AI commander and proposed Alliance to Empire #2." }
                },
                new GameActionCommandDto
                {
                    ActionId = "a7",
                    ActionType = "end_turn",
                    Parameters = new Dictionary<string, string>()
                }
            }
        };
        string json = JsonSerializer.Serialize(sampleBatch, JsonWriteOptions);
        GameActionBatchRequest? roundTripped = JsonSerializer.Deserialize<GameActionBatchRequest>(json, JsonReadOptions);
        if (roundTripped == null || roundTripped.Commands.Count != sampleBatch.Commands.Count || roundTripped.ExpectedTurn != 68)
        {
            Console.Error.WriteLine("[SELFTEST: ACTION CONTRACT ROUND-TRIP] FAIL");
            return 2;
        }
        Console.WriteLine($"[SELFTEST: ACTION CONTRACT ROUND-TRIP] PASS ({roundTripped.Commands.Count} commands, {Encoding.UTF8.GetByteCount(json)} bytes JSON)");
        return 0;
    }

}

