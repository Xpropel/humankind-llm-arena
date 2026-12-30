using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Batch 3 (P12) prompt-budget fixtures. All builders are deterministic in-memory DTO factories mirroring
/// the recon worst-case long game (turn 474, 5 Cities, 25-row queues, 68 Quarters / 76 Infrastructures per
/// City, 10 armies, 3 wars + an active siege, 10 wonders, Batch-2 legality rows, 40 pins / 25 chronicle
/// entries). No game engine, no Bridge plugin, no network; the only disk IO is an explicit temp run
/// directory used to prove the stored [L4] notebook is NOT deleted (callers clean it up).
/// </summary>
public static partial class ArchitectureUnitTests
{
    private const int Batch3LongGameTurn = 474;
    private const int Batch3PinnedMilestoneCount = 40;
    private const int Batch3ChronicleEntryCount = 25;

    /// <summary>Worst-case long-game synthetic view (identical structure for every viewer index).</summary>
    private static EmpireCompleteHumanView Batch3LongGameView(int empireIndex = 0)
    {
        var view = Batch2BaseView(empireIndex);
        view.Meta.Turn = Batch3LongGameTurn;
        view.Meta.WorldWidth = Batch3WorldWidth;
        view.Meta.WorldHeight = Batch3WorldHeight;
        view.Meta.WorldWrap = true;
        view.Meta.NumberOfMajorEmpires = 4;
        view.Meta.OwnFame = 18400f;
        view.Meta.OwnFameRank = 1;
        view.Meta.FameGainBonus = 0.15f;
        view.Meta.GlobalEndGameStatus = "NotEnded";
        view.Meta.IsLockedByMandatories = false;
        view.Meta.EndGame = new EndGameStatusDto
        {
            DefinitionName = "EndGameDefinition_TurnLimit",
            ActiveDefinitionName = "EndGameDefinition_TurnLimit",
            EndGameStatus = "NotEnded",
            TurnLimit = 600,
            Conditions =
            {
                new EndGameConditionDto { DefinitionName = "EndGameCondition_TurnLimit", TypeName = "TurnLimit", IsEnabled = true, TurnLimit = 600 },
                new EndGameConditionDto { DefinitionName = "EndGameCondition_Pollution", TypeName = "Pollution", IsEnabled = true, ValueThreshold = 250f, ThresholdType = "Pollution" }
            },
            LastHumanStanding = new LastHumanStandingProgressDto
            {
                SovereignMajorEmpireCount = 3,
                TotalMajorEmpireCount = 4,
                VassalizedEmpireIndices = new List<int> { 3 },
                PollutionTriggerEnabled = true,
                GlobalPollutionStock = 180f,
                GlobalPollutionThreshold = 250f
            }
        };
        view.Meta.BlockedEmpireActions = new List<BlockedEmpireActionDto>
        {
            new() { ActionTypeName = "BuyNeighbourSettlementWithMoney", FailureFlags = "ActionLocked" },
            new() { ActionTypeName = "ProposeAllianceTreaty", FailureFlags = "ActionProhibited" }
        };
        view.Meta.KnownFameStandings = new List<FameStandingDto>
        {
            new() { EmpireIndex = 0, EmpireName = "Empire0", CurrentFactionName = "Faction_Era4_A", EraIndex = 4, Fame = 18400f, Rank = 1, IsAlive = true, IsSelf = true },
            new() { EmpireIndex = 1, EmpireName = "Empire1", CurrentFactionName = "Faction_Era4_B", EraIndex = 4, Fame = 17100f, Rank = 2, IsAlive = true },
            new() { EmpireIndex = 2, EmpireName = "Empire2", CurrentFactionName = "Faction_Era3_C", EraIndex = 3, Fame = 12900f, Rank = 3, IsAlive = true },
            new() { EmpireIndex = 3, EmpireName = "Empire3", CurrentFactionName = "Faction_Era3_D", EraIndex = 3, Fame = 8800f, Rank = 4, IsAlive = false }
        };

        view.EraAndCulture = new EraAndCultureState
        {
            CurrentEraIndex = 4,
            CurrentEraName = "Era4_Industrial",
            CurrentFactionName = "Faction_Era4_A",
            CurrentFactionLocalizedName = "Industrial Culture A",
            AffinityOrientation = "Scientist",
            EraStarsEarned = 18,
            EraStarsRequired = 21,
            IsNextEraUnlocked = false,
            CulturalEraStarFameMultiplier = 1.5f,
            LegacyTraitNames = new List<string> { "Legacy_Era1_01", "Legacy_Era2_02", "Legacy_Era3_03" },
            EraStars = new List<EraStarDto>
            {
                new() { DefinitionName = "EraStar_Scientist", Orientation = "Scientist", UnlockedLevel = 2, MaxLevel = 3, CurrentScore = 7f, NextThreshold = 9f, FameReward = 300f },
                new() { DefinitionName = "EraStar_Builder", Orientation = "Builder", UnlockedLevel = 2, MaxLevel = 3, CurrentScore = 11f, NextThreshold = 15f, FameReward = 200f },
                new() { DefinitionName = "EraStar_Agrarian", Orientation = "Farmer", UnlockedLevel = 1, MaxLevel = 3, CurrentScore = 18f, NextThreshold = 26f, FameReward = 150f },
                new() { DefinitionName = "EraStar_Expansionist", Orientation = "Expansionist", UnlockedLevel = 0, MaxLevel = 3, CurrentScore = 4f, NextThreshold = 6f, FameReward = 100f }
            },
            NextEraCultureOptions = new List<NextCultureOptionDto>
            {
                new() { FactionName = "Culture_Era5_A", LocalizedName = "Culture A", EraIndex = 5, IsAvailable = true },
                new() { FactionName = "Culture_Era5_B", LocalizedName = "Culture B", EraIndex = 5, IsAvailable = true },
                new() { FactionName = "Culture_Era5_C", LocalizedName = "Culture C", EraIndex = 5, IsAvailable = false }
            },
            AffinityStatus = new Dictionary<string, string> { ["scientist_science_mode"] = "Cooldown=3", ["militarist_raise_militia"] = "Ready" }
        };

        view.Economy = new EconomyAndResourcesState
        {
            MoneyStock = 4820f,
            MoneyNet = 182.5f,
            UnitCollectionUpkeep = 74f,
            TradeUpkeep = 24f,
            InfluenceStock = 1980f,
            InfluenceNet = 88f,
            ResearchNet = 640f,
            FaithTotal = 320f,
            Stability = 78f,
            PublicOrderCrisisThreshold = 30f,
            PublicOrderEcstaticThreshold = 90f,
            CityCap = 6,
            CityCountingTowardCap = 5,
            TotalCitiesPopulation = 118,
            TotalArmiesPopulation = 42,
            PollutionEnabled = true,
            EmpirePollutionStock = 122f,
            EmpirePollutionNet = 14f,
            GlobalPollutionStock = 180f,
            GlobalPollutionNet = 21f,
            GlobalLowPollutionThreshold = 100f,
            GlobalEndGamePollutionThreshold = 250f,
            TopPolluterEmpireIndex = 1,
            GlobalPollutionParticipants = new List<GlobalPollutionParticipantDto>
            {
                new() { EmpireIndex = 0, PollutionStock = 122f, PollutionNet = 14f },
                new() { EmpireIndex = 1, PollutionStock = 140f, PollutionNet = 15f, IsTopPolluter = true },
                new() { EmpireIndex = 2, PollutionStock = 90f, PollutionNet = 6f }
            },
            MoneyBreakdown = Batch3BreakdownLines("Money", 8),
            InfluenceBreakdown = Batch3BreakdownLines("Influence", 6),
            ScienceBreakdown = Batch3BreakdownLines("Science", 6),
            FaithBreakdown = Batch3BreakdownLines("Faith", 4),
            Resources = Enumerable.Range(0, 12).Select(i => new EmpireResourceStateDto
            {
                Name = $"Resource{i:D2}",
                LocalizedName = $"Resource {i}",
                IsStrategic = i % 2 == 0,
                IsDiscovered = true,
                HasAppeared = true,
                IsExtractionUnlocked = true,
                TotalAccessCount = 3f,
                DepositsInOwnTerritories = 2,
                ExtractedInOwnTerritories = 1,
                BuyableAccesses = 1,
                ProducedAccessCount = 2,
                WorldTotalDepositsCount = 14,
                SupremacyRequiredCount = 4
            }).ToList()
        };

        view.Settlements = new List<SettlementCompleteState>();
        for (int i = 0; i < 5; i++)
            view.Settlements.Add(Batch3LongGameCity(i));
        // Batch 2 conditional row: an active siege on the capital keeps the [L2.4] siege line in the prompt.
        view.Settlements[0].ActiveSiege = Batch2MakeSiege(BattleActionPolicy.ViewerRoleThirdPartyVisible);

        view.Technology = new TechnologyCompleteState
        {
            CompletedCount = 58,
            AvailableCount = 22,
            CurrentResearchStock = 420f,
            ResearchNet = 640f,
            Queue = new List<QueuedTechnologyDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Technology_Era4_01", EraIndex = 4, Cost = 2400f, InvestedScience = 1200f, TurnsRemainingEstimate = 2f },
                new() { QueueIndex = 1, DefinitionName = "Technology_Era4_02", EraIndex = 4, Cost = 2600f, InvestedScience = 0f, TurnsRemainingEstimate = 5f }
            },
            AllTechnologies = Enumerable.Range(0, 24).Select(i => new TechnologyNodeDto
            {
                DefinitionName = $"Technology_Era4_{i:D2}",
                EraIndex = 4,
                State = i < 16 ? "Available" : "LockedByTechnology",
                Cost = 2400f + i * 30f,
                ResearchCost = 2400f + i * 30f,
                Prerequisites = i % 3 == 0 ? new List<string> { $"Technology_Era4_{(i + 1) % 24:D2}" } : new List<string>(),
                UnlockedBy = i % 4 == 0 ? new List<string> { "city_admin" } : new List<string>(),
                UnlockedActions = i % 5 == 0 ? new List<string> { "ProposeTradeAgreement" } : new List<string>(),
                IsPrerequisiteLocked = i >= 16,
                UnsatisfiedPrerequisites = i >= 16 ? new List<string> { $"Technology_Era4_{(i + 1) % 24:D2}" } : new List<string>()
            }).ToList()
        };

        view.CultureAndCivics = new CultureAndCivicsState
        {
            EnactCivicInfluenceCost = 420f,
            CanAffordEnactCivic = true,
            CanAffordCancelCivic = true,
            CulturallyControlledTerritoryCount = 6,
            IdeologicalAxes = Enumerable.Range(0, 4).Select(i => new IdeologicalAxisDto
            {
                AxisName = $"Axis{i}",
                LocalizedAxisName = $"Axis {i}",
                OrientationName = i % 2 == 0 ? "Liberty" : "Authority",
                Value = 2 - i % 3,
                SectionIndex = i,
                IsActive = i == 0
            }).ToList(),
            Civics = Enumerable.Range(0, 8).Select(i => new CivicStateDto
            {
                DefinitionName = $"Civic_{i:D2}",
                LocalizedName = $"Civic {i}",
                Status = i < 5 ? "Enacted" : "Available",
                ActiveChoiceName = i < 5 ? $"Choice_{i}_A" : string.Empty,
                CanEnactNow = i >= 5,
                Choices = new List<CivicChoiceDto>
                {
                    new() { ChoiceIndex = 0, Name = $"Choice_{i}_A", IdeologicalShift = "Liberty", EffectLines = new List<string> { "+10 Influence per turn", "+1 Stability" } },
                    new() { ChoiceIndex = 1, Name = $"Choice_{i}_B", IdeologicalShift = "Authority", EffectLines = new List<string> { "+2 Combat Strength", "-1 Influence" } }
                }
            }).ToList(),
            TerritoryCulturalSpheres = Enumerable.Range(0, 6).Select(i => new TerritoryBeliefDto
            {
                TerritoryIndex = i,
                DominantIndex = i % 2,
                DominantStrength = 0.6f + i * 0.02f
            }).ToList()
        };

        view.Religion = new ReligionCompleteState
        {
            StateReligionIndex = 0,
            StateReligionName = "State Religion",
            StateReligionHolySiteCount = 3,
            EmpireDioceseCount = 2,
            KnownReligions = new List<ReligionSummaryDto>
            {
                new() { ReligionIndex = 0, Name = "Religion0", FounderEmpireIndex = 0, LeaderEmpireIndex = 0, FollowersCount = 42, HolySitesCount = 3, Tier = 3 },
                new() { ReligionIndex = 1, Name = "Religion1", FounderEmpireIndex = 1, LeaderEmpireIndex = 1, FollowersCount = 30, HolySitesCount = 2, Tier = 2 }
            },
            Tenets = Enumerable.Range(0, 5).Select(i => new TenetDto
            {
                DefinitionName = $"Tenet_Tier{i}_Seek",
                TierIndex = i,
                IsAvailable = i >= 3,
                EffectLines = new List<string> { $"+{i + 1} Science per City", $"+{i} Influence per turn" }
            }).ToList(),
            TerritoryReligiousSpheres = Enumerable.Range(0, 6).Select(i => new TerritoryBeliefDto { TerritoryIndex = i, DominantIndex = 0, DominantStrength = 0.7f }).ToList()
        };

        view.Military = new MilitaryCompleteState
        {
            TotalCombatStrength = 840f,
            GroundCombatStrength = 720f,
            NavalCombatStrength = 120f,
            ArmyMaximumSize = 5f,
            ArmyReinforcementCap = 3f,
            OwnArmyCount = 10,
            VisibleForeignArmyCount = 4,
            OwnArmies = Enumerable.Range(0, 10).Select(i => Batch3LongGameArmy(i, viewer: empireIndex)).ToList(),
            VisibleForeignArmies = Enumerable.Range(0, 4).Select(i => Batch3LongGameArmy(100 + i, viewer: (empireIndex + 1) % 4)).ToList(),
            ActiveBattles = new List<BattleCompleteState>
            {
                new()
                {
                    BattleGuid = 770042UL,
                    ViewerBattleSlot = 0,
                    BattleType = "BattleType_Land",
                    BattleState = "Commander",
                    EmpirePlayingIndex = empireIndex,
                    AttackerEmpireIndex = empireIndex,
                    DefenderEmpireIndex = (empireIndex + 1) % 4,
                    AttackerMainArmyGuid = 601UL,
                    DefenderMainArmyGuid = 7001UL,
                    BattleTileIndex = 15 * Batch3WorldWidth + 20,
                    BattleColumn = 20,
                    BattleRow = 15,
                    ArenaSize = 7,
                    CurrentRound = 1,
                    MaximumRoundCount = 3,
                    BattleUnits = new List<BattleUnitDto>
                    {
                        new() { EmpireIndex = empireIndex, State = "Deployed", TileIndex = 15 * Batch3WorldWidth + 20, Column = 20, Row = 15, IsVisibleToViewer = true },
                        new() { EmpireIndex = (empireIndex + 1) % 4, State = "Deployed", TileIndex = 15 * Batch3WorldWidth + 21, Column = 21, Row = 15, IsVisibleToViewer = true }
                    }
                }
            },
            ActiveSieges = new List<SiegeSummaryDto> { Batch2MakeSiege(BattleActionPolicy.ViewerRoleThirdPartyVisible) }
        };

        view.Diplomacy = new DiplomacyCompleteState
        {
            NumberOfWars = 3,
            MajorRelations = Enumerable.Range(0, 3).Select(i => new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = i + 1,
                OtherEmpireName = $"Empire{i + 1}",
                OtherPersonaName = $"Persona{i + 1}",
                OtherFactionName = $"Faction_Era4_{i + 1}",
                OtherEraIndex = 4,
                OtherIsAlive = true,
                DiplomaticState = i < 2 ? "War" : "ColdWar",
                IsAtWar = i < 2,
                WarStartingTurn = 300 + i,
                MyWarSupport = 60f - i * 5f,
                TheirWarSupport = 45f + i * 5f,
                WarSupportMaximum = 100f,
                MyCurrentWarScore = 120f + i * 10f,
                TheirCurrentWarScore = 80f - i * 5f,
                WarFlags = "SurpriseWar",
                ActiveAgreements = i == 2 ? "OpenBorders" : "None",
                HighestAllowedAgreements = "Alliance",
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "ProposePeaceTreaty", IsAvailable = i < 2, CanAfford = true, MoneyCost = 120f, FailureFlags = i < 2 ? "None" : "NotAtWar" }
                },
                TradeResourcesSummary = new List<string> { "Resource01", "Resource02", "Resource03" },
                ExternalTrade = new TradePartnerStateDto
                {
                    TradeFailureFlags = "None",
                    RoadStatus = "Connected",
                    IsLuxuryTradeAllowed = true,
                    IsStrategicTradeAllowed = true,
                    BaseUpkeep = 12f,
                    CurrentUpkeep = 18f,
                    Offers = Enumerable.Range(0, 6).Select(o => new TradedResourceOfferDto
                    {
                        ResourceType = $"Resource{o + 1:D2}",
                        ResourceName = $"Luxury{o + 1}",
                        LocalizedName = $"Luxury {o + 1}",
                        IsStrategic = o % 2 == 0,
                        AvailableCount = 2,
                        PurchasedCount = o == 0 ? 1 : 0,
                        AffordableCount = 2,
                        MoneyCost = 60f + o * 10f,
                        IncreaseTradeFailures = "None"
                    }).ToList()
                }
            }).ToList(),
            Grievances = Enumerable.Range(0, 4).Select(i => new GrievanceDto
            {
                Index = i,
                GrievanceType = "BorderSkirmish",
                AggrievedEmpireIndex = i + 1,
                OffenderEmpireIndex = empireIndex,
                Status = "Active",
                TargetTerritoryIndex = i,
                MoneyValue = 200f + i * 50f,
                TurnCreated = 300 + i,
                RemainingTurns = 10 - i
            }).ToList(),
            Demands = Enumerable.Range(0, 2).Select(i => new DemandDto
            {
                Index = i,
                GrievanceType = "DemandMoney",
                InitiatorEmpireIndex = i + 1,
                TargetEmpireIndex = empireIndex,
                Status = "Active",
                MoneyValue = 500f + i * 100f,
                WarScoreCost = 20f + i * 5f,
                TurnCreated = 320 + i
            }).ToList(),
            KnownMinorFactions = new List<MinorFactionRelationDto>
            {
                new() { MinorEmpireIndex = 0, Name = "Minor0", Status = "Neutral", EraIndex = 3, IsPeaceful = true },
                new() { MinorEmpireIndex = 1, Name = "Minor1", Status = "Hostile", EraIndex = 3, IsPeaceful = false }
            }
        };

        view.WondersAndProjects = new WondersAndProjectsState
        {
            WonderClaimInfluenceThreshold = 1800f,
            ClaimAnyWonderFailures = "None",
            ArtificialWonders = Enumerable.Range(0, 10).Select(i =>
            {
                var wonder = Batch2MakeWonder();
                wonder.DefinitionName = $"Extension_ArtificialWonder_Era3_{i:D2}";
                wonder.LocalizedName = $"Wonder {i}";
                wonder.EraIndex = 3 + i % 2;
                return wonder;
            }).ToList(),
            EmpireWideConstructions = new List<EmpireWideConstructionDto> { Batch2MakeEwc(empireIndex), Batch2MakeEwc((empireIndex + 1) % 4, includePrivateProgress: false) },
            NationalProjects = new List<NationalProjectDto> { Batch2MakeNationalProject() },
            CompetitiveDeeds = Enumerable.Range(0, 6).Select(i => new CompetitiveDeedDto
            {
                DefinitionName = $"Deed_{i}",
                LocalizedName = $"Deed {i}",
                InstanceIndex = i,
                IsCompleted = i < 3,
                WinnerEmpireIndex = i < 3 ? i % 4 : -1,
                FameReward = 100f + i * 50f
            }).ToList()
        };

        view.EventsAndNotifications = new EventsAndNotificationsState
        {
            RecentNotifications = Enumerable.Range(0, 8).Select(i => new TurnNotificationDto
            {
                NotificationId = 900 + i,
                Turn = Batch3LongGameTurn - (i % 3),
                FirstSeenTurn = Batch3LongGameTurn - (i % 3),
                Channel = i % 2 == 0 ? "Economic" : "MilitaryAndStealth",
                Category = i % 3 == 0 ? "ConstructionComplete" : (i % 3 == 1 ? "BattleStarted" : "PopulationGain"),
                Priority = i < 3 ? "High" : "Low",
                Status = "None",
                Summary = $"Notification {i}: ConstructionComplete [Settlement=City{i % 5}, Constructible=District_Era4_{i:D2}] with a long engine detail tail that must stay bounded in the prompt"
            }).ToList()
        };
        view.IncomingTelegrams = new List<DiplomaticTelegramDto>
        {
            new()
            {
                TelegramId = 12L,
                Turn = Batch3LongGameTurn - 1,
                SenderEmpireIndex = 1,
                SenderEmpireName = "Empire1",
                RecipientEmpireIndex = empireIndex,
                Subject = "Joint containment proposal",
                Message = "If you hold the river line at Territory 14 we can sign a ceasefire next turn and split the remaining territories."
            },
            new()
            {
                TelegramId = 13L,
                Turn = Batch3LongGameTurn - 2,
                SenderEmpireIndex = 2,
                SenderEmpireName = "Empire2",
                RecipientEmpireIndex = empireIndex,
                Subject = "Trade route renewal",
                Message = "Please keep the Silk license active; I will extend the Open Borders agreement for another 10 turns."
            }
        };
        view.MemoryScratchpad = new EmpireMemoryScratchpadDto
        {
            EmpireIndex = empireIndex,
            UpdatedTurn = Batch3LongGameTurn - 1,
            StrategicGoals = string.Join("\n", Enumerable.Range(0, 10).Select(i =>
                $"{i + 1}) Long-horizon strategic goal line for the era transition, fame roadmap and city specialization plan with concrete coordinates and follow-ups.")),
            GrudgeAndPromiseLedger = string.Join("\n", Enumerable.Range(0, 10).Select(i =>
                $"- Empire #{i % 4}: promise and grudge ledger line with war support context, treaty history and a concrete retaliation plan.")),
            RecentTurnNotes = Enumerable.Range(0, Batch3ChronicleEntryCount).Select(i =>
                $"[T{Batch3LongGameTurn - Batch3ChronicleEntryCount + i}] " +
                string.Join(" ", Enumerable.Range(0, 6).Select(w => $"chronicle-action-{i}-{w}")) + " " +
                new string('c', 380)).ToList()
        };
        view.Map = new MapVisionState
        {
            TotalWorldTiles = Batch3WorldWidth * Batch3WorldHeight,
            ExploredTileCount = 2100,
            VisibleTileCount = 240,
            DetectedTileCount = 60,
            HexTilesIncluded = false,
            ExploredTerritories = Enumerable.Range(0, 24).Select(i => new TerritoryCompleteState
            {
                TerritoryIndex = i,
                Name = $"Territory {i}",
                OwnerEmpireIndex = i < 6 ? empireIndex : (i % 4),
                SettlementStatus = i < 6 ? "City" : "Camp",
                TotalTileCount = 40 + i,
                IsOcean = false,
                AnyClaimableTile = false,
                IsOwnedByCity = i < 6
            }).ToList()
        };
        return view;
    }

    private static SettlementCompleteState Batch3LongGameCity(int index)
    {
        int baseColumn = 20 + index * 8;
        int baseRow = 15 + index % 3;
        var city = new SettlementCompleteState
        {
            SettlementGuid = 791UL + (ulong)index,
            Name = $"City{index}",
            Status = "City",
            IsCapital = index == 0,
            IsAbleToProduce = true,
            Column = baseColumn,
            Row = baseRow,
            TileIndex = baseRow * Batch3WorldWidth + baseColumn,
            MainTerritoryIndex = index,
            AttachedTerritoryIndices = new List<int> { index, index + 10, index + 20 },
            Population = 20f + index,
            PopulationLimit = 24f + index,
            PopulationConsumption = 18f + index,
            GrowthStock = 55f,
            GrowthLimit = 100f,
            GrowthNet = 6f,
            FoodProduced = 31f + index,
            StabilityCurrent = 76f,
            StabilityTarget = 80f,
            CurrentPublicOrderState = "Settled",
            TargetPublicOrderState = "Jubilation",
            CurrentProductionStock = 240f,
            Yields = new FimsDto
            {
                Food = 31f + index,
                Industry = 88f + index * 4,
                Money = 42f + index,
                Science = 64f + index * 3,
                Influence = 12f + index,
                Faith = 8f,
                Stability = 76f,
                Pollution = 3f
            },
            StabilityBreakdown = Batch3BreakdownLines($"City{index}Stability", 10),
            FoodBreakdown = Batch3BreakdownLines($"City{index}Food", 8),
            IndustryBreakdown = Batch3BreakdownLines($"City{index}Industry", 8),
            MoneyBreakdown = Batch3BreakdownLines($"City{index}Money", 6),
            ScienceBreakdown = Batch3BreakdownLines($"City{index}Science", 6),
            InfluenceBreakdown = Batch3BreakdownLines($"City{index}Influence", 5),
            PollutionBreakdown = Batch3BreakdownLines($"City{index}Pollution", 4),
            PopulationAssignmentPolicyName = "PopulationAssignmentPolicy_Balanced",
            WorkplacePriorityOrder = new List<string> { "Food", "Industry", "Science", "Money" },
            Workplaces = new List<WorkplaceSlotDto>
            {
                new() { WorkplaceType = "Food", AssignedPopulation = 4f, MaxSlots = 6f, GainPerPopulation = 6f },
                new() { WorkplaceType = "Industry", AssignedPopulation = 6f, MaxSlots = 8f, GainPerPopulation = 7f },
                new() { WorkplaceType = "Money", AssignedPopulation = 4f, MaxSlots = 6f, GainPerPopulation = 6f },
                new() { WorkplaceType = "Science", AssignedPopulation = 6f, MaxSlots = 8f, GainPerPopulation = 8f }
            },
            SettlementActionSummaries = new List<SettlementActionSummaryDto>
            {
                Batch2MakeSummary("procession", true, moneyCost: 60f),
                Batch2MakeSummary("inquisition", false, failureFlags: "ActionNotReady", remainingCooldown: 2, cooldownDuration: 3),
                Batch2MakeSummary("buy_territory", false, failureFlags: "ActionLocked"),
                Batch2MakeSummary("policy", false, itemName: "PopulationAssignmentPolicy_Balanced"),
                Batch2MakeSummary("revolution", false, toggledOn: false)
            },
            DepositDevelopmentOptions = new List<DepositDevelopmentOptionDto>
            {
                Batch2MakeDepositOption(true, false, baseColumn + 2, baseRow, recommended: $"develop_deposit(x={baseColumn + 2},y={baseRow})"),
                Batch2MakeDepositOption(false, false, baseColumn + 4, baseRow, blockReason: "TechLocked", fullFlags: "MissingTechnology")
            },
            UnitSpawnSlots = new List<UnitSpawnSlotDto>
            {
                new()
                {
                    UnitSpawnType = UnitSpawnTypeNames.Land, HasSpawnPoint = true,
                    TileIndex = baseRow * Batch3WorldWidth + baseColumn, Column = baseColumn, Row = baseRow,
                    IsSelected = true, CanSelectNow = true, IsValidForSelection = true, HasAvailableUnitToBuild = true
                },
                new()
                {
                    UnitSpawnType = UnitSpawnTypeNames.Maritime, HasSpawnPoint = false,
                    TileIndex = -1, Column = -1, Row = -1, IsSelected = false, CanSelectNow = false,
                    FailureFlags = "NoNavalSpawnPointAvailable"
                }
            },
            AvailableSpawns = new List<AvailableSpawnDto>
            {
                new() { TileIndex = baseRow * Batch3WorldWidth + baseColumn, Column = baseColumn, Row = baseRow, UnitSpawnType = UnitSpawnTypeNames.Land, FailureFlags = "None", IsSelected = true, CanSelectNow = true },
                new() { TileIndex = baseRow * Batch3WorldWidth + baseColumn + 1, Column = baseColumn + 1, Row = baseRow, UnitSpawnType = UnitSpawnTypeNames.Land, FailureFlags = "None", IsSelected = false, CanSelectNow = true },
                new() { TileIndex = baseRow * Batch3WorldWidth + baseColumn + 2, Column = baseColumn + 2, Row = baseRow, UnitSpawnType = UnitSpawnTypeNames.Land, FailureFlags = "SpawnLocationIsOccupied", IsSelected = false, CanSelectNow = false }
            }
        };

        // 68 built urban Quarters + 20 exploitation halo hexes (recon P2 worst case).
        for (int q = 0; q < 68; q++)
        {
            city.Districts.Add(new DistrictCompleteState
            {
                DistrictGuid = (ulong)(index * 1000 + q),
                DefinitionName = $"District_Era4_{q % 12:D2}",
                LocalizedName = $"District {q % 12}",
                DistrictType = "Extension",
                Status = "Built",
                Column = baseColumn + (q % 6) - 3,
                Row = baseRow + (q % 4) - 2,
                TileIndex = (baseRow + (q % 4) - 2) * Batch3WorldWidth + baseColumn + (q % 6) - 3,
                Yields = new FimsDto { Industry = 4f, Money = 1f, Science = 1f }
            });
        }
        for (int h = 0; h < 20; h++)
        {
            city.Districts.Add(new DistrictCompleteState
            {
                DistrictGuid = (ulong)(index * 1000 + 500 + h),
                DefinitionName = "District_Exploitation",
                DistrictType = "Exploitation",
                Status = "Built",
                Column = baseColumn + h % 5 + 3,
                Row = baseRow + h % 3 + 3,
                TileIndex = (baseRow + h % 3 + 3) * Batch3WorldWidth + baseColumn + h % 5 + 3
            });
        }
        // 76 built Infrastructures (recon P2 worst case).
        for (int f = 0; f < 76; f++)
            city.BuiltInfrastructures.Add(new BuiltInfrastructureDto
            {
                DefinitionName = $"Infrastructure_Era4_{f % 24:D2}",
                LocalizedName = $"Infrastructure {f % 24}"
            });
        // 25-row construction queue (recon P1 worst case).
        for (int q = 0; q < 25; q++)
        {
            bool mapPlaced = q % 3 != 2;
            city.ConstructionQueue.Add(new QueuedConstructionDto
            {
                QueueIndex = q,
                ConstructionId = (ulong)(index * 100 + q),
                DefinitionName = $"District_Era4_Queue_{q % 15:D2}",
                LocalizedName = $"Queued District {q % 15}",
                Category = "District",
                ProductionCost = 180f + q * 20f,
                InvestedProduction = q * 15f,
                TurnsRemainingEstimate = 1f + q * 0.5f,
                BuyoutMoneyCost = 200f + q * 30f,
                BuyoutPopulationCost = 1f + q / 10f,
                TargetColumn = mapPlaced ? baseColumn + q % 7 : -1,
                TargetRow = mapPlaced ? baseRow + q % 5 : -1,
                TargetTileIndex = mapPlaced ? (baseRow + q % 5) * Batch3WorldWidth + baseColumn + q % 7 : -1,
                FailureFlags = q == 24 ? "QueueFull" : "None"
            });
        }
        for (int b = 0; b < 10; b++)
            city.AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = $"District_Era4_Avail_{b:D2}",
                LocalizedName = $"Available District {b}",
                Category = b % 3 == 0 ? "Unit" : "District",
                IsAvailable = true,
                ProductionCost = 200f + b * 25f,
                ExactTurnsToBuild = 2 + b % 3,
                FullFailureFlags = "None",
                FailureFlags = "None",
                MinimalPopulation = 5,
                InfluenceTotalCost = 300f,
                InfluenceBuyoutCost = 150f,
                CanBeBoughtOutWithInfluence = true,
                CanAffordInfluenceBuyout = true,
                ValidPlacementTilesTotalCount = 3,
                ValidPlacementTileOrder = "EngineFimsSorted",
                ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                {
                    new() { TileIndex = baseRow * Batch3WorldWidth + baseColumn + 5, Column = baseColumn + 5, Row = baseRow, TerritoryIndex = index, RawTileFims = new FimsDto { Industry = 6f } }
                }
            });
        return city;
    }

    private static ArmyCompleteState Batch3LongGameArmy(int index, int viewer)
    {
        int column = 20 + index % 10;
        int row = 15 + index % 8;
        var army = new ArmyCompleteState
        {
            ArmyGuid = 601UL + (ulong)index,
            OwnerEmpireIndex = viewer,
            Name = $"Army {index}",
            Column = column,
            Row = row,
            TileIndex = row * Batch3WorldWidth + column,
            TerritoryIndex = index % 6,
            State = "Idle",
            Flags = "None",
            CombatStrength = 120f + index * 8f,
            HealthRatio = 0.9f,
            MovementSpeed = 5f,
            Upkeep = 6f,
            CanMoveOnWater = index % 3 == 0,
            CanHealNow = true,
            HealCost = 40f,
            Units = Enumerable.Range(0, 3).Select(u => new UnitCompleteState
            {
                UnitGuid = (ulong)(index * 10 + u),
                DefinitionName = $"Unit_Era4_{u:D2}",
                LocalizedName = $"Unit {u}",
                CombatStrength = 40f + u * 5f,
                HealthRatio = 0.95f,
                MovementRatio = 1f,
                VeterancyLevel = 2f + u,
                HasUpgrade = u == 0,
                CanUpgradeNow = u == 0,
                UpgradeCost = 120f
            }).ToList()
        };
        return army;
    }

    private static List<PropertyBreakdownLineDto> Batch3BreakdownLines(string prefix, int count)
    {
        var lines = new List<PropertyBreakdownLineDto>();
        for (int i = 0; i < count; i++)
            lines.Add(new PropertyBreakdownLineDto { Label = $"{prefix}Modifier{i}", Gain = 1.5f + i, BaseValue = $"{i}" });
        return lines;
    }

    // =============================================================================================
    // Temp run-directory helpers (stored [L4] notebook: 40 FIFO pins / 25 chronicle entries).
    // =============================================================================================

    /// <summary>Creates a throw-away run directory whose stored notebook has 40 pins and 25 chronicle entries.</summary>
    private static string Batch3CreateLongGameRunDirectory(EmpireCompleteHumanView view)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"hk_b3_prompt_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        // The view scratchpad is a seed source only; clear it while building the stored notebook so the
        // stored chronicle count is exactly 25 (the seed would otherwise add its own RecentTurnNotes).
        var originalScratchpad = view.MemoryScratchpad;
        view.MemoryScratchpad = new EmpireMemoryScratchpadDto { EmpireIndex = view.Meta.EmpireIndex, UpdatedTurn = view.Meta.Turn };
        try
        {
            for (int i = 0; i < Batch3PinnedMilestoneCount; i++)
            {
                EmpireStrategicMemoryStore.UpdateNotebookWithDiagnostics(
                    dir, view, Batch3LongGameTurn - Batch3PinnedMilestoneCount + i,
                    pinMilestone: $"Pinned strategic milestone #{i + 1}: hold Territory {i % 24}, keep the era roadmap and Fame target with exact follow-up coordinates.");
            }
            for (int i = 0; i < Batch3ChronicleEntryCount; i++)
            {
                EmpireStrategicMemoryStore.UpdateNotebookWithDiagnostics(
                    dir, view, Batch3LongGameTurn - Batch3ChronicleEntryCount + i,
                    turnNote: $"Chronicle action #{i + 1}: drafted a multi-turn plan with concrete tile coordinates and a follow-up decision for the next turn.");
            }
        }
        finally
        {
            view.MemoryScratchpad = originalScratchpad;
        }
        return dir;
    }

    private static void Batch3DeleteDirectoryBestEffort(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return;
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch
        {
            // Best effort only: a locked temp file must never fail the test.
        }
    }
}
