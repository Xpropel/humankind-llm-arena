using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;
using HumankindLLMBridge;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    [Flags]
    private enum Round08ABattleAttackFlags : uint
    {
        None = 0u,
        Invalid = 1u << 0,
        TooFar = 1u << 1,
        OutOfSight = 1u << 2,
        CannotAttack = 1u << 3,
        NoEnemyTarget = 1u << 16,
        NoOrderStacking = 1u << 22,
        CannotMeleeAttackHover = 1u << 24,
        BlockedByNeighbour = 1u << 29
    }

    [Flags]
    private enum Round08ASquadronFlags : ulong
    {
        None = 0UL,
        NoActionRemaining = 1UL << 6,
        SquadronLockedByBattle = 1UL << 10,
        TargetOutOfRange = 1UL << 39,
        CannotBombardAnAmbush = 1UL << 40
    }

    public static void RunDeepRound08ATests(Action<string, Action> run)
    {
        const string milBatRel = "src/HumankindLLMBridge/SandboxOrderDiagnostics.MilitaryAndBattle.cs";
        const string mainDiagRel = "src/HumankindLLMBridge/SandboxOrderDiagnostics.cs";
        const string fieldDiagRel = "src/HumankindLLMBridge/SandboxOrderDiagnostics.Field.cs";
        const string testRel = "src/HumankindArena.Orchestrator/Tests/DeepRound08AMilitaryBattleFailureFlagsTests.cs";

        run("DeepR8A-1: 100% coverage of every Military, Movement, Tactical Battle, Siege, Air Disband, Readiness, Report Ack & Turn-End Order* dispatched by the Bridge with IL-verified native validators and *FailureFlags helpers", () =>
        {
            Assert(V065FileExists(milBatRel), $"Missing new diagnostics partial: {milBatRel}");
            string mainDiag = V065Code(mainDiagRel);
            string fieldDiag = V065Code(fieldDiagRel);
            string milBat = V065Code(milBatRel);
            string milBatRaw = V065Source(milBatRel);
            string combined = mainDiag + "\n" + fieldDiag + "\n" + milBat;

            // Dynamic scan of EVERY `new Order*` dispatched across all Military/Battle/Air/Cursor/Readiness/Report/Core Bridge files.
            string[] orderFiles =
            {
                "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs",
                "src/HumankindLLMBridge/Orders/TacticalOrders.cs",
                "src/HumankindLLMBridge/Orders/PlayerBattleOrders.cs",
                "src/HumankindLLMBridge/Orders/AirDisband.cs",
                "src/HumankindLLMBridge/Orders/FieldOperations.cs",
                "src/HumankindLLMBridge/Orders/ArmyCursor.cs",
                "src/HumankindLLMBridge/Orders/ArmyReadiness.cs",
                "src/HumankindLLMBridge/Orders/PlayerReportOrders.cs",
                "src/HumankindLLMBridge/Orders/OrderExecutorCore.cs"
            };

            var rxNewOrder = new Regex(@"\bnew\s+(Order[A-Za-z0-9_]+)\b", RegexOptions.CultureInvariant);
            var discoveredOrders = new HashSet<string>(StringComparer.Ordinal);
            foreach (string rel in orderFiles)
            {
                string src = V065Code(rel);
                foreach (Match m in rxNewOrder.Matches(src))
                {
                    string name = m.Groups[1].Value;
                    if (string.Equals(name, "OrderValidationReading", StringComparison.Ordinal) ||
                        string.Equals(name, "OrderIdentity", StringComparison.Ordinal))
                        continue;
                    discoveredOrders.Add(name);
                }
            }
            Assert(discoveredOrders.Count >= 70,
                $"Expected >=70 dispatched Military/Battle/Movement/Siege/Air/Report/Core Order* classes, discovered {discoveredOrders.Count}.");

            // OrderFlyToAndMerge & OrderSplitAndFlyTo are subclasses of OrderFlyTo handled polymorphically in Field.cs (`x is OrderFlyToAndMerge` / `x is OrderSplitAndFlyTo`).
            var missingOrders = discoveredOrders
                .Where(o => !combined.Contains($"case {o} ", StringComparison.Ordinal) &&
                            !(fieldDiag.Contains($"is {o} ", StringComparison.Ordinal) &&
                              (string.Equals(o, "OrderFlyToAndMerge", StringComparison.Ordinal) ||
                               string.Equals(o, "OrderSplitAndFlyTo", StringComparison.Ordinal))))
                .OrderBy(o => o, StringComparer.Ordinal)
                .ToList();
            Assert(missingOrders.Count == 0,
                $"Uncovered Military/Battle/Movement/Siege/Air/Report/Core Order* class(es) in SandboxOrderDiagnostics: {string.Join(", ", missingOrders)}");

            // Verify all 46 previously uncovered Wave 2A Order* classes explicitly exist in MilitaryAndBattle.cs.
            string[] expectedWave2AOrders =
            {
                // Tactical Battle (11)
                "OrderBattleAttack",
                "OrderBattleMoveAndAttack",
                "OrderBattleMove",
                "OrderBattleMoveSwap",
                "OrderBattleChangeReserveUnitOrder",
                "OrderBattleEndDeployment",
                "OrderBattleEndRound",
                "OrderBattleEndUnitRound",
                "OrderBattleEndUnstack",
                "OrderBattleSwapDeployingUnit",
                "OrderBattleUnitConfirmDeployment",
                // Player Battle & Siege (7)
                "OrderBattleAbandonSiege",
                "OrderBattleConfirmation",
                "OrderBattleContinueSiege",
                "OrderBattleLaunchCityAssault",
                "OrderBattleResultAcknowledge",
                "OrderBattleSetInstantResolve",
                "OrderBattleStopWaitingForThirdPartyReinforcement",
                // Army Movement, Field Actions & Disband (Army + Air Squadron) (11)
                "OrderCancelArmyMovement",
                "OrderToggleAutoExplore",
                "OrderCutForest",
                "OrderDisbandUnits",
                "OrderRansack",
                "OrderSplitArmy",
                "OrderJoinBattle",
                "OrderGoToAndCreateBattle",
                "OrderGoToAndJoinBattle",
                "OrderGoToAndCutForest",
                "OrderGoTo",
                // Army Cursor Multi-Step GoTo (9)
                "OrderSplitAndGoTo",
                "OrderGoToAndMerge",
                "OrderGoToAndRansack",
                "OrderGoToAndStealTerritory",
                "OrderGoToAndStealTrade",
                "OrderGoToAndWatchCity",
                "OrderGoToAndManipulateCity",
                "OrderGoToAndDisruptDistrict",
                "OrderGoToAndExploitDistrict",
                // Army Readiness (2)
                "OrderChangeEntityAwakeState",
                "OrderFurtherActions",
                // Strike & Bombardment Report Acknowledgements (5)
                "OrderAcknowledgeBombardmentAftermath",
                "OrderAirStrikeStartAcknowledge",
                "OrderAirStrikeResultAcknowledge",
                "OrderArtilleryStrikeStartAcknowledge",
                "OrderArtilleryStrikeResultAcknowledge",
                // Turn End (1)
                "OrderEmpireReady"
            };
            foreach (string orderName in expectedWave2AOrders)
            {
                Assert(milBat.Contains($"case {orderName} ", StringComparison.Ordinal),
                    $"SandboxOrderDiagnostics.MilitaryAndBattle.cs must handle `case {orderName}`.");
                Assert(!mainDiag.Contains($"case {orderName} ", StringComparison.Ordinal) &&
                       !fieldDiag.Contains($"case {orderName} ", StringComparison.Ordinal),
                    $"Wave 2A order `{orderName}` must not duplicate an existing case in SandboxOrderDiagnostics.cs or Field.cs.");
            }

            // StopAction=true complements for agent/trade actions (Field.cs only matches `!x.StopAction`).
            foreach (string stopOrder in new[]
                     {
                         "OrderWatchCity", "OrderManipulateCity", "OrderExploitDistrict",
                         "OrderDisruptDistrict", "OrderStealTrade"
                     })
            {
                Assert(milBat.Contains($"case {stopOrder} ", StringComparison.Ordinal) &&
                       milBat.Contains(".StopAction:", StringComparison.Ordinal),
                    $"MilitaryAndBattle.cs must handle StopAction=true complement for `{stopOrder}` without clashing with Field.cs.");
            }

            // Exact OrderGoTo case must guard exact runtime type and appear AFTER all OrderGoTo subclasses.
            int exactGoToIdx = milBat.IndexOf("case OrderGoTo goTo when goTo.GetType() == typeof(OrderGoTo):", StringComparison.Ordinal);
            Assert(exactGoToIdx > 0, "OrderGoTo must guard exact type `goTo.GetType() == typeof(OrderGoTo)` so subclasses never fall through.");
            foreach (string sub in new[]
                     {
                         "OrderGoToAndCreateBattle", "OrderGoToAndJoinBattle", "OrderGoToAndCutForest",
                         "OrderSplitAndGoTo", "OrderGoToAndMerge", "OrderGoToAndRansack",
                         "OrderGoToAndStealTerritory", "OrderGoToAndStealTrade",
                         "OrderGoToAndWatchCity", "OrderGoToAndManipulateCity",
                         "OrderGoToAndDisruptDistrict", "OrderGoToAndExploitDistrict"
                     })
            {
                int subIdx = milBat.IndexOf($"case {sub} ", StringComparison.Ordinal);
                Assert(subIdx > 0 && subIdx < exactGoToIdx,
                    $"Subclass `case {sub}` must precede exact `case OrderGoTo` in ReadMilitaryAndBattle.");
            }

            // Verify every IL-verified read-only native helper source is wired verbatim.
            string[] expectedNativeSources =
            {
                "BattleUnit.CanAttack",
                "BattleUnit.CanMoveAndAttack",
                "BattleUnit.CanMove",
                "DepartmentOfBattles.GetCommonAttackFailureFlags",
                "DepartmentOfBattles.GetLockedByBattleOrderMoveFailureFlags",
                "DepartmentOfBattles.CheckBattleMove",
                "DepartmentOfBattles.GetCommonBattleReinforcementFailureFlag",
                "DepartmentOfBattles.GetBattleReinforcementFailureFlag",
                "Battle.CanEmpireLaunchAssault",
                "Battle.CanEmpireLaunchSortie",
                "DepartmentOfTransportation.ValidateOrderGoTo_ValidateArmy",
                "DepartmentOfTransportation.ValidateOrderGoTo_ValidatePath",
                "DepartmentOfTransportation.ValidateOrderGoTo_ValidateDestination",
                "DepartmentOfTransportation.ValidateOrderGoTo_ValidateReachableThisTurn",
                "DepartmentOfTransportation.ValidateBattleCreation",
                "DepartmentOfForeignAffairs.HasAttackDiplomaticAbility",
                "DepartmentOfDefense.FillCutForestFailureFlags",
                "DepartmentOfDefense.FillCutForestAtFailureFlags",
                "ArmyActionHelper.FillCommonArmyFailures",
                "ArmyActionHelper.FillDisbandUnitsFailures",
                "ArmyActionHelper.FillRansackFailures",
                "ArmyActionHelper.FillSleepUntilHealedFailures",
                "ArmyActionHelper.FillTransferUnitFailures_SourcePart",
                "ArmyActionHelper.FillTransferUnitFailures_TargetPart",
                "ArmyActionHelper.FillTransferUnitFailuresPerUnit",
                "SquadronActionHelper.FillDisbandUnitsFailures",
                "AffinityActionHelper.GetStealTerritoryFailureFlags",
                "AffinityActionHelper.GetStealTerritoryFailureFlagsAtTile",
                "AgentAncillary.GetCommonArmyInfiltrationFailureFlags",
                "StealingTradeAncillary.GetStealingTradeFailureFlags"
            };
            foreach (string source in expectedNativeSources)
            {
                Assert(milBatRaw.Contains($"\"{source}\"", StringComparison.Ordinal),
                    $"SandboxOrderDiagnostics.MilitaryAndBattle.cs must record native diagnostic source `{source}`.");
            }
        });

        run("DeepR8A-2: Strict IL-verified read-only safety, seat-isolation, FoW safety, zero mutating validators, zero LocalEmpire/EffectMapper/UISnapshots, and zero cross-partial static-init dependencies", () =>
        {
            string milBatCode = V065Code(milBatRel);
            string milBatRaw = V065Source(milBatRel);

            // Zero forbidden tokens even in raw text (including comments).
            Assert(!milBatRaw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !milBatRaw.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !milBatRaw.Contains("DefinitionInspector", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.MilitaryAndBattle.cs must contain ZERO LocalEmpire, EffectMapper, or DefinitionInspector tokens.");

            // Never invoke IL-verified mutating validators, shared PathfindEvaluationData/LineOfSightHelper scratch writers,
            // presentation snapshots, or FoW-unsafe target/trade-road/infiltration probes.
            string[] forbiddenCalls =
            {
                "UISnapshots",
                "GameSnapshot",
                "AllSettlementsWindowSnapshot",
                "ArmyCursorSnapshot",
                "PostAndTrackOrder",
                "PostAndWaitOrder",
                "PostAndTrackRequest",
                "ValidateOrderBattleAttack",
                "ValidateOrderBattleMoveAndAttack",
                "GetRangedAttackFailureFlags",
                "ValidateOrderSplitArmy",
                "ValidateOrderSplitAndGoTo",
                "ValidateOrderGoToAndMerge",
                "ValidateGoToAndMerge",
                "FillGoToAndCutForestFailureFlags",
                "GetStealingTradeTargetFailureFlags",
                "GetInfiltrableDistrictAt",
                "PathfindManager",
                "LineOfSightHelper",
                "BombardmentHelper",
                "pathfindEvaluationData",
                "workingUnits"
            };
            foreach (string forbidden in forbiddenCalls)
            {
                Assert(!milBatCode.Contains(forbidden, StringComparison.Ordinal),
                    $"SandboxOrderDiagnostics.MilitaryAndBattle.cs must never invoke/reference mutating or unsafe `{forbidden}`.");
            }

            // Required seat-ownership and FoW guards before native probing.
            foreach (string guard in new[]
                     {
                         "TryGetOwnBattleMilBat(",
                         "TryGetOwnBattleUnitMilBat(",
                         "IsVisibleBattleTileMilBat(",
                         "AreBattlePathStepsVisibleMilBat(",
                         "SafeForConfirmationLookupMilBat(",
                         "OwnArmy(seat,",
                         "TryOwnSquadronMilBat(seat,",
                         "AreOwnSelectedUnitsMilBat(",
                         "Visible(seat,",
                         "BattlePreviewOrders.TryResolveVisibleAttackTarget(",
                         "BattleReinforcementDtoExtensions.PublicJoinRefusal(",
                         "IsOwnAirStrikeParticipantMilBat(",
                         "IsOwnArtilleryStrikeParticipantMilBat(",
                         "SeatBattleSight.Read("
                     })
            {
                Assert(milBatCode.Contains(guard, StringComparison.Ordinal),
                    $"SandboxOrderDiagnostics.MilitaryAndBattle.cs is missing required seat/FoW guard `{guard}`.");
            }

            // Zero cross-partial static-init dependencies across ALL SandboxOrderDiagnostics*.cs files.
            string bridgeDir = Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge");
            var diagFiles = Directory.GetFiles(bridgeDir, "SandboxOrderDiagnostics*.cs")
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Select(p => (Path.GetFileName(p), File.ReadAllText(p)))
                .ToList();
            Assert(diagFiles.Count >= 6,
                $"Expected >=6 SandboxOrderDiagnostics*.cs files, found {diagFiles.Count}.");

            var violations = FindCrossPartialStaticInitViolations(diagFiles);
            Assert(violations.Count == 0,
                $"Cross-partial or forward static-init violation across SandboxOrderDiagnostics*.cs:\n{string.Join("\n", violations)}");

            // Every static readonly reflection handle in MilitaryAndBattle.cs must carry the local *MilBat suffix.
            var localDecls = ExtractStaticReadonlyDecls(new[]
            {
                ("SandboxOrderDiagnostics.MilitaryAndBattle.cs", milBatRaw)
            });
            Assert(localDecls.Count >= 65,
                $"Expected >=65 local *MilBat static readonly handles, found {localDecls.Count}.");
            var badNames = localDecls.Where(d => !d.FieldName.EndsWith("MilBat", StringComparison.Ordinal)).ToList();
            Assert(badNames.Count == 0,
                $"Every static readonly handle in MilitaryAndBattle.cs must use *MilBat suffix: {string.Join(", ", badNames.Select(b => b.FieldName))}");
        });

        run("DeepR8A-3: Strict Round 8A line cap (<= 980 lines), exact ReadMilitaryAndBattle entry signature, System.Math qualification, and zero forbidden legacy gain token", () =>
        {
            string legacyGain = "Estimated" + "Gain";
            foreach (string rel in new[] { milBatRel, testRel })
            {
                Assert(V065FileExists(rel), $"Missing Round 8A file: {rel}");
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= 980, $"{rel} has {lines} lines (strict ceiling 980).");
                string raw = V065Source(rel);
                Assert(!raw.Contains(legacyGain, StringComparison.Ordinal),
                    $"{rel} must never contain the forbidden legacy gain token.");
            }

            string code = V065Code(milBatRel);
            Assert(code.Contains("internal static partial class SandboxOrderDiagnostics", StringComparison.Ordinal) &&
                   code.Contains("internal static void ReadMilitaryAndBattle(List<OrderValidationReading> rows, int seat, Order order)", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.MilitaryAndBattle.cs must expose exact entry signature ReadMilitaryAndBattle(List<OrderValidationReading> rows, int seat, Order order).");

            // Verify no unqualified `Math.` (must be `System.Math.` to avoid Amplitude.Mercury.Math ambiguity).
            var bareMath = Regex.Matches(code, @"(?<!System\.)\bMath\.", RegexOptions.CultureInvariant);
            Assert(bareMath.Count == 0, $"Found {bareMath.Count} unqualified Math.* call(s) in {milBatRel}; qualify as System.Math.");
        });

        run("DeepR8A-4: Orchestrator FormatHardFailure surfaces Tactical Battle and Siege failure flags, per-unit OwnUnitId attribution, and bool-only rejection verdicts", () =>
        {
            // (a) Tactical Battle Attack rejected with BattleAttackFailureFlags + OwnUnitId attribution.
            var attackRes = new GameActionResultDto
            {
                ActionId = "bat-atk-1",
                ActionType = "battle_tactical",
                Succeeded = false,
                OrderType = "OrderBattleAttack",
                OrderResponse = "Invalid",
                PostOrderResponse = "Invalid",
                ValidationStatus = "Rechecked",
                ValidationFrame = 910,
                Message = "Order OrderBattleAttack returned Invalid.",
                EngineFailureFlags = new List<string> { "BlockedByNeighbour" },
                ValidationReadings = new List<OrderValidationReading>
                {
                    new() { Source = "BattleUnit.CanAttack", Accepted = true, OwnUnitId = 4401UL },
                    new()
                    {
                        Source = "DepartmentOfBattles.GetCommonAttackFailureFlags",
                        OwnUnitId = 4401UL,
                        Masks = new List<EngineFlags>
                        {
                            new() { EnumType = "BattleAttackFailureFlags", MaskHex = "0x20000000", Names = new[] { "BlockedByNeighbour" } }
                        }
                    }
                }
            };
            string attackHard = SimulationOrderToolHandler.FormatHardFailure(
                new GameActionCommandDto { ActionId = "bat-atk-1", ActionType = "battle_tactical" }, attackRes);
            Assert(attackHard.Contains("Engine validation [BlockedByNeighbour].", StringComparison.Ordinal) &&
                   attackHard.Contains("Per-unit validation [unit=4401: BlockedByNeighbour].", StringComparison.Ordinal),
                $"Expected tactical attack failure flags and per-unit attribution. Got:\n{attackHard}");

            // (b) Tactical Battle MoveAndAttack rejected by NoOrderStacking + CheckBattleMove=false.
            var moveAtkRes = new GameActionResultDto
            {
                ActionId = "bat-ma-1",
                ActionType = "battle_tactical",
                Succeeded = false,
                OrderType = "OrderBattleMoveAndAttack",
                OrderResponse = "Invalid",
                PostOrderResponse = "Invalid",
                ValidationStatus = "Rechecked",
                ValidationFrame = 911,
                Message = "Order OrderBattleMoveAndAttack returned Invalid.",
                EngineFailureFlags = new List<string> { "NoOrderStacking" },
                ValidationReadings = new List<OrderValidationReading>
                {
                    new() { Source = "BattleUnit.CanMoveAndAttack", Accepted = true, OwnUnitId = 4402UL },
                    new()
                    {
                        Source = "DepartmentOfBattles.GetLockedByBattleOrderMoveFailureFlags",
                        OwnUnitId = 4402UL,
                        Masks = new List<EngineFlags>
                        {
                            new() { EnumType = "BattleAttackFailureFlags", MaskHex = "0x400000", Names = new[] { "NoOrderStacking" } }
                        }
                    },
                    new() { Source = "DepartmentOfBattles.CheckBattleMove", Accepted = false, OwnUnitId = 4402UL }
                }
            };
            string moveAtkHard = SimulationOrderToolHandler.FormatHardFailure(
                new GameActionCommandDto { ActionId = "bat-ma-1", ActionType = "battle_tactical" }, moveAtkRes);
            Assert(moveAtkHard.Contains("Engine validation [NoOrderStacking].", StringComparison.Ordinal) &&
                   moveAtkHard.Contains("unit=4402: NoOrderStacking", StringComparison.Ordinal),
                $"Expected tactical MoveAndAttack NoOrderStacking + unit attribution. Got:\n{moveAtkHard}");

            // (c) Siege Launch City Assault / Sortie rejection surfaces ValidateOrderBattleLaunchCityAssault + Battle.CanEmpireLaunchSortie.
            var sortieRes = new GameActionResultDto
            {
                ActionId = "siege-sortie-1",
                ActionType = "manage_siege",
                Succeeded = false,
                OrderType = "OrderBattleLaunchCityAssault",
                OrderResponse = "Invalid",
                PostOrderResponse = "Invalid",
                ValidationStatus = "Rechecked",
                ValidationFrame = 912,
                Message = "Order OrderBattleLaunchCityAssault returned Invalid.",
                EngineFailureFlags = null,
                ValidationReadings = new List<OrderValidationReading>
                {
                    new() { Source = "DepartmentOfBattles.ValidateOrderBattleLaunchCityAssault", Accepted = false },
                    new() { Source = "Battle.CanEmpireLaunchSortie", Accepted = false }
                }
            };
            string sortieHard = SimulationOrderToolHandler.FormatHardFailure(
                new GameActionCommandDto { ActionId = "siege-sortie-1", ActionType = "manage_siege" }, sortieRes);
            Assert(sortieHard.Contains("DepartmentOfBattles.ValidateOrderBattleLaunchCityAssault: Accepted=false", StringComparison.Ordinal) &&
                   sortieHard.Contains("Battle.CanEmpireLaunchSortie: Accepted=false", StringComparison.Ordinal),
                $"Expected siege sortie verdicts in FormatHardFailure. Got:\n{sortieHard}");

            // (d) Bool-only Tactical & Siege verdicts render cleanly with zero blank diagnostics.
            (string ActionType, string OrderType, string Source)[] battleBoolCases =
            {
                ("battle_tactical", "OrderBattleEndUnstack", "DepartmentOfBattles.ValidateOrderBattleEndUnstack"),
                ("battle_tactical", "OrderBattleSwapDeployingUnit", "DepartmentOfBattles.ValidateOrderBattleSwapDeployingUnit"),
                ("battle_tactical", "OrderBattleMoveSwap", "DepartmentOfBattles.ValidateOrderBattleMoveSwap"),
                ("confirm_battle", "OrderBattleConfirmation", "DepartmentOfBattles.ValidateOrderBattleConfirmation"),
                ("manage_siege", "OrderBattleContinueSiege", "DepartmentOfBattles.ValidateOrderBattleContinueSiege"),
                ("manage_siege", "OrderBattleAbandonSiege", "DepartmentOfBattles.ValidateOrderBattleAbandonSiege"),
                ("stop_waiting_third_party", "OrderBattleStopWaitingForThirdPartyReinforcement", "DepartmentOfBattles.ValidateOrderBattleStopWaitingForThirdPartyReinforcement")
            };
            foreach (var (actionType, orderType, source) in battleBoolCases)
            {
                var res = new GameActionResultDto
                {
                    ActionId = "b-" + orderType,
                    ActionType = actionType,
                    Succeeded = false,
                    OrderType = orderType,
                    OrderResponse = "Invalid",
                    PostOrderResponse = "Invalid",
                    ValidationStatus = "Rechecked",
                    Message = $"Order {orderType} returned Invalid.",
                    ValidationReadings = new List<OrderValidationReading>
                    {
                        new() { Source = source, Accepted = false }
                    }
                };
                string formatted = SimulationOrderToolHandler.FormatHardFailure(
                    new GameActionCommandDto { ActionId = res.ActionId, ActionType = actionType }, res);
                Assert(formatted.Contains($"Validation verdict [{source}: Accepted=false].", StringComparison.Ordinal),
                    $"FormatHardFailure must surface `{source}: Accepted=false`. Got:\n{formatted}");
            }
        });

        run("DeepR8A-5: Orchestrator FormatHardFailure renders Movement, Split/Merge, Reinforce, Cut Forest, Ransack, Readiness, and Air/Army Disband failure flags cleanly", () =>
        {
            // (a) Air Squadron disband rejection surfaces SquadronActionHelper.FillDisbandUnitsFailures.
            var airDisbandRes = new GameActionResultDto
            {
                ActionId = "air-disband-1",
                ActionType = "disband_air_units",
                Succeeded = false,
                OrderType = "OrderDisbandUnits",
                OrderResponse = "Invalid",
                PostOrderResponse = "Invalid",
                ValidationStatus = "Rechecked",
                ValidationFrame = 920,
                Message = "Order OrderDisbandUnits returned Invalid.",
                EngineFailureFlags = new List<string> { "SquadronLockedByBattle" },
                ValidationReadings = new List<OrderValidationReading>
                {
                    new() { Source = "DepartmentOfDefense.ValidateOrderDisbandUnits", Accepted = false },
                    new()
                    {
                        Source = "SquadronActionHelper.FillDisbandUnitsFailures",
                        Masks = new List<EngineFlags>
                        {
                            new() { EnumType = "SquadronActionFailureFlags", MaskHex = "0x400", Names = new[] { "SquadronLockedByBattle" } }
                        }
                    }
                }
            };
            string airHard = SimulationOrderToolHandler.FormatHardFailure(
                new GameActionCommandDto { ActionId = "air-disband-1", ActionType = "disband_air_units" }, airDisbandRes);
            Assert(airHard.Contains("Engine validation [SquadronLockedByBattle].", StringComparison.Ordinal),
                $"Expected SquadronLockedByBattle on air disband failure. Got:\n{airHard}");

            // (b) Army movement rejection surfaces ValidateOrderGoTo_ValidateDestination=false + ArmyActionHelper.FillCommonArmyFailures.
            var moveRes = new GameActionResultDto
            {
                ActionId = "move-1",
                ActionType = "move_army",
                Succeeded = false,
                OrderType = "OrderGoTo",
                OrderResponse = "Invalid",
                PostOrderResponse = "Invalid",
                ValidationStatus = "Rechecked",
                ValidationFrame = 921,
                Message = "Order OrderGoTo returned Invalid.",
                EngineFailureFlags = new List<string>(),
                ValidationReadings = new List<OrderValidationReading>
                {
                    new() { Source = "DepartmentOfTransportation.ValidateOrderGoTo_ValidateArmy", Accepted = true },
                    new() { Source = "DepartmentOfTransportation.ValidateOrderGoTo_ValidatePath", Accepted = true },
                    new() { Source = "DepartmentOfTransportation.ValidateOrderGoTo_ValidateDestination", Accepted = false },
                    new() { Source = "DepartmentOfTransportation.ValidateOrderGoTo", Accepted = false }
                }
            };
            string moveHard = SimulationOrderToolHandler.FormatHardFailure(
                new GameActionCommandDto { ActionId = "move-1", ActionType = "move_army" }, moveRes);
            Assert(moveHard.Contains("DepartmentOfTransportation.ValidateOrderGoTo_ValidateDestination: Accepted=false", StringComparison.Ordinal) &&
                   moveHard.Contains("DepartmentOfTransportation.ValidateOrderGoTo: Accepted=false", StringComparison.Ordinal),
                $"Expected OrderGoTo destination/order rejection verdicts. Got:\n{moveHard}");

            // (c) Army Split / GoToAndMerge rejection surfaces FillTransferUnitFailures_TargetPart + per-unit OwnUnitId attribution.
            var splitRes = new GameActionResultDto
            {
                ActionId = "split-1",
                ActionType = "split_army",
                Succeeded = false,
                OrderType = "OrderSplitArmy",
                OrderResponse = "Invalid",
                PostOrderResponse = "Invalid",
                ValidationStatus = "Rechecked",
                ValidationFrame = 922,
                Message = "Order OrderSplitArmy returned Invalid.",
                EngineFailureFlags = new List<string> { "NotEnoughMovement" },
                ValidationReadings = new List<OrderValidationReading>
                {
                    new()
                    {
                        Source = "ArmyActionHelper.FillTransferUnitFailuresPerUnit",
                        OwnUnitId = 7701UL,
                        Masks = new List<EngineFlags>
                        {
                            new() { EnumType = "ArmyActionFailureFlags_Part1", MaskHex = "0x8000", Names = new[] { "NotEnoughMovement" } }
                        }
                    }
                }
            };
            string splitHard = SimulationOrderToolHandler.FormatHardFailure(
                new GameActionCommandDto { ActionId = "split-1", ActionType = "split_army" }, splitRes);
            Assert(splitHard.Contains("Engine validation [NotEnoughMovement].", StringComparison.Ordinal) &&
                   splitHard.Contains("Per-unit validation [unit=7701: NotEnoughMovement].", StringComparison.Ordinal),
                $"Expected split army per-unit movement failure. Got:\n{splitHard}");

            // (d) Reinforcement, Cut Forest, Ransack, and SleepUntilHealed native failure flags surface cleanly.
            (string ActionType, string OrderType, string Source, string EnumType, string FlagName)[] fieldFlagCases =
            {
                ("reinforce_battle", "OrderJoinBattle", "DepartmentOfBattles.GetBattleReinforcementFailureFlag", "BattleReinforcementFailureFlags", "CannotIncludeRetreatingArmy"),
                ("cut_forest", "OrderCutForest", "DepartmentOfDefense.FillCutForestAtFailureFlags", "ArmyActionFailureFlags_Part1", "InvalidTerrain"),
                ("ransack_tile", "OrderRansack", "ArmyActionHelper.FillRansackFailures", "ArmyActionFailureFlags_Part1", "DiplomaticAbilityCannotRansack"),
                ("change_army_awake_state", "OrderChangeEntityAwakeState", "ArmyActionHelper.FillSleepUntilHealedFailures", "ArmyActionFailureFlags_Part1", "FullLifeUnitCantBeHealed")
            };
            foreach (var (actionType, orderType, source, enumType, flagName) in fieldFlagCases)
            {
                var res = new GameActionResultDto
                {
                    ActionId = "f-" + orderType,
                    ActionType = actionType,
                    Succeeded = false,
                    OrderType = orderType,
                    OrderResponse = "Invalid",
                    PostOrderResponse = "Invalid",
                    ValidationStatus = "Rechecked",
                    Message = $"Order {orderType} returned Invalid.",
                    EngineFailureFlags = new List<string> { flagName },
                    ValidationReadings = new List<OrderValidationReading>
                    {
                        new()
                        {
                            Source = source,
                            Masks = new List<EngineFlags>
                            {
                                new() { EnumType = enumType, MaskHex = "0x800", Names = new[] { flagName } }
                            }
                        }
                    }
                };
                string formatted = SimulationOrderToolHandler.FormatHardFailure(
                    new GameActionCommandDto { ActionId = res.ActionId, ActionType = actionType }, res);
                Assert(formatted.Contains($"Engine validation [{flagName}].", StringComparison.Ordinal),
                    $"FormatHardFailure must surface `{flagName}` for `{orderType}`. Got:\n{formatted}");
            }
        });

        run("DeepR8A-6: NativeFlags high-bit decoding and BattleReinforcementDtoExtensions.PublicJoinRefusal FoW redaction invariants hold for Battle, Reinforcement & Squadron flags", () =>
        {
            // (a) BattleAttackFailureFlags multi-bit lossless decoding.
            var atkMask = NativeFlags.Read(Round08ABattleAttackFlags.TooFar | Round08ABattleAttackFlags.BlockedByNeighbour);
            Assert(atkMask != null &&
                   atkMask.Names.Contains("TooFar", StringComparer.Ordinal) &&
                   atkMask.Names.Contains("BlockedByNeighbour", StringComparer.Ordinal) &&
                   string.Equals(atkMask.MaskHex, "0x20000002", StringComparison.Ordinal),
                $"Expected lossless BattleAttackFailureFlags mask; got {atkMask?.MaskHex}.");

            // (b) SquadronActionFailureFlags high-bit (>32-bit) lossless decoding + sensitive Ambush redaction.
            var sqHigh = NativeFlags.Read(Round08ASquadronFlags.SquadronLockedByBattle | Round08ASquadronFlags.TargetOutOfRange);
            Assert(sqHigh != null &&
                   sqHigh.Names.Contains("SquadronLockedByBattle", StringComparer.Ordinal) &&
                   sqHigh.Names.Contains("TargetOutOfRange", StringComparer.Ordinal) &&
                   string.Equals(sqHigh.MaskHex, "0x8000000400", StringComparison.Ordinal),
                $"Expected lossless 64-bit SquadronActionFailureFlags mask; got {sqHigh?.MaskHex}.");
            Assert(NativeFlags.Read(Round08ASquadronFlags.CannotBombardAnAmbush | Round08ASquadronFlags.NoActionRemaining) == null,
                "Sensitive CannotBombardAnAmbush flag must be redacted to null by NativeFlags.Read.");

            // (c) BattleReinforcementDtoExtensions.PublicJoinRefusal accepts public own-action flags and rejects concealed occupancy / foreign unlock / ambush flags.
            foreach (string allowed in new[] { "ActionLocked", "InvalidBattle", "InvalidPosition", "NotYourTurn", "CannotIncludeRetreatingArmy", "CannotJoinInnerAreaOfBattle", "ArmyAlreadyInBattle" })
            {
                var ef = new EngineFlags { EnumType = "BattleReinforcementFailureFlags", MaskHex = "0x2", Names = new[] { allowed } };
                Assert(BattleReinforcementDtoExtensions.PublicJoinRefusal(ef),
                    $"PublicJoinRefusal should allow public own-action flag `{allowed}`.");
            }
            foreach (string secret in new[] { "OccupiedPosition", "OtherActionLocked", "CannotJoinAmbushBattle", "CannotJoinParticipant", "CannotJoinAgainstOtherParticipant" })
            {
                var ef = new EngineFlags { EnumType = "BattleReinforcementFailureFlags", MaskHex = "0x10", Names = new[] { secret } };
                Assert(!BattleReinforcementDtoExtensions.PublicJoinRefusal(ef),
                    $"PublicJoinRefusal MUST block FoW/foreign-sensitive reinforcement flag `{secret}`.");
            }
        });
    }
}
