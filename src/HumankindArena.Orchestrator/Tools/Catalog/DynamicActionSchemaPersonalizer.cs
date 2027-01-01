using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Personalizes dynamic diplomacy, minor-faction, surrender, consulate, and congress tool schemas
/// from the seat's live player-visible view while strictly enforcing anti-cheat stripping and FoW privacy.
/// Never mutates <see cref="TurnToolCatalog.AllSpecs"/>.
/// </summary>
internal static partial class DynamicActionSchemaPersonalizer
{
    private static readonly HashSet<string> ExpansionOnlyDiplomacyActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "DeclareInternationalCrisis",
        "ProposeInternationalCrisisCompliance"
    };

    internal static void ApplyDynamicSchemas(
        List<JsonObject> activeTools,
        EmpireCompleteHumanView view,
        EmpireLiveRulesDto? liveRules = null,
        bool requireManualBattles = false,
        bool replyOnly = false)
    {
        if (activeTools == null || view?.Meta == null)
            return;

        foreach (var tool in activeTools)
        {
            if (tool?["function"] is not JsonObject fn)
                continue;
            string? toolName = fn["name"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(toolName) || fn["parameters"] is not JsonObject parameters)
                continue;
            Enrich(toolName, parameters, view, liveRules, requireManualBattles, replyOnly);
        }
    }

    internal static void ApplyDynamicSchemas(
        DynamicToolPaletteSnapshot palette,
        EmpireCompleteHumanView view,
        EmpireLiveRulesDto? liveRules = null,
        bool requireManualBattles = false,
        bool replyOnly = false)
    {
        if (palette?.OpenAiTools == null || palette.ActiveToolNames == null || view?.Meta == null)
            return;

        for (int i = 0; i < palette.ActiveToolNames.Count && i < palette.OpenAiTools.Count; i++)
        {
            string name = palette.ActiveToolNames[i];
            if (string.Equals(name, "use_affinity", StringComparison.OrdinalIgnoreCase) &&
                TurnToolCatalog.AllSpecs.TryGetValue("use_affinity", out var affinitySpec))
            {
                palette.OpenAiTools[i] = TurnToolCatalog.AffinityDefinition(affinitySpec, view);
                continue;
            }
            if (!IsHandledTool(name))
                continue;
            if (JsonSerializer.SerializeToNode(palette.OpenAiTools[i]) is not JsonObject clone)
                continue;
            if (clone["function"]?["parameters"] is JsonObject parameters)
            {
                Enrich(name, parameters, view, liveRules, requireManualBattles, replyOnly);
                palette.OpenAiTools[i] = clone;
            }
        }
    }

    internal static void Enrich(
        string toolName,
        JsonObject parameters,
        EmpireCompleteHumanView view,
        EmpireLiveRulesDto? liveRules = null,
        bool requireManualBattles = false,
        bool replyOnly = false)
    {
        _ = liveRules;
        if (string.IsNullOrWhiteSpace(toolName) || parameters == null || view?.Meta == null)
            return;
        if (parameters["properties"] is not JsonObject props)
            return;

        switch (toolName.Trim().ToLowerInvariant())
        {
            case "diplomacy":
                if (view.Diplomacy != null) EnrichDiplomacy(props, view, replyOnly);
                break;
            case "minor_action":
                if (view.Diplomacy != null) EnrichMinorAction(props, view);
                break;
            case "surrender_terms":
                if (view.Diplomacy != null) EnrichSurrenderTerms(props, view, replyOnly);
                break;
            case "consulate_action":
                if (view.Diplomacy != null) EnrichConsulateAction(props, view);
                break;
            case "congress_action":
                EnrichCongressAction(props, view);
                break;
            case "army_cursor_preview":
            case "army_cursor_order":
            case "army_upkeep":
            case "air_command":
            case "agent_action":
            case "battle_command":
            case "siege_command":
            case "attack":
            case "army_transfer":
                EnrichMilitarySchema(toolName, parameters, view, requireManualBattles, replyOnly);
                break;
            case "city_admin":
                EnrichCityAdmin(props, view);
                break;
            case "city_queue":
                EnrichCityQueue(props, view);
                break;
            case "city_buyout":
                EnrichCityBuyout(props, view);
                break;
            case "develop_deposit":
                EnrichDevelopDeposit(props, view);
                break;
            case "research_queue":
                EnrichResearchQueue(props, view);
                ResearchLinkCue(parameters, view, replyOnly);
                break;
            case "grievance":
                EnrichGrievance(props, view);
                break;
            case "trade_buy":
                EnrichTradeBuy(props, view);
                break;
            case "map_ping":
                EnrichMapPing(props, view);
                break;
            case "battle_preview":
                EnrichBattlePreview(props, view);
                break;
            case "move_army":
                EnrichMoveArmy(props, view);
                break;
            case "acknowledge_report":
                EnrichAcknowledgeReport(props, view, replyOnly);
                break;
            case "advance_era":
                EnrichAdvanceEra(props, view);
                break;
            case "culture_transition":
                EnrichCultureTransition(props, view);
                break;
            case "claim_wonder":
                EnrichClaimWonder(props, view);
                break;
            case "enact_civic":
                EnrichEnactCivic(props, view);
                break;
            case "repeal_civic":
                EnrichRepealCivic(props, view);
                break;
            case "resolve_event":
                EnrichResolveEvent(props, view);
                break;
            case "pick_tenet":
                EnrichPickTenet(props, view);
                break;
            case "change_unit_spawn_position":
                EnrichChangeUnitSpawnPosition(props, view);
                break;
            case "city_workers":
                EnrichCityWorkers(props, view);
                break;
        }
    }

    private static bool IsHandledTool(string? toolName) =>
        !string.IsNullOrWhiteSpace(toolName) &&
        toolName.Trim().ToLowerInvariant() is
            "diplomacy" or "minor_action" or "surrender_terms" or "consulate_action" or "congress_action" or
            "army_cursor_preview" or "army_cursor_order" or "army_upkeep" or "air_command" or "agent_action" or
            "battle_command" or "siege_command" or "attack" or "army_transfer" or
            "city_admin" or "city_queue" or "city_buyout" or "develop_deposit" or
            "research_queue" or "grievance" or "trade_buy" or "map_ping" or
            "battle_preview" or "move_army" or "acknowledge_report" or
            "culture_transition" or "advance_era" or "change_unit_spawn_position" or "city_workers" or
            "claim_wonder" or "enact_civic" or "repeal_civic" or "resolve_event" or "pick_tenet";

    private static bool IsSafeActionName(string? name) =>
        !string.IsNullOrWhiteSpace(name) &&
        !DiplomacyActionCanonicalizer.IsForbiddenCheat(name);

    private static void EnrichDiplomacy(JsonObject props, EmpireCompleteHumanView view, bool replyOnly)
    {
        var actions = new SortedSet<string>(StringComparer.Ordinal);
        var peers = new SortedSet<int>();
        bool canStartGift = false;
        bool canEditGift = false;
        bool canReviewGift = false;
        bool expansionActive = view.Diplomacy?.ExpansionActive == true;

        if (view.Diplomacy?.MajorRelations != null)
        foreach (var rel in view.Diplomacy.MajorRelations)
        {
            if (rel == null || rel.OtherEmpireIndex == view.Meta.EmpireIndex)
                continue;
            if (!DiplomaticViewerRules.KnowsMajor(view.Meta, rel.OtherEmpireIndex))
                continue;

            peers.Add(rel.OtherEmpireIndex);
            bool relCanStart = GiftOfferRules.CanStart(view, rel);
            bool relHasDraft = rel.GiftDraft != null;
            bool relCanEdit = GiftOfferRules.CanEdit(view, rel) || (relHasDraft && !rel.GiftDraft!.CancelOnly && !GiftOfferRules.CanReview(view, rel));
            bool relCanReview = GiftOfferRules.CanReview(view, rel) || relHasDraft;
            if (relCanStart) canStartGift = true;
            if (relCanEdit) canEditGift = true;
            if (relCanReview) canReviewGift = true;

            if (rel.AvailableActions == null)
                continue;
            foreach (var opt in rel.AvailableActions)
            {
                if (opt == null || !opt.IsAvailable || !IsSafeActionName(opt.Action))
                    continue;
                string trimmedAction = opt.Action.Trim();
                var resolved = DiplomacyActionCanonicalizer.Resolve(trimmedAction);
                if (resolved.Route == DiplomacyActionCanonicalizer.Route.Rejected)
                    continue;
                if (!expansionActive &&
                    (ExpansionOnlyDiplomacyActions.Contains(trimmedAction) ||
                     ExpansionOnlyDiplomacyActions.Contains(resolved.Action)))
                    continue;
                if (resolved.Route == DiplomacyActionCanonicalizer.Route.ConfigureGift)
                {
                    if (string.Equals(trimmedAction, "ProposeGift", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!relCanEdit) continue;
                        // Preserve SR08-2 compatibility when a live gift draft exists with ProposeGift available.
                        if (!GiftOfferRules.CanReview(view, rel)) canStartGift = true;
                    }
                }
                actions.Add(trimmedAction);
            }
        }

        if (canStartGift && IsSafeActionName("OpenGift")) actions.Add("OpenGift");
        if (canEditGift)
        {
            if (IsSafeActionName("SetGiftAmount")) actions.Add("SetGiftAmount");
            if (IsSafeActionName("SetGiftEntity")) actions.Add("SetGiftEntity");
        }
        if (canReviewGift && IsSafeActionName("CancelGift")) actions.Add("CancelGift");
        bool anyGiftVerb = canStartGift || canEditGift || canReviewGift;

        if (props["action"] is JsonObject actionProp)
        {
            if (actions.Count > 0)
            {
                actionProp["enum"] = JsonSerializer.SerializeToNode(actions.ToArray());
                string giftFlowNote = canEditGift || canReviewGift
                    ? " Gift flow: OpenGift -> SetGiftAmount(Money|Influence <= 16777.216) / SetGiftEntity(giftEntityId,include) -> ProposeGift."
                    : canStartGift
                        ? " Gift flow: OpenGift -> SetGiftAmount(Money|Influence <= 16777.216) / SetGiftEntity(giftEntityId,include) -> ProposeGift (SetGiftAmount, SetGiftEntity, ProposeGift, CancelGift unlock dynamically into this enum after OpenGift creates a draft)."
                        : string.Empty;
                actionProp["description"] = DiplomacyAgreementOptions.Describe(view, actions, replyOnly) + giftFlowNote;
            }
            else
            {
                if (!expansionActive && actionProp["enum"] is JsonArray existingEnum)
                {
                    var filtered = existingEnum
                        .Select(n => n?.GetValue<string>())
                        .Where(s => !string.IsNullOrWhiteSpace(s) && !ExpansionOnlyDiplomacyActions.Contains(s!))
                        .ToArray();
                    actionProp["enum"] = JsonSerializer.SerializeToNode(filtered);
                }
                actionProp["description"] = $"Live-filtered DiplomaticAction.{BattlePreviewLiveNoteMarker} No live-legal actions currently advertised for visible contacts (wait for diplomacy state change or refresh panel).";
            }
        }
        if (peers.Count > 0 && props["empireId"] is JsonObject peerProp)
        {
            peerProp["enum"] = JsonSerializer.SerializeToNode(peers.ToArray());
            peerProp["description"] = $"Action parameter empireId can be {string.Join("/", peers)}. Some contacts may lack a numeric detail page.";
        }
        NarrowDiplomacyCurrency(props, view);
    }

    private static void EnrichMinorAction(JsonObject props, EmpireCompleteHumanView view)
    {
        var ops = new SortedSet<string>(StringComparer.Ordinal);
        var minorIds = new SortedSet<int>();
        var readyTreaties = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var mf in view.Diplomacy.KnownMinorFactions)
        {
            if (mf == null || mf.MinorEmpireIndex < 0)
                continue;
            if (!DiplomaticViewerRules.KnowsMinor(view, mf.MinorEmpireIndex))
                continue;
            if (string.Equals(mf.Status, "NotVisible", StringComparison.OrdinalIgnoreCase))
                continue;

            minorIds.Add(mf.MinorEmpireIndex);

            bool patronizeBlocked = !string.IsNullOrWhiteSpace(mf.PatronizeFailures) &&
                                    !mf.PatronizeFailures.Equals("None", StringComparison.OrdinalIgnoreCase);
            if (!patronizeBlocked || mf.MoneyInvestmentLevel.HasValue || mf.InfluenceInvestmentLevel.HasValue)
                ops.Add("patronize");

            if (mf.EnactTreatyFailures != null)
            {
                foreach (string row in mf.EnactTreatyFailures)
                {
                    if (string.IsNullOrWhiteSpace(row))
                        continue;
                    int eq = row.IndexOf('=');
                    if (eq <= 0)
                        continue;
                    string treatyName = row[..eq].Trim();
                    string flags = row[(eq + 1)..].Trim();
                    if (flags.Equals("None", StringComparison.OrdinalIgnoreCase) && IsSafeActionName(treatyName))
                    {
                        ops.Add("treaty");
                        readyTreaties.Add(treatyName);
                    }
                }
            }

            if (mf.RentableArmies != null && mf.RentableArmies.Any(a => a != null && a.ArmyGuid != 0 && a.CanRentNow != false))
                ops.Add("rent_army");

            if (mf.CampRequests != null && mf.CampRequests.Count > 0)
                ops.Add("give_camp");
        }

        if (ops.Count > 0 && props["op"] is JsonObject opProp)
        {
            opProp["enum"] = JsonSerializer.SerializeToNode(ops.ToArray());
            opProp["description"] = $"Live minor ops: {string.Join("|", ops)}.";
        }
        if (minorIds.Count > 0 && props["minorId"] is JsonObject minorProp)
        {
            minorProp["enum"] = JsonSerializer.SerializeToNode(minorIds.ToArray());
        }
        // Keep minor_action.treaty strictly typed as string without a fixed enum (per GameplayParityTests).
        if (readyTreaties.Count > 0 && props["treaty"] is JsonObject treatyProp)
        {
            treatyProp.Remove("enum");
            treatyProp["description"] = $"Treaty from panel (ready: {string.Join(", ", readyTreaties)}).";
        }
    }

    private static void EnrichSurrenderTerms(JsonObject props, EmpireCompleteHumanView view, bool replyOnly)
    {
        // NegotiationMenu.Apply has already excluded non-reply choices on a wake.
        var options = NegotiationMenu.Available(view, replies: replyOnly);
        if (options.Count == 0)
        {
            if (props["op"] is JsonObject emptyOpProp)
            {
                string baseDesc = StripLiveNote(emptyOpProp["description"]?.GetValue<string>() ?? string.Empty);
                emptyOpProp["description"] = $"{baseDesc}{BattlePreviewLiveNoteMarker} No surrender negotiation options currently available.";
            }
            return;
        }

        var ops = options.Values
            .SelectMany(list => list)
            .Where(IsSafeActionName)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();
        var peers = options.Keys.OrderBy(x => x).ToArray();

        if (peers.Length > 0 && props["empireId"] is JsonObject peerProp)
            peerProp["enum"] = JsonSerializer.SerializeToNode(peers);
        if (ops.Length > 0 && props["op"] is JsonObject opProp)
        {
            opProp["enum"] = JsonSerializer.SerializeToNode(ops);
            string pairs = string.Join(" ",
                options.OrderBy(kv => kv.Key)
                    .Select(kv => $"E{kv.Key}:{string.Join("/", kv.Value.Where(IsSafeActionName))}"));
            opProp["description"] = DiplomacyAgreementOptions.TermsSnapshot(view,pairs,replyOnly,
                ops.Any(op=>op is "force" or "propose"),options);
        }
    }

    private static void EnrichConsulateAction(JsonObject props, EmpireCompleteHumanView view)
    {
        if (view.Diplomacy.ExpansionActive != true)
        {
            if (props["op"] is JsonObject inactiveOpProp)
            {
                inactiveOpProp.Remove("enum");
                inactiveOpProp["description"] = "Unavailable while DiplomacyExpansionActive != true.";
            }
            return;
        }
        if (!ConsulateChoice.Scoped(view))
        {
            if (props["op"] is JsonObject unscopedOpProp)
            {
                string baseDesc = StripLiveNote(unscopedOpProp["description"]?.GetValue<string>() ?? string.Empty);
                unscopedOpProp["description"] = $"{baseDesc}{BattlePreviewLiveNoteMarker} No live consulate actions currently available or consulate state unconfirmed.";
            }
            return;
        }

        var ops = new SortedSet<string>(StringComparer.Ordinal);
        var peers = new SortedSet<int>();
        var actions = new SortedSet<string>(StringComparer.Ordinal);
        var agreements = new SortedSet<string>(StringComparer.Ordinal);

        var demil = view.Diplomacy.Demilitarization;
        if (demil != null && demil.Cooldown == 0 && demil.Flags == "None" && demil.Eligible.Count > 0)
            ops.Add("demilitarize");

        foreach (var rel in view.Diplomacy.MajorRelations)
        {
            if (rel == null || rel.OtherIsAlive != true || rel.OtherEmpireIndex == view.Meta.EmpireIndex)
                continue;
            if (!DiplomaticViewerRules.KnowsMajor(view.Meta, rel.OtherEmpireIndex))
                continue;

            bool hasRelOption = false;
            if (rel.ConsulateOptions != null)
            {
                foreach (var opt in rel.ConsulateOptions)
                {
                    if (!ConsulateChoice.Offered(view.Meta, rel, opt))
                        continue;
                    if (!IsSafeActionName(opt.Action) || !IsSafeActionName(opt.Agreement))
                        continue;
                    ops.Add("agreement");
                    actions.Add(opt.Action.Trim());
                    agreements.Add(opt.Agreement.Trim());
                    hasRelOption = true;
                }
            }

            if (view.Diplomacy.HasConsulate && rel.LeverageActions != null)
            {
                foreach (var lev in rel.LeverageActions)
                {
                    if (!ConsulateChoice.AvailableFor(rel, lev) || !IsSafeActionName(lev.Name))
                        continue;
                    ops.Add("leverage");
                    actions.Add(lev.Name.Trim());
                    hasRelOption = true;
                }
            }

            if (hasRelOption)
                peers.Add(rel.OtherEmpireIndex);
        }

        if (ops.Count > 0 && props["op"] is JsonObject opProp)
        {
            opProp["enum"] = JsonSerializer.SerializeToNode(ops.ToArray());
            opProp["description"] = $"Live consulate ops: {string.Join("|", ops)}.";
        }
        if (peers.Count > 0 && props["empireId"] is JsonObject peerProp)
            peerProp["enum"] = JsonSerializer.SerializeToNode(peers.ToArray());
        if (actions.Count > 0 && props["action"] is JsonObject actProp)
            actProp["description"] = $"Enabled actions: {string.Join(", ", actions)}.";
        if (agreements.Count > 0 && props["agreement"] is JsonObject agrProp)
            agrProp["description"] = $"Offered agreements: {string.Join(", ", agreements)}.";
        if (demil != null && demil.Cooldown == 0 && demil.Flags == "None" && demil.Eligible.Count > 0 &&
            props["territoryId"] is JsonObject terrProp)
        {
            terrProp["description"] = $"Eligible territoryId: {string.Join(", ", demil.Eligible.Select(id => id.ToString(CultureInfo.InvariantCulture)))}.";
        }
    }

    private static void EnrichCongressAction(JsonObject props, EmpireCompleteHumanView view)
    {
        if (view.Diplomacy?.ExpansionActive != true)
        {
            if (props["op"] is JsonObject inactiveOpProp)
            {
                inactiveOpProp.Remove("enum");
                inactiveOpProp["description"] = "Unavailable while DiplomacyExpansionActive != true.";
            }
            return;
        }
        var ic = view.Diplomacy.InternationalCongress;
        if (ic == null || !CongressRules.Scoped(view.Meta, ic) || ic.Options == null)
        {
            if (props["op"] is JsonObject unscopedOpProp)
            {
                string baseDesc = StripLiveNote(unscopedOpProp["description"]?.GetValue<string>() ?? string.Empty);
                unscopedOpProp["description"] = $"{baseDesc}{BattlePreviewLiveNoteMarker} No live congress actions currently available or congress state unconfirmed.";
            }
            return;
        }

        var ops = new SortedSet<string>(StringComparer.Ordinal);
        var sides = new SortedSet<string>(StringComparer.Ordinal);
        var civics = new SortedSet<string>(StringComparer.Ordinal);
        var crises = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var opt in ic.Options)
        {
            if (!CongressRules.Available(view.Meta, ic, opt) || !IsSafeActionName(opt.Action))
                continue;

            switch (opt.Action)
            {
                case "start_civic_vote":
                    ops.Add("start_civic_vote");
                    if (IsSafeActionName(opt.Definition))
                        civics.Add(opt.Definition.Trim());
                    break;
                case "VoteForCivicChoiceIndex":
                    ops.Add("vote_civic");
                    break;
                case "BribeForCivicVote":
                    ops.Add("bribe_civic");
                    break;
                case "SideWithCrisisDeclarator":
                    ops.Add("vote_crisis");
                    sides.Add("declarator");
                    if (!string.IsNullOrWhiteSpace(opt.CrisisSelection))
                        crises.Add(opt.CrisisSelection.Trim());
                    break;
                case "SideWithCrisisTargeted":
                    ops.Add("vote_crisis");
                    sides.Add("targeted");
                    if (!string.IsNullOrWhiteSpace(opt.CrisisSelection))
                        crises.Add(opt.CrisisSelection.Trim());
                    break;
                case "BribeForCrisisVote":
                    ops.Add("bribe_crisis");
                    if (!string.IsNullOrWhiteSpace(opt.CrisisSelection))
                        crises.Add(opt.CrisisSelection.Trim());
                    break;
                case "ContributeToIdeologicalConsensus":
                    ops.Add("contribute_consensus");
                    break;
            }
        }

        if (ops.Count > 0 && props["op"] is JsonObject opProp)
        {
            opProp["enum"] = JsonSerializer.SerializeToNode(ops.ToArray());
            opProp["description"] = $"Live congress ops: {string.Join("|", ops)}.";
        }
        else if (ops.Count == 0 && props["op"] is JsonObject emptyCongOpProp)
        {
            string baseDesc = StripLiveNote(emptyCongOpProp["description"]?.GetValue<string>() ?? string.Empty);
            emptyCongOpProp["description"] = $"{baseDesc}{BattlePreviewLiveNoteMarker} No live congress actions currently available.";
        }
        if (sides.Count > 0 && props["side"] is JsonObject sideProp)
            sideProp["enum"] = JsonSerializer.SerializeToNode(sides.ToArray());
        if (civics.Count > 0 && props["civic"] is JsonObject civicProp)
            civicProp["description"] = $"Proposable civic: {string.Join(", ", civics)}.";
        if (crises.Count > 0 && props["crisisId"] is JsonObject crisisProp)
            crisisProp["description"] = $"Active crisisId: {string.Join(", ", crises)}.";
    }

    private const string BattlePreviewLiveNoteMarker = " Live note:";

    private static readonly string[] CanonicalWorkerJobs = { "food", "industry", "money", "science" };

    private static string StripLiveNote(string text)
    {
        int idx = text.IndexOf(BattlePreviewLiveNoteMarker, StringComparison.Ordinal);
        return idx >= 0 ? text[..idx].TrimEnd() : text;
    }

    private static bool IsKnownNonNegativeFloat(float? value) =>
        value.HasValue && !float.IsNaN(value.Value) && !float.IsInfinity(value.Value) && value.Value >= 0f;

    private static void EnrichBattlePreview(JsonObject props, EmpireCompleteHumanView view)
    {
        if (view.Military == null || view.Meta.EmpireIndex < 0)
            return;
        int me = view.Meta.EmpireIndex;

        if (props["armyId"] is JsonObject armyProp)
        {
            string baseDesc = StripLiveNote(armyProp["description"]?.GetValue<string>() ?? string.Empty);
            var activeBattle = (view.Military.ActiveBattles ?? new List<BattleCompleteState>())
                .FirstOrDefault(b => b != null && !b.IsFinished && b.BattleGuid != 0 && TacticalGuard.Participant(b, me));
            armyProp["description"] = activeBattle != null
                ? $"{baseDesc}{BattlePreviewLiveNoteMarker} Active battle {activeBattle.BattleGuid} uses view_panel(tab=\"military\", targetId=\"battle:{activeBattle.BattleGuid}\"), not battle_preview (avoids BattlePreviewUnavailable)."
                : baseDesc;
        }

        if (props["targetArmyId"] is JsonObject targetProp)
        {
            string baseDesc = StripLiveNote(targetProp["description"]?.GetValue<string>() ?? string.Empty);
            var visibleIds = (view.Military.VisibleForeignArmies ?? new List<ArmyCompleteState>())
                .Where(a => a != null && a.ArmyGuid != 0 && a.OwnerEmpireIndex >= 0 && a.OwnerEmpireIndex != me &&
                            a.IsInvisible != true && a.TileIndex >= 0 && FieldOperationRules.Visible(view, a.TileIndex) != null)
                .Select(a => a.ArmyGuid.ToString(CultureInfo.InvariantCulture))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            targetProp["description"] = visibleIds.Count > 0
                ? $"{baseDesc}{BattlePreviewLiveNoteMarker} LiveVisible IDs {string.Join(", ", visibleIds)}. Check adjacency for the selected army. Fog can cause BattlePreviewNotVisible."
                : $"{baseDesc}{BattlePreviewLiveNoteMarker} Pick only a LiveVisible target (none currently visible; fogged/stale targets fail BattlePreviewNotVisible).";
        }

        if (props["maxTurns"] is JsonObject maxTurnsProp)
        {
            string baseDesc = StripLiveNote(maxTurnsProp["description"]?.GetValue<string>() ?? string.Empty);
            string route = props["targetArmyId"] is JsonObject && props["acceptHostileAtDestination"] is JsonObject
                ? "For targetArmyId, check acceptHostileAtDestination."
                : "Multi-turn previews need a path.";
            maxTurnsProp["description"] = $"{baseDesc}{BattlePreviewLiveNoteMarker} {route} ApproachFail or ApproachUnavailable can yield BattlePreviewUnavailable. No verdict.";
        }
    }

    private static void EnrichMoveArmy(JsonObject props, EmpireCompleteHumanView view)
    {
        if (view.Military == null || view.Meta.EmpireIndex < 0)
            return;

        if (props["maxTurns"] is JsonObject maxTurnsProp)
        {
            string baseDesc = StripLiveNote(maxTurnsProp["description"]?.GetValue<string>() ?? string.Empty);
            maxTurnsProp["description"] = $"{baseDesc}{BattlePreviewLiveNoteMarker} PlayerPathUnavailable leaves hidden causes unconfirmed. A visible goal may be unreachable. Check military range:<armyId>:1, then map_route for a listed visible stop. For a fogged goal, wait for fresh sight. Review a deferred end_turn. No move retry required.";
        }

        if (props["armyId"] is JsonObject armyProp)
        {
            string baseDesc = StripLiveNote(armyProp["description"]?.GetValue<string>() ?? string.Empty);
            var own = view.Military.OwnArmies;
            bool allLocked = own != null && own.Count > 0 && own.All(a => a != null && a.IsLocked == true);
            armyProp["description"] = allLocked
                ? $"{baseDesc}{BattlePreviewLiveNoteMarker} All listed own armies report Locked=True (check battle locks before moving)."
                : baseDesc;
        }
    }

    private static void EnrichAcknowledgeReport(JsonObject props, EmpireCompleteHumanView view, bool replyOnly)
    {
        if (props["reportId"] is not JsonObject reportProp || view.Military == null || view.Meta.EmpireIndex < 0)
            return;

        var pending = PlayerMissionReports.Pending(view)
            .Where(p => !replyOnly || p.Action == BattlePin.Action)
            .ToList();
        if (pending.Count == 0)
            return;

        var ids = pending.Select(p => p.ReportId).ToArray();
        reportProp["enum"] = JsonSerializer.SerializeToNode(ids);
        int pinCount = pending.Count(p => p.Action == BattlePin.Action);
        reportProp["description"] = $"Pending reportId ({ids.Length} total, {pinCount} battle result pin(s)): {string.Join(", ", ids.Select(id => id.Length > 12 ? id[..12] + "..." : id))}. Use exact full 64-hex ID from military reports / wake-up prompt.";
    }

    private static void EnrichAdvanceEra(JsonObject props, EmpireCompleteHumanView view)
    {
        if (props["defer"] is JsonObject deferProp)
        {
            string baseDesc = StripLiveNote(deferProp["description"]?.GetValue<string>() ?? string.Empty);
            deferProp["description"] = $"{baseDesc}{BattlePreviewLiveNoteMarker} defer=true reserves the culture (pending confirmation/cancel via culture_transition; records NextFactionChoiceDto); defer=false confirms immediately for Turn End.";
            if(EraProgress.AwardWindow(view,true) is {Length:>0} awardWindow)
                deferProp["description"]=deferProp["description"]!.GetValue<string>()+" "+awardWindow;
        }

        var ec = view.EraAndCulture;
        if (ec == null || ec.IsNextEraUnlocked != true || ActionAvailabilityEvaluator.HasPendingUnconfirmedCultureChoice(view))
            return;

        var options = ec.NextEraCultureOptions ?? new List<NextCultureOptionDto>();
        string[] availableIds = options
            .Where(c => c != null && c.IsAvailable &&
                        !string.IsNullOrWhiteSpace(c.FactionName) &&
                        !string.Equals(c.FactionName.Trim(), ec.CurrentFactionName ?? string.Empty, StringComparison.OrdinalIgnoreCase))
            .Select(c => c.FactionName.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();

        if (availableIds.Length > 0 && props["culture"] is JsonObject cultureProp)
        {
            cultureProp["enum"] = JsonSerializer.SerializeToNode(availableIds);
            string baseCulture = StripLiveNote(cultureProp["description"]?.GetValue<string>() ?? string.Empty);
            cultureProp["description"] = $"{baseCulture}{BattlePreviewLiveNoteMarker} Current selection supersedes earlier culture pages. Live available next-era cultures ({availableIds.Length}): {string.Join(", ", availableIds)}.";
        }

        if (props["transcend"] is JsonObject transcendProp && !string.IsNullOrWhiteSpace(ec.CurrentFactionName))
        {
            var retain = options.FirstOrDefault(c =>
                c != null && string.Equals(c.FactionName?.Trim(), ec.CurrentFactionName.Trim(), StringComparison.OrdinalIgnoreCase));
            if (retain != null)
            {
                string baseTr = StripLiveNote(transcendProp["description"]?.GetValue<string>() ?? string.Empty);
                string trNote = retain.IsAvailable
                    ? $" Transcendence ({retain.FactionName}) available."
                    : $" Transcendence unavailable ({(string.IsNullOrWhiteSpace(retain.Status) ? "locked" : retain.Status)}).";
                transcendProp["description"] = $"{baseTr}{BattlePreviewLiveNoteMarker}{trNote}";
            }
        }
    }

    private static void EnrichCultureTransition(JsonObject props, EmpireCompleteHumanView view)
    {
        if (view.EraAndCulture == null || !ActionAvailabilityEvaluator.HasPendingUnconfirmedCultureChoice(view))
            return;

        var choice = view.EraAndCulture.NextFactionChoice;
        var ops = new List<string>(2);
        if (choice?.CanConfirm == true)
            ops.Add("confirm");
        if (choice?.CanCancel == true)
            ops.Add("cancel");

        if (props["op"] is JsonObject opProp)
        {
            string baseDesc = StripLiveNote(opProp["description"]?.GetValue<string>() ?? string.Empty);
            if (ops.Count > 0)
            {
                opProp["enum"] = JsonSerializer.SerializeToNode(ops.ToArray());
                opProp["description"] = $"{baseDesc}{BattlePreviewLiveNoteMarker} Live pending ops: {string.Join("|", ops)}.";
            }
            else
            {
                opProp["description"] = $"{baseDesc}{BattlePreviewLiveNoteMarker} Live pending button state unknown/locked — refresh cultures panel.";
            }
        }

        string pendingName = ActionAvailabilityEvaluator.ResolvePendingCultureChoiceName(view);
        if (pendingName.Length > 0 && props["target"] is JsonObject targetProp)
        {
            targetProp["enum"] = JsonSerializer.SerializeToNode(new[] { pendingName });
            string baseDesc = StripLiveNote(targetProp["description"]?.GetValue<string>() ?? string.Empty);
            targetProp["description"] = $"{baseDesc}{BattlePreviewLiveNoteMarker} Pending reserved culture: {pendingName}.";
        }
    }
}
