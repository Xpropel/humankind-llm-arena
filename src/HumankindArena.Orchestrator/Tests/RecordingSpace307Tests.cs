using Capacity = HumankindArena.Orchestrator.RecordingSpace.Capacity;
using Pause = HumankindArena.Orchestrator.RecordingSpace.Pause;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RecordingSpaceTests(Action<string,Action> run)
    {
        const long unit = RecordingSpace.GiB;
        const long full = 700 * unit;
        static Capacity? NoRead(string _) => throw new Exception("Unexpected disk read.");
        const string folder = "operator-recordings";
        run("R307 storage uses free bytes available to the operator", () =>
        {
            RecordingSpace.Require(new Capacity(25 * unit, full));
            Assert(new Capacity(25 * unit - 1, full).Low &&
                !new Capacity(25 * unit, full).Low && !new Capacity(26 * unit, full).Low,
                "The threshold must be strict and measured in binary bytes.");
        });
        run("R307 storage limits the reserve on small volumes", () =>
        {
            Assert(new Capacity(unit, 10 * unit).Reserve == unit &&
                !new Capacity(unit, 10 * unit).Low && new Capacity(unit - 1, 10 * unit).Low,
                "Smaller volumes need a proportional reserve.");
        });
        run("R307 storage blocks a known shortfall before a handoff", () =>
        {
            foreach (var bytes in new[] { 0L, 1L, 25 * unit - 1 })
            {
                bool caught = false;
                try { RecordingSpace.Require(new Capacity(bytes, full)); }
                catch (InvalidOperationException e) { caught = e.Message.StartsWith("Low recording space.", StringComparison.Ordinal); }
                Assert(caught, "Known low space must not consume a prepared handoff.");
            }
        });
        run("R307 storage unknown values are not zero readings", () =>
        {
            foreach (var reading in new Capacity?[] { null, new(-1, full), new(0, 0), new(9, 8) })
            {
                RecordingSpace.Require(reading);
                Assert(RecordingSpace.AtBoundary(true, true, false, folder, _ => reading) == Pause.None,
                    "An unreadable volume must not manufacture a low-space pause.");
            }
        });
        run("R307 storage pause belongs to the actual recording directory", () =>
        {
            int reads = 0;
            Capacity? Check(string path)
            {
                Assert(path == folder, "The probe must read the match directory.");
                reads++;
                return new Capacity(2 * unit, full);
            }
            Assert(RecordingSpace.AtBoundary(true, true, false, folder, Check) == Pause.Space &&
                reads == 1 && RecordingSpace.PauseReason == "RecordingSpaceLow", "Incorrect pause cause.");
            Assert(RecordingSpace.AtBoundary(true, true, false, folder, _ => new Capacity(full, full)) == Pause.None,
                "A recovered volume should be sampled again.");
        });
        run("R307 storage manual pauses take precedence", () =>
        {
            Assert(RecordingSpace.AtBoundary(true, true, true, folder, NoRead) == Pause.Manual &&
                RecordingSpace.AtBoundary(false, true, true, folder, NoRead) == Pause.Manual &&
                RecordingSpace.AtBoundary(false, false, true, folder, NoRead) == Pause.Manual,
                "A user-initiated pause should retain its own reason.");
        });
        run("R307 storage preserves completed trials and ordinary sessions", () =>
        {
            Assert(RecordingSpace.AtBoundary(true, false, false, folder, NoRead) == Pause.None &&
                RecordingSpace.AtBoundary(true, false, true, folder, NoRead) == Pause.None &&
                RecordingSpace.AtBoundary(false, true, false, folder, NoRead) == Pause.None,
                "The space policy must not consume flags at the end of a prepared trial or alter ordinary sessions.");
        });
        run("R307 storage preserves a committed pause across concurrent cancellation", () =>
        {
            Assert(!ArenaMatchRunner.InterruptedAtExit(true, true, "Paused") &&
                !ArenaMatchRunner.InterruptedAtExit(false, true, "Paused") &&
                ArenaMatchRunner.InterruptedAtExit(true, false, "Paused") &&
                ArenaMatchRunner.InterruptedAtExit(true, true, "Completed") &&
                !ArenaMatchRunner.InterruptedAtExit(false, true, "Completed"),
                "Only a completed prepared pause may suppress the cancellation override.");
        });
        run("R307 storage probes before creating a recording directory", () =>
        {
            var root = Path.GetTempPath();
            var output = Path.Combine(root, "probe-" + Guid.NewGuid().ToString("N"), "runs");
            var capacity = RecordingSpace.Measure(output);
            Assert(capacity is { Valid: true } && !Directory.Exists(Path.GetDirectoryName(output)) &&
                RecordingSpace.Measure("") == null && RecordingSpace.Measure("\0") == null,
                "Capacity probes must remain read-only on an existing local volume.");
        });
    }
}
