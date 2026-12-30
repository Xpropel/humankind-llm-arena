using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-23r2 E01 (P0-1) tactical continuation regression tests:
/// - SR24-E01-1: Held waiting phases bind via TryBindHeldActiveBattleForContinuation while TryBindActiveBattleAtLimit stays false
/// - SR24-E01-2: All 20 security/state negatives fail closed
/// - SR24-E01-3: Multi-battle SR22B regression binds preferredBattleGuid without swapping and rejects mixed-battle batches
/// - SR24-E01-4: Cold resume (LoadPaused + RestoreResumedPendingSeats) accepts held ContenderRoundAcknowledge and rejects disabled/ended battles
/// - SR24-E01-5: Immediate tactical tool permissions stay gated by IsOurPhase and post-battle reply scope omits strategic tools
/// - SR24-E01-6: ClassifySeatWakeUp routes ActiveBattle-only non-actionable probes to WakeUpWaveKind.Tactical
/// </summary>
public static class SR23r2FowPurityE01Tests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR24-E01-1: Held waiting phases bind for continuation while immediate phase check stays false", () =>
        {
            var cfg = BuildConfig();
            foreach (var (state, playing, deployReady) in new (string, int, bool?)[]
            {
                ("ContenderRoundAcknowledge", 1, null),
                ("ContenderRound", 1, null),
                ("Deployment", 0, true),
                ("ResultAcknowledge", 1, null)
            })
            {
                var v = BuildSeatView(0, 40, 500, true, 8025UL, state, playing, deployReady);
                Assert(ArenaMatchRunner.TryBindHeldActiveBattleForContinuation(cfg, v, 0, 40, out ulong bound, out string sig, 8025UL) &&
                       bound == 8025UL && sig == "ActiveBattle:8025",
                    $"Expected TryBindHeldActiveBattleForContinuation to bind {state}.");
                Assert(!ArenaMatchRunner.TryBindActiveBattleAtLimit(cfg, v, 0, 40, out _, out _, 8025UL),
                    $"TryBindActiveBattleAtLimit must remain false during non-actionable {state}.");
            }
        });

        run("SR24-E01-2: Security and lifecycle negatives fail closed in TryBindHeldActiveBattleForContinuation", () =>
        {
            var cfg = BuildConfig();
            var negatives = new (string Name, EmpireCompleteHumanView View, ulong Preferred, ArenaMatchConfig? OverrideCfg)[]
            {
                ("IsFinished", MutateBattle(b => b.IsFinished = true), 8025UL, null),
                ("MissingBlocker", MutateView(v => v.Meta.MandatoryTurnBlockers.Clear()), 8025UL, null),
                ("WaitingSandboxTurnBegin", BuildHeld("WaitingSandboxTurnBegin"), 8025UL, null),
                ("Siege", BuildHeld("Siege"), 8025UL, null),
                ("SiegeContinued", BuildHeld("SiegeContinued"), 8025UL, null),
                ("OwnContenderVerifiedFalse", MutateBattle(b => b.ViewerTurn!.OwnContenderVerified = false), 8025UL, null),
                ("OwnContenderVerifiedNull", MutateBattle(b => b.ViewerTurn!.OwnContenderVerified = null), 8025UL, null),
                ("RequireManualBattlesFalse", MutateBattle(b => b.ViewerTurn!.RequireManualBattles = false), 8025UL, null),
                ("PlayerControlEnabledFalse", MutateBattle(b => b.ViewerTurn!.PlayerControlEnabled = false), 8025UL, null),
                ("ForceAIControlTrue", MutateBattle(b => b.ViewerTurn!.ForceAIControl = true), 8025UL, null),
                ("ObserverNotParticipant", MutateBattle(b => { b.AttackerEmpireIndex = 1; b.DefenderEmpireIndex = 2; }), 8025UL, null),
                ("ForeignViewerTurnEmpire", MutateBattle(b => b.ViewerTurn!.EmpireIndex = 1), 8025UL, null),
                ("MismatchedViewerTurnState", MutateBattle(b => b.ViewerTurn!.BattleState = "Deployment"), 8025UL, null),
                ("MissingPreferredBattleGuid", BuildHeld("ContenderRoundAcknowledge"), 9999UL, null),
                ("DuplicateBattleGuid", MutateView(v => v.Military.ActiveBattles.Add(BuildBattle(8025UL, "ContenderRoundAcknowledge", 1, null))), 8025UL, null),
                ("SeatNotAlive", MutateView(v => v.Meta.IsAlive = false), 8025UL, null),
                ("EmptyGameId", MutateView(v => v.Meta.GameId = ""), 8025UL, null),
                ("EmptyLoadId", MutateView(v => v.Meta.LoadId = ""), 8025UL, null),
                ("ConfigManualFalse", BuildHeld("ContenderRoundAcknowledge"), 8025UL, BuildConfig(requireManual: false)),
                ("ConfigTacticalWavesZero", BuildHeld("ContenderRoundAcknowledge"), 8025UL, BuildConfig(maxTacticalWaves: 0))
            };
            foreach (var (name, view, preferred, overrideCfg) in negatives)
                Assert(!ArenaMatchRunner.TryBindHeldActiveBattleForContinuation(overrideCfg ?? cfg, view, 0, 40, out _, out _, preferred),
                    $"Negative case '{name}' must fail closed.");
        });

        run("SR24-E01-3: Multi-battle SR22B regression binds preferred battle without swapping and rejects mixed batch", () =>
        {
            var cfg = BuildConfig(allowTactical: true);
            var view = BuildSeatView(0, 40, 930, false);
            view.Meta.MandatoryTurnBlockers.Add(new MandatoryBlockerDto { Category = "ActiveBattle", ReferenceId = "5603" });
            view.Meta.MandatoryTurnBlockers.Add(new MandatoryBlockerDto { Category = "ActiveBattle", ReferenceId = "5971" });
            view.Military.ActiveBattles.Add(BuildBattle(5603UL, "ContenderRound", 0, null));
            view.Military.ActiveBattles.Add(BuildBattle(5971UL, "ContenderRoundAcknowledge", 1, null));

            var session = (EmpireTurnToolSession)RuntimeHelpers.GetUninitializedObject(typeof(EmpireTurnToolSession));
            SetField(session, "_config", cfg);
            SetField(session, "_empireIndex", 0);
            SetField(session, "_turn", 40);
            SetField(session, "_ctx", RuntimeHelpers.GetUninitializedObject(typeof(ToolSessionContext)));

            var apply = typeof(EmpireTurnToolSession).GetMethod("ApplyEndOfRoundLimitFlags", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var call = new LlmStreamCallResult { Succeeded = true, ToolCalls = new List<LlmToolCall> { new() { Id = "bat-4", Name = "battle_command" } } };
            var receipt5971 = new TrialReplies.TacticalContinuationReceipt(
                1, "sr23r2-game", "sr23r2-load", 40, 0, 5971UL, 920, 4, 4, "bat-4", "rcpt-5971",
                "battle_tactical", "bat-4", "Valid", "Valid", OrderAudit.Applied, "ActiveBattle:5971");
            var res5971 = new EmpireTurnSessionResult { EmpireIndex = 0, TotalRounds = 4, PromptTokens = 200 };
            apply.Invoke(session, new object?[] { view, call, null, null, false, false, false, 4, 4, res5971, 0, receipt5971 });
            Assert(res5971.ManualBattleAtLimit && res5971.TacticalContinuationAtLimit &&
                   res5971.TacticalReceipt?.BattleGuid == 5971UL &&
                   res5971.TacticalReceipt.MandatoryBlockerSignature == "ActiveBattle:5971" &&
                   res5971.TacticalReceipt.SandboxFrame == 930,
                "Expected final round targeting 5971 to bind 5971 without swapping to 5603.");

            var receipt5603 = receipt5971 with { BattleGuid = 5603UL, MandatoryBlockerSignature = "ActiveBattle:5603" };
            var res5603 = new EmpireTurnSessionResult { EmpireIndex = 0, TotalRounds = 4, PromptTokens = 200 };
            apply.Invoke(session, new object?[] { view, call, null, null, false, false, false, 4, 4, res5603, 0, receipt5603 });
            Assert(res5603.TacticalContinuationAtLimit && res5603.TacticalReceipt?.BattleGuid == 5603UL,
                "Expected final round targeting 5603 to bind 5603.");

            var resMixed = new EmpireTurnSessionResult { EmpireIndex = 0, TotalRounds = 4, PromptTokens = 200 };
            apply.Invoke(session, new object?[] { view, call, null, null, false, false, false, 4, 4, resMixed, 0, null });
            Assert(!resMixed.TacticalContinuationAtLimit && !resMixed.ManualBattleAtLimit,
                "Mixed-battle batch (null receipt) must stay rejected.");
        });

        run("SR24-E01-4: Cold resume accepts held ContenderRoundAcknowledge and rejects disabled or ended battle", () =>
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "sr23r2_e01_resume_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                var fx = BuildHeldPauseFixture(tempRoot, "ok", allowTactical: true);
                var resumed = TrialReplies.LoadPaused(fx.RunDir, fx.Branch, fx.Overview, fx.Barrier, fx.Config, fx.ClaimLookup);
                Assert(resumed.TacticalPending.SequenceEqual(new[] { 0 }), "Expected seat 0 in TacticalPending during ContenderRoundAcknowledge.");

                var runner = (ArenaMatchRunner)RuntimeHelpers.GetUninitializedObject(typeof(ArenaMatchRunner));
                SetField(runner, "_config", fx.Config);
                var stateType = typeof(ArenaMatchRunner).GetNestedType("SameTurnInputState", BindingFlags.NonPublic)!;
                var restore = typeof(ArenaMatchRunner).GetMethod("RestoreResumedPendingSeats", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var inputs = Activator.CreateInstance(stateType, nonPublic: true)!;
                restore.Invoke(runner, new object[] { resumed, new Dictionary<int, EmpireCompleteHumanView> { [0] = fx.Seat0View }, inputs, 40 });
                var noEnd = (HashSet<int>)stateType.GetField("NoEnd", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(inputs)!;
                Assert(noEnd.Contains(0), "RestoreResumedPendingSeats must place held seat 0 into NoEnd.");

                var endedView = BuildSeatView(0, 40, 505, false);
                AssertThrowsInvalidDataFromInvoke(() =>
                    restore.Invoke(runner, new object[] { resumed, new Dictionary<int, EmpireCompleteHumanView> { [0] = endedView }, Activator.CreateInstance(stateType, true)!, 40 }),
                    "ended battle on cold resume must fail closed");

                var finishedView = BuildHeld("ContenderRoundAcknowledge");
                finishedView.Meta.SandboxFrame = 505;
                finishedView.Military.ActiveBattles[0].IsFinished = true;
                AssertThrowsInvalidDataFromInvoke(() =>
                    restore.Invoke(runner, new object[] { resumed, new Dictionary<int, EmpireCompleteHumanView> { [0] = finishedView }, Activator.CreateInstance(stateType, true)!, 40 }),
                    "finished battle on cold resume must fail closed");

                var fxFalse = BuildHeldPauseFixture(tempRoot, "def_false", allowTactical: false);
                AssertThrowsInvalidData(() =>
                    TrialReplies.LoadPaused(fxFalse.RunDir, fxFalse.Branch, fxFalse.Overview, fxFalse.Barrier, fxFalse.Config, fxFalse.ClaimLookup),
                    "AllowTacticalContinuationAtLimit=false must reject command-based resume");
            }
            finally { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); }
        });

        run("SR24-E01-5: Immediate tactical tool permissions stay gated by IsOurPhase and post-battle scope omits strategic tools", () =>
        {
            foreach (var (state, playing, deployReady) in new (string, int, bool?)[]
            {
                ("ContenderRoundAcknowledge", 1, null),
                ("ContenderRound", 1, null),
                ("Deployment", 0, true),
                ("ResultAcknowledge", 1, null)
            })
            {
                var v = BuildSeatView(0, 40, 500, true, 8025UL, state, playing, deployReady);
                Assert(TacticalRules.Options(v.Military.ActiveBattles[0], 0).Count == 0, $"TacticalRules.Options must be empty during {state}.");
                Assert(!EmpireTurnToolSession.CombatInputAllowed("battle_command",
                    new Dictionary<string, string> { ["battleId"] = "8025", ["action"] = "end_round" }, v),
                    $"CombatInputAllowed must reject end_round during {state}.");
                var palette = TurnToolCatalog.EvaluateDynamicPalette(v, new HashSet<string>());
                EmpireTurnToolSession.OnlyManualBattleInput(palette);
                bool hadBattle = palette.ActiveToolNames.Contains("battle_command");
                EmpireTurnToolSession.CurrentCombatInput(palette, v, replies: true);
                Assert(!palette.ActiveToolNames.Contains("battle_command"), $"battle_command must be excluded during {state}.");
                if (hadBattle)
                    Assert(palette.ExcludedToolsWithReason.TryGetValue("battle_command", out string? r) && r == "NoCurrentParticipantAction",
                        $"Expected NoCurrentParticipantAction during {state}, got '{r}'.");
            }

            var vAck = BuildHeld("ContenderRoundAcknowledge");
            var synthetic = new DynamicToolPaletteSnapshot();
            synthetic.ActiveToolNames.Add("battle_command");
            synthetic.OpenAiTools.Add(JsonSerializer.Deserialize<object>(
                "{\"type\":\"function\",\"function\":{\"name\":\"battle_command\",\"parameters\":{\"type\":\"object\",\"properties\":{\"battleId\":{\"type\":\"string\"},\"action\":{\"type\":\"string\",\"enum\":[\"end_round\"]}}}}}")!);
            EmpireTurnToolSession.CurrentCombatInput(synthetic, vAck, replies: true);
            Assert(!synthetic.ActiveToolNames.Contains("battle_command") &&
                   synthetic.ExcludedToolsWithReason.TryGetValue("battle_command", out string? excl) && excl == "NoCurrentParticipantAction",
                "CurrentCombatInput must strip battle_command with NoCurrentParticipantAction during ContenderRoundAcknowledge.");

            var vEnded = BuildSeatView(0, 40, 510, false);
            var endPalette = TurnToolCatalog.EvaluateDynamicPalette(vEnded, new HashSet<string>());
            PlayerReplyScope.Filter(endPalette, vEnded);
            Assert(endPalette.ActiveToolNames.Contains("end_turn") &&
                   !endPalette.ActiveToolNames.Contains("battle_command") &&
                   !endPalette.ActiveToolNames.Contains("move_army"),
                "Post-battle reply scope must keep end_turn and exclude battle_command and move_army.");
        });

        run("SR24-E01-6: ClassifySeatWakeUp routes ActiveBattle-only non-actionable probes to Tactical wave budget", () =>
        {
            var heldSig = new ReplyFrame.Signal(new[] { "ActiveBattle" }, "ActiveBattle:8025", false, true, false, false);
            Assert(ArenaMatchRunner.ClassifySeatWakeUp(heldSig, false, 4, 4, 0, 20) == ArenaMatchRunner.WakeUpWaveKind.Tactical &&
                   ArenaMatchRunner.ClassifySeatWakeUp(heldSig, false, 0, 4, 0, 20) == ArenaMatchRunner.WakeUpWaveKind.Tactical &&
                   ArenaMatchRunner.ClassifySeatWakeUp(heldSig, false, 0, 4, 20, 20) == ArenaMatchRunner.WakeUpWaveKind.None,
                "ActiveBattle-only held probe must use Tactical budget exclusively when cap > 0.");
            Assert(ArenaMatchRunner.ClassifySeatWakeUp(heldSig, false, 0, 4, 0, 0) == ArenaMatchRunner.WakeUpWaveKind.Regular &&
                   ArenaMatchRunner.ClassifySeatWakeUp(heldSig, false, 4, 4, 0, 0) == ArenaMatchRunner.WakeUpWaveKind.None,
                "With tacticalWaveCap=0, held ActiveBattle probe must fall back to Regular cap.");
            var mixedSig = new ReplyFrame.Signal(new[] { "ActiveBattle", "SurrenderProposal" }, "mixed", false, true, false, true);
            Assert(ArenaMatchRunner.ClassifySeatWakeUp(mixedSig, false, 0, 4, 0, 20) == ArenaMatchRunner.WakeUpWaveKind.Regular &&
                   ArenaMatchRunner.ClassifySeatWakeUp(mixedSig, false, 4, 4, 0, 20) == ArenaMatchRunner.WakeUpWaveKind.None,
                "Non-battle mandatory with non-actionable battle must stay on Regular cap and never borrow Tactical reserve.");
        });
    }

    private static ArenaMatchConfig BuildConfig(bool allowTactical = true, bool requireManual = true, int maxTacticalWaves = 20) => new()
    {
        EmpireCount = 2, PlayerSeats = new[] { 0, 1 }, PlayerRoundsPerTurn = 4,
        MaxTurns = 49, MaxSubPhasesPerTurn = 3, MaxSameTurnWakeUpWaves = 2, MaxTacticalWakeUpWaves = maxTacticalWaves,
        TacticalWakeUpRounds = 12, RequireModelDecisions = true, EnableTacticalBattles = true,
        RequireManualBattles = requireManual, AllowTacticalContinuationAtLimit = allowTactical,
        DefaultModelProfile = new LlmEndpointProfile { BaseUrl = "http://unused.invalid", Model = "model-a", MaxOutputTokens = 4096 }
    };

    private static EmpireCompleteHumanView BuildHeld(string state) => BuildSeatView(0, 40, 500, true, 8025UL, state, 1, null);
    private static EmpireCompleteHumanView MutateView(Action<EmpireCompleteHumanView> f) { var v = BuildHeld("ContenderRoundAcknowledge"); f(v); return v; }
    private static EmpireCompleteHumanView MutateBattle(Action<BattleCompleteState> f) { var v = BuildHeld("ContenderRoundAcknowledge"); f(v.Military.ActiveBattles[0]); return v; }

    private static BattleCompleteState BuildBattle(ulong guid, string state, int playing, bool? deployReady) => new()
    {
        BattleGuid = guid, BattleState = state, CurrentRound = 1, MaximumRoundCount = 3,
        AttackerEmpireIndex = 0, DefenderEmpireIndex = 1, EmpirePlayingIndex = playing,
        ViewerTurn = new BattleViewerTurnDto
        {
            EmpireIndex = 0, BattleState = state, ViewerRole = "Attacker", OwnGroupRole = "Attacker",
            OwnContenderVerified = true, RequireManualBattles = true, PlayerControlEnabled = true,
            ForceAIControl = false, CurrentTurn = 40, DeploymentReady = deployReady
        },
        Report = new BattleReportDto { Available = true, SimulationBattleState = state, RoundCount = 1 }
    };

    private static EmpireCompleteHumanView BuildSeatView(int seat, int turn, int frame, bool includeBattle,
        ulong battleGuid = 8025UL, string battleState = "ContenderRoundAcknowledge", int playing = 1, bool? deployReady = null)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = seat, Turn = turn, IsAlive = true, IsReady = false, NumberOfMajorEmpires = 2,
                GameId = "sr23r2-game", LoadId = "sr23r2-load", BridgeVersion = ArenaRelease.Current,
                SandboxFrame = frame, WorldWidth = 20, WorldHeight = 20,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, IsSelf = seat == 0, IsAlive = true, EmpireName = "Empire0", Rank = 1 },
                    new() { EmpireIndex = 1, IsSelf = seat == 1, IsAlive = true, EmpireName = "Empire1", Rank = 2 }
                }
            }
        };
        v.Map.HexTilesIncluded = true;
        if (includeBattle)
        {
            v.Meta.MandatoryTurnBlockers.Add(new MandatoryBlockerDto { Category = "ActiveBattle", ReferenceId = battleGuid.ToString(System.Globalization.CultureInfo.InvariantCulture) });
            v.Military.ActiveBattles.Add(BuildBattle(battleGuid, battleState, playing, deployReady));
        }
        return v;
    }

    private sealed record PauseFixture(string RunDir, PreparedBranch Branch, GameOverviewDto Overview, TurnBarrierStatusDto Barrier,
        ArenaMatchConfig Config, EmpireCompleteHumanView Seat0View, Func<string, string> ClaimLookup);

    private static PauseFixture BuildHeldPauseFixture(string tempRoot, string suffix, bool allowTactical)
    {
        string prepId = Guid.NewGuid().ToString("N");
        var cfg = BuildConfig(allowTactical: allowTactical);
        cfg.RunsOutputDirectory = tempRoot;
        var ov = new GameOverviewDto
        {
            IsInGame = true, Turn = 40, SandboxFrame = 500, GameId = "sr23r2-game", LoadId = "sr23r2-load",
            PluginVersion = ArenaRelease.Current, CurrentSandboxState = "SandboxState_TurnMain",
            EndGameStatus = "NotEnded", NumberOfMajorEmpires = 2, Spectator = new() { AllAiAutoPlay = true },
            Session = new() { PreparationId = prepId, PreparationState = "Held", PreparationTurn = 40, PreparationStopTurn = 50 },
            MajorEmpires = new List<EmpireSummaryDto>
            {
                new() { EmpireIndex = 0, EmpireName = "Empire0", CurrentFactionName = "Mycenaeans", IsAlive = true, IsReady = false },
                new() { EmpireIndex = 1, EmpireName = "Empire1", CurrentFactionName = "Mycenaeans", IsAlive = true, IsReady = false }
            }
        };
        var barrier = new TurnBarrierStatusDto
        {
            BarrierEnabled = true, Turn = 40, SandboxFrame = 505, GameId = "sr23r2-game", LoadId = "sr23r2-load",
            Config = new TurnBarrierConfigDto { Enabled = true, HoldTurnUntilLlmReady = true, SuppressNativeAiBrainOnLlmEmpires = true, AutoDelegateActiveBattlesOnEndTurn = false, EnableTacticalBattles = true, RequireManualBattles = true, LlmControlledEmpireIndices = new List<int> { 0, 1 } },
            ManualBattleWait = new ManualBattleWaitStatusDto { HookBound = true, Enabled = true },
            Empires = new List<TurnBarrierEmpireStateDto>
            {
                new() { EmpireIndex = 0, IsAlive = true, IsLlmControlled = true, IsEngineReady = false },
                new() { EmpireIndex = 1, IsAlive = true, IsLlmControlled = true, IsEngineReady = false }
            }
        };
        var v0 = BuildHeld("ContenderRoundAcknowledge");
        var v1 = BuildSeatView(1, 40, 500, false);
        var rec = new MatchTelemetryRecorder(cfg, suffix);
        rec.UpdateGameMetadata(ov);
        rec.RecordPlayerOpening(ov, new Dictionary<int, EmpireCompleteHumanView> { [0] = v0, [1] = v1 }, barrier, cfg, prepId);
        rec.RecordEmpireHumanView(40, 0, v0);
        rec.RecordEmpireHumanView(40, 1, v1);

        string obsDir = Path.Combine(rec.RunDirectory, "scenario", "turns", "turn_0040");
        Directory.CreateDirectory(obsDir);
        File.WriteAllText(Path.Combine(obsDir, "observation.json"), JsonSerializer.Serialize(new { Mode = "PlayerOpening", PreparationId = prepId, LoadId = ov.LoadId, GameId = ov.GameId, ObservedDigest = "digest-sr23r2", OpeningDigest = "digest-sr23r2", SandboxFrame = 500, AllSeatsHeld = true }));
        File.WriteAllText(Path.Combine(rec.RunDirectory, "scenario_reference.json"), JsonSerializer.Serialize(new { Id = prepId, Turn = 40, StopTurn = 50, Fingerprint = "digest-sr23r2", FingerprintVersion = OpeningDecisions.Version, Verified = true, GameId = ov.GameId, LoadId = ov.LoadId, SandboxFrame = 500, Players = new[] { 0, 1 }, RequireManualBattles = true }));
        File.WriteAllText(Path.Combine(tempRoot, prepId + ".handoff"), JsonSerializer.Serialize(new ExperimentStop { Id = prepId, GameId = ov.GameId, LoadId = ov.LoadId, StartTurn = 40, StopTurn = 50, SeatCount = 2 }));

        TrialReplies.TacticalContinuationReceipt? receipt = null;
        for (int r = 1; r <= 4; r++)
        {
            var batCmd = new GameActionCommandDto { ActionId = "bat-4", ActionType = "battle_tactical", Parameters = new Dictionary<string, string> { ["battleGuid"] = "8025", ["operation"] = "end_round" } };
            var auditCall = rec.RecordLlmCall(40, 1, r, 0, "Empire0", "Mycenaeans", 1, "sys", "user",
                new LlmStreamCallResult { Succeeded = true, HttpStatusCode = 200, PromptTokens = 100, CompletionTokens = 20, FinishReason = "tool_calls", RequestedModel = "model-a", MaxOutputTokens = 4096 },
                new ParsedTurnDecision { ParseSucceeded = true, Commands = r < 4 ? new List<GameActionCommandDto>() : new List<GameActionCommandDto> { batCmd } },
                round: r, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);
            if (r < 4) { rec.RecordToolCall(new ToolCallAuditLine { Turn = 40, EmpireIndex = 0, Round = r, ProviderCallSequence = auditCall.CallSequence, ToolCallId = $"c0-{r}", ToolName = "view_panel", Succeeded = true, TimestampUtc = DateTimeOffset.UtcNow }); continue; }
            var batLine = new ToolCallAuditLine { Turn = 40, EmpireIndex = 0, Round = 4, ProviderCallSequence = auditCall.CallSequence, ToolCallId = "bat-4", ToolName = "battle_command", Succeeded = true, VerifiedActions = 1, TimestampUtc = DateTimeOffset.UtcNow };
            rec.CommitTool(batLine, new[] { (batCmd, new GameActionResultDto { ActionId = "bat-4", ActionType = "battle_tactical", Succeeded = true, OrderType = "OrderBattleEndRound", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1, OutcomeKind = OrderOutcomeKind.Applied }) }, 1, ActionAuditPhaseKind.Interactive);
            receipt = new TrialReplies.TacticalContinuationReceipt(1, ov.GameId, ov.LoadId, 40, 0, 8025UL, 500, 4, auditCall.CallSequence, "bat-4", batLine.ReceiptId!, "battle_tactical", "bat-4", "Valid", "Valid", OrderAudit.Applied, "ActiveBattle:8025");
        }
        TrialReplies.SaveTacticalContinuation(rec.RunDirectory, v0.Meta, new EmpireTurnSessionResult { EmpireIndex = 0, TotalRounds = 4, PromptTokens = 400, ManualBattleAtLimit = true, TacticalContinuationAtLimit = true, TacticalReceipt = receipt });
        rec.RecordLlmCall(40, 1, 1, 1, "Empire1", "Mycenaeans", 1, "sys", "user",
            new LlmStreamCallResult { Attempts = 1, StreamRequested = false, FinalTransportStage = "HttpStatus", Succeeded = false, HttpStatusCode = 503, RequestedModel = "model-a", ReasoningEffort = cfg.DefaultModelProfile.ReasoningEffort, MaxOutputTokens = 4096 },
            new ParsedTurnDecision { ParseSucceeded = false }, round: 1, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);
        rec.FinalizeRun("PausedProviderOutage", "Seat 1 provider 503");
        return new PauseFixture(rec.RunDirectory, new PreparedBranch(new ScenarioPlan(), prepId, ov.GameId, ov.LoadId, 40, "digest-sr23r2"), ov, barrier, cfg, v0, id => Path.Combine(tempRoot, id + ".handoff"));
    }

    private static void SetField(object target, string name, object value) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    private static void AssertThrowsInvalidData(Action act, string label) { try { act(); } catch (InvalidDataException) { return; } throw new InvalidOperationException("Expected InvalidDataException: " + label); }
    private static void AssertThrowsInvalidDataFromInvoke(Action act, string label) { try { act(); } catch (TargetInvocationException ex) when (ex.InnerException is InvalidDataException) { return; } throw new InvalidOperationException("Expected TargetInvocationException(InvalidDataException): " + label); }
    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message); }
}
