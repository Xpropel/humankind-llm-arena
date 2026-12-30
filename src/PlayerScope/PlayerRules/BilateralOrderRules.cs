#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>Bind a reply to the viewer's current offer, including its requested signer and amount.</summary>
    public static class BilateralOrderRules
    {
        // Parity with DiplomacyAndCongressOrders.cs (DiplomaticAction 0..54, Count=55):
        // - Blocked internal/debug actions: FirstMeet(35), ForceWhitePeace(36), DeclareForcedWar(39),
        //   ForceSignAlliance(40), ForceSignEndWar(41), ForceSignEndCrisis(42),
        //   ForceSignCulturalAgreement(43), ForceSignInformationAgreement(44),
        //   ForceSignEconomicalAgreement(45), ForceSignMilitaryAgreement(46), Count(55).
        // - Legitimate human force-surrender actions routed via dedicated surrender channel:
        //   AllowToForceOtherToSurrender(37), AllowToForceOtherToSurrenderToAlly(38).
        // - Consulate quote-only slot routed exclusively via OrderMakeConsulatAgreementAction:
        //   ProposeConsulatAgreement(49).
        public static bool Internal(string action)=>string.IsNullOrWhiteSpace(action) ||
            action=="Count" || action=="FirstMeet" || action=="DeclareForcedWar" || action=="ForceWhitePeace" ||
            action=="ForceSignAlliance" || action=="ForceSignEndWar" || action=="ForceSignEndCrisis" ||
            action=="ForceSignCulturalAgreement" || action=="ForceSignInformationAgreement" ||
            action=="ForceSignEconomicalAgreement" || action=="ForceSignMilitaryAgreement" ||
            action.StartsWith("ForceSign",StringComparison.OrdinalIgnoreCase);

        /// <summary>Matches DiplomacyAndCongressOrders.IsDedicatedChannelDiplomaticAction and the ProposeConsulatAgreement(49) quote slot.</summary>
        public static bool IsDedicatedChannel(string action) =>
            action == "DeclareSurrender" ||
            action == "StartToFillSurrenderProposition" ||
            action == "CancelSurrenderProposition" ||
            action == "ProposeToSurrender" ||
            action == "RefuseSurrender" ||
            action == "AcceptSurrender" ||
            action == "AllowToForceOtherToSurrender" ||
            action == "AllowToForceOtherToSurrenderToAlly" ||
            action == "StartToFillGiftProposition" ||
            action == "CancelGiftProposition" ||
            action == "ProposeGift" ||
            action == "AcceptGift" ||
            action == "RefuseGift" ||
            action == "ProposeConsulatAgreement";

        /// <summary>True when action is eligible for generic diplomatic_action dispatch (not internal/debug and not dedicated-channel/quote-only).</summary>
        public static bool IsGenericEmbassyAction(string action) =>
            !Internal(action) && !IsDedicatedChannel(action);

        public static bool IsReply(string action) =>
            EmbassyBinding.IsReply(action);

        public static string Offer(int me,int other,string category,string status,int from,int signer,int turn,float? price,decimal? exactPrice=null) =>
            EmbassyBinding.Offer(me, other, category, status, from, signer, turn, price, exactPrice);

        public static string Reply(int me,MajorDiplomaticRelationDto rel,string action)
        {
            if (rel==null || !IsReply(action))return "";
            if (action.EndsWith("Agreement",StringComparison.Ordinal))
            {
                var a=rel.PendingAgreementProposition;
                if (action=="SignAgreement" && a?.Status=="Countered" && !ReviewNumber.Charge(a.BribeExact,a.Bribe).HasValue)return "";
                return a==null ? "" : Offer(me,rel.OtherEmpireIndex,a.Category,a.Status,a.InitiatorEmpireIndex,
                    a.SignerEmpireIndex,a.TurnProposed,a.Bribe,a.BribeExact);
            }
            if (rel.PendingTreatyPropositions?.Count!=1)return "";
            var t=rel.PendingTreatyPropositions[0];
            if (action=="SignTreaty" && t?.PropositionStatus=="Countered" && !ReviewNumber.Charge(t.BribeExact,t.Bribe).HasValue)return "";
            return t==null ? "" : Offer(me,rel.OtherEmpireIndex,t.TreatyType,t.PropositionStatus,
                t.InitiatorEmpireIndex,t.SignerEmpireIndex,t.TurnProposed,t.Bribe,t.BribeExact);
        }

        public static string Gift(int me,int from,int to,int slot,int turn,string status,float money,float influence,IEnumerable<ulong> entities,
            decimal? exactMoney=null,decimal? exactInfluence=null) =>
            EmbassyBinding.Gift(me, from, to, slot, turn, status, money, influence, entities, exactMoney, exactInfluence);

        public static string Gift(int me,int peer,GiftPropositionDto g)
        {
            if (g==null || !g.MoneyCurrent.HasValue || !g.InfluenceCurrent.HasValue || g.IsInitiator || g.InitiatorEmpireIndex!=peer || g.AvailableEntities==null ||
                g.AvailableEntities.Any(e=>e==null || !e.IsIncluded))return "";
            if (g.Review!=null)return GiftBinding.Receipt(me,peer,g);
            if (!g.GiftPropositionIndex.HasValue)return "";
            return Gift(me,peer,g.OtherEmpireIndex,g.GiftPropositionIndex.Value,g.ProposedAtTurn,g.Status,
                g.MoneyCurrent.Value,g.InfluenceCurrent.Value,g.AvailableEntities.Select(x=>x.EntityGuid),g.MoneyExact,g.InfluenceExact);
        }
        public static GiftPropositionDto Incoming(EmpireCompleteHumanView v,int peer)
        {
            if (v?.Diplomacy?.PendingGifts==null)return null;
            var gifts=v.Diplomacy.PendingGifts.Where(g=>g.InitiatorEmpireIndex==peer &&
                g.OtherEmpireIndex==v.Meta.EmpireIndex).Take(2).ToList();
            return gifts.Count==1 && GiftBinding.Posted(v.Meta,gifts[0]) &&
                Gift(v.Meta.EmpireIndex,peer,gifts[0]).Length>0 ? gifts[0] : null;
        }
    }
}
