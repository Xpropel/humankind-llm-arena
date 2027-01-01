using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// A later move can resolve the army's error slot without testing its previous destination.
// Save only an earlier verified no-dispatch fact, never a suggested path or current prohibition.
internal sealed class EarlierMoveGoal
{
    private sealed record Observation(string Scope, ulong Empire, int Seat, int Turn, int Width, int Height,
        bool Wrap, ulong Actor, string Members, int Goal, int Horizon, int At, int LastFrame,
        long LastRead, DateTimeOffset Time, bool Changed, int? AwaitingMarker=null);

    private readonly Dictionary<ulong,Observation> rows = [];

    private static string? Members(EmpireCompleteHumanView v, ulong id, int? provisional=null)
    {
        if (FieldIdentity.Army(v,id) is not { OwnCondition.OwnRosterVerified: true, Units: { Count: >0 } units } army ||
            units.Count != army.UnitsTotalCount || FieldIdentity.Visible(v,army.TileIndex) is not {} origin ||
            (provisional==null ? origin.VisibleArmyGuid!=id : origin.VisibleArmyGuid!=0 || provisional!=army.TileIndex) ||
            v.Map.ExploredHexTiles.Count(h=>h?.VisibleArmyGuid==id)!=(provisional==null?1:0) ||
            units.Any(x=>x?.UnitGuid is not ulong n || !ViewerUnitFacts.TryLocate(v,n,out var owner,out _) || owner!=army))
            return null;
        return MarchReading.RosterOf(army);
    }

    private static bool StillFogged(Observation r, EmpireCompleteHumanView v, bool nextTurn=false, int? provisional=null)
    {
        var m = v.Meta;
        if (v.UnavailableSections is not { Count:0 } || m is not { IsAlive:true, WorldSeed:null,
                BridgeVersion:"0.6.20", SeatObservationSequence:>0 } ||
            m.EmpireIndex!=r.Seat || m.EmpireGuid!=r.Empire || (long)m.Turn!=r.Turn+(nextTurn?1L:0L) ||
            string.IsNullOrWhiteSpace(m.LoadId) || string.IsNullOrWhiteSpace(m.GameId) ||
            MarchReading.ScopeOf(m)!=r.Scope || m.WorldWidth!=r.Width || m.WorldHeight!=r.Height ||
            m.WorldWrap!=r.Wrap || m.CapturedAtUtc.Offset!=TimeSpan.Zero ||
            v.Map is not { HexTilesIncluded:true, ExploredHexTiles:{Count:>0} cells } map ||
            map.TotalWorldTiles!=(long)r.Width*r.Height || map.ExploredTileCount!=cells.Count ||
            cells.Any(c=>c==null) || Members(v,r.Actor,provisional)!=r.Members ||
            FieldIdentity.Army(v,r.Actor) is not {} a || a.TileIndex==r.Goal || a.GoToDestinationTileIndex==r.Goal)
            return false;
        if (r.AwaitingMarker is int arrived && (a.TileIndex!=arrived || r.LastFrame>=m.SandboxFrame ||
            r.Time>=m.CapturedAtUtc || !(m.SeatObservationSequence>r.LastRead)))return false;
        int x=r.Goal%r.Width, y=r.Goal/r.Width;
        return cells.Where(c=>c.TileIndex==r.Goal || c.Column==x && c.Row==y).Take(2).ToArray()
            is [{VisibilityState:"ExploredFogged"} cell] && cell.TileIndex==r.Goal && cell.Column==x && cell.Row==y;
    }

    // Exact reuse of the previous result view is valid. Two different times
    // cannot identify the same seat observation.
    private static bool Follows(Observation r, TurnMetaAndVictoryState m) =>
        m.SandboxFrame>=r.LastFrame &&
        (m.SeatObservationSequence>r.LastRead && m.CapturedAtUtc>r.Time ||
         m.SeatObservationSequence==r.LastRead && m.CapturedAtUtc==r.Time && m.SandboxFrame==r.LastFrame);

    // Carry-over history has its own length limit. Preserve the signed body and
    // the audit excerpt, and let the fog ledger see the original outcome first.
    internal string Reminder(LlmToolCall call, EmpireCompleteHumanView? input, ToolProcessOutcome outcome,
        ToolSessionContext context, ToolCallAuditLine tool, string delivered,
        string brief, string? routeHistory, bool primary)
    {
        string history = Record(call, input, outcome, context, brief, primary);
        if (call.Name == "move_army" && tool.ErrorCode == "PlayerPathUnavailable")
            history = SimulationOrderToolHandler.VisibleMoveMemory(call, input, outcome, context, tool,
                delivered, history, primary);
        return routeHistory != null && tool.PendingVerification && history == outcome.Feedback
            ? routeHistory : history;
    }

    public string Record(LlmToolCall call, EmpireCompleteHumanView? input, ToolProcessOutcome outcome,
        ToolSessionContext context, string fallback, bool primary)
    {
        if (call.Name!="move_army") return fallback;
        bool declined=primary && outcome.ErrorCode=="PlayerPathUnavailable" && !outcome.Succeeded;
        string detail=declined ? SimulationOrderToolHandler.FogMoveMemory(call,input,outcome,context) : fallback;
        if (!ulong.TryParse(outcome.TargetKey,NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) || id==0)
            return detail;
        rows.Remove(id,out var prior);
        if ((!declined && prior==null) || !primary || context.InputClosed || context.LastRefreshFailed || context.ReplyOnlyGuidance || context.AfterReady ||
            input?.Meta is not { SeatObservationSequence:>0 } m || m.EmpireIndex!=context.EmpireIndex || m.Turn!=context.Turn ||
            outcome.UpdatedView is not { Meta:{} end } after || end.SeatObservationSequence is not >0 ||
            !PlayerViewBoundary.SameFrameScope(input,after) || outcome.AuditedActions is not
                [{ Cmd:{ActionType:"move_army",Parameters:{Count:3} p} cmd, Res:{} ticket }] ||
            string.IsNullOrWhiteSpace(call.Id) || call.Id!=cmd.ActionId || ticket.ActionId!=cmd.ActionId ||
            ticket.ActionType!=cmd.ActionType || !int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,
                CultureInfo.InvariantCulture,out int goal) ||
            !int.TryParse(p.GetValueOrDefault("maxTurns"),NumberStyles.None,CultureInfo.InvariantCulture,out int horizon) ||
            horizon<=0 || !MarchReading.Selected(call.ArgumentsJson,p,id,goal,m.WorldWidth,m.WorldHeight))
            return detail;

        if (declined)
        {
            if (detail==outcome.Feedback || Members(input,id) is not {} members) return detail;
            var row=new Observation(MarchReading.ScopeOf(m),m.EmpireGuid,m.EmpireIndex,m.Turn,m.WorldWidth,m.WorldHeight,
                m.WorldWrap,id,members,goal,horizon,m.SandboxFrame,end.SandboxFrame,end.SeatObservationSequence.Value,
                end.CapturedAtUtc,false);
            if (StillFogged(row,input) && StillFogged(row,after)) rows[id]=row;
        }
        else if (prior!=null && prior.Goal!=goal && outcome.Succeeded && string.IsNullOrEmpty(outcome.ErrorCode) &&
            ticket is { Succeeded:true, IsTimeout:false, OrderType:"OrderGoTo", OrderResponse:"Valid",
                PostOrderResponse:"Valid", PostOrderResponseValue:1, OutcomeKind:OrderOutcomeKind.Applied,
                PathResultStatus:"Success", FailureCode:null } && ticket.EngineFailureFlags is not {Count:>0} &&
            Follows(prior,m) && end.SandboxFrame>m.SandboxFrame && end.CapturedAtUtc>m.CapturedAtUtc &&
            end.SeatObservationSequence>m.SeatObservationSequence && StillFogged(prior,input) &&
            FieldIdentity.Army(input,id)?.TileIndex!=goal && FieldIdentity.Army(after,id)?.TileIndex==goal)
        {
            // The roster can precede the destination marker. A zero flag at that exact
            // live tile requires a later independent sighting there before any reminder.
            var current=prior with {AwaitingMarker=null};
            int? wait=FieldIdentity.Visible(after,goal)?.VisibleArmyGuid==0 ? goal : null;
            if (StillFogged(current,after,provisional:wait))
                rows[id]=current with {Changed=true,LastFrame=end.SandboxFrame,LastRead=end.SeatObservationSequence.Value,
                    Time=end.CapturedAtUtc,AwaitingMarker=wait};
        }
        return detail;
    }

    // Unresolved errors take precedence. Keep at most one prior goal per army
    // in the existing next-turn budget. No suggestion is sent to the engine.
    public IReadOnlyList<string>? Opening(IReadOnlyList<string>? current, EmpireCompleteHumanView view, int seat, int turn)
    {
        if (rows.Count==0 || current?.Count>=5 || view?.Meta is not {IsReady:false} m ||
            m.EmpireIndex!=seat || m.Turn!=turn || seat<0 || seat>=m.NumberOfMajorEmpires || turn<=1)
        {
            rows.Clear();
            return current;
        }
        List<string>? more=null;
        foreach(var r in rows.Values.Where(r=>r.Changed).OrderByDescending(r=>r.LastRead))
        {
            if (more?.Count>=5)break;
            string header=FormattableString.Invariant($"[PlayerPathUnavailable @ move_army({r.Actor})] ");
            if (current?.Any(x=>x?.StartsWith(header,StringComparison.Ordinal)==true)==true ||
                m.SandboxFrame<=r.LastFrame || !(m.SeatObservationSequence>r.LastRead) ||
                m.CapturedAtUtc<=r.Time || !StillFogged(r,view,true))continue;
            string text=header+FormattableString.Invariant($"T{r.Turn} F{r.At}. Goal ({r.Goal%r.Width},{r.Goal/r.Width}), maxTurns={r.Horizon}. Fogged then. No order sent. Later move used another goal. Check current sight.");
            if(text.Length<=180)(more??=[..(current??Array.Empty<string>())]).Add(text);
        }
        rows.Clear();
        return more??current;
    }
}
