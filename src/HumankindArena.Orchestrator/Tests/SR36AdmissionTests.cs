using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal static class SR36AdmissionTests
{
    private const string Preparation = "11112222333344445555666677778888";

    internal static void Register(Action<string,Action> run)
    {
        void Test(string label, Func<bool> verify) => run("SR36 admission " + label, () =>
        {
            if (!verify()) throw new InvalidOperationException(label);
        });

        var game = new GameOverviewDto { Turn = 1, Spectator = new SpectatorConfigDto { AllAiAutoPlay = true } };
        var army = new ArmyCompleteState { OwnerEmpireIndex = 0 };
        var player = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 1 },
            Military = new MilitaryCompleteState { OwnArmies = [army] }
        };
        var views = new Dictionary<int,EmpireCompleteHumanView> { [0] = player };
        var preArm = NativeProof([0]);
        var barrier = new TurnBarrierStatusDto { PreArmProof = preArm };
        FirstPlayableTurnProofDto Receipt(string id = Preparation) => FirstPlayableTurnProofBuilder.Build(game,barrier,views,[0],id);
        int? Moved(params UnitCompleteState[] units)
        {
            army.Units = units.ToList();
            return Receipt().Seats.Single().PriorMovedUnitsCount;
        }
        UnitCompleteState full = new() { MovementRatioExact = 1m, MovementRatio = 1f };
        Test("09 native preparation retained on conflict", () =>
        {
            var built = Receipt("another");
            return built.PreparationId == Preparation && !built.PreArmedBeforeTurn1;
        });
        Test("09 no arm means no target or receipt", () =>
        {
            var built = FirstPlayableTurnProofBuilder.Build(game,null,views,[0],Preparation);
            return built.TargetTurn == null && built.FirstObservedSandboxTurn == null && !built.EnableAllAiPreserved &&
                   !built.PreArmedBeforeTurn1 && built.PreparationId.Length == 0;
        });
        Test("10 absent seat cannot borrow the game clock", () =>
        {
            var absent = FirstPlayableTurnProofBuilder.Build(game,barrier,views,[1],Preparation).Seats.Single();
            return absent.Turn == null && absent.PriorMovedUnitsCount == null;
        });
        Test("11 explicitly full units", () => Moved(full,new UnitCompleteState { MovementRatio = 1f }) == 0);
        Test("11 partial legacy movement", () => Moved(new UnitCompleteState { MovementRatio = 0.99999f }) == 1);
        Test("11 missing ratio", () => Moved(new UnitCompleteState()) == null);
        Test("11 partial unit coverage", () => Moved(full,new UnitCompleteState()) == null);
        Test("11 empty unit list", () => Moved() == null);
        Test("11 NaN measurement", () => Moved(new UnitCompleteState { MovementRatio = float.NaN }) == null);
        Test("11 contradictory readings", () => Moved(new UnitCompleteState { MovementRatioExact = 1m, MovementRatio = 0f }) == null);
        Test("11 empty army list", () =>
        {
            var view = new EmpireCompleteHumanView { Meta = player.Meta, Military = new MilitaryCompleteState { OwnArmies = [] } };
            var roster = new Dictionary<int,EmpireCompleteHumanView> { [0] = view };
            return FirstPlayableTurnProofBuilder.Build(game,barrier,roster,[0],Preparation).Seats.Single().PriorMovedUnitsCount == null;
        });
        Test("11 missing AI counters survive wire round trip", () =>
        {
            var missing = JsonSerializer.Deserialize<PreArmSeatProofDto>("{}")!;
            var arm = NativeProof([0]);
            arm.Seats = [missing];
            var status = new TurnBarrierStatusDto { PreArmProof = arm };
            var row = FirstPlayableTurnProofBuilder.Build(game,status,views,[0],Preparation).Seats.Single();
            return row.PreArmUnsuppressedAiBrainRunCount == null && row.NativeAiOrdersOnControlledSeats == null;
        });
        Test("11 ambiguous pre-arm rows cannot supply counters", () =>
        {
            var status = new TurnBarrierStatusDto { PreArmProof = NativeProof([0,0]) };
            var row = FirstPlayableTurnProofBuilder.Build(game,status,views,[0],Preparation).Seats.Single();
            return row.PreArmUnsuppressedAiBrainRunCount == null && row.NativeAiOrdersOnControlledSeats == null;
        });
    }

    private static PreArmTurnBarrierProofDto NativeProof(int[] seats) => new()
    {
        PreparationId = Preparation, TargetTurn = 1, FirstObservedSandboxTurn = 1,
        PreArmedBeforeTurn1 = true, HoldTransitionSucceeded = true, EnableAllAiPreserved = true,
        Seats = seats.Select(i => new PreArmSeatProofDto
        {
            Seat = i, PreArmDispatchedNativeOrderCount = 0, PreArmUnsuppressedAiBrainRunCount = 0
        }).ToList()
    };

    internal static void WriteRun(string root, string resumedLoad)
    {
        void Write(string name, object value) => File.WriteAllText(Path.Combine(root,name),JsonSerializer.Serialize(value));
        const string run = "sr35_t1", game = "g35", load = "l35";
        int[] players = [0,1];
        var build = new
        {
            Game = new { Bridge = new string('a',32), Contracts = new string('b',32), Simulation = new string('c',32) },
            Contracts = new string('b',32), Host = new string('d',32), Client = new string('e',32),
            ManualsSha256 = new string('f',64)
        };
        Write("match_manifest.json",new
        {
            RunId = run, Status = "Completed", ConfirmedGameEnd = true, GameId = game, LastLoadId = load, Build = build,
            FirstRecordedTurn = 1, LastRecordedTurn = 75, NumberOfMajorEmpires = 2,
            RedactedConfig = new { PlayerSeats = players, DefaultModelProfile = new { Model = "deepseek-v4.1-flash-1214" } }
        });
        Write("scenario_reference.json",new
        {
            Id = Preparation, GameId = game, LoadId = load, Turn = 1, SandboxFrame = 10, Players = players,
            Verified = true, Build = build, FingerprintVersion = 14
        });
        Directory.CreateDirectory(Path.Combine(root,"operator_control"));
        var views = players.ToDictionary(i => i, i => new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState { EmpireIndex = i, Turn = 1 },
            Military = new MilitaryCompleteState
            {
                OwnArmies = [new ArmyCompleteState { OwnerEmpireIndex = i, Units = [new UnitCompleteState { MovementRatioExact = 1m }] }]
            }
        });
        var control = new TurnBarrierStatusDto { PreArmProof = NativeProof(players) };
        var start = new GameOverviewDto { Turn = 1, Spectator = new SpectatorConfigDto { AllAiAutoPlay = true } };
        Write("operator_control/turn_0001.json",new
        {
            Schema = 1, Mode = "IndependentPlayerOpening", PreparationId = Preparation, RunId = run,
            GameId = game, LoadId = load, Turn = 1, SandboxFrame = 10, BarrierFrame = 11, BarrierEnabled = true,
            NumberOfMajorEmpires = 2, Modules = build.Game, MetricOpening = new { Turn = 1, Frame = 10 }, RequireModelDecisions = true,
            Config = new { Enabled = true, LlmControlledEmpireIndices = players, HoldTurnUntilLlmReady = true, SuppressNativeAiBrainOnLlmEmpires = true },
            ArchiveSeatSha256 = PlayerControlAudit.HashViews(views),
            Control = players.Select(i => new { EmpireIndex = i, IsAlive = true, IsLlmControlled = true }),
            FirstPlayableTurnProof = FirstPlayableTurnProofBuilder.Build(start,control,views,players,Preparation)
        });
        Write("trial_continuations.jsonl",new
        {
            Turn = 5, OriginalOpeningFrame = 100, ResumeFrame = 102, GameId = game, LoadId = resumedLoad,
            Build = build, Time = "2026-01-01T00:00:01Z", Waves = 1, Pending = players, TacticalPending = Array.Empty<int>(),
            DraftPending = Array.Empty<int>(), ClosingPending = Array.Empty<int>(), ReviewPending = Array.Empty<int>(),
            TacticalContinuationSeats = Array.Empty<int>()
        });
    }
}
