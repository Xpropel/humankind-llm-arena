using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// v0.6.5 (Wave C) P2 regression suite (tests #243-#247). Covers the C-group effect-inspection quality fixes
/// as they are observable from the Orchestrator host: the engine rich-text/markup cleaner, the fail-closed
/// inspect_definition request builder (incl. the new `faction` type and context validation), the success
/// renderer (effective game-speed-scaled duration, condition correlation headers/indexes, source warnings,
/// group/line/output caps, truncation banners, degraded-source labelling), the failure mapping hints
/// (participation parent-normalization, narrative unsupported, resource strategy split, faction-trait ->
/// whole-faction routing), and the Bridge-side contract markers for the engine EffectMapper enhancements.
/// All deterministic and game-engine-free; the net472 Bridge cannot be loaded here, so the engine-side
/// evaluation facts are verified through comment-aware source markers of the exact read-only adapter code.
/// </summary>
public static partial class ArchitectureUnitTests
{
    private static Dictionary<string, string> V065Args(params (string Key, string Value)[] pairs)
    {
        var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in pairs) args[key] = value;
        return args;
    }

    private static void RunV065P2Tests(Action<string, Action> Run)
    {
        Run("243. V065 P2 Definition Markup Cleaner: engine rich text (<b>/<c=...>/[FoodColored]/[Bulletpoint]/NBSP/TBD) is stripped to plain text with icon tokens mapped to words", () =>
        {
            string cleaned = DefinitionInspectFormatter.CleanMarkup("<b>+5</b> [FoodColored] Food per [Bulletpoint] turn");
            Batch2AssertNotContains(cleaned, "<b>", "HTML bold markup must be stripped from engine effect lines");
            Batch2AssertNotContains(cleaned, "</b>", "HTML bold markup must be stripped from engine effect lines");
            Batch2AssertNotContains(cleaned, "[FoodColored]", "the engine colored-icon token must be mapped, never echoed");
            Batch2AssertContains(cleaned, "+5", "the numeric effect must survive markup stripping");
            Batch2AssertContains(cleaned, "Food", "the Food icon token must map to the plain word Food");

            string rich = DefinitionInspectFormatter.CleanMarkup("<c=Highlight>Gold</c> [IndustryColored] [MoneyColored]");
            Batch2AssertNotContains(rich, "<c=", "engine <c=...> color tags must be stripped");
            Batch2AssertNotContains(rich, "</c>", "engine color tag closers must be stripped");
            Batch2AssertContains(rich, "Gold", "the effect text inside the color tag must survive");

            string brackets = DefinitionInspectFormatter.CleanMarkup("[Bulletpoint] [TBD_Placeholder] [EmpireSymbol_Player] +2 [Morale]");
            Batch2AssertNotContains(brackets, "[Bulletpoint]", "the bulletpoint icon must be removed from the display line");
            Batch2AssertNotContains(brackets, "TBD_", "developer placeholder tags must be removed from the display line");
            Batch2AssertContains(brackets, "your empire", "the empire-symbol token must map to plain words");
            Batch2AssertContains(brackets, "War Support", "the Morale token must map to the human-UI War Support label");

            string dedupe = DefinitionInspectFormatter.CleanMarkup("Food Food and Pop Population and Stability Stability");
            Batch2AssertNotContains(dedupe, "Food Food", "duplicate icon labels (icon token + word) must be collapsed");
            Batch2AssertContains(dedupe, "Population", "`Pop Population` must collapse to Population");
            Batch2AssertNotContains(dedupe, "Stability Stability", "duplicate Stability labels must be collapsed");

            string nbsp = DefinitionInspectFormatter.CleanMarkup("+3\u00A0Food\u202Fper turn");
            Batch2AssertNotContains(nbsp, "\u00A0", "non-breaking spaces must be normalized to plain spaces");
            Batch2AssertNotContains(nbsp, "\u202F", "narrow no-break spaces must be normalized to plain spaces");
            Batch2AssertContains(nbsp, "+3 Food per turn", "the normalized line must stay readable");

            Batch2AssertContains(DefinitionInspectFormatter.CleanMarkup("[CombatStrength] +2"), "Combat Strength",
                "the combat-strength icon must map to the human-UI label");
            Assert(DefinitionInspectFormatter.CleanMarkup(null).Length == 0 && DefinitionInspectFormatter.CleanMarkup("   ").Length == 0,
                "empty/null markup must clean to an empty string (never a synthesized line).");
        });

        Run("Definition cards retain named emblems and distinguish the viewer's symbol", () =>
        {
            const string icon = "[EmpireSymbol_Era3_Mississippi]";
            const string raw = "On " + icon + " Leader Alex (The Nomadic Tribe): +2 Food on City or Outpost";
            const string expected = "On Mississippi emblem Leader Alex (The Nomadic Tribe): +2 Food on City or Outpost";
            static string Clean(string input) => DefinitionInspectFormatter.CleanMarkup(input);
            Assert(Clean(raw) == expected && Clean(raw) == LateTelemetryInlineSummaries.CleanNativeMarkup(raw),
                "Definition line attributed an emblem to the viewer.");
            Assert(Clean("+2" + icon + "Food") == "+2 Mississippi emblem Food" &&
                Clean("(" + icon + ")") == "(Mississippi emblem)" &&
                Clean(icon + "[EmpireSymbol_Player]") == "Mississippi emblem your empire", "Symbol boundaries changed.");
            foreach (var local in new[] { "EmpireSymbol", "EmpireSymbol_Player", "EmpireSymbol_Self", "EmpireSymbol_Current" })
                Assert(Clean("[" + local + "] +2 [Morale]") == "your empire +2 War Support", "Viewer symbol lost.");
            Assert(Clean("[EmpireSymbol_PlayerX]") == "Player X emblem" &&
                Clean("[EmpireSymbol_]") == "empire emblem" && Clean("[EmpireSymbolArchive]") == "empire emblem",
                "A prefix or an unknown token claimed the viewer.");
            Assert(Clean("[FoodColored] Food [Population] Population [Morale]") == "Food Population War Support" &&
                Clean("[Other_Key]") == "Other_Key", "Unrelated icon handling changed.");

            var card = new DefinitionInspectionDto
            {
                Succeeded = true, Source = DefinitionInspectionCodes.SourceEngine, DefinitionType = "technology",
                DefinitionName = "Technology_Test", Turn = 12, ViewerEmpireIndex = 0, TotalLineCount = 3,
                Groups = new List<DefinitionEffectGroupDto>
                {
                    new() { Context = "Definition", ConditionIndex = 0, ConditionHeader = "Near " + icon,
                        SimpleEffectLines = new() { raw }, EffectLines = new() { "For " + icon + ": +2 [FoodColored]" },
                        CostModifierLines = new() { "-5% " + icon } }
                }
            };
            var text = DefinitionInspectFormatter.FormatResult(card, Batch2BaseView(0), includeDiagnostics: false);
            Assert(text.Contains(expected) && text.Contains("Condition: Near Mississippi emblem (index=0)") &&
                text.Contains("For Mississippi emblem: +2 Food") && text.Contains("-5% Mississippi emblem") &&
                !text.Contains("your empire") && !text.Contains(icon) && card.Groups[0].SimpleEffectLines[0] == raw,
                "Display attribution or the underlying card was changed.");
            string joined = "";
            for (int page = 1; page <= 32; page++)
            {
                Assert(PanelPages.TryDefinition(text, page.ToString(), 2, out var slice) &&
                    slice.Length <= DefinitionInspectionCodes.MaxFormattedChars, "Definition page budget exceeded.");
                joined += slice[(slice.IndexOf('\n') + 1)..];
                if (!slice.Contains("next page=")) break;
            }
            Assert(joined == text, "Paginated definition changed the emblem or its surrounding lines.");
        });

        Run("244. V065 P2 inspect_definition Request Builder: 10 canonical definition types (faction appended), legacy trait aliasing, and every fail-closed parameter error is concrete", () =>
        {
            // (a) The canonical supported-type matrix keeps the 10-element v0.6.5 prefix byte-stable and appends the 10 society/extended types.
            Assert(DefinitionInspectionCodes.SupportedDefinitionTypes.Count == 20,
                $"the canonical supported definition-type enum must have 20 values (got {DefinitionInspectionCodes.SupportedDefinitionTypes.Count}).");
            Assert(DefinitionInspectionCodes.SupportedDefinitionTypes[9] == "faction",
                "the v0.6.5 whole-faction type must remain at index 9 so the pre-v0.6.5 enum prefix stays byte-stable.");
            foreach (string expected in new[]
                     {
                         "constructible", "technology", "civic", "tenet", "unit", "status",
                         "naturalWonder", "resource", "factionTrait", "faction"
                     })
                Assert(DefinitionInspectionCodes.SupportedDefinitionTypes.Contains(expected),
                    $"the v1 supported definition-type enum must contain `{expected}`.");
            Assert(DefinitionInspectionCodes.NormalizeDefinitionType("FACTION") == "faction",
                "definitionType matching must stay case-insensitive.");
            Assert(DefinitionInspectionCodes.NormalizeDefinitionType("legacyTrait") == "factionTrait" &&
                   DefinitionInspectionCodes.NormalizeDefinitionType("legacyFactionTrait") == "factionTrait",
                "legacy faction-trait spellings must normalize to factionTrait (wire compatibility).");
            Assert(DefinitionInspectionCodes.NormalizeDefinitionType("unknownKind").Length == 0,
                "an unknown definition type must normalize to empty (fail-closed).");
            Assert(DefinitionInspectionCodes.IsSupportedDefinitionType("faction") &&
                   !DefinitionInspectionCodes.IsSupportedDefinitionType("narrativeEventChoice"),
                "IsSupportedDefinitionType must reflect the canonical matrix.");
            Assert(DefinitionInspectionCodes.IsKnownFailureReason(DefinitionInspectionCodes.FailureReasonTimedOut) &&
                   !DefinitionInspectionCodes.IsKnownFailureReason(string.Empty) &&
                   !DefinitionInspectionCodes.IsKnownFailureReason("SomethingElse"),
                "the failure-reason vocabulary must stay closed (unknown reasons are not canonical).");

            var view = Batch2BaseView(0);

            // (b) faction + factionTrait requests build successfully.
            var (factionReq, factionErr, factionCode) = DefinitionInspectFormatter.BuildInspectionRequest(
                V065Args(("definitionType", "faction"), ("definitionName", "Civilization_Era1_Babylon")), view);
            Assert(factionErr == null && factionCode.Length == 0 && factionReq != null,
                $"a definitionType=faction request must build (error={factionErr ?? "null"}).");
            Assert(factionReq!.DefinitionType == "faction" && factionReq.DefinitionName == "Civilization_Era1_Babylon",
                "the faction request must echo the canonical type and exact definition name.");
            var (traitReq, _, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                V065Args(("definitionType", "legacyTrait"), ("definitionName", "FactionTrait_Test")), view);
            Assert(traitReq != null && traitReq.DefinitionType == "factionTrait",
                "a legacyTrait request must route to the canonical factionTrait type.");

            // (c) Every fail-closed request error has its dedicated machine-readable code.
            (Dictionary<string, string> Args, string ExpectedCode)[] errorCases =
            {
                (V065Args(("definitionName", "Tech_X")), "MissingDefinitionType"),
                (V065Args(("definitionType", "bogusType"), ("definitionName", "Tech_X")), "InvalidDefinitionType"),
                (V065Args(("definitionType", "technology")), "MissingDefinitionName"),
                (V065Args(("definitionType", "constructible"), ("definitionName", "Ext_X"), ("contextCityId", "not-a-guid")), "InvalidCityId"),
                (V065Args(("definitionType", "constructible"), ("definitionName", "Ext_X"), ("contextCityId", "999")), "ContextNotOwned"),
                (V065Args(("definitionType", "unit"), ("definitionName", "Unit_X"), ("contextArmyId", "not-a-guid")), "InvalidArmyId"),
                (V065Args(("definitionType", "status"), ("definitionName", "Status_X"), ("durationTurns", "0")), "InvalidDuration"),
                (V065Args(("definitionType", "technology"), ("definitionName", "Tech_X"), ("maxLines", "0")), "InvalidMaxLines"),
                (V065Args(("definitionType", "technology"), ("definitionName", "Tech_X"), ("maxLines", "501")), "InvalidMaxLines"),
                (V065Args(("definitionType", "constructible"), ("definitionName", "Ext_X"), ("contextTileIndex", "-1")), "InvalidTileIndex"),
                (V065Args(("definitionType", "constructible"), ("definitionName", "Ext_X"), ("contextTileIndex", "999999")), "OutOfBounds")
            };
            foreach (var (args, expectedCode) in errorCases)
            {
                var (request, error, code) = DefinitionInspectFormatter.BuildInspectionRequest(args, view);
                Assert(request == null && error != null && code == expectedCode,
                    $"request-builder case code=`{expectedCode}` must fail closed (got request={request != null}, error=`{error}`, code=`{code}`).");
                Batch2AssertContains(error, "ERROR [", "every request-builder failure must render a machine-readable ERROR code");
            }

            // (d) Valid optional parameters are accepted verbatim (viewer-own city context, army instance, duration, maxLines).
            var (okReq, okErr, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                V065Args(
                    ("definitionType", "unit"), ("definitionName", "Unit_Era2_Test"),
                    ("contextArmyId", "501"), ("durationTurns", "3"), ("maxLines", "120"), ("choiceName", "Choice_A")),
                view);
            Assert(okErr == null && okReq != null, "a fully-parameterized valid request must build.");
            Assert(okReq!.ContextArmyId == "501" && okReq.DurationTurns == 3 && okReq.MaxLines == 120 && okReq.ChoiceName == "Choice_A",
                "valid optional request parameters must be echoed onto the DTO unchanged.");
        });

        Run("245. V065 P2 inspect_definition Success Rendering: game-speed effective duration, condition correlation, cleaned effect lines, provenance warnings, group/line/output caps and truncation banners", () =>
        {
            var view = Batch2BaseView(0);
            var dto = new DefinitionInspectionDto
            {
                Succeeded = true,
                DefinitionType = "status",
                DefinitionName = "Status_Era2_Test",
                LocalizedName = "Test Status",
                Source = DefinitionInspectionCodes.SourceEngine,
                ViewerEmpireIndex = 0,
                Turn = 12,
                EffectiveDurationTurns = 3,
                GameSpeedMultiplier = 0.5f,
                TotalLineCount = 2,
                MaxLinesApplied = 200
            };
            dto.SourceWarnings.Add("DurationFromGameSpeedController");
            dto.Groups.Add(new DefinitionEffectGroupDto
            {
                Context = "Definition",
                EngineSource = "GetSimulationEventEffectsEvaluation(effects, viewer)",
                ConditionHeader = "<b>When the City</b> is on a [FoodColored] River",
                ConditionIndex = 2,
                SimpleEffectLines = new List<string> { "<b>+5</b> [FoodColored] Food per turn" },
                EffectLines = new List<string> { "[EmpireSymbol_Player] +2 [Bulletpoint] War Support" },
                Requirements = new List<string> { "Requires an own City" },
                Notes = new List<string> { "note line" }
            });
            dto.Requirements.Add("Definition-wide requirement line");
            dto.Warnings.Add("SomeWarningCode");
            string text = DefinitionInspectFormatter.FormatResult(dto, view);
            Batch2AssertContains(text, "Definition Inspection (READ-ONLY", "the success card must state its read-only nature");
            Batch2AssertContains(text, "Effective duration: 3 turn(s) (game-speed multiplier x0.5",
                "the game-speed-scaled effective duration must be the authoritative rendered number");
            Batch2AssertContains(text, "Source warnings: DurationFromGameSpeedController",
                "engine-source warnings must be echoed separately from content warnings");
            Batch2AssertContains(text, "Condition: When the City is on a Food River (index=2)",
                "the condition header must be cleaned and rendered with its engine condition index");
            Batch2AssertContains(text, "Effects (simple):", "the simple effect lines must keep their own group");
            Batch2AssertContains(text, "Effects (conditional/structured):", "the structured effect lines must keep their own group");
            Batch2AssertContains(text, "your empire", "the empire-symbol icon token must be rendered as plain words");
            Batch2AssertNotContains(text, "<b>", "HTML markup must never reach the tool output");
            Batch2AssertNotContains(text, "[FoodColored]", "raw engine icon tokens must never reach the tool output");
            Batch2AssertNotContains(text, "[Bulletpoint]", "raw engine bullet tokens must never reach the tool output");
            Batch2AssertContains(text, "Warnings: SomeWarningCode", "content warnings must be echoed");
            Batch2AssertContains(text, "Definition-wide requirement line", "definition-wide requirements must be rendered");
            Batch2AssertContains(text, "No order was dispatched", "the read-only disclaimer must be present on success");
            foreach (string line in text.Split('\n'))
            {
                Assert(line.TrimEnd('\r').Length <= DefinitionInspectionCodes.MaxLineChars + 40,
                    $"every rendered inspect_definition line must stay near the {DefinitionInspectionCodes.MaxLineChars}-char cap (got {line.Length}).");
            }

            // Forever duration + unknown fields must render explicitly, never a fabricated number.
            var forever = new DefinitionInspectionDto
            {
                Succeeded = true,
                DefinitionType = "status",
                DefinitionName = "Status_Forever",
                Source = DefinitionInspectionCodes.SourceEngine,
                EffectiveDurationTurns = int.MaxValue,
                GameSpeedMultiplier = -1f
            };
            string foreverText = DefinitionInspectFormatter.FormatResult(forever, view);
            Batch2AssertContains(foreverText, "Forever", "int.MaxValue effective duration must render as Forever");
            Batch2AssertContains(foreverText, "game-speed multiplier unknown", "an unknown game-speed multiplier must render as unknown");
            Batch2AssertNotContains(foreverText, "NaN", "an unknown multiplier must never render as NaN");

            // Degraded humanizer provenance must be labelled, never presented as exact engine data.
            var humanized = new DefinitionInspectionDto
            {
                Succeeded = true,
                DefinitionType = "civic",
                DefinitionName = "Civic_Test",
                Source = DefinitionInspectionCodes.SourceHumanizer,
                Groups = new List<DefinitionEffectGroupDto>
                {
                    new() { Context = "Definition", SimpleEffectLines = new List<string> { "+1 Influence" } }
                }
            };
            string humanizedText = DefinitionInspectFormatter.FormatResult(humanized, view);
            Batch2AssertContains(humanizedText, "DEGRADED SOURCE", "a humanizer-only inspection must be explicitly labelled as degraded");

            // Group cap: 8 groups must announce the omitted ones explicitly.
            var manyGroups = new DefinitionInspectionDto
            {
                Succeeded = true, DefinitionType = "technology", DefinitionName = "Tech_Many", Source = DefinitionInspectionCodes.SourceEngine
            };
            for (int g = 0; g < 8; g++)
                manyGroups.Groups.Add(new DefinitionEffectGroupDto
                {
                    Context = $"Ctx{g}",
                    SimpleEffectLines = new List<string> { $"+{g + 1} Food" }
                });
            manyGroups.Truncated = true;
            manyGroups.MaxLinesApplied = 50;
            manyGroups.TotalLineCount = 120;
            string manyText = DefinitionInspectFormatter.FormatResult(manyGroups, view);
            Batch2AssertContains(manyText, "additional effect groups omitted", "the group cap must announce the omitted groups");
            Batch2AssertContains(manyText, "group limit 6", "the group-cap banner must state the effective limit");
            Batch2AssertContains(manyText, "TRUNCATED (MaxLinesApplied=50, TotalLineCount=120)",
                "truncation must report the applied cap and the true total line count");

            // Output character budget: a pathological definition must still be capped with an explicit banner.
            var huge = new DefinitionInspectionDto
            {
                Succeeded = true, DefinitionType = "technology", DefinitionName = "Tech_Huge", Source = DefinitionInspectionCodes.SourceEngine
            };
            for (int g = 0; g < 6; g++)
            {
                var group = new DefinitionEffectGroupDto { Context = $"HugeCtx{g}" };
                for (int l = 0; l < 40; l++)
                    group.SimpleEffectLines.Add(new string('x', 120));
                huge.Groups.Add(group);
            }
            string hugeText = DefinitionInspectFormatter.FormatResult(huge, view);
            Assert(hugeText.Length <= DefinitionInspectionCodes.MaxFormattedChars + 400,
                $"the formatted output must stay within the tool character budget (got {hugeText.Length}).");
            Batch2AssertContains(hugeText, "truncated to the tool character budget",
                "an over-budget inspection must carry the explicit truncation banner (never silent data loss).");
        });

        Run("246. V065 P2 inspect_definition Failure Mapping: canonical reasons map to concrete codes/hints, participation/narrative are labelled unsupported with the correct next step, and no effect lines are fabricated", () =>
        {
            var view = Batch2BaseView(0);

            var timedOut = new DefinitionInspectionDto
            {
                Succeeded = false, FailureReason = DefinitionInspectionCodes.FailureReasonTimedOut,
                DefinitionType = "status", DefinitionName = "Status_Test"
            };
            var (timeoutCode, timeoutText) = DefinitionInspectFormatter.FormatFailure(timedOut, view);
            Assert(timeoutCode == "DefinitionInspectTimedOut", $"TimedOut must map to DefinitionInspectTimedOut (got {timeoutCode}).");
            Batch2AssertContains(timeoutText, "READ-ONLY", "a failed inspection must state that it was read-only");
            Batch2AssertContains(timeoutText, "retry", "a timeout must give the retry next step");
            Batch2AssertNotContains(timeoutText, "Effects (simple)", "a failure must never fabricate effect lines");

            var notFoundTrait = new DefinitionInspectionDto
            {
                Succeeded = false, FailureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound,
                DefinitionType = "factionTrait", DefinitionName = "Civilization_Era1_Test"
            };
            var (_, traitHint) = DefinitionInspectFormatter.FormatFailure(notFoundTrait, view);
            Batch2AssertContains(traitHint, "definitionType=faction",
                "a whole-civilization name passed as a factionTrait must hint at the new definitionType=faction route");

            var participation = new DefinitionInspectionDto
            {
                Succeeded = false, FailureReason = DefinitionInspectionCodes.FailureReasonUnsupportedDefinitionType,
                DefinitionType = "constructible",
                DefinitionName = "EmpireWideConstructionParticipation_AngkorWat",
                Message = "EmpireWideConstructionParticipationDefinition cannot be evaluated directly"
            };
            var (participationCode, participationText) = DefinitionInspectFormatter.FormatFailure(participation, view);
            Assert(participationCode == "DefinitionInspectUnsupported",
                $"an unsupported participation definition must map to DefinitionInspectUnsupported (got {participationCode}).");
            Batch2AssertContains(participationText, "parent wonder", "participation definitions must point at the parent wonder/holy-site card");
            Batch2AssertNotContains(participationText, "Effects (simple)", "an unsupported participation card must not emit fabricated effects");

            var narrative = new DefinitionInspectionDto
            {
                Succeeded = false, FailureReason = DefinitionInspectionCodes.FailureReasonUnsupported,
                DefinitionType = "civic", DefinitionName = "NarrativeChoice_Test",
                Message = "NarrativeEventChoice needs live instance variables"
            };
            var (_, narrativeText) = DefinitionInspectFormatter.FormatFailure(narrative, view);
            Batch2AssertContains(narrativeText, "narrative", "a narrative-event choice must be labelled unsupported with its real limitation");

            var context = new DefinitionInspectionDto
            {
                Succeeded = false, FailureReason = DefinitionInspectionCodes.FailureReasonContextNotOwned,
                DefinitionType = "constructible", DefinitionName = "Ext_Test"
            };
            var (contextCode, contextText) = DefinitionInspectFormatter.FormatFailure(context, view);
            Assert(contextCode == "ContextNotOwned", "ContextNotOwned must keep its canonical error code.");
            Batch2AssertContains(contextText, "YOUR OWN", "the context failure must state the viewer-own-only rule");

            var strategic = new DefinitionInspectionDto
            {
                Succeeded = false, FailureReason = DefinitionInspectionCodes.FailureReasonUnsupported,
                DefinitionType = "resource", DefinitionName = "Strategic01"
            };
            var (_, strategicText) = DefinitionInspectFormatter.FormatFailure(strategic, view);
            Batch2AssertContains(strategicText, "Luxury", "a strategic-resource inspect attempt must explain that only Luxury resource yield bonuses are inspectable");
            Batch2AssertContains(strategicText, "Strategic", "the strategic-resource limitation must be named explicitly");

            var engineError = new DefinitionInspectionDto
            {
                Succeeded = false, FailureReason = DefinitionInspectionCodes.FailureReasonEngineEvaluationFailed,
                DefinitionType = "civic", DefinitionName = "Civic_Test"
            };
            var (engineCode, _) = DefinitionInspectFormatter.FormatFailure(engineError, view);
            Assert(engineCode == "DefinitionInspectEngineError", "EngineEvaluationFailed must map to DefinitionInspectEngineError.");

            var unknown = new DefinitionInspectionDto { Succeeded = false, DefinitionType = "unit", DefinitionName = "Unit_X" };
            var (unknownCode, unknownText) = DefinitionInspectFormatter.FormatFailure(unknown, view);
            Assert(unknownCode == "DefinitionInspectFailed", "an empty failure reason must default to DefinitionInspectFailed.");
            Batch2AssertContains(unknownText, "nothing was fabricated", "the failure card must state that nothing was fabricated");

            // The formatter contract itself: no failure path may emit the success-only group sections.
            string formatter = V065Code("src/HumankindArena.Orchestrator/Tools/DefinitionInspectFormatter.cs");
            Batch2AssertContains(formatter, "CleanMarkup", "the formatter must run every engine line through the markup cleaner");
            Batch2AssertContains(formatter, "ConditionHeader", "the formatter must render the condition correlation header");
            Batch2AssertContains(formatter, "EffectiveDurationTurns", "the formatter must render the effective game-speed duration");
            Batch2AssertContains(formatter, "SourceWarnings", "the formatter must render engine-source warnings");
            Batch2AssertContains(formatter, "MaxFormattedChars", "the formatter must cap its output to the tool character budget");
            Batch2AssertContains(formatter, "Participation", "the formatter must special-case participation definitions in its unsupported hint");
            Batch2AssertContains(formatter, "Narrative", "the formatter must special-case narrative-event choices in its unsupported hint");
        });

        Run("247. V065 P2 Bridge EffectMapper Contract: game-speed duration scaling, condition correlation, faction/unit-instance evaluation and participation/resource/narrative fail-closed warnings live in the read-only adapters only", () =>
        {
            string inspector = V065Code("src/HumankindLLMBridge/DefinitionInspector.cs");
            string cache = V065Code("src/HumankindLLMBridge/DefinitionEffectCache.cs");
            string access = V065Code("src/HumankindLLMBridge/EffectMapperAccess.cs");

            // (a) Effective duration is scaled by the engine GameSpeedController, not the raw DefaultDuration.
            Batch2AssertContains(cache, "GetDurationWithGameSpeed", "the engine GameSpeedController duration helper must be used for status durations");
            Batch2AssertContains(cache, "SourceWarnings", "duration provenance/degradation warnings must be recorded");
            Batch2AssertContains(cache, "DurationFromGameSpeedController", "the game-speed duration source warning must be emitted");
            Batch2AssertContains(inspector, "EffectiveDurationTurns", "the inspector must echo the effective duration on the DTO");
            Batch2AssertContains(inspector, "GameSpeedMultiplier", "the inspector must echo the game-speed multiplier provenance");

            // (b) Condition correlation maps each effect line onto its Conditions[] header.
            Batch2AssertContains(access, "ConditionIndexPerEffect", "the mapper must copy the engine ConditionIndexPerEffect array");
            Batch2AssertContains(inspector, "ConditionHeader", "the inspector must emit per-condition groups with a header");
            Batch2AssertContains(inspector, "ConditionIndex", "the inspector must emit the engine condition index per group");

            // (c) Whole-faction + viewer-owned unit-instance evaluation paths.
            Batch2AssertContains(inspector, "DefinitionTypeFaction", "the inspector must evaluate the new definitionType=faction");
            Batch2AssertContains(inspector, "Emblematic unit", "the faction card must resolve the emblematic unit name");
            Batch2AssertContains(inspector, "GetUnitProperties(unitGuid)", "a unit instance must be evaluated through GetUnitProperties(guid)");
            Batch2AssertContains(access, "GetUnitProperties", "the EffectMapper adapter must expose the viewer-owned unit properties call");
            Batch2AssertContains(inspector, "LegacyTrait", "the faction card must resolve the legacy traits");

            // (d) Participation normalization + resource/narrative explicit warnings (never a fake empty success).
            Batch2AssertContains(cache, "EmpireWideConstructionParticipationDefinition",
                "the participation definition must be normalized to its parent wonder/holy site");
            Batch2AssertContains(cache, "Use definitionType=faction", "a whole-civilization name must route to the faction card");
            Batch2AssertContains(V065Source("src/HumankindLLMBridge/DefinitionEffectCache.cs").ToLowerInvariant(), "participation",
                "the participation normalization behaviour must be documented in the read-only adapter");
            Batch2AssertContains(V065Source("src/HumankindLLMBridge/DefinitionInspector.cs").ToLowerInvariant(), "narrative",
                "the narrative unsupported limitation must be documented in the read-only adapter");
            Batch2AssertContains(V065Source("src/HumankindLLMBridge/DefinitionInspector.cs").ToLowerInvariant(), "resource",
                "the resource unsupported limitation must be documented in the read-only adapter");

            // (e) The adapter files stay modular and the orchestrator-side formatter mirrors the cleaner.
            foreach (string path in new[]
                     {
                         "src/HumankindLLMBridge/DefinitionInspector.cs",
                         "src/HumankindLLMBridge/DefinitionEffectCache.cs",
                         "src/HumankindLLMBridge/EffectMapperAccess.cs",
                         "src/HumankindArena.Orchestrator/Tools/DefinitionInspectFormatter.cs"
                     })
            {
                Assert(V065FileExists(path), $"the v0.6.5 effect adapter file must exist: {path}");
                Assert(V065LineCount(path) <= 1000, $"effect adapter file {path} must stay <=1000 lines (got {V065LineCount(path)}).");
            }

            // (f) Definitions are never inspected on the synchronous per-turn extraction path (red line re-check
            // for the effect features specifically).
            var extractionFiles = V065SourceFiles(new[] { "src/HumankindLLMBridge/Extractors" }, excludeTests: false);
            var violations = new List<string>();
            foreach (string file in extractionFiles)
            {
                string code = StripCSharpComments(File.ReadAllText(file));
                foreach (string forbidden in new[] { "EffectMapper", "DefinitionInspector", "DefinitionEffectCache", "inspect_definition" })
                {
                    if (code.Contains(forbidden, StringComparison.Ordinal))
                        violations.Add($"{Path.GetFileName(file)} -> {forbidden}");
                }
            }
            Assert(violations.Count == 0,
                "the per-turn extractor path must never evaluate definitions through the EffectMapper adapters: " + string.Join("; ", violations));
        });
    }
}
