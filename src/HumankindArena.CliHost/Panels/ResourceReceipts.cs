using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    public static string ResourceReceiptText(EmpireCompleteHumanView view, EmpireResourceStateDto row, bool compact, bool omitZeroChannels = false)
    {
        string sep = compact ? ", " : " | ";
        if (!ResourceLedger.Visible(view,row))return compact ? "" : sep+"Access sources unavailable";
        if (row.Receipt is not { } value || !row.HasAppeared || !row.IsDiscovered || row.HaveGodAccess==true ||
            !value.Fits(row.TotalAccessCount))
        {
            return compact ? "" : sep + "Access sources unavailable";
        }
        if (compact)
            return sep + $"ReceivedForeign=`{value.Foreign}`";
        decimal accounted = (decimal)value.Cities + value.Outposts + value.Foreign + value.Spy + value.Leech
            + (value.UnlockedBonusAccess is decimal ub ? ub : 0m) + (value.GameDifficultyAccess is decimal gd ? gd : 0m);
        decimal? other = ResourceLedger.Access(row)-accounted;
        bool current=ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20);
        var parts=new List<string>(7);
        if (!omitZeroChannels || value.Cities!=0)parts.Add($"Cities=`{value.Cities}`");
        if (!omitZeroChannels || value.Outposts!=0)parts.Add($"Outposts=`{value.Outposts}`");
        if (!omitZeroChannels || value.Foreign!=0)parts.Add($"Foreign=`{value.Foreign}`");
        if (!current && parts.Count==0)parts.Add("0");
        if (value.Spy!=0)parts.Add($"Spy=`{value.Spy}`");
        if (value.Leech!=0)parts.Add($"Leech=`{value.Leech}`");
        if (value.UnlockedBonusAccess is decimal unlocked && unlocked!=0m)
            parts.Add($"UnlockedBonus=`{unlocked.ToString("G29", System.Globalization.CultureInfo.InvariantCulture)}`");
        if (value.GameDifficultyAccess is decimal diff && diff!=0m)
            parts.Add($"GameDifficulty=`{diff.ToString("G29", System.Globalization.CultureInfo.InvariantCulture)}`");
        // The two optional department reads can fail independently. Do not
        // let omission stand for zero on a compact channel list.
        if (current && (value.UnlockedBonusAccess==null || value.GameDifficultyAccess==null))
            parts.Add(value.GameDifficultyAccess!=null?"UnlockedBonus unknown":
                value.UnlockedBonusAccess!=null?"GameDifficulty unknown":"Bonuses unknown");
        if (other > 0) parts.Add($"Unattributed=`{other:G29}`");
        if (other < 0) parts.Add("breakdown exceeds ledger");
        string text="Received("+(parts.Count>0?string.Join(", ",parts):"0");
        // The UI excludes frozen rows from its city/outpost totals. The empire
        // stock is independent. Show a matching difference without adding it back.
        if (VisibleFrozenSubtotal(view, value, out var frozenSources, out long frozenOutpost) is long frozen && frozen > 0)
        {
            string where = frozenSources.Count > 0
                ? $" [{string.Join("; ", frozenSources)} — excluded from Produced/TotalAccess]"
                : string.Empty;
            text += $", Visible frozen subtotal=`{frozen}` (client){where}";
            if (frozenOutpost > 0)
                text += $", FrozenOutpostAccess=`{frozenOutpost}` (excluded from active TotalAccess)";
            if (other == frozen) text += ", same size as the ledger gap";
            text += ", do not add to TotalAccess";
        }
        static string Sources(string name, List<SettlementResourceSourceDto>? sources)
        {
            if (sources == null || sources.Count == 0) return "";
            var grouped = new List<(ulong Guid, bool Frozen, long Value, long Leeched)>(sources.Count);
            var indexByKey = new Dictionary<(ulong, bool), int>();
            foreach (var s in sources)
            {
                if (s == null) continue;
                var key = (s.SettlementGuid, s.Frozen);
                if (indexByKey.TryGetValue(key, out int idx))
                {
                    var cur = grouped[idx];
                    grouped[idx] = (cur.Guid, cur.Frozen, cur.Value + s.Value, cur.Leeched + s.LeechedResources);
                }
                else
                {
                    indexByKey[key] = grouped.Count;
                    grouped.Add((s.SettlementGuid, s.Frozen, s.Value, s.LeechedResources));
                }
            }
            if (grouped.Count == 0) return "";
            return $", {name}=[" + string.Join(", ", grouped.Select(s =>
                $"{s.Guid}:{s.Value}" +
                (s.Leeched != 0 ? $" leeched={s.Leeched}" : string.Empty) +
                (s.Frozen ? " FROZEN" : string.Empty))) + "]";
        }
        return sep + text + Sources("Cities", value.AccessesFromCities) + Sources("Outposts", value.AccessesFromOutposts) + ")";
    }

    private static long? VisibleFrozenSubtotal(EmpireCompleteHumanView view, ResourceReceiptDto receipt, out List<string> frozenSources, out long frozenOutpost)
    {
        var collected = new List<string>();
        frozenSources = collected;
        frozenOutpost = 0;
        if (view.Settlements == null || receipt.AccessesFromCities == null || receipt.AccessesFromOutposts == null)
            return null;
        long total = 0;
        long outpostTotal = 0;
        bool InspectList(List<SettlementResourceSourceDto> list, bool isOutpost)
        {
            foreach (var source in list)
            {
                if (source == null || source.SettlementGuid == 0 || source.Value < 0 || source.Value == int.MaxValue)
                    return false;
                var matches = view.Settlements.Where(s => s != null && s.SettlementGuid == source.SettlementGuid).Take(2).ToList();
                if (matches.Count != 1) return false;
                if (source.Frozen)
                {
                    total += source.Value;
                    if (isOutpost) outpostTotal += source.Value;
                    string sName = MapIdentity.Name(matches[0].Name, $"Settlement_{source.SettlementGuid}");
                    collected.Add($"Frozen={source.Value} at {sName} ({source.SettlementGuid})");
                }
            }
            return true;
        }
        if (!InspectList(receipt.AccessesFromCities, false) || !InspectList(receipt.AccessesFromOutposts, true))
            return null;
        frozenOutpost = outpostTotal;
        return total;
    }

    internal static (string? SharedManufactoryTech, string? SharedRequiredShare) DetectSharedLuxuryManufactoryMetadata(
        EmpireCompleteHumanView view,
        IReadOnlyList<EmpireResourceStateDto> expandedResources)
    {
        var techCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var shareCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in expandedResources)
        {
            if (item == null || item.IsStrategic || !item.HasAppeared) continue;
            string wDef = ReferenceEquals(item, WondrousResource(item.WondrousDefinitionName, view))
                ? item.WondrousDefinitionName : "";
            bool hasWondrousOwner = item.IsWondrous == true ||
                item.WondrousOwnerEmpireIndex == view.Meta!.EmpireIndex ||
                (item.WondrousOwnerEmpireIndex is int o && DiplomaticViewerRules.KnowsMajor(view.Meta, o));
            bool hasSupremacyEvidence = item.HasResourceSupremacy.HasValue || item.WorldTotalDepositsCount.HasValue ||
                item.SupremacyRequiredCount.HasValue || item.SupremacyConstructionMinimum.HasValue;
            if (string.IsNullOrWhiteSpace(wDef) && !hasWondrousOwner && !hasSupremacyEvidence) continue;
            if (hasWondrousOwner) continue;
            int? worldAccess = ResourceLedger.WorldAccess(view, item);
            bool noMapDeposits = worldAccess == 0 && item.HasResourceSupremacy != true;
            if (noMapDeposits) continue;
            if (wDef.Length > 0 || item.WondrousTechnologyResearched.HasValue || item.WondrousTechnologyKnown.HasValue)
            {
                string knownTag = item.WondrousTechnologyKnown.HasValue ? $" known={item.WondrousTechnologyKnown.Value}" : string.Empty;
                string techKey = $"ManufactoryTech={item.WondrousTechnologyName ?? "unknown"}{knownTag} researched={item.WondrousTechnologyResearched?.ToString() ?? "unknown"}";
                techCounts[techKey] = techCounts.TryGetValue(techKey, out int tc) ? tc + 1 : 1;
            }
            if (ResourceLedger.Ratio(item) is decimal ratio)
            {
                string shareKey = $"Required share={ratio * 100m:G29}%";
                shareCounts[shareKey] = shareCounts.TryGetValue(shareKey, out int sc) ? sc + 1 : 1;
            }
        }
        string? sharedTech = techCounts.Where(kv => kv.Value >= 4).OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key).FirstOrDefault();
        string? sharedShare = shareCounts.Where(kv => kv.Value >= 5).OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key).FirstOrDefault();
        return (sharedTech, sharedShare);
    }

    // Only attribute a cause to a license or shared exchange when the receipt belongs
    // unambiguously to it. AffordableCount and link-level warnings are separate observations.
    public static string LicenseSourceFlags(TradedResourceOfferDto offer)
    {
        if (offer == null) return "";
        if (offer.Received().HasValue)
        {
            if (offer.ValidAccesses==null || offer.FrozenAccesses==null) return "";
            if (offer.FrozenAccesses.Count==1) return " [FROZEN]";
            if (offer.ValidAccesses.Count==1)
            {
                var source=offer.ValidAccesses[0];
                return (source.ShortSupply>0 ? " [SHORT SUPPLY]" : "") +
                       (source.LeechedResources>0 ? " [LEECHED]" : "");
            }
            return offer.ExchangeRoadStatus=="Destroyed" ? " [DESTROYED]" : "";
        }
        if (offer.SharedDelivery() is ExchangeDeliveryReading shared)
        {
            if (shared.IsFrozen) return " [FROZEN]";
            string flags = (shared.IsShortSupplied ? " [SHORT SUPPLY]" : "") +
                           (shared.IsLeeched ? " [LEECHED]" : "");
            if (flags.Length > 0) return flags;
            return offer.ExchangeRoadStatus == "Destroyed" &&
                   offer.ValidAccesses is { Count: 0 } &&
                   offer.FrozenAccesses is { Count: 0 }
                ? " [DESTROYED]" : "";
        }
        return "";
    }

    public static string DeliveryText(EmpireCompleteHumanView? view, TradedResourceOfferDto offer)
    {
        if (offer == null) return "";
        string Rows(string name, List<TradeResourceSourceDto>? sources) =>
            sources?.Count > 0 ? $" {name}=[" + string.Join(", ", sources.Select(s =>
                $"value={s.Value}, short={s.ShortSupply}, leeched={s.LeechedResources}")) + "]" : "";
        string components = Rows("active", offer.ValidAccesses) + Rows("frozen", offer.FrozenAccesses);
        if (offer.SharedDelivery() is ExchangeDeliveryReading shared)
        {
            string tag = offer.NativeDeliveredAccessCount.HasValue ? " (native)" :
                components.Length > 0 ? " (computed)" : "";
            string flag = shared.IsFrozen ? " [FROZEN]" :
                (shared.IsShortSupplied ? " [SHORT SUPPLY]" : "") +
                (shared.IsLeeched ? " [LEECHED]" : "");
            return $"delivering `{shared.Delivered}/{shared.Expected}` shared copies{flag}{tag}{components}";
        }
        if (offer.PurchasedCount <= 0) return "";
        if (offer.Received() is int measured && measured >= 0 && measured <= offer.PurchasedCount)
        {
            string tag = offer.NativeDeliveredAccessCount.HasValue ? " (native)" :
                components.Length > 0 ? " (computed)" : "";
            return $"delivering `{measured}/{offer.PurchasedCount}` copies{tag}{components}";
        }
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,16) && offer.AvailableCount >= 0)
            return $"delivering `{Math.Min(offer.AvailableCount,offer.PurchasedCount)}/{offer.PurchasedCount}` copies (legacy estimate)";
        return $"received copies unknown (licensed `{offer.PurchasedCount}`)" + components;
    }

    public static string? ResolveCleanWondrousEffect(string? wondrousDefName, bool allowLegacyDb = true)
    {
        if (string.IsNullOrWhiteSpace(wondrousDefName)) return null;
        string? raw = allowLegacyDb
            ? OfficialEnglishLocalization.ResolveOfficialDescription(wondrousDefName, 180, includeFlavorLore: false)
            : OfficialEnglishLocalization.ResolveOfficialLocalizationText(wondrousDefName, 180, includeWonderExotics: false);
        string? cleaned = StripFlavorLoreParenthetical(raw);
        if (string.IsNullOrWhiteSpace(cleaned) ||
            cleaned.Contains("will be named after this city", StringComparison.OrdinalIgnoreCase))
            return null;
        return HasMechanicalBonusText(cleaned) ? cleaned : null;
    }

    public static string? ResolveCleanWondrousEffect(EmpireResourceStateDto? resource, string? wondrousDefName, bool bridgePopulatedAny = false, bool allowLegacyDb = true)
    {
        if (resource?.WondrousEffectLines is { Count: > 0 })
        {
            var native = resource.WondrousEffectLines
                .Where(l => !string.IsNullOrWhiteSpace(l) && !OfficialEnglishLocalization.IsInternalBookkeepingFormulaLine(l))
                .Select(l => OfficialEnglishLocalization.CleanRedundantDistrictYieldEcho(StripFlavorLoreParenthetical(l) ?? l.Trim()))
                .Where(l => !string.IsNullOrWhiteSpace(l) &&
                            !l.Contains("will be named after this city", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            return native.Count > 0 ? string.Join("; ", native) : null;
        }
        if (bridgePopulatedAny || !allowLegacyDb)
            return null;
        return ResolveCleanWondrousEffect(wondrousDefName, allowLegacyDb: true);
    }

    public static bool HasObservedEmptyForeignMarket(EmpireCompleteHumanView view, EmpireResourceStateDto row)
    {
        if (view?.Meta == null || view.Meta.EmpireIndex < 0 || view.Diplomacy?.MajorRelations == null ||
            view.UnavailableSections?.Contains("Domain10.Diplomacy") == true ||
            !ResourceLedger.Visible(view, row) || view.Meta.KnownFameStandings == null ||
            view.Meta.KnownFameStandings.Count == 0)
            return false;
        if (row.BuyableAccesses is int buyable && buyable != 0)
            return false;
        if (row.Receipt != null && row.Receipt.Foreign > 0)
            return false;

        int viewer = view.Meta.EmpireIndex;
        if (view.Diplomacy.KnownMinorFactions != null)
        {
            foreach (var minor in view.Diplomacy.KnownMinorFactions)
            {
                if (minor?.ExternalTrade?.Offers == null || minor.MinorEmpireIndex == viewer ||
                    !DiplomaticViewerRules.KnowsMinor(view, minor.MinorEmpireIndex))
                    continue;
                foreach (var offer in minor.ExternalTrade.Offers)
                {
                    if (offer != null && offer.ResourceName == row.Name &&
                        (string.IsNullOrWhiteSpace(row.MapResourceName) || offer.ResourceType == row.MapResourceName))
                        return false;
                }
            }
        }

        var knownForeign = new HashSet<int>();
        bool hasSelfStanding = false;
        foreach (var standing in view.Meta.KnownFameStandings)
        {
            if (standing == null || standing.EmpireIndex < 0) continue;
            if (standing.EmpireIndex == viewer)
            {
                if (standing.IsSelf) hasSelfStanding = true;
                continue;
            }
            if (DiplomaticViewerRules.KnowsMajor(view.Meta, standing.EmpireIndex))
                knownForeign.Add(standing.EmpireIndex);
        }

        if (knownForeign.Count == 0)
            return hasSelfStanding && view.Diplomacy.MajorRelations.Count == 0 &&
                (row.BuyableAccesses == 0 ||
                 (ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 19) && row.BuyableAccesses == null));

        var relationsByPartner = new Dictionary<int, MajorDiplomaticRelationDto>();
        foreach (var peer in view.Diplomacy.MajorRelations)
        {
            if (peer == null || peer.OtherEmpireIndex == viewer ||
                !DiplomaticViewerRules.KnowsMajor(view.Meta, peer.OtherEmpireIndex))
                continue;
            if (!relationsByPartner.TryAdd(peer.OtherEmpireIndex, peer))
                return false;
            if (peer.ExternalTrade?.Offers != null)
            {
                foreach (var offer in peer.ExternalTrade.Offers)
                {
                    if (offer != null && offer.ResourceName == row.Name &&
                        (string.IsNullOrWhiteSpace(row.MapResourceName) || offer.ResourceType == row.MapResourceName))
                        return false;
                }
            }
        }

        foreach (int partnerId in knownForeign)
        {
            if (!relationsByPartner.TryGetValue(partnerId, out var rel))
                return false;
            if (rel.OtherIsAlive == false)
                continue;
            if (rel.ExternalTrade?.Offers == null)
                return false;
        }
        return true;
    }

    internal static void AppendShortSuppliedForeignLicensesSummary(StringBuilder sb, EmpireCompleteHumanView view)
    {
        if (view?.Meta == null || view.Meta.EmpireIndex < 0 ||
            view.Diplomacy?.MajorRelations == null || view.Economy?.Resources == null)
            return;

        bool current = LiveSocietyReadout.Current(view);
        var visibleResources = view.Economy.Resources.Where(r => ResourceLedger.Visible(view, r)).ToList();
        if (visibleResources.Count == 0) return;

        bool IsRevealedOffer(TradedResourceOfferDto offer)
        {
            if (offer == null || string.IsNullOrWhiteSpace(offer.ResourceName)) return false;
            if (current)
            {
                return visibleResources.Any(r =>
                    string.Equals(r.Name, offer.ResourceName, StringComparison.Ordinal) &&
                    (string.IsNullOrWhiteSpace(r.MapResourceName) ||
                     string.IsNullOrWhiteSpace(offer.ResourceType) ||
                     string.Equals(r.MapResourceName, offer.ResourceType, StringComparison.Ordinal)));
            }
            string norm = OfficialEnglishLocalization.NormalizeInternalResourceId(offer.ResourceName);
            return visibleResources.Any(r =>
                string.Equals(OfficialEnglishLocalization.NormalizeInternalResourceId(r.Name), norm, StringComparison.OrdinalIgnoreCase));
        }

        bool market=ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19);
        var partnerParts = new List<string>();
        int totalShort = 0;
        int totalZero = 0;
        int totalPaidShort = 0;
        var tradePartners = new List<(int EmpireIndex, string? Name, TradePartnerStateDto ExternalTrade)>();
        foreach (var rel in view.Diplomacy.MajorRelations)
        {
            if (rel?.ExternalTrade?.Offers != null && rel.OtherEmpireIndex >= 0 &&
                rel.OtherEmpireIndex != view.Meta.EmpireIndex &&
                DiplomaticViewerRules.KnowsMajor(view.Meta, rel.OtherEmpireIndex))
                tradePartners.Add((rel.OtherEmpireIndex, rel.OtherEmpireName, rel.ExternalTrade));
        }
        if (view.Diplomacy.KnownMinorFactions != null)
        {
            foreach (var minor in view.Diplomacy.KnownMinorFactions)
            {
                if (minor?.ExternalTrade?.Offers != null && minor.MinorEmpireIndex >= 0 &&
                    minor.MinorEmpireIndex != view.Meta.EmpireIndex &&
                    DiplomaticViewerRules.KnowsMinor(view, minor.MinorEmpireIndex))
                    tradePartners.Add((minor.MinorEmpireIndex, minor.Name, minor.ExternalTrade));
            }
        }
        foreach (var rel in tradePartners.OrderBy(r => r.EmpireIndex))
        {
            var et = rel.ExternalTrade;
            var shortOffers = new List<(TradedResourceOfferDto Offer, int Received, int Expected, bool IsShared)>();
            foreach (var offer in et.Offers)
            {
                if (offer == null || !IsRevealedOffer(offer)) continue;
                if (offer.PurchasedCount > 0 && offer.Received() is int measured && measured >= 0 && measured < offer.PurchasedCount)
                    shortOffers.Add((offer, measured, offer.PurchasedCount, false));
                else if (offer.SharedDelivery() is ExchangeDeliveryReading shared && shared.Delivered < shared.Expected)
                    shortOffers.Add((offer, shared.Delivered, shared.Expected, true));
            }
            if (shortOffers.Count == 0) continue;

            totalShort += shortOffers.Count;
            totalZero += shortOffers.Count(x => x.Received == 0);
            totalPaidShort += shortOffers.Count(x => !x.IsShared);
            string partnerName = OfficialEnglishLocalization.ToPureEnglishName(rel.Name, $"E{rel.EmpireIndex}");
            bool tradeDisabled = IsTradeLinkDisabled(et);
            string curUpkeep = DiplomacyNumbers.Forecast(DiplomacyNumbers.Upkeep(et.CurrentUpkeepExact, et.CurrentUpkeep));
            string dropUpkeep = tradeDisabled
                ? "unavailable"
                : DiplomacyNumbers.Forecast(DiplomacyNumbers.Upkeep(et.DecreaseResourceUpkeepExact, et.DecreaseResourceUpkeep));
            string road = string.IsNullOrWhiteSpace(et.RoadStatus) ? "unknown" : et.RoadStatus;
            var itemLabels = shortOffers
                .OrderBy(x => x.Received == 0 ? 0 : 1)
                .ThenBy(x => x.Offer.ResourceType ?? x.Offer.ResourceName, StringComparer.Ordinal)
                .Select(x =>
                {
                    string title = OfficialEnglishLocalization.ResolveOfficialTitle(x.Offer.ResourceName, x.Offer.LocalizedName) ?? x.Offer.ResourceName;
                    string id = !string.IsNullOrWhiteSpace(x.Offer.ResourceType) ? x.Offer.ResourceType : x.Offer.ResourceName;
                    string sharedNote = x.IsShared ? " (shared)" : "";
                    return $"{title}(`{id}`) `{x.Received}/{x.Expected}`{sharedNote}" + LicenseSourceFlags(x.Offer);
                });
            partnerParts.Add($"E{rel.EmpireIndex} {partnerName} (Road=`{road}`, CurrentUpkeep=`{curUpkeep}`, DropTypeLinkUpkeep=`{dropUpkeep}`): {string.Join(", ", itemLabels)}");
        }

        if (totalShort == 0) return;
        string zeroPart = totalZero > 0 ? $"; `{totalZero}` zero-delivered" : string.Empty;
        if (market)
        {
            if (totalPaidShort == 0)
            {
                sb.AppendLine($"- **Foreign shared exchanges with reduced receipts** (`{totalShort}` entries{zeroPart}) " +
                    string.Join(" | ", partnerParts) +
                    " • Check the trade panel for source details and road status.");
                return;
            }
            sb.AppendLine($"- **Foreign licenses with reduced receipts** (`{totalShort}` entries{zeroPart}) " +
                string.Join(" | ",partnerParts) +
                " • Check the trade panel for source details and cancel flags. DropTypeLinkUpkeep is a link forecast.");
            return;
        }
        if (totalPaidShort == 0)
        {
            sb.AppendLine($"- **Reduced / Frozen Foreign Shared Exchanges** (`{totalShort}` type(s){zeroPart}): " +
                string.Join(" | ", partnerParts) +
                " — check the trade panel for road status.");
            return;
        }
        string sharedCaveat = totalPaidShort < totalShort ? " (paid licenses only; `(shared)` entries are agreement-controlled)" : "";
        sb.AppendLine($"- **Short-Supplied / Zero-Delivery Foreign Licenses** (`{totalShort}` type(s){zeroPart}): " +
            string.Join(" | ", partnerParts) +
            $" — use `trade_buy(empireId=<id>, op=\"reduce\", resource=\"<id>\", count=0)` to drop dead/excess licenses{sharedCaveat} (`DropTypeLinkUpkeep` = live partner forecast for removing 1 actively-delivered type).");
    }
}
