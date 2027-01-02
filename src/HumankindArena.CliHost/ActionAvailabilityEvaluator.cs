using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>Single source of truth for pre-flight action feasibility and dynamic tool-palette availability.</summary>
public static partial class ActionAvailabilityEvaluator
{
    public static bool SupportsV050(EmpireCompleteHumanView? v)
    {
        string bv = v?.Meta?.BridgeVersion?.Trim() ?? string.Empty;
        return !string.IsNullOrWhiteSpace(bv) && Version.TryParse(bv, out var parsed) && parsed >= new Version(0, 5, 0);
    }

    public static bool SupportsOutpostBuyout(EmpireCompleteHumanView? v)
    {
        if (!SupportsV050(v)) return false;
        string bv = v?.Meta?.BridgeVersion?.Trim() ?? string.Empty;
        return !string.IsNullOrEmpty(bv) && Version.TryParse(bv, out var parsed) && parsed >= new Version(0, 5, 8);
    }

    public static bool SupportsV063(EmpireCompleteHumanView? v) => SupportsBridgeVersion(v, 0, 6, 3);

    public static bool SupportsBridgeVersion(EmpireCompleteHumanView? v, int major, int minor, int build)
    {
        string bv = v?.Meta?.BridgeVersion?.Trim() ?? string.Empty;
        return !string.IsNullOrEmpty(bv) && Version.TryParse(bv, out var parsed) && parsed >= new Version(major, minor, build);
    }

    public static bool HasAnyActionableCityConstruction(SettlementCompleteState city, EmpireCompleteHumanView view)
    {
        if (!city.Status.Equals("City", StringComparison.OrdinalIgnoreCase) || !city.IsAbleToProduce)
            return false;

        var avail = city.AvailableConstructions
            .Where(c => c.IsAvailable && !EnginePanelInspector.IsConstructibleAction(c))
            .ToList();
        if (avail.Count == 0)
            return false;

        if (avail.Any(c => !EnginePanelInspector.RequiresMapHex(c)))
            return true;

        var hexMap = LiveMapDatabase.BuildHexLookup(view);
        var terrSet = new HashSet<int>(city.AttachedTerritoryIndices);
        if (city.MainTerritoryIndex >= 0) terrSet.Add(city.MainTerritoryIndex);
        var ownedTerrs = view.Map.ExploredTerritories.Where(t => terrSet.Contains(t.TerritoryIndex)).ToList();
        var revealedForPlacement = LiveMapDatabase.BuildAppearedResourceSet(view);

        foreach (var posItem in avail.Where(EnginePanelInspector.RequiresMapHex))
        {
            if (LiveMapDatabase.ResolvePureEngineValidPlacementOptions(city, posItem, ownedTerrs, hexMap, view.Meta.WorldWidth, revealedForPlacement).Count > 0)
                return true;
        }
        return false;
    }

    public static bool HasAnyResearchableTechnology(EmpireCompleteHumanView view) =>
        (view.EraAndCulture.CurrentEraIndex >= 1 || LiveSocietyReadout.Current(view)) &&
        view.Technology.AllTechnologies.Any(t => string.Equals(t.State, "Available", StringComparison.OrdinalIgnoreCase) && t.IsInQueue!=true);

    public static (bool IsAvailable, string Reason) EvaluateToolAvailability(string toolName, EmpireCompleteHumanView v) =>
        EvaluateToolAvailabilityCore(toolName, v, unclippedReasons: false);

    public static (bool IsAvailable, string Reason) EvaluateToolAvailabilityForPolicy(
        string toolName,
        EmpireCompleteHumanView v,
        PromptBudgetPolicy? policy) =>
        EvaluateToolAvailabilityCore(toolName, v, unclippedReasons: policy != null && policy.IsHighCapacity);

    private static (bool IsAvailable, string Reason) EvaluateToolAvailabilityCore(
        string toolName,
        EmpireCompleteHumanView v,
        bool unclippedReasons)
    {
        if (v?.Meta == null || v.Military == null)
            return (false, "ViewUnavailable");
        if (string.IsNullOrWhiteSpace(toolName))
            return (false, "UnregisteredDynamicTool");
        if (toolName.Equals("army_cursor_preview", StringComparison.OrdinalIgnoreCase) ||
            toolName.Equals("army_cursor_order", StringComparison.OrdinalIgnoreCase))
            return SupportsBridgeVersion(v,0,6,17) &&
                v.Military.OwnArmies.Any(a=>FormationRoster.Select(v,false,a.ArmyGuid)!=null)
                ? (true,"HasPlayerFormation") : (false,"NoCurrentArmyRoster");
        // An available tool means the player can select an actor. The native
        // route, transfer or engagement validator decides the proposed operation.
        if (SupportsBridgeVersion(v,0,6,17) && toolName.ToLowerInvariant() is
            "move_army" or "army_transfer" or "auto_explore" or "attack")
        {
            bool transfer=toolName.Equals("army_transfer",StringComparison.OrdinalIgnoreCase);
            bool attack=toolName.Equals("attack",StringComparison.OrdinalIgnoreCase);
            if (attack && !v.Map.ExploredHexTiles.Any(h=>h.VisibilityState=="LiveVisible" &&
                (h.VisibleArmyGuid!=0 && v.Military.VisibleForeignArmies.Any(x=>x.TileIndex==h.TileIndex &&
                    x.ArmyGuid==h.VisibleArmyGuid && x.OwnerEmpireIndex!=v.Meta.EmpireIndex) ||
                 !string.IsNullOrWhiteSpace(h.DistrictName) && v.Map.ExploredTerritories.Any(t=>
                    t.TerritoryIndex==h.TerritoryIndex && t.OwnerEmpireIndex>=0 && t.OwnerEmpireIndex!=v.Meta.EmpireIndex))))
                return (false,"NoVisibleTarget");
            bool choice=v.Military.OwnArmies.Any(a=>a.ArmyGuid!=0 && a.OwnerEmpireIndex==v.Meta.EmpireIndex &&
                a.IsLocked!=true && (!transfer || a.Units?.Any(u=>u!=null && u.UnitGuid>0)==true));
            return choice ? (true,"OwnArmySelection") : (false,"NoOwnArmySelection");
        }
        switch (toolName.ToLowerInvariant())
        {
            case "advance_era":
            {
                // Batch 3 (P1) B1 triad: once a next-Era culture has been ADOPTED with
                // advance_era(defer=true) it stays chosen-but-UNCONFIRMED. The engine skips an
                // unconfirmed era transition at Turn End (TurnEndPass_ChangeFactionIfNecessary requires
                // isNextFactionConfirmed), so the pending choice must be resolved in the same turn via
                // culture_transition(op="confirm"|"cancel") before advance_era is useful again.
                // Old Bridge (< 0.6.3) keeps the pre-Batch-3 truth table verbatim (defer does not exist).
                if (SupportsV063(v) && HasPendingUnconfirmedCultureChoice(v))
                {
                    return (false, "PendingCultureConfirmation(resolve via culture_transition op=confirm|cancel"
                                    + FormatCultureChoiceNameSuffix(v) + ")");
                }
                if (v.EraAndCulture.MissingChoiceDetails())
                    return (false, "PendingChoiceDetailsUnavailable");
                if (v.EraAndCulture.IsNextEraUnlocked==null && !v.EraAndCulture.NextEraCultureOptions.Any(x=>x.IsAvailable))
                    return (false, "NextEraAvailabilityUnknown");
                if (v.EraAndCulture.IsNextEraUnlocked==false)
                    return (false, $"NextEraLocked(Stars={HumankindArena.CliHost.EraDisplay.StarProgress(v.EraAndCulture.EraStarsEarned,v.EraAndCulture.EraStarsRequired)})");
                if (v.EraAndCulture.HasChosenNextFaction || v.EraAndCulture.NextFactionChoice?.IsConfirmed == true)
                    return (false, "NextEraAlreadyConfirmed(takes effect at turn end; cannot be cancelled)");
                if (v.EraAndCulture.HasNextFactionCatalog == false)
                    return (false, "NextEraCultureOptionsUnknown");
                if ((v.EraAndCulture.HasNextFactionCatalog == true || v.EraAndCulture.NextEraCultureOptions.Count > 0)
                    && !v.EraAndCulture.NextEraCultureOptions.Any(c => c.IsAvailable && !string.IsNullOrWhiteSpace(c.FactionName)))
                    return (false, "NoAvailableNextEraCulture");
                return (true, "Ready");
            }

            case "culture_transition":
                // Batch 3 (P1): confirm / cancel a PENDING next-Era culture choice. Mounted only while a
                // choice is chosen-but-unconfirmed; op legality hints come from NextFactionChoiceDto
                // (CanConfirm / CanCancel), which mirror the engine validators and human UI buttons.
                return EvaluateCultureTransitionAvailability(v);

            case "change_unit_spawn_position":
                // Batch 3 (P1): move one own City's persistent UnitSpawnType spawn point through
                // OrderChangeUnitSpawnPosition. Mounted only when at least one own City exposes a
                // READY (CanSelectNow) spawn slot AND a READY alternative pin that is not already
                // selected — exact human-UI parity (only FailureFlag==0 pins are clickable).
                return EvaluateChangeUnitSpawnPositionAvailability(v);

            case "resolve_event":
            {
                bool current=SupportsBridgeVersion(v,0,6,19);
                bool hasNarrative = v.EventsAndNotifications.PendingNarrativeEvents?.Any(n=>current
                    ? PlayerEventReadings.CanNarrative(v,n.EventGuid)
                    : n.EventGuid!=0 && n.Choices?.Any(c=>c.IsAvailable)==true)==true;
                bool hasOsmosis = v.CultureAndCivics.ActiveOsmosisEvents?.Any(os=>current
                    ? PlayerEventReadings.CanOsmosis(v,os)
                    : IsActionableOsmosis(os,v.Meta.EmpireIndex,LiveSocietyReadout.Current(v)))==true;
                if(hasNarrative || hasOsmosis)return (true, "PendingEvent");
                if(PlayerEventReadings.Narrative(v)==false || PlayerEventReadings.Osmosis(v)==false)
                    return (false,"EventListIncomplete");
                if (current && (v.EventsAndNotifications.PendingNarrativeEvents?.Count>0 ||
                    v.CultureAndCivics.ActiveOsmosisEvents?.Any(os=>os.IsChoice==true)==true))
                    return (false,"NoVerifiedEventResponse");
                return (false, "NoPendingEvents");
            }

            case "claim_wonder":
            {
                var claimableWonders = v.WondersAndProjects.ArtificialWonders.Where(w => w.CanClaimNow).ToList();
                int claimableTotal = V065RenderFacts.ResolveTotalCount(
                    v.WondersAndProjects.ClaimableWondersTotalCount, claimableWonders.Count);
                // Native claim flags are independent of possible future construction sites.
                if (SupportsBridgeVersion(v,0,6,17))
                    return claimableTotal > 0 ? (true,"Ready") : (false,"NoClaimableWonderNow");
                // v0.6.7 (C-M6b) + v0.6.8 (V67-M5): prune on all-0-site ONLY when no extra claimable wonder
                // was capped outside the rendered list (`claimableTotal <= claimableWonders.Count`), and enforce
                // the Influence threshold BEFORE returning ClaimableWonderOutsideRenderedList.
                var knownPlacement = claimableWonders.Where(w => w.ValidPlacementSitesKnown==true).ToList();
                bool allRenderedZeroSite = knownPlacement.Count == claimableWonders.Count && claimableWonders.Count > 0 &&
                                           claimableWonders.All(w => w.ValidPlacementSiteCount <= 0);
                if (claimableTotal <= claimableWonders.Count && allRenderedZeroSite)
                    return (false, $"NoClaimableWonderWithValidPlacementSite(ValidPlacementSiteCount=0, Wonder={claimableWonders[0].DefinitionName})");
                if (claimableWonders.Count == 0 && claimableTotal <= 0)
                    return (false, "NoClaimableWonderNow");
                if (EnginePanelInspector.ClaimThreshold(v.WondersAndProjects) is decimal required &&
                    BalanceReading.Influence(v.Economy) is decimal available && available < required)
                    return (false, $"InsufficientInfluence({available:0.###}<{required:0.###})");
                if (claimableWonders.Count == 0 || allRenderedZeroSite)
                {
                    return (true, $"ClaimableWonderOutsideRenderedList(ClaimableNow={claimableTotal}, PlacementPreCheck=UNKNOWN; see view_panel(tab=\"wonders\"))");
                }
                return (true, "Ready");
            }

            case "use_affinity":
            {
                if (!LiveSocietyReadout.Current(v) && v.EraAndCulture.CurrentEraIndex < 1)
                    return (false, "NeolithicNoActiveAffinity");
                if(v.EraAndCulture.AffinityTargets is {} menu)
                {
                    if(!AffinityChoices.Scoped(v))return (false,"AffinityTargetsUnavailable");
                    if(menu.Targets.Any(q=>CityModeCard.Ready(menu.Ability,q)))return (true,"EngineAffinityTarget");
                    if(menu.Targets.Count==0)return (false,"NoTargetForCurrentAffinity");
                    if(menu.Targets.All(q=>q.ToggledOn!=true && q.CooldownTurns>0))
                        return (false,$"AffinityOnCooldown({menu.Targets.Min(q=>q.CooldownTurns)}t)");
                    var affinityReasons = menu.Targets.Select(q=>
                        q.ToggledOn==true && q.MinActiveLockTurns>0?"minimum active time":
                        q.FailureFlags is {Length:>0} flag && flag!="None"?flag:
                        CityModeCard.Unknown(menu.Ability,q)?"CityModeUnverified":
                        q.CityOrderValid==false?"native city order unavailable":"unverified").Distinct();
                    return (false,"NoCurrentAffinityTarget("+string.Join(", ",unclippedReasons?affinityReasons:affinityReasons.Take(3))+")");
                }
                if (LiveSocietyReadout.Current(v))
                {
                    if (!string.Equals(v.EraAndCulture.AffinityOrientation,"Merchant",StringComparison.OrdinalIgnoreCase))
                        return (false,"AffinityTargetsUnavailable");
                    return HasActionableMerchantPowerInvestorDeposit(v)
                        ? (true,"MerchantPowerInvestorDepositReady") : (false,"NoCurrentInvestmentTarget");
                }
                var aff = v.EraAndCulture.AffinityStatus;
                if (aff != null && aff.Count > 0)
                {
                    bool isToggledOn = aff.TryGetValue("IsToggledOn", out string? togVal) &&
                                       string.Equals(togVal, "True", StringComparison.OrdinalIgnoreCase);
                    if (isToggledOn)
                    {
                        int minLock = aff.TryGetValue("MinActiveLockTurns", out string? mlStr) && int.TryParse(mlStr, out int ml) ? ml : 0;
                        int actRem = aff.TryGetValue("ActiveTurnsRemaining", out string? arStr) && int.TryParse(arStr, out int ar) ? ar : 0;
                        if (minLock > 0)
                        {
                            string expTag = actRem > 0 ? $", auto-expires Turn {v.Meta.Turn + actRem}" : string.Empty;
                            return (false, $"AffinityModeActiveLocked(Active={actRem}t{expTag}, MinLock={minLock}t)");
                        }
                        // While IsToggledOn=True and MinActiveLockTurns==0, the cooldown clock is not a blocker.
                        // The active City is legally Ready to toggle OFF early (CityEligibility shows "<activeCity>:Ready"); do NOT prune on CooldownTurns!
                    }
                    else if (aff.TryGetValue("CooldownTurns", out string? cdStr) && int.TryParse(cdStr, out int cdTurns) && cdTurns > 0)
                    {
                        return (false, $"AffinityOnCooldown({cdTurns}t)");
                    }
                    if (aff.TryGetValue("CityEligibility", out string? eligStr) && !string.IsNullOrWhiteSpace(eligStr))
                    {
                        var tokens = eligStr.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        if (tokens.Length > 0 && !tokens.Any(tok => tok.EndsWith(":Ready", StringComparison.OrdinalIgnoreCase) || tok.EndsWith(":None", StringComparison.OrdinalIgnoreCase)))
                            return (false, $"NoEligibleAffinityCityTarget({V065RenderFacts.HumanizeAffinityCityEligibility(eligStr, v, compact: true)})");
                    }
                    if (aff.TryGetValue("FailureFlags", out string? flags) &&
                        !string.IsNullOrWhiteSpace(flags) &&
                        !flags.Equals("None", StringComparison.OrdinalIgnoreCase) &&
                        !flags.Contains("NoCitySelected", StringComparison.OrdinalIgnoreCase) &&
                        !flags.Contains("NoArmySelected", StringComparison.OrdinalIgnoreCase))
                    {
                        return (false, $"AffinityBlocked({V065RenderFacts.HumanizeAffinityFailureFlags(flags, v, compact: true)})");
                    }
                }
                if (string.Equals(v.EraAndCulture.AffinityOrientation, "Merchant", StringComparison.OrdinalIgnoreCase))
                {
                    if (HasActionableMerchantPowerInvestorDeposit(v))
                        return (true, "MerchantPowerInvestorDepositReady");
                    if (HasUnaddressableRevealedMerchantDepositsDueToBridgeV063(v))
                        return (false, "BridgeV063DepositIndexUnavailable(PowerInvestorRequiresDepositIndex_UseCityQueueOrBuyout)");
                    return (false, "NoRevealedEligibleDepositForPowerInvestor");
                }
                // v0.6.5 (P1-7 / ACT-01): target-legality echo for the direct-target abilities so the panel
                // and prompt can show WHICH targets are legal (own territory / adjacency / sphere / budget).
                // Only applied when the map/army data is present (legacy/archived views stay fail-open).
                if (string.Equals(v.EraAndCulture.AffinityOrientation, "Aesthete", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(v.EraAndCulture.AffinityOrientation, "Cultural", StringComparison.OrdinalIgnoreCase))
                {
                    if (v.Map?.ExploredTerritories != null && v.Map.ExploredTerritories.Count > 0 &&
                        !v.Map.ExploredTerritories.Any(t => t.OwnerEmpireIndex == v.Meta.EmpireIndex))
                        return (false, "NoEligibleAffinityTerritoryTarget(CulturalBlitz target must be YOUR OWN claimed territory)");
                }
                else if (string.Equals(v.EraAndCulture.AffinityOrientation, "Expansionist", StringComparison.OrdinalIgnoreCase))
                {
                    // v0.6.7 (C-M7): an annex needs a qualifying unlocked land army. The old
                    // `OwnArmies.Count > 0 &&` guard made the check a no-op for a 0-army empire (tool stayed
                    // mounted -> guaranteed affinity failure); with no qualifying army the tool is blocked.
                    if (!v.Military.OwnArmies.Any(a => a.IsLocked == false && a.CombatStrength > 0f && !a.IsOnWater))
                        return (false, "NoEligibleAffinityArmyTarget(annex needs an unlocked land army on the target territory)");
                }
                return (true, "Era1Plus");
            }

            case "city_queue":
                if (SupportsBridgeVersion(v,0,6,17) && v.Settlements.Any(s=>s.SettlementGuid>0 && s.ConstructionQueue.Count>0))
                    return (true,"OwnQueuePresent");
                return v.Settlements.Any(s => s.IsAbleToProduce)
                    ? (true, "HasProducingCity")
                    : (false, "NoProducingCities");

            case "city_buyout":
            {
                if (SupportsBridgeVersion(v,0,6,17))
                {
                    // Keep every actual selection available. Money and current production are
                    // independent of a possible influence, population or direct site purchase.
                    bool option=v.Settlements.Any(s=>s.SettlementGuid!=0 &&
                        (s.ConstructionQueue.Any(q=>q.QueueIndex==0 && q.ConstructionId!=0) ||
                         s.AvailableConstructions.Any(row=>!string.IsNullOrWhiteSpace(row.DefinitionName) &&
                             (CatalogQuote.Currency(row,"Money")==true || CatalogQuote.Currency(row,"Influence")==true || CatalogQuote.Currency(row,"Population")==true)) ||
                         s.DepositDevelopmentOptions.Any(p=>!string.IsNullOrWhiteSpace(p.ExtractorDefinitionName))));
                    return option?(true,"OwnPurchaseOptions"):(false,"NoListedConstruction");
                }
                foreach (var city in v.Settlements)
                {
                    if (!city.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
                        continue;
                    foreach (var q in city.ConstructionQueue)
                    {
                        if (q.QueueIndex!=0)continue;
                        bool canMoney = q.Presentation?.MoneyAffordable!=false && BuyoutLedger.HasMoneyPrice(q, v) && BuyoutLedger.HasMoney(BalanceReading.Money(v.Economy), BuyoutLedger.MoneyAmount(q));
                        bool canPop=BuyoutLedger.CanUsePopulation(q,CityReadings.Population(city)) && BuyoutLedger.PopulationBlockCode(v)=="";
                        bool canInf=q.Presentation is { InfluenceAffordable:true } && BuyoutLedger.HasInfluencePrice(q) &&
                            BuyoutLedger.HasMoney(BalanceReading.Influence(v.Economy),BuyoutLedger.InfluenceAmount(q));
                        if (!BuyoutLedger.Paused(q) && (canMoney || canPop || canInf))
                            return (true, "CanAffordQueuedBuyout");
                    }
                    foreach (var ac in city.AvailableConstructions)
                    {
                        if (!ac.IsAvailable) continue;
                        if (CatalogBuyoutInputs.IsSharedParticipation(ac)) continue;
                        if (CatalogQuote.CanPay(v.Economy, ac))
                            return (true, "CanQueueAndBuyoutWithMoney");
                    }
                }
                return (false, "NoAffordableQueuedOrAvailableCityBuyout");
            }

            case "city_workers":
            {
                var cities = v.Settlements?.Where(s => s != null && s.SettlementGuid != 0)
                    .GroupBy(s => s.SettlementGuid).Where(g => g.Count() == 1).Select(g => g.Single())
                    .Where(c => c.Status == "City").ToList();
                if (cities == null || cities.Count == 0) return (false, "NoWorkplaceSlots");
                bool anyUnknown = false;
                foreach (var c in cities)
                {
                    var wf = c.Workplaces;
                    if (c.UiInputs is { } ui && (ui.AssignedPopulation < 0 ||
                        wf?.Count == 4 && CityReadings.Workforce(wf) is { } totals && totals.Assigned != ui.AssignedPopulation))
                        continue;
                    if (wf == null || wf.Count != 4 || wf.Any(w => w == null || w.AssignedPopulation is not float a || !float.IsFinite(a) || a < 0f || w.MaxSlots is not float m || !float.IsFinite(m) || m < 0f))
                    {
                        // Keep a partial city selectable only on its own observed capacity.
                        if (wf?.Any(w => w?.MaxSlots is float slots && float.IsFinite(slots) && slots > 0f) == true)
                            return (true, "HasWorkplaceSlots");
                        anyUnknown = true;
                        continue;
                    }
                    bool cap = OccupationReading.Captured(c);
                    if (wf.Any(src => src.AssignedPopulation!.Value >= 1f && wf.Any(dst =>
                        !string.Equals(dst.WorkplaceType, src.WorkplaceType, StringComparison.OrdinalIgnoreCase) &&
                        !(cap && (string.Equals(dst.WorkplaceType, "Industry", StringComparison.OrdinalIgnoreCase) || string.Equals(dst.WorkplaceType, "Science", StringComparison.OrdinalIgnoreCase))) &&
                        dst.MaxSlots!.Value - dst.AssignedPopulation!.Value >= 1f)))
                        return (true, "HasWorkplaceSlots");
                }
                return anyUnknown
                    ? (false, "NoWorkplaceSlots")
                    : (false, "NoValidSameCityWorkerTransfer");
            }

            case "found_outpost":
            {
                if (SupportsBridgeVersion(v,0,6,19))
                    return v.Military.OwnArmies.Any(a=>a!=null && a.ArmyGuid!=0 &&
                        FieldIdentity.Army(v,a.ArmyGuid)==a && a.TileIndex>=0 && a.IsLocked!=true)
                        ? (true,"SelectArmyAndVisibleSite") : (false,"NoUnlockedArmies");
                var unlockedArmies = v.Military.OwnArmies.Where(a => a.IsLocked == false).ToList();
                if (unlockedArmies.Count == 0)
                    return (false, "NoUnlockedArmies");

                var knownLandIds=MapIdentity.ExploredLand(v).Where(MapIdentity.Unclaimed)
                    .Select(t=>t.TerritoryIndex).ToHashSet();
                if (knownLandIds.Count==0)
                    return (false,"NoExploredUnclaimedLandTerritory");

                bool anyArmyCanAct = unlockedArmies.Any(a =>
                    (!a.IsOnWater && knownLandIds.Contains(a.TerritoryIndex)) ||
                    a.Units?.Any(u => u != null && u.MovementRatio > 0f) == true);
                return anyArmyCanAct
                    ? (true, "Ready")
                    : (false, "AllUnlockedArmiesOutOfMovementAndNotInUnclaimedTerritory");
            }

            case "upgrade_outpost":
            {
                bool ready = v.Settlements.Any(s=>ExpansionQuote.CanEvolve(v,s));
                return ready
                    ? (true, "Ready")
                    : (false, "NoAffordableEvolvableOutpost");
            }

            case "attach_outpost":
            {
                if (!v.Economy.CanAttachCamps)
                    return (false, "AttachCampsNotUnlocked");
                var cities = v.Settlements.Where(s => s.Status.Equals("City", StringComparison.OrdinalIgnoreCase)).ToList();
                var camps = v.Settlements.Where(s => s.Status.Equals("Camp", StringComparison.OrdinalIgnoreCase)).ToList();
                if (cities.Count == 0 || camps.Count == 0)
                    return (false, "RequiresBothCityAndCompletedOutpost");

                bool anyAttachInfo = cities.Any(c => c.AttachableTerritories.Count > 0);
                if (anyAttachInfo)
                {
                    var options=cities.SelectMany(c => c.AttachableTerritories);
                    if (options.Any(a=>ExpansionQuote.CanAttach(v,a)))return (true,"Ready");
                    return (false,options.Any(a=>ExpansionQuote.AttachmentUnknown(v,a))
                        ? "AttachmentUnknown" : "NoAffordableAdjacentAttachableOutpost");
                }
                return ExpansionQuote.Current(v)?(false,"NoAdjacentAttachableOutpost"):(true,"LegacyOutpostView");
            }

            case "detach_territory":
                if (ExpansionQuote.Current(v))
                {
                    var options=v.Settlements.Where(s=>s.Status=="City").SelectMany(s=>s.DetachOptions);
                    if (options.Any(x=>x.CanDetachNow==true))return (true,"Ready");
                    return (false,options.Any(x=>x.CanDetachNow==null)?"DetachmentUnknown":"NoDetachableTerritory");
                }
                return v.Settlements.Any(s =>
                        s.Status.Equals("City", StringComparison.OrdinalIgnoreCase) &&
                        (s.ActiveSiege == null || EnginePanelInspector.IsBridgeV063ZombieSiege(s.ActiveSiege, v)) &&
                        s.AttachedTerritoryIndices.Count > 1)
                    ? (true, "HasMultiTerritoryCity")
                    : (false, "NoMultiTerritoryUnbesiegedCity");

            case "develop_deposit":
            {
                if (SupportsBridgeVersion(v,0,6,17))
                {
                    if (HasActionableMerchantPowerInvestorDeposit(v))return (true,"MerchantPowerInvestorDepositReady");
                    if (!string.IsNullOrWhiteSpace(v.EraAndCulture?.AffinityOrientation) && !IsMerchantAffinity(v) &&
                        v.Settlements is {Count:>0} && v.Settlements.All(s=>DirectDepositAvailable(v,s)==false))
                        return (false,"NoCurrentDirectDepositPurchase");
                    bool selectable=v.Settlements.Any(s=>s.SettlementGuid>0 && s.DepositDevelopmentOptions.Any(d=>
                        d.TileIndex>=0 && d.DepositIndex>=0 && !string.IsNullOrWhiteSpace(d.ExtractorDefinitionName)));
                    return selectable?(true,"VisiblePurchaseSites"):(false,"NoRevealedPurchaseSiteOrInvestorChoice");
                }
                bool isMerchant = string.Equals(v.EraAndCulture.AffinityOrientation, "Merchant", StringComparison.OrdinalIgnoreCase);
                if (isMerchant)
                {
                    var aff = v.EraAndCulture.AffinityStatus;
                    if (aff != null && aff.Count > 0)
                    {
                        if (aff.TryGetValue("CooldownTurns", out string? cdStr) && int.TryParse(cdStr, out int cdTurns) && cdTurns > 0)
                            return (false, $"AffinityOnCooldown({cdTurns}t)");
                        if (aff.TryGetValue("FailureFlags", out string? flags) &&
                            !string.IsNullOrWhiteSpace(flags) &&
                            !flags.Equals("None", StringComparison.OrdinalIgnoreCase))
                        {
                            return (false, $"AffinityBlocked({flags})");
                        }
                    }
                    // Batch 2 (P0-B): DTO-driven positive signal (own camps/cities, engine-probed rows).
                    // Only used to PROVE availability; the legacy expanded scan below still covers foreign
                    // /allied deposits that the own-settlement deposit diagnostics never carry.
                    var merchantDiag = EvaluateDepositDevelopmentDiagnostics(v, forMerchant: true);
                    if (merchantDiag.AnyDiagnostics && merchantDiag.AnyReady)
                        return (true, merchantDiag.ReadyReason);
                    if (HasActionableMerchantPowerInvestorDeposit(v))
                        return (true, "MerchantPowerInvestorDepositReady");
                    if (SupportsBridgeVersion(v,0,6,16) && merchantDiag.AnyDiagnostics)
                        return (false, "NoCurrentInvestorQuote");
                    if (HasUnaddressableRevealedMerchantDepositsDueToBridgeV063(v))
                        return (false, "BridgeV063DepositIndexUnavailable(PowerInvestorRequiresDepositIndex_UseCityQueueOrBuyout)");
                    return (false, "NoRevealedEligibleDepositForPowerInvestor");
                }

                // Non-Merchant: completed Outposts ('Camp') purchase Extractors via OrderBuyoutAvailableConstruction (CurrencyTypes.Influence),
                // exposed starting Bridge v0.5.8 (OrderResourceDepositInvestment is Merchant Power Investor only).
                if (!SupportsOutpostBuyout(v))
                    return (false, "OutpostInfluenceBuyoutRequiresBridgeV058_NonMerchant");

                // Batch 2 (P0-B): when the Bridge emits authoritative per-deposit diagnostics for own
                // Camps/Cities (engine ExtractorDefinitionName / tech unlock / instant+buyout Influence cost /
                // placement failure flags), they are the truth: never guess an extractor or assume the
                // legacy snapshot scan is complete. Empty list (old Bridge / archive) falls back below.
                var depositDiag = EvaluateDepositDevelopmentDiagnostics(v, forMerchant: false);
                if (depositDiag.AnyDiagnostics)
                {
                    return depositDiag.AnyReady
                        ? (true, depositDiag.ReadyReason)
                        : (false, depositDiag.BlockedReason);
                }

                var eligibleOwnSettlements = v.Settlements
                    .Where(s => s.Status.Equals("Camp", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (eligibleOwnSettlements.Count == 0)
                    return (false, "NoCompletedCampOutposts");
                decimal? campInfBalance = BalanceReading.Influence(v.Economy);
                if (campInfBalance.HasValue && campInfBalance.Value <= 0m &&
                    eligibleOwnSettlements.All(c => c.AvailableConstructions == null || c.AvailableConstructions.Count == 0))
                    return (false, "InsufficientInfluence");

                var appeared = LiveMapDatabase.BuildAppearedResourceSet(v);
                var unlockedResIds = v.Economy.Resources
                    .Where(r => r.IsExtractionUnlocked==true && r.HaveGodAccess!=true)
                    .Select(r => OfficialEnglishLocalization.NormalizeInternalResourceId(r.Name))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                var campByTerr = new Dictionary<int, SettlementCompleteState>();
                foreach (var s in eligibleOwnSettlements)
                {
                    if (s.MainTerritoryIndex >= 0) campByTerr[s.MainTerritoryIndex] = s;
                }

                var builtExtTiles = v.Settlements.SelectMany(o => o.Districts)
                    .Where(d => string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase))
                    .Select(d => d.TileIndex)
                    .ToHashSet();

                bool hasActionableDep = v.Map.ExploredTerritories
                    .Where(t => campByTerr.ContainsKey(t.TerritoryIndex))
                    .SelectMany(t => LiveMapDatabase.CollectRevealedTerritoryDeposits(v, t, appeared))
                    .Any(d =>
                    {
                        if (!LiveMapDatabase.UnextractedDeposit(v, d, builtExtTiles.Contains(d.TileIndex))) return false;
                        if (!LiveMapDatabase.IsResourceRevealed(d.ResourceName, appeared)) return false;
                        string norm = OfficialEnglishLocalization.NormalizeInternalResourceId(d.ResourceName);
                        if (v.Economy.Resources.Count > 0 && !unlockedResIds.Contains(norm)) return false;
                        var camp = campByTerr[d.TerritoryIndex];
                        string cleanNorm = norm.StartsWith("Resource_", StringComparison.OrdinalIgnoreCase) ? norm["Resource_".Length..] : norm;
                        string reqDef = cleanNorm.StartsWith("Strategic", StringComparison.OrdinalIgnoreCase)
                            ? $"Extension_Base_{cleanNorm}"
                            : "Extension_Base_Luxury";
                        var campAc = camp.AvailableConstructions?.FirstOrDefault(ac =>
                            ac.IsAvailable && ac.DefinitionName.Equals(reqDef, StringComparison.OrdinalIgnoreCase));
                        if (camp.AvailableConstructions != null && camp.AvailableConstructions.Count > 0)
                        {
                            if (campAc == null) return false;
                            if (CatalogBuyoutRules.EvaluateChannelEligible(campAc, "Influence") == false) return false;
                            decimal? campInfCost = ConstructionDuration.ObservedAmount(campAc.BuyoutInfluenceExact, campAc.BuyoutWithInfluenceCost);
                            if (campInfCost > 0m && campInfBalance.HasValue && campInfBalance.Value < campInfCost.Value)
                                return false;
                        }
                        return true;
                    });

                return hasActionableDep
                    ? (true, "HasAffordableUnextractedUnlockedOutpostDeposit")
                    : (false, "NoAffordableUnextractedUnlockedDepositInCompletedCamps");
            }

            case "research_queue":
            {
                if (v.EraAndCulture.CurrentEraIndex < 1 &&
                    (v.Technology.Queue == null || v.Technology.Queue.Count == 0) &&
                    (v.Technology.AllTechnologies == null || !v.Technology.AllTechnologies.Any(t =>
                        t.State != null && t.State.Equals("Available", StringComparison.OrdinalIgnoreCase))))
                    return (false, "NeolithicNoTechTree");
                // Batch 2 (P0-B): tech Prerequisites/State are now engine-exact (TechnologyStates).
                // Hide the tool only when there is provably nothing to do: empty queue AND no Available tech.
                var allTechs = v.Technology.AllTechnologies;
                if (allTechs != null && allTechs.Count > 0)
                {
                    bool hasQueued = v.Technology.Queue is { Count: > 0 };
                    bool hasAvailable = allTechs.Any(t =>
                        t.State != null && t.State.Equals("Available", StringComparison.OrdinalIgnoreCase) && t.IsInQueue!=true);
                    if (!hasQueued && !hasAvailable && SupportsBridgeVersion(v,0,6,17) &&
                        allTechs.Any(t=>t.State=="LockedByTechnology" && t.IsInQueue!=true))
                        return (true,"NativePrerequisiteQueue");
                    if (!hasQueued && !hasAvailable)
                    {
                        var prereqLocked = allTechs.FirstOrDefault(t =>
                            (t.State != null && t.State.Equals("LockedByTechnology", StringComparison.OrdinalIgnoreCase)) || t.IsPrerequisiteLocked);
                        if (prereqLocked != null)
                        {
                            var missing = prereqLocked.UnsatisfiedPrerequisites.Count > 0
                                ? prereqLocked.UnsatisfiedPrerequisites
                                : prereqLocked.Prerequisites;
                            string req = missing.Count > 0 ? string.Join(",", unclippedReasons ? missing : missing.Take(2)) : "unknown";
                            return (false, $"NoResearchableTechnologyNow(LockedByTechnology: {prereqLocked.DefinitionName} requires [{req}])");
                        }
                        var eraLocked = allTechs.FirstOrDefault(t =>
                            (t.State != null && t.State.Equals("LockedByEra", StringComparison.OrdinalIgnoreCase)) || t.IsEraLocked);
                        return (false, eraLocked != null
                            ? $"NoResearchableTechnologyNow(AllRemainingLockedByEra(Era={eraLocked.EraIndex}))"
                            : "NoResearchableTechnologyNow");
                    }
                }
                return (true, "Era1Plus");
            }

            case "enact_civic":
            {
                bool live=LiveSocietyReadout.Current(v);
                if (!v.CultureAndCivics.Civics.Any(c => c.CanEnactNow && (!live || c.Choices.Count>0)))
                    return (false, "NoEnactableCivic");
                if (v.CultureAndCivics.CanAffordEnactCivic==false)
                {
                    if (BalanceReading.Influence(v.Economy) is decimal available && LiveSocietyReadout.Cost(v.CultureAndCivics) is decimal cost && available<cost)
                        return (false,FormattableString.Invariant($"InsufficientInfluence({available:G29}<{cost:G29})"));
                    return (false, "CivicUnaffordable(CanAffordEnactCivic=False)");
                }
                return (true,v.CultureAndCivics.CanAffordEnactCivic==true?"Ready":"CivicAffordabilityUnknown");
            }

            case "repeal_civic":
            {
                var cc=v.CultureAndCivics;
                bool live=LiveSocietyReadout.Current(v);
                var candidates=cc.Civics.Where(c=>!string.IsNullOrWhiteSpace(c.ActiveChoiceName) &&
                    !IsIrreversibleCivic(c,v) && (live ? c.CancelFailureFlags is null or "None" :
                        GetEnactedDependentChildCivics(c,cc.Civics).Count==0)).ToList();
                if (cc.CanAffordCancelCivic==false || candidates.Count==0)
                    return (false,"NoRepealableEnactedCivicOrCannotAffordRepeal");
                if (cc.CanAffordCancelCivic!=true) return (true,"CivicAffordabilityUnknown");
                return (true,live && !candidates.Any(c=>c.CancelFailureFlags=="None") ? "CivicCancellationUnknown" : "Ready");
            }

            case "pick_tenet":
            {
                if (!LiveSocietyReadout.Current(v) && v.EraAndCulture.CurrentEraIndex < 1)
                    return (false, "NeolithicNoReligion");
                var irrelLock = GetIrreligionLockState(v);
                if (irrelLock.IsLocked)
                    return (false, $"ReligionLockedByIrreligion({irrelLock.ChoiceLabel})");
                // v0.6.7 (C-H3): the old global "any unclaimed tenet anywhere" pre-check was tier-agnostic and
                // hid pick_tenet even when the NEXT engine tier was fully open. Tier-aware checks live below.
                if (v.Religion.StateReligionIndex < 0)
                {
                    if (!v.Religion.CanCreateFirstReligion.HasValue && LiveSocietyReadout.Current(v))return (false,"FoundingEligibilityUnknown");
                    if (!CanFoundPantheon(v))
                        return (false, $"FirstReligionUnavailable(TotalPop={FoundingPopulation(v.Religion, EnginePanelInspector.ResolveNativeTotalPopulation(v), v)})");

                    bool tier0Open = v.Religion.Tenets.Any(t => IsTenetCandidate(t, 0));
                    return tier0Open ? (true, "CanFoundStateReligion") : (false, "NoTier0TenetOpen");
                }
                var myRel = v.Religion.KnownReligions.FirstOrDefault(r => r.ReligionIndex == v.Religion.StateReligionIndex);
                if (LiveSocietyReadout.Current(v) && (myRel?.LeaderEmpireIndex is not >=0))return (false,"ReligionLeadershipUnconfirmed");
                if (myRel != null && myRel.LeaderEmpireIndex != v.Meta.EmpireIndex)
                    return (false, myRel.LeaderEmpireIndex >= 0 ? $"NotReligionLeader(Leader=E{myRel.LeaderEmpireIndex})" : "StateReligionHasNoLeader");
                int nextTier = ResolveCurrentTenetTier(v.Religion,v) + 1;
                int maxTier = ResolveMaxTenetTier(v.Religion,v);
                if (maxTier >= 0 && nextTier > maxTier)
                    return (false, $"MaxTenetTierReached(Tier={maxTier})");
                if (nextTier <= 0) return (false, "UnknownCurrentTenetTier");
                var tierInfo = ResolveTenetTierInfo(v.Religion, nextTier);
                if (tierInfo != null && tierInfo.CanChoose == true)
                    return v.Religion.Tenets.Any(t => IsTenetCandidate(t, nextTier))
                        ? (true, $"ReadyForTier{nextTier}(EngineCanChoose=True)")
                        : (false, $"NoUnclaimedTenetInTier{nextTier}");
                if (tierInfo==null && SupportsBridgeVersion(v,0,6,17))return (false,$"NextTenetTier{nextTier}RequirementsUnknown");
                if (tierInfo != null && !tierInfo.CanChoose.HasValue)
                    return (false, $"NextTenetTier{nextTier}RequirementsUnknown");
                if (tierInfo != null)
                    return (false, $"NextTenetTier{nextTier}Blocked({tierInfo.FailureFlags})");
                int reqFollowers = ResolveTenetTierFollowerThreshold(v.Religion, nextTier, v);
                if (reqFollowers < 0 || myRel == null)
                    return (false, $"NextTenetTier{nextTier}RequirementsUnknown");
                if (myRel.FollowersCount is not int curFollowers)
                    return (false, $"NextTenetTier{nextTier}RequirementsUnknown");
                if (reqFollowers > 0 && curFollowers < reqFollowers)
                    return (false, $"NextTenetTier{nextTier}Requires{reqFollowers}Followers(Current={curFollowers}/{reqFollowers})");
                int remainingDto = ResolveTenetTierRemainingTenets(v.Religion, nextTier);
                if (remainingDto == 0)
                    return (false, $"NoAvailableTenetInTier{nextTier}(EngineRemaining=0)");
                bool nextTierOpen = v.Religion.Tenets.Any(t => IsTenetCandidate(t, nextTier));
                return nextTierOpen ? (true, $"ReadyForTier{nextTier}") : (false, $"NoUnclaimedTenetInTier{nextTier}");
            }

            case "adopt_religion":
                return !GetIrreligionLockState(v).IsLocked && v.Religion.KnownReligions.Any(r=>LiveSocietyReadout.CanAdopt(v,r))
                    ? (true, "Ready")
                    : (false, "NoConvertibleForeignReligion");

            case "move_army":
                return v.Military.OwnArmies.Any(a => a != null && a.OwnerEmpireIndex == v.Meta.EmpireIndex && a.IsLocked != true)
                    ? (true, "HasUnlockedArmy")
                    : (false, "NoUnlockedArmy");

            case "auto_explore":
                return v.Military.OwnArmies.Any(a => a != null && a.OwnerEmpireIndex == v.Meta.EmpireIndex && a.IsLocked != true)
                    ? (true, "HasUnlockedArmy")
                    : (false, "NoUnlockedArmy");

            case "attack":
            {
                var selectableOwnArmies = v.Military.OwnArmies.Where(a => a != null &&
                    a.OwnerEmpireIndex == v.Meta.EmpireIndex && a.IsLocked != true).ToList();
                if (selectableOwnArmies.Any(a => a.IsLocked == null))
                    return (true,"OwnArmySelectionStateUnknown");
                bool hasReadyArmy = selectableOwnArmies.Any(a => a.Units?.Any(u => u != null && u.MovementRatio > 0f) == true);
                // The game accepts adjacent attacks after a move has consumed the last MP.
                // Test only player-visible geometry. The ordinary order checks the actual target.
                if (!hasReadyArmy)
                {
                    if (v.Meta.WorldWidth>0 && v.Map.ExploredHexTiles.Any(h=>h.VisibilityState=="LiveVisible" &&
                        (h.VisibleArmyGuid!=0 && v.Military.VisibleForeignArmies.Any(x=>x.TileIndex==h.TileIndex &&
                            x.ArmyGuid==h.VisibleArmyGuid && x.OwnerEmpireIndex!=v.Meta.EmpireIndex) ||
                         !string.IsNullOrWhiteSpace(h.DistrictName) && v.Map.ExploredTerritories.Any(t=>
                            t.TerritoryIndex==h.TerritoryIndex && t.OwnerEmpireIndex>=0 && t.OwnerEmpireIndex!=v.Meta.EmpireIndex)) &&
                        selectableOwnArmies.Any(a=>a.Units?.Count>0 && LiveMapDatabase.EstimateWrappedHexDistance(
                            a.Column,a.Row,h.Column,h.Row,v.Meta.WorldWidth,v.Meta.WorldWrap)==1)))
                        return (true,"AdjacentVisibleTarget");
                    return (false, "NoMobileArmyOrVisibleAdjacentTarget");
                }
                bool hasTarget = v.Military.VisibleForeignArmies.Count > 0 ||
                                 v.Diplomacy.NumberOfWars > 0 ||
                                 v.Diplomacy.MajorRelations.Any(r => r.IsAtWar==true);
                return hasTarget ? (true, "Ready") : (false, "NoVisibleHostileTargetOrActiveWar");
            }

            case "army_transfer":
                var selectableTransferArmies = v.Military.OwnArmies.Where(a => a != null &&
                    a.OwnerEmpireIndex == v.Meta.EmpireIndex && a.IsLocked != true).ToList();
                if (selectableTransferArmies.Count == 0)
                    return (false, "NoUnlockedArmy");
                if (selectableTransferArmies.Any(a => a.IsLocked == null))
                    return (true, "OwnArmySelectionStateUnknown");
                return selectableTransferArmies.Any(a => a.Units.Count >= 2 || selectableTransferArmies.Count >= 2)
                    ? (true, "CanSplitOrMerge")
                    : (false, "SingleUnitSingleArmyCannotSplitOrMerge");

            case "army_upkeep":
            case "army_action":
            {
                var ownArmies = v.Military.OwnArmies;
                if (SupportsBridgeVersion(v,0,6,17) && ownArmies.Any(a=>a.OwnerEmpireIndex==v.Meta.EmpireIndex &&
                    ArmyReadinessOptions.Known(a.OwnCondition?.AwakeState)))return (true,"OwnArmyCondition");
                if (ownArmies.Any(a => a.IsLocked == false))
                    return (true, "HasUnlockedArmy");
                // Batch 2 (P0-B): engine-proven heal/upgrade diagnostics can still make the tool useful even
                // when every army is currently locked (locked != cannot heal/upgrade; the Bridge only sets
                // these flags after mirroring ValidateOrderHealUnits/ValidateOrderUpgradeUnits).
                if (SupportsBridgeVersion(v,0,6,17))
                    return ownArmies.Any(a => a.OwnerEmpireIndex == v.Meta.EmpireIndex && a.ArmyGuid != 0 &&
                        a.Units.Any(u => u.UnitGuid > 0 && (u.CanHealNow == true && u.HealthRatio is >0 and <1 ||
                            u.CanUpgradeNow == true && !string.IsNullOrWhiteSpace(u.UpgradeDefinitionName))))
                        ? (true,"ActionableHealOrUpgrade") : (false,"NoUnlockedArmyOrActionableUnit");
                var actionableArmy = ownArmies.FirstOrDefault(a =>
                    a.CanHealNow == true || a.CanUpgradeAnyNow == true ||
                    (EnginePanelInspector.IsBridgeV063BrokenNoMilitaryUnitsUpgradeDiag(a) &&
                     a.HasUpgradeRightHere == true && a.Units.Any(u => u.CanUpgradeNow == true)));
                if (actionableArmy != null)
                    return (true, "ActionableHealOrUpgrade");
                string blockFlags = SummarizeArmyMaintenanceBlockFlags(ownArmies);
                return blockFlags.Length > 0
                    ? (false, $"NoUnlockedArmyOrActionableHealUpgrade({blockFlags})")
                    : (false, "NoUnlockedArmy");
            }

            case "battle_command":
            {
                // v0.6.5 (P1-7 / ACT-05): SAME SOURCE as MandatoryDecisionService — the tool mounts iff a
                // hard-lock battle exists (participant + commandable), and additionally while the viewer has
                // any participant battle row (legacy compatible). A third-party or provably-dead battle no
                // longer keeps the palette/tool and the hard lock out of sync.
                if (v.Military.ActiveBattles.Any(b => TacticalRules.IsOurPhase(b, v.Meta.EmpireIndex)))
                    return (true, "OwnTacticalPhase");
                if (MandatoryDecisionService.GetBattleHardLockBattles(v).Count > 0)
                    return (true, "HardLockBattle");
                int selfIdx = v.Meta.EmpireIndex;
                return v.Military.ActiveBattles.Any(b => b != null &&
                        !b.IsFinished &&
                        TacticalGuard.Participant(b,selfIdx) &&
                        !MandatoryDecisionService.IsSiegeFamilyBattleState(b.BattleState) &&
                        !MandatoryDecisionService.IsUnsatisfiableParticipantBattle(v, b) &&
                        (b.ViewerTurn == null ||
                         (b.ViewerTurn.EmpireIndex == selfIdx &&
                          b.ViewerTurn.OwnContenderVerified != false &&
                          (string.IsNullOrEmpty(b.ViewerTurn.BattleState) ||
                           string.Equals(b.ViewerTurn.BattleState, b.BattleState, StringComparison.OrdinalIgnoreCase)))))
                    ? (true, "ActiveBattle")
                    : (false, "NoActiveBattle");
            }

            case "siege_command":
            {
                // The siege summary can outlive the input phase. A WaitTurn
                // label or a settlement marker alone cannot authorize a command.
                bool hasActiveSiege = LiveMapDatabase.GetSafeActiveSieges(v)
                    .Any(s => EnginePanelInspector.EvaluateLiveSiegeDecision(s,v).AllowedSiegeCommands.Count > 0);
                return hasActiveSiege ? (true, "ActiveSiege") : (false, "NoActiveSiege");
            }

            case "diplomacy":
            {
                if (v.Diplomacy.MajorRelations.Count == 0)
                    return (false, "NoMetMajorEmpires");
                // v0.6.7 (C-M8): use the shared actionable-gift filter (allocated >= 0, live Proposed/Countered,
                // counterparty alive) so freed PoolAllocator -2 slots can never keep `diplomacy` mounted.
                bool anyPendingGift = v.Diplomacy.PendingGifts.Any(gf =>
                    gf != null && !gf.IsInitiator &&
                    gf.OtherEmpireIndex == v.Meta.EmpireIndex &&
                    IsActionablePendingGift(v, gf));
                bool anyEnforcedDemand = v.Meta.MandatoryTurnBlockers.Any(b =>
                    string.Equals(b.Category, "EnforcedDemand", StringComparison.OrdinalIgnoreCase));
                bool anyAction = anyPendingGift || anyEnforcedDemand || v.Diplomacy.MajorRelations.Any(r =>
                    GiftOfferRules.CanStart(v, r) || GiftOfferRules.CanReview(v,r) ||
                    r.AvailableActions.Any(a => IsHumanActionableDiplomaticOption(v, r, a)));
                return anyAction ? (true, "HasActionableDiplomacy") : (false, "NoAffordableDiplomaticActions");
            }

            case "map_ping":
                return MapPingPanel.Available(v) ? (true,"CurrentMapMessages") : (false,"MapMessagesUnavailable");

            case "grievance":
            {
                var ownActive = v.Diplomacy.Grievances
                    .Where(g => string.Equals(g.Status, "Active", StringComparison.OrdinalIgnoreCase) &&
                                g.AggrievedEmpireIndex == v.Meta.EmpireIndex)
                    .ToList();
                if (ownActive.Count == 0)
                    return (false, "NoActiveOwnGrievances");
                string firstBlock = string.Empty;
                foreach (var g in ownActive)
                {
                    if (IsGrievanceActionableNow(v, g, out string blkCode, out _))
                        return (true, "HasOwnActiveGrievance");
                    if (string.IsNullOrEmpty(firstBlock))
                        firstBlock = blkCode;
                }
                return (false, $"AllOwnGrievancesLocked({firstBlock})");
            }

            case "trade_buy":
            {
                if (v.Diplomacy.MajorRelations.Count == 0 && v.Diplomacy.KnownMinorFactions.Count == 0)
                    return (false, "NoMetEmpires");
                if (SupportsBridgeVersion(v,0,6,16))
                {
                    var offers=v.Diplomacy.MajorRelations.SelectMany(r=>r.ExternalTrade?.Offers ?? new())
                        .Concat(v.Diplomacy.KnownMinorFactions.SelectMany(m=>m.ExternalTrade?.Offers ?? new()));
                    return offers.Any(row=>(row.PurchasedCount>0 && TradeSelection.CanAdjust(row,0)) ||
                        row.PurchasedCount<int.MaxValue && TradeSelection.CanAdjust(row,row.PurchasedCount+1))
                        ? (true,"LiveOffer") : (false,"NoAdjustableTradeLicenses");
                }
                bool hasExistingPurchased = v.Diplomacy.MajorRelations.Any(r =>
                    r.ExternalTrade != null && r.ExternalTrade.Offers.Any(o => o.PurchasedCount > 0)) ||
                    v.Diplomacy.KnownMinorFactions.Any(m =>
                        m.ExternalTrade != null && m.ExternalTrade.Offers.Any(o => o.PurchasedCount > 0));
                if (hasExistingPurchased && SupportsV050(v))
                    return (true, "HasActivePurchasedTradeOrBuyable");
                if (BalanceReading.Money(v.Economy) is decimal tradeMoney && tradeMoney <= 0m)
                    return (false, "ZeroMoney");
                bool hasBuyable = v.Economy.Resources.Any(r => r.BuyableAccesses > 0) ||
                                  v.Diplomacy.MajorRelations.Any(r =>
                                      r.ExternalTrade != null && r.ExternalTrade.Offers.Any(o => o.AvailableCount > 0 && o.IncreaseTradeFailures == "None")) ||
                                  v.Diplomacy.KnownMinorFactions.Any(m =>
                                      m.ExternalTrade != null && m.ExternalTrade.Offers.Any(o => o.AvailableCount > 0 && o.IncreaseTradeFailures == "None"));
                if (!hasBuyable)
                    return (false, "NoBuyableForeignResources");
                bool anyTradeOpen = v.Diplomacy.MajorRelations.Any(r =>
                    !r.ActiveAgreements.Contains("ForbidNewTrade", StringComparison.OrdinalIgnoreCase)) ||
                    v.Diplomacy.KnownMinorFactions.Any(m => m.ExternalTrade != null && m.ExternalTrade.Offers.Count > 0);
                return anyTradeOpen ? (true, "Ready") : (false, "AllMetEmpiresForbidNewTrade");
            }

            case "minor_action":
            {
                if (v.Diplomacy.KnownMinorFactions.Count == 0)
                    return (false, "NoKnownMinorFactions");
                bool anyActionableMinor = v.Diplomacy.KnownMinorFactions.Any(mf =>
                    CanInteractWithMinorNow(v, mf) || mf.RentableArmies.Any(ra => ra.CanRentNow==true) ||
                    mf.CampRequests.Any(q=>MinorArmyRules.Choices(v,q).Any(camp=>MinorArmyRules.CanGive(v,mf.MinorEmpireIndex,q.ArmyGuid,camp))));
                return anyActionableMinor
                    ? (true, "HasActionableMinor")
                    : (false, "NoContactedOrActionableMinorNow");
            }

            case "city_admin":
            {
                if (!SupportsV050(v))
                    return (false, "RequiresBridgeV050");
                // Batch 2 (P0-B): per-op settlement summaries and individual merge/purchase quotes
                // are engine-derived and authoritative when the Bridge emits them.
                var actionSummaries = v.Settlements
                    .SelectMany(s => SettlementAdminProjection.Read(v,s))
                    .ToList();
                bool anyDtoActionable = v.Settlements.Any(s=>SettlementAdminProjection.Read(v,s)
                    .Any(x=>x.CanDoNow && (x.OperationName!="unclaim_wonder" || !LiveSocietyReadout.Current(v)) &&
                        CityActionQuote.Read(v,s,x.OperationName) is not { Failure.Length:>0 }));
                // Patrol #144 (FB#7): ValidateOrderSetAssignmentPolicyDefinition / Expert accept ANY own completed City
                // unconditionally; mount city_admin whenever Batch 2 policy surface is present on >=1 own City.
                bool hasCityPolicy = v.Settlements.Any(s =>
                    s.Status.Equals("City", StringComparison.OrdinalIgnoreCase) &&
                    (!string.IsNullOrWhiteSpace(s.PopulationAssignmentPolicyName) ||
                     (s.WorkplacePriorityOrder != null && s.WorkplacePriorityOrder.Count > 0) ||
                     (s.SettlementActionSummaries != null && s.SettlementActionSummaries.Any(x =>
                         x.OperationName.Equals("policy", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(x.ItemName)))));
                bool hasAdmin =
                    anyDtoActionable ||
                    v.Settlements.Any(s =>
                        CityActionQuote.Ready(v,s,"procession") || CityActionQuote.Ready(v,s,"inquisition") ||
                        CityActionQuote.Ready(v,s,"banish") || CityActionQuote.Ready(v,s,"sacrifice") ||
                        s.AbsorbableCities.Any(c => c.CanMergeNow) ||
                        s.PurchasableTerritories.Any(t => t.CanBuyNow)) ||
                    v.Settlements.Count(s => s.Status.Equals("City", StringComparison.OrdinalIgnoreCase)) >= 2 ||
                    (LiveSocietyReadout.Current(v) ? EnginePanelInspector.ReleasableWonders(v).Any() :
                        v.WondersAndProjects.ArtificialWonders.Any(w =>
                            (w.ClaimedByEmpireIndex == v.Meta.EmpireIndex &&
                             w.Status.Equals("Claimed", StringComparison.OrdinalIgnoreCase)) ||
                            w.CanUnclaimNow || w.CanPlaceNow==true));
                if (hasAdmin || hasCityPolicy)
                    return (true, anyDtoActionable ? "HasCityAdminAction(DTO)" : (hasAdmin ? "HasCityAdminAction" : "HasCityAdminPolicy"));

                // Structured blocked reasons (pick the 2 most relevant) instead of a generic sentence.
                if (actionSummaries.Count > 0)
                {
                    var blocked = actionSummaries
                        .Where(x => !x.CanDoNow && (!string.IsNullOrWhiteSpace(x.FailureFlags) || x.RemainingCooldown > 0))
                        .Take(2)
                        .Select(x =>
                        {
                            string extra = !string.IsNullOrWhiteSpace(x.FailureFlags) && !x.FailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase)
                                ? x.FailureFlags
                                : $"Cooldown={x.RemainingCooldown}t";
                            return $"{x.OperationName}[{extra}]";
                        })
                        .ToList();
                    return blocked.Count > 0
                        ? (false, $"NoCityAdminActionAvailable(Blocked={string.Join(";", blocked)})")
                        : (false, "NoCityAdminActionAvailable");
                }
                return (false, "NoCityAdminActionAvailable");
            }

            case "rename_entity":
                return SupportsBridgeVersion(v,0,6,17) && EntityRename.Scoped(v) &&
                    v.RenameChoices.Any(c => c != null && EntityRename.CanRenameKind(v, c.Kind))
                    ? (true,"OwnRenameTarget") : (false,"NoOwnRenameTarget");
            case "acknowledge_report":
                return v.Military.ReportAcknowledgements.Any(a=>FieldOperationRules.CurrentAck(v,a))
                    ? (true,"PendingReport") : (false,"NoPendingReport");
            case "air_command":
                if (!SupportsV050(v)) return (false, "RequiresBridgeV050");
                if (SupportsBridgeVersion(v,0,6,16))
                    return v.Military.OwnSquadrons.Any(s => s.OwnerEmpireIndex==v.Meta.EmpireIndex && s.SquadronGuid != 0 && s.OwnRosterVerified == true && s.IsLockedByBattle == false && s.IsLockedByAirStrike == false && s.UnitCount > 0 && s.Units.Count == s.UnitCount)
                        ? (true,"OwnSquadronAvailable") : (false,"NoReadySquadron");
                return (v.Military.OwnSquadrons.Count > 0 || v.Military.MissileSiloTileIndices.Count > 0) ? (true, "HasAirForceOrSilo") : (false, "NoSquadronsOrMissileSilos");
            case "agent_action":
                if (!SupportsV050(v)) return (false, "RequiresBridgeV050");
                if (SupportsBridgeVersion(v,0,6,16))
                    return v.Military.OwnArmies.Any(a => a.OwnerEmpireIndex == v.Meta.EmpireIndex && (FieldOperationRules.HasAgent(a) || FieldOperationRules.CanStealTrade(a) || v.Military.ActiveInfiltrations.Any(i => i.ArmyGuid == a.ArmyGuid && !i.IsFinished) || FieldOperationRules.Active(v,"steal_trade",a.ArmyGuid,a.TileIndex)))
                        ? (true,"OwnOperations") : (false,"NoAgentAvailable");
                return v.Military.OwnArmies.Any(a => a.IsLocked == false && (a.IsDiplomat || a.HasDiplomat || a.IsIntelGatherer == true || a.StealthMax > 0f)) ? (true, "HasStealthOrEnvoyArmy") : (false, "NoStealthOrEnvoyArmy");
            case "surrender_terms":
            {
                if (SupportsBridgeVersion(v,0,6,17) && v.Diplomacy.MajorRelations.Any(r=>new SurrenderSelection { Other=r.OtherEmpireIndex, Op="allow_ally" }.Check(v)==null))
                    return (true,"CanAllowAllySurrender");
                if (v.Diplomacy.SurrenderPropositions.Any(sp => sp != null && DiplomaticViewerRules.CanReadSurrender(v.Meta.EmpireIndex, sp.WinnerEmpireIndex, sp.LoserEmpireIndex, sp.EmpireToFill, sp.Status)))
                    return (true, "ActiveSurrenderProposition");
                if (SupportsBridgeVersion(v, 0, 6, 4) && v.Diplomacy.MajorRelations.Any(r => (r.IsAtWar==true || string.Equals(r.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase)) && !EnginePanelInspector.IsLinkedConflict(r) && r.AvailableActions.Any(a => a.IsAvailable && a.Action.Equals("AllowToForceOtherToSurrender", StringComparison.OrdinalIgnoreCase))))
                    return (true, "CanForceEnemySurrender");
                bool canOfferLoserSurrender = v.Diplomacy.MajorRelations.Any(r => (r.IsAtWar==true || string.Equals(r.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase)) && !EnginePanelInspector.IsLinkedConflict(r) && (SupportsBridgeVersion(v,0,6,16) || r.MyWarSupport<=0 && r.TheirWarSupport>0) && r.AvailableActions.Any(a => a.IsAvailable && a.Action.Equals("StartToFillSurrenderProposition", StringComparison.OrdinalIgnoreCase)));
                return canOfferLoserSurrender ? (true, "CanOfferVoluntarySurrenderAsLoser") : (false, "NoActiveSurrenderProposition");
            }
            case "consulate_action":
                if (!SupportsV050(v)) return (false, "RequiresBridgeV050");
                if (SupportsBridgeVersion(v,0,6,16)) return ConsulateChoice.Available(v)?(true,"CurrentConsulateChoice"):(false,"NoCurrentConsulateChoice");
                return (v.Diplomacy.HasConsulate || v.Diplomacy.MajorRelations.Any(r => r.MyLeverageStock > 0f || r.PendingConsulateProposition != null || r.ConsulateAgreements.Count > 0)) ? (true, "HasConsulateOrLeverage") : (false, "NoConsulateOrLeverage");
            case "congress_action":
            {
                if (!SupportsV050(v)) return (false, "RequiresBridgeV050");
                var ic = v.Diplomacy.InternationalCongress;
                if (SupportsBridgeVersion(v,0,6,16)) return ic?.Options?.Any(a=>CongressRules.Available(v.Meta,ic,a))==true ? (true,"CongressChoice") : (false,ic?.SnapshotKnown==true?"NoCongressChoice":"CongressUnknown");
                return (ic != null && (ic.IsCivicVoteUnlocked || ic.IsCrisisVoteUnlocked || ic.IsIdeologicalConsensusUnlocked)) ? (true, "CongressUnlocked") : (false, "InternationalCongressLocked");
            }
            case "send_message":
                if (SupportsBridgeVersion(v,0,6,19))
                    return DiplomaticMailbox.CanSend(v,-1)?(true,"LiveContact"):(false,"NoLiveContact");
                return v.Diplomacy.MajorRelations.Any(r=>DiplomaticViewerRules.Meeting(r)==true) ? (true, "HasMetEmpires") : (false, "NoMetMajorEmpires");
            default:
                return FixedAlwaysAvailableTools.Contains(toolName)
                    ? (true, "FixedTool")
                    : (false, "UnregisteredDynamicTool");
        }
    }
}
