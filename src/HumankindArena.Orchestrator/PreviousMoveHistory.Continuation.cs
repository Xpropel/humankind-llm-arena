using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator
{
    internal sealed partial class PreviousMoveHistory
    {
        private static bool SingleRouteRequest(string? raw,string id)
        {
            if(raw is not {Length:>0 and <=8192})return false;
            try{
                using var doc=JsonDocument.Parse(raw);
                var obj=doc.RootElement;
                return obj.ValueKind==JsonValueKind.Object && obj.EnumerateObject().Count()==2 &&
                    obj.TryGetProperty("op",out var op) && op.ValueKind==JsonValueKind.String &&
                    op.GetString()=="continue_routes" && obj.TryGetProperty("armyIds",out var ids) &&
                    ids.ValueKind==JsonValueKind.String && ids.GetString()==id;
            }
            catch(JsonException)
            {
                // Never echo player arguments or provider exception text.
                Console.Error.WriteLine("[Movement] Skipped a continuation reminder because the recorded arguments are invalid JSON.");
                return false;
            }
        }

        // A continuation is its own observation. Do not keep an earlier move's target or receipt.
        private static Note? CaptureContinuation(ToolCallAuditLine t,EmpireCompleteHumanView? first,ToolProcessOutcome result)
        {
            if(first==null || t is not {ToolName:"army_upkeep",Succeeded:true,VerifiedActions:1,OrderRows:1,
                PendingVerification:false,IsEndTurnGate:false,ProviderCallSequence:>0,Round:>0,
                Delivery:{Schema:1,MovePairVersion:null,OrderText:null,MovementAlert:null}} ||
                !string.IsNullOrEmpty(t.ErrorCode) || !Guid.TryParseExact(t.ReceiptId,"N",out var receipt) ||
                receipt==Guid.Empty || result is not {Succeeded:true,UpdatedView:{} last,March:null,SeaForecast:null,
                    ReadAlert:null,TurnAlert:null,AuditedActions:[{Cmd:{ActionType:"further_actions",Parameters:{} p} cmd,Res:{} response}]} ||
                !string.IsNullOrEmpty(result.ErrorCode) || cmd.ActionId!=t.ToolCallId || p.Count!=2 ||
                p.Keys.Any(k=>k is not ("armyIds" or "origins")) ||
                Identify(first,t.EmpireIndex,t.Turn) is not {} scope || Identify(last,t.EmpireIndex,t.Turn)!=scope ||
                first.Meta.CapturedAtUtc>=last.Meta.CapturedAtUtc ||
                first.Meta.SeatObservationSequence>=last.Meta.SeatObservationSequence ||
                ArmyReadinessOptions.Continuing(first) is not [var actor])return null;

            ulong id=actor.ArmyGuid;
            string key=id.ToString(CultureInfo.InvariantCulture);
            if(p.GetValueOrDefault("armyIds")!=key || !SingleRouteRequest(t.ArgumentsJson,key) ||
                p.GetValueOrDefault("origins")!=actor.TileIndex.ToString(CultureInfo.InvariantCulture) ||
                FormationRoster.Select(first,false,id) is not {} original ||
                Own(first,id,original.Units) is not {State:"Idle",GoToDestinationTileIndex:int goal,
                    GoToDestinationTurn:>=0,OwnCondition:{HasGoToAction:true,CanFurtherGoToAction:true}} a ||
                Own(last,id,original.Units) is not {State:"Idle",GoToDestinationTurn:>=0,
                    OwnCondition:{HasGoToAction:true,CanFurtherGoToAction:false}} b ||
                goal<0 || goal>=(long)scope.Width*scope.Height || goal==a.TileIndex || goal==b.TileIndex ||
                b.GoToDestinationTileIndex!=goal || a.TileIndex==b.TileIndex ||
                !RouteDisclosure.CurrentCell(first,goal) || !RouteDisclosure.CurrentCell(last,goal) ||
                !SimulationOrderToolHandler.ContinuingMovePair(cmd,response,first,last) ||
                !BoundRecord(t,first,result))return null;

            var m=last.Meta;
            return new(scope,t.Turn,m.SandboxFrame,m.SeatObservationSequence!.Value,m.CapturedAtUtc,id,
                original.Units,goal,receipt,false,b.TileIndex);
        }

        // A group has one receipt. Rebuild every signed route line, then keep
        // only individually marked armies still short of their own destination.
        private Note[] CaptureContinuationGroup(ToolCallAuditLine t,EmpireCompleteHumanView? first,ToolProcessOutcome result)
        {
            if(first==null || t is not {ToolName:"army_upkeep",Succeeded:true,VerifiedActions:1,OrderRows:1,
                PendingVerification:false,IsEndTurnGate:false,ProviderCallSequence:>0,Round:>0,
                Delivery:{Schema:1,MovePairVersion:null,OrderText:null,MovementAlert:null}} ||
                !string.IsNullOrEmpty(t.ErrorCode) || !Guid.TryParseExact(t.ReceiptId,"N",out var receipt) ||
                receipt==Guid.Empty || result is not {Succeeded:true,UpdatedView:{} last,March:null,SeaForecast:null,
                    ReadAlert:null,TurnAlert:null,AuditedActions:[{Cmd:{ActionType:"further_actions",Parameters:{Count:2} p} cmd,Res:{} response}]} ||
                !string.IsNullOrEmpty(result.ErrorCode) || cmd.ActionId!=t.ToolCallId ||
                p.GetValueOrDefault("armyIds") is not {} ids || !ids.Contains(',') ||
                !SingleRouteRequest(t.ArgumentsJson,ids) ||
                Identify(first,t.EmpireIndex,t.Turn) is not {} scope || Identify(last,t.EmpireIndex,t.Turn)!=scope ||
                first.Meta.CapturedAtUtc>=last.Meta.CapturedAtUtc ||
                first.Meta.SeatObservationSequence>=last.Meta.SeatObservationSequence ||
                ArmyReadinessOptions.Continuing(first) is not {Length:>=2 and <=6} actors ||
                ids!=string.Join(",",actors.Select(a=>a.ArmyGuid.ToString(CultureInfo.InvariantCulture))) ||
                p.GetValueOrDefault("origins")!=string.Join(",",actors.Select(a=>a.TileIndex.ToString(CultureInfo.InvariantCulture))))return [];

            var goals=new HashSet<int>();
            int? stopped=null;
            var keep=new List<Note>();
            var m=last.Meta;
            foreach(var actor in actors){
                ulong id=actor.ArmyGuid;
                if(FormationRoster.Select(first,false,id) is not {} original ||
                    Own(first,id,original.Units) is not {State:"Idle",GoToDestinationTileIndex:int goal,
                        GoToDestinationTurn:>=0,OwnCondition:{HasGoToAction:true,CanFurtherGoToAction:true}} a ||
                    Own(last,id,original.Units,true) is not {State:"Idle",
                        OwnCondition:{HasGoToAction:bool active,CanFurtherGoToAction:false}} b ||
                    goal<0 || goal>=(long)scope.Width*scope.Height || !goals.Add(goal) ||
                    goal==a.TileIndex || a.TileIndex==b.TileIndex ||
                    !RouteDisclosure.CurrentCell(first,goal) || !RouteDisclosure.CurrentCell(last,goal))return [];
                bool marked=FieldIdentity.Visible(last,b.TileIndex)?.VisibleArmyGuid==id;
                if(!active){
                    if(!marked || b.GoToDestinationTileIndex!=null || b.GoToDestinationTurn!=null)return [];
                    if(b.TileIndex!=goal){
                        if(actors.Length!=2 || stopped!=null)return [];
                        stopped=b.TileIndex;
                    }
                    continue;
                }
                if(b.GoToDestinationTileIndex!=goal || b.GoToDestinationTurn is not >=0 || b.TileIndex==goal)return [];
                if(marked)keep.Add(new(scope,t.Turn,m.SandboxFrame,m.SeatObservationSequence!.Value,
                    m.CapturedAtUtc,id,original.Units,goal,receipt,false,b.TileIndex));
            }
            if(keep.Count==0 || !SimulationOrderToolHandler.ContinuingMovePair(cmd,response,first,last) ||
                !BoundRecord(t,first,result))return [];
            if(stopped is int tile){
                // Never add a mixed pair to the ordinary history suffix. Require a complete,
                // replayed receipt with one individually verified early stop and one active peer.
                if(scope.Version=="0.6.20" && !notes.Keys.Any(k=>k.Seat==t.EmpireIndex) &&
                    !string.IsNullOrWhiteSpace(t.ToolCallId) && actors.All(x=>x.GoToDestinationTurn<int.MaxValue) &&
                    keep is [var other] && !goals.Contains(tile) && t.TargetKey=="" && result.TargetKey=="" &&
                    response.VerificationMessage?.Contains("continue_routes cannot resume this army.",StringComparison.Ordinal)==true &&
                    other.AfterContinuation is int at && actors.All(x=>OneCell(first,x.TileIndex)) &&
                    goals.All(x=>OneCell(first,x) && OneCell(last,x)) && OneCell(last,tile) && OneCell(last,at) &&
                    actors.Select(x=>x.TileIndex).Concat(goals).Append(tile).Append(at).Distinct().Count()==6)
                    afterStop[t.EmpireIndex]=other;
                return [];
            }
            return keep.ToArray();
        }
    }
}

namespace HumankindArena.Orchestrator.Tools
{
    public sealed partial class SimulationOrderToolHandler
    {
        internal static bool ContinuingMovePair(GameActionCommandDto cmd,GameActionResultDto ticket,
            EmpireCompleteHumanView before,EmpireCompleteHumanView after)
        {
            if(!BoundNativeChange(cmd,ticket,"OrderFurtherActions",before,after) || !ConsistentNativeResult(ticket) ||
                cmd.ActionType!="further_actions" || ticket.OutcomeKind!=OrderOutcomeKind.Applied || ticket.IsTimeout ||
                !string.IsNullOrEmpty(ticket.PathResultStatus) && ticket.PathResultStatus!="Success")return false;
            var (kind,text)=ArmyReadinessEvidence(cmd,ticket,before,after);
            return kind==OrderOutcomeKind.Applied && ticket.VerificationMessage==text &&
                text.Contains("\nOwn routes F",StringComparison.Ordinal) &&
                text.Contains("Route still active, destination not reached.",StringComparison.Ordinal);
        }
    }
}
