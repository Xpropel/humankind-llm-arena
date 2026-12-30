using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-32 F02 Pt.1 / F19 tests: T1 NewGame pre-AI barrier arming invariants,
/// EnableAllAi=true preservation, lock-ordering/line-cap safety, and FirstPlayableTurnProof emission.
/// </summary>
public static class SR32IlDataflowT1Tests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR32-T1-1: ScenarioPlan accepts NewGame TargetTurn=1 with EnableAllAi=true and rejects T0 or disabled/omitted EnableAllAi", () =>
        {
            static ScenarioPlan MakePlan(int targetTurn, bool? enableAllAi) => new()
            {
                SeatCount = 4,
                SourceTurn = -1,
                TargetTurn = targetTurn,
                TimeoutSeconds = 3600,
                NewGame = new SessionNewGameRequest
                {
                    SlotCount = 4,
                    WorldSize = "Small",
                    GameSpeed = "Blitz",
                    Difficulty = "EmpireDifficulty_Normal",
                    EnableAllAi = enableAllAi
                },
                Players = new ScenarioPlayers { Seats = new[] { 0, 1, 2, 3 }, Turns = 6, ManualBattles = true },
                Require = Enumerable.Range(0, 4).Select(s => new SeatConditions { Seat = s, Alive = true }).ToList()
            };

            MakePlan(1, true).Validate();

            foreach (var bad in new[] { (0, (bool?)true), (1, (bool?)false), (1, (bool?)null) })
            {
                bool threw = false;
                try { MakePlan(bad.Item1, bad.Item2).Validate(); }
                catch (InvalidDataException) { threw = true; }
                Assert(threw, $"Expected InvalidDataException for TargetTurn={bad.Item1}, EnableAllAi={bad.Item2}.");
            }
        });

        run("SR32-T1-2: Pre-arm hooks close the Arm->TurnMain.Begin race window without breaking lock order or caps", () =>
        {
            string root = FindRepoRoot();
            string prep = ReadRepo(root, "src/HumankindLLMBridge/ScenarioPreparation.cs");
            string barrier = ReadRepo(root, "src/HumankindLLMBridge/LlmTurnBarrierController.cs");
            string workers = ReadRepo(root, "src/HumankindLLMBridge/BridgeHttpServer.Workers.cs");
            string models = ReadRepo(root, "src/HumankindArena.Contracts/ActionAndTurnBarrierModels.cs");

            int prepLines = prep.Split('\n').Length - (prep.EndsWith('\n') ? 1 : 0);
            int barrierLines = barrier.Split('\n').Length - (barrier.EndsWith('\n') ? 1 : 0);
            int workersLines = workers.Split('\n').Length - (workers.EndsWith('\n') ? 1 : 0);
            int modelsLines = models.Split('\n').Length - (models.EndsWith('\n') ? 1 : 0);
            Assert(prepLines <= 980 && barrierLines <= 550 && workersLines <= 300 && modelsLines <= 450,
                $"Line cap exceeded: prep={prepLines}, barrier={barrierLines}, workers={workersLines}, models={modelsLines}.");

            int holdIdx = prep.IndexOf("bool held = LlmTurnBarrierController.HoldScenario(spec.SeatCount,current);", StringComparison.Ordinal);
            int finIdx = prep.IndexOf("FinalizePreArmLocked(spec.Id, spec.TargetTurn, held);", StringComparison.Ordinal);
            Assert(holdIdx > 0 && finIdx > holdIdx &&
                   prep.Contains("BeginPreArmLocked(setupId, spec);", StringComparison.Ordinal) &&
                   prep.Contains("spec.SourceTurn >= 0 || spec.TargetTurn > 1", StringComparison.Ordinal) &&
                   prep.Contains("Interlocked.CompareExchange(ref _preArmFirstTurn, current, -1)", StringComparison.Ordinal),
                "ScenarioPreparation must pre-arm before TurnMain.Begin and clear _preArmActive only AFTER HoldScenario returns.");

            Assert(barrier.Contains("ScenarioPreparation.TryInterceptPreArmAiRun(", StringComparison.Ordinal) &&
                   barrier.Contains("ScenarioPreparation.TryInterceptPreArmOrder(empireIndex, true)", StringComparison.Ordinal) &&
                   barrier.Contains("PreArmProof = ScenarioPreparation.GetPreArmProof()", StringComparison.Ordinal) &&
                   workers.Contains("PreArmProof = status.PreArmProof", StringComparison.Ordinal) &&
                   !Regex.IsMatch(barrier, @"lock\s*\(\s*BarrierLock\s*\)\s*\{[^}]*SnapshotSyncHook\.CacheKey") &&
                   !Regex.IsMatch(prep, @"lock\s*\(\s*BarrierLock\s*\)\s*\{[^}]*SnapshotSyncHook\.CacheKey"),
                "Pre-arm hooks and PreArmProof propagation must be wired without nesting CacheKey inside BarrierLock.");
        });

        run("SR32-T1-3: FirstPlayableTurnProofBuilder computes exact per-seat metrics and preserves null when PreArmProof is absent", () =>
        {
            var game = new GameOverviewDto
            {
                GameId = "g-t1", LoadId = "l-t1", Turn = 1, SandboxFrame = 12,
                Spectator = new SpectatorConfigDto { AllAiAutoPlay = true }
            };
            var views = new Dictionary<int, EmpireCompleteHumanView>
            {
                [0] = new()
                {
                    Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 1, IsAlive = true },
                    EraAndCulture = new EraAndCultureState { CurrentEraIndex = 0 },
                    Settlements = new List<SettlementCompleteState>
                    {
                        new() { Status = "City" },
                        new() { Status = "Camp" }
                    },
                    Military = new MilitaryCompleteState
                    {
                        OwnArmies = new List<ArmyCompleteState>
                        {
                            new()
                            {
                                OwnerEmpireIndex = 0,
                                Units = new List<UnitCompleteState>
                                {
                                    new() { MovementRatioExact = 1m },
                                    new() { MovementRatioExact = 0.5m }
                                }
                            }
                        }
                    },
                    Technology = new TechnologyCompleteState
                    {
                        AllTechnologies = new List<TechnologyNodeDto>
                        {
                            new() { DefinitionName = "T_Done", State = "Completed" },
                            new() { DefinitionName = "T_Locked", State = "Locked" }
                        },
                        Queue = new List<QueuedTechnologyDto> { new() { DefinitionName = "T_Q" } }
                    }
                },
                [1] = new()
                {
                    Meta = new TurnMetaAndVictoryState { EmpireIndex = 1, Turn = 1, IsAlive = true },
                    EraAndCulture = new EraAndCultureState { CurrentEraIndex = 0 },
                    Military = new MilitaryCompleteState
                    {
                        OwnArmies = new List<ArmyCompleteState>
                        {
                            new()
                            {
                                OwnerEmpireIndex = 1,
                                Units = new List<UnitCompleteState>
                                {
                                    new() { MovementRatioExact = null, MovementRatio = 0.25f }
                                }
                            }
                        }
                    }
                }
            };

            var authority = new TurnBarrierStatusDto
            {
                PreArmProof = new PreArmTurnBarrierProofDto
                {
                    PreparationId = "prep1234",
                    TargetTurn = 1,
                    FirstObservedSandboxTurn = 1,
                    PreArmedBeforeTurn1 = true,
                    EnableAllAiPreserved = true,
                    HoldTransitionSucceeded = true,
                    Seats = new List<PreArmSeatProofDto>
                    {
                        new()
                        {
                            Seat = 0,
                            PreArmSuppressedAiBrainRunCount = 3,
                            PreArmBlockedOrderEmpireReadyCount = 1,
                            PreArmUnsuppressedAiBrainRunCount = 0,
                            PreArmDispatchedNativeOrderCount = 0
                        }
                    }
                }
            };

            var built = FirstPlayableTurnProofBuilder.Build(game, authority, views, new[] { 0, 1 }, "prep1234");
            Assert(built.PreArmedBeforeTurn1 && built.EnableAllAiPreserved && built.FirstObservedSandboxTurn == 1 && built.Seats.Count == 2,
                "Proof header mismatch.");
            var s0 = built.Seats[0];
            var s1 = built.Seats[1];
            Assert(s0.Seat == 0 && s0.Turn == 1 && s0.EraIndex == 0 && s0.SettlementCount == 1 && s0.OutpostCount == 1 &&
                   s0.ArmyCount == 1 && s0.PriorMovedUnitsCount == 1 && s0.PickedTechCount == 2 &&
                   s0.NativeAiOrdersOnControlledSeats == 0 && s0.PreArmSuppressedAiBrainRunCount == 3 &&
                   s0.PreArmBlockedOrderEmpireReadyCount == 1 && s0.PreArmUnsuppressedAiBrainRunCount == 0,
                "Seat 0 FirstPlayableTurnProof mismatch.");
            Assert(s1.Seat == 1 && s1.PriorMovedUnitsCount == 1 && s1.NativeAiOrdersOnControlledSeats == null &&
                   s1.PreArmSuppressedAiBrainRunCount == null,
                "Seat 1 must compute fallback MovementRatio and leave absent pre-arm counters null.");
        });

        run("SR32-T1-4: RecordPlayerOpening emits FirstPlayableTurnProof additively in turn_0001.json", () =>
        {
            string tmp = Path.Combine(Path.GetTempPath(), "sr32-t1-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                var cfg = new ArenaMatchConfig
                {
                    RunName = "sr32_t1", RunsOutputDirectory = tmp, EmpireCount = 2,
                    MaxTurns = 6, PlayerSeats = new[] { 0, 1 }, RequireModelDecisions = true
                };
                var rec = new MatchTelemetryRecorder(cfg, "sr32_t1");
                var ov = new GameOverviewDto
                {
                    GameId = "g-t1", LoadId = "l-t1", Turn = 1, SandboxFrame = 10,
                    NumberOfMajorEmpires = 2, WorldWidth = 40, WorldHeight = 20,
                    Spectator = new SpectatorConfigDto { AllAiAutoPlay = true },
                    MajorEmpires = new List<EmpireSummaryDto>
                    {
                        new() { EmpireIndex = 0, IsAlive = true },
                        new() { EmpireIndex = 1, IsAlive = true }
                    }
                };
                rec.UpdateGameMetadata(ov);
                var views = new Dictionary<int, EmpireCompleteHumanView>
                {
                    [0] = new() { Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 1, IsAlive = true }, EraAndCulture = new EraAndCultureState { CurrentEraIndex = 0 } },
                    [1] = new() { Meta = new TurnMetaAndVictoryState { EmpireIndex = 1, Turn = 1, IsAlive = true }, EraAndCulture = new EraAndCultureState { CurrentEraIndex = 0 } }
                };
                var auth = new TurnBarrierStatusDto
                {
                    GameId = "g-t1", LoadId = "l-t1", Turn = 1, SandboxFrame = 11, BarrierEnabled = true,
                    Config = new TurnBarrierConfigDto
                    {
                        Enabled = true, HoldTurnUntilLlmReady = true, SuppressNativeAiBrainOnLlmEmpires = true,
                        LlmControlledEmpireIndices = new List<int> { 0, 1 }
                    },
                    PreArmProof = new PreArmTurnBarrierProofDto
                    {
                        PreparationId = "p-t1", TargetTurn = 1, FirstObservedSandboxTurn = 1,
                        PreArmedBeforeTurn1 = true, EnableAllAiPreserved = true, HoldTransitionSucceeded = true,
                        Seats = new List<PreArmSeatProofDto>
                        {
                            new() { Seat = 0, PreArmSuppressedAiBrainRunCount = 1 },
                            new() { Seat = 1, PreArmSuppressedAiBrainRunCount = 2 }
                        }
                    },
                    Empires = new List<TurnBarrierEmpireStateDto>
                    {
                        new() { EmpireIndex = 0, IsAlive = true, IsLlmControlled = true },
                        new() { EmpireIndex = 1, IsAlive = true, IsLlmControlled = true }
                    }
                };
                rec.RecordPlayerOpening(ov, views, auth, cfg, "p-t1");
                using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(rec.RunDirectory, "operator_control", "turn_0001.json")));
                var root = doc.RootElement;
                Assert(root.GetProperty("Mode").GetString() == "IndependentPlayerOpening" &&
                       root.GetProperty("FirstPlayableTurnProof").GetProperty("PreArmedBeforeTurn1").GetBoolean() &&
                       root.GetProperty("FirstPlayableTurnProof").GetProperty("Seats").GetArrayLength() == 2 &&
                       root.GetProperty("FirstPlayableTurnProof").GetProperty("Seats")[1].GetProperty("PreArmSuppressedAiBrainRunCount").GetInt64() == 2,
                    "turn_0001.json must preserve Mode and emit additive FirstPlayableTurnProof.");
            }
            finally
            {
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            }
        });
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "src", "HumankindLLMBridge")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repo root.");
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

    private static void Assert(bool ok, string msg)
    {
        if (!ok) throw new InvalidOperationException(msg);
    }
}
