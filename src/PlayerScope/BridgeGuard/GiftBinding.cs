#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class GiftBinding
    {
        public static bool OwnDraftSlot(int sender, int recipient, int currentSlot, int allocatedSlot,
            int rowSender, int rowRecipient, string status) =>
            sender >= 0 && recipient >= 0 && sender != recipient && currentSlot >= 0 &&
            currentSlot == allocatedSlot && sender == rowSender && recipient == rowRecipient && status == "None";

        // The current relation (not an allocation scan) chooses the only published
        // record either participant can inspect or answer.
        public static bool PublishedSlot(int viewer,int peer,int currentSlot,int allocation,
            int from,int to,string status,int proposed,int turn) =>
            currentSlot >= 0 && currentSlot == allocation && proposed >= 0 && proposed <= turn &&
            DiplomaticViewerRules.CanReadGift(viewer,from,to,status) && (viewer==from ? to : from)==peer;

        public static bool Current(TurnMetaAndVictoryState meta) =>
            Version.TryParse(meta?.BridgeVersion,out var version) && version >= new Version(0,6,19);

        public static bool Posted(TurnMetaAndVictoryState meta,GiftPropositionDto g)
        {
            if (meta==null || g==null) return false;
            if (!Current(meta))return g.GiftPropositionIndex>=0 && g.Review==null;
            return ValidEnvelope(g) && g.ProposedAtTurn<=meta.Turn &&
                DiplomaticViewerRules.CanReadGift(meta.EmpireIndex,g.InitiatorEmpireIndex,g.OtherEmpireIndex,g.Status) &&
                DiplomaticViewerRules.KnowsMajor(meta,g.InitiatorEmpireIndex) &&
                DiplomaticViewerRules.KnowsMajor(meta,g.OtherEmpireIndex) &&
                g.IsInitiator==(g.InitiatorEmpireIndex==meta.EmpireIndex);
        }

        private static bool ValidEnvelope(GiftPropositionDto g)
        {
            if (g==null || g.GiftPropositionIndex.HasValue || g.Review==null || g.Review.Length!=64 ||
                g.Review.Any(ch=>!Uri.IsHexDigit(ch)) || g.ProposedAtTurn<0 || g.AvailableEntities==null ||
                g.MoneyMax.HasValue || g.MoneyMaxExact.HasValue || g.InfluenceMax.HasValue || g.InfluenceMaxExact.HasValue ||
                !(g.MoneyExact>=0) || !(g.InfluenceExact>=0) || !(g.MoneyCurrent>=0) || !(g.InfluenceCurrent>=0) ||
                !BalanceReading.Consistent(g.MoneyCurrent,g.MoneyExact) ||
                !BalanceReading.Consistent(g.InfluenceCurrent,g.InfluenceExact))return false;
            var ids=new HashSet<ulong>();
            foreach (var row in g.AvailableEntities)
                if (row==null || !row.IsIncluded || row.EntityGuid==0 || !ids.Add(row.EntityGuid))return false;
            // Native CheckGiftPropositionAgainstEntityChanges can leave a posted gift with
            // zero Money/Influence and no entities while keeping ProposedGiftPoolIndex occupied;
            // keep the envelope valid so RefuseGift can clear it while AcceptGift checks HasContents.
            return true;
        }

        public static bool HasContents(GiftPropositionDto g)
        {
            if (g == null) return false;
            bool hasMoney = g.MoneyExact.HasValue ? g.MoneyExact.Value > 0m : g.MoneyCurrent.HasValue && g.MoneyCurrent.Value > 0f;
            bool hasInfluence = g.InfluenceExact.HasValue ? g.InfluenceExact.Value > 0m : g.InfluenceCurrent.HasValue && g.InfluenceCurrent.Value > 0f;
            bool hasEntities = g.AvailableEntities != null && g.AvailableEntities.Any(e => e != null && e.IsIncluded && e.EntityGuid != 0);
            return hasMoney || hasInfluence || hasEntities;
        }

        public static bool CanAccept(GiftPropositionDto g) => ValidEnvelope(g) && HasContents(g);

        // Bind the public fields again so a corrupt amount or missing entity on the
        // receiving client cannot authorize a differently-valued offer on the game thread.
        public static string Receipt(int viewer,int peer,GiftPropositionDto g)
        {
            if (!ValidEnvelope(g) || g.IsInitiator || g.OtherEmpireIndex!=viewer || g.InitiatorEmpireIndex!=peer ||
                !DiplomaticViewerRules.CanReadGift(viewer,peer,viewer,g.Status))return "";
            var ids=string.Join(",",g.AvailableEntities.Select(row=>row.EntityGuid).OrderBy(id=>id));
            var body=FormattableString.Invariant($"{viewer}|{peer}|{g.Status}|{g.ProposedAtTurn}|{ReviewNumber.Price(g.MoneyExact)}|{ReviewNumber.Price(g.InfluenceExact)}|{ReviewNumber.Bits(g.MoneyCurrent)}|{ReviewNumber.Bits(g.InfluenceCurrent)}|{ids}");
            using (var mac=new HMACSHA256(Encoding.UTF8.GetBytes(g.Review)))
                return BitConverter.ToString(mac.ComputeHash(Encoding.UTF8.GetBytes(body))).Replace("-","");
        }

        public static bool CanReview(EmpireCompleteHumanView view,MajorDiplomaticRelationDto relation)
        {
            var d=relation?.GiftDraft;
            if (view?.Meta==null || d==null || d.Sender!=view.Meta.EmpireIndex || d.Recipient!=relation.OtherEmpireIndex ||
                d.Sender==d.Recipient || !DiplomaticViewerRules.KnowsMajor(view.Meta,d.Recipient) ||
                string.IsNullOrEmpty(d.Review) || d.Entities==null) return false;
            if (d.CancelOnly)return d.Entities.Count==0;
            if (!(d.Money>=0) || !(d.Influence>=0))return false;
            var ids=new System.Collections.Generic.HashSet<ulong>();
            foreach (var id in d.Entities)
                if (id==0 || !ids.Add(id) || (view.Settlements?.Exists(x=>x?.SettlementGuid==id)!=true &&
                    view.Military?.OwnArmies?.Exists(x=>x?.ArmyGuid==id && x.OwnerEmpireIndex==d.Sender)!=true))return false;
            return true;
        }
    }
}
