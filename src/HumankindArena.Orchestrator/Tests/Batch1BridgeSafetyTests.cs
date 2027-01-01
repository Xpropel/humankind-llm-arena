using System.Globalization;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Batch 1 (P0-A) offline regression suite for the fairness / failure-semantics contract:
/// <list type="bullet">
/// <item>Four-empire symmetry of the pure <see cref="BridgeViewerSafetyRules"/> helpers and of the
/// per-viewer <see cref="ViewerNotificationTimeline"/> ledger, including prompt-render redaction of
/// foreign-army private stats.</item>
/// <item>Fog-of-war boundaries: explored route-prefix truncation (exhaustive property test), deposit
/// resource fail-closed truth table, foreign-army private-stat exposure helper.</item>
/// <item>GUID escalation guard: own entity accepted, foreign rejected, unresolved GUID / negative owner
/// sentinel rejected, plus a source marker that the Bridge order executor keeps its centralized
/// own-only ownership guard.</item>
/// <item>Timeout three-state truth table (<see cref="OrderOutcomeKind"/>): a Timeout can never be
/// classified as <see cref="OrderOutcomeKind.Failed"/>, and the orchestrator three-state verifier
/// reports PendingOrUnverified for uncovered actions instead of falling through to SUCCESS/FAILED.</item>
/// <item><see cref="ViewerNotificationTimeline"/> first-seen-turn stability, empire isolation, GameId
/// reset and <c>IsNewSince</c> grace-window semantics.</item>
/// <item>Hygiene: no E0/cursor-only UI snapshot references in the Bridge source, Batch 1 files stay
/// modular (&lt;= 1,000 lines), manual 00 stays &lt;= 16,000 chars, and the new DTOs default fail-closed.</item>
/// </list>
/// All tests are deterministic and game-engine-free (no Humankind process required).
/// </summary>
public static partial class ArchitectureUnitTests
{
    private static string Batch1RepoRoot => TestProjectRoot;

    private static void RunBatch1BridgeSafetyTests(Action<string, Action> Run)
    {
        Run("134. Batch1 Four-Empire Symmetry: Ownership Matrix, Notification Timeline Isolation & Foreign-Army Prompt Redaction", () =>
        {
            // (a) The own-only ownership predicate must produce the identical 4x4 matrix for every viewer.
            for (int viewer = 0; viewer < 4; viewer++)
            {
                for (int owner = 0; owner < 4; owner++)
                {
                    bool owned = BridgeViewerSafetyRules.IsEntityOwnedByViewer(viewer, owner);
                    Assert(owned == (viewer == owner),
                        $"Ownership matrix asymmetry: viewer E{viewer} vs owner E{owner} => {owned} (expected {viewer == owner}).");
                    Assert(BridgeViewerSafetyRules.CanExposeForeignArmyPrivateStats(owned) == owned,
                        $"Foreign-army private stats must be exposed iff the army is own: viewer E{viewer} owner E{owner}.");
                }
            }

            // (b) Empire-neutral helpers must behave identically for all four actors (no hidden per-empire state).
            var routeFlags = new List<bool> { true, true, false, true };
            (bool Appeared, bool InLedger, bool Expected)[] resourceTable =
            {
                (false, true, false), (true, true, true), (true, false, false), (false, false, false)
            };
            for (int actor = 0; actor < 4; actor++)
            {
                Assert(BridgeViewerSafetyRules.CountExploredRoutePrefix(routeFlags) == 2,
                    $"Route-prefix helper must be actor-neutral: E{actor} produced unexpected truncation.");
                foreach (var row in resourceTable)
                {
                    Assert(BridgeViewerSafetyRules.IsDepositResourceVisible(row.Appeared, row.InLedger) == row.Expected,
                        $"Deposit visibility helper must be actor-neutral: E{actor} appeared={row.Appeared} ledger={row.InLedger}.");
                }
            }

            // (c) The same notification id observed by four different empires must never cross-talk.
            var timeline = new ViewerNotificationTimeline();
            const string symmetryGame = "batch1-sym-game";
            for (int empire = 0; empire < 4; empire++)
            {
                int firstSeen = timeline.GetFirstSeenTurn(symmetryGame, empire, 4242, 10 + empire);
                Assert(firstSeen == 10 + empire,
                    $"E{empire} notification first-seen must be recorded on its own first sight turn 1{empire} (got {firstSeen}).");
            }
            for (int empire = 0; empire < 4; empire++)
            {
                int stableFirstSeen = timeline.GetFirstSeenTurn(symmetryGame, empire, 4242, 99);
                Assert(stableFirstSeen == 10 + empire,
                    $"E{empire} notification first-seen cross-talk: expected {10 + empire}, got {stableFirstSeen}.");
                Assert(!timeline.IsNewSince(symmetryGame, empire, 4242, 99),
                    $"E{empire} stale notification must not be flagged as new on a much later turn.");
            }

            // (d) Prompt rendering: for every viewer empire, foreign armies keep their public fields but never
            // render private stats (upkeep / experience / stealth). Own-army Upkeep is the positive control.
            string manualsDir = Path.Combine(Batch1RepoRoot, "manuals");
            for (int viewer = 0; viewer < 4; viewer++)
            {
                var (prompt, ownGuid, foreignArmies) = AssembleFourEmpireMilitaryPrompt(viewer, manualsDir);
                Assert(foreignArmies.Count == 3, $"E{viewer}: expected 3 visible foreign armies, found {foreignArmies.Count}.");

                string[] lines = prompt.Replace("`", string.Empty).Split('\n');
                string ownLine = lines.FirstOrDefault(l => l.Contains($"Own Army armyId=\"{ownGuid}\"", StringComparison.Ordinal)) ?? string.Empty;
                Assert(ownLine.Length > 0, $"E{viewer}: own army line must render (prompt-render harness sanity check).");
                Assert(ownLine.Contains("Upkeep=", StringComparison.Ordinal),
                    $"E{viewer}: own army private Upkeep must render for its owner.");

                foreach (var foreign in foreignArmies)
                {
                    string foreignLine = lines.FirstOrDefault(l => l.Contains($"targetId=\"{foreign.Guid}\"", StringComparison.Ordinal)) ?? string.Empty;
                    Assert(foreignLine.Length > 0,
                        $"E{viewer}: visible foreign army E{foreign.Owner} must still render its public visibility line.");
                    Assert(foreignLine.Contains("Str=", StringComparison.Ordinal) && foreignLine.Contains("HP=", StringComparison.Ordinal),
                        $"E{viewer}: foreign army E{foreign.Owner} public Str/HP must remain visible to the viewer.");
                    Assert(!foreignLine.Contains("Upkeep", StringComparison.Ordinal),
                        $"E{viewer}: foreign army E{foreign.Owner} line must not expose private Upkeep: {foreignLine}");
                    Assert(!foreignLine.Contains("Experience", StringComparison.Ordinal),
                        $"E{viewer}: foreign army E{foreign.Owner} line must not expose private Experience: {foreignLine}");
                    Assert(!foreignLine.Contains("Stealth", StringComparison.Ordinal),
                        $"E{viewer}: foreign army E{foreign.Owner} line must not expose private Stealth stats: {foreignLine}");
                    Assert(!prompt.Contains(foreign.SecretArmyUpkeep, StringComparison.Ordinal),
                        $"E{viewer}: prompt leaked foreign army E{foreign.Owner} private Upkeep value `{foreign.SecretArmyUpkeep}`.");
                    Assert(!prompt.Contains(foreign.SecretUnitUpkeep, StringComparison.Ordinal),
                        $"E{viewer}: prompt leaked foreign army E{foreign.Owner} private unit Upkeep value `{foreign.SecretUnitUpkeep}`.");
                    Assert(!prompt.Contains(foreign.SecretExperience, StringComparison.Ordinal),
                        $"E{viewer}: prompt leaked foreign army E{foreign.Owner} private Experience value `{foreign.SecretExperience}`.");
                }
            }
        });

        Run("135. Batch1 Fog-of-War Boundary: Explored Route Prefix Truncation, Deposit Fail-Closed Truth Table & Foreign-Army Redaction", () =>
        {
            // (a) Explicit route-prefix cases from the Batch 1 contract.
            Assert(BridgeViewerSafetyRules.CountExploredRoutePrefix(new List<bool> { true, true, false, true }) == 2,
                "explored=[T,T,F,T] must truncate the route prefix at 2 steps.");
            Assert(BridgeViewerSafetyRules.CountExploredRoutePrefix(new List<bool> { false, true, true, true }) == 0,
                "explored=[F,...] must truncate immediately to 0 steps.");
            Assert(BridgeViewerSafetyRules.CountExploredRoutePrefix(new List<bool> { true, true, true, true, true }) == 5,
                "fully explored route must return the full step count.");
            Assert(BridgeViewerSafetyRules.CountExploredRoutePrefix(new List<bool>()) == 0,
                "empty route must return 0 explored steps.");
            Assert(BridgeViewerSafetyRules.CountExploredRoutePrefix(null) == 0,
                "null route (missing engine path) must fail closed to 0 explored steps.");

            // (b) Exhaustive property test: truncation is exactly the explored prefix, and the first
            // unexplored step is never emitted. 1+2+4+8+16+32+64 = 127 boolean patterns of length 0..6.
            int patternCount = 0;
            for (int len = 0; len <= 6; len++)
            {
                for (int mask = 0; mask < (1 << len); mask++)
                {
                    var flags = new List<bool>(len);
                    for (int i = 0; i < len; i++)
                        flags.Add((mask & (1 << i)) != 0);

                    int prefix = BridgeViewerSafetyRules.CountExploredRoutePrefix(flags);
                    Assert(prefix >= 0 && prefix <= len,
                        $"Route prefix {prefix} out of range 0..{len} for pattern mask {mask}.");
                    for (int i = 0; i < prefix; i++)
                        Assert(flags[i], $"Route prefix {prefix} included unexplored step {i} for pattern mask {mask}.");
                    if (prefix < len)
                        Assert(!flags[prefix], $"Route prefix must stop BEFORE the first unexplored step (pattern mask {mask}).");

                    // Simulate the route emitter: only the explored prefix tile indices may be output.
                    var routeTiles = Enumerable.Range(100, len).ToList();
                    var emittedTiles = routeTiles.Take(prefix).ToList();
                    Assert(emittedTiles.Count == prefix,
                        $"Explored-prefix emitter must output exactly {prefix} tiles (pattern mask {mask}).");
                    Assert(emittedTiles.All(tile => flags[tile - 100]),
                        $"Explored-prefix emitter output an unexplored tile (pattern mask {mask}).");
                    if (prefix < len)
                    {
                        Assert(!emittedTiles.Contains(routeTiles[prefix]),
                            $"Fog boundary tile {routeTiles[prefix]} must never be emitted (pattern mask {mask}).");
                    }
                    patternCount++;
                }
            }
            Assert(patternCount == 127, $"Exhaustive route-prefix property test covered {patternCount} patterns, expected 127.");

            // (c) Deposit resource visibility is fail-closed: visible only when BOTH "appeared for viewer"
            // AND "found in the viewer's own empire ledger" are true.
            Assert(!BridgeViewerSafetyRules.IsDepositResourceVisible(false, true),
                "(appeared=false, ledger=true) must be invisible: unresolved resource must fail closed.");
            Assert(BridgeViewerSafetyRules.IsDepositResourceVisible(true, true),
                "(appeared=true, ledger=true) must be visible.");
            Assert(!BridgeViewerSafetyRules.IsDepositResourceVisible(true, false),
                "(appeared=true, ledger=false) must be invisible: missing ledger entry must fail closed.");
            Assert(!BridgeViewerSafetyRules.IsDepositResourceVisible(false, false),
                "(appeared=false, ledger=false) must be invisible.");
            (bool Appeared, bool InLedger, bool Visible)[] truthTable =
            {
                (false, false, false), (false, true, false), (true, false, false), (true, true, true)
            };
            foreach (var row in truthTable)
            {
                Assert(BridgeViewerSafetyRules.IsDepositResourceVisible(row.Appeared, row.InLedger) == row.Visible,
                    $"Deposit fail-closed truth table mismatch: appeared={row.Appeared} ledger={row.InLedger} => {row.Visible}.");
            }

            // (d) Foreign-army private stats are exposed only for own armies; prompt rendering agrees.
            Assert(BridgeViewerSafetyRules.CanExposeForeignArmyPrivateStats(true),
                "Own army private stats must be eligible for exposure.");
            Assert(!BridgeViewerSafetyRules.CanExposeForeignArmyPrivateStats(false),
                "Foreign army private stats must be desensitized.");

            var (prompt, _, foreignArmies) = AssembleFourEmpireMilitaryPrompt(0, Path.Combine(Batch1RepoRoot, "manuals"));
            string faded = prompt.Replace("`", string.Empty);
            foreach (var foreign in foreignArmies)
            {
                Assert(!faded.Contains(foreign.SecretArmyUpkeep, StringComparison.Ordinal) &&
                       !faded.Contains(foreign.SecretUnitUpkeep, StringComparison.Ordinal) &&
                       !faded.Contains(foreign.SecretExperience, StringComparison.Ordinal),
                    $"E0 prompt must not contain foreign army E{foreign.Owner} private values (upkeep/experience).");
            }

            // (e) The FogOfWar boundary itself: an unexplored tile index must not be emitted even when the
            // engine path itself continues below the cloud.
            var explored = new List<bool> { true, true, false, true, true };
            int visiblePrefix = BridgeViewerSafetyRules.CountExploredRoutePrefix(explored);
            var visibleTiles = Enumerable.Range(500, explored.Count).Take(visiblePrefix).ToList();
            Assert(visiblePrefix == 2 && visibleTiles.SequenceEqual(new[] { 500, 501 }),
                $"Explored prefix must emit exactly the two explored frontier tiles before the cloud (got {visiblePrefix}).");
            Assert(!visibleTiles.Contains(502),
                "The first unexplored (cloud) tile must never be emitted by a route preview.");
        });

        Run("136. Batch1 GUID Ownership Guard: Own Accept / Foreign Reject / Unknown-0 Sentinel Reject", () =>
        {
            // (a) Canonical contract cases.
            Assert(BridgeViewerSafetyRules.IsEntityOwnedByViewer(0, 0),
                "IsEntityOwnedByViewer(0,0) must accept the viewer's own entity (empire 0 is a valid index).");
            Assert(!BridgeViewerSafetyRules.IsEntityOwnedByViewer(0, 1),
                "IsEntityOwnedByViewer(0,1) must reject a foreign entity.");
            Assert(!BridgeViewerSafetyRules.IsEntityOwnedByViewer(-1, 0),
                "IsEntityOwnedByViewer(-1,0) must reject an unknown viewer index.");
            Assert(!BridgeViewerSafetyRules.IsEntityOwnedByViewer(0, -1),
                "IsEntityOwnedByViewer(0,-1) must reject an unresolved owner (unknown GUID / entity 0).");

            // (b) Full matrix + negative sentinels: only an exact, known own-owner match is accepted.
            for (int viewer = 0; viewer < 4; viewer++)
            {
                for (int owner = 0; owner < 4; owner++)
                {
                    Assert(BridgeViewerSafetyRules.IsEntityOwnedByViewer(viewer, owner) == (viewer == owner),
                        $"GUID ownership matrix mismatch at viewer E{viewer} owner E{owner}.");
                }
                for (int unknown = -1; unknown >= -5; unknown--)
                {
                    Assert(!BridgeViewerSafetyRules.IsEntityOwnedByViewer(viewer, unknown),
                        $"Resolved-owner sentinel {unknown} (unknown/0 GUID) must be rejected for viewer E{viewer}.");
                    Assert(!BridgeViewerSafetyRules.IsEntityOwnedByViewer(unknown, viewer),
                        $"Unknown viewer sentinel {unknown} must be rejected even for owner E{viewer}.");
                }
            }
            Assert(!BridgeViewerSafetyRules.IsEntityOwnedByViewer(-1, -1),
                "Unknown viewer + unknown owner must be rejected (fail closed).");

            // (c) T3 own-only enforcement stays centralized in the Bridge order executor (offline regression
            // marker: the Orchestrator cannot reference the net472 Bridge assembly, so the guard contract is
            // verified through its stable result markers rather than by loading the plugin).
            string ordersDir = Path.Combine(Batch1RepoRoot, "src", "HumankindLLMBridge", "Orders");
            Assert(Directory.Exists(ordersDir), $"Bridge Orders directory must exist: {ordersDir}");
            string ordersSource = string.Join("\n", Directory.GetFiles(ordersDir, "*.cs", SearchOption.TopDirectoryOnly)
                .Select(File.ReadAllText));
            Assert(ordersSource.Contains("ValidateOwnOnlyEntities", StringComparison.Ordinal),
                "Bridge order executor must keep the centralized own-only entity validation entry point.");
            Assert(ordersSource.Contains("OwnershipGuard", StringComparison.Ordinal),
                "Bridge order executor must mark own-only rejections with the OwnershipGuard result status.");
            Assert(ordersSource.Contains("NotOwned", StringComparison.Ordinal),
                "Bridge order executor must return NotOwned for foreign/unknown own-only targets.");
        });

        Run("Ownership read failures block dispatch without asserting an ownership loss", () =>
        {
            string Source(string file) => string.Concat(File.ReadAllText(Path.Combine(
                Batch1RepoRoot, "src", "HumankindLLMBridge", "Orders", file)).Where(c => !char.IsWhiteSpace(c)));
            string own = Source("OrderExecutor.Ownership.cs");
            string deferred = Source("OrderExecutorCore.V064Helpers.cs");
            string core = Source("OrderExecutorCore.cs");
            const string unavailable = "returnRosterUnavailable(actionId,actionType);";
            Assert(own.Contains("if(mutex==null)" + unavailable) &&
                own.Contains("Monitor.TryEnter(mutex,1200,reftaken);") &&
                own.Contains("if(!taken||!ReferenceEquals(mutex,SandboxAccess.GetAiApiMutex())||" +
                    "FindMajorEmpire(empireIndex)==null)" + unavailable),
                "Unavailable ownership snapshots must stop before checking entity membership.");
            Assert(own.Contains("finally{if(taken)Monitor.Exit(mutex);}returnVerifyPendingOwnGuidsOnMainThread(") &&
                deferred.Contains("if(!ok)" + unavailable + "if(rejected.HasValue){returnFailOwned(") &&
                deferred.Contains("if(squadronRejected)returnFailOwned("),
                "An incomplete main-thread read must remain distinct from a failed membership check.");
            Assert(own.Contains("OrderType=\"OwnershipGuard\",OrderResponse=\"NotOwned\",OutcomeKind=OrderOutcomeKind.Failed") &&
                own.Contains("ActionId=actionId,ActionType=actionType,Succeeded=false," +
                    "OrderType=\"OwnershipGuard\",OrderResponse=\"RosterUnavailable\"," +
                    "OutcomeKind=OrderOutcomeKind.Failed,IsTimeout=false," +
                    "Message=\"Noordersent.Yourrostercouldnotbeverified.Refreshyourplayerviewbeforedeciding.\"};"),
                "The guard should return the exact action identity, without a native ticket or pending timeout.");
            Assert(core.Contains("ownershipFailure=ValidateOwnOnlyEntities(empireIndex,actionId,actionType,key,p);" +
                "if(ownershipFailure!=null){isSimOrder=false;returnownershipFailure;}returnTryDispatchProgressionAndEvents("),
                "A rejected ownership check must stop the current action before any handler can post an order.");
        });

        Run("137. Batch1 Timeout Three-State: ClassifyOrderOutcome Truth Table & VerifySimulationStateDiffOutcome Pending/Failed Semantics", () =>
        {
            // (a) Pure classification truth table (Timeout can never be Failed; unverified success is Pending).
            (string? Response, bool Succeeded, bool Confirmed, OrderOutcomeKind Expected)[] cases =
            {
                ("Valid", true, true, OrderOutcomeKind.Applied),
                ("Valid", true, false, OrderOutcomeKind.PendingOrUnverified),
                (null, true, true, OrderOutcomeKind.Applied),
                ("Timeout", false, false, OrderOutcomeKind.PendingOrUnverified),
                ("Timeout", true, false, OrderOutcomeKind.PendingOrUnverified),
                ("Timeout", true, true, OrderOutcomeKind.Applied),
                ("TIMEOUT: PostAndWaitOrder exceeded 5000ms", false, false, OrderOutcomeKind.PendingOrUnverified),
                ("post Timeout 5000ms", false, true, OrderOutcomeKind.Applied),
                ("Invalid", false, false, OrderOutcomeKind.Failed),
                ("Rejected", false, false, OrderOutcomeKind.Failed),
                ("Exception", false, false, OrderOutcomeKind.Failed),
                ("NullTicket", false, false, OrderOutcomeKind.Failed),
                ("", false, false, OrderOutcomeKind.Failed),
                (null, false, false, OrderOutcomeKind.Failed),
            };
            foreach (var c in cases)
            {
                OrderOutcomeKind actual = BridgeViewerSafetyRules.ClassifyOrderOutcome(c.Response, c.Succeeded, c.Confirmed);
                Assert(actual == c.Expected,
                    $"ClassifyOrderOutcome(response={c.Response ?? "<null>"}, succeeded={c.Succeeded}, confirmed={c.Confirmed}) => {actual}, expected {c.Expected}.");
            }

            // (b) Exhaustively: no Timeout-labelled response may ever be classified as a hard failure.
            string[] timeoutResponses = { "Timeout", "TIMEOUT", "timeout", "Order Timeout after 5000ms", "PostAndWaitOrder: Timeout", "TimeoutPendingVerification" };
            foreach (string response in timeoutResponses)
            {
                for (int succeededFlag = 0; succeededFlag < 2; succeededFlag++)
                {
                    for (int confirmedFlag = 0; confirmedFlag < 2; confirmedFlag++)
                    {
                        Assert(BridgeViewerSafetyRules.ClassifyOrderOutcome(response, succeededFlag == 1, confirmedFlag == 1) != OrderOutcomeKind.Failed,
                            $"Timeout response `{response}` must never be classified as Failed (succeeded={succeededFlag == 1}, confirmed={confirmedFlag == 1}).");
                    }
                }
            }

            // (c) Wire-value stability: result DTO defaults fail closed to Failed, and the enum ordinals are contract.
            Assert((int)OrderOutcomeKind.Failed == 0 && (int)OrderOutcomeKind.Applied == 1 && (int)OrderOutcomeKind.PendingOrUnverified == 2,
                "OrderOutcomeKind wire ordinals must stay Failed=0 / Applied=1 / PendingOrUnverified=2.");
            Assert(new GameActionResultDto().OutcomeKind == OrderOutcomeKind.Failed,
                "GameActionResultDto.OutcomeKind must default to Failed (fail closed).");

            // (d) Orchestrator verifier path for an action with NO domain state-diff rule: the bridge response
            // is the only evidence, so Timeout and Valid must both be PendingOrUnverified — never SUCCESS.
            var before = BuildBaseEra1View();
            var after = BuildBaseEra1View();
            var uncoveredCmd = new GameActionCommandDto
            {
                ActionId = "batch1-uncovered",
                ActionType = "send_message", // deliberately not covered by any TryVerify*Diff domain rule
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            };

            var (timeoutOutcome, timeoutFeedback) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                0, uncoveredCmd,
                new GameActionResultDto { Succeeded = false, OrderResponse = "Timeout", IsTimeout = true, Message = "post timed out" },
                before, after);
            Assert(timeoutOutcome == OrderOutcomeKind.PendingOrUnverified,
                $"Uncovered action + Timeout must be PendingOrUnverified (got {timeoutOutcome}).");
            Assert(timeoutFeedback.Contains("PENDING", StringComparison.Ordinal),
                $"Uncovered action + Timeout feedback must announce PENDING: {timeoutFeedback}");

            var (validOutcome, validFeedback) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                0, uncoveredCmd,
                new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" },
                before, after);
            Assert(validOutcome == OrderOutcomeKind.PendingOrUnverified,
                $"Uncovered action + Valid (no state diff rule) must be PendingOrUnverified (got {validOutcome}).");
            Assert(validFeedback.Contains("PENDING", StringComparison.Ordinal),
                $"Uncovered action + Valid feedback must announce PENDING: {validFeedback}");

            var (invalidOutcome, _) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                0, uncoveredCmd,
                new GameActionResultDto { Succeeded = false, OrderResponse = "Invalid", Message = "Sandbox rejected order" },
                before, after);
            Assert(invalidOutcome == OrderOutcomeKind.Failed,
                $"Uncovered action + Invalid must be Failed (got {invalidOutcome}).");

            var (rejectedOutcome, _) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                0, uncoveredCmd,
                new GameActionResultDto { Succeeded = false, OrderResponse = "Rejected" },
                before, after);
            Assert(rejectedOutcome == OrderOutcomeKind.Failed,
                $"Uncovered action + Rejected must be Failed (got {rejectedOutcome}).");

            var (exceptionOutcome, _) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                0, uncoveredCmd,
                new GameActionResultDto { Succeeded = false, OrderResponse = "Exception", Message = "null ticket" },
                before, after);
            Assert(exceptionOutcome == OrderOutcomeKind.Failed,
                $"Uncovered action + Exception must be Failed (got {exceptionOutcome}).");

            // (e) Covered action: a Timeout with a CONFIRMED state diff is timeout-recovered => Applied;
            // a Timeout with NO state diff stays PendingOrUnverified (never Failed, never auto-retried).
            var beforeMove = BuildBaseEra1View();
            var afterMove = BuildBaseEra1View();
            afterMove.Military.OwnArmies[0].TileIndex = 15 * 76 + 24;
            afterMove.Military.OwnArmies[0].Column = 24;
            var moveCmd = new GameActionCommandDto
            {
                ActionId = "batch1-move-timeout",
                ActionType = "move_army",
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["armyGuid"] = "501",
                    ["tileIndex"] = (15 * 76 + 24).ToString(CultureInfo.InvariantCulture)
                }
            };

            var (recoveredOutcome, _) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                0, moveCmd,
                new GameActionResultDto { Succeeded = false, OrderResponse = "Timeout", IsTimeout = true },
                beforeMove, afterMove);
            Assert(recoveredOutcome == OrderOutcomeKind.Applied,
                $"Timeout + confirmed state diff must be Applied (timeout-recovered), got {recoveredOutcome}.");

            var (pendingOutcome, pendingFeedback) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                0, moveCmd,
                new GameActionResultDto { Succeeded = false, OrderResponse = "Timeout", IsTimeout = true },
                beforeMove, BuildBaseEra1View());
            Assert(pendingOutcome == OrderOutcomeKind.PendingOrUnverified,
                $"Covered action + Timeout with no state diff must be PendingOrUnverified (got {pendingOutcome}).");
            Assert(pendingFeedback.Contains("PENDING", StringComparison.Ordinal),
                $"Timeout pending feedback must announce PENDING: {pendingFeedback}");

            Assert(SimulationOrderToolHandler.IsTimeoutResult(new GameActionResultDto { OrderResponse = "Timeout" }),
                "IsTimeoutResult must detect the Timeout order response.");
            Assert(!SimulationOrderToolHandler.IsTimeoutResult(new GameActionResultDto { OrderResponse = "Valid", Succeeded = true }),
                "IsTimeoutResult must not flag a Valid order response as timeout.");
        });

        Run("138. Batch1 ViewerNotificationTimeline FirstSeenTurn: Stable First Sight, New-This-Turn, Empire Isolation, GameId/ResetGame & IsNewSince Grace", () =>
        {
            // (a) First-seen turn is recorded once and stays stable across later turns.
            var timeline = new ViewerNotificationTimeline();
            Assert(timeline.GetFirstSeenTurn("game-A", 0, 42, 10) == 10,
                "First observation of notification 42 must be recorded on the current turn 10.");
            Assert(timeline.GetFirstSeenTurn("game-A", 0, 42, 11) == 10,
                "Notification 42 first-seen must stay 10 when re-observed on turn 11.");
            Assert(timeline.GetFirstSeenTurn("game-A", 0, 42, 12) == 10,
                "Notification 42 first-seen must stay 10 when re-observed on turn 12.");
            Assert(timeline.IsNewSince("game-A", 0, 42, 10),
                "A notification first observed this turn must be flagged new on that turn.");
            Assert(!timeline.IsNewSince("game-A", 0, 42, 11),
                "A notification first observed on turn 10 must not be flagged new on turn 11.");

            // (b) A genuinely new notification is first seen on the current turn.
            Assert(timeline.GetFirstSeenTurn("game-A", 0, 43, 11) == 11,
                "New notification 43 must be first seen on turn 11.");
            Assert(timeline.IsNewSince("game-A", 0, 43, 11),
                "Newly observed notification 43 must be flagged new on its first-seen turn.");
            Assert(!timeline.IsNewSince("game-A", 0, 43, 12),
                "With default graceTurns=1, notification 43 must no longer be new on turn 12.");

            // (c) Empire isolation: same notification id, different empires => independent first-seen turns.
            Assert(timeline.GetFirstSeenTurn("game-A", 1, 42, 15) == 15,
                "Empire 1 must record its own first-seen turn for the same notification id 42.");
            Assert(timeline.GetFirstSeenTurn("game-A", 0, 42, 16) == 10,
                "Empire 0 first-seen for notification 42 must be unaffected by empire 1 (empire isolation).");
            Assert(timeline.GetFirstSeenTurn("game-A", 2, 42, 17) == 17,
                "Empire 2 must record its own first-seen turn for notification 42.");
            Assert(timeline.GetFirstSeenTurn("game-A", 3, 42, 18) == 18,
                "Empire 3 must record its own first-seen turn for notification 42.");

            // (d) GameId change starts a fresh ledger so notifications from a previous match cannot leak.
            Assert(timeline.GetFirstSeenTurn("game-B", 0, 42, 30) == 30,
                "A GameId change must reset the ledger: notification 42 must be re-registered on turn 30.");
            Assert(!timeline.IsNewSince("game-B", 0, 42, 31),
                "After a GameId change, the re-registered notification must not be flagged new after its first-sight turn.");

            // (e) ResetGame explicitly clears the ledger while binding the new game id.
            timeline.ResetGame("game-A");
            Assert(timeline.GetFirstSeenTurn("game-A", 0, 42, 40) == 40,
                "After ResetGame(game-A), notification 42 must be re-registered on turn 40.");
            timeline.ResetGame("game-C");
            Assert(timeline.GetFirstSeenTurn("game-C", 0, 900, 5) == 5,
                "After ResetGame(game-C), a brand-new notification must be first seen on the current turn.");
            Assert(!timeline.IsNewSince("game-C", 0, 900, 6),
                "After ResetGame, an old notification must not stay new on the next turn.");

            // (f) IsNewSince grace window is inclusive of the current turn and clamps graceTurns below 1 to 1.
            var graceTimeline = new ViewerNotificationTimeline();
            Assert(graceTimeline.GetFirstSeenTurn("game-G", 2, 777, 20) == 20,
                "Grace-window test baseline: notification 777 must be first seen on turn 20.");
            Assert(graceTimeline.IsNewSince("game-G", 2, 777, 20, graceTurns: 2),
                "graceTurns=2 must include the current (first-seen) turn.");
            Assert(graceTimeline.IsNewSince("game-G", 2, 777, 21, graceTurns: 2),
                "graceTurns=2 must include the immediately following turn (age 1).");
            Assert(!graceTimeline.IsNewSince("game-G", 2, 777, 22, graceTurns: 2),
                "graceTurns=2 must expire once the notification age reaches 2 turns.");
            Assert(graceTimeline.IsNewSince("game-G", 2, 777, 20, graceTurns: 0),
                "graceTurns<1 must clamp to 1 and still include the current turn.");
            Assert(!graceTimeline.IsNewSince("game-G", 2, 777, 21, graceTurns: 0),
                "graceTurns<1 must clamp to 1 (notification age 1 is no longer new).");

            // (g) Thread safety: concurrent first observations of one notification converge on one first-seen turn.
            var concurrentTimeline = new ViewerNotificationTimeline();
            var observed = new System.Collections.Concurrent.ConcurrentBag<int>();
            Parallel.For(0, 64, _ => observed.Add(concurrentTimeline.GetFirstSeenTurn("game-T", 3, 555, 77)));
            Assert(observed.Count == 64 && observed.All(turn => turn == 77),
                "Thread-safe GetFirstSeenTurn must return the same first-seen turn to all concurrent observers.");
            Assert(concurrentTimeline.GetFirstSeenTurn("game-T", 3, 555, 78) == 77,
                "Concurrent first observation must have recorded turn 77 exactly once.");
        });

        Run("139. Batch1 E0/Cursor UI Snapshot Ban: Comment-Aware Bridge Source Scan for 10 Forbidden UISnapshots", () =>
        {
            // Trap 1 of the implementation contract: E0 (LocalEmpire) / cursor-state UI snapshots must never be
            // consumed by any empire's view. Offline verification is a source scan (the plugin assembly cannot be
            // loaded in the orchestration test host). Documentation comments may NAME the banned snapshots to
            // explain why they are avoided; only executable code references are violations.
            string[] forbiddenSnapshots =
            {
                "AllSettlementsWindowSnapshot",
                "ReligionUISnapshot",
                "DiplomaticSnapshot",
                "SettlementCursorSnapshot",
                "ArmyCursorSnapshot",
                "DiplomaticCursorSnapshot",
                "MinorPatronageSnapshot",
                "TechnologyScreenSnapshot",
                "CivilizationEvolutionsScreenSnapshot",
                "ArtificialWondersSnapshot"
            };

            string bridgeRoot = Path.Combine(Batch1RepoRoot, "src", "HumankindLLMBridge");
            Assert(Directory.Exists(bridgeRoot), $"Bridge source root must exist: {bridgeRoot}");
            string[] bridgeFiles = Directory.GetFiles(bridgeRoot, "*.cs", SearchOption.AllDirectories)
                .Where(path => !path.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase) &&
                               !path.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            Assert(bridgeFiles.Length >= 20,
                $"Bridge source scan expected at least 20 .cs files, found {bridgeFiles.Length} (path resolution problem?).");

            var violations = new List<string>();
            foreach (string file in bridgeFiles)
            {
                string code = StripCSharpComments(File.ReadAllText(file));
                foreach (string snapshot in forbiddenSnapshots)
                {
                    if (code.Contains(snapshot, StringComparison.Ordinal))
                        violations.Add($"{Path.GetFileName(file)} references {snapshot}");
                }
            }
            Assert(violations.Count == 0,
                "Batch 1 forbids E0/cursor-only UI snapshot reads in the Bridge. Violations: " + string.Join("; ", violations));

            // The scanner must be trustworthy: it strips the documentation-only mentions currently present in
            // the Bridge (DiplomacyAndMinorExtractor / DiplomacyAndMinorL1Access comments), so a raw scan would
            // find names while the comment-aware scan must not. Verify stripping is actually happening.
            string extractorPath = Path.Combine(bridgeRoot, "Extractors", "DiplomacyAndMinorExtractor.cs");
            Assert(File.Exists(extractorPath), $"Expected Bridge extractor file at {extractorPath}");
            string rawExtractor = File.ReadAllText(extractorPath);
            string strippedExtractor = StripCSharpComments(rawExtractor);
            Assert(rawExtractor.Length > strippedExtractor.Length,
                "Comment-aware scanner must remove comment text (raw extractor is longer than its stripped code).");
        });

        Run("140. Batch1 Hygiene: New-File Size Guard, Manual 00 Budget, Fail-Closed DTO Defaults & Safety-Rule Default Semantics", () =>
        {
            // (a) New Batch 1 files must stay modular (Test #96 enforces the same for every src/*.cs; this is the
            // explicit guard for the files introduced by Batch 1, including this test suite itself).
            string[] batch1Files =
            {
                Path.Combine(Batch1RepoRoot, "src", "HumankindArena.Orchestrator", "Tests", "Batch1BridgeSafetyTests.cs"),
                Path.Combine(Batch1RepoRoot, "src", "PlayerScope","BridgeGuard","BridgeViewerSafetyRules.cs"),
                Path.Combine(Batch1RepoRoot, "src", "PlayerScope","BridgeGuard","ViewerNotificationTimeline.cs")
            };
            foreach (string file in batch1Files)
            {
                Assert(File.Exists(file), $"Batch 1 file must exist: {file}");
                int lines = File.ReadAllLines(file).Length;
                Assert(lines <= 1000, $"Batch 1 file {Path.GetFileName(file)} exceeds 1,000 lines ({lines}).");
            }

            // (b) Manual chapter 00 must stay within the 16,000-character single-source-of-truth budget
            // (Test #96 asserts this too; kept here so the Batch 1 hygiene report has a direct assertion).
            string manual00 = Path.Combine(Batch1RepoRoot, "manuals", "00_core_rules_charter.md");
            Assert(File.Exists(manual00), $"Manual 00 must exist: {manual00}");
            int manualChars = File.ReadAllText(manual00).Length;
            Assert(manualChars <= 16_000, $"manual 00_core_rules_charter.md grew to {manualChars} chars (> 16000).");

            // (c) Safety helpers default fail-closed.
            Assert(BridgeViewerSafetyRules.ClassifyOrderOutcome(null, succeeded: false, stateDiffConfirmed: false) == OrderOutcomeKind.Failed,
                "Null/unclassifiable order outcome must default to Failed.");
            Assert(BridgeViewerSafetyRules.CountExploredRoutePrefix(null) == 0,
                "Null route exploration list must default to 0 explored steps.");
            Assert(!BridgeViewerSafetyRules.IsDepositResourceVisible(false, false),
                "Deposit visibility must default fail-closed.");
            Assert(!BridgeViewerSafetyRules.IsEntityOwnedByViewer(-1, -1),
                "Unknown ownership must default to NotOwned.");
            Assert(!BridgeViewerSafetyRules.CanExposeForeignArmyPrivateStats(false),
                "Foreign-army private stats must default to redacted.");
            Assert(new ViewerNotificationTimeline().GetFirstSeenTurn(string.Empty, 0, 1, 7) == 7,
                "A fresh ViewerNotificationTimeline must register the first sight on the given current turn.");

            // (d) Batch 1 DTO fields default fail-closed / unknown-sentinel (renderers must not fabricate zeros).
            var actionResult = new GameActionResultDto();
            Assert(actionResult.OutcomeKind == OrderOutcomeKind.Failed && !actionResult.IsTimeout,
                "GameActionResultDto must default to OutcomeKind=Failed, IsTimeout=false.");

            var notification = new TurnNotificationDto();
            Assert(notification.FirstSeenTurn == -1 && !notification.IsNewThisTurn,
                "TurnNotificationDto must default to FirstSeenTurn=-1, IsNewThisTurn=false.");

            var battle = new BattleCompleteState();
            Assert(battle.BattleTileIndex == -1 && battle.BattleColumn == -1 && battle.BattleRow == -1 &&
                   battle.CurrentRound == null && battle.MaximumRoundCount == null && battle.CanHumanInstantResolve == null,
                "BattleCompleteState must default battle theatre coordinates to -1 and unobserved rounds and instant resolution to null.");

            var route = new RoutePreviewResponseDto();
            Assert(route.Steps.Count == 0 && !route.TruncatedByUnexplored && route.UnexploredBoundaryTileIndex == -1,
                "RoutePreviewResponseDto must default Steps=[], TruncatedByUnexplored=false, UnexploredBoundaryTileIndex=-1.");

            var routeStep = new RouteStepDto();
            Assert(routeStep.TileIndex == -1 && routeStep.StepIndex == 0 && !routeStep.IsExplored &&
                   routeStep.CrossesRiver==null && routeStep.RemainingMpAfter==null && routeStep.TransitionCost==null && !routeStep.IsEmbarkation,
                "RouteStepDto must default TileIndex=-1 with unknown costs and river crossing.");

            var district = new DistrictCompleteState();
            Assert(district.InactiveFlags == null && district.FortificationLevel == null &&
                   district.HealthRatio == null && district.RansackHealthRatio==null && district.Yields != null && district.PublicOrderNet==null &&
                   district.PollutionNet==null && district.PollutionHealingNet==null,
                "Missing district data must be distinct from an observed zero or destroyed site.");

            var hex = new HexTileCompleteState();
            Assert(hex.PoiName.Length == 0 && hex.Biome.Length == 0 && hex.LandmarkName.Length == 0 && hex.NaturalWonderName.Length == 0,
                "HexTileCompleteState must default empty Biome/PoiName/LandmarkName/NaturalWonderName.");

            var diplomacy = new DiplomacyCompleteState();
            Assert(diplomacy.LiegeEmpireIndex == -1 && diplomacy.VassalEmpireIndices.Count == 0,
                "DiplomacyCompleteState must default LiegeEmpireIndex=-1 and an empty vassal list.");

            var relation = new MajorDiplomaticRelationDto();
            Assert(relation.PendingTreatyPropositions.Count == 0 && relation.WarStartingTurn == -1 &&
                   relation.IsAtWar == null && relation.OtherEraIndex == null && relation.OtherIsAlive == null &&
                   !relation.MyCurrentWarScore.HasValue && !relation.TheirCurrentWarScore.HasValue &&
                   !relation.MyWarScore.HasValue && !relation.TheirWarScore.HasValue &&
                   !relation.MyWarSupport.HasValue && !relation.TheirWarSupport.HasValue,
                "MajorDiplomaticRelationDto must default empty treaty propositions, WarStartingTurn=-1, unknown peer/war state and unobserved war score/support.");

            var minor = new MinorFactionRelationDto();
            Assert(minor.MoneyInvestmentLevel == null && minor.InfluenceInvestmentLevel == null &&
                   minor.PatronageLevelApplied == null && minor.EnactTreatyFailures.Count == 0 && minor.EnactTreatyCosts.Count == 0,
                "MinorFactionRelationDto must default investment levels / PatronageLevelApplied to unknown and empty treaties.");

            var grievance = new GrievanceDto();
            Assert(grievance.TargetTerritoryIndex == -1 && grievance.TargetGainType.Length == 0 && grievance.TargetGainParamName.Length == 0,
                "GrievanceDto must default TargetTerritoryIndex=-1 and empty raw GainType/GainParamName.");

            var demand = new DemandDto();
            Assert(demand.TargetTerritoryIndex == -1 && demand.TargetGainType.Length == 0 && demand.TargetGainParamName.Length == 0,
                "DemandDto must default TargetTerritoryIndex=-1 and empty raw GainType/GainParamName.");
        });
    }

    /// <summary>
    /// Builds a viewer-relative four-empire military view: one own army with a non-zero private Upkeep
    /// (positive control) and one visible foreign army per other empire, each carrying unique private
    /// Upkeep / Experience / Stealth values that must never reach the prompt.
    /// </summary>
    private static (string Prompt, ulong OwnGuid, List<(ulong Guid, int Owner, string SecretArmyUpkeep, string SecretUnitUpkeep, string SecretExperience)> Foreign)
        AssembleFourEmpireMilitaryPrompt(int viewerEmpireIndex, string manualsDir)
    {
        var view = BuildBaseEra1View();
        view.Meta.EmpireIndex = viewerEmpireIndex;
        view.Meta.EmpireName = $"Empire{viewerEmpireIndex}";
        view.Meta.GameId = $"batch1-t8-symmetry-{viewerEmpireIndex}";
        view.Meta.NumberOfMajorEmpires = 4;
        view.Military.OwnArmies.Clear();
        view.Military.VisibleForeignArmies.Clear();

        ulong ownGuid = 5000UL + (ulong)viewerEmpireIndex;
        var ownArmy = new ArmyCompleteState
        {
            ArmyGuid = ownGuid,
            OwnerEmpireIndex = viewerEmpireIndex,
            Name = $"OwnArmy{viewerEmpireIndex}",
            Column = 20,
            Row = 15,
            TileIndex = 15 * 76 + 20,
            TerritoryIndex = 3,
            MovementSpeed = 4f,
            CombatStrength = 40f,
            HealthRatio = 1f,
            Upkeep = 12.5f + viewerEmpireIndex,
            CanMoveOnWater = false,
            IsLocked = false
        };
        ownArmy.Units.Add(new UnitCompleteState
        {
            UnitGuid = 9000UL + (ulong)viewerEmpireIndex,
            DefinitionName = "Unit_Era1_Scout",
            CombatStrength = 20f,
            HealthRatio = 1f,
            MovementRatio = 1f,
            Upkeep = 4.5f,
            Experience = 7.5f
        });
        view.Military.OwnArmies.Add(ownArmy);

        var foreignArmies = new List<(ulong Guid, int Owner, string SecretArmyUpkeep, string SecretUnitUpkeep, string SecretExperience)>();
        for (int owner = 0; owner < 4; owner++)
        {
            if (owner == viewerEmpireIndex)
                continue;

            ulong guid = 6000UL + (ulong)owner;
            float secretArmyUpkeep = 7777.5f + owner;
            float secretUnitUpkeep = 8888.5f + owner;
            float secretExperience = 9999.5f + owner;

            var foreignArmy = new ArmyCompleteState
            {
                ArmyGuid = guid,
                OwnerEmpireIndex = owner,
                Name = $"ForeignArmy{owner}",
                Column = 30 + owner,
                Row = 20,
                TileIndex = 20 * 76 + 30 + owner,
                TerritoryIndex = 2,
                MovementSpeed = 4f,
                CombatStrength = 25f,
                HealthRatio = 0.5f,
                Upkeep = secretArmyUpkeep,
                StealthValue = 123.5f,
                StealthMax = 400f,
                StealthDetection = 11.5f
            };
            foreignArmy.Units.Add(new UnitCompleteState
            {
                UnitGuid = 9100UL + (ulong)owner,
                DefinitionName = "Unit_Era1_Warrior",
                CombatStrength = 15f,
                HealthRatio = 0.5f,
                MovementRatio = 1f,
                Upkeep = secretUnitUpkeep,
                Experience = secretExperience,
                VeterancyLevel = 3f
            });
            view.Military.VisibleForeignArmies.Add(foreignArmy);

            foreignArmies.Add((
                guid,
                owner,
                secretArmyUpkeep.ToString("0.0", CultureInfo.InvariantCulture),
                secretUnitUpkeep.ToString("0.0", CultureInfo.InvariantCulture),
                secretExperience.ToString("0.0", CultureInfo.InvariantCulture)));
        }

        view.Military.OwnArmyCount = view.Military.OwnArmies.Count;
        view.Military.VisibleForeignArmyCount = view.Military.VisibleForeignArmies.Count;

        var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(manualsDir), matchMaxTurns: 600);
        return (prompt, ownGuid, foreignArmies);
    }

    /// <summary>
    /// Removes C# line/block comments while preserving string and char literal CONTENT, so a source scan sees
    /// every executable reference (including reflection-by-name strings) but ignores documentation that names a
    /// banned API to explain why it is avoided.
    /// </summary>
    private static string StripCSharpComments(string source)
    {
        var code = new StringBuilder(source.Length);
        int index = 0;
        while (index < source.Length)
        {
            char current = source[index];
            char next = index + 1 < source.Length ? source[index + 1] : '\0';

            if (current == '/' && next == '/')
            {
                index += 2;
                while (index < source.Length && source[index] != '\n')
                    index++;
                continue;
            }

            if (current == '/' && next == '*')
            {
                index += 2;
                while (index + 1 < source.Length && !(source[index] == '*' && source[index + 1] == '/'))
                    index++;
                index = Math.Min(source.Length, index + 2);
                continue;
            }

            if (current == '"')
            {
                bool verbatim = (index >= 1 && source[index - 1] == '@') ||
                                (index >= 2 && source[index - 2] == '@' && source[index - 1] == '$');
                index++;
                while (index < source.Length)
                {
                    char ch = source[index];
                    if (verbatim && ch == '"')
                    {
                        if (index + 1 < source.Length && source[index + 1] == '"')
                        {
                            code.Append('"');
                            index += 2;
                            continue;
                        }
                        index++;
                        break;
                    }
                    if (!verbatim && ch == '\\')
                    {
                        if (index + 1 < source.Length)
                            code.Append(source[index + 1]);
                        index += 2;
                        continue;
                    }
                    if (!verbatim && ch == '"')
                    {
                        index++;
                        break;
                    }
                    code.Append(ch);
                    index++;
                }
                continue;
            }

            if (current == '\'')
            {
                index++;
                while (index < source.Length)
                {
                    char ch = source[index];
                    if (ch == '\\')
                    {
                        index += 2;
                        continue;
                    }
                    if (ch == '\'')
                    {
                        index++;
                        break;
                    }
                    code.Append(ch);
                    index++;
                }
                continue;
            }

            code.Append(current);
            index++;
        }
        return code.ToString();
    }
}
