using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-13 Gamma verification suite:
/// - Arena-kind classification (Ambush -> 3, NavalHighRange >= 3, NavalLowRange < 3, Ground, null unknown)
///   and BattleTileTerrainFlags water bit decoding.
/// - 6-pair naval ranged retaliation truth table (Ship x Ship, Ship x Embarked, Embarked x Embarked, Land x Land, Ship x Land, Embarked x Land),
///   plus CoastalSiege=4 engine-spawn suppression and sortie BestNavalTransportDefinition invariants.
/// - docs/mr13_scenarios/*.json strict ScenarioPlan validation with pairwise distinct SHA-256 and TimeoutSeconds.
/// - manuals/00..06 stay <= 807 chars/line with MR-13 naval / coastal-siege IL tokens.
/// - tools/Observer/record_watch.py OwnActiveTradeTheftCount strict own-seat isolation and zero PY-GET-DEFAULT hits.
/// </summary>
public static class MR13NavalAndCoastalSiegeTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR13-Gamma-1: BattleTacticalExplainability arena-kind classification, round cap, and water terrain bits", () =>
        {
            Assert(BattleTacticalExplainability.AmbushMaxRoundCount == 3,
                "AmbushMaxRoundCount must remain 3.");

            Assert(BattleTacticalExplainability.ClassifyArenaConfigKind(true, false, 1) == "Ambush" &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(true, true, 5) == "Ambush" &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(true, null, null) == "Ambush",
                "Ambush must always classify as Ambush regardless of naval flag or range.");

            Assert(BattleTacticalExplainability.ClassifyArenaConfigKind(false, true, 3) == "NavalHighRange" &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(false, true, 6) == "NavalHighRange",
                "Naval battles with maxRange >= 3 must classify as NavalHighRange.");

            Assert(BattleTacticalExplainability.ClassifyArenaConfigKind(false, true, 0) == "NavalLowRange" &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(false, true, 1) == "NavalLowRange" &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(false, true, 2) == "NavalLowRange",
                "Naval battles with 0 <= maxRange < 3 must classify as NavalLowRange.");

            Assert(BattleTacticalExplainability.ClassifyArenaConfigKind(false, false, null) == "Ground" &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(false, false, 4) == "Ground",
                "Non-ambush non-naval battles must classify as Ground.");

            Assert(BattleTacticalExplainability.ClassifyArenaConfigKind(null, true, 3) == null &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(false, null, 3) == null &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(false, true, null) == null &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(false, true, -1) == null,
                "Unknown or negative arena-kind inputs must fail closed to null.");

            // Round-cap formula: Ambush => 3; otherwise BattleConfigurationDefinition.GetValueFor(Max(2, TotalUnitCount)) * 3 (do NOT assume GetValueFor(x) == x).
            Func<int, int> configLookup = n => n + 1;
            Assert(ComputeMaxRoundCount(isAmbush: true, unitCount: 8, configLookup) == 3,
                "Ambush must cap at 3 rounds.");
            Assert(ComputeMaxRoundCount(isAmbush: false, unitCount: 1, configLookup) == 9 &&
                   ComputeMaxRoundCount(isAmbush: false, unitCount: 4, configLookup) == 15,
                "Non-ambush max rounds must look up Max(2, TotalUnitCount) and multiply by 3 without assuming identity.");

            // BattleTileTypeFlag water terrain bits: Coastal=32, Alguaes=64 (DTO tag "Algae"), Reefs=128, Turbulent=256, Fog=512.
            var waterTags = BattleTacticalExplainability.DecodeTileTypeFlags(32 | 64 | 128 | 256 | 512);
            Assert(waterTags != null &&
                   waterTags.SequenceEqual(new[] { "Coastal", "Algae", "Reefs", "Turbulent", "Fog" }, StringComparer.Ordinal),
                "Water terrain flag bits 32/64/128/256/512 must decode cleanly in bit order.");
            Assert(BattleTacticalExplainability.DecodeTileTypeFlags(1024) == null,
                "Unknown terrain bit 1024 must fail closed to null.");
        });

        run("MR13-Gamma-2: naval ranged retaliation IL truth table (Maritime(1)||IsEmbarked) and coastal siege / sortie predicates", () =>
        {
            // IL truth table: SpawnType == Maritime(1) || IsEmbarked() on BOTH attacker and defender.
            Assert(CanRangedRetaliate(true, false, true, false, true, true, 0, 0, true),
                "Ship x Ship must allow ranged retaliation.");
            Assert(CanRangedRetaliate(true, false, false, true, true, true, 0, 0, true),
                "Ship x Embarked must allow ranged retaliation.");
            Assert(CanRangedRetaliate(false, true, true, false, true, true, 0, 0, true),
                "Embarked x Ship must allow ranged retaliation.");
            Assert(CanRangedRetaliate(false, true, false, true, true, true, 0, 0, true),
                "Embarked x Embarked must allow ranged retaliation.");
            Assert(!CanRangedRetaliate(false, false, false, false, true, true, 0, 0, true),
                "Land x Land must NOT allow ranged retaliation.");
            Assert(!CanRangedRetaliate(true, false, false, false, true, true, 0, 0, true),
                "Ship x Land must NOT allow ranged retaliation.");
            Assert(!CanRangedRetaliate(false, false, true, false, true, true, 0, 0, true),
                "Land x Ship must NOT allow ranged retaliation.");
            Assert(!CanRangedRetaliate(false, true, false, false, true, true, 0, 0, true),
                "Embarked x Land must NOT allow ranged retaliation.");
            Assert(!CanRangedRetaliate(false, false, false, true, true, true, 0, 0, true),
                "Land x Embarked must NOT allow ranged retaliation.");

            // Remaining guards in CanDefenderRetaliateToRangedAttack.
            Assert(!CanRangedRetaliate(true, false, true, false, false, true, 0, 0, true),
                "Non-ranged defender must NOT ranged-retaliate.");
            Assert(!CanRangedRetaliate(true, false, true, false, true, false, 0, 0, true),
                "Undetected/dead attacker must NOT trigger ranged retaliation.");
            Assert(!CanRangedRetaliate(true, false, true, false, true, true, 1, 0, true),
                "Non-zero attack failure flags must block ranged retaliation.");
            Assert(!CanRangedRetaliate(true, false, true, false, true, true, 0, 2, true),
                "Non-zero ranged failure flags must block ranged retaliation.");
            Assert(!CanRangedRetaliate(true, false, true, false, true, true, 0, 0, false),
                "Base CanRetaliate=false must block ranged retaliation.");

            // CoastalSiege=4 suppresses siege engines and restricts sortie to transport + militia/embarked/seafaring.
            Assert(CanSpawnSiegeEngine(attackerInWater: false, hasBestSiegeDef: true, worksStock: 100, unitCost: 50, unitsCount: 1, maxSize: 4),
                "Land siege with works and capacity must allow spawning siege engines.");
            Assert(!CanSpawnSiegeEngine(attackerInWater: true, hasBestSiegeDef: true, worksStock: 100, unitCost: 50, unitsCount: 1, maxSize: 4),
                "Water-tile siege (CoastalSiege=4) must suppress siege engine spawning.");

            Assert(!CanCoastalSortie(waitingForBesiegerFirstAction: true, attackerInWater: true, hasBestNavalTransport: true, hasMilitiaOrEmbarkedOrSeafaring: true),
                "Sortie must remain blocked while waiting for besieger's first action.");
            Assert(!CanCoastalSortie(waitingForBesiegerFirstAction: false, attackerInWater: true, hasBestNavalTransport: false, hasMilitiaOrEmbarkedOrSeafaring: true),
                "Coastal sortie against water besieger requires BestNavalTransportDefinition != null.");
            Assert(!CanCoastalSortie(waitingForBesiegerFirstAction: false, attackerInWater: true, hasBestNavalTransport: true, hasMilitiaOrEmbarkedOrSeafaring: false),
                "Coastal sortie against water besieger requires militia or embarked/seafaring unit.");
            Assert(CanCoastalSortie(waitingForBesiegerFirstAction: false, attackerInWater: true, hasBestNavalTransport: true, hasMilitiaOrEmbarkedOrSeafaring: true),
                "Coastal sortie with transport and eligible defenders must be allowed.");
        });

        run("MR13-Gamma-3: docs/mr13_scenarios/*.json are 4 valid strict ScenarioPlan specs with pairwise unique SHA-256", () =>
        {
            string root = FindRepoRoot();
            string mr13Dir = Path.Combine(root, "docs", "mr13_scenarios");
            string[] expected =
            {
                "mr13_coastal_siege_flags_and_sortie.json",
                "mr13_embark_harbor_vs_open_coast.json",
                "mr13_naval_battle_high_vs_low_range.json",
                "mr13_trade_theft_probe.json"
            };
            Assert(Directory.Exists(mr13Dir), "docs/mr13_scenarios directory must exist.");
            string[] actual = Directory.GetFiles(mr13Dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Unexpected files in docs/mr13_scenarios: {string.Join(", ", actual)}");

            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);
            var seenSha = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenTimeouts = new HashSet<int>();

            foreach (string file in expected)
            {
                string path = Path.Combine(mr13Dir, file);
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                if (seenSha.TryGetValue(sha, out string? dup))
                    throw new InvalidOperationException($"MR13 assertion failed: duplicate SHA-256 between {dup} and {file} ({sha}).");
                seenSha[sha] = file;

                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                Assert(seenTimeouts.Add(plan.TimeoutSeconds),
                    $"{file} shares duplicate TimeoutSeconds={plan.TimeoutSeconds} with another MR-13 spec.");
                plans[file] = plan;
            }

            // Ensure no SHA-256 collisions against MR-11 or MR-12 scenario specs either.
            foreach (string siblingDir in new[] { "mr11_scenarios", "mr12_scenarios" })
            {
                string fullDir = Path.Combine(root, "docs", siblingDir);
                if (!Directory.Exists(fullDir)) continue;
                foreach (string path in Directory.GetFiles(fullDir, "*.json"))
                {
                    string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                    Assert(!seenSha.ContainsKey(sha),
                        $"MR-13 scenario collides with {siblingDir}/{Path.GetFileName(path)} ({sha}).");
                }
            }

            const string t356Sha = "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c";
            const string t420Sha = "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4";

            AssertPin(plans["mr13_embark_harbor_vs_open_coast.json"], "auto-save 1829", t356Sha, 356, "mr13_embark_harbor_vs_open_coast.json");
            AssertPin(plans["mr13_coastal_siege_flags_and_sortie.json"], "auto-save 1829", t356Sha, 356, "mr13_coastal_siege_flags_and_sortie.json");
            AssertPin(plans["mr13_naval_battle_high_vs_low_range.json"], "auto-save 1819", t420Sha, 420, "mr13_naval_battle_high_vs_low_range.json");
            AssertPin(plans["mr13_trade_theft_probe.json"], "auto-save 1819", t420Sha, 420, "mr13_trade_theft_probe.json");

            Assert(plans["mr13_embark_harbor_vs_open_coast.json"].Require.Any(r =>
                       r.Seat == 1 && r.BuiltDistricts.Contains("Extension_Base_Harbour", StringComparer.Ordinal) &&
                       r.RequiredUnitAbilities.Contains("Seafaring", StringComparer.Ordinal)),
                "mr13_embark_harbor_vs_open_coast.json must pin E1 harbor + seafaring units.");
            Assert(plans["mr13_coastal_siege_flags_and_sortie.json"].Players!.ManualBattles &&
                   plans["mr13_coastal_siege_flags_and_sortie.json"].Require.Any(r =>
                       r.Seat == 2 && r.MinCapturedCities == 2 && r.RequiredUnitAbilities.Contains("CanBreach", StringComparer.Ordinal)),
                "mr13_coastal_siege_flags_and_sortie.json must pin manual-battle E2 coastal breach state.");
            Assert(plans["mr13_naval_battle_high_vs_low_range.json"].Players!.ManualBattles &&
                   plans["mr13_naval_battle_high_vs_low_range.json"].Require.Count(r => r.InBattle == true && r.BattlePhase == "Confirmation") == 3,
                "mr13_naval_battle_high_vs_low_range.json must pin T420 Confirmation battle across E0/E1/E2.");
            Assert(plans["mr13_trade_theft_probe.json"].Require.Any(r =>
                       r.Seat == 1 && r.MinEraStars == 20 && r.MinFame == 17000 &&
                       r.RequiredUnitAbilities.Contains("Stealth", StringComparer.Ordinal)),
                "mr13_trade_theft_probe.json must pin T420 E1 stealth/late-game probe state.");
        });

        run("MR13-Gamma-4: manuals/00..06 stay <= 807 chars/line with MR-13 naval & coastal-siege IL tokens", () =>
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
            string[] required =
            {
                "CanDefenderRetaliateToRangedAttack",
                "None=-1, Land=0, Maritime=1, Air=2, Missile=3",
                "Maritime(1)",
                "Land=0",
                "IsEmbarked() == true",
                "Ship x Ship = true",
                "Ship x Embarked = true",
                "Embarked x Embarked = true",
                "Land x Land = false",
                "Ship x Land = false",
                "Embarked x Land = false",
                "IsEmbarked=null",
                "NavalHighRange",
                "NavalLowRange",
                "maxRange >= 3",
                "maxRange < 3",
                "GetValueFor(Max(2, TotalUnitCount)) * 3",
                "LastTransitionShouldNotEmbarkOrDisembark=true",
                "Extension_Base_Harbour",
                "CoastalSiege=4",
                "BestNavalTransportDefinition != null",
                "UnitTagAsAbility[11]/[12]",
                "CannotCrossHostileFortifications",
                "131072",
                "0x20000",
                "UnitDefinition.SpawnType == UnitSpawnType.Land (0)",
                "BattleTileTypeFlag",
                "Coastal=32",
                "Alguaes=64",
                "Reefs=128",
                "Turbulent=256",
                "Fog=512",
                "DefenderFatigue=",
                "Drain=",
                "Domain=Water"
            };
            foreach (string tok in required)
                Assert(m03.Contains(tok, StringComparison.Ordinal), $"manuals/03 missing MR-13 token '{tok}'.");

            string[] forbidden =
            {
                "NavalOnlyPathfindingFlagBit",
                "SpawnType==Land(1)",
                "SpawnType == Land(1)",
                "Ship x Ship = false",
                "Land x Land = true",
                "Maritime(0)"
            };
            foreach (string path in files)
            {
                string text = File.ReadAllText(path, Encoding.UTF8);
                foreach (string bad in forbidden)
                    Assert(!text.Contains(bad, StringComparison.Ordinal),
                        $"{Path.GetFileName(path)} still contains forbidden inverted token '{bad}'.");
            }
        });

        run("MR13-Gamma-5: tools/Observer OwnActiveTradeTheftCount strict isolation and zero PY-GET-DEFAULT hits", () =>
        {
            string root = FindRepoRoot();
            string obsDir = Path.Combine(root, "tools", "Observer");
            string recordWatch = File.ReadAllText(Path.Combine(obsDir, "Src", "RecordWatchCore.cs"), Encoding.UTF8);

            string[] requiredGuards =
            {
                "internal static long? OwnActiveTradeTheftCount(JsonObject? army, long viewer)",
                "if (viewer < 0 || army == null) return null;",
                "ObserverJson.IsExactInt(r[\"StealerEmpireIndex\"], out long st) && st == viewer",
                "ObserverJson.IsExactInt(r[\"TileIndex\"], out long ti) && ti >= 0",
                "ObserverJson.GetBoolOrFalse(r, \"AllocationVerified\")",
                "ObserverJson.IsExactInt(army[\"OwnActiveTradeTheftCount\"], out long prior) && prior >= 0"
            };
            foreach (string tok in requiredGuards)
                Assert(recordWatch.Contains(tok, StringComparison.Ordinal),
                    $"RecordWatchCore.cs missing OwnActiveTradeTheftCount guard '{tok}'.");

            Assert(Directory.GetFiles(obsDir, "*.py").Length == 0, "Expected 0 legacy Observer .py files post-cutover.");
            var emptyCatchRx = new Regex(@"catch\s*(?:\([^)]*\))?\s*\x7b\s*\x7d", RegexOptions.CultureInvariant);
            var swallowRx = new Regex(@"catch\s*\x7b\s*(?:continue|return)\b", RegexOptions.CultureInvariant);
            foreach (string csPath in Directory.GetFiles(Path.Combine(obsDir, "Src"), "*.cs").OrderBy(p => p, StringComparer.Ordinal))
            {
                string name = Path.GetFileName(csPath);
                if (name.StartsWith("ObserverSelfTest", StringComparison.Ordinal)) continue;
                string content = File.ReadAllText(csPath, Encoding.UTF8);
                Assert(!emptyCatchRx.IsMatch(content), $"{name} contains a forbidden empty catch block.");
                Assert(!swallowRx.IsMatch(content), $"{name} contains a forbidden swallowing catch block.");
            }
        });
    }

    private static int ComputeMaxRoundCount(bool isAmbush, int unitCount, Func<int, int> configGetValueFor) =>
        isAmbush ? BattleTacticalExplainability.AmbushMaxRoundCount : configGetValueFor(Math.Max(2, unitCount)) * 3;

    private static bool CanRangedRetaliate(
        bool attackerIsMaritime,
        bool attackerIsEmbarked,
        bool defenderIsMaritime,
        bool defenderIsEmbarked,
        bool defenderIsRanged,
        bool detectedAndAlive,
        int attackFailureFlags,
        int rangedFailureFlags,
        bool baseCanRetaliate)
    {
        bool attackerEligible = attackerIsMaritime || attackerIsEmbarked;
        bool defenderEligible = defenderIsMaritime || defenderIsEmbarked;
        return baseCanRetaliate &&
               defenderIsRanged &&
               attackerEligible &&
               defenderEligible &&
               detectedAndAlive &&
               attackFailureFlags == 0 &&
               rangedFailureFlags == 0;
    }

    private static bool CanSpawnSiegeEngine(
        bool attackerInWater,
        bool hasBestSiegeDef,
        int worksStock,
        int unitCost,
        int unitsCount,
        int maxSize) =>
        !attackerInWater && hasBestSiegeDef && worksStock >= unitCost && unitsCount + 1 <= maxSize;

    private static bool CanCoastalSortie(
        bool waitingForBesiegerFirstAction,
        bool attackerInWater,
        bool hasBestNavalTransport,
        bool hasMilitiaOrEmbarkedOrSeafaring) =>
        !waitingForBesiegerFirstAction &&
        (!attackerInWater || (hasBestNavalTransport && hasMilitiaOrEmbarkedOrSeafaring));

    private static void AssertPin(ScenarioPlan plan, string title, string sha, int turn, string name)
    {
        Assert(plan.SourceTitle == title &&
               plan.SourceFile != null &&
               plan.SourceFile.EndsWith("/" + title + ".ctr", StringComparison.Ordinal) &&
               string.Equals(plan.SourceSha256, sha, StringComparison.OrdinalIgnoreCase) &&
               plan.SourceTurn == turn && plan.TargetTurn == turn && plan.SeatCount == 4,
            $"{name} must pin exact {title} (T{turn}) hash and 4-seat contract.");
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
        if (!condition) throw new InvalidOperationException("MR13 assertion failed: " + message);
    }
}
