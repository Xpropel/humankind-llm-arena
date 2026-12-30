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
    public static class EmbassyBinding
    {
        public static bool IsReply(string action)
        {
            switch (action)
            {
                case "SignAgreement": case "CounterAgreement": case "InsultAgreement": case "IgnoreAgreement":
                case "SignTreaty": case "CounterTreaty": case "InsultTreaty": case "IgnoreTreaty":return true;
                default:return false;
            }
        }

        private static string Hash(params object[] values)
        {
            string key=string.Join("|",values.Select(x=>x is float n?ReviewNumber.Bits(n):
                Convert.ToString(x,CultureInfo.InvariantCulture)));
            using (var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(key))).Replace("-","");
        }

        // A counter price is payable by the named signer of a countered proposal.
        // Never borrow a different partner's quote or a price for a possible future counter.
        public static decimal? SigningTransfer(TurnMetaAndVictoryState meta, MajorDiplomaticRelationDto peer, string action)
        {
            if (meta == null || peer == null || !DiplomaticViewerRules.KnowsMajor(meta, peer.OtherEmpireIndex)) return null;
            decimal? Amount(string category, string status, int from, int signer, int turn, decimal? value)
            {
                if (string.IsNullOrWhiteSpace(category) || category == "None" || status != "Countered" ||
                    signer != meta.EmpireIndex || !DiplomaticViewerRules.IsBilateralProposal(
                        meta.EmpireIndex, peer.OtherEmpireIndex, from, signer) ||
                    turn < 0 || turn > meta.Turn || !(value >= 0m)) return null;
                return value;
            }
            var agreement = peer.PendingAgreementProposition;
            if (action == "SignAgreement" && agreement != null)
                return Amount(agreement.Category, agreement.Status, agreement.InitiatorEmpireIndex,
                    agreement.SignerEmpireIndex, agreement.TurnProposed, agreement.BribeExact);
            if (action == "SignTreaty" && peer.PendingTreatyPropositions?.Count == 1)
            {
                var treaty = peer.PendingTreatyPropositions[0];
                if (treaty != null)
                    return Amount(treaty.TreatyType, treaty.PropositionStatus, treaty.InitiatorEmpireIndex,
                        treaty.SignerEmpireIndex, treaty.TurnProposed, treaty.BribeExact);
            }
            return null;
        }

        public static string Offer(int me,int other,string category,string status,int from,int signer,int turn,float? price,decimal? exactPrice=null)
        {
            if (signer!=me || !DiplomaticViewerRules.IsBilateralProposal(me,other,from,signer) ||
                string.IsNullOrWhiteSpace(category) || category=="None" || (status!="Proposed" && status!="Countered") ||
                turn<0 || price is float quote && (float.IsNaN(quote) || float.IsInfinity(quote)))return "";
            return Hash(me,other,category,status,from,signer,turn,ReviewNumber.Bits(price),ReviewNumber.Price(exactPrice));
        }

        public static string Gift(int me,int from,int to,int slot,int turn,string status,float money,float influence,IEnumerable<ulong> entities,
            decimal? exactMoney=null,decimal? exactInfluence=null)
        {
            if (!DiplomaticViewerRules.CanReadGift(me,from,to,status) || to!=me || slot<0 || turn<0 ||
                !(money>=0) || !(influence>=0) || float.IsInfinity(money) || float.IsInfinity(influence) || entities==null)return "";
            var ids=entities.OrderBy(id=>id).ToArray();
            if (ids.Any(id=>id==0) || ids.Distinct().Count()!=ids.Length || money==0 && influence==0 && ids.Length==0)return "";
            return Hash(from,to,slot,turn,status,money,influence,ReviewNumber.Price(exactMoney),ReviewNumber.Price(exactInfluence),string.Join(",",ids));
        }
    }
}
