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

namespace HumankindArena.Orchestrator;

internal static class TacticalFastCapture20Tests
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
            Path.GetDirectoryName(typeof(TacticalFastCapture20Tests).Assembly.Location) ?? string.Empty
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
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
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

    private static EmpireCompleteHumanView BuildFourActorBattleView(int seat = 1)
    {
        int foe = (seat + 1) % 4;
        var v = new EmpireCompleteHumanView();
        v.Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat,
            IsAlive = true,
            GameId = "fast-capture-test",
            LoadId = "load-fast-1",
            BridgeVersion = ArenaRelease.Current,
            Turn = 127,
            SandboxFrame = 332,
            WorldWidth = 12,
            WorldHeight = 10,
            NumberOfMajorEmpires = 4
        };
        v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = seat, IsSelf = true });
        v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = foe });
        v.Map.HexTilesIncluded = true;
        v.Map.TotalWorldTiles = 120;

        // Visible tiles: row 0 cols 0..7, row 1 cols 0..3
        int[] visibleTiles = { 0, 1, 2, 3, 4, 5, 6, 7, 12, 13, 14, 15 };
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
                BorderDistance = -1
            });
        }
        // Fogged tile 8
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
        v.Map.ExploredTileCount = v.Map.ExploredHexTiles.Count;
        v.Map.VisibleTileCount = visibleTiles.Length;

        // Add 4 visible neighbouring approach tiles around target tile 2: tiles 1, 3, 13, 14 (plus actor at 0)
        var targetHex = v.Map.ExploredHexTiles.Single(h => h.TileIndex == 2);
        foreach (int n in new[] { 1, 3, 13, 14 })
        {
            targetHex.Neighbors.Add(new HexNeighborEdgeDto { TileIndex = n, Column = n % 12, Row = n / 12 });
            var nHex = v.Map.ExploredHexTiles.Single(h => h.TileIndex == n);
            nHex.Neighbors.Add(new HexNeighborEdgeDto { TileIndex = 2, Column = 2, Row = 0 });
        }

        var battle = new BattleCompleteState
        {
            BattleGuid = 99UL,
            BattleState = "ContenderRound",
            IsAmbush = false,
            CurrentRound = 1,
            MaximumRoundCount = 3,
            AttackerEmpireIndex = seat,
            DefenderEmpireIndex = foe,
            EmpirePlayingIndex = seat,
            ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = seat,
                PlayerControlEnabled = true,
                BattleState = "ContenderRound",
                ViewerRole = "Attacker",
                OwnGroupRole = "Attacker",
                OwnContenderVerified = true,
                ForceAIControl = false,
                CurrentTurn = 0,
                VisibleArenaTiles = visibleTiles.ToList()
            },
            Report = new BattleReportDto
            {
                Available = true,
                RoundCount = 1,
                SimulationBattleState = "ContenderRound",
                AttackerEmpireIndex = seat,
                DefenderEmpireIndex = foe
            }
        };

        // 4 own deployed units: 88@0, 89@4, 90@5, 91@6
        (ulong buId, int tile)[] actors = { (88UL, 0), (89UL, 4), (90UL, 5), (91UL, 6) };
        foreach (var (buId, tile) in actors)
        {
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
                    IsTurnFinished = false
                }
            });
        }

        // Visible opposing target at tile 2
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
            DefinitionName = "Unit_Archer"
        });

        v.Military.ActiveBattles.Add(battle);
        return v;
    }

    private static BattleCellResult BuildAttackReply(BattleCellRequest q, bool moving = true)
    {
        int approach = q.PenultimateTileIndex ?? 1;
        return new BattleCellResult
        {
            Succeeded = true,
            Selection = q,
            SandboxFrame = 333,
            Action = moving ? TacticalRules.MoveAttack : TacticalRules.Attack,
            Path = moving ? new List<int> { q.From, approach, q.To } : new List<int>(),
            PenultimateTileIndex = moving ? approach : null,
            Forecast = new BattleExchangeForecast
            {
                OwnBattleUnit = q.Unit,
                ContactTile = q.To,
                AttackerTileIndex = moving ? approach : q.From,
                OwnStrength = 25f,
                ContactStrength = 19f,
                DamageMin = 12f,
                DamageMax = 18f,
                ResponseMin = 4f,
                ResponseMax = 7f
            }
        };
    }

    internal static void Run(Action<string, Action> run)
    {
        run("TacticalFast20-1: LiveBattleChoices and LiveBattleApproaches with inspectBatch match single-cell output byte-for-byte in 1 batch call", () =>
        {
            var view = BuildFourActorBattleView(seat: 1);

            // (a) LiveBattleChoices (battle:99:attacks:2:0 -> 4 actors)
            int singleCallsA = 0;
            var singleChoices = LiveBattleCellPanel.ReadAsync(
                view, 1, 127, "battle:99:attacks:2:0", null,
                (q, _) => { singleCallsA++; return Task.FromResult<BattleCellResult?>(BuildAttackReply(q)); },
                CancellationToken.None).GetAwaiter().GetResult();

            int batchCallsA = 0;
            int fallbackCallsA = 0;
            var batchChoices = LiveBattleCellPanel.ReadAsync(
                view, 1, 127, "battle:99:attacks:2:0", null,
                (q, _) => { fallbackCallsA++; return Task.FromResult<BattleCellResult?>(BuildAttackReply(q)); },
                CancellationToken.None,
                highlights: null,
                inspectBatch: (reqs, _) =>
                {
                    batchCallsA++;
                    Assert(reqs.Count == 4, $"Expected 4 items in batch page, got {reqs.Count}.");
                    return Task.FromResult<BattleCellResult?[]?>(reqs.Select(q => (BattleCellResult?)BuildAttackReply(q)).ToArray());
                }).GetAwaiter().GetResult();

            Assert(singleCallsA == 4 && batchCallsA == 1 && fallbackCallsA == 0,
                $"Expected 4 single calls vs 1 batch call + 0 single fallbacks (got single={singleCallsA}, batch={batchCallsA}, fallback={fallbackCallsA}).");
            Assert(singleChoices.Succeeded && batchChoices.Succeeded &&
                   singleChoices.Feedback == batchChoices.Feedback &&
                   batchChoices.AuditedActions.Count == 0,
                "LiveBattleChoices batch output must be byte-identical to single-cell output.");

            // (b) LiveBattleApproaches (battle:99:unit:88:2:0:approaches -> 4 visible neighbouring approaches)
            int singleCallsB = 0;
            var singleApproaches = LiveBattleCellPanel.ReadAsync(
                view, 1, 127, "battle:99:unit:88:2:0:approaches", null,
                (q, _) => { singleCallsB++; return Task.FromResult<BattleCellResult?>(BuildAttackReply(q, moving: true)); },
                CancellationToken.None).GetAwaiter().GetResult();

            int batchCallsB = 0;
            int fallbackCallsB = 0;
            var batchApproaches = LiveBattleCellPanel.ReadAsync(
                view, 1, 127, "battle:99:unit:88:2:0:approaches", null,
                (q, _) => { fallbackCallsB++; return Task.FromResult<BattleCellResult?>(BuildAttackReply(q, moving: true)); },
                CancellationToken.None,
                highlights: null,
                inspectBatch: (reqs, _) =>
                {
                    batchCallsB++;
                    Assert(reqs.Count == 4, $"Expected 4 approaches in batch page, got {reqs.Count}.");
                    return Task.FromResult<BattleCellResult?[]?>(reqs.Select(q => (BattleCellResult?)BuildAttackReply(q, moving: true)).ToArray());
                }).GetAwaiter().GetResult();

            Assert(singleCallsB == 4 && batchCallsB == 1 && fallbackCallsB == 0,
                $"Expected 4 single approach calls vs 1 batch call + 0 fallbacks (got single={singleCallsB}, batch={batchCallsB}, fallback={fallbackCallsB}).");
            Assert(singleApproaches.Succeeded && batchApproaches.Succeeded &&
                   singleApproaches.Feedback == batchApproaches.Feedback &&
                   batchApproaches.AuditedActions.Count == 0,
                "LiveBattleApproaches batch output must be byte-identical to single-cell output.");
        });

        run("TacticalFast20-2: Batch inspection isolates single-item failure and fails closed on null or mismatched item count", () =>
        {
            var view = BuildFourActorBattleView(seat: 1);

            // Single-item failure (slot 1 null, slot 2 wrong Selection) + verified restriction (slot 3 TooFar) must not poison slot 0!
            var partial = LiveBattleCellPanel.ReadAsync(
                view, 1, 127, "battle:99:attacks:2:0", null,
                (_, _) => throw new InvalidOperationException("Single inspect must not run for 4-item batch."),
                CancellationToken.None,
                highlights: null,
                inspectBatch: (reqs, _) =>
                {
                    var results = new BattleCellResult?[4];
                    results[0] = BuildAttackReply(reqs[0]);
                    results[1] = null; // failed slot
                    results[2] = BuildAttackReply(reqs[0]); // mismatched Selection for slot 2!
                    results[3] = new BattleCellResult
                    {
                        Succeeded = false,
                        Selection = reqs[3],
                        SandboxFrame = 333,
                        ActorRestriction = "TooFar"
                    };
                    return Task.FromResult<BattleCellResult?[]?>(results);
                }).GetAwaiter().GetResult();

            Assert(partial.Succeeded &&
                   partial.Feedback.Contains("88 → (2,0) move_attack", StringComparison.Ordinal) &&
                   partial.Feedback.Contains("89 → (2,0) unconfirmed", StringComparison.Ordinal) &&
                   partial.Feedback.Contains("90 → (2,0) unconfirmed", StringComparison.Ordinal) &&
                   partial.Feedback.Contains("91 → (2,0) The visible target is out of range", StringComparison.Ordinal),
                $"Partial batch isolation mismatch:\n{partial.Feedback}");

            // Fail closed when batch returns null
            var nullBatch = LiveBattleCellPanel.ReadAsync(
                view, 1, 127, "battle:99:attacks:2:0", null,
                (_, _) => throw new InvalidOperationException("Must not fall back to single-cell on null batch."),
                CancellationToken.None,
                highlights: null,
                inspectBatch: (_, _) => Task.FromResult<BattleCellResult?[]?>(null)).GetAwaiter().GetResult();
            Assert(!nullBatch.Succeeded && nullBatch.ErrorCode == "BattleCellUnavailable",
                $"Null batch must fail closed with BattleCellUnavailable, got Succeeded={nullBatch.Succeeded}, Code={nullBatch.ErrorCode}.");

            // Fail closed when batch returns mismatched item count (3 instead of 4, or 5 instead of 4)
            foreach (int wrongLen in new[] { 0, 3, 5 })
            {
                var wrongCount = LiveBattleCellPanel.ReadAsync(
                    view, 1, 127, "battle:99:attacks:2:0", null,
                    (_, _) => throw new InvalidOperationException("Must not fall back to single-cell on mismatched count."),
                    CancellationToken.None,
                    highlights: null,
                    inspectBatch: (reqs, _) =>
                    {
                        var arr = new BattleCellResult?[wrongLen];
                        for (int i = 0; i < Math.Min(wrongLen, reqs.Count); i++)
                            arr[i] = BuildAttackReply(reqs[i]);
                        return Task.FromResult<BattleCellResult?[]?>(arr);
                    }).GetAwaiter().GetResult();
                Assert(!wrongCount.Succeeded && wrongCount.ErrorCode == "BattleCellUnavailable",
                    $"Batch count {wrongLen} (for 4-item page) must fail closed.");
            }
        });

        run("TacticalFast20-3: BattleCellBatchModels round-trip, BridgeApiClient.TryBattleCellsBatchAsync validation, and InspectionAndMetaToolHandler single POST", () =>
        {
            var view = BuildFourActorBattleView(seat: 1);
            var reqs = new ulong[] { 88UL, 89UL, 90UL, 91UL }
                .Select(id => TacticalRules.Select(view, 99UL, id, 2, "inspect")!)
                .ToList();
            Assert(reqs.Count == 4 && reqs.All(r => r != null), "Expected 4 valid battle cell requests.");

            // DTO JSON round-trip
            var wireReq = new BattleCellBatchRequest { Items = reqs };
            var roundReq = JsonSerializer.Deserialize<BattleCellBatchRequest>(JsonSerializer.Serialize(wireReq));
            Assert(roundReq?.Items != null && roundReq.Items.Count == 4 &&
                   roundReq.Items.Select(x => x.Unit).SequenceEqual(new ulong[] { 88UL, 89UL, 90UL, 91UL }),
                "BattleCellBatchRequest JSON round-trip lost items or order.");

            var wireRes = new BattleCellBatchResult { Items = reqs.Select(q => BuildAttackReply(q)).ToList() };
            var roundRes = JsonSerializer.Deserialize<BattleCellBatchResult>(JsonSerializer.Serialize(wireRes));
            Assert(roundRes?.Items != null && roundRes.Items.Count == 4 &&
                   roundRes.Items.All(r => r.Succeeded && r.Forecast?.DamageMin == 12f),
                "BattleCellBatchResult JSON round-trip lost fields.");

            // BridgeApiClient validation + end-to-end InspectionAndMetaToolHandler single POST
            var handler = new MockBridgeHandler();
            using var bridge = new BridgeApiClient(new HttpClient(handler) { BaseAddress = new Uri("http://test.invalid") });
            bridge.BindLiveMatch(new GameOverviewDto
            {
                IsInGame = true,
                PluginVersion = view.Meta.BridgeVersion,
                GameId = view.Meta.GameId,
                LoadId = view.Meta.LoadId
            });
            bridge.BindPlayerTurn(view.Meta.Turn);

            // Reject invalid batches client-side before sending HTTP
            Assert(bridge.TryBattleCellsBatchAsync(Array.Empty<BattleCellRequest>(), CancellationToken.None).GetAwaiter().GetResult() == null,
                "Empty batch must be rejected.");
            var overCapItems = Enumerable.Range(0, BattleScopeGuard.MaxBattleCellBatchSize + 1).Select(i => reqs[i % reqs.Count]).ToList();
            Assert(bridge.TryBattleCellsBatchAsync(overCapItems, CancellationToken.None).GetAwaiter().GetResult() == null,
                $">{BattleScopeGuard.MaxBattleCellBatchSize} item batch must be rejected.");

            var badSeat = JsonSerializer.Deserialize<BattleCellRequest>(JsonSerializer.Serialize(reqs[1]))!;
            badSeat.Viewer = 2;
            Assert(bridge.TryBattleCellsBatchAsync(new[] { reqs[0], badSeat }, CancellationToken.None).GetAwaiter().GetResult() == null,
                "Mismatched viewer batch must be rejected.");

            var badBattle = JsonSerializer.Deserialize<BattleCellRequest>(JsonSerializer.Serialize(reqs[1]))!;
            badBattle.BattleGuid = 100UL;
            Assert(bridge.TryBattleCellsBatchAsync(new[] { reqs[0], badBattle }, CancellationToken.None).GetAwaiter().GetResult() == null,
                "Mismatched battleGuid batch must be rejected.");

            var badTurn = JsonSerializer.Deserialize<BattleCellRequest>(JsonSerializer.Serialize(reqs[1]))!;
            badTurn.Turn = view.Meta.Turn + 1;
            Assert(bridge.TryBattleCellsBatchAsync(new[] { reqs[0], badTurn }, CancellationToken.None).GetAwaiter().GetResult() == null,
                "Mismatched turn batch must be rejected.");

            Assert(handler.Requests.Count == 0, "Invalid batch requests must never hit HTTP.");

            // Mismatched response item count -> fail closed null
            handler.EnqueueJson(new BattleCellBatchResult { Items = new List<BattleCellResult> { BuildAttackReply(reqs[0]) } });
            Assert(bridge.TryBattleCellsBatchAsync(reqs, CancellationToken.None).GetAwaiter().GetResult() == null,
                "Response with mismatched Items.Count must fail closed.");

            // InspectionAndMetaToolHandler dispatches exactly ONE POST /api/v1/empires/1/battle-cells
            handler.Requests.Clear();
            handler.EnqueueJson(wireRes);
            var ctx = new ToolSessionContext(view.Meta.Turn, 1, new ArenaMatchConfig(), bridge, null!, null!);
            var toolRes = new InspectionAndMetaToolHandler().ExecuteAsync(
                ctx,
                new LlmToolCall { Id = "batch-read", Name = "view_panel" },
                TurnToolCatalog.AllSpecs["view_panel"],
                new Dictionary<string, string> { { "tab", "military" }, { "targetId", "battle:99:attacks:2:0" } },
                view,
                CancellationToken.None).GetAwaiter().GetResult();

            Assert(toolRes.Succeeded && toolRes.AuditedActions.Count == 0 &&
                   handler.Requests.Count == 1 &&
                   handler.Requests[0].Method == "POST" &&
                   handler.Requests[0].Path == "/api/v1/empires/1/battle-cells",
                $"Expected single POST /api/v1/empires/1/battle-cells, got {handler.Requests.Count} requests: {string.Join(", ", handler.Requests.Select(r => r.Method + " " + r.Path))}");
        });

        run("TacticalFast20-4: Static source-text safety audit across BattleScopeExtraction, SnapshotSyncHook, BridgeHttpServer.BattleBatch, TacticalOrders, BattleForecast, BattleTargetHighlights", () =>
        {
            string root = FindRepoRoot();
            string ReadCode(string rel)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing expected file: {rel}");
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount > 0 && lineCount <= 980, $"{rel} has {lineCount} lines (cap <= 980).");
                return StripCSharpComments(File.ReadAllText(full));
            }

            string[] strictBridgeFiles =
            {
                "src/HumankindArena.Contracts/BattleCellBatchModels.cs",
                "src/HumankindLLMBridge/Extractors/BattleScopeExtraction.cs",
                "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs",
                "src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs",
                "src/HumankindLLMBridge/SnapshotSyncHook.cs",
                "src/HumankindLLMBridge/Orders/TacticalOrders.cs",
                "src/HumankindLLMBridge/Orders/BattleForecast.cs",
                "src/HumankindLLMBridge/Orders/BattleTargetHighlights.cs",
                "src/HumankindLLMBridge/BridgeHttpServer.BattleBatch.cs"
            };

            foreach (string rel in strictBridgeFiles)
            {
                string code = ReadCode(rel);
                if (rel.EndsWith("SnapshotSyncHook.cs", StringComparison.Ordinal))
                {
                    Assert(!code.Contains("LocalEmpire.", StringComparison.OrdinalIgnoreCase) &&
                           !code.Contains("Sandbox.LocalEmpire", StringComparison.OrdinalIgnoreCase),
                        $"{rel} must never read LocalEmpire properties or Sandbox.LocalEmpire.");
                }
                else
                {
                    Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal), $"{rel} must never reference LocalEmpire.");
                }
                Assert(!code.Contains("EffectMapper", StringComparison.Ordinal), $"{rel} must never reference EffectMapper.");
                Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\bnew\(\)") &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{") &&
                       !code.Contains("^1", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[\w.]+\s*;"),
                    $"{rel} must use strict C# 7.3 / net472 compatible syntax.");
            }

            // BattleScopeExtraction ordering & FoW invariants
            string scopeCode = ReadCode("src/HumankindLLMBridge/Extractors/BattleScopeExtraction.cs");
            Assert(!scopeCode.Contains("DefinitionInspector", StringComparison.Ordinal) &&
                   !scopeCode.Contains("DefinitionEffectCache", StringComparison.Ordinal) &&
                   !scopeCode.Contains("inspect_definition", StringComparison.Ordinal),
                "BattleScopeExtraction.cs must never reference DefinitionInspector or definition caches.");
            int mapIdx = scopeCode.IndexOf("ExtractBattleScopeMap(", StringComparison.Ordinal);
            int battlesIdx = scopeCode.IndexOf("ExtractActiveBattlesForViewer(", StringComparison.Ordinal);
            Assert(mapIdx > 0 && battlesIdx > mapIdx,
                "BattleScopeExtraction must extract arena map BEFORE ActiveBattles so ParticipantWalls.FillVisible sees ExploredHexTiles.");
            Assert(scopeCode.Contains("BattlefieldVisibility.Project(view)", StringComparison.Ordinal) &&
                   scopeCode.Contains("PopulateHexNeighbors(", StringComparison.Ordinal) &&
                   scopeCode.Contains("ViewerMapProjection.ObservedOwner(", StringComparison.Ordinal) &&
                   scopeCode.Contains("ViewerMapProjection.RestrictTerritoryContacts(", StringComparison.Ordinal) &&
                   scopeCode.Contains("ViewerMapProjection.CanSeeImprovements(", StringComparison.Ordinal) &&
                   !scopeCode.Contains("ParticipantSupport.Fill", StringComparison.Ordinal) &&
                   !scopeCode.Contains("FillBattleReinforcements", StringComparison.Ordinal),
                "BattleScopeExtraction must reuse native FoW/wall/neighbor helpers and skip external supports & reinforcements.");

            // SnapshotSyncHook.PlayerBattle placement & cache isolation
            string syncCode = ReadCode("src/HumankindLLMBridge/SnapshotSyncHook.cs");
            int waitIdx = syncCode.IndexOf("internal static EmpireCompleteHumanView PublishedForBattleWait", StringComparison.Ordinal);
            int playerIdx = syncCode.IndexOf("internal static PlayerObservation Player(", StringComparison.Ordinal);
            int battleIdx = syncCode.IndexOf("internal static PlayerObservation PlayerBattle(", StringComparison.Ordinal);
            int getViewIdx = syncCode.IndexOf("public static EmpireCompleteHumanView GetEmpireHumanView(", StringComparison.Ordinal);
            Assert(waitIdx > 0 && playerIdx > waitIdx && battleIdx > playerIdx && getViewIdx > battleIdx,
                "SnapshotSyncHook.PlayerBattle must be placed AFTER Player(...) and never between PublishedForBattleWait and Player.");
            string playerBattleBody = syncCode[battleIdx..getViewIdx];
            Assert(!playerBattleBody.Contains("_cachedFullViews", StringComparison.Ordinal) &&
                   !playerBattleBody.Contains("_cachedOverview", StringComparison.Ordinal) &&
                   !playerBattleBody.Contains("_cachedGodView", StringComparison.Ordinal) &&
                   !playerBattleBody.Contains("_battleWaitPublication", StringComparison.Ordinal) &&
                   !playerBattleBody.Contains("TryComplete(", StringComparison.Ordinal) &&
                   !playerBattleBody.Contains("LocalEmpire", StringComparison.Ordinal) &&
                   playerBattleBody.Contains("BattleScopeExtraction.ExtractPlayerBattleView(", StringComparison.Ordinal) &&
                   playerBattleBody.Contains("PlayerObservation.Capture(", StringComparison.Ordinal),
                "PlayerBattle must be completely isolated from shared HTTP/overview/GodView caches, LocalEmpire, and TryComplete.");

            // BridgeHttpServer cap + route wiring + BattleBatch validation
            string httpCode = ReadCode("src/HumankindLLMBridge/BridgeHttpServer.cs");
            Assert(httpCode.Contains("\"battle-cells\"", StringComparison.Ordinal) &&
                   httpCode.Contains("HandleBattleCellsBatch(", StringComparison.Ordinal),
                "BridgeHttpServer.cs must route POST /api/v1/empires/{seat}/battle-cells to HandleBattleCellsBatch.");
            string batchRouteCode = ReadCode("src/HumankindLLMBridge/BridgeHttpServer.BattleBatch.cs");
            Assert(BattleScopeGuard.MaxBattleCellBatchSize == 8 &&
                   LiveBattleChoices.Size == BattleScopeGuard.MaxBattleCellBatchSize &&
                   !batchRouteCode.Contains("MaxBattleCellBatchSize = 4", StringComparison.Ordinal) &&
                   batchRouteCode.Contains("BattleScopeGuard.ValidateBattleCellsBatch(", StringComparison.Ordinal) &&
                   batchRouteCode.Contains("OrderExecutor.InspectBattleCellsBatch(", StringComparison.Ordinal) &&
                   batchRouteCode.Contains("X-Arena-Game", StringComparison.Ordinal) &&
                   batchRouteCode.Contains("X-Arena-Session", StringComparison.Ordinal) &&
                   batchRouteCode.Contains("X-Arena-Turn", StringComparison.Ordinal),
                "BridgeHttpServer.BattleBatch.cs must single-source BattleScopeGuard.MaxBattleCellBatchSize (8), header pinning, and InspectBattleCellsBatch dispatch.");

            // TacticalOrders / BattleForecast / BattleTargetHighlights micro-capture & 2-capture bracketing
            string tacticalCode = ReadCode("src/HumankindLLMBridge/Orders/TacticalOrders.cs");
            string forecastCode = ReadCode("src/HumankindLLMBridge/Orders/BattleForecast.cs");
            string highlightsCode = ReadCode("src/HumankindLLMBridge/Orders/BattleTargetHighlights.cs");
            Assert(tacticalCode.Contains("SnapshotSyncHook.PlayerBattle(", StringComparison.Ordinal) &&
                   tacticalCode.Contains("InspectBattleCellsBatch(", StringComparison.Ordinal) &&
                   forecastCode.Contains("SnapshotSyncHook.PlayerBattle(", StringComparison.Ordinal) &&
                   !forecastCode.Contains("SnapshotSyncHook.Player(", StringComparison.Ordinal) &&
                   highlightsCode.Contains("SnapshotSyncHook.PlayerBattle(", StringComparison.Ordinal) &&
                   !highlightsCode.Contains("SnapshotSyncHook.Player(", StringComparison.Ordinal) &&
                   highlightsCode.Contains("deferPostCapture:true", StringComparison.Ordinal),
                "Tactical preview paths must use SnapshotSyncHook.PlayerBattle and 2-capture bracketing.");
        });
    }
}
