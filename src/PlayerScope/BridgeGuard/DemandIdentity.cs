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
    // Native demand slots belong to the claimant's entire foreign-affairs department,
    // including claims against empires this viewer may never have met.
    public static class DemandIdentity
    {
        public static bool Current(TurnMetaAndVictoryState m) =>
            Version.TryParse(m?.BridgeVersion,out var version) && version>=new Version(0,6,19);

        public static bool ActiveList(TurnMetaAndVictoryState m) =>
            Version.TryParse(m?.BridgeVersion,out var version) && version>=new Version(0,6,20);

        public static string Label(DemandDto d) => Display(d.Index,d.IncomingReference);
        public static string Label(SurrenderDemandTermDto t) => Display(t.DemandIndex,t.IncomingReference);
        private static string Display(int id,string proof) =>
            (proof==null ? "" : "D")+id.ToString(CultureInfo.InvariantCulture);

        // The short integer is only a selector within one viewer/claimant pair.
        // The complete seal must also match before an action is dispatched.
        private static int? Selector(string proof,int viewer,int claimant)
        {
            if (proof==null || proof.Length!=64 || proof.Any(ch=>!Uri.IsHexDigit(ch)))return null;
            var key=FormattableString.Invariant($"claim-selector/{viewer}/{claimant}/{proof}");
            using (var sha=SHA256.Create())
            {
                var bytes=sha.ComputeHash(Encoding.UTF8.GetBytes(key));
                return ((bytes[0]&0x7F)<<24) | (bytes[1]<<16) | (bytes[2]<<8) | bytes[3];
            }
        }

        public static bool Bind(TurnMetaAndVictoryState m,DemandDto row,int nativeSlot,string secret)
        {
            if (row==null || m==null || nativeSlot<0 ||
                !DiplomaticViewerRules.CanReadDemand(m,row.InitiatorEmpireIndex,row.InitiatorEmpireIndex,row.TargetEmpireIndex))
                return false;
            if (row.InitiatorEmpireIndex==m.EmpireIndex)
            {
                row.Index=nativeSlot;
                row.IncomingReference=null;
                return true;
            }
            if (string.IsNullOrWhiteSpace(secret))return false;
            var source=FormattableString.Invariant(
                $"incoming/v1/{m.EmpireIndex}/{row.InitiatorEmpireIndex}/{nativeSlot}/{row.TurnCreated}/{row.GrievanceType}");
            using (var mac=new HMACSHA256(Encoding.UTF8.GetBytes(secret)))
                row.IncomingReference=BitConverter.ToString(mac.ComputeHash(Encoding.UTF8.GetBytes(source))).Replace("-","");
            int? selector=Selector(row.IncomingReference,m.EmpireIndex,row.InitiatorEmpireIndex);
            if (!selector.HasValue)return false;
            row.Index=selector.Value;
            return true;
        }

        public static bool Valid(TurnMetaAndVictoryState m,DemandDto row)
        {
            if (row==null || m==null || row.Index<0 ||
                !DiplomaticViewerRules.CanReadDemand(m,row.InitiatorEmpireIndex,row.InitiatorEmpireIndex,row.TargetEmpireIndex))return false;
            if (!Current(m) || row.InitiatorEmpireIndex==m.EmpireIndex)return row.IncomingReference==null;
            return Selector(row.IncomingReference,m.EmpireIndex,row.InitiatorEmpireIndex)==row.Index;
        }

        public static bool ValidTerm(TurnMetaAndVictoryState m,SurrenderPropositionDto offer,
            SurrenderDemandTermDto term,IEnumerable<DemandDto> visible)
        {
            if (term==null || term.DemandIndex<0 || m==null || offer==null)return false;
            bool own=offer.WinnerEmpireIndex==m.EmpireIndex;
            if (!Current(m) || own && !ActiveList(m))return term.IncomingReference==null;
            if (ActiveList(m) && (term.IsObsolete.HasValue || term.MoneyGainedForObsolescence.HasValue ||
                term.MoneyAmount.HasValue))return false;
            if (visible==null || (own ? term.IncomingReference!=null : offer.LoserEmpireIndex!=m.EmpireIndex ||
                Selector(term.IncomingReference,m.EmpireIndex,offer.WinnerEmpireIndex)!=term.DemandIndex))return false;
            var matches=visible.Where(d=>d!=null && d.InitiatorEmpireIndex==offer.WinnerEmpireIndex &&
                d.TargetEmpireIndex==offer.LoserEmpireIndex && d.Index==term.DemandIndex).Take(2).ToList();
            if (matches.Count!=1 || matches[0].IncomingReference!=term.IncomingReference || !Valid(m,matches[0]))return false;
            if (term.ClaimCreated<0)return term.CurrentValidity==null && (!term.Included || offer.IncludedTermsComplete==false) &&
                (!ActiveList(m) || term.CurrentStatus==null && term.GrievanceType==null && term.TargetTerritoryIndex<0 &&
                    term.TargetGainParamName==null && term.MoneyPerGrievance==null && term.MoneyPerGrievanceExact==null &&
                    term.ConversionGain==null && term.ConversionGainExact==null);
            var d=matches[0];
            bool? valid=d.Status=="Valid" ? true : d.Status=="Invalid" ? false : (bool?)null;
            return term.ClaimCreated==d.TurnCreated && term.GrievanceType==d.GrievanceType &&
                term.NumberOfGrievances==d.GrievanceCount && term.DemandGainType==d.TargetGainType &&
                term.CurrentStatus==d.Status && term.CurrentValidity==valid && term.TargetTerritoryIndex==d.TargetTerritoryIndex &&
                term.TargetGainParamName==d.TargetGainParamName && term.MoneyPerGrievanceExact==d.MoneyValueExact &&
                term.MoneyPerGrievance==d.MoneyValue && term.ConversionGain==d.ConversionGain &&
                term.ConversionGainExact==d.ConversionGainExact;
        }

        public static bool Scoped(EmpireCompleteHumanView v)
        {
            if (v?.Diplomacy?.Demands==null || v.Meta==null || v.Diplomacy.SurrenderPropositions==null)return false;
            var ids=new HashSet<(int,int)>();
            foreach (var row in v.Diplomacy.Demands)
                if (!Valid(v.Meta,row) || !ids.Add((row.InitiatorEmpireIndex,row.Index)))return false;
            foreach (var offer in v.Diplomacy.SurrenderPropositions)
            {
                if (offer?.DemandTerms==null)return false;
                var terms=new HashSet<int>();
                foreach (var term in offer.DemandTerms)
                    if (!ValidTerm(v.Meta,offer,term,v.Diplomacy.Demands) || !terms.Add(term.DemandIndex))return false;
            }
            return true;
        }
    }
}
