using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-13 Alpha verification suite (Block B — Naval/Embarkation DTOs, MR12 P2-4 liberate_settlement
/// specific pre-dispatch rejection reasons, and Bridge MP-EMPTY-CATCH Batch #3 burn-down):
/// 1) BattleCompleteState.IsWaterBattle, BattleUnitDto.{IsEmbarked,IsLandUnit}, BattleReportUnitDto.{IsEmbarked,IsLandUnit}
/// 2) DeriveIsLandUnitFromSpawnType (UnitSpawnType: Land=0 -> true, Maritime=1/Air=2/Missile=3 -> false, -1/4/null -> null) and CannotCrossHostileFortificationsFlagBit == 131072
/// 3) Bridge BattleReportFacts/BattleTurnFacts viewer-visible gating, undeployed IsEmbarked fail-closed null, UnitDefinition.SpawnType read, &amp; regression guard against reverted flags
/// 4) SettlementAndEconomyOrders CanLiberateSettlementCurrent specific rejection messages (SettlementCaptured, SettlementIsCapital, besieged, CanDetachAllTerritories)
/// 5) MP-EMPTY-CATCH Batch #3 (44 sites / 41 allowlist entries across 5 Bridge extractors) -> CaptureDiagnostics.Unavailable()
/// 6) Line caps (BattleReportFacts &lt;= 950L, all MR-13 files &lt;= 1,000L) and C# 7.3 / net472 / netstandard2.0 / R28-10 hygiene
/// </summary>
public static class MR13NavalAndBridgeCatchTests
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

        run("MR13-01: Naval/embarkation DTO fields default to null with exact nullable bool? types", () =>
        {
            var battle = new BattleCompleteState();
            var battleUnit = new BattleUnitDto();
            var reportUnit = new BattleReportUnitDto();

            Assert(battle.IsWaterBattle == null, "BattleCompleteState.IsWaterBattle must default to null.");
            Assert(battleUnit.IsEmbarked == null, "BattleUnitDto.IsEmbarked must default to null.");
            Assert(battleUnit.IsLandUnit == null, "BattleUnitDto.IsLandUnit must default to null.");
            Assert(reportUnit.IsEmbarked == null, "BattleReportUnitDto.IsEmbarked must default to null.");
            Assert(reportUnit.IsLandUnit == null, "BattleReportUnitDto.IsLandUnit must default to null.");

            Assert(typeof(BattleCompleteState).GetProperty("IsWaterBattle")?.PropertyType == typeof(bool?),
                "BattleCompleteState.IsWaterBattle must be bool?.");
            Assert(typeof(BattleUnitDto).GetProperty("IsEmbarked")?.PropertyType == typeof(bool?),
                "BattleUnitDto.IsEmbarked must be bool?.");
            Assert(typeof(BattleUnitDto).GetProperty("IsLandUnit")?.PropertyType == typeof(bool?),
                "BattleUnitDto.IsLandUnit must be bool?.");
            Assert(typeof(BattleReportUnitDto).GetProperty("IsEmbarked")?.PropertyType == typeof(bool?),
                "BattleReportUnitDto.IsEmbarked must be bool?.");
            Assert(typeof(BattleReportUnitDto).GetProperty("IsLandUnit")?.PropertyType == typeof(bool?),
                "BattleReportUnitDto.IsLandUnit must be bool?.");
        });

        run("MR13-02: DeriveIsLandUnitFromSpawnType maps UnitSpawnType strictly and CannotCrossHostileFortificationsFlagBit == 131072", () =>
        {
            Assert(BattleTacticalExplainability.CannotCrossHostileFortificationsFlagBit == 131072L,
                "CannotCrossHostileFortificationsFlagBit must match IL PathfindingFlags constant 131072.");
            Assert(BattleTacticalExplainability.UnitSpawnTypeLand == 0 &&
                   BattleTacticalExplainability.UnitSpawnTypeMaritime == 1 &&
                   BattleTacticalExplainability.UnitSpawnTypeAir == 2 &&
                   BattleTacticalExplainability.UnitSpawnTypeMissile == 3,
                "UnitSpawnType constants must match IL enum values (Land=0, Maritime=1, Air=2, Missile=3).");
            Assert(BattleTacticalExplainability.DeriveIsLandUnitFromSpawnType(0) == true,
                "UnitSpawnType.Land (0) must yield IsLandUnit=true.");
            Assert(BattleTacticalExplainability.DeriveIsLandUnitFromSpawnType(1) == false,
                "UnitSpawnType.Maritime (1) must yield IsLandUnit=false.");
            Assert(BattleTacticalExplainability.DeriveIsLandUnitFromSpawnType(2) == false,
                "UnitSpawnType.Air (2) must yield IsLandUnit=false.");
            Assert(BattleTacticalExplainability.DeriveIsLandUnitFromSpawnType(3) == false,
                "UnitSpawnType.Missile (3) must yield IsLandUnit=false.");
            Assert(BattleTacticalExplainability.DeriveIsLandUnitFromSpawnType(-1) == null &&
                   BattleTacticalExplainability.DeriveIsLandUnitFromSpawnType(4) == null &&
                   BattleTacticalExplainability.DeriveIsLandUnitFromSpawnType(int.MinValue) == null &&
                   BattleTacticalExplainability.DeriveIsLandUnitFromSpawnType(int.MaxValue) == null &&
                   BattleTacticalExplainability.DeriveIsLandUnitFromSpawnType(null) == null,
                "None (-1), Count (4), out-of-range, and null SpawnType values must fail closed to null.");

            // Confirm NavalLowRange remains fail-closed to null when enemy max range is unknown/unseen.
            Assert(BattleTacticalExplainability.ClassifyArenaConfigKind(false, true, null) == null,
                "Naval battle with unknown visible max range must fail closed to null.");
            Assert(BattleTacticalExplainability.ClassifyArenaConfigKind(false, true, 4) == "NavalHighRange",
                "Naval battle with proven own range >= 3 must classify as NavalHighRange.");
        });

        run("MR13-03: BattleReportFacts and BattleTurnFacts read UnitDefinition.SpawnType, fail closed IsEmbarked when undeployed, and guard against reverted flags", () =>
        {
            string root = FindRepoRoot();
            string turnFacts = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "BattleTurnFacts.cs"));
            string reportFacts = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "BattleReportFacts.cs"));

            foreach (string token in new[]
                     {
                         "FindMethod(_battleUnitType, \"IsEmbarked\", 0)",
                         "FindField(unitField.FieldType, \"UnitDefinition\")",
                         "FindProperty(_fiUnitDefinition.FieldType, \"SpawnType\")",
                         "if (!b.IsWaterBattle.HasValue && b.IsNavalBattle.HasValue)",
                         "b.IsWaterBattle = b.IsNavalBattle;",
                         "ReadBattleUnitIsEmbarked(",
                         "ReadBattleUnitIsLandUnit(",
                         "row.IsUndeployed || row.TileIndex < 0",
                         "BattleTacticalExplainability.DeriveIsLandUnitFromSpawnType(spawnType)",
                         "ReadUlong(battleUnit, BF(\"GUID\")) != row.BattleUnitGuid",
                         "!rawSpawnType.GetType().IsEnum && !(rawSpawnType is int)",
                         "System.Convert.ToInt32(rawSpawnType, System.Globalization.CultureInfo.InvariantCulture)"
                     })
            {
                Assert(turnFacts.Contains(token, StringComparison.Ordinal),
                    $"BattleTurnFacts.cs missing required token '{token}'.");
            }
            Assert(!turnFacts.Contains("UnitPathfindingFlags", StringComparison.Ordinal),
                "BattleTurnFacts.cs must not use UnitPathfindingFlags to derive IsLandUnit.");

            // Verify ReadBattleUnitIsEmbarked rejects undeployed/invalid-tile rows before invoking BattleUnit.IsEmbarked().
            int embStart = turnFacts.IndexOf("internal static bool? ReadBattleUnitIsEmbarked(", StringComparison.Ordinal);
            int landStart = turnFacts.IndexOf("internal static bool? ReadBattleUnitIsLandUnit(", StringComparison.Ordinal);
            Assert(embStart >= 0 && landStart > embStart, "Expected ReadBattleUnitIsEmbarked before ReadBattleUnitIsLandUnit.");
            string embBody = turnFacts.Substring(embStart, landStart - embStart);
            int embGate = embBody.IndexOf("row.IsUndeployed || row.TileIndex < 0", StringComparison.Ordinal);
            int embInvoke = embBody.IndexOf("_miBattleUnitIsEmbarked.Invoke(", StringComparison.Ordinal);
            Assert(embGate > 0 && embInvoke > embGate,
                "ReadBattleUnitIsEmbarked must fail closed on row.IsUndeployed || row.TileIndex < 0 before invoking IsEmbarked().");

            // Verify ReadBattleUnitIsLandUnit reads static UnitDefinition.SpawnType without gating out undeployed units.
            int landEnd = turnFacts.IndexOf("internal static List<BattleTileTerrainTagDto> ReadVisibleTileTerrainTags(", landStart, StringComparison.Ordinal);
            Assert(landEnd > landStart, "Expected ReadVisibleTileTerrainTags after ReadBattleUnitIsLandUnit.");
            string landBody = turnFacts.Substring(landStart, landEnd - landStart);
            Assert(!landBody.Contains("IsUndeployed", StringComparison.Ordinal) &&
                   !landBody.Contains("TileIndex", StringComparison.Ordinal),
                "ReadBattleUnitIsLandUnit reads static UnitDefinition.SpawnType and must work even when undeployed (TileIndex == -1).");

            foreach (string token in new[]
                     {
                         "if (!battleDto.IsWaterBattle.HasValue && battleDto.IsNavalBattle.HasValue)",
                         "battleDto.IsWaterBattle = battleDto.IsNavalBattle;",
                         "IsEmbarked = row.IsEmbarked, IsLandUnit = row.IsLandUnit,",
                         "row.IsEmbarked=ReadBattleUnitIsEmbarked(battleUnit,row);",
                         "row.IsLandUnit=ReadBattleUnitIsLandUnit(battleUnit,row);",
                         "return maxRange >= 3 ? (int?)maxRange : null;"
                     })
            {
                Assert(reportFacts.Contains(token, StringComparison.Ordinal),
                    $"BattleReportFacts.cs missing required token '{token}'.");
            }

            // Ensure TryReadUnitRow populates IsUndeployed and TileIndex before ReadBattleUnitIsEmbarked is invoked.
            int tryReadIdx = reportFacts.IndexOf("if(TryReadUnitRow(battleUnit,out var row)", StringComparison.Ordinal);
            int embCallIdx = reportFacts.IndexOf("row.IsEmbarked=ReadBattleUnitIsEmbarked(battleUnit,row);", StringComparison.Ordinal);
            Assert(tryReadIdx > 0 && embCallIdx > tryReadIdx,
                "ReadBattleUnitIsEmbarked must run after TryReadUnitRow populates row.IsUndeployed and row.TileIndex.");

            // Ensure ProjectBattleContact and FillBattleReportUnits both carry IsEmbarked/IsLandUnit only after !isOwn FoW/detection gates.
            int gateIdx = reportFacts.IndexOf("if (!sight.Sees(row) || !ParticipantWalls.IsDetected(", StringComparison.Ordinal);
            int projCallIdx = reportFacts.IndexOf("projected.Add(ProjectBattleContact(row, isOwn, battleOnly));", StringComparison.Ordinal);
            int obsIdx = reportFacts.IndexOf("var observation = new BattleReportUnitDto", StringComparison.Ordinal);
            int obsFlagsIdx = obsIdx >= 0 ? reportFacts.IndexOf("IsEmbarked = row.IsEmbarked, IsLandUnit = row.IsLandUnit,", obsIdx, StringComparison.Ordinal) : -1;
            int projBodyIdx = reportFacts.IndexOf("private static BattleUnitDto ProjectBattleContact(", StringComparison.Ordinal);
            int projFlagsIdx = projBodyIdx >= 0 ? reportFacts.IndexOf("IsEmbarked = row.IsEmbarked, IsLandUnit = row.IsLandUnit,", projBodyIdx, StringComparison.Ordinal) : -1;
            Assert(gateIdx > 0 && projCallIdx > gateIdx && obsIdx > gateIdx && obsFlagsIdx > obsIdx && projFlagsIdx > projBodyIdx,
                "IsEmbarked/IsLandUnit must only be assigned after Battle.DetectionMap and IsDetected checks.");

            // Regression guard: ensure removed pathfinding-derived helpers and inverted SpawnType==Land(1)
            // do not reappear anywhere in production src/ files (excluding Orchestrator/Tests forbidden-token lists).
            string srcRoot = Path.Combine(root, "src");
            string testsRoot = Path.GetFullPath(Path.Combine(srcRoot, "HumankindArena.Orchestrator", "Tests")) + Path.DirectorySeparatorChar;
            var spawnTypeLandOne = new Regex(@"SpawnType\s*==\s*Land\s*\(\s*1\s*\)", RegexOptions.IgnoreCase);
            foreach (string csPath in Directory.EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                string full = Path.GetFullPath(csPath);
                if (full.StartsWith(testsRoot, StringComparison.OrdinalIgnoreCase)) continue;
                string text = File.ReadAllText(full);
                Assert(!text.Contains("NavalOnlyPathfindingFlagBit", StringComparison.Ordinal),
                    $"Removed symbol NavalOnlyPathfindingFlagBit reappeared in {csPath}.");
                Assert(!text.Contains("DeriveIsLandUnitFromPathfindingFlags", StringComparison.Ordinal),
                    $"Removed symbol DeriveIsLandUnitFromPathfindingFlags reappeared in {csPath}.");
                Assert(!spawnTypeLandOne.IsMatch(text),
                    $"Inverted 'SpawnType==Land(1)' appeared in {csPath}.");
            }
        });

        run("MR13-04 (MR12 P2-4): liberate_settlement returns specific pre-dispatch rejection reasons inside MR12-01 slice", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "SettlementAndEconomyOrders.cs"));
            int start = src.IndexOf("private static bool CanLiberateSettlementCurrent(", StringComparison.Ordinal);
            Assert(start >= 0, "Missing CanLiberateSettlementCurrent.");
            string slice = src.Substring(start, Math.Min(3200, src.Length - start));

            foreach (string token in new[]
                     {
                         "if (insideOrderCheck) checkIssue = m;",
                         "Cannot liberate captured city: OriginalEmpire is set (SettlementCaptured)",
                         "Cannot liberate capital city (SettlementIsCapital)",
                         "Cannot liberate besieged settlement: Siege is active (SettlementBesieged)",
                         "CanDetachAllTerritories failed (",
                         "CaptureDiagnostics.Unavailable();"
                     })
            {
                Assert(slice.Contains(token, StringComparison.Ordinal),
                    $"CanLiberateSettlementCurrent 3200-char slice missing '{token}'.");
            }
        });

        run("MR13-05: MP-EMPTY-CATCH Batch #3 converts 44 Bridge extractor catch sites across 5 files to CaptureDiagnostics.Unavailable()", () =>
        {
            string root = FindRepoRoot();
            var expectedCounts = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["src/HumankindLLMBridge/Extractors/WorldL1Pools.cs"] = 7,
                ["src/HumankindLLMBridge/Extractors/LateWarL1Pools.cs"] = 8,
                ["src/HumankindLLMBridge/Extractors/ScenarioL1Access.cs"] = 7,
                ["src/HumankindLLMBridge/Extractors/OwnReinforcementFacts.cs"] = 9,
                ["src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs"] = 17
            };
            var emptyLike = new Regex(@"catch(?:\s*\([^)]*\))?\s*\{\s*(?://[^\n]*\s*|/\*.*?\*/\s*)*(?:return\s+(?:false|null)\s*;|\s*continue\s*;)?\s*\}", RegexOptions.Singleline);
            foreach (var kv in expectedCounts)
            {
                string src = File.ReadAllText(Path.Combine(root, kv.Key.Replace('/', Path.DirectorySeparatorChar)));
                int cdCount = Regex.Matches(src, @"CaptureDiagnostics\.Unavailable\s*\(\s*\)\s*;").Count;
                Assert(cdCount >= kv.Value,
                    $"{kv.Key} expected >= {kv.Value} CaptureDiagnostics.Unavailable() calls, got {cdCount}.");
                Assert(!emptyLike.IsMatch(src),
                    $"{kv.Key} still contains an empty/silent catch block.");
            }
        });

        run("MR13-06: All MR-13 files obey line caps (BattleReportFacts <= 950L, all <= 1,000L) and C# 7.3 / net472 / R28-10 hygiene", () =>
        {
            string root = FindRepoRoot();
            var lineCaps = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["src/HumankindArena.Contracts/MilitaryCombatModels.cs"] = 1000,
                ["src/HumankindArena.Contracts/BattleReportModels.cs"] = 1000,
                ["src/HumankindLLMBridge/Extractors/BattleReportFacts.cs"] = 950,
                ["src/HumankindLLMBridge/Extractors/BattleTurnFacts.cs"] = 960,
                ["src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs"] = 1000,
                ["src/HumankindLLMBridge/Extractors/WorldL1Pools.cs"] = 1000,
                ["src/HumankindLLMBridge/Extractors/LateWarL1Pools.cs"] = 970,
                ["src/HumankindLLMBridge/Extractors/ScenarioL1Access.cs"] = 1000,
                ["src/HumankindLLMBridge/Extractors/OwnReinforcementFacts.cs"] = 1000,
                ["src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs"] = 970,
                ["src/HumankindArena.Orchestrator/Tests/MR13NavalAndBridgeCatchTests.cs"] = 1000
            };
            foreach (var kv in lineCaps)
            {
                string raw = File.ReadAllText(Path.Combine(root, kv.Key.Replace('/', Path.DirectorySeparatorChar)));
                int lines = raw.Split('\n').Length;
                Assert(lines <= kv.Value, $"{kv.Key} exceeds line cap {kv.Value} (got {lines}).");
                if (kv.Key.StartsWith("src/HumankindLLMBridge/", StringComparison.Ordinal) ||
                    kv.Key.StartsWith("src/HumankindArena.Contracts/", StringComparison.Ordinal))
                {
                    string code = StripCommentsAndStrings(raw);
                    Assert(!code.Contains("float.IsFinite", StringComparison.Ordinal) &&
                           !code.Contains("double.IsFinite", StringComparison.Ordinal),
                        $"{kv.Key} must not use .NET Core-only IsFinite.");
                    Assert(!Regex.IsMatch(code, @"\bis\s+not\b"),
                        $"{kv.Key} must not use C# 9 'is not' pattern syntax.");
                }
            }
        });
    }
}
