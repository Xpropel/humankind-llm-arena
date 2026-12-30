#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>
    /// Join diplomacy to information already disclosed to the same player in this snapshot.
    /// No per-process cache, spectator data or fallback to another empire's snapshot.
    /// </summary>
    public static partial class DiplomaticViewerRules
    {
        public static decimal? SigningMoneyExact(int me,MajorDiplomaticRelationDto relation,string action)
        {
            if (relation==null)return null;
            decimal? Cost(int from,int signer,string status,float? price,decimal? exact)
            {
                if (signer!=me || !IsBilateralProposal(me,relation.OtherEmpireIndex,from,signer))return null;
                if (status=="Proposed")return 0m;
                if (status!="Countered")return null;
                return ReviewNumber.Charge(exact,price);
            }
            var a=relation.PendingAgreementProposition;
            if (action=="SignAgreement" && a!=null)
                return Cost(a.InitiatorEmpireIndex,a.SignerEmpireIndex,a.Status,a.Bribe,a.BribeExact);
            if (action=="SignTreaty" && relation.PendingTreatyPropositions?.Count==1)
            {
                var t=relation.PendingTreatyPropositions[0];
                if (t!=null)return Cost(t.InitiatorEmpireIndex,t.SignerEmpireIndex,t.PropositionStatus,t.Bribe,t.BribeExact);
            }
            return null;
        }

        /// <summary>@native-sentinel Legacy float wrapper returning -1f when exact nullable value is unknown; prefer SigningMoneyExact.</summary>
        [NativeSentinel("Legacy float wrapper returning -1f when exact nullable decimal? value is unknown; prefer SigningMoneyExact.")]
        public static float SigningMoneyCost(int me,MajorDiplomaticRelationDto relation,string action) =>
            (float?)SigningMoneyExact(me,relation,action) ?? -1f;

        public static decimal? DemandWarScoreCostExact(TurnMetaAndVictoryState meta, DemandDto demand,
            List<SurrenderPropositionDto> offers)
        {
            if (demand == null || demand.Index < 0 || demand.GrievanceCount < 0 || offers == null ||
                string.IsNullOrEmpty(demand.TargetGainType) ||
                !CanReadDemand(meta, demand.InitiatorEmpireIndex, demand.InitiatorEmpireIndex, demand.TargetEmpireIndex))
                return null;

            bool current=Version.TryParse(meta.BridgeVersion,out var protocol) && protocol>=new Version(0,6,18);
            if (current && (demand.Status!="Valid" || demand.GrievanceCount<=0 || demand.TurnCreated>meta.Turn))return null;
            decimal? result=null;
            foreach (var offer in offers)
            {
                if (offer == null || offer.WinnerEmpireIndex != demand.InitiatorEmpireIndex ||
                    offer.LoserEmpireIndex != demand.TargetEmpireIndex || offer.DemandTerms == null ||
                    !CanReadSurrender(meta.EmpireIndex, offer.WinnerEmpireIndex, offer.LoserEmpireIndex, offer.EmpireToFill, offer.Status) ||
                    (!SurrenderSelection.IsDraft(offer) && offer.ProposedAtTurn >= 0 && (offer.ProposedAtTurn > meta.Turn ||
                        (offer.ProposedAtTurn > 0 && offer.ProposedAtTurn < demand.TurnCreated)))) continue;
                foreach (var term in offer.DemandTerms)
                {
                    if (term == null || term.DemandIndex != demand.Index || !(term.CurrentValidity ?? (!current && term.IsObsolete!=true)) ||
                        (current && (term.ClaimCreated!=demand.TurnCreated || term.GrievanceType!=demand.GrievanceType)) ||
                        term.NumberOfGrievances != demand.GrievanceCount || term.DemandGainType != demand.TargetGainType) continue;
                    var unit=ReviewNumber.Charge(term.WarCostPerGrievanceExact,term.WarCostPerGrievance);
                    var cost=ReviewNumber.Total(unit,term.NumberOfGrievances);
                    if (!cost.HasValue)return null;
                    if (result.HasValue && result!=cost)return null;
                    result=cost;
                }
            }
            return result;
        }

        /// <summary>@native-sentinel Legacy float wrapper returning -1f when exact nullable value is unknown; prefer DemandWarScoreCostExact.</summary>
        [NativeSentinel("Legacy float wrapper returning -1f when exact nullable decimal? value is unknown; prefer DemandWarScoreCostExact.")]
        public static float DemandWarScoreCost(TurnMetaAndVictoryState meta,DemandDto demand,
            List<SurrenderPropositionDto> offers) => (float?)DemandWarScoreCostExact(meta,demand,offers) ?? -1f;

        // Older recordings have no explicit IsFullyKnown. Only a recognized public
        // state provides a positive legacy reading. An embassy row alone proves no meeting.
        public static bool? Meeting(MajorDiplomaticRelationDto row)
        {
            if (row==null) return null;
            if (PartialContact(row)) return false;
            if (row.IsFullyKnown==true || ReputationVisibility.FullContact(row.Conflict?.EffectiveState) ||
                ReputationVisibility.FullContact(row.DiplomaticState)) return true;
            return null;
        }

        public static bool ConflictVisible(TurnMetaAndVictoryState m,MajorDiplomaticRelationDto peer)
        {
            var data=peer?.Conflict;
            if (data==null || m==null || m.EmpireIndex<0 || peer.OtherEmpireIndex==m.EmpireIndex ||
                data.ViewerEmpireIndex!=m.EmpireIndex || data.PartnerEmpireIndex!=peer.OtherEmpireIndex ||
                !KnowsMajor(m,peer.OtherEmpireIndex))return false;
            bool Party(int id)=>id==m.EmpireIndex || id==peer.OtherEmpireIndex;
            bool Valid(DiplomaticPropositionDto p)=>p==null || Party(p.InitiatorEmpireIndex) && Party(p.SignerEmpireIndex)
                && p.TurnProposed>=0 && p.TurnProposed<=m.Turn;
            bool Link(int id)=>!PartialContact(peer) && id!=peer.OtherEmpireIndex && KnowsMajor(m,id) &&
                ReputationVisibility.FullContact(data.EffectiveState);
            return (!data.KnownPartnerLiege.HasValue || Link(data.KnownPartnerLiege.Value)) &&
                data.KnownPartnerVassals?.Exists(id=>!Link(id))!=true &&
                (!data.LastRefuserEmpireIndex.HasValue || data.CrisisStatus=="DemandRefused" && Party(data.LastRefuserEmpireIndex.Value)) &&
                (!data.InternationalCrisisWinnerEmpireIndex.HasValue || data.CrisisStatus=="InternationalCrisisVoteEnded" &&
                    Party(data.InternationalCrisisWinnerEmpireIndex.Value)) &&
                (peer.WarInitiatorEmpireIndex<0 || Party(peer.WarInitiatorEmpireIndex)) &&
                Valid(data.Treaty) && Valid(data.Agreement);
        }

        public static bool HasPrivateDiplomacyRows(EmpireCompleteHumanView view)
        {
            var dip = view?.Diplomacy;
            var meta = view?.Meta;
            if (meta == null || dip?.PendingGifts == null || dip.SurrenderPropositions == null ||
                dip.MajorRelations == null || dip.Demands == null) return true;
            int me = meta.EmpireIndex;
            if (dip.OwnReputation!=null && !dip.OwnReputation.Scoped(meta,null) ||
                dip.MajorRelations.Exists(r=>r==null || r.PublicReputation!=null && !r.PublicReputation.Scoped(meta,r)))
                return true;
            var postedPeers=new HashSet<int>();
            foreach (var g in dip.PendingGifts)
                if (g == null || GiftBinding.Current(meta) && (!GiftBinding.Posted(meta,g) ||
                    !postedPeers.Add(g.IsInitiator?g.OtherEmpireIndex:g.InitiatorEmpireIndex)) || !CanReadGift(me, g.InitiatorEmpireIndex, g.OtherEmpireIndex, g.Status) ||
                    !KnowsMajor(meta, g.InitiatorEmpireIndex) || !KnowsMajor(meta, g.OtherEmpireIndex) ||
                    g.IsInitiator != (me == g.InitiatorEmpireIndex) ||
                    (!g.IsInitiator && (g.MoneyMaxExact.HasValue || g.InfluenceMaxExact.HasValue ||
                        (g.MoneyMax.HasValue && g.MoneyMax != -1f) || (g.InfluenceMax.HasValue && g.InfluenceMax != -1f) ||
                        g.AvailableEntities == null || g.AvailableEntities.Exists(e => e == null || !e.IsIncluded)))) return true;
            foreach (var sp in dip.SurrenderPropositions)
                if (sp == null || !CanReadSurrender(me, sp.WinnerEmpireIndex, sp.LoserEmpireIndex, sp.EmpireToFill, sp.Status) ||
                    !KnowsMajor(meta, sp.WinnerEmpireIndex) || !KnowsMajor(meta, sp.LoserEmpireIndex) ||
                    (sp.Status=="None" && (!SurrenderSelection.IsDraft(sp) || !sp.ReceivesEdits.HasValue)) ||
                    (sp.EditorSlot!=null && (sp.Status!="None" || sp.EmpireToFill!=me))) return true;
            foreach (var d in dip.Demands)
                if (d == null || !CanReadDemand(meta, d.InitiatorEmpireIndex, d.InitiatorEmpireIndex, d.TargetEmpireIndex)) return true;
            bool strictPartial = Version.TryParse(meta.BridgeVersion, out var protocol) && protocol >= new Version(0, 6, 20);
            foreach (var r in dip.MajorRelations)
            {
                if (r == null || r.OtherEmpireIndex == me || r.PendingTreatyPropositions == null) return true;
                if (r.Conflict!=null && !ConflictVisible(meta,r))return true;
                if (PartialContact(r) && view.IncomingTelegrams?.Exists(message=>message!=null &&
                    (message.SenderEmpireIndex==r.OtherEmpireIndex || message.RecipientEmpireIndex==r.OtherEmpireIndex))==true)
                    return true;
                if (strictPartial && PartialContact(r) && HasLeakedPartialContactFields(r)) return true;
                if (r.GiftDraft!=null && !GiftOfferRules.CanReview(view,r))return true;
                if (r.GiftCandidates?.Exists(x=>x==null || !KnowsMajor(meta,r.OtherEmpireIndex) ||
                    !GiftOfferRules.VisibleAsset(view,x.EntityGuid,x.GiftType) ||
                    x.IsIncluded!=(r.GiftDraft?.Entities?.Contains(x.EntityGuid)==true))==true)return true;
                if (r.ViewerAccess != null && ReadViewerAccess(meta, r) == null) return true;
                if (r.IncomingPayment!=null)
                {
                    var p=r.IncomingPayment;
                    var exact=DemandBundle.Payment(view,r.OtherEmpireIndex);
                    if (exact==null || p.ViewerEmpireIndex!=me || p.ClaimantEmpireIndex!=r.OtherEmpireIndex ||
                        p.MoneyTerms!=exact.MoneyTerms || p.Grievances!=exact.Grievances ||
                        p.IncludesOtherTerms!=exact.IncludesOtherTerms || p.MoneyDueOnAcceptance!=exact.MoneyDueOnAcceptance ||
                        p.CurrentStock!=exact.CurrentStock || p.AfterMoneyTerms!=exact.AfterMoneyTerms ||
                        p.WouldEnterOrIncreaseDebt!=exact.WouldEnterOrIncreaseDebt)return true;
                }
                bool Valid(int initiator, int signer) => IsBilateralProposal(me, r.OtherEmpireIndex, initiator, signer);
                var a = r.PendingAgreementProposition;
                var c = r.PendingConsulateProposition;
                if ((a != null && !Valid(a.InitiatorEmpireIndex, a.SignerEmpireIndex)) ||
                    (c != null && !Valid(c.InitiatorEmpireIndex, c.SignerEmpireIndex)) ||
                    r.PendingTreatyPropositions.Exists(t => t == null || !Valid(t.InitiatorEmpireIndex, t.SignerEmpireIndex)))
                    return true;
            }
            return false;
        }

        private static bool HasLeakedPartialContactFields(MajorDiplomaticRelationDto r)
        {
            if (r == null) return true;
            if (r.ViewerAccess != null) return true;
            if (r.GrievanceOpportunities?.Count > 0) return true;
            if (r.Conflict?.KnownThirdPartyRelations?.Count > 0) return true;
            if (r.BribeCosts?.Count > 0) return true;
            if (r.LeverageActions?.Count > 0 || r.ConsulateAgreements?.Count > 0 || r.ConsulateOptions?.Count > 0 ||
                r.PendingConsulateProposition != null || r.MyLeverageStockExact.HasValue || r.MyLeverageStock.HasValue ||
                r.LeverageUsedThisTurn.HasValue || r.InstantMoraleGainByLeverageActionReduceWar.HasValue ||
                r.RenounceGrievanceLeveragePoint.HasValue || r.RenounceGrievanceLeveragePointExact.HasValue ||
                r.LeverageActionPointNetExact.HasValue || r.LeverageBonusFromExploitedConsulateExact.HasValue)
                return true;
            if (r.GiftCandidates?.Count > 0 || r.GiftDraft != null) return true;
            if (r.ExternalTrade != null) return true;
            if (r.WarSupportDeltaOverTime.HasValue || r.WarSupportDeltaInstant.HasValue ||
                r.WarSupportMultiplier.HasValue || r.WarSupportThresholdToDeclareFormalWar.HasValue ||
                r.DeclareFormalWarMoralThreshold.HasValue || r.DeclareSurpriseWarMoralThreshold.HasValue ||
                r.TheirWarSupportKnown == true || r.TheirWarSupport.HasValue ||
                r.TheirWarSupportDeltaOverTimeExact.HasValue || r.TheirWarSupportDeltaInstantExact.HasValue ||
                r.TheirWarSupportMaximumExact.HasValue || r.TheirBaseWarSupportExact.HasValue ||
                r.TheirTurnsBeforeOutOfWarSupport.HasValue || r.CanLaunchNuclearStrike.HasValue)
                return true;
            if (r.CurrentLevels != null || r.NextLevels != null || r.MaximumLevels != null ||
                !string.IsNullOrEmpty(r.ActiveAgreements) || !string.IsNullOrEmpty(r.HighestAllowedAgreements))
                return true;
            if (r.AvailableActions?.Exists(a => a == null || !string.Equals(a.Action, "IntroduceYourself", StringComparison.Ordinal)) == true)
                return true;
            return false;
        }

    }
}
