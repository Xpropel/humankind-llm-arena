using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-21 city/economy &amp; cursor-hint verification suite:
/// - SR21-CE-1: Masked FormatBeingStolenAlert suppresses concrete empire indices (by E&lt;n&gt;) and armyId while
///   keeping the Expansionist label; ArmyCursorCommands StealTerritory self-tile hint steers to adjacent foreign
///   district/outpost hexes while keeping cultures/use_affinity guidance.
/// - SR21-CE-2: Line caps, pure LF, zero BOM, balanced braces, and strict-gate purity across touched files.
/// </summary>
public static class SR21CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR21-CE-1: Masked steal alert suppresses empire IDs and StealTerritory self-tile error suggests adjacent foreign target", () =>
        {
            var maskedSteal = new SettlementCompleteState
            {
                SettlementGuid = 1234UL, Status = "City", IsActivelyBeingStolen = true,
                ActiveTerritorySteals = new List<ActiveTerritoryStealDto>
                {
                    new ActiveTerritoryStealDto
                    {
                        TerritoryIndex = 12, TileIndex = 456, DistrictGuid = 789UL,
                        StealingArmyGuid = null, StealerEmpireIndex = null,
                        TurnAtStart = 145, TotalTurns = 5, ObservedTurn = 147
                    }
                }
            };
            string text = EnginePanelInspector.FormatBeingStolenAlert(maskedSteal, expectedTurn: 147);
            Assert(text.Contains("Terr#12", StringComparison.Ordinal) &&
                   text.Contains("by Expansionist", StringComparison.Ordinal) &&
                   !Regex.IsMatch(text, @"\bby E\d+\b", RegexOptions.CultureInvariant) &&
                   !text.Contains("armyId=", StringComparison.Ordinal),
                $"Masked steal alert leaked identity or lost label: {text}");

            string root = FindRepoRoot();
            string cursorSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/ArmyCursorCommands.cs"));
            Assert(cursorSrc.Contains("use_affinity availability; otherwise select a live-visible adjacent foreign district or outpost hex.", StringComparison.Ordinal),
                "ArmyCursorCommands StealTerritory self-tile hint must steer to adjacent foreign district/outpost hexes.");
        });

        run("SR21-CE-2: SR16CityEconTests, ArmyCursorCommands, and SR21CityEconTests pass line-cap, LF, BOM, brace, and strict purity checks", () =>
        {
            string root = FindRepoRoot();
            var files = new[]
            {
                ("src/HumankindArena.Orchestrator/Tests/SR16CityEconTests.cs", 1000, 0),
                ("src/HumankindArena.Orchestrator/Tools/ArmyCursorCommands.cs", 1000, 0),
                ("src/HumankindArena.Orchestrator/Tests/SR21CityEconTests.cs", 1000, 0)
            };
            foreach (var (rel, cap, maxGvod) in files)
            {
                string full = Path.Combine(root, rel);
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} must not contain UTF-8 BOM.");
                string raw = File.ReadAllText(full);
                Assert(!raw.Contains('\r'), $"{rel} must remain pure LF.");
                int count = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(count <= cap, $"{rel} exceeded line cap: {count}/{cap}.");
                string code = StripCommentsAndStrings(raw);
                Assert(code.Count(c => c == '{') == code.Count(c => c == '}'), $"{rel} has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), $"{rel} contains forbidden null-coalesce zero.");
                Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant), $"{rel} contains forbidden empty catch.");
                int gvod = Regex.Matches(code, @"\.GetValueOrDefault\(", RegexOptions.CultureInvariant).Count;
                Assert(gvod <= maxGvod, $"{rel} GetValueOrDefault count regressed: {gvod} > {maxGvod}.");
            }
        });
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR21CityEconTests assertion failed: " + message);
    }
}
