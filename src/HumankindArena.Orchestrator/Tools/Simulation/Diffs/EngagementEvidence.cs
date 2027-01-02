using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The set lives only within one execution. It cannot prove a battle or identify a hidden defender.
    internal readonly record struct DisputedEngagement(string? Game,string? Load,int Turn,int Seat,int InputFrame,
        string? ActionId,string? Type,ulong Actor,ulong Target,int Tile,ulong Battle);

    private static (OrderOutcomeKind Outcome,string Feedback)? EngagementEvidence(int me,GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after) =>
        EngagementOnRead(me,cmd,ticket,before,after,null);

    private static (OrderOutcomeKind Outcome,string Feedback)? EngagementOnRead(int me,GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        HashSet<DisputedEngagement>? disputes)
    {
        bool reinforcement=cmd.ActionType is "reinforce_battle" or "join_battle" or "goto_and_join_battle";
        if ((!reinforcement && cmd.ActionType is not ("attack_target" or "create_battle" or "goto_and_create_battle")) || !PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion))
            return null;
        var args=cmd.Parameters;
        if (!ticket.Succeeded && !IsTimeoutResult(ticket))
            return (OrderOutcomeKind.Failed,"The engagement order was rejected. Refresh your own roster and the visible target.");
        var wait=(OrderOutcomeKind.PendingOrUnverified,
            "No matching engagement has been verified. Refresh the military panel before retrying. Loss of sight alone cannot establish a casualty.");
        string native=cmd.ActionType switch
        {
            "goto_and_create_battle"=>"OrderGoToAndCreateBattle",
            "goto_and_join_battle"=>"OrderGoToAndJoinBattle",
            "reinforce_battle" or "join_battle"=>"OrderJoinBattle",
            _=>"OrderCreateBattle"
        };
        if (ticket.OrderType!=native || !ticket.Succeeded || IsTimeoutResult(ticket) ||
            (!string.IsNullOrEmpty(ticket.ActionId) && cmd.ActionId!=ticket.ActionId))return wait;
        if (!HasConsistentValidDispatch(ticket))
            return (OrderOutcomeKind.PendingOrUnverified,
                "[EvidenceAnomaly:ResponseMismatch] "+wait.Item2);
        if (before.Meta.SandboxFrame>=after.Meta.SandboxFrame || after.UnavailableSections.Count!=0 ||
            before.Meta.GameId!=after.Meta.GameId || before.Meta.LoadId!=after.Meta.LoadId || before.Meta.Turn!=after.Meta.Turn ||
            !ulong.TryParse(args.GetValueOrDefault(reinforcement?"armyGuid":"attackerArmyGuid"),out var actor) ||
            FieldOperationRules.Army(before,actor) is not { } source) return wait;
        var army=FieldOperationRules.Army(after,actor);
        bool Member(BattleCompleteState b) => b.ViewerTurn?.EmpireIndex==me &&
            (b.AttackerEmpireIndex==me && b.AttackerMainArmyGuid==actor ||
             b.DefenderEmpireIndex==me && b.DefenderMainArmyGuid==actor ||
             b.Report?.Units.Any(u=>u.EmpireIndex==me && u.ArmyGuid==actor)==true ||
             b.ViewerBattleSlot>=0 && army?.ViewerBattleSlot==b.ViewerBattleSlot && army.OwnCondition?.IsLockedByBattle==true);
        if (reinforcement)
        {
            if (!ulong.TryParse(args.GetValueOrDefault("battleGuid"),out var id) ||
                TacticalRules.Find(before,id) is not {} old || old.ViewerTurn?.EmpireIndex!=me ||
                TacticalRules.Find(after,id) is not {} next ||
                old.Report?.Units.Any(u=>u.ArmyGuid==actor && u.EmpireIndex==me)==true ||
                source.ViewerBattleSlot>=0 && source.ViewerBattleSlot==old.ViewerBattleSlot) return wait;
            bool wasAllyCandidate = TacticalGuard.AllyReinforcementCandidate(old, me);
            if (!Member(next))
            {
                // Live HUMANKIND third-party battle reinforcement: OrderJoinBattle loans the army to a contender
                // (recorded in Economy.MercenaryInfos with BattleThirdPartyReinforcement=true) until battle end.
                if (army == null &&
                    after.Military?.OwnArmies?.Any(a => a != null && a.ArmyGuid == actor) == false &&
                    before.Economy?.MercenaryInfos != null && after.Economy?.MercenaryInfos != null &&
                    !before.Economy.MercenaryInfos.Any(m => m != null && m.ArmyGuid == actor &&
                        m.BattleThirdPartyReinforcement == true && m.LenderEmpireIndex == me))
                {
                    var allAfterForActor = after.Economy.MercenaryInfos
                        .Where(m => m != null && m.ArmyGuid == actor).Take(2).ToArray();
                    if (allAfterForActor.Length == 1 && allAfterForActor[0] is { } loan &&
                        loan.BattleThirdPartyReinforcement == true &&
                        loan.LenderEmpireIndex == me && loan.RenterEmpireIndex >= 0 && loan.RenterEmpireIndex != me &&
                        (!loan.TurnWhenRentingStarted.HasValue || loan.TurnWhenRentingStarted.Value == after.Meta.Turn))
                    {
                        bool sidesUnchanged = old.AttackerEmpireIndex == next.AttackerEmpireIndex &&
                            old.DefenderEmpireIndex == next.DefenderEmpireIndex;
                        bool renterMatchesSide = loan.RenterEmpireIndex == next.AttackerEmpireIndex ||
                            loan.RenterEmpireIndex == next.DefenderEmpireIndex ||
                            next.Report?.Units?.Any(u => u != null && u.EmpireIndex == loan.RenterEmpireIndex) == true;
                        bool fowCandidateVerified = next.AttackerEmpireIndex < 0 && next.DefenderEmpireIndex < 0 &&
                            after.Military.VisibleForeignArmies != null &&
                            after.Military.ActiveBattles != null &&
                            after.Military.VisibleForeignArmies
                                .Where(f => f != null && f.ArmyGuid == actor)
                                .Take(2).ToArray() is [var foreignArmy] &&
                            foreignArmy.OwnerEmpireIndex == loan.RenterEmpireIndex &&
                            foreignArmy.IsMercenary == true &&
                            foreignArmy.ViewerBattleSlot >= 0 &&
                            next.ViewerBattleSlot == foreignArmy.ViewerBattleSlot &&
                            after.Military.ActiveBattles.Count(b => b != null && !b.IsFinished &&
                                b.ViewerBattleSlot == foreignArmy.ViewerBattleSlot) == 1;
                        if ((sidesUnchanged && renterMatchesSide) || fowCandidateVerified)
                        {
                            return (OrderOutcomeKind.Applied,
                                $"Own army {actor} joined battle {id} as a 3rd-party battle reinforcement (temporarily loaned from E{me} to E{loan.RenterEmpireIndex}; returned after battle). " +
                                EnginePanelInspector.FormatBattleCommandRoutingHint(next, after));
                        }
                    }
                }
                return FormatReinforcementPendingFeedback(cmd,ticket,after,next,army,actor);
            }
            if (wasAllyCandidate)
            {
                if (next.ViewerTurn?.OwnContenderVerified!=true ||
                    next.ViewerTurn.OwnGroupRole!=old.ViewerTurn.OwnGroupRole) return wait;
            }
            else if (old.AttackerEmpireIndex!=next.AttackerEmpireIndex ||
                     old.DefenderEmpireIndex!=next.DefenderEmpireIndex) return wait;
            return (OrderOutcomeKind.Applied,$"Own army {actor} joined battle {id}. "+
                EnginePanelInspector.FormatBattleCommandRoutingHint(next,after)+JoinedReserveAtEdge(cmd,ticket,me,before,after)+
                JoinedDuringDeployment(cmd,ticket,me,before,after));
        }
        if (!ulong.TryParse(args.GetValueOrDefault("targetGuid"),out ulong target) || target==0) return wait;
        int tile=int.TryParse(args.GetValueOrDefault("tileIndex")??args.GetValueOrDefault("targetTileIndex"),out int cell)?cell:-1;
        if (ticket.SubmittedTargetTile is int actual)
        {
            if (tile>=0 && tile!=actual)return wait;
            tile=actual;
        }
        var foe=before.Military.VisibleForeignArmies.FirstOrDefault(f=>f.ArmyGuid==target && f.OwnerEmpireIndex!=me);
        if (foe!=null)
        {
            if (ticket.SubmittedTargetTile is not int submittedTile || submittedTile!=foe.TileIndex ||
                ticket.SubmittedTargetKind!="Army") return wait;
            if (tile>=0 && foe.TileIndex!=tile) return wait;
            tile=foe.TileIndex;
            if (FieldOperationRules.Visible(before,tile)?.VisibleArmyGuid!=target) return wait;
        }
        var observed=after.Military.ActiveBattles.Where(b=>b.BattleGuid!=0 && b.AttackerEmpireIndex==me &&
            !before.Military.ActiveBattles.Any(o=>o.BattleGuid==b.BattleGuid) && Member(b));
        DisputedEngagement SiegeOrFieldKey(ulong id)=>new(before.Meta.GameId,before.Meta.LoadId,
            before.Meta.Turn,me,before.Meta.SandboxFrame,cmd.ActionId,cmd.ActionType,actor,target,tile,id);
        DisputedEngagement Key(BattleCompleteState b)=>SiegeOrFieldKey(b.BattleGuid);
        bool Target(BattleCompleteState b)
        {
            if (foe!=null)
            {
                if (b.IsFinished || b.IsAmbush!=false)return false;
                // A later loss of sight cannot turn a contradictory leader into a site-only match.
                if (disputes!=null && before.Meta.NumberOfMajorEmpires>0 &&
                    foe.OwnerEmpireIndex>=before.Meta.NumberOfMajorEmpires &&
                    (b.AttackerMainArmyGuid!=0 && b.AttackerMainArmyGuid!=actor ||
                     b.DefenderMainArmyGuid!=0 && b.DefenderMainArmyGuid!=target ||
                     b.DefenderEmpireIndex>=0 && b.DefenderEmpireIndex!=foe.OwnerEmpireIndex))
                    disputes.Add(Key(b));
                bool redactedNonMajorDefender = b.DefenderEmpireIndex == -1 &&
                    before.Meta.NumberOfMajorEmpires > 0 &&
                    foe.OwnerEmpireIndex >= before.Meta.NumberOfMajorEmpires;
                if (b.DefenderEmpireIndex!=foe.OwnerEmpireIndex && !redactedNonMajorDefender)return false;
                if (b.DefenderMainArmyGuid!=0)return b.DefenderMainArmyGuid==target;
                if (redactedNonMajorDefender)
                {
                    // BattlefieldVisibility redacts unknown non-major/wildlife indices (e.g. 72 -> -1),
                    // clearing OwnEngagementReceipt and DefenderMainArmyGuid. Confirm strictly from
                    // the accepted order, own attacker identity, unique new battle, and site alignment.
                    bool wrongSite = b.BattleTileIndex >= 0 && b.BattleTileIndex != tile &&
                        b.BattleTileIndex != source.TileIndex && b.Report?.DefenderTileIndex != tile;
                    bool tileAligned = !wrongSite && tile >= 0 &&
                        (b.BattleTileIndex == tile || b.Report?.DefenderTileIndex == tile ||
                         (ticket.SubmittedTargetTile == tile &&
                          (b.BattleTileIndex == source.TileIndex ||
                           (army != null && b.Report?.AttackerTileIndex == army.TileIndex) ||
                           b.ViewerTurn?.OwnContenderVerified == true)));
                    bool uniqueNewForActor = after.Military.ActiveBattles.Count(x =>
                        x != null && !x.IsFinished && x.AttackerEmpireIndex == me && x.AttackerMainArmyGuid == actor &&
                        !before.Military.ActiveBattles.Any(o => o != null && o.BattleGuid == x.BattleGuid)) == 1;
                    return b.AttackerMainArmyGuid==actor && !string.IsNullOrEmpty(before.Meta.LoadId) &&
                        ticket.Succeeded && !IsTimeoutResult(ticket) && HasConsistentValidDispatch(ticket) &&
                        ticket.OrderType is "OrderCreateBattle" or "OrderGoToAndCreateBattle" &&
                        tileAligned && uniqueNewForActor;
                }
                // A field attack can immediately remove the opposing army from
                // strategic sight. Require the exact accepted, same-load pair and a
                // single new participant battle without rehydrating that identifier.
                var token=ticket.EngagementReceipt;
                return b.AttackerMainArmyGuid==actor && !string.IsNullOrEmpty(before.Meta.LoadId) &&
                    ticket.Succeeded && !IsTimeoutResult(ticket) && HasConsistentValidDispatch(ticket) &&
                    ticket.OrderType is "OrderCreateBattle" or "OrderGoToAndCreateBattle" &&
                    Guid.TryParseExact(token,"N",out var parsed) && parsed!=Guid.Empty &&
                    b.OwnEngagementReceipt==token &&
                    !before.Military.ActiveBattles.Any(x=>x.OwnEngagementReceipt==token) &&
                    after.Military.ActiveBattles.Count(x=>x.OwnEngagementReceipt==token)==1;
            }
            if (ticket.SubmittedTargetKind is not ("District" or "MainBorough") ||
                FieldOperationRules.Visible(before,tile) is not { } h || string.IsNullOrEmpty(h.DistrictName)) return false;
            if (ticket.SubmittedVisibleSettlement is not ulong city || city==0)
            {
                // An outer borough can be fully visible while the center is under fog.
                // Correlate the accepted district, own army and both public endpoints.
                // Neither the city ID nor its location is needed, even for verification.
                if (ticket.SubmittedTargetTile!=tile || !HasConsistentValidDispatch(ticket) ||
                    b.BattleState!="Siege" || b.IsFinished || b.IsAmbush!=false ||
                    b.AttackerMainArmyGuid!=actor || b.ViewerTurn?.OwnContenderVerified!=true ||
                    b.Report?.Available!=true || b.Report.DefenderTileIndex!=tile ||
                    b.Report.SimulationBattleState!="Siege" || b.Report.AttackerTileIndex!=army?.TileIndex ||
                    b.DefenderEmpireIndex<0 || b.DefenderEmpireIndex==me ||
                    FieldOperationRules.Visible(after,tile) is not {} current || current.TerritoryIndex!=h.TerritoryIndex ||
                    current.DistrictName!=h.DistrictName) return false;
                bool HeldByDefender(EmpireCompleteHumanView v)=>v.Map.ExploredTerritories.Count(t=>
                    t.TerritoryIndex==h.TerritoryIndex && t.OwnerEmpireIndex==b.DefenderEmpireIndex)==1;
                return HeldByDefender(before) && HeldByDefender(after) &&
                    after.Military.ActiveSieges.Count(s=>s.BattleGuid==b.BattleGuid && s.SiegeGuid!=0 &&
                        s.ViewerRole=="Besieger" && !s.SiegeDataStale && s.BesiegerArmyGuid==actor &&
                        s.BesiegerEmpireIndex==me && s.DefenderEmpireIndex==b.DefenderEmpireIndex)==1;
            }
            if (before.Map.ExploredTerritories.Count(t=>t.TerritoryIndex==h.TerritoryIndex &&
                t.SettlementGuid==city && t.OwnerEmpireIndex==b.DefenderEmpireIndex)!=1)return false;
            return after.Military.ActiveSieges.Any(s=>s.BattleGuid==b.BattleGuid && s.SettlementGuid==city &&
                (s.BesiegerEmpireIndex==me || s.MainBesiegerEmpireIndex==me) && s.DefenderEmpireIndex==b.DefenderEmpireIndex);
        }
        var matches=observed.Where(Target).Take(2).ToArray();
        // A third-party slot or a friendly unit cannot identify the missing defender.
        // When this very order has an aftermath, never assign it to a different masked
        // field battle on location alone. Leave the live battle alert independent.
        if (foe!=null && before.Meta.NumberOfMajorEmpires>0 && foe.OwnerEmpireIndex>=before.Meta.NumberOfMajorEmpires &&
            matches is [{DefenderEmpireIndex:-1,DefenderMainArmyGuid:0} provisional] &&
            ActionAvailabilityEvaluator.SupportsBridgeVersion(after,0,6,20) &&
            Guid.TryParseExact(ticket.EngagementReceipt,"N",out var issued) && issued!=Guid.Empty &&
            after.EventsAndNotifications?.RecentNotifications is {} notices &&
            notices.Any(n=>n?.EngagementReceipt==ticket.EngagementReceipt))
        {
            disputes?.Add(Key(provisional));
            if (BoundNativeChange(cmd,ticket,native,before,after) && ConsistentNativeResult(ticket) &&
                IdentifiedObservation(before) && before.Meta.EmpireGuid!=0 && before.Meta.EmpireGuid==after.Meta.EmpireGuid &&
                before.Meta.SeatObservationSequence is >0 && after.Meta.SeatObservationSequence>before.Meta.SeatObservationSequence &&
                before.Meta.CapturedAtUtc!=default && after.Meta.CapturedAtUtc>before.Meta.CapturedAtUtc &&
                notices.Where(n=>n?.EngagementReceipt==ticket.EngagementReceipt).Take(2).ToArray() is [var note] &&
                note.ViewerEmpireIndex==me && note.ObservedAtTurn==after.Meta.Turn &&
                note.Fields?.GetValueOrDefault("OwnGroupRole")=="Attacker" &&
                note.Fields.GetValueOrDefault("WasAmbush")=="False" &&
                ParticipantAftermath.DirectResult(before,after,ticket,foe.OwnerEmpireIndex) is {} closed &&
                closed.Id!=provisional.BattleGuid && closed.Notification==note.NotificationId &&
                !ClosedArmyResultContradicts(me,tile,target,foe.OwnerEmpireIndex,ticket,closed,before,after))
                return (OrderOutcomeKind.Applied,$"Engagement for own army {actor} closed before refresh. "+closed.Summary);
            return (OrderOutcomeKind.PendingOrUnverified,
                "No matching engagement has been verified. Do not resend the attack. Check the military panel.");
        }
        // In the non-major fallback, site alignment cannot override a conflicting contact.
        // Use current public contacts solely to veto a conflict after counting all candidates.
        var battles=after.Military.ActiveBattles;
        // The battle pin can be the viewer's own position. At field confirmation a
        // current, different defender site and two live contacts can contradict
        // that weak match. Never use the second contact as a new target.
        if (foe!=null && before.Meta.NumberOfMajorEmpires>0 && foe.OwnerEmpireIndex>=before.Meta.NumberOfMajorEmpires &&
            matches is [var engaged] && engaged.DefenderEmpireIndex==-1 &&
            engaged.DefenderMainArmyGuid==0 &&
            ActionAvailabilityEvaluator.SupportsBridgeVersion(after,0,6,20) &&
            (disputes?.Contains(Key(engaged))==true || engaged.BattleType=="Normal" &&
            engaged.BattleState=="Confirmation" && engaged.CurrentRound==-1 &&
            engaged.BattleTileIndex==source.TileIndex &&
            engaged.ViewerTurn is {OwnContenderVerified:true,BattleState:"Confirmation",ViewerRole:"Attacker"} &&
            engaged.Report is {Available:true,SimulationBattleState:"Confirmation",RoundCount:-1,
                IsAmbush:false,DefenderEmpireIndex:-1,DefenderTileIndex:>=0} report &&
            report.AttackerEmpireIndex==me && report.AttackerTileIndex==source.TileIndex &&
            report.DefenderTileIndex!=tile && report.DefenderTileIndex!=source.TileIndex &&
            engaged.ViewerBattleSlot is int at && at>=0 && at<battles.Count && ReferenceEquals(battles[at],engaged) &&
            FieldIdentity.VisibleForeignArmy(after,tile) is {ViewerBattleSlot:null} visibleTarget &&
            visibleTarget.ArmyGuid==target && visibleTarget.OwnerEmpireIndex==foe.OwnerEmpireIndex && visibleTarget.IsInvisible!=true &&
            FieldIdentity.VisibleForeignArmy(after,report.DefenderTileIndex) is {ArmyGuid:>0} opposing &&
            opposing.ArmyGuid!=target && opposing.ViewerBattleSlot==at && opposing.IsInvisible!=true &&
            after.Military.VisibleForeignArmies.Count(a=>a!=null && (a.ArmyGuid==target || a.ArmyGuid==opposing.ArmyGuid ||
                a.TileIndex==tile || a.TileIndex==report.DefenderTileIndex))==2))
        {
            disputes?.Add(Key(engaged));
            bool accepted=BoundNativeChange(cmd,ticket,native,before,after) && ConsistentNativeResult(ticket);
            return (OrderOutcomeKind.PendingOrUnverified,
                "No matching engagement has been verified. "+(accepted?"Attack order accepted. ":"")+
                "Do not resend the attack. Check the military panel.");
        }
        if (foe!=null && matches is [var masked] && masked.DefenderEmpireIndex==-1 &&
            masked.DefenderMainArmyGuid==0 && before.Meta.NumberOfMajorEmpires>0 &&
            foe.OwnerEmpireIndex>=before.Meta.NumberOfMajorEmpires &&
            (disputes?.Contains(Key(masked))==true ||
             masked.ViewerBattleSlot is int slot && slot>=0 && slot<battles.Count &&
            ReferenceEquals(battles[slot],masked) && after.Military.VisibleForeignArmies?.Any(contact=>
                contact is {ArmyGuid:>0,OwnerEmpireIndex:>=0,ViewerBattleSlot:int linked} &&
                contact.OwnerEmpireIndex!=me && contact.IsInvisible!=true && linked>=0 && linked<battles.Count &&
                FieldIdentity.Visible(after,contact.TileIndex) is {} hex &&
                hex.Column==contact.Column && hex.Row==contact.Row &&
                (contact.ArmyGuid!=target
                    ? linked==slot && contact.TileIndex==tile
                    : linked!=slot && battles[linked] is {IsFinished:false} other &&
                      other.ViewerBattleSlot==linked && other.BattleGuid!=masked.BattleGuid &&
                      // An independently projected public pin can contradict this slot.
                      // Keep its identity withheld and use it only to decline attribution.
                      (other.BattleGuid>0 ? other.ViewerTurn?.EmpireIndex==me :
                          PublicBattleMarker.IsCurrent(after,other))))==true))
        {
            disputes?.Add(Key(masked));
            return wait;
        }
        // A member's lock or report can identify attendance, not who opened a siege.
        // Count first. In a group siege the first listed besieger can differ from the attacker.
        bool acceptedSiegeOrder=foe==null && ticket.SubmittedVisibleSettlement is >0 &&
            BoundNativeChange(cmd,ticket,native,before,after) && ConsistentNativeResult(ticket);
        (OrderOutcomeKind,string) UnlinkedSiege()=>(OrderOutcomeKind.PendingOrUnverified,
            (acceptedSiegeOrder?"Attack accepted. ":"")+"No verified link from this order to the start of a siege. "+
            "Do not repeat the attack. Check the military panel.");
        if (foe==null && ticket.SubmittedVisibleSettlement is >0 && matches.Length>0)
        {
            bool uncertain=matches.Length!=1 ||
                ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) &&
                (!acceptedSiegeOrder || ticket.SubmittedTargetTile!=tile) ||
                FieldOperationRules.Visible(before,tile)?.VisibleDistrictGuid is ulong selected && selected!=0 && selected!=target;
            foreach (var candidate in matches)
            {
                bool conflict=candidate.AttackerMainArmyGuid!=0 && candidate.AttackerMainArmyGuid!=actor ||
                    SiegeReceiptConflict(ticket,candidate,before,after);
                if (conflict) disputes?.Add(Key(candidate));
                uncertain |= conflict || candidate.AttackerMainArmyGuid==0 || disputes?.Contains(Key(candidate))==true ||
                    candidate.IsFinished || candidate.IsAmbush==true ||
                    !string.IsNullOrEmpty(ticket.EngagementReceipt) &&
                    after.EventsAndNotifications?.RecentNotifications?.Any(n=>n?.EngagementReceipt==ticket.EngagementReceipt)==true ||
                    after.Military.ActiveSieges.Where(s=>s?.BattleGuid==candidate.BattleGuid).Take(2).ToArray()
                        is not [{SiegeDataStale:false}];
            }
            if (uncertain)return UnlinkedSiege();
        }
        if (matches.Length==1)
        {
            var b=matches[0];
            // Count before checking the lead. An attending army can be locked or
            // listed in the report without being the army that opened this fight.
            if (foe!=null && b.AttackerMainArmyGuid!=actor)return wait;
            string type=foe!=null?"Engagement":"Siege";
            return (OrderOutcomeKind.Applied,$"{type} verified for army {actor} in battleId={b.BattleGuid} ({b.BattleState}). "+
                EnginePanelInspector.FormatBattleCommandRoutingHint(b,after));
        }
        if (matches.Length==0 && foe!=null && !IsTimeoutResult(ticket) &&
            ParticipantAftermath.DirectResult(before,after,ticket,foe.OwnerEmpireIndex) is { } receipt &&
            !ClosedArmyResultContradicts(me,tile,target,foe.OwnerEmpireIndex,ticket,receipt,before,after))
            return (OrderOutcomeKind.Applied,$"Engagement for own army {actor} closed before refresh. "+receipt.Summary);
        if (matches.Length==0 && foe==null && !IsTimeoutResult(ticket) &&
            ClosedDistrictResult(me,tile,ticket,before,after) is { } districtReceipt)
            return disputes?.Contains(SiegeOrFieldKey(districtReceipt.Id))==true ? UnlinkedSiege() :
                (OrderOutcomeKind.Applied,$"{(districtReceipt.Siege?"Siege engagement":"Engagement")} for own army {actor} closed before refresh. "+districtReceipt.Summary);
        if (matches.Length==0 && foe==null &&
            CurrentSiegeWithFog(me,cmd,ticket,before,after,actor,target,tile) is {} siegeNotice)
            return siegeNotice;
        bool validQueuedTarget = foe != null ||
            (ticket.SubmittedTargetKind is "District" or "MainBorough" && tile >= 0 &&
             FieldOperationRules.Visible(before, tile) is { } visHex && !string.IsNullOrEmpty(visHex.DistrictName));
        if (validQueuedTarget && ticket.Succeeded && army != null && army.GoToDestinationTileIndex == tile &&
            source.GoToDestinationTileIndex != tile && ticket.OrderType?.Contains("GoToAndCreateBattle", StringComparison.Ordinal) == true)
        {
            if(PendingApproach(actor,target,tile,me,ticket,before,after,source,army) is not {} message)return wait;
            if(foe!=null && ConflictingApproachDefense(cmd,ticket,before,after,source,army,tile) is {} conflict)
                return (OrderOutcomeKind.PendingOrUnverified,conflict);
            return (OrderOutcomeKind.Applied,message);
        }
        if (foe==null && disputes?.Any(d=>d==SiegeOrFieldKey(d.Battle))==true)return UnlinkedSiege();
        string move=army!=null && army.Units.Count>0
            ? " Current army MP "+EnginePanelInspector.FormatArmyMpDisplay(army.Units.Min(u=>u.MovementRatio),army.MovementSpeed)+".":"";
        if (foe!=null && army!=null && PriorApproachTile(cmd,ticket,before,after,source,army,foe,tile))
            return (OrderOutcomeKind.PendingOrUnverified,
                FormattableString.Invariant($"Army {actor}: GoTo was active for the submitted tile at F{before.Meta.SandboxFrame} and F{after.Meta.SandboxFrame}.")+move+
                " New route and combat unverified. Recheck contacts and battle alerts. Do not resend to check.");
        return (OrderOutcomeKind.PendingOrUnverified,"No matching active battle or own result was found."+move+
            " A direct adjacent engagement can be legal at zero MP. No cause or casualty inferred. Refresh the military and notifications panels before retrying.");
    }

    private static ParticipantAftermath? ClosedDistrictResult(int me,int tile,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if (tile<0 || ticket.SubmittedTargetKind is not ("District" or "MainBorough") ||
            ticket.SubmittedTargetTile!=tile || !HasConsistentValidDispatch(ticket) ||
            ticket.OrderType is not ("OrderCreateBattle" or "OrderGoToAndCreateBattle"))
            return null;
        if (before.Meta==null || after.Meta==null || before.Meta.EmpireIndex!=me || after.Meta.EmpireIndex!=me ||
            string.IsNullOrEmpty(before.Meta.GameId) || before.Meta.GameId!=after.Meta.GameId ||
            string.IsNullOrEmpty(before.Meta.LoadId) || before.Meta.LoadId!=after.Meta.LoadId ||
            before.Meta.Turn!=after.Meta.Turn || before.Meta.SandboxFrame>=after.Meta.SandboxFrame)
            return null;
        int w=before.Meta.WorldWidth, h=before.Meta.WorldHeight;
        if (w<=0 || h<=0 || tile>=(long)w*h ||
            (after.Meta.WorldWidth>0 && after.Meta.WorldWidth!=w) ||
            (after.Meta.WorldHeight>0 && after.Meta.WorldHeight!=h))
            return null;
        if (before.Military?.ActiveBattles==null || after.Military?.ActiveBattles==null ||
            before.EventsAndNotifications?.RecentNotifications==null ||
            after.EventsAndNotifications?.RecentNotifications==null ||
            before.Map?.ExploredTerritories==null)
            return null;
        if (FieldOperationRules.Visible(before,tile) is not { } visHex || string.IsNullOrEmpty(visHex.DistrictName))
            return null;
        ulong? visibleCity=ticket.SubmittedVisibleSettlement is ulong c && c!=0 ? c : null;
        var terrMatches=before.Map.ExploredTerritories.Where(t=>t!=null && t.TerritoryIndex==visHex.TerritoryIndex &&
            t.OwnerEmpireIndex>=0 && t.OwnerEmpireIndex!=me &&
            (!visibleCity.HasValue || t.SettlementGuid==visibleCity.Value)).Take(2).ToArray();
        if (terrMatches.Length!=1 || terrMatches[0].OwnerEmpireIndex is not int defender) return null;
        var prevNotes=before.EventsAndNotifications.RecentNotifications;
        var afterNotes=after.EventsAndNotifications.RecentNotifications;
        bool SeenBefore(ParticipantAftermath r) =>
            before.Military.ActiveBattles.Any(b=>b!=null && b.BattleGuid==r.Id) ||
            prevNotes.Any(n=>n!=null && (n.NotificationId==r.Notification ||
                (n.Fields!=null && n.Fields.TryGetValue("BattleGUID",out var raw) &&
                 ulong.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out var oldId) && oldId==r.Id)));
        var candidates=ParticipantAftermath.Recent(after).Where(r=>
            !r.IsThirdParty && r.FirstSeen==after.Meta.Turn && r.IsNewThisTurn &&
            r.Attacker==me && r.Defender==defender && !SeenBefore(r)).Take(2).ToArray();
        if (candidates.Length!=1) return null;
        var row=candidates[0];
        if (after.Military.ActiveSieges?.Any(s=>s!=null && s.BattleGuid==row.Id)==true) return null;
        if (!string.IsNullOrEmpty(ticket.EngagementReceipt) &&
            after.Military.ActiveBattles.Any(b=>b!=null && b.OwnEngagementReceipt==ticket.EngagementReceipt)) return null;
        if (after.Military.ReportAcknowledgements?.Any(p=>p!=null && p.ResultBattleGuid==row.Id &&
                (p.Viewer!=me || p.Turn!=after.Meta.Turn || p.OwnParticipationVerified!=true || p.Action!=BattlePin.Action))==true)
            return null;
        var rawNote=afterNotes.FirstOrDefault(n=>n!=null && n.NotificationId==row.Notification);
        if (rawNote?.Fields==null || rawNote.Fields.GetValueOrDefault("WasAmbush")!="False") return null;
        string expectedSite=$"({tile%w},{tile/w}#{tile})";
        if (rawNote.Fields.TryGetValue("BattlePosition",out var rawDistPos) &&
            !string.IsNullOrEmpty(rawDistPos) && rawDistPos!=expectedSite) return null;
        if (rawNote.Fields.TryGetValue("TileIndex",out var rawDistTile) &&
            int.TryParse(rawDistTile,NumberStyles.None,CultureInfo.InvariantCulture,out int distTileVal) &&
            distTileVal!=tile) return null;
        if (!string.IsNullOrEmpty(ticket.EngagementReceipt) &&
            (!Guid.TryParseExact(ticket.EngagementReceipt,"N",out var parsedReceipt) || parsedReceipt==Guid.Empty ||
             rawNote.EngagementReceipt!=ticket.EngagementReceipt ||
             prevNotes.Any(n=>n?.EngagementReceipt==ticket.EngagementReceipt) ||
             afterNotes.Count(n=>n?.EngagementReceipt==ticket.EngagementReceipt)!=1))
            return null;
        bool IsFreshNotice(TurnNotificationDto n) =>
            n!=null && n.NotificationId>=0 && n.FirstSeenTurn==after.Meta.Turn && n.IsNewThisTurn &&
            (n.ObservedAtTurn??n.Turn)==after.Meta.Turn &&
            (n.ViewerEmpireIndex==null || n.ViewerEmpireIndex==me) &&
            n.Fields!=null &&
            !prevNotes.Any(p=>p!=null && p.NotificationId==n.NotificationId) &&
            afterNotes.Count(x=>x!=null && x.NotificationId==n.NotificationId)==1;
        string expectedPos=$"({tile%w},{tile/w}#{tile})";
        string expectedSiege=row.Siege?"True":"False";
        string expectedDef=defender.ToString(CultureInfo.InvariantCulture);
        string meText=me.ToString(CultureInfo.InvariantCulture);
        string tileText=tile.ToString(CultureInfo.InvariantCulture);
        int? linkedVerdictId=row.VerdictNotice ?? rawNote.ParticipantVerdictNotificationId;
        if (row.Result!="Unconfirmed" && linkedVerdictId is int verdictId)
        {
            if (row.Result is not ("Victory" or "Defeat")) return null;
            string expectedCat=row.Result=="Victory"?"BattleWon":"BattleLost";
            var verdictNote=afterNotes.FirstOrDefault(n=>IsFreshNotice(n) && n.NotificationId==verdictId);
            if (verdictNote?.Fields==null ||
                verdictNote.Category!=expectedCat || verdictNote.DataType!=expectedCat+"NotificationData" ||
                verdictNote.Fields.GetValueOrDefault("OtherEmpireIndex")!=expectedDef ||
                verdictNote.Fields.GetValueOrDefault("BattlePosition")!=expectedPos ||
                verdictNote.Fields.GetValueOrDefault("IsSiege")!=expectedSiege ||
                verdictNote.Fields.GetValueOrDefault("IsAmbush")!="False")
                return null;
        }
        if (visibleCity is ulong guardCity)
        {
            string guardCityText=guardCity.ToString(CultureInfo.InvariantCulture);
            if (afterNotes.Any(n=>
                    IsFreshNotice(n) && n.Fields!=null &&
                    n.Category=="CityOwnerChanged" && n.DataType=="CityOwnerChangedNotificationData" &&
                    n.Fields.GetValueOrDefault("CityGUID")==guardCityText &&
                    n.Fields.GetValueOrDefault("NewEmpireIndex")==meText &&
                    n.Fields.GetValueOrDefault("TileIndex")!=tileText))
                return null;
        }
        if (row.Result is "Victory" or "Defeat" && !linkedVerdictId.HasValue)
        {
            string checkCat=row.Result=="Victory"?"BattleWon":"BattleLost";
            if (afterNotes.Any(n=>IsFreshSameSiteConflict(n,checkCat,expectedPos,expectedDef,expectedSiege,IsFreshNotice)))
                return null;
            var unlinkedVerdicts=afterNotes.Where(n=>
                IsFreshNotice(n) && n.Fields!=null &&
                n.Category==checkCat && n.DataType==checkCat+"NotificationData" &&
                n.Fields.GetValueOrDefault("OtherEmpireIndex")==expectedDef &&
                n.Fields.GetValueOrDefault("IsAmbush")=="False").ToArray();
            if (unlinkedVerdicts.Length>0 &&
                (unlinkedVerdicts.Any(n=>
                    n.Fields!.GetValueOrDefault("BattlePosition")!=expectedPos ||
                    n.Fields!.GetValueOrDefault("IsSiege")!=expectedSiege) ||
                 unlinkedVerdicts.Count(n=>
                    n.Fields!.GetValueOrDefault("BattlePosition")==expectedPos &&
                    n.Fields!.GetValueOrDefault("IsSiege")==expectedSiege)!=1))
                return null;
        }
        bool hasSiteBanner=false;
        if (row.Result is "Victory" or "Defeat")
        {
            string bannerCategory=row.Result=="Victory"?"BattleWon":"BattleLost";
            var banners=afterNotes.Where(n=>
                IsFreshNotice(n) && n.Fields!=null &&
                n.Category==bannerCategory && n.DataType==bannerCategory+"NotificationData" &&
                (!linkedVerdictId.HasValue || n.NotificationId==linkedVerdictId.Value) &&
                n.Fields.GetValueOrDefault("OtherEmpireIndex")==expectedDef &&
                n.Fields.GetValueOrDefault("BattlePosition")==expectedPos &&
                n.Fields.GetValueOrDefault("IsSiege")==expectedSiege &&
                n.Fields.GetValueOrDefault("IsAmbush")=="False").Take(2).ToArray();
            hasSiteBanner=banners.Length==1;
        }
        bool hasCityCapture=false;
        if (!hasSiteBanner && row.Result=="Victory" && visibleCity is ulong capCity &&
            before.Settlements!=null && after.Settlements!=null &&
            !before.Settlements.Any(s=>s!=null && s.SettlementGuid==capCity) &&
            after.Settlements.Count(s=>s!=null && s.SettlementGuid==capCity && (s.TileIndex<0 || s.TileIndex==tile))==1)
        {
            string capCityText=capCity.ToString(CultureInfo.InvariantCulture);
            var captures=afterNotes.Where(n=>
                IsFreshNotice(n) && n.Fields!=null &&
                n.Category=="CityOwnerChanged" && n.DataType=="CityOwnerChangedNotificationData" &&
                n.Fields.GetValueOrDefault("CityGUID")==capCityText &&
                n.Fields.GetValueOrDefault("NewEmpireIndex")==meText &&
                n.Fields.GetValueOrDefault("TileIndex")==tileText).Take(2).ToArray();
            hasCityCapture=captures.Length==1;
        }
        bool hasReceiptMatch=false;
        if (!hasSiteBanner && !hasCityCapture && !string.IsNullOrEmpty(ticket.EngagementReceipt))
        {
            var directMatch=ParticipantAftermath.DirectResult(before,after,ticket,defender);
            if (directMatch!=null && directMatch.Id==row.Id &&
                (ticket.SubmittedTargetKind!="MainBorough" || row.Siege) &&
                (ticket.SubmittedTargetKind!="District" || !row.Siege))
            {
                bool hasContradictoryBanner=row.Result=="Unconfirmed" &&
                    UnconfirmedEngagementConflict(after,row,rawNote,defender,expectedPos,IsFreshNotice,district:true);
                if (row.Result is "Victory" or "Defeat")
                {
                    string expectedCat=row.Result=="Victory"?"BattleWon":"BattleLost";
                    if (afterNotes.Any(n=>IsFreshSameSiteConflict(n,expectedCat,expectedPos,expectedDef,expectedSiege,IsFreshNotice)))
                        hasContradictoryBanner=true;
                    var freshVerdicts=afterNotes.Where(n=>
                        IsFreshNotice(n) && n.Fields!=null &&
                        n.Category==expectedCat && n.DataType==expectedCat+"NotificationData" &&
                        n.Fields.GetValueOrDefault("OtherEmpireIndex")==expectedDef &&
                        n.Fields.GetValueOrDefault("IsAmbush")=="False").ToArray();
                    if (freshVerdicts.Length>0)
                    {
                        bool anyConflict=freshVerdicts.Any(n=>
                            n.Fields!.GetValueOrDefault("BattlePosition")!=expectedPos ||
                            n.Fields!.GetValueOrDefault("IsSiege")!=expectedSiege);
                        bool uniqueAtSite=freshVerdicts.Count(n=>
                            n.Fields!.GetValueOrDefault("BattlePosition")==expectedPos &&
                            n.Fields!.GetValueOrDefault("IsSiege")==expectedSiege)==1;
                        if (anyConflict || !uniqueAtSite)
                            hasContradictoryBanner=true;
                    }
                }
                if (!hasContradictoryBanner && row.Siege && (row.Result=="Victory" ||
                        row.Result=="Unconfirmed" && rawNote.Fields.GetValueOrDefault("AttackerResult")=="Victory") &&
                        afterNotes.Any(n=>
                            IsFreshNotice(n) && n.Fields!=null &&
                            n.Category=="CityOwnerChanged" && n.DataType=="CityOwnerChangedNotificationData" &&
                            n.Fields.GetValueOrDefault("NewEmpireIndex")==meText &&
                            n.Fields.GetValueOrDefault("TileIndex")!=tileText) &&
                        !afterNotes.Any(n=>
                            IsFreshNotice(n) && n.Fields!=null &&
                            n.Category=="CityOwnerChanged" && n.DataType=="CityOwnerChangedNotificationData" &&
                            n.Fields.GetValueOrDefault("NewEmpireIndex")==meText &&
                            n.Fields.GetValueOrDefault("TileIndex")==tileText))
                    hasContradictoryBanner=true;
                hasReceiptMatch=!hasContradictoryBanner;
            }
        }
        return (hasSiteBanner || hasCityCapture || hasReceiptMatch) ? row : null;
    }

    private static bool ClosedArmyResultContradicts(
        int me,int tile,ulong targetArmy,int defender,GameActionResultDto ticket,
        ParticipantAftermath receipt,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if (after.Military?.ActiveBattles?.Any(b=>b!=null &&
            (!string.IsNullOrEmpty(ticket.EngagementReceipt) && b.OwnEngagementReceipt==ticket.EngagementReceipt))==true)
            return true;
        var prevNotes=before.EventsAndNotifications?.RecentNotifications;
        var afterNotes=after.EventsAndNotifications?.RecentNotifications;
        if (prevNotes==null || afterNotes==null)return true;
        var rawNote=afterNotes.FirstOrDefault(n=>n!=null && n.NotificationId==receipt.Notification);
        if (rawNote?.Fields==null)return true;
        if (rawNote.Fields.TryGetValue("WasAmbush",out var ambush) && ambush!="False")return true;
        foreach (string defKey in new[]{"DefenderMainArmyGUID","DefenderArmyGUID","DefenderGUID"})
        {
            if (rawNote.Fields.TryGetValue(defKey,out var rawDef) &&
                ulong.TryParse(rawDef,NumberStyles.None,CultureInfo.InvariantCulture,out ulong defId) &&
                defId!=0 && defId!=targetArmy)
                return true;
        }
        int w=before.Meta.WorldWidth, h=before.Meta.WorldHeight;
        string? expectedPos=(tile>=0 && w>0 && h>0 && tile<(long)w*h) ? $"({tile%w},{tile/w}#{tile})" : null;
        if (expectedPos!=null && rawNote.Fields.TryGetValue("BattlePosition",out var rawPos) &&
            !string.IsNullOrEmpty(rawPos) && rawPos!=expectedPos)
            return true;
        if (tile>=0 && rawNote.Fields.TryGetValue("TileIndex",out var rawTile) &&
            int.TryParse(rawTile,NumberStyles.None,CultureInfo.InvariantCulture,out int noteTile) && noteTile!=tile)
            return true;
        bool IsFreshNotice(TurnNotificationDto n) =>
            n!=null && n.NotificationId>=0 && n.FirstSeenTurn==after.Meta.Turn && n.IsNewThisTurn &&
            (n.ObservedAtTurn??n.Turn)==after.Meta.Turn &&
            (n.ViewerEmpireIndex==null || n.ViewerEmpireIndex==me) &&
            n.Fields!=null &&
            !prevNotes.Any(p=>p!=null && p.NotificationId==n.NotificationId) &&
            afterNotes.Count(x=>x!=null && x.NotificationId==n.NotificationId)==1;
        if (receipt.Result=="Unconfirmed")
            return UnconfirmedEngagementConflict(after,receipt,rawNote,defender,expectedPos,IsFreshNotice,district:false);
        string? expectedCat=receipt.Result=="Victory"?"BattleWon":receipt.Result=="Defeat"?"BattleLost":null;
        string expectedDef=defender.ToString(CultureInfo.InvariantCulture);
        if (receipt.VerdictNotice is int verdictId)
        {
            var verdict=afterNotes.FirstOrDefault(n=>IsFreshNotice(n) && n.NotificationId==verdictId);
            if (verdict?.Fields==null || verdict.Fields.GetValueOrDefault("IsSiege")!="False" ||
                verdict.Fields.GetValueOrDefault("IsAmbush")!="False" ||
                verdict.Fields.GetValueOrDefault("OtherEmpireIndex")!=expectedDef)
                return true;
            if (expectedPos!=null && verdict.Fields.GetValueOrDefault("BattlePosition")!=expectedPos)
                return true;
        }
        else if (expectedCat!=null && expectedPos!=null)
        {
            if (afterNotes.Any(n=>IsFreshSameSiteConflict(n,expectedCat,expectedPos,expectedDef,"False",IsFreshNotice)))
                return true;
            var matching=afterNotes.Where(n=>IsFreshNotice(n) && n.Fields!=null &&
                n.Category==expectedCat && n.DataType==expectedCat+"NotificationData" &&
                n.Fields.GetValueOrDefault("OtherEmpireIndex")==expectedDef &&
                n.Fields.GetValueOrDefault("IsAmbush")=="False").ToArray();
            if (matching.Length>0)
            {
                bool hasExactSite=matching.Any(n=>n.Fields!.GetValueOrDefault("BattlePosition")==expectedPos &&
                    n.Fields!.GetValueOrDefault("IsSiege")=="False");
                if (!hasExactSite)return true;
            }
        }
        return false;
    }

    // Only reached after a unique dispatch receipt was matched. A raw group label
    // can contradict that match, never establish a winner or replace the receipt.
    private static bool UnconfirmedEngagementConflict(EmpireCompleteHumanView after,ParticipantAftermath row,
        TurnNotificationDto report,int defender,string? site,Func<TurnNotificationDto,bool> fresh,bool district)
    {
        var notes=after.EventsAndNotifications.RecentNotifications;
        string peer=defender.ToString(CultureInfo.InvariantCulture);
        string siege=row.Siege?"True":"False";
        string? category=report.Fields.GetValueOrDefault("AttackerResult") switch
        {
            "Victory"=>"BattleWon", "Defeat"=>"BattleLost", _=>null
        };
        int? linked=report.ParticipantVerdictNotificationId;
        if (linked is int id)
        {
            var banner=notes.FirstOrDefault(n=>fresh(n) && n.NotificationId==id);
            if (banner==null || row.Resolution=="None" || (district && category==null) ||
                (category!=null && banner.Category!=category) ||
                !BattleNoticeBinding.SameDelivery(banner,report,after.Meta.EmpireIndex,defender) ||
                !BattleNoticeBinding.Consistent(after.Meta,notes) ||
                banner.Fields.GetValueOrDefault("IsAmbush")!="False" ||
                site!=null && banner.Fields.GetValueOrDefault("BattlePosition")!=site)return true;
        }
        if (site==null)return false;
        int relevant=0,exact=0;
        foreach (var n in notes)
        {
            if (!fresh(n) || n.Category is not ("BattleWon" or "BattleLost") ||
                n.DataType!=n.Category+"NotificationData")continue;
            // A verified link to another battle removes an unrelated banner from this check.
            if (n.NotificationId!=linked && notes.Any(r=>r?.ParticipantVerdictNotificationId==n.NotificationId &&
                r.Fields!=null && ulong.TryParse(r.Fields.GetValueOrDefault("BattleGUID"),NumberStyles.None,
                    CultureInfo.InvariantCulture,out ulong other) && other!=row.Id) &&
                BattleNoticeBinding.Consistent(after.Meta,notes))continue;
            bool sameSite=n.Fields.GetValueOrDefault("BattlePosition")==site;
            bool samePeer=n.Fields.GetValueOrDefault("OtherEmpireIndex")==peer;
            bool sameSiege=n.Fields.GetValueOrDefault("IsSiege")==siege;
            bool ordinary=n.Fields.GetValueOrDefault("IsAmbush")=="False";
            if (sameSite && (!ordinary || !samePeer || !sameSiege))return true;
            if (n.Category!=category || !samePeer || !ordinary)continue;
            relevant++;
            if (sameSite && sameSiege)exact++;
        }
        return relevant>0 && (district ? relevant!=1 || exact!=1 : exact==0);
    }

    // Consistency check only: OrderExecutorCore writes OrderResponse and PostOrderResponse from the
    // same engine verdict, so agreement guards tampering/drift rather than two independent proofs.
    private static bool HasConsistentValidDispatch(GameActionResultDto ticket) =>
        ticket.OrderResponse=="Valid" && ticket.PostOrderResponse=="Valid";

    private static bool IsFreshSameSiteConflict(
        TurnNotificationDto n,string expectedCat,string expectedPos,string expectedDef,string expectedSiege,
        Func<TurnNotificationDto,bool> isFreshNotice) =>
        isFreshNotice(n) && n.Fields!=null &&
        n.Category==expectedCat && n.DataType==expectedCat+"NotificationData" &&
        n.Fields.GetValueOrDefault("BattlePosition")==expectedPos &&
        (n.Fields.GetValueOrDefault("IsAmbush")!="False" ||
         n.Fields.GetValueOrDefault("OtherEmpireIndex")!=expectedDef ||
         n.Fields.GetValueOrDefault("IsSiege")!=expectedSiege);

    // OrderResponse and PostOrderResponse both come from the submitted ticket.
    // The independent direct-entry and position checks describe the army's
    // current hex. Neither one verifies a route, a loan or battle membership.
    private static (OrderOutcomeKind Outcome, string Feedback) FormatReinforcementPendingFeedback(
        GameActionCommandDto cmd,GameActionResultDto ticket,EmpireCompleteHumanView after,
        BattleCompleteState battle,ArmyCompleteState? own,ulong armyId)
    {
        // The next-turn rejection summary has 180 characters including its
        // scope and the pending wrapper. Keep all snapshot detail on line two.
        const string pending="Join unconfirmed. Do not resubmit. ";
        if(string.IsNullOrWhiteSpace(cmd.ActionId) || cmd.ActionId!=ticket.ActionId || cmd.ActionType!=ticket.ActionType ||
           ticket.PostOrderResponseValue is not (null or 1) || HasEngineFailureFlags(ticket) || !string.IsNullOrEmpty(ticket.FailureCode))
            return (OrderOutcomeKind.PendingOrUnverified,pending+"Check the military panel.");

        string ticketText=ticket.PostOrderResponseValue!=1?"Ticket status unconfirmed.":
            cmd.ActionType=="goto_and_join_battle"?"Move reinforcement order accepted (Valid/Valid).":
            "Direct reinforcement order accepted (Valid/Valid).";
        string order="Unknown",position="Unknown";
        var m=after.Meta;
        int frame=m.SandboxFrame,me=m.EmpireIndex,width=m.WorldWidth;
        if(IdentifiedObservation(after) && m.IsAlive && m.Turn>0 && width>0 && me>=0 &&
           !battle.IsFinished && battle.ViewerTurn is {} turn && turn.EmpireIndex==me && turn.BattleState==battle.BattleState &&
           (turn.OwnContenderVerified==true && TacticalGuard.Participant(battle,me) ||
            TacticalGuard.AllyReinforcementCandidate(battle,me)) &&
           own!=null && own.OwnerEmpireIndex==me && own.TileIndex>=0 && own.TileIndex<(long)width*m.WorldHeight &&
           own.Column==own.TileIndex%width && own.Row==own.TileIndex/width &&
           battle.Reinforcements?.Where(r=>r?.ArmyGuid==armyId).Take(2).ToArray() is [var row] &&
           row.OwnCandidate && row.IsVisibleToViewer && row.EmpireIndex==me && row.TileIndex==own.TileIndex &&
           after.Map?.HexTilesIncluded==true && after.Map.ExploredHexTiles?.Where(h=>h!=null &&
               (h.TileIndex==own.TileIndex || h.Column==own.Column && h.Row==own.Row)).Take(2).ToArray() is [var cell] &&
           cell.TileIndex==own.TileIndex && cell.Column==own.Column && cell.Row==own.Row &&
           cell.VisibilityState=="LiveVisible" && (cell.VisibleArmyGuid==0 || cell.VisibleArmyGuid==armyId))
        {
            if(row.OrderCheckFrame==frame && row.CanJoinHere is bool direct && row.CanJoin==direct &&
               row.DirectJoinFailure==null)
                order=$"{direct}@F{frame}";
            if(row.PositionJoinCheckFrame==frame)
            {
                if(row.PositionJoinAllowed==true && row.PositionJoinFailure==null)
                    position=$"Allowed@F{frame}";
                else if(row.PositionJoinAllowed==false && BattleReinforcementDtoExtensions.PublicJoinRefusal(row.PositionJoinFailure) &&
                        ulong.TryParse(row.PositionJoinFailure.MaskHex.AsSpan(2),NumberStyles.AllowHexSpecifier,
                            CultureInfo.InvariantCulture,out var bits) &&
                        (bits & BattleReinforcementDtoExtensions.FailureFlagOccupiedPosition)==0)
                    position=$"Blocked:{row.PositionJoinFailure.Names[0]}@F{frame}";
            }
        }
        return (OrderOutcomeKind.PendingOrUnverified,pending+ticketText+
            $"\nThree checks are distinct: OrderCheck={order}, PositionCheck={position}, Joined=PendingOrUnverified. "+
            "The first two check direct entry at your army's current hex. No participation or third-party loan verified. Refresh the military panel.");
    }
}
