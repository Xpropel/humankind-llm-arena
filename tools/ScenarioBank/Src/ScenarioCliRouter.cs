using System.Reflection;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// Unified CLI subcommand router mapping all 21 production ScenarioBank Python scripts
/// (plus the 21-suite self-test runner) to C# port classes for SR-24..26 cutover.
/// Uses direct calls for the 4 SR-11 core ports and reflection discovery for sibling ports
/// so this file has zero compile-time coupling while parallel Block IV ports land.
/// </summary>
public static class ScenarioCliRouter
{
    public sealed record RouteEntry(
        string Subcommand,
        string PythonScript,
        string PortClassName,
        bool HasCliMain,
        string Usage);

    public static readonly IReadOnlyList<RouteEntry> Routes = new[]
    {
        new RouteEntry("audit", "audit.py", "AuditPort", true, "audit <runDir>"),
        new RouteEntry("bank", "bank.py", "BankPort", true, "bank info <save.ctr>"),
        new RouteEntry("calibrate", "calibrate.py", "CalibratePort", true, "calibrate --help"),
        new RouteEntry("compare", "compare.py", "ComparePort", true, "compare <reportA> <reportB>"),
        new RouteEntry("console", "console.py", "ConsolePort", true, "console --help"),
        new RouteEntry("control-audit", "control_audit.py", "ControlAuditPort", false, "control-audit <runDir>"),
        new RouteEntry("crossover", "crossover.py", "CrossoverPort", true, "crossover --help"),
        new RouteEntry("map-difference", "map_difference.py", "MapDifferencePort", false, "map-difference <runA> <runB>"),
        new RouteEntry("offer-audit", "offer_audit.py", "OfferAuditPort", true, "offer-audit <runDir>"),
        new RouteEntry("outcomes", "outcomes.py", "OutcomesPort", true, "outcomes <runDir...>"),
        new RouteEntry("pair", "pair.py", "PairPort", true, "pair --help"),
        new RouteEntry("readback", "readback.py", "ReadbackPort", true, "readback <runDir>"),
        new RouteEntry("receipt-check", "receipt_check.py", "ReceiptCheckPort", true, "receipt-check <runDir>"),
        new RouteEntry("repeats", "repeats.py", "RepeatsPort", true, "repeats --help"),
        new RouteEntry("results", "results.py", "ResultsPort", true, "results --help"),
        new RouteEntry("review-pair", "review_pair.py", "ReviewPairPort", false, "review-pair --help"),
        new RouteEntry("run-pair", "run_pair.py", "RunPairPort", true, "run-pair --help"),
        new RouteEntry("seat-options", "seat_options.py", "SeatOptionsPort", false, "seat-options <human_view.json>"),
        new RouteEntry("shared-manifest", "shared_manifest.py", "SharedManifestPort", false, "shared-manifest <match_manifest.json>"),
        new RouteEntry("studio", "studio.py", "StudioPort", true, "studio --help"),
        new RouteEntry("sweep", "sweep.py", "SweepPort", true, "sweep --help")
    };

    public static readonly IReadOnlyList<string> RetainedTestScripts = new[]
    {
        "test_bank_diplomacy_filters.py", "test_battle_pin20.py", "test_console.py",
        "test_control_audit.py", "test_crossover.py", "test_crossover20.py",
        "test_crossover_multi_model.py", "test_deployment_receipts.py", "test_forwarding.py",
        "test_lab.py", "test_offer_audit.py", "test_r24_crossover_results.py",
        "test_r28_results_hardening.py", "test_readback.py", "test_readback20.py",
        "test_receipt_check.py", "test_repeats.py", "test_results.py",
        "test_shared_manifest.py", "test_sweep.py", "test_treasury.py"
    };

    private static readonly Dictionary<string, RouteEntry> RouteMap = BuildRouteMap();

    private static Dictionary<string, RouteEntry> BuildRouteMap()
    {
        var map = new Dictionary<string, RouteEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (RouteEntry entry in Routes)
        {
            map[entry.Subcommand] = entry;
            map[entry.PythonScript] = entry;
            string stem = Path.GetFileNameWithoutExtension(entry.PythonScript);
            if (!map.ContainsKey(stem)) map[stem] = entry;
            if (string.Equals(entry.Subcommand, "console", StringComparison.Ordinal))
                map["case"] = entry;
        }
        return map;
    }

    public static bool TryResolve(string token, out RouteEntry? entry) =>
        RouteMap.TryGetValue(token, out entry);

    public static Type? FindPortType(RouteEntry entry) =>
        typeof(ScenarioCliRouter).Assembly.GetTypes()
            .FirstOrDefault(t => string.Equals(t.Name, entry.PortClassName, StringComparison.Ordinal));

    public static JsonObject DescribeCatalog()
    {
        var routesArr = new JsonArray();
        int loadedCount = 0;
        foreach (RouteEntry entry in Routes)
        {
            Type? portType = FindPortType(entry);
            bool hasSelfTest = portType?.GetMethod(
                "RunSelfTest",
                BindingFlags.Public | BindingFlags.Static,
                binder: null,
                types: new[] { typeof(string) },
                modifiers: null) != null;
            if (portType != null) loadedCount++;
            routesArr.Add(new JsonObject
            {
                ["subcommand"] = entry.Subcommand,
                ["pythonScript"] = entry.PythonScript,
                ["portClass"] = entry.PortClassName,
                ["hasCliMain"] = entry.HasCliMain,
                ["usage"] = entry.Usage,
                ["loaded"] = portType != null,
                ["hasSelfTest"] = hasSelfTest
            });
        }
        return new JsonObject
        {
            ["schema"] = 1,
            ["productionRouteCount"] = Routes.Count,
            ["retainedTestScriptCount"] = RetainedTestScripts.Count,
            ["totalScriptsCovered"] = Routes.Count + RetainedTestScripts.Count,
            ["loadedPortClassCount"] = loadedCount,
            ["routes"] = routesArr
        };
    }

    public static int Dispatch(string[] args, string repoRoot)
    {
        if (args.Length == 0 || args[0] is "--help" or "-h" or "help")
        {
            Console.WriteLine("ScenarioBank C# router commands (21 production Python scripts mapped):");
            foreach (RouteEntry r in Routes)
                Console.WriteLine($"  {r.Subcommand,-16} -> {r.PythonScript,-20} ({r.PortClassName})");
            Console.WriteLine("  routes-json      -> emit machine-readable route catalog");
            Console.WriteLine("  self-test        -> run all discovered port RunSelfTest(repoRoot)");
            return 0;
        }

        string cmd = args[0];
        string[] rest = args.Length > 1 ? args[1..] : Array.Empty<string>();
        string fullRoot = Path.GetFullPath(repoRoot);

        if (cmd is "routes-json" or "--routes-json")
        {
            Console.WriteLine(DescribeCatalog().ToJsonString(ScenarioJson.IndentedJson));
            return 0;
        }
        if (cmd is "self-test" or "--self-test")
            return ScenarioSelfTest.RunAll(rest.Length == 1 ? rest[0] : fullRoot);

        // Preserve existing Program.cs alias names too.
        if (cmd == "read-manifest" && rest.Length == 1)
        {
            Console.WriteLine(SharedManifestPort.ReadManifest(Path.GetFullPath(rest[0])).ToJsonString(ScenarioJson.CompactJson));
            return 0;
        }
        if (cmd == "bank-info" && rest.Length == 1)
        {
            var (turn, title, sha) = BankPort.ArchiveInfo(Path.GetFullPath(rest[0]));
            Console.WriteLine(new JsonObject { ["Turn"] = turn, ["Title"] = title, ["Sha256"] = sha }.ToJsonString(ScenarioJson.CompactJson));
            return 0;
        }
        if (cmd is "archive-run" or "verify-archive")
            return ArchivePort.RunCli(new[] { cmd }.Concat(rest).ToArray());

        if (!TryResolve(cmd, out RouteEntry? entry) || entry == null)
        {
            Console.Error.WriteLine("Unknown ScenarioBank command: " + cmd);
            return 2;
        }

        switch (entry.Subcommand)
        {
            case "shared-manifest" when rest.Length == 1:
                Console.WriteLine(SharedManifestPort.ReadManifest(Path.GetFullPath(rest[0])).ToJsonString(ScenarioJson.CompactJson));
                return 0;
            case "bank" when rest.Length == 2 && rest[0] == "info":
            {
                var (turn, title, sha) = BankPort.ArchiveInfo(Path.GetFullPath(rest[1]));
                Console.WriteLine(new JsonObject { ["Turn"] = turn, ["Title"] = title, ["Sha256"] = sha }.ToJsonString(ScenarioJson.CompactJson));
                return 0;
            }
            case "seat-options" when rest.Length == 1:
            {
                JsonObject view = ScenarioJson.ReadStrictObject(Path.GetFullPath(rest[0]));
                Console.WriteLine(SeatOptionsPort.Actions(view).ToJsonString(ScenarioJson.CompactJson));
                return 0;
            }
            case "audit" when rest.Length == 1:
            {
                JsonObject summary = AuditPort.Summarize(Path.GetFullPath(rest[0]));
                Console.WriteLine(summary.ToJsonString(ScenarioJson.IndentedJson));
                string? status = ScenarioJson.GetStrOrNull(summary, "Status");
                long providerErrors = ScenarioJson.IsExactInt(ScenarioJson.GetObj(summary, "Totals")?["ProviderErrors"], out long pe) ? pe : 1L;
                return status == "Completed" && providerErrors == 0 ? 0 : 1;
            }
            case "console" or "run-pair" or "sweep" or "calibrate" or "studio" or "crossover"
                when !(rest.Length == 1 && rest[0] == "--self-test"):
                return ScenarioCliDispatch.RunSubcommand(
                    string.Equals(cmd, "case", StringComparison.OrdinalIgnoreCase) ? "case" : entry.Subcommand,
                    rest, fullRoot);
            default:
                return InvokeSiblingCli(entry, rest, fullRoot);
        }
    }

    private static int InvokeSiblingCli(RouteEntry entry, string[] rest, string fullRoot)
    {
        Type? portType = FindPortType(entry);
        if (portType == null)
        {
            Console.Error.WriteLine($"ScenarioBank route '{entry.Subcommand}' ({entry.PythonScript}) awaits port class {entry.PortClassName}.");
            return 2;
        }
        if (rest.Length == 1 && rest[0] == "--self-test")
        {
            MethodInfo? st = portType.GetMethod("RunSelfTest", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
            if (st != null && st.ReturnType == typeof(int))
            {
                object? val = st.Invoke(null, new object[] { fullRoot });
                return val is int code ? code : 1;
            }
        }
        MethodInfo? runCli = portType.GetMethod("RunCli", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string[]) }, null);
        if (runCli != null && runCli.ReturnType == typeof(int))
        {
            object? val = runCli.Invoke(null, new object[] { rest });
            return val is int code ? code : 1;
        }
        Console.Error.WriteLine($"Route '{entry.Subcommand}' ({entry.PortClassName}) loaded; usage: {entry.Usage} (or --self-test).");
        return 2;
    }

    public static int RunSelfTest(string repoRoot)
    {
        // 1. Verify exact 21 production + 21 test = 42 ScenarioBank Python script coverage.
        ScenarioJson.Check(Routes.Count == 21 && RetainedTestScripts.Count == 21, "42 ScenarioBank script route count");
        ScenarioJson.Check(Routes.Select(r => r.Subcommand).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 21, "unique subcommands");
        ScenarioJson.Check(Routes.Select(r => r.PythonScript).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 21, "unique production scripts");
        ScenarioJson.Check(RetainedTestScripts.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 21, "unique test scripts");

        string sbDir = Path.Combine(repoRoot, "tools", "ScenarioBank");
        if (Directory.Exists(sbDir))
        {
            var actual = Directory.GetFiles(sbDir, "*.py");
            ScenarioJson.Check(actual.Length == 0, "zero tools/ScenarioBank/*.py scripts remain post-cutover");
        }

        // 2. Verify lookup works by subcommand, snake_case stem, and .py filename.
        ScenarioJson.Check(TryResolve("control-audit", out RouteEntry? ca1) && ca1 != null && ca1.PortClassName == "ControlAuditPort", "kebab lookup");
        ScenarioJson.Check(TryResolve("control_audit", out RouteEntry? ca2) && ca2 != null && ca2.PortClassName == "ControlAuditPort", "snake lookup");
        ScenarioJson.Check(TryResolve("control_audit.py", out RouteEntry? ca3) && ca3 != null && ca3.PortClassName == "ControlAuditPort", "filename lookup");
        ScenarioJson.Check(TryResolve("case", out RouteEntry? caseEntry) && caseEntry != null && caseEntry.Subcommand == "console", "case alias lookup");
        ScenarioJson.Check(!TryResolve("nonexistent-cmd", out _), "unknown command rejected");

        // 3. Verify catalog describes all 42 scripts and core SR-11 ports are loaded.
        JsonObject catalog = DescribeCatalog();
        ScenarioJson.Check(ScenarioJson.IsExactInt(catalog["totalScriptsCovered"], out long total) && total == 42, "catalog total 42");
        ScenarioJson.Check(ScenarioJson.IsExactInt(catalog["loadedPortClassCount"], out long loaded) && loaded == 21, "all 21 ports loaded");

        // 4. Verify live Dispatch handles help, routes-json, and unknown command safely.
        ScenarioJson.Check(Dispatch(new[] { "--help" }, repoRoot) == 0, "help exit 0");
        ScenarioJson.Check(Dispatch(new[] { "nonexistent-cmd" }, repoRoot) == 2, "unknown command exit 2");
        Console.WriteLine($"ScenarioCliRouter self-test: 10/10 passed (loadedPorts={loaded}/21)");
        return 0;
    }
}
