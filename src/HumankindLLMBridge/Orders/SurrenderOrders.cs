using System;
using System.Collections.Generic;
using System.Linq;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static GameActionResultDto ExecuteConfigureSurrenderTerms(int me,int turn,string actionId,
            string type,Dictionary<string,string> p)
        {
            var selection=SurrenderBinding.ParsePlayerInput<SurrenderBinding>(p);
            GameActionResultDto Reject(string reason)=>Fail(actionId,type,reason);
            const string refresh="Terms unavailable or changed. Reopen your diplomacy panel. No agreement was submitted.";
            const string demandsLocked="Cannot deselect or toggle demand: MustIncludeDemands is active (WinnerWarScore >= OverallDemandCost locks demands; adjust territories/submission instead).";
            if (selection==null) return Reject(refresh);
            int other=selection.Other;
            var view=SnapshotSyncHook.GetEmpireHumanView(me,true,true);
            if (view==null || view.Meta.EmpireIndex!=me || view.Meta.Turn!=turn || me==other ||
                !DiplomaticViewerRules.KnowsMajor(view.Meta,other) || selection.EditCount>1 || selection.Submit && selection.Edits) return Reject(refresh);
            var existing=selection.Current(view);
            if (existing==null && (selection.Submit || selection.Edits || !selection.Configuring && selection.Op!="allow_ally") ||
                existing!=null && (selection.Op=="allow_ally" || selection.Op=="cancel" && existing.ReceivesEdits!=true ||
                (selection.Op=="accept" || selection.Op=="refuse") && SurrenderBinding.ReplyEmpire(existing)!=me ||
                (selection.Op=="accept" || selection.Submit) && existing.IncludedTermsComplete!=true))return Reject(refresh);
            string checkedTerms=SurrenderBinding.Review(existing);
            if (existing==null?p.ContainsKey("review"):!p.TryGetValue("review",out var observed) ||
                observed!=checkedTerms)return Reject(refresh);
            var load=view.Meta.LoadId;
            string scope=SnapshotSyncHook.CacheKey;
            bool InScope()=>AISnapshots.Game?.Turn==turn && SnapshotSyncHook.MatchesLoad(load);

            // Tie each change to the same editor and offer. The UI supplies the position in
            // IncludedDemands to the order, never the diplomatic demand pool ID itself.
            if (existing!=null && (!SurrenderBinding.IsPrivateOffer(existing) ||
                !selection.ClaimChoiceMatches(view,existing)))return Reject(refresh);
            bool Current(OrderChangeSurrenderDemandState toggle=null,int? demandId=null)
            {
                if (!InScope())return false;
                if (!DiplomacyL1Access.TryTerms(me,other,out var rows))return CheckUnavailable();
                if (existing==null) return rows.Count==0;
                var selected=rows.Where(r=>existing.OfferReference==SurrenderBinding.OfferKey(scope,me,turn,
                    r.Row.WinnerEmpire,r.Row.LoserEmpire,r.Row.PoolAllocationIndex)).Take(2).ToArray();
                if (selected.Length!=1)return false;
                var entry=selected[0];
                var raw=entry.Row;
                if (raw.WinnerEmpire!=existing.WinnerEmpireIndex || raw.LoserEmpire!=existing.LoserEmpireIndex ||
                    raw.EmpireToFill!=existing.EmpireToFill) return false;
                var displayed=new Dictionary<int,int>();
                var latest=DiplomacyL1Access.ProjectTerms(view,raw,entry.Slot,entry.Receives,scope,displayed);
                if (latest==null)return CheckUnavailable();
                if (SurrenderBinding.Review(latest)!=checkedTerms)
                {
                    if (insideOrderCheck)checkIssue="ReviewedTermsChanged";
                    return false;
                }
                if (!SurrenderBinding.IsDraft(existing))return raw.CurrentPropositionStatus.ToString()==existing.Status &&
                    raw.IsSurrenderForced==existing.IsForced && raw.ProposedAtTurn==existing.ProposedAtTurn;
                if (entry.Receives!=true || raw.CurrentPropositionStatus!=TreatyStatus.None || raw.EmpireToFill!=me)return false;
                if (toggle==null)return !demandId.HasValue;
                int? pos=SurrenderBinding.DemandPosition(raw.IncludedDemands,demandId,
                    t=>displayed.TryGetValue(t.DemandIndex,out var selector)?selector:-1);
                if (!pos.HasValue || latest.MustIncludeDemands!=false ||
                    latest.DemandTerms.Count(x=>x.DemandIndex==demandId && x.ClaimCreated>=0)!=1)
                {
                    if (insideOrderCheck && latest.MustIncludeDemands==true)
                        checkIssue="MustIncludeDemandsLocked";
                    return false;
                }
                toggle.SurrenderDemandIndex=pos.Value;
                return true;
            }

            GameActionResultDto Send(Order order,int? demand=null) =>
                PostAndWaitOrder(me,actionId,type,order,stillCurrent:()=>SocietyCurrent(me,turn,
                    _=>Current(order as OrderChangeSurrenderDemandState,demand)));
            GameActionResultDto Talk(DiplomaticAction action) =>
                PostAndWaitOrder(me,actionId,type,new OrderDiplomaticAction {OtherEmpireIndex=other,DiplomaticAction=action},
                    stillCurrent:()=>SocietyCurrent(me,turn,_=>Current() && CurrentEmbassyLocked(me,other,turn,scope,action,p)));
            switch(selection.Op)
            {
                case "allow_ally":return Talk(DiplomaticAction.AllowToForceOtherToSurrenderToAlly);
                case "accept":return Talk(DiplomaticAction.AcceptSurrender);
                case "refuse":return Talk(DiplomaticAction.RefuseSurrender);
                case "cancel":return Talk(DiplomaticAction.CancelSurrenderProposition);
            }
            if (existing==null)
                return Talk(selection.Force?DiplomaticAction.AllowToForceOtherToSurrender:DiplomaticAction.StartToFillSurrenderProposition);
            if (!selection.OwnDraft(me,existing))return Reject(refresh);
            if (selection.Submit)
            {
                if (selection.Edits || !p.TryGetValue("review",out var review) ||
                    review!=SurrenderBinding.Review(existing))return Reject(refresh);
                var submitResult = Talk(selection.Force?DiplomaticAction.DeclareSurrender:DiplomaticAction.ProposeToSurrender);
                return AppendWarScoreRejectionDetail(submitResult, existing);
            }

            if (selection.EditCount!=1)return Reject("Select one term in the reviewed draft.");
            // IL/UI parity note: OrderChangeSurrenderMoneyState (186) exists in native DepartmentOfForeignAffairs
            // (ProcessOrderChangeSurrenderMoneyState -> DiplomaticAncillary.ChangeMoneyIncluded), but stays
            // intentionally read-only/unwired (RouteProofMatrix NoUiInternalOrAi) until a real UI toggle is
            // proven in Assembly-CSharp. Do not wire reparations toggling without UI-parity proof.
            if (selection.Submission.HasValue)
                return Send(new OrderChangeSurrenderSubmissionState{OtherEmpireIndex=other,Included=selection.Submission.Value});
            if (selection.Lands.Count==1)
            {
                var land=selection.Lands.Single();
                if (!SocietyVisibility.Explored(view,land.Key) ||
                    existing.TerritoryTerms.Count(x=>x.TerritoryIndex==land.Key)!=1)return Reject(refresh);
                return Send(new OrderChangeSurrenderTerritoryState{OtherEmpireIndex=other,
                    TerritoryIndex=land.Key,Included=land.Value});
            }
            // The human demand toggle uses MustIncludeDemands even at the
            // equality boundary where the order validator alone would allow it.
            if (existing.MustIncludeDemands==true)return Reject(demandsLocked);
            if (existing.MustIncludeDemands!=false)return Reject(refresh);
            var demand=selection.Demands.Single();
            var term=existing.DemandTerms.SingleOrDefault(x=>x.DemandIndex==demand.Key);
            if (term==null || term.ClaimCreated<0 || !Enum.TryParse(term.GrievanceType,out DiplomaticGrievanceType grievance) ||
                grievance.ToString()!=term.GrievanceType || !Enum.IsDefined(typeof(DiplomaticGrievanceType),grievance) ||
                grievance==DiplomaticGrievanceType.None || grievance==DiplomaticGrievanceType.Count)return Reject(refresh);
            return Send(new OrderChangeSurrenderDemandState { OtherEmpireIndex=other,
                GrievanceType=grievance, Included=demand.Value },demand.Key);
        }

        private static GameActionResultDto AppendWarScoreRejectionDetail(
            GameActionResultDto result,
            SurrenderPropositionDto existing)
        {
            if (result == null || result.Succeeded || result.EngineFailureFlags == null || existing == null ||
                existing.IncludedTermsComplete != true ||
                !SurrenderWarScoreMath.TryComputeClientEstimateTotals(existing, out decimal estCost, out decimal estRemaining))
                return result;

            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string score = existing.WinnerWarScoreExact.Value.ToString(inv);
            string cost = estCost.ToString(inv);
            string remaining = estRemaining.ToString(inv);
            string note = null;
            if (result.EngineFailureFlags.Contains("NotEnoughWarScore"))
            {
                note = "NotEnoughWarScore: included cost " + cost + " vs WinnerWarScore " + score +
                    " (unused " + remaining +
                    ") [ClientEstimate; native EngineFailureFlags authoritative]; remove eligible territories/submission (or unlocked demands).";
            }
            else if (result.EngineFailureFlags.Contains("BetterPropositionPossible"))
            {
                note = "BetterPropositionPossible: WinnerWarScore " + score + ", included cost " + cost +
                    ", unused " + remaining +
                    " [ClientEstimate; native EngineFailureFlags authoritative]; add eligible territories/demands/submission.";
            }
            if (note != null)
                result.Message = string.IsNullOrEmpty(result.Message) ? note : result.Message + " " + note;
            return result;
        }
    }
}
