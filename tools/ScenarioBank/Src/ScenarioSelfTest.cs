using System.Reflection;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// Discovers and runs every public static int RunSelfTest(string repoRoot) across all
/// ScenarioBank ports in this assembly (global or HumankindArena.ScenarioBank namespace).
/// </summary>
internal static class ScenarioSelfTest
{
    internal static int RunAll(string repoRoot)
    {
        string fullRoot = Path.GetFullPath(repoRoot);
        var discovered = typeof(ScenarioSelfTest).Assembly
            .GetTypes()
            .Select(t => (Type: t, Method: t.GetMethod(
                "RunSelfTest",
                BindingFlags.Public | BindingFlags.Static,
                binder: null,
                types: new[] { typeof(string) },
                modifiers: null)))
            .Where(x => x.Method != null && x.Method.ReturnType == typeof(int))
            .OrderBy(x => x.Type.FullName, StringComparer.Ordinal)
            .ToList();

        if (discovered.Count == 0)
        {
            Console.Error.WriteLine("No ScenarioBank port RunSelfTest(string) methods discovered.");
            return 1;
        }

        int failed = 0;
        foreach (var (type, method) in discovered)
        {
            int rc;
            try
            {
                object? res = method!.Invoke(null, new object[] { fullRoot });
                rc = res is int code ? code : 1;
            }
            catch (TargetInvocationException ex)
            {
                Exception inner = ex.InnerException ?? ex;
                string trace = string.Join(" | ", (inner.StackTrace ?? string.Empty)
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim())
                    .Take(4));
                Console.WriteLine($"[FAIL] {type.Name} (exception={inner.GetType().Name}: {inner.Message}) trace=[{trace}]");
                failed++;
                continue;
            }
            Console.WriteLine($"[{(rc == 0 ? "PASS" : "FAIL")}] {type.Name} (exit={rc})");
            if (rc != 0) failed++;
        }

        Console.WriteLine($"SCENARIOBANK SELF-TEST SUMMARY: {discovered.Count - failed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
