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

    /// <summary>Each valid money term charges GainParam once per grievance, even below zero.</summary>
    public static class DemandBundle
    {
        public static bool IsResponse(string a) =>
            DemandBinding.IsResponse(a);

        private static IEnumerable<DemandDto> Rows(TurnMetaAndVictoryState m,IEnumerable<DemandDto> source,int peer,bool outbound)
        {
            if (m==null || m.EmpireIndex==peer || !DiplomaticViewerRules.KnowsMajor(m,peer) || source==null)yield break;
            int from=outbound?m.EmpireIndex:peer;
            int to=outbound?peer:m.EmpireIndex;
            foreach (var d in source)
                if (d!=null && d.InitiatorEmpireIndex==from && d.TargetEmpireIndex==to && d.TurnCreated<=m.Turn &&
                    d.Index>=0 && (d.Status=="Valid" || d.Status=="Active" || d.Status=="Pending" || d.Status=="Enforced"))
                    yield return d;
        }

        // Interop supplies an integer, independent of the FixedPoint scale.
        // Legacy recordings only have the Single. Validate it before converting.
        public static decimal? Unit(float? value,decimal? exact)
        {
            if (exact.HasValue)
                return exact>=0 && exact<=int.MaxValue && exact==decimal.Truncate(exact.Value) ? exact : null;
            if (!(value>=0) || value>=int.MaxValue || value!=(int)value.Value)return null;
            return (int)value.Value;
        }

        public static decimal? Amount(DemandDto d)
        {
            if (d==null || d.TargetGainType!="Money" || d.GrievanceCount<1)return null;
            return Unit(d.MoneyValue,d.MoneyValueExact)*d.GrievanceCount;
        }

        public static DemandPaymentDto Payment(EmpireCompleteHumanView view,int peer)
        {
            if (view?.Economy==null || view.Meta==null || view.Diplomacy?.MajorRelations==null ||
                !view.Diplomacy.MajorRelations.Exists(r=>r!=null && r.OtherEmpireIndex==peer &&
                    (r.Conflict==null || r.Conflict.DemandSourcesRead==true) &&
                    r.IsAtWar==false && r.DiplomaticState!="War" && r.AvailableActions?.Exists(a=>a!=null &&
                    a.Action=="AcceptDemands" && a.IsAvailable && a.CanAfford && (a.FailureFlags=="None" || a.FailureFlags==""))==true) || BalanceReading.Money(view.Economy) is not decimal stock)return null;
            var rows=Rows(view.Meta,view.Diplomacy.Demands,peer,false).ToList();
            if (rows.Count==0 || rows.GroupBy(x=>x.Index).Any(g=>g.Count()!=1))return null;
            var claim=new DemandPaymentDto{ViewerEmpireIndex=view.Meta.EmpireIndex,ClaimantEmpireIndex=peer,
                CurrentStock=stock};
            foreach (var d in rows)
            {
                if (d.TargetGainType!="Money"){claim.IncludesOtherTerms=true;continue;}
                var amount=Amount(d);
                if (!amount.HasValue || d.GrievanceCount>int.MaxValue-claim.Grievances ||
                    view.Economy.FixedPointScale is int rawScale && !ExperimentFiles.ValidStock(amount.Value,rawScale))return null;
                claim.MoneyTerms++;
                claim.MoneyDueOnAcceptance=claim.MoneyDueOnAcceptance is decimal prior ? checked(prior+amount.Value) : amount.Value;
                claim.Grievances+=d.GrievanceCount;
            }
            if (claim.MoneyTerms==0 || stock<decimal.MinValue+claim.MoneyDueOnAcceptance.Value)return null;
            claim.AfterMoneyTerms=claim.CurrentStock-claim.MoneyDueOnAcceptance;
            if (view.Economy.FixedPointScale is int scale && !ExperimentFiles.ValidStock(claim.AfterMoneyTerms.Value,scale))return null;
            claim.WouldEnterOrIncreaseDebt=claim.AfterMoneyTerms<0 && claim.MoneyDueOnAcceptance>0;
            return claim;
        }

        // The engine button applies to the whole active bundle. A newly added term can
        // turn an apparently cheap agreement into an entirely different commitment.
        public static string Review(TurnMetaAndVictoryState meta,IEnumerable<DemandDto> source,int peer,string action) =>
            DemandBinding.Review(meta, source, peer, action);

    }
}
