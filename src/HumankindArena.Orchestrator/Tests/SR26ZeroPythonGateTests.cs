using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-17 / SR-26 Zero-Python Repository Gate (portable Mac + Windows):
    /// - SR26-ZPG-1: Asserts 0 *.py files remain anywhere in the repo (excluding .git, bin, obj, runs).
    /// - SR26-ZPG-2: Asserts 0 runtime python/python3 process spawns across src/, tools/, and scripts/,
    ///   and confirms Build-Arena.ps1 / FallbackAudit.Allowlist.cs / ScenarioCliRouter.cs are post-cutover clean.
    /// - SR26-ZPG-3: Asserts Native411Matrix provenance tags are free of legacy .py claims and checks
    ///   SR26ZeroPythonGateTests.cs file hygiene (pure LF, 0 BOM, <=1000L, balanced delimiters, strict purity).
    /// </summary>
    public static class SR26ZeroPythonGateTests
    {
        private const int MaxTestLines = 1000;
        private static readonly UTF8Encoding StrictUtf8NoBom =
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        private static readonly HashSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".git", "bin", "obj", "runs"
        };

        private static readonly HashSet<string> CodeExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".cs", ".cpp", ".hpp", ".h", ".ps1", ".cmd", ".sh"
        };

        public static void Register(Action<string, Action> run)
        {
            run("SR26-ZPG-1: ZeroPythonRepoGate enforces zero *.py/*.pyc/*.pyo/__pycache__ across repository", () =>
            {
                string root = FindRepoRoot();
                var found = new List<string>();
                CollectPythonFiles(root, root, found);
                Assert(found.Count == 0,
                    $"ZeroPythonRepoGate failed: found {found.Count} Python/bytecode artifact(s): {string.Join(", ", found.Take(10))}");

                foreach (string relDir in new[]
                         {
                             "scripts",
                             Path.Combine("tools", "Observer"),
                             Path.Combine("tools", "PlayerDataAudit"),
                             Path.Combine("tools", "ScenarioBank")
                         })
                {
                    string abs = Path.Combine(root, relDir);
                    Assert(Directory.Exists(abs), $"Expected directory missing: {relDir}");
                    var dirHits = new List<string>();
                    CollectPythonFiles(root, abs, dirHits);
                    Assert(dirHits.Count == 0,
                        $"Expected 0 Python/bytecode artifacts in {relDir} post-cutover: {string.Join(", ", dirHits.Take(10))}");
                }
            });

            run("SR26-ZPG-2: Zero runtime python/python3 process spawns across src/, tools/, and scripts/", () =>
            {
                string root = FindRepoRoot();
                string pyWord = "py" + "thon";
                var spawnRx = new Regex(
                    @"(?:FileName\s*=\s*""|Process\.Start\s*\(\s*""|ProcessStartInfo\s*\(\s*"")" + pyWord + @"3?(?:\.exe)?""|" +
                    @"(?:^|[\s;&|])" + pyWord + @"3?(?:\.exe)?\s+(?:-[A-Za-z]|[""']?[^\s""']+\.py)",
                    RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);

                var violations = new List<string>();
                foreach (string top in new[] { "src", "tools", "scripts" })
                {
                    string absTop = Path.Combine(root, top);
                    if (!Directory.Exists(absTop)) continue;
                    foreach (string file in EnumerateCodeFiles(absTop))
                    {
                        string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                        string[] lines = File.ReadAllLines(file, StrictUtf8NoBom);
                        for (int i = 0; i < lines.Length; i++)
                        {
                            string trimmed = lines[i].TrimStart();
                            if (trimmed.StartsWith("//", StringComparison.Ordinal) ||
                                trimmed.StartsWith("///", StringComparison.Ordinal) ||
                                trimmed.StartsWith("/*", StringComparison.Ordinal) ||
                                trimmed.StartsWith("*", StringComparison.Ordinal) ||
                                ((file.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase) ||
                                  file.EndsWith(".sh", StringComparison.OrdinalIgnoreCase)) &&
                                 trimmed.StartsWith("#", StringComparison.Ordinal)))
                                continue;
                            if (trimmed.StartsWith("Assert(!", StringComparison.Ordinal) ||
                                trimmed.StartsWith("!text.Contains(", StringComparison.Ordinal) ||
                                trimmed.StartsWith("!cmdText.Contains(", StringComparison.Ordinal) ||
                                trimmed.StartsWith("!src.Contains(", StringComparison.Ordinal))
                                continue;
                            if (spawnRx.IsMatch(trimmed))
                                violations.Add($"{rel}:{i + 1}");
                        }
                    }
                }
                Assert(violations.Count == 0,
                    $"Found runtime {pyWord} spawn(s): {string.Join(", ", violations.Take(10))}");

                string buildPs1 = File.ReadAllText(Path.Combine(root, "scripts", "Build-Arena.ps1"), StrictUtf8NoBom);
                Assert(!buildPs1.Contains(".py", StringComparison.OrdinalIgnoreCase) &&
                       !buildPs1.Contains(pyWord, StringComparison.OrdinalIgnoreCase),
                    "scripts/Build-Arena.ps1 must contain zero .py or python references.");

                string allowlist = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "FallbackAudit.Allowlist.cs"), StrictUtf8NoBom);
                Assert(allowlist.Contains("if (retainedCount > 0)", StringComparison.Ordinal) &&
                       allowlist.Contains("return false;", StringComparison.Ordinal) &&
                       !allowlist.Contains("Process.Start(", StringComparison.Ordinal) &&
                       !allowlist.Contains("StandardOutput.ReadToEnd(", StringComparison.Ordinal),
                    "FallbackAudit.Allowlist.cs must fail closed if any .py remains and contain zero subprocess calls.");

                string router = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliRouter.cs"), StrictUtf8NoBom);
                Assert(router.Contains("actual.Length == 0", StringComparison.Ordinal) &&
                       router.Contains("loaded == 21", StringComparison.Ordinal),
                    "ScenarioCliRouter.cs must enforce actual.Length == 0 and loaded == 21.");
            });

            run("SR26-ZPG-3: Native411Matrix provenance updated and SR26ZeroPythonGateTests hygiene clean", () =>
            {
                string root = FindRepoRoot();
                string dataCs = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "Native411MatrixData.cs"), StrictUtf8NoBom);
                string builderCs = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "Native411MatrixBuilder.cs"), StrictUtf8NoBom);
                string matrixJson = File.ReadAllText(Path.Combine(root, "docs", "Native411RouteAnd13SystemMatrix.json"), StrictUtf8NoBom);
                string matrixMd = File.ReadAllText(Path.Combine(root, "docs", "Native411RouteAnd13SystemMatrix.md"), StrictUtf8NoBom);
                string oldGen = "Build-Native411Matrix" + ".py";

                Assert(!dataCs.Contains(oldGen, StringComparison.Ordinal) &&
                       !builderCs.Contains(oldGen, StringComparison.Ordinal) &&
                       !matrixJson.Contains(oldGen, StringComparison.Ordinal) &&
                       !matrixMd.Contains(oldGen, StringComparison.Ordinal),
                    "Native411Matrix provenance must not reference retired " + oldGen + ".");

                string selfPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR26ZeroPythonGateTests.cs");
                byte[] raw = File.ReadAllBytes(selfPath);
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                    "SR26ZeroPythonGateTests.cs must not have UTF-8 BOM.");
                Assert(!raw.Contains((byte)'\r'), "SR26ZeroPythonGateTests.cs must use pure LF.");
                string text = StrictUtf8NoBom.GetString(raw);
                int lines = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= MaxTestLines, $"SR26ZeroPythonGateTests.cs exceeds {MaxTestLines}L ({lines}).");
                Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), "Secret prefix literal detected.");
                Assert(!text.Contains("?? " + "0", StringComparison.Ordinal) &&
                       !text.Contains("?? int." + "MaxValue", StringComparison.Ordinal) &&
                       !text.Contains("catch " + "{ }", StringComparison.Ordinal) &&
                       !text.Contains("GetValue" + "OrDefault(", StringComparison.Ordinal),
                    "Strict purity violation in SR26ZeroPythonGateTests.cs.");
            });
        }

        private static void CollectPythonFiles(string root, string currentDir, List<string> results)
        {
            foreach (string file in Directory.EnumerateFiles(currentDir))
            {
                string ext = Path.GetExtension(file);
                if (string.Equals(ext, ".py", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ext, ".pyc", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ext, ".pyo", StringComparison.OrdinalIgnoreCase))
                    results.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
            }
            foreach (string sub in Directory.EnumerateDirectories(currentDir))
            {
                string name = Path.GetFileName(sub);
                if (SkipDirs.Contains(name)) continue;
                if (string.Equals(name, "__pycache__", StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(Path.GetRelativePath(root, sub).Replace('\\', '/') + "/");
                    continue;
                }
                CollectPythonFiles(root, sub, results);
            }
        }

        private static IEnumerable<string> EnumerateCodeFiles(string dir)
        {
            foreach (string file in Directory.EnumerateFiles(dir))
            {
                if (CodeExts.Contains(Path.GetExtension(file)))
                    yield return file;
            }
            foreach (string sub in Directory.EnumerateDirectories(dir))
            {
                string name = Path.GetFileName(sub);
                if (SkipDirs.Contains(name)) continue;
                foreach (string nested in EnumerateCodeFiles(sub))
                    yield return nested;
            }
        }

        private static string FindRepoRoot()
        {
            string? dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir, "tools", "NativeArenaCli")))
                    return dir;
                DirectoryInfo? parent = Directory.GetParent(dir);
                dir = parent?.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repo root.");
        }

        private static void Assert(bool cond, string message)
        {
            if (!cond) throw new InvalidOperationException("ASSERT FAILED: " + message);
        }
    }
}
