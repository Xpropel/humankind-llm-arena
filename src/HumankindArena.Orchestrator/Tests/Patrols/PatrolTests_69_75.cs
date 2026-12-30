using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPatrolTests_69_75(Action<string, Action> Run)
    {
        Run("69. Patrol #34 (#438-#441): Zero-Selectable-Tech Empty Queue Parity, Mid-Turn ERA EVOLUTION UNLOCKED Banner & Affinity CooldownRemaining Clarity", () =>
        {
            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));

            // (a) #438 & #441: When all Era 1..3 techs are completed and Era 4 is era-locked (0 researchable techs), [L2.5] suppresses MANDATORY SELECTION REQUIRED
            var maxedTechView = BuildBaseEra1View();
            maxedTechView.EraAndCulture.CurrentEraIndex = 3;
            maxedTechView.EraAndCulture.AffinityOrientation = "Merchant";
            maxedTechView.EraAndCulture.AffinityStatus = new Dictionary<string, string>
            {
                ["Orientation"] = "Merchant",
                ["Ability"] = "merchant_power_investor (Power Investor)",
                ["CooldownTurns"] = "2",
                ["InfluenceCost"] = "0",
                ["FailureFlags"] = "ActionNotReady"
            };
            maxedTechView.Technology.CompletedCount = 34;
            maxedTechView.Technology.Queue.Clear();
            maxedTechView.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new() { DefinitionName = "Technology_Era3_10", LocalizedName = "Furnace Steel", EraIndex = 3, State = "Completed" },
                new() { DefinitionName = "Technology_Era4_01", LocalizedName = "Three-Masted Ship", EraIndex = 4, State = "LockedByEra" }
            };

            var (pMax, _) = TurnPromptAssembler.Assemble(maxedTechView, repo, matchMaxTurns: 600);
            Assert(pMax.Contains("No selectable technologies in Era 3; end_turn is NOT blocked") &&
                   !pMax.Contains("Active Research Queue (`+0.0` Sci/t)**: `[EMPTY — MANDATORY SELECTION REQUIRED BEFORE end_turn]`") &&
                   !pMax.Contains("MANDATORY SELECTION REQUIRED BEFORE end_turn]`\r\n- All currently unlocked technologies") &&
                   !pMax.Contains("MANDATORY SELECTION REQUIRED BEFORE end_turn]`\n- All currently unlocked technologies"),
                $"[L2.5] must NOT display MANDATORY SELECTION REQUIRED when 0 selectable technologies exist. Got:\n{pMax}");

            // (b) #440: AffinityStatus CooldownTurns=2 renders unambiguously as CooldownRemaining=`2 turn(s) until ready`
            Assert(pMax.Contains("CooldownRemaining=`2 turn(s) until ready` (CooldownTurns=`2`)"),
                $"[L2.3] must clarify CooldownTurns as remaining turns until ready. Got:\n{pMax}");

            // (c) #439: Mid-turn buyout crossing 6/7 -> 7/7 Era Stars & IsNextEraUnlocked=true emits [ERA EVOLUTION UNLOCKED] announcing advance_era
            var bEra = BuildBaseEra1View();
            bEra.Meta.OwnFame = 3950f;
            bEra.Economy.MoneyStock = 500f;
            bEra.EraAndCulture.CurrentEraIndex = 3;
            bEra.EraAndCulture.EraStarsEarned = 6;
            bEra.EraAndCulture.EraStarsRequired = 7;
            bEra.EraAndCulture.IsNextEraUnlocked = false;
            bEra.Settlements[0].SettlementGuid = 2238;
            bEra.Settlements[0].Name = "Bibracte";
            bEra.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", ProductionCost = 200f }
            };

            var aEra = BuildBaseEra1View();
            aEra.Meta.OwnFame = 4150f;
            aEra.Economy.MoneyStock = 212f;
            aEra.EraAndCulture.CurrentEraIndex = 3;
            aEra.EraAndCulture.EraStarsEarned = 7;
            aEra.EraAndCulture.EraStarsRequired = 7;
            aEra.EraAndCulture.IsNextEraUnlocked = true;
            aEra.EraAndCulture.HasChosenNextFaction = false;
            aEra.Settlements[0].SettlementGuid = 2238;
            aEra.Settlements[0].Name = "Bibracte";
            aEra.Settlements[0].ConstructionQueue.Clear();

            var (eraOk, eraMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                3,
                new GameActionCommandDto { ActionId = "b_439", ActionType = "buyout_construction", Parameters = new Dictionary<string, string> { ["settlementGuid"] = "2238" } },
                new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" },
                bEra,
                aEra);
            Assert(eraOk &&
                   eraMsg.Contains("[ERA EVOLUTION UNLOCKED]") &&
                   eraMsg.Contains("7/7") &&
                   eraMsg.Contains("advance_era") &&
                   eraMsg.Contains("view_panel(tab=\"cultures\")"),
                $"Mid-turn buyout unlocking 7/7 Era Stars must announce [ERA EVOLUTION UNLOCKED] and advance_era mounting. Got:\n{eraMsg}");
        });

        Run("70. Patrol #35 (#442-#444): map_atlas frontiers Direct-Border Filter & AdjacentToOwn, city_queue On-Demand Placement Hydration & Per-Hull Naval CanLostAtSea Rules", () =>
        {
            // (a) #442: map_atlas(scope="frontiers") returns ONLY non-owned territories directly bordering own territories with explicit AdjacentToOwn=[Terr#...]
            var atlasView = BuildBaseEra1View();
            atlasView.Meta.EmpireIndex = 1;
            atlasView.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new()
                {
                    TerritoryIndex = 43, Name = "OwnHome", OwnerEmpireIndex = 1, TotalTileCount = 30, ExploredRatio = 1f, AnyClaimableTile = false,
                    Adjacencies = new() { new() { AdjacentTerritoryIndex = 44, TransitionType = "Land" } }
                },
                new()
                {
                    TerritoryIndex = 44, Name = "BorderUnclaimed", OwnerEmpireIndex = -1, TotalTileCount = 28, ExploredRatio = 0.6f, AnyClaimableTile = true, SettleInfluenceCost = 180f,
                    Adjacencies = new() { new() { AdjacentTerritoryIndex = 43, TransitionType = "Land" } }
                },
                new()
                {
                    TerritoryIndex = 12, Name = "DistantUnclaimed", OwnerEmpireIndex = -1, TotalTileCount = 25, ExploredRatio = 0.4f, AnyClaimableTile = true, SettleInfluenceCost = 220f,
                    Adjacencies = new() { new() { AdjacentTerritoryIndex = 13, TransitionType = "Land" } }
                }
            };
            string frontiersAtlas = LiveMapDatabase.ExecuteMapAtlas(atlasView, "frontiers", null);
            Assert(frontiersAtlas.Contains("Terr#44 `BorderUnclaimed`") &&
                   frontiersAtlas.Contains("AdjacentToOwn=[Terr#43]") && !frontiersAtlas.Contains("Terr#43(Land)") &&
                   !frontiersAtlas.Contains("**Terr#43 `OwnHome`**") &&
                   !frontiersAtlas.Contains("Terr#12 `DistantUnclaimed`"),
                $"map_atlas(scope='frontiers') must filter strictly to direct non-owned neighbors with AdjacentToOwn tag. Got:\n{frontiersAtlas}");

            // (b) #443. Use the same live preview endpoint as map_city and match the exact site.
            string cqSource = File.ReadAllText(Path.Combine(TestProjectRoot, "src/HumankindArena.Orchestrator/Tools/Queues/CityQueueWonderPlacement.cs"));
            Assert(cqSource.Contains("InspectionAndMetaToolHandler.ReadCityPreview(view,city,item,") &&
                   cqSource.Contains("valid.Count(SameSite) != 1"),
                "The queue needs a city-bound placement read and an unambiguous site.");

            // (c) #444: Era 4 Maritime warship (Quadrireme, CanLostAtSea=True) states per-hull Era 1-3 warship risk & Naval Artillery Carrack upgrade;
            //           Era 4 Land army with CanLostAtSea=False (Three-Masted Ship Transport Caravel) reports NO DeepWater LostAtSea hazard!
            var navView = BuildBaseEra1View();
            navView.Meta.WorldWidth = 76;
            navView.EraAndCulture.CurrentEraIndex = 4;
            int deepTile = 15 * 76 + 40;
            navView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = deepTile, Column = 40, Row = 15, TerritoryIndex = 99, IsWater = true, TerrainType = "TerrainType_Ocean", MovementType = "DeepWater", VisibilityState = "LiveVisible" }
            };
            var warship = new ArmyCompleteState
            {
                ArmyGuid = 2788, Column = 67, Row = 2, TileIndex = 2 * 76 + 67,
                SpawnType = "Maritime", IsOnWater = true, CanMoveOnWater = true, CanLostAtSea = true,
                Units = new() { new() { UnitGuid = 2787, DefinitionName = "NavalUnit_Era2_Common_Quadriremes", LocalizedName = "Quadrireme", MovementRatio = 1f } }
            };
            var landArmy = new ArmyCompleteState
            {
                ArmyGuid = 845, Column = 21, Row = 40, TileIndex = 40 * 76 + 21,
                SpawnType = "Land", IsOnWater = true, CanMoveOnWater = true, CanLostAtSea = false,
                Units = new() { new() { UnitGuid = 804, DefinitionName = "LandUnit_Era3_Common_Knights", LocalizedName = "Knights", IsEmbarked = true, MovementRatio = 1f } }
            };
            var deepPreview = new RoutePreviewResponseDto { Succeeded = true, TotalSteps = 1, TurnsRequired = 1, StepTileIndices = new() { deepTile } };

            string warshipRoute = LiveMapDatabase.FormatRoutePreview(navView, warship, 40, 15, deepPreview);
            string warshipTag = EnginePanelInspector.FormatArmySeaRiskTag(warship, navView);
            string landRoute = LiveMapDatabase.FormatRoutePreview(navView, landArmy, 40, 15, deepPreview);
            Assert(warshipRoute.Contains("Current roster reports CanLostAtSea=True") &&
                   !warshipRoute.Contains("Naval Artillery") &&
                   warshipTag.Contains("Current roster reports CanLostAtSea=True") &&
                   !landRoute.Contains("LOST-AT-SEA"),
                $"Warship must report its live CanLostAtSea without assuming a specific tech progression, while CanLostAtSea=False embarked land army has no DeepWater hazard.\nWarshipRoute:\n{warshipRoute}\nWarshipTag:\n{warshipTag}\nLandRoute:\n{landRoute}");

            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt444, _) = TurnPromptAssembler.Assemble(navView, repo, matchMaxTurns: 600);
            Assert(prompt444.Contains("Per-Hull DeepWater `LostAtSea` Rule") &&
                   prompt444.Contains("Naval Artillery") &&
                   prompt444.Contains("`Hamlet` (`Extension_Base_VillageCenter`)"),
                "[L1.3]/[L1.5] must document per-hull CanLostAtSea warship vs embarked land rules and Hamlet 1-per-Territory cap.");
        });

        Run("71. Patrol #36 (#445-#447): ExploredFogged CityQueue Rejection Diagnostic, OtherArtificialWonderInConstruction Clarity & Non-Truncated Bought Trade Licenses", () =>
        {
            // (a) #445. A known fogged target must fail before preview or dispatch.
            var hidden = ExplicitQueueView();
            hidden.Map.ExploredHexTiles.Single().VisibilityState="ExploredFogged";
            var district = hidden.Settlements[0].AvailableConstructions.Single(c=>c.DefinitionName=="Quarter");
            district.VisibilityConstraint="True";
            district.VisibilityStatus="Visible";
            RejectQueueInput(hidden,false,new() { ["cityId"]="791",["op"]="add",["item"]="Quarter",["x"]="1",["y"]="1" },
                "FoggedTileRequiresLiveVision");

            // (b) #446: view_panel(wonders) clarifies OtherArtificialWonderInConstruction means YOUR empire has an active Wonder (still Unclaimed by anyone!)
            var wView = BuildBaseEra1View();
            wView.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto>
            {
                new()
                {
                    DefinitionName = "Extension_ArtificialWonder_Era4_MachuPicchu",
                    LocalizedName = "Machu Picchu",
                    EraIndex = 4,
                    Status = "Unclaimed",
                    ClaimedByEmpireIndex = -1,
                    CanClaimNow = false,
                    ClaimFailureFlags = "OtherArtificialWonderInConstruction"
                }
            };
            string wPanel = EnginePanelInspector.InspectPanel(wView, "wonders", null);
            Assert(wPanel.Contains("Unclaimed — still available to claim once YOUR active Cultural Wonder finishes [`OtherArtificialWonderInConstruction`]") &&
                   wPanel.Contains("still unclaimed by anyone"),
                $"view_panel(wonders) must clarify OtherArtificialWonderInConstruction means YOUR own empire's active Wonder, not a rival claim. Got:\n{wPanel}");

            // (c) #447: [L2.9] External Trade NEVER truncates PurchasedCount > 0 offers past index 8, and Money Ledger lists bought licenses per partner!
            var tView = BuildBaseEra1View();
            tView.Meta.EmpireIndex = 3;
            tView.Economy.MoneyNet = 15.9f;
            tView.Economy.TradeUpkeep = 31.4f;
            tView.Economy.MoneyBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Settlement", Gain = 144.8f },
                new() { Label = "Tag_Empire_Major", Gain = -128.9f }
            };
            var offers = new List<TradedResourceOfferDto>();
            for (int i = 1; i <= 10; i++)
            {
                offers.Add(new TradedResourceOfferDto
                {
                    ResourceType = $"Resource{i:D2}",
                    ResourceName = $"Luxury{i:D2}",
                    LocalizedName = $"Lux{i:D2}",
                    AvailableCount = 2,
                    PurchasedCount = 0,
                    MoneyCost = 20f,
                    IncreaseTradeFailures = "None"
                });
            }
            // Item #11 (past index 8!) is the actively purchased license causing CurrentUpkeep = 31.36/t!
            offers.Add(new TradedResourceOfferDto
            {
                ResourceType = "Resource25",
                ResourceName = "Luxury25",
                LocalizedName = "Porcelain",
                AvailableCount = 1,
                PurchasedCount = 1,
                MoneyCost = 31f,
                IncreaseTradeFailures = "NoMoreResourcesToBuy",
                DecreaseTradeFailures = "None"
            });
            tView.Meta.KnownFameStandings.Add(new() { EmpireIndex = 0, EmpireName = "Ming", IsAlive = true });
            tView.Economy.TradeUpkeep=31.4f;
            tView.Economy.TradeUpkeepExact=31.4m;
            foreach (var offer in offers)
                tView.Economy.Resources.Add(new() { Name = offer.ResourceName, LocalizedName = offer.LocalizedName, HasAppeared = true, IsDiscovered=true });
            tView.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 0,
                    OtherEmpireName = "Ming",
                    DiplomaticState = "Alliance",
                    ExternalTrade = new TradePartnerStateDto
                    {
                        RoadStatus = "Active",
                        TradeFailureFlags = "None",
                        IsLuxuryTradeAllowed = true,
                        IsStrategicTradeAllowed = true,
                        CurrentUpkeep = 31.4f,
                        Offers = offers
                    }
                }
            };

            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (tPrompt, _) = TurnPromptAssembler.Assemble(tView, repo, matchMaxTurns: 600);
            string ecoPanel = EnginePanelInspector.InspectPanel(tView, "economy", null);
            Assert(tPrompt.Contains("**Bought=1**") &&
                   tPrompt.Contains("Resource25") &&
                   tPrompt.Contains("CurrentUpkeep=`-31.4/t`") &&
                   tPrompt.Contains("+2 more") &&
                   tPrompt.Contains("E0 Ming: `-31.4/t` [Bought:") &&
                   ecoPanel.Contains("E0 Ming: `-31.4/t` [Bought:"),
                $"[L2.9] & Money Ledger must surface purchased trade license Resource25 even past index 8! Prompt excerpt:\n{tPrompt}\nEco:\n{ecoPanel}");
        });

        Run("72. Patrol #37 (#448): Newly Placed Shared Wonder Auto-Insertion at [0] Notice & Safe Participation Removal/Move Documentation", () =>
        {
            var beforeCity = new SettlementCompleteState
            {
                SettlementGuid = 2184,
                Name = "Lakamha'",
                Status = "City",
                Yields = new FimsDto { Industry = 260.5f },
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, DefinitionName = "Extension_Base_PublicOrder", LocalizedName = "Commons Quarter", ProductionCost = 1200f },
                    new() { QueueIndex = 1, DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", ProductionCost = 300f }
                }
            };
            var afterCity = new SettlementCompleteState
            {
                SettlementGuid = 2184,
                Name = "Lakamha'",
                Status = "City",
                Yields = new FimsDto { Industry = 260.5f },
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, Category="EmpireWideConstructionParticipation", DefinitionName = "Extension_ArtificialWonderParticipation_Era4_SaintBasilsCathedral", LocalizedName = "Saint Basil's Cathedral", ProductionCost = 2147484f },
                    new() { QueueIndex = 1, DefinitionName = "Extension_Base_PublicOrder", LocalizedName = "Commons Quarter", ProductionCost = 1200f },
                    new() { QueueIndex = 2, DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", ProductionCost = 300f }
                }
            };

            string? notice = EditableQueueToolHandler.FormatNewlyPlacedSharedWonderNotice(true, beforeCity, afterCity);
            Assert(notice != null &&
                   notice.Contains("Shared Project Auto-Inserted at `[0]`") &&
                   notice.Contains("shifting `2` prior queued item(s) to `[1..2]`") &&
                   notice.Contains("op=\"remove\", index=0") &&
                   notice.Contains("Removing this row leaves the site in place") &&
                   notice.Contains("op=\"move\", from=0, to=2"),
                $"Newly placed Wonder must emit explicit [0] auto-insertion & safe remove/move guidance. Got: {notice}");

            Assert(EditableQueueToolHandler.FormatNewlyPlacedSharedWonderNotice(false, beforeCity, afterCity) == null,
                "Non-newly-started queue updates must not emit Shared Project Auto-Inserted notice.");

            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var ch05 = repo.ReadChapter("05");
            var (prompt, _) = TurnPromptAssembler.Assemble(BuildBaseEra1View(), repo, matchMaxTurns: 600);
            Assert(prompt.Contains("start_shared") && prompt.Contains("ParticipationDefinitionName") &&
                   ch05 != null && ch05.MarkdownContent.Contains("Removing the row leaves the wonder in place") &&
                   ch05.MarkdownContent.Contains("The engine may add a participation row"),
                "Explain that the engine may start funding and how to check prior to further orders.");
        });

        Run("73. Patrol #38 (#449): Competitive Spirit Catch-Up Era Star Reconciliation in [L2.3], view_panel(cultures) & Manual Ch.01", () =>
        {
            var view = BuildBaseEra1View();
            view.EraAndCulture.CurrentEraIndex = 3;
            view.EraAndCulture.CurrentFactionName = "Civilization_Era3_GhanaEmpire";
            view.EraAndCulture.CurrentFactionLocalizedName = "Ghanaians";
            view.EraAndCulture.AffinityOrientation = "Merchant";
            view.Meta.EmpireInfo.EraStarCatchupInfos = new() { new() { Level = 1, EraStarCatchupDefinitionName = "Fame_EraStar_Catchup" } };
            view.EraAndCulture.EraStarsEarned = 4;
            view.EraAndCulture.EraStarsRequired = 7;
            view.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new() { DefinitionName = "Fame_EraStar_Scientist", LocalizedName = "Scientist Stars", Orientation = "Scientist", UnlockedLevel = 3, MaxLevel = 3, CurrentScore = 34f, NextThreshold = 0f, IsLocked = true },
                new() { DefinitionName = "Fame_EraStar_Builder", LocalizedName = "Builder Stars", Orientation = "Builder", UnlockedLevel = 0, MaxLevel = 3, CurrentScore = 29f, NextThreshold = 33f, FameReward = 100f }
            };

            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt, _) = TurnPromptAssembler.Assemble(view, repo, matchMaxTurns: 600);
            string culturesPanel = EnginePanelInspector.InspectPanel(view, "cultures", null);
            var ch01 = repo.ReadChapter("01");

            Assert(prompt.Contains("EraStars=`4/7` (CategoryStars=`3` + Competitive Spirit Catch-Up=`+1`)") &&
                   prompt.Contains("Competitive Spirit [Catch-Up]**: `+1` star(s) earned (Fame not reported") &&
                   culturesPanel.Contains("Competitive Spirit Era Star (`Fame_EraStar_Catchup`) [Catch-Up]**: `+1` star(s) earned (Fame not reported)") &&
                   ch01 != null && ch01.MarkdownContent.Contains("Competitive Spirit Era Star Catch-Up"),
                $"[L2.3], view_panel(cultures), and Ch.01 must reconcile Competitive Spirit catch-up Era Stars when EraStarsEarned > Sum(CategoryLevels).\nPrompt:\n{prompt}\nCultures:\n{culturesPanel}");

            view.Meta.EmpireInfo.EraStarCatchupInfos.Clear();
            Assert(!V065Prompt(view).Contains("Competitive Spirit Catch-Up=`+1`"),
                "A missing category must not be counted as a catch-up star.");
            // When EraStarsEarned == Sum(CategoryLevels), Catch-Up tag must stay hidden
            view.EraAndCulture.EraStarsEarned = 3;
            var (promptNoCatchup, _) = TurnPromptAssembler.Assemble(view, repo, matchMaxTurns: 600);
            string culturesNoCatchup = EnginePanelInspector.InspectPanel(view, "cultures", null);
            Assert(!promptNoCatchup.Contains("Competitive Spirit [Catch-Up]") &&
                   !culturesNoCatchup.Contains("Fame_EraStar_Catchup"),
                "Catch-up star tag must not appear when EraStarsEarned equals sum of category levels.");
        });

        Run("74. Patrol #39 (#450-#451): map_city FreeHexes vs ReplacesBuiltHexes + freeOnly, and Zero False Water<->Water [!CLIFF] in map_hex/map_route", () =>
        {
            // (a) #450: map_city splits FreeHexes vs ReplacesBuiltHexes, prioritizes free hexes, warns on 0 free hexes, and supports freeOnly=true
            var cityView = BuildBaseEra1View();
            var city = cityView.Settlements[0];
            city.SettlementGuid = 815;
            city.Name = "Memphis";
            city.MainTerritoryIndex = 36;
            city.AttachedTerritoryIndices = new List<int> { 36 };
            int tileBuilt1 = 24 * 76 + 36;
            int tileBuilt2 = 23 * 76 + 34;
            int tileFree1 = 25 * 76 + 37;
            city.Districts = new List<DistrictCompleteState>
            {
                new() { DistrictType = "Extension", DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter", TileIndex = tileBuilt1 },
                new() { DistrictType = "Extension", DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", TileIndex = tileBuilt2 }
            };
            cityView.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 36, OwnerEmpireIndex = 0, SettlementStatus = "City" });
            cityView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = tileBuilt1, Column = 36, Row = 24, TerritoryIndex = 36, TerrainType = "TerrainType_DryGrass", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = tileBuilt2, Column = 34, Row = 23, TerritoryIndex = 36, TerrainType = "TerrainType_WoodLand", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = tileFree1,  Column = 37, Row = 25, TerritoryIndex = 36, TerrainType = "TerrainType_DryGrass", VisibilityState = "LiveVisible", NodeFlags = "CanGoThrough, Stoppable" }
            };
            var garrison = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Military",
                LocalizedName = "Garrison",
                Category = "District",
                ProductionCost = 604f,
                IsAvailable = true,
                ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                {
                    new() { TileIndex = tileBuilt1, Column = 36, Row = 24, TerritoryIndex = 36 },
                    new() { TileIndex = tileBuilt2, Column = 34, Row = 23, TerritoryIndex = 36 }
                }
            };
            city.AvailableConstructions = new List<AvailableConstructionDto> { garrison };

            string allReplaceOut = LiveMapDatabase.ExecuteMapCity(cityView, "815", "Extension_Base_Military", compact: true);
            Assert(allReplaceOut.Contains("TotalValidHexes=`2` | FreeHexes=`0`, ReplacesBuiltHexes=`2`") &&
                   allReplaceOut.Contains("No Free (Empty) Hexes Available") &&
                   allReplaceOut.Contains("ReplacesBuilt:Makers Quarter"),
                $"map_city must explicitly split FreeHexes=0 vs ReplacesBuiltHexes=2 and warn when no empty hexes exist. Got:\n{allReplaceOut}");

            string freeOnlyEmptyOut = LiveMapDatabase.ExecuteMapCity(cityView, "815", "Extension_Base_Military", compact: true, freeOnly: true);
            Assert(freeOnlyEmptyOut.Contains("Filter=`freeOnly=true`") &&
                   !freeOnlyEmptyOut.Contains("`(36,24)`") &&
                   !freeOnlyEmptyOut.Contains("`(34,23)`"),
                $"map_city(freeOnly=true) must omit all ReplacesBuilt overbuild candidates. Got:\n{freeOnlyEmptyOut}");

            // Engine order is two replacements and then a free site. freeOnly selects just the latter.
            garrison.ValidPlacementTiles.Add(new DistrictPlacementOptionDto { TileIndex = tileFree1, Column = 37, Row = 25, TerritoryIndex = 36 });
            string mixedOut = LiveMapDatabase.ExecuteMapCity(cityView, "815", "Extension_Base_Military", compact: true);
            int idxFree = mixedOut.IndexOf("`(37,25)`", StringComparison.Ordinal);
            int idxRep = mixedOut.IndexOf("`(36,24)`", StringComparison.Ordinal);
            Assert(mixedOut.Contains("TotalValidHexes=`3` | FreeHexes=`1`, ReplacesBuiltHexes=`2`") &&
                   idxRep > 0 && idxFree > idxRep &&
                   !mixedOut.Contains("No Free (Empty) Hexes Available"),
                $"map_city must retain the observed order of free and replacement sites. Got:\n{mixedOut}");

            string freeOnlyMixedOut = LiveMapDatabase.ExecuteMapCity(cityView, "815", "Extension_Base_Military", compact: true, freeOnly: true);
            Assert(freeOnlyMixedOut.Contains("`(37,25)`") && !freeOnlyMixedOut.Contains("`(36,24)`"),
                $"map_city(freeOnly=true) must return only empty hex (37,25). Got:\n{freeOnlyMixedOut}");

            Assert(TurnToolCatalog.TryGetSpec("map_city", out var mapCitySpec) &&
                   mapCitySpec != null && mapCitySpec.ParameterNames.Contains("freeOnly"),
                "map_city tool schema must expose optional freeOnly boolean parameter.");

            // (b) #451: Water<->Water bathymetry (CoastalWater Elev=3 <-> Ocean Elev=1, |ΔElev|=2) must NEVER emit [!CLIFF] in map_hex or block map_route BFS,
            // while Land<->Water coastal bluff (Elev=5 <-> Elev=3) and Land<->Land (Elev=6 <-> Elev=4) STILL emit [!CLIFF]
            var seaView = BuildBaseEra1View();
            seaView.Military.OwnArmies[0].ArmyGuid = 3463;
            seaView.Military.OwnArmies[0].Column = 31;
            seaView.Military.OwnArmies[0].Row = 18;
            seaView.Military.OwnArmies[0].TileIndex = 18 * 76 + 31;
            seaView.Military.OwnArmies[0].IsOnWater = true;
            seaView.Military.OwnArmies[0].CanMoveOnWater = true;
            seaView.Military.OwnArmies[0].CanLostAtSea = false;
            int idxCoast3118 = 18 * 76 + 31;
            int idxOcean3019 = 19 * 76 + 30;
            int idxBluff3218 = 18 * 76 + 32;
            seaView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new()
                {
                    TileIndex = idxCoast3118, Column = 31, Row = 18, TerritoryIndex = 36,
                    TerrainType = "TerrainType_CoastalWater", MovementType = "ShallowWater", IsWater = true, Elevation = 3,
                    NodeFlags = "CanGoThrough, Stoppable, WaterNode", MovementCost = 1,
                    Neighbors = new List<HexNeighborEdgeDto>
                    {
                        new() { Direction = "NW", TileIndex = idxOcean3019, Column = 30, Row = 19, HasRidge = false },
                        new() { Direction = "E",  TileIndex = idxBluff3218, Column = 32, Row = 18, HasRidge = false }
                    }
                },
                new()
                {
                    TileIndex = idxOcean3019, Column = 30, Row = 19, TerritoryIndex = 7,
                    TerrainType = "TerrainType_Ocean", MovementType = "DeepWater", IsWater = true, Elevation = 1,
                    NodeFlags = "CanGoThrough, Stoppable, WaterNode", MovementCost = 1,
                    Neighbors = new List<HexNeighborEdgeDto>
                    {
                        new() { Direction = "SE", TileIndex = idxCoast3118, Column = 31, Row = 18, HasRidge = false }
                    }
                },
                new()
                {
                    TileIndex = idxBluff3218, Column = 32, Row = 18, TerritoryIndex = 36,
                    TerrainType = "TerrainType_DryGrass", MovementType = "Ground", IsWater = false, Elevation = 5,
                    NodeFlags = "CanGoThrough, Stoppable", MovementCost = 1,
                    Neighbors = new List<HexNeighborEdgeDto>
                    {
                        new() { Direction = "W", TileIndex = idxCoast3118, Column = 31, Row = 18, HasRidge = false }
                    }
                }
            };

            string seaHexOut = LiveMapDatabase.ExecuteMapHex(seaView, 31, 18, null, null, 1);
            Assert(seaHexOut.Contains("shared edge between that hex and the listed neighbor") &&
                   seaHexOut.Contains("NW:(30,19)") &&
                   !seaHexOut.Contains("NW:(30,19)[!CLIFF]") &&
                   seaHexOut.Contains("E:(32,18)[!CLIFF]"),
                $"map_hex must NOT mark CoastalWater(Elev=3)<->Ocean(Elev=1) as [!CLIFF], MUST still mark CoastalWater(Elev=3)<->LandBluff(Elev=5) as [!CLIFF], and must state shared-edge meaning. Got:\n{seaHexOut}");

            string seaRouteOut = LiveMapDatabase.FormatRoutePreview(seaView, seaView.Military.OwnArmies[0], 30, 19, null);
            Assert(seaRouteOut.Contains("REACHABLE") && seaRouteOut.Contains("(31,18) -> (30,19)"),
                $"map_route local BFS must traverse CoastalWater(Elev=3) -> Ocean(Elev=1) directly without false cliff block. Got:\n{seaRouteOut}");

            string bluffRouteOut = LiveMapDatabase.FormatRoutePreview(seaView, seaView.Military.OwnArmies[0], 32, 18, null);
            Assert(bluffRouteOut.Contains("BLOCKED"),
                $"map_route local BFS must still block direct CoastalWater(Elev=3) -> LandBluff(Elev=5) |ΔElev|=2 coastal cliff. Got:\n{bluffRouteOut}");
        });

        Run("75. Patrol #40 (#452-#453): Era-Advance Threshold Re-Anchoring Rule & Procession 0-State-Religion-Follower (+0 Stab/+0 Faith) Clarity", () =>
        {
            // (a) #452. The live HUD must neither forecast the next occurrence
            // nor turn a confirmation into a claim about the next era's thresholds.
            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var currentEraView=BuildBaseEra1View();
            currentEraView.Meta.BridgeVersion="0.6.20";
            var (prompt, _) = TurnPromptAssembler.Assemble(currentEraView, repo, matchMaxTurns: 600);
            string culturesPanel = EnginePanelInspector.InspectPanel(currentEraView, "cultures", null);
            var ch01 = repo.ReadChapter("01");
            Assert(prompt.Contains("Era-Advance Threshold Rule") && prompt.Contains("Use the observed score") &&
                   culturesPanel.Contains("Current Era") && ch01!=null &&
                   ch01.MarkdownContent.Contains("no confirmed threshold until a new reading") &&
                   ch01.MarkdownContent.Contains("LockedByTechnology") &&
                   new[]{prompt,culturesPanel,ch01.MarkdownContent}.All(s=>!s.Contains("EraDelta1") &&
                       !s.Contains("ScoreAtEntry") && !s.Contains("ScoreAtAdvance") && !s.Contains("EraBase")),
                "Use only the current observed culture, scores and thresholds across the HUD and manual.");

            // (b) #453: view_panel(cities) and StateDiffVerifier warn when Procession targets a City with 0 State Religion Followers (+0 Stability / +0 Faith),
            // and do NOT emit that warning when the City follows the empire's State Religion
            var zeroFolBefore = BuildBaseEra1View();
            zeroFolBefore.Economy.MoneyStock = 283.1f;
            zeroFolBefore.Religion.StateReligionIndex = 5;
            zeroFolBefore.Religion.StateReligionName = "Religion 5";
            zeroFolBefore.Religion.KnownReligions = new List<ReligionSummaryDto>
            {
                new() { ReligionIndex = 5, Name = "Religion 5", FollowersCount = 0 }
            };
            zeroFolBefore.Religion.TerritoryReligiousSpheres = new List<TerritoryBeliefDto>
            {
                new() { TerritoryIndex = 40, DominantIndex = 6 }
            };
            zeroFolBefore.Settlements[0].LiveMeasures = new() { FollowerCount = 0f };
            zeroFolBefore.Settlements[0].SettlementGuid = 2238;
            zeroFolBefore.Settlements[0].Name = "Bibracte";
            zeroFolBefore.Settlements[0].MainTerritoryIndex = 40;
            zeroFolBefore.Settlements[0].AttachedTerritoryIndices = new List<int> { 40 };
            zeroFolBefore.Settlements[0].StabilityCurrent = 44f;
            zeroFolBefore.Settlements[0].StabilityTarget = 24f;
            zeroFolBefore.Settlements[0].Yields = new FimsDto { Faith = 20f };
            zeroFolBefore.Settlements[0].ProcessionAction = new SettlementActionDto { ActionName = "Procession", IsAvailable = true, Cost = 220f, CurrencyType = "Money",
                StatusDefinitionName="Status_Settlement_Procession",EffectDurationTurns=10 };

            string bibPanel = EnginePanelInspector.InspectPanel(zeroFolBefore, "cities", "2238");
            Assert(bibPanel.Contains("Status=`Status_Settlement_Procession` (10t)") &&
                   bibPanel.Contains("0 State Religion Followers here (`Religion 5`) -> `+0` Stability / `+0` Faith"),
                $"view_panel(cities) must warn when Procession has 0 State Religion Followers in this City. Got:\n{bibPanel}");

            var zeroFolAfter = BuildBaseEra1View();
            zeroFolBefore.Meta.Turn=zeroFolAfter.Meta.Turn=238;
            zeroFolAfter.Meta.SandboxFrame=zeroFolBefore.Meta.SandboxFrame+1;
            zeroFolAfter.Economy.MoneyStock = 63.1f;
            zeroFolAfter.Religion = zeroFolBefore.Religion;
            zeroFolAfter.Settlements[0].LiveMeasures = new() { FollowerCount = 0f };
            zeroFolAfter.Settlements[0].SettlementGuid = 2238;
            zeroFolAfter.Settlements[0].Name = "Bibracte";
            zeroFolAfter.Settlements[0].MainTerritoryIndex = 40;
            zeroFolAfter.Settlements[0].AttachedTerritoryIndices = new List<int> { 40 };
            zeroFolAfter.Settlements[0].StabilityCurrent = 44f;
            zeroFolAfter.Settlements[0].StabilityTarget = 24f;
            zeroFolAfter.Settlements[0].Yields = new FimsDto { Faith = 20f };
            zeroFolAfter.Settlements[0].ActiveStatuses = new List<ActiveStatusDto>
            {
                new() { DefinitionName = "Status_Settlement_Procession", RemainingTurns = 10, InitialDuration = 10, TurnWhenApplied = 238 }
            };

            var verifyMethod = typeof(SimulationOrderToolHandler).GetMethod("VerifySimulationStateDiff", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var procZeroTuple = ((bool VerifiedOk, string Feedback))verifyMethod!.Invoke(null, new object[]
            {
                3,
                new GameActionCommandDto { ActionId = "pr0", ActionType = "settlement_procession", Parameters = new Dictionary<string, string> { ["settlementGuid"] = "2238" } },
                new GameActionResultDto { Succeeded = true },
                zeroFolBefore,
                zeroFolAfter
            })!;
            Assert(procZeroTuple.VerifiedOk &&
                   procZeroTuple.Feedback.Contains("0 State Religion Followers here (`Religion 5`) -> `+0` Stability / `+0` Faith"),
                $"StateDiffVerifier must explain +0 Stability/+0 Faith when Procession runs in a City with 0 State Religion Followers. Got:\n{procZeroTuple.Feedback}");

            // When the City DOES follow State Religion with followers > 0, no 0-follower warning appears
            zeroFolBefore.Settlements[0].LiveMeasures.FollowerCount = 4;
            zeroFolBefore.Religion.KnownReligions[0].FollowersCount = 13;
            zeroFolBefore.Religion.TerritoryReligiousSpheres[0].DominantIndex = 5;
            string bibPanelWithFol = EnginePanelInspector.InspectPanel(zeroFolBefore, "cities", "2238");
            Assert(!bibPanelWithFol.Contains("0 State Religion Followers here"),
                $"view_panel(cities) must not emit 0-follower warning when City follows State Religion. Got:\n{bibPanelWithFol}");
        });

    }
}
