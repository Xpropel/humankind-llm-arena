using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPatrolTests_38_46(Action<string, Action> Run)
    {
        Run("38. Patrol #4 (#332): DeepWater AtHighSea vs ShallowWater Sea-Risk Precision & Mixed-MP Unit Roster", () =>
        {
            var view = BuildBaseEra1View();
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 219, Column = 67, Row = 2, TerrainType = "TerrainType_CoastalWater", IsWater = true, MovementType = "ShallowWater" },
                new() { TileIndex = 1436, Column = 68, Row = 18, TerrainType = "TerrainType_Ocean", IsWater = true, MovementType = "DeepWater" }
            };
            view.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 2788,
                    OwnerEmpireIndex = 0,
                    Column = 67,
                    Row = 2,
                    TileIndex = 219,
                    TerritoryIndex = 10,
                    Flags = "AtSea",
                    MovementSpeed = 4,
                    IsOnWater = true,
                    CanMoveOnWater = true,
                    CanLostAtSea = true,
                    TurnsBeforeDyingInDeepWater = 2,
                    IsLostAtSea = false,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 2787, NavalSpeed = 4, DefinitionName = "NavalUnit_Era2_Common_Quadriremes", LocalizedName = "Quadrireme", CombatStrength = 36, HealthRatio = 1f, MovementRatio = 1f }
                    }
                },
                new()
                {
                    ArmyGuid = 2762,
                    OwnerEmpireIndex = 0,
                    Column = 68,
                    Row = 18,
                    TileIndex = 1436,
                    TerritoryIndex = 44,
                    Flags = "AtSea, AtHighSea",
                    MovementSpeed = 4,
                    IsOnWater = true,
                    CanMoveOnWater = true,
                    CanLostAtSea = true,
                    TurnsBeforeDyingInDeepWater = 0,
                    IsLostAtSea = false,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 2046, NavalSpeed = 4, DefinitionName = "NavalUnit_Era1_Common_Biremes", LocalizedName = "Pentekonter", CombatStrength = 27, HealthRatio = 1f, MovementRatio = 0f },
                        new() { UnitGuid = 2761, NavalSpeed = 4, DefinitionName = "NavalUnit_Era2_Common_Quadriremes", LocalizedName = "Quadrireme", CombatStrength = 36, HealthRatio = 1f, MovementRatio = 1f },
                        new() { UnitGuid = 2779, NavalSpeed = 4, DefinitionName = "NavalUnit_Era2_Common_Quadriremes", LocalizedName = "Quadrireme", CombatStrength = 36, HealthRatio = 1f, MovementRatio = 0f }
                    }
                }
            };

            string milPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(!milPanel.Contains("DeepWaterTurnsLeft=`2`") && !milPanel.Contains("DeepWaterTurnsLeft=2"),
                $"ShallowWater Army 2788 must NOT display DeepWaterTurnsLeft=2. Got:\n{milPanel}");
            Assert(milPanel.Contains("ON_DEEP_WATER (`AtHighSea`)") &&
                   milPanel.Contains("MP=0.0/4.0") &&
                   milPanel.Contains("MP=4.0/4.0"),
                $"DeepWater Army 2762 must display ON_DEEP_WATER (AtHighSea) and per-unit mixed MP. Got:\n{milPanel}");

            var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(!prompt.Contains("DeepWaterTurnsLeft=2") &&
                   prompt.Contains("ON_DEEP_WATER (`AtHighSea`)") &&
                   prompt.Contains("MP=`0.0/4.0`") &&
                   prompt.Contains("MP=`4.0/4.0`"),
                "[L2.9] must suppress DeepWaterTurnsLeft on ShallowWater and expose ON_DEEP_WATER + per-unit mixed MP.");
        });

        Run("39. Patrol #4 (#333, #325): Empire Money Ledger Reconciliation, Bankruptcy Rule & Era Star Multi-Tier Thresholds", () =>
        {
            var view = BuildBaseEra1View();
            view.Economy.MoneyStock = 20.2f;
            view.Economy.MoneyNet = -32.4f;
            view.Economy.UnitCollectionUpkeep = 17.0f;
            view.Economy.TradeUpkeep = 94.16f;
            view.Meta.KnownFameStandings.Add(new() { EmpireIndex = 1, EmpireName = "Greeks", IsAlive = true });
            view.Economy.ConsecutiveTurnsInMoneyDeficit = 0;
            view.Economy.MoneyBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Tag_Empire_Major", Gain = -111.16f },
                new() { Label = "Settlement", SourceType="Settlement", Operation="Add", Gain = 78.76f, GainExact=78.76m }
            };
            view.Settlements[0].Name = "Memphis";
            view.Settlements[0].Yields.Money = 43.4f;
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 2184,
                Name = "Lakamha'",
                Status = "City",
                CityFlags = "IndustryMode",
                IndustryModeActive = true,
                Yields = new FimsDto { Money = 33.3f, Industry = 90f }
            });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherEmpireName = "Greeks",
                DiplomaticState = "Peace",
                ExternalTrade = new TradePartnerStateDto { CurrentUpkeep = 94.16f, RoadStatus = "Active" }
            });
            view.EraAndCulture.EraStars.Add(new EraStarDto
            {
                DefinitionName = "EraStar_Builder",
                Orientation = "Builder",
                UnlockedLevel = 0,
                MaxLevel = 3,
                CurrentScore = 16,
                NextThreshold = 18,
                AllThresholds = new List<float?> { 18, 24, 30 },
                FameReward = 110
            });

            string ecoPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(ecoPanel.Contains("Empire Money Ledger Breakdown") &&
                   ecoPanel.Contains("SettlementsIncome=`+78.76/t`") &&
                   ecoPanel.Contains("StandingArmyUpkeep=`-17.0/t`") &&
                   ecoPanel.Contains("ForeignTradeLicenseUpkeep=`-94.16/t`") &&
                   ecoPanel.Contains("E1 Greeks: `-94.16/t`") &&
                   ecoPanel.Contains("DivertedByAffinityMode") &&
                   ecoPanel.Contains("Lakamha'") &&
                   ecoPanel.Contains("Bankruptcy Rule"),
                $"view_panel(economy) must reconcile Tag_Empire_Major into ArmyUpkeep, ForeignTradeUpkeep, IndustryMode diversion & Bankruptcy rule. Got:\n{ecoPanel}");

            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt, _) = TurnPromptAssembler.Assemble(view, repo);
            Assert(prompt.Contains("16/18` | L2:24, L3:30") &&
                   prompt.Contains("ForeignTradeLicenseUpkeep=`-94.16/t`") &&
                   prompt.Contains("Bankruptcy Rule"),
                "[L2.3] must display Era Star L2/L3 thresholds, Empire Money Ledger Breakdown & Bankruptcy rule.");

            string ch00 = repo.ReadChapter("00_core_rules_charter")?.MarkdownContent ?? "";
            string ch02 = repo.ReadChapter("02_settlements_districts_and_economy")?.MarkdownContent ?? "";
            Assert(ch00.Contains("completed **Districts/Quarters & Extractors**") &&
                   ch02.Contains("Public Ceremonies (`Repeatable_*`)") &&
                   ch02.Contains("ConsecutiveBankruptTurns") && ch02.Contains("queue restrictions") &&
                   !ch02.Contains("blocks recruiting/training new Units"),
                "Live manuals 00 and 02 must document Builder Era Star scope, Public Ceremonies & Bankruptcy.");
        });

        Run("40. Patrol #4 (#323, #324, #328, #331): Adopted Religion Tenets & Tier Diff, Deed/Osmosis Notifications & Compact Wonder Preview", () =>
        {
            var before = BuildBaseEra1View();
            before.Religion.StateReligionIndex = 4;
            before.Religion.StateReligionName = "Religion 4";
            before.Religion.KnownReligions.Add(new ReligionSummaryDto
            {
                ReligionIndex = 4,
                Name = "Religion 4",
                LeaderEmpireIndex = 0,
                FounderEmpireIndex = 0,
                FollowersCount = 25,
                Tier = 0,
                AdoptedTenetNames = new List<string> { "ReligionTenet_Tier0_Tenet01" }
            });
            before.Religion.Tenets.Add(new TenetDto { DefinitionName = "ReligionTenet_Tier0_Tenet01", LocalizedName = "Polytheism", TierIndex = 0, OwnerReligionIndex = -1, IsAvailable = true });
            before.Religion.Tenets.Add(new TenetDto { DefinitionName = "ReligionTenet_Tier1_Tenet03", LocalizedName = "Seek Wisdom", TierIndex = 1, OwnerReligionIndex = -1, IsAvailable = true });

            var after = BuildBaseEra1View();
            after.Religion.StateReligionIndex = 4;
            after.Religion.StateReligionName = "Religion 4";
            after.Religion.KnownReligions.Add(new ReligionSummaryDto
            {
                ReligionIndex = 4,
                Name = "Religion 4",
                LeaderEmpireIndex = 0,
                FounderEmpireIndex = 0,
                FollowersCount = 25,
                Tier = 1,
                AdoptedTenetNames = new List<string> { "ReligionTenet_Tier0_Tenet01", "ReligionTenet_Tier1_Tenet03" }
            });
            after.Religion.Tenets.Add(new TenetDto { DefinitionName = "ReligionTenet_Tier0_Tenet01", LocalizedName = "Polytheism", TierIndex = 0, OwnerReligionIndex = -1, IsAvailable = true });
            after.Religion.Tenets.Add(new TenetDto { DefinitionName = "ReligionTenet_Tier1_Tenet03", LocalizedName = "Seek Wisdom", TierIndex = 1, OwnerReligionIndex = -1, IsAvailable = true });

            // (a) Religion panel & [L2.7] must show AdoptedTenets & ALREADY FILLED tiers even when LockedByReligion == -1
            string relPanel = EnginePanelInspector.InspectPanel(after, "religion", null);
            Assert(relPanel.Contains("AdoptedTenets=[") &&
                   relPanel.Contains("ADOPTED BY YOUR RELIGION") &&
                   relPanel.Contains("ALREADY FILLED BY YOUR RELIGION"),
                $"view_panel(religion) must show AdoptedTenets and filled tiers. Got:\n{relPanel}");

            // (b) CompetitiveDeedWonByYou notification & passive CulturalOsmosisEventTriggered clarity
            after.WondersAndProjects.CompetitiveDeeds.Add(new CompetitiveDeedDto
            {
                DefinitionName = "CompetitiveDeed_FirstHolySite",
                LocalizedName = "Sacred Ground", DeedType="Common",
                ViewerEmpireIndex=after.Meta.EmpireIndex, IsSpecified=true, WonByViewer=true,
                WinningEmpireIndices=[after.Meta.EmpireIndex],CanBeWonByViewer=false,IsActive=false,
                FameReward = 100f
            });
            after.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                Turn = after.Meta.Turn,
                Category = "CompetitiveDeedWonByYou",
                Summary = "CompetitiveDeedWonByYou",
                Fields = new Dictionary<string, string> { ["CompetitiveDeedDefinitionName"]="CompetitiveDeed_FirstHolySite" }
            });
            after.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                Turn = after.Meta.Turn,
                Category = "CulturalOsmosisEventTriggered",
                Summary = "CulturalOsmosisEventTriggered [ProposingEmpireIndex=-1, AcceptFailureFlags=Undefined]"
            });

            var (prompt, _) = TurnPromptAssembler.Assemble(after, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(prompt.Contains("Sacred Ground") &&
                   prompt.Contains("+100` Fame") &&
                   prompt.Contains("Informational Scientific/Cultural Osmosis notice") &&
                   prompt.Contains("Adopted State Religion Tenets"),
                "[L2.2] & [L2.7] must resolve the viewer-bound deed, label passive Osmosis, and list Adopted State Religion Tenets.");

            // (c) view_panel schema exposes 'deeds' and map_city supports compact=true + explicit Wonder blocker reason code
            var vpSpec = TurnToolCatalog.AllSpecs["view_panel"];
            string vpSchemaJson = System.Text.Json.JsonSerializer.Serialize(vpSpec.OpenAiDefinition);
            Assert(vpSchemaJson.Contains("\"deeds\""),
                $"view_panel tab enum must expose 'deeds' alias. Got: {vpSchemaJson}");
            var mcSpec = TurnToolCatalog.AllSpecs["map_city"];
            Assert(mcSpec.ParameterNames.Contains("compact"), "map_city schema must expose optional 'compact' parameter.");

            after.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era1_HangingGardensOfBabylon",
                LocalizedName = "Hanging Gardens of Babylon",
                Status = "InConstruction",
                ClaimedByEmpireIndex = 0,
                ParticipationDefinitionName = "Extension_ArtificialWonderParticipation_Era1_HangingGardensOfBabylon"
            });
            after.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era2_ColossusOfRhodes",
                LocalizedName = "Colossus of Rhodes",
                Status = "Unclaimed",
                ClaimedByEmpireIndex = -1,
                CanClaimNow = false,
                ClaimFailureFlags = "OtherArtificialWonderInConstruction"
            });

            string compactPreview = LiveMapDatabase.ExecuteMapCity(after, "791", "Extension_ArtificialWonder_Era2_ColossusOfRhodes", compact: true);
            Assert(compactPreview.Contains("Compact Placement Preview") &&
                   !compactPreview.Contains("Tier 2: Built Urban Sprawl") &&
                   compactPreview.Contains("ClaimedWonderBlocksAllClaims") &&
                   compactPreview.Contains("HangingGardensOfBabylon"),
                $"map_city(compact=true) must omit 3-tier sprawl and surface ClaimedWonderBlocksAllClaims with blocking Wonder. Got:\n{compactPreview}");

            // (d) Verify StateDiffVerifier accepts choose_religious_tenet when Tier advances 0->1 even if OwnerReligionIndex==-1
            var verifyMethod = typeof(SimulationOrderToolHandler).GetMethod("VerifySimulationStateDiff", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert(verifyMethod != null, "VerifySimulationStateDiff method must exist.");
            var diffTuple = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                0,
                new GameActionCommandDto { ActionId = "t1", ActionType = "choose_religious_tenet", Parameters = new Dictionary<string, string> { ["tenetName"] = "ReligionTenet_Tier1_Tenet03" } },
                new GameActionResultDto { Succeeded = true, OrderType = "OrderChooseNextTenet" },
                before,
                after
            })!;
            Assert(diffTuple.VerifiedOk && diffTuple.Feedback.Contains("Tier=`1`"),
                $"StateDiffVerifier must verify tenet adoption when Religion Tier advances 0->1. Got: ok={diffTuple.VerifiedOk}, msg={diffTuple.Feedback}");
        });

        Run("41. Patrol #5 (#336, #337, #339, #340): trade_buy ResourceNN Alias Normalization, ConsecutiveBankruptTurns Clarity, Merchant Dynamic Mount & Wonder Per-Empire Rule", () =>
        {
            var view = BuildBaseEra1View();
            view.EraAndCulture.AffinityOrientation = "Merchant";
            view.Economy.MoneyStock = -37.3f;
            view.Economy.MoneyNet = 3.1f;
            view.Economy.ConsecutiveTurnsInMoneyDeficit = 3;
            view.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Luxury21", LocalizedName = "Incense", HasAppeared = true });
            view.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Luxury12", LocalizedName = "Sage", HasAppeared = true });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherEmpireName = "Greeks",
                DiplomaticState = "Peace",
                ActiveAgreements = "Skirmish, LuxuryTrade, OpenBorder, ShareMaps",
                ExternalTrade = new TradePartnerStateDto
                {
                    RoadStatus = "Active",
                    CurrentUpkeep = 58f,
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new() { ResourceType = "Resource21", ResourceName = "Luxury21", LocalizedName = "Incense", PurchasedCount = 2, AvailableCount = 3, AffordableCount = 1, MoneyCost = 30 },
                        new() { ResourceType = "Resource12", ResourceName = "Luxury12", LocalizedName = "Sage", PurchasedCount = 1, AvailableCount = 1, MoneyCost = 30 }
                    }
                }
            });

            // (a) trade_buy must normalize Luxury21, Strategic03, Incense, to canonical ResourceNN and reject a cancellation list
            var (e1, c1) = SimulationOrderToolHandler.TranslateToBridgeCommand("tb1", "trade_buy",
                new Dictionary<string, string> { ["empireId"] = "1", ["op"] = "buy", ["count"] = "3", ["resource"] = "Luxury21" }, view);
            Assert(e1 == null && c1!.Parameters["resourceType"] == "Resource21", $"Expected Resource21 for Luxury21, got: {c1?.Parameters.GetValueOrDefault("resourceType")}");

            var (e2, c2) = SimulationOrderToolHandler.TranslateToBridgeCommand("tb2", "trade_buy",
                new Dictionary<string, string> { ["empireId"] = "1", ["op"] = "buy", ["count"] = "3", ["resource"] = "Incense" }, view);
            Assert(e2 == null && c2!.Parameters["resourceType"] == "Resource21", $"Expected Resource21 for Incense, got: {c2?.Parameters.GetValueOrDefault("resourceType")}");

            var (e3, c3) = SimulationOrderToolHandler.TranslateToBridgeCommand("tb3", "trade_buy",
                new Dictionary<string, string> { ["empireId"] = "1", ["op"] = "buy", ["count"] = "1", ["resource"] = "Strategic03" }, view);
            Assert(e3 == null && c3!.Parameters["resourceType"] == "Resource03", $"Expected Resource03 for Strategic03, got: {c3?.Parameters.GetValueOrDefault("resourceType")}");

            var (e4, c4) = SimulationOrderToolHandler.TranslateToBridgeCommand("tb4", "trade_buy",
                new Dictionary<string, string> { ["empireId"] = "1", ["op"] = "cancel", ["resource"] = "Luxury21,Sage" }, view);
            Assert(e4!=null && c4==null,"A CSV cancellation became an order.");

            // (b) Economy panel & [L2.3] must show ConsecutiveBankruptTurns=3 & BANKRUPT state (never ambiguous DeficitTurns)
            string ecoPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(ecoPanel.Contains("[**BANKRUPT**]") &&
                   ecoPanel.Contains("ConsecutiveBankruptTurns=`3`") &&
                   ecoPanel.Contains("State=`BANKRUPT`") &&
                   !ecoPanel.Contains("DeficitTurns="),
                $"view_panel(economy) must clearly show BANKRUPT state and ConsecutiveBankruptTurns. Got:\n{ecoPanel}");

            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt, _) = TurnPromptAssembler.Assemble(view, repo);
            Assert(prompt.Contains("ConsecutiveBankruptTurns=`3`") &&
                   prompt.Contains("dynamically mounts in Zone B whenever at least 1 unextracted"),
                "[L2.3] must show ConsecutiveBankruptTurns and dynamic-mount note for Merchant develop_deposit.");

            // (c) Live manuals 02 & 05 must carry ConsecutiveBankruptTurns & vanilla 1-Wonder zero-cooldown clarifications
            string ch02 = repo.ReadChapter("02_settlements_districts_and_economy")?.MarkdownContent ?? "";
            string ch05 = repo.ReadChapter("05_technology_civics_religion_and_wonders")?.MarkdownContent ?? "";
            Assert(ch02.Contains("ConsecutiveBankruptTurns") && ch05.Contains("zero cooldown once it reaches `Status=Built`"),
                "Live manuals 02 and 05 must contain Patrol #5 Bankruptcy & Wonder zero-cooldown rules.");
        });

        Run("42. Patrol #5 (#334, #338, #341): Outbound vs Incoming Agreement Proposal Direction, Agreement Progression Hints & Active Purchased Trade Licenses", () =>
        {
            var view = BuildBaseEra1View();
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3,
                OtherEmpireName = "Celts",
                DiplomaticState = "Peace",
                ActiveAgreements = "Skirmish, ForbidNewTrade, ClosedBorder, ShareCapitalPosition",
                PendingAgreementProposition = new DiplomaticPropositionDto
                {
                    Category = "Economical",
                    Status = "Proposed",
                    InitiatorEmpireIndex = 0,
                    SignerEmpireIndex = 3
                },
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "ProposeCulturalAgreement", IsAvailable = true, CanAfford = true, InfluenceCost = 120 },
                    new() { Action = "ProposeEconomicalAgreement", IsAvailable = true, CanAfford = true, InfluenceCost = 120 }
                }
            });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherEmpireName = "Greeks",
                DiplomaticState = "Peace",
                ActiveAgreements = "Skirmish, LuxuryTrade, OpenBorder, ShareMaps",
                PendingAgreementProposition = new DiplomaticPropositionDto
                {
                    Category = "Cultural",
                    Status = "Proposed",
                    InitiatorEmpireIndex = 1,
                    SignerEmpireIndex = 0
                },
                ExternalTrade = new TradePartnerStateDto
                {
                    RoadStatus = "Active",
                    CurrentUpkeep = 58f,
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new() { ResourceType = "Resource21", ResourceName = "Luxury21", LocalizedName = "Incense", PurchasedCount = 2, AvailableCount = 2, MoneyCost = 30 }
                    }
                }
            });

            string dipPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            string dipPartner1 = EnginePanelInspector.InspectPanel(view, "diplomacy", "1");
            Assert(dipPanel.Contains("[OUTBOUND — Awaiting Empire #3's same-turn response before Turn End]") &&
                   dipPanel.Contains("[INCOMING — Awaiting YOUR response]") &&
                   dipPanel.Contains("Next=`OpenBorder`") &&
                   dipPanel.Contains("Next=`LuxuryTrade`") &&
                   dipPanel.Contains("Purchased Licenses") &&
                   dipPartner1.Contains("Active Purchased Licenses (2 total copies across 1 distinct type, Total Link Upkeep=`-58.0/t`)"),
                $"view_panel(diplomacy) missing Patrol #5 outbound/incoming clarity, agreement tier hints, or purchased licenses summary. Got:\n{dipPanel}\nPartner1:\n{dipPartner1}");

            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt, _) = TurnPromptAssembler.Assemble(view, repo);
            Assert(prompt.Contains("Next=`OpenBorder`") && prompt.Contains("Next=`LuxuryTrade`"),
                "[L2.9] must include agreement progression effect hints on Propose*Agreement options.");

            string ch04 = repo.ReadChapter("04_diplomacy_grievances_and_war_support")?.MarkdownContent ?? "";
            Assert(ch04.Contains("4 Bilateral Agreement Tracks & Official Progression Effects") &&
                   ch04.Contains("Outbound Proposals (`Initiator=You, Signer=Other`)"),
                "Live manual 04 must document the 4 bilateral agreement tracks and outbound proposal non-blocking rule.");
        });

        Run("43. Patrol #6 (#343, #344, #345, #346): Shared Wonder Active-vs-Paused Contributors, Incense Per-Copy Bonus on Trade Rows & Trade Cancel Diff", () =>
        {
            var view = BuildBaseEra1View();
            view.Settlements[0].Name = "Harappa";
            view.Settlements[0].Yields.Industry = 98.8f;
            view.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "EmpireWideConstructionParticipation_Extension_HolySite_Shintoism", LocalizedName = "Great Torii", ProductionCost = 2147484f, InvestedProduction = 0f }
            };
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 2238,
                Name = "Bibracte",
                Status = "City",
                Yields = new FimsDto { Industry = 48.4f },
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, DefinitionName = "EmpireWideConstructionParticipation_Extension_HolySite_Shintoism", LocalizedName = "Great Torii", ProductionCost = 2147484f, InvestedProduction = 0f }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 2026,
                Name = "Nemossos",
                Status = "City",
                Yields = new FimsDto { Industry = 33.0f },
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, DefinitionName = "Infrastructure_Food_Family01_01", LocalizedName = "Animal Barns", ProductionCost = 250f, InvestedProduction = 50f },
                    new() { QueueIndex = 1, DefinitionName = "EmpireWideConstructionParticipation_Extension_HolySite_Shintoism", LocalizedName = "Great Torii", ProductionCost = 2147484f, InvestedProduction = 0f }
                }
            });
            view.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                DefinitionName = "Extension_HolySite_Shintoism",
                LocalizedName = "Great Torii",
                ParticipationDefinitionName = "EmpireWideConstructionParticipation_Extension_HolySite_Shintoism",
                EmpireIndex = 0,
                TileIndex = 1029,
                Cost = 800f,
                InvestedResource = 147.2f,
                Status = "InConstruction"
            });

            string wondersPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(wondersPanel.Contains("ActiveAt[0]=[Harappa(+98.8/t), Bibracte(+48.4/t) => Combined=+147.2 Ind/t]") &&
                   wondersPanel.Contains("PausedBehind[0]=[Nemossos(@[1], 0/t until head)]"),
                $"view_panel(wonders) must distinguish active [0] contributors (summed) vs paused [1+] participants. Got:\n{wondersPanel}");

            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt, _) = TurnPromptAssembler.Assemble(view, repo);
            Assert(prompt.Contains("Combined=+147.2 Ind/t") &&
                   prompt.Contains("ACTIVE SHARED — funding +98.8 Ind/t") &&
                   prompt.Contains("PAUSED SHARED — behind `[0]`, 0 Ind/t until moved to `[0]`"),
                "[L2.8] & [L2.4] must surface active vs paused shared Wonder/Holy Site participation.");

            // #346: Resource21 / Luxury21 official descriptor resolves Effect_EmpireBonus_Resource21 (+Money) and surfaces in diplomacy trade panel
            string? incenseDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Luxury21", 120);
            Assert(!string.IsNullOrWhiteSpace(incenseDesc) && incenseDesc.Contains("Money", StringComparison.OrdinalIgnoreCase),
                $"Luxury21 (Incense) must resolve its official Money per-copy bonus from Effect_EmpireBonus_Resource21. Got: '{incenseDesc}'");

            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherEmpireName = "Greeks",
                DiplomaticState = "Alliance",
                ExternalTrade = new TradePartnerStateDto
                {
                    RoadStatus = "Active",
                    CurrentUpkeep = 40f,
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new() { ResourceType = "Resource21", ResourceName = "Luxury21", LocalizedName = "Incense", AvailableCount = 2, PurchasedCount = 2, MoneyCost = 44 }
                    }
                }
            });
            string dipPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "1");
            Assert(dipPanel.Contains("Per-Copy Bonus:") && dipPanel.Contains("Money"),
                $"view_panel(diplomacy) trade offer must display official Per-Copy Bonus for Incense. Got:\n{dipPanel}");

            // #345: trade_buy schema docstring explicitly lists canonical 'Resource12'
            string tbSchema = System.Text.Json.JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["trade_buy"].OpenAiDefinition);
            Assert(tbSchema.Contains("Resource12"), $"trade_buy schema must advertise canonical Resource12 form. Got: {tbSchema}");

            // #346: StateDiffVerifier clear_bought_trade reports ForeignTradeUpkeep delta & Luxury bonus explanation when MoneyNet drops
            var before = BuildBaseEra1View();
            before.Economy.MoneyNet = 174.9f;
            before.Economy.TradeUpkeep = 60f;
            before.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Luxury21", TotalAccessCount = 6 });
            var after = BuildBaseEra1View();
            after.Economy.MoneyNet = 162.1f;
            after.Economy.TradeUpkeep = 53.3f;
            before.Diplomacy.MajorRelations.Add(new() { OtherEmpireIndex = 1, ExternalTrade = new()
                { Offers = { new() { ResourceType = "Resource21", ResourceName = "Luxury21", PurchasedCount = 2 } } } });
            after.Diplomacy.MajorRelations.Add(new() { OtherEmpireIndex = 1, ExternalTrade = new()
                { Offers = { new() { ResourceType = "Resource21", ResourceName = "Luxury21", PurchasedCount = 0 } } } });
            after.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Luxury21", TotalAccessCount = 4 });
            var verifyMethod = typeof(SimulationOrderToolHandler).GetMethod("VerifySimulationStateDiff", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var cancelTuple = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                0,
                new GameActionCommandDto { ActionId = "c1", ActionType = "clear_bought_trade", Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "1" } },
                new GameActionResultDto { Succeeded = true },
                before,
                after
            })!;
            Assert(cancelTuple.VerifiedOk &&
                   cancelTuple.Feedback.Contains("EmpireTotalTradeUpkeep=`-60.0 -> -53.3/t`") &&
                   cancelTuple.Feedback.Contains("stacking per-copy bonuses"),
                $"clear_bought_trade diff must report TradeUpkeep delta and Luxury per-copy bonus note. Got: {cancelTuple.Feedback}");
        });

        Run("44. Patrol #6 (#347, #348): [L2.9] PendingAgreementProposition & AnswerAgreementFirst Details + use_affinity Retry Budget & Cooldown/Eligibility Validation", () =>
        {
            var view = BuildBaseEra1View();
            view.EraAndCulture.AffinityOrientation = "Farmer";
            view.EraAndCulture.AffinityStatus = new Dictionary<string, string>
            {
                ["Orientation"] = "Farmer",
                ["Ability"] = "agrarian_steal_pop (Greener Pastures)",
                ["CooldownTurns"] = "0",
                ["InfluenceCost"] = "200",
                ["FailureFlags"] = "None",
                ["CityEligibility"] = "2238:NoPopulationToSteal; 2026:Ready"
            };
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3,
                OtherEmpireName = "English",
                DiplomaticState = "Peace",
                PendingAgreementProposition = new DiplomaticPropositionDto
                {
                    Category = "Military",
                    Status = "Proposed",
                    InitiatorEmpireIndex = 3,
                    SignerEmpireIndex = 0
                },
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "ProposeInformationAgreement", IsAvailable = false, FailureFlags = "WrongTreatyStatus, AnswerAgreementFirst" },
                    new() { Action = "SignAgreement", IsAvailable = true, CanAfford = true }
                }
            });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherEmpireName = "Greeks",
                DiplomaticState = "Peace",
                PendingAgreementProposition = new DiplomaticPropositionDto
                {
                    Category = "Economical",
                    Status = "Proposed",
                    InitiatorEmpireIndex = 0,
                    SignerEmpireIndex = 1
                },
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "ProposeCulturalAgreement", IsAvailable = false, FailureFlags = "WrongTreatyStatus, AnswerAgreementFirst" }
                }
            });

            // #347: [L2.9] must show BOTH incoming & outbound agreement proposals
            var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(prompt.Contains("[INCOMING AGREEMENT PROPOSAL]") &&
                   prompt.Contains("Empire #3 proposed `Military`") &&
                   prompt.Contains("[OUTBOUND AGREEMENT PROPOSAL]") &&
                   prompt.Contains("You proposed `Economical`"),
                "[L2.9] must surface both INCOMING and OUTBOUND PendingAgreementProposition items.");

            // #347: LiveStateValidator must explain AnswerAgreementFirst for incoming vs outbound proposals
            string? incErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "d1",
                ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "3", ["action"] = "ProposeInformationAgreement" }
            }, view);
            Assert(incErr != null && incErr.Contains("INCOMING AGREEMENT PROPOSAL from Empire #3") && incErr.Contains("SignAgreement"),
                $"AnswerAgreementFirst on incoming proposal must surface SignAgreement details. Got: {incErr}");

            string? outErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "d2",
                ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "1", ["action"] = "ProposeCulturalAgreement" }
            }, view);
            Assert(outErr != null && outErr.Contains("OUTBOUND AGREEMENT PROPOSAL to Empire #1"),
                $"AnswerAgreementFirst on outbound proposal must explain awaiting reply. Got: {outErr}");

            // #348: both failed and successful requests defer to the next
            // current set of targets. An earlier success cannot set a global quota.
            var affSpec = TurnToolCatalog.AllSpecs["use_affinity"];
            Assert(affSpec.Cardinality == ToolCardinalityKind.RepeatableEditable && !affSpec.QuotaReached(affSpec.MaxCallsPerTurn),
                "An artificial affinity limit prevented another inspection of current eligibility.");

            // #348: LiveStateValidator catches per-city NoPopulationToSteal & passes Ready city 2026 & catches CooldownTurns > 0
            string? badCityErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "a1",
                ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string> { ["ability"] = "agrarian_steal_pop", ["settlementGuid"] = "2238" }
            }, view);
            Assert(badCityErr != null && badCityErr.Contains("NoPopulationToSteal"),
                $"use_affinity on city 2238 must return NoPopulationToSteal pre-flight. Got: {badCityErr}");

            string? okCityErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "a2",
                ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string> { ["ability"] = "agrarian_steal_pop", ["settlementGuid"] = "2026" }
            }, view);
            Assert(okCityErr == null, $"use_affinity on Ready city 2026 must pass pre-flight. Got: {okCityErr}");

            view.EraAndCulture.AffinityStatus["CooldownTurns"] = "7";
            string? cdErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "a3",
                ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string> { ["ability"] = "agrarian_steal_pop", ["settlementGuid"] = "2026" }
            }, view);
            Assert(cdErr != null && cdErr.Contains("AffinityAbilityOnCooldown") && cdErr.Contains("7"),
                $"use_affinity on cooldown must surface remaining turns. Got: {cdErr}");
        });

        Run("45. Patrol #7 (#350, #352, #354, #355): TargetPublicOrderState Derivation, CivicsShakedown Defiant Warning, CityCrisis Statuses, DeepWater GoTo Warning & Base Specialist Label", () =>
        {
            var view = BuildBaseEra1View();
            view.Economy.PublicOrderCrisisThreshold = 30f;
            view.Economy.PublicOrderEcstaticThreshold = 90f;
            view.Settlements[0].SettlementGuid = 2070;
            view.Settlements[0].Name = "Tik'al";
            view.Settlements[0].TileIndex = 1789;
            view.Settlements[0].StabilityCurrent = 32f;
            view.Settlements[0].StabilityTarget = 0f;
            view.Settlements[0].CurrentPublicOrderState = "Contentment";
            view.Settlements[0].TargetPublicOrderState = "Unrest"; // Native target status for this recorded crisis.
            view.Settlements[0].ActiveStatuses = new List<ActiveStatusDto>
            {
                new() { DefinitionName = "Status_City_Defiant", LocalizedName = "Defiant", RemainingTurns = 10, InitialDuration = 10, TurnWhenApplied = 137 }
            };
            view.Settlements[0].Workplaces = new List<WorkplaceSlotDto>
            {
                new() { WorkplaceType = "Industry", AssignedPopulation = 3, MaxSlots = 5, GainPerPopulation = 11f }
            };
            view.CultureAndCivics.ActiveOsmosisEvents.Add(new CulturalOsmosisDto
            {
                PoolAllocationIndex = 1,
                TerritoryIndex = 35,
                InfluencerEmpireIndex = 3,
                OsmosisType = "CivicsShakedown",
                CivicsPublicOrderPenaltyExact = -50m,
                Details = "Item=Civics_Justice01"
            });
            view.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                Turn = view.Meta.Turn,
                Category = "CityCrisis",
                Summary = "CityCrisis",
                Fields = new Dictionary<string, string> { ["TileIndex"] = "1789" }
            });
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 688,
                OwnerEmpireIndex = 0,
                Column = 1,
                Row = 14,
                TileIndex = 1065,
                Flags = "AtSea, AtHighSea",
                IsOnWater = true,
                CanMoveOnWater = true,
                CanLostAtSea = true,
                GoToDestinationTileIndex = 1677,
                MovementSpeed = 2,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 689, DefinitionName = "LandUnit_Era1_Common_Scout", MovementRatio = 0f } }
            });

            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt, _) = TurnPromptAssembler.Assemble(view, repo);
            Assert(prompt.Contains("`Contentment -> Unrest`"),
                $"[L2.4] must preserve the native target state alongside a zero target. Got snippet.");
            Assert(prompt.Contains("Status_City_Defiant") && prompt.Contains("public order penalty value -50") &&
                   prompt.Contains("Effect duration unavailable") && !prompt.Contains("`-50` Stability for `10` turns"),
                "[L2.1] A measured penalty must not adopt the remaining duration of an unrelated active effect.");
            Assert(prompt.Contains("Defiant(10t)"),
                "[L2.2] CityCrisis matched by TileIndex must surface active timed status Defiant(10t).");
            Assert(prompt.Contains("base `+11`/worker") && prompt.Contains("before City `%` modifiers"),
                "[L2.4] specialist workplaces must explicitly label GainPerPopulation as base yields before City % modifiers.");
            Assert(prompt.Contains("Destination listed, route status unknown") && !prompt.Contains("auto-executes at turn start"),
                "A destination alone cannot prove an active order.");
            var atSea=view.Military.OwnArmies.Single(a=>a.ArmyGuid==688);
            atSea.OwnCondition=new(){HasGoToAction=true,CanFurtherGoToAction=false};
            var activeSea=TurnPromptAssembler.Assemble(view,repo).Item1;
            Assert(activeSea.Contains("Active `MultiTurnGoTo`. Continuation unavailable now.") &&
                activeSea.Contains("Movement may spend refreshed MP.") && activeSea.Contains("cancel_move"),
                "An active deep water order must flag movement risk without promising a step.");
            atSea.OwnCondition=null;

            string citiesPanel = EnginePanelInspector.InspectPanel(view, "cities", "2070");
            Assert(citiesPanel.Contains("`Contentment` -> `Unrest`") && citiesPanel.Contains("base `+11.0`/worker"),
                $"view_panel(cities) must show the engine Unrest state and label the base specialist yield. Got:\n{citiesPanel}");

            // Osmosis state-diff verifier echoes newly applied Status_City_Defiant & StabilityTarget drop
            var beforeOsm = BuildBaseEra1View();
            beforeOsm.Settlements[0].SettlementGuid = 2070;
            beforeOsm.Settlements[0].Name = "Tik'al";
            beforeOsm.Settlements[0].StabilityTarget = 32f;
            beforeOsm.CultureAndCivics.ActiveOsmosisEvents.Add(new CulturalOsmosisDto { PoolAllocationIndex = 1, InfluencerEmpireIndex = 3, OsmosisType = "CivicsShakedown", Details = "Item=Civics_Justice01" });
            var afterOsm = BuildBaseEra1View();
            afterOsm.Settlements[0].SettlementGuid = 2070;
            afterOsm.Settlements[0].Name = "Tik'al";
            afterOsm.Settlements[0].StabilityTarget = 0f;
            afterOsm.Settlements[0].ActiveStatuses.Add(new ActiveStatusDto { DefinitionName = "Status_City_Defiant", RemainingTurns = 10 });
            var verifyMethod = typeof(SimulationOrderToolHandler).GetMethod("VerifySimulationStateDiff", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var osmTuple = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                0,
                new GameActionCommandDto { ActionId = "o1", ActionType = "resolve_osmosis_event", Parameters = new Dictionary<string, string> { ["decision"] = "discard" } },
                new GameActionResultDto { Succeeded = true },
                beforeOsm,
                afterOsm
            })!;
            Assert(osmTuple.VerifiedOk && osmTuple.Feedback.Contains("Status_City_Defiant") && osmTuple.Feedback.Contains("32% -> 0%"),
                $"resolve_osmosis_event diff must echo newly applied Status_City_Defiant & StabilityTarget delta. Got: {osmTuple.Feedback}");
        });

        Run("46. Patrol #7 (#356): city_admin(op='buy_territory') Pre-Flight Diagnostics (FailureFlags, Unclaimed Land vs Foreign City Main Territory)", () =>
        {
            var view = BuildBaseEra1View();
            view.Economy.MoneyStock = 500f;
            view.Settlements[0].SettlementGuid = 805;
            view.Settlements[0].Name = "Babylon";
            view.Settlements[0].PurchasableTerritories = new List<BuyTerritoryOptionDto>
            {
                new() { TerritoryIndex = 42, CanBuyNow = false, FailureFlags = "TerritoryHoldMainDistrict", Cost = 0f },
                new() { TerritoryIndex = 45, CanBuyNow = false, FailureFlags = "NotEnoughMoney", Cost = 1200f }
            };
            view.Map.ExploredTerritories.Add(new() { TerritoryIndex = 21, Name = "Imai", OwnerEmpireIndex = -1 });

            string? mainErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "b1",
                ActionType = "buy_neighbour_territory",
                Parameters = new Dictionary<string, string> { ["settlementGuid"] = "805", ["territoryIndex"] = "42" }
            }, view);
            Assert(mainErr != null && mainErr.Contains("TerritoryHoldMainDistrict"),
                $"buy_territory on main territory must return exact EngineFailureFlags. Got: {mainErr}");

            string? moneyErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "b2",
                ActionType = "buy_neighbour_territory",
                Parameters = new Dictionary<string, string> { ["settlementGuid"] = "805", ["territoryIndex"] = "45" }
            }, view);
            Assert(moneyErr != null && moneyErr.Contains("NotEnoughMoney") && moneyErr.Contains("1200"),
                $"buy_territory with insufficient Money must include Cost=1200 and NotEnoughMoney. Got: {moneyErr}");

            string? uncErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "b3",
                ActionType = "buy_neighbour_territory",
                Parameters = new Dictionary<string, string> { ["settlementGuid"] = "805", ["territoryIndex"] = "21" }
            }, view);
            Assert(uncErr != null && uncErr.Contains("TerritoryUnclaimed") && uncErr.Contains("found_outpost"),
                $"buy_territory on unclaimed neutral land must point to found_outpost. Got: {uncErr}");
        });

    }
}
