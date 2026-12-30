using System.Diagnostics;
using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Use exactly the same aliases against frozen decision labels and live queue rows.
    internal static bool QueuedBuyoutNameMatches(string definition,string? localized,string itemQuery)
    {
        string title = OfficialEnglishLocalization.ResolveOfficialTitle(definition,localized) ?? definition;
        return definition.Equals(itemQuery,StringComparison.OrdinalIgnoreCase) ||
               title.Equals(itemQuery,StringComparison.OrdinalIgnoreCase) ||
               (!string.IsNullOrWhiteSpace(localized) && localized.Equals(itemQuery,StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeJobSlot(string? raw) =>
        (raw ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "food" or "farmer" or "farmers" => "Food",
            "industry" or "worker" or "workers" => "Industry",
            "money" or "trader" or "traders" => "Money",
            "science" or "researcher" or "researchers" => "Science",
            _ => string.Empty
        };

    private static (string? Error, GameActionCommandDto? Cmd)? TryTranslateEconomyAndSocietyCommand(
        string callId,
        string lowerTool,
        Dictionary<string, string> args,
        EmpireCompleteHumanView view,
        Dictionary<string, string> p,
        int worldW)
    {
        bool TryResolveCoordTile(out int tileIndex, out string? coordErr) =>
            TryResolveCoordTileStatic(args, view, worldW, out tileIndex, out coordErr);

        string bridgeAction;
        switch (lowerTool)
        {
            case "map_ping":
                return TranslateMapPing(callId,args,view);
            case "rename_entity":
            {
                if (!PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) || args.Count != 4 ||
                    !args.TryGetValue("kind",out var kind) || !args.TryGetValue("entityId",out var id) ||
                    !args.TryGetValue("name",out var raw) || EntityRename.Input(raw) is not string name ||
                    !args.TryGetValue("confirm",out var confirm) || !bool.TryParse(confirm,out bool yes) || !yes ||
                    EntityRename.Find(view,kind,id) is not EntityRenameChoiceDto selected)
                    return ("ERROR [RenameSelection] Choose a listed own type and ID, a nonblank name without % and confirm=true.",null);
                p["kind"]=kind;
                p["entityGuid"]=id;
                p["name"]=name;
                p["confirm"]="true";
                p[EntityRename.Field]=EntityRename.Identity(selected);
                bridgeAction=EntityRename.Action;
                break;
            }

            case "advance_era":
            {
                if (!bool.TryParse(args.GetValueOrDefault("defer"),out var defer))
                    return ("ERROR [CultureConfirmationRequired] Set defer=true to reserve or false to confirm.",null);
                bool transcend=false;
                if (args.TryGetValue("transcend",out var tr) && !bool.TryParse(tr,out transcend))
                    return ("ERROR [InvalidTranscend] Use a boolean for transcend.",null);
                if (args.ContainsKey("factionName") && args.ContainsKey("culture") ||
                    transcend && (args.ContainsKey("culture") || args.ContainsKey("factionName")))
                    return ("ERROR [AmbiguousCulture] Select one culture or explicitly choose transcend.",null);
                var faction=transcend?view.EraAndCulture?.CurrentFactionName:
                    (args.GetValueOrDefault("culture") ?? args.GetValueOrDefault("factionName"))?.Trim();
                if (string.IsNullOrWhiteSpace(faction))
                    return ("ERROR [MissingCulture] Select an available culture ID or transcend=true with a known current culture.",null);
                bridgeAction=transcend?"transcend_culture":defer?"adopt_culture":"evolve_culture";
                p["factionName"]=faction;
                p["confirm"]=defer?"false":"true";
                break;
            }

            case "resolve_event":
            {
                if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19) &&
                    args.Keys.Any(key=>key is not ("eventId" or "choice")))
                    return ("ERROR [InvalidEventArguments]: Only the current eventId and one choice are accepted.",null);
                string evId = (args.GetValueOrDefault("eventId") ?? string.Empty).Trim();
                string ch = (args.GetValueOrDefault("choice") ?? "").Trim();
                if (evId=="" || ch=="")return ("ERROR [EventChoiceRequired]: Supply the current eventId and an explicit choice.",null);
                if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
                    return TranslatePlayerEvent(callId,evId,ch,view);
                if (evId.StartsWith("osmosis:", StringComparison.OrdinalIgnoreCase))
                {
                    bridgeAction = "resolve_osmosis_event";
                    string rawIdxStr = evId["osmosis:".Length..].Trim();
                    if (int.TryParse(rawIdxStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int listIdx) &&
                        listIdx >= 0 && listIdx < view.CultureAndCivics.ActiveOsmosisEvents.Count)
                    {
                        var osmDto = view.CultureAndCivics.ActiveOsmosisEvents[listIdx];
                        int engineIdx = osmDto.PoolAllocationIndex is int oldIndex && oldIndex>=0 ? oldIndex : listIdx;
                        p["eventIndex"] = engineIdx.ToString(CultureInfo.InvariantCulture);
                    }
                    else
                    {
                        p["eventIndex"] = rawIdxStr;
                    }
                    p["decision"] = ch.Equals("discard", StringComparison.OrdinalIgnoreCase) || ch == "1" ? "discard" : "purchase";
                }
                else
                {
                    bridgeAction = "choose_narrative_event";
                    p["eventGuid"] = evId;
                    p["choiceIndex"] = ch;
                }
                break;
            }

            case "claim_wonder":
                bridgeAction = "claim_wonder";
                if (args.Count!=1 || !args.TryGetValue("wonder",out var wonderName) ||
                    string.IsNullOrWhiteSpace(wonderName) || wonderName!=wonderName.Trim())
                    return ("ERROR [WonderSelection] Supply only wonder with its exact DefinitionName.",null);
                p["wonderName"] = wonderName;
                break;

            case "use_affinity":
            {
                // Batch 2 (P0-B): fixed ability -> target contract (static schema, no enabled toggle param).
                var affTranslation = TranslateUseAffinityCommand(args, view, p, worldW);
                if (affTranslation.Error != null) return (affTranslation.Error, null);
                string curOrient = view.EraAndCulture.AffinityOrientation ?? string.Empty;
                if (affTranslation.BridgeAction == "invest_resource_deposit" &&
                    !string.IsNullOrEmpty(curOrient) && !curOrient.Equals("Merchant", StringComparison.OrdinalIgnoreCase))
                    return ($"ERROR [AffinityOrientationMismatch]: `merchant_power_investor` requires `Merchant` Affinity, but your current Culture Affinity is `{curOrient}`.", null);
                bridgeAction = affTranslation.BridgeAction!;
                break;
            }

            case "city_buyout":
            {
                if (args.Keys.Any(k=>string.Equals(k,"constructionId",StringComparison.OrdinalIgnoreCase)))
                    return ("ERROR [UnexpectedSettlementParameter] Select a queued item by index or name.",null);
                bridgeAction = "buyout_construction";
                string cIdStr = (args.GetValueOrDefault("cityId") ?? string.Empty).Trim();
                p["settlementGuid"] = cIdStr;
                string mode = (args.GetValueOrDefault("mode") ?? string.Empty).Trim();
                p["currency"] = mode.ToLowerInvariant() switch
                {
                    "pop" or "population"=>"Population", "influence"=>"Influence", "money"=>"Money", _=>""
                };
                if (p["currency"]=="")return ("ERROR [BuyoutMode]: Choose money, pop or influence.",null);
                if (args.TryGetValue("available",out string? choose))
                {
                    if (!bool.TryParse(choose,out var available))
                        return ("ERROR [BuyoutSelection] Use true or false for available.",null);
                    if (available)
                    {
                        if (args.ContainsKey("index"))return ("ERROR [BuyoutIndex] Direct purchases have no queue position.",null);
                        int? site=null;
                        if (args.ContainsKey("x") || args.ContainsKey("y"))
                        {
                            if (!TryResolveCoordTile(out int position,out string? siteErr))
                                return (siteErr ?? "ERROR [PurchaseSite] Supply a complete target tile.",null);
                            site=position;
                        }
                        var direct=DirectPurchase(view,p,cIdStr,args.GetValueOrDefault("item"),site,p["currency"],false);
                        if (direct.Error!=null)return (direct.Error,null);
                        bridgeAction=direct.BridgeAction!;
                        break;
                    }
                }
                int? explicitIdx = ToolSessionContext.TryParseOptionalInt(args, "index");
                string itemQuery = (args.GetValueOrDefault("item") ?? string.Empty).Trim();
                if (args.ContainsKey("index") && (explicitIdx==null || explicitIdx<0))
                    return ("ERROR [BuyoutIndex]: Invalid queue position. Recheck the current queue.",null);
                if (itemQuery.Length==0 && (args.ContainsKey("x") || args.ContainsKey("y")))
                    return ("ERROR [BuyoutCoordinates]: Supply an item when identifying the queue entry by tile.",null);
                if (!string.IsNullOrEmpty(itemQuery))
                {
                    ulong.TryParse(cIdStr, out ulong buyCityGuid);
                    var buyCity = view.Settlements.FirstOrDefault(s => s.SettlementGuid == buyCityGuid);
                    if (buyCity == null)
                        return ($"ERROR [CityNotFound]: Unknown cityId `{cIdStr}` for `city_buyout`.", null);
                    int? bx = ToolSessionContext.TryParseOptionalInt(args, "x");
                    int? by = ToolSessionContext.TryParseOptionalInt(args, "y");
                    if (bx.HasValue != by.HasValue || args.ContainsKey("x") && !bx.HasValue || args.ContainsKey("y") && !by.HasValue)
                    {
                        return ("ERROR [IncompleteCoordinates]: Pass BOTH `x` and `y` together (or omit both and pass `index`) when disambiguating `city_buyout` by `item`.", null);
                    }
                    bool liveSelection = PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion);
                    if (liveSelection && bx is int col && by is int row && !ToolSessionContext.IsValidWorldCoord(col,row,view.Meta))
                        return ("ERROR [OutOfBounds] The selected queue site is outside this world.",null);
                    var matchedIndices = new List<int>();
                    for (int qi = 0; qi < buyCity.ConstructionQueue.Count; qi++)
                    {
                        var q = buyCity.ConstructionQueue[qi];
                        if (!QueuedBuyoutNameMatches(q.DefinitionName,q.LocalizedName,itemQuery)) continue;
                        if (bx.HasValue && by.HasValue)
                        {
                            int qx = q.TargetColumn >= 0 ? q.TargetColumn : (view.Meta.WorldWidth > 0 && q.TargetTileIndex >= 0 ? q.TargetTileIndex % view.Meta.WorldWidth : -1);
                            int qy = q.TargetRow >= 0 ? q.TargetRow : (view.Meta.WorldWidth > 0 && q.TargetTileIndex >= 0 ? q.TargetTileIndex / view.Meta.WorldWidth : -1);
                            if (liveSelection && (q.TargetTileIndex < 0 ||
                                q.TargetTileIndex != (long)by.Value * view.Meta.WorldWidth + bx.Value)) continue;
                            if (qx != bx.Value || qy != by.Value) continue;
                        }
                        matchedIndices.Add(qi);
                    }
                    if (matchedIndices.Count == 0)
                    {
                        string qList = buyCity.ConstructionQueue.Count > 0
                            ? string.Join(", ", buyCity.ConstructionQueue.Select(q => $"[{q.QueueIndex}] {q.DefinitionName}" + (q.TargetColumn >= 0 ? $"@({q.TargetColumn},{q.TargetRow})" : "")))
                            : "EMPTY";
                        string next = "";
                        if (liveSelection && buyCity.Status=="City" && buyCityGuid>0 &&
                            !args.ContainsKey("available") && !args.ContainsKey("index") &&
                            !args.ContainsKey("x") && !args.ContainsKey("y"))
                        {
                            string scope=buyCityGuid.ToString(CultureInfo.InvariantCulture);
                            next = $" No order sent. For a direct purchase, check view_panel(tab=\"cities\",targetId=\"{scope}:buyout\"). Only if listed, use available=true with the exact item and no index. Include x,y for sites.";
                        }
                        return ($"ERROR [BuyoutItemNotInQueue]: No queued item matching `{itemQuery}`{(bx.HasValue && by.HasValue ? $" @ ({bx},{by})" : "")} in {MapIdentity.Name(buyCity.Name)}.{next} Current queue: {qList}", null);
                    }
                    if (explicitIdx is int chosen && matchedIndices.Count > 1 && matchedIndices.Contains(chosen))
                        matchedIndices = new List<int> { chosen };
                    if (matchedIndices.Count > 1)
                    {
                        string candList = string.Join(", ", matchedIndices.Select(mi =>
                        {
                            var mq = buyCity.ConstructionQueue[mi];
                            int qx = mq.TargetColumn >= 0 ? mq.TargetColumn : (view.Meta.WorldWidth > 0 && mq.TargetTileIndex >= 0 ? mq.TargetTileIndex % view.Meta.WorldWidth : -1);
                            int qy = mq.TargetRow >= 0 ? mq.TargetRow : (view.Meta.WorldWidth > 0 && mq.TargetTileIndex >= 0 ? mq.TargetTileIndex / view.Meta.WorldWidth : -1);
                            string coord = (qx >= 0 && qy >= 0) ? $"@({qx},{qy})" : "";
                            string cost = BuyoutLedger.HasMoneyPrice(mq, view)
                                ? $" [MoneyBuyout={ConstructionQueueTiming.Amount(ConstructionDuration.ObservedAmount(mq.BuyoutMoneyExact, mq.BuyoutMoneyCost))}]" : "";
                            return $"[{mi}] {mq.DefinitionName}{coord}{cost}";
                        }));
                        return ($"ERROR [AmbiguousBuyoutItem]: Multiple queued rows match `{itemQuery}` in {MapIdentity.Name(buyCity.Name)}: {candList}. Select the current construction by its index or both site coordinates.", null);
                    }
                    if (explicitIdx.HasValue && explicitIdx.Value!=matchedIndices[0])
                        return ("ERROR [BuyoutIndexMismatch]: Item and index refer to different entries. Recheck the live queue.",null);
                    p["constructionIndex"] = matchedIndices[0].ToString(CultureInfo.InvariantCulture);
                }
                else
                {
                    if (!explicitIdx.HasValue)
                        return ("ERROR [BuyoutSelectionRequired] No order sent. Check the current queue and choose index=0 or a unique item. For direct buyout use available=true with exact item and no index.",null);
                    p["constructionIndex"] = explicitIdx.Value.ToString(CultureInfo.InvariantCulture);
                }
                if (p["constructionIndex"]!="0")return ("ERROR [BuyoutCurrentOnly] Only the current construction can be bought. Refresh the queue.",null);
                if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
                {
                    if (!ulong.TryParse(cIdStr, NumberStyles.None, CultureInfo.InvariantCulture, out var buyId) ||
                        view.Settlements.FindAll(s=>s.SettlementGuid == buyId) is not [var live] ||
                        !int.TryParse(p["constructionIndex"],out var buyIndex) ||
                        buyIndex < 0 || buyIndex >= live.ConstructionQueue.Count)
                        return ("ERROR [BuyoutRowUnavailable] Select a current queue entry in this city.",null);
                    var row = live.ConstructionQueue[buyIndex];
                    if (row.ConstructionId == 0 || row.QueueIndex != buyIndex ||
                        live.ConstructionQueue.Count(r => r.QueueIndex == buyIndex) != 1 ||
                        live.ConstructionQueue.Count(r => r.ConstructionId == row.ConstructionId) != 1)
                        return ("ERROR [BuyoutRowUnavailable] Refresh the current queue. The selected identity is incomplete or ambiguous.",null);
                    p["constructionId"] = row.ConstructionId.ToString(CultureInfo.InvariantCulture);
                }
                break;
            }

            case "city_workers":
                bridgeAction = "adjust_workplace_population";
                p["settlementGuid"] = (args.GetValueOrDefault("cityId") ?? string.Empty).Trim();
                p["workplace"] = NormalizeJobSlot(args.GetValueOrDefault("job"));
                if (!ulong.TryParse(p["settlementGuid"], out ulong workerCity) || workerCity == 0)
                    return ("ERROR [InvalidCityId]: city_workers requires a valid own cityId.", null);
                if (ToolSessionContext.TryParseOptionalInt(args, "delta") is not int workerDelta || workerDelta<=0)
                    return ("ERROR [InvalidDelta] Specify a positive worker count.", null);
                p["delta"] = workerDelta.ToString(CultureInfo.InvariantCulture);
                p["toWorkplace"] = NormalizeJobSlot(args.GetValueOrDefault("toJob"));
                if (p["workplace"].Length==0 || p["toWorkplace"].Length==0 || p["workplace"]==p["toWorkplace"])
                    return ("ERROR [InvalidWorkplace] Choose distinct source and destination jobs.", null);
                break;

            case "found_outpost":
            {
                if (!ulong.TryParse(args.GetValueOrDefault("armyId"),NumberStyles.None,CultureInfo.InvariantCulture,out var founder) ||
                    founder==0 || FieldOperationRules.Army(view,founder)==null)
                    return ("ERROR [InvalidArmy] Select an owned army from your military panel.",null);
                if (!TryResolveCoordTile(out int fTile,out string? coordError))
                    return (coordError ?? "ERROR [MissingCoordinates] Specify the exact settlement site.",null);
                if (!bool.TryParse(args.GetValueOrDefault("convertIntoCity"),out var convert))
                    return ("ERROR [SettlementChoice] Set convertIntoCity explicitly to true or false.",null);
                switch (args.GetValueOrDefault("mode")?.Trim().ToLowerInvariant())
                {
                    case "direct":
                        if (PlayerRouteInput.Keys.Any(args.ContainsKey))
                            return ("ERROR [UnexpectedRouteOptions] Direct settlement acts on the army's current tile.",null);
                        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19) &&
                            FieldIdentity.Army(view,founder) is {} army && fTile!=army.TileIndex)
                            return (DirectPosition(army),null);
                        bridgeAction="found_outpost";
                        break;
                    case "move":
                        if (PlayerRouteInput.Copy(args,p) is string error)return (error,null);
                        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) &&
                            SettlementCursorBinding.IsRemembered(view,fTile))
                        {
                            if (p.Count!=1 || !p.ContainsKey("maxTurns") ||
                                SettlementCursorBinding.Actor(view,founder,fTile) is not {} source)
                                return ("ERROR [SettlementSiteUnavailable] Select a visible own army and a known site. "+
                                    "Under fog keep maxTurns and omit all other route options, even false flags.",null);
                            p[SettlementCursorBinding.Evidence]=view.Map.ExploredHexTiles.Single(h=>h.TileIndex==fTile).VisibilityState;
                            p["observedRoster"]=string.Join(",",source.Units);
                            p["fromFrame"]=source.FromFrame.ToString(CultureInfo.InvariantCulture);
                            p["expectedOrigin"]=source.Tile.ToString(CultureInfo.InvariantCulture);
                        }
                        bridgeAction="goto_and_settle";
                        break;
                    default:return ("ERROR [SettlementMode] Select direct or move.",null);
                }
                p["armyGuid"]=founder.ToString(CultureInfo.InvariantCulture);
                p["tileIndex"]=fTile.ToString(CultureInfo.InvariantCulture);
                p["convertIntoCity"]=convert?"true":"false";
                break;
            }

            case "upgrade_outpost":
                bridgeAction = "evolve_outpost_to_city";
                p["settlementGuid"] = (args.GetValueOrDefault("outpostId") ?? args.GetValueOrDefault("cityId") ?? string.Empty).Trim();
                break;

            case "attach_outpost":
                bridgeAction = "attach_territory_to_city";
                p["citySettlementGuid"] = (args.GetValueOrDefault("cityId") ?? string.Empty).Trim();
                p["campSettlementGuid"] = (args.GetValueOrDefault("outpostId") ?? string.Empty).Trim();
                if (ExpansionQuote.Current(view) && ulong.TryParse(p["citySettlementGuid"],out var cityToExtend) &&
                    ulong.TryParse(p["campSettlementGuid"],out var toIncorporate) &&
                    view.Settlements.FirstOrDefault(s=>s.SettlementGuid==cityToExtend)?.AttachableTerritories
                        .FirstOrDefault(row=>row.CampSettlementGuid==toIncorporate) is {} link)
                {
                    p["currency"]=link.AttachCurrency;
                    var price = ConstructionDuration.ObservedAmount(link.AttachCostExact, link.AttachCost);
                    if (!price.HasValue)return ("ERROR [QuoteUnavailable] Refresh this attachment quote.",null);
                    p["cost"]=price.Value.ToString("G29",CultureInfo.InvariantCulture);
                    p["territoryIndex"]=link.TerritoryIndex.ToString(CultureInfo.InvariantCulture);
                }
                break;

            case "detach_territory":
                bridgeAction = "detach_territory_from_city";
                p["citySettlementGuid"] = (args.GetValueOrDefault("cityId") ?? string.Empty).Trim();
                {
                    string rawTerr = (args.GetValueOrDefault("territoryId") ?? string.Empty).Trim();
                    p["territoryIndex"] = int.TryParse(rawTerr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int terrIdx) && terrIdx >= 0
                        ? terrIdx.ToString(CultureInfo.InvariantCulture)
                        : rawTerr;
                }
                break;

            case "develop_deposit":
            {
                // Batch 2 (P0-B): DTO-driven exact extractor name / READY-LOCKED verdict / costs.
                var depositTranslation = TranslateDevelopDepositCommand(args, view, p, worldW);
                if (depositTranslation.Error != null) return (depositTranslation.Error, null);
                bridgeAction = depositTranslation.BridgeAction!;
                break;
            }

            case "enact_civic":
                bridgeAction = "activate_civic";
                p["civicName"] = (args.GetValueOrDefault("civic") ?? string.Empty).Trim();
                p["choiceIndex"] = (args.GetValueOrDefault("choice") ?? string.Empty).Trim();
                break;

            case "repeal_civic":
                bridgeAction = "cancel_civic";
                p["civicName"] = (args.GetValueOrDefault("civic") ?? string.Empty).Trim();
                break;

            case "pick_tenet":
            {
                string rawTenet = (args.GetValueOrDefault("tenet") ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(rawTenet))
                    return ("ERROR [MissingTenet]: Provide `tenet` DefinitionName (e.g. `ReligionTenet_Tier0_Tenet01`).", null);
                if (args.Keys.Any(k=>k is not ("tenet" or "religionAffinity")) ||
                    args.TryGetValue("religionAffinity",out var selectedAffinity) && string.IsNullOrWhiteSpace(selectedAffinity))
                    return ("ERROR [ReligionSelection] Supply one tenet and optionally its listed affinity.",null);
                var tenets=view.Religion.Tenets.Where(t=>string.Equals(t.DefinitionName,rawTenet,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                if (tenets.Length>1)return ("ERROR [TenetAmbiguous] Refresh the available choices.",null);
                var tenetNode=tenets.SingleOrDefault();
                if (tenetNode != null && tenetNode.TierIndex < 0)
                    return ($"ERROR [NonSelectableInternalTenet]: `{rawTenet}` (`Tier=-1`) is an internal default state, not a selectable Religious Tenet.", null);
                var irrelLock = ActionAvailabilityEvaluator.GetIrreligionLockState(view);
                if (irrelLock.IsLocked && LiveSocietyReadout.Current(view))
                    return ($"ERROR [ReligionLockedByIrreligion] Current empire status {irrelLock.ChoiceLabel}. Check the religion panel for enabled actions.",null);
                if (irrelLock.IsLocked)
                {
                    bool fromMiscFlags = view.Religion.IsAtheist == true || view.Religion.IsSecular == true;
                    string sourceLabel = fromMiscFlags ? "EmpireMiscFlags" : "Irreligion";
                    return ($"ERROR [ReligionLockedByIrreligion]: Cannot adopt `{rawTenet}` — your empire has **Irreligion Lock (`{sourceLabel}` -> {irrelLock.ChoiceLabel})**, which is irreversible and permanently disables picking Tenets, founding a Pantheon, and building new Holy Sites (your `{irrelLock.ChoiceLabel}` bonuses remain permanently active).", null);
                }
                var (canPick, pickReason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet", view);
                if (!canPick)
                {
                    string latest=LiveSocietyReadout.TenetReadings(view);
                    return ($"ERROR [ReligionPrerequisiteUnmet]: Cannot adopt `{rawTenet}` yet — `{pickReason}`."+
                        (latest.Length==0 ? "" : " "+latest), null);
                }
                int expectedTier = view.Religion.StateReligionIndex < 0 ? 0 : ActionAvailabilityEvaluator.ResolveCurrentTenetTier(view.Religion,view) + 1;
                if (tenetNode == null || !ActionAvailabilityEvaluator.IsTenetCandidate(tenetNode, expectedTier))
                    return ($"ERROR [TenetUnavailable]: Choose a listed available Tier {expectedTier} tenet in view_panel(tab='religion').", null);
                string affinity = (args.GetValueOrDefault("religionAffinity") ?? string.Empty).Trim();
                if (affinity.Length > 0)
                {
                    var religion = view.Religion;
                    if (religion.StateReligionIndex < 0 || !religion.KnownReligions.Any(r =>
                        r.ReligionIndex == religion.StateReligionIndex && r.LeaderEmpireIndex == view.Meta.EmpireIndex)
                        || expectedTier <= 0)
                        return ("ERROR [ReligionAffinityUnavailable]: Optional affinity requires a selectable tier 1+ tenet as religion leader.", null);
                    var found=religion.AvailableReligionAffinityNames.Where(id=>
                        string.Equals(id,affinity,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                    if (found is not [var canonical] || string.IsNullOrEmpty(canonical))
                        return ("ERROR [UnknownReligionAffinity]: Choose a listed religionAffinity ID in view_panel(tab='religion') or omit it.", null);
                    p["religionAffinity"] = canonical;
                }
                bridgeAction = "choose_religious_tenet";
                p["tenetName"] = tenetNode.DefinitionName;
                int currentReligion=view.Religion.StateReligionIndex;
                if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) &&
                    (currentReligion<0 ? view.Religion.CanCreateFirstReligion!=true :
                      view.Religion.KnownReligions.Count(r=>r.ReligionIndex==currentReligion &&
                        r.LeaderEmpireIndex==view.Meta.EmpireIndex && r.Tier==expectedTier-1)!=1))
                    return ("ERROR [ReligionSelection] Check your current religion, leader and tier.",null);
                p["orderKind"]=currentReligion<0?"OrderCreateFirstReligion":"OrderChooseNextTenet";
                p["expectedReligion"]=currentReligion.ToString(CultureInfo.InvariantCulture);
                p["expectedTier"]=tenetNode.TierIndex.ToString(CultureInfo.InvariantCulture);
                break;
            }

            case "adopt_religion":
            {
                if (LiveSocietyReadout.Current(view) && (args.Count!=1 || !args.TryGetValue("religionId",out var exactId) ||
                    !int.TryParse(exactId,NumberStyles.None,CultureInfo.InvariantCulture,out int positive) ||
                    exactId!=positive.ToString(CultureInfo.InvariantCulture)))
                    return ("ERROR [MissingReligionId] Provide one listed religionId without aliases.",null);
                string rawRel = (args.GetValueOrDefault("religionId")
                                 ?? args.GetValueOrDefault("religionIndex")
                                 ?? args.GetValueOrDefault("religion")
                                 ?? string.Empty).Trim();
                if (!int.TryParse(rawRel, NumberStyles.Integer, CultureInfo.InvariantCulture, out int relIdx) || relIdx < 0)
                    return ("ERROR [MissingReligionId]: Pass integer `religionId` (inspect `view_panel(tab='religion')` for active `religionId` values).", null);
                if (ActionAvailabilityEvaluator.GetIrreligionLockState(view).IsLocked || relIdx == view.Religion.StateReligionIndex ||
                    !view.Religion.KnownReligions.Any(r =>
                    r.ReligionIndex == relIdx && LiveSocietyReadout.CanAdopt(view,r)))
                    return ("ERROR [ReligionUnavailable]: Choose another visible religion with CanAdopt=true in view_panel(tab='religion').", null);
                bridgeAction = "change_state_religion";
                p["religionIndex"] = relIdx.ToString(CultureInfo.InvariantCulture);
                break;
            }

            case "diplomacy":
            {
                // Batch 2 (P0-B): canonical static DiplomaticAction enum + aliases, numeric/cheat/internal rejection.
                var dipTranslation = TranslateDiplomacyCommand(args, view, p);
                if (dipTranslation.Error != null) return (dipTranslation.Error, null);
                bridgeAction = dipTranslation.BridgeAction!;
                break;
            }

            case "grievance":
            {
                string request=(args.GetValueOrDefault("action") ?? "").Trim().ToLowerInvariant();
                if(request is "demand_all" or "renounce_all")
                {
                    if(!PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) || args.Count!=3 ||
                        !int.TryParse(args.GetValueOrDefault("empireId")?.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out int foe) ||
                        !args.TryGetValue("grievanceIds",out var indices))
                        return ("ERROR [GrievanceBatchSelection] Copy the full list from one current embassy.",null);
                    var batch=GrievanceBatch.Read(view,foe,request=="demand_all"?GrievanceBatch.Demand:GrievanceBatch.Renounce);
                    if(batch==null || batch.Indices!=indices)
                        return ("ERROR [GrievanceBatchSelection] The complete eligible list for this action is unavailable or changed.",null);
                    p["otherEmpireIndex"]=foe.ToString(CultureInfo.InvariantCulture);
                    p["action"]=batch.Action;
                    p["grievanceIndices"]=batch.Indices;
                    p["review"]=batch.Review;
                    bridgeAction="grievance_action_batch";
                    break;
                }
                if(args.Keys.Any(k=>k is not ("empireId" or "grievanceId" or "action")))
                    return ("ERROR [GrievanceSelectionRequired] Select one grievance ID for a single action.",null);
                bridgeAction = "grievance_action";
                string rawEmpId = (args.GetValueOrDefault("empireId") ?? string.Empty).Trim();
                string rawGrievId = (args.GetValueOrDefault("grievanceId") ?? string.Empty).Trim();
                if (!int.TryParse(rawEmpId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var otherSeat) || otherSeat<0 ||
                    !int.TryParse(rawGrievId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var claimIndex) || claimIndex<0)
                    return ("ERROR [GrievanceSelectionRequired]: Select an empireId and its grievanceId from your embassy.",null);
                p["otherEmpireIndex"] = otherSeat.ToString(CultureInfo.InvariantCulture);
                p["grievanceIndex"] = claimIndex.ToString(CultureInfo.InvariantCulture);
                string gAct = (args.GetValueOrDefault("action") ?? "").Trim();
                if (gAct.ToLowerInvariant() is not ("demand" or "renounce"))
                    return ("ERROR [InvalidGrievanceAction]: Explicitly select demand or renounce.",null);
                p["action"] = gAct.Equals("renounce", StringComparison.OrdinalIgnoreCase) ? "RenounceGrievance" : "CreateDemand";
                break;
            }

            case "trade_buy":
            {
                // LiveOrderIntent checks the model-facing shape. Bind it once to
                // one seller's visible list, preserving the exact requested total.
                string op=(args.GetValueOrDefault("op") ?? "").Trim().ToLowerInvariant();
                if (!int.TryParse(args.GetValueOrDefault("empireId")?.Trim(),NumberStyles.None,
                        CultureInfo.InvariantCulture,out int seller) || op is not ("buy" or "reduce") || args.ContainsKey("cancelAll"))
                    return ("ERROR [InvalidTrade] Select the seller and choose buy or reduce.",null);
                bool liveTrade=PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion);
                TradePartnerStateDto? trade;
                if (liveTrade)
                {
                    if (!TradeBinding.TryGetKnownTradePartner(view,seller,out trade,out _) || trade?.Offers==null)
                        return ("ERROR [TradeOfferNotFound] Choose a single current seller from the trade panel.",null);
                }
                else
                {
                    var matches=view.Diplomacy.MajorRelations.Where(r=>r.OtherEmpireIndex==seller).Take(2).ToArray();
                    trade=matches.Length==1?matches[0].ExternalTrade:null;
                    if (trade==null && DiplomaticViewerRules.KnowsMinor(view,seller))
                    {
                        var minorMatches=view.Diplomacy.KnownMinorFactions?.Where(m=>m!=null && m.MinorEmpireIndex==seller).Take(2).ToArray();
                        trade=minorMatches?.Length==1?minorMatches[0].ExternalTrade:null;
                    }
                }
                p["otherEmpireIndex"]=seller.ToString(CultureInfo.InvariantCulture);
                bridgeAction="trade_resource";
                if (op=="buy" && args.TryGetValue("category",out var category))
                    p["buyAllCategory"]=category.Trim();
                else
                {
                    string input=(args.GetValueOrDefault("resource") ?? "").Trim();
                    if (input.Length==0 || input.Contains(','))return ("ERROR [TradeSelection] Select one resource.",null);
                    string id=liveTrade ? ResolveSellerResource(input,trade!) :
                        NormalizeSingleTradeResourceType(input,view,seller);
                    if (string.IsNullOrWhiteSpace(id) || id.Contains(','))
                        return ("ERROR [TradeSelection] Select one current seller resource by its exact ID.",null);
                    p["resourceType"]=id;
                    var rows=TradeSelection.Rows(trade,p);
                    var offer=rows.Count==1?rows[0]:null;
                    int total;
                    if (op=="buy" && bool.TryParse(args.GetValueOrDefault("buyAllAffordable"),out bool max) && max)
                    {
                        if (offer==null || offer.PurchasedCount<0 || offer.AvailableCount<0)
                            return ("ERROR [TradeOfferNotFound] No unambiguous current quantity for this seller.",null);
                        if (offer.AvailableCount<=offer.PurchasedCount)
                            return ("ERROR [TradeAlreadyMaxed] No additional copies are available. Your licenses are unchanged.",null);
                        int effectiveAffordable = TradeSelection.EffectiveAffordableCount(offer);
                        if (effectiveAffordable<=0)
                            return ($"ERROR [TradeOfferBlocked] No affordable additional copies. Bought={offer.PurchasedCount}, available={offer.AvailableCount}, flags={offer.IncreaseTradeFailures}.",null);
                        total=(int)Math.Min(offer.AvailableCount,(long)offer.PurchasedCount+effectiveAffordable);
                    }
                    else if (!int.TryParse(args.GetValueOrDefault("count")?.Trim(),NumberStyles.None,
                        CultureInfo.InvariantCulture,out total) || op=="buy" && total==0)
                        return ("ERROR [InvalidTradeCount] Specify the new TOTAL. Use op=reduce for zero.",null);
                    if (liveTrade && (offer==null || offer.PurchasedCount<0))
                        return ("ERROR [TradeOfferNotFound] Seller or resource unavailable. Refresh the trade panel.",null);
                    if (op=="reduce" && (offer==null || total>=offer.PurchasedCount || !TradeSelection.CanAdjust(offer,total)))
                        return ("ERROR [TradeReduction] Select a smaller total allowed by the current decrease flags.",null);
                    if (op=="buy" && offer!=null && total<offer.PurchasedCount)
                        return ("ERROR [TradeDirection] This would remove licenses. Use reduce for a smaller total, including zero.",null);
                    p["count"]=total.ToString(CultureInfo.InvariantCulture);
                }
                if (liveTrade)
                {
                    var selected=TradeSelection.Rows(trade,p);
                    if (selected.Count==0)
                        return ("ERROR [TradeSelection] Select only visible offers or current licenses from this seller.",null);
                    bool scoped=ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19);
                    if (scoped && p.TryGetValue("buyAllCategory",out var group))
                    {
                        var preview=TradeSelection.Preview(view,trade,group);
                        if (!preview.CanRequest)return ($"ERROR [TradeCategory] {preview.Reason} Estimated setup cost: "+
                            DiplomacyNumbers.Amount(preview.Estimate,null)+". Inspect trade before changing your selection.",null);
                    }
                    p["quote"]=scoped ? TradeBinding.ReviewedOrder(trade,p,view.Economy.MoneyStockExact) : TradeSelection.Review(trade,p);
                    if (string.IsNullOrEmpty(p["quote"]))return ("ERROR [TradeSelection] Current quote unavailable.",null);
                }
                break;
            }

            case "minor_action":
            {
                string mOp = (args.GetValueOrDefault("op") ?? string.Empty).Trim().ToLowerInvariant();
                p["minorEmpireIndex"] = (args.GetValueOrDefault("minorId") ?? string.Empty).Trim();
                switch (mOp)
                {
                    case "treaty":
                        bridgeAction = "minor_treaty";
                        p["treaty"] = (args.GetValueOrDefault("treaty") ?? string.Empty).Trim();
                        if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) &&
                            int.TryParse(p["minorEmpireIndex"],out int minor) &&
                            view.Diplomacy.KnownMinorFactions.FirstOrDefault(m=>m.MinorEmpireIndex==minor) is {} peer)
                        {
                            // LiveOrderIntent already required a unique entry in this view's enum.
                            p["treaty"]=view.Diplomacy.MinorTreatyNames.Single(name=>
                                string.Equals(name,p["treaty"],StringComparison.OrdinalIgnoreCase));
                            int slot=peer.EnactTreatyFailures?.FindIndex(row=>row?.StartsWith(p["treaty"]+"=",StringComparison.OrdinalIgnoreCase)==true) ?? -1;
                            if (peer.TreatyInfluenceCostExact(slot) is decimal quote)
                                p["treatyInfluence"]=quote.ToString("G29",CultureInfo.InvariantCulture);
                            p["replaces"]=peer.ReplacedBy(p["treaty"]);
                        }
                        break;
                    case "rent_army":
                        bridgeAction = "rent_mercenary_army";
                        p["armyGuid"] = (args.GetValueOrDefault("armyId") ?? string.Empty).Trim();
                        break;
                    case "give_camp":
                        bridgeAction = "give_camp_to_minor";
                        p["settlementGuid"] = (args.GetValueOrDefault("outpostId") ?? string.Empty).Trim();
                        if (args.TryGetValue("armyId", out string? ga) && !string.IsNullOrWhiteSpace(ga)) p["armyGuid"] = ga.Trim();
                        break;
                    case "patronize":
                        if (args.Keys.Any(k=>k is not ("minorId" or "op" or "currency" or "level")))
                            return ("ERROR [InvalidMinorOp] Select a single stream.",null);
                        bridgeAction = "patronize_minor";
                        p["currency"] = (args.GetValueOrDefault("currency") ?? string.Empty).Trim();
                        p["investment"] = (args.GetValueOrDefault("level") ?? string.Empty).Trim();
                        break;
                    default:return ("ERROR [InvalidMinorOp]: Select an explicit operation.",null);
                }
                break;
            }

            case "city_admin":
            {
                // Batch 2 (P0-B): 13-op contract + 4 item semantics (no tool split / no new alias params).
                var adminTranslation = TranslateCityAdminCommand(args, view, p);
                if (adminTranslation.Error != null) return (adminTranslation.Error, null);
                bridgeAction = adminTranslation.BridgeAction!;
                break;
            }

            case "surrender_terms":
            {
                bridgeAction = "configure_surrender_terms";
                string rawSurrenderEmp = (args.GetValueOrDefault("empireId") ?? string.Empty).Trim();
                p["otherEmpireIndex"] = int.TryParse(rawSurrenderEmp, NumberStyles.Integer, CultureInfo.InvariantCulture, out int surrEmp) && surrEmp >= 0
                    ? surrEmp.ToString(CultureInfo.InvariantCulture)
                    : rawSurrenderEmp;
                p["op"] = (args.GetValueOrDefault("op") ?? "").Trim().ToLowerInvariant();
                if (args.TryGetValue("excludeTerritories",out var excluded))p["excludeTerritoryIndices"]=excluded;
                if (args.TryGetValue("excludeDemands",out var excludedDemands))p["excludeDemandIndices"]=excludedDemands;
                if (args.TryGetValue("submit",out var submit))p["submit"]=submit;
                if (args.TryGetValue("territories", out string? stCsv) && !string.IsNullOrWhiteSpace(stCsv)) p["territoryIndices"] = stCsv.Trim();
                if (args.TryGetValue("demands", out string? sdCsv) && !string.IsNullOrWhiteSpace(sdCsv)) p["demandIndices"] = sdCsv.Trim();
                if (args.Keys.Any(k=>k.Equals("includeMoney",StringComparison.OrdinalIgnoreCase) || k.Equals("moneyRetribution",StringComparison.OrdinalIgnoreCase))) return ("ERROR [InvalidSurrenderTerms] Separate reparations follow the current draft.",null);
                if (args.TryGetValue("vassalize", out string? vas) && !string.IsNullOrWhiteSpace(vas)) p["vassalize"] = vas.Trim();
                if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
                {
                    var choice=SurrenderBinding.ParsePlayerInput<SurrenderSelection>(p);
                    if (choice==null || choice.EditCount>1 || choice.Edits && choice.Submit ||
                        args.Keys.Any(k=>k is not ("empireId" or "op" or "territories" or "demands" or "vassalize" or "submit" or "excludeTerritories" or "excludeDemands")) ||
                        args.Values.Any(string.IsNullOrWhiteSpace))
                        return ("ERROR [InvalidSurrenderTerms]: Choose one edit or one action on the current draft.",null);
                    var terms=choice.Current(view);
                    if (!choice.ClaimChoiceMatches(view,terms))
                        return ("ERROR [InvalidDemandChoice]: Use the listed demand ID including its D prefix when present.",null);
                    if (terms!=null)p["review"]=SurrenderSelection.Review(terms);
                }
                break;
            }

            case "consulate_action":
            {
                string cOp = (args.GetValueOrDefault("op") ?? string.Empty).Trim().ToLowerInvariant();
                switch (cOp)
                {
                    case "agreement":
                        if (args.Keys.Any(k=>k is not ("op" or "empireId" or "agreement" or "action")) ||
                            args.Values.Any(string.IsNullOrWhiteSpace) ||
                            string.IsNullOrWhiteSpace(args.GetValueOrDefault("empireId")) ||
                            string.IsNullOrWhiteSpace(args.GetValueOrDefault("agreement")) ||
                            string.IsNullOrWhiteSpace(args.GetValueOrDefault("action")))
                            return ("ERROR [InvalidConsulateChoice]: Specify one empireId, agreement and enabled action.",null);
                        bridgeAction = "consulate_agreement";
                        string rawAgrEmp = (args.GetValueOrDefault("empireId") ?? string.Empty).Trim();
                        p["otherEmpireIndex"] = int.TryParse(rawAgrEmp, NumberStyles.Integer, CultureInfo.InvariantCulture, out int agrEmp) && agrEmp >= 0
                            ? agrEmp.ToString(CultureInfo.InvariantCulture)
                            : rawAgrEmp;
                        p["action"] = (args.GetValueOrDefault("action") ?? string.Empty).Trim();
                        p["agreement"] = (args.GetValueOrDefault("agreement") ?? string.Empty).Trim();
                        break;
                    case "leverage":
                        if (args.Keys.Any(k=>k is not ("op" or "empireId" or "action")))
                            return ("ERROR [InvalidConsulateChoice]: The leverage choice takes one empireId and action.",null);
                        bridgeAction = "leverage_action";
                        string rawLevEmp = (args.GetValueOrDefault("empireId") ?? string.Empty).Trim();
                        p["otherEmpireIndex"] = int.TryParse(rawLevEmp, NumberStyles.Integer, CultureInfo.InvariantCulture, out int levEmp) && levEmp >= 0
                            ? levEmp.ToString(CultureInfo.InvariantCulture)
                            : rawLevEmp;
                        p["action"] = (args.GetValueOrDefault("action") ?? string.Empty).Trim();
                        break;
                    case "demilitarize":
                        if (args.Keys.Any(k=>k is not ("op" or "territoryId")))
                            return ("ERROR [InvalidConsulateChoice]: Demilitarization takes one territoryId.",null);
                        bridgeAction = "demilitarize_territory";
                        string rawDemilTerr = (args.GetValueOrDefault("territoryId") ?? string.Empty).Trim();
                        p["territoryIndex"] = int.TryParse(rawDemilTerr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int demilTerr) && demilTerr >= 0
                            ? demilTerr.ToString(CultureInfo.InvariantCulture)
                            : rawDemilTerr;
                        break;
                    default:
                        return ($"ERROR [InvalidConsulateOp]: Unsupported `consulate_action` op `{cOp}`. Use `agreement|leverage|demilitarize`.", null);
                }
                if (cOp=="agreement" || PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
                {
                    if (cOp=="agreement")
                        p["action"]=CultureInfo.InvariantCulture.TextInfo.ToTitleCase(p["action"].ToLowerInvariant());
                    string review=ConsulateChoice.Review(view,bridgeAction,p);
                    if (review.Length==0)return ("ERROR [ConsulateUnavailable]: Choose a current agreement, leverage action or eligible territory in diplomacy.",null);
                    p["review"]=review;
                }
                break;
            }

            case "congress_action":
            {
                string cgOp = (args.GetValueOrDefault("op") ?? string.Empty).Trim().ToLowerInvariant();
                switch (cgOp)
                {
                    case "start_civic_vote":
                        bridgeAction = "start_civic_vote";
                        p["civicName"] = (args.GetValueOrDefault("civic") ?? string.Empty).Trim();
                        break;
                    case "vote_civic":
                        bridgeAction = "vote_congress";
                        p["action"] = "VoteForCivicChoiceIndex";
                        p["civicChoiceIndex"] = (args.GetValueOrDefault("choice") ?? string.Empty).Trim();
                        break;
                    case "bribe_civic":
                        bridgeAction = "vote_congress";
                        p["action"] = "BribeForCivicVote";
                        p["targetedEmpireIndex"] = (args.GetValueOrDefault("empireId") ?? string.Empty).Trim();
                        p["bribeCount"] = (args.GetValueOrDefault("bribeCount") ?? string.Empty).Trim();
                        break;
                    case "vote_crisis":
                    {
                        bridgeAction = "vote_congress";
                        string side = (args.GetValueOrDefault("side") ?? string.Empty).Trim().ToLowerInvariant();
                        if (side is not ("targeted" or "declarator"))return ("ERROR [CongressSideRequired]",null);
                        p["action"] = side == "targeted" ? "SideWithCrisisTargeted" : "SideWithCrisisDeclarator";
                        p[VoteBinding.Current(view.Meta)?"crisisSelection":"crisisVoteIndex"] = (args.GetValueOrDefault("crisisId") ?? string.Empty).Trim();
                        break;
                    }
                    case "bribe_crisis":
                        bridgeAction = "vote_congress";
                        p["action"] = "BribeForCrisisVote";
                        p[VoteBinding.Current(view.Meta)?"crisisSelection":"crisisVoteIndex"] = (args.GetValueOrDefault("crisisId") ?? string.Empty).Trim();
                        p["targetedEmpireIndex"] = (args.GetValueOrDefault("empireId") ?? string.Empty).Trim();
                        p["bribeCount"] = (args.GetValueOrDefault("bribeCount") ?? string.Empty).Trim();
                        break;
                    case "contribute_consensus":
                        bridgeAction = "vote_congress";
                        p["action"] = "ContributeToIdeologicalConsensus";
                        p["ideologicalConsensusIndex"] = (args.GetValueOrDefault("choice") ?? string.Empty).Trim();
                        break;
                    default:
                        return ($"ERROR [InvalidCongressOp]: Unsupported `congress_action` op `{cgOp}`.", null);
                }
                if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
                {
                    if (CongressRules.Select(view.Meta,view.Diplomacy.InternationalCongress,bridgeAction,p,out string review)==null)
                        return ("ERROR [CongressUnavailable]: Choose an available option and quantity from your current diplomacy panel.",null);
                    p["review"]=review;
                }
                break;
            }

            case "send_message":
                bridgeAction = "send_diplomatic_telegram";
                if (!int.TryParse(args.GetValueOrDefault("empireId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int recipient) || recipient < -1)
                    return ("ERROR [InvalidRecipient]: Pass an explicit met empireId or -1 to broadcast. Nothing was sent.", null);
                if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19) &&
                    (args.Count!=3 || !args.TryGetValue("subject",out var title) || string.IsNullOrWhiteSpace(title) ||
                    string.IsNullOrWhiteSpace(args.GetValueOrDefault("body")) ||
                    args["empireId"]!=recipient.ToString(CultureInfo.InvariantCulture) || !DiplomaticMailbox.CanSend(view,recipient)))
                    return ("ERROR [InvalidRecipient] Supply an exact living contact number or -1, a subject and a body. No message sent.",null);
                p["recipientEmpireIndex"] = recipient.ToString(CultureInfo.InvariantCulture);
                p["subject"] = (args.GetValueOrDefault("subject") ?? string.Empty).Trim();
                p["message"] = (args.GetValueOrDefault("body") ?? string.Empty).Trim();
                break;
            default:
                return null;
        }

        return (null, new GameActionCommandDto
        {
            ActionId = callId,
            ActionType = bridgeAction,
            Parameters = p
        });
    }
}
