using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    // These two operations name armies but carry no destination. Preserve the
    // decision page by value for one response, even if the live DTO is reused.
    private ArmyRouteReview? _reviewedRoutes;

    private void ReviewArmyRoutes(EmpireCompleteHumanView view) =>
        _reviewedRoutes=!_replyOnly && view.Meta.BridgeVersion=="0.6.20"
            ? new ArmyRouteReview(view,_empireIndex,_turn) : null;

    private void ObserveArmyCancellation(LlmToolCall call,ToolCallAuditLine row,EmpireCompleteHumanView? input,
        ToolProcessOutcome outcome,LlmCallAuditRecord audit,LlmStreamCallResult reply) =>
        _reviewedRoutes?.Observe(call,row,input,outcome,audit,reply,
            !_replyOnly && !_ctx.InputClosed && !_ctx.LastRefreshFailed && !_ctx.NeedsFreshViewBeforeNextMutation);

    private sealed class ArmyRouteReview
    {
        private sealed record Scope(string Game,string Load,int Seat,ulong Empire,int Turn,int Seats,int Width,int Height,bool Wrap);
        private sealed record Page(Scope Identity,int Frame,long Observation,DateTimeOffset Captured)
        {
            internal static Page? Read(EmpireCompleteHumanView v)
            {
                if(v?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,WorldSeed:null,EmpireGuid:>0,
                        EmpireIndex:>=0,Turn:>0,WorldWidth:>0,WorldHeight:>0,SandboxFrame:>=0,SeatObservationSequence:>0} m ||
                    m.EmpireIndex>=m.NumberOfMajorEmpires || string.IsNullOrWhiteSpace(m.GameId) ||
                    string.IsNullOrWhiteSpace(m.LoadId) || m.CapturedAtUtc==default || m.CapturedAtUtc.Offset!=TimeSpan.Zero ||
                    v.UnavailableSections is not {Count:0} || v.Military?.OwnArmies is not {} own ||
                    own.Count!=v.Military.OwnArmyCount || own.Count!=v.Military.OwnArmiesTotalCount ||
                    own.Any(a=>a==null || a.ArmyGuid==0 || a.OwnerEmpireIndex!=m.EmpireIndex) ||
                    own.Select(a=>a.ArmyGuid).Distinct().Count()!=own.Count)return null;
                return new(new(m.GameId,m.LoadId,m.EmpireIndex,m.EmpireGuid,m.Turn,m.NumberOfMajorEmpires,
                    m.WorldWidth,m.WorldHeight,m.WorldWrap),m.SandboxFrame,m.SeatObservationSequence.Value,m.CapturedAtUtc);
            }

            internal bool Covers(Page now)=>Identity==now.Identity && Frame<=now.Frame &&
                (Observation==now.Observation ? Frame==now.Frame && Captured==now.Captured :
                    Observation<now.Observation && Captured<now.Captured);
        }

        private sealed record Route(int Destination,int Origin,ulong[] Members);
        private sealed record AfterCancel(LlmToolCall Next,string Id,string Arguments,Page Returned,ulong Removed,ulong Remaining);
        private AfterCancel? permit;
        private readonly Page? preview;
        private readonly Dictionary<ulong,Route> routes=new();
        private readonly ulong[]? group;
        private readonly bool pairReady;

        internal ArmyRouteReview(EmpireCompleteHumanView v,int seat,int turn)
        {
            if(Page.Read(v) is not {} first || first.Identity.Seat!=seat || first.Identity.Turn!=turn)return;
            preview=first;
            group=ArmyReadinessOptions.Continuing(v)?.Select(a=>a.ArmyGuid).ToArray();
            foreach(var army in v.Military.OwnArmies)
                if(Read(v,army.ArmyGuid) is {} route)routes.Add(army.ArmyGuid,route);
            pairReady=group is {Length:2} && group.All(id=>Retained(v,id,true));
        }

        private static Route? Read(EmpireCompleteHumanView v,ulong id)
        {
            if(FieldIdentity.Army(v,id) is not {GoToDestinationTileIndex:int goal,
                    OwnCondition:{HasGoToAction:true,OwnRosterVerified:true}} actor ||
                goal<0 || goal>=(long)v.Meta.WorldWidth*v.Meta.WorldHeight ||
                Members(v,actor) is not {} members)return null;
            // Automatic movement, changed estimates and roster ordering do not identify a new route.
            return new(goal,actor.TileIndex,members);
        }

        private static ulong[]? Members(EmpireCompleteHumanView v,ArmyCompleteState actor)
        {
            ulong id=actor.ArmyGuid;
            if(FormationRoster.Select(v,false,id) is not {} roster || roster.Units.Length!=actor.UnitsTotalCount ||
                actor.Column!=actor.TileIndex%v.Meta.WorldWidth || actor.Row!=actor.TileIndex/v.Meta.WorldWidth)return null;
            bool Shared(UnitCompleteState u)=>u?.UnitGuid is ulong member && roster.Units.Contains(member);
            if(v.Military.OwnArmies.Any(other=>other!=actor && other.Units?.Any(Shared)!=false) ||
                v.Military.OwnSquadrons?.Any(s=>s==null || s.SquadronGuid==id || s.Units?.Any(Shared)!=false)!=false)return null;
            return roster.Units;
        }

        // Only a two-army group with an immediately preceding, committed cancellation
        // can become a singleton in this response. A natural change is not consent.
        private bool Retained(EmpireCompleteHumanView v,ulong id,bool active)
        {
            if(!routes.TryGetValue(id,out var route) || route.Destination==route.Origin || FieldIdentity.Army(v,id) is not
                {State:"Idle",IsLocked:false,IsRetreating:false,IsAutoExplore:false,
                    OwnCondition:{IsLockedByBattle:false,OwnRosterVerified:true}} a ||
                a.ViewerBattleSlot>=0 || a.NativeBattleIndex>=0 || a.TileIndex!=route.Origin ||
                v.Military.VisibleForeignArmies?.Any(x=>x==null || x.ArmyGuid==id)!=false ||
                a.OwnCondition.HasGoToAction!=active || a.OwnCondition.CanFurtherGoToAction!=active ||
                Members(v,a) is not {} members || !route.Members.SequenceEqual(members))return false;
            return active ? a.GoToDestinationTileIndex==route.Destination :
                a.GoToDestinationTileIndex==null && a.GoToDestinationTurn==null;
        }

        private static bool Requested(LlmToolCall call,string op,string field,ulong id)
        {
            if(call.Name!="army_upkeep" || call.ArgumentsJson is not {Length:>0 and <=8192})return false;
            try{
                using var doc=JsonDocument.Parse(call.ArgumentsJson);
                var p=doc.RootElement;
                return p.ValueKind==JsonValueKind.Object && p.EnumerateObject().Count()==2 &&
                    p.TryGetProperty("op",out var action) && action.ValueKind==JsonValueKind.String && action.ValueEquals(op) &&
                    p.TryGetProperty(field,out var key) && key.ValueKind==JsonValueKind.String &&
                    key.ValueEquals(id.ToString(CultureInfo.InvariantCulture));
            }
            catch(JsonException)
            {
                System.Diagnostics.Trace.TraceWarning("[ArmyRouteReview] Invalid selection JSON. No cached route selection was used.");
                return false;
            }
        }

        internal void Observe(LlmToolCall call,ToolCallAuditLine row,EmpireCompleteHumanView? input,
            ToolProcessOutcome outcome,LlmCallAuditRecord audit,LlmStreamCallResult reply,bool ready)
        {
            permit=null;
            if(!ready || !pairReady || group is not [var first,var second] || preview==null || input==null ||
                call.Name!="army_upkeep" || outcome is not {Succeeded:true,ReadAlert:null,TurnAlert:null,
                    AuditedActions:[{Cmd:{ActionType:"cancel_army_movement",Parameters:{Count:1} p} cmd,Res:{} ticket}]} ||
                !string.IsNullOrEmpty(outcome.ErrorCode) || cmd.ActionId!=call.Id || ticket.ActionId!=call.Id ||
                ticket.ActionType!=cmd.ActionType || ticket.OrderType!="OrderCancelArmyMovement" ||
                ticket.OrderResponse!="Valid" || ticket.PostOrderResponse!="Valid" || ticket.PostOrderResponseValue!=1 ||
                ticket.IsTimeout || OrderAudit.Kind(ticket)!=OrderAudit.Applied || ticket.EngineFailureFlags is {Count:>0} ||
                !string.IsNullOrEmpty(ticket.FailureCode) || string.IsNullOrWhiteSpace(ticket.VerificationMessage) ||
                outcome.Feedback!="SUCCESS: "+ticket.VerificationMessage ||
                !ulong.TryParse(p.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var remove) ||
                (remove!=first && remove!=second) || p["armyGuid"]!=remove.ToString(CultureInfo.InvariantCulture) ||
                !Requested(call,"cancel_move","armyId",remove))return;
            ulong keep=remove==first?second:first;
            var calls=reply.ToolCalls;
            int slot=calls.IndexOf(call);
            if(slot<0 || slot+1>=calls.Count || !reply.Succeeded ||
                audit is not {Succeeded:true,ParseSucceeded:true,CallSequence:>0,PhaseKind:"Interactive",
                    SubPhase:1,SubPhaseIndex:1,Round:>0,ReturnedToolDigests:{} digests} ||
                audit.Round!=audit.CallIndexWithinTurn || audit.EmpireIndex!=preview.Identity.Seat ||
                audit.Turn!=preview.Identity.Turn || calls.Any(t=>t==null || string.IsNullOrWhiteSpace(t.Id)) ||
                calls.Select(t=>t.Id).Distinct(StringComparer.Ordinal).Count()!=calls.Count ||
                !digests.SequenceEqual(ProviderToolReceipt.Digests(reply)))return;
            var next=calls[slot+1];var after=outcome.UpdatedView;
            if(!Requested(next,"continue_routes","armyIds",keep) ||
                Page.Read(input) is not {} before || !preview.Covers(before) ||
                Page.Read(after) is not {} end || !before.Covers(end) || end.Frame<=before.Frame ||
                ArmyReadinessOptions.Continuing(input) is not {} atCancel ||
                !group.SequenceEqual(atCancel.Select(a=>a.ArmyGuid)) ||
                ArmyReadinessOptions.Continuing(after) is not [var only] || only.ArmyGuid!=keep ||
                !Retained(input,remove,true) || !Retained(input,keep,true) ||
                !Retained(after,remove,false) || !Retained(after,keep,true))return;

            if(row is not {ToolName:"army_upkeep",Succeeded:true,OrderRows:1,VerifiedActions:1,
                    PendingVerification:false,IsEndTurnGate:false,Observation:{Returned:{} returned} obs,Delivery:{} delivery} ||
                !string.IsNullOrEmpty(row.ErrorCode) || row.Turn!=audit.Turn || row.EmpireIndex!=audit.EmpireIndex ||
                row.Round!=audit.Round || row.ProviderCallSequence!=audit.CallSequence || row.ToolCallId!=call.Id ||
                row.ArgumentsJson!=call.ArgumentsJson || !Guid.TryParseExact(row.ReceiptId,"N",out var receipt) || receipt==Guid.Empty ||
                ToolDeliveryProof.Capture(outcome.Feedback,row.EmpireIndex,row.Turn,input,after,call.Name,
                    call.ArgumentsJson,action:call.Id)!=delivery ||
                PlayerOrderObservation.Capture(row.EmpireIndex,row.Turn,input,outcome) is not {Returned:{} final} expected ||
                obs.GameId!=expected.GameId || obs.LoadId!=expected.LoadId || obs.EmpireIndex!=row.EmpireIndex ||
                obs.Turn!=row.Turn || obs.InputFrame!=before.Frame || obs.ReturnedFrame!=end.Frame ||
                obs.ActionIds is not [var action] || action!=call.Id || obs.Input.ValueKind!=JsonValueKind.Object ||
                returned.ValueKind!=JsonValueKind.Object || obs.Input.GetRawText()!=expected.Input.GetRawText() ||
                returned.GetRawText()!=final.GetRawText())return;
            permit=new(next,next.Id,next.ArgumentsJson,end,remove,keep);
        }

        internal ToolProcessOutcome? Check(LlmToolCall call,Dictionary<string,string> args,EmpireCompleteHumanView now)
        {
            var preceding=permit;
            permit=null;
            if(args.GetValueOrDefault("op")?.Trim().ToLowerInvariant() is not ("continue_routes" or "cancel_move"))
                return null;

            ToolProcessOutcome Stop()=>new(false,"ERROR [RouteReviewRequired] No order sent. The selected route, group or army "+
                "could not be matched to your decision. Check view_panel(tab=\"military\") before choosing a new action.",
                [],now,"RouteReviewRequired");
            if(now.Military?.OwnArmies==null || now.Military.OwnArmies.Any(a=>a==null))return Stop();

            // Keep existing diagnostics for malformed calls, a changed CSV or an inactive route.
            var command=SimulationOrderToolHandler.TranslateToBridgeCommand(call.Id,call.Name.Trim().ToLowerInvariant(),args,now).Cmd;
            if(command==null || SimulationOrderToolHandler.ValidateAgainstLiveState(command,now)!=null)return null;
            bool Same(ulong id)=>routes.TryGetValue(id,out var was) && Read(now,id) is {} current &&
                was.Destination==current.Destination && was.Members.SequenceEqual(current.Members);
            if(preview!=null && Page.Read(now) is {} fresh && preview.Covers(fresh)){
                var p=command.Parameters;
                if(command.ActionType=="cancel_army_movement" &&
                    ulong.TryParse(p.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) &&
                    Same(id))return null;
                if(command.ActionType=="further_actions" && group is {Length:>0} &&
                    FieldIdentity.TryUnits(p.GetValueOrDefault("armyIds"),out var selected)){
                    if(group.SequenceEqual(selected) && group.All(Same))return null;
                    // Translation already matched the complete live group. Never trim a supplied CSV.
                    if(preceding!=null && ReferenceEquals(call,preceding.Next) && call.Id==preceding.Id &&
                        call.Name=="army_upkeep" && call.ArgumentsJson==preceding.Arguments && fresh==preceding.Returned &&
                        selected is [var only] && only==preceding.Remaining &&
                        Retained(now,preceding.Removed,false) && Retained(now,only,true))return null;
                }
            }
            return Stop();
        }
    }
}
