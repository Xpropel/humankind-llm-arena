using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static class DeepRound19CResourceInspectBothTypesHintTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static EmpireCompleteHumanView BuildBaseView(string bridgeVersion = "0.6.17") => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = bridgeVersion,
            GameId = "game-r19c",
            LoadId = "load-r19c",
            SandboxFrame = 4200,
            Turn = 420,
            WorldWidth = 76,
            WorldHeight = 43,
            WorldWrap = true,
            EmpireIndex = 0,
            EmpireName = "Babylonians",
            NumberOfMajorEmpires = 4,
            IsAlive = true
        },
        Economy = new EconomyAndResourcesState()
    };

    private static EmpireResourceStateDto MakeResource(string name, string localized, bool isStrategic, bool hasAppeared) => new()
    {
        Name = name,
        LocalizedName = localized,
        IsStrategic = isStrategic,
        HasAppeared = hasAppeared, IsDiscovered = hasAppeared
    };

    private static List<EmpireResourceStateDto> BuildStrategics(int count, bool hasAppeared = true, int startIndex = 1)
    {
        string[] names = { "Horses", "Copper", "Iron", "Saltpetre", "Coal", "Oil", "Aluminium", "Uranium", "Titanium", "Antimatter" };
        var list = new List<EmpireResourceStateDto>(count);
        for (int i = 0; i < count; i++)
        {
            int num = startIndex + i;
            string loc = num - 1 < names.Length ? names[num - 1] : $"Strat{num:D2}";
            list.Add(MakeResource($"Strategic{num:D2}", loc, isStrategic: true, hasAppeared: hasAppeared));
        }
        return list;
    }

    private static List<EmpireResourceStateDto> BuildLuxuries(int count, bool hasAppeared = true, int startIndex = 11)
    {
        string[] names = { "Salt", "Sage", "Obsidian", "Dyes", "Saffron", "Coffee", "Incense", "Porcelain", "Silk", "Tea" };
        var list = new List<EmpireResourceStateDto>(count);
        for (int i = 0; i < count; i++)
        {
            int num = startIndex + i;
            string loc = i < names.Length ? names[i] : $"Lux{num:D2}";
            list.Add(MakeResource($"Luxury{num:D2}", loc, isStrategic: false, hasAppeared: hasAppeared));
        }
        return list;
    }

    private static string FormatResourceFailure(EmpireCompleteHumanView? view, string failureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound)
    {
        var (_, text) = DefinitionInspectFormatter.FormatFailure(new DefinitionInspectionDto
        {
            Succeeded = false,
            DefinitionType = DefinitionInspectionCodes.DefinitionTypeResource,
            DefinitionName = "InvalidResourceId",
            FailureReason = failureReason
        }, view);
        return text;
    }

    private static List<string> ExtractSampleList(string formattedError, string marker = "Revealed resource IDs in your game: ")
    {
        int idx = formattedError.IndexOf(marker, StringComparison.Ordinal);
        Assert(idx >= 0, $"Expected marker '{marker}' in formatted error:\n{formattedError}");
        string tail = formattedError[(idx + marker.Length)..];
        int newline = tail.IndexOfAny(new[] { '\r', '\n' });
        if (newline >= 0)
            tail = tail[..newline];
        tail = tail.Trim().TrimEnd('.');
        Assert(tail.Length > 0, $"Expected non-empty sample list after '{marker}' in:\n{formattedError}");
        return tail.Split(", ", StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = passed;
        int localFailed = failed;
        Run((name, test) =>
        {
            try
            {
                test();
                localPassed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                localFailed++;
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}\n{ex.StackTrace}");
            }
        });
        passed = localPassed;
        failed = localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR19C-1: BuildResourceInspectHint balances Strategic + Luxury examples (4+4 with asymmetric backfill, capped at 8) even when 8+ Strategics appear first", () =>
        {
            // (a) Live T420 scenario: all 8 Strategics appear first, followed by 6 Luxuries.
            var t420View = BuildBaseView("0.6.17");
            t420View.Economy.Resources = BuildStrategics(8).Concat(BuildLuxuries(6)).ToList();

            foreach (string reason in new[]
                     {
                         DefinitionInspectionCodes.FailureReasonDefinitionNotFound,
                         DefinitionInspectionCodes.FailureReasonUnsupportedDefinitionType
                     })
            {
                string msg = FormatResourceFailure(t420View, reason);
                Assert(msg.Contains("both Luxury and Strategic resources", StringComparison.Ordinal),
                    $"Live 0.6.17 hint ({reason}) must state both Luxury and Strategic resources are supported.\n{msg}");
                var samples = ExtractSampleList(msg);
                int stratCount = samples.Count(s => s.StartsWith("`Strategic", StringComparison.Ordinal));
                int luxCount = samples.Count(s => s.StartsWith("`Luxury", StringComparison.Ordinal));
                Assert(samples.Count == 8 && stratCount == 4 && luxCount == 4,
                    $"Expected 4 Strategic + 4 Luxury = 8 samples for {reason}, got total={samples.Count} (S={stratCount}, L={luxCount}): [{string.Join(", ", samples)}]");
                Assert(samples.Contains("`Strategic01` (Horses)") &&
                       samples.Contains("`Strategic04` (Saltpetre)") &&
                       samples.Contains("`Luxury11` (Salt)") &&
                       samples.Contains("`Luxury14` (Dyes)") &&
                       !samples.Any(s => s.Contains("Strategic05", StringComparison.Ordinal)) &&
                       !samples.Any(s => s.Contains("Luxury15", StringComparison.Ordinal)),
                    $"Balanced 4+4 sample must include Strategic01..04 and Luxury11..14 only. Got: [{string.Join(", ", samples)}]");
            }

            // (b) Asymmetric backfill when Luxuries < 4: 8 Strategics + 2 Luxuries -> 6 Strategics + 2 Luxuries = 8.
            var twoLuxView = BuildBaseView("0.6.17");
            twoLuxView.Economy.Resources = BuildStrategics(8).Concat(BuildLuxuries(2)).ToList();
            var twoLuxSamples = ExtractSampleList(FormatResourceFailure(twoLuxView));
            Assert(twoLuxSamples.Count == 8 &&
                   twoLuxSamples.Count(s => s.StartsWith("`Strategic", StringComparison.Ordinal)) == 6 &&
                   twoLuxSamples.Count(s => s.StartsWith("`Luxury", StringComparison.Ordinal)) == 2 &&
                   twoLuxSamples.Contains("`Strategic06` (Oil)") &&
                   twoLuxSamples.Contains("`Luxury11` (Salt)") &&
                   twoLuxSamples.Contains("`Luxury12` (Sage)"),
                $"Expected 6 Strategic + 2 Luxury = 8 backfill, got: [{string.Join(", ", twoLuxSamples)}]");

            // (c) Asymmetric backfill when Strategics < 4: 2 Strategics + 7 Luxuries -> 2 Strategics + 6 Luxuries = 8.
            var twoStratView = BuildBaseView("0.6.17");
            twoStratView.Economy.Resources = BuildStrategics(2).Concat(BuildLuxuries(7)).ToList();
            var twoStratSamples = ExtractSampleList(FormatResourceFailure(twoStratView));
            Assert(twoStratSamples.Count == 8 &&
                   twoStratSamples.Count(s => s.StartsWith("`Strategic", StringComparison.Ordinal)) == 2 &&
                   twoStratSamples.Count(s => s.StartsWith("`Luxury", StringComparison.Ordinal)) == 6 &&
                   twoStratSamples.Contains("`Strategic01` (Horses)") &&
                   twoStratSamples.Contains("`Strategic02` (Copper)") &&
                   twoStratSamples.Contains("`Luxury16` (Coffee)") &&
                   !twoStratSamples.Any(s => s.Contains("Luxury17", StringComparison.Ordinal)),
                $"Expected 2 Strategic + 6 Luxury = 8 backfill, got: [{string.Join(", ", twoStratSamples)}]");

            // (d) Small total (< 8): 1 Strategic + 1 Luxury preserves both cleanly.
            var smallView = BuildBaseView("0.6.17");
            smallView.Economy.Resources = new List<EmpireResourceStateDto>
            {
                MakeResource("Strategic01", "Horses", isStrategic: true, hasAppeared: true),
                MakeResource("Luxury12", "Sage", isStrategic: false, hasAppeared: true)
            };
            var smallSamples = ExtractSampleList(FormatResourceFailure(smallView));
            Assert(smallSamples.Count == 2 &&
                   smallSamples[0] == "`Strategic01` (Horses)" &&
                   smallSamples[1] == "`Luxury12` (Sage)",
                $"Expected exact 2 revealed samples, got: [{string.Join(", ", smallSamples)}]");
        });

        runTest("DeepR19C-2: Single-category backfill (6 Luxuries / 6 Strategics, capped at 8), strict HasAppeared FoW gate, and legacy Bridge Luxury-only preservation", () =>
        {
            // (a) 6 revealed Luxuries + 0 revealed Strategics (with unrevealed Strategics & Luxury present) -> shows all 6 Luxuries, zero FoW leaks.
            var luxOnlyView = BuildBaseView("0.6.17");
            luxOnlyView.Economy.Resources = BuildStrategics(4, hasAppeared: false, startIndex: 5)
                .Concat(BuildLuxuries(6, hasAppeared: true, startIndex: 11))
                .Append(MakeResource("Luxury39", "SecretSilk", isStrategic: false, hasAppeared: false))
                .ToList();
            string luxOnlyMsg = FormatResourceFailure(luxOnlyView);
            var luxOnlySamples = ExtractSampleList(luxOnlyMsg);
            Assert(luxOnlySamples.Count == 6 &&
                   luxOnlySamples.All(s => s.StartsWith("`Luxury", StringComparison.Ordinal)) &&
                   luxOnlySamples.Contains("`Luxury11` (Salt)") &&
                   luxOnlySamples.Contains("`Luxury16` (Coffee)"),
                $"Expected 6 revealed Luxuries via backfill, got: [{string.Join(", ", luxOnlySamples)}]");
            foreach (string hidden in new[] { "Strategic05", "Coal", "Strategic06", "Oil", "Strategic07", "Aluminium", "Strategic08", "Uranium", "Luxury39", "SecretSilk" })
                Assert(!luxOnlyMsg.Contains(hidden, StringComparison.Ordinal),
                    $"FoW violation: unrevealed resource token '{hidden}' leaked in:\n{luxOnlyMsg}");

            // (b) 0 revealed Luxuries + 6 revealed Strategics (with unrevealed Luxuries & Strategic present) -> shows all 6 Strategics, zero FoW leaks.
            var stratOnlyView = BuildBaseView("0.6.17");
            stratOnlyView.Economy.Resources = BuildStrategics(6, hasAppeared: true, startIndex: 1)
                .Append(MakeResource("Strategic08", "Uranium", isStrategic: true, hasAppeared: false))
                .Concat(BuildLuxuries(5, hasAppeared: false, startIndex: 11))
                .ToList();
            string stratOnlyMsg = FormatResourceFailure(stratOnlyView);
            var stratOnlySamples = ExtractSampleList(stratOnlyMsg);
            Assert(stratOnlySamples.Count == 6 &&
                   stratOnlySamples.All(s => s.StartsWith("`Strategic", StringComparison.Ordinal)) &&
                   stratOnlySamples.Contains("`Strategic01` (Horses)") &&
                   stratOnlySamples.Contains("`Strategic06` (Oil)"),
                $"Expected 6 revealed Strategics via backfill, got: [{string.Join(", ", stratOnlySamples)}]");
            foreach (string hidden in new[] { "Strategic08", "Uranium", "Luxury11", "(Salt)", "Luxury12", "Sage", "Obsidian", "Dyes", "Luxury15", "Saffron" })
                Assert(!stratOnlyMsg.Contains(hidden, StringComparison.Ordinal),
                    $"FoW violation: unrevealed resource token '{hidden}' leaked in:\n{stratOnlyMsg}");

            // (c) Single-category overflow still caps cleanly at 8 (10 Luxuries -> 8; 10 Strategics -> 8).
            var tenLuxView = BuildBaseView("0.6.17");
            tenLuxView.Economy.Resources = BuildLuxuries(10, hasAppeared: true, startIndex: 11);
            var tenLuxSamples = ExtractSampleList(FormatResourceFailure(tenLuxView));
            Assert(tenLuxSamples.Count == 8 &&
                   tenLuxSamples.All(s => s.StartsWith("`Luxury", StringComparison.Ordinal)) &&
                   !tenLuxSamples.Any(s => s.Contains("Luxury19", StringComparison.Ordinal)),
                $"Expected 10 Luxuries to cap cleanly at 8, got: [{string.Join(", ", tenLuxSamples)}]");

            var tenStratView = BuildBaseView("0.6.17");
            tenStratView.Economy.Resources = BuildStrategics(10, hasAppeared: true, startIndex: 1);
            var tenStratSamples = ExtractSampleList(FormatResourceFailure(tenStratView));
            Assert(tenStratSamples.Count == 8 &&
                   tenStratSamples.All(s => s.StartsWith("`Strategic", StringComparison.Ordinal)) &&
                   !tenStratSamples.Any(s => s.Contains("Strategic09", StringComparison.Ordinal)),
                $"Expected 10 Strategics to cap cleanly at 8, got: [{string.Join(", ", tenStratSamples)}]");

            // (d) All resources unrevealed -> fallback economy hint with zero leaked tokens.
            var noneRevealedView = BuildBaseView("0.6.17");
            noneRevealedView.Economy.Resources = BuildStrategics(3, hasAppeared: false)
                .Concat(BuildLuxuries(3, hasAppeared: false))
                .ToList();
            string noneMsg = FormatResourceFailure(noneRevealedView);
            Assert(noneMsg.Contains("Inspect revealed Luxury/Strategic resource IDs via `view_panel(tab=\"economy\")`.", StringComparison.Ordinal) &&
                   !noneMsg.Contains("Revealed resource IDs", StringComparison.Ordinal) &&
                   !noneMsg.Contains("Horses", StringComparison.Ordinal) &&
                   !noneMsg.Contains("Salt", StringComparison.Ordinal),
                $"All-unrevealed view must emit fallback hint without leaking hidden resources:\n{noneMsg}");

            // (e) Legacy pre-0.6.17 Bridge UnsupportedDefinitionType preserves Luxury-only list without leaking Strategics or unrevealed Luxuries.
            var legacyView = BuildBaseView("0.6.9");
            legacyView.Economy.Resources = BuildStrategics(8, hasAppeared: true)
                .Concat(BuildLuxuries(6, hasAppeared: true))
                .Append(MakeResource("Luxury39", "SecretSilk", isStrategic: false, hasAppeared: false))
                .ToList();
            string legacyMsg = FormatResourceFailure(legacyView, DefinitionInspectionCodes.FailureReasonUnsupportedDefinitionType);
            var legacySamples = ExtractSampleList(legacyMsg, "Revealed Luxury IDs in your game: ");
            Assert(legacySamples.Count == 6 &&
                   legacySamples.All(s => s.StartsWith("`Luxury", StringComparison.Ordinal)) &&
                   !legacyMsg.Contains("Horses", StringComparison.Ordinal) &&
                   !legacyMsg.Contains("SecretSilk", StringComparison.Ordinal),
                $"Legacy Bridge unsupported hint must preserve Luxury-only list with FoW intact. Got:\n{legacyMsg}");
        });

        runTest("DeepR19C-3: Strict line cap (DefinitionInspectFormatter.cs <= 975) and zero LocalEmpire or standalone EffectMapper", () =>
        {
            string root = FindRepoRoot();
            string formatterPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "DefinitionInspectFormatter.cs");
            Assert(File.Exists(formatterPath), $"Missing owned file: {formatterPath}");
            string[] lines = File.ReadAllLines(formatterPath);
            Assert(lines.Length > 0 && lines.Length <= 975,
                $"DefinitionInspectFormatter.cs has {lines.Length} lines (strict cap <= 975).");

            string raw = string.Join("\n", lines);
            Assert(!raw.Contains("LocalEmpire", StringComparison.Ordinal),
                "DefinitionInspectFormatter.cs must contain zero LocalEmpire references.");
            Assert(!Regex.IsMatch(raw, @"\bEffectMapper\b"),
                "DefinitionInspectFormatter.cs must contain zero standalone EffectMapper references.");

            string testPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "DeepRound19CResourceInspectBothTypesHintTests.cs");
            Assert(File.Exists(testPath), $"Missing new test file: {testPath}");
            int testLines = File.ReadAllLines(testPath).Length;
            Assert(testLines > 0 && testLines <= 980,
                $"DeepRound19CResourceInspectBothTypesHintTests.cs has {testLines} lines (cap <= 980).");
        });
    }
}
