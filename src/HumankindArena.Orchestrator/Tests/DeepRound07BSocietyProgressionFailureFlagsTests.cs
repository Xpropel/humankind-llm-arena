using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindLLMBridge;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    [Flags]
    private enum SocProgCivicFlagSample
    {
        None = 0,
        MustBeActive = 1,
        MustBeAvailable = 2,
        NotEnoughInfluence = 4,
        OtherCivicDependant = 8,
        CivicForbiddenByOther = 16,
        IsNotReversible = 32
    }

    [Flags]
    private enum SocProgReligionFlagSample
    {
        None = 0,
        FeatureLocked = 1,
        InvalidReligion = 4,
        InvalidTenet = 8,
        InvalidTier = 16,
        NoStateReligion = 32,
        NotReligiousLeader = 64,
        InReformation = 128,
        AlreadyStateReligion = 256,
        NotEnoughFollowers = 1024,
        NoInfluenceOverEmpire = 2048,
        TenetLockedByReligion = 8192,
        AffinityPicked = 131072,
        IsVassal = 262144
    }

    [Flags]
    private enum SocProgFactionStatusSample
    {
        Unlocked = 0,
        LockedByYou = 1,
        LockedByOthers = 2,
        LockedByEra = 16,
        LockedByEmpireMiscFlags = 32,
        LockedByEraStars = 64
    }

    [Flags]
    private enum SocProgSimFailureSample : ulong
    {
        None = 0,
        NotEnoughMoney = 4,
        NotEnoughInfluence = 68719476736UL,
        Undefined = 1UL << 63
    }

    [Flags]
    private enum SocProgDataFailureSample
    {
        None = 0,
        Disable = 1,
        Discard = 2
    }

    public static void RunDeepRound07BTests(Action<string, Action> run)
    {
        const string socProgRel = "src/HumankindLLMBridge/SandboxOrderDiagnostics.SocietyAndProgression.cs";
        const string diagMainRel = "src/HumankindLLMBridge/SandboxOrderDiagnostics.cs";
        const string progOrdersRel = "src/HumankindLLMBridge/Orders/ProgressionAndEventsOrders.cs";
        const string settleOrdersRel = "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs";
        const string depositOrdersRel = "src/HumankindLLMBridge/Orders/DepositOrders.cs";
        const string testRel = "src/HumankindArena.Orchestrator/Tests/DeepRound07BSocietyProgressionFailureFlagsTests.cs";

        run("DeepR7B-1: SandboxOrderDiagnostics.SocietyAndProgression covers every uncovered Society/Progression/Tech/Affinity Order* and IL-verified native validators", () =>
        {
            Assert(V065FileExists(socProgRel), $"Missing new diagnostics partial: {socProgRel}");
            string socProgCode = V065Code(socProgRel);
            string diagMainCode = V065Code(diagMainRel);
            string progOrdersCode = V065Code(progOrdersRel);
            string settleOrdersCode = V065Code(settleOrdersRel);
            string depositOrdersCode = V065Code(depositOrdersRel);

            Assert(socProgCode.Contains("internal static void ReadSocietyAndProgression(List<OrderValidationReading> rows, int seat, Order order)", StringComparison.Ordinal),
                "Expected exact partial entry point ReadSocietyAndProgression(List<OrderValidationReading>, int, Order).");

            // Every Order* instantiated in ProgressionAndEventsOrders.cs must be handled either in main
            // SandboxOrderDiagnostics.cs (the 4 affinity + 2 wonder orders) or in SocietyAndProgression.cs.
            var dispatchedInProg = Regex.Matches(progOrdersCode, @"\bnew\s+(Order[A-Za-z0-9_]+)\b")
                .Select(m => m.Groups[1].Value)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToList();
            Assert(dispatchedInProg.Count >= 20,
                $"Expected >=20 distinct Order* classes in ProgressionAndEventsOrders.cs, found {dispatchedInProg.Count}.");

            var expectedCoveredInSocProg = new[]
            {
                // Civics (2)
                "OrderActivateCivic",
                "OrderCancelCivic",
                // Religion & Tenets (3)
                "OrderCreateFirstReligion",
                "OrderChooseNextTenet",
                "OrderChangeReligion",
                // Technology Queue (4 — includes OrderRemoveTechnologyAt from SettlementAndEconomyOrders.cs)
                "OrderEnqueueTechnology",
                "OrderRemoveTechnologyByName",
                "OrderRemoveTechnologyAt",
                "OrderMoveTechnologyInQueue",
                // Culture / Era Evolution / Transcendence (3)
                "OrderChangeFaction",
                "OrderConfirmChangeFaction",
                "OrderCancelChangeFaction",
                // Cultural Osmosis (2)
                "OrderDiscardCulturalOsmosisEvent",
                "OrderPurchaseCulturalOsmosisEvent",
                // Affinity Actions: Builder, Scientist & Merchant (4)
                "OrderToggleIndustryModeAt",
                "OrderToggleScienceModeAt",
                "OrderResourceDepositInvestment",
                "OrderResourceDepositInvestmentBuyout",
                // Only the actual narrative choice belongs to this player.
                "OrderMakeNarrativeEventChoice"
            };

            Assert(settleOrdersCode.Contains("new OrderRemoveTechnologyAt", StringComparison.Ordinal),
                "Expected OrderRemoveTechnologyAt dispatch in SettlementAndEconomyOrders.cs.");
            Assert(depositOrdersCode.Contains("new OrderResourceDepositInvestment", StringComparison.Ordinal) &&
                   depositOrdersCode.Contains("new OrderResourceDepositInvestmentBuyout", StringComparison.Ordinal),
                "Expected Merchant Affinity deposit investment orders in DepositOrders.cs.");

            foreach (string orderName in dispatchedInProg)
            {
                bool inMain = diagMainCode.Contains($"case {orderName} ", StringComparison.Ordinal);
                bool inSocProg = socProgCode.Contains($"case {orderName} ", StringComparison.Ordinal);
                Assert(inMain ^ inSocProg,
                    $"Order `{orderName}` from ProgressionAndEventsOrders.cs must be handled in exactly one place (inMain={inMain}, inSocProg={inSocProg}).");
            }

            foreach (string orderName in expectedCoveredInSocProg)
            {
                Assert(socProgCode.Contains($"case {orderName} ", StringComparison.Ordinal),
                    $"Missing `case {orderName}` in {socProgRel}.");
                Assert(!diagMainCode.Contains($"case {orderName} ", StringComparison.Ordinal),
                    $"Order `{orderName}` must not duplicate an existing case in {diagMainRel}.");
            }

            // Verify every IL-audited native validator and *FailureFlags method/field is wired.
            string[] expectedNativeChecks =
            {
                "ValidateOrderActivateCivic",
                "ValidateOrderCancelCivic",
                "GetCivicIndex",
                "FillCivicActivateFailureFlags",
                "FillCivicCancelFailureFlags",
                "ValidateOrderCreateFirstReligion",
                "ValidateOrderChooseNextTenet",
                "ValidateOrderChangeReligion",
                "CanChangeReligion",
                "FillLocalReligionCanChooseNextTenetTierFailureFlags",
                "FillLocalReligionCanChooseNextTenetFailureFlags",
                "GetTenetIndex",
                "CanPickReligionAffinity",
                "ValidateOrderEnqueueTechnology",
                "ValidateOrderRemoveTechnologyByName",
                "ValidateOrderRemoveTechnologyAt",
                "ValidateOrderMoveTechnologyInQueue",
                "ValidateOrderChangeFaction",
                "ValidateOrderConfirmChangeFaction",
                "ValidateOrderCancelChangeFaction",
                "ComputeFactionStatus",
                "ValidateOrderDiscardCulturalOsmosisEvent",
                "ValidateOrderPurchaseCulturalOsmosisEvent",
                "AcceptFailureFlags",
                "DiscardFailureFlags",
                "ValidateOrderToggleIndustryModeAt",
                "ValidateOrderToggleScienceModeAt",
                "GetCityModeFailureFlags",
                "GetResourceDepositInvestmentGlobalFailures",
                "ComputeResourceDepositInvestmentInfos",
                "ValidateOrderMakeNarrativeEventChoice",
                "NarrativeEventChoice.FailureFlags"
            };
            foreach (string check in expectedNativeChecks)
                Assert(socProgCode.Contains(check, StringComparison.Ordinal),
                    $"Missing IL-verified native validator/flag reference `{check}` in {socProgRel}.");
        });

        run("Notification banners cannot post arbitrary status or flags through the player bridge", () =>
        {
            var view=BuildBaseEra1View();
            foreach (string name in new[]{"mark_notification_read","change_notification_status","OrderChangeNotificationStatus"})
            {
                Assert(!TurnToolCatalog.TryGetSpec(name,out _),"A notification status writer was offered.");
                foreach (string status in new[]{"None","Read","Dismissed","1","-1"})
                {
                    var args=new Dictionary<string,string> { ["notificationId"]="0",["status"]=status };
                    foreach (string op in new[]{name,"resolve_event","acknowledge_report"})
                        Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("forged",op,args,view).Cmd==null,
                            "A raw notification id was translated into a player decision.");
                }
            }
            string folder=Path.Combine(V065RepoRoot,"src","HumankindLLMBridge","Orders");
            foreach (var path in Directory.EnumerateFiles(folder,"*.cs",SearchOption.AllDirectories))
            {
                string code=V065Code(Path.GetRelativePath(V065RepoRoot,path));
                bool typedPin=Path.GetFileName(path)=="BattlePinOrders.cs" &&
                    code.Split("OrderChangeNotificationStatus").Length==2 &&
                    code.Contains("new OrderChangeNotificationStatus{") &&
                    code.Contains("NotificationId=selected.NotificationId,NewStatus=NotificationStatus.Dismissed") &&
                    code.Contains("Notification<BattleAftermathNotificationData>") &&
                    code.Contains("stillCurrent:StillSelected") && code.Contains("StrictInput.Only(parameters,") &&
                    code.Contains("ReferenceEquals(now.Notice,selected.Notice)") && !code.Contains("Enum.Parse");
                Assert((typedPin || !code.Contains("OrderChangeNotificationStatus",StringComparison.Ordinal)) &&
                    !code.Contains("OrderChangeNotificationFlags",StringComparison.Ordinal) &&
                    !File.ReadAllText(path).Contains("case \"mark_notification_read\"",StringComparison.Ordinal) &&
                    !File.ReadAllText(path).Contains("case \"change_notification_status\"",StringComparison.Ordinal),
                    "A raw status writer remains in the order dispatchers.");
            }
            Assert(TurnToolCatalog.TryGetSpec("acknowledge_report",out _) &&
                TurnToolCatalog.TryGetSpec("resolve_event",out _) &&
                V065Code(progOrdersRel).Contains("new OrderMakeNarrativeEventChoice",StringComparison.Ordinal) &&
                V065Code("src/HumankindLLMBridge/Orders/PlayerBattleOrders.cs")
                    .Contains("new OrderBattleResultAcknowledge",StringComparison.Ordinal),
                "Removing notification writes also removed a legitimate decision.");
        });

        run("DeepR7B-2: SocietyAndProgression enforces zero LocalEmpire/EffectMapper/E0 snapshots, zero cross-partial static-init deps, seat/FoW guards, and <=980 line cap", () =>
        {
            string rawSocProg = V065Source(socProgRel);
            string socProgCode = V065Code(socProgRel);

            // (a) Line cap <= 980 for both new Round 7B files.
            int bridgeLines = V065LineCount(socProgRel);
            int testLines = V065LineCount(testRel);
            Assert(bridgeLines is > 100 and <= 980,
                $"{socProgRel} must stay strictly <= 980 lines (got {bridgeLines}).");
            Assert(testLines is > 80 and <= 980,
                $"{testRel} must stay strictly <= 980 lines (got {testLines}).");

            // (b) Zero banned tokens (even in comments) & zero mutating/submission methods.
            string[] forbiddenTokens =
            {
                "LocalEmpire", "EffectMapper",
                "AllSettlementsWindowSnapshot", "ReligionUISnapshot", "DiplomaticSnapshot",
                "SettlementCursorSnapshot", "ArmyCursorSnapshot", "DiplomaticCursorSnapshot",
                "MinorPatronageSnapshot", "TechnologyScreenSnapshot",
                "CivilizationEvolutionsScreenSnapshot", "ArtificialWondersSnapshot",
                "PostAndTrackOrder", "PostAndWaitOrder", "PostAndTrackRequest",
                "ValidateOrderResourceDepositInvestment", "ValidateOrderResourceDepositInvestmentBuyout"
            };
            foreach (string token in forbiddenTokens)
                Assert(!rawSocProg.Contains(token, StringComparison.Ordinal),
                    $"{socProgRel} must never reference forbidden or mutating token `{token}`.");

            // (c) Zero cross-partial static-init dependencies: every static readonly uses *SocProg suffix
            //     and never references helpers or static fields defined in other SandboxOrderDiagnostics partials.
            var staticFieldLines = Regex.Matches(socProgCode, @"private\s+static\s+readonly\s+[^\r\n;]+;")
                .Select(m => m.Value)
                .ToList();
            Assert(staticFieldLines.Count >= 40,
                $"Expected >=40 local *SocProg reflection handles, found {staticFieldLines.Count}.");

            string[] forbiddenCrossPartialRefs =
            {
                "MajorType", "SettlementType ", "SettlementType,", "SettlementType)", "ActionHelper",
                "AffinityHelper", "ConsulateHelper", "SquadronType", "QueueBindings", "OwnedCity",
                "OwnAgency(", "Field(", "Lookup("
            };
            foreach (string line in staticFieldLines)
            {
                Assert(Regex.IsMatch(line, @"\b[A-Za-z0-9_]+SocProg\s*="),
                    $"Every static readonly field in {socProgRel} must carry the `*SocProg` suffix: `{line}`");
                foreach (string crossRef in forbiddenCrossPartialRefs)
                    Assert(!line.Contains(crossRef, StringComparison.Ordinal),
                        $"Cross-partial static-init dependency `{crossRef}` found in `{line}`.");
            }

            // (d) Mandatory seat-ownership & FoW preconditions before calling native validators.
            string[] requiredGuards =
            {
                "SandboxAccess.TryGetSimMajorEmpire(seat)",
                "OwnAgencySocProg(",
                "ReferenceEquals(FiAgencyEmpireSocProg.GetValue(agency), owner)",
                "CityRead.Locked(() => IsKnownReligionSocProg(seat, order.ReligionIndex))",
                "if (order.IgnoreFactionStatus) return;",
                "IsSeatFactionCandidateSocProg(owner, dept, order.NextFactionName)",
                "if (eventIndex >= pool.Capacity) return;",
                "info.PoolAllocationIndex != eventIndex || info.ReceivingEmpireIndex != seat",
                "OwnsSettlementSocProg(owner, info.SettlementSimulationEntityGUID) == null",
                "var settlement = OwnsSettlementSocProg(owner, settlementGuid);",
                "CityRead.Locked(() => IsObservedInvestmentDepositSocProg(seat, depositIndex))",
                "SandboxAccess.TryGetRawSimulationEntityObject((ulong)order.NarrativeEventGUID)",
                "ReferenceEquals(FiNarrativeEventEmpireSocProg.GetValue(evt), owner)"
            };
            foreach (string guard in requiredGuards)
                Assert(socProgCode.Contains(guard, StringComparison.Ordinal),
                    $"Missing required seat-ownership / FoW guard `{guard}` in {socProgRel}.");
        });

        run("DeepR7B-3: NativeFlags and Orchestrator FormatHardFailure/FormatValidationDiagnostics surface native civic, religion, faction, osmosis, affinity & narrative failure masks losslessly", () =>
        {
            // (a) NativeFlags preserves low bits, multi-bit masks, unsigned high bit (0x8000000000000000), and zero distinctly.
            var civicMask = NativeFlags.Read(SocProgCivicFlagSample.NotEnoughInfluence | SocProgCivicFlagSample.CivicForbiddenByOther);
            var religionMask = NativeFlags.Read(SocProgReligionFlagSample.NotReligiousLeader | SocProgReligionFlagSample.NotEnoughFollowers);
            var factionMask = NativeFlags.Read(SocProgFactionStatusSample.LockedByOthers | SocProgFactionStatusSample.LockedByEraStars);
            var osmosisHighBit = NativeFlags.Read(SocProgSimFailureSample.Undefined);
            var narrativeMask = NativeFlags.Read(SocProgDataFailureSample.Disable);
            var cleanZero = NativeFlags.Read(SocProgCivicFlagSample.None);

            Assert(civicMask != null && civicMask.MaskHex == "0x14" &&
                   civicMask.Names.SequenceEqual(new[] { "NotEnoughInfluence", "CivicForbiddenByOther" }),
                $"Unexpected civic mask: {JsonSerializer.Serialize(civicMask)}");
            Assert(religionMask != null && religionMask.MaskHex == "0x440" &&
                   religionMask.Names.SequenceEqual(new[] { "NotReligiousLeader", "NotEnoughFollowers" }),
                $"Unexpected religion mask: {JsonSerializer.Serialize(religionMask)}");
            Assert(factionMask != null && factionMask.MaskHex == "0x42" &&
                   factionMask.Names.SequenceEqual(new[] { "LockedByOthers", "LockedByEraStars" }),
                $"Unexpected faction status mask: {JsonSerializer.Serialize(factionMask)}");
            Assert(osmosisHighBit != null && osmosisHighBit.MaskHex == "0x8000000000000000" &&
                   osmosisHighBit.Names.SequenceEqual(new[] { "Undefined" }),
                $"Unsigned 64-bit high bit must survive NativeFlags.Read losslessly: {JsonSerializer.Serialize(osmosisHighBit)}");
            Assert(narrativeMask != null && narrativeMask.MaskHex == "0x1" &&
                   narrativeMask.Names.SequenceEqual(new[] { "Disable" }),
                $"Unexpected narrative choice mask: {JsonSerializer.Serialize(narrativeMask)}");
            Assert(cleanZero != null && cleanZero.MaskHex == "0x0" && cleanZero.Names.Length == 0,
                $"Zero flag must retain MaskHex=0x0 with empty Names: {JsonSerializer.Serialize(cleanZero)}");

            // (b) FormatHardFailure surfaces native EngineFailureFlags across all Society & Progression rejection families.
            var cases = new (string ActionType, string OrderType, string Source, EngineFlags Mask, string ExpectedFlag)[]
            {
                ("activate_civic", "OrderActivateCivic", "DepartmentOfDevelopment.FillCivicActivateFailureFlags", civicMask!, "CivicForbiddenByOther"),
                ("choose_religious_tenet", "OrderChooseNextTenet", "DepartmentOfReligion.FillLocalReligionCanChooseNextTenetFailureFlags", religionMask!, "NotEnoughFollowers"),
                ("evolve_culture", "OrderChangeFaction", "DepartmentOfDevelopment.ComputeFactionStatus", factionMask!, "LockedByEraStars"),
                ("resolve_osmosis_event", "OrderPurchaseCulturalOsmosisEvent", "CulturalOsmosisEventInfo.AcceptFailureFlags", osmosisHighBit!, "Undefined"),
                ("choose_narrative_event", "OrderMakeNarrativeEventChoice", "NarrativeEventChoice.FailureFlags", narrativeMask!, "Disable")
            };

            foreach (var c in cases)
            {
                var res = new GameActionResultDto
                {
                    ActionId = "r7b-" + c.ActionType,
                    ActionType = c.ActionType,
                    OrderType = c.OrderType,
                    Succeeded = false,
                    OrderResponse = "Invalid",
                    PostOrderResponse = "Invalid",
                    ValidationStatus = "Rechecked",
                    ValidationFrame = 512,
                    Message = $"Order {c.OrderType} failed (Invalid).",
                    EngineFailureFlags = c.Mask.Names.ToList(),
                    ValidationReadings = new List<OrderValidationReading>
                    {
                        new() { Source = c.Source, Masks = new List<EngineFlags> { c.Mask } }
                    }
                };
                string hard = SimulationOrderToolHandler.FormatHardFailure(
                    new GameActionCommandDto { ActionId = res.ActionId, ActionType = c.ActionType }, res);
                Assert(hard.Contains("Engine validation [", StringComparison.Ordinal) &&
                       hard.Contains(c.ExpectedFlag, StringComparison.Ordinal),
                    $"FormatHardFailure must surface `{c.ExpectedFlag}` for `{c.ActionType}`. Got: '{hard}'");

                // When EngineFailureFlags is absent, FormatValidationDiagnostics still surfaces the native mask from ValidationReadings.
                res.EngineFailureFlags = null;
                string fallbackDiag = SimulationOrderToolHandler.FormatValidationDiagnostics(res);
                Assert(fallbackDiag.Contains(c.Source, StringComparison.Ordinal) &&
                       fallbackDiag.Contains(c.ExpectedFlag, StringComparison.Ordinal),
                    $"FormatValidationDiagnostics must surface `{c.Source}` and `{c.ExpectedFlag}` when EngineFailureFlags is null. Got: '{fallbackDiag}'");
            }
        });

        run("DeepR7B-4: Pure-boolean native validators (Tech Queue, CreateFirstReligion, Confirm/Cancel Faction, NotificationStatus) surface Accepted=false verdicts cleanly", () =>
        {
            var boolCases = new (string ActionType, string OrderType, string Source)[]
            {
                ("enqueue_technology", "OrderEnqueueTechnology", "DepartmentOfScience.ValidateOrderEnqueueTechnology"),
                ("remove_technology", "OrderRemoveTechnologyByName", "DepartmentOfScience.ValidateOrderRemoveTechnologyByName"),
                ("remove_technology_at", "OrderRemoveTechnologyAt", "DepartmentOfScience.ValidateOrderRemoveTechnologyAt"),
                ("move_technology", "OrderMoveTechnologyInQueue", "DepartmentOfScience.ValidateOrderMoveTechnologyInQueue"),
                ("choose_religious_tenet", "OrderCreateFirstReligion", "DepartmentOfReligion.ValidateOrderCreateFirstReligion"),
                ("confirm_culture_change", "OrderConfirmChangeFaction", "DepartmentOfDevelopment.ValidateOrderConfirmChangeFaction"),
                ("cancel_culture_change", "OrderCancelChangeFaction", "DepartmentOfDevelopment.ValidateOrderCancelChangeFaction"),
                // Keep formatting a historical refusal without reinstating the removed route.
                ("mark_notification_read", "OrderChangeNotificationStatus", "DepartmentOfCommunication.ValidateOrderChangeNotificationStatus")
            };

            foreach (var bc in boolCases)
            {
                var res = new GameActionResultDto
                {
                    ActionId = "bool-" + bc.OrderType,
                    ActionType = bc.ActionType,
                    OrderType = bc.OrderType,
                    Succeeded = false,
                    OrderResponse = "Invalid",
                    PostOrderResponse = "Invalid",
                    ValidationStatus = "Rechecked",
                    Message = $"Order {bc.OrderType} failed (Invalid).",
                    EngineFailureFlags = null,
                    ValidationReadings = new List<OrderValidationReading>
                    {
                        new() { Source = bc.Source, Accepted = false }
                    }
                };
                string diag = SimulationOrderToolHandler.FormatValidationDiagnostics(res);
                string hard = SimulationOrderToolHandler.FormatHardFailure(
                    new GameActionCommandDto { ActionId = res.ActionId, ActionType = bc.ActionType }, res);
                Assert(diag.Contains($"{bc.Source}: Accepted=false", StringComparison.Ordinal) &&
                       hard.Contains($"{bc.Source}: Accepted=false", StringComparison.Ordinal),
                    $"Expected structured boolean verdict for {bc.OrderType}. diag='{diag}', hard='{hard}'");
            }

            // Research queue rejection via EditableQueueToolHandler surfaces DepartmentOfScience.ValidateOrderEnqueueTechnology: Accepted=false.
            var qView = ExplicitQueueView();
            var qPlan = EditableQueueToolHandler.MakeQueuePlan(
                qView, "r7b-tech-q",
                new Dictionary<string, string> { ["op"] = "add", ["tech"] = "Technology_Era1_Carpentry" },
                research: true);
            var qOut = EditableQueueToolHandler.ExecuteSteps(
                qView, qPlan, (_, _) => Task.CompletedTask,
                cmd => Task.FromResult(new GameActionResultDto
                {
                    ActionId = cmd.ActionId,
                    ActionType = cmd.ActionType,
                    Succeeded = false,
                    OrderType = "OrderEnqueueTechnology",
                    OrderResponse = "Invalid",
                    PostOrderResponse = "Invalid",
                    ValidationStatus = "Rechecked",
                    Message = "Order OrderEnqueueTechnology failed (Invalid).",
                    EngineFailureFlags = null,
                    ValidationReadings = new List<OrderValidationReading>
                    {
                        new() { Source = "DepartmentOfScience.ValidateOrderEnqueueTechnology", Accepted = false }
                    }
                }),
                _ => Task.FromResult<EmpireCompleteHumanView?>(null),
                CancellationToken.None).GetAwaiter().GetResult();

            Assert(!qOut.Succeeded &&
                   qOut.Feedback.Contains("DepartmentOfScience.ValidateOrderEnqueueTechnology: Accepted=false", StringComparison.Ordinal),
                $"Research queue rejection must surface DepartmentOfScience.ValidateOrderEnqueueTechnology: Accepted=false. Got:\n{qOut.Feedback}");
        });

        run("DeepR7B-5: End-to-end SimulationOrderToolHandler rejection path for enact_civic & adopt_religion preserves native failure flags over wire JSON", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.LoadId = "r7b-load";
            view.Meta.SandboxFrame = 90;
            view.Meta.BridgeVersion = "0.6.17";
            view.CultureAndCivics.CanAffordEnactCivic = true;
            view.CultureAndCivics.Civics.Add(new CivicStateDto
            {
                DefinitionName = "Civics_Army01",
                Status = "Available",
                CanEnactNow = true,
                ActivateFailureFlags = "None",
                Choices = new List<CivicChoiceDto> { new() { ChoiceIndex = 0, Name = "Conscription" } }
            });
            view.Religion.StateReligionIndex = 0;
            view.Religion.KnownReligions.Add(new ReligionSummaryDto
            {
                ReligionIndex = 1,
                Name = "ForeignFaith",
                ReligionStatus = "Active",
                CanBeStateReligion = true,
                ConversionKnown = true,
                CanConvertTo = true,
                ConvertFailureFlags = "None"
            });

            // (a) enact_civic rejected on Sandbox with CivicActionFailureFlag.NotEnoughInfluence.
            var civicHttp = new ScriptedObservations();
            civicHttp.Add(new GameActionBatchResponse
            {
                Turn = view.Meta.Turn,
                EmpireIndex = view.Meta.EmpireIndex,
                TotalCommands = 1,
                FailedCount = 1,
                Results = new List<GameActionResultDto>
                {
                    new()
                    {
                        ActionId = "civic-rej",
                        ActionType = "activate_civic",
                        OrderType = "OrderActivateCivic",
                        Succeeded = false,
                        OrderResponse = "Invalid",
                        PostOrderResponse = "Invalid",
                        ValidationStatus = "Rechecked",
                        ValidationFrame = 90,
                        Message = "Order OrderActivateCivic failed (Invalid).",
                        EngineFailureFlags = new List<string> { "NotEnoughInfluence" },
                        ValidationReadings = new List<OrderValidationReading>
                        {
                            new() { Source = "DepartmentOfDevelopment.ValidateOrderActivateCivic", Accepted = false },
                            new()
                            {
                                Source = "DepartmentOfDevelopment.FillCivicActivateFailureFlags",
                                Masks = new List<EngineFlags>
                                {
                                    new() { EnumType = "CivicActionFailureFlag", MaskHex = "0x4", Names = new[] { "NotEnoughInfluence" } }
                                }
                            }
                        }
                    }
                }
            });
            civicHttp.Replies.Enqueue(new HttpResponseMessage(HttpStatusCode.NotFound));
            using var civicBridge = new BridgeApiClient(new HttpClient(civicHttp) { BaseAddress = new Uri("http://test.invalid") });
            var civicCtx = new ToolSessionContext(view.Meta.Turn, view.Meta.EmpireIndex, new ArenaMatchConfig(), civicBridge, null!, null!);
            var civicOut = new SimulationOrderToolHandler().ExecuteAsync(
                civicCtx, new LlmToolCall { Id = "civic-rej", Name = "enact_civic" },
                TurnToolCatalog.AllSpecs["enact_civic"],
                new Dictionary<string, string> { ["civic"] = "Civics_Army01", ["choice"] = "0" },
                view, default).GetAwaiter().GetResult();

            Assert(!civicOut.Succeeded &&
                   civicOut.Feedback.Contains("ERROR [Invalid]", StringComparison.Ordinal) &&
                   civicOut.Feedback.Contains("Engine validation [NotEnoughInfluence].", StringComparison.Ordinal),
                $"enact_civic rejection must preserve native NotEnoughInfluence flag. Got:\n{civicOut.Feedback}");

            // (b) adopt_religion rejected on Sandbox with ReligionFailureFlags.InReformation.
            var relHttp = new ScriptedObservations();
            relHttp.Add(new GameActionBatchResponse
            {
                Turn = view.Meta.Turn,
                EmpireIndex = view.Meta.EmpireIndex,
                TotalCommands = 1,
                FailedCount = 1,
                Results = new List<GameActionResultDto>
                {
                    new()
                    {
                        ActionId = "rel-rej",
                        ActionType = "change_state_religion",
                        OrderType = "OrderChangeReligion",
                        Succeeded = false,
                        OrderResponse = "Invalid",
                        PostOrderResponse = "Invalid",
                        ValidationStatus = "Rechecked",
                        ValidationFrame = 90,
                        Message = "Order OrderChangeReligion failed (Invalid).",
                        EngineFailureFlags = new List<string> { "InReformation" },
                        ValidationReadings = new List<OrderValidationReading>
                        {
                            new() { Source = "DepartmentOfReligion.ValidateOrderChangeReligion", Accepted = false },
                            new()
                            {
                                Source = "DepartmentOfReligion.CanChangeReligion",
                                Accepted = false,
                                Masks = new List<EngineFlags>
                                {
                                    new() { EnumType = "ReligionFailureFlags", MaskHex = "0x80", Names = new[] { "InReformation" } }
                                }
                            }
                        }
                    }
                }
            });
            relHttp.Replies.Enqueue(new HttpResponseMessage(HttpStatusCode.NotFound));
            using var relBridge = new BridgeApiClient(new HttpClient(relHttp) { BaseAddress = new Uri("http://test.invalid") });
            var relCtx = new ToolSessionContext(view.Meta.Turn, view.Meta.EmpireIndex, new ArenaMatchConfig(), relBridge, null!, null!);
            var relOut = new SimulationOrderToolHandler().ExecuteAsync(
                relCtx, new LlmToolCall { Id = "rel-rej", Name = "adopt_religion" },
                TurnToolCatalog.AllSpecs["adopt_religion"],
                new Dictionary<string, string> { ["religionId"] = "1" },
                view, default).GetAwaiter().GetResult();

            Assert(!relOut.Succeeded &&
                   relOut.Feedback.Contains("ERROR [Invalid]", StringComparison.Ordinal) &&
                   relOut.Feedback.Contains("Engine validation [InReformation].", StringComparison.Ordinal),
                $"adopt_religion rejection must preserve native InReformation flag. Got:\n{relOut.Feedback}");
        });
    }
}
