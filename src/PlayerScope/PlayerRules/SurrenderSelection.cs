#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // The negotiation is identified by the viewer, the exact counterparty and the active draft.
    // Demand IDs exposed in the panel are stable references, not offsets in the engine's term list.
    public sealed class SurrenderSelection : SurrenderBinding
    {
        public static SurrenderSelection Parse(IDictionary<string,string> p) => Parse<SurrenderSelection>(p);

        public static bool ConfirmedClaim(EmpireCompleteHumanView view,SurrenderDemandTermDto d)
        {
            if (d==null || !d.CurrentValidity.HasValue || d.DemandIndex<0 || string.IsNullOrWhiteSpace(d.GrievanceType))
                return false;
            if (!d.CurrentValidity.Value)return ReviewNumber.Signed(d.ConversionGainExact,d.ConversionGain).HasValue;
            if (d.DemandGainType=="Territory")return SocietyVisibility.Explored(view,d.TargetTerritoryIndex);
            if (d.DemandGainType=="Money")return SurrenderLedger.Amount(d).HasValue;
            return !string.IsNullOrWhiteSpace(d.DemandGainType);
        }

        public static bool Confirmed(EmpireCompleteHumanView view,SurrenderPropositionDto s)
        {
            if (s==null || s.IncludedTermsComplete==false)return false;
            if (DemandIdentity.ActiveList(view?.Meta) && (s.DemandTerms==null || s.DemandTerms.Any(t=>
                !DemandIdentity.ValidTerm(view.Meta,s,t,view.Diplomacy?.Demands))))return false;
            if (s.IncludedTermsComplete==null)
                return Version.TryParse(view?.Meta?.BridgeVersion,out var version) && version<new Version(0,6,17);
            if (s.MoneyRetributionIncluded && (s.MoneyRetributionCount is not >=0 ||
                !SurrenderLedger.Read(s).Reparations.HasValue))return false;
            if (s.DemandTerms==null || s.TerritoryTerms==null || s.IncludedTerritoryIndices==null ||
                s.DemandTerms.Any(x=>x==null) || s.TerritoryTerms.Any(x=>x==null))return false;
            var lands=s.TerritoryTerms.Where(t=>t.Included).Select(t=>t.TerritoryIndex).OrderBy(id=>id).ToArray();
            return lands.Distinct().Count()==lands.Length && lands.All(id=>SocietyVisibility.Explored(view,id)) &&
                lands.SequenceEqual(s.IncludedTerritoryIndices.OrderBy(id=>id)) &&
                s.DemandTerms.Where(d=>d.Included).All(d=>ConfirmedClaim(view,d) &&
                    s.DemandTerms.Count(t=>t.DemandIndex==d.DemandIndex)==1);
        }

        public bool TermsMatch(SurrenderPropositionDto s) => s!=null &&
            (!Submission.HasValue || s.SubmissionIncluded==Submission.Value) &&
            Lands.All(pair=>s.TerritoryTerms.Count(t=>t.TerritoryIndex==pair.Key && t.Included==pair.Value)==1) &&
            Demands.All(pair=>s.DemandTerms.Count(t=>t.DemandIndex==pair.Key && t.Included==pair.Value && (!pair.Value || (t.CurrentValidity ?? t.IsObsolete==false)))==1);

        // The engine calls the vassalization term "Submission". It is a
        // different control from submitting the entire agreement.
        public static string VassalizationReading(SurrenderPropositionDto draft)
        {
            var flags=draft?.SubmissionFailureFlags;
            if (string.IsNullOrWhiteSpace(flags))return "Vassalization flags unavailable.";
            return $"Vassalization flags={flags}.";
        }

        public string Check(EmpireCompleteHumanView view)
        {
            const string unavailable="Check the current diplomacy panel and choose the correct side and operation.";
            int me=view.Meta.EmpireIndex;
            if (me<0 || Other==me || !DiplomaticViewerRules.KnowsMajor(view.Meta,Other)) return unavailable;
            var rel=view.Diplomacy.MajorRelations.FirstOrDefault(r=>r.OtherEmpireIndex==Other);
            if (rel==null || rel.Conflict?.SurrenderSlotsRead==false)return unavailable;
            if (rel.WarScoreStatus=="Linked" || rel.DiplomaticState=="VassalToExternal")
                return $"E{Other} is in a linked conflict. This pair cannot settle a separate war. Inspect the direct belligerents.";
            string stale=$"No current surrender control for E{Other} on your side. A previous draft can expire during simultaneous play. "+
                $"Recheck view_panel(tab=\"diplomacy\",targetId=\"{Other}\"). Do not repeat the request until a new action appears.";

            var draft=Current(view);
            if (draft==null && view.Diplomacy.SurrenderPropositions.Any(x=>x!=null &&
                (x.WinnerEmpireIndex==me && x.LoserEmpireIndex==Other ||
                 x.LoserEmpireIndex==me && x.WinnerEmpireIndex==Other)))
            {
                int pairCount = view.Diplomacy.SurrenderPropositions.Count(x => x != null &&
                    DiplomaticViewerRules.CanReadSurrender(me, x.WinnerEmpireIndex, x.LoserEmpireIndex, x.EmpireToFill, x.Status) &&
                    ((x.WinnerEmpireIndex == me && x.LoserEmpireIndex == Other) ||
                     (x.LoserEmpireIndex == me && x.WinnerEmpireIndex == Other)));
                return pairCount > 1
                    ? $"Multiple ({pairCount}) simultaneous surrender slots exist for E{Other}; `{Op}` does not uniquely identify one active slot. Inspect `view_panel(tab=\"diplomacy\",targetId=\"{Other}\")`."
                    : stale;
            }
            bool Offered(string name)=>rel.AvailableActions.Any(a=>a.Action==name && a.IsAvailable && a.CanAfford);
            if (Op=="allow_ally")
                return draft==null && rel.IsAtWar==true && Offered("AllowToForceOtherToSurrenderToAlly") ? null : unavailable;
            if (draft!=null && (Op=="accept" || Submit) && !Confirmed(view,draft))
                return "Some included terms cannot be verified for this seat. Do not submit or accept until the full agreement is visible.";
            if (!Configuring)
            {
                if (draft==null) return stale;
                if (Op=="cancel")return draft.EmpireToFill==me && IsDraft(draft) && draft.ReceivesEdits!=false &&
                    Offered("CancelSurrenderProposition")?null:"Only an open draft you can edit with an active cancellation option can be cancelled.";
                return ReplyEmpire(draft)==me &&
                    Offered(Op=="accept"?"AcceptSurrender":"RefuseSurrender")?null:unavailable;
            }
            if (rel.IsAtWar!=true || rel.WarScoreStatus=="Transition")return unavailable;
            if (draft==null)
            {
                string start=Force?"AllowToForceOtherToSurrender":"StartToFillSurrenderProposition";
                if (!Offered(start))return stale;
                if (Edits && Submit)
                    return "No open draft yet. First open your own terms with submit=false and no edits (omit vassalize/territories/demands), then inspect the draft before editing or submitting.";
                if (Edits)
                    return "No open draft yet. First open your own terms with submit=false and no edits (omit vassalize/territories/demands), then inspect the draft and apply one edit at a time.";
                if (Submit)
                    return "No open draft yet. First open your own terms with submit=false, then inspect the draft and submit separately.";
                return null;
            }
            if (!OwnDraft(me,draft))
            {
                if (ReplyEmpire(draft) is not int actor)return stale;
                return actor==me ? $"E{Other} has sent terms. Inspect this offer and choose an available reply." :
                    $"Terms have been sent to E{Other}. Await a decision before editing.";
            }
            if (!ClaimChoiceMatches(view,draft))
                return "Copy the entire demand ID from this draft, including a D prefix for an incoming claim.";
            if (draft.ReceivesEdits==false)
                return "The engine currently routes edits to your other draft with this empire. Inspect the active terms.";
            if (EditCount>1)return "Choose one term, then inspect the updated draft before the next edit.";
            if (Edits && Submit)return "Edit first, read the changed draft, then submit separately without edits.";
            if (Submit && !Offered(Force?"DeclareSurrender":"ProposeToSurrender"))
            {
                var t=rel.AvailableActions.FirstOrDefault(a=>a.Action==(Force?"DeclareSurrender":"ProposeToSurrender"));
                if (t?.FailureFlags?.Contains("NotEnoughWarScore")==true)
                    return "NotEnoughWarScore. Review the cost of included terms. Remove optional terms with submit=false before sending.";
                if (t?.FailureFlags?.Contains("BetterPropositionPossible")==true)
                {
                    string detail = SurrenderWarScoreMath.TryComputeClientEstimateTotals(draft, out decimal total, out decimal rem) &&
                        draft.WinnerWarScoreExact.HasValue
                        ? FormattableString.Invariant($" [ClientEstimate: score {draft.WinnerWarScoreExact.Value:G29} - included {total:G29} = {rem:G29} unused]")
                        : "";
                    return "BetterPropositionPossible" + detail + ". Add demands, eligible territories, or vassalize=true (submit=false) and recheck native availability before submitting.";
                }
                return unavailable;
            }
            if (Demands.Count!=0 && draft.MustIncludeDemands==true)
                return "MustIncludeDemands. The game requires all demands in this draft. Individual demand switches are disabled.";
            if (Demands.Count!=0 && draft.Status=="None" && !draft.MustIncludeDemands.HasValue)
                return "This seat has no current reading for the demand switches. Reopen the draft.";
            if (draft.Status=="None" && Demands.Any(x=>draft.DemandTerms.Count(t=>t.DemandIndex==x.Key &&
                (!x.Value && t.Included || t.CurrentValidity==true) && !string.IsNullOrEmpty(t.GrievanceType))!=1))return unavailable;
            if (draft.IncludedTermsComplete.HasValue && (Lands.Any(x=>!SocietyVisibility.Explored(view,x.Key)) ||
                Demands.Any(x=>x.Value && !draft.DemandTerms.Exists(d=>d.DemandIndex==x.Key && ConfirmedClaim(view,d)))))return unavailable;
            if (Submission==true && !draft.SubmissionIncluded && draft.SubmissionFailureFlags!="None")
                return "Cannot add the vassalize=true term. "+VassalizationReading(draft)+
                    " No change was sent. Review your draft before editing or submitting.";
            if (Lands.Any(x=>x.Value && draft.TerritoryTerms.Any(t=>t.TerritoryIndex==x.Key && !t.Included &&
                t.FailureFlags!="None") && !Lands.Any(y=>!y.Value) && Submission!=false))
                return "Select an eligible territory or remove a conflicting term first.";
            if (Lands.Any(x=>draft.TerritoryTerms.Count(t=>t.TerritoryIndex==x.Key)!=1) ||
                Demands.Any(x=>draft.DemandTerms.Count(t=>t.DemandIndex==x.Key && (!x.Value && t.Included || (t.CurrentValidity ?? t.IsObsolete==false)))!=1))
                return "Only uniquely listed territory and demand IDs from your own current draft may be changed.";
            return null;
        }
    }
}
