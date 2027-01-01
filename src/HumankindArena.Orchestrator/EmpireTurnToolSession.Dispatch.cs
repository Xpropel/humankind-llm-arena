using System.Diagnostics;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    private static IReadOnlyDictionary<string, ITurnToolHandler> BuildHandlerRegistry()
    {
        var handlers = new ITurnToolHandler[]
        {
            new InspectionAndMetaToolHandler(),
            new EditableQueueToolHandler(),
            new SimulationOrderToolHandler()
        };
        var map = new Dictionary<string, ITurnToolHandler>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in handlers)
        {
            foreach (var name in h.HandledTools)
                map[name] = h;
        }
        return map;
    }

    internal static List<(bool IsParallelReadOnlyBatch, List<LlmToolCall> Calls)> PartitionNonTerminalCallsIntoExecutionGroups(
        IReadOnlyList<LlmToolCall> nonTerminalCalls)
    {
        var groups = new List<(bool IsParallelReadOnlyBatch, List<LlmToolCall> Calls)>();
        if (nonTerminalCalls == null || nonTerminalCalls.Count == 0)
            return groups;

        int i = 0;
        while (i < nonTerminalCalls.Count)
        {
            string name = (nonTerminalCalls[i].Name ?? string.Empty).Trim();
            if (ParallelSafeReadOnlyTools.Contains(name))
            {
                var run = new List<LlmToolCall> { nonTerminalCalls[i] };
                int j = i + 1;
                while (j < nonTerminalCalls.Count &&
                       ParallelSafeReadOnlyTools.Contains((nonTerminalCalls[j].Name ?? string.Empty).Trim()))
                {
                    run.Add(nonTerminalCalls[j]);
                    j++;
                }
                groups.Add((run.Count >= 2, run));
                i = j;
            }
            else
            {
                groups.Add((false, new List<LlmToolCall> { nonTerminalCalls[i] }));
                i++;
            }
        }
        return groups;
    }

    private bool TryReserveNonTerminalToolDispatch(
        LlmToolCall tc,
        EmpireCompleteHumanView view,
        out ToolSpec? spec,
        out Dictionary<string, string> args,
        out ITurnToolHandler? handler,
        out ToolProcessOutcome? immediateReject)
    {
        string rawName = (tc.Name ?? string.Empty).Trim();
        var emptyAudited = new List<(GameActionCommandDto Cmd, GameActionResultDto Res)>();
        handler = null;
        immediateReject = null;
        if (!TurnToolCatalog.TryParseArguments(rawName, tc.ArgumentsJson, out args))
        {
            spec = null;
            immediateReject = new(false, "ERROR [InvalidArguments] Supply one JSON object with unique keys. No tool executed.",
                emptyAudited, view, "InvalidArguments");
            return false;
        }

        if (!TurnToolCatalog.TryGetSpec(rawName, out spec))
        {
            immediateReject = new ToolProcessOutcome(false, "ERROR [UnknownTool] Use a function in your current menu.", emptyAudited, view, "UnknownTool");
            return false;
        }

        if (_config.RequireManualBattles &&
            (MilitaryOrderArguments.AutomationRequested(spec.Name, args) || IsManualBattleInstantPreviewBlocked(spec.Name, args)))
        {
            string msg = IsManualBattleInstantPreviewBlocked(spec.Name, args)
                ? "ERROR [ManualBattles]: Instant battle preview is disabled in manual-battle mode. Do not retry."
                : "ERROR [ManualBattles]: This experiment requires your own combat decisions.";
            immediateReject = new ToolProcessOutcome(false, msg, emptyAudited, view, "ManualBattles");
            return false;
        }
        if (!CombatInputAllowed(spec.Name, args, view))
        {
            // Explain a proven pause only after the unchanged per-battle permission check.
            string? paused = spec.Name=="battle_command" && view.Meta.EmpireIndex==_empireIndex && view.Meta.Turn==_turn &&
                args.TryGetValue("action",out var action) &&
                (action is "confirm" or "retreat" or "instant" or "surrender" or "ack" || TacticalRules.IsTactical(action)) &&
                ulong.TryParse(args.GetValueOrDefault("battleId"),System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,out var id) &&
                args["battleId"]==id.ToString(System.Globalization.CultureInfo.InvariantCulture) &&
                BattleTurnPause.Current(view,TacticalRules.Find(view,id))
                ? $"ERROR [BattleSelectionUnavailable] T{_turn} battle {id}. {BattleTurnPause.Notice} No order sent." : null;
            immediateReject = new ToolProcessOutcome(false,
                paused ?? (
                spec.Name=="siege_command" && args.Count==2 &&
                    string.Equals(args.GetValueOrDefault("action")?.Trim(),"continue",StringComparison.OrdinalIgnoreCase)
                    ? "ERROR [BattleSelectionUnavailable] No order sent. Use continue only when listed for this siege. "+
                      "Waiting outside that window needs no siege order. Check the current battle phase and any required input."
                    : "ERROR [BattleSelectionUnavailable] Refresh the current actions for that battle."),
                emptyAudited, view, "BattleSelectionUnavailable");
            return false;
        }
        if (_replyOnly && (!AllowedClosingTool(spec.Name) || !PlayerReplyScope.Allows(spec, args, view)))
        {
            immediateReject = new ToolProcessOutcome(false,
                "ERROR [StrategicInputClosed]: Only inspect, answer this seat's outstanding same-turn choices, or finish the response.",
                emptyAudited, view, "StrategicInputClosed");
            return false;
        }
        _toolCallCounts.TryGetValue(spec.Name, out int prevCalls);
        if (spec.QuotaReached(prevCalls))
        {
            immediateReject = new ToolProcessOutcome(false, $"ERROR [MaxCallsExceeded]: Tool `{spec.Name}` reached its per-turn call limit ({spec.MaxCallsPerTurn}/turn).", emptyAudited, view, "MaxCallsExceeded");
            return false;
        }
        _toolCallCounts[spec.Name] = prevCalls + 1;

        if (spec.Cardinality == ToolCardinalityKind.OncePerTurnGlobal && _ctx.SucceededOnceGlobal.Contains(spec.Name))
        {
            immediateReject = new ToolProcessOutcome(false, $"ERROR [OncePerTurnLimit]: `{spec.Name}` already succeeded earlier this turn and can only be executed ONCE per turn.", emptyAudited, view, "OncePerTurnLimit");
            return false;
        }

        string targetScopeKey = ToolSessionContext.BuildTargetScopeKey(spec, args);
        if (spec.Cardinality == ToolCardinalityKind.OncePerTargetPerTurn &&
            !string.IsNullOrEmpty(targetScopeKey) &&
            _ctx.SucceededOnceTargets.Contains(targetScopeKey))
        {
            immediateReject = new ToolProcessOutcome(false, $"ERROR [OncePerTargetLimit]: `{spec.Name}` was already executed for `{targetScopeKey}` this turn.", emptyAudited, view, "OncePerTargetLimit", targetScopeKey);
            return false;
        }

        if (!HandlersByTool.TryGetValue(rawName, out handler) && !HandlersByTool.TryGetValue(spec.Name, out handler))
        {
            immediateReject = new ToolProcessOutcome(false, $"ERROR [NoHandlerRegistered]: No ITurnToolHandler registered for `{spec.Name}`.", emptyAudited, view, "NoHandlerRegistered");
            return false;
        }

        return true;
    }

    private async Task<ToolProcessOutcome> DispatchNonTerminalToolAsync(
        LlmToolCall tc,
        EmpireCompleteHumanView view,
        EditableQueueToolHandler.DecisionQueues decisionQueues, SurrenderDecision terms,
        CancellationToken ct)
    {
        if (!TryReserveNonTerminalToolDispatch(tc, view, out var spec, out var args, out var handler, out var immediateReject))
            return immediateReject!;

        if (decisionQueues.CheckBuyout(tc.Id, spec!, args, view) is { } stale) return stale;
        if (handler is SimulationOrderToolHandler && spec!.Name=="army_upkeep" &&
            view.Meta.EmpireIndex==_empireIndex && view.Meta.Turn==_turn &&
            _reviewedRoutes?.Check(tc,args,view) is {} routeStop) return routeStop;
        if (handler is EditableQueueToolHandler editor)
            return await editor.ExecuteSelectionAsync(_ctx, tc, spec!, args, view, decisionQueues, ct);
        if (handler is SimulationOrderToolHandler orders && spec!.Name is ("surrender_terms" or "diplomacy" or "trade_buy"))
        {
            var result=await orders.ExecuteDecisionAsync(_ctx,tc,spec,args,view,terms,ct);
            return spec.Name=="trade_buy" && result is {Succeeded:false,ErrorCode:SurrenderDecision.TradeRoadReviewRequired,AuditedActions.Count:0}
                ? result with {TargetKey=ToolSessionContext.BuildTargetScopeKey(spec,args)}
                : result;
        }
        if (ParallelSafeReadOnlyTools.Contains(tc.Name) && string.Equals(tc.Name,spec!.Name,StringComparison.OrdinalIgnoreCase))
            return await ExecuteQueryAsync(tc,spec,view,()=>handler!.ExecuteAsync(_ctx,tc,spec,args,view,ct),ct);
        return await handler!.ExecuteAsync(_ctx, tc, spec!, args, view, ct);
    }

    private static string FirstLineSummary(string? text, int maxChars)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        string first = text.Split('\n')[0].Trim();
        return first.Length <= maxChars ? first : first[..(maxChars - 3)] + "...";
    }

    internal static void EnsureNonEmptyParseError(ParsedTurnDecision d, LlmStreamCallResult res, bool complete, string? inputError)
    {
        d.ParseSucceeded = d.ParseSucceeded && complete && inputError == null;
        if (d.ParseSucceeded || !string.IsNullOrWhiteSpace(d.ParseError)) return;
        if (!string.IsNullOrWhiteSpace(inputError)) { d.ParseError = inputError; return; }
        if (!string.IsNullOrWhiteSpace(res.ErrorMessage)) { d.ParseError = res.ErrorMessage; return; }
        d.ParseError = !string.IsNullOrWhiteSpace(res.FinalTransportStage)
            ? $"Incomplete or failed model response ({res.FinalTransportStage}, HTTP={res.HttpStatusCode})."
            : "Incomplete or unparseable model response (no tool call envelope or error detail returned).";
    }

    private static ParsedTurnDecision BuildAuditParsedSummary(LlmStreamCallResult res)
    {
        var d = new ParsedTurnDecision { ParseSucceeded = res.Succeeded };
        foreach (var tc in res.ToolCalls)
        {
            if (!TurnToolCatalog.TryParseArguments(tc.Name, tc.ArgumentsJson, out var p))
            {
                d.ParseSucceeded = false;
                d.ParseError = "Invalid or duplicate tool arguments. No calls executed.";
                d.Commands.Clear();
                d.ConsultManualTopics.Clear();
                return d;
            }
            if (tc.Name.Equals("view_panel", StringComparison.OrdinalIgnoreCase) && p.TryGetValue("tab", out string? tab))
                d.ConsultManualTopics.Add($"panel:{tab}");
            else if (tc.Name.Equals("read_manual", StringComparison.OrdinalIgnoreCase) && p.TryGetValue("topic", out string? top))
                d.ConsultManualTopics.Add($"manual:{top}");
            else if (tc.Name.StartsWith("map_", StringComparison.OrdinalIgnoreCase) &&
                     !tc.Name.Equals("map_ping", StringComparison.OrdinalIgnoreCase))
                d.ConsultManualTopics.Add(tc.Name);
            else
                d.Commands.Add(new GameActionCommandDto { ActionId = tc.Id, ActionType = tc.Name, Parameters = p });
        }
        return d;
    }

    private static string FormatToolCallsForArchive(List<LlmToolCall> calls)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// Native OpenAI Tool Calls Invoked:");
        foreach (var c in calls)
            sb.AppendLine($"- {c.Name} [{c.Id}]: {c.ArgumentsJson}");
        return sb.ToString().Trim();
    }
}
