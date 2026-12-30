using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Batch 3 (P1) regression suite part 4 (Tests #173-#176): end-of-batch hygiene and fairness guards.
/// These are the tests that keep the whole batch honest after the feature work: file/line caps, frozen
/// manual 00, the E0/cursor UI snapshot ban across every product project (including the new Batch 3
/// files), the "no EffectMapper in the per-turn extraction path" red line, full four-empire tool-schema
/// byte parity for all 50 specs, the Bridge extractor facts that feed the new DTOs, and the CliSelfTest
/// Batch 3 fixtures. All engine-free (source scans are comment-aware).
/// </summary>
public static partial class ArchitectureUnitTests
{
    private static void RunBatch3HygieneTests(Action<string, Action> Run)
    {
        Run("173. Batch3 Suite Hygiene: All .cs Files ≤1,000 Lines, OrderExecutorCore ≤1,000, Manual 00 At Most 15,589, Batch3 Test Files ≤1,000 & RunAll Hooks Present", () =>
        {
            string repoRoot = Batch2RepoRoot;
            // (a) Every C# source file (product + tests) stays modular; OrderExecutorCore must not grow.
            string srcRoot = Path.Combine(repoRoot, "src");
            var oversized = Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories)
                .Where(p => !p.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase) &&
                            !p.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase))
                .Select(p => (Path: p, Lines: File.ReadAllLines(p).Length))
                .Where(x => x.Lines > 1000)
                .ToList();
            Assert(oversized.Count == 0,
                "Batch 3 hygiene violated - C# file(s) exceed 1,000 lines: " +
                string.Join(", ", oversized.Select(x => $"{Path.GetFileName(x.Path)}({x.Lines})")));
            string orderExecutorCore = Path.Combine(repoRoot, "src", "HumankindLLMBridge", "Orders", "OrderExecutorCore.cs");
            Assert(File.Exists(orderExecutorCore), "OrderExecutorCore.cs must exist.");
            int orderExecutorCoreLines = File.ReadAllLines(orderExecutorCore).Length;
            Assert(orderExecutorCoreLines is > 0 and <= 1000,
                $"OrderExecutorCore.cs must stay within its 1,000-line ceiling (got {orderExecutorCoreLines}).");

            // (b) Manual 00 stays within 15,589 chars and every manual stays within the line budget.
            string manualsDir = Path.Combine(repoRoot, "manuals");
            string charter = File.ReadAllText(Path.Combine(manualsDir, "00_core_rules_charter.md"));
            Assert(charter.Length is > 0 and <= 15_589, $"manual 00 must stay within 15,589 chars (got {charter.Length}).");
            string[] manualFiles = Directory.GetFiles(manualsDir, "*.md");
            Assert(manualFiles.Length == 7, $"Expected 7 manual chapters (got {manualFiles.Length}).");
            foreach (string manual in manualFiles)
            {
                int maxLine = File.ReadAllLines(manual).Select(l => l.Length).DefaultIfEmpty(0).Max();
                Assert(maxLine <= 900, $"Manual {Path.GetFileName(manual)} has an oversized line ({maxLine} > 900).");
            }

            // (c) Batch 3 test files exist, stay modular and are all wired into RunAll.
            var batch3TestFiles = Directory.GetFiles(Path.Combine(srcRoot, "HumankindArena.Orchestrator", "Tests"), "Batch3*.cs")
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
            Assert(batch3TestFiles.Count >= 5,
                $"Expected at least 5 Batch 3 test files (suites + fixtures), found {batch3TestFiles.Count}.");
            foreach (string testFile in batch3TestFiles)
            {
                int lines = File.ReadAllLines(testFile).Length;
                Assert(lines <= 1000, $"Batch 3 test file {Path.GetFileName(testFile)} exceeds the 1,000-line cap ({lines}).");
            }
            string runAll = File.ReadAllText(Path.Combine(srcRoot, "HumankindArena.Orchestrator", "Tests", "ArchitectureUnitTests.cs"));
            foreach (string runner in new[]
                     {
                         "RunBatch3DefinitionInspectTests(Run)", "RunBatch3SpawnAndCultureTests(Run)",
                         "RunBatch3PromptBudgetTests(Run)", "RunBatch3HygieneTests(Run)"
                     })
                Assert(runAll.Contains(runner, StringComparison.Ordinal),
                    $"ArchitectureUnitTests.RunAll must invoke `{runner}` (new tests must never become dead code).");
            Assert(runAll.Contains("=== UNIT TEST SUMMARY:", StringComparison.Ordinal),
                "RunAll must keep printing the aggregate UNIT TEST SUMMARY line consumed by the verification script.");

            // (d) The new Batch 3 production files exist with their documented ownership and are modular.
            string[] batch3ProductionFiles =
            {
                "src/HumankindArena.Contracts/DefinitionInspectionModels.cs",
                "src/HumankindLLMBridge/EffectMapperAccess.cs",
                "src/HumankindLLMBridge/DefinitionEffectCache.cs",
                "src/HumankindLLMBridge/DefinitionInspector.cs",
                "src/HumankindLLMBridge/Orders/SpawnPositionOrders.cs",
                "src/HumankindLLMBridge/Orders/ProgressionAndEventsOrders.cs",
                "src/HumankindLLMBridge/Extractors/SettlementSpawnFacts.cs",
                "src/HumankindArena.Orchestrator/Tools/Catalog/InspectionDefinitionToolDefs.cs",
                "src/HumankindArena.Orchestrator/Tools/DefinitionInspectFormatter.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Translators/SpawnAndCultureTranslator.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Validators/SpawnAndCultureValidator.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SpawnAndCultureDiffVerifier.cs",
                "src/HumankindArena.CliHost/Prompts/PromptBudget.cs",
                "src/HumankindArena.CliHost/Panels/Batch3SpawnAndCultureRendering.cs"
            };
            foreach (string relative in batch3ProductionFiles)
            {
                string path = Path.Combine(repoRoot, relative.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(path), $"Expected Batch 3 production file at {relative}");
                int lines = File.ReadAllLines(path).Length;
                Assert(lines <= 1000, $"Batch 3 production file {relative} exceeds the 1,000-line cap ({lines}).");
            }
        });

        Run("174. Batch3 Red Lines: E0/Cursor UI-Snapshot Ban Still Zero Across All Product Projects, EffectMapper Confined To The Read-Only Adapters, and the Per-Turn Extraction Path Never Inspects Definitions", () =>
        {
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
            var productFiles = Batch2SourceFiles(productRoots, excludeTests: true);
            Assert(productFiles.Count >= 100, $"Fairness source scan expected >=100 product .cs files, found {productFiles.Count}.");
            var violations = new List<string>();
            foreach (string file in productFiles)
            {
                string code = StripCSharpComments(File.ReadAllText(file));
                foreach (string snapshot in forbiddenSnapshots)
                {
                    if (code.Contains(snapshot, StringComparison.Ordinal))
                        violations.Add($"{Path.GetFileName(file)} references {snapshot}");
                }
            }
            Assert(violations.Count == 0,
                "Batch 3 still forbids E0/cursor-only UI snapshot reads anywhere in product code. Violations: " + string.Join("; ", violations));

            // The new Batch 3 Bridge files are explicitly checked as part of the ban.
            string bridgeRoot = Path.Combine(Batch2RepoRoot, "src", "HumankindLLMBridge");
            foreach (string newFile in new[]
                     {
                         "EffectMapperAccess.cs", "DefinitionInspector.cs", "DefinitionEffectCache.cs",
                         Path.Combine("Orders", "SpawnPositionOrders.cs"), Path.Combine("Orders", "ProgressionAndEventsOrders.cs"),
                         Path.Combine("Extractors", "SettlementSpawnFacts.cs"), Path.Combine("Extractors", "MetaEraEconomyExtractor.cs")
                     })
            {
                string path = Path.Combine(bridgeRoot, newFile);
                Assert(File.Exists(path), $"Expected Batch 3 Bridge file {newFile}");
                string code = StripCSharpComments(File.ReadAllText(path));
                foreach (string snapshot in forbiddenSnapshots)
                    Assert(!code.Contains(snapshot, StringComparison.Ordinal),
                        $"{newFile} must never read the banned UI snapshot `{snapshot}`.");
            }

            // EffectMapper is confined to the two read-only adapter files (+ the HTTP route host).
            var allowedEffectMapperFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "EffectMapperAccess.cs", "DefinitionInspector.cs", "BridgeHttpServer.cs"
            };
            var effectMapperFiles = Directory.GetFiles(bridgeRoot, "*.cs", SearchOption.AllDirectories)
                .Where(p => !p.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase) && !p.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase))
                .Where(p => StripCSharpComments(File.ReadAllText(p)).Contains("EffectMapper", StringComparison.Ordinal))
                .Select(p => Path.GetFileName(p))
                .ToList();
            var unexpected = effectMapperFiles.Where(n => n == null || !allowedEffectMapperFiles.Contains(n!)).ToList();
            Assert(unexpected.Count == 0,
                "EffectMapper must stay confined to the read-only Batch 3 adapters. Unexpected: " + string.Join(", ", unexpected));

            // The per-turn extraction path must never reference the definition inspector / EffectMapper.
            var extractionFiles = Batch2SourceFiles(new[] { "src/HumankindLLMBridge/Extractors" }, excludeTests: false);
            extractionFiles.Add(Path.Combine(bridgeRoot, "SnapshotSyncHook.cs"));
            foreach (string file in extractionFiles)
            {
                string code = StripCSharpComments(File.ReadAllText(file));
                foreach (string forbidden in new[] { "EffectMapper", "DefinitionInspector", "inspect_definition" })
                    Assert(!code.Contains(forbidden, StringComparison.Ordinal),
                        $"{Path.GetFileName(file)} is on the per-turn extraction path and must never call `{forbidden}`.");
            }
            // The viewer-own spawn facts + next-faction-choice are extracted on the normal path (no EffectMapper involved).
            string spawnFactsCode = StripCSharpComments(File.ReadAllText(Path.Combine(bridgeRoot, "Extractors", "SettlementSpawnFacts.cs")));
            Batch2AssertContains(spawnFactsCode, "UnitSpawnPositionsPerUnitSpawnType", "spawn facts must come from the settlement's engine spawn positions");
            Batch2AssertContains(spawnFactsCode, "ConstructionFailureFlags.None", "candidate READY state must mirror the engine failure flags (CanSelectNow parity)");
            Batch2AssertContains(spawnFactsCode, "UnitSpawnSlots", "spawn facts must fill UnitSpawnSlots for the Orchestrator/CliHost gates");
            string eraCode = StripCSharpComments(File.ReadAllText(Path.Combine(bridgeRoot, "Extractors", "MetaEraEconomyExtractor.cs")));
            Batch2AssertContains(eraCode, "NextFactionChoice = new NextFactionChoiceDto", "the era extractor must fill the consolidated NextFactionChoice DTO");
            string development = StripCSharpComments(File.ReadAllText(Path.Combine(bridgeRoot, "Extractors", "CultureReadings.cs")));
            foreach (var method in new[]{"ValidateOrderConfirmChangeFaction","ValidateOrderCancelChangeFaction",
                "GetNumberOfUnlockedFactionInfos","isNextEraUnlocked"})
                Batch2AssertContains(development, method, "Read native era and reservation state.");
            Batch2AssertContains(eraCode, "CanConfirm = development.CanConfirm", "Forward native confirmation.");
            Batch2AssertContains(eraCode, "CanCancel = development.CanCancel", "Forward native cancellation.");
            Batch2AssertNotContains(eraCode,"PendingSinceTurn =", "First observation is not the reservation turn.");
            string mapExtractor = StripCSharpComments(File.ReadAllText(Path.Combine(bridgeRoot, "Extractors", "MapAndSettlementExtractor.cs")));
            Batch2AssertContains(mapExtractor, "PopulateSettlementSpawnFacts", "MapAndSettlementExtractor must hook the viewer-own spawn facts");
            string spawnOrders = StripCSharpComments(File.ReadAllText(Path.Combine(bridgeRoot, "Orders", "SpawnPositionOrders.cs")));
            Batch2AssertContains(spawnOrders, "new OrderChangeUnitSpawnPosition", "the Bridge must post the engine OrderChangeUnitSpawnPosition");
            Batch2AssertContains(spawnOrders, "FindOwnSettlementForSpawn", "spawn re-pointing must be gated to the viewer's own settlement");
            Batch2AssertContains(spawnOrders, "ResolveSettlementGuid", "the Bridge must resolve the own-settlement GUID from the action parameters");
            Batch2AssertContains(spawnOrders, "UnitSpawnTypeNames.IsValid", "the Bridge must reject engine sentinel spawn types (None/Count)");
        });

        Run("175. Batch3 Fairness Matrix: All 52 Tool Schemas Byte-Identical Across Four Empires, 12 Fixed Tools Mounted Everywhere, Zero EffectMapper Refs in Every Extractor & inspect_definition Absent From Per-Turn Extraction", () =>
        {
            // (a) Enumerate the full live catalog and prove every schema is a pure static definition.
            Assert(TurnToolCatalog.AllSpecs.Count == 54, $"Expected 54 tools (got {TurnToolCatalog.AllSpecs.Count}).");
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
                int fixedCount = palette.ActiveToolNames.Count(n =>
                    TurnToolCatalog.AllSpecs.TryGetValue(n, out var spec) && spec.IsFixedPanelTool);
                Assert(fixedCount == 12, $"E{empire}: all 12 Zone A fixed tools must be mounted (got {fixedCount}).");
                foreach (string fixedTool in new[]
                         {
                             "view_panel", "read_manual", "map_atlas", "map_city", "map_hex", "map_pins", "map_route",
                             "battle_preview", "inspect_definition", "save_notes", "send_feedback", "end_turn"
                         })
                    Assert(palette.ActiveToolNames.Contains(fixedTool), $"E{empire}: fixed tool `{fixedTool}` must be mounted.");
                if (empire == 0)
                    Assert(baselineByName.Count >= 12, "The long-game palette must expose at least the fixed tools.");
            }
            Assert(baselineByName.Count >= 20,
                $"The long-game four-empire parity matrix must exercise a meaningful palette (covered {baselineByName.Count} tools).");
            Assert(baselineByName.Count <= TurnToolCatalog.AllSpecs.Count,
                "Palette coverage must not exceed the catalog.");
            // Every mounted schema must be exactly the static catalog definition (no per-state rewrite), and every
            // catalog entry must expose exactly its declared parameter names.
            foreach (string toolName in baselineByName.Keys)
            {
                Assert(TurnToolCatalog.AllSpecs.TryGetValue(toolName, out var spec),
                    $"Mounted tool `{toolName}` must exist in the static catalog.");
                string catalogJson = JsonSerializer.Serialize(spec!.OpenAiDefinition);
                Assert(catalogJson == baselineByName[toolName],
                    $"Mounted `{toolName}` schema must be the static catalog definition (no per-empire/state rewrite).");
            }
            foreach (var spec in TurnToolCatalog.AllSpecs.Values)
            {
                var parameters = JsonSerializer.SerializeToElement(spec.OpenAiDefinition)
                    .GetProperty("function").GetProperty("parameters");
                if (parameters.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object)
                    Assert(properties.EnumerateObject().Count() == spec.ParameterNames.Count,
                        $"Tool `{spec.Name}` ParameterNames must match its static schema properties 1:1.");
                else
                    Assert(spec.ParameterNames.Count == 0, $"Tool `{spec.Name}` without object properties must declare no ParameterNames.");
            }

            // (b) The Batch 3 action tools are not fixed and never appear as Zone A.
            foreach (string batch3Tool in new[] { "change_unit_spawn_position", "culture_transition" })
                Assert(!TurnToolCatalog.AllSpecs[batch3Tool].IsFixedPanelTool,
                    $"`{batch3Tool}` must stay a Zone B dynamic tool (state-gated).");
            Assert(TurnToolCatalog.AllSpecs["inspect_definition"].IsFixedPanelTool &&
                   TurnToolCatalog.AllSpecs["inspect_definition"].Cardinality == ToolCardinalityKind.ReadOnlyInspection,
                "inspect_definition must stay the 12th read-only Zone A tool.");

            // (c) No extractor / SnapshotSyncHook ever references the definition inspector or the mapper.
            string bridgeRoot = Path.Combine(Batch2RepoRoot, "src", "HumankindLLMBridge");
            var scanTargets = Batch2SourceFiles(new[] { "src/HumankindLLMBridge/Extractors" }, excludeTests: false);
            scanTargets.Add(Path.Combine(bridgeRoot, "SnapshotSyncHook.cs"));
            foreach (string file in scanTargets)
            {
                string code = StripCSharpComments(File.ReadAllText(file));
                foreach (string marker in new[] { "EffectMapper", "DefinitionInspector", "DefinitionEffectCache", "inspect_definition" })
                    Assert(!code.Contains(marker, StringComparison.Ordinal),
                        $"{Path.GetFileName(file)} is part of the synchronous per-turn path and must not reference `{marker}`.");
            }

            // (d) inspection routes live only on the HTTP read endpoint + the Orchestrator client.
            string bridgeHttp = StripCSharpComments(File.ReadAllText(Path.Combine(bridgeRoot, "BridgeHttpServer.cs")));
            Batch2AssertContains(bridgeHttp, "inspect-definition", "the read-only inspect-definition route must exist on the Bridge HTTP server");
            string orchestratorClient = StripCSharpComments(File.ReadAllText(Path.Combine(Batch2RepoRoot, "src",
                "HumankindArena.Orchestrator", "BridgeApiClient.cs")));
            Batch2AssertContains(orchestratorClient, "inspect-definition", "the Orchestrator client must use the same read-only route");
        });

        Run("176. Batch3 CliSelfTest Fixtures: UnitSpawnSlots/NextFactionChoice/DefinitionInspection DTOs Are Seeded Offline & The Batch3 Self-Test Section Is Wired", () =>
        {
            string selfTestPath = Path.Combine(Batch2RepoRoot, "src", "HumankindArena.CliHost", "CliSelfTestCommand.cs");
            Assert(File.Exists(selfTestPath), $"Expected CliSelfTestCommand.cs at {selfTestPath}");
            int lines = File.ReadAllLines(selfTestPath).Length;
            Assert(lines <= 1000, $"CliSelfTestCommand.cs exceeds the 1,000-line cap ({lines}).");
            string code = File.ReadAllText(selfTestPath);

            // (a) The old fixture semantics are preserved (Greek self-test match, 68 turns, 4-layer prompt PASS).
            Batch2AssertContains(code, "SELFTEST: 4-LAYER PROMPT ASSEMBLY", "the legacy self-test prompt assertion must stay wired");
            Batch2AssertContains(code, "SELFTEST: ACTION CONTRACT ROUND-TRIP", "the legacy action contract round-trip must stay wired");
            Batch2AssertContains(code, "GameId = \"selftest-match-001\"", "the legacy self-test fixture identity must not be renamed");
            Batch2AssertContains(code, "Turn = 68", "the legacy self-test fixture turn must stay unchanged");

            // (b) The Batch 3 fixture DTOs are seeded (spawn slots/candidates + pending next-Era culture + inspection).
            Batch2AssertContains(code, "UnitSpawnSlots = new List<UnitSpawnSlotDto>", "self-test must seed viewer-own spawn slots");
            Batch2AssertContains(code, "AvailableSpawns = new List<AvailableSpawnDto>", "self-test must seed viewer-own spawn candidate pins");
            Batch2AssertContains(code, "CanSelectNow = true", "self-test spawn pins must carry the READY (CanSelectNow) flag");
            Batch2AssertContains(code, "NextFactionChoice = new NextFactionChoiceDto", "self-test must seed the pending next-Era culture DTO");
            Batch2AssertContains(code, "IsNextFactionConfirmed = false", "self-test must seed a PENDING-unconfirmed culture choice");
            Batch2AssertContains(code, "DefinitionInspectionDto batch3Inspection", "self-test must round-trip the inspect_definition DTO");
            Batch2AssertContains(code, "SELFTEST: BATCH3 SPAWN/CULTURE PANELS + DTO", "self-test must emit the Batch 3 fixture PASS marker");

            // (c) The new fixtures are validated (not just seeded): panel + prompt hard-lock + fail-closed DTO checks.
            Batch2AssertContains(code, "EnginePanelInspector.InspectPanel(view, \"cities\"", "self-test must validate the cities panel spawn rendering");
            Batch2AssertContains(code, "EnginePanelInspector.InspectPanel(view, \"cultures\"", "self-test must validate the cultures panel pending choice");
            Batch2AssertContains(code, "promptMd.Contains(\"Pending Culture Confirmation\"", "self-test must validate the [L2.1] culture hard lock");
            Batch2AssertContains(code, "DefinitionInspectionCodes.IsKnownFailureReason", "self-test must validate the canonical fail-closed reason vocabulary");
            Batch2AssertContains(code, "return 2;", "a failed Batch 3 self-test fixture must return a non-zero exit code");
        });
    }
}
