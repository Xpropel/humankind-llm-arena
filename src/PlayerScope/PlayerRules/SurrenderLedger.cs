#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>Separate explicit reparations and the concession of pre-existing demands.</summary>
    public sealed class SurrenderLedger
    {
        public decimal Claims {get;private set;}
        public decimal? Reparations {get;private set;}
        public bool Unresolved {get;private set;}
        public decimal? KnownDebit => Unresolved?null:Claims+Reparations;

        public static decimal? Amount(SurrenderDemandTermDto d)
        {
            if (d==null || d.DemandGainType!="Money" || d.CurrentValidity!=true || d.NumberOfGrievances<1)return null;
            var current=ReviewNumber.Total(DemandBundle.Unit(d.MoneyPerGrievance,d.MoneyPerGrievanceExact),d.NumberOfGrievances);
            if (d.MoneyAmount.HasValue && d.MoneyPerGrievance==null && d.MoneyPerGrievanceExact==null)
                return d.MoneyAmount>=0 ? d.MoneyAmount:null;
            return d.MoneyAmount.HasValue && d.MoneyAmount!=current ? null : current;
        }

        public static void Bind(TurnMetaAndVictoryState m,SurrenderPropositionDto p,SurrenderDemandTermDto term,IEnumerable<DemandDto> demands)
        {
            SurrenderBinding.Bind(m,p,term,demands);
            if (term!=null)term.MoneyAmount=Amount(term);
        }

        public static SurrenderLedger Read(SurrenderPropositionDto draft)
        {
            var x=new SurrenderLedger();
            if (draft==null || draft.DemandTerms==null){x.Unresolved=true;return x;}
            if (draft.IncludedTermsComplete==false)x.Unresolved=true;
            if (!draft.MoneyRetributionIncluded)x.Reparations=0;
            else
            {
                var unit=ReviewNumber.Charge(draft.MoneyRetributionGainPerExact,draft.MoneyRetributionGainPer);
                x.Reparations=draft.MoneyRetributionCount is int count ? ReviewNumber.Total(unit,count) : null;
                if (!x.Reparations.HasValue)x.Unresolved=true;
            }
            var seen=new HashSet<int>();
            foreach (var d in draft.DemandTerms)
            {
                if (d==null){x.Unresolved=true;continue;}
                if (!d.Included)continue;
                if (d.CurrentValidity!=true || !seen.Add(d.DemandIndex)){x.Unresolved=true;continue;}
                if (d.DemandGainType!="Money")continue;
                decimal maxClaims = x.Reparations.HasValue ? decimal.MaxValue - x.Reparations.Value : decimal.MaxValue;
                if (Amount(d) is decimal amount && amount >= 0 && amount <= maxClaims - x.Claims) x.Claims += amount;
                else x.Unresolved = true;
            }
            return x;
        }
    }
}
