using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Batch 3 (P12) regression suite part 3 (Tests #166-#172): the ≤80,000-char long-game prompt budget,
/// per-section compaction caps, determinism / four-empire symmetry, [L4] storage preservation,
/// information traceability (manual / panel / map / notes / definition inspector), the guard + hard
/// ceiling fallback, and the preview-prompt acceptance surface. All tests are engine-free; a throw-away
/// temp run directory is used only where stored-notebook behavior must be proven (and cleaned up).
/// </summary>
public static partial class ArchitectureUnitTests
{
    private static void RunBatch3PromptBudgetTests(Action<string, Action> Run)
    {
        RunPreviousChronicle277Tests(Run);
        Run("166. Batch3 Prompt Budget Hard Line: Worst-Case Long Game (5 Cities/25-Row Queues/40 Pins/25 Chronicle/War+Siege/Batch2 Rows) Assembles ≤80,000 Chars With L1/L2.4/L4 Section Caps", () =>
        {
            var view = Batch3LongGameView();
            string? runDir = null;
            try
            {
                runDir = Batch3CreateLongGameRunDirectory(view);
                var (prompt, breakdown, report) = TurnPromptAssembler.AssembleWithReport(
                    view, Batch2Manuals(), previousTurnRejections: new List<string> { "city_queue: item not available", "attack: no visible target" },
                    runDirectory: runDir, matchMaxTurns: 600,
                    endGameConditions: "TurnLimit=600",
                    excludedTools: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["claim_wonder"] = "NoClaimableWonderNow",
                        ["city_admin"] = "NoCityAdminActionAvailable",
                        ["develop_deposit"] = "NoDevelopableDepositDiagnostics",
                        ["diplomacy"] = "NoMetMajorEmpires",
                        ["grievance"] = "NoMetMajorEmpires",
                        ["trade_buy"] = "NoBuyableForeignResources",
                        ["minor_action"] = "NoKnownMinorFactions",
                        ["spread_religion"] = "NoAvailableUnclaimedTenets"
                    });

                // (a) Hard acceptance line: the recon worst-case user prompt must fit the 80K budget.
                Assert(prompt.Length == report.TotalChars,
                    "PromptSectionReport.TotalChars must equal the rendered prompt length.");
                Assert(report.TotalChars <= PromptBudget.TargetUserPromptChars,
                    $"The worst-case long-game user prompt must stay <= {PromptBudget.TargetUserPromptChars:N0} chars " +
                    $"(got {report.TotalChars:N0}; guard level {report.GuardLevel}).");
                Assert(report.WithinTarget && report.TotalEstimatedTokens > 0 && breakdown.TotalChars == report.TotalChars,
                    "WithinTarget/EstimatedTokens/Breakdown must be consistent with the measured prompt.");
                Assert(report.TotalChars > 20_000,
                    $"The synthetic worst-case fixture must actually be large (got only {report.TotalChars:N0} chars - the test would be vacuous).");

                // (b) Per-section compaction caps (recon P1/P2/P4 hard lines).
                int l1Chars = report.GetSectionChars("L1");
                int l24Chars = report.GetSectionChars("L2.4");
                int l4Chars = report.GetSectionChars("L4");
                Assert(l1Chars > 15_000,
                    $"[L1] must carry the FULL charter identically for every empire (got {l1Chars} chars).");
                Batch2AssertContains(prompt, "HUMANKIND Deterministic Mechanics Reference",
                    "the full [L1] charter must be present in every empire's prompt (four-empire fairness contract)");
                Assert(l24Chars <= 26_900,
                    $"[L2.4] must stay <= 26,900 chars after P2 compaction (got {l24Chars}).");
                Assert(l4Chars <= PromptBudget.MaxL4TotalChars + 200,
                    $"[L4] must stay near the {PromptBudget.MaxL4TotalChars} char cap (got {l4Chars}).");
                Assert(report.GetSectionChars("L2") > 10_000 && report.GetSectionChars("L2.3") > 0 &&
                       report.GetSectionChars("L2.6") > 0 && report.GetSectionChars("L2.9") > 0,
                    $"The long-game [L2] must still carry its economy/society/military layers (L2={report.GetSectionChars("L2")}).");

                // (c) The guard only reports demotions when it actually rebuilt at a higher verbosity.
                if (report.GuardLevel == 0)
                {
                    Assert(report.TotalChars <= PromptBudget.SoftBudgetChars && report.GuardDemotions.Count == 0,
                        "Guard level 0 must mean the natural prompt already fit the soft budget with no demotions.");
                }
                else
                {
                    Assert(report.GuardDemotions.Count > 0,
                        "A guard rebuild must record its deterministic demotions (traceability of the compression).");
                    Assert(report.TotalChars <= PromptBudget.SoftBudgetChars || report.GuardLevel == PromptBudget.MaxGuardLevel,
                        "A guard rebuild must converge under the soft budget unless every guard level was already exhausted.");
                }
                Assert(report.GuardLevel >= 0 && report.GuardLevel <= PromptBudget.MaxGuardLevel,
                    $"Guard level must stay within [0,{PromptBudget.MaxGuardLevel}] (got {report.GuardLevel}).");

                // (d) Decision-critical content is NOT compressed away: every city, the war/siege, the queue head, the
                //     Batch-2 diagnostics and the tool-availability line remain in the prompt.
                foreach (int i in Enumerable.Range(0, 5))
                    Batch2AssertContains(prompt, $"City{i}", $"long-game prompt must still name City{i}");
                Batch2AssertContains(prompt, "[L2.4]", "long-game prompt must keep the [L2.4] layer header");
                Batch2AssertContains(prompt, "view_panel(tab=\"cities\")", "compacted city detail must keep the on-demand panel pointer");
                Batch2AssertContains(prompt, "Active Siege Telemetry", "the active-siege telemetry row must stay in the long-game prompt");
                Batch2AssertContains(prompt, "Unavailable Actions This Turn", "the [L2.1] excluded-tool summary must stay in the long-game prompt");
                Batch2AssertContains(prompt, "### [L4.5]", "the [L4.5] pinned-milestone layer must stay in the prompt");
                Batch2AssertContains(prompt, "### [L4.6]", "the [L4.6] chronicle layer must stay in the prompt");
            }
            finally
            {
                Batch3DeleteDirectoryBestEffort(runDir);
            }
        });

        Run("167. Batch3 Prompt Determinism & Legacy Compatibility: Byte-Identical Rebuilds, No Time/Random Source, Legacy View Keeps Full [L1] Charter + [L2.4]/[L3.1]/[L4] Layers", () =>
        {
            // (a) Determinism: the same (view, manuals, notebook, inputs) always produces identical bytes.
            var view = Batch3LongGameView();
            string? runDir = null;
            try
            {
                runDir = Batch3CreateLongGameRunDirectory(view);
                string prompt1 = TurnPromptAssembler.AssembleWithReport(view, Batch2Manuals(), runDirectory: runDir, matchMaxTurns: 600).PromptMarkdown;
                string prompt2 = TurnPromptAssembler.AssembleWithReport(view, Batch2Manuals(), runDirectory: runDir, matchMaxTurns: 600).PromptMarkdown;
                Assert(prompt1 == prompt2 && prompt1.Length > 0,
                    "Prompt assembly must be a pure function of its inputs (two identical rebuilds must be byte-identical).");
                var viewClone = Batch3LongGameView();
                Assert(TurnPromptAssembler.AssembleWithReport(viewClone, Batch2Manuals(), runDirectory: runDir, matchMaxTurns: 600).PromptMarkdown == prompt1,
                    "A structurally identical fresh view must produce the identical prompt (no hidden per-empire/static state).");
            }
            finally
            {
                Batch3DeleteDirectoryBestEffort(runDir);
            }

            // (b) No wall-clock/random sources in the prompt pipeline (deterministic + fairness requirement).
            string[] promptSources =
            {
                "Prompts/TurnPromptAssembler.cs", "Prompts/PromptBudget.cs", "Prompts/PromptCompaction.cs",
                "Prompts/PromptL1Digest.cs", "Prompts/PromptMemoryRenderer.cs", "EmpireStrategicMemoryStore.cs"
            };
            foreach (string relative in promptSources)
            {
                string code = StripCSharpComments(File.ReadAllText(Path.Combine(Batch2RepoRoot, "src", "HumankindArena.CliHost",
                    relative.Replace('/', Path.DirectorySeparatorChar))));
                foreach (string forbidden in new[] { "DateTime.Now", "DateTime.UtcNow", "Guid.NewGuid", "new Random", "Environment.TickCount" })
                    Batch2AssertNotContains(code, forbidden,
                        $"Prompt pipeline file {relative} must not use `{forbidden}` (determinism / four-empire fairness).");
            }

            // (c) Legacy byte-compatible path: a small archived-style view keeps the full [L1] charter and every layer.
            string legacyPrompt = Batch2Prompt(Batch2BaseView(0));
            var legacyReport = PromptBudget.Measure(legacyPrompt);
            Assert(legacyReport.TotalChars <= PromptBudget.TargetUserPromptChars,
                $"A legacy-size view must stay under the budget (got {legacyReport.TotalChars}).");
            Assert(legacyReport.GetSectionChars("L1") > 15_000,
                $"A legacy-size view must keep the FULL [L1] charter (got {legacyReport.GetSectionChars("L1")} chars).");
            Batch2AssertContains(legacyPrompt, "Exploratory Bridge Stage — Active Feedback Encouraged",
                "the legacy [L1] charter's feedback charter line must stay byte-compatible");
            foreach (string layer in new[] { "[L1]", "[L2.4]", "[L3.1]", "[L4]" })
                Batch2AssertContains(legacyPrompt, layer, $"the legacy prompt must keep the {layer} layer");
            Batch2AssertContains(legacyPrompt, "Settlement HUD Legend", "the legacy [L2.4] must keep its compact legend pointer");
            Assert(Batch2Prompt(Batch2BaseView(0)) == legacyPrompt,
                "Legacy prompt assembly must stay deterministic/stateless.");
        });

        Run("168. Batch3 Four-Empire Prompt Symmetry: [L1]/[L4] Byte-Identical, Equal Static Tool Schemas & Equal Section Sizes (Only the Viewer Identity Differs)", () =>
        {
            string? baselinePrompt = null;
            int baselineTotal = -1;
            int baselineL1 = -1;
            int baselineL4 = -1;
            for (int empire = 0; empire < 4; empire++)
            {
                var view = Batch2BaseView(empire);
                view.MemoryScratchpad = new EmpireMemoryScratchpadDto
                {
                    EmpireIndex = empire,
                    UpdatedTurn = 100,
                    StrategicGoals = "Symmetric strategic goal text with the same length for every viewer.",
                    GrudgeAndPromiseLedger = "Symmetric diplomacy ledger text with the same length for every viewer.",
                    RecentTurnNotes = Enumerable.Range(0, 8).Select(i => $"[T{100 + i}] symmetric chronicle entry {i} with the same length").ToList()
                };
                var (prompt, _, report) = TurnPromptAssembler.AssembleWithReport(view, Batch2Manuals(), matchMaxTurns: 600);
                Assert(report.GetSectionChars("L1") > 0 && report.GetSectionChars("L4") > 0,
                    $"E{empire}: the symmetric view must render [L1] and [L4] sections.");
                if (baselinePrompt == null)
                {
                    baselineTotal = report.TotalChars;
                    baselineL1 = report.GetSectionChars("L1");
                    baselineL4 = report.GetSectionChars("L4");
                }
                Assert(report.TotalChars == baselineTotal,
                    $"E{empire}: an identically-sized symmetric view must assemble the same prompt length ({report.TotalChars} vs {baselineTotal}).");
                Assert(report.GetSectionChars("L1") == baselineL1 && report.GetSectionChars("L4") == baselineL4,
                    $"E{empire}: [L1]/[L4] sizes must be identical for all four empires (no per-empire prompt policy).");
                string l4Text = Batch3ExtractSection(prompt, "## [L4]");
                Assert(!string.IsNullOrEmpty(l4Text) && l4Text.Length > 500,
                    $"E{empire}: the [L4] notebook section must be rendered.");
                baselinePrompt ??= prompt;

                // Static tool schemas are identical for every empire (fixed 12 included).
                var palette = TurnToolCatalog.EvaluateDynamicPalette(view, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                Assert(palette.ActiveToolNames.Count(n =>
                        TurnToolCatalog.AllSpecs.TryGetValue(n, out var spec) && spec.IsFixedPanelTool) == 12,
                    $"E{empire}: every empire must receive the same 12 fixed Zone A tools.");
            }
            Assert(baselinePrompt != null, "The four-empire symmetry fixture must render at least one prompt.");
            // The only differences between empires are the viewer identity fields: normalizing them must yield identical bytes.
            string Normalize(string text) => System.Text.RegularExpressions.Regex.Replace(
                System.Text.RegularExpressions.Regex.Replace(text, @"(?i)empire\s*#\d+", "Empire #N"),
                @"Empire\d+", "EmpireN");
            string normalizedBaseline = Normalize(baselinePrompt!);
            for (int empire = 1; empire < 4; empire++)
            {
                var view = Batch2BaseView(empire);
                view.MemoryScratchpad = new EmpireMemoryScratchpadDto
                {
                    EmpireIndex = empire,
                    UpdatedTurn = 100,
                    StrategicGoals = "Symmetric strategic goal text with the same length for every viewer.",
                    GrudgeAndPromiseLedger = "Symmetric diplomacy ledger text with the same length for every viewer.",
                    RecentTurnNotes = Enumerable.Range(0, 8).Select(i => $"[T{100 + i}] symmetric chronicle entry {i} with the same length").ToList()
                };
                string prompt = TurnPromptAssembler.AssembleWithReport(view, Batch2Manuals(), matchMaxTurns: 600).PromptMarkdown;
                string normalized = Normalize(prompt);
                if (normalized != normalizedBaseline)
                {
                    int diffAt = 0;
                    while (diffAt < normalized.Length && diffAt < normalizedBaseline.Length &&
                           normalized[diffAt] == normalizedBaseline[diffAt]) diffAt++;
                    int from = Math.Max(0, diffAt - 60);
                    string ctxA = normalizedBaseline.Substring(from, Math.Min(200, normalizedBaseline.Length - from)).Replace('\n', '|');
                    throw new InvalidOperationException(
                        $"E{empire}: after normalizing the viewer identity the four-empire prompt must be byte-identical (fairness). " +
                        $"First diff at {diffAt}: baseline=`{ctxA}`.");
                }
            }
        });

        Run("169. Batch3 [L4] Storage Preservation: 40 Pins/25 Chronicle Stored Untouched, Prompt Renders Only The Bounded Window, view_panel(notes)/RenderFullForPanel Returns Everything", () =>
        {
            var view = Batch3LongGameView();
            string? runDir = null;
            try
            {
                runDir = Batch3CreateLongGameRunDirectory(view);
                var notebook = EmpireStrategicMemoryStore.LoadOrSeed(runDir, view);
                Assert(notebook.PinnedMilestones.Count == Batch3PinnedMilestoneCount,
                    $"Storage must keep all {Batch3PinnedMilestoneCount} pinned milestones (got {notebook.PinnedMilestones.Count}).");
                Assert(notebook.TurnChronicle.Count == Batch3ChronicleEntryCount,
                    $"Storage must keep all {Batch3ChronicleEntryCount} chronicle entries (got {notebook.TurnChronicle.Count}).");

                var (prompt, _, report) = TurnPromptAssembler.AssembleWithReport(view, Batch2Manuals(), runDirectory: runDir, matchMaxTurns: 600);
                Batch2AssertContains(prompt, "view_panel(tab=\"notes\")", "the bounded [L4] prompt must point at the full notebook panel");
                Batch2AssertContains(prompt, "latest `16` shown in full", "[L4.5] must show only the bounded window of pins");
                Batch2AssertContains(prompt, "older `24` as one-line index", "[L4.5] must fold older pins into a one-line index");
                Assert(report.GetSectionChars("L4") <= PromptBudget.MaxL4TotalChars + 200,
                    $"[L4] must stay near the {PromptBudget.MaxL4TotalChars} char cap (got {report.GetSectionChars("L4")}).");

                // The full notebook renderer and the notes panel must return EVERY stored pin/chronicle entry.
                string fullPanel = StrategicNotebookPromptRenderer.RenderFullForPanel(notebook);
                for (int i = 0; i < Batch3PinnedMilestoneCount; i++)
                    Batch2AssertContains(fullPanel, $"Pinned strategic milestone #{i + 1}", "the full [L4] panel must expose every stored pin");
                for (int i = 0; i < Batch3ChronicleEntryCount; i++)
                    Batch2AssertContains(fullPanel, $"Chronicle action #{i + 1}", "the full [L4] panel must expose every stored chronicle entry");
                Batch2AssertContains(fullPanel, $"pinned milestones=`{Batch3PinnedMilestoneCount}`/40", "full panel must report the stored pin count");
                Batch2AssertContains(fullPanel, $"chronicle entries=`{Batch3ChronicleEntryCount}`/250", "full panel must report the stored chronicle count");
                string notesPanel = EnginePanelInspector.InspectPanel(view, "notes", null, null, runDir);
                Batch2AssertContains(notesPanel, "[L4 NOTEBOOK — FULL]", "view_panel(tab=\"notes\") must render the full notebook");
                Batch2AssertContains(notesPanel, "Pinned strategic milestone #40", "view_panel(tab=\"notes\") must expose the last stored pin");
                Batch2AssertContains(notesPanel, "Chronicle action #25", "view_panel(tab=\"notes\") must expose the last stored chronicle entry");
                Assert(notesPanel.Length > 5_000,
                    "the full notes panel must be materially larger than the bounded [L4] prompt window (nothing deleted at the panel layer).");
            }
            finally
            {
                Batch3DeleteDirectoryBestEffort(runDir);
            }
        });

        Run("170. Batch3 Information Traceability: Every Compressed Prompt Row Is Retrievable Offline (manual 00 <= 15,589 + read_manual, HUD Legend via view_panel(cities), Stability Breakdown, Quarter Coordinates via map_city, Full Notes)", () =>
        {
            // (a) manual 00 stays within 15,589 chars and remains readable in full on demand.
            var manuals = Batch2Manuals();
            var charter = manuals.ReadChapter("00_core_rules_charter");
            Assert(charter != null && charter.MarkdownContent.Length is > 0 and <= 15_589,
                $"manual 00 must stay within 15,589 chars (got {charter?.MarkdownContent.Length}).");
            var longView = Batch3LongGameView();
            string? runDir = null;
            try
            {
                runDir = Batch3CreateLongGameRunDirectory(longView);
                var (prompt, _, report) = TurnPromptAssembler.AssembleWithReport(longView, manuals, runDirectory: runDir, matchMaxTurns: 600);
                Batch2AssertContains(prompt, "HUMANKIND Deterministic Mechanics Reference",
                    "the full [L1] charter must be present directly in the prompt (identical for all four empires)");
                Assert(report.GetSectionChars("L1") > 15_000,
                    "the full [L1] charter must be present (not a per-empire digest) so all four empires receive identical rules.");

                // (b) The one-line Settlement HUD Legend pointer resolves to the full legend in view_panel(cities) and manual 02.
                Batch2AssertContains(prompt, "Settlement HUD Legend", "the [L2.4] legend pointer must stay in the prompt");
                string citiesPanel = EnginePanelInspector.InspectPanel(longView, "cities", null);
                Batch2AssertContains(citiesPanel, "Settlement HUD Legend (full human-UI parity", "view_panel(cities) must carry the full legend body");
                Batch2AssertContains(citiesPanel, "cap = total Workplace slots", "the full legend body must define PopCap exactly");
                var manual02 = manuals.ReadChapter("02_settlements_districts_and_economy");
                Assert(manual02 != null && manual02.MarkdownContent.Contains("Settlement HUD Legend", StringComparison.Ordinal),
                    "manual 02 §5 must carry the moved legend text as the second on-demand source.");

                // (c) A City at the 100% Stability cap folds its long breakdown to a pointer in the prompt, while the
                //     cities panel still renders every engine modifier line (nothing deleted).
                var traceView = Batch2BaseView(0);
                var traceCity = traceView.Settlements[0];
                traceCity.StabilityCurrent = 100f;
                traceCity.StabilityTarget = 100f;
                traceCity.LiveMeasures = new() { PublicOrderMaximum = 100f };
                traceCity.StabilityBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "CathedralFestivalBonus", Gain = 12f },
                    new() { Label = "LuxurySilkBonus", Gain = 5f },
                    new() { Label = "LuxuryDyesBonus", Gain = 5f },
                    new() { Label = "GarrisonBonus", Gain = 5f },
                    new() { Label = "CommonsAdjacencyBonus", Gain = 5f },
                    new() { Label = "AttachedTerritoryPenaltyAlpha", Gain = -20f },
                    new() { Label = "AttachedTerritoryPenaltyBeta", Gain = -20f },
                    new() { Label = "QuarterClusterPenalty", Gain = -30f },
                    new() { Label = "UncappedBaseSettlement", Gain = 40f },
                    new() { Label = "PublicOrderBandAdjustment", Gain = 8f },
                    new() { Label = "ReligionStateBonus", Gain = 6f },
                    new() { Label = "CivicStabilityModifier", Gain = 4f }
                };
                string tracePrompt = Batch2Prompt(traceView);
                Batch2AssertContains(tracePrompt, "modifier list at/near the 100% cap — full: view_panel(tab=\"cities\"",
                    "an at-cap city must fold its long stability breakdown to the compact pointer");
                Batch2AssertNotContains(tracePrompt, "CathedralFestivalBonus",
                    "the long at-cap stability modifier list must not bloat the prompt");
                string tracePanel = EnginePanelInspector.InspectPanel(traceView, "cities", null);
                Batch2AssertContains(tracePanel, "Stability Breakdown", "the cities panel must keep the stability breakdown section");
                Batch2AssertContains(tracePanel, "CathedralFestivalBonus", "the cities panel must expose every engine stability modifier label");
                Batch2AssertContains(tracePanel, "LuxurySilkBonus", "the cities panel must expose every engine stability modifier label");

                // (d) Built Quarters' exact coordinates stay one map_city call away.
                var mapCityView = Batch2BaseView(0);
                var mapCity = mapCityView.Settlements[0];
                mapCity.Districts.Add(new DistrictCompleteState
                {
                    DistrictGuid = 99001UL,
                    DefinitionName = "District_Era3_Amphitheater",
                    LocalizedName = "Amphitheater",
                    DistrictType = "Extension",
                    Status = "Built",
                    Column = 24,
                    Row = 17,
                    TileIndex = 17 * Batch3WorldWidth + 24
                });
                string mapCityText = LiveMapDatabase.ExecuteMapCity(mapCityView, mapCity.SettlementGuid.ToString(), null);
                Batch2AssertContains(mapCityText, "District_Era3_Amphitheater", "map_city must resolve the built quarter definition");
                Batch2AssertContains(mapCityText, "24", "map_city must expose the quarter TileIndex/column evidence");
                Assert(mapCityText.Length > 200, "map_city must render a non-trivial city footprint.");

                // (e) The full [L4] notebook stays retrievable (already asserted in #169, re-checked here for the trace list).
                string notesPanel = EnginePanelInspector.InspectPanel(longView, "notes", null, null, runDir);
                Batch2AssertContains(notesPanel, "Pinned strategic milestone #1", "notes panel must keep the first pin");
                Batch2AssertContains(notesPanel, "Chronicle action #25", "notes panel must keep the newest chronicle entry");
            }
            finally
            {
                Batch3DeleteDirectoryBestEffort(runDir);
            }
        });

        Run("171. Batch3 Prompt Guard & Hard Ceiling: Deterministic Demotion Narration, Verbosity Ladder, Pathological Over-Budget Rebuild Still Honours ≤80,000 & preview-prompt Acceptance Surface", () =>
        {
            // (a) Demotion narration is deterministic and monotone across guard levels.
            Assert(PromptBudget.DescribeGuardDemotions(0).Count == 0, "Guard level 0 must not report demotions.");
            var level1 = PromptBudget.DescribeGuardDemotions(1);
            var level2 = PromptBudget.DescribeGuardDemotions(2);
            var level3 = PromptBudget.DescribeGuardDemotions(3);
            Assert(level1.Count > 0 && level2.Count > level1.Count && level3.Count > level2.Count,
                "Higher guard levels must add deterministic demotion records.");
            Assert(level3.SequenceEqual(PromptBudget.DescribeGuardDemotions(3)),
                "Guard demotion narration must be deterministic (byte-identical between calls).");
            Batch2AssertContains(string.Join("; ", level1), "L1] charter digest forced", "level 1 must record the [L1] digest demotion");
            Batch2AssertContains(string.Join("; ", level2), "compact city blocks", "level 2 must record the [L2.4] block compaction");
            Batch2AssertContains(string.Join("; ", level3), "one line per city", "level 3 must record the [L2.4] one-line mode");

            // (b) Verbosity ladder caps are the producers' only inputs (pure function of the guard level).
            Assert(PromptVerbosity.ForLevel(0).MaxQueueRows == PromptBudget.MaxQueueRowsInPrompt &&
                   PromptVerbosity.ForLevel(1).MaxQueueRows == 5 &&
                   PromptVerbosity.ForLevel(2).MaxQueueRows == 3 &&
                   PromptVerbosity.ForLevel(3).MaxQueueRows == 1,
                "PromptVerbosity.MaxQueueRows must follow 8/5/3/1 for guard levels 0/1/2/3.");
            Assert(!PromptVerbosity.ForLevel(0).ForceL1Digest && PromptVerbosity.ForLevel(1).ForceL1Digest,
                "Only guard level >= 1 may force the [L1] digest.");
            Assert(PromptVerbosity.ForLevel(0).MaxPinsFullEntries == PromptBudget.MaxPinsInPrompt &&
                   PromptVerbosity.ForLevel(2).MaxPinsFullEntries == PromptBudget.MaxPinsInPromptGuardLevel2,
                "PromptVerbosity.MaxPinsFullEntries must follow the documented pin windows.");
            Assert(PromptVerbosity.ForLevel(99).Level == PromptBudget.MaxGuardLevel,
                "PromptVerbosity.ForLevel must clamp above MaxGuardLevel.");

            // (c) Incoming letters have a budget independent of the rest of the receiving player's prompt.
            var hugeView = Batch2BaseView(0);
            hugeView.Meta.Turn = 411;
            hugeView.Meta.KnownFameStandings.AddRange(Enumerable.Range(1, 3).Select(i =>
                new FameStandingDto { EmpireIndex = i, EmpireName = $"Empire{i}" }));
            hugeView.IncomingTelegrams = Enumerable.Range(0, 12).Select(i => new DiplomaticTelegramDto
            {
                TelegramId = 500 + i,
                Turn = 400 + i,
                SenderEmpireIndex = 1 + i % 3,
                SenderEmpireName = $"Empire{1 + i % 3}",
                RecipientEmpireIndex = 0,
                Subject = $"Pathological long telegram {i}",
                Message = new string('m', 9_000)
            }).ToList();
            var (mailPrompt, _, mailReport) = TurnPromptAssembler.AssembleWithReport(hugeView, Batch2Manuals(), matchMaxTurns: 600);
            Assert(mailPrompt.Length<=PromptBudget.SoftBudgetChars && mailReport.GuardLevel==0 &&
                mailPrompt.Contains("Full messages:") && mailPrompt.Contains("## [L4]") &&
                !mailPrompt.Contains("trimmed to the hard prompt budget"),
                "A long telegram forced the recipient to sacrifice its own notebook or HUD.");
            // An oversized operator-supplied reference is outside the city, letter and notebook budgets.
            // Exercise the final whole-prompt safeguard independently of the message limit.
            string hugePrompt;
            PromptSectionReport hugeReport;
            string temp=Directory.CreateTempSubdirectory("hk-large-manual-").FullName;
            try
            {
                File.WriteAllText(Path.Combine(temp,"00_core_rules_charter.md"),
                    "# [L1] Test reference\n"+string.Concat(Enumerable.Repeat("Test reference line.\n",5000)));
                (hugePrompt,_,hugeReport)=TurnPromptAssembler.AssembleWithReport(hugeView,new ManualRepository(temp),matchMaxTurns:600);
            }
            finally { Directory.Delete(temp,true); }
            Assert(hugeReport.GuardLevel == PromptBudget.MaxGuardLevel,
                $"A pathologically oversized prompt must exhaust the guard ladder (got level {hugeReport.GuardLevel}).");
            Assert(hugeReport.GuardDemotions.Count > 0, "The guard rebuild must record its demotions.");
            Assert(hugePrompt.Length <= PromptBudget.TargetUserPromptChars + 400,
                $"The hard ceiling must keep even a pathological prompt at/below the 80K acceptance line (got {hugePrompt.Length}).");
            Assert(hugeReport.TotalChars == hugePrompt.Length,
                "The final report must describe the final (hard-ceiling-trimmed) prompt.");
            Batch2AssertContains(hugePrompt, "trimmed to the hard prompt budget", "the hard-ceiling trim must be explicitly disclosed with a retrieval pointer");

            // (d) ApplyHardCeilingTrim is deterministic and structure-aware when called directly on a synthetic prompt.
            var oversized = new StringBuilder();
            oversized.AppendLine("# [L1] synthetic");
            oversized.AppendLine("## [L2.1] mandatory");
            oversized.AppendLine("## [L2.4]");
            for (int i = 0; i < 4_000; i++) oversized.AppendLine($"- synthetic city row {i} with enough text to exceed the budget");
            oversized.AppendLine("## [L2.5]");
            oversized.AppendLine("## [L4] tail that must survive");
            string synthetic = oversized.ToString();
            var syntheticReport = PromptBudget.Measure(synthetic);
            string trimmed = PromptBudget.ApplyHardCeilingTrim(synthetic, syntheticReport);
            Assert(trimmed.Length <= PromptBudget.TargetUserPromptChars &&
                   trimmed.Contains("[L2.5]", StringComparison.Ordinal) &&
                   trimmed.Contains("[L4] tail that must survive", StringComparison.Ordinal),
                "ApplyHardCeilingTrim must cut inside [L2.4] while preserving the later layers.");
            Assert(PromptBudget.ApplyHardCeilingTrim(trimmed, PromptBudget.Measure(trimmed)) == trimmed,
                "ApplyHardCeilingTrim must be idempotent for an already-fitting prompt.");
            Assert(PromptBudget.Measure(Batch2Prompt(Batch2BaseView(0))).TotalChars <= PromptBudget.SoftBudgetChars,
                "A legacy-size prompt must stay under the soft guard (no unnecessary rebuild).");

            // (e) preview-prompt exposes the same acceptance surface (offline source scan: the CliHost command is private).
            string previewCode = StripCSharpComments(File.ReadAllText(Path.Combine(Batch2RepoRoot, "src", "HumankindArena.CliHost",
                "CliSessionAndActionCommands.cs")));
            Batch2AssertContains(previewCode, "--from-view", "preview-prompt must keep the offline --from-view acceptance path");
            Batch2AssertContains(previewCode, "AssembleWithReport", "preview-prompt must use the same bounded assembler as the live path");
            Batch2AssertContains(previewCode, "Per-section chars", "preview-prompt must print the per-section budget table");
            Batch2AssertContains(previewCode, "USER PROMPT BUDGET", "preview-prompt must print the 80K PASS/FAIL verdict");
            Batch2AssertContains(previewCode, "PromptBudget.TargetUserPromptChars", "preview-prompt must compare against the shared 80K target");
            Batch2AssertContains(previewCode, "Guard level", "preview-prompt must print the guard level + recorded demotions");
            string table = new PromptSectionReport
            {
                TotalChars = 1234,
                SectionChars =
                {
                    ["L1"] = 100,
                    ["L2"] = 500,
                    ["L2.4"] = 300,
                    ["L3"] = 60,
                    ["L4"] = 200
                }
            }.FormatSectionTable();
            Batch2AssertContains(table, "L2.4", "FormatSectionTable must render the per-section rows");
            Batch2AssertContains(table, "L4", "FormatSectionTable must render the [L4] row");
        });

        Run("172. Batch3 Prompt Section Invariants: Compaction Pointers Replace (Never Delete) Detail, [L2.9] Military/Diplomacy Stays Bounded, and Explicit-Tool Summary Stays Functional", () =>
        {
            var view = Batch3LongGameView();
            string? runDir = null;
            try
            {
                runDir = Batch3CreateLongGameRunDirectory(view);
                var excluded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["claim_wonder"] = "NoClaimableWonderNow",
                    ["city_admin"] = "NoCityAdminActionAvailable",
                    ["develop_deposit"] = "NoDevelopableDepositDiagnostics",
                    ["diplomacy"] = "NoMetMajorEmpires",
                    ["grievance"] = "NoMetMajorEmpires",
                    ["trade_buy"] = "NoBuyableForeignResources",
                    ["minor_action"] = "NoKnownMinorFactions",
                    ["spread_religion"] = "NoAvailableUnclaimedTenets",
                    ["use_affinity"] = "AffinityOnCooldown",
                    ["attack"] = "NoVisibleHostileTargetOrActiveWar",
                    ["read_manual"] = "FixedToolAlwaysOn",
                    ["end_turn"] = "ConsumedOnceThisTurn"
                };
                var (prompt, _, report) = TurnPromptAssembler.AssembleWithReport(view, Batch2Manuals(), runDirectory: runDir,
                    matchMaxTurns: 600, excludedTools: excluded);

                // Every compacted layer keeps an explicit on-demand retrieval pointer (nothing is silently deleted).
                foreach (string pointer in new[]
                         {
                             "view_panel(tab=\"cities\")", "view_panel(tab=\"military\")", "view_panel(tab=\"diplomacy\")",
                             "view_panel(tab=\"notes\")", "read_manual", "map_atlas"
                         })
                    Batch2AssertContains(prompt, pointer, $"the long-game prompt must keep the `{pointer}` retrieval path");

                // [L2.9] military/diplomacy is hard-capped and referenced by its own section header.
                int l29 = report.GetSectionChars("L2.9");
                Assert(l29 > 0 && l29 <= 9_000,
                    $"[L2.9] must stay bounded in the long-game prompt (got {l29}).");
                Batch2AssertContains(prompt, "## [L2.9]", "the [L2.9] section header must stay in the prompt");

                // The excluded-tool summary remains a bounded, functional part of [L2.1].
                string availabilityLine = Batch2LineContaining(prompt, "- **Unavailable Actions This Turn (`tool` hidden)**");
                Assert(availabilityLine.Length > 0, "the long-game prompt must render the excluded-tool summary");
                Assert(availabilityLine.Length <= TurnPromptAssembler.ToolAvailabilityMaxChars,
                    $"the excluded-tool summary must stay <= {TurnPromptAssembler.ToolAvailabilityMaxChars} chars (got {availabilityLine.Length}).");
                Batch2AssertContains(availabilityLine, "`claim_wonder`=NoClaimableWonderNow", "the summary must keep the concrete tool+reason row");
                Batch2AssertNotContains(availabilityLine, "`read_manual`", "fixed Zone A tools must never appear in the pruned summary");

                // No layer may be empty in the long-game fixture (both [L3] telegrams and [L4] notebook are present).
                Assert(report.GetSectionChars("L3.1") > 0 && report.GetSectionChars("L4") > 0,
                    "the long-game prompt must keep both the diplomatic-message layer and the memory notebook.");
                Assert(report.TotalChars <= PromptBudget.TargetUserPromptChars,
                    $"The final long-game prompt must stay <= {PromptBudget.TargetUserPromptChars:N0} chars (got {report.TotalChars:N0}).");
            }
            finally
            {
                Batch3DeleteDirectoryBestEffort(runDir);
            }
        });
    }

    /// <summary>Extracts a prompt section starting at the given markdown marker up to the next top-level layer marker.</summary>
    private static string Batch3ExtractSection(string prompt, string startMarker)
    {
        int start = prompt.IndexOf(startMarker, StringComparison.Ordinal);
        if (start < 0) return string.Empty;
        int nextLayer = prompt.IndexOf("<!-- LAYER ", start + startMarker.Length, StringComparison.Ordinal);
        return nextLayer < 0 ? prompt[start..] : prompt[start..nextLayer];
    }
}
