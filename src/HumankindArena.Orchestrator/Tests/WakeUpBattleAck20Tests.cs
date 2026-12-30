using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static partial class WakeUpBattleAck20Tests
{
    private static readonly string StrikeKey = new('A', 64);
    private static readonly string BattlePinKey = new('B', 64);
    private static readonly string BattlePinKey2 = new('C', 64);

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static EmpireCompleteHumanView BuildView(
        int seat = 1,
        int turn = 39,
        int frame = 20,
        bool withBattlePin = false,
        bool withSecondBattlePin = false,
        bool withStrike = false,
        bool battlePinDismissed = false,
        string bridgeVersion = "0.6.20")
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = seat,
                GameId = "wakeup-ack-game",
                LoadId = "wakeup-ack-load",
                Turn = turn,
                SandboxFrame = frame,
                CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(frame),
                IsAlive = true,
                IsReady = false,
                WorldWidth = 10,
                WorldHeight = 10,
                NumberOfMajorEmpires = 4,
                BridgeVersion = bridgeVersion
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new() { TileIndex = 12, Column = 2, Row = 1, VisibilityState = "LiveVisible" }
                }
            },
            EraAndCulture = new EraAndCultureState(),
            CultureAndCivics = new CultureAndCivicsState(),
            Diplomacy = new DiplomacyCompleteState(),
            Military = new MilitaryCompleteState(),
            EventsAndNotifications = new EventsAndNotificationsState
            {
                NotificationCount = 0,
                NotificationsTruncated = false,
                UnreadableNotificationCount = 0,
                RecentNotifications = new List<TurnNotificationDto>()
            }
        };

        void AddBattlePin(ulong battleGuid, int notificationId, string reportId, bool dismissed)
        {
            v.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                Category = "BattleAftermath",
                DataType = "BattleAftermathNotificationData",
                ViewerEmpireIndex = seat,
                ObservedAtTurn = turn,
                FirstSeenTurn = turn,
                IsNewThisTurn = true,
                Status = dismissed ? "Dismissed" : "None",
                Flags = dismissed ? "None" : "DeletionLock",
                NotificationId = notificationId,
                Fields = new Dictionary<string, string>
                {
                    ["BattleGUID"] = battleGuid.ToString(CultureInfo.InvariantCulture),
                    ["AttackerEmpireIndex"] = seat.ToString(CultureInfo.InvariantCulture),
                    ["AttackerResult"] = "Victory"
                }
            });
            v.EventsAndNotifications.NotificationCount = v.EventsAndNotifications.RecentNotifications.Count;
            v.Military.ReportAcknowledgements.Add(new PendingReportAck
            {
                Viewer = seat,
                Turn = turn,
                ResultBattleGuid = battleGuid,
                ReportId = reportId,
                Action = BattlePin.Action,
                Phase = "None",
                OwnParticipationVerified = true
            });
        }

        if (withBattlePin)
            AddBattlePin(1976UL, 121, BattlePinKey, battlePinDismissed);
        if (withSecondBattlePin)
            AddBattlePin(1977UL, 122, BattlePinKey2, false);
        if (withStrike)
        {
            v.Military.ReportAcknowledgements.Add(new PendingReportAck
            {
                Viewer = seat,
                Turn = turn,
                TileIndex = 12,
                ReportId = StrikeKey,
                Action = "ack_bombardment",
                Phase = "ArtilleryStrike",
                OwnParticipationVerified = true
            });
        }

        return v;
    }

    private static string[] ExtractReportIdEnum(DynamicToolPaletteSnapshot palette)
    {
        int index = palette.ActiveToolNames.IndexOf("acknowledge_report");
        Assert(index >= 0, "Expected acknowledge_report to be active in palette.");
        return JsonSerializer.SerializeToElement(palette.OpenAiTools[index])
            .GetProperty("function")
            .GetProperty("parameters")
            .GetProperty("properties")
            .GetProperty("reportId")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(x => x.GetString()!)
            .ToArray();
    }

    internal static void RunPinReview283(Action<string, Action> run)
    {
        run("PinReview283: single optional pin uses its enum and warns that tool results may go unseen", () =>
        {
            var view = BuildView(withBattlePin: true);
            var source = EmpireTurnToolSession.PlayerPalette(view, new HashSet<string>(), manual: true, replies: true);
            var offered = source;
            var old = JsonSerializer.Serialize(source.OpenAiTools);
            string prior = $"Pending reportId (1 total, 1 battle result pin(s)): {BattlePinKey[..12]}.... Use exact full 64-hex ID from military reports / wake-up prompt.";
            const string next = "Battle pin (1 total). Use the exact 64-hex ID in enum. Reply count is a cap. This wake may end before you see tool results.";
            Assert(EmpireTurnToolSession.ShouldOfferPostResolutionBattlePinRound(view, new HashSet<int>(), false, false) &&
                EmpireTurnToolSession.MarkPinReview(ref offered, view, 1, 39, 11, 11, true), "Offer was not marked.");
            var wire = JsonSerializer.Serialize(offered.OpenAiTools);
            Assert(old.Contains(prior) && old.Replace(prior, next, StringComparison.Ordinal) == wire &&
                wire.Length < old.Length && JsonSerializer.Serialize(source.OpenAiTools) == old &&
                offered.ActiveToolNames.SequenceEqual(source.ActiveToolNames) &&
                ExtractReportIdEnum(offered).SequenceEqual(new[] { BattlePinKey }) &&
                !EmpireTurnToolSession.MarkPinReview(ref offered, view, 1, 39, 11, 11, true),
                "Only the review help may change, once. The current enum and source menu must survive.");
        });
        run("PinReview283: keep ordinary, stale, other-seat and ambiguous menus intact", () =>
        {
            var v = BuildView(withBattlePin: true);
            var source = EmpireTurnToolSession.PlayerPalette(v, new HashSet<string>(), manual: true, replies: true);
            var wire = JsonSerializer.Serialize(source.OpenAiTools);
            void Reject(EmpireCompleteHumanView view, int round=11, int offer=11, bool trusted=true)
            {
                var current = source;
                Assert(!EmpireTurnToolSession.MarkPinReview(ref current, view, 1, 39, round, offer, trusted) &&
                    ReferenceEquals(source, current) && wire == JsonSerializer.Serialize(current.OpenAiTools), "Unexpected pin cue.");
            }
            Reject(v, offer: 0); Reject(v, round: 12); Reject(v, round: 1, offer: 1); Reject(v, trusted: false);
            Reject(BuildView(seat: 2, withBattlePin: true)); Reject(BuildView(turn: 40, withBattlePin: true));
            Reject(BuildView(withBattlePin: true, battlePinDismissed: true)); Reject(BuildView(withStrike: true));
            Reject(BuildView(withBattlePin: true, withSecondBattlePin: true));
            Reject(BuildView(withSecondBattlePin: true));
            v.UnavailableSections.Add("Domain9.Military"); Reject(v);
        });
    }

    internal static void Run(Action<string, Action> run)
    {
        RunRoster283(run);
        RunPinReview283(run);
        run("WakeUpAck20-1: PlayerReplyScope.Filter omits acknowledge_report unless a valid BattlePin.Action report is pending", () =>
        {
            var consumed = new HashSet<string>();

            // 0 pending reports -> omitted
            var emptyView = BuildView();
            var emptyFiltered = PlayerReplyScope.Filter(TurnToolCatalog.EvaluateDynamicPalette(emptyView, consumed), emptyView);
            Assert(!emptyFiltered.ActiveToolNames.Contains("acknowledge_report"),
                "acknowledge_report must be omitted when no reports are pending.");

            // Only strike/bombardment report -> mounted by base palette, strictly stripped by PlayerReplyScope.Filter
            var strikeOnly = BuildView(withStrike: true);
            var strikeBase = TurnToolCatalog.EvaluateDynamicPalette(strikeOnly, consumed);
            Assert(strikeBase.ActiveToolNames.Contains("acknowledge_report"),
                "Base dynamic palette should mount acknowledge_report for a current strike report.");
            var strikeFiltered = PlayerReplyScope.Filter(strikeBase, strikeOnly);
            Assert(!strikeFiltered.ActiveToolNames.Contains("acknowledge_report") &&
                   strikeFiltered.ExcludedToolsWithReason.TryGetValue("acknowledge_report", out var strikeReason) &&
                   strikeReason == "StrategicInputClosed",
                "PlayerReplyScope.Filter must omit acknowledge_report when only strike/bombardment reports exist.");

            // Air-strike result ack alone -> also omitted
            var airOnly = BuildView();
            airOnly.Military.ReportAcknowledgements.Add(new PendingReportAck
            {
                Viewer = 1,
                Turn = 39,
                TileIndex = 12,
                ReportId = StrikeKey,
                Action = "ack_air_strike_result",
                Phase = "ResultAcknowledge",
                OwnParticipationVerified = true
            });
            var airFiltered = PlayerReplyScope.Filter(TurnToolCatalog.EvaluateDynamicPalette(airOnly, consumed), airOnly);
            Assert(!airFiltered.ActiveToolNames.Contains("acknowledge_report"),
                "PlayerReplyScope.Filter must omit acknowledge_report for air-strike acknowledgements.");

            // Dismissed / stale BattlePin or pre-0.6.20 bridge -> omitted
            var dismissedPin = BuildView(withBattlePin: true, battlePinDismissed: true);
            var dismissedFiltered = PlayerReplyScope.Filter(TurnToolCatalog.EvaluateDynamicPalette(dismissedPin, consumed), dismissedPin);
            Assert(!dismissedFiltered.ActiveToolNames.Contains("acknowledge_report"),
                "Dismissed battle aftermath pin must not mount acknowledge_report in wake-up scope.");

            var legacyPin = BuildView(withBattlePin: true, bridgeVersion: "0.6.19");
            var legacyFiltered = PlayerReplyScope.Filter(TurnToolCatalog.EvaluateDynamicPalette(legacyPin, consumed), legacyPin);
            Assert(!legacyFiltered.ActiveToolNames.Contains("acknowledge_report"),
                "Pre-0.6.20 battle aftermath pin must not mount acknowledge_report in wake-up scope.");

            // Duplicate ReportId -> Pending drops ambiguous rows -> omitted
            var dupPin = BuildView(withBattlePin: true);
            dupPin.Military.ReportAcknowledgements.Add(dupPin.Military.ReportAcknowledgements[0]);
            var dupFiltered = PlayerReplyScope.Filter(TurnToolCatalog.EvaluateDynamicPalette(dupPin, consumed), dupPin);
            Assert(!dupFiltered.ActiveToolNames.Contains("acknowledge_report"),
                "Ambiguous duplicate ReportId must not mount acknowledge_report in wake-up scope.");

            // Valid BattlePin.Action report -> retained while unrelated strategic tools stay excluded
            var validPin = BuildView(withBattlePin: true, withStrike: true);
            var validFiltered = PlayerReplyScope.Filter(TurnToolCatalog.EvaluateDynamicPalette(validPin, consumed), validPin);
            Assert(validFiltered.ActiveToolNames.Contains("acknowledge_report") &&
                   validFiltered.ActiveToolNames.Contains("end_turn") &&
                   !validFiltered.ActiveToolNames.Contains("move_army") &&
                   !validFiltered.ActiveToolNames.Contains("research_queue"),
                "PlayerReplyScope.Filter must retain acknowledge_report ONLY when a valid BattlePin.Action report is pending, while keeping strategic tools closed.");
        });

        run("WakeUpAck20-2: PlayerReplyScope.Allows accepts unique valid BattlePin.Action reportId and rejects strike, stale, duplicate, extra params, or non-battle tools", () =>
        {
            var ackSpec = TurnToolCatalog.AllSpecs["acknowledge_report"];
            var mixed = BuildView(withBattlePin: true, withStrike: true);

            // Unique valid BattlePin.Action key (and trimmed whitespace) -> accepted
            Assert(PlayerReplyScope.Allows(ackSpec, new Dictionary<string, string> { ["reportId"] = BattlePinKey }, mixed),
                "Expected unique valid BattlePin.Action reportId to be allowed.");
            Assert(PlayerReplyScope.Allows(ackSpec, new Dictionary<string, string> { ["reportId"] = " " + BattlePinKey + " " }, mixed),
                "Expected trimmed valid BattlePin.Action reportId to be allowed.");

            // Strike/bombardment reportId -> strictly rejected
            Assert(!PlayerReplyScope.Allows(ackSpec, new Dictionary<string, string> { ["reportId"] = StrikeKey }, mixed),
                "Strike/bombardment reportId must be rejected in wake-up scope.");

            // Unknown, blank, missing, wrong-key, or extra-parameter inputs -> strictly rejected
            Assert(!PlayerReplyScope.Allows(ackSpec, new Dictionary<string, string> { ["reportId"] = new string('F', 64) }, mixed),
                "Unknown reportId must be rejected.");
            Assert(!PlayerReplyScope.Allows(ackSpec, new Dictionary<string, string> { ["reportId"] = "" }, mixed),
                "Empty reportId must be rejected.");
            Assert(!PlayerReplyScope.Allows(ackSpec, new Dictionary<string, string> { ["reportId"] = "   " }, mixed),
                "Whitespace reportId must be rejected.");
            Assert(!PlayerReplyScope.Allows(ackSpec, new Dictionary<string, string>(), mixed),
                "Missing reportId must be rejected.");
            Assert(!PlayerReplyScope.Allows(ackSpec, new Dictionary<string, string> { ["battleId"] = "1976" }, mixed),
                "Non-reportId parameter must be rejected.");
            Assert(!PlayerReplyScope.Allows(ackSpec, new Dictionary<string, string> { ["reportId"] = BattlePinKey, ["extra"] = "1" }, mixed),
                "Extra parameter alongside reportId must be rejected.");

            // Non-battle strategic tools remain rejected
            Assert(!PlayerReplyScope.Allows(TurnToolCatalog.AllSpecs["city_queue"], new Dictionary<string, string>(), mixed) &&
                   !PlayerReplyScope.Allows(TurnToolCatalog.AllSpecs["move_army"], new Dictionary<string, string>(), mixed),
                "Non-battle strategic tools must remain rejected in wake-up scope.");

            // Stale / dismissed / obsolete / truncated / duplicate / wrong-viewer BattlePin -> rejected
            var dismissed = BuildView(withBattlePin: true, battlePinDismissed: true);
            Assert(!PlayerReplyScope.Allows(ackSpec, new Dictionary<string, string> { ["reportId"] = BattlePinKey }, dismissed),
                "Dismissed battle pin must fail BattlePin.Current and be rejected.");

            var obsolete = BuildView(withBattlePin: true);
            obsolete.EventsAndNotifications.RecentNotifications[0].Flags = "Obsolete";
            Assert(!PlayerReplyScope.Allows(ackSpec, new Dictionary<string, string> { ["reportId"] = BattlePinKey }, obsolete),
                "Obsolete battle aftermath notification must be rejected.");

            var truncated = BuildView(withBattlePin: true);
            truncated.EventsAndNotifications.NotificationsTruncated = true;
            Assert(!PlayerReplyScope.Allows(ackSpec, new Dictionary<string, string> { ["reportId"] = BattlePinKey }, truncated),
                "Truncated notification list must be rejected.");

            var duplicate = BuildView(withBattlePin: true);
            duplicate.Military.ReportAcknowledgements.Add(duplicate.Military.ReportAcknowledgements[0]);
            Assert(!PlayerReplyScope.Allows(ackSpec, new Dictionary<string, string> { ["reportId"] = BattlePinKey }, duplicate),
                "Duplicate BattlePin ReportId must be rejected.");

            var wrongSeat = BuildView(withBattlePin: true);
            wrongSeat.EventsAndNotifications.RecentNotifications[0].ViewerEmpireIndex = 2;
            Assert(!PlayerReplyScope.Allows(ackSpec, new Dictionary<string, string> { ["reportId"] = BattlePinKey }, wrongSeat),
                "Cross-seat battle aftermath notification must be rejected.");
        });

        run("WakeUpAck20-3: CurrentReportInput restricts reportId.enum to BattlePin.Action when replies=true and preserves both strike and battle IDs when replies=false", () =>
        {
            var consumed = new HashSet<string>();
            var mixed = BuildView(withBattlePin: true, withSecondBattlePin: true, withStrike: true);

            // Main turn (replies: false) keeps both strike and battle IDs
            var mainPalette = TurnToolCatalog.EvaluateDynamicPalette(mixed, consumed);
            EmpireTurnToolSession.CurrentReportInput(mainPalette, mixed, replies: false);
            var mainIds = ExtractReportIdEnum(mainPalette);
            Assert(mainIds.SequenceEqual(new[] { StrikeKey, BattlePinKey, BattlePinKey2 }),
                $"replies=false must keep strike + battle IDs, got [{string.Join(",", mainIds)}].");

            // Default 2-argument call preserves replies=false behavior
            var defaultPalette = TurnToolCatalog.EvaluateDynamicPalette(mixed, consumed);
            EmpireTurnToolSession.CurrentReportInput(defaultPalette, mixed);
            Assert(ExtractReportIdEnum(defaultPalette).SequenceEqual(new[] { StrikeKey, BattlePinKey, BattlePinKey2 }),
                "Default CurrentReportInput call must preserve replies=false behavior.");

            // Wake-up wave (replies: true) keeps strictly BattlePin.Action IDs
            var replyPalette = TurnToolCatalog.EvaluateDynamicPalette(mixed, consumed);
            EmpireTurnToolSession.CurrentReportInput(replyPalette, mixed, replies: true);
            var replyIds = ExtractReportIdEnum(replyPalette);
            Assert(replyIds.SequenceEqual(new[] { BattlePinKey, BattlePinKey2 }) && !replyIds.Contains(StrikeKey),
                $"replies=true must restrict reportId.enum strictly to BattlePin.Action IDs, got [{string.Join(",", replyIds)}].");

            // Strike-only view: replies=false retains StrikeKey, replies=true strips acknowledge_report completely
            var strikeOnly = BuildView(withStrike: true);
            var mainStrike = TurnToolCatalog.EvaluateDynamicPalette(strikeOnly, consumed);
            EmpireTurnToolSession.CurrentReportInput(mainStrike, strikeOnly, replies: false);
            Assert(ExtractReportIdEnum(mainStrike).SequenceEqual(new[] { StrikeKey }),
                "replies=false must retain strike reportId on strike-only view.");

            var replyStrike = TurnToolCatalog.EvaluateDynamicPalette(strikeOnly, consumed);
            EmpireTurnToolSession.CurrentReportInput(replyStrike, strikeOnly, replies: true);
            Assert(!replyStrike.ActiveToolNames.Contains("acknowledge_report") &&
                   replyStrike.ExcludedToolsWithReason.TryGetValue("acknowledge_report", out var reason) &&
                   reason == "NoPendingReport",
                "replies=true must remove acknowledge_report when only strike reports exist.");

            // Integrated PlayerPalette check
            var fullReply = EmpireTurnToolSession.PlayerPalette(mixed, consumed, manual: true, replies: true);
            Assert(ExtractReportIdEnum(fullReply).SequenceEqual(new[] { BattlePinKey, BattlePinKey2 }),
                "PlayerPalette(..., replies: true) must only expose BattlePin.Action reportIds.");
            var fullStrikeReply = EmpireTurnToolSession.PlayerPalette(strikeOnly, consumed, manual: true, replies: true);
            Assert(!fullStrikeReply.ActiveToolNames.Contains("acknowledge_report"),
                "PlayerPalette(..., replies: true) must omit acknowledge_report for strike-only views.");
        });

        run("WakeUpAck20-4: ClosingReview strips acknowledge_report on BOTH wave 1 and repeated waves while preserving end_turn and read-only tools", () =>
        {
            var tmp = Directory.CreateTempSubdirectory("wakeup-ack20-");
            try
            {
                var cfg = new ArenaMatchConfig
                {
                    EmpireCount = 2,
                    PlayerSeats = new[] { 0, 1 },
                    RequireManualBattles = true,
                    AllowClosingReplyAtLimit = true,
                    AllowClosingReviewAfterRejection = true,
                    RequireModelDecisions = true,
                    MaxSameTurnWakeUpWaves = 2,
                    MaxSubPhasesPerTurn = 3,
                    MaxTacticalWakeUpWaves = 30,
                    PlayerRoundsPerTurn = 12,
                    RunsOutputDirectory = tmp.FullName,
                    MapDiskSyncMode = "Disabled"
                };

                var v1 = BuildView(seat: 1, turn: 39, frame: 20, withBattlePin: true, withStrike: true);
                var consumed = new HashSet<string>();

                // Baseline sanity: outside ClosingReview, wake-up palette DOES include acknowledge_report (BattlePin only)
                var baselineWakePalette = EmpireTurnToolSession.PlayerPalette(v1, consumed, manual: true, replies: true);
                Assert(baselineWakePalette.ActiveToolNames.Contains("acknowledge_report") &&
                       ExtractReportIdEnum(baselineWakePalette).SequenceEqual(new[] { BattlePinKey }),
                    "Baseline wake-up palette must mount acknowledge_report for the pending battle pin.");

                using var bridge = new BridgeApiClient(new HttpClient { BaseAddress = new Uri("http://offline.invalid/") });
                using var llm = new OpenAiStreamingClient();
                var manuals = new ManualRepository();
                var recorder = new MatchTelemetryRecorder(cfg);

                // Ordinary wake-up session (_closing == null) keeps acknowledge_report
                var ordinarySession = new EmpireTurnToolSession(39, 1, cfg, bridge, llm, manuals, recorder);
                var ordinaryPalette = ordinarySession.ClosingPalette(
                    EmpireTurnToolSession.PlayerPalette(v1, consumed, manual: true, replies: true));
                Assert(ordinarySession.AllowedClosingTool("acknowledge_report") &&
                       ordinaryPalette.ActiveToolNames.Contains("acknowledge_report"),
                    "Ordinary non-closing session must keep acknowledge_report when a BattlePin is pending.");

                // Start ClosingReview for seat 1 on turn 39
                var mainResult = new EmpireTurnSessionResult
                {
                    EmpireIndex = 1,
                    TotalRounds = 12,
                    PromptTokens = 100,
                    ClosingReplyAtLimit = true,
                    ClosingReviewRequired = true,
                    FailedToolAttempts = 1
                };
                var review = ClosingReview.Start(cfg, v1.Meta, mainResult);
                Assert(review != null, "ClosingReview.Start must admit a clear closing-reply seat.");

                ReplyFrame MakeScan(EmpireCompleteHumanView view) => new(
                    view.Meta.GameId,
                    view.Meta.LoadId,
                    view.Meta.SandboxFrame,
                    view.Meta.CapturedAtUtc,
                    false,
                    new Dictionary<int, ReplyFrame.Signal?> { [1] = new(Array.Empty<string>(), "", false, false) });

                // Wave 1 (non-repeated closing review): strips acknowledge_report while preserving end_turn, reads, and wave-1 save_notes
                var wave1Session = new EmpireTurnToolSession(39, 1, cfg, bridge, llm, manuals, recorder);
                Assert(wave1Session.BeginClosingReview(review!, MakeScan(v1), wave: 1, v1) && !review!.Repeated,
                    "ClosingReview wave 1 must open as non-repeated.");

                var wave1Palette = wave1Session.ClosingPalette(
                    EmpireTurnToolSession.PlayerPalette(v1, consumed, manual: true, replies: true));
                Assert(!wave1Palette.ActiveToolNames.Contains("acknowledge_report") &&
                       wave1Palette.ExcludedToolsWithReason.TryGetValue("acknowledge_report", out var w1Reason) &&
                       w1Reason == "ReviewOnly" &&
                       !wave1Session.AllowedClosingTool("acknowledge_report") &&
                       !wave1Session.AllowedClosingTool("Acknowledge_Report"),
                    "ClosingReview wave 1 must strictly strip and deny acknowledge_report.");
                Assert(wave1Palette.ActiveToolNames.Contains("end_turn") &&
                       wave1Palette.ActiveToolNames.Contains("view_panel") &&
                       wave1Palette.ActiveToolNames.Contains("read_manual") &&
                       wave1Palette.ActiveToolNames.Contains("save_notes") &&
                       wave1Session.AllowedClosingTool("end_turn") &&
                       wave1Session.AllowedClosingTool("view_panel") &&
                       wave1Session.AllowedClosingTool("save_notes"),
                    "ClosingReview wave 1 must preserve end_turn, read-only inspection tools, and wave-1 save_notes.");

                // Cleanly complete wave 1 with a single read-only call so wave 2 opens as Repeated
                var readCall = new LlmToolCall { Id = "c1-1", Name = "view_panel", ArgumentsJson = "{\"tab\":\"military\"}" };
                review!.ObserveResponse(1, new LlmStreamCallResult
                {
                    Succeeded = true,
                    PromptTokens = 40,
                    ToolCalls = new List<LlmToolCall> { readCall }
                }, valid: true);
                review.ObserveTool(readCall, new ToolProcessOutcome(true, "ok", new(), v1));
                review.Finish(
                    new EmpireTurnSessionResult { EmpireIndex = 1, TotalRounds = 1, PromptTokens = 40 },
                    v1,
                    new Dictionary<string, int> { ["view_panel"] = 1 },
                    rounds: 1,
                    failed: false);
                Assert(review.Repeated, "ClosingReview must transition to Repeated after a clean wave 1.");

                // Wave 2 (repeated closing review): strips acknowledge_report and save_notes while preserving end_turn and read-only tools
                var v2 = BuildView(seat: 1, turn: 39, frame: 21, withBattlePin: true, withStrike: true);
                var wave2Session = new EmpireTurnToolSession(39, 1, cfg, bridge, llm, manuals, recorder);
                Assert(wave2Session.BeginClosingReview(review, MakeScan(v2), wave: 2, v2) && review.Repeated,
                    "ClosingReview wave 2 must open as repeated.");

                var wave2Palette = wave2Session.ClosingPalette(
                    EmpireTurnToolSession.PlayerPalette(v2, consumed, manual: true, replies: true));
                Assert(!wave2Palette.ActiveToolNames.Contains("acknowledge_report") &&
                       wave2Palette.ExcludedToolsWithReason.TryGetValue("acknowledge_report", out var w2Reason) &&
                       w2Reason == "ReviewOnly" &&
                       !wave2Palette.ActiveToolNames.Contains("save_notes") &&
                       !wave2Session.AllowedClosingTool("acknowledge_report") &&
                       !wave2Session.AllowedClosingTool("save_notes"),
                    "ClosingReview repeated wave must strip and deny acknowledge_report and save_notes.");
                Assert(wave2Palette.ActiveToolNames.Contains("end_turn") &&
                       wave2Palette.ActiveToolNames.Contains("view_panel") &&
                       wave2Palette.ActiveToolNames.Contains("read_manual") &&
                       wave2Palette.ActiveToolNames.All(n => n == "end_turn" || EmpireTurnToolSession.ParallelSafeReadOnlyTools.Contains(n)) &&
                       wave2Session.AllowedClosingTool("end_turn") &&
                       wave2Session.AllowedClosingTool("view_panel"),
                    "ClosingReview repeated wave must preserve ONLY end_turn and read-only inspection tools.");
            }
            finally
            {
                try { tmp.Delete(recursive: true); } catch { }
            }
        });
    }
}
