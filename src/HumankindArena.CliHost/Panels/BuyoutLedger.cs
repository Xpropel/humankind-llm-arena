using System.Globalization;
using System.Text;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

public static class BuyoutLedger
{
    public static string PopulationFlags(EmpireCompleteHumanView view) =>
        view.Meta?.BlockedEmpireActions?.FirstOrDefault(x=>x.ActionTypeName=="BuyoutWithPopulation")?.FailureFlags??"";
    public static string PopulationBlockCode(EmpireCompleteHumanView view)
    {
        var flags=PopulationFlags(view);
        return flags.Contains("ActionProhibited")?"PopulationBuyoutProhibited":
            flags.Contains("ActionLocked")?"PopulationBuyoutLocked":
            flags is "" or "None" or "0"?"":"PopulationBuyoutUnavailable";
    }

    /// <summary>
    /// Explains live empire-level <c>BuyoutWithPopulation</c> restriction flags (<c>ActionProhibited</c> /
    /// <c>ActionLocked</c>) strictly from the current view's <see cref="EmpireCompleteHumanView.Meta"/>
    /// and <see cref="TechnologyCompleteState.AllTechnologies"/> (zero hardcoded tech/civic names).
    /// Clarifies that Money and Influence buyouts are independent of <c>BuyoutWithPopulation</c>.
    /// </summary>
    public static string FormatPopulationPolicyDetail(EmpireCompleteHumanView? view)
    {
        if (view == null) return string.Empty;
        string flags = PopulationFlags(view);
        string code = PopulationBlockCode(view);
        if (code.Length == 0) return string.Empty;

        var techs = view.Technology?.AllTechnologies;
        if (code == "PopulationBuyoutProhibited")
        {
            var sources = new List<string>();
            if (techs != null)
            {
                foreach (var t in techs)
                {
                    if (t == null || !string.Equals(t.State, "Completed", StringComparison.OrdinalIgnoreCase))
                        continue;
                    bool prohibitsPop =
                        (t.PublicEffects != null && t.PublicEffects.Any(e =>
                            e != null &&
                            !string.IsNullOrWhiteSpace(e.Kind) &&
                            e.Kind.Contains("ProhibitAction", StringComparison.OrdinalIgnoreCase) &&
                            e.DefinitionNames != null &&
                            e.DefinitionNames.Any(d => string.Equals(d, "BuyoutWithPopulation", StringComparison.OrdinalIgnoreCase))))
                        || (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) && t.DefinitionEffects != null && t.DefinitionEffects.Any(line =>
                            !string.IsNullOrWhiteSpace(line) &&
                            line.Contains("ProhibitAction", StringComparison.OrdinalIgnoreCase) &&
                            line.Contains("BuyoutWithPopulation", StringComparison.OrdinalIgnoreCase)));
                    if (!prohibitsPop) continue;
                    string label = OfficialEnglishLocalization.FormatDefinitionLabel(t.LocalizedName, t.DefinitionName);
                    if (!sources.Contains(label, StringComparer.Ordinal))
                        sources.Add(label);
                }
            }

            string? ruleTitle = OfficialEnglishLocalization.TryResolveExactEnKey("%Prohibit_EmpireAction_BuyoutWithPopulationTitle");
            string titleTag = !string.IsNullOrWhiteSpace(ruleTitle) ? $" [{ruleTitle}]" : string.Empty;
            string cause = sources.Count > 0
                ? $"prohibited by {string.Join(", ", sources)}{titleTag}"
                : $"empire action BuyoutWithPopulation prohibited{titleTag}";
            return $" | PopBuyout=DISABLED ({flags} — {cause}; disables Population buyout only, Money/Influence buyout unaffected)";
        }

        if (code == "PopulationBuyoutLocked")
        {
            var unlockers = new List<string>();
            if (techs != null)
            {
                foreach (var t in techs)
                {
                    if (t == null) continue;
                    bool unlocksPop =
                        (t.UnlockedActions != null && t.UnlockedActions.Any(a => string.Equals(a, "BuyoutWithPopulation", StringComparison.OrdinalIgnoreCase)))
                        || (t.PublicEffects != null && t.PublicEffects.Any(e =>
                            e != null &&
                            !string.IsNullOrWhiteSpace(e.Kind) &&
                            e.Kind.Contains("UnlockAction", StringComparison.OrdinalIgnoreCase) &&
                            e.DefinitionNames != null &&
                            e.DefinitionNames.Any(d => string.Equals(d, "BuyoutWithPopulation", StringComparison.OrdinalIgnoreCase))));
                    if (!unlocksPop) continue;
                    string label = OfficialEnglishLocalization.FormatDefinitionLabel(t.LocalizedName, t.DefinitionName);
                    if (!unlockers.Contains(label, StringComparer.Ordinal))
                        unlockers.Add(label);
                }
            }
            string unlockHint = unlockers.Count > 0 ? $" · unlocks: {string.Join(", ", unlockers)}" : string.Empty;
            return $" | PopBuyout=Locked ({flags}{unlockHint}; disables Population buyout only, Money/Influence buyout unaffected)";
        }

        return $" | PopBuyout=Unavailable ({flags}; disables Population buyout only, Money/Influence buyout unaffected)";
    }

    public static bool Paused(QueuedConstructionDto row) =>
        row.Presentation?.Frozen==true ||
        row.FailureFlags?.Contains("ConstructionInsideBattle", StringComparison.OrdinalIgnoreCase) == true ||
        row.FailureFlags?.Contains("SettlementBesieged", StringComparison.OrdinalIgnoreCase) == true;

    // BuyoutConstructibleButton.ComputeBuyoutFailureFlags starts with the
    // presentation flags. The currency affordability checks only add failures.
    // Queue failure flags are a separate reading and never substitute for them.
    private static bool ButtonFailure(QueuedConstructionDto row) =>
        row.QueueIndex==0 && row.Presentation?.FailureFlags is string flags &&
        !string.IsNullOrWhiteSpace(flags) && flags is not ("None" or "0");

    public static string PurchaseStatus(QueuedConstructionDto row)
    {
        if (row.QueueIndex!=0 || row.Presentation is not {} ui || !ui.Frozen && !ButtonFailure(row))return "";
        static string Show(string? raw)=>string.IsNullOrWhiteSpace(raw) ? "?" : raw;
        string blocked=ButtonFailure(row) ? "Buyout blocked. " : "";
        bool stabilityLock = (row.FailureFlags?.Contains("IncorrectSettlementStabilityState", StringComparison.OrdinalIgnoreCase) == true) ||
                             (ui.FailureFlags?.Contains("IncorrectSettlementStabilityState", StringComparison.OrdinalIgnoreCase) == true);
        string stabilityNote = stabilityLock ? " [stability lock freezes affected items; PublicOrder/stability infrastructures may remain unblocked]" : "";
        return $" | {blocked}Frozen={ui.Frozen} QueueFlags={Show(row.FailureFlags)} UIFlags={Show(ui.FailureFlags)}{stabilityNote}";
    }

    public static decimal? MoneyAmount(QueuedConstructionDto row) =>
        ConstructionDuration.ObservedAmount(row.BuyoutMoneyExact, row.BuyoutMoneyCost);
    public static decimal? PopulationAmount(QueuedConstructionDto row) =>
        ConstructionDuration.ObservedAmount(row.BuyoutPopulationExact, row.BuyoutPopulationCost);
    public static decimal? InfluenceAmount(QueuedConstructionDto row) =>
        row.QueueIndex == 0 && row.Presentation is { InfluenceAllowed: true } ui
            ? ConstructionDuration.ObservedAmount(ui.InfluenceCostExact,ui.InfluenceCost) : null;

    public static bool HasMoneyPrice(QueuedConstructionDto row) =>
        row.Presentation is { } ui ? ui.MoneyAllowed && MoneyAmount(row).HasValue :
        MoneyAmount(row) > 0 && !CatalogBuyoutInputs.IsSharedParticipation(row);

    public static bool HasMoneyPrice(QueuedConstructionDto row, bool requirePresentation) =>
        row.Presentation is { } ui ? ui.MoneyAllowed && MoneyAmount(row).HasValue :
        !requirePresentation && MoneyAmount(row) > 0 && !CatalogBuyoutInputs.IsSharedParticipation(row);

    public static bool HasMoneyPrice(QueuedConstructionDto row, EmpireCompleteHumanView? view) =>
        HasMoneyPrice(row, view != null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 19));

    public static bool ValidPrice(float? cost)=>cost.HasValue && cost.Value>=0 && float.IsFinite(cost.Value);

    public static bool HasPopulationPrice(QueuedConstructionDto row)=>
        row.Presentation is { } ui ? ui.PopulationButtonVisible!=false && ui.PopulationAllowed && PopulationAmount(row).HasValue :
        PopulationAmount(row) > 0;

    public static bool HasInfluencePrice(QueuedConstructionDto row)=>
        row.Presentation is {InfluenceAllowed:true} && InfluenceAmount(row).HasValue;

    private static int StartupPopulation(QueuedConstructionDto row) =>
        row.Presentation is { Started: false } ui ? Math.Max(0,ui.InitialPopulationCost) : 0;

    public static bool CanUsePopulation(QueuedConstructionDto row,decimal? population) =>
        HasPopulationPrice(row) && row.Presentation?.PopulationAffordable != false &&
        population >= PopulationAmount(row) + StartupPopulation(row);

    public static string Influence(QueuedConstructionDto row,decimal? balance)
    {
        if (row.QueueIndex!=0 || row.Presentation is not { InfluenceAllowed: true } ui)return "";
        if (InfluenceAmount(row) is not decimal cost)return " | InfluenceBuyout=price unavailable";
        static string Amount(decimal value) => value.ToString("G29",CultureInfo.InvariantCulture);
        string status=ButtonFailure(row)?"blocked":Paused(row)?"paused":!balance.HasValue?"balance unknown":
            cost>0 && balance<cost?$"short {Amount(cost-balance.Value)}":
            !ui.InfluenceAffordable?"unavailable":!ui.InitialPopulationAffordable?"initial population check pending":
            $"balance after {Amount(balance.Value-cost)}";
        return $" | InfluenceBuyout=`{Amount(cost)} ({status})`";
    }

    public static string Population(QueuedConstructionDto row,decimal? population)
    {
        if (!HasPopulationPrice(row) || PopulationAmount(row) is not decimal price)return "unavailable";
        int extra=StartupPopulation(row);
        string cost=$"{price:0.###}"+(extra>0?$" + {extra:0.###} on start":"");
        if (ButtonFailure(row) || Paused(row))return cost+(ButtonFailure(row)?" (blocked)":" (paused)");
        string reason=!population.HasValue?"population unknown":CanUsePopulation(row,population)?$"remaining {population-price-extra:0.###}":
            "blocked";
        if (population==price+extra && CanUsePopulation(row,population)) reason+=" · spends all current population";
        return $"{cost} ({reason})";
    }

    public static string NativeProgress(QueuedConstructionDto row,ConstructionQueueTiming? timing=null) =>
        ProgressLine(row,timing,null);

    // The current city panel and queue receipt share the same row binding.
    // This affects labels only. Purchase availability and prices are independent.
    public static string PanelProgress(EmpireCompleteHumanView view,SettlementCompleteState city,
        QueuedConstructionDto row,ConstructionQueueTiming? timing,out bool linked)
    {
        linked=true;
        if(timing is not {IsShared:true} t || row.Category!="EmpireWideConstructionParticipation" ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))return NativeProgress(row,timing);
        string note=t.ParticipationScope(view,city,row,out linked);
        if(!linked || !ConstructionQueueTiming.CurrentSharedUi(view,row))
            return PurchaseStatus(row)+t.Observation+note;
        if(row.Presentation is {} ui && view.Economy?.FixedPointScale is >0 and int scale){
            // Preserve the old label only if its three decimals retain the whole UI value.
            bool Exact(decimal? value)=>value==null || value>=0m && value<=(int.MaxValue-1m)/scale &&
                decimal.Round(value.Value,3)==value.Value &&
                value.Value*scale==decimal.Truncate(value.Value*scale);
            if(Exact(ui.ProductionInvestedExact) && Exact(ui.ProductionCostExact))return NativeProgress(row,timing);
        }
        return ProgressLine(row,timing,note);
    }

    private static string ProgressLine(QueuedConstructionDto row,ConstructionQueueTiming? timing,string? scope)
    {
        var ui=row.Presentation;
        if (ui==null)return (timing?.Observation??"")+scope;
        string phase=ui.Frozen?"frozen":ui.Started?"started":"queued";
        string turns=ConstructionQueueTiming.DisplayedTurns(row) is int t?$"{t}t":"unknown";
        string duration=ui.ProductionTurns is >0 and <int.MaxValue?$" · base build time from 0 reserve {ui.ProductionTurns}t":"";
        string first=ui.InitialPopulationCost>0 && !ui.Started?
            $" · start requires {ui.InitialPopulationCost} Pop ({(ui.InitialPopulationAffordable?"affordable":"blocked")})":"";
        string labor=row.QueueIndex==0 && HasPopulationPrice(row) && ui.PopulationBuyoutIndustry>0 ?
            $" · Pop buyout provides {ui.PopulationBuyoutIndustry:0.###} Ind (native pop = Ceiling((cost-invested)/rate), min 1 pop when rawPop < 1)":"";
        string observation=timing.HasValue && (row.QueueIndex==0 || timing.Value.Besieged || timing.Value.HasTailTimers)?timing.Value.Observation:$" · remaining {turns}";
        string uiProgress=ui.ProductionInvestedExact.HasValue || ui.ProductionCostExact.HasValue
            ? $" · UI progress {ConstructionQueueTiming.Amount(ui.ProductionInvestedExact)}/{ConstructionQueueTiming.Amount(ui.ProductionCostExact)} Ind"
            : "";
        if(timing?.IsShared==true || row.Category=="EmpireWideConstructionParticipation"){
            // A contributing city can correctly show zero in its own UI
            // while the parent wonder already has accumulated production.
            string parent=timing?.IsShared==true?timing.Value.Progress:"?/?";
            string local=ui.ProductionInvestedExact.HasValue || ui.ProductionCostExact.HasValue
                ? $" · local participation UI {ConstructionQueueTiming.Amount(ui.ProductionInvestedExact)}/{ConstructionQueueTiming.Amount(ui.ProductionCostExact)} Ind"
                : "";
            uiProgress=scope??$" · shared project total {parent} Ind{local}";
        }
        return PurchaseStatus(row)+$" | Game UI {phase}{uiProgress} · displayed gain {CityReadings.Value(ui.ProductionGainExact, ui.ProductionGain)?.ToString("0.###") ?? "unknown"} Ind{timing?.DisplayedGainBasis}{observation}{duration}{first}{labor}";
    }

    /// <summary>
    /// Formats live catalog buyout extras (<c>MoneyCompletionExact</c>, <c>BuyoutInfluenceExact</c>,
    /// <c>CanAffordPopulationBuyout</c>) strictly when populated and permitted by engine buyout legality.
    /// </summary>
    public static string FormatAvailableBuyoutExtras(AvailableConstructionDto? item)
    {
        if (item == null) return string.Empty;
        var parts = new List<string>(3);
        if (item.MoneyCompletionExact is decimal comp && comp > 0m)
            parts.Add($"MoneyCompletion=`{comp:0.###}`");
        if (CatalogBuyoutRules.EvaluateChannelEligible(item, "Influence") == true && item.BuyoutInfluenceExact is decimal buyInf && buyInf >= 0m)
        {
            decimal? shownTotal = item.UiBuyoutPrices?.TotalBuyoutWithInfluenceCost
                ?? ConstructionDuration.ObservedAmount(item.InfluenceTotalExact, item.InfluenceTotalCost);
            if (!shownTotal.HasValue || shownTotal.Value != buyInf)
                parts.Add($"InfBuyout=`{buyInf:0.###}`");
        }
        if (CatalogBuyoutRules.EvaluateChannelEligible(item, "Population") == true && item.CanAffordPopulationBuyout is bool canPop)
        {
            string popAmt = item.BuyoutPopulationExact is decimal popCost && popCost >= 0m
                ? $"`{popCost:0.###}` "
                : string.Empty;
            parts.Add($"PopBuyout={popAmt}({(canPop ? "affordable" : "unaffordable")})");
        }
        return parts.Count == 0 ? string.Empty : ", " + string.Join(", ", parts);
    }

    public static bool HasMoney(decimal? balance, decimal? cost) =>
        cost is >= 0m && (cost==0 || balance>=cost);

    // A positive startup charge can block the current cash button even
    // when the treasury alone covers the quoted price.
    internal static bool PendingPopulation(QueuedConstructionDto row) =>
        row.QueueIndex==0 && row.Presentation is {Started:false,InitialPopulationCost:>0,InitialPopulationAffordable:false};

    public static string Price(QueuedConstructionDto row, decimal? balance)
    {
        if (!HasMoneyPrice(row) || MoneyAmount(row) is not decimal cost) return "unavailable";
        if (ButtonFailure(row) || Paused(row))return $"{cost:0.###}"+(ButtonFailure(row)?" (blocked)":" (paused)");
        if (!balance.HasValue) return $"{cost:0.###} (balance unavailable)";
        if (row.Presentation?.MoneyAffordable==false && (cost==0 || balance>=cost))return $"{cost:0.###} (game reports unaffordable)";
        if (PendingPopulation(row) && HasMoney(balance,cost))return $"{cost:0.###} (initial population check blocked)";
        return HasMoney(balance,cost)
            ? $"{cost:0.###} (balance after {balance-cost:0.###})"
            : $"{cost:0.###} (short {cost-balance:0.###})";
    }

    // Pagination is applied to the final rendered player text by PanelPages.
    // A pre-selection quota would make later catalog rows unreachable.
    private static string Num(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string FormatDirectCurrency(CatalogQuote.DirectCurrencyQuote quote,bool native, decimal? balance, out bool affordable)
    {
        affordable = false;
        string label = quote.Currency switch
        {
            "Money" => "Money",
            "Influence" => "Influence",
            "Population" => "Pop",
            _ => quote.Currency
        };
        decimal total = quote.TotalAmount;
        if(native && quote.FromUiTotal)
        {
            affordable=quote.EngineAffordable==true;
            string state=quote.EngineAffordable switch { true=>"Affordable", false=>"Unaffordable", _=>"unknown" };
            return FormattableString.Invariant($"{label}={total:G29} [catalog {state}]");
        }
        string breakdown = !quote.FromUiTotal &&
            quote.StartAmount is > 0m &&
            quote.BuyoutComponent.HasValue &&
            total == quote.StartAmount.Value + quote.BuyoutComponent.Value
            ? $" (start {Num(quote.StartAmount.Value)} + buyout {Num(quote.BuyoutComponent.Value)})"
            : string.Empty;

        string status;
        if (total==0m && quote.EngineAffordable==true)
        {
            // Treasury.CanAfford and Culture.CanAffordWithInfluence handle
            // an explicit zero before comparing with a possibly negative stock.
            affordable=true;
            status="Affordable";
        }
        else if (quote.EngineAffordable == false)
        {
            status = total>0m && balance.HasValue && balance.Value < total
                ? $"Short {Num(total - balance.Value)}"
                : "Unaffordable";
        }
        else if (total==0m && balance<0m)
        {
            status="payment unconfirmed";
        }
        else if (balance.HasValue)
        {
            if (balance.Value < total)
            {
                status = $"Short {Num(total - balance.Value)}";
            }
            else if (!quote.FromUiTotal && quote.Currency == "Money" && quote.CompletionComponent is > 0m && quote.EngineAffordable != true)
            {
                status = "payment unconfirmed";
            }
            else
            {
                affordable = true;
                status = "Affordable";
            }
        }
        else if (quote.EngineAffordable == true)
        {
            affordable = true;
            status = "Affordable";
        }
        else
        {
            status = quote.Currency == "Population" ? "pop unknown" : "balance unknown";
        }

        return $"{label}={Num(total)}{breakdown} [{status}]";
    }

    private sealed record DirectBuyoutRow(int Group, bool AnyAffordable, decimal PrimaryCost, string DefName, string RenderedLine);

    private static void AppendDirectBuyoutCandidates(
        StringBuilder sb,
        SettlementCompleteState city,
        decimal? moneyBalance,
        decimal? influenceBalance,
        string popBlockCode,
        bool queueEmpty,
        EmpireCompleteHumanView view,
        AvailableConstructionDto? selected=null)
    {
        var available = city.AvailableConstructions;
        decimal? cityPop = CityReadings.Population(city);
        bool popBlockedByEmpire = popBlockCode.Length > 0;
        var candidates = new List<DirectBuyoutRow>();

        if (available != null)
        {
            foreach (var c in available)
            {
                if (c == null || !c.IsAvailable || selected!=null && !ReferenceEquals(selected,c)) continue;
                if (c.IsSharedParticipation==true && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) &&
                    CatalogQuote.ProjectPopulationQuote(view,city,c).Length==0)continue;
                string def = c.DefinitionName ?? string.Empty;

                var moneyQ = CatalogQuote.TryGetDirectQuote(c, "Money");
                var infQ = CatalogQuote.TryGetDirectQuote(c, "Influence");
                var popQ = popBlockedByEmpire ? null : CatalogQuote.TryGetDirectQuote(c, "Population");
                if (moneyQ == null && infQ == null && popQ == null) continue;
                bool native=ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) && c.UiBuyoutPrices!=null;

                bool anyAffordable = false;
                var parts = new List<string>(7) { $"Ind={ConstructionQueueTiming.CatalogCost(c)}" };

                decimal? startPop = CatalogQuote.StartPopulation(c);
                if (startPop is > 0m && (popQ == null || moneyQ != null || infQ != null)) parts.Add($"StartPop={Num(startPop.Value)}");
                decimal? startInf = CatalogQuote.StartInfluence(c);
                if (startInf is > 0m && (infQ == null || moneyQ != null || popQ != null)) parts.Add($"StartInf={Num(startInf.Value)}");
                // AvailableConstructionInfo.MoneyCost includes both the initial and completion charges.
                if (c.UiBuyoutPrices is { } ui && (infQ!=null || popQ!=null))
                {
                    if (ui.MoneyCost is >0m)
                        parts.Add($"Money (start + completion)={Num(ui.MoneyCost.Value)}");
                    else if (ui.MoneyCost==null)parts.Add("Money (start + completion)=unknown");
                }
                else if (moneyQ==null && CatalogQuote.StartMoney(c) is decimal startMoney && startMoney>0m)
                    parts.Add($"StartMoney={Num(startMoney)}");

                if (moneyQ is { } mq)
                {
                    parts.Add(FormatDirectCurrency(mq,native, moneyBalance, out bool aff));
                    anyAffordable |= aff;
                    if (!mq.FromUiTotal && mq.CompletionComponent is > 0m)
                        parts.Add($"MoneyCompletion={Num(mq.CompletionComponent.Value)}");
                }
                if (infQ is { } iq)
                {
                    parts.Add(FormatDirectCurrency(iq,native, influenceBalance, out bool aff));
                    anyAffordable |= aff;
                }
                if (popQ is { } pq)
                {
                    parts.Add(FormatDirectCurrency(pq,native, cityPop, out bool aff));
                    anyAffordable |= aff;
                }
                else if (popBlockCode == "PopulationBuyoutProhibited")
                {
                    parts.Add("PopBuyout=DISABLED");
                }
                else if (popBlockCode == "PopulationBuyoutLocked")
                {
                    parts.Add("PopBuyout=Locked");
                }

                bool requiresHex = EnginePanelInspector.RequiresMapHex(c);
                parts.Add(native && !c.IsPositionable.HasValue ? "[placement unknown]" :
                    requiresHex ? "[map x,y required]" : "[city-wide]");

                int group = requiresHex
                    ? 0
                    : (def.StartsWith("Infrastructure_", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(c.Category, "SettlementImprovement", StringComparison.OrdinalIgnoreCase))
                        ? 1
                        : 2;
                decimal primaryCost = moneyQ?.TotalAmount ?? infQ?.TotalAmount ?? popQ?.TotalAmount ?? decimal.MaxValue;
                string label = OfficialEnglishLocalization.FormatDefinitionLabel(c.LocalizedName, def);
                candidates.Add(new DirectBuyoutRow(group, anyAffordable, primaryCost, def, $"    - {label} | {string.Join(" | ", parts)}"));
            }
        }

        if (candidates.Count == 0)
        {
            if (queueEmpty)
                sb.AppendLine("- **Selectable Direct-Buyout Prices**: No priced selectable constructibles in snapshot.");
            return;
        }

        var groups = new List<DirectBuyoutRow>[3];
        for (int g = 0; g < 3; g++)
        {
            int idx = g;
            groups[g] = candidates
                .Where(r => r.Group == idx)
                .OrderBy(r => r.AnyAffordable ? 0 : 1)
                .ThenBy(r => r.PrimaryCost)
                .ThenBy(r => r.DefName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        sb.AppendLine($"- **Selectable Direct-Buyout Prices** ({candidates.Count} priced available)");
        if (selected==null)
            sb.AppendLine($"  Select one price with targetId={city.SettlementGuid}:buyout:item:<definitionName>. "+
                "Follow next page with the same targetId. A catalog check is not an order receipt.");
        if (selected==null && groups[0].Count>0)
            sb.AppendLine($"  For [map x,y required] items, inspect valid hexes via map_city(cityId=\"{city.SettlementGuid}\", previewItem=\"<definitionName>\", compact=true, freeOnly=true) before passing x,y to city_buyout(available=true).");
        string[] groupNames = { "Districts", "Infrastructures", "Units/Projects" };
        for(int g=0;g<groups.Length;g++)
        {
            if(groups[g].Count==0)continue;
            sb.AppendLine($"  - *{groupNames[g]}*");
            foreach(var item in groups[g])sb.AppendLine(item.RenderedLine);
        }
    }

    public static string? Selected(EmpireCompleteHumanView view, string? selector)
    {
        string raw=selector?.Trim()??"";
        if (raw.StartsWith('"'))return null;
        string[] terms=raw.Split(':',StringSplitOptions.TrimEntries);
        if(terms.Length<3 || terms[1].ToLowerInvariant() is not ("buyout" or "buyouts"))return null;
        if(terms.Length==3 && terms[2].ToLowerInvariant() is "compact" or "brief" or "short" or "full")return null;
        const string syntax="ERROR: Use <cityId>:buyout with the page field, or <cityId>:buyout:item:<definitionName>.";
        if(terms.Length!=4 || !terms[2].Equals("item",StringComparison.OrdinalIgnoreCase) ||
            !ulong.TryParse(terms[0],NumberStyles.None,CultureInfo.InvariantCulture,out var id) || id==0 ||
            id.ToString(CultureInfo.InvariantCulture)!=terms[0] || string.IsNullOrWhiteSpace(terms[3]) ||
            terms[3].Any(char.IsControl))return syntax;
        const string missing="ERROR: No unique priced entry on that city menu. Check <cityId>:buyout for this city's listed direct prices and <cityId>:queue for its current head. A catalog cost alone is insufficient.";
        if (view.Meta==null || view.Meta.WorldSeed.HasValue || view.UnavailableSections is not {Count:0} ||
            view.Settlements?.Where(c=>c?.SettlementGuid==id).Take(2).ToArray() is not [{Status:"City"} city] ||
            city.AvailableConstructions?.Where(c=>c?.DefinitionName==terms[3]).Take(2).ToArray() is not [{IsAvailable:true} item])
            return missing;
        var output=new StringBuilder();
        AppendDirectBuyoutCandidates(output,city,BalanceReading.Money(view.Economy),BalanceReading.Influence(view.Economy),
            PopulationBlockCode(view),false,view,item);
        if (output.Length==0)return missing;
        return $"### cityId={id} · T{view.Meta.Turn} · F{view.Meta.SandboxFrame}\n"+
            output.ToString().TrimEnd();
    }

    public static string Render(EmpireCompleteHumanView view, List<SettlementCompleteState> matches)
    {
        var balance = BalanceReading.Money(view.Economy);
        var influenceBalance = BalanceReading.Influence(view.Economy);
        string popPolicy = FormatPopulationPolicyDetail(view);
        string popBlockCode = PopulationBlockCode(view);
        string infHeader = influenceBalance.HasValue ? $" | influence {TreasuryReading.Stock(influenceBalance)}" : string.Empty;
        var sb = new StringBuilder($"## Queued buyouts | treasury {TreasuryReading.Stock(balance)}{infHeader}\n");
        sb.AppendLine("Only the current construction in each city has a queued buyout. Recheck after spending or queue changes. Native population buyout uses Ceiling((cost-invested)/rate) (minimum 1 pop when rawPop < 1).");
        int count = 0;
        // Owned camps have no city catalog. A verified head can independently offer Influence.
        foreach (var camp in matches.Where(s => s.Status == "Camp"))
        {
            if (camp.SettlementGuid == 0 || view.Settlements.Count(s => s.SettlementGuid == camp.SettlementGuid) != 1 ||
                !view.Settlements.Contains(camp) || view.Meta.WorldSeed.HasValue || view.UnavailableSections is not { Count: 0 } ||
                camp.ConstructionQueue is not [ { QueueIndex: 0, ConstructionId: > 0, Presentation: { InfluenceAllowed: true } } head, .. ] ||
                camp.ConstructionQueue.Any(item => item == null) || camp.ConstructionQueue.Count(item => item.QueueIndex == 0) != 1 ||
                camp.ConstructionQueue.Count(item => item.ConstructionId == head.ConstructionId) != 1) continue;
            string label = OfficialEnglishLocalization.FormatDefinitionLabel(head.LocalizedName,head.DefinitionName);
            string stamp = head.Presentation.ConstructionQueueFrame is int frame && frame >= 0 ? $" | queue frame {frame}" : "";
            sb.AppendLine($"### Camp cityId={camp.SettlementGuid} | T{view.Meta.Turn} F{view.Meta.SandboxFrame}{stamp}");
            sb.AppendLine($"- index=0 {label} | row {head.ConstructionId}{Influence(head,influenceBalance)}{PurchaseStatus(head)}");
            count++;
        }
        foreach (var city in matches.Where(s => string.Equals(s.Status,"City",StringComparison.OrdinalIgnoreCase)))
        {
            sb.AppendLine($"### cityId={city.SettlementGuid} | Pop {CityReadings.Text(CityReadings.Population(city))}{popPolicy}");
            count++;
            var queue = city.ConstructionQueue ?? new List<QueuedConstructionDto>();
            bool queueEmpty = queue.Count == 0;
            if (queueEmpty) sb.AppendLine(ConstructionQueueTiming.Empty(city,view) ? "- Empty queue." :
                "- Queue unavailable. Recheck the city queue before a queued buyout.");
            foreach (var q in queue.Where(q=>q.QueueIndex==0))
            {
                string qLabel = OfficialEnglishLocalization.FormatDefinitionLabel(q.LocalizedName, q.DefinitionName);
                string site = q.TargetTileIndex >= 0 ? $" @({q.TargetColumn},{q.TargetRow})" : "";
                string blocked = Paused(q) ? $"PAUSED [{q.FailureFlags}] | " : "";
                string pop=Population(q,CityReadings.Population(city));
                if (pop == "unavailable" && popBlockCode == "PopulationBuyoutProhibited")
                    pop = "unavailable (ActionProhibited — Money/Influence unaffected)";
                string money=HasMoneyPrice(q,view) ? Price(q,balance) :
                    HasMoneyPrice(q) ? "unconfirmed (no current city quote)" : "unavailable";
                sb.AppendLine($"- index={q.QueueIndex} {qLabel}{site} | {blocked}Money {money} | Pop {pop}{Influence(q,influenceBalance)}{PanelProgress(view,city,q,ConstructionQueueTiming.IsParticipation(q,view)?ConstructionQueueTiming.For(q,city,view):null,out _)}");
            }
            AppendDirectBuyoutCandidates(sb, city, balance, influenceBalance, popBlockCode, queueEmpty,view);
        }
        return count == 0 ? "No matching city queue. Direct purchases use available=true and an exact listed item. Supply x,y only when a site is required." : sb.ToString().TrimEnd();
    }
}
