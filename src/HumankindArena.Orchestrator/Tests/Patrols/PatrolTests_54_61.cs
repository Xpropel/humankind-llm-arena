using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPatrolTests_54_61(Action<string, Action> Run)
    {
        Run("54. Patrol #17 (#379-#385): Unclaimed Wonder BaseCost, Stalled Shared Project Banner, DemandsReceived Status, Net Food Breakdown & [FULL] Slots, Influence Sink Note & city_workers Source->Dest Diff", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 1;
            view.Meta.WorldWidth = 76;
            view.Meta.WorldHeight = 43;
            view.EraAndCulture.CurrentEraIndex = 3;
            view.Settlements[0].SettlementGuid = 2238;
            view.Settlements[0].Name = "Bibracte";
            view.Settlements[0].Status = "City";
            view.Settlements[0].Population = 15f;
            view.Settlements[0].PopulationLimit = 15f;
            view.Settlements[0].FoodProduced = 91.4f;
            view.Settlements[0].PopulationConsumption = 112.5f;
            view.Settlements[0].GrowthNet = -34.3f;
            view.Settlements[0].Yields = new FimsDto { Food = 91.4f, Industry = 100f, Money = 20f, Science = 30f };
            view.Settlements[0].FoodBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Effect_LegacyTrait_Era3_MedievalEngland", Gain = 7f },
                new() { Label = "Effect_Infrastructure_Food_Family01_01", Gain = 7f },
                new() { Label = "GameEffect_Settlement", Gain = -48.35f }
            };
            view.Settlements[0].Workplaces = new List<WorkplaceSlotDto>
            {
                new() { WorkplaceType = "Food", AssignedPopulation = 4f, MaxSlots = 4f, GainPerPopulation = 5f },
                new() { WorkplaceType = "Industry", AssignedPopulation = 6f, MaxSlots = 9f, GainPerPopulation = 4f },
                new() { WorkplaceType = "Money", AssignedPopulation = 3f, MaxSlots = 5f, GainPerPopulation = 4f },
                new() { WorkplaceType = "Science", AssignedPopulation = 2f, MaxSlots = 6f, GainPerPopulation = 4f }
            };
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat",
                LocalizedName = "Angkor Wat",
                Status = "Unclaimed",
                ClaimedByEmpireIndex = -1,
                ProductionCost = 5600f,
                CanClaimNow = true
            });
            view.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                EmpireIndex = 1,
                DefinitionName = "Extension_ArtificialWonder_Era2_LadyMaryOfZion",
                ParticipationDefinitionName = "Extension_ArtificialWonderParticipation_Era2_LadyMaryOfZion",
                LocalizedName = "Church of Our Lady Mary of Zion",
                Cost = 2800f,
                InvestedResource = 190f,
                Status = "InConstruction",
                TileIndex = 9 * 76 + 66
            });
            view.Meta.Turn = 159; // Match the notification's observation turn.
            view.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                Turn = 159,
                Category = "DemandsReceived",
                Summary = "DemandsReceived [OtherEmpireIndex=0, DemandGainType=Territory]",
                Fields = new Dictionary<string, string> { ["OtherEmpireIndex"] = "0" }
            });

            // (a) #379/#380: An explicit base quote for unclaimed Era-3 Angkor Wat is 5600 Ind in wonders panel, [L2.8], and map_city (no synthetic turns!)
            var (angkorCost, isExact) = OfficialEnglishLocalization.ResolveWonderIndustryCost(view.WondersAndProjects.ArtificialWonders[^1]);
            Assert(angkorCost == 5600m && !isExact, $"Era 3 Wonder base cost must resolve to 5600 Ind (got {angkorCost}, exact={isExact}).");
            string wPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(wPanel.Contains("Angkor Wat") && wPanel.Contains("BaseCost=`5600` Ind"),
                $"view_panel(wonders) must expose BaseCost=`5600` Ind for unclaimed Era-3 Wonder. Got:\n{wPanel}");
            string mcPre = LiveMapDatabase.ExecuteMapCity(view, "2238", "Extension_ArtificialWonder_Era3_AngkorWat", compact: true);
            Assert(mcPre.Contains("**Base Industry Cost**: `5600` Ind"),
                $"map_city Pre-Claim Info must expose Base Industry Cost `5600` Ind. Got:\n{mcPre}");

            // (b) #381: Stalled owned InConstruction Wonder (ActiveAt[0]=NONE) surfaces prominent [STALLED] banner in [L2.8] & view_panel(wonders)
            Assert(wPanel.Contains("**[STALLED — 0 Cities Actively Funding]**"),
                $"view_panel(wonders) must flag stalled owned shared project. Got:\n{wPanel}");

            var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(prompt.Contains("BaseCost=`5600` Ind") &&
                   prompt.Contains("[STALLED SHARED PROJECT — 0 Cities Actively Funding]") &&
                   prompt.Contains("Already resolved/withdrawn — `0` active incoming demands") &&
                   prompt.Contains("Net Food Growth Breakdown (sums to EngineNetFoodGrowth") &&
                   prompt.Contains("Food: `4/4` [FULL]") &&
                   prompt.Contains("pass `job='<source>', toJob='<dest>', delta=1` to move 1 worker FROM `job` TO `toJob`"),
                $"[L2] prompt must cover #379-#383 & #385 fixes cleanly. Got excerpt:\n{prompt[..Math.Min(3500, prompt.Length)]}");

            // (c) #384: Economy panel clarifies Influence Sink Rule (only Over-Cap City Upkeep is per-turn; Civics/Wonders/etc. are one-time)
            string econPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econPanel.Contains("Influence Sink Rule") && econPanel.Contains("one-time instant deductions"),
                $"view_panel(economy) must include Influence Sink Rule. Got:\n{econPanel}");

            // (d) #385: city_workers tool spec & StateDiffVerifier clarify job=SOURCE -> toJob=DEST and echo before->after slots & yields
            Assert(TurnToolCatalog.TryGetSpec("city_workers", out var cwSpec) && cwSpec != null &&
                   cwSpec.ShortDescription.Contains("FROM job (source) TO toJob (destination)"),
                $"city_workers tool description must clearly define FROM job (source) TO toJob (destination). Got: {cwSpec?.ShortDescription}");

            var afterW = BuildBaseEra1View();
            afterW.Meta.EmpireIndex = view.Meta.EmpireIndex;
            afterW.Settlements[0].SettlementGuid = 2238;
            afterW.Settlements[0].Name = "Bibracte";
            afterW.Settlements[0].Population = 15f;
            afterW.Settlements[0].GrowthNet = -34.3f;
            afterW.Settlements[0].Yields = new FimsDto { Food = 91.4f, Industry = 93.4f, Money = 26.6f, Science = 30f };
            afterW.Settlements[0].Workplaces = new List<WorkplaceSlotDto>
            {
                new() { WorkplaceType = "Food", AssignedPopulation = 4f, MaxSlots = 4f },
                new() { WorkplaceType = "Industry", AssignedPopulation = 5f, MaxSlots = 9f },
                new() { WorkplaceType = "Money", AssignedPopulation = 4f, MaxSlots = 5f },
                new() { WorkplaceType = "Science", AssignedPopulation = 2f, MaxSlots = 6f }
            };
            var verifyMethod = typeof(SimulationOrderToolHandler).GetMethod("VerifySimulationStateDiff", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var cwTuple = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                1,
                new GameActionCommandDto { ActionId = "cw1", ActionType = "adjust_workplace_population", Parameters = new Dictionary<string, string> { ["settlementGuid"] = "2238", ["workplace"] = "Industry", ["toWorkplace"] = "Money", ["delta"] = "1" } },
                new GameActionResultDto { Succeeded = true },
                view,
                afterW
            })!;
            Assert(cwTuple.VerifiedOk &&
                   cwTuple.Feedback.Contains("Changes=[Industry: `6->5`, Money: `3->4`]") &&
                   cwTuple.Feedback.Contains("Industry=`+100.0->+93.4/t`"),
                $"adjust_workplace_population diff must echo before->after slot changes and yield deltas. Got: {cwTuple.Feedback}");
        });

        Run("55. Patrol #18 (#386, #387): ArmyLostAtSea Live SAFE NOW & OnShallowWater IsLostAtSea=False Flag + Affinity Era Star +150/tier NextFame Clarity", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.WorldWidth = 76;
            view.Meta.WorldHeight = 43;
            view.EraAndCulture.CurrentEraIndex = 3;
            view.EraAndCulture.AffinityOrientation = "Builder";
            view.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new()
                {
                    DefinitionName = "Fame_EraStar_Builder",
                    LocalizedName = "Builder Stars",
                    Orientation = "Builder",
                    UnlockedLevel = 0,
                    MaxLevel = 3,
                    CurrentScore = 49f,
                    NextThreshold = 50f,
                    AllThresholds = new List<float?> { 50f, 64f, 78f },
                    FameReward = 250f
                },
                new()
                {
                    DefinitionName = "Fame_EraStar_Scientist",
                    LocalizedName = "Scientist Stars",
                    Orientation = "Scientist",
                    UnlockedLevel = 0,
                    MaxLevel = 3,
                    CurrentScore = 23f,
                    NextThreshold = 25f,
                    AllThresholds = new List<float?> { 25f, 28f, 31f },
                    FameReward = 100f
                }
            };
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 14 * 76 + 70, Column = 70, Row = 14, TerrainType = "TerrainType_CoastalWater", IsWater = true, MovementType = "ShallowWater" },
                new() { TileIndex = 14 * 76 + 71, Column = 71, Row = 14, TerrainType = "TerrainType_CoastalWater", IsWater = true, MovementType = "ShallowWater" }
            };
            view.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 2762,
                    OwnerEmpireIndex = 0,
                    Column = 70,
                    Row = 14,
                    TileIndex = 14 * 76 + 70,
                    TerritoryIndex = 4,
                    IsOnWater = true,
                    CanMoveOnWater = true,
                    CanLostAtSea = true,
                    IsLostAtSea = false,
                    MovementSpeed = 4f,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 1, DefinitionName = "NavalUnit_Era2_Common_Quadriremes", MovementRatio = 0.75f } }
                }
            };
            view.Meta.Turn = 160; // Match the notification's observation turn.
            view.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                Turn = 160,
                Category = "ArmyLostAtSea",
                Summary = "ArmyLostAtSea [ArmyGUID=2762]",
                Fields = new Dictionary<string, string> { ["ArmyGUID"] = "2762" }
            });

            // (a) #386: Army 2762 on ShallowWater (70,14) shows SAFE NOW in [L2.2] & OnShallowWater (Safe, IsLostAtSea=False) in [L2.9] & move_army diff
            var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(prompt.Contains("SAFE NOW @ (70,14) on `ShallowWater/CoastalWater` — `IsLostAtSea=False`") &&
                   prompt.Contains("OnShallowWater (Safe, IsLostAtSea=`False`), CanLostAtSea=`True`"),
                $"[L2.2] & [L2.9] must show SAFE NOW and IsLostAtSea=False for CoastalWater fleet. Got:\n{prompt[..Math.Min(3500, prompt.Length)]}");

            var afterMove = BuildBaseEra1View();
            afterMove.Meta.WorldWidth = 76;
            afterMove.Map.ExploredHexTiles = view.Map.ExploredHexTiles;
            afterMove.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 2762,
                    OwnerEmpireIndex = 0,
                    Column = 71,
                    Row = 14,
                    TileIndex = 14 * 76 + 71,
                    TerritoryIndex = 4,
                    IsOnWater = true,
                    CanMoveOnWater = true,
                    CanLostAtSea = true,
                    IsLostAtSea = false,
                    MovementSpeed = 4f,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 1, DefinitionName = "NavalUnit_Era2_Common_Quadriremes", MovementRatio = 0.5f } }
                }
            };
            var verifyMethod = typeof(SimulationOrderToolHandler).GetMethod("VerifySimulationStateDiff", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var mvTuple = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                0,
                new GameActionCommandDto { ActionId = "mv1", ActionType = "move_army", Parameters = new Dictionary<string, string> { ["armyGuid"] = "2762", ["tileIndex"] = (14 * 76 + 71).ToString() } },
                new GameActionResultDto { Succeeded = true },
                view,
                afterMove
            })!;
            Assert(mvTuple.VerifiedOk && mvTuple.Feedback.Contains("OnShallowWater (Safe, IsLostAtSea=`False`)"),
                $"move_army diff for fleet on ShallowWater must echo IsLostAtSea=False safety status. Got: {mvTuple.Feedback}");

            // (b) #387: [L2.3] & view_panel(cultures) tag Builder [AFFINITY] and clarify single-tier NextFame (+150/tier Affinity Star bonus)
            Assert(prompt.Contains("Builder [AFFINITY]: Lvl `0/3` (`49/50` | L2:64, L3:78, NextFame=`+250`)") &&
                   prompt.Contains("Scientist: Lvl `0/3` (`23/25` | L2:28, L3:31, NextFame=`+100`)") &&
                   prompt.Contains("exact Fame awarded for reaching the next single tier"),
                "[L2.3] must tag Builder [AFFINITY] and explain single-tier NextFame +150/tier Affinity Star bonus.");

            string cultPanel = EnginePanelInspector.InspectPanel(view, "cultures", null);
            Assert(cultPanel.Contains("**[AFFINITY STAR: +150/tier]**") &&
                   cultPanel.Contains("Next Reward `+250` Fame (for L1)") &&
                   cultPanel.Contains("Next Reward `+100` Fame (for L1)"),
                $"view_panel(cultures) must tag Affinity Star +150/tier and clarify single-tier Next Reward (for L1). Got:\n{cultPanel}");
        });

        Run("56. Patrol #19 (#391, #392): Shared Wonder Stalled Echo in city_queue/[L2.4] & Uncapped Stability Breakdown Buffer Separation", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 2;
            view.Meta.WorldWidth = 76;
            view.Settlements = new List<SettlementCompleteState>
            {
                // #392: T165 Memphis clamped at 100% with Bridge v0.5.6 folded Settlement=+26 (+40 base - 14 clamp => Uncapped=114%, +14% buffer!)
                new()
                {
                    SettlementGuid = 815,
                    Name = "Memphis",
                    Status = "City",
                    IsCapital = true,
                    IsAbleToProduce = true,
                    StabilityCurrent = 100f,
                    StabilityTarget = 100f,
                    CurrentPublicOrderState = "Jubilation",
                    TargetPublicOrderState = "Jubilation",
                    Yields = new FimsDto { Industry = 120f },
                    StabilityBreakdown = new List<PropertyBreakdownLineDto>
                    {
                        new() { Label = "Settlement", Gain = 40f },
                        new() { Label = "ClampMax", Gain = -14f },
                        new() { Label = "GameEffect_CityFlags_Capital", Gain = 50f },
                        new() { Label = "District", Gain = -111f },
                        new() { Label = "Effect_Infrastructure_PublicOrder_Family02_02", Gain = 20f },
                        new() { Label = "Effect_OtherBonuses", Gain = 115f }
                    },
                    // #391: Owned Wonder participation pushed to [1] behind an infrastructure with 0 active funding cities empire-wide!
                    ConstructionQueue = new List<QueuedConstructionDto>
                    {
                        new() { QueueIndex = 0, DefinitionName = "Infrastructure_Science_Family03_02", LocalizedName = "Manuscript Atelier", ProductionCost = 800f, TurnsRemainingEstimate = 7f },
                        new() { QueueIndex = 1, DefinitionName = "Extension_ArtificialWonderParticipation_Era2_LadyMaryOfZion", LocalizedName = "Church of Our Lady Mary of Zion", ProductionCost = 2147484f, TurnsRemainingEstimate = 16f }
                    }
                },
                // #392: T153 Tik'al clamped at 100% with Settlement=-7 (+40 base - 47 clamp => Uncapped=147%, +47% buffer!)
                new()
                {
                    SettlementGuid = 2070,
                    Name = "Tik'al",
                    Status = "City",
                    IsAbleToProduce = true,
                    StabilityCurrent = 32f,
                    StabilityTarget = 100f,
                    CurrentPublicOrderState = "Contentment",
                    TargetPublicOrderState = "Jubilation",
                    Yields = new FimsDto { Industry = 100f },
                    StabilityBreakdown = new List<PropertyBreakdownLineDto>
                    {
                        new() { Label = "Settlement", Gain = 40f },
                        new() { Label = "ClampMax", Gain = -47f },
                        new() { Label = "Effect_OtherBonuses", Gain = 107f }
                    }
                },
                // #392: Unclamped Lakamha' (Tgt=90%, Settlement=+40 unchanged)
                new()
                {
                    SettlementGuid = 2184,
                    Name = "Lakamha'",
                    Status = "City",
                    IsAbleToProduce = true,
                    StabilityCurrent = 90f,
                    StabilityTarget = 90f, LiveMeasures = new() { PublicOrderMaximum = 100f },
                    CurrentPublicOrderState = "Contentment",
                    TargetPublicOrderState = "Contentment",
                    Yields = new FimsDto { Industry = 100f },
                    StabilityBreakdown = new List<PropertyBreakdownLineDto>
                    {
                        new() { Label = "Settlement", Gain = 40f },
                        new() { Label = "Effect_OtherBonuses", Gain = 50f }
                    }
                }
            };
            view.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                EmpireIndex = 2,
                DefinitionName = "Extension_ArtificialWonder_Era2_LadyMaryOfZion",
                ParticipationDefinitionName = "Extension_ArtificialWonderParticipation_Era2_LadyMaryOfZion",
                LocalizedName = "Church of Our Lady Mary of Zion",
                Cost = 2800f,
                InvestedResource = 901f,
                Status = "InConstruction",
                TileIndex = 9 * 76 + 66
            });

            // (a) #392: Exact Uncapped Stability + buffer above 100% cap for Memphis (114%, +14%) & Tik'al (147%, +47%), and plain Uncapped=90% for Lakamha'
            var (memHdr, memLines) = EnginePanelInspector.FormatStabilityBreakdownWithUncapped(view.Settlements[0]);
            Assert(memHdr.Contains("Uncapped=`114%` -> Clamped=`100%` (**`+14%` buffer above 100% cap**") &&
                   memLines.Contains("SettlementBase: `+40`") &&
                   memLines.Contains("CapClamp_100%: `-14`"),
                $"Memphis must recover Uncapped=114% (+14% buffer) & CapClamp_100%=-14. Got hdr='{memHdr}', lines='{memLines}'");

            var (tikHdr, tikLines) = EnginePanelInspector.FormatStabilityBreakdownWithUncapped(view.Settlements[1]);
            Assert(tikHdr.Contains("Uncapped=`147%` -> Clamped=`100%` (**`+47%` buffer above 100% cap**") &&
                   tikLines.Contains("SettlementBase: `+40`") &&
                   tikLines.Contains("CapClamp_100%: `-47`"),
                $"Tik'al must recover Uncapped=147% (+47% buffer) & CapClamp_100%=-47. Got hdr='{tikHdr}', lines='{tikLines}'");

            var (lakHdr, lakLines) = EnginePanelInspector.FormatStabilityBreakdownWithUncapped(view.Settlements[2]);
            Assert(lakHdr == "Uncapped=`90%`" && lakLines.Contains("Settlement: `+40`") && !lakLines.Contains("CapClamp_100%"),
                $"Unclamped Lakamha' must show Uncapped=90% without CapClamp_100%. Got hdr='{lakHdr}', lines='{lakLines}'");

            // (b) #391: Paused shared participation with 0 active cities warns EMPIRE-WIDE STALLED in city_queue timeline, [L2.4], & view_panel(cities)
            string liveQ = EditableQueueToolHandler.FormatLiveCityQueueTimeline(view.Settlements[0], view);
            Assert(liveQ.Contains("EMPIRE-WIDE STALLED: 0 Cities funding at `[0]`, `+0.0 Ind/t`!"),
                $"city_queue live timeline must flag EMPIRE-WIDE STALLED when 0 cities fund shared project. Got:\n{liveQ}");

            string citiesPanel = EnginePanelInspector.InspectPanel(view, "cities", null);
            Assert(citiesPanel.Contains("Uncapped=`114%`") &&
                   citiesPanel.Contains("Uncapped=`147%`") &&
                   citiesPanel.Contains("EMPIRE-WIDE STALLED: 0 Cities funding at `[0]`"),
                $"view_panel(cities) must render Uncapped Stability buffer and stalled shared queue tag. Got:\n{citiesPanel}");

            var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(prompt.Contains("Uncapped=`114%`") &&
                   prompt.Contains("EMPIRE-WIDE STALLED: 0 Cities funding at `[0]`"),
                "[L2.4] must render Uncapped Stability buffer and EMPIRE-WIDE STALLED shared queue warning.");
        });

        Run("57. Patrol #20 (#394-#397): Match-Cumulative Era Star Clarity, Osmosis Boost Research Turn-End Note, city_queue replace reorder_construction Fix & Outbound ProposeAgreement Echo", () =>
        {
            // (a) #394: [L2.3], view_panel(cultures), and manuals/01 clarify counters are match-cumulative/live totals with thresholds raised above Era-entry baseline
            var view = BuildBaseEra1View();
            view.EraAndCulture.CurrentEraIndex = 3;
            view.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new() { DefinitionName = "Fame_EraStar_Scientist", LocalizedName = "Scientist Stars", Orientation = "Scientist", UnlockedLevel = 0, MaxLevel = 3, CurrentScore = 28f, NextThreshold = 29f, FameReward = 100f }
            };
            var manualRepo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt, _) = TurnPromptAssembler.Assemble(view, manualRepo);
            Assert(prompt.Contains("match-cumulative / live totals with thresholds raised above your Era-entry baseline"),
                "[L2.3] must explain match-cumulative Era Star counters & Era-entry threshold scaling.");
            string cPanel = EnginePanelInspector.InspectPanel(view, "cultures", null);
            Assert(cPanel.Contains("do NOT reset to 0 on Era advance") && cPanel.Contains("every unmaxed `Next Reward` is real & earnable"),
                $"view_panel(cultures) must clarify non-resetting match-cumulative Era Star counters. Got:\n{cPanel}");
            var ch01 = manualRepo.ReadChapter("01");
            Assert(ch01 != null && ch01.MarkdownContent.Contains("Era Transition Threshold Scaling") && ch01.MarkdownContent.Contains("**Match-Cumulative** Districts"),
                "Manual Chapter 01 must accurately document match-cumulative Era Star counters.");

            // (b) #395: TechnologyForSale discard echoes Boost Research turn-resolution note when mid-turn InvestedScience hasn't ticked yet (and echoes +Sci delta when it has)
            var beforeOsm = BuildBaseEra1View();
            beforeOsm.Technology.CompletedCount = 28;
            beforeOsm.Technology.Queue.Add(new QueuedTechnologyDto { QueueIndex = 0, DefinitionName = "Technology_Era3_05", Cost = 2852f, InvestedScience = 1771.3f });
            beforeOsm.CultureAndCivics.ActiveOsmosisEvents.Add(new CulturalOsmosisDto { PoolAllocationIndex = 1, InfluencerEmpireIndex = 0, OsmosisType = "TechnologyForSale", Details = "Item=Technology_Era3_05" });
            var afterOsmSame = BuildBaseEra1View();
            afterOsmSame.Technology.CompletedCount = 28;
            afterOsmSame.Technology.Queue.Add(new QueuedTechnologyDto { QueueIndex = 0, DefinitionName = "Technology_Era3_05", Cost = 2852f, InvestedScience = 1771.3f });
            var verifyMethod = typeof(SimulationOrderToolHandler).GetMethod("VerifySimulationStateDiff", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var osmTurnEnd = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                1,
                new GameActionCommandDto { ActionId = "o395", ActionType = "resolve_osmosis_event", Parameters = new Dictionary<string, string> { ["eventIndex"] = "1", ["decision"] = "discard" } },
                new GameActionResultDto { Succeeded = true },
                beforeOsm,
                afterOsmSame
            })!;
            Assert(osmTurnEnd.VerifiedOk && osmTurnEnd.Feedback.Contains("Boost Research") && osmTurnEnd.Feedback.Contains("at turn resolution — NOT a no-op"),
                $"TechnologyForSale discard must explain turn-resolution Boost Research commit when mid-turn InvestedScience hasn't ticked yet. Got: {osmTurnEnd.Feedback}");

            // (c) #396: T170 E3 Bibracte replace plan orders Farmers@(42,17) before retained Reservoirs/Commons via Moves=[(2,0)] & CityQueueHandler dispatches reorder_construction (NOT unknown move_construction!)
            var bibExisting = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Extension_Base_Food", TargetTileIndex = 1183, InvestedProduction = 442f },
                new() { QueueIndex = 1, DefinitionName = "Extension_Base_Food", TargetTileIndex = 1411, InvestedProduction = 0f },
                new() { QueueIndex = 2, DefinitionName = "Infrastructure_Food_Family04_02", TargetTileIndex = -1, InvestedProduction = 0f },
                new() { QueueIndex = 3, DefinitionName = "Extension_Era3_MedievalEngland", TargetTileIndex = 1487, InvestedProduction = 0f },
                new() { QueueIndex = 4, DefinitionName = "Extension_Base_PublicOrder", TargetTileIndex = 1794, InvestedProduction = 0f }
            };
            for (int i=0;i<bibExisting.Count;i++) bibExisting[i].ConstructionId=(ulong)(i+1);
            var bibracte = ExplicitQueueView();
            bibracte.Settlements[0].ConstructionQueue=bibExisting;
            var bibMove = EditableQueueToolHandler.MakeQueuePlan(bibracte,"move",
                new() { ["cityId"]="791",["op"]="move",["from"]="2",["to"]="0" },false).Orders.Single();
            Assert(bibMove.ActionType=="reorder_construction" && bibMove.Parameters.Count==4 &&
                   bibMove.Parameters[QueueIdentity.Field]==QueueIdentity.For(bibracte,791) &&
                   bibMove.Parameters["fromIndex"]=="2" && bibMove.Parameters["toIndex"]=="0" &&
                   bibExisting[0].InvestedProduction==442,
                "Bibracte must issue one explicit move without editing other Farmers rows.");

            // (d) #397: ProposeMilitaryAgreement echoes OutboundProposalSent / awaits partner SignAgreement when ActiveTreaties unchanged
            var beforeDip = BuildBaseEra1View();
            beforeDip.Meta.EmpireIndex = 1;
            beforeDip.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 0, DiplomaticState = "Alliance", ActiveAgreements = "AllowHealingAndUpgrade, FreeTrade" });
            var afterDip = BuildBaseEra1View();
            afterDip.Meta.EmpireIndex = 1;
            afterDip.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 0,
                DiplomaticState = "Alliance",
                ActiveAgreements = "AllowHealingAndUpgrade, FreeTrade",
                PendingAgreementProposition = new DiplomaticPropositionDto { InitiatorEmpireIndex = 1, SignerEmpireIndex = 0, Category = "Military", Status = "Proposed" }
            });
            var dipRes = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                1,
                new GameActionCommandDto { ActionId = "d397", ActionType = "diplomatic_action", Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "0", ["action"] = "ProposeMilitaryAgreement" } },
                new GameActionResultDto { Succeeded = true },
                beforeDip,
                afterDip
            })!;
            Assert(dipRes.VerifiedOk &&
                   dipRes.Feedback.Contains("OutboundProposalSent=[Category=`Military`, Status=`Proposed`") &&
                   dipRes.Feedback.Contains("awaits Empire #0's `SignAgreement`"),
                $"ProposeMilitaryAgreement diff must echo OutboundProposalSent awaiting partner acceptance. Got: {dipRes.Feedback}");
        });

        Run("58. Patrol #21 (#398): view_panel(religion) Distinguishes Completed Holy Sites @(x,y) vs Separate InConstruction Holy Sites @(x,y)", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 0;
            view.Meta.WorldWidth = 76;
            view.Religion.StateReligionIndex = 6;
            view.Religion.StateReligionName = "Zoroastrianism";
            view.Religion.StateReligionHolySiteCount = 2;
            view.Settlements[0].Districts = new List<DistrictCompleteState>
            {
                new() { DefinitionName = "Extension_HolySite_Polytheism", LocalizedName = "Obelisk of the Gods", Column = 66, Row = 16 },
                new() { DefinitionName = "Extension_HolySite_Zoroastrism", LocalizedName = "Grand Fire Temple", Column = 67, Row = 23 }
            };
            view.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                EmpireIndex = 0,
                DefinitionName = "Extension_HolySite_Zoroastrism",
                LocalizedName = "Grand Fire Temple",
                Cost = 1200f,
                InvestedResource = 0f,
                Status = "InConstruction",
                TileIndex = 25 * 76 + 58
            });

            string relPanel = EnginePanelInspector.InspectPanel(view, "religion", null);
            Assert(relPanel.Contains("**Holy Sites**: YourStateRelBuilt=`2`") &&
                   relPanel.Contains("Completed (`2`): [Obelisk of the Gods @(66,16); Grand Fire Temple @(67,23)]") &&
                   relPanel.Contains("InConstruction (`1`): [Grand Fire Temple @(58,25) (`0/1200` Ind, `InConstruction`)]"),
                $"view_panel(religion) must list Completed vs InConstruction Holy Sites with distinct (x,y) coords. Got:\n{relPanel}");
        });

        Run("59. Patrol #22 (#399, #400): Build Catalog RawTile vs NetDelta Labeling & Filtering TimedOut/Expired ActiveStatuses", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.WorldWidth = 76;
            view.Settlements[0].SettlementGuid = 815;
            view.Settlements[0].Name = "Memphis";
            view.Settlements[0].Status = "City";
            view.Settlements[0].IsAbleToProduce = true;
            view.Settlements[0].MainTerritoryIndex = 34;
            view.Settlements[0].AttachedTerritoryIndices = new List<int> { 34 };
            view.Settlements[0].ActiveStatuses = new List<ActiveStatusDto>
            {
                new() { DefinitionName = "Status_City_Defiant", RemainingTurns = 0, InitialDuration = 10, TurnWhenApplied = 165, State = "TimedOut" },
                new() { DefinitionName = "Status_City_Learning08", RemainingTurns = 7, InitialDuration = 10, TurnWhenApplied = 172, State = "Running" }
            };
            view.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Extension_Base_Food",
                    LocalizedName = "Farmers Quarter",
                    Category = "Extension",
                    IsAvailable = true,
                    ProductionCost = 524f,
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                    {
                        new() { TileIndex = 14 * 76 + 43, Column = 43, Row = 14, TerritoryIndex = 34, HasExactEngineBreakdown = false, RawTileFims = new FimsDto { Food = 2 } },
                        new() { TileIndex = 15 * 76 + 42, Column = 42, Row = 15, TerritoryIndex = 34, HasExactEngineBreakdown = true, SettlementGain = new FimsDto { Food = 6, Stability = -10 } }
                    }
                }
            };

            // (a) #400: TimedOut Status_City_Defiant (0/10t) must NOT appear as Active; Running Status_City_Learning08 shows exact expiry turn T182
            string stLine = EnginePanelInspector.FormatActiveStatusesLine(view.Settlements[0]);
            Assert(!stLine.Contains("Status_City_Defiant") &&
                   stLine.Contains("Status_City_Learning08") &&
                   stLine.Contains("`7/10`t left, applied T172, expires T182"),
                $"Active Settlement Statuses must filter out TimedOut/0-turn statuses and show expiry turn on Running ones. Got: {stLine}");

            // (b) #399: view_panel(cities) distinguishes RawTile:F:+2 (unhydrated) vs NetDelta:F:+6, Stab:-10 (hydrated) and directs to map_city
            string citiesPanel = EnginePanelInspector.InspectPanel(view, "cities", "815");
            Assert(citiesPanel.Contains("(43,14)[Terr#34, RawTile:F:+2]") &&
                   citiesPanel.Contains("(42,15)[Terr#34, NetDelta:F:+6, Stab:-10]") &&
                   citiesPanel.Contains("`RawTile:` = center-hex base yield ONLY") &&
                   !citiesPanel.Contains("Status_City_Defiant"),
                $"view_panel(cities) must clearly distinguish RawTile vs NetDelta and omit TimedOut statuses. Got:\n{citiesPanel}");
        });

        Run("60. Patrol #24 (#401, #402, #403): Agrarian Star Formula & Fixed 100 Growth Box Clarity + Single-City IndustryMode/ScienceMode Pre-Flight Guard", () =>
        {
            var view = BuildBaseEra1View();
            view.EraAndCulture.CurrentEraIndex = 3;
            view.EraAndCulture.AffinityOrientation = "Builder";
            view.EraAndCulture.AffinityStatus = new Dictionary<string, string>
            {
                ["Orientation"] = "Builder",
                ["Ability"] = "builder_industry_mode"
            };
            view.Settlements = new List<SettlementCompleteState>
            {
                new() { SettlementGuid = 815, Name = "Memphis", Status = "City", IndustryModeActive = true, CityFlags = "IndustryMode", Population = 9f, PopulationLimit = 28f, GrowthStock = 25f, GrowthLimit = 100f },
                new() { SettlementGuid = 2184, Name = "Lakamha'", Status = "City", IndustryModeActive = false, CityFlags = "None", Population = 5f, PopulationLimit = 24f, GrowthStock = 40f, GrowthLimit = 100f }
            };

            // (a) #403: Pre-flight blocks builder_industry_mode on Lakamha' (2184) while Memphis (815) already has INDUSTRY_MODE_ACTIVE
            var cmd = new GameActionCommandDto
            {
                ActionId = "aff_403",
                ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string> { ["ability"] = "builder_industry_mode", ["settlementGuid"] = "2184" }
            };
            string? err = SimulationOrderToolHandler.ValidateAgainstLiveState(cmd, view);
            Assert(err != null &&
                   err.Contains("CityModeAlreadyActiveElsewhere") &&
                   err.Contains("at most ONE City per empire") &&
                   err.Contains("Memphis") && err.Contains("cityId=815"),
                $"use_affinity(builder_industry_mode) on 2nd city while Memphis is active must return CityModeAlreadyActiveElsewhere. Got: {err}");

            // Toggling OFF on Memphis itself (815) must NOT be blocked by CityModeAlreadyActiveElsewhere
            var toggleOffCmd = new GameActionCommandDto
            {
                ActionId = "aff_403_off",
                ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string> { ["ability"] = "builder_industry_mode", ["settlementGuid"] = "815" }
            };
            string? offErr = SimulationOrderToolHandler.ValidateAgainstLiveState(toggleOffCmd, view);
            Assert(offErr == null || !offErr.Contains("CityModeAlreadyActiveElsewhere"),
                $"Toggling off IndustryMode on Memphis (815) itself must not trigger CityModeAlreadyActiveElsewhere. Got: {offErr}");

            // (b) #401/#402/#403: [L1.2], [L2.3], and [L2.4] surface Agrarian formula (0 net change for PopCost=1 unit), live GrowthLimit, PopCap=+1/Quarter, and max 1 IndustryMode city!
            var manualRepo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt, _) = TurnPromptAssembler.Assemble(view, manualRepo);
            Assert(prompt.Contains("`TotalPop = CitiesPop + ArmiesPop`") &&
                   prompt.Contains("`0` net change") &&
                   prompt.Contains("ActiveModeCity=`Memphis` (`cityId=815` — max 1 City at a time empire-wide") &&
                   prompt.Contains("`GrowthStock` uses each settlement’s `GrowthLimit`") &&
                   prompt.Contains("cap=total Workplace slots; +1/standard Quarter"),
                "[L1.2]/[L2.3]/[L2.4] must clearly document Agrarian PopCost=1 zero-net rule, live GrowthLimit, PopCap, and single-city IndustryMode limit.");
        });

        Run("61. Patrol #25 (#404, #405, #406): Merchant Power Investor in use_affinity (Extracted+Unextracted, InfluenceCost), auto_explore ZeroLandFrontiers Warning & Embarked Unit LandStr/LandMP Reporting", () =>
        {
            // (a) #404: Merchant Power Investor mounts use_affinity & develop_deposit even with ONLY already-extracted deposits, routes extracted->buyout=false & unextracted->buyout=true, blocks unrevealed deposits (FoW-safe), verifies Money gain, and relabels InfluenceCost in [L2.3]
            var mView = BuildBaseEra1View();
            mView.Meta.WorldWidth = 80;
            mView.Meta.WorldHeight = 40;
            mView.EraAndCulture.AffinityOrientation = "Merchant";
            mView.EraAndCulture.AffinityStatus["Orientation"] = "Merchant";
            mView.EraAndCulture.AffinityStatus["Ability"] = "develop_deposit (Power Investor)";
            mView.EraAndCulture.AffinityStatus["CooldownTurns"] = "0";
            mView.EraAndCulture.AffinityStatus["MoneyCost"] = "10";
            mView.EraAndCulture.AffinityStatus["FailureFlags"] = "None";
            mView.Economy.InfluenceStock = 100f;
            mView.Economy.MoneyStock = 500f;
            mView.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Luxury21", LocalizedName = "Incense", HasAppeared = true, IsExtractionUnlocked = true });
            mView.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Luxury12", LocalizedName = "Sage", HasAppeared = true, IsExtractionUnlocked = true });
            mView.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Strategic07", LocalizedName = "Aluminium", HasAppeared = false, IsExtractionUnlocked = false });
            mView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 1, OtherEmpireName = "Greeks", DiplomaticState = "Alliance" });

            int extTile = 2 * 80 + 72;   // (72,2) extracted own Incense
            int unextTile = 15 * 80 + 74; // (74,15) unextracted allied Sage
            int hiddenTile = 3 * 80 + 71; // (71,3) unrevealed future-era Aluminium
            mView.Map.ExploredTerritories.Add(new()
            {
                TerritoryIndex = 10,
                OwnerEmpireIndex = 0,
                SettlementStatus = "City",
                ExploredResourceDeposits = new List<ResourceDepositDto>
                {
                    new() { DepositIndex = 1, ResourceName = "Resource21", LocalizedResourceName = "Incense", TileIndex = extTile, Column = 72, Row = 2, TerritoryIndex = 10, HasExtractor = true, OwnerEmpireIndex = 0 },
                    new() { DepositIndex = 4, ResourceName = "Resource07", LocalizedResourceName = "Aluminium", TileIndex = hiddenTile, Column = 71, Row = 3, TerritoryIndex = 10, HasExtractor = false, OwnerEmpireIndex = 0 }
                }
            });
            mView.Map.ExploredTerritories.Add(new()
            {
                TerritoryIndex = 4,
                OwnerEmpireIndex = 1,
                SettlementStatus = "City",
                ExploredResourceDeposits = new List<ResourceDepositDto>
                {
                    new() { DepositIndex = 2, ResourceName = "Resource12", LocalizedResourceName = "Sage", TileIndex = unextTile, Column = 74, Row = 15, TerritoryIndex = 4, HasExtractor = false, OwnerEmpireIndex = 1 }
                }
            });
            mView.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = extTile, Column = 72, Row = 2, TerritoryIndex = 10, ResourceDepositIndex = 1, ResourceDepositName = "Resource21" });
            mView.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = unextTile, Column = 74, Row = 15, TerritoryIndex = 4, ResourceDepositIndex = 36, ResourceDepositName = "Resource12" });
            mView.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = hiddenTile, Column = 71, Row = 3, TerritoryIndex = 10, ResourceDepositIndex = 4, ResourceDepositName = "Resource07" });

            // Even with ONLY own extracted deposit (remove unextracted foreign terr temporarily), Merchant Power Investor MUST mount!
            var savedTerrs = mView.Map.ExploredTerritories.ToList();
            mView.Map.ExploredTerritories.RemoveAt(mView.Map.ExploredTerritories.Count - 1);
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity", mView).IsAvailable &&
                   ActionAvailabilityEvaluator.EvaluateToolAvailability("develop_deposit", mView).IsAvailable,
                "Merchant Power Investor must mount both use_affinity and develop_deposit when already-extracted revealed deposits exist.");
            mView.Map.ExploredTerritories = savedTerrs;

            // A historical map without a current Power Investor quote cannot authorize an order.
            var attempts=new[]{("72","2"),("74","15"),("71","3")};
            foreach (var (x,y) in attempts)
            {
                var denied=SimulationOrderToolHandler.TranslateToBridgeCommand("mpi","use_affinity",
                    new(){{"ability","merchant_power_investor"},{"x",x},{"y",y}},mView);
                Assert(denied.Cmd==null && denied.Error!=null && !denied.Error.Contains("Aluminium"),
                    "Unquoted investment or unrevealed resource.");
            }
            var current=FieldView(0);
            current.Meta.WorldWidth=80;current.Meta.WorldHeight=46;current.Map.TotalWorldTiles=80*46;
            current.EraAndCulture.AffinityOrientation="Merchant";
            current.Economy.Resources=[new(){MapResourceName="Resource21",HasAppeared=true},new(){MapResourceName="Resource12",HasAppeared=true}];
            current.Economy.InfluenceStock=10;
            var existing=new ResourceDepositDto{TerritoryIndex=10,OwnerEmpireIndex=0,TileIndex=extTile,Column=72,Row=2,
                ResourceName="Resource21",DepositIndex=1,ExtractorStateKnown=true,HasExtractor=true,IsRansacked=false};
            var unbuilt=new ResourceDepositDto{TerritoryIndex=4,OwnerEmpireIndex=1,TileIndex=unextTile,Column=74,Row=15,
                ResourceName="Resource12",DepositIndex=36,ExtractorStateKnown=true,HasExtractor=false,IsRansacked=false};
            current.Map.ExploredTerritories=[new(){TerritoryIndex=10,OwnerEmpireIndex=0,ExploredResourceDeposits=[existing]},
                new(){TerritoryIndex=4,OwnerEmpireIndex=1,ExploredResourceDeposits=[unbuilt]}];
            current.Map.ExploredHexTiles.Add(new(){TileIndex=unextTile,Column=74,Row=15,ResourceDepositIndex=36,VisibilityState="LiveVisible"});
            current.EraAndCulture.PowerInvestor=new(){ViewerEmpireIndex=0,Turn=current.Meta.Turn,FailureFlags="None",CompletedInvestments=0,
                InfluenceCost=10,Deposits=[new(){ViewerEmpireIndex=0,OwnerEmpireIndex=0,TileIndex=extTile,Resource="Resource21",
                        DepositIndex=1,Outcome="InvestInMyExtractor",FailureFlags="None",AffinityFlags="None",InfluenceCost=10},
                    new(){ViewerEmpireIndex=0,OwnerEmpireIndex=1,TileIndex=unextTile,Resource="Resource12",
                        DepositIndex=36,Outcome="BuildExtractorForOtherMajor",FailureFlags="None",AffinityFlags="None",InfluenceCost=10}]};
            GameActionCommandDto? Invest(string x,string y)=>SimulationOrderToolHandler.TranslateToBridgeCommand("mpi",
                "use_affinity",new(){{"ability","merchant_power_investor"},{"x",x},{"y",y}},current).Cmd;
            var paid=Invest("72","2");var build=Invest("74","15");
            Assert(paid?.Parameters["depositIndex"]=="1" && paid.Parameters["buyout"]=="false" &&
                build?.Parameters["depositIndex"]=="36" && build.Parameters["buyout"]=="true" && Invest("71","3")==null,
                "Use the global deposit index and quoted outcome without revealing undiscovered resources.");
            unbuilt.DepositIndex=2;
            Assert(Invest("74","15")==null,"Territory-local index replaced the global deposit reference.");

            // [L2.3] relabels MoneyCost -> InfluenceCost & surfaces merchant_power_investor
            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (mPrompt, _) = TurnPromptAssembler.Assemble(mView, repo);
            Assert(mPrompt.Contains("InfluenceCost=`10`") &&
                   mPrompt.Contains("merchant_power_investor"),
                "[L2.3] must relabel Merchant Power Investor cost as InfluenceCost and expose merchant_power_investor.");

            // (b) #405: auto_explore on CanLostAtSea army with 0 Land frontiers and >=1 DeepWater frontier succeeds with factual warning
            var expView = BuildBaseEra1View();
            expView.Meta.WorldWidth = 10;
            expView.Meta.WorldHeight = 10;
            expView.Meta.WorldWrap = false;
            expView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 3279, Column = 1, Row = 1, TileIndex = 11, TerritoryIndex = 1,
                IsAutoExplore = true, CanMoveOnWater = true, CanLostAtSea = true, MovementSpeed = 4f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 1, DefinitionName = "LandUnit_Era2_Common_Swordsmen", CombatStrength = 25, MovementRatio = 1f } }
            });
            // Explored map: 1 surrounded Land hex (no cloud neighbor) + 1 DeepWater hex bordering unexplored cloud
            expView.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 11, Column = 1, Row = 1, IsWater = false, NodeFlags = "Stoppable",
                Neighbors = new() { new() { Direction = "E", TileIndex = 12, Column = 2, Row = 1 } }
            });
            expView.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 12, Column = 2, Row = 1, IsWater = true, MovementType = "DeepWater", TerrainType = "TerrainType_Ocean", NodeFlags = "Stoppable, WaterNode",
                Neighbors = new()
                {
                    new() { Direction = "W", TileIndex = 11, Column = 1, Row = 1 },
                    new() { Direction = "E", TileIndex = 13, Column = 3, Row = 1 } // unexplored cloud!
                }
            });
            var autoCmd = new GameActionCommandDto { ActionId = "ae_405", ActionType = "toggle_auto_explore", Parameters = new Dictionary<string, string> { ["armyGuid"] = "3279", ["enabled"] = "true" } };
            var (aeOk, aeMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(0, autoCmd, new GameActionResultDto { Succeeded = true }, expView, expView);
            Assert(aeOk && aeMsg.Contains("ZeroLandFrontiers_CanLostAtSea") && aeMsg.Contains("DeepWaterOcean=1"),
                $"auto_explore with 0 Land frontiers & CanLostAtSea=True must succeed with factual DeepWater frontier warning. Got ok={aeOk}, msg={aeMsg}");

            // (c) #406: Embarked Land unit (Horsemen -> Knights at sea) surfaces SeaStr=15 + LandStr=26->36, LandMP=6, SeaMP=2 across HUD, panel, and upgrade diff
            var embBefore = BuildBaseEra1View();
            embBefore.Economy.MoneyStock = 934.7f;
            embBefore.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 845, Column = 0, Row = 10, TerritoryIndex = 4, Flags = "AtSea",
                CombatStrength = 15f, MovementSpeed = 2f, Upkeep = 6f, IsOnWater = true, CanMoveOnWater = true, CanLostAtSea = true, SpawnType = "Land",
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 804, DefinitionName = "LandUnit_Era2_Common_Horsemen", LocalizedName = "Horsemen", CombatStrength = 15f, LandCombatStrength = 26f, LandSpeed = 6f, NavalSpeed = 2f, HealthRatio = 1f, MovementRatio = 1f, Upkeep = 6f, IsEmbarked = true }
                }
            });
            var embAfter = BuildBaseEra1View();
            embAfter.Economy.MoneyStock = 134.7f;
            embAfter.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 845, Column = 0, Row = 10, TerritoryIndex = 4, Flags = "AtSea",
                CombatStrength = 15f, MovementSpeed = 2f, Upkeep = 14f, IsOnWater = true, CanMoveOnWater = true, CanLostAtSea = true, SpawnType = "Land",
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 804, DefinitionName = "LandUnit_Era3_Common_Knights", LocalizedName = "Knights", CombatStrength = 15f, LandCombatStrength = 36f, LandSpeed = 6f, NavalSpeed = 2f, HealthRatio = 1f, MovementRatio = 1f, Upkeep = 14f, IsEmbarked = true }
                }
            });
            var upgCmd = new GameActionCommandDto { ActionId = "upg_406", ActionType = "upgrade_units", Parameters = new Dictionary<string, string> { ["entityGuid"] = "845", ["unitGuids"] = "804" } };
            var (upgOk, upgMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(0, upgCmd, new GameActionResultDto { Succeeded = true }, embBefore, embAfter);
            string milPanel = EnginePanelInspector.InspectPanel(embAfter, "military", null);
            var (embPrompt, _) = TurnPromptAssembler.Assemble(embAfter, repo);
            Assert(upgOk && upgMsg.Contains("LandStr=`26 -> 36`") && upgMsg.Contains("LandMP=6") && upgMsg.Contains("SeaMP=2") && upgMsg.Contains("Upkeep=`6 -> 14/t`"),
                $"Embarked upgrade diff must show LandStr=26->36, LandMP=6, SeaMP=2, Upkeep=6->14. Got ok={upgOk}, msg={upgMsg}");
            Assert(milPanel.Contains("[EMBARKED Transport: AtSeaStr=`15`, LandStr=`36`, SeaMP=`2`, LandMP=`6`]") &&
                   embPrompt.Contains("[EMBARKED Transport; LandStr=`36`, LandMP=`6`, SeaMP=`2`]"),
                $"view_panel(military) and [L2.9] must display embarked LandStr/LandMP/SeaMP alongside Transport Str. Got panel:\n{milPanel}");
        });

    }
}
