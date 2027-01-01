using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    /// <summary>
    /// MR-19 (B1): Returns a non-blocking warning when a category buy-all order
    /// (<c>OrderBuyAllTradeResourceAccesses</c>) affects &gt;=2 increased offers or a known vassal seller,
    /// where native bug B1 distorts seller/liege payouts and logs hardcoded <c>DiplomaticParameter == 65</c>.
    /// </summary>
    private static bool IsB1VassalStateToken(string? state) =>
        string.Equals(state, "VassalToLiege", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(state, "VassalToExternal", StringComparison.OrdinalIgnoreCase);

    private static bool IsB1VassalSeller(
        EmpireCompleteHumanView? view,
        TradePartnerStateDto partner,
        int? otherEmpireIndex)
    {
        var rels = view?.Diplomacy?.MajorRelations;
        if (rels == null || view?.Meta == null) return false;
        MajorDiplomaticRelationDto? match = null;
        if (otherEmpireIndex.HasValue)
        {
            for (int i = 0; i < rels.Count; i++)
            {
                var r = rels[i];
                if (r == null || r.OtherEmpireIndex != otherEmpireIndex.Value) continue;
                if (match != null) return false;
                match = r;
            }
        }
        else
        {
            for (int i = 0; i < rels.Count; i++)
            {
                var r = rels[i];
                if (r == null || !ReferenceEquals(r.ExternalTrade, partner)) continue;
                if (match != null) return false;
                match = r;
            }
        }
        if (match == null || match.OtherEmpireIndex == view.Meta.EmpireIndex ||
            !DiplomaticViewerRules.KnowsMajor(view.Meta, match.OtherEmpireIndex))
            return false;
        if (IsB1VassalStateToken(match.DiplomaticState))
            return true;
        var conflict = match.Conflict;
        if (conflict == null) return false;
        if (view.Meta.EmpireIndex < 0) return false;
        // Align strictly with TradeSelection.cs:79-105 for Conflict state tokens, and enforce
        // strict exact seat scope on OwnerIsLiege/KnownPartnerLiege (fail closed on missing,
        // partial, or mismatched seat metadata — zero legacy (-1, -1) fallback).
        bool exactConflictScope = conflict.ViewerEmpireIndex == view.Meta.EmpireIndex &&
                                  conflict.PartnerEmpireIndex == match.OtherEmpireIndex;
        if (!exactConflictScope)
            return false;
        if (IsB1VassalStateToken(conflict.RelationState) || IsB1VassalStateToken(conflict.EffectiveState))
            return true;
        if (conflict.OwnerIsLiege == true)
            return true;
        return conflict.KnownPartnerLiege is int knownLiege &&
               knownLiege >= 0 &&
               knownLiege != match.OtherEmpireIndex &&
               DiplomaticViewerRules.KnowsMajor(view.Meta, knownLiege);
    }

    internal static string? FormatB1BuyAllWarningForCommand(
        GameActionCommandDto? cmd,
        EmpireCompleteHumanView? view)
    {
        if (cmd?.Parameters == null || view == null ||
            !string.Equals(cmd.ActionType, "trade_resource", StringComparison.OrdinalIgnoreCase) ||
            !cmd.Parameters.TryGetValue("buyAllCategory", out string? category) ||
            string.IsNullOrWhiteSpace(category) ||
            !int.TryParse(cmd.Parameters.GetValueOrDefault("otherEmpireIndex"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int seller))
            return null;
        if (!TradeBinding.TryGetKnownTradePartner(view, seller, out var partner, out _) || partner == null)
            return null;
        return FormatB1BuyAllWarning(view, partner, category, seller);
    }

    public static string? FormatB1BuyAllWarning(
        EmpireCompleteHumanView? view,
        TradePartnerStateDto? partner,
        string? category,
        int? otherEmpireIndex = null)
    {
        if (partner?.Offers == null || string.IsNullOrWhiteSpace(category)) return null;
        bool strategic = string.Equals(category, "Strategic", StringComparison.OrdinalIgnoreCase);
        if (!strategic && !string.Equals(category, "Luxury", StringComparison.OrdinalIgnoreCase)) return null;
        var preview = view != null ? TradeSelection.Preview(view, partner, category) : null;
        int increaseCount = preview?.UnpurchasedResourceRowCount is > 0
            ? preview.UnpurchasedResourceRowCount
            : partner.Offers.Count(r =>
                r != null && r.IsStrategic == strategic && r.AvailableCount > r.PurchasedCount);
        bool vassalSeller = (preview?.HasEngineB1PayoutQuirk == true && increaseCount < 2) ||
            IsB1VassalSeller(view, partner, otherEmpireIndex);
        if (preview?.HasEngineB1PayoutQuirk != true && increaseCount < 2 && !vassalSeller) return null;
        string trigger = increaseCount >= 2 && vassalSeller
            ? $"{increaseCount} increased offers and vassal-linked seller"
            : increaseCount >= 2
                ? $"{increaseCount} increased offers"
                : "vassal-linked seller";
        return $"WARNING [TradeB1BuyAllPayoutQuirk]: `OrderBuyAllTradeResourceAccesses` ({category}, {trigger}) may trigger native bug B1 (seller/liege payout distortion on >=2 resources or vassal sellers; logs hardcoded `DiplomaticParameter == 65`). Prefer per-resource `trade_buy(op=\"buy\", resource=..., count=...)` via `OrderSetTradeResourceAccessCount`.";
    }

    private static string? ValidateTrade(EmpireCompleteHumanView view, Dictionary<string,string> p, string act)
    {
        bool live=PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion);
        switch (act)
        {
            case "trade_resource":
            {
                if (!int.TryParse(p.GetValueOrDefault("otherEmpireIndex"), out int otherIdx))
                    return "ERROR [MissingEmpireId]: `empireId` is required for `trade_buy`.";
                var rel = view.Diplomacy.MajorRelations?.FirstOrDefault(r => r != null && r.OtherEmpireIndex == otherIdx);
                var minor = rel == null && DiplomaticViewerRules.KnowsMinor(view, otherIdx)
                    ? view.Diplomacy.KnownMinorFactions?.FirstOrDefault(m => m != null && m.MinorEmpireIndex == otherIdx)
                    : null;
                if (rel == null && minor == null)
                    return $"ERROR [UnknownEmpire]: You have not met Empire #{otherIdx}.";
                var partnerTrade = rel != null ? rel.ExternalTrade : minor!.ExternalTrade;
                if (live && p.ContainsKey("buyAllCategory"))
                {
                    var partner=partnerTrade;
                    if (partner==null || p.ContainsKey("count") || p.ContainsKey("resourceType"))
                        return "ERROR [TradeSelection]: No current group quote. Select a listed category by itself.";
                    if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19))
                    {
                        var preview=TradeSelection.Preview(view,partner,p["buyAllCategory"]);
                        if (!preview.CanRequest)
                        {
                            string? b1Warn = FormatB1BuyAllWarning(view, partner, p["buyAllCategory"], otherIdx);
                            return "ERROR [TradeOfferBlocked] " + preview.Reason + (b1Warn != null ? " " + b1Warn : string.Empty);
                        }
                        var quote=TradeBinding.ReviewedOrder(partner,p,view.Economy.MoneyStockExact);
                        if (quote=="" || quote!=p.GetValueOrDefault("quote"))
                            return "ERROR [TradeSelection] Recheck the current category and your balance.";
                        // MR-19/MR-20 (B1): Keep valid category orders (including 2-row Audit19 baskets) allowed;
                        // TradeEvidence and ExecuteAsync emit FormatB1BuyAllWarning(...) live as non-blocking guidance.
                        _ = preview.HasEngineB1PayoutQuirk;
                        return null;
                    }
                    var rows=TradeSelection.Rows(partner,p);
                    if (!rows.Any(r=>r.PurchasedCount<int.MaxValue && TradeSelection.CanAdjust(r,r.PurchasedCount+1)))
                        return "ERROR [TradeOfferBlocked]: This category has no affordable additional copies available to you.";
                }
                if (!live && rel != null && rel.ActiveAgreements?.Contains("ForbidNewTrade", StringComparison.OrdinalIgnoreCase) == true)
                    return $"ERROR [TradeForbiddenByTreaty]: Active agreements with Empire #{otherIdx} (`{rel.ActiveAgreements}`) forbid new trade licenses; propose `ProposeEconomicalAgreement` via `diplomacy` first.";

                string rawRes = (p.GetValueOrDefault("resourceType") ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(rawRes) && !p.ContainsKey("buyAllCategory"))
                    return "ERROR [TradeSelection] Supply one current resource or an explicit category.";
                if (!string.IsNullOrEmpty(rawRes))
                {
                    // Live orders carry the exact ResourceType from the selected partner's quote.
                    // Normalizing a numeric suffix can select a different license on this map.
                    var matches=live ? partnerTrade?.Offers?.Where(o=>o.ResourceType==rawRes).Take(2).ToArray() : null;
                    string normId = live ? (matches?.Length==1 ? matches[0].ResourceName : rawRes) :
                        OfficialEnglishLocalization.NormalizeInternalResourceId(rawRes);
                    var resDto = live ? null : view.Economy.Resources.FirstOrDefault(r =>
                        OfficialEnglishLocalization.NormalizeInternalResourceId(r.Name).Equals(normId, StringComparison.OrdinalIgnoreCase) ||
                        r.Name.Equals(rawRes, StringComparison.OrdinalIgnoreCase));
                    string agrStr = rel?.ActiveAgreements ?? string.Empty;
                    bool strategicAllowed = (partnerTrade?.IsStrategicTradeAllowed == true) ||
                                            agrStr.Contains("AllResourceTrade", StringComparison.OrdinalIgnoreCase) ||
                                            agrStr.Contains("FreeTrade", StringComparison.OrdinalIgnoreCase) ||
                                            (rel != null && string.Equals(rel.DiplomaticState, "Alliance", StringComparison.OrdinalIgnoreCase));
                    if (!live && rel != null && resDto != null && resDto.IsStrategic && !strategicAllowed)
                    {
                        return $"ERROR [StrategicTradeRequiresAllResourceAgreement]: `{normId}` is a Strategic resource, and your current economical treaty with Empire #{otherIdx} (`{rel.ActiveAgreements}`) only permits Luxury trade (`LuxuryTrade`, `StrategicAllowed=False`). Propose upgrading your economical treaty to **`AllResourceTrade`** (ladder: `LuxuryTrade -> AllResourceTrade -> FreeTrade`) via `diplomacy(empireId={otherIdx}, action=\"ProposeEconomicalAgreement\")` first.";
                    }

                    var offer = live ? (matches?.Length==1 ? matches[0] : null) : partnerTrade?.Offers?.FirstOrDefault(o =>
                        string.Equals(o.ResourceType, rawRes, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(OfficialEnglishLocalization.NormalizeInternalResourceId(o.ResourceName), normId, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(OfficialEnglishLocalization.NormalizeInternalResourceId(o.ResourceType), normId, StringComparison.OrdinalIgnoreCase));
                    if (offer == null)
                        return $"ERROR [TradeOfferNotFound]: No matching trade offer is visible with Empire #{otherIdx}. Refresh `view_panel(tab=\"trade\", targetId=\"{otherIdx}\")`.";
                    {
                        if (!int.TryParse(p.GetValueOrDefault("count"),NumberStyles.None,CultureInfo.InvariantCulture,out int targetCount))
                            return "ERROR [InvalidTradeCount] Supply the TOTAL to keep.";
                        string rLabel = OfficialEnglishLocalization.FormatDefinitionLabel(offer.LocalizedName, normId);
                        if (targetCount == offer.PurchasedCount)
                        {
                            string nextHint = live && (offer.PurchasedCount==int.MaxValue ||
                                !TradeSelection.CanAdjust(offer,offer.PurchasedCount+1))
                                ? "review additional supply, affordability and the current buy flag first"
                                : live && partnerTrade is {RoadStatus:"Destroyed" or "Suspended"}
                                ? $"check delivery and costs first (Road={partnerTrade.RoadStatus}, delivery may be zero)"
                                : offer.AvailableCount > offer.PurchasedCount
                                ? $"pass `count={offer.PurchasedCount + 1}` with `op=\"buy\"` to buy 1 additional license"
                                : "all available copies from this partner are already purchased";
                            string cancellation=live && !TradeSelection.CanAdjust(offer,0)
                                ? "Check the current Cancel flag. Reductions, when allowed, give 0% refund (B12)."
                                : "For zero choose `op=\"reduce\"` and `count=0` — 0% refund (B12).";
                            return $"ERROR [TradeCountEqualsCurrent] You already hold `PurchasedCount={offer.PurchasedCount}` of {rLabel} from Empire #{otherIdx} (`AvailableCount={offer.AvailableCount}`). Use the new **TOTAL**. For an increase {nextHint}. {cancellation}";
                        }
                        if (targetCount > offer.PurchasedCount && targetCount > offer.AvailableCount)
                        {
                            return $"ERROR [TradeCountExceedsAvailable]: Requested total `count={targetCount}` for {rLabel} from Empire #{otherIdx} exceeds `AvailableCount={offer.AvailableCount}` (currently `PurchasedCount={offer.PurchasedCount}`).";
                        }
                        if (targetCount > offer.PurchasedCount &&
                            !string.IsNullOrWhiteSpace(offer.IncreaseTradeFailures) &&
                            !offer.IncreaseTradeFailures.Equals("None", StringComparison.OrdinalIgnoreCase))
                        {
                            return $"ERROR [TradeOfferBlocked]: Cannot increase {rLabel} from Empire #{otherIdx} (`Purchased={offer.PurchasedCount} -> {targetCount}`, `Avail={offer.AvailableCount}`) — EngineFailureFlags=`{offer.IncreaseTradeFailures}` (UnitCost=`{DiplomacyNumbers.UnitPrice(offer)}` Money, Treasury=`{TradeBalance(view)}`).";
                        }
                        int effectiveAffordable = TradeSelection.EffectiveAffordableCount(offer);
                        if (live &&
                            (targetCount<0 || (targetCount>offer.PurchasedCount && targetCount-offer.PurchasedCount>effectiveAffordable)))
                            return $"ERROR [TradeBudget]: Purchased={offer.PurchasedCount}, affordable additional copies={effectiveAffordable}, requested total={targetCount}, unit price={DiplomacyNumbers.UnitPrice(offer)}, treasury={TradeBalance(view)}. Select a valid total.";
                        if (targetCount < offer.PurchasedCount &&
                            (live || !string.IsNullOrWhiteSpace(offer.DecreaseTradeFailures)) &&
                            !string.Equals(offer.DecreaseTradeFailures,"None", StringComparison.OrdinalIgnoreCase))
                        {
                            return $"ERROR [TradeCancelBlocked]: Cannot reduce/cancel {rLabel} from Empire #{otherIdx} (`Purchased={offer.PurchasedCount} -> {targetCount}`) — EngineFailureFlags=`{offer.DecreaseTradeFailures}`. Note: license reduction yields 0% refund (B12) when allowed.";
                        }
                    }
                }
                break;
            }

            case "clear_bought_trade":
                return "ERROR [UnsupportedPlayerAction] Select one resource and an explicit total (B2: `clear_bought_trade` is permanently blocked; license reduction yields 0% refund (B12)).";

        }
        return null;
    }
}
