using System.Diagnostics;
using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static string? ValidateSettlementAndEconomy(
        GameActionCommandDto cmd,
        EmpireCompleteHumanView view,
        Dictionary<string, string> p,
        string act,
        int worldW)
    {
        switch (act)
        {
            case EntityRename.Action:
                return PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) && EntityRename.Bound(view,p)
                    ? null : "ERROR [RenameUnavailable] Refresh the own entity ID and its current name choice.";
            case "remove_settlement_improvement":
                return ValidImprovementRemoval(view,cmd,out _)
                    ? null : "ERROR [ImprovementUnavailable] This city or its selected improvement changed. Check the city panel.";
            case "buyout_construction":
            {
                if (!ulong.TryParse(p.GetValueOrDefault("settlementGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong sGuid) || sGuid==0)
                    return "ERROR [MissingCityId] Choose the exact city ID.";
                var owned=view.Settlements.Where(c=>c.SettlementGuid==sGuid).Take(2).ToArray();
                if (owned.Length!=1)return "ERROR [InvalidCityId] Select one of your current cities.";
                var city=owned[0];
                string cur = p.GetValueOrDefault("currency") ?? "";
                if (!int.TryParse(p.GetValueOrDefault("constructionIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int qIdx) ||
                    qIdx>=city.ConstructionQueue.Count)
                    return city.Status!="City"
                        ? $"ERROR [CannotBuyoutOutpost] Settlement {sGuid} has status {city.Status}."
                        : "ERROR [EmptyQueue] Choose an existing row by its current zero-based index.";
                if (qIdx!=0)
                    return city.Status!="City"
                        ? $"ERROR [CannotBuyoutOutpost] Settlement {sGuid} has status {city.Status}."
                        : "ERROR [BuyoutCurrentOnly] Only the current construction can be bought.";
                var item=city.ConstructionQueue[qIdx];
                if (city.Status!="City" &&
                    !(city.Status=="Camp" && cur=="Influence" && item.Presentation?.InfluenceAllowed==true))
                    return $"ERROR [CannotBuyoutOutpost] Settlement {sGuid} has status {city.Status}.";
                bool current=PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion);
                if (item.QueueIndex!=qIdx || city.ConstructionQueue.Count(q=>q.QueueIndex==qIdx)!=1 ||
                    (current || p.ContainsKey("constructionId")) &&
                    (!ulong.TryParse(p.GetValueOrDefault("constructionId"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong key) ||
                     key==0 || key!=item.ConstructionId || city.ConstructionQueue.Count(q=>q.ConstructionId==key)!=1))
                    return "ERROR [BuyoutRowChanged] The selected queue identity could not be confirmed. Refresh this city.";
                if (item.Presentation?.Frozen==true && !(item.FailureFlags??"").Contains("Battle") &&
                    !(item.FailureFlags??"").Contains("Besieged"))
                {
                    string currentQuote=QueuePurchaseQuote(view,item,sGuid,p.GetValueOrDefault("currency")??"");
                    if (currentQuote.Length==0)
                        currentQuote=$" cityId={sGuid} [{item.QueueIndex}] {item.DefinitionName}{BuyoutLedger.PurchaseStatus(item)}";
                    return "ERROR [FrozenConstruction]"+currentQuote;
                }
                if (BuyoutLedger.Paused(item))
                {
                    var liveBattles = view.Military?.ActiveBattles?.Where(b => b != null && !b.IsFinished).ToList()
                        ?? new List<BattleCompleteState>();
                    string bNote = liveBattles.Count > 0
                        ? $" Active overlapping battle(s): {string.Join("; ", liveBattles.Take(2).Select(b => $"`battleId={b.BattleGuid}` ({b.BattleType} @ ({b.BattleColumn},{b.BattleRow}))"))}."
                        : " If a nearby battle just finished mid-turn, retry after the next simulation tick or next turn.";
                    return $"ERROR [BuyoutBlockedByActiveBattle]: Cannot buy out `{item.DefinitionName}` in {MapIdentity.Name(city.Name)} (`cityId={sGuid}`) while blocked by `FailureFlags={item.FailureFlags}` — HUMANKIND pauses buyouts and production inside an active Battle/Siege Arena until combat clears.{bNote}";
                }
                var population=CityReadings.Population(city);
                var moneyCost=BuyoutLedger.MoneyAmount(item);
                var treasury=BalanceReading.Money(view.Economy);
                if (cur is not ("Money" or "Influence" or "Population"))
                    return "ERROR [BuyoutMode] Supply one valid purchase currency.";
                if(current && item.Presentation is {} button &&
                    (button.FailureFlags!="None" || cur!="Population" && !button.InitialPopulationAffordable))
                    return "ERROR [BuyoutButtonUnavailable] Recheck this construction's initial population cost and current flags.";
                if(current && cur=="Population" && item.Presentation?.PopulationButtonVisible!=true)
                    return "ERROR [PopulationBuyoutUnavailable] No visible population buyout button for this construction.";
                if(current && cur=="Money" && item.Presentation==null)
                    return "ERROR [MoneyBuyoutUnavailable] No current construction quote.";
                if (cur.Equals("Influence",StringComparison.OrdinalIgnoreCase))
                {
                    if (item.Presentation==null || !BuyoutLedger.HasInfluencePrice(item))
                        return "ERROR [InfluenceBuyoutUnavailable]: The city does not offer an Influence price for this row.";
                    if (!item.Presentation.InfluenceAffordable)
                        return $"ERROR [InsufficientInfluence]: Requires {PurchaseNumber(BuyoutLedger.InfluenceAmount(item))} Influence. Current stock {PurchaseNumber(BalanceReading.Influence(view.Economy))}.";
                    break;
                }
                if (cur.Equals("Population", StringComparison.OrdinalIgnoreCase))
                {
                    string policy=BuyoutLedger.PopulationBlockCode(view);
                    if (policy.Length>0)
                        return $"ERROR [{policy}]: {EnginePanelInspector.FormatCityPopBuyoutPolicyTag(view).TrimStart(' ', '|')}.";
                    if (!BuyoutLedger.HasPopulationPrice(item))
                    {
                        string fallback=BuyoutLedger.HasMoneyPrice(item, view)?$" MoneyBuyout={moneyCost:0.###}.":"";
                        string flags=item.Presentation?.PopulationAllowed==false?" CanBeBoughtOutWithPopulation=False.":"";
                        return $"ERROR [PopulationBuyoutUnavailable]: No active Population quote for `{item.DefinitionName}`.{flags}{fallback}";
                    }
                    if (item.Presentation?.PopulationAffordable==false || !current && !BuyoutLedger.CanUsePopulation(item,population))
                        return $"ERROR [InsufficientPopulation]: {BuyoutLedger.Population(item,population)}. City population {CityReadings.Text(population)}.";
                }
                else
                {
                    bool isSharedParticipation = item.Category=="EmpireWideConstructionParticipation" ||
                        !string.IsNullOrWhiteSpace(item.DefinitionName) && view.WondersAndProjects.EmpireWideConstructions.Any(e=>
                            e.EmpireIndex==view.Meta.EmpireIndex && e.IsAllocated && e.ParticipationDefinitionName==item.DefinitionName);
                    if (!BuyoutLedger.HasMoneyPrice(item, view))
                    {
                        string itemLbl = OfficialEnglishLocalization.FormatDefinitionLabel(item.LocalizedName, item.DefinitionName);
                        bool popAvail = BuyoutLedger.HasPopulationPrice(item) &&
                            BuyoutLedger.PopulationBlockCode(view).Length==0 && BuyoutLedger.CanUsePopulation(item,population);
                        string popHint = popAvail
                            ? $" Population buyout (`mode=\"pop\"`) is available for `{BuyoutLedger.PopulationAmount(item):0.###}` Pop ({BuyoutLedger.Population(item,population)})."
                            : isSharedParticipation
                                ? " Check project membership before funding it from an eligible city via `city_queue(cityId, op=\"shared\", item=\"<ParticipationDefinitionName>\")`."
                                : " Check available currencies in the city queue.";
                        string code = isSharedParticipation ? "MoneyBuyoutNotAvailableForSharedProject" : "MoneyBuyoutNotAvailable";
                        string reasonText = isSharedParticipation
                            ? $"No active Money buyout is confirmed for the participation row {itemLbl}."
                            : $"Money buyout (`mode=\"money\"`) is not available for {itemLbl} in {MapIdentity.Name(city.Name)}.";
                        return $"ERROR [{code}]: {reasonText}{popHint}";
                    }
                    if (item.Presentation?.MoneyAffordable==false && (current || treasury>=moneyCost))
                        return "ERROR [MoneyBuyoutUnavailable]: The current city screen does not permit this purchase."+
                            QueuePurchaseQuote(view,item,sGuid,cur)+" Recheck obligations and the queue.";
                    if (!current && !BuyoutLedger.HasMoney(treasury, moneyCost))
                    {
                        return $"ERROR [InsufficientMoney]: Money buyout of `{item.DefinitionName}` costs `{moneyCost:0.###}` Money, but Treasury has `{CityReadings.Text(treasury)}` Money (short {CityReadings.Text(moneyCost - treasury)}). Recheck with view_panel(tab=\"cities\", targetId=\"{sGuid}:buyout\").";
                    }
                }
                break;
            }

            case "goto_and_settle":
            case "found_outpost":
            {
                if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19))
                    return ValidateSiteSelection(cmd,view);
                if (act=="goto_and_settle")return null;
                // Historical recordings only. New orders are evaluated by the game's site-specific validators.
                if (!int.TryParse(p.GetValueOrDefault("tileIndex"), out int tIdx))
                    return "ERROR [MissingCoordinates]: Valid `(x,y)` is required for `found_outpost`.";

                ulong.TryParse(p.GetValueOrDefault("armyGuid"), out ulong aGuid);
                var army=view.Military.OwnArmies.FirstOrDefault(a=>a.ArmyGuid==aGuid);
                if (army==null)return "ERROR [InvalidArmy]: Select the current owned army.";
                if (army.IsLocked==true)return "ERROR [ArmyLocked]: This army is busy.";
                var targetHex = view.Map.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == tIdx);

                var terr = (targetHex != null ? view.Map.ExploredTerritories.FirstOrDefault(t => t.TerritoryIndex == targetHex.TerritoryIndex) : null)
                    ?? (army != null ? view.Map.ExploredTerritories.FirstOrDefault(t => t.TerritoryIndex == army.TerritoryIndex) : null);

                if (terr != null)
                {
                    if (terr.OwnerEmpireIndex == null && terr.Claimed == true)
                        return $"ERROR [TerritoryAlreadyClaimed]: Territory #{terr.TerritoryIndex} is claimed. Owner unknown.";
                    if (terr.OwnerEmpireIndex >= 0)
                        return $"ERROR [TerritoryAlreadyClaimed]: Territory #{terr.TerritoryIndex} (`{MapIdentity.Name(terr.Name)}`) is already claimed by Empire #{terr.OwnerEmpireIndex} (`{terr.SettlementStatus}`)! Query `map_atlas(scope='unclaimed')`.";
                }

                if (targetHex != null)
                {
                    if (targetHex.IsWater)
                    {
                        return $"ERROR [CannotSettleOnWater]: Hex `({targetHex.Column},{targetHex.Row})` is a water hex — Outpost Camp Centers must be placed on a walkable land hex.";
                    }

                    if (!string.IsNullOrEmpty(targetHex.ResourceDepositName))
                    {
                        var appearedSet = LiveMapDatabase.BuildAppearedResourceSet(view);
                        // STRICT ANTI-CHEAT GATE: Only check IsResourceRevealed deposits so unrevealed future-era deposits (Coal/Oil/Uranium) are NEVER leaked!
                        if (LiveMapDatabase.IsResourceRevealed(targetHex.ResourceDepositName, appearedSet))
                        {
                            string rId = LiveMapDatabase.RevealedResourceId(targetHex.ResourceDepositName,appearedSet);
                            string rTitle = OfficialEnglishLocalization.ResolveOfficialTitle(rId) ?? rId;
                            var freeHexes = (view.Map.ExploredHexTiles ?? new List<HexTileCompleteState>())
                                .Where(h => h.TerritoryIndex == targetHex.TerritoryIndex &&
                                            !h.IsWater &&
                                            (h.NodeFlags?.Contains("Stoppable", StringComparison.OrdinalIgnoreCase) ?? false) &&
                                            string.IsNullOrEmpty(h.DistrictName) &&
                                            (string.IsNullOrEmpty(h.ResourceDepositName) || !LiveMapDatabase.IsResourceRevealed(h.ResourceDepositName, appearedSet)))
                                .OrderBy(h => LiveMapDatabase.EstimateWrappedHexDistance(targetHex.Column, targetHex.Row, h.Column, h.Row, worldW, view.Meta.WorldWrap))
                                .Take(4)
                                .Select(h => $"({h.Column},{h.Row})")
                                .ToList();
                            string freeHint = freeHexes.Count > 0 ? $" (e.g. `{string.Join("`, `", freeHexes)}`)" : "";
                            return $"ERROR [CannotSettleOnResourceDeposit]: Hex `({targetHex.Column},{targetHex.Row})` carries a revealed Resource Deposit (**{rTitle}**, `{rId}`) — in HUMANKIND (`ArmyActionFailureFlags.NoPOIAllowed`), an Outpost Camp Center cannot be placed directly on a Resource Deposit hex (your Outpost's 7-hex ring still claims adjacent deposits, and resource extractors are built on deposit hexes afterwards). Pass a deposit-free walkable land hex in Terr#{targetHex.TerritoryIndex}{freeHint} to `found_outpost`!";
                        }
                    }
                }
                break;
            }

            case "evolve_outpost_to_city":
            {
                if (!ulong.TryParse(p.GetValueOrDefault("settlementGuid"), out ulong sGuid))
                    return "ERROR [MissingOutpostId]: `outpostId` is required.";
                var camp = view.Settlements.FirstOrDefault(s => s.SettlementGuid == sGuid);
                if (camp == null) return $"ERROR [InvalidOutpostId]: `outpostId={sGuid}` not found.";
                if (camp.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
                    return $"ERROR [AlreadyCity]: `{MapIdentity.Name(camp.Name)}` is already a City.";
                if (ExpansionQuote.Current(view) && !ExpansionQuote.CanEvolve(view,camp))
                    return CampUpgradeQuote.Declined(view,camp);
                if (camp.EvolveCityAction != null && !camp.EvolveCityAction.IsAvailable)
                    return $"ERROR [OutpostNotReadyToUpgrade]: Cannot upgrade Outpost `{sGuid}` yet — `{camp.EvolveCityAction.FailureFlags}` (Status=`{camp.Status}`, Cost=`{ExpansionQuote.Price(camp.EvolveCityAction.CostExact, camp.EvolveCityAction.Cost)}` {camp.EvolveCityAction.CurrencyType}, InfStock=`{BalanceReading.Influence(view.Economy)?.ToString("0.###") ?? "unknown"}`).";
                break;
            }

            case "attach_territory_to_city":
            {
                if (!ulong.TryParse(p.GetValueOrDefault("citySettlementGuid"), out ulong cityGuid) ||
                    !ulong.TryParse(p.GetValueOrDefault("campSettlementGuid"), out ulong campGuid))
                    return "ERROR [MissingIds]: Both `cityId` and `outpostId` are required.";
                var city = view.Settlements.FirstOrDefault(s => s.SettlementGuid == cityGuid);
                var camp = view.Settlements.FirstOrDefault(s => s.SettlementGuid == campGuid);
                if (city == null || camp == null)
                    return "ERROR [InvalidSettlement]: `cityId` or `outpostId` not found among your settlements.";
                var matches=city.AttachableTerritories.Where(a=>a.TerritoryIndex==camp.MainTerritoryIndex).Take(2).ToArray();
                if (ExpansionQuote.Current(view))
                {
                    if (city.Status!="City" || camp.Status!="Camp" || camp.MainTerritoryIndex<0 ||
                        matches is not [var selected] || selected.CampSettlementGuid!=campGuid)
                        return "ERROR [CannotAttachOutpost]: Select a unique current city and outpost option.";
                    if (ExpansionQuote.AttachmentUnknown(view,selected))
                        return "ERROR [AttachmentUnknown] Refresh this city and outpost. "+ExpansionQuote.Format(view,selected);
                    if (!ExpansionQuote.CanAttach(view,selected))
                        return "ERROR [CannotAttachOutpost]: "+ExpansionQuote.Format(view,selected);
                    break;
                }
                var att=matches.FirstOrDefault();
                if (att != null && att.CanAttachNow!=true)
                    return $"ERROR [CannotAttachOutpost]: Cannot attach Terr#{camp.MainTerritoryIndex} to {MapIdentity.Name(city.Name)} — `{att.FailureFlags}` (Cost=`{ExpansionQuote.Price(att.AttachCostExact, att.AttachCost)}` Inf, Stock=`{BalanceReading.Influence(view.Economy)?.ToString("0.###") ?? "unknown"}`).";
                break;
            }

            case "detach_territory_from_city":
            {
                if (!ExpansionQuote.Current(view))break;
                if (!ulong.TryParse(p.GetValueOrDefault("citySettlementGuid"),out var cityId) ||
                    !int.TryParse(p.GetValueOrDefault("territoryIndex"),out var index) || index<0 ||
                    view.Settlements.FirstOrDefault(s=>s.SettlementGuid==cityId && s.Status=="City") is not {} source ||
                    source.MainTerritoryIndex==index || !source.AttachedTerritoryIndices.Contains(index) ||
                    source.DetachOptions.Where(d=>d.TerritoryIndex==index).Take(2).ToArray() is not [var entry])
                    return "ERROR [NotDetachable]: Choose a non-main territory listed on the selected city.";
                if (entry.CanDetachNow==null)
                    return "ERROR [DetachmentUnknown] Refresh the selected city's territory options. No current engine verdict.";
                if (entry.CanDetachNow!=true) return "ERROR [NotDetachable]: "+entry.FailureFlags+
                    MapOrderNotes.Captured(view,source,index);
                break;
            }

            case "adjust_workplace_population":
            {
                if (!ulong.TryParse(p.GetValueOrDefault("settlementGuid"), out ulong sGuid) || sGuid == 0)
                    return "ERROR [InvalidCityId]: choose a cityId from your own settlements.";
                var city = view.Settlements.FirstOrDefault(s => s.SettlementGuid == sGuid);
                if (city == null)
                    return $"ERROR [InvalidCityId]: `cityId={sGuid}` not found.";
                if (!city.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
                    return $"ERROR [NotACity]: `{MapIdentity.Name(city.Name)}` (`{city.SettlementGuid}`) has Status=`{city.Status}` — only Cities (`Status=City`) have specialist workplaces.";

                string cName = MapIdentity.Name(city.Name, $"City_{city.SettlementGuid}");
                if (CityReadings.Workforce(city.Workplaces) is not {} workforce)
                    return "ERROR [WorkforceUnavailable]: refresh the workforce panel before changing jobs.";
                int assignedTotal = workforce.Assigned;
                string wp = p.GetValueOrDefault("workplace") ?? "";
                string toWp = p.GetValueOrDefault("toWorkplace") ?? string.Empty;
                if (!int.TryParse(p.GetValueOrDefault("delta"), out int delta) || delta == int.MinValue)
                    return "ERROR [InvalidDelta]: supply an integer worker count.";
                if (delta == 0) return "ERROR [ZeroDelta]: supply a nonzero worker count.";
                if (delta<0)return "ERROR [InvalidDelta] Supply a positive worker count.";
                int amount = delta;
                if (wp.Length==0 || toWp.Length==0 ||
                    city.Workplaces.Count(w=>string.Equals(w.WorkplaceType,wp,StringComparison.OrdinalIgnoreCase))!=1 ||
                    city.Workplaces.Count(w=>string.Equals(w.WorkplaceType,toWp,StringComparison.OrdinalIgnoreCase))!=1)
                    return "ERROR [InvalidWorkplace] Select a listed source and destination.";
                if (city.Workplaces.Any(w => !(w.AssignedPopulation >= 0 && w.MaxSlots >= 0)) ||
                    city.UiInputs is { AssignedPopulation: >= 0 } ui && ui.AssignedPopulation != assignedTotal)
                    return "ERROR [WorkforceUnavailable] Refresh the workforce panel before changing jobs.";
                string wpSummary = string.Join(", ", city.Workplaces.Select(w => $"{w.WorkplaceType} {w.AssignedPopulation:F0}/{w.MaxSlots:F0}"));

                if (string.Equals(wp, toWp, StringComparison.OrdinalIgnoreCase))
                    return $"ERROR [SameWorkplace]: `job` and `toJob` are both `{wp}` — choose two distinct slots to move a worker.";
                bool isCaptured = !string.IsNullOrWhiteSpace(city.CityFlags) &&
                    (int.TryParse(city.CityFlags.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rawCityFlags)
                        ? rawCityFlags >= 0 && (rawCityFlags & 2) != 0
                        : city.CityFlags.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                            .Contains("Captured", StringComparer.OrdinalIgnoreCase));
                if (isCaptured &&
                    (string.Equals(toWp, "Industry", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(toWp, "Science", StringComparison.OrdinalIgnoreCase)))
                    return $"ERROR [CapturedCityWorkplaceBlocked]: Cannot move workers into `{toWp}` in {cName} (`cityId={sGuid}`) while `CityFlags.Captured` (`2`) is set — `OrderMoveWorkplacePopulation` (`ValidateOrderMoveWorkplacePopulation`, `CityFlags & 2`) allows only `Food` (`0`) or `Money` (`2`) destinations (blocks `Industry`=`1` and `Science`=`3`; note `CityFlags.Besieged` is bit `1`).";
                var srcSlot = city.Workplaces.FirstOrDefault(w => w.WorkplaceType.Equals(wp, StringComparison.OrdinalIgnoreCase));
                var dstSlot = city.Workplaces.FirstOrDefault(w => w.WorkplaceType.Equals(toWp, StringComparison.OrdinalIgnoreCase));
                if (srcSlot != null && srcSlot.AssignedPopulation > 0 && srcSlot.AssignedPopulation < amount)
                    return $"ERROR [SourceWorkplaceShort]: requested {amount}, only {srcSlot.AssignedPopulation} assigned to {wp}.";
                if (dstSlot != null && dstSlot.MaxSlots > dstSlot.AssignedPopulation && amount > dstSlot.MaxSlots - dstSlot.AssignedPopulation)
                    return $"ERROR [DestinationWorkplaceShort]: requested {amount}, only {dstSlot.MaxSlots - dstSlot.AssignedPopulation} open in {toWp}.";
                if (srcSlot != null && srcSlot.AssignedPopulation == 0f)
                    return $"ERROR [SourceWorkplaceEmpty]: `{wp}` in {cName} currently has `0/{srcSlot.MaxSlots:F0}` assigned workers (`[{wpSummary}]`). Pick a populated `job` slot as source.";
                if (dstSlot != null && dstSlot.AssignedPopulation >= dstSlot.MaxSlots)
                    return $"ERROR [DestinationWorkplaceFull]: `{toWp}` in {cName} is already full (`{dstSlot.AssignedPopulation:F0}/{dstSlot.MaxSlots:F0}`, `[{wpSummary}]`).";
                break;
            }

            case "merge_city":
            case "liberate_settlement":
            case "change_capital":
            case "set_assignment_policy":
            {
                string? adminErr = ValidateCityAdminOpPreflight(cmd, view, p, act);
                if (adminErr != null) return adminErr;
                break;
            }

            case "change_revolution_state":
                return "ERROR [ReadOnlyState]: The revolution state follows the simulation. It is not a player command.";

            case "settlement_procession":
            case "settlement_inquisition":
            case "settlement_banish":
            case "settlement_sacrifice":
            {
                if (!ulong.TryParse(p.GetValueOrDefault("settlementGuid"), out ulong sGuid))
                    return "ERROR [MissingCityId]: Valid `cityId` is required for `city_admin`.";
                var city = view.Settlements.FirstOrDefault(s => s.SettlementGuid == sGuid);
                if (city == null)
                    return $"ERROR [InvalidCityId]: `cityId={sGuid}` not found.";
                if (!city.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
                    return $"ERROR [NotACity]: {MapIdentity.Name(city.Name)} (`{sGuid}`) has Status=`{city.Status}` — settlement actions are only valid in Cities (`Status=City`).";

                string opLabel = act switch
                {
                    "settlement_procession" => "procession",
                    "settlement_inquisition" => "inquisition",
                    "settlement_banish" => "banish",
                    "settlement_sacrifice" => "sacrifice",
                    _ => act
                };
                var actDto=CityActionQuote.For(city,opLabel);
                if (actDto==null)
                    return $"ERROR [MissingCityAction]: No current `{opLabel}` action was reported for `cityId={sGuid}`. Recheck the city panel.";
                if (!actDto.IsAvailable)
                {
                    string cName = MapIdentity.Name(city.Name, $"City_{sGuid}");
                    string flags = string.IsNullOrWhiteSpace(actDto.FailureFlags) ? "Unavailable" : actDto.FailureFlags;
                    var terms=CityActionQuote.Read(view,city,opLabel)!;
                    var unlock=EnginePanelInspector.FormatCityAdminUnlockPrerequisite(actDto);
                    string reason=flags.Contains("ActionNotReady",StringComparison.OrdinalIgnoreCase)
                        ? $"`{opLabel}` is already active or on cooldown in this City. {terms.TimedEffect}"
                        : unlock.Length>0?$"`{opLabel}` {unlock}.":$"Check the current city conditions.";
                    if (opLabel=="procession" && flags.Contains("ActionNotReady",StringComparison.OrdinalIgnoreCase))
                        reason+=" Procession does NOT purge existing negative statuses.";
                    if (terms.Failure.Length>0)reason+=$" {terms.Failure} · {terms.Detail}.";
                    return AppendSettlementActionSummaryEcho(view, cmd, $"ERROR [SettlementActionUnavailable]: Cannot run `city_admin(op=\"{opLabel}\")` in {cName} (`cityId={sGuid}`) — EngineFailureFlags=`{flags}` (Cost={terms.Costs}). {reason}");
                }
                if (CityActionQuote.Read(view,city,opLabel) is { Failure.Length:>0 } quote)
                {
                    string cName=MapIdentity.Name(city.Name,$"City_{sGuid}");
                    return $"ERROR [{quote.Failure}]: `city_admin(op=\"{opLabel}\")` in {cName} (`cityId={sGuid}`) costs {quote.Costs}. {quote.Detail}.";
                }
                break;
            }

            case "buy_neighbour_territory":
            {
                if (!ulong.TryParse(p.GetValueOrDefault("settlementGuid"), out ulong recvGuid))
                    return "ERROR [MissingCityId]: Valid `cityId` is required for `city_admin(op=\"buy_territory\")`.";
                if (!int.TryParse(p.GetValueOrDefault("territoryIndex"), out int tIdx))
                    return "ERROR [MissingTerritoryId]: Valid `territoryId` is required for `city_admin(op=\"buy_territory\")`.";
                var city = view.Settlements.FirstOrDefault(s => s.SettlementGuid == recvGuid);
                if (city == null)
                    return $"ERROR [InvalidCityId]: `cityId={recvGuid}` not found.";
                if (!city.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
                    return $"ERROR [NotACity]: `{MapIdentity.Name(city.Name)}` (`{recvGuid}`) has Status=`{city.Status}` — `buy_territory` requires a City (`Status=City`).";

                string cName = MapIdentity.Name(city.Name, $"City_{recvGuid}");
                var pt = city.PurchasableTerritories?.FirstOrDefault(x => x.TerritoryIndex == tIdx);
                if (pt != null)
                {
                    if (!pt.CanBuyNow)
                    {
                        bool isActionLocked = pt.FailureFlags?.Contains("ActionLocked", StringComparison.OrdinalIgnoreCase) ?? false;
                        if (isActionLocked)
                        {
                            return $"ERROR [BuyTerritoryUnavailable]: Cannot buy Terr#{tIdx} into **{cName}** — EngineFailureFlags=`{pt.FailureFlags}` (the `BuyNeighbourSettlementWithMoney` empire action is **not unlocked** for your empire — inspect active unlocks via `view_panel(tab=\"research\"|\"civics\"|\"rules\")`; this is an engine action-unlock gate, NOT a Money or Influence price shortfall, and a missing quote is not evidence of a free purchase; Treasury=`{view.Economy.MoneyStock:F1}` Money). To acquire territories without this unlock, claim unclaimed land via `found_outpost`, negotiate via diplomacy/demands/war surrender, or use an Expansionist culture's `expansionist_annex`.";
                        }
                        string costPart = $"Cost=`{ExpansionQuote.Price(pt.CostExact,pt.Cost)}` Money, ";
                        return $"ERROR [BuyTerritoryUnavailable]: Cannot buy Terr#{tIdx} into **{cName}** — EngineFailureFlags=`{pt.FailureFlags}` ({costPart}Treasury=`{view.Economy.MoneyStock:F1}` Money).";
                    }
                    break;
                }

                var terr = view.Map.ExploredTerritories.FirstOrDefault(t => t.TerritoryIndex == tIdx);
                string candList = city.PurchasableTerritories != null && city.PurchasableTerritories.Count > 0
                    ? string.Join(", ", city.PurchasableTerritories.Select(x =>
                        $"Terr#{x.TerritoryIndex}(CanBuy={x.CanBuyNow}, Cost={ExpansionQuote.Price(x.CostExact,x.Cost)}, Flags={x.FailureFlags})"))
                    : "None";
                if (terr != null && MapIdentity.Unclaimed(terr))
                {
                    var seenHexes = view.Map?.ExploredHexTiles?.Where(h => h != null && h.TerritoryIndex == tIdx).ToList();
                    if (seenHexes is { Count: > 0 } && seenHexes.All(h => h.IsWater))
                    {
                        return $"ERROR [TerritoryWaterOnly]: Terr#{tIdx} (`{MapIdentity.Name(terr.Name)}`) has only water hexes among your {seenHexes.Count} explored tiles (WaterOnlyObserved; ocean/sea territories cannot be purchased via `buy_territory`, and unexplored tiles, if any, remain unknown). Eligible adjacent foreign territories for {cName}: [{candList}].";
                    }
                    return $"ERROR [TerritoryUnclaimed]: Terr#{tIdx} (`{MapIdentity.Name(terr.Name)}`) is unclaimed neutral land — use `found_outpost` with an Army (not `buy_territory`, which only buys eligible adjacent foreign territories). Eligible adjacent foreign territories for {cName}: [{candList}].";
                }
                if (terr != null && terr.OwnerEmpireIndex == view.Meta.EmpireIndex)
                {
                    return $"ERROR [TerritoryAlreadyOwned]: Terr#{tIdx} already belongs to your empire.";
                }
                string terrDesc = terr != null
                    ? $"Terr#{tIdx} `{MapIdentity.Name(terr.Name)}` (Owner={MapIdentity.Owner(terr, compact:true)}, Status=`{MapIdentity.Status(terr)}`)"
                    : $"Terr#{tIdx}";
                return $"ERROR [BuyTerritoryNotEligible]: {terrDesc} is not currently eligible for foreign territory buyout by **{cName}** (Treasury=`{view.Economy.MoneyStock:F1}` Money; `buy_territory` cannot buy a foreign City's main territory [`TerritoryHoldMainDistrict`] and requires the engine's foreign-territory buyout conditions). Eligible candidates in `view_panel(tab=\"cities\", targetId=\"{recvGuid}\")`: [{candList}].";
            }

            case "unclaim_wonder":
                return ValidateCityAdminOpPreflight(cmd,view,p,act);
            case "cancel_camp":
            case "cancel_empire_wide_construction":
                return "ERROR [UnsupportedPlayerAction] No matching player operation is available.";

            case "buyout_available_construction":
            {
                bool positioned=p.ContainsKey("tileIndex");
                if (!ulong.TryParse(p.GetValueOrDefault("settlementGuid"),out var id) || id==0 ||
                    p.GetValueOrDefault("currency") is not ("Money" or "Influence" or "Population") ||
                    positioned && (!int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,
                        CultureInfo.InvariantCulture,out var site) || !PurchaseSite(view,id,site)))
                    return "ERROR [PurchaseSite] Check the selected city, currency and any supplied site.";
                if (p.ContainsKey("review"))
                {
                    var option=OutpostPurchase.Match(view,p,out var city);
                    if (option==null)return "ERROR [DepositQuoteChanged] Refresh this deposit.";
                    string currency=p["currency"];
                    var reviewTown=view.Settlements?.Where(s=>s!=null && s.SettlementGuid==city).Take(2).ToArray();
                    if (reviewTown is [var uniqueTown])
                    {
                        var reviewAc=uniqueTown.AvailableConstructions?
                            .Where(a=>a!=null && a.DefinitionName==p.GetValueOrDefault("constructibleName"))
                            .Take(2).ToArray();
                        string alternative=DepositRecovery.ForTile(view,uniqueTown,option);
                        if (reviewAc is [var uniqueAc] && CatalogBuyoutRules.EvaluateChannelEligible(uniqueAc,currency)==false)
                        {
                            var derivedFlags=CatalogBuyoutRules.ComputeDerivedBuyoutFailureFlags(uniqueAc,currency);
                            string flagText=derivedFlags.Count>0 ? $" DerivedFlags=[{string.Join(", ",derivedFlags)}]." : "";
                            return $"ERROR [DirectBuyoutChannelBlocked] Direct {currency} buyout is not allowed for `{uniqueAc.DefinitionName}` in settlement {id} under native settlement UI rules.{flagText} No order sent."+alternative;
                        }
                        if (OccupationReading.Captured(uniqueTown) && currency is "Money" or "Population")
                            return $"ERROR [DirectBuyoutChannelBlocked] Direct {currency} buyout is blocked on captured city {id} (CityFlags.Captured; IsAbleToProduce={uniqueTown.IsAbleToProduce}). No order sent.";
                        if (uniqueTown.Status is "Camp" or "BeingSettled" or "Evolving" && currency is "Money" or "Population")
                            return $"ERROR [DirectBuyoutChannelBlocked] {uniqueTown.Status} does not allow {currency} buyout. No order sent."+alternative;
                        if (option.PurchaseChecks!=null && DepositPermission.Read(uniqueTown,option).Currency(currency)!=true)
                            return "ERROR [DepositBuyoutUnavailable] No confirmed settlement and site permission. "+
                                DepositCurrencyReadout(view,option,city,currency)+" No order sent."+alternative;
                    }
                    // The captured native validator was given this exact site, definition and currency.
                    // An unavailable validator carries no verdict. Do not substitute an affordability rule.
                    if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19) &&
                        DepositPermit(option,currency)==false)
                        return "ERROR [DepositBuyoutUnavailable] Last observed native check declined this option. "+
                            DepositCurrencyReadout(view,option,city,currency)+" No order sent.";
                    return null;
                }
                string? item=p.GetValueOrDefault("constructibleName");
                var own=view.Settlements.FindAll(s=>s.SettlementGuid==id);
                if (string.IsNullOrWhiteSpace(item) || own.Count!=1 ||
                    own[0].AvailableConstructions?.Count(a=>a.DefinitionName==item)!=1 ||
                    own[0].AvailableConstructions.Single(a=>a.DefinitionName==item).IsPositionable!=positioned)
                    return "ERROR [ConstructionNotListed] Match the current item and its site requirement.";
                var acRow=own[0].AvailableConstructions.Single(a=>a.DefinitionName==item);
                string directCurrency=p["currency"];
                if (positioned && DirectDistrictConflict(view,own[0],item,p["tileIndex"],directCurrency) is {} conflict)
                    return conflict;
                if (CatalogBuyoutRules.EvaluateChannelEligible(acRow,directCurrency)==false)
                {
                    var derivedFlags=CatalogBuyoutRules.ComputeDerivedBuyoutFailureFlags(acRow,directCurrency);
                    string flagText=derivedFlags.Count>0 ? $" DerivedFlags=[{string.Join(", ",derivedFlags)}]." : "";
                    return $"ERROR [DirectBuyoutChannelBlocked] Direct {directCurrency} buyout is not allowed for `{item}` in settlement {id} under native settlement UI rules.{flagText} No order sent.";
                }
                break;
            }

            case "invest_resource_deposit":
            {
                if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
                {
                    if (PowerInvestorRules.Match(view,p)!=null)return null;
                    if (PowerInvestorRules.Scoped(view) && int.TryParse(p.GetValueOrDefault("tileIndex"),
                        NumberStyles.None,CultureInfo.InvariantCulture,out int tile))
                    {
                        var row=view.EraAndCulture.PowerInvestor.Deposits.Find(q=>q.TileIndex==tile);
                        if (row!=null && PowerInvestorRules.Price(row) is decimal price &&
                            PowerInvestorRules.Balance(view) is decimal available && price>available)
                            return FormattableString.Invariant($"ERROR [InvestmentChanged] Current price {price:G29} Influence exceeds available stock {available:G29}.");
                    }
                    return "ERROR [InvestmentChanged] Refresh your Power Investor choices.";
                }
                bool isMerchant = string.Equals(view.EraAndCulture.AffinityOrientation, "Merchant", StringComparison.OrdinalIgnoreCase);
                if (isMerchant)
                {
                    var aff = view.EraAndCulture.AffinityStatus;
                    if (aff != null && aff.Count > 0)
                    {
                        if (aff.TryGetValue("CooldownTurns", out string? cdStr) && int.TryParse(cdStr, out int cdTurns) && cdTurns > 0)
                            return $"ERROR [AffinityAbilityOnCooldown]: Merchant `Power Investor` is on cooldown (`{cdTurns}` turns remaining).";
                        if (aff.TryGetValue("FailureFlags", out string? empFlags) &&
                            !string.IsNullOrWhiteSpace(empFlags) &&
                            !empFlags.Equals("None", StringComparison.OrdinalIgnoreCase))
                        {
                            string costStr = aff.TryGetValue("InfluenceCost", out string? ic) ? ic : (aff.TryGetValue("MoneyCost", out string? mc) ? mc : "?");
                            return $"ERROR [AffinityAbilityUnavailable]: Merchant `Power Investor` is currently unavailable — EngineFailureFlags=`{empFlags}` (InfluenceCost=`{costStr}`, Stock=`{view.Economy.InfluenceStock:F0}`).";
                        }
                    }
                }

                if (int.TryParse(p.GetValueOrDefault("tileIndex"), out int depTile) && depTile >= 0)
                {
                    int dx = depTile % worldW;
                    int dy = depTile / worldW;
                    var appeared = LiveMapDatabase.BuildAppearedResourceSet(view);
                    var allRevealed = LiveMapDatabase.CollectAllRevealedDeposits(view, appeared);
                    var depDto = allRevealed.FirstOrDefault(d => d.TileIndex == depTile);
                    var depTerr = depDto != null
                        ? view.Map.ExploredTerritories.FirstOrDefault(t => t.TerritoryIndex == depDto.TerritoryIndex)
                        : null;

                    // STRICT ANTI-CHEAT GATE: Never reveal hidden future-era deposits!
                    if (depDto == null || !LiveMapDatabase.IsResourceRevealed(depDto.ResourceName, appeared))
                        return $"ERROR [NoRevealedDepositAtHex]: Hex `({dx},{dy})` does not have an explored, revealed resource deposit. Query `map_pins(type=\"luxuries\")` or `map_pins(type=\"strategics\")` for valid deposit coordinates.";

                    if (depTerr != null && MapIdentity.Unclaimed(depTerr))
                        return $"ERROR [DepositInUnclaimedTerritory]: Deposit at `({dx},{dy})` lies in unclaimed Terr#{depTerr.TerritoryIndex} (no Settlement owns it). Claim or settle the territory first, or target a deposit inside an owned City/Outpost, peaceful foreign Major territory, or contacted Minor territory.";

                    // Patrol #106 (FB#62): OrderResourceDepositInvestment[Buyout] requires engine DepositIndex >= 0 on Bridge <= v0.6.3.
                    // Bridge v0.6.4+ resolves DepositIndex directly from tileIndex via SettlementAndEconomyOrders.
                    if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 4) &&
                        (!p.TryGetValue("depositIndex", out string? depIdxStr) || !int.TryParse(depIdxStr, out int depIdx) || depIdx < 0))
                    {
                        return $"ERROR [DepositIndexUnavailableOnBridgeV063]: Revealed deposit at `({dx},{dy})` cannot be targeted by `merchant_power_investor` (`OrderResourceDepositInvestmentBuyout`) on Bridge v0.6.3 because Bridge v0.6.3 omitted the engine's global `DepositIndex` (`ResourceDepositIndex=-1`) — queue/buyout extractors via `city_queue` / `city_buyout` instead.";
                    }

                    bool wantsBuyout = string.Equals(p.GetValueOrDefault("buyout"), "true", StringComparison.OrdinalIgnoreCase);
                    if (wantsBuyout && view.Economy.Resources.Count > 0)
                    {
                        string norm = OfficialEnglishLocalization.NormalizeInternalResourceId(depDto.ResourceName);
                        bool unlocked = view.Economy.Resources.Any(r =>
                            r.IsExtractionUnlocked==true && r.HaveGodAccess!=true &&
                            OfficialEnglishLocalization.NormalizeInternalResourceId(r.Name).Equals(norm, StringComparison.OrdinalIgnoreCase));
                        if (!unlocked)
                        {
                            string rTitle = OfficialEnglishLocalization.ResolveOfficialTitle(depDto.ResourceName, depDto.LocalizedResourceName) ?? norm;
                            return $"ERROR [ResourceExtractionLocked]: Cannot build Extractor on unextracted **{rTitle}** (`{norm}`) at `({dx},{dy})` because its extraction technology is not yet unlocked.";
                        }
                    }
                }
                break;
            }
        }
        return null;
    }

    /// <summary>
    /// Patrol #136 (FB#5/#6/#7): Enriches opaque `OrderArmySettle` / `OrderGoToAndSettle` `Invalid` rejections
    /// (when Bridge omits per-order `EngineDiagnostics`) with live factual army/territory/hex state and nearby
    /// alternative stoppable land hexes in the same territory — strictly FoW-pure (NEVER peeks at hidden deposits).
    /// </summary>
    internal static string FormatFoundOutpostFailureDiagnostics(
        GameActionCommandDto cmd,
        string rawMsg,
        EmpireCompleteHumanView view)
    {
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19))return rawMsg;
        int worldW = Math.Max(1, view.Meta.WorldWidth);
        ulong.TryParse(cmd.Parameters.GetValueOrDefault("armyGuid"), out ulong aGuid);
        int.TryParse(cmd.Parameters.GetValueOrDefault("tileIndex"), out int tileIdx);
        var army = aGuid > 0UL ? view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == aGuid) : null;
        if (tileIdx <= 0 && army != null) tileIdx = army.TileIndex;
        var targetHex = tileIdx >= 0 ? view.Map.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == tileIdx) : null;
        int? terrIdx = targetHex?.TerritoryIndex ?? army?.TerritoryIndex;
        var terr = terrIdx is int tid && tid >= 0 ? view.Map.ExploredTerritories.FirstOrDefault(t => t.TerritoryIndex == tid) : null;

        // Match 6 Patrol #18 (FB#16): Even when Bridge emits EngineDiagnostics=TerritoryAlreadyClaimed,
        // reconcile against the live (refreshed) viewer territory state so simultaneous-turn rival claims
        // explain the exact live claimant/status immediately — strictly FoW-safe (never reveal AdminCenter
        // coordinates if that hex is still under unexplored cloud).
        if (rawMsg.Contains("TerritoryAlreadyClaimed", StringComparison.OrdinalIgnoreCase))
        {
            if (terr != null && terr.OwnerEmpireIndex >= 0)
            {
                string terrName = MapIdentity.Name(terr.Name, $"Terr#{terr.TerritoryIndex}");
                string ownerLabel = terr.OwnerEmpireIndex == view.Meta.EmpireIndex
                    ? $"YOUR empire (Empire #{terr.OwnerEmpireIndex})"
                    : OfficialEnglishLocalization.FormatEmpireActorLabel(view, terr.OwnerEmpireIndex.Value);
                string statusLabel = string.IsNullOrWhiteSpace(terr.SettlementStatus) ? "Claimed" : terr.SettlementStatus;
                bool adminExplored = terr.AdminCenterTileIndex >= 0 &&
                                     (view.Map.ExploredHexTiles?.Any(h => h.TileIndex == terr.AdminCenterTileIndex) ?? false);
                string adminClause = adminExplored
                    ? $", AdminCenter=`({terr.AdminCenterTileIndex % worldW},{terr.AdminCenterTileIndex / worldW})`" +
                      (terr.SettlementGuid > 0UL ? $", settlementId=`{terr.SettlementGuid}`" : string.Empty)
                    : ", outpost/settlement location under unexplored cloud";
                return $"{rawMsg} [LiveTerritoryState: Terr#{terr.TerritoryIndex} `{terrName}` is now **CLAIMED** by {ownerLabel} (`Status={statusLabel}`{adminClause}) — in simultaneous-turn play, another empire can claim an unclaimed territory mid-turn after your turn-start snapshot. Your live map/HUD has been refreshed to reflect this claim; do NOT retry `found_outpost` in Terr#{terr.TerritoryIndex} — pick another unclaimed territory via `map_atlas(scope=\"unclaimed\")`, or scout/contest the outpost if hostile.]";
            }

            string tLabel = terrIdx is int labelTid && labelTid >= 0 ? $"Terr#{labelTid}" : "This territory";
            return $"{rawMsg} [LiveTerritoryState: {tLabel} was just claimed mid-turn by another empire in simultaneous-turn play (or contains an active outpost/settlement not yet propagated into the prior snapshot) — do NOT retry `found_outpost` here; re-check `map_atlas(scope=\"unclaimed\")` and reroute to another unclaimed territory, or scout/contest the claimant's outpost if hostile.]";
        }

        if (rawMsg.Contains("EngineDiagnostics:", StringComparison.OrdinalIgnoreCase))
            return rawMsg;

        var liveParts = new List<string>();
        if (army != null)
        {
            float? mpRatio = HumankindArena.CliHost.EnginePanelInspector.RemainingMovement(army);
            liveParts.Add($"Army=`{army.ArmyGuid}` @({army.Column},{army.Row}) MP=`{mpRatio * army.MovementSpeed:0.0}/{army.MovementSpeed:0.0}` Locked=`{army.IsLocked}` OnWater=`{army.IsOnWater}` Trespassing=`{army.IsTrespassing}`");
        }
        if (terr != null)
        {
            string owner = MapIdentity.Owner(terr, compact:true);
            liveParts.Add($"Terr#{terr.TerritoryIndex} `{MapIdentity.Name(terr.Name)}` Owner=`{owner}`");
        }
        if (targetHex != null)
        {
            liveParts.Add($"TargetHex=`({targetHex.Column},{targetHex.Row})` ({targetHex.TerrainType}, Elev={targetHex.Elevation}, Stoppable={(targetHex.NodeFlags?.Contains("Stoppable", StringComparison.OrdinalIgnoreCase) ?? false)})");
        }

        string altHint = string.Empty;
        if (targetHex != null && terr != null && MapIdentity.Unclaimed(terr))
        {
            var appearedSet = LiveMapDatabase.BuildAppearedResourceSet(view);
            var altHexes = (view.Map.ExploredHexTiles ?? new List<HexTileCompleteState>())
                .Where(h => h.TerritoryIndex == targetHex.TerritoryIndex &&
                            h.TileIndex != targetHex.TileIndex &&
                            !h.IsWater &&
                            (h.NodeFlags?.Contains("Stoppable", StringComparison.OrdinalIgnoreCase) ?? false) &&
                            string.IsNullOrEmpty(h.DistrictName) &&
                            string.IsNullOrEmpty(h.NaturalWonderName) &&
                            (string.IsNullOrEmpty(h.ResourceDepositName) || !LiveMapDatabase.IsResourceRevealed(h.ResourceDepositName, appearedSet)))
                .OrderBy(h => LiveMapDatabase.EstimateWrappedHexDistance(targetHex.Column, targetHex.Row, h.Column, h.Row, worldW, view.Meta.WorldWrap))
                .ThenBy(h => h.TileIndex)
                .Take(4)
                .Select(h => $"({h.Column},{h.Row})")
                .ToList();
            if (altHexes.Count > 0)
                altHint = $" Try a different walkable land hex in Terr#{targetHex.TerritoryIndex} (e.g. `{string.Join("`, `", altHexes)}`).";
        }

        string liveTag = liveParts.Count > 0 ? $" [LiveSettleContext: {string.Join(" | ", liveParts)}]" : string.Empty;
        return $"{rawMsg}{liveTag} Note: Regular Era 1+ land armies (including Scouts) CAN found Outposts via `found_outpost` (do NOT use `army_upkeep(op=\"settler_found\")`, which requires late-game Settler-tag units). When Influence, MP, and unclaimed ownership are all satisfied, an engine rejection is typically **tile-specific** — HUMANKIND forbids placing an Outpost Camp Center on restricted tiles (occupied/impassable tiles, Minor Faction spawn points, or tiles disallowed by `ConstructibleHelper.IsTerrainValid` / `NoPOIAllowed`).{altHint}";
    }
}
