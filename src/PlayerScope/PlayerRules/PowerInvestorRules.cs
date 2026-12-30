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

    public static class PowerInvestorRules
    {
        public static bool Builds(string result)=>result=="BuildExtractorForMe" ||
            result=="BuildExtractorForOtherMajor" || result=="BuildExtractorForMinorFaction";

        public static bool Invests(string result)=>result=="InvestInMyExtractor" ||
            result=="InvestInOtherMajorExtractor" || result=="InvestInMinorExtractor";

        public static bool PaysMerchant(string result)=>result=="InvestInMyExtractor" ||
            result=="InvestInOtherMajorExtractor";

        public static bool BenefitsMinor(string result)=>result=="BuildExtractorForMinorFaction" ||
            result=="InvestInMinorExtractor";

        // Current quotes include a native decimal. Legacy recordings carry only a
        // display Single, for which there is no additional precision to recover.
        public static decimal? GlobalPrice(PowerInvestorDto x)=>
            ReviewNumber.Charge(x?.InfluenceCostExact,x?.InfluenceCost);
        public static decimal? Price(InvestmentQuoteDto q)=>
            ReviewNumber.Charge(q?.InfluenceCostExact,q?.InfluenceCost);
        public static decimal? Balance(EmpireCompleteHumanView v)=>
            ReviewNumber.Signed(v?.Economy?.InfluenceStockExact,v?.Economy?.InfluenceStock);
        public static decimal? QuotedMoney(InvestmentQuoteDto q)=>q!=null && PaysMerchant(q.Outcome)
            ? ReviewNumber.Signed(q.MoneyGainExact,q.MoneyGain) : null;

        public static bool Observed(EmpireCompleteHumanView v,ResourceDepositDto d)=>InvestorGuard.Observed(v,d);
        public static ResourceDepositDto Deposit(EmpireCompleteHumanView v,int tile)=>InvestorGuard.Deposit(v,tile);
        public static bool Scoped(EmpireCompleteHumanView v)=>InvestorGuard.Scoped(v);

        public static bool Ready(EmpireCompleteHumanView v,InvestmentQuoteDto row)
        {
            var info=v?.EraAndCulture?.PowerInvestor;
            var price=Price(row);
            if (info==null || row==null || v.Meta==null || info.ViewerEmpireIndex!=v.Meta.EmpireIndex || info.Turn!=v.Meta.Turn ||
                row.ViewerEmpireIndex!=info.ViewerEmpireIndex || !(info.CompletedInvestments>=0) || info.FailureFlags!="None" ||
                info.Deposits==null || !info.Deposits.Contains(row) || row.FailureFlags!="None" || row.AffinityFlags!="None" ||
                !price.HasValue || GlobalPrice(info)!=price || info.InfluenceCostExact.HasValue!=row.InfluenceCostExact.HasValue ||
                (row.InfluenceCostExact.HasValue && v.Economy?.InfluenceStockExact==null) || !(Balance(v)>=price) ||
                !string.Equals(v.EraAndCulture.AffinityOrientation,"Merchant",StringComparison.OrdinalIgnoreCase))return false;
            var d=Deposit(v,row.TileIndex);
            if (d==null || d.ResourceName!=row.Resource || d.DepositIndex!=row.DepositIndex ||
                d.OwnerEmpireIndex!=row.OwnerEmpireIndex || d.IsRansacked!=false)return false;
            bool mine=row.OwnerEmpireIndex==v.Meta.EmpireIndex;
            bool minor=row.OwnerEmpireIndex>=v.Meta.NumberOfMajorEmpires;
            if (mine!=(row.Outcome=="BuildExtractorForMe" || row.Outcome=="InvestInMyExtractor") ||
                minor!=BenefitsMinor(row.Outcome))return false;
            return d.HasExtractor == true ? Invests(row.Outcome) : d.HasExtractor == false && Builds(row.Outcome);
        }

        public static string Review(PowerInvestorDto x,InvestmentQuoteDto q)=>
            InvestorGuard.Review(x,q,Builds(q?.Outcome));

        public static InvestmentQuoteDto Match(EmpireCompleteHumanView v,IDictionary<string,string> p)
        {
            string Get(string key)=>p.TryGetValue(key,out var s)?s:"";
            if (p==null || !Scoped(v) || !int.TryParse(Get("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int tile) ||
                !int.TryParse(Get("depositIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int id) ||
                !bool.TryParse(Get("buyout"),out bool build))return null;
            var x=v.EraAndCulture.PowerInvestor;
            var q=x.Deposits.Find(r=>r.TileIndex==tile && r.DepositIndex==id);
            return Ready(v,q) && Builds(q.Outcome)==build && Get("review")==Review(x,q)?q:null;
        }
    }
}
