using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunHeldRosterTests(Action<string, Action> run)
    {
        const string label = "R314 held roster ";
        const int frame = 27;
        static (GameOverviewDto Game, TurnBarrierStatusDto Barrier) Sample(int count, params int[] dead)
        {
            var g = new GameOverviewDto
            {
                IsInGame = true, GameId = "fixture", LoadId = "load", Turn = 8, SandboxFrame = frame,
                NumberOfMajorEmpires = count
            };
            var b = new TurnBarrierStatusDto
            {
                GameId = g.GameId, LoadId = g.LoadId, Turn = g.Turn, SandboxFrame = frame,
                BarrierEnabled = true, SnapshotReadable = true, ManualBattleWait = new() { HookBound = true, Enabled = true },
                Config = new()
                {
                    Enabled = true, HoldTurnUntilLlmReady = true, SuppressNativeAiBrainOnLlmEmpires = true,
                    EnableTacticalBattles = true, RequireManualBattles = true
                }
            };
            for (int i = 0; i < count; ++i)
            {
                bool living = !dead.Contains(i);
                g.MajorEmpires.Add(new() { EmpireIndex = i, IsAlive = living, IsReady = living ? false : null });
                b.Config.LlmControlledEmpireIndices.Add(i);
                b.Empires.Add(new() { EmpireIndex = i, IsAlive = living, IsLlmControlled = true,
                    IsEngineReady = living ? false : null });
            }
            return (g, b);
        }

        run(label + "all registered seats and both size limits", () =>
        {
            foreach (int count in new[] { 2, 4, 10 })
            {
                var (g, b) = Sample(count);
                int[] all = Enumerable.Range(0, count).ToArray();
                Assert(HeldRoster.Eligible(g, b, count, 0, frame, null) &&
                    HeldRoster.Eligible(g, b, count, count - 1, frame, all), "A complete held register was rejected.");
            }
            var (extra, tooMany) = Sample(11);
            Assert(!HeldRoster.Eligible(extra, tooMany, 11, 0, frame, null), "Unsupported register size.");
        });

        run(label + "full reentry register preserves sparse living IDs and input order", () =>
        {
            var (g, b) = Sample(4, 0, 2);
            g.MajorEmpires[0].IsReady = true;
            b.Empires[0].IsEngineReady = true;
            g.MajorEmpires.Reverse();
            b.Config.LlmControlledEmpireIndices.Reverse();
            Assert(HeldRoster.Eligible(g, b, 4, 3, frame, null) &&
                HeldRoster.Eligible(g, b, 4, 1, frame, [1, 3]), "Eliminated controllers cannot replace living players.");
            Assert(g.MajorEmpires[0].EmpireIndex == 3 && b.Empires[0].EmpireIndex == 0 &&
                b.Config.LlmControlledEmpireIndices[0] == 3, "Validation reordered its inputs.");
            Assert(!HeldRoster.Eligible(g, b, 4, 0, frame, null) &&
                !HeldRoster.Eligible(g, b, 4, 2, frame, [1, 3]), "An eliminated seat cannot receive a new input.");
        });

        run(label + "identity and survivor count are independent of unfinished sessions", () =>
        {
            var (g, b) = Sample(4, 0, 1, 3);
            Assert(!HeldRoster.Eligible(g, b, 4, 2, frame, null) &&
                !HeldRoster.Eligible(g, b, 4, 2, frame, [2]), "The sole survivor was admitted.");
            var (none, register) = Sample(2, 0, 1);
            Assert(!HeldRoster.Eligible(none, register, 2, 0, frame, null), "No active player exists.");
        });

        run(label + "the original living set cannot be replaced during restoration", () =>
        {
            var (g, b) = Sample(4, 1);
            Assert(HeldRoster.Eligible(g, b, 4, 0, frame, null), "The initial capture must qualify.");
            foreach (int[] wrong in new int[][] { [], [0, 2], [0, 2, 3, 1], [0, 0, 3], [0, 3, 2], [0, 1, 3] })
                Assert(!HeldRoster.Eligible(g, b, 4, 0, frame, wrong), "Missing, duplicated or replaced living ID.");
            g.MajorEmpires[1].IsAlive = b.Empires[1].IsAlive = true;
            g.MajorEmpires[1].IsReady = b.Empires[1].IsEngineReady = false;
            Assert(!HeldRoster.Eligible(g, b, 4, 0, frame, [0, 2, 3]), "A revived seat changed the register.");
            g.MajorEmpires[2].IsAlive = b.Empires[2].IsAlive = false;
            Assert(HeldRoster.Eligible(g, b, 4, 0, frame, null) &&
                !HeldRoster.Eligible(g, b, 4, 0, frame, [0, 2, 3]), "Equal counts concealed an identity change.");
        });

        run(label + "the approval names exactly one frame and seat", () =>
        {
            var (g, b) = Sample(4, 1);
            Assert(!HeldRoster.Eligible(g, b, 4, -1, frame, null) &&
                !HeldRoster.Eligible(g, b, 4, 4, frame, null) &&
                !HeldRoster.Eligible(g, b, 3, 0, frame, null) &&
                !HeldRoster.Eligible(g, b, 4, 0, frame + 1, null), "The approval does not match the register.");
            g.SandboxFrame = b.SandboxFrame = frame + 1;
            Assert(!HeldRoster.Eligible(g, b, 4, 0, frame, [0, 2, 3]), "Both clocks advanced past the authorized frame.");
        });

        static void Reject(params Action<GameOverviewDto, TurnBarrierStatusDto>[] changes)
        {
            foreach (var edit in changes)
            {
                var (g, b) = Sample(4, 1);
                edit(g, b);
                Assert(!HeldRoster.Eligible(g, b, 4, 2, frame, null) &&
                    !HeldRoster.Eligible(g, b, 4, 2, frame, [0, 2, 3]), "A conflicting player register was accepted.");
            }
        }

        run(label + "missing duplicate or displaced identities", () => Reject(
            (g, _) => g.MajorEmpires = null!, (g, _) => g.MajorEmpires[1] = null!,
            (g, _) => g.MajorEmpires.RemoveAt(1), (g, _) => g.MajorEmpires[1].EmpireIndex = 0,
            (g, _) => g.MajorEmpires[1].EmpireIndex = -1, (_, b) => b.Empires = null!,
            (_, b) => b.Empires[1] = null!, (_, b) => b.Empires.RemoveAt(1),
            (_, b) => b.Empires[1].EmpireIndex = 0, (_, b) => b.Empires[1].EmpireIndex = 4,
            (_, b) => b.Config.LlmControlledEmpireIndices = null!,
            (_, b) => b.Config.LlmControlledEmpireIndices.RemoveAt(1),
            (_, b) => b.Config.LlmControlledEmpireIndices[1] = 0,
            (_, b) => b.Config.LlmControlledEmpireIndices[1] = 4));

        run(label + "both readings must agree about control and life", () => Reject(
            (g, _) => g.MajorEmpires[3].IsAlive = false, (_, b) => b.Empires[0].IsAlive = false,
            (_, b) => b.Empires[1].IsLlmControlled = false, (_, b) => b.Empires[2].IsLlmControlled = false,
            (g, _) => g.MajorEmpires[0].IsReady = null, (g, _) => g.MajorEmpires[3].IsReady = true,
            (_, b) => b.Empires[0].IsEngineReady = null, (_, b) => b.Empires[3].IsEngineReady = true,
            (_, b) => b.Empires[2].HasSubmittedEndTurnForCurrentTurn = true,
            (_, b) => b.Empires[1].HasSubmittedEndTurnForCurrentTurn = true));

        run(label + "no crossed session or incomplete capture", () => Reject(
            (g, _) => g.IsInGame = false, (g, _) => g.NumberOfMajorEmpires = null,
            (g, _) => g.GameId = "", (_, b) => b.LoadId = "another",
            (g, _) => g.Turn = null, (_, b) => b.Turn++, (g, _) => g.SandboxFrame--,
            (_, b) => b.SandboxFrame++, (_, b) => b.SandboxFrame = null,
            (_, b) => b.SnapshotReadable = null, (_, b) => b.SnapshotReadable = false,
            (_, b) => b.SnapshotUnavailableReason = "Unavailable"));

        run(label + "the existing manual control policy must still hold", () => Reject(
            (_, b) => b.Config = null!, (_, b) => b.BarrierEnabled = false,
            (_, b) => b.Config.Enabled = false, (_, b) => b.AllLlmEmpiresReady = true,
            (_, b) => b.Config.HoldTurnUntilLlmReady = false, (_, b) => b.Config.SuppressNativeAiBrainOnLlmEmpires = false,
            (_, b) => b.Config.EnableTacticalBattles = false, (_, b) => b.Config.RequireManualBattles = false,
            (_, b) => b.Config.AutoDelegateActiveBattlesOnEndTurn = true,
            (_, b) => b.ManualBattleWait = null!, (_, b) => b.ManualBattleWait.HookBound = false,
            (_, b) => b.ManualBattleWait.Enabled = false));
    }
}
