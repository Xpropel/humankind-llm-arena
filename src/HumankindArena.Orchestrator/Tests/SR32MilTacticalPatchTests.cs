using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-32 tactical suite for battle 2966 wait evidence in FinalIndependentReview F14, report 66.
/// - SR32-MT-1: Unchanged opponent-turn manual battle skips redundant LLM polls and preserves PlayerRoundsPerTurn
///   while waking immediately when control returns (async StopOrWaitPassiveBattleAsync proof).
/// - SR32-MT-2: VisibleWakeDigest changes on CurrentRound, EmpirePlayingIndex, visible unit tile/HP,
///   incoming diplomacy (demand/treaty/gift/surrender/agreement/consulate), notifications/events, city/tech transitions.
/// - SR32-MT-3: Hidden foreign data outside viewer FoW and SandboxFrame/diagnostics NEVER alter VisibleWakeDigest;
///   RoundWasPassiveWait rejects mutations/end_turn/errors.
/// - SR32-MT-4: Hygiene (LF, zero BOM, zero secrets, line caps, PY_COUNT == 0).
/// </summary>
public static class SR32MilTacticalPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        R289PassiveBattleTests.Register(run, MakeWaitingView);

        run("SR32-MT-1 (F14): Unchanged opponent-turn battle skips redundant polls without spending round budget", () =>
        {
            var cfg = new ArenaMatchConfig { RequireManualBattles = true, PlayerRoundsPerTurn = 14, BattleInactivityTimeoutSeconds = 30 };
            var waitView = MakeWaitingView(frame: 12000, playingEmpire: 3, round: 1);
            Assert(EmpireTurnToolSession.CanWaitOnOpponentBattle(waitView, 2, requireManualBattles: true),
                "Seat 2 waiting on E3 manual ContenderRound must satisfy CanWaitOnOpponentBattle.");
            Assert(!EmpireTurnToolSession.CanWaitOnOpponentBattle(waitView, 2, requireManualBattles: false),
                "Auto-battle mode must not skip polls via passive manual-battle wait.");

            var readOnlyRes = new LlmStreamCallResult { ToolCalls = new List<LlmToolCall> { new() { Id = "t1", Name = "view_panel" } } };
            var session = new EmpireTurnToolSession(74, 2, cfg, null!, null!, null!, null!) { PassiveBattleWaitPollIntervalMs = 0 };
            session.RecordPassiveBattleWaitState(waitView, readOnlyRes, null, null, turnEnded: false, anyActionFailedInThisRound: false, round: 1);

            int pollCount = 0;
            session.PassiveBattlePollOverride = (_, _) =>
            {
                pollCount++;
                var next = MakeWaitingView(frame: 12000 + pollCount * 5, playingEmpire: pollCount == 1 ? 3 : 2, round: 1);
                return Task.FromResult(next);
            };
            var res = new EmpireTurnSessionResult { EmpireIndex = 2 };
            var msgs = new List<LlmChatMessage> { new() { Role = "tool", ToolCallId = "t1", Name = "view_panel", Content = "panel ok" } };
            var resumed = session.StopOrWaitPassiveBattleAsync(waitView, res, round: 2, requireFinalConfirmation: false, msgs, default).GetAwaiter().GetResult();

            Assert(resumed != null && resumed.Military.ActiveBattles[0].EmpirePlayingIndex == 2, "Wait must return immediately once control transfers to E2.");
            Assert(pollCount == 2 && res.SkippedPassiveBattleWaitPolls == 2, $"Expected 2 skipped polls before handoff, got poll={pollCount}, skipped={res.SkippedPassiveBattleWaitPolls}.");
            Assert(msgs[0].Content!.Contains("[PassiveBattleWaitEnded: skipped 2 unchanged poll(s)", StringComparison.Ordinal), "Wake note must be appended to last tool message.");

            // Final confirmation sub-phase must never skip.
            string d = EmpireTurnToolSession.ComputeVisibleWakeDigest(waitView, 2);
            Assert(!EmpireTurnToolSession.ShouldSkipPassiveBattleWait(waitView, 2, 1, d, true, requireFinalConfirmation: true),
                "Final confirmation wake must never skip.");
            Assert(!EmpireTurnToolSession.ShouldSkipPassiveBattleWait(waitView, 2, 0, d, true, requireFinalConfirmation: false),
                "First round (completedRounds==0) must never skip.");

            // SR-32b/SR-33 P0 regression (#1330/#1333): fail-closed on actionable/unknown battle states.
            EmpireCompleteHumanView PhaseView(string state, Action<BattleViewerTurnDto> editVt, int playing = 3)
            {
                var v = MakeWaitingView(12000, playingEmpire: playing, round: 1);
                var b = v.Military.ActiveBattles[0];
                b.BattleState = b.ViewerTurn!.BattleState = state;
                b.EmpirePlayingIndex = playing;
                editVt(b.ViewerTurn!);
                return v;
            }
            Assert(!EmpireTurnToolSession.CanWaitOnOpponentBattle(PhaseView("Confirmation", vt => { vt.CanConfirmNow = true; vt.OwnConfirmationReady = false; }), 2, true), "Actionable Confirmation must not wait.");
            Assert(!EmpireTurnToolSession.CanWaitOnOpponentBattle(PhaseView("Confirmation", vt => { vt.CanConfirmNow = false; vt.OwnConfirmationReady = null; }), 2, true), "Unknown OwnConfirmationReady must not wait.");
            Assert(EmpireTurnToolSession.CanWaitOnOpponentBattle(PhaseView("Confirmation", vt => { vt.CanConfirmNow = false; vt.OwnConfirmationReady = true; }), 2, true), "Confirmed opponent-waiting Confirmation may wait.");
            Assert(!EmpireTurnToolSession.CanWaitOnOpponentBattle(PhaseView("ResultAcknowledge", vt => { vt.CanAcknowledgeResultNow = true; vt.HasAcknowledgedPhase = false; }), 2, true), "Actionable ResultAcknowledge must not wait.");
            Assert(!EmpireTurnToolSession.CanWaitOnOpponentBattle(PhaseView("Result", vt => { vt.CanAcknowledgeResultNow = true; }), 2, true), "Actionable Result must not wait.");
            Assert(!EmpireTurnToolSession.CanWaitOnOpponentBattle(PhaseView("Siege", vt => { vt.CanContinueSiegeNow = true; vt.WantsToContinueSiege = false; }), 2, true), "Actionable Siege must not wait.");
            Assert(!EmpireTurnToolSession.CanWaitOnOpponentBattle(PhaseView("Deployment", vt => { vt.DeploymentReady = null; }), 2, true), "Unknown DeploymentReady must not wait.");
            Assert(EmpireTurnToolSession.CanWaitOnOpponentBattle(PhaseView("Deployment", vt => { vt.DeploymentReady = true; }), 2, true), "Finished own Deployment waiting on opponent may wait.");
            Assert(!EmpireTurnToolSession.CanWaitOnOpponentBattle(PhaseView("ContenderRound", _ => { }, playing: -1), 2, true), "Unknown EmpirePlayingIndex (-1) must not wait.");
            Assert(!EmpireTurnToolSession.CanWaitOnOpponentBattle(PhaseView("DeploymentAcknowledge", _ => { }), 2, true), "Ack phase must not wait.");
            var nullVt = MakeWaitingView(12000, 3, 1); nullVt.Military.ActiveBattles[0].ViewerTurn = null!;
            Assert(!EmpireTurnToolSession.CanWaitOnOpponentBattle(nullVt, 2, true), "Null ViewerTurn must not wait.");
            Assert(EmpireTurnToolSession.ComputeVisibleWakeDigest(PhaseView("Confirmation", vt => { vt.CanConfirmNow = true; vt.OwnConfirmationReady = false; }), 2) !=
                   EmpireTurnToolSession.ComputeVisibleWakeDigest(PhaseView("Confirmation", vt => { vt.CanConfirmNow = false; vt.OwnConfirmationReady = true; }), 2),
                "OwnConfirmationReady/CanConfirmNow flip must alter VisibleWakeDigest.");
        });

        run("SR32-MT-2 (F14): Actionable battle, diplomacy, notification, city, and tech changes immediately alter VisibleWakeDigest", () =>
        {
            var baseView = MakeWaitingView(12000, playingEmpire: 3, round: 1);
            string d0 = EmpireTurnToolSession.ComputeVisibleWakeDigest(baseView, 2);

            string CheckChanged(Action<EmpireCompleteHumanView> mutate, string label)
            {
                var v = MakeWaitingView(12000, playingEmpire: 3, round: 1);
                mutate(v);
                string d1 = EmpireTurnToolSession.ComputeVisibleWakeDigest(v, 2);
                Assert(d1 != d0, $"Expected VisibleWakeDigest change for: {label}");
                Assert(!EmpireTurnToolSession.ShouldSkipPassiveBattleWait(v, 2, 1, d0, true, false),
                    $"Expected immediate wake for: {label}");
                return d1;
            }

            CheckChanged(v => v.Military.ActiveBattles[0].CurrentRound = 2, "CurrentRound");
            CheckChanged(v => v.Military.ActiveBattles[0].EmpirePlayingIndex = 2, "EmpirePlayingIndex");
            CheckChanged(v => v.Military.ActiveBattles[0].Report!.Units[1].TileIndex = 503, "visible enemy unit tile");
            CheckChanged(v => v.Military.ActiveBattles[0].Report!.Units[1].HealthRatio = 0.5f, "visible enemy unit HP");
            CheckChanged(v => v.Military.ActiveBattles[0].IsFinished = true, "battle finished");
            CheckChanged(v => v.Diplomacy.Demands.Add(new DemandDto { Index = 1, InitiatorEmpireIndex = 1, TargetEmpireIndex = 2, Status = "Pending", IncomingReference = "inc-1" }), "incoming demand");
            CheckChanged(v => v.Diplomacy.PendingGifts.Add(new GiftPropositionDto { InitiatorEmpireIndex = 1, OtherEmpireIndex = 2, Status = "Pending", ProposedAtTurn = 74, Review = "g-1" }), "incoming gift");
            CheckChanged(v => v.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto { WinnerEmpireIndex = 1, LoserEmpireIndex = 2, EmpireToFill = 2, Status = "Pending", OfferReference = "sr-1" }), "surrender proposition");
            CheckChanged(v => v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, DiplomaticState = "Peace",
                PendingTreatyPropositions = new List<PendingTreatyPropositionDto> { new() { TreatyType = "Trade", PropositionStatus = "Pending", InitiatorEmpireIndex = 1, SignerEmpireIndex = 2, TurnProposed = 74 } }
            }), "pending treaty proposition");
            CheckChanged(v => v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 0, DiplomaticState = "Peace",
                PendingAgreementProposition = new DiplomaticPropositionDto { Category = "Trade", Status = "Pending", InitiatorEmpireIndex = 0, SignerEmpireIndex = 2 }
            }), "pending agreement proposition");
            CheckChanged(v => v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 0, DiplomaticState = "Peace",
                PendingConsulateProposition = new ConsulatePropositionDto { AgreementType = "Embassy", Status = "Pending", InitiatorEmpireIndex = 0, SignerEmpireIndex = 2 }
            }), "pending consulate proposition");
            CheckChanged(v => v.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto { NotificationId = 77, Category = "Alert", Status = "Unread", IsNewThisTurn = true, Turn = 74 }), "new notification");
            CheckChanged(v => v.EventsAndNotifications.HasPendingNarrativeChoice = true, "narrative choice");
            CheckChanged(v => v.Settlements.Add(new SettlementCompleteState { SettlementGuid = 90UL, Status = "City", IsAbleToProduce = true }), "settlement idle transition");
            CheckChanged(v => v.Technology.Queue.Add(new QueuedTechnologyDto { QueueIndex = 0, DefinitionName = "Technology_Wheel" }), "research queue transition");
        });

        run("SR32-MT-3 (F14 FoW & Passive Round Gate): Hidden foreign state never alters digest; mutations do not arm skip", () =>
        {
            var v0 = MakeWaitingView(12000, playingEmpire: 3, round: 1);
            string d0 = EmpireTurnToolSession.ComputeVisibleWakeDigest(v0, 2);

            var vHidden = MakeWaitingView(12555, playingEmpire: 3, round: 1);
            var hiddenEnemy = vHidden.Military.ActiveBattles[0].Report!.Units[2];
            hiddenEnemy.TileIndex = 777;
            hiddenEnemy.HealthRatio = 0.1f;
            hiddenEnemy.IsDead = true;
            vHidden.Military.ActiveBattles[0].DefenderConfirmationReady = true;
            vHidden.Military.ActiveBattles[0].DefenderMainArmyGuid = 99999UL;
            vHidden.Military.VisibleForeignArmies.Add(new ArmyCompleteState { ArmyGuid = 888UL, OwnerEmpireIndex = 3, TileIndex = 12 });
            vHidden.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 12, VisibilityState = "ExploredFogged" });
            vHidden.DiagnosticsWarnings.Add("timing-noise");
            vHidden.ExtractionDurationMs = 987.6;
            vHidden.Meta.SeatObservationSequence = 42L;
            Assert(EmpireTurnToolSession.ComputeVisibleWakeDigest(vHidden, 2) == d0,
                "Hidden foreign unit, private defender fields, fogged hex, SandboxFrame, or diagnostics must never alter VisibleWakeDigest.");

            var battleCmd = new LlmStreamCallResult { ToolCalls = new List<LlmToolCall> { new() { Id = "b1", Name = "battle_command" } } };
            var readNotes = new LlmStreamCallResult { ToolCalls = new List<LlmToolCall> { new() { Id = "r1", Name = "view_panel" }, new() { Id = "r2", Name = "save_notes" } } };
            var empty = new LlmStreamCallResult();
            Assert(!EmpireTurnToolSession.RoundWasPassiveWait(battleCmd, null, null, false, false), "battle_command is productive.");
            Assert(!EmpireTurnToolSession.RoundWasPassiveWait(readNotes, new LlmToolCall { Id = "e1", Name = "end_turn" }, null, false, false), "Deferred end_turn is not passive.");
            Assert(!EmpireTurnToolSession.RoundWasPassiveWait(readNotes, null, "err", false, false), "Input error is not passive.");
            Assert(!EmpireTurnToolSession.RoundWasPassiveWait(readNotes, null, null, false, true), "Failed action is not passive.");
            Assert(EmpireTurnToolSession.RoundWasPassiveWait(readNotes, null, null, false, false), "Read/notes round is passive.");
            Assert(EmpireTurnToolSession.RoundWasPassiveWait(empty, null, null, false, false), "Zero-tool round is passive.");
        });

        run("SR32-MT-4 (Hygiene): LF, zero BOM, zero secrets, line caps, and PY_COUNT == 0", () =>
        {
            string root = FindRepoRoot();
            foreach (var (rel, cap) in new[]
                     {
                         ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs", 500),
                         ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.WaitDigest.cs", 300),
                         ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.RoundExecution.cs", 420),
                         ("src/HumankindArena.Orchestrator/EmpireTurnSessionResult.cs", 50),
                         ("src/HumankindArena.Orchestrator/ArenaMatchRunner.cs", 980),
                         ("src/HumankindArena.Orchestrator/Tests/SR32MilTacticalPatchTests.cs", 260)
                     })
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(bytes.Length > 0 && !(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"Empty or BOM file: {rel}");
                string text = Encoding.UTF8.GetString(bytes);
                Assert(!text.Contains('\r') && !text.Contains("sk-" + "st-", StringComparison.Ordinal), $"CR or secret prefix in {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines}L > cap {cap}L");
            }
            string[] pyHits = Directory.GetFiles(root, "*.*", SearchOption.AllDirectories)
                .Where(p => p.EndsWith(".py", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".pyc", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".pyo", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            Assert(pyHits.Length == 0, $"Forbidden Python artifacts present: {string.Join(", ", pyHits.Take(5))}");
        });
    }

    private static EmpireCompleteHumanView MakeWaitingView(int frame, int playingEmpire, int round) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 2, Turn = 74, SandboxFrame = frame, IsAlive = true, IsReady = false,
            WorldWidth = 76, WorldHeight = 50, GameId = "sr32-g", LoadId = "sr32-l", BridgeVersion = ArenaRelease.Current,
            MandatoryTurnBlockers = new List<MandatoryBlockerDto> { new() { Category = "ActiveBattle", ReferenceId = "2966", Description = "Manual battle" } }
        },
        Military = new MilitaryCompleteState
        {
            ActiveBattles = new List<BattleCompleteState>
            {
                new()
                {
                    BattleGuid = 2966UL, BattleType = "Normal", BattleState = "ContenderRound", IsFinished = false,
                    AttackerEmpireIndex = 3, DefenderEmpireIndex = 2, EmpirePlayingIndex = playingEmpire, CurrentRound = round,
                    ViewerTurn = new BattleViewerTurnDto
                    {
                        EmpireIndex = 2, BattleState = "ContenderRound", ViewerRole = "Defender", OwnGroupRole = "Defender",
                        OwnContenderVerified = true, RequireManualBattles = true, PlayerControlEnabled = true,
                        ForceAIControl = false, CurrentTurn = 1
                    },
                    Report = new BattleReportDto
                    {
                        Available = true, SimulationBattleState = "ContenderRound", RoundCount = round,
                        Units = new List<BattleReportUnitDto>
                        {
                            new() { EmpireIndex = 2, BattleUnitGuid = 101UL, UnitGuid = 1001UL, TileIndex = 500, IsVisibleToViewer = true, HealthRatio = 1f, BattleUnitState = "Deployed", CanMove = true, ViewerTurn = new() { MovementRatio = 1f } },
                            new() { EmpireIndex = 3, BattleUnitGuid = 201UL, UnitGuid = 2001UL, TileIndex = 502, IsVisibleToViewer = true, HealthRatio = 1f, BattleUnitState = "Deployed" },
                            new() { EmpireIndex = 3, BattleUnitGuid = 202UL, UnitGuid = 2002UL, TileIndex = 509, IsVisibleToViewer = false, HealthRatio = 1f, BattleUnitState = "Deployed" }
                        }
                    }
                }
            }
        }
    };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "docs")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root.");
    }

    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
