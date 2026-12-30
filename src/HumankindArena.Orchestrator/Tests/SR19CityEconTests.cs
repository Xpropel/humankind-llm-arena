using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-19 city/economy verification suite:
/// - SR19-CE-1: TreasuryReading.AppendPlayerLedger surfaces missing-GainExact Effect_Vassal_Tribute rows transparently
///   as approx (with direction and exact-unavailable note) or unknown/t, never silently zeroing or hiding them, while
///   leaving exact GainExact output byte-identical on both 0.6.19 and 0.6.20.
/// - SR19-CE-2: City/economy panel HighCapacity cap audit confirms zero unconditional .Take(&gt;=3) / .Substring( list
///   truncations across all 9 panel files (SettlementPanels, CityBuildMenuFormatters*, EconomyAndTradePanels*,
///   TreasuryReading, SettlementDynamics).
/// - SR19-CE-3: Line caps, pure LF on modified/created files, zero BOM, balanced braces, and strict-gate purity.
/// </summary>
public static class SR19CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR19-CE-1: TreasuryReading renders Effect_Vassal_Tribute exact, approx, and unknown honestly without silent zero", () =>
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var helperType = typeof(SR02CityEconTests);
            EmpireCompleteHumanView MakeView(string version, PropertyBreakdownLineDto tribute)
            {
                var v = (EmpireCompleteHumanView)helperType.GetMethod("MakeBaseView", flags)!.Invoke(null, new object[] { version, 20, 20 })!;
                v.Economy.MoneyStock = 100f;
                v.Economy.MoneyStockExact = 100m;
                v.Economy.MoneyNet = 20f;
                v.Economy.MoneyNetExact = 20m;
                v.Economy.MoneyBreakdown.Add(tribute);
                return v;
            }

            PropertyBreakdownLineDto TributeLine(float? gain, decimal? exact, string op = "Add") => new PropertyBreakdownLineDto
            {
                Label = "Effect_Vassal_Tribute",
                DescriptorName = "Effect_Vassal_Tribute",
                SourceType = "MajorEmpire",
                Operation = op,
                Gain = gain,
                GainExact = exact
            };

            string exact0620 = EnginePanelInspector.RenderEconomyPanelForPolicy(
                MakeView("0.6.20", TributeLine(42f, 42m)), null, PromptBudgetPolicy.HighCapacity1M70);
            Assert(exact0620.Contains("- **Vassal Tribute Received**: `+42.0/t` (included in MoneyNet).", StringComparison.Ordinal),
                $"Exact 0.6.20 tribute output must remain unchanged: {exact0620}");

            string approxPos0620 = EnginePanelInspector.RenderEconomyPanelForPolicy(
                MakeView("0.6.20", TributeLine(12.5f, null)), null, PromptBudgetPolicy.HighCapacity1M70);
            Assert(approxPos0620.Contains("- **Vassal Tribute Received**: `approx +12.5/t` (exact unavailable; included in MoneyNet).", StringComparison.Ordinal),
                $"Missing-exact positive 0.6.20 tribute must surface approx wording: {approxPos0620}");

            string approxNeg0620 = EnginePanelInspector.RenderEconomyPanelForPolicy(
                MakeView("0.6.20", TributeLine(-7.5f, null)), null, PromptBudgetPolicy.HighCapacity1M70);
            Assert(approxNeg0620.Contains("- **Vassal Tribute Paid**: `approx -7.5/t` (exact unavailable; included in MoneyNet).", StringComparison.Ordinal),
                $"Missing-exact negative 0.6.20 tribute must surface approx paid wording: {approxNeg0620}");

            string approxZero0620 = EnginePanelInspector.RenderEconomyPanelForPolicy(
                MakeView("0.6.20", TributeLine(0f, null)), null, PromptBudgetPolicy.HighCapacity1M70);
            Assert(approxZero0620.Contains("- **Vassal Tribute**: `approx 0.0/t` (exact unavailable; included in MoneyNet).", StringComparison.Ordinal),
                $"Missing-exact float-zero tribute must not be silently dropped as exact 0m: {approxZero0620}");

            string unknown0620 = EnginePanelInspector.RenderEconomyPanelForPolicy(
                MakeView("0.6.20", TributeLine(null, null)), null, PromptBudgetPolicy.HighCapacity1M70);
            Assert(unknown0620.Contains("- **Vassal Tribute**: `unknown/t` (included in MoneyNet).", StringComparison.Ordinal),
                $"Fully missing tribute must render unknown/t: {unknown0620}");

            string approx0619 = EnginePanelInspector.RenderEconomyPanelForPolicy(
                MakeView("0.6.19", TributeLine(15f, null)), null, PromptBudgetPolicy.HighCapacity1M70);
            Assert(approx0619.Contains("MoneyNet contribution=approx +15.0/t (exact unavailable). Included in net.", StringComparison.Ordinal),
                $"Missing-exact 0.6.19 tribute must surface approx wording: {approx0619}");
            Assert(!approxPos0620.Contains("Money Breakdown (Engine Native Modifiers)", StringComparison.Ordinal),
                "Effect_Vassal_Tribute missing GainExact must remain excluded from OtherMoneyLines.");
        });

        run("SR19-CE-2: City/economy panel files have zero unconditional .Take(>=3) or .Substring( list truncations under HighCapacity", () =>
        {
            string root = FindRepoRoot();
            string[] panelFiles =
            {
                "src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs",
                "src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.Descriptions.cs",
                "src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.Helpers.cs",
                "src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs",
                "src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.Breakdowns.cs",
                "src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.Pollution.cs",
                "src/HumankindArena.CliHost/Panels/SettlementDynamics.cs",
                "src/HumankindArena.CliHost/Panels/SettlementPanels.cs",
                "src/HumankindArena.CliHost/Panels/TreasuryReading.cs"
            };
            var hardTake = new Regex(@"\.Take\(\s*(?:[3-9]|\d{2,})\s*\)|\.Substring\(", RegexOptions.CultureInvariant);
            foreach (string rel in panelFiles)
            {
                string code = StripCommentsAndStrings(File.ReadAllText(Path.Combine(root, rel)));
                Assert(!hardTake.IsMatch(code), $"{rel} contains unconditional hard .Take(>=3) or .Substring( truncation.");
            }
            string econ = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs"));
            string treasury = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Panels/TreasuryReading.cs"));
            string cbmf = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs"));
            Assert(econ.Contains("highCapacity ? (int?)null : DefaultEconomyModifierSampleLimit", StringComparison.Ordinal) &&
                   treasury.Contains("highCapacity ? (int?)null : TopMilitaryUpkeepLimit", StringComparison.Ordinal) &&
                   cbmf.Contains("highCapacity ? (int?)null : DefaultCompactDistrictSummaryLimit", StringComparison.Ordinal) &&
                   cbmf.Contains("highCapacity ? (int?)null : DefaultCompactInfraSummaryLimit", StringComparison.Ordinal) &&
                   cbmf.Contains("highCapacity ? (int?)null : DefaultCompactUnitSummaryLimit", StringComparison.Ordinal),
                "HighCapacity panel limits must expand to unbounded (null) across Economy, Treasury, and CityBuildMenuFormatters.");
        });

        run("SR19-CE-3: Modified TreasuryReading.cs and SR19CityEconTests.cs pass line-cap, LF, zero-BOM, brace, and strict purity checks", () =>
        {
            string root = FindRepoRoot();
            var files = new[]
            {
                ("src/HumankindArena.CliHost/Panels/TreasuryReading.cs", 1000, 0),
                ("src/HumankindArena.Orchestrator/Tests/SR19CityEconTests.cs", 1000, 0)
            };
            foreach (var (rel, cap, maxGvod) in files)
            {
                string full = Path.Combine(root, rel);
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} must not contain UTF-8 BOM.");
                string raw = File.ReadAllText(full);
                Assert(!raw.Contains('\r'), $"{rel} must remain pure LF.");
                int count = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(count <= cap, $"{rel} exceeded line cap: {count}/{cap}.");
                string code = StripCommentsAndStrings(raw);
                Assert(code.Count(c => c == '{') == code.Count(c => c == '}'), $"{rel} has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), $"{rel} contains forbidden null-coalesce zero.");
                Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant), $"{rel} contains forbidden empty catch.");
                int gvod = Regex.Matches(code, @"\.GetValueOrDefault\(", RegexOptions.CultureInvariant).Count;
                Assert(gvod <= maxGvod, $"{rel} GetValueOrDefault count regressed: {gvod} > {maxGvod}.");
            }
        });
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR19CityEconTests assertion failed: " + message);
    }
}
