using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class Round12FieldOpsAndPollingTests
{
    private sealed class ScriptedBridgeHandler : HttpMessageHandler
    {
        public readonly Queue<HttpResponseMessage> Replies = new();
        public readonly List<string> Requests = new();

        public void Add(object payload) =>
            Replies.Enqueue(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(payload)) });

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string path = request.RequestUri!.PathAndQuery;
            Requests.Add($"{request.Method} {path}");
            if (request.Method == HttpMethod.Get &&
                (path.Equals("/api/v1/match-rules", StringComparison.OrdinalIgnoreCase) ||
                 path.EndsWith("/live-rules", StringComparison.OrdinalIgnoreCase)))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            return Task.FromResult(Replies.Dequeue());
        }
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(typeof(Round12FieldOpsAndPollingTests).Assembly.Location) ?? string.Empty })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static EmpireCompleteHumanView BuildFieldView(int frame = 500, bool includeBattle = false)
    {
        const int seat = 1, foe = 2;
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = seat, GameId = "r12-game", LoadId = "r12-load", BridgeVersion = ArenaRelease.Current,
                Turn = 127, SandboxFrame = frame, IsAlive = true, WorldWidth = 12, WorldHeight = 10, NumberOfMajorEmpires = 4,
                KnownFameStandings = new() { new() { EmpireIndex = seat, IsSelf = true }, new() { EmpireIndex = foe } }
            },
            Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = 120, ExploredTileCount = 4, VisibleTileCount = 3 },
            Military = new MilitaryCompleteState()
        };
        for (int i = 0; i < 4; i++)
            v.Map.ExploredHexTiles.Add(new()
            {
                TileIndex = i, Column = i, Row = 0, TerrainType = "Plain", BattleUnitIndex = -1,
                MovementCost = null, BorderDistance = -1, VisibilityState = i == 3 ? "ExploredFogged" : "LiveVisible"
            });

        v.Military.OwnSquadrons.Add(new()
        {
            OwnerEmpireIndex = seat, SquadronGuid = 700, TileIndex = 0, Column = 0, Row = 0, SquadronState = "Idle",
            OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false, UnitCount = 2,
            Units = new()
            {
                new() { UnitGuid = 71, DefinitionName = "Fighter01", OwnAbilityTags = new() { "AirStrike", "Interceptor" },
                    HealthRatio = 1f, MovementRatio = 1f, MovementRatioExact = 1m,
                    Operations = new() { FlightState = "Idle", StrikeRadius = 3, BombardPerTurn = 2 } },
                new() { UnitGuid = 72, DefinitionName = "Bomber01", OwnAbilityTags = new() { "AirStrike" },
                    HealthRatio = 1f, MovementRatio = 1f, MovementRatioExact = 1m,
                    Operations = new() { FlightState = "Idle", StrikeRadius = 3, BombardPerTurn = 2 } }
            }
        });
        v.Military.OwnSquadrons.Add(new()
        {
            OwnerEmpireIndex = seat, SquadronGuid = 701, TileIndex = 1, Column = 1, Row = 0, SquadronState = "Idle",
            OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false, UnitCount = 1,
            Units = new()
            {
                new() { UnitGuid = 73, DefinitionName = "ThermonuclearMissile", OwnAbilityTags = new() { "MissileStrike", "NuclearStrike" },
                    HealthRatio = 1f, MovementRatio = 1f, MovementRatioExact = 1m, Operations = new() { FlightState = "Idle" } }
            }
        });
        v.Military.OwnArmies.Add(new()
        {
            OwnerEmpireIndex = seat, ArmyGuid = 33, TileIndex = 0, Column = 0, Row = 0, State = "Idle", IsLocked = false, UnitsTotalCount = 2,
            Units = new()
            {
                new() { UnitGuid = 31, DefinitionName = "Scout", HealthRatio = 1f, MovementRatio = 1f, MovementRatioExact = 1m, OwnCondition = new() },
                new() { UnitGuid = 32, DefinitionName = "SiegeArtillery", HealthRatio = 1f, MovementRatio = 1f, MovementRatioExact = 1m,
                    Operations = new() { BombardPerTurn = 2 }, OwnAbilityTags = new() { "Artillery" } }
            }
        });
        v.Military.VisibleForeignArmies.Add(new()
        {
            OwnerEmpireIndex = foe, ArmyGuid = 500, TileIndex = 2, Column = 2, Row = 0, HealthRatio = 1f, UnitsTotalCount = 2
        });
        v.Map.ExploredHexTiles[2].VisibleArmyGuid = 500;

        if (includeBattle)
        {
            v.Military.ActiveBattles.Add(new()
            {
                BattleGuid = 99, BattleState = "ContenderRound", IsAmbush = false, CurrentRound = 1, MaximumRoundCount = 3,
                AttackerEmpireIndex = seat, DefenderEmpireIndex = foe, EmpirePlayingIndex = seat,
                ViewerTurn = new()
                {
                    EmpireIndex = seat, PlayerControlEnabled = true, BattleState = "ContenderRound", ViewerRole = "Attacker",
                    ForceAIControl = false, CurrentTurn = 0, VisibleArenaTiles = new() { 0, 1, 2 },
                    VisibleFortifications = new() { new() { TileIndex = 2, EmpireIndex = foe, HealthRatio = 1f, VisibleGroupRole = "Defender" } }
                },
                Report = new()
                {
                    Available = true, RoundCount = 1, AttackerEmpireIndex = seat, DefenderEmpireIndex = foe,
                    Units = new()
                    {
                        new() { EmpireIndex = seat, UnitGuid = 44, BattleUnitGuid = 88, TileIndex = 0, Column = 0, Row = 0,
                            HealthRatio = 1f, BattleUnitState = "Deployed", IsVisibleToViewer = true, DefinitionName = "OwnInfantry" },
                        new() { EmpireIndex = foe, UnitGuid = 0, BattleUnitGuid = 0, TileIndex = 2, Column = 2, Row = 0,
                            HealthRatio = 1f, BattleUnitState = "Deployed", IsVisibleToViewer = true, DefinitionName = "EnemyLineInfantry" }
                    }
                }
            });
        }
        return v;
    }

    private static GameActionCommandDto StrikeCmd(string actionType, string id, ulong parent, ulong[] units, int tile = 2) =>
        new() { ActionId = id, ActionType = actionType, Parameters = StrikePreviewRules.Parameters(actionType, parent, units, tile) };

    private static GameActionResultDto BoundTicket(GameActionCommandDto cmd, string orderType) =>
        new() { ActionId = cmd.ActionId, ActionType = cmd.ActionType, OrderType = orderType, Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid" };

    private static void AddAirReport(EmpireCompleteHumanView v, char token, ulong squadronGuid = 700, params ulong[] unitIds)
    {
        string id = new string(token, 64);
        v.Military.ReportAcknowledgements.Add(new() { Action = "ack_bombardment", Phase = "AirStrike", TileIndex = 2, OwnParticipationVerified = true, Viewer = 1, Turn = v.Meta.Turn, ReportId = id });
        v.Military.OwnStrikeReports.Add(new() { Viewer = 1, AsInitiator = true, Action = "AirStrike", OwnFormation = squadronGuid, TileIndex = 2, OwnUnitIds = unitIds.Length > 0 ? unitIds.ToList() : new() { 71, 72 }, SourceReportId = id });
    }

    private static NuclearStrikeDto OwnNuclearRow(int turn, ulong? launcherGuid = 73, int tile = 2, bool? isCanceled = false) =>
        new() { InstigatorEmpireIndex = 1, TargetEmpireIndex = 2, TargetTileIndex = tile, TargetColumn = tile % 12, TargetRow = tile / 12, Radius = 2, TurnLaunched = turn, TurnToTrigger = turn + 1, OwnLauncherUnitGuid = launcherGuid, IsCanceled = isCanceled };

    public static void RunAll(Action<string, Action> Run, Action<bool, string> Assert)
    {
        Run("Round12-1: BUG 1.1 nuclear_strike verifies T+0 ActiveNuclearStrikes paired with launcher mission state or missile consumption", () =>
        {
            var before = BuildFieldView(500);
            var cmd = StrikeCmd("nuclear_strike", "nuke-1", 701, new ulong[] { 73 }, 2);
            var ticket = BoundTicket(cmd, "OrderNuclearStrike");

            // Case A: Real HUMANKIND T+0 — missile stays in OwnSquadrons until T+1; ActiveNuclearStrikes + FlightState=OnMission verifies.
            var afterOnMission = BuildFieldView(501);
            afterOnMission.Military.ActiveNuclearStrikes.Add(OwnNuclearRow(127, 73));
            afterOnMission.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701).Units[0].Operations.FlightState = "OnMission";
            var rA = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterOnMission);
            Assert(rA.Outcome == OrderOutcomeKind.Applied && rA.Feedback.Contains("launcher committed to mission", StringComparison.Ordinal),
                $"T+0 nuclear launch with ActiveNuclearStrikes + FlightState=OnMission must verify Applied, got {rA.Outcome}: {rA.Feedback}");

            // Case B: IsLockedByAirStrike transition verifies.
            var afterLocked = BuildFieldView(501);
            afterLocked.Military.ActiveNuclearStrikes.Add(OwnNuclearRow(127, 73));
            afterLocked.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701).IsLockedByAirStrike = true;
            var rB = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterLocked);
            Assert(rB.Outcome == OrderOutcomeKind.Applied, $"Nuclear launch with IsLockedByAirStrike transition must verify, got {rB.Outcome}.");

            // Case C (SR-20 SF-03): Null OwnLauncherUnitGuid with SquadronState=OnMission (unconsumed) stays PendingOrUnverified.
            var afterLegacy = BuildFieldView(501);
            afterLegacy.Military.ActiveNuclearStrikes.Add(OwnNuclearRow(127, null));
            afterLegacy.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701).SquadronState = "OnMission";
            var rC = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterLegacy);
            Assert(rC.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rC.Feedback.Contains("TargetProof=Unconfirmed", StringComparison.Ordinal),
                $"Nuclear launch with null OwnLauncherUnitGuid + unconsumed OnMission must stay PendingOrUnverified, got {rC.Outcome}: {rC.Feedback}");

            // Case C2 (SR-20 SF-03): Null OwnLauncherUnitGuid verifies only when no own row has a GUID, delta==+1, and missile is consumed.
            var afterLegacyConsumed = BuildFieldView(501);
            afterLegacyConsumed.Military.ActiveNuclearStrikes.Add(OwnNuclearRow(127, null));
            afterLegacyConsumed.Military.OwnSquadrons.RemoveAll(s => s.SquadronGuid == 701);
            var rC2 = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterLegacyConsumed);
            Assert(rC2.Outcome == OrderOutcomeKind.Applied &&
                   rC2.Feedback.Contains("OwnLauncherUnitGuid omitted", StringComparison.Ordinal),
                $"Null OwnLauncherUnitGuid with unique delta and consumed missile must verify Applied, got {rC2.Outcome}: {rC2.Feedback}");

            // Case D: Missile-consumed path + new ActiveNuclearStrikes still verifies.
            var afterConsumed = BuildFieldView(501);
            afterConsumed.Military.ActiveNuclearStrikes.Add(OwnNuclearRow(127, 73));
            afterConsumed.Military.OwnSquadrons.RemoveAll(s => s.SquadronGuid == 701);
            var rD = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterConsumed);
            Assert(rD.Outcome == OrderOutcomeKind.Applied && rD.Feedback.Contains("missile consumed", StringComparison.Ordinal),
                $"Nuclear launch with consumed missile must verify Applied, got {rD.Outcome}: {rD.Feedback}");

            // Case E: Primary OwnStrikeReport path still verifies.
            var afterReport = BuildFieldView(501);
            afterReport.Military.OwnStrikeReports.Add(new() { Viewer = 1, AsInitiator = true, Action = "NuclearStrike", OwnFormation = 701, TileIndex = 2, OwnUnitIds = new() { 73 } });
            var rE = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterReport);
            Assert(rE.Outcome == OrderOutcomeKind.Applied, $"Nuclear primary OwnStrikeReport must still verify, got {rE.Outcome}.");
        });

        Run("Round12-2: BUG 1.1 nuclear_strike rejects unchanged state, pre-existing/unrelated/canceled strikes, and unbound tickets", () =>
        {
            var before = BuildFieldView(500);
            var cmd = StrikeCmd("nuclear_strike", "nuke-neg", 701, new ulong[] { 73 }, 2);
            var ticket = BoundTicket(cmd, "OrderNuclearStrike");

            static bool IsPending(EmpireCompleteHumanView b, EmpireCompleteHumanView a, GameActionCommandDto c, GameActionResultDto t) =>
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, c, t, b, a).Outcome == OrderOutcomeKind.PendingOrUnverified;

            Assert(IsPending(before, BuildFieldView(501), cmd, ticket), "Unchanged nuclear view must remain PendingOrUnverified.");

            var sameFrame = BuildFieldView(500);
            sameFrame.Military.ActiveNuclearStrikes.Add(OwnNuclearRow(127, 73));
            sameFrame.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701).Units[0].Operations.FlightState = "OnMission";
            Assert(IsPending(before, sameFrame, cmd, ticket), "Same SandboxFrame must remain PendingOrUnverified.");

            var noRow = BuildFieldView(501);
            noRow.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701).Units[0].Operations.FlightState = "OnMission";
            Assert(IsPending(before, noRow, cmd, ticket), "Launcher OnMission without ActiveNuclearStrikes must remain PendingOrUnverified.");

            var unchangedLauncher = BuildFieldView(501);
            unchangedLauncher.Military.ActiveNuclearStrikes.Add(OwnNuclearRow(127, 73));
            Assert(IsPending(before, unchangedLauncher, cmd, ticket), "New ActiveNuclearStrikes with unchanged launcher must remain PendingOrUnverified.");
            unchangedLauncher.Military.ActiveNuclearStrikes[0].OwnLauncherUnitGuid = null;
            Assert(IsPending(before, unchangedLauncher, cmd, ticket), "Null-GUID ActiveNuclearStrikes with unchanged launcher must remain PendingOrUnverified.");

            var beforeWithExisting = BuildFieldView(500);
            beforeWithExisting.Military.ActiveNuclearStrikes.Add(OwnNuclearRow(127, 73));
            var afterDup = BuildFieldView(501);
            afterDup.Military.ActiveNuclearStrikes.Add(OwnNuclearRow(127, 73));
            afterDup.Military.ActiveNuclearStrikes.Add(OwnNuclearRow(127, 73));
            afterDup.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701).Units[0].Operations.FlightState = "OnMission";
            Assert(IsPending(beforeWithExisting, afterDup, cmd, ticket), "Pre-existing launch for same launcher must remain PendingOrUnverified.");

            foreach (Action<NuclearStrikeDto> mutate in new Action<NuclearStrikeDto>[]
            {
                r => r.OwnLauncherUnitGuid = 999UL,
                r => r.InstigatorEmpireIndex = 2,
                r => { r.TargetTileIndex = 1; r.TargetColumn = 1; },
                r => r.IsCanceled = true,
                r => r.TurnLaunched = 126,
                r => r.TurnToTrigger = 126
            })
            {
                var afterBad = BuildFieldView(501);
                var row = OwnNuclearRow(127, 73);
                mutate(row);
                afterBad.Military.ActiveNuclearStrikes.Add(row);
                afterBad.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701).Units[0].Operations.FlightState = "OnMission";
                Assert(IsPending(before, afterBad, cmd, ticket), "Mismatched/canceled/foreign nuclear row must remain PendingOrUnverified.");
            }

            var goodAfter = BuildFieldView(501);
            goodAfter.Military.ActiveNuclearStrikes.Add(OwnNuclearRow(127, 73));
            goodAfter.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701).Units[0].Operations.FlightState = "OnMission";
            foreach (Action<GameActionResultDto> breakTicket in new Action<GameActionResultDto>[]
            {
                t => t.OrderType = "OrderMissileStrike", t => t.PostOrderResponse = "Invalid", t => t.ActionId = "other", t => t.IsTimeout = true
            })
            {
                var badTicket = BoundTicket(cmd, "OrderNuclearStrike");
                breakTicket(badTicket);
                Assert(IsPending(before, goodAfter, cmd, badTicket), "Unbound ticket must never confirm nuclear_strike.");
            }
        });

        Run("Round12-3: BUG 1.2 air_strike, missile_strike, and artillery_strike verify strict secondary evidence when no OwnStrikeReport exists", () =>
        {
            var airBefore = BuildFieldView(500, includeBattle: true);
            var airCmd = StrikeCmd("air_strike", "air-sec", 700, new ulong[] { 71, 72 }, 2);
            var airTicket = BoundTicket(airCmd, "OrderCreateAirStrike");

            // SR-15 P0-03 (A02) / N04: HasSecondaryAirStrikeEvidence still classifies all 9 observations for polling/diagnostics,
            // while VerifySimulationStateDiffOutcome NEVER promotes air_strike to Applied without a target-bound + unit-set-exact report.
            void AssertSecondaryOnlyUnverified(EmpireCompleteHumanView bView, EmpireCompleteHumanView aView, string expectedDetail, string label)
            {
                bool hasSec = SimulationOrderToolHandler.HasSecondaryAirStrikeEvidence(
                    1, bView, aView, airCmd, airTicket, 700, new ulong[] { 71, 72 }, 2, out string secDetail);
                var outcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, airCmd, airTicket, bView, aView);
                Assert(hasSec && secDetail.Contains(expectedDetail, StringComparison.Ordinal) &&
                       outcome.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                       outcome.Feedback.Contains("NativeAccepted=Valid/Valid", StringComparison.Ordinal) &&
                       outcome.Feedback.Contains("TargetProof=Unconfirmed", StringComparison.Ordinal) &&
                       outcome.Feedback.Contains("ObservedMpSpent=", StringComparison.Ordinal),
                    $"{label}: expected HasSecondary({expectedDetail}) + PendingOrUnverified, got hasSec={hasSec} ({secDetail}) | {outcome.Outcome}: {outcome.Feedback}");
            }

            // 1. All selected aircraft consumed MP (active-battle strike without report).
            var airMp = BuildFieldView(501, includeBattle: true);
            foreach (var u in airMp.Military.OwnSquadrons.Single(s => s.SquadronGuid == 700).Units) { u.MovementRatio = 0.5f; u.MovementRatioExact = 0.5m; }
            AssertSecondaryOnlyUnverified(airBefore, airMp, "consumed mission movement", "Air strike MP drop");

            // 2. Partial interception shot-down (unit 71 lost, unit 72 survives).
            var airShot = BuildFieldView(501, includeBattle: true);
            var sqShot = airShot.Military.OwnSquadrons.Single(s => s.SquadronGuid == 700);
            sqShot.Units.RemoveAll(u => u.UnitGuid == 71);
            sqShot.UnitCount = 1;
            AssertSecondaryOnlyUnverified(airBefore, airShot, "1 of 2", "Partial aircraft loss");

            // 3. Full interception wipe (both aircraft shot down, squadron removed).
            var airWiped = BuildFieldView(501, includeBattle: true);
            airWiped.Military.OwnSquadrons.RemoveAll(s => s.SquadronGuid == 700);
            AssertSecondaryOnlyUnverified(airBefore, airWiped, "all 2", "Full squadron wipe");

            // 4. Dogfight own aircraft HP damage.
            var airDamaged = BuildFieldView(501, includeBattle: true);
            airDamaged.Military.OwnSquadrons.Single(s => s.SquadronGuid == 700).Units[0].HealthRatio = 0.6f;
            AssertSecondaryOnlyUnverified(airBefore, airDamaged, "combat damage", "Own aircraft dogfight HP drop");

            // 5. Active battle redacted enemy unit took HP damage at target tile 2.
            var airBattleHit = BuildFieldView(501, includeBattle: true);
            airBattleHit.Military.ActiveBattles[0].Report.Units[1].HealthRatio = 0.45f;
            AssertSecondaryOnlyUnverified(airBefore, airBattleHit, "battle target took health damage", "Active battle target HP drop");

            // 6. Active battle target killed (IsDead=true).
            var airBattleKill = BuildFieldView(501, includeBattle: true);
            airBattleKill.Military.ActiveBattles[0].Report.Units[1].IsDead = true;
            AssertSecondaryOnlyUnverified(airBefore, airBattleKill, "battle target killed", "Active battle target kill");

            // 7. Active battle fortification damaged at target tile 2.
            var airFortHit = BuildFieldView(501, includeBattle: true);
            airFortHit.Military.ActiveBattles[0].ViewerTurn.VisibleFortifications[0].HealthRatio = 0.5f;
            AssertSecondaryOnlyUnverified(airBefore, airFortHit, "fortification damaged", "Battle fortification damage");

            // 8. Visible foreign army took HP damage (same GUID still live visible).
            var airForeignDmg = BuildFieldView(501);
            airForeignDmg.Military.VisibleForeignArmies[0].HealthRatio = 0.65f;
            AssertSecondaryOnlyUnverified(BuildFieldView(500), airForeignDmg, "foreign army took health damage", "Visible foreign army HP drop");

            // 9. Visible foreign squadron lost aircraft at target tile 2.
            var sqBefore = BuildFieldView(500);
            sqBefore.Military.VisibleForeignSquadrons.Add(new() { OwnerEmpireIndex = 2, SquadronGuid = 888, TileIndex = 2, Column = 2, Row = 0, UnitCount = 2, HealthRatio = 1f });
            sqBefore.Map.ExploredHexTiles[2].VisibleSquadronGuid = 888;
            var sqAfter = BuildFieldView(501);
            sqAfter.Military.VisibleForeignSquadrons.Add(new() { OwnerEmpireIndex = 2, SquadronGuid = 888, TileIndex = 2, Column = 2, Row = 0, UnitCount = 1, HealthRatio = 1f });
            sqAfter.Map.ExploredHexTiles[2].VisibleSquadronGuid = 888;
            AssertSecondaryOnlyUnverified(sqBefore, sqAfter, "foreign squadron lost aircraft", "Visible foreign squadron loss");

            // --- missile_strike secondary evidence ---
            var misBefore = BuildFieldView(500, includeBattle: true);
            var misCmd = StrikeCmd("missile_strike", "mis-sec", 701, new ulong[] { 73 }, 2);
            var misTicket = BoundTicket(misCmd, "OrderMissileStrike");

            var misConsumed = BuildFieldView(501, includeBattle: true);
            misConsumed.Military.OwnSquadrons.RemoveAll(s => s.SquadronGuid == 701);
            var rMisConsumed = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, misCmd, misTicket, misBefore, misConsumed);
            Assert(rMisConsumed.Outcome == OrderOutcomeKind.Applied && rMisConsumed.Feedback.Contains("consumed", StringComparison.Ordinal),
                $"Missile consumption must verify Applied, got {rMisConsumed.Outcome}: {rMisConsumed.Feedback}");

            var siloBefore = BuildFieldView(500);
            var silo = siloBefore.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701);
            silo.Units.Add(new() { UnitGuid = 74, DefinitionName = "CruiseMissile", HealthRatio = 1f, Operations = new() { FlightState = "Idle" } });
            silo.UnitCount = 2;
            var siloAfter = BuildFieldView(501);
            var siloA = siloAfter.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701);
            siloA.Units[0].UnitGuid = 74;
            siloA.UnitCount = 1;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, misCmd, misTicket, siloBefore, siloAfter).Outcome == OrderOutcomeKind.Applied,
                "Multi-unit silo missile consumption must verify Applied.");

            // SR-20 SF-01: OnMission without consumption or matching OwnStrikeReport stays PendingOrUnverified.
            var misOnMission = BuildFieldView(501, includeBattle: true);
            misOnMission.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701).Units[0].Operations.FlightState = "OnMission";
            var rMisMission = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, misCmd, misTicket, misBefore, misOnMission);
            Assert(rMisMission.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rMisMission.Feedback.Contains("TargetProof=Unconfirmed", StringComparison.Ordinal),
                $"Missile OnMission without consumption/report must stay PendingOrUnverified, got {rMisMission.Outcome}: {rMisMission.Feedback}");

            // --- artillery_strike secondary evidence (SR-20 SF-02: MP drop, Bombarding, and target HP drop stay PendingOrUnverified) ---
            var artBefore = BuildFieldView(500, includeBattle: true);
            var artCmd = StrikeCmd("artillery_strike", "art-sec", 33, new ulong[] { 32 }, 2);
            var artTicket = BoundTicket(artCmd, "OrderArtilleryStrike");

            var artMp = BuildFieldView(501, includeBattle: true);
            var artU = artMp.Military.OwnArmies.Single(a => a.ArmyGuid == 33).Units.Single(u => u.UnitGuid == 32);
            artU.MovementRatio = 0.5f;
            artU.MovementRatioExact = 0.5m;
            var rArtMp = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, artCmd, artTicket, artBefore, artMp);
            Assert(rArtMp.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rArtMp.Feedback.Contains("TargetProof=Unconfirmed", StringComparison.Ordinal) &&
                   rArtMp.Feedback.Contains("ObservedMpSpent=", StringComparison.Ordinal),
                $"Artillery MP drop alone must stay PendingOrUnverified, got {rArtMp.Outcome}: {rArtMp.Feedback}");

            var artBombarding = BuildFieldView(501, includeBattle: true);
            artBombarding.Military.OwnArmies.Single(a => a.ArmyGuid == 33).State = "Bombarding";
            var rArtState = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, artCmd, artTicket, artBefore, artBombarding);
            Assert(rArtState.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rArtState.Feedback.Contains("TargetProof=Unconfirmed", StringComparison.Ordinal) &&
                   rArtState.Feedback.Contains("Bombarding", StringComparison.Ordinal),
                $"Artillery Bombarding state alone must stay PendingOrUnverified, got {rArtState.Outcome}: {rArtState.Feedback}");

            var artBattleHit = BuildFieldView(501, includeBattle: true);
            artBattleHit.Military.ActiveBattles[0].Report.Units[1].HealthRatio = 0.4f;
            var rArtBattle = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, artCmd, artTicket, artBefore, artBattleHit);
            Assert(rArtBattle.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rArtBattle.Feedback.Contains("TargetProof=Unconfirmed", StringComparison.Ordinal) &&
                   rArtBattle.Feedback.Contains("visible target delta", StringComparison.Ordinal),
                $"Artillery active-battle HP drop alone must stay PendingOrUnverified, got {rArtBattle.Outcome}: {rArtBattle.Feedback}");
        });

        Run("Round12-4: BUG 1.2 rejects unchanged views, OnMission-only air state, vanished armies, fogged targets, and ambiguous reports", () =>
        {
            var airBefore = BuildFieldView(500, includeBattle: true);
            var airCmd = StrikeCmd("air_strike", "air-neg", 700, new ulong[] { 71, 72 }, 2);
            var airTicket = BoundTicket(airCmd, "OrderCreateAirStrike");

            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, airCmd, airTicket, airBefore, BuildFieldView(501, includeBattle: true)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Unchanged air_strike must stay PendingOrUnverified.");

            // Preserves AirMission19Tests contract: OnMission + IsLockedByAirStrike alone with unchanged MP/HP/roster/targets stays PendingOrUnverified.
            var airBusyOnly = BuildFieldView(501, includeBattle: true);
            var busySq = airBusyOnly.Military.OwnSquadrons.Single(s => s.SquadronGuid == 700);
            busySq.SquadronState = "OnMission";
            busySq.IsLockedByAirStrike = true;
            foreach (var u in busySq.Units) u.Operations.FlightState = "OnMission";
            var rBusy = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, airCmd, airTicket, airBefore, airBusyOnly);
            Assert(rBusy.Outcome == OrderOutcomeKind.PendingOrUnverified && rBusy.Feedback.Contains("Do not resubmit automatically", StringComparison.Ordinal),
                $"Busy-only air_strike must stay PendingOrUnverified with non-retry hint, got {rBusy.Outcome}: {rBusy.Feedback}");

            // Vanished foreign army alone never implies hit (preserves FieldOperationTests).
            var airVanished = BuildFieldView(501);
            airVanished.Military.VisibleForeignArmies.Clear();
            airVanished.Map.ExploredHexTiles[2].VisibleArmyGuid = 0;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, airCmd, airTicket, BuildFieldView(500), airVanished).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Vanished foreign army alone must stay PendingOrUnverified.");

            // Fogged target in after (anti-leak): even if battle HP dropped, fogged target cannot confirm when aircraft unchanged.
            var airFogged = BuildFieldView(501, includeBattle: true);
            airFogged.Map.ExploredHexTiles[2].VisibilityState = "ExploredFogged";
            airFogged.Military.ActiveBattles[0].Report.Units[1].HealthRatio = 0.2f;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, airCmd, airTicket, airBefore, airFogged).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Fogged target tile must never provide secondary strike proof.");

            // Competing ambiguous reports block secondary verification even when aircraft MP dropped.
            var airAmbig = BuildFieldView(501, includeBattle: true);
            foreach (var u in airAmbig.Military.OwnSquadrons.Single(s => s.SquadronGuid == 700).Units) u.MovementRatioExact = 0.5m;
            AddAirReport(airAmbig, 'A');
            AddAirReport(airAmbig, 'B');
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, airCmd, airTicket, airBefore, airAmbig).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Competing ambiguous air reports must block secondary Applied verdict.");

            // Partial MP drop (only 1 of 2 selected aircraft spent MP) with no HP/target delta stays PendingOrUnverified.
            var airHalfMp = BuildFieldView(501, includeBattle: true);
            airHalfMp.Military.OwnSquadrons.Single(s => s.SquadronGuid == 700).Units[0].MovementRatioExact = 0.5m;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, airCmd, airTicket, airBefore, airHalfMp).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Single-aircraft MP drop on a 2-aircraft order must not verify without other proof.");

            // Relocated aircraft (moved to squadron 701) must not count as shot down.
            var airReloc = BuildFieldView(501);
            var sq0 = airReloc.Military.OwnSquadrons.Single(s => s.SquadronGuid == 700);
            var sq1 = airReloc.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701);
            var moved = sq0.Units[0];
            sq0.Units.RemoveAt(0); sq0.UnitCount = 1;
            sq1.Units.Add(moved); sq1.UnitCount = 2;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, airCmd, airTicket, BuildFieldView(500), airReloc).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Relocated aircraft must never be mistaken for shot-down evidence.");

            // missile_strike unchanged or relocated stays PendingOrUnverified.
            var misCmd = StrikeCmd("missile_strike", "mis-neg", 701, new ulong[] { 73 }, 2);
            var misTicket = BoundTicket(misCmd, "OrderMissileStrike");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, misCmd, misTicket, BuildFieldView(500), BuildFieldView(501)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Unchanged missile_strike must stay PendingOrUnverified.");
            var misReloc = BuildFieldView(501);
            var mUnit = misReloc.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701).Units[0];
            misReloc.Military.OwnSquadrons.RemoveAll(s => s.SquadronGuid == 701);
            var destSq = misReloc.Military.OwnSquadrons.Single(s => s.SquadronGuid == 700);
            destSq.Units.Add(mUnit); destSq.UnitCount = 3;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, misCmd, misTicket, BuildFieldView(500), misReloc).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Relocated missile must never count as consumed.");

            // artillery_strike unchanged, fogged target, or missing artillery unit stays PendingOrUnverified.
            var artBefore = BuildFieldView(500, includeBattle: true);
            var artCmd = StrikeCmd("artillery_strike", "art-neg", 33, new ulong[] { 32 }, 2);
            var artTicket = BoundTicket(artCmd, "OrderArtilleryStrike");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, artCmd, artTicket, artBefore, BuildFieldView(501, includeBattle: true)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Unchanged artillery_strike must stay PendingOrUnverified.");
            var artFogged = BuildFieldView(501, includeBattle: true);
            artFogged.Map.ExploredHexTiles[2].VisibilityState = "ExploredFogged";
            artFogged.Military.ActiveBattles[0].Report.Units[1].HealthRatio = 0.2f;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, artCmd, artTicket, artBefore, artFogged).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Fogged artillery target must never confirm when battery is unchanged.");
            var artMissingUnit = BuildFieldView(501, includeBattle: true);
            artMissingUnit.Military.OwnArmies.Single(a => a.ArmyGuid == 33).Units.RemoveAll(u => u.UnitGuid == 32);
            artMissingUnit.Military.ActiveBattles[0].Report.Units[1].HealthRatio = 0.2f;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, artCmd, artTicket, artBefore, artMissingUnit).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Missing artillery unit must never confirm from target damage alone.");
        });

        Run("Round12-5: BUG 1.4 PollAirMissionAsync and PollStrikeMissionAsync settle air, missile, and artillery missions cleanly without hanging", () =>
        {
            // A. PollAirMissionAsync: active-battle air_strike (lag -> OnMission -> Idle + MP drop, zero report).
            {
                var before = BuildFieldView(500, includeBattle: true);
                var flying = BuildFieldView(501, includeBattle: true);
                var fSq = flying.Military.OwnSquadrons.Single(s => s.SquadronGuid == 700);
                fSq.SquadronState = "OnMission"; fSq.IsLockedByAirStrike = true;
                foreach (var u in fSq.Units) { u.Operations.FlightState = "OnMission"; u.MovementRatioExact = 0.5m; }
                var landed = BuildFieldView(502, includeBattle: true);
                foreach (var u in landed.Military.OwnSquadrons.Single(s => s.SquadronGuid == 700).Units) { u.MovementRatio = 0.5f; u.MovementRatioExact = 0.5m; }
                var cmd = StrikeCmd("air_strike", "poll-air-sec", 700, new ulong[] { 71, 72 }, 2);
                var ticket = BoundTicket(cmd, "OrderCreateAirStrike");
                int reads = 0;
                var (view, conflict) = SimulationOrderToolHandler.PollAirMissionAsync(before, BuildFieldView(500, includeBattle: true), cmd, ticket, 700,
                    (_, _) => Task.FromResult(++reads == 1 ? flying : landed), () => false, CancellationToken.None).GetAwaiter().GetResult();
                var pollOutcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, view);
                Assert(reads == 2 && ReferenceEquals(view, landed) && !conflict && ticket.ObservedAirReport == null &&
                       pollOutcome.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                       pollOutcome.Feedback.Contains("TargetProof=Unconfirmed", StringComparison.Ordinal) &&
                       pollOutcome.Feedback.Contains("ObservedMpSpent=", StringComparison.Ordinal),
                    $"PollAirMissionAsync should wait through OnMission and keep unconfirmed MP drop PendingOrUnverified (reads={reads}, conflict={conflict}, outcome={pollOutcome.Outcome}, feedback={pollOutcome.Feedback}).");
            }

            // B. PollAirMissionAsync: mid-flight primary report survives return, and competing reports flag conflict.
            {
                var before = BuildFieldView(500);
                var mid = BuildFieldView(501);
                mid.Military.OwnSquadrons[0].IsLockedByAirStrike = true;
                AddAirReport(mid, 'A');
                var done = BuildFieldView(502);
                var cmd = StrikeCmd("air_strike", "poll-air-rpt", 700, new ulong[] { 71, 72 }, 2);
                var ticket = BoundTicket(cmd, "OrderCreateAirStrike");
                int reads = 0;
                var (view, conflict) = SimulationOrderToolHandler.PollAirMissionAsync(before, mid, cmd, ticket, 700,
                    (_, _) => { reads++; return Task.FromResult(done); }, () => false, CancellationToken.None).GetAwaiter().GetResult();
                Assert(reads == 1 && ReferenceEquals(view, done) && !conflict && ticket.ObservedAirReport?.ObservedAtFrame == 501,
                    "PollAirMissionAsync must retain unique mid-flight ObservedAirReport across return.");

                var ticketConflict = BoundTicket(cmd, "OrderCreateAirStrike");
                var doneConflict = BuildFieldView(502);
                AddAirReport(doneConflict, 'B');
                var (_, hasConflict) = SimulationOrderToolHandler.PollAirMissionAsync(before, mid, cmd, ticketConflict, 700,
                    (_, _) => Task.FromResult(doneConflict), () => false, CancellationToken.None).GetAwaiter().GetResult();
                Assert(hasConflict && ticketConflict.ObservedAirReport == null,
                    "Competing reports during PollAirMissionAsync must set ReportConflict=true and clear ObservedAirReport.");
            }

            // C. PollAirMissionAsync: unchanged frames exit cleanly after 2 newer frames instead of hanging 12s.
            {
                var before = BuildFieldView(500);
                var cmd = StrikeCmd("air_strike", "poll-air-idle", 700, new ulong[] { 71, 72 }, 2);
                var ticket = BoundTicket(cmd, "OrderCreateAirStrike");
                int reads = 0;
                var (view, conflict) = SimulationOrderToolHandler.PollAirMissionAsync(before, BuildFieldView(500), cmd, ticket, 700,
                    (_, _) => Task.FromResult(BuildFieldView(500 + (++reads))), () => false, CancellationToken.None).GetAwaiter().GetResult();
                Assert(reads == 2 && !conflict && view.Meta.SandboxFrame == 502 &&
                       SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, view).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"Unchanged air_strike polling must bound cleanly at 2 newer frames, got reads={reads} frame={view.Meta.SandboxFrame}.");
            }

            // D. PollStrikeMissionAsync for artillery_strike (same-frame lag -> Bombarding -> Idle + matching OwnStrikeReport).
            {
                var before = BuildFieldView(500, includeBattle: true);
                var bombarding = BuildFieldView(501, includeBattle: true);
                bombarding.Military.OwnArmies.Single(a => a.ArmyGuid == 33).State = "Bombarding";
                var settled = BuildFieldView(502, includeBattle: true);
                var u = settled.Military.OwnArmies.Single(a => a.ArmyGuid == 33).Units.Single(x => x.UnitGuid == 32);
                u.MovementRatio = 0.5f; u.MovementRatioExact = 0.5m;
                string artRptId = new string('D', 64);
                settled.Military.ReportAcknowledgements.Add(new() { Action = "ack_bombardment", Phase = "ArtilleryStrike", TileIndex = 2, OwnParticipationVerified = true, Viewer = 1, Turn = settled.Meta.Turn, ReportId = artRptId });
                settled.Military.OwnStrikeReports.Add(new() { Viewer = 1, AsInitiator = true, Action = "ArtilleryStrike", OwnFormation = 33, TileIndex = 2, OwnUnitIds = new() { 32 }, SourceReportId = artRptId });
                Assert(SimulationOrderToolHandler.ResolvingArtilleryMission(bombarding, 33) &&
                       !SimulationOrderToolHandler.ResolvingArtilleryMission(settled, 33),
                    "ResolvingArtilleryMission must track Army.State==Bombarding accurately.");

                var cmd = StrikeCmd("artillery_strike", "poll-art", 33, new ulong[] { 32 }, 2);
                var ticket = BoundTicket(cmd, "OrderArtilleryStrike");
                int reads = 0;
                var view = SimulationOrderToolHandler.PollStrikeMissionAsync(1, cmd, ticket, before, BuildFieldView(500, includeBattle: true),
                    v => SimulationOrderToolHandler.ResolvingArtilleryMission(v, 33),
                    (_, _) => Task.FromResult(++reads == 1 ? bombarding : settled), () => false, CancellationToken.None).GetAwaiter().GetResult();
                Assert(reads == 2 && ReferenceEquals(view, settled) &&
                       SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, view).Outcome == OrderOutcomeKind.Applied,
                    $"PollStrikeMissionAsync for artillery_strike must settle through Bombarding to Applied on matching report (reads={reads}).");
            }

            // E. PollStrikeMissionAsync for missile_strike (lag -> OnMission -> consumed).
            {
                var before = BuildFieldView(500);
                var inFlight = BuildFieldView(501);
                inFlight.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701).IsLockedByAirStrike = true;
                var gone = BuildFieldView(502);
                gone.Military.OwnSquadrons.RemoveAll(s => s.SquadronGuid == 701);
                var cmd = StrikeCmd("missile_strike", "poll-mis", 701, new ulong[] { 73 }, 2);
                var ticket = BoundTicket(cmd, "OrderMissileStrike");
                int reads = 0;
                var view = SimulationOrderToolHandler.PollStrikeMissionAsync(1, cmd, ticket, before, BuildFieldView(500),
                    v => SimulationOrderToolHandler.ResolvingMission(v, 701),
                    (_, _) => Task.FromResult(++reads == 1 ? inFlight : gone), () => false, CancellationToken.None).GetAwaiter().GetResult();
                Assert(reads == 2 && ReferenceEquals(view, gone) &&
                       SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, view).Outcome == OrderOutcomeKind.Applied,
                    $"PollStrikeMissionAsync for missile_strike must settle through OnMission to consumed Applied (reads={reads}).");
            }
        });

        Run("Round12-6: BUG 1.4 fast field/air/ack next-frame polling and end-to-end ExecuteAsync artillery polling", () =>
        {
            foreach (string fastOp in new[]
            {
                "ack_battle_aftermath", "ack_bombardment", "ack_air_strike_start", "ack_air_strike_result",
                "ack_artillery_strike_start", "ack_artillery_strike_result", "cut_forest", "ransack_tile", "use_settler_ability",
                "cancel_army_movement", "cancel_army_action", "fly_squadron", "toggle_squadron_patrol", "merge_squadron",
                "split_squadron", "use_airport", "create_army_decoy", "watch_city"
            })
                Assert(SimulationOrderToolHandler.IsFastFieldOrAckNextFrameOrder(fastOp), $"Expected {fastOp} to use fast next-frame evidence polling.");

            foreach (string nonFast in new[] { "air_strike", "missile_strike", "artillery_strike", "nuclear_strike", "disband_air_units", "move_army" })
                Assert(!SimulationOrderToolHandler.IsFastFieldOrAckNextFrameOrder(nonFast), $"Expected {nonFast} to remain outside fast next-frame polling.");

            // 1. PollFastNextFrameEvidenceAsync for nuclear_strike across same-frame lag (500 -> 500 -> 501).
            {
                var before = BuildFieldView(500);
                var after = BuildFieldView(501);
                after.Military.ActiveNuclearStrikes.Add(OwnNuclearRow(127, 73));
                after.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701).Units[0].Operations.FlightState = "OnMission";
                var cmd = StrikeCmd("nuclear_strike", "fast-nuke", 701, new ulong[] { 73 }, 2);
                var ticket = BoundTicket(cmd, "OrderNuclearStrike");
                int reads = 0;
                var final = SimulationOrderToolHandler.PollFastNextFrameEvidenceAsync(1, cmd, ticket, before, BuildFieldView(500),
                    (_, _) => Task.FromResult(++reads == 1 ? BuildFieldView(500) : after), () => false, CancellationToken.None).GetAwaiter().GetResult();
                Assert(reads == 2 && ReferenceEquals(final, after) &&
                       SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, final).Outcome == OrderOutcomeKind.Applied,
                    $"Fast nuclear_strike polling must clear same-frame lag and confirm Applied (reads={reads}).");
            }

            // 2. PollFastNextFrameEvidenceAsync for ack_air_strike_result across same-frame lag.
            {
                string reportId = new string('C', 64);
                PendingReportAck AckRow() => new() { Viewer = 1, Turn = 127, Action = "ack_air_strike_result", Phase = "ResultAcknowledge", TileIndex = 2, OwnParticipationVerified = true, ReportId = reportId };
                var before = BuildFieldView(500); before.Military.ReportAcknowledgements.Add(AckRow());
                var lag = BuildFieldView(500); lag.Military.ReportAcknowledgements.Add(AckRow());
                var cleared = BuildFieldView(501);
                var cmd = new GameActionCommandDto { ActionId = "fast-ack", ActionType = "ack_air_strike_result", Parameters = new() { ["reportId"] = reportId } };
                var ticket = BoundTicket(cmd, "OrderAirStrikeResultAcknowledge");
                int reads = 0;
                var final = SimulationOrderToolHandler.PollFastNextFrameEvidenceAsync(1, cmd, ticket, before, lag,
                    (_, _) => { reads++; return Task.FromResult(cleared); }, () => false, CancellationToken.None).GetAwaiter().GetResult();
                Assert(reads == 1 && ReferenceEquals(final, cleared) &&
                       SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, final).Outcome == OrderOutcomeKind.Applied,
                    $"Fast ack_air_strike_result polling must verify Applied once next frame clears report (reads={reads}).");
            }

            // 3. PollFastNextFrameEvidenceAsync for cut_forest and ransack_tile across same-frame lag.
            {
                var before = BuildFieldView(500);
                var cutAfter = BuildFieldView(501);
                cutAfter.Military.OwnArmies.Single(a => a.ArmyGuid == 33).State = "CuttingForest";
                var cutCmd = new GameActionCommandDto { ActionId = "fast-cut", ActionType = "cut_forest", Parameters = new() { ["armyGuid"] = "33", ["tileIndex"] = "0", ["stop"] = "false" } };
                var cutTicket = BoundTicket(cutCmd, "OrderCutForest");
                int cutReads = 0;
                var cutFinal = SimulationOrderToolHandler.PollFastNextFrameEvidenceAsync(1, cutCmd, cutTicket, before, BuildFieldView(500),
                    (_, _) => { cutReads++; return Task.FromResult(cutAfter); }, () => false, CancellationToken.None).GetAwaiter().GetResult();
                Assert(cutReads == 1 && SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cutCmd, cutTicket, before, cutFinal).Outcome == OrderOutcomeKind.Applied,
                    $"Fast cut_forest polling must confirm CuttingForest on next frame (reads={cutReads}).");

                var ransackAfter = BuildFieldView(501);
                ransackAfter.Military.OwnArmies.Single(a => a.ArmyGuid == 33).State = "Ransacking";
                ransackAfter.Military.ActiveRansacks.Add(new() { ArmyGuid = 33, ArmyEmpireIndex = 1, TargetEmpireIndex = 2, TileIndex = 0, Column = 0, Row = 0, InitialDuration = 3, RemainingTurns = 3 });
                var rCmd = new GameActionCommandDto { ActionId = "fast-ransack", ActionType = "ransack_tile", Parameters = new() { ["armyGuid"] = "33", ["tileIndex"] = "0", ["stop"] = "false" } };
                var rTicket = BoundTicket(rCmd, "OrderRansack");
                int rReads = 0;
                var rFinal = SimulationOrderToolHandler.PollFastNextFrameEvidenceAsync(1, rCmd, rTicket, before, BuildFieldView(500),
                    (_, _) => { rReads++; return Task.FromResult(ransackAfter); }, () => false, CancellationToken.None).GetAwaiter().GetResult();
                Assert(rReads == 1 && SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, rCmd, rTicket, before, rFinal).Outcome == OrderOutcomeKind.Applied,
                    $"Fast ransack_tile polling must confirm Ransacking on next frame (reads={rReads}).");
            }

            // 4. Unchanged fast op bounds cleanly after 2 newer unverified frames (never rubber-stamps).
            {
                var before = BuildFieldView(500);
                var cmd = StrikeCmd("nuclear_strike", "fast-nuke-unchanged", 701, new ulong[] { 73 }, 2);
                var ticket = BoundTicket(cmd, "OrderNuclearStrike");
                int reads = 0;
                var final = SimulationOrderToolHandler.PollFastNextFrameEvidenceAsync(1, cmd, ticket, before, BuildFieldView(500),
                    (_, _) => Task.FromResult(BuildFieldView(500 + (++reads))), () => false, CancellationToken.None).GetAwaiter().GetResult();
                Assert(reads == 2 && final.Meta.SandboxFrame == 502 &&
                       SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, final).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"Unchanged fast op must bound cleanly at 2 newer frames as PendingOrUnverified (reads={reads}).");
            }

            // 5. End-to-end SimulationOrderToolHandler.ExecuteAsync for artillery_strike (requires matching OwnStrikeReport per SR-20 SF-02).
            {
                var v0 = BuildFieldView(500);
                var vLag = BuildFieldView(500);
                var vBombarding = BuildFieldView(501);
                vBombarding.Military.OwnArmies.Single(a => a.ArmyGuid == 33).State = "Bombarding";
                var vSettled = BuildFieldView(502);
                var settledUnit = vSettled.Military.OwnArmies.Single(a => a.ArmyGuid == 33).Units.Single(u => u.UnitGuid == 32);
                settledUnit.MovementRatio = 0.5f; settledUnit.MovementRatioExact = 0.5m;
                string e2eArtRptId = new string('E', 64);
                vSettled.Military.ReportAcknowledgements.Add(new() { Action = "ack_bombardment", Phase = "ArtilleryStrike", TileIndex = 2, OwnParticipationVerified = true, Viewer = 1, Turn = vSettled.Meta.Turn, ReportId = e2eArtRptId });
                vSettled.Military.OwnStrikeReports.Add(new() { Viewer = 1, AsInitiator = true, Action = "ArtilleryStrike", OwnFormation = 33, TileIndex = 2, OwnUnitIds = new() { 32 }, SourceReportId = e2eArtRptId });
                foreach (var snap in new[] { v0, vLag, vBombarding, vSettled })
                    PlayerViewBoundary.Check(snap, 1, v0.Meta.GameId, v0.Meta.Turn);

                var script = new ScriptedBridgeHandler();
                script.Add(new GameActionBatchResponse
                {
                    EmpireIndex = 1, Turn = v0.Meta.Turn, TotalCommands = 1, SucceededCount = 1,
                    Results = new() { new() { ActionId = "e2e-art", ActionType = "artillery_strike", OrderType = "OrderArtilleryStrike", Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid" } }
                });
                script.Add(vLag);
                script.Add(vBombarding);
                script.Add(vSettled);

                using var bridge = new BridgeApiClient(new HttpClient(script) { BaseAddress = new Uri("http://test.invalid") });
                bridge.BindLiveMatch(new() { IsInGame = true, PluginVersion = v0.Meta.BridgeVersion, GameId = v0.Meta.GameId, LoadId = v0.Meta.LoadId });
                bridge.BindPlayerTurn(v0.Meta.Turn);

                var ctx = new ToolSessionContext(v0.Meta.Turn, 1, new ArenaMatchConfig(), bridge, null!, null!);
                var args = new Dictionary<string, string> { ["op"] = "artillery_strike", ["armyId"] = "33", ["units"] = "32", ["x"] = "2", ["y"] = "0" };
                var outcome = new SimulationOrderToolHandler().ExecuteAsync(
                    ctx, new LlmToolCall { Id = "e2e-art", Name = "army_upkeep" }, TurnToolCatalog.AllSpecs["army_upkeep"],
                    args, v0, CancellationToken.None).GetAwaiter().GetResult();
                Assert(outcome.Succeeded && outcome.AuditedActions.Count == 1 &&
                       outcome.AuditedActions[0].Res.OutcomeKind == OrderOutcomeKind.Applied &&
                       outcome.UpdatedView.Meta.SandboxFrame == 502 &&
                       script.Requests.Count(r => r.StartsWith("POST ", StringComparison.Ordinal)) == 1 &&
                       script.Requests.Count(r => r.StartsWith("GET ", StringComparison.Ordinal)) == 3,
                    $"End-to-end artillery_strike must poll lag->Bombarding->Idle(report) and verify Applied. Got Succeeded={outcome.Succeeded}, Frame={outcome.UpdatedView.Meta.SandboxFrame}, Feedback={outcome.Feedback}");
            }
        });

        Run("Round12-7: Owned Track A files obey strict line caps, zero LocalEmpire, and fail-closed PendingOrUnverified contracts", () =>
        {
            string root = FindRepoRoot();
            string[] prodFiles =
            {
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/FieldOperationEvidence.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/AirMissionReceipt.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs"
            };
            foreach (string rel in prodFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing owned file {rel}.");
                string text = File.ReadAllText(full);
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= 980, $"{rel} has {lines} lines (limit <= 980).");
                Assert(!text.Contains("LocalEmpire", StringComparison.Ordinal), $"{rel} must never reference LocalEmpire.");
                Assert(!text.Contains("new ToolProcessOutcome(true, \"WARNING [PendingOrUnverified]", StringComparison.Ordinal),
                    $"{rel} must never return Succeeded=true on PendingOrUnverified.");
            }
            string testFull = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "Round12FieldOpsAndPollingTests.cs");
            int testLines = File.ReadAllLines(testFull).Length;
            Assert(testLines > 0 && testLines <= 980, $"Round12FieldOpsAndPollingTests.cs has {testLines} lines (limit <= 980).");
        });
    }
}
