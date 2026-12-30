using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    private const string MatchRulesSidecarFileName = "match-rules.json";

    internal static string CitySelectorRecovery(EmpireCompleteHumanView view, int viewer, int turn,
        string? target, string failure)
    {
        // Never dispatch a second panel or silently pass a malformed city request. Only
        // repeat a numeric military ID when it belongs to this viewer in this turn.
        if (failure!=MapIdentity.Missing || view?.Meta==null || view.Meta.EmpireIndex!=viewer ||
            view.Meta.Turn!=turn || viewer<0 || turn<0 || string.IsNullOrWhiteSpace(view.Meta.GameId) ||
            string.IsNullOrWhiteSpace(view.Meta.LoadId))return failure;
        var parts=(target??"").Trim().Split(':');
        // A selector can also be a player-chosen name. Only describe syntax
        // after a missing city. Never resolve, echo or dispatch the supplied token.
        if ((parts.Length is 1 or 2) && (parts.Length==1 || !string.IsNullOrWhiteSpace(parts[1])) &&
            parts[0].StartsWith("Terr#",StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(parts[0].AsSpan(5),NumberStyles.None,CultureInfo.InvariantCulture,out int territory) &&
            parts[0].AsSpan(5).SequenceEqual(territory.ToString(CultureInfo.InvariantCulture)))
            return failure+" For an owned city, use its cityId from view_panel(tab=\"cities\",targetId=\"index\"). "+
                "For a territory, get the current Terr#N from map_atlas(scope=\"all\"). "+
                "Use map_city(cityId=\"Terr#N\") or map_hex(territoryId=\"Terr#N\") with digits in place of N and omit the name.";
        if(parts.Length!=3 || !parts[0].Equals("actions",StringComparison.OrdinalIgnoreCase) ||
            !parts[1].Equals("army",StringComparison.OrdinalIgnoreCase) ||
            !ulong.TryParse(parts[2],NumberStyles.None,CultureInfo.InvariantCulture,out var id) || id==0)
            return failure;
        if(FieldIdentity.Army(view,id)==null)
            return failure+" Army actions belong to the military panel. Check view_panel(tab=\"military\") for an own armyId.";
        return failure+$" To inspect this army, use view_panel(tab=\"military\",targetId=\"actions:army:{id}\"). " +
            "A settlement instead uses targetId=\"<cityId>:actions\" on the cities panel.";
    }

    private static async Task<ToolProcessOutcome> ExecuteViewPanelAsync(
        ToolSessionContext ctx,
        EmpireCompleteHumanView view,
        Dictionary<string, string> args,
        List<(GameActionCommandDto Cmd, GameActionResultDto Res)> audited,
        CancellationToken ct)
    {
        string? tab = args.GetValueOrDefault("tab");
        string? targetId = args.GetValueOrDefault("targetId");
        string normTab = (tab ?? string.Empty).Trim().ToLowerInvariant();
        string normTarget = (targetId ?? string.Empty).Trim().ToLowerInvariant();
        ArgumentNullException.ThrowIfNull(view);
        // Normalize only the local display ID after validating the current owned army.
        if (normTab=="military" && normTarget.StartsWith("army:",StringComparison.Ordinal))
        {
            if (!ArmyPanelReading.OwnSelector(targetId,out var id) ||
                ctx.InputClosed || ctx.LastRefreshFailed || ctx.Turn<1 || ctx.EmpireIndex<0 ||
                view.Meta is not { IsAlive:true } m || m.EmpireIndex!=ctx.EmpireIndex || m.Turn!=ctx.Turn ||
                string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
                view.UnavailableSections is not {Count:0} || FieldIdentity.Army(view,id)==null ||
                view.Military.OwnArmies.Any(a=>a==null) ||
                view.Military.VisibleForeignArmies?.Any(a=>a?.ArmyGuid==id)==true)
                return new(false,"Use a numeric ID from your current army roster.",audited,view,"UnknownMilitarySelector",normTab);
            targetId=normTarget=id.ToString(CultureInfo.InvariantCulture);
        }
        if(normTab is "notes" or "notebook" or "memory" &&
           (ctx.InputClosed || ctx.EmpireIndex<0 || ctx.Turn<1 || view.Meta==null ||
            ctx.EmpireIndex!=view.Meta.EmpireIndex || ctx.Turn!=view.Meta.Turn))
            return new(false,ToolSessionContext.NoLiveView,audited,view,"SnapshotUnavailable",normTab);
        if (normTarget is "catalog_effects" || normTarget.StartsWith("catalog_effects:", StringComparison.Ordinal))
            return CityCatalogClauses.Read(view,ctx.EmpireIndex,ctx.Turn,normTab,targetId,args.GetValueOrDefault("page"));
        if (CityCatalogClauses.Misplaced(normTab,targetId))
            return new(false,CityCatalogClauses.MisplacedFeedback(ctx,view,args),audited,view,"InvalidCatalogSelection",normTab);
        if (normTab is "cities" or "settlements" && (normTarget.Contains(":buyout:") || normTarget.Contains(":buyouts:")))
        {
            if (ctx.EmpireIndex != view.Meta.EmpireIndex || ctx.Turn != view.Meta.Turn)
                return new(false, "Refresh the current city menu.", audited, view, "InvalidCitySelection", normTab);
            if (BuyoutLedger.Selected(view, targetId) is string price)
            {
                if (price.StartsWith("ERROR:", StringComparison.Ordinal))
                    return new(false, price, audited, view, "InvalidCitySelection", normTab);
                bool readPrice = PanelPages.ReadSelection(SanitizeWithWarning(price), args.GetValueOrDefault("page"), out var pricePage, true);
                return new(readPrice, pricePage, audited, view, readPrice ? "" : "InvalidPage", normTab);
            }
        }
        if (normTab is "diplomacy" or "minors")
        {
            if (ctx.EmpireIndex != view.Meta.EmpireIndex || ctx.Turn != view.Meta.Turn)
                return new(false, DiplomaticTargets.Overview, audited, view, "DiplomacyDetailUnavailable");
            if (normTab == "diplomacy" && normTarget == "pings")
            {
                // A compact refresh carries no pins or proof of exploration.
                // Obtain the whole map from the same seat before displaying any references.
                var current = view;
                if (ctx.Bridge != null)
                    current = await ctx.RefreshViewAfterMutationAsync(view, true, false, ct, settleDelayMs: 0);
                if (!PlayerViewBoundary.SameFrameScope(view, current) || current.Meta.SandboxFrame < view.Meta.SandboxFrame ||
                    ctx.LastRefreshFailed || !MapPingPanel.Available(current))
                    return new(false, "ERROR [MapMessagesUnavailable] No current map messages panel for this viewer.", audited, view, "MapMessagesUnavailable");
                if (!PanelPages.ReadSelection(MapPingPanel.Read(current), args.GetValueOrDefault("page"), out var pinPage, false))
                    return new(false, pinPage, audited, current, "InvalidPage", normTab);
                return new(true, pinPage, audited, current, TargetKey: normTab);
            }
            string number = normTarget;
            if (normTarget.Split(':', StringSplitOptions.TrimEntries) is [var peer, "sphere" or "exhaustion"])
                number = peer.StartsWith('e') ? peer[1..] : peer;
            if (DiplomaticTargets.Current(view) && (normTab == "diplomacy" || number != normTarget) &&
                int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int selectedPeer) &&
                !DiplomaticTargets.CanSuggest(view, selectedPeer))
                return new(false, DiplomaticTargets.UnavailableNumber(view), audited, view, "UnknownDiplomacySelector");
        }
        if (normTab == "events" && normTarget is "notifications" or "notification")
        {
            tab = "notifications";
            targetId = null;
        }
        else if (normTab == "society" && normTarget is "religion" or "faith" or "tenets" or "cultures" or "era" or "evolution" or "civics" or "ideology" or "laws" or "wonders" or "projects" or "deeds")
        {
            tab = normTarget;
            targetId = null;
        }
        else if (normTab == "science")
        {
            tab = "research";
        }
        else if (normTab is "eras_stars" or "era_stars")
        {
            tab = "rules";
            if (string.IsNullOrWhiteSpace(targetId))
                targetId = "eras_stars";
        }
        if ((tab ?? "economy").Trim().ToLowerInvariant() is "empire" or "cities" or "settlements" or
            "economy" or "resources" or "treasury" &&
            (ctx.EmpireIndex != view.Meta.EmpireIndex || ctx.Turn != view.Meta.Turn || !CityControlVisibility.Safe(view)))
            return new(false, "Refresh the current player's city and empire panels.", audited, view, "CityControlUnavailable");
        if(normTab!="diplomacy" && (normTarget=="ability_fx" || normTarget.StartsWith("ability_fx:",StringComparison.Ordinal)))
            return new(false,SanitizeWithWarning(WrongAbilityPanel(view,ctx.EmpireIndex,ctx.Turn,normTarget)),
                audited,view,"WrongAbilityPanel",normTab);
        string? resourceSelector = normTab == "trade" ? EnginePanelInspector.TradeResourceSelector(targetId) :
            normTab is "economy" or "resources" or "treasury" && EnginePanelInspector.IsResourceSelector(targetId)
                ? targetId : null;
        if (resourceSelector != null)
        {
            if (ctx.EmpireIndex != view.Meta.EmpireIndex || ctx.Turn != view.Meta.Turn || !CityControlVisibility.Safe(view))
                return new(false, "Refresh the current player's economy panel.", audited, view, "ResourceUnavailable");
            // Trade panels advertise this native selector too. Use the existing parser,
            // request scope, visibility and response checks before trying a resource key.
            if (normTab=="trade" && targetId is not null && !targetId.Any(char.IsControl) &&
                LiveEmpirePreviewPanel.TryParseSelector(tab,targetId,out var road) &&
                road?.Kind==HumankindArena.PlayerScope.EmpirePreviewChecks.TradeRoadsKind)
                return await LiveEmpirePreviewPanel.ReadAsync(view, ctx.EmpireIndex, ctx.Turn, tab!.Trim(), targetId.Trim(),
                    args.GetValueOrDefault("page"), ctx.Bridge == null ? null : ctx.Bridge.TryEmpirePreviewAsync, ct);
            if (!EnginePanelInspector.TryInspectResource(view, resourceSelector, out var detail))
                return new(false, detail, audited, view, "ResourceUnavailable", normTab);
            if (!PanelPages.ReadSelection(detail, args.GetValueOrDefault("page"), out var slice, false))
                return new(false, slice, audited, view, "InvalidPage", normTab);
            return new(true, slice, audited, view, TargetKey: normTab);
        }
        if (string.Equals(tab?.Trim(), "military", StringComparison.OrdinalIgnoreCase) &&
            targetId?.Trim().StartsWith("range:", StringComparison.OrdinalIgnoreCase) == true)
            return await LiveMovementPanel.ReadAsync(view, ctx.EmpireIndex, ctx.Turn, targetId.Trim(),
                args.GetValueOrDefault("page"), ctx.Bridge == null ? null : ctx.Bridge.TryMovementRangeAsync, ct, ctx.ReplyOnlyGuidance);
        if (string.Equals(tab?.Trim(), "military", StringComparison.OrdinalIgnoreCase) &&
            targetId?.Trim().StartsWith("actions:", StringComparison.OrdinalIgnoreCase) == true)
            return await LiveFormationPanel.ReadAsync(view, ctx.EmpireIndex, ctx.Turn, targetId.Trim(),
                args.GetValueOrDefault("page"), ctx.Bridge == null ? null : ctx.Bridge.TryFormationMenuAsync, ct, replyOnly: ctx.ReplyOnlyGuidance);
        if (string.Equals(tab?.Trim(), "military", StringComparison.OrdinalIgnoreCase) &&
            targetId?.Trim().StartsWith("army_actions:", StringComparison.OrdinalIgnoreCase) == true)
        {
            string rawSel = targetId.Trim();
            if (!EnginePanelInspector.TryParseArmyActionsSelector(rawSel, view, out ulong actArmyGuid, out int? actTargetTile))
                return new ToolProcessOutcome(false,
                    "ERROR [InvalidArmyActionsSelector]: Use `army_actions:<ownArmyId>` (or optional `army_actions:<ownArmyId>:<x>,<y>` / `:<tileIndex>`).",
                    audited, view, "InvalidArmyActionsSelector", "military");
            if (ctx.EmpireIndex != view.Meta.EmpireIndex || ctx.Turn != view.Meta.Turn ||
                !CombatPreviewChecks.OwnsArmy(view, actArmyGuid))
                return new ToolProcessOutcome(false,
                    $"ERROR [ArmyActionsOutOfScope]: Own army `{actArmyGuid}` was not found in your current roster.",
                    audited, view, "ArmyActionsOutOfScope", "military");
            if (actTargetTile.HasValue && !CombatPreviewChecks.VisibleTile(view, actTargetTile.Value))
                return new ToolProcessOutcome(false,
                    $"ERROR [ArmyActionsOutOfScope]: Tile `{actTargetTile.Value}` is not live-visible in your current map view.",
                    audited, view, "ArmyActionsOutOfScope", "military");
            if (ctx.Bridge == null)
                return new ToolProcessOutcome(false,
                    "ERROR [ArmyActionsUnavailable]: Offline snapshot — live bridge connection is required to inspect mixed-army per-unit actions.",
                    audited, view, "ArmyActionsUnavailable", "military");
            var actReq = new ArmyUnitsActionRequestDto
            {
                Viewer = ctx.EmpireIndex,
                GameId = view.Meta.GameId ?? string.Empty,
                LoadId = view.Meta.LoadId ?? string.Empty,
                Turn = ctx.Turn,
                ArmyGuid = actArmyGuid,
                TargetTileIndex = actTargetTile
            };
            var actResp = await ctx.Bridge.TryArmyUnitsActionAsync(actReq, view, ct);
            if (actResp == null)
                return new ToolProcessOutcome(false,
                    "ERROR [ArmyActionsUnavailable]: Could not confirm live mixed-army per-unit actions. Refresh and try again.",
                    audited, view, "ArmyActionsUnavailable", "military");
            string actText = SanitizeWithWarning(EnginePanelInspector.FormatArmyActionsPanel(view, actResp));
            if (!PanelPages.ReadSelection(actText, args.GetValueOrDefault("page"), out var actPage, false))
                return new ToolProcessOutcome(false, actPage, audited, view, "InvalidPage", "military");
            return new ToolProcessOutcome(actResp.Succeeded, actPage, audited, view,
                actResp.Succeeded ? "" : "ArmyActionsUnavailable", "military");
        }
        if (string.Equals(tab?.Trim(), "military", StringComparison.OrdinalIgnoreCase) &&
            targetId?.Trim().StartsWith("unit:", StringComparison.OrdinalIgnoreCase) == true)
            return await LiveUnitPanel.ReadAsync(view, ctx.EmpireIndex, ctx.Turn, targetId.Trim(),
                args.GetValueOrDefault("page"), ctx.Bridge == null ? null : ctx.Bridge.TryInspectDefinitionAsync, ct);
        if (string.Equals(tab?.Trim(), "military", StringComparison.OrdinalIgnoreCase) &&
            targetId?.Trim().StartsWith("bombard:", StringComparison.OrdinalIgnoreCase) == true)
            return await LiveStrikePanel.ReadAsync(view, ctx.EmpireIndex, ctx.Turn, targetId.Trim(),
                args.GetValueOrDefault("page"), ctx.Bridge == null ? null : ctx.Bridge.TryStrikePreviewAsync, ct);
        if (LiveCombatPreviewPanel.TryParseSelector(tab, targetId, out _))
            return await LiveCombatPreviewPanel.ReadAsync(view, ctx.EmpireIndex, ctx.Turn, tab!.Trim(), targetId!.Trim(),
                args.GetValueOrDefault("page"), ctx.Bridge == null ? null : ctx.Bridge.TryCombatPreviewAsync, ct,
                requireManualBattles: ctx.Config.RequireManualBattles, replyOnly: ctx.ReplyOnlyGuidance);
        if (IsCampUnitRule(tab,targetId))
            return await ReadCampRuleAsync(ctx,view,args.GetValueOrDefault("page"),audited,ct);
        if (LiveEmpirePreviewPanel.TryParseSelector(tab, targetId, out _) ||
            LiveEmpirePreviewPanel.IsCityRequest(tab, targetId) ||
            (EmpireNativeBreakdownPanels.IsPropertyBreakdownTabAllowed(tab) && EmpireNativeBreakdownPanels.IsReservedPropertyBreakdownSelector(targetId)) ||
            ((string.Equals(tab?.Trim(), "wonders", StringComparison.OrdinalIgnoreCase) ||
              string.Equals(tab?.Trim(), "projects", StringComparison.OrdinalIgnoreCase)) &&
             targetId?.Trim().StartsWith("project_cost:", StringComparison.OrdinalIgnoreCase) == true))
            return await LiveEmpirePreviewPanel.ReadAsync(view, ctx.EmpireIndex, ctx.Turn, tab!.Trim(), targetId!.Trim(),
                args.GetValueOrDefault("page"), ctx.Bridge == null ? null : ctx.Bridge.TryEmpirePreviewAsync, ct);
        if (LiveLateTelemetryPanel.IsExtraPreviewSelector(tab, targetId))
            return await LiveLateTelemetryPanel.ReadExtraPreviewAsync(view, ctx.EmpireIndex, ctx.Turn, tab!.Trim(), targetId!.Trim(),
                args.GetValueOrDefault("page"), ctx.Bridge == null ? null : ctx.Bridge.TryExtraPreviewAsync, ct);
        if (LiveLateTelemetryPanel.IsLateTelemetrySelector(tab, targetId))
            return LiveLateTelemetryPanel.ReadLateTelemetry(view, tab!.Trim(), targetId!.Trim(), args.GetValueOrDefault("page"), ResolvePanelHighCapacity(ctx));
        if (string.Equals(tab?.Trim(), "military", StringComparison.OrdinalIgnoreCase) &&
            targetId?.Trim().StartsWith("battle:", StringComparison.OrdinalIgnoreCase) == true &&
            targetId.Count(c => c == ':') > 1 &&
            !(targetId.Count(c => c == ':') == 2 && targetId.Split(':')[2].Trim().ToLowerInvariant() is "targets" or "roster" or "terrain" or "support"))
            return await LiveBattleCellPanel.ReadAsync(view, ctx.EmpireIndex, ctx.Turn, targetId.Trim(),
                args.GetValueOrDefault("page"), ctx.Bridge == null ? null : ctx.Bridge.TryBattleCellAsync, ct,
                ctx.Bridge == null ? null : ctx.Bridge.TryBattleTargetsAsync,
                ctx.Bridge == null ? null : ctx.Bridge.TryBattleCellsBatchAsync);
        if (targetId?.Trim().StartsWith("effects:", StringComparison.OrdinalIgnoreCase) == true)
            return await LiveEffectPanel.ReadAsync(view, ctx.EmpireIndex, tab, targetId, args.GetValueOrDefault("page"),
                ctx.Bridge == null ? null : ctx.Bridge.TryInspectDefinitionAsync, ct);
        if (string.Equals(tab?.Trim(), "diplomacy", StringComparison.OrdinalIgnoreCase) &&
            LiveDiplomacyDetailsPanel.TryParseSelector(targetId, out _, out _))
            return await LiveDiplomacyDetailsPanel.ReadAsync(view, ctx.EmpireIndex, ctx.Turn, targetId!.Trim(),
                args.GetValueOrDefault("page"), ctx.Bridge == null ? null : ctx.Bridge.TryDiplomacyDetailsAsync, ct);
        if (string.Equals(tab?.Trim(), "diplomacy", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(targetId?.Trim(), "congress", StringComparison.OrdinalIgnoreCase))
        {
            string congressText = LateSocietyEconomyPanels.FormatInternationalCongressPanel(view);
            if (view.UnavailableSections is { Count: > 0 })
                congressText = $"**Unavailable this frame** {string.Join(", ", view.UnavailableSections)}. Affected values are unknown.\n" + congressText;
            congressText = SanitizeWithWarning(congressText);
            if (!PanelPages.ReadSelection(congressText, args.GetValueOrDefault("page"), out var congressPage, false))
                return new ToolProcessOutcome(false, congressPage, audited, view, ErrorCode: "InvalidPage", TargetKey: "diplomacy");
            return new ToolProcessOutcome(true, congressPage, audited, view, TargetKey: "diplomacy");
        }
        bool isMinorsTab = string.Equals(tab?.Trim(), "minors", StringComparison.OrdinalIgnoreCase);
        bool isDiplomacyMinorsTarget = string.Equals(tab?.Trim(), "diplomacy", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(targetId?.Trim(), "minors", StringComparison.OrdinalIgnoreCase);
        if ((isMinorsTab && string.IsNullOrWhiteSpace(targetId)) || isDiplomacyMinorsTarget)
        {
            string minorsText = EnginePanelInspector.FormatMinorsOnlyPanel(view);
            if (view.UnavailableSections is { Count: > 0 })
                minorsText = $"**Unavailable this frame** {string.Join(", ", view.UnavailableSections)}. Affected values are unknown.\n" + minorsText;
            minorsText = SanitizeWithWarning(minorsText);
            string targetKey = isMinorsTab ? "minors" : "diplomacy";
            if (!PanelPages.ReadSelection(minorsText, args.GetValueOrDefault("page"), out var minorsPage, false))
                return new ToolProcessOutcome(false, minorsPage, audited, view, ErrorCode: "InvalidPage", TargetKey: targetKey);
            return new ToolProcessOutcome(true, minorsPage, audited, view, TargetKey: targetKey);
        }
        if (string.Equals(tab?.Trim(), "rules", StringComparison.OrdinalIgnoreCase))
        {
            if(!CurrentRulesPanel.SupportsSection(targetId))
                return new(false,"ERROR [UnknownRulesSection] Choose a rules section from "+string.Join(", ",CurrentRulesPanel.SectionNames)+".",
                    audited,view,"UnknownRulesSection","rules");
            if (ctx.Bridge == null)
                return ReadOfflineMatchRulesPanel(ctx, view, targetId, args.GetValueOrDefault("page"), audited);
            return await ReadMatchRulesPanelAsync(ctx, view, targetId, args.GetValueOrDefault("page"), audited, ct);
        }
        if (normTab is "research" or "tech" or "technologies" or "science" && EnginePanelInspector.IsResearchTreeSelector(targetId))
            return await ReadResearchTreePanelAsync(ctx, view, args.GetValueOrDefault("page"), audited, ct);
        // Batch 3 (P4/P12): pass the run directory so view_panel(tab="notes") can render the FULL
        // persisted [L4] notebook (all pins + chronicle) instead of the prompt-truncated digest.
        string lowerTab = (tab ?? "economy").Trim().ToLowerInvariant();
        string selection = targetId?.Trim() ?? "";
        if(UnknownEmpireSelector(lowerTab,selection))
            return new(false,"ERROR [UnknownEmpireSelector] Omit targetId for the empire overview. Use prop:list, prop:<name>, "+
                "property_breakdown:<entityGuid>:<property> or status_fx:<entityGuid> for a live reading.",
                audited,view,"UnknownEmpireSelector",lowerTab);
        if (lowerTab is "diplomacy" or "minors" && selection.Length > 0 &&
            !int.TryParse(selection, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            return new ToolProcessOutcome(
                false,
                DiplomaticTargets.Current(view)
                    ? "ERROR [UnknownDiplomacySelector]: " + DiplomaticTargets.Hint(view)
                    : $"ERROR [UnknownDiplomacySelector]: Unrecognized diplomacy targetId='{selection}'. " + DiplomaticTargets.Template,
                audited,
                view,
                "UnknownDiplomacySelector",
                lowerTab);
        }
        if (lowerTab is "military" or "armies" or "battles" && selection.Length > 0 &&
            !EnginePanelInspector.IsRecognizedStaticMilitarySelector(selection))
        {
            return new ToolProcessOutcome(
                false,
                EnginePanelInspector.FormatUnknownMilitarySelectorError(selection),
                audited,
                view,
                "UnknownMilitarySelector",
                lowerTab);
        }
        bool groupMessages = false;
        if (lowerTab == "messages")
        {
            if (ctx.EmpireIndex != view.Meta.EmpireIndex || ctx.Turn != view.Meta.Turn || !DiplomaticMailbox.Scoped(view))
                return new(false, "Refresh your own mailbox before reading messages.", audited, view, "MailboxUnavailable", lowerTab);
            if (!DiplomaticMailbox.Supports(view, selection, out bool ownPage))
                return new(false, DiplomaticMailbox.SelectorHint(view),
                    audited, view, "UnknownMessageSelector", lowerTab);
            groupMessages = !ownPage;
        }
        bool highCapacity = ResolvePanelHighCapacity(ctx);
        int suffix = selection.LastIndexOf(":p", StringComparison.OrdinalIgnoreCase);
        bool legacy = suffix >= 0 && int.TryParse(selection.AsSpan(suffix + 2), out _);
        IEnumerable<string>? grouped = lowerTab switch
        {
            "research" or "tech" or "technologies" or "science" when !legacy && (selection.StartsWith("era:", StringComparison.OrdinalIgnoreCase) ||
                selection.StartsWith("unlock:", StringComparison.OrdinalIgnoreCase)) =>
                EnginePanelInspector.ResearchGroups(view, selection, pageSize: null, highCapacity: highCapacity),
            "messages" when groupMessages =>
                DiplomaticMailbox.Groups(view, selection, pageSize: null, highCapacity: highCapacity),
            _ => null
        };
        if (grouped != null)
        {
            bool read = PanelPages.TryGroup(grouped, args.GetValueOrDefault("page"), out string part);
            return new ToolProcessOutcome(read, part, audited, view, read ? "" : "InvalidPage", lowerTab);
        }
        bool city = lowerTab is "cities" or "settlements";
        bool index = city && (string.IsNullOrWhiteSpace(targetId) || string.Equals(targetId, "index", StringComparison.OrdinalIgnoreCase));
        bool full = city && string.Equals(targetId, "full", StringComparison.OrdinalIgnoreCase);
        if (city && selection.EndsWith(":placements", StringComparison.OrdinalIgnoreCase))
            return await ReadPlacementPage(view, ctx.EmpireIndex, ctx.Turn, selection, args.GetValueOrDefault("page"),
                ctx.Bridge == null ? null : ctx.Bridge.TryPreviewDistrictPlacementAsync, ct);
        if (city && EnginePanelInspector.TryFormatBuiltDistrictsPanel(view, selection, out string builtDistrictsText))
        {
            if (builtDistrictsText.StartsWith("ERROR:", StringComparison.Ordinal))
                return new ToolProcessOutcome(false, builtDistrictsText, audited, view, "InvalidCitySelection", lowerTab);
            if (!PanelPages.ReadSelection(SanitizeWithWarning(builtDistrictsText), args.GetValueOrDefault("page"), out var bdPage, true))
                return new ToolProcessOutcome(false, bdPage, audited, view, ErrorCode: "InvalidPage", TargetKey: lowerTab);
            return new ToolProcessOutcome(true, bdPage, audited, view, TargetKey: lowerTab);
        }
        var display = view;
        string supplement = "";
        if (city && selection.Contains("district", StringComparison.OrdinalIgnoreCase) && ctx.Bridge != null &&
            ctx.EmpireIndex == view.Meta.EmpireIndex && ctx.Turn == view.Meta.Turn)
            (display, supplement) = await ReadDistrictCatalog(view, selection, ctx.Bridge.TryPreviewDistrictPlacementAsync, ct);
        MatchRulesSnapshotDto? panelMatchRules = null;
        EmpireLiveRulesDto? panelLiveRules = null;
        if (!index)
        {
            if (city)
            {
                panelMatchRules = ctx.Bridge != null
                    ? await ctx.Bridge.GetCachedMatchRulesAsync(display.Meta.GameId, ct)
                    : TryLoadOfflineMatchRules(display, ctx.OfflineSidecarDirectory);
                if (!IsMatchRulesInScope(display, panelMatchRules))
                    panelMatchRules = null;
            }
            else if (lowerTab is "economy" or "resources" or "treasury")
            {
                if (ctx.Bridge != null)
                {
                    if (ctx.EmpireIndex == display.Meta.EmpireIndex && ctx.Turn == display.Meta.Turn)
                        panelLiveRules = await ctx.Bridge.GetEmpireLiveRulesAsync(ctx.EmpireIndex, ct);
                }
                else
                {
                    panelLiveRules = TryLoadOfflineLiveRules(display, ctx.OfflineSidecarDirectory);
                }
                if (!IsLiveRulesInScope(display, panelLiveRules))
                    panelLiveRules = null;
            }
        }
        bool replyMilitary = ctx.ReplyOnlyGuidance && lowerTab is ("military" or "armies" or "battles");
        if (replyMilitary && (ctx.EmpireIndex != display.Meta.EmpireIndex || ctx.Turn != display.Meta.Turn))
            return new(false, ToolSessionContext.NoLiveView, audited, view, "SnapshotUnavailable", lowerTab);
        string renderedPanel = index ? string.Empty : replyMilitary
            ? EnginePanelInspector.InspectReplyMilitary(display, targetId, highCapacity)
            : highCapacity
            ? EnginePanelInspector.InspectPanel(
                display, tab, full ? null : targetId,
                ctx.PublicFameEraStars, ctx.Recorder?.RunDirectory,
                panelMatchRules, panelLiveRules, highCapacity: true)
            : EnginePanelInspector.InspectPanel(
                display, tab, full ? null : targetId,
                ctx.PublicFameEraStars, ctx.Recorder?.RunDirectory,
                panelMatchRules, panelLiveRules);
        string panelText = index ? EnginePanelInspector.SettlementIndex(view) :
            supplement + renderedPanel;
        if (city && panelText.StartsWith("ERROR:", StringComparison.Ordinal))
            return new(false, CitySelectorRecovery(view,ctx.EmpireIndex,ctx.Turn,targetId,panelText), audited, view, "InvalidCitySelection", lowerTab);
        if ((lowerTab is "diplomacy" or "minors") && ctx.DemandProjector != null)
        {
            int? filterEmp = int.TryParse(targetId?.Trim(), out int fe) ? fe : null;
            string outgoingSec = ctx.DemandProjector.FormatViewerOutgoingProposalsSection(ctx.EmpireIndex, view, filterEmp);
            if (!string.IsNullOrEmpty(outgoingSec))
                panelText = $"{panelText}\n\n{outgoingSec}";
        }
        bool selectedPage=PanelPages.ReadSelection(panelText, args.GetValueOrDefault("page"), out var pageText, city);
        if(city)pageText=CityPageIdentity.Describe(display,ctx.EmpireIndex,ctx.Turn,targetId,pageText,selectedPage);
        if(city)pageText=CityPageIdentity.SingleSelection(index?view:display,ctx.EmpireIndex,ctx.Turn,targetId,pageText,selectedPage);
        if(lowerTab=="cities")pageText=CityCatalogClauses.Guide(display,ctx.EmpireIndex,ctx.Turn,targetId,pageText,selectedPage);
        if (!selectedPage)
            return new ToolProcessOutcome(false, pageText, audited, view, ErrorCode: "InvalidPage", TargetKey: tab ?? "economy");
        return new ToolProcessOutcome(true, pageText, audited, view, TargetKey: tab ?? "economy");
    }

    private static bool ResolvePanelHighCapacity(ToolSessionContext ctx)
    {
        var cb = ctx.Config?.ContextBudget;
        if (cb == null || !cb.EnableHighCapacityPromptBudget || cb.ContextWindowTokens <= 0)
            return false;
        // Bare offline unit-test contexts (Bridge == null && Recorder == null, e.g. PlayerPanelTests)
        // expect legacy 6-row research / 8-row message paging; activate unthrottled HighCapacity
        // panel paging automatically for live/recorded sessions.
        if (ctx.Bridge == null && ctx.Recorder == null)
            return false;
        var profile = ctx.Config != null ? ctx.Config.ResolveProfileForEmpire(ctx.EmpireIndex) : null;
        return EmpireTurnToolSession.ResolvePromptPolicy(cb, profile).IsHighCapacity;
    }

    private static ToolProcessOutcome ReadOfflineMatchRulesPanel(
        ToolSessionContext ctx,
        EmpireCompleteHumanView view,
        string? section,
        string? page,
        List<(GameActionCommandDto Cmd, GameActionResultDto Res)> audited)
    {
        var matchRules = TryLoadOfflineMatchRules(view, ctx.OfflineSidecarDirectory);
        var liveRules = TryLoadOfflineLiveRules(view, ctx.OfflineSidecarDirectory);
        string panelText = CurrentRulesPanel.Format(view, matchRules, liveRules, section, ctx.OfflineSidecarDirectory);
        if (view.UnavailableSections is { Count: > 0 })
            panelText = $"**Unavailable this frame** {string.Join(", ", view.UnavailableSections)}. Affected values are unknown.\n" + panelText;
        panelText = SanitizeWithWarning(panelText);

        string targetKey = string.IsNullOrWhiteSpace(section) ? "rules" : $"rules:{section.Trim()}";
        if (!PanelPages.ReadSelection(panelText, page, out var pageText, false))
            return new ToolProcessOutcome(false, pageText, audited, view, ErrorCode: "InvalidPage", TargetKey: targetKey);
        return new ToolProcessOutcome(true, pageText, audited, view, TargetKey: targetKey);
    }

    internal static MatchRulesSnapshotDto? TryLoadOfflineMatchRules(
        EmpireCompleteHumanView view,
        string? sidecarDirectory)
    {
        if (view?.Meta == null || string.IsNullOrWhiteSpace(sidecarDirectory))
            return null;
        if (!EnginePanelInspector.TryLoadOfflineSidecar<MatchRulesSnapshotDto>(
                sidecarDirectory, MatchRulesSidecarFileName, out var sidecar, out _))
            return null;
        return IsOfflineMatchRulesPinned(view, sidecar) ? sidecar : null;
    }

    internal static EmpireLiveRulesDto? TryLoadOfflineLiveRules(
        EmpireCompleteHumanView view,
        string? sidecarDirectory)
    {
        if (view?.Meta == null || string.IsNullOrWhiteSpace(sidecarDirectory))
            return null;
        if (!EnginePanelInspector.TryLoadOfflineSidecar<EmpireLiveRulesDto>(
                sidecarDirectory, EnginePanelInspector.LiveRulesSidecarFileName, out var sidecar, out _))
            return null;
        return IsOfflineLiveRulesPinned(view, sidecar) ? sidecar : null;
    }

    private static bool IsOfflineMatchRulesPinned(EmpireCompleteHumanView view, MatchRulesSnapshotDto? sidecar) =>
        sidecar != null &&
        view?.Meta != null &&
        !string.IsNullOrWhiteSpace(sidecar.GameId) &&
        string.Equals(sidecar.GameId, view.Meta.GameId, StringComparison.Ordinal) &&
        !string.IsNullOrWhiteSpace(sidecar.LoadId) &&
        string.Equals(sidecar.LoadId, view.Meta.LoadId, StringComparison.Ordinal) &&
        sidecar.ExtractedTurn.HasValue && sidecar.ExtractedTurn.Value == view.Meta.Turn &&
        sidecar.SandboxFrame.HasValue && sidecar.SandboxFrame.Value >= 0 &&
        sidecar.SandboxFrame.Value >= view.Meta.SandboxFrame;

    private static bool IsOfflineLiveRulesPinned(EmpireCompleteHumanView view, EmpireLiveRulesDto? sidecar) =>
        sidecar != null &&
        view?.Meta != null &&
        sidecar.EmpireIndex == view.Meta.EmpireIndex &&
        !string.IsNullOrWhiteSpace(sidecar.GameId) &&
        string.Equals(sidecar.GameId, view.Meta.GameId, StringComparison.Ordinal) &&
        !string.IsNullOrWhiteSpace(sidecar.LoadId) &&
        string.Equals(sidecar.LoadId, view.Meta.LoadId, StringComparison.Ordinal) &&
        sidecar.Turn.HasValue && sidecar.Turn.Value == view.Meta.Turn &&
        sidecar.SandboxFrame.HasValue && sidecar.SandboxFrame.Value >= 0 &&
        sidecar.SandboxFrame.Value >= view.Meta.SandboxFrame;

    private static bool IsMatchRulesInScope(EmpireCompleteHumanView view, MatchRulesSnapshotDto? matchRules)
    {
        if (matchRules == null || view?.Meta == null) return false;
        if (matchRules.ExtractedTurn.HasValue && matchRules.ExtractedTurn != view.Meta.Turn) return false;
        if (matchRules.LoadId != null &&
            (matchRules.LoadId != view.Meta.LoadId ||
             matchRules.ExtractedTurn != view.Meta.Turn ||
             matchRules.SandboxFrame is not >= 0 ||
             matchRules.SandboxFrame < view.Meta.SandboxFrame))
            return false;
        string viewGameId = view.Meta.GameId ?? string.Empty;
        string ruleGameId = matchRules.GameId ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(viewGameId) && !string.IsNullOrWhiteSpace(ruleGameId) &&
            !string.Equals(viewGameId, ruleGameId, StringComparison.Ordinal))
            return false;
        return true;
    }

    private static bool IsLiveRulesInScope(EmpireCompleteHumanView view, EmpireLiveRulesDto? liveRules)
    {
        if (liveRules == null || view?.Meta == null) return false;
        if (liveRules.EmpireIndex != view.Meta.EmpireIndex) return false;
        if (liveRules.Turn.HasValue && liveRules.Turn != view.Meta.Turn) return false;
        if (liveRules.LoadId != null &&
            (liveRules.LoadId != view.Meta.LoadId ||
             liveRules.Turn != view.Meta.Turn ||
             liveRules.SandboxFrame is not >= 0 ||
             liveRules.SandboxFrame < view.Meta.SandboxFrame))
            return false;
        string viewGameId = view.Meta.GameId ?? string.Empty;
        string liveGameId = liveRules.GameId ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(viewGameId) && !string.IsNullOrWhiteSpace(liveGameId) &&
            !string.Equals(viewGameId, liveGameId, StringComparison.Ordinal))
            return false;
        return true;
    }
}
