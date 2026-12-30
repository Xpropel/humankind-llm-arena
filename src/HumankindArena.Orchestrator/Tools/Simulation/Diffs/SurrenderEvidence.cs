using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static (OrderOutcomeKind Outcome,string Feedback)? SurrenderEvidence(int me,GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if (cmd.ActionType!="configure_surrender_terms" || !PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion))
            return null;
        if (IsTimeoutResult(ticket))
            return (OrderOutcomeKind.PendingOrUnverified,FormatTimeoutPending(cmd,ticket));
        var q=SurrenderSelection.Parse(cmd.Parameters);
        string? checkErr=q?.Check(before);
        if (q==null || checkErr!=null || !ticket.Succeeded)
        {
            string reasonPart=string.IsNullOrEmpty(checkErr)?string.Empty:" "+checkErr;
            var rejectedDraft=q?.Current(before);
            string rejBal=rejectedDraft!=null && DiplomaticViewerRules.CanReadSurrender(me,rejectedDraft.WinnerEmpireIndex,rejectedDraft.LoserEmpireIndex,rejectedDraft.EmpireToFill,rejectedDraft.Status)
                ? SurrenderBalance.FormatBalanceEcho(rejectedDraft)
                : string.Empty;
            var rel=q!=null && DiplomaticViewerRules.KnowsMajor(before.Meta,q.Other)?before.Diplomacy?.MajorRelations?.FirstOrDefault(r=>r!=null && r.OtherEmpireIndex==q.Other):null;
            string actionName=q?.Force==true?"DeclareSurrender":"ProposeToSurrender";
            string? actFlags=q!=null && q.Configuring && q.Submit?rel?.AvailableActions?.FirstOrDefault(a=>a!=null && a.Action==actionName)?.FailureFlags:null;
            string flagPart=!string.IsNullOrWhiteSpace(actFlags) && actFlags!="None"?$" FailureFlags={actFlags}.":string.Empty;
            string balPart=rejBal.Length>0?" "+rejBal+".":string.Empty;
            return (OrderOutcomeKind.Failed,"The selected surrender action was rejected."+reasonPart+flagPart+balPart+" Inspect your diplomacy panel.");
        }
        int peer=q.Other;
        var wait=(OrderOutcomeKind.PendingOrUnverified,
            $"No matching outcome verified with E{peer}. Reopen this negotiation before retrying.");
        if (before.Meta.SandboxFrame>=after.Meta.SandboxFrame || before.UnavailableSections.Count>0 ||
            after.UnavailableSections.Count>0 || IsTimeoutResult(ticket) || !ticket.Succeeded)return wait;
        if ((DemandIdentity.ActiveList(before.Meta) || DemandIdentity.ActiveList(after.Meta)) &&
            (string.IsNullOrWhiteSpace(before.Meta.GameId) || string.IsNullOrWhiteSpace(before.Meta.LoadId) ||
             before.Meta.EmpireIndex!=me || before.Meta.BridgeVersion!=after.Meta.BridgeVersion ||
             !PlayerViewBoundary.SameFrameScope(before,after) ||
             !DemandIdentity.Scoped(before) || !DemandIdentity.Scoped(after)))return wait;
        if (q.Op=="allow_ally")return (OrderOutcomeKind.PendingOrUnverified,
            $"AllowToForceOtherToSurrenderToAlly requested (request-only; recipient's private editor is outside your view). Native action targets E{peer} directly (no third-party ally/vassal parameter; opens ForcedOtherToSurrenderProposition on E{peer} with Winner=E{peer}, Loser=YOU, does not grant an editor to a third-party vassal/ally, and does not add vassal-held captures to your WarScore).");
        var draft=q.Current(before);
        var next=q.Current(after);
        var old=before.Diplomacy.MajorRelations.FirstOrDefault(r=>r.OtherEmpireIndex==peer);
        var now=after.Diplomacy.MajorRelations.FirstOrDefault(r=>r.OtherEmpireIndex==peer);
        if (old==null || now==null || before.Diplomacy.MajorRelations.Count(r=>r.OtherEmpireIndex==peer)!=1 ||
            after.Diplomacy.MajorRelations.Count(r=>r.OtherEmpireIndex==peer)!=1)return wait;
        bool scoped=old.Conflict!=null || now.Conflict!=null;
        if (scoped && (!DiplomaticViewerRules.ConflictVisible(before.Meta,old) ||
            !DiplomaticViewerRules.ConflictVisible(after.Meta,now) ||
            old.Conflict?.SurrenderSlotsRead!=true || now.IsAtWar==true &&
              (now.Conflict?.SurrenderSlotsRead!=true || old.WarStartingTurn!=now.WarStartingTurn ||
               old.WarInitiatorEmpireIndex!=now.WarInitiatorEmpireIndex)))return wait;
        string expected=
            q.Submission.HasValue?"OrderChangeSurrenderSubmissionState":
            q.Lands.Count==1?"OrderChangeSurrenderTerritoryState":
            q.Demands.Count==1?"OrderChangeSurrenderDemandState":"OrderDiplomaticAction";
        if ((scoped || !string.IsNullOrEmpty(ticket.OrderType)) && ticket.OrderType!=expected ||
            draft!=null && cmd.Parameters.GetValueOrDefault("review")!=SurrenderSelection.Review(draft))return wait;
        bool concluded=old.IsAtWar==true && now.IsAtWar==false && now.DiplomaticState!=old.DiplomaticState &&
            !string.IsNullOrWhiteSpace(now.DiplomaticState) && now.DiplomaticState!="Unknown";
        if (q.Configuring && !q.Submit)
        {
            if (!q.OwnDraft(me,next) || !q.TermsMatch(next) || now.IsAtWar!=true ||
                scoped && ((!SurrenderBinding.IsPrivateOffer(next) && !(next.PoolAllocationIndex>=0)) || next.ReceivesEdits!=true)) return wait;
            if (draft!=null && (!q.Edits || !SurrenderBinding.SameOffer(draft,next) ||
                draft.EditorSlot!=next.EditorSlot || q.TermsMatch(draft)))return wait;
            string draftBalance=SurrenderBalance.FormatBalanceEcho(next);
            string draftBalPart=draftBalance.Length>0?" "+draftBalance+".":string.Empty;
            return (OrderOutcomeKind.Applied,$"Draft only with E{peer}. Winner E{next.WinnerEmpireIndex}, loser E{next.LoserEmpireIndex}. "+
                $"Score={DiplomacyNumbers.Amount(next.WinnerWarScoreExact,next.WinnerWarScore,true)}, territories cost={DiplomacyNumbers.Amount(next.IncludedTerritoriesCostExact,next.IncludedTerritoriesCost)}, demands cost={DiplomacyNumbers.Amount(next.IncludedDemandCostExact,next.IncludedDemandCost)}, "+
                $"reparations={next.MoneyRetributionIncluded} (read-only), vassalize={next.SubmissionIncluded}.{SurrenderTerritoryNote(me,q,cmd,ticket,before,after,draft,next)}{draftBalPart} "+
                SurrenderBalance.DraftStatus(after,next)+" "+SurrenderBalance.Explain(next,me,after.Economy.MoneyStock,after.Economy.MoneyStockExact)+
                $" Review view_panel(tab=\"diplomacy\",targetId=\"{peer}\").");
        }
        if (draft==null)return wait;
        if (q.Configuring && q.Submit && next?.Status=="Proposed" && q.Force==next.IsForced &&
            SurrenderSelection.Confirmed(after,next) &&
            next.WinnerEmpireIndex==draft.WinnerEmpireIndex && next.LoserEmpireIndex==draft.LoserEmpireIndex &&
            next.ProposedAtTurn==after.Meta.Turn && SurrenderBinding.SameOffer(draft,next) &&
            next.MoneyRetributionIncluded==draft.MoneyRetributionIncluded &&
            next.MoneyRetributionCount==draft.MoneyRetributionCount && next.MoneyRetributionGainPer==draft.MoneyRetributionGainPer &&
            next.MoneyRetributionGainPerExact==draft.MoneyRetributionGainPerExact &&
            next.MoneyRetributionWarCostPer==draft.MoneyRetributionWarCostPer &&
            next.MoneyRetributionWarCostPerExact==draft.MoneyRetributionWarCostPerExact &&
            next.SubmissionIncluded==draft.SubmissionIncluded &&
            next.SubmissionWarCostExact==draft.SubmissionWarCostExact && next.SubmissionWarCost==draft.SubmissionWarCost &&
            next.IncludedDemandCostExact==draft.IncludedDemandCostExact && next.IncludedDemandCost==draft.IncludedDemandCost &&
            next.IncludedTerritoriesCostExact==draft.IncludedTerritoriesCostExact && next.IncludedTerritoriesCost==draft.IncludedTerritoriesCost &&
            next.TerritoryTerms.Where(t=>t.Included).OrderBy(t=>t.TerritoryIndex)
                .Select(t=>(t.TerritoryIndex,t.WarCostExact,t.WarCost)).SequenceEqual(
                draft.TerritoryTerms.Where(t=>t.Included).OrderBy(t=>t.TerritoryIndex)
                .Select(t=>(t.TerritoryIndex,t.WarCostExact,t.WarCost))) &&
            next.IncludedTerritoryIndices.Order().SequenceEqual(draft.IncludedTerritoryIndices.Order()) &&
            next.DemandTerms.Where(x=>x.Included).OrderBy(x=>x.DemandIndex)
                .Select(x=>(x.DemandIndex,x.IncomingReference,x.DemandGainType,x.GrievanceType,x.IsObsolete,x.MoneyGainedForObsolescence,x.WarCostPerGrievance,x.WarCostPerGrievanceExact,x.ClaimCreated,x.NumberOfGrievances,x.CurrentStatus,x.CurrentValidity,x.MoneyPerGrievance,x.MoneyPerGrievanceExact,x.MoneyAmount,x.TargetTerritoryIndex,x.TargetGainParamName,x.ConversionGain,x.ConversionGainExact)).SequenceEqual(
            draft.DemandTerms.Where(x=>x.Included).OrderBy(x=>x.DemandIndex)
                .Select(x=>(x.DemandIndex,x.IncomingReference,x.DemandGainType,x.GrievanceType,x.IsObsolete,x.MoneyGainedForObsolescence,x.WarCostPerGrievance,x.WarCostPerGrievanceExact,x.ClaimCreated,x.NumberOfGrievances,x.CurrentStatus,x.CurrentValidity,x.MoneyPerGrievance,x.MoneyPerGrievanceExact,x.MoneyAmount,x.TargetTerritoryIndex,x.TargetGainParamName,x.ConversionGain,x.ConversionGainExact))))
            return (OrderOutcomeKind.Applied,$"Your {(q.Force?"winner-side":"voluntary")} surrender proposal was sent to E{peer}. Await their decision. War continues until settlement.");
        bool selectedGone=!after.Diplomacy.SurrenderPropositions.Any(p=>SurrenderBinding.SameOffer(p,draft));
        if (q.Op=="cancel" && draft.EditorSlot=="CurrentSurrenderToOtherProposition" &&
            ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) &&
            before.Diplomacy.SurrenderPropositions.Any(x=>x.EditorSlot=="ForcedOtherToSurrenderProposition" &&
                x.WinnerEmpireIndex==me && x.LoserEmpireIndex==peer))
        {
            if (!selectedGone || !TransferredDraftFocus(cmd,ticket,before,after,old,now,draft,peer))
                return (OrderOutcomeKind.PendingOrUnverified,$"Cancellation with E{peer} unconfirmed. "+
                    "Check the current drafts and active editor. Do not repeat the cancellation automatically.");
            return (OrderOutcomeKind.Applied,$"Your unsent voluntary draft with E{peer} was canceled. "+
                "The existing forced draft now receives edits. War continues. Check the available controls.");
        }
        if (q.Op is "cancel" or "refuse" && selectedGone && now.IsAtWar==true && (next==null ||
            scoped && SurrenderBinding.IsDraft(next)!=SurrenderBinding.IsDraft(draft)))
        {
            if (q.Op=="cancel" && scoped && next==null && draft.Status=="None" && draft.ProposedAtTurn==null &&
                draft.IsForced==null && draft.EditorSlot=="CurrentSurrenderToOtherProposition" &&
                draft.EmpireToFill==me && draft.ReceivesEdits==true && draft.WinnerEmpireIndex==peer &&
                draft.LoserEmpireIndex==me && old.IsAtWar==true && SurrenderBinding.IsPrivateOffer(draft) &&
                !after.Diplomacy.SurrenderPropositions.Any(x=>x!=null &&
                    (x.WinnerEmpireIndex==peer && x.LoserEmpireIndex==me ||
                     x.WinnerEmpireIndex==me && x.LoserEmpireIndex==peer)))
                return (OrderOutcomeKind.Applied,$"Your unsent surrender draft with E{peer} was canceled. No terms were sent by this action. War continues.");
            return (OrderOutcomeKind.Applied,$"Negotiation with E{peer} closed after {q.Op}. War continues.");
        }
        if ((q.Op=="accept" || (q.Op is "force" or "propose") && q.Submit) && concluded && next==null && selectedGone)
        {
            string occupation=HumankindArena.CliHost.OccupationReading.Status(after);
            string counts=after.Economy.CityCounts?.CityCount is decimal count?$" Controlled cities excluding captures={count:0.###}.":"";
            return (OrderOutcomeKind.Applied,$"War with E{peer} ended. Current state {now!.DiplomaticState}. "+
                $"Observed own Money {TreasuryReading.Stock(BalanceReading.Money(before.Economy))} → {TreasuryReading.Stock(BalanceReading.Money(after.Economy))} including concurrent changes."+
                counts+" "+occupation+" Check current ownership and other active wars.");
        }
        return wait;
    }
}
