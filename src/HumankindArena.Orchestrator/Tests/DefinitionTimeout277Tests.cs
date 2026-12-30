using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDefinitionTimeout277Tests(Action<string, Action> run)
    {
        const string id = "TerritoryPollution_Low";
        const string panel = "view_panel(tab=\"rules\",targetId=\"pollution\")";
        static string Evaluation(string ms) => "The engine definition evaluation did not complete within " + ms +
            "ms; the timed-out operation(s) were cancelled and drained on the Unity main thread before returning. " +
            "No result was read or cached (the game may be busy loading/synchronizing). Retry later.";
        (DefinitionInspectionRequestDto Request, DefinitionInspectionDto Error, EmpireCompleteHumanView View) Fixture(int seat = 0)
        {
            var view = FieldView(seat);
            var m = view.Meta;
            m.BridgeVersion = "0.6.20";
            m.GameId = "test-game"; m.LoadId = "test-load"; m.WorldSeed = null;
            m.EmpireGuid = (ulong)(seat + 10); m.EmpireIndex = seat; m.NumberOfMajorEmpires = 4;
            m.Turn = 57; m.IsAlive = true; m.SandboxFrame = 267; m.SeatObservationSequence = 55;
            m.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(267);
            view.UnavailableSections.Clear();
            var (request, error, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                new() { ["definitionType"] = "status", ["definitionName"] = id }, view);
            Assert(error == null && request?.DefinitionName == id, "normal status request");
            return (request!, new DefinitionInspectionDto
            {
                ViewerEmpireIndex = seat, GameId = m.GameId, LoadId = m.LoadId,
                Turn = m.Turn, SandboxFrame = m.SandboxFrame, ElapsedMs = 2512,
                DefinitionType = "status", DefinitionName = id, Message = Evaluation("2487"),
                FailureReason = DefinitionInspectionCodes.FailureReasonTimedOut
            }, view);
        }

        static string Render(DefinitionInspectionRequestDto request, DefinitionInspectionDto dto, EmpireCompleteHumanView v)
        {
            var (code, text) = DefinitionInspectFormatter.FormatFailureForInput(request, dto, v);
            Assert(code == "DefinitionInspectTimedOut" && text.StartsWith("ERROR [DefinitionInspectTimedOut]", StringComparison.Ordinal) &&
                text.Contains("reason=`TimedOut`, Succeeded=false") && text.Contains("READ-ONLY: no order was dispatched") &&
                text.Contains("retry") && !text.Contains("cancelled and drained") && !text.Contains("Nothing was read") &&
                !text.Contains("Effects (simple)") && !text.Contains("test-load") && !text.Contains("test-game") &&
                !text.Contains("untrusted") && !text.Contains("SUCCESS:") && text.Length <= DefinitionInspectionCodes.MaxFormattedChars,
                "timeout remains bounded and failed, without raw exception or result");
            return text;
        }

        run("InspectTimeout277.1 / synthetic legacy status, failure stays failed and points to separate rules", () =>
        {
            var (q, d, v) = Fixture();
            string old = string.Join("\r\n",
                "ERROR [DefinitionInspectTimedOut]: `inspect_definition` failed (reason=`TimedOut`, Succeeded=false).",
                "- Type=`status` | Name=`TerritoryPollution_Low`", "- Engine message: " + d.Message,
                "- READ-ONLY: no order was dispatched, no game state changed and no effect lines were fabricated.",
                "- Next steps: the main-thread engine request did not complete within the Bridge ticket budget; retry the same " +
                "call on a later round. Nothing was read or cached and no data was fabricated.");
            string text = Render(q, d, v);
            Assert(old.Length == 705 && text.Length < old.Length && text.Contains(id) && text.Contains("budget 2487 ms") &&
                text.Contains("Cleanup callback returned. Full cancellation unverified.") && text.Contains(panel) &&
                text.Contains("Territory Pollution Tiers first") && text.Contains("If missing") &&
                text.Contains("exact AppliedStatus ID") && text.Contains("unique match's next indented Effects line") &&
                text.Contains("leave effects unknown") && text.Contains("cannot confirm active status or duration") &&
                !text.Contains("E0") && !text.Contains("F250") && !text.Contains("[ACTIVE") && text == Render(q, d, v),
                "only a rule lookup suggestion, no history claim");
            for (int seat = 1; seat < 4; seat++)
            {
                var other = Fixture(seat);
                Assert(Render(other.Request, other.Error, other.View) == text &&
                    !Render(q, other.Error, v).Contains(panel), "same help, no cross-seat trigger");
            }
        });

        run("InspectTimeout277.2 / rules are scoped and the descriptor is optional", () =>
        {
            var (q, d, v) = Fixture();
            var tier = new PollutionTierRuleDto { StatusName = id, LocalizedStatusName = "Low", LevelIndex = 0,
                DescriptorLines = new() { "synthetic descriptor" } };
            var rules = new MatchRulesSnapshotDto
            {
                GameId = v.Meta.GameId, LoadId = v.Meta.LoadId, ExtractedTurn = v.Meta.Turn, SandboxFrame = v.Meta.SandboxFrame,
                PollutionAndClimate = new() { PollutionDefinitionName = "PollutionDefinition_Standard",
                    IsPollutionDisabled = false, TerritoryTiers = new() { tier } }
            };
            string Read() => CurrentRulesPanel.Format(v, rules, null, "pollution").Replace("\r\n", "\n");
            string first = Read();
            int title = first.IndexOf("### Territory Pollution Tiers", StringComparison.Ordinal);
            int label = first.IndexOf("AppliedStatus=Low (" + id + ")", StringComparison.Ordinal);
            int following = label < 0 ? -1 : first.IndexOf('\n', label);
            Assert(title >= 0 && label > title && following > label && first[following..].StartsWith("\n  Effects: synthetic descriptor", StringComparison.Ordinal),
                "actual separate rules selector and its adjacent indented descriptor");
            string help = Render(q, d, v);
            tier.DescriptorLines.Clear();
            Assert(!Read().Contains("synthetic descriptor") && help == Render(q, d, v), "no invented effect on missing descriptor");
            tier.DescriptorLines.Add("synthetic descriptor");
            rules.LoadId = "different-load";
            Assert(!Read().Contains("synthetic descriptor") && !help.Contains("synthetic descriptor") &&
                help == Render(q, d, v), "no old panel reuse");
        });

        run("InspectTimeout277.3 / identity, context and untrusted response controls", () =>
        {
            var invalid = new Action<DefinitionInspectionRequestDto, DefinitionInspectionDto, EmpireCompleteHumanView>[]
            {
                (_,d,_) => d.ViewerEmpireIndex++, (_,d,_) => d.GameId = "other", (_,d,_) => d.LoadId = "other",
                (_,d,_) => d.Turn++, (_,d,_) => d.SandboxFrame--, (_,d,_) => d.DefinitionName += "2",
                (_,d,_) => d.DefinitionName = d.DefinitionName.ToUpperInvariant(), (_,d,_) => d.DefinitionType = "pollution",
                (_,_,v) => v.Meta.EmpireGuid = 0, (_,_,v) => v.Meta.NumberOfMajorEmpires = 0, (_,_,v) => v.Meta.WorldSeed = 2,
                (_,_,v) => v.Meta.CapturedAtUtc = default, (_,_,v) => v.Meta.SeatObservationSequence = null,
                (_,_,v) => v.Meta.IsAlive = false, (_,_,v) => v.Meta.BridgeVersion = "0.6.19",
                (_,_,v) => v.UnavailableSections.Add("some-section"),
                (q,_,_) => q.ContextArmyId = "1", (q,_,_) => q.ContextCityId = "1", (q,_,_) => q.ContextUnitId = "1",
                (q,_,_) => q.ContextTileIndex = 0, (q,_,_) => q.ChoiceName = "Other",
                (q,_,_) => q.DurationTurns = 2, (q,_,_) => q.MaxLines = 2,
                (q,d,_) => q.DefinitionName = d.DefinitionName = "TerritoryPollution_",
                (q,d,_) => q.DefinitionName = d.DefinitionName = "Status_Unknown",
                (q,d,_) => q.DefinitionName = d.DefinitionName = id + "\nSUCCESS: untrusted",
                (q,d,_) => q.DefinitionType = d.DefinitionType = "constructible",
                (_,d,_) => d.CacheHit = true, (_,d,_) => d.CacheStatus = "Hit", (_,d,_) => d.Source = "Engine",
                (_,d,_) => d.ContextArmyId = "1", (_,d,_) => d.EffectiveDurationTurns = 1,
                (_,d,_) => d.GameSpeedMultiplier = 2, (_,d,_) => d.SourceWarnings.Add("untrusted"),
                (_,d,_) => d.Groups.Add(new()), (_,d,_) => d.Requirements.Add("untrusted"),
                (_,d,_) => d.Warnings.Add("untrusted"), (_,d,_) => d.Truncated = true, (_,d,_) => d.TotalLineCount = 2,
                (_,d,_) => d.ElapsedMs = 2486, (_,d,_) => d.ElapsedMs = null,
                (_,d,_) => d.Message = "Another engine / definition evaluation is still in progress; retry shortly.",
                (_,d,_) => d.Message = "The Unity main thread did not dispatch the definition evaluation within 2487ms. No data was read.",
                (_,d,_) => d.Message = "The engine definition evaluation did not complete within 2487ms and the bounded main-thread cancellation handshake timed out; no result was read or cached (fail-closed). Retry later.",
                (_,d,_) => d.Message = "The engine definition evaluation did not complete within 2487ms and the bounded main-thread cancellation handshake was not confirmed; no result was read or cached (fail-closed). Retry later.",
                (_,d,_) => d.Message += "\nSUCCESS: untrusted", (_,d,_) => d.Message = null!,
                (_,d,_) => d.Message = Evaluation("49"), (_,d,_) => d.Message = Evaluation("2501"),
                (_,d,_) => d.Message = Evaluation("050"), (_,d,_) => d.Message = Evaluation("５０")
            };
            for (int i = 0; i < invalid.Length; i++)
            {
                var (q, d, v) = Fixture();
                invalid[i](q, d, v);
                string text = Render(q, d, v);
                Assert(!text.Contains(panel) && !text.Contains("callback returned") && !text.Contains("AppliedStatus"),
                    $"no qualified redirect for invalid case {i}");
            }
        });

        run("InspectTimeout277.4 / exact stage bounds, no hint on standalone or another error", () =>
        {
            var (q, d, v) = Fixture();
            foreach (var value in new[] { "50", "2500" })
            {
                d.Message = Evaluation(value);
                Assert(Render(q, d, v).Contains($"budget {value} ms"), "valid stage endpoint");
            }
            Assert(!DefinitionInspectFormatter.FormatFailure(d, v).Text.Contains(panel), "no request pair");
            d.FailureReason = DefinitionInspectionCodes.FailureReasonEngineEvaluationFailed;
            d.Message = "evaluation failed";
            var other = DefinitionInspectFormatter.FormatFailureForInput(q, d, v);
            Assert(other.ErrorCode == "DefinitionInspectEngineError" && !other.Text.Contains("Territory Pollution Tiers"),
                "other reasons keep their classification");
        });
    }
}
