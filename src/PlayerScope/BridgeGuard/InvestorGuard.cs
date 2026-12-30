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

    public static class InvestorGuard
    {
        // The same ledger row must own the map key and the displayed name.
        // Compact refreshes do not pass through the full map's alias checks.
        private static bool UniqueAppearedResource(List<EmpireResourceStateDto> rows,string key)
        {
            EmpireResourceStateDto match=null;
            foreach (var row in rows)
            {
                if (row==null)return false;
                if (row.MapResourceName!=key)
                {
                    if (row.Name==key)return false;
                    continue;
                }
                if (match!=null || !row.HasAppeared || row.HaveGodAccess==true)return false;
                match=row;
            }
            if (match==null)return false;
            // Resource keys remain authoritative when a compact ledger omits display labels.
            if (string.IsNullOrEmpty(match.Name))return true;
            if (string.IsNullOrWhiteSpace(match.Name))return false;
            foreach (var row in rows)
                if (row!=match && (row.Name==match.Name || row.MapResourceName==match.Name))return false;
            return true;
        }

        public static bool Observed(EmpireCompleteHumanView v,ResourceDepositDto d)
        {
            if (v?.Meta==null || v.Meta.EmpireIndex<0 || d==null || d.TileIndex<0 || d.DepositIndex<0 ||
                !d.ExtractorStateKnown || !d.HasExtractor.HasValue || !(d.OwnerEmpireIndex is int owner) || owner<0 || v.Meta.WorldWidth<=0 ||
                d.Column!=d.TileIndex%v.Meta.WorldWidth || d.Row!=d.TileIndex/v.Meta.WorldWidth || d.Row>=v.Meta.WorldHeight ||
                string.IsNullOrWhiteSpace(d.ResourceName) || v.Economy?.Resources==null ||
                !UniqueAppearedResource(v.Economy.Resources,d.ResourceName))return false;
            if (d.OwnerEmpireIndex==v.Meta.EmpireIndex)return true;
            if (!ViewerMapProjection.KnowsOwner(v,owner))return false;
            if (v.Map?.HexTilesIncluded!=true || v.Map.ExploredHexTiles==null)return false;
            // A stale duplicate or conflicting identifier cannot attest foreign visibility.
            bool matched=false;
            foreach (var h in v.Map.ExploredHexTiles)
            {
                if (h==null || h.TileIndex!=d.TileIndex && h.ResourceDepositIndex!=d.DepositIndex &&
                    (h.Column!=d.Column || h.Row!=d.Row))continue;
                if (matched || h.TileIndex!=d.TileIndex || h.Column!=d.Column || h.Row!=d.Row ||
                    h.VisibilityState!="LiveVisible" || h.ResourceDepositIndex!=d.DepositIndex ||
                    (!string.IsNullOrEmpty(h.ResourceDepositName) && h.ResourceDepositName!=d.ResourceName))return false;
                matched=true;
            }
            return matched;
        }

        public static ResourceDepositDto Deposit(EmpireCompleteHumanView v,int tile)
        {
            if (v?.Map?.ExploredTerritories==null || tile<0)return null;
            ResourceDepositDto found=null;
            foreach (var t in v.Map.ExploredTerritories)
            {
                if (t?.ExploredResourceDeposits==null)continue;
                foreach (var d in t.ExploredResourceDeposits)
                {
                    if (d==null || d.TileIndex!=tile)continue;
                    if (found!=null || t.TerritoryIndex!=d.TerritoryIndex || t.OwnerEmpireIndex!=d.OwnerEmpireIndex)return null;
                    found=d;
                }
            }
            return Observed(v,found)?found:null;
        }

        public static bool Scoped(EmpireCompleteHumanView v)
        {
            var info=v?.EraAndCulture?.PowerInvestor;
            if (info==null || v.Meta==null || v.Meta.EmpireIndex<0 || v.Meta.Turn<0 ||
                info.Deposits==null || info.Turn!=v.Meta.Turn || info.ViewerEmpireIndex!=v.Meta.EmpireIndex)return false;
            var tiles=new HashSet<int>();
            var deposits=new HashSet<int>();
            foreach (var row in info.Deposits)
            {
                if (row==null || row.ViewerEmpireIndex!=info.ViewerEmpireIndex || !tiles.Add(row.TileIndex) ||
                    !deposits.Add(row.DepositIndex))return false;
                var d=Deposit(v,row.TileIndex);
                if (d==null || row.OwnerEmpireIndex!=d.OwnerEmpireIndex || row.DepositIndex!=d.DepositIndex ||
                    row.Resource!=d.ResourceName)return false;
            }
            return true;
        }

        public static string Review(PowerInvestorDto x,InvestmentQuoteDto q,bool build)
        {
            if (x==null || q==null || x.ViewerEmpireIndex!=q.ViewerEmpireIndex)return "";
            // Avoid comparing native amounts through their rounded float mirrors.
            string Value(decimal? exact,float? legacy)=>exact.HasValue ?
                "D"+ReviewNumber.Price(exact) : "F"+ReviewNumber.Bits(legacy);
            var marker=string.Join("|",new[]
            {
                x.ViewerEmpireIndex.ToString(CultureInfo.InvariantCulture),x.Turn.ToString(CultureInfo.InvariantCulture),
                x.CompletedInvestments?.ToString(CultureInfo.InvariantCulture) ?? "?",x.FailureFlags,
                Value(x.StockExact,x.Stock),Value(x.ThresholdExact,x.Threshold),Value(x.InfluenceCostExact,x.InfluenceCost),
                q.OwnerEmpireIndex.ToString(CultureInfo.InvariantCulture),q.DepositIndex.ToString(CultureInfo.InvariantCulture),
                q.TileIndex.ToString(CultureInfo.InvariantCulture),q.Resource,q.Outcome,
                Value(q.InfluenceCostExact,q.InfluenceCost),Value(q.MoneyGainExact,q.MoneyGain),
                Value(q.OwnerMoneyGainExact,q.OwnerMoneyGain),Value(q.TradeRoadsExact,q.TradeRoads),
                Value(q.LifetimeGainExact,q.LifetimeGain),Value(q.PatronageGainExact,q.PatronageGain),
                q.FailureFlags,q.AffinityFlags,build.ToString()
            });
            using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(marker))).Replace("-","");
        }

        public static InvestmentQuoteDto Match(EmpireCompleteHumanView v,IDictionary<string,string> p)
        {
            string Get(string key)=>p.TryGetValue(key,out var s)?s:"";
            if (p==null || !Scoped(v) || !int.TryParse(Get("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int tile) ||
                !int.TryParse(Get("depositIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int id) ||
                !bool.TryParse(Get("buyout"),out bool build))return null;
            var x=v.EraAndCulture.PowerInvestor;
            var q=x.Deposits.Find(r=>r.TileIndex==tile && r.DepositIndex==id);
            return q!=null && Get("review")==Review(x,q,build)?q:null;
        }
    }
}
