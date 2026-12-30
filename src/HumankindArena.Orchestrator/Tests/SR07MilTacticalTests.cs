using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-07 Military &amp; Tactical Combat tests:
/// - R18: army_cursor_preview / army_cursor_order accept omitted, null, -1, OR a live-visible hex adjacent to dest,
///   failing closed on fogged, out-of-bounds, equal-to-target, negative (&lt; -1), or non-adjacent penultimate values.
/// - N02: ZeroRenderBattleAckShim.Telemetry records per-(BattleGUID, OrderUID, Phase, Round) initial/retry counts
///   and elapsed intervals while keeping ZeroRenderBattleAckShim.cs &lt;= 960L and preserving MR05/MR07/MR11/MR12 pins.
/// </summary>
public static class SR07MilTacticalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR07-1 (R18): ArmyCursorScope, ArmyCursorWire, and ArmyCursorCommands allow visible adjacent penultimate and fail closed otherwise", () =>
        {
            const int seat = 0, w = 10, h = 10, origin = 0;
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = seat, Turn = 150, SandboxFrame = 500,
                    GameId = "sr07-mil-game", LoadId = "sr07-mil-load",
                    BridgeVersion = ArenaRelease.Current,
                    WorldWidth = w, WorldHeight = h, WorldWrap = false,
                    NumberOfMajorEmpires = 4, IsAlive = true
                },
                UnavailableSections = new List<string>()
            };
            view.Map.HexTilesIncluded = true;
            for (int row = 0; row < 2; row++)
            {
                for (int col = 0; col < 6; col++)
                {
                    int ti = row * w + col;
                    view.Map.ExploredHexTiles.Add(new HexTileCompleteState
                    {
                        TileIndex = ti, Column = col, Row = row,
                        VisibilityState = ti == 3 ? "ExploredFogged" : "LiveVisible"
                    });
                }
            }
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 11UL, OwnerEmpireIndex = seat, TileIndex = origin, Column = 0, Row = 0,
                IsLocked = false, UnitsTotalCount = 3,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 7UL },
                    new() { UnitGuid = 8UL },
                    new() { UnitGuid = 9UL }
                }
            });

            Dictionary<string, string> Args(string cursor, string units, string? pen = null)
            {
                var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["cursor"] = cursor, ["armyId"] = "11", ["units"] = units, ["x"] = "2", ["y"] = "0", ["ranged"] = "false"
                };
                if (pen != null) d["penultimate"] = pen;
                return d;
            }

            // (a) Omitted, -1, and live-visible adjacent tile 1 ((1,0) -> dest (2,0)) succeed for Move (split) and Ransack.
            foreach (var (cursor, units) in new[] { ("Move", "7,8"), ("Ransack", "7,8,9") })
            {
                Assert(ArmyCursorCommands.Read(Args(cursor, units, null), view, false, out var qOmit) == null && qOmit?.Penultimate == null,
                    $"{cursor} with omitted penultimate must pass.");
                Assert(ArmyCursorCommands.Read(Args(cursor, units, "-1"), view, false, out var qAuto) == null && qAuto?.Penultimate == -1,
                    $"{cursor} with penultimate=-1 must pass.");
                Assert(ArmyCursorCommands.Read(Args(cursor, units, "1"), view, false, out var qAdj) == null && qAdj?.Penultimate == 1,
                    $"{cursor} with live-visible adjacent penultimate=1 must pass.");

                var submitArgs = Args(cursor, units, "1");
                submitArgs["acceptConditions"] = "None";
                var (ordErr, cmd) = ArmyCursorCommands.Order("sr07-ord", submitArgs, view);
                Assert(ordErr == null && cmd != null && cmd.Parameters["penultimate"] == "1" &&
                       ArmyCursorCommands.Bound(cmd, view)?.Penultimate == 1,
                    $"{cursor} Order/Bound must round-trip adjacent penultimate=1 (err={ordErr}).");
            }

            // (b) Fogged adjacent tile 3 fails closed.
            string? fogErr = ArmyCursorCommands.Read(Args("Move", "7,8", "3"), view, false, out _);
            Assert(fogErr != null && fogErr.Contains("ERROR [CursorSelection]", StringComparison.Ordinal),
                $"Fogged adjacent penultimate=3 must fail closed (got {fogErr}).");

            // (c) Non-adjacent visible tile 0 (distance 2) and tile 5 (distance 3) fail closed.
            Assert(ArmyCursorCommands.Read(Args("Move", "7,8", "0"), view, false, out _) != null,
                "Non-adjacent visible penultimate=0 must fail closed.");
            Assert(ArmyCursorCommands.Read(Args("Move", "7,8", "5"), view, false, out _) != null,
                "Non-adjacent visible penultimate=5 must fail closed.");

            // (d) Equal-to-dest (2), out-of-bounds (150), and < -1 (-2) fail closed.
            Assert(ArmyCursorCommands.Read(Args("Move", "7,8", "2"), view, false, out _) != null,
                "penultimate equal to target must fail closed.");
            Assert(ArmyCursorCommands.Read(Args("Move", "7,8", "150"), view, false, out _) != null,
                "Out-of-bounds penultimate must fail closed.");
            Assert(ArmyCursorCommands.Read(Args("Move", "7,8", "-2"), view, false, out _) != null,
                "penultimate < -1 must fail closed.");

            // (e) Bridge ArmyCursor.cs & tool schema updated cleanly.
            string root = FindRepoRoot();
            string bridgeSrc = ReadRepo(root, "src/HumankindLLMBridge/Orders/ArmyCursor.cs");
            string toolDefs = ReadRepo(root, "src/HumankindArena.Orchestrator/Tools/Catalog/MilitaryAndCombatToolDefs.cs");
            Assert(bridgeSrc.Contains("VisibleRouteTile(src.Viewer,select.Penultimate.Value)", StringComparison.Ordinal) &&
                   bridgeSrc.Contains("expectedPenultimate < NativeUnsetPenultimateTile", StringComparison.Ordinal) &&
                   !toolDefs.Contains("must be -1", StringComparison.Ordinal),
                "Bridge ArmyCursor.cs and MilitaryAndCombatToolDefs.cs must reflect R18 penultimate validation.");
        });

        run("SR07-2 (N02): ZeroRenderBattleAckShim records per-(BattleGUID, OrderUID, Phase, Round) telemetry and stays <= 960L", () =>
        {
            string root = FindRepoRoot();
            string shim = ReadRepo(root, "src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs");
            string tel = ReadRepo(root, "src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.Telemetry.cs");
            Assert(shim.Contains("internal static partial class ZeroRenderBattleAckShim", StringComparison.Ordinal) &&
                   shim.Contains("ResetOrder153Telemetry();", StringComparison.Ordinal) &&
                   shim.Contains("RecordOrder153Telemetry(item, nowUtcMs, isRetry);", StringComparison.Ordinal) &&
                   shim.Contains("ShimRetryBackoffMs = 3000;", StringComparison.Ordinal) &&
                   shim.Contains("ShimStuckOrderThresholdMs = 20000;", StringComparison.Ordinal) &&
                   shim.Contains("Order 153 retry threshold reached", StringComparison.Ordinal),
                "ZeroRenderBattleAckShim.cs must wire N02 telemetry while preserving MR05/MR07/MR11/MR12 pins.");
            Assert(tel.Contains("Order153TelemetryKey", StringComparison.Ordinal) &&
                   tel.Contains("FirstPostUtcMs", StringComparison.Ordinal) &&
                   tel.Contains("InitialPosts", StringComparison.Ordinal) &&
                   tel.Contains("RetryPosts", StringComparison.Ordinal) &&
                   tel.Contains("LastIntervalMs", StringComparison.Ordinal) &&
                   tel.Contains("MaxIntervalMs", StringComparison.Ordinal) &&
                   tel.Contains("GetOrder153TelemetrySnapshot()", StringComparison.Ordinal) &&
                   tel.Contains("FormatOrder153TelemetrySummary(", StringComparison.Ordinal),
                "ZeroRenderBattleAckShim.Telemetry.cs must expose complete per-uid retry telemetry and summary.");
        });

        run("SR07-3: Modified and created SR-07 files obey line caps, EOL invariants, zero BOM, balanced braces, C# 7.3, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int MaxLines, bool ExpectCrlf, bool CheckCs73)[]
            {
                ("src/PlayerScope/BridgeGuard/ArmyCursorScope.cs", 1000, false, true),
                ("src/PlayerScope/BridgeGuard/ArmyCursorWire.cs", 1000, false, true),
                ("src/HumankindArena.Orchestrator/Tools/ArmyCursorCommands.cs", 1000, false, false),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/MilitaryAndCombatToolDefs.cs", 1000, true, false),
                ("src/HumankindLLMBridge/Orders/ArmyCursor.cs", 1000, false, true),
                ("src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs", 960, false, true),
                ("src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.Telemetry.cs", 200, false, true),
                ("src/HumankindArena.Orchestrator/Tests/ArmyDiagnostic11Tests.cs", 1000, false, false),
                ("src/HumankindArena.Orchestrator/Tests/MR07AckStatsFallbackGateAndBridgeTests.cs", 1000, false, false),
                ("src/HumankindArena.Orchestrator/Tests/SR07MilTacticalTests.cs", 1000, false, false)
            };

            foreach (var (rel, maxLines, expectCrlf, checkCs73) in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    rel + " must not contain a UTF-8 BOM.");
                if (expectCrlf)
                {
                    int crlf = 0, lf = 0;
                    for (int i = 0; i < bytes.Length; i++)
                    {
                        if (bytes[i] == (byte)'\n')
                        {
                            lf++;
                            if (i > 0 && bytes[i - 1] == (byte)'\r') crlf++;
                        }
                    }
                    Assert(lf > 0 && crlf == lf, rel + " must preserve pure CRLF.");
                }
                else
                {
                    Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF.");
                }
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} has {lines} lines (cap {maxLines}).");
                string stripped = StripCommentsAndStrings(raw);
                Assert(CountBraces(stripped) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(stripped, @"catch\s*\{\s*\}"), rel + " must not contain empty catch blocks.");
                Assert(!Regex.IsMatch(stripped, @"\?\?\s*0\b") && !Regex.IsMatch(stripped, @"\?\?\s*int\.MaxValue\b"),
                    rel + " must not contain ?? 0 or ?? int.MaxValue.");
                if (checkCs73)
                {
                    Assert(!Regex.IsMatch(stripped, @"\bis\s+not\b") &&
                           !Regex.IsMatch(stripped, @"\bswitch\s*\{") &&
                           !Regex.IsMatch(stripped, @"(?<![A-Za-z0-9_])new\s*\("),
                        rel + " must stay strict C# 7.3 compatible.");
                }
            }
        });
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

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

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static int CountBraces(string code)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == '{') depth++;
            else if (c == '}') depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR07-MilTactical assertion failed: " + message);
    }
}
