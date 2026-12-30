using System.Text.RegularExpressions;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-18 Alpha verification suite:
/// 1) MR17 P1-3: SandboxAccess.TryDetachment matches DepartmentOfTheInterior.CanDetachTerritoryFromCity(Territory, Settlement),
///    null-guards viewer/territory/non-static MethodInfo, checks SimFailureFlags safely, and logs exception type via
///    CaptureDiagnostics.Unavailable() + Plugin.Log?.LogWarning (no silent catch, zero seat/GUID/secret leakage).
/// 2) Wonders &amp; Shared Co-Op Projects: cancel_empire_wide_construction stays blocked (NativeOrders17.md:12),
///    OrderCancelEmpireWideConstruction &amp; OrderCompleteEmpireWideConstruction are absent from Bridge Orders/,
///    OrderCompleteEmpireWideConstruction is absent from non-test src/, and SharedProjectExitBinding stays locked.
/// 3) SandboxOrderDiagnostics.CityAndEconomy.cs documents ArtificialWonderTooLateToUnclaim = 1024,
///    MissingTechnology = 2048, EmpireWideConstructionFrozen = 2048, and Cecil-verified ProductionCostType
///    (None=0, Production=1, TurnBased=2, Infinite=3, Transfert=4), routed cleanly through NativeFlags.Read.
/// 4) Bridge MP-EMPTY-CATCH Batch #8 (14 files, 38 entries / 46 allowlist maxCount sites) has 0 silent catches,
///    stays &lt;= 1,000 lines per file, and preserves exact LF/CRLF line endings.
/// 5) net472 C# 7.3 hygiene (no 'is not', no float/double.IsFinite) across all edited Bridge files.
/// </summary>
public static class MR18WondersProjectsAndCatchBatch8Tests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException("MR18-Alpha assertion failed: " + message);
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

        static string ReadRepo(string root, string rel) =>
            File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

        static string StripCommentsAndStrings(string source) =>
            Regex.Replace(
                source,
                @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
                string.Empty,
                RegexOptions.Singleline);

        static string ExtractSlice(string source, string startMarker, string endMarker)
        {
            int start = source.IndexOf(startMarker, StringComparison.Ordinal);
            Assert(start >= 0, $"Could not locate start marker '{startMarker}'.");
            int end = source.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
            Assert(end > start, $"Could not locate end marker '{endMarker}' after '{startMarker}'.");
            return source.Substring(start, end - start);
        }

        static bool HasSilentCatch(string rawSource)
        {
            string noComments = Regex.Replace(rawSource, @"//[^\r\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);
            var silent = new Regex(
                @"catch(?:\s*\([^)]*\))?\s*\{\s*(?:return(?:\s+(?:null|false|true))?\s*;|continue\s*;|break\s*;)?\s*\}",
                RegexOptions.Singleline);
            return silent.IsMatch(noComments);
        }

        run("MR18-Alpha-1: TryDetachment matches CanDetachTerritoryFromCity(Territory, Settlement) and eliminates silent catch", () =>
        {
            string root = FindRepoRoot();
            string expansion = ReadRepo(root, "src/HumankindLLMBridge/Extractors/SettlementExpansion.cs");
            string regionApi = ExtractSlice(expansion, "private static class RegionApi", "internal static bool TryEvolution(");
            string detachBody = ExtractSlice(expansion, "internal static bool TryDetachment(", "internal static bool TryAttachment(");

            Assert(Regex.IsMatch(
                       regionApi,
                       @"CanDetachArea\s*=\s*\(\s*DeptInteriorType\s*==\s*null\s*\|\|\s*TerritorySimType\s*==\s*null\s*\|\|\s*SettlementSimType\s*==\s*null\s*\)\s*\?\s*null\s*:\s*AccessTools\.Method\(\s*DeptInteriorType\s*,\s*""CanDetachTerritoryFromCity""\s*,\s*new\[\]\s*\{\s*TerritorySimType\s*,\s*SettlementSimType\s*\}\s*\)"),
                "RegionApi.CanDetachArea must bind exact (Territory, Settlement) signature with null checks.");

            Assert(detachBody.Contains("if (viewer==null)return false;", StringComparison.Ordinal) &&
                   detachBody.Contains("TerritorySimType.IsInstanceOfType(territory)", StringComparison.Ordinal) &&
                   detachBody.Contains("RegionApi.CanDetachArea.IsStatic", StringComparison.Ordinal) &&
                   detachBody.Contains("raw is SimFailureFlags resultFlags", StringComparison.Ordinal) &&
                   detachBody.Contains("CaptureDiagnostics.Unavailable();", StringComparison.Ordinal) &&
                   detachBody.Contains("Plugin.Log?.LogWarning(\"[SettlementExpansion] TryDetachment unavailable: \" + root.GetType().Name);", StringComparison.Ordinal) &&
                   !HasSilentCatch(detachBody),
                "TryDetachment must validate viewer/territory/non-static MethodInfo/SimFailureFlags and log exception type without silent catch.");

            Assert(!detachBody.Contains("seat +", StringComparison.Ordinal) &&
                   !detachBody.Contains("city +", StringComparison.Ordinal) &&
                   !detachBody.Contains("index +", StringComparison.Ordinal) &&
                   !detachBody.Contains(".Message", StringComparison.Ordinal),
                "TryDetachment warning must leak zero seat/GUID/territory/message details.");
        });

        run("MR18-Alpha-2: Blocked EWC orders stay absent/blocked and SharedProjectExitBinding stays viewer-unique", () =>
        {
            string root = FindRepoRoot();
            string orders = ReadRepo(root, "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs");
            string cancelCase = ExtractSlice(orders, "// MR-18: Blocked per docs/NativeOrders17.md:12", "case EntityRename.Action:");
            Assert(cancelCase.Contains("case \"cancel_empire_wide_construction\":", StringComparison.Ordinal) &&
                   cancelCase.Contains("No matching player operation is available.", StringComparison.Ordinal) &&
                   cancelCase.Contains("NativeOrders17.md:12", StringComparison.Ordinal) &&
                   cancelCase.Contains("NativeOrders17.md:60", StringComparison.Ordinal),
                "cancel_empire_wide_construction must remain blocked with NativeOrders17.md rationale.");

            string ordersDir = Path.Combine(root, "src", "HumankindLLMBridge", "Orders");
            foreach (string file in Directory.GetFiles(ordersDir, "*.cs", SearchOption.AllDirectories))
            {
                string code = StripCommentsAndStrings(File.ReadAllText(file));
                Assert(!code.Contains("OrderCancelEmpireWideConstruction", StringComparison.Ordinal) &&
                       !code.Contains("OrderCompleteEmpireWideConstruction", StringComparison.Ordinal),
                    $"Blocked EWC order must never appear in executable Bridge Orders code: {Path.GetFileName(file)}.");
            }

            string srcDir = Path.Combine(root, "src");
            foreach (string file in Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/Tests/", StringComparison.Ordinal)) continue;
                string code = StripCommentsAndStrings(File.ReadAllText(file));
                Assert(!code.Contains("OrderCompleteEmpireWideConstruction", StringComparison.Ordinal),
                    $"GodMode-gated OrderCompleteEmpireWideConstruction must stay absent from non-test src: {rel}.");
            }

            string exitBinding = ReadRepo(root, "src/HumankindLLMBridge/Orders/SharedProjectExitBinding.cs");
            Assert(exitBinding.Contains("row.EmpireIndex != seat", StringComparison.Ordinal) &&
                   exitBinding.Contains("row.SettlementParticipations.FindAll(id => id == city).Count != 1", StringComparison.Ordinal) &&
                   exitBinding.Contains("SharedProjectExit.Bind(SnapshotSyncHook.CacheKey,seat,row.PoolAllocationIndex,row.TileIndex,", StringComparison.Ordinal) &&
                   exitBinding.Contains("LeaveProjectApi.Validate.Invoke(industry,new object[]{order}) is bool valid && valid", StringComparison.Ordinal),
                "SharedProjectExitBinding must keep viewer-only unique participation and scope binding locked.");
        });

        run("MR18-Alpha-3: Wonder failure flags (1024/2048), EWC frozen (2048) & ProductionCostType contract documented and unmasked", () =>
        {
            string root = FindRepoRoot();
            string diag = ReadRepo(root, "src/HumankindLLMBridge/SandboxOrderDiagnostics.CityAndEconomy.cs");
            Assert(diag.Contains("ArtificialWonderTooLateToUnclaim = 1024", StringComparison.Ordinal) &&
                   diag.Contains("MissingTechnology = 2048", StringComparison.Ordinal) &&
                   diag.Contains("EmpireWideConstructionFrozen = 2048", StringComparison.Ordinal) &&
                   diag.Contains("ProductionCostType: None = 0, Production = 1, TurnBased = 2, Infinite = 3, Transfert = 4", StringComparison.Ordinal) &&
                   diag.Contains("internal static EngineFlags ReadWonderFailureFlagsCityEcon(object rawFlags)", StringComparison.Ordinal) &&
                   diag.Contains("return NativeFlags.Read(rawFlags);", StringComparison.Ordinal) &&
                   diag.Contains("case OrderClaimArtificialWonder _:", StringComparison.Ordinal) &&
                   diag.Contains("case OrderUnclaimArtificialWonder _:", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.CityAndEconomy.cs must record Cecil-verified MR-18 wonder/EWC/cost enums and route via NativeFlags.Read.");

            Assert(!FormationButtonChecks.IsSensitiveFlagName("ArtificialWonderTooLateToUnclaim") &&
                   !FormationButtonChecks.IsSensitiveFlagName("MissingTechnology") &&
                   !FormationButtonChecks.IsSensitiveFlagName("EmpireWideConstructionFrozen"),
                "Wonder/EWC failure flags must not be suppressed as sensitive flag names.");
        });

        run("MR18-Alpha-4: Batch #8 (14 files) clears all silent catches, keeps <= 1,000L, and preserves LF/CRLF", () =>
        {
            string root = FindRepoRoot();
            var batch8 = new (string Rel, int MinCalls, bool ExpectCrlf)[]
            {
                ("src/HumankindLLMBridge/BridgeHttpServer.Workers.cs", 6, false),
                ("src/HumankindLLMBridge/DefinitionEffectCache.cs", 3, false),
                ("src/HumankindLLMBridge/Extractors/MatchRulesExtractor.Formulas.cs", 4, false),
                ("src/HumankindLLMBridge/Extractors/MatchRulesExtractor.cs", 3, false),
                ("src/HumankindLLMBridge/Extractors/SettlementExpansion.cs", 5, false),
                ("src/HumankindLLMBridge/Extractors/SettlementLegalityFacts.cs", 5, true),
                ("src/HumankindLLMBridge/Orders/OwnBuyoutObserver.cs", 3, false),
                ("src/HumankindLLMBridge/Orders/OwnEndRoundObserver.cs", 3, false),
                ("src/HumankindLLMBridge/Plugin.cs", 3, true),
                ("src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs", 4, false),
                ("src/HumankindLLMBridge/DefinitionInspector.Extended.cs", 2, false),
                ("src/HumankindLLMBridge/DefinitionInspector.Projects.cs", 2, false),
                ("src/HumankindLLMBridge/DefinitionInspector.Scope.cs", 2, false),
                ("src/HumankindLLMBridge/Extractors/CongressFacts.cs", 2, false)
            };

            foreach (var item in batch8)
            {
                string raw = ReadRepo(root, item.Rel);
                int cdCount = Regex.Matches(raw, @"CaptureDiagnostics\.Unavailable\s*\(\s*\)\s*;").Count;
                Assert(cdCount >= item.MinCalls,
                    $"{item.Rel} expected >= {item.MinCalls} CaptureDiagnostics.Unavailable() calls, got {cdCount}.");
                Assert(!HasSilentCatch(raw), $"{item.Rel} still contains a silent/empty catch block.");
                bool hasCr = raw.Contains('\r');
                Assert(hasCr == item.ExpectCrlf,
                    $"{item.Rel} line-ending mismatch (expected CRLF={item.ExpectCrlf}, hasCR={hasCr}).");
                int lines = raw.Replace("\r\n", "\n").TrimEnd('\n').Split('\n').Length;
                Assert(lines <= 1000, $"{item.Rel} exceeds 1,000 lines (got {lines}).");
            }
        });

        run("MR18-Alpha-5: Modified net472 Bridge files obey C# 7.3 hygiene and <= 1,000L cap", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, bool ExpectCrlf)[]
            {
                ("src/HumankindLLMBridge/BridgeHttpServer.Workers.cs", false),
                ("src/HumankindLLMBridge/DefinitionEffectCache.cs", false),
                ("src/HumankindLLMBridge/Extractors/MatchRulesExtractor.Formulas.cs", false),
                ("src/HumankindLLMBridge/Extractors/MatchRulesExtractor.cs", false),
                ("src/HumankindLLMBridge/Extractors/SettlementExpansion.cs", false),
                ("src/HumankindLLMBridge/Extractors/SettlementLegalityFacts.cs", true),
                ("src/HumankindLLMBridge/Orders/OwnBuyoutObserver.cs", false),
                ("src/HumankindLLMBridge/Orders/OwnEndRoundObserver.cs", false),
                ("src/HumankindLLMBridge/Plugin.cs", true),
                ("src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs", false),
                ("src/HumankindLLMBridge/DefinitionInspector.Extended.cs", false),
                ("src/HumankindLLMBridge/DefinitionInspector.Projects.cs", false),
                ("src/HumankindLLMBridge/DefinitionInspector.Scope.cs", false),
                ("src/HumankindLLMBridge/Extractors/CongressFacts.cs", false),
                ("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs", true),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.CityAndEconomy.cs", false),
                ("src/HumankindLLMBridge/Orders/SharedProjectExitBinding.cs", false)
            };

            foreach (var f in files)
            {
                string raw = ReadRepo(root, f.Rel);
                bool hasCr = raw.Contains('\r');
                Assert(hasCr == f.ExpectCrlf, $"{f.Rel} line-ending mismatch (expected CRLF={f.ExpectCrlf}, hasCR={hasCr}).");
                int lines = raw.Replace("\r\n", "\n").TrimEnd('\n').Split('\n').Length;
                Assert(lines <= 1000, $"{f.Rel} exceeds 1,000 lines (got {lines}).");
                string code = StripCommentsAndStrings(raw);
                Assert(!code.Contains("float.IsFinite", StringComparison.Ordinal) &&
                       !code.Contains("double.IsFinite", StringComparison.Ordinal),
                    $"{f.Rel} must not use .NET Core-only IsFinite in net472.");
                Assert(!Regex.IsMatch(code, @"\bis\s+not\b"),
                    $"{f.Rel} must not use C# 9 'is not' in net472.");
            }

            string self = ReadRepo(root, "src/HumankindArena.Orchestrator/Tests/MR18WondersProjectsAndCatchBatch8Tests.cs");
            Assert(!self.Contains('\r'), "MR18WondersProjectsAndCatchBatch8Tests.cs must use LF.");
            int selfLines = self.TrimEnd('\n').Split('\n').Length;
            Assert(selfLines <= 1000, $"MR18WondersProjectsAndCatchBatch8Tests.cs exceeds 1,000 lines (got {selfLines}).");
        });
    }
}
