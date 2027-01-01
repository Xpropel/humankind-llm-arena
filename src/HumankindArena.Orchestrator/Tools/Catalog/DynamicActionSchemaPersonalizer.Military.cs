using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static partial class DynamicActionSchemaPersonalizer
{
    internal static readonly string[] CanonicalArmyUpkeepOps =
    {
        "heal", "upgrade", "ransack", "disband", "cancel_move", "cancel_annexation", "cut_forest",
        "awake_state", "continue_routes", "settler_found", "airlift", "artillery_strike",
        "reinforce", "move_reinforce", "move_settler_found", "move_cut_forest"
    };

    internal static readonly string[] CanonicalAwakeStates =
    {
        "Awake", "SkipOneTurn", "Sleep", "SleepUntilHealed"
    };

    internal static readonly string[] CanonicalBattleActions =
    {
        "instant", "confirm", "ai", "auto_deploy", "surrender", "retreat", "ack",
        "move_unit", "swap_units", "attack_unit", "move_attack", "attack_district",
        "move_attack_district", "deploy_reserve", "reorder_reserve", "end_unit",
        "end_deployment", "end_round"
    };

    internal static readonly string[] CanonicalSiegeActions =
    {
        "continue", "assault", "sortie", "abandon", "surrender"
    };

    internal static readonly string[] CanonicalAirOps =
    {
        "fly_to", "air_strike", "patrol", "merge", "split", "disband", "missile_strike", "nuclear_strike"
    };

    internal static readonly string[] CanonicalAgentOps =
    {
        "watch_city", "manipulate_city", "disrupt_district", "exploit_district",
        "steal_trade", "track_army", "disorganize_army", "decoy"
    };

    internal static readonly string[] CanonicalAttackModes =
    {
        "direct", "move"
    };

    internal static readonly string[] CanonicalArmyTransferOps =
    {
        "split", "merge"
    };

    private static readonly HashSet<string> ForbiddenInternalBattleActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "end_unstack", "stop_waiting_third_party", "swap_deploying_unit"
    };

    private const string LiveMarker = " Live now:";

    /// <summary>
    /// Enriches a cloned OpenAI tool <c>parameters</c> schema object for military tools from the live
    /// seat-scoped <see cref="EmpireCompleteHumanView"/>. Never mutates shared <see cref="TurnToolCatalog.AllSpecs"/>,
    /// never exposes foreign-owned entities or unseen tiles, and never weakens manual-battle constraints.
    /// </summary>
    internal static void EnrichMilitarySchema(string toolName, JsonObject parameters, EmpireCompleteHumanView view)
        => EnrichMilitarySchema(toolName, parameters, view, requireManualBattles: false, replyOnly: false);

    /// <summary>
    /// Enriches a cloned OpenAI tool <c>parameters</c> schema object with optional explicit manual-battle
    /// and same-turn wake-up reply constraints.
    /// </summary>
    internal static void EnrichMilitarySchema(
        string toolName,
        JsonObject parameters,
        EmpireCompleteHumanView view,
        bool requireManualBattles,
        bool replyOnly)
    {
        if (string.IsNullOrWhiteSpace(toolName) || parameters == null || view?.Meta == null || view.Military == null)
            return;
        if (!parameters.TryGetPropertyValue("properties", out JsonNode? propsNode) || propsNode is not JsonObject props)
            return;
        if (view.Meta.EmpireIndex < 0)
            return;

        switch (toolName.Trim().ToLowerInvariant())
        {
            case "army_cursor_preview":
            case "army_cursor_order":
                EnrichArmyCursor(props, view);
                break;
            case "army_upkeep":
                EnrichArmyUpkeep(props, view);
                break;
            case "air_command":
                EnrichAirCommand(props, view);
                break;
            case "agent_action":
                EnrichAgentAction(props, view);
                break;
            case "battle_command":
                EnrichBattleCommand(props, view, requireManualBattles, replyOnly);
                break;
            case "siege_command":
                EnrichSiegeCommand(props, view);
                break;
            case "attack":
                EnrichAttack(props, view, requireManualBattles);
                break;
            case "army_transfer":
                EnrichArmyTransfer(props, view);
                break;
        }
    }

    private static void EnrichArmyCursor(JsonObject props, EmpireCompleteHumanView view)
    {
        if (props["cursor"] is not JsonObject cursorProp)
            return;

        var ownArmies = (view.Military.OwnArmies ?? new List<ArmyCompleteState>())
            .Where(a => a != null && a.OwnerEmpireIndex == view.Meta.EmpireIndex && a.ArmyGuid != 0)
            .Select(a => FormationRoster.Select(view, false, a.ArmyGuid))
            .Where(f => f != null)
            .ToList();

        var liveCursors = new List<string>();
        if (ownArmies.Count > 0)
        {
            if (ownArmies.Any(a => a!.Units.Length >= 2))
                liveCursors.Add("Move");
            if (ownArmies.Count >= 2)
                liveCursors.Add("Transfer");
            bool expansionActive = view.Diplomacy?.ExpansionActive != false;
            foreach (string choice in ArmyCursorCommands.Choices)
            {
                if (choice is "Move" or "Transfer")
                    continue;
                if (!expansionActive && choice is "WatchCity" or "ManipulateCity" or "DisruptDistrict" or "ExploitDistrict")
                    continue;
                liveCursors.Add(choice);
            }
        }

        cursorProp.Remove("enum");
        ApplyLiveExamples(cursorProp, liveCursors);
    }

    private static void EnrichArmyUpkeep(JsonObject props, EmpireCompleteHumanView view)
    {
        int me = view.Meta.EmpireIndex;
        var ownArmies = (view.Military.OwnArmies ?? new List<ArmyCompleteState>())
            .Where(a => a != null && a.OwnerEmpireIndex == me && a.ArmyGuid != 0)
            .ToList();
        var ownSquadrons = (view.Military.OwnSquadrons ?? new List<SquadronCompleteState>())
            .Where(s => s != null && s.OwnerEmpireIndex == me && s.SquadronGuid != 0 && s.OwnRosterVerified == true)
            .ToList();

        var liveOps = new List<string>();
        bool anyUnlocked = ownArmies.Any(a => a.IsLocked == false);
        bool anyHeal = ownArmies.Any(a =>
                a.CanHealNow == true ||
                (a.Units != null && a.Units.Any(u => u != null && u.UnitGuid > 0 && u.CanHealNow == true && u.HealthRatio is > 0f and < 1f))) ||
            ownSquadrons.Any(s =>
                s.Units != null && s.Units.Any(u => u != null && u.UnitGuid > 0 && u.CanHealNow == true && u.HealthRatio is > 0f and < 1f));
        bool anyUpgrade = ownArmies.Any(a =>
                a.CanUpgradeAnyNow == true ||
                (a.Units != null && a.Units.Any(u => u != null && u.UnitGuid > 0 && u.CanUpgradeNow == true && !string.IsNullOrWhiteSpace(u.UpgradeDefinitionName)))) ||
            ownSquadrons.Any(s =>
                s.Units != null && s.Units.Any(u => u != null && u.UnitGuid > 0 && u.CanUpgradeNow == true && !string.IsNullOrWhiteSpace(u.UpgradeDefinitionName)));
        bool anyRansack = anyUnlocked ||
            (view.Military.ActiveRansacks != null && view.Military.ActiveRansacks.Any(r => r != null && r.ArmyEmpireIndex == me));
        bool anyDisband = ownArmies.Any(a =>
            a.OwnCondition?.IsLockedByBattle != true &&
            a.Units != null && a.Units.Any(u => u != null && u.UnitGuid > 0));
        bool anyCancelMove = ownArmies.Any(a => a.OwnCondition?.HasGoToAction == true || a.GoToDestinationTileIndex >= 0);
        bool anyCancelAnnex = ownArmies.Any(a => a.State == "StealingTerritory" && a.TileIndex >= 0);
        var awakeEligible = ownArmies
            .Where(a => a.IsLocked == false && a.OwnCondition?.IsLockedByBattle != true && ArmyReadinessOptions.Known(a.OwnCondition?.AwakeState))
            .ToList();
        var continuing = ArmyReadinessOptions.Continuing(view);
        bool anyContinueRoutes = continuing is { Length: > 0 };
        // A destination can outlive its GoTo. Remove the live example only if every
        // own flag is explicit and off. Keep the syntax and the per-army warning.
        bool allOff = anyCancelMove && continuing is { Length: 0 } &&
            view.Meta is {BridgeVersion:"0.6.20", IsAlive:true, WorldSeed:null, EmpireGuid:>0,
                Turn:>0, SandboxFrame:>=0, SeatObservationSequence:>0} seat &&
            seat.EmpireIndex<seat.NumberOfMajorEmpires && seat.CapturedAtUtc!=default &&
            !string.IsNullOrWhiteSpace(seat.GameId) && !string.IsNullOrWhiteSpace(seat.LoadId) &&
            view.UnavailableSections is {Count:0} && ownArmies.Count==view.Military.OwnArmyCount &&
            ownArmies.Count==view.Military.OwnArmiesTotalCount &&
            ownArmies.All(a=>a.OwnCondition is {HasGoToAction:false,CanFurtherGoToAction:false});
        if (props["armyIds"] is JsonObject ids)
        {
            // One CSV value represents the complete group on this request.
            // Old military panels remain in the conversation after a route
            // changes. Never reuse an example or substitute the group's IDs
            // for the set the player actually submitted.
            ApplyLiveExamples(ids, Array.Empty<string>());
            var m=view.Meta;
            if (continuing!=null && m.IsAlive && !m.WorldSeed.HasValue && m.Turn>0 && m.SandboxFrame>=0 &&
                !string.IsNullOrWhiteSpace(m.GameId) && !string.IsNullOrWhiteSpace(m.LoadId) &&
                view.UnavailableSections is {Count:0} && PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion) &&
                ownArmies.All(a=>a.OwnCondition is {CanFurtherGoToAction:not true} or {HasGoToAction:true}))
            {
                string description=ids["description"]?.GetValue<string>()??"";
                string value=string.Join(",",continuing.Select(a=>a.ArmyGuid.ToString(CultureInfo.InvariantCulture)));
                if (anyContinueRoutes) ids["examples"]=new JsonArray(JsonValue.Create(value));
                string text=anyContinueRoutes ? $"complete armyIds=\"{value}\"" : "no eligible armies";
                ids["description"]=description+LiveMarker+FormattableString.Invariant($" T{m.Turn} E{me} F{m.SandboxFrame} ")+
                    text+". Check again after movement.";
            }
        }
        bool anyAirlift = anyUnlocked && view.Military.AirportTileIndices != null && view.Military.AirportTileIndices.Count > 0;
        bool anyArtillery = ownArmies.Any(a =>
            a.IsLocked == false &&
            a.Units != null && a.Units.Any(u => FieldOperationRules.TagMatches(u, "artillery_strike")));
        bool anySettler = ownArmies.Any(a =>
            a.IsLocked == false &&
            a.AvailableUnitTags != null &&
            a.AvailableUnitTags.Any(t => t != null && t.StartsWith("Settler:", StringComparison.OrdinalIgnoreCase)));
        bool anyNonRetreatingUnlocked = ownArmies.Any(a => a.IsLocked == false && !a.IsRetreating);
        bool anyParticipantBattle = view.Military.ActiveBattles != null &&
            view.Military.ActiveBattles.Any(b => b != null && b.BattleGuid != 0 && !b.IsFinished &&
                (TacticalGuard.Participant(b, me) ||
                 (b.Reinforcements != null && b.Reinforcements.Any(r => r != null && r.OwnCandidate && r.EmpireIndex == me &&
                     !(r.PositionJoinAllowed == false && r.PositionJoinFailure?.Names?.Contains("CannotIncludeRetreatingArmy", StringComparer.OrdinalIgnoreCase) == true) &&
                     (r.CanJoin == true || r.CanJoinHere == true || r.CanJoinAtDestination == true)))));

        if (anyHeal) liveOps.Add("heal");
        if (anyUpgrade) liveOps.Add("upgrade");
        if (anyRansack) liveOps.Add("ransack");
        if (anyDisband) liveOps.Add("disband");
        if (anyCancelMove && !allOff) liveOps.Add("cancel_move");
        if (anyCancelAnnex) liveOps.Add("cancel_annexation");
        if (anyUnlocked) liveOps.Add("cut_forest");
        if (awakeEligible.Count > 0) liveOps.Add("awake_state");
        if (anyContinueRoutes) liveOps.Add("continue_routes");
        if (anySettler)
        {
            liveOps.Add("settler_found");
            liveOps.Add("move_settler_found");
        }
        if (anyAirlift) liveOps.Add("airlift");
        if (anyArtillery) liveOps.Add("artillery_strike");
        if (anyNonRetreatingUnlocked && anyParticipantBattle)
        {
            liveOps.Add("reinforce");
            liveOps.Add("move_reinforce");
        }
        if (anyUnlocked) liveOps.Add("move_cut_forest");

        if (props["op"] is JsonObject opProp)
        {
            opProp.Remove("enum");
            ApplyLiveExamples(opProp, liveOps);
            if (anyCancelMove && ownArmies.Any(a => EnginePanelInspector.ListedRouteNote(view,a).Length > 0))
                opProp["description"] = StripLiveMarker(opProp["description"]!.GetValue<string>()) + LiveMarker +
                    (liveOps.Count==0 ? "" : " examples for this seat " + string.Join("|", liveOps) + ".") +
                    " A listed target alone does not prove an active route. Check military per army. HasGoToAction=False blocks cancel_move.";
        }

        if (props["awakeState"] is JsonObject awakeProp)
        {
            awakeProp.Remove("enum");
            var states = new List<string>();
            if (awakeEligible.Count > 0)
            {
                var currentStates = awakeEligible
                    .Select(a => a.OwnCondition!.AwakeState)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                foreach (string state in CanonicalAwakeStates)
                {
                    if (currentStates.Count != 1 || !string.Equals(currentStates[0], state, StringComparison.Ordinal))
                        states.Add(state);
                }
            }
            ApplyLiveExamples(awakeProp, states);
        }
    }

    private static void EnrichAirCommand(JsonObject props, EmpireCompleteHumanView view)
    {
        if (props["op"] is not JsonObject opProp)
            return;
        int me = view.Meta.EmpireIndex;
        var ownSquadrons = (view.Military.OwnSquadrons ?? new List<SquadronCompleteState>())
            .Where(s => s != null && s.OwnerEmpireIndex == me && s.SquadronGuid != 0)
            .ToList();
        var ready = ownSquadrons
            .Where(s => s.OwnRosterVerified == true &&
                        s.IsLockedByBattle == false &&
                        s.IsLockedByAirStrike == false &&
                        s.UnitCount > 0 &&
                        s.Units != null && s.Units.Count == s.UnitCount)
            .ToList();

        var liveOps = new List<string>();
        if (ready.Any(s => s.CanFlyWholeSquadronNow == true)) liveOps.Add("fly_to");
        if (ready.Any(s => s.Units!.Any(u => FieldOperationRules.TagMatches(u, "air_strike"))))
            liveOps.Add("air_strike");
        if (ready.Count > 0)
            liveOps.Add("patrol");
        if (ready.Count >= 2 && ready.GroupBy(s => s.TileIndex).Any(g => g.Key >= 0 && g.Count() >= 2))
            liveOps.Add("merge");
        if (ready.Any(s => s.Units!.Count >= 2))
            liveOps.Add("split");
        if (ownSquadrons.Any(s => FormationRoster.AirDisbandSource(view, s.SquadronGuid) != null))
            liveOps.Add("disband");
        if (ready.Any(s => s.Units!.Any(u => FieldOperationRules.TagMatches(u, "missile_strike"))))
            liveOps.Add("missile_strike");
        if (ready.Any(s => s.Units!.Any(u => FieldOperationRules.TagMatches(u, "nuclear_strike"))))
            liveOps.Add("nuclear_strike");

        opProp.Remove("enum");
        ApplyLiveExamples(opProp, liveOps);
        if (liveOps.Contains("fly_to"))
            opProp["description"] = opProp["description"]!.GetValue<string>() + " At least one squadron reports flight readiness. Check the destination base separately.";
    }

    private static void EnrichAgentAction(JsonObject props, EmpireCompleteHumanView view)
    {
        if (props["op"] is not JsonObject opProp)
            return;

        int me = view.Meta.EmpireIndex;
        bool expansionActive = view.Diplomacy?.ExpansionActive == true;
        var ownArmies = (view.Military.OwnArmies ?? new List<ArmyCompleteState>())
            .Where(a => a != null && a.OwnerEmpireIndex == me && a.ArmyGuid != 0)
            .ToList();
        var liveOps = new HashSet<string>(StringComparer.Ordinal);

        bool hasVisibleForeignArmy = view.Military.VisibleForeignArmies != null &&
            view.Military.VisibleForeignArmies.Any(f =>
                f != null &&
                f.OwnerEmpireIndex != me &&
                f.ArmyGuid != 0 &&
                f.TileIndex >= 0 &&
                FieldOperationRules.Visible(view, f.TileIndex) != null);

        foreach (var army in ownArmies)
        {
            if (FieldOperationRules.HasAgent(army))
            {
                if (expansionActive)
                {
                    foreach (string op in new[] { "watch_city", "manipulate_city", "disrupt_district", "exploit_district", "decoy" })
                        liveOps.Add(op);
                    if (hasVisibleForeignArmy)
                    {
                        liveOps.Add("track_army");
                        liveOps.Add("disorganize_army");
                    }
                }
                liveOps.Add("steal_trade");
            }
            else if (FieldOperationRules.CanStealTrade(army))
                liveOps.Add("steal_trade");

            if (expansionActive)
            {
                foreach (string ongoing in new[] { "watch_city", "manipulate_city", "disrupt_district", "exploit_district" })
                {
                    if (FieldOperationRules.Active(view, ongoing, army.ArmyGuid, army.TileIndex))
                        liveOps.Add(ongoing);
                }
            }
            if (FieldOperationRules.Active(view, "steal_trade", army.ArmyGuid, army.TileIndex))
                liveOps.Add("steal_trade");
        }

        var ordered = CanonicalAgentOps.Where(liveOps.Contains).ToList();
        opProp.Remove("enum");
        ApplyLiveExamples(opProp, ordered);
    }

    private static void EnrichBattleCommand(
        JsonObject props,
        EmpireCompleteHumanView view,
        bool requireManualBattles,
        bool replyOnly)
    {
        if (requireManualBattles && props["enabled"] is JsonObject enabledProp)
            enabledProp["enum"] = new JsonArray(false);

        if (props["action"] is not JsonObject actionProp)
            return;

        bool enforceManual = requireManualBattles;
        if (!PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
        {
            if (enforceManual)
                StripActionFromEnum(actionProp, "instant");
            return;
        }

        int me = view.Meta.EmpireIndex;
        var requiredIds = replyOnly
            ? MandatoryDecisionService.EvaluateSameTurnWakeUpItems(view)
                .Where(r => r != null && r.Category == "ActiveBattle" && !string.IsNullOrWhiteSpace(r.ReferenceId))
                .Select(r => r.ReferenceId)
                .ToHashSet(StringComparer.Ordinal)
            : null;

        // Live native source: BattleViewerTurnDto / OwnContenderVerified + EnginePanelInspector.EvaluateLiveBattleDecision
        // (backed by Battle.BattleState, DepartmentOfBattles.ValidateOrderBattle*, Battle.GetRetreatFailureFlags).
        // Keeps the static compatibility enum unchanged only when no live battle eligibility list is available.
        var viewerBattles = (view.Military.ActiveBattles ?? new List<BattleCompleteState>())
            .Where(b => b != null && b.BattleGuid != 0 && b.ViewerTurn?.EmpireIndex == me &&
                        b.ViewerTurn.OwnContenderVerified != false &&
                        (string.IsNullOrEmpty(b.ViewerTurn.BattleState) ||
                         string.Equals(b.ViewerTurn.BattleState, b.BattleState, StringComparison.OrdinalIgnoreCase)))
            .Where(b => requiredIds == null || requiredIds.Contains(b.BattleGuid.ToString(CultureInfo.InvariantCulture)))
            .ToList();

        if (viewerBattles.Any(b => b.ViewerTurn!.RequireManualBattles))
            enforceManual = true;

        // Live native source: SiegeSummaryDto (CanLaunchAssault, CanLaunchSortie, SiegeState, ViewerRole)
        // + EnginePanelInspector.EvaluateLiveSiegeDecision (backed by Battle.CanEmpireLaunchAssault / CanEmpireLaunchSortie).
        var live = new SortedDictionary<ulong, List<string>>();
        foreach (var battle in viewerBattles)
        {
            var allowed = EnginePanelInspector.EvaluateLiveBattleDecision(battle, me, siegeCommandAvailable: true)
                .AllowedBattleCommands
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a => a.Trim().ToLowerInvariant())
                .Where(a => !ForbiddenInternalBattleActions.Contains(a))
                .Where(a => !(enforceManual && a == "instant"))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (allowed.Count > 0)
                live[battle.BattleGuid] = allowed;
        }

        var confirmAiNotes = new List<string>();
        var approachExamples = new List<string>();
        foreach (var battle in viewerBattles)
        {
            if (!live.TryGetValue(battle.BattleGuid, out var cmds))
                continue;
            string note = MandatoryDecisionService.FormatConfirmationAiNote(
                battle, me, cmds, enforceManual || battle.ViewerTurn?.RequireManualBattles == true);
            if (note.Length > 0)
                confirmAiNotes.Add($" Battle {battle.BattleGuid}:{note.Replace("`", string.Empty)}");
            string approachHint = BuildBattleApproachSelectorExample(battle, view, me);
            if (approachHint.Length > 0)
                approachExamples.Add(approachHint);
        }
        var extraParts = new List<string>();
        extraParts.AddRange(confirmAiNotes);
        extraParts.AddRange(approachExamples);
        if (!replyOnly && live.Values.Any(actions => actions.Contains("end_round")))
            extraParts.Add(" Consider remaining units. A listed end_round needs no preview. Do not queue :unit or :attacks behind it for that battle." +
                " Resume previews only when a fresh :roster shows ContenderRound and ActingSide=own.");
        string? confirmAiNote = extraParts.Count > 0 ? string.Concat(extraParts) : null;
        ApplyCombatEnrichment(props, actionProp, live, enforceManual, confirmAiNote);
        if (live.Values.Any(ops => ops.Contains(TacticalRules.Deploy)) && props["battleUnitId"] is JsonObject unit)
            unit["description"] = "Required for unit orders. deploy_reserve needs this ID without x/y.";
    }

    private static string BuildBattleApproachSelectorExample(BattleCompleteState battle, EmpireCompleteHumanView view, int me)
    {
        // A deployment example is syntax only. Never turn an arbitrary
        // visible arena tile into an opposing contact.
        var t=battle.ViewerTurn;
        int width=view.Meta.WorldWidth,height=view.Meta.WorldHeight;
        if(battle.IsFinished || !view.Meta.IsAlive || view.Meta.WorldSeed.HasValue ||
            width<=0 || height<=0 || t==null || t.EmpireIndex!=me ||
            t.OwnContenderVerified!=true || !t.PlayerControlEnabled || t.ForceAIControl==true || t.BattleState!=battle.BattleState ||
            battle.BattleState is not ("Deployment" or "ContenderRound") ||
            !ReferenceEquals(TacticalRules.Find(view,battle.BattleGuid),battle) ||
            t.VisibleArenaTiles is not {Count:>0} arena || battle.BattleUnits is not {Count:>0} units ||
            units.Any(u=>u==null))return string.Empty;
        bool Seen(BattleUnitDto u)=>u.IsVisibleToViewer && !u.IsDead && u.TileIndex>=0 && u.TileIndex<(long)width*height &&
            u.Column==u.TileIndex%width && u.Row==u.TileIndex/width && arena.Count(i=>i==u.TileIndex)==1 &&
            t.BattleSightOnly?.Contains(u.TileIndex)!=true;
        int peer=battle.AttackerEmpireIndex==me?battle.DefenderEmpireIndex:
            battle.DefenderEmpireIndex==me?battle.AttackerEmpireIndex:-1;
        if(peer<0 || peer==me ||
            units.FirstOrDefault(u=>u.EmpireIndex==me && u.OwnBattleUnitGuid is >0 && Seen(u)) is not {} own ||
            own.OwnBattleUnitGuid is not ulong actor ||
            units.FirstOrDefault(u=>u.EmpireIndex==peer && Seen(u)) is not {} target || own.TileIndex==target.TileIndex ||
            units.Count(u=>Seen(u) && (u.TileIndex==own.TileIndex || u.OwnBattleUnitGuid==actor))!=1 ||
            units.Count(u=>Seen(u) && u.TileIndex==target.TileIndex)!=1)return string.Empty;
        string cell=$"battle:{battle.BattleGuid}:unit:{actor}:{target.Column},{target.Row}";
        if(battle.BattleState=="Deployment")
            return $" Syntax only for a later combat round. Refresh first. Melee format {cell}:approaches. Missing coordinates give InvalidBattleSelector.";
        if(!TacticalRules.IsOurPhase(battle,me) || !BattleCellVisibility.Current(battle,me) ||
            view.Meta.SandboxFrame<0 || view.Meta.SeatObservationSequence is not >0 || view.Meta.CapturedAtUtc==default ||
            view.UnavailableSections is not {Count:0} || view.Map?.ExploredHexTiles==null ||
            view.Map.ExploredHexTiles.Any(h=>h==null) ||
            TacticalRules.UnitAt(battle,own.TileIndex) is not {BattleUnitState:"Deployed"} active ||
            active.BattleUnitGuid!=actor || active.Column!=own.Column || active.Row!=own.Row ||
            !TacticalRules.CanSelect(battle,active,me,TacticalRules.Attack) ||
            TacticalRules.Select(view,battle.BattleGuid,actor,target.TileIndex,"inspect") is not {} q ||
            q.From!=own.TileIndex || !q.Target.StartsWith("visible:",StringComparison.Ordinal) ||
            !TacticalRules.VisibleAttackTarget(view,q))return string.Empty;
        return $" Preview view_panel(tab=\"military\", targetId=\"{cell}\"). Keep this form for ranged attacks. Only melee move-attacks use :approaches.";
    }

    private static void EnrichSiegeCommand(JsonObject props, EmpireCompleteHumanView view)
    {
        if (props["action"] is not JsonObject actionProp)
            return;
        if (!PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
            return;

        // Live native source: SiegeSummaryDto (CanLaunchAssault, CanLaunchSortie, SiegeState, ViewerRole)
        // + EnginePanelInspector.EvaluateLiveSiegeDecision (backed by Battle.CanEmpireLaunchAssault / CanEmpireLaunchSortie).
        var live = new SortedDictionary<ulong, List<string>>();
        foreach (var siege in LiveMapDatabase.GetSafeActiveSieges(view))
        {
            if (siege == null || siege.BattleGuid == 0)
                continue;

            var allowed = EnginePanelInspector.EvaluateLiveSiegeDecision(siege, view)
                .AllowedSiegeCommands
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a => a.Trim().ToLowerInvariant())
                .Where(a => !ForbiddenInternalBattleActions.Contains(a))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (allowed.Count > 0)
                live[siege.BattleGuid] = allowed;
        }

        ApplyCombatEnrichment(props, actionProp, live, enforceManual: false);
    }

    private static void ApplyCombatEnrichment(
        JsonObject props,
        JsonObject actionProp,
        SortedDictionary<ulong, List<string>> live,
        bool enforceManual,
        string? extraNote = null)
    {
        if (live.Count == 0)
        {
            if (enforceManual)
                StripActionFromEnum(actionProp, "instant");
            actionProp.Remove("examples");
            return;
        }

        var union = live.Values
            .SelectMany(x => x)
            .Where(a => !ForbiddenInternalBattleActions.Contains(a) && !(enforceManual && a == "instant"))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (props["battleId"] is JsonObject battleIdProp)
        {
            var ids = new JsonArray();
            foreach (ulong id in live.Keys)
                ids.Add(id.ToString(CultureInfo.InvariantCulture));
            battleIdProp["enum"] = ids;
        }

        if (actionProp.TryGetPropertyValue("enum", out JsonNode? enumNode) && enumNode is JsonArray)
        {
            var updatedEnum = new JsonArray();
            foreach (string op in union)
                updatedEnum.Add(op);
            actionProp["enum"] = updatedEnum;
        }
        else
        {
            ApplyLiveExamples(actionProp, union);
        }

        string byBattle = string.Join(". ", live.Select(kv =>
            kv.Key.ToString(CultureInfo.InvariantCulture) + " " + string.Join("/", kv.Value)));
        actionProp["description"] = "Actions now available by battle. " + byBattle + ". Refresh after each phase change." + (extraNote ?? string.Empty);
    }

    private static void EnforceManualAttackSchema(JsonObject props)
    {
        if (props["useInstantResolve"] is JsonObject instantProp)
            instantProp["enum"] = new JsonArray(false);
    }

    private static void EnrichAttack(JsonObject props, EmpireCompleteHumanView view, bool requireManualBattles)
    {
        if (requireManualBattles)
            EnforceManualAttackSchema(props);

        if (props["mode"] is not JsonObject modeProp)
            return;

        var ownList = view.Military?.OwnArmies;
        if (ownList == null)
        {
            RestoreEnumAndStripLiveMarker(modeProp, CanonicalAttackModes);
            return;
        }

        int me = view.Meta.EmpireIndex;
        var ownArmies = ownList
            .Where(a => a != null && a.OwnerEmpireIndex == me && a.ArmyGuid != 0)
            .ToList();
        var unlocked = ownArmies.Where(a => a.IsLocked == false).ToList();

        // Fail open to both modes if army lock/world/map state is absent or ambiguous.
        if (unlocked.Count == 0 || ownArmies.Any(a => a.IsLocked == null))
        {
            RestoreEnumAndStripLiveMarker(modeProp, CanonicalAttackModes);
            return;
        }

        int width = view.Meta.WorldWidth;
        int height = view.Meta.WorldHeight;
        bool wrap = view.Meta.WorldWrap;
        if (width <= 0 || height <= 0 || view.Map?.HexTilesIncluded != true ||
            view.Map.ExploredHexTiles == null || view.Map.ExploredHexTiles.Count == 0)
        {
            RestoreEnumAndStripLiveMarker(modeProp, CanonicalAttackModes);
            return;
        }

        long worldSize = (long)width * height;
        var attackingArmies = new List<ArmyCompleteState>();
        bool anyCanMove = false;
        foreach (var army in unlocked)
        {
            if (army.TileIndex < 0 || army.TileIndex >= worldSize ||
                army.Column < 0 || army.Column >= width ||
                army.Row < 0 || army.Row >= height)
            {
                RestoreEnumAndStripLiveMarker(modeProp, CanonicalAttackModes);
                return;
            }

            if (army.Units == null && army.UnitsTotalCount <= 0)
            {
                RestoreEnumAndStripLiveMarker(modeProp, CanonicalAttackModes);
                return;
            }

            int unitCount = army.Units != null ? Math.Max(army.UnitsTotalCount, army.Units.Count) : army.UnitsTotalCount;
            if (unitCount <= 0)
                continue;

            attackingArmies.Add(army);
            bool? hasMp = HasPositiveMpUnit(army);
            if (hasMp != false)
                anyCanMove = true;
        }

        if (attackingArmies.Count == 0)
        {
            RestoreEnumAndStripLiveMarker(modeProp, CanonicalAttackModes);
            return;
        }

        var liveVisibleByTile = new Dictionary<int, HexTileCompleteState>();
        foreach (var hex in view.Map.ExploredHexTiles)
        {
            if (hex == null || hex.VisibilityState != "LiveVisible")
                continue;
            if (hex.TileIndex < 0 || hex.TileIndex >= worldSize ||
                hex.Column < 0 || hex.Column >= width ||
                hex.Row < 0 || hex.Row >= height)
                continue;
            liveVisibleByTile[hex.TileIndex] = hex;
        }

        var foreignTerritoryOwners = new HashSet<int>();
        if (view.Map.ExploredTerritories != null)
        {
            foreach (var terr in view.Map.ExploredTerritories)
            {
                if (terr != null && terr.TerritoryIndex >= 0 &&
                    terr.OwnerEmpireIndex.HasValue &&
                    terr.OwnerEmpireIndex.Value >= 0 &&
                    terr.OwnerEmpireIndex.Value != me)
                {
                    foreignTerritoryOwners.Add(terr.TerritoryIndex);
                }
            }
        }

        bool hasAdjacentVisibleTarget = false;
        bool hasDistantTarget = false;

        if (view.Military?.VisibleForeignArmies != null)
        {
            foreach (var foe in view.Military.VisibleForeignArmies)
            {
                if (foe == null || foe.ArmyGuid == 0 || foe.OwnerEmpireIndex < 0 || foe.OwnerEmpireIndex == me)
                    continue;
                if (foe.IsInvisible == true)
                    continue;
                if (foe.TileIndex < 0 || foe.TileIndex >= worldSize ||
                    foe.Column < 0 || foe.Column >= width ||
                    foe.Row < 0 || foe.Row >= height ||
                    !liveVisibleByTile.ContainsKey(foe.TileIndex))
                {
                    // Visible target lacks matching LiveVisible hex geometry: fail open.
                    RestoreEnumAndStripLiveMarker(modeProp, CanonicalAttackModes);
                    return;
                }

                foreach (var army in attackingArmies)
                {
                    int dist = LiveMapDatabase.EstimateWrappedHexDistance(
                        army.Column, army.Row, foe.Column, foe.Row, width, wrap);
                    if (dist == 1)
                        hasAdjacentVisibleTarget = true;
                    else if (dist >= 2)
                        hasDistantTarget = true;
                }
            }
        }

        foreach (var hex in liveVisibleByTile.Values)
        {
            bool hasDistrict = !string.IsNullOrWhiteSpace(hex.DistrictName) ||
                (hex.VisibleDistrictGuid.HasValue && hex.VisibleDistrictGuid.Value != 0UL);
            if (!hasDistrict || !foreignTerritoryOwners.Contains(hex.TerritoryIndex))
                continue;

            foreach (var army in attackingArmies)
            {
                int dist = LiveMapDatabase.EstimateWrappedHexDistance(
                    army.Column, army.Row, hex.Column, hex.Row, width, wrap);
                if (dist == 1)
                    hasAdjacentVisibleTarget = true;
                else if (dist >= 2)
                    hasDistantTarget = true;
            }
        }

        if (view.Diplomacy != null &&
            (view.Diplomacy.NumberOfWars > 0 ||
             (view.Diplomacy.MajorRelations != null && view.Diplomacy.MajorRelations.Any(r => r != null && r.IsAtWar == true))))
        {
            hasDistantTarget = true;
        }

        if (hasAdjacentVisibleTarget && !anyCanMove)
        {
            ApplyNarrowedEnum(modeProp, new[] { "direct" });
        }
        else if (!hasAdjacentVisibleTarget && anyCanMove && hasDistantTarget)
        {
            ApplyNarrowedEnum(modeProp, new[] { "move" });
        }
        else
        {
            // Both modes plausible, or neither provably valid: fail open cleanly to both.
            RestoreEnumAndStripLiveMarker(modeProp, CanonicalAttackModes);
        }
    }

    private static void EnrichArmyTransfer(JsonObject props, EmpireCompleteHumanView view)
    {
        if (props["op"] is not JsonObject opProp)
            return;

        var ownList = view.Military?.OwnArmies;
        if (ownList == null)
        {
            RestoreEnumAndStripLiveMarker(opProp, CanonicalArmyTransferOps);
            return;
        }

        int me = view.Meta.EmpireIndex;
        var ownArmies = ownList
            .Where(a => a != null && a.OwnerEmpireIndex == me && a.ArmyGuid != 0)
            .ToList();
        if (ownArmies.Any(a => a.IsLocked == null))
        {
            RestoreEnumAndStripLiveMarker(opProp, CanonicalArmyTransferOps);
            return;
        }

        var unlocked = ownArmies
            .Where(a => a.IsLocked == false && a.OwnCondition?.IsLockedByBattle != true)
            .ToList();
        if (unlocked.Count == 0)
        {
            RestoreEnumAndStripLiveMarker(opProp, CanonicalArmyTransferOps);
            return;
        }

        bool canSplit = false;
        foreach (var army in unlocked)
        {
            if (army.Units == null)
            {
                RestoreEnumAndStripLiveMarker(opProp, CanonicalArmyTransferOps);
                return;
            }
            int unitCount = Math.Max(army.UnitsTotalCount, army.Units.Count);
            if (unitCount >= 2 && HasPositiveMpUnit(army) != false)
            {
                canSplit = true;
                break;
            }
        }

        bool canMerge = false;
        if (unlocked.Count >= 2)
        {
            int width = view.Meta.WorldWidth;
            int height = view.Meta.WorldHeight;
            bool wrap = view.Meta.WorldWrap;
            long worldSize = width > 0 && height > 0 ? (long)width * height : 0L;

            for (int i = 0; i < unlocked.Count && !canMerge; i++)
            {
                var a = unlocked[i];
                for (int j = i + 1; j < unlocked.Count; j++)
                {
                    var b = unlocked[j];
                    bool coordsUnknown = width <= 0 || height <= 0 ||
                        a.TileIndex < 0 || a.TileIndex >= worldSize ||
                        b.TileIndex < 0 || b.TileIndex >= worldSize ||
                        a.Column < 0 || a.Column >= width || a.Row < 0 || a.Row >= height ||
                        b.Column < 0 || b.Column >= width || b.Row < 0 || b.Row >= height;
                    if (coordsUnknown)
                    {
                        RestoreEnumAndStripLiveMarker(opProp, CanonicalArmyTransferOps);
                        return;
                    }

                    bool sameOrAdjacent = a.TileIndex == b.TileIndex ||
                        LiveMapDatabase.EstimateWrappedHexDistance(a.Column, a.Row, b.Column, b.Row, width, wrap) == 1;
                    if (!sameOrAdjacent)
                        continue;

                    if (HasPositiveMpUnit(a) != false || HasPositiveMpUnit(b) != false)
                    {
                        canMerge = true;
                        break;
                    }
                }
            }
        }

        if (canSplit && !canMerge)
            ApplyNarrowedEnum(opProp, new[] { "split" });
        else if (!canSplit && canMerge)
            ApplyNarrowedEnum(opProp, new[] { "merge" });
        else
            RestoreEnumAndStripLiveMarker(opProp, CanonicalArmyTransferOps);
    }

    private static bool? HasPositiveMpUnit(ArmyCompleteState army)
    {
        if (army.Units == null)
            return null;
        if (army.Units.Count == 0)
            return army.UnitsTotalCount > 0 ? (bool?)null : false;

        bool sawUnknown = false;
        foreach (var unit in army.Units)
        {
            if (unit == null || !unit.MovementRatio.HasValue)
            {
                sawUnknown = true;
                continue;
            }
            float mr = unit.MovementRatio.Value;
            if (float.IsNaN(mr) || float.IsInfinity(mr))
            {
                sawUnknown = true;
                continue;
            }
            if (mr > 0f)
                return true;
        }
        return sawUnknown ? (bool?)null : false;
    }

    private static void ApplyNarrowedEnum(JsonObject prop, IReadOnlyList<string> values)
    {
        var arr = new JsonArray();
        foreach (string v in values)
            arr.Add(v);
        prop["enum"] = arr;
        string baseDesc = StripLiveMarker(prop["description"]?.GetValue<string>() ?? string.Empty);
        prop["description"] = $"{baseDesc}{LiveMarker} {string.Join("|", values)}.";
    }

    private static void RestoreEnumAndStripLiveMarker(JsonObject prop, IReadOnlyList<string> canonical)
    {
        var arr = new JsonArray();
        foreach (string v in canonical)
            arr.Add(v);
        prop["enum"] = arr;
        string baseDesc = StripLiveMarker(prop["description"]?.GetValue<string>() ?? string.Empty);
        prop["description"] = baseDesc;
        prop.Remove("examples");
    }

    private static void StripActionFromEnum(JsonObject actionProp, string banned)
    {
        if (!actionProp.TryGetPropertyValue("enum", out JsonNode? node) || node is not JsonArray arr)
            return;
        for (int i = arr.Count - 1; i >= 0; i--)
        {
            if (string.Equals(arr[i]?.GetValue<string>(), banned, StringComparison.OrdinalIgnoreCase))
                arr.RemoveAt(i);
        }
    }

    private static void ApplyLiveExamples(JsonObject prop, IReadOnlyList<string> liveValues)
    {
        string baseDesc = StripLiveMarker(prop["description"]?.GetValue<string>() ?? string.Empty);
        if (liveValues.Count == 0)
        {
            prop.Remove("examples");
            prop["description"] = baseDesc;
            return;
        }

        var examples = new JsonArray();
        foreach (string v in liveValues)
            examples.Add(v);
        prop["examples"] = examples;
        prop["description"] = $"{baseDesc}{LiveMarker} {string.Join("|", liveValues)}.";
    }

    private static string StripLiveMarker(string description)
    {
        int idx = description.IndexOf(LiveMarker, StringComparison.Ordinal);
        return idx >= 0 ? description[..idx].TrimEnd() : description;
    }
}
