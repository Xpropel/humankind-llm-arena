using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The game can also set the attacking leader's flag when processing
    // readiness. Only a matched receipt plus this seat's own transition is
    // evidence of the submitted preference. It says nothing about the foe.
    private static bool RecordedSiegeChoice(int me,GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,BattleCompleteState old,BattleCompleteState? next)
    {
        if (!MatchingAcknowledgement(cmd,ticket,"OrderBattleContinueSiege") || ticket.PostOrderResponseValue!=1 ||
            cmd.Parameters.Count!=2 || cmd.Parameters.GetValueOrDefault("decision")!="continue" ||
            !PlayerViewBoundary.SameFrameScope(before,after) || before.Meta.EmpireIndex!=me ||
            string.IsNullOrWhiteSpace(before.Meta.GameId) || string.IsNullOrWhiteSpace(before.Meta.LoadId) ||
            before.Meta.BridgeVersion!=after.Meta.BridgeVersion || before.UnavailableSections?.Count!=0 ||
            !before.Meta.IsAlive || !after.Meta.IsAlive || (before.Meta.IsReady!=true && after.Meta.IsReady==true) ||
            next?.ViewerTurn is not {OwnContenderVerified:true,WantsToContinueSiege:true} t ||
            t.CanContinueSiegeNow==true || t.EmpireIndex!=me || next.IsFinished ||
            next.BattleState is not ("Siege" or "SiegeContinued") || next.BattleState!=t.BattleState ||
            t.CurrentTurn!=old.ViewerTurn.CurrentTurn || t.OwnGroupRole!=old.ViewerTurn.OwnGroupRole ||
            t.ViewerRole!=old.ViewerTurn.ViewerRole || next.AttackerEmpireIndex!=old.AttackerEmpireIndex ||
            next.DefenderEmpireIndex!=old.DefenderEmpireIndex)return false;
        var from=before.Military.ActiveSieges?.Where(s=>s?.BattleGuid==old.BattleGuid).Take(2).ToArray();
        var to=after.Military.ActiveSieges?.Where(s=>s?.BattleGuid==old.BattleGuid).Take(2).ToArray();
        return from is [var a] && to is [var z] && TacticalGuard.CanSubmitContinuation(a,old,me) &&
            a.SiegeGuid==z.SiegeGuid && !z.SiegeDataStale && a.ViewerRole==z.ViewerRole &&
            a.BesiegerEmpireIndex==z.BesiegerEmpireIndex && a.DefenderEmpireIndex==z.DefenderEmpireIndex &&
            (a.SettlementGuid==0 || z.SettlementGuid==0 || a.SettlementGuid==z.SettlementGuid) &&
            (a.TileIndex<0 || z.TileIndex<0 || a.TileIndex==z.TileIndex) &&
            (me!=a.BesiegerEmpireIndex || z.WaitingForBesiegerFirstAction!=true);
    }

    // The final acknowledgement can release the turn. Both paths require the same ticket evidence.
    private static bool MatchesBattleResultTicket(GameActionCommandDto cmd, GameActionResultDto ticket,
        EmpireCompleteHumanView before) =>
        MatchingAcknowledgement(cmd,ticket,"OrderBattleResultAcknowledge") &&
        (ticket.PostOrderResponseValue == 1 ||
         ticket.PostOrderResponseValue == null && !ActionAvailabilityEvaluator.SupportsBridgeVersion(before, 0, 6, 20));

    private static (OrderOutcomeKind Outcome, string Feedback)? BattleOrderEvidence(int me,
        GameActionCommandDto cmd, GameActionResultDto ticket, EmpireCompleteHumanView before, EmpireCompleteHumanView after)
    {
        string action = cmd.ActionType;
        if (action is not ("battle_tactical" or "set_battle_ai_control" or "set_battle_auto_deploy" or "battle_surrender" or "confirm_battle" or "instant_resolve_battle"
            or "retreat_battle" or "acknowledge_battle_result" or "manage_siege")) return null;
        if (action != "battle_tactical" && (!Version.TryParse(before.Meta.BridgeVersion, out var v) || v < new Version(0,6,16)))
            return null;
        var args = cmd.Parameters;
        if (!ticket.Succeeded && !IsTimeoutResult(ticket))
            return (OrderOutcomeKind.Failed, "The game rejected this battle order.");
        if (!ulong.TryParse(args.GetValueOrDefault("battleGuid"), out var id))
            return (OrderOutcomeKind.Failed, "Missing battle selection.");
        var old = TacticalRules.Find(before,id);
        var next = TacticalRules.Find(after,id);
        var pending = (OrderOutcomeKind.PendingOrUnverified,
            $"Battle {id} changed or has no confirmed result for {action}. Refresh your military panel before issuing another command.");
        if (old?.ViewerTurn == null || old.ViewerTurn.EmpireIndex != me || !TacticalGuard.Participant(old,me) ||
            after.Meta.SandboxFrame <= before.Meta.SandboxFrame || after.UnavailableSections.Count != 0) return pending;
        if (ticket.ObservedEndDeployment!=null &&
            !DeploymentEndChecks.Bound(me,before.Meta.Turn,cmd,ticket))return pending;
        if (action=="manage_siege" && (args.GetValueOrDefault("decision")=="continue" ||
            args.GetValueOrDefault("operation")=="continue" || ticket.OrderType=="OrderBattleContinueSiege") &&
            ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20))
            return RecordedSiegeChoice(me,cmd,ticket,before,after,old,next)
                ? (OrderOutcomeKind.Applied,$"Battle {id} recorded your own siege choice. No further order is needed to wait.")
                : pending;
        if (action=="retreat_battle" && ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,19))
            return VerifyRetreat(cmd,ticket,before,after,old,next);
        if (action=="retreat_battle" && !BattleViewerProjection.RetreatVisible(old,me))return pending;
        var q = action == "battle_tactical" ? TacticalRules.Resolve(before,args) : null;
        var progress = old.ViewerTurn;
        string op = action=="battle_surrender"?"surrender":args.GetValueOrDefault("operation") ?? args.GetValueOrDefault("decision") ?? action;
        if (action=="battle_tactical")
        {
            if (q==null || before.Meta.BridgeVersion!=after.Meta.BridgeVersion || before.UnavailableSections?.Count!=0)
                return pending;
            if (ticket.ObservedTargetDeath!=null)
            {
                if (!BattleDeathChecks.Confirmed(before,cmd,ticket,q,after.Meta.SandboxFrame))return pending;
                return (OrderOutcomeKind.Applied,$"Battle {id} recorded the selected target's death during your {op} in round {q.Round}." +
                    OwnDeathAtAcknowledgement(before,after,old,next,q,ticket));
            }
            if (ticket.ObservedWallBreach!=null)
            {
                if (!WallBreachChecks.Confirmed(before,cmd,ticket,q,after.Meta.SandboxFrame))return pending;
                if (next==null)
                {
                    if (after.Military?.ActiveBattles?.All(b=>b!=null && b.BattleGuid!=id)==true &&
                        HasClosedBattleResult(before,after,old,out string breachClosure))
                        return (OrderOutcomeKind.Applied,$"Battle {id} recorded your {op} on tile {q.To} in round {q.Round} and the battle closed. {breachClosure}");
                    return pending;
                }
                if (SameBattleParticipantOrSortieReturn(before,after,old,next,me))
                {
                    string dmg=ticket.ObservedWallBreach.FortificationDamage!.Value.ToString("G29",System.Globalization.CultureInfo.InvariantCulture);
                    return (OrderOutcomeKind.Applied,$"Battle {id} recorded your {op} on tile {q.To} in round {q.Round}. Native fortification damage={dmg}. Phase={next.BattleState}.");
                }
                return pending;
            }
            if (ticket.Succeeded && !IsTimeoutResult(ticket))
                pending=(OrderOutcomeKind.PendingOrUnverified,
                    $"Battle {id} accepted {op}. Your current observations do not verify its effect. " +
                    $"Check battle:{id} before another action. Do not resubmit automatically.");
        }
        if (action=="acknowledge_battle_result" && (!MatchesBattleResultTicket(cmd,ticket,before) ||
            !BattlePhase.OutstandingResult(old.BattleState,progress) ||
            next?.ViewerTurn?.NativeResultPresentationActive==true ||
            before.Meta.BridgeVersion!=after.Meta.BridgeVersion || before.UnavailableSections?.Count!=0))return pending;
        if (next == null)
        {
            if (op==TacticalRules.EndRound && q!=null && NativeEndRound(cmd,ticket,q) &&
                after.Military?.ActiveBattles?.All(b=>b!=null && b.BattleGuid!=id)==true)
                return (OrderOutcomeKind.Applied,$"Battle {id} recorded your end_round for round {q.Round}."+
                    EndRoundAftermath(before,after,old));
            if (op==TacticalRules.Move && q!=null &&
                BattleMoveChecks.Confirmed(before,cmd,ticket,q,after.Meta.SandboxFrame) &&
                after.Military?.ActiveBattles?.All(b=>b!=null && b.BattleGuid!=id)==true &&
                HasClosedBattleResult(before,after,old,out string moveClosure))
                return (OrderOutcomeKind.Applied,$"Battle {id} recorded your move_unit to tile {q.To} in round {q.Round} and the battle closed. {moveClosure}");
            if (op is TacticalRules.Attack or TacticalRules.MoveAttack && q!=null &&
                BattleImpactChecks.ConfirmedSelfKill(before,cmd,ticket,q,after.Meta.SandboxFrame) &&
                after.Military?.ActiveBattles?.All(b=>b!=null && b.BattleGuid!=id)==true &&
                HasClosedBattleResult(before,after,old,out string selfKillClosure))
                return (OrderOutcomeKind.Applied,$"Battle {id} recorded your {op} in round {q.Round}; your attacking unit fell to retaliation and the battle closed. {selfKillClosure}");
            if (op==TacticalRules.EndPlacement && q!=null &&
                DeploymentEndChecks.Recorded(before,cmd,ticket,after.Meta.SandboxFrame) &&
                after.Military?.ActiveBattles?.All(b=>b!=null && b.BattleGuid!=id)==true &&
                HasClosedBattleResult(before,after,old,out string deployClosure))
                return (OrderOutcomeKind.Applied,$"Battle {id} recorded your end_deployment and the battle closed. {deployClosure}");
            if (op==TacticalRules.EndUnit && q!=null &&
                TacticalTicket(cmd,ticket,op) && !HasEngineFailureFlags(ticket) && ticket.PostOrderResponse=="Valid" &&
                !(ticket.PostOrderResponseValue.HasValue && ticket.PostOrderResponseValue.Value!=1) &&
                old.Report?.Units?.Where(u=>u!=null && u.EmpireIndex==me && u.BattleUnitGuid==q.Unit).Take(2).ToArray() is [var priorEndUnit] &&
                priorEndUnit.ViewerTurn?.IsTurnFinished==false &&
                after.Military?.ActiveBattles?.All(b=>b!=null && b.BattleGuid!=id)==true &&
                HasClosedBattleResult(before,after,old,out string endUnitClosure))
                return (OrderOutcomeKind.Applied,$"Battle {id} accepted your end_unit in round {q.Round} and the battle subsequently closed. {endUnitClosure}");
            if (action=="confirm_battle" &&
                MatchingAcknowledgement(cmd,ticket,"OrderBattleConfirmation") &&
                ticket.PostOrderResponseValue==1 &&
                old.BattleState=="Confirmation" &&
                TacticalGuard.Confirmation(old,me)==false &&
                after.Military?.ActiveBattles?.All(b=>b!=null && b.BattleGuid!=id)==true &&
                HasClosedBattleResult(before,after,old,out string confirmClosure))
                return (OrderOutcomeKind.Applied,$"Battle {id} confirmation accepted and the battle closed. {confirmClosure}");
            // Closing a battle can have an independent cause. A disappearing row never proves a
            // particular strike, casualty, retreat or automatic resolution.
            if (action=="retreat_battle" && ticket.OrderType=="OrderBattleRetreat" && ticket.Succeeded &&
                !IsTimeoutResult(ticket) && old.ViewerTurn.CanRetreatNow==true &&
                ParticipantAftermath.NewlyClosed(before,after,old) is {Resolution:"Retreat",Result:"Defeat"} retreat)
                return (OrderOutcomeKind.Applied,"Your retreat is confirmed. "+retreat.Summary);
            if (action is "manage_siege" or "battle_surrender" && ClosedSiegeEvidence(me,cmd,op,old,ticket,before,after) is string siegeNote)
                return (OrderOutcomeKind.Applied,siegeNote);
            if (action == "instant_resolve_battle" && ticket.Succeeded && !IsTimeoutResult(ticket) &&
                ticket.OrderType=="OrderBattleSetInstantResolve" && old.BattleState=="Confirmation" &&
                TacticalGuard.Confirmation(old,me)==false &&
                ParticipantAftermath.NewlyClosed(before,after,old) is { } result)
                return (OrderOutcomeKind.Applied,"Your instant resolution preference was accepted. "+result.Summary+
                    " The outcome comes from your battle result notification.");
            if (action == "acknowledge_battle_result" &&
                after.Military?.ActiveBattles?.All(b=>b!=null && b.BattleGuid!=id)==true)
                return (OrderOutcomeKind.Applied, $"Battle {id} result acknowledged and no longer pending. [Stage=BattleResultAcknowledged; DistinctFrom=ack_battle_aftermath,TurnRelease] [Initiator=PlayerTool]");
            return pending;
        }
        // On a sortie the defenders initiate the battle. Tactical roles switch while the
        // besieging empire, settlement and siege retain their original identities.
        if (action=="manage_siege" && op is "assault" or "sortie" && old.BattleState=="Siege")
        {
            var prior=before.Military?.ActiveSieges?.Where(s=>s!=null && s.BattleGuid==id).Take(2).ToArray();
            var now=after.Military?.ActiveSieges?.Where(s=>s!=null && s.BattleGuid==id).Take(2).ToArray();
            if (!ticket.Succeeded || IsTimeoutResult(ticket) || ticket.OrderType!="OrderBattleLaunchCityAssault" ||
                ticket.PostOrderResponse is not (null or "" or "Valid") ||
                prior==null || now==null || prior.Length!=1 || now.Length!=1 || next.ViewerTurn?.EmpireIndex!=me ||
                next.ViewerTurn.BattleState!=next.BattleState || next.BattleState is "Siege" or "SiegeContinued")
                return pending;
            var from=prior[0];var to=now[0];
            if (from==null || to==null) return pending;
            // A besieger can see the engagement without seeing the city center.
            // Its private location must never be fetched just to verify a phase change.
            if (from.SiegeGuid==0 || from.SiegeGuid!=to.SiegeGuid || from.SiegeDataStale || to.SiegeDataStale ||
                from.TileIndex>=0 && to.TileIndex>=0 && to.TileIndex!=from.TileIndex ||
                from.BesiegerEmpireIndex!=to.BesiegerEmpireIndex || from.DefenderEmpireIndex!=to.DefenderEmpireIndex ||
                from.SettlementGuid!=0 && to.SettlementGuid!=0 && from.SettlementGuid!=to.SettlementGuid ||
                !string.Equals(to.SiegeState,op,StringComparison.OrdinalIgnoreCase) ||
                !BattleActionPolicy.ForActiveSiege(from,old,me).AllowedSiegeCommands.Contains(op) ||
                next.AttackerEmpireIndex!=me || next.DefenderEmpireIndex!=(op=="sortie"?from.BesiegerEmpireIndex:from.DefenderEmpireIndex))
                return pending;
            return (OrderOutcomeKind.Applied,$"Battle {id} verified {op}. Phase={next.BattleState}. "+
                (op=="sortie"?"You still defend the city and now act as the tactical attacker.":"You are the tactical attacker."));
        }
        bool sortieReturn=IsSortieRoleSwapToSiege(before,after,old,next,me);
        if (!sortieReturn && (next.ViewerTurn?.EmpireIndex != me || next.ViewerTurn.BattleState != next.BattleState ||
            !TacticalGuard.Participant(next,me) ||
            TacticalGuard.VerifiedReinforcement(old,me) && old.ViewerTurn.OwnGroupRole!=next.ViewerTurn.OwnGroupRole ||
            next.AttackerEmpireIndex != old.AttackerEmpireIndex || next.DefenderEmpireIndex != old.DefenderEmpireIndex))
            return pending;
        var current = next.ViewerTurn;
        bool sameRound = next.CurrentRound == old.CurrentRound && current.CurrentTurn == progress.CurrentTurn;
        bool advanced = current.CurrentTurn > progress.CurrentTurn ||
            current.CurrentTurn == progress.CurrentTurn && next.CurrentRound > old.CurrentRound;
        bool? Confirmed(BattleCompleteState state) => TacticalGuard.Confirmation(state,me);
        BattleReportUnitDto? Own(BattleCompleteState state, ulong guid)
        {
            if (state.Report?.Units == null || guid == 0) return null;
            var found = state.Report.Units.Where(u => u.EmpireIndex == me && u.BattleUnitGuid == guid).Take(2).ToArray();
            return found.Length == 1 ? found[0] : null;
        }
        bool confirmed = false;
        if (q != null)
        {
            bool currentEvidence=ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20);
            if (sortieReturn)
            {
                if (op==TacticalRules.EndRound && NativeEndRound(cmd,ticket,q) && ObservedPhaseExit(before,after,old,next,me))
                    return (OrderOutcomeKind.Applied,$"Battle {id} recorded your end_round for round {q.Round}; sortie returned to siege ({next.BattleState}).");
                if (op==TacticalRules.EndPlacement && DeploymentEndChecks.Recorded(before,cmd,ticket,after.Meta.SandboxFrame))
                    return (OrderOutcomeKind.Applied,$"Battle {id} recorded your end_deployment; sortie returned to siege ({next.BattleState}).");
                if (op==TacticalRules.Move && BattleMoveChecks.Confirmed(before,cmd,ticket,q,after.Meta.SandboxFrame))
                    return (OrderOutcomeKind.Applied,$"Battle {id} recorded your move_unit to tile {q.To}; sortie returned to siege ({next.BattleState}).");
                if (op is TacticalRules.Attack or TacticalRules.MoveAttack &&
                    BattleImpactChecks.ConfirmedSelfKill(before,cmd,ticket,q,after.Meta.SandboxFrame))
                    return (OrderOutcomeKind.Applied,$"Battle {id} recorded your {op} in round {q.Round}; your attacking unit fell to retaliation and sortie returned to siege ({next.BattleState}).");
                return pending;
            }
            if (op == TacticalRules.Move && next.BattleState != old.BattleState &&
                BattleMoveChecks.Confirmed(before, cmd, ticket, q, after.Meta.SandboxFrame) &&
                SameBattleParticipant(old, next, me))
            {
                confirmed = true;
            }
            else
            {
            if (currentEvidence && op is TacticalRules.Move or TacticalRules.Swap or TacticalRules.Deploy or TacticalRules.Reorder &&
                !ManeuverReceipt(cmd,ticket,op,old,next,me))return pending;
            var prior = Own(old,q.Unit);
            var actor = Own(next,q.Unit);
            bool sameUnit = actor != null && prior != null && actor.UnitGuid == prior.UnitGuid &&
                actor.ArmyGuid == prior.ArmyGuid && actor.DefinitionName == prior.DefinitionName;
            bool At(BattleReportUnitDto u,int tile)=>u.IsVisibleToViewer && !u.IsDead && !u.IsUndeployed &&
                u.BattleUnitGuid!=0 && u.TileIndex==tile && tile>=0 && after.Meta.WorldWidth>0 &&
                tile<(long)after.Meta.WorldHeight*after.Meta.WorldWidth && u.Column==tile%after.Meta.WorldWidth &&
                u.Row==tile/after.Meta.WorldWidth && TacticalGuard.UnitAt(next,tile)==u;
            bool RegisteredAttack()
            {
                if (!sameUnit || !sameRound)return false;
                var a=prior!.ViewerTurn?.OwnRoundActions;
                var z=actor!.ViewerTurn?.OwnRoundActions;
                if (a==null && z==null)return ticket.PostOrderResponse==null &&
                    prior.CanAttack==true && actor.CanAttack==false;
                if (a?.EnumType!="BattleUnitAction" || z?.EnumType!="BattleUnitAction" ||
                    a.Names==null || z.Names==null)return false;
                // BattleUnit.RegisterAttack records the first and second attack
                // independently. The ability to attack a unit may already be false
                // when a breach-only actor damages the fortification.
                return !a.Names.Contains("HasAttackedTwice") && z.Names.Contains("HasAttacked") &&
                    a.Names.Contains("HasAttacked")==z.Names.Contains("HasAttackedTwice");
            }
            bool SelectedAttackOrigin()
            {
                if ((!string.IsNullOrEmpty(ticket.ActionId) && ticket.ActionId!=cmd.ActionId) ||
                    !TacticalRules.VisibleAttackTarget(before,q))return false;
                if (q.PenultimateTileIndex is not int via) return true;
                bool deadWithImpact = actor != null && actor.IsDead &&
                    op is TacticalRules.Attack or TacticalRules.MoveAttack &&
                    ticket.ObservedTargetImpact != null;
                return sameUnit && (sameRound || advanced) && after.Meta.WorldWidth > 0 && actor!.IsVisibleToViewer &&
                    (!actor.IsDead || deadWithImpact) && !actor.IsUndeployed &&
                    actor.TileIndex == via && actor.Column == via % after.Meta.WorldWidth &&
                    actor.Row == via / after.Meta.WorldWidth &&
                    (deadWithImpact ? TacticalRules.LiveCell(before, old, via) : TacticalRules.LiveCell(after, next, via) ||
                        sameRound && op==TacticalRules.MoveAttack &&
                        AcknowledgedTacticalOrigin(cmd,ticket,before,after,old,next,q,prior!,actor));
            }
            switch (op)
            {
                case TacticalRules.EndPlacement:
                    confirmed = progress.DeploymentReady==false && current.DeploymentReady==true &&
                        (!currentEvidence || DeploymentEndChecks.Recorded(before,cmd,ticket,after.Meta.SandboxFrame) &&
                            DeploymentEndChecks.OwnParticipant(next,me) && SameBattleParticipant(old,next,me) &&
                            next.ViewerTurn.CurrentTurn==q.BattleTurn && !next.IsFinished &&
                            next.BattleState is "Deployment" or "DeploymentAcknowledge" or "ContenderRound"
                                or "ContenderRoundAcknowledge" or "WaitingSandboxTurnBegin" or "Result"
                                or "ResultAcknowledge" or "DefenderRetreat" or "AttackerRetreat");
                    break;
                case TacticalRules.EndRound:
                    confirmed = NativeEndRound(cmd,ticket,q) && ObservedPhaseExit(before,after,old,next,me);
                    break;
                case TacticalRules.Move:
                    bool moveBase = sameUnit && sameRound && !HasEngineFailureFlags(ticket) &&
                        MatchingAcknowledgement(cmd, ticket, "OrderBattleMove") &&
                        (!currentEvidence || ticket.PostOrderResponseValue == 1) &&
                        MatchesObservedMove(cmd, ticket, q, prior!, actor!, before, after);
                    confirmed = moveBase && actor!.TileIndex == q.To && prior!.TileIndex != q.To &&
                        (!currentEvidence || At(actor, q.To));
                    if (!confirmed && moveBase && actor!.TileIndex != prior!.TileIndex && actor.TileIndex != q.To &&
                        actor.TileIndex >= 0 && (!currentEvidence || At(actor, actor.TileIndex)) &&
                        (ticket.ObservedBattleMove == null || IsValidPartialMoveProgress(prior!, actor!, next, ticket)))
                    {
                        string reqCell = after.Meta.WorldWidth > 0
                            ? $"({q.To % after.Meta.WorldWidth},{q.To / after.Meta.WorldWidth})"
                            : $"tile={q.To}";
                        if (ticket.ObservedBattleMove == null)
                        {
                            string roundStatus=PendingRoundNotice(me,before,after,id,q.Unit,q.To);
                            if(roundStatus.Length==0)roundStatus=" Check the unit before another order.";
                            return (OrderOutcomeKind.PendingOrUnverified,
                                $"Battle {id}. Observed displacement from ({prior.Column},{prior.Row}) to ({actor.Column},{actor.Row}), requested {reqCell}. No matching move event."+roundStatus);
                        }
                        string roundTag = next.CurrentRound is >= 0 ? $", round={next.CurrentRound}" : "";
                        string rosterNote = TacticalRules.IsOurPhase(next, me)
                            ? $" Check battle:{id}:roster before another unit order."
                            : string.Empty;
                        return (OrderOutcomeKind.Applied,
                            $"Battle {id} verified {op}. [PartialMove: moved from ({prior.Column},{prior.Row}) to ({actor.Column},{actor.Row}), stopped short of requested {reqCell}]. Phase={next.BattleState}{roundTag}." + rosterNote);
                    }
                    break;
                case TacticalRules.Swap:
                    var partner = TacticalRules.UnitAt(old,q.To);
                    var moved=partner==null?null:Own(next,partner.BattleUnitGuid);
                    confirmed = sameUnit && sameRound && actor!.TileIndex == q.To && partner?.EmpireIndex == me &&
                        moved?.TileIndex == q.From && (!currentEvidence ||
                        At(actor,q.To) && At(moved,q.From) && partner.UnitGuid==moved.UnitGuid &&
                        partner.ArmyGuid==moved.ArmyGuid && partner.DefinitionName==moved.DefinitionName);
                    break;
                case TacticalRules.Reorder:
                    var queue=ReserveQueueChecks.Find(old,me,q.Unit);
                    var nowQueue=ReserveQueueChecks.Find(next,me,q.Unit);
                    confirmed=sameUnit && sameRound && next.BattleState==old.BattleState &&
                        ticket.Succeeded && !IsTimeoutResult(ticket) && ticket.OrderType=="OrderBattleChangeReserveUnitOrder" &&
                        queue?.MovedTo(nowQueue,q.Unit,q.ReservePosition)==true;
                    break;
                case TacticalRules.Deploy:
                    confirmed = sameUnit && actor!.BattleUnitState == "Deployed" && !actor.IsUndeployed &&
                        prior!.BattleUnitState != "Deployed" && (!currentEvidence || At(actor,actor.TileIndex));
                    break;
                case TacticalRules.EndUnit:
                    if (!TacticalTicket(cmd,ticket,op) || !sameUnit || prior!.ViewerTurn?.IsTurnFinished!=false ||
                        !SameBattleParticipant(old,next,me) || current.ForceAIControl!=false || !current.PlayerControlEnabled)break;
                    var fromCount=prior.ViewerTurn.EndUnitOrderCount;
                    var toCount=actor!.ViewerTurn?.EndUnitOrderCount;
                    confirmed=fromCount==null && toCount==null
                        ? sameRound && actor.ViewerTurn?.IsTurnFinished==true
                        : (sameRound || advanced) && SingleNewEvent(fromCount,toCount);
                    break;
                case TacticalRules.Breach:
                case TacticalRules.MoveBreach:
                    var priorWall=progress.VisibleFortifications.SingleOrDefault(x=>x.TileIndex==q.To);
                    var wall=current.VisibleFortifications.SingleOrDefault(x=>x.TileIndex==q.To);
                    confirmed=priorWall!=null && wall!=null && wall.EmpireIndex==priorWall.EmpireIndex &&
                        wall.EmpireIndex!=me && wall.HealthRatio<priorWall.HealthRatio && sameUnit && sameRound &&
                        wall.Visible(after,next) && SelectedAttackOrigin() &&
                        TacticalTicket(cmd,ticket,op,allowLegacyNullPost:!ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,19)) && RegisteredAttack() &&
                        (op==TacticalRules.Breach || actor!.TileIndex!=prior!.TileIndex);
                    break;
                case TacticalRules.Attack:
                case TacticalRules.MoveAttack:
                    if (!sameUnit || !TacticalTicket(cmd,ticket,op,allowLegacyNullPost:!ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,19)) || !SelectedAttackOrigin() ||
                        !SameBattleParticipant(old,next,me) || current.ForceAIControl!=false ||
                        !current.PlayerControlEnabled || actor!.ViewerTurn==null || prior!.ViewerTurn==null)break;
                    bool moving=op==TacticalRules.MoveAttack;
                    bool counted=prior.ViewerTurn.AttackCount.HasValue || actor.ViewerTurn.AttackCount.HasValue ||
                        prior.ViewerTurn.MoveAttackCount.HasValue || actor.ViewerTurn.MoveAttackCount.HasValue;
                    // Own registration survives a round reset, but alone proves no damage or kill.
                    bool registered=counted
                        ? !string.IsNullOrWhiteSpace(cmd.ActionId) && ticket.ActionType==cmd.ActionType &&
                            ticket.PostOrderResponse=="Valid" && (sameRound || advanced) && next.CurrentRound>=0 &&
                            old.Report?.Available==true && next.Report?.Available==true &&
                            old.Report.RoundCount==old.CurrentRound && next.Report.RoundCount==next.CurrentRound &&
                            OwnAttackEvent(prior,actor,moving)
                        : RegisteredAttack() && (!moving || actor.TileIndex!=prior.TileIndex);
                    if (!registered)break;
                    // The public contact tag identifies a template, not a unique enemy.
                    // Only one exact native event can attribute damage across a phase change.
                    if (ticket.ObservedTargetImpact!=null || ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,19))
                    {
                        if (!counted || old.ViewerTurn.OwnContenderVerified!=true || next.ViewerTurn.OwnContenderVerified!=true ||
                            old.Report?.SimulationBattleState!=old.BattleState || next.Report?.SimulationBattleState!=next.BattleState ||
                            before.Meta.WorldSeed.HasValue || after.Meta.WorldSeed.HasValue)break;
                        if (BattleImpactChecks.MatchesActor(before,cmd,ticket,q,actor,after.Meta.SandboxFrame) &&
                            (ticket.ObservedTargetImpact!.OwnIsDead is not bool dead || dead==actor.IsDead))
                        {
                            var amount=ticket.ObservedTargetImpact!.PrimaryAttackDamage!.Value;
                            string reading=amount.ToString("G29",System.Globalization.CultureInfo.InvariantCulture);
                            string loss=ticket.ObservedTargetImpact.OwnIsDead==true && actor.IsDead
                                ? $"Your attacking battleUnitId={q.Unit} died in this exchange. " : "";
                            return (OrderOutcomeKind.Applied,
                                $"Battle {id} recorded your {op} in round {q.Round}. " +
                                $"The selected contact's native damage ratio for this attack was {reading}. " + loss +
                                VisibleContactReadings(before,after,q,old,next) +
                                $"Check battle:{id}:roster for current actions.");
                        }
                        string spent=sameRound && prior.ViewerTurn.IsTurnFinished==false &&
                            actor.ViewerTurn.IsTurnFinished==true ? " Your unit finished this round." : "";
                        // A single own attack event was checked above. Keep the count independent of target damage.
                        if (!moving && spent.Length>0 && prior.CanAttack==true && actor.CanAttack==false &&
                            old.BattleState=="ContenderRound" && next.BattleState==old.BattleState &&
                            ticket.ObservedTargetImpact==null && ticket.ObservedTargetDeath==null &&
                            ticket.OrderType=="OrderBattleAttack" && ticket.PostOrderResponseValue==1 &&
                            !actor.IsDead && prior.IsVisibleToViewer && prior.BattleUnitGuid==q.Unit &&
                            before.Meta.SeatObservationSequence is >0 && after.Meta.SeatObservationSequence>before.Meta.SeatObservationSequence &&
                            before.Meta.CapturedAtUtc!=default && after.Meta.CapturedAtUtc>before.Meta.CapturedAtUtc &&
                            before.UnavailableSections is {Count:0} && PlayerViewBoundary.SameFrameScope(before,after) &&
                            ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20))
                            spent+=FormattableString.Invariant($" Through round {q.Round}, your unit {q.Unit} recorded {prior.ViewerTurn.AttackCount} -> {actor.ViewerTurn.AttackCount} attacks (F{before.Meta.SandboxFrame} to F{after.Meta.SandboxFrame}). This counts cumulative direct attacks in the retained report.");
                        return (OrderOutcomeKind.PendingOrUnverified,
                            $"Battle {id} recorded your {op}.{spent} The target outcome is unverified. " +
                            $"Check battle:{id} before another action. Do not resubmit automatically.");
                    }
                    // Historical comparisons remain available for older protocols only.
                    confirmed=TacticalRules.VisibleAttackTarget(before,q) && TacticalRules.VisibleAttackTarget(after,q) &&
                        TacticalRules.UnitAt(old,q.To)?.HealthRatio is float fromHealth &&
                        TacticalRules.UnitAt(next,q.To)?.HealthRatio is float toHealth &&
                        float.IsFinite(fromHealth) && toHealth>=0 && toHealth<fromHealth;
                    if (!confirmed)
                        return (OrderOutcomeKind.PendingOrUnverified,
                            $"Battle {id} recorded your {op}. The target outcome is unverified. " +
                            $"Check battle:{id} before another action. Do not resubmit automatically.");
                    break;
            }
            }
        }
        else if (action != "battle_tactical")
        {
            if (!ticket.Succeeded || IsTimeoutResult(ticket) ||
                (!string.IsNullOrEmpty(ticket.ActionId) && ticket.ActionId!=cmd.ActionId))return pending;
            bool confirmation = old.BattleState == "Confirmation" && Confirmed(old)==false && Confirmed(next)==true;
            confirmed = action switch
            {
                "set_battle_ai_control" => ticket.OrderType=="OrderBattleSetForcedAIControl" &&
                    bool.TryParse(args.GetValueOrDefault("enabled"),out bool ai) &&
                    progress.ForceAIControl==!ai && current.ForceAIControl==ai,
                "set_battle_auto_deploy" => ticket.OrderType=="OrderBattleSetAutoDeploy" &&
                    bool.TryParse(args.GetValueOrDefault("enabled"),out bool deploy) &&
                    progress.AutoDeploy==!deploy && current.AutoDeploy==deploy,
                "instant_resolve_battle" => ticket.OrderType=="OrderBattleSetInstantResolve" && confirmation && current.WantsInstantResolve == true && ticket.Succeeded,
                "confirm_battle" => ticket.OrderType=="OrderBattleConfirmation" && confirmation &&
                    (current.WantsInstantResolve == false || !current.PlayerControlEnabled && !after.Meta.IsControlledByHuman),
                "acknowledge_battle_result" => current != null &&
                    (((next.BattleState == "Result" || next.BattleState == "ResultAcknowledge") &&
                        current.HasAcknowledgedPhase == true && current.CanAcknowledgeResultNow == false) ||
                     // Finished(19) clears per-phase ack flags natively (MR10-Audit-1); require no active ack/false flag.
                     (next.BattleState == "Finished" && next.IsFinished &&
                        current.CanAcknowledgeResultNow != true && current.HasAcknowledgedPhase != false)),
                "retreat_battle" => ticket.Succeeded && !IsTimeoutResult(ticket) && ticket.OrderType=="OrderBattleRetreat" &&
                    progress.CanRetreatNow==true && (next.BattleState ==
                    (me == old.AttackerEmpireIndex ? "AttackerRetreat" : "DefenderRetreat") ||
                    old.BattleState=="ContenderRound" && next.BattleState=="ContenderRound" &&
                    progress.OwnRetreatInProgress==false && current.OwnRetreatInProgress==true),
                "manage_siege" when op == "continue" => ticket.OrderType=="OrderBattleContinueSiege" && progress.WantsToContinueSiege == false && current.WantsToContinueSiege == true,
                _ => false
            };
        }
        if (!confirmed) return pending;
        string note = action == "instant_resolve_battle" ? " Only your own preference was submitted." : "";
        if (next.BattleState=="Confirmation" && Confirmed(next)==true)
            note+=" Your confirmation is recorded for this battle. Wait for its next phase and check other pending decisions.";
        else if (action=="set_battle_ai_control" && next.BattleState=="Confirmation" && current?.ForceAIControl==true)
        {
            note+=" AI control delegates Deployment and ContenderRound only. It never auto-confirms Confirmation.";
            if (Confirmed(next)==null)
                note+=" Confirmation eligibility is unknown. Refresh the battle panel before acting.";
            else
            {
                // The bridge checks input authority for confirm and instant. Retreat has its own guard.
                var allowedActions = EnginePanelInspector.EvaluateLiveBattleDecision(next, me, siegeCommandAvailable: true)
                    .AllowedBattleCommands
                    .Where(a => a is "confirm" or "instant" or "retreat")
                    .Where(a => a == "retreat" || current.PlayerControlEnabled || after.Meta.IsControlledByHuman)
                    .Select(a => $"`{a}`").ToList();
                note += allowedActions.Count > 0
                    ? $" For this battle, use `battle_command` with action {string.Join(" or ", allowedActions)}."
                    : " No confirmation action is currently available. Refresh the battle panel before acting.";
            }
        }
        if (BattlePhase.NativeResultTransition(next.BattleState,next.ViewerTurn))
            note+=" "+BattleActionPolicy.NativeResultText;
        else if (BattleActionPolicy.IsPresentationTransition(next))
            note+=" "+BattleActionPolicy.AutomaticPhaseText;
        if (q!=null && TacticalRules.IsOurPhase(next,me))
        {
            var contacts=HumankindArena.CliHost.EnginePanelInspector.BattleContacts(after,next);
            if (contacts.Length>0)note+=" "+contacts;
            note+=$" Check battle:{id}:roster before another unit order.";
        }
        if (op==TacticalRules.EndUnit && q!=null)note+=SelectedEndUnitNote(cmd,ticket,q,before,after,old,next);
        string round=next.CurrentRound is >= 0 ? $", round={next.CurrentRound}" : "";
        return (OrderOutcomeKind.Applied, $"Battle {id} verified {op}. Phase={next.BattleState}{round}." + note);
    }
}
