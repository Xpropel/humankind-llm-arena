using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    static long malformedStrikeReads;
    internal static long MalformedStrikeReads => System.Threading.Interlocked.Read(ref malformedStrikeReads);
    // Consume a single committed wake action. The caller owns the batch and
    // next-request guards. Keep no battle, unit, contact, or receipt text.
    internal static (decimal Before,decimal After)? StationaryLossRead(ToolCallAuditLine row,
        EmpireCompleteHumanView before,ToolProcessOutcome outcome)
    {
        try { return CommittedStationaryLoss(row,before,outcome); }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or
            OverflowException or NullReferenceException or IndexOutOfRangeException or KeyNotFoundException)
        {
            System.Threading.Interlocked.Increment(ref malformedStrikeReads);
            return null;
        }
    }

    private static (decimal Before,decimal After)? CommittedStationaryLoss(ToolCallAuditLine row,
        EmpireCompleteHumanView before,ToolProcessOutcome outcome)
    {
        if(row is not {ToolName:"battle_command",Succeeded:true,PendingVerification:false,
             ProviderCallSequence:>0,Round:>0,VerifiedActions:1,OrderRows:1,IsEndTurnGate:false,
             DegradedSoftGatePass:false,GateDecision:null,Observation:{} obs,Delivery:{} delivery} ||
           !string.IsNullOrEmpty(row.ErrorCode) || !string.IsNullOrEmpty(row.TargetKey) ||
           string.IsNullOrWhiteSpace(row.ToolCallId) || !Guid.TryParseExact(row.ReceiptId,"N",out var rid) || rid==Guid.Empty ||
           outcome is not {Succeeded:true,ReadAlert:null,TurnAlert:null,UpdatedView:{} after,
              AuditedActions:[(var cmd,var ticket)]} || cmd==null || ticket==null ||
           !string.IsNullOrEmpty(outcome.ErrorCode) || !string.IsNullOrEmpty(outcome.TargetKey) ||
           cmd.ActionId!=row.ToolCallId || cmd.Parameters?.GetValueOrDefault("operation")!=TacticalRules.Attack ||
           before?.Meta is not {IsAlive:true,WorldSeed:null,EmpireGuid:>0,SeatObservationSequence:>0,
              WorldWidth:>0,WorldHeight:>0,BridgeVersion:"0.6.20"} a ||
           after.Meta is not {IsAlive:true,WorldSeed:null,SeatObservationSequence:>0} b ||
           row.EmpireIndex<0 || row.EmpireIndex!=a.EmpireIndex || row.Turn!=a.Turn || a.Turn is <=0 or int.MaxValue ||
           a.NumberOfMajorEmpires<=row.EmpireIndex || b.NumberOfMajorEmpires!=a.NumberOfMajorEmpires ||
           a.EmpireGuid!=b.EmpireGuid || (long)a.WorldWidth*a.WorldHeight>int.MaxValue || !IdentifiedObservation(before) ||
           !(b.SeatObservationSequence>a.SeatObservationSequence) || a.CapturedAtUtc==default ||
           a.CapturedAtUtc.Offset!=TimeSpan.Zero || b.CapturedAtUtc.Offset!=TimeSpan.Zero ||
           b.CapturedAtUtc<=a.CapturedAtUtc || row.TimestampUtc.Offset!=TimeSpan.Zero || row.TimestampUtc<b.CapturedAtUtc ||
           !BoundNativeChange(cmd,ticket,"OrderBattleAttack",before,after) || !ConsistentNativeResult(ticket) ||
           ticket.OutcomeKind!=OrderOutcomeKind.Applied || OrderAudit.Kind(ticket)!=OrderAudit.Applied ||
           ticket.ObservedEndDeployment!=null || ticket.ObservedLicenseChange!=null || ticket.ObservedPingAcknowledgement!=null ||
           ticket.SubmittedTargetTile!=null || ticket.SubmittedVisibleSettlement!=null || !string.IsNullOrEmpty(ticket.SubmittedTargetKind) ||
           !string.IsNullOrEmpty(ticket.PathResultStatus) || ticket.ObservedTargetImpact is not
              {OwnIsDead:true,PrimaryAttackDamage:>0 and <1,Selection:{PenultimateTileIndex:null,Phase:"ContenderRound"} q} hit ||
           !BattleImpactChecks.Bound(row.EmpireIndex,row.Turn,cmd,ticket) || hit.AttackOrigin!=q.From ||
           hit.SelectionFrame!=a.SandboxFrame || hit.ObservedAtFrame<=a.SandboxFrame || hit.ObservedAtFrame>b.SandboxFrame ||
           q.GameId!=a.GameId || q.LoadId!=a.LoadId || !OriginalAttack(row.ArgumentsJson,q,a.WorldWidth,a.WorldHeight) ||
           string.IsNullOrWhiteSpace(ticket.VerificationMessage) || outcome.Feedback!="SUCCESS: "+ticket.VerificationMessage ||
           delivery!=ToolDeliveryProof.Capture(outcome.Feedback,row.EmpireIndex,row.Turn,before,after,row.ToolName,
               row.ArgumentsJson,action:row.ToolCallId) || delivery.BodyChars!=outcome.Feedback.Length ||
           obs.GameId!=a.GameId || obs.LoadId!=a.LoadId || obs.EmpireIndex!=row.EmpireIndex || obs.Turn!=a.Turn ||
           obs.InputFrame!=a.SandboxFrame || obs.ReturnedFrame!=b.SandboxFrame || obs.ActionIds is not [var id] ||
           id!=row.ToolCallId || obs.Returned is not {} returned)return null;

        int seat=row.EmpireIndex;
        BattleReportUnitDto? Actor(EmpireCompleteHumanView v,bool fallen,out BattleCompleteState panel)
        {
            panel=null!;
            if(v.Military?.ActiveBattles is not {} battles || battles.Any(u=>u==null) ||
               battles.Where(u=>u.BattleGuid==q.BattleGuid).Take(2).ToArray() is not [var found] ||
               !BattleCellVisibility.Current(found,seat) || found.CurrentRound!=q.Round ||
               found.BattleState!=(fallen?"ContenderRoundAcknowledge":"ContenderRound") ||
               !fallen && found.EmpirePlayingIndex!=seat ||
               found.ViewerTurn is not {RequireManualBattles:true,PlayerControlEnabled:true,ForceAIControl:false,
                    AutoDeploy:false,VisibleArenaTiles:{} visible,BattleSightOnly:{} local} t ||
               t.CurrentTurn!=q.BattleTurn || t.ViewerRole!=t.OwnGroupRole ||
               found.Report?.Units is not {} rows || rows.Any(u=>u==null) || found.Report.OwnEndRoundCount is not >=0 ||
               found.BattleUnits is not {} cards || cards.Any(u=>u==null) ||
               v.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} cells} || cells.Any(h=>h==null))return null;
            foreach(int tile in new[]{q.From,q.To}){
                int x=tile%a.WorldWidth,y=tile/a.WorldWidth;
                if(tile<0 || tile>=a.WorldWidth*a.WorldHeight || local.Contains(tile) || visible.Count(i=>i==tile)!=1 ||
                   cells.Where(h=>h.TileIndex==tile || h.Column==x && h.Row==y).Take(2).ToArray() is not [var cell] ||
                   cell.TileIndex!=tile || cell.Column!=x || cell.Row!=y || cell.VisibilityState!="LiveVisible")return null;
            }
            // A public occupied target cell is sufficient. No opponent identifier
            // is compared or carried into the later own-unit notice.
            if(cards.Where(u=>u.TileIndex==q.To).Take(2).ToArray() is not [var target] ||
               !target.IsVisibleToViewer || target.IsDead || target.BattleSightOnly || target.State!="Deployed" ||
               target.Column!=q.To%a.WorldWidth || target.Row!=q.To/a.WorldWidth ||
               target.EmpireIndex<0 || target.EmpireIndex==seat)return null;
            if(rows.Where(u=>u.TileIndex==q.From || u.EmpireIndex==seat &&
                  (u.BattleUnitGuid==q.Unit || u.UnitGuid==hit.OwnUnitGuid)).Take(2).ToArray() is not [var actor] ||
               actor.EmpireIndex!=seat || !actor.IsVisibleToViewer || actor.IsUndeployed || actor.ViewerTurn==null ||
               actor.ArmyGuid==0 || actor.UnitGuid!=hit.OwnUnitGuid || actor.BattleUnitGuid!=q.Unit ||
               actor.TileIndex!=q.From || actor.Column!=q.From%a.WorldWidth || actor.Row!=q.From/a.WorldWidth ||
               actor.IsDead!=fallen || actor.BattleUnitState!=(fallen?"Dead":"Deployed") ||
               string.IsNullOrWhiteSpace(actor.DefinitionName))return null;
            var here=cards.Where(u=>u.TileIndex==q.From || u.Column==actor.Column && u.Row==actor.Row ||
                u.EmpireIndex==seat && u.OwnBattleUnitGuid==q.Unit).Take(2).ToArray();
            if(fallen){
                if(actor.HealthRatio!=0f || here.Length!=0)return null;
            }else if(actor.HealthRatio is not (>0 and <=1) || TacticalGuard.UnitAt(found,q.From)!=actor ||
                here is not [var badge] || badge is not {State:"Deployed",IsVisibleToViewer:true,IsDead:false,BattleSightOnly:false} ||
                badge.OwnBattleUnitGuid!=q.Unit || badge.EmpireIndex!=seat || badge.TileIndex!=q.From ||
                badge.Column!=actor.Column || badge.Row!=actor.Row || badge.CombatHealthRatio!=actor.HealthRatio)return null;
            panel=found;
            return actor;
        }
        if(Actor(before,false,out var old) is not {} source || Actor(after,true,out var now) is not {} end ||
           source.ArmyGuid!=end.ArmyGuid || source.DefinitionName!=end.DefinitionName ||
           old.Report.OwnEndRoundCount!=now.Report.OwnEndRoundCount || !SameBattleParticipant(old,now,seat) ||
           !OwnAttackEvent(source,end,false) || !BattleImpactChecks.MatchesActor(before,cmd,ticket,q,end,b.SandboxFrame) ||
           CityReadings.Value(null,source.HealthRatio) is not decimal prior || decimal.Round(prior,3)!=prior || prior<=0 ||
           !LossSelection(obs.Input,false) || !LossSelection(returned,true) ||
           PlayerOrderObservation.Capture(seat,a.Turn,before,outcome) is not {Returned:{} replay} fresh ||
           obs.Input.GetRawText()!=fresh.Input.GetRawText() || returned.GetRawText()!=replay.GetRawText())return null;

        var evidence=BattleOrderEvidence(seat,cmd,ticket,before,after);
        var verified=VerifySimulationStateDiffOutcome(seat,cmd,ticket,before,after);
        string core=FormattableString.Invariant($"Battle {q.BattleGuid} recorded your attack_unit in round {q.Round}. ")+
            FormattableString.Invariant($"The selected contact's native damage ratio for this attack was {hit.PrimaryAttackDamage:G29}. ")+
            FormattableString.Invariant($"Your attacking battleUnitId={q.Unit} died in this exchange. ")+
            FormattableString.Invariant($"Check battle:{q.BattleGuid}:roster for current actions.");
        string own=FormattableString.Invariant($"\nOwn observations F{a.SandboxFrame} -> F{b.SandboxFrame}: battleUnitId={q.Unit} HP {prior*100:G29}% -> 0%. Other actions may have occurred in this interval.");
        if(!evidence.HasValue || evidence.Value.Outcome!=OrderOutcomeKind.Applied || evidence.Value.Feedback!=core ||
           ObservedTacticalChange(cmd,before,after)!=own || verified.Outcome!=OrderOutcomeKind.Applied ||
           ticket.VerificationMessage!=verified.Feedback || !LossProgress(before,after,out var tail) ||
           verified.Feedback!=core+own+tail)return null;
        return (prior,0m);
    }

    private static bool LossSelection(JsonElement stamp,bool after)=>
        stamp.ValueKind==JsonValueKind.Object && stamp.TryGetProperty("Selections",out var list) &&
        list.ValueKind==JsonValueKind.Array && list.GetArrayLength()==1 && list[0].ValueKind==JsonValueKind.Object &&
        list[0].TryGetProperty("OwnBattle",out var battle) && battle.ValueKind==JsonValueKind.Object &&
        battle.TryGetProperty("OwnActor",out var actor) && actor.ValueKind==JsonValueKind.Object &&
        actor.TryGetProperty("IsDead",out var dead) && dead.ValueKind==(after?JsonValueKind.True:JsonValueKind.False) &&
        battle.TryGetProperty("SelectedCell",out var cell) && cell.ValueKind==(after?JsonValueKind.Null:JsonValueKind.Object);

    // The era suffix is concurrent context, not a cause or an extra event.
    // Either no progress line was emitted or exactly the same Farmer entry
    // changed by one. Reproduce the complete line, never trim arbitrary text.
    private static bool LossProgress(EmpireCompleteHumanView before,EmpireCompleteHumanView after,out string tail)
    {
        tail="";
        var a=before.EraAndCulture;var b=after.EraAndCulture;
        if(a?.EraStars is not {} left || b?.EraStars is not {} right || a.CurrentEraIndex!=b.CurrentEraIndex ||
           a.EraStarsEarned!=b.EraStarsEarned || a.EraStarsRequired!=b.EraStarsRequired ||
           left.Count!=right.Count || left.Concat(right).Any(s=>s==null || string.IsNullOrWhiteSpace(s.DefinitionName)) ||
           left.Select(s=>s.DefinitionName).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=left.Count ||
           right.Select(s=>s.DefinitionName).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=right.Count)return false;
        int changes=0;
        foreach(var z in right){
            if(left.Where(s=>s.DefinitionName==z.DefinitionName).ToArray() is not [var x] ||
               x.Orientation!=z.Orientation || x.MaxLevel!=z.MaxLevel || x.UnlockedLevel!=z.UnlockedLevel)return false;
            if(EraProgress.Score(x)==EraProgress.Score(z))continue;
            if(++changes!=1 || z.DefinitionName!="Fame_EraStar_Farmer" || z.Orientation!="Farmer" ||
               right.Count(s=>s.Orientation=="Farmer")!=1 || a.CurrentEraIndex<=0 ||
               x.IsLocked==true || z.IsLocked==true || z.UnlockedLevel<0 || z.UnlockedLevel>=z.MaxLevel ||
               a.EraStarsEarned<0 || a.EraStarsRequired<=0 ||
               x.CurrentScoreExact is not decimal previous || z.CurrentScoreExact is not decimal current ||
               current<0 || previous-1!=current || x.CurrentScore!=(float)previous || z.CurrentScore!=(float)current ||
               x.NextThresholdExact is not decimal goal || goal<=previous || goal!=z.NextThresholdExact ||
               x.NextThreshold!=(float)goal || z.NextThreshold!=(float)goal)return false;
        }
        var progress=FormatMidTurnEraStarProgressDelta(before,after);
        if(changes==0)return progress==null;
        if(progress is not {Length:>1 and <=256} || progress[0]!='\n' || progress.Skip(1).Any(char.IsControl))return false;
        tail=progress;
        return true;
    }
}
