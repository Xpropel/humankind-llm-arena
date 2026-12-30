using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    // The schema lists a union, but a command is valid only for its own battle.
    private static SortedDictionary<ulong,List<string>> CurrentCombatOptions(string name, EmpireCompleteHumanView v,
        HashSet<string>? required)
    {
        var result=new SortedDictionary<ulong,List<string>>();
        int me=v.Meta.EmpireIndex;
        if (name=="battle_command")
        {
            foreach (var b in v.Military.ActiveBattles)
            {
                if (b.BattleGuid==0 || b.ViewerTurn?.EmpireIndex!=me ||
                    required!=null && !required.Contains(b.BattleGuid.ToString()))continue;
                var actions=EnginePanelInspector.EvaluateLiveBattleDecision(b,me,true).AllowedBattleCommands;
                if (actions.Count>0)result[b.BattleGuid]=actions;
            }
        }
        else if(name=="siege_command")
        {
            foreach (var siege in v.Military.ActiveSieges)
            {
                if (siege.BattleGuid==0)continue;
                var actions=EnginePanelInspector.EvaluateLiveSiegeDecision(siege,v).AllowedSiegeCommands;
                if (actions.Count>0)result[siege.BattleGuid]=actions;
            }
        }
        return result;
    }

    internal static bool CombatInputAllowed(string name,Dictionary<string,string> args,EmpireCompleteHumanView view)
    {
        if(name is not ("battle_command" or "siege_command") ||
            !PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))return true;
        return ulong.TryParse(args.GetValueOrDefault("battleId"),NumberStyles.None,
                CultureInfo.InvariantCulture,out var id) &&
            CurrentCombatOptions(name,view,null).TryGetValue(id,out var allowed) &&
            args.TryGetValue("action",out var action) &&
            allowed.Contains(action.Trim().ToLowerInvariant());
    }

    // G11 (SR-29r2): In multi-call battle_command responses, halt remaining commands for any battle
    // once an earlier command executed (or became PendingOrUnverified) and could alter occupancy or sight.
    // Returns explicit per-item Executed / HaltedForRefresh / Rejected breakdown without substituting targets.
    internal sealed class BattleCommandBatchTracker
    {
        private readonly bool _enabled;
        private readonly Dictionary<ulong, (string CallId, string Action)> _mutatedBattles = new();
        private readonly List<(string CallId, string Status)> _items = new();

        private BattleCommandBatchTracker(bool enabled) => _enabled = enabled;

        internal static BattleCommandBatchTracker Create(IReadOnlyList<LlmToolCall> nonTerminalCalls)
        {
            int count = 0;
            if (nonTerminalCalls != null)
            {
                foreach (var tc in nonTerminalCalls)
                {
                    if (IsBattleCommand(tc)) count++;
                }
            }
            return new BattleCommandBatchTracker(count >= 2);
        }

        private static bool IsBattleCommand(LlmToolCall tc) =>
            string.Equals((tc?.Name ?? string.Empty).Trim(), "battle_command", StringComparison.OrdinalIgnoreCase);

        private static (ulong BattleGuid, string Action) ParseHeader(LlmToolCall tc)
        {
            if (!TurnToolCatalog.TryParseArguments(tc.Name ?? string.Empty, tc.ArgumentsJson, out var args))
                return (0UL, "invalid_args");
            ulong.TryParse(args.GetValueOrDefault("battleId"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong bGuid);
            string action = (args.GetValueOrDefault("action") ?? string.Empty).Trim().ToLowerInvariant();
            if (action.Length == 0) action = "unspecified";
            return (bGuid, action);
        }

        private static string Stamp(EmpireCompleteHumanView view) =>
            view?.Meta == null
                ? string.Empty
                : (view.Meta.SeatObservationSequence is long s
                    ? $"[SeatObsSeq={s}, Frame=F{view.Meta.SandboxFrame}]"
                    : $"[Frame=F{view.Meta.SandboxFrame}]");

        // Echo an explicit selection, never infer an enemy or a hidden
        // destination from a rejected call. Names and coordinates come
        // only from typed, in-range arguments belonging to this participant.
        private static string RequestedSelection(LlmToolCall tc,EmpireCompleteHumanView view,ulong battle)
        {
            if(battle==0 || view?.Meta is not {EmpireIndex:>=0} m || view.UnavailableSections?.Count!=0 ||
                view.Military?.ActiveBattles?.Where(b=>b?.BattleGuid==battle).Take(2).ToArray() is not [var b] ||
                b.ViewerTurn?.OwnContenderVerified!=true || b.ViewerTurn.EmpireIndex!=m.EmpireIndex ||
                !TacticalGuard.Participant(b,m.EmpireIndex) || b.Report?.Available!=true ||
                !TurnToolCatalog.TryParseArguments(tc.Name??"",tc.ArgumentsJson,out var args) ||
                !ulong.TryParse(args.GetValueOrDefault("battleUnitId"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
                id==0 || b.Report.Units?.Where(u=>u?.BattleUnitGuid==id).Take(2).ToArray() is not [var own] ||
                own.EmpireIndex!=m.EmpireIndex)return "";
            string label=$" requested battleUnitId={id}";
            if(!int.TryParse(args.GetValueOrDefault("x"),NumberStyles.None,CultureInfo.InvariantCulture,out int x) ||
                !int.TryParse(args.GetValueOrDefault("y"),NumberStyles.None,CultureInfo.InvariantCulture,out int y) ||
                x>=m.WorldWidth || y>=m.WorldHeight)return label;
            return label+$" cell=({x},{y})";
        }

        private string FormatBreakdown()
        {
            string Group(string status)
            {
                var ids = _items.Where(x => x.Status == status).Select(x => x.CallId).ToList();
                return ids.Count == 0 ? "none" : string.Join(",", ids);
            }
            return $"Executed=[{Group("Executed")}] | HaltedForRefresh=[{Group("HaltedForRefresh")}] | Rejected=[{Group("Rejected")}]"+
                $" | PendingOrUnverified=[{Group(OrderAudit.Pending)}]";
        }

        internal ToolProcessOutcome? TryHalt(LlmToolCall tc, EmpireCompleteHumanView currentView)
        {
            if (!_enabled || !IsBattleCommand(tc))
                return null;
            var (battleGuid, action) = ParseHeader(tc);
            if (battleGuid == 0UL || !_mutatedBattles.TryGetValue(battleGuid, out var prior))
                return null;
            _items.Add((tc.Id, "HaltedForRefresh"));
            string msg =
                $"ERROR [HaltedForRefresh]: `battle_command` for `battleId={battleGuid}` (`{action}`){RequestedSelection(tc,currentView,battleGuid)} was NOT sent because earlier `{prior.CallId}` (`{prior.Action}`) altered or may have altered this battle's occupancy/visibility {Stamp(currentView)}. " +
                $"Refresh `battle:{battleGuid}` before issuing another order (never substitutes targets automatically). BatchBreakdown: {FormatBreakdown()}";
            return new ToolProcessOutcome(false, msg, new(), currentView, "HaltedForRefresh", "military");
        }

        internal ToolProcessOutcome RecordOutcome(LlmToolCall tc, ToolProcessOutcome outcome, EmpireCompleteHumanView currentView)
        {
            if (!_enabled || !IsBattleCommand(tc) || outcome.ErrorCode == "HaltedForRefresh")
                return outcome;
            var (battleGuid, action) = ParseHeader(tc);
            bool pendingMutated=outcome.AuditedActions.Any(a=>IsManualTacticalActionType(a.Cmd.ActionType) &&
                OrderAudit.Kind(a.Res)==OrderAudit.Pending);
            bool executed=!pendingMutated && outcome.AuditedActions.Any(a=>IsManualTacticalActionType(a.Cmd.ActionType) &&
                OrderAudit.Kind(a.Res)==OrderAudit.Applied);
            string status=pendingMutated?OrderAudit.Pending:executed?"Executed":"Rejected";
            _items.Add((tc.Id,status));
            if(battleGuid!=0 && (executed || pendingMutated) && !_mutatedBattles.ContainsKey(battleGuid))
                _mutatedBattles[battleGuid]=(tc.Id,action);
            string subject=RequestedSelection(tc,currentView,battleGuid);
            string rejection=status=="Rejected"?$", Code=`{outcome.ErrorCode}`":"";
            string caution=pendingMutated?" Settlement unverified. Check current state before any retry.":"";
            string note=$"\n[BattleBatch: {status} ({tc.Id}, `{action}`{rejection}){subject} {Stamp(currentView)}.{caution} | BatchBreakdown: {FormatBreakdown()}]";
            return outcome with { Feedback = outcome.Feedback + note };
        }
    }
}
