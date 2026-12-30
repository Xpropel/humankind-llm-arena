using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Exercise both production read paths with an in-memory handler and a reserved dummy host.
    internal static ToolProcessOutcome ReadWakePreview283(EmpireCompleteHumanView v, string json,
        object? sample, bool wake, bool ready)
    {
        using var stub = new ScriptedObservations();
        if (sample != null) stub.Add(sample);
        using var client = new BridgeApiClient(new HttpClient(stub) { BaseAddress = new Uri("https://synthetic.invalid/") });
        var m = v.Meta;
        client.BindLiveMatch(new GameOverviewDto { IsInGame = true, GameId = m.GameId, LoadId = m.LoadId,
            Turn = m.Turn, PluginVersion = m.BridgeVersion });
        client.BindPlayerTurn(m.Turn);
        var ctx = new ToolSessionContext(m.Turn, m.EmpireIndex, new() { RequireManualBattles = true }, client, null!, null!)
            { ReplyOnlyGuidance = wake, AfterReady = ready };
        string tool = sample is BattlePreviewDto ? "battle_preview" : "view_panel";
        string path = sample switch { BattlePreviewDto => "/battle-preview", FormationMenu => "/formation-menu",
            _ => "/combat-preview" };
        var call = new LlmToolCall { Id = "synthetic-read", Name = tool, ArgumentsJson = json };
        var result = new InspectionAndMetaToolHandler().ExecuteAsync(ctx, call, TurnToolCatalog.AllSpecs[call.Name],
            TurnToolCatalog.ParseArgumentsToStringMap(call.Name, json), v, default).GetAwaiter().GetResult();
        Assert(result.AuditedActions.Count == 0 && (sample == null ? stub.Requests.Count == 0 :
            stub.Requests.Count == 1 && stub.Requests[0].EndsWith(path)), "Unexpected read or order.");
        return result;
    }
}

internal static partial class CombatPreviews17Tests
{
    private static void TestReplyOnlyPreviews()
    {
        var v = BuildCombatView();
        v.Meta.BridgeVersion = "0.6.20";
        v.Meta.SeatObservationSequence = 1;
        v.Meta.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(1);
        v.Military.VisibleForeignArmies.Clear();
        var actor = v.Military.OwnArmies.Single();
        actor.UnitsTotalCount = actor.Units.Count;
        actor.State = "Idle";
        actor.OwnCondition = new() { OwnRosterVerified = true };
        v.Map.ExploredHexTiles[0].VisibleArmyGuid = OwnArmyGuid;
        foreach (var name in new[] { "view_panel", "battle_preview", "attack", "agent_action", "army_upkeep", "use_affinity", "air_command" })
            Assert(PlayerReplyScope.Allows(TurnToolCatalog.AllSpecs[name], new(), v) == (name is "view_panel" or "battle_preview"),
                "Unexpected reply permission for " + name);

        static string Args(string id, string? page = null) => System.Text.Json.JsonSerializer.Serialize(
            page == null ? (object)new { tab = "military", targetId = id } : new { tab = "military", targetId = id, page });
        NativeCombatQueryResponse Sample(string id, Action<NativeCombatQueryResponse> fill)
        {
            if (!LiveCombatPreviewPanel.TryParseSelector("military", id, v, out var q) || q == null)
                throw new InvalidOperationException("Synthetic selector not recognized.");
            q.Viewer = Seat; q.GameId = GameId; q.LoadId = LoadId; q.Turn = Turn;
            var response = new NativeCombatQueryResponse { Selection = q, SandboxFrame = BaseFrame,
                Succeeded = true, RequestStatus = "Completed" };
            fill(response);
            return response;
        }

        (string Normal, string Wake) Pair(string id, Action<NativeCombatQueryResponse> fill, bool changes = true)
        {
            var sample = Sample(id, fill);
            string json = Args(id);
            string Read(bool wake, bool ready)
            {
                var result = ArchitectureUnitTests.ReadWakePreview283(v, json, sample, wake, ready);
                Assert(result.Succeeded && result.TargetKey == "military" &&
                    result.Feedback.Contains("Read only. Native engine preview, no order sent."), "Preview unavailable " + id);
                return result.Feedback;
            }
            string ordinary = Read(false, false), reply = Read(true, false);
            Assert(Read(true, true) == reply && Read(false, false) == ordinary, "Reply state escaped this read.");
            Assert(PanelPages.ReadSelection(NativeCombatPreviewPanels.Format(v, sample), null, out var expected, false) &&
                expected == ordinary && reply.Length <= ordinary.Length && (reply != ordinary) == changes, "Page drift " + id);
            var proof = ToolDeliveryProof.Capture(reply, Seat, Turn, v, v, "view_panel", json);
            Assert(proof?.HasFullBody(reply) == true && proof.HasFullBody(ordinary) != changes, "Preview signature " + id);
            foreach (var forbidden in new[] { "agent_action", "move_reinforce", "use_affinity", "air_command",
                "Launch Step", "build a Missile Silo" })
                Assert(!reply.Contains(forbidden), "Closed action advertised " + forbidden);
            return (ordinary, reply);
        }

        void Reject(string id, Action<NativeCombatQueryResponse>? fill, string code = "CombatPreviewUnavailable",
            string? page = null)
        {
            var sample = fill == null ? null : Sample(id, fill);
            var normal = ArchitectureUnitTests.ReadWakePreview283(v, Args(id, page), sample, false, false);
            var wake = ArchitectureUnitTests.ReadWakePreview283(v, Args(id, page), sample, true, false);
            Assert(!normal.Succeeded && !wake.Succeeded && normal.ErrorCode == code && wake.ErrorCode == code &&
                normal.Feedback == wake.Feedback && !wake.Feedback.Contains("CanLeech"), "Changed refusal " + id);
        }

        string trade = $"leech:{OwnArmyGuid}:{ExploredTerritoryIndex}";
        static void Trade(NativeCombatQueryResponse r) => r.LeechTargets = new() { ArmyGuid = OwnArmyGuid,
            TerritoryIndex = ExploredTerritoryIndex, Targets = [new() { TileIndex = LiveVisibleTile,
                Column = LiveVisibleTile % WorldWidth, Row = LiveVisibleTile / WorldWidth, CanLeech = true, FailureFlags = "None" }] };
        var yes = Pair(trade, Trade);
        Assert(yes.Normal.Contains("Confirm the army's position before using agent_action(op=steal_trade).") &&
            yes.Wake.Contains("Trade theft orders are unavailable in this reply.") &&
            yes.Wake.Contains("CanLeech=`true` | FailureFlags=`None`"), "Trade eligibility is distinct from permission.");
        var empty = Pair(trade, r => { Trade(r); r.LeechTargets.Targets.Clear(); });
        Assert(empty.Wake.Contains("An empty list gives no information about hidden routes.") &&
            empty.Wake.Contains("Visible Targets (0): none"), "No inference about hidden routes.");
        var unknown = Pair(trade, r => { Trade(r); var row = r.LeechTargets.Targets[0]; row.CanLeech = null; row.FailureFlags = null; });
        Assert(unknown.Wake.Contains("CanLeech=`unknown` | FailureFlags=`unknown`"), "Unknown trade eligibility.");
        var no = Pair(trade, r => { Trade(r); var row = r.LeechTargets.Targets[0]; row.CanLeech = false; row.FailureFlags = "SyntheticBlock"; });
        Assert(no.Wake.Contains("CanLeech=`false` | FailureFlags=`SyntheticBlock`"), "Negative trade eligibility.");
        Reject(trade, r => { Trade(r); r.LeechTargets.Targets[0].CanLeech = false; });
        Reject(trade, r => { Trade(r); r.LeechTargets.ArmyGuid = ForeignArmyGuid; });
        Reject(trade, r => { Trade(r); r.Selection.LoadId = "different-synthetic-load"; });
        Reject(trade, r => { Trade(r); r.Selection.Viewer = Seat + 1; });
        Reject(trade, r => { Trade(r); r.SandboxFrame = BaseFrame - 1; });
        Reject(trade, r => { Trade(r); var row = r.LeechTargets.Targets[0];
            row.TileIndex = FoggedNonAirportTile; row.Column = FoggedNonAirportTile % WorldWidth; row.Row = FoggedNonAirportTile / WorldWidth; });
        Reject(trade, Trade, "InvalidPage", "2");
        Reject($"leech:{ForeignArmyGuid}:{ExploredTerritoryIndex}", null, "CombatPreviewOutOfScope");
        Reject($"battle:{OwnBattleGuid}:instant", null, "ManualBattles");

        string annex = $"steal_target:{OwnArmyGuid}:{ExploredTerritoryIndex}";
        static void Land(NativeCombatQueryResponse r) => r.StealTarget = new() { ArmyGuid = OwnArmyGuid,
            TerritoryIndex = ExploredTerritoryIndex, HasStealableTarget = true, StealableTileIndex = LiveVisibleTile,
            Column = LiveVisibleTile % WorldWidth, Row = LiveVisibleTile / WorldWidth };
        var unscoped = Pair(annex, Land);
        Assert(unscoped.Normal.Contains("before considering use_affinity") &&
            unscoped.Wake.Contains("Check view_panel(tab=\"cultures\"). No affinity orders in this reply."), "Unscoped affinity.");
        v.Map.ExploredHexTiles[0].DistrictName = "SyntheticCenter";
        v.EraAndCulture.AffinityOrientation = "Expansionist";
        var choice = new AffinityChoice { TargetId = OwnArmyGuid, FailureFlags = "None", Annexing = false, TerritoryActionTurns = 2 };
        v.EraAndCulture.AffinityTargets = new() { Ability = AffinityChoices.Expansionist,
            ViewerEmpireIndex = Seat, Turn = Turn, SandboxFrame = BaseFrame, Targets = [choice] };
        var formation = new FormationMenu { Selection = FormationRoster.Select(v, false, OwnArmyGuid), Frame = BaseFrame,
            Buttons = [new() { Name = "StealTerritory", Ready = true, FailureFlags = [] }] };
        ToolProcessOutcome Menu(bool wake) =>
            ArchitectureUnitTests.ReadWakePreview283(v, Args($"actions:army:{OwnArmyGuid}"), formation, wake, false);
        var openMenu = Menu(false);
        var closedMenu = Menu(true);
        Assert(openMenu.Succeeded && closedMenu.Succeeded && openMenu.Feedback.Contains("before using use_affinity") &&
            closedMenu.Feedback.Contains("check passed. No affinity orders in this reply.") &&
            !closedMenu.Feedback.Contains("use_affinity"), "Formation menu and territory query disagree.");
        var eligible = Pair(annex, Land);
        Assert(eligible.Normal.Contains("before using use_affinity") &&
            eligible.Wake.Contains("check passed. No affinity orders in this reply."), "Standing action is distinct from a movement check.");
        v.Military.OwnArmies[0].State = "StealingTerritory";
        choice.Annexing = true; choice.TerritoryActionTurns = null;
        Assert(Pair(annex, Land, false).Wake.Contains("requests cancellation."), "Lost existing cancellation warning.");
        v.Military.OwnArmies[0].State = "Idle";
        choice.Annexing = false; choice.TerritoryActionTurns = 2;
        Assert(Pair(annex, r => r.StealTarget = new() { ArmyGuid = OwnArmyGuid,
            TerritoryIndex = ExploredTerritoryIndex, HasStealableTarget = false }, false).Wake.Contains("hidden vs absent"),
            "No inference about absent territory.");

        var b = v.Military.ActiveBattles.Single(x => x.BattleGuid == OwnBattleGuid);
        b.Reinforcements = [new() { OwnCandidate = true, EmpireIndex = Seat, ArmyGuid = OwnArmyGuid,
            TileIndex = LiveVisibleTile, IsVisibleToViewer = true, CanJoinHere = false }];
        string join = $"battle:{OwnBattleGuid}:join:{OwnArmyGuid}:{LiveVisibleTile}";
        static void Join(NativeCombatQueryResponse r) => r.JoinBattle = new() { ArmyGuid = OwnArmyGuid,
            BattleGuid = OwnBattleGuid, TargetTileIndex = LiveVisibleTile, CanJoin = true, FailureFlags = "None" };
        var clash = Pair(join, Join);
        Assert(clash.Normal.Contains("before ordering reinforce/move_reinforce.") && clash.Wake.Contains("CanJoinHere=`false`") &&
            clash.Wake.Contains("Reinforcement orders are unavailable in this reply."), "Conflicting join observations.");
        b.Reinforcements[0].CanJoinHere = true;
        var reverse = Pair(join, r => { Join(r); r.JoinBattle.CanJoin = false;
            r.JoinBattle.FailureFlags = "CannotIncludeRetreatingArmy"; }, false);
        Assert(reverse.Wake.Contains("Joined remains unconfirmed"), "Join refusal changed.");

        string air = $"nuclear:{OwnSquadronGuid}", aimed = $"{air}:{LiveVisibleTile}";
        static void Ready(NativeCombatQueryResponse r) => r.NuclearReadiness = new() { SquadronGuid = OwnSquadronGuid,
            Units = [new() { UnitGuid = OwnAirUnit1Guid, CanLaunch = true, FailureFlags = "None" }] };
        static void Aim(NativeCombatQueryResponse r)
        {
            Ready(r);
            var p = r.NuclearReadiness;
            p.TargetTileIndex = LiveVisibleTile; p.TargetExists = true; p.CanStrikeTarget = true;
            p.TargetFailureFlags = "None"; p.WillDeclareWar = false;
        }
        var inspect = Pair(air, Ready);
        Assert(inspect.Normal.Contains("Launch call template") && inspect.Wake.Contains("view_panel(tab=\"military\"") &&
            inspect.Wake.Contains("CanLaunch=`true`"), "The next read remains available.");
        var aimedRead = Pair(aimed, Aim);
        Assert(aimedRead.Normal.Contains("Executable launch call:") && aimedRead.Wake.Contains("CanStrikeTarget: `true`") &&
            aimedRead.Wake.Contains("Air orders are unavailable in this reply."), "Readiness is distinct from permission.");
        var blocked = Pair(aimed, r => { Aim(r); var p = r.NuclearReadiness;
            p.TargetFailureFlags = "DiplomaticAbilityCannotNuclearStrike"; p.CanStrikeTarget = false; p.WillDeclareWar = true; });
        Assert(blocked.Wake.Contains("WillDeclareWar): `true`") && blocked.Wake.Contains("no automatic declaration"),
            "Lost a known diplomatic blocker.");
        Assert(Pair(aimed, r => { Aim(r); r.NuclearReadiness.WillDeclareWar = null; }).Wake.Contains("WillDeclareWar): `unknown`"),
            "An unknown blocker is not a negative.");
        var unable = Pair(air, r => { Ready(r); var u = r.NuclearReadiness.Units[0];
            u.CanLaunch = false; u.FailureFlags = "SelectionDontHaveAbility"; });
        Assert(unable.Normal.Contains("build a Missile Silo") && unable.Wake.Contains("SelectionDontHaveAbility") &&
            unable.Wake.Contains("Own Missile Silos (0): none listed."), "Lost readiness facts.");
        Reject($"{air}:{FoggedNonAirportTile}", null, "CombatPreviewOutOfScope");
        TestDirectWakePreview();
    }

    private static void TestDirectWakePreview()
    {
        var v = BuildCombatView();
        v.Meta.BridgeVersion = "0.6.20";
        v.Military.ActiveBattles.Clear();
        var army = v.Military.OwnArmies.Single();
        army.Units.RemoveAt(1); army.UnitsTotalCount = 1;
        army.State = "Idle"; army.OwnCondition = new() { OwnRosterVerified = true };
        v.Map.ExploredHexTiles[0].VisibleArmyGuid = army.ArmyGuid;
        var enemy = v.Military.VisibleForeignArmies.Single();
        var adjacent = v.Map.ExploredHexTiles[1];
        adjacent.VisibilityState = "LiveVisible"; adjacent.VisibleArmyGuid = enemy.ArmyGuid;
        enemy.TileIndex = adjacent.TileIndex; enemy.Column = adjacent.Column; enemy.Row = adjacent.Row;
        string selector = System.Text.Json.JsonSerializer.Serialize(new { armyId = OwnArmyGuid.ToString(),
            targetArmyId = ForeignArmyGuid.ToString() });
        var p = new BattlePreviewDto { Succeeded = true, IsValid = true, EngineValid = true, IsFinished = false,
            RequestStatus = "Completed", TargetSelector = "targetArmyId", ResultFrame = BaseFrame,
            GameId = GameId, LoadId = LoadId, Turn = Turn, ViewerEmpireIndex = Seat, AttackerEmpireIndex = Seat,
            AttackerArmyGuid = OwnArmyGuid, AttackerTileIndex = army.TileIndex, AttackerPositionTileIndex = army.TileIndex,
            AttackerIsAdjacent = true, DefenderEmpireIndex = enemy.OwnerEmpireIndex, DefenderGuid = ForeignArmyGuid,
            DefenderKind = "Army", BattleTileIndex = enemy.TileIndex, BattleColumn = enemy.Column, BattleRow = enemy.Row,
            DirectPreviewStatus = "Confirmed", ApproachPreviewStatus = "Omitted",
            Attacker = new() { EmpireIndex = Seat, Units = { new() { EmpireIndex = Seat, ArmyGuid = OwnArmyGuid,
                UnitGuid = OwnUnitGuid, UnitDefinitionName = army.Units[0].DefinitionName, IsVisibleToViewer = true,
                TileIndex = army.TileIndex, Column = army.Column, Row = army.Row, GroupRole = "Attacker" } } },
            Defender = new() { EmpireIndex = enemy.OwnerEmpireIndex, Units = { new() { ArmyGuid = ForeignArmyGuid,
                EmpireIndex = enemy.OwnerEmpireIndex, GroupRole = "Defender", UnitDefinitionName = "SyntheticScout",
                IsVisibleToViewer = true, TileIndex = enemy.TileIndex, Column = enemy.Column, Row = enemy.Row } } } };
        PreviewVisibility.FinishGroup(p.Attacker, 1, 1, 7, 7m);
        PreviewVisibility.FinishGroup(p.Defender, 1, 1, 6, 6m);
        ToolProcessOutcome Read(bool wake) => ArchitectureUnitTests.ReadWakePreview283(v, selector, p, wake, false);
        foreach (bool? permitted in new bool?[] { true, false, null })
        {
            p.DirectOrderAllowed = p.BattleCreationAllowed = permitted;
            var ordinary = Read(false);
            var reply = Read(true);
            Assert(ordinary.Succeeded && reply.Succeeded, "Synthetic matchup not accepted.");
            if (permitted != true)
            {
                Assert(ordinary.Feedback == reply.Feedback && !reply.Feedback.Contains("call `attack`"), "Changed direct refusal.");
                continue;
            }
            string normal = ordinary.Feedback, current = reply.Feedback;
            int at = normal.IndexOf("[DirectEngagementPreview]", StringComparison.Ordinal);
            Assert(at > 0 && current.EndsWith(normal[at..], StringComparison.Ordinal) &&
                normal.Contains("call `attack`") && normal.Contains("`mode=move`") &&
                current.Contains("Native direct order check passed") && current.Contains("DirectOrderValid=true") &&
                current.Contains("Starting a new battle is unavailable in this reply.") && !current.Contains("call `attack`") &&
                !current.Contains("`mode=") && current.Length < normal.Length, "Direct result or mode hint drift.");
        }
        adjacent.VisibilityState = "Detected";
        Assert(!Read(true).Succeeded, "A hidden battle cell escaped the player boundary.");
    }
}
