using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPatrolTests_82_88(Action<string, Action> Run)
    {
        Run("82. Patrol #47 (#492/#493): ReplacesBuilt LiveOut & SameDistrictAlreadyBuilt Note + Overpop/Starving City Badges & WorkplaceCap District Rules", () =>
        {
            // (a) #492: map_city ReplacesBuilt candidate shows replaced district's unmodified engine LiveOut + SameDistrictAlreadyBuilt rule note
            var repView = BuildBaseEra1View();
            repView.Meta.WorldWidth = 80;
            repView.Meta.WorldHeight = 50;
            int garTile = 19 * 80 + 36; // (36,19)
            int sciTile = 20 * 80 + 34; // (34,20)
            repView.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 815, Name = "Memphis", Status = "City", IsAbleToProduce = true,
                    MainTerritoryIndex = 36, AttachedTerritoryIndices = new List<int> { 36 },
                    Yields = new FimsDto { Industry = 380f }, Population = 33f, PopulationLimit = 29f, GrowthNet = -21.9f, GrowthStock = 5.1f, GrowthLimit = 100f,
                    Districts = new List<DistrictCompleteState>
                    {
                        new() { DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", DistrictType = "Extension", TileIndex = garTile, Column = 36, Row = 19, Yields = new FimsDto { Food = 0, Industry = 0, Money = 0, Science = 0, Faith = 0 } },
                        new() { DefinitionName = "Extension_Base_Science", LocalizedName = "Research Quarter", DistrictType = "Extension", TileIndex = sciTile, Column = 34, Row = 20, Yields = new FimsDto { Science = 5f } }
                    },
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new()
                        {
                            DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", Category = "District", IsAvailable = true, ProductionCost = 1200f,
                            ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                            {
                                new() { TileIndex = garTile, Column = 36, Row = 19, TerritoryIndex = 36, HasExactEngineBreakdown = true, SettlementGain = new FimsDto { Food = 17f, Faith = 2f, Stability = -19f } },
                                new() { TileIndex = sciTile, Column = 34, Row = 20, TerritoryIndex = 36, HasExactEngineBreakdown = true, SettlementGain = new FimsDto { Food = 10f, Science = -5f } }
                            }
                        }
                    }
                }
            };
            repView.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 36, Name = "MemphisTerr", OwnerEmpireIndex = 0, SettlementStatus = "City", TotalTileCount = 25 }
            };
            repView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = garTile, Column = 36, Row = 19, TerritoryIndex = 36, TerrainType = "TerrainType_Prairie", VisibilityState = "LiveVisible" },
                new() { TileIndex = sciTile, Column = 34, Row = 20, TerritoryIndex = 36, TerrainType = "TerrainType_Prairie", VisibilityState = "LiveVisible" }
            };
            string mcOut = LiveMapDatabase.ExecuteMapCity(repView, "815", "Extension_Base_Food", compact: true);
            Assert(mcOut.Contains("ReplacesBuilt:Garrison(LiveOut:0)") &&
                   mcOut.Contains("ReplacesBuilt:Research Quarter(LiveOut:S:+5)") &&
                   mcOut.Contains("SameDistrictAlreadyBuilt"),
                $"#492 map_city must expose replaced district LiveOut and SameDistrictAlreadyBuilt rule.\n{mcOut}");

            // (b) #493: OVERPOP +4 & STARVING badges in [L2.4] & view_panel(cities) + exact Garrison/Commons/Harbor +0 WorkplaceCap clarification
            var (p47Prompt, _) = TurnPromptAssembler.Assemble(repView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), matchMaxTurns: 600);
            string citiesPanel47 = EnginePanelInspector.InspectPanel(repView, "cities", "815");
            string man02 = File.ReadAllText(Path.Combine(TestProjectRoot, "manuals/02_settlements_districts_and_economy.md"));
            Assert(p47Prompt.Contains("Pop=`33/29` [**OVERPOP +4**]") &&
                   p47Prompt.Contains("+0/Garrison·Commons·Harbor") &&
                   citiesPanel47.Contains("Pop=`33/29` [**OVERPOP +4**] [**STARVING / LOSING POP**]") &&
                   man02.Contains("NOT by `Garrison` (`Extension_Base_Military`)"),
                $"#493 OVERPOP/STARVING badges and WorkplaceCap district rules failed.\nCitiesPanel:\n{citiesPanel47}");
        });

        Run("83. Patrol #48 (#494/#495/#496): 0-MP MultiTurnGoTo Redirect, Curiosity Loot & Buyout Paid Delta Echoes, and DescriptorNotUseful Clarity", () =>
        {
            // (a) #494: Unlocked 0-MP army with active MultiTurnGoTo can redirect move_army to a new destination while duplicate/same-tile blocked
            var goView = BuildBaseEra1View();
            goView.Meta.EmpireIndex = 1;
            goView.Meta.WorldWidth = 80;
            goView.Meta.WorldHeight = 50;
            int curTile = 3 * 80 + 40;   // (40,3)
            int oldGoTo = 6 * 80 + 28;   // (28,6)
            int newGoTo = 3 * 80 + 30;   // (30,3)
            goView.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 4336, OwnerEmpireIndex = 1, Column = 40, Row = 3, TileIndex = curTile, TerritoryIndex = 13,
                    MovementSpeed = 6f, IsLocked = false, GoToDestinationTileIndex = oldGoTo,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 4337, MovementRatio = 0f } }
                }
            };
            var (mvAvail, _) = ActionAvailabilityEvaluator.EvaluateToolAvailability("move_army", goView);
            var redirectCmd = new GameActionCommandDto { ActionId = "m1", ActionType = "move_army", Parameters = new Dictionary<string, string> { ["armyGuid"] = "4336", ["tileIndex"] = newGoTo.ToString() } };
            var dupGoToCmd = new GameActionCommandDto { ActionId = "m2", ActionType = "move_army", Parameters = new Dictionary<string, string> { ["armyGuid"] = "4336", ["tileIndex"] = oldGoTo.ToString() } };
            var sameTileCmd = new GameActionCommandDto { ActionId = "m3", ActionType = "move_army", Parameters = new Dictionary<string, string> { ["armyGuid"] = "4336", ["tileIndex"] = curTile.ToString() } };
            string? redirErr = SimulationOrderToolHandler.ValidateAgainstLiveState(redirectCmd, goView);
            string? dupErr = SimulationOrderToolHandler.ValidateAgainstLiveState(dupGoToCmd, goView);
            string? sameErr = SimulationOrderToolHandler.ValidateAgainstLiveState(sameTileCmd, goView);
            Assert(mvAvail && redirErr == null &&
                   (dupErr?.Contains("ZeroMovementPoints") ?? false) &&
                   (sameErr?.Contains("AlreadyAtDestination") ?? false),
                $"#494 0-MP MultiTurnGoTo redirect validation failed. mvAvail={mvAvail}, redirErr={redirErr}, dupErr={dupErr}, sameErr={sameErr}");

            // StateDiffVerifier: redirected GoTo succeeds with old->new echo; unchanged GoTo fails cleanly
            var goAfterOk = BuildBaseEra1View();
            goAfterOk.Meta.EmpireIndex = 1;
            goAfterOk.Meta.WorldWidth = 80;
            goAfterOk.Meta.WorldHeight = 50;
            goAfterOk.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 4336, OwnerEmpireIndex = 1, Column = 40, Row = 3, TileIndex = curTile, TerritoryIndex = 13,
                    MovementSpeed = 6f, IsLocked = false, GoToDestinationTileIndex = newGoTo,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 4337, MovementRatio = 0f } }
                }
            };
            // A change of listed destination alone is not a redirect. Keep the old flagless construction as a negative control.
            var unknownRoute = SimulationOrderToolHandler.VerifySimulationStateDiff(1, redirectCmd, new GameActionResultDto { Succeeded = true }, goView, goAfterOk);
            Assert(unknownRoute.Item2.Contains("GoTo status unknown") && !unknownRoute.Item2.Contains("redirected") &&
                   !unknownRoute.Item2.Contains("queued"), "#494 unknown route treated as active.");
            var originalArmy = goView.Military.OwnArmies[0];
            var orderedArmy = goAfterOk.Military.OwnArmies[0];
            originalArmy.OwnCondition ??= new();
            orderedArmy.OwnCondition ??= new();
            originalArmy.OwnCondition.HasGoToAction = false;
            orderedArmy.OwnCondition.HasGoToAction = true;
            var inactiveRoute = SimulationOrderToolHandler.VerifySimulationStateDiff(1, redirectCmd, new GameActionResultDto { Succeeded = true }, goView, goAfterOk);
            Assert(inactiveRoute.Item2.Contains("Prior GoTo off") && !inactiveRoute.Item2.Contains("redirected") &&
                   !inactiveRoute.Item2.Contains("(28,6)"), "#494 inactive prior route described as a redirect.");
            originalArmy.OwnCondition.HasGoToAction = true;
            var (rdOk, rdMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(1, redirectCmd, new GameActionResultDto { Succeeded = true }, goView, goAfterOk);
            var (staleOk, _) = SimulationOrderToolHandler.VerifySimulationStateDiff(1, redirectCmd, new GameActionResultDto { Succeeded = true }, goView, goView);
            Assert(rdOk && rdMsg.Contains("redirected `MultiTurnGoTo` from `(28,6)` -> `(30,3)`") && !staleOk,
                $"#494 StateDiffVerifier GoTo redirect failed. rdOk={rdOk}, staleOk={staleOk}, msg={rdMsg}");

            // (b) #495: move_army echoes Curiosity/LootDelta (+600 Money) AND buyout_construction echoes Paid=998.0 Money (3170.7 -> 2172.7)
            var lootBefore = BuildBaseEra1View();
            lootBefore.Meta.EmpireIndex = 3;
            lootBefore.Meta.WorldWidth = 80;
            lootBefore.Economy.MoneyStock = 2570.7f;
            lootBefore.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 4446, OwnerEmpireIndex = 3, Column = 20, Row = 40, TileIndex = 40 * 80 + 20, MovementSpeed = 8f, Units = new List<UnitCompleteState> { new() { UnitGuid = 1, MovementRatio = 1f } } }
            };
            var lootAfter = BuildBaseEra1View();
            lootAfter.Meta.EmpireIndex = 3;
            lootAfter.Meta.WorldWidth = 80;
            lootAfter.Economy.MoneyStock = 3170.7f;
            lootAfter.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 4446, OwnerEmpireIndex = 3, Column = 21, Row = 40, TileIndex = 40 * 80 + 21, MovementSpeed = 8f, Units = new List<UnitCompleteState> { new() { UnitGuid = 1, MovementRatio = 0.25f } } }
            };
            var mvLootCmd = new GameActionCommandDto { ActionId = "ml", ActionType = "move_army", Parameters = new Dictionary<string, string> { ["armyGuid"] = "4446", ["tileIndex"] = (40 * 80 + 21).ToString() } };
            var (lootOk, lootMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(3, mvLootCmd, new GameActionResultDto { Succeeded = true }, lootBefore, lootAfter);
            Assert(lootOk && lootMsg.Contains("Observed changes during movement") && !lootMsg.Contains("LootDelta") && lootMsg.Contains("Money=`+600` (`2570.7->3170.7`)"),
                $"#495 move_army must echo the observed Money gain. Got: {lootMsg}");

            var buyBefore = BuildBaseEra1View();
            buyBefore.Economy.MoneyStock = 3170.7f;
            buyBefore.Settlements[0].SettlementGuid = 2238;
            buyBefore.Settlements[0].Name = "Bibracte";
            buyBefore.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Infrastructure_Science_Family03_01", LocalizedName = "House of Scribes", ProductionCost = 285f, BuyoutMoneyCost = 998f }
            };
            var buyAfter = BuildBaseEra1View();
            buyAfter.Economy.MoneyStock = 2172.7f;
            buyAfter.Settlements[0].SettlementGuid = 2238;
            buyAfter.Settlements[0].Name = "Bibracte";
            buyAfter.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>();
            var buyCmd = new GameActionCommandDto { ActionId = "b_495", ActionType = "buyout_construction", Parameters = new Dictionary<string, string> { ["settlementGuid"] = "2238", ["constructionIndex"] = "0", ["currency"] = "Money" } };
            var (b495Ok, b495Msg) = SimulationOrderToolHandler.VerifySimulationStateDiff(3, buyCmd, new GameActionResultDto { Succeeded = true }, buyBefore, buyAfter);
            Assert(b495Ok && b495Msg.Contains("House of Scribes") && b495Msg.Contains("Paid=`998.0` Money (`3170.7 -> 2172.7`)"),
                $"#495 buyout_construction must echo Paid amount and before->after MoneyStock. Got: {b495Msg}");

            // (c) #496: DescriptorNotUseful expanded with Built/Exploited explanation in FormatCitySelectableBuildMenu
            var lockView = BuildBaseEra1View();
            lockView.Settlements[0].SettlementGuid = 790;
            lockView.Settlements[0].Name = "Harappa";
            lockView.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>
            {
                new() { DefinitionName = "Infrastructure_Food_Family04_01", LocalizedName = "Flood Irrigation", Category = "Infrastructure", IsAvailable = false, FailureFlags = "DescriptorNotUseful", ProductionCost = 240f }
            };
            string menu496 = EnginePanelInspector.FormatCitySelectableBuildMenu(lockView.Settlements[0], lockView);
            Assert(menu496.Contains("DescriptorNotUseful (review matching Built/Exploited") && !menu496.Contains("0 currently Built/Exploited"),
                $"#496 DescriptorNotUseful must explain Built/Exploited prerequisite clearly.\n{menu496}");
        });

        Run("84. Patrol #49 (#497-#503): city_queue explicit append/prepend, Starvation Turn-Start Clarity, Expansionist/BuyTerritory/Curiosity-MP Manuals, Compact Overbuild Summary & Queued ReplacesBuilt Tags + SameDistrictAlreadyBuilt Diagnostics", () =>
        {
            // (a) #497. Adding at a custom index would silently issue a second command.
            var cqSpec = TurnToolCatalog.AllSpecs["city_queue"];
            Assert(!cqSpec.ShortDescription.Contains("optional index=N") && cqSpec.ShortDescription.Contains("top prepends one"),
                $"#497 invalid index insertion advertised: {cqSpec.ShortDescription}");

            var idxView = BuildBaseEra1View();
            idxView.Settlements[0].SettlementGuid = 2184;
            idxView.Settlements[0].Name = "Lakamha'";
            idxView.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Infrastructure_Food_Family01_01", LocalizedName = "Pottery Workshop", ProductionCost = 100f }
            };
            idxView.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>
            {
                new() { DefinitionName = "Infrastructure_Science_Family01_01", LocalizedName = "Library", Category = "Infrastructure", IsAvailable = true, ProductionCost = 120f }
            };
            var idxCfg = new ArenaMatchConfig { RunsOutputDirectory = Path.Combine(Path.GetTempPath(), "hk_arena_unit_tests") };
            using var idxBridge = new BridgeApiClient(idxCfg.BridgeBaseUrl);
            var idxRec = new MatchTelemetryRecorder(idxCfg, "unit_test_p49");
            var idxCtx = new ToolSessionContext(idxView.Meta.Turn, idxView.Meta.EmpireIndex, idxCfg, idxBridge, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), idxRec);
            var qHandler = new EditableQueueToolHandler();
            var badIdxRes = qHandler.ExecuteAsync(
                idxCtx,
                new LlmToolCall { Id = "add_bad_idx", Name = "city_queue" },
                cqSpec,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["cityId"] = "2184",
                    ["op"] = "add",
                    ["index"] = "99",
                    ["item"] = "Infrastructure_Science_Family01_01"
                },
                idxView,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!badIdxRes.Succeeded && badIdxRes.ErrorCode == "InvalidQueueIndex",
                $"#497 out-of-range insert index must return InvalidQueueIndex, got ok={badIdxRes.Succeeded}, err={badIdxRes.ErrorCode}, msg={badIdxRes.Feedback}");

            // (b) #498: PopulationLossStarvation turn-start wrap rule & GameEffect_City_Overpopulated (live Food breakdown)
            var starvView = BuildBaseEra1View();
            starvView.Meta.Turn = 272; // Match the notification's observation turn.
            starvView.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new()
                {
                    NotificationId = 1200, Turn = 272, Category = "PopulationLossStarvation",
                    Summary = "PopulationLossStarvation [Settlement=Gadir]"
                }
            };
            var (starvPrompt, _) = TurnPromptAssembler.Assemble(starvView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), matchMaxTurns: 600);
            Assert(starvPrompt.Contains("Turn-Start Starvation Rule") &&
                   starvPrompt.Contains("GameEffect_City_Overpopulated") &&
                   starvPrompt.Contains("GrowthStock + StockDelta < 0") &&
                   starvPrompt.Contains("StockDelta is GrowthGain + GrowthLoss") &&
                   !starvPrompt.Contains("-16` Food per over-cap citizen"),
                $"#498 PopulationLossStarvation notification must explain turn-start resolution from actual stock changes and overpopulation relief.");

            // (c) #499, #501, #502: Official manual parity for expansionist_annex, Curiosity MP cost, buy_territory, and SameDistrictAlreadyBuilt
            string man00 = File.ReadAllText(Path.Combine(TestProjectRoot, "manuals/00_core_rules_charter.md"));
            string man01 = File.ReadAllText(Path.Combine(TestProjectRoot, "manuals/01_neolithic_and_era_evolution.md"));
            string man02 = File.ReadAllText(Path.Combine(TestProjectRoot, "manuals/02_settlements_districts_and_economy.md"));
            string man03 = File.ReadAllText(Path.Combine(TestProjectRoot, "manuals/03_military_movement_and_combat_commander.md"));
            string man06 = File.ReadAllText(Path.Combine(TestProjectRoot, "manuals/06_action_tools_and_protocol_reference.md"));
            Assert(man01.Contains("Under One Banner") && man01.Contains("CannotStealAlliedTerritory") && man01.Contains("ProhibitedByDiplomaticRelation") &&
                   man06.Contains("expansionist_annex") &&
                   !man00.Contains("collecting a Curiosity, or fighting") &&
                   man00.Contains("collecting a Curiosity costs ONLY the normal hex entry movement cost") &&
                   man03.Contains("does **not** consume remaining Movement Points") &&
                   man02.Contains("city_admin(op=\"buy_territory\"") && man02.Contains("BuyNeighbourSettlementWithMoney") &&
                   man02.Contains("SameDistrictAlreadyBuilt"),
                $"#499/#501/#502/#503 manual rules assertions failed.");

            // (d) #500 & #503: Compact Build Summary retains overbuild-only Districts, queued rows show [ReplacesBuilt: <District> (LiveOut:...)],
            //     and InvalidPlacementHex explicitly reports SameDistrictAlreadyBuilt + Free/ReplacesBuilt candidate split (never falsely calling ReplacesBuilt 'Valid free')
            var obView = BuildBaseEra1View();
            obView.Meta.WorldWidth = 80;
            obView.Meta.WorldHeight = 50;
            int tSci = 27 * 80 + 40; // (40,27) built Research Quarter (S:+5)
            int tCom = 26 * 80 + 40; // (40,26) built Commons Quarter (0)
            int tFree = 25 * 80 + 41; // (41,25) free prairie
            obView.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 2070, Name = "Tik'al", Status = "City", IsAbleToProduce = true,
                    MainTerritoryIndex = 35, AttachedTerritoryIndices = new List<int> { 35 },
                    Yields = new FimsDto { Industry = 350f }, Population = 20f, PopulationLimit = 24f,
                    Districts = new List<DistrictCompleteState>
                    {
                        new() { DefinitionName = "Extension_Base_Science", LocalizedName = "Research Quarter", DistrictType = "Extension", TileIndex = tSci, Column = 40, Row = 27, Yields = new FimsDto { Science = 5f } },
                        new() { DefinitionName = "Extension_Base_PublicOrder", LocalizedName = "Commons Quarter", DistrictType = "Extension", TileIndex = tCom, Column = 40, Row = 26, Yields = new FimsDto() }
                    },
                    ConstructionQueue = new List<QueuedConstructionDto>
                    {
                        new() { QueueIndex = 0, DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter", ProductionCost = 900f, TargetTileIndex = tSci, TargetColumn = 40, TargetRow = 27, FailureFlags = "None" },
                        new() { QueueIndex = 1, DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter", ProductionCost = 900f, TargetTileIndex = tCom, TargetColumn = 40, TargetRow = 26, FailureFlags = "None" }
                    },
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new()
                        {
                            DefinitionName = "Extension_Base_Science", LocalizedName = "Research Quarter", Category = "District", IsAvailable = true, ProductionCost = 900f,
                            // Unhydrated snapshot contains ONLY already-queued hexes (triggers overbuild-only path in compact summary!)
                            ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                            {
                                new() { TileIndex = tSci, Column = 40, Row = 27, TerritoryIndex = 35 },
                                new() { TileIndex = tCom, Column = 40, Row = 26, TerritoryIndex = 35 }
                            }
                        }
                    }
                }
            };
            obView.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 35, Name = "TikalTerr", OwnerEmpireIndex = 2, SettlementStatus = "City", TotalTileCount = 20 }
            };
            obView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = tSci, Column = 40, Row = 27, TerritoryIndex = 35, TerrainType = "TerrainType_StoneField", VisibilityState = "LiveVisible" },
                new() { TileIndex = tCom, Column = 40, Row = 26, TerritoryIndex = 35, TerrainType = "TerrainType_StoneField", VisibilityState = "LiveVisible" },
                new() { TileIndex = tFree, Column = 41, Row = 25, TerritoryIndex = 35, TerrainType = "TerrainType_Prairie", VisibilityState = "LiveVisible" }
            };
            var (obPrompt, _) = TurnPromptAssembler.Assemble(obView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), matchMaxTurns: 600);
            string obPanel = EnginePanelInspector.InspectPanel(obView, "cities", "2070");
            string obTimeline = EditableQueueToolHandler.FormatLiveCityQueueTimeline(obView.Settlements[0], obView);
            Assert(!obPrompt.Contains("`0` Districts/Wonders") &&
                   obPrompt.Contains("`1` Districts/Wonders") &&
                   obPrompt.Contains("ReplacesBuilt` overbuild in `map_city") &&
                   obPrompt.Contains("[ReplacesBuilt: Research Quarter (LiveOut:S:+5)]") &&
                   obPanel.Contains("[ReplacesBuilt: Research Quarter (LiveOut:S:+5)]") &&
                   obTimeline.Contains("[ReplacesBuilt: Research Quarter (LiveOut:S:+5)]"),
                $"#500 compact build summary & queued ReplacesBuilt tags failed.\nTimeline:\n{obTimeline}");

            string sameReason = EditableQueueToolHandler.DescribeInvalidPlacementHexReason(obView.Settlements[0], obView.Settlements[0].AvailableConstructions[0], tSci, "add");
            string queuedReason = EditableQueueToolHandler.DescribeInvalidPlacementHexReason(obView.Settlements[0], obView.Settlements[0].AvailableConstructions[0], tCom, "add");
            string candSummary = EditableQueueToolHandler.FormatValidPlacementCandidatesSummary(
                obView.Settlements[0],
                "Extension_Base_Science",
                new List<DistrictPlacementOptionDto>
                {
                    new() { TileIndex = tCom, Column = 40, Row = 26, TerritoryIndex = 35 },
                    new() { TileIndex = tFree, Column = 41, Row = 25, TerritoryIndex = 35 }
                });
            Assert(sameReason.Contains("SameDistrictAlreadyBuilt") &&
                   queuedReason.Contains("currently occupied in the live queue") &&
                   candSummary.Contains("Free=`1`, ReplacesBuilt=`1`") &&
                   candSummary.Contains("(40,26)[Terr#35, ReplacesBuilt:Commons Quarter]") &&
                   candSummary.Contains("(41,25)[Terr#35, Free]") &&
                   !candSummary.Contains("Valid free `(x,y)` hexes"),
                $"#503 SameDistrictAlreadyBuilt & honest candidate summary failed.\nsame={sameReason}\nqueued={queuedReason}\ncands={candSummary}");
        });

        Run("85. Patrol #50 (#504/#506/#507/#508): Holy Site player actions, city_queue replace/move Ind-Preservation Echo, and +5/Type Luxury Stability + One-Time PurchaseCost", () =>
        {
            // A stalled project can still receive funding. Its administrative destroy action is unavailable.
            var hsView = ExplicitQueueView();
            hsView.Meta.WorldWidth = 80;
            hsView.WondersAndProjects.EmpireWideConstructions = new List<EmpireWideConstructionDto>
            {
                new()
                {
                    DefinitionName = "Extension_HolySite_Zoroastrism", LocalizedName = "Grand Fire Temple",
                    EmpireIndex = 0, Status = "InConstruction", Cost = 2000f, InvestedResource = 0f,
                    IsAllocated=true, PoolAllocationIndex=8, IsArtificialWonder=false, CanCancelNow=true,
                    TileIndex = 25 * 80 + 58, ParticipationDefinitionName = "EmpireWideConstructionParticipation_Extension_HolySite_Zoroastrism"
                }
            };
            var (hsPrompt, _) = TurnPromptAssembler.Assemble(hsView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), matchMaxTurns: 600);
            string hsPanel = EnginePanelInspector.InspectPanel(hsView, "wonders", null);
            Assert(!hsPrompt.Contains("cancel_project") && !hsPanel.Contains("cancel_project"),
                "A debug cancellation was advertised in a player panel.");
            var selected=hsView.WondersAndProjects.EmpireWideConstructions.Single();
            foreach (string name in new[]{selected.ParticipationDefinitionName,selected.DefinitionName})
            {
                var (err,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand("cp_504","city_admin",
                    new() { ["op"]="cancel_project", ["item"]=name },hsView);
                Assert(err!=null && cmd==null,"A player could cancel an entire empire project.");
            }
            // Historical receipts retain their old interpretation without allowing new commands.
            var trCmd=new GameActionCommandDto { ActionType="cancel_empire_wide_construction",ActionId="cp_504",
                Parameters=new() { ["constructibleName"]=selected.DefinitionName } };
            var hsAfter=ExplicitQueueView(6);
            hsAfter.Meta.WorldWidth=80;
            var ticket=new GameActionResultDto { Succeeded=true,ActionType=trCmd.ActionType,ActionId=trCmd.ActionId,
                OrderType="OrderCancelEmpireWideConstruction",OrderResponse="Valid" };
            OrderOutcomeKind Check() => SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,trCmd,ticket,hsView,hsAfter).Outcome;
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(trCmd,hsView)!=null && Check()==OrderOutcomeKind.Applied,
                "The exact released project was not confirmed.");
            hsAfter.WondersAndProjects.EmpireWideConstructions.Add(selected);
            Assert(Check()==OrderOutcomeKind.PendingOrUnverified,"An unchanged project was confirmed.");
            hsAfter.WondersAndProjects.EmpireWideConstructions.Clear();
            ticket.OrderType="OrderUnclaimArtificialWonder";
            Assert(Check()==OrderOutcomeKind.PendingOrUnverified,"Wrong native order confirmed a cancellation.");
            ticket.OrderType="OrderCancelEmpireWideConstruction";
            ticket.IsTimeout=true;
            Assert(Check()==OrderOutcomeKind.PendingOrUnverified,"Timed-out release was confirmed.");
            ticket.IsTimeout=false;ticket.Succeeded=false;ticket.OrderResponse="Invalid";
            Assert(Check()==OrderOutcomeKind.Failed,"An unrelated disappearance rescued a rejected cancellation.");
            selected.EmpireIndex=1;
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(trCmd,hsView)!=null,"A foreign cancellation was authorized.");
            selected.EmpireIndex=0;
            hsView.WondersAndProjects.EmpireWideConstructions.Add(selected);
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(trCmd,hsView)!=null,"An ambiguous project was selected.");

            // (b) #506 & #507. Check the native move and the engine's actual investment.
            var cqSpec50 = TurnToolCatalog.AllSpecs["city_queue"];
            Assert(cqSpec50.ShortDescription.Contains("move edits one row") && !cqSpec50.ShortDescription.Contains("replace"),
                $"#506/#507 queue description is stale: {cqSpec50.ShortDescription}");

            var movedBefore = new QueuedConstructionDto { QueueIndex = 0, DefinitionName = "Infrastructure_Food_Family01_01", ProductionCost = 50f, InvestedProduction = 30f, TargetTileIndex = -1 };
            var afterMovePreserved = new SettlementCompleteState
            {
                SettlementGuid = 100, Name = "Babylon",
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, DefinitionName = "Infrastructure_Science_Family01_01", ProductionCost = 100f, InvestedProduction = 0f, TargetTileIndex = -1 },
                    new() { QueueIndex = 1, DefinitionName = "Infrastructure_Food_Family01_01", ProductionCost = 50f, InvestedProduction = 30f, TargetTileIndex = -1 }
                }
            };
            string presEcho = EditableQueueToolHandler.FormatMoveInvestedIndustryEcho(movedBefore, afterMovePreserved, 1);
            Assert(presEcho.Contains("InvestedInd preserved: `30 -> 30/50` Ind"),
                $"#507 move echo must confirm preserved InvestedProduction. Got: {presEcho}");

            // (c) #508: Manuals & diplomacy panel reflect flat +5 Stability per distinct Luxury TYPE (NOT +4/copy) and one-time PurchaseCost
            string m00 = File.ReadAllText(Path.Combine(TestProjectRoot, "manuals/00_core_rules_charter.md"));
            string m02 = File.ReadAllText(Path.Combine(TestProjectRoot, "manuals/02_settlements_districts_and_economy.md"));
            string m04 = File.ReadAllText(Path.Combine(TestProjectRoot, "manuals/04_diplomacy_grievances_and_war_support.md"));
            string m05 = File.ReadAllText(Path.Combine(TestProjectRoot, "manuals/05_technology_civics_religion_and_wonders.md"));
            Assert(!m00.Contains("+4` Stability") && m00.Contains("distinct luxuries grant flat empire-wide Stability") && m00.Contains("do NOT stack Stability") &&
                   !m02.Contains("+4` Stability") && !m02.Contains("+4` per Luxury") && m02.Contains("flat empire-wide Stability per distinct Luxury TYPE") &&
                   m04.Contains("grants flat empire-wide Stability") && m04.Contains("one-time upfront Money") &&
                   !m05.Contains("cancel_project"),
                "The manual must retain the trade facts and omit unavailable cancellations.");

            var dip508 = BuildBaseEra1View();
            dip508.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 0, OtherEmpireName = "Ming", DiplomaticState = "Alliance",
                    ActiveAgreements = "FreeTrade",
                    ExternalTrade = new TradePartnerStateDto
                    {
                        IsLuxuryTradeAllowed = true, CurrentUpkeep = 17f, IncreaseResourceUpkeep = 32.5f, DecreaseResourceUpkeep = 0f,
                        Offers = new List<TradedResourceOfferDto>
                        {
                            new() { ResourceType = "Resource15", ResourceName = "Luxury15", LocalizedName = "Saffron", IsStrategic = false, AvailableCount = 3, PurchasedCount = 0, AffordableCount = 3, MoneyCost = 46f, IncreaseTradeFailures = "None", DecreaseTradeFailures = "InvalidAmountSelected" }
                        }
                    }
                }
            };
            string dipPanel508 = EnginePanelInspector.InspectPanel(dip508, "diplomacy", "0");
            Assert(dipPanel508.Contains("PurchaseCost=`46` Money (one-time)"),
                $"#508 diplomacy trade offer must explicitly label PurchaseCost as (one-time).\n{dipPanel508}");
        });

        Run("86. Patrol #51 (#511/#512/#513): MercuryDatabases CostModifier Legacy Traits (Japan Blossoming Innovation / Australia / Carthage), No-Faith-Stock Clarity & FoW-Safe Tech-Locked City Extractors", () =>
        {
            // (a) #511: LegacyTrait_Era6_Japan (Blossoming Innovation), Australia, USSR, Carthage resolve exact CostModifier effects from MercuryDatabases
            string? japanTrait = OfficialEnglishLocalization.ResolveOfficialDescription("LegacyTrait_Era6_Japan", 180);
            string? ausTrait = OfficialEnglishLocalization.ResolveOfficialDescription("LegacyTrait_Era6_Australia", 180);
            string? carthTrait = OfficialEnglishLocalization.ResolveOfficialDescription("LegacyTrait_Era2_Carthage", 180);
            Assert(!string.IsNullOrWhiteSpace(japanTrait) &&
                   japanTrait.Contains("-20% Technology Research Cost") &&
                   japanTrait.Contains("-20% Unit Industry Cost") &&
                   !string.IsNullOrWhiteSpace(ausTrait) && ausTrait.Contains("-50% District Industry Cost") &&
                   !string.IsNullOrWhiteSpace(carthTrait) && carthTrait.Contains("-25% Buyout Cost"),
                $"#511 CostModifier Legacy Traits failed. Japan={japanTrait}, Aus={ausTrait}, Carth={carthTrait}");

            var cView = BuildBaseEra1View();
            cView.EraAndCulture.IsNextEraUnlocked = true;
            cView.EraAndCulture.NextEraCultureOptions = new List<NextCultureOptionDto>
            {
                new() { FactionName = "Civilization_Era6_Japan", LocalizedName = "Japanese", Orientation = "Scientist", IsAvailable = true, Status = "Unlocked" }
            };
            var actualCard=cView.EraAndCulture.NextEraCultureOptions.Single();
            Assert(!EnginePanelInspector.InspectPanel(cView,"cultures",null).Contains("-20% Technology Research Cost"),
                "A faction key alone is not evidence for a legacy effect.");
            actualCard.LegacyTraits=[new(){DefinitionName="LegacyTrait_Era6_Japan"}];
            string cultPanel51 = EnginePanelInspector.InspectPanel(cView, "cultures", null);
            var (cPrompt51, _) = TurnPromptAssembler.Assemble(cView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), matchMaxTurns: 600);
            Assert(cultPanel51.Contains("Legacy Trait **Blossoming Innovation**") && cultPanel51.Contains("LegacyTrait_Era6_Japan") &&
                   cultPanel51.Contains("-20% Technology Research Cost") &&
                   cPrompt51.Contains("Blossoming Innovation") &&
                   cPrompt51.Contains("-20% Technology Research Cost"),
                $"#511 cultures panel & [L2.3] must display Japanese Blossoming Innovation cost modifiers.\nCultPanel:\n{cultPanel51}");

            // (b) #512: Faith labeled as spread pressure only — no Faith stock in [L2.3], view_panel(economy), and manuals/05
            string econPanel51 = EnginePanelInspector.InspectPanel(cView, "economy", null);
            string m05_51 = File.ReadAllText(Path.Combine(TestProjectRoot, "manuals/05_technology_civics_religion_and_wonders.md"));
            Assert(cPrompt51.Contains("spread pressure only — no Faith stock") &&
                   econPanel51.Contains("spread pressure only — no Faith stock") &&
                   m05_51.Contains("No Spendable Faith Stock"),
                $"#512 Faith spread-pressure-only clarity failed.\nEcon:\n{econPanel51}");

            // (c) #513: Tech-locked Extractor shown ONLY for revealed HasAppeared=true deposit (Saltpetre), NEVER for unrevealed HasAppeared=false Oil!
            var extView = BuildBaseEra1View();
            extView.Meta.WorldWidth = 80;
            extView.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new() { Name = "Strategic05", LocalizedName = "Saltpetre", IsStrategic = true, HasAppeared = true, IsExtractionUnlocked = false },
                new() { Name = "Strategic06", LocalizedName = "Oil", IsStrategic = true, HasAppeared = false, IsExtractionUnlocked = false }
            };
            extView.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new() { DefinitionName = "Technology_Era4_04", LocalizedName = "Gunpowder Warfare", EraIndex = 4, State = "Available", ExactUnlocks = new List<string> { "Resource: Strategic05 (Strategic05)" } }
            };
            extView.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 815, Name = "Memphis", Status = "City", IsAbleToProduce = true,
                    MainTerritoryIndex = 36, AttachedTerritoryIndices = new List<int> { 36 },
                    Yields = new FimsDto { Industry = 300f }
                }
            };
            extView.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new()
                {
                    TerritoryIndex = 36, Name = "MemphisTerr", OwnerEmpireIndex = 2, SettlementStatus = "City",
                    ExploredResourceDeposits = new List<ResourceDepositDto>
                    {
                        new() { DepositIndex = 10, ResourceName = "Strategic05", LocalizedResourceName = "Saltpetre", Column = 34, Row = 22, TileIndex = 22 * 80 + 34, TerritoryIndex = 36, HasExtractor = false },
                        new() { DepositIndex = 11, ResourceName = "Strategic06", LocalizedResourceName = "Oil", Column = 35, Row = 22, TileIndex = 22 * 80 + 35, TerritoryIndex = 36, HasExtractor = false }
                    }
                }
            };
            string cities513 = EnginePanelInspector.InspectPanel(extView, "cities", "815");
            Assert(cities513.Contains("Tech-Locked Resource Extractors") &&
                   cities513.Contains("Extension_Base_Strategic05") &&
                   cities513.Contains("Gunpowder Warfare") &&
                   cities513.Contains("Technology_Era4_04") &&
                   cities513.Contains("(34,22)") &&
                   !cities513.Contains("Strategic06") &&
                   !cities513.Contains("Oil"),
                $"#513 tech-locked revealed Saltpetre extractor must appear while unrevealed Oil stays strictly hidden (FoW).\n{cities513}");
        });

        Run("87. Patrol #52 (#514/#515/#517/#518/#520): Curiosity GoToTag, Hamlet ReplacesBuilt Slots & Buyout CityDeltas, Era-6 EndGame Rule, Transcendence Culture Dedup & Obsolete NarrativeEvent Clarity", () =>
        {
            // (a) #514: map_pins(curiosities) tags own armies' active MultiTurnGoTo targeting a curiosity hex (zero FoW leak)
            var pinView = BuildBaseEra1View();
            pinView.Meta.WorldWidth = 80;
            pinView.Meta.WorldHeight = 50;
            int curTile = 39 * 80 + 55; // (55,39)
            pinView.Map.VisibleCollectibles = new List<CuriosityDto>
            {
                new() { CollectibleIndex = 10, CollectibleType = "Curiosity_Era1_World_Money01", Column = 55, Row = 39, TileIndex = curTile, TerritoryIndex = 9, IsAvailableToCollect = true, IsVisible = true, DetectedThroughFog = false }
            };
            pinView.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 2772, Column = 50, Row = 39, TileIndex = 39 * 80 + 50, GoToDestinationTileIndex = curTile }
            };
            pinView.Military.OwnArmies.Single().OwnCondition = new() { HasGoToAction = true };
            string pinsOut = LiveMapDatabase.ExecuteMapPins(pinView, "curiosities", null);
            Assert(pinsOut.Contains("[GoToTargetOf: Army 2772]"),
                $"#514 map_pins(curiosities) must tag own armies targeting that pin via MultiTurnGoTo.\n{pinsOut}");

            // (b) #515: ReplacesBuilt Hamlet exposes Slots:+4 (+1 F/I/M/S + Exploitation halo) & buyout_construction echoes CityDeltas (PopCap & EngineNetFoodGrowth)
            var hamView = BuildBaseEra1View();
            hamView.Meta.WorldWidth = 80;
            hamView.Meta.WorldHeight = 50;
            int hamTile = 12 * 80 + 73; // (73,12)
            hamView.Economy.MoneyStock = 5000f;
            hamView.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 3754, Name = "Koumbi Saleh", Status = "City", IsAbleToProduce = true,
                    MainTerritoryIndex = 10, AttachedTerritoryIndices = new List<int> { 10 },
                    Population = 20f, PopulationLimit = 23f, GrowthNet = 7.7f, StabilityTarget = 95f,
                    Yields = new FimsDto { Industry = 200f },
                    Districts = new List<DistrictCompleteState>
                    {
                        new() { DefinitionName = "Extension_Base_VillageCenter", LocalizedName = "Hamlet", DistrictType = "Extension", TileIndex = hamTile, Column = 73, Row = 12, Yields = new FimsDto { Industry = 3f } }
                    },
                    ConstructionQueue = new List<QueuedConstructionDto>(),
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new()
                        {
                            DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", Category = "District", IsAvailable = true, ProductionCost = 400f,
                            ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                            {
                                new() { TileIndex = hamTile, Column = 73, Row = 12, TerritoryIndex = 10, HasExactEngineBreakdown = true, SettlementGain = new FimsDto { Industry = -3f, Stability = 5f } }
                            }
                        }
                    }
                }
            };
            hamView.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 10, Name = "KoumbiTerr", OwnerEmpireIndex = 1, SettlementStatus = "City", TotalTileCount = 20 }
            };
            hamView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = hamTile, Column = 73, Row = 12, TerritoryIndex = 10, TerrainType = "TerrainType_Prairie", VisibilityState = "LiveVisible" }
            };
            string mcHam = LiveMapDatabase.ExecuteMapCity(hamView, "3754", "Extension_Base_Military", compact: false);
            hamView.Settlements[0].ConstructionQueue.Add(new QueuedConstructionDto { QueueIndex = 0, DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", ProductionCost = 400f, BuyoutMoneyCost = 500f, TargetTileIndex = hamTile, TargetColumn = 73, TargetRow = 12 });
            string qHamTag = EnginePanelInspector.FormatQueuedOverbuildTag(hamView.Settlements[0], hamView.Settlements[0].ConstructionQueue[0]);
            Assert(mcHam.Contains("ReplacesBuilt:Hamlet(LiveOut:I:+3)[Slots:+4 (+1 F/I/M/S + Exploitation halo)]") &&
                   qHamTag.Contains("[ReplacesBuilt: Hamlet (LiveOut:I:+3)]") &&
                   qHamTag.Contains("[LosesSlots:+4 (+1 F/I/M/S + Exploitation halo)]"),
                $"#515 Hamlet ReplacesBuilt must expose lost +4 Workplace slots & Exploitation halo.\nmc={mcHam}\nqTag={qHamTag}");

            var hamAfter = BuildBaseEra1View();
            hamAfter.Economy.MoneyStock = 4500f;
            hamAfter.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 3754, Name = "Koumbi Saleh", Status = "City",
                    Population = 20f, PopulationLimit = 19f, GrowthNet = -3.8f, StabilityTarget = 100f,
                    Yields = new FimsDto { Industry = 197f }, ConstructionQueue = new List<QueuedConstructionDto>()
                }
            };
            var bCmd515 = new GameActionCommandDto { ActionId = "b515", ActionType = "buyout_construction", Parameters = new Dictionary<string, string> { ["settlementGuid"] = "3754", ["constructionIndex"] = "0" } };
            var (bOk515, bMsg515) = SimulationOrderToolHandler.VerifySimulationStateDiff(1, bCmd515, new GameActionResultDto { Succeeded = true }, hamView, hamAfter);
            Assert(bOk515 && bMsg515.Contains("PopCap=`23 -> 19`") && bMsg515.Contains("EngineNetFoodGrowth=`+7.7 -> -3.8/t`"),
                $"#515 buyout_construction must echo CityDeltas (PopCap & EngineNetFoodGrowth). Got: {bMsg515}");

            // (c) #517, #518, #520: Era 6 EndGame rule (entering Era 6 does NOT end match), CurrentCulture dedup from NextEraCultureOptions, & Obsolete NarrativeEvent clarity
            var era6View = BuildBaseEra1View();
            era6View.Meta.EndGameEraLimit = 6;
            era6View.EraAndCulture.CurrentEraIndex = 5;
            era6View.EraAndCulture.CurrentFactionName = "Civilization_Era4_MingChina";
            era6View.EraAndCulture.CurrentFactionLocalizedName = "Ming";
            era6View.EraAndCulture.IsNextEraUnlocked = true;
            era6View.EraAndCulture.NextEraCultureOptions = new List<NextCultureOptionDto>
            {
                new() { FactionName = "Civilization_Era6_Japan", LocalizedName = "Japanese", Orientation = "Scientist", IsAvailable = true, Status = "Unlocked" },
                new() { FactionName = "Civilization_Era4_MingChina", LocalizedName = "Ming", Orientation = "Cultural", IsAvailable = true, Status = "Unlocked" }
            };
            era6View.Meta.Turn = 280; // Match the notification's observation turn.
            era6View.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new()
                {
                    NotificationId = 764, Turn = 280, Category = "NarrativeEvent", Flags = "Obsolete",
                    Summary = "NarrativeEvent [NarrativeEventDefinitionName=NarrativeEvent_Regular82, EmpireIndex=0, Choice=-1, TurnWhenLastTriggered=280, Duration=-1]",
                    Fields = new Dictionary<string, string> { ["NarrativeEventDefinitionName"] = "NarrativeEvent_Regular82", ["SimulationEntityGUID"] = "4520", ["Choice"] = "-1" }
                }
            };
            var (e6Prompt, _) = TurnPromptAssembler.Assemble(era6View, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")), matchMaxTurns: 600);
            string cult518 = EnginePanelInspector.InspectPanel(era6View, "cultures", null);
            string m00_52 = File.ReadAllText(Path.Combine(TestProjectRoot, "manuals/00_core_rules_charter.md"));
            string m01_52 = File.ReadAllText(Path.Combine(TestProjectRoot, "manuals/01_neolithic_and_era_evolution.md"));
            Assert(e6Prompt.Contains("EndGameEraLimit=`Era 6`") &&
                   !Batch2LineContaining(e6Prompt,"Match Clock & End-Game Status").Contains("entering Era 6 does NOT end the match") &&
                   e6Prompt.Contains("active conditions unknown") &&
                   !Batch2LineContaining(e6Prompt, "Match Clock & End-Game Status").Contains("ALL 21 Era Stars") &&
                   m00_52.Contains("Entering the final era does NOT by itself end the match") &&
                   m01_52.Contains("does **NOT** by itself trigger end-game") &&
                   !cult518.Contains("- **Ming (`Civilization_Era4_MingChina`)** | Affinity=") &&
                   cult518.Contains("identical to Transcending") &&
                   e6Prompt.Contains("Flags=`Obsolete`, NOT pending in `PendingNarrativeEvents`") &&
                   e6Prompt.Contains("does NOT block `end_turn`"),
                $"#517/#518/#520 assertions failed.\nCult518:\n{cult518}");
        });

        Run("R270-PinFlags listed destination requires explicit activity", () =>
        {
            var pinView = BuildBaseEra1View();
            pinView.Meta.WorldWidth = 80;
            pinView.Meta.WorldHeight = 50;
            int curTile = 39 * 80 + 55; // (55,39)
            pinView.Map.VisibleCollectibles = new List<CuriosityDto>
            {
                new() { CollectibleIndex = 10, CollectibleType = "Curiosity_Era1_World_Money01", Column = 55, Row = 39, TileIndex = curTile, TerritoryIndex = 9, IsAvailableToCollect = true, IsVisible = true, DetectedThroughFog = false }
            };
            pinView.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 2772, Column = 50, Row = 39, TileIndex = 39 * 80 + 50, GoToDestinationTileIndex = curTile }
            };
            // Keep the unmodified #514 input with no OwnCondition as a separate counterexample.
            string Read() => LiveMapDatabase.ExecuteMapPins(pinView, "curiosities", null);
            string unknown = Read();
            Assert(!unknown.Contains("GoToTargetOf:", StringComparison.Ordinal) &&
                unknown.Contains("GoTo status unknown: Army 2772", StringComparison.Ordinal), "Unobserved pin order.");
            pinView.Military.OwnArmies.Single().OwnCondition = new() { HasGoToAction = false };
            string cleared = Read();
            Assert(!cleared.Contains("GoToTargetOf:", StringComparison.Ordinal) &&
                cleared.Contains("GoTo off: Army 2772", StringComparison.Ordinal), "Inactive pin order.");
            pinView.Military.OwnArmies.Add(new() { ArmyGuid = 2773, OwnerEmpireIndex = 0, GoToDestinationTileIndex = curTile,
                OwnCondition = new() { HasGoToAction = true } });
            string shared = Read();
            Assert(shared.Contains("[GoToTargetOf: Army 2773]", StringComparison.Ordinal) &&
                shared.Contains("GoTo off: Army 2772", StringComparison.Ordinal), "The two pin orders were combined.");
        });

        Run("88. Patrol #53 (#521-#527): 0-MP move_army GoTo & <0.1 MP Sliver, Religion Atheism/Territory Dominance, research_queue(op='add', index=N), Queued Infra Tooltips & map_city Yield Legend, & Honest Wonders ClaimableNow=0", () =>
        {
            // (a) #521 & #526: move_army mounts for unlocked 0-MP army (GoTo=-1) while hiding for battle-locked army;
            // fractional MovementRatio=0.004 (0.024 MP) formats as <0.1/6.0 (>0% — 1 final step left), not 0.0/6.0 (0%)
            var mpView = BuildBaseEra1View();
            mpView.Meta.WorldWidth = 80;
            mpView.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 4379, Column = 52, Row = 24, TileIndex = 24 * 80 + 52, TerritoryIndex = 43,
                    MovementSpeed = 6f, CombatStrength = 50f, HealthRatio = 1f, IsLocked = false,
                    GoToDestinationTileIndex = -1,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 4380, DefinitionName = "Unit_Era4_Ship_Carrack", MovementRatio = 0f, CombatStrength = 50f, HealthRatio = 1f } }
                }
            };
            var (mv0Avail, _) = ActionAvailabilityEvaluator.EvaluateToolAvailability("move_army", mpView);
            var (atk0Avail, _) = ActionAvailabilityEvaluator.EvaluateToolAvailability("attack", mpView);
            mpView.Military.OwnArmies[0].IsLocked = true;
            var (mvLockedAvail, _) = ActionAvailabilityEvaluator.EvaluateToolAvailability("move_army", mpView);
            mpView.Military.OwnArmies[0].IsLocked = false;
            mpView.Military.OwnArmies[0].Units[0].MovementRatio = 0.004f; // 0.024 MP fractional sliver
            string mpSliverFmt = EnginePanelInspector.FormatArmyMpDisplay(0.004f, 6f);
            string mpZeroFmt = EnginePanelInspector.FormatArmyMpDisplay(0f, 6f);
            string milPanel526 = EnginePanelInspector.InspectPanel(mpView, "military", null);
            var (mpPrompt, _) = TurnPromptAssembler.Assemble(mpView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            string ov526 = LiveMapDatabase.BuildCompactPromptSpatialIndex(mpView);
            Assert(mv0Avail && !atk0Avail && !mvLockedAvail &&
                   mpSliverFmt.Contains("<0.1/6.0") && mpSliverFmt.Contains("1 final step left") &&
                   mpZeroFmt.Contains("0.0/6.0") && mpZeroFmt.Contains("0%") &&
                   milPanel526.Contains("<0.1/6.0") && mpPrompt.Contains("<0.1/6.0") && ov526.Contains("<0.1/6.0"),
                $"#521/#526 MP parity failed. mv0={mv0Avail}, atk0={atk0Avail}, mvLocked={mvLockedAvail}, sliver={mpSliverFmt}, zero={mpZeroFmt}");

            // (b) #522: Religion panel identifies Tier=-1/Leader=-1 as Atheism/Irreligion & breaks down own City/Territory Dominance
            var relView = BuildBaseEra1View();
            relView.Meta.EmpireIndex = 1;
            relView.Settlements[0].Name = "Kush";
            relView.Settlements[0].MainTerritoryIndex = 4;
            relView.Settlements[0].AttachedTerritoryIndices = new List<int> { 4, 43 };
            relView.Settlements[0].Population = 18;
            relView.Settlements[0].Yields.Faith = 95f;
            relView.Religion.StateReligionIndex = 3;
            relView.Religion.AtheistReligionIndex=1;
            relView.Religion.KnownReligions = new List<ReligionSummaryDto>
            {
                new() { ReligionIndex = 1, Name = "Atheism", LeaderEmpireIndex = -1, FounderEmpireIndex = -1, Tier = -1, FollowersCount = 249, HolySitesCount = 0, CanConvertTo = false, ConvertFailureFlags = "IsIrreligion" },
                new() { ReligionIndex = 3, Name = "Polytheism", LeaderEmpireIndex = 1, FounderEmpireIndex = 1, Tier = 2, FollowersCount = 0, HolySitesCount = 4, CanConvertTo = false, ConvertFailureFlags = "AlreadyStateReligion" }
            };
            relView.Religion.TerritoryReligiousSpheres = new List<TerritoryBeliefDto>
            {
                new() { TerritoryIndex = 4, DominantIndex = 1, DominantStrength = 0f },
                new() { TerritoryIndex = 43, DominantIndex = 1, DominantStrength = 0f }
            };
            string relPanel522 = EnginePanelInspector.InspectPanel(relView, "religion", null);
            string m05_53 = File.ReadAllText(Path.Combine(TestProjectRoot, "manuals/05_technology_civics_religion_and_wonders.md"));
            Assert(relPanel522.Contains("Atheism / Irreligion — spread via Territory Influence by State Atheism empires") &&
                   relPanel522.Contains("Your Cities & Territories Religious Dominance") &&
                   relPanel522.Contains("Follower Reconciliation") &&
                   relPanel522.Contains("0/2") &&
                   m05_53.Contains("Territory Religious Dominance & Followers Count"),
                $"#522 Religion Atheism/Dominance breakdown failed.\nPanel:\n{relPanel522}");

            // (c) #523: research_queue(op="add", index=N) bounds validation & tool schema documentation
            var rqView = BuildBaseEra1View();
            rqView.Technology.Queue = new List<QueuedTechnologyDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Technology_Era4_01", LocalizedName = "Three-Masted Ship", Cost = 2000f },
                new() { QueueIndex = 1, DefinitionName = "Technology_Era4_02", LocalizedName = "Moveable Type", Cost = 2000f }
            };
            foreach (string raw in new[] { "0", "2", "-1", "3" })
                RejectQueueInput(rqView,true,new() { ["op"]="add",["index"]=raw,["tech"]="Technology_Era1_Carpentry" }, "InvalidQueueIndex");
            string rqSchemaJson = System.Text.Json.JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["research_queue"].OpenAiDefinition);
            Assert(rqSchemaJson.Contains("Remove only (0-based)") && !rqSchemaJson.Contains("optional insert position"),
                "#523 research_queue must reserve index for removal.");

            // (d) #524 & #525: Queued Infrastructures show official effect tooltip in [L2.4], view_panel(cities), FormatLiveCityQueueTimeline,
            // AND map_city(previewItem=...) even after leaving AvailableConstructions; map_city district preview includes Yield Keys legend
            var infView = BuildBaseEra1View();
            infView.Meta.WorldWidth = 80;
            var infCity = infView.Settlements[0];
            infCity.Yields.Industry = 400f;
            infCity.ConstructionQueue = new List<QueuedConstructionDto>
            {
                new()
                {
                    QueueIndex = 0,
                    DefinitionName = "Infrastructure_Science_Family02_02",
                    LocalizedName = "University",
                    TargetTileIndex = -1,
                    ProductionCost = 2400f,
                    InvestedProduction = 600f,
                    TurnsRemainingEstimate = 5f,
                    BuyoutMoneyCost = 5000f
                }
            };
            infCity.AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Extension_Base_Science",
                    LocalizedName = "Research Quarter",
                    IsAvailable = true,
                    ProductionCost = 1000f,
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                    {
                        new()
                        {
                            TileIndex = 10 * 80 + 11, Column = 11, Row = 10, TerritoryIndex = infCity.MainTerritoryIndex,
                            SettlementGain = new FimsDto { Science = 12f, Stability = -10f },
                            RawTileFims = new FimsDto { Science = 12f }
                        }
                    }
                }
            };
            infView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 10 * 80 + 11, Column = 11, Row = 10, TerritoryIndex = infCity.MainTerritoryIndex, VisibilityState = "Visible" }
            };
            string? uniDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Infrastructure_Science_Family02_02", 140);
            string? acadDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Infrastructure_Science_Family02_03", 140);
            string? commDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Infrastructure_Money_Family04_01", 140);
            var (infPrompt, _) = TurnPromptAssembler.Assemble(infView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            string citiesPanel524 = EnginePanelInspector.InspectPanel(infView, "cities", infCity.SettlementGuid.ToString());
            string liveTimeline524 = EditableQueueToolHandler.FormatLiveCityQueueTimeline(infCity, infView);
            string mapQueuedInfra = LiveMapDatabase.ExecuteMapCity(infView, infCity.SettlementGuid.ToString(), "Infrastructure_Science_Family02_02");
            string mapDistrictLegend = LiveMapDatabase.ExecuteMapCity(infView, infCity.SettlementGuid.ToString(), "Extension_Base_Science");
            Assert(!string.IsNullOrWhiteSpace(uniDesc) && !string.IsNullOrWhiteSpace(acadDesc) && !string.IsNullOrWhiteSpace(commDesc) &&
                   infPrompt.Contains("| Effect:") &&
                   citiesPanel524.Contains("| Effect:") &&
                   liveTimeline524.Contains("| Effect:") &&
                   mapQueuedInfra.Contains("Queued City Construction Preview") && mapQueuedInfra.Contains("Official Engine Effect") &&
                   mapDistrictLegend.Contains("Yield Keys (`EngineNetDelta` / `LiveOut`)") && mapDistrictLegend.Contains("`Inf`=Influence") && mapDistrictLegend.Contains("`Stab`=Stability"),
                $"#524/#525 queued infra tooltip or Yield Keys legend failed. uni={uniDesc}, acad={acadDesc}, comm={commDesc}\nMapQueued:\n{mapQueuedInfra}\nMapDist:\n{mapDistrictLegend}");

            // (e) #527: [L2.8] & view_panel(wonders) report ClaimableNow=0 (NOT misleading 'Influence sufficient') when 0 Wonders are CanClaimNow
            var wonView = BuildBaseEra1View();
            wonView.Economy.InfluenceStock = 18000f;
            wonView.WondersAndProjects.WonderClaimInfluenceThreshold = 4000f;
            wonView.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto>
            {
                new() { DefinitionName = "Extension_ArtificialWonder_Era4_MachuPicchu", LocalizedName = "Machu Picchu", EraIndex = 4, ClaimedByEmpireIndex = 0, Status = "Built", CanClaimNow = false },
                new() { DefinitionName = "Extension_ArtificialWonder_Era5_EiffelTower", LocalizedName = "Eiffel Tower", EraIndex = 5, ClaimedByEmpireIndex = -1, Status = "Available", CanClaimNow = false, ClaimFailureFlags = "ArtificialWonderLockedByEra" }
            };
            var (wonPrompt, _) = TurnPromptAssembler.Assemble(wonView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            string wonPanel527 = EnginePanelInspector.InspectPanel(wonView, "wonders", null);
            Assert(wonPrompt.Contains("ClaimableNow=0") &&
                   !wonPrompt.Contains("[Influence sufficient]") &&
                   wonPanel527.Contains("ClaimableNow=0") &&
                   !wonPanel527.Contains("Influence sufficient to claim an eligible Wonder"),
                $"#527 Wonders ClaimableNow=0 header failed.\nPanel:\n{wonPanel527}");
        });

    }
}
