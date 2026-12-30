using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPatrolTests_97_Plus(Action<string, Action> Run)
    {
        Run("Resources11: civic descriptions name the live share without a fixed start or end percentage",()=>
        {
            string text=OfficialEnglishLocalization.HumanizeSimProperty("ResourceDepositSupremacyRatio");
            Assert(text.Contains("Luxury Manufactory Supremacy Share Threshold") &&
                text.Contains("ResourceDepositSupremacyRatio") && !text.Any(char.IsDigit),
                "A resource ratio was inferred from the civic identifier.");
        });
        Run("97. Patrol #61 (#583-#591): ResourceDepositSupremacyRatio & Specialist Job Humanization, Short-Supplied Trade Notification/Panel Enrichment, Merchant MoneyNet-Only Binary Parity & Untruncated Civic Choice Effects", () =>
        {
            // (a) #583/#585 & #587: AssetBundleParser humanizes ResourceDepositSupremacyRatio and exact 4 specialist roles
            // (Food->Farmer, Industry->Worker, Money->Trader, Science->Researcher), NOT generic "per Worker"
            string? supDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Civics_Economy04_Choice02", 1000);
            string? leadDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Resource28", 1000);
            string? marbleDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Resource18", 1000);
            string? vassalDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Civics_Society02_Choice01", 1000);
            if (!string.IsNullOrEmpty(supDesc))
            {
                Assert(supDesc.Contains("Luxury Manufactory Supremacy Share Threshold") && !supDesc.Contains("50% -> 30%"),
                    $"#583/#585 Civics_Economy04_Choice02 must identify ResourceDepositSupremacyRatio without assuming an initial or final share. Got: {supDesc}");
            }
            if (!string.IsNullOrEmpty(leadDesc))
            {
                Assert(leadDesc.Contains("Science per Researcher (Science Specialist)") && !leadDesc.Contains("Science per Worker"),
                    $"#587 Lead (Resource28) must specify Science per Researcher (Science Specialist), not generic 'per Worker'. Got: {leadDesc}");
            }
            if (!string.IsNullOrEmpty(marbleDesc))
            {
                Assert(marbleDesc.Contains("Industry per Worker (Industry Specialist)"),
                    $"#587 Marble (Resource18) must specify Industry per Worker (Industry Specialist). Got: {marbleDesc}");
            }

            // (b) #590: view_panel(civics) must NOT truncate Civics_Society02_Choice01 mid-sentence at 280 chars
            var civView = BuildBaseEra1View();
            civView.CultureAndCivics.Civics.Add(new CivicStateDto
            {
                DefinitionName = "Civics_Society02",
                LocalizedName = "Colonization",
                Status = "Available",
                CanEnactNow = true,
                Choices = new()
                {
                    new() { ChoiceIndex = 0, Name = "Civics_Society02_Choice01", LocalizedName = "Vassal Colonies", IdeologicalShift = "Geopolitical -5" },
                    new() { ChoiceIndex = 1, Name = "Civics_Society02_Choice02", LocalizedName = "Naturalized Colonies", IdeologicalShift = "Geopolitical +5" }
                }
            });
            string civPanel = EnginePanelInspector.InspectPanel(civView, "civics", null);
            if (!string.IsNullOrEmpty(vassalDesc) && vassalDesc.Length > 280)
            {
                bool hasForeignContinentScope =
                    civPanel.Contains("Foreign Continent", StringComparison.OrdinalIgnoreCase) ||
                    civPanel.Contains("Not On Original Continent", StringComparison.OrdinalIgnoreCase) ||
                    civPanel.Contains("NotOnOriginalContinent", StringComparison.Ordinal);
                Assert(hasForeignContinentScope && !civPanel.Contains("StabilityTarget o..."),
                    $"#590 view_panel(civics) must display full untruncated Vassal Colonies effect including target tag. Got:\n{civPanel}");
            }

            // (c) #586: TradeRelationShortSuppliedStillOnGoing in [L2.2] & view_panel(diplomacy) surface exact short-supplied partner/resource
            var tradeView = BuildBaseEra1View();
            tradeView.Meta.Turn = 304; // Match the notification's observation turn.
            tradeView.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                NotificationId = 804,
                Turn = 304,
                Category = "TradeRelationShortSuppliedStillOnGoing",
                Summary = "TradeRelationShortSuppliedStillOnGoing"
            });
            tradeView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherEmpireName = "Dutch",
                DiplomaticState = "Alliance",
                ExternalTrade = new()
                {
                    RoadStatus = "Active",
                    IsLuxuryTradeAllowed = true,
                    IsStrategicTradeAllowed = true,
                    Offers = new()
                    {
                        new() { ResourceType = "Resource28", ResourceName = "Luxury28", LocalizedName = "Lead", AvailableCount = 2, PurchasedCount = 3, MoneyCost = 200f },
                        new() { ResourceType = "Resource29", ResourceName = "Luxury29", LocalizedName = "Mercury", AvailableCount = 0, PurchasedCount = 2, MoneyCost = 200f }
                    }
                }
            });
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (tradePrompt, _) = TurnPromptAssembler.Assemble(tradeView, manuals, matchMaxTurns: 600);
            string diploPanel = EnginePanelInspector.InspectPanel(tradeView, "diplomacy", "1");
            Assert(tradePrompt.Contains("Short-Supplied Imports") &&
                   tradePrompt.Contains("E1 (Dutch)") &&
                   tradePrompt.Contains("delivering `2/3`") &&
                   tradePrompt.Contains("delivering `0/2`") &&
                   tradePrompt.Contains("Min(Bought, Avail)") &&
                   diploPanel.Contains("SHORT-SUPPLIED: delivering `2/3` copies") &&
                   diploPanel.Contains("SHORT-SUPPLIED: delivering `0/2` copies"),
                $"#586 Short-supplied notification & diplomacy panel enrichment failed.\nDiplo:\n{diploPanel}");

            // (d) #589 & #591: [L2.3] Merchant Era Star states strictly MoneyNet (no lump-sum gains like Power Investor);
            // [L2.4] legend clarifies live remaining MoneyBuyout & view_panel(cities) Money/Science breakdowns
            tradeView.EraAndCulture.EraStars.Add(new()
            {
                DefinitionName = "Fame_EraStar_Merchant",
                LocalizedName = "Merchant",
                Orientation = "Merchant",
                UnlockedLevel = 0,
                MaxLevel = 3,
                CurrentScore = 43668,
                NextThreshold = 45132,
                FameReward = 100
            });
            var (starPrompt, _) = TurnPromptAssembler.Assemble(tradeView, manuals, matchMaxTurns: 600);
            string m00 = manuals.ReadChapter("00")?.MarkdownContent ?? string.Empty;
            string m01 = manuals.ReadChapter("01")?.MarkdownContent ?? string.Empty;
            string m02 = manuals.ReadChapter("02")?.MarkdownContent ?? string.Empty;
            string m05 = manuals.ReadChapter("05")?.MarkdownContent ?? string.Empty;
            Assert(starPrompt.Contains("SimulationEvent_NewTurnBegin") &&
                   starPrompt.Contains("do NOT increment the `Merchant` Era Star") &&
                   starPrompt.Contains("`MoneyBuyout` = live remaining Money cost") &&
                   m00.Contains("do **not** increment `Merchant`") &&
                   m01.Contains("Deed_EraStar_Merchant") &&
                   m01.Contains("do **not** increment `Merchant`") &&
                   m02.Contains("ResourceDepositSupremacyRatio") &&
                   m02.Contains("trade_resources") &&
                   m02.Contains("`Researchers` (`Science`)") &&
                   m05.Contains("ResourceDepositSupremacyRatio"),
                "#583/#585/#587/#589/#591 prompt & manual parity assertions failed.");
        });

        Run("98. Patrol #62 (#592-#599): ActiveTurnsRemaining Auto-Expire Turn, FoodBreakdown ArmyFoodUpkeep vs OtherFoodMods Split, Maxed Tier-4 Religion Guard, DuplicateQueuedHexInBatch, Non-Head Buyout Docs & Buyout Workplace Slot Deltas", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));

            // (a) #592: ActiveTurnsRemaining echoes exact (auto-expires Turn T+N) matching Ready Turn
            var bView = BuildBaseEra1View();
            bView.Meta.Turn = 307;
            bView.EraAndCulture.AffinityOrientation = "Builder";
            bView.EraAndCulture.AffinityStatus = new Dictionary<string, string>
            {
                ["Orientation"] = "Builder",
                ["Ability"] = "builder_industry_mode",
                ["IsToggledOn"] = "True",
                ["CooldownTurns"] = "5",
                ["CooldownDuration"] = "10",
                ["ActiveTurnsRemaining"] = "5"
            };
            var (bPrompt, _) = TurnPromptAssembler.Assemble(bView, manuals, matchMaxTurns: 600);
            Assert(bPrompt.Contains("PostDeactivationCooldown=`10t` (starts AFTER mode turns off — if left until auto-expiry Turn `312`, next activation Ready Turn `322`; if toggled off now, Ready Turn `317`)") &&
                   bPrompt.Contains("ActiveTurnsRemaining=`5` (auto-expires Turn `312`)"),
                $"#592/#604 ActiveTurnsRemaining & post-deactivation cooldown alignment failed.");

            // (b) #595: FormatFoodReconciliationSuffix splits exact ArmyFoodUpkeep from OtherFoodMods using FoodBreakdown (T308 E2 Memphis proof)
            var memphis = new SettlementCompleteState
            {
                Name = "Memphis",
                Status = "City",
                GrowthNet = 3.92f,
                FoodProduced = 412.5f,
                PopulationConsumption = -372.4f,
                FoodBreakdown = new()
                {
                    new() { Label = "GameEffect_Settlement", Gain = 28.92f },
                    new() { Label = "Effect_Infrastructure_Food_Family01_01", Gain = 5f },
                    new() { Label = "Effect_Status_City_Panic07", Gain = -30f }
                }
            };
            memphis.LiveMeasures = new() { MilitaryConsumption = 11.2f };
            string foodRec = EnginePanelInspector.FormatFoodReconciliationSuffix(memphis, totalArmiesPopulation: 2);
            Assert(foodRec.Contains("ArmyFoodUpkeep=`-11.2` (EmpireArmiesPop=`2`)") &&
                   foodRec.Contains("OtherFoodMods=`-24.98`") &&
                   !foodRec.Contains("-36.2"),
                $"#595 Memphis FoodBreakdown must split ArmyFoodUpkeep (-11.2) from the residual (3.92 - 412.5 + 372.4 + 11.2 = -24.98). Got: {foodRec}");

            // (c) #596: State Religion at Tier 4 (all 5 tiers 0..4 adopted) must NOT advertise Tier 4 as Next Unclaimed Locked!
            var rel4View = BuildBaseEra1View();
            rel4View.Religion.StateReligionIndex = 4;
            rel4View.Religion.KnownReligions = new()
            {
                new()
                {
                    ReligionIndex = 4, Name = "Religion 4", FounderEmpireIndex = 2, LeaderEmpireIndex = 2,
                    FollowersCount = 169, HolySitesCount = 6, Tier = 4,
                    AdoptedTenetNames = new() { "ReligionTenet_Tier0_Tenet01", "ReligionTenet_Tier1_Tenet03", "ReligionTenet_Tier2_Tenet05", "ReligionTenet_Tier3_Tenet01", "ReligionTenet_Tier4_Tenet01" }
                }
            };
            rel4View.Religion.Tenets = new()
            {
                new() { DefinitionName = "ReligionTenet_Tier4_Tenet01", LocalizedName = "Raise Monuments", TierIndex = 4, OwnerReligionIndex = 4, IsAvailable = false },
                new() { DefinitionName = "ReligionTenet_Tier4_Tenet02", LocalizedName = "Another Tier4", TierIndex = 4, OwnerReligionIndex = -1, IsAvailable = true }
            };
            var (rel4Prompt, _) = TurnPromptAssembler.Assemble(rel4View, manuals, matchMaxTurns: 600);
            string rel4Panel = EnginePanelInspector.InspectPanel(rel4View, "religion", null);
            Assert(rel4Prompt.Contains("All Tenet Tiers (0–4) Maxed") &&
                   !rel4Prompt.Contains("Next Unclaimed Tier `4` Tenets") &&
                   rel4Panel.Contains("All Tenet Tiers (0–4) Maxed"),
                $"#596 Tier 4 maxed religion must not advertise Tier 4 as locked next tier.\nRelPanel:\n{rel4Panel}");

            // (d) #594: city_queue batch targeting the exact same hex twice rejects immediately with DuplicateQueuedHexInBatch
            var dupView = BuildBaseEra1View();
            int dupTile = 10 * 76 + 74;
            dupView.Settlements[0].SettlementGuid = 3754;
            dupView.Settlements[0].Name = "Koumbi Saleh";
            dupView.Settlements[0].AvailableConstructions = new()
            {
                new()
                {
                    DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", Category = "Extension", IsAvailable = true,
                    ValidPlacementTiles = new() { new() { TileIndex = dupTile, Column = 74, Row = 10, TerritoryIndex = 3 } }
                },
                new()
                {
                    DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", Category = "Extension", IsAvailable = true,
                    ValidPlacementTiles = new() { new() { TileIndex = dupTile, Column = 74, Row = 10, TerritoryIndex = 3 } }
                }
            };
            dupView.Map.ExploredHexTiles = new()
            {
                new() { TileIndex = dupTile, Column = 74, Row = 10, TerritoryIndex = 3, VisibilityState = "Visible" }
            };
            var qHandler = new EditableQueueToolHandler();
            var qCtx = new ToolSessionContext(dupView.Meta.Turn,dupView.Meta.EmpireIndex, new ArenaMatchConfig(), null!, manuals, null!);
            Assert(TurnToolCatalog.TryGetSpec("city_queue", out var cqSpec) && cqSpec != null, "city_queue spec must exist.");
            var dupOutcome = qHandler.ExecuteAsync(
                qCtx,
                new LlmToolCall { Id = "dup1", Name = "city_queue" },
                cqSpec!,
                new Dictionary<string, string>
                {
                    ["cityId"] = "3754",
                    ["op"] = "add",
                    ["items"] = "[{\"item\":\"Extension_Base_Food\",\"x\":74,\"y\":10},{\"item\":\"Extension_Base_Military\",\"x\":74,\"y\":10}]"
                },
                dupView,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!dupOutcome.Succeeded &&
                   dupOutcome.ErrorCode == "DuplicateQueuedHexInBatch" &&
                   dupOutcome.Feedback.Contains("at most 1 queued construction per hex at a time"),
                $"#594 Duplicate same-hex queue batch must fail with DuplicateQueuedHexInBatch. Got: {dupOutcome.ErrorCode} / {dupOutcome.Feedback}");

            // (e) #599: buyout_construction echoes live Workplace slot cap changes (e.g. FoodSlots 3/4 -> 3/3 [FULL])
            var beforeBuy = BuildBaseEra1View();
            beforeBuy.Economy.MoneyStock = 3814.2f;
            beforeBuy.Settlements[0].SettlementGuid = 3754;
            beforeBuy.Settlements[0].Name = "Koumbi Saleh";
            beforeBuy.Settlements[0].Population = 16;
            beforeBuy.Settlements[0].PopulationLimit = 17;
            beforeBuy.Settlements[0].Workplaces = new() { new() { WorkplaceType = "Food", AssignedPopulation = 3, MaxSlots = 4 } };
            beforeBuy.Settlements[0].ConstructionQueue = new() { new() { QueueIndex = 0, DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", TargetTileIndex = dupTile, TargetColumn = 74, TargetRow = 10, BuyoutMoneyCost = 609f } };
            var afterBuy = BuildBaseEra1View();
            afterBuy.Economy.MoneyStock = 3205.2f;
            afterBuy.Settlements[0].SettlementGuid = 3754;
            afterBuy.Settlements[0].Name = "Koumbi Saleh";
            afterBuy.Settlements[0].Population = 16;
            afterBuy.Settlements[0].PopulationLimit = 16;
            afterBuy.Settlements[0].Workplaces = new() { new() { WorkplaceType = "Food", AssignedPopulation = 3, MaxSlots = 3 } };
            afterBuy.Settlements[0].ConstructionQueue = new();
            var (buyOk, buyMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                1,
                new GameActionCommandDto { ActionId = "b599", ActionType = "buyout_construction", Parameters = new() { ["settlementGuid"] = "3754", ["constructionIndex"] = "0", ["buyoutType"] = "Money" } },
                new GameActionResultDto { Succeeded = true },
                beforeBuy,
                afterBuy);
            Assert(buyOk && buyMsg.Contains("FoodSlots=`3/4 -> 3/3` [FULL]"),
                $"#599 buyout_construction diff must echo FoodSlots 3/4 -> 3/3 [FULL]. Got: {buyMsg}");

            // (f) #593 & #597: Current buyout tool schema & manuals + Farmer Operation.Set / ArmyDestroyed trigger quirk
            string buyoutSpecDesc = TurnToolCatalog.AllSpecs["city_buyout"].ShortDescription;
            string m01 = manuals.ReadChapter("01")?.MarkdownContent ?? string.Empty;
            string m02 = manuals.ReadChapter("02")?.MarkdownContent ?? string.Empty;
            Assert(buyoutSpecDesc.Contains("only the current construction") &&
                   m02.Contains("Only the current construction") &&
                   m02.Contains("1 Queued Construction Per Hex") &&
                   m01.Contains("Operation.Set(SumOfPopulationAndUnits)") &&
                   m01.Contains("ArmyDestroyed"),
                "#593/#594/#597 tool schema & manual clarifications failed.");
        });

        Run("99. Patrol #63 (#600-#607): AmbiguousBuyoutItem Guard, Exact Strategic04 Coal->SteamEngine Tech, Borough.CanBeExtended Rule, Unified Faith Summary, PostDeactivationCooldown, SameDistrictAlreadyBuilt Before NoValidHexes, Public Fame-Tooltip Rival EraStars & Queued Full-Slot Worker Warning", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));

            // (a) #600: city_buyout(item=...) rejects with AmbiguousBuyoutItem when multiple identical rows exist without x,y
            var ambView = BuildBaseEra1View();
            ambView.Meta.WorldWidth = 76;
            ambView.Settlements[0].SettlementGuid = 3754;
            ambView.Settlements[0].Name = "Koumbi Saleh";
            ambView.Settlements[0].ConstructionQueue = new()
            {
                new() { QueueIndex = 0, DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", TargetTileIndex = 12 * 76 + 73, TargetColumn = 73, TargetRow = 12, BuyoutMoneyCost = 957f },
                new() { QueueIndex = 1, DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", TargetTileIndex = 13 * 76 + 73, TargetColumn = 73, TargetRow = 13, BuyoutMoneyCost = 1204f }
            };
            var (ambErr, ambCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "b600a", "city_buyout", new Dictionary<string, string> { ["cityId"] = "3754", ["mode"] = "money", ["item"] = "Extension_Base_Food" }, ambView);
            var (disambErr, disambCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "b600b", "city_buyout", new Dictionary<string, string> { ["cityId"] = "3754", ["mode"] = "money", ["item"] = "Extension_Base_Food", ["x"] = "73", ["y"] = "12" }, ambView);
            Assert(ambCmd == null && ambErr != null && ambErr.Contains("AmbiguousBuyoutItem") && ambErr.Contains("[0] Extension_Base_Food@(73,12)") && ambErr.Contains("[1] Extension_Base_Food@(73,13)") &&
                   disambErr == null && disambCmd != null && disambCmd.Parameters["constructionIndex"] == "0",
                $"#600 AmbiguousBuyoutItem guard failed. ambErr={ambErr} disambErr={disambErr} disambIdx={disambCmd?.Parameters.GetValueOrDefault("constructionIndex")}");

            // (b) #601: Strategic04 (Coal) must match Steam Engine (Technology_Era5_03), NEVER Era 2 Craftsmanship ("Charcoal Kiln")!
            var coalView = BuildBaseEra1View();
            coalView.Meta.WorldWidth = 76;
            coalView.Settlements[0].SettlementGuid = 900;
            coalView.Settlements[0].Name = "Harappa";
            coalView.Settlements[0].MainTerritoryIndex = 10;
            coalView.Settlements[0].AttachedTerritoryIndices = new() { 10 };
            coalView.Economy.Resources = new()
            {
                new() { Name = "Strategic04", LocalizedName = "Coal", IsStrategic = true, HasAppeared = true, IsExtractionUnlocked = false, DepositsInOwnTerritories = 1 }
            };
            coalView.Map.ExploredTerritories = new()
            {
                new()
                {
                    TerritoryIndex = 10, Name = "HarappaTerr", OwnerEmpireIndex = coalView.Meta.EmpireIndex, ExploredRatio = 1f, TotalTileCount = 20,
                    ExploredResourceDeposits = new()
                    {
                        new() { TileIndex = 5 * 76 + 43, Column = 43, Row = 5, TerritoryIndex = 10, ResourceName = "Strategic04", LocalizedResourceName = "Coal", IsStrategic = true, HasExtractor = false }
                    }
                }
            };
            coalView.Technology.AllTechnologies = new()
            {
                new() { DefinitionName = "Technology_Era2_08", LocalizedName = "Craftsmanship", EraIndex = 2, State = "Completed", ExactUnlocks = new() { "Charcoal Kiln (Infrastructure_Industry_Family02_01)" } },
                new() { DefinitionName = "Technology_Era5_03", LocalizedName = "Steam Engine", EraIndex = 5, State = "Locked", ExactUnlocks = new() { "Resource: Strategic04 (Strategic04)" } }
            };
            string harappaPanel = EnginePanelInspector.InspectPanel(coalView, "cities", "900");
            Assert(harappaPanel.Contains("Steam Engine (`Technology_Era5_03`, Era 5, State=`Locked`)") &&
                   !harappaPanel.Contains("Craftsmanship (`Technology_Era2_08`"),
                $"#601 Coal Extractor must cite Steam Engine (Technology_Era5_03), not Craftsmanship/Charcoal Kiln.\nPanel:\n{harappaPanel}");

            // (c) #603: Unified Empire Faith summary aligns [L2.3], [L2.7], view_panel(economy), and view_panel(religion) when State Atheism diverges FaithTotal vs SettlementsSum
            var faithView = BuildBaseEra1View();
            faithView.Economy.FaithTotal = 590.9f;
            faithView.Economy.FaithBreakdown = new() { new() { Label = "Settlement", Gain = 590.9f } };
            faithView.Settlements[0].Yields.Faith = 1238.0f;
            var (faithPrompt, _) = TurnPromptAssembler.Assemble(faithView, manuals, matchMaxTurns: 600);
            string faithEco = EnginePanelInspector.InspectPanel(faithView, "economy", null);
            string faithRel = EnginePanelInspector.InspectPanel(faithView, "religion", null);
            const string expectedFaith = "`+590.9/t` (Engine `SumOfFaithInEmpire`; `SettlementsSum=+1238.0/t`)";
            Assert(faithPrompt.Contains($"Faith={expectedFaith}") &&
                   faithEco.Contains($"Faith={expectedFaith}") &&
                   faithRel.Contains($"Empire Faith Output**: {expectedFaith}"),
                $"#603 Faith alignment failed across HUD & panels.\nEco:\n{faithEco}\nRel:\n{faithRel}");

            // (d) #604: Active Builder/Scientist mode shows PostDeactivationCooldown (never concurrent!) + manual 01 updated
            var m01 = manuals.ReadChapter("01")?.MarkdownContent ?? string.Empty;
            var m02 = manuals.ReadChapter("02")?.MarkdownContent ?? string.Empty;
            Assert(!m01.Contains("ticks concurrently from activation") &&
                   m01.Contains("starts AFTER the mode turns off") &&
                   m02.Contains("Borough.CanBeExtended") &&
                   m02.Contains("AmbiguousBuyoutItem"),
                "#600/#602/#604 manual rules update verification failed.");

            // (e) #605: city_queue(add) targeting a hex already holding the EXACT SAME built district rejects with SameDistrictAlreadyBuilt even when validOpts.Count == 0
            var sameView = BuildBaseEra1View();
            int tile73_12 = 12 * 76 + 73;
            sameView.Settlements[0].SettlementGuid = 3754;
            sameView.Settlements[0].Name = "Koumbi Saleh";
            sameView.Settlements[0].Districts = new()
            {
                new() { DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", DistrictType = "Extension", TileIndex = tile73_12, Column = 73, Row = 12, Yields = new FimsDto { Food = 12 } }
            };
            sameView.Settlements[0].AvailableConstructions = new()
            {
                new() { DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", Category = "Extension", IsAvailable = true, ValidPlacementTiles = new() }
            };
            var qHandler = new EditableQueueToolHandler();
            var qCtx = new ToolSessionContext(sameView.Meta.Turn,sameView.Meta.EmpireIndex, new ArenaMatchConfig(), null!, manuals, null!);
            Assert(TurnToolCatalog.TryGetSpec("city_queue", out var cqSpec) && cqSpec != null, "city_queue spec must exist.");
            var sameOutcome = qHandler.ExecuteAsync(
                qCtx,
                new LlmToolCall { Id = "same605", Name = "city_queue" },
                cqSpec!,
                new Dictionary<string, string> { ["cityId"] = "3754", ["op"] = "add", ["item"] = "Extension_Base_Food", ["x"] = "73", ["y"] = "12" },
                sameView,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!sameOutcome.Succeeded &&
                   sameOutcome.ErrorCode == "SameDistrictAlreadyBuilt" &&
                   sameOutcome.Feedback.Contains("ALREADY holds a built Farmers Quarter") &&
                   sameOutcome.Feedback.Contains("requires a **different** district type"),
                $"#605 SameDistrictAlreadyBuilt must preempt NoValidHexes. Got: {sameOutcome.ErrorCode} / {sameOutcome.Feedback}");

            // (f) #606: Public top-left Fame Leaderboard tooltip EraStars appear in BOTH [L2.3] Fame & Standings and view_panel(diplomacy)
            var starView = BuildBaseEra1View();
            starView.Meta.EmpireIndex = 2;
            starView.Meta.EndGameEraLimit = 6;
            starView.Meta.KnownFameStandings = new()
            {
                new() { EmpireIndex = 0, EmpireName = "Ming", EraIndex = 5, Fame = 13308f, Rank = 0, IsAlive = true, IsSelf = false },
                new() { EmpireIndex = 2, EmpireName = "Khmer", EraIndex = 5, Fame = 6400f, Rank = 1, IsAlive = true, IsSelf = true }
            };
            starView.Diplomacy.MajorRelations = new()
            {
                new() { OtherEmpireIndex = 0, OtherEmpireName = "Ming", OtherFactionName = "Civilization_Era4_MingChina", OtherEraIndex = 5, DiplomaticState = "Alliance", TurnWhenStateBegun = 136 }
            };
            var pubStars = new Dictionary<int, (int EraStarsCount, int EraStarsRequired)>
            {
                [0] = (13, 7),
                [2] = (2, 7)
            };
            var (pubPrompt, _) = TurnPromptAssembler.Assemble(starView, manuals, matchMaxTurns: 600, publicFameEraStars: pubStars);
            string pubDiplo = EnginePanelInspector.InspectPanel(starView, "diplomacy", null, pubStars);
            Assert(pubPrompt.Contains("E0 Ming: `13308` Fame (Era 5, EraStars `13/7`)") &&
                   pubPrompt.Contains("YOU(E2): `6400` Fame (Era 5, EraStars `2/7`)") &&
                   pubDiplo.Contains("Era 5, EraStars `13/7`") &&
                   !pubDiplo.Contains("EraStars `13/7` [NextEraUnlocked]") &&
                   !pubPrompt.Contains("EraStars `13/7` [NextEraUnlocked]"),
                $"#606 Public Fame-tooltip EraStars rendering failed.\nDiplo:\n{pubDiplo}");

            // (g) #607: [L2.4] FormatQueuedOverbuildTag surfaces [DisplacesFullSlotWorker] on queued overbuilds targeting FULL workplace slots
            var fullCity = new SettlementCompleteState
            {
                SettlementGuid = 815,
                Name = "Memphis",
                Status = "City",
                Workplaces = new() { new() { WorkplaceType = "Food", AssignedPopulation = 12, MaxSlots = 12, GainPerPopulation = 10f } },
                Districts = new()
                {
                    new() { DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", DistrictType = "Extension", TileIndex = 500, Column = 44, Row = 6, Yields = new FimsDto { Food = 22 } }
                },
                ConstructionQueue = new()
                {
                    new() { QueueIndex = 0, DefinitionName = "Extension_Base_Science", LocalizedName = "Research Quarter", TargetTileIndex = 500, TargetColumn = 44, TargetRow = 6 }
                }
            };
            string qOverTag = EnginePanelInspector.FormatQueuedOverbuildTag(fullCity, fullCity.ConstructionQueue[0]);
            Assert(qOverTag.Contains("[ReplacesBuilt: Farmers Quarter (LiveOut:F:+22)]") &&
                   qOverTag.Contains("[LosesSlots:+1 Food]") &&
                   qOverTag.Contains("[DisplacesFullSlotWorker: Food 12/12 FULL"),
                $"#607 FormatQueuedOverbuildTag must include DisplacesFullSlotWorker when Food slot is FULL. Got: {qOverTag}");
        });

        Run("100. Patrol #64 (#608-#616): [L2.6] Left-Pole Ideology Tier=2/2 Alignment, [L2.7] OwnTerrsFollowingState & Followers=0 Reconciliation, NarrativeEvent EventAnchor & Multi-City Status Diff Echo, Exact Starvation GrowthStock +100 Wrap Formula, Active Affinity Replacement & City Policy Manuals", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));

            // (a) #614: [L2.6] Ideological Axes must use ComputeIdeologyTier (Left-Pole -10 => Tier=2/2 [Left Extreme -10..-7], NEVER raw SectionIndex=0!)
            var ideoView = BuildBaseEra1View();
            ideoView.CultureAndCivics.IdeologicalAxes = new()
            {
                new() { AxisName = "IdeologicalAxis_Economic", LocalizedAxisName = "Economic", OrientationName = "Collectivism", Value = -10, SectionIndex = 0, IsActive = true },
                new() { AxisName = "IdeologicalAxis_Order", LocalizedAxisName = "Order", OrientationName = "Anarchist", Value = -9, SectionIndex = 0, IsActive = true },
                new() { AxisName = "IdeologicalAxis_Social", LocalizedAxisName = "Social", OrientationName = "Progressive", Value = 10, SectionIndex = 1, IsActive = true }
            };
            var (ideoPrompt, _) = TurnPromptAssembler.Assemble(ideoView, manuals, matchMaxTurns: 600);
            Assert(ideoPrompt.Contains("Economic: `Collectivism` (Value=`-10`, Tier=`2/2` [Left Extreme -10..-7]") &&
                   ideoPrompt.Contains("Order: `Anarchist` (Value=`-9`, Tier=`2/2` [Left Extreme -10..-7]") &&
                   ideoPrompt.Contains("Social: `Progressive` (Value=`10`, Tier=`2/2` [Right Extreme +7..+10]") &&
                   !ideoPrompt.Contains("`Collectivism` (Value=`-10`, Tier=`0`)"),
                $"#614 [L2.6] Ideology left-pole Tier alignment failed.\nPrompt snippet:\n{ideoPrompt}");

            // (b) #611: [L2.7] State Religion surfaces OwnTerrsFollowingState=0/N and Followers=0 passive-spread reconciliation
            var rel0View = BuildBaseEra1View();
            rel0View.Meta.EmpireIndex = 3;
            rel0View.Settlements[0].MainTerritoryIndex = 33;
            rel0View.Settlements[0].AttachedTerritoryIndices = new() { 33, 34 };
            rel0View.Religion.StateReligionIndex = 5;
            rel0View.Religion.StateReligionName = "Religion 5";
            rel0View.Religion.KnownReligions = new()
            {
                new() { ReligionIndex = 5, Name = "Religion 5", FounderEmpireIndex = 3, LeaderEmpireIndex = 3, Tier = 2, FollowersCount = 0, HolySitesCount = 3 },
                new() { ReligionIndex = 4, Name = "Religion 4", FounderEmpireIndex = 2, LeaderEmpireIndex = 2, Tier = 4, FollowersCount = 183, HolySitesCount = 6 }
            };
            rel0View.Religion.TerritoryReligiousSpheres = new()
            {
                new() { TerritoryIndex = 33, DominantIndex = 4, DominantStrength = 25f },
                new() { TerritoryIndex = 34, DominantIndex = 1, DominantStrength = 40f }
            };
            var (rel0Prompt, _) = TurnPromptAssembler.Assemble(rel0View, manuals, matchMaxTurns: 600);
            Assert(rel0Prompt.Contains("OwnTerrsFollowingState=`0/2`") &&
                   rel0Prompt.Contains("no missionary units in HUMANKIND"),
                $"#611 [L2.7] State Religion OwnTerrsFollowingState reconciliation failed.");

            // (c) #613: NarrativeEvent shows [EventAnchor: ...] with multi-city scope warning AND choose_narrative_event diff lists EVERY affected city (including clamped 100% Harappa!)
            var evBefore = BuildBaseEra1View();
            evBefore.Settlements = new()
            {
                new() { SettlementGuid = 790, Name = "Harappa", Status = "City", Column = 34, Row = 16, StabilityTarget = 100f, StabilityBreakdown = new() { new() { Label = "Settlement", Gain = -77f }, new() { Label = "Districts", Gain = 177f } } },
                new() { SettlementGuid = 2238, Name = "Bibracte", Status = "City", Column = 43, Row = 16, StabilityTarget = 100f, StabilityBreakdown = new() { new() { Label = "Settlement", Gain = -20f }, new() { Label = "Districts", Gain = 120f } } }
            };
            evBefore.EventsAndNotifications.PendingNarrativeEvents = new()
            {
                new()
                {
                    EventGuid = 4662, DefinitionName = "NarrativeEvent_Regular140", Title = "The Human Carnival",
                    Description = "People from your cities pay to see them.", TargetEntityGuid = 790, TargetColumn = 34, TargetRow = 16,
                    LocalizationArgs = new() { "Harappa" },
                    Choices = new()
                    {
                        new() { ChoiceIndex = 0, Title = "Refuse", IsAvailable = true, EffectLines = new() { "Status:Status_City_Mourning11 for 10t" } }
                    }
                }
            };
            var evItems = MandatoryDecisionService.EvaluateAll(evBefore);
            var neEv = evItems.FirstOrDefault(x => x.Category == "NarrativeEvent");
            Assert(neEv != null &&
                   neEv.ShortPromptLine.Contains("[EventAnchor: Harappa (`cityId=\"790\"`) @ (34,16)") &&
                   neEv.ShortPromptLine.Contains("City Status effects may apply to all matching/empire Cities"),
                $"#613 MandatoryDecisionService EventAnchor scope note failed. Got:\n{neEv?.ShortPromptLine}");

            var evAfter = BuildBaseEra1View();
            evAfter.Settlements = new()
            {
                new()
                {
                    SettlementGuid = 790, Name = "Harappa", Status = "City", Column = 34, Row = 16, StabilityTarget = 100f,
                    ActiveStatuses = new() { new() { DefinitionName = "Status_City_Mourning11", RemainingTurns = 10 } },
                    StabilityBreakdown = new() { new() { Label = "Settlement", Gain = -52f }, new() { Label = "Districts", Gain = 177f }, new() { Label = "Effect_Status_City_Mourning11", Gain = -25f } }
                },
                new()
                {
                    SettlementGuid = 2238, Name = "Bibracte", Status = "City", Column = 43, Row = 16, StabilityTarget = 95f,
                    ActiveStatuses = new() { new() { DefinitionName = "Status_City_Mourning11", RemainingTurns = 10 } },
                    StabilityBreakdown = new() { new() { Label = "Settlement", Gain = 0f }, new() { Label = "Districts", Gain = 120f }, new() { Label = "Effect_Status_City_Mourning11", Gain = -25f } }
                }
            };
            var (evOk, evDiffMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                3,
                new GameActionCommandDto { ActionId = "ev613", ActionType = "choose_narrative_event", Parameters = new() { ["eventGuid"] = "4662", ["choiceIndex"] = "0" } },
                new GameActionResultDto { Succeeded = true },
                evBefore,
                evAfter);
            Assert(evOk &&
                   evDiffMsg.Contains("Status_City_Mourning11") &&
                   evDiffMsg.Contains("Harappa") &&
                   evDiffMsg.Contains("Bibracte"),
                $"#613 choose_narrative_event diff must list BOTH Harappa (clamped 100%) and Bibracte. Got: {evDiffMsg}");

            // (d) #616, #608/#612, #610: Exact starvation GrowthStock +100 wrap formula + Active Affinity replacement + city_admin(op='policy') manual docs
            var starvNotifView = BuildBaseEra1View();
            starvNotifView.Meta.Turn = 315;
            starvNotifView.Meta.Turn = 315; // Match the notification's observation turn.
            starvNotifView.EventsAndNotifications.RecentNotifications = new()
            {
                new() { NotificationId = 1001, Turn = 315, Category = "PopulationLossStarvation", Summary = "PopulationLossStarvation" }
            };
            var (starvNotifPrompt, _) = TurnPromptAssembler.Assemble(starvNotifView, manuals, matchMaxTurns: 600);
            string m00 = manuals.ReadChapter("00")?.MarkdownContent ?? string.Empty;
            string m01 = manuals.ReadChapter("01")?.MarkdownContent ?? string.Empty;
            string m02 = manuals.ReadChapter("02")?.MarkdownContent ?? string.Empty;
            Assert(starvNotifPrompt.Contains("new GrowthStock = (GrowthStock + StockDelta) + GrowthLimit") &&
                   m00.Contains("only Legacy Traits carry over across Eras") &&
                   m01.Contains("belongs strictly to your **CURRENT** Culture's Affinity") &&
                   m02.Contains("new GrowthStock = (GrowthStock + GrowthNet) + GrowthLimit") &&
                   m02.Contains("city_admin(op=\"policy\""),
                "#608/#610/#612/#616 starvation wrap arithmetic, affinity replacement, or policy manual verification failed.");
        });

        Run("101. Patrol #65 (#617-#618): Active Land Raiser/Collective Minds Early Toggle-Off & AffinityModeActiveLocked (Never AffinityOnCooldown) + Zero-Delivered Foreign Trade 0.0/t Upkeep Parity", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));

            // (a) #617: When IsToggledOn=True and MinActiveLockTurns=0 with CooldownTurns=2 & 3754:Ready, use_affinity MUST stay mounted & pass pre-flight for early toggle-off on 3754!
            var activeOffView = BuildBaseEra1View();
            activeOffView.Meta.Turn = 316;
            activeOffView.EraAndCulture.AffinityOrientation = "Builder";
            activeOffView.Settlements = new()
            {
                new() { SettlementGuid = 805, Name = "Babylon", Status = "City", IndustryModeActive = false },
                new() { SettlementGuid = 3754, Name = "Koumbi Saleh", Status = "City", IndustryModeActive = true }
            };
            activeOffView.EraAndCulture.AffinityStatus = new()
            {
                ["Orientation"] = "Builder",
                ["Ability"] = "builder_industry_mode",
                ["IsToggledOn"] = "True",
                ["CooldownTurns"] = "2",
                ["CooldownDuration"] = "10",
                ["ActiveTurnsRemaining"] = "2",
                ["MinActiveLockTurns"] = "0",
                ["MinActiveLockDuration"] = "1",
                ["FailureFlags"] = "None",
                ["CityEligibility"] = "805:ActionAlreadyPerformed; 3754:Ready"
            };
            var (availToggleOff, reasonToggleOff) = ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity", activeOffView);
            string? toggleOffErr = SimulationOrderToolHandler.ValidateAgainstLiveState(
                new GameActionCommandDto { ActionId = "a617a", ActionType = "use_affinity_ability", Parameters = new() { ["ability"] = "builder_industry_mode", ["settlementGuid"] = "3754" } },
                activeOffView);
            string? otherCityErr = SimulationOrderToolHandler.ValidateAgainstLiveState(
                new GameActionCommandDto { ActionId = "a617b", ActionType = "use_affinity_ability", Parameters = new() { ["ability"] = "builder_industry_mode", ["settlementGuid"] = "805" } },
                activeOffView);
            var (activeOffPrompt, _) = TurnPromptAssembler.Assemble(activeOffView, manuals, matchMaxTurns: 600);
            Assert(availToggleOff && toggleOffErr == null &&
                   otherCityErr != null && otherCityErr.Contains("CityModeAlreadyActiveElsewhere") &&
                   !activeOffPrompt.Contains("AffinityOnCooldown(2t)") &&
                   activeOffPrompt.Contains("toggles it OFF early"),
                $"#617 Active mode early toggle-off gating failed. avail={availToggleOff}({reasonToggleOff}), toggleOffErr={toggleOffErr}, otherCityErr={otherCityErr}");

            // (b) #617: When IsToggledOn=True and MinActiveLockTurns=1, use_affinity MUST hide as AffinityModeActiveLocked (NEVER AffinityOnCooldown!)
            activeOffView.EraAndCulture.AffinityStatus["MinActiveLockTurns"] = "1";
            activeOffView.EraAndCulture.AffinityStatus["ActiveTurnsRemaining"] = "10";
            activeOffView.EraAndCulture.AffinityStatus["CooldownTurns"] = "10";
            var (availLocked, reasonLocked) = ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity", activeOffView);
            string? lockedErr = SimulationOrderToolHandler.ValidateAgainstLiveState(
                new GameActionCommandDto { ActionId = "a617c", ActionType = "use_affinity_ability", Parameters = new() { ["ability"] = "builder_industry_mode", ["settlementGuid"] = "3754" } },
                activeOffView);
            Assert(!availLocked && reasonLocked.Contains("AffinityModeActiveLocked") && !reasonLocked.Contains("AffinityOnCooldown") &&
                   lockedErr != null && lockedErr.Contains("AffinityModeActiveLocked"),
                $"#617 MinActiveLockTurns=1 must report AffinityModeActiveLocked. Got: avail={availLocked}({reasonLocked}), lockedErr={lockedErr}");

            // (c) #618: Zero-delivered (Avail=0, Bought=2) trade offers incur 0.0/t upkeep (excluded from NumberOfDifferentResourceTraded) — panel must NOT claim cancelling saves 3.7/t!
            var trade0View = BuildBaseEra1View();
            trade0View.Meta.Turn = 316;
            trade0View.Diplomacy.MajorRelations = new()
            {
                new()
                {
                    OtherEmpireIndex = 1, OtherEmpireName = "Persians", OtherFactionName = "Civilization_Era5_AfsharidPersia",
                    OtherEraIndex = 5, DiplomaticState = "Alliance", ActiveAgreements = "FreeTrade",
                    ExternalTrade = new()
                    {
                        IsLuxuryTradeAllowed = true, IsStrategicTradeAllowed = true,
                        BaseUpkeep = 4.8f, CurrentUpkeep = 18.739f, IncreaseResourceUpkeep = 22.68f, DecreaseResourceUpkeep = 15.067f,
                        Offers = new()
                        {
                            new() { ResourceType = "Resource01", ResourceName = "Strategic01", LocalizedName = "Horses", IsStrategic = true, AvailableCount = 3, PurchasedCount = 3 },
                            new() { ResourceType = "Resource29", ResourceName = "Luxury29", LocalizedName = "Mercury", IsStrategic = false, AvailableCount = 0, PurchasedCount = 2 }
                        }
                    }
                }
            };
            trade0View.Meta.Turn = 316; // Match the notification's observation turn.
            trade0View.EventsAndNotifications.RecentNotifications = new()
            {
                new() { NotificationId = 1100, Turn = 316, Category = "TradeRelationShortSuppliedStillOnGoing", Summary = "TradeRelationShortSuppliedStillOnGoing" }
            };
            string dipPanel618 = EnginePanelInspector.InspectPanel(trade0View, "diplomacy", "1");
            var (trade0Prompt, _) = TurnPromptAssembler.Assemble(trade0View, manuals, matchMaxTurns: 600);
            string m04 = manuals.ReadChapter("04")?.MarkdownContent ?? string.Empty;
            Assert(dipPanel618.Contains("`1` actively delivered & billed, `1` zero-delivered at `0.0/t` upkeep") &&
                   dipPanel618.Contains("LinkUpkeepContribution=`0.0/t` (0 delivered — excluded from `NumberOfDifferentResourceTraded`") &&
                   trade0Prompt.Contains("incurs **`0.0/t`** link upkeep while `Avail=0`") &&
                   m04.Contains("`AddType` and `RemoveType` forecast upkeep for the link") &&
                   m04.Contains("Check `delivering` for receipts") &&
                   !m04.Contains("distinct actively-delivered (`Avail > 0`) resource types"),
                $"#618 Zero-delivered foreign trade 0.0/t upkeep parity failed.\nDiplo:\n{dipPanel618}");
        });

        Run("102. Patrol #66 (#619-#621): Resource Supremacy Own-Produced-Only Rule (Foreign Licenses Excluded), AssetBundle NarrativeEvent Choice Scope ([Scope: All Cities]), & ActiveOwnGrievances Diff Reporting", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));

            // (a) #619: Wondrous Luxury Manufactory lock notes must state OWN EXTRACTED/PRODUCED accesses ONLY (foreign trade_buy licenses do NOT count!) and reflect 30% when Trade Resources civic is enacted
            var sageView = BuildBaseEra1View();
            sageView.Settlements[0].SettlementGuid = 2238;
            sageView.Settlements[0].Name = "Bibracte";
            sageView.Economy.Resources = new()
            {
                new() { Name = "Luxury12", LocalizedName = "Sage", IsStrategic = false, ExtractedInOwnTerritories = 4, TotalAccessCount = 10f,
                    HasAppeared = true, MapResourceName = "Resource12", WondrousDefinitionName = "Extension_Wondrous_Resource12",
                    ResourceDepositSupremacyRatio = 0.5f }
            };
            sageView.Settlements[0].AvailableConstructions = new()
            {
                new()
                {
                    DefinitionName = "Extension_Wondrous_Resource12", LocalizedName = "Sage Manufactory", Category = "Extension",
                    IsAvailable = false, FailureFlags = "NotEnoughStrategicOrLuxuryResources, NotEnoughLuxuryResources"
                }
            };
            string sageMap = LiveMapDatabase.ExecuteMapCity(sageView, "2238", "Extension_Wondrous_Resource12", compact: true);
            string sagePanel = EnginePanelInspector.InspectPanel(sageView, "cities", "2238");
            string m02 = manuals.ReadChapter("02")?.MarkdownContent ?? string.Empty;
            Assert(sageMap.Contains("OWN EXTRACTED / PRODUCED accesses ONLY") &&
                   sageMap.Contains("foreign `trade_buy` licenses do **NOT** count") &&
                   sageMap.Contains("Your OwnExtracted=`4` vs TotalAccess=`10`") &&
                   !sageMap.Contains("via extraction/trade") &&
                   sagePanel.Contains("OWN EXTRACTED / PRODUCED accesses ONLY") &&
                   m02.Contains("foreign `trade_buy` licenses NEVER count toward Resource Supremacy"),
                $"#619 Resource Supremacy own-produced-only clarity failed.\nMap:\n{sageMap}");

            // When Civics_Economy04_Choice02 (Trade Resources, -0.2) is enacted, required share drops 50% -> 30%
            sageView.CultureAndCivics.Civics.Add(new CivicStateDto { DefinitionName = "Civics_Economy04", ActiveChoiceName = "Civics_Economy04_Choice02" });
            Assert(LiveMapDatabase.ExecuteMapCity(sageView, "2238", "Extension_Wondrous_Resource12", compact: true).Contains(">=50%"),
                "A civic alone cannot override the live resource threshold.");
            sageView.Economy.Resources.Single().ResourceDepositSupremacyRatio = 0.3f;
            string sageMap30 = LiveMapDatabase.ExecuteMapCity(sageView, "2238", "Extension_Wondrous_Resource12", compact: true);
            Assert(sageMap30.Contains(">=30%"), $"#619 Trade Resources civic should reflect >=30% supremacy ratio. Got:\n{sageMap30}");

            // (b) #620: OfficialEnglishLocalization.ResolveNarrativeStatusScope resolves exact AssetBundle TargetID scopes for Regular140 & Regular276 into MandatoryDecisionService [L2.1]
            string? sc276 = OfficialEnglishLocalization.ResolveNarrativeStatusScope("NarrativeEvent_Regular276", "Status_City_Demonstration12");
            string? sc140 = OfficialEnglishLocalization.ResolveNarrativeStatusScope("NarrativeEvent_Regular140", "Status_City_Mourning11");
            Assert(sc276 == "All Cities" && sc140 == "All Cities",
                $"#620 AssetBundle NarrativeEvent scope lookup failed: Regular276={sc276}, Regular140={sc140}");

            var ev276View = BuildBaseEra1View();
            ev276View.Settlements[0].SettlementGuid = 815;
            ev276View.Settlements[0].Name = "Memphis";
            ev276View.EventsAndNotifications.PendingNarrativeEvents = new()
            {
                new()
                {
                    EventGuid = 4666, DefinitionName = "NarrativeEvent_Regular276", Title = "Inconvenient Truths (I)",
                    TargetEntityGuid = 815, TargetColumn = 35, TargetRow = 24, LocalizationArgs = new() { "Memphis" },
                    Choices = new()
                    {
                        new() { ChoiceIndex = 2, Title = "Act", IsAvailable = true, EffectLines = new() { "Science +800", "Status:Status_City_Demonstration12 for 10t" } }
                    }
                }
            };
            var ev276Items = MandatoryDecisionService.EvaluateAll(ev276View);
            var ne276 = ev276Items.FirstOrDefault(x => x.Category == "NarrativeEvent");
            Assert(ne276 != null && ne276.ShortPromptLine.Contains("[Scope: All Cities]"),
                $"#620 [L2.1] NarrativeEvent choice effect must display [Scope: All Cities]. Got:\n{ne276?.ShortPromptLine}");

            // (c) #621: Renouncing the last active grievance reports ActiveOwnGrievances=0 (1 renounced/inactive record in history) + unmount note instead of misleading RemainingGrievances=1
            var grBefore = BuildBaseEra1View();
            grBefore.Meta.EmpireIndex = 3;
            grBefore.Diplomacy.Grievances = new()
            {
                new() { Index = 0, AggrievedEmpireIndex = 3, OffenderEmpireIndex = 2, GrievanceType = "DiscardedCivicsShakedown", Status = "Active" }
            };
            var grAfter = BuildBaseEra1View();
            grAfter.Meta.EmpireIndex = 3;
            grAfter.Diplomacy.Grievances = new()
            {
                new() { Index = 0, AggrievedEmpireIndex = 3, OffenderEmpireIndex = 2, GrievanceType = "DiscardedCivicsShakedown", Status = "Renounced" }
            };
            var (grOk, grMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                3,
                new GameActionCommandDto { ActionId = "gr621", ActionType = "grievance_action", Parameters = new() { ["otherEmpireIndex"] = "2", ["grievanceIndex"] = "0", ["action"] = "RenounceGrievance" } },
                new GameActionResultDto { Succeeded = true },
                grBefore,
                grAfter);
            Assert(grOk &&
                   grMsg.Contains("ActiveOwnGrievances=`0`") &&
                   grMsg.Contains("1 renounced/inactive") &&
                   grMsg.Contains("grievance` tool unmounts dynamically") &&
                   !grMsg.Contains("RemainingGrievances=`1`"),
                $"#621 RenounceGrievance diff must report ActiveOwnGrievances=0 instead of RemainingGrievances=1. Got: {grMsg}");
        });

        Run("103. Patrol #67 (#622-#630): RouteBaseUpkeep, Partner+Empire Trade Diffs, trade_buy Cap=24, OverCap AssignableIdle Split, Builder/Scientist Post-Deactivation Cooldown, PopCap Growth Rule & Policy Workplace Diff", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));

            // (a) #622 & #624: Diplomacy panel exposes RouteBaseUpkeep (explaining cross-partner upkeep asymmetry) & clarifies CancelAllLinkUpkeep saves link upkeep only (excluding per-copy bonuses)
            var trView = BuildBaseEra1View();
            trView.Diplomacy.MajorRelations = new()
            {
                new()
                {
                    OtherEmpireIndex = 2, OtherEmpireName = "Khmer", OtherFactionName = "Civilization_Era3_KhmerEmpire",
                    OtherEraIndex = 5, DiplomaticState = "Alliance", ActiveAgreements = "FreeTrade",
                    ExternalTrade = new()
                    {
                        IsLuxuryTradeAllowed = true, IsStrategicTradeAllowed = true,
                        BaseUpkeep = 29.6f, CurrentUpkeep = 92.9f, IncreaseResourceUpkeep = 115.6f, DecreaseResourceUpkeep = 72.1f,
                        Offers = new()
                        {
                            new() { ResourceType = "Resource21", ResourceName = "Luxury21", LocalizedName = "Incense", IsStrategic = false, AvailableCount = 3, PurchasedCount = 3 }
                        }
                    }
                }
            };
            string trDip = EnginePanelInspector.InspectPanel(trView, "diplomacy", "2");
            string m04 = manuals.ReadChapter("04")?.MarkdownContent ?? string.Empty;
            Assert(trDip.Contains("RouteBaseUpkeep=`-29.6/t`") &&
                   trDip.Contains("saves `20.8/t` in link upkeep only — excludes lost stacking Per-Copy Bonuses") &&
                   m04.Contains("RouteBaseUpkeep") &&
                   m04.Contains("base rate per turn") &&
                   m04.Contains("one-time `PurchaseCost` is a separate charge") &&
                   m04.Contains("Supply alone cannot establish delivery") &&
                   m04.Contains("one resource license") && m04.Contains("count=0") && m04.Contains("Recheck access and upkeep"),
                $"#622/#624/#626 RouteBaseUpkeep & upkeep-only clarification failed.\nDiplo:\n{trDip}");

            // (b) #624 & #626: clear_bought_trade echoes BOTH PartnerLinkUpkeep(E{otherIdx}) AND EmpireTotalTradeUpkeep + exact simultaneous-turn/own-copy attribution note
            var trAfter = BuildBaseEra1View();
            trView.Economy.MoneyNet = 213.7f;
            trView.Economy.TradeUpkeep = 191.8f;
            trView.Meta.KnownFameStandings.Add(new() { EmpireIndex = 2 });
            trAfter.Meta.KnownFameStandings.Add(new() { EmpireIndex = 2 });
            trView.Economy.Resources = new() { new() { Name = "Luxury17", TotalAccessCount = 87f } };
            trAfter.Economy.MoneyNet = 203.3f;
            trAfter.Economy.TradeUpkeep = 167.2f;
            trView.Diplomacy.MajorRelations[0].ExternalTrade.Offers.Add(new()
                { ResourceType = "Resource17", ResourceName = "Luxury17", PurchasedCount = 4 });
            trAfter.Economy.Resources = new() { new() { Name = "Luxury17", TotalAccessCount = 83f } };
            trAfter.Diplomacy.MajorRelations = new()
            {
                new()
                {
                    OtherEmpireIndex = 2, OtherEmpireName = "Khmer",
                    ExternalTrade = new() { CurrentUpkeep = 11.8f, Offers =
                        { new() { ResourceType = "Resource17", ResourceName = "Luxury17", PurchasedCount = 0 } } }
                }
            };
            var (canOk, canMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                0,
                new GameActionCommandDto { ActionId = "can624", ActionType = "clear_bought_trade", Parameters = new() { ["otherEmpireIndex"] = "2", ["resourceType"] = "Resource17" } },
                new GameActionResultDto { Succeeded = true },
                trView,
                trAfter);
            Assert(canOk &&
                   canMsg.Contains("PartnerLinkUpkeep(E2)=`-92.9 -> -11.8/t`") &&
                   canMsg.Contains("EmpireTotalTradeUpkeep=`-191.8 -> -167.2/t`") &&
                   canMsg.Contains("own extracted copies & other partners' licenses remain 100% intact") &&
                   canMsg.Contains("simultaneous turns"),
                $"#624/#626 clear_bought_trade PartnerLinkUpkeep + EmpireTotalTradeUpkeep + simultaneous-turn note failed. Got: {canMsg}");

            // #625: large economies remain playable through a long turn.
            var tbSpec = TurnToolCatalog.AllSpecs["trade_buy"];
            Assert(!tbSpec.QuotaReached(24) && !tbSpec.ShortDescription.Contains("24 calls/turn"),
                $"#625 trade_buy cannot stop after 24 licenses. Got: max={tbSpec.MaxCallsPerTurn}, desc={tbSpec.ShortDescription}");

            // (d) #627, #628, #629: Over-cap city shows AssignableIdle=0, OverCap=+6 (never misleading Idle=6), Builder/Scientist orientation never says 'ticking concurrently', cooldown says 'post-deactivation cooldown', and PopCap non-halting growth rule is explicit
            var p67View = BuildBaseEra1View();
            p67View.Meta.Turn = 319;
            p67View.EraAndCulture.CurrentEraIndex = 4;
            p67View.EraAndCulture.AffinityOrientation = "Builder";
            p67View.EraAndCulture.AffinityStatus = new()
            {
                ["IsToggledOn"] = "False",
                ["CooldownTurns"] = "3",
                ["CooldownDuration"] = "10"
            };
            p67View.Settlements[0].Name = "Bibracte";
            p67View.Settlements[0].Population = 31f;
            p67View.Settlements[0].PopulationLimit = 25f;
            p67View.Settlements[0].Workplaces = new()
            {
                new() { WorkplaceType = "Food", AssignedPopulation = 8, MaxSlots = 8, GainPerPopulation = 10 },
                new() { WorkplaceType = "Industry", AssignedPopulation = 7, MaxSlots = 7, GainPerPopulation = 10 },
                new() { WorkplaceType = "Money", AssignedPopulation = 5, MaxSlots = 5, GainPerPopulation = 10 },
                new() { WorkplaceType = "Science", AssignedPopulation = 5, MaxSlots = 5, GainPerPopulation = 10 }
            };
            var (p67Prompt, _) = TurnPromptAssembler.Assemble(p67View, manuals);
            string m02 = manuals.ReadChapter("02")?.MarkdownContent ?? string.Empty;
            Assert(p67Prompt.Contains("Assigned=`25/31`, AssignableIdle=`0`, OverCap=`+6`") &&
                   !p67Prompt.Contains("Assigned=`25/31`, Idle=`6`") &&
                   !p67Prompt.Contains("ticking concurrently from activation") &&
                   p67Prompt.Contains("starts its full `10`-turn cooldown AFTER deactivation/auto-expiry") &&
                   p67Prompt.Contains("CooldownRemaining=`3 turn(s) until ready of 10t post-deactivation cooldown` (Ready Turn `322`)") &&
                   p67Prompt.Contains("normal Food growth does **NOT** halt at `PopCap`") &&
                   m02.Contains("Normal Food growth does NOT halt at `PopCap`"),
                $"#627/#628/#629 OverCap AssignableIdle split, Builder cooldown wording, or PopCap growth rule failed.\nPrompt:\n{p67Prompt}");

            // (e) #630: city_admin(op="policy") -> set_assignment_policy diff echoes reassigned workers, full Workplaces & FIMS yield deltas
            var polBefore = BuildBaseEra1View();
            polBefore.Settlements[0].SettlementGuid = 4990;
            polBefore.Settlements[0].Name = "Tik'al";
            polBefore.Settlements[0].Population = 20f;
            polBefore.Settlements[0].PopulationLimit = 24f;
            polBefore.Settlements[0].GrowthNet = -4.0f;
            polBefore.Settlements[0].Yields = new() { Food = 100f, Industry = 365.7f, Money = 80f, Science = 120f };
            polBefore.Settlements[0].Workplaces = new()
            {
                new() { WorkplaceType = "Food", AssignedPopulation = 4, MaxSlots = 8, GainPerPopulation = 10 },
                new() { WorkplaceType = "Industry", AssignedPopulation = 8, MaxSlots = 8, GainPerPopulation = 16 },
                new() { WorkplaceType = "Money", AssignedPopulation = 4, MaxSlots = 4, GainPerPopulation = 10 },
                new() { WorkplaceType = "Science", AssignedPopulation = 4, MaxSlots = 4, GainPerPopulation = 10 }
            };
            var polAfter = BuildBaseEra1View();
            polAfter.Settlements[0].SettlementGuid = 4990;
            polAfter.Settlements[0].Name = "Tik'al";
            polAfter.Settlements[0].Population = 20f;
            polAfter.Settlements[0].PopulationLimit = 24f;
            polAfter.Settlements[0].GrowthNet = +16.0f;
            polAfter.Settlements[0].Yields = new() { Food = 120f, Industry = 333.5f, Money = 80f, Science = 120f };
            polAfter.Settlements[0].Workplaces = new()
            {
                new() { WorkplaceType = "Food", AssignedPopulation = 6, MaxSlots = 8, GainPerPopulation = 10 },
                new() { WorkplaceType = "Industry", AssignedPopulation = 6, MaxSlots = 8, GainPerPopulation = 16 },
                new() { WorkplaceType = "Money", AssignedPopulation = 4, MaxSlots = 4, GainPerPopulation = 10 },
                new() { WorkplaceType = "Science", AssignedPopulation = 4, MaxSlots = 4, GainPerPopulation = 10 }
            };
            var (polOk, polMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                2,
                new GameActionCommandDto { ActionId = "pol630", ActionType = "set_assignment_policy", Parameters = new() { ["settlementGuid"] = "4990", ["priorityOrder"] = "Food,Industry,Science,Money" } },
                new GameActionResultDto { Succeeded = true },
                polBefore,
                polAfter);
            Assert(polOk &&
                   polMsg.Contains("Expert priority `Food,Industry,Science,Money`") &&
                   polMsg.Contains("Reassigned=[Food: `4->6`, Industry: `8->6`]") &&
                   polMsg.Contains("Workplaces=[Food `6/8`, Industry `6/8`, Money `4/4` [FULL], Science `4/4` [FULL]]") &&
                   polMsg.Contains("Industry=`+365.7->+333.5/t`") &&
                   polMsg.Contains("EngineNetFoodGrowth=`-4.0->+16.0/t`"),
                $"#630 set_assignment_policy diff must report reassigned workers, full Workplaces, and yield deltas. Got: {polMsg}");
        });

        Run("104. Patrol #68 (#631-#635): [L1.5] 1-Queued-Per-Hex Rule, Cities Panel AssignmentPolicy Display, NarrativeEvent Filtered City-Scope Prerequisites + Base-Yield Label, & Exact PopBuyout Legend/Manual", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));

            // (a) #631: [L1.5] core rules charter explicitly states max 1 queued construction per hex
            string m00 = manuals.ReadChapter("00")?.MarkdownContent ?? string.Empty;
            Assert(m00.Contains("1 Queued Construction Per Hex") &&
                   m00.Contains("at most **1 queued construction per hex** at any time"),
                "#631 [L1.5] must state the 1-queued-construction-per-hex rule.");

            // (b) #632: view_panel(cities) surfaces AssignmentPolicy / WorkplacePriorityOrder whenever populated on SettlementDto
            var polView = BuildBaseEra1View();
            polView.Settlements[0].WorkplacePriorityOrder = new() { "Food", "Industry", "Science", "Money" };
            polView.Settlements[0].Workplaces = new()
            {
                new() { WorkplaceType = "Food", AssignedPopulation = 2, MaxSlots = 4, GainPerPopulation = 6 }
            };
            // The old one-row fixture has a stored permutation, without proof the city uses it.
            string legacyPanel=EnginePanelInspector.InspectPanel(polView,"cities",null);
            Assert(legacyPanel.Contains("Food > Industry > Science > Money") && !legacyPanel.Contains("AssignmentPolicy=`Expert"),
                "#632 must keep a stored order visible without assuming the active mode.");
            var specialists=polView.Settlements[0].Workplaces;
            specialists[0].AssignmentPriority=3;
            specialists.Add(new(){WorkplaceType="Industry",AssignedPopulation=2,MaxSlots=4,AssignmentPriority=2});
            specialists.Add(new(){WorkplaceType="Science",AssignedPopulation=1,MaxSlots=3,AssignmentPriority=1});
            specialists.Add(new(){WorkplaceType="Money",AssignedPopulation=0,MaxSlots=2,AssignmentPriority=0});
            string cPanel = EnginePanelInspector.InspectPanel(polView, "cities", null);
            Assert(cPanel.Contains("AssignmentPolicy=`Expert (Food > Industry > Science > Money)`"),
                $"#632 view_panel(cities) must display WorkplacePriorityOrder when populated. Got:\n{cPanel}");

            // (c) #633: AssetBundle NarrativeEventVariable_Empire_Cities filter extraction distinguishes filtered AllMyCities (Regular31 -> unbesieged + State Religion) from unfiltered AllMyCities (Regular276 -> All Cities) and tags flat City status yields as base
            string? sc31 = OfficialEnglishLocalization.ResolveNarrativeStatusScope("NarrativeEvent_Regular31", "Status_City_Learning10");
            string? sc276 = OfficialEnglishLocalization.ResolveNarrativeStatusScope("NarrativeEvent_Regular276", "Status_City_Demonstration12");
            string expanded31 = MandatoryDecisionService.ExpandNarrativeEffectToken("Status:Status_City_Learning10 for 10t", "NarrativeEvent_Regular31");
            Assert(sc31 == "All Matching Cities (unbesieged, following State Religion)" &&
                   sc276 == "All Cities" &&
                   expanded31.Contains("[base per affected City — scaled by City % modifiers]") &&
                   expanded31.Contains("[Scope: All Matching Cities (unbesieged, following State Religion)]"),
                $"#633 Regular31 filtered scope or base-yield tag failed. sc31='{sc31}', sc276='{sc276}', expanded='{expanded31}'");

            // (d) #635: [L2.4] Settlement HUD Legend & Ch.02 explicitly define PopBuyout permanent citizen consumption, over-cap-first shedding, conversion rate scaling & overflow reserve refund
            var (p68Prompt, _) = TurnPromptAssembler.Assemble(polView, manuals);
            string m02 = manuals.ReadChapter("02")?.MarkdownContent ?? string.Empty;
            Assert(p68Prompt.Contains("`PopBuyout` = live remaining citizens permanently consumed") &&
                   p68Prompt.Contains("over-cap citizens shed first before employed specialists") &&
                   p68Prompt.Contains("overflow Ind refunded to City Reserve") &&
                   m02.Contains("Permanently consumes `PopBuyout` **citizens**") &&
                   m02.Contains("**over-cap citizens are shed first**") &&
                   m02.Contains("refunded into that City's Industry Reserve"),
                $"#635 PopBuyout definition missing from [L2.4] legend or Ch.02.\nCh02 excerpt:\n{m02}");
        });
    }
}
