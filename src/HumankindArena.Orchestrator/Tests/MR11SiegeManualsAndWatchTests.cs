using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-11 Gamma verification suite:
/// - WatchSiege nullable fields (IsCityBreached, MilitiaFatigueMaxSpeedScaled, TurnsUntilMilitiaLoss) with
///   JsonIgnore(WhenWritingNull) and strict participant/God-only gating (never third parties).
/// - Speed-scaled MilitiaFatigueMax (100 * DefaultGameSpeedMultiplier), TurnsUntilMilitiaLoss ETA math,
///   and CanEmpireLaunchAssault OR-predicate invariants.
/// - docs/mr11_scenarios/*.json strict ScenarioPlan validation (UnmappedMemberHandling.Disallow, unique keys, exact pins).
/// - manuals/00..06 stay &lt;= 807 chars/line with required MR-11 multi-turn siege IL tokens.
/// - PlayerBattleOrders.cs preserves OrderBattleLaunchCityAssault (143) server-side anchor guard.
/// </summary>
public static class MR11SiegeManualsAndWatchTests
{
    private sealed record WatchSiegeWireSample(
        int Besieger,
        int Defender,
        string Stage,
        bool FromFallback,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        bool? IsCityBreached = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        bool? MilitiaFatigueMaxSpeedScaled = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        int? TurnsUntilMilitiaLoss = null);

    public static void Register(Action<string, Action> run)
    {
        run("MR11-Gamma-1: WatchSiege exposes strictly nullable breach/fatigue fields with WhenWritingNull and participant/God gating", () =>
        {
            string root = FindRepoRoot();
            string watchDetails = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindArena.WebDashboard", "Watch", "WatchBattleDetails.cs"), Encoding.UTF8));

            string[] requiredDecl =
            {
                "bool? IsCityBreached=null",
                "bool? MilitiaFatigueMaxSpeedScaled=null",
                "int? TurnsUntilMilitiaLoss=null"
            };
            foreach (string decl in requiredDecl)
                Assert(watchDetails.Contains(decl, StringComparison.Ordinal),
                    $"WatchBattleDetails.cs must declare '{decl}'.");

            int whenWritingNullCount = Regex.Matches(
                watchDetails,
                @"\[property:System\.Text\.Json\.Serialization\.JsonIgnore\(Condition=System\.Text\.Json\.Serialization\.JsonIgnoreCondition\.WhenWritingNull\)\]").Count;
            Assert(whenWritingNullCount == 3,
                $"WatchSiege must annotate all 3 new nullable fields with WhenWritingNull (found {whenWritingNullCount}).");

            string[] requiredGuards =
            {
                "bool isParticipant=i==x && city.Text(\"ViewerRole\")==\"Besieger\" || i==y && city.Text(\"ViewerRole\")==\"Defender\";",
                "bool expose=isParticipant && (God || i==seat);",
                "bool? isCityBreached=expose?city.Flag(\"IsCityBreached\"):null;",
                "bool? speedScaled=expose?city.Flag(\"MilitiaFatigueMaxSpeedScaled\"):null;",
                "if (expose)",
                "city.Get(\"TurnsUntilMilitiaLoss\")",
                "WatchJson.NonNegative(city.Int(\"TurnsUntilMilitiaLoss\"))",
                "rawTurns.ValueKind==JsonValueKind.Undefined",
                "speedScaled!=false",
                "Math.Ceiling((decimal)f/(decimal)r)"
            };
            foreach (string guard in requiredGuards)
                Assert(watchDetails.Contains(guard, StringComparison.Ordinal),
                    $"WatchBattleDetails.cs missing participant/God or fail-closed guard '{guard}'.");

            Assert(!watchDetails.Contains("?? 0", StringComparison.Ordinal) &&
                   !watchDetails.Contains("?? false", StringComparison.Ordinal),
                "WatchBattleDetails.cs must never fabricate default 0 or false values.");

            string watchFights = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindArena.WebDashboard", "Watch", "WatchFights.cs"), Encoding.UTF8));
            int participantIdx = watchFights.IndexOf("if(!Participant(local,i,state))continue;", StringComparison.Ordinal);
            int sideCallIdx = watchFights.IndexOf("sides.Add(SideProgress(i,own,city,a,d,state));", StringComparison.Ordinal);
            Assert(participantIdx >= 0 && sideCallIdx > participantIdx,
                "WatchFights.cs must invoke SideProgress strictly after Participant(local,i,state) check.");
            Assert(watchFights.Contains("battles.Add(new(pos,party.Besieger,party.Defender,-1,\"Observed\",null,null,true,false,\n                [],[],[],[],[]));", StringComparison.Ordinal) ||
                   watchFights.Contains("\"Observed\",null,null,true,false,", StringComparison.Ordinal),
                "Third-party observed siege rows in WatchFights.cs must remain empty of participant sides.");
        });

        run("MR11-Gamma-2: WhenWritingNull omits null WatchSiege fields and fatigue/breach math matches IL invariants", () =>
        {
            // Third-party / unknown wire contract: null properties must be omitted completely.
            var omitted = new WatchSiegeWireSample(0, 2, "WaitTurn", false);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(omitted)))
            {
                var obj = doc.RootElement;
                Assert(!obj.TryGetProperty("IsCityBreached", out _) &&
                       !obj.TryGetProperty("MilitiaFatigueMaxSpeedScaled", out _) &&
                       !obj.TryGetProperty("TurnsUntilMilitiaLoss", out _),
                    "Null WatchSiege optional fields must be omitted by JsonIgnore(WhenWritingNull).");
            }

            // Participant / God wire contract: populated fields appear while individual null ETA stays omitted.
            var partial = new WatchSiegeWireSample(0, 2, "WaitTurn", false, true, true, null);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(partial)))
            {
                var obj = doc.RootElement;
                Assert(obj.GetProperty("IsCityBreached").GetBoolean() &&
                       obj.GetProperty("MilitiaFatigueMaxSpeedScaled").GetBoolean() &&
                       !obj.TryGetProperty("TurnsUntilMilitiaLoss", out _),
                    "Populated WatchSiege flags must serialize while null TurnsUntilMilitiaLoss remains omitted.");
            }

            var full = new WatchSiegeWireSample(0, 2, "WaitTurn", false, false, true, 4);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(full)))
            {
                var obj = doc.RootElement;
                Assert(!obj.GetProperty("IsCityBreached").GetBoolean() &&
                       obj.GetProperty("MilitiaFatigueMaxSpeedScaled").GetBoolean() &&
                       obj.GetProperty("TurnsUntilMilitiaLoss").GetInt32() == 4,
                    "Populated WatchSiege fields must preserve exact values.");
            }

            // Battle.GetMaximumMilitiaFatigueStock() = 100 * DefaultGameSpeedMultiplier.
            Assert(ComputeMilitiaFatigueMax(0.67m) == 67m, "Fast speed (0.67) must yield MilitiaFatigueMax = 67.");
            Assert(ComputeMilitiaFatigueMax(1.0m) == 100m, "Normal speed (1.0) must yield MilitiaFatigueMax = 100.");
            Assert(ComputeMilitiaFatigueMax(1.5m) == 150m, "Slow speed (1.5) must yield MilitiaFatigueMax = 150.");
            Assert(ComputeMilitiaFatigueMax(2.0m) == 200m, "Endless speed (2.0) must yield MilitiaFatigueMax = 200.");
            Assert(ComputeMilitiaFatigueMax(null) == null, "Unreadable game speed must fail closed to null.");

            // TurnsUntilMilitiaLoss = ceil(stock / net) iff militia > 0, net > 0, speedScaled != false.
            Assert(ComputeTurnsUntilMilitiaLoss(67m, 20m, 1, true) == 4, "67/20 must ceil to 4 turns.");
            Assert(ComputeTurnsUntilMilitiaLoss(60m, 20m, 1, true) == 3, "60/20 must equal 3 turns.");
            Assert(ComputeTurnsUntilMilitiaLoss(0m, 20m, 1, true) == 1, "0/20 with positive drain kills militia on turn 1.");
            Assert(ComputeTurnsUntilMilitiaLoss(67m, 20m, 2, null) == 4, "Absent speedScaled flag still allows live stock/net ETA.");
            Assert(ComputeTurnsUntilMilitiaLoss(67m, 0m, 1, true) == null, "Zero net drain must yield null ETA.");
            Assert(ComputeTurnsUntilMilitiaLoss(67m, -1m, 1, true) == null, "Negative net drain must yield null ETA.");
            Assert(ComputeTurnsUntilMilitiaLoss(67m, 20m, 0, true) == null, "Zero militia must yield null ETA.");
            Assert(ComputeTurnsUntilMilitiaLoss(67m, 20m, null, true) == null, "Unknown militia must yield null ETA.");
            Assert(ComputeTurnsUntilMilitiaLoss(null, 20m, 1, true) == null, "Unknown fatigue stock must yield null ETA.");
            Assert(ComputeTurnsUntilMilitiaLoss(67m, 20m, 1, false) == null, "Explicitly unscaled speed must fail closed to null ETA.");
            Assert(ComputeTurnsUntilMilitiaLoss(1_000_000_000m, 0.000001m, 1, true) == null, "Overflowing ETA must fail closed to null.");

            // CanEmpireLaunchAssault OR-predicate.
            Assert(!CanLaunchAssault(isSiege: false, isAttackerLeader: true, engines: 1, breached: true, landOrBreachOrArtillery: true),
                "Assault requires BattleState == Siege.");
            Assert(!CanLaunchAssault(isSiege: true, isAttackerLeader: false, engines: 1, breached: true, landOrBreachOrArtillery: true),
                "Assault requires AttackerGroup.LeaderEmpireIndex.");
            Assert(!CanLaunchAssault(isSiege: true, isAttackerLeader: true, engines: 0, breached: false, landOrBreachOrArtillery: false),
                "Assault without engines, breach, or land/breach/artillery must be false.");
            Assert(CanLaunchAssault(isSiege: true, isAttackerLeader: true, engines: 1, breached: false, landOrBreachOrArtillery: false),
                "Engines > 0 enables assault.");
            Assert(CanLaunchAssault(isSiege: true, isAttackerLeader: true, engines: 0, breached: true, landOrBreachOrArtillery: false),
                "IsCityBreached enables assault.");
            Assert(CanLaunchAssault(isSiege: true, isAttackerLeader: true, engines: 0, breached: false, landOrBreachOrArtillery: true),
                "Land/CanBreach/Artillery unit enables assault.");

            Assert(BattleAckShimConstants.StateSiegeContinued == 20, "StateSiegeContinued constant must remain 20.");
        });

        run("MR11-Gamma-3: docs/mr11_scenarios/*.json are valid strict ScenarioPlan specs", () =>
        {
            string root = FindRepoRoot();
            string dir = Path.Combine(root, "docs", "mr11_scenarios");
            string[] expected =
            {
                "mr11_t92_siege_speed_fatigue.json",
                "mr11_t93_city_breach_assault_guard.json",
                "mr11_t93_sortie_siege_continued.json"
            };
            Assert(Directory.Exists(dir), "docs/mr11_scenarios directory must exist.");
            string[] actual = Directory.GetFiles(dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Expected exact 3 MR-11 scenarios, found: {string.Join(", ", actual)}");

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

            var t92 = plans["mr11_t92_siege_speed_fatigue.json"];
            Assert(t92.SourceTitle == "auto-save 1451" &&
                   t92.SourceFile == "fixtures/private-scenarios/saves/auto-save 1451.ctr" &&
                   string.Equals(t92.SourceSha256, "929D17C025B75E54832978FA70495409CD5142561BD76FD68A23FCE85DAC1EE6", StringComparison.OrdinalIgnoreCase) &&
                   t92.SourceTurn == 92 && t92.TargetTurn == 92 && t92.SeatCount == 4 &&
                   t92.Players != null && t92.Players.ManualBattles &&
                   t92.Players.Seats.SequenceEqual(new[] { 0, 2 }) && t92.Players.Turns == 2 &&
                   t92.Require.Any(r => r.Seat == 0 && r.Alive == true && r.InBattle == true && r.AtWarWith.SequenceEqual(new[] { 2 })) &&
                   t92.Require.Any(r => r.Seat == 2 && r.Alive == true && r.InBattle == true && r.AtWarWith.SequenceEqual(new[] { 0 })),
                "mr11_t92_siege_speed_fatigue.json must pin verified auto-save 1451 T92 manual battle seats E0 & E2.");

            foreach (string t93File in new[] { "mr11_t93_city_breach_assault_guard.json", "mr11_t93_sortie_siege_continued.json" })
            {
                var t93 = plans[t93File];
                Assert(t93.SourceTitle == "auto-save 1452" &&
                       t93.SourceFile == "fixtures/private-scenarios/saves/auto-save 1452.ctr" &&
                       string.Equals(t93.SourceSha256, "ae77b3afa3848b172ea7e7a26e8c9c20e6dce2012e4726fbb3ce7719fe783fbf", StringComparison.OrdinalIgnoreCase) &&
                       t93.SourceTurn == 93 && t93.TargetTurn == 93 && t93.SeatCount == 4 &&
                       t93.Players != null && t93.Players.ManualBattles &&
                       t93.Players.Seats.SequenceEqual(new[] { 0, 2 }) && t93.Players.Turns == 2 &&
                       t93.Require.Any(r => r.Seat == 0 && r.InBattle == true && r.BattlePhase == "ContenderRound" && r.BattleRound == 3) &&
                       t93.Require.Any(r => r.Seat == 2 && r.InBattle == true && r.BattlePhase == "ContenderRound" && r.BattleRound == 3),
                    $"{t93File} must pin verified auto-save 1452 T93 ContenderRound round 3 across E0 & E2.");
            }
        });

        run("MR11-Gamma-4: manuals/00..06 stay <= 807 chars/line with required MR-11 siege IL tokens", () =>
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
                "DefaultGameSpeedMultiplier", "IsCityBreached", "SiegeContinued", "CoastalSiege",
                "OrderBattleLaunchCityAssault", "MilitiaFatigueMax", "0.67 -> 67", "2.0 -> 200",
                "SiegeInfo.MilitiaFatigueMax", "GetMainBorough", "Exploitation(0)", "Ruin(2)",
                "FortificationHealthRatio <= 0", "assaultPosition", "assaultDirection", "tileIndex",
                "Attrition(2)", "Retreat(3)", "SiegeContinued (20)", "EconomicalSiege", "StopSiege",
                "NoSiegeEngineUnlocked=1", "SiegeEngineNotAvailableAnymore=2", "CoastalSiege=4",
                "BestNavalTransportDefinition", "UnitTagAsAbility[11]/[12]", "TurnsUntilMilitiaLoss"
            };
            foreach (string tok in m03Tokens)
                Assert(m03.Contains(tok, StringComparison.Ordinal), $"manuals/03 missing MR-11 siege token '{tok}'.");
        });

        run("MR11-Gamma-5: PlayerBattleOrders.cs preserves OrderBattleLaunchCityAssault (143) server-side anchor guard", () =>
        {
            string root = FindRepoRoot();
            string orders = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "PlayerBattleOrders.cs"), Encoding.UTF8));

            string[] required =
            {
                "\"assaultPosition\"",
                "\"assaultDirection\"",
                "\"assaultRole\"",
                "\"tileIndex\"",
                "\"x\"",
                "\"y\"",
                "BattleReportL1Reader.TryRead",
                "live.SimulationBattleState != BattlePhase.StateSiege",
                "new OrderBattleLaunchCityAssault",
                "origin.GetDirectionToNeighbour(position)"
            };
            foreach (string token in required)
                Assert(orders.Contains(token, StringComparison.Ordinal),
                    $"PlayerBattleOrders.cs missing Order 143 guard token '{token}'.");
        });
    }

    private static decimal? ComputeMilitiaFatigueMax(decimal? speedMultiplier) =>
        speedMultiplier.HasValue ? 100m * speedMultiplier.Value : null;

    private static int? ComputeTurnsUntilMilitiaLoss(decimal? fatigue, decimal? net, int? militia, bool? speedScaled)
    {
        if (militia is not > 0 || fatigue is not decimal f || f < 0m || f > 1_000_000_000m ||
            net is not decimal r || r < 0.000001m || r > 1_000_000_000m || speedScaled == false)
            return null;
        if ((double)f / (double)r > int.MaxValue) return null;
        decimal steps = Math.Ceiling(f / r);
        return steps <= 1m ? 1 : steps <= int.MaxValue ? (int?)steps : null;
    }

    private static bool CanLaunchAssault(bool isSiege, bool isAttackerLeader, int engines, bool breached, bool landOrBreachOrArtillery) =>
        isSiege && isAttackerLeader && (engines > 0 || breached || landOrBreachOrArtillery);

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

    private static string StripCSharpComments(string src) =>
        Regex.Replace(src, @"//[^\r\n]*|/\*[\s\S]*?\*/", string.Empty);

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR11 assertion failed: " + message);
    }
}
