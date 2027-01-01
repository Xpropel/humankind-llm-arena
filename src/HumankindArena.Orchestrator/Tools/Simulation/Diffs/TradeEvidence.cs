using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static EmpireResourceStateDto? SelectedResource(EmpireCompleteHumanView v,TradedResourceOfferDto row)
    {
        if (string.IsNullOrWhiteSpace(row.ResourceType) || string.IsNullOrWhiteSpace(row.ResourceName))return null;
        var hits=v.Economy.Resources.Where(r=>ResourceLedger.Visible(v,r) &&
            r.MapResourceName==row.ResourceType && r.Name==row.ResourceName && r.IsStrategic==row.IsStrategic)
            .Take(2).ToArray();
        return hits is [var selected] ? selected : null;
    }

    private static string TradeDelta(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        TradedResourceOfferDto old,TradedResourceOfferDto fresh,decimal? firstQuote=null,bool verifiedBatch=false,
        bool clearedDelivery=false)
    {
        string Delivery(TradedResourceOfferDto r)=>r.Received()?.ToString(CultureInfo.InvariantCulture)??"unknown";
        var prior=SelectedResource(before,old);
        var current=SelectedResource(after,fresh);
        string key=prior!=null && current!=null ? old.ResourceName+" ("+old.ResourceType+")" : old.ResourceType;
        string total=prior!=null && current!=null ? $" | Own total access for {old.ResourceName}="+
            ResourceLedger.Total(prior)+" -> "+ResourceLedger.Total(current) : "";
        string earlier=firstQuote.HasValue || verifiedBatch?"0":Delivery(old);
        string currentDelivery=clearedDelivery?"0":Delivery(fresh);
        string detail=firstQuote is decimal quote?
            FormattableString.Invariant($" | First license quote {quote:G29} Money. Partner upkeep is shared across this link"):"";
        return $"{key} Bought={old.PurchasedCount}->{fresh.PurchasedCount}"+
            $" | Received from this seller={earlier} -> {currentDelivery}"+total+detail;
    }

    // MR-19: License reductions always yield 0% refund (B12). Never rely on native
    // numberOfTradePerResourceType[] for receipts — verify strictly via per-offer
    // PurchasedCount or the same-order ObservedLicenseChange receipt.
    private static (bool VerifiedOk,string Feedback)? TradeEvidence(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var args=cmd.Parameters;
        bool basket=args.TryGetValue("buyAllCategory",out string? group);
        string expected=basket?"OrderBuyAllTradeResourceAccesses":"OrderSetTradeResourceAccessCount";
        if (!BoundNativeChange(cmd,ticket,expected,before,after) ||
            !int.TryParse(args.GetValueOrDefault("otherEmpireIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int seller) ||
            seller==before.Meta.EmpireIndex || !DiplomaticViewerRules.KnowsTradePartner(before,seller) ||
            !DiplomaticViewerRules.KnowsTradePartner(after,seller) || args.Count!=(basket?3:4) ||
            !args.TryGetValue("quote",out string? stamp) || string.IsNullOrWhiteSpace(stamp))return null;
        TradePartnerStateDto? Partner(EmpireCompleteHumanView v) =>
            TradeBinding.TryGetKnownTradePartner(v,seller,out var partnerTrade,out _) ? partnerTrade : null;
        var old=Partner(before);var fresh=Partner(after);
        if (old?.Offers==null || fresh?.Offers==null || old.Offers.Any(r=>r==null) || fresh.Offers.Any(r=>r==null) ||
            TradeBinding.ReviewedOrder(old,args,before.Economy.MoneyStockExact)!=stamp)return null;

        var items=TradeBinding.Rows(old,args);
        var latest=TradeBinding.Rows(fresh,args);
        if (ticket.ObservedLicenseChange is {} receipt)
        {
            // A zero-supply item vanishes when its last license is cancelled.
            // Absence alone, a treasury delta or another seller cannot stand
            // in for the exact native purchase count before and after processing.
            if (!PlayerViewBoundary.MatchesLicense(before.Meta.EmpireIndex,before.Meta.Turn,cmd,ticket) ||
                receipt.GameId!=before.Meta.GameId || receipt.LoadId!=before.Meta.LoadId ||
                items.Count!=1 || items[0].PurchasedCount!=receipt.PreviousPurchasedCount ||
                items[0].ResourceName!=receipt.ResourceName || items[0].ResourceType!=receipt.ResourceType ||
                !TradeSelection.CanAdjust(items[0],0))return null;
            var priorRes=SelectedResource(before,items[0]);
            var afterRes=SelectedResource(after,items[0]);
            if (priorRes==null || afterRes==null)return null;
            if (latest.Count==0)
            {
                if (fresh.Offers.Any(x=>x.ResourceType==receipt.ResourceType || x.ResourceName==receipt.ResourceName))return null;
                string totalAccess=ResourceLedger.Total(priorRes)+" -> "+ResourceLedger.Total(afterRes);
                string removedIncome=DiplomacyNumbers.Signed(DiplomacyNumbers.Money(before))+" -> "+DiplomacyNumbers.Signed(DiplomacyNumbers.Money(after));
                string removedLink=DiplomacyNumbers.UpkeepChange(DiplomacyNumbers.Link(before,seller),DiplomacyNumbers.Link(after,seller));
                string removedUpkeep=DiplomacyNumbers.UpkeepChange(EnginePanelInspector.ExactTotalTradeUpkeep(before),
                    EnginePanelInspector.ExactTotalTradeUpkeep(after));
                return (true,$"Trade license with Empire #{seller}, {receipt.ResourceType} ({receipt.ResourceName}). "+
                    $"Buyer count {receipt.PreviousPurchasedCount} -> {receipt.PurchasedCount} in the selected order (0% refund, B12). "+
                    $"The refreshed menu no longer lists this item. Current deliveries are unreported. "+
                    $"TotalAccess={totalAccess}, MoneyNet={removedIncome}/t, PartnerLinkUpkeep(E{seller})={removedLink}, EmpireTotalTradeUpkeep={removedUpkeep}.{FormatMoneyBreakdownShifts(before,after)}");
            }
        }
        if (items.Count==0 ||
            items.Select(x=>x.ResourceType).Distinct(StringComparer.Ordinal).Count()!=items.Count ||
            latest.Select(x=>x.ResourceType).Distinct(StringComparer.Ordinal).Count()!=latest.Count)return null;
        int? count=null;
        if (basket)
        {
            if (!TradeBinding.CategoryVisible(fresh,group) ||
                !TradeSelection.Preview(before,old,group).CanRequest)return null;
        }
        else if (items.Count!=1 || latest.Count!=1 || !int.TryParse(args.GetValueOrDefault("count"),NumberStyles.None,
            CultureInfo.InvariantCulture,out int requested) || !TradeSelection.CanAdjust(items[0],requested))return null;
        else count=requested;
        // The category order sets every purchased count to the corresponding
        // supply. One unconfirmed line makes the whole receipt uncertain.
        var rows=new List<string>();
        bool anyReduction=false;
        bool observedBrokenRoad=false;
        // A basket also contains unchanged licenses. Only a verified increase on
        // this specific row can carry a delivery or cancellation observation.
        string RoadReading(TradedResourceOfferDto prior,TradedResourceOfferDto purchased)
        {
            if (purchased.PurchasedCount<=prior.PurchasedCount ||
                fresh.RoadStatus is not ("Suspended" or "Destroyed") || !ConsistentNativeResult(ticket))return "";
            observedBrokenRoad=true;
            bool frozen=fresh.RoadStatus=="Suspended" && fresh.HasSharedResourcesDescriptor!=true &&
                purchased is {IsSharedExchange:false,SharedCount:0,ExchangeRoadStatus:"Suspended",
                    NativeDeliveredAccessCount:0m,ValidAccesses.Count:0,FrozenAccesses:[{Value:>0}]} &&
                purchased.Received()==0;
            var flags=purchased.DecreaseTradeFailures?.Split(',',StringSplitOptions.TrimEntries);
            bool blocked=flags!=null && flags.Contains("TradeLinkSuspended") && !flags.Contains("None");
            return (frozen?" | frozen at 0 delivered access":"")+
                (blocked?" | Cancel blocked (TradeLinkSuspended)":"");
        }
        if (basket)
        {
            var latestByType=latest.ToDictionary(x=>x.ResourceType,StringComparer.Ordinal);
            int matchedLatest=0;
            foreach (var a in items)
            {
                if (latestByType.TryGetValue(a.ResourceType,out var b))
                {
                    matchedLatest++;
                    if (a.ResourceName!=b.ResourceName || a.IsStrategic!=b.IsStrategic ||
                        a.PurchasedCount<0 || b.PurchasedCount<0 || b.PurchasedCount!=a.AvailableCount ||
                        SelectedResource(before,a)==null || SelectedResource(after,b)==null)return null;
                    if (b.PurchasedCount<a.PurchasedCount)anyReduction=true;
                    if (a.PurchasedCount!=b.PurchasedCount)rows.Add(TradeDelta(before,after,a,b)+RoadReading(a,b));
                }
                else
                {
                    if (a.AvailableCount!=0 || a.PurchasedCount<=0 ||
                        fresh.Offers.Any(x=>x.ResourceType==a.ResourceType))return null;
                    var priorRes=SelectedResource(before,a);
                    var afterRes=SelectedResource(after,a);
                    if (priorRes==null || afterRes==null)return null;
                    anyReduction=true;
                    string deliveryBefore=a.Received()?.ToString(CultureInfo.InvariantCulture)??"unknown";
                    rows.Add($"{a.ResourceName} ({a.ResourceType}) Bought={a.PurchasedCount}->0"+
                        $" | Received from this seller={deliveryBefore} -> unreported"+
                        $" | Own total access for {a.ResourceName}={ResourceLedger.Total(priorRes)} -> {ResourceLedger.Total(afterRes)}");
                }
            }
            if (matchedLatest!=latestByType.Count)return null;
        }
        else
        {
            var a=items[0];var b=latest[0];
            if (a.ResourceType!=b.ResourceType || a.ResourceName!=b.ResourceName || a.IsStrategic!=b.IsStrategic ||
                a.PurchasedCount<0 || b.PurchasedCount<0 || b.PurchasedCount!=count ||
                SelectedResource(before,a)==null || SelectedResource(after,b)==null)return null;
            if (b.PurchasedCount<a.PurchasedCount)anyReduction=true;
            if (a.PurchasedCount!=b.PurchasedCount){
                decimal? quote=ConsistentNativeResult(ticket)?FirstTradeDelivery.VerifiedQuote(before,after,seller,a,b):null;
                bool batch=a.PurchasedCount==0 && b.PurchasedCount>1;
                string extra=quote==null && (batch || a.PurchasedCount>0) && ConsistentNativeResult(ticket)?
                    AdditionalTradeQuote(before,after,seller,a,b,batch):"";
                bool cleared=count==0 && ticket.ObservedLicenseChange!=null && ConsistentNativeResult(ticket) &&
                    ExplicitDeliveryZero(before,after,seller,a,b);
                rows.Add(TradeDelta(before,after,a,b,quote,batch && extra.Length!=0,cleared)+extra+RoadReading(a,b));
            }
        }
        if (rows.Count==0)return null;
        string treasury=TradeBalance(before)+" -> "+TradeBalance(after);
        string income=DiplomacyNumbers.Signed(DiplomacyNumbers.Money(before))+" -> "+DiplomacyNumbers.Signed(DiplomacyNumbers.Money(after));
        string link=DiplomacyNumbers.UpkeepChange(DiplomacyNumbers.Link(before,seller),DiplomacyNumbers.Link(after,seller));
        string upkeep=DiplomacyNumbers.UpkeepChange(EnginePanelInspector.ExactTotalTradeUpkeep(before),
            EnginePanelInspector.ExactTotalTradeUpkeep(after));
        string refundNote=anyReduction ? " License reduction yields 0% refund (B12)." : "";
        string frozenRoadNote=observedBrokenRoad
            ? $" Note: Partner road is {fresh.RoadStatus} ({fresh.TradeFailureFlags})."
            : string.Empty;
        string b1Warn=basket ? (FormatB1BuyAllWarning(before,old,group,seller) ?? string.Empty) : string.Empty;
        string b1Note=b1Warn.Length>0 ? " "+b1Warn : string.Empty;
        return (true,$"Trade licenses with Empire #{seller}: {string.Join("; ", rows)}. "+
            $"Treasury={treasury} (all changes), MoneyNet={income}/t, PartnerLinkUpkeep(E{seller})={link}, EmpireTotalTradeUpkeep={upkeep}.{refundNote}{FormatMoneyBreakdownShifts(before,after)}{frozenRoadNote}{b1Note}");
    }

    private static string FormatMoneyBreakdownShifts(EmpireCompleteHumanView before, EmpireCompleteHumanView after)
    {
        static Dictionary<string, decimal> Sum(List<PropertyBreakdownLineDto>? lines)
        {
            var map = new Dictionary<string, decimal>(StringComparer.Ordinal);
            if (lines == null) return map;
            foreach (var line in lines)
            {
                if (line == null) continue;
                decimal? val = line.GainExact ?? (line.Gain is float f && float.IsFinite(f) ? (decimal)f : (decimal?)null);
                if (!val.HasValue) continue;
                string key = string.IsNullOrWhiteSpace(line.Label)
                    ? (!string.IsNullOrWhiteSpace(line.DescriptorName) ? line.DescriptorName : "Unknown")
                    : line.Label.Trim();
                if (!string.IsNullOrWhiteSpace(line.BaseValue)) key = $"{key}/{line.BaseValue.Trim()}";
                map[key] = map.TryGetValue(key, out decimal prev) ? prev + val.Value : val.Value;
            }
            return map;
        }
        var bMap = Sum(before.Economy?.MoneyBreakdown);
        var aMap = Sum(after.Economy?.MoneyBreakdown);
        if (bMap.Count == 0 || aMap.Count == 0) return string.Empty;
        var deltas = new List<(string Key, decimal Before, decimal After, decimal Delta)>();
        foreach (string key in bMap.Keys.Union(aMap.Keys, StringComparer.Ordinal))
        {
            decimal bv = bMap.TryGetValue(key, out decimal bx) ? bx : 0m;
            decimal av = aMap.TryGetValue(key, out decimal ax) ? ax : 0m;
            if (av != bv) deltas.Add((key, bv, av, av - bv));
        }
        if (deltas.Count == 0) return string.Empty;
        var top = deltas.OrderByDescending(d => Math.Abs(d.Delta)).ThenBy(d => d.Key, StringComparer.Ordinal).Take(4)
            .Select(d => FormattableString.Invariant($"{d.Key} {d.Before:G29}->{d.After:G29} ({d.Delta:+0.############################;-0.############################;0})"));
        return $" MoneyBreakdownShifts=[{string.Join("; ", top)}] (other component changes are concurrent empire shifts, not guaranteed order savings).";
    }

    private static string TradeBalance(EmpireCompleteHumanView v) =>
        TreasuryReading.Stock(BalanceReading.Money(v.Economy));
}
