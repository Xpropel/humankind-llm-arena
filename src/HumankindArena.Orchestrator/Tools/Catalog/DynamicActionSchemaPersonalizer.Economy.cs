using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Dynamic per-call schema narrowing for settlement, economy, research, grievance, trade, map-ping,
/// and gift currency tool parameters. Strictly reads the viewer's own live state, fails open when
/// a field is null/unknown/ambiguous, never emits an empty enum, and never mutates shared catalog specs.
/// </summary>
internal static partial class DynamicActionSchemaPersonalizer
{
    private static readonly string[] CanonicalCityQueueOps =
        { "add", "top", "start_shared", "shared", "leave_shared", "move", "remove" };

    private static readonly string[] CanonicalCityBuyoutModes =
        { "money", "pop", "influence" };

    private static readonly string[] CanonicalDepositOps =
        { "invest", "buyout" };

    private static readonly string[] CanonicalDepositCurrencies =
        { "Money", "Influence", "Population" };

    private static readonly string[] CanonicalResearchQueueOps =
        { "add", "top", "move", "remove" };

    private static readonly string[] CanonicalGiftCurrencies =
        { "Money", "Influence" };

    private static readonly string[] CanonicalTradeOps =
        { "buy", "reduce" };

    private static readonly string[] CanonicalTradeCategories =
        { "Luxury", "Strategic" };

    private static readonly string[] CanonicalMapPingOps =
        { "create", "withdraw", "acknowledge" };

    private static bool HasUnavailableSections(EmpireCompleteHumanView view) =>
        view.UnavailableSections != null && view.UnavailableSections.Count > 0;

    private static void SetNarrowedEnum(JsonObject prop, IReadOnlyList<string> values, string description)
    {
        if (values.Count == 0)
            return;
        var arr = new JsonArray();
        for (int i = 0; i < values.Count; i++)
            arr.Add(values[i]);
        prop["enum"] = arr;
        prop["description"] = description;
    }

    internal static void EnrichCityAdmin(JsonObject props, EmpireCompleteHumanView view)
    {
        if (!(props["op"] is JsonObject opProp) || view?.Meta == null || view.Meta.EmpireIndex < 0)
            return;
        if (view.Settlements == null || HasUnavailableSections(view))
            return;
        if (view.Settlements.Any(s => s != null && string.IsNullOrWhiteSpace(s.Status)))
            return;

        int seat = view.Meta.EmpireIndex;
        var ownCities = view.Settlements
            .Where(s => s != null && s.SettlementGuid != 0 &&
                        string.Equals(s.Status, "City", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var allowed = new List<string>(SimulationOrderToolHandler.CityAdminOps.Count);
        foreach (string op in SimulationOrderToolHandler.CityAdminOps)
        {
            if (IsCityAdminOpEligible(view, seat, ownCities, op))
                allowed.Add(op);
        }

        if (allowed.Count > 0)
            SetNarrowedEnum(opProp, allowed, $"Live admin ops: {string.Join("|", allowed)}.");
    }

    private static bool IsCityAdminOpEligible(
        EmpireCompleteHumanView view,
        int seat,
        List<SettlementCompleteState> ownCities,
        string op)
    {
        switch (op)
        {
            case "procession":
            case "inquisition":
            case "banish":
            case "sacrifice":
                return ownCities.Count > 0 && IsTimedCityAdminOpEligible(view, ownCities, op);

            case "merge_city":
                if (ownCities.Count < 2)
                    return false;
                if (ownCities.Any(c => c.AbsorbableCities == null))
                    return true;
                if (ownCities.Any(c => c.AbsorbableCities.Any(m => m != null && m.CanMergeNow)))
                    return true;
                return HasUnknownOrReadySummary(ownCities, "merge_city");

            case "buy_territory":
                if (ownCities.Count == 0)
                    return false;
                if (ownCities.Any(c => c.PurchasableTerritories == null))
                    return true;
                if (ownCities.Any(c => c.PurchasableTerritories.Any(t => t != null && t.CanBuyNow)))
                    return true;
                return HasUnknownOrReadySummary(ownCities, "buy_territory");

            case "liberate":
                if (ownCities.Count == 0)
                    return false;
                return !AllCitiesExplicitlyBlockSummary(ownCities, "liberate");

            case "change_capital":
                if (ownCities.Count <= 1)
                    return false;
                int? capitalCd = view.Meta.EmpireInfo?.ChangeCapitalRemainingCooldown;
                if (capitalCd.HasValue && capitalCd.Value > 0)
                    return false;
                return !AllCitiesExplicitlyBlockSummary(ownCities, "change_capital");

            case "unclaim_wonder":
                return IsUnclaimWonderEligible(view, seat);

            case "policy":
                return ownCities.Count > 0;

            case "remove_improvement":
                if (ownCities.Count == 0)
                    return false;
                if (ownCities.Any(c => c.BuiltInfrastructuresObserved != true || c.BuiltInfrastructures == null))
                    return true;
                return ownCities.Any(c => c.BuiltInfrastructures.Any(b =>
                    b != null && b.IsLastOfFamily == true && !string.IsNullOrWhiteSpace(b.DefinitionName)));

            default:
                return true;
        }
    }

    private static bool IsTimedCityAdminOpEligible(
        EmpireCompleteHumanView view,
        List<SettlementCompleteState> ownCities,
        string op)
    {
        foreach (var city in ownCities)
        {
            var action = CityActionQuote.For(city, op);
            var summary = FindSummaryRow(city, op);
            if (action == null && summary == null)
                return true;

            bool availableFlag = (action != null && action.IsAvailable) ||
                                 (summary != null && (summary.AvailabilityKnown != true || summary.CanDoNow || summary.IsAvailable));
            if (!availableFlag)
                continue;

            var quote = CityActionQuote.Read(view, city, op);
            if (quote == null || string.IsNullOrEmpty(quote.Failure))
                return true;
        }
        return false;
    }

    private static bool IsUnclaimWonderEligible(EmpireCompleteHumanView view, int seat)
    {
        var wonders = view.WondersAndProjects?.ArtificialWonders;
        if (wonders == null)
            return true;

        if (LiveSocietyReadout.Current(view))
        {
            if (EnginePanelInspector.WonderRelease(view) != null)
                return true;
            return wonders.Any(w => w != null &&
                (w.IsClaimedByViewer || w.ClaimerEmpireIndex == seat || w.ClaimedByEmpireIndex == seat) &&
                !w.IsBuilt && !w.IsInConstruction && !w.UnclaimAvailabilityKnown);
        }

        return wonders.Any(w => w != null &&
            (w.IsClaimedByViewer || w.ClaimerEmpireIndex == seat || w.ClaimedByEmpireIndex == seat) &&
            !w.IsBuilt &&
            (w.CanUnclaimNow || !w.UnclaimAvailabilityKnown ||
             string.Equals(w.Status, "Claimed", StringComparison.OrdinalIgnoreCase)));
    }

    private static SettlementActionSummaryDto? FindSummaryRow(SettlementCompleteState city, string op)
    {
        if (city.SettlementActionSummaries == null)
            return null;
        return city.SettlementActionSummaries.FirstOrDefault(r =>
            r != null && string.Equals(r.OperationName, op, StringComparison.OrdinalIgnoreCase));
    }

    private static bool HasUnknownOrReadySummary(List<SettlementCompleteState> ownCities, string op)
    {
        foreach (var city in ownCities)
        {
            var row = FindSummaryRow(city, op);
            if (row != null && (row.AvailabilityKnown != true || row.CanDoNow))
                return true;
        }
        return false;
    }

    private static bool AllCitiesExplicitlyBlockSummary(List<SettlementCompleteState> ownCities, string op)
    {
        bool sawAny = false;
        foreach (var city in ownCities)
        {
            var row = FindSummaryRow(city, op);
            if (row == null || row.AvailabilityKnown != true || row.CanDoNow || row.IsAvailable)
                return false;
            sawAny = true;
        }
        return sawAny;
    }

    // A single provider call can include other actions before the first
    // queue edit. Advertise only current ops, without predicting a toggle.
    internal static string QueueModeHint(EmpireCompleteHumanView view)
    {
        if(view?.Meta is not {IsAlive:true,WorldSeed:null,BridgeVersion:"0.6.20",Turn:>0,EmpireIndex:>=0,
            SeatObservationSequence:>0,SandboxFrame:>=0} m || string.IsNullOrWhiteSpace(m.GameId) ||
            string.IsNullOrWhiteSpace(m.LoadId) || m.CapturedAtUtc==default || view.UnavailableSections is not {Count:0} ||
            view.Settlements is not {Count:>0} list || list.Any(s=>s==null || s.SettlementGuid==0 || s.IsAbleToProduce ||
                s.AvailableConstructions==null || s.ConstructionQueue==null || s.ObservedConstructionQueueLength!=s.ConstructionQueue.Count) ||
            list.Select(s=>s.SettlementGuid).Distinct().Count()!=list.Count ||
            !AffinityChoices.Scoped(view) || view.EraAndCulture.AffinityTargets.Ability!=AffinityChoices.Scientist)return "";
        var targets=view.EraAndCulture.AffinityTargets.Targets;
        if(!list.Any(s=>s.Status=="City" && s.ScienceModeActive && !s.IndustryModeActive && !s.MoneyModeActive &&
            s.LiveMeasures?.ExactYields?.Industry==0 && s.ConstructionQueue.Count>0 &&
            targets.Any(t=>t.TargetId==s.SettlementGuid && t.ToggledOn==true && AffinityChoices.Ready(t))))return "";
        return $" At F{m.SandboxFrame} no settlement reports production enabled. Science mode is active. "+
            "After a mode change, check its result and the refreshed queue menu before choosing a new entry.";
    }

    private static void EnrichCityQueue(JsonObject props, EmpireCompleteHumanView view)
    {
        if (!(props["op"] is JsonObject opProp) || view?.Settlements == null || HasUnavailableSections(view))
            return;

        var own = view.Settlements.Where(s => s != null && s.SettlementGuid != 0).ToList();
        if (own.Count == 0)
            return;

        bool anyQueueUnknown = own.Any(s =>
            s.ConstructionQueue == null ||
            (s.ObservedConstructionQueueLength.HasValue && s.ObservedConstructionQueueLength.Value != s.ConstructionQueue.Count));
        int maxQueueLen = own
            .Where(s => s.ConstructionQueue != null)
            .Select(s => s.ConstructionQueue.Count)
            .DefaultIfEmpty(0)
            .Max();
        bool anyAvailableUnknown = own.Any(s => s.AvailableConstructions == null);
        bool anyCanProduce = anyAvailableUnknown || own.Any(s => s.IsAbleToProduce);
        bool anyQueuedShared = anyQueueUnknown || own.Any(s =>
            s.ConstructionQueue != null && s.ConstructionQueue.Any(q => q != null && CatalogBuyoutInputs.IsSharedParticipation(q)));
        bool anyCatalogShared = anyAvailableUnknown || own.Any(s =>
            s.AvailableConstructions.Any(a => a != null && CatalogBuyoutInputs.IsSharedParticipation(a)));
        bool anyCatalogProjectOrWonder = anyAvailableUnknown || own.Any(s =>
            s.AvailableConstructions.Any(a => a != null && (a.IsEmpireWideConstruction == true || a.IsArtificialWonder == true)));

        var ewcs = view.WondersAndProjects?.EmpireWideConstructions;
        bool ewcKnown = ewcs != null;
        bool anyOwnActiveEwc = ewcs != null && ewcs.Any(p =>
            p != null && p.IsAllocated && p.EmpireIndex == view.Meta.EmpireIndex &&
            (string.Equals(p.Status, "InConstruction", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(p.Status, "Freezed", StringComparison.OrdinalIgnoreCase)));
        bool anyClaimedUnplacedWonder = view.WondersAndProjects?.ArtificialWonders != null &&
            view.WondersAndProjects.ArtificialWonders.Any(w => w != null &&
                (w.IsClaimedByViewer || w.ClaimerEmpireIndex == view.Meta.EmpireIndex) &&
                !w.IsBuilt && !w.IsInConstruction);

        var ops = new List<string>(CanonicalCityQueueOps.Length);
        if (anyCanProduce)
        {
            ops.Add("add");
            ops.Add("top");
        }
        if (!ewcKnown || anyClaimedUnplacedWonder || anyCatalogShared || anyCatalogProjectOrWonder)
            ops.Add("start_shared");
        if (!ewcKnown || anyOwnActiveEwc || anyCatalogShared)
            ops.Add("shared");
        if (!ewcKnown || anyQueuedShared)
            ops.Add("leave_shared");
        if (anyQueueUnknown || maxQueueLen >= 2)
            ops.Add("move");
        if (anyQueueUnknown || maxQueueLen >= 1)
            ops.Add("remove");

        if (ops.Count > 0)
            SetNarrowedEnum(opProp, ops, $"Live queue ops: {string.Join("|", ops)}."+(anyCanProduce?"":QueueModeHint(view)));
    }

    private static void EnrichCityBuyout(JsonObject props, EmpireCompleteHumanView view)
    {
        if (!(props["mode"] is JsonObject modeProp) || view?.Settlements == null || HasUnavailableSections(view))
            return;

        var own = view.Settlements.Where(s => s != null && s.SettlementGuid != 0).ToList();
        if (own.Count == 0)
            return;

        decimal? moneyStock = BalanceReading.Money(view.Economy);
        decimal? infStock = BalanceReading.Influence(view.Economy);
        bool popGloballyBlocked = BuyoutLedger.PopulationBlockCode(view).Length > 0;
        bool unknown = false;
        bool moneyOk = false;
        bool popOk = false;
        bool infOk = false;

        foreach (var city in own)
        {
            if (city.ConstructionQueue == null || city.AvailableConstructions == null)
            {
                unknown = true;
                break;
            }

            foreach (var q in city.ConstructionQueue)
            {
                if (q == null || q.QueueIndex != 0)
                    continue;
                if (q.Presentation == null)
                {
                    unknown = true;
                    break;
                }
                if (!BuyoutLedger.Paused(q))
                {
                    if (q.Presentation.MoneyAllowed && q.Presentation.MoneyAffordable)
                        moneyOk = true;
                    if (q.Presentation.PopulationAllowed && q.Presentation.PopulationAffordable && !popGloballyBlocked)
                        popOk = true;
                    if (q.Presentation.InfluenceAllowed && q.Presentation.InfluenceAffordable)
                        infOk = true;
                }
            }

            if (unknown)
                break;

            foreach (var row in city.AvailableConstructions)
            {
                if (row == null || string.IsNullOrWhiteSpace(row.DefinitionName) || !row.IsAvailable)
                    continue;
                bool? mElig = CatalogQuote.Currency(row, "Money");
                bool? pElig = CatalogQuote.Currency(row, "Population");
                bool? iElig = CatalogQuote.Currency(row, "Influence");
                if (!mElig.HasValue || !pElig.HasValue || !iElig.HasValue)
                {
                    unknown = true;
                    break;
                }
                if (mElig.Value && (row.CanAffordMoneyBuyout == true ||
                    (!row.CanAffordMoneyBuyout.HasValue && (!moneyStock.HasValue || moneyStock.Value > 0m))))
                    moneyOk = true;
                if (pElig.Value && !popGloballyBlocked && (row.CanAffordPopulationBuyout == true ||
                    row.CanAffordOrderPopulationBuyout == true ||
                    (!row.CanAffordPopulationBuyout.HasValue && !row.CanAffordOrderPopulationBuyout.HasValue)))
                    popOk = true;
                if (iElig.Value && (row.CanAffordInfluenceBuyout == true ||
                    (!row.CanAffordInfluenceBuyout.HasValue && (!infStock.HasValue || infStock.Value > 0m))))
                    infOk = true;
            }

            if (unknown)
                break;
        }

        if (unknown)
            return;

        var modes = new List<string>(CanonicalCityBuyoutModes.Length);
        if (moneyOk) modes.Add("money");
        if (popOk) modes.Add("pop");
        if (infOk) modes.Add("influence");
        if (modes.Count > 0)
            SetNarrowedEnum(modeProp, modes, moneyOk ? "Cities share Money. Recheck between batches." : $"Live buyout modes: {string.Join("|", modes)}.");
    }

    private static void EnrichDevelopDeposit(JsonObject props, EmpireCompleteHumanView view)
    {
        if (view?.Settlements == null || HasUnavailableSections(view))
            return;

        string orientation = view.EraAndCulture?.AffinityOrientation ?? string.Empty;
        bool canInvest;
        if (string.IsNullOrWhiteSpace(orientation))
        {
            canInvest = true;
        }
        else if (!string.Equals(orientation.Trim(), "Merchant", StringComparison.OrdinalIgnoreCase))
        {
            canInvest = false;
        }
        else
        {
            var pi = view.EraAndCulture?.PowerInvestor;
            canInvest = pi == null || !PowerInvestorRules.Scoped(view) ||
                        pi.Deposits.Any(d => PowerInvestorRules.Ready(view, d));
        }

        var own = view.Settlements.Where(s => s != null && s.SettlementGuid != 0).ToList();
        if (own.Any(s => s.DepositDevelopmentOptions == null))
            return;

        var candidates = own.SelectMany(s=>s.DepositDevelopmentOptions
            .Where(d=>d!=null && d.TileIndex>=0 && d.DepositIndex>=0 &&
                !string.IsNullOrWhiteSpace(d.ExtractorDefinitionName) && d.AlreadyExtracted!=true)
            .Select(d=>(Site:d,Permit:DepositPermission.Read(s,d)))).ToList();
        bool incomplete=candidates.Any(p=>p.Site.PurchaseChecks==null && p.Site.CanBuyWithMoney==null &&
            p.Site.CanBuyWithInfluence==null && p.Site.CanBuyWithPopulation==null &&
            p.Site.CanAffordMoney==null && p.Site.CanAffordInfluence==null && p.Site.CanAffordPopulation==null);
        bool canBuyout = incomplete || candidates.Any(p=>p.Permit.Any(p.Site));

        if (props["op"] is JsonObject opProp)
        {
            var ops = new List<string>(CanonicalDepositOps.Length);
            if (canInvest) ops.Add("invest");
            if (canBuyout) ops.Add("buyout");
            if (ops.Count > 0)
            {
                SetNarrowedEnum(opProp, ops, $"Live deposit ops: {string.Join("|", ops)}.");
            }
            else
            {
                // MR05 P2-1: Neither Power Investor affinity nor any unextracted buyout candidate is currently available;
                // remove static enums (never emit an empty enum) and mark the tool explicitly unavailable in descriptions.
                opProp.Remove("enum");
                opProp["description"] = "Operation [currently unavailable: no invest affinity and no unextracted deposit candidates].";
                if (props["currency"] is JsonObject currUnavail)
                {
                    currUnavail.Remove("enum");
                    currUnavail["description"] = "Buyout currency [currently unavailable: no unextracted deposit candidates].";
                }
            }
        }

        if (canBuyout && props["currency"] is JsonObject currProp)
        {
            if (!incomplete)
            {
                bool mOk = candidates.Any(p=>p.Permit.Usable(p.Site,"Money"));
                bool iOk = candidates.Any(p=>p.Permit.Usable(p.Site,"Influence"));
                bool pOk = candidates.Any(p=>p.Permit.Usable(p.Site,"Population"));
                var currencies = new List<string>(CanonicalDepositCurrencies.Length);
                if (mOk) currencies.Add("Money");
                if (iOk) currencies.Add("Influence");
                if (pOk) currencies.Add("Population");
                if (currencies.Count > 0)
                    SetNarrowedEnum(currProp, currencies, $"Live buyout currencies: {string.Join("|", currencies)}. Check allowed for the chosen site. A price alone does not grant permission.");
            }
        }
    }

    private static void EnrichResearchQueue(JsonObject props, EmpireCompleteHumanView view)
    {
        if (!(props["op"] is JsonObject opProp) || view?.Technology == null)
            return;
        if (view.Technology.QueueObserved == false || view.Technology.Queue == null)
            return;

        int queueLen = view.Technology.Queue.Count;
        var all = view.Technology.AllTechnologies;
        bool canAdd = all == null || all.Count == 0 || all.Any(t =>
            t != null && t.IsInQueue != true &&
            (string.Equals(t.State, "Available", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(t.State, "LockedByTechnology", StringComparison.OrdinalIgnoreCase)));

        var ops = new List<string>(CanonicalResearchQueueOps.Length);
        if (canAdd)
        {
            ops.Add("add");
            ops.Add("top");
        }
        if (queueLen >= 2)
            ops.Add("move");
        if (queueLen >= 1)
            ops.Add("remove");

        if (ops.Count > 0)
            SetNarrowedEnum(opProp, ops, $"Live research ops: {string.Join("|", ops)}.");
        if (canAdd && ResearchChoices.Read(view) is {} choices &&
            props["tech"] is JsonObject single && props["techs"] is JsonObject batch &&
            batch["items"] is JsonObject member)
        {
            var ids=choices.Available.Concat(choices.Prerequisites).ToArray();
            string hint=choices.Hint(8);
            batch["description"]="Use techs for add. Supply an ordered list of research IDs. "+hint;
            if(ids.Length<=32 && ids.Sum(n=>n.Length)<=850)
            {
                SetNarrowedEnum(single,ids,"One exact ID. See techs for prerequisites.");
                SetNarrowedEnum(member,ids,"One exact ID per item.");
            }
            else single["description"]="Copy one exact research ID. See techs or the research panel.";
        }
    }

    private static void NarrowDiplomacyCurrency(JsonObject props, EmpireCompleteHumanView view)
    {
        if (!(props["currency"] is JsonObject currencyProp))
            return;

        decimal? moneyStock = BalanceReading.Money(view.Economy);
        decimal? infStock = BalanceReading.Influence(view.Economy);
        bool draftHasMoney = false;
        bool draftHasInfluence = false;

        if (view.Diplomacy?.MajorRelations != null)
        {
            foreach (var rel in view.Diplomacy.MajorRelations)
            {
                if (rel == null || rel.OtherEmpireIndex == view.Meta.EmpireIndex || rel.GiftDraft == null)
                    continue;
                if (!DiplomaticViewerRules.KnowsMajor(view.Meta, rel.OtherEmpireIndex))
                    continue;
                if (rel.GiftDraft.Money.HasValue && rel.GiftDraft.Money.Value > 0m)
                    draftHasMoney = true;
                if (rel.GiftDraft.Influence.HasValue && rel.GiftDraft.Influence.Value > 0m)
                    draftHasInfluence = true;
            }
        }

        // Keep any currency with positive stock, unknown stock, OR a non-zero draft (so amount=0 can clear it).
        var currencies = new List<string>(CanonicalGiftCurrencies.Length);
        if (!moneyStock.HasValue || moneyStock.Value > 0m || draftHasMoney)
            currencies.Add("Money");
        if (!infStock.HasValue || infStock.Value > 0m || draftHasInfluence)
            currencies.Add("Influence");

        if (currencies.Count > 0 && currencies.Count < CanonicalGiftCurrencies.Length)
            SetNarrowedEnum(currencyProp, currencies, $"SetGiftAmount currency ({string.Join("|", currencies)}).");
    }

    private static void EnrichGrievance(JsonObject props, EmpireCompleteHumanView view)
    {
        if (!(props["action"] is JsonObject actionProp) || view?.Diplomacy?.Grievances == null)
            return;

        var demandByOffender = new Dictionary<int, int>();
        var renounceByOffender = new Dictionary<int, int>();
        int totalDemand = 0;
        int totalRenounce = 0;

        foreach (var g in view.Diplomacy.Grievances)
        {
            if (g == null)
                continue;
            if (ActionAvailabilityEvaluator.IsGrievanceActionableNow(view, g, out _, out _, GrievanceBatch.Demand))
            {
                totalDemand++;
                demandByOffender[g.OffenderEmpireIndex] = demandByOffender.GetValueOrDefault(g.OffenderEmpireIndex) + 1;
            }
            if (ActionAvailabilityEvaluator.IsGrievanceActionableNow(view, g, out _, out _, GrievanceBatch.Renounce))
            {
                totalRenounce++;
                renounceByOffender[g.OffenderEmpireIndex] = renounceByOffender.GetValueOrDefault(g.OffenderEmpireIndex) + 1;
            }
        }

        bool Listed(KeyValuePair<int, int> entry, string action) => entry.Value >= 2 &&
            (!LiveSocietyReadout.Current(view) || ActionAvailabilityEvaluator.GrievanceChoices(view, entry.Key, action) is { Rows.Count: >= 2 });
        var actions = new List<string>(4);
        if (totalDemand >= 1) actions.Add("demand");
        if (totalRenounce >= 1) actions.Add("renounce");
        if (demandByOffender.Any(x => Listed(x, GrievanceBatch.Demand))) actions.Add("demand_all");
        if (renounceByOffender.Any(x => Listed(x, GrievanceBatch.Renounce))) actions.Add("renounce_all");
        if (actions.Count > 0)
            SetNarrowedEnum(actionProp, actions, "Check by empire and action.");
    }

    private static void EnrichTradeBuy(JsonObject props, EmpireCompleteHumanView view)
    {
        if (view?.Diplomacy == null || HasUnavailableSections(view))
            return;

        var visibleTradeStates = new List<TradePartnerStateDto>();
        if (view.Diplomacy.MajorRelations != null)
        {
            foreach (var rel in view.Diplomacy.MajorRelations)
            {
                if (rel == null || rel.OtherEmpireIndex == view.Meta.EmpireIndex)
                    continue;
                if (!DiplomaticViewerRules.KnowsMajor(view.Meta, rel.OtherEmpireIndex))
                    continue;
                if (rel.ExternalTrade?.Offers != null)
                    visibleTradeStates.Add(rel.ExternalTrade);
            }
        }
        if (view.Diplomacy.KnownMinorFactions != null)
        {
            foreach (var mf in view.Diplomacy.KnownMinorFactions)
            {
                if (mf == null || mf.MinorEmpireIndex < 0)
                    continue;
                if (!DiplomaticViewerRules.KnowsMinor(view, mf.MinorEmpireIndex))
                    continue;
                if (string.Equals(mf.Status, "NotVisible", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (mf.ExternalTrade?.Offers != null)
                    visibleTradeStates.Add(mf.ExternalTrade);
            }
        }

        if (visibleTradeStates.Count == 0)
            return;

        bool canBuy = false;
        bool canReduce = false;
        bool buyLuxury = false;
        bool buyStrategic = false;

        foreach (var partner in visibleTradeStates)
        {
            foreach (var offer in partner.Offers)
            {
                if (offer == null)
                    continue;
                if (offer.PurchasedCount < int.MaxValue && TradeSelection.CanAdjust(offer, offer.PurchasedCount + 1))
                {
                    canBuy = true;
                    if (offer.IsStrategic) buyStrategic = true;
                    else buyLuxury = true;
                }
                if (offer.PurchasedCount > 0 && TradeSelection.CanAdjust(offer, offer.PurchasedCount - 1))
                    canReduce = true;
            }
        }

        if (props["op"] is JsonObject opProp)
        {
            var ops = new List<string>(CanonicalTradeOps.Length);
            if (canBuy) ops.Add("buy");
            if (canReduce) ops.Add("reduce");
            if (ops.Count > 0)
                SetNarrowedEnum(opProp, ops, $"Trade ops across partners, check seller: {string.Join("|", ops)}.");
        }

        if (canBuy && props["category"] is JsonObject catProp)
        {
            var cats = new List<string>(CanonicalTradeCategories.Length);
            if (buyLuxury) cats.Add("Luxury");
            if (buyStrategic) cats.Add("Strategic");
            if (cats.Count > 0)
                SetNarrowedEnum(catProp, cats, $"Categories across partners, check seller: {string.Join("|", cats)}.");
        }
        else if (!canBuy && props["category"] is JsonObject catReduceOnly)
        {
            catReduceOnly["description"] = "Buy category (op=\"buy\" only; currently no buyable offers available).";
        }
    }

    private static void EnrichMapPing(JsonObject props, EmpireCompleteHumanView view)
    {
        if (!(props["op"] is JsonObject opProp) || !MapPingPanel.Available(view))
            return;

        var board = view.Map.MapPings;
        if (board?.Items == null)
            return;

        bool hasOwn = board.Items.Any(x => x != null && x.SourceEmpireIndex == board.ViewerEmpireIndex);
        bool hasReceived = board.Items.Any(x => x != null && x.SourceEmpireIndex != board.ViewerEmpireIndex);
        bool canCreate = board.Contents == null || board.TargetFilters == null ||
                         (board.Contents.Count > 0 && board.TargetFilters.Count > 0);

        var ops = new List<string>(CanonicalMapPingOps.Length);
        if (canCreate) ops.Add("create");
        if (hasOwn) ops.Add("withdraw");
        if (hasReceived) ops.Add("acknowledge");

        if (ops.Count > 0)
            SetNarrowedEnum(opProp, ops, $"Live map_ping ops: {string.Join("|", ops)}.");
        if (canCreate && board.Contents is { Count: > 0 } && props["content"] is JsonObject contentProp)
        {
            var contents = board.Contents.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.Ordinal).ToList();
            if (contents.Count > 0)
                SetNarrowedEnum(contentProp, contents, $"Ping type (create): {string.Join("|", contents)}.");
        }
    }
}
