using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_r28_results_hardening.py (R28 P3-P1-1:
/// ResultsPort.Render escapes U+2028/U+2029 and closing script tags in inline HTML JSON).
/// </summary>
public static class SbTestR28ResultsHardeningPort
{
    public static int RunSelfTest(string repoRoot)
    {
        string template = File.ReadAllText(Path.Combine(Path.GetFullPath(repoRoot), "tools", "ScenarioBank", "results.html"), ScenarioJson.Utf8NoBom);
        var item = ResultsPort.Select("Escaping", SbTestResultsPort.MakeSample());
        item["title"] = "line\u2028sep\u2029para</script>";
        var selected = new JsonArray(item);
        string rendered = ResultsPort.Render(selected, null, template);
        ScenarioJson.Check(!rendered.Contains('\u2028') && !rendered.Contains('\u2029'), "raw U+2028/U+2029 stripped");
        ScenarioJson.Check(rendered.Contains("\\u2028", StringComparison.Ordinal) &&
                           rendered.Contains("\\u2029", StringComparison.Ordinal) &&
                           rendered.Contains("\\u003c/script\\u003e", StringComparison.Ordinal),
            "escaped U+2028/U+2029 and </script>");
        Console.WriteLine("SbTestR28ResultsHardeningPort self-test: 1/1 passed");
        return 0;
    }
}
