using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A wake can close immediately after an attack advances to acknowledgement.
    // Preserve only the actor's confirmed historical action and two own HP readings.
    internal static OwnWakeMove? WakeMove(string? receipt,string? callId,long sequence,int seat,int turn,
        EmpireCompleteHumanView? input,ToolProcessOutcome outcome)=>
        OwnAttackRead(receipt,callId,sequence,seat,turn,input,outcome,stationary:false);

    // Share the bound combat evidence only. No stationary event can enter move history.
    private static OwnWakeMove? OwnAttackRead(string? receipt,string? callId,long sequence,int seat,int turn,
        EmpireCompleteHumanView? input,ToolProcessOutcome outcome,bool stationary)
    {
        var after=outcome.UpdatedView;
        if(sequence<=0 || string.IsNullOrWhiteSpace(callId) || !Guid.TryParseExact(receipt,"N",out var key) ||
           key==Guid.Empty || !outcome.Succeeded || !string.IsNullOrEmpty(outcome.ErrorCode) ||
           outcome.ReadAlert!=null || outcome.TurnAlert!=null || outcome.AuditedActions is not [(var cmd,var ticket)] ||
           cmd?.ActionId!=callId || ticket?.ActionId!=callId || cmd.Parameters?.GetValueOrDefault("operation")!=(stationary?TacticalRules.Attack:TacticalRules.MoveAttack) ||
           input?.Meta is not {IsAlive:true,WorldSeed:null,EmpireGuid:>0,SeatObservationSequence:>0,WorldWidth:>0,
                WorldHeight:>0,BridgeVersion:"0.6.20"} a ||
           after?.Meta is not {IsAlive:true,WorldSeed:null,SeatObservationSequence:>0} b ||
           seat<0 || seat!=a.EmpireIndex || a.Turn!=turn || turn<1 || turn==int.MaxValue ||
           a.NumberOfMajorEmpires<=seat || b.NumberOfMajorEmpires!=a.NumberOfMajorEmpires ||
           a.EmpireGuid!=b.EmpireGuid || (long)a.WorldWidth*a.WorldHeight>int.MaxValue ||
           !IdentifiedObservation(input) || !(b.SeatObservationSequence>a.SeatObservationSequence) ||
           a.CapturedAtUtc==default || b.CapturedAtUtc<=a.CapturedAtUtc ||
           !BoundNativeChange(cmd,ticket,stationary?"OrderBattleAttack":"OrderBattleMoveAndAttack",input,after) || !ConsistentNativeResult(ticket) ||
           OrderAudit.Kind(ticket)!=OrderAudit.Applied || string.IsNullOrWhiteSpace(ticket.VerificationMessage) ||
           outcome.Feedback!="SUCCESS: "+ticket.VerificationMessage ||
           ticket.ObservedEndDeployment!=null || ticket.ObservedLicenseChange!=null || ticket.ObservedPingAcknowledgement!=null ||
           ticket.SubmittedTargetTile!=null || ticket.SubmittedVisibleSettlement!=null || !string.IsNullOrEmpty(ticket.SubmittedTargetKind) ||
           !string.IsNullOrEmpty(ticket.PathResultStatus) ||
           ticket.ObservedTargetImpact is not {OwnIsDead:false,PrimaryAttackDamage:>0 and <1,
               AttackOrigin:>=0,Selection:{PenultimateTileIndex:null,Phase:"ContenderRound"} q} hit ||
           !BattleImpactChecks.Bound(seat,turn,cmd,ticket) || q.GameId!=a.GameId || q.LoadId!=a.LoadId ||
           hit.ObservedAtFrame<=a.SandboxFrame || hit.ObservedAtFrame>b.SandboxFrame ||
           (q.From==hit.AttackOrigin)!=stationary || hit.AttackOrigin==q.To ||
           input.Military?.ActiveBattles?.Where(x=>x?.BattleGuid==q.BattleGuid).Take(2).ToArray() is not [var old] ||
           after.Military?.ActiveBattles?.Where(x=>x?.BattleGuid==q.BattleGuid).Take(2).ToArray() is not [var now] ||
           input.Map?.ExploredHexTiles is not {} cells || cells.Any(item=>item==null) ||
           old.BattleUnits is not {} cards || cards.Any(item=>item==null) ||
           old.BattleState!=q.Phase || now.BattleState!="ContenderRoundAcknowledge" ||
           old.EmpirePlayingIndex!=seat || old.CurrentRound!=q.Round || now.CurrentRound!=q.Round ||
           old.Report?.OwnEndRoundCount is not int count || count<0 || now.Report?.OwnEndRoundCount!=count)return null;
        BattleReportUnitDto? Actor(BattleCompleteState panel,int tile)
        {
            if(panel.IsFinished || panel.ArenaSize<=0 || panel.Report is not {Available:true,Units:{} units} report ||
               report.SimulationBattleState!=panel.BattleState || report.RoundCount!=q.Round ||
               panel.ViewerTurn is not {RequireManualBattles:true,PlayerControlEnabled:true,ForceAIControl:false,
                   OwnContenderVerified:true,OwnGroupRole:"Attacker" or "Defender"} v ||
               v.EmpireIndex!=seat || v.CurrentTurn!=q.BattleTurn || v.BattleState!=panel.BattleState ||
               tile<0 || tile>=(long)a.WorldWidth*a.WorldHeight ||
               units.Any(u=>u==null) || units.Where(u=>u.UnitGuid==hit.OwnUnitGuid || u.BattleUnitGuid==q.Unit)
                   .Take(2).ToArray() is not [var actor] ||
               actor.EmpireIndex!=seat || actor.ArmyGuid==0 || actor.BattleUnitGuid!=q.Unit || actor.UnitGuid!=hit.OwnUnitGuid ||
               actor.IsDead || !actor.IsVisibleToViewer || actor.IsUndeployed || actor.BattleUnitState!="Deployed" ||
               actor.TileIndex!=tile || actor.Column!=tile%a.WorldWidth || actor.Row!=tile/a.WorldWidth ||
               actor.HealthRatio is not (>0 and <=1) || string.IsNullOrWhiteSpace(actor.DefinitionName) ||
               TacticalGuard.UnitAt(panel,tile)!=actor)return null;
            return actor;
        }
        if(Actor(old,q.From) is not {} source || Actor(now,hit.AttackOrigin.Value) is not {} current ||
           source.ArmyGuid!=current.ArmyGuid || source.DefinitionName!=current.DefinitionName ||
           !SameBattleParticipant(old,now,seat) || !OwnAttackEvent(source,current,!stationary) ||
           !BattleImpactChecks.MatchesActor(input,cmd,ticket,q,current,b.SandboxFrame) ||
           CityReadings.Value(null,source.HealthRatio) is not decimal start ||
           CityReadings.Value(null,current.HealthRatio) is not decimal end ||
           decimal.Round(start,3)!=start || decimal.Round(end,3)!=end)return null;
        return new(key,sequence,a.GameId,a.LoadId,a.BridgeVersion,seat,a.EmpireGuid,turn,
            a.SandboxFrame,b.SandboxFrame,b.SeatObservationSequence.Value,b.CapturedAtUtc,
            a.WorldWidth,a.WorldHeight,a.WorldWrap,a.NumberOfMajorEmpires,start,end);
    }
}
