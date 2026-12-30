using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-30 final bridge and 411-route seal suite:
/// - MR30-1 (MR29b-P1-1): TryFindMainBoroughDistrict binds strictly to settlement city.TileIndex
///   and fails closed on mismatch, hidden center, or ambiguity.
/// - MR30-2 (MR29b-P2-1): EngagementEvidence closed-before-refresh aftermath matching covers
///   District/MainBorough targets with strict same-load, tile, defender, and pin correlation.
/// - MR30-3: docs/Native411RouteAnd13SystemMatrix.json seals 313 Orders + 98 Requests = 411,
///   67 Editor blocked, 13 systems summing to 411, isDlc6=15, runtimeDlc6CodeGated=13, hasEngineBug=4.
/// - MR30-4: Zero-deadlock inline 7-validator seal, SynchronizeData void Prefix, PlayerBattleOrders
///   verbatim anchor, single patch bind guard, and DLC6=false gating.
/// - MR30-5: Line caps, pure LF, zero BOM, balanced braces, and strict-gate purity checks.
/// </summary>
public static class MR30FinalBridgeAnd411RouteSealTests
{
    private static readonly string[] ExpectedPureValidators =
    {
        "ValidateOrderBattleSetForcedAIControl",
        "ValidateOrderBattleSetAutoDeploy",
        "ValidateOrderBattleConfirmation",
        "ValidateOrderBattleSetInstantResolve",
        "ValidateOrderBattleResultAcknowledge",
        "ValidateOrderBattleContinueSiege",
        "ValidateOrderBattleAbandonSiege"
    };

    private static readonly string[] ExpectedDlc6SpyCases =
    {
        "watch_city",
        "manipulate_city",
        "disrupt_district",
        "exploit_district",
        "track_army",
        "disorganize_army",
        "create_army_decoy"
    };

    private static readonly (string Name, string[] Bugs, string Bucket)[] ExpectedBugRoutes =
    {
        ("OrderBuyAllTradeResourceAccesses", new[] { "B1" }, "player-wired"),
        ("OrderChangeFaction", new[] { "B5" }, "player-wired"),
        ("OrderClearBoughtResourceAccesses", new[] { "B2" }, "engine-bug-blocked"),
        ("OrderSetTradeResourceAccessCount", new[] { "B12" }, "player-wired")
    };

    public static void Register(Action<string, Action> run)
    {
        run("MR30-1 (MR29b-P1-1): TryFindMainBoroughDistrict binds to city.TileIndex and fails closed on mismatch or ambiguity", () =>
        {
            string root = FindRepoRoot();
            string bp = StripComments(ReadRepo(root, "src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs"));
            string vis = StripComments(ReadRepo(root, "src/HumankindLLMBridge/Orders/BattlePreviewOrders.Visibility.cs"));

            string fn = SliceMethod(bp, "private static bool TryFindMainBoroughDistrict(", "private static bool TryFindDistrictAtTile(");
            Assert(fn.Contains("var world = AISnapshots.World;", StringComparison.Ordinal) &&
                   fn.Contains("world?.Territories == null", StringComparison.Ordinal) &&
                   fn.Contains("var city = world.Territories[t]?.Settlement;", StringComparison.Ordinal) &&
                   fn.Contains("(ulong)city.SimulationEntityGUID != settlementGuid", StringComparison.Ordinal) &&
                   fn.Contains("!IsTileInWorld(world, city.TileIndex)", StringComparison.Ordinal) &&
                   fn.Contains("centerTile.HasValue && centerTile.Value != city.TileIndex", StringComparison.Ordinal) &&
                   fn.Contains("!presentation.Visible(AISnapshots.Game, centerTile.Value, presentation.Before.Meta.EmpireIndex)", StringComparison.Ordinal) &&
                   fn.Contains("candidate.TileIndex != centerTile.Value", StringComparison.Ordinal) &&
                   fn.Contains("if (matches != 1) { district = default(DistrictInfo); return false; }", StringComparison.Ordinal),
                "TryFindMainBoroughDistrict must resolve settlement center tile from world.Territories, guard visibility, match candidate.TileIndex, and require matches == 1.");

            Assert(!fn.Contains("return true;\n", StringComparison.Ordinal) ||
                   fn.IndexOf("matches++;", StringComparison.Ordinal) < fn.IndexOf("return true;", StringComparison.Ordinal),
                "TryFindMainBoroughDistrict must never return the first matching district before scanning all entries.");

            int centerCheckIdx = vis.IndexOf("IsSettlementCenterVisible(request.TargetSettlementGuid,viewer,game,world)", StringComparison.Ordinal);
            int findIdx = vis.IndexOf("TryFindMainBoroughDistrict(presentation,request.TargetSettlementGuid,out district)", StringComparison.Ordinal);
            Assert(centerCheckIdx > 0 && findIdx > centerCheckIdx,
                "BattlePreviewOrders.Visibility.cs must check IsSettlementCenterVisible strictly before TryFindMainBoroughDistrict.");
        });

        run("MR30-2 (MR29b-P2-1): EngagementEvidence verifies closed-before-refresh District/MainBorough battles strictly", () =>
        {
            const int me = 1;
            const int defender = 3;
            const int turn = 421;
            const int width = 80;
            const int height = 40;
            const int col = 74;
            const int row = 8;
            const int tile = row * width + col;
            const ulong actorGuid = 37901UL;
            const ulong targetGuid = 4411UL;
            const ulong cityGuid = 4409UL;
            const ulong battleGuid = 48145UL;

            // 1. Positive: MainBorough instant-resolve victory with matching BattleAftermath + BattleWon at exact tile + valid pin.
            var beforePos = BuildEngagementView(me, turn, 800, width, height, tile, col, row, defender, cityGuid, actorGuid, hasArmy: true);
            var afterPos = BuildEngagementView(me, turn, 802, width, height, tile, col, row, me, cityGuid, actorGuid, hasArmy: true);
            afterPos.EventsAndNotifications.RecentNotifications.Add(BuildAftermathNote(
                notifId: 901, viewer: me, turn: turn, battleGuid: battleGuid, attacker: me, defender: defender,
                ownResult: "Victory", victoryType: "Extermination", wasSiege: true, wasAmbush: false));
            afterPos.EventsAndNotifications.RecentNotifications.Add(BuildBannerNote(
                notifId: 902, viewer: me, turn: turn, category: "BattleWon", otherEmpire: defender,
                tile: tile, col: col, row: row, isSiege: true, isAmbush: false));
            afterPos.EventsAndNotifications.NotificationCount = afterPos.EventsAndNotifications.RecentNotifications.Count;
            afterPos.Military.ReportAcknowledgements.Add(new PendingReportAck
            {
                Action = "ack_battle_aftermath", Viewer = me, Turn = turn,
                ResultBattleGuid = battleGuid, Phase = "None", OwnParticipationVerified = true, ReportId = "pin-48145"
            });

            var cmd = BuildCreateBattleCmd(actorGuid, targetGuid, tile);
            var ticket = BuildCreateBattleTicket("MainBorough", tile, cityGuid);
            var posRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ticket, beforePos, afterPos);
            Assert(posRes.Outcome == OrderOutcomeKind.Applied &&
                   posRes.Feedback.Contains("closed before refresh", StringComparison.Ordinal) &&
                   posRes.Feedback.Contains("48145", StringComparison.Ordinal),
                $"Expected Applied closed-before-refresh for MainBorough victory with BattleWon banner. Got: {posRes.Outcome} | {posRes.Feedback}");

            // 2. Positive: MainBorough victory corroborated by CityOwnerChanged + newly gained settlement (no BattleWon banner).
            var afterCap = BuildEngagementView(me, turn, 802, width, height, tile, col, row, me, cityGuid, actorGuid, hasArmy: true);
            afterCap.Settlements.Add(new SettlementCompleteState { SettlementGuid = cityGuid, TileIndex = tile });
            afterCap.EventsAndNotifications.RecentNotifications.Add(BuildAftermathNote(
                notifId: 901, viewer: me, turn: turn, battleGuid: battleGuid, attacker: me, defender: defender,
                ownResult: "Victory", victoryType: "Extermination", wasSiege: true, wasAmbush: false));
            afterCap.EventsAndNotifications.RecentNotifications.Add(BuildCaptureNote(
                notifId: 903, viewer: me, turn: turn, cityGuid: cityGuid, newOwner: me, tile: tile));
            afterCap.EventsAndNotifications.NotificationCount = afterCap.EventsAndNotifications.RecentNotifications.Count;
            var capRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ticket, beforePos, afterCap);
            Assert(capRes.Outcome == OrderOutcomeKind.Applied &&
                   capRes.Feedback.Contains("48145", StringComparison.Ordinal),
                $"Expected Applied via CityOwnerChanged + newly gained settlement. Got: {capRes.Outcome} | {capRes.Feedback}");

            // 3. Positive: Outer visible District (SubmittedVisibleSettlement=null, WasSiege=false) defeat where attacker army was wiped out.
            var outerTicket = BuildCreateBattleTicket("District", tile, visibleCity: null);
            var afterOuterDefeat = BuildEngagementView(me, turn, 802, width, height, tile, col, row, defender, cityGuid, actorGuid, hasArmy: false);
            afterOuterDefeat.EventsAndNotifications.RecentNotifications.Add(BuildAftermathNote(
                notifId: 904, viewer: me, turn: turn, battleGuid: 48146UL, attacker: me, defender: defender,
                ownResult: "Defeat", victoryType: "Extermination", wasSiege: false, wasAmbush: false));
            afterOuterDefeat.EventsAndNotifications.RecentNotifications.Add(BuildBannerNote(
                notifId: 905, viewer: me, turn: turn, category: "BattleLost", otherEmpire: defender,
                tile: tile, col: col, row: row, isSiege: false, isAmbush: false));
            afterOuterDefeat.EventsAndNotifications.NotificationCount = afterOuterDefeat.EventsAndNotifications.RecentNotifications.Count;
            var outerRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, outerTicket, beforePos, afterOuterDefeat);
            Assert(outerRes.Outcome == OrderOutcomeKind.Applied &&
                   outerRes.Feedback.Contains("48146", StringComparison.Ordinal),
                $"Expected Applied for outer District defeat with wiped attacker and BattleLost banner. Got: {outerRes.Outcome} | {outerRes.Feedback}");

            // 4. Negative: unrelated BattleWon at wrong tile -> PendingOrUnverified.
            var afterWrongSite = CloneFreshDistrictAfter(me, turn, width, height, tile, col, row, defender, cityGuid, actorGuid, battleGuid);
            afterWrongSite.EventsAndNotifications.RecentNotifications.Add(BuildBannerNote(
                notifId: 910, viewer: me, turn: turn, category: "BattleWon", otherEmpire: defender,
                tile: tile + 1, col: col + 1, row: row, isSiege: true, isAmbush: false));
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ticket, beforePos, afterWrongSite).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Unrelated BattleWon at a different tile must fail closed.");

            // 5. Negative: missing both site banner and CityOwnerChanged -> PendingOrUnverified.
            var afterNoCorrob = CloneFreshDistrictAfter(me, turn, width, height, tile, col, row, defender, cityGuid, actorGuid, battleGuid);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ticket, beforePos, afterNoCorrob).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "BattleAftermath alone without site banner or CityOwnerChanged must fail closed.");

            // 6. Negative: two new BattleAftermath rows for same (me, defender) -> ambiguous -> PendingOrUnverified.
            var afterAmbig = CloneFreshDistrictAfter(me, turn, width, height, tile, col, row, defender, cityGuid, actorGuid, battleGuid);
            afterAmbig.EventsAndNotifications.RecentNotifications.Add(BuildAftermathNote(
                notifId: 911, viewer: me, turn: turn, battleGuid: battleGuid + 1UL, attacker: me, defender: defender,
                ownResult: "Victory", victoryType: "Extermination", wasSiege: true, wasAmbush: false));
            afterAmbig.EventsAndNotifications.RecentNotifications.Add(BuildBannerNote(
                notifId: 912, viewer: me, turn: turn, category: "BattleWon", otherEmpire: defender,
                tile: tile, col: col, row: row, isSiege: true, isAmbush: false));
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ticket, beforePos, afterAmbig).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Ambiguous dual BattleAftermath notices must fail closed.");

            // 7. Negative: WasAmbush=True -> PendingOrUnverified.
            var afterAmbush = BuildEngagementView(me, turn, 802, width, height, tile, col, row, me, cityGuid, actorGuid, hasArmy: true);
            afterAmbush.EventsAndNotifications.RecentNotifications.Add(BuildAftermathNote(
                notifId: 920, viewer: me, turn: turn, battleGuid: battleGuid, attacker: me, defender: defender,
                ownResult: "Victory", victoryType: "Extermination", wasSiege: true, wasAmbush: true));
            afterAmbush.EventsAndNotifications.RecentNotifications.Add(BuildBannerNote(
                notifId: 921, viewer: me, turn: turn, category: "BattleWon", otherEmpire: defender,
                tile: tile, col: col, row: row, isSiege: true, isAmbush: false));
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ticket, beforePos, afterAmbush).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Ambush aftermath must never satisfy a District/MainBorough assault receipt.");

            // 8. Negative: mismatched LoadId, IsSiege mismatch, contradictory pin, active siege still open, outer borough CityOwnerChanged-only.
            var afterBadLoad = CloneFreshDistrictAfter(me, turn, width, height, tile, col, row, defender, cityGuid, actorGuid, battleGuid);
            afterBadLoad.Meta.LoadId = "different-load";
            afterBadLoad.EventsAndNotifications.RecentNotifications.Add(BuildBannerNote(
                notifId: 930, viewer: me, turn: turn, category: "BattleWon", otherEmpire: defender,
                tile: tile, col: col, row: row, isSiege: true, isAmbush: false));
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ticket, beforePos, afterBadLoad).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Mismatched LoadId must fail closed.");

            var afterBadSiegeFlag = CloneFreshDistrictAfter(me, turn, width, height, tile, col, row, defender, cityGuid, actorGuid, battleGuid);
            afterBadSiegeFlag.EventsAndNotifications.RecentNotifications.Add(BuildBannerNote(
                notifId: 931, viewer: me, turn: turn, category: "BattleWon", otherEmpire: defender,
                tile: tile, col: col, row: row, isSiege: false, isAmbush: false));
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ticket, beforePos, afterBadSiegeFlag).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "BattleWon IsSiege mismatch against BattleAftermath WasSiege must fail closed.");

            var afterBadPin = CloneFreshDistrictAfter(me, turn, width, height, tile, col, row, defender, cityGuid, actorGuid, battleGuid);
            afterBadPin.EventsAndNotifications.RecentNotifications.Add(BuildBannerNote(
                notifId: 932, viewer: me, turn: turn, category: "BattleWon", otherEmpire: defender,
                tile: tile, col: col, row: row, isSiege: true, isAmbush: false));
            afterBadPin.Military.ReportAcknowledgements.Add(new PendingReportAck
            {
                Action = "ack_battle_aftermath", Viewer = defender, Turn = turn,
                ResultBattleGuid = battleGuid, Phase = "None", OwnParticipationVerified = true, ReportId = "bad-pin"
            });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ticket, beforePos, afterBadPin).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Contradictory result pin owner must fail closed.");

            var afterOpenSiege = CloneFreshDistrictAfter(me, turn, width, height, tile, col, row, defender, cityGuid, actorGuid, battleGuid);
            afterOpenSiege.EventsAndNotifications.RecentNotifications.Add(BuildBannerNote(
                notifId: 933, viewer: me, turn: turn, category: "BattleWon", otherEmpire: defender,
                tile: tile, col: col, row: row, isSiege: true, isAmbush: false));
            afterOpenSiege.Military.ActiveSieges.Add(new SiegeSummaryDto { BattleGuid = battleGuid, SiegeGuid = 999UL });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, ticket, beforePos, afterOpenSiege).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Open ActiveSiege entry for the same BattleGuid must fail closed.");

            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, outerTicket, beforePos, afterCap).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Outer borough with SubmittedVisibleSettlement=null must require a site banner and never accept CityOwnerChanged alone.");

            var badTicket = BuildCreateBattleTicket("MainBorough", tile, cityGuid);
            badTicket.OrderResponse = "Invalid";
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, badTicket, beforePos, afterPos).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Non-Valid OrderResponse must fail closed.");
        });

        run("MR30-3: Native411RouteAnd13SystemMatrix.json seals 313 Orders + 98 Requests = 411 routes, 67 Editor, 13 systems, DLC6 and bugs", () =>
        {
            string root = FindRepoRoot();
            string jsonPath = Path.Combine(root, "docs", "Native411RouteAnd13SystemMatrix.json");
            Assert(File.Exists(jsonPath), "Missing docs/Native411RouteAnd13SystemMatrix.json.");
            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            var rootEl = doc.RootElement;
            var routes = rootEl.GetProperty("routes").EnumerateArray().ToList();
            int orders = routes.Count(r => r.GetProperty("routeType").GetString() == "Order");
            int requests = routes.Count(r => r.GetProperty("routeType").GetString() == "Request");
            int editors = routes.Count(r => r.GetProperty("isEditorOrder").GetBoolean());
            bool allEditorsBlocked = routes
                .Where(r => r.GetProperty("isEditorOrder").GetBoolean())
                .All(r => r.GetProperty("statusBucket").GetString() == "dev-cheat-debug-excluded");
            int dlc6Count = routes.Count(r => r.GetProperty("isDlc6").GetBoolean());
            int dlc6CodeGated = routes.Count(r => r.GetProperty("runtimeDlc6CodeGated").GetBoolean());
            var bugRoutes = routes.Where(r => r.GetProperty("hasEngineBug").GetBoolean()).ToList();

            Assert(routes.Count == 411 && orders == 313 && requests == 98 && orders + requests == 411,
                $"Expected 313 Orders + 98 Requests = 411 routes, found {orders} + {requests} = {routes.Count}.");
            Assert(editors == 67 && allEditorsBlocked,
                $"Expected 67 Editor orders all in dev-cheat-debug-excluded, found {editors} (allBlocked={allEditorsBlocked}).");
            Assert(dlc6Count == 15 && dlc6CodeGated == 13,
                $"Expected isDlc6=15 and runtimeDlc6CodeGated=13, found {dlc6Count} and {dlc6CodeGated}.");
            Assert(bugRoutes.Count == 4, $"Expected hasEngineBug=4, found {bugRoutes.Count}.");

            foreach (var (name, bugs, bucket) in ExpectedBugRoutes)
            {
                var found = bugRoutes.SingleOrDefault(r => r.GetProperty("nativeClass").GetString() == name);
                Assert(found.ValueKind == JsonValueKind.Object &&
                       found.GetProperty("statusBucket").GetString() == bucket &&
                       found.GetProperty("bugIds").EnumerateArray().Select(b => b.GetString()).SequenceEqual(bugs),
                    $"Bug route seal mismatch for {name}.");
            }

            var sysCounts = rootEl.GetProperty("countsBySystem13").EnumerateObject().ToList();
            int sysSum = sysCounts.Sum(p => p.Value.GetInt32());
            Assert(sysCounts.Count == 13 && sysSum == 411,
                $"Expected 13 systems summing to 411, found {sysCounts.Count} summing to {sysSum}.");
            foreach (var sys in sysCounts)
            {
                int actual = routes.Count(r => r.GetProperty("systemName").GetString() == sys.Name);
                Assert(actual == sys.Value.GetInt32(),
                    $"System {sys.Name} declared {sys.Value.GetInt32()} routes but contains {actual}.");
            }
        });

        run("MR30-4: Zero-deadlock 7-validator seal, SynchronizeData void Prefix, single patch bind guard, and DLC6=false gating", () =>
        {
            string root = FindRepoRoot();
            string elig = StripComments(ReadRepo(root, "src/HumankindLLMBridge/Extractors/OwnBattleEligibility.cs"));
            string pureFn = SliceMethod(elig, "private static bool IsPureReadOnlyBattleStateValidator(", "private static bool? InvokeDepartmentValidator(");
            var matchedCases = Regex.Matches(pureFn, @"case\s+""(ValidateOrder[^""]+)""\s*:")
                .Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            Assert(matchedCases.Count == 7 &&
                   matchedCases.Distinct(StringComparer.Ordinal).Count() == 7 &&
                   ExpectedPureValidators.All(v => matchedCases.Contains(v, StringComparer.Ordinal)),
                "OwnBattleEligibility.IsPureReadOnlyBattleStateValidator must match exactly the 7 pure validators.");

            string validateFn = SliceMethod(elig, "private static bool? Validate(", "\n        }\n    }");
            Assert(validateFn.Contains("!SnapshotSyncHook.IsOnSandboxSyncThread && callerHoldsApiMutex &&", StringComparison.Ordinal) &&
                   validateFn.Contains("MainThreadWork.IsOnMainThread && IsPureReadOnlyBattleStateValidator(method)", StringComparison.Ordinal),
                "OwnBattleEligibility.Validate must keep the strict inline 7-validator fast-path guard.");

            string late = StripComments(ReadRepo(root, "src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs"));
            int syncIdx = late.IndexOf("[HarmonyPatch(\"Amplitude.Mercury.AI.AIController, Amplitude.Mercury.Firstpass\", \"SynchronizeData\")]", StringComparison.Ordinal);
            Assert(syncIdx > 0, "Missing Patch_AIController_SynchronizeData HarmonyPatch attribute.");
            string syncSlice = late.Substring(syncIdx);
            Assert(syncSlice.Contains("internal static class Patch_AIController_SynchronizeData", StringComparison.Ordinal) &&
                   syncSlice.Contains("static void Prefix(object __instance)", StringComparison.Ordinal) &&
                   syncSlice.Contains("RunLateUpdateCallerHeldSyncWork(__instance);", StringComparison.Ordinal) &&
                   !syncSlice.Contains("static bool Prefix(", StringComparison.Ordinal),
                "Patch_AIController_SynchronizeData must remain a void Prefix draining caller-held work.");

            string playerBattle = StripComments(ReadRepo(root, "src/HumankindLLMBridge/Orders/PlayerBattleOrders.cs"));
            Assert(playerBattle.Contains("if (!Current() || !BattleReportL1Reader.TryRead(guid, viewer, out var live) ||", StringComparison.Ordinal),
                "PlayerBattleOrders.cs must preserve the verbatim TryRead(guid, viewer, out var live) anchor.");

            string ackPatch = StripComments(ReadRepo(root, "src/HumankindLLMBridge/Patches/PresentationBattleResultAckGatePatch.cs"));
            string ackShim = StripComments(ReadRepo(root, "src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs"));
            string plugin = StripComments(ReadRepo(root, "src/HumankindLLMBridge/Plugin.cs"));
            Assert(ackPatch.Contains("private static int _boundLogEmitted;", StringComparison.Ordinal) &&
                   ackPatch.Contains("Interlocked.CompareExchange(ref _boundLogEmitted, 1, 0) == 0", StringComparison.Ordinal) &&
                   ackShim.Contains("PresentationBattleResultAckGatePatch.ResetLogLatch();", StringComparison.Ordinal) &&
                   Regex.Matches(plugin, @"\.PatchAll\s*\(").Count == 1,
                "Single patch bind guard and single Plugin.PatchAll call must remain intact.");

            string congress = StripComments(ReadRepo(root, "src/HumankindLLMBridge/Orders/CongressOrders.cs"));
            string consulate = StripComments(ReadRepo(root, "src/HumankindLLMBridge/Orders/ConsulateOrders.cs"));
            string military = StripComments(ReadRepo(root, "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs"));
            Assert(congress.Contains("if (ConsulateFacts.Expansion() != true)", StringComparison.Ordinal) &&
                   congress.Contains("DiplomacyExpansionInactive: Congress requires DiplomacyExpansionPack (DLC6).", StringComparison.Ordinal) &&
                   consulate.Contains("if (ConsulateFacts.Expansion() != true)", StringComparison.Ordinal) &&
                   consulate.Contains("requires DiplomacyExpansionPack (DLC6).", StringComparison.Ordinal),
                "CongressOrders and ConsulateOrders must gate on ConsulateFacts.Expansion() != true.");
            foreach (string op in ExpectedDlc6SpyCases)
            {
                int caseIdx = military.IndexOf($"case \"{op}\":", StringComparison.Ordinal);
                Assert(caseIdx > 0, $"Missing DLC6 spy case {op} in MilitaryAndCombatOrders.cs.");
                string body = military.Substring(caseIdx, Math.Min(320, military.Length - caseIdx));
                Assert(body.Contains("if (ConsulateFacts.Expansion() != true)", StringComparison.Ordinal) &&
                       body.Contains($"DiplomacyExpansionInactive: {op} requires DiplomacyExpansionPack (DLC6).", StringComparison.Ordinal),
                    $"DLC6 spy case {op} must fail closed when ConsulateFacts.Expansion() != true.");
            }
        });

        run("MR30-5: Modified and created files obey line caps, pure LF, zero BOM, balanced braces, and strict-gate purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int MaxLines, bool CheckFullNegOne)[]
            {
                ("src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs", 880, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/EngagementEvidence.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/Tests/MR30FinalBridgeAnd411RouteSealTests.cs", 1000, true)
            };

            const string emptyCatch = @"catch\s*\{\s*\}";
            const string coalesceZero = @"\?\?\s*0\b";
            const string coalesceMax = @"\?\?\s*int\.MaxValue\b";
            const string assignNegOne = @"=\s*-1\b";

            foreach (var (rel, maxLines, checkFullNegOne) in targets)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    rel + " must not contain a UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF line endings.");
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} has {lines} lines (cap {maxLines}).");

                string stripped = StripCommentsAndStrings(raw);
                Assert(CountBraces(stripped) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(stripped, emptyCatch), rel + " must not contain empty catch blocks.");
                Assert(!Regex.IsMatch(stripped, coalesceZero) && !Regex.IsMatch(stripped, coalesceMax),
                    rel + " must not introduce ?? 0 or ?? int.MaxValue.");
                if (checkFullNegOne)
                    Assert(!Regex.IsMatch(stripped, assignNegOne), rel + " must not introduce = -1 assignments.");
            }

            string bpStripped = StripCommentsAndStrings(ReadRepo(root, "src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs"));
            string findFn = SliceMethod(bpStripped, "private static bool TryFindMainBoroughDistrict(", "private static bool TryFindDistrictAtTile(");
            Assert(!Regex.IsMatch(findFn, assignNegOne), "TryFindMainBoroughDistrict must not introduce = -1 sentinels.");

            string engStripped = StripCommentsAndStrings(ReadRepo(root, "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/EngagementEvidence.cs"));
            int closedIdx = engStripped.IndexOf("private static ParticipantAftermath? ClosedDistrictResult(", StringComparison.Ordinal);
            Assert(closedIdx > 0 && !Regex.IsMatch(engStripped.Substring(closedIdx), assignNegOne),
                "EngagementEvidence.ClosedDistrictResult must not introduce = -1 sentinels.");
        });
    }

    private static EmpireCompleteHumanView BuildEngagementView(
        int viewer, int turn, int frame, int width, int height,
        int tile, int col, int row, int owner, ulong cityGuid, ulong actorGuid, bool hasArmy)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new()
            {
                EmpireIndex = viewer, Turn = turn, IsAlive = true, IsReady = false,
                NumberOfMajorEmpires = 4, GameId = "mr30-game", LoadId = "mr30-load",
                BridgeVersion = ArenaRelease.Current, SandboxFrame = frame,
                WorldWidth = width, WorldHeight = height,
                KnownFameStandings = Enumerable.Range(0, 4).Select(i => new FameStandingDto
                {
                    EmpireIndex = i, IsSelf = i == viewer, IsAlive = true, EmpireName = $"Empire{i}", Rank = i + 1
                }).ToList()
            }
        };
        view.Map.HexTilesIncluded = true;
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = tile, Column = col, Row = row, TerritoryIndex = 12,
            VisibilityState = "LiveVisible", DistrictName = "Extension_MainBorough"
        });
        view.Map.ExploredTerritories.Add(new TerritoryCompleteState
        {
            TerritoryIndex = 12, OwnerEmpireIndex = owner,
            SettlementGuid = cityGuid, SettlementCenterTileIndex = tile
        });
        if (hasArmy)
        {
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = actorGuid, OwnerEmpireIndex = viewer,
                TileIndex = tile - 1, Column = col - 1, Row = row,
                MovementSpeed = 4f, UnitsTotalCount = 1,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 77001UL, MovementRatio = 0.5f, HealthRatio = 1f }
                }
            });
        }
        return view;
    }

    private static EmpireCompleteHumanView CloneFreshDistrictAfter(
        int me, int turn, int width, int height, int tile, int col, int row, int defender, ulong cityGuid, ulong actorGuid, ulong battleGuid)
    {
        var v = BuildEngagementView(me, turn, 802, width, height, tile, col, row, defender, cityGuid, actorGuid, hasArmy: true);
        v.EventsAndNotifications.RecentNotifications.Add(BuildAftermathNote(
            notifId: 901, viewer: me, turn: turn, battleGuid: battleGuid, attacker: me, defender: defender,
            ownResult: "Victory", victoryType: "Extermination", wasSiege: true, wasAmbush: false));
        v.EventsAndNotifications.NotificationCount = v.EventsAndNotifications.RecentNotifications.Count;
        return v;
    }

    private static GameActionCommandDto BuildCreateBattleCmd(ulong actorGuid, ulong targetGuid, int tile) => new()
    {
        ActionId = "mr30-act-1",
        ActionType = "create_battle",
        Parameters = new Dictionary<string, string>
        {
            ["attackerArmyGuid"] = actorGuid.ToString(CultureInfo.InvariantCulture),
            ["targetGuid"] = targetGuid.ToString(CultureInfo.InvariantCulture),
            ["tileIndex"] = tile.ToString(CultureInfo.InvariantCulture),
            ["useInstantResolve"] = "true"
        }
    };

    private static GameActionResultDto BuildCreateBattleTicket(string targetKind, int tile, ulong? visibleCity) => new()
    {
        ActionId = "mr30-act-1",
        ActionType = "create_battle",
        Succeeded = true,
        OrderType = "OrderCreateBattle",
        OrderResponse = "Valid",
        PostOrderResponse = "Valid",
        PostOrderResponseValue = 1,
        SubmittedTargetKind = targetKind,
        SubmittedTargetTile = tile,
        SubmittedVisibleSettlement = visibleCity
    };

    private static TurnNotificationDto BuildAftermathNote(
        int notifId, int viewer, int turn, ulong battleGuid, int attacker, int defender,
        string ownResult, string victoryType, bool wasSiege, bool wasAmbush) => new()
    {
        NotificationId = notifId,
        Category = "BattleAftermath",
        DataType = "BattleAftermathNotificationData",
        ViewerEmpireIndex = viewer,
        Turn = turn,
        ObservedAtTurn = turn,
        FirstSeenTurn = turn,
        IsNewThisTurn = true,
        Status = "None",
        Flags = "None",
        Fields = new Dictionary<string, string>
        {
            ["BattleGUID"] = battleGuid.ToString(CultureInfo.InvariantCulture),
            ["AttackerEmpireIndex"] = attacker.ToString(CultureInfo.InvariantCulture),
            ["DefenderEmpireIndex"] = defender.ToString(CultureInfo.InvariantCulture),
            ["OwnGroupRole"] = "Attacker",
            ["AttackerResult"] = ownResult,
            ["VictoryType"] = victoryType,
            ["NumberOfRounds"] = "0",
            ["WasSiege"] = wasSiege ? "True" : "False",
            ["WasAmbush"] = wasAmbush ? "True" : "False",
            ["AttackerUnits"] = "6",
            ["AttackerDeadUnits"] = "1"
        }
    };

    private static TurnNotificationDto BuildBannerNote(
        int notifId, int viewer, int turn, string category, int otherEmpire,
        int tile, int col, int row, bool isSiege, bool isAmbush) => new()
    {
        NotificationId = notifId,
        Category = category,
        DataType = category + "NotificationData",
        ViewerEmpireIndex = viewer,
        Turn = turn,
        ObservedAtTurn = turn,
        FirstSeenTurn = turn,
        IsNewThisTurn = true,
        Status = "None",
        Flags = "None",
        Fields = new Dictionary<string, string>
        {
            ["OtherEmpireIndex"] = otherEmpire.ToString(CultureInfo.InvariantCulture),
            ["BattlePosition"] = $"({col},{row}#{tile})",
            ["IsSiege"] = isSiege ? "True" : "False",
            ["IsAmbush"] = isAmbush ? "True" : "False"
        }
    };

    private static TurnNotificationDto BuildCaptureNote(
        int notifId, int viewer, int turn, ulong cityGuid, int newOwner, int tile) => new()
    {
        NotificationId = notifId,
        Category = "CityOwnerChanged",
        DataType = "CityOwnerChangedNotificationData",
        ViewerEmpireIndex = viewer,
        Turn = turn,
        ObservedAtTurn = turn,
        FirstSeenTurn = turn,
        IsNewThisTurn = true,
        Status = "None",
        Flags = "None",
        Fields = new Dictionary<string, string>
        {
            ["CityGUID"] = cityGuid.ToString(CultureInfo.InvariantCulture),
            ["NewEmpireIndex"] = newOwner.ToString(CultureInfo.InvariantCulture),
            ["TileIndex"] = tile.ToString(CultureInfo.InvariantCulture)
        }
    };

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

    private static string SliceMethod(string source, string startToken, string endToken)
    {
        int start = source.IndexOf(startToken, StringComparison.Ordinal);
        Assert(start >= 0, "Start token not found: " + startToken);
        int end = source.IndexOf(endToken, start + startToken.Length, StringComparison.Ordinal);
        Assert(end > start, "End token not found after " + startToken + ": " + endToken);
        return source.Substring(start, end - start);
    }

    private static string StripComments(string source) =>
        Regex.Replace(source, @"//[^\r\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

    private static int CountBraces(string code)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}') depth--;
        }
        return depth;
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("MR30 assertion failed: " + message);
    }
}
