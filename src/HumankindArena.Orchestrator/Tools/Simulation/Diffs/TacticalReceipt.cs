using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static bool HasEngineFailureFlags(GameActionResultDto? ticket) =>
        ticket?.EngineFailureFlags is { Count: > 0 };

    private static bool TacticalTicket(GameActionCommandDto cmd,GameActionResultDto ticket,string op,bool allowLegacyNullPost=false)
    {
        string? native=op switch
        {
            TacticalRules.EndRound => "OrderBattleEndRound",
            TacticalRules.EndUnit => "OrderBattleEndUnitRound",
            TacticalRules.Attack or TacticalRules.Breach => "OrderBattleAttack",
            TacticalRules.MoveAttack or TacticalRules.MoveBreach => "OrderBattleMoveAndAttack",
            _ => null
        };
        return native!=null && cmd.ActionType=="battle_tactical" && ticket.Succeeded && !IsTimeoutResult(ticket) &&
            !HasEngineFailureFlags(ticket) &&
            ticket.OrderType==native && ticket.ActionId==cmd.ActionId &&
            ticket.ActionType is (null or "" or "battle_tactical") && ticket.OrderResponse=="Valid" &&
            (ticket.PostOrderResponse=="Valid" || (allowLegacyNullPost && ticket.PostOrderResponse==null));
    }

    private static bool ManeuverReceipt(GameActionCommandDto command,GameActionResultDto ticket,string operation,
        BattleCompleteState old,BattleCompleteState next,int me)
    {
        string? native=operation switch
        {
            TacticalRules.Move=>"OrderBattleMove",
            TacticalRules.Swap=>"OrderBattleMoveSwap",
            TacticalRules.Reorder=>"OrderBattleChangeReserveUnitOrder",
            TacticalRules.Deploy=>"OrderBattleUnitConfirmDeployment",
            _=>null
        };
        if (native==null || HasEngineFailureFlags(ticket) || !MatchingAcknowledgement(command,ticket,native) || ticket.PostOrderResponseValue!=1 ||
            ticket.ObservedTargetDeath!=null || ticket.ObservedTargetImpact!=null || ticket.ObservedEndRound!=null ||
            ticket.ObservedEndDeployment!=null || ticket.ObservedWallBreach!=null ||
            (operation!=TacticalRules.Move && ticket.ObservedBattleMove!=null) ||
            ticket.ObservedBuyout!=null || ticket.ObservedDisband!=null ||
            ticket.ObservedAirReport!=null || ticket.ObservedLicenseChange!=null || ticket.ObservedPingAcknowledgement!=null ||
            ticket.EngagementReceipt!=null || !DeploymentEndChecks.OwnParticipant(old,me) ||
            !DeploymentEndChecks.OwnParticipant(next,me) || !SameBattleParticipant(old,next,me) ||
            next.IsFinished || next.BattleState!=old.BattleState || old.CurrentRound!=next.CurrentRound ||
            next.ViewerTurn.CurrentTurn!=old.ViewerTurn.CurrentTurn || old.Report?.Available!=true ||
            next.Report?.Available!=true || old.Report.RoundCount!=old.CurrentRound ||
            next.Report.RoundCount!=next.CurrentRound || old.Report.SimulationBattleState!=old.BattleState ||
            next.Report.SimulationBattleState!=next.BattleState)return false;
        return true;
    }

    private static bool SingleNewEvent(int? start,int? end) =>
        start is >=0 and <int.MaxValue && end==start+1;

    private static bool SameBattleParticipant(BattleCompleteState old,BattleCompleteState next,int me)
    {
        var turn=next.ViewerTurn;
        return turn?.EmpireIndex==me && turn.BattleState==next.BattleState && turn.OwnContenderVerified!=false &&
            TacticalGuard.Participant(next,me) && old.AttackerEmpireIndex==next.AttackerEmpireIndex &&
            old.DefenderEmpireIndex==next.DefenderEmpireIndex && old.ViewerTurn.ViewerRole==turn.ViewerRole &&
            old.ViewerTurn.OwnGroupRole==turn.OwnGroupRole;
    }

    // Path 8: A failed siege sortie transitions back to SiegeContinued (20) / Siege (2),
    // swapping tactical Attacker/Defender back to the siege's original Besieger/Defender
    // while keeping the exact same BattleGuid and SiegeGuid active in ActiveSieges.
    internal static bool IsSortieRoleSwapToSiege(
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,
        BattleCompleteState old,
        BattleCompleteState? next,
        int me)
    {
        if (before?.Military?.ActiveSieges==null || after?.Military?.ActiveSieges==null ||
            old?.ViewerTurn==null || next?.ViewerTurn==null || next.IsFinished ||
            next.BattleGuid!=old.BattleGuid || old.BattleGuid==0UL ||
            next.BattleState is not ("SiegeContinued" or "Siege") ||
            next.ViewerTurn.EmpireIndex!=me || next.ViewerTurn.BattleState!=next.BattleState ||
            next.ViewerTurn.OwnContenderVerified==false || !TacticalGuard.Participant(next,me))
            return false;
        var priorSieges=before.Military.ActiveSieges.Where(s=>s!=null && s.BattleGuid==old.BattleGuid).Take(2).ToArray();
        var afterSieges=after.Military.ActiveSieges.Where(s=>s!=null && s.BattleGuid==old.BattleGuid).Take(2).ToArray();
        if (priorSieges.Length!=1 || afterSieges.Length!=1)return false;
        var sBefore=priorSieges[0];
        var sAfter=afterSieges[0];
        if (sBefore.SiegeGuid==0UL || sBefore.SiegeGuid!=sAfter.SiegeGuid ||
            sBefore.SiegeDataStale || sAfter.SiegeDataStale ||
            sBefore.BesiegerEmpireIndex<0 || sBefore.DefenderEmpireIndex<0 ||
            sBefore.BesiegerEmpireIndex==sBefore.DefenderEmpireIndex ||
            sBefore.BesiegerEmpireIndex!=sAfter.BesiegerEmpireIndex ||
            sBefore.DefenderEmpireIndex!=sAfter.DefenderEmpireIndex ||
            (sBefore.SettlementGuid!=0UL && sAfter.SettlementGuid!=0UL && sBefore.SettlementGuid!=sAfter.SettlementGuid) ||
            (sBefore.TileIndex>=0 && sAfter.TileIndex>=0 && sBefore.TileIndex!=sAfter.TileIndex))
            return false;
        if (old.AttackerEmpireIndex!=sBefore.DefenderEmpireIndex ||
            old.DefenderEmpireIndex!=sBefore.BesiegerEmpireIndex ||
            next.AttackerEmpireIndex!=sAfter.BesiegerEmpireIndex ||
            next.DefenderEmpireIndex!=sAfter.DefenderEmpireIndex)
            return false;
        if (me==sAfter.BesiegerEmpireIndex)
            return next.ViewerTurn.ViewerRole=="Attacker" && old.ViewerTurn.ViewerRole=="Defender";
        if (me==sAfter.DefenderEmpireIndex)
            return next.ViewerTurn.ViewerRole=="Defender" && old.ViewerTurn.ViewerRole=="Attacker";
        return TacticalGuard.VerifiedReinforcement(old,me) && TacticalGuard.VerifiedReinforcement(next,me) &&
               old.ViewerTurn.OwnGroupRole is "Attacker" or "Defender" &&
               next.ViewerTurn.OwnGroupRole is "Attacker" or "Defender" &&
               next.ViewerTurn.OwnGroupRole!=old.ViewerTurn.OwnGroupRole;
    }

    private static bool SameBattleParticipantOrSortieReturn(
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,
        BattleCompleteState old,
        BattleCompleteState next,
        int me) =>
        SameBattleParticipant(old,next,me) || IsSortieRoleSwapToSiege(before,after,old,next,me);

    // Zero-false-positive closure evidence: NEVER equate `next == null` alone with success.
    // Requires a newly delivered ParticipantAftermath (same turn or T->T+1 carryover) OR a
    // verified RetainedBattleResults entry bound to this exact battle and seat.
    internal static bool HasClosedBattleResult(
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        BattleCompleteState old,out string closureSummary,
        string? requiredVictoryType=null,string? requiredGroupResult=null,
        bool requireSiege=false,int? eventFrame=null)
    {
        closureSummary=string.Empty;
        if (before?.Meta==null || after?.Meta==null || old?.ViewerTurn==null || old.BattleGuid==0UL ||
            after.Military?.ActiveBattles?.Any(b=>b==null || b.BattleGuid==old.BattleGuid)!=false)
            return false;

        // 1. Same-turn newly closed BattleAftermath notification
        if (before.Meta.Turn==after.Meta.Turn &&
            ParticipantAftermath.NewlyClosed(before,after,old) is {} sameTurn)
        {
            if ((!requireSiege || sameTurn.Siege) &&
                (requiredVictoryType==null || sameTurn.Resolution==requiredVictoryType) &&
                (requiredGroupResult==null || sameTurn.Result==requiredGroupResult))
            {
                closureSummary=sameTurn.Summary;
                return true;
            }
            return false;
        }

        // 2. Turn T -> T+1 boundary closure (carried-over aftermath notification OR RetainedBattleResults)
        if (after.Meta.Turn==before.Meta.Turn+1)
        {
            int me=before.Meta.EmpireIndex;
            var priorNotes=before.EventsAndNotifications?.RecentNotifications;
            bool HadPriorBattleNote(int notifId,ulong battleGuid) => priorNotes==null || priorNotes.Any(n=>n!=null &&
                (n.NotificationId==notifId || n.Fields!=null && n.Fields.TryGetValue("BattleGUID",out var raw) &&
                 ulong.TryParse(raw,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var g) && g==battleGuid));

            var carried=ParticipantAftermath.Recent(after).FirstOrDefault(r=>
                r.Id==old.BattleGuid && r.UsedToBeDeletionLocked &&
                (r.FirstSeen==before.Meta.Turn && !r.IsNewThisTurn ||
                 r.FirstSeen==after.Meta.Turn && r.IsNewThisTurn) &&
                (r.IsThirdParty
                    ? old.ViewerTurn.EmpireIndex==me && old.ViewerTurn.ViewerRole=="Reinforcement" &&
                      old.ViewerTurn.OwnContenderVerified==true && old.ViewerTurn.OwnGroupRole==r.OwnGroupRole
                    : r.Attacker.HasValue && r.Defender.HasValue &&
                      (r.Attacker.Value==old.AttackerEmpireIndex && r.Defender.Value==old.DefenderEmpireIndex ||
                       r.Siege && r.Defender.Value==old.AttackerEmpireIndex && r.Attacker.Value==old.DefenderEmpireIndex &&
                       before.Military?.ActiveSieges?.Count(s=>s!=null && s.BattleGuid==old.BattleGuid &&
                           s.SiegeState=="Sortie" && s.BesiegerEmpireIndex==r.Attacker.Value &&
                           s.DefenderEmpireIndex==r.Defender.Value)==1)));
            if (carried!=null && !HadPriorBattleNote(carried.Notification,old.BattleGuid))
            {
                if ((!requireSiege || carried.Siege) &&
                    (requiredVictoryType==null || carried.Resolution==requiredVictoryType) &&
                    (requiredGroupResult==null || carried.Result==requiredGroupResult))
                {
                    closureSummary=carried.Summary;
                    return true;
                }
                return false;
            }

            if (BattleResultHistory.Safe(after) &&
                before.Military?.RetainedBattleResults?.Any(r=>r!=null && r.BattleGuid==old.BattleGuid)!=true)
            {
                var retained=after.Military.RetainedBattleResults.Where(r=>
                    r!=null && r.BattleGuid==old.BattleGuid && r.ObservedAtTurn==before.Meta.Turn &&
                    r.ViewerEmpireIndex==me && r.GameId==before.Meta.GameId && r.LoadId==before.Meta.LoadId &&
                    // Cleanup cannot predate a witnessed order event or establish order on the input frame.
                    (!ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) || before.Meta.SandboxFrame>=0 &&
                     r.ObservedAtFrame>before.Meta.SandboxFrame && (!eventFrame.HasValue || r.ObservedAtFrame>=eventFrame)) &&
                    r.OwnGroupRole==old.ViewerTurn.OwnGroupRole).Take(2).ToArray();
                if (retained.Length==1)
                {
                    var row=retained[0];
                    if ((!requireSiege || row.WasSiege==true) &&
                        (requiredVictoryType==null || row.VictoryType==requiredVictoryType) &&
                        (requiredGroupResult==null || row.GroupResult==requiredGroupResult))
                    {
                        closureSummary=$"Battle {row.BattleGuid} closed | {row.GroupResult} ({row.VictoryType}), rounds={row.NumberOfRounds}, siege={row.WasSiege}, observed T{row.ObservedAtTurn}.";
                        return true;
                    }
                    return false;
                }
            }
        }
        return false;
    }

    // Only continue the caller's existing read-only refresh while another frame
    // could resolve this selection. Never send an order or use elapsed time as evidence.
    internal static bool AwaitTacticalReceipt(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if (cmd.ActionType!="battle_tactical" || !cmd.Parameters.TryGetValue("operation",out var op) ||
            !TacticalTicket(cmd,ticket,op) || !PlayerViewBoundary.SameFrameScope(before,after) ||
            before.Meta.BridgeVersion!=after.Meta.BridgeVersion || after.Meta.SandboxFrame<before.Meta.SandboxFrame ||
            TacticalRules.Resolve(before,cmd.Parameters) is not { } q ||
            op==TacticalRules.EndRound && !TacticalRules.Same(q,ticket.ObservedEndRound))return false;
        if (after.Meta.SandboxFrame==before.Meta.SandboxFrame || after.UnavailableSections?.Count>0)return true;
        var old=TacticalRules.Find(before,q.BattleGuid);
        var next=TacticalRules.Find(after,q.BattleGuid);
        if (next==null || !SameBattleParticipant(old,next,q.Viewer) || next.IsFinished ||
            next.ViewerTurn.ForceAIControl!=false || !next.ViewerTurn.PlayerControlEnabled)return false;
        // A later refresh cannot add missing native evidence to a closed
        // ticket. Stop once the exact acting unit has its new personal event.
        if (op is TacticalRules.Attack or TacticalRules.MoveAttack &&
            ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,19) &&
            ticket.ObservedTargetImpact==null && ticket.ObservedTargetDeath==null &&
            old.Report?.Units?.Where(x=>x?.EmpireIndex==q.Viewer && x.BattleUnitGuid==q.Unit).Take(2).ToArray() is [var initial] &&
            next.Report?.Units?.Where(x=>x?.EmpireIndex==q.Viewer && x.BattleUnitGuid==q.Unit).Take(2).ToArray() is [var current] &&
            initial.UnitGuid==current.UnitGuid && initial.ArmyGuid==current.ArmyGuid &&
            old.Report.SimulationBattleState==old.BattleState && next.Report.SimulationBattleState==next.BattleState &&
            old.Report.RoundCount==q.Round && next.Report.RoundCount==q.Round &&
            OwnAttackEvent(initial,current,op==TacticalRules.MoveAttack))return false;
        // Once a complete frame loses that visible contact, a later unit of
        // the same type on this cell cannot prove the original one's fate.
        // Do not spend the remaining poll budget sampling a replacement.
        if (op is TacticalRules.Attack or TacticalRules.MoveAttack && next.Report?.Available==true &&
            next.Report.RoundCount==next.CurrentRound && !TacticalRules.VisibleAttackTarget(after,q))return false;
        return next.ViewerTurn.CurrentTurn==q.BattleTurn && next.CurrentRound==q.Round &&
            next.BattleState==q.Phase && next.EmpirePlayingIndex==q.Viewer;
    }

    // A native EndEmpireRound row alone can also come from ForceNextState.
    // The optional receipt is attached only by the exact manual order processor.
    private static bool NativeEndRound(GameActionCommandDto cmd,GameActionResultDto ticket,BattleCellRequest q)
    {
        return q.Phase=="ContenderRound" && q.Unit==0 && !string.IsNullOrWhiteSpace(cmd.ActionId) &&
            TacticalTicket(cmd,ticket,TacticalRules.EndRound) && ticket.ActionType==cmd.ActionType &&
            ticket.PostOrderResponse=="Valid" && TacticalRules.Same(q,ticket.ObservedEndRound);
    }

    private static bool ObservedPhaseExit(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        BattleCompleteState old,BattleCompleteState next,int me)
    {
        if (IsSortieRoleSwapToSiege(before,after,old,next,me))
            return next.ViewerTurn.ForceAIControl!=true && next.ViewerTurn.PlayerControlEnabled;
        if (!SameBattleParticipant(old,next,me))return false;
        var turn=next.ViewerTurn;
        if (turn.CurrentTurn<old.ViewerTurn.CurrentTurn || old.CurrentRound is not >=0 || next.CurrentRound is not >=0 ||
            next.CurrentRound<old.CurrentRound || turn.ForceAIControl!=false || !turn.PlayerControlEnabled)return false;
        int? first=old.Report?.OwnEndRoundCount,last=next.Report?.OwnEndRoundCount;
        if (first.HasValue && last.HasValue && !SingleNewEvent(first,last))return false;
        return next.CurrentRound>old.CurrentRound || turn.CurrentTurn>old.ViewerTurn.CurrentTurn ||
            next.BattleState is "ContenderRoundAcknowledge" or "WaitingSandboxTurnBegin" or "Result" or "ResultAcknowledge" ||
            next.BattleState=="ContenderRound" && next.EmpirePlayingIndex>=0 && next.EmpirePlayingIndex!=me;
    }

    // A ready player's final tactical input can release the world turn barrier.
    // Return only the previous turn's verified outcome, never text or data from T+1.
    internal static (OrderOutcomeKind Outcome,string Feedback)? TryBoundaryEndRound(int me,
        GameActionCommandDto cmd,GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if (cmd==null || ticket==null || before?.Meta==null ||
            !PlayerViewBoundary.NextTurnAfterReady(before,after,me,before.Meta.Turn,before.Meta.IsReady==true) ||
            before.UnavailableSections?.Count!=0 || after.UnavailableSections?.Count!=0 ||
            after.Military?.ActiveBattles==null || after.Military.ActiveBattles.Any(b=>b==null))
            return null;

        if (cmd.ActionType=="confirm_battle")
        {
            if (!ulong.TryParse(cmd.Parameters?.GetValueOrDefault("battleGuid"),out ulong cid))return null;
            var cold=TacticalRules.Find(before,cid);
            if (cold?.ViewerTurn==null || cold.ViewerTurn.EmpireIndex!=me || !TacticalGuard.Participant(cold,me) ||
                cold.BattleState!="Confirmation" || TacticalGuard.Confirmation(cold,me)!=false ||
                !MatchingAcknowledgement(cmd,ticket,"OrderBattleConfirmation") || ticket.PostOrderResponseValue!=1)
                return null;
            var crows=after.Military.ActiveBattles.Where(b=>b.BattleGuid==cid).Take(2).ToArray();
            if (crows.Length==0 && HasClosedBattleResult(before,after,cold,out string confirmClosure))
                return (OrderOutcomeKind.Applied,$"Battle {cid} confirmation accepted and the battle closed. {confirmClosure}");
            if (crows.Length==1 && SameBattleParticipantOrSortieReturn(before,after,cold,crows[0],me) &&
                TacticalGuard.Confirmation(crows[0],me)==true &&
                (crows[0].ViewerTurn.WantsInstantResolve==false ||
                 !crows[0].ViewerTurn.PlayerControlEnabled && !after.Meta.IsControlledByHuman))
                return (OrderOutcomeKind.Applied,$"Battle {cid} verified confirm_battle across turn transition.");
            return null;
        }

        if (cmd.ActionType=="instant_resolve_battle")
        {
            if (!ulong.TryParse(cmd.Parameters?.GetValueOrDefault("battleGuid"),out ulong iid))return null;
            var iold=TacticalRules.Find(before,iid);
            if (iold?.ViewerTurn==null || iold.ViewerTurn.EmpireIndex!=me || !TacticalGuard.Participant(iold,me) ||
                iold.BattleState!="Confirmation" || TacticalGuard.Confirmation(iold,me)!=false ||
                !ticket.Succeeded || IsTimeoutResult(ticket) || ticket.OrderType!="OrderBattleSetInstantResolve" ||
                (!string.IsNullOrEmpty(ticket.ActionId) && ticket.ActionId!=cmd.ActionId) ||
                ticket.OrderResponse!="Valid" ||
                ticket.PostOrderResponse!="Valid")
                return null;
            var irows=after.Military.ActiveBattles.Where(b=>b.BattleGuid==iid).Take(2).ToArray();
            if (irows.Length==0 && HasClosedBattleResult(before,after,iold,out string instantClosure))
                return (OrderOutcomeKind.Applied,$"Your instant resolution preference was accepted and battle {iid} closed. {instantClosure}");
            if (irows.Length==1 && SameBattleParticipantOrSortieReturn(before,after,iold,irows[0],me) &&
                TacticalGuard.Confirmation(irows[0],me)==true && irows[0].ViewerTurn.WantsInstantResolve==true)
                return (OrderOutcomeKind.Applied,$"Battle {iid} verified instant_resolve_battle across turn transition.");
            return null;
        }

        if (cmd.ActionType=="acknowledge_battle_result")
        {
            if (!ulong.TryParse(cmd.Parameters?.GetValueOrDefault("battleGuid"),out ulong aid))return null;
            var aold=TacticalRules.Find(before,aid);
            if (aold?.ViewerTurn==null || aold.ViewerTurn.EmpireIndex!=me || !TacticalGuard.Participant(aold,me) ||
                !MatchesBattleResultTicket(cmd,ticket,before) ||
                !BattlePhase.OutstandingResult(aold.BattleState,aold.ViewerTurn) ||
                before.Meta.BridgeVersion!=after.Meta.BridgeVersion)
                return null;
            var arows=after.Military.ActiveBattles.Where(b=>b.BattleGuid==aid).Take(2).ToArray();
            if (arows.Length==0)
                return (OrderOutcomeKind.Applied,$"Battle {aid} result acknowledged and no longer pending. [Stage=BattleResultAcknowledged; DistinctFrom=ack_battle_aftermath,TurnRelease] [Initiator=PlayerTool]");
            if (arows.Length==1 && SameBattleParticipant(aold,arows[0],me) &&
                arows[0].ViewerTurn.NativeResultPresentationActive!=true &&
                arows[0].BattleState is "Result" or "ResultAcknowledge" &&
                arows[0].ViewerTurn.HasAcknowledgedPhase==true && arows[0].ViewerTurn.CanAcknowledgeResultNow!=true)
                return (OrderOutcomeKind.Applied,$"Battle {aid} result acknowledged across turn transition. [Stage=BattleResultAcknowledged; DistinctFrom=ack_battle_aftermath,TurnRelease] [Initiator=PlayerTool]");
            return null;
        }

        if (cmd.ActionType is "battle_surrender" or "manage_siege")
        {
            if (!ulong.TryParse(cmd.Parameters?.GetValueOrDefault("battleGuid"),out ulong sid))return null;
            var sold=TacticalRules.Find(before,sid);
            if (sold?.ViewerTurn==null || sold.ViewerTurn.EmpireIndex!=me || !TacticalGuard.Participant(sold,me))
                return null;
            string sop=cmd.ActionType=="battle_surrender"
                ? "surrender"
                : (cmd.Parameters?.GetValueOrDefault("decision") ?? cmd.Parameters?.GetValueOrDefault("operation") ?? string.Empty);
            if (sop is "surrender" or "abandon")
            {
                var srows=after.Military.ActiveBattles.Where(b=>b.BattleGuid==sid).Take(2).ToArray();
                if (srows.Length!=0 || after.Military.ActiveSieges?.Any(s=>s==null || s.BattleGuid==sid)!=false)
                    return null;
                if (ClosedSiegeEvidence(me,cmd,sop,sold,ticket,before,after,allowNextTurnBoundary:true) is string siegeNote)
                    return (OrderOutcomeKind.Applied,siegeNote);
                string expectedOrder=sop=="abandon" ? "OrderBattleAbandonSiege" : "OrderBattleSurrender";
                var priorSieges=before.Military.ActiveSieges?.Where(s=>s!=null && s.BattleGuid==sid).Take(2).ToArray();
                if (sold.BattleState=="Siege" && ticket.Succeeded && !IsTimeoutResult(ticket) &&
                    ticket.OrderType==expectedOrder &&
                    (string.IsNullOrEmpty(ticket.ActionId) || ticket.ActionId==cmd.ActionId) &&
                    ticket.OrderResponse=="Valid" &&
                    ticket.PostOrderResponse=="Valid" &&
                    priorSieges is [var siege] && siege.SiegeGuid!=0 &&
                    BattleActionPolicy.ForActiveSiege(siege,sold,me).AllowedSiegeCommands.Contains(sop) &&
                    (sop=="abandon" ? siege.BesiegerEmpireIndex==me : siege.DefenderEmpireIndex==me) &&
                    HasClosedBattleResult(before,after,sold,out string siegeClosure,
                        requiredVictoryType:"Surrender",requiredGroupResult:"Defeat"))
                    return (OrderOutcomeKind.Applied,$"Siege {sid} {sop} confirmed across turn transition. {siegeClosure}");
                return null;
            }
            if (cmd.ActionType=="manage_siege" && sop=="assault")
            {
                var srows=after.Military.ActiveBattles.Where(b=>b.BattleGuid==sid).Take(2).ToArray();
                if (srows.Length!=0 || after.Military.ActiveSieges?.Any(s=>s==null || s.BattleGuid==sid)!=false)
                    return null;
                if (ClosedSiegeEvidence(me,cmd,sop,sold,ticket,before,after,allowNextTurnBoundary:true) is string assaultNote)
                    return (OrderOutcomeKind.Applied,assaultNote);
                return null;
            }
            if (cmd.ActionType=="manage_siege" && sop=="continue")
            {
                if (!MatchingAcknowledgement(cmd,ticket,"OrderBattleContinueSiege") || ticket.PostOrderResponseValue!=1 ||
                    cmd.Parameters?.Count!=2 || before.Meta.BridgeVersion!=after.Meta.BridgeVersion || !before.Meta.IsAlive)
                    return null;
                var priorSieges=before.Military.ActiveSieges?.Where(s=>s?.BattleGuid==sid).Take(2).ToArray();
                if (priorSieges is not [var priorSiege] || !TacticalGuard.CanSubmitContinuation(priorSiege,sold,me))
                    return null;
                var srows=after.Military.ActiveBattles.Where(b=>b.BattleGuid==sid).Take(2).ToArray();
                if (srows.Length==0 && after.Military.ActiveSieges?.Any(s=>s==null || s.BattleGuid==sid)==false &&
                    HasClosedBattleResult(before,after,sold,out string contClosure))
                    return (OrderOutcomeKind.Applied,$"Battle {sid} recorded your siege continuation and the siege closed. {contClosure}");
                var nextSieges=after.Military.ActiveSieges?.Where(s=>s?.BattleGuid==sid).Take(2).ToArray();
                if (srows.Length==1 && nextSieges is [var nextSiege] &&
                    priorSiege.SiegeGuid==nextSiege.SiegeGuid && !nextSiege.SiegeDataStale &&
                    priorSiege.ViewerRole==nextSiege.ViewerRole &&
                    priorSiege.BesiegerEmpireIndex==nextSiege.BesiegerEmpireIndex &&
                    priorSiege.DefenderEmpireIndex==nextSiege.DefenderEmpireIndex &&
                    (priorSiege.SettlementGuid==0 || nextSiege.SettlementGuid==0 || priorSiege.SettlementGuid==nextSiege.SettlementGuid) &&
                    (priorSiege.TileIndex<0 || nextSiege.TileIndex<0 || priorSiege.TileIndex==nextSiege.TileIndex) &&
                    SameBattleParticipant(sold,srows[0],me) && !srows[0].IsFinished &&
                    srows[0].BattleState is "Siege" or "SiegeContinued" &&
                    (srows[0].ViewerTurn.CurrentTurn>sold.ViewerTurn.CurrentTurn || srows[0].ViewerTurn.WantsToContinueSiege==true) &&
                    (me!=priorSiege.BesiegerEmpireIndex || nextSiege.WaitingForBesiegerFirstAction!=true))
                    return (OrderOutcomeKind.Applied,$"Battle {sid} recorded your own siege continuation across turn transition.");
                return null;
            }
            return null;
        }

        if (cmd.ActionType=="retreat_battle")
        {
            if (!ulong.TryParse(cmd.Parameters?.GetValueOrDefault("battleGuid"),out ulong rid))return null;
            var rold=TacticalRules.Find(before,rid);
            if (rold?.ViewerTurn==null || rold.ViewerTurn.EmpireIndex!=me || !TacticalGuard.Participant(rold,me))
                return null;
            var rrows=after.Military.ActiveBattles.Where(b=>b.BattleGuid==rid).Take(2).ToArray();
            if (rrows.Length==0)
            {
                var closed=OwnRetreatReceipt.ClosedAcrossTurnBoundary(cmd,ticket,before,after,rold);
                return closed==null ? null : (OrderOutcomeKind.Applied,
                    $"Your battle result confirms withdrawal from battle {closed.BattleGuid}. "+
                    $"Own group {closed.OwnGroupRole}. Native result {closed.GroupResult}, {closed.VictoryType}. "+
                    $"Reported rounds {closed.NumberOfRounds}.");
            }
            if (rrows.Length==1 && OwnRetreatReceipt.BoundForTurnBoundary(cmd,ticket,before,after,rold))
            {
                var rnext=rrows[0];
                if (IsSortieRoleSwapToSiege(before,after,rold,rnext,me))
                    return (OrderOutcomeKind.Applied,$"Your sortie withdrew back into siege {rid} across turn transition.");
                if (!rnext.IsFinished && SameBattleParticipant(rold,rnext,me) &&
                    rnext.ViewerTurn.OwnContenderVerified==true &&
                    rnext.ViewerTurn.CurrentTurn>=rold.ViewerTurn.CurrentTurn &&
                    OwnWithdrawalStarted(rold,rnext))
                    return (OrderOutcomeKind.Applied,$"Your side started withdrawing from battle {rid}. The final outcome and army destination are unverified.");
            }
            return null;
        }

        if (cmd.ActionType!="battle_tactical" ||
            cmd.Parameters?.GetValueOrDefault("operation") is not (TacticalRules.EndRound or TacticalRules.Attack or
                TacticalRules.MoveAttack or TacticalRules.Move or TacticalRules.Breach or TacticalRules.MoveBreach or
                TacticalRules.EndPlacement or TacticalRules.EndUnit) ||
            TacticalRules.Resolve(before,cmd.Parameters) is not { } q)return null;

        string op=cmd.Parameters["operation"];
        var old=TacticalRules.Find(before,q.BattleGuid);
        if (old?.ViewerTurn==null || old.ViewerTurn.EmpireIndex!=me || !TacticalGuard.Participant(old,me))return null;
        var rows=after.Military.ActiveBattles.Where(b=>b.BattleGuid==q.BattleGuid).Take(2).ToArray();
        if (rows.Length>1)return null;

        if (op is TacticalRules.Attack or TacticalRules.MoveAttack)
        {
            if (BattleDeathChecks.Confirmed(before,cmd,ticket,q,after.Meta.SandboxFrame))
                return (OrderOutcomeKind.Applied,$"Battle {q.BattleGuid} recorded the selected target's death during your {op} in round {q.Round}.");
            if (BattleImpactChecks.ConfirmedSelfKill(before,cmd,ticket,q,after.Meta.SandboxFrame))
            {
                if (rows.Length==0 && HasClosedBattleResult(before,after,old,out string selfKillClosure,eventFrame:ticket.ObservedTargetImpact?.ObservedAtFrame))
                    return (OrderOutcomeKind.Applied,$"Battle {q.BattleGuid} recorded your {op} in round {q.Round}; your attacking unit fell to retaliation and the battle closed. {selfKillClosure}");
                if (rows.Length==1 && IsSortieRoleSwapToSiege(before,after,old,rows[0],me))
                    return (OrderOutcomeKind.Applied,$"Battle {q.BattleGuid} recorded your {op} in round {q.Round}; your sortie returned to siege.");
            }
            return null;
        }
        if (op==TacticalRules.Move)
        {
            if (!BattleMoveChecks.Confirmed(before,cmd,ticket,q,after.Meta.SandboxFrame))return null;
            if (rows.Length==0 && HasClosedBattleResult(before,after,old,out string moveClosure,eventFrame:ticket.ObservedBattleMove?.ObservedAtFrame))
                return (OrderOutcomeKind.Applied,$"Battle {q.BattleGuid} recorded your move_unit to tile {q.To} in round {q.Round} and the battle closed. {moveClosure}");
            if (rows.Length==1 && IsSortieRoleSwapToSiege(before,after,old,rows[0],me))
                return (OrderOutcomeKind.Applied,$"Battle {q.BattleGuid} recorded your move_unit to tile {q.To} in round {q.Round}; sortie returned to siege.");
            return null;
        }
        if (op is TacticalRules.Breach or TacticalRules.MoveBreach)
        {
            if (!WallBreachChecks.Confirmed(before,cmd,ticket,q,after.Meta.SandboxFrame))return null;
            if (rows.Length==0 && HasClosedBattleResult(before,after,old,out string breachClosure,eventFrame:ticket.ObservedWallBreach?.ObservedAtFrame))
                return (OrderOutcomeKind.Applied,$"Battle {q.BattleGuid} recorded your {op} on tile {q.To} in round {q.Round} and the battle closed. {breachClosure}");
            if (rows.Length==1 && SameBattleParticipantOrSortieReturn(before,after,old,rows[0],me))
                return (OrderOutcomeKind.Applied,$"Battle {q.BattleGuid} recorded your {op} on tile {q.To} in round {q.Round}.");
            return null;
        }
        if (op==TacticalRules.EndPlacement)
        {
            if (!DeploymentEndChecks.Recorded(before,cmd,ticket,after.Meta.SandboxFrame))return null;
            if (rows.Length==0 && HasClosedBattleResult(before,after,old,out string deployClosure,eventFrame:ticket.ObservedEndDeployment?.ObservedAtFrame))
                return (OrderOutcomeKind.Applied,$"Battle {q.BattleGuid} recorded your end_deployment and the battle closed. {deployClosure}");
            if (rows.Length==1 && SameBattleParticipantOrSortieReturn(before,after,old,rows[0],me) &&
                rows[0].BattleState is "DeploymentAcknowledge" or "ContenderRound" or "ContenderRoundAcknowledge"
                    or "WaitingSandboxTurnBegin" or "Result" or "ResultAcknowledge" or "DefenderRetreat"
                    or "AttackerRetreat" or "SiegeContinued" or "Siege" &&
                (IsSortieRoleSwapToSiege(before,after,old,rows[0],me) || rows[0].ViewerTurn.DeploymentReady==true))
                return (OrderOutcomeKind.Applied,$"Battle {q.BattleGuid} recorded your end_deployment across turn transition.");
            return null;
        }
        if (op==TacticalRules.EndUnit)
        {
            if (!TacticalTicket(cmd,ticket,op) || ticket.PostOrderResponse!="Valid" ||
                old.Report?.Units==null)return null;
            var priorUnits=old.Report.Units.Where(u=>u!=null && u.EmpireIndex==me && u.BattleUnitGuid==q.Unit).Take(2).ToArray();
            if (priorUnits is not [var prior] || prior.ViewerTurn?.IsTurnFinished!=false)return null;
            if (rows.Length==0)
            {
                if (HasClosedBattleResult(before,after,old,out string endUnitClosure))
                    return (OrderOutcomeKind.Applied,$"Battle {q.BattleGuid} recorded your end_unit in round {q.Round} and the battle closed. {endUnitClosure}");
                return null;
            }
            var next=rows[0];
            if (IsSortieRoleSwapToSiege(before,after,old,next,me) &&
                next.ViewerTurn.ForceAIControl!=true && next.ViewerTurn.PlayerControlEnabled)
                return (OrderOutcomeKind.Applied,$"Battle {q.BattleGuid} recorded your end_unit in round {q.Round}; sortie returned to siege.");
            if (!SameBattleParticipant(old,next,me) || next.ViewerTurn.ForceAIControl!=false ||
                !next.ViewerTurn.PlayerControlEnabled || next.Report?.Units==null)return null;
            var afterUnits=next.Report.Units.Where(u=>u!=null && u.EmpireIndex==me && u.BattleUnitGuid==q.Unit).Take(2).ToArray();
            if (afterUnits is not [var actor] || actor.UnitGuid!=prior.UnitGuid ||
                actor.ArmyGuid!=prior.ArmyGuid || actor.DefinitionName!=prior.DefinitionName)return null;
            if (SingleNewEvent(prior.ViewerTurn.EndUnitOrderCount,actor.ViewerTurn?.EndUnitOrderCount))
                return (OrderOutcomeKind.Applied,$"Battle {q.BattleGuid} recorded your end_unit in round {q.Round} across turn transition.");
            return null;
        }
        if (!NativeEndRound(cmd,ticket,q))return null;
        if (rows.Length==1 && !ObservedPhaseExit(before,after,old,rows[0],me))return null;
        return (OrderOutcomeKind.Applied,$"Battle {q.BattleGuid} recorded your end_round for round {q.Round}.");
    }

    private static bool OwnAttackEvent(BattleReportUnitDto prior,BattleReportUnitDto actor,bool moving)
    {
        var a=prior.ViewerTurn;
        var z=actor.ViewerTurn;
        if (a==null || z==null || prior.UnitGuid==0 || prior.BattleUnitGuid==0 ||
            !actor.IsVisibleToViewer || actor.IsUndeployed || actor.TileIndex<0)return false;
        return moving
            ? actor.TileIndex!=prior.TileIndex && SingleNewEvent(a.MoveAttackCount,z.MoveAttackCount) &&
                a.AttackCount>=0 && a.AttackCount==z.AttackCount
            : actor.TileIndex==prior.TileIndex && SingleNewEvent(a.AttackCount,z.AttackCount) &&
                a.MoveAttackCount>=0 && a.MoveAttackCount==z.MoveAttackCount;
    }

    private static bool MatchesObservedMove(
        GameActionCommandDto cmd, GameActionResultDto ticket, BattleCellRequest q,
        BattleReportUnitDto prior, BattleReportUnitDto actor,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after)
    {
        var m = ticket.ObservedBattleMove;
        if (m == null) return true;
        if (q.Phase==BattlePhase.StateDeployment || m.Deployment!=null)
            return DeploymentMoveChecks.Confirmed(before,after,cmd,ticket,q);
        return m.OwnUnitGuid == actor.UnitGuid &&
            m.DestinationTile == actor.TileIndex &&
            m.OrderType == "OrderBattleMove" &&
            (string.IsNullOrEmpty(cmd.ActionId)
                ? string.IsNullOrEmpty(m.ActionId)
                : m.ActionId == cmd.ActionId) &&
            m.Selection != null && m.Selection.From == prior.TileIndex &&
            TacticalGuard.Same(q, m.Selection) &&
            m.SelectionFrame is int sf && sf >= before.Meta.SandboxFrame &&
            m.ObservedAtFrame is int obsFrame && obsFrame >= sf && obsFrame <= after.Meta.SandboxFrame;
    }

    private static bool IsValidPartialMoveProgress(BattleReportUnitDto prior, BattleReportUnitDto actor,
        BattleCompleteState next, GameActionResultDto ticket)
    {
        if (prior.ViewerTurn?.MovementRatio is float pm && float.IsFinite(pm) && pm > 0f)
        {
            bool spent = actor.ViewerTurn?.MovementRatio is float am && float.IsFinite(am)
                ? am < pm
                : prior.CanMove == true && actor.CanMove == false;
            if (!spent) return false;
        }
        // Geometry cannot attribute a displacement to this order. MatchesObservedMove has
        // already bound the selection, actor, frames, order type and destination.
        return ticket.ObservedBattleMove is { ActionId.Length: >0 } &&
            next.ViewerTurn?.VisibleArenaTiles?.Contains(actor.TileIndex)==true;
    }
}
