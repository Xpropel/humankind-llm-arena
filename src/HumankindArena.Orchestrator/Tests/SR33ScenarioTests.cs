using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-33 scenario contract suite:
/// - sr33_late_diplo_surrender_strike_dqqd_manual.json (T356, auto-save 1829.ctr, ManualAll, 3 turns)
/// - sr33_midlate_stealth_trade_minor_qddq_manual.json (T147, auto-save 1506.ctr, E2 A4500 -> (23,25) steal_trade off (69,25))
/// - sr33_timed_battle_confirmation_isolated.json (isolated NewGame with BattleTimerEnabled=True, BattleTimerConfirmation=30)
/// - Global TimeoutSeconds uniqueness across all docs/*_scenarios/*.json.
/// </summary>
public static class SR33ScenarioTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR33-SCEN-1: all 3 SR-33 scenarios deserialize, validate, preserve explicit Alive=true, and keep unique TimeoutSeconds > 42300", () =>
        {
            static ScenarioPlan LoadAndValidate(string path)
            {
                using var doc = ScenarioPlan.Read(path);
                var plan = doc.RootElement.Deserialize<ScenarioPlan>(ScenarioPlan.Options)!;
                plan.Validate();
                return plan;
            }

            string root = FindRepoRoot();
            string dir = Path.Combine(root, "docs/sr33_scenarios");
            var expected = new[]
            {
                "sr33_late_diplo_surrender_strike_dqqd_manual.json",
                "sr33_midlate_stealth_trade_minor_qddq_manual.json",
                "sr33_timed_battle_confirmation_isolated.json"
            };
            var actual = Directory.GetFiles(dir, "*.json").Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                "Unexpected docs/sr33_scenarios contents: " + string.Join(", ", actual));

            var late = LoadAndValidate(Path.Combine(dir, expected[0]));
            Assert(late.NewGame == null && late.SourceTitle == "auto-save 1829" && late.SourceTurn == 356 &&
                   late.TargetTurn == 356 && late.SeatCount == 4 && late.TimeoutSeconds == 42600 &&
                   late.Players != null && late.Players.Turns == 3 && late.Players.ManualBattles &&
                   late.Players.Seats.SequenceEqual(new[] { 0, 1, 2, 3 }) &&
                   late.Require.Count == 4 && late.Require.All(r => r.Alive == true && r.Era == 6),
                "sr33_late_diplo_surrender_strike_dqqd_manual.json contract mismatch.");

            var trade = LoadAndValidate(Path.Combine(dir, expected[1]));
            Assert(trade.NewGame == null && trade.SourceTitle == "auto-save 1506" && trade.SourceTurn == 147 &&
                   trade.TargetTurn == 147 && trade.SeatCount == 4 && trade.TimeoutSeconds == 42900 &&
                   trade.Players != null && trade.Players.Turns == 3 && trade.Players.ManualBattles &&
                   trade.Players.Seats.SequenceEqual(new[] { 0, 1, 2, 3 }) &&
                   trade.Require.Count == 4 && trade.Require.All(r => r.Alive == true) &&
                   trade.AtHandoff.Count == 2 &&
                   trade.AtHandoff[0].Seat == 2 && trade.AtHandoff[0].Tool == "move_army" &&
                   trade.AtHandoff[0].Args.GetValueOrDefault("armyId") == "4500" &&
                   trade.AtHandoff[0].Args.GetValueOrDefault("x") == "23" &&
                   trade.AtHandoff[0].Args.GetValueOrDefault("y") == "25" &&
                   trade.AtHandoff[1].Seat == 2 && trade.AtHandoff[1].Tool == "agent_action" &&
                   trade.AtHandoff[1].Args.GetValueOrDefault("op") == "steal_trade" &&
                   trade.AtHandoff[1].Args.GetValueOrDefault("x") == "23" &&
                   trade.AtHandoff[1].Args.GetValueOrDefault("y") == "25",
                "sr33_midlate_stealth_trade_minor_qddq_manual.json contract mismatch.");

            var timed = LoadAndValidate(Path.Combine(dir, expected[2]));
            Assert(timed.NewGame != null && timed.SourceTitle == "" && timed.SourceTurn == -1 &&
                   timed.TargetTurn == 45 && timed.SeatCount == 4 && timed.TimeoutSeconds == 43200 &&
                   timed.NewGame!.EnableAllAi == true && timed.NewGame!.Difficulty == "Normal" &&
                   timed.NewGame!.EndGameConditions == "EndGameDefinition_Standard" &&
                   timed.Players != null && timed.Players.Turns == 4 && timed.Players.ManualBattles &&
                   timed.Players.Seats.SequenceEqual(new[] { 0, 1, 2, 3 }) &&
                   timed.Require.Count == 4 && timed.Require.All(r => r.Alive == true),
                "sr33_timed_battle_confirmation_isolated.json contract mismatch.");
            var ex = timed.NewGame!.ExtraGameOptions;
            Assert(ex != null &&
                   ex.GetValueOrDefault("GameOption_BattleTimerEnabled") == "True" &&
                   ex.GetValueOrDefault("GameOption_BattleTimerConfirmation") == "30" &&
                   ex.GetValueOrDefault("GameOption_PeacefulMode") == "False" &&
                   ex.GetValueOrDefault("GameOption_PollutionEnabled") == "True" &&
                   ex.GetValueOrDefault("GameOption_VassalizationEnabled") == "True",
                "sr33_timed_battle_confirmation_isolated.json missing BattleTimer or non-simplified options.");

            var seen = new Dictionary<int, string>();
            foreach (string file in Directory.GetFiles(Path.Combine(root, "docs"), "*.json", SearchOption.AllDirectories))
            {
                string norm = file.Replace('\\', '/');
                if (!norm.Contains("_scenarios/", StringComparison.Ordinal) || norm.Contains("/profiles/", StringComparison.Ordinal))
                    continue;
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                if (!doc.RootElement.TryGetProperty("TimeoutSeconds", out var tsEl) || tsEl.ValueKind != JsonValueKind.Number)
                    continue;
                int ts = tsEl.GetInt32();
                Assert(!seen.TryGetValue(ts, out string? prev), $"Duplicate TimeoutSeconds={ts}: {prev} vs {norm}");
                seen[ts] = norm;
            }
        });

        run("SR33-SCEN-2: SR-33 scenario and test files satisfy pure LF, zero BOM, line caps, braces, and purity", () =>
        {
            string root = FindRepoRoot();
            var rels = new (string Rel, int Cap)[]
            {
                ("docs/sr33_scenarios/sr33_late_diplo_surrender_strike_dqqd_manual.json", 120),
                ("docs/sr33_scenarios/sr33_midlate_stealth_trade_minor_qddq_manual.json", 120),
                ("docs/sr33_scenarios/sr33_timed_battle_confirmation_isolated.json", 120),
                ("src/HumankindArena.Orchestrator/Tests/SR33ScenarioTests.cs", 160)
            };
            foreach (var (rel, cap) in rels)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r'), $"{rel} must remain pure LF.");
                Assert(!Regex.IsMatch(raw, "sk-" + "st-|Bearer\\s+[A-Za-z0-9._-]{16,}", RegexOptions.CultureInvariant), $"{rel} contains secret pattern.");
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= cap, $"{rel} exceeded line cap: {lines}/{cap}.");
                if (rel.EndsWith(".cs", StringComparison.Ordinal))
                {
                    string code = StripCommentsAndStrings(raw);
                    Assert(code.Count(c => c == '{') == code.Count(c => c == '}'), $"{rel} has unbalanced braces.");
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), $"{rel} has ?? 0.");
                    Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant), $"{rel} has empty catch.");
                }
            }
        });
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(source, @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SR33ScenarioTests assertion failed: " + message);
    }
}
