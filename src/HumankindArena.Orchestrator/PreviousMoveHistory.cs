using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator
{
    public sealed partial class MatchTelemetryRecorder
    {
        internal PreviousMoveHistory PreviousMoves {get;}=new();
    }

    // One normal opening, same run and load. No replay from files, no follow-up
    // request and no change to the order, its feedback or the score.
    internal sealed partial class PreviousMoveHistory
    {
        private sealed record Scope(string Run,string Version,int Seat,ulong Empire,int Width,int Height,bool Wrap);
        private sealed record Note(Scope Scope,int Turn,int Frame,long Sequence,DateTimeOffset Time,
            ulong Army,ulong[] Members,int Goal,Guid Receipt,bool Redirected,int? AfterContinuation=null,
            bool RedirectAtRest=false,int? ReturnedTile=null);
        private readonly Dictionary<(int Seat,ulong Army),Note> notes=new();

        private static Scope? Identify(EmpireCompleteHumanView? v,int seat,int turn)
        {
            if(v?.Meta is not {IsAlive:true,WorldSeed:null,EmpireGuid:>0,WorldWidth:>0,WorldHeight:>0,
                SandboxFrame:>=0,SeatObservationSequence:>0} m || turn<1 || seat<0 || m.EmpireIndex!=seat ||
                seat>=m.NumberOfMajorEmpires || m.Turn!=turn || m.CapturedAtUtc==default ||
                (long)m.WorldWidth*m.WorldHeight>int.MaxValue || string.IsNullOrWhiteSpace(m.GameId) ||
                string.IsNullOrWhiteSpace(m.LoadId) || !PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion) ||
                v.UnavailableSections is not {Count:0} || v.Map?.HexTilesIncluded!=true ||
                v.Map.ExploredHexTiles==null || v.Map.ExploredHexTiles.Any(h=>h==null) ||
                v.Military?.OwnArmies==null || v.Military.VisibleForeignArmies==null ||
                v.Military.OwnArmiesTotalCount!=v.Military.OwnArmies.Count || v.Military.OwnSquadrons==null ||
                v.Military.OwnArmies.Any(a=>a==null || a.OwnerEmpireIndex!=seat ||
                    a.ArmyGuid==0 || a.Units==null) || v.Military.OwnArmies.GroupBy(a=>a.ArmyGuid).Any(g=>g.Count()!=1))return null;
            return new(MarchReading.ScopeOf(m),m.BridgeVersion,seat,m.EmpireGuid,m.WorldWidth,m.WorldHeight,m.WorldWrap);
        }

        private static ArmyCompleteState? Own(EmpireCompleteHumanView v,ulong id,ulong[] members,bool allowGap=false)
        {
            if(FieldIdentity.Army(v,id) is not {IsLocked:false,IsRetreating:false,IsAutoExplore:false,
                OwnCondition:{OwnRosterVerified:true,IsLockedByBattle:false,HasGoToAction:bool}} a ||
                a.ViewerBattleSlot>=0 || a.NativeBattleIndex>=0 || a.UnitsTotalCount!=members.Length ||
                FormationRoster.Select(v,false,id) is not {} r || !r.Units.SequenceEqual(members) ||
                a.Column!=a.TileIndex%v.Meta.WorldWidth || a.Row!=a.TileIndex/v.Meta.WorldWidth ||
                !RouteDisclosure.CurrentCell(v,a.TileIndex) || FieldIdentity.Visible(v,a.TileIndex) is not {} h ||
                v.Military.OwnArmies.Any(x=>x!=a && (x.TileIndex==a.TileIndex ||
                    x.Units.Any(u=>u?.UnitGuid is ulong n && members.Contains(n)))) ||
                v.Military.OwnSquadrons.Any(x=>x?.Units==null ||
                    x.Units.Any(u=>u?.UnitGuid is ulong n && members.Contains(n))) ||
                v.Military.VisibleForeignArmies.Any(x=>x==null || x.TileIndex==a.TileIndex || x.ArmyGuid==id))return null;
            int markers=v.Map.ExploredHexTiles.Count(t=>t.VisibilityState=="LiveVisible" && t.VisibleArmyGuid==id);
            return h.VisibleArmyGuid==id && markers==1 || allowGap && h.VisibleArmyGuid==0 && markers==0 ? a:null;
        }

        private static Note? Capture(ToolCallAuditLine t,EmpireCompleteHumanView? first,ToolProcessOutcome result)
        {
            var last=result.UpdatedView;
            if(first==null || t is not {ToolName:"move_army",Succeeded:true,VerifiedActions:1,OrderRows:1,
                PendingVerification:false,IsEndTurnGate:false,ProviderCallSequence:>0,Round:>0,Observation:not null,
                Delivery:{Schema:1,MovePairVersion:1} d} || !string.IsNullOrEmpty(t.ErrorCode) ||
                !Guid.TryParseExact(t.ReceiptId,"N",out var receipt) || receipt==Guid.Empty ||
                result is not {Succeeded:true,AuditedActions:[{Cmd:{ActionType:"move_army",Parameters:{} p} cmd,Res:{} response}]} ||
                !string.IsNullOrEmpty(result.ErrorCode) || cmd.ActionId!=t.ToolCallId ||
                Identify(first,t.EmpireIndex,t.Turn) is not {} scope || Identify(last,t.EmpireIndex,t.Turn)!=scope ||
                !ulong.TryParse(p.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
                !int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int target) ||
                t.TargetKey!=p["armyGuid"] || !MarchReading.Selected(t.ArgumentsJson,p,id,target,scope.Width,scope.Height) ||
                FormationRoster.Select(first,false,id) is not {} original ||
                Own(first,id,original.Units) is not {} start ||
                Own(last,id,original.Units,true) is not {OwnCondition.HasGoToAction:true} moved ||
                moved.TileIndex==target || moved.GoToDestinationTileIndex!=target || moved.GoToDestinationTurn<0 ||
                (start.TileIndex!=moved.TileIndex)!=(result.March!=null) ||
                result.March is {} march && (march.Army!=id || march.Target!=target ||
                    !int.TryParse(p.GetValueOrDefault("maxTurns"),out int horizon) || march.Horizon!=horizon) ||
                !SimulationOrderToolHandler.InitialMovePair(cmd,response,first,last,id,target))return null;

            // A displaced redirect needs its own march. A stationary redirect needs a fresh, exact ticket.
            bool redirected=start.OwnCondition?.HasGoToAction==true;
            if(redirected){
                if(start is not {State:"Idle",GoToDestinationTileIndex:int prior,GoToDestinationTurn:>=0,
                       OwnCondition.CanFurtherGoToAction:bool} || prior<0 || prior>=(long)scope.Width*scope.Height ||
                   prior==target || prior==start.TileIndex ||
                   moved is not {State:"Idle",GoToDestinationTurn:>=0,OwnCondition.CanFurtherGoToAction:false} ||
                   result.ReadAlert!=null || result.TurnAlert!=null || d.OrderText!=null || d.MovementAlert!=null)return null;
                if(start.TileIndex==moved.TileIndex){
                    // Replacing a live destination at zero MP is not a sampled march or an arrival.
                    if(response.PathResultStatus!="Success" || result.March!=null || result.SeaForecast!=null ||
                       p.Count!=3 || !p.ContainsKey("maxTurns") || start.OwnCondition.CanFurtherGoToAction!=false ||
                       start.GoToDestinationTurn is not >0 || moved.GoToDestinationTurn is not >0 ||
                       start.MovementSpeed!=moved.MovementSpeed || start.Units.Any(u=>u.MovementRatioExact!=0m) ||
                       moved.Units.Any(u=>u.MovementRatioExact!=0m) || Own(last,id,original.Units)==null ||
                       !RouteDisclosure.CurrentCell(first,prior) || !RouteDisclosure.CurrentCell(last,prior) ||
                       !RouteDisclosure.CurrentCell(first,target) || !RouteDisclosure.CurrentCell(last,target))return null;
                }else if(result.March is not {Positions.Length:>=2})return null;
            }else if(start is not {GoToDestinationTileIndex:null,GoToDestinationTurn:null,
                OwnCondition:{HasGoToAction:false,CanFurtherGoToAction:not true}})return null;

            if(!BoundRecord(t,first,result))return null;
            var b=last.Meta;
            bool clear=start.State=="Idle" && moved.State=="Idle" &&
                moved.OwnCondition?.CanFurtherGoToAction==false && moved.GoToDestinationTurn is >=0 and <int.MaxValue &&
                FieldIdentity.Visible(last,moved.TileIndex)?.VisibleArmyGuid==id &&
                ShownCell(first,target) && ShownCell(last,target) && ShownCell(last,moved.TileIndex);
            return new(scope,t.Turn,b.SandboxFrame,b.SeatObservationSequence!.Value,b.CapturedAtUtc,id,original.Units,
                target,receipt,redirected,RedirectAtRest:redirected && start.TileIndex==moved.TileIndex,
                ReturnedTile:clear?moved.TileIndex:null);
        }

        private static bool ShownCell(EmpireCompleteHumanView v,int tile) =>
            RouteDisclosure.CurrentCell(v,tile) &&
            v.Map.ExploredHexTiles.Count(h=>h.Column==tile%v.Meta.WorldWidth && h.Row==tile/v.Meta.WorldWidth)==1;

        private static bool BoundRecord(ToolCallAuditLine t,EmpireCompleteHumanView first,ToolProcessOutcome result)
        {
            if(t.Observation is not {} obs || t.Delivery is not {} d || result.UpdatedView is not {} last ||
                result.AuditedActions is not [{Cmd:{} cmd,Res:{} response}])return false;
            var a=first.Meta;var b=last.Meta;
            if(d.InputFrame!=a.SandboxFrame || d.ReturnedFrame!=b.SandboxFrame ||
                d.InputObservation!=a.SeatObservationSequence || d.ReturnedObservation!=b.SeatObservationSequence ||
                d.InputCapturedAtUtc!=a.CapturedAtUtc || d.ReturnedCapturedAtUtc!=b.CapturedAtUtc ||
                obs.GameId!=a.GameId || obs.LoadId!=a.LoadId || obs.EmpireIndex!=t.EmpireIndex || obs.Turn!=t.Turn ||
                obs.InputFrame!=d.InputFrame || obs.ReturnedFrame!=d.ReturnedFrame ||
                obs.ActionIds is not [var single] || single!=cmd.ActionId ||
                obs.Input.ValueKind!=System.Text.Json.JsonValueKind.Object ||
                obs.Returned is not {ValueKind:System.Text.Json.JsonValueKind.Object} returned ||
                PlayerOrderObservation.Capture(t.EmpireIndex,t.Turn,first,result) is not {Returned:{} end} expected ||
                expected.Input.GetRawText()!=obs.Input.GetRawText() || end.GetRawText()!=returned.GetRawText())return false;
            if(string.IsNullOrWhiteSpace(result.Feedback))return false;
            string body=result.Feedback.TrimEnd();
            var call=new LlmToolCall{Id=t.ToolCallId,Name=t.ToolName,ArgumentsJson=t.ArgumentsJson};
            var check=ToolDeliveryProof.Capture(body,t.EmpireIndex,t.Turn,first,last,t.ToolName,t.ArgumentsJson,
                    null,null,result.March,t.ToolCallId)
                ?.WithMovementAlert(call,result,first,t.EmpireIndex,t.Turn,body)
                .WithSeaForecast(result.SeaForecast,last,body)
                .WithFramedOrder(call,result,first,t.EmpireIndex,t.Turn,body);
            if(check!=d || d.March!=result.March || d.SeaForecast!=result.SeaForecast ||
                (result.ReadAlert!=null || result.TurnAlert!=null
                    ? d.OrderText==null || d.MovementAlert!=result.ReadAlert
                    : body!="SUCCESS: "+response.VerificationMessage))return false;
            return true;
        }

        // A new selection, continuation, split, merge or uncertain command
        // can terminate the association even if the same ID later reappears.
        private static bool Touches(GameActionCommandDto? cmd,Note note)
        {
            if(cmd?.Parameters is not {} p || string.IsNullOrWhiteSpace(cmd.ActionType) ||
                cmd.ActionType=="further_actions" && !p.ContainsKey("armyIds") ||
                cmd.ActionType=="move_army" && !p.ContainsKey("armyGuid"))return true;
            foreach(var (key,value) in p){
                if(!key.Contains("army",StringComparison.OrdinalIgnoreCase) &&
                    key is not ("unitGuid" or "unitGuids" or "units" or "observedRoster" or "targetRoster" or "entityGuid"))continue;
                if(string.IsNullOrWhiteSpace(value))return true;
                foreach(string token in value.Split(',',StringSplitOptions.TrimEntries))
                    if(!ulong.TryParse(token,NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
                       id==note.Army || note.Members.Contains(id))return true;
            }
            return false;
        }

        // Only an intervening action can remove a note here. It cannot prove
        // arrival. A transient split, reassignment or lock breaks continuity.
        private static bool SameOrder(EmpireCompleteHumanView? v,Note n)
        {
            if(v?.Meta is not {WorldSeed:null,IsAlive:true,SeatObservationSequence:>0} m ||
                v.UnavailableSections is not {Count:0} || m.Turn!=n.Turn || m.EmpireIndex!=n.Scope.Seat ||
                m.EmpireGuid!=n.Scope.Empire || m.GameId==null || m.LoadId==null || MarchReading.ScopeOf(m)!=n.Scope.Run ||
                m.SandboxFrame<n.Frame || m.SeatObservationSequence<n.Sequence || m.CapturedAtUtc<n.Time ||
                FieldIdentity.Army(v,n.Army) is not {IsRetreating:false,IsAutoExplore:false,IsLocked:false,
                    OwnCondition:{OwnRosterVerified:true,IsLockedByBattle:false,HasGoToAction:true}} a ||
                a.GoToDestinationTileIndex!=n.Goal || a.ViewerBattleSlot>=0 || a.NativeBattleIndex>=0 ||
                a.UnitsTotalCount!=n.Members.Length)return false;
            return FormationRoster.Select(v,false,n.Army) is {} r && r.Units.SequenceEqual(n.Members);
        }

        // Require every intervening action boundary to retain the same ordered group and active goal.
        private static Note? FollowRoute(Note note,EmpireCompleteHumanView? before,EmpireCompleteHumanView? after)
        {
            bool Bound(EmpireCompleteHumanView v)=>Identify(v,note.Scope.Seat,note.Turn)==note.Scope &&
                (note.AfterContinuation==null || RouteDisclosure.CurrentCell(v,note.Goal)) &&
                Own(v,note.Army,note.Members,note.AfterContinuation==null && !note.RedirectAtRest) is {State:"Idle",GoToDestinationTurn:>=0,
                    OwnCondition:{HasGoToAction:true,CanFurtherGoToAction:bool}} army &&
                army.GoToDestinationTileIndex==note.Goal && army.TileIndex!=note.Goal;
            if(before==null || after==null || !Bound(before) || !Bound(after))return null;
            var a=before.Meta;var b=after.Meta;
            bool same=a.SandboxFrame==note.Frame && a.SeatObservationSequence==note.Sequence && a.CapturedAtUtc==note.Time;
            if(!same && (a.SandboxFrame<note.Frame || a.SeatObservationSequence<=note.Sequence || a.CapturedAtUtc<=note.Time) ||
               b.SandboxFrame<=a.SandboxFrame || b.SeatObservationSequence<=a.SeatObservationSequence ||
               b.CapturedAtUtc<=a.CapturedAtUtc)return null;
            return note with {Frame=b.SandboxFrame,Sequence=b.SeatObservationSequence!.Value,Time=b.CapturedAtUtc};
        }

        internal void Observe(ToolCallAuditLine line,EmpireCompleteHumanView? before,ToolProcessOutcome result,bool normal)
        {
            if(result.AuditedActions is {Count:0})return;
            lock(notes){
                int seat=line.EmpireIndex;
                // A later audited action consumes the optional mixed-group reading.
                afterStop.Remove(seat,out var priorStop);
                if(Guid.TryParseExact(line.ReceiptId,"N",out var duplicate) &&
                    (priorStop?.Receipt==duplicate || notes.Any(x=>x.Key.Seat==seat && x.Value.Receipt==duplicate))){
                    foreach(var old in notes.Where(x=>x.Key.Seat==seat).Select(x=>x.Key).ToArray())notes.Remove(old);
                    return;
                }
                foreach(var (key,n) in notes.Where(x=>x.Key.Seat==seat).ToArray()){
                    if(n.Turn!=line.Turn || result.AuditedActions==null ||
                        result.AuditedActions.Any(pair=>Touches(pair.Cmd,n)) || !SameOrder(before,n) ||
                        !SameOrder(result.UpdatedView,n))notes.Remove(key);
                    else if(n.Redirected || n.AfterContinuation!=null){
                        if(!normal || !line.Succeeded || line.PendingVerification ||
                           FollowRoute(n,before,result.UpdatedView) is not {} next)notes.Remove(key);
                        else notes[key]=next;
                    }
                    // A later action cannot restamp the previous move's observed tile.
                    // A successful same-observation notebook mirror carries no game order.
                    if(n.ReturnedTile!=null && notes.TryGetValue(key,out var retained) &&
                       (!normal || !line.Succeeded || !result.Succeeded || line.PendingVerification || line.ToolName!="save_notes" ||
                        before==null || !ReferenceEquals(before,result.UpdatedView) || before.Meta.SandboxFrame!=n.Frame ||
                        before.Meta.SeatObservationSequence!=n.Sequence || before.Meta.CapturedAtUtc!=n.Time ||
                        string.IsNullOrWhiteSpace(line.ToolCallId) ||
                        result.AuditedActions is not [{Cmd:{ActionType:"update_strategic_scratchpad",ActionId:var cmdId},
                            Res:{Succeeded:true,IsTimeout:false,ActionType:"update_strategic_scratchpad",
                                OrderType:"EmpireMemoryScratchpad",OrderResponse:"NotGameOrder",ActionId:var replyId}}] ||
                        cmdId!=line.ToolCallId || replyId!=cmdId))
                        notes[key]=retained with {ReturnedTile=null};
                }
                if(normal && line.ToolName=="move_army" && Capture(line,before,result) is {} note)
                    notes[(seat,note.Army)]=note;
                else if(normal && line.ToolName=="army_upkeep"){
                    if(CaptureContinuation(line,before,result) is {} continued)
                        notes[(seat,continued.Army)]=continued;
                    else foreach(var entry in CaptureContinuationGroup(line,before,result))
                        notes[(seat,entry.Army)]=entry;
                }
            }
        }

        internal string Opening(EmpireCompleteHumanView v,int seat,int turn)
        {
            if(v?.Meta==null)return "";
            var rows=new List<string>();
            bool group=false;
            lock(notes){
                if(!notes.Keys.Any(k=>k.Seat==seat) || Identify(v,seat,turn) is not {} scope)return "";
                foreach(var (key,n) in notes.Where(x=>x.Key.Seat==seat && x.Value.Turn<turn).OrderBy(x=>x.Key.Army).ToArray()){
                    notes.Remove(key);
                    if(n.Scope!=scope || n.Turn!=turn-1 || v.Meta.SandboxFrame<=n.Frame ||
                        v.Meta.SeatObservationSequence<=n.Sequence || v.Meta.CapturedAtUtc<=n.Time ||
                        Own(v,n.Army,n.Members) is not {State:"Idle",OwnCondition:{CanFurtherGoToAction:bool next}} a)continue;
                    if((n.AfterContinuation!=null || n.RedirectAtRest) && (!RouteDisclosure.CurrentCell(v,n.Goal) ||
                        a.OwnCondition.HasGoToAction==true && a.GoToDestinationTurn==null))continue;
                    string status;
                    if(a.OwnCondition.HasGoToAction==true){
                        if(a.GoToDestinationTileIndex!=n.Goal || a.GoToDestinationTurn<0 || a.TileIndex==n.Goal)continue;
                        group|=next;
                        status="GoTo active for the same destination. CanFurtherGoToAction="+(next?"true.":"false.");
                        if(n.RedirectAtRest)status+=" Last turn's order changed the destination. No displacement was observed then. Arrival unconfirmed.";
                    }else{
                        if(next || a.GoToDestinationTileIndex!=null || a.GoToDestinationTurn!=null)continue;
                        status=a.TileIndex==n.Goal?"At the selected tile. GoTo inactive.":"Away from the selected tile. GoTo inactive. Cause unknown.";
                        // This is a pair of positions, not a path or a cause. Keep the
                        // original wording whenever the extra reading cannot fit or be shown.
                        if(a.TileIndex!=n.Goal && n.ReturnedTile is int at && ShownCell(v,n.Goal) &&
                            ShownCell(v,at) && ShownCell(v,a.TileIndex)){
                            int w=scope.Width;
                            string detail=FormattableString.Invariant($"F{n.Frame} ({at%w},{at/w}). Off target ({n.Goal%w},{n.Goal/w}). GoTo off. Cause unknown.");
                            if(detail.Length<=status.Length)status=detail;
                        }
                    }
                    if(n.Redirected && a.TileIndex!=n.Goal && a.OwnCondition.HasGoToAction==false)
                        status+=" Last turn's redirect is no longer active. Use map_route for a read-only preview.";
                    if(n.AfterContinuation is int last){
                        status+=(a.TileIndex==last?" Same position as":" Position differs from")+" after last turn's continue_routes.";
                        if(a.OwnCondition.HasGoToAction==true)status+=" Arrival unconfirmed.";
                    }
                    rows.Add(FormattableString.Invariant($"Army {n.Army} at ({a.Column},{a.Row}). ")+status);
                }
            }
            if(rows.Count==0)return "";
            return FormattableString.Invariant($"\n[Own moves T{turn-1}, checked at T{turn} E{seat} F{v.Meta.SandboxFrame}]\n")+
                string.Join("\n",rows)+"\nDo not repeat move_army to check progress."+
                (group && ArmyReadinessOptions.Continuing(v) is {Length:>0}
                    ?" Check the military panel for the full continue_routes group.":"")+"\n";
        }
    }
}

namespace HumankindArena.Orchestrator.Tools
{
    public sealed partial class SimulationOrderToolHandler
    {
        internal static bool InitialMovePair(GameActionCommandDto cmd,GameActionResultDto ticket,
            EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong id,int target)
        {
            if(cmd is not {ActionType:"move_army",Parameters:{} values} || ticket==null ||
                before?.Meta==null || after?.Meta==null ||
                values.GetValueOrDefault("armyGuid")!=id.ToString(CultureInfo.InvariantCulture) ||
                values.GetValueOrDefault("tileIndex")!=target.ToString(CultureInfo.InvariantCulture) ||
                FieldIdentity.Army(before,id) is not {} start || FieldIdentity.Army(after,id) is not {} army ||
                !BoundNativeChange(cmd,ticket,"OrderGoTo",before,after) || !ConsistentNativeResult(ticket) ||
                ticket.OutcomeKind!=OrderOutcomeKind.Applied || ticket.IsTimeout ||
                !string.IsNullOrEmpty(ticket.PathResultStatus) && ticket.PathResultStatus!="Success" ||
                ticket.VerificationMessage is not {Length:>0} text ||
                !text.Split('\n')[0].Contains("Arrival is unconfirmed.",StringComparison.Ordinal) ||
                FoundingMovement.MoveOrderLine(before,after,id,target).Length==0)return false;
            int at=text.IndexOf("\nOwn order ",StringComparison.Ordinal);
            if(at<=0 || text.Split("\nOwn order ").Length!=2 || text.Split("Arrival is unconfirmed.").Length!=2 ||
                new[]{"arrived","arrival confirmed","arrival is confirmed","reached.","no active route","stopped short"}
                    .Any(q=>text.Contains(q,StringComparison.OrdinalIgnoreCase)) ||
                (FieldIdentity.Visible(after,army.TileIndex)?.VisibleArmyGuid==0)!=
                    text.Contains("Map marker unconfirmed at the reported position.",StringComparison.Ordinal))return false;
            int width=after.Meta.WorldWidth;
            string goal=FormattableString.Invariant($"({target%width},{target/width})");
            string lead=FormattableString.Invariant($"Army `{id}` ");
            string head=text.Split('\n')[0];
            if(start.TileIndex==army.TileIndex && start.OwnCondition?.HasGoToAction==true){
                // Rebuild the exact line, including both destinations and the absence of displacement.
                if(ticket.PathResultStatus!="Success" ||
                   start.GoToDestinationTileIndex is not int old || old==target ||
                   TryVerifyMilitaryDiff(before.Meta.EmpireIndex,cmd,ticket,before,after,values,cmd.ActionType,width)
                       is not {VerifiedOk:true} replay || text[..at]!=replay.Feedback)return false;
            }else if(start.TileIndex==army.TileIndex
                ? !head.StartsWith(lead+"queued `MultiTurnGoTo="+goal+"`.",StringComparison.Ordinal)
                : !head.StartsWith(lead+$"now at `({army.Column},{army.Row})` in Terr#",StringComparison.Ordinal) ||
                  !head.Contains("Destination "+goal+" remains active.",StringComparison.Ordinal))return false;
            return WithMovePair(text[..at],cmd,ticket,before,after)==text;
        }
    }
}
