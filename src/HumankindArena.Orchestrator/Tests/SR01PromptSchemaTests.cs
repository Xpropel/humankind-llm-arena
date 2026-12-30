using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-01 prompt budgeting, Batch2PromptFormatters HighCapacity1M70 scaling, dynamic diplomacy schema
/// wording (MR30-P2-1), memory rendering, and SR-02 anchor verification tests.
/// </summary>
public static class SR01PromptSchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR01-1: PromptBudgetPolicy preserves pinned 80K/1M70 constants and scales resolvers cleanly across Legacy80K, 500K, and HighCapacity1M70", () =>
        {
            var leg = PromptBudgetPolicy.Legacy80K;
            var mid = PromptBudgetPolicy.FromContextWindow(500_000, 0.70, true);
            var hi = PromptBudgetPolicy.HighCapacity1M70;

            Assert(PromptBudget.TargetUserPromptChars == 80_000 &&
                   PromptBudget.SoftBudgetChars == 78_000 &&
                   TurnPromptAssembler.ToolAvailabilityMaxItems == 6 &&
                   TurnPromptAssembler.ToolAvailabilityMaxChars == 600,
                "Legacy 80K and ToolAvailability default constants must remain untouched.");

            Assert(hi.TargetUserPromptChars == 420_000 &&
                   hi.MaxL24CharsNatural == 220_000 &&
                   hi.ContinuationTriggerChars == 900_000 &&
                   hi.ContinuationHardBudgetChars == 980_000 &&
                   PromptBudgetPolicy.MaxSafeHighCapacityInputTokens == 570_000 &&
                   hi.IsHighCapacity && !leg.IsHighCapacity && mid.IsHighCapacity,
                "Pinned HighCapacity1M70 constants and IsHighCapacity flags must remain exact.");

            var (legItems, legChars) = leg.ResolveToolAvailabilityLimits();
            var (midItems, midChars) = mid.ResolveToolAvailabilityLimits();
            var (hiItems, hiChars) = hi.ResolveToolAvailabilityLimits();
            Assert(legItems == 6 && legChars == 600 &&
                   midItems > legItems && midItems < hiItems &&
                   midChars > legChars && midChars < hiChars &&
                   hiItems == 64 && hiChars == 6_000,
                $"ToolAvailability scaling mismatch: leg=({legItems},{legChars}) mid=({midItems},{midChars}) hi=({hiItems},{hiChars}).");

            for (int level = 0; level <= PromptBudget.MaxGuardLevel; level++)
            {
                var legL29 = leg.ResolveL29SubBudgets(level);
                var baseL29 = PromptBudget.ResolveL29SubBudgets(level);
                Assert(legL29 == baseL29 && leg.ResolveL29CombinedCap(level) == PromptBudget.ResolveL29CombinedCap(level),
                    $"Legacy80K L2.9 budgets at guard {level} must match PromptBudget exactly.");

                var hiL29 = hi.ResolveL29SubBudgets(level);
                int hiCap = hi.ResolveL29CombinedCap(level);
                int outerCap = level >= 3 ? 16_000 : (level >= 2 ? 28_000 : 48_000);
                Assert(hiL29.Military > legL29.Military && hiL29.Diplomacy > legL29.Diplomacy &&
                       hiCap >= hiL29.Military + hiL29.Diplomacy + 282 && hiCap <= outerCap,
                    $"HighCapacity1M70 L2.9 budgets at guard {level} invalid: mil={hiL29.Military}, dip={hiL29.Diplomacy}, cap={hiCap}, outer={outerCap}.");
            }

            Assert(leg.ResolveMaxResourceLedgerChars() == PromptBudget.MaxResourceLedgerChars &&
                   hi.ResolveMaxResourceLedgerChars() == 6_000 &&
                   leg.ResolveMaxLegacyTraitsChars() == PromptBudget.MaxLegacyTraitsChars &&
                   hi.ResolveMaxLegacyTraitsChars() == 4_000 &&
                   leg.ResolveMaxEndGameEnabledShown() == 6 && hi.ResolveMaxEndGameEnabledShown() == 32 &&
                   leg.ResolveMaxCityAdminOpsShown() == 8 && hi.ResolveMaxCityAdminOpsShown() == 32 &&
                   leg.ResolveMaxBuyTerritoryShown() == 6 && hi.ResolveMaxBuyTerritoryShown() == 32 &&
                   leg.ResolveMaxForeignArmiesShown() == 12 && hi.ResolveMaxForeignArmiesShown() == 48 &&
                   leg.ResolveMaxCultureOptions(0) == 6 && hi.ResolveMaxCultureOptions(0) == 24 &&
                   leg.ResolveMaxNotifications(0) == 10 && hi.ResolveMaxNotifications(0) == 40 &&
                   leg.ResolveMaxBattleTelemetry(0) == 6 && hi.ResolveMaxBattleTelemetry(0) == 24 &&
                   leg.ResolveMaxSiegeTelemetry(0) == 4 && hi.ResolveMaxSiegeTelemetry(0) == 20 &&
                   leg.ResolveMaxCompletedTechsShown(0) == 12 && hi.ResolveMaxCompletedTechsShown(0) == 64 &&
                   leg.ResolveMaxPendingCivicLines(2) == PromptBudget.MaxPendingCivicLines && hi.ResolveMaxPendingCivicLines(2) == 16,
                "One or more PromptBudgetPolicy scaling resolvers diverged from expected Legacy80K/HighCapacity1M70 bounds.");

            var report = new PromptSectionReport { TotalChars = 250_000 };
            Assert(!report.WithinTarget && !report.WithinSoftBudget,
                "PromptSectionReport without overrides must evaluate against legacy 80K/78K.");
            report.TargetUserPromptCharsOverride = hi.TargetUserPromptChars;
            report.SoftBudgetCharsOverride = hi.SoftBudgetChars;
            Assert(report.WithinTarget && report.WithinSoftBudget &&
                   report.EffectiveTargetUserPromptChars == 420_000 &&
                   report.EffectiveSoftBudgetChars == 400_000,
                "PromptSectionReport with HighCapacity1M70 overrides must report WithinTarget/WithinSoftBudget accurately.");
        });

        run("SR01-2: FormatToolAvailabilitySummary clips at 6/600 under Legacy80K and renders full 10-tool list under HighCapacity1M70", () =>
        {
            var view = BuildBaseView();
            var excluded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["claim_wonder"] = "NoClaimableWonderNow",
                ["found_outpost"] = "NoEligibleArmyAtUnclaimedTile",
                ["upgrade_outpost"] = "InsufficientInfluenceForUpgrade",
                ["attach_outpost"] = "RequiresBothCityAndCompletedOutpost",
                ["advance_era"] = "InsufficientEraStars",
                ["enact_civic"] = "NoAvailableCivicNow",
                ["pick_tenet"] = "NoAvailableUnclaimedTenets",
                ["trade_buy"] = "NoBuyableForeignResources",
                ["grievance"] = "NoMetMajorEmpires",
                ["minor_action"] = "NoKnownMinorFactions"
            };

            string legSummary = TurnPromptAssembler.FormatToolAvailabilitySummary(excluded, view, PromptBudgetPolicy.Legacy80K);
            string defaultSummary = TurnPromptAssembler.FormatToolAvailabilitySummary(excluded, view);
            string hiSummary = TurnPromptAssembler.FormatToolAvailabilitySummary(excluded, view, PromptBudgetPolicy.HighCapacity1M70);

            Assert(legSummary == defaultSummary && legSummary.Length <= TurnPromptAssembler.ToolAvailabilityMaxChars &&
                   legSummary.Contains("(+" , StringComparison.Ordinal),
                $"Legacy80K summary must match default 2-arg output <= 600 chars with overflow marker: {legSummary}");

            Assert(!hiSummary.Contains("(+" , StringComparison.Ordinal) &&
                   hiSummary.Contains("`minor_action`", StringComparison.Ordinal) &&
                   hiSummary.Contains("`grievance`", StringComparison.Ordinal) &&
                   hiSummary.Contains("`trade_buy`", StringComparison.Ordinal) &&
                   hiSummary.Contains("`claim_wonder`", StringComparison.Ordinal),
                $"HighCapacity1M70 summary must expose all 10 excluded tools without clipping: {hiSummary}");
        });

        run("SR01-3: Batch2PromptFormatters scale EndGame/CityAdmin/BuyTerritory/TechDiag cleanly while preserving reflection signatures", () =>
        {
            var view = BuildBaseView();

            var miBuyLegacy = typeof(TurnPromptAssembler).GetMethod("FormatBuyTerritoryDiagnosticsLine", BindingFlags.NonPublic | BindingFlags.Static);
            var miTechLegacy = typeof(TurnPromptAssembler).GetMethod("FormatTechPrerequisiteDiagnosticsLine", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(miBuyLegacy != null && miTechLegacy != null,
                "Legacy reflection signatures FormatBuyTerritoryDiagnosticsLine / FormatTechPrerequisiteDiagnosticsLine must remain unambiguous.");

            var buyCity = new SettlementCompleteState
            {
                SettlementGuid = 3000UL,
                Name = "BorderCity",
                Status = "City",
                PurchasableTerritories = Enumerable.Range(1, 10).Select(t => new BuyTerritoryOptionDto
                {
                    TerritoryIndex = t,
                    CanBuyNow = false,
                    FailureFlags = "ActionLocked"
                }).ToList()
            };
            var miBuyPolicy = typeof(TurnPromptAssembler).GetMethod("FormatBuyTerritoryDiagnosticsLineForPolicy", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(miBuyPolicy != null, "Missing FormatBuyTerritoryDiagnosticsLineForPolicy.");
            string buyLeg = (string)miBuyPolicy!.Invoke(null, new object[] { buyCity, view.Meta, PromptBudgetPolicy.Legacy80K })!;
            string buyHi = (string)miBuyPolicy.Invoke(null, new object[] { buyCity, view.Meta, PromptBudgetPolicy.HighCapacity1M70 })!;
            Assert(buyLeg.Contains("+4 more", StringComparison.Ordinal) &&
                   !buyHi.Contains("more;", StringComparison.Ordinal) &&
                   buyHi.Contains("Terr#10", StringComparison.Ordinal),
                $"BuyTerritory policy scaling failed.\nleg={buyLeg}\nhi={buyHi}");

            var techState = new TechnologyCompleteState
            {
                AllTechnologies = Enumerable.Range(1, 6).Select(i => new TechnologyNodeDto
                {
                    DefinitionName = $"Technology_Era2_Test{i}",
                    EraIndex = 2,
                    State = "Available",
                    UnlockedActions = new List<string> { "Act1", "Act2", "Act3", "Act4", "Act5", "Act6" }
                }).ToList()
            };
            var miTechPolicy = typeof(TurnPromptAssembler).GetMethod("FormatTechPrerequisiteDiagnosticsLineForPolicy", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(miTechPolicy != null, "Missing FormatTechPrerequisiteDiagnosticsLineForPolicy.");
            string techLeg = (string)miTechPolicy!.Invoke(null, new object[] { techState, PromptBudgetPolicy.Legacy80K })!;
            string techHi = (string)miTechPolicy.Invoke(null, new object[] { techState, PromptBudgetPolicy.HighCapacity1M70 })!;
            Assert(techLeg.Contains("+4 more", StringComparison.Ordinal) &&
                   !techHi.Contains("more;", StringComparison.Ordinal) &&
                   techHi.Contains("Act6", StringComparison.Ordinal),
                $"TechPrerequisite policy scaling failed.\nleg={techLeg}\nhi={techHi}");

            var adminCity = new SettlementCompleteState
            {
                SettlementGuid = 3001UL,
                Name = "AdminCity",
                Status = "City",
                SettlementActionSummaries = Enumerable.Range(1, 12).Select(i => new SettlementActionSummaryDto
                {
                    OperationName = $"op_{i:D2}",
                    CanDoNow = true,
                    IsAvailable = true
                }).ToList()
            };
            var miAdminPolicy = typeof(TurnPromptAssembler).GetMethod(
                "FormatCityAdminOpSummaryLine",
                BindingFlags.NonPublic | BindingFlags.Static,
                null,
                new[] { typeof(SettlementCompleteState), typeof(EmpireCompleteHumanView), typeof(PromptBudgetPolicy) },
                null);
            Assert(miAdminPolicy != null, "Missing policy-aware FormatCityAdminOpSummaryLine overload.");
            string adminLeg = (string)miAdminPolicy!.Invoke(null, new object[] { adminCity, view, PromptBudgetPolicy.Legacy80K })!;
            string adminHi = (string)miAdminPolicy.Invoke(null, new object[] { adminCity, view, PromptBudgetPolicy.HighCapacity1M70 })!;
            Assert(adminLeg.Contains("+4 more", StringComparison.Ordinal) &&
                   !adminHi.Contains("more", StringComparison.Ordinal) &&
                   adminHi.Contains("op_12=READY", StringComparison.Ordinal),
                $"CityAdminOp policy scaling failed.\nleg={adminLeg}\nhi={adminHi}");

            var endGameView = BuildBaseView();
            endGameView.Meta.EndGame = new EndGameStatusDto
            {
                EndGameStatus = "NotEnded",
                Conditions = Enumerable.Range(1, 9).Select(i => new EndGameConditionDto
                {
                    TypeName = $"Cond{i}",
                    IsEnabled = true
                }).ToList()
            };
            var miEndGamePolicy = typeof(TurnPromptAssembler).GetMethod(
                "FormatEndGameEngineRulesLine",
                BindingFlags.NonPublic | BindingFlags.Static,
                null,
                new[] { typeof(EmpireCompleteHumanView), typeof(PromptBudgetPolicy) },
                null);
            Assert(miEndGamePolicy != null, "Missing policy-aware FormatEndGameEngineRulesLine overload.");
            string egLeg = (string)miEndGamePolicy!.Invoke(null, new object[] { endGameView, PromptBudgetPolicy.Legacy80K })!;
            string egHi = (string)miEndGamePolicy.Invoke(null, new object[] { endGameView, PromptBudgetPolicy.HighCapacity1M70 })!;
            Assert(egLeg.Contains("+3 more", StringComparison.Ordinal) &&
                   !egHi.Contains("; +", StringComparison.Ordinal) &&
                   egHi.Contains("Cond9", StringComparison.Ordinal),
                $"EndGameEngineRules policy scaling failed.\nleg={egLeg}\nhi={egHi}");
        });

        run("SR01-4: StrategicNotebookPromptRenderer keeps 16/8 bounded window on Legacy80K and surfaces all 40 pins + 25 chronicle entries under HighCapacity1M70", () =>
        {
            var nb = new EmpireStrategicNotebookDto
            {
                EmpireIndex = 0,
                LastUpdatedTurn = 420,
                PinnedMilestones = Enumerable.Range(1, 40).Select(i => $"[T{i}] Pin milestone #{i}").ToList(),
                TurnChronicle = Enumerable.Range(1, 25).Select(i => $"[T{395 + i}] Chronicle summary #{i} " + new string('a', 120)).ToList()
            };

            string legMem = StrategicNotebookPromptRenderer.RenderForPrompt(nb, PromptVerbosity.Full, PromptBudgetPolicy.Legacy80K);
            string hiMem = StrategicNotebookPromptRenderer.RenderForPrompt(nb, PromptVerbosity.Full, PromptBudgetPolicy.HighCapacity1M70);

            Assert(legMem.Contains("latest `16` shown in full", StringComparison.Ordinal) &&
                   legMem.Contains("older `24` as one-line index", StringComparison.Ordinal) &&
                   legMem.Contains("latest `8` of `25` stored entries", StringComparison.Ordinal),
                $"Legacy80K memory renderer must keep bounded 16/8 windows:\n{legMem}");

            Assert(!hiMem.Contains("older `", StringComparison.Ordinal) &&
                   !hiMem.Contains("older one-line digests", StringComparison.Ordinal) &&
                   hiMem.Contains("Pin milestone #1", StringComparison.Ordinal) &&
                   hiMem.Contains("Pin milestone #40", StringComparison.Ordinal) &&
                   hiMem.Contains("Chronicle summary #1", StringComparison.Ordinal) &&
                   hiMem.Contains("Chronicle summary #25", StringComparison.Ordinal),
                $"HighCapacity1M70 memory renderer must show all 40 pins and 25 chronicle entries:\n{hiMem}");
        });

        run("SR01-5 (MR30-P2-1): DynamicActionSchemaPersonalizer EnrichDiplomacy clarifies live native verb derivation and excludes cheats", () =>
        {
            var view = BuildBaseView();
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1 });
            view.Diplomacy = new DiplomacyCompleteState
            {
                ExpansionActive = false,
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new MajorDiplomaticRelationDto
                    {
                        OtherEmpireIndex = 1,
                        AvailableActions = new List<DiplomaticActionOptionDto>
                        {
                            new DiplomaticActionOptionDto { Action = "ProposeEndWarTreaty", IsAvailable = true },
                            new DiplomaticActionOptionDto { Action = "ProposeAllianceTreaty", IsAvailable = true },
                            new DiplomaticActionOptionDto { Action = "DeclareInternationalCrisis", IsAvailable = true },
                            new DiplomaticActionOptionDto { Action = "ForceWhitePeace", IsAvailable = true }
                        }
                    }
                }
            };

            var parameters = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["action"] = new JsonObject { ["type"] = "string", ["description"] = "static" },
                    ["empireId"] = new JsonObject { ["type"] = "integer" }
                }
            };

            DynamicActionSchemaPersonalizer.Enrich("diplomacy", parameters, view);
            var actionProp = parameters["properties"]!["action"]!.AsObject();
            string desc = actionProp["description"]!.GetValue<string>();
            var values = actionProp["enum"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();

            Assert(values.Contains("ProposeEndWarTreaty", StringComparer.Ordinal) &&
                   values.Contains("ProposeAllianceTreaty", StringComparer.Ordinal) &&
                   !values.Contains("DeclareInternationalCrisis", StringComparer.Ordinal) &&
                   !values.Contains("ForceWhitePeace", StringComparer.Ordinal),
                $"Unexpected live diplomacy enum values: {string.Join(", ", values)}");
            Assert(desc.Contains("dynamically derived", StringComparison.OrdinalIgnoreCase) &&
                   desc.Contains("native diplomacy state", StringComparison.OrdinalIgnoreCase) &&
                   desc.Contains("cheats excluded", StringComparison.OrdinalIgnoreCase),
                $"EnrichDiplomacy description must explain live native derivation: {desc}");
        });

        run("SR01-6: Prompt hygiene, line caps, and SR-02 anchor invariants for MemoryStore & MandatoryDecisionService", () =>
        {
            Assert(EmpireStrategicMemoryStore.SoftSectionCharLimit == 2000 &&
                   EmpireStrategicMemoryStore.HardSectionCharCeiling == 3200 &&
                   EmpireStrategicMemoryStore.HardChronicleEntryCharCeiling == 2400 &&
                   MandatoryDecisionService.DefaultSoftGateDegradeAfterRound == 10,
                "SR-02 anchor constants changed unexpectedly.");

            string root = FindRepoRoot();
            var caps = new (string Path, int MaxLines)[]
            {
                ("src/HumankindArena.CliHost/Prompts/PromptBudget.cs", 980),
                ("src/HumankindArena.CliHost/Prompts/PromptBudget.Policy.cs", 980),
                ("src/HumankindArena.CliHost/Prompts/Batch2PromptFormatters.cs", 980),
                ("src/HumankindArena.CliHost/Prompts/TurnPromptAssembler.Policy.cs", 980),
                ("src/HumankindArena.CliHost/Prompts/PromptMemoryRenderer.cs", 980),
                ("src/HumankindArena.CliHost/Prompts/Sections/CoreAndEconomyPromptSection.cs", 970),
                ("src/HumankindArena.CliHost/Prompts/Sections/SocietyAndWondersPromptSection.cs", 970),
                ("src/HumankindArena.CliHost/Prompts/Sections/MilitaryAndDiplomacyPromptSection.cs", 970),
                ("src/HumankindArena.CliHost/Prompts/Sections/SettlementPromptSection.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.cs", 970),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.Military.cs", 970),
                ("src/HumankindArena.CliHost/MandatoryDecisionService.cs", 940),
                ("src/HumankindArena.CliHost/MandatoryDecisionService.WakeUp.cs", 970),
                ("src/HumankindArena.Orchestrator/Tests/SR01PromptSchemaTests.cs", 1_000)
            };
            string[] bannedDeterminism = { "DateTime." + "Now", "DateTime." + "UtcNow", "Guid." + "NewGuid", "new " + "Random", "Environment." + "TickCount" };
            foreach (var (rel, maxLines) in caps)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                string text = File.ReadAllText(full, Encoding.UTF8);
                int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lineCount > 0 && lineCount <= maxLines, $"{rel} has {lineCount} lines (cap {maxLines}).");
                foreach (string token in bannedDeterminism)
                    Assert(!text.Contains(token, StringComparison.Ordinal), $"{rel} contains forbidden nondeterministic token `{token}`.");
            }
        });

        run("SR01-7 (SR01-P0-1): ForceAIControl=true in BattleState.Confirmation retains hard-lock, wake-up, and explicit non-auto-confirm warnings", () =>
        {
            var view = BuildBaseView();
            view.Meta.EmpireIndex = 2;
            view.Meta.BridgeVersion = "0.6.20";
            view.Meta.KnownFameStandings = new List<FameStandingDto>
            {
                new FameStandingDto { EmpireIndex = 0 },
                new FameStandingDto { EmpireIndex = 2 }
            };
            var battle = new BattleCompleteState
            {
                BattleGuid = 5580UL,
                ViewerBattleSlot = 0,
                BattleState = BattleActionPolicy.StateConfirmation,
                IsFinished = false,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 2,
                AttackerMainArmyGuid = 2768UL,
                DefenderMainArmyGuid = 2707UL,
                AttackerConfirmationReady = true,
                DefenderConfirmationReady = false,
                CanHumanInstantResolve = true,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 2,
                    BattleState = BattleActionPolicy.StateConfirmation,
                    ViewerRole = "Defender",
                    OwnGroupRole = "Defender",
                    OwnContenderVerified = true,
                    OwnConfirmationReady = false,
                    CanConfirmNow = true,
                    CanRequestInstantResolveNow = true,
                    CanSetAiControlNow = true,
                    ForceAIControl = true,
                    PlayerControlEnabled = true
                }
            };
            view.Military.ActiveBattles = new List<BattleCompleteState> { battle };

            Assert(MandatoryDecisionService.BattleStateRequiresViewerCommand(battle, 2),
                "Confirmation (3) must remain required even when ForceAIControl=true (BattleBrain ignores ForceAIControl in Confirmation).");
            Assert(MandatoryDecisionService.BattleRequiresViewerCommandNow(view, battle),
                "BattleRequiresViewerCommandNow must stay true for unconfirmed defender with ForceAIControl=true.");
            var gate = MandatoryDecisionService.EvaluateEndTurnGate(view, currentRound: 1, turnSummary: "test");
            Assert(!gate.AllowedToEndTurn && gate.BlockingItems.Any(i => i.Category == "ActiveBattle" && i.ReferenceId == "5580"),
                "EvaluateEndTurnGate must block end_turn while Confirmation (3) is unconfirmed even with ForceAIControl=true.");
            Assert(MandatoryDecisionService.EvaluateSameTurnWakeUpItems(view).Any(i => i.Category == "ActiveBattle" && i.ReferenceId == "5580"),
                "EvaluateSameTurnWakeUpItems must include unconfirmed Confirmation (3) with ForceAIControl=true.");
            string lockText = MandatoryDecisionService.EvaluateAll(view).Single(i => i.Category == "ActiveBattle").ShortPromptLine;
            Assert(lockText.Contains("does NOT auto-confirm Confirmation", StringComparison.Ordinal),
                $"ActiveBattle hard-lock prompt must warn that ForceAIControl does not auto-confirm Confirmation: {lockText}");

            var parameters = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["battleId"] = new JsonObject { ["type"] = "string" },
                    ["action"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["enum"] = new JsonArray("confirm", "instant", "retreat", "ai"),
                        ["description"] = "static"
                    }
                }
            };
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("battle_command", parameters, view);
            string schemaDesc = parameters["properties"]!["action"]!["description"]!.GetValue<string>();
            Assert(schemaDesc.Contains("does NOT auto-confirm Confirmation", StringComparison.Ordinal) &&
                   schemaDesc.Contains("confirm or instant", StringComparison.Ordinal) &&
                   !schemaDesc.Contains("retreat", StringComparison.Ordinal),
                $"battle_command schema description must match battle's own allowed resolution commands (confirm or instant, no retreat): {schemaDesc}");

            var manualParams = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["battleId"] = new JsonObject { ["type"] = "string" },
                    ["action"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["enum"] = new JsonArray("confirm", "instant", "retreat", "ai"),
                        ["description"] = "static"
                    }
                }
            };
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("battle_command", manualParams, view, requireManualBattles: true, replyOnly: false);
            string manualDesc = manualParams["properties"]!["action"]!["description"]!.GetValue<string>();
            Assert(manualDesc.Contains("does NOT auto-confirm Confirmation", StringComparison.Ordinal) &&
                   !manualDesc.Contains("instant", StringComparison.Ordinal),
                $"Manual-battle Confirmation schema warning must omit forbidden `instant`: {manualDesc}");

            battle.DefenderConfirmationReady = true;
            battle.ViewerTurn.OwnConfirmationReady = true;
            battle.ViewerTurn.CanConfirmNow = false;
            Assert(!MandatoryDecisionService.BattleStateRequiresViewerCommand(battle, 2) &&
                   MandatoryDecisionService.EvaluateEndTurnGate(view, currentRound: 1, turnSummary: "test").AllowedToEndTurn,
                "Once defender actually confirms, Confirmation (3) must release the hard-lock cleanly.");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView() => new EmpireCompleteHumanView
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0,
            Turn = 420,
            NumberOfMajorEmpires = 4,
            KnownFameStandings = new List<FameStandingDto> { new FameStandingDto { EmpireIndex = 0 } }
        },
        EraAndCulture = new EraAndCultureState { CurrentEraIndex = 6 },
        Diplomacy = new DiplomacyCompleteState(),
        Technology = new TechnologyCompleteState(),
        Economy = new EconomyAndResourcesState(),
        Military = new MilitaryCompleteState(),
        Settlements = new List<SettlementCompleteState>()
    };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
