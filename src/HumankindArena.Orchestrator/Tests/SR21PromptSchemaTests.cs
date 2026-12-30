using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-21 tests covering:
/// - 3 preflight-compliant scenario manifests in docs/sr21_scenarios/ targeting golden-save DTO triggers
///   (T147 Merchant 5-turn Stock 1->5, T253 mercenaries, T356 nuclear silos + war), strictly validated
///   with ScenarioPlan.Options (UnmappedMemberHandling.Disallow) and unique TimeoutSeconds &gt; 36300.
/// - SF-19: MilitaryAndDiplomacyPromptSection unclips omitted foreign army targetIds under HighCapacity1M70
///   while preserving the legacy Take(5) cap under Legacy80K.
/// - #490 L714: MilitaryAndDiplomacyPromptSection forwards IsHighCapacity to FormatMinorPatronageCompactTag.
/// - Hygiene / EOL / no-BOM / strict purity checks across all SR-21 files plus fixed SR18PromptSchemaTests.cs.
/// </summary>
public static class SR21PromptSchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR21-1: docs/sr21_scenarios plans pass strict ScenarioPlan validation with unique TimeoutSeconds > 36300 and zero secrets/1017", () =>
        {
            string root = FindRepoRoot();
            string sr21Dir = Path.Combine(root, "docs/sr21_scenarios");
            var expected = new (string FileName, int Turn, int PlayTurns, int Timeout, string RefPath)[]
            {
                ("cov_T147_merchant_5turns.json", 147, 5, 36600, "docs/sr09_scenarios/main_T147_war_recovery_4turns.json"),
                ("cov_T253_mercenaries_3turns.json", 253, 3, 36900, "docs/sr04_scenarios/main_T253_manual.json"),
                ("cov_T356_nuclear_silos_war_3turns.json", 356, 3, 37200, "docs/sr12_scenarios/cov_branch_T356_diplomacy_war_3turns.json")
            };

            string secretPrefix = "sk-" + "st-";
            var sr21Timeouts = new HashSet<int>();
            foreach (var (fileName, turn, playTurns, timeout, refPath) in expected)
            {
                string full = Path.Combine(sr21Dir, fileName);
                Assert(File.Exists(full), $"Missing scenario file {fileName}.");
                string raw = File.ReadAllText(full, Encoding.UTF8);
                Assert(!raw.Contains(secretPrefix, StringComparison.Ordinal), $"{fileName} must not contain secrets.");
                Assert(!raw.Contains("1017", StringComparison.Ordinal), $"{fileName} must not reference 1017.");

                var plan = JsonSerializer.Deserialize<ScenarioPlan>(raw, ScenarioPlan.Options)!;
                plan.Validate();
                var refPlan = JsonSerializer.Deserialize<ScenarioPlan>(File.ReadAllText(Path.Combine(root, refPath), Encoding.UTF8), ScenarioPlan.Options)!;

                Assert(plan.SourceTurn == turn && plan.TargetTurn == turn &&
                       plan.Players != null && plan.Players.Turns == playTurns && plan.Players.ManualBattles &&
                       plan.TimeoutSeconds == timeout && timeout > 36300 &&
                       plan.SourceSha256 == refPlan.SourceSha256 &&
                       plan.SourceFile == refPlan.SourceFile &&
                       sr21Timeouts.Add(timeout),
                    $"Unexpected plan metadata in {fileName}.");
            }

            // Ensure TimeoutSeconds values are globally unique against all earlier docs/sr*_scenarios/*.json plans.
            var priorTimeouts = new HashSet<int>();
            foreach (string dir in Directory.GetDirectories(Path.Combine(root, "docs"), "sr*_scenarios"))
            {
                if (Path.GetFileName(dir).Equals("sr21_scenarios", StringComparison.OrdinalIgnoreCase))
                    continue;
                foreach (string file in Directory.GetFiles(dir, "*.json"))
                {
                    var p = JsonSerializer.Deserialize<ScenarioPlan>(File.ReadAllText(file, Encoding.UTF8), ScenarioPlan.Options);
                    if (p != null)
                        priorTimeouts.Add(p.TimeoutSeconds);
                }
            }
            Assert(!sr21Timeouts.Overlaps(priorTimeouts),
                "SR-21 scenario TimeoutSeconds must not collide with any earlier docs/sr*_scenarios plan.");
        });

        run("SR21-2 (SF-19): MilitaryAndDiplomacyPromptSection unclips omitted foreign army IDs under HighCapacity1M70 vs Legacy80K", () =>
        {
            var view = BuildBaseView();
            for (int i = 0; i < 56; i++)
            {
                view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = (ulong)(1001 + i),
                    OwnerEmpireIndex = 1,
                    Column = i % 20,
                    Row = i / 20,
                    TerritoryIndex = 1,
                    CombatStrengthExact = 100m,
                    HealthRatio = 1.0f,
                    UnitsTotalCount = 1
                });
            }

            var manuals = new ManualRepository();
            string hiPrompt = TurnPromptAssembler.AssembleWithReport(view, manuals, PromptBudgetPolicy.HighCapacity1M70).PromptMarkdown;
            string loPrompt = TurnPromptAssembler.AssembleWithReport(view, manuals, PromptBudgetPolicy.Legacy80K).PromptMarkdown;

            int hiOmittedCount = CountOmittedForeignTargetIds(hiPrompt);
            int loOmittedCount = CountOmittedForeignTargetIds(loPrompt);
            Assert(hiOmittedCount == 8,
                $"HighCapacity1M70 (48 shown of 56) must list all 8 omitted foreign targetIds, got {hiOmittedCount}.");
            Assert(loOmittedCount == 5,
                $"Legacy80K (12 shown of 56) must retain Take(5) omitted foreign targetIds, got {loOmittedCount}.");
        });

        run("SR21-3 (#490): MilitaryAndDiplomacyPromptSection forwards IsHighCapacity to FormatMinorPatronageCompactTag", () =>
        {
            var view = BuildBaseView();
            var failures = new List<string>();
            for (int i = 0; i < 9; i++)
                failures.Add($"Treaty{i}=Blocked{i}");
            view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 10,
                Name = "MinorTest",
                Status = "Neutral",
                IsPeaceful = true,
                CurrentPermission = "Open",
                MyPatronageStockExact = 10m,
                TerritoryIndices = new List<int> { 5 },
                EnactTreatyFailures = failures
            });

            var manuals = new ManualRepository();
            string hiPrompt = TurnPromptAssembler.AssembleWithReport(view, manuals, PromptBudgetPolicy.HighCapacity1M70).PromptMarkdown;
            string loPrompt = TurnPromptAssembler.AssembleWithReport(view, manuals, PromptBudgetPolicy.Legacy80K).PromptMarkdown;

            for (int i = 0; i < 9; i++)
                Assert(hiPrompt.Contains($"Treaty{i}=`Blocked{i}`", StringComparison.Ordinal),
                    $"HighCapacity1M70 must render Treaty{i} unclipped.");
            Assert(!hiPrompt.Contains("(+5 more)", StringComparison.Ordinal),
                "HighCapacity1M70 must not truncate failing minor treaties.");
            Assert(loPrompt.Contains("Treaty0=`Blocked0`", StringComparison.Ordinal) &&
                   loPrompt.Contains("Treaty3=`Blocked3`", StringComparison.Ordinal) &&
                   !loPrompt.Contains("Treaty8=`Blocked8`", StringComparison.Ordinal) &&
                   loPrompt.Contains("(+5 more)", StringComparison.Ordinal),
                "Legacy80K must keep the compact 4-treaty cap with (+5 more).");
        });

        run("SR21-4: SR-21 files and fixed SR18PromptSchemaTests.cs satisfy EOL, no-BOM, line-cap, and strict purity gates", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int MaxLines, bool ExpectCrlf)[]
            {
                ("src/HumankindArena.CliHost/Prompts/Sections/MilitaryAndDiplomacyPromptSection.cs", 970, true),
                ("src/HumankindArena.Orchestrator/Tests/SR18PromptSchemaTests.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/Tests/SR21PromptSchemaTests.cs", 1000, false),
                ("docs/sr21_scenarios/cov_T147_merchant_5turns.json", 200, false),
                ("docs/sr21_scenarios/cov_T253_mercenaries_3turns.json", 200, false),
                ("docs/sr21_scenarios/cov_T356_nuclear_silos_war_3turns.json", 200, false)
            };
            string[] forbidden =
            {
                "?" + "? 0",
                "= " + "-1",
                "?" + "? int.MaxValue",
                "catch" + " { }",
                "catch" + " {}",
                "GetValue" + "OrDefault("
            };
            foreach (var (rel, maxLines, expectCrlf) in targets)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                bool hasCr = text.Contains('\r');
                Assert(hasCr == expectCrlf,
                    $"{rel} EOL mismatch (expected CRLF={expectCrlf}, hasCr={hasCr}).");
                int lineCount = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
                Assert(lineCount <= maxLines, $"{rel} exceeds line cap ({lineCount} > {maxLines}).");
                foreach (string bad in forbidden)
                    Assert(!text.Contains(bad, StringComparison.Ordinal), $"{rel} contains forbidden pattern '{bad}'.");
            }
        });
    }

    private static int CountOmittedForeignTargetIds(string prompt)
    {
        var line = prompt.Split('\n').FirstOrDefault(l => l.Contains("visible foreign army(ies)", StringComparison.Ordinal) && l.Contains("omitted:", StringComparison.Ordinal));
        if (line == null)
            return 0;
        int idx = line.IndexOf("omitted:", StringComparison.Ordinal);
        return Regex.Matches(line[idx..], @"targetId=\d+@\(").Count;
    }

    private static EmpireCompleteHumanView BuildBaseView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0, Turn = 147, SandboxFrame = 18,
            WorldWidth = 20, WorldHeight = 10, IsAlive = true,
            LoadId = "sr21-load", BridgeVersion = "0.6.20", NumberOfMajorEmpires = 4
        },
        EraAndCulture = new EraAndCultureState { CurrentEraIndex = 4, CurrentFactionName = "TestFaction" },
        Economy = new EconomyAndResourcesState(),
        Military = new MilitaryCompleteState(),
        Diplomacy = new DiplomacyCompleteState(),
        Technology = new TechnologyCompleteState(),
        CultureAndCivics = new CultureAndCivicsState(),
        Religion = new ReligionCompleteState(),
        WondersAndProjects = new WondersAndProjectsState(),
        Settlements = new List<SettlementCompleteState>()
    };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
