using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static bool CanInspectBattleTurn(BattleCompleteState battle, int viewer) =>
        viewer >= 0 && battle.BattleGuid != 0 &&
        TacticalGuard.Participant(battle,viewer) &&
        (battle.ViewerTurn == null || battle.ViewerTurn.EmpireIndex == viewer);

    private const int LegacyMaxShownRefusalIds = 30;
    private const int LegacyMaxSpecialTerrainTiles = 16;

    public static string RenderBattleTurnPanelForPolicy(EmpireCompleteHumanView view, string id, PromptBudgetPolicy? policy) =>
        RenderBattleTurnPanel(view, id, policy);

    public static string InspectReplyMilitary(EmpireCompleteHumanView view, string? id, bool highCapacity) =>
        FinishPanel(view, RenderMilitaryPanel(view, id, highCapacity, replyOnly: true));

    // Same participant and publication checks as the ordinary battle panel.
    // A strategic reinforcement check cannot offer an order during a reply.
    internal static string InspectReplyBattle(EmpireCompleteHumanView view, ulong id, bool highCapacity) =>
        FinishPanel(view, RenderBattleTurnPanel(view, id.ToString(CultureInfo.InvariantCulture),
            highCapacity ? PromptBudgetPolicy.HighCapacity1M70 : null, replyOnly: true));

    private static string RenderBattleTurnPanel(EmpireCompleteHumanView view, string id, PromptBudgetPolicy? policy = null,
        bool replyOnly = false)
    {
        const string reinforcementClosed = "Reinforcement orders are unavailable in this reply.";
        string missing = replyOnly ? "No matching participant battle. " + reinforcementClosed
            : "No matching participant battle (only active battles where you are a participant expose turn panels; third-party or observer-only Confirmation battles do not). If an own army is LockedByBattle, check `army_upkeep(op=\"reinforce\"/\"move_reinforce\")` eligibility or wait for the phase to advance.";
        var parts=id.Split(':',StringSplitOptions.TrimEntries);
        string section=parts.Length==1?"":parts[1].ToLowerInvariant();
        if (parts.Length>2 || parts.Length==2 && section is not ("targets" or "roster" or "terrain" or "support"))return missing;
        if (!ulong.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out ulong guid) || guid == 0)
            return missing;

        int viewer = view.Meta.EmpireIndex;
        var battle = view.Military.ActiveBattles.FirstOrDefault(b => b != null && b.BattleGuid == guid);
        if (battle == null)
        {
            var closed = ParticipantAftermath.Recent(view).FirstOrDefault(a=>a.Id==guid);
            bool pinPending = closed != null && PlayerMissionReports.Pending(view).Any(a => a.ResultBattleGuid == guid && a.Action == BattlePin.Action);
            return closed==null ? RetainedBattleResults.Detail(view,guid) ?? missing : closed.Summary+$" Source is your battle result notification. No active command. [Source=LiveAftermathNotification; PinPending={pinPending}]"+RetainedBattleResults.FormatSiegeCitySeparation(view, closed.Siege, guid);
        }
        if (!CanInspectBattleTurn(battle, viewer))
        {
            if (TacticalGuard.AllyReinforcementCandidate(battle, viewer))
            {
                string side = !string.IsNullOrEmpty(battle.ViewerTurn?.OwnGroupRole) ? $", side={battle.ViewerTurn.OwnGroupRole}" : string.Empty;
                string allyEdges = ReinforcementReadout.FormatVisibleEdgeSummary(view, battle, maxShown: policy?.IsHighCapacity == true ? int.MaxValue : 24, requireHexFlag: true);
                return $"Battle {guid} (State={BattleActionPolicy.NormalizeStateName(battle.BattleState)}{side}): ally reinforcement candidate (not yet a participant). Optional — no order required. {FormatVisibleBattleArmiesWithoutRoles(view, battle, viewer)} {allyEdges} Inspect `battle:{guid}:join:<armyId>:<tile>`" +
                    (replyOnly ? ". " + reinforcementClosed : $" or use `army_upkeep(op=\"reinforce\", armyId=..., battleId={guid})` if CanJoinHere=true (no coordinates; or `op=\"move_reinforce\"` with `x, y, maxTurns`). Note: if this battle ends or retreats mid-turn, a locked army may stay IsLocked until turn advance and reinforce/move_reinforce returns ReinforcementUnavailable.");
            }
            if (ObservedThirdPartyBattle(view, battle))
                return $"Battle {guid} (State={BattleActionPolicy.NormalizeStateName(battle.BattleState)}): third-party observer only (not under your control). No order required. {FormatVisibleBattleArmiesWithoutRoles(view, battle, viewer)} If an own army is LockedByBattle near this arena, use `army_upkeep(op=\"reinforce\"/\"move_reinforce\")` only if eligible, or wait for the phase to advance.";
            return missing;
        }

        var sb = new StringBuilder();
        string phase = BattleActionPolicy.NormalizeStateName(battle.BattleState);
        var turn = battle.ViewerTurn;
        var report = battle.Report;
        bool paused = BattleTurnPause.Current(view,battle);
        bool? isAmbush = battle.IsAmbush ?? report?.IsAmbush;
        string ambushTag = isAmbush.HasValue ? $" | IsAmbush={isAmbush.Value}" : string.Empty;
        string? arenaConfig = ReadOptionalBattleArenaConfigKind(battle);
        string arenaConfigTag = arenaConfig != null ? $" | ArenaConfig={arenaConfig}" : string.Empty;
        string waterBattleTag = battle.IsWaterBattle.HasValue ? $" | WaterBattle={battle.IsWaterBattle.Value}" : string.Empty;
        bool isPreTacticalPhase =
            string.Equals(phase, BattleActionPolicy.StateConfirmation, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(phase, BattleActionPolicy.StateUnstack, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(phase, BattleActionPolicy.StateUnstackAcknowledge, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(phase, BattleActionPolicy.StateDeployment, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(phase, BattleActionPolicy.StateDeploymentAcknowledge, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(phase, BattleActionPolicy.StateInitialized, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(phase, BattleActionPolicy.StateStart, StringComparison.OrdinalIgnoreCase);
        string unstartedRoundHint = battle.CurrentRound is null or < 0 &&
                                    battle.MaximumRoundCount is >= 0 &&
                                    isPreTacticalPhase
            ? " (unstarted; max from Battle.GetMaximumRoundCount)"
            : string.Empty;
        sb.AppendLine($"## Battle {guid}{FormatBattleCoordTag(battle, view)} | State={phase} | {FormatBattleRoundTag(battle)}{unstartedRoundHint}{ambushTag}{arenaConfigTag}{waterBattleTag}");
        if ((turn != null && !string.IsNullOrEmpty(turn.BattleState) &&
             !string.Equals(phase, turn.BattleState, StringComparison.OrdinalIgnoreCase)) ||
            (report is { Available: true, RoundCount: >= 0 } && battle.MaximumRoundCount > 0 &&
             report.RoundCount != battle.CurrentRound))
        {
            sb.AppendLine("Battle changed during observation. Refresh before selecting a command.");
            return sb.ToString();
        }

        bool leader = battle.AttackerEmpireIndex == viewer || battle.DefenderEmpireIndex == viewer;
        string role = battle.AttackerEmpireIndex == viewer ? "Attacker" : battle.DefenderEmpireIndex == viewer ? "Defender" : "Reinforcement";
        var siege = view.Military.ActiveSieges?.Where(s=>s?.BattleGuid==guid &&
            BridgeViewerSafetyRules.CanExposeSiegeFullFields(s.ViewerRole) &&
            (s.ViewerRole=="Defender" && s.DefenderEmpireIndex==viewer ||
             s.ViewerRole=="Besieger" && s.BesiegerEmpireIndex==viewer)).Take(2).ToList();
        SiegeSummaryDto? matchedSiege = null;
        if (siege?.Count==1 &&
            ((siege[0].BesiegerEmpireIndex==battle.AttackerEmpireIndex && siege[0].DefenderEmpireIndex==battle.DefenderEmpireIndex) ||
             (siege[0].BesiegerEmpireIndex==battle.DefenderEmpireIndex && siege[0].DefenderEmpireIndex==battle.AttackerEmpireIndex)))
        {
            matchedSiege = siege[0];
        }
        bool isSiegeNonTacticalPhase =
            phase is BattleActionPolicy.StateSiege or BattleActionPolicy.StateSiegeContinued ||
            string.Equals(phase, "WaitTurn", StringComparison.OrdinalIgnoreCase) ||
            (matchedSiege != null &&
             string.Equals(matchedSiege.SiegeState, "WaitTurn", StringComparison.OrdinalIgnoreCase) &&
             phase != BattleActionPolicy.StateContenderRound &&
             phase != BattleActionPolicy.StateDeployment);
        if (section == "targets" && isSiegeNonTacticalPhase)
        {
            var headerParts = new List<string>(4);
            if (matchedSiege != null)
            {
                headerParts.Add(matchedSiege.SettlementGuid != 0UL
                    ? $"Settlement=`{MapIdentity.Name(matchedSiege.SettlementName)}` (cityId={matchedSiege.SettlementGuid})"
                    : "Settlement=unknown");
            }
            headerParts.Add($"OwnRole={role}");
            if (matchedSiege != null && !matchedSiege.SiegeDataStale && !string.IsNullOrWhiteSpace(matchedSiege.ViewerRole))
                headerParts.Add($"SiegeRole={matchedSiege.ViewerRole}");
            if (matchedSiege != null && !string.IsNullOrWhiteSpace(matchedSiege.SiegeState))
                headerParts.Add($"SiegeState=`{matchedSiege.SiegeState}`");
            sb.AppendLine(string.Join(" | ", headerParts));
            sb.AppendLine($"No live tactical round targets exist yet in Siege/WaitTurn (`{phase}`).");
            if (matchedSiege != null) sb.AppendLine(FormatCurrentSiegeOptions(matchedSiege, view));
            return sb.ToString();
        }
        if (section == "terrain")
        {
            if (battle.AttackerEmpireIndex>=0 && battle.DefenderEmpireIndex>=0 &&
                battle.AttackerEmpireIndex!=battle.DefenderEmpireIndex)
                sb.AppendLine($"Current leaders: attacking {V065FollowupRenderFacts.FormatBattleReportActorLabel(view, battle.AttackerEmpireIndex)}, defending {V065FollowupRenderFacts.FormatBattleReportActorLabel(view, battle.DefenderEmpireIndex)}.");
            if (leader && turn?.EmpireIndex == viewer && turn.OwnContenderVerified==true && report?.WaitingForThirdPartyReinforcement==true)
                sb.AppendLine("Third-party reinforcement wait is active. The game controls this transition.");
            AppendBattlefield(sb, view, battle, alreadyPrintedDeployment: false, alreadyPrintedEdges: false, includeTerrainGrid: true, replyOnly: replyOnly);
            sb.AppendLine(FormatBattleRoundCapNote(battle, isAmbush));
            string terrainHints = FormatOptionalBattleTileTerrainHints(battle, view, policy);
            if (terrainHints.Length > 0)
                sb.AppendLine(terrainHints);
            return sb.ToString();
        }
        sb.AppendLine($"Current tactical OwnRole={role}");
        if (battle.AttackerEmpireIndex>=0 && battle.DefenderEmpireIndex>=0 &&
            battle.AttackerEmpireIndex!=battle.DefenderEmpireIndex)
            sb.AppendLine($"Current leaders: attacking {V065FollowupRenderFacts.FormatBattleReportActorLabel(view, battle.AttackerEmpireIndex)}, defending {V065FollowupRenderFacts.FormatBattleReportActorLabel(view, battle.DefenderEmpireIndex)}.");
        if (matchedSiege != null)
        {
            if (!matchedSiege.SiegeDataStale)
                sb.AppendLine($"Siege role={matchedSiege.ViewerRole} | state={matchedSiege.SiegeState}.");
            AppendBesiegedCityBattleHeader(sb, matchedSiege, view);
            if (isSiegeNonTacticalPhase && !matchedSiege.SiegeDataStale)
            {
                string breakdown = FormatSiegeControlBreakdown(matchedSiege, battle, view);
                if (breakdown.Length > 0)
                    sb.AppendLine(breakdown);
            }
        }
        if (turn?.EmpireIndex == viewer)
        {
            if (turn.OwnGroupRole is "Attacker" or "Defender")
            {
                sb.AppendLine($"Original battle group OwnGroup={turn.OwnGroupRole}.");
                var side=CurrentTacticalSide(battle,turn.OwnGroupRole);
                if(side!=null && (!leader || role==side))
                    sb.AppendLine($"Your group is currently {side}." +
                        (turn.OwnGroupRole!=side ? " The tactical roles have reversed. Original group labels stay fixed." : ""));
            }
            sb.AppendLine($"Current live toggles | OwnAIControl={BattleFlag(turn.ForceAIControl)}, OwnAutoDeploy={BattleFlag(turn.AutoDeploy)}");
            if (turn.OwnContenderVerified==true)
            {
                bool nativeResult=BattlePhase.NativeResultTransition(phase,turn);
                string ackLabel=nativeResult ? "native result validator" : "ack";
                string ackVal = !nativeResult && turn.CanAcknowledgeResultNow == null &&
                    phase is not (BattleActionPolicy.StateResult or BattleActionPolicy.StateResultAcknowledge)
                    ? "n/a (non-Result phase)"
                    : BattleFlag(turn.CanAcknowledgeResultNow);
                sb.AppendLine($"Game validators | confirm={BattleFlag(turn.CanConfirmNow)} instant={BattleFlag(turn.CanRequestInstantResolveNow)} {ackLabel}={ackVal}");
                if (nativeResult)
                {
                    sb.AppendLine(BattleActionPolicy.NativeResultText);
                    sb.AppendLine($"Native validators (permission flags, not live state) | AI control={BattleFlag(turn.CanSetAiControlNow)} empire auto-deployment={BattleFlag(turn.CanSetAutoDeployNow)}. Combat delegation is closed.");
                }
                else if (paused)sb.AppendLine($"Validator flags only | ai={BattleFlag(turn.CanSetAiControlNow)} auto_deploy={BattleFlag(turn.CanSetAutoDeployNow)}. No toggle offered.");
                else sb.AppendLine($"AllowedControls (permission flags, not live state) | ai={BattleFlag(turn.CanSetAiControlNow)} auto_deploy={BattleFlag(turn.CanSetAutoDeployNow)}. Each toggle requires enabled=true or false. Auto-deployment changes your empire setting.");
                if (turn.RequireManualBattles && !paused)sb.AppendLine("This experiment only permits disabling automation.");
                if (leader && phase=="Siege")sb.AppendLine($"Native siege validators | continue={BattleFlag(turn.CanContinueSiegeNow)} abandon={BattleFlag(turn.CanAbandonSiegeNow)}. Use only the listed siege options.");
                if (phase==BattleActionPolicy.StateUnstack)
                    sb.AppendLine($"Deployment transition | native ready={BattleFlag(turn.UnstackReady)}");
                if (leader && report?.WaitingForThirdPartyReinforcement==true)
                    sb.AppendLine("Third-party reinforcement wait is active. The game controls this transition.");
            }
            if (turn.OwnWarSupportWonByUnitsExact.HasValue || turn.OwnWarSupportLossByUnitsExact.HasValue)
                sb.AppendLine($"Own battle war support by units | Won=`{FormatBattleExact(turn.OwnWarSupportWonByUnitsExact)}` Loss=`{FormatBattleExact(turn.OwnWarSupportLossByUnitsExact)}`");
            if (leader)
            {
                string instantClarification = battle.CanHumanInstantResolve == true
                    ? (isSiegeNonTacticalPhase && turn.RequireManualBattles
                        ? " (engine flag only — Siege/WaitTurn requires Assault/Sortie first, and manual-battles policy disables instant resolve)"
                        : isSiegeNonTacticalPhase
                            ? " (engine flag only — Siege/WaitTurn requires Assault/Sortie first; `instant` is unavailable during Siege prep)"
                            : turn.RequireManualBattles
                                ? (paused ? " (engine flag only — disabled in manual-battles mode)" : " (engine flag only — disabled in manual-battles mode; fight manually)")
                                : string.Empty)
                    : string.Empty;
                sb.AppendLine($"Engine instant resolution={BattleFlag(battle.CanHumanInstantResolve)}, manual seats only={turn.RequireManualBattles}{instantClarification}");
            }
        }
        if (section=="support")
        {
            if (turn?.EmpireIndex!=viewer || report?.SupportRosterAvailable!=true ||
                report.ExternalSupports.Any(a=>!a.MatchesRoster(view.Military,viewer)))
                return sb.AppendLine("Your battle support list is unavailable. Refresh this battle.").ToString();
            if (report.SupportRosterComplete != true)
                sb.AppendLine("Partial support roster. Some entries could not be verified.");
            if (report.ExternalSupports.Count == 0 && report.SupportRosterComplete != true)
                return sb.ToString();
            if (report.ExternalSupports.Count==0)
                return sb.AppendLine("No supporting formations listed for your side at this frame.").ToString();
            sb.AppendLine("Own external support panel. Check action availability and the selected cell before ordering.");
            foreach (var x in report.ExternalSupports)
            {
                var units=x.IsSquadron ? view.Military.OwnSquadrons.Single(a=>a.SquadronGuid==x.EntityGuid).Units
                    : view.Military.OwnArmies.Single(a=>a.ArmyGuid==x.EntityGuid).Units;
                string? op = x.SupportType switch
                {
                    "AirStrike" when x.IsSquadron => "air_strike",
                    "MissileStrike" when x.IsSquadron => "missile_strike",
                    "ArtilleryStrike" when !x.IsSquadron => "artillery_strike",
                    _ => null
                };
                string formation=x.IsSquadron?"squadronId":"armyId";
                sb.AppendLine($"- {x.SupportType} {formation}={x.EntityGuid} range={BattleValue(x.AttackRange)}, lock={BattleFlag(x.LockedByBattle)}, " +
                    $"roster=[{string.Join(",",units.Select(u=>u.UnitGuid))}]." +
                    (op == null ? " No preview binding for this support type." :
                     $" Preview military targetId=bombard:{op}:{x.EntityGuid}:<unitId>:<x>:<y>."));
            }
            return sb.ToString();
        }
        if (section=="" && report?.SupportRosterAvailable==true && report.ExternalSupports.Count>0)
            sb.AppendLine($"Your support candidates={report.ExternalSupports.Count}{(report.SupportRosterComplete == true ? "" : " verified (list incomplete)")}. Inspect battle:{guid}:support.");
        if (phase==BattlePhase.StateUnstack || BattleActionPolicy.IsAutomaticAcknowledgement(phase))
            sb.AppendLine(BattleActionPolicy.AutomaticPhaseText);
        if (turn!=null && turn.PlayerControlEnabled)
        {
            AppendOwnBattleRoster(sb,view,battle);
            if (section=="")sb.AppendLine(paused ? $"Focused views battle:{guid}:roster, battle:{guid}:terrain." : $"Focused views battle:{guid}:targets, battle:{guid}:roster, battle:{guid}:terrain.");
        }
        if (section == "targets")
        {
            if (!isSiegeNonTacticalPhase &&
                !string.Equals(phase, BattleActionPolicy.StateContenderRound, StringComparison.OrdinalIgnoreCase))
            {
                sb.AppendLine(
                    $"Tactical unit attack targets (`battle:{guid}:attacks:<x>:<y>` / `battle:{guid}:unit:<battleUnitId>:targets`) " +
                    $"are only evaluated during `{BattleActionPolicy.StateContenderRound}` (not in `{phase}`).");
                string routingHint = BattleRoutingHint(battle, view);
                if (!string.IsNullOrWhiteSpace(routingHint))sb.AppendLine(routingHint);
            }
            else if (turn == null || !turn.PlayerControlEnabled)
            {
                string contacts = BattleContacts(view, battle);
                if (!string.IsNullOrWhiteSpace(contacts))
                    sb.AppendLine(contacts);
                else
                    sb.AppendLine("Live tactical unit targets are currently unavailable for this seat.");
                string routingHint = BattleRoutingHint(battle, view);
                if (!string.IsNullOrWhiteSpace(routingHint))sb.AppendLine(routingHint);
            }
            return sb.ToString();
        }
        if (section == "")
            AppendTacticalExplainabilityLines(sb, battle, isAmbush, view, policy);
        if (leader && turn != null)
        {
            string siegeClarification = isSiegeNonTacticalPhase && matchedSiege != null
                ? (matchedSiege.SiegeDataStale
                    ? " (Native flags. " + FormatCurrentSiegeOptions(matchedSiege, view) + ")"
                    : " (see Siege control breakdown above)")
                : string.Empty;
            string retreat=phase==BattlePhase.StateConfirmation && TacticalGuard.Confirmation(battle,viewer)==true
                ? "hidden after your confirmation"
                : turn.CanRetreatNow==true && !BattleViewerProjection.RetreatVisible(battle,viewer)
                ? "unverified"
                : turn.CanRetreatNow==null && phase!=BattlePhase.StateConfirmation && phase!=BattlePhase.StateContenderRound
                ? $"not available in {phase} (retreat only in Confirmation before confirming or ContenderRound)"
                : BattleFlag(turn.CanRetreatNow);
            sb.AppendLine($"Phase eligibility: Retreat={retreat} Surrender={BattleFlag(turn.CanSurrenderNow)}{siegeClarification}");
        }
        if (turn?.OwnRetreatInProgress==true)sb.AppendLine("Your side is already withdrawing.");
        if (leader && turn?.CanRetreatNow==false && phase=="ContenderRound")
        {
            var reason=viewer==battle.AttackerEmpireIndex?battle.AttackerRetreatFailures:battle.DefenderRetreatFailures;
            if (!string.IsNullOrWhiteSpace(reason) && reason!="None")sb.AppendLine($"Your retreat restriction={reason}.");
        }
        if (turn is { CurrentTurn: >= 0 }) sb.AppendLine($"BattleTurn={turn.CurrentTurn}");
        if (turn?.HasAcknowledgedPhase is bool acknowledged)
            sb.AppendLine($"OwnPhaseAcknowledged={acknowledged}");
        if (!string.IsNullOrWhiteSpace(turn?.OwnGroupModifiers))
            sb.AppendLine($"OwnGroupModifiers={turn.OwnGroupModifiers}");
        if (phase == BattleActionPolicy.StateConfirmation && turn is { ConfirmationTimeLimitSeconds: >= 0 })
        {
            if (turn.ConfirmationTimeLimitSeconds == 0)
                sb.AppendLine("Confirmation clock disabled.");
            else
            {
                string elapsed = turn.ConfirmationElapsedSeconds >= 0 ? $"{turn.ConfirmationElapsedSeconds}s" : "unknown";
                string remaining = turn.ConfirmationElapsedSeconds >= 0
                    ? $"{Math.Max(0, turn.ConfirmationTimeLimitSeconds.Value - turn.ConfirmationElapsedSeconds.Value)}s" : "unknown";
                sb.AppendLine($"Confirmation clock at snapshot: elapsed={elapsed} limit={turn.ConfirmationTimeLimitSeconds}s remaining={remaining}");
            }
        }
        bool printedDeployment = false;
        if (phase == BattleActionPolicy.StateDeployment && turn?.ViewerDeploymentTiles is { Count: > 0 } tiles &&
            view.Meta.WorldWidth > 0)
        {
            int width = view.Meta.WorldWidth;
            sb.AppendLine("Own visible deployment area: " +
                string.Join(" ", tiles.Select(tile => $"({tile % width},{tile / width})")));
            printedDeployment = true;
        }
        if (!battle.IsFinished && turn?.ForceAIControl is bool forced)
            sb.AppendLine($"OwnForceAIControl={forced}");
        bool activeRound = !battle.IsFinished && phase == BattleActionPolicy.StateContenderRound;
        if (activeRound)
        {
            int playing = battle.EmpirePlayingIndex;
            string acting = playing == viewer ? "own" : playing < 0 ? "unknown" :
                playing == battle.AttackerEmpireIndex ? (leader ? "opponent" : "attacker") :
                playing == battle.DefenderEmpireIndex ? (leader ? "opponent" : "defender") : "unknown";
            sb.AppendLine($"ActingSide={acting}");
            if (turn is { DeployedUnitThisRound: >= 0 })
                sb.AppendLine($"OwnDeployedThisRound={turn.DeployedUnitThisRound}");
        }
        else if (phase is BattleActionPolicy.StateDeployment or BattleActionPolicy.StateDeploymentAcknowledge)
            sb.AppendLine($"OwnDeploymentReady={BattleFlag(turn?.DeploymentReady)}");
        else if (phase is BattleActionPolicy.StateUnstack or BattleActionPolicy.StateUnstackAcknowledge)
            sb.AppendLine($"OwnUnstackReady={BattleFlag(turn?.UnstackReady)}");
        else if (phase == BattleActionPolicy.StateConfirmation)
        {
            bool? confirmReady = TacticalGuard.Confirmation(battle, viewer);
            sb.AppendLine($"OwnConfirmationReady={BattleFlag(confirmReady)} OwnWantsInstantResolve={BattleFlag(turn?.WantsInstantResolve)}");
            if (turn?.ForceAIControl == true && confirmReady != true)
            {
                if (!confirmReady.HasValue)
                    sb.AppendLine("Note: OwnAIControl=True delegates Deployment/ContenderRound only; native BattleBrain does NOT auto-confirm Confirmation. Confirmation eligibility is unavailable; refresh the military panel before acting.");
                else
                {
                    var allowedConfirm = EvaluateLiveBattleDecision(battle, viewer, siegeCommandAvailable: true)
                        .AllowedBattleCommands.Where(a => a is "confirm" or "instant" or "retreat").ToList();
                    sb.AppendLine(allowedConfirm.Count > 0
                        ? $"Note: OwnAIControl=True delegates Deployment/ContenderRound only; native BattleBrain does NOT auto-confirm Confirmation. Currently allowed action(s): {string.Join(", ", allowedConfirm.Select(a => $"`{a}`"))}."
                        : "Note: OwnAIControl=True delegates Deployment/ContenderRound only; native BattleBrain does NOT auto-confirm Confirmation. No confirm/instant/retreat action is currently available; refresh the military panel before acting.");
                }
            }
        }
        if(section=="roster" && DeploymentMenu.Missing(view,battle) is {} unavailable)sb.AppendLine(unavailable);
        sb.AppendLine(BattleRoutingHint(battle, view));
        bool printedEdges = false;
        if (section != "roster")
        {
            var ownReinforcements = new List<(BattleReinforcementDto Row, HexTileCompleteState? ApproachTile)>();
            if (battle.Reinforcements != null)
            {
                var seenReinforcementIds = new HashSet<ulong>();
                foreach (var r in battle.Reinforcements)
                {
                    if (r == null || !r.OwnCandidate || r.EmpireIndex != viewer || !r.IsVisibleToViewer ||
                        !view.Military.OwnArmies.Any(a => a.ArmyGuid == r.ArmyGuid && a.OwnerEmpireIndex == viewer && a.TileIndex == r.TileIndex) ||
                        !seenReinforcementIds.Add(r.ArmyGuid)) continue;
                    var tile = r.DestinationTileIndex >= 0
                        ? view.Map.ExploredHexTiles.FirstOrDefault(h => h.TileIndex == r.DestinationTileIndex && h.VisibilityState == "LiveVisible")
                        : null;
                    ownReinforcements.Add((r, tile));
                }
            }
            if (turn?.OwnContenderVerified==true && !battle.IsFinished && battle.Reinforcements is { Count: > 0 })
            {
                string edgeGuide = "These perimeter edges lie inside the active battle arena (map_route may report them blocked)." +
                    (replyOnly ? "" : " Check range:<armyId>:<turns> before selecting move_reinforce with x, y and maxTurns; do not repeat move_reinforce to edges that return PlayerPathUnavailable. Admission is checked separately.");
                var edges=ReinforcementReadout.Edges(view,battle)?.ToArray();
                if (edges==null)
                {
                    sb.AppendLine(ownReinforcements.Count > 0
                        ? "No free reinforcement edge tiles currently open/reported; direct-join checks below:"
                        : "Reinforcement edge data unavailable.");
                }
                else if (edges.Length==0)
                {
                    sb.AppendLine(ownReinforcements.Count > 0
                        ? "No free reinforcement edge tiles currently open; direct-join checks below:"
                        : "No reinforcement edges visible to you.");
                }
                else if (section == "" && policy?.IsHighCapacity != true && edges.Length >= 12)
                {
                    sb.AppendLine($"Visible reinforcement edges: {edges.Length} tiles — inspect `view_panel(tab=\"military\", targetId=\"battle:{guid}:terrain\")` for full edge coordinates.");
                    sb.AppendLine(edgeGuide);
                    printedEdges = true;
                }
                else
                {
                    int width=view.Meta.WorldWidth;
                    sb.AppendLine("Visible reinforcement edges "+string.Join(" ",edges.Select(t=>$"({t%width},{t/width})")));
                    sb.AppendLine(edgeGuide);
                    printedEdges = true;
                }
                sb.AppendLine("OrderCheck(ValidateOrderJoinBattle) is the boolean direct order check; PositionCheck(RequestJoinBattleAvailability) reports current position status separately (they can disagree)." +
                    (replyOnly ? " Reinforcement orders are unavailable in this reply."
                               : " Use army_upkeep(op=reinforce, armyId=…, battleId="+guid+") without coordinates."));
            }
            var refusalGroups = new Dictionary<(string Source, string Reason), List<(BattleReinforcementDto Row, HexTileCompleteState? ApproachTile)>>();
            var refusalOrder = new List<(string Source, string Reason)>();
            foreach (var entry in ownReinforcements)
            {
                var r = entry.Row;
                if (r.CanJoinHere == false && entry.ApproachTile == null &&
                    BattleReinforcementDtoExtensions.PublicJoinRefusal(r.DirectJoinFailure))
                {
                    var key = ("Direct", r.DirectJoinFailure!.Names[0]);
                    if (!refusalGroups.TryGetValue(key, out var grp))
                    {
                        grp = new List<(BattleReinforcementDto, HexTileCompleteState?)>();
                        refusalGroups[key] = grp;
                        refusalOrder.Add(key);
                    }
                    grp.Add(entry);
                }
                else if (r.CanJoinHere == false && entry.ApproachTile == null && r.DirectJoinFailure == null &&
                         r.PositionJoinAllowed == false && BattleReinforcementDtoExtensions.PublicJoinRefusal(r.PositionJoinFailure))
                {
                    var key = ("Position", r.PositionJoinFailure!.Names[0]);
                    if (!refusalGroups.TryGetValue(key, out var grp))
                    {
                        grp = new List<(BattleReinforcementDto, HexTileCompleteState?)>();
                        refusalGroups[key] = grp;
                        refusalOrder.Add(key);
                    }
                    grp.Add(entry);
                }
                else
                {
                    // CanJoinHere == true with PositionJoinAllowed == false falls through so ThreeLevelStatus emits the mismatch warning.
                    AppendReinforcementRow(sb, r, entry.ApproachTile);
                }
            }
            foreach (var key in refusalOrder)
            {
                var grp = refusalGroups[key];
                if (grp.Count < 5)
                {
                    foreach (var entry in grp)
                        AppendReinforcementRow(sb, entry.Row, entry.ApproachTile);
                    continue;
                }
                int maxShownIds = policy?.IsHighCapacity == true ? int.MaxValue : LegacyMaxShownRefusalIds;
                string idList = string.Join(", ", grp.Take(maxShownIds).Select(e => e.Row.ArmyGuid.ToString(CultureInfo.InvariantCulture)));
                string more = grp.Count > maxShownIds ? $", ... (+{grp.Count - maxShownIds} more)" : string.Empty;
                string label = key.Source == "Position"
                    ? $"- {grp.Count} armies blocked on PositionCheck (`{key.Reason}`; OrderCheck=False): [{idList}{more}]"
                    : $"- {grp.Count} armies cannot direct-join (`{key.Reason}`): [{idList}{more}]";
                sb.AppendLine(label);
            }
        }
        if (turn == null || !ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 16))
            sb.AppendLine("Unit status is read-only. The bridge accepts battle-level commands only.");
        else if (section != "roster")
        {
            bool collapseTerrain = section == "" && policy?.IsHighCapacity != true &&
                ((turn.VisibleArenaTiles != null && turn.VisibleArenaTiles.Count >= 12) ||
                 (turn.VisibleReinforcementEdges != null && turn.VisibleReinforcementEdges.Count >= 12));
            AppendBattlefield(sb, view, battle, printedDeployment, printedEdges, includeTerrainGrid: !collapseTerrain, replyOnly: replyOnly);
        }
        if (report is not { Available: true } || report.Units == null)
            return sb.AppendLine("Own unit report unavailable.").ToString();

        if (report.Warnings?.Contains(BattleReportReadings.PartialRoster)==true)
            sb.AppendLine(BattleReportReadings.PartialRoster);
        if (report.WaitingForThirdPartyReinforcement==true)
            sb.AppendLine("Waiting for third-party reinforcement.");
        bool any = false;
        foreach (var unit in report.Units)
        {
            if (unit == null || !unit.IsVisibleToViewer || unit.EmpireIndex != viewer) continue;
            any = true;
            string? name = OfficialEnglishLocalization.ResolveOfficialTitle(unit.DefinitionName, unit.LocalizedName);
            sb.Append("- Own ").Append(string.IsNullOrWhiteSpace(name) ? "Unit" : name);
            if (unit.BattleUnitGuid != 0) sb.Append($" battleUnitId={unit.BattleUnitGuid}");
            if (unit.UnitGuid != 0) sb.Append($" strategicUnitId={unit.UnitGuid}");
            if (unit.ArmyGuid != 0)
            {
                bool inOwnArmies = view.Military?.OwnArmies?.Any(a => a != null && a.OwnerEmpireIndex == viewer && a.ArmyGuid == unit.ArmyGuid) == true;
                sb.Append(inOwnArmies
                    ? $" armyId={unit.ArmyGuid}"
                    : $" armyId={unit.ArmyGuid} (city militia/garrison virtual battle army — not in strategic OwnArmies)");
            }
            if (unit.TileIndex >= 0 && unit.Column >= 0 && unit.Row >= 0)
                sb.Append(unit.IsUndeployed?$" entry ({unit.Column},{unit.Row})":$" @ ({unit.Column},{unit.Row})");
            if (!string.IsNullOrWhiteSpace(unit.BattleUnitState)) sb.Append($" State={unit.BattleUnitState}");
            if (unit.DefinitionName is {Length:>0 and <=100} def &&
                def.All(c=>c=='_' || char.IsAsciiLetterOrDigit(c)))sb.Append($" DefinitionName={def}");
            if (unit.HealthRatio is >= 0 and <= 1)
                sb.Append(FormattableString.Invariant($" HP={unit.HealthRatio * 100:0.#}%"));
            if (unit.HealthMax>=0 && !V065RenderFacts.IsEngineSentinel(unit.HealthMax))
                sb.Append($" MaxHP={BattleValue(unit.HealthMax)}");
            bool willPrintDetailedRoundBlock = activeRound && !unit.IsDead && !unit.IsUndeployed && unit.ViewerTurn != null && turn != null;
            AppendBattleUnitClassAndRangeTag(sb, unit, view, viewer, showInlineRange: !willPrintDetailedRoundBlock);
            if (unit.IsDead) sb.Append(" DEAD");
            if (unit.IsUndeployed) sb.Append(" Undeployed");
            if (unit.IsFortified==true) sb.Append(" Fortified");
            if (activeRound && !unit.IsDead && !unit.IsUndeployed)
            {
                if (unit.ViewerTurn is { } detail && turn != null)
                {
                    sb.Append($" TurnFinished={BattleFlag(detail.IsTurnFinished)} DeployedAndIdle={BattleFlag(detail.IsDeployedAndIdle)}");
                    sb.Append($" Immobile={BattleFlag(detail.IsImmobile)}");
                    sb.Append($" MovementRatio={BattleValue(detail.MovementRatio)} CanMove={BattleFlag(unit.CanMove)} CanAttack={BattleFlag(unit.CanAttack)}");
                    if (detail.LandSpeed is int ls && ls >= 0) sb.Append($" LandSpeed={ls.ToString(CultureInfo.InvariantCulture)}");
                    if (detail.NavalSpeed is int ns && ns >= 0) sb.Append($" NavalSpeed={ns.ToString(CultureInfo.InvariantCulture)}");
                    sb.Append($" AttackRange={BattleValue(detail.AttackRange)} VisionRange={BattleValue(detail.VisionRange)}");
                    sb.Append($" Strength={ViewerUnitFacts.Measure(unit.CombatStrengthExact,unit.CombatStrength)} BaseStrength={ViewerUnitFacts.Measure(detail.BaseStrengthExact,detail.BaseStrength)}");
                    sb.Append($" Resistance={BattleValue(detail.DamageResistance,signed:true)} Veterancy={BattleValue(detail.VeterancyLevel)}");
                    sb.Append($" IgnoreLineOfSight={BattleFlag(detail.IgnoreLineOfSight)} Breach={BattleFlag(detail.IsBreachUnit)}");
                    if (detail.CannotAttackUnits.HasValue)sb.Append($" CannotAttackUnits={detail.CannotAttackUnits}");
                    if (detail.OwnRoundActions is { Names: not null } mask)
                        sb.Append(mask.Names.Length == 0
                            ? $" OwnRoundActions=none ({(string.IsNullOrWhiteSpace(mask.MaskHex) ? "0x0" : mask.MaskHex)})"
                            : $" OwnRoundActions={mask.MaskHex} [{string.Join(", ", mask.Names)}]");
                }
                else sb.Append(" TurnStatus=unknown");
            }
            else if (!unit.IsDead && unit.ViewerTurn is { } speedDetail)
            {
                if (speedDetail.LandSpeed is int ls && ls >= 0) sb.Append($" LandSpeed={ls.ToString(CultureInfo.InvariantCulture)}");
                if (speedDetail.NavalSpeed is int ns && ns >= 0) sb.Append($" NavalSpeed={ns.ToString(CultureInfo.InvariantCulture)}");
            }
            sb.AppendLine();
        }
        if (!any) sb.AppendLine("No own unit rows in this report.");
        return sb.ToString();
    }

    private static void AppendBesiegedCityBattleHeader(StringBuilder sb, SiegeSummaryDto siege, EmpireCompleteHumanView view)
    {
        var identity = new List<string>(5);
        string coordTag = siege.Column >= 0 && siege.Row >= 0 ? $" @ ({siege.Column},{siege.Row})" : string.Empty;
        if (siege.SettlementGuid != 0UL)
            identity.Add($"Settlement=`{MapIdentity.Name(siege.SettlementName)}` (cityId={siege.SettlementGuid}){coordTag}");
        else
            identity.Add($"Settlement=unknown (cityId unavailable){coordTag}");

        identity.Add($"Owner={FormatActor(view, siege.DefenderEmpireIndex)}");
        if (siege.OriginalOwnerEmpireIndex >= 0)
            identity.Add($"OriginalOwner={FormatActor(view, siege.OriginalOwnerEmpireIndex)}");

        string fortImpTag = V065RenderFacts.FormatSiegeFortificationNameTag(siege);
        if (fortImpTag.Length > 0)
            identity.Add(fortImpTag);

        string wallHp = siege.SettlementFortificationExact.HasValue ||
                        (siege.SettlementFortification is float sf && float.IsFinite(sf) && sf >= 0f)
            ? ViewerUnitFacts.Measure(siege.SettlementFortificationExact, siege.SettlementFortification)
            : "unknown";
        identity.Add($"WallHP=`{wallHp}`");
        sb.AppendLine($"Besieged City: {string.Join(" | ", identity)}");

        var siegeFacts = new List<string>(6);
        if (siege.SiegeWorksMax >= 0f || siege.SiegeWorksStock >= 0f || !V065RenderFacts.IsEngineSentinel(siege.SiegeWorksNet))
        {
            if (siege.SiegeWorksStock == 0f && siege.SiegeWorksMax == 0f)
            {
                if (V065RenderFacts.HasSiegeEngineObsoletedFlag(siege))
                {
                    siegeFacts.Add(V065RenderFacts.FormatZeroSiegeWorksTag(siege, participant: true));
                }
                else
                {
                    string netNote = V065RenderFacts.IsEngineSentinel(siege.SiegeWorksNet)
                        ? string.Empty
                        : $"; net `{V065RenderFacts.FormatEngineNumber(siege.SiegeWorksNet, "+0.#;-0.#;0")}/t`";
                    siegeFacts.Add($"SiegeWorks=`0` (no siege engine cost target yet{netNote})");
                }
            }
            else
            {
                string stock = siege.SiegeWorksStock >= 0f ? V065RenderFacts.FormatEngineNumber(siege.SiegeWorksStock, "0.#") : "unknown";
                string max = siege.SiegeWorksMax >= 0f ? V065RenderFacts.FormatEngineNumber(siege.SiegeWorksMax, "0.#") : "unknown";
                string net = V065RenderFacts.IsEngineSentinel(siege.SiegeWorksNet)
                    ? string.Empty
                    : $" (net `{V065RenderFacts.FormatEngineNumber(siege.SiegeWorksNet, "+0.#;-0.#;0")}/t`)";
                siegeFacts.Add($"SiegeWorks=`{stock}/{max}`{net}");
            }
        }
        string enginesTag = V065RenderFacts.FormatSiegeEnginesTag(siege);
        if (enginesTag.Length > 0)
        {
            string clarifiedEngines = enginesTag.StartsWith("BuiltSiegeEngines=", StringComparison.Ordinal)
                ? enginesTag + " (from SiegeWorks; separate from army artillery units)"
                : enginesTag.StartsWith("SiegeEngines=", StringComparison.Ordinal)
                    ? "Built" + enginesTag + " (from SiegeWorks; separate from army artillery units)"
                    : enginesTag;
            siegeFacts.Add(clarifiedEngines);
        }

        string militiaTag = V065RenderFacts.FormatSiegeMilitiaTag(siege);
        if (militiaTag.Length > 0)
            siegeFacts.Add(militiaTag);

        string fatigueTag = V065RenderFacts.FormatSiegeFatigueTag(siege);
        if (fatigueTag.Length > 0)
            siegeFacts.Add(fatigueTag);

        if (siege.DefendingArmyGuids is { Count: > 0 })
            siegeFacts.Add($"GarrisonArmies=[{string.Join(",", siege.DefendingArmyGuids)}]");
        if (siege.BesiegersCombatStrength >= 0f || siege.DefendersCombatStrength >= 0f)
        {
            string bStr = siege.BesiegersCombatStrength >= 0f
                ? ViewerUnitFacts.Measure(siege.BesiegersCombatStrengthExact, siege.BesiegersCombatStrength)
                : "unknown";
            string dStr = siege.DefendersCombatStrength >= 0f
                ? ViewerUnitFacts.Measure(siege.DefendersCombatStrengthExact, siege.DefendersCombatStrength)
                : "unknown";
            siegeFacts.Add($"Strength: Besiegers=`{bStr}` vs Defenders=`{dStr}`");
        }
        string provTag = V065RenderFacts.FormatSiegeProvenanceTag(siege);
        if (siege.SiegeDataStale && provTag.Length > 0)
            siegeFacts.Add(provTag);

        if (siegeFacts.Count > 0)
            sb.AppendLine($"Siege Status: {string.Join(" | ", siegeFacts)}");
    }

    private static void AppendBattleUnitClassAndRangeTag(
        StringBuilder sb,
        BattleReportUnitDto unit,
        EmpireCompleteHumanView view,
        int viewer,
        bool showInlineRange)
    {
        if (!string.IsNullOrWhiteSpace(unit.UnitClassName))
        {
            string rawClass = unit.UnitClassName.Trim();
            string cleanClass = rawClass.StartsWith("UnitClass_", StringComparison.OrdinalIgnoreCase) && rawClass.Length > "UnitClass_".Length
                ? rawClass["UnitClass_".Length..]
                : rawClass;
            if (cleanClass.Length > 0)
                sb.Append($" Class={cleanClass}");
        }

        string domainFlagsTag = FormatOptionalUnitDomainTags(unit);
        if (domainFlagsTag.Length > 0)
            sb.Append(domainFlagsTag);

        if (!showInlineRange)
            return;

        // IsRangedUnit can also mean water or an ability. Only the viewer's
        // battle reading establishes a numeric range and tactical fire mode.
        static bool Range(float? n)=>n is >=0f && !V065RenderFacts.IsEngineSentinel(n);
        if (unit.ViewerTurn?.AttackRange is float range && Range(range))
        {
            sb.Append($" Range={BattleValue(range)}");
            if (unit.ViewerTurn.IgnoreLineOfSight == true)
                sb.Append(" IndirectFire");
            else if (range > 1f && unit.ViewerTurn.IgnoreLineOfSight == false)
                sb.Append(" DirectFire");
        }
        else if (Version.TryParse(view.Meta.BridgeVersion,out var version) && version < new Version(0,6,20))
        {
            // Preserve pre-0.6.20 panel syntax on historical views only.
            if (unit.IsRangedUnit==true) sb.Append(unit.AtSea == true ? " Range>1/Sea" : " Range>1");
        }
        else
        {
            sb.Append(" Range=unknown");
            if (unit.IsRangedUnit==true) sb.Append(" IsRangedUnit=True");
            if (viewer==view.Meta.EmpireIndex && unit.ArmyGuid!=0 && !string.IsNullOrWhiteSpace(unit.DefinitionName) &&
                ViewerUnitFacts.TryLocate(view,unit.UnitGuid,out var army,out var member) &&
                army.ArmyGuid==unit.ArmyGuid && army.OwnCondition?.OwnRosterVerified==true &&
                army.UnitsTotalCount==army.Units.Count && member.DefinitionName==unit.DefinitionName &&
                view.Military.OwnArmies.Count(a=>a?.ArmyGuid==unit.ArmyGuid)==1 && Range(member.AttackRange))
                sb.Append($" RosterRange={BattleValue(member.AttackRange)}");
        }

        if (unit.ViewerTurn?.IsBreachUnit == true)
            sb.Append(" Breach");
    }

    private static void AppendReinforcementRow(StringBuilder sb, BattleReinforcementDto r, HexTileCompleteState? tile)
    {
        sb.Append($"- Reinforcement armyId={r.ArmyGuid} {ReinforcementReadout.Direct(r)} | {ReinforcementReadout.ThreeLevelStatus(r)}");
        if (tile != null)
            sb.Append($" Approach=({tile.Column},{tile.Row}) JoinAtPosition={BattleFlag(r.CanJoinAtDestination)} (path checked separately)");
        sb.AppendLine();
    }

    public static string FormatSevereDisadvantageTailNote(decimal? atkMinusDef)
    {
        if (!atkMinusDef.HasValue || atkMinusDef.Value >= -4m)
            return string.Empty;
        decimal diff = atkMinusDef.Value;
        decimal steps = Math.Ceiling(diff / 10m);
        string diffText = diff.ToString("0.######", CultureInfo.InvariantCulture);
        if (steps < 0m)
        {
            decimal maxDmg = Math.Max(25m + steps * 5m, 5m);
            return $"Severe disadvantage tail (atk-def={diffText}, steps={steps.ToString("0", CultureInfo.InvariantCulture)}): Min=0, Max=Max(25 + ceil((atk-def)/10)*5, 5) = {maxDmg.ToString("0", CultureInfo.InvariantCulture)}.";
        }
        return $"Disadvantage tail threshold (atk-def={diffText}): clamped at -4 floor (5-25) until ceil((atk-def)/10) < 0 (at <= -10: Min=0, Max=Max(25 + ceil((atk-def)/10)*5, 5)).";
    }

    public static string? ReadOptionalBattleArenaConfigKind(BattleCompleteState? battle)
    {
        if (battle == null || string.IsNullOrWhiteSpace(battle.BattleArenaConfigKind))
            return null;
        string cleaned = CleanBattleHintToken(battle.BattleArenaConfigKind);
        return cleaned.Length > 0 ? cleaned : null;
    }

    private static string FormatOptionalUnitDomainTags(BattleReportUnitDto? unit)
    {
        if (unit == null || (!unit.IsEmbarked.HasValue && !unit.IsLandUnit.HasValue))
            return string.Empty;
        var sb = new StringBuilder(32);
        if (unit.IsEmbarked.HasValue)
            sb.Append(unit.IsEmbarked.Value ? " Embarked" : " NotEmbarked");
        if (unit.IsLandUnit.HasValue)
            sb.Append(unit.IsLandUnit.Value ? " Land" : " NonLand");
        return sb.ToString();
    }

    public static string FormatOptionalBattleTileTerrainHints(BattleCompleteState? battle) =>
        FormatOptionalBattleTileTerrainHints(battle, view: null, policy: null);

    public static string FormatOptionalBattleTileTerrainHints(BattleCompleteState? battle, EmpireCompleteHumanView? view) =>
        FormatOptionalBattleTileTerrainHints(battle, view, policy: null);

    public static string FormatOptionalBattleTileTerrainHints(BattleCompleteState? battle, EmpireCompleteHumanView? view, PromptBudgetPolicy? policy)
    {
        if (battle?.VisibleTileTerrainTags is not { Count: > 0 } entries)
            return string.Empty;

        Dictionary<int, (int Col, int Row)>? hexCoords = null;
        if (view?.Map?.ExploredHexTiles is { Count: > 0 } mapTiles)
        {
            hexCoords = new Dictionary<int, (int Col, int Row)>();
            foreach (var h in mapTiles)
            {
                if (h != null && h.TileIndex >= 0 && h.Column >= 0 && h.Row >= 0 && !hexCoords.ContainsKey(h.TileIndex))
                    hexCoords[h.TileIndex] = (h.Column, h.Row);
            }
        }
        int worldWidth = view?.Meta != null && view.Meta.WorldWidth > 0 ? view.Meta.WorldWidth : 0;
        long worldSize = worldWidth > 0 && view?.Meta != null && view.Meta.WorldHeight > 0
            ? (long)worldWidth * view.Meta.WorldHeight
            : 0L;
        string FormatTileCoordSuffix(int tileIdx)
        {
            if (view == null || tileIdx < 0) return string.Empty;
            if (hexCoords != null && hexCoords.TryGetValue(tileIdx, out var xy))
                return $" ({xy.Col.ToString(CultureInfo.InvariantCulture)},{xy.Row.ToString(CultureInfo.InvariantCulture)})";
            if (worldSize > 0L && tileIdx < worldSize)
                return $" ({(tileIdx % worldWidth).ToString(CultureInfo.InvariantCulture)},{(tileIdx / worldWidth).ToString(CultureInfo.InvariantCulture)})";
            return string.Empty;
        }

        int maxSpecialTiles = policy?.IsHighCapacity == true ? int.MaxValue : LegacyMaxSpecialTerrainTiles;
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var specialTiles = new List<string>();
        int taggedTiles = 0;
        int totalTagCount = 0;
        int overflow = 0;

        foreach (var entry in entries)
        {
            if (entry == null || entry.TileIndex < 0 || entry.Tags is not { Count: > 0 })
                continue;

            var cleanTags = new List<string>(entry.Tags.Count);
            foreach (string? rawTag in entry.Tags)
            {
                string tag = CleanBattleHintToken(rawTag);
                if (tag.Length == 0) continue;
                cleanTags.Add(tag);
                totalTagCount++;
                counts[tag] = counts.TryGetValue(tag, out int existing) ? existing + 1 : 1;
            }
            if (cleanTags.Count == 0)
                continue;

            taggedTiles++;
            if (cleanTags.Count > 1 || !string.Equals(cleanTags[0], "Regular", StringComparison.Ordinal))
            {
                if (specialTiles.Count < maxSpecialTiles)
                    specialTiles.Add($"tile={entry.TileIndex.ToString(CultureInfo.InvariantCulture)}{FormatTileCoordSuffix(entry.TileIndex)}:{string.Join("+", cleanTags)}");
                else
                    overflow++;
            }
        }

        if (taggedTiles == 0)
            return string.Empty;

        var annotations = new List<string>(3);
        if (battle.ViewerTurn?.VisibleArenaTiles is { Count: > 0 } arenaTiles && arenaTiles.Count > taggedTiles)
            annotations.Add($"{taggedTiles.ToString(CultureInfo.InvariantCulture)}/{arenaTiles.Count.ToString(CultureInfo.InvariantCulture)} arena tiles; unshown filtered by live sight or untagged");
        if (totalTagCount > taggedTiles)
            annotations.Add($"{totalTagCount.ToString(CultureInfo.InvariantCulture)} overlapping bitmask flags across {taggedTiles.ToString(CultureInfo.InvariantCulture)} tiles");
        else
            annotations.Add("bitmask flags may overlap across tiles");
        if (counts.ContainsKey("Regular"))
            annotations.Add("Regular=plain/open bit 1");

        string meta = string.Join("; ", annotations);
        string summary = string.Join(", ", counts.Select(kv => $"{kv.Key}={kv.Value.ToString(CultureInfo.InvariantCulture)}"));
        if (specialTiles.Count == 0)
            return $"Arena terrain hints: {taggedTiles.ToString(CultureInfo.InvariantCulture)} visible tiles tagged [{meta}] ({summary}).";

        string suffix = overflow > 0 ? $" (+{overflow.ToString(CultureInfo.InvariantCulture)} more)" : string.Empty;
        return $"Arena terrain hints: {taggedTiles.ToString(CultureInfo.InvariantCulture)} visible tiles tagged [{meta}] ({summary}); {string.Join("; ", specialTiles)}{suffix}";
    }

    private static string CleanBattleHintToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;
        var sb = new StringBuilder(raw.Length);
        bool prevSpace = false;
        foreach (char c in raw)
        {
            if (c is '\r' or '\n' or '\t')
            {
                if (!prevSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
                continue;
            }
            if (char.IsControl(c)) continue;
            sb.Append(c);
            prevSpace = c == ' ';
        }
        return sb.ToString().Trim();
    }

    public static string FormatBattleRoundCapNote(BattleCompleteState? battle, bool? isAmbushOverride = null)
    {
        bool? isAmbush = isAmbushOverride ?? battle?.IsAmbush ?? battle?.Report?.IsAmbush;
        string? arenaKind = ReadOptionalBattleArenaConfigKind(battle);
        string maxPart = battle?.MaximumRoundCount is int mr && mr > 0
            ? $", max={mr.ToString(CultureInfo.InvariantCulture)}"
            : string.Empty;
        if (isAmbush == true)
            return $"Round-cap mode: Ambush=3{maxPart} (overrides arena size formula).";
        if (!string.IsNullOrEmpty(arenaKind))
            return $"Round-cap mode: {arenaKind}{maxPart} = config.GetValueFor(Max(2, unitCount)) * 3 (non-Ambush arena kind; Ambush=3 overrides; do not assume GetValueFor(x)==x).";
        return $"Round-cap rule{maxPart}: Ambush=3; Ground/NavalLowRange/NavalHighRange = config.GetValueFor(Max(2, unitCount)) * 3 (do not assume GetValueFor(x)==x).";
    }

    public static string FormatBattleTacticalRulesSummary(BattleCompleteState? battle, bool? isAmbushOverride = null)
    {
        var sb = new StringBuilder(512);
        AppendTacticalExplainabilityLines(sb, battle, isAmbushOverride);
        return sb.ToString().TrimEnd();
    }

    private static void AppendTacticalExplainabilityLines(StringBuilder sb, BattleCompleteState? battle, bool? isAmbushOverride, EmpireCompleteHumanView? view = null, PromptBudgetPolicy? policy = null)
    {
        sb.AppendLine(FormatBattleRoundCapNote(battle, isAmbushOverride));
        string terrainHints = FormatOptionalBattleTileTerrainHints(battle, view, policy);
        if (terrainHints.Length > 0)
            sb.AppendLine(terrainHints);
        sb.AppendLine("Combat rules: simultaneous damage-before-death (SetIsInvincible; both sides resolve before death removes units); severe disadvantage tail (atk-def < -4): Min=0, Max=Max(25 + ceil((atk-def)/10)*5, 5).");
        sb.AppendLine("Retaliation & vision: ranged retaliation requires (1) ranged unit, (2) SpawnType==Maritime(1) or IsEmbarked on both sides (Ship x Ship/Embarked = true, Embarked x Embarked = true, Land x Land = false, Ship x Land = false, Embarked x Land = false), (3) detected & alive, (4) zero attack/ranged failure flags; backstab = axial opposite-side step 2 + elevation check; Stealth (27) enemies use battle DetectionMap (not VisibilityMap).");
        if (battle?.IsNavalBattle == true || battle?.IsWaterBattle == true)
            sb.AppendLine("Naval/embarked retaliation: SpawnType==Maritime(1) or IsEmbarked required on both sides (Ship x Ship = true, Ship x Embarked = true, Embarked x Embarked = true; Land x Land = false, Ship x Land = false, Embarked x Land = false).");
    }

    private static string FormatBattleExact(decimal? value) =>
        value.HasValue ? value.Value.ToString("0.######", CultureInfo.InvariantCulture) : "unknown";

    private static string BattleFlag(bool? value) => value?.ToString() ?? "unknown";

    private static string BattleValue(float? value,bool signed=false) =>
        value is float n && float.IsFinite(n) && (signed || n>=0)
            ? n.ToString("0.##########", CultureInfo.InvariantCulture) : "unknown";

    // SR-20r2 (SR20-C FB#3): surface strictly already LiveVisible, non-stealthed foreign armies
    // matching the battle cell or unique ViewerBattleSlot without inventing Attacker/Defender roles.
    private static string FormatVisibleBattleArmiesWithoutRoles(EmpireCompleteHumanView view, BattleCompleteState battle, int viewer)
    {
        if (view.Military?.VisibleForeignArmies == null || battle == null)
            return "Battle side/leader identities are withheld by FoW.";
        bool battleCellVisible = battle.BattleTileIndex >= 0 &&
            FieldIdentity.Visible(view, battle.BattleTileIndex) is { } bh &&
            bh.Column == battle.BattleColumn && bh.Row == battle.BattleRow;
        bool uniqueSlot = battle.ViewerBattleSlot >= 0 &&
            view.Military.ActiveBattles.Count(x => x != null && !x.IsFinished && x.ViewerBattleSlot == battle.ViewerBattleSlot) == 1;
        var seen = new HashSet<ulong>();
        var items = new List<string>();
        foreach (var a in view.Military.VisibleForeignArmies
            .Where(x => x != null && x.ArmyGuid != 0 && x.IsInvisible != true && x.OwnerEmpireIndex >= 0 && x.OwnerEmpireIndex != viewer)
            .OrderBy(x => x.OwnerEmpireIndex).ThenBy(x => x.ArmyGuid))
        {
            if (FieldIdentity.Visible(view, a.TileIndex) is not { } ah || ah.Column != a.Column || ah.Row != a.Row)
                continue;
            bool matchCell = battleCellVisible && a.TileIndex == battle.BattleTileIndex;
            bool matchSlot = uniqueSlot && !a.NativeBattleIndex.HasValue && a.ViewerBattleSlot == battle.ViewerBattleSlot;
            if ((!matchCell && !matchSlot) || !seen.Add(a.ArmyGuid))
                continue;
            items.Add($"E{a.OwnerEmpireIndex} armyId={a.ArmyGuid} @({a.Column},{a.Row})");
        }
        return items.Count > 0
            ? $"Visible foreign armies linked to this cell/slot (attacker/defender roles withheld by FoW): {string.Join("; ", items)}."
            : "Battle side/leader identities are withheld by FoW (no LiveVisible foreign armies linked to this slot).";
    }
}
