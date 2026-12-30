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
    public static class TradeBinding
    {
        public static int? LicenseCount(decimal? bought) =>
            bought.HasValue && bought.Value>=0m && bought.Value<=int.MaxValue &&
            decimal.Truncate(bought.Value)==bought.Value ? (int?)bought.Value : null;

        public static bool TryGetKnownTradePartner(
            EmpireCompleteHumanView view, int otherIndex, out TradePartnerStateDto trade, out bool isMinor)
        {
            trade = null;
            isMinor = false;
            var me = view?.Meta;
            var dip = view?.Diplomacy;
            if (me == null || dip == null || me.EmpireIndex < 0 || otherIndex < 0 || otherIndex == me.EmpireIndex)
                return false;
            if (DiplomaticViewerRules.KnowsMajor(me, otherIndex))
            {
                var peers = dip.MajorRelations?.FindAll(r => r != null && r.OtherEmpireIndex == otherIndex);
                if (peers == null || peers.Count != 1 || peers[0].ExternalTrade == null) return false;
                trade = peers[0].ExternalTrade;
                return true;
            }
            if (DiplomaticViewerRules.KnowsMinor(view, otherIndex))
            {
                var minors = dip.KnownMinorFactions?.FindAll(m => m != null && m.MinorEmpireIndex == otherIndex);
                if (minors == null || minors.Count != 1 || minors[0].ExternalTrade == null) return false;
                trade = minors[0].ExternalTrade;
                isMinor = true;
                return true;
            }
            return false;
        }

        // Deduplicates partner-level link upkeep across multiple resource rows sharing one buyer-seller exchange.
        public static decimal? SumUniquePartnerLinkUpkeep(IEnumerable<TradeRouteDetailDto> routes, int viewer)
        {
            if (routes == null || viewer < 0) return null;
            var seenPartners = new HashSet<int>();
            decimal total = 0m;
            bool any = false;
            foreach (var route in routes)
            {
                if (route == null || route.DestinationEmpireIndex != viewer ||
                    route.OriginEmpireIndex < 0 || route.OriginEmpireIndex == viewer)
                    continue;
                decimal? upkeep = route.PartnerLinkUpkeepExact ?? route.LinkUpkeepExact;
                if (!upkeep.HasValue) continue;
                if (upkeep.Value < 0m) return null;
                if (!seenPartners.Add(route.OriginEmpireIndex)) continue;
                try { total += upkeep.Value; }
                catch (OverflowException ex)
                {
                    System.Diagnostics.Trace.TraceWarning("TradeBinding.SumUniquePartnerLinkUpkeep overflow: " + ex.GetType().Name);
                    return null;
                }
                any = true;
            }
            return any ? (decimal?)total : null;
        }

        // Only a unique same-seat import matching the viewer's own visible market
        // and resource ledger can carry a current quote. The sale has no such quote.
        public static TradedResourceOfferDto ImportOffer(EmpireCompleteHumanView view,TradeRouteDetailDto route)
        {
            var me=view?.Meta;
            if (me==null || me.EmpireIndex<0 || route==null || route.DestinationEmpireIndex!=me.EmpireIndex ||
                view.Diplomacy?.TradeNetwork?.ViewerEmpireIndex!=me.EmpireIndex ||
                route.OriginEmpireIndex==me.EmpireIndex ||
                !TryGetKnownTradePartner(view,route.OriginEmpireIndex,out var partnerTrade,out _) ||
                string.IsNullOrWhiteSpace(route.ResourceType) || string.IsNullOrWhiteSpace(route.ResourceName))return null;
            var resource=ConstructionResources.Match(view.Economy?.Resources,new ResourceRequirementDto {
                ResourceName=route.ResourceType,ResourceDefinitionName=route.ResourceName });
            if (resource==null || resource.HaveGodAccess!=false)return null;
            var rows=partnerTrade.Offers?.FindAll(o=>o!=null && o.ResourceType==route.ResourceType);
            if (rows==null || rows.Count!=1 || rows[0].ResourceName!=resource.Name ||
                rows[0].IsStrategic!=resource.IsStrategic)return null;
            return rows[0];
        }

        public static void BindImportPrices(EmpireCompleteHumanView view)
        {
            var routes=view?.Diplomacy?.TradeNetwork?.ActiveTradeRoutes;
            if (routes==null)return;
            foreach (var route in routes)
            {
                if (route==null)continue;
                decimal? quote=ImportOffer(view,route)?.MoneyCostExact;
                route.SetupCostExact=quote>=0m ? quote : null;
            }
        }

        // Match the panel's bit test using the game's current mask. Trading may
        // be disabled on a visible row. Absence of the panel mask is unknown.
        public static bool VisibleInMarket(ulong flags,ulong? hiddenMask) =>
            hiddenMask.HasValue && (flags & hiddenMask.Value)==0;

        // ExternalPerEmpire is indexed by the counterparty. The engine never
        // fills the viewer's own slot, whose default struct can look like E0.
        public static bool TryPartner<T>(T[] rows,int viewer,int partner,Func<T,int> identity,out T result)
        {
            result=default;
            if(rows==null || identity==null || viewer<0 || viewer>=rows.Length ||
                partner<0 || partner>=rows.Length || viewer==partner || identity(rows[partner])!=partner)return false;
            result=rows[partner];
            return true;
        }

        public static List<TradedResourceOfferDto> Rows(TradePartnerStateDto partner, Dictionary<string,string> args)
        {
            var result=new List<TradedResourceOfferDto>();
            if (partner?.Offers==null) return result;
            bool one=args.TryGetValue("resourceType",out var raw);
            bool group=args.TryGetValue("buyAllCategory",out var category);
            if (one==group) return result;
            if (group)
            {
                bool strategic=string.Equals(category,"Strategic",StringComparison.OrdinalIgnoreCase);
                if (!strategic && !string.Equals(category,"Luxury",StringComparison.OrdinalIgnoreCase))return result;
                result.AddRange(partner.Offers.Where(row=>row.IsStrategic==strategic));
            }
            else
            {
                foreach (string token in (raw ?? "").Split(','))
                {
                    if (string.IsNullOrWhiteSpace(token))return new List<TradedResourceOfferDto>();
                    var selected=partner.Offers.FindAll(r=>string.Equals(token.Trim(),r.ResourceType,StringComparison.OrdinalIgnoreCase));
                    if (selected.Count!=1 || result.Contains(selected[0]))return new List<TradedResourceOfferDto>();
                    result.Add(selected[0]);
                }
            }
            return result.OrderBy(r=>r.ResourceType,StringComparer.Ordinal).ToList();
        }

        // Buy-all acts on the complete native category, not just the rows this
        // viewer happens to see. Its preview can also depend on hidden stock.
        public static bool CategoryVisible(TradePartnerStateDto link,string category)
        {
            if (link==null)return false;
            if (string.Equals(category,"Luxury",StringComparison.OrdinalIgnoreCase))
                return link.LuxuryCatalogVisible==true;
            return string.Equals(category,"Strategic",StringComparison.OrdinalIgnoreCase) &&
                link.StrategicCatalogVisible==true;
        }

        public static bool ScopedPreviews(TradePartnerStateDto link) =>
            link==null || (link.LuxuryCatalogVisible==true ||
                link.BuyAllLuxuriesUpkeep==null && link.BuyAllLuxuriesUpkeepExact==null) &&
                (link.StrategicCatalogVisible==true ||
                link.BuyAllStrategicsUpkeep==null && link.BuyAllStrategicsUpkeepExact==null);

        public static string ReviewedOrder(TradePartnerStateDto link,Dictionary<string,string> args,decimal? money)
        {
            if (!args.TryGetValue("buyAllCategory",out var category))return Review(link,args);
            if (!CategoryVisible(link,category) || !money.HasValue ||
                !(string.Equals(category,"Luxury",StringComparison.OrdinalIgnoreCase) ?
                    link.IsLuxuryTradeAllowed : link.IsStrategicTradeAllowed))return "";
            var rows=Rows(link,args);
            if (rows.Count==0 || !rows.Any(r=>r.AvailableCount>r.PurchasedCount) ||
                rows.Any(r=>r.AvailableCount>r.PurchasedCount && (r.IncreaseTradeFailures!="None" ||
                    !r.MoneyCostExact.HasValue)))return "";
            string data=Review(link,args);
            if (data=="")return "";
            using (var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(
                    data+"|"+ReviewNumber.Price(money)))).Replace("-","");
        }

        // A category order refers to every offer in the selected category at
        // dispatch. Match a freshly projected set, not a subset of old keys.
        public static bool MatchesReview(TradePartnerStateDto live,Dictionary<string,string> args,string expected)
        {
            return live!=null && args!=null && !string.IsNullOrWhiteSpace(expected) &&
                string.Equals(expected,Review(live,args),StringComparison.Ordinal);
        }

        public static string Review(TradePartnerStateDto partner, Dictionary<string,string> args)
        {
            var rows=Rows(partner,args);
            if (rows.Count==0)return "";
            var text=new StringBuilder();
            string Read(string k)=>args.TryGetValue(k,out var raw) ? raw : "";
            text.AppendFormat(CultureInfo.InvariantCulture,"{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}|{10}",
                Read("otherEmpireIndex"),Read("count"),Read("buyAllCategory"),partner.TradeFailureFlags,partner.IsLuxuryTradeAllowed,
                partner.IsStrategicTradeAllowed,ReviewNumber.Bits(partner.CurrentUpkeep),ReviewNumber.Bits(partner.IncreaseResourceUpkeep),ReviewNumber.Bits(partner.DecreaseResourceUpkeep),
                ReviewNumber.Bits(partner.BuyAllLuxuriesUpkeep),ReviewNumber.Bits(partner.BuyAllStrategicsUpkeep));
            // Bind all native maintenance quotes. Two neighboring raw prices
            // can round to the same Single even when the payable terms differ.
            text.Append('|').Append(string.Join("|",new[] {
                ReviewNumber.Price(partner.CurrentUpkeepExact),ReviewNumber.Price(partner.BaseUpkeepExact),
                ReviewNumber.Price(partner.UpkeepPreviewExact),ReviewNumber.Price(partner.IncreaseResourceUpkeepExact),
                ReviewNumber.Price(partner.DecreaseResourceUpkeepExact),ReviewNumber.Price(partner.BuyAllLuxuriesUpkeepExact),
                ReviewNumber.Price(partner.BuyAllStrategicsUpkeepExact)}));
            foreach (var x in rows)
                text.AppendFormat(CultureInfo.InvariantCulture,"|{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}",
                    x.ResourceType,x.AvailableCount,x.PurchasedCount,x.AffordableCount,ReviewNumber.Bits(x.MoneyCost)+"/"+ReviewNumber.Price(x.MoneyCostExact),x.IncreaseTradeFailures,
                    x.DecreaseTradeFailures,x.ResourceName);
            using (var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString()))).Replace("-","");
        }
    }
}
