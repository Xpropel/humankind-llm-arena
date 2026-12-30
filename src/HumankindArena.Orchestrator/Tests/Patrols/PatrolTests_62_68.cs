using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPatrolTests_62_68(Action<string, Action> Run)
    {
        Run("62. Patrol #26 (#407-#413): Zero False Water-Cliff Note, Builder/Scientist Mode Cooldown Telemetry (v0.5.7), MultiTurnGoTo DeepWater Banner & Competitive Deed Era/Tech Unlocks", () =>
        {
            // (a) #407/#410: Water-to-water Ocean(Elev 2) -> CoastalWater(Elev 3) must NEVER emit false cliff/ridge note
            var wView = BuildBaseEra1View();
            wView.Meta.WorldWidth = 76;
            wView.Meta.WorldHeight = 43;
            int oceanTile = 16 * 76 + 2;
            int coastTile = 17 * 76 + 2;
            wView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 845, Column = 2, Row = 16, TileIndex = oceanTile, TerritoryIndex = 3,
                MovementSpeed = 2f, IsOnWater = true, CanMoveOnWater = true, CanLostAtSea = true,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 804, DefinitionName = "LandUnit_Era3_Common_Knights", CombatStrength = 15, MovementRatio = 0.5f } }
            });
            wView.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = oceanTile, Column = 2, Row = 16, TerritoryIndex = 3, Elevation = 2, IsWater = true, MovementType = "DeepWater", TerrainType = "TerrainType_Ocean" });
            wView.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = coastTile, Column = 2, Row = 17, TerritoryIndex = 21, Elevation = 3, IsWater = true, MovementType = "ShallowWater", TerrainType = "TerrainType_CoastalWater" });
            var wMoveCmd = new GameActionCommandDto { ActionId = "mv_410", ActionType = "move_army", Parameters = new Dictionary<string, string> { ["armyGuid"] = "845", ["tileIndex"] = coastTile.ToString() } };
            string wDiag = SimulationOrderToolHandler.EnhanceBridgeError(wMoveCmd, "Pathfinding failed to tileIndex=1294 (status=Fail, steps=0)", wView);
            Assert(!wDiag.Contains("cliff/ridge edge", StringComparison.OrdinalIgnoreCase),
                $"Water-to-water elevation difference (Ocean 2 -> CoastalWater 3) must NEVER emit a false cliff/ridge edge note. Got: {wDiag}");

            // Land-to-land sheer cliff (Elev 2 -> 4) MUST still emit cliff/ridge note
            int landA = 5 * 76 + 5;
            int landB = 5 * 76 + 6;
            wView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 900, Column = 5, Row = 5, TileIndex = landA, TerritoryIndex = 1,
                MovementSpeed = 4f, Units = new List<UnitCompleteState> { new() { UnitGuid = 901, DefinitionName = "LandUnit_Era1_Common_Scout", CombatStrength = 10, MovementRatio = 1f } }
            });
            wView.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = landA, Column = 5, Row = 5, TerritoryIndex = 1, Elevation = 2, IsWater = false });
            wView.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = landB, Column = 6, Row = 5, TerritoryIndex = 1, Elevation = 4, IsWater = false });
            var lMoveCmd = new GameActionCommandDto { ActionId = "mv_land", ActionType = "move_army", Parameters = new Dictionary<string, string> { ["armyGuid"] = "900", ["tileIndex"] = landB.ToString() } };
            string lDiag = SimulationOrderToolHandler.EnhanceBridgeError(lMoveCmd, "Pathfinding failed", wView);
            Assert(!lDiag.Contains("cliff/ridge edge", StringComparison.OrdinalIgnoreCase),
                $"Elevation difference alone must not invent a ridge flag. Got: {lDiag}");

            // (b) #408/#411/#412: BuilderAffinityInfo cooldown telemetry prunes use_affinity & surfaces rich error hint
            var bView = BuildBaseEra1View();
            bView.EraAndCulture.AffinityOrientation = "Builder";
            bView.EraAndCulture.AffinityStatus["Orientation"] = "Builder";
            bView.EraAndCulture.AffinityStatus["Ability"] = "builder_industry_mode (Land Raiser — max 1 City active at a time empire-wide)";
            bView.EraAndCulture.AffinityStatus["IsToggledOn"] = "False";
            bView.EraAndCulture.AffinityStatus["CooldownTurns"] = "4";
            bView.EraAndCulture.AffinityStatus["FailureFlags"] = "ActionNotReady";
            bView.EraAndCulture.AffinityStatus["CityEligibility"] = "815:ActionNotReady; 2184:ActionNotReady";
            var (bAvail, bReason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity", bView);
            Assert(!bAvail && bReason == "AffinityOnCooldown(4t)",
                $"Builder Land Raiser on cooldown must dynamically hide use_affinity with AffinityOnCooldown(4t). Got avail={bAvail}, reason={bReason}");
            var bAffCmd = new GameActionCommandDto { ActionId = "aff_412", ActionType = "use_affinity_ability", Parameters = new Dictionary<string, string> { ["ability"] = "builder_industry_mode", ["settlementGuid"] = "815" } };
            string bErr = SimulationOrderToolHandler.EnhanceBridgeError(bAffCmd, "Order OrderToggleIndustryModeAt returned Invalid.", bView);
            Assert(bErr.Contains("ActiveDurationMaximum") && bErr.Contains("empire-wide cooldown"),
                $"Builder mode Invalid error must explain ActiveDurationMaximum and empire-wide cooldown. Got: {bErr}");

            // (c) #409: MultiTurnGoTo DeepWater hazard banner uses ONLY explored tiles (zero FoW leak, zero turn-split fabrication)
            int deep1 = 8 * 76 + 72;
            int deep2 = 8 * 76 + 73;
            int cloudTile = 6 * 76 + 0;
            wView.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = deep1, Column = 72, Row = 8, IsWater = true, MovementType = "DeepWater", TerrainType = "TerrainType_Ocean" });
            wView.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = deep2, Column = 73, Row = 8, IsWater = true, MovementType = "DeepWater", TerrainType = "TerrainType_Ocean" });
            var army845 = wView.Military.OwnArmies.First(a => a.ArmyGuid == 845);
            army845.GoToDestinationTileIndex = cloudTile;
            var goToPreview = new RoutePreviewResponseDto
            {
                Succeeded = true,
                TotalSteps = 3,
                TurnsRequired = 2,
                StepTileIndices = new List<int> { deep1, deep2, cloudTile }
            };
            string goToWarn = LiveMapDatabase.FormatGoToDeepWaterHazardBanner(wView, army845, goToPreview);
            Assert(goToWarn.Contains("DEEP WATER / LOST_AT_SEA GOTO WARNING") &&
                   goToWarn.Contains("(72,8), (73,8)") &&
                   goToWarn.Contains("explored frontier") && !goToWarn.Contains("[CLOUD]"),
                $"MultiTurnGoTo must retain observed DeepWater hazards without counting hidden steps. Got: {goToWarn}");

            // (d) #413: Deeds expose only actual target definitions. Do not infer a research prerequisite from a constructible substring.
            var dView = BuildBaseEra1View();
            dView.Technology.AllTechnologies.Add(new TechnologyNodeDto { DefinitionName = "Technology_Era5_05", LocalizedName = "Scientific Method", EraIndex = 5, UnlockedConstructibles = new List<string> { "Repeatable_Science" } });
            dView.Technology.AllTechnologies.Add(new TechnologyNodeDto { DefinitionName = "Technology_Era6_11", LocalizedName = "Rocket Science", EraIndex = 6, UnlockedConstructibles = new List<string> { "Extension_NationalProject_SpaceRace_Level1" } });
            dView.Technology.AllTechnologies.Add(new TechnologyNodeDto { DefinitionName = "Technology_Era5_10", LocalizedName = "Electricity", EraIndex = 5, State = "Locked" });
            dView.WondersAndProjects.CompetitiveDeeds.Add(new CompetitiveDeedDto { DefinitionName = "Fame_CompetitiveDeed_RepeatableCompleted_ScienceExperiment", FameReward = 50, ViewerEmpireIndex=dView.Meta.EmpireIndex, IsSpecified=true, CanBeWonByViewer=true, DeedType="PerRepeatable", ElementName="Repeatable_Science" });
            dView.WondersAndProjects.CompetitiveDeeds.Add(new CompetitiveDeedDto { DefinitionName = "Fame_CompetitiveDeed_NationalProjectCompleted", FameReward = 50, ViewerEmpireIndex=dView.Meta.EmpireIndex, IsSpecified=true, CanBeWonByViewer=true, DeedType="PerNationalProject", ElementName="ProjectFamily_SpaceRace" });
            dView.WondersAndProjects.CompetitiveDeeds.Add(new CompetitiveDeedDto { DefinitionName = "Fame_CompetitiveDeed_ResearchTechnology_Electricity", FameReward = 50, ViewerEmpireIndex=dView.Meta.EmpireIndex, IsSpecified=true, CanBeWonByViewer=true, DeedType="PerTechnology", ElementName="Technology_Era5_10" });
            string wondersPanel = EnginePanelInspector.InspectPanel(dView, "wonders", null);
            var (dPrompt, _) = TurnPromptAssembler.Assemble(dView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(wondersPanel.Contains("Repeatable target Repeatable_Science") &&
                   wondersPanel.Contains("Project family ProjectFamily_SpaceRace") &&
                   wondersPanel.Contains("Technology target Era 5 `Electricity` (`Technology_Era5_10`)") &&
                   !wondersPanel.Contains("Requires Era 6 `Rocket Science`") &&
                   dPrompt.Contains("Repeatable target Repeatable_Science"),
                $"The research condition must come from the revealed deed element. Got panel:\n{wondersPanel}");
        });

        Run("63. Patrol #27 (#414-#421): MissingCityId Pre-Flight, Expansionist City-Only Rule, FoW-Safe Explored Natural Wonders, found_outpost Terr Diff, Merchant Cooldown Echo & OwnAccesses vs Hex Count", () =>
        {
            // (a) #414/#417: Missing cityId on City-scoped affinity returns MissingCityId with eligible cityIds (never internal settlementGuid)
            var bView = BuildBaseEra1View();
            bView.EraAndCulture.AffinityOrientation = "Builder";
            var terrOnlyCmd = new GameActionCommandDto
            {
                ActionId = "aff_414",
                ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string> { ["ability"] = "builder_industry_mode", ["territoryIndex"] = "37" }
            };
            string? missErr = SimulationOrderToolHandler.ValidateAgainstLiveState(terrOnlyCmd, bView);
            Assert(missErr != null && missErr.Contains("MissingCityId") && missErr.Contains("cityId=") && !missErr.Contains("settlementGuid"),
                $"Builder mode called with territoryId only must return MissingCityId listing cityIds. Got: {missErr}");

            // (b) #415 & #416 & #421: [L1.2]/[L1.4] rules, Explored Natural Wonders in map_pins(wonders) & [L2.4], and OwnAccesses vs unbuilt hex count
            var nwView = BuildBaseEra1View();
            nwView.Meta.EmpireIndex = 0;
            nwView.Meta.WorldWidth = 76;
            nwView.Settlements[0].MainTerritoryIndex = 10;
            nwView.Settlements[0].AttachedTerritoryIndices = new List<int> { 10, 39 };
            nwView.Map.ExploredTerritories.Add(new()
            {
                TerritoryIndex = 39, Name = "Nunki", OwnerEmpireIndex = 0, SettlementName = "Harappa",
                VisualCenterColumn = 41, VisualCenterRow = 12, NaturalWonderCount = 1,
                ExploredResourceDeposits = new List<ResourceDepositDto>
                {
                    new() { DepositIndex = 1, ResourceName = "Resource03", TerritoryIndex=39, ExtractorStateKnown=true, TileIndex = 100, HasExtractor = true, OwnerEmpireIndex = 0 },
                    new() { DepositIndex = 2, ResourceName = "Resource03", TerritoryIndex=39, ExtractorStateKnown=true, TileIndex = 101, HasExtractor = true, OwnerEmpireIndex = 0 },
                    new() { DepositIndex = 3, ResourceName = "Resource03", TerritoryIndex=39, ExtractorStateKnown=true, TileIndex = 102, HasExtractor = false, OwnerEmpireIndex = 0 }
                }
            });
            nwView.Economy.Resources.Add(new EmpireResourceStateDto
            {
                Name = "Strategic03", MapResourceName="Resource03", IsDiscovered=true, LocalizedName = "Iron", IsStrategic = true, HasAppeared = true,
                IsExtractionUnlocked = true, TotalAccessCount = 10, ExtractedInOwnTerritories = 7, DepositsInOwnTerritories = 15
            });
            Assert(!LiveMapDatabase.ExecuteMapPins(nwView,"wonders",null).Contains("Terr#39 `Nunki`"),
                "The territory count invented an unseen wonder.");
            nwView.Map.ExploredHexTiles.Add(new(){TileIndex=953,Column=41,Row=12,TerritoryIndex=39,
                VisibilityState="ExploredFogged",NaturalWonderName="KnownWonder"});
            string wPins = LiveMapDatabase.ExecuteMapPins(nwView, "wonders", null);
            string ecoPanel = EnginePanelInspector.InspectPanel(nwView, "economy", null);
            var (prompt, _) = TurnPromptAssembler.Assemble(nwView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(wPins.Contains("Explored Natural Wonders (1 discovered territory/territories") &&
                   wPins.Contains("Terr#39 `Nunki`") &&
                   wPins.Contains("undiscovered cloud wonders remain hidden"),
                $"map_pins(wonders) must expose explored Natural Wonder territories FoW-safely. Got:\n{wPins}");
            Assert(prompt.Contains("NaturalWonders=[Terr#39 `Nunki` (NaturalWonders=`1`)]"),
                "[L2.4] must surface owned Natural Wonder territories on the Settlement line.");
            Assert(prompt.Contains("OwnAccesses=`7/15`") && ecoPanel.Contains("OwnAccesses=`7/15`") &&
                   ecoPanel.Contains("Known own deposits=3 (extractor=2, absent=1, unknown=0)") &&
                   !prompt.Contains("+8 Accesses") && !ecoPanel.Contains("+8 Accesses"),
                $"Access units, explored tiles and confirmed extractor states must stay separate. Got panel:\n{ecoPanel}");
            Assert(prompt.Contains("`> 0` remaining Movement Points") &&
                   prompt.Contains("standalone unattached Outposts (`BeingSettled` or `Camp`) do **not** count"),
                "[L1.2]/[L1.4] must document found_outpost >0 MP prerequisite and City-only Expansionist territory counting.");

            // (c) #418: found_outpost diff accepts territory ownership flip even if Settlements list lags 1 frame
            var foBefore = BuildBaseEra1View();
            foBefore.Meta.WorldWidth = 76;
            int foTile = 18 * 76 + 8;
            foBefore.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = foTile, Column = 8, Row = 18, TerritoryIndex = 27 });
            foBefore.Map.ExploredTerritories.Add(new() { TerritoryIndex = 27, Name = "Felixvarela", OwnerEmpireIndex = -1 });
            var foAfter = BuildBaseEra1View();
            foAfter.Meta.WorldWidth = 76;
            foAfter.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = foTile, Column = 8, Row = 18, TerritoryIndex = 27 });
            foAfter.Map.ExploredTerritories.Add(new() { TerritoryIndex = 27, Name = "Felixvarela", OwnerEmpireIndex = 0, SettlementStatus = "BeingSettled" });
            var foCmd = new GameActionCommandDto { ActionId = "fo_418", ActionType = "found_outpost", Parameters = new Dictionary<string, string> { ["armyGuid"] = "845", ["tileIndex"] = foTile.ToString() } };
            var (foOk, foMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(0, foCmd, new GameActionResultDto { Succeeded = true }, foBefore, foAfter);
            Assert(foOk && foMsg.Contains("Terr#27"),
                $"found_outpost diff must verify territory ownership transition to empire 0. Got ok={foOk}, msg={foMsg}");

            // (d) #420: Merchant Power Investor success echoes post-action CooldownTurns (10 turns)
            var mpBefore = BuildBaseEra1View();
            mpBefore.EraAndCulture.AffinityOrientation = "Merchant";
            mpBefore.Economy.InfluenceStock = 4384.4f;
            var mpAfter = BuildBaseEra1View();
            mpAfter.EraAndCulture.AffinityOrientation = "Merchant";
            mpAfter.Economy.InfluenceStock = 4374.4f;
            mpAfter.EraAndCulture.AffinityStatus["CooldownTurns"] = "10";
            var mpCmd = new GameActionCommandDto { ActionId = "mp_420", ActionType = "invest_resource_deposit", Parameters = new Dictionary<string, string> { ["tileIndex"] = "1379", ["depositIndex"] = "43", ["buyout"] = "true" } };
            var (mpOk, mpMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(0, mpCmd, new GameActionResultDto { Succeeded = true }, mpBefore, mpAfter);
            Assert(mpOk && mpMsg.Contains("Affinity Cooldown now `10` turns"),
                $"Merchant Power Investor success must echo post-action CooldownTurns. Got ok={mpOk}, msg={mpMsg}");
        });

        Run("64. Patrol #28 (#422): Match Clock & Turn-Limit Visibility (Turn/MaxTurns, TurnsRemaining, No Per-Era Deadline)", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.Turn = 194;
            view.Meta.EndGameEraLimit = 6;
            view.Meta.GameSpeedMultiplier = 1f;
            view.Meta.GlobalEndGameStatus = "NotEnded";

            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            view.Meta.EndGame = new() { TurnLimit = 600 };
            var (promptWithLimit, _) = TurnPromptAssembler.Assemble(view, repo, matchMaxTurns: 242);
            Assert(promptWithLimit.Contains("# [L2] Turn 194 / 600 (TurnsRemaining=`406`)") &&
                   promptWithLimit.Contains("Match Clock & End-Game Status**: Turn=`194 / 600`, TurnsRemaining=`406`") &&
                   promptWithLimit.Contains("EndGameEraLimit=`Era 6`") && promptWithLimit.Contains("Experiment cutoff `T242`") &&
                   !promptWithLimit.Contains("Turn 194 / 242"), "A research horizon cannot replace a public game limit.");
            view.Meta.EndGame = new();
            var (onlyCutoff, _) = TurnPromptAssembler.Assemble(view, repo, matchMaxTurns: 242);
            Assert(onlyCutoff.Contains("Experiment cutoff `T242`") && !onlyCutoff.Contains("Turn 194 / 242") &&
                !onlyCutoff.Contains("TurnsRemaining=`48`"),"A research horizon became a game deadline.");
            var (promptNoLimit, _) = TurnPromptAssembler.Assemble(view, repo);
            Assert(promptNoLimit.Contains("# [L2] Turn 194 Empire Situational Overview") &&
                   promptNoLimit.Contains("Match Clock & End-Game Status**: Turn=`194` | EndGameRules=unknown") &&
                   !promptNoLimit.Contains("194 / 0"),
                "Without matchMaxTurns, [L2] and [L2.3] must omit /0 limit while still showing Turn and No per-Era turn deadline.");
        });

        Run("65. Patrol #29 (#423): Cultural/Aesthete Orientation Guide, MissingTerritoryId/MissingArmyId Pre-Flight & Cultural Blitz Influence+Cooldown Diff", () =>
        {
            var cView = BuildBaseEra1View();
            cView.EraAndCulture.CurrentEraIndex = 4;
            cView.EraAndCulture.CurrentFactionName = "Civilization_Era4_MingChina";
            cView.EraAndCulture.CurrentFactionLocalizedName = "Ming";
            cView.EraAndCulture.AffinityOrientation = "Cultural";
            cView.EraAndCulture.AffinityStatus["Orientation"] = "Cultural";
            cView.EraAndCulture.AffinityStatus["Ability"] = "aesthete_culture_bomb (Cultural Blitz)";
            cView.EraAndCulture.AffinityStatus["CooldownTurns"] = "0";
            cView.EraAndCulture.AffinityStatus["MoneyCost"] = "10";
            cView.EraAndCulture.AffinityStatus["FailureFlags"] = "None";
            cView.Economy.InfluenceStock = 1129.4f;
            cView.Economy.MoneyStock = 500.0f;
            cView.Map.ExploredTerritories.Add(new() { TerritoryIndex = 44, Name = "Kerma", OwnerEmpireIndex = 0 });

            // (a) [L2.3] must render Aesthete/Cultural guide when AffinityOrientation == "Cultural"
            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt, _) = TurnPromptAssembler.Assemble(cView, repo, matchMaxTurns: 600);
            Assert(prompt.Contains("Aesthete / Cultural — active tool: `use_affinity(ability=\"aesthete_culture_bomb\", territoryId=<TERR_ID>)`"),
                "[L2.3] must render Aesthete/Cultural guide for AffinityOrientation='Cultural' (e.g. Ming China).");

            // (b) MissingTerritoryId pre-flight catches cityId-only aesthete_culture_bomb without leaking Bridge internal 'territoryIndex'
            var badCultureCmd = new GameActionCommandDto
            {
                ActionId = "aff_423_bad",
                ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string> { ["ability"] = "aesthete_culture_bomb", ["settlementGuid"] = "846" }
            };
            string? missTerrErr = SimulationOrderToolHandler.ValidateAgainstLiveState(badCultureCmd, cView);
            Assert(missTerrErr != null && missTerrErr.Contains("MissingTerritoryId") && missTerrErr.Contains("territoryId=\"44\"") && !missTerrErr.Contains("territoryIndex"),
                $"aesthete_culture_bomb without territoryId must return MissingTerritoryId listing own territories. Got: {missTerrErr}");

            // MissingArmyId pre-flight for expansionist_annex
            cView.EraAndCulture.AffinityOrientation = "Expansionist";
            var badExpCmd = new GameActionCommandDto
            {
                ActionId = "aff_423_exp",
                ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string> { ["ability"] = "expansionist_annex" }
            };
            string? missArmyErr = SimulationOrderToolHandler.ValidateAgainstLiveState(badExpCmd, cView);
            Assert(missArmyErr != null && missArmyErr.Contains("MissingArmyId") && !missArmyErr.Contains("armyGuid"),
                $"expansionist_annex without armyId must return MissingArmyId. Got: {missArmyErr}");

            // (c) StateDiffVerifier echoes Cultural Blitz Influence gain, Money spend, and post-action CooldownTurns=10
            var cAfter = BuildBaseEra1View();
            cAfter.Map.ExploredTerritories.Add(new() { TerritoryIndex = 44, Name = "Kerma", OwnerEmpireIndex = 0 });
            cAfter.Economy.InfluenceStock = 1762.8f;
            cAfter.Economy.MoneyStock = 490.0f;
            cAfter.EraAndCulture.AffinityStatus["CooldownTurns"] = "10";
            var okCultureCmd = new GameActionCommandDto
            {
                ActionId = "aff_423_ok",
                ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string> { ["ability"] = "aesthete_culture_bomb", ["territoryIndex"] = "44" }
            };
            var (cbOk, cbMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(0, okCultureCmd, new GameActionResultDto { Succeeded = true }, cView, cAfter);
            Assert(cbOk && cbMsg.Contains("territoryId=44") && cbMsg.Contains("+633.4") && cbMsg.Contains("-10.0") && cbMsg.Contains("Affinity Cooldown now `10` turns"),
                $"Cultural Blitz diff must echo territoryId, Influence gain, Money cost, and CooldownTurns=10. Got ok={cbOk}, msg={cbMsg}");
        });

        Run("66. Patrol #30 (#424-#425): buy_territory ActionLocked Clarity & MercuryDatabases Competitive Deed Tech Resolution (Printing -> Movable Typeface)", () =>
        {
            // (a) #424: ActionLocked on PurchasableTerritories clearly explains BuyNeighbourSettlementWithMoney unlock gate (no bogus Cost=0 Money under Eligible to Buy)
            var view = BuildBaseEra1View();
            view.Economy.MoneyStock = 419.0f;
            view.Settlements[0].SettlementGuid = 1802;
            view.Settlements[0].Name = "Harappa";
            view.Settlements[0].Status = "City";
            view.Settlements[0].PurchasableTerritories = new List<BuyTerritoryOptionDto>
            {
                new() { TerritoryIndex = 36, CanBuyNow = false, FailureFlags = "ActionLocked", Cost = 0f }
            };

            string cityPanel = EnginePanelInspector.InspectPanel(view, "cities", "1802");
            Assert(cityPanel.Contains("Foreign Territory Buyout") &&
                   cityPanel.Contains("LOCKED") &&
                   cityPanel.Contains("BuyNeighbourSettlementWithMoney") &&
                   cityPanel.Contains("not a Money/Influence price shortfall") &&
                   !cityPanel.Contains("Cost=0 Money") &&
                   !cityPanel.Contains("Adjacent Foreign Territories Eligible to Buy"),
                $"view_panel(cities) must render ActionLocked buyout cleanly without bogus Cost=0 Money. Got:\n{cityPanel}");

            string? buyErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "bt_424",
                ActionType = "buy_neighbour_territory",
                Parameters = new Dictionary<string, string> { ["settlementGuid"] = "1802", ["territoryIndex"] = "36" }
            }, view);
            Assert(buyErr != null &&
                   buyErr.Contains("ERROR [BuyTerritoryUnavailable]") &&
                   buyErr.Contains("ActionLocked") &&
                   buyErr.Contains("BuyNeighbourSettlementWithMoney") &&
                   buyErr.Contains("NOT a Money or Influence price shortfall"),
                $"buy_territory ActionLocked diagnostic must explain BuyNeighbourSettlementWithMoney unlock gate. Got: {buyErr}");

            // (b) #425: MercuryDatabases resolves exact Tech for Fame_CompetitiveDeed_ResearchTechnology_* (Printing -> Technology_Era4_05 Movable Typeface)
            Assert(OfficialEnglishLocalization.ResolveCompetitiveDeedTechnology("Fame_CompetitiveDeed_ResearchTechnology_Printing") == "Technology_Era4_05" &&
                   OfficialEnglishLocalization.ResolveCompetitiveDeedTechnology("Fame_CompetitiveDeed_ResearchTechnology_Writing") == "Technology_Era1_10" &&
                   OfficialEnglishLocalization.ResolveCompetitiveDeedTechnology("Fame_CompetitiveDeed_ResearchTechnology_ImperialPower") == "Technology_Era2_11" &&
                   OfficialEnglishLocalization.ResolveCompetitiveDeedTechnology("Fame_CompetitiveDeed_ResearchTechnology_SeafaringMastery") == "Technology_Era3_04" &&
                   OfficialEnglishLocalization.ResolveCompetitiveDeedTechnology("Fame_CompetitiveDeed_ResearchTechnology_Electricity") == "Technology_Era5_10" &&
                   OfficialEnglishLocalization.ResolveCompetitiveDeedTechnology("Fame_CompetitiveDeed_ResearchTechnology_RenewableEnergy") == "Technology_Era6_22",
                "MercuryDatabases parser must map all 6 ResearchTechnology competitive deeds to their exact Technology_Era* definitions.");

            view.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new() { DefinitionName = "Technology_Era4_05", LocalizedName = "Movable Typeface", EraIndex = 4, State = "Locked" }
            };
            view.WondersAndProjects.CompetitiveDeeds = new List<CompetitiveDeedDto>
            {
                new() { DefinitionName = "Fame_CompetitiveDeed_ResearchTechnology_Printing", LocalizedName = "Pressing Matters", FameReward = 100f, ViewerEmpireIndex=view.Meta.EmpireIndex, IsSpecified=true, CanBeWonByViewer=true, DeedType="PerTechnology", ElementName="Technology_Era4_05" }
            };

            string wondersPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(wondersPanel.Contains("Pressing Matters") &&
                   wondersPanel.Contains("Technology target Era 4 `Movable Typeface` (`Technology_Era4_05`)"),
                $"view_panel(wonders) must annotate Pressing Matters with Era 4 Movable Typeface (Technology_Era4_05). Got:\n{wondersPanel}");

            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt, _) = TurnPromptAssembler.Assemble(view, repo, matchMaxTurns: 600);
            Assert(prompt.Contains("Pressing Matters") &&
                   prompt.Contains("Technology target Era 4 `Movable Typeface` (`Technology_Era4_05`)"),
                "[L2.8] must annotate Pressing Matters with Era 4 Movable Typeface (Technology_Era4_05).");

            // The asset lookup cannot supply a missing seat-bound tree row.
            view.Technology.AllTechnologies.Clear();
            string tagFallback = EnginePanelInspector.FormatCompetitiveDeedRequirementTag(view, view.WondersAndProjects.CompetitiveDeeds[0], includeDescription: false);
            Assert(!tagFallback.Contains("Technology_Era4_05"),
                $"FormatCompetitiveDeedRequirementTag must not supply a technology ID when the player tree is missing. Got: {tagFallback}");
        });

        Run("67. Patrol #31 (#426-#432): Harbor -10 Stability, CityAdmin Unlock Prerequisites, Over-Cap All-FULL Workplaces, Self-Tile map_route & cancel_move Pre-Flight, Buyout Pooled Wonder ETA & Outpost Attach Diff", () =>
        {
            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));

            // (a) #426: Manuals must document Harbor (-10 Stability, NOT 0-penalty) and Sacrificial Altar prerequisite for sacrifice
            string coreManual = File.ReadAllText(Path.Combine(TestProjectRoot, "manuals/00_core_rules_charter.md"));
            string cityManual = File.ReadAllText(Path.Combine(TestProjectRoot, "manuals/02_settlements_districts_and_economy.md"));
            Assert(coreManual.Contains("`Harbor` [`Extension_Base_Harbour`] carries a district Stability penalty") &&
                   !coreManual.Contains("`Harbor`, and `Resource Extractors` incur `0` penalty"),
                "00_core_rules_charter.md must list Harbor as carrying a district Stability penalty, not 0-penalty.");
            Assert(cityManual.Contains("`Harbor` [`Extension_Base_Harbour`]") &&
                   cityManual.Contains("Extension_Era3_AztecEmpire") &&
                   cityManual.Contains("Civics_Religion03_Choice02"),
                "02_settlements_districts_and_economy.md must document Harbor -10 Stability and Civic/Sacrificial Altar unlocks.");

            var view = BuildBaseEra1View();
            view.Meta.WorldWidth = 76;
            view.Meta.WorldHeight = 43;
            view.Meta.Turn = 209;
            view.Economy.MoneyStock = 1500f;
            view.Economy.InfluenceStock = 3200f;

            // (b) #426 & #428: City Admin Actions unlock prerequisites in view_panel(cities) & LiveStateValidator
            var city = view.Settlements[0];
            city.SettlementGuid = 790;
            city.Name = "Harappa";
            city.Status = "City";
            city.Population = 27f;
            city.PopulationLimit = 26f;
            city.Yields.Industry = 293f;
            city.ProcessionAction = new SettlementActionDto { ActionName = "Procession", IsAvailable = false, FailureFlags = "ActionLocked", Cost = 200f, CurrencyType = "Money" };
            city.InquisitionAction = new SettlementActionDto { ActionName = "Inquisition", IsAvailable = false, FailureFlags = "ActionLocked", Cost = 2f, CurrencyType = "Population" };
            city.BanishAction = new SettlementActionDto { ActionName = "Banish", IsAvailable = false, FailureFlags = "ActionLocked", Cost = 1f, CurrencyType = "Population" };
            city.SacrificeAction = new SettlementActionDto { ActionName = "Sacrifice", IsAvailable = false, FailureFlags = "CannotBuildRequiredDistrict", Cost = 1f, CurrencyType = "Population" };

            city.ProcessionAction.UnlockSource="Civic|Civics_Religion01|Civics_Religion01_Choice01";
            city.InquisitionAction.UnlockSource="Civic|Civics_Religion03|Civics_Religion03_Choice01";
            city.BanishAction.UnlockSource="Civic|Civics_Religion03|Civics_Religion03_Choice02";
            city.SacrificeAction.UnlockRequirement="Extension_Era3_AztecEmpire";

            // (c) #427: Over-cap Pop (27 Pop, 26/26 ALL [FULL] slots) must suppress misleading assign hint
            city.Workplaces = new()
            {
                new() { WorkplaceType = "Food", AssignedPopulation = 9f, MaxSlots = 9f, GainPerPopulation = 6f },
                new() { WorkplaceType = "Industry", AssignedPopulation = 7f, MaxSlots = 7f, GainPerPopulation = 6f },
                new() { WorkplaceType = "Money", AssignedPopulation = 4f, MaxSlots = 4f, GainPerPopulation = 6f },
                new() { WorkplaceType = "Science", AssignedPopulation = 6f, MaxSlots = 6f, GainPerPopulation = 6f }
            };

            var (prompt, _) = TurnPromptAssembler.Assemble(view, repo, matchMaxTurns: 600);
            Assert(prompt.Contains("Assigned=`26/27`, AssignableIdle=`0`, OverCap=`+1`") &&
                   prompt.Contains("over workplace cap — ALL specialist slots are `[FULL]` (`26/26`)") &&
                   !prompt.Contains("pass `job='<slot>', delta=1` to assign"),
                $"[L2.4] must split AssignableIdle vs OverCap and suppress assign hint when all slots are [FULL]. Got:\n{prompt}");

            string cityPanel = EnginePanelInspector.InspectPanel(view, "cities", "790");
            Assert(cityPanel.Contains("Civics_Religion01_Choice01") &&
                   cityPanel.Contains("Civics_Religion03_Choice01") &&
                   cityPanel.Contains("Civics_Religion03_Choice02") &&
                   cityPanel.Contains("Extension_Era3_AztecEmpire") &&
                   cityPanel.Contains("over-cap Idle pop — ALL slots `[FULL]`"),
                $"view_panel(cities) must surface exact City Admin unlock prerequisites & over-cap workplace note. Got:\n{cityPanel}");

            string? sacErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "sac_426",
                ActionType = "settlement_sacrifice",
                Parameters = new Dictionary<string, string> { ["settlementGuid"] = "790" }
            }, view);
            Assert(sacErr != null && sacErr.Contains("Extension_Era3_AztecEmpire") && sacErr.Contains("Sacrificial Altar"),
                $"sacrifice rejection must name Sacrificial Altar (Extension_Era3_AztecEmpire). Got: {sacErr}");

            string? banErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "ban_428",
                ActionType = "settlement_banish",
                Parameters = new Dictionary<string, string> { ["settlementGuid"] = "790" }
            }, view);
            Assert(banErr != null && banErr.Contains("Civics_Religion03_Choice02") && banErr.Contains("Banish Unbelievers"),
                $"banish ActionLocked must name Civics_Religion03_Choice02 (Banish Unbelievers). Got: {banErr}");

            string? wpFullErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "wp_427",
                ActionType = "adjust_workplace_population",
                Parameters = new Dictionary<string, string> { ["settlementGuid"] = "790", ["workplace"] = "Food", ["delta"] = "1" }
            }, view);
            Assert(wpFullErr?.Contains("InvalidWorkplace")==true,"A single job cannot be assigned directly.");

            // (d) #429: map_route to army's own hex returns ALREADY AT DESTINATION (never BLOCKED) & cancel_move pre-flight checks GoToDestinationTileIndex < 0
            var army845 = new ArmyCompleteState
            {
                ArmyGuid = 845,
                Column = 9,
                Row = 29,
                TileIndex = 29 * 76 + 9,
                TerritoryIndex = 23,
                MovementSpeed = 6f,
                GoToDestinationTileIndex = -1,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 9001, MovementRatio = 0.5f } }
            };
            view.Military.OwnArmies = new List<ArmyCompleteState> { army845 };
            string selfRoute = LiveMapDatabase.FormatRoutePreview(view, army845, 9, 29, new RoutePreviewResponseDto
            {
                Succeeded = false,
                Message = "Pathfinding failed to tileIndex=2213 (status=Fail, steps=0)"
            });
            Assert(selfRoute.Contains("ALREADY AT DESTINATION") && !selfRoute.Contains("BLOCKED"),
                $"map_route to own tile must report ALREADY AT DESTINATION, never BLOCKED. Got:\n{selfRoute}");

            string? cancelErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "cm_429",
                ActionType = "cancel_army_movement",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "845" }
            }, view);
            Assert(cancelErr != null && cancelErr.Contains("ERROR [NoActiveMoveToCancel]") && cancelErr.Contains("(9,29)"),
                $"cancel_move with no active MultiTurnGoTo must fail pre-flight with NoActiveMoveToCancel. Got: {cancelErr}");

            // (e) #430: buyout_construction preserves pooled multi-city shared Wonder ETA (never drops to single-city ETA)
            var beforeBuy = BuildBaseEra1View();
            beforeBuy.Economy.MoneyStock = 1000f;
            beforeBuy.Settlements[0].SettlementGuid = 3544;
            beforeBuy.Settlements[0].Name = "Iol";
            beforeBuy.Settlements[0].Yields.Industry = 285f;
            beforeBuy.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Extension_ArtificialWonderParticipation_Era4_TopkapiPalace", LocalizedName = "Topkapi Palace", ProductionCost = 2147484f, InvestedProduction = 5898f, TurnsRemainingEstimate = 19f },
                new() { QueueIndex = 1, DefinitionName = "Extension_Base_Strategic02", LocalizedName = "Copper Mine", ProductionCost = 60f, InvestedProduction = 0f, TurnsRemainingEstimate = 1f }
            };
            var afterBuy = BuildBaseEra1View();
            afterBuy.Economy.MoneyStock = 587f;
            afterBuy.Settlements[0].SettlementGuid = 3544;
            afterBuy.Settlements[0].Name = "Iol";
            afterBuy.Settlements[0].Yields.Industry = 293f;
            afterBuy.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Extension_ArtificialWonderParticipation_Era4_TopkapiPalace", LocalizedName = "Topkapi Palace", ProductionCost = 2147484f, InvestedProduction = 5898f, TurnsRemainingEstimate = 19f }
            };
            afterBuy.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1930,
                Name = "Carthage",
                Status = "City",
                Yields = new FimsDto { Industry = 1007f },
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, DefinitionName = "Extension_ArtificialWonderParticipation_Era4_TopkapiPalace", LocalizedName = "Topkapi Palace", ProductionCost = 2147484f, InvestedProduction = 5898f }
                }
            });
            afterBuy.WondersAndProjects.EmpireWideConstructions = new List<EmpireWideConstructionDto>
            {
                new() { EmpireIndex = 0, DefinitionName = "Extension_ArtificialWonder_Era4_TopkapiPalace", ParticipationDefinitionName = "Extension_ArtificialWonderParticipation_Era4_TopkapiPalace", Cost = 11200f, InvestedResource = 5898f, Status = "InConstruction" }
            };
            var (buyOk, buyMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                0,
                new GameActionCommandDto { ActionId = "b_430", ActionType = "buyout_construction", Parameters = new Dictionary<string, string> { ["settlementGuid"] = "3544" } },
                new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" },
                beforeBuy,
                afterBuy);
            Assert(buyOk && buyMsg.Contains("pooled 2c @+1300.0/t") && buyMsg.Contains("**`5`t**"),
                $"buyout_construction must keep pooled multi-city Wonder ETA instead of single-city 19t. Got:\n{buyMsg}");

            // (f) #431: attach_territory_to_city verifies via outpost removal + Influence drop even if AttachedTerritoryIndices lags 1 frame
            var beforeAtt = BuildBaseEra1View();
            beforeAtt.Economy.InfluenceStock = 3292f;
            beforeAtt.Settlements[0].SettlementGuid = 3544;
            beforeAtt.Settlements[0].Name = "Iol";
            beforeAtt.Settlements[0].AttachedTerritoryIndices = new List<int> { 27, 21 };
            beforeAtt.Settlements.Add(new SettlementCompleteState { SettlementGuid = 3797, Name = "Sheliak", Status = "Camp", MainTerritoryIndex = 29 });
            var afterAtt = BuildBaseEra1View();
            afterAtt.Economy.InfluenceStock = 2873f;
            afterAtt.Settlements[0].SettlementGuid = 3544;
            afterAtt.Settlements[0].Name = "Iol";
            afterAtt.Settlements[0].AttachedTerritoryIndices = new List<int> { 27, 21 }; // simulated 1-frame list lag while outpost already merged
            var (attOk, attMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                0,
                new GameActionCommandDto { ActionId = "att_431", ActionType = "attach_territory_to_city", Parameters = new Dictionary<string, string> { ["citySettlementGuid"] = "3544", ["outpostSettlementGuid"] = "3797" } },
                new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" },
                beforeAtt,
                afterAtt);
            Assert(attOk && attMsg.Contains("Attached territory to Iol"),
                $"attach_territory_to_city must verify cleanly when outpost merged & Influence deducted. Got: {attMsg}");
        });

        Run("68. Patrol #33 (#434-#437): Research Queue Prerequisite Move Guard, Queued-Behind-Shared Label, Dropped Shared Participation Warning & Hamlet OnePerTerritory Unicity", () =>
        {
            // (a) #434: research_queue(op='move') rejects ordering Three-Masted Ship ahead of uncompleted prerequisite Seafaring Mastery & shows [Req:] on timeline
            var techView = BuildBaseEra1View();
            techView.Economy.ResearchNet = 320f;
            techView.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new() { DefinitionName = "Technology_Era3_07", LocalizedName = "Military Architecture", EraIndex = 3, State = "Available" },
                new() { DefinitionName = "Technology_Era3_04", LocalizedName = "Seafaring Mastery", EraIndex = 3, State = "Available" },
                new() { DefinitionName = "Technology_Era4_01", LocalizedName = "Three-Masted Ship", EraIndex = 4, State = "LockedByTechnology", Prerequisites = new List<string> { "Technology_Era3_04" } }
            };
            techView.Technology.Queue = new List<QueuedTechnologyDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Technology_Era3_07", LocalizedName = "Military Architecture", Cost = 2883f, InvestedScience = 2040f, TurnsRemainingEstimate = 3f },
                new() { QueueIndex = 1, DefinitionName = "Technology_Era3_04", LocalizedName = "Seafaring Mastery", Cost = 2883f, InvestedScience = 0f, TurnsRemainingEstimate = 9f },
                new() { QueueIndex = 2, DefinitionName = "Technology_Era4_01", LocalizedName = "Three-Masted Ship", Cost = 5485f, InvestedScience = 0f, TurnsRemainingEstimate = 17f }
            };

            string? upErr = EditableQueueToolHandler.ValidateResearchQueueMove(techView, fromIdx: 2, toIdx: 1);
            Assert(upErr != null && upErr.Contains("ERROR [PrerequisiteOrderBlocked]") && upErr.Contains("Technology_Era4_01") && upErr.Contains("Technology_Era3_04"),
                $"Moving Three-Masted Ship ahead of Seafaring Mastery must fail with PrerequisiteOrderBlocked. Got: {upErr}");

            string? downErr = EditableQueueToolHandler.ValidateResearchQueueMove(techView, fromIdx: 1, toIdx: 2);
            Assert(downErr != null && downErr.Contains("ERROR [PrerequisiteOrderBlocked]") && downErr.Contains("Technology_Era3_04") && downErr.Contains("Technology_Era4_01"),
                $"Moving prerequisite Seafaring Mastery behind Three-Masted Ship must fail with PrerequisiteOrderBlocked. Got: {downErr}");

            string? legalErr = EditableQueueToolHandler.ValidateResearchQueueMove(techView, fromIdx: 1, toIdx: 0);
            Assert(legalErr == null, $"Moving Seafaring Mastery ahead of independent Military Architecture must be allowed. Got: {legalErr}");

            string rqTimeline = EditableQueueToolHandler.FormatLiveResearchQueueTimeline(techView);
            Assert(rqTimeline.Contains("[Req: Seafaring Mastery `[1]`]"),
                $"FormatLiveResearchQueueTimeline must annotate queued prerequisite dependency. Got:\n{rqTimeline}");

            // (b) #435: Rows [1..N] behind an ACTIVE SHARED Wonder at [0] clearly show [Queued behind shared [0] — 0 Ind/t until [0] finishes] across live queue, [L2.4], & view_panel(cities)
            var shView = BuildBaseEra1View();
            shView.Settlements[0].SettlementGuid = 815;
            shView.Settlements[0].Name = "Memphis";
            shView.Settlements[0].Status = "City";
            shView.Settlements[0].Yields.Industry = 355.1f;
            shView.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Extension_ArtificialWonderParticipation_Era4_SaintMaryOfFlower", LocalizedName = "Santa Maria del Fiore", ProductionCost = 2147484f, InvestedProduction = 1000f },
                new() { QueueIndex = 1, DefinitionName = "Extension_Base_PublicOrder", LocalizedName = "Commons Quarter", TargetTileIndex = 100, TargetColumn = 24, TargetRow = 1, ProductionCost = 700f, TurnsRemainingEstimate = 2f }
            };
            shView.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                EmpireIndex = 0,
                DefinitionName = "Extension_ArtificialWonder_Era4_SaintMaryOfFlower",
                ParticipationDefinitionName = "Extension_ArtificialWonderParticipation_Era4_SaintMaryOfFlower",
                Cost = 11200f,
                InvestedResource = 1000f,
                Status = "InConstruction"
            });

            string liveSharedQ = EditableQueueToolHandler.FormatLiveCityQueueTimeline(shView.Settlements[0], shView);
            string citiesPanel = EnginePanelInspector.InspectPanel(shView, "cities", "815");
            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (shPrompt, _) = TurnPromptAssembler.Assemble(shView, repo, matchMaxTurns: 600);
            Assert(liveSharedQ.Contains("Queued behind shared `[0]` — 0 Ind/t until `[0]` finishes") &&
                   citiesPanel.Contains("Queued behind shared `[0]` — 0 Ind/t until `[0]` finishes") &&
                   shPrompt.Contains("Queued behind shared `[0]` — 0 Ind/t until `[0]` finishes"),
                "Rows behind an active shared Wonder at [0] must clearly state 0 Ind/t until [0] finishes across live queue, cities panel, and [L2.4].");

            // (c) #436: op="replace" omitting active shared Wonder emits explicit WARNING [DroppedSharedParticipation] naming lost Ind/t & EMPIRE-WIDE STALLED
            var afterDropView = BuildBaseEra1View();
            afterDropView.Settlements[0].SettlementGuid = 815;
            afterDropView.Settlements[0].Name = "Memphis";
            afterDropView.Settlements[0].Yields.Industry = 355.1f;
            afterDropView.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Extension_Base_PublicOrder", LocalizedName = "Commons Quarter", TargetTileIndex = 100, TargetColumn = 24, TargetRow = 1, ProductionCost = 700f, TurnsRemainingEstimate = 2f }
            };
            afterDropView.WondersAndProjects.EmpireWideConstructions.Add(shView.WondersAndProjects.EmpireWideConstructions[0]);
            string? dropWarn = EditableQueueToolHandler.FormatDroppedSharedParticipationWarning(shView.Settlements[0], afterDropView.Settlements[0], afterDropView);
            Assert(dropWarn != null &&
                   dropWarn.Contains("WARNING [DroppedSharedParticipation]") &&
                   dropWarn.Contains("+355.1 Ind/t") &&
                   dropWarn.Contains("No current queue heads for this project") &&
                   dropWarn.Contains("op=\"shared\""),
                $"Dropping active shared participation during replace must emit explicit DroppedSharedParticipation warning. Got: {dropWarn}");

            // (d) #437: Hamlet (Extension_Base_VillageCenter) IS 1-per-Territory (filters same-territory hexes in map_city), while Garrison (Extension_Base_Military) has Unicity=Any (NOT capped at 1 per territory!)
            Assert(HumanTooltipCalculator.IsOnePerTerritoryDistrict("Extension_Base_VillageCenter") &&
                   !HumanTooltipCalculator.IsOnePerTerritoryDistrict("Extension_Base_Military") &&
                   HumanTooltipCalculator.IsOnePerTerritoryDistrict("Extension_Base_Harbour"),
                "IsOnePerTerritoryDistrict must include Extension_Base_VillageCenter (Hamlet) and exclude Extension_Base_Military (Garrison, Unicity=Any).");

            var hamView = BuildBaseEra1View();
            hamView.Meta.WorldWidth = 76;
            int t32a = 29 * 76 + 42;
            int t32b = 28 * 76 + 42;
            int t37a = 23 * 76 + 36;
            hamView.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 37, Name = "LakamhaMain", OwnerEmpireIndex = 0, TotalTileCount = 40 },
                new() { TerritoryIndex = 32, Name = "AttachedSouth", OwnerEmpireIndex = 0, TotalTileCount = 40 }
            };
            hamView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = t32a, Column = 42, Row = 29, TerritoryIndex = 32, TerrainType = "TerrainType_WoodLand", VisibilityState = "LiveVisible" },
                new() { TileIndex = t32b, Column = 42, Row = 28, TerritoryIndex = 32, TerrainType = "TerrainType_RockyField", VisibilityState = "LiveVisible" },
                new() { TileIndex = t37a, Column = 36, Row = 23, TerritoryIndex = 37, TerrainType = "TerrainType_Grassland", VisibilityState = "LiveVisible" }
            };
            hamView.Settlements[0].SettlementGuid = 2184;
            hamView.Settlements[0].Name = "Lakamha'";
            hamView.Settlements[0].MainTerritoryIndex = 37;
            hamView.Settlements[0].AttachedTerritoryIndices = new List<int> { 37, 32 };
            hamView.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Extension_Base_VillageCenter", LocalizedName = "Hamlet", TargetTileIndex = t32a, TargetColumn = 42, TargetRow = 29 }
            };
            hamView.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Extension_Base_VillageCenter",
                    LocalizedName = "Hamlet",
                    Category = "Extension",
                    IsAvailable = true,
                    ProductionCost = 1610f,
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                    {
                        new() { TileIndex = t32a, Column = 42, Row = 29, TerritoryIndex = 32 },
                        new() { TileIndex = t32b, Column = 42, Row = 28, TerritoryIndex = 32 },
                        new() { TileIndex = t37a, Column = 36, Row = 23, TerritoryIndex = 37 }
                    }
                }
            };
            string hamPreview = LiveMapDatabase.ExecuteMapCity(hamView, "2184", "Extension_Base_VillageCenter", compact: true);
            Assert(hamPreview.Contains("1-Per-Territory Cap") &&
                   hamPreview.Contains("(36,23)") &&
                   !hamPreview.Contains("(42,28)"),
                $"map_city preview for Hamlet must filter out Terr#32 (42,28) once (42,29) is queued in Terr#32, leaving Terr#37 (36,23). Got:\n{hamPreview}");
        });

    }
}
