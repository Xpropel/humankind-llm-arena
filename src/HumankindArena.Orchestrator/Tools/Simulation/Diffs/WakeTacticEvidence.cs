using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// Only the participant's own identifiers survive. The old selection is never
// resolved against the next menu or used to infer a target, a kill or a result.
internal sealed record OwnTactic(ulong Battle,ulong Unit,ulong Member,ulong Army,string Role,
    string Action,int BattleTurn,int Round)
{
    private static bool Bound(BattleCompleteState battle,int seat) =>
        BattleCellVisibility.Current(battle,seat) && battle.CurrentRound>=0 && battle.Report.Units!=null &&
        battle.ViewerTurn is {RequireManualBattles:true,PlayerControlEnabled:true,ForceAIControl:false} t &&
        t.ViewerRole is ("Attacker" or "Defender") && t.ViewerRole==t.OwnGroupRole &&
        battle.AttackerEmpireIndex>=0 && battle.DefenderEmpireIndex>=0 &&
        battle.AttackerEmpireIndex!=battle.DefenderEmpireIndex;

    internal static BattleReportUnitDto? Actor(BattleCompleteState battle,int seat,ulong unit,ulong member,
        int width,int height)
    {
        if(unit==0 || member==0 || !Bound(battle,seat) || battle.Report.Units.Any(x=>x==null) ||
           battle.Report.Units.Where(x=>x.BattleUnitGuid==unit || x.UnitGuid==member).Take(2).ToArray()
               is not [{ArmyGuid:>0,IsVisibleToViewer:true,IsDead:false,IsUndeployed:false,
                   BattleUnitState:"Deployed",ViewerTurn:not null,TileIndex:>=0} row] ||
           row.BattleUnitGuid!=unit || row.UnitGuid!=member || row.EmpireIndex!=seat ||
           width<=0 || row.TileIndex>=(long)width*height || row.Column!=row.TileIndex%width ||
           row.Row!=row.TileIndex/width || TacticalGuard.UnitAt(battle,row.TileIndex)!=row ||
           string.IsNullOrWhiteSpace(row.DefinitionName) || battle.BattleUnits==null ||
           battle.BattleUnits.Any(u=>u==null || (u.OwnBattleUnitGuid==unit || u.TileIndex==row.TileIndex) &&
               (u.EmpireIndex!=seat || u.IsDead || !u.IsVisibleToViewer || u.TileIndex!=row.TileIndex ||
                u.Column!=row.Column || u.Row!=row.Row || u.OwnBattleUnitGuid is ulong alias && alias!=unit)) ||
           battle.BattleUnits.Count(u=>u.TileIndex==row.TileIndex)>1)return null;
        return row;
    }

    // The old battle can leave the active list. An empty, partial or conflicting
    // list cannot authorize a reminder. Another battle supplies no old facts.
    internal bool Compatible(EmpireCompleteHumanView view)
    {
        var m=view.Meta;
        if(!EmpireTurnToolSession.HasDecisionFrame(view) || view.Military?.ActiveBattles is not {Count:>0} rows ||
           rows.Any(b=>b==null || b.BattleGuid==0) || rows.Select(b=>b.BattleGuid).Distinct().Count()!=rows.Count ||
           view.Map?.ExploredHexTiles is not {} tiles || view.Map.ExploredTerritories==null ||
           view.Map.TotalWorldTiles!=(long)m.WorldWidth*m.WorldHeight || tiles.Count!=view.Map.ExploredTileCount ||
           view.DiagnosticsWarnings?.Contains("Missing explored tile metadata. Map is incomplete.")!=false)return false;
        foreach(var other in rows.Where(b=>b.BattleGuid!=Battle))
            if(other.Report?.Units?.Any(u=>u==null || u.BattleUnitGuid==Unit || u.UnitGuid==Member)==true ||
               other.BattleUnits?.Any(u=>u==null || u.OwnBattleUnitGuid==Unit)==true)return false;
        if(rows.SingleOrDefault(x=>x.BattleGuid==Battle) is {} b)
            return Actor(b,m.EmpireIndex,Unit,Member,m.WorldWidth,m.WorldHeight)?.ArmyGuid==Army &&
                b.ViewerTurn.OwnGroupRole==Role && (b.ViewerTurn.CurrentTurn>BattleTurn ||
                b.ViewerTurn.CurrentTurn==BattleTurn && b.CurrentRound>=Round);
        return view.Military.ActiveSieges?.All(s=>s!=null && s.BattleGuid!=Battle)==true &&
            rows.All(x=>Bound(x,m.EmpireIndex) && x.BattleUnits!=null && x.Report.Units.All(u=>u!=null)) &&
            rows.Any(x=>TacticalRules.IsOurPhase(x,m.EmpireIndex));
    }
}

public sealed partial class SimulationOrderToolHandler
{
    private static bool WakeSelection(string raw,string op,BattleCellRequest q,int width,int height)
    {
        if(raw is not {Length:>0 and <=1024} || width<=0 || height<=0)return false;
        using var doc=JsonDocument.Parse(raw);
        var p=doc.RootElement;
        bool Text(string key,string value)=>p.TryGetProperty(key,out var item) &&
            item.ValueKind==JsonValueKind.String && item.ValueEquals(value);
        bool Axis(string key,int value)=>p.TryGetProperty(key,out var item) &&
            item.ValueKind==JsonValueKind.Number && item.TryGetInt32(out int n) && n==value;
        return p.ValueKind==JsonValueKind.Object && p.EnumerateObject().Count()==(op==TacticalRules.EndRound?2:5) &&
            Text("battleId",q.BattleGuid.ToString(CultureInfo.InvariantCulture)) && Text("action",op) &&
            (op==TacticalRules.EndRound || q.Unit!=0 && q.To>=0 && q.To<(long)width*height &&
             Text("battleUnitId",q.Unit.ToString(CultureInfo.InvariantCulture)) &&
             Axis("x",q.To%width) && Axis("y",q.To/width));
    }

    // Both orders in a pair are verified independently. Rebuild the batch
    // suffix with the production formatter instead of stripping an arbitrary tail.
    internal static bool TacticEvidence(ToolCallAuditLine row,LlmToolCall call,
        EmpireCompleteHumanView before,ToolProcessOutcome outcome,string signed,
        EmpireTurnToolSession.BattleCommandBatchTracker tracker,bool firstOfPair,
        out RoundExitReceipt? exit,out OwnTactic? fact)
    {
        exit=null;
        fact=null;
        int seat=row.EmpireIndex;
        var a=before.Meta;
        if(row is not {Succeeded:true,VerifiedActions:1,OrderRows:1,PendingVerification:false,
                IsEndTurnGate:false,DegradedSoftGatePass:false,GateDecision:null,
                Delivery:{Schema:1} proof,Observation:{ActionIds:[var id],Returned:{} returned} obs} ||
           !string.IsNullOrEmpty(row.ErrorCode) || !Guid.TryParseExact(row.ReceiptId,"N",out var key) ||
           key==Guid.Empty || row.ReceiptId!=key.ToString("N") || row.ToolName!="battle_command" ||
           call.Name!=row.ToolName || call.Id!=id || row.ToolCallId!=id || call.ArgumentsJson!=row.ArgumentsJson ||
           outcome is not {Succeeded:true,ReadAlert:null,TurnAlert:null,UpdatedView:{} after,
               AuditedActions:[(var cmd,var ticket)]} || !string.IsNullOrEmpty(outcome.ErrorCode) ||
           row.TargetKey!=outcome.TargetKey || cmd.ActionType!="battle_tactical" || cmd.ActionId!=id ||
           row.Turn!=a.Turn || seat!=a.EmpireIndex || ticket.OutcomeKind!=OrderOutcomeKind.Applied ||
           OrderAudit.Kind(ticket)!=OrderAudit.Applied || !ConsistentNativeResult(ticket) ||
           ticket.ObservedEndDeployment!=null || ticket.ObservedLicenseChange!=null ||
           ticket.ObservedPingAcknowledgement!=null || ticket.ObservedDisband!=null ||
           ticket.ObservedBuyout!=null || ticket.ObservedAirReport!=null || ticket.ObservedWallBreach!=null ||
           ticket.EngagementReceipt!=null || !string.IsNullOrEmpty(ticket.PathResultStatus) ||
           ticket.SubmittedTargetTile!=null || ticket.SubmittedVisibleSettlement!=null ||
           !string.IsNullOrEmpty(ticket.SubmittedTargetKind) ||
           string.IsNullOrWhiteSpace(ticket.VerificationMessage) ||
           cmd.Parameters?.GetValueOrDefault("operation") is not string op ||
           (firstOfPair?op!=TacticalRules.EndRound:op is not (TacticalRules.Move or TacticalRules.Attack)) ||
           !BoundNativeChange(cmd,ticket,firstOfPair?"OrderBattleEndRound":
               op==TacticalRules.Move?"OrderBattleMove":"OrderBattleAttack",before,after) ||
           TacticalRules.Resolve(before,cmd.Parameters) is not {Phase:"ContenderRound",BattleTurn:>=0,Round:>=0} q ||
           q.GameId!=a.GameId || q.LoadId!=a.LoadId || q.Viewer!=seat || q.Turn!=a.Turn ||
           !WakeSelection(row.ArgumentsJson,op,q,a.WorldWidth,a.WorldHeight) ||
           TacticalGuard.Find(before,q.BattleGuid) is not {} old || !TacticalRules.IsOurPhase(old,seat) ||
           TacticalGuard.Find(after,q.BattleGuid) is not {} next || !SameBattleParticipant(old,next,seat) ||
           proof!=ToolDeliveryProof.Capture(signed,seat,a.Turn,before,after,row.ToolName,row.ArgumentsJson,action:id) ||
           proof.BodyChars!=signed.Length || signed!=outcome.Feedback ||
           obs.InputFrame!=a.SandboxFrame || obs.ReturnedFrame!=after.Meta.SandboxFrame || obs.EmpireIndex!=seat ||
           obs.GameId!=a.GameId || obs.LoadId!=a.LoadId || obs.Turn!=a.Turn ||
           PlayerOrderObservation.Capture(seat,a.Turn,before,outcome) is not {Returned:{} final} fresh ||
           !SameBattleRead(obs.Input,fresh.Input,firstOfPair) || !SameBattleRead(returned,final,firstOfPair))return false;
        if(firstOfPair)
        {
            if(ticket.ObservedTargetImpact!=null || ticket.ObservedTargetDeath!=null || ticket.ObservedBattleMove!=null ||
               (exit=WakeEndRound(row.ReceiptId,seat,a.Turn,before,outcome))==null)return false;
        }
        else
        {
            bool move=op==TacticalRules.Move;
            if ((move ? ticket.ObservedBattleMove?.OwnUnitGuid : ticket.ObservedTargetImpact?.OwnUnitGuid)
                is not ulong member || member == 0) return false;
            if(old.BattleState!=q.Phase || next.BattleState!="ContenderRoundAcknowledge" ||
               old.CurrentRound!=q.Round || next.CurrentRound!=q.Round ||
               old.ViewerTurn.CurrentTurn!=q.BattleTurn || next.ViewerTurn.CurrentTurn!=q.BattleTurn ||
               old.Report?.OwnEndRoundCount is not >=0 || old.Report.OwnEndRoundCount!=next.Report?.OwnEndRoundCount ||
               OwnTactic.Actor(old,seat,q.Unit,member,a.WorldWidth,a.WorldHeight) is not {} prior ||
               OwnTactic.Actor(next,seat,q.Unit,member,a.WorldWidth,a.WorldHeight) is not {} actor ||
               prior.ArmyGuid!=actor.ArmyGuid || prior.DefinitionName!=actor.DefinitionName ||
               prior.TileIndex!=q.From || actor.TileIndex!=(move?q.To:q.From) ||
               !TacticalRules.CanSelect(old,prior,seat,op))return false;
            if(move)
            {
                if(q.Target!="open" || !BattleMoveChecks.Confirmed(before,cmd,ticket,q,after.Meta.SandboxFrame) ||
                   !(ticket.ObservedBattleMove.ObservedAtFrame>a.SandboxFrame))return false;
            }
            else if(ticket.ObservedTargetImpact is not {OwnIsDead:false} impact || !(impact.ObservedAtFrame>a.SandboxFrame) ||
                !OwnAttackEvent(prior,actor,false) ||
                !BattleImpactChecks.MatchesActor(before,cmd,ticket,q,actor,after.Meta.SandboxFrame))return false;
            fact=new(q.BattleGuid,q.Unit,member,actor.ArmyGuid,old.ViewerTurn.OwnGroupRole,op,q.BattleTurn,q.Round);
        }
        var (kind,text)=VerifySimulationStateDiffOutcome(seat,cmd,ticket,before,after);
        if(kind!=OrderOutcomeKind.Applied || text!=ticket.VerificationMessage || tracker.TryHalt(call,before)!=null)
            return false;
        return tracker.RecordOutcome(call,outcome with {Feedback="SUCCESS: "+text},after).Feedback==signed;
    }

    private static bool SameBattleRead(JsonElement recorded,JsonElement actual,bool endRound) =>
        recorded.ValueKind==JsonValueKind.Object && recorded.GetRawText()==actual.GetRawText() &&
        actual.GetProperty("Selections").EnumerateArray().ToArray() is [var selection] &&
        selection.ValueKind==JsonValueKind.Object && selection.TryGetProperty("OwnBattle",out var battle) &&
        battle.ValueKind==JsonValueKind.Object &&
        (endRound || battle.GetProperty("OwnActor").ValueKind==JsonValueKind.Object);
}
