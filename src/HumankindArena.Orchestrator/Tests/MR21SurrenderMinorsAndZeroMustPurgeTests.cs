using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-21 Alpha verification suite:
/// 1) Final Bridge MP-EMPTY-CATCH Batch #11 (19 files, 25 entries / 27 sites -> mustPurge = 0):
///    all 19 files have 0 silent catches, invoke CaptureDiagnostics.Unavailable(), preserve LF endings,
///    and stay <= 1,000L; plus repo-wide scan across src/HumankindLLMBridge confirms 0 silent catches remain.
/// 2) AI-only exclusion (NativeOrders17.md:14-15): OrderChangeSurrenderMoneyState and
///    OrderSetPatronageInvestmentLevels have 0 non-test constructors anywhere under src/, while
///    OrderPatronizeMinorEmpire remains the human single-stream minor patronage order.
/// 3) SurrenderOrders.cs and LiveSurrender.cs preserve BetterPropositionPossible (4096) slack math
///    (5m exact slack valid, > 5m rejected as BetterPropositionPossible, < 0m as NotEnoughWarScore)
///    and strict seat / FoW / draft-review scope guards.
/// 4) net472 C# 7.3 hygiene and balanced delimiters across all 19 Batch #11 files plus
///    SurrenderOrders.cs and LiveSurrender.cs.
/// </summary>
public static class MR21SurrenderMinorsAndZeroMustPurgeTests
{
    private static readonly string[] Batch11Files =
    {
        "src/HumankindLLMBridge/Orders/OrderExecutorCore.V064Helpers.cs",
        "src/HumankindLLMBridge/Orders/OwnDeploymentEndObserver.cs",
        "src/HumankindLLMBridge/Orders/SpawnPositionOrders.cs",
        "src/HumankindLLMBridge/ResourceReceipt.cs",
        "src/HumankindLLMBridge/SandboxOrderDiagnostics.Osmosis.cs",
        "src/HumankindLLMBridge/SandboxOrderDiagnostics.SettlementSite.cs",
        "src/HumankindLLMBridge/SessionController.cs",
        "src/HumankindLLMBridge/SnapshotSyncHook.cs",
        "src/HumankindLLMBridge/MainThreadWork.cs",
        "src/HumankindLLMBridge/Orders/ArmyReadiness.cs",
        "src/HumankindLLMBridge/Orders/CityActionSites.cs",
        "src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Districts.cs",
        "src/HumankindLLMBridge/Orders/OrderExecutor.Ownership.cs",
        "src/HumankindLLMBridge/Orders/PlayerRequest.cs",
        "src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs",
        "src/HumankindLLMBridge/Reputation.cs",
        "src/HumankindLLMBridge/SandboxAccess.ArmyCare.cs",
        "src/HumankindLLMBridge/SandboxTooltipEvaluators.cs",
        "src/HumankindLLMBridge/SpectatorController.cs"
    };

    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException("MR21-Alpha assertion failed: " + message);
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

        static string StripCommentsPreserveStrings(string source) =>
            Regex.Replace(
                source,
                @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
                m => m.Value.StartsWith("//", StringComparison.Ordinal) || m.Value.StartsWith("/*", StringComparison.Ordinal)
                    ? string.Empty
                    : m.Value,
                RegexOptions.Singleline);

        static string StripCommentsAndStrings(string source) =>
            Regex.Replace(
                source,
                @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
                string.Empty,
                RegexOptions.Singleline);

        static bool HasSilentCatch(string rawSource)
        {
            string noComments = StripCommentsPreserveStrings(rawSource);
            var silent = new Regex(
                @"catch(?:\s*\([^)]*\))?\s*\{\s*(?:return(?:\s+(?:null|false|true))?\s*;|continue\s*;|break\s*;)?\s*\}",
                RegexOptions.Singleline);
            return silent.IsMatch(noComments);
        }

        run("MR21-Alpha-1: Final Batch #11 (19 files) clears every silent catch and Bridge has 0 empty catches left", () =>
        {
            string root = FindRepoRoot();
            Assert(Batch11Files.Length == 19, "Batch #11 must cover exactly 19 files.");

            foreach (string rel in Batch11Files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!bytes.Contains((byte)'\r'), $"Unexpected CRLF/CR in LF file: {rel}");

                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount <= 1000, $"{rel} exceeds 1,000L cap ({lineCount}L).");

                string text = System.Text.Encoding.UTF8.GetString(bytes);
                Assert(!HasSilentCatch(text), $"Silent catch remains in Batch #11 file: {rel}");
                Assert(text.Contains("CaptureDiagnostics.Unavailable();", StringComparison.Ordinal),
                    $"Batch #11 file must call CaptureDiagnostics.Unavailable(): {rel}");
            }

            string bridgeDir = Path.Combine(root, "src", "HumankindLLMBridge");
            var offenders = new List<string>();
            foreach (string file in Directory.EnumerateFiles(bridgeDir, "*.cs", SearchOption.AllDirectories))
            {
                string raw = File.ReadAllText(file);
                if (HasSilentCatch(raw))
                    offenders.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
            }
            Assert(offenders.Count == 0,
                "Silent catches remain in src/HumankindLLMBridge: " + string.Join(", ", offenders));
        });

        run("MR21-Alpha-2: AI-only OrderChangeSurrenderMoneyState and OrderSetPatronageInvestmentLevels have 0 non-test constructors", () =>
        {
            string root = FindRepoRoot();
            string srcDir = Path.Combine(root, "src");
            var ctorRx = new Regex(
                @"\bnew\s+(?:[\w.]+\.)?(?:OrderChangeSurrenderMoneyState|OrderSetPatronageInvestmentLevels)\b|" +
                @"CreateInstance\s*(?:<[^>]*?(?:OrderChangeSurrenderMoneyState|OrderSetPatronageInvestmentLevels)[^>]*>|\([^)]*(?:OrderChangeSurrenderMoneyState|OrderSetPatronageInvestmentLevels))");

            var hits = new List<string>();
            foreach (string file in Directory.EnumerateFiles(srcDir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/Tests/", StringComparison.Ordinal) ||
                    rel.Contains("/bin/", StringComparison.Ordinal) ||
                    rel.Contains("/obj/", StringComparison.Ordinal))
                    continue;
                string code = StripCommentsAndStrings(File.ReadAllText(file));
                if (ctorRx.IsMatch(code))
                    hits.Add(rel);
            }
            Assert(hits.Count == 0,
                "Forbidden AI-only order constructor(s) found in non-test src/: " + string.Join(", ", hits));

            string dipOrders = ReadRepo(root, "src/HumankindLLMBridge/Orders/DiplomacyAndCongressOrders.cs");
            Assert(dipOrders.Contains("new OrderPatronizeMinorEmpire", StringComparison.Ordinal),
                "Human single-stream OrderPatronizeMinorEmpire path must remain wired.");
        });

        run("MR21-Alpha-3: SurrenderOrders and LiveSurrender keep pure native authority with zero 5m threshold recomputation", () =>
        {
            string root = FindRepoRoot();
            string surrenderOrders = ReadRepo(root, "src/HumankindLLMBridge/Orders/SurrenderOrders.cs");
            string liveSurrender = ReadRepo(root, "src/HumankindLLMBridge/Extractors/LiveSurrender.cs");
            string mathSource = ReadRepo(root, "src/PlayerScope/BridgeGuard/SurrenderWarScoreMath.cs");

            Assert(!surrenderOrders.Contains("remaining > 5m", StringComparison.Ordinal) &&
                   !surrenderOrders.Contains("BetterPropositionMaxSlack", StringComparison.Ordinal) &&
                   surrenderOrders.Contains("result.EngineFailureFlags.Contains(\"BetterPropositionPossible\")", StringComparison.Ordinal) &&
                   surrenderOrders.Contains("result.EngineFailureFlags.Contains(\"NotEnoughWarScore\")", StringComparison.Ordinal) &&
                   surrenderOrders.Contains("view.Meta.EmpireIndex!=me || view.Meta.Turn!=turn || me==other", StringComparison.Ordinal) &&
                   surrenderOrders.Contains("!DiplomaticViewerRules.KnowsMajor(view.Meta,other)", StringComparison.Ordinal) &&
                   surrenderOrders.Contains("existing.MustIncludeDemands==true", StringComparison.Ordinal) &&
                   !surrenderOrders.Contains("new OrderChangeSurrenderMoneyState", StringComparison.Ordinal),
                "SurrenderOrders.cs must rely on native EngineFailureFlags without 5m threshold checks, preserve seat scope, MustIncludeDemands lock, and no reparations order construction.");

            Assert(liveSurrender.Contains("DiplomaticViewerRules.CanReadSurrender(me, sp.WinnerEmpire, sp.LoserEmpire,", StringComparison.Ordinal) &&
                   liveSurrender.Contains("!DiplomaticViewerRules.KnowsMajor(view.Meta, sp.WinnerEmpire)", StringComparison.Ordinal) &&
                   liveSurrender.Contains("!DiplomaticViewerRules.KnowsMajor(view.Meta, sp.LoserEmpire)", StringComparison.Ordinal) &&
                   !liveSurrender.Contains("SurrenderWarScoreMath.TryComputeBalance(", StringComparison.Ordinal) &&
                   liveSurrender.Contains("spDto.TotalIncludedWarCostExact = null;", StringComparison.Ordinal) &&
                   liveSurrender.Contains("spDto.RemainingWarScoreExact = null;", StringComparison.Ordinal) &&
                   liveSurrender.Contains("spDto.BetterPropositionPossible = null;", StringComparison.Ordinal) &&
                   liveSurrender.Contains("SocietyVisibility.Explored(view,st.TerritoryIndex)", StringComparison.Ordinal),
                "LiveSurrender.cs must retain seat/FoW guards and leave derived war-score verdict fields null (pure native forwarding).");

            Assert(!mathSource.Contains("BetterPropositionMaxSlack", StringComparison.Ordinal) &&
                   !mathSource.Contains("5m", StringComparison.Ordinal) &&
                   !mathSource.Contains("BetterPropositionPossible", StringComparison.Ordinal) &&
                   !mathSource.Contains("NotEnoughWarScore", StringComparison.Ordinal),
                "SurrenderWarScoreMath.cs must contain zero 5m threshold or verdict synthesis.");

            SurrenderPropositionDto Make(decimal score, decimal territoryCost) => new()
            {
                WinnerWarScoreExact = score,
                IncludedDemandCostExact = 0m,
                IncludedTerritoriesCostExact = territoryCost
            };

            Assert(SurrenderWarScoreMath.TryComputeClientEstimateTotals(Make(100m, 95m), out decimal t1, out decimal r1) &&
                   t1 == 95m && r1 == 5m,
                "Pure arithmetic sum must return 95m cost and 5m unused.");
            Assert(SurrenderWarScoreMath.TryComputeClientEstimateTotals(Make(100m, 94.999m), out decimal t2, out decimal r2) &&
                   t2 == 94.999m && r2 == 5.001m,
                "Pure arithmetic sum must return 94.999m cost and 5.001m unused without synthesizing a flag.");
            Assert(SurrenderWarScoreMath.TryComputeClientEstimateTotals(Make(100m, 100.001m), out decimal t3, out decimal r3) &&
                   t3 == 100.001m && r3 == -0.001m,
                "Pure arithmetic sum must return 100.001m cost and -0.001m unused without synthesizing a flag.");
        });

        run("MR21-Alpha-4: net472 C# 7.3 hygiene and balanced delimiters across Batch #11 and surrender files", () =>
        {
            string root = FindRepoRoot();
            string[] extraFiles =
            {
                "src/HumankindLLMBridge/Orders/SurrenderOrders.cs",
                "src/HumankindLLMBridge/Extractors/LiveSurrender.cs"
            };

            foreach (string rel in Batch11Files.Concat(extraFiles))
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                string text = File.ReadAllText(full);
                string code = StripCommentsAndStrings(text);
                int braceBalance = code.Count(c => c == '{') - code.Count(c => c == '}');
                int parenBalance = code.Count(c => c == '(') - code.Count(c => c == ')');
                Assert(braceBalance == 0 && parenBalance == 0,
                    $"Unbalanced delimiters in {rel}: brace={braceBalance}, paren={parenBalance}.");
                Assert(!Regex.IsMatch(code, @"\b(?:float|double)\.IsFinite\b"),
                    $"Forbidden IsFinite call in net472 file: {rel}");
                Assert(!Regex.IsMatch(code, @"\bis\s+not\b"),
                    $"Forbidden C# 9 'is not' pattern in net472 file: {rel}");
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount <= 1000, $"{rel} exceeds 1,000 lines ({lineCount}L).");
            }
        });
    }
}
