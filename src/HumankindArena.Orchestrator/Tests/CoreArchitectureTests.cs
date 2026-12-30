using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCoreArchitectureTests(Action<string, Action> Run)
    {
        Run("1. MandatoryDecisionService Single-Source-of-Truth & HasAnyActionableCityConstruction", () =>
        {
            var view = BuildBaseEra1View();
            // City with empty queue, but 0 available constructions -> must NOT be flagged in L2.1 or end_turn!
            view.Settlements[0].ConstructionQueue.Clear();
            view.Settlements[0].AvailableConstructions.Clear();

            var evalEmptyMenu = MandatoryDecisionService.EvaluateAll(view);
            Assert(evalEmptyMenu.All(x => x.Category != "IdleCityQueue"),
                "City with 0 actionable constructions must not trigger IdleCityQueue.");

            // Add 1 buildable unit -> now BOTH L2.1 and end_turn gate must flag IdleCityQueue!
            view.Settlements[0].AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Unit_Era1_Warrior",
                Category = "Unit",
                IsAvailable = true,
                ProductionCost = 90
            });
            var evalActionable = MandatoryDecisionService.EvaluateAll(view);
            Assert(evalActionable.Any(x => x.Category == "IdleCityQueue" && !x.IsHardEngineLock),
                "City with empty queue and buildable unit must trigger Soft IdleCityQueue.");

            var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository());
            Assert(prompt.Contains("Empty City Queue", StringComparison.Ordinal),
                "L2.1 must reflect MandatoryDecisionService IdleCityQueue.");
        });

        Run("2. MandatoryDecisionService Queue Reminders vs Mandatory Player Input", () =>
        {
            var view = BuildBaseEra1View();
            view.Settlements[0].ConstructionQueue.Clear();
            view.Settlements[0].AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Unit_Era1_Warrior",
                Category = "Unit",
                IsAvailable = true,
                ProductionCost = 90
            });

            foreach (int round in new[] { 1, 5, 11 })
            {
                var reminder = MandatoryDecisionService.EvaluateEndTurnGate(view, round, "summary", softGateDegradeAfterRound: 10);
                Assert(reminder.AllowedToEndTurn && !reminder.DegradedSoftGatePass &&
                    reminder.DegradedWarnings.Any(x=>x.Category=="IdleCityQueue" && x.IsAdvisoryOnly),
                    "A player may choose to leave production idle in any round.");
            }

            // Add Hard Engine Lock (PendingNarrativeEvent) -> Round 11 MUST still block!
            view.EventsAndNotifications.PendingNarrativeEvents.Add(new NarrativeEventDto
            {
                EventGuid = 9991,
                DefinitionName = "Event_Test",
                Title = "Test Event",
                Choices = new List<NarrativeChoiceDto> { new() { ChoiceIndex = 0, Title = "OK", IsAvailable = true } }
            });
            var r11Hard = MandatoryDecisionService.EvaluateEndTurnGate(view, currentRound: 11, "summary", softGateDegradeAfterRound: 10);
            Assert(!r11Hard.AllowedToEndTurn, "Hard Engine Lock must NEVER degrade at Round 11.");
        });

        Run("3. ActionAvailabilityEvaluator & Dynamic Palette Precision", () =>
        {
            var view = BuildBaseEra1View();
            view.Military.OwnArmies[0].IsLocked = false;
            view.Economy.InfluenceStock = 10f; // Below SettleInfluenceCost=50 and EvolveCost=160
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 8,
                OwnerEmpireIndex = -1,
                AnyClaimableTile = true,
                SettleInfluenceCost = 50f
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 802,
                Name = "Camp Alpha",
                Status = "Camp",
                MainTerritoryIndex = 9,
                EvolveCityAction = new SettlementActionDto { IsAvailable = true, Cost = 160f, CurrencyType = "Influence" }
            });

            var palettePoor = TurnToolCatalog.EvaluateDynamicPalette(view, new HashSet<string>());
            Assert(!palettePoor.ActiveToolNames.Contains("found_outpost"), "No known land site is available in this legacy fixture.");
            Assert(!palettePoor.ActiveToolNames.Contains("upgrade_outpost"), "upgrade_outpost must be excluded when Influence < EvolveCost.");
            Assert(palettePoor.ExcludedToolsWithReason.ContainsKey("found_outpost"), "Exclusion reason must be recorded.");

            view.Map.ExploredHexTiles.Add(new(){TileIndex=8,Column=8,TerritoryIndex=8,VisibilityState="LiveVisible"});
            view.Military.OwnArmies[0].TerritoryIndex=8;
            Assert(TurnToolCatalog.EvaluateDynamicPalette(view,new HashSet<string>()).ActiveToolNames.Contains("found_outpost"),
                "A regional estimate overrode a known site.");
            // Raising influence makes the genuine camp upgrade affordable.
            view.Economy.InfluenceStock = 250f;
            var paletteRich = TurnToolCatalog.EvaluateDynamicPalette(view, new HashSet<string>());
            Assert(paletteRich.ActiveToolNames.Contains("found_outpost"), "found_outpost must mount when affordable & army ready.");
            Assert(paletteRich.ActiveToolNames.Contains("upgrade_outpost"), "upgrade_outpost must mount when affordable.");
        });

        Run("4. EmpireStrategicMemoryStore Soft Limits & Same-Turn Chronicle Deduplication", () =>
        {
            var view = BuildBaseEra1View();
            string tempDir = Path.Combine(Path.GetTempPath(), $"hk_mem_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);

            string overSoft = new string('A', 2150);
            var (nb1, warns1) = EmpireStrategicMemoryStore.UpdateNotebookWithDiagnostics(
                tempDir, view, turn: 12,
                grandStrategy: overSoft,
                cityAndEconomyPlan: "Expand Capital East",
                turnNote: "Queued Makers Quarter in Babylon and scouted east coast.");

            Assert(warns1.Count == 1 && warns1[0].Contains("strategy"), "2,150-char section must emit soft-limit warning.");
            Assert(nb1.GrandStrategyAndEraPlan.Length == 2150, "Soft limit must preserve text below hard ceiling.");

            // Partial update omitting grandStrategy + same-turn near-duplicate end_turn summary
            var (nb2, _) = EmpireStrategicMemoryStore.UpdateNotebookWithDiagnostics(
                tempDir, view, turn: 12,
                diplomacyAndMilitaryLedger: "Peace with Franks",
                turnNote: "Queued Makers Quarter in Babylon and scouted east coast.",
                isEndTurnSummary: true);

            Assert(nb2.GrandStrategyAndEraPlan.Length == 2150, "Omitted section must remain intact.");
            Assert(nb2.CityAndEconomyPlan == "Expand Capital East", "Omitted cityPlan must remain intact.");
            Assert(nb2.TurnChronicle.Count(c => c.StartsWith("[T12]", StringComparison.Ordinal)) == 1,
                $"Same-turn save_notes.note and end_turn.summary must deduplicate into 1 entry (got {nb2.TurnChronicle.Count}).");
        });

        Run("5. TurnPromptAssembler Unified [L1]..[L4] Numbering, Adaptive Menu Compression & GrowthNet Balance", () =>
        {
            var view = BuildBaseEra1View();
            // Simulate mismatched raw FoodProd (89.8) - PopConsumption (86.4) vs Engine GrowthNet (-9.1)
            view.Settlements[0].FoodProduced = 89.8f;
            view.Settlements[0].PopulationConsumption = 86.4f;
            view.Settlements[0].GrowthNet = -9.1f;

            // Populate 2 queued items -> should trigger COMPACT build summary, not full catalog!
            view.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Infrastructure_Era1_Granary", ProductionCost = 120, InvestedProduction = 20, TurnsRemainingEstimate = 4 },
                new() { QueueIndex = 1, DefinitionName = "Unit_Era1_Warrior", ProductionCost = 90, InvestedProduction = 0, TurnsRemainingEstimate = 3 }
            };
            view.Settlements[0].AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Unit_Era1_Scout",
                Category = "Unit",
                IsAvailable = true,
                ProductionCost = 60
            });

            var (md, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(), new[] { "[ConstructibleLocked @ city_queue(791)] Unrest" });
            Assert(md.Contains("## [L1.1]"), "Missing [L1.1] header.");
            Assert(md.Contains("## [L2.1]") && md.Contains("## [L2.4]") && md.Contains("## [L2.9]"), "Missing [L2.*] headers.");
            Assert(md.Contains("## [L3.1]"), "Missing [L3.1] header.");
            Assert(md.Contains("## [L4]") && md.Contains("### [L4.1]") && md.Contains("### [L4.6]"), "Missing [L4.*] headers.");
            Assert(md.Contains("Selectable Build Summary"), "Multi-item queue must use compact Selectable Build Summary.");
            Assert(!md.Contains("#### Selectable Build Catalog"), "Multi-item queue must NOT inline full Selectable Build Catalog.");
            Assert(md.Contains("EngineNetFoodGrowth=`-9.1/t`") && md.Contains("UnallocatedFoodMods=`-12.5`"),
                "Food/GrowthNet line must explicitly reconcile 89.8 - 86.4 + (-12.5) = -9.1/t.");
            Assert(md.Contains("Previous Turn Unresolved Tool Errors"), "Must render previousTurnRejections in [L2.1].");
        });

        Run("6. ToolSessionContext UnrecoverableRejections Recovery & Schema Compactness", () =>
        {
            var cfg = new ArenaMatchConfig
            {
                RunsOutputDirectory = Path.Combine(Path.GetTempPath(), "hk_arena_unit_tests")
            };
            using var bridge = new BridgeApiClient(cfg.BridgeBaseUrl);
            var rec = new MatchTelemetryRecorder(cfg, "unit_test_tmp");
            var ctx = new ToolSessionContext(5, 0, cfg, bridge, new ManualRepository(), rec);

            // Fail on city 791, then recover on city 791 -> should be cleared!
            ctx.RecordToolOutcomeForRejectionFeedback("city_queue", "791", false, "InvalidPlacementHex", "ERROR [InvalidPlacementHex]: Hex (10,10) invalid.");
            ctx.RecordToolOutcomeForRejectionFeedback("city_queue", "791", true, "", "SUCCESS");

            // Fail on diplomacy(2) and leave unresolved -> must appear in UnrecoverableRejections!
            ctx.RecordToolOutcomeForRejectionFeedback("diplomacy", "diplomacy:2:DeclareFormalWar", false, "DiplomacyUnavailable", "ERROR [DiplomacyUnavailable]: WarSupport < 80.");

            var rej = ctx.CollectTopUnrecoverableRejections();
            Assert(rej.Count == 1 && rej[0].Contains("DiplomacyUnavailable"), "Only unrecovered failures must persist into next turn.");

            int saveNotesBytes = JsonSerializer.SerializeToUtf8Bytes(TurnToolCatalog.AllSpecs["save_notes"].OpenAiDefinition).Length;
            int cityQueueBytes = JsonSerializer.SerializeToUtf8Bytes(TurnToolCatalog.AllSpecs["city_queue"].OpenAiDefinition).Length;
            Assert(saveNotesBytes < 950, $"save_notes schema should be compact (<950B, actual={saveNotesBytes}B).");
            Assert(cityQueueBytes < 1400, $"city_queue schema should be compact (<1400B, actual={cityQueueBytes}B).");
        });

        Run("7. Live Feedback Bugfixes: Era1 Nomadic Curiosity Filter, CityFlags Mode Banner, Hex Visibility & Tenet Threshold", () =>
        {
            var view = BuildBaseEra1View();

            // (a) Era 1 empire must filter out leftover Era 0 nomadic curiosities while keeping Era 1+ world curiosities
            view.Map.VisibleCollectibles = new List<CuriosityDto>
            {
                new() { CollectibleIndex = 7, CollectibleType = "Curiosity_Era0_Nomadic_Science01", TileIndex = 100, Column = 20, Row = 14, IsAvailableToCollect = true },
                new() { CollectibleIndex = 9, CollectibleType = "Curiosity_Era1_World_Science02", TileIndex = 101, Column = 21, Row = 14, IsAvailableToCollect = true },
                new() { CollectibleIndex = 11, CollectibleType = "Curiosity_Era1_World_Money01", TileIndex = 102, Column = 22, Row = 14, IsAvailableToCollect = false }
            };
            var actionablePins = LiveMapDatabase.GetActionableVisibleCuriosities(view);
            Assert(actionablePins.Count == 1 && actionablePins[0].CollectibleIndex == 9,
                $"Era 1 empire must only see actionable Era 1+ curiosities (got {actionablePins.Count}).");

            // (b) MapAndSettlementExtractor uses Detected only when IsPositionVisibleFor is false.
            Assert(LiveMapDatabase.NormalizeHexVisibilityState("Detected") == "ExploredFogged", "Detection alone must not grant line of sight.");
            Assert(LiveMapDatabase.NormalizeHexVisibilityState("ExploredFogged") == "ExploredFogged", "'ExploredFogged' must stay 'ExploredFogged'.");

            // (c) CityFlags='IndustryMode' must render explicit conversion banner in [L2.4], [L2.5], and view_panel(cities/research)
            view.Settlements[0].CityFlags = "IndustryMode";
            var (md, _) = TurnPromptAssembler.Assemble(view, new ManualRepository());
            Assert(md.Contains("INDUSTRY_MODE_ACTIVE") && md.Contains("Active Affinity Conversion Notice"),
                "CityFlags='IndustryMode' must render conversion banners in [L2.4] and [L2.5].");
            string citiesPanel = EnginePanelInspector.InspectPanel(view, "cities", "791");
            string researchPanel = EnginePanelInspector.InspectPanel(view, "research", null);
            Assert(citiesPanel.Contains("ActiveMode=`IndustryMode`") && researchPanel.Contains("Active Affinity Conversion Notice"),
                "view_panel(cities) and view_panel(research) must render IndustryMode conversion banner.");

            // (d) pick_tenet must be gated out when TotalPop < 5 and Faith == 0 (preventing premature OrderCreateFirstReligion failure)
            view.Religion.StateReligionIndex = -1;
            view.Religion.FirstReligionPopulationThreshold = 10;
            view.Religion.Tenets.Add(new TenetDto { DefinitionName = "ReligionTenet_Tier0_Tenet01", TierIndex = 0, IsAvailable = true, OwnerReligionIndex = -1 });
            view.Economy.TotalCitiesPopulation = 1;
            view.Economy.TotalArmiesPopulation = 2;
            view.Economy.FaithTotal = 0f;
            var paletteLowPop = TurnToolCatalog.EvaluateDynamicPalette(view, new HashSet<string>());
            Assert(!paletteLowPop.ActiveToolNames.Contains("pick_tenet"), "pick_tenet must be hidden at Pop 3 / 0 Faith before Pantheon threshold.");

            view.Economy.TotalCitiesPopulation = 7;
            view.Economy.TotalArmiesPopulation = 3;
            var paletteReady = TurnToolCatalog.EvaluateDynamicPalette(view, new HashSet<string>());
            Assert(paletteReady.ActiveToolNames.Contains("pick_tenet"), "pick_tenet must unlock once TotalCitiesPopulation + TotalArmiesPopulation >= 10.");
        });

        Run("8. Combat/Split/Camp/Religion/Telegram Round-2 Live Feedback Bugfixes", () =>
        {
            var view = BuildBaseEra1View();
            var cfg = new ArenaMatchConfig { RunsOutputDirectory = Path.Combine(Path.GetTempPath(), "hk_arena_unit_tests") };
            using var bridge = new BridgeApiClient(cfg.BridgeBaseUrl);
            var rec = new MatchTelemetryRecorder(cfg, "unit_test_r2");
            var ctx = new ToolSessionContext(8, 0, cfg, bridge, new ManualRepository(), rec);
            var simHandler = new Tools.SimulationOrderToolHandler();
            var queueHandler = new Tools.EditableQueueToolHandler();

            // (a) battle_command must be RepeatableEditable so 'ai' -> 'ack' in same turn is NEVER blocked by OncePerTargetLimit
            Assert(TurnToolCatalog.AllSpecs["battle_command"].Cardinality == ToolCardinalityKind.RepeatableEditable,
                "battle_command must be RepeatableEditable across combat phases.");

            // (b) army_transfer(split) with 0 MP must fail pre-flight with ZeroMovementPoints instead of fake Dispatched SUCCESS
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 691,
                Column = 10,
                Row = 10,
                TileIndex = 10 * 76 + 10,
                MovementSpeed = 4,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 1, MovementRatio = 0f },
                    new() { UnitGuid = 2, MovementRatio = 0f }
                }
            });
            var splitOutcome = simHandler.ExecuteAsync(
                ctx,
                new LlmToolCall { Id = "c1", Name = "army_transfer" },
                TurnToolCatalog.AllSpecs["army_transfer"],
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["op"] = "split", ["armyId"] = "691", ["units"] = "2", ["x"] = "11", ["y"] = "10"
                },
                view,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!splitOutcome.Succeeded && splitOutcome.ErrorCode == "ZeroMovementPoints",
                $"0-MP split must return ZeroMovementPoints (got ok={splitOutcome.Succeeded}, err={splitOutcome.ErrorCode}).");

            // (c) city_queue on Pop=0 settlement for PopInstantCost=1 unit (Tribesmen) must return InsufficientPopulation
            view.Settlements[0].Population = 0;
            view.Settlements[0].AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "LandUnit_Era0_Common_Tribesmen",
                Category = "Unit",
                IsAvailable = true,
                ProductionCost = 15,
                PopulationInstantCost = 1
            });
            var campQueueOutcome = queueHandler.ExecuteAsync(
                ctx,
                new LlmToolCall { Id = "c2", Name = "city_queue" },
                TurnToolCatalog.AllSpecs["city_queue"],
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["cityId"] = "791", ["op"] = "add", ["item"] = "LandUnit_Era0_Common_Tribesmen"
                },
                view,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!campQueueOutcome.Succeeded && campQueueOutcome.ErrorCode == "InsufficientPopulation",
                $"Pop=0 Tribesmen enqueue must return InsufficientPopulation (got ok={campQueueOutcome.Succeeded}, err={campQueueOutcome.ErrorCode}).");

            // (d) adopt_religion without valid integer religionId must return MissingReligionId cleanly without throwing Exception
            var relOutcome = simHandler.ExecuteAsync(
                ctx,
                new LlmToolCall { Id = "c3", Name = "adopt_religion" },
                TurnToolCatalog.AllSpecs["adopt_religion"],
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                view,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!relOutcome.Succeeded && relOutcome.ErrorCode == "MissingReligionId",
                $"Empty adopt_religion must return MissingReligionId (got {relOutcome.ErrorCode}).");
        });

        Run("9. Supervision Hot-Patch: ForceSign Anti-Cheat Filter, OwnerHasDemand Hint, Replace Queue Reuse & Camp Deposit Check", () =>
        {
            var view = BuildBaseEra1View();

            // (a) Non-Diplomat empire must NEVER see ForceSign* or DeclareForcedWar or StartToFill* in diplomacy options
            var rel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3,
                OtherEmpireName = "Harappans",
                OtherFactionName = "Civilization_Era1_HarappanCivilization",
                DiplomaticState = "Peace",
                MyLeverageStock = 0,
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "WithdrawDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "ForceSignAlliance", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "DeclareForcedWar", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "StartToFillGiftProposition", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "ProposeInformationAgreement", IsAvailable = false, CanAfford = true, FailureFlags = "OwnerHasDemand" }
                }
            };
            view.Diplomacy.MajorRelations.Add(rel);

            var (md, _) = TurnPromptAssembler.Assemble(view, new ManualRepository());
            Assert(!md.Contains("ForceSignAlliance") && !md.Contains("DeclareForcedWar") && !md.Contains("StartToFillGiftProposition"),
                "Non-Diplomat empire must NEVER see ForceSign*/DeclareForcedWar/StartToFill* in [L2.9].");
            Assert(md.Contains("WithdrawDemands") && md.Contains("Treaty Lock (`OwnerHasDemand`)"),
                "[L2.9] must display WithdrawDemands and explain OwnerHasDemand treaty lock.");

            // (b) develop_deposit must NOT mount for BeingSettled outpost or TechLocked luxury
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 901, Name = "Alpherg", Status = "BeingSettled", MainTerritoryIndex = 12 });
            view.Economy.InfluenceStock = 50;
            view.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Resource_Luxury05", IsStrategic = false, IsExtractionUnlocked = false, HasAppeared = true });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 12,
                OwnerEmpireIndex = 0,
                ExploredResourceDeposits = new List<ResourceDepositDto>
                {
                    new() { DepositIndex = 1, ResourceName = "Resource_Luxury05", TileIndex = 300, HasExtractor = false }
                }
            });
            var palSettling = TurnToolCatalog.EvaluateDynamicPalette(view, new HashSet<string>());
            Assert(!palSettling.ActiveToolNames.Contains("develop_deposit"),
                "develop_deposit must be hidden while Outpost is BeingSettled or Luxury tech is locked.");
        });

        Run("10. Supervision Check #2 Hot-Patch: ScienceMode City vs Outpost Queue Distinction & Religion CitiesPop>=5 Rule", () =>
        {
            var view = BuildBaseEra1View();
            var cfg = new ArenaMatchConfig { RunsOutputDirectory = Path.Combine(Path.GetTempPath(), "hk_arena_unit_tests") };
            using var bridge = new BridgeApiClient(cfg.BridgeBaseUrl);
            var rec = new MatchTelemetryRecorder(cfg, "unit_test_r3");
            var ctx = new ToolSessionContext(view.Meta.Turn, view.Meta.EmpireIndex, cfg, bridge, new ManualRepository(), rec);
            var queueHandler = new Tools.EditableQueueToolHandler();

            // (a) Era 1 Camp Outpost (even with IsAbleToProduce=true) must return OutpostCannotRunCityQueue immediately
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1054,
                Name = "Alpherg",
                Status = "Camp",
                IsAbleToProduce = true,
                MainTerritoryIndex = 45
            });
            var campRes = queueHandler.ExecuteAsync(
                ctx,
                new LlmToolCall { Id = "q_camp", Name = "city_queue" },
                TurnToolCatalog.AllSpecs["city_queue"],
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["cityId"] = "1054", ["op"] = "remove", ["index"]="0" },
                view,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!campRes.Succeeded && campRes.ErrorCode == "OutpostCannotRunCityQueue",
                $"Era 1 Camp must return OutpostCannotRunCityQueue (got {campRes.ErrorCode}).");

            // (b) Full City with IsAbleToProduce=false (Scientist ScienceMode!) must NOT be mislabeled as an Outpost!
            view.Settlements[0].Status = "City";
            view.Settlements[0].IsAbleToProduce = false;
            view.Settlements[0].CityFlags = "ScienceMode";
            view.Settlements[0].ConstructionQueue.Clear();
            view.Settlements[0].ConstructionQueue.Add(new(){QueueIndex=0,ConstructionId=33,DefinitionName="Workshop",TargetTileIndex=-1});
            var sciCityRemove = Tools.EditableQueueToolHandler.MakeQueuePlan(view,"q_sci",
                new() { ["op"]="remove", ["index"]="0", ["cityId"]="791" }, false);
            Assert(sciCityRemove.Orders.Single().ActionType=="remove_construction",
                "A ScienceMode city still has an editable queue.");

            // (c) pick_tenet must stay gated even when CitiesPop == 5 if TotalCitiesPopulation + TotalArmiesPopulation < 10
            view.Religion.StateReligionIndex = -1;
            view.Religion.FirstReligionPopulationThreshold = 10;
            view.Religion.Tenets.Add(new TenetDto { DefinitionName = "ReligionTenet_Tier0_Tenet01", TierIndex = 0, IsAvailable = true, OwnerReligionIndex = -1 });
            view.Economy.TotalCitiesPopulation = 5;
            view.Economy.TotalArmiesPopulation = 3;
            view.Economy.FaithTotal = 5f;
            var palNoPantheon = TurnToolCatalog.EvaluateDynamicPalette(view, new HashSet<string>());
            Assert(!palNoPantheon.ActiveToolNames.Contains("pick_tenet"),
                "pick_tenet must require SumOfPopulationAndUnits >= 10 (5 Cities + 3 Armies = 8 < 10 must stay gated).");
        });

        Run("11. Supervision Check #4 Hot-Patch: Phantom Osmosis Pool Slot Filter", () =>
        {
            var view = BuildBaseEra1View();
            // Reproduce exact T19 E0 deallocated PoolAllocator slot: Influencer=-1, Item=, Choice=
            view.CultureAndCivics.ActiveOsmosisEvents.Add(new CulturalOsmosisDto
            {
                TerritoryIndex = -1,
                InfluencerEmpireIndex = -1,
                OsmosisType = "ScientificOsmosis",
                Details = "Item=, Choice=, AcceptCost=0, DiscardCost=0"
            });
            Assert(!ActionAvailabilityEvaluator.IsActionableOsmosis(view.CultureAndCivics.ActiveOsmosisEvents[0]),
                "Deallocated PoolAllocator osmosis slot (Influencer=-1, Item=, Choice=) must NOT be treated as actionable.");
            var gate = MandatoryDecisionService.EvaluateEndTurnGate(view, currentRound: 3, "done");
            Assert(gate.AllowedToEndTurn, "Phantom osmosis pool slot must NEVER block end_turn.");

            // Passive ScientificOsmosis (type 2) with valid influencer/item must NOT trigger a CulturalOsmosis hard lock ([ERRATA-4]).
            view.CultureAndCivics.ActiveOsmosisEvents.Add(new CulturalOsmosisDto
            {
                TerritoryIndex = 44,
                InfluencerEmpireIndex = 1,
                OsmosisType = "ScientificOsmosis",
                Details = "Item=Technology_Era1_03, Choice=, AcceptCost=25, DiscardCost=0"
            });
            Assert(!ActionAvailabilityEvaluator.IsActionableOsmosis(view.CultureAndCivics.ActiveOsmosisEvents[1]),
                "Passive ScientificOsmosis (2) must NOT be treated as actionable.");
            var gatePassive = MandatoryDecisionService.EvaluateEndTurnGate(view, currentRound: 3, "done");
            Assert(gatePassive.AllowedToEndTurn,
                "Passive ScientificOsmosis (2) must NEVER trigger a CulturalOsmosis hard lock.");

            // Real actionable osmosis slot (TechnologyForSale) WITH valid influencer and item MUST still trigger hard lock!
            view.CultureAndCivics.ActiveOsmosisEvents.Add(new CulturalOsmosisDto
            {
                TerritoryIndex = 44,
                InfluencerEmpireIndex = 1,
                OsmosisType = "TechnologyForSale",
                Details = "Item=Technology_Era1_03, Choice=, AcceptCost=25, DiscardCost=0"
            });
            var gateReal = MandatoryDecisionService.EvaluateEndTurnGate(view, currentRound: 3, "done");
            Assert(!gateReal.AllowedToEndTurn && gateReal.BlockingItems.Any(b => b.Category == "CulturalOsmosis"),
                "Genuine actionable osmosis event must still trigger Hard Engine Lock.");
        });

        Run("12. Supervision Check #6/#7 Hot-Patch: ArmyFoodUpkeep Label & English Title Queue Resolution", () =>
        {
            var view = BuildBaseEra1View();
            view.Economy.TotalArmiesPopulation = 3;
            view.Settlements[0].FoodProduced = 14.0f;
            view.Settlements[0].PopulationConsumption = 6.1f;
            view.Settlements[0].GrowthNet = -4.9f;

            var (md, _) = TurnPromptAssembler.Assemble(view, new ManualRepository());
            Assert(md.Contains("ArmyFoodUpkeepAndMods=`-12.8` (EmpireArmiesPop=`3`)"),
                "City negative food residual with standing armies must report ArmyFoodUpkeepAndMods and EmpireArmiesPop.");
            string citiesPanel = EnginePanelInspector.InspectPanel(view, "cities", null);
            Assert(citiesPanel.Contains("ArmyFoodUpkeepAndMods=`-12.8` (EmpireArmiesPop=`3`)") &&
                   citiesPanel.Contains("Empire Army Food Upkeep Note"),
                "view_panel(cities) must also report ArmyFoodUpkeepAndMods and the army food upkeep header.");

            // Only exact engine definitions may create an order, even when a title is unique.
            view.Technology.AllTechnologies.Add(new TechnologyNodeDto
            {
                DefinitionName = "Technology_Era1_Irrigation",
                LocalizedName = "Irrigation",
                State = "Available",
                Cost = 100
            });
            view.Technology.AllTechnologies.Add(new TechnologyNodeDto
            {
                DefinitionName = "Technology_Era1_BronzeWorking",
                LocalizedName = "Bronze-working",
                State = "Available",
                Cost = 180
            });
            RejectQueueInput(view,true,new() { ["op"]="add",["tech"]="Irrigation" },"UnknownTechnology");
            RejectQueueInput(view,true,new() { ["op"]="add",["tech"]="Bronze-working" },"UnknownTechnology");
            var bronze = Tools.EditableQueueToolHandler.MakeQueuePlan(view,"id",
                new() { ["op"]="add",["tech"]="Technology_Era1_BronzeWorking" },true);
            Assert(bronze.Orders.Single().Parameters["technologyName"]=="Technology_Era1_BronzeWorking",
                "Changing an English title must not change the actual requested definition.");
        });

        Run("13. Supervision Check #9/#10 Hot-Patch: 10-Pop Pantheon Rule, Tier -1 Filter & Tier 1 Follower Progression", () =>
        {
            var view = BuildBaseEra1View();
            view.Religion.StateReligionIndex = -1;
            view.Religion.FirstReligionPopulationThreshold = 10;
            view.Religion.Tenets.Add(new TenetDto { DefinitionName = "ReligionTenet_Animist", TierIndex = -1, IsAvailable = true, OwnerReligionIndex = -1 });
            view.Religion.Tenets.Add(new TenetDto { DefinitionName = "ReligionTenet_Tier0_Tenet01", TierIndex = 0, IsAvailable = true, OwnerReligionIndex = -1 });
            view.Religion.Tenets.Add(new TenetDto { DefinitionName = "ReligionTenet_Tier1_Tenet01", TierIndex = 1, IsAvailable = true, OwnerReligionIndex = -1 });

            // At 5 Cities + 3 Armies = 8/10 Total Pop (exact T27 E1 state): Tier -1 hidden, Tier 0 marked Gated, pick_tenet pruned
            view.Economy.TotalCitiesPopulation = 5;
            view.Economy.TotalArmiesPopulation = 3;
            string relPanel8 = EnginePanelInspector.InspectPanel(view, "religion", null);
            Assert(!relPanel8.Contains("ReligionTenet_Animist"), "Internal Tier -1 Animist/Atheism entries must be hidden.");
            Assert(relPanel8.Contains("Gated (`8/10` Total Empire Pop)") && !relPanel8.Contains("SELECTABLE NOW"),
                "Religion panel at 8/10 pop must report Gated (8/10 Total Empire Pop), never AVAILABLE/SELECTABLE NOW.");

            // At 7 Cities + 3 Armies = 10/10 Total Pop: Tier 0 becomes SELECTABLE NOW
            view.Economy.TotalCitiesPopulation = 7;
            string relPanel10 = EnginePanelInspector.InspectPanel(view, "religion", null);
            Assert(relPanel10.Contains("SELECTABLE NOW (`pick_tenet`)"), "Tier 0 must become SELECTABLE NOW at 10/10 Total Empire Pop.");

            // Once Tier 0 is founded (StateReligionIndex=0, Tier=0), Tier 1 requires 25 Followers and MUST unlock at 25 Followers!
            view.Religion.StateReligionIndex = 0;
            view.Religion.Tenets[1].OwnerReligionIndex = 0;
            view.Religion.Tenets[1].IsAvailable = false;
            view.Religion.KnownReligions.Add(new ReligionSummaryDto
            {
                ReligionIndex = 0,
                Name = "Babylonian Polytheism",
                LeaderEmpireIndex = 0,
                FounderEmpireIndex = 0,
                Tier = 0,
                FollowersCount = 12
            });
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet", view).IsAvailable,
                "Tier 1 tenet must stay locked at 12/25 Followers.");
            view.Religion.KnownReligions[0].FollowersCount = 25;
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet", view).IsAvailable,
                "Tier 1 tenet must unlock once State Religion reaches 25 Followers (even while CurrentTierIndex == 0).");
        });

        Run("14. Supervision Check #12 Hot-Patch: FoW-Safe map_city Visibility Tag & Queued-Site Rule Notice", () =>
        {
            var view = BuildBaseEra1View();
            int fogTile = 13 * 76 + 37;
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 3, Name = "HarappaValley", OwnerEmpireIndex = 0, TotalTileCount = 28 });
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = fogTile, Column = 37, Row = 13, TerritoryIndex = 3, TerrainType = "TerrainType_StoneField", VisibilityState = "ExploredFogged" }
            };
            view.Settlements[0].AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Military",
                LocalizedName = "Stronghold",
                Category = "Extension",
                IsAvailable = true,
                ProductionCost = 95,
                IsPositionable = true, VisibilityConstraint = "True", VisibilityStatus = "Visible",
                ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                {
                    new() { TileIndex = fogTile, Column = 37, Row = 13, TerritoryIndex = 3 }
                }
            });
            string harappaPreview = LiveMapDatabase.ExecuteMapCity(view, "Terr#3", "Extension_Base_Military");
            Assert(harappaPreview.Contains("ExploredFogged") && harappaPreview.Contains("Placement Rules"),
                "map_city previewItem must accept Terr#N syntax and surface human-visible ExploredFogged state + queued-site placement rule without leaking FoW enemy presence.");
        });

        Run("15. Exploratory Bridge Stage & Proactive Feedback Charter in System Prompt, [L1], and Tool Schema", () =>
        {
            string sysPrompt = LlmResponseParser.BuildToolCallingSystemPrompt(0, "Nubians", 200, 4);
            Assert(sysPrompt.Contains("Exploratory Bridge Stage") &&
                   sysPrompt.Contains("early exploratory & evolutionary stage") &&
                   sysPrompt.Contains("strongly encouraged") &&
                   sysPrompt.Contains("rule_ambiguity"),
                "System prompt must explicitly communicate the exploratory bridge stage and actively encourage send_feedback.");

            var view = BuildBaseEra1View();
            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (md, _) = TurnPromptAssembler.Assemble(view, repo);
            Assert(md.Contains("Exploratory Bridge Stage — Active Feedback Encouraged") &&
                   md.Contains("rule_ambiguity"),
                "[L1] 00_core_rules_charter must reinforce the exploratory stage and proactive feedback encouragement.");

            bool hasSpec = TurnToolCatalog.TryGetSpec("send_feedback", out var spec);
            Assert(hasSpec && spec != null && spec.ShortDescription.Contains("exploratory-stage feedback channel"),
                "send_feedback tool spec must highlight exploratory-stage feedback encouragement.");
        });

        Run("16. Supervision Check #16 Hot-Patch: Prefix-Preserving replace, Trade Expeditions Embarkation & v0.3.0 Tier-0 Guard", () =>
        {
            // (a) A legacy replacement cannot clear or retype a banked row, even with an identical head.
            var queueView = ExplicitQueueView();
            var banked = queueView.Settlements[0].ConstructionQueue[0];
            banked.TargetTileIndex=1099;
            banked.InvestedProduction=85;
            foreach (string raw in new[] { "1099", "1251" })
                RejectQueueInput(queueView,false,new() { ["cityId"]="791",["op"]="replace",
                    ["items"]="[{\"item\":\"Quarter\",\"x\":"+raw+",\"y\":0}]" });
            Assert(banked.TargetTileIndex==1099 && banked.InvestedProduction==85,
                "Rejected site changes must retain the original queue and invested Industry.");

            // (b) Manuals 03 & 05 must document Trade Expeditions (NOT Sailing) for land-army coastal embarkation
            var repo = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            string ch03 = repo.ReadChapter("03")?.MarkdownContent ?? "";
            string ch05 = repo.ReadChapter("05")?.MarkdownContent ?? "";
            Assert(ch03.Contains("Trade Expeditions") && ch03.Contains("Technology_Era2_03") &&
                   ch05.Contains("Trade Expeditions") && ch05.Contains("does **not** embark land armies"),
                "Chapters 03 & 05 must state that Era 2 Trade Expeditions (not Era 1 Sailing) unlocks land-army embarkation.");

            // (c) Tier-0 Pantheon gating follows native CanCreateFirstReligion / population threshold (no mutable global flag)
            var view = BuildBaseEra1View();
            view.Religion.StateReligionIndex = -1;
            view.Economy.TotalCitiesPopulation = 5;
            view.Economy.TotalArmiesPopulation = 5;
            view.Religion.Tenets.Add(new TenetDto { DefinitionName = "ReligionTenet_Tier0_Tenet01", TierIndex = 0, IsAvailable = true, OwnerReligionIndex = -1 });
            view.Religion.CanCreateFirstReligion = false;
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet", view).IsAvailable,
                "Tier-0 pick_tenet must be gated when CanCreateFirstReligion is false.");
            string relPanelBlocked = EnginePanelInspector.InspectPanel(view, "religion", null);
            Assert(!relPanelBlocked.Contains("SELECTABLE NOW"), "Religion panel must not display SELECTABLE NOW on Tier 0 when CanCreateFirstReligion is false.");
            view.Religion.CanCreateFirstReligion = true;
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet", view).IsAvailable,
                "Tier-0 pick_tenet must be available when CanCreateFirstReligion is true and a Tier-0 tenet is open.");
        });

    }
}
