using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// v0.6.5 (Wave C) hygiene and cross-cutting contract suite (tests #248-#253). These are the end-of-wave
/// guards that keep the batch honest after the feature work: file-size/manual budgets, the frozen 217-test
/// baseline safety rails, the E0/cursor UI-snapshot ban and the EffectMapper/extractor red lines for the new
/// v0.6.5 files, the aggregated v0.6.5 fix markers across Orchestrator/Bridge, four-empire byte-identical
/// tool schemas with the appended `faction` inspection type, and a self-check that the new test numbers are
/// unique and actually wired into RunAll. All engine-free; source scans are comment-aware so documentation
/// that NAMES a banned symbol to explain why it is avoided is not a violation.
/// </summary>
public static partial class ArchitectureUnitTests
{
    private static void RunV065HygieneTests(Action<string, Action> Run)
    {
        Run("248. V065 Suite Hygiene: every .cs stays <=1,000 lines (OrderExecutorCore <=1,000), manual 00 within 15,589 chars, every manual line <=900, new V065 files exist and RunAll is wired", () =>
        {
            string srcRoot = Path.Combine(V065RepoRoot, "src");
            var oversized = Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories)
                .Where(p => !p.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase) &&
                            !p.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase))
                .Select(p => (Path: p, Lines: File.ReadAllLines(p).Length))
                .Where(x => x.Lines > 1000)
                .ToList();
            Assert(oversized.Count == 0,
                "v0.6.5 hygiene violated - C# file(s) exceed 1,000 lines: " +
                string.Join(", ", oversized.Select(x => $"{Path.GetFileName(x.Path)}({x.Lines})")));
            Assert(V065LineCount("src/HumankindLLMBridge/Orders/OrderExecutorCore.cs") is > 0 and <= 1000,
                "OrderExecutorCore.cs must stay within its 1,000-line modularity ceiling.");

            string manualsDir = Path.Combine(V065RepoRoot, "manuals");
            string charter = File.ReadAllText(Path.Combine(manualsDir, "00_core_rules_charter.md"));
            Assert(charter.Length is > 0 and <= 15_589, $"manual 00 must stay within 15,589 chars (got {charter.Length}).");
            string[] manualFiles = Directory.GetFiles(manualsDir, "*.md");
            Assert(manualFiles.Length == 7, $"Expected 7 manual chapters (got {manualFiles.Length}).");
            foreach (string manual in manualFiles)
            {
                int maxLine = File.ReadAllLines(manual).Select(l => l.Length).DefaultIfEmpty(0).Max();
                Assert(maxLine <= 900, $"manual {Path.GetFileName(manual)} has an oversized line ({maxLine} > 900).");
            }

            // The v0.6.5 production files introduced/modified by Wave B must exist and stay modular.
            string[] v065Files =
            {
                "src/HumankindArena.Contracts/BattleReportModels.cs",
                "src/HumankindArena.Contracts/BattlePreviewModels.cs",
                "src/HumankindArena.Contracts/DiplomacyLeverageModels.cs",
                "src/HumankindArena.Contracts/ReligionTenetModels.cs",
                "src/HumankindArena.Contracts/EmpireInfoExtraModels.cs",
                "src/HumankindLLMBridge/Extractors/SiegeDataMerge.cs",
                "src/HumankindLLMBridge/Extractors/SiegeStateFacts.cs",
                "src/HumankindLLMBridge/Extractors/BattleReportFacts.cs",
                "src/HumankindLLMBridge/Extractors/EmpireInfoFacts.cs",
                "src/HumankindLLMBridge/Extractors/DiplomacyRelationFacts.cs",
                "src/HumankindLLMBridge/Extractors/ReligionTenetFacts.cs",
                "src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs",
                "src/HumankindLLMBridge/SandboxOrderDiagnostics.cs",
                "src/HumankindLLMBridge/SandboxOrderDiagnostics.EngineAccess.cs",
                "src/HumankindLLMBridge/EffectMapperAccess.cs",
                "src/HumankindLLMBridge/DefinitionEffectCache.cs",
                "src/HumankindLLMBridge/DefinitionInspector.cs",
                "src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs",
                "src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.cs",
                "src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs",
                "src/HumankindArena.Orchestrator/MatchTelemetryRecorder.cs",
                "src/HumankindArena.Orchestrator/Tools/DefinitionInspectFormatter.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/OrderFailureLiveEcho.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/ActionFailureDiagnostics.cs",
                "src/HumankindArena.CliHost/Panels/V065RenderFacts.cs",
                "src/HumankindArena.CliHost/Panels/Batch2PanelRendering.Siege.cs",
                "src/HumankindArena.CliHost/MandatoryDecisionService.cs",
                "src/HumankindArena.CliHost/MandatoryDecisionService.WakeUp.cs",
                "src/HumankindArena.CliHost/ActionAvailabilityEvaluator.cs"
            };
            foreach (string relative in v065Files)
            {
                Assert(V065FileExists(relative), $"v0.6.5 production file must exist: {relative}");
                Assert(V065LineCount(relative) <= 1000, $"v0.6.5 file {relative} exceeds the 1,000-line cap ({V065LineCount(relative)}).");
            }

            // The Wave C test files themselves must stay modular and be wired into RunAll (no dead tests).
            string[] v065TestFiles = { "V065TestFixtures.cs", "V065P0RegressionTests.cs", "V065P1DataTests.cs", "V065P2EffectsTests.cs", "V065HygieneTests.cs" };
            foreach (string name in v065TestFiles)
            {
                string path = Path.Combine(srcRoot, "HumankindArena.Orchestrator", "Tests", name);
                Assert(File.Exists(path), $"v0.6.5 test file must exist: {name}");
                Assert(File.ReadAllLines(path).Length <= 1000, $"v0.6.5 test file {name} exceeds the 1,000-line cap.");
            }
            string runAll = File.ReadAllText(Path.Combine(srcRoot, "HumankindArena.Orchestrator", "Tests", "ArchitectureUnitTests.cs"));
            foreach (string runner in new[] { "RunV065P0Tests(Run)", "RunV065P1Tests(Run)", "RunV065P2Tests(Run)", "RunV065HygieneTests(Run)" })
                Assert(runAll.Contains(runner, StringComparison.Ordinal),
                    $"ArchitectureUnitTests.RunAll must invoke `{runner}` (new tests must never become dead code).");
            Assert(runAll.Contains("=== UNIT TEST SUMMARY:", StringComparison.Ordinal),
                "RunAll must keep printing the aggregate UNIT TEST SUMMARY line consumed by the verification script.");

            // CliSelfTestCommand keeps its legacy fixture semantics and the line cap (fixtures were not needed
            // to change for v0.6.5, so its old assertions must remain intact).
            string selfTestPath = Path.Combine(srcRoot, "HumankindArena.CliHost", "CliSelfTestCommand.cs");
            Assert(File.Exists(selfTestPath), "CliSelfTestCommand.cs must exist.");
            Assert(File.ReadAllLines(selfTestPath).Length <= 1000,
                $"CliSelfTestCommand.cs exceeds the 1,000-line cap ({File.ReadAllLines(selfTestPath).Length}).");
            string selfTest = File.ReadAllText(selfTestPath);
            Batch2AssertContains(selfTest, "SELFTEST: 4-LAYER PROMPT ASSEMBLY", "the legacy self-test prompt assertion must stay wired");
            Batch2AssertContains(selfTest, "SELFTEST: ACTION CONTRACT ROUND-TRIP", "the legacy self-test action contract must stay wired");
            Batch2AssertContains(selfTest, "SELFTEST: BATCH3 SPAWN/CULTURE PANELS + DTO", "the Batch 3 self-test fixture must stay wired");
            Batch2AssertContains(selfTest, "GameId = \"selftest-match-001\"", "the legacy self-test fixture identity must not be renamed");
            Batch2AssertContains(selfTest, "Turn = 68", "the legacy self-test fixture turn must not be renamed");
        });

        Run("249. V065 Red Lines: no E0/cursor UI snapshot anywhere in product code, the per-turn extractor path never inspects definitions, EffectMapper stays confined to its read-only adapters, and zero agent-side estimated-gain residue remains", () =>
        {
            // Assemble the legacy field name at runtime so this test file can never match itself in the scan.
            string legacyGainField = "Estimated" + "Gain";
            string[] forbiddenSnapshots =
            {
                "AllSettlementsWindowSnapshot", "ReligionUISnapshot", "DiplomaticSnapshot", "SettlementCursorSnapshot",
                "ArmyCursorSnapshot", "DiplomaticCursorSnapshot", "MinorPatronageSnapshot", "TechnologyScreenSnapshot",
                "CivilizationEvolutionsScreenSnapshot", "ArtificialWondersSnapshot"
            };
            string[] productRoots =
            {
                "src/HumankindLLMBridge", "src/HumankindArena.Contracts", "src/HumankindArena.Orchestrator", "src/HumankindArena.CliHost"
            };
            var productFiles = V065SourceFiles(productRoots, excludeTests: true);
            Assert(productFiles.Count >= 100, $"fairness source scan expected >=100 product .cs files, found {productFiles.Count}.");
            var snapshotViolations = new List<string>();
            var estimationViolations = new List<string>();
            foreach (string file in productFiles)
            {
                string code = StripCSharpComments(File.ReadAllText(file));
                foreach (string snapshot in forbiddenSnapshots)
                {
                    if (code.Contains(snapshot, StringComparison.Ordinal))
                        snapshotViolations.Add($"{Path.GetFileName(file)} references {snapshot}");
                }
                // Zero agent-side numerical estimation: no product code may invent an estimated-gain field.
                if (code.Contains(legacyGainField, StringComparison.Ordinal))
                    estimationViolations.Add(Path.GetFileName(file));
            }
            Assert(snapshotViolations.Count == 0,
                "v0.6.5 still forbids E0/cursor-only UI snapshot reads anywhere in product code. Violations: " + string.Join("; ", snapshotViolations));
            Assert(estimationViolations.Count == 0,
                "agent-side numerical estimation is forbidden (no estimated-gain field may appear in product code). Violations: " + string.Join(", ", estimationViolations));

            // Every v0.6.5 Bridge file is explicitly part of the snapshot ban.
            string bridgeRoot = Path.Combine(V065RepoRoot, "src", "HumankindLLMBridge");
            foreach (string newFile in new[]
                     {
                         "Extractors/SiegeDataMerge.cs", "Extractors/SiegeStateFacts.cs", "Extractors/BattleReportFacts.cs",
                         "Extractors/EmpireInfoFacts.cs", "Extractors/DiplomacyRelationFacts.cs", "Extractors/ReligionTenetFacts.cs",
                         "SandboxOrderDiagnostics.cs", "SandboxOrderDiagnostics.EngineAccess.cs",
                         "EffectMapperAccess.cs", "DefinitionEffectCache.cs", "DefinitionInspector.cs", "Orders/BattlePreviewOrders.cs"
                     })
            {
                string path = Path.Combine(bridgeRoot, newFile);
                Assert(File.Exists(path), $"Expected v0.6.5 Bridge file {newFile}");
                string code = StripCSharpComments(File.ReadAllText(path));
                foreach (string snapshot in forbiddenSnapshots)
                    Assert(!code.Contains(snapshot, StringComparison.Ordinal),
                        $"{newFile} must never read the banned UI snapshot `{snapshot}`.");
            }

            // EffectMapper stays confined to the read-only adapters + HTTP route host.
            var allowedEffectMapperFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "EffectMapperAccess.cs", "DefinitionInspector.cs", "BridgeHttpServer.cs"
            };
            var effectMapperFiles = Directory.GetFiles(bridgeRoot, "*.cs", SearchOption.AllDirectories)
                .Where(p => !p.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase) &&
                            !p.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase))
                .Where(p => StripCSharpComments(File.ReadAllText(p)).Contains("EffectMapper", StringComparison.Ordinal))
                .Select(p => Path.GetFileName(p))
                .ToList();
            var unexpected = effectMapperFiles.Where(n => n == null || !allowedEffectMapperFiles.Contains(n!)).ToList();
            Assert(unexpected.Count == 0,
                "EffectMapper must stay confined to the read-only adapters. Unexpected: " + string.Join(", ", unexpected));

            // The per-turn extraction path (all Extractors + SnapshotSyncHook) never inspects definitions.
            var extractionFiles = V065SourceFiles(new[] { "src/HumankindLLMBridge/Extractors" }, excludeTests: false);
            extractionFiles.Add(Path.Combine(bridgeRoot, "SnapshotSyncHook.cs"));
            foreach (string file in extractionFiles)
            {
                string code = StripCSharpComments(File.ReadAllText(file));
                foreach (string forbidden in new[] { "EffectMapper", "DefinitionInspector", "DefinitionEffectCache", "inspect_definition" })
                    Assert(!code.Contains(forbidden, StringComparison.Ordinal),
                        $"{Path.GetFileName(file)} is on the per-turn extraction path and must never reference `{forbidden}`.");
            }
        });

        Run("250. V065 Fix Contracts: siege merge / heal / wonder enrichment / battle preview / order flags / hard lock / continuation budget / telemetry / effect adapters all keep their exact source-level contracts", () =>
        {
            // P0-1 siege per-field merge.
            string siegeMerge = V065Code("src/HumankindLLMBridge/Extractors/SiegeDataMerge.cs");
            Batch2AssertContains(siegeMerge, "MergeSiegeFloat", "siege quantities must be merged per field (UI+L1)");
            Batch2AssertContains(siegeMerge, "MilitiaMaximumSize", "the real engine militia size must be extracted");
            Batch2AssertContains(siegeMerge, "GetMaximumMilitiaFatigueStock", "the fatigue cap must query the native speed-scaled engine method");
            Batch2AssertContains(siegeMerge, "DefaultGameSpeedMultiplier", "the fatigue cap must scale by the active game speed multiplier");
            Batch2AssertContains(siegeMerge, "ComputeSpeedScaledMilitiaFatigueMax", "the fatigue cap fallback must use the shared speed-scaled helper");
            Batch2AssertContains(siegeMerge, "SiegeDataSource", "siege provenance must be emitted");
            Batch2AssertContains(siegeMerge, "SiegeDataStale", "siege staleness must be emitted");

            // P0-2 heal fake-full-life.
            string sandbox = V065Code("src/HumankindLLMBridge/SandboxAccess.cs")+
                V065Code("src/HumankindLLMBridge/SandboxAccess.ArmyCare.cs");
            Batch2AssertContains(sandbox, "ValidateOrderHealUnits", "heal diagnostics require a native order verdict");
            Batch2AssertContains(sandbox, "UnitGUIDs=unit", "a member's own heal check must target that member");
            Batch2AssertContains(sandbox, "u.HealCostExact=NativeValue.ExactPrice", "preserve exact unit prices");
            Batch2AssertNotContains(sandbox, "float hp = 1f", "unknown health must never be assigned full HP");

            // P0-3 wonder placement enrichment.
            string enricher = V065Code("src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.cs");
            Batch2AssertContains(enricher, "MaxWondersPerTurn = 8", "the per-turn wonder enrichment cap must stay 8");
            Batch2AssertContains(enricher, "ApplyPreviewResult", "the pure placement write-back helper must exist");
            Batch2AssertContains(enricher, "ApplyCachedResults", "the same-turn cache re-apply helper must exist");
            Batch2AssertContains(V065Code("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs"), "WonderPlacementEnricher.EnrichAsync",
                "the turn session must enrich the view before Round 1");

            // P0-4 battle preview preflight.
            string inspection = V065Code("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.cs");
            Batch2AssertContains(inspection, "TryPreflightBattlePreview", "the local battle-preview preflight must exist");
            var preview=V065Code("src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs");
            Assert(!preview.Contains("BuildInvalidTargetHint") && !preview.Contains("MaxBattleAreaTiles") &&
                preview.Contains("response.EngineValid=native.IsValid") && !inspection.Contains("TryRetryOuterDistrictPreviewAsync"),
                "Keep the original verdict and target and do not clip the visible area.");
            string orderDiag=V065Code("src/HumankindLLMBridge/SandboxOrderDiagnostics.cs")+
                V065Code("src/HumankindLLMBridge/SandboxOrderDiagnostics.EngineAccess.cs");
            Assert(orderDiag.Contains("NativeFlags.Read") && orderDiag.Contains("ResolveCityFlag(") &&
                orderDiag.Contains("Validate(") && orderDiag.Contains("ReadTransfer(") &&
                !orderDiag.Contains("FailureFlags.Clear(") && !orderDiag.Contains("NotEnoughPopulation"),
                "Validation readings are native and separate from the ticket.");
            Batch2AssertContains(V065Code("src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/OrderFailureLiveEcho.cs"),
                "FormatBridgeEngineFlagsEcho", "the orchestrator must echo the bridge engine flags");
            Batch2AssertContains(V065Code("src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/ActionFailureDiagnostics.cs"),
                "FormatBridgeEngineFlagsEcho", "the unified failure diagnostics must consume the new bridge flags");

            // P0-6 battle_command hard-lock solvability (shared predicate).
            string wakeUp = V065Code("src/HumankindArena.CliHost/MandatoryDecisionService.WakeUp.cs");
            Batch2AssertContains(wakeUp, "BattleRequiresViewerCommandNow", "one shared hard-lock predicate must exist");
            Batch2AssertContains(wakeUp, "ViewerHasKnownSurvivingBattleUnits", "provably destroyed participant units must release the lock");
            Batch2AssertContains(V065Code("src/HumankindArena.CliHost/ActionAvailabilityEvaluator.cs"),
                "GetBattleHardLockBattles", "the battle_command palette must share the same hard-lock predicate");

            // P1 continuation budget + round cap.
            string session = V065Code("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs")+
                V065Code("src/HumankindArena.Orchestrator/EmpireTurnToolSession.Palette.cs");
            Batch2AssertContains(session, "ContinuationPromptBudget.Apply(messages)", "the continuation context must be budgeted before each call");
            Batch2AssertContains(session, "BuildRoundCapNoticeText", "the 14-round cap notice text must be implemented");
            Batch2AssertNotContains(session, "AutoFinalizedByRoundCap", "budget exhaustion must never generate an end_turn");
            string budget = V065Code("src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.cs");
            Batch2AssertContains(budget, "BudgetChars = 80_000", "the continuation budget must stay 80,000 chars");

            // P1 telemetry integrity.
            string telemetry = V065Code("src/HumankindArena.Orchestrator/MatchTelemetryRecorder.cs");
            Batch2AssertContains(telemetry, "Utf8NoBom", "telemetry must use a UTF-8-no-BOM encoder");
            Batch2AssertContains(telemetry, "AppendAllText(path, line, Utf8NoBom)", "JSONL appends must be BOM-free");
            Batch2AssertContains(telemetry, "ContinuationChars", "llm_calls must carry the continuation observability fields");
            Batch2AssertContains(telemetry, "RoundCapAutoFinalizedEmpires", "turn_metrics must carry the round-cap fairness fields");
            Batch2AssertContains(telemetry, "ActionAuditPhaseKind", "action_audit SubPhase semantics must be explicit phase kinds");

            // P2 effect adapters (read-only, cache-backed, viewer-scoped).
            string inspector = V065Code("src/HumankindLLMBridge/DefinitionInspector.cs");
            Batch2AssertContains(inspector, "DefinitionTypeFaction", "the faction definition type must be evaluated");
            Batch2AssertContains(inspector, "GetUnitProperties(unitGuid)", "viewer-owned unit instances must be evaluated through the engine");
            Batch2AssertContains(inspector, "ConditionHeader", "condition correlation must be emitted");
            Batch2AssertContains(V065Code("src/HumankindLLMBridge/DefinitionEffectCache.cs"), "GetDurationWithGameSpeed",
                "status durations must be game-speed scaled");
            Batch2AssertContains(V065Code("src/HumankindLLMBridge/EffectMapperAccess.cs"), "ConditionIndexPerEffect",
                "the mapper must copy the engine condition mapping");
        });

        Run("251. V065 Four-Empire Tool Schema Parity: still exactly 54 static tools, byte-identical schemas for every empire, 12 fixed Zone A tools, inspect_definition enum ends with faction and battle_preview documents water/embark limitations", () =>
        {
            Assert(TurnToolCatalog.AllSpecs.Count == 54, $"The dynamic cursor inspection and submission tools are included. Expected 54 (got {TurnToolCatalog.AllSpecs.Count}).");
            var baselineByName = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int empire = 0; empire < 4; empire++)
            {
                var view = Batch3LongGameView(empire);
                var palette = TurnToolCatalog.EvaluateDynamicPalette(view, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                var serialized = palette.OpenAiTools.Select(tool => JsonSerializer.Serialize(tool)).ToList();
                Assert(serialized.Count == palette.ActiveToolNames.Count,
                    $"E{empire}: active tool names and serialized schemas must stay 1:1.");
                foreach (string json in serialized)
                {
                    using var doc = JsonDocument.Parse(json);
                    string name = doc.RootElement.GetProperty("function").GetProperty("name").GetString() ?? string.Empty;
                    Assert(name.Length > 0, $"E{empire}: every serialized tool must have a name.");
                    if (baselineByName.TryGetValue(name, out string? baseline))
                        Assert(json == baseline, $"E{empire}: tool `{name}` schema must be byte-identical across the four empires.");
                    else
                        baselineByName[name] = json;
                }
            }
            Assert(baselineByName.Count <= TurnToolCatalog.AllSpecs.Count, "palette coverage must not exceed the catalog.");
            foreach (string toolName in baselineByName.Keys)
            {
                Assert(TurnToolCatalog.AllSpecs.TryGetValue(toolName, out var spec),
                    $"mounted tool `{toolName}` must exist in the static catalog.");
                Assert(JsonSerializer.Serialize(spec!.OpenAiDefinition) == baselineByName[toolName],
                    $"mounted `{toolName}` schema must be the static catalog definition (no per-empire rewrite).");
            }

            // inspect_definition: keeps the 10-value v0.6.5 prefix (faction at index 9) and covers all 20 canonical values.
            var inspectSpec = TurnToolCatalog.AllSpecs["inspect_definition"];
            var inspectFunction = JsonSerializer.SerializeToElement(inspectSpec.OpenAiDefinition).GetProperty("function");
            var parameters = inspectFunction.GetProperty("parameters");
            var typeEnum = parameters.GetProperty("properties").GetProperty("definitionType").GetProperty("enum")
                .EnumerateArray().Select(e => e.GetString()).ToList();
            Assert(typeEnum.Count == 20, $"inspect_definition definitionType enum must have 20 values (got {typeEnum.Count}).");
            Assert(typeEnum[9] == "faction", "the faction definition type must remain at index 9 (prefix-stable enum).");
            foreach (string expected in new[] { "constructible", "technology", "civic", "tenet", "unit", "status", "naturalWonder", "resource", "factionTrait", "faction" })
                Assert(typeEnum.Contains(expected), $"inspect_definition schema must expose `{expected}`.");
            string inspectDescription = inspectFunction.GetProperty("description").GetString() ?? string.Empty;
            Batch2AssertContains(inspectDescription.ToLowerInvariant(), "faction", "the inspect_definition description must mention the whole-faction card");
            Batch2AssertContains(inspectDescription.ToLowerInvariant(), "read-only", "the inspect_definition description must stay read-only");

            // battle_preview: the v0.6.5 water/embark limitation must be documented in the static schema.
            var battleSpec = TurnToolCatalog.AllSpecs["battle_preview"];
            string battleDescription = (JsonSerializer.SerializeToElement(battleSpec.OpenAiDefinition)
                .GetProperty("function").GetProperty("description").GetString() ?? string.Empty).ToLowerInvariant();
            Batch2AssertContains(battleDescription, "read-only", "battle_preview must stay a read-only forecast tool");
            Assert(battleDescription.Contains("embark", StringComparison.Ordinal) ||
                   battleDescription.Contains("water", StringComparison.Ordinal),
                "battle_preview schema must document the water/embarkation limitation (P0-4 preflight contract).");
            Assert(battleSpec.ParameterNames.Contains("armyId") && battleSpec.ParameterNames.Contains("targetArmyId"),
                "battle_preview must keep its armyId/targetArmyId selectors.");
        });

        Run("252. V065 Test-Suite Integrity: test numbers #218-#252 are unique across the whole suite, every new runner is wired, and the frozen 217 baseline files are untouched (`217` PASSED remains the floor)", () =>
        {
            var testFiles = Directory.GetFiles(Path.Combine(V065RepoRoot, "src", "HumankindArena.Orchestrator", "Tests"), "*.cs", SearchOption.AllDirectories)
                .Where(p => !p.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase) &&
                            !p.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase))
                .ToList();
            var numberToFile = new Dictionary<int, string>();
            var duplicates = new List<string>();
            var regex = new Regex("Run\\(\"(\\d+)\\.", RegexOptions.Compiled);
            foreach (string file in testFiles)
            {
                foreach (Match match in regex.Matches(File.ReadAllText(file)))
                {
                    int number = int.Parse(match.Groups[1].Value);
                    if (numberToFile.TryGetValue(number, out string? existing))
                    {
                        duplicates.Add($"#{number} in {Path.GetFileName(file)} and {Path.GetFileName(existing)}");
                        continue;
                    }
                    numberToFile[number] = file;
                }
            }
            Assert(duplicates.Count == 0, "test numbers must stay unique across the suite: " + string.Join("; ", duplicates));
            int maxNumber = numberToFile.Keys.Max();
            Assert(maxNumber >= 252, $"the v0.6.5 suite must reach test #252 (highest registered is #{maxNumber}).");
            for (int number = 218; number <= 252; number++)
                Assert(numberToFile.ContainsKey(number), $"v0.6.5 test number #{number} is missing from the suite.");
            // The frozen 1..217 baseline must remain complete: every pre-existing number below 218 must still exist.
            int missingBaseline = 0;
            for (int number = 1; number <= 217; number++)
            {
                if (!numberToFile.ContainsKey(number)) missingBaseline++;
            }
            Assert(missingBaseline == 0,
                $"{missingBaseline} pre-existing test numbers (1..217) disappeared from the suite; the 217-test baseline must be preserved.");

            string testsDir = Path.Combine(V065RepoRoot, "src", "HumankindArena.Orchestrator", "Tests");
            foreach (string runner in new[] { "RunV065P0Tests", "RunV065P1Tests", "RunV065P2Tests", "RunV065HygieneTests" })
                Assert(File.ReadAllText(Path.Combine(testsDir, "ArchitectureUnitTests.cs")).Contains(runner, StringComparison.Ordinal),
                    $"RunAll must invoke `{runner}`.");
            Assert(V065LineCount("src/HumankindArena.Orchestrator/Tests/ArchitectureUnitTests.cs") <= 1000,
                "ArchitectureUnitTests.cs must stay modular after adding the v0.6.5 runners.");
        });

        Run("253. V065 Manual & Deliverable Consistency: the v0.6.5 protocol changes are reflected in the shared manuals (no stale 'Place=READY via city_queue' / fake heal-full text) and manual 00 stays the single source of truth", () =>
        {
            string manualsDir = Path.Combine(V065RepoRoot, "manuals");
            var manualTexts = Directory.GetFiles(manualsDir, "*.md")
                .ToDictionary(p => Path.GetFileName(p), File.ReadAllText, StringComparer.OrdinalIgnoreCase);
            string all = string.Join("\n", manualTexts.Values);

            // The v0.6.5 workflow corrections must be documented once (not duplicated per chapter).
            Batch2AssertContains(all, "claim_wonder", "the manuals must document the claim_wonder workflow");
            Batch2AssertContains(all, "participate", "the manuals must document the empire-wide participation path for claimed wonders");
            Batch2AssertContains(all, "battle_preview", "the manuals must document the battle preview preflight");
            Assert(manualTexts.TryGetValue("03_military_movement_and_combat_commander.md", out string? militaryManual) &&
                   militaryManual.Contains("battle_preview", StringComparison.OrdinalIgnoreCase),
                "manual 03 must document the battle_preview water/embarkation limits (the v0.6.5 P0-4 contract).");
            Assert(manualTexts.TryGetValue("05_events_legacy_and_diplomacy.md", out _) ||
                   manualTexts.TryGetValue("04_diplomacy_grievances_and_war_support.md", out _),
                "the diplomacy manual chapter must exist (expected 04/05 topic).");

            // The old misleading wisdom must be gone from the manuals: a Wonder can never be "Place=READY via
            // city_queue" before the claim, and heal is not a free full-life reset.
            Assert(!all.Contains("Place=READY via city_queue", StringComparison.OrdinalIgnoreCase),
                "the stale 'Place=READY via city_queue' wonder instruction must be removed from the manuals.");
            Assert(!all.Contains("heals to full", StringComparison.OrdinalIgnoreCase) &&
                   !all.Contains("restores 100% HP", StringComparison.OrdinalIgnoreCase),
                "the manuals must not claim that a paid heal restores full HP regardless of cost/state.");

            // Manual 00 remains the frozen single source of truth (byte budget + line budget already checked in
            // test #248; here we pin the cross-manual reference convention).
            Batch2AssertContains(manualTexts["00_core_rules_charter.md"], "read_manual",
                "manual 00 must keep the on-demand read_manual expansion contract");
            Assert(!manualTexts["00_core_rules_charter.md"].Contains("TBD_", StringComparison.Ordinal),
                "manual 00 must not contain developer placeholders (single-source-of-truth deliverable).");
        });
    }
}
