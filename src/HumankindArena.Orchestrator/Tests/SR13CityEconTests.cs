using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-13 city/economy diagnostics &amp; PropertyBreakdown null-vs-empty verification (SR15 IL §1):
/// - SR13-CE-1: InspectPropertyBreakdown distinguishes null PropertyBreakdownOutput/Lines ("Incomplete")
///   from genuine empty Lines ([]) without breaking MapBreakdownLines non-null contracts (EmpirePreviewChecks / R50-1).
/// - SR13-CE-2: SandboxOrderDiagnostics.CityAndEconomy routes all 4 DepartmentOfIndustry queue-edit orders through
///   ReadQueueEditCityEcon, preserving NativeVerdict and surfacing native CityFlags / SiegeActive without invented flags.
/// - SR13-CE-3: SandboxOrderDiagnostics preserves Construction(...) diagnostics across all 6 OrderBuyout* orders,
///   OrderEnqueueConstructible, and OrderParticipateToEmpireWideConstruction.
/// - SR13-CE-4: Line caps, pure LF, zero BOM, balanced braces, and strict-gate purity across touched/created files.
/// </summary>
public static class SR13CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR13-CE-1: InspectPropertyBreakdown fails closed on null Output/Lines while keeping MapBreakdownLines non-null", () =>
        {
            string root = FindRepoRoot();
            string ext = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs"));
            string core = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.cs"));
            Assert(ext.Contains("if (req.PropertyBreakdownOutput?.Lines == null)", StringComparison.Ordinal) &&
                   ext.Contains("return FailEmpirePreview(q, \"Incomplete\");", StringComparison.Ordinal) &&
                   ext.Contains("Lines = MapBreakdownLines(req.PropertyBreakdownOutput)", StringComparison.Ordinal),
                "InspectPropertyBreakdown must distinguish null Output/Lines as Incomplete before mapping.");
            Assert(core.Contains("private static List<NativeBreakdownLineDto> MapBreakdownLines(PropertyBreakdownOutput output)", StringComparison.Ordinal) &&
                   core.Contains("if (output?.Lines == null) return result;", StringComparison.Ordinal),
                "MapBreakdownLines must remain non-null for existing EmpirePreviewChecks callers.");
        });

        run("SR13-CE-2 (SR15 §1): All 4 DepartmentOfIndustry queue-edit orders expose native CityFlags and SiegeActive on rejection", () =>
        {
            string root = FindRepoRoot();
            string sod = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/SandboxOrderDiagnostics.CityAndEconomy.cs"));
            Assert(sod.Contains("private static readonly FieldInfo FiSettlementCityFlagsCityEcon =", StringComparison.Ordinal) &&
                   sod.Contains("private static readonly FieldInfo FiSettlementSiegeCityEcon =", StringComparison.Ordinal) &&
                   sod.Contains("private static readonly PropertyInfo PiSettlementSiegeEntityCityEcon =", StringComparison.Ordinal) &&
                   sod.Contains("ReadQueueEditCityEcon(rows, seat, removeAt.SettlementGUID, removeAt);", StringComparison.Ordinal) &&
                   sod.Contains("ReadQueueEditCityEcon(rows, seat, removeByGuid.SettlementGUID, removeByGuid);", StringComparison.Ordinal) &&
                   sod.Contains("ReadQueueEditCityEcon(rows, seat, removeByName.SettlementGUID, removeByName);", StringComparison.Ordinal) &&
                   sod.Contains("ReadQueueEditCityEcon(rows, seat, moveQueue.SettlementGUID, moveQueue);", StringComparison.Ordinal) &&
                   sod.Contains("NativeVerdict(rows, seat, \"DepartmentOfIndustry\", order);", StringComparison.Ordinal) &&
                   sod.Contains("cityFlags != CityFlags.None", StringComparison.Ordinal) &&
                   sod.Contains("MaskCityEcon(rows, \"Settlement.CityFlags\", cityFlags);", StringComparison.Ordinal) &&
                   sod.Contains("Record(rows, \"Settlement.SiegeActive\", null, accepted: false);", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.CityAndEconomy.cs must surface native CityFlags and SiegeActive on queue-edit orders.");
        });

        run("SR13-CE-3 (SR15 §1): SandboxOrderDiagnostics preserves Construction(...) diagnostics across all buyout/enqueue orders", () =>
        {
            string root = FindRepoRoot();
            string sod = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/SandboxOrderDiagnostics.cs"));
            foreach (string orderCase in new[]
            {
                "case OrderBuyoutAvailableConstructionWithPopulation pop:Construction(",
                "case OrderBuyoutAvailableConstruction x:Construction(",
                "case OrderBuyoutConstructionAt x:Construction(",
                "case OrderBuyoutConstructionWithPopulationAt x:Construction(",
                "case OrderBuyoutConstructionByGuid x:Construction(",
                "case OrderBuyoutConstructionWithPopulationByGuid x:Construction(",
                "case OrderEnqueueConstructible x:Construction(",
                "case OrderParticipateToEmpireWideConstruction x:Construction("
            })
            {
                Assert(sod.Contains(orderCase, StringComparison.Ordinal),
                    $"SandboxOrderDiagnostics.cs lost Construction(...) diagnostic routing for: {orderCase}");
            }
            Assert(sod.Contains("Validate(\"DepartmentOfIndustry\");", StringComparison.Ordinal) &&
                   sod.Contains("if (rows.Count == 0) ReadCityAndEconomy(rows, seat, order);", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.cs must validate DepartmentOfIndustry and fall through to ReadCityAndEconomy.");
        });

        run("SR13-CE-4: Line caps, pure LF, zero BOM, balanced braces, and strict-gate purity", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap)[] files =
            {
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs", 1000),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.CityAndEconomy.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/SR13CityEconTests.cs", 1000)
            };
            foreach (var (rel, cap) in files)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " must not contain UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = CountLines(text);
                Assert(lines <= cap, $"{rel} exceeded cap ({lines} > {cap}).");
                Assert(!text.Contains('\r'), rel + " must use pure LF.");
                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.Singleline), rel + " has empty catch.");
                Assert(!code.Contains("?? int.MaxValue", StringComparison.Ordinal), rel + " uses ?? int.MaxValue.");
                Assert(!code.Contains(".GetValueOrDefault(", StringComparison.Ordinal), rel + " uses GetValueOrDefault().");
                if (!rel.EndsWith("SR13CityEconTests.cs", StringComparison.Ordinal))
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), rel + " contains ?? 0.");
            }
        });
    }

    private static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int count = text.Count(ch => ch == '\n');
        return text.EndsWith('\n') ? count : count + 1;
    }

    private static int CountBraces(string code)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}') depth--;
        }
        return depth;
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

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
            throw new InvalidOperationException("SR13-CityEcon assertion failed: " + message);
    }
}
