using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindLLMBridge;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    [Flags]
    private enum Round07CMinorSimFlags : ulong
    {
        None = 0UL,
        NotInContactWithMinor = 1UL << 13,
        MinorPatronizationNotHighEnough = 1UL << 20,
        NotEnoughInfluence = 1UL << 36,
        InvolvedInBattleWithEmpire = 1UL << 50,
        CannotAssimilateMinorUnderSiege = 1UL << 58
    }

    public static void RunDeepRound07CTests(Action<string, Action> run)
    {
        const string diagExpandedRel = "src/HumankindLLMBridge/SandboxOrderDiagnostics.DiplomacyExpanded.cs";
        const string diagExistingRel = "src/HumankindLLMBridge/SandboxOrderDiagnostics.Diplomacy.cs";
        const string testFileRel = "src/HumankindArena.Orchestrator/Tests/DeepRound07CDiplomacyTradeMinorsFailureFlagsTests.cs";

        run("DeepR7C-1: Complete coverage of all 12 uncovered Diplomacy/Trade/Gift/Grievance/Minor/Congress Order* classes with IL-verified native validators and failure-flag helpers (zero overlap with Diplomacy.cs)", () =>
        {
            Assert(V065FileExists(diagExpandedRel), $"Missing new diagnostics partial: {diagExpandedRel}");
            string expandedCode = V065Code(diagExpandedRel);
            string existingCode = V065Code(diagExistingRel);

            Assert(expandedCode.Contains("internal static void ReadDiplomacyExpanded(List<OrderValidationReading> rows, int seat, Order order)", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.DiplomacyExpanded.cs must expose internal static void ReadDiplomacyExpanded(List<OrderValidationReading> rows, int seat, Order order).");

            // Dynamically inventory EVERY `new Order*` dispatched across all 9 Diplomacy/Trade/Gift/Grievance/Minor/Congress Bridge order files.
            string[] orderFiles =
            {
                "src/HumankindLLMBridge/Orders/DiplomacyAndCongressOrders.cs",
                "src/HumankindLLMBridge/Orders/TradeOrders.cs",
                "src/HumankindLLMBridge/Orders/BilateralOrders.cs",
                "src/HumankindLLMBridge/Orders/PlayerGiftOrders.cs",
                "src/HumankindLLMBridge/Orders/GrievanceBatchOrders.cs",
                "src/HumankindLLMBridge/Orders/MinorArmyOrders.cs",
                "src/HumankindLLMBridge/Orders/CongressOrders.cs",
                "src/HumankindLLMBridge/Orders/ConsulateOrders.cs",
                "src/HumankindLLMBridge/Orders/SurrenderOrders.cs"
            };

            var rxNewOrder = new Regex(@"\bnew\s+(Order[A-Za-z0-9_]+)\b", RegexOptions.CultureInvariant);
            var dispatchedOrders = new HashSet<string>(StringComparer.Ordinal);
            foreach (string rel in orderFiles)
            {
                string src = V065Code(rel);
                foreach (Match m in rxNewOrder.Matches(src))
                    dispatchedOrders.Add(m.Groups[1].Value);
            }

            string[] coveredByExisting =
            {
                "OrderDemilitarizeTerritory",
                "OrderMakeConsulatAgreementAction",
                "OrderUseLeverageAction",
                "OrderDiplomaticAction",
                "OrderChangeSurrenderTerritoryState",
                "OrderChangeSurrenderMoneyState",
                "OrderChangeSurrenderSubmissionState",
                "OrderChangeSurrenderDemandState"
            };

            string[] coveredByExpanded =
            {
                "OrderSetTradeResourceAccessCount",
                "OrderBuyAllTradeResourceAccesses",
                "OrderExecuteGrievanceAction",
                "OrderExecuteGrievanceActionBatch",
                "OrderUpdateGiftFimsInfo",
                "OrderUpdateGiftInfo",
                "OrderPatronizeMinorEmpire",
                "OrderEnactTreatyMinorEmpire",
                "OrderGiveCampToMinorFaction",
                "OrderRentArmy",
                "OrderStartCivicVote",
                "OrderInternationalAction"
            };

            foreach (string ord in dispatchedOrders)
            {
                bool inExisting = coveredByExisting.Contains(ord, StringComparer.Ordinal);
                bool inExpanded = coveredByExpanded.Contains(ord, StringComparer.Ordinal);
                Assert(inExisting ^ inExpanded,
                    $"Dispatched order `{ord}` must be diagnosed in exactly one of Diplomacy.cs ({inExisting}) or DiplomacyExpanded.cs ({inExpanded}).");
            }

            foreach (string ord in coveredByExpanded)
            {
                Assert(dispatchedOrders.Contains(ord), $"Expected `{ord}` to be dispatched by one of the 9 Bridge diplomacy/trade/minor/congress order files.");
                Assert(expandedCode.Contains($"case {ord} ", StringComparison.Ordinal),
                    $"SandboxOrderDiagnostics.DiplomacyExpanded.cs must handle `case {ord}`.");
                Assert(!existingCode.Contains($"case {ord}", StringComparison.Ordinal),
                    $"SandboxOrderDiagnostics.Diplomacy.cs must not duplicate `{ord}`.");
            }

            foreach (string ord in coveredByExisting)
            {
                Assert(!expandedCode.Contains($"case {ord}", StringComparison.Ordinal),
                    $"SandboxOrderDiagnostics.DiplomacyExpanded.cs must skip existing Diplomacy.cs order `{ord}`.");
            }

            // Verify every IL-verified native agency validator & failure-flag helper is wired verbatim.
            string[] requiredNativeSources =
            {
                "DepartmentOfResources",
                "DepartmentOfForeignAffairs",
                "DepartmentOfTheInterior",
                "DepartmentOfDefense",
                "TradeController.GetTradeFailureFlags",
                "TradeController.GetBuyAllAccessesFailureFlags",
                "TradeController.GetIncreaseTradeFailureFlags",
                "TradeController.GetDecreaseTradeFailureFlags",
                "TradeController.HasDiplomaticAbilityToTradeResourceCategory",
                "ExternalTradeInfo.TradeFailureFlags",
                "TradedResourceInfo.IncreaseTradeFailures",
                "BaseDiplomaticState.CheckPrerequisitesFor",
                "BaseDiplomaticState.CheckPrerequisitesFor.Global",
                "BaseDiplomaticState.CheckPrerequisitesFor.PerGrievance",
                "DiplomaticAncillary.GetGiftFimsFailureFlags",
                "DiplomaticAncillary.GetEntityFailureFlags",
                "DepartmentOfForeignAffairs.FillPatronizeMinorEmpireFailures",
                "DepartmentOfForeignAffairs.FillEnactMinorEmpireTreatyFailures",
                "ArmyActionHelper.FillGiveCampFailures",
                "ArmyActionHelper.FillRentArmyFailures",
                "InternationalAncillary.GetStartCivicVoteFailureFlags",
                "InternationalAncillary.GetInternationalActionFailureFlags"
            };
            foreach (string nativeSource in requiredNativeSources)
            {
                Assert(expandedCode.Contains(nativeSource, StringComparison.Ordinal),
                    $"Missing IL-verified native diagnostic source `{nativeSource}` in {diagExpandedRel}.");
            }

            // Trade live validator must be guarded by cached non-destroyed path check to avoid mutating static workingTradePath / TerritoryPathfindManager from MainThread.
            Assert(expandedCode.Contains("HasCachedNonDestroyedTradePathDiploExp", StringComparison.Ordinal) &&
                   expandedCode.Contains("TradeRoadStatus.Destroyed", StringComparison.Ordinal) &&
                   expandedCode.Contains("FiPathAsPathNodeDiploExp", StringComparison.Ordinal) &&
                   expandedCode.Contains("TryReadTradePartnerSnapshotDiploExp", StringComparison.Ordinal),
                "Trade diagnostics must gate live TradeController.GetTradeFailureFlags on a cached non-destroyed path and fall back to sandbox-synced ExternalTradeInfo + pure 0-write Increase/Decrease helpers.");
        });

        run("DeepR7C-2: Strict FoW, known-major, known-minor, discovered-resource, own-gift-draft, visible-minor-army & known-crisis gating before native validator invocation", () =>
        {
            string code = V065Code(diagExpandedRel);
            string compact = code.Replace(" ", string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty);

            // Local ReviewedEmbassy parity + known minor + own agency ownership check.
            Assert(compact.Contains("embassy.IsKnown&&embassy.OwnerEmpireIndex==seat&&embassy.OtherEmpireIndex==other", StringComparison.Ordinal) &&
                   compact.Contains("embassy.OtherEmpire?.EmpireIndex==other&&embassy.OtherEmpire.IsAlive", StringComparison.Ordinal) &&
                   compact.Contains("(peer.MajorEmpireMet&me.EmpireBits)==0", StringComparison.Ordinal) &&
                   compact.Contains("ReferenceEquals(FiAgencyEmpireDiploExp?.GetValue(agency),actor)", StringComparison.Ordinal),
                "DiplomacyExpanded must enforce local ReviewedEmbassy, known-minor bitmask, and own-agency ownership checks.");

            // Trade anti-cheat FoW: known partner + discovered/appeared resource + valid category.
            Assert(code.Contains("IsKnownTradePartnerDiploExp(seat, peer)", StringComparison.Ordinal) &&
                   code.Contains("IsResourceVisibleToSeatDiploExp(seat, order.ResourceType)", StringComparison.Ordinal) &&
                   code.Contains("res.HasAppeared && res.IsDiscovered", StringComparison.Ordinal) &&
                   code.Contains("TradeBinding.TryPartner(", StringComparison.Ordinal) &&
                   code.Contains("ResourceCategory.Luxury", StringComparison.Ordinal) &&
                   code.Contains("ResourceCategory.Strategic", StringComparison.Ordinal),
                "Trade diagnostics must enforce known partner, appeared+discovered resource FoW, TradeBinding.TryPartner, and valid ResourceCategory.");

            // Gifts: allocator slot bound to own active draft + known recipient + sender embassy slot match + own settlement/army check.
            Assert(code.Contains("TryGetVerifiedOwnGiftDraftDiploExp(seat, order.GiftPropositionIndex", StringComparison.Ordinal) &&
                   compact.Contains("row.PoolAllocationIndex!=slot||row.InitiatorEmpireIndex!=seat", StringComparison.Ordinal) &&
                   code.Contains("row.CurrentPropositionStatus != TreatyStatus.None", StringComparison.Ordinal) &&
                   code.Contains("DiplomacyL1Access.TryGetOwnGiftDraft(seat, row.OtherEmpireIndex", StringComparison.Ordinal) &&
                   code.Contains("current.PoolAllocationIndex != slot", StringComparison.Ordinal) &&
                   !code.Contains("FiRelationProposedGiftPoolIndexDiploExp", StringComparison.Ordinal) &&
                   code.Contains("IsOwnSettlementOrArmyDiploExp(seat, entityGuid)", StringComparison.Ordinal),
                "Gift diagnostics must verify own active gift draft slot, known recipient, directed embassy editor slot, and own entity ownership.");

            // Minors: own camp + visible non-stealthed known minor army.
            Assert(code.Contains("IsOwnSettlementDiploExp(seat, (ulong)order.SettlementGUID)", StringComparison.Ordinal) &&
                   code.Contains("TryVisibleKnownMinorArmyDiploExp(seat, (ulong)order.ArmyGUID", StringComparison.Ordinal) &&
                   code.Contains("IsVisibleTileDiploExp(seat, army.TileIndex)", StringComparison.Ordinal) &&
                   code.Contains("CompleteHumanStateExtractor.IsArmyInvisibleToViewer(army, seat)", StringComparison.Ordinal),
                "Minor army diagnostics must verify own settlement (GiveCamp) and visible, non-invisible, met minor army.");

            // Congress: allowed human InternationalAction whitelist + known crisis participants + known bribe target + session leader FoW guard.
            Assert(code.Contains("IsAllowedHumanInternationalActionDiploExp(order.InternationalAction)", StringComparison.Ordinal) &&
                   code.Contains("CanDiagnoseInternationalActionDiploExp(seat, intl, order)", StringComparison.Ordinal) &&
                   code.Contains("TryVerifiedKnownCrisisDiploExp(seat, intl, order.CrisisVoteIndex)", StringComparison.Ordinal) &&
                   compact.Contains("KnownMajorOrSelfDiploExp(seat,crisis.DeclaratorEmpireIndex)&&KnownMajorOrSelfDiploExp(seat,crisis.TargetedEmpireIndex)", StringComparison.Ordinal) &&
                   code.Contains("ReviewedEmbassyDiploExp(seat, order.TargetedEmpireIndex) != null", StringComparison.Ordinal) &&
                   code.Contains("KnownMajorOrSelfDiploExp(seat, intl.NextCivicVoteSessionLeaderEmpireIndex)", StringComparison.Ordinal),
                "Congress diagnostics must whitelist human InternationalAction values and verify known crisis participants, known bribe targets, and session-leader visibility.");

            // Pure native forwarding via NativeFlags.Read & OrderExecutor.PlayerFlags; zero order submission or flag tampering.
            Assert(code.Contains("NativeFlags.Read(rawFlags)", StringComparison.Ordinal) &&
                   code.Contains("OrderExecutor.PlayerFlags(rawFlags)", StringComparison.Ordinal),
                "DiplomacyExpanded must convert native engine flags exclusively via NativeFlags.Read and OrderExecutor.PlayerFlags.");
            foreach (string unsafeCall in new[]
                     {
                         "PostAndTrackOrder", "PostAndWaitOrder", "PostAndTrackRequest",
                         "EngineFailureFlags.Clear", "OtherEmbassy", "ProcessOrder"
                     })
            {
                Assert(!code.Contains(unsafeCall, StringComparison.Ordinal),
                    $"DiplomacyExpanded must never contain unsafe call/token `{unsafeCall}`.");
            }
        });

        run("DeepR7C-3: Zero LocalEmpire / EffectMapper / E0 UI snapshots, zero cross-partial static-init dependencies across SandboxOrderDiagnostics*.cs, and strict <=980 line cap", () =>
        {
            (string Rel, int Cap)[] owned =
            {
                (diagExpandedRel, 980),
                (testFileRel, 980)
            };
            foreach (var (rel, cap) in owned)
            {
                Assert(V065FileExists(rel), $"Missing Round 7C file: {rel}");
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (strict ceiling {cap}).");
            }

            string bridgeCode = V065Code(diagExpandedRel);
            string bridgeRaw = V065Source(diagExpandedRel);
            string[] bannedTokens =
            {
                "LocalEmpire", "EffectMapper", "DefinitionInspector", "Estimated" + "Gain",
                "AllSettlementsWindowSnapshot", "ReligionUISnapshot", "DiplomaticSnapshot",
                "SettlementCursorSnapshot", "ArmyCursorSnapshot", "DiplomaticCursorSnapshot",
                "MinorPatronageSnapshot", "TechnologyScreenSnapshot", "CivilizationEvolutionsScreenSnapshot",
                "ArtificialWondersSnapshot", "ExternalTradeSnapshot", "Snapshots.InternationalSnapshot"
            };
            foreach (string token in bannedTokens)
            {
                Assert(!bridgeCode.Contains(token, StringComparison.OrdinalIgnoreCase) &&
                       !bridgeRaw.Contains(token, StringComparison.OrdinalIgnoreCase),
                    $"{diagExpandedRel} must contain ZERO `{token}` tokens (code or comments).");
            }

            // Scan ALL SandboxOrderDiagnostics*.cs partial files for cross-partial or forward-ref static-readonly initializer violations.
            string bridgeRoot = Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge");
            var diagFiles = Directory.GetFiles(bridgeRoot, "SandboxOrderDiagnostics*.cs")
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Select(p => (Path.GetFileName(p), File.ReadAllText(p)))
                .ToList();
            Assert(diagFiles.Count >= 5, $"Expected >= 5 SandboxOrderDiagnostics*.cs partial files, found {diagFiles.Count}.");

            var violations = FindCrossPartialStaticInitViolations(diagFiles);
            Assert(violations.Count == 0,
                $"Cross-partial or forward static-init violation in SandboxOrderDiagnostics*.cs:\n{string.Join("\n", violations)}");
        });

        run("DeepR7C-4: Orchestrator failure formatting surfaces native flags and Accepted=false verdicts for Trade, Grievance, Gift, Minor, and Congress orders", () =>
        {
            // (a) Trade: native TradeFailureFlags surfaced verbatim in FormatHardFailure + FormatBridgeEngineFlagsEcho.
            var tradeFail = new GameActionResultDto
            {
                ActionId = "tr-1",
                ActionType = "trade_resource",
                OrderType = "OrderSetTradeResourceAccessCount",
                Succeeded = false,
                OrderResponse = "Invalid",
                PostOrderResponse = "Invalid",
                Message = "Order OrderSetTradeResourceAccessCount failed (Invalid).",
                ValidationStatus = "Rechecked",
                ValidationFrame = 910,
                EngineFailureFlags = new List<string> { "OnGoingCrisis", "NoTradePermission" },
                ValidationReadings = new List<OrderValidationReading>
                {
                    new() { Source = "DepartmentOfResources.ValidateOrderSetTradeResourceAccessCount", Accepted = false },
                    new()
                    {
                        Source = "TradeController.GetTradeFailureFlags",
                        Masks = new List<EngineFlags>
                        {
                            new() { EnumType = "TradeFailureFlags", MaskHex = "0x8010", Names = new[] { "NoTradePermission", "OnGoingCrisis" } }
                        }
                    }
                }
            };
            string tradeHard = SimulationOrderToolHandler.FormatHardFailure(
                new GameActionCommandDto { ActionId = "tr-1", ActionType = "trade_resource" }, tradeFail);
            string tradeEcho = SimulationOrderToolHandler.FormatBridgeEngineFlagsEcho(tradeFail, "trade_resource", null);
            Assert(tradeHard.Contains("Engine validation [OnGoingCrisis, NoTradePermission].", StringComparison.Ordinal) &&
                   tradeEcho.Contains("EngineFailureFlags=OnGoingCrisis, NoTradePermission", StringComparison.Ordinal),
                $"Trade failure formatting must surface native TradeFailureFlags. Hard='{tradeHard}' Echo='{tradeEcho}'");

            // (b) Trade BuyAll fallback (no cached path -> Accepted=false boolean verdict with empty EngineFailureFlags).
            var buyAllFail = new GameActionResultDto
            {
                ActionId = "tr-2",
                ActionType = "trade_resource",
                OrderType = "OrderBuyAllTradeResourceAccesses",
                Succeeded = false,
                OrderResponse = "Invalid",
                PostOrderResponse = "Invalid",
                Message = "Order OrderBuyAllTradeResourceAccesses failed (Invalid).",
                EngineFailureFlags = new List<string>(),
                ValidationReadings = new List<OrderValidationReading>
                {
                    new()
                    {
                        Source = "ExternalTradeInfo.TradeFailureFlags",
                        Masks = new List<EngineFlags> { new() { EnumType = "TradeFailureFlags", MaskHex = "0x0", Names = Array.Empty<string>() } }
                    },
                    new() { Source = "TradeController.HasDiplomaticAbilityToTradeResourceCategory", Accepted = false }
                }
            };
            string buyAllHard = SimulationOrderToolHandler.FormatHardFailure(
                new GameActionCommandDto { ActionId = "tr-2", ActionType = "trade_resource" }, buyAllFail);
            Assert(buyAllHard.Contains("Validation verdict [TradeController.HasDiplomaticAbilityToTradeResourceCategory: Accepted=false].", StringComparison.Ordinal),
                $"Trade BuyAll fallback must surface Accepted=false verdict when EngineFailureFlags is empty. Got: '{buyAllHard}'");

            // (c) Grievance, Gift, Minor, and Congress native flags surface cleanly through FormatHardFailure & FormatBridgeEngineFlagsEcho.
            (string ActionType, string OrderType, string Source, string FlagName, string ExpectedNextStep)[] cases =
            {
                ("grievance_action", "OrderExecuteGrievanceAction", "BaseDiplomaticState.CheckPrerequisitesFor", "OnGoingInternationalCrisis", ""),
                ("grievance_action_batch", "OrderExecuteGrievanceActionBatch", "BaseDiplomaticState.CheckPrerequisitesFor.Global", "FinishSurrenderFirst", ""),
                ("configure_gift", "OrderUpdateGiftFimsInfo", "DiplomaticAncillary.GetGiftFimsFailureFlags", "NotEnoughMoney", "NextStep="),
                ("configure_gift", "OrderUpdateGiftInfo", "DiplomaticAncillary.GetEntityFailureFlags", "CantAcceptAgent", ""),
                ("patronize_minor", "OrderPatronizeMinorEmpire", "DepartmentOfForeignAffairs.FillPatronizeMinorEmpireFailures", "NotInContactWithMinor", ""),
                ("minor_treaty", "OrderEnactTreatyMinorEmpire", "DepartmentOfForeignAffairs.FillEnactMinorEmpireTreatyFailures", "MinorPatronizationNotHighEnough", ""),
                ("rent_mercenary_army", "OrderRentArmy", "ArmyActionHelper.FillRentArmyFailures", "NotEnoughMoney", "NextStep="),
                ("start_civic_vote", "OrderStartCivicVote", "InternationalAncillary.GetStartCivicVoteFailureFlags", "WrongSessionLeader", ""),
                ("vote_congress", "OrderInternationalAction", "InternationalAncillary.GetInternationalActionFailureFlags", "NotEnoughLeverage", "")
            };
            foreach (var c in cases)
            {
                var dto = new GameActionResultDto
                {
                    ActionId = "case-" + c.OrderType,
                    ActionType = c.ActionType,
                    OrderType = c.OrderType,
                    Succeeded = false,
                    OrderResponse = "Invalid",
                    PostOrderResponse = "Invalid",
                    Message = $"Order {c.OrderType} failed (Invalid).",
                    ValidationStatus = "Rechecked",
                    EngineFailureFlags = new List<string> { c.FlagName },
                    ValidationReadings = new List<OrderValidationReading>
                    {
                        new()
                        {
                            Source = c.Source,
                            Masks = new List<EngineFlags> { new() { MaskHex = "0x1", Names = new[] { c.FlagName } } }
                        }
                    }
                };
                string hard = SimulationOrderToolHandler.FormatHardFailure(
                    new GameActionCommandDto { ActionId = dto.ActionId, ActionType = c.ActionType }, dto);
                string echo = SimulationOrderToolHandler.FormatBridgeEngineFlagsEcho(dto, c.ActionType, null);
                Assert(hard.Contains($"Engine validation [{c.FlagName}].", StringComparison.Ordinal) &&
                       echo.Contains($"EngineFailureFlags={c.FlagName}", StringComparison.Ordinal) &&
                       (c.ExpectedNextStep.Length == 0 || echo.Contains(c.ExpectedNextStep, StringComparison.Ordinal)),
                    $"Formatting failed for {c.OrderType}/{c.FlagName}. Hard='{hard}' Echo='{echo}'");
            }

            // (d) GiveCamp Accepted=false fallback when flags list is absent.
            var giveCampFail = new GameActionResultDto
            {
                ActionId = "mc-1",
                ActionType = "give_camp_to_minor",
                OrderType = "OrderGiveCampToMinorFaction",
                Succeeded = false,
                OrderResponse = "Invalid",
                PostOrderResponse = "Invalid",
                Message = "Order OrderGiveCampToMinorFaction failed (Invalid).",
                EngineFailureFlags = null,
                ValidationReadings = new List<OrderValidationReading>
                {
                    new() { Source = "DepartmentOfTheInterior.ValidateOrderGiveCampToMinorFaction", Accepted = false }
                }
            };
            string campDiag = SimulationOrderToolHandler.FormatValidationDiagnostics(giveCampFail);
            Assert(campDiag.Contains("DepartmentOfTheInterior.ValidateOrderGiveCampToMinorFaction: Accepted=false", StringComparison.Ordinal),
                $"GiveCamp Accepted=false reading must be surfaced when EngineFailureFlags is null. Got: '{campDiag}'");
        });

        run("DeepR7C-5: High-bit 64-bit Minor FailureFlags (NotEnoughInfluence=1<<36, CannotAssimilateMinorUnderSiege=1<<58) survive NativeFlags.Read, JSON round-trip, and Orchestrator formatting losslessly", () =>
        {
            var combined = Round07CMinorSimFlags.MinorPatronizationNotHighEnough |
                           Round07CMinorSimFlags.NotEnoughInfluence |
                           Round07CMinorSimFlags.CannotAssimilateMinorUnderSiege;
            var mask = NativeFlags.Read(combined);
            Assert(mask != null &&
                   mask.MaskHex == "0x400001000100000" &&
                   mask.Names.Contains("MinorPatronizationNotHighEnough", StringComparer.Ordinal) &&
                   mask.Names.Contains("NotEnoughInfluence", StringComparer.Ordinal) &&
                   mask.Names.Contains("CannotAssimilateMinorUnderSiege", StringComparer.Ordinal),
                $"64-bit Minor FailureFlags must decode without 32-bit truncation (MaskHex={mask?.MaskHex}, Names={string.Join("|", mask?.Names ?? Array.Empty<string>())}).");

            var result = new GameActionResultDto
            {
                ActionId = "minor-64",
                ActionType = "minor_treaty",
                OrderType = "OrderEnactTreatyMinorEmpire",
                Succeeded = false,
                OrderResponse = "Invalid",
                PostOrderResponse = "Invalid",
                Message = "Order OrderEnactTreatyMinorEmpire failed (Invalid).",
                ValidationStatus = "Rechecked",
                ValidationFrame = 1234,
                EngineFailureFlags = mask!.Names.ToList(),
                ValidationReadings = new List<OrderValidationReading>
                {
                    new() { Source = "DepartmentOfForeignAffairs.ValidateOrderEnactTreatyMinorEmpire", Accepted = false },
                    new() { Source = "DepartmentOfForeignAffairs.FillEnactMinorEmpireTreatyFailures", Masks = new List<EngineFlags> { mask } }
                }
            };

            var roundTripped = JsonSerializer.Deserialize<GameActionResultDto>(JsonSerializer.Serialize(result))!;
            Assert(roundTripped.ValidationReadings != null &&
                   roundTripped.ValidationReadings.Count == 2 &&
                   roundTripped.ValidationReadings[1].Masks?.Single().MaskHex == "0x400001000100000" &&
                   roundTripped.EngineFailureFlags != null &&
                   roundTripped.EngineFailureFlags.Contains("CannotAssimilateMinorUnderSiege", StringComparer.Ordinal) &&
                   roundTripped.EngineFailureFlags.Contains("NotEnoughInfluence", StringComparer.Ordinal),
                "64-bit Minor FailureFlags reading must survive GameActionResultDto JSON serialization losslessly.");

            string formatted = SimulationOrderToolHandler.FormatHardFailure(
                new GameActionCommandDto { ActionId = "minor-64", ActionType = "minor_treaty" }, roundTripped);
            string echo = SimulationOrderToolHandler.FormatBridgeEngineFlagsEcho(roundTripped, "minor_treaty", null);
            Assert(formatted.Contains("CannotAssimilateMinorUnderSiege", StringComparison.Ordinal) &&
                   formatted.Contains("NotEnoughInfluence", StringComparison.Ordinal) &&
                   echo.Contains("NextStep=", StringComparison.Ordinal),
                $"Orchestrator must surface 64-bit Minor FailureFlags and NotEnoughInfluence guidance. Hard='{formatted}' Echo='{echo}'");
        });
    }
}
