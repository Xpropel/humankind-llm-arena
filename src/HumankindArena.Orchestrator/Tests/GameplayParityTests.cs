using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunGameplayAndParityTests(Action<string, Action> Run)
    {
        Run("17. Supervision Check #17 Hot-Patch: RiverIndex=255 Guard, map_route Water BFS, Economy HasAppeared & Minor/Trade Gates", () =>
        {
            var view = BuildBaseEra1View();
            // (a) Economy panel must NEVER leak HasAppeared=false future-era strategic deposits (Oil, Uranium) even if IsDiscovered=true
            view.Economy.Resources.Add(new EmpireResourceStateDto
            {
                Name = "Strategic08",
                LocalizedName = "Uranium",
                IsStrategic = true,
                IsDiscovered = true,
                HasAppeared = false,
                DepositsInOwnTerritories = 1
            });
            string ecoPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(!ecoPanel.Contains("Uranium") && !ecoPanel.Contains("Strategic08"),
                "view_panel(economy) must never leak unrevealed future-era Strategic deposits (HasAppeared=false).");

            // (b) Water hex must NEVER report HasRiver=true, and v0.3.0 inverted RiverIndex>0 must be normalized
            var waterHex = new HexTileCompleteState { TileIndex = 100, Column = 24, Row = 1, IsWater = true, HasRiver = true };
            Assert(!LiveMapDatabase.NormalizeHasRiver(waterHex), "Water hexes must never report HasRiver=true.");

            // (c) minor_action must be pruned when known minors have NotVisible / NoCity, and AVAILABLE for OpenContact when only NotInContactWithMinor
            view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 4,
                Name = "Nok",
                CurrentPermission = "None",
                PatronizeFailures = "NotVisible, NotInContactWithMinor"
            });
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("minor_action", view).IsAvailable,
                "minor_action must be pruned when the minor's City hex is still NotVisible (unexplored).");
            view.Diplomacy.KnownMinorFactions[0].PatronizeFailures = "NotInContactWithMinor";
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("minor_action", view).IsAvailable,
                "minor_action must be available once NotVisible clears so the player can enact OpenContact.");

            // (d) map_route explored-hex BFS must return BLOCKED (Reachable=False) when army is completely enclosed by water with CanMoveOnWater=false
            var islandView = BuildBaseEra1View();
            islandView.Meta.WorldWidth = 8;
            islandView.Meta.WorldHeight = 8;
            islandView.Meta.WorldWrap = false;
            islandView.Military.OwnArmies[0].Column = 2;
            islandView.Military.OwnArmies[0].Row = 2;
            islandView.Military.OwnArmies[0].TileIndex = 2 * 8 + 2;
            islandView.Military.OwnArmies[0].CanMoveOnWater = false;
            var hexes = new List<HexTileCompleteState>();
            for (int r = 0; r < 8; r++)
            {
                for (int c = 0; c < 8; c++)
                {
                    bool isLand = (c == 2 && r == 2) || (c == 5 && r == 5);
                    hexes.Add(new HexTileCompleteState
                    {
                        TileIndex = r * 8 + c,
                        Column = c,
                        Row = r,
                        IsWater = !isLand,
                        TerrainType = isLand ? "TerrainType_Prairie" : "TerrainType_CoastalWater",
                        MovementType = isLand ? "Ground" : "CoastalWater",
                        NodeFlags = "CanGoThrough, Stoppable"
                    });
                }
            }
            islandView.Map.ExploredHexTiles = hexes;
            string routePreview = LiveMapDatabase.FormatRoutePreview(islandView, islandView.Military.OwnArmies[0], 5, 5, null);
            Assert(routePreview.Contains("BLOCKED (`Reachable=False`)") && routePreview.Contains("Trade Expeditions"),
                "map_route explored BFS must explicitly report BLOCKED (Reachable=False) and Trade Expeditions for water-separated islands.");

            // (e) Phantom PoolAllocator EmpireWideConstructions ("Unknown", Cost=0, Status="Finished") must be hidden from [L2.8] & wonders panel
            view.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                DefinitionName = "",
                LocalizedName = "Unknown",
                Cost = 0,
                InvestedResource = 0,
                Status = "Finished"
            });
            var (promptNoPhantom, _) = TurnPromptAssembler.Assemble(view, new ManualRepository());
            Assert(!promptNoPhantom.Contains("`0/0` Ind, `Finished`"),
                "[L2.8] must filter out finished/zero-cost deallocated PoolAllocator EmpireWideConstructions.");

            // (f) map_atlas(scope='unclaimed') must include claimable island territories even when IsOcean=true (e.g. Terr#4 incense isle)
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 4,
                Name = "IncenseIsle",
                IsOcean = true,
                IsIsland = true,
                AnyClaimableTile = true,
                OwnerEmpireIndex = -1,
                SettleInfluenceCost = 74
            });
            string unclaimedAtlas = LiveMapDatabase.ExecuteMapCity(view, "791", "Infrastructure_Industry_Family02_01");
            Assert(!LiveMapDatabase.ExecuteMapAtlas(view,"unclaimed",null).Contains("Terr#4 `IncenseIsle`"),
                "Region tags exposed an unseen site.");
            view.Map.ExploredHexTiles.Add(new(){TileIndex=4,Column=4,TerritoryIndex=4,VisibilityState="LiveVisible"});
            string atlasScope = LiveMapDatabase.ExecuteMapAtlas(view, "unclaimed", null);
            Assert(atlasScope.Contains("Terr#4"), "map_atlas(scope='unclaimed') must include claimable island territories.");
        });

        Run("18. Supervision Check #19/#20 Hot-Patch: Battle (0,0)/Retreat Gate, Idle=0 Specialists, Farmer Affinity, OpenContact & map_hex Fogged Cleanliness", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 2;
            view.EraAndCulture.AffinityOrientation = "Farmer";

            // (a) Notification raw Amplitude.Mercury.Interop.BattleAftermathInfo must be sanitized
            view.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                Turn = 12,
                Category = "BattleAftermath",
                DataType = "BattleAftermathNotificationData",
                Summary = "BattleAftermath [BattleAftermathInfo=Amplitude.Mercury.Interop.BattleAftermathInfo]"
            });

            // (b) City with Pop=3 and 3 assigned workers -> Idle=0 banner in [L2.4]
            view.Settlements[0].Population = 3;
            view.Settlements[0].Workplaces = new List<WorkplaceSlotDto>
            {
                new() { WorkplaceType = "Food", AssignedPopulation = 1, MaxSlots = 5, GainPerPopulation = 6 },
                new() { WorkplaceType = "Science", AssignedPopulation = 2, MaxSlots = 4, GainPerPopulation = 6 }
            };

            // (c) Active Battle in Confirmation state with BeforeBattle TileIndex=-1 (0,0) and DefenderRetreatFailures=RetreatedStatus
            view.Military.OwnArmies[0].OwnerEmpireIndex = 2;
            view.Military.OwnArmies[0].ArmyGuid = 1557;
            view.Military.OwnArmies[0].Column = 39;
            view.Military.OwnArmies[0].Row = 21;
            view.Military.OwnArmies[0].TerritoryIndex = 37;
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 1704,
                DefenderConfirmationReady = false,
                ViewerTurn = new() { EmpireIndex = 2, BattleState = "Confirmation", ViewerRole = "Defender",
                    CanRetreatNow = false, CanConfirmNow = true, OwnContenderVerified = true, ForceAIControl = false },
                BattleState = "Confirmation",
                IsFinished = false,
                AttackerEmpireIndex = 5,
                DefenderEmpireIndex = 2,
                AttackerMainArmyGuid = 1430,
                DefenderMainArmyGuid = 1557,
                CanHumanInstantResolve = false,
                AttackerRetreatFailures = "None",
                DefenderRetreatFailures = "RetreatedStatus",
                BattleUnits = new List<BattleUnitDto>
                {
                    new() { EmpireIndex = 2, State = "BeforeBattle", TileIndex = -1, Column = 0, Row = 0 }
                }
            });

            // (d) Minor faction with NotInContactWithMinor -> OpenContact hint
            view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 4,
                Name = "Nok",
                CurrentPermission = "None",
                PatronizeFailures = "NotInContactWithMinor",
                TerritoryIndices = new List<int> { 34 }
            });

            var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(!prompt.Contains("Amplitude.Mercury.Interop.BattleAftermathInfo"),
                "Raw C# struct type names must never appear in [L2.2] notifications.");
            Assert(prompt.Contains("agrarian_steal_pop"),
                "[L2.3] must map AffinityOrientation='Farmer' to agrarian_steal_pop with target rules.");
            Assert(prompt.Contains("Assigned=`3/3`, Idle=`0`"),
                "[L2.4] must surface Assigned and Idle worker counts explicitly.");
            string battleLine = MandatoryDecisionService.EvaluateAll(view).FirstOrDefault(i => i.Category == "ActiveBattle")?.ShortPromptLine ?? "<NO_ACTIVE_BATTLE_ITEM>";
            string milPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(battleLine.Contains("@ (39,21) Terr#37") && !battleLine.Contains("@ (0,0)") && battleLine.Contains("RetreatLocked=`RetreatedStatus`"),
                $"Active Battle in [L2.1] must resolve real army hex (39,21) instead of (0,0) and indicate RetreatLocked=RetreatedStatus. Got: {battleLine}");
            Assert(milPanel.Contains("@ (39,21) Terr#37") && !milPanel.Contains("@ (0,0)"),
                "view_panel(military) must also resolve real army hex (39,21) instead of (0,0).");
            Assert(prompt.Contains("treaty=\"OpenContact\""),
                "Known Independent People with NotInContactWithMinor must show the Step 1 OpenContact treaty instruction.");

            // (e) map_hex must NOT print misleading 'Units:Fogged' on ExploredFogged / impassable mountain hexes, and MUST overlay own built Extension districts
            int cityTile = 15 * 76 + 20;
            int mountainFogTile = 21 * 76 + 45;
            view.Settlements[0].Districts.Add(new DistrictCompleteState
            {
                DistrictGuid = 9001,
                DefinitionName = "Extension_Base_CityCenter",
                DistrictType = "Extension",
                Column = 20,
                Row = 15,
                TileIndex = cityTile
            });
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = cityTile, Column = 20, Row = 15, TerritoryIndex = 3, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie", NodeFlags = "Stoppable", DistrictName = "" },
                new() { TileIndex = mountainFogTile, Column = 45, Row = 21, TerritoryIndex = 34, VisibilityState = "ExploredFogged", TerrainType = "TerrainType_Mountain", NodeFlags = "None", DistrictName = "" }
            };
            string fogMountainHex = LiveMapDatabase.ExecuteMapHex(view, 45, 21, null, null, 1);
            string ownCityHex = LiveMapDatabase.ExecuteMapHex(view, 20, 15, null, null, 1);
            Assert(!fogMountainHex.Contains("Units:Fogged"),
                "map_hex must never emit misleading Units:Fogged markers on ExploredFogged / impassable mountain hexes.");
            Assert(ownCityHex.Contains("Built:"),
                "map_hex must overlay own built Extension districts even when v0.3.0 AITile.DistrictName is empty.");
        });

        Run("19. Supervision Check #24/#25 Hot-Patch: MercuryDatabases LegacyTrait/EQ Effects, Merchant Power Investor, Cities Active Queue & Repeatable minor_action", () =>
        {
            // (a) MercuryDatabases SimulationDescriptor parser resolves LegacyTrait & Emblematic Quarter effects without {0} placeholders
            string? greeceTrait = OfficialEnglishLocalization.ResolveOfficialDescription("LegacyTrait_Era2_AncientGreece", 180);
            string? aksumTrait = OfficialEnglishLocalization.ResolveOfficialDescription("LegacyTrait_Era2_AksumiteEmpire", 180);
            string? aksumEq = OfficialEnglishLocalization.ResolveOfficialDescription("Extension_Era2_AksumiteEmpire", 180);
            Assert(!string.IsNullOrWhiteSpace(greeceTrait) && greeceTrait.Contains("+2") && !greeceTrait.Contains("{0}"),
                $"Ancient Greece Legacy Trait must resolve exact +2 Researcher Science from MercuryDatabases, got: {greeceTrait}");
            Assert(!string.IsNullOrWhiteSpace(aksumTrait) && aksumTrait.Contains("+2") && !aksumTrait.Contains("{0}"),
                $"Aksumite Legacy Trait must resolve exact +2 Money from MercuryDatabases, got: {aksumTrait}");
            Assert(!string.IsNullOrWhiteSpace(aksumEq) && !aksumEq.Equals("Great Obelisk", StringComparison.OrdinalIgnoreCase),
                $"Aksumite EQ description must not merely echo its own title, got: {aksumEq}");

            // (b) Merchant Affinity unlocks develop_deposit on unextracted unlocked deposits in City territories
            var mView = BuildBaseEra1View();
            mView.EraAndCulture.AffinityOrientation = "Merchant";
            mView.Economy.MoneyStock = 150;
            mView.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Strategic03", IsStrategic = true, HasAppeared = true, IsExtractionUnlocked = true });
            mView.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 3,
                OwnerEmpireIndex = 0,
                ExploredResourceDeposits = new List<ResourceDepositDto>
                {
                    new() { DepositIndex = 12, ResourceName = "Resource03", TileIndex = 999, Column = 11, Row = 13, TerritoryIndex = 3, HasExtractor = false }
                }
            });
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("develop_deposit", mView).IsAvailable,
                "Merchant Affinity ('Power Investor') must mount develop_deposit for unextracted unlocked deposits in City territories.");

            // (c) view_panel(cities) includes Active Construction Queue and map_city preserves contiguous queue indices for non-map items
            mView.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Extension_Base_Science", TargetTileIndex = 1161, TargetColumn = 21, TargetRow = 15, ProductionCost = 120, InvestedProduction = 40, TurnsRemainingEstimate = 3 },
                new() { QueueIndex = 1, DefinitionName = "Infrastructure_PublicOrder_Family02_01", TargetTileIndex = -1, ProductionCost = 100, InvestedProduction = 0, TurnsRemainingEstimate = 4 }
            };
            string cPanel = EnginePanelInspector.InspectPanel(mView, "cities", "791");
            string mcOut = LiveMapDatabase.ExecuteMapCity(mView, "791", null);
            Assert(cPanel.Contains("Active Construction Queue (2 item(s))") && cPanel.Contains("[1]"),
                "view_panel(cities) must render the full Active Construction Queue with indices.");
            Assert(mcOut.Contains("[QUEUED #0]") && mcOut.Contains("[QUEUED #1]") && mcOut.Contains("[City-Wide / Non-Map]"),
                "map_city must display contiguous queue indices including non-map City-Wide items.");

            // (d) minor_action is RepeatableEditable so OpenContact + Money/Influence streams can run in the same turn
            Assert(TurnToolCatalog.TryGetSpec("minor_action", out var mSpec) && mSpec?.Cardinality == ToolCardinalityKind.RepeatableEditable,
                "minor_action must be RepeatableEditable.");
        });

        Run("20. Supervision Check #27 Hot-Patch: Osmosis Self-Offer/v0.3.0 Guard, Era-Scoped Curiosities, Wonder Era/Overbuild Tags & FoW-Safe AdoptedBy", () =>
        {
            // (a) Osmosis self-offer (Influencer == self) rejection & valid incoming foreign osmosis acceptance
            var selfOffer = new CulturalOsmosisDto
            {
                PoolAllocationIndex = 4,
                InfluencerEmpireIndex = 3,
                OsmosisType = "TechnologyForSale",
                Details = "Item=Technology_Era1_07, Choice=, AcceptCost=200, DiscardCost=0"
            };
            Assert(!ActionAvailabilityEvaluator.IsActionableOsmosis(selfOffer, selfEmpireIndex: 3),
                "Empire's own outgoing osmosis offer (Influencer == selfEmpireIndex) must never be treated as an incoming actionable decision.");

            var incoming = new CulturalOsmosisDto
            {
                PoolAllocationIndex = 15,
                InfluencerEmpireIndex = 3,
                OsmosisType = "TechnologyForSale",
                Details = "Item=Technology_Era1_07, Choice=, AcceptCost=200, DiscardCost=0"
            };
            Assert(ActionAvailabilityEvaluator.IsActionableOsmosis(incoming, selfEmpireIndex: 2),
                "Incoming osmosis with valid PoolAllocationIndex and foreign proposer must be actionable.");

            // (b) Era-scoped Curiosity_Era{K}_* filtering (Era 2 empire filters out Era 0 & Era 1 curiosities, keeps Era 2)
            var era2View = BuildBaseEra1View();
            era2View.EraAndCulture.CurrentEraIndex = 2;
            era2View.Map.VisibleCollectibles = new List<CuriosityDto>
            {
                new() { CollectibleType = "Curiosity_Era1_World_Money01", Column = 67, Row = 3, TileIndex = 3 * 76 + 67, TerritoryIndex = 10, IsAvailableToCollect = true },
                new() { CollectibleType = "Curiosity_Era2_World_Science01", Column = 69, Row = 3, TileIndex = 3 * 76 + 69, TerritoryIndex = 10, IsAvailableToCollect = true }
            };
            var era2Curiosities = LiveMapDatabase.GetActionableVisibleCuriosities(era2View);
            Assert(era2Curiosities.Count == 1 && era2Curiosities[0].CollectibleType == "Curiosity_Era2_World_Science01",
                "Era 2 empire must filter out expired Era 1 curiosities and retain Era 2 curiosities.");

            // (c) Wonder true Era resolution + FoW-safe AdoptedBy in view_panel(cultures) + ReplacesBuilt tag in map_city
            var colossus = new ArtificialWonderDto { DefinitionName = "Extension_ArtificialWonder_Era2_ColossusOfRhodes", EraIndex = 0 };
            var empireState = new ArtificialWonderDto { DefinitionName = "Extension_ArtificialWonder_Era6_EmpireStateBuilding", EraIndex = 0 };
            Assert(ActionAvailabilityEvaluator.ResolveWonderEraIndex(colossus) == 2 &&
                   ActionAvailabilityEvaluator.ResolveWonderEraIndex(empireState) == 6,
                "ResolveWonderEraIndex must parse true Era 1..6 from Wonder DefinitionName when EraIndex is 0.");

            era2View.Meta.EmpireIndex = 0;
            era2View.Meta.NumberOfMajorEmpires = 3;
            era2View.Meta.KnownFameStandings = new() { new() { EmpireIndex=0, IsSelf=true }, new() { EmpireIndex=1 } };
            era2View.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherFactionName = "Civilization_Era2_Maya",
                DiplomaticState = "Peace"
            });
            era2View.EraAndCulture.NextEraCultureOptions.Add(new NextCultureOptionDto
            {
                FactionName = "Civilization_Era2_AncientGreece",
                LockingEmpireIndex = 1,
                Orientation = "Scientist",
                IsAvailable = false,
                Status = "LockedByOthers"
            });
            era2View.EraAndCulture.NextEraCultureOptions.Add(new NextCultureOptionDto
            {
                FactionName = "Civilization_Era2_Maya",
                Orientation = "Builder",
                IsAvailable = false,
                Status = "LockedByOthers"
            });
            string cultPanel = EnginePanelInspector.InspectPanel(era2View, "cultures", null);
            Assert(cultPanel.Contains("LockedBy=`Empire #1`") && !cultPanel.Contains("AdoptedBy"),
                "The locking empire can be different from the current holder of a faction.");
            era2View.EraAndCulture.NextEraCultureOptions.Last(x=>x.FactionName=="Civilization_Era2_AncientGreece").LockingEmpireIndex=2;
            cultPanel = EnginePanelInspector.InspectPanel(era2View, "cultures", null);
            Assert(!cultPanel.Contains("LockedBy=") && !cultPanel.Contains("UnmetEmpire"),
                "An unverified lock must reveal no identity or inferred contact state.");

            Assert(TurnToolCatalog.TryGetSpec("resolve_event", out var revSpec) && revSpec?.Cardinality == ToolCardinalityKind.RepeatableEditable,
                "resolve_event must be RepeatableEditable so multi-offer osmosis resolution never deadlocks.");
        });

        Run("21. Supervision Check #30 Hot-Patch: |ΔElevation|>=2 Sheer Cliff Pathing, v0.3.0 Claimed-Wonder Menu Guard & Truncation Header", () =>
        {
            // (a) |ΔElevation| >= 2 between explored hexes (e.g. (44,11) Elev=7 -> (45,10) Elev=4) must be flagged !CLIFF and bypassed by map_route
            var cliffView = BuildBaseEra1View();
            cliffView.Military.OwnArmies[0].ArmyGuid = 1248;
            cliffView.Military.OwnArmies[0].Column = 44;
            cliffView.Military.OwnArmies[0].Row = 11;
            cliffView.Military.OwnArmies[0].TileIndex = 11 * 76 + 44;
            cliffView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 11 * 76 + 44, Column = 44, Row = 11, TerritoryIndex = 39, Elevation = 7, TerrainType = "TerrainType_Prairie", NodeFlags = "CanGoThrough, Stoppable", MovementCost = 1 },
                new() { TileIndex = 11 * 76 + 43, Column = 43, Row = 11, TerritoryIndex = 39, Elevation = 7, TerrainType = "TerrainType_Forest", NodeFlags = "CanGoThrough, Stoppable", MovementCost = 1 },
                new() { TileIndex = 10 * 76 + 45, Column = 45, Row = 10, TerritoryIndex = 39, Elevation = 4, TerrainType = "TerrainType_Forest", NodeFlags = "CanGoThrough, Stoppable", MovementCost = 1 },
                new() { TileIndex = 10 * 76 + 43, Column = 43, Row = 10, TerritoryIndex = 39, Elevation = 6, TerrainType = "TerrainType_Forest", NodeFlags = "CanGoThrough, Stoppable", MovementCost = 1 },
                new() { TileIndex = 9 * 76 + 43,  Column = 43, Row = 9,  TerritoryIndex = 39, Elevation = 5, TerrainType = "TerrainType_Forest", NodeFlags = "CanGoThrough, Stoppable", MovementCost = 1 },
                new() { TileIndex = 9 * 76 + 44,  Column = 44, Row = 9,  TerritoryIndex = 39, Elevation = 4, TerrainType = "TerrainType_Forest", NodeFlags = "CanGoThrough, Stoppable", MovementCost = 1 },
                new() { TileIndex = 9 * 76 + 45,  Column = 45, Row = 9,  TerritoryIndex = 39, Elevation = 4, TerrainType = "TerrainType_Forest", NodeFlags = "CanGoThrough, Stoppable", MovementCost = 1 }
            };
            string hexOut = LiveMapDatabase.ExecuteMapHex(cliffView, 44, 11, null, null, 1);
            Assert(hexOut.Contains("SE:(45,10)[!CLIFF]"),
                $"map_hex must mark |Elev 7 - Elev 4| = 3 >= 2 as !CLIFF even when v0.3.0 RidgeBitmask is 0. Got:\n{hexOut}");
            string routeOut = LiveMapDatabase.FormatRoutePreview(cliffView, cliffView.Military.OwnArmies[0], 45, 10, null);
            Assert(routeOut.Contains("REACHABLE") && routeOut.Contains("(44,11) -> (43,11) -> (43,10)"),
                $"map_route must bypass the 3-level sheer cliff (44,11)->(45,10) and step via ramp hexes |ΔElev|<=1. Got:\n{routeOut}");

            // (b) Build menu retains available Wonders and prints 'showing X of Y total' truncation headers
            var wView = BuildBaseEra1View();
            wView.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 3, OwnerEmpireIndex = 0 });
            var eightOpts = Enumerable.Range(0, 8)
                .Select(i => new DistrictPlacementOptionDto { TileIndex = 5 * 76 + 10 + i, Column = 10 + i, Row = 5, TerritoryIndex = 3 })
                .ToList();
            // Strongholds require live vision on each candidate.
            wView.Map.ExploredHexTiles = eightOpts.Select(t => new HexTileCompleteState
            {
                TileIndex = t.TileIndex, Column = t.Column, Row = t.Row, TerritoryIndex = 3, VisibilityState = "LiveVisible"
            }).ToList();
            wView.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>
            {
                new() { DefinitionName = "Extension_ArtificialWonder_Era1_HangingGardensOfBabylon", LocalizedName = "Hanging Gardens", Category = "ArtificialWonder", IsArtificialWonder = true, IsPositionable = true, IsAvailable = true, ProductionCost = 1400, ValidPlacementTiles = eightOpts },
                new() { DefinitionName = "Extension_Base_Military", LocalizedName = "Stronghold", Category = "ExtensionDistrict", IsPositionable = true, IsAvailable = true, ProductionCost = 180, ValidPlacementTiles = eightOpts }
            };
            string menu = EnginePanelInspector.FormatCitySelectableBuildMenu(wView.Settlements[0], wView, maxCandidatesPerDistrict: 4);
            Assert(menu.Contains("Extension_ArtificialWonder_Era1_HangingGardensOfBabylon") && menu.Contains("showing 4 of 8 total"),
                $"Build menu must retain available Wonders and print 'showing 4 of 8 total'. Got:\n{menu}");
        });

        Run("22. Supervision Check #33 Hot-Patch: SignTreaty Incoming Alliance Hard-Lock, Current MinorTreaty Catalog, map_pins Wonders Filter & ArmyLostAtSea Warning", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 1;

            // (a) Incoming Alliance Treaty (SignTreaty Avail=True while DiplomaticState == Peace) must trigger [L2.1] Hard Lock & diplomacy banner
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 0,
                OtherEmpireName = "Carthaginians",
                OtherFactionName = "Civilization_Era2_Carthage",
                OtherEraIndex = 2,
                DiplomaticState = "Peace",
                ActiveAgreements = "Skirmish, AllResourceTrade, OpenBorder, ShareMaps",
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "SignTreaty", IsAvailable = true, CanAfford = true },
                    new() { Action = "IgnoreTreaty", IsAvailable = true, CanAfford = true },
                    new() { Action = "CounterTreaty", IsAvailable = true, CanAfford = true }
                }
            });
            var mand = MandatoryDecisionService.EvaluateAll(view);
            Assert(mand.Any(m => m.Category == "DiplomaticProposal" && m.ShortPromptLine.Contains("Alliance Treaty") && m.ShortPromptLine.Contains("SignTreaty")),
                "Incoming SignTreaty proposal must appear as a MandatoryDecisionService DiplomaticProposal hard lock with SignTreaty instruction.");
            string dipPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "0");
            Assert(dipPanel.Contains("Pending Incoming Treaty Proposal") && dipPanel.Contains("SignTreaty"),
                "view_panel(diplomacy) must highlight Pending Incoming Treaty Proposal -> SignTreaty.");

            // (b) map_pins(type='wonders') must filter out Unknown/Finished/0-cost pool slots
            view.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                DefinitionName = "Unknown",
                Cost = 0,
                InvestedResource = 0,
                Status = "Finished",
                TileIndex = 0
            });
            string wPins = LiveMapDatabase.ExecuteMapPins(view, "wonders", null);
            Assert(wPins.Contains("Active Shared / Wonder Sites (0)") && !wPins.Contains("Unknown"),
                $"map_pins(wonders) must filter out deallocated Unknown/Finished slots. Got:\n{wPins}");

            // (c) ArmyLostAtSea Turn-1 warning vs ArmyLostAtSeaDestroyed distinction
            view.Meta.Turn = 85; // Match the notification's observation turn.
            view.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                Turn = 85,
                Category = "ArmyLostAtSea",
                DataType = "ArmyLostAtSeaNotificationData",
                Summary = "ArmyLostAtSea [ArmyGUID=2047]"
            });
            var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(prompt.Contains("DEEP WATER") && prompt.Contains("STILL ALIVE") && !prompt.Contains("DESTROYED at Sea"),
                "[L2.2] must distinguish ArmyLostAtSea alive warning from ArmyLostAtSeaDestroyed sinking.");

            // (d) Keep a single schema across seats. The selected people’s panel binds actual names to quotes.
            Assert(TurnToolCatalog.TryGetSpec("minor_action",out var minorSpec),"Missing independent people tool.");
            var schema=JsonSerializer.SerializeToElement(minorSpec.OpenAiDefinition)
                .GetProperty("function").GetProperty("parameters").GetProperty("properties").GetProperty("treaty");
            Assert(schema.GetProperty("type").GetString()=="string" && !schema.TryGetProperty("enum",out _),
                "The shared minor_action schema must not contain a fixed treaty catalog.");
            var peer=new MinorFactionRelationDto{MinorEmpireIndex=4,LiveTreatyQuotes=true,
                EnactedTreatiesKnown=true,EnactTreatyFailures=["AdditionalTreaty=None"],EnactTreatyCostsExact=[0m]};
            string Panel()=>EnginePanelInspector.FormatMinorPatronagePanelDetail(peer,10f);
            Assert(Panel().Contains("AdditionalTreaty(cost=`0` Inf") && !Panel().Contains("PrivilegedContract"),
                "The current treaty and real zero quote must be visible in the selected people’s panel.");
            peer.EnactTreatyFailures[0]="ReplacementTreaty=None";
            Assert(!Panel().Contains("AdditionalTreaty") && Panel().Contains("ReplacementTreaty"),
                "The previous treaty name survived a changed quote.");
        });

        Run("23. Supervision Hot-Patch #7: FoW-Safe CannotSettleOnResourceDeposit (No Future-Era Oil Leak), Deposit-Free EntryCoord & AlreadyQueued ConstructionOnValidTiles", () =>
        {
            var view = BuildBaseEra1View();
            view.Economy.InfluenceStock = 200f;
            view.Economy.Resources.Add(new EmpireResourceStateDto
            {
                Name = "Resource01", // Horses (Revealed in Era 1)
                IsStrategic = true,
                HasAppeared = true,
                IsDiscovered = true
            });
            view.Economy.Resources.Add(new EmpireResourceStateDto
            {
                Name = "Resource06", // Oil (UNREVEALED future-era deposit!)
                IsStrategic = true,
                HasAppeared = false,
                IsDiscovered = false
            });

            int w = view.Meta.WorldWidth;
            int tileHorses = 32 * w + 44; // (44,32) revealed Horses
            int tileHiddenOil = 32 * w + 43; // (43,32) unrevealed future-era Oil
            int tileFree = 31 * w + 44; // (44,31) deposit-free land
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 32,
                Name = "Fuyue",
                OwnerEmpireIndex = -1,
                AnyClaimableTile = true,
                SettleInfluenceCost = 89f,
                TotalTileCount = 28,
                ExploredRatio = 1f,
                VisualCenterColumn = 44,
                VisualCenterRow = 32,
                VisualCenterTileIndex = tileHorses
            });
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = tileHorses, Column = 44, Row = 32, TerritoryIndex = 32, TerrainType = "TerrainType_Forest", NodeFlags = "CanGoThrough, Stoppable", ResourceDepositName = "Resource01", ResourceDepositIndex = 94 },
                new() { TileIndex = tileHiddenOil, Column = 43, Row = 32, TerritoryIndex = 32, TerrainType = "TerrainType_Plains", NodeFlags = "CanGoThrough, Stoppable", ResourceDepositName = "Resource06", ResourceDepositIndex = 95 },
                new() { TileIndex = tileFree, Column = 44, Row = 31, TerritoryIndex = 32, TerrainType = "TerrainType_Forest", NodeFlags = "CanGoThrough, Stoppable", ResourceDepositName = "" }
            };
            view.Military.OwnArmies[0].Column = 44;
            view.Military.OwnArmies[0].Row = 32;
            view.Military.OwnArmies[0].TileIndex = tileHorses;
            view.Military.OwnArmies[0].TerritoryIndex = 32;

            // (a) map_atlas must skip revealed Horses at VisualCenter (44,32) for EntryCoord
            string atlas = LiveMapDatabase.ExecuteMapAtlas(view, "unclaimed", null);
            Assert(!atlas.Contains("EntryCoord=(44,32)"),
                $"map_atlas EntryCoord must skip revealed Resource01 deposit at VisualCenter (44,32). Got:\n{atlas}");

            // (b) found_outpost on revealed Horses (44,32) must fail pre-flight with CannotSettleOnResourceDeposit and suggest deposit-free hexes
            var errRevealed = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "t1",
                ActionType = "found_outpost",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "501", ["tileIndex"] = tileHorses.ToString() }
            }, view);
            Assert(errRevealed != null && errRevealed.Contains("CannotSettleOnResourceDeposit") && errRevealed.Contains("(44,31)"),
                $"Revealed Horses hex (44,32) must trigger CannotSettleOnResourceDeposit suggesting (44,31). Got: {errRevealed}");

            // (c) STRICT ANTI-CHEAT: found_outpost on UNREVEALED Oil (43,32) must NEVER leak CannotSettleOnResourceDeposit in pre-flight!
            var errHidden = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "t2",
                ActionType = "found_outpost",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "501", ["tileIndex"] = tileHiddenOil.ToString() }
            }, view);
            Assert(errHidden == null,
                $"ANTI-CHEAT VIOLATION: Unrevealed future-era Resource06 (Oil) must NOT be leaked by pre-flight CannotSettleOnResourceDeposit! Got: {errHidden}");

            // (d) Already-queued single-deposit extractor (ConstructionOnValidTiles) must report Already Queued instead of bare Currently Locked
            var city = view.Settlements[0];
            city.ConstructionQueue.Add(new QueuedConstructionDto
            {
                QueueIndex = 1,
                DefinitionName = "Extension_Base_Strategic03",
                LocalizedName = "Iron Mine",
                TargetTileIndex = 15 * w + 20,
                TargetColumn = 20,
                TargetRow = 15,
                ProductionCost = 120,
                InvestedProduction = 0
            });
            city.AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Strategic03",
                LocalizedName = "Iron Mine",
                IsAvailable = false,
                FailureFlags = "ConstructionOnValidTiles"
            });
            string mapCityOut = LiveMapDatabase.ExecuteMapCity(view, "791", "Extension_Base_Strategic03");
            Assert(mapCityOut.Contains("Already Queued at `[QUEUED #1] (20,15)`") &&
                   mapCityOut.Contains("Queue #1 | FailureFlags=unknown | Frozen=unknown") &&
                   mapCityOut.Contains("New copy unavailable in this menu (`ConstructionOnValidTiles`)") &&
                   !mapCityOut.Contains("remains valid") && !mapCityOut.Contains("will build normally"),
                $"Keep the queued extractor and distinguish its missing row data from the catalog lock. Got:\n{mapCityOut}");

            // (e) Family Infrastructure synergy descriptor (Infrastructure_PublicOrder_Family03_01 = Theater) must resolve both Culture/Influence and PublicOrder/Stability
            string? theaterDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Infrastructure_PublicOrder_Family03_01", 220);
            if (theaterDesc != null)
            {
                Assert(theaterDesc.Contains("Stability", StringComparison.OrdinalIgnoreCase) || theaterDesc.Contains("PublicOrder", StringComparison.OrdinalIgnoreCase),
                    $"Theater (Infrastructure_PublicOrder_Family03_01) must resolve its _Synergy01 Stability modifier. Got: {theaterDesc}");
            }
        });

        Run("24. Supervision Hot-Patch #8: Commons Quarter +5 Stability Synergy, Completed Technologies Panel & Active Siege Arena Route Warning", () =>
        {
            var view = BuildBaseEra1View();
            view.Technology.AllTechnologies[0].State = "Completed";
            string resPanel = EnginePanelInspector.InspectPanel(view, "research", null);
            Assert(resPanel.Contains("Completed Technologies (1)") && resPanel.Contains("Technology_Era1_Calendar"),
                $"view_panel(research) must list Completed Technologies. Got:\n{resPanel}");

            string? commonsDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Extension_Base_PublicOrder", 220);
            if (commonsDesc != null)
            {
                Assert(commonsDesc.Contains("Influence", StringComparison.OrdinalIgnoreCase) &&
                       commonsDesc.Contains("Stability", StringComparison.OrdinalIgnoreCase),
                    $"Commons Quarter (Extension_Base_PublicOrder) must surface both +2 Influence and +5 Stability synergy. Got: {commonsDesc}");
            }

            int w = view.Meta.WorldWidth;
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 3, Name = "Harappa", OwnerEmpireIndex = 0 });
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 15 * w + 21, Column = 21, Row = 15, TerritoryIndex = 3, NodeFlags = "CanGoThrough, Stoppable" },
                new() { TileIndex = 15 * w + 22, Column = 22, Row = 15, TerritoryIndex = 3, NodeFlags = "CanGoThrough, Stoppable" }
            };
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 2269,
                BattleState = "Deployment",
                BattleType = "Siege",
                IsFinished = false,
                BattleUnits = new List<BattleUnitDto> { new() { TileIndex = 15 * w + 22, Column = 22, Row = 15 } }
            });
            string routeOut = LiveMapDatabase.FormatRoutePreview(view, view.Military.OwnArmies[0], 22, 15, null);
            Assert(routeOut.Contains("Active Battle / Siege Arena Notice") && routeOut.Contains("2269"),
                $"map_route into an active siege/battle territory must warn about locked battlefield arena tiles. Got:\n{routeOut}");

            // Passive BattleState == "Siege" must NOT emit an ActiveBattle Hard Lock forcing the Defender into an involuntary Sortie!
            view.Military.ActiveBattles[0].BattleState = "Siege";
            view.Military.ActiveBattles[0].AttackerEmpireIndex = 5;
            view.Military.ActiveBattles[0].DefenderEmpireIndex = 0;
            var siegeMand = MandatoryDecisionService.EvaluateAll(view);
            Assert(!siegeMand.Any(m => m.Category == "ActiveBattle" && m.IsHardEngineLock) &&
                   !MandatoryDecisionService.HasUnresolvedHardEngineLocks(view) &&
                   !MandatoryDecisionService.EvaluateSameTurnWakeUpItems(view).Any(m => m.Category == "ActiveBattle"),
                "Passive BattleState == 'Siege' must NOT hard-lock Defender end_turn or force involuntary OrderBattleConfirmation sortie!");
        });

        Run("25. OrderUpgradeUnits preserves the explicitly selected unit and its native target", () =>
        {
            var view = BuildBaseEra1View();
            view.Economy.MoneyStock = 234.1f;
            view.Meta.BridgeVersion = "0.6.17";
            view.Military.OwnArmies[0].OwnerEmpireIndex = view.Meta.EmpireIndex;
            view.Military.OwnArmies[0].ArmyGuid = 1744;
            view.Military.OwnArmies[0].UnitsTotalCount = 2;
            view.Military.OwnArmies[0].Units = new List<UnitCompleteState>
            {
                new()
                {
                    UnitGuid = 1743,
                    DefinitionName = "LandUnit_Era1_Common_Warriors",
                    HasUpgrade = true,
                    CanUpgradeNow = true,
                    UpgradeDefinitionName = "LandUnit_Era2_Common_Swordsmen",
                    UpgradeCost = 90f,
                    HealthRatio = 1f,
                    MovementRatio = 0.5f
                },
                new()
                {
                    UnitGuid = 2144,
                    DefinitionName = "LandUnit_Era1_Common_Scouts",
                    HasUpgrade = false,
                    CanUpgradeNow = false,
                    UpgradeDefinitionName = "",
                    UpgradeCost = 0f,
                    HealthRatio = 1f,
                    MovementRatio = 0.5f
                }
            };

            var selected = new Dictionary<string,string> { ["op"]="upgrade", ["armyId"]="1744" };
            (string? Error,GameActionCommandDto? Cmd) Issue() =>
                Tools.SimulationOrderToolHandler.TranslateToBridgeCommand("upg1","army_upkeep",selected,view);
            Assert(Issue().Cmd==null, "The translator inferred an upgrade list.");
            selected["units"]="2144,1743";
            Assert(Issue().Cmd==null, "An unavailable target was silently omitted.");
            selected["units"]="1743";
            var (err,cmd) = Issue();
            Assert(err == null && cmd?.ActionType == "upgrade_units" &&
                   cmd.Parameters.GetValueOrDefault("unitGuids") == "1743" &&
                   cmd.Parameters.GetValueOrDefault("upgradeNames") == "LandUnit_Era2_Common_Swordsmen",
                $"The requested upgrade must retain its exact target. Err={err}");
            selected["upgradeNames"]="LandUnit_Era2_Common_Swordsmen";
            Assert(Issue().Cmd!=null, "A confirmed target was rejected.");
            view.Military.OwnArmies[0].Units[0].UpgradeDefinitionName="Changed";
            Assert(Issue().Cmd==null && Tools.SimulationOrderToolHandler.ValidateUpgradeUnitsPreflight(view,cmd!.Parameters)!=null,
                "The player's chosen upgrade was silently replaced.");
        });

    }
}
