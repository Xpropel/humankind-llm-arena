using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPatrolTests_89_95(Action<string, Action> Run)
    {
        Run("89. Patrol #54 (#528-#539): Single city_queue move, Uncapped Stability Sum Fix, Infra Tier Prereq Diagnostics, Wondrous Manufactory Tooltips, Era Star Need Delta, Visible Foreign Army move_army/map_route Guard, Zero-Tile Reforestation Filter, Overpop Workplaces & Disband Subset Hardening", () =>
        {
            // (a) #528. No permutation expands into a sequence of hidden moves.
            foreach (string order in new[] { "[7,8,9]", "[3,3]", "[10]" })
                RejectQueueInput(BuildBaseEra1View(),false,new() { ["op"]="reorder",["cityId"]="791",["order"]=order });
            string queueSchema = System.Text.Json.JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["city_queue"].OpenAiDefinition);
            int cqBytes = System.Text.Encoding.UTF8.GetByteCount(queueSchema);
            Assert(queueSchema.Contains("\"move\"") && !queueSchema.Contains("\"reorder\"") && cqBytes < 1400,
                $"#528 city move schema invalid. bytes={cqBytes}");

            // (b) #529: ComputeUncappedStabilitySum strips folded Settlement cap-clamp so resolve_osmosis_event reports true 256% (not 100%)
            var agraBefore = BuildBaseEra1View();
            agraBefore.CultureAndCivics.ActiveOsmosisEvents.Add(new CulturalOsmosisDto { PoolAllocationIndex = 0, InfluencerEmpireIndex = 0, OsmosisType = "CivicsShakedown", Details = "Civic=Civics_Economy03, Choice=0" });
            agraBefore.Settlements[0].Name = "Agra";
            agraBefore.Settlements[0].StabilityTarget = 100f;
            agraBefore.Settlements[0].StabilityBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Settlement", Gain = 40f }, new() { Label = "ClampMax", Gain = -206f },
                new() { Label = "Luxuries", Gain = 266f }
            };
            var agraAfter = BuildBaseEra1View();
            agraAfter.Settlements[0].Name = "Agra";
            agraAfter.Settlements[0].StabilityTarget = 100f;
            agraAfter.Settlements[0].ActiveStatuses = new List<ActiveStatusDto> { new() { DefinitionName = "Status_City_Defiant", RemainingTurns = 10 } };
            agraAfter.Settlements[0].StabilityBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Settlement", Gain = 40f }, new() { Label = "ClampMax", Gain = -156f },
                new() { Label = "Luxuries", Gain = 266f },
                new() { Label = "Effect_Status_City_Defiant", Gain = -50f }
            };
            decimal? trueUncapped = EnginePanelInspector.ComputeUncappedStabilitySum(agraAfter.Settlements[0]);
            var verifyMethod = typeof(SimulationOrderToolHandler).GetMethod("VerifySimulationStateDiff", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var agraOsmRes = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                3,
                new GameActionCommandDto { ActionId = "o529", ActionType = "resolve_osmosis_event", Parameters = new Dictionary<string, string> { ["decision"] = "discard" } },
                new GameActionResultDto { Succeeded = true },
                agraBefore,
                agraAfter
            })!;
            Assert(trueUncapped==256m &&
                   agraOsmRes.VerifiedOk &&
                   agraOsmRes.Feedback.Contains("uncapped sum=`256%` -> clamped Target=`100%`"),
                $"#529 uncapped stability sum fix failed. trueUncapped={trueUncapped}, msg={agraOsmRes.Feedback}");

            // (c) #530 & #532: Same-city Infrastructure family prerequisite diagnostics (Academy needs University BUILT, not merely queued)
            var infChainView = BuildBaseEra1View();
            var kerma = infChainView.Settlements[0];
            kerma.Name = "Kerma";
            kerma.BuiltInfrastructures = new List<BuiltInfrastructureDto>
            {
                new() { DefinitionName = "Infrastructure_Science_Family02_01", LocalizedName = "School" }
            };
            kerma.ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Infrastructure_Science_Family02_02", LocalizedName = "University", ProductionCost = 2400f, InvestedProduction = 600f, TargetTileIndex = -1 }
            };
            var (acadCode, acadMsg) = EditableQueueToolHandler.DiagnoseMissingCityConstructible(kerma, infChainView, "Infrastructure_Science_Family02_03", "add", 0);
            var (builtCode, builtMsg) = EditableQueueToolHandler.DiagnoseMissingCityConstructible(kerma, infChainView, "Infrastructure_Science_Family02_01", "add", 0);
            var (queuedCode, queuedMsg) = EditableQueueToolHandler.DiagnoseMissingCityConstructible(kerma, infChainView, "Infrastructure_Science_Family02_02", "add", 0);
            string mapAcad = LiveMapDatabase.ExecuteMapCity(infChainView, kerma.SettlementGuid.ToString(), "Infrastructure_Science_Family02_03");
            Assert(acadCode == "UnknownConstructible" && !acadMsg.Contains("Infrastructure_Science_Family02_02") &&
                   builtCode == "AlreadyBuiltInCity" && builtMsg.Contains("ALREADY built") &&
                   queuedCode == "AlreadyQueuedInCity" && queuedMsg.Contains("ALREADY queued") &&
                   !mapAcad.Contains("Same-City Infrastructure Chain Prerequisite") && mapAcad.Contains("CatalogReason="),
                $"#530/#532 infra prereq diagnosis failed. acad={acadCode}:{acadMsg}\nmap={mapAcad}");

            // (d) #531: Extension_Wondrous_Resource13/18/28 resolve real mechanical effects & NotEnoughLuxuryResources explains Resource Supremacy
            string? coffeeDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Extension_Wondrous_Resource13", 200);
            string? marbleDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Extension_Wondrous_Resource18", 200);
            string? leadDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Extension_Wondrous_Resource28", 200);
            var wondView = BuildBaseEra1View();
            wondView.Economy.Resources = new()
            {
                new() { Name = "Luxury25", MapResourceName = "Resource25", HasAppeared = true,
                    WondrousDefinitionName = "Extension_Wondrous_Resource25", ResourceDepositSupremacyRatio = 0.5f }
            };
            wondView.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Extension_Wondrous_Resource25", LocalizedName = "Gemstone Manufactory", Category = "Extension",
                    IsAvailable = false, FailureFlags = "NotEnoughStrategicOrLuxuryResources, NotEnoughLuxuryResources", ProductionCost = 200f
                }
            };
            string wondPanel = EnginePanelInspector.InspectPanel(wondView, "cities", wondView.Settlements[0].SettlementGuid.ToString());
            Assert(!string.IsNullOrWhiteSpace(coffeeDesc) && !string.IsNullOrWhiteSpace(marbleDesc) && !string.IsNullOrWhiteSpace(leadDesc) &&
                   coffeeDesc.Contains("Food", StringComparison.OrdinalIgnoreCase) &&
                   marbleDesc.Contains("Industry", StringComparison.OrdinalIgnoreCase) &&
                   leadDesc.Contains("Science", StringComparison.OrdinalIgnoreCase) &&
                   wondPanel.Contains("Resource Supremacy") && wondPanel.Contains(">=50%"),
                $"#531 Wondrous Manufactory effect/unlock clarity failed. coffee={coffeeDesc}, marble={marbleDesc}, lead={leadDesc}\nPanel:\n{wondPanel}");

            // (e) #533 & #536 & #539: Era Star [need +X] delta & Overpopulated City SlotsFilled [ALL FULL] + NO legal job->toJob transfer
            var stView = BuildBaseEra1View();
            stView.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new() { DefinitionName = "Fame_EraStar_Merchant", Orientation = "Merchant", UnlockedLevel = 0, MaxLevel = 3, CurrentScore = 13450f, NextThreshold = 75513f, AllThresholds = new List<float?> { 75513f, 138113f, 200713f }, FameReward = 120f }
            };
            stView.Settlements[0].Population = 40;
            stView.Settlements[0].PopulationLimit = 38;
            stView.Settlements[0].Workplaces = new List<WorkplaceSlotDto>
            {
                new() { WorkplaceType = "Food", AssignedPopulation = 11, MaxSlots = 11, GainPerPopulation = 6f },
                new() { WorkplaceType = "Industry", AssignedPopulation = 10, MaxSlots = 10, GainPerPopulation = 6f },
                new() { WorkplaceType = "Money", AssignedPopulation = 8, MaxSlots = 8, GainPerPopulation = 6f },
                new() { WorkplaceType = "Science", AssignedPopulation = 9, MaxSlots = 9, GainPerPopulation = 6f }
            };
            var (stPrompt, _) = TurnPromptAssembler.Assemble(stView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            string stCityPanel = EnginePanelInspector.InspectPanel(stView, "cities", stView.Settlements[0].SettlementGuid.ToString());
            Assert(stPrompt.Contains("[need `+62063`]") &&
                   stPrompt.Contains("accrues positive `MoneyNet` income") &&
                   stPrompt.Contains("SlotsFilled=`38/38` [ALL FULL]") &&
                   stPrompt.Contains("NO legal `city_workers` `job->toJob` transfer") &&
                   stCityPanel.Contains("SlotsFilled=`38/38` [ALL FULL]"),
                $"#533/#536/#539 Era Star delta or Overpop Workplaces failed.\nCitiesPanel:\n{stCityPanel}");

            // (f) #534: Visible foreign army occupancy blocked cleanly in LiveStateValidator & map_route (100% FoW-safe)
            var mvView = BuildBaseEra1View();
            mvView.Meta.WorldWidth = 80;
            mvView.Meta.WorldHeight = 44;
            int t51_11 = 11 * 80 + 51;
            mvView.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 2764, Column = 50, Row = 11, TileIndex = 11 * 80 + 50, CanMoveOnWater = true, MovementSpeed = 6f, Units = new List<UnitCompleteState> { new() { UnitGuid = 1, MovementRatio = 1f } } }
            };
            mvView.Military.VisibleForeignArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 2938, OwnerEmpireIndex = 3, Column = 51, Row = 11, TileIndex = t51_11, CombatStrength = 185f, Units = new List<UnitCompleteState> { new() { UnitGuid = 11 } } }
            };
            var mvForeignCmd = new GameActionCommandDto { ActionId = "mf1", ActionType = "move_army", Parameters = new Dictionary<string, string> { ["armyGuid"] = "2764", ["tileIndex"] = t51_11.ToString() } };
            string? foreignErr = SimulationOrderToolHandler.ValidateAgainstLiveState(mvForeignCmd, mvView);
            string routeForeign = LiveMapDatabase.FormatRoutePreview(mvView, mvView.Military.OwnArmies[0], 51, 11, null);
            Assert(foreignErr != null && foreignErr.Contains("DestinationOccupiedByForeignArmy") && foreignErr.Contains("2938") &&
                   routeForeign.Contains("OCCUPIED BY VISIBLE FOREIGN ARMY") && routeForeign.Contains("2938"),
                $"#534 visible foreign army guard failed. err={foreignErr}\nroute={routeForeign}");

            // (g) #535 & #538: Zero-ValidPlacementTiles Extension_Base_Reforestation omitted from Selectable Build Summary;
            // map_city header clarifies excluded queued sites + TotalInclQueuedSameType
            var refView = BuildBaseEra1View();
            refView.Meta.WorldWidth = 80;
            int qHex = 10 * 80 + 12;
            int freeHex = 10 * 80 + 11;
            refView.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Extension_Base_Science", LocalizedName = "Research Quarter", TargetTileIndex = qHex, TargetColumn = 12, TargetRow = 10, ProductionCost = 900f },
                new() { QueueIndex = 1, DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter", TargetTileIndex = 10 * 80 + 13, TargetColumn = 13, TargetRow = 10, ProductionCost = 900f }
            };
            refView.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>
            {
                new() { DefinitionName = "Extension_Base_Reforestation", LocalizedName = "Forest", Category = "Extension", IsAvailable = true, ProductionCost = 500f, ValidPlacementTiles = new List<DistrictPlacementOptionDto>() },
                new()
                {
                    DefinitionName = "Extension_Base_Science", LocalizedName = "Research Quarter", Category = "Extension", IsAvailable = true, ProductionCost = 900f,
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                    {
                        new() { TileIndex = freeHex, Column = 11, Row = 10, TerritoryIndex = refView.Settlements[0].MainTerritoryIndex, RawTileFims = new FimsDto { Science = 5f } }
                    }
                }
            };
            refView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = freeHex, Column = 11, Row = 10, TerritoryIndex = refView.Settlements[0].MainTerritoryIndex, VisibilityState = "Visible" }
            };
            string compactSum535 = EnginePanelInspector.FormatCityCompactBuildSummary(refView.Settlements[0], refView);
            string mapCity538 = LiveMapDatabase.ExecuteMapCity(refView, refView.Settlements[0].SettlementGuid.ToString(), "Extension_Base_Science");
            Assert(!compactSum535.Contains("Extension_Base_Reforestation") &&
                   compactSum535.Contains("Extension_Base_Science") &&
                   mapCity538.Contains("excluded from Additional TotalValidHexes above; TotalInclQueuedSameType=`2`"),
                $"#535/#538 zero-tile filter or map_city header clarity failed.\nCompact:\n{compactSum535}\nMapCity:\n{mapCity538}");

            // (h) #537: army_upkeep(op="disband", units=subset) routes safely to disband_units on v0.5+ and rejects invalid unitGuid without whole-army fallback
            var dView = BuildBaseEra1View();
            dView.Meta.BridgeVersion = "0.5.8";
            dView.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 2938, Column = 51, Row = 11,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 101, DefinitionName = "LandUnit_Era2_Gaesati" },
                        new() { UnitGuid = 102, DefinitionName = "LandUnit_Era2_Gaesati" },
                        new() { UnitGuid = 103, DefinitionName = "LandUnit_Era4_Musketeers" }
                    }
                }
            };
            var (subErr, subCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "d1", "army_upkeep", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["op"] = "disband", ["armyId"] = "2938", ["units"] = "101, 102"
                }, dView);
            var (badErr, badCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "d2", "army_upkeep", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["op"] = "disband", ["armyId"] = "2938", ["units"] = "99999"
                }, dView);
            Assert(subErr == null && subCmd?.ActionType == "disband_units" && subCmd.Parameters["unitGuids"] == "101,102" &&
                   badErr != null && badErr.Contains("ArmyRosterChanged") && badCmd == null,
                $"#537 disband subset hardening failed. sub={subErr}/{subCmd?.ActionType}, bad={badErr}");
        });

        Run("90. Patrol #55 (#540-#549): AlreadyBuilt vs AlreadyQueued Constructible Lock, Labor Charter PopBuyout Banner, CityStarvation Name+(x,y) & Overpop Rule, Wonders No-Claimable Threshold, & Copper Infra/EmpireBonus + Trade Upkeep/Ghana Trait Parity", () =>
        {
            // (a) #540 & #544: Locked menu distinguishes AlreadyBuiltInCity from AlreadyQueuedInCity (not opaque UniqueConstructibleInConstruction)
            var lockView = BuildBaseEra1View();
            lockView.Settlements[0].BuiltInfrastructures = new List<BuiltInfrastructureDto>
            {
                new() { DefinitionName = "Infrastructure_Industry_Family02_01", LocalizedName = "Lumber Yard" }
            };
            lockView.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Infrastructure_Industry_Family02_01", LocalizedName = "Lumber Yard", Category = "Infrastructure",
                    IsAvailable = false, FailureFlags = "UniqueConstructibleInConstruction", ProductionCost = 200f
                }
            };
            string lockCitiesPanel = EnginePanelInspector.InspectPanel(lockView, "cities", lockView.Settlements[0].SettlementGuid.ToString());
            Assert(lockCitiesPanel.Contains("`AlreadyBuiltInCity`") && !lockCitiesPanel.Contains("Lumber Yard (`Infrastructure_Industry_Family02_01`) [`UniqueConstructibleInConstruction`"),
                $"#544 locked menu must label built infrastructure as AlreadyBuiltInCity. Got:\n{lockCitiesPanel}");

            // (b) #542: Labor Charter (Era 5 Encyclopedia) surfaces explicit PopBuyout=DISABLED banner on Active Construction Queue in [L2.4] & view_panel(cities)
            var popPolicyView = BuildBaseEra1View();
            popPolicyView.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new() { DefinitionName = "Technology_Era1_08", LocalizedName = "Masonry", EraIndex = 1, State = "Completed" },
                new() { DefinitionName = "Technology_Era5_01", LocalizedName = "Encyclopedia", EraIndex = 5, State = "Completed" }
            };
            popPolicyView.Meta.BlockedEmpireActions=[new(){ActionTypeName="BuyoutWithPopulation",FailureFlags="ActionProhibited"}];
            popPolicyView.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Infrastructure_Science_Family01_02", LocalizedName = "Inventor's Workshop", ProductionCost = 1000f, BuyoutMoneyCost = 3500f, BuyoutPopulationCost = 0f, TargetTileIndex = -1 }
            };
            var (popPrompt, _) = TurnPromptAssembler.Assemble(popPolicyView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            string popCitiesPanel = EnginePanelInspector.InspectPanel(popPolicyView, "cities", popPolicyView.Settlements[0].SettlementGuid.ToString());
            Assert(popPrompt.Contains("PopBuyout=DISABLED (ActionProhibited") &&
                   popCitiesPanel.Contains("PopBuyout=DISABLED (ActionProhibited"),
                $"#542 Labor Charter PopBuyout=DISABLED banner missing.\nCitiesPanel:\n{popCitiesPanel}");

            // (c) #545: CityStarvation [SettlementGUID=3300] enriches with City Name + (x,y), and overpop Workplaces states factual 0-yield / -16 Food / Agrarian rule
            var starvView = BuildBaseEra1View();
            starvView.Settlements[0].SettlementGuid = 3300;
            starvView.Settlements[0].Name = "Iol";
            starvView.Settlements[0].Column = 44;
            starvView.Settlements[0].Row = 19;
            starvView.Settlements[0].Population = 25;
            starvView.Settlements[0].PopulationLimit = 16;
            starvView.Settlements[0].Workplaces = new List<WorkplaceSlotDto>
            {
                new() { WorkplaceType = "Food", AssignedPopulation = 4, MaxSlots = 4, GainPerPopulation = 6f },
                new() { WorkplaceType = "Industry", AssignedPopulation = 4, MaxSlots = 4, GainPerPopulation = 6f },
                new() { WorkplaceType = "Money", AssignedPopulation = 4, MaxSlots = 4, GainPerPopulation = 6f },
                new() { WorkplaceType = "Science", AssignedPopulation = 4, MaxSlots = 4, GainPerPopulation = 6f }
            };
            starvView.Meta.Turn = 287; // Match the notification's observation turn.
            starvView.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new()
                {
                    NotificationId = 801, Turn = 287, Category = "CityStarvation",
                    Summary = "CityStarvation [SettlementGUID=3300]",
                    Fields = new Dictionary<string, string> { ["SettlementGUID"] = "3300" }
                }
            };
            var (starvPrompt, _) = TurnPromptAssembler.Assemble(starvView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(starvPrompt.Contains("SettlementGUID=3300 (Iol @ (44,19))") &&
                   starvPrompt.Contains("over-cap citizens produce `0` specialist yields") &&
                   starvPrompt.Contains("Agrarian`/`Farmer` Pop"),
                $"#545 CityStarvation enrichment or overpop factual rule missing.\nPrompt excerpt:\n{starvPrompt[..Math.Min(4000, starvPrompt.Length)]}");

            // (d) #546: Wonders panel uses "Wonder Claim Threshold=... (no claim currently purchasable)" when ClaimableNow=0
            var won546 = BuildBaseEra1View();
            won546.Economy.InfluenceStock = 5000f;
            won546.WondersAndProjects.WonderClaimInfluenceThreshold = 1050f;
            won546.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto>
            {
                new() { DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat", LocalizedName = "Angkor Wat", EraIndex = 3, ClaimedByEmpireIndex = 0, Status = "InConstruction", CanClaimNow = false },
                new() { DefinitionName = "Extension_ArtificialWonder_Era6_SydneyOperaHouse", LocalizedName = "Sydney Opera House", EraIndex = 6, ClaimedByEmpireIndex = -1, Status = "Available", CanClaimNow = false, ClaimFailureFlags = "ArtificialWonderLockedByEra, OtherArtificialWonderInConstruction" }
            };
            string wonPanel546 = EnginePanelInspector.InspectPanel(won546, "wonders", null);
            Assert(wonPanel546.Contains("Wonder Claim Threshold=`1050` Inf (no claim currently purchasable)") &&
                   wonPanel546.Contains("ClaimableNow=0"),
                $"#546 Wonders no-claimable header wording failed.\nPanel:\n{wonPanel546}");

            // (e) #547 & #548: report access without assigning the difference to an unknown source.
            // Ghana Legacy Trait + Foundry Infrastructure tooltips humanize ResourceAccessProduced & SumOf*ResourceAccessCount cleanly,
            // and Economy ForeignTradeLicenseUpkeep clarifies per-distinct-type scaling
            var resView = BuildBaseEra1View();
            resView.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new() { Name = "Strategic02", LocalizedName = "Copper", IsStrategic = true, HasAppeared = true, IsExtractionUnlocked = true, TotalAccessCount = 13f, DepositsInOwnTerritories = 9, ExtractedInOwnTerritories = 9, BuyableAccesses = 0 }
            };
            resView.Economy.TradeUpkeep = 60f;
            resView.Meta.EmpireIndex = 1; // E0 is the trading partner.
            resView.Meta.KnownFameStandings.Add(new() { EmpireIndex = 0, EmpireName = "Ming", IsAlive = true });
            resView.Economy.Resources.Add(new() { Name = "Luxury13", LocalizedName = "Coffee", HasAppeared = true, IsDiscovered=true });
            resView.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 0, OtherEmpireName = "Ming",
                    ExternalTrade = new TradePartnerStateDto
                    {
                        CurrentUpkeep = 60f,
                        Offers = new List<TradedResourceOfferDto>
                        {
                            new() { ResourceType = "Resource13", ResourceName = "Luxury13", LocalizedName = "Coffee", PurchasedCount = 2, AvailableCount = 4 }
                        }
                    }
                }
            };
            var (resPrompt, _) = TurnPromptAssembler.Assemble(resView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            string econPanel547 = EnginePanelInspector.InspectPanel(resView, "economy", null);
            string? foundryDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Infrastructure_Industry_Family01_02", 200);
            string? ghanaDesc = OfficialEnglishLocalization.ResolveOfficialDescription("LegacyTrait_Era3_GhanaEmpire", 200);
            Assert(!resPrompt.Contains("Infra/EmpireBonus") && !econPanel547.Contains("Infra/EmpireBonus") &&
                   econPanel547.Contains("ResourceId=`Strategic02`") && econPanel547.Contains("TotalAccess=`13`") &&
                   econPanel547.Contains("ForeignTradeLicenseUpkeep=`-60.0/t`") &&
                   econPanel547.Contains("E0 Ming: `-60.0/t` [Bought:") && econPanel547.Contains("Resource13)x2") &&
                   !econPanel547.Contains("scales per **distinct** imported resource type") &&
                   !string.IsNullOrWhiteSpace(foundryDesc) && foundryDesc.Contains("Extra Resource Access") && foundryDesc.Contains("Copper Extractor") &&
                   !string.IsNullOrWhiteSpace(ghanaDesc) && ghanaDesc.Contains("Luxury Resource Access") && ghanaDesc.Contains("Strategic Resource Access"),
                $"#547/#548 resource bonus / trade upkeep / Ghana+Foundry tooltip check failed. foundry={foundryDesc}, ghana={ghanaDesc}\nEcon:\n{econPanel547}");
        });

        Run("91. Patrol #56 (#550-#557): NarrativeEvent {0} & TargetEntityGuid (Bridge v0.5.9), observed era thresholds, FIMS Quarter cost scaling, reorder banked-Ind echo & Merchant Power Investor cooldown/payout", () =>
        {
            // (a) #551: NarrativeEvent_Regular266 ("Angel Wings") resolves {0} from LocalizationArgs
            //           and attaches [Target: Kerma (`cityId="846"`) @ (10,12)] from GeoLocalization / WorldPosition
            var evView = BuildBaseEra1View();
            evView.Settlements[0].SettlementGuid = 846;
            evView.Settlements[0].Name = "Kerma";
            evView.Settlements[0].Column = 10;
            evView.Settlements[0].Row = 12;
            evView.EventsAndNotifications.HasPendingNarrativeChoice = true;
            evView.EventsAndNotifications.PendingNarrativeEvents = new List<NarrativeEventDto>
            {
                new()
                {
                    EventGuid = 4569,
                    DefinitionName = "NarrativeEvent_Regular266",
                    Title = "Angel Wings",
                    Description = "For the longest time, {0}...",
                    TriggerTurn = 289,
                    TargetEntityGuid = 846,
                    TargetColumn = 10,
                    TargetRow = 12,
                    LocalizationArgs = new List<string> { "Kerma" },
                    Choices = new List<NarrativeChoiceDto>
                    {
                        new() { ChoiceIndex = 0, Title = "Display", Description = "Display in {0}", IsAvailable = true, FailureFlags = "None" },
                        new() { ChoiceIndex = 1, Title = "Remove", Description = "Remove", IsAvailable = true, FailureFlags = "None" }
                    }
                }
            };
            var items1 = MandatoryDecisionService.EvaluateAll(evView);
            var neItem1 = items1.FirstOrDefault(x => x.Category == "NarrativeEvent");
            Assert(neItem1 != null &&
                   neItem1.ShortPromptLine.Contains("Angel Wings") &&
                   neItem1.ShortPromptLine.Contains("For the longest time, Kerma has faithfully served") &&
                   neItem1.ShortPromptLine.Contains("[EventAnchor: Kerma (`cityId=\"846\"`) @ (10,12)]") &&
                   !neItem1.ShortPromptLine.Contains("{0}") &&
                   !neItem1.ShortPromptLine.Any(ch => ch >= '\u4e00' && ch <= '\u9fff'),
                $"#551 NarrativeEvent LocalizationArgs + TargetEntityGuid resolution failed. Got:\n{neItem1?.ShortPromptLine}");

            // (b) A verified anchor is independent of a missing localization parameter.
            evView.EventsAndNotifications.PendingNarrativeEvents[0].LocalizationArgs.Clear();
            var items2 = MandatoryDecisionService.EvaluateAll(evView);
            var neItem2 = items2.FirstOrDefault(x => x.Category == "NarrativeEvent");
            Assert(neItem2 != null &&
                   !neItem2.ShortPromptLine.Contains("For the longest time, Kerma") &&
                   neItem2.ShortPromptLine.Contains("[EventAnchor: Kerma (`cityId=\"846\"`) @ (10,12)]") &&
                   neItem2.ShortPromptLine.Contains("{0}"),
                $"#551 An event location became a missing text argument. Got:\n{neItem2?.ShortPromptLine}");

            // (c) #551: A Chinese settlement name in LocalizationArg translates cleanly via ZhToEn -> pure English, and pre-substituted non-CJK rawDesc fallback works when args are null
            var (_, zhArgDesc) = OfficialEnglishLocalization.ResolveNarrativeEvent(
                "NarrativeEvent_Regular266", "天使之翼", "在{0}...", new[] { "亚述古城" });
            var (_, rawFallbackDesc) = OfficialEnglishLocalization.ResolveNarrativeEvent(
                "NarrativeEvent_Regular266", "Angel Wings", "A master artisan in Kerma carved winged angels.", null);
            Assert(!zhArgDesc.Contains("{0}") && !zhArgDesc.Any(ch => ch >= '\u4e00' && ch <= '\u9fff') &&
                   rawFallbackDesc.Contains("Kerma") && !rawFallbackDesc.Contains("{0}"),
                $"#551 CJK arg translation or non-CJK rawDesc fallback failed. zhArgDesc={zhArgDesc} | rawFallbackDesc={rawFallbackDesc}");

            // Keep future thresholds unreported and the current FIMS slot and payment instructions explicit.
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            string m00 = manuals.ReadChapter("00")?.MarkdownContent ?? string.Empty;
            string m01 = manuals.ReadChapter("01")?.MarkdownContent ?? string.Empty;
            string m02 = manuals.ReadChapter("02")?.MarkdownContent ?? string.Empty;
            Assert(m00.Contains("Use the observed score") &&
                   m00.Contains("does not establish any later threshold") &&
                   m01.Contains("no confirmed threshold until a new reading") &&
                   m01.Contains("LockedByEra") && m01.Contains("LockedByTechnology") &&
                   new[]{m00,m01}.All(s=>!s.Contains("ScoreAtAdvance") && !s.Contains("EraBase") && !s.Contains("EraDelta")) &&
                   m00.Contains("WorkplaceNumberOfSlots") &&
                   m00.Contains("Recheck the queued price and currency before buying") &&
                   m02.Contains("ExtensionDistrictsCount") &&
                   m02.Contains("ScienceWorkplaceNumberOfSlots") &&
                   m02.Contains("Printing House") &&
                   m01.Contains("Each activation selects one deposit") &&
                   m01.Contains("targetId=\"investments\"") && m01.Contains("Check the quote at each coordinate") &&
                   m01.Contains("pay its owner") && !m01.Contains("`CooldownDuration` typically `10`"),
                $"#550/#552/#553/#557 manual rules verification failed.");

            // (e) #555: FormatQueueBankedIndustryDeltaEcho verifies every partially-built item's before->after Ind across reorder/move
            var beforeCity = new SettlementCompleteState
            {
                SettlementGuid = 805,
                Name = "Babylon",
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", TargetTileIndex = 100, InvestedProduction = 509f, ProductionCost = 1077f },
                    new() { QueueIndex = 1, DefinitionName = "Infrastructure_Science_Family01_01", LocalizedName = "Alchemist's Workshop", TargetTileIndex = -1, InvestedProduction = 0f, ProductionCost = 300f }
                }
            };
            var afterCityOk = new SettlementCompleteState
            {
                SettlementGuid = 805,
                Name = "Babylon",
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, DefinitionName = "Infrastructure_Science_Family01_01", LocalizedName = "Alchemist's Workshop", TargetTileIndex = -1, InvestedProduction = 0f, ProductionCost = 300f },
                    new() { QueueIndex = 1, DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", TargetTileIndex = 100, InvestedProduction = 509f, ProductionCost = 1077f }
                }
            };
            string roEcho = EditableQueueToolHandler.FormatQueueBankedIndustryDeltaEcho(beforeCity, afterCityOk);
            Assert(roEcho.Contains("Banked Ind verified:") && roEcho.Contains("[1] Garrison") && roEcho.Contains("509 -> 509/1077"),
                $"#555 banked Industry reorder verification echo failed. Got: {roEcho}");

            // (f) #557: Merchant Power Investor surfaces full cooldown cycle + OwnDepositPayout on v0.5.9, and disambiguates CooldownTurns on v0.5.8
            var merchV059 = BuildBaseEra1View();
            merchV059.EraAndCulture.AffinityOrientation = "Merchant";
            merchV059.EraAndCulture.AffinityStatus = new Dictionary<string, string>
            {
                ["Orientation"] = "Merchant",
                ["Ability"] = "merchant_power_investor (Power Investor)",
                ["CooldownTurns"] = "1",
                ["CooldownDuration"] = "10",
                ["InfluenceCost"] = "0",
                ["OwnDepositMoneyGain"] = "1517",
                ["TradeRoutes"] = "42",
                ["FailureFlags"] = "ActionNotReady"
            };
            var (merchPrompt59, _) = TurnPromptAssembler.Assemble(merchV059, manuals);
            Assert(merchPrompt59.Contains("CooldownRemaining=`1 turn(s) until ready of 10t full cycle`") &&
                   merchPrompt59.Contains("OwnDepositPayout=`+1517` Money") &&
                   merchPrompt59.Contains("TradeRoutes=`42`") &&
                   !merchPrompt59.Contains("CooldownDuration=`10`"),
                $"#557 Merchant Power Investor v0.5.9 full cycle & payout HUD failed.\nPrompt:\n{merchPrompt59[..Math.Min(3500, merchPrompt59.Length)]}");

            var merchV058 = BuildBaseEra1View();
            merchV058.EraAndCulture.AffinityOrientation = "Merchant";
            merchV058.EraAndCulture.AffinityStatus = new Dictionary<string, string>
            {
                ["Orientation"] = "Merchant",
                ["Ability"] = "merchant_power_investor (Power Investor)",
                ["CooldownTurns"] = "1",
                ["FailureFlags"] = "ActionNotReady"
            };
            var (merchPrompt58, _) = TurnPromptAssembler.Assemble(merchV058, manuals);
            Assert(merchPrompt58.Contains("CooldownRemaining=`1 turn(s) until ready` (CooldownTurns=`1`) [remaining turns until ready, NOT full cooldown cycle]"),
                $"#557 Merchant Power Investor v0.5.8 CooldownTurns disambiguation failed.\nPrompt:\n{merchPrompt58[..Math.Min(3500, merchPrompt58.Length)]}");
        });

        Run("92. Patrol #57 (#558-#564): Simultaneous-Turn Buyout Reconciliation, Memphis Garrison ReplacesBuilt Summary, Ideology Tier Bonuses & Thresholds, Trade Avail/Bought Legend & Starvation Pop-Loss ETA", () =>
        {
            var verifyMethod = typeof(SimulationOrderToolHandler).GetMethod("VerifySimulationStateDiff", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert(verifyMethod != null, "VerifySimulationStateDiff method must exist.");

            // (a) #558: Simultaneous-turn trade inflow (+499.2) during Artisan Workshop buyout (1260 -> net drop 760.8) reconciles BuyoutPrice=1260 vs NetTreasury instead of falsely claiming Paid=760.8
            var beforeBuy = BuildBaseEra1View();
            beforeBuy.Economy.MoneyStock = 2116.35f;
            beforeBuy.Settlements[0].SettlementGuid = 846;
            beforeBuy.Settlements[0].Name = "Kerma";
            beforeBuy.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Infrastructure_Industry_Family05_01", LocalizedName = "Artisan Workshop", ProductionCost = 480f, BuyoutMoneyCost = 1260f },
                new() { QueueIndex = 1, DefinitionName = "Infrastructure_Money_Family02_01", LocalizedName = "Food Market", ProductionCost = 285f, BuyoutMoneyCost = 749f }
            };
            var afterBuy = BuildBaseEra1View();
            afterBuy.Economy.MoneyStock = 1355.55f;
            afterBuy.Settlements[0].SettlementGuid = 846;
            afterBuy.Settlements[0].Name = "Kerma";
            afterBuy.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Infrastructure_Money_Family02_01", LocalizedName = "Food Market", ProductionCost = 285f, BuyoutMoneyCost = 749f }
            };
            var resConcurrent = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                0,
                new GameActionCommandDto { ActionId = "b558", ActionType = "buyout_construction", Parameters = new Dictionary<string, string> { ["settlementGuid"] = "846", ["currency"] = "Money", ["constructionIndex"] = "0" } },
                new GameActionResultDto { Succeeded = true },
                beforeBuy,
                afterBuy
            })!;
            Assert(resConcurrent.VerifiedOk &&
                   resConcurrent.Feedback.Contains("BuyoutPrice=`1260` Money") &&
                   resConcurrent.Feedback.Contains("+499.2") &&
                   !resConcurrent.Feedback.Contains("Paid=`760.8`"),
                $"#558 concurrent simultaneous-turn buyout reconciliation failed. Got:\n{resConcurrent.Feedback}");

            // Normal buyout with no concurrent inflow (Food Market 749) keeps standard Paid=749.0 Money
            var afterBuy2 = BuildBaseEra1View();
            afterBuy2.Economy.MoneyStock = 606.55f;
            afterBuy2.Settlements[0].SettlementGuid = 846;
            afterBuy2.Settlements[0].Name = "Kerma";
            afterBuy2.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>();
            var resNormal = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                0,
                new GameActionCommandDto { ActionId = "b558b", ActionType = "buyout_construction", Parameters = new Dictionary<string, string> { ["settlementGuid"] = "846", ["currency"] = "Money", ["constructionIndex"] = "0" } },
                new GameActionResultDto { Succeeded = true },
                afterBuy,
                afterBuy2
            })!;
            Assert(resNormal.VerifiedOk && resNormal.Feedback.Contains("Paid=`749.0` Money"),
                $"#558 normal buyout Paid=749.0 failed. Got:\n{resNormal.Feedback}");

            // (b) #559: Memphis Garrison (ValidPlacementTiles=0 in AI snapshot) stays visible as [ReplacesBuilt via map_city], while non-overbuilding Forest (Extension_Base_Reforestation) stays hidden
            var memView = BuildBaseEra1View();
            memView.Settlements[0].SettlementGuid = 815;
            memView.Settlements[0].Name = "Memphis";
            memView.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>
            {
                new() { DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", Category = "ExtensionDistrict", IsAvailable = true, ProductionCost = 604f, ValidPlacementTiles = new List<DistrictPlacementOptionDto>() },
                new() { DefinitionName = "Extension_Base_Reforestation", LocalizedName = "Forest", Category = "Extension", IsAvailable = true, ProductionCost = 500f, ValidPlacementTiles = new List<DistrictPlacementOptionDto>() }
            };
            string memSummary = EnginePanelInspector.FormatCityCompactBuildSummary(memView.Settlements[0], memView);
            string memCitiesPanel = EnginePanelInspector.InspectPanel(memView, "cities", "815");
            Assert(memSummary.Contains("Extension_Base_Military") &&
                   memSummary.Contains("[ReplacesBuilt via map_city]") &&
                   !memSummary.Contains("Extension_Base_Reforestation") &&
                   memCitiesPanel.Contains("Extension_Base_Military") &&
                   !memCitiesPanel.Contains("Extension_Base_Reforestation"),
                $"#559 Memphis Garrison ReplacesBuilt visibility vs Forest filter failed.\nSummary:\n{memSummary}\nPanel:\n{memCitiesPanel}");

            // (c) #560: view_panel(tab="civics") Ideological Axes surface active MercuryDatabases bonus, next-tier breakpoint & 5-tier scale
            var ideoView = BuildBaseEra1View();
            ideoView.CultureAndCivics.IdeologicalAxes = new List<IdeologicalAxisDto>
            {
                new() { AxisName = "IdeologicalAxis_Order", LocalizedAxisName = "Order", OrientationName = "Anarchist", Value = -5, SectionIndex = 1, IsActive = true },
                new() { AxisName = "IdeologicalAxis_Economic", LocalizedAxisName = "Economic", OrientationName = "Collectivism", Value = -7, SectionIndex = 0, IsActive = true },
                new() { AxisName = "IdeologicalAxis_Social", LocalizedAxisName = "Social", OrientationName = "Moderate", Value = 1, SectionIndex = 0, IsActive = true }
            };
            string civicsPanel560 = EnginePanelInspector.InspectPanel(ideoView, "civics", null);
            Assert(civicsPanel560.Contains("**ActiveBonus**:") &&
                   civicsPanel560.Contains("Next Left Extreme at `<=-7` (need `-2`)") &&
                   civicsPanel560.Contains("At Left Extreme (`-10..-7`)") &&
                   civicsPanel560.Contains("Left Leaning at `<=-3` (need `-4`); Right Leaning at `>=+3` (need `+2`)") &&
                   civicsPanel560.Contains("*Axis Tier Scale*:") &&
                   civicsPanel560.Contains("Influence") &&
                   civicsPanel560.Contains("Industry") &&
                   civicsPanel560.Contains("Science"),
                $"#560 Ideological Axes active bonus & tier scale failed.\nPanel:\n{civicsPanel560}");

            // (d) #562: view_panel(tab="diplomacy") clarifies Avail (PartnerSupply) vs Bought
            var dipView562 = BuildBaseEra1View();
            dipView562.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 1, OtherEmpireName = "Holland", DiplomaticState = "Alliance",
                    ExternalTrade = new TradePartnerStateDto
                    {
                        RoadStatus = "Active", IsLuxuryTradeAllowed = true,
                        Offers = new List<TradedResourceOfferDto>
                        {
                            new() { ResourceType = "Resource28", ResourceName = "Luxury28", LocalizedName = "Lead", AvailableCount = 2, PurchasedCount = 3, AffordableCount = -1, MoneyCost = 28f, IncreaseTradeFailures = "NoMoreResourcesToBuy", DecreaseTradeFailures = "None" }
                        }
                    }
                }
            };
            string dipPanel562 = EnginePanelInspector.InspectPanel(dipView562, "diplomacy", "1");
            Assert(dipPanel562.Contains("Trade Columns Legend") && dipPanel562.Contains("PartnerSupply") && dipPanel562.Contains("max(0, Avail - Bought)"),
                $"#562 diplomacy Avail/Bought legend failed.\nPanel:\n{dipPanel562}");

            // (e) #564: Starving Koumbi Saleh (GrowthStock=42.2/100, GrowthNet=-3.0/t) surfaces ~15t to -1 Pop loss & GrowthStock +100 wrap in [L2.4] and view_panel(cities)
            var starv564 = BuildBaseEra1View();
            starv564.Settlements[0].SettlementGuid = 3754;
            starv564.Settlements[0].Name = "Koumbi Saleh";
            starv564.Settlements[0].Population = 16;
            starv564.Settlements[0].PopulationLimit = 17;
            starv564.Settlements[0].GrowthStock = 42.2f;
            starv564.Settlements[0].GrowthLimit = 100f;
            starv564.Settlements[0].GrowthNet = -3.0f;
            var (starvPrompt564, _) = TurnPromptAssembler.Assemble(starv564, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            string starvPanel564 = EnginePanelInspector.InspectPanel(starv564, "cities", "3754");
            Assert(starvPrompt564.Contains("**STARVING / LOSING POP** (~`15`t to `-1` Pop loss; wraps GrowthStock `+100`)") &&
                   starvPanel564.Contains("~`15`t to `-1` Pop loss [when `< 0`, loses `-1` Pop & wraps GrowthStock `+100`]") &&
                   starvPanel564.Contains("[**STARVING / LOSING POP**]"),
                $"#564 starvation countdown ETA failed.\nCitiesPanel:\n{starvPanel564}");
        });

        Run("93. Patrol #58 (#565-#570): Left-Pole Ideology Tier 1->2/2 & Pole Clamp, NarrativeEvent_Civics Unlock Clarity, Osmosis AffectedCity in [L2.1], Buyout Hex+EraStar Echo & AllowBoroughExtension Adjacency Rules", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));

            // (a) #567: Left-pole Geopolitical shift -6 (SectionIndex=1) -> -10 (SectionIndex=0) reports true Tier 1 -> 2/2 (NOT inverted Tier 1 -> 0) + pole clamp + active bonus in BOTH view_panel(civics) & activate_civic diff
            var civBefore = BuildBaseEra1View();
            civBefore.CultureAndCivics.Civics = new List<CivicStateDto>
            {
                new() { DefinitionName = "Civics_Society03", LocalizedName = "Citizenship", Status = "Available", CanEnactNow = true }
            };
            civBefore.CultureAndCivics.IdeologicalAxes = new List<IdeologicalAxisDto>
            {
                new() { AxisName = "IdeologicalAxis_Geopolitic", LocalizedAxisName = "Geopolitical", OrientationName = "Nationalism", Value = -6, SectionIndex = 1, IsActive = true }
            };
            var civAfter = BuildBaseEra1View();
            civAfter.CultureAndCivics.Civics = new List<CivicStateDto>
            {
                new() { DefinitionName = "Civics_Society03", LocalizedName = "Citizenship", Status = "Enacted", ActiveChoiceName = "Civics_Society03_Choice01", LocalizedActiveChoiceName = "Select Citizenship", Choices = new() { new() { ChoiceIndex = 0, Name = "Civics_Society03_Choice01" } } }
            };
            civAfter.CultureAndCivics.IdeologicalAxes = new List<IdeologicalAxisDto>
            {
                new() { AxisName = "IdeologicalAxis_Geopolitic", LocalizedAxisName = "Geopolitical", OrientationName = "Nationalism", Value = -10, SectionIndex = 0, IsActive = true }
            };
            var verifyMethod = typeof(SimulationOrderToolHandler).GetMethod("VerifySimulationStateDiff", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var civRes = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                0,
                new GameActionCommandDto { ActionId = "c567", ActionType = "activate_civic", Parameters = new Dictionary<string, string> { ["civicName"] = "Civics_Society03", ["choiceIndex"] = "0" } },
                new GameActionResultDto { Succeeded = true },
                civBefore,
                civAfter
            })!;
            string civPanel567 = EnginePanelInspector.InspectPanel(civAfter, "civics", null);
            Assert(civRes.VerifiedOk &&
                   civRes.Feedback.Contains("`-6 -> -10`") &&
                   civRes.Feedback.Contains("Tier `1 -> 2/2`") &&
                   civRes.Feedback.Contains("clamped at axis pole") &&
                   !civRes.Feedback.Contains("Tier `1 -> 0`") &&
                   civPanel567.Contains("Value=`-10`, Tier=`2/2` (`Left Extreme [-10..-7]`)"),
                $"#567 Left-pole Ideology Tier 1->2/2 failed.\nDiff:\n{civRes.Feedback}\nPanel:\n{civPanel567}");

            // (b) #566: Non-pending NarrativeEvent_Civics_Religion06 notification clarifies Civic Unlock announcement (does NOT auto-enact)
            var civUnlockView = BuildBaseEra1View();
            civUnlockView.Meta.Turn = 297; // Match the notification's observation turn.
            civUnlockView.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new()
                {
                    NotificationId = 901, Turn = 297, Category = "NarrativeEvent",
                    Summary = "NarrativeEvent [NarrativeEventDefinitionName=NarrativeEvent_Civics_Religion06, EmpireIndex=2, Choice=0, TurnWhenLastTriggered=297, Duration=0]",
                    Fields = new Dictionary<string, string> { ["NarrativeEventDefinitionName"] = "NarrativeEvent_Civics_Religion06", ["Choice"] = "0" }
                }
            };
            var (civUnlockPrompt, _) = TurnPromptAssembler.Assemble(civUnlockView, manuals);
            Assert(civUnlockPrompt.Contains("Civic Unlock announcement") && civUnlockPrompt.Contains("NEVER auto-enacts any Civic choice"),
                $"#566 NarrativeEvent_Civics_* unlock clarification missing.\nPrompt:\n{civUnlockPrompt[..Math.Min(3500, civUnlockPrompt.Length)]}");

            // (c) #568: [L2.1] HARD LOCK Cultural Osmosis (Terr=-1) resolves AffectedCity (Agra, cityId="4141", Terr=#28, Stability + Uncapped) from matching CulturalOsmosisEventTriggered notification
            var osmView568 = BuildBaseEra1View();
            osmView568.Meta.EmpireIndex = 3;
            osmView568.Settlements[0].SettlementGuid = 4141;
            osmView568.Settlements[0].Name = "Agra";
            osmView568.Settlements[0].MainTerritoryIndex = 28;
            osmView568.Settlements[0].Column = 21;
            osmView568.Settlements[0].Row = 30;
            osmView568.Settlements[0].StabilityCurrent = 100f;
            osmView568.Settlements[0].StabilityTarget = 100f;
            osmView568.Settlements[0].StabilityBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Base", Gain = 140f }
            };
            osmView568.CultureAndCivics.ActiveOsmosisEvents = new List<CulturalOsmosisDto>
            {
                new() { PoolAllocationIndex = 0, TerritoryIndex = -1, InfluencerEmpireIndex = 0, OsmosisType = "CivicsShakedown", Details = "Item=Civics_Justice01, Choice=Civics_Justice01_Choice02" }
            };
            osmView568.Meta.Turn = 298; // Match the notification's observation turn.
            osmView568.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new()
                {
                    NotificationId = 902, Turn = 298, Category = "CulturalOsmosisEventTriggered",
                    Summary = "CulturalOsmosisEventTriggered [CulturalOsmosisEventInfo={SettlementSimulationEntityGUID=4141, EventType=CivicsShakedown, ItemName=Civics_Justice01, ProposingEmpireIndex=0, ReceivingEmpireIndex=3}]"
                }
            };
            var osmItems568 = MandatoryDecisionService.EvaluateAll(osmView568);
            var osmItem568 = osmItems568.FirstOrDefault(x => x.Category == "CulturalOsmosis");
            Assert(osmItem568 != null &&
                   osmItem568.ShortPromptLine.Contains("[AffectedCity: **Agra** (`cityId=\"4141\"`, Terr=`#28`, @ (21,30), Stability=`100% -> 100%`, Uncapped=`140%`)]"),
                $"#568 Osmosis AffectedCity resolution in [L2.1] failed. Got:\n{osmItem568?.ShortPromptLine}");

            // (d) #569: city_buyout echoes completed item (x,y) hex AND Builder EraStar counter before->after
            var bBuy569 = BuildBaseEra1View();
            bBuy569.Economy.MoneyStock = 1000f;
            bBuy569.Settlements[0].SettlementGuid = 3754;
            bBuy569.Settlements[0].Name = "Koumbi Saleh";
            bBuy569.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", ProductionCost = 200f, BuyoutMoneyCost = 700f, TargetTileIndex = 12 * 76 + 74, TargetColumn = 74, TargetRow = 12 }
            };
            bBuy569.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new() { DefinitionName = "Fame_EraStar_Builder", Orientation = "Builder", CurrentScore = 60f, NextThreshold = 69f, UnlockedLevel = 1, MaxLevel = 3 }
            };
            var aBuy569 = BuildBaseEra1View();
            aBuy569.Economy.MoneyStock = 300f;
            aBuy569.Settlements[0].SettlementGuid = 3754;
            aBuy569.Settlements[0].Name = "Koumbi Saleh";
            aBuy569.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>();
            aBuy569.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new() { DefinitionName = "Fame_EraStar_Builder", Orientation = "Builder", CurrentScore = 61f, NextThreshold = 69f, UnlockedLevel = 1, MaxLevel = 3 }
            };
            var resBuy569 = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                1,
                new GameActionCommandDto { ActionId = "b569", ActionType = "buyout_construction", Parameters = new Dictionary<string, string> { ["settlementGuid"] = "3754", ["currency"] = "Money", ["constructionIndex"] = "0" } },
                new GameActionResultDto { Succeeded = true },
                bBuy569,
                aBuy569
            })!;
            Assert(resBuy569.VerifiedOk &&
                   resBuy569.Feedback.Contains("@ (74,12)") &&
                   resBuy569.Feedback.Contains("EraStars: [Builder `60 -> 61/69` (Lvl `1/3`)]"),
                $"#569 buyout target hex & Builder EraStar delta echo failed. Got:\n{resBuy569.Feedback}");

            // (e) #565 & #570: Manuals 00, 01, 02 document Land Raiser dynamic worker conversion + live cooldown AND exact AllowBoroughExtension anchor rules (Hamlet/Harbor YES, Garrison/Extractors NO)
            string m00 = manuals.ReadChapter("00")?.MarkdownContent ?? string.Empty;
            string m01 = manuals.ReadChapter("01")?.MarkdownContent ?? string.Empty;
            string m02 = manuals.ReadChapter("02")?.MarkdownContent ?? string.Empty;
            Assert(m01.Contains("including any mid-duration `city_workers` specialist reassignments") &&
                   m01.Contains("CooldownDuration") && m01.Contains("starts AFTER the mode turns off") &&
                   m01.Contains("current target list") && m01.Contains("Missing clocks and prices are unknown") &&
                   !m01.Contains("typically `10` turns") &&
                   m00.Contains("AllowBoroughExtension") &&
                   m00.Contains("do NOT provide Quarter adjacency") &&
                   m02.Contains("AllowBoroughExtension=false") &&
                   !m02.Contains("creating a new remote adjacency anchor!"),
                "#565/#570 manual rules verification failed.");
        });

        Run("94. Patrol #59 (#572-#580): map_atlas FoW-safe MainPlaza/AttachedAdmin Center, Land Raiser 1t MinLock & Concurrent Cooldown, Ready Turn, city_buyout item+x/y, Merchant MoneyNet Parity, DisplacesFullSlotWorker & Live Queue Re-Pricing", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));

            // (a) #572: map_atlas distinguishes MainPlaza vs AttachedAdmin strictly from explored hexes (zero FoW leak on unexplored territories)
            var atlasView = BuildBaseEra1View();
            atlasView.Meta.EmpireIndex = 3;
            atlasView.Meta.WorldWidth = 76;
            atlasView.Meta.WorldHeight = 43;
            atlasView.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 10, Name = "OwnTerr", OwnerEmpireIndex = 3, TotalTileCount = 10, ExploredRatio = 1f, Adjacencies = new List<TerritoryAdjacencyDto> { new() { AdjacentTerritoryIndex = 25, TransitionType = "Land" }, new() { AdjacentTerritoryIndex = 35, TransitionType = "Land" } } },
                new() { TerritoryIndex = 25, Name = "IolSub", OwnerEmpireIndex = 0, SettlementStatus = "City", TotalTileCount = 10, ExploredRatio = 1f, Adjacencies = new List<TerritoryAdjacencyDto> { new() { AdjacentTerritoryIndex = 10, TransitionType = "Land" } } },
                new() { TerritoryIndex = 35, Name = "TikalMain", OwnerEmpireIndex = 2, SettlementStatus = "City", TotalTileCount = 10, ExploredRatio = 1f, Adjacencies = new List<TerritoryAdjacencyDto> { new() { AdjacentTerritoryIndex = 10, TransitionType = "Land" } } }
            };
            atlasView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 32 * 76 + 13, Column = 13, Row = 32, TerritoryIndex = 25, TerrainType = "TerrainType_Prairie", DistrictName = "Extension_Base_AdministrativeCenter", VisibilityState = "ExploredFogged" },
                new() { TileIndex = 23 * 76 + 41, Column = 41, Row = 23, TerritoryIndex = 35, TerrainType = "TerrainType_Prairie", DistrictName = "Extension_Base_CityCenter", VisibilityState = "ExploredFogged" }
            };
            string foggedAtlas = LiveMapDatabase.ExecuteMapAtlas(atlasView, "frontiers", null);
            Assert(!foggedAtlas.Contains("AttachedAdmin@") && !foggedAtlas.Contains("MainPlaza@"),
                "#572 Ongoing district changes must not be visible in foreign fog.");
            foreach (var cell in atlasView.Map.ExploredHexTiles) cell.VisibilityState = "LiveVisible";
            string atlasOut = LiveMapDatabase.ExecuteMapAtlas(atlasView, "frontiers", null);
            Assert(atlasOut.Contains("Center=`AttachedAdmin@(13,32)` [Attached Territory]") &&
                   atlasOut.Contains("Center=`MainPlaza@(41,23)` [City Main Territory]"),
                $"#572 map_atlas MainPlaza vs AttachedAdmin center tag failed.\nAtlas:\n{atlasOut}");

            // (b) #573 & #577 & #575 & #578: Active Builder Land Raiser shows ReActivationCooldown + Ready Turn + 1t min-lock;
            // Merchant shows Ready Turn 304; UnlockedFactionEvolutionReminder & NextFactionChosen clarified; Merchant Star reconciled to MoneyNet
            var bldView = BuildBaseEra1View();
            bldView.Meta.Turn = 300;
            bldView.EraAndCulture.AffinityOrientation = "Builder";
            bldView.EraAndCulture.IsNextEraUnlocked = true;
            bldView.EraAndCulture.HasChosenNextFaction = false;
            bldView.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new() { DefinitionName = "Fame_EraStar_Merchant", Orientation = "Merchant", UnlockedLevel = 0, MaxLevel = 3, CurrentScore = 40134f, NextThreshold = 45000f, FameReward = 100f }
            };
            bldView.EraAndCulture.AffinityStatus = new Dictionary<string, string>
            {
                ["Orientation"] = "Builder",
                ["Ability"] = "builder_industry_mode",
                ["IsToggledOn"] = "True",
                ["CooldownTurns"] = "7",
                ["CooldownDuration"] = "10",
                ["ActiveTurnsRemaining"] = "7",
                ["ActiveDurationMax"] = "10",
                ["MinActiveLockTurns"] = "0",
                ["MinActiveLockDuration"] = "1"
            };
            bldView.Meta.Turn = 300; // Match the notification's observation turn.
            bldView.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new() { NotificationId = 950, Turn = 300, Category = "UnlockedFactionEvolutionReminder", Summary = "UnlockedFactionEvolutionReminder" }
            };
            var (bldPrompt, _) = TurnPromptAssembler.Assemble(bldView, manuals);
            Assert(bldPrompt.Contains("PostDeactivationCooldown=`10t` (starts AFTER mode turns off — if left until auto-expiry Turn `307`, next activation Ready Turn `317`; if toggled off now, Ready Turn `310`)") &&
                   bldPrompt.Contains("NextFactionChosen=`False` (mirrors `advance_era`") &&
                   bldPrompt.Contains("Informational reminder that `>= 7` Era Stars are earned and `advance_era` is available") &&
                   bldPrompt.Contains("accrues positive `MoneyNet` income") &&
                   !bldPrompt.Contains("5-turn minimum active lock"),
                $"#573/#575/#578 Builder cooldown, evolution reminder, or Merchant MoneyNet reconciliation failed.\nPrompt:\n{bldPrompt[..Math.Min(4500, bldPrompt.Length)]}");

            var merch301 = BuildBaseEra1View();
            merch301.Meta.Turn = 301;
            merch301.EraAndCulture.AffinityOrientation = "Merchant";
            merch301.EraAndCulture.AffinityStatus = new Dictionary<string, string>
            {
                ["Orientation"] = "Merchant",
                ["Ability"] = "merchant_power_investor",
                ["CooldownTurns"] = "3",
                ["CooldownDuration"] = "10"
            };
            var (merch301Prompt, _) = TurnPromptAssembler.Assemble(merch301, manuals);
            Assert(merch301Prompt.Contains("CooldownRemaining=`3 turn(s) until ready of 10t full cycle` (Ready Turn `304`)"),
                $"#577 Merchant Ready Turn 304 failed.\nPrompt:\n{merch301Prompt[..Math.Min(3500, merch301Prompt.Length)]}");

            // (c) #576: city_buyout resolves optional item DefinitionName + optional x,y to the exact queue index
            var buyItemView = BuildBaseEra1View();
            buyItemView.Meta.WorldWidth = 76;
            buyItemView.Settlements[0].SettlementGuid = 846;
            buyItemView.Settlements[0].Name = "Kerma";
            buyItemView.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", TargetTileIndex = 18 * 76 + 64, TargetColumn = 64, TargetRow = 18, BuyoutMoneyCost = 800f },
                new() { QueueIndex = 1, DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", TargetTileIndex = 19 * 76 + 65, TargetColumn = 65, TargetRow = 19, BuyoutMoneyCost = 850f },
                new() { QueueIndex = 2, DefinitionName = "Infrastructure_Science_Family03_03", LocalizedName = "Printing House", TargetTileIndex = -1, BuyoutMoneyCost = 1200f }
            };
            var (err1, cmd1) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "b1", "city_buyout", new Dictionary<string, string> { ["cityId"] = "846", ["mode"] = "money", ["item"] = "Infrastructure_Science_Family03_03" }, buyItemView);
            var (err2, cmd2) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "b2", "city_buyout", new Dictionary<string, string> { ["cityId"] = "846", ["mode"] = "money", ["item"] = "Extension_Base_Food", ["x"] = "65", ["y"] = "19" }, buyItemView);
            var (err3, cmd3) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "b3", "city_buyout", new Dictionary<string, string> { ["cityId"] = "846", ["mode"] = "money", ["item"] = "Infrastructure_NonExistent" }, buyItemView);
            Assert(err1?.Contains("BuyoutCurrentOnly")==true && cmd1==null &&
                   err2?.Contains("BuyoutCurrentOnly")==true && cmd2==null &&
                   err3 != null && err3.Contains("BuyoutItemNotInQueue") && cmd3 == null,
                $"#576 city_buyout item+x,y resolution failed. err1={err1} idx1={cmd1?.Parameters.GetValueOrDefault("constructionIndex")} err2={err2} idx2={cmd2?.Parameters.GetValueOrDefault("constructionIndex")} err3={err3}");

            // (d) #574 & #579: map_city explains authoritative EngineNetDelta vs (Exploit, Synergy) and warns [DisplacesFullSlotWorker] when overbuilding a FULL Farmers Quarter
            var carthView = BuildBaseEra1View();
            carthView.Meta.WorldWidth = 76;
            carthView.Meta.WorldHeight = 43;
            int t68_2 = 2 * 76 + 68;
            carthView.Settlements[0].SettlementGuid = 1930;
            carthView.Settlements[0].Name = "Carthage";
            carthView.Settlements[0].MainTerritoryIndex = 12;
            carthView.Settlements[0].AttachedTerritoryIndices = new List<int> { 12 };
            carthView.Settlements[0].Workplaces = new List<WorkplaceSlotDto>
            {
                new() { WorkplaceType = "Food", AssignedPopulation = 7, MaxSlots = 7, GainPerPopulation = 12f },
                new() { WorkplaceType = "Science", AssignedPopulation = 8, MaxSlots = 8, GainPerPopulation = 14f }
            };
            carthView.Settlements[0].Districts = new List<DistrictCompleteState>
            {
                new() { DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", DistrictType = "Extension", TileIndex = t68_2, Column = 68, Row = 2, Yields = new FimsDto { Food = 12 } }
            };
            carthView.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Extension_Base_Science", LocalizedName = "Research Quarter", Category = "District", IsAvailable = true, ProductionCost = 1000f,
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                    {
                        new() { TileIndex = t68_2, Column = 68, Row = 2, TerritoryIndex = 12, HasExactEngineBreakdown = true, SettlementGain = new FimsDto { Food = -12, Science = 14, Faith = 3 }, ExploitationGain = new FimsDto { Science = 10 }, SynergyOnDistrictGain = new FimsDto { Science = 4 }, SynergyOnNeighbourGain = new FimsDto() }
                    }
                }
            };
            carthView.Map.ExploredTerritories = new List<TerritoryCompleteState> { new() { TerritoryIndex = 12, Name = "CarthageTerr", OwnerEmpireIndex = 0, ExploredRatio = 1f, TotalTileCount = 10 } };
            carthView.Map.ExploredHexTiles = new List<HexTileCompleteState> { new() { TileIndex = t68_2, Column = 68, Row = 2, TerritoryIndex = 12, TerrainType = "TerrainType_Grassland", VisibilityState = "Visible" } };
            string carthMap = LiveMapDatabase.ExecuteMapCity(carthView, "1930", "Extension_Base_Science", compact: true);
            Assert(carthMap.Contains("authoritative total net City change") &&
                   carthMap.Contains("[DisplacesFullSlotWorker: Food 7/7 FULL") &&
                   carthMap.Contains("not in EngineNetDelta"),
                $"#574/#579 map_city EngineNetDelta legend or DisplacesFullSlotWorker warning failed.\nMap:\n{carthMap}");

            // (e) #580 & #578 & #573: Manuals 00, 01, 02 document live queued District re-pricing, Merchant MoneyNet parity, and 1t MinActiveLock + concurrent 10t cooldown
            string m00 = manuals.ReadChapter("00")?.MarkdownContent ?? string.Empty;
            string m01 = manuals.ReadChapter("01")?.MarkdownContent ?? string.Empty;
            string m02 = manuals.ReadChapter("02")?.MarkdownContent ?? string.Empty;
            Assert(m00.Contains("Live Re-Pricing") &&
                   m02.Contains("Live Re-Pricing of Queued Districts") &&
                   m01.Contains("Deed_EraStar_Merchant") &&
                   m01.Contains("SimulationEvent_NewTurnBegin") &&
                   m01.Contains("minimum lock, active time remaining and cooldown") &&
                   m01.Contains("Missing clocks and prices are unknown") &&
                   !m01.Contains("typically **`1` turn** in HUMANKIND 1.31") &&
                   m01.Contains("starts AFTER the mode turns off"),
                "#573/#578/#580 manual rules verification failed.");
        });

        Run("95. Patrol #60 (#581): map_atlas(scope='unclaimed') explicitly states land/island-only filter & counts excluded pure open-ocean territories + exposes scope='oceans'", () =>
        {
            var oceanView = BuildBaseEra1View();
            oceanView.Meta.WorldWidth = 20;
            oceanView.Meta.WorldHeight = 20;
            oceanView.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 1, Name = "OpenSea1", OwnerEmpireIndex = -1, IsOcean = true, IsIsland = false, AnyClaimableTile = false, TotalTileCount = 40, ExploredRatio = 1f },
                new() { TerritoryIndex = 47, Name = "OpenSea47", OwnerEmpireIndex = -1, IsOcean = true, IsIsland = false, AnyClaimableTile = false, TotalTileCount = 35, ExploredRatio = 1f },
                new() { TerritoryIndex = 10, Name = "ClaimedLand", OwnerEmpireIndex = 0, IsOcean = false, TotalTileCount = 20, ExploredRatio = 1f }
            };
            oceanView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 6 * 20 + 8, Column = 8, Row = 6, TerritoryIndex = 1, TerrainType = "TerrainType_Ocean", IsWater = true, VisibilityState = "Visible" }
            };

            string unclaimedOut = LiveMapDatabase.ExecuteMapAtlas(oceanView, "unclaimed", null);
            string oceansOut = LiveMapDatabase.ExecuteMapAtlas(oceanView, "oceans", null);
            string atlasSchema = System.Text.Json.JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["map_atlas"].OpenAiDefinition);
            Assert(!unclaimedOut.Contains("Terr#1") && !unclaimedOut.Contains("Terr#47") &&
                   oceansOut.Contains("Terr#1") && !oceansOut.Contains("Terr#47") &&
                   oceansOut.Contains("observed water cells") && !oceansOut.Contains("pure open-ocean") &&
                   atlasSchema.Contains("\"oceans\""),
                $"#581 map_atlas unclaimed vs oceans clarity failed.\nUnclaimed:\n{unclaimedOut}\nOceans:\n{oceansOut}");
        });
    }
}
