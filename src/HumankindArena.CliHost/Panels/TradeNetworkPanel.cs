using System.Globalization;
using System.Text.Json;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // Preserve the raw extra-copy count. The engine reports zero at exact
    // zero setup cost even when the selected supplier still has capacity.
    internal static string ZeroSetupNote(EmpireCompleteHumanView view,int peer,TradePartnerStateDto link,
        TradedResourceOfferDto offer)
    {
        if (offer is not {MoneyCostExact:0m,MoneyCost:0f,AffordableCount:0,PurchasedCount:>=0,
               AvailableCount:>0 and <int.MaxValue,SharedCount:0,IsSharedExchange:not true,IncreaseTradeFailures:"None"} ||
            offer.AvailableCount<=offer.PurchasedCount || offer.FrozenAccesses is {Count:>0} ||
            offer.ExchangeRoadStatus is not (null or "Active") ||
            link is not {Offers:{},TradeFailureFlags:"None",RoadStatus:"Active",HasSharedResourcesDescriptor:not true} ||
            !(offer.IsStrategic ? link.IsStrategicTradeAllowed : link.IsLuxuryTradeAllowed) ||
            string.IsNullOrWhiteSpace(offer.ResourceName) || string.IsNullOrWhiteSpace(offer.ResourceType) ||
            view?.Meta is not {IsAlive:true,EmpireIndex:>=0,WorldSeed:null} ||
            view.UnavailableSections is not {Count:0} || !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ||
            !TradeBinding.TryGetKnownTradePartner(view,peer,out var partner,out var minor) || !ReferenceEquals(link,partner) ||
            !minor && view.Diplomacy.MajorRelations.Any(p=>p.OtherEmpireIndex==peer && p.OtherIsAlive!=true) ||
            link.Offers.Where(o=>o!=null && (string.Equals(o.ResourceType,offer.ResourceType,StringComparison.OrdinalIgnoreCase) ||
                string.Equals(o.ResourceName,offer.ResourceName,StringComparison.OrdinalIgnoreCase)))
                .Take(2).ToArray() is not [var row] || !ReferenceEquals(row,offer) ||
            view.Economy?.Resources?.Where(r=>ResourceLedger.Visible(view,r) &&
                    (r.MapResourceName==offer.ResourceType || r.Name==offer.ResourceName)).Take(2).ToArray()
                is not [{HaveGodAccess:false} resource] || resource.MapResourceName!=offer.ResourceType ||
            resource.Name!=offer.ResourceName || resource.IsStrategic!=offer.IsStrategic ||
            !TradeSelection.CanAdjust(offer,offer.AvailableCount))return "";
        int extra=TradeSelection.EffectiveAffordableCount(offer);
        return FormattableString.Invariant($" (0 setup, max +{extra})");
    }

    internal static string RenderTradePanel(EmpireCompleteHumanView view, string? targetId)
    {
        string query = targetId?.Trim() ?? "";
        bool domesticOnly = query.Equals("internal", StringComparison.OrdinalIgnoreCase);
        int peer = -1;
        if (query.Length != 0 && !domesticOnly && (!int.TryParse(query, out peer) || peer < 0))
            return "Use a known partner empire number or 'internal' for your own territory network.";
        var sb = new StringBuilder();
        sb.AppendLine($"## Trade | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
        bool current=LiveSocietyReadout.Current(view);
        string Key(string name)=>current ? name : OfficialEnglishLocalization.NormalizeInternalResourceId(name);
        var visibleResources = view.Economy.Resources.Where(r => ResourceLedger.Visible(view, r)).ToList();
        var known = visibleResources.Select(r => Key(r.Name)).ToHashSet(current ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        var knownByMapId = visibleResources
            .Where(r => !string.IsNullOrWhiteSpace(r.MapResourceName))
            .GroupBy(r => r.MapResourceName, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var knownByName = visibleResources
            .GroupBy(r => Key(r.Name), current ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), current ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        bool Revealed(string? name) => !string.IsNullOrWhiteSpace(name) && known.Contains(Key(name));
        if (peer < 0)
        {
            var network = view.Diplomacy.TradeNetwork;
            sb.AppendLine("### Own territories | internal road and local resource access | external flows");
            int displayed = 0;
            if (network != null && network.ViewerEmpireIndex == view.Meta.EmpireIndex && network.ViewerEmpireIndex >= 0)
            {
                var own = view.Map.ExploredTerritories.Where(t => t.OwnerEmpireIndex == view.Meta.EmpireIndex)
                    .Select(t => t.TerritoryIndex).ToHashSet();
                foreach (var row in network.OwnTerritories.Where(t => t.TerritoryIndex >= 0 && own.Contains(t.TerritoryIndex))
                    .OrderBy(t => t.TerritoryIndex))
                {
                    string FormatInternalResource(InternalResourceAccessDto ir)
                    {
                        string? loc = knownByName.TryGetValue(Key(ir.ResourceName), out var res)
                            ? OfficialEnglishLocalization.ResolveOfficialTitle(res.Name, res.LocalizedName)
                            : OfficialEnglishLocalization.ResolveOfficialTitle(ir.ResourceName);
                        return !string.IsNullOrWhiteSpace(loc) && !loc.Equals(ir.ResourceName, StringComparison.OrdinalIgnoreCase)
                            ? $"{loc} {ir.ResourceName} x{ir.Accesses}"
                            : $"{ir.ResourceName} x{ir.Accesses}";
                    }
                    string resources = string.Join(", ", row.Resources.Where(r => r.Accesses > 0 && Revealed(r.ResourceName))
                        .Select(FormatInternalResource));
                    if (!row.HasAccessLedger) resources = "unknown";
                    else if (resources.Length == 0) resources = "none revealed";
                    static string Count(int n) => n < 0 ? "unknown" : n.ToString();
                    sb.AppendLine($"- Terr#{row.TerritoryIndex} | Road={row.InternalRoadStatus ?? "unknown"} | Access={resources} | Imports={Count(row.Imports)} | Exports={Count(row.Exports)}");
                    displayed++;
                }
            }
            if (displayed == 0) sb.AppendLine("- No own territory flow rows available in this snapshot.");
            else sb.AppendLine("Flows are per territory. The same route can cross multiple territories.");
            if (domesticOnly) { sb.AppendLine(EmpireNativeBreakdownPanels.FormatTradeNativePreviewPointer(view)); return sb.ToString().TrimEnd(); }
        }

        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19))
            AppendTradeNotices(sb,view,peer);
        AppendActiveTradeRoutes(sb, view, peer, Revealed, Key, knownByName, knownByMapId);

        sb.AppendLine("### External trade | licenses held in both directions");
        if (LiveSocietyReadout.Current(view))
            sb.AppendLine("`trade_buy(empireId, op=\"buy\"|\"reduce\", ...)`: `count` = new TOTAL (`count=0` cancels; `buyAllAffordable=true` or category buys all).");
        bool market=ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19);
        sb.AppendLine(market
            ? "Cols: Bought (yours), Sold (partner's), Shared, Avail (supply), Affordable (extra copies; <0 => Bought>Avail), Price (setup/copy), Upkeep (link/t), Buy/Cancel flags. Check source rows for frozen/short/leeched delivery."
            : "Cols: Bought (yours), Sold (partner's), Shared, Avail (supply), Affordable (extra purchasable; negative = short-supplied deficit where Bought exceeds Avail), Price (setup/copy), Upkeep (link/t), Buy/Cancel failure flags (`None`=clear).");
        sb.AppendLine("Note: Reducing/cancelling licenses grants 0% refund on license reduction (B12). `numberOfTradePerResourceType[]` is not authoritative for active trade counts (use `Bought`/`Shared` rows). Category buy-all triggers engine payout bug B1 on >=2 resources or vassal sellers — prefer per-resource trade_buy.");
        string tradeRoadsToken = FormatTradeRoadsLegendToken(view, peer);
        sb.AppendLine($"Legend: `Buy=None` = no failure flag blocking purchase (still check `Affordable`, treasury, and `Road`: buying while `Road=Destroyed` or `Suspended` still incurs upfront setup + recurring link upkeep for `0` frozen delivery and locks cancellation under `TradeLinkSuspended`); `Cancel=InvalidAmountSelected` occurs when `0` licenses are held (nothing to cancel). `Price` = one-time upfront setup fee per added copy; `Link upkeep` (`Current=X/t`, shown positive here vs signed negative `CurrentUpkeep=-X/t` in `diplomacy`) = recurring per-turn partner link cost. `TradeRoads={tradeRoadsToken}` (embassy/settlement road counter; `0` does not mean zero available offers or licenses). Buy-all trade logs emit `DiplomaticParameter=65` (B1; detailed in `diplomacy` tab). Check `delivering` for receipts. Supply alone cannot establish delivery. Compare `Current` before and after a license change.");
        int shown = 0;
        void RenderPartnerMarket(int id, string? headingSuffix, TradePartnerStateDto? et)
        {
            shown++;
            if (et == null)
            {
                sb.AppendLine($"- E{id}{headingSuffix} | Trade data unavailable.");
                return;
            }
            string Cost(decimal? exact,float? n) => DiplomacyNumbers.Upkeep(exact,n) is decimal amount ?
                $"{amount:G29}/t" : "unknown";
            string Preview(decimal? exact,float? n) => IsTradeLinkDisabled(et) ? "unavailable" : Cost(exact,n);
            sb.AppendLine($"#### E{id}{headingSuffix} | Road={et.RoadStatus} | Flags={et.TradeFailureFlags} | Luxury={et.IsLuxuryTradeAllowed} | Strategic={et.IsStrategicTradeAllowed}");
            sb.AppendLine($"- Link upkeep | Current={Cost(et.CurrentUpkeepExact,et.CurrentUpkeep)} | Base={Cost(et.BaseUpkeepExact,et.BaseUpkeep)} | AddType={Preview(et.IncreaseResourceUpkeepExact,et.IncreaseResourceUpkeep)} | RemoveType={Preview(et.DecreaseResourceUpkeepExact,et.DecreaseResourceUpkeep)} | AllLuxuries={(et.IsLuxuryTradeAllowed ? Preview(et.BuyAllLuxuriesUpkeepExact,et.BuyAllLuxuriesUpkeep) : "unavailable")} | AllStrategics={(et.IsStrategicTradeAllowed ? Preview(et.BuyAllStrategicsUpkeepExact,et.BuyAllStrategicsUpkeep) : "unavailable")} (AddType/RemoveType forecast link upkeep for one more or one fewer resource type.)");
            if (LiveSocietyReadout.Current(view) && et.RoadStatus is "Destroyed" or "Suspended")
                sb.AppendLine($"- Road caution | Active link status is {et.RoadStatus}: new license purchases while road is Destroyed or Suspended yield 0 frozen access, immediately incur setup fee + recurring link upkeep, and lock reduce/cancel under TradeLinkSuspended.");
            if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19))
            {
                foreach (string category in new[]{"Luxury","Strategic"})
                {
                    if (category=="Luxury" ? !et.IsLuxuryTradeAllowed : !et.IsStrategicTradeAllowed)continue;
                    var preview=TradeSelection.Preview(view,et,category);
                    if (!preview.CanRequest && !preview.Estimate.HasValue && IsTradeLinkDisabled(et)) continue;
                    string amount=DiplomacyNumbers.Amount(preview.Estimate,null);
                    string note=preview.CanRequest ? "Check native result after purchase." : preview.Reason;
                    sb.AppendLine($"- Buy all {category} | Est. setup={amount} Money. {note}");
                    // The game sets every license to current supply before charging only for increases.
                    // Preview supplies a quote only for a complete visible category containing an increase.
                    if (preview.Estimate.HasValue)
                    {
                        var lower=et.Offers.Where(o=>o.IsStrategic==(category=="Strategic") &&
                            o.PurchasedCount>o.AvailableCount).Select(o=>$"{o.ResourceType} {o.PurchasedCount}->{o.AvailableCount}").ToList();
                        if (lower.Count>0)
                            sb.AppendLine($"  If accepted, this category order also reduces license totals | {string.Join(", ",lower)}");
                    }
                }
            }
            int offers = 0;
            foreach (var o in et.Offers.Where(o => Revealed(o.ResourceName)))
            {
                string title = OfficialEnglishLocalization.ResolveOfficialTitle(o.ResourceName, o.LocalizedName) ?? o.ResourceName;
                string delivery = DeliveryText(view, o);
                string shortfall = market || o.SharedDelivery().HasValue ? LicenseSourceFlags(o) :
                    o.PurchasedCount > 0 && (o.PurchasedCount > o.AvailableCount || o.Received() < o.PurchasedCount) ? " [SHORT SUPPLY]" : "";
                string affordableNote = !market && o.AffordableCount < 0 ? " (short-supplied deficit)" : "";
                string received = delivery.Length > 0 ? $" | {delivery}" : "";
                sb.AppendLine($"- {o.ResourceType} {title} ({(o.IsStrategic ? "strategic" : "luxury")}) | Bought={o.PurchasedCount} Sold={o.OtherPurchasedCount} Shared={o.SharedCount} Avail={o.AvailableCount}{shortfall} Affordable={o.AffordableCount}{affordableNote}{ZeroSetupNote(view,id,et,o)} Price={DiplomacyNumbers.UnitPrice(o)} Buy={o.IncreaseTradeFailures} Cancel={o.DecreaseTradeFailures}{received}");
                offers++;
            }
            if (offers == 0) sb.AppendLine("- No revealed offers or licenses.");
        }
        foreach (var r in view.Diplomacy.MajorRelations)
        {
            int id = r.OtherEmpireIndex;
            if (id == view.Meta.EmpireIndex || !DiplomaticViewerRules.KnowsMajor(view.Meta, id)
                || (peer >= 0 && peer != id)) continue;
            RenderPartnerMarket(id, string.Empty, r.ExternalTrade);
        }
        if (view.Diplomacy.KnownMinorFactions != null)
        {
            foreach (var mf in view.Diplomacy.KnownMinorFactions)
            {
                if (mf == null) continue;
                int id = mf.MinorEmpireIndex;
                if (id == view.Meta.EmpireIndex || !DiplomaticViewerRules.KnowsMinor(view, id)) continue;
                if (peer >= 0 && peer != id) continue;
                if (peer < 0 && mf.ExternalTrade == null) continue;
                string mName = FormatMinorNameTrimmed(mf);
                RenderPartnerMarket(id, $" ({mName}, Independent People)", mf.ExternalTrade);
            }
        }
        if (shown == 0) sb.AppendLine("- No matching partner in your contacts.");
        sb.AppendLine(EmpireNativeBreakdownPanels.FormatTradeNativePreviewPointer(view));
        return sb.ToString().TrimEnd();
    }

    // The native notification carries only a buyer and the seller's actual proceeds.
    // A notice can persist. It has no resource, quantity or guaranteed transaction date.
    private static void AppendTradeNotices(StringBuilder sb,EmpireCompleteHumanView view,int peer)
    {
        if (view.EventsAndNotifications?.RecentNotifications==null)return;
        static int? Buyer(object? raw) => raw is int n ? n :
            raw is JsonElement {ValueKind:JsonValueKind.Number} j && j.TryGetInt32(out int i) ? i : null;
        static decimal? Money(object? raw) => raw is decimal d ? d :
            raw is JsonElement {ValueKind:JsonValueKind.Number} j && j.TryGetDecimal(out decimal amount) ? amount : null;

        bool header=false;
        foreach (var group in PlayerNotifications(view).GroupBy(n=>n.NotificationId))
        {
            if (group.Count()!=1)continue;
            var n=group.First();
            if (n.Category!="ResourceTraded" || n.DataType!="ResourceTradedNotificationData" ||
                n.PayloadComplete!=true || n.Payload==null ||
                Buyer(n.Payload.GetValueOrDefault("BuyerEmpireIndex")) is not int buyer ||
                buyer==view.Meta.EmpireIndex || !DiplomaticViewerRules.KnowsMajor(view.Meta,buyer) ||
                peer>=0 && peer!=buyer || Money(n.Payload.GetValueOrDefault("SellerGain")) is not decimal gain)
                continue;
            if (!header)
            {
                sb.AppendLine("### Received trade notices | may persist across turns. No resource or route ID in these receipts.");
                header=true;
            }
            string turn=n.Turn is int t ? $"T{t}" : "unknown";
            sb.AppendLine($"- Buyer=E{buyer} | SellerGain={gain.ToString("G29",CultureInfo.InvariantCulture)} Money | Transaction turn={turn}");
        }
    }

    private static void AppendActiveTradeRoutes(
        StringBuilder sb,
        EmpireCompleteHumanView view,
        int peer,
        Func<string?, bool> revealedByName,
        Func<string, string> normalizeName,
        Dictionary<string, EmpireResourceStateDto> knownByName,
        Dictionary<string, EmpireResourceStateDto> knownByMapId)
    {
        bool market=ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19);
        var network = view.Diplomacy?.TradeNetwork;
        int viewer = view.Meta.EmpireIndex;
        if (network == null || network.ViewerEmpireIndex != viewer || viewer < 0 ||
            network.ActiveTradeRoutes == null || network.ActiveTradeRoutes.Count == 0)
            return;

        var exploredTerrs = (view.Map?.ExploredTerritories ?? new List<TerritoryCompleteState>())
            .Where(t => t != null && t.TerritoryIndex >= 0)
            .Select(t => t.TerritoryIndex)
            .ToHashSet();
        var knownMinors = (view.Diplomacy?.KnownMinorFactions ?? new List<MinorFactionRelationDto>())
            .Where(m => m != null && m.MinorEmpireIndex >= 0)
            .Select(m => m.MinorEmpireIndex)
            .ToHashSet();

        bool KnowsPeer(int idx) => idx >= 0 && (idx == viewer || DiplomaticViewerRules.KnowsMajor(view.Meta, idx) || knownMinors.Contains(idx));
        string PeerLabel(int idx) => idx < 0 || !KnowsPeer(idx) ? "Unknown Empire" : idx == viewer ? $"E{idx} (You)" : $"E{idx}";

        EmpireResourceStateDto? MatchResource(TradeRouteDetailDto r)
        {
            if (!string.IsNullOrWhiteSpace(r.ResourceName) && revealedByName(r.ResourceName) &&
                knownByName.TryGetValue(normalizeName(r.ResourceName), out var byName))
                return byName;
            if (!string.IsNullOrWhiteSpace(r.ResourceType) && knownByMapId.TryGetValue(r.ResourceType, out var byMap))
                return byMap;
            return null;
        }

        var entries = new List<(TradeRouteDetailDto Route, EmpireResourceStateDto Resource, string Direction, int PartnerIndex)>();
        foreach (var route in network.ActiveTradeRoutes)
        {
            if (route == null) continue;
            if (route.OriginEmpireIndex != viewer && route.DestinationEmpireIndex != viewer && route.DepositOwnerIndex != viewer)
                continue;
            var matchedRes = MatchResource(route);
            if (matchedRes == null || market && (matchedRes.Name!=route.ResourceName ||
                string.IsNullOrWhiteSpace(route.ResourceType) || matchedRes.MapResourceName!=route.ResourceType)) continue;

            string direction;
            int rawPartner;
            if (route.OriginEmpireIndex == viewer && route.DestinationEmpireIndex != viewer)
            {
                direction = "Export";
                rawPartner = route.DestinationEmpireIndex;
            }
            else if (route.DestinationEmpireIndex == viewer && route.OriginEmpireIndex != viewer)
            {
                direction = "Import";
                rawPartner = route.OriginEmpireIndex;
            }
            else
            {
                direction = "Transit";
                rawPartner = route.OriginEmpireIndex != viewer ? route.OriginEmpireIndex : route.DestinationEmpireIndex;
            }

            int safePartner = KnowsPeer(rawPartner) ? rawPartner : -1;
            if (peer >= 0 && (safePartner != peer || !KnowsPeer(peer))) continue;
            entries.Add((route, matchedRes, direction, safePartner));
        }

        if (entries.Count == 0) return;

        static bool IsDisruptedStatus(string? status) =>
            string.Equals(status, "Suspended", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(status, "Destroyed", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(status, "Frozen", StringComparison.OrdinalIgnoreCase);

        static bool IsVulnerable(TradeRouteDetailDto r) =>
            IsDisruptedStatus(r.TradeRoadStatus) || r.IsLeeched == true ||
            r.IsPathIntercepted == true || r.IsShortSupplied == true;

        sb.AppendLine(market
            ? "### Active trade routes | Route counts refer to resource rows. Count import upkeep once per partner. See licenses, sharing and quotes below."
            : "### Active trade routes | legacy estimates, disruption status & transit paths");
        int vulnerableCount = entries.Count(e => IsVulnerable(e.Route));
        if (vulnerableCount > 0)
            sb.AppendLine(market
                ? $"- **Route vulnerability alert** {vulnerableCount}/{entries.Count} resource rows have link or exchange warnings. Check individual receipts below."
                : $"- **Route vulnerability alert**: {vulnerableCount}/{entries.Count} route(s) disrupted, leeched, intercepted, or short-supplied.");

        static int DirOrder(string dir) => dir == "Export" ? 0 : dir == "Import" ? 1 : 2;
        foreach (var grp in entries
            .GroupBy(e => (e.PartnerIndex, e.Direction))
            .OrderBy(g => g.Key.PartnerIndex >= 0 ? g.Key.PartnerIndex : int.MaxValue)
            .ThenBy(g => DirOrder(g.Key.Direction)))
        {
            string partnerLabel = PeerLabel(grp.Key.PartnerIndex);
            string groupTitle = grp.Key.Direction == "Export"
                ? $"Exports -> {partnerLabel}"
                : grp.Key.Direction == "Import"
                    ? $"Imports <- {partnerLabel}"
                    : $"Deposit/Transit routes with {partnerLabel}";
            var grpWarnings = new List<string>(2);
            if (market && grp.Any(e => e.Route.IsLeeched == true)) grpWarnings.Add("[LINK LEECHED]");
            if (market && grp.Any(e => e.Route.IsShortSupplied == true)) grpWarnings.Add("[EXCHANGE SHORT SUPPLY]");
            string grpWarnSuffix = grpWarnings.Count > 0
                ? " " + string.Join(" ", grpWarnings) + " (exchange-level; check per-resource short=/leeched= below)"
                : string.Empty;
            sb.AppendLine($"#### {groupTitle} ({grp.Count()} route(s)){grpWarnSuffix}");

            foreach (var entry in grp.OrderBy(e => e.Route.ResourceType ?? e.Resource.MapResourceName ?? e.Resource.Name, StringComparer.Ordinal))
            {
                var r = entry.Route;
                string resId = !string.IsNullOrWhiteSpace(r.ResourceType) ? r.ResourceType : entry.Resource.MapResourceName;
                string title = OfficialEnglishLocalization.ResolveOfficialTitle(entry.Resource.Name, entry.Resource.LocalizedName) ?? entry.Resource.Name;
                string resLabel = string.IsNullOrWhiteSpace(resId) ? title : $"{resId} {title}";
                if (!market && r.TradedAccessCount is int qty && qty > 0)
                {
                    resLabel += $" x{qty}";
                    if (r.DeliveredAccessCount is decimal del && del != qty)
                        resLabel += $" (delivered={del.ToString("G29", CultureInfo.InvariantCulture)})";
                }

                var parts = new List<string> { $"Status={r.TradeRoadStatus ?? "unknown"}" };
                if (market && r.DeliveredAccessCount is decimal received)
                    parts.Add($"Delivered={received.ToString("G29",CultureInfo.InvariantCulture)}");
                if (r.IsSharedResource == true)
                    parts.Add("Shared=True");
                if (!market && r.SellerGainExact is decimal gain)
                    parts.Add($"SellerGain={gain.ToString("G29", CultureInfo.InvariantCulture)}");
                if (!market && r.SetupCostExact is decimal setup)
                    parts.Add($"SetupCost={setup.ToString("G29", CultureInfo.InvariantCulture)}");
                if (!market && (r.PartnerLinkUpkeepExact ?? r.LinkUpkeepExact) is decimal upkeep)
                    parts.Add($"LinkUpkeep={upkeep.ToString("G29", CultureInfo.InvariantCulture)}/t");
                if (r.IsForwardTrade is bool fwd)
                    parts.Add($"Forward={fwd}");
                if (!string.IsNullOrWhiteSpace(r.TradeRoadFlags) && !string.Equals(r.TradeRoadFlags, "None", StringComparison.OrdinalIgnoreCase))
                    parts.Add($"Via={r.TradeRoadFlags}");

                var warnings = new List<string>();
                if (IsDisruptedStatus(r.TradeRoadStatus)) warnings.Add($"[DISRUPTED:{r.TradeRoadStatus}]");
                if (!market && r.IsLeeched == true) warnings.Add("[LEECHED]");
                if (r.IsPathIntercepted == true) warnings.Add("[INTERCEPTED]");
                // ExternalTradeExchange.IsShortSupplied covers every resource in this direction;
                // in market mode it is hoisted onto the partner-direction group header so unaffected short=0 rows are not mislabeled.
                if (!market && r.IsShortSupplied == true) warnings.Add("[SHORT SUPPLY]");

                var rawHops = (r.ExploredTransitTerritoryIndices ?? new List<int>())
                    .Where(t => t >= 0)
                    .Distinct()
                    .ToList();
                var shownHops = rawHops.Where(exploredTerrs.Contains).ToList();
                int droppedHops = rawHops.Count - shownHops.Count;
                int? hiddenHops = r.UnexploredTransitHopsCount.HasValue
                    ? r.UnexploredTransitHopsCount.Value + Math.Max(0, droppedHops)
                    : (droppedHops > 0 ? droppedHops : null);
                if (shownHops.Count > 0)
                {
                    string hopsText = string.Join(" -> ", shownHops.Select(t => $"Terr#{t}"));
                    string hiddenSuffix = hiddenHops is int h && h > 0 ? $" (+{h} unexplored hops)" : "";
                    parts.Add($"Transit=[{hopsText}]{hiddenSuffix}");
                }
                else if (hiddenHops is int onlyHidden && onlyHidden > 0)
                {
                    parts.Add($"Transit={onlyHidden} unexplored hops");
                }
                else if (hiddenHops == 0)
                {
                    parts.Add("Transit=direct");
                }

                string warnText = warnings.Count > 0 ? " " + string.Join(" ", warnings) : "";
                sb.AppendLine($"- {resLabel} | {string.Join(" | ", parts)}{warnText}");
            }
        }
    }

    internal static string FormatMinorExternalTradeSummaryLine(EmpireCompleteHumanView view, MinorFactionRelationDto mf)
    {
        if (mf?.ExternalTrade is not { } et) return string.Empty;
        string upkeep = DiplomacyNumbers.Forecast(DiplomacyNumbers.Upkeep(et.CurrentUpkeepExact, et.CurrentUpkeep));
        var offers = et.Offers ?? new List<TradedResourceOfferDto>();
        string offerText = offers.Count == 0
            ? "none"
            : string.Join("; ", offers.Select(o =>
            {
                string title = OfficialEnglishLocalization.ResolveOfficialTitle(o.ResourceName, o.LocalizedName) ?? o.ResourceName;
                return $"{title}(`{o.ResourceType}`): Avail=`{o.AvailableCount}`, Bought=`{o.PurchasedCount}`, Price=`{DiplomacyNumbers.UnitPrice(o)}`{ZeroSetupNote(view,mf.MinorEmpireIndex,et,o)}, BuyFlags=`{o.IncreaseTradeFailures}`";
            }));
        return $"  - External Trade (`trade_buy(empireId={mf.MinorEmpireIndex}, ...)` | `view_panel(tab=\"trade\", targetId=\"{mf.MinorEmpireIndex}\")`): Road=`{et.RoadStatus}`, Flags=`{et.TradeFailureFlags}`, Luxury=`{et.IsLuxuryTradeAllowed}`, Strategic=`{et.IsStrategicTradeAllowed}`, CurrentUpkeep=`{upkeep}` | Offers: {offerText}";
    }

    private static string FormatTradeRoadsLegendToken(EmpireCompleteHumanView view, int peer)
    {
        var relations = view?.Diplomacy?.MajorRelations;
        if (relations == null || view?.Meta == null) return "N";
        if (peer >= 0)
        {
            var rel = relations.FirstOrDefault(r => r != null && r.OtherEmpireIndex == peer);
            var access = rel != null ? DiplomaticViewerRules.ReadViewerAccess(view.Meta, rel) : null;
            return access?.OwnedTradeRoadsCount is int c && c >= 0
                ? c.ToString(CultureInfo.InvariantCulture)
                : "N";
        }
        var knownCounts = relations
            .Where(r => r != null && r.OtherEmpireIndex != view.Meta.EmpireIndex)
            .Select(r => (Id: r.OtherEmpireIndex, Access: DiplomaticViewerRules.ReadViewerAccess(view.Meta, r)))
            .Where(x => x.Access?.OwnedTradeRoadsCount is int c && c >= 0)
            .Select(x => (x.Id, Count: x.Access!.OwnedTradeRoadsCount!.Value))
            .OrderBy(x => x.Id)
            .ToList();
        if (knownCounts.Count == 0) return "N";
        if (knownCounts.Count == 1) return knownCounts[0].Count.ToString(CultureInfo.InvariantCulture);
        return string.Join("/", knownCounts.Select(x => $"E{x.Id}:{x.Count.ToString(CultureInfo.InvariantCulture)}"));
    }
}
