using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-22 unifier suite covering SR20r2-P2-1 (canonical ordinal InventorySha256 on ArchivePort
    /// verify-archive and archive-run) and the non-research T356 nuclear civic-flip scenario spec
    /// (verif_T356_nuclear_civic_flip_4turns.json, TimeoutSeconds=38100, AtHandoff repeal+enact).
    /// </summary>
    public static class SR22UnifierPatchTests
    {
        private const int MaxPortLines = 500;
        private const int MaxTestLines = 250;
        private static readonly UTF8Encoding Utf8NoBom =
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR22-UP-1: ArchivePort emits canonical ordinal InventorySha256 on verify-archive and archive-run", () =>
            {
                string root = FindRepoRoot();
                string arch = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ArchivePort.cs"), MaxPortLines);
                Assert(arch.Contains("string InventorySha256 = \"\"", StringComparison.Ordinal) &&
                       arch.Contains("ComputeInventorySha256(", StringComparison.Ordinal) &&
                       arch.Contains("StringComparer.Ordinal", StringComparison.Ordinal) &&
                       arch.Contains("[\"InventorySha256\"] = res.InventorySha256", StringComparison.Ordinal) &&
                       arch.Contains("arch.InventorySha256 == ver.InventorySha256", StringComparison.Ordinal) &&
                       arch.Contains("IsHex64(ver.InventorySha256, upperOnly: true)", StringComparison.Ordinal),
                    "ArchivePort.cs missing canonical ordinal InventorySha256 contract or self-test.");
            });

            run("SR22-UP-2: T356 nuclear civic-flip scenario validates via ScenarioPlan with unique timeout 38100", () =>
            {
                string root = FindRepoRoot();
                string specPath = Path.Combine(root, "docs", "sr22_scenarios", "verif_T356_nuclear_civic_flip_4turns.json");
                Assert(File.Exists(specPath), "Missing docs/sr22_scenarios/verif_T356_nuclear_civic_flip_4turns.json.");
                string raw = ReadClean(specPath, 200);
                JsonObject obj = JsonNode.Parse(raw)!.AsObject();
                Assert(obj["SourceTurn"]!.GetValue<int>() == 356 &&
                       obj["TargetTurn"]!.GetValue<int>() == 356 &&
                       obj["SeatCount"]!.GetValue<int>() == 4 &&
                       obj["TimeoutSeconds"]!.GetValue<int>() == 38100 &&
                       obj["SourceSha256"]!.GetValue<string>() == "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c" &&
                       obj["Players"]!["Turns"]!.GetValue<int>() == 4 &&
                       !obj["Players"]!["ManualBattles"]!.GetValue<bool>(),
                    "Unexpected verif_T356_nuclear_civic_flip_4turns.json metadata.");

                JsonArray handoff = obj["AtHandoff"]!.AsArray();
                Assert(handoff.Count == 2 &&
                       handoff[0]!["Seat"]!.GetValue<int>() == 1 &&
                       handoff[0]!["Tool"]!.GetValue<string>() == "repeal_civic" &&
                       handoff[0]!["Args"]!["civic"]!.GetValue<string>() == "Civics_Army05" &&
                       handoff[1]!["Seat"]!.GetValue<int>() == 1 &&
                       handoff[1]!["Tool"]!.GetValue<string>() == "enact_civic" &&
                       handoff[1]!["Args"]!["civic"]!.GetValue<string>() == "Civics_Army05" &&
                       handoff[1]!["Args"]!["choice"]!.GetValue<string>() == "1",
                    "Unexpected AtHandoff civic-flip sequence.");

                using JsonDocument strictDoc = ScenarioPlan.Read(specPath);
                ScenarioPlan plan = JsonSerializer.Deserialize<ScenarioPlan>(raw, ScenarioPlan.Options)!;
                plan.Validate();
                Assert(plan.AtHandoff.Count == 2 && plan.TimeoutSeconds == 38100,
                    "ScenarioPlan.Validate failed for verif_T356_nuclear_civic_flip_4turns.json.");

                int hits = 0;
                foreach (string f in Directory.GetFiles(Path.Combine(root, "docs"), "*.json", SearchOption.AllDirectories))
                {
                    if (JsonNode.Parse(File.ReadAllText(f, Utf8NoBom)) is JsonObject doc &&
                        doc["TimeoutSeconds"] is JsonValue tv &&
                        tv.TryGetValue<int>(out int timeout) &&
                        timeout == 38100)
                        hits++;
                }
                Assert(hits == 1, $"Expected TimeoutSeconds=38100 to be globally unique, found {hits}.");

                ReadClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR22UnifierPatchTests.cs"), MaxTestLines);
                bool hasPy = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                    .Any(p => !p.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                              (p.EndsWith(".py", StringComparison.OrdinalIgnoreCase) ||
                               p.EndsWith(".pyc", StringComparison.OrdinalIgnoreCase) ||
                               p.EndsWith(".pyo", StringComparison.OrdinalIgnoreCase)));
                Assert(!hasPy, "Expected zero .py/.pyc/.pyo artifacts across repo.");
            });
        }

        private static string ReadClean(string path, int maxLines)
        {
            byte[] raw = File.ReadAllBytes(path);
            Assert(raw.Length < 3 || !(raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "Unexpected BOM: " + path);
            Assert(!raw.Contains((byte)'\r'), "Unexpected CR: " + path);
            string text = Utf8NoBom.GetString(raw);
            Assert(text.Split('\n').Length <= maxLines + 1, "Line cap exceeded: " + path);
            Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), "Secret prefix in: " + path);
            return text;
        }

        private static string FindRepoRoot()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "HumankindLLMArena.sln"))) return d.FullName;
            throw new InvalidOperationException("Repository root not found.");
        }

        private static void Assert(bool ok, string msg)
        {
            if (!ok) throw new InvalidOperationException("SR22UnifierPatchTests FAILED: " + msg);
        }
    }
}
