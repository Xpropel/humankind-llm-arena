using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-10 Gamma verification suite (Block B — Observer/WebDashboard Battle Replay Parity,
/// mr09_t92 verified hash, mr10_t93 full manual battle replay spec, and manuals/03 sync):
/// - WatchBattle nullable replay parity properties with JsonIgnore(WhenWritingNull) and zero fabricated 0s.
/// - WatchFights strict fighting/FoW/stealth/allowlist gating and fail-closed null semantics.
/// - tools/Observer/record_watch.py battle parity for MaximumRoundCount, BattleArenaConfigKind, and VictoryType.
/// - mr09_t92 verified auto-save 1451 hash and mr10_t93 strict ScenarioPlan validation.
/// - manuals/00..06 <= 807 chars/line with MR-10 Regular/overlap/sight.Visible and AutoAckBattleResult/ack tokens.
/// </summary>
public static class MR10ManualBattleClosedLoopTests
{
    private const string T92SavePath = "fixtures/private-scenarios/saves/auto-save 1451.ctr";
    private const string T92Sha256 = "929D17C025B75E54832978FA70495409CD5142561BD76FD68A23FCE85DAC1EE6";
    private const string T93SavePath = "fixtures/private-scenarios/saves/auto-save 1452.ctr";
    private const string T93Sha256 = "ae77b3afa3848b172ea7e7a26e8c9c20e6dce2012e4726fbb3ce7719fe783fbf";

    private sealed record WatchBattleParitySample(
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? BattleArenaConfigKind = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        int? VisibleStealthUnitCount = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        int? MaximumRoundCount = null);

    public static void Register(Action<string, Action> run)
    {
        run("MR10-Gamma-1: WatchBattle nullable battle replay parity omits nulls, gates FoW/stealth, and avoids fabricated zeros", () =>
        {
            var camel = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

            string nullJson = JsonSerializer.Serialize(new WatchBattleParitySample(), camel);
            using (var nullDoc = JsonDocument.Parse(nullJson))
            {
                var obj = nullDoc.RootElement;
                Assert(!obj.TryGetProperty("battleArenaConfigKind", out _) &&
                       !obj.TryGetProperty("visibleStealthUnitCount", out _) &&
                       !obj.TryGetProperty("maximumRoundCount", out _),
                    $"Null WatchBattle parity fields must be omitted by JsonIgnore(WhenWritingNull), got {nullJson}.");
            }

            string zeroStealthJson = JsonSerializer.Serialize(
                new WatchBattleParitySample("Ground", 0, 12), camel);
            using (var fullDoc = JsonDocument.Parse(zeroStealthJson))
            {
                var obj = fullDoc.RootElement;
                Assert(obj.GetProperty("battleArenaConfigKind").GetString() == "Ground" &&
                       obj.GetProperty("visibleStealthUnitCount").GetInt32() == 0 &&
                       obj.GetProperty("maximumRoundCount").GetInt32() == 12,
                    $"Observed WatchBattle parity fields must serialize exact camelCase values, got {zeroStealthJson}.");
            }

            string root = FindRepoRoot();
            string watchFrame = File.ReadAllText(
                Path.Combine(root, "src", "HumankindArena.WebDashboard", "Watch", "WatchFrame.cs"), Encoding.UTF8);
            int battleStart = watchFrame.IndexOf("internal sealed record WatchBattle(", StringComparison.Ordinal);
            Assert(battleStart >= 0, "WatchBattle record declaration not found in WatchFrame.cs.");
            int bodyStart = watchFrame.IndexOf('{', battleStart);
            Assert(bodyStart > battleStart, "WatchBattle record opening brace not found in WatchFrame.cs.");
            int depth = 0;
            int battleEnd = -1;
            for (int idx = bodyStart; idx < watchFrame.Length; idx++)
            {
                if (watchFrame[idx] == '{') depth++;
                else if (watchFrame[idx] == '}' && --depth == 0) { battleEnd = idx; break; }
            }
            Assert(battleEnd > bodyStart, "WatchBattle record closing brace not found in WatchFrame.cs.");
            string battleDecl = watchFrame.Substring(battleStart, battleEnd - battleStart + 1);

            string ignoreAttr =
                "[System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]";
            foreach (string prop in new[]
            {
                "public string? BattleArenaConfigKind {get;init;}",
                "public int? VisibleStealthUnitCount {get;init;}",
                "public int? MaximumRoundCount {get;init;}"
            })
            {
                int propIdx = battleDecl.IndexOf(prop, StringComparison.Ordinal);
                Assert(propIdx > 0, $"WatchBattle missing '{prop}'.");
                string prefix = battleDecl.Substring(0, propIdx);
                int lastAttr = prefix.LastIndexOf(ignoreAttr, StringComparison.Ordinal);
                Assert(lastAttr >= 0 && prefix.Substring(lastAttr + ignoreAttr.Length).Trim().Length == 0,
                    $"WatchBattle property '{prop}' must be immediately preceded by JsonIgnore(WhenWritingNull).");
            }

            string watchFights = File.ReadAllText(
                Path.Combine(root, "src", "HumankindArena.WebDashboard", "Watch", "WatchFights.cs"), Encoding.UTF8);
            string[] requiredFightsTokens =
            {
                "ArenaConfigKind(JsonElement row)",
                "\"Ambush\"=>\"Ambush\"",
                "\"NavalHighRange\"=>\"NavalHighRange\"",
                "\"NavalLowRange\"=>\"NavalLowRange\"",
                "\"Ground\"=>\"Ground\"",
                "CountVisibleStealthUnits(JsonElement b,bool fighting,string state,HashSet<int> sightOnlyTiles)",
                "if(!fighting || b.Get(\"BattleUnits\").ValueKind!=JsonValueKind.Array)return null;",
                "if(u.Flag(\"IsVisibleToViewer\")!=true)continue;",
                "bool tileVisible=battleSightOnly?sightOnlyTiles.Contains(tile):visible.Contains(tile);",
                "if(u.Flag(\"IsStealthUnit\") is not bool isStealth)return null;",
                "return eligible>0?stealth:null;",
                "int? maximumRoundCount=fighting?WatchJson.NonNegative(b.Int(\"MaximumRoundCount\")):null;",
                "string? battleArenaConfigKind=fighting?ArenaConfigKind(b):null;",
                "BattleArenaConfigKind=battleArenaConfigKind,",
                "VisibleStealthUnitCount=visibleStealthUnitCount,",
                "MaximumRoundCount=maximumRoundCount"
            };
            foreach (string token in requiredFightsTokens)
            {
                Assert(watchFights.Contains(token, StringComparison.Ordinal),
                    $"WatchFights.cs missing required replay/FoW guard '{token}'.");
            }
        });

        run("MR10-Gamma-2: tools/Observer/Src/RecordWatchCore.cs preserves VictoryType, MaximumRoundCount, and BattleArenaConfigKind fail-closed", () =>
        {
            string root = FindRepoRoot();
            string script = File.ReadAllText(
                Path.Combine(root, "tools", "Observer", "Src", "RecordWatchCore.cs"), Encoding.UTF8);
            string[] requiredObserverTokens =
            {
                "ArenaConfigKinds = new(StringComparer.Ordinal)",
                "BattleTokenRegex = new(@\"^[A-Za-z][A-Za-z0-9_]{0,63}\\z\"",
                "bool sameParticipant = owner != null &&",
                "if (!isPublicPin && sameParticipant)",
                "dto[\"MaximumRoundCount\"] = ObserverJson.IsExactInt(rawMax, out long rm) && rm >= 0 ? JsonValue.Create(rm) : (JsonNode?)null;",
                "dto[\"BattleArenaConfigKind\"] = rawKind != null && ArenaConfigKinds.Contains(rawKind) ? JsonValue.Create(rawKind) : (JsonNode?)null;",
                "dto[\"VictoryType\"] = rawVic != null && BattleTokenRegex.IsMatch(rawVic) ? JsonValue.Create(rawVic) : (JsonNode?)null;",
                "dto[\"MaximumRoundCount\"] = null;",
                "dto[\"BattleArenaConfigKind\"] = null;",
                "dto[\"VictoryType\"] = null;"
            };
            foreach (string token in requiredObserverTokens)
            {
                Assert(script.Contains(token, StringComparison.Ordinal),
                    $"RecordWatchCore.cs missing required battle replay parity guard '{token}'.");
            }
        });

        run("MR10-Gamma-3: mr09_t92 verified hash and mr10_t93 full manual battle replay validate under strict ScenarioPlan", () =>
        {
            string root = FindRepoRoot();

            string t92Path = Path.Combine(root, "docs", "mr09_scenarios", "mr09_t92_manual_battle_state17_ack137.json");
            using (var t92Doc = ScenarioPlan.Read(t92Path))
            {
                var t92 = JsonSerializer.Deserialize<ScenarioPlan>(t92Doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(t92 != null, "mr09_t92 deserialized to null.");
                t92!.Validate();
                Assert(t92.SourceTitle == "auto-save 1451" &&
                       t92.SourceFile == T92SavePath &&
                       string.Equals(t92.SourceSha256, T92Sha256, StringComparison.OrdinalIgnoreCase) &&
                       t92.SourceTurn == 92 && t92.TargetTurn == 92 && t92.SeatCount == 4 &&
                       t92.Players != null && t92.Players.ManualBattles &&
                       t92.Players.Seats.SequenceEqual(new[] { 0, 2 }) && t92.Players.Turns == 2,
                    "mr09_t92 must pin verified auto-save 1451 SHA-256 and manual battle config.");
            }

            string t93Path = Path.Combine(root, "docs", "mr10_scenarios", "mr10_t93_full_manual_battle_replay.json");
            Assert(File.Exists(t93Path), "docs/mr10_scenarios/mr10_t93_full_manual_battle_replay.json must exist.");
            using (var t93Doc = ScenarioPlan.Read(t93Path))
            {
                var t93 = JsonSerializer.Deserialize<ScenarioPlan>(t93Doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(t93 != null, "mr10_t93 deserialized to null.");
                t93!.Validate();
                Assert(t93.SourceTitle == "auto-save 1452" &&
                       t93.SourceFile == T93SavePath &&
                       string.Equals(t93.SourceSha256, T93Sha256, StringComparison.OrdinalIgnoreCase) &&
                       t93.SourceTurn == 93 && t93.TargetTurn == 93 && t93.SeatCount == 4 &&
                       t93.Players != null && t93.Players.ManualBattles &&
                       t93.Players.Seats.SequenceEqual(new[] { 0, 2 }) && t93.Players.Turns == 2 &&
                       t93.Require.Any(r => r.Seat == 0 && r.Alive == true && r.InBattle == true &&
                           r.BattlePhase == "ContenderRound" && r.BattleRound == 3 && r.AtWarWith.SequenceEqual(new[] { 2 })) &&
                       t93.Require.Any(r => r.Seat == 2 && r.Alive == true && r.InBattle == true &&
                           r.BattlePhase == "ContenderRound" && r.BattleRound == 3 && r.AtWarWith.SequenceEqual(new[] { 0 })),
                    "mr10_t93 must pin verified auto-save 1452 SHA-256, T93, ManualBattles=true, and ContenderRound round 3.");
            }
        });

        run("MR10-Gamma-4: manuals/00..06 stay <= 807 chars/line and manuals/03 documents Regular, overlap, and AutoAckBattleResult/ack", () =>
        {
            string root = FindRepoRoot();
            string manualsDir = Path.Combine(root, "manuals");
            string[] files = Directory.GetFiles(manualsDir, "0*.md")
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
            Assert(files.Length == 7, $"Expected 7 manuals (00..06), found {files.Length}.");

            foreach (string path in files)
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                int maxLen = lines.Length > 0 ? lines.Max(l => l.Length) : 0;
                Assert(maxLen <= 807, $"{Path.GetFileName(path)} max line length {maxLen} exceeds 807-char cap.");
            }

            string m03 = File.ReadAllText(
                Path.Combine(manualsDir, "03_military_movement_and_combat_commander.md"), Encoding.UTF8);
            string[] requiredTokens =
            {
                "BattleTileTypeFlag.Regular",
                "bit 1",
                "plain/open tile",
                "overlap per hex",
                "sight.Visible",
                "AutoAckBattleResult=false",
                "AutoAckBattleResult=true",
                "AutoAckBattleResultDelayMs",
                "battle_command(action=\"ack\")",
                "ResultAcknowledge (17)",
                "Order 137",
                "NavalLowRange"
            };
            foreach (string token in requiredTokens)
            {
                Assert(m03.Contains(token, StringComparison.Ordinal),
                    $"manuals/03 missing MR-10 token '{token}'.");
            }
        });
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
        if (!condition)
            throw new InvalidOperationException("MR10 assertion failed: " + message);
    }
}
