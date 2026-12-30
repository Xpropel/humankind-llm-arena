using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-12 tests covering:
/// - 54/54 TurnToolCatalog reachability across ActionAvailabilityEvaluator, FixedAlwaysAvailableTools,
///   and ITurnToolHandler.HandledTools (plus terminal end_turn).
/// - Fail-closed unknown dynamic tool guards (UnregisteredDynamicTool, ValidateOfferedCalls, no default=>true).
/// - Live RefreshHighCapacityExclusionReasons wiring for EvaluateToolAvailabilityForPolicy (use_affinity / research_queue).
/// - Zero hardcoded Era 0 lockouts when live-unlocked data is present + SR-12 file hygiene.
/// </summary>
public static class SR12PromptSchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR12-1: All 54 registered tools are reachable across availability evaluator and handlers with zero gaps", () =>
        {
            Assert(TurnToolCatalog.AllSpecs.Count == 54,
                $"Expected 54 registered tools in TurnToolCatalog.AllSpecs, got {TurnToolCatalog.AllSpecs.Count}.");

            var fixedField = typeof(ActionAvailabilityEvaluator).GetField(
                "FixedAlwaysAvailableTools", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(fixedField != null, "FixedAlwaysAvailableTools field missing on ActionAvailabilityEvaluator.");
            var fixedTools = (HashSet<string>)fixedField!.GetValue(null)!;
            var zoneA = TurnToolCatalog.AllSpecs.Values.Where(s => s.IsFixedPanelTool).Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var zoneB = TurnToolCatalog.AllSpecs.Values.Where(s => !s.IsFixedPanelTool).Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Assert(fixedTools.SetEquals(zoneA) && zoneA.Count == 12 && zoneB.Count == 42,
                $"FixedAlwaysAvailableTools mismatch: fixed={fixedTools.Count}, zoneA={zoneA.Count}, zoneB={zoneB.Count}.");

            var handlerMap = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ITurnToolHandler[] handlers =
            {
                new InspectionAndMetaToolHandler(),
                new EditableQueueToolHandler(),
                new SimulationOrderToolHandler()
            };
            foreach (var h in handlers)
                foreach (string name in h.HandledTools)
                    handlerMap.Add(name);

            foreach (string name in TurnToolCatalog.AllSpecs.Keys)
            {
                if (name == "end_turn")
                    continue;
                Assert(handlerMap.Contains(name), $"Tool `{name}` has no registered ITurnToolHandler.");
            }

            var view = BuildBaseView();
            foreach (string fixedName in zoneA)
            {
                var (avail, reason) = ActionAvailabilityEvaluator.EvaluateToolAvailability(fixedName, view);
                Assert(avail && reason == "FixedTool",
                    $"Fixed Zone A tool `{fixedName}` must always be available (got {avail}, {reason}).");
            }
            foreach (string dynName in zoneB)
            {
                var (_, reason) = ActionAvailabilityEvaluator.EvaluateToolAvailability(dynName, view);
                Assert(reason != "UnregisteredDynamicTool",
                    $"Zone B tool `{dynName}` fell through to default UnregisteredDynamicTool.");
            }

            Assert(PromptBudgetPolicy.HighCapacity1M70.ResolveToolAvailabilityLimits().MaxItems >= 54,
                "HighCapacity1M70 tool availability summary cap must fit all 54 tools unclipped.");
        });

        run("SR12-2: Unknown dynamic tools fail closed in ActionAvailabilityEvaluator and ValidateOfferedCalls", () =>
        {
            var view = BuildBaseView();
            foreach (string? bad in new string?[] { null, "", "   ", "cheat_add_gold", "order_spawn_unit", "  view_panel  " })
            {
                var (avail, reason) = ActionAvailabilityEvaluator.EvaluateToolAvailability(bad!, view);
                Assert(!avail && reason == "UnregisteredDynamicTool",
                    $"Unknown tool `{bad}` must fail closed as UnregisteredDynamicTool (got {avail}, {reason}).");
            }
            var (aliasAvail, aliasReason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("army_action", view);
            Assert(!aliasAvail, $"Legacy alias army_action must fail closed when no unlocked army exists (got {aliasAvail}, {aliasReason}).");

            var offered = new[] { "view_panel", "end_turn" };
            var calls = new[]
            {
                new LlmToolCall { Id = "c1", Name = "cheat_add_gold", ArgumentsJson = "{}" }
            };
            string? err = EmpireTurnToolSession.ValidateOfferedCalls(calls, offered, out _, out _);
            Assert(err != null && err.Contains("InvalidToolBatch", StringComparison.Ordinal),
                $"ValidateOfferedCalls must reject unoffered/unknown tools, got: {err}");

            var paddedCalls = new[]
            {
                new LlmToolCall { Id = "c2", Name = " view_panel ", ArgumentsJson = "{\"tab\":\"overview\"}" }
            };
            string? padErr = EmpireTurnToolSession.ValidateOfferedCalls(paddedCalls, offered, out _, out _);
            Assert(padErr != null && padErr.Contains("InvalidToolBatch", StringComparison.Ordinal),
                $"ValidateOfferedCalls must reject whitespace-padded tool names, got: {padErr}");

            string root = FindRepoRoot();
            string aaeSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/ActionAvailabilityEvaluator.cs"));
            Assert(!Regex.IsMatch(aaeSrc, @"default\s*:\s*return\s+\(\s*true") &&
                   aaeSrc.Contains("\"UnregisteredDynamicTool\"", StringComparison.Ordinal),
                "ActionAvailabilityEvaluator.cs must keep fail-closed default branch.");
        });

        run("SR12-3: RefreshHighCapacityExclusionReasons unclips use_affinity and research_queue reasons without re-mounting", () =>
        {
            var view = BuildBaseView();
            view.EraAndCulture.CurrentEraIndex = 3;
            view.EraAndCulture.AffinityOrientation = "Scientist";
            for (ulong cityId = 10UL; cityId <= 13UL; cityId++)
            {
                view.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = cityId,
                    Name = $"City{cityId}",
                    Status = "City"
                });
            }
            view.EraAndCulture.AffinityTargets = new AffinityChoiceSet
            {
                ViewerEmpireIndex = view.Meta.EmpireIndex,
                Turn = view.Meta.Turn,
                SandboxFrame = view.Meta.SandboxFrame,
                Ability = AffinityChoices.Scientist,
                Targets = new List<AffinityChoice>
                {
                    new() { TargetId = 10UL, FailureFlags = "ReasonAlpha" },
                    new() { TargetId = 11UL, FailureFlags = "ReasonBeta" },
                    new() { TargetId = 12UL, FailureFlags = "ReasonGamma" },
                    new() { TargetId = 13UL, FailureFlags = "ReasonDelta" }
                }
            };
            var techView = BuildBaseView();
            techView.Meta.BridgeVersion = "0.6.16";
            techView.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new()
                {
                    DefinitionName = "Tech_Future",
                    State = "LockedByTechnology",
                    IsPrerequisiteLocked = true,
                    UnsatisfiedPrerequisites = new List<string> { "PrereqOne", "PrereqTwo", "PrereqThree" }
                }
            };

            var legacyAff = ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity", view);
            var legacyRes = ActionAvailabilityEvaluator.EvaluateToolAvailability("research_queue", techView);
            Assert(!legacyAff.IsAvailable && !legacyAff.Reason.Contains("ReasonDelta", StringComparison.Ordinal),
                $"Legacy path should stay clipped at 3 affinity reasons: {legacyAff.Reason}");
            Assert(!legacyRes.IsAvailable && !legacyRes.Reason.Contains("PrereqThree", StringComparison.Ordinal),
                $"Legacy path should stay clipped at 2 tech prereqs: {legacyRes.Reason}");

            var palette = new DynamicToolPaletteSnapshot
            {
                ExcludedToolsWithReason = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["use_affinity"] = legacyAff.Reason
                }
            };
            var techPalette = new DynamicToolPaletteSnapshot
            {
                ExcludedToolsWithReason = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["research_queue"] = legacyRes.Reason
                }
            };
            EmpireTurnToolSession.RefreshHighCapacityExclusionReasons(palette, view, PromptBudgetPolicy.Legacy80K);
            EmpireTurnToolSession.RefreshHighCapacityExclusionReasons(techPalette, techView, PromptBudgetPolicy.Legacy80K);
            Assert(!palette.ExcludedToolsWithReason["use_affinity"].Contains("ReasonDelta", StringComparison.Ordinal) &&
                   !techPalette.ExcludedToolsWithReason["research_queue"].Contains("PrereqThree", StringComparison.Ordinal),
                "Legacy80K policy must not alter clipped exclusion reasons.");

            EmpireTurnToolSession.RefreshHighCapacityExclusionReasons(palette, view, PromptBudgetPolicy.HighCapacity1M70);
            EmpireTurnToolSession.RefreshHighCapacityExclusionReasons(techPalette, techView, PromptBudgetPolicy.HighCapacity1M70);
            Assert(palette.ActiveToolNames.Count == 0 && techPalette.ActiveToolNames.Count == 0 &&
                   palette.ExcludedToolsWithReason["use_affinity"].Contains("ReasonDelta", StringComparison.Ordinal) &&
                   techPalette.ExcludedToolsWithReason["research_queue"].Contains("PrereqThree", StringComparison.Ordinal),
                $"HighCapacity1M70 must unclip both reasons without mounting tools: aff={palette.ExcludedToolsWithReason["use_affinity"]}; res={techPalette.ExcludedToolsWithReason["research_queue"]}");

            palette.ExcludedToolsWithReason["use_affinity"] = "ConsumedOnceThisTurn";
            EmpireTurnToolSession.RefreshHighCapacityExclusionReasons(palette, view, PromptBudgetPolicy.HighCapacity1M70);
            Assert(palette.ExcludedToolsWithReason["use_affinity"] == "ConsumedOnceThisTurn",
                "ConsumedOnceThisTurn must never be overwritten.");
        });

        run("SR12-4: Era 0 does not hard-block research_queue when Available tech exists, and SR-12 files pass hygiene", () =>
        {
            var view = BuildBaseView();
            view.EraAndCulture.CurrentEraIndex = 0;
            view.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new() { DefinitionName = "Tech_Neolithic_Test", State = "Available", IsInQueue = false }
            };
            var (resAvail, _) = ActionAvailabilityEvaluator.EvaluateToolAvailability("research_queue", view);
            Assert(resAvail, "research_queue must remain reachable in Era 0 when an Available technology is listed.");

            string root = FindRepoRoot();
            foreach (var (rel, cap) in new[]
            {
                ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.Palette.cs", 970),
                ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs", 970),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.cs", 970),
                ("src/HumankindArena.Orchestrator/Tests/SR12PromptSchemaTests.cs", 1000)
            })
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                Assert(!raw.Contains((byte)'\r'), $"{rel} must use pure LF line endings.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (cap {cap}).");
            }
        });

        run("SR12-5: Diplomacy, consulate, surrender, and congress schemas note empty/inactive live state idempotently", () =>
        {
            var view = BuildBaseView();
            view.Diplomacy.ExpansionActive = false;

            var dipDef = System.Text.Json.JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs["diplomacy"].OpenAiDefinition)!.AsObject();
            var dipParams = System.Text.Json.JsonSerializer.SerializeToNode(dipDef["function"]!["parameters"])!.AsObject();
            DynamicActionSchemaPersonalizer.Enrich("diplomacy", dipParams, view);
            DynamicActionSchemaPersonalizer.Enrich("diplomacy", dipParams, view);
            string dipDesc = dipParams["properties"]!["action"]!["description"]!.GetValue<string>();
            Assert(dipDesc.Contains("No live-legal actions currently advertised", StringComparison.Ordinal) &&
                   dipDesc.Split(" Live note:").Length == 2,
                $"EnrichDiplomacy empty live note failed: {dipDesc}");

            var conDef = System.Text.Json.JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs["consulate_action"].OpenAiDefinition)!.AsObject();
            var conParams = System.Text.Json.JsonSerializer.SerializeToNode(conDef["function"]!["parameters"])!.AsObject();
            DynamicActionSchemaPersonalizer.Enrich("consulate_action", conParams, view);
            Assert(conParams["properties"]!["op"]!["enum"] == null &&
                   conParams["properties"]!["op"]!["description"]!.GetValue<string>().Contains("Unavailable while DiplomacyExpansionActive != true", StringComparison.Ordinal),
                "EnrichConsulateAction must strip op.enum and mark unavailable when ExpansionActive != true.");

            var surDef = System.Text.Json.JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs["surrender_terms"].OpenAiDefinition)!.AsObject();
            var surParams = System.Text.Json.JsonSerializer.SerializeToNode(surDef["function"]!["parameters"])!.AsObject();
            DynamicActionSchemaPersonalizer.Enrich("surrender_terms", surParams, view);
            DynamicActionSchemaPersonalizer.Enrich("surrender_terms", surParams, view);
            string surDesc = surParams["properties"]!["op"]!["description"]!.GetValue<string>();
            Assert(surDesc.Contains("No surrender negotiation options", StringComparison.Ordinal) &&
                   surDesc.Split(" Live note:").Length == 2,
                $"EnrichSurrenderTerms empty live note failed: {surDesc}");

            view.Diplomacy.ExpansionActive = true;
            var congDef = System.Text.Json.JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs["congress_action"].OpenAiDefinition)!.AsObject();
            var congParams = System.Text.Json.JsonSerializer.SerializeToNode(congDef["function"]!["parameters"])!.AsObject();
            DynamicActionSchemaPersonalizer.Enrich("congress_action", congParams, view);
            DynamicActionSchemaPersonalizer.Enrich("congress_action", congParams, view);
            string congDesc = congParams["properties"]!["op"]!["description"]!.GetValue<string>();
            Assert(congDesc.Contains("No live congress actions currently available", StringComparison.Ordinal) &&
                   congDesc.Split(" Live note:").Length == 2,
                $"EnrichCongressAction empty live note failed: {congDesc}");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView() => new EmpireCompleteHumanView
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0,
            Turn = 20,
            SandboxFrame = 200,
            WorldWidth = 20,
            WorldHeight = 10,
            IsAlive = true,
            LoadId = "sr12-test-load",
            BridgeVersion = "0.6.20",
            NumberOfMajorEmpires = 4
        },
        EraAndCulture = new EraAndCultureState { CurrentEraIndex = 1, CurrentFactionName = "TestFaction" },
        Economy = new EconomyAndResourcesState(),
        Military = new MilitaryCompleteState(),
        Diplomacy = new DiplomacyCompleteState(),
        Technology = new TechnologyCompleteState(),
        CultureAndCivics = new CultureAndCivicsState(),
        WondersAndProjects = new WondersAndProjectsState(),
        Religion = new ReligionCompleteState(),
        EventsAndNotifications = new EventsAndNotificationsState(),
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
