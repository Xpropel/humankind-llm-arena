using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class TurnPromptAssembler
{
    private static string BuildSettlementsSection(HudPromptContext ctx)
    {
        var sb = new StringBuilder(16384);
        var view = ctx.View;
        var m = view.Meta;
        var ec = view.EraAndCulture;
        var e = view.Economy;
        var appearedResources = ctx.AppearedResources;
        var previousTurnRejections = ctx.PreviousTurnRejections;
        var selfName = ctx.SelfName;
        var curCulture = ctx.CurCulture;
        var mandatoryItems = ctx.MandatoryItems;
        var v = ctx.Level;
        _ = (m, ec, e, appearedResources, previousTurnRejections, selfName, curCulture, mandatoryItems);

        // =====================================================================
        // [L2.4] SETTLEMENTS, BUILT ASSETS, QUEUES & ADAPTIVE BUILD MENUS
        // =====================================================================
        sb.AppendLine("## [L2.4] Settlements: Yields, Built Assets, Active Queues & Build Options (`city_queue`, `city_buyout`, `city_workers`, `map_city`)");
        if (view.Settlements.Count == 0)
        {
            sb.AppendLine("- No Settlements founded yet. Explore with your unlocked Armies (`move_army`, `map_hex`, `map_pins`) and check a visible site via `actions:army:<armyId>` before `found_outpost`. Read the camp quote separately from city conversion.");
        }
        else
        {
            var policy = ctx.BudgetPolicy;
            bool compactMultiCity = view.Settlements.Count > (policy.IsHighCapacity ? 24 : PromptBudget.CompactSettlementCountThreshold);
            bool compactLegend = v.Level >= 1 || compactMultiCity || ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);
            string settlementLegend = compactLegend
                ? "- **Settlement HUD Legend**: full rules via `read_manual(\"02\")` §7 / `view_panel(tab=\"cities\")`. " + ConstructionQueueTiming.Legend
                : "- **Settlement HUD Legend**: `read_manual(\"02\")` §7 / `view_panel(tab=\"cities\")` | `PopCap`: cap=total Workplace slots; +1/standard Quarter; +0/Garrison·Commons·Harbor (= exact sum of FIMS specialist Workplace `MaxSlots`) | `GrowthStock` uses each settlement’s `GrowthLimit`; normal Food growth does **NOT** halt at `PopCap`; `<0` shedding **over-cap citizens first** [`0` specialist loss], then lowest-priority specialist | `Workplaces`: base before City `%` modifiers; over-cap citizens produce `0` specialist yields (`Agrarian`/`Farmer` Pop); pass `job='<source>', toJob='<dest>', delta=1` to move 1 worker FROM `job` TO `toJob` | `Queue`: independent **no-overflow** estimates unless timed. " + ConstructionQueueTiming.Legend + " | `MoneyBuyout` = live remaining Money cost; `PopBuyout` = live remaining citizens permanently consumed (over-cap citizens shed first before employed specialists; overflow Ind refunded to City Reserve).";
            sb.AppendLine(settlementLegend);

            // OPT 3.1: hoist empire-wide `buy_territory` global lock and empire-wide `PopBuyout` policy once
            // at the [L2.4] section header instead of repeating identical boilerplate on every city.
            string hoistedBuyTerritoryLine = TryFormatHoistedBuyTerritoryLock(view, out var hoistedBuyTerritoryCities);
            if (!string.IsNullOrEmpty(hoistedBuyTerritoryLine))
                sb.AppendLine(hoistedBuyTerritoryLine);

            bool hasAnyQueuedCity = view.Settlements.Any(c =>
                c != null && string.Equals(c.Status, "City", StringComparison.OrdinalIgnoreCase) && c.ConstructionQueue.Count > 0);
            if (hasAnyQueuedCity)
            {
                string empirePopBuyPolicy = EnginePanelInspector.FormatCityPopBuyoutPolicyTag(view);
                if (!string.IsNullOrEmpty(empirePopBuyPolicy))
                    sb.AppendLine($"- **Empire Construction Buyout Policy**: {empirePopBuyPolicy.TrimStart(' ', '|')}");
            }

            int headerChars = sb.Length;
            int sectionCap = policy.ResolveL24Budget(v.Level);
            int fairBlockCap = policy.ResolveFairPerSettlementBlockCap(v.Level, view.Settlements.Count, headerChars);

            List<QueueTail>? queueTails = ctx.QueuePlan!=null && policy.IsHighCapacity && v.Level==0 && !compactMultiCity ? [] : null;
            var renderedCityBlocks = new List<(SettlementCompleteState Settlement, string Block, string IndexEntry)>(view.Settlements.Count);
            foreach (var s in view.Settlements)
            {
                var citySb = new StringBuilder(2048);
                string sName = MapIdentity.Name(s.Name, $"Settlement_{s.SettlementGuid}");
                var builtExtensions = s.Districts.Where(d => string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase)).ToList();
                int haloCount = s.Districts.Count(d => string.Equals(d.DistrictType, "Exploitation", StringComparison.OrdinalIgnoreCase));

                var activeModes = new List<string>();
                bool sciMode = s.ScienceModeActive || (!string.IsNullOrWhiteSpace(s.CityFlags) && s.CityFlags.Contains("ScienceMode", StringComparison.OrdinalIgnoreCase));
                bool indMode = s.IndustryModeActive || (!string.IsNullOrWhiteSpace(s.CityFlags) && s.CityFlags.Contains("IndustryMode", StringComparison.OrdinalIgnoreCase));
                bool monMode = s.MoneyModeActive || (!string.IsNullOrWhiteSpace(s.CityFlags) && s.CityFlags.Contains("MoneyMode", StringComparison.OrdinalIgnoreCase));
                if (sciMode) activeModes.Add("SCIENCE_MODE_ACTIVE (Scientist Affinity: City Industry+Money converted to Science)");
                if (indMode) activeModes.Add("INDUSTRY_MODE_ACTIVE (Builder Affinity: City Science+Money converted to Industry)");
                if (monMode) activeModes.Add("MONEY_MODE_ACTIVE");
                string modeBanner = activeModes.Count > 0 ? $" | **ActiveMode**: `{string.Join(", ", activeModes)}`" : "";
                string affinityInputs = EnginePanelInspector.FormatAffinityInputs(s);
                if (affinityInputs.Length > 0) modeBanner += " | " + affinityInputs;

                citySb.AppendLine($"### {(s.IsCapital ? "[CAPITAL] " : "")}{s.Status}: **{sName}** (`cityId=\"{s.SettlementGuid}\"` @ `({s.Column},{s.Row})`, MainTerr=`#{s.MainTerritoryIndex}`, AttachedTerrs=`[{string.Join(",", s.AttachedTerritoryIndices)}]`){modeBanner}");
                if (OccupationReading.Captured(s))citySb.AppendLine("- "+OccupationReading.City(view,s));

                if (s.ActiveSiege != null && !EnginePanelInspector.IsBridgeV063ZombieSiege(s.ActiveSiege, view))
                {
                    citySb.AppendLine(FormatSettlementActiveSiegeLine(s.ActiveSiege));
                }

                // Arithmetic-consistent GrowthNet presentation (reconciles Army MilitaryConsumption share + modifiers without estimation)
                string absPopConsumed = CityReadings.Upkeep(s);
                var (growthTurns, starveTurns, stockLabel) = EnginePanelInspector.GrowthForecast(s, includeDeadbandDetail: false);
                string nextPopTag = EnginePanelInspector.FormatPromptGrowthForecastTag(s, growthTurns, starveTurns);
                string modComponent = EnginePanelInspector.FormatMeasuredFoodSuffix(s, EnginePanelInspector.FoodUnitCount(view));
                // v0.6.7 (C-H5 / B-H6): Reserve and QueueHeadInvested are DIFFERENT engine quantities and are
                // shown side by side (never double-counted): `Reserve` = ConstructionQueue.CurrentResourceStock
                // (unspent Industry: forest cuts/refunds/overflow), `QueueHeadInvested` = progress of queue [0]
                string productionTag = ConstructionQueueTiming.ProductionStocks(s,view);
                var industry = CityReadings.Industry(s);
                var money = CityReadings.Money(s);
                var science = CityReadings.Science(s);
                bool archived = s.LiveMeasures?.ExactYields == null;
                string indField = !industry.HasValue ? $"**Industry=`?`** ({productionTag})" : archived && sciMode
                    ? (industry > 0m
                        ? $"**Industry=`0.0/t` to Queue (`+{industry:0.0##}` diverted->Sci)** ({productionTag})"
                        : $"**Industry=`0.0/t` to Queue (100% diverted->Sci; engine zeroes live `IndustryNet` while `ScienceMode` active)** ({productionTag})")
                    : $"**Industry=`{CityReadings.SignedRate(industry)}`** ({productionTag})";
                string moneyField = !money.HasValue ? "**Money=`?`**" : archived && indMode
                    ? $"**Money=`0.0/t` to Empire (`{money:+0.0##;-0.0##;0.0}` diverted->Ind)**"
                    : (archived && sciMode
                        ? $"**Money=`0.0/t` to Empire (`{money:+0.0##;-0.0##;0.0}` diverted->Sci)**"
                        : $"**Money=`{money:+0.0##;-0.0##;0.0}`**");
                string sciField = !science.HasValue ? "**Science=`?`**" : archived && indMode
                    ? (science > 0m
                        ? $"**Science=`0.0/t` to Empire (`+{science:0.0##}` diverted->Ind)**"
                        : "**Science=`0.0/t` to Empire (100% diverted->Ind; engine zeroes live `ScienceNet` while `IndustryMode` active)**")
                    : $"**Science=`{CityReadings.SignedRate(science)}`**";
                if(ConstructionQueueTiming.ReadingScienceMode(s))
                {
                    indField=ConstructionQueueTiming.ExactCityRate(s)==0
                        ? $"**Industry=`0.0/t` to Queue** (ScienceMode, {productionTag})"
                        : $"**Industry=`?` to Queue** (inconsistent mode readings, {productionTag})";
                    moneyField+=" (city reading, see empire net for budget)";
                }
                else if (CityReadings.IndustryAfter(s) is decimal actualIndustry)
                    indField = $"**Industry=`{actualIndustry:+0.0##;-0.0##;0.0}/t` to Queue** ({productionTag})";
                if (CityReadings.ScienceAfter(s) is decimal actualScience)
                    sciField = $"**Science=`{actualScience:+0.0##;-0.0##;0.0}/t` after affinity**";
                int? overpopAmt = CityReadings.OverCap(s);
                string overpopTag = overpopAmt > 0 ? $" [**OVERPOP +{overpopAmt}**]" : string.Empty;
                string infField = EnginePanelInspector.InfluenceReading(s) is string influenceReading
                    ? $", **Inf=`{influenceReading}`**"
                    : string.Empty;
                string pollField = (s.Yields.Pollution.HasValue)
                    ? $", **Pollution=`{s.Yields.Pollution:+0.0##;-0.0##;0.0}/t`**"
                    : string.Empty;
                citySb.AppendLine($"- **Population & Per-Turn Yields**: Pop=`{CityReadings.PopulationText(s)}`{overpopTag} (GrowthStock=`{EnginePanelInspector.GrowthBox(s)}`, **EngineNetFoodGrowth=`{EnginePanelInspector.FoodNet(s)}/t`**{stockLabel}{nextPopTag} [TileAndJobFood=`{CityReadings.SignedRate(CityReadings.Food(s))}`, PopUpkeep=`{absPopConsumed}`{modComponent}]) | {indField}, {moneyField}, {sciField}{infField}, {EnginePanelInspector.FormatSettlementFaith(s)}{pollField}");
                string curOrderState = EnginePanelInspector.ResolveCurrentPublicOrderState(s, view);
                string targetOrderState = EnginePanelInspector.ResolveTargetPublicOrderState(s, view);
                bool isCityStatus = string.Equals(s.Status, "City", StringComparison.OrdinalIgnoreCase);
                bool inUnrest = isCityStatus && EnginePanelInspector.IsSettlementInUnrest(s, view);
                string crisisTag = inUnrest
                    ? (EnginePanelInspector.CrisisThreshold(view) is float crisis
                        ? $", **IN UNREST (`<= {crisis:0.###}%` — check live construction eligibility)**"
                        : ", **IN UNREST (threshold unknown)**")
                    : "";
                string nwCityTag = EnginePanelInspector.FormatSettlementNaturalWonderTag(s, view);
                bool? uiCrisis = s.LiveMeasures?.IsInCrisis ?? s.IsInCrisis;
                string uiCrisisPart = uiCrisis.HasValue ? $", UI crisis={uiCrisis.Value}" : string.Empty;
                citySb.AppendLine($"- **Stability & Spatial Footprint**: Stability=`{CityReadings.Text(CityReadings.Stability(s))}% -> {CityReadings.Text(CityReadings.Target(s))}%` (now -> target: `{curOrderState} -> {targetOrderState}`{uiCrisisPart}{crisisTag}) | BuiltExtensions=`{builtExtensions.Count}`, ExploitedHaloHexes=`{haloCount}`, BuiltInfrastructures=`{s.BuiltInfrastructures.Count}`{nwCityTag}");

                string activeStatusLine = EnginePanelInspector.FormatActiveStatusesLine(s);
                if (!string.IsNullOrEmpty(activeStatusLine))
                    citySb.AppendLine(activeStatusLine);

                // OPT 3.1 (P0 queue-truncation fix): render the actionable Construction Queue & Build Menu
                // (or Outpost upgrade/attach options) IMMEDIATELY after yields/stability/statuses — strictly
                // ABOVE admin diagnostics, workplaces, built assets, and per-source breakdowns — so hitting
                // per-city block cap can NEVER silently truncate a city's queue or build menu.
                if (!isCityStatus)
                {
                    AppendOutpostStatusAndActions(citySb, view, s, ec);
                }
                else
                {
                    AppendCityQueueAndBuildMenu(citySb, view, s, sName, v, compactMultiCity, policy, queueTails);
                }

                // Batch 2 (P0-B) [L2.4]: engine-legal city_admin op summary + buy_territory diagnostics.
                // Both helpers render nothing for legacy snapshots without the new engine fields.
                string cityAdminLine = FormatCityAdminOpSummaryLine(s, view, policy);
                if (!string.IsNullOrEmpty(cityAdminLine))
                    citySb.AppendLine(cityAdminLine);
                if (s.AbsorbableCities.Count>0) citySb.AppendLine(ExpansionQuote.Merge(s));
                if (s.DetachOptions.Count>0) citySb.AppendLine(ExpansionQuote.Detach(s, view));
                if (!hoistedBuyTerritoryCities.Contains(s))
                {
                    string buyTerritoryLine = FormatBuyTerritoryDiagnosticsLineForPolicy(s, m, policy);
                    if (!string.IsNullOrEmpty(buyTerritoryLine))
                        citySb.AppendLine(buyTerritoryLine);
                }

                if (!v.MinimalSettlements && CityReadings.Workforce(s.Workplaces) is {} totals)
                {
                    int? totalPopInt = CityReadings.Residents(s);
                    var (assignedInt,totalMaxSlotsInt,totalFreeSlotsInt)=totals;
                    int? idleInt = totalPopInt.HasValue ? Math.Max(0, totalPopInt.Value - assignedInt) : null;
                    if (compactMultiCity)
                    {
                        string compactWp = string.Join(", ", s.Workplaces.Select(w =>
                            $"{w.WorkplaceType}:{w.AssignedPopulation:F0}/{w.MaxSlots:F0}"));
                        citySb.AppendLine($"- **Workplaces (`city_workers`)**: SlotsFilled=`{assignedInt}/{totalMaxSlotsInt}`, {compactWp}");
                    }
                    else
                    {
                        string wpStr = string.Join(", ", s.Workplaces.Select(w =>
                        {
                            string fullTag = (w.MaxSlots > 0 && w.AssignedPopulation >= w.MaxSlots) ? " [FULL]" : "";
                            return $"{w.WorkplaceType}: `{w.AssignedPopulation:F0}/{w.MaxSlots:F0}`{fullTag} (base `{CityReadings.WorkplaceValue(w.GainPerPopulation,"+0.#;-0.#;+0")}`/worker)";
                        }));
                        int? assignableIdle = idleInt.HasValue ? Math.Min(idleInt.Value, totalFreeSlotsInt) : null;
                        int? overCapUnassignable = idleInt.HasValue ? Math.Max(0, idleInt.Value - totalFreeSlotsInt) : null;
                        string slotsFullTag = totalFreeSlotsInt == 0 ? " [ALL FULL]" : string.Empty;
                        string reassignNote = !idleInt.HasValue ? "Current population unavailable" : totalFreeSlotsInt == 0
                            ? (idleInt > 0
                                ? $"`{idleInt}` over workplace cap — ALL specialist slots are `[FULL]` (`{assignedInt}/{totalMaxSlotsInt}`), `0` assignable; **NO legal `city_workers` `job->toJob` transfer**"
                                : $"ALL specialist slots are `[FULL]` (`{assignedInt}/{totalMaxSlotsInt}`) — **NO legal `city_workers` `job->toJob` transfer**")
                            : (idleInt == 0
                                ? "all assigned — `job='<src>', toJob='<non-FULL dest>', delta=1`"
                                : $"`{totalFreeSlotsInt}` open slot(s). Move assigned workers with job, toJob and a positive delta.");
                        string idleLabel = !idleInt.HasValue ? "Idle=`?`" : overCapUnassignable > 0
                            ? $"AssignableIdle=`{assignableIdle}`, OverCap=`+{overCapUnassignable}`"
                            : $"Idle=`{idleInt}`";
                        citySb.AppendLine($"- **Specialist Workplaces (`city_workers` | SlotsFilled=`{assignedInt}/{totalMaxSlotsInt}`{slotsFullTag}, Assigned=`{assignedInt}/{totalPopInt?.ToString() ?? "?"}`, {idleLabel} [{reassignNote}])**: {wpStr}");
                    }
                }

                // Batch 2 (P0-B) + OPT 3.1: compact engine population assignment policy + priority order.
                string assignmentPolicyLine = FormatCompactPopulationAssignmentPolicyLine(s);
                if (!string.IsNullOrEmpty(assignmentPolicyLine) && !v.MinimalSettlements && !compactMultiCity)
                    citySb.AppendLine(assignmentPolicyLine);

                var builtExtensionTileSet = builtExtensions.Select(d => d.TileIndex).ToHashSet();
                var sTerrSet = new HashSet<int>(s.AttachedTerritoryIndices);
                if (s.MainTerritoryIndex >= 0) sTerrSet.Add(s.MainTerritoryIndex);
                var unbuiltSettlementDeps = view.Map.ExploredTerritories
                    .Where(t => sTerrSet.Contains(t.TerritoryIndex))
                    .SelectMany(t => LiveMapDatabase.CollectRevealedTerritoryDeposits(view, t, appearedResources))
                    .Where(d => LiveMapDatabase.UnextractedDeposit(view, d, builtExtensionTileSet.Contains(d.TileIndex)))
                    .ToList();
                if (unbuiltSettlementDeps.Count > 0 && !v.MinimalSettlements)
                {
                    int maxDepPreview = policy.ResolveMaxDepositPreviewShown(compactMultiCity);
                    string depHints = string.Join("; ", unbuiltSettlementDeps.Take(maxDepPreview).Select(d =>
                    {
                        string rId = LiveMapDatabase.RevealedResourceId(d.ResourceName, appearedResources);
                        string rTitle = OfficialEnglishLocalization.ResolveOfficialTitle(rId, d.LocalizedResourceName) ?? rId;
                        string depIdPart = ActionAvailabilityEvaluator.LegacyDepositLabels(view) && d.DepositIndex >= 0 ? $", depId={d.DepositIndex}" : string.Empty;
                        return $"{rTitle}({rId}) @ **({d.Column},{d.Row})** [Terr#{d.TerritoryIndex}{depIdPart}]";
                    }));
                    string moreDeps = unbuiltSettlementDeps.Count > maxDepPreview ? $"; +{unbuiltSettlementDeps.Count - maxDepPreview} more (view_panel(tab=\"cities\"))" : string.Empty;
                    citySb.AppendLine($"- **Unextracted Deposits Inside {sName}'s Territories**: {depHints}{moreDeps}");
                }

                // Batch 2 (P0-B) [L2.4]: engine per-deposit develop_deposit diagnostics for own Camp/City
                // (READY / LOCKED(reason) / ALREADY EXTRACTED, <=6 entries). Empty for legacy snapshots.
                string depositDiagnosticsLine = FormatDepositDevelopmentDiagnosticsLine(s, view);
                if (!string.IsNullOrEmpty(depositDiagnosticsLine))
                    citySb.AppendLine(depositDiagnosticsLine);

                bool deferredCompactInfras = false;
                if (!v.MinimalSettlements)
                {
                    deferredCompactInfras = AppendBuiltAssetsLines(citySb, s, builtExtensions, sName, v, compactMultiCity, policy);
                }

                AppendSettlementBreakdownLines(citySb, view, s, v, deferredCompactInfras);

                // Per-city ceiling: cap every city at MaxSettlementBlockChars first; fair-share narrowing applies below
                // ONLY if the combined [L2.4] settlements exceed sectionCap, preventing unnecessary trimming on 6-10 city empires.
                string block = citySb.ToString().TrimEnd();
                if (block.Length > policy.MaxSettlementBlockChars)
                {
                    block = CapTextAtLineBoundary(block, policy.MaxSettlementBlockChars,
                        $"view_panel(tab=\"cities\", targetId=\"{s.SettlementGuid}\") / map_city");
                }
                string queueTag = !isCityStatus
                    ? s.Status
                    : (s.ConstructionQueue.Count == 0 ? "Q=IDLE" : $"Q={s.ConstructionQueue.Count}");
                string unrestTag = inUnrest
                    ? "UNREST"
                    : $"Stab={CityReadings.Text(CityReadings.Stability(s))}%";
                string indexEntry = $"{sName}(`cityId=\"{s.SettlementGuid}\"` @ `({s.Column},{s.Row})`, {queueTag}, {unrestTag})";
                renderedCityBlocks.Add((s, block, indexEntry));
            }

            // If total rendered blocks exceed sectionCap, narrow oversized city blocks fairly to fairBlockCap so
            // early cities never crowd out Cities #6+.
            int projectedTotal = sb.Length + renderedCityBlocks.Sum(x => x.Block.Length + 4);
            PlanQueueTails(queueTails, ctx.QueuePlan, renderedCityBlocks, projectedTotal, sectionCap, policy.MaxSettlementBlockChars);
            if (projectedTotal > sectionCap && fairBlockCap < policy.MaxSettlementBlockChars)
            {
                for (int i = 0; i < renderedCityBlocks.Count; i++)
                {
                    var item = renderedCityBlocks[i];
                    if (item.Block.Length > fairBlockCap)
                    {
                        string trimmed = CapTextAtLineBoundary(item.Block, fairBlockCap,
                            $"view_panel(tab=\"cities\", targetId=\"{item.Settlement.SettlementGuid}\") / map_city");
                        renderedCityBlocks[i] = (item.Settlement, trimmed, item.IndexEntry);
                    }
                }
            }

            // Assemble [L2.4] within sectionCap, ALWAYS reserving space for a 1-line omitted-settlement index
            // so late-game Cities #6+ are never silently decapitated by the outer section budget.
            int omittedStart = renderedCityBlocks.Count;
            for (int i = 0; i < renderedCityBlocks.Count; i++)
            {
                int remainingAfterThis = renderedCityBlocks.Count - (i + 1);
                int reservedOmittedChars = 0;
                if (remainingAfterThis > 0)
                {
                    reservedOmittedChars = 110;
                    for (int j = i + 1; j < renderedCityBlocks.Count; j++)
                        reservedOmittedChars += renderedCityBlocks[j].IndexEntry.Length + 2;
                }
                int candidateLen = sb.Length + renderedCityBlocks[i].Block.Length + 4 + reservedOmittedChars;
                if (candidateLen > sectionCap && i > 0)
                {
                    omittedStart = i;
                    break;
                }
                sb.AppendLine(renderedCityBlocks[i].Block);
                sb.AppendLine();
            }

            if (omittedStart < renderedCityBlocks.Count)
            {
                int omittedCount = renderedCityBlocks.Count - omittedStart;
                string omittedList = string.Join("; ", renderedCityBlocks.Skip(omittedStart).Select(x => x.IndexEntry));
                sb.AppendLine($"- **Omitted Settlements (`{omittedCount}` more — inspect via `view_panel(tab=\"cities\", targetId=...)`)**: {omittedList}");
            }
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// OPT 3.1: hoists empire-wide locked <c>buy_territory</c> diagnostics (<c>BuyNeighbourSettlementWithMoney</c>)
    /// to a single [L2.4] header line instead of repeating the identical 225-char lock explanation on every border
    /// settlement. Settlements with open/purchasable foreign territories remain unhoisted and render per-city prices.
    /// </summary>
    private static string TryFormatHoistedBuyTerritoryLock(
        EmpireCompleteHumanView view,
        out HashSet<SettlementCompleteState> hoistedCities)
    {
        hoistedCities = new HashSet<SettlementCompleteState>(ReferenceEqualityComparer.Instance);
        string globalFlags = string.Empty;
        if (view.Meta?.BlockedEmpireActions != null)
        {
            foreach (var blocked in view.Meta.BlockedEmpireActions)
            {
                if (blocked == null || string.IsNullOrWhiteSpace(blocked.ActionTypeName)) continue;
                if (blocked.ActionTypeName.IndexOf("BuyNeighbour", StringComparison.OrdinalIgnoreCase) < 0) continue;
                globalFlags = blocked.FailureFlags?.Trim() ?? string.Empty;
                break;
            }
        }

        bool hasGlobalLock = !string.IsNullOrWhiteSpace(globalFlags) && !IsNoneFlag(globalFlags);
        var lockedPerCity = new List<(string CityName, List<string> Territories)>();
        foreach (var s in view.Settlements)
        {
            var options = s?.PurchasableTerritories;
            if (s == null || options == null || options.Count == 0) continue;

            bool allLocked = hasGlobalLock
                || options.All(o => o != null && !o.CanBuyNow
                    && !string.IsNullOrWhiteSpace(o.FailureFlags)
                    && o.FailureFlags.Contains("ActionLocked", StringComparison.OrdinalIgnoreCase));
            if (!allLocked) continue;

            hoistedCities.Add(s);
            string cityName = MapIdentity.Name(s.Name, $"Settlement_{s.SettlementGuid}");
            var terrs = options.Where(o => o != null).Select(o => $"Terr#{o.TerritoryIndex}").ToList();
            lockedPerCity.Add((cityName, terrs));
        }

        if (lockedPerCity.Count == 0) return string.Empty;

        string flagText = hasGlobalLock ? ShortFailureFlags(globalFlags) : "ActionLocked";
        string territorySummary;
        if (lockedPerCity.Count == 1)
        {
            var singleTerrs = lockedPerCity[0].Territories;
            string shown = string.Join(", ", singleTerrs.Take(6));
            territorySummary = singleTerrs.Count > 6
                ? $"{shown} (+{singleTerrs.Count - 6} more)"
                : shown;
        }
        else
        {
            int perCityCap = lockedPerCity.Count > 4 ? 4 : 6;
            territorySummary = string.Join("; ", lockedPerCity.Select(entry =>
            {
                string shown = string.Join(", ", entry.Territories.Take(perCityCap));
                string extra = entry.Territories.Count > perCityCap ? $", +{entry.Territories.Count - perCityCap}" : string.Empty;
                return $"{entry.CityName}({shown}{extra})";
            }));
        }

        return $"- **buy_territory**: **LOCKED** (`BuyNeighbourSettlementWithMoney` = `{flagText}` — global empire action not unlocked; this is NOT a Money/Influence price shortfall, price is unevaluated while locked). Adjacent foreign territories: {territorySummary}";
    }

    private static void AppendOutpostStatusAndActions(
        StringBuilder sb,
        EmpireCompleteHumanView view,
        SettlementCompleteState s,
        EraAndCultureState ec)
    {
        string settlingEtaNote = string.Empty;
        if (SettlingQueueEstimate.Read(view,s) is {} estimate)
            settlingEtaNote = $", SettlingTurnsRemaining=`{estimate.Duration}` (`Outpost Creation` `{estimate.Progress}` Ind, estimate only. Recheck camp status and actions.)";
        if (s.EvolveCityAction != null)
        {
            sb.AppendLine($"- **Upgrade to Independent City (`upgrade_outpost(outpostId=\"{s.SettlementGuid}\")`)**: Status=`{s.Status}`, Available=`{ExpansionQuote.CanEvolve(view,s)}`, Cost=`{ExpansionQuote.Price(s.EvolveCityAction.CostExact, s.EvolveCityAction.Cost)}` {s.EvolveCityAction.CurrencyType}{(s.EvolveCityAction.IsAvailable ? "" : $", Flags=`{s.EvolveCityAction.FailureFlags}`")}{settlingEtaNote}{CampUpgradeQuote.Advice(view,s)}");
        }
        else if (!string.IsNullOrEmpty(settlingEtaNote))
        {
            sb.AppendLine($"- **Outpost Settling Status**: Status=`{s.Status}`{settlingEtaNote}");
        }
        // Patrol #96 (FB#13): Always surface live AttachCost for adjacent Cities on Outposts/Camps
        // (even when currently unaffordable and `attach_outpost` is hidden) — 100% human-UI hover parity!
        if (s.MainTerritoryIndex >= 0)
        {
            var attachOpts = view.Settlements
                .Where(c => c.Status.Equals("City", StringComparison.OrdinalIgnoreCase) && c.AttachableTerritories != null)
                .SelectMany(c => c.AttachableTerritories
                    .Where(at => at.TerritoryIndex == s.MainTerritoryIndex)
                    .Select(at => (City: c, Attach: at)))
                .ToList();
            if (attachOpts.Count > 0)
            {
                string optText = string.Join("; ", attachOpts.Select(x =>
                {
                    string cName = MapIdentity.Name(x.City.Name, $"City_{x.City.SettlementGuid}");
                    return $"{cName}(`cityId={x.City.SettlementGuid}`): {ExpansionQuote.Format(view,x.Attach)}";
                }));
                sb.AppendLine($"- **Attach to Adjacent City (`attach_outpost(cityId, outpostId=\"{s.SettlementGuid}\")`)**: {optText}");
            }
        }
        if (s.Status.Equals("BeingSettled", StringComparison.OrdinalIgnoreCase))
        {
            sb.AppendLine("- **Outpost Settling Construction**: Still `BeingSettled` — no City Construction Queue and no Outpost Extractor buyout until `Outpost Creation` completes (`Status=Camp`).");
        }
        else if (s.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
        {
            if (!s.IsAbleToProduce)
                sb.AppendLine(OccupationReading.FormatProductionUnavailableLine(view, s));
            else if (s.AvailableConstructions.Count == 0)
                sb.AppendLine("- **City Construction Catalog**: `IsAbleToProduce=True`, `AvailableConstructions=0` in this snapshot (not an Outpost Camp).");
        }
        else if (!s.IsAbleToProduce || s.AvailableConstructions.Count == 0 || s.Status.Equals("Camp", StringComparison.OrdinalIgnoreCase))
        {
            bool canCampBuyout = ActionAvailabilityEvaluator.SupportsOutpostBuyout(view);
            bool isMerchantEmp = string.Equals(ec.AffinityOrientation, "Merchant", StringComparison.OrdinalIgnoreCase);
            string depGuidance = canCampBuyout
                ? "purchase a listed extractor with `develop_deposit(op=\"buyout\", cityId, item, currency, x, y)` using an offered currency"
                : (isMerchantEmp
                    ? "develop unlocked deposits via Merchant `Power Investor` (`develop_deposit(op=\"invest\", x, y)` / `use_affinity`, consumes affinity cooldown) or after upgrading/attaching via `city_queue`"
                    : "upgrade via `upgrade_outpost` or merge via `attach_outpost` to develop deposits via `city_queue` (direct camp extractor buyout is unavailable in this snapshot)");
            sb.AppendLine($"- **Outpost Camp Construction**: Outpost Camps have **no City Construction Queue** in Era 1+ — upgrade via `upgrade_outpost` or merge via `attach_outpost` to utilize its Industry; {depGuidance}.");
        }
    }

    private static string FormatCompactPopulationAssignmentPolicyLine(SettlementCompleteState s)
    {
        string policyName=WorkforcePolicy.Name(s,false);
        var priorityOrder=WorkforcePolicy.Order(s);
        if (policyName.Length == 0 && (priorityOrder == null || priorityOrder.Count == 0))
            return string.Empty;

        var parts = new List<string>(2);
        if (policyName.Length > 0)
        {
            string label = OfficialEnglishLocalization.ResolveOfficialTitle(policyName)
                ?? OfficialEnglishLocalization.FormatDefinitionLabel(null, policyName);
            parts.Add(label);
        }
        if (priorityOrder != null && priorityOrder.Count > 0)
        {
            var nonEmpty = priorityOrder.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
            if (nonEmpty.Count > 0)
            {
                string more = nonEmpty.Count > 8 ? $" > +{nonEmpty.Count - 8} more" : string.Empty;
                parts.Add($"[{string.Join(" > ", nonEmpty.Take(8))}{more}]");
            }
        }
        return "- **Pop Policy**: " + string.Join(" ", parts);
    }

    /// <summary>
    /// [L2.4] OPT 3.1 breakdown compaction: yields/stability/pollution totals and alerts stay inline at the top
    /// of each city. At-cap stability folds with its exact cap disclosure; other long non-unrest stability lists,
    /// large non-anomalous FIMS/Influence/Pollution breakdowns (&gt; 5 sources, or Guard Level &gt;= 2), and
    /// compact built-infrastructure counts collapse into ONE <c>view_panel(tab="cities", targetId=...)</c> footer
    /// line, while small/focused breakdowns (&lt;= 5 sources) and active food/unrest anomalies stay inline (Top-N).
    /// </summary>
    private static void AppendSettlementBreakdownLines(
        StringBuilder sb,
        EmpireCompleteHumanView view,
        SettlementCompleteState s,
        PromptVerbosity v,
        bool deferredCompactInfras)
    {
        string retrieval = $"view_panel(tab=\"cities\", targetId=\"{s.SettlementGuid}\")";
        bool isCity = string.Equals(s.Status, "City", StringComparison.OrdinalIgnoreCase);
        bool inUnrest = isCity && EnginePanelInspector.IsSettlementInUnrest(s, view);
        var deferredDetails = new List<string>(6);

        var (stabHeader, stabLines) = EnginePanelInspector.FormatStabilityBreakdownWithUncapped(s);
        if (!string.IsNullOrEmpty(stabLines))
        {
            var cap = CityReadings.Value(null, s.LiveMeasures?.PublicOrderMaximum);
            bool atCap = cap is > 0m && CityReadings.Target(s) >= cap && CityReadings.Stability(s) >= cap;
            if (atCap && stabLines.Length > 220)
            {
                sb.AppendLine($"  - *Stability Breakdown ({stabHeader})*: *modifier list at/near the {cap:0.###}% cap — full: {retrieval}*");
            }
            else if ((!inUnrest || v.Level >= 1) && stabLines.Length > 220)
            {
                string srcCount = s.StabilityBreakdown != null ? s.StabilityBreakdown.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : "unknown";
                deferredDetails.Add($"Stability({stabHeader}, {srcCount} src)");
            }
            else if (inUnrest && stabLines.Length > 360)
            {
                AppendBreakdownLineIfPresent(sb, $"Stability Breakdown ({stabHeader})", s.StabilityBreakdown,
                    v.Level >= 2 ? 2 : 4, retrieval);
            }
            else
            {
                sb.AppendLine($"  - *Stability Breakdown ({stabHeader})*: {stabLines}");
            }
        }
        else if (!string.IsNullOrEmpty(stabHeader))
        {
            sb.AppendLine($"  - *Stability Breakdown*: {stabHeader}");
        }

        const int inlineBreakdownSourceLimit = 5;
        bool foodAnomaly = EnginePanelInspector.IsActivelyLosingGrowth(s) || CityReadings.Growth(s) < 0m || s.GrowthStock <= 0f;
        int breakdownTopN = v.Level >= 2 ? 2 : (v.Level >= 1 ? 3 : 4);

        void EmitOrDefer(string title, string shortTag, List<PropertyBreakdownLineDto>? lines, bool forceInline)
        {
            if (lines == null || lines.Count == 0) return;
            if (!forceInline && (v.Level >= 2 || lines.Count > inlineBreakdownSourceLimit))
            {
                deferredDetails.Add($"{shortTag}({lines.Count})");
                return;
            }
            AppendBreakdownLineIfPresent(sb, title, lines, breakdownTopN, retrieval);
        }

        EmitOrDefer("Net Food Growth Breakdown (sums to EngineNetFoodGrowth)", "Food", s.FoodBreakdown,
            forceInline: foodAnomaly && !v.MinimalSettlements);
        EmitOrDefer("Industry Breakdown", "Industry", s.IndustryBreakdown, forceInline: false);
        EmitOrDefer("Influence Breakdown", "Influence", s.InfluenceBreakdown, forceInline: false);
        if (!EnginePanelInspector.IsPollutionDisabledInMatch(view))
            EmitOrDefer("Pollution Breakdown", "Pollution", s.PollutionBreakdown, forceInline: false);

        if (deferredCompactInfras)
            deferredDetails.Add($"BuiltInfras({s.BuiltInfrastructures.Count})");

        if (deferredDetails.Count > 0)
            sb.AppendLine($"  - *Deferred Details*: {string.Join(", ", deferredDetails)} — full: `{retrieval}`");
    }

    /// <summary>
    /// [L2.4] batch-3 + OPT 3.1 built-asset compaction: small asset sets stay byte-compatible; large late-game
    /// Quarter sets render Top-4 types sorted deterministically by count, and large Infrastructure lists return
    /// <c>true</c> so their count folds into the city's single deferred <c>view_panel(cities, id)</c> footer line.
    /// </summary>
    private static bool AppendBuiltAssetsLines(
        StringBuilder sb,
        SettlementCompleteState s,
        List<DistrictCompleteState> urbanQuarters,
        string sName,
        PromptVerbosity v,
        bool compactMultiCity = false,
        PromptBudgetPolicy? policy = null)
    {
        if (urbanQuarters.Count > 0)
        {
            var groupedQuarters = urbanQuarters
                .GroupBy(d => d.DefinitionName)
                .Select(g => new
                {
                    Label = OfficialEnglishLocalization.ResolveOfficialTitle(g.Key, g.First().LocalizedName) ?? g.Key,
                    Count = g.Count(),
                    Coords = string.Join(",", g.Take(4).Select(x => $"({x.Column},{x.Row})")) + (g.Count() > 4 ? $",+{g.Count() - 4} more" : "")
                })
                .ToList();
            bool compactQuarters = compactMultiCity || v.Level >= 1 || urbanQuarters.Count > 12 || groupedQuarters.Count > 8;
            if (compactQuarters)
            {
                var orderedQuarters = groupedQuarters
                    .OrderByDescending(g => g.Count)
                    .ThenBy(g => g.Label, StringComparer.Ordinal)
                    .ToList();
                int maxCompactGroups = PromptBudget.ResolveMaxCompactQuarterGroups(policy);
                string groupedCounts = string.Join("; ", orderedQuarters.Take(maxCompactGroups).Select(g => $"{g.Label} x{g.Count}"));
                string moreGroups = orderedQuarters.Count > maxCompactGroups ? $"; +{orderedQuarters.Count - maxCompactGroups} more type(s)" : string.Empty;
                sb.AppendLine($"- **Built Extensions ({urbanQuarters.Count})**: {groupedCounts}{moreGroups} (`map_city(cityId=\"{s.SettlementGuid}\")`)");
            }
            else
            {
                string groupedFull = string.Join("; ", groupedQuarters.Select(g => $"{g.Label} x{g.Count} [{g.Coords}]"));
                sb.AppendLine($"- **Built Extensions ({urbanQuarters.Count})**: {groupedFull}");
            }
        }

        if (s.BuiltInfrastructures.Count > 0)
        {
            bool compactInfras = PromptBudget.ShouldCompactInfrastructures(s.BuiltInfrastructures.Count, v, policy);
            if (compactInfras)
                return true;

            string builtInf = string.Join(", ", s.BuiltInfrastructures.Select(bi =>
                OfficialEnglishLocalization.ResolveOfficialTitle(bi.DefinitionName, bi.LocalizedName) ?? bi.DefinitionName));
            sb.AppendLine($"- **Built Infrastructures ({s.BuiltInfrastructures.Count})**: {builtInf}");
        }
        return false;
    }

    // Queue progress is the pooled total. Only the matched city panel supplies local values.
    internal static string ParticipationContext(QueuedConstructionDto row,ConstructionQueueTiming timing,int? scale)
    {
        if(!timing.IsShared || row.Category!="EmpireWideConstructionParticipation")return "";
        string Value(decimal? n){
            if(scale is not >0 || n is not >=0m || n>(int.MaxValue-1m)/scale.Value)return "?";
            decimal raw=n.Value*scale.Value;
            return raw==decimal.Truncate(raw)?n.Value.ToString("G29",System.Globalization.CultureInfo.InvariantCulture):"?";
        }
        string local="City UI unavailable.";
        if(row.Presentation is {ConstructionQueueFrame:>=0 and <int.MaxValue} ui){
            string done=Value(ui.ProductionInvestedExact),cost=Value(ui.ProductionCostExact);
            if(done!="?" || cost!="?")local=$"City UI invested/cost {done}/{cost} Ind.";
        }
        return $" [Empire-wide progress. Count once per project. {local}]";
    }

    /// <summary>
    /// [L2.4] construction queue + adaptive build menu. Decision fields are retained for every rendered queue
    /// row (index/name+id/coords/cost/invested/ETA/Cumul/MoneyBuyout/PopBuyout/EngineGain/overbuild tags); rows
    /// beyond <see cref="PromptVerbosity.MaxQueueRows"/> fold into a one-line "+N more" summary with the total
    /// cumulative ETA. The adaptive build menu keeps the full catalog only for short queues and swaps to a
    /// deterministic Top-N-per-category summary above <see cref="PromptBudget.MaxBuildMenuCharsPerCity"/>.
    /// </summary>
    private static void AppendCityQueueAndBuildMenu(
        StringBuilder sb,
        EmpireCompleteHumanView view,
        SettlementCompleteState s,
        string sName,
        PromptVerbosity v,
        bool compactMultiCity = false,
        PromptBudgetPolicy? policy = null,
        List<QueueTail>? queueTails = null)
    {
        if (s.ConstructionQueue.Count==0 && !ConstructionQueueTiming.Empty(s,view))
            sb.AppendLine("- **Active Construction Queue** unavailable");
        else if (s.ConstructionQueue.Count == 0)
        {
            bool hasActionableBuild = ActionAvailabilityEvaluator.HasAnyActionableCityConstruction(s, view);
            sb.AppendLine(hasActionableBuild
                ? "- **Active Construction Queue**: `[EMPTY — optional, may remain idle]`"
                : "- **Active Construction Queue**: `[EMPTY — No buildable items currently available; end_turn is NOT blocked]`");
        }
        else
        {
            sb.AppendLine($"- **Active Construction Queue ({s.ConstructionQueue.Count} item(s) | `city_queue`)**:");
            bool isHeadShared = s.ConstructionQueue.Count > 0 && ConstructionQueueTiming.IsParticipation(s.ConstructionQueue[0], view);
            long? cumTurns = 0;
            int renderedRows = 0;
            int baseMaxRows = PromptBudget.ResolveMaxQueueRows(v, policy);
            int maxRows = compactMultiCity
                ? Math.Min(baseMaxRows, policy?.IsHighCapacity == true ? 12 : 4)
                : baseMaxRows;
            StringBuilder? extra=queueTails!=null && CanShowTail(view,s,maxRows) ? new StringBuilder() : null;
            foreach (var q in s.ConstructionQueue)
            {
                var timing = ConstructionQueueTiming.For(q, s, view);
                int sharedActiveCities = timing.ActiveCities;
                bool isPart = timing.IsShared;
                cumTurns += timing.Turns;
                if (renderedRows >= maxRows && extra==null)
                {
                    continue;
                }
                string coord = q.TargetTileIndex >= 0 ? $" @ ({q.TargetColumn},{q.TargetRow})" : "";
                string overbuildTag = EnginePanelInspector.FormatQueuedOverbuildTag(s, q);
                string partTag = isPart
                    ? (q.QueueIndex == 0
                        ? $" [**ACTIVE SHARED — funding {ConstructionQueueTiming.RateText(s)} Ind/t**]"
                        : (sharedActiveCities == 0
                            ? " [**PAUSED SHARED — EMPIRE-WIDE STALLED: 0 Cities funding at `[0]`, `+0.0 Ind/t`!**]"
                            : " [**PAUSED SHARED — behind `[0]`, 0 Ind/t until moved to `[0]`**]"))
                    : (isHeadShared && q.QueueIndex > 0
                        ? " [Queued behind shared `[0]` — 0 Ind/t until `[0]` finishes]"
                        : string.Empty);
                string moneyBuy = q.QueueIndex==0 && BuyoutLedger.HasMoneyPrice(q, view)
                    ? $" | MoneyBuyout=`{BuyoutLedger.Price(q,BalanceReading.Money(view.Economy))}`"
                    : string.Empty;
                if(q.QueueIndex==0)moneyBuy+=BuyoutLedger.Influence(q,BalanceReading.Influence(view.Economy))+BuyoutAsOf.Stamp(view,s,q);
                string popBuy = q.QueueIndex==0 && BuyoutLedger.HasPopulationPrice(q) ? $", PopBuyout=`{BuyoutLedger.PopulationAmount(q):0.###}` Pop" : "";
                string queuedEffectTag = EnginePanelInspector.FormatQueuedNonMapEffectTag(q, s,
                    pollutionDisabled: EnginePanelInspector.IsPollutionDisabledInMatch(view),
                    allowLegacyDb: !ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20));
                if (queuedEffectTag.Length > PromptBudget.MaxQueueEffectChars)
                    queuedEffectTag = queuedEffectTag[..(PromptBudget.MaxQueueEffectChars - 3)].TrimEnd() + "...";
                string battleBlockTag = !string.IsNullOrWhiteSpace(q.FailureFlags) &&
                                        (q.FailureFlags.Contains("ConstructionInsideBattle", StringComparison.OrdinalIgnoreCase) ||
                                         q.FailureFlags.Contains("SettlementBesieged", StringComparison.OrdinalIgnoreCase))
                    ? $" [**PAUSED:`{q.FailureFlags}`**]"
                    : string.Empty;
                var target=renderedRows<maxRows ? sb : extra!;
                string scope;
                string pooled=timing.PooledTag();
                if(isPart && q.Category=="EmpireWideConstructionParticipation" && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20)){
                    scope=timing.ParticipationScope(view,s,q,out bool linked);
                    if(!linked)partTag="";
                    else if(q.QueueIndex==0 && !s.IsAbleToProduce)partTag=" [SHARED · city production unavailable]";
                    else if(q.QueueIndex==0 && SharedQueueRead.OpeningRates(view,s,q,timing,partTag.Length+pooled.Length) is {} rates)
                        (partTag,pooled)=rates;
                }else scope=ParticipationContext(q,timing,view.Economy?.FixedPointScale);
                target.AppendLine($"  - `[{q.QueueIndex}]` {OfficialEnglishLocalization.FormatDefinitionLabel(q.LocalizedName, q.DefinitionName)}{coord}{overbuildTag}{timing.SharedStatus(partTag)}{battleBlockTag}{BuyoutLedger.PurchaseStatus(q)} | `{timing.Progress}` Ind | **`{timing.Duration}`t**{pooled} (Cumul ~`{ConstructionQueueTiming.Label(cumTurns)}`t){timing.Observation}{moneyBuy}{popBuy}{queuedEffectTag}{scope}");
                if(renderedRows<maxRows)renderedRows++;
                else if(target.Length>ExtraQueueChars)extra=null;
            }
            if (s.ConstructionQueue.Count > renderedRows)
            {
                int omitted = s.ConstructionQueue.Count - renderedRows;
                string marker=$"  - *…+{omitted} more queued row(s) (total Cumul ETA ~`{ConstructionQueueTiming.Label(cumTurns)}`t; queue, `[0]` quotes only: `view_panel(tab=\"cities\",targetId=\"{s.SettlementGuid}:queue\")`)*";
                if(extra is {Length:>0} && queueTails!=null){
                    string lines=extra.ToString();
                    if(lines.Count(c=>c=='\n')==omitted && lines.Count(c=>c=='\r')==omitted*(Environment.NewLine.Length-1))
                        queueTails.Add(new(s,sb.Length,marker,lines[..^Environment.NewLine.Length]));
                }
                sb.AppendLine(marker);
            }
        }

        // Preserve the full menu for empty queues and the established short-queue layout. The
        // compact summary still links to view_panel or map_city. Above the per-city cap use the
        // deterministic Top-N-per-category list (same counts).
        bool queueEmptyOrShort = ConstructionQueueTiming.Empty(s,view) ||
                                 (s.ConstructionQueue.Count == 1 && ConstructionQueueTiming.For(s.ConstructionQueue[0], s, view).UseShortQueueLayout);
        var effectivePolicy = policy ?? PromptBudgetPolicy.Legacy80K;
        if (queueEmptyOrShort && v.Level == 0 && !compactMultiCity)
        {
            string fullMenu = effectivePolicy.IsHighCapacity
                ? EnginePanelInspector.FormatCitySelectableBuildMenu(s, view, maxCandidatesPerDistrict: null, categoryFilter: null, compactMode: false, pageNumber: 0, highCapacity: true, pageSize: null)
                : EnginePanelInspector.FormatCitySelectableBuildMenu(s, view, maxCandidatesPerDistrict: 5);
            if (fullMenu.Length > (effectivePolicy.IsHighCapacity ? 8_000 : 1_500))
                fullMenu = BuildCompactSettlementBuildMenuForPolicy(s, view, effectivePolicy);
            sb.AppendLine(fullMenu);
        }
        else if (!v.MinimalSettlements)
        {
            string compact = effectivePolicy.IsHighCapacity
                ? EnginePanelInspector.FormatCityCompactBuildSummary(s, view, highCapacity: true, maxDistricts: null, maxInfras: null, maxUnits: null)
                : EnginePanelInspector.FormatCityCompactBuildSummary(s, view);
            if ((compact.Length > effectivePolicy.ResolveMaxBuildMenuCharsPerCity() || v.Level >= 1 || compactMultiCity) &&
                s.AvailableConstructions.Count > 0)
                compact = BuildCompactSettlementBuildMenuForPolicy(s, view, effectivePolicy);
            sb.AppendLine(compact);
        }
        else
        {
            sb.AppendLine($"- **Build Options**: full catalog via `view_panel(tab=\"cities\", targetId=\"{s.SettlementGuid}\")` / `map_city(cityId=\"{s.SettlementGuid}\", previewItem=...)`.");
        }
    }
}
