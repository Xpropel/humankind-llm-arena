using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class MandatoryDecisionService
{
    public static bool IsMultiTurnNonBlockingBattleState(string? battleState) =>
        IsSiegeFamilyBattleState(battleState) ||
        string.Equals(battleState, "WaitingSandboxTurnBegin", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(battleState, "WaitForTurnBegin", StringComparison.OrdinalIgnoreCase);

    // Both states are passive for the turn barrier. Only Siege can accept a siege order.
    public static bool IsSiegeFamilyBattleState(string? battleState) =>
        string.Equals(battleState, "Siege", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(battleState, "SiegeContinued", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A leader or a contender independently verified by the game.
    /// </summary>
    public static bool IsViewerBattleParticipant(EmpireCompleteHumanView? view, BattleCompleteState? battle) =>
        view != null && battle != null &&
        TacticalGuard.Participant(battle,view.Meta.EmpireIndex);

    // Whether the player still owes a response is separate from whether a
    // particular button happens to be enabled. A missing confirmation flag
    // must not become an instruction to confirm.
    public static bool BattleStateRequiresViewerCommand(BattleCompleteState? battle, int viewerEmpireIndex)
    {
        if (battle == null || viewerEmpireIndex < 0) return false;
        string state = battle.BattleState ?? string.Empty;
        if (IsMultiTurnNonBlockingBattleState(state)) return false;
        var turn = battle.ViewerTurn;
        if (turn != null && (turn.EmpireIndex != viewerEmpireIndex || turn.BattleState != state ||
            turn.OwnContenderVerified == false)) return false;
        bool localNeedsConfirm = TacticalGuard.Confirmation(battle,viewerEmpireIndex)==false;
        if (string.Equals(state, "Confirmation", StringComparison.OrdinalIgnoreCase))
            // Raw IL (SR01b_battle_force_ai_confirm.il.txt): BattleBrain.Run checks ONLY
            // IsEmpireControlledByHuman in Confirmation (3) and never reads ForceAIControl.
            return !battle.IsFinished && localNeedsConfirm && (turn == null ||
                turn.CanConfirmNow == true);
        if (turn != null)
            return TacticalRules.IsOurPhase(battle, viewerEmpireIndex);
        // Old, archived player snapshots did not include a per-seat phase.
        return string.Equals(state, "Deployment", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(state, "DeploymentAcknowledge", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(state, "Unstack", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(state, "UnstackAcknowledge", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(state, "ContenderRound", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(state, "ContenderRoundAcknowledge", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// v0.6.7 (C-C2): participant in <c>Confirmation</c> that ALREADY confirmed and only waits for the opponent.
    /// Not a hard lock (end_turn allowed) but worth an explicit "waiting" notice so the model does not retry
    /// <c>confirm</c> (engine returns AlreadyConfirmed) or burn a retreat/instant order it does not want.
    /// </summary>
    public static bool IsViewerWaitingForOpponentConfirmation(BattleCompleteState? battle, int viewerEmpireIndex)
    {
        if (battle == null || battle.IsFinished) return false;
        if (!string.Equals(battle.BattleState, "Confirmation", StringComparison.OrdinalIgnoreCase)) return false;
        return TacticalGuard.Confirmation(battle,viewerEmpireIndex)==true;
    }

    /// <summary>
    /// v0.6.5 (P1-7/ACT-05) + v0.6.7 (C-H2): true when the viewer is a siege/battle participant but the engine
    /// data proves that NONE of the viewer's participating units still exists. Such a battle is NOT commandable
    /// and MUST NOT produce an unsatisfiable `battle_command` hard lock (FB#4 deadlock).
    /// <para>
    /// v0.6.7 C-H2: the main-army-GUID check is NO LONGER positive destruction evidence on its own — a city
    /// garrison/militia or a merged main army fought by reinforcements is legitimately absent from
    /// <see cref="MilitaryCompleteState.OwnArmies"/>. Destruction is only concluded when the visible own
    /// battle units are ALL dead AND no reinforcement / garrison-militia / own-army evidence exists. Any
    /// unknown stays conservative (returns true = keep the lock).
    /// </para>
    /// </summary>
    public static bool ViewerHasKnownSurvivingBattleUnits(EmpireCompleteHumanView view, BattleCompleteState battle)
    {
        if (view == null || battle == null) return true;
        int self = view.Meta.EmpireIndex;

        // 1. Deployed/visible own battle units are the strongest direct evidence.
        bool hasOwnVisibleUnits = false;
        bool anyOwnVisibleAlive = false;
        var units = battle.BattleUnits;
        if (units != null && units.Count > 0)
        {
            for (int i = 0; i < units.Count; i++)
            {
                var unit = units[i];
                if (unit == null || unit.EmpireIndex != self) continue;
                hasOwnVisibleUnits = true;
                if (!unit.IsDead) anyOwnVisibleAlive = true;
            }
        }
        if (anyOwnVisibleAlive) return true;

        // 2. C-H2: own army whose GUID is the battle main army, or that is flagged into this battle index
        //    (covers the merged-main-army case where the surviving army carries the battle index).
        var ownArmies = view.Military?.OwnArmies ?? new List<ArmyCompleteState>();
        ulong mainArmyGuid = battle.AttackerEmpireIndex == self
            ? battle.AttackerMainArmyGuid
            : (battle.DefenderEmpireIndex == self ? battle.DefenderMainArmyGuid : 0UL);
        if (mainArmyGuid != 0UL && ownArmies.Any(a => a != null && a.ArmyGuid == mainArmyGuid)) return true;
        if (battle.ViewerBattleSlot >= 0 && ownArmies.Any(a => a != null && a.ViewerBattleSlot == battle.ViewerBattleSlot)) return true;

        // 3. C-H2: reinforcement armies declared for this battle belonging to the viewer still exist even when
        //    the original main army is gone (main army merged into a reinforcing army / garrison relief army).
        var reinforcements = battle.Reinforcements;
        if (reinforcements != null && reinforcements.Count > 0)
        {
            for (int i = 0; i < reinforcements.Count; i++)
            {
                var r = reinforcements[i];
                if (r == null || r.EmpireIndex != self) continue;
                if (!r.OwnCandidate && (r.ArmyGuid!=0UL || r.CanJoin==true)) return true;
            }
        }

        // 4. C-H2: garrison militia. A besieged OWN settlement fields militia that is not part of OwnArmies,
        //    so the defender always has a surviving participant while its city stands.
        if (ViewerOwnsSettlementBesiegedByBattle(view, battle, self)) return true;

        // 5. Only positive destruction evidence (all visible own units dead, no army/reinforcement/garrison
        //    evidence) releases the lock; anything unknown keeps it.
        if (hasOwnVisibleUnits) return false;
        return true;
    }

    /// <summary>
    /// v0.6.7 (C-H2): true when <paramref name="battle"/> is the siege of an own settlement (garrison militia
    /// participant) — matched by battle GUID or by the shared settlement tile.
    /// </summary>
    private static bool ViewerOwnsSettlementBesiegedByBattle(
        EmpireCompleteHumanView view, BattleCompleteState battle, int selfEmpireIndex)
    {
        if (view.Settlements == null || view.Settlements.Count == 0) return false;
        if (battle.AttackerEmpireIndex != selfEmpireIndex && battle.DefenderEmpireIndex != selfEmpireIndex) return false;
        foreach (var settlement in view.Settlements)
        {
            var siege = settlement?.ActiveSiege;
            if (siege == null) continue;
            if (siege.BattleGuid != 0UL && siege.BattleGuid == battle.BattleGuid) return true;
            if (siege.TileIndex >= 0 && battle.BattleTileIndex >= 0 && siege.TileIndex == battle.BattleTileIndex) return true;
        }
        return false;
    }

    /// <summary>
    /// v0.6.5 (P1-7/ACT-05): SINGLE SOURCE OF TRUTH for "this battle currently requires a viewer
    /// battle_command call". Shared by <see cref="EvaluateAll"/>,
    /// <see cref="HasUnresolvedHardEngineLocks"/> and the dynamic palette (`battle_command` availability), so the
    /// hard lock and the mounted tool can never diverge again. Third-party visible battles never hard-lock;
    /// an unacknowledged result requires an enabled, own-seat response. A battle where the viewer has no
    /// surviving units does not force a combat action.
    /// </summary>
    public static bool BattleRequiresViewerCommandNow(EmpireCompleteHumanView view, BattleCompleteState battle)
    {
        if (view == null || battle == null) return false;
        if (IsMultiTurnNonBlockingBattleState(battle.BattleState)) return false;
        int self = view.Meta.EmpireIndex;
        bool participant = IsViewerBattleParticipant(view,battle);
        var turn = battle.ViewerTurn;
        if (battle.BattleGuid == 0 || self < 0 || turn != null &&
            (turn.EmpireIndex != self || turn.BattleState != battle.BattleState || turn.OwnContenderVerified==false))
            return false;
        if (TacticalRules.IsOurPhase(battle, self)) return true;
        if (!participant) return false;
        if (turn == null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17)) return false;
        if (battle.BattleState is BattleActionPolicy.StateResult or BattleActionPolicy.StateResultAcknowledge)
            return turn!=null && BattlePhase.OutstandingResult(battle.BattleState,turn);
        if (battle.IsFinished) return false;
        // v0.6.7 (C-C2/C-H2): Confirmation locks only the side that has NOT confirmed yet; the tactical combat
        // states (Unstack / ContenderRound ...) now require a command too.
        if (!BattleStateRequiresViewerCommand(battle, self)) return false;
        return ViewerHasKnownSurvivingBattleUnits(view, battle);
    }

    /// <summary>True when the viewer is a participant whose units are provably gone on a non-blocking battle row.</summary>
    public static bool IsUnsatisfiableParticipantBattle(EmpireCompleteHumanView view, BattleCompleteState battle)
    {
        if (view == null || battle == null || battle.IsFinished) return false;
        int self = view.Meta.EmpireIndex;
        bool participant = IsViewerBattleParticipant(view,battle);
        if (!participant || IsMultiTurnNonBlockingBattleState(battle.BattleState) ||
            TacticalRules.IsOurPhase(battle,self)) return false;
        if (!BattleStateRequiresViewerCommand(battle, self)) return false;
        return !ViewerHasKnownSurvivingBattleUnits(view, battle);
    }

    /// <summary>Battles that currently hard-lock `end_turn` (same predicate as the palette).</summary>
    public static List<BattleCompleteState> GetBattleHardLockBattles(EmpireCompleteHumanView? view)
    {
        if (view == null) return new List<BattleCompleteState>();
        var battles = view.Military?.ActiveBattles;
        if (battles == null || battles.Count == 0) return new List<BattleCompleteState>();
        return battles.Where(b => b != null && BattleRequiresViewerCommandNow(view, b)).ToList();
    }

    /// <summary>
    /// Returns strictly Category A (vanilla HUMANKIND Same-Turn Engine-Mandatory) items that require
    /// waking up an already-finished LLM empire in the SAME turn before Turn Barrier release.
    /// NEVER includes multi-turn deferrable items (normal demands, Congress votes, passive sieges, paused battles)
    /// or soft local reminders (idle city/research queues).
    /// </summary>
    public static List<MandatoryDecisionItem> EvaluateSameTurnWakeUpItems(EmpireCompleteHumanView view)
    {
        var items = EvaluateAll(view).Where(x => x.IsHardEngineLock).ToList();
        // Batch 3 (P1): a pending-unconfirmed next-Era culture choice is now a first-class hard lock
        // produced by EvaluateAll (so the formal end_turn gate and [L2.1] block on it as well). Keep an
        // explicit defensive fallback in the wake-up phase so this path can never lose the lock if the
        // NextFactionChoice DTO and the legacy HasChosenNextFaction/IsNextFactionConfirmed sources
        // disagree (snapshot/lag), which is exactly the same-turn state this coordinator must catch.
        if (!items.Any(x => string.Equals(x.Category, CultureConfirmationCategory, StringComparison.OrdinalIgnoreCase)))
        {
            var cultureConfirmation = TryBuildCultureConfirmationItem(view);
            if (cultureConfirmation != null)
                items.Add(cultureConfirmation);
        }
        return items;
    }

    /// <summary>
    /// Stable deterministic signature of an empire's current Category A same-turn mandatory locks.
    /// Used by the Multi-Wave Same-Turn Wake-Up Coordinator to wake an empire again ONLY if a NEW
    /// or state-changed mandatory item arrived (e.g. Proposed -> Countered), preventing infinite loops
    /// if a woken empire failed to clear the exact same unchanged lock.
    /// </summary>
    public static string BuildSameTurnWakeUpSignature(EmpireCompleteHumanView view)
    {
        var items = EvaluateSameTurnWakeUpItems(view);
        if (items.Count == 0)
            return string.Empty;
        string Key(MandatoryDecisionItem x)
        {
            string key = $"{x.Category}:{x.ReferenceId}";
            if (x.DiplomaticPeer is int peer && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19))
                key+=":"+DiplomaticWakeVersion(view,x,peer);
            if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19) && PlayerEventReadings.Enabled(view,x) is string buttons)
                key+=":"+buttons;
            if (x.Category == "ActiveBattle" && ulong.TryParse(x.ReferenceId, out var guid))
            {
                var b = TacticalRules.Find(view, guid);
                if (b?.ViewerTurn?.PlayerControlEnabled == true)
                    key += ":" + TacticalRules.Progress(b, view.Meta.EmpireIndex);
            }
            return key;
        }
        return string.Join("|", items
            .Select(Key)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase));
    }

    public static string BuildSameTurnWakeUpBanner(int turn, int waveNumber, IReadOnlyList<MandatoryDecisionItem> wakeUpItems)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"### SAME-TURN MANDATORY WAKE-UP (Turn {turn}, Wave #{waveNumber})");
        sb.AppendLine("You already ended your main actions for this turn, while other empires were still acting in simultaneous-turn play. " +
                      "One or more **same-turn mandatory** items now require your immediate response before Turn " + turn + " can advance " +
                      "(in HUMANKIND, unanswered incoming diplomatic proposals/counter-proposals/consulate offers/gifts/surrenders/enforced demands, active battles, narrative events, and mandatory civic interventions cannot wait until next turn and will expire or auto-resolve at Turn End; a deferred (unconfirmed) next-Era culture choice is also silently dropped at Turn End, so confirm or cancel it now).");
        sb.AppendLine("Resolve the `[HARD LOCK]` item(s) listed below (and in `[L2.1]`) using the appropriate native tool(s), then call `end_turn`. Strategic actions are closed.");
        foreach (var item in wakeUpItems)
            sb.AppendLine($"- {item.ShortPromptLine}");
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Returns strictly Category B (vanilla HUMANKIND Multi-Turn Deferrable) pending items for informational display
    /// in [L2.1] on subsequent turns. These items NEVER block end_turn and NEVER trigger same-turn wake-ups.
    /// </summary>
    public static List<string> EvaluateMultiTurnDeferrableNotices(EmpireCompleteHumanView view) =>
        EvaluateMultiTurnDeferrableNoticesForPolicy(view, PromptBudgetPolicy.Legacy80K);

    public static List<string> EvaluateMultiTurnDeferrableNoticesForPolicy(EmpireCompleteHumanView view, PromptBudgetPolicy? policy)
    {
        var notices = new List<string>();
        int selfIdx = view.Meta.EmpireIndex;

        var enforcedDemandEmpires = view.Meta.MandatoryTurnBlockers
            .Where(b => string.Equals(b.Category, "EnforcedDemand", StringComparison.OrdinalIgnoreCase) && int.TryParse(b.ReferenceId, out _))
            .Select(b => int.Parse(b.ReferenceId))
            .ToHashSet();

        // 1. Normal (non-enforced) incoming Demands — persist across turns in OnGoingDemands; never block Turn Finish
        var incomingNormalDemands = EnginePanelInspector.ViewerDemandRows(view).Where(EnginePanelInspector.IsLiveDemandTerm)
            .Where(d => d.TargetEmpireIndex == selfIdx &&
                        d.InitiatorEmpireIndex >= 0 &&
                        d.InitiatorEmpireIndex != selfIdx &&
                        !enforcedDemandEmpires.Contains(d.InitiatorEmpireIndex))
            .GroupBy(d => d.InitiatorEmpireIndex)
            .OrderBy(g => g.Key);
        foreach (var grp in incomingNormalDemands)
        {
            var rel = view.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == grp.Key);
            if (EnginePanelInspector.IsIncomingDemandLockedByWar(rel))
                continue; // Active War (`WrongDiplomaticAction`): peacetime AcceptDemands/RefuseDemands are unavailable until Peace; [L2.9]/diplomacy panel shows FrozenAtWar.
            string actions = EnginePanelInspector.FormatDemandResponseActions(rel,view:view);
            if (actions.Length == 0 && EnginePanelInspector.InspectIncomingDemandResponseState(rel).IsAlreadyRefused)
                continue;

            string actor = OfficialEnglishLocalization.FormatEmpireActorLabel(view, grp.Key);
            var distinctTypes = grp.Select(d => d.GrievanceType).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            bool fullDemandTypes = policy?.IsHighCapacity == true;
            string types = fullDemandTypes
                ? string.Join(", ", distinctTypes)
                : string.Join(", ", distinctTypes.Take(3)) + (distinctTypes.Count > 3
                    ? $" (+{distinctTypes.Count - 3} more; use view_panel(tab=\"diplomacy\", targetId=\"{grp.Key}\"))"
                    : string.Empty);
            string hint = actions.Length > 0
                ? $"Available replies `diplomacy(empireId={grp.Key}, action={actions})`"
                : "No response confirmed available";
            notices.Add($"**[PENDING / MULTI-TURN — Does NOT block `end_turn`]** {grp.Count()} incoming Demand(s) from {actor} (`{types}`). {hint}. Inspect `view_panel(tab=\"diplomacy\", targetId=\"{grp.Key}\")`.");
        }

        // 2. Active International Congress Civic / Crisis Votes (multi-turn TurnBegin..TurnEnd; never block Turn Finish)
        var ic = view.Diplomacy.InternationalCongress;
        if (ic != null)
        {
            bool legacy=!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,16);
            if (ic.AnyActiveCivicVote && ic.ActiveCivicVote != null && ic.ActiveCivicVote.MyChoiceIndex < 0 &&
                (legacy || (ic.Options != null && ic.Options.Any(a=>a.Action=="VoteForCivicChoiceIndex" && CongressRules.Available(view.Meta,ic,a)))))
            {
                string timing = ic.ActiveCivicVote.TurnEnd > 0
                    ? $"Ends T{ic.ActiveCivicVote.TurnEnd}, `{Math.Max(0, ic.ActiveCivicVote.TurnEnd - view.Meta.Turn)}`t left"
                    : "end turn unknown";
                string before = ic.ActiveCivicVote.TurnEnd > 0 ? $"before T{ic.ActiveCivicVote.TurnEnd}" : "before vote closes";
                notices.Add($"**[PENDING / MULTI-TURN — Does NOT block `end_turn`]** International Congress Civic Vote on `{ic.ActiveCivicVote.CivicName}` ({timing}, not yet voted) => Cast ballot anytime {before} via `congress_action(op=\"vote_civic\", ...)` or inspect `view_panel(tab=\"diplomacy\")`.");
            }
            foreach (var cr in ic.ActiveCrisisVotes ?? new List<InternationalCrisisVoteDto>())
            {
                if (cr != null && cr.MySidedEmpireIndex < 0 && (legacy || (ic.Options != null && ic.Options.Any(a=>VoteBinding.Matches(view.Meta,cr,a) &&
                    a.Action.StartsWith("SideWith",StringComparison.Ordinal) && CongressRules.Available(view.Meta,ic,a)))))
                {
                    string timing = cr.TurnEnd > 0
                        ? $"Ends T{cr.TurnEnd}, `{Math.Max(0, cr.TurnEnd - view.Meta.Turn)}`t left"
                        : "end turn unknown";
                    string before = cr.TurnEnd > 0 ? $"before T{cr.TurnEnd}" : "before vote closes";
                    notices.Add($"**[PENDING / MULTI-TURN — Does NOT block `end_turn`]** International Congress Crisis Vote `crisisId={VoteBinding.Selector(view.Meta,cr)}` (E{cr.DeclaratorEmpireIndex} vs E{cr.TargetedEmpireIndex}, {timing}, not yet voted) => Cast ballot anytime {before} via `congress_action(op=\"vote_crisis\", ...)`.");
                }
            }
        }

        // 3. Passive Sieges & Multi-Turn Paused Battles (never block Turn Finish)
        foreach (var b in view.Military.ActiveBattles)
        {
            if (b == null || b.IsFinished || !IsMultiTurnNonBlockingBattleState(b.BattleState))
                continue;
            // v0.6.8 (V67-H9): third-party observers must never be prompted to call siege_command.
            if (!IsViewerBattleParticipant(view, b))
                continue;
            string coordTag = ResolveBattleCoordTag(b, view);
            string atkLabel = OfficialEnglishLocalization.FormatEmpireActorLabel(view, b.AttackerEmpireIndex);
            string defLabel = OfficialEnglishLocalization.FormatEmpireActorLabel(view, b.DefenderEmpireIndex);
            if (IsSiegeFamilyBattleState(b.BattleState))
            {
                notices.Add($"**[PENDING / MULTI-TURN — Does NOT block `end_turn`]** Active Passive Siege `battleId=\"{b.BattleGuid}\"`{coordTag} (`State={b.BattleState}`, Attacker={atkLabel} vs Defender={defLabel}). {EnginePanelInspector.FormatBattleCommandRoutingHint(b,view)}");
            }
            else
            {
                notices.Add($"**[PENDING / MULTI-TURN — Does NOT block `end_turn`]** Multi-Turn Battle `battleId=\"{b.BattleGuid}\"`{coordTag} (`State={b.BattleState}`, Attacker={atkLabel} vs Defender={defLabel}) => Paused until next turn begins (does NOT block `end_turn`).");
            }
        }

        // 4. v0.6.5 (ACT-05): battles the viewer can never command (third-party visible) or whose own
        // participating units are provably gone must be explicitly declared as engine-resolved — otherwise the
        // model keeps retrying a machine-rejected `battle_command` and believes `end_turn` is blocked (FB#4).
        foreach (var b in view.Military.ActiveBattles)
        {
            if (b == null || b.IsFinished || IsMultiTurnNonBlockingBattleState(b.BattleState))
                continue;
            int self = view.Meta.EmpireIndex;
            bool participant = IsViewerBattleParticipant(view,b);
            string coordTag = ResolveBattleCoordTag(b, view);
            string atkLabel = OfficialEnglishLocalization.FormatEmpireActorLabel(view, b.AttackerEmpireIndex);
            string defLabel = OfficialEnglishLocalization.FormatEmpireActorLabel(view, b.DefenderEmpireIndex);
            if (!participant)
            {
                if (EnginePanelInspector.ObservedThirdPartyBattle(view,b))
                    notices.Add($"**[OBSERVED / NON-COMMANDABLE]** Visible third-party Battle slot {b.ViewerBattleSlot}{coordTag} ({b.BattleState}) does not block `end_turn`.");
            }
            else if (IsUnsatisfiableParticipantBattle(view, b))
            {
                notices.Add($"**[ENGINE-RESOLVING — Does NOT block `end_turn`]** Battle `battleId=\"{b.BattleGuid}\"`{coordTag} (`State={b.BattleState}`) has no surviving army of yours on the field (destroyed / reinforcement gone) — the engine completes it at Turn End; do NOT retry `battle_command`, and `end_turn` is allowed.");
            }
        }

        return notices;
    }

    /// <summary>
    /// Round 12 (BUG 2.2): a coarse bridge-reported NarrativeEvent blocker (e.g. from AI AnyPendingChoice
    /// when only NoUI / Civics narrative events remain) does NOT lock Turn End once Domain 12 proves a
    /// complete, scoped narrative scan with zero player-menu narrative choices.
    /// </summary>
    public static bool IsNonBlockingNarrativeBlocker(EmpireCompleteHumanView? view, MandatoryBlockerDto? blocker)
    {
        if (view == null || blocker == null ||
            !string.Equals(blocker.Category, "NarrativeEvent", StringComparison.OrdinalIgnoreCase))
            return false;
        var events = view.EventsAndNotifications;
        if (events == null || events.PendingNarrativeEvents == null || events.PendingNarrativeEvents.Count > 0)
            return false;
        return PlayerEventReadings.Narrative(view) == true && events.HasPendingNarrativeChoice == false;
    }

    /// <summary>
    /// Round 12 (BUG 2.2): paused multi-turn battles (WaitingSandboxTurnBegin / WaitForTurnBegin),
    /// passive sieges (Siege / SiegeContinued), and active battles whose matched row does not require
    /// a viewer command now must never keep HasUnresolvedHardEngineLocks stuck true.
    /// </summary>
    public static bool IsNonBlockingBattleBlocker(EmpireCompleteHumanView? view, MandatoryBlockerDto? blocker)
    {
        if (view == null || blocker == null ||
            !string.Equals(blocker.Category, "ActiveBattle", StringComparison.OrdinalIgnoreCase))
            return false;
        if (TryExtractBattleStateFromBlockerDescription(blocker.Description, out string? descState) &&
            IsMultiTurnNonBlockingBattleState(descState))
            return true;
        if (ulong.TryParse(blocker.ReferenceId, out ulong bGuid))
        {
            var matchBattle = view.Military?.ActiveBattles?.FirstOrDefault(b => b != null && b.BattleGuid == bGuid);
            if (matchBattle != null && !BattleRequiresViewerCommandNow(view, matchBattle))
                return true;
        }
        return false;
    }

    private static bool TryExtractBattleStateFromBlockerDescription(string? description, out string? battleState)
    {
        battleState = null;
        if (string.IsNullOrWhiteSpace(description)) return false;
        int open = description.IndexOf('(');
        if (open < 0) return false;
        int close = description.IndexOf(')', open + 1);
        if (close <= open + 1) return false;
        battleState = description.Substring(open + 1, close - open - 1).Trim();
        return battleState.Length > 0;
    }

    public static bool HasUnresolvedHardEngineLocks(EmpireCompleteHumanView view)
    {
        if (EvaluateSameTurnWakeUpItems(view).Count > 0) return true;
        // v0.6.5 (ACT-05): the raw battle scan now uses the SAME predicate as the palette/hard lock so a
        // third-party or provably-dead battle can never keep `end_turn` blocked.
        if (GetBattleHardLockBattles(view).Count > 0) return true;
        // Guard against any bridge-reported hard blocker not yet covered by EvaluateAll (excluding
        // NoUI/Civics narrative events already cleared by a complete Domain 12 read, paused
        // WaitingSandboxTurnBegin / WaitForTurnBegin battles, and non-blocking battle rows).
        foreach (var blocker in view.Meta.MandatoryTurnBlockers)
        {
            // Older views reported both private editor slots as mandatory.
            // Ignore only an identified voluntary draft in a complete pair.
            if (blocker.Category=="SurrenderTerms" && int.TryParse(blocker.ReferenceId,out int partner) &&
                view.Diplomacy.MajorRelations.Any(r=>r.OtherEmpireIndex==partner && r.Conflict?.SurrenderSlotsRead==true &&
                    DiplomaticViewerRules.ConflictVisible(view.Meta,r)) &&
                view.Diplomacy.SurrenderPropositions.Any(s=>s.EditorSlot=="CurrentSurrenderToOtherProposition" &&
                    s.Status=="None" && s.EmpireToFill==view.Meta.EmpireIndex &&
                    s.LoserEmpireIndex==view.Meta.EmpireIndex && s.WinnerEmpireIndex==partner))continue;
            if (IsNonBlockingNarrativeBlocker(view, blocker))
                continue;
            if (IsNonBlockingBattleBlocker(view, blocker))
                continue;
            return true;
        }
        return false;
    }
}
