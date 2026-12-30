using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static class Round17TacticalParity20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(Round17TacticalParity20Tests).Assembly.Location) ?? string.Empty
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string StripCSharpComments(string source)
    {
        return Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|(/\*[\s\S]*?\*/|//[^\r\n]*)",
            m => m.Groups[1].Success ? m.Groups[1].Value : string.Empty);
    }

    private sealed class MockBridgeHandler : HttpMessageHandler
    {
        public readonly List<(string Method, string Path, string Body, Dictionary<string, string> Headers)> Requests = new();
        public readonly Queue<HttpResponseMessage> Responses = new();

        public void EnqueueJson(object payload, HttpStatusCode status = HttpStatusCode.OK)
        {
            Responses.Enqueue(new HttpResponseMessage(status)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            });
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var h in request.Headers)
                headers[h.Key] = string.Join(",", h.Value);
            Requests.Add((request.Method.Method, request.RequestUri?.PathAndQuery ?? string.Empty, body, headers));
            if (Responses.Count == 0)
                throw new InvalidOperationException("No mocked HTTP response queued.");
            return Responses.Dequeue();
        }
    }

    private static BattleCellRequest SampleRequest(
        int viewer = 1,
        string gameId = "r17-game",
        string loadId = "r17-load-a",
        int turn = 140,
        ulong battleGuid = 99UL,
        string phase = "ContenderRound",
        int round = 1,
        int battleTurn = 0,
        ulong unit = 88UL,
        int from = 0,
        int to = 2,
        string target = "visible:2:Unit_Archer") => new()
        {
            Viewer = viewer,
            GameId = gameId,
            LoadId = loadId,
            Turn = turn,
            BattleGuid = battleGuid,
            Phase = phase,
            Round = round,
            BattleTurn = battleTurn,
            Unit = unit,
            From = from,
            To = to,
            Target = target
        };

    private static EmpireCompleteHumanView BuildParityBattleView(
        int seat = 1,
        int actorCount = 5,
        int frame = 400,
        string loadId = "r17-load-a",
        bool includeWall = true,
        string phase = "ContenderRound",
        bool includeTile6Visible = true)
    {
        int foe = (seat + 1) % 4;
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = seat,
                EmpireName = "PrivateEmpireName",
                IsAlive = true,
                GameId = "r17-game",
                LoadId = loadId,
                BridgeVersion = ArenaRelease.Current,
                Turn = 140,
                SandboxFrame = frame,
                WorldWidth = 12,
                WorldHeight = 10,
                NumberOfMajorEmpires = 4
            }
        };
        v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = seat, IsSelf = true });
        v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = foe });
        v.Map.HexTilesIncluded = true;
        v.Map.TotalWorldTiles = 120;

        var visibleTiles = new List<int> { 0, 1, 2, 3, 4, 5, 12, 13, 14, 15, 16 };
        if (actorCount > 5) visibleTiles.AddRange(new[] { 17, 18, 19, 20 });
        if (includeTile6Visible) visibleTiles.Add(6);
        foreach (int t in visibleTiles)
        {
            v.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = t,
                Column = t % 12,
                Row = t / 12,
                TerrainType = "Plain",
                VisibilityState = "LiveVisible",
                BattleUnitIndex = -1,
                BorderDistance = -1,
                TerritoryIndex = t == 15 ? 7 : -1,
                DistrictName = t == 15 && includeWall ? "CityWall" : null
            });
        }
        if (!includeTile6Visible)
        {
            v.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 6,
                Column = 6,
                Row = 0,
                TerrainType = "Plain",
                VisibilityState = "ExploredFogged",
                BattleUnitIndex = -1,
                BorderDistance = -1
            });
        }
        v.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = 8,
            Column = 8,
            Row = 0,
            TerrainType = "Plain",
            VisibilityState = "ExploredFogged",
            BattleUnitIndex = -1,
            BorderDistance = -1
        });
        if (includeWall)
            v.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 7, OwnerEmpireIndex = foe });

        v.Map.ExploredTileCount = v.Map.ExploredHexTiles.Count;
        v.Map.VisibleTileCount = visibleTiles.Count;

        void Connect(int a, int b)
        {
            var ha = v.Map.ExploredHexTiles.Single(h => h.TileIndex == a);
            var hb = v.Map.ExploredHexTiles.Single(h => h.TileIndex == b);
            if (!ha.Neighbors.Exists(n => n.TileIndex == b))
                ha.Neighbors.Add(new HexNeighborEdgeDto { TileIndex = b, Column = b % 12, Row = b / 12 });
            if (!hb.Neighbors.Exists(n => n.TileIndex == a))
                hb.Neighbors.Add(new HexNeighborEdgeDto { TileIndex = a, Column = a % 12, Row = a / 12 });
        }

        // Neighbours for approaches around target tile 2 and neighbour obstruction checks for actor 88@0
        foreach (int n in new[] { 1, 3, 13, 14 }) Connect(2, n);
        Connect(0, 1);
        Connect(0, 12);
        Connect(1, 13);

        var battle = new BattleCompleteState
        {
            BattleGuid = 99UL,
            BattleState = phase,
            IsAmbush = false,
            CurrentRound = phase == BattlePhase.StateDeployment ? 0 : 1,
            MaximumRoundCount = 3,
            AttackerEmpireIndex = seat,
            DefenderEmpireIndex = foe,
            EmpirePlayingIndex = seat,
            ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = seat,
                PlayerControlEnabled = true,
                BattleState = phase,
                ViewerRole = "Attacker",
                OwnGroupRole = "Attacker",
                OwnContenderVerified = true,
                ForceAIControl = false,
                DeploymentReady = phase == BattlePhase.StateDeployment ? false : (bool?)null,
                CurrentTurn = 0,
                VisibleArenaTiles = visibleTiles.ToList(),
                ViewerDeploymentTiles = phase == BattlePhase.StateDeployment
                    ? (includeTile6Visible ? new List<int> { 0, 1, 6 } : new List<int> { 0, 1 })
                    : new List<int>()
            },
            Report = new BattleReportDto
            {
                Available = true,
                RoundCount = phase == BattlePhase.StateDeployment ? 0 : 1,
                SimulationBattleState = phase,
                AttackerEmpireIndex = seat,
                DefenderEmpireIndex = foe
            }
        };

        if (includeWall)
        {
            battle.ViewerTurn.VisibleFortifications.Add(new VisibleFortification
            {
                EmpireIndex = foe,
                TileIndex = 15,
                HealthRatio = 0.75f,
                VisibleGroupRole = "Defender"
            });
        }

        int[] actorTiles = { 0, 4, 5, 12, 16, 17, 18, 19, 20 };
        for (int i = 0; i < actorCount; i++)
        {
            ulong buId = 88UL + (ulong)i;
            int tile = actorTiles[i];
            battle.BattleUnits.Add(new BattleUnitDto
            {
                OwnBattleUnitGuid = buId,
                EmpireIndex = seat,
                TileIndex = tile,
                Column = tile % 12,
                Row = tile / 12,
                State = "Deployed",
                IsVisibleToViewer = true
            });
            battle.Report.Units.Add(new BattleReportUnitDto
            {
                EmpireIndex = seat,
                UnitGuid = buId + 1000UL,
                BattleUnitGuid = buId,
                TileIndex = tile,
                Column = tile % 12,
                Row = tile / 12,
                BattleUnitState = "Deployed",
                IsVisibleToViewer = true,
                CanMove = true,
                CanAttack = true,
                DefinitionName = "Unit_Warrior",
                ViewerTurn = new BattleViewerUnitTurnDto
                {
                    IsDeployedAndIdle = true,
                    IsTurnFinished = false,
                    IsBreachUnit = i == 0
                }
            });
        }

        // Visible enemy target at tile 2
        battle.BattleUnits.Add(new BattleUnitDto
        {
            EmpireIndex = foe,
            TileIndex = 2,
            Column = 2,
            Row = 0,
            State = "Deployed",
            IsVisibleToViewer = true
        });
        battle.Report.Units.Add(new BattleReportUnitDto
        {
            EmpireIndex = foe,
            TileIndex = 2,
            Column = 2,
            Row = 0,
            BattleUnitState = "Deployed",
            IsVisibleToViewer = true,
            DefinitionName = "Unit_Archer",
            VisibleGroupRole = "Defender"
        });

        // Adjacent enemy at tile 12 (adjacent to actor 88@0) for visible BlockedByNeighbour testing
        battle.BattleUnits.Add(new BattleUnitDto
        {
            EmpireIndex = foe,
            TileIndex = 12,
            Column = 0,
            Row = 1,
            State = "Deployed",
            IsVisibleToViewer = true
        });
        battle.Report.Units.Add(new BattleReportUnitDto
        {
            EmpireIndex = foe,
            TileIndex = 12,
            Column = 0,
            Row = 1,
            BattleUnitState = "Deployed",
            IsVisibleToViewer = true,
            DefinitionName = "Unit_Spearman",
            VisibleGroupRole = "Defender"
        });

        // Remove actor at tile 12 if actorCount >= 4 (keep tiles disjoint!)
        if (actorCount >= 4)
        {
            // Move actor 91 from tile 12 to tile 14 so tile 12 stays occupied solely by foe Spearman.
            var bu91 = battle.BattleUnits.Single(u => u.OwnBattleUnitGuid == 91UL);
            bu91.TileIndex = 14;
            bu91.Column = 2;
            bu91.Row = 1;
            var ru91 = battle.Report.Units.Single(u => u.BattleUnitGuid == 91UL);
            ru91.TileIndex = 14;
            ru91.Column = 2;
            ru91.Row = 1;
        }

        v.Military.ActiveBattles.Add(battle);
        return v;
    }

    private static BattleCellResult BuildAttackReply(BattleCellRequest q, int frame = 401, bool moving = true)
    {
        bool wall = TacticalRules.WallAction(q.Target.StartsWith("fort:", StringComparison.Ordinal) ? TacticalRules.Breach : TacticalRules.Attack);
        int approach = q.PenultimateTileIndex ?? (wall ? 14 : 1);
        string action = wall
            ? (moving ? TacticalRules.MoveBreach : TacticalRules.Breach)
            : (moving ? TacticalRules.MoveAttack : TacticalRules.Attack);
        return new BattleCellResult
        {
            Succeeded = true,
            Selection = q,
            SandboxFrame = frame,
            Action = action,
            Path = moving ? new List<int> { q.From, approach, q.To } : new List<int>(),
            PenultimateTileIndex = moving ? approach : null,
            Forecast = new BattleExchangeForecast
            {
                OwnBattleUnit = q.Unit,
                ContactTile = q.To,
                TargetIsFortification = wall,
                AttackerTileIndex = moving ? approach : q.From,
                OwnStrength = 26f,
                ContactStrength = 20f,
                DamageMin = 14f,
                DamageMax = 21f,
                ResponseMin = wall ? null : 5f,
                ResponseMax = wall ? null : 9f
            }
        };
    }

    private static BattleCellResult BuildMaskedFailure(
        BattleCellRequest q,
        int frame,
        string maskHex,
        string[] names,
        bool? outOfSight = null,
        int? obstructionTile = null) => new()
        {
            Succeeded = false,
            Selection = q,
            SandboxFrame = frame,
            Action = "",
            ActionFailureMask = new EngineFlags
            {
                EnumType = "BattleAttackFailureFlags",
                MaskHex = maskHex,
                Names = names
            },
            ActorRestriction = string.Join(", ", names),
            OutOfSight = outOfSight,
            LineOfSightObstructionTileIndex = obstructionTile
        };

    internal static void Run(Action<string, Action> run)
    {
        run("R17Tactical-1: ValidateSingleBattleCellScope & ValidateBattleCellsBatch enforce 400/409 rules and BridgeHttpServer pins /battle-cell & /battle-targets", () =>
        {
            var valid = SampleRequest();
            Assert(BattleScopeGuard.ValidateSingleBattleCellScope(1, valid, "r17-game", "r17-load-a", "140",
                out int code, out _, out _) && code == 200, "Valid single request must pass with 200.");

            // Null body / wrong seat / missing fields -> 409 Conflict
            Assert(!BattleScopeGuard.ValidateSingleBattleCellScope(1, null, "r17-game", "r17-load-a", "140",
                out code, out _, out _) && code == 409, "Null single body must fail with 409.");
            Assert(!BattleScopeGuard.ValidateSingleBattleCellScope(2, valid, "r17-game", "r17-load-a", "140",
                out code, out _, out _) && code == 409, "Wrong seat on single body must fail with 409.");
            Assert(!BattleScopeGuard.ValidateSingleBattleCellScope(-1, valid, "r17-game", "r17-load-a", "140",
                out code, out _, out _) && code == 409, "Negative empireIdx must fail with 409.");
            Assert(!BattleScopeGuard.ValidateSingleBattleCellScope(1, SampleRequest(battleGuid: 0UL), "r17-game", "r17-load-a", "140",
                out code, out _, out _) && code == 409, "BattleGuid==0 must fail with 409.");
            Assert(!BattleScopeGuard.ValidateSingleBattleCellScope(1, SampleRequest(phase: ""), "r17-game", "r17-load-a", "140",
                out code, out _, out _) && code == 409, "Empty phase must fail with 409.");
            Assert(!BattleScopeGuard.ValidateSingleBattleCellScope(1, SampleRequest(turn: -1), "r17-game", "r17-load-a", "-1",
                out code, out _, out _) && code == 409, "Negative turn must fail with 409.");

            // Header-vs-body mismatches on single -> 409 Conflict
            Assert(!BattleScopeGuard.ValidateSingleBattleCellScope(1, valid, "other-game", "r17-load-a", "140",
                out code, out _, out _) && code == 409, "Game header mismatch must fail with 409.");
            Assert(!BattleScopeGuard.ValidateSingleBattleCellScope(1, valid, "r17-game", "r17-load-b", "140",
                out code, out _, out _) && code == 409, "Load header mismatch must fail with 409.");
            Assert(!BattleScopeGuard.ValidateSingleBattleCellScope(1, valid, "r17-game", "r17-load-a", "141",
                out code, out _, out _) && code == 409, "Turn header mismatch must fail with 409.");
            Assert(!BattleScopeGuard.ValidateSingleBattleCellScope(1, valid, null, "r17-load-a", "140",
                out code, out _, out _) && code == 409, "Null game header must fail with 409.");

            // Batch count bounds: 0 / null / Max+1 -> 400 Bad Request; 1..Max -> 200 OK
            Assert(!BattleScopeGuard.ValidateBattleCellsBatch(1, null, "r17-game", "r17-load-a", "140",
                out code, out _, out _) && code == 400, "Null batch must fail with 400.");
            Assert(!BattleScopeGuard.ValidateBattleCellsBatch(1, new BattleCellBatchRequest(), "r17-game", "r17-load-a", "140",
                out code, out _, out _) && code == 400, "0-item batch must fail with 400.");
            var overCap = new BattleCellBatchRequest
            {
                Items = Enumerable.Range(0, BattleScopeGuard.MaxBattleCellBatchSize + 1).Select(i => SampleRequest(unit: 88UL + (ulong)i)).ToList()
            };
            Assert(!BattleScopeGuard.ValidateBattleCellsBatch(1, overCap, "r17-game", "r17-load-a", "140",
                out code, out _, out _) && code == 400, $"{BattleScopeGuard.MaxBattleCellBatchSize + 1}-item batch must fail with 400.");

            var maxBatch = new BattleCellBatchRequest
            {
                Items = Enumerable.Range(0, BattleScopeGuard.MaxBattleCellBatchSize).Select(i => SampleRequest(unit: 88UL + (ulong)i)).ToList()
            };
            Assert(BattleScopeGuard.ValidateBattleCellsBatch(1, maxBatch, "r17-game", "r17-load-a", "140",
                out code, out _, out _) && code == 200, $"Valid {BattleScopeGuard.MaxBattleCellBatchSize}-item batch must pass with 200.");

            // Batch header mismatch or wrong first-item seat -> 409 Conflict
            Assert(!BattleScopeGuard.ValidateBattleCellsBatch(1, maxBatch, "wrong-game", "r17-load-a", "140",
                out code, out _, out _) && code == 409, "Batch game header mismatch must fail with 409.");
            Assert(!BattleScopeGuard.ValidateBattleCellsBatch(1, maxBatch, "r17-game", "wrong-load", "140",
                out code, out _, out _) && code == 409, "Batch load header mismatch must fail with 409.");
            Assert(!BattleScopeGuard.ValidateBattleCellsBatch(1, maxBatch, "r17-game", "r17-load-a", "139",
                out code, out _, out _) && code == 409, "Batch turn header mismatch must fail with 409.");
            Assert(!BattleScopeGuard.ValidateBattleCellsBatch(2, maxBatch, "r17-game", "r17-load-a", "140",
                out code, out _, out _) && code == 409, "Batch wrong seat must fail with 409.");

            // Cross-item mismatches on sibling slots -> 400 Bad Request
            BattleCellRequest?[] badSiblings =
            {
                null,
                SampleRequest(viewer: 2),
                SampleRequest(gameId: "other-game"),
                SampleRequest(loadId: "r17-load-b"),
                SampleRequest(turn: 141),
                SampleRequest(battleGuid: 100UL),
                SampleRequest(phase: "Deployment"),
                SampleRequest(round: 2),
                SampleRequest(battleTurn: 1)
            };
            foreach (var bad in badSiblings)
            {
                var mixed = new BattleCellBatchRequest { Items = new List<BattleCellRequest> { valid, bad! } };
                Assert(!BattleScopeGuard.ValidateBattleCellsBatch(1, mixed, "r17-game", "r17-load-a", "140",
                    out code, out _, out _) && code == 400, "Cross-item mismatch must fail with 400.");
            }

            // BridgeHttpServer wiring & line cap check
            string root = FindRepoRoot();
            string httpPath = Path.Combine(root, "src", "HumankindLLMBridge", "BridgeHttpServer.cs");
            int httpLines = File.ReadAllLines(httpPath).Length;
            Assert(httpLines <= 975, $"BridgeHttpServer.cs has {httpLines} lines (must be <= 975).");
            string httpCode = StripCSharpComments(File.ReadAllText(httpPath));
            Assert(httpCode.Contains("HandleBattleCellOrTargets(empireIdx, req", StringComparison.Ordinal) &&
                   httpCode.Contains("HandleBattleCellsBatch(empireIdx, req)", StringComparison.Ordinal),
                "BridgeHttpServer.cs must route /battle-cell, /battle-targets, and /battle-cells via BattleBatch scope handlers.");
            string batchCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "BridgeHttpServer.BattleBatch.cs")));
            Assert(batchCode.Contains("ValidateSingleBattleCellScope(", StringComparison.Ordinal) &&
                   batchCode.Contains("ValidateBattleCellsBatch(", StringComparison.Ordinal) &&
                   batchCode.Contains("BattleScopeGuard.ValidateSingleBattleCellScope(", StringComparison.Ordinal) &&
                   batchCode.Contains("BattleScopeGuard.ValidateBattleCellsBatch(", StringComparison.Ordinal),
                "BridgeHttpServer.BattleBatch.cs must expose and delegate both single and batch scope validators.");
        });

        run("R17Tactical-2: Single-cell vs batch parity for ActionFailureMask live masks, q.To<0 reachable tiles, mixed attack/fort/blocked batches, and partial-failure isolation", () =>
        {
            var view = BuildParityBattleView(seat: 1, actorCount: 4, frame: 400);

            // (a) ActionFailureMask live mask parity (ExplainRestriction live mask path) across single vs batch
            BattleCellResult BuildVariedOutcome(BattleCellRequest q)
            {
                if (q.Unit == 88UL)
                    return BuildMaskedFailure(q, 401, "0x20000000", new[] { "BlockedByNeighbour" }); // valid because foe Spearman is at visible neighbour tile 12!
                if (q.Unit == 89UL)
                    return BuildMaskedFailure(q, 401, "0x2", new[] { "TooFar" });
                if (q.Unit == 90UL)
                    return BuildMaskedFailure(q, 401, "0x4", new[] { "OutOfSight" }, outOfSight: true, obstructionTile: 1); // visible terrain tile 1
                return BuildAttackReply(q, frame: 401, moving: true);
            }

            // Confirm ExplainRestriction live mask path directly for each case
            var q88 = TacticalRules.Select(view, 99UL, 88UL, 2, "inspect")!;
            var q89 = TacticalRules.Select(view, 99UL, 89UL, 2, "inspect")!;
            var q90 = TacticalRules.Select(view, 99UL, 90UL, 2, "inspect")!;
            Assert(TacticalRules.ExplainRestriction(view, q88, BuildVariedOutcome(q88)).Contains("BlockedByNeighbour", StringComparison.Ordinal),
                "BlockedByNeighbour with visible adjacent enemy must pass SafeFailure & ExplainRestriction.");
            Assert(TacticalRules.ExplainRestriction(view, q89, BuildVariedOutcome(q89)).Contains("out of range", StringComparison.Ordinal),
                "TooFar live mask must pass SafeFailure & ExplainRestriction.");
            Assert(TacticalRules.ExplainRestriction(view, q90, BuildVariedOutcome(q90)).Contains("Line of sight is blocked at (1,0)", StringComparison.Ordinal),
                "OutOfSight live mask with visible obstruction must render exact coordinates.");
            // Hidden obstruction tile 8 (fogged) must fail SafeFailure -> empty explanation
            var foggedObstruction = BuildMaskedFailure(q90, 401, "0x4", new[] { "OutOfSight" }, outOfSight: true, obstructionTile: 8);
            Assert(!TacticalGuard.SafeFailure(view, q90, foggedObstruction) &&
                   TacticalRules.ExplainRestriction(view, q90, foggedObstruction) == "",
                "Fogged LoS obstruction tile must be rejected by SafeFailure.");
            // BlockedByNeighbour on actor 89@4 (which has NO visible adjacent enemy!) must be rejected by SafeFailure
            var hiddenNeighbour = BuildMaskedFailure(q89, 401, "0x20000000", new[] { "BlockedByNeighbour" });
            Assert(!TacticalGuard.SafeFailure(view, q89, hiddenNeighbour) &&
                   TacticalRules.ExplainRestriction(view, q89, hiddenNeighbour) == "",
                "BlockedByNeighbour without a visible neighbour must be rejected by SafeFailure.");

            // Single vs batch parity on LiveBattleChoices with mixed live masks + attack
            var singleMixed = LiveBattleCellPanel.ReadAsync(
                view, 1, 140, "battle:99:attacks:2:0", null,
                (q, _) => Task.FromResult<BattleCellResult?>(BuildVariedOutcome(q)),
                CancellationToken.None).GetAwaiter().GetResult();
            var batchMixed = LiveBattleCellPanel.ReadAsync(
                view, 1, 140, "battle:99:attacks:2:0", null,
                (_, _) => throw new InvalidOperationException("Single inspect must not run during 4-item batch."),
                CancellationToken.None,
                highlights: null,
                inspectBatch: (reqs, _) => Task.FromResult<BattleCellResult?[]?>(
                    reqs.Select(q => (BattleCellResult?)BuildVariedOutcome(q)).ToArray())).GetAwaiter().GetResult();
            Assert(singleMixed.Succeeded && batchMixed.Succeeded && singleMixed.Feedback == batchMixed.Feedback,
                $"Single vs batch mismatch with ActionFailureMask:\nSINGLE:\n{singleMixed.Feedback}\nBATCH:\n{batchMixed.Feedback}");

            // (b) Unit targets menu mixing unit target (2,0), adjacent unit target (0,1), and fortification target (3,1)
            BattleCellResult BuildUnitTargetsOutcome(BattleCellRequest q)
            {
                if (q.Target.StartsWith("fort:", StringComparison.Ordinal))
                    return BuildAttackReply(q, frame: 401, moving: true);
                if (q.To == 12)
                    return BuildAttackReply(q, frame: 401, moving: false);
                return BuildMaskedFailure(q, 401, "0x2", new[] { "TooFar" });
            }
            var singleTargets = LiveBattleCellPanel.ReadAsync(
                view, 1, 140, "battle:99:unit:88:targets", null,
                (q, _) => Task.FromResult<BattleCellResult?>(BuildUnitTargetsOutcome(q)),
                CancellationToken.None).GetAwaiter().GetResult();
            var batchTargets = LiveBattleCellPanel.ReadAsync(
                view, 1, 140, "battle:99:unit:88:targets", null,
                (_, _) => throw new InvalidOperationException("Single inspect must not run for 3-target batch."),
                CancellationToken.None,
                highlights: null,
                inspectBatch: (reqs, _) => Task.FromResult<BattleCellResult?[]?>(
                    reqs.Select(q => (BattleCellResult?)BuildUnitTargetsOutcome(q)).ToArray())).GetAwaiter().GetResult();
            Assert(singleTargets.Succeeded && batchTargets.Succeeded && singleTargets.Feedback == batchTargets.Feedback &&
                   batchTargets.Feedback.Contains("move_attack_district", StringComparison.Ordinal) &&
                   batchTargets.Feedback.Contains("attack_unit", StringComparison.Ordinal) &&
                   batchTargets.Feedback.Contains("out of range", StringComparison.Ordinal),
                $"Mixed unit/fort/blocked targets parity failed:\n{batchTargets.Feedback}");

            // (c) Partial-failure isolation on mixed batch: slot 1 null, slot 2 stale frame, slot 0 fort attack, slot 3 blocked mask
            var partialMixed = LiveBattleCellPanel.ReadAsync(
                view, 1, 140, "battle:99:attacks:2:0", null,
                (_, _) => throw new InvalidOperationException("Single inspect must not run."),
                CancellationToken.None,
                highlights: null,
                inspectBatch: (reqs, _) =>
                {
                    var arr = new BattleCellResult?[reqs.Count];
                    arr[0] = BuildAttackReply(reqs[0], frame: 401);
                    arr[1] = null;
                    arr[2] = BuildAttackReply(reqs[2], frame: 399); // stale frame < 400!
                    arr[3] = BuildMaskedFailure(reqs[3], 401, "0x2", new[] { "TooFar" });
                    return Task.FromResult<BattleCellResult?[]?>(arr);
                }).GetAwaiter().GetResult();
            Assert(partialMixed.Succeeded &&
                   partialMixed.Feedback.Contains("88 → (2,0) move_attack", StringComparison.Ordinal) &&
                   partialMixed.Feedback.Contains("89 → (2,0) unconfirmed", StringComparison.Ordinal) &&
                   partialMixed.Feedback.Contains("90 → (2,0) unconfirmed", StringComparison.Ordinal) &&
                   partialMixed.Feedback.Contains("91 → (2,0) TooFar", StringComparison.Ordinal),
                $"Partial-failure isolation failed:\n{partialMixed.Feedback}");

            // (d) q.To < 0 reachable tiles parity when visibility shrinks between beforeView and afterView (ContenderRound & Deployment)
            var beforeReach = BuildParityBattleView(seat: 1, actorCount: 1, frame: 400, includeWall: false, includeTile6Visible: true);
            var afterReach = BuildParityBattleView(seat: 1, actorCount: 1, frame: 401, includeWall: false, includeTile6Visible: false);
            var qReach = TacticalRules.Select(beforeReach, 99UL, 88UL, -1, "inspect")!;
            var staleReach = new BattleCellResult
            {
                Succeeded = true, Selection = qReach, SandboxFrame = 401, Reachable = new List<int> { 1, 6 }
            };
            var shrunkReach = new BattleCellResult
            {
                Succeeded = true, Selection = qReach, SandboxFrame = 401, Reachable = new List<int> { 1 }
            };
            Assert(TacticalRules.SafeAnswer(beforeReach, qReach, staleReach) &&
                   !TacticalRules.SafeAnswer(afterReach, qReach, staleReach),
                "Unfiltered beforeView Reachable containing newly-fogged tile 6 must be rejected by afterView.");
            Assert(TacticalRules.SafeAnswer(beforeReach, qReach, shrunkReach) &&
                   TacticalRules.SafeAnswer(afterReach, qReach, shrunkReach),
                "Re-decoded Reachable filtered against afterView must satisfy both beforeView and afterView.");

            var beforeDeploy = BuildParityBattleView(seat: 1, actorCount: 1, frame: 400, includeWall: false, phase: BattlePhase.StateDeployment, includeTile6Visible: true);
            var afterDeploy = BuildParityBattleView(seat: 1, actorCount: 1, frame: 401, includeWall: false, phase: BattlePhase.StateDeployment, includeTile6Visible: false);
            var qDeploy = TacticalRules.Select(beforeDeploy, 99UL, 88UL, -1, "inspect")!;
            var staleDeploy = new BattleCellResult { Succeeded = true, Selection = qDeploy, SandboxFrame = 401, Reachable = new List<int> { 1, 6 } };
            var shrunkDeploy = new BattleCellResult { Succeeded = true, Selection = qDeploy, SandboxFrame = 401, Reachable = new List<int> { 1 } };
            Assert(!TacticalRules.SafeAnswer(afterDeploy, qDeploy, staleDeploy) &&
                   TacticalRules.SafeAnswer(beforeDeploy, qDeploy, shrunkDeploy) &&
                   TacticalRules.SafeAnswer(afterDeploy, qDeploy, shrunkDeploy),
                "Deployment Reachable re-verified against afterView must match single-cell behavior.");

            // Verify TacticalOrders.cs re-decodes q.To < 0 against afterView in InspectBattleCellsBatch
            string root = FindRepoRoot();
            string tactical = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "TacticalOrders.cs")));
            int batchStart = tactical.IndexOf("InspectBattleCellsBatch(", StringComparison.Ordinal);
            int batchEnd = tactical.IndexOf("private static bool VerifySwapPath(", batchStart, StringComparison.Ordinal);
            Assert(batchStart > 0 && batchEnd > batchStart, "Could not locate InspectBattleCellsBatch body.");
            string batchBody = tactical[batchStart..batchEnd];
            Assert(batchBody.Contains("DecodeCursorResult(beforeView, afterView, q, pendingEngines[i], null)", StringComparison.Ordinal) &&
                   batchBody.Contains("afterBattle.ViewerTurn.ViewerDeploymentTiles", StringComparison.Ordinal) &&
                   batchBody.Contains("TacticalGuard.LiveCell(afterView, afterBattle, t)", StringComparison.Ordinal),
                "InspectBattleCellsBatch must re-decode q.To < 0 against afterView for both ContenderRound and StateDeployment.");
        });

        run("R17Tactical-3: Same-turn reload (LoadId flip) and stale frame rejection across scope validators, BridgeApiClient, and tactical guards", () =>
        {
            var viewA = BuildParityBattleView(seat: 1, actorCount: 2, frame: 410, loadId: "same-turn-load-A");
            var viewB = BuildParityBattleView(seat: 1, actorCount: 2, frame: 410, loadId: "same-turn-load-B");
            var qA = TacticalRules.Select(viewA, 99UL, 88UL, 2, "inspect")!;
            var qB = TacticalRules.Select(viewB, 99UL, 88UL, 2, "inspect")!;

            // Server scope validation rejects same-turn LoadId flip with 409
            Assert(!BattleScopeGuard.ValidateSingleBattleCellScope(1, qB, "r17-game", "same-turn-load-A", "140",
                out int code, out _, out _) && code == 409, "Single scope validator must reject same-turn LoadId flip with 409.");
            Assert(!BattleScopeGuard.ValidateBattleCellsBatch(1, new BattleCellBatchRequest { Items = new List<BattleCellRequest> { qB } },
                "r17-game", "same-turn-load-A", "140", out code, out _, out _) && code == 409,
                "Batch scope validator must reject same-turn LoadId flip with 409.");

            // Client rejects same-turn LoadId flip before issuing any HTTP request
            var handler = new MockBridgeHandler();
            using var bridge = new BridgeApiClient(new HttpClient(handler) { BaseAddress = new Uri("http://test.invalid") });
            bridge.BindLiveMatch(new GameOverviewDto
            {
                IsInGame = true,
                PluginVersion = ArenaRelease.Current,
                GameId = "r17-game",
                LoadId = "same-turn-load-A"
            });
            bridge.BindPlayerTurn(140);

            Assert(bridge.TryBattleCellAsync(qB, CancellationToken.None).GetAwaiter().GetResult() == null,
                "TryBattleCellAsync must reject same-turn LoadId flip.");
            Assert(bridge.TryBattleTargetsAsync(qB, CancellationToken.None).GetAwaiter().GetResult() == null,
                "TryBattleTargetsAsync must reject same-turn LoadId flip.");
            Assert(bridge.TryBattleCellsBatchAsync(new[] { qB }, CancellationToken.None).GetAwaiter().GetResult() == null,
                "TryBattleCellsBatchAsync must reject same-turn LoadId flip.");
            Assert(handler.Requests.Count == 0, "LoadId-flipped requests must never reach HTTP.");

            // Server returning reply stamped with flipped LoadId fails client-side selection check
            handler.EnqueueJson(BuildAttackReply(qB, frame: 411));
            Assert(bridge.TryBattleCellAsync(qA, CancellationToken.None).GetAwaiter().GetResult() == null,
                "TryBattleCellAsync must discard a reply carrying a flipped LoadId.");
            handler.EnqueueJson(new BattleCellBatchResult { Items = new List<BattleCellResult> { BuildAttackReply(qB, frame: 411) } });
            var batchFlipped = bridge.TryBattleCellsBatchAsync(new[] { qA }, CancellationToken.None).GetAwaiter().GetResult();
            Assert(batchFlipped != null && batchFlipped.Length == 1 && batchFlipped[0] == null,
                "TryBattleCellsBatchAsync must drop any item carrying a flipped LoadId.");

            // Stale frame (< view.Meta.SandboxFrame) rejected by both SafeAnswer and SafeFailure
            var staleAttack = BuildAttackReply(qA, frame: 409);
            var staleBlocked = BuildMaskedFailure(qA, 409, "0x2", new[] { "TooFar" });
            Assert(!TacticalRules.SafeAnswer(viewA, qA, staleAttack) &&
                   !TacticalGuard.SafeFailure(viewA, qA, staleBlocked) &&
                   TacticalRules.ExplainRestriction(viewA, qA, staleBlocked) == "",
                "Stale SandboxFrame replies must be rejected by SafeAnswer, SafeFailure, and ExplainRestriction.");
        });

        run("R17Tactical-4: Lock-retry & CityRead.Locked parity across BattleQueryViewer, BattleForecast, TacticalOrders, BattleTargetHighlights and strict net472/C#7.3 caps", () =>
        {
            string root = FindRepoRoot();
            string ReadStrict(string rel, int maxLines, bool allowTranspilerSeatGetter = false)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing file: {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= maxLines, $"{rel} has {lines} lines (cap <= {maxLines}).");
                string code = StripCSharpComments(File.ReadAllText(full));
                if (allowTranspilerSeatGetter)
                {
                    Assert(!code.Contains("LocalEmpire.", StringComparison.OrdinalIgnoreCase) &&
                           !code.Contains("Sandbox.LocalEmpire", StringComparison.OrdinalIgnoreCase),
                        $"{rel} must never read LocalEmpire properties or Sandbox.LocalEmpire.");
                }
                else
                {
                    Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal),
                        $"{rel} must never reference LocalEmpire.");
                }
                Assert(!code.Contains("EffectMapper", StringComparison.Ordinal), $"{rel} must never reference EffectMapper.");
                Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\bnew\(\)") &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{") &&
                       !code.Contains("^1", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[\w.]+\s*;"),
                    $"{rel} must use strict net472 / C# 7.3 compatible syntax.");
                return code;
            }

            string queryViewer = ReadStrict("src/HumankindLLMBridge/Orders/BattleQueryViewer.cs", 980, allowTranspilerSeatGetter: true);
            string forecast = ReadStrict("src/HumankindLLMBridge/Orders/BattleForecast.cs", 980);
            string tactical = ReadStrict("src/HumankindLLMBridge/Orders/TacticalOrders.cs", 980);
            string highlights = ReadStrict("src/HumankindLLMBridge/Orders/BattleTargetHighlights.cs", 980);
            string batchHttp = ReadStrict("src/HumankindLLMBridge/BridgeHttpServer.BattleBatch.cs", 980);
            string scopeGuard = ReadStrict("src/PlayerScope/BridgeGuard/BattleScopeGuard.cs", 980);
            ReadStrict("src/HumankindLLMBridge/Orders/PreviewLockRetry.cs", 250);

            // BattleQueryViewer: lock-synchronized TryReadPlayerRequestWithRetry + waitForDispatchMutex:true while keeping Harmony binding intact
            Assert(queryViewer.Contains("PreviewLockRetry.TryReadPlayerRequestWithRetry(", StringComparison.Ordinal) &&
                   queryViewer.Contains("CityRead.Locked(current)", StringComparison.Ordinal) &&
                   queryViewer.Contains("waitForDispatchMutex: true", StringComparison.Ordinal) &&
                   !queryViewer.Contains("PlayerRequest.Read(", StringComparison.Ordinal) &&
                   queryViewer.Contains("Transpiler(", StringComparison.Ordinal) &&
                   queryViewer.Contains("ForRequest(", StringComparison.Ordinal) &&
                   queryViewer.Contains("binding.Evaluated", StringComparison.Ordinal) &&
                   queryViewer.Contains("Active.TryAdd(", StringComparison.Ordinal),
                "BattleQueryViewer.cs must use PreviewLockRetry + CityRead.Locked + waitForDispatchMutex:true while preserving Transpiler/Active/ForRequest/Evaluated.");

            // BattleForecast: waitForDispatchMutex:true + waitForTargetMutex:true + CityRead.Locked
            Assert(forecast.Contains("PreviewLockRetry.TryReadPlayerRequestWithRetry(", StringComparison.Ordinal) &&
                   forecast.Contains("CityRead.Locked(", StringComparison.Ordinal) &&
                   forecast.Contains("waitForDispatchMutex: true", StringComparison.Ordinal) &&
                   forecast.Contains("PreviewLockRetry.TryMainThreadLocked(", StringComparison.Ordinal) &&
                   forecast.Contains("waitForTargetMutex: true", StringComparison.Ordinal) &&
                   forecast.Contains("SnapshotSyncHook.PlayerBattle(", StringComparison.Ordinal),
                "BattleForecast.cs must wire waitForDispatchMutex:true and waitForTargetMutex:true with CityRead.Locked.");

            // TacticalOrders: post-request BattleSelectionCurrent checks in both InspectBattleCellsBatch and EvaluateCell use TryMainThreadLocked + waitForTargetMutex:true
            int lockedChecks = Regex.Matches(tactical, @"PreviewLockRetry\.TryMainThreadLocked\(").Count;
            int waitTargetCount = Regex.Matches(tactical, @"waitForTargetMutex:\s*true").Count;
            Assert(lockedChecks >= 2 && waitTargetCount >= 2 &&
                   !tactical.Contains("MainThreadWork.TryRun(", StringComparison.Ordinal),
                $"TacticalOrders.cs must replace raw MainThreadWork.TryRun post-request checks with PreviewLockRetry.TryMainThreadLocked(..., waitForTargetMutex: true) (found locked={lockedChecks}, waitTarget={waitTargetCount}).");

            // BattleTargetHighlights: RequestBattleUnitAvailableTargetsAround and final check both lock-synchronized with retry
            Assert(highlights.Contains("PreviewLockRetry.TryReadPlayerRequestWithRetry(", StringComparison.Ordinal) &&
                   highlights.Contains("CityRead.Locked(Current)", StringComparison.Ordinal) &&
                   highlights.Contains("waitForDispatchMutex: true", StringComparison.Ordinal) &&
                   highlights.Contains("PreviewLockRetry.TryMainThreadLocked(", StringComparison.Ordinal) &&
                   highlights.Contains("waitForTargetMutex: true", StringComparison.Ordinal) &&
                   !highlights.Contains("PlayerRequest.Read(", StringComparison.Ordinal) &&
                   !highlights.Contains("MainThreadWork.TryRun(", StringComparison.Ordinal) &&
                   highlights.Contains("deferPostCapture:true", StringComparison.Ordinal),
                "BattleTargetHighlights.cs must protect both request dispatch and post-check with PreviewLockRetry + CityRead.Locked while keeping deferPostCapture:true.");

            Assert(batchHttp.Contains("BattleScopeGuard.", StringComparison.Ordinal) &&
                   scopeGuard.Contains("AllAdjacentArenaTilesVisible(", StringComparison.Ordinal),
                "BridgeHttpServer.BattleBatch.cs and BattleScopeGuard.cs must share pure guards.");
        });

        run("R17Tactical-5: BattleReadAudit --batch compares sequential vs chunked batch (chunks <= 4), ignores SandboxFrame, and detects mismatches/stale frames", () =>
        {
            // CLI parsing checks
            var parsedBatch = BattleReadAudit.Options.Parse(new[] { "--seat", "1", "--battle", "99", "--batch" });
            Assert(parsedBatch.Batch && !parsedBatch.Around && !parsedBatch.ExplicitPage, "--batch option must parse cleanly.");
            var parsedPageBatch = BattleReadAudit.Options.Parse(new[] { "--seat", "1", "--battle", "99", "--page", "2", "--batch" });
            Assert(parsedPageBatch.Batch && parsedPageBatch.ExplicitPage && parsedPageBatch.Page == 2, "--batch --page 2 must preserve explicit page.");

            foreach (var badArgs in new[]
            {
                new[] { "--seat", "1", "--battle", "99", "--around", "--unit", "88", "--batch" },
                new[] { "--seat", "1", "--battle", "99", "--batch", "--batch" }
            })
            {
                bool threw = false;
                try { BattleReadAudit.Options.Parse(badArgs); }
                catch (ArgumentException) { threw = true; }
                Assert(threw, $"Invalid BattleReadAudit args must throw ArgumentException: {string.Join(" ", badArgs)}");
            }

            // Test matching (5 actors across 2 chunks: 4 + 1, different SandboxFrames), field mismatch, stale batch frame, and null batch response
            foreach (string scenario in new[] { "match", "mismatch", "stale", "null_chunk" })
            {
                int captures = 0;
                int singleCalls = 0;
                var chunkSizes = new List<int>();

                int totalActors = BattleScopeGuard.MaxBattleCellBatchSize + 1;
                ulong lastActorUnit = 88UL + (ulong)(totalActors - 1);
                Task<EmpireCompleteHumanView?> Capture(CancellationToken _)
                {
                    var v = BuildParityBattleView(seat: 1, actorCount: totalActors, frame: 400 + (captures++ * 5), includeWall: false);
                    return Task.FromResult<EmpireCompleteHumanView?>(v);
                }

                BattleCellResult MakeReply(BattleCellRequest q, int frame, bool tamper)
                {
                    if (q.Unit == 89UL)
                        return BuildMaskedFailure(q, frame, "0x2", new[] { "TooFar" });
                    var reply = BuildAttackReply(q, frame: frame, moving: true);
                    if (tamper && q.Unit == lastActorUnit)
                        reply.Forecast!.DamageMax = 99f; // field mismatch on final actor (chunk 2)
                    return reply;
                }

                Task<BattleCellResult?> InspectSingle(BattleCellRequest q, CancellationToken _)
                {
                    singleCalls++;
                    return Task.FromResult<BattleCellResult?>(MakeReply(q, frame: 402, tamper: false));
                }

                Task<BattleCellResult?[]?> InspectBatch(IReadOnlyList<BattleCellRequest> chunk, CancellationToken _)
                {
                    Assert(chunk.Count >= 1 && chunk.Count <= BattleScopeGuard.MaxBattleCellBatchSize,
                        $"Chunk size must be in 1..{BattleScopeGuard.MaxBattleCellBatchSize}, got {chunk.Count}.");
                    chunkSizes.Add(chunk.Count);
                    if (scenario == "null_chunk" && chunkSizes.Count == 2)
                        return Task.FromResult<BattleCellResult?[]?>(null);
                    int replyFrame = scenario == "stale" ? 404 : 407; // middle capture is frame 405, so 404 is stale!
                    return Task.FromResult<BattleCellResult?[]?>(
                        chunk.Select(q => (BattleCellResult?)MakeReply(q, frame: replyFrame, tamper: scenario == "mismatch")).ToArray());
                }

                using var sw = new StringWriter();
                int exitCode = BattleReadAudit.CompareBatchAsync(parsedBatch, Capture, InspectSingle, InspectBatch, sw, CancellationToken.None)
                    .GetAwaiter().GetResult();
                string json = sw.ToString();
                var doc = JsonSerializer.Deserialize<JsonElement>(json);

                Assert(singleCalls == totalActors && chunkSizes.SequenceEqual(new[] { BattleScopeGuard.MaxBattleCellBatchSize, 1 }),
                    $"Expected {totalActors} single calls and 2 batch chunks [{BattleScopeGuard.MaxBattleCellBatchSize},1] for {scenario}, got single={singleCalls}, chunks=[{string.Join(",", chunkSizes)}].");
                Assert(!json.Contains("PrivateEmpireName", StringComparison.Ordinal) &&
                       !json.Contains("r17-game", StringComparison.Ordinal) &&
                       !json.Contains("Selection", StringComparison.Ordinal) &&
                       doc.GetProperty("orders").GetInt32() == 0 &&
                       doc.GetProperty("mode").GetString() == "batch" &&
                       doc.GetProperty("chunks").GetInt32() == 2 &&
                       doc.GetProperty("targets").GetInt32() == totalActors,
                    $"Unexpected batch audit JSON for {scenario}: {json}");

                if (scenario == "match")
                {
                    Assert(exitCode == 0 && doc.GetProperty("equivalent").GetBoolean() &&
                           doc.GetProperty("matched").GetInt32() == totalActors &&
                           doc.GetProperty("mismatches").GetArrayLength() == 0 &&
                           doc.GetProperty("sequential").GetProperty("verified").GetInt32() == totalActors &&
                           doc.GetProperty("batched").GetProperty("verified").GetInt32() == totalActors &&
                           doc.GetProperty("batched").GetProperty("frames")[0].GetInt32() == 407,
                        $"Match scenario must succeed with {totalActors}/{totalActors} verified ignoring SandboxFrame: {json}");
                }
                else
                {
                    Assert(exitCode == 2 && !doc.GetProperty("equivalent").GetBoolean(),
                        $"Scenario {scenario} must fail with exitCode=2 and equivalent=false: {json}");
                    if (scenario == "mismatch")
                    {
                        var mismatches = doc.GetProperty("mismatches").EnumerateArray().Select(e => e.GetInt32()).ToArray();
                        Assert(mismatches.SequenceEqual(new[] { totalActors - 1 }),
                            $"Expected exact mismatch index [{totalActors - 1}], got [{string.Join(",", mismatches)}]: {json}");
                    }
                }
            }
        });

        run("R17Tactical-6: Battle.UpdateNeighbours FoW guard withholds forecasts only when an adjacent arena hex lacks live visibility and preserves normal combat", () =>
        {
            // Arena tiles: 10 (from), 11 (adj to from & to), 12 (to), 13 (adj to from), 14 (adj to to)
            // Non-arena tile: 99 (adj to from & to, outside arena!)
            var arena = new HashSet<int> { 10, 11, 12, 13, 14 };
            var adj = new Dictionary<int, int[]>
            {
                [10] = new[] { 11, 13, 99 },
                [12] = new[] { 11, 14, 99 }
            };
            IEnumerable<int>? AdjOf(int tile) => adj.TryGetValue(tile, out var list) ? list : null;

            // (1) All adjacent arena tiles live-visible (non-arena tile 99 is fogged) -> normal combat forecast ALLOWED!
            var visibleAllArena = new HashSet<int> { 10, 11, 12, 13, 14 };
            Assert(BattleScopeGuard.AllAdjacentArenaTilesVisible(10, 12, false, arena, AdjOf, visibleAllArena.Contains),
                "Normal fully-visible combat (even with fogged non-arena hex 99 at arena edge) must allow forecast.");
            Assert(BattleScopeGuard.AllAdjacentArenaTilesVisible(10, 12, true, arena, AdjOf, visibleAllArena.Contains),
                "Normal fully-visible fortification attack must allow forecast.");

            // (2) Arena tile 13 adjacent to `from` (attacker fighting tile / AttackOrigin) is fogged -> WITHHOLD for both unit & wall!
            var foggedNearFrom = new HashSet<int> { 10, 11, 12, 14 };
            Assert(!BattleScopeGuard.AllAdjacentArenaTilesVisible(10, 12, false, arena, AdjOf, foggedNearFrom.Contains),
                "Fogged arena hex adjacent to attacker fighting tile must withhold unit attack forecast.");
            Assert(!BattleScopeGuard.AllAdjacentArenaTilesVisible(10, 12, true, arena, AdjOf, foggedNearFrom.Contains),
                "Fogged arena hex adjacent to attacker fighting tile must withhold fortification attack forecast.");

            // (3) Arena tile 14 adjacent to `to` (defender tile) is fogged -> WITHHOLD for unit target (UpdateNeighbours(defender)), ALLOW for wall target!
            var foggedNearTo = new HashSet<int> { 10, 11, 12, 13 };
            Assert(!BattleScopeGuard.AllAdjacentArenaTilesVisible(10, 12, false, arena, AdjOf, foggedNearTo.Contains),
                "Fogged arena hex adjacent to defender tile must withhold unit attack forecast (prevents FriendlyUnitNeighboursBattle leak).");
            Assert(BattleScopeGuard.AllAdjacentArenaTilesVisible(10, 12, true, arena, AdjOf, foggedNearTo.Contains),
                "Fortification attack (no defender UpdateNeighbours) with all attacker-adjacent arena tiles visible must still allow forecast.");

            // (4) Fail-closed on invalid/missing inputs
            Assert(!BattleScopeGuard.AllAdjacentArenaTilesVisible(-1, 12, false, arena, AdjOf, visibleAllArena.Contains) &&
                   !BattleScopeGuard.AllAdjacentArenaTilesVisible(10, -1, false, arena, AdjOf, visibleAllArena.Contains) &&
                   !BattleScopeGuard.AllAdjacentArenaTilesVisible(10, 12, false, null, AdjOf, visibleAllArena.Contains) &&
                   !BattleScopeGuard.AllAdjacentArenaTilesVisible(10, 12, false, arena, _ => null, visibleAllArena.Contains) &&
                   !BattleScopeGuard.AllAdjacentArenaTilesVisible(10, 12, false, arena, AdjOf, null),
                "AllAdjacentArenaTilesVisible must fail closed on invalid or null inputs.");

            // (5) Static verification of BattleForecast.cs wiring: checked inside CityRead.Locked before & after, omits forecast without rejecting cursor!
            string root = FindRepoRoot();
            string forecast = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "BattleForecast.cs")));
            Assert(forecast.Contains("BattleScopeGuard.AllAdjacentArenaTilesVisible(", StringComparison.Ordinal) &&
                   forecast.Contains("ForecastNeighboursVisible(q, from, wall)", StringComparison.Ordinal) &&
                   forecast.Contains("sight.VisibilityAvailable && sight.Visible.Contains(tile)", StringComparison.Ordinal) &&
                   forecast.Contains("if (neighboursFogged)", StringComparison.Ordinal) &&
                   forecast.Contains("postFogged", StringComparison.Ordinal) &&
                   forecast.Contains("estimate = answered && !postFogged ? Estimate() : null;", StringComparison.Ordinal),
                "BattleForecast.cs must invoke ForecastNeighboursVisible pre- and post-request under CityRead.Locked using Battle.VisibilityMap and omit only the forecast.");
        });
    }
}
