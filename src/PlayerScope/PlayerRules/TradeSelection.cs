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
    /// <summary>Bind a player order to the visible rows and quoted terms they reviewed.</summary>
    public static class TradeSelection
    {
        // TradeController.Synchronize computes each diversification estimate
        // from the preview. Arithmetic on FixedPoint.MaxValue may wrap back to a
        // plausible positive value. Actual and base upkeep are separate fields.
        public static void SetForecast(TradePartnerStateDto link, decimal? basis,decimal? increase,
            decimal? decrease,decimal? luxury,decimal? strategic)
        {
            bool known=basis.HasValue;
            link.HasUpkeepPreview=known;
            link.UpkeepPreviewExact=known?basis:null;
            link.IncreaseResourceUpkeepExact=known?increase:null;
            link.DecreaseResourceUpkeepExact=known?decrease:null;
            link.BuyAllLuxuriesUpkeepExact=known?luxury:null;
            link.BuyAllStrategicsUpkeepExact=known?strategic:null;
            link.UpkeepPreview=(float?)link.UpkeepPreviewExact;
            link.IncreaseResourceUpkeep=(float?)link.IncreaseResourceUpkeepExact;
            link.DecreaseResourceUpkeep=(float?)link.DecreaseResourceUpkeepExact;
            link.BuyAllLuxuriesUpkeep=(float?)link.BuyAllLuxuriesUpkeepExact;
            link.BuyAllStrategicsUpkeep=(float?)link.BuyAllStrategicsUpkeepExact;
        }

        public static List<TradedResourceOfferDto> Rows(TradePartnerStateDto partner, Dictionary<string,string> args) =>
            TradeBinding.Rows(partner, args);

        // Native TradeController.Synchronize sets AffordableCount = 0 whenever MoneyCost == 0
        // because it guards Floor(moneyStock / MoneyCost) with MoneyCost > 0. Treat zero-cost
        // unblocked offers as budget-unconstrained up to AvailableCount - PurchasedCount.
        public static int EffectiveAffordableCount(TradedResourceOfferDto row)
        {
            if (row == null) return 0;
            if (row.MoneyCostExact == 0m &&
                row.AvailableCount >= 0 && row.PurchasedCount >= 0 &&
                string.Equals(row.IncreaseTradeFailures, "None", StringComparison.OrdinalIgnoreCase))
            {
                return row.AvailableCount > row.PurchasedCount ? row.AvailableCount - row.PurchasedCount : 0;
            }
            return row.AffordableCount;
        }

        public static bool CanAdjust(TradedResourceOfferDto row,int total)
        {
            if (total<0 || row==null || total==row.PurchasedCount)return false;
            if (total<row.PurchasedCount)
                return string.Equals(row.DecreaseTradeFailures,"None",StringComparison.OrdinalIgnoreCase);
            return total<=row.AvailableCount && total-row.PurchasedCount<=EffectiveAffordableCount(row) &&
                string.Equals(row.IncreaseTradeFailures,"None",StringComparison.OrdinalIgnoreCase);
        }

        // Mirrors the public TradeTable.RefreshBuyAll preview. This estimate
        // never replaces a per-copy quote, an actual debit or a native rejection.
        // Engine quirk B1: OrderBuyAllTradeResourceAccesses under-pays or mis-routes
        // payouts when >= 2 unpurchased resource rows exist or the seller is a vassal
        // (VassalToLiege / VassalToExternal). Default enforceStrictB1PerResource=false
        // preserves Audit19 compatibility; callers may opt in to strict per-resource gating.
        // Engine quirk B12: reducing purchased resource access counts yields zero refund.
        public sealed class Basket
        {
            public decimal? Estimate;
            public string Reason;
            public int UnpurchasedResourceRowCount;
            public bool HasEngineB1PayoutQuirk;
            public bool ZeroRefundOnReduction = true;
            public bool CanRequest=>Estimate.HasValue && Reason==null;
        }

        private static bool IsVassalStateToken(string state) =>
            string.Equals(state, "VassalToLiege", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "VassalToExternal", StringComparison.OrdinalIgnoreCase);

        private static bool IsViewerVisibleVassalSeller(EmpireCompleteHumanView view, TradePartnerStateDto link)
        {
            var rels = view?.Diplomacy?.MajorRelations;
            if (rels == null || view.Meta == null || link == null) return false;
            MajorDiplomaticRelationDto match = null;
            for (int i = 0; i < rels.Count; i++)
            {
                var rel = rels[i];
                if (rel == null || !ReferenceEquals(rel.ExternalTrade, link)) continue;
                if (match != null) return false;
                match = rel;
            }
            if (match == null || match.OtherEmpireIndex == view.Meta.EmpireIndex ||
                !DiplomaticViewerRules.KnowsMajor(view.Meta, match.OtherEmpireIndex))
                return false;
            if (IsVassalStateToken(match.DiplomaticState))
                return true;
            var conflict = match.Conflict;
            return conflict != null &&
                   conflict.ViewerEmpireIndex == view.Meta.EmpireIndex &&
                   conflict.PartnerEmpireIndex == match.OtherEmpireIndex &&
                   (IsVassalStateToken(conflict.RelationState) || IsVassalStateToken(conflict.EffectiveState));
        }

        public static Basket Preview(EmpireCompleteHumanView view,TradePartnerStateDto link,string category) =>
            Preview(view, link, category, false);

        public static Basket Preview(
            EmpireCompleteHumanView view,
            TradePartnerStateDto link,
            string category,
            bool enforceStrictB1PerResource)
        {
            if (view?.Economy?.Resources==null || link?.Offers==null || !TradeBinding.CategoryVisible(link,category))
                return new Basket{Reason="The complete category is not visible. Select a revealed resource."};
            bool strategic=string.Equals(category,"Strategic",StringComparison.OrdinalIgnoreCase);
            if (!(strategic?link.IsStrategicTradeAllowed:link.IsLuxuryTradeAllowed))
                return new Basket{Reason="This category is not open to trade."};
            string missing="The current category quote is incomplete.";
            decimal sum=0;
            int unpurchasedRows=0;
            bool sellerIsVassal=IsViewerVisibleVassalSeller(view,link);
            bool open=false, locked=false;
            var keys=new HashSet<string>(StringComparer.Ordinal);
            foreach(var row in link.Offers)
            {
                if (row==null)
                    return new Basket{Reason=missing,UnpurchasedResourceRowCount=unpurchasedRows,HasEngineB1PayoutQuirk=unpurchasedRows>=2 || sellerIsVassal};
                if (row.IsStrategic!=strategic)continue;
                if (row.AvailableCount<0 || row.PurchasedCount<0 || string.IsNullOrWhiteSpace(row.ResourceType) ||
                    !keys.Add(row.ResourceType) || view.Economy.Resources.Count(res=>ResourceLedger.Visible(view,res) &&
                        res.IsStrategic==strategic && res.Name==row.ResourceName && res.MapResourceName==row.ResourceType)!=1)
                    return new Basket{Reason=missing,UnpurchasedResourceRowCount=unpurchasedRows,HasEngineB1PayoutQuirk=unpurchasedRows>=2 || sellerIsVassal};
                if (row.AvailableCount<=row.PurchasedCount)continue;
                open=true;
                unpurchasedRows++;
                if (row.IncreaseTradeFailures!="None")locked=true;
                if (row.MoneyCostExact is not decimal price || price<0)
                    return new Basket{Reason=missing,UnpurchasedResourceRowCount=unpurchasedRows,HasEngineB1PayoutQuirk=unpurchasedRows>=2 || sellerIsVassal};
                try {sum+=price*(row.AvailableCount-row.PurchasedCount);}
                catch (OverflowException){return new Basket{Reason=missing,UnpurchasedResourceRowCount=unpurchasedRows,HasEngineB1PayoutQuirk=unpurchasedRows>=2 || sellerIsVassal};}
            }
            bool hasB1Quirk=unpurchasedRows>=2 || sellerIsVassal;
            if (!open)
                return new Basket{Reason="No further copies are available.",UnpurchasedResourceRowCount=unpurchasedRows,HasEngineB1PayoutQuirk=hasB1Quirk};
            if (locked || link.TradeFailureFlags!="None")
                return new Basket{Estimate=sum,Reason="At least one selected offer is blocked.",UnpurchasedResourceRowCount=unpurchasedRows,HasEngineB1PayoutQuirk=hasB1Quirk};
            if (view.Economy.MoneyStockExact is not decimal cash)
                return new Basket{Estimate=sum,Reason="Your current treasury is unavailable.",UnpurchasedResourceRowCount=unpurchasedRows,HasEngineB1PayoutQuirk=hasB1Quirk};
            if (sum>cash)
                return new Basket{Estimate=sum,Reason="Insufficient funds for the complete category.",UnpurchasedResourceRowCount=unpurchasedRows,HasEngineB1PayoutQuirk=hasB1Quirk};
            if (enforceStrictB1PerResource && hasB1Quirk)
                return new Basket
                {
                    Estimate=sum,
                    Reason="Engine B1 payout quirk applies to this category buy-all (multiple unpurchased resources or vassal seller). Purchase each resource individually with trade_buy(resource=..., count=...).",
                    UnpurchasedResourceRowCount=unpurchasedRows,
                    HasEngineB1PayoutQuirk=true
                };
            return new Basket{Estimate=sum,Reason=null,UnpurchasedResourceRowCount=unpurchasedRows,HasEngineB1PayoutQuirk=hasB1Quirk};
        }

        public static string Review(TradePartnerStateDto partner, Dictionary<string,string> args) =>
            TradeBinding.Review(partner, args);

    }
}
