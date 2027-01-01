using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// This ledger lives in one player turn. Audit targets, delivery proofs and the tool
// response remain untouched. Only a verified path can retire the exact failed read.
internal sealed class RouteReadHistory
{
    private sealed record Choice(string Scope, int Seat, ulong Empire, int SeatCount, int Turn, int Width, int Height, bool Wrap,
        ulong Army, string Members, int Origin, int Destination, int Horizon, int? Via, bool? Friendly,
        bool? Hostile, bool? Stoppable, bool? NoEmbark, bool? Direct);
    private sealed record Failure(string Slot, long Batch, int Frame, long Observation, DateTimeOffset Captured)
    {
        // Commit order says nothing about the execution order of concurrent reads.
        internal bool Allows(long batch, TurnMetaAndVictoryState m) => batch > Batch &&
            (m.SandboxFrame == Frame && m.SeatObservationSequence == Observation && m.CapturedAtUtc == Captured ||
             m.SandboxFrame >= Frame && m.SeatObservationSequence > Observation && m.CapturedAtUtc > Captured);
    }

    private readonly Dictionary<Choice, Failure> active = new();
    private int next;

    private static Choice? Select(LlmToolCall call, EmpireCompleteHumanView v, int seat, int turn)
    {
        if (v.Meta is not {BridgeVersion:"0.6.20", IsAlive:true, WorldSeed:null, EmpireGuid:>0,
                SandboxFrame:>=0, SeatObservationSequence:>0, WorldWidth:>0, WorldHeight:>0} m ||
            m.EmpireIndex != seat || seat < 0 || seat >= m.NumberOfMajorEmpires || m.Turn != turn || turn <= 0 ||
            m.CapturedAtUtc == default || m.CapturedAtUtc.Offset != TimeSpan.Zero ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            (long)m.WorldWidth*m.WorldHeight > 1_000_000 || v.UnavailableSections is not {Count:0} ||
            v.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} tiles} map ||
            map.TotalWorldTiles != (long)m.WorldWidth*m.WorldHeight || map.ExploredTileCount != tiles.Count ||
            v.Military?.OwnArmies is not {} own || own.Count != v.Military.OwnArmyCount ||
            own.Count != v.Military.OwnArmiesTotalCount || own.Any(a=>a==null || a.OwnerEmpireIndex!=seat) ||
            string.IsNullOrWhiteSpace(call.Id) || call.ArgumentsJson is not {Length:>0 and <=8192} ||
            !TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args) ||
            !ulong.TryParse(args.GetValueOrDefault("armyId"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
            !int.TryParse(args.GetValueOrDefault("x"),NumberStyles.None,CultureInfo.InvariantCulture,out int x) ||
            !int.TryParse(args.GetValueOrDefault("y"),NumberStyles.None,CultureInfo.InvariantCulture,out int y) ||
            x >= m.WorldWidth || y >= m.WorldHeight || !PlayerRouteInput.Parse(args,out var opts,out _) ||
            opts?.MaxTurns is not int horizon || horizon <= 0 || FieldIdentity.Army(v,id) is not {} army ||
            MarchReading.RosterOf(army) is not string members || army.UnitsTotalCount != army.Units.Count ||
            army.Column != army.TileIndex%m.WorldWidth || army.Row != army.TileIndex/m.WorldWidth ||
            !RouteDisclosure.CurrentCell(v,army.TileIndex) || FieldIdentity.Visible(v,army.TileIndex)?.VisibleArmyGuid != id)
            return null;
        int goal = y*m.WorldWidth+x;
        if (goal == army.TileIndex || !RouteDisclosure.CurrentCell(v,goal) ||
            opts.ForcedPenultimateTile is int via && !RouteDisclosure.CurrentCell(v,via)) return null;

        // Reuse the typed movement selector check, including the exact set of optional fields.
        var typed = new Dictionary<string,string>
        {
            ["armyGuid"] = id.ToString(CultureInfo.InvariantCulture),
            ["tileIndex"] = goal.ToString(CultureInfo.InvariantCulture)
        };
        foreach (string key in PlayerRouteInput.Keys)
            if (args.TryGetValue(key,out var value)) typed.Add(key,value);
        if (!MarchReading.Selected(call.ArgumentsJson,typed,id,goal,m.WorldWidth,m.WorldHeight)) return null;
        return new(MarchReading.ScopeOf(m),seat,m.EmpireGuid,m.NumberOfMajorEmpires,turn,m.WorldWidth,m.WorldHeight,m.WorldWrap,
            id,members,army.TileIndex,goal,horizon,opts.ForcedPenultimateTile,opts.AcceptFriendlyAtDestination,
            opts.AcceptHostileAtDestination,opts.OneStepBeforeDestinationMustBeStoppable,
            opts.LastTransitionShouldNotEmbarkOrDisembark,opts.AcceptDirectTransition);
    }

    internal bool Observe(Dictionary<string,string> unresolved, ToolSessionContext ctx, LlmToolCall call,
        EmpireCompleteHumanView? input, ToolProcessOutcome result, ToolCallAuditLine? row)
    {
        if (call.Name != "map_route") return false;
        // A busy answer is a delivered read, but it has no path. Do not remove an
        // older entry on the strength of Succeeded, a target label or a message.
        if (result.Succeeded && result.Route is not {State:"Confirmed"}) return true;
        if (!result.Succeeded && result.ErrorCode != "RoutePreviewUnavailable") return false;
        if (ctx.InputClosed || ctx.LastRefreshFailed || ctx.AfterReady || ctx.ReplyOnlyGuidance ||
            row is not {ProviderCallSequence:long batch and >0, PendingVerification:false, VerifiedActions:0,
                IsEndTurnGate:false, ReceiptId:null, OrderRows:null or 0, Observation:null,
                Delivery:{Schema:1,BodyChars:>0} proof} ||
            row.ToolCallId != call.Id || row.ToolName != call.Name || row.ArgumentsJson != call.ArgumentsJson ||
            row.EmpireIndex != ctx.EmpireIndex || row.Turn != ctx.Turn || row.TargetKey != result.TargetKey ||
            row.Succeeded != result.Succeeded || row.ErrorCode != result.ErrorCode || !ReferenceEquals(proof.Route,result.Route) ||
            result.AuditedActions is not {Count:0} || input == null || result.UpdatedView?.Meta is not {} end ||
            Select(call,input,ctx.EmpireIndex,ctx.Turn) is not {} key) return result.Succeeded;
        var m = input.Meta;
        if (proof.InputFrame != m.SandboxFrame || proof.InputObservation != m.SeatObservationSequence ||
            proof.InputCapturedAtUtc != m.CapturedAtUtc || proof.ReturnedFrame != end.SandboxFrame ||
            proof.ReturnedObservation != end.SeatObservationSequence || proof.ReturnedCapturedAtUtc != end.CapturedAtUtc)
            return result.Succeeded;
        string display = FormattableString.Invariant($"{key.Army}->({key.Destination%key.Width},{key.Destination/key.Width})");
        active.TryGetValue(key,out var old);
        if (result.Succeeded)
        {
            if (old != null && old.Allows(batch,m) && string.IsNullOrEmpty(result.ErrorCode) &&
                ReferenceEquals(input,result.UpdatedView) && result.TargetKey == display &&
                result.Route is {State:"Confirmed", Steps:{Length:>0}} route &&
                route.SameInput(call.Name,call.ArgumentsJson,ctx.EmpireIndex,ctx.Turn,m.SandboxFrame,input) &&
                route.Army == key.Army && route.Origin == key.Origin && route.Destination == key.Destination &&
                route.Horizon == key.Horizon && route.Via == key.Via && route.Steps[^1]?.Tile == key.Destination)
            {
                unresolved.Remove(old.Slot);
                active.Remove(key);
            }
            return true;
        }

        if (result.Route != null || result.TargetKey != key.Army.ToString(CultureInfo.InvariantCulture)) return false;
        bool refreshed = !ReferenceEquals(input,result.UpdatedView);
        if (refreshed && !RouteReading.AbsentFromRoster(input,result.UpdatedView,key.Army)) return false;
        if (old != null && !old.Allows(batch,m)) return true;
        // A private slot separates options even when the public labels are identical.
        string slot = old?.Slot ?? "\0route:" + (++next).ToString(CultureInfo.InvariantCulture);
        active[key] = new(slot,batch,end.SandboxFrame,end.SeatObservationSequence!.Value,end.CapturedAtUtc);
        unresolved[slot] = $"[RoutePreviewUnavailable @ map_route({display})] " + (refreshed
            ? "Army absent from the refreshed roster at that read. Cause unknown. No order sent."
            : "No verified reply at that read. No order sent.");
        return true;
    }
}
