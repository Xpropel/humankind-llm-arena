using System.Reflection;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-10 Alpha verification suite (Block B — Manual Tactical Combat Closed-Loop &amp; Order 137 Toggle):
/// 1) BattleAckConfigUpdateRequest strict bounds (0..10000) &amp; exact 2-property surface (rejects unknown fields)
/// 2) MR09 P2-1 closure: State17SeenCount unique (gameId, loadId, battleGuid, 17, round) dedup + per-load reset parity
/// 3) POST /api/v1/turn-barrier/battle-ack-config route, BridgeInput strict deserialization, ApplyConfig validation &amp; logging
/// 4) Phase A hold -> Phase B auto-ack Order 137 closed-loop planner proof, strict State 17 lock, zero forbidden constructors
/// 5) Bridge Battle*/Combat*/Siege* MP-EMPTY-CATCH cleanup hygiene, line caps, and strict C# 7.3 net472 compatibility
/// </summary>
public static class MR10BattleAckToggleAndResetTests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    File.Exists(Path.Combine(dir.FullName, "docs", "FallbackAuditAllowlist.json")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repo root.");
        }

        static string StripCommentsAndStrings(string source) =>
            Regex.Replace(
                source,
                @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
                string.Empty,
                RegexOptions.Singleline);

        run("MR10-01: BattleAckConfigUpdateRequest validates delay bounds 0..10000 and exposes strictly two properties", () =>
        {
            Assert(BattleAckShimConstants.DefaultAutoAckBattleResultDelayMs == 1500,
                "Default AutoAckBattleResultDelayMs must remain 1500ms.");
            Assert(BattleAckShimConstants.MaxAutoAckBattleResultDelayMs == 10000,
                "MaxAutoAckBattleResultDelayMs must be bounded at 10000ms.");

            PropertyInfo[] props = typeof(BattleAckConfigUpdateRequest).GetProperties(BindingFlags.Public | BindingFlags.Instance);
            Assert(props.Length == 2,
                $"BattleAckConfigUpdateRequest must expose strictly 2 properties (got {props.Length}).");
            PropertyInfo? autoAckProp = typeof(BattleAckConfigUpdateRequest).GetProperty("AutoAckBattleResult");
            PropertyInfo? delayProp = typeof(BattleAckConfigUpdateRequest).GetProperty("AutoAckBattleResultDelayMs");
            Assert(autoAckProp != null && autoAckProp.PropertyType == typeof(bool?) && autoAckProp.CanWrite,
                "AutoAckBattleResult must be writable bool?.");
            Assert(delayProp != null && delayProp.PropertyType == typeof(int?) && delayProp.CanWrite,
                "AutoAckBattleResultDelayMs must be writable int?.");

            Assert(!new BattleAckConfigUpdateRequest().TryValidate(out string emptyErr) && !string.IsNullOrEmpty(emptyErr),
                "Empty config update request must be rejected.");

            Assert(new BattleAckConfigUpdateRequest { AutoAckBattleResult = false }.TryValidate(out _),
                "autoAckBattleResult=false alone must be accepted.");
            Assert(new BattleAckConfigUpdateRequest { AutoAckBattleResult = true, AutoAckBattleResultDelayMs = 0 }.TryValidate(out _),
                "autoAckBattleResult=true with delay=0 must be accepted.");
            Assert(new BattleAckConfigUpdateRequest { AutoAckBattleResultDelayMs = 10000 }.TryValidate(out _),
                "delay=10000 (upper bound) must be accepted.");
            Assert(new BattleAckConfigUpdateRequest { AutoAckBattleResultDelayMs = 500 }.TryValidate(out _),
                "delay=500 alone must be accepted.");

            foreach (int badDelay in new[] { -1, -100, 10001, int.MinValue, int.MaxValue })
            {
                var reqOnly = new BattleAckConfigUpdateRequest { AutoAckBattleResultDelayMs = badDelay };
                Assert(!reqOnly.TryValidate(out string errOnly) && !string.IsNullOrEmpty(errOnly),
                    $"delay={badDelay} must be rejected.");
                var reqCombo = new BattleAckConfigUpdateRequest { AutoAckBattleResult = true, AutoAckBattleResultDelayMs = badDelay };
                Assert(!reqCombo.TryValidate(out string errCombo) && !string.IsNullOrEmpty(errCombo),
                    $"autoAck=true with delay={badDelay} must be rejected.");
            }
        });

        run("MR10-02: State17SeenCount deduplicates per unique (gameId, loadId, battleGuid, 17, round) and resets on load switch", () =>
        {
            var seen = new HashSet<BattleAckDedupKey>();
            var k1 = new BattleAckDedupKey("g1", "l1", 5064UL, BattleAckShimConstants.StateResultAcknowledge, 12, "seen17");
            var k1Repeat = new BattleAckDedupKey("g1", "l1", 5064UL, BattleAckShimConstants.StateResultAcknowledge, 12, "seen17");
            var kRound = new BattleAckDedupKey("g1", "l1", 5064UL, BattleAckShimConstants.StateResultAcknowledge, 13, "seen17");
            var kBattle = new BattleAckDedupKey("g1", "l1", 5065UL, BattleAckShimConstants.StateResultAcknowledge, 12, "seen17");
            var kLoad = new BattleAckDedupKey("g1", "l2", 5064UL, BattleAckShimConstants.StateResultAcknowledge, 12, "seen17");
            var kGame = new BattleAckDedupKey("g2", "l1", 5064UL, BattleAckShimConstants.StateResultAcknowledge, 12, "seen17");

            Assert(seen.Add(k1) && seen.Count == 1, "First State 17 entry must increment unique count to 1.");
            Assert(!seen.Add(k1Repeat) && seen.Count == 1, "Repeat pump tick for identical State 17 entry must not increment unique count.");
            Assert(seen.Add(kRound) && seen.Count == 2, "Distinct round must count as a distinct State 17 entry.");
            Assert(seen.Add(kBattle) && seen.Count == 3, "Distinct battleGuid must count as a distinct State 17 entry.");
            Assert(seen.Add(kLoad) && seen.Count == 4, "Distinct loadId must count as a distinct State 17 entry.");
            Assert(seen.Add(kGame) && seen.Count == 5, "Distinct gameId must count as a distinct State 17 entry.");
            seen.Clear();
            Assert(seen.Count == 0 && seen.Add(kLoad) && seen.Count == 1,
                "Clearing on load switch must allow fresh per-load counting starting from 0.");

            string root = FindRepoRoot();
            string shim = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "ZeroRenderBattleAckShim.cs"));
            Assert(shim.Contains("int state17NewUniqueInPump = 0;", StringComparison.Ordinal) &&
                   shim.Contains("bool state17ObservedInPump = false;", StringComparison.Ordinal) &&
                   shim.Contains("snap.BattleGuid == 0UL", StringComparison.Ordinal) &&
                   shim.Contains("state17NewUniqueInPump++;", StringComparison.Ordinal) &&
                   shim.Contains("_state17SeenCount = 0;", StringComparison.Ordinal) &&
                   shim.Contains("_lastState17SeenUtcMs = null;", StringComparison.Ordinal) &&
                   shim.Contains("_state17SeenCount += state17NewUniqueInPump;", StringComparison.Ordinal) &&
                   shim.Contains("_lastState17SeenUtcMs = nowUtcMs;", StringComparison.Ordinal) &&
                   !shim.Contains("_state17SeenCount += state17ObservedInPump;", StringComparison.Ordinal),
                "ZeroRenderBattleAckShim.cs must count unique State 17 entries only, reset on load switch, and keep LastState17SeenUtcMs accurate.");

            int resetIdx = shim.IndexOf("_order153Count = 0;", StringComparison.Ordinal);
            int s17ResetIdx = shim.IndexOf("_state17SeenCount = 0;", StringComparison.Ordinal);
            int s17UtcResetIdx = shim.IndexOf("_lastState17SeenUtcMs = null;", StringComparison.Ordinal);
            Assert(resetIdx > 0 && s17ResetIdx > resetIdx && s17UtcResetIdx > resetIdx && (s17UtcResetIdx - resetIdx) < 160,
                "_state17SeenCount and _lastState17SeenUtcMs must reset inside the same load-switch StatsLock block as _order153Count.");
        });

        run("MR10-03: POST /api/v1/turn-barrier/battle-ack-config route is strictly validated and wired lightweight", () =>
        {
            string root = FindRepoRoot();
            string http = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "BridgeHttpServer.cs"));
            string workers = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "BridgeHttpServer.Workers.cs"));
            string shim = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "ZeroRenderBattleAckShim.cs"));
            string input = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "BridgeInput.cs"));

            Assert(http.Split('\n').Length <= 975,
                $"BridgeHttpServer.cs must remain <= 975 lines (got {http.Split('\n').Length}).");
            Assert(http.Contains("req.Method == \"POST\" && path.Equals(\"/api/v1/turn-barrier/battle-ack-config\", StringComparison.OrdinalIgnoreCase)", StringComparison.Ordinal) &&
                   http.Contains("return HandleBattleAckConfigUpdate(req);", StringComparison.Ordinal),
                "BridgeHttpServer.cs must expose POST /api/v1/turn-barrier/battle-ack-config.");

            Assert(workers.Contains("private static (int, string, object) HandleBattleAckConfigUpdate(HttpRequestData req)", StringComparison.Ordinal) &&
                   workers.Contains("BridgeInput.Body<HumankindArena.Contracts.BattleAckConfigUpdateRequest>(req.Body)", StringComparison.Ordinal) &&
                   workers.Contains("ZeroRenderBattleAckShim.ApplyConfig(body)", StringComparison.Ordinal) &&
                   !workers.Contains("battle-ack-config", StringComparison.OrdinalIgnoreCase),
                "BridgeHttpServer.Workers.cs must handle battle-ack-config strictly via BridgeInput.Body without routing it to the heavy worker queue.");

            Assert(shim.Contains("public static BattleAckShimStatsDto ApplyConfig(BattleAckConfigUpdateRequest req)", StringComparison.Ordinal) &&
                   shim.Contains("req.TryValidate(out validationError)", StringComparison.Ordinal) &&
                   shim.Contains("throw new PlayerInputError(validationError);", StringComparison.Ordinal) &&
                   shim.Contains("\"[BattleAckShim] Config updated: autoAckBattleResult=\"", StringComparison.Ordinal) &&
                   shim.Contains("BattleAckShimConstants.MaxAutoAckBattleResultDelayMs", StringComparison.Ordinal) &&
                   shim.Contains("ArgumentOutOfRangeException", StringComparison.Ordinal),
                "ZeroRenderBattleAckShim.ApplyConfig must validate bounds, throw PlayerInputError for HTTP 400, log config updates, and bound the setter.");

            Assert(input.Contains("MissingMemberHandling=MissingMemberHandling.Error", StringComparison.Ordinal) &&
                   input.Contains("if (prop==null || !prop.CanWrite)throw Bad();", StringComparison.Ordinal),
                "BridgeInput.cs must keep rejecting unknown/read-only JSON properties.");
        });

        run("MR10-04: Phase A hold then Phase B toggle emits Order 137 strictly in State 17 with zero forbidden constructors", () =>
        {
            static BattleAckBattleSnapshot MakeBattle(int state) => new BattleAckBattleSnapshot
            {
                BattleGuid = 5064UL,
                BattleState = state,
                CurrentRound = 12,
                MajorEmpires = new List<BattleAckEmpireSnapshot>
                {
                    new BattleAckEmpireSnapshot { EmpireIndex = 0, IsControlledByHuman = true, HasAcknowledged = false, IsParticipant = true }
                }
            };

            var dedup = new Dictionary<BattleAckDedupKey, long>();
            var activeFirst = new Dictionary<BattleAckOrderKey, long>();
            var resultFirst = new Dictionary<BattleAckBattleStateKey, long>();

            // Phase A: AutoAckBattleResult=false holds participant seat 0 at State 17 across >= 3s.
            var phaseAOpts = new BattleAckPlanOptions { IsZeroRenderOrHeadless = true, AutoAckBattleResult = false, AutoAckBattleResultDelayMs = 0 };
            foreach (long ts in new[] { 1000L, 2500L, 4500L, 10000L })
            {
                BattleAckPlanResult hold = BattleAckShimPlanner.Plan(
                    "g1", "l1",
                    new List<BattleAckBattleSnapshot> { MakeBattle(BattleAckShimConstants.StateResultAcknowledge) },
                    new List<BattleAckSessionMemberSnapshot>(),
                    phaseAOpts, ts, dedup, activeFirst, resultFirst);
                Assert(hold.Orders.Count == 0, $"Phase A must emit 0 orders while holding State 17 at t={ts}ms.");
            }

            // Phase B: Toggle AutoAckBattleResult=true, delayMs=0 -> immediately emits Order 137 for seat 0.
            var phaseBOpts = new BattleAckPlanOptions { IsZeroRenderOrHeadless = true, AutoAckBattleResult = true, AutoAckBattleResultDelayMs = 0 };
            BattleAckPlanResult ack = BattleAckShimPlanner.Plan(
                "g1", "l1",
                new List<BattleAckBattleSnapshot> { MakeBattle(BattleAckShimConstants.StateResultAcknowledge) },
                new List<BattleAckSessionMemberSnapshot>(),
                phaseBOpts, 10100L, dedup, activeFirst, resultFirst);
            Assert(ack.Orders.Count == 1 &&
                   ack.Orders[0].OrderId == BattleAckShimConstants.OrderIdResultAck &&
                   ack.Orders[0].EmpireIndex == 0 &&
                   ack.Orders[0].BattleState == BattleAckShimConstants.StateResultAcknowledge,
                "Phase B toggle must immediately emit exactly one Order 137 for participant seat 0 in State 17.");

            // Lock holds across every non-17 state even with AutoAckBattleResult=true, delayMs=0.
            for (int state = 0; state <= 20; state++)
            {
                if (state == BattleAckShimConstants.StateResultAcknowledge)
                    continue;
                BattleAckPlanResult non17 = BattleAckShimPlanner.Plan(
                    "g1", "l1",
                    new List<BattleAckBattleSnapshot> { MakeBattle(state) },
                    new List<BattleAckSessionMemberSnapshot>(),
                    phaseBOpts, 10200L,
                    new Dictionary<BattleAckDedupKey, long>(),
                    new Dictionary<BattleAckOrderKey, long>(),
                    new Dictionary<BattleAckBattleStateKey, long>());
                Assert(!non17.Orders.Any(o => o.OrderId == BattleAckShimConstants.OrderIdResultAck),
                    $"Order 137 must never be emitted in BattleState={state}.");
            }

            string root = FindRepoRoot();
            string shim = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "ZeroRenderBattleAckShim.cs"));
            Assert(shim.Split('\n').Length <= 960,
                $"ZeroRenderBattleAckShim.cs must remain <= 960 lines (got {shim.Split('\n').Length}).");
            Assert(shim.Contains("if (item.BattleState != BattleAckShimConstants.StateResultAcknowledge)", StringComparison.Ordinal),
                "ZeroRenderBattleAckShim.BuildOrder must lock Order 137 strictly to BattleState == 17.");

            foreach (string forbidden in new[]
            {
                "new OrderBattleConfirmation",
                "new OrderBattleSetInstantResolve",
                "new OrderBattleEndDeployment",
                "new OrderBattleEndRound",
                "new OrderBattleUnitActionAcknowledge",
                "new OrderBattleUnitActionServerAcknowledge"
            })
            {
                Assert(!shim.Contains(forbidden, StringComparison.Ordinal),
                    $"ZeroRenderBattleAckShim.cs must never construct {forbidden}.");
            }
        });

        run("MR10-05: MR-10 modified and cleaned Bridge files pass line caps, CaptureDiagnostics wiring, and C# 7.3 hygiene", () =>
        {
            string root = FindRepoRoot();
            string Read(string rel) => File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

            var caps = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["src/HumankindArena.Contracts/BattleAckShimModels.cs"] = 550,
                ["src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs"] = 960,
                ["src/HumankindLLMBridge/BridgeHttpServer.cs"] = 975,
                ["src/HumankindLLMBridge/BridgeHttpServer.Workers.cs"] = 1000,
                ["src/HumankindLLMBridge/BattleRoundReader.cs"] = 1000,
                ["src/HumankindLLMBridge/Extractors/BattleReportFacts.cs"] = 950,
                ["src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.CombatProps.cs"] = 1000,
                ["src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.SquadronMeta.cs"] = 1000,
                ["src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs"] = 970,
                ["src/HumankindLLMBridge/Extractors/SiegeDataMerge.cs"] = 1000,
                ["src/HumankindLLMBridge/Extractors/SeatBattleSight.cs"] = 1000,
                ["src/HumankindLLMBridge/Orders/BattlePreviewOrders.BattleArea.cs"] = 1000,
                ["src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs"] = 1000
            };

            string[] cleanedFiles =
            {
                "src/HumankindLLMBridge/BattleRoundReader.cs",
                "src/HumankindLLMBridge/Extractors/BattleReportFacts.cs",
                "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.CombatProps.cs",
                "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.SquadronMeta.cs",
                "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs",
                "src/HumankindLLMBridge/Extractors/SiegeDataMerge.cs",
                "src/HumankindLLMBridge/Extractors/SeatBattleSight.cs",
                "src/HumankindLLMBridge/Orders/BattlePreviewOrders.BattleArea.cs",
                "src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs"
            };

            foreach (string rel in cleanedFiles)
            {
                string src = Read(rel);
                Assert(src.Contains("CaptureDiagnostics.Unavailable();", StringComparison.Ordinal),
                    $"{rel} must report suppressed native read exceptions via CaptureDiagnostics.Unavailable().");
            }

            foreach (var kv in caps)
            {
                string raw = Read(kv.Key);
                int lines = raw.Split('\n').Length;
                Assert(lines <= kv.Value, $"{kv.Key} exceeds cap {kv.Value} (got {lines}).");
                string code = StripCommentsAndStrings(raw);
                Assert(!code.Contains("float.IsFinite", StringComparison.Ordinal),
                    $"{kv.Key} must not use float.IsFinite.");
                Assert(!code.Contains("is not ", StringComparison.Ordinal),
                    $"{kv.Key} must not use C# 9 'is not' pattern.");
                Assert(!Regex.IsMatch(code, @"(?m)^\s*namespace\s+[^\s;{]+\s*;") &&
                       !Regex.IsMatch(code, @"\bnew\s*\(\s*\)") &&
                       !Regex.IsMatch(code, @"\[\s*\^\d+\s*\]") &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{"),
                    $"{kv.Key} must stay strict C# 7.3 compatible.");
            }
        });
    }
}
