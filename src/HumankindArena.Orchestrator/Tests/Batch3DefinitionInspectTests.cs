using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Batch 3 (P1) regression suite part 1 (Tests #151-#157): the 12th Zone A read-only
/// <c>inspect_definition</c> tool. Everything here is deterministic and offline - the Bridge plugin is never
/// loaded (engine EffectMapper calls cannot run in a unit test), so the suite locks down the static tool
/// schema / registration, the fail-closed Contracts DTO surface + canonical reason vocabulary, the
/// Orchestrator formatter (failure mapping, truncation banners, read-only statements, viewer-context gating)
/// and the source-level red lines (no EffectMapper in the synchronous extraction path, explicit viewer index
/// only, no banned E0/cursor UI snapshots). Code scans are comment-aware.
/// </summary>
public static partial class ArchitectureUnitTests
{
    private static void RunBatch3DefinitionInspectTests(Action<string, Action> Run)
    {
        RunCivicInspectionLabelTests(Run);
        RunCulturalWonderLookupTests(Run);
        RunReligionLookupTests(Run);
        RunDefinitionTimeout277Tests(Run);
        Run("151. Batch3 inspect_definition: 12th Zone A Static Schema (Shared Enum/Required/Optionals), 4-Empire Byte Parity, System-Prompt/Catalog/Handler/Parallel-Safe Registration & Manual 06 Consistency", () =>
        {
            // (a) The tool is Zone A fixed, static schema, read-only: computed from the live catalog (never a
            //     hard-coded JSON literal), so a schema drift is caught even if the text matches.
            Assert(TurnToolCatalog.AllSpecs.TryGetValue("inspect_definition", out var spec),
                "TurnToolCatalog must expose the Batch 3 `inspect_definition` spec.");
            Assert(spec!.IsFixedPanelTool, "inspect_definition must be a Zone A fixed tool.");
            Assert(spec.Cardinality == ToolCardinalityKind.ReadOnlyInspection,
                $"inspect_definition cardinality must be ReadOnlyInspection (got {spec.Cardinality}).");
            Assert(spec.MaxCallsPerTurn == 12, $"inspect_definition max calls/turn must be 12 (got {spec.MaxCallsPerTurn}).");
            Assert(spec.ShortDescription.Contains("read-only", StringComparison.OrdinalIgnoreCase),
                "inspect_definition description must state read-only.");
            Assert(spec.ShortDescription.Contains("Does NOT issue orders", StringComparison.Ordinal),
                "inspect_definition description must state that it never issues orders.");

            var parameters = JsonSerializer.SerializeToElement(spec.OpenAiDefinition)
                .GetProperty("function").GetProperty("parameters");
            var properties = parameters.GetProperty("properties");
            var required = parameters.GetProperty("required");
            Assert(required.GetArrayLength() == 2 &&
                   required[0].GetString() == "definitionType" && required[1].GetString() == "definitionName",
                "inspect_definition `required` must be exactly [definitionType, definitionName] (no state-dependent required fields).");

            var enumValues = properties.GetProperty("definitionType").GetProperty("enum")
                .EnumerateArray().Select(e => e.GetString()).ToList();
            Assert(enumValues.SequenceEqual(DefinitionInspectionCodes.SupportedDefinitionTypes),
                "definitionType enum must equal DefinitionInspectionCodes.SupportedDefinitionTypes in stable order (got: " +
                string.Join(",", enumValues) + ").");
            foreach (string optionalParameter in new[]
                     {
                         "choiceName", "contextCityId", "contextTileIndex", "contextArmyId", "durationTurns", "maxLines"
                     })
            {
                Assert(properties.TryGetProperty(optionalParameter, out _),
                    $"inspect_definition schema must expose optional `{optionalParameter}`.");
                Assert(!required.EnumerateArray().Any(r => r.GetString() == optionalParameter),
                    $"`{optionalParameter}` must stay optional (static schema, no per-state required drift).");
                Assert(spec.ParameterNames.Contains(optionalParameter),
                    $"ToolSpec parameter list must expose `{optionalParameter}`.");
            }
            Assert(properties.GetProperty("definitionName").GetProperty("type").GetString() == "string" &&
                   properties.GetProperty("maxLines").GetProperty("type").GetString() == "integer",
                "inspect_definition parameter types must stay static (definitionName:string, maxLines:integer).");

            // (b) Four-empire byte-identical schema: every empire receives EXACTLY the same serialized definition.
            string? baselineInspectJson = null;
            for (int empire = 0; empire < 4; empire++)
            {
                var palette = TurnToolCatalog.EvaluateDynamicPalette(Batch2BaseView(empire),
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                Assert(palette.ActiveToolNames.Contains("inspect_definition"),
                    $"E{empire}: inspect_definition must be mounted in every fixed palette (fixed tools are never pruned).");
                string toolJson = palette.OpenAiTools.Select(Batch2Serialize)
                    .First(json => json.Contains("\"name\":\"inspect_definition\"", StringComparison.Ordinal));
                baselineInspectJson ??= toolJson;
                Assert(toolJson == baselineInspectJson,
                    $"E{empire}: inspect_definition schema must be byte-identical across the four empires.");
                Assert(!palette.ExcludedToolsWithReason.ContainsKey("inspect_definition"),
                    $"E{empire}: a fixed Zone A tool must never be excluded by the dynamic availability evaluator.");
            }

            // (c) Registration consistency: catalog + handler + parallel-safe set + live markdown summary.
            Assert(TurnToolCatalog.AllSpecs.Count == 54,
                $"The full catalog must expose exactly 54 tools (got {TurnToolCatalog.AllSpecs.Count}).");
            int fixedToolCount = TurnToolCatalog.AllSpecs.Values.Count(s => s.IsFixedPanelTool);
            Assert(fixedToolCount == 12, $"The Zone A fixed set must contain exactly 12 tools (got {fixedToolCount}).");
            Assert(new InspectionAndMetaToolHandler().HandledTools.Contains("inspect_definition"),
                "InspectionAndMetaToolHandler must own the inspect_definition case.");
            Assert(EmpireTurnToolSession.ParallelSafeReadOnlyTools.Contains("inspect_definition"),
                "inspect_definition is a pure read-only inspection and must be parallel-safe.");
            Batch2AssertContains(TurnToolCatalog.FormatLiveCatalogMarkdownSummary(),
                "| Zone A (Fixed) | `inspect_definition` |",
                "The live catalog markdown summary must list inspect_definition in Zone A.");

            // (d) System prompt + manual 06 must agree with the 12-tool Zone A set.
            string systemPrompt = LlmResponseParser.BuildToolCallingSystemPrompt(0, "Babylonians", 600, 4);
            Batch2AssertContains(systemPrompt, "Zone A — 12 Fixed", "the system prompt must declare the 12 fixed tools");
            Batch2AssertContains(systemPrompt, "`inspect_definition(definitionType", "the system prompt must document inspect_definition parameters");
            Batch2AssertContains(systemPrompt, "READ-ONLY exact engine definition card", "the system prompt must label inspect_definition read-only");
            Batch2AssertContains(systemPrompt, "no foreign/fogged instances", "the system prompt must state the no-instance / no-foreign-data boundary");
            string manual06 = File.ReadAllText(Path.Combine(Batch2RepoRoot, "manuals", "06_action_tools_and_protocol_reference.md"));
            Batch2AssertContains(manual06, "Zone A — 12 Fixed", "manual 06 must document the 12 fixed Zone A tools");
            Batch2AssertContains(manual06, "`inspect_definition(definitionType, definitionName", "manual 06 must document inspect_definition");
        });

        Run("152. Batch3 inspect_definition DTO Contract: Fail-Closed Defaults, JSON Round-Trip (No Dynamic Fields), Canonical Reason Vocabulary & definitionType Normalization", () =>
        {
            // (a) Fail-closed defaults: nothing is fabricated before the engine proves a card.
            var dto = new DefinitionInspectionDto();
            Assert(!dto.Succeeded && dto.FailureReason.Length == 0 && dto.Message.Length == 0,
                "DefinitionInspectionDto must default Succeeded=false with empty reason/message.");
            Assert(dto.Source.Length == 0 && !dto.CacheHit && dto.CacheStatus.Length == 0,
                "DefinitionInspectionDto must default unknown provenance (empty Source/CacheStatus, CacheHit=false).");
            Assert(dto.DefinitionType.Length == 0 && dto.DefinitionName.Length == 0 && dto.ChoiceName.Length == 0 &&
                   dto.LocalizedName.Length == 0,
                "DefinitionInspectionDto must default all echoed names to empty.");
            Assert(dto.ViewerEmpireIndex == -1 && dto.Turn == -1 && dto.GameId.Length == 0,
                "DefinitionInspectionDto must default viewer/turn/game to unknown sentinels.");
            Assert(dto.Groups.Count == 0 && dto.Requirements.Count == 0 && dto.Warnings.Count == 0,
                "DefinitionInspectionDto must default all lists empty (no fabricated effect lines).");
            Assert(!dto.Truncated && dto.MaxLinesApplied == null && dto.TotalLineCount == null && dto.ElapsedMs == null,
                "The bridge has no display cap. Untimed responses have no counts.");

            var group = new DefinitionEffectGroupDto();
            Assert(group.Context.Length == 0 && group.Label.Length == 0 && group.EngineSource.Length == 0 &&
                   group.SimpleEffectLines.Count == 0 && group.EffectLines.Count == 0 &&
                   group.CostModifierLines.Count == 0 && group.Requirements.Count == 0 && group.Notes.Count == 0 &&
                   group.TotalLines == null,
                "Missing effect groups have empty lists and unknown line counts.");

            var request = new DefinitionInspectionRequestDto();
            Assert(request.DefinitionType.Length == 0 && request.DefinitionName.Length == 0 && request.ChoiceName.Length == 0 &&
                   request.ContextCityId.Length == 0 && request.ContextTileIndex == -1 && request.ContextArmyId.Length == 0 &&
                   request.DurationTurns == null && request.MaxLines == null,
                "Unset duration and display budget must stay null. Viewer identity is path-only.");

            // (b) JSON round-trip: property names are stable, no dynamic/type-specific members appear.
            var populated = new DefinitionInspectionDto
            {
                Succeeded = true,
                FailureReason = string.Empty,
                Source = DefinitionInspectionCodes.SourceEngine,
                CacheHit = true,
                CacheStatus = "Hit",
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeConstructible,
                DefinitionName = "Extension_FarmersQuarter",
                ViewerEmpireIndex = 2,
                Turn = 42,
                MaxLinesApplied = 200,
                TotalLineCount = 3,
                Groups = { new DefinitionEffectGroupDto { Context = "Definition", EngineSource = "GetConstructibleEffects(def, Zero)", SimpleEffectLines = { "+1 Food" } } }
            };
            string json = JsonSerializer.Serialize(populated);
            var roundTripped = JsonSerializer.Deserialize<DefinitionInspectionDto>(json);
            Assert(roundTripped != null && roundTripped.Succeeded && roundTripped.CacheHit &&
                   roundTripped.ViewerEmpireIndex == 2 && roundTripped.Groups.Count == 1 &&
                   roundTripped.Groups[0].SimpleEffectLines.SequenceEqual(new[] { "+1 Food" }),
                "DefinitionInspectionDto JSON round-trip must preserve success/provenance/groups.");
            Assert(json.Contains("\"Groups\"", StringComparison.Ordinal) &&
                   json.Contains("\"MaxLinesApplied\"", StringComparison.Ordinal),
                "DefinitionInspectionDto JSON property names are part of the Bridge contract and must stay stable.");
            Assert(!json.Contains("unavailableReason", StringComparison.OrdinalIgnoreCase),
                "The legacy Batch 2 `UnavailableReason` field must not exist on the Batch 3 DTO (canonical field is `failureReason`).");

            // (c) Canonical reason codes: the formatter/handler vocabulary must never drift from Contracts.
            Assert(DefinitionInspectionCodes.AllFailureReasons.Count == 14,
                $"Expected 14 canonical inspect failure reasons (got {DefinitionInspectionCodes.AllFailureReasons.Count}).");
            Assert(DefinitionInspectionCodes.AllFailureReasons.All(DefinitionInspectionCodes.IsKnownFailureReason),
                "Every canonical failure reason must be recognized by IsKnownFailureReason.");
            Assert(!DefinitionInspectionCodes.IsKnownFailureReason(string.Empty) &&
                   !DefinitionInspectionCodes.IsKnownFailureReason("SomethingMadeUp"),
                "Empty/unknown failure reasons must be rejected (fail-closed vocabulary).");
            foreach (string reason in DefinitionInspectionCodes.AllFailureReasons)
            {
                Assert(reason.Length > 0 && reason.All(ch => char.IsLetterOrDigit(ch)),
                    $"Canonical reason code `{reason}` must be a non-empty alphanumeric identifier (stable tool vocabulary).");
            }
            foreach (string code in new[]
                     {
                         DefinitionInspectionCodes.FailureReasonUnknownDefinitionType,
                         DefinitionInspectionCodes.FailureReasonDefinitionNotFound,
                         DefinitionInspectionCodes.FailureReasonChoiceNotFound,
                         DefinitionInspectionCodes.FailureReasonContextNotOwned,
                         DefinitionInspectionCodes.FailureReasonSandboxUnavailable,
                         DefinitionInspectionCodes.FailureReasonTimedOut,
                         DefinitionInspectionCodes.FailureReasonEngineEvaluationFailed
                     })
                Assert(code.Length > 0, "Canonical reason codes must be non-empty.");

            // (d) definitionType normalization is case-insensitive + trims + legacy trait aliases.
            Assert(DefinitionInspectionCodes.NormalizeDefinitionType(" CONSTRUCTIBLE ") == DefinitionInspectionCodes.DefinitionTypeConstructible,
                "definitionType normalization must trim and lowercase-match canonical values.");
            foreach (string type in DefinitionInspectionCodes.SupportedDefinitionTypes)
                Assert(DefinitionInspectionCodes.NormalizeDefinitionType(type.ToUpperInvariant()) == type,
                    $"Canonical definitionType `{type}` must be case-insensitively accepted.");
            Assert(DefinitionInspectionCodes.NormalizeDefinitionType("legacyTrait") == DefinitionInspectionCodes.DefinitionTypeFactionTrait &&
                   DefinitionInspectionCodes.NormalizeDefinitionType("legacyFactionTrait") == DefinitionInspectionCodes.DefinitionTypeFactionTrait,
                "Legacy faction-trait spellings must normalize onto factionTrait (same events path).");
            Assert(DefinitionInspectionCodes.NormalizeDefinitionType("narrativeChoice").Length == 0 &&
                   DefinitionInspectionCodes.NormalizeDefinitionType("").Length == 0 &&
                   DefinitionInspectionCodes.NormalizeDefinitionType("   ").Length == 0,
                "Unknown/empty definition types must normalize to \"\" (fail-closed).");
            Assert(DefinitionInspectionCodes.IsSupportedDefinitionType("technology") &&
                   !DefinitionInspectionCodes.IsSupportedDefinitionType("narrativeChoice"),
                "IsSupportedDefinitionType must accept only the v1 matrix.");
        });

        Run("153. Batch3 inspect_definition Request Builder: Canonical Type/Name Mapping, Coordinates/Duration/Line Caps, Viewer-Own ContextCity Gate & Per-Parameter Fail-Closed Errors", () =>
        {
            var view = Batch2BaseView(0);
            ulong ownCityGuid = view.Settlements[0].SettlementGuid;

            // (a) Minimal valid request: only the two required parameters are used.
            var (minimal, minimalError, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                Batch3InspectArgs(("definitionType", "CONSTRUCTIBLE"), ("definitionName", "  Extension_FarmersQuarter  ")), view);
            Assert(minimalError == null && minimal != null,
                $"A minimal valid inspect_definition call must build a request (error: {minimalError}).");
            Assert(minimal!.DefinitionType == DefinitionInspectionCodes.DefinitionTypeConstructible &&
                   minimal.DefinitionName == "Extension_FarmersQuarter",
                "The request must carry the normalized type and trimmed DefinitionName.");
            Assert(minimal.ChoiceName.Length == 0 && minimal.ContextCityId.Length == 0 &&
                   minimal.ContextTileIndex == -1 && minimal.ContextArmyId.Length == 0 &&
                   minimal.DurationTurns == null && minimal.MaxLines == null,
                "Unspecified optional parameters must stay at their fail-closed sentinels.");

            // (b) Every optional parameter maps 1:1 into the Bridge DTO (no aliases invented client-side).
            var (full, fullError, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                Batch3InspectArgs(
                    ("definitionType", "civic"),
                    ("definitionName", "Civic_ArmyComposition"),
                    ("choiceName", "Conscription"),
                    ("contextCityId", ownCityGuid.ToString()),
                    ("contextTileIndex", "1161"),
                    ("contextArmyId", "501"),
                    ("durationTurns", "3"),
                    ("maxLines", "100")), view);
            Assert(fullError == null && full != null, $"A fully-specified request must build (error: {fullError}).");
            Assert(full!.DefinitionType == DefinitionInspectionCodes.DefinitionTypeCivic &&
                   full.DefinitionName == "Civic_ArmyComposition" &&
                   full.ChoiceName == "Conscription" &&
                   full.ContextCityId == ownCityGuid.ToString() &&
                   full.ContextTileIndex == 1161 &&
                   full.ContextArmyId == "501" &&
                   full.DurationTurns == 3 &&
                   full.MaxLines == 100,
                "All optional inspect_definition parameters must map into DefinitionInspectionRequestDto verbatim.");

            // (c) Fail-closed per-parameter errors (the model gets a concrete ERROR code + next step, never a silent default).
            void ExpectBuildError((DefinitionInspectionRequestDto? Request, string? Error, string ErrorCode) built,
                string expectedCode, string message)
            {
                Assert(built.Request == null, message + " (a failed build must NOT produce a request).");
                Assert(built.ErrorCode == expectedCode,
                    message + $" Expected ErrorCode=`{expectedCode}` but got `{built.ErrorCode}`.");
                Assert(!string.IsNullOrWhiteSpace(built.Error),
                    message + " (the rejected build must carry a concrete message / next step).");
            }

            ExpectBuildError(DefinitionInspectFormatter.BuildInspectionRequest(
                Batch3InspectArgs(("definitionName", "Extension_FarmersQuarter")), view),
                "MissingDefinitionType", "An omitted definitionType must fail with MissingDefinitionType.");
            ExpectBuildError(DefinitionInspectFormatter.BuildInspectionRequest(
                Batch3InspectArgs(("definitionType", "narrativeChoice"), ("definitionName", "X")), view),
                "InvalidDefinitionType", "An unsupported definitionType must fail with InvalidDefinitionType (schema enum is the contract).");
            ExpectBuildError(DefinitionInspectFormatter.BuildInspectionRequest(
                Batch3InspectArgs(("definitionType", "unit")), view),
                "MissingDefinitionName", "An omitted definitionName must fail with MissingDefinitionName.");

            // Viewer-context gating is enforced offline BEFORE any Bridge round-trip: foreign/unknown city GUIDs
            // are rejected (the same `ContextNotOwned` vocabulary the Bridge returns).
            var foreignView = Batch2BaseView(0);
            foreignView.Settlements.Clear();
            foreignView.Settlements.Add(new SettlementCompleteState { SettlementGuid = 9001UL, Name = "Foreign", Status = "City" });
            ExpectBuildError(DefinitionInspectFormatter.BuildInspectionRequest(
                Batch3InspectArgs(("definitionType", "constructible"), ("definitionName", "Extension_FarmersQuarter"),
                    ("contextCityId", ownCityGuid.ToString())), foreignView),
                "ContextNotOwned", "A contextCityId that is not one of the viewer's own settlements must fail offline with ContextNotOwned.");
            ExpectBuildError(DefinitionInspectFormatter.BuildInspectionRequest(
                Batch3InspectArgs(("definitionType", "constructible"), ("definitionName", "Extension_FarmersQuarter"),
                    ("contextCityId", "my-capital")), view),
                "InvalidCityId", "A non-numeric contextCityId must fail with InvalidCityId.");

            // Coordinates are validated against the live world size; a single negative or out-of-map tile is rejected.
            ExpectBuildError(DefinitionInspectFormatter.BuildInspectionRequest(
                Batch3InspectArgs(("definitionType", "constructible"), ("definitionName", "X"),
                    ("contextTileIndex", (view.Meta.WorldWidth * view.Meta.WorldHeight + 5).ToString())), view),
                "OutOfBounds", "contextTileIndex outside the map must fail with OutOfBounds.");
            ExpectBuildError(DefinitionInspectFormatter.BuildInspectionRequest(
                Batch3InspectArgs(("definitionType", "constructible"), ("definitionName", "X"), ("contextTileIndex", "-2")), view),
                "InvalidTileIndex", "A negative contextTileIndex must fail with InvalidTileIndex.");
            ExpectBuildError(DefinitionInspectFormatter.BuildInspectionRequest(
                Batch3InspectArgs(("definitionType", "status"), ("definitionName", "Status_X"), ("durationTurns", "0")), view),
                "InvalidDuration", "durationTurns < 1 must fail with InvalidDuration.");
            ExpectBuildError(DefinitionInspectFormatter.BuildInspectionRequest(
                Batch3InspectArgs(("definitionType", "unit"), ("definitionName", "Unit_X"), ("maxLines", "0")), view),
                "InvalidMaxLines", "maxLines=0 must fail with InvalidMaxLines.");
            ExpectBuildError(DefinitionInspectFormatter.BuildInspectionRequest(
                Batch3InspectArgs(("definitionType", "unit"), ("definitionName", "Unit_X"), ("maxLines", "501")), view),
                "InvalidMaxLines", "maxLines=501 must fail with InvalidMaxLines.");
            ExpectBuildError(DefinitionInspectFormatter.BuildInspectionRequest(
                Batch3InspectArgs(("definitionType", "unit"), ("definitionName", "Unit_X"), ("contextArmyId", "zero")), view),
                "InvalidArmyId", "A non-numeric contextArmyId must fail with InvalidArmyId.");
        });

        Run("154. Batch3 inspect_definition Formatter Success Rendering: Provenance/Group Split/Localized+Choice Echo, Degraded-Source Label, Group & Line Caps, Truncation Banner & Read-Only Statement", () =>
        {
            var view = Batch2BaseView(0);
            var dto = new DefinitionInspectionDto
            {
                Succeeded = true,
                Source = DefinitionInspectionCodes.SourceEngine,
                CacheHit = true,
                CacheStatus = "Hit",
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeConstructible,
                DefinitionName = "Extension_FarmersQuarter",
                LocalizedName = "Farmers Quarter",
                ViewerEmpireIndex = 2,
                Turn = 9,
                ElapsedMs = 42,
                TotalLineCount = 5,
                MaxLinesApplied = 200,
                Groups =
                {
                    new DefinitionEffectGroupDto
                    {
                        Context = "Definition",
                        Label = "Effects (descriptor)",
                        EngineSource = "GetConstructibleEffects(def, Zero)",
                        SimpleEffectLines = { "+1 Food per adjacent Farm" },
                        EffectLines = { "if Adjacent to River: +1 Food" },
                        CostModifierLines = { "-10% Industry cost" },
                        Requirements = { "Requires Technology_Era2_03" },
                        Notes = { "Descriptor-level evaluation only" },
                        TotalLines = 5
                    },
                    new DefinitionEffectGroupDto
                    {
                        Context = "ContextCity",
                        EngineSource = "GetConstructibleEffects(def, contextCity)",
                        SimpleEffectLines = { "+2 Industry in context city" }
                    }
                },
                Requirements = { "Unlock: Technology_Era2_03" },
                Warnings = { DefinitionInspectionCodes.WarningCodeDescriptorLevelOnly },
                Truncated = true
            };

            string rendered = DefinitionInspectFormatter.FormatResult(dto, view);
            Batch2AssertContains(rendered, "## Definition Inspection (READ-ONLY, static definition data — no order dispatched)",
                "success rendering must lead with the read-only banner");
            Batch2AssertContains(rendered, "Type=`constructible` | Definition=`Extension_FarmersQuarter`", "type/name echo");
            Batch2AssertNotContains(rendered, "| Choice=", "a constructible inspection must not fabricate a civic choice echo");
            Batch2AssertContains(rendered, "Localized=`Farmers Quarter`", "localized name echo");
            Batch2AssertContains(rendered, "Viewer=E2 | Turn=9 | Source=`Engine` | Cache=`Hit` | Elapsed=42ms | Lines=5",
                "provenance line must expose viewer/turn/source/cache/elapsed/lines");
            Batch2AssertContains(rendered, "### [1] Definition — Effects (descriptor)", "first group heading with context + label");
            Batch2AssertContains(rendered, "Engine source: `GetConstructibleEffects(def, Zero)`", "group engine source provenance");
            Batch2AssertContains(rendered, "Effects (simple):", "group simple-effect section");
            Batch2AssertContains(rendered, "+1 Food per adjacent Farm", "group simple-effect line");
            Batch2AssertContains(rendered, "Effects (conditional/structured):", "group conditional-effect section");
            Batch2AssertContains(rendered, "Cost modifiers:", "cost-modifier section");
            Batch2AssertContains(rendered, "Requirements:", "per-group requirement section");
            Batch2AssertContains(rendered, "Notes:", "per-group notes section");
            Batch2AssertContains(rendered, "### [2] ContextCity", "context-city group");
            Batch2AssertContains(rendered, "### Requirements / Unlocks", "definition-wide requirements section");
            Batch2AssertContains(rendered, $"Warnings: {DefinitionInspectionCodes.WarningCodeDescriptorLevelOnly}", "warning echo");
            Batch2AssertContains(rendered, "- TRUNCATED (MaxLinesApplied=200, TotalLineCount=5)", "truncation banner with applied cap");
            Batch2AssertContains(rendered, "- READ-ONLY: static definition data only (public game knowledge). No order was dispatched",
                "final read-only statement");
            Assert(rendered.Length <= DefinitionInspectionCodes.MaxFormattedChars,
                $"A normal success rendering must stay within MaxFormattedChars ({rendered.Length}).");

            // Degraded Humanizer source is labelled explicitly (never presented as authoritative engine numbers).
            var humanizer = new DefinitionInspectionDto
            {
                Succeeded = true,
                Source = DefinitionInspectionCodes.SourceHumanizer,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeTenet,
                DefinitionName = "Tenet_Tier2_SeekWisdom",
                Groups = { new DefinitionEffectGroupDto { Context = "Definition", SimpleEffectLines = { "+2 Science per City" } } }
            };
            string humanizerText = DefinitionInspectFormatter.FormatResult(humanizer, view);
            Batch2AssertContains(humanizerText, "DEGRADED SOURCE: `Humanizer`", "humanizer-only results must be labelled degraded");
            Batch2AssertContains(humanizerText, "NOT an exact engine effect evaluation", "humanizer label must reject authoritative interpretation");

            // Civic choice echo: only a civic inspection carries `| Choice=`.
            var civic = new DefinitionInspectionDto
            {
                Succeeded = true,
                Source = DefinitionInspectionCodes.SourceEngine,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeCivic,
                DefinitionName = "Civic_ArmyComposition",
                ChoiceName = "Conscription",
                Groups = { new DefinitionEffectGroupDto { Context = "Definition", SimpleEffectLines = { "+2 Combat Strength" } } }
            };
            string civicText = DefinitionInspectFormatter.FormatResult(civic, view);
            Batch2AssertContains(civicText, "| Choice=`Conscription`", "a resolved civic choice must be echoed in the provenance line");

            // Group cap: at most MaxGroups groups render and the overflow count is explicit (never silent loss).
            var manyGroups = new DefinitionInspectionDto
            {
                Succeeded = true,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeUnit,
                DefinitionName = "Unit_Era1_Scout",
                Groups = { }
            };
            for (int i = 0; i < DefinitionInspectionCodes.MaxGroups + 2; i++)
                manyGroups.Groups.Add(new DefinitionEffectGroupDto { Context = $"Group{i}", SimpleEffectLines = { $"line {i}" } });
            string cappedGroups = DefinitionInspectFormatter.FormatResult(manyGroups, view);
            Batch2AssertContains(cappedGroups, "additional effect groups omitted (2 more", "group-cap overflow must be reported, not silently dropped");
            Assert(cappedGroups.Contains("### [6]", StringComparison.Ordinal) &&
                   !cappedGroups.Contains("### [7]", StringComparison.Ordinal),
                $"At most {DefinitionInspectionCodes.MaxGroups} effect groups may be emitted.");

            // Per-line cap: a 400-char engine line is trimmed to MaxLineChars with an ellipsis.
            var longLine = new DefinitionInspectionDto
            {
                Succeeded = true,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeTechnology,
                DefinitionName = "Technology_Era2_03",
                Groups = { new DefinitionEffectGroupDto { Context = "Definition", EffectLines = { new string('x', 400) } } }
            };
            string longLineText = DefinitionInspectFormatter.FormatResult(longLine, view);
            Assert(!longLineText.Contains(new string('x', 350), StringComparison.Ordinal) &&
                   longLineText.Contains(new string('x', DefinitionInspectionCodes.MaxLineChars - 3) + "...", StringComparison.Ordinal),
                "Engine lines longer than MaxLineChars must be trimmed with an explicit ellipsis.");

            // A definition that resolves but genuinely has no effect lines is a success with a warning, not a fake card.
            var empty = new DefinitionInspectionDto
            {
                Succeeded = true,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeResource,
                DefinitionName = "Resource21",
                Warnings = { DefinitionInspectionCodes.WarningCodeEmptyEffects }
            };
            string emptyText = DefinitionInspectFormatter.FormatResult(empty, view);
            Batch2AssertContains(emptyText, "No effect groups were returned", "empty definition rendering must explain the absence");
            Batch2AssertContains(emptyText, DefinitionInspectionCodes.WarningCodeEmptyEffects, "empty definition must carry the EmptyEffects warning");
        });

        Run("155. Batch3 inspect_definition Failure Mapping: Canonical Reason→Error Code, Next-Step Hints, No Fabricated Effect Lines & Read-Only Disclaimer", () =>
        {
            var view = Batch2BaseView(0);
            var expectations = new (string Reason, string ExpectedCode)[]
            {
                (DefinitionInspectionCodes.FailureReasonTimedOut, "DefinitionInspectTimedOut"),
                (DefinitionInspectionCodes.FailureReasonDefinitionNotFound, "DefinitionNotFound"),
                (DefinitionInspectionCodes.FailureReasonUnknownDefinition, "DefinitionNotFound"),
                (DefinitionInspectionCodes.FailureReasonUnknownDefinitionType, "InvalidDefinitionType"),
                (DefinitionInspectionCodes.FailureReasonChoiceNotFound, "ChoiceNotFound"),
                (DefinitionInspectionCodes.FailureReasonContextNotOwned, "ContextNotOwned"),
                (DefinitionInspectionCodes.FailureReasonContextUnderFog, "ContextNotOwned"),
                (DefinitionInspectionCodes.FailureReasonEffectMapperUnavailable, "DefinitionInspectUnavailable"),
                (DefinitionInspectionCodes.FailureReasonSandboxUnavailable, "DefinitionInspectUnavailable"),
                (DefinitionInspectionCodes.FailureReasonNoViewerContext, "DefinitionInspectUnavailable"),
                (DefinitionInspectionCodes.FailureReasonUnsupportedDefinitionType, "DefinitionInspectUnsupported"),
                (DefinitionInspectionCodes.FailureReasonUnsupported, "DefinitionInspectUnsupported"),
                (DefinitionInspectionCodes.FailureReasonHumanizerOnly, "DefinitionInspectUnsupported"),
                (DefinitionInspectionCodes.FailureReasonEngineEvaluationFailed, "DefinitionInspectEngineError"),
                ("SomeUnknownReason", "DefinitionInspectFailed")
            };

            foreach (var (reason, expectedCode) in expectations)
            {
                var dto = new DefinitionInspectionDto
                {
                    Succeeded = false,
                    FailureReason = reason,
                    DefinitionType = DefinitionInspectionCodes.DefinitionTypeConstructible,
                    DefinitionName = "Extension_FarmersQuarter",
                    Message = "engine detail " + reason
                };
                var (errorCode, text) = DefinitionInspectFormatter.FormatFailure(dto);
                Assert(errorCode == expectedCode,
                    $"Failure reason `{reason}` must map to error code `{expectedCode}` (got `{errorCode}`).");
                Batch2AssertContains(text, $"ERROR [{expectedCode}]", $"failure text must start with the mapped ERROR code for `{reason}`");
                Batch2AssertContains(text, $"reason=`{reason}`", "failure text must echo the canonical Bridge reason");
                Batch2AssertContains(text, "Succeeded=false", "failure text must state Succeeded=false");
                Batch2AssertContains(text, "READ-ONLY: no order was dispatched", "failure text must state read-only / no order");
                Batch2AssertContains(text, "Next steps:", "failure text must always carry a concrete next step");
                Batch2AssertNotContains(text, "Effects (simple):", "a failed inspection must NEVER emit fabricated effect lines");
                Batch2AssertNotContains(text, "Cost modifiers:", "a failed inspection must NEVER emit fabricated cost-modifier lines");
                Assert(text.Length <= DefinitionInspectionCodes.MaxFormattedChars,
                    $"Failure text must stay within MaxFormattedChars ({text.Length}).");
            }

            // Choice echo + engine message are surfaced only when the Bridge actually provides them.
            var choiceFailure = new DefinitionInspectionDto
            {
                Succeeded = false,
                FailureReason = DefinitionInspectionCodes.FailureReasonChoiceNotFound,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeCivic,
                DefinitionName = "Civic_ArmyComposition",
                ChoiceName = "NoSuchChoice",
                Message = "choice not found on civic"
            };
            string choiceText = DefinitionInspectFormatter.FormatFailure(choiceFailure).Text;
            Batch2AssertContains(choiceText, "Choice=`NoSuchChoice`", "failure echo must include the requested civic choice");
            Batch2AssertContains(choiceText, "Engine message: choice not found on civic", "failure echo must include the Bridge engine message");
            Batch2AssertContains(choiceText, "view_panel(tab=\"civics\")", "choice failures must point at the civic panel");

            // ContextNotOwned failures must explain the own-only rule (fairness boundary, not a retry hint).
            string contextText = DefinitionInspectFormatter.FormatFailure(new DefinitionInspectionDto
            {
                FailureReason = DefinitionInspectionCodes.FailureReasonContextNotOwned,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeConstructible,
                DefinitionName = "X"
            }).Text;
            Batch2AssertContains(contextText, "must be one of YOUR OWN settlements/armies", "ownership failures must state the own-only rule");
            Batch2AssertContains(contextText, "foreign/fogged instances are never exposed", "ownership failures must state the FoW boundary");
        });

        Run("156. Batch3 inspect_definition Output Budget: >MaxFormattedChars Result Is Capped With Explicit Truncation Banner, and Never Silently Drops The Read-Only Contract", () =>
        {
            var view = Batch2BaseView(0);
            var dto = new DefinitionInspectionDto
            {
                Succeeded = true,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeNaturalWonder,
                DefinitionName = "NaturalWonder_GrandCanyon",
                Groups = { }
            };
            for (int g = 0; g < DefinitionInspectionCodes.MaxGroups; g++)
            {
                var group = new DefinitionEffectGroupDto { Context = $"Group{g}", EngineSource = "GetConstructibleEffects(def, Zero)" };
                for (int i = 0; i < 40; i++)
                    group.EffectLines.Add($"effect line {g}-{i}: " + new string('y', 200));
                dto.Groups.Add(group);
            }

            string rendered = DefinitionInspectFormatter.FormatResult(dto, view);
            Assert(rendered.Length <= DefinitionInspectionCodes.MaxFormattedChars,
                $"The inspect_definition formatter must hard-cap output at {DefinitionInspectionCodes.MaxFormattedChars} chars (got {rendered.Length}).");
            Batch2AssertContains(rendered, "inspect_definition output truncated to the tool character budget",
                "an over-budget inspection must carry the explicit truncation banner (nothing silently dropped).");
            Batch2AssertContains(rendered, "retry with a lower `maxLines` or inspect a narrower definition", "truncation banner must give a next step");

            // Contract constant is shared by the Bridge response limiter and the Orchestrator formatter.
            Assert(DefinitionInspectionCodes.MaxGroups == 6 && DefinitionInspectionCodes.MaxLineChars == 300 &&
                   DefinitionInspectionCodes.MaxFormattedChars == 2500 && DefinitionInspectionCodes.DefaultMaxLines == 200,
                "inspect_definition output caps are a shared contract (groups=6, line=300, formatted=2500, default lines=200).");
        });

        Run("157. Batch3 inspect_definition Source Red Lines: No EffectMapper in Extractors/SnapshotSyncHook, Explicit Viewer Index Only, No Banned E0/Cursor Snapshots & Bridge Route/Client Contract", () =>
        {
            // (a) Red line 1: the synchronous per-turn extraction path must never evaluate EffectMapper.
            string bridgeRoot = Path.Combine(Batch2RepoRoot, "src", "HumankindLLMBridge");
            var extractionPathFiles = Batch2SourceFiles(new[] { "src/HumankindLLMBridge/Extractors" }, excludeTests: false);
            extractionPathFiles.Add(Path.Combine(bridgeRoot, "SnapshotSyncHook.cs"));
            Assert(extractionPathFiles.Count >= 10, $"Expected >=10 Bridge extraction-path files (got {extractionPathFiles.Count}).");
            var extractionViolations = extractionPathFiles
                .Select(path => (Name: Path.GetFileName(path), Code: StripCSharpComments(File.ReadAllText(path))))
                .Where(pair => pair.Code.Contains("EffectMapper", StringComparison.Ordinal) ||
                               pair.Code.Contains("DefinitionInspector", StringComparison.Ordinal) ||
                               pair.Code.Contains("inspect_definition", StringComparison.Ordinal))
                .Select(pair => pair.Name)
                .ToList();
            Assert(extractionViolations.Count == 0,
                "inspect_definition/EffectMapper must NEVER be called from Extractors/** or SnapshotSyncHook (per-turn path). Violations: " +
                string.Join(", ", extractionViolations));

            // The adapter files exist and are the only place the mapper is referenced.
            string accessPath = Path.Combine(bridgeRoot, "EffectMapperAccess.cs");
            string inspectorPath = Path.Combine(bridgeRoot, "DefinitionInspector.cs");
            string cachePath = Path.Combine(bridgeRoot, "DefinitionEffectCache.cs");
            foreach (string path in new[] { accessPath, inspectorPath, cachePath })
                Assert(File.Exists(path), $"Expected Batch 3 Bridge adapter at {path}");
            string accessCode = StripCSharpComments(File.ReadAllText(accessPath));
            string inspectorCode = StripCSharpComments(File.ReadAllText(inspectorPath));

            // (b) Red line 2: explicit viewer index only - the parameter-less/implicit-LocalEmpire overload is never resolved.
            //     (StripCSharpComments removes comment/quote delimiters, so the scan uses the quote-less code text.)
            Batch2AssertContains(accessCode, "GetSimulationEventEffectsEvaluation, typeof(SimulationEventEffect[]), typeof(int)",
                "EffectMapperAccess must bind ONLY the explicit `(effects, viewerEmpireIndex)` overload of GetSimulationEventEffectsEvaluation");
            Batch2AssertNotContains(accessCode, "typeof(SimulationEventEffect[]))",
                "The no-viewer-index overload must never be resolved (implicit LocalEmpire is forbidden).");
            Batch2AssertContains(accessCode, "viewerEmpireIndex", "the simulation-event spec factory must take the explicit viewer empire index");
            Batch2AssertContains(inspectorCode, "GetSimulationEventEffectsEvaluation(", "DefinitionInspector must use the explicit simulation-event evaluator");
            foreach (string line in inspectorCode.Split('\n'))
            {
                if (!line.Contains("GetSimulationEventEffectsEvaluation(", StringComparison.Ordinal)) continue;
                Assert(line.Contains("viewer", StringComparison.Ordinal), $"Viewer-scoped evaluation must pass the viewer index explicitly: {line.Trim()}");
            }
            Batch2AssertNotContains(inspectorCode, "LocalEmpire", "DefinitionInspector must not read an implicit LocalEmpire context.");

            // (c) Red line 3: no banned E0/cursor UI snapshot anywhere in the new adapter code.
            foreach (string banned in new[]
                     {
                         "AllSettlementsWindowSnapshot", "ReligionUISnapshot", "DiplomaticSnapshot", "SettlementCursorSnapshot",
                         "ArmyCursorSnapshot", "DiplomaticCursorSnapshot", "MinorPatronageSnapshot", "TechnologyScreenSnapshot",
                         "CivilizationEvolutionsScreenSnapshot", "ArtificialWondersSnapshot"
                     })
            {
                Batch2AssertNotContains(accessCode, banned, "EffectMapperAccess must never touch a banned E0/cursor UI snapshot");
                Batch2AssertNotContains(inspectorCode, banned, "DefinitionInspector must never touch a banned E0/cursor UI snapshot");
            }
            Batch2AssertContains(inspectorCode, "SandboxManager.IsStarted", "the inspector must fail closed with SandboxUnavailable when no sandbox is running");
            Batch2AssertContains(inspectorCode, "FailureReasonContextNotOwned", "the inspector must gate contextCityId to viewer-owned settlements");
            Batch2AssertContains(inspectorCode, "AISnapshots", "the ownership check may read only the shared AI game snapshot (viewer settlement list)");

            // (d) Orchestrator side: POST route + fail-closed client + handler wiring are present.
            string bridgeHttpCode = StripCSharpComments(File.ReadAllText(Path.Combine(bridgeRoot, "BridgeHttpServer.cs")));
            Batch2AssertContains(bridgeHttpCode, "inspect-definition", "HTTP route `/api/v1/empires/{index}/inspect-definition` must exist.");
            Batch2AssertContains(bridgeHttpCode, "DefinitionInspector.Inspect(", "the inspect route must delegate to the read-only DefinitionInspector facade.");
            string clientCode = StripCSharpComments(File.ReadAllText(Path.Combine(Batch2RepoRoot, "src", "HumankindArena.Orchestrator", "BridgeApiClient.cs")));
            Batch2AssertContains(clientCode, "TryInspectDefinitionAsync", "BridgeApiClient must expose the read-only inspect call.");
            Batch2AssertContains(clientCode, "/api/v1/empires/{empireIndex}/inspect-definition", "BridgeApiClient must POST the documented endpoint.");
            string handlerCode = StripCSharpComments(File.ReadAllText(Path.Combine(Batch2RepoRoot, "src", "HumankindArena.Orchestrator", "Tools", "InspectionAndMetaToolHandler.cs")));
            Batch2AssertContains(handlerCode, "DefinitionInspectFormatter.BuildInspectionRequest", "the handler must build the request through the shared fail-closed formatter.");
            Batch2AssertContains(handlerCode, "DefinitionInspectFormatter.FormatFailure", "the handler must map Bridge failures through the shared formatter.");
            Batch2AssertContains(handlerCode, "DefinitionInspectFormatter.FormatResult", "the handler must render Bridge results through the shared formatter.");
        });
    }

    private static Dictionary<string, string> Batch3InspectArgs(params (string Key, string Value)[] pairs)
    {
        var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in pairs)
            args[key] = value;
        return args;
    }
}
