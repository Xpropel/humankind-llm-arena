using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void ResumeControllerSelectionTests(Action<string, Action> run)
    {
        static ArenaMatchConfig Policy(int limit = 4, int[]? seats = null) => new()
        {
            EmpireCount = limit, PlayerSeats = seats, DefaultModelProfile = new() {Model = "fixture"}
        };
        static GameOverviewDto Frame(params int[] dead) => new()
        {
            GameId = "fixture", LoadId = "same", PluginVersion = ArenaRelease.Current,
            NumberOfMajorEmpires = 4, IsInGame = true, Turn = 9, SandboxFrame = 30,
            WorldWidth = 8, WorldHeight = 8, WorldSeed = 12,
            MajorEmpires = Enumerable.Range(0, 4).Select(i => new EmpireSummaryDto
                {EmpireIndex = i, IsAlive = !dead.Contains(i)}).ToList()
        };
        static void Check(ArenaMatchConfig prior, ArenaMatchConfig next, GameOverviewDto current, bool accepted,
            GameOverviewDto? opening = null, Action<JsonObject>? mutate = null)
        {
            var temp = Directory.CreateTempSubdirectory("resume-owners-");
            try
            {
                prior.RunsOutputDirectory = temp.FullName;
                var recorder = new MatchTelemetryRecorder(prior);
                recorder.UpdateGameMetadata(opening ?? Frame());
                var file = Path.Combine(recorder.RunDirectory, "match_manifest.json");
                if (mutate != null)
                {
                    var root = JsonNode.Parse(File.ReadAllBytes(file))!.AsObject();
                    mutate(root);
                    File.WriteAllText(file, root.ToJsonString());
                }
                byte[] original = File.ReadAllBytes(file);
                bool allowed = true;
                try { MatchTelemetryRecorder.ValidateResume(recorder.RunDirectory, current, next); }
                catch (InvalidDataException) { allowed = false; }
                Assert(allowed == accepted && File.ReadAllBytes(file).SequenceEqual(original),
                    "Resume changed controller identity or wrote during preflight.");
            }
            finally { temp.Delete(true); }
        }
        run("R291 survival implicit selection cannot add a native survivor", () =>
            Check(Policy(seats:[0,2]), Policy(), Frame(1), false));
        run("R291 survival fixed selection cannot drop a surviving controller", () =>
            Check(Policy(), Policy(seats:[0,2]), Frame(1), false));
        run("R291 survival changing a limited player count cannot shift control", () =>
        {
            Check(Policy(2), Policy(3), Frame(), false);
            Check(Policy(3), Policy(2), Frame(3), false);
            Check(Policy(2), Policy(3), Frame(2,3), false);
        });
        run("R291 survival equivalent full policies and reordered fixed players survive a loss", () =>
        {
            Check(Policy(), Policy(seats:[3,2,1,0]), Frame(3), true);
            Check(Policy(seats:[0,1,2,3]), Policy(5), Frame(2,3), true);
            Check(Policy(2,[0,2]), Policy(4,[2,0]), Frame(2), true);
            Check(Policy(4), Policy(6), Frame(0,1,2), true);
        });
        run("R291 survival partial and fixed policies cannot substitute even if the living selection happens to match", () =>
        {
            Check(Policy(2), Policy(seats:[0,1]), Frame(), false);
            Check(Policy(seats:[0,1]), Policy(2), Frame(), false);
        });
        run("R291 survival an unchanged limit cannot replace an eliminated player", () =>
        {
            Check(Policy(2), Policy(2), Frame(1), false);
            Check(Policy(2), Policy(2), Frame(0,2), false, Frame(0));
            Check(Policy(2), Policy(2), Frame(1,2,3), true);
        });
        run("R291 survival a count selection first attached after a loss keeps its actual IDs", () =>
        {
            Check(Policy(2), Policy(2), Frame(0), true, Frame(0), root =>
            {
                var pin = root["InitialLimitedControllers"]?.AsArray();
                Assert(pin?.Count == 2 && pin[0]!.GetValue<int>() == 1 && pin[1]!.GetValue<int>() == 2 &&
                    root["RedactedConfig"]!["PlayerSeats"] == null, "Did not preserve the original limited selection.");
            });
            Check(Policy(2), Policy(2), Frame(0,1,3), true, Frame(0));
        });
        run("R291 survival a legacy limited selection cannot prove a promoted ID", () =>
        {
            static void Legacy(JsonObject root) => root.Remove("InitialLimitedControllers");
            Check(Policy(2), Policy(2), Frame(0), false, Frame(0), Legacy);
            Check(Policy(2), Policy(2), Frame(3), true, mutate:Legacy);
        });
        run("R291 survival duplicate and out-of-range IDs or missing selection evidence fail closed", () =>
        {
            Check(Policy(), Policy(seats:[0,1,2,2]), Frame(), false);
            Check(Policy(seats:[0,1,4]), Policy(seats:[0,1,4]), Frame(), false);
            Check(Policy(), Policy(), Frame(), false, mutate:root => root.Remove("RedactedConfig"));
            Check(Policy(3), Policy(3), Frame(1,2,3), false,
                mutate:root => root["InitialLimitedControllers"] = new JsonArray(0,2,2));
            Check(Policy(3), Policy(3), Frame(1,2,3), false,
                mutate:root => root["InitialLimitedControllers"] = new JsonArray(0,2,5));
            var duplicate = Frame();
            duplicate.MajorEmpires[3].EmpireIndex = 1;
            Check(Policy(2), Policy(2), duplicate, false);
            Check(Policy(), Policy(), duplicate, false);
        });
        run("R291 survival controller comparison retains model and match binding", () =>
        {
            var model = Policy();
            model.EmpireModelOverrides[2] = new() {Model = "other"};
            Check(Policy(), model, Frame(3), false);
            var other = Frame(); other.LoadId = "copy"; Check(Policy(), Policy(), other, false);
            other = Frame(); other.GameId = "other"; Check(Policy(), Policy(), other, false);
            other = Frame(); other.Turn = 11; Check(Policy(), Policy(), other, false);
            other = Frame(); other.Turn = 10; Check(Policy(), Policy(), other, true);
        });
    }
}
