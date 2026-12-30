using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public sealed class MandatoryDecisionItem
{
    public string Category { get; init; } = string.Empty;
    public bool IsHardEngineLock { get; init; }
    /// <summary>
    /// v0.6.7 (C-C2): informational-only item (e.g. "waiting for the opponent's battle confirmation").
    /// Rendered in the HUD but NEVER blocks <c>end_turn</c> and is never a same-turn wake-up trigger.
    /// </summary>
    public bool IsAdvisoryOnly { get; init; }
    public string ReferenceId { get; init; } = string.Empty;
    // Only a typed bilateral participant can authorize an answer. ReferenceId
    // is for display and auditing and can contain non-numeric gift labels.
    [System.Text.Json.Serialization.JsonIgnore]
    public int? DiplomaticPeer { get; init; }
    public string ShortPromptLine { get; init; } = string.Empty;
    public string DetailedGatePrompt { get; init; } = string.Empty;
}

public sealed class EndTurnGateEvaluation
{
    public bool AllowedToEndTurn { get; init; }
    public bool DegradedSoftGatePass { get; init; }
    public List<MandatoryDecisionItem> BlockingItems { get; init; } = new();
    public List<MandatoryDecisionItem> DegradedWarnings { get; init; } = new();
    public string FeedbackMessage { get; init; } = string.Empty;
}

/// <summary>
/// Single Source of Truth for mandatory turn decisions shared across:
///   1. TurnPromptAssembler [L2.1] Mandatory Turn Decisions HUD section.
///   2. EmpireTurnToolSession end_turn gate for player decisions.
///   3. ArenaMatchRunner post-session check for unresolved replies.
/// </summary>
public static partial class MandatoryDecisionService
{
    /// <summary>
    /// Retained strictly for legacy caller signature compatibility (<c>OrchestratorConfig.SoftGateDegradeAfterRound</c>).
    /// <see cref="EvaluateEndTurnGate"/> no longer degrades soft gates or alters <c>end_turn</c> legality by round number.
    /// </summary>
    public const int DefaultSoftGateDegradeAfterRound = 10;

    public static List<MandatoryDecisionItem> EvaluateAll(EmpireCompleteHumanView view)
    {
        var items = new List<MandatoryDecisionItem>();
        int selfIdx = view.Meta.EmpireIndex;

        AppendEventChoices(view, items);

        // 2b. Hard Lock: Pending Next-Era Culture Confirmation (Batch 3, P1)
        //     advance_era(..., defer=true) RESERVES the next-Era culture without confirming it. The engine's
        //     TurnEndPass_ChangeFactionIfNecessary applies a faction change ONLY when isNextFactionConfirmed,
        //     so an unresolved pending choice is silently skipped at Turn End while the culture stays locked;
        //     the human NextFactionChoice panel therefore forces confirm/cancel before ending the turn.
        //     This item is shared with EvaluateSameTurnWakeUpItems via TryBuildCultureConfirmationItem.
        var cultureConfirmationItem = TryBuildCultureConfirmationItem(view);
        if (cultureConfirmationItem != null)
            items.Add(cultureConfirmationItem);

        // 3. Hard Lock: Vanilla HUMANKIND Same-Turn Mandatory Diplomacy (matches DiplomaticAncillary.ReadyForTurnFinishCompletion 1-to-1)
        //    Includes: Incoming/Countered Agreements, Incoming/Countered Treaties, Incoming Consulate Proposals,
        //    Incoming Gifts, Voluntary/Forced Surrender Propositions awaiting our action, and Leverage-Enforced Demands.
        //    Excludes: Normal (non-enforced) Demands, Grievances, International Congress Votes (all multi-turn deferrable).
        foreach (var rel in view.Diplomacy.MajorRelations)
        {
            if (rel.PendingAgreementProposition != null &&
                (string.Equals(rel.PendingAgreementProposition.Status, "Proposed", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(rel.PendingAgreementProposition.Status, "Countered", StringComparison.OrdinalIgnoreCase)) &&
                rel.PendingAgreementProposition.SignerEmpireIndex == selfIdx)
            {
                bool isCountered = string.Equals(rel.PendingAgreementProposition.Status, "Countered", StringComparison.OrdinalIgnoreCase);
                string bribePart = $", {EnginePanelInspector.FormatPropositionMoneyClause(rel.PendingAgreementProposition.Status, rel.PendingAgreementProposition.Bribe, viewerIsSigner: true, canCounter: !isCountered,exact:rel.PendingAgreementProposition.BribeExact)}";
                string reply = EnginePanelInspector.AgreementReplyHint(view, rel);
                string header = isCountered ? "Countered Agreement Proposal" : "Incoming Agreement Proposal";
                string verb = isCountered ? "countered your" : "proposed";
                string line = $"**[HARD LOCK | {header}]** Empire #{rel.OtherEmpireIndex} {verb} `{rel.PendingAgreementProposition.Category}` agreement (`Status={rel.PendingAgreementProposition.Status}`{bribePart}) => {reply}{PendingAgreementLevel.Hint(view,rel)}";
                items.Add(new MandatoryDecisionItem
                {
                    Category = "DiplomaticProposal", DiplomaticPeer=rel.OtherEmpireIndex,
                    IsHardEngineLock = true,
                    ReferenceId = $"{rel.OtherEmpireIndex}:Agreement:{rel.PendingAgreementProposition.Status}",
                    ShortPromptLine = line,
                    DetailedGatePrompt = line
                });
            }
            if (rel.PendingTreatyPropositions?.Any(tp => tp.SignerEmpireIndex == selfIdx &&
                    EnginePanelInspector.IsActivePendingAgreementStatus(tp.PropositionStatus)) == true ||
                !LiveSocietyReadout.Current(view) && (EnginePanelInspector.CanAnswerProposal(selfIdx, rel, "SignTreaty") ||
                EnginePanelInspector.CanAnswerProposal(selfIdx, rel, "IgnoreTreaty")))
            {
                bool counterTreatyAvail = rel.AvailableActions.Any(a => a.IsAvailable && a.Action.Equals("CounterTreaty", StringComparison.OrdinalIgnoreCase));
                bool insultTreatyAvail = rel.AvailableActions.Any(a => a.IsAvailable && a.Action.Equals("InsultTreaty", StringComparison.OrdinalIgnoreCase));
                bool isEndWar = string.Equals(rel.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase);
                var pendingTp = rel.PendingTreatyPropositions?.FirstOrDefault(tp => tp.SignerEmpireIndex == selfIdx &&
                    EnginePanelInspector.IsActivePendingAgreementStatus(tp.PropositionStatus));
                bool isCounteredTreaty = pendingTp != null
                    ? string.Equals(pendingTp.PropositionStatus, "Countered", StringComparison.OrdinalIgnoreCase)
                    : (!counterTreatyAvail && !insultTreatyAvail);
                string treatyTypeKey = !string.IsNullOrWhiteSpace(pendingTp?.TreatyType)
                    ? pendingTp!.TreatyType
                    : LiveSocietyReadout.Current(view) ? "Unreported" : (isEndWar ? "EndWar" : "Alliance");
                string treatyKind = treatyTypeKey switch
                {
                    "EndWar" => "End-War Peace Treaty",
                    "Alliance" => "Alliance Treaty",
                    _ => treatyTypeKey + " Treaty"
                };
                string treatyTerms = EnginePanelInspector.FormatTreatyTermsSummary(
                    treatyTypeKey,
                    pendingTp?.Bribe,
                    isCounteredTreaty ? "Countered" : "Proposed",
                    viewerIsSigner: true,exact:pendingTp?.BribeExact);
                string reply = EnginePanelInspector.TreatyReplyHint(view, rel);
                string header = isCounteredTreaty ? "Countered Treaty Proposal" : "Incoming Treaty Proposal";
                string line = $"**[HARD LOCK | {header}]** Empire #{rel.OtherEmpireIndex} has a pending **{treatyKind}** ({treatyTerms}) awaiting your same-turn response => {reply}";
                items.Add(new MandatoryDecisionItem
                {
                    Category = "DiplomaticProposal", DiplomaticPeer=rel.OtherEmpireIndex,
                    IsHardEngineLock = true,
                    ReferenceId = $"{rel.OtherEmpireIndex}:Treaty:{(isCounteredTreaty ? "Countered" : "Proposed")}",
                    ShortPromptLine = line,
                    DetailedGatePrompt = line
                });
            }

            if (ActionAvailabilityEvaluator.SupportsV050(view) && EnginePanelInspector.IncomingConsulate(view,rel))
            {
                var cp = rel.PendingConsulateProposition!;
                string line=EnginePanelInspector.ConsulateProposalLine(view,rel);
                items.Add(new MandatoryDecisionItem
                {
                    Category = "ConsulateProposal", DiplomaticPeer=rel.OtherEmpireIndex,
                    IsHardEngineLock = true,
                    ReferenceId = $"{rel.OtherEmpireIndex}:{cp.AgreementType}:{cp.Status}",
                    ShortPromptLine = line,
                    DetailedGatePrompt = line
                });
            }
        }

        foreach (var gf in view.Diplomacy.PendingGifts)
        {
            if (ActionAvailabilityEvaluator.IsActionablePendingGift(view, gf) &&
                (gf.Status is "Proposed" or "Countered") &&
                !gf.IsInitiator &&
                gf.OtherEmpireIndex == selfIdx &&
                gf.InitiatorEmpireIndex >= 0 &&
                gf.InitiatorEmpireIndex != selfIdx)
            {
                var offerParts = new List<string>();
                bool hasMoney = gf.MoneyExact.HasValue ? gf.MoneyExact.Value > 0m : gf.MoneyCurrent > 0f;
                bool hasInfluence = gf.InfluenceExact.HasValue ? gf.InfluenceExact.Value > 0m : gf.InfluenceCurrent > 0f;
                if (hasMoney) offerParts.Add($"Money=`{DiplomacyNumbers.Amount(gf.MoneyExact,gf.MoneyCurrent)}`");
                if (hasInfluence) offerParts.Add($"Influence=`{DiplomacyNumbers.Amount(gf.InfluenceExact,gf.InfluenceCurrent)}`");
                if (gf.AvailableEntities.Count > 0) offerParts.Add($"Entities=`{gf.AvailableEntities.Count}`");
                string contents = offerParts.Count > 0 ? string.Join(", ", offerParts) : "Gift offer";
                string line = $"**[HARD LOCK | Incoming Diplomatic Gift]** Empire #{gf.InitiatorEmpireIndex} offered a gift ({contents}) awaiting your same-turn response => Call `diplomacy(empireId={gf.InitiatorEmpireIndex}, action=\"AcceptGift\" | \"RefuseGift\")`";
                if (LiveSocietyReadout.Current(view))
                    line=$"**[Incoming Diplomatic Gift]** E{gf.InitiatorEmpireIndex} ({contents}). "+
                        EnginePanelInspector.GiftReplies(view,gf.InitiatorEmpireIndex);
                items.Add(new MandatoryDecisionItem
                {
                    Category = "DiplomaticGift", DiplomaticPeer=gf.InitiatorEmpireIndex,
                    IsHardEngineLock = true,
                    ReferenceId = $"E{gf.InitiatorEmpireIndex}->E{gf.OtherEmpireIndex}@T{gf.ProposedAtTurn}",
                    ShortPromptLine = line,
                    DetailedGatePrompt = line
                });
            }
        }

        foreach (var sp in view.Diplomacy.SurrenderPropositions)
        {
            if (sp == null || !DiplomaticViewerRules.CanReadSurrender(selfIdx, sp.WinnerEmpireIndex, sp.LoserEmpireIndex,
                sp.EmpireToFill, sp.Status))
                continue;

            int other = sp.WinnerEmpireIndex == selfIdx ? sp.LoserEmpireIndex : sp.WinnerEmpireIndex;
            bool isProposed = string.Equals(sp.Status, "Proposed", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(sp.Status, "Countered", StringComparison.OrdinalIgnoreCase);

            if (SurrenderSelection.IsDraft(sp) && sp.EmpireToFill==selfIdx)
            {
                bool required=SurrenderSelection.ForceSlot(sp);
                if (sp.ReceivesEdits==false && !required)continue;
                string operation=required?"force":"propose";
                string line=required
                    ? $"**[OPEN SURRENDER DRAFT]** E{other}. You are the winner setting terms. "
                    : $"**[Private draft with E{other}]** You are the side offering to surrender. This draft alone does not block `end_turn`. ";
                line+=$"Review `view_panel(tab=\"diplomacy\",targetId=\"{other}\")`. ";
                line+=sp.ReceivesEdits==false ? "This editor is read-only while another slot is active." :
                    $"Edit with `surrender_terms(empireId={other},op=\"{operation}\",submit=false)`. "+
                    SurrenderBalance.DraftStatus(view,sp);
                items.Add(new MandatoryDecisionItem {Category="SurrenderDraft",DiplomaticPeer=other,IsHardEngineLock=required,IsAdvisoryOnly=!required,
                    ReferenceId=$"{other}:Draft:{operation}",ShortPromptLine=line,DetailedGatePrompt=line});
                continue;
            }
            if (isProposed && SurrenderSelection.ReplyEmpire(sp)!=selfIdx ||
                !isProposed && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17))continue;
            if (sp.IsForced==true && isProposed && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,16))
            {
                if (sp.LoserEmpireIndex!=selfIdx) continue;
                string line=$"**[Incoming terms from E{other}]** Review `view_panel(tab=\"diplomacy\",targetId=\"{other}\")`. "+
                    SurrenderBalance.Reply(view,sp,other);
                items.Add(new MandatoryDecisionItem {Category="ForcedSurrender",DiplomaticPeer=other,IsHardEngineLock=true,
                    ReferenceId=$"{other}:Forced:{sp.Status}",ShortPromptLine=line,DetailedGatePrompt=line});
                continue;
            }
            if (sp.IsForced==true && (sp.WinnerEmpireIndex == selfIdx || sp.LoserEmpireIndex == selfIdx || sp.EmpireToFill == selfIdx))
            {
                string line = $"**[HARD LOCK | Forced War Resolution]** Active forced surrender/peace with Empire #{other} (`Status={sp.Status}`, WinnerWarScore=`{DiplomacyNumbers.Amount(sp.WinnerWarScoreExact,sp.WinnerWarScore,true)}`) => Call `surrender_terms(empireId={other}, op=\"propose\" | \"accept\" | \"refuse\")` (inspect selectable terms in `view_panel(tab=\"diplomacy\")`)";
                items.Add(new MandatoryDecisionItem
                {
                    Category = "ForcedSurrender", DiplomaticPeer=other,
                    IsHardEngineLock = true,
                    ReferenceId = $"{other}:Forced:{sp.Status}",
                    ShortPromptLine = line,
                    DetailedGatePrompt = line
                });
            }
            else if (sp.IsForced==false && isProposed && sp.WinnerEmpireIndex == selfIdx)
            {
                // Voluntary surrender offered by Loser — in DiplomaticAncillary.ReadyForTurnFinishCompletion,
                // Winner MUST respond (AcceptSurrender | RefuseSurrender) in the same turn (Loser does NOT need wake-up).
                string line = $"**[HARD LOCK | Incoming Surrender Offer]** Empire #{sp.LoserEmpireIndex} proposed voluntary surrender terms (`Status={sp.Status}`, WinnerWarScore=`{DiplomacyNumbers.Amount(sp.WinnerWarScoreExact,sp.WinnerWarScore,true)}`, DemandCost=`{DiplomacyNumbers.Amount(sp.OverallDemandCostExact,sp.OverallDemandCost)}`, Territories=`{sp.IncludedTerritoryIndices.Count}`) => Inspect `view_panel(tab=\"diplomacy\")` and call `surrender_terms(empireId={sp.LoserEmpireIndex}, op=\"accept\" | \"refuse\")`";
                if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17))
                    line=$"**[Incoming surrender offer from E{other}]** Inspect `view_panel(tab=\"diplomacy\",targetId=\"{other}\")`. "+
                        SurrenderBalance.Reply(view,sp,other);
                items.Add(new MandatoryDecisionItem
                {
                    Category = "SurrenderProposal", DiplomaticPeer=other,
                    IsHardEngineLock = true,
                    ReferenceId = $"{sp.LoserEmpireIndex}:Voluntary:{sp.Status}",
                    ShortPromptLine = line,
                    DetailedGatePrompt = line
                });
            }
        }

        foreach (var blocker in view.Meta.MandatoryTurnBlockers)
        {
            if (string.Equals(blocker.Category, "EnforcedDemand", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(blocker.ReferenceId, out int demandOtherIdx))
            {
                var demandRelation = view.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == demandOtherIdx);
                string replies = demandRelation!=null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20)
                    ? string.Join(" | ",new[]{"AcceptDemands","RefuseDemands"}
                        .Where(a=>EnginePanelInspector.WakeDemandResponse(view,demandRelation,a)).Select(a=>$"\"{a}\""))
                    : EnginePanelInspector.FormatDemandResponseActions(demandRelation, includeStall: false,view:view);
                string hint = replies.Length > 0
                    ? $"Call `diplomacy(empireId={demandOtherIdx}, action={replies})`"
                    : $"No reply confirmed available. Refresh `view_panel(tab=\"diplomacy\", targetId=\"{demandOtherIdx}\")`.";
                string line = $"**[HARD LOCK | Enforced Demand]** Empire #{demandOtherIdx} pressed a Leverage-Enforced Demand requiring same-turn response. {hint}";
                items.Add(new MandatoryDecisionItem
                {
                    Category = "EnforcedDemand", DiplomaticPeer=demandOtherIdx,
                    IsHardEngineLock = true,
                    ReferenceId = demandOtherIdx.ToString(),
                    ShortPromptLine = line,
                    DetailedGatePrompt = line
                });
            }
        }

        // 4. Hard Lock: Unresolved Active Battles (mirrors BattleRepository.ReadyForTurnFinishCompletion:
        //    excludes passive multi-turn Siege AND multi-turn paused WaitingSandboxTurnBegin/WaitForTurnBegin!)
        //    v0.6.5 (ACT-05): SHARED predicate with the `battle_command` palette
        //    (BattleRequiresViewerCommandNow). Third-party visible battles never hard-lock, and a participant
        //    battle whose own participating units are provably destroyed does not lock either (FB#4 deadlock:
        //    the engine resolves it at Turn End, so `end_turn` must stay reachable).
        foreach (var b in view.Military.ActiveBattles)
        {
            if (!BattleRequiresViewerCommandNow(view, b))
            {
                // v0.6.7 (C-C2): in Confirmation the already-confirmed side only WAITS for the opponent — that
                // must be a soft "waiting" notice (end_turn stays legal), never a hard lock.
                if (IsViewerWaitingForOpponentConfirmation(b, selfIdx))
                {
                    string waitCoord = ResolveBattleCoordTag(b, view);
                    string waiting = b.ViewerTurn == null ? "WAITING FOR OPPONENT" : "Confirmation recorded";
                    string waitLine = $"**[{waiting} — Does NOT block `end_turn`]** `battleId=\"{b.BattleGuid}\"`{waitCoord} (State=`Confirmation`, YourConfirm=`AlreadyConfirmed`). Your choice is recorded. Wait or finish your other actions. A new phase may require further input.";
                    items.Add(new MandatoryDecisionItem
                    {
                        Category = "ActiveBattle",
                        IsHardEngineLock = false,
                        IsAdvisoryOnly = true,
                        ReferenceId = b.BattleGuid.ToString(),
                        ShortPromptLine = waitLine,
                        DetailedGatePrompt = waitLine
                    });
                }
                else if (b.BattleState == BattleActionPolicy.StateConfirmation && !b.IsFinished &&
                    IsViewerBattleParticipant(view,b) && b.BattleGuid != 0 &&
                    TacticalGuard.Confirmation(b,selfIdx) == null)
                {
                    string line = $"**[Battle status]** `battleId={b.BattleGuid}`. Your confirmation status is unknown. Check the current military panel.";
                    items.Add(new MandatoryDecisionItem { Category="BattleStatus", IsAdvisoryOnly=true,
                        ReferenceId=b.BattleGuid.ToString(), ShortPromptLine=line, DetailedGatePrompt=line });
                }
                continue;
            }
            string coordTag = ResolveBattleCoordTag(b, view);
            if (b.BattleState is BattleActionPolicy.StateResult or BattleActionPolicy.StateResultAcknowledge)
            {
                string line = $"**[HARD LOCK | Finished Battle]** `battleId=\"{b.BattleGuid}\"`{coordTag} awaits result acknowledgment => Call `battle_command(battleId=\"{b.BattleGuid}\", action=\"ack\")`";
                items.Add(new MandatoryDecisionItem
                {
                    Category = "ActiveBattle",
                    IsHardEngineLock = true,
                    ReferenceId = b.BattleGuid.ToString(),
                    ShortPromptLine = line,
                    DetailedGatePrompt = line
                });
            }
            else
            {
                // v0.6.8 (V67-H9): derive allowed battle_command actions from BattleActionPolicy (same truth table
                // as LegalityPreflights.ValidateBattleActionPreflight) so Deployment / Unstack / ContenderRound
                // hard locks never advertise illegal "instant" or "retreat" actions.
                var decision = EnginePanelInspector.EvaluateLiveBattleDecision(b, selfIdx, siegeCommandAvailable: true);
                var allowedActs = decision.AllowedBattleCommands.Select(a => $"\"{a}\"").ToList();
                bool canRetreat = decision.CanRetreat;
                string localRetFail = !string.IsNullOrWhiteSpace(decision.RetreatLockFailure)
                    ? decision.RetreatLockFailure
                    : (b.AttackerEmpireIndex == selfIdx
                        ? b.AttackerRetreatFailures
                        : (b.DefenderEmpireIndex == selfIdx ? b.DefenderRetreatFailures : "NotParticipant"));
                string retNote = canRetreat || string.IsNullOrWhiteSpace(localRetFail) || localRetFail == "None"
                    ? ""
                    : (string.Equals(localRetFail.Trim(), "Invalid", StringComparison.OrdinalIgnoreCase)
                        ? ", RetreatLocked=`Invalid` (retreat not permitted in current battle state/role)"
                        : $", RetreatLocked=`{localRetFail}`");
                string atkLabel = OfficialEnglishLocalization.FormatEmpireActorLabel(view, b.AttackerEmpireIndex);
                string defLabel = OfficialEnglishLocalization.FormatEmpireActorLabel(view, b.DefenderEmpireIndex);
                string line = $"**[HARD LOCK | Active Battle]** `battleId=\"{b.BattleGuid}\"`{coordTag} (State=`{b.BattleState}`, Attacker={atkLabel} vs Defender={defLabel}{retNote})";
                line += allowedActs.Count>0
                    ? $" => Call `battle_command(battleId=\"{b.BattleGuid}\", action={string.Join(" | ", allowedActs)})`"
                    : $" No command confirmed at this frame. Refresh battle:{b.BattleGuid}.";
                if (decision.AllowedBattleCommands.Any(x => x is "ai" or "auto_deploy"))
                    line += " Control toggles require an explicit `enabled` value.";
                string confirmAiNote = FormatConfirmationAiNote(
                    b,
                    selfIdx,
                    decision.AllowedBattleCommands,
                    enforceManual: b.ViewerTurn?.RequireManualBattles == true);
                if (confirmAiNote.Length > 0)
                    line += confirmAiNote;
                if (TacticalRules.IsOurPhase(b, selfIdx))
                    line += $" Open view_panel(tab=\"military\", targetId=\"battle:{b.BattleGuid}\") for visible terrain, own units and phase orders. Choose one operation, then refresh.";
                string telemetryLine = EnginePanelInspector.FormatBattleTelemetryLine(b, view);
                string reportSuffix = V065FollowupRenderFacts.FormatBattleReportPromptSuffix(b, selfIdx);
                string detailedLine = $"{line}\n  - Telemetry: {telemetryLine}{reportSuffix}";
                items.Add(new MandatoryDecisionItem
                {
                    Category = "ActiveBattle",
                    IsHardEngineLock = true,
                    ReferenceId = b.BattleGuid.ToString(),
                    ShortPromptLine = line,
                    DetailedGatePrompt = detailedLine
                });
            }
        }

        // Idle queues with available options are visible reminders. Leaving them empty is a player choice.
        foreach (var city in view.Settlements)
        {
            if (ConstructionQueueTiming.Empty(city,view) && ActionAvailabilityEvaluator.HasAnyActionableCityConstruction(city, view))
            {
                string cName = MapIdentity.Name(city.Name, $"City_{city.SettlementGuid}");
                string shortLine = $"**[Optional | Empty City Queue]** **{cName}** (`cityId=\"{city.SettlementGuid}\"`). Use `city_queue` to add items or leave it idle. See [L2.4].";
                items.Add(new MandatoryDecisionItem
                {
                    Category = "IdleCityQueue",
                    IsAdvisoryOnly = true,
                    ReferenceId = city.SettlementGuid.ToString(),
                    ShortPromptLine = shortLine,
                    DetailedGatePrompt = shortLine
                });
            }
        }

        // Apply the same rule to available research (delegating era eligibility to HasAnyResearchableTechnology).
        if (ResearchQueueTiming.Observed(view) && view.Technology.Queue.Count == 0 &&
            ActionAvailabilityEvaluator.HasAnyResearchableTechnology(view))
        {
            string shortLine = $"**[Optional | Empty Research Queue]** Era {view.EraAndCulture.CurrentEraIndex}. Use `research_queue` to select technologies or leave it idle. See [L2.5].";
            items.Add(new MandatoryDecisionItem
            {
                Category = "IdleResearchQueue",
                IsAdvisoryOnly = true,
                ReferenceId = "research",
                ShortPromptLine = shortLine,
                DetailedGatePrompt = shortLine
            });
        }

        return items;
    }

    // Older event snapshots contain free text. Preserve explicit effect parameters and
    // distinguish definition defaults from effective durations supplied by the game.
    private static string ArchivedStatusDuration(string? eventName, string status, string suffix, bool allowLegacyDb = true)
    {
        if (!allowLegacyDb || suffix.Contains("[duration=", StringComparison.OrdinalIgnoreCase)) return suffix;
        var reported = System.Text.RegularExpressions.Regex.Match(suffix, @"^(\s*for\s+)(\d+)t\b(.*)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!reported.Success && !string.IsNullOrWhiteSpace(suffix)) return suffix;
        if (OfficialEnglishLocalization.TryResolveStatusDuration(eventName, status,
            out int turns, out bool fixedTurns, out bool forced))
        {
            string source = forced ? "event duration" : fixedTurns ? "fixed definition duration" :
                "definition base, effective duration unknown";
            return $" for {turns}t [{source}]" + (reported.Success ? reported.Groups[3].Value : "");
        }
        return reported.Success ? suffix + " [recorded text, effective duration unknown]" : suffix;
    }

    public static string ExpandNarrativeEffectToken(string rawEffect, string? narrativeEventDefName = null, bool allowLegacyDb = true)
    {
        if (string.IsNullOrWhiteSpace(rawEffect)) return string.Empty;
        string trimmed = rawEffect.Trim();
        static string? ResolveDesc(string key, int maxChars, bool useLegacy) =>
            useLegacy
                ? OfficialEnglishLocalization.ResolveOfficialDescription(key, maxChars)
                : OfficialEnglishLocalization.ResolveOfficialLocalizationText(key, maxChars);

        if (trimmed.StartsWith("LegacyTrait:", StringComparison.OrdinalIgnoreCase))
        {
            string trKey = trimmed["LegacyTrait:".Length..].Trim();
            string title = OfficialEnglishLocalization.ResolveOfficialTitle(trKey) ?? trKey;
            string? desc = ResolveDesc(trKey, 500, allowLegacyDb);
            return !string.IsNullOrWhiteSpace(desc)
                ? $"Permanent Legacy Trait: **{title}** (`{trKey}`: {desc})"
                : $"Permanent Legacy Trait: **{title}** (`{trKey}`)";
        }
        if (trimmed.StartsWith("StatusOnSettlementCreation:", StringComparison.OrdinalIgnoreCase))
        {
            string stKey = trimmed["StatusOnSettlementCreation:".Length..].Trim();
            string title = OfficialEnglishLocalization.ResolveOfficialTitle(stKey) ?? stKey;
            string? desc = ResolveDesc(stKey, 300, allowLegacyDb)
                           ?? ResolveDesc($"Effect_{stKey}", 300, allowLegacyDb);
            return !string.IsNullOrWhiteSpace(desc)
                ? $"On New Settlement Creation: {title} (`{stKey}`: {desc})"
                : $"On New Settlement Creation: {title} (`{stKey}`)";
        }
        if (trimmed.StartsWith("UnlockTech:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("UnlockCivic:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("Synergy:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("CostModifier:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("ExperienceModifier:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("BattleAbility:", StringComparison.OrdinalIgnoreCase))
        {
            int colon = trimmed.IndexOf(':');
            string prefix = trimmed[..colon];
            string defKey = trimmed[(colon + 1)..].Trim();
            string title = OfficialEnglishLocalization.ResolveOfficialTitle(defKey) ?? defKey;
            string? desc = ResolveDesc(defKey, 300, allowLegacyDb);
            return !string.IsNullOrWhiteSpace(desc)
                ? $"{prefix}: {title} (`{defKey}`: {desc})"
                : $"{prefix}: {title} (`{defKey}`)";
        }
        if (trimmed.StartsWith("SpawnArmy:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("UnlockConstructible:", StringComparison.OrdinalIgnoreCase))
        {
            int colon = trimmed.IndexOf(':');
            string prefix = trimmed[..colon];
            string[] keys = trimmed[(colon + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            string formatted = string.Join(", ", keys.Select(k => OfficialEnglishLocalization.FormatDefinitionLabel(null, k)));
            return $"{prefix}: {formatted}";
        }
        if (trimmed.StartsWith("Status:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("Descriptor:", StringComparison.OrdinalIgnoreCase))
        {
            int colon = trimmed.IndexOf(':');
            string rest = trimmed[(colon + 1)..].Trim();
            int spaceIdx = rest.IndexOf(' ');
            string defKey = spaceIdx > 0 ? rest[..spaceIdx] : rest;
            string durSuffix = spaceIdx > 0 ? rest[spaceIdx..] : string.Empty;
            if (trimmed.StartsWith("Status:", StringComparison.OrdinalIgnoreCase))
                durSuffix = ArchivedStatusDuration(narrativeEventDefName, defKey, durSuffix, allowLegacyDb);
            string title = OfficialEnglishLocalization.ResolveOfficialTitle(defKey) ?? defKey;
            string? desc = ResolveDesc(defKey, 500, allowLegacyDb)
                           ?? ResolveDesc($"Effect_{defKey}", 500, allowLegacyDb);
            string? scope = !allowLegacyDb || durSuffix.Contains("[Scope:", StringComparison.OrdinalIgnoreCase)
                ? null
                : OfficialEnglishLocalization.ResolveNarrativeStatusScope(narrativeEventDefName, defKey);
            string scopeTag = !string.IsNullOrWhiteSpace(scope) ? $" [Scope: {scope}]" : string.Empty;
            if (!string.IsNullOrWhiteSpace(desc))
            {
                bool isFlatCityFims = defKey.StartsWith("Status_City_", StringComparison.OrdinalIgnoreCase) &&
                                      System.Text.RegularExpressions.Regex.IsMatch(desc, @"[+-]\d+(?:\.\d+)?\s+(?:Food|Industry|Money|Science|Faith)\b");
                string baseYieldNote = isFlatCityFims ? " [base per affected City — scaled by City % modifiers]" : string.Empty;
                return $"{title} (`{defKey}`: {desc}{baseYieldNote}){durSuffix}{scopeTag}";
            }
            return $"{title} (`{defKey}`){durSuffix}{scopeTag}";
        }
        return trimmed;
    }

    /// <summary>
    /// R13: builds a Confirmation-phase AI delegation warning strictly from this battle's own
    /// confirmation bit and live allowed command set (never naming disabled or manual-blocked actions).
    /// </summary>
    public static string FormatConfirmationAiNote(
        BattleCompleteState? battle,
        int viewerEmpireIndex,
        IReadOnlyCollection<string>? allowedCommands,
        bool enforceManual = false)
    {
        if (battle == null || !string.Equals(battle.BattleState, BattleActionPolicy.StateConfirmation, StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        bool offersAi = allowedCommands != null && allowedCommands.Any(c => string.Equals(c, "ai", StringComparison.OrdinalIgnoreCase));
        if (!offersAi && battle.ViewerTurn?.ForceAIControl != true)
            return string.Empty;

        bool? confirmed = TacticalGuard.Confirmation(battle, viewerEmpireIndex);
        if (confirmed == true)
            return " Note: `ai` / `ForceAIControl=true` delegates Deployment/ContenderRound only; your confirmation is already recorded — wait for opponent.";
        if (confirmed == null)
            return $" Note: `ai` / `ForceAIControl=true` delegates Deployment/ContenderRound only; confirmation status is unknown — refresh `battle:{battle.BattleGuid}`.";

        var resolutionOptions = new List<string>(3);
        if (allowedCommands != null)
        {
            foreach (string candidate in new[] { "confirm", "instant", "retreat" })
            {
                if (enforceManual && candidate == "instant")
                    continue;
                if (allowedCommands.Any(c => string.Equals(c, candidate, StringComparison.OrdinalIgnoreCase)))
                    resolutionOptions.Add(candidate);
            }
        }
        if (resolutionOptions.Count == 0)
            return $" Note: `ai` / `ForceAIControl=true` delegates Deployment/ContenderRound only and does NOT auto-confirm Confirmation; no resolution command is currently confirmed — refresh `battle:{battle.BattleGuid}`.";

        string optionList = resolutionOptions.Count == 1
            ? resolutionOptions[0]
            : (resolutionOptions.Count == 2
                ? $"{resolutionOptions[0]} or {resolutionOptions[1]}"
                : $"{resolutionOptions[0]}, {resolutionOptions[1]}, or {resolutionOptions[2]}");
        return $" Note: `ai` / `ForceAIControl=true` delegates Deployment/ContenderRound only and does NOT auto-confirm Confirmation (call {optionList}).";
    }

    public static string ResolveBattleCoordTag(BattleCompleteState b, EmpireCompleteHumanView view) =>
        EnginePanelInspector.FormatBattleCoordTag(b,view);

    public const string CultureConfirmationCategory = "CultureConfirmation";

    /// <summary>
    /// Batch 3 (P1): builds the HARD LOCK item for a chosen-but-unconfirmed next-Era culture choice, or
    /// null when there is no pending choice. Single source of truth shared by <see cref="EvaluateAll"/>
    /// (the <c>[L2.1]</c> HUD + the formal <c>end_turn</c> gate) and the same-turn wake-up coordinator
    /// (<see cref="EvaluateSameTurnWakeUpItems"/>), so the two paths can never disagree.
    /// Engine evidence: <c>ValidateOrderConfirmChangeFaction</c>/<c>ValidateOrderCancelChangeFaction</c>
    /// require <c>nextFactionName non-empty &amp;&amp; !isNextFactionConfirmed</c>, while
    /// <c>TurnEndPass_ChangeFactionIfNecessary</c> applies the change ONLY when confirmed — an unresolved
    /// defer would otherwise be silently dropped at Turn End (culture lock kept, era not flipped).
    /// Viewer-own data only: the pending choice is this empire's private state (GameSnapshot EmpireInfo +
    /// AI <c>HasChosenNextFaction</c>); never populated for foreign empires.
    /// </summary>
    public static MandatoryDecisionItem? TryBuildCultureConfirmationItem(EmpireCompleteHumanView? view)
    {
        if (view?.EraAndCulture == null || !ActionAvailabilityEvaluator.HasPendingUnconfirmedCultureChoice(view))
            return null;
        // v0.6.7 (C-M3): hard-lock/palette parity — `culture_transition` is pruned on Bridges older than
        // v0.6.3 (ActionAvailabilityHelpers.EvaluateCultureTransitionAvailability returns RequiresBridgeV063),
        // so emitting an unsatisfiable hard lock here would deadlock end_turn. Same version gate on both sides.
        if (!ActionAvailabilityEvaluator.SupportsV063(view) ||
            LiveSocietyReadout.Current(view) && !ActionAvailabilityEvaluator.EvaluateCultureTransitionAvailability(view).IsAvailable)
            return null;

        var choice = view.EraAndCulture.NextFactionChoice;
        string definitionName = ActionAvailabilityEvaluator.ResolvePendingCultureChoiceName(view);
        string displayName = !string.IsNullOrWhiteSpace(choice?.NextFactionDisplayName)
            ? choice!.NextFactionDisplayName!.Trim()
            : (!string.IsNullOrWhiteSpace(definitionName)
                ? OfficialEnglishLocalization.FormatDefinitionLabel(null, definitionName)
                : "next-Era culture");
        string cultureTag = !string.IsNullOrWhiteSpace(definitionName) &&
                            !definitionName.Equals(displayName, StringComparison.OrdinalIgnoreCase)
            ? $" (`{definitionName}`)"
            : string.Empty;

        var facts = new List<string>(4);
        if (choice != null)
        {
            facts.Add($"IsChosen={choice.IsChosen}, IsConfirmed={choice.IsConfirmed}, CanConfirm={choice.CanConfirm}, CanCancel={choice.CanCancel}");
            if (LiveSocietyReadout.ObservedCultureTurn(view) is int first)
                facts.Add($"FirstObservedPendingTurn={first}");
            else if (!LiveSocietyReadout.Current(view) && choice.PendingSinceTurn > 0)
                facts.Add($"PendingSinceTurn={choice.PendingSinceTurn}");
            if (!LiveSocietyReadout.Current(view) && !string.IsNullOrWhiteSpace(choice.UnlockRequirement))
                facts.Add($"UnlockRequirement={choice.UnlockRequirement}");
        }
        else
        {
            facts.Add("derived from legacy HasChosenNextFaction=true / IsNextFactionConfirmed=false");
        }
        string flags = LiveSocietyReadout.Current(view) ? string.Empty : choice?.FailureFlags?.Trim() ?? string.Empty;
        if (flags.Length > 0 && !flags.Equals("None", StringComparison.OrdinalIgnoreCase))
            facts.Add($"Flags={flags}");

        string eraLimitWarn = LiveEraReadout.EraLimitConfirmationWarning(view);
        string eraLimitSuffix = eraLimitWarn.Length > 0 ? $" {eraLimitWarn}" : string.Empty;
        string line = $"**[HARD LOCK | Pending Culture Confirmation]** Next-Era culture **{displayName}**{cultureTag} is RESERVED but NOT confirmed ({string.Join(", ", facts)}). The era changes at turn end only after confirmation. {LiveSocietyReadout.CultureActions(view)}{eraLimitSuffix}";
        return new MandatoryDecisionItem
        {
            Category = CultureConfirmationCategory,
            IsHardEngineLock = true,
            ReferenceId = string.IsNullOrWhiteSpace(definitionName) ? "next_faction" : definitionName,
            ShortPromptLine = line,
            DetailedGatePrompt = line
        };
    }

    public static EndTurnGateEvaluation EvaluateEndTurnGate(
        EmpireCompleteHumanView view,
        int currentRound,
        string turnSummary,
        int softGateDegradeAfterRound = DefaultSoftGateDegradeAfterRound,
        bool ignoreSoftGates = false)
    {
        var all = EvaluateAll(view);
        var hardLocks = all.Where(x => x.IsHardEngineLock).ToList();
        // Keep the legacy call shape for archived consumers. Neither round
        // number nor queue activity grants or revokes a player's right to end.
        var notes = all.Where(x => x.IsAdvisoryOnly).ToList();
        if (hardLocks.Count > 0)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"ERROR [MandatoryDecisionsPending] Resolve {hardLocks.Count} pending decision(s), then call `end_turn` again.");
            for (int i = 0; i < hardLocks.Count; i++)
                sb.AppendLine($"\n[{i + 1}] {hardLocks[i].DetailedGatePrompt}");
            return new EndTurnGateEvaluation
            {
                BlockingItems = hardLocks,
                DegradedWarnings = notes,
                FeedbackMessage = sb.ToString().TrimEnd()
            };
        }
        return new EndTurnGateEvaluation
        {
            AllowedToEndTurn = true,
            DegradedWarnings = notes,
            FeedbackMessage = $"End request recorded for T{view.Meta.Turn} E{view.Meta.EmpireIndex}. Engine readiness is checked separately."
        };
    }

    // Same action IDs, choice indices, targets and conditions in the gate and the events panel.
    internal static void AppendEventChoices(EmpireCompleteHumanView view, List<MandatoryDecisionItem> items)
    {
        int selfIdx = view.Meta.EmpireIndex;
        void Incomplete(string kind,bool required)
        {
            string line=kind+" list incomplete. "+(required?"The game reports a pending choice. ":"")+
                "Refresh `view_panel(tab=\"events\")`. A missing row does not confirm resolution.";
            items.Add(new MandatoryDecisionItem{Category=kind+"Read",IsHardEngineLock=required,
                IsAdvisoryOnly=!required,ShortPromptLine=line,DetailedGatePrompt=line});
        }
        bool live=ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19);
        var pending=view.EventsAndNotifications?.PendingNarrativeEvents;
        if (!NarrativeScope.Scoped(view))
        {
            Incomplete("Narrative",true);
            pending=null;
        }
        else if (PlayerEventReadings.Narrative(view)==false)
            Incomplete("Narrative",view.EventsAndNotifications?.HasPendingNarrativeChoice==true &&
                pending is not {Count:>0});
        if (PlayerEventReadings.Osmosis(view)==false)Incomplete("Osmosis",false);
        // 1. Hard Lock: Pending Narrative Events
        foreach (var ne in pending ?? [])
        {
            if(ne.EventGuid==0 || ne.Choices is not {Count:>0})
            {
                Incomplete("Narrative",ne.EventGuid!=0 || view.EventsAndNotifications?.HasPendingNarrativeChoice==true);
                continue;
            }
            var targetSettlement = ne.TargetEntityGuid > 0
                ? view.Settlements.FirstOrDefault(s => s.SettlementGuid == ne.TargetEntityGuid)
                : null;
            var targetArmy = targetSettlement == null && ne.TargetEntityGuid > 0
                ? view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == ne.TargetEntityGuid)
                : null;

            // Geographic metadata remains a separate label. Only native
            // arguments may fill position-sensitive event text.
            IReadOnlyList<string>? effectiveArgs = ne.LocalizationArgs;

            var (evTitle, evDesc) = OfficialEnglishLocalization.ResolveNarrativeEvent(ne.DefinitionName, ne.Title, ne.Description, effectiveArgs);
            bool current=LiveSocietyReadout.Current(view);
            string choices = string.Join(" | ", ne.Choices.Select(c =>
            {
                var (cTitle, cDesc) = OfficialEnglishLocalization.ResolveNarrativeChoice(ne.DefinitionName, c.ChoiceIndex, c.Title, c.Description, effectiveArgs);
                var lines=NarrativeEffects.Lines(c,current);
                string fx = lines.Count > 0
                    ? $" (Effects: {string.Join("; ", lines.Select(el => current ? el : ExpandNarrativeEffectToken(el, ne.DefinitionName, allowLegacyDb: !current)))})"
                    : "";
                string ideo = !current && !string.IsNullOrWhiteSpace(c.IdeologyEffectSummary) ? $" [Ideology: {c.IdeologyEffectSummary}]" : "";
                bool allowed=live ? PlayerEventReadings.CanNarrative(view,ne.EventGuid,c.ChoiceIndex) : c.IsAvailable;
                return $"choice=\"{c.ChoiceIndex}\": {cTitle} [{(allowed ? "Available" : c.IsAvailable ? "Unverified" : $"Locked:{c.FailureFlags}")}]{fx}{ideo}{(string.IsNullOrWhiteSpace(cDesc) ? "" : $" — {cDesc}")}";
            }));

            bool hasCityStatusEffect = !current && ne.Choices.Any(c =>
                NarrativeEffects.Lines(c).Any(el =>
                    el.Contains("Status_City_", StringComparison.OrdinalIgnoreCase) ||
                    el.Contains("Status_Settlement_", StringComparison.OrdinalIgnoreCase)));
            string targetTag = string.Empty;
            if (targetSettlement != null)
            {
                string stName = MapIdentity.Name(targetSettlement.Name, null);
                string coord = ne.TargetColumn is >=0 && ne.TargetRow is >=0
                    ? $" @ ({ne.TargetColumn},{ne.TargetRow})" : string.Empty;
                bool allCityStatusesExplicitSingleAnchor =
                    hasCityStatusEffect &&
                    choices.Contains("[Scope: Single/Anchor City]", StringComparison.Ordinal) &&
                    !choices.Contains("[Scope: All", StringComparison.Ordinal) &&
                    !choices.Contains("[Scope: Matching", StringComparison.Ordinal) &&
                    !choices.Contains("[Scope: Capital", StringComparison.Ordinal) &&
                    ne.Choices.All(c => NarrativeEffects.Lines(c).All(el =>
                        (!el.Contains("Status_City_", StringComparison.OrdinalIgnoreCase) &&
                         !el.Contains("Status_Settlement_", StringComparison.OrdinalIgnoreCase)) ||
                        ExpandNarrativeEffectToken(el, ne.DefinitionName, allowLegacyDb: !current).Contains("[Scope: Single/Anchor City]", StringComparison.Ordinal)));
                string scopeNote = hasCityStatusEffect
                    ? (allCityStatusesExplicitSingleAnchor
                        ? " — see exact `[Scope: Single/Anchor City]` per option below"
                        : " — note: City Status effects may apply to all matching/empire Cities, not solely the anchor City")
                    : string.Empty;
                targetTag = $" [EventAnchor: {stName} (`cityId=\"{targetSettlement.SettlementGuid}\"`){coord}{scopeNote}]";
            }
            else if (targetArmy != null)
            {
                string coord = ne.TargetColumn is >=0 && ne.TargetRow is >=0
                    ? $" @ ({ne.TargetColumn},{ne.TargetRow})" : string.Empty;
                targetTag = $" [EventAnchor: Army `armyId=\"{targetArmy.ArmyGuid}\"`{coord}]";
            }
            else if (ne.TargetEntityGuid > 0 && ne.TargetColumn >= 0 && ne.TargetRow >= 0)
            {
                targetTag = $" [Target: Entity `{ne.TargetEntityGuid}` @ ({ne.TargetColumn},{ne.TargetRow})]";
            }
            else if (ne.TargetColumn >= 0 && ne.TargetRow >= 0)
            {
                targetTag = $" [Location: ({ne.TargetColumn},{ne.TargetRow})]";
            }

            string route=live && !PlayerEventReadings.CanNarrative(view,ne.EventGuid)
                ? "No enabled response confirmed. Refresh your events panel."
                : $"Call `resolve_event(eventId=\"{ne.EventGuid}\", choice=...)`";
            string time=ne.TriggerTurn is int at && at>=0 && at<=view.Meta.Turn ? $" (triggered T{at})" : "";
            string line = $"**[HARD LOCK | Narrative Event]** `eventId=\"{ne.EventGuid}\"` **{evTitle}**{time}{targetTag}: {evDesc} => {route} | Options: {choices}";
            items.Add(new MandatoryDecisionItem
            {
                Category = "NarrativeEvent",
                IsHardEngineLock = true,
                ReferenceId = ne.EventGuid.ToString(),
                ShortPromptLine = line,
                DetailedGatePrompt = line
            });
        }

        // The events panel also includes non-blocking technology offers.
        var offers=view.CultureAndCivics.ActiveOsmosisEvents;
        for (int oi = 0; offers!=null && oi < offers.Count; oi++)
        {
            var os = offers[oi];
            if (!ActionAvailabilityEvaluator.IsActionableOsmosis(os, selfIdx,LiveSocietyReadout.Current(view)))
                continue;

            string osmosisType = os.OsmosisType ?? string.Empty;
            bool hasLiveOsmosisTerms = os.Receiver.HasValue || os.AcceptMoneyCost.HasValue ||
                os.AcceptMoneyCostExact.HasValue || os.DiscardInfluenceCostExact.HasValue ||
                os.DiscardScienceBoostExact.HasValue || os.CivicsPublicOrderPenaltyExact.HasValue ||
                !string.IsNullOrWhiteSpace(os.AcceptFailureFlags) || !string.IsNullOrWhiteSpace(os.DiscardFailureFlags);
            bool appendCivicsUnverifiedNote = !os.Receiver.HasValue &&
                osmosisType.Contains("Civics", StringComparison.OrdinalIgnoreCase);
            string osmosisEffectHint = hasLiveOsmosisTerms
                ? FormatOsmosisTerms(os) + (appendCivicsUnverifiedNote ? " [Discard may affect public order. Effect duration unavailable.]" : string.Empty)
                : appendCivicsUnverifiedNote
                ? FormatOsmosisTerms(os) + " [Discard may affect public order. Effect duration unavailable.]"
                : (osmosisType.Contains("Technology", StringComparison.OrdinalIgnoreCase)
                    ? " [Official HUMANKIND Rule: `purchase` (`Unlock for Money`) pays Money to unlock the offered Technology immediately; `discard` (`Boost Research`) declines the purchase and grants an instantaneous free `+Science` boost into your active Research Queue (which can finish your `[0]` tech immediately if remaining Science is small)]"
                    : string.Empty);
            string affectedCityTag = ResolveOsmosisAffectedCityTag(view, os, selfIdx);
            string territory = os.TerritoryIndex >= 0 ? $", Terr=`#{os.TerritoryIndex}`" : string.Empty;
            string popup=PlayerEventIdentity.Label(os,oi);
            string source=os.InfluencerEmpireIndex>=0 ? $"E{os.InfluencerEmpireIndex}" : "unidentified";
            string details=os.Receiver.HasValue?string.Join(", ",new[]{
                string.IsNullOrWhiteSpace(os.ItemName)?"":"Item="+os.ItemName,
                string.IsNullOrWhiteSpace(os.CivicChoiceName)?"":"Choice="+os.CivicChoiceName,
                string.IsNullOrWhiteSpace(os.EffectsDefinition)?"":"Effects="+os.EffectsDefinition
            }.Where(x=>x.Length!=0)):os.Details;
            var options=new List<string>(2);
            bool acceptAllowed=live ? PlayerEventReadings.CanOsmosis(view,os,true) : PlayerEventReadings.Button(os,true)==true;
            bool discardAllowed=live ? PlayerEventReadings.CanOsmosis(view,os,false) : PlayerEventReadings.Button(os,false)==true;
            if (acceptAllowed) options.Add("\"purchase\"");
            if (discardAllowed) options.Add("\"discard\"");
            string route=options.Count==0?"No enabled response confirmed. Refresh your events panel.":
                $"Call `resolve_event(eventId=\"{popup}\", choice={string.Join(" | ",options)})`";
            bool required=PlayerEventReadings.MandatoryOsmosis(view,os);
            string status=required ? "HARD LOCK" : "Optional this turn";
            string line = $"**[{status} | Cultural Osmosis]** `eventId=\"{popup}\"` Type=`{os.OsmosisType}`{territory}{affectedCityTag}, From={source} ({details}){osmosisEffectHint} => {route}";
            items.Add(new MandatoryDecisionItem
            {
                Category = "CulturalOsmosis",
                IsHardEngineLock = required,
                IsAdvisoryOnly = !required,
                ReferenceId = $"{popup}",
                ShortPromptLine = line,
                DetailedGatePrompt = line
            });
        }
    }

    private static string FormatOsmosisTerms(CulturalOsmosisDto os)
    {
        string Status(bool buy,string? flags)
        {
            var enabled=PlayerEventReadings.Button(os,buy);
            if (!enabled.HasValue)return "unreported";
            if (enabled==true)return V065RenderFacts.HasEngineFlags(flags) ? $"available (native flag {flags})" : "available";
            return V065RenderFacts.HasEngineFlags(flags) ? $"blocked ({flags})" : "blocked";
        }
        var text = new StringBuilder();
        text.Append($" [purchase={Status(true,os.AcceptFailureFlags)}");
        if (os.AcceptMoneyCostExact is decimal quotedMoney && quotedMoney>=0)
            text.Append($", cost {quotedMoney:G29} Money");
        else if (os.AcceptMoneyCost is float money && money>=0 && !V065RenderFacts.IsEngineSentinel(money))
            text.Append($", cost {money:R} Money");
        text.Append($"] [discard={Status(false,os.DiscardFailureFlags)}");
        if (os.DiscardInfluenceCostExact is decimal quotedInfluence && quotedInfluence>=0)
            text.Append($", cost {quotedInfluence:G29} Influence");
        else if (os.DiscardInfluenceCost is float influence && influence>=0 && !V065RenderFacts.IsEngineSentinel(influence))
            text.Append($", cost {influence:R} Influence");
        if (os.DiscardScienceBoostExact is decimal exactBoost)
            text.Append($", {exactBoost:+0.############################;-0.############################;0} Science");
        else if (os.DiscardScienceBoost is float boost && boost>0 && !V065RenderFacts.IsEngineSentinel(boost))
            text.Append($", +{boost:R} Science");
        if (os.CivicsPublicOrderPenaltyExact is decimal nativePenalty)
            text.Append($", public order penalty value {nativePenalty:G29}");
        else if (os.CivicsPublicOrderPenalty is float penalty && penalty!=0 && !V065RenderFacts.IsEngineSentinel(penalty))
            text.Append($", Stability penalty {Math.Abs(penalty):R}");
        if (V065RenderFacts.HasEngineFlags(os.DiscardTriggeringGrievanceType))
            text.Append($", grievance={os.DiscardTriggeringGrievanceType}");
        return text.Append(']').ToString();
    }

    private static string ResolveOsmosisAffectedCityTag(
        EmpireCompleteHumanView view,
        CulturalOsmosisDto os,
        int selfIdx)
    {
        if (view?.Settlements == null || view.Settlements.Count == 0 || os == null)
            return string.Empty;

        SettlementCompleteState? city = null;
        if (os.SettlementGuid > 0)
        {
            city = view.Settlements.FirstOrDefault(s => s.SettlementGuid == os.SettlementGuid);
            if (city == null) return string.Empty;
        }
        else if (os.TerritoryIndex >= 0)
        {
            city = view.Settlements.FirstOrDefault(s =>
                s.MainTerritoryIndex == os.TerritoryIndex ||
                (s.AttachedTerritoryIndices != null && s.AttachedTerritoryIndices.Contains(os.TerritoryIndex)));
        }

        if (city == null && !os.Receiver.HasValue && !os.AcceptMoneyCost.HasValue && view.EventsAndNotifications?.RecentNotifications != null)
        {
            string? itemToken = null;
            if (!string.IsNullOrWhiteSpace(os.Details))
            {
                var im = System.Text.RegularExpressions.Regex.Match(os.Details, @"Item=([^,\s]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (im.Success) itemToken = im.Groups[1].Value;
            }

            foreach (var n in EnginePanelInspector.PlayerNotifications(view).OrderByDescending(x => x.Turn).ThenByDescending(x => x.NotificationId))
            {
                bool isOsmNotif = string.Equals(n.Category, "CulturalOsmosisEventTriggered", StringComparison.OrdinalIgnoreCase) ||
                                  (n.Summary != null && n.Summary.Contains("CulturalOsmosisEventTriggered", StringComparison.OrdinalIgnoreCase));
                if (!isOsmNotif) continue;

                string blob = (n.Summary ?? string.Empty) + " " +
                              (n.Fields != null && n.Fields.TryGetValue("CulturalOsmosisEventInfo", out string? fVal) ? fVal : string.Empty);
                if (!string.IsNullOrWhiteSpace(os.OsmosisType) &&
                    !blob.Contains(os.OsmosisType, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (os.InfluencerEmpireIndex >= 0 &&
                    blob.Contains("ProposingEmpireIndex=", StringComparison.OrdinalIgnoreCase) &&
                    !blob.Contains($"ProposingEmpireIndex={os.InfluencerEmpireIndex}", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (blob.Contains("ReceivingEmpireIndex=", StringComparison.OrdinalIgnoreCase) &&
                    !blob.Contains($"ReceivingEmpireIndex={selfIdx}", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.IsNullOrWhiteSpace(itemToken) &&
                    blob.Contains("ItemName=", StringComparison.OrdinalIgnoreCase) &&
                    !blob.Contains($"ItemName={itemToken}", StringComparison.OrdinalIgnoreCase))
                    continue;

                var gm = System.Text.RegularExpressions.Regex.Match(blob, @"SettlementSimulationEntityGUID=(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (gm.Success && ulong.TryParse(gm.Groups[1].Value, out ulong sGuid))
                {
                    city = view.Settlements.FirstOrDefault(s => s.SettlementGuid == sGuid);
                    if (city != null) break;
                }
            }
        }

        if (city == null)
            return string.Empty;

        string cName = MapIdentity.Name(city.Name, $"City_{city.SettlementGuid}");
        string terrPart = city.MainTerritoryIndex >= 0 ? $"Terr=`#{city.MainTerritoryIndex}`, " : string.Empty;
        string coordPart = city.Column >= 0 && city.Row >= 0 ? $"@ ({city.Column},{city.Row}), " : string.Empty;
        string uncappedPart = EnginePanelInspector.ComputeUncappedStabilitySum(city) is decimal uncapped
            ? $", Uncapped=`{CityReadings.Text(uncapped)}%`"
            : string.Empty;
        return $" [AffectedCity: **{cName}** (`cityId=\"{city.SettlementGuid}\"`, {terrPart}{coordPart}Stability=`{CityReadings.Text(CityReadings.Stability(city), "0")}% -> {CityReadings.Text(CityReadings.Target(city), "0")}%`{uncappedPart})]";
    }
}
