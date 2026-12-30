using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 14 Track A (OPT 3.4, OPT 3.5, OPT 3.6) behavioral regression tests:
///  - OPT 3.4: Uniform 4-empire [L1] compact digest symmetry on live Bridge v0.6.20+ views, >= 8,000 chars
///    full-turn prompt reduction vs legacy full-charter baseline, on-demand manual traceability, and archival
///    legacy compatibility.
///  - OPT 3.5: Deduplicated [L2.1] tutorials, deduplicated [L2.9] spatial summary (preserving StealthDetected
///    &amp; map-lens pointers without repeating [L2.4]/roster coordinates), and single-render
///    tradePricingLegendRendered guard across multiple trade partners.
///  - OPT 3.6: Slimmed ToolsJson schema ceiling with 100% tool/parameter/enum/required contract fidelity,
///    4-empire static schema parity, and ApplyCompactRenameInput zero-GUID-duplication isolation.
///  - Hygiene: Strict file line caps (&lt;= 970) and zero forbidden symbols across all owned files.
/// </summary>
public static class Round14PromptAndSchemaDietTests
{
    private const int WorldWidth = 76;
    private const int WorldHeight = 43;

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(Round14PromptAndSchemaDietTests).Assembly.Location) ?? string.Empty
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static ManualRepository LoadManuals() =>
        new(Path.Combine(FindRepoRoot(), "manuals"));

    public static void RunAll(Action<string, Action> Run, Action<bool, string> Assert)
    {
        Run("Round14-A1: OPT 3.4 Uniform 4-Empire [L1] Digest Symmetry, >= 8,000 Chars Saved & Legacy Compatibility", () =>
        {
            var manuals = LoadManuals();
            string? baselineL1 = null;
            int baselineL1Chars = -1;
            int baselineTotalChars = -1;

            for (int seat = 0; seat < 4; seat++)
            {
                var liveView = BuildSymmetricTurnView(seat: seat, bridgeVersion: "0.6.20", partnerOfferCounts: new[] { 4, 4, 4 });
                var (prompt, breakdown, report) = TurnPromptAssembler.AssembleWithReport(liveView, manuals, matchMaxTurns: 600);
                int l1Chars = report.GetSectionChars("L1");
                string l1Section = ExtractLayer1Section(prompt);

                Assert(l1Chars > 2_500 && l1Chars <= PromptBudget.L1DigestMaxChars,
                    $"E{seat}: live v0.6.20 [L1] digest must stay within (2500..{PromptBudget.L1DigestMaxChars}] chars (got {l1Chars}).");
                Assert(l1Section.Contains("read_manual(topic=\"00_core_rules_charter\")", StringComparison.Ordinal) &&
                       l1Section.Contains("Era-Advance Threshold Rule", StringComparison.Ordinal) &&
                       l1Section.Contains("Use the observed score", StringComparison.Ordinal),
                    $"E{seat}: compact [L1] digest must retain on-demand charter pointer and Era-Advance Threshold Rule anchor.");
                Assert(breakdown.RecommendedTier2Topics.Contains("00_core_rules_charter", StringComparer.Ordinal),
                    $"E{seat}: RecommendedTier2Topics must advertise 00_core_rules_charter when compact [L1] digest is active.");

                if (baselineL1 == null)
                {
                    baselineL1 = l1Section;
                    baselineL1Chars = l1Chars;
                    baselineTotalChars = report.TotalChars;
                }
                else
                {
                    Assert(l1Section == baselineL1 && l1Chars == baselineL1Chars,
                        $"E{seat}: [L1] digest must be byte-identical across all 4 empires (E{seat}={l1Chars} vs E0={baselineL1Chars}).");
                    Assert(report.TotalChars == baselineTotalChars,
                        $"E{seat}: symmetric 4-empire prompts must have equal length (E{seat}={report.TotalChars} vs E0={baselineTotalChars}).");
                }
            }

            // Compare live v0.6.20 prompt against an identical legacy full-charter view (BridgeVersion="")
            // to measure direct full-turn savings (>= 8,000 chars guaranteed from [L1] digest alone).
            var legacyView = BuildSymmetricTurnView(seat: 0, bridgeVersion: "", partnerOfferCounts: new[] { 4, 4, 4 });
            var (legacyPrompt, legacyBreakdown, legacyReport) = TurnPromptAssembler.AssembleWithReport(legacyView, manuals, matchMaxTurns: 600);
            int legacyL1Chars = legacyReport.GetSectionChars("L1");
            int l1Saved = legacyL1Chars - baselineL1Chars;
            int totalSaved = legacyReport.TotalChars - baselineTotalChars;

            Assert(legacyL1Chars > 15_000 && !legacyBreakdown.RecommendedTier2Topics.Contains("00_core_rules_charter", StringComparer.Ordinal),
                $"Legacy pre-0.6.20 view must retain full [L1] charter (>15K chars) for archival test compatibility (got {legacyL1Chars}).");
            Assert(legacyPrompt.Contains("Exploratory Bridge Stage — Active Feedback Encouraged", StringComparison.Ordinal),
                "Legacy full-charter view must retain the exploratory bridge feedback line.");
            Assert(l1Saved >= 10_000 && totalSaved >= 8_000,
                $"Expected >= 10,000 [L1] chars and >= 8,000 total full-turn chars saved (l1Saved={l1Saved}, totalSaved={totalSaved}).");
        });

        Run("Round14-A2: OPT 3.5 Deduplicated [L2.1] Tutorials, Deduplicated [L2.9] Spatial Summary & Single Trade Pricing Legend", () =>
        {
            var manuals = LoadManuals();

            // Case A: 3 non-compact trade partners (4 offers each) + visible foreign armies + DetectedTileCount=120
            var view = BuildSymmetricTurnView(seat: 1, bridgeVersion: "0.6.20", partnerOfferCounts: new[] { 4, 4, 4 });
            view.Map.DetectedTileCount = 120;
            var (prompt, _, _) = TurnPromptAssembler.AssembleWithReport(view, manuals, matchMaxTurns: 600);

            // (a) [L2.1]: redundant inspect_definition tutorial removed; concise conditional battle_preview kept
            Assert(!prompt.Contains("Exact Engine Definition Effects (`inspect_definition`)", StringComparison.Ordinal),
                "[L2.1] must not repeat the inspect_definition tutorial already present in System Prompt & tool schema.");
            Assert(prompt.Contains("- **Pre-Battle Preview**: `battle_preview(armyId=<ownArmyId>, targetArmyId=<visible hostile armyId>)`", StringComparison.Ordinal),
                "[L2.1] must keep concise conditional battle_preview pointer when hostile targets are visible.");
            Assert(!prompt.Contains("Use current game readings for rules, costs and eligibility.", StringComparison.Ordinal),
                "[L2.3] must not duplicate the live-readings disclaimer already in System Prompt & [L1].");

            // Peacetime view with no visible foreign armies or sieges omits Pre-Battle Preview cleanly.
            var peaceView = BuildSymmetricTurnView(seat: 1, bridgeVersion: "0.6.20", partnerOfferCounts: new[] { 4 });
            peaceView.Military.VisibleForeignArmies.Clear();
            peaceView.Military.ActiveSieges.Clear();
            string peacePrompt = TurnPromptAssembler.Assemble(peaceView, manuals, matchMaxTurns: 600).PromptMarkdown;
            Assert(!peacePrompt.Contains("Pre-Battle Preview", StringComparison.Ordinal),
                "Peacetime view without visible foreign armies or sieges must omit Pre-Battle Preview.");

            // (b) [L2.9]: deduplicated spatial summary omits repeated city/army lists while preserving map geometry,
            // StealthDetected, map lenses, and all actual city/army rosters in [L2.4] and ### Military Forces.
            string spatial = TurnPromptAssembler.BuildCompactSpatialIndexForPrompt(view);
            Assert(spatial.Length < 650,
                $"Deduplicated spatial summary must stay compact (<650 chars, got {spatial.Length}).\n{spatial}");
            Assert(spatial.Contains(" | StealthDetected=120", StringComparison.Ordinal) &&
                   spatial.Contains("Known Map Summary", StringComparison.Ordinal) &&
                   spatial.Contains("map_atlas", StringComparison.Ordinal) &&
                   !spatial.Contains("Your Settlements (", StringComparison.Ordinal) &&
                   !spatial.Contains("Your Armies (", StringComparison.Ordinal) &&
                   !spatial.Contains("Army Movement Anomalies", StringComparison.Ordinal) &&
                   !spatial.Contains("Visible Foreign/Minor Armies (", StringComparison.Ordinal),
                $"BuildCompactSpatialIndexForPrompt must omit duplicated city/army lists while keeping map coverage & lenses.\n{spatial}");
            Assert(prompt.Contains("Settlement_City_0", StringComparison.Ordinal) &&
                   prompt.Contains("Own Army `armyId=\"2001\"`", StringComparison.Ordinal) &&
                   prompt.Contains("`targetId=\"3001\"`", StringComparison.Ordinal),
                "Full settlement and own/foreign army rosters must remain intact in [L2.4] and [L2.9] ### Military Forces.");

            // (c) Trade pricing legend renders AT MOST ONCE across 3 non-compact trade partners.
            int nonCompactLegendCount = CountOccurrences(prompt, "OneTimePrice=instant per-copy fee");
            Assert(nonCompactLegendCount == 1,
                $"Trade pricing legend must render exactly once across 3 non-compact partners (got {nonCompactLegendCount}).");

            // (d) Mixed partner book: partner #1 has 0 offers, partner #2 has 3 offers (non-compact), partner #3 has 15 offers (compact).
            // Empty partner #1 must NOT swallow the legend, and compact partner #3 must NOT render a second legend!
            var mixedTradeView = BuildSymmetricTurnView(seat: 1, bridgeVersion: "0.6.20", partnerOfferCounts: new[] { 0, 3, 15 });
            string mixedPrompt = TurnPromptAssembler.Assemble(mixedTradeView, manuals, matchMaxTurns: 600).PromptMarkdown;
            int mixedLegendCount = CountOccurrences(mixedPrompt, "OneTimePrice=instant per-copy fee");
            Assert(mixedLegendCount == 1,
                $"Mixed empty+non-compact+compact trade partners must render pricing legend exactly once (got {mixedLegendCount}).");

            // Reverse order: partner #1 compact (15 offers), partner #2 non-compact (3 offers) -> still exactly once!
            var revTradeView = BuildSymmetricTurnView(seat: 1, bridgeVersion: "0.6.20", partnerOfferCounts: new[] { 15, 3 });
            string revPrompt = TurnPromptAssembler.Assemble(revTradeView, manuals, matchMaxTurns: 600).PromptMarkdown;
            int revLegendCount = CountOccurrences(revPrompt, "OneTimePrice=instant per-copy fee");
            Assert(revLegendCount == 1,
                $"Compact-first + non-compact-second trade partners must render pricing legend exactly once (got {revLegendCount}).");
        });

        Run("Trade guide 285: use the partner field once for small, compact and multi-contact openings", () =>
        {
            var manuals = LoadManuals();
            foreach (int[] counts in new[] { new[] {4}, new[] {15, 3}, new[] {0, 3, 15} })
            {
                var v = BuildSymmetricTurnView(1, "0.6.20", counts);
                string text = TurnPromptAssembler.Assemble(v, manuals, matchMaxTurns: 600).PromptMarkdown;
                const string start = " | _OneTimePrice=instant per-copy fee";
                int at = text.IndexOf(start, StringComparison.Ordinal);
                Assert(at >= 0 && CountOccurrences(text, start) == 1, "Missing or repeated trade legend.");
                int end = text.IndexOf("._", at, StringComparison.Ordinal);
                Assert(end > at, "Incomplete trade legend.");
                string legend = text[at..(end + 2)];
                int limit = counts[0] > 12 ? 182 : 258;
                Assert(legend.Contains("`view_panel(tab=\"diplomacy\")`") &&
                       legend.Contains("`NextNewTypeLinkUpkeep` if set") && !legend.Contains("ForecastLinkUpkeep") &&
                       legend.Contains("Bought and Received can differ") && legend.Length <= limit &&
                       Encoding.UTF8.GetByteCount(legend) <= limit, "Wrong field or oversized trade legend.");
                if (counts.Length == 3)
                    Assert(legend.Contains("op=buy") && legend.Contains("TOTAL count") &&
                           legend.Contains("buyAllAffordable=true"), "Folded offer instructions were lost.");
            }
        });

        Run("Trade guide 285: current overview distinguishes a zero forecast, a missing price and a disabled link", () =>
        {
            var v = BuildSymmetricTurnView(1, "0.6.20", [2]);
            var link = v.Diplomacy.MajorRelations.Single().ExternalTrade!;
            string Show(string? target = null) => EnginePanelInspector.InspectPanel(v, "diplomacy", target);
            link.HasUpkeepPreview = true;
            link.IncreaseResourceUpkeep = 0f;
            link.IncreaseResourceUpkeepExact = 0m;
            const string zero = "NextNewTypeLinkUpkeep=`0/t`";
            Assert(Show().Contains(zero) && Show("2").Contains(zero) && !Show().Contains("ForecastLinkUpkeep="),
                "The visible zero quote must be reported at the partner level.");
            link.IncreaseResourceUpkeep = null;
            link.IncreaseResourceUpkeepExact = null;
            link.DecreaseResourceUpkeep = 4f;
            link.DecreaseResourceUpkeepExact = 4m;
            Assert(Show().Contains("NextNewTypeLinkUpkeep=`unknown`") && !Show().Contains(zero),
                "A removal price cannot establish an add-type price.");
            link.HasUpkeepPreview = false;
            Assert(!Show().Contains("NextNewTypeLinkUpkeep=") && Show("2").Contains("ForecastUpkeep=`unavailable`"),
                "Disabled preview advertised a stale price.");
        });

        Run("Trade guide 285: only omitted rows determine the shared or purchased label", () =>
        {
            var v = BuildSymmetricTurnView(1, "0.6.20", [2]);
            var link = v.Diplomacy.MajorRelations.Single().ExternalTrade!;
            var share = link.Offers[1];
            share.IsSharedExchange = true;
            share.SharedCount = 2;
            share.NativeDeliveredAccessCount = 2m;
            share.ValidAccesses = [new() { Value = 2 }];
            share.FrozenAccesses = [];
            var method = typeof(TurnPromptAssembler).GetMethod("BuildCompactTradeOffersSummary",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
            string Summary(int cap, bool legend = false) =>
                (string)method.Invoke(null, new object[] {v, 2, link, legend, cap, 0})!;
            Assert(share.PurchasedCount == 0 && share.SharedDelivery()?.Delivered == 2 &&
                   Summary(2).Contains("Bought=0, Shared=2/2") && !Summary(2).Contains("view_panel trade"),
                "Explicit shared delivery was lost.");
            string current = Summary(1, true);
            Assert(current.Contains("+1 other shared types (view_panel trade)") &&
                   !current.Contains("other purchased types") && !Summary(1).Contains("OneTimePrice=instant"),
                "An omitted shared row became a purchase or added a second legend.");
            v.Meta.BridgeVersion = "0.6.15";
            string legacy = Summary(1, true);
            Assert(legacy.Contains("+1 other purchased types (view_panel trade)") &&
                   legacy.Contains("for exact `ForecastLinkUpkeep`") && !legacy.Contains("NextNewTypeLinkUpkeep") &&
                   current.Length <= legacy.Length && Encoding.UTF8.GetByteCount(current) <= Encoding.UTF8.GetByteCount(legacy),
                "Legacy compact rendering changed or summary grew.");
            var prices = typeof(TurnPromptAssembler).GetMethod("OpeningTradeLegend",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
            string Full() => (string)prices.Invoke(null, new object[] {v, false})!;
            string oldFull = Full();
            v.Meta.BridgeVersion = "0.6.16";
            Assert(oldFull.Length == 258 && oldFull.Contains("for `ForecastLinkUpkeep`._") &&
                   Full().Contains("`NextNewTypeLinkUpkeep` if set") && Full().Length <= oldFull.Length,
                "Guide did not switch at the diplomacy panel version.");
            v.Meta.BridgeVersion = "0.6.20";
            link.Offers.Add(new() {ResourceType="Resource12", ResourceName="Luxury12", AvailableCount=2, PurchasedCount=1});
            Assert(Summary(1).Contains("+2 more bought/shared") && Summary(2).Contains("+1 other purchased types"),
                "The displayed rows must not decide the omitted label.");
            share.NativeDeliveredAccessCount = 1m;
            Assert(share.SharedDelivery() == null && Summary(1).Contains("+1 other purchased types") &&
                   !Summary(1).Contains("more bought/shared"), "A conflicting shared source was counted as verified.");
        });

        Run("Round14-A3: OPT 3.6 Slimmed ToolsJson Ceiling, Full 54-Tool Contract Preservation & 4-Empire Schema Symmetry", () =>
        {
            Assert(TurnToolCatalog.AllSpecs.Count == 54,
                $"Catalog must preserve exact 54 registered tools (got {TurnToolCatalog.AllSpecs.Count}).");
            int fixedCount = TurnToolCatalog.AllSpecs.Values.Count(s => s.IsFixedPanelTool);
            Assert(fixedCount == 12,
                $"Catalog must preserve exact 12 Zone A fixed tools (got {fixedCount}).");

            var allDefs = TurnToolCatalog.AllSpecs.Values.Select(s => s.OpenAiDefinition).ToList();
            string fullToolsJson = JsonSerializer.Serialize(allDefs);
            Assert(fullToolsJson.Length <= 52_000,
                $"Slimmed full 54-tool ToolsJson must stay <= 52,000 chars (got {fullToolsJson.Length:N0}; pre-diet was ~65,000+).");

            // Measure total description + property-description budget across all 54 tools (encoding-independent).
            int totalDescriptionChars = 0;
            foreach (var spec in TurnToolCatalog.AllSpecs.Values)
            {
                var elem = JsonSerializer.SerializeToElement(spec.OpenAiDefinition);
                Assert(elem.GetProperty("type").GetString() == "function", $"{spec.Name}: type must be function.");
                var fn = elem.GetProperty("function");
                Assert(fn.GetProperty("name").GetString() == spec.Name, $"{spec.Name}: function.name mismatch.");
                string fnDesc = fn.GetProperty("description").GetString() ?? string.Empty;
                Assert(!string.IsNullOrWhiteSpace(fnDesc), $"{spec.Name}: function.description must be non-empty.");
                totalDescriptionChars += fnDesc.Length;

                var parameters = fn.GetProperty("parameters");
                Assert(parameters.GetProperty("type").GetString() == "object", $"{spec.Name}: parameters.type must be object.");
                var props = parameters.GetProperty("properties");
                var propNames = props.EnumerateObject().Select(p => p.Name).ToList();
                Assert(propNames.SequenceEqual(spec.ParameterNames),
                    $"{spec.Name}: serialized properties must match ToolSpec.ParameterNames 1:1.");
                foreach (var prop in props.EnumerateObject())
                {
                    Assert(!string.IsNullOrWhiteSpace(prop.Value.GetProperty("type").GetString()),
                        $"{spec.Name}.{prop.Name}: missing JSON schema type.");
                    string pDesc = prop.Value.GetProperty("description").GetString() ?? string.Empty;
                    Assert(!string.IsNullOrWhiteSpace(pDesc), $"{spec.Name}.{prop.Name}: description must be non-empty.");
                    totalDescriptionChars += pDesc.Length;
                    if (prop.Value.TryGetProperty("enum", out var enumElem))
                    {
                        Assert(enumElem.ValueKind == JsonValueKind.Array && enumElem.GetArrayLength() > 0,
                            $"{spec.Name}.{prop.Name}: enum must be a non-empty array.");
                    }
                }
                var reqNames = parameters.GetProperty("required").EnumerateArray().Select(r => r.GetString()).ToList();
                Assert(reqNames.SequenceEqual(spec.RequiredParameters),
                    $"{spec.Name}: serialized required[] must match ToolSpec.RequiredParameters 1:1.");
            }

            Assert(totalDescriptionChars <= 24_500,
                $"Total description chars across all 54 tools must stay <= 24,500 after OPT 3.6 diet (got {totalDescriptionChars:N0}).");

            int saveNotesBytes = JsonSerializer.SerializeToUtf8Bytes(TurnToolCatalog.AllSpecs["save_notes"].OpenAiDefinition).Length;
            int cityQueueBytes = JsonSerializer.SerializeToUtf8Bytes(TurnToolCatalog.AllSpecs["city_queue"].OpenAiDefinition).Length;
            Assert(saveNotesBytes < 950 && cityQueueBytes < 1400,
                $"Core tool byte caps must hold (save_notes={saveNotesBytes}B, city_queue={cityQueueBytes}B).");

            // Four-empire static palette symmetry on identical views.
            var relaxedOpts = new JsonSerializerOptions
            {
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };
            string? baselinePaletteJson = null;
            for (int seat = 0; seat < 4; seat++)
            {
                int partner = (seat + 1) % 4;
                var view = BuildSymmetricTurnView(seat: seat, bridgeVersion: "0.6.20", partnerOfferCounts: new[] { 2 });
                var palette = TurnToolCatalog.EvaluateDynamicPalette(view, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                string paletteJson = JsonSerializer.Serialize(palette.OpenAiTools, relaxedOpts);
                // Normalize only the known partner index inside DiplomaticTargets.Hint (`\"<partner>\"` / `\"<partner>:`).
                string normalized = paletteJson
                    .Replace($"\\\"{partner}\\\"", "\\\"<P>\\\"", StringComparison.Ordinal)
                    .Replace($"\\\"{partner}:", "\\\"<P>:", StringComparison.Ordinal);
                baselinePaletteJson ??= normalized;
                Assert(normalized == baselinePaletteJson,
                    $"E{seat}: dynamic tool palette schemas must remain symmetric across all 4 empires.");
            }
        });

        Run("Round14-A4: OPT 3.6 ApplyCompactRenameInput Emits Every Entity GUID Once, Never Mutates AllSpecs & Enforces Seat Scope", () =>
        {
            var view = BuildRenameHeavyView(seat: 0, extraUnits: 50);
            Assert(EntityRename.Scoped(view) && view.RenameChoices.Count == 56,
                $"Expected 56 valid scoped RenameChoices (got {view.RenameChoices.Count}, scoped={EntityRename.Scoped(view)}).");

            string baselineCatalog = JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["rename_entity"].OpenAiDefinition);
            var palette = TurnToolCatalog.EvaluateDynamicPalette(view, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            Assert(palette.ActiveToolNames.Contains("rename_entity"),
                "rename_entity must be active when valid RenameChoices are present.");

            TurnToolCatalog.ApplyCompactRenameInput(palette, view);
            int idx = palette.ActiveToolNames.IndexOf("rename_entity");
            Assert(idx >= 0, "rename_entity must remain mounted after ApplyCompactRenameInput on a valid scoped view.");

            string compactRenameJson = JsonSerializer.Serialize(palette.OpenAiTools[idx]);
            var toolElem = JsonSerializer.SerializeToElement(palette.OpenAiTools[idx]);
            var props = toolElem.GetProperty("function").GetProperty("parameters").GetProperty("properties");
            var kindEnum = props.GetProperty("kind").GetProperty("enum").EnumerateArray().Select(e => e.GetString()).ToList();
            var entityIdEnum = props.GetProperty("entityId").GetProperty("enum").EnumerateArray().Select(e => e.GetString()).ToList();
            string entityIdDesc = props.GetProperty("entityId").GetProperty("description").GetString() ?? string.Empty;

            foreach (string expectedKind in new[] { "city", "army", "unit", "squadron", "religion" })
                Assert(kindEnum.Contains(expectedKind), $"kind enum missing `{expectedKind}`.");
            Assert(entityIdEnum.Count == 56 && entityIdEnum.Contains("5001"),
                $"entityId enum must list all 56 unique entity GUIDs including religion 5001 (got {entityIdEnum.Count}).");

            // Core OPT 3.6 invariant: EVERY entity GUID appears EXACTLY ONCE in the serialized rename_entity tool JSON.
            foreach (var choice in view.RenameChoices)
            {
                string idToken = EntityRename.Id(choice.EntityGuid);
                int occurrences = CountOccurrences(compactRenameJson, idToken);
                Assert(occurrences == 1,
                    $"Entity GUID `{idToken}` must appear exactly ONCE in rename_entity schema (found {occurrences} in:\n{compactRenameJson}).");
            }
            Assert(entityIdDesc.Contains("city:1", StringComparison.Ordinal) &&
                   entityIdDesc.Contains("unit:52", StringComparison.Ordinal) &&
                   entityIdDesc.Contains("religion:1", StringComparison.Ordinal) &&
                   entityIdDesc.Length < 140,
                $"entityId description must carry compact per-kind counts without GUID duplication (got '{entityIdDesc}').");
            Assert(JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["rename_entity"].OpenAiDefinition) == baselineCatalog,
                "ApplyCompactRenameInput must never mutate TurnToolCatalog.AllSpecs.");

            // Cross-seat foreign owner must unmount rename_entity cleanly.
            var foreignView = BuildRenameHeavyView(seat: 0, extraUnits: 2);
            foreignView.RenameChoices[0].OwnerEmpireIndex = 2;
            var foreignPalette = new DynamicToolPaletteSnapshot
            {
                ActiveToolNames = new List<string> { "rename_entity" },
                OpenAiTools = new List<object> { TurnToolCatalog.AllSpecs["rename_entity"].OpenAiDefinition }
            };
            TurnToolCatalog.ApplyCompactRenameInput(foreignPalette, foreignView);
            Assert(!foreignPalette.ActiveToolNames.Contains("rename_entity") &&
                   foreignPalette.ExcludedToolsWithReason.TryGetValue("rename_entity", out string? reason) &&
                   reason == "NoOwnRenameTarget",
                "Foreign OwnerEmpireIndex in RenameChoices must unmount rename_entity with NoOwnRenameTarget.");
        });

        Run("Round14-A5: Strict File Line Caps (<= 970) & Zero Forbidden Symbols Across All Owned Track A Files", () =>
        {
            string root = FindRepoRoot();
            var ownedFiles = new (string RelPath, bool CheckRuntimeHygiene)[]
            {
                ("src/HumankindArena.CliHost/Prompts/TurnPromptAssembler.cs", true),
                ("src/HumankindArena.CliHost/Prompts/PromptCompaction.cs", true),
                ("src/HumankindArena.CliHost/Prompts/Sections/CoreAndEconomyPromptSection.cs", true),
                ("src/HumankindArena.CliHost/Prompts/Sections/MilitaryAndDiplomacyPromptSection.cs", true),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/TurnToolCatalog.cs", true),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/InspectionAndMetaToolDefs.cs", true),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/InspectionDefinitionToolDefs.cs", true),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/BattlePreviewToolDefs.cs", true),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/SettlementAndEconomyToolDefs.cs", true),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/MilitaryAndCombatToolDefs.cs", true),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DiplomacyAndSocietyToolDefs.cs", true),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/AffinityPalette.cs", true),
                ("src/HumankindArena.Orchestrator/Tests/Round14PromptAndSchemaDietTests.cs", false)
            };

            string[] forbidden = { "LocalEmpire", "EffectMapper", "DateTime.Now", "DateTime.UtcNow", "Guid.NewGuid", "new Random", "Environment.TickCount" };
            foreach (var (relPath, checkRuntimeHygiene) in ownedFiles)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Missing Round 14 owned file: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= 970,
                    $"Round 14 owned file {relPath} has {lines.Length} lines (strict limit <= 970).");
                if (checkRuntimeHygiene)
                {
                    string raw = string.Join("\n", lines);
                    foreach (string symbol in forbidden)
                    {
                        Assert(!raw.Contains(symbol, StringComparison.Ordinal),
                            $"Round 14 runtime file {relPath} must not reference `{symbol}`.");
                    }
                }
            }
        });
    }

    private static EmpireCompleteHumanView BuildSymmetricTurnView(int seat, string bridgeVersion, int[] partnerOfferCounts)
    {
        var standings = new List<FameStandingDto>();
        for (int e = 0; e < 4; e++)
        {
            standings.Add(new FameStandingDto
            {
                EmpireIndex = e,
                EmpireName = $"Empire{e}",
                CurrentFactionName = "Civilization_Era3_Venetians",
                EraIndex = 3,
                Fame = 5000f,
                FameExact = 5000m,
                Rank = e,
                IsAlive = true,
                IsSelf = e == seat
            });
        }

        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = bridgeVersion,
                GameId = "game-r14",
                LoadId = "load-r14",
                SandboxFrame = 1200,
                Turn = 180,
                WorldWidth = WorldWidth,
                WorldHeight = WorldHeight,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = $"Empire{seat}",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                OwnFame = 5000f,
                OwnFameExact = 5000m,
                OwnFameRank = 0,
                KnownFameStandings = standings
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 3,
                CurrentFactionName = "Civilization_Era3_Venetians",
                CurrentFactionLocalizedName = "Venetians",
                AffinityOrientation = "Merchant",
                EraStarsEarned = 9,
                EraStarsRequired = 7
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 4200f,
                MoneyStockExact = 4200m,
                MoneyNet = 180f,
                MoneyNetExact = 180m,
                InfluenceStock = 1600f,
                InfluenceStockExact = 1600m,
                InfluenceNet = 95f,
                InfluenceNetExact = 95m,
                ResearchNet = 420f,
                CityCap = 5,
                CityCountingTowardCap = 3,
                TotalPopulationAndUnitsExact = 54m,
                TotalUnitsCountExact = 12m
            },
            Map = new MapVisionState
            {
                TotalWorldTiles = WorldWidth * WorldHeight,
                ExploredTileCount = 1400,
                VisibleTileCount = 410,
                ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new() { TerritoryIndex = 1, Name = "CoreOne", OwnerEmpireIndex = seat, SettlementStatus = "City" },
                    new() { TerritoryIndex = 2, Name = "CoreTwo", OwnerEmpireIndex = seat, SettlementStatus = "City" },
                    new() { TerritoryIndex = 3, Name = "FrontierWild", OwnerEmpireIndex = -1, SettlementStatus = "None" }
                },
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new() { TileIndex = 10 * WorldWidth + 10, Column = 10, Row = 10, TerritoryIndex = 1, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie" },
                    new() { TileIndex = 10 * WorldWidth + 11, Column = 11, Row = 10, TerritoryIndex = 2, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie" },
                    new() { TileIndex = 10 * WorldWidth + 12, Column = 12, Row = 10, TerritoryIndex = 3, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie" }
                }
            },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = seat,
                ExpansionActive = false
            }
        };

        for (int c = 0; c < 3; c++)
        {
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = (ulong)(1001 + c),
                Name = $"Settlement_City_{c}",
                Status = "City",
                IsCapital = c == 0,
                IsAbleToProduce = true,
                Column = 10 + c * 4,
                Row = 10 + c,
                TileIndex = (10 + c) * WorldWidth + (10 + c * 4),
                MainTerritoryIndex = 1 + c,
                AttachedTerritoryIndices = new List<int> { 1 + c },
                Population = 14,
                PopulationLimit = 16,
                StabilityCurrent = 86f,
                StabilityTarget = 88f,
                Yields = new FimsDto { Food = 48f, Industry = 64f, Money = 52f, Science = 44f }
            });
        }

        for (int a = 0; a < 4; a++)
        {
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = (ulong)(2001 + a),
                OwnerEmpireIndex = seat,
                Name = $"Legion_{a}",
                Column = 14 + a,
                Row = 12,
                TileIndex = 12 * WorldWidth + (14 + a),
                TerritoryIndex = 1,
                CombatStrength = 42f,
                CombatStrengthExact = 42m,
                HealthRatio = 1f,
                MovementSpeed = 4f,
                IsLocked = false,
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = (ulong)(2501 + a),
                        DefinitionName = "Unit_Era3_Knight",
                        LocalizedName = "Knight",
                        HealthRatio = 1f,
                        MovementRatio = 1f,
                        LandSpeed = 4f
                    }
                }
            });
        }

        int otherSeat = (seat + 1) % 4;
        for (int f = 0; f < 3; f++)
        {
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = (ulong)(3001 + f),
                OwnerEmpireIndex = otherSeat,
                Column = 22 + f,
                Row = 12,
                TileIndex = 12 * WorldWidth + (22 + f),
                TerritoryIndex = 3,
                CombatStrength = 35f,
                CombatStrengthExact = 35m,
                HealthRatio = 1f,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = (ulong)(3501 + f), DefinitionName = "Unit_Era3_Pikeman", LocalizedName = "Pikeman", HealthRatio = 1f }
                }
            });
        }

        var otherEmpires = Enumerable.Range(1, 3).Select(d => (seat + d) % 4).ToList();
        for (int p = 0; p < Math.Min(partnerOfferCounts.Length, otherEmpires.Count); p++)
        {
            int partner = otherEmpires[p];
            int offerCount = partnerOfferCounts[p];
            var offers = new List<TradedResourceOfferDto>(offerCount);
            for (int r = 0; r < offerCount; r++)
            {
                offers.Add(new TradedResourceOfferDto
                {
                    ResourceType = $"Resource{10 + r}",
                    ResourceName = $"Luxury{10 + r}",
                    LocalizedName = $"LuxuryItem{r}",
                    AvailableCount = 2,
                    PurchasedCount = r == 0 ? 1 : 0,
                    AffordableCount = 2,
                    MoneyCost = 45f + r * 5f,
                    MoneyCostExact = 45m + r * 5m,
                    IncreaseTradeFailures = "None",
                    DecreaseTradeFailures = "None"
                });
            }

            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = partner,
                OtherEmpireName = $"Empire{partner}",
                OtherFactionName = "Civilization_Era3_Venetians",
                OtherEraIndex = 3,
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "Peace",
                IsAtWar = false,
                ExternalTrade = new TradePartnerStateDto
                {
                    RoadStatus = "Open",
                    TradeFailureFlags = "None",
                    IsLuxuryTradeAllowed = true,
                    IsStrategicTradeAllowed = true,
                    CurrentUpkeep = 12f,
                    CurrentUpkeepExact = 12m,
                    Offers = offers
                }
            });
        }

        return view;
    }

    private static EmpireCompleteHumanView BuildRenameHeavyView(int seat, int extraUnits)
    {
        var view = BuildSymmetricTurnView(seat: seat, bridgeVersion: "0.6.20", partnerOfferCounts: Array.Empty<int>());
        view.UnavailableSections = new List<string>();
        view.Settlements.RemoveRange(1, view.Settlements.Count - 1);
        view.Settlements[0].SettlementGuid = 1001UL;
        view.Settlements[0].Status = "City";
        view.Settlements[0].Name = "Babylon";

        var army = new ArmyCompleteState
        {
            ArmyGuid = 2001UL,
            OwnerEmpireIndex = seat,
            Name = "First Legion",
            Column = 10,
            Row = 10,
            TileIndex = 10 * WorldWidth + 10,
            Units = new List<UnitCompleteState>
            {
                new() { UnitGuid = 3001UL, DefinitionName = "Unit_Era3_Knight", LocalizedName = "Knight", HealthRatio = 1f, MovementRatio = 1f, LandSpeed = 4f }
            }
        };
        for (int i = 0; i < extraUnits; i++)
        {
            army.Units.Add(new UnitCompleteState
            {
                UnitGuid = (ulong)(3100 + i),
                DefinitionName = "Unit_Era3_Pikeman",
                LocalizedName = "Pikeman",
                HealthRatio = 1f,
                MovementRatio = 1f,
                LandSpeed = 4f
            });
        }
        view.Military.OwnArmies = new List<ArmyCompleteState> { army };

        view.Military.OwnSquadrons = new List<SquadronCompleteState>
        {
            new()
            {
                SquadronGuid = 4001UL,
                OwnerEmpireIndex = seat,
                Name = "Wing Alpha",
                OwnRosterVerified = true,
                UnitCount = 1,
                TileIndex = 10 * WorldWidth + 10,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 3002UL, DefinitionName = "Unit_Era6_Fighter", LocalizedName = "Fighter", HealthRatio = 1f }
                }
            }
        };

        view.Religion.StateReligionIndex = 0;
        view.Religion.StateReligionName = "Polytheism";
        view.Religion.KnownReligions = new List<ReligionSummaryDto>
        {
            new()
            {
                ReligionIndex = 0,
                Name = "Polytheism",
                LeaderEmpireIndex = seat,
                FounderEmpireIndex = seat,
                Tier = 1,
                FollowersCount = 20,
                ReligionStatus = "Active"
            }
        };

        var choices = new List<EntityRenameChoiceDto>
        {
            new() { Kind = "city", EntityGuid = 1001UL, OwnerEmpireIndex = seat },
            new() { Kind = "army", EntityGuid = 2001UL, OwnerEmpireIndex = seat },
            new() { Kind = "unit", EntityGuid = 3001UL, OwnerEmpireIndex = seat },
            new() { Kind = "unit", EntityGuid = 3002UL, OwnerEmpireIndex = seat },
            new() { Kind = "squadron", EntityGuid = 4001UL, OwnerEmpireIndex = seat },
            new() { Kind = "religion", EntityGuid = 5001UL, OwnerEmpireIndex = seat, ReligionIndex = 0 }
        };
        for (int i = 0; i < extraUnits; i++)
            choices.Add(new EntityRenameChoiceDto { Kind = "unit", EntityGuid = (ulong)(3100 + i), OwnerEmpireIndex = seat });
        view.RenameChoices = choices;
        return view;
    }

    private static string ExtractLayer1Section(string prompt)
    {
        int end = prompt.IndexOf("---", StringComparison.Ordinal);
        return end > 0 ? prompt[..end].TrimEnd() : prompt;
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0, idx = 0;
        while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += needle.Length;
        }
        return count;
    }
}
