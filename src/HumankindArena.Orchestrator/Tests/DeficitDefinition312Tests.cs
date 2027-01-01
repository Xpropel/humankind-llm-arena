using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDeficitDefinition312Tests(Action<string, Action> run)
    {
        const string city = "Status_City_Bankruptcy";
        const string rules = "view_panel(tab=\"rules\",targetId=\"stability_revolution\")";
        const string ledger = "view_panel(tab=\"economy\")";
        const string name = "inspect_definition";
        const string code = "DefinitionNotFound";

        static EmpireCompleteHumanView Page()
        {
            var view = CivicComparisonView();
            var m = view.Meta;
            m.BridgeVersion = "0.6.20"; m.SandboxFrame = 15; m.WorldSeed = null; m.IsAlive = true;
            m.SeatObservationSequence = 9; m.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddHours(2);
            view.UnavailableSections.Clear();
            return view;
        }

        static DefinitionInspectionDto Missing(EmpireCompleteHumanView view, string id) => new()
        {
            DefinitionType = "status", DefinitionName = id, FailureReason = code, Succeeded = false,
            Message = "Synthetic engine lookup. " + new string('x', 917),
            GameId = view.Meta.GameId, LoadId = view.Meta.LoadId, Turn = view.Meta.Turn,
            SandboxFrame = view.Meta.SandboxFrame, ViewerEmpireIndex = view.Meta.EmpireIndex
        };

        // The in-memory transport counts every attempted read. The user must
        // remain free to read either panel later, without a second automatic call.
        static ToolProcessOutcome Inspect(EmpireCompleteHumanView view, object input, DefinitionInspectionDto reply, int expectedReads)
        {
            var wire = new DefinitionReplyHandler { Meta = view.Meta, Response = () => Task.FromResult(reply) };
            using var http = new HttpClient(wire) { BaseAddress = new Uri("http://test.invalid") };
            using var bridge = new BridgeApiClient(http);
            BindDefinitionTest(bridge, view.Meta);
            var ctx = new ToolSessionContext(view.Meta.Turn, view.Meta.EmpireIndex, new(), bridge, null!, null!);
            string json = JsonSerializer.Serialize(input);
            var result = new InspectionAndMetaToolHandler().ExecuteAsync(ctx,
                new() { Id = "inspection", Name = name, ArgumentsJson = json }, TurnToolCatalog.AllSpecs[name],
                TurnToolCatalog.ParseArgumentsToStringMap(name, json), view, CancellationToken.None).GetAwaiter().GetResult();
            Assert(wire.Calls == expectedReads && (expectedReads == 0 || wire.Pinned) &&
                result.AuditedActions.Count == 0 && ReferenceEquals(view, result.UpdatedView),
                "A definition hint made a second request, changed the view or posted an order.");
            return result;
        }

        run("DeficitDefinition312. Exact status misses preserve the error and point to the treasury", () =>
        {
            foreach (string id in new[] { city, "Status_Bankruptcy", "Status_Empire_Bankruptcy" })
            foreach (int? limit in new int?[] { null, 1, 36, 500 })
            {
                var v = Page();
                var reply = Missing(v, id);
                if (limit == 36) reply.SandboxFrame++;
                var input = new Dictionary<string, object> { ["definitionType"] = "status", ["definitionName"] = id };
                if (limit.HasValue) input.Add("maxLines", limit.Value);
                var outcome = Inspect(v, input, reply, 1);
                string prior = DefinitionInspectFormatter.FormatFailure(reply, v).Text;
                int split = prior.LastIndexOf("- Next steps: ", StringComparison.Ordinal);
                string text = outcome.Feedback;
                Assert(!outcome.Succeeded && outcome.ErrorCode == code && outcome.TargetKey == "status:" + id &&
                    split > 0 && text.StartsWith(prior[..split] + "- Next steps: ", StringComparison.Ordinal) &&
                    text.Contains("Succeeded=false") && text.Contains("no order was dispatched") &&
                    text.Contains("Engine message: " + reply.Message) && text.Length < prior.Length &&
                    text.Length <= DefinitionInspectionCodes.MaxFormattedChars && text.Contains(rules) && text.Contains(ledger) &&
                    text.Contains(TreasuryReading.Effect + "\u0060 is a treasury effect with no independent status duration.") &&
                    !text.Contains("omit any") && !text.Contains("Money now") && !text.Contains("SUCCESS:"),
                    "The lookup changed the signed failure facts, invented a balance or repeated the status guess.");
            }
        });

        run("DeficitDefinition312. Aliases, extra selectors and malformed line limits keep the ordinary path", () =>
        {
            var v = Page();
            foreach (var input in new object[]
            {
                new { definitionType = "status", definitionName = "GameEffect_Status_City_Bankruptcy" },
                new { definitionType = "status", definitionName = city + " " },
                new { definitionType = "status", definitionName = city, page = 1 },
                new { definitionType = "status", definitionName = city, durationTurns = 2 },
                new { definitionType = "status", definitionName = "Status_Settlement_Bankruptcy" },
                new { definitionType = "status", definitionName = "Status_Bankrupt" },
                new { definitionType = "status", definitionName = "Status_Empire_BankruptcyExtra" },
                new { definitionType = "status", definitionName = city.ToLowerInvariant() },
                new { definitionType = "unit", definitionName = city }
            })
            {
                var parsed = TurnToolCatalog.ParseArgumentsToStringMap(name, JsonSerializer.Serialize(input));
                var q = DefinitionInspectFormatter.BuildInspectionRequest(parsed, v).Request!;
                var reply = Missing(v, q.DefinitionName);
                reply.DefinitionType = q.DefinitionType;
                var normal = DefinitionInspectFormatter.FormatFailureForInput(q, reply, v);
                var outcome = Inspect(v, input, reply, 1);
                Assert(!outcome.Succeeded && outcome.ErrorCode == code && outcome.Feedback == normal.Text &&
                    !outcome.Feedback.Contains(rules), "An unrequested name or context gained a treasury hint.");
            }
            foreach (int maxLines in new[] { 0, 501 })
            {
                var rejected = Inspect(v, new { definitionType = "status", definitionName = city, maxLines }, Missing(v, city), 0);
                Assert(!rejected.Succeeded && rejected.ErrorCode == "InvalidMaxLines" && !rejected.Feedback.Contains(rules),
                    "A rejected display budget reached the engine.");
            }
        });

        run("DeficitDefinition312. Stale, ambiguous and incomplete failures remain unclassified", () =>
        {
            var input = new { definitionType = "status", definitionName = city, maxLines = 28 };
            foreach (var change in new Action<DefinitionInspectionDto>[]
            {
                r => r.CacheHit = true, r => r.Message = "AmbiguousDefinition", r => r.FailureReason = "UnknownDefinition",
                r => r.FailureReason = "TimedOut", r => r.DefinitionName = city.ToLowerInvariant(),
                r => r.DefinitionName = "Status_Empire_Bankruptcy", r => r.ContextArmyId = "31",
                r => r.LoadId = "other", r => r.GameId = "other", r => r.Turn++, r => r.SandboxFrame--,
                r => r.ViewerEmpireIndex = 0
            })
            {
                var v = Page();
                var dto = Missing(v, city);
                change(dto);
                var outcome = Inspect(v, input, dto, 1);
                Assert(!outcome.Succeeded && !outcome.Feedback.Contains(rules) && !outcome.Feedback.Contains(ledger),
                    "A failed scope check, alternate diagnosis or different card triggered guidance.");
            }
            foreach (var change in new Action<EmpireCompleteHumanView>[]
            {
                v => v.Meta.BridgeVersion = "0.6.19", v => v.Meta.IsAlive = false, v => v.UnavailableSections.Add("Economy")
            })
            {
                var v = Page();
                change(v);
                var outcome = Inspect(v, input, Missing(v, city), 1);
                Assert(!outcome.Succeeded && !outcome.Feedback.Contains(rules), "Incomplete or legacy evidence gained a new hint.");
            }
        });

        run("DeficitDefinition312. Real status cards and the local treasury effect retain distinct behavior", () =>
        {
            var v = Page();
            var found = Missing(v, city);
            found.Succeeded = true; found.FailureReason = ""; found.Message = ""; found.Source = "Engine";
            found.Groups.Add(new() { SimpleEffectLines = { "Synthetic effect line" } });
            var card = Inspect(v, new { definitionType = "status", definitionName = city }, found, 1);
            Assert(card.Succeeded && card.Feedback.Contains("Synthetic effect line") && !card.Feedback.Contains(rules),
                "A successful definition was redirected.");
            var local = Inspect(v, new { definitionType = "status", definitionName = TreasuryReading.Effect }, found, 0);
            Assert(local.Succeeded && local.Feedback.Contains("This is a treasury effect.") &&
                local.Feedback.Contains("no independent status duration") && !local.Feedback.Contains(rules),
                "The existing local treasury card was changed or fetched from the bridge.");
            var m = v.Meta;
            var scoped = new MatchRulesSnapshotDto { GameId = m.GameId, LoadId = m.LoadId, ExtractedTurn = m.Turn, SandboxFrame = m.SandboxFrame };
            string panel = CurrentRulesPanel.Format(v, scoped, null, "stability_revolution");
            Assert(CurrentRulesPanel.SupportsSection("stability_revolution") &&
                panel.Contains("Money Deficit & Bankruptcy Predicate") && panel.Contains(TreasuryReading.Effect) &&
                panel.Contains("MoneyStock < 0"), "The suggested rules section lost the treasury predicate.");
        });
    }
}
