using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    private static readonly HashSet<string> HardLockPaletteTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "battle_command", "surrender_terms", "answer_event", "resolve_osmosis", "resolve_event", "culture_transition"
    };

    internal static bool IsManualBattleInstantPreviewBlocked(string name, Dictionary<string, string> args) =>
        LiveCombatPreviewPanel.IsInstantBattlePreviewCall(name, args);

    internal static void OnlyManualBattleInput(DynamicToolPaletteSnapshot palette)
    {
        LiveCombatPreviewPanel.StripInstantPreviewFromPalette(palette);
        int attack = palette.ActiveToolNames.IndexOf("attack");
        if (attack >= 0)
        {
            var attackTool = System.Text.Json.JsonSerializer.SerializeToNode(palette.OpenAiTools[attack])!;
            if (attackTool["function"]?["parameters"]?["properties"]?["useInstantResolve"] is System.Text.Json.Nodes.JsonObject uir)
                uir["enum"] = System.Text.Json.JsonSerializer.SerializeToNode(new[] { false });
            palette.OpenAiTools[attack] = attackTool;
        }
        int index = palette.ActiveToolNames.IndexOf("battle_command");
        if (index < 0) return;
        var copy = System.Text.Json.JsonSerializer.SerializeToNode(palette.OpenAiTools[index])!;
        var func = copy["function"]!;
        if (func["parameters"]?["properties"]?["action"] is System.Text.Json.Nodes.JsonObject ao && ao["enum"] is System.Text.Json.Nodes.JsonArray list)
        { for (int i = list.Count - 1; i >= 0; i--) if (list[i]?.GetValue<string>() == "instant") list.RemoveAt(i); }
        else if (func["parameters"]?["properties"]?["action"] is System.Text.Json.Nodes.JsonObject ao2)
        { ao2["description"] = (ao2["description"]?.GetValue<string>() ?? "") + " Manual only: 'instant' forbidden."; }
        // This player may reclaim an existing AI or auto-deployment setting, never enable it.
        if (func["parameters"]?["properties"]?["enabled"] is System.Text.Json.Nodes.JsonObject enObj)
            enObj["enum"] = System.Text.Json.JsonSerializer.SerializeToNode(new[] { false });
        func["description"] = "Manual battle. Military battle:<battleId> full view, :roster units/phase, :targets combat contacts. " +
            "Use confirm to fight. Manage deployment and your round. Check a live cell via :unit:<battleUnitId>:<x>:<y>. " +
            "Send one battle_command per battle per response. A confirmed or pending change halts later orders there (HaltedForRefresh). " +
            "Refresh after each order. End phases explicitly. If set, enabled must be false.";
        palette.OpenAiTools[index] = copy;
    }

    // Present only the union of actions on this player's currently actionable battles.
    // Each specific (battle,actor,target) is checked again by the handler and the game.
    internal static void CurrentCombatInput(DynamicToolPaletteSnapshot palette, EmpireCompleteHumanView v, bool replies)
    {
        if (!PlayerViewBoundary.SupportsLiveOrders(v.Meta.BridgeVersion)) return;
        var required = replies ? MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v)
            .Where(r => r.Category == "ActiveBattle").Select(r => r.ReferenceId).ToHashSet() : null;
        foreach (string name in new[] { "battle_command", "siege_command" })
        {
            int index = palette.ActiveToolNames.IndexOf(name);
            if (index < 0) continue;
            var options = CurrentCombatOptions(name, v, required);
            var copy = System.Text.Json.JsonSerializer.SerializeToNode(palette.OpenAiTools[index])!;
            var fields = copy["function"]!["parameters"]!["properties"]!;
            bool manualOnly = fields["enabled"]?["enum"] is System.Text.Json.Nodes.JsonArray en && en.Count == 1 && en[0]?.GetValue<bool>() == false;
            var actionObj = fields["action"] as System.Text.Json.Nodes.JsonObject;
            var available = actionObj?["enum"] as System.Text.Json.Nodes.JsonArray;
            var supported = available?.Select(n => n!.GetValue<string>()).ToHashSet() ?? options.Values.SelectMany(x => x).Where(a => !manualOnly || a != "instant").ToHashSet();
            var live = options.Where(x => x.Value.Any(supported.Contains)).ToList();
            if (live.Count == 0)
            {
                palette.ExcludedToolsWithReason[name] = "NoCurrentParticipantAction";
                palette.OpenAiTools.RemoveAt(index);
                palette.ActiveToolNames.RemoveAt(index);
                continue;
            }
            var allowed = live.SelectMany(x => x.Value).Where(supported.Contains).ToHashSet();
            if (available != null) { for (int i = available.Count - 1; i >= 0; i--) if (!allowed.Contains(available[i]!.GetValue<string>())) available.RemoveAt(i); }
            else if (actionObj != null) actionObj["enum"] = System.Text.Json.JsonSerializer.SerializeToNode(allowed.Order().ToArray());
            if (fields["battleId"] is System.Text.Json.Nodes.JsonObject bidObj) bidObj["enum"] = System.Text.Json.JsonSerializer.SerializeToNode(live.Select(x => x.Key.ToString()).ToArray());
            if (actionObj != null) actionObj["description"] = "Actions now available by battle. " + string.Join(". ", live.Select(x => x.Key + " " + string.Join("/", x.Value.Where(supported.Contains)))) + ". Refresh after each phase change.";
            palette.OpenAiTools[index] = copy;
        }
    }

    // The panel title can be identical for several different strike reports.
    // Offer the actual acknowledgement keys for this recipient and phase.
    internal static void CurrentReportInput(DynamicToolPaletteSnapshot palette, EmpireCompleteHumanView view, bool replies = false)
    {
        const string name = "acknowledge_report";
        int index = palette.ActiveToolNames.IndexOf(name);
        if (index < 0) return;
        var ids = PlayerMissionReports.Pending(view).Where(a => !replies || a.Action == BattlePin.Action).Select(a => a.ReportId).ToArray();
        if (ids.Length == 0)
        {
            palette.ExcludedToolsWithReason[name] = "NoPendingReport";
            palette.ActiveToolNames.RemoveAt(index);
            palette.OpenAiTools.RemoveAt(index);
            return;
        }
        var tool = System.Text.Json.JsonSerializer.SerializeToNode(palette.OpenAiTools[index])!;
        tool["function"]!["parameters"]!["properties"]!["reportId"]!["enum"] =
            System.Text.Json.JsonSerializer.SerializeToNode(ids);
        palette.OpenAiTools[index] = tool;
    }

    internal static void CurrentRenameInput(DynamicToolPaletteSnapshot palette, EmpireCompleteHumanView view)
        => TurnToolCatalog.ApplyCompactRenameInput(palette, view);

    internal static DynamicToolPaletteSnapshot PlayerPalette(EmpireCompleteHumanView current,
        IReadOnlySet<string> consumed, bool manual, bool replies)
    {
        var palette = TurnToolCatalog.EvaluateDynamicPalette(current, consumed);
        if (manual) OnlyManualBattleInput(palette);
        CurrentCombatInput(palette, current, replies);
        CurrentReportInput(palette, current, replies);
        CurrentRenameInput(palette, current);
        NegotiationMenu.Apply(palette, current, replies);
        DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(palette, current, null, manual, replies);
        var available = replies ? PlayerReplyScope.Filter(palette, current) : palette;
        ClarifyWakeEndRound(available, manual, replies);
        return available;
    }

    // A resolved wake may end before a tool result gets a recipient. Preserve all actions and limits.
    internal static void ClarifyWakeEndRound(DynamicToolPaletteSnapshot palette, bool manual, bool replies)
    {
        if (!manual || !replies) return;
        int index = palette.ActiveToolNames.IndexOf("battle_command");
        if (index < 0 || index >= palette.OpenAiTools.Count ||
            palette.OpenAiTools[index] is not JsonObject original || original["function"] is not JsonObject fn ||
            fn["name"]?.ToString() != "battle_command" || fn["parameters"] is not JsonObject schema ||
            schema["properties"] is not JsonObject fields || fields["action"] is not JsonObject op ||
            op["enum"] is not JsonArray actions || !actions.Any(x => x?.ToString() == "end_round") ||
            fn["description"] is not JsonValue top || !top.TryGetValue<string>(out var usage) ||
            op["description"] is not JsonValue part || !part.TryGetValue<string>(out var choices) ||
            !usage.Contains("Refresh after each order.", StringComparison.Ordinal) ||
            !choices.Contains("Refresh after each phase change.", StringComparison.Ordinal)) return;
        var copy = original.DeepClone();
        var function = copy["function"]!;
        function["description"] = usage.Replace("Refresh after each order.",
            "Consider remaining units. A listed end_round needs no preview. Avoid pairing view_panel with end_round. This wake may close before results.", StringComparison.Ordinal);
        function["parameters"]!["properties"]!["action"]!["description"] = choices.Replace("Refresh after each phase change.",
            "After a phase change, refresh if you act again.", StringComparison.Ordinal);
        palette.OpenAiTools[index] = copy;
    }

    // This is the one optional report review after the last obligation clears.
    // The numbered clock still shows the configured cap, not a guaranteed next request.
    internal static bool MarkPinReview(ref DynamicToolPaletteSnapshot palette, EmpireCompleteHumanView view,
        int seat, int turn, int round, int offeredRound, bool trusted)
    {
        if (!trusted || round < 2 || round != offeredRound || view?.Meta is not { IsAlive: true, BridgeVersion: "0.6.20" } m ||
            seat < 0 || m.EmpireIndex != seat || m.Turn != turn || turn <= 0 ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            !HasDecisionFrame(view) || view.UnavailableSections is not { Count: 0 } ||
            view.Military.ActiveBattles.Count != 0 || palette.ActiveToolNames.Count != palette.OpenAiTools.Count)
            return false;
        const string tool = "acknowledge_report";
        int index = palette.ActiveToolNames.IndexOf(tool);
        if (index < 0 || index != palette.ActiveToolNames.LastIndexOf(tool) ||
            PlayerMissionReports.Pending(view).Where(x => x.Action == BattlePin.Action).Take(2).ToArray() is not [var pin] ||
            pin.ReportId is not { Length: 64 } id || palette.OpenAiTools[index] is not JsonObject original ||
            original["function"] is not JsonObject fn || fn["name"]?.ToString() != tool ||
            fn["parameters"] is not JsonObject schema || schema["properties"] is not JsonObject props ||
            props["reportId"] is not JsonObject field || field["enum"] is not JsonArray { Count: 1 } ids ||
            ids[0] is not JsonValue key || !key.TryGetValue<string>(out var offered) || offered != id ||
            field["description"] is not JsonValue text || !text.TryGetValue<string>(out var old) ||
            old != $"Pending reportId (1 total, 1 battle result pin(s)): {id[..12]}.... Use exact full 64-hex ID from military reports / wake-up prompt.")
            return false;
        var copy = original.DeepClone();
        copy["function"]!["parameters"]!["properties"]!["reportId"]!["description"] =
            "Battle pin (1 total). Use the exact 64-hex ID in enum. Reply count is a cap. This wake may end before you see tool results.";
        palette = new DynamicToolPaletteSnapshot {
            ActiveToolNames = [..palette.ActiveToolNames], OpenAiTools = [..palette.OpenAiTools],
            ExcludedToolsWithReason = new(palette.ExcludedToolsWithReason, palette.ExcludedToolsWithReason.Comparer)
        };
        palette.OpenAiTools[index] = copy;
        return true;
    }

    internal static void RefreshHighCapacityExclusionReasons(
        DynamicToolPaletteSnapshot palette,
        EmpireCompleteHumanView current,
        PromptBudgetPolicy? policy)
    {
        if (palette?.ExcludedToolsWithReason == null || current == null || policy == null || !policy.IsHighCapacity)
            return;

        foreach (string toolName in new[] { "use_affinity", "research_queue" })
        {
            if (!palette.ExcludedToolsWithReason.TryGetValue(toolName, out string? existing) ||
                string.Equals(existing, "ConsumedOnceThisTurn", StringComparison.Ordinal))
                continue;
            var (avail, reason) = ActionAvailabilityEvaluator.EvaluateToolAvailabilityForPolicy(toolName, current, policy);
            if (!avail && !string.IsNullOrWhiteSpace(reason))
                palette.ExcludedToolsWithReason[toolName] = reason;
        }
    }

    internal static string? FormatNewlyMountedToolsNotice(
        DynamicToolPaletteSnapshot prevPalette,
        DynamicToolPaletteSnapshot nextPalette,
        EmpireCompleteHumanView? currentView = null,
        string? alreadyEmittedRoundAlerts = null)
    {
        if (prevPalette == null || nextPalette == null)
            return null;

        var prevSet = new HashSet<string>(prevPalette.ActiveToolNames, StringComparer.OrdinalIgnoreCase);
        var nextSet = new HashSet<string>(nextPalette.ActiveToolNames, StringComparer.OrdinalIgnoreCase);
        var added = nextPalette.ActiveToolNames
            .Where(t => !prevSet.Contains(t))
            .ToList();
        var removedLocks = prevPalette.ActiveToolNames
            .Where(t => HardLockPaletteTools.Contains(t) && !nextSet.Contains(t))
            .ToList();
        var removedActions = prevPalette.ActiveToolNames
            .Where(t => !HardLockPaletteTools.Contains(t) && !nextSet.Contains(t))
            .ToList();

        if (added.Count == 0 && removedLocks.Count == 0 && removedActions.Count == 0)
            return null;

        var notices = new List<string>(4);
        if (added.Count > 0)
        {
            string list = string.Join(", ", added.Select(t => $"`{t}`"));
            notices.Add($"[Dynamic Palette Update — Newly Mounted Tool(s) Now Active in Your Function List for the Next Round: {list}]");
            if (currentView != null)
            {
                string emitted = alreadyEmittedRoundAlerts ?? string.Empty;
                bool addedBattle = added.Any(t => t.Equals("battle_command", StringComparison.OrdinalIgnoreCase));
                bool addedSiege = added.Any(t => t.Equals("siege_command", StringComparison.OrdinalIgnoreCase));
                bool addedEvent=added.Contains("resolve_event");
                bool addedCulture=added.Contains("culture_transition");
                List<MandatoryDecisionItem>? locks = (addedBattle || addedSiege || addedEvent || addedCulture)
                    ? MandatoryDecisionService.EvaluateAll(currentView)
                    : null;
                if ((addedEvent || addedCulture) && ActionAvailabilityEvaluator.SupportsBridgeVersion(currentView,0,6,19))
                {
                    foreach (var item in locks!)
                    {
                        if (!(addedEvent && item.Category is "NarrativeEvent" or "CulturalOsmosis" ||
                            addedCulture && item.Category=="CultureConfirmation"))continue;
                        if (emitted.Contains($"\"{item.ReferenceId}\"",StringComparison.Ordinal))continue;
                        string? buttons=PlayerEventReadings.Enabled(currentView,item);
                        if (string.IsNullOrEmpty(buttons))continue;
                        string detail=item.Category=="CultureConfirmation" ? LiveSocietyReadout.CultureActions(currentView)
                            : $"eventId=\"{item.ReferenceId}\" choices={buttons}. Review view_panel(tab=\"events\").";
                        notices.Add($"- [{(item.IsHardEngineLock?"Required":"Optional this turn")}] {detail}");
                    }
                }
                if (addedBattle)
                {
                    foreach (var b in MandatoryDecisionService.GetBattleHardLockBattles(currentView))
                    {
                        if (b == null || b.BattleGuid == 0UL) continue;
                        if (emitted.Contains($"battleId=\"{b.BattleGuid}\"", StringComparison.OrdinalIgnoreCase)) continue;
                        string bRef = b.BattleGuid.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        var lockItem = locks!.FirstOrDefault(it =>
                            string.Equals(it.Category, "ActiveBattle", StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(it.ReferenceId, bRef, StringComparison.OrdinalIgnoreCase));
                        string card = lockItem != null
                            ? lockItem.DetailedGatePrompt
                            : $"**[HARD LOCK | Active Battle]** {EnginePanelInspector.FormatBattleTelemetryLine(b, currentView)}{EnginePanelInspector.FormatBattleReportPromptSuffix(b, currentView.Meta.EmpireIndex)}";
                        notices.Add($"- {card}");
                    }
                }
                if (addedSiege && currentView.Military?.ActiveSieges != null)
                {
                    foreach (var sg in currentView.Military.ActiveSieges)
                    {
                        if (sg == null || sg.BattleGuid == 0UL || !BridgeViewerSafetyRules.CanExposeSiegeFullFields(sg.ViewerRole)) continue;
                        if (emitted.Contains($"battleId=\"{sg.BattleGuid}\"", StringComparison.OrdinalIgnoreCase)) continue;
                        string sName = MapIdentity.Name(sg.SettlementName, $"Settlement_{sg.SettlementGuid}");
                        var decision = EnginePanelInspector.EvaluateLiveSiegeDecision(sg, currentView);
                        if (decision.AllowedSiegeCommands.Count==0)continue;
                        notices.Add($"- **[Optional siege action]** {sName}. {EnginePanelInspector.FormatCurrentSiegeOptions(sg,currentView)}");
                    }
                }
            }
        }
        if (removedLocks.Count > 0)
        {
            string rList = string.Join(", ", removedLocks.Select(t => $"`{t}`"));
            if (currentView!=null && ActionAvailabilityEvaluator.SupportsBridgeVersion(currentView,0,6,19))
                notices.Add($"[Dynamic Palette Update] Currently unavailable: {rList}. Check the current panel for pending choices. Removing a tool does not confirm resolution.");
            else notices.Add($"[Dynamic Palette Update — Resolved/Unmounted Lock Tool(s): {rList} (the prior battle or mandatory lock already resolved concurrently — no hard lock remains for it; proceed or call `end_turn`)]");
        }
        if (removedActions.Count > 0)
        {
            var reasonItems = removedActions.Select(t =>
                nextPalette.ExcludedToolsWithReason != null &&
                nextPalette.ExcludedToolsWithReason.TryGetValue(t, out string? rsn) &&
                !string.IsNullOrWhiteSpace(rsn)
                    ? $"`{t}` (`{rsn}`)"
                    : $"`{t}`");
            notices.Add($"[Dynamic Palette Update — Unmounted Action Tool(s) After Mid-Turn State Change: {string.Join(", ", reasonItems)} (live palette tracks current Influence/Money/MP/targets rather than turn-start HUD labels)]");
        }
        return string.Join("\n", notices);
    }

    // The budget controls model calls only. It grants no permission to play a seat.
    internal static string? BuildRoundCapNoticeText(int round, int maxRounds, bool isWakeUpSubPhase)
    {
        if (maxRounds <= 0 || round <= 0 || round > maxRounds || round < maxRounds - 1) return null;
        string scope = isWakeUpSubPhase ? "wake-up session" : "turn";
        string heading = round == maxRounds
            ? $"FINAL ROUND ({round}/{maxRounds}) of this {scope}."
            : $"TURN INPUT NOTICE. 2 tool-calling rounds remain in this {scope}.";
        return heading + (isWakeUpSubPhase ? " Answer only outstanding decisions." : "") +
            (round==maxRounds
                ? " There is no retry within this session. If ready and no decisions remain, send `end_turn(summary=...)` alone. " +
                  "Any failed or unverified action in the same response defers the end request."
                : " Review optional actions and their receipts now. Leave the final call for `end_turn(summary=...)` or a required decision.") +
            " The host will hold unresolved input and cannot choose for you.";
    }

    /// <summary>
    /// Injects the round-cap notice exactly once per near-cap round, immediately before the LLM call (deterministic;
    /// independent of the model's prior tool-call count, so every model gets identical feedback).
    ///
    /// v0.6.8 (V67-H4): always targets the chronologically latest trailing message (<c>messages[^1]</c>, which at round
    /// start is ALWAYS <c>role="tool"</c> or <c>role="user"</c>) instead of scanning backwards over a trailing
    /// <c>user</c> message into an older Round <c>R-2</c> tool result. Never adds a standalone message, so the
    /// OpenAI/DeepSeek message-role protocol stays valid and no message is reordered.
    /// </summary>
    internal static void InjectRoundCapNoticeIfNeeded(
        List<LlmChatMessage> messages,
        int round,
        int maxRounds,
        bool isWakeUpSubPhase)
    {
        if (messages == null || messages.Count == 0) return;
        string? notice = BuildRoundCapNoticeText(round, maxRounds, isWakeUpSubPhase);
        if (notice == null) return;
        string tag = $"[RoundCapNotice:{round}/{maxRounds}]";
        string payload = tag + "\n" + notice;

        LlmChatMessage? target = messages[^1];
        if (target == null ||
            (!string.Equals(target.Role, "tool", StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(target.Role, "user", StringComparison.OrdinalIgnoreCase)))
        {
            target = null;
            for (int i = messages.Count - 1; i >= 0; i--)
            {
                var m = messages[i];
                if (m != null && (string.Equals(m.Role, "tool", StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(m.Role, "user", StringComparison.OrdinalIgnoreCase)))
                {
                    target = m;
                    break;
                }
            }
            target ??= messages[^1];
        }
        if (target == null) return;
        string existing = target.Content ?? string.Empty;
        // KeepReceiptTail may have moved this host notice before a verified handoff.
        if (target.HostLimit == payload && existing.Contains(payload, StringComparison.Ordinal)) return;
        target.Content = existing.TrimEnd() + (existing.Length == 0 ? string.Empty : "\n\n") + payload;
        target.HostLimit = payload;
    }

    /// <summary>
    /// Patrol #112 (FB#94/#95): Determines whether a read-only inspection group should first perform one
    /// live refresh (including current hexes for spatial tools) so simultaneous-turn battle casualties (e.g. a rival
    /// destroying one of our armies mid-turn) never leave <c>view_panel(military)</c> / <c>map_hex</c> /
    /// <c>battle_preview</c> serving a ghost destroyed own army from the turn-start snapshot.
    /// </summary>
    internal static bool IsAllReadOnlyExecutionGroup(IReadOnlyList<LlmToolCall>? groupCalls) =>
        groupCalls != null &&
        groupCalls.Count > 0 &&
        groupCalls.All(c => ParallelSafeReadOnlyTools.Contains((c.Name ?? string.Empty).Trim()));

    internal static bool NeedsFreshHexes(IReadOnlyList<LlmToolCall> calls) =>
        calls.Any(c => (c.Name ?? "").Trim().StartsWith("map_", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(c.Name?.Trim(), "view_panel", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(c.Name?.Trim(), "battle_preview", StringComparison.OrdinalIgnoreCase));

    internal static bool ShouldRefreshLiveViewBeforeReadOnlyGroup(
        EmpireCompleteHumanView? view,
        IReadOnlyList<LlmToolCall>? groupCalls) =>
        view != null && groupCalls?.Any(c =>
            ParallelSafeReadOnlyTools.Contains((c.Name ?? "").Trim()) &&
            !string.Equals(c.Name?.Trim(), "read_manual", StringComparison.OrdinalIgnoreCase)) == true;

    private async Task RefreshWonderPlacementAsync(EmpireCompleteHumanView view, CancellationToken ct)
    {
        if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))return;
        int applied = WonderPlacementEnricher.ApplyCachedResults(view, _empireIndex, _turn, _recorder.RunDirectory);
        if (applied == 0 && view.WondersAndProjects.ArtificialWonders.Any(w => w.CanClaimNow && w.ValidPlacementSitesKnown!=true))
            await WonderPlacementEnricher.EnrichAsync(view, _ctx.Bridge, _empireIndex, _turn, _recorder.RunDirectory, ct);
    }

    private static bool IsSelfArmyRemovalTool(LlmToolCall tc)
    {
        string name = (tc.Name ?? string.Empty).Trim().ToLowerInvariant();
        if (name is "army_transfer" or "battle_command" or "siege_command" or "found_outpost" or "minor_action")
            return true;
        if (name == "army_upkeep" || name == "army_action")
        {
            var args = TurnToolCatalog.ParseArgumentsToStringMap(name, tc.ArgumentsJson);
            string op = (args.GetValueOrDefault("op") ?? string.Empty).Trim().ToLowerInvariant();
            return op is "disband" or "settler_found";
        }
        return false;
    }

    internal static (ToolProcessOutcome Outcome, EmpireCompleteHumanView NextView, bool ShouldRefreshWonders)
        FinalizeSequentialToolView(
            ToolSessionContext ctx,
            bool readGroup,
            EmpireCompleteHumanView toolInput,
            ToolProcessOutcome outcome,
            ref bool observedThisResponse)
    {
        bool changedView = !ReferenceEquals(toolInput, outcome.UpdatedView);
        bool fresherFrame = changedView && outcome.UpdatedView.Meta.SandboxFrame > toolInput.Meta.SandboxFrame;
        bool isPending = string.Equals(outcome.ErrorCode, "PendingOrUnverified", StringComparison.OrdinalIgnoreCase) ||
                         outcome.AuditedActions.Any(x => OrderAudit.Kind(x.Res) == OrderAudit.Pending);

        if (!readGroup && ctx.LastRefreshFailed)
        {
            observedThisResponse = false;
            ctx.NeedsFreshViewBeforeNextMutation = true;
            if (isPending)
            {
                outcome = outcome with
                {
                    Succeeded = false,
                    ErrorCode = "PendingOrUnverified",
                    Feedback = outcome.Feedback + " Live state unavailable. Do not resubmit."
                };
            }
            else if (!IsConfirmedRejectionOrMetaOnly(outcome))
            {
                outcome = outcome with
                {
                    Succeeded = false,
                    ErrorCode = "UnverifiedState",
                    Feedback = "ERROR [UnverifiedState] An order may have executed. Current state unavailable. Do not resubmit."
                };
            }
            return (outcome, outcome.UpdatedView, false);
        }

        if (!readGroup)
        {
            bool dispatchedGameOrder = outcome.AuditedActions.Any(a =>
                !string.Equals(a.Res.OrderType, "PreFlightValidation", StringComparison.OrdinalIgnoreCase));
            bool failedWithoutFresherFrame = !outcome.Succeeded && !fresherFrame;
            bool dispatchedWithoutFresherFrame = dispatchedGameOrder && !fresherFrame;
            if (isPending || ctx.NeedsFreshViewBeforeNextMutation || failedWithoutFresherFrame || dispatchedWithoutFresherFrame)
            {
                observedThisResponse = false;
                ctx.NeedsFreshViewBeforeNextMutation = true;
            }
        }

        return (outcome, outcome.UpdatedView, changedView);
    }

    private static bool IsConfirmedRejectionOrMetaOnly(ToolProcessOutcome outcome)
    {
        if (outcome.AuditedActions.Count == 0)
            return !outcome.Succeeded;
        bool allRejected = !outcome.Succeeded &&
            outcome.AuditedActions.All(a => OrderAudit.Kind(a.Res) == OrderAudit.Rejected);
        bool allMeta = outcome.Succeeded &&
            outcome.AuditedActions.All(a => OrderAudit.Kind(a.Res) == OrderAudit.Meta);
        return allRejected || allMeta;
    }
}
