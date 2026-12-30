using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPatrolTests_76_81(Action<string, Action> Run)
    {
        Run("76. Patrol #41 (#454-#459): Human-Readable Breakdown Titles, Brussels Town Hall Exotic Fame Tooltips, Research Move Prereq Diagnostics, Land Raiser 1:1 Rule & Embark MP-Drain Echo", () =>
        {
            // (a) #454: Breakdown modifier labels resolve Infrastructure/Wonder/Resource IDs to human-readable English titles while preserving raw keys
            string pfLabel = EnginePanelInspector.FormatBreakdownModifierLabel("Effect_Infrastructure_PublicOrder_Family02_01");
            string aqLabel = EnginePanelInspector.FormatBreakdownModifierLabel("Effect_Infrastructure_PublicOrder_Family02_02");
            Assert(pfLabel.Contains("Public Fountain") && pfLabel.Contains("Effect_Infrastructure_PublicOrder_Family02_01") &&
                   aqLabel.Contains("Aqueduct") && aqLabel.Contains("Effect_Infrastructure_PublicOrder_Family02_02"),
                $"FormatBreakdownModifierLabel must resolve Infrastructure IDs to human-readable English titles. Got: '{pfLabel}' / '{aqLabel}'");

            // (b) #455: Brussels Town Hall resolves official Exotic01 + Exotic02 (+50 Fame per prior & new Wonder) and never emits garbled '0 FameOnBuild'
            string? bthDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Extension_ArtificialWonder_Era4_BruxellesTownHall", 280);
            Assert(!string.IsNullOrWhiteSpace(bthDesc) &&
                   bthDesc!.Contains("50 Fame for each previously claimed Cultural Wonder") &&
                   bthDesc.Contains("50 bonus Fame for each new Cultural Wonder") &&
                   !bthDesc.Contains("0 FameOnBuild") &&
                   !bthDesc.Contains("+1 FameOnBuild"),
                $"Brussels Town Hall must resolve official Exotic01+Exotic02 Fame tooltips and suppress dummy 0 FameOnBuild placeholders. Got:\n{bthDesc}");

            var wonderView = BuildBaseEra1View();
            wonderView.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto>
            {
                new()
                {
                    DefinitionName = "Extension_ArtificialWonder_Era4_BruxellesTownHall",
                    LocalizedName = "Brussels Town Hall",
                    EraIndex = 4,
                    Status = "Unclaimed",
                    ClaimedByEmpireIndex = -1,
                    FameReward = 50f,
                    CanClaimNow = false,
                    ClaimFailureFlags = "NotEnoughWonderCulturalStock"
                }
            };
            string wPanel = EnginePanelInspector.InspectPanel(wonderView, "wonders", null);
            Assert(wPanel.Contains("Brussels Town Hall") &&
                   wPanel.Contains("+50` Fame") &&
                   wPanel.Contains("50 Fame for each previously claimed Cultural Wonder") &&
                   wPanel.Contains("50 bonus Fame for each new Cultural Wonder") &&
                   wPanel.Contains("awards its listed base Fame"),
                $"view_panel(wonders) must surface Brussels Town Hall base +50 Fame and full Exotic01+Exotic02 Fame rules. Got:\n{wPanel}");

            // (c) #456: ResearchQueueHandler.FormatTechPrerequisiteDiagnostics & FormatLiveResearchQueueTimeline name concrete uncompleted prereqs
            var rView = BuildBaseEra1View();
            rView.Economy.ResearchNet = 385.7f;
            rView.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new() { DefinitionName = "Technology_Era4_01", LocalizedName = "Three-Masted Ship", State = "Available", Cost = 5485f, InvestedScience = 5167f },
                new() { DefinitionName = "Technology_Era3_08", LocalizedName = "Alchemy", State = "Available", Cost = 4029f, InvestedScience = 0f },
                new() { DefinitionName = "Technology_Era4_05", LocalizedName = "Movable Typeface", State = "LockedByTechnology", Cost = 7257f, Prerequisites = new List<string> { "Technology_Era3_08", "Technology_Era4_01" } }
            };
            rView.Technology.Queue = new List<QueuedTechnologyDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Technology_Era4_01", LocalizedName = "Three-Masted Ship", Cost = 5485f, InvestedScience = 5167f, TurnsRemainingEstimate = 1f },
                new() { QueueIndex = 1, DefinitionName = "Technology_Era4_05", LocalizedName = "Movable Typeface", Cost = 7257f, InvestedScience = 0f, TurnsRemainingEstimate = 19f },
                new() { QueueIndex = 2, DefinitionName = "Technology_Era3_08", LocalizedName = "Alchemy", Cost = 4029f, InvestedScience = 0f, TurnsRemainingEstimate = 11f }
            };
            string prereqDiag = EditableQueueToolHandler.FormatTechPrerequisiteDiagnostics(rView, "Technology_Era4_05");
            string rTimeline = EditableQueueToolHandler.FormatLiveResearchQueueTimeline(rView);
            Assert(prereqDiag.Contains("Three-Masted Ship") && prereqDiag.Contains("5167/5485") &&
                   prereqDiag.Contains("Alchemy") && prereqDiag.Contains("Queued at `[2]`") &&
                   rTimeline.Contains("Alchemy `[2]`") && rTimeline.Contains("Three-Masted Ship `[0]`"),
                $"Research move diagnostics and queue timeline must name all concrete uncompleted prerequisites with state/progress.\nDiag: {prereqDiag}\nTimeline:\n{rTimeline}");

            // (d) #458: Builder Land Raiser & Scientist Collective Minds state explicit 100% [1:1] conversion & City yield-zeroing rules in [L2.3] & Ch.01
            var bView = BuildBaseEra1View();
            bView.EraAndCulture.AffinityOrientation = "Builder";
            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (bPrompt, _) = TurnPromptAssembler.Assemble(bView, repo, matchMaxTurns: 600);
            var ch01 = repo.ReadChapter("01");
            Assert(bPrompt.Contains("100% [1:1]") && bPrompt.Contains("zeroing that City's Science & Money to `0/t`") &&
                   ch01 != null && ch01.MarkdownContent.Contains("builder_industry_mode") &&
                   ch01.MarkdownContent.Contains("scientist_science_mode") && !ch01.MarkdownContent.Contains("100% (`1:1`)"),
                "Preserve the archived conversion text without promising a fixed ratio in the live manual.");
            bView.Meta.BridgeVersion="0.6.17";
            bView.EraAndCulture.AffinityTargets=new(){ViewerEmpireIndex=bView.Meta.EmpireIndex,Turn=bView.Meta.Turn,
                SandboxFrame=bView.Meta.SandboxFrame,Ability=AffinityChoices.Builder,
                Targets=[new(){TargetId=bView.Settlements[0].SettlementGuid,FailureFlags="None",CooldownTurns=0}]};
            var (liveBuilder, _) = TurnPromptAssembler.Assemble(bView, repo, matchMaxTurns: 600);
            Assert(liveBuilder.Contains("builder_industry_mode") && liveBuilder.Contains("cityId=") &&
                !liveBuilder.Contains("100% [1:1]") && !liveBuilder.Contains("max 1 City at a time"),
                "A current builder quote must not inherit a historical conversion ratio or city limit.");

            // (e) #459: move_army StateDiffVerifier echoes explicit non-Harbor Embarked/Disembarked MP-drain tag when IsOnWater flips and MP hits 0
            var beforeEmbark = BuildBaseEra1View();
            beforeEmbark.Military.OwnArmies[0].ArmyGuid = 3994;
            beforeEmbark.Military.OwnArmies[0].Column = 2;
            beforeEmbark.Military.OwnArmies[0].Row = 40;
            beforeEmbark.Military.OwnArmies[0].TileIndex = 40 * 76 + 2;
            beforeEmbark.Military.OwnArmies[0].IsOnWater = false;
            beforeEmbark.Military.OwnArmies[0].MovementSpeed = 5f;
            beforeEmbark.Military.OwnArmies[0].Units[0].MovementRatio = 1f;

            var afterEmbark = BuildBaseEra1View();
            afterEmbark.Military.OwnArmies[0].ArmyGuid = 3994;
            afterEmbark.Military.OwnArmies[0].Column = 1;
            afterEmbark.Military.OwnArmies[0].Row = 39;
            afterEmbark.Military.OwnArmies[0].TileIndex = 39 * 76 + 1;
            afterEmbark.Military.OwnArmies[0].IsOnWater = true;
            afterEmbark.Military.OwnArmies[0].MovementSpeed = 5f;
            afterEmbark.Military.OwnArmies[0].Units[0].MovementRatio = 0f;
            afterEmbark.Military.OwnArmies[0].GoToDestinationTileIndex = 23 * 76 + 5;

            var verifyMethod = typeof(SimulationOrderToolHandler).GetMethod("VerifySimulationStateDiff", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var embTuple = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                0,
                new GameActionCommandDto { ActionId = "mv1", ActionType = "move_army", Parameters = new Dictionary<string, string> { ["armyGuid"] = "3994", ["tileIndex"] = (23 * 76 + 5).ToString() } },
                new GameActionResultDto { Succeeded = true },
                beforeEmbark,
                afterEmbark
            })!;
            Assert(embTuple.VerifiedOk &&
                   embTuple.Feedback.Contains("Embarked Land->Water (non-Harbor embark consumes remaining turn MP)") &&
                   bPrompt.Contains("embarking/disembarking between Land and Water without a Harbor"),
                $"move_army diff must explicitly echo non-Harbor embarkation MP drain when IsOnWater flips with 0 MP left. Got:\n{embTuple.Feedback}");
        });

        Run("77. Patrol #42 (#460-#470): Garrison LiveVisible Filter, trade_buy TOTAL Count Guard, BeingSettled ETA, Expansionist High-Water Peak, Deed Index Fix & Economy BuyableFromForeign Parity", () =>
        {
            // (a) #460 & #468: Garrison excludes ExploredFogged hexes in map_city (while Extractors retain them) and warns explicitly
            var fogView = BuildBaseEra1View();
            fogView.Settlements[0].SettlementGuid = 3754;
            fogView.Settlements[0].Name = "Koumbi Saleh";
            fogView.Settlements[0].MainTerritoryIndex = 4;
            fogView.Settlements[0].AttachedTerritoryIndices = new List<int> { 4 };
            int fogTile = 12 * 76 + 0;
            int visTile = 13 * 76 + 1;
            fogView.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 4, OwnerEmpireIndex = 0, SettlementStatus = "City" });
            fogView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = fogTile, Column = 0, Row = 12, TerritoryIndex = 4, TerrainType = "TerrainType_WoodLand", VisibilityState = "ExploredFogged", NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = visTile, Column = 1, Row = 13, TerritoryIndex = 4, TerrainType = "TerrainType_DryGrass", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" }
            };
            fogView.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", Category = "District", ProductionCost = 118f, IsAvailable = true,
                    IsPositionable=true, VisibilityConstraint="True", VisibilityStatus="Visible",
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                    {
                        new() { TileIndex = fogTile, Column = 0, Row = 12, TerritoryIndex = 4 },
                        new() { TileIndex = visTile, Column = 1, Row = 13, TerritoryIndex = 4 }
                    }
                },
                new()
                {
                    DefinitionName = "Extension_Base_Luxury", LocalizedName = "Artisans Quarter", Category = "District", ProductionCost = 100f, IsAvailable = true,
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                    {
                        new() { TileIndex = fogTile, Column = 0, Row = 12, TerritoryIndex = 4 }
                    }
                }
            };
            string garOut = LiveMapDatabase.ExecuteMapCity(fogView, "3754", "Extension_Base_Military", compact: true);
            string luxOut = LiveMapDatabase.ExecuteMapCity(fogView, "3754", "Extension_Base_Luxury", compact: true);
            Assert(garOut.Contains("TotalValidHexes=`1`") && garOut.Contains("ExcludedFogged=`1`") &&
                   garOut.Contains("`(1,13)`") && !garOut.Contains("`(0,12)`") &&
                   garOut.Contains("TileVisibilityPrerequisite=Visible") &&
                   luxOut.Contains("TotalValidHexes=`1`") && luxOut.Contains("`(0,12)`"),
                $"Garrison must filter ExploredFogged hexes while Resource Extractors still allow them.\nGarrison:\n{garOut}\nLuxury:\n{luxOut}");

            // (b) #462: trade_buy count=1 when PurchasedCount=1 & AvailableCount=2 triggers TradeCountEqualsCurrent; an explicit total of 2 buys one additional copy.
            var trView = BuildBaseEra1View();
            trView.Economy.MoneyStock = 831f;
            trView.Meta.EmpireIndex=1;
            trView.Meta.KnownFameStandings.Add(new(){EmpireIndex=0});
            trView.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new() { Name = "Luxury18", LocalizedName = "Marble", IsStrategic = false, HasAppeared = true, TotalAccessCount = 1, BuyableAccesses = 0 }
            };
            trView.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 0,
                    OtherEmpireName = "Ming",
                    DiplomaticState = "Alliance",
                    ActiveAgreements = "FreeTrade",
                    ExternalTrade = new TradePartnerStateDto
                    {
                        Offers = new List<TradedResourceOfferDto>
                        {
                            new()
                            {
                                ResourceType = "Resource18", ResourceName = "Luxury18", LocalizedName = "Marble", IsStrategic = false,
                                AvailableCount = 2, PurchasedCount = 1, AffordableCount = 1, MoneyCost = 28f, IncreaseTradeFailures = "None"
                            }
                        }
                    }
                }
            };
            var trSameCmd = new GameActionCommandDto
            {
                ActionId = "tr1", ActionType = "trade_resource",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "0", ["resourceType"] = "Resource18", ["count"] = "1" }
            };
            string? trErr = SimulationOrderToolHandler.ValidateAgainstLiveState(trSameCmd, trView);
            Assert(!string.IsNullOrEmpty(trErr) && trErr!.Contains("TradeCountEqualsCurrent") && trErr.Contains("count=2"),
                $"trade_resource with count==PurchasedCount must return TradeCountEqualsCurrent with TOTAL hint. Got: {trErr}");

            // (c) #470: distinguish remaining offer capacity from purchased licenses and budget.
            string econOut = EnginePanelInspector.InspectPanel(trView, "economy", null);
            Assert(econOut.Contains("Marble") && econOut.Contains("BoughtFromForeign=`1`") && econOut.Contains("OpenOfferCapacity=`1`"),
                $"view_panel(economy) must reconcile BoughtFromForeign and OpenOfferCapacity with live partner trade offers. Got:\n{econOut}");

            // (d) #465, #466, #469: BeingSettled SettlingTurnsRemaining, Expansionist High-Water Peak vs LiveCityTerrs, and CompetitiveDeedWonByYou exact visible target.
            var pView = BuildBaseEra1View();
            pView.Meta.EmpireIndex = 2;
            pView.Settlements = new List<SettlementCompleteState>
            {
                new() { SettlementGuid = 805, Name = "Babylon", Status = "City", MainTerritoryIndex = 43, AttachedTerritoryIndices = new List<int> { 43, 45 } },
                new() { SettlementGuid = 3754, Name = "Koumbi Saleh", Status = "City", MainTerritoryIndex = 4, AttachedTerritoryIndices = new List<int> { 4 } },
                new()
                {
                    SettlementGuid = 4141, Name = "Sadachbia", Status = "BeingSettled", MainTerritoryIndex = 28,
                    AttachedTerritoryIndices = new List<int> { 28 },
                    EvolveCityAction = new SettlementActionDto { ActionName = "EvolveToCity", IsAvailable = false, Cost = 1060f, CurrencyType = "Influence", FailureFlags = "SettlementStatusPrerequisite" },
                    ConstructionQueue = new List<QueuedConstructionDto>
                    {
                        new() { QueueIndex = 0, DefinitionName = "Instantiate_Extension_Camp_CampCenter", LocalizedName = "Outpost Creation", ProductionCost = 35f, InvestedProduction = 31.7f, TurnsRemainingEstimate = 1f }
                    }
                }
            };
            pView.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new() { DefinitionName = "Fame_EraStar_Expansionist", LocalizedName = "Expansionist Stars", Orientation = "Expansionist", UnlockedLevel = 0, MaxLevel = 3, CurrentScore = 4f, NextThreshold = 6f, FameReward = 100f }
            };
            pView.WondersAndProjects.CompetitiveDeeds = new List<CompetitiveDeedDto>
            {
                new() { DefinitionName = "Fame_CompetitiveDeed_ContinentMapped", LocalizedName = "Ptolemy", InstanceIndex = 1, IsCompleted = true, WinnerEmpireIndex = 1, FameReward = 150f },
                new() { DefinitionName = "Fame_CompetitiveDeed_ContinentMapped", LocalizedName = "Ptolemy", ViewerEmpireIndex=2, DeedType="PerContinent", MapTargetName="Orbis", IsSpecified=true, GroupedUntilWon=true, IsActive=false, CanBeWonByViewer=false, WonByViewer=true, WinningEmpireIndices=[2], ViewerWinningTurn=245, FameReward=150f },
                new() { DefinitionName = "Fame_CompetitiveDeed_ContinentMapped", LocalizedName = "Ptolemy", InstanceIndex = 3, IsCompleted = true, WinnerEmpireIndex = 3, FameReward = 150f }
            };
            pView.Meta.Turn = 245; // Match the notification's observation turn.
            pView.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new()
                {
                    NotificationId = 560, Turn = 245, Category = "CompetitiveDeedWonByYou",
                    Summary = "CompetitiveDeedWonByYou",
                    Fields = new Dictionary<string, string> { ["CompetitiveDeedDefinitionName"]="Fame_CompetitiveDeed_ContinentMapped",
                        ["CompetitiveDeedMapTarget"]="Orbis",["CompetitiveDeedWinningTurn"]="245" }
                }
            };
            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (pPrompt, _) = TurnPromptAssembler.Assemble(pView, repo, matchMaxTurns: 600);
            string cultOut = EnginePanelInspector.InspectPanel(pView, "cultures", null);
            string mapOut4141 = LiveMapDatabase.ExecuteMapCity(pView, "4141", null);
            Assert(pPrompt.Contains("SettlingTurnsRemaining=`1`") &&
                   mapOut4141.Contains("`31.7/35` Ind (**`1` turn(s) remaining**") &&
                   pPrompt.Contains("LiveCityTerrs=`3` (#4,#43,#45); PeakHighWater=`4`") &&
                   cultOut.Contains("LiveCityTerritories=`3` [#4,#43,#45] (PeakHighWater=`4`") &&
                   pPrompt.Contains("YOU (E2) won Ptolemy") &&
                   pPrompt.Contains("Target Orbis") && pPrompt.Contains("on T245") && !pPrompt.Contains("[Target #") &&
                   !pPrompt.Contains("Winner=E3"),
                $"Patrol #42 assertions failed for BeingSettled ETA / Expansionist Peak / CompetitiveDeedWonByYou.\nCultures:\n{cultOut}\nMapCity:\n{mapOut4141}");
        });

        Run("78. Patrol #43 (#471-#478): Wonder River/Coast Terrain Check, Outpost Camp v0.5.8 Buyout vs v0.5.7 Guard, FoW-Safe Smorgasbord Progress, Builder Overbuild Rule, City Terrain Features & IndustryMode Diverted Yield Readout", () =>
        {
            // (a) #471: Big Ben (Requires River hex) vs Statue of Liberty (Requires Coastal Water / Lake hex)
            var wView = BuildBaseEra1View();
            wView.Meta.WorldWidth = 10;
            wView.Meta.WorldHeight = 10;
            wView.Meta.BridgeVersion = "0.5.7";
            wView.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 846, Name = "Kerma", Status = "City", IsCapital = true,
                    MainTerritoryIndex = 42, AttachedTerritoryIndices = new List<int> { 42 },
                    TileIndex = 22, Column = 2, Row = 2, IsAbleToProduce = true,
                    Yields = new FimsDto { Industry = 120f },
                    Districts = new List<DistrictCompleteState>
                    {
                        new() { TileIndex = 22, Column = 2, Row = 2, DistrictType = "Extension", DefinitionName = "Extension_MainPlaza" },
                        new() { TileIndex = 23, Column = 3, Row = 2, DistrictType = "Extension", DefinitionName = "Extension_Base_Food" }
                    }
                }
            };
            wView.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 42, Name = "KermaTerr", OwnerEmpireIndex = 0, TotalTileCount = 4 }
            };
            wView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 22, Column = 2, Row = 2, TerritoryIndex = 42, TerrainType = "TerrainType_Prairie", NodeFlags = "Stoppable", IsWater = false, HasRiver = false, VisibilityState = "LiveVisible" },
                new() { TileIndex = 23, Column = 3, Row = 2, TerritoryIndex = 42, TerrainType = "TerrainType_Forest", NodeFlags = "Stoppable", IsWater = false, HasRiver = false, VisibilityState = "LiveVisible" },
                new() { TileIndex = 24, Column = 4, Row = 2, TerritoryIndex = 42, TerrainType = "TerrainType_Prairie", NodeFlags = "Stoppable", IsWater = false, HasRiver = false, VisibilityState = "LiveVisible" },
                new()
                {
                    TileIndex = 25, Column = 5, Row = 2, TerritoryIndex = 42, TerrainType = "TerrainType_CoastalWater",
                    MovementType = "ShallowWater", IsWater = true, HasRiver = false, VisibilityState = "LiveVisible",
                    Neighbors = new List<HexNeighborEdgeDto> { new() { TileIndex = 24, Direction = "W" } }
                }
            };
            wView.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto>
            {
                new() { DefinitionName = "Extension_ArtificialWonder_Era5_BigBen", LocalizedName = "Big Ben", ClaimedByEmpireIndex = -1, CanClaimNow = true, PlacementRequirements = "Walkable land hex in City territory; Requires River hex" },
                new() { DefinitionName = "Extension_ArtificialWonder_Era5_StatueOfLiberty", LocalizedName = "Statue of Liberty", ClaimedByEmpireIndex = -1, CanClaimNow = true, PlacementRequirements = "Requires Coastal Water / Lake hex" }
            };
            string bigBenPreview = LiveMapDatabase.ExecuteMapCity(wView, "846", "Extension_ArtificialWonder_Era5_BigBen", compact: true);
            string libertyPreview = LiveMapDatabase.ExecuteMapCity(wView, "846", "Extension_ArtificialWonder_Era5_StatueOfLiberty", compact: true);
            Assert(bigBenPreview.Contains("HasMatchingOwnHex=False") &&
                   bigBenPreview.Contains("Walkable River land hex") &&
                   libertyPreview.Contains("HasMatchingOwnHex=True") &&
                   libertyPreview.Contains("Coastal Water / Lake hex adjacent to land") &&
                   libertyPreview.Contains("(5,2)"),
                $"#471 Wonder terrain check must distinguish River (Big Ben=False) vs CoastalWater (Statue of Liberty=True@(5,2)).\nBigBen:\n{bigBenPreview}\nLiberty:\n{libertyPreview}");

            // (b) #472: Non-Merchant develop_deposit blocked on Bridge v0.5.7, enabled via OrderBuyoutAvailableConstruction on v0.5.8+
            var oView = BuildBaseEra1View();
            oView.Meta.WorldWidth = 10;
            oView.Meta.WorldHeight = 10;
            oView.Meta.BridgeVersion = "0.5.7";
            oView.EraAndCulture.AffinityOrientation = "Aesthete";
            oView.Economy.InfluenceStock = 500f;
            oView.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new() { Name = "Resource_Strategic05", LocalizedName = "Saltpetre", IsStrategic = true, HasAppeared = true, IsExtractionUnlocked = true }
            };
            oView.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new()
                {
                    TerritoryIndex = 20, OwnerEmpireIndex = 0, Name = "MadirodTerr",
                    ExploredResourceDeposits = new List<ResourceDepositDto>
                    {
                        new() { DepositIndex = 11, ResourceName = "Resource_Strategic05", TileIndex = 34, Column = 4, Row = 3, TerritoryIndex = 20, HasExtractor = false, IsStrategic = true }
                    }
                }
            };
            oView.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 4122, Name = "Madirod", Status = "Camp", MainTerritoryIndex = 20,
                    AttachedTerritoryIndices = new List<int> { 20 },
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new() { DefinitionName = "Extension_Base_Strategic05", LocalizedName = "Saltpetre Mine", IsAvailable = true, BuyoutWithInfluenceCost = 330f }
                    }
                }
            };
            var (av57, r57) = ActionAvailabilityEvaluator.EvaluateToolAvailability("develop_deposit", oView);
            var (err57, cmd57) = SimulationOrderToolHandler.TranslateToBridgeCommand("c57", "develop_deposit", new Dictionary<string, string> { ["x"] = "4", ["y"] = "3" }, oView);
            Assert(!av57 && cmd57==null && err57!=null,"Archive without a quote authorized a purchase.");
            oView.Meta.BridgeVersion="0.6.17";
            var camp=oView.Settlements.Single(s=>s.SettlementGuid==4122);
            var option=Batch2MakeDepositOption(true,false,4,3,extractor:"Extension_Base_Strategic05");
            option.TileIndex=3*oView.Meta.WorldWidth+4;
            option.CanBuyWithInfluence=true;
            camp.DepositDevelopmentOptions=[option];
            var purchase=SimulationOrderToolHandler.TranslateToBridgeCommand("c17","develop_deposit",new()
                {{"op","buyout"},{"cityId","4122"},{"item","Extension_Base_Strategic05"},{"currency","Influence"},{"x","4"},{"y","3"}},oView);
            Assert(purchase.Cmd?.ActionType=="buyout_available_construction" && purchase.Cmd.Parameters["currency"]=="Influence" &&
                OutpostPurchase.Match(oView,purchase.Cmd.Parameters,out var city)==option && city==4122,
                $"Explicit purchase did not match the current tile. {purchase.Error}");

            // (c) #473: FoW-safe Smorgasbord & Economy revealed-resource progress (MUST NEVER leak HasAppeared=false Strategics!)
            var sView = BuildBaseEra1View();
            sView.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new() { Name = "Resource_Strategic01", LocalizedName = "Horses", IsStrategic = true, HasAppeared = true, TotalAccessCount = 2f },
                new() { Name = "Resource_Luxury01", LocalizedName = "Salt", IsStrategic = false, HasAppeared = true, TotalAccessCount = 1f },
                new() { Name = "Resource_Luxury02", LocalizedName = "Tea", IsStrategic = false, HasAppeared = true, TotalAccessCount = 0f },
                new() { Name = "Resource_Strategic08", LocalizedName = "Uranium", IsStrategic = true, HasAppeared = false, TotalAccessCount = 0f }
            };
            sView.WondersAndProjects.CompetitiveDeeds = new List<CompetitiveDeedDto>
            {
                new() { DefinitionName = "Fame_CompetitiveDeed_AllResourcesAccessed", LocalizedName = "Smorgasbord", IsCompleted = false, FameReward = 150f }
            };
            string ecoPanel = EnginePanelInspector.InspectPanel(sView, "economy", null);
            string wonPanel = EnginePanelInspector.InspectPanel(sView, "wonders", null);
            Assert(ecoPanel.Contains("Accessed=`2/3` revealed types") &&
                   ecoPanel.Contains("Tea") &&
                   !ecoPanel.Contains("Uranium") &&
                   wonPanel.Contains("Smorgasbord") &&
                   !wonPanel.Contains("Accessed=`2/3` revealed types") &&
                   !wonPanel.Contains("Uranium"),
                $"#473 Only the economy panel reports revealed resource counts. Do not infer native achievement progress or reveal Uranium.\nEco:\n{ecoPanel}\nWon:\n{wonPanel}");

            // (d) #476 & #474: Babylon River terrain summary on map_city & view_panel(cities) + Builder overbuild rule
            var rView = BuildBaseEra1View();
            rView.Meta.WorldWidth = 10;
            rView.Meta.WorldHeight = 10;
            rView.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 805, Name = "Babylon", Status = "City", MainTerritoryIndex = 43,
                    AttachedTerritoryIndices = new List<int> { 43 }, TileIndex = 11, Column = 1, Row = 1, IsAbleToProduce = true,
                    Yields = new FimsDto { Industry = 100f },
                    Districts = new List<DistrictCompleteState>
                    {
                        new() { TileIndex = 11, Column = 1, Row = 1, DistrictType = "Extension", DefinitionName = "Extension_MainPlaza" },
                        new() { TileIndex = 12, Column = 2, Row = 1, DistrictType = "Exploitation", DefinitionName = "Exploitation" }
                    },
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new()
                        {
                            DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", IsAvailable = true, ProductionCost = 200f,
                            ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                            {
                                new() { TileIndex = 11, Column = 1, Row = 1, TerritoryIndex = 43 }
                            }
                        }
                    }
                }
            };
            rView.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 43, Name = "BabylonTerr", OwnerEmpireIndex = 0, TotalTileCount = 3 }
            };
            rView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 11, Column = 1, Row = 1, TerritoryIndex = 43, TerrainType = "TerrainType_Prairie", HasRiver = true, VisibilityState = "LiveVisible" },
                new() { TileIndex = 12, Column = 2, Row = 1, TerritoryIndex = 43, TerrainType = "TerrainType_Forest", HasRiver = true, VisibilityState = "LiveVisible" },
                new() { TileIndex = 13, Column = 3, Row = 1, TerritoryIndex = 43, TerrainType = "TerrainType_Prairie", HasRiver = true, VisibilityState = "LiveVisible" }
            };
            string mapBab = LiveMapDatabase.ExecuteMapCity(rView, "805", "Extension_Base_Military");
            string citiesBab = EnginePanelInspector.InspectPanel(rView, "cities", "805");
            string cultBab = EnginePanelInspector.InspectPanel(rView, "cultures", null);
            Assert(mapBab.Contains("River=`3` (Built/Exploited=`2`)") &&
                   citiesBab.Contains("River=`3` (Built/Exploited=`2`)") &&
                   mapBab.Contains("ReplacesBuilt:Extension_MainPlaza") &&
                   !mapBab.Contains("Era Star counter by `+1`") &&
                   cultBab.Contains("including `ReplacesBuilt` overbuilds"),
                $"#474/#476 assertions failed.\nMapBab:\n{mapBab}\nCitiesBab:\n{citiesBab}\nCult:\n{cultBab}");

            // (e) #478: builder_industry_mode readout reports 0.0/t to Empire (diverted->Ind) and Empire % multiplier note
            var bBefore = BuildBaseEra1View();
            bBefore.EraAndCulture.AffinityOrientation = "Builder";
            bBefore.Economy.ResearchNet = 432.7f;
            bBefore.Economy.MoneyNet = 158.0f;
            bBefore.Settlements = new List<SettlementCompleteState>
            {
                new() { SettlementGuid = 2184, Name = "Lakamha'", Status = "City", IndustryModeActive = false, CityFlags = "None", Yields = new FimsDto { Industry = 524.4f, Science = 179.2f, Money = 59.3f } }
            };
            var bAfter = BuildBaseEra1View();
            bAfter.EraAndCulture.AffinityOrientation = "Builder";
            bAfter.Economy.ResearchNet = 226.6f;
            bAfter.Economy.MoneyNet = 89.8f;
            bAfter.Settlements = new List<SettlementCompleteState>
            {
                new() { SettlementGuid = 2184, Name = "Lakamha'", Status = "City", IndustryModeActive = true, CityFlags = "IndustryMode", Yields = new FimsDto { Industry = 767.5f, Science = 179.2f, Money = 59.3f } }
            };
            var affCmd = new GameActionCommandDto
            {
                ActionId = "aff_478", ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string> { ["ability"] = "builder_industry_mode", ["settlementGuid"] = "2184" }
            };
            var (ok478, msg478) = SimulationOrderToolHandler.VerifySimulationStateDiff(2, affCmd, new GameActionResultDto { Succeeded = true }, bBefore, bAfter);
            var (prompt478, _) = TurnPromptAssembler.Assemble(bAfter, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), matchMaxTurns: 600);
            string cities478 = EnginePanelInspector.InspectPanel(bAfter, "cities", "2184");
            Assert(ok478 &&
                   msg478.Contains("Sci=`0.0/t` to Empire (`+179.2/t` diverted->Ind)") &&
                   msg478.Contains("Money=`0.0/t` to Empire (`+59.3/t` diverted->Ind)") &&
                   msg478.Contains("Empire-level `%` multipliers scaling") &&
                   prompt478.Contains("**Science=`0.0/t` to Empire (`+179.2` diverted->Ind)**") &&
                   cities478.Contains("Sci=`0.0/t` to Empire (`+179.2` diverted->Ind)"),
                $"#478 IndustryMode readout must show 0.0/t to Empire (diverted->Ind) and Empire % multiplier note.\nMsg:\n{msg478}\nCities:\n{cities478}");
        });

        Run("79. Patrol #44 (#479-#483): GameEffect_City Decomposition, Live EmpireArmiesPop, FreeTrade/Alliance Strategic Trade Fix, CultureConversionStarted Clarity & Irreligion Secularism/State Atheism Warnings + Irreversible Guard", () =>
        {
            // (a) #479: A combined modifier alone cannot establish attachment or stationed-unit contributions.
            var stabCity = new SettlementCompleteState
            {
                SettlementGuid = 3544, Name = "Iol", Status = "City", StabilityTarget = 58f,
                MainTerritoryIndex = 27,
                AttachedTerritoryIndices = new List<int> { 27, 0, 21, 22, 23, 24, 26, 29, 30, 31 }, // 9 attached
                StabilityBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "Settlement", Gain = 40f },
                    new() { Label = "GameEffect_City", Gain = -175f },
                    new() { Label = "District", Gain = 94f }
                }
            };
            var (_, stabLines) = EnginePanelInspector.FormatStabilityBreakdownWithUncapped(stabCity);
            Assert(stabLines.Contains("City (`GameEffect_City`): `-175`") &&
                   !stabLines.Contains("StationedUnitsBonus") && !stabLines.Contains("AttachedTerritories(9)"),
                $"#479 Preserve the observed city modifier without assuming a per-territory penalty. Got: {stabLines}");

            // (b) #480: Live EmpireArmiesPop derives from OwnArmies.Units.Count (9) on live Bridge views even when Economy.TotalArmiesPopulation is stale (11)
            var armView = BuildBaseEra1View();
            armView.Meta.BridgeVersion = "0.5.8";
            armView.Economy.TotalArmiesPopulation = 11; // stale turn-start cache
            armView.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 1, Units = Enumerable.Range(1, 5).Select(i => new UnitCompleteState { UnitGuid = (ulong)i, DefinitionName = "Unit_A" }).ToList() },
                new() { ArmyGuid = 2, Units = Enumerable.Range(6, 4).Select(i => new UnitCompleteState { UnitGuid = (ulong)i, DefinitionName = "Unit_B" }).ToList() }
            };
            armView.Settlements = new List<SettlementCompleteState>
            {
                new() { SettlementGuid = 815, Name = "Memphis", Status = "City", FoodProduced = 80f, PopulationConsumption = 40f, GrowthNet = 5.6f }
            };
            string citiesArm = EnginePanelInspector.InspectPanel(armView, "cities", null);
            Assert(EnginePanelInspector.ResolveLiveArmiesPopulation(armView) == 9 &&
                   citiesArm.Contains("EmpireArmiesPop=9") &&
                   citiesArm.Contains("EmpireArmiesPop=`9`") &&
                   !citiesArm.Contains("EmpireArmiesPop=11"),
                $"#480 view_panel(cities) must report live EmpireArmiesPop=9 instead of stale 11. Got:\n{citiesArm}");

            // (c) #481: Strategic trade under FreeTrade / Alliance / IsStrategicTradeAllowed=true must pass LiveStateValidator!
            var trView = BuildBaseEra1View();
            trView.Economy.MoneyStock = 500f;
            trView.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new() { Name = "Resource_Strategic05", LocalizedName = "Saltpetre", IsStrategic = true, HasAppeared = true }
            };
            trView.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 0, OtherEmpireName = "Ming", DiplomaticState = "Alliance",
                    ActiveAgreements = "ShareStealthOperation, FreeTrade, CulturalAgreement, ScientificAgreement",
                    AvailableActions = new List<DiplomaticActionOptionDto>
                    {
                        new() { Action = "ProposeEconomicalAgreement", IsAvailable = false, FailureFlags = "WrongEscalationStatus" }
                    },
                    ExternalTrade = new TradePartnerStateDto
                    {
                        IsLuxuryTradeAllowed = true, IsStrategicTradeAllowed = true,
                        Offers = new List<TradedResourceOfferDto>
                        {
                            new() { ResourceType = "Resource05", ResourceName = "Strategic05", LocalizedName = "Saltpetre", IsStrategic = true, AvailableCount = 10, PurchasedCount = 0, AffordableCount = 7, MoneyCost = 135f, IncreaseTradeFailures = "None" }
                        }
                    }
                }
            };
            var trCmd = new GameActionCommandDto
            {
                ActionId = "tr_481", ActionType = "trade_resource",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "0", ["resourceType"] = "Resource05", ["count"] = "1" }
            };
            string? trErr = SimulationOrderToolHandler.ValidateAgainstLiveState(trCmd, trView);
            var escCmd = new GameActionCommandDto
            {
                ActionId = "esc_481", ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "0", ["action"] = "ProposeEconomicalAgreement" }
            };
            string? escErr = SimulationOrderToolHandler.ValidateAgainstLiveState(escCmd, trView);
            string dipPanel = EnginePanelInspector.InspectPanel(trView, "diplomacy", "0");
            Assert(trErr == null &&
                   (escErr?.Contains("FreeTrade") ?? false) &&
                   dipPanel.Contains("TradeTier=`FreeTrade (Luxury + Strategic permitted"),
                $"#481 FreeTrade/Alliance Strategic trade must NOT be blocked; WrongEscalationStatus must explain ladder. trErr={trErr}, escErr={escErr}\nDip:\n{dipPanel}");

            // (d) #482: CultureConversionStarted notification & CultureDom on map_city / map_hex
            var ccView = BuildBaseEra1View();
            ccView.Meta.WorldWidth = 10;
            ccView.Meta.WorldHeight = 10;
            ccView.Meta.Turn = 254; // Match the notification's observation turn.
            ccView.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new()
                {
                    NotificationId = 900, Turn = 254, Category = "CultureConversionStarted",
                    Summary = "CultureConversionStarted [TerritoryIndex=32, ContestantIndex=0, NumberOfTurnBeforeConversion=10]",
                    Fields = new Dictionary<string, string>
                    {
                        ["TerritoryIndex"] = "32", ["ContestantIndex"] = "0", ["NumberOfTurnBeforeConversion"] = "10"
                    }
                }
            };
            ccView.Settlements = new List<SettlementCompleteState>
            {
                new() { SettlementGuid = 2184, Name = "Lakamha'", Status = "City", MainTerritoryIndex = 32, AttachedTerritoryIndices = new List<int> { 32 }, TileIndex = 12, Column = 2, Row = 1 }
            };
            ccView.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 32, Name = "Fuyue", OwnerEmpireIndex = 2, SettlementStatus = "City", TotalTileCount = 10, DominantCultureEmpireIndex = 3 }
            };
            ccView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 12, Column = 2, Row = 1, TerritoryIndex = 32, TerrainType = "TerrainType_Prairie", VisibilityState = "LiveVisible" }
            };
            var (ccPrompt, _) = TurnPromptAssembler.Assemble(ccView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), matchMaxTurns: 600);
            string mapCity32 = LiveMapDatabase.ExecuteMapCity(ccView, "2184", null);
            string mapHex32 = LiveMapDatabase.ExecuteMapHex(ccView, 2, 1, null, null, 0);
            Assert(ccPrompt.Contains("flips Cultural Dominance ONLY") &&
                   ccPrompt.Contains("100% owned by you") &&
                   mapCity32.Contains("CultureDom=E3") &&
                   mapHex32.Contains("CultureDom=E3"),
                $"#482 CultureConversionStarted & CultureDom parity failed.\nMapCity:\n{mapCity32}\nMapHex:\n{mapHex32}");

            // (e) #483: Civics_Religion06 (Irreligion) surfaces official Secularism/State Atheism warnings, [IRREVERSIBLE] badge, and blocks repeal_civic
            var r6View = BuildBaseEra1View();
            r6View.Economy.InfluenceStock = 2000f;
            r6View.CultureAndCivics.EnactCivicInfluenceCost = 500f;
            r6View.CultureAndCivics.CancelCivicInfluenceCost = 700f;
            r6View.CultureAndCivics.CanAffordEnactCivic = true;
            r6View.CultureAndCivics.CanAffordCancelCivic = true;
            r6View.CultureAndCivics.Civics = new List<CivicStateDto>
            {
                new()
                {
                    DefinitionName = "Civics_Religion06", LocalizedName = "Irreligion", Status = "Available", CanEnactNow = true,
                    Choices = new List<CivicChoiceDto>
                    {
                        new() { ChoiceIndex = 0, Name = "Civics_Religion06_Choice01", LocalizedName = "Secularism", IdeologicalShift = "Order -6" },
                        new() { ChoiceIndex = 1, Name = "Civics_Religion06_Choice02", LocalizedName = "State Atheism", IdeologicalShift = "Order +6" }
                    }
                }
            };
            string civPanel = EnginePanelInspector.InspectPanel(r6View, "civics", null);
            var (r6Prompt, _) = TurnPromptAssembler.Assemble(r6View, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), matchMaxTurns: 600);
            Assert(civPanel.Contains("[IRREVERSIBLE — CANNOT BE REPEALED ONCE ENACTED]") &&
                   civPanel.Contains("Replace the current State Religion with Atheism") &&
                   civPanel.Contains("Lose the ability to enforce a State Religion") &&
                   r6Prompt.Contains("[IRREVERSIBLE — CANNOT BE REPEALED]") &&
                   r6Prompt.Contains("Replace the current State Religion with Atheism"),
                $"#483 Civics_Religion06 must expose [IRREVERSIBLE] badge & official State Atheism/Secularism warnings.\nCivPanel:\n{civPanel}");

            // Enacted Irreligion alone must NOT mount repeal_civic & cancel_civic validator returns CivicIrreversible
            r6View.CultureAndCivics.Civics[0].Status = "Enacted";
            r6View.CultureAndCivics.Civics[0].ActiveChoiceName = "Civics_Religion06_Choice02";
            r6View.CultureAndCivics.Civics[0].CanEnactNow = false;
            var (repAvail, _) = ActionAvailabilityEvaluator.EvaluateToolAvailability("repeal_civic", r6View);
            var cancelCmd = new GameActionCommandDto { ActionId = "c_483", ActionType = "cancel_civic", Parameters = new Dictionary<string, string> { ["civicName"] = "Civics_Religion06" } };
            string? cancelErr = SimulationOrderToolHandler.ValidateAgainstLiveState(cancelCmd, r6View);
            Assert(!repAvail && (cancelErr?.Contains("CivicIrreversible") ?? false),
                $"#483 Irreligion repeal_civic must be hidden when only irreversible civic enacted & validator must return CivicIrreversible. repAvail={repAvail}, cancelErr={cancelErr}");
        });

        Run("80. Patrol #45 (#484/#485/#486/#487): PopBuyout LaborCharter/ForcedLabor Diagnostics, Live Placement-Preview Replacement, QueuedValid Tally & Repeatable Duplicate Guard", () =>
        {
            // (a) #484: Population buyout diagnostics split BuyoutPopulationCost<=0 from InsufficientPopulation & expose Forced Labor / Labor Charter on Tech Tree
            var popView = BuildBaseEra1View();
            popView.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 1930, Name = "Carthage", Status = "City", Population = 23f, PopulationLimit = 16f,
                    Yields = new FimsDto { Industry = 200f },
                    ConstructionQueue = new List<QueuedConstructionDto>
                    {
                        new() { QueueIndex = 0, DefinitionName = "Infrastructure_Military_Family02_02", LocalizedName = "Armory", ProductionCost = 1000f, BuyoutMoneyCost = 2507f, BuyoutPopulationCost = 0f, TargetTileIndex = -1, FailureFlags = "None" },
                        new() { QueueIndex = 1, DefinitionName = "Infrastructure_Military_Family03_01", LocalizedName = "Stables", ProductionCost = 1000f, BuyoutMoneyCost = 2980f, BuyoutPopulationCost = 23f, TargetTileIndex = -1, FailureFlags = "None" }
                    }
                }
            };
            popView.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new() { DefinitionName = "Technology_Era1_08", LocalizedName = "Masonry", EraIndex = 1, State = "Available", Cost = 100f, ExactUnlocks = new List<string> { "Stoneworks" } },
                new() { DefinitionName = "Technology_Era5_01", LocalizedName = "Encyclopedia", EraIndex = 5, State = "Locked", Cost = 13224f, ExactUnlocks = new List<string> { "Academy" } }
            };
            var popCmd0 = new GameActionCommandDto { ActionId = "p1", ActionType = "buyout_construction", Parameters = new Dictionary<string, string> { ["settlementGuid"] = "1930", ["constructionIndex"] = "0", ["currency"] = "Population" } };
            popView.Meta.BlockedEmpireActions=[new(){ActionTypeName="BuyoutWithPopulation",FailureFlags="ActionLocked"}];
            popView.Technology.AllTechnologies[0].UnlockedActions.Add("BuyoutWithPopulation");
            popView.Technology.AllTechnologies[1].DefinitionEffects=["Labor Charter blocks Population buyout."];
            string? errLocked = SimulationOrderToolHandler.ValidateAgainstLiveState(popCmd0, popView);
            Assert((errLocked?.Contains("PopulationBuyoutLocked") ?? false) && (errLocked?.Contains("Masonry") ?? false) && !(errLocked?.Contains("requires `0` Pop") ?? false),
                $"#484 unresearched Masonry must report PopulationBuyoutLocked, got: {errLocked}");

            popView.Technology.AllTechnologies[0].State = "Completed";
            popView.Technology.AllTechnologies[1].State = "Completed";
            popView.Meta.BlockedEmpireActions[0].FailureFlags="ActionProhibited";
            string? errProhib = SimulationOrderToolHandler.ValidateAgainstLiveState(popCmd0, popView);
            Assert((errProhib?.Contains("PopulationBuyoutProhibited") ?? false) && errProhib!.Contains("ActionProhibited") && !errProhib.Contains("Technology_Era5_01"),
                $"#484 completed Encyclopedia must report PopulationBuyoutProhibited (Labor Charter), got: {errProhib}");

            var popCmd1 = new GameActionCommandDto { ActionId = "p2", ActionType = "buyout_construction", Parameters = new Dictionary<string, string> { ["settlementGuid"] = "1930", ["constructionIndex"] = "1", ["currency"] = "Population" } };
            popView.Meta.BlockedEmpireActions.Clear();
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(popCmd1,popView)?.Contains("BuyoutCurrentOnly")==true,
                "Population buyout targeted a later queue row.");
            popView.Settlements[0].ConstructionQueue.RemoveAt(0);
            popCmd1.Parameters["constructionIndex"]="0";
            var popRow=popView.Settlements[0].ConstructionQueue[0];
            popRow.QueueIndex=0;
            popRow.Presentation=new(){PopulationAllowed=true,PopulationAffordable=true,Started=true};
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(popCmd1,popView)==null,
                "#484 The native city screen permits exact payment at T111.");
            popView.Settlements[0].Population=22;
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(popCmd1,popView)?.Contains("InsufficientPopulation")==true,
                "#484 Insufficient population accepted.");

            popView.Technology.AllTechnologies[0].State = "Available";
            popView.Technology.AllTechnologies[1].State = "Available";
            string techPanel = EnginePanelInspector.InspectPanel(popView, "research", null);
            Assert(techPanel.Contains("BuyoutWithPopulation") &&
                   techPanel.Contains("Labor Charter blocks Population buyout."),
                $"#484 research panel must surface Forced Labor & Labor Charter tech effects.\n{techPanel}");

            // (b) #485 & #487: ApplyLivePlacementPreviewTiles replaces queued-only AI snapshot with live overbuild hexes; map_city & queue show AlreadyQueuedMapSites & QueuedValid/QueuedBlocked
            var memView = BuildBaseEra1View();
            memView.Meta.WorldWidth = 80;
            memView.Meta.WorldHeight = 50;
            int qTile1 = 20 * 80 + 34; // (34,20)
            int qTile2 = 25 * 80 + 35; // (35,25)
            int liveTile1 = 19 * 80 + 36; // (36,19)
            int liveTile2 = 19 * 80 + 35; // (35,19)
            int liveTile3 = 18 * 80 + 34; // (34,18)
            var acInd = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter", Category = "District",
                IsAvailable = true, FailureFlags = "None", ProductionCost = 1239f,
                // Stale AI snapshot holding ONLY the 2 already-queued coordinates (exact T257 Memphis state!)
                ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                {
                    new() { TileIndex = qTile1, Column = 34, Row = 20, TerritoryIndex = 36 },
                    new() { TileIndex = qTile2, Column = 35, Row = 25, TerritoryIndex = 36 }
                }
            };
            memView.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 815, Name = "Memphis", Status = "City", IsAbleToProduce = true,
                    MainTerritoryIndex = 36, AttachedTerritoryIndices = new List<int> { 36 },
                    Yields = new FimsDto { Industry = 383.4f }, Population = 21f, PopulationLimit = 24f,
                    Districts = new List<DistrictCompleteState>
                    {
                        new() { DefinitionName = "Extension_Base_Science", LocalizedName = "Research Quarter", DistrictType = "Extension", TileIndex = qTile1, Column = 34, Row = 20 },
                        new() { DefinitionName = "Extension_Base_Science", LocalizedName = "Research Quarter", DistrictType = "Extension", TileIndex = qTile2, Column = 35, Row = 25 },
                        new() { DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", DistrictType = "Extension", TileIndex = liveTile1, Column = 36, Row = 19 },
                        new() { DefinitionName = "Extension_Base_PublicOrder", LocalizedName = "Commons Quarter", DistrictType = "Extension", TileIndex = liveTile2, Column = 35, Row = 19 },
                        new() { DefinitionName = "Extension_Base_PublicOrder", LocalizedName = "Commons Quarter", DistrictType = "Extension", TileIndex = liveTile3, Column = 34, Row = 18 }
                    },
                    ConstructionQueue = new List<QueuedConstructionDto>
                    {
                        new() { QueueIndex = 0, DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter", ProductionCost = 1239f, TargetTileIndex = qTile1, TargetColumn = 34, TargetRow = 20, FailureFlags = "None", BuyoutMoneyCost = 2252f, BuyoutPopulationCost = 11f },
                        new() { QueueIndex = 1, DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter", ProductionCost = 1239f, TargetTileIndex = qTile2, TargetColumn = 35, TargetRow = 25, FailureFlags = "StabilityTooLow", BuyoutMoneyCost = 2252f, BuyoutPopulationCost = 11f }
                    },
                    AvailableConstructions = new List<AvailableConstructionDto> { acInd }
                }
            };
            memView.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 36, Name = "MemphisTerr", OwnerEmpireIndex = 0, SettlementStatus = "City", TotalTileCount = 30 }
            };
            memView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = qTile1, Column = 34, Row = 20, TerritoryIndex = 36, TerrainType = "TerrainType_Prairie", VisibilityState = "LiveVisible" },
                new() { TileIndex = qTile2, Column = 35, Row = 25, TerritoryIndex = 36, TerrainType = "TerrainType_Prairie", VisibilityState = "LiveVisible" },
                new() { TileIndex = liveTile1, Column = 36, Row = 19, TerritoryIndex = 36, TerrainType = "TerrainType_Prairie", VisibilityState = "LiveVisible" },
                new() { TileIndex = liveTile2, Column = 35, Row = 19, TerritoryIndex = 36, TerrainType = "TerrainType_Prairie", VisibilityState = "LiveVisible" },
                new() { TileIndex = liveTile3, Column = 34, Row = 18, TerritoryIndex = 36, TerrainType = "TerrainType_Prairie", VisibilityState = "LiveVisible" }
            };

            // Before hydration, BuildMenu must still list Extension_Base_Industry with a pointer to map_city rather than hiding it
            string buildMenuPre = EnginePanelInspector.FormatCitySelectableBuildMenu(memView.Settlements[0], memView);
            Assert(buildMenuPre.Contains("Extension_Base_Industry") && buildMenuPre.Contains("ReplacesBuilt` overbuild candidates"),
                $"#485 build menu must keep available overbuildable districts visible before hydration.\n{buildMenuPre}");

            // Apply live Sandbox /placement-preview result -> must replace the 2 stale queued tiles with all 3 unoccupied live overbuild hexes!
            InspectionAndMetaToolHandler.ApplyLivePlacementPreviewTiles(acInd, new List<DistrictPlacementOptionDto>
            {
                new() { TileIndex = liveTile1, Column = 36, Row = 19, TerritoryIndex = 36, HasExactEngineBreakdown = true, SettlementGain = new FimsDto { Industry = 23f, Stability = -9f } },
                new() { TileIndex = liveTile2, Column = 35, Row = 19, TerritoryIndex = 36, HasExactEngineBreakdown = true, SettlementGain = new FimsDto { Industry = 15f, Food = -5f, Stability = -15f } },
                new() { TileIndex = liveTile3, Column = 34, Row = 18, TerritoryIndex = 36, HasExactEngineBreakdown = true, SettlementGain = new FimsDto { Industry = 13f, Stability = -20f } }
            });
            string memPreview = LiveMapDatabase.ExecuteMapCity(memView, "815", "Extension_Base_Industry", compact: false);
            string memQueueText = EditableQueueToolHandler.FormatLiveCityQueueTimeline(memView.Settlements[0], memView);
            string memCitiesPanel = EnginePanelInspector.InspectPanel(memView, "cities", "815");
            Assert(memPreview.Contains("TotalValidHexes=`3`") &&
                   memPreview.Contains("ReplacesBuiltHexes=`3`") &&
                   memPreview.Contains("AlreadyQueuedMapSites=`2` (2 same-type)") &&
                   memPreview.Contains("(36,19)") && memPreview.Contains("(35,19)") && memPreview.Contains("(34,18)") &&
                   memPreview.Contains("[#0]@(34,20)=QueueFlags=None") && !memPreview.Contains("QueuedValid") &&
                   memPreview.Contains("[#1]@(35,25)=QueuedBlocked[StabilityTooLow]") &&
                   memQueueText.Contains("[QueuedValid]") &&
                   memQueueText.Contains("QueuedBlocked:`StabilityTooLow`") &&
                   memQueueText.Contains("`11` Pop") &&
                   memCitiesPanel.Contains("PopBuyout=`11`") &&
                   memCitiesPanel.Contains("[QueuedValid]"),
                $"#485/#487 live preview replacement & per-row QueuedValid/QueuedBlocked tally failed.\nPreview:\n{memPreview}\nQueue:\n{memQueueText}");

            // (c) #486: Duplicate Repeatable_PublicOrder in same city_queue batch OR already queued must return DuplicateQueuedProject
            var repView = BuildBaseEra1View();
            repView.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 3300, Name = "Gadir", Status = "City", IsAbleToProduce = true, Population = 30f,
                    Yields = new FimsDto { Industry = 250f },
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new() { DefinitionName = "Repeatable_PublicOrder", LocalizedName = "Games", Category = "Repeatable", IsAvailable = true, IsPositionable=false, Unicity="OnePerSettlement", FailureFlags = "None", ProductionCost = 1000f }
                    }
                }
            };
            var repCfg = new ArenaMatchConfig { RunsOutputDirectory = Path.Combine(Path.GetTempPath(), "hk_arena_unit_tests") };
            using var repBridge = new BridgeApiClient(repCfg.BridgeBaseUrl);
            var repRec = new MatchTelemetryRecorder(repCfg, "unit_test_p45");
            var repCtx = new ToolSessionContext(257, 0, repCfg, repBridge, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), repRec);
            var qHandler = new EditableQueueToolHandler();
            var batchDupOutcome = qHandler.ExecuteAsync(
                repCtx,
                new LlmToolCall { Id = "rep_dup_batch", Name = "city_queue" },
                TurnToolCatalog.AllSpecs["city_queue"],
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["cityId"] = "3300",
                    ["op"] = "add",
                    ["items"] = "[{\"item\":\"Repeatable_PublicOrder\"},{\"item\":\"Repeatable_PublicOrder\"}]"
                },
                repView,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!batchDupOutcome.Succeeded && batchDupOutcome.ErrorCode == "DuplicateQueuedProject" &&
                   batchDupOutcome.Feedback.Contains("at most **1 queued instance**"),
                $"#486 duplicate Repeatable in batch must fail with DuplicateQueuedProject, got ok={batchDupOutcome.Succeeded}, err={batchDupOutcome.ErrorCode}, msg={batchDupOutcome.Feedback}");

            repView.Settlements[0].ConstructionQueue.Add(new QueuedConstructionDto
            {
                QueueIndex = 0, DefinitionName = "Repeatable_PublicOrder", LocalizedName = "Games", Category = "Repeatable", ProductionCost = 1000f, TargetTileIndex = -1
            });
            var existDupOutcome = qHandler.ExecuteAsync(
                repCtx,
                new LlmToolCall { Id = "rep_dup_exist", Name = "city_queue" },
                TurnToolCatalog.AllSpecs["city_queue"],
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["cityId"] = "3300",
                    ["op"] = "add",
                    ["item"] = "Repeatable_PublicOrder"
                },
                repView,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!existDupOutcome.Succeeded && existDupOutcome.ErrorCode == "DuplicateQueuedProject" &&
                   existDupOutcome.Feedback.Contains("already queued at index `[0]`"),
                $"#486 already-queued Repeatable must fail with DuplicateQueuedProject, got ok={existDupOutcome.Succeeded}, err={existDupOutcome.ErrorCode}, msg={existDupOutcome.Feedback}");
        });

        Run("81. Patrol #46 (#488/#489/#490): OtherCivicDependant Repeal Order, State Atheism pick_tenet Lock & HolySite Reconciliation, Non-Permanent Stalled Wonder & Legal Influence Sinks", () =>
        {
            // (a) #488: Civics_Government02 (Autarch) cannot be repealed while dependent child Civics_Government04 (Monarchy) is enacted
            var civView = BuildBaseEra1View();
            civView.Economy.InfluenceStock = 4443f;
            civView.CultureAndCivics.CancelCivicInfluenceCost = 768f;
            civView.CultureAndCivics.CanAffordCancelCivic = true;
            civView.CultureAndCivics.Civics = new List<CivicStateDto>
            {
                new() { DefinitionName = "Civics_Government02", LocalizedName = "Leadership", Status = "Enacted", ActiveChoiceName = "Civics_Government02_Choice02", LocalizedActiveChoiceName = "Autarch" },
                new() { DefinitionName = "Civics_Government04", LocalizedName = "Authority", Status = "Enacted", ActiveChoiceName = "Civics_Government04_Choice02", LocalizedActiveChoiceName = "Monarchy" }
            };
            var cancelGov2 = new GameActionCommandDto { ActionId = "c_gov2", ActionType = "cancel_civic", Parameters = new Dictionary<string, string> { ["civicName"] = "Civics_Government02" } };
            string? depErr = SimulationOrderToolHandler.ValidateAgainstLiveState(cancelGov2, civView);
            string civsPanel = EnginePanelInspector.InspectPanel(civView, "civics", null);
            var (civPrompt, _) = TurnPromptAssembler.Assemble(civView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), matchMaxTurns: 600);
            Assert((depErr?.Contains("OtherCivicDependant") ?? false) &&
                   (depErr?.Contains("Civics_Government04") ?? false) &&
                   civsPanel.Contains("RepealBlocked: OtherCivicDependant") &&
                   civPrompt.Contains("RepealBlocked: OtherCivicDependant — repeal Civics_Government04 first"),
                $"#488 OtherCivicDependant guard & HUD parity failed. err={depErr}\nPanel:\n{civsPanel}");

            // Once dependent child Civics_Government04 is repealed, Civics_Government02 repeal validates cleanly!
            civView.CultureAndCivics.Civics[1].ActiveChoiceName = "";
            civView.CultureAndCivics.Civics[1].Status = "Available";
            string? depCleared = SimulationOrderToolHandler.ValidateAgainstLiveState(cancelGov2, civView);
            Assert(depCleared == null, $"#488 repealing Civics_Government02 after child Civics_Government04 is repealed must pass validator, got: {depCleared}");

            // (b) #489: State Atheism (religionId=1, Tier=-1, Leader=-1, Civics_Religion06_Choice02) must lock pick_tenet, NEVER show Tier-0 SELECTABLE NOW, and reconcile HolySites=0 vs standing districts
            var athView = BuildBaseEra1View();
            athView.Economy.TotalCitiesPopulation = 100;
            athView.CultureAndCivics.Civics = new List<CivicStateDto>
            {
                new() { DefinitionName = "Civics_Religion06", LocalizedName = "Irreligion", Status = "Enacted", ActiveChoiceName = "Civics_Religion06_Choice02", LocalizedActiveChoiceName = "State Atheism" }
            };
            athView.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 1930, Name = "Carthage", Status = "City", Population = 20f,
                    Districts = new List<DistrictCompleteState>
                    {
                        new() { DefinitionName = "Extension_HolySite_Polytheism", LocalizedName = "Obelisk of the Gods", DistrictType = "Extension", Column = 10, Row = 10 },
                        new() { DefinitionName = "Extension_HolySite_Zoroastrism", LocalizedName = "Grand Fire Temple", DistrictType = "Extension", Column = 12, Row = 10 }
                    }
                }
            };
            athView.Religion.StateReligionIndex = 1;
            athView.Religion.StateReligionName = "Religion 1";
            athView.Religion.StateReligionHolySiteCount = 0;
            athView.Religion.KnownReligions = new List<ReligionSummaryDto>
            {
                new() { ReligionIndex = 1, Name = "Religion 1", LeaderEmpireIndex = -1, FounderEmpireIndex = -1, Tier = -1, FollowersCount = 51, HolySitesCount = 0, CanConvertTo = false, ConvertFailureFlags = "InvalidReligion" },
                new() { ReligionIndex = 6, Name = "Religion 6", LeaderEmpireIndex = -1, FounderEmpireIndex = -1, Tier = 4, FollowersCount = 131, HolySitesCount = 3, CanConvertTo = false, ConvertFailureFlags = "EmpireAtheist" }
            };
            athView.Religion.Tenets = new List<TenetDto>
            {
                new() { DefinitionName = "ReligionTenet_Tier0_Tenet01", LocalizedName = "Polytheism", TierIndex = 0, IsAvailable = true, OwnerReligionIndex = -1 },
                new() { DefinitionName = "ReligionTenet_Tier0_Tenet02", LocalizedName = "Shamanism", TierIndex = 0, IsAvailable = true, OwnerReligionIndex = -1 }
            };
            var (canPickAth, pickAthReason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet", athView);
            string relPanelAth = EnginePanelInspector.InspectPanel(athView, "religion", null);
            var (athPrompt, _) = TurnPromptAssembler.Assemble(athView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), matchMaxTurns: 600);
            var (transErrAth, _) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "c_ath_tenet",
                "pick_tenet",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["tenet"] = "ReligionTenet_Tier0_Tenet01" },
                athView);
            Assert(!canPickAth && pickAthReason.Contains("ReligionLockedByIrreligion") &&
                   (transErrAth?.Contains("ReligionLockedByIrreligion") ?? false) &&
                   !relPanelAth.Contains("SELECTABLE NOW") &&
                   relPanelAth.Contains("Atheism (State Atheism — IRREVERSIBLE)") &&
                   relPanelAth.Contains("StateReligionHolySiteCount=0") &&
                   !athPrompt.Contains("SELECTABLE NOW (`pick_tenet`") &&
                   athPrompt.Contains("legacy physical Holy Site district(s) standing from prior religion"),
                $"#489 State Atheism religion lock & HolySite reconciliation failed. canPick={canPickAth}({pickAthReason}), transErr={transErrAth}\nPanel:\n{relPanelAth}");

            // (c) #490: Stalled InConstruction Wonder clarifies non-permanent block & Economy panel surfaces factual Current Legal Influence Sinks
            var infView = BuildBaseEra1View();
            infView.Meta.WorldWidth = 80;
            infView.Economy.InfluenceStock = 13223f;
            infView.WondersAndProjects.WonderClaimInfluenceThreshold = 6000f;
            infView.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto>
            {
                new() { DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat", LocalizedName = "Angkor Wat", ClaimedByEmpireIndex = 0, Status = "InConstruction", BuiltTileIndex = 946, ParticipationDefinitionName = "Extension_ArtificialWonderParticipation_Era3_AngkorWat" }
            };
            infView.WondersAndProjects.EmpireWideConstructions = new List<EmpireWideConstructionDto>
            {
                new() { DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat", LocalizedName = "Angkor Wat", EmpireIndex = 0, Status = "InConstruction", Cost = 5600f, InvestedResource = 372f, TileIndex = 946, ParticipationDefinitionName = "Extension_ArtificialWonderParticipation_Era3_AngkorWat" }
            };
            string econPanelInf = EnginePanelInspector.InspectPanel(infView, "economy", null);
            string wonPanelInf = EnginePanelInspector.InspectPanel(infView, "wonders", null);
            var (infPrompt, _) = TurnPromptAssembler.Assemble(infView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), matchMaxTurns: 600);
            Assert(econPanelInf.Contains("Current Legal Influence Sinks") &&
                   econPanelInf.Contains("clears once Built") &&
                   econPanelInf.Contains("no generic Influence-to-Money/Science/Industry converter") &&
                   wonPanelInf.Contains("The claim slot reopens on completion") &&
                   infPrompt.Contains("NOT cancelled & NOT a permanent match-long lock"),
                $"#490 stalled wonder non-permanent notice & legal Influence sinks failed.\nEcon:\n{econPanelInf}\nWon:\n{wonPanelInf}");
        });

    }
}
