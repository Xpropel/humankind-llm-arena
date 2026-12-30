using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-09 Gamma verification suite:
/// - Exact 21-entry BattleAbilityHelper.GetDamages curve (-4..+16) parsed from manuals/03, monotone, Min <= Max, [0,100].
/// - Severe disadvantage tail formula: penaltySteps = Ceiling((atk - def) / 10); when &lt; 0, (0, Max(25 + penaltySteps * 5, 5)).
/// - docs/mr09_scenarios/*.json strict ScenarioPlan validation (UnmappedMemberHandling.Disallow, unique keys, exact pins).
/// - manuals/00..06 stay &lt;= 807 chars/line with MR-09 tactical combat and MR08 P2-5 protocol tokens.
/// - BattleAckShimConstants sync sanity (ResultAcknowledge=17, Finished=19, SiegeContinued=20, OrderIdResultAck=137, 3000/20000).
/// </summary>
public static class MR09TacticalManualsAndCurvesTests
{
    private static readonly (int Diff, int Min, int Max)[] ExpectedDamageCurve =
    {
        (-4, 5, 25),
        (-3, 7, 25),
        (-2, 9, 25),
        (-1, 11, 25),
        (0, 12, 28),
        (1, 15, 30),
        (2, 19, 32),
        (3, 22, 33),
        (4, 25, 35),
        (5, 28, 39),
        (6, 30, 42),
        (7, 34, 46),
        (8, 37, 51),
        (9, 40, 55),
        (10, 43, 58),
        (11, 46, 62),
        (12, 49, 66),
        (13, 53, 72),
        (14, 65, 85),
        (15, 80, 100),
        (16, 100, 100)
    };

    private static readonly Regex CurveEntryPattern =
        new Regex(@"([+-]?\d+)\+?\:\((\d+),(\d+)\)", RegexOptions.CultureInvariant);

    public static void Register(Action<string, Action> run)
    {
        run("MR09-Gamma-1: Exact 21-entry damage curve (-4..+16) in manuals/03 matches IL blueprint and monotonicity invariants", () =>
        {
            string root = FindRepoRoot();
            string m03 = File.ReadAllText(Path.Combine(root, "manuals", "03_military_movement_and_combat_commander.md"), Encoding.UTF8);

            var parsed = new List<(int Diff, int Min, int Max)>();
            foreach (Match match in CurveEntryPattern.Matches(m03))
            {
                int diff = int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                int min = int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                int max = int.Parse(match.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
                parsed.Add((diff, min, max));
            }

            Assert(parsed.Count == 21, $"Expected exact 21 damage curve entries in manuals/03, found {parsed.Count}.");
            for (int i = 0; i < ExpectedDamageCurve.Length; i++)
            {
                var exp = ExpectedDamageCurve[i];
                var got = parsed[i];
                Assert(got.Diff == exp.Diff && got.Min == exp.Min && got.Max == exp.Max,
                    $"Curve entry[{i}] mismatch: expected {exp.Diff}:({exp.Min},{exp.Max}), got {got.Diff}:({got.Min},{got.Max}).");
                Assert(got.Min >= 0 && got.Max <= 100 && got.Min <= got.Max,
                    $"Curve entry[{i}] out of bounds or inverted: {got.Diff}:({got.Min},{got.Max}).");
                if (i > 0)
                {
                    var prev = parsed[i - 1];
                    Assert(got.Diff == prev.Diff + 1, $"Curve diff discontinuity between {prev.Diff} and {got.Diff}.");
                    Assert(got.Min >= prev.Min && got.Max >= prev.Max,
                        $"Curve monotonicity violated between {prev.Diff}:({prev.Min},{prev.Max}) and {got.Diff}:({got.Min},{got.Max}).");
                }
            }
        });

        run("MR09-Gamma-2: Severe disadvantage tail formula matches IL Ceiling((atk-def)/10) steps", () =>
        {
            AssertRange(ComputeSevereDisadvantage(-10), 0, 20, "-10");
            AssertRange(ComputeSevereDisadvantage(-11), 0, 20, "-11");
            AssertRange(ComputeSevereDisadvantage(-20), 0, 15, "-20");
            AssertRange(ComputeSevereDisadvantage(-40), 0, 5, "-40");
            AssertRange(ComputeSevereDisadvantage(-50), 0, 5, "-50");
            AssertRange(ComputeSevereDisadvantage(-100), 0, 5, "-100");

            // Values > -10 have penaltySteps == 0 and remain on the clamped curve (-4 -> 5..25).
            Assert(ComputeDamageInterval(-9) == (5, 25), "diff=-9 has penaltySteps=0 and must use clamped -4:(5,25).");
            Assert(ComputeDamageInterval(-4) == (5, 25), "diff=-4 must map to (5,25).");
            Assert(ComputeDamageInterval(0) == (12, 28), "diff=0 must map to (12,28).");
            Assert(ComputeDamageInterval(14) == (65, 85), "diff=+14 must map to (65,85).");
            Assert(ComputeDamageInterval(15) == (80, 100), "diff=+15 must map to (80,100).");
            Assert(ComputeDamageInterval(16) == (100, 100), "diff=+16 must map to (100,100).");
            Assert(ComputeDamageInterval(25) == (100, 100), "diff=+25 must clamp to (100,100).");
        });

        run("MR09-Gamma-3: docs/mr09_scenarios/*.json are valid strict ScenarioPlan specs", () =>
        {
            string root = FindRepoRoot();
            string dir = Path.Combine(root, "docs", "mr09_scenarios");
            string[] expected =
            {
                "mr09_t420_external_support_join.json",
                "mr09_t92_manual_battle_state17_ack137.json",
                "mr09_t93_ranged_retaliation_and_forecast.json"
            };
            Assert(Directory.Exists(dir), "docs/mr09_scenarios directory must exist.");
            string[] actual = Directory.GetFiles(dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Expected exact 3 MR-09 scenarios, found: {string.Join(", ", actual)}");

            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);
            foreach (string file in expected)
            {
                string path = Path.Combine(dir, file);
                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                plans[file] = plan;
            }

            var t92 = plans["mr09_t92_manual_battle_state17_ack137.json"];
            Assert(t92.SourceTitle == "auto-save 1451" &&
                   t92.SourceFile == "fixtures/private-scenarios/saves/auto-save 1451.ctr" &&
                   string.Equals(t92.SourceSha256, "929D17C025B75E54832978FA70495409CD5142561BD76FD68A23FCE85DAC1EE6", StringComparison.OrdinalIgnoreCase),
                "T92 spec must pin verified auto-save 1451 SHA-256.");
            Assert(t92.SourceTurn == 92 && t92.TargetTurn == 92 && t92.SeatCount == 4 &&
                   t92.Players != null && t92.Players.ManualBattles &&
                   t92.Players.Seats.SequenceEqual(new[] { 0, 2 }) && t92.Players.Turns == 2,
                "T92 spec must configure TurnBarrier manual battles across human seats E0 & E2.");

            var t93 = plans["mr09_t93_ranged_retaliation_and_forecast.json"];
            Assert(t93.SourceTitle == "auto-save 1452" &&
                   string.Equals(t93.SourceSha256, "ae77b3afa3848b172ea7e7a26e8c9c20e6dce2012e4726fbb3ce7719fe783fbf", StringComparison.OrdinalIgnoreCase),
                "T93 spec must pin verified auto-save 1452 SHA-256.");
            Assert(t93.SourceTurn == 93 && t93.TargetTurn == 93 && t93.SeatCount == 4 &&
                   t93.Players != null && t93.Players.ManualBattles &&
                   t93.Players.Seats.SequenceEqual(new[] { 0, 2 }) &&
                   t93.Require.Any(r => r.Seat == 0 && r.InBattle == true && r.BattlePhase == "ContenderRound" && r.BattleRound == 3) &&
                   t93.Require.Any(r => r.Seat == 2 && r.InBattle == true && r.BattlePhase == "ContenderRound" && r.BattleRound == 3),
                "T93 spec must pin ContenderRound round 3 across E0 & E2.");

            var t420 = plans["mr09_t420_external_support_join.json"];
            Assert(t420.SourceTitle == "auto-save 1819" &&
                   string.Equals(t420.SourceSha256, "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4", StringComparison.OrdinalIgnoreCase),
                "T420 spec must pin verified auto-save 1819 SHA-256.");
            Assert(t420.SourceTurn == 420 && t420.TargetTurn == 420 && t420.SeatCount == 4 &&
                   t420.Players != null && t420.Players.ManualBattles &&
                   t420.Players.Seats.SequenceEqual(new[] { 1 }) &&
                   t420.Require.Any(r => r.Seat == 0 && r.InBattle == true) &&
                   t420.Require.Any(r => r.Seat == 1 && r.MinActiveBattles == 1) &&
                   t420.Require.Any(r => r.Seat == 2 && r.MinActiveBattles == 1),
                "T420 spec must align with t420_e1_external_support_join.json.");
        });

        run("MR09-Gamma-4: manuals/00..06 stay <= 807 chars/line with required MR-09 and MR08 P2-5 tokens", () =>
        {
            string root = FindRepoRoot();
            string manualsDir = Path.Combine(root, "manuals");
            string[] files = Directory.GetFiles(manualsDir, "0*.md").OrderBy(p => p, StringComparer.Ordinal).ToArray();
            Assert(files.Length == 7, $"Expected 7 manuals (00..06), found {files.Length}.");
            foreach (string path in files)
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                int maxLen = lines.Length > 0 ? lines.Max(l => l.Length) : 0;
                Assert(maxLen <= 807, $"{Path.GetFileName(path)} max line length {maxLen} exceeds 807-char cap.");
            }

            string m03 = File.ReadAllText(Path.Combine(manualsDir, "03_military_movement_and_combat_commander.md"), Encoding.UTF8);
            string[] m03Tokens =
            {
                "-4:(5,25)", "0:(12,28)", "+14:(65,85)", "+15:(80,100)", "+16+:(100,100)",
                "penaltySteps", "IsRangedUnit", "SpawnType == Maritime(1)", "IsEmbarked() == true",
                "GetDetectedAndAliveBattleUnitAt", "GetRangedAttackFailureFlags", "SetIsInvincible",
                "CheckCondition_IsInBackstabPosition", "BattleTileTypeFlag", "Fog=512",
                "DetectionMap", "VisibilityMap", "Stealth(27)", "ZoneOfControlFlags",
                "IgnoreLineOfSight", "GetMaximumRoundCount", "Ambush=3",
                "OrderBattleResultAcknowledge", "ResultAcknowledge", "SiegeContinued", "152", "154"
            };
            foreach (string tok in m03Tokens)
                Assert(m03.Contains(tok, StringComparison.Ordinal), $"manuals/03 missing MR-09 token '{tok}'.");

            string m06 = File.ReadAllText(Path.Combine(manualsDir, "06_action_tools_and_protocol_reference.md"), Encoding.UTF8);
            Assert(m06.Contains("battle_command(action=\"ai\")", StringComparison.Ordinal) &&
                   m06.Contains("set_battle_ai_control", StringComparison.Ordinal),
                "manuals/06 must clarify battle_command(action=\"ai\") vs internal Bridge set_battle_ai_control.");
        });

        run("MR09-Gamma-5: BattleAckShimConstants preserves state 17/19/20, order 137, and aligned retry/stuck defaults", () =>
        {
            Assert(BattleAckShimConstants.StateResultAcknowledge == 17, "StateResultAcknowledge must be 17.");
            Assert(BattleAckShimConstants.StateFinished == 19, "StateFinished must be 19.");
            Assert(BattleAckShimConstants.StateSiegeContinued == 20, "StateSiegeContinued must be 20.");
            Assert(BattleAckShimConstants.OrderIdResultAck == 137, "OrderIdResultAck must be 137.");
            Assert(BattleAckShimConstants.DefaultRetryBackoffMs == 3000, "DefaultRetryBackoffMs must be 3000.");
            Assert(BattleAckShimConstants.DefaultStuckOrderThresholdMs == 20000, "DefaultStuckOrderThresholdMs must be 20000.");
        });
    }

    private static (int Min, int Max)? ComputeSevereDisadvantage(int atkMinusDef)
    {
        int penaltySteps = (int)Math.Ceiling(atkMinusDef / 10m);
        if (penaltySteps >= 0) return null;
        return (0, Math.Max(25 + penaltySteps * 5, 5));
    }

    private static (int Min, int Max) ComputeDamageInterval(int atkMinusDef)
    {
        var severe = ComputeSevereDisadvantage(atkMinusDef);
        if (severe.HasValue) return severe.Value;
        int clamped = Math.Max(-4, Math.Min(16, atkMinusDef));
        var entry = ExpectedDamageCurve[clamped + 4];
        return (entry.Min, entry.Max);
    }

    private static void AssertRange((int Min, int Max)? actual, int expMin, int expMax, string label)
    {
        Assert(actual.HasValue && actual.Value.Min == expMin && actual.Value.Max == expMax,
            $"Severe disadvantage {label}: expected ({expMin},{expMax}), got {(actual.HasValue ? $"({actual.Value.Min},{actual.Value.Max})" : "<null>")}.");
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR09 assertion failed: " + message);
    }
}
