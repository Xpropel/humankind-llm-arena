using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static void RunDeepRound07ATests(Action<string, Action> run)
    {
        run("DeepR7A-1: SandboxOrderDiagnostics.CityAndEconomy covers every uncovered City/Economy/Expansion/Queue/Workforce/Deposit Order* class and IL-verified native *FailureFlags helper", () =>
        {
            string mainDiag = V065Code("src/HumankindLLMBridge/SandboxOrderDiagnostics.cs");
            string cityEcon = V065Code("src/HumankindLLMBridge/SandboxOrderDiagnostics.CityAndEconomy.cs");
            string combined = mainDiag + "\n" + cityEcon;

            // Every Order* instantiated in SettlementAndEconomyOrders, DepositOrders, and SpawnPositionOrders
            // must be explicitly diagnosed in either SandboxOrderDiagnostics.cs or SandboxOrderDiagnostics.CityAndEconomy.cs.
            var rxNewOrder = new Regex(@"\bnew\s+(Order[A-Za-z0-9_]+)\b", RegexOptions.CultureInvariant);
            var discoveredOrders = new HashSet<string>(StringComparer.Ordinal);
            foreach (string rel in new[]
                     {
                         "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs",
                         "src/HumankindLLMBridge/Orders/DepositOrders.cs",
                         "src/HumankindLLMBridge/Orders/SpawnPositionOrders.cs"
                     })
            {
                string src = V065Code(rel);
                foreach (Match m in rxNewOrder.Matches(src))
                {
                    string name = m.Groups[1].Value;
                    if (string.Equals(name, "OrderValidationReading", StringComparison.Ordinal)) continue;
                    discoveredOrders.Add(name);
                }
            }
            Assert(discoveredOrders.Count >= 28,
                $"Expected >=28 dispatched City/Economy/Deposit/Spawn Order* classes, discovered {discoveredOrders.Count}.");

            var missingOrders = discoveredOrders
                .Where(o => !combined.Contains($"case {o} ", StringComparison.Ordinal))
                .OrderBy(o => o, StringComparer.Ordinal)
                .ToList();
            Assert(missingOrders.Count == 0,
                $"Uncovered City/Economy/Deposit/Spawn Order* class(es) in SandboxOrderDiagnostics: {string.Join(", ", missingOrders)}");

            // Verify all 27 Wave 1A Order* cases explicitly exist in SandboxOrderDiagnostics.CityAndEconomy.cs.
            string[] expectedWave1AOrders =
            {
                "OrderSettlementEvolveToCity",
                "OrderAttachTerritoryToCity",
                "OrderDetachTerritoryFromCity",
                "OrderMergeCityIntoCity",
                "OrderBuyNeighbourTerritoryWithMoney",
                "OrderLiberateSettlement",
                "OrderChangeCapital",
                "OrderSettlementStartProcession",
                "OrderSettlementLaunchInquisition",
                "OrderSettlementBanishPopulation",
                "OrderSacrificePopulation",
                "OrderRemoveSettlementImprovement",
                "OrderRenameSimulationEntity",
                "OrderToggleIndustryModeAt",
                "OrderToggleScienceModeAt",
                "OrderChangeUnitSpawnPosition",
                "OrderSetAssignmentPolicyDefinition",
                "OrderSetAssignmentPolicyExpert",
                "OrderMoveWorkplacePopulation",
                "OrderChangeWorkplacePopulation",
                "OrderRemoveConstructionAt",
                "OrderRemoveConstructionByGuid",
                "OrderRemoveConstructionsByName",
                "OrderMoveConstructionInConstructionQueue",
                "OrderRemoveTechnologyAt",
                "OrderResourceDepositInvestment",
                "OrderResourceDepositInvestmentBuyout"
            };
            foreach (string orderName in expectedWave1AOrders)
            {
                Assert(cityEcon.Contains($"case {orderName} ", StringComparison.Ordinal),
                    $"SandboxOrderDiagnostics.CityAndEconomy.cs must handle `case {orderName}`.");
            }

            // Verify every IL-verified read-only native *FailureFlags / Can* / Check* / Fill* / Compute* helper is wired.
            string[] expectedNativeHelpers =
            {
                "DepartmentOfTheInterior.CanEvolveToCity",
                "DepartmentOfTheInterior.CanCityAttachTerritories",
                "DepartmentOfTheInterior.CanTerritoryBeAttachedToCity",
                "DepartmentOfTheInterior.CanDetachTerritoryFromCity",
                "DepartmentOfTheInterior.CanCityAbsorbOtherCities",
                "DepartmentOfTheInterior.CanCityBeMergedIntoCity",
                "AffinityActionHelper.GetForeignTerritoryBuyoutFailureFlags",
                "DepartmentOfTheInterior.CanLiberateSettlement",
                "DepartmentOfTheInterior.CanDetachAllTerritories",
                "DepartmentOfTheInterior.CanChangeCapital",
                "DepartmentOfTheInterior.CanStartProcessionOnSettlement",
                "DepartmentOfTheInterior.CanSettlementDoInquisition",
                "DepartmentOfTheInterior.CanSettlementBanishPopulation",
                "DepartmentOfTheInterior.CanSettlementSacrificePopulation",
                "DepartmentOfTheInterior.GetCityModeFailureFlags",
                "ConstructibleHelper.CheckSpawnPosition",
                "Settlement.GetCanBeRenamedByFailureFlags",
                "ArmyActionHelper.FillRenameFailures",
                "SquadronActionHelper.FillRenameFailures",
                "UnitHelper.FillCanEmpireRenamedUnitFailureFlags",
                "ReligionManager.CanReligionBeRenamedBy",
                "DepartmentOfCulture.GetResourceDepositInvestmentGlobalFailures",
                "DepartmentOfCulture.ComputeResourceDepositInvestmentInfos.FailureFlags",
                "DepartmentOfCulture.ComputeResourceDepositInvestmentInfos.AffinityFailureFlags"
            };
            string cityEconRaw = V065Source("src/HumankindLLMBridge/SandboxOrderDiagnostics.CityAndEconomy.cs");
            foreach (string helper in expectedNativeHelpers)
            {
                Assert(cityEconRaw.Contains($"\"{helper}\"", StringComparison.Ordinal),
                    $"SandboxOrderDiagnostics.CityAndEconomy.cs must record native diagnostic source `{helper}`.");
            }
        });

        run("DeepR7A-2: Strict seat-isolation, FoW safety, zero LocalEmpire/EffectMapper/UISnapshot/mutation, and zero cross-partial static-init dependencies", () =>
        {
            string cityEconCode = V065Code("src/HumankindLLMBridge/SandboxOrderDiagnostics.CityAndEconomy.cs");
            string cityEconRaw = V065Source("src/HumankindLLMBridge/SandboxOrderDiagnostics.CityAndEconomy.cs");

            // Forbidden tokens in comment-stripped code (and LocalEmpire/EffectMapper even in raw text).
            Assert(!cityEconRaw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !cityEconRaw.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !cityEconRaw.Contains("DefinitionInspector", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.CityAndEconomy.cs must contain ZERO LocalEmpire, EffectMapper, or DefinitionInspector tokens.");

            foreach (string forbidden in new[]
                     {
                         "UISnapshots",
                         "AllSettlementsWindowSnapshot",
                         "SettlementCursorSnapshot",
                         "PostAndTrackOrder",
                         "PostAndWaitOrder",
                         "PostAndTrackRequest",
                         "ValidateOrderResourceDepositInvestment",
                         "ValidateOrderResourceDepositInvestmentBuyout",
                         "workingDepositInvestmentInfo"
                     })
            {
                Assert(!cityEconCode.Contains(forbidden, StringComparison.Ordinal),
                    $"SandboxOrderDiagnostics.CityAndEconomy.cs must never invoke/reference `{forbidden}`.");
            }

            // Ownership & FoW guards must gate every native city/territory/spawn/rename/deposit probe.
            foreach (string guard in new[]
                     {
                         "OwnedCity(seat,",
                         "OwnExploredTerritory(seat,",
                         "IsExploredBuyoutTerritoryCityEcon(seat,",
                         "IsVisibleCityPlacement(",
                         "OwnArmy(seat,",
                         "TryOwnCollection(seat,",
                         "IsObservedDepositCityEcon(seat,",
                         "ComputeTerritoryExploredPercentage(",
                         "IsPositionExploredFor(",
                         "IsPositionVisibleFor(",
                         "resInfo.HasAppeared",
                         "resInfo.IsDiscovered",
                         "link.IsKnown"
                     })
            {
                Assert(cityEconCode.Contains(guard, StringComparison.Ordinal),
                    $"SandboxOrderDiagnostics.CityAndEconomy.cs is missing required seat/FoW guard `{guard}`.");
            }

            // Zero cross-partial static-init dependencies across ALL SandboxOrderDiagnostics*.cs files.
            string bridgeDir = Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge");
            var diagFiles = Directory.GetFiles(bridgeDir, "SandboxOrderDiagnostics*.cs")
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Select(p => (Path.GetFileName(p), File.ReadAllText(p)))
                .ToList();
            Assert(diagFiles.Count >= 5,
                $"Expected >=5 SandboxOrderDiagnostics*.cs files, found {diagFiles.Count}.");

            var violations = FindCrossPartialStaticInitViolations(diagFiles);
            Assert(violations.Count == 0,
                $"Cross-partial static-init violation across SandboxOrderDiagnostics*.cs:\n{string.Join("\n", violations)}");

            // Every static readonly reflection handle in CityAndEconomy must carry the local *CityEcon suffix.
            var localDecls = ExtractStaticReadonlyDecls(new[]
            {
                ("SandboxOrderDiagnostics.CityAndEconomy.cs", cityEconRaw)
            });
            Assert(localDecls.Count >= 35,
                $"Expected >=35 local *CityEcon static readonly handles, found {localDecls.Count}.");
            var badNames = localDecls.Where(d => !d.FieldName.EndsWith("CityEcon", StringComparison.Ordinal)).ToList();
            Assert(badNames.Count == 0,
                $"Every static readonly handle in CityAndEconomy must use *CityEcon suffix: {string.Join(", ", badNames.Select(b => b.FieldName))}");
        });

        run("DeepR7A-3: Strict Round 7A line cap (<= 980 lines) and ReadCityAndEconomy entry signature contract", () =>
        {
            string[] ownedFiles =
            {
                "src/HumankindLLMBridge/SandboxOrderDiagnostics.CityAndEconomy.cs",
                "src/HumankindArena.Orchestrator/Tests/DeepRound07ACityEconomyFailureFlagsTests.cs"
            };
            foreach (string rel in ownedFiles)
            {
                Assert(V065FileExists(rel), $"Missing Round 7A file: {rel}");
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= 980, $"{rel} has {lines} lines (strict ceiling 980).");
            }

            string code = V065Code("src/HumankindLLMBridge/SandboxOrderDiagnostics.CityAndEconomy.cs");
            Assert(code.Contains("internal static partial class SandboxOrderDiagnostics", StringComparison.Ordinal) &&
                   code.Contains("internal static void ReadCityAndEconomy(List<OrderValidationReading> rows, int seat, Order order)", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.CityAndEconomy.cs must expose exact entry signature ReadCityAndEconomy(List<OrderValidationReading> rows, int seat, Order order).");
        });

        run("DeepR7A-4: Orchestrator FormatHardFailure & FormatValidationDiagnostics render City Admin, Expansion, Affinity Mode, Spawn Position, Deposit Investment, and Rename failure flags cleanly", () =>
        {
            // (a) City Admin failure with native FailureFlags mask (OrderSacrificePopulation).
            var sacrificeRes = new GameActionResultDto
            {
                ActionId = "city-sac-1",
                ActionType = "settlement_sacrifice",
                Succeeded = false,
                OrderType = "OrderSacrificePopulation",
                OrderResponse = "Invalid",
                PostOrderResponse = "Invalid",
                ValidationStatus = "Rechecked",
                ValidationFrame = 410,
                Message = "Order OrderSacrificePopulation returned Invalid.",
                EngineFailureFlags = new List<string> { "NotEnoughPopulation" },
                ValidationReadings = new List<OrderValidationReading>
                {
                    new() { Source = "DepartmentOfTheInterior.ValidateOrderSacrificePopulation", Accepted = false },
                    new()
                    {
                        Source = "DepartmentOfTheInterior.CanSettlementSacrificePopulation",
                        Masks = new List<EngineFlags>
                        {
                            new() { EnumType = "FailureFlags", MaskHex = "0x400", Names = new[] { "NotEnoughPopulation" } }
                        }
                    }
                }
            };
            string sacHard = SimulationOrderToolHandler.FormatHardFailure(
                new GameActionCommandDto { ActionId = "city-sac-1", ActionType = "settlement_sacrifice" },
                sacrificeRes);
            Assert(sacHard.Contains("Engine validation [NotEnoughPopulation].", StringComparison.Ordinal),
                $"Expected native sacrifice failure flag in FormatHardFailure. Got:\n{sacHard}");

            // (b) Expansion dual-mask attach where both masks are None (0x0) but ValidateOrder* rejects (e.g. CanAfford failed).
            var attachAffordRes = new GameActionResultDto
            {
                ActionId = "attach-1",
                ActionType = "attach_territory_to_city",
                Succeeded = false,
                OrderType = "OrderAttachTerritoryToCity",
                OrderResponse = "Invalid",
                PostOrderResponse = "Invalid",
                ValidationStatus = "Rechecked",
                ValidationFrame = 411,
                Message = "Order OrderAttachTerritoryToCity returned Invalid.",
                EngineFailureFlags = new List<string>(),
                ValidationReadings = new List<OrderValidationReading>
                {
                    new() { Source = "DepartmentOfTheInterior.ValidateOrderAttachTerritoryToCity", Accepted = false },
                    new()
                    {
                        Source = "DepartmentOfTheInterior.CanCityAttachTerritories",
                        Masks = new List<EngineFlags> { new() { EnumType = "FailureFlags", MaskHex = "0x0", Names = Array.Empty<string>() } }
                    },
                    new()
                    {
                        Source = "DepartmentOfTheInterior.CanTerritoryBeAttachedToCity",
                        Masks = new List<EngineFlags> { new() { EnumType = "FailureFlags", MaskHex = "0x0", Names = Array.Empty<string>() } }
                    }
                }
            };
            string attachHard = SimulationOrderToolHandler.FormatHardFailure(
                new GameActionCommandDto { ActionId = "attach-1", ActionType = "attach_territory_to_city" },
                attachAffordRes);
            Assert(attachHard.Contains("DepartmentOfTheInterior.ValidateOrderAttachTerritoryToCity: Accepted=false", StringComparison.Ordinal),
                $"Expected Accepted=false verdict when attach masks are 0x0. Got:\n{attachHard}");

            // (c) Deposit Investment dual-source flags (global AffinityActionFailureFlags + per-deposit FailureFlags).
            var depositRes = new GameActionResultDto
            {
                ActionId = "dep-inv-1",
                ActionType = "invest_resource_deposit",
                Succeeded = false,
                OrderType = "OrderResourceDepositInvestment",
                OrderResponse = "Invalid",
                PostOrderResponse = "Invalid",
                ValidationStatus = "Rechecked",
                ValidationFrame = 412,
                Message = "Order OrderResourceDepositInvestment returned Invalid.",
                EngineFailureFlags = new List<string> { "NotEnoughWonderCulturalStock", "TerritoryIsNotClaimed" },
                ValidationReadings = new List<OrderValidationReading>
                {
                    new()
                    {
                        Source = "DepartmentOfCulture.GetResourceDepositInvestmentGlobalFailures",
                        Masks = new List<EngineFlags>
                        {
                            new() { EnumType = "AffinityActionFailureFlags", MaskHex = "0x10", Names = new[] { "NotEnoughWonderCulturalStock" } }
                        }
                    },
                    new()
                    {
                        Source = "DepartmentOfCulture.ComputeResourceDepositInvestmentInfos.FailureFlags",
                        Masks = new List<EngineFlags>
                        {
                            new() { EnumType = "FailureFlags", MaskHex = "0x400000000", Names = new[] { "TerritoryIsNotClaimed" } }
                        }
                    }
                }
            };
            string depHard = SimulationOrderToolHandler.FormatHardFailure(
                new GameActionCommandDto { ActionId = "dep-inv-1", ActionType = "invest_resource_deposit" },
                depositRes);
            Assert(depHard.Contains("Engine validation [NotEnoughWonderCulturalStock, TerritoryIsNotClaimed].", StringComparison.Ordinal),
                $"Expected both global and per-deposit failure flags in FormatHardFailure. Got:\n{depHard}");

            // (d) Own Unit rename failure preserves both EngineFailureFlags and per-unit OwnUnitId attribution.
            var renameUnitRes = new GameActionResultDto
            {
                ActionId = "ren-u-1",
                ActionType = "rename_entity",
                Succeeded = false,
                OrderType = "OrderRenameSimulationEntity",
                OrderResponse = "Invalid",
                PostOrderResponse = "Invalid",
                ValidationStatus = "Rechecked",
                ValidationFrame = 413,
                Message = "Order OrderRenameSimulationEntity returned Invalid.",
                EngineFailureFlags = new List<string> { "CannotRenameMercenaryArmy" },
                ValidationReadings = new List<OrderValidationReading>
                {
                    new() { Source = "DepartmentOfTheInterior.ValidateOrderRenameSimulationEntity", Accepted = false },
                    new()
                    {
                        Source = "UnitHelper.FillCanEmpireRenamedUnitFailureFlags",
                        OwnUnitId = 601UL,
                        Masks = new List<EngineFlags>
                        {
                            new() { EnumType = "ArmyActionFailureFlags_Part1", MaskHex = "0x400", Names = new[] { "CannotRenameMercenaryArmy" } }
                        }
                    }
                }
            };
            string renHard = SimulationOrderToolHandler.FormatHardFailure(
                new GameActionCommandDto { ActionId = "ren-u-1", ActionType = "rename_entity" },
                renameUnitRes);
            Assert(renHard.Contains("Engine validation [CannotRenameMercenaryArmy].", StringComparison.Ordinal) &&
                   renHard.Contains("Per-unit validation [unit=601: CannotRenameMercenaryArmy].", StringComparison.Ordinal),
                $"Expected both Engine validation and Per-unit attribution for unit rename failure. Got:\n{renHard}");
        });

        run("DeepR7A-5: Orchestrator Queue Edit & Workforce bool-only ValidateOrder* rejections render structured ValidationReadings verdicts with zero blank messages", () =>
        {
            // (a) City queue remove rejection through EditableQueueToolHandler surfaces DepartmentOfIndustry.ValidateOrderRemoveConstructionAt.
            var qView = ExplicitQueueView();
            var removePlan = EditableQueueToolHandler.MakeQueuePlan(
                qView, "q-rem-1",
                new Dictionary<string, string> { ["op"] = "remove", ["cityId"] = "791", ["index"] = "0" },
                research: false);
            var removeRes = EditableQueueToolHandler.ExecuteSteps(
                qView, removePlan, (_, _) => Task.CompletedTask,
                cmd => Task.FromResult(new GameActionResultDto
                {
                    ActionId = cmd.ActionId,
                    ActionType = cmd.ActionType,
                    Succeeded = false,
                    OrderType = "OrderRemoveConstructionAt",
                    OrderResponse = "Invalid",
                    PostOrderResponse = "Invalid",
                    ValidationStatus = "Rechecked",
                    ValidationFrame = 6,
                    Message = "Order OrderRemoveConstructionAt returned Invalid.",
                    EngineFailureFlags = null,
                    ValidationReadings = new List<OrderValidationReading>
                    {
                        new() { Source = "DepartmentOfIndustry.ValidateOrderRemoveConstructionAt", Accepted = false }
                    }
                }),
                _ => Task.FromResult<EmpireCompleteHumanView?>(null),
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!removeRes.Succeeded &&
                   removeRes.Feedback.Contains("DepartmentOfIndustry.ValidateOrderRemoveConstructionAt: Accepted=false", StringComparison.Ordinal),
                $"EditableQueueToolHandler must surface bool-only ValidateOrderRemoveConstructionAt rejection. Got:\n{removeRes.Feedback}");

            // (b) Tech queue remove rejection through EditableQueueToolHandler surfaces DepartmentOfScience.ValidateOrderRemoveTechnologyAt.
            var techRemovePlan = EditableQueueToolHandler.MakeQueuePlan(
                qView, "t-rem-1",
                new Dictionary<string, string> { ["op"] = "remove", ["index"] = "0" },
                research: true);
            var techRemoveRes = EditableQueueToolHandler.ExecuteSteps(
                qView, techRemovePlan, (_, _) => Task.CompletedTask,
                cmd => Task.FromResult(new GameActionResultDto
                {
                    ActionId = cmd.ActionId,
                    ActionType = cmd.ActionType,
                    Succeeded = false,
                    OrderType = "OrderRemoveTechnologyAt",
                    OrderResponse = "Invalid",
                    PostOrderResponse = "Invalid",
                    ValidationStatus = "Rechecked",
                    ValidationFrame = 6,
                    Message = "Order OrderRemoveTechnologyAt returned Invalid.",
                    EngineFailureFlags = null,
                    ValidationReadings = new List<OrderValidationReading>
                    {
                        new() { Source = "DepartmentOfScience.ValidateOrderRemoveTechnologyAt", Accepted = false }
                    }
                }),
                _ => Task.FromResult<EmpireCompleteHumanView?>(null),
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!techRemoveRes.Succeeded &&
                   techRemoveRes.Feedback.Contains("DepartmentOfScience.ValidateOrderRemoveTechnologyAt: Accepted=false", StringComparison.Ordinal),
                $"EditableQueueToolHandler must surface bool-only ValidateOrderRemoveTechnologyAt rejection. Got:\n{techRemoveRes.Feedback}");

            // (c) Queue reorder, leave shared project, workforce move, and assignment policy bool-only rejections via FormatHardFailure.
            (string ActionType, string OrderType, string Source)[] boolOnlyCases =
            {
                ("reorder_construction", "OrderMoveConstructionInConstructionQueue", "DepartmentOfIndustry.ValidateOrderMoveConstructionInConstructionQueue"),
                ("leave_shared_project", "OrderRemoveConstructionsByName", "DepartmentOfIndustry.ValidateOrderRemoveConstructionsByName"),
                ("adjust_workplace_population", "OrderMoveWorkplacePopulation", "DepartmentOfTheInterior.ValidateOrderMoveWorkplacePopulation"),
                ("set_assignment_policy", "OrderSetAssignmentPolicyDefinition", "DepartmentOfTheInterior.ValidateOrderSetAssignmentPolicyDefinition"),
                ("set_assignment_policy", "OrderSetAssignmentPolicyExpert", "DepartmentOfTheInterior.ValidateOrderSetAssignmentPolicyExpert"),
                ("remove_settlement_improvement", "OrderRemoveSettlementImprovement", "DepartmentOfTheInterior.ValidateOrderRemoveSettlementImprovement")
            };

            foreach (var (actionType, orderType, source) in boolOnlyCases)
            {
                var res = new GameActionResultDto
                {
                    ActionId = "case-" + orderType,
                    ActionType = actionType,
                    Succeeded = false,
                    OrderType = orderType,
                    OrderResponse = "Invalid",
                    PostOrderResponse = "Invalid",
                    ValidationStatus = "Rechecked",
                    Message = $"Order {orderType} returned Invalid.",
                    EngineFailureFlags = null,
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
    }
}
