using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-12 Alpha verification suite (Block B — Occupation/Liberate Guard, RansackDamage, MR11 P2-3/P2-4, MP-EMPTY-CATCH Batch #2):
/// 1) liberate_settlement stillCurrent defense-in-depth (OriginalEmpire == null, !IsCapital, Siege == null, CanDetachAllTerritories)
/// 2) RansackTargetPreviewDto.EstimatedRansackDamagePerTurn nullable default &amp; native GetRansackDamage read-only contract
/// 3) FormatSiegeAssaultReason handles SiegeState == "Assault" (MR11 P2-3) while preserving 4-arg compatibility
/// 4) PlayerBattleOrders forbidden coordinate/role key rejection message names offending keys (MR11 P2-3)
/// 5) ZeroRenderBattleAckShim resets _lastBattleGuid/_lastBattleState/_lastBattleStateName/_lastCurrentRound per load (MR11 P2-4)
/// 6) MP-EMPTY-CATCH Batch #2 burn-down (31 sites / 29 allowlist entries across 14 Bridge files) -> CaptureDiagnostics.Unavailable()
/// 7) Strict C# 7.3 / net472 / netstandard2.0 / R28-10 hygiene and &lt;= 1,000L line caps across all MR-12 files
/// </summary>
public static class MR12OccupationAndBridgeCatchTests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    File.Exists(Path.Combine(dir.FullName, "docs", "FallbackAuditAllowlist.json")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repo root.");
        }

        static string StripCommentsAndStrings(string source) =>
            Regex.Replace(
                source,
                @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
                string.Empty,
                RegexOptions.Singleline);

        static string ExtractMethodSlice(string source, string marker, int maxLen = 3500)
        {
            int start = source.IndexOf(marker, StringComparison.Ordinal);
            Assert(start >= 0, $"Could not locate marker '{marker}'.");
            int len = Math.Min(maxLen, source.Length - start);
            return source.Substring(start, len);
        }

        run("MR12-01: liberate_settlement stillCurrent verifies OriginalEmpire==null, !IsCapital, Siege==null, and CanDetachAllTerritories", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "SettlementAndEconomyOrders.cs"));

            int caseIdx = src.IndexOf("case \"liberate_settlement\":", StringComparison.Ordinal);
            Assert(caseIdx > 0, "Missing liberate_settlement case in SettlementAndEconomyOrders.cs.");
            int nextCase = src.IndexOf("case \"change_capital\":", caseIdx, StringComparison.Ordinal);
            Assert(nextCase > caseIdx, "Missing change_capital case boundary after liberate_settlement.");
            string caseBody = src.Substring(caseIdx, nextCase - caseIdx);
            Assert(caseBody.Contains("stillCurrent: () => CanLiberateSettlementCurrent(empireIndex, currentTurn, settlementGuid, detachAll)", StringComparison.Ordinal),
                "liberate_settlement must bind stillCurrent to CanLiberateSettlementCurrent.");

            string helper = ExtractMethodSlice(src, "private static bool CanLiberateSettlementCurrent(", 3200);
            string[] required =
            {
                "CityRead.Locked(",
                "AISnapshots.Game?.Turn != currentTurn",
                "IsOwnSettlementGuid(empireIndex, settlementGuid)",
                "CompleteHumanStateExtractor.OwnsLiveSettlement(simSettlement, simEmpire)",
                "FiLiberateOriginalEmpire",
                "PiLiberateOriginalEmpireEntity",
                "FiLiberateIsCapital",
                "FiLiberateSiege",
                "PiLiberateSiegeEntity",
                "if (detachAll)",
                "MiLiberateCanDetachAllTerritories",
                "Amplitude.Mercury.Simulation.FailureFlags.None",
                "SandboxLegalityAccess.TryGetSettlementAdminLegality(empireIndex, settlementGuid, \"liberate\"",
                "CaptureDiagnostics.Unavailable();"
            };
            foreach (string token in required)
                Assert(helper.Contains(token, StringComparison.Ordinal),
                    $"CanLiberateSettlementCurrent missing required guard token '{token}'.");
        });

        run("MR12-02: EstimatedRansackDamagePerTurn is nullable float defaulting to null and reads native GetRansackDamage strictly", () =>
        {
            var dto = new RansackTargetPreviewDto();
            Assert(dto.EstimatedRansackDamagePerTurn == null,
                "RansackTargetPreviewDto.EstimatedRansackDamagePerTurn must default to null.");
            var prop = typeof(RansackTargetPreviewDto).GetProperty("EstimatedRansackDamagePerTurn");
            Assert(prop != null && prop.PropertyType == typeof(float?),
                "RansackTargetPreviewDto.EstimatedRansackDamagePerTurn must be nullable float?.");

            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.cs"));
            int inspStart = src.IndexOf("private static NativeCombatQueryResponse InspectRansackTargetsPreview(", StringComparison.Ordinal);
            int inspEnd = inspStart >= 0 ? src.IndexOf("private static readonly Type RansackCtrlSimType", inspStart, StringComparison.Ordinal) : -1;
            Assert(inspStart >= 0 && inspEnd > inspStart, "Could not locate InspectRansackTargetsPreview boundaries.");
            string inspect = src.Substring(inspStart, inspEnd - inspStart);
            Assert(inspect.Contains("EstimatedRansackDamagePerTurn = redactUnmetTargetDiplomacy", StringComparison.Ordinal) &&
                   inspect.Contains("TryReadRansackDamagePerTurn(viewer, armyGuid, tile)", StringComparison.Ordinal),
                "InspectRansackTargetsPreview must fail closed to null when target empire is unmet and otherwise invoke TryReadRansackDamagePerTurn.");

            string helper = ExtractMethodSlice(src, "private static float? TryReadRansackDamagePerTurn(", 2600);
            string[] required =
            {
                "RansackArmySimType.IsInstanceOfType(simArmy)",
                "ReferenceEquals(empEntity, simViewer)",
                "unitCount <= 0",
                "MiRansackGetTargetAt.Invoke(null, new object[] { tileIndex })",
                "MiRansackGetDamage.Invoke(null, new object[] { simArmy, simTarget })",
                "NativeValue.Number(fp)",
                "float.IsNaN",
                "float.IsInfinity",
                "CaptureDiagnostics.Unavailable();"
            };
            foreach (string token in required)
                Assert(helper.Contains(token, StringComparison.Ordinal),
                    $"TryReadRansackDamagePerTurn missing required safety token '{token}'.");
            Assert(src.Contains("\"Amplitude.Mercury.Simulation.RansackController\"", StringComparison.Ordinal) &&
                   src.Contains("\"GetRansackTargetAt\"", StringComparison.Ordinal) &&
                   src.Contains("\"GetRansackDamage\"", StringComparison.Ordinal),
                "CombatAndAirPreviews.cs must cache RansackController.GetRansackTargetAt and GetRansackDamage.");
            Assert(!helper.Contains("150", StringComparison.Ordinal) &&
                   !helper.Contains("CombatStrength", StringComparison.Ordinal),
                "TryReadRansackDamagePerTurn must never reimplement combat-strength guessing.");
        });

        run("MR12-03 (MR11 P2-3): FormatSiegeAssaultReason returns active:assault_in_progress on Assault and preserves 4-arg behavior", () =>
        {
            Assert(SiegeSummaryDto.FormatSiegeAssaultReason(false, true, 0, false, "Assault") == "active:assault_in_progress",
                "Assault siege state must report active:assault_in_progress even when canLaunchAssault is false.");
            Assert(SiegeSummaryDto.FormatSiegeAssaultReason(null, false, null, null, "assault") == "active:assault_in_progress",
                "Case-insensitive Assault siege state must report active:assault_in_progress.");
            Assert(SiegeSummaryDto.FormatSiegeAssaultReason(false, true, 0, false, "WaitTurn") == "blocked:no_engines_unbreached_no_land_or_artillery",
                "WaitTurn blocked besieger must preserve exact blocked reason.");
            Assert(SiegeSummaryDto.FormatSiegeAssaultReason(false, false, 0, false, "WaitTurn") == "blocked:not_attacker",
                "WaitTurn defender must preserve blocked:not_attacker.");
            Assert(SiegeSummaryDto.FormatSiegeAssaultReason(true, true, 2, true, "WaitTurn") == "allowed:engines=2+breached",
                "WaitTurn allowed combined reason mismatch.");
            Assert(SiegeSummaryDto.FormatSiegeAssaultReason(null, true, 0, false, null) == null,
                "Null canLaunchAssault with non-Assault state must return null.");
            Assert(SiegeSummaryDto.FormatSiegeAssaultReason(false, true, 0, false) == "blocked:no_engines_unbreached_no_land_or_artillery",
                "4-arg overload must remain binary/source compatible.");
        });

        run("MR12-04 (MR11 P2-3): PlayerBattleOrders names exact forbidden coordinate/role keys in Reject message", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "PlayerBattleOrders.cs"));
            string slice = ExtractMethodSlice(src, "if (key == \"manage_siege\" || key == \"battle_surrender\")", 1600);
            Assert(slice.Contains("forbiddenKeys", StringComparison.Ordinal) &&
                   slice.Contains("string.Join(\", \", forbiddenKeys)", StringComparison.Ordinal) &&
                   slice.Contains("Forbidden parameter(s) for ", StringComparison.Ordinal) &&
                   slice.Contains("return Fail(id, type,", StringComparison.Ordinal),
                "PlayerBattleOrders.cs must name the exact forbidden parameter key(s) in its Fail message.");
            foreach (string key in new[] { "\"assaultPosition\"", "\"assaultDirection\"", "\"assaultRole\"", "\"tileIndex\"", "\"x\"", "\"y\"" })
                Assert(slice.Contains(key, StringComparison.Ordinal),
                    $"PlayerBattleOrders.cs missing forbidden key {key}.");
        });

        run("MR12-05 (MR11 P2-4): ZeroRenderBattleAckShim resets LastBattle* metadata on per-load switch", () =>
        {
            string root = FindRepoRoot();
            string shim = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "ZeroRenderBattleAckShim.cs"));
            int lineCount = shim.Split('\n').Length;
            Assert(lineCount <= 960, $"ZeroRenderBattleAckShim.cs must remain <= 960 lines (got {lineCount}).");

            int resetStart = shim.IndexOf("if (resetOrder153Scope)", StringComparison.Ordinal);
            int resetEnd = resetStart >= 0 ? shim.IndexOf("if (stuckCandidates != null)", resetStart, StringComparison.Ordinal) : -1;
            Assert(resetStart >= 0 && resetEnd > resetStart, "Could not locate resetOrder153Scope boundaries.");
            string resetBlock = shim.Substring(resetStart, resetEnd - resetStart);
            foreach (string token in new[]
                     {
                         "Order153Tracker = new BattleAckOrder153Tracker();",
                         "_order132Count = 0;",
                         "_order134Count = 0;",
                         "_order135Count = 0;",
                         "_order137Count = 0;",
                         "_order138Count = 0;",
                         "_order153Count = 0;",
                         "_state17SeenCount = 0;",
                         "_lastState17SeenUtcMs = null;",
                         "_lastBattleGuid = null;",
                         "_lastBattleState = null;",
                         "_lastBattleStateName = null;",
                         "_lastCurrentRound = null;",
                         "PresentationBattleResultAckGatePatch.ResetLogLatch();"
                     })
            {
                Assert(resetBlock.Contains(token, StringComparison.Ordinal),
                    $"ZeroRenderBattleAckShim.cs reset block missing '{token}'.");
            }
        });

        run("MR12-06: MP-EMPTY-CATCH Batch #2 converts all 31 Bridge catch sites across 14 files to CaptureDiagnostics.Unavailable()", () =>
        {
            string root = FindRepoRoot();
            var expectedCounts = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["src/HumankindLLMBridge/Extractors/BattlePinRetention.cs"] = 2,
                ["src/HumankindLLMBridge/Extractors/BattleVerdictNotice.cs"] = 1,
                ["src/HumankindLLMBridge/Extractors/OwnBattleEligibility.cs"] = 1,
                ["src/HumankindLLMBridge/Extractors/OwnBattleResultHistory.cs"] = 2,
                ["src/HumankindLLMBridge/ManualBattleWait.cs"] = 2,
                ["src/HumankindLLMBridge/OperatorSiegeHooks.cs"] = 1,
                ["src/HumankindLLMBridge/OperatorSiegeWitness.cs"] = 6,
                ["src/HumankindLLMBridge/Orders/BattleTargetHighlights.cs"] = 1,
                ["src/HumankindLLMBridge/Orders/CombatAndAirPreviews.AntiAir.cs"] = 2,
                ["src/HumankindLLMBridge/Orders/CombatAndAirPreviews.ArmyActions.cs"] = 1,
                ["src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Operations.cs"] = 7,
                ["src/HumankindLLMBridge/Orders/OwnBattleDeathObserver.cs"] = 2,
                ["src/HumankindLLMBridge/Orders/OwnBattleMoveObserver.cs"] = 2,
                ["src/HumankindLLMBridge/Orders/TacticalOrders.cs"] = 2
            };
            foreach (var kv in expectedCounts)
            {
                string full = Path.Combine(root, kv.Key.Replace('/', Path.DirectorySeparatorChar));
                string src = File.ReadAllText(full);
                int count = Regex.Matches(src, @"CaptureDiagnostics\.Unavailable\s*\(\s*\)\s*;").Count;
                Assert(count >= kv.Value,
                    $"{kv.Key} expected >= {kv.Value} CaptureDiagnostics.Unavailable() calls, got {count}.");
                Assert(!src.Contains("catch { }", StringComparison.Ordinal),
                    $"{kv.Key} must not contain empty 'catch {{ }}'.");
            }
        });

        run("MR12-07: All MR-12 modified files stay <= 1,000 lines and remain C# 7.3 / net472 / netstandard2.0 / R28-10 clean", () =>
        {
            string root = FindRepoRoot();
            string[] files =
            {
                "src/HumankindArena.Contracts/NativeCombatPreviewModels.cs",
                "src/HumankindArena.Contracts/SettlementStateModels.cs",
                "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs",
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.cs",
                "src/HumankindLLMBridge/Orders/PlayerBattleOrders.cs",
                "src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs",
                "src/HumankindLLMBridge/Extractors/BattlePinRetention.cs",
                "src/HumankindLLMBridge/Extractors/BattleVerdictNotice.cs",
                "src/HumankindLLMBridge/Extractors/OwnBattleEligibility.cs",
                "src/HumankindLLMBridge/Extractors/OwnBattleResultHistory.cs",
                "src/HumankindLLMBridge/ManualBattleWait.cs",
                "src/HumankindLLMBridge/OperatorSiegeHooks.cs",
                "src/HumankindLLMBridge/OperatorSiegeWitness.cs",
                "src/HumankindLLMBridge/Orders/BattleTargetHighlights.cs",
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.AntiAir.cs",
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.ArmyActions.cs",
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Operations.cs",
                "src/HumankindLLMBridge/Orders/OwnBattleDeathObserver.cs",
                "src/HumankindLLMBridge/Orders/OwnBattleMoveObserver.cs",
                "src/HumankindLLMBridge/Orders/TacticalOrders.cs",
                "src/HumankindArena.Orchestrator/Tests/MR12OccupationAndBridgeCatchTests.cs"
            };
            foreach (string rel in files)
            {
                string raw = File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                int lines = raw.Split('\n').Length;
                Assert(lines <= 1000, $"{rel} exceeds 1,000 lines ({lines}).");
                if (rel.StartsWith("src/HumankindLLMBridge/", StringComparison.Ordinal) ||
                    rel.StartsWith("src/HumankindArena.Contracts/", StringComparison.Ordinal))
                {
                    string code = StripCommentsAndStrings(raw);
                    Assert(!code.Contains("float.IsFinite", StringComparison.Ordinal) &&
                           !code.Contains("double.IsFinite", StringComparison.Ordinal),
                        $"{rel} must not use .NET Core-only IsFinite.");
                    Assert(!Regex.IsMatch(code, @"\bis\s+not\b"),
                        $"{rel} must not use C# 9 'is not' pattern syntax.");
                }
            }
        });
    }
}
