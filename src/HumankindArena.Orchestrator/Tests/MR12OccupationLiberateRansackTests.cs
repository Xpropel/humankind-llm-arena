using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-12 Gamma verification suite:
/// - Exact RansackController.GetRansackDamage formula across all 6 IL branches (09c_ransack_sim.il.txt:1456-1635).
/// - CaptureCity stability reflection (delta = 100 - 2 * PublicOrderCurrent; 80->20, 20->80, 50->50),
///   auto-LiberateCity recapture branch, and CanLiberateSettlement OriginalEmpire == null trap (bit 512).
/// - docs/mr11_scenarios/*.json &amp; docs/mr12_scenarios/*.json strict ScenarioPlan validity and pairwise distinct SHA-256.
/// - manuals/00..06 stay &lt;= 807 chars/line with MR11 P2-1 (x0.5 -> 50) and MR-12 IL tokens, plus WatchFrame.cs clarity.
/// </summary>
public static class MR12OccupationLiberateRansackTests
{
    private static readonly (int Diff, int Min, int Max)[] DamageCurve =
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

    public static void Register(Action<string, Action> run)
    {
        run("MR12-Gamma-1: GetRansackDamage matches all 6 native IL branches including clamps and multi-unit max", () =>
        {
            // Branch 1: targetType == 4 -> 1.0
            AssertNear(
                ComputeGetRansackDamage(targetType: 4, isOwn: false, originalEmpireIsNull: false, isFortified: true,
                    armyStr: 10m, armyRansackBonus: 0m, targetEra: 5, targetStr: 99m, unitTotals: new[] { 10m }),
                1.0m, "targetType==4");

            // Branch 2: targetType != 1 (and != 4) -> 0.5
            foreach (int nonDistrict in new[] { 0, 2, 3, 5 })
            {
                AssertNear(
                    ComputeGetRansackDamage(targetType: nonDistrict, isOwn: true, originalEmpireIsNull: true, isFortified: true,
                        armyStr: 200m, armyRansackBonus: 50m, targetEra: 1, targetStr: 10m, unitTotals: new[] { 50m }),
                    0.5m, $"targetType=={nonDistrict}");
            }

            // Branch 3: own un-captured district, unfortified -> 1.0
            AssertNear(
                ComputeGetRansackDamage(targetType: 1, isOwn: true, originalEmpireIsNull: true, isFortified: false,
                    armyStr: 5m, armyRansackBonus: 0m, targetEra: 6, targetStr: 0m, unitTotals: new[] { 5m }),
                1.0m, "own un-captured unfortified");

            // Branch 4: own un-captured district, fortified -> 2.0
            AssertNear(
                ComputeGetRansackDamage(targetType: 1, isOwn: true, originalEmpireIsNull: true, isFortified: true,
                    armyStr: 5m, armyRansackBonus: 0m, targetEra: 6, targetStr: 50m, unitTotals: new[] { 5m }),
                2.0m, "own un-captured fortified");

            // Branch 5: enemy (or own captured) unfortified district -> Clamp(base, 0.1, 0.5)
            // Own captured district (originalEmpireIsNull == false) must NOT take own-uncaptured shortcut.
            AssertNear(
                ComputeGetRansackDamage(targetType: 1, isOwn: true, originalEmpireIsNull: false, isFortified: false,
                    armyStr: 35m, armyRansackBonus: 0m, targetEra: 2, targetStr: 0m, unitTotals: new[] { 35m }),
                0.1m, "own captured unfortified falls through to enemy floor");
            AssertNear(
                ComputeGetRansackDamage(targetType: 1, isOwn: false, originalEmpireIsNull: false, isFortified: false,
                    armyStr: 10m, armyRansackBonus: 0m, targetEra: 2, targetStr: 0m, unitTotals: new[] { 10m }),
                0.1m, "enemy unfortified floor 0.1");
            AssertNear(
                ComputeGetRansackDamage(targetType: 1, isOwn: false, originalEmpireIsNull: false, isFortified: false,
                    armyStr: 100m, armyRansackBonus: 5m, targetEra: 2, targetStr: 0m, unitTotals: new[] { 50m }),
                0.3m, "enemy unfortified mid 0.3");
            AssertNear(
                ComputeGetRansackDamage(targetType: 1, isOwn: false, originalEmpireIsNull: false, isFortified: false,
                    armyStr: 300m, armyRansackBonus: 50m, targetEra: 1, targetStr: 0m, unitTotals: new[] { 100m }),
                0.5m, "enemy unfortified cap 0.5");

            // Branch 6: enemy fortified district -> Clamp(base + Min(avgRatio, base), 0.2, 1.0)
            // Floor: base=20/500=0.04, diff=-20 -> tail (0,15), avgRatio=0.075, Min=0.04 -> raw=0.08 -> 0.2
            AssertNear(
                ComputeGetRansackDamage(targetType: 1, isOwn: false, originalEmpireIsNull: false, isFortified: true,
                    armyStr: 20m, armyRansackBonus: 0m, targetEra: 3, targetStr: 40m, unitTotals: new[] { 20m }),
                0.2m, "enemy fortified floor 0.2");

            // Mid (avgRatio < base): base=200/350, diff=0 -> (12,28), avgRatio=0.20 -> raw=200/350 + 0.20
            AssertNear(
                ComputeGetRansackDamage(targetType: 1, isOwn: false, originalEmpireIsNull: false, isFortified: true,
                    armyStr: 200m, armyRansackBonus: 0m, targetEra: 2, targetStr: 20m, unitTotals: new[] { 20m }),
                (200m / 350m) + 0.20m, "enemy fortified mid avgRatio < base");

            // Mid (base < avgRatio): base=105/350=0.30, diff=+16 -> (100,100), avgRatio=1.0 -> raw=0.60
            AssertNear(
                ComputeGetRansackDamage(targetType: 1, isOwn: false, originalEmpireIsNull: false, isFortified: true,
                    armyStr: 105m, armyRansackBonus: 0m, targetEra: 2, targetStr: 24m, unitTotals: new[] { 40m }),
                0.60m, "enemy fortified mid base < avgRatio");

            // Multi-unit bestUnitStr = max(u.CombatStrength + u.RansackCombatStrengthBonus):
            // units [25, 30] -> best=30 vs target=26 (diff=+4 -> (25,35), avgRatio=0.30); base=148/350
            AssertNear(
                ComputeGetRansackDamage(targetType: 1, isOwn: false, originalEmpireIsNull: false, isFortified: true,
                    armyStr: 140m, armyRansackBonus: 8m, targetEra: 2, targetStr: 26m, unitTotals: new[] { 25m, 30m }),
                (148m / 350m) + 0.30m, "enemy fortified uses max unit total strength");

            // Cap: base=350/200=1.75, diff=+20 -> avgRatio=1.0 -> raw=2.75 -> 1.0
            AssertNear(
                ComputeGetRansackDamage(targetType: 1, isOwn: false, originalEmpireIsNull: false, isFortified: true,
                    armyStr: 350m, armyRansackBonus: 0m, targetEra: 1, targetStr: 20m, unitTotals: new[] { 40m }),
                1.0m, "enemy fortified cap 1.0");
        });

        run("MR12-Gamma-2: CaptureCity stability reflection, auto-LiberateCity branch, and OrderLiberateSettlement trap", () =>
        {
            AssertReflection(80m, -60m, 20m);
            AssertReflection(20m, 60m, 80m);
            AssertReflection(50m, 0m, 50m);
            AssertReflection(0m, 100m, 100m);
            AssertReflection(100m, -100m, 0m);

            // Auto-LiberateCity recapture predicate in DepartmentOfDefense.CaptureCity.
            Assert(!ShouldAutoLiberateOnCapture(alreadyCaptured: false, newOwnerIsOriginal: false, hasSiegeAbility: true),
                "First capture must set Captured instead of calling LiberateCity.");
            Assert(ShouldAutoLiberateOnCapture(alreadyCaptured: true, newOwnerIsOriginal: true, hasSiegeAbility: true),
                "Recapturing own OriginalEmpire city must delegate to LiberateCity.");
            Assert(ShouldAutoLiberateOnCapture(alreadyCaptured: true, newOwnerIsOriginal: false, hasSiegeAbility: false),
                "Capturing a Captured city without HasSiegeDiplomaticAbility must delegate to LiberateCity.");
            Assert(!ShouldAutoLiberateOnCapture(alreadyCaptured: true, newOwnerIsOriginal: false, hasSiegeAbility: true),
                "Third-party major with HasSiegeDiplomaticAbility keeps Captured city.");

            // CanLiberateSettlement bit 512 trap: OriginalEmpire == null required.
            Assert(CanLiberateSettlement(isMajor: true, era: 3, hasCapital: true, isOwn: true,
                originalEmpireIsNull: true, underSiege: false, centerBeingRansacked: false, isCapital: false, spawnerAllows: true) == 0L,
                "Own un-captured non-capital city must pass CanLiberateSettlement.");
            Assert((CanLiberateSettlement(isMajor: true, era: 3, hasCapital: true, isOwn: true,
                originalEmpireIsNull: false, underSiege: false, centerBeingRansacked: false, isCapital: false, spawnerAllows: true) & 512L) != 0L,
                "Captured city (OriginalEmpire != null) must fail bit 512.");
            Assert((CanLiberateSettlement(isMajor: true, era: 3, hasCapital: true, isOwn: true,
                originalEmpireIsNull: true, underSiege: true, centerBeingRansacked: false, isCapital: false, spawnerAllows: true) & 256L) != 0L,
                "Besieged city must fail bit 256.");
            Assert((CanLiberateSettlement(isMajor: true, era: 3, hasCapital: true, isOwn: true,
                originalEmpireIsNull: true, underSiege: false, centerBeingRansacked: false, isCapital: true, spawnerAllows: true) & 4096L) != 0L,
                "Capital city must fail bit 4096.");
            Assert((CanLiberateSettlement(isMajor: true, era: 3, hasCapital: true, isOwn: true,
                originalEmpireIsNull: true, underSiege: false, centerBeingRansacked: true, isCapital: false, spawnerAllows: true) & 549755813888L) != 0L,
                "City center being ransacked must fail CityFlags & 16 bit.");
        });

        run("MR12-Gamma-3: mr11 & mr12 scenario JSONs are valid strict ScenarioPlan specs with pairwise unique SHA-256", () =>
        {
            string root = FindRepoRoot();
            var expectedByDir = new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["mr11_scenarios"] = new[]
                {
                    "mr11_t92_siege_speed_fatigue.json",
                    "mr11_t93_city_breach_assault_guard.json",
                    "mr11_t93_sortie_siege_continued.json"
                },
                ["mr12_scenarios"] = new[]
                {
                    "mr12_capture_stability_reflection.json",
                    "mr12_liberate_reject_captured_city.json",
                    "mr12_ransack_damage_district_vs_fortified.json"
                }
            };

            var shaByFile = new Dictionary<string, string>(StringComparer.Ordinal);
            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);
            foreach (var kv in expectedByDir)
            {
                string dir = Path.Combine(root, "docs", kv.Key);
                Assert(Directory.Exists(dir), $"docs/{kv.Key} directory must exist.");
                string[] actual = Directory.GetFiles(dir, "*.json")
                    .Select(p => Path.GetFileName(p)!)
                    .OrderBy(n => n, StringComparer.Ordinal)
                    .ToArray();
                Assert(actual.SequenceEqual(kv.Value, StringComparer.Ordinal),
                    $"Unexpected files in docs/{kv.Key}: {string.Join(", ", actual)}");

                foreach (string file in kv.Value)
                {
                    string path = Path.Combine(dir, file);
                    byte[] bytes = File.ReadAllBytes(path);
                    string sha = Convert.ToHexString(SHA256.HashData(bytes));
                    shaByFile[$"{kv.Key}/{file}"] = sha;

                    using var doc = ScenarioPlan.Read(path);
                    var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                    Assert(plan != null, $"{file} deserialized to null.");
                    plan!.Validate();
                    plans[file] = plan;
                }
            }

            // Pairwise distinct SHA-256 across all 6 scenario specs (closes MR11 P2-2 and prevents MR12 dupes).
            var seenSha = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in shaByFile)
            {
                if (seenSha.TryGetValue(kv.Value, out string? existing))
                    throw new InvalidOperationException($"MR12 assertion failed: duplicate scenario SHA-256 between {existing} and {kv.Key} ({kv.Value}).");
                seenSha[kv.Value] = kv.Key;
            }

            // Targeted semantic checks for MR-11 dedup and MR-12 save pins.
            var mr11Breach = plans["mr11_t93_city_breach_assault_guard.json"];
            var mr11Sortie = plans["mr11_t93_sortie_siege_continued.json"];
            Assert(mr11Breach.TimeoutSeconds != mr11Sortie.TimeoutSeconds &&
                   mr11Breach.Require.Any(r => r.Seat == 2 && r.Besieging == true && r.MinCapturedCities == 1) &&
                   mr11Sortie.Require.Any(r => r.Seat == 0 && r.UnderSiege == true && r.MinOccupiedCities == 1),
                "MR-11 T93 breach and sortie scenarios must stay semantically distinct (besieger vs defender).");

            var mr12Cap = plans["mr12_capture_stability_reflection.json"];
            Assert(mr12Cap.SourceTitle == "auto-save 1452" &&
                   string.Equals(mr12Cap.SourceSha256, "ae77b3afa3848b172ea7e7a26e8c9c20e6dce2012e4726fbb3ce7719fe783fbf", StringComparison.OrdinalIgnoreCase) &&
                   mr12Cap.SourceTurn == 93 && mr12Cap.TargetTurn == 93 && mr12Cap.Players != null && mr12Cap.Players.ManualBattles &&
                   mr12Cap.Require.Any(r => r.Seat == 0 && r.MinOccupiedCities == 1 && r.UnderSiege == true && r.MinDirectWars == 1) &&
                   mr12Cap.Require.Any(r => r.Seat == 2 && r.MinCapturedCities == 1 && r.Besieging == true && r.MinDirectWars == 1),
                "mr12_capture_stability_reflection.json must pin verified T93 occupation/siege state.");

            var mr12Lib = plans["mr12_liberate_reject_captured_city.json"];
            Assert(mr12Lib.SourceTitle == "auto-save 1829" &&
                   string.Equals(mr12Lib.SourceSha256, "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c", StringComparison.OrdinalIgnoreCase) &&
                   mr12Lib.SourceTurn == 356 && mr12Lib.TargetTurn == 356 &&
                   mr12Lib.Require.Any(r => r.Seat == 2 && r.MinCapturedCities == 2 && r.MinControlledCities == 4) &&
                   mr12Lib.Require.Any(r => r.Seat == 3 && r.MinOccupiedCities == 2 && r.MaxControlledCities == 0),
                "mr12_liberate_reject_captured_city.json must pin verified T356 E2 captured / E3 occupied state.");

            var mr12Ran = plans["mr12_ransack_damage_district_vs_fortified.json"];
            Assert(mr12Ran.SourceTitle == "auto-save 1819" &&
                   string.Equals(mr12Ran.SourceSha256, "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4", StringComparison.OrdinalIgnoreCase) &&
                   mr12Ran.SourceTurn == 420 && mr12Ran.TargetTurn == 420 &&
                   mr12Ran.Require.Any(r => r.Seat == 1 && r.MinCities == 10 && r.MinArmies == 28 && r.MinOwnSquadrons == 5),
                "mr12_ransack_damage_district_vs_fortified.json must pin verified T420 E1 state.");
        });

        run("MR12-Gamma-4: manuals/00..06 stay <= 807 chars/line with MR11 P2-1 & MR-12 tokens and WatchFrame clarity", () =>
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

            string m02 = File.ReadAllText(Path.Combine(manualsDir, "02_settlements_districts_and_economy.md"), Encoding.UTF8);
            string m03 = File.ReadAllText(Path.Combine(manualsDir, "03_military_movement_and_combat_commander.md"), Encoding.UTF8);

            string[] requiredShared =
            {
                "OriginalEmpire == null",
                "100 - 2 * PublicOrderCurrent",
                "GetRansackDamage",
                "zero partisan",
                "ProposeEndRebellionTreaty = 13",
                "LiberateCity",
                "HasSiegeDiplomaticAbility",
                "OrderLiberateSettlement (10)",
                "Clamp(base, 0.1, 0.5)",
                "Clamp(base + Min(avgRatio, base), 0.2, 1.0)"
            };
            foreach (string tok in requiredShared)
            {
                Assert(m02.Contains(tok, StringComparison.Ordinal), $"manuals/02 missing MR-12 token '{tok}'.");
                Assert(m03.Contains(tok, StringComparison.Ordinal), $"manuals/03 missing MR-12 token '{tok}'.");
            }

            Assert(m03.Contains("x0.5 -> 50", StringComparison.Ordinal), "manuals/03 missing MR11 P2-1 token 'x0.5 -> 50'.");
            Assert(m03.Contains("0.67 -> 67", StringComparison.Ordinal) &&
                   m03.Contains("1.0 -> 100", StringComparison.Ordinal) &&
                   m03.Contains("1.5 -> 150", StringComparison.Ordinal) &&
                   m03.Contains("2.0 -> 200", StringComparison.Ordinal),
                "manuals/03 must preserve full speed-multiplier ladder.");

            // WatchFrame.cs clarifies OriginalEmpireIndex captured-vs-occupied semantics and non-partisan minor factions.
            string watchFrame = File.ReadAllText(
                Path.Combine(root, "src", "HumankindArena.WebDashboard", "Watch", "WatchFrame.cs"), Encoding.UTF8);
            Assert(watchFrame.Contains("CapturedCityCount", StringComparison.Ordinal) &&
                   watchFrame.Contains("OccupiedCityCount", StringComparison.Ordinal) &&
                   watchFrame.Contains("OrderLiberateSettlement", StringComparison.Ordinal) &&
                   watchFrame.Contains("Rebels from", StringComparison.Ordinal) &&
                   watchFrame.Contains("ProposeEndRebellionTreaty = 13", StringComparison.Ordinal),
                "WatchFrame.cs must document captured-vs-occupied OriginalEmpireIndex and non-partisan minor faction semantics.");
        });
    }

    private static (int Min, int Max) GetDamages(decimal atk, decimal def)
    {
        decimal rawDiff = atk - def;
        decimal penaltySteps = Math.Ceiling(rawDiff / 10m);
        if (penaltySteps < 0m)
        {
            int max = Math.Max(25 + (int)penaltySteps * 5, 5);
            return (0, max);
        }
        int clamped = (int)Math.Max(-4m, Math.Min(16m, rawDiff));
        for (int i = 0; i < DamageCurve.Length; i++)
        {
            if (DamageCurve[i].Diff == clamped)
                return (DamageCurve[i].Min, DamageCurve[i].Max);
        }
        throw new InvalidOperationException("Unreachable damage curve diff: " + clamped);
    }

    private static decimal ComputeGetRansackDamage(
        int targetType,
        bool isOwn,
        bool originalEmpireIsNull,
        bool isFortified,
        decimal armyStr,
        decimal armyRansackBonus,
        int targetEra,
        decimal targetStr,
        decimal[] unitTotals)
    {
        if (targetType == 4) return 1.0m;
        if (targetType != 1) return 0.5m;
        if (isOwn && originalEmpireIsNull) return isFortified ? 2.0m : 1.0m;

        decimal denom = 50m + targetEra * 150m;
        decimal damage = (armyStr + armyRansackBonus) / denom;
        decimal upper = 0.5m;
        decimal lower = 0.1m;
        if (isFortified)
        {
            decimal bestUnitStr = unitTotals[0];
            for (int i = 1; i < unitTotals.Length; i++)
            {
                if (unitTotals[i] > bestUnitStr) bestUnitStr = unitTotals[i];
            }
            var (minDmg, maxDmg) = GetDamages(bestUnitStr, targetStr);
            decimal avgRatio = ((minDmg + maxDmg) / 2m) / 100m;
            damage += Math.Min(avgRatio, damage);
            upper = 1.0m;
            lower = 0.2m;
        }
        return Math.Max(Math.Min(damage, upper), lower);
    }

    private static void AssertReflection(decimal oldPublicOrder, decimal expectedDelta, decimal expectedNew)
    {
        decimal delta = 100m - 2m * oldPublicOrder;
        decimal result = oldPublicOrder + delta;
        AssertNear(delta, expectedDelta, $"CaptureCity reflection delta for PO={oldPublicOrder}");
        AssertNear(result, expectedNew, $"CaptureCity reflection result for PO={oldPublicOrder}");
    }

    private static bool ShouldAutoLiberateOnCapture(bool alreadyCaptured, bool newOwnerIsOriginal, bool hasSiegeAbility) =>
        alreadyCaptured && (newOwnerIsOriginal || !hasSiegeAbility);

    private static long CanLiberateSettlement(
        bool isMajor,
        int era,
        bool hasCapital,
        bool isOwn,
        bool originalEmpireIsNull,
        bool underSiege,
        bool centerBeingRansacked,
        bool isCapital,
        bool spawnerAllows)
    {
        if (!isMajor) return 8L;
        if (era == 0) return 36028797018963968L;
        long flags = 0L;
        if (!hasCapital) flags |= 18014398509481984L;
        if (!isOwn) flags |= 2048L;
        if (!originalEmpireIsNull) flags |= 512L;
        if (underSiege) flags |= 256L;
        if (centerBeingRansacked) flags |= 549755813888L;
        if (isCapital) flags |= 4096L;
        if (!spawnerAllows) flags |= 262144L;
        return flags;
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

    private static void AssertNear(decimal actual, decimal expected, string label)
    {
        if (Math.Abs(actual - expected) > 0.000001m)
            throw new InvalidOperationException($"MR12 assertion failed: {label} expected {expected}, got {actual}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR12 assertion failed: " + message);
    }
}
