using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunArchitectureHygieneTests(Action<string, Action> Run)
    {
        Run("96. Architecture Modularity, Manual Single-Source-of-Truth Hygiene & [L2.4] Legend Deduplication", () =>
        {
            string repoRoot = TestProjectRoot;

            // (a) Manuals must remain compact and free of multi-thousand-character single-line walls of text
            string manualsDir = Path.Combine(repoRoot, "manuals");
            Assert(Directory.Exists(manualsDir), "manuals directory must exist.");
            string[] manualFiles = Directory.GetFiles(manualsDir, "*.md");
            Assert(manualFiles.Length == 7, $"Expected 7 manual chapters, found {manualFiles.Length}.");
            foreach (string mf in manualFiles)
            {
                string raw = File.ReadAllText(mf);
                int maxLineLen = File.ReadAllLines(mf).Select(l => l.Length).DefaultIfEmpty(0).Max();
                Assert(maxLineLen <= 900,
                    $"Manual {Path.GetFileName(mf)} contains an oversized single line ({maxLineLen} chars > 900). Break into crisp sub-bullets or tables.");
                if (Path.GetFileName(mf).StartsWith("00_", StringComparison.OrdinalIgnoreCase))
                {
                    Assert(raw.Length <= 16_000,
                        $"[L1] 00_core_rules_charter.md grew too large ({raw.Length} chars > 16000). Keep deep mechanics in Chapters 01-05.");
                }
            }

            // (b) Every C# source file across all 6 projects must remain strictly modular (<= 1,000 lines)
            string srcRoot = Path.Combine(repoRoot, "src");
            var oversizedFiles = Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories)
                .Where(p => !p.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase) &&
                            !p.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase))
                .Select(p => (Path: p, Lines: File.ReadAllLines(p).Length))
                .Where(x => x.Lines > 1000)
                .ToList();
            Assert(oversizedFiles.Count == 0,
                "Modular architecture guard violated — C# file(s) exceed 1,000 lines: " +
                string.Join(", ", oversizedFiles.Select(x => $"{Path.GetFileName(x.Path)}({x.Lines})")));

            // (c) Multi-city [L2.4] must emit the Settlement HUD Legend exactly once rather than repeating boilerplate per city
            var multiCityView = BuildBaseEra1View();
            multiCityView.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 792,
                Name = "Ur",
                Status = "City",
                IsAbleToProduce = true,
                Column = 28,
                Row = 18,
                MainTerritoryIndex = 7,
                AttachedTerritoryIndices = new List<int> { 7, 8 },
                Population = 8,
                PopulationLimit = 8,
                GrowthStock = 50,
                GrowthLimit = 100,
                GrowthNet = 10,
                FoodProduced = 26,
                PopulationConsumption = 16,
                StabilityCurrent = 85,
                StabilityTarget = 85,
                CurrentPublicOrderState = "Settled",
                TargetPublicOrderState = "Settled",
                Yields = new FimsDto { Food = 26, Industry = 22, Money = 12, Science = 18 },
                Workplaces = new()
                {
                    new() { WorkplaceType = "Food", AssignedPopulation = 2, MaxSlots = 2, GainPerPopulation = 6 },
                    new() { WorkplaceType = "Industry", AssignedPopulation = 2, MaxSlots = 2, GainPerPopulation = 6 },
                    new() { WorkplaceType = "Money", AssignedPopulation = 2, MaxSlots = 2, GainPerPopulation = 6 },
                    new() { WorkplaceType = "Science", AssignedPopulation = 2, MaxSlots = 2, GainPerPopulation = 6 }
                }
            });
            var (prompt, _) = TurnPromptAssembler.Assemble(multiCityView, new ManualRepository(manualsDir), matchMaxTurns: 600);
            int legendCount = CountOccurrences(prompt, "- **Settlement HUD Legend**:");
            int capBoilerplateCount = CountOccurrences(prompt, "cap=total Workplace slots;");
            Assert(legendCount == 1 && capBoilerplateCount == 1 && prompt.Contains("Babylon") && prompt.Contains("Ur"),
                $"[L2.4] must emit Settlement HUD Legend and PopCap boilerplate once across multi-city empires (legendCount={legendCount}, capCount={capBoilerplateCount}).");
        });
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0, idx = 0;
        while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += needle.Length;
        }
        return count;
    }
}
