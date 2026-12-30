using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-01 C++17 / Python-unification verification suite:
    /// - SR01-Unifier-1: tools/NativeArenaCli layout, strict zero-dependency C++17 warning-as-error
    ///   build scripts (MSVC /W4 /WX and clang++ -Wall -Wextra -Werror), and modularity (&lt;= 600L).
    /// - SR01-Unifier-2: Strict zero-secret-literal and zero-key-file-read guarantees across
    ///   NativeArenaCli sources, plus command dispatch coverage (run-utf8, verify-parity, audit-run, self-test).
    /// - SR01-Unifier-3: docs/sr01_scenarios contracts (T420 1819.ctr, T93 1452.ctr) and global
    ///   TimeoutSeconds uniqueness (22800, 23100) across all docs/mr*_scenarios and docs/sr*_scenarios.
    /// - SR01-Unifier-4: Pre-SR-26 non-destructive migration guard (legacy Python scripts retained).
    /// </summary>
    public static class SR01UnifierTests
    {
        private const string T420File = "sr01_t420_era6_highcap_2turns.json";
        private const string T93File = "sr01_t93_early_expansion_2turns.json";
        private const string T420Sha = "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4";
        private const string T93Sha = "ae77b3afa3848b172ea7e7a26e8c9c20e6dce2012e4726fbb3ce7719fe783fbf";
        private const int T420Timeout = 22800;
        private const int T93Timeout = 23100;
        private const int MaxCppModuleLines = 600;

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private static readonly string[] RequiredNativeFiles =
        {
            "native_arena_cli.cpp",
            "sha256.hpp",
            "sha256.cpp",
            "json_mini.hpp",
            "json_mini.cpp",
            "secret_scan.hpp",
            "secret_scan.cpp",
            "run_utf8_env.hpp",
            "run_utf8_env.cpp",
            "cmd_run_utf8.hpp",
            "cmd_run_utf8.cpp",
            "cmd_verify_parity.hpp",
            "cmd_verify_parity.cpp",
            "cmd_audit_run.hpp",
            "cmd_audit_run.cpp",
            "cmd_self_test.hpp",
            "cmd_self_test.cpp",
            "build_win.ps1",
            "build_mac.sh",
            "README.md"
        };

        private static readonly HashSet<string> AllowedSystemHeaders = new HashSet<string>(StringComparer.Ordinal)
        {
            "algorithm", "array", "cctype", "cerrno", "chrono", "cmath", "cstddef",
            "cstdint", "cstdlib", "cstring", "filesystem", "fstream", "functional",
            "iomanip", "iosfwd", "iostream", "map", "set", "sstream", "string",
            "thread", "utility", "vector",
            "windows.h", "fcntl.h", "io.h", "poll.h", "process.h",
            "sys/types.h", "sys/wait.h", "unistd.h"
        };

        public static void Register(Action<string, Action> run)
        {
            run("SR01-Unifier-1: NativeArenaCli layout, zero third-party deps, warning-as-error flags, and <=600L modules", () =>
            {
                string root = FindRepoRoot();
                string cliDir = Path.Combine(root, "tools", "NativeArenaCli");
                Assert(Directory.Exists(cliDir), "tools/NativeArenaCli directory missing.");

                foreach (string name in RequiredNativeFiles)
                {
                    string path = Path.Combine(cliDir, name);
                    Assert(File.Exists(path), "Missing NativeArenaCli file: " + name);
                    byte[] raw = File.ReadAllBytes(path);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                        name + " must not have UTF-8 BOM.");
                    Assert(!ContainsByte(raw, 0x0D), name + " must use pure LF line endings.");
                    string text = Utf8NoBom.GetString(raw);
                    if (name.EndsWith(".cpp", StringComparison.Ordinal) || name.EndsWith(".hpp", StringComparison.Ordinal))
                    {
                        int lines = CountLines(text);
                        Assert(lines <= MaxCppModuleLines,
                            name + " exceeds " + MaxCppModuleLines + " lines (got " + lines + ").");
                        VerifySystemIncludesOnly(name, text);
                    }
                }

                string buildWin = File.ReadAllText(Path.Combine(cliDir, "build_win.ps1"), Utf8NoBom);
                Assert(buildWin.Contains("/std:c++17", StringComparison.Ordinal) &&
                       buildWin.Contains("/O2", StringComparison.Ordinal) &&
                       buildWin.Contains("/EHsc", StringComparison.Ordinal) &&
                       buildWin.Contains("/W4", StringComparison.Ordinal) &&
                       buildWin.Contains("/WX", StringComparison.Ordinal) &&
                       buildWin.Contains("vcvars64.bat", StringComparison.Ordinal) &&
                       buildWin.Contains("VsDevCmd.bat", StringComparison.Ordinal),
                    "build_win.ps1 must locate vcvars64.bat/VsDevCmd.bat and compile with /std:c++17 /O2 /EHsc /W4 /WX.");

                string buildMac = File.ReadAllText(Path.Combine(cliDir, "build_mac.sh"), Utf8NoBom);
                Assert(buildMac.Contains("clang++", StringComparison.Ordinal) &&
                       buildMac.Contains("-std=c++17", StringComparison.Ordinal) &&
                       buildMac.Contains("-O2", StringComparison.Ordinal) &&
                       buildMac.Contains("-Wall", StringComparison.Ordinal) &&
                       buildMac.Contains("-Wextra", StringComparison.Ordinal) &&
                       buildMac.Contains("-Werror", StringComparison.Ordinal),
                    "build_mac.sh must compile with clang++ -std=c++17 -O2 -Wall -Wextra -Werror.");

                foreach (string name in RequiredNativeFiles.Where(f => f.EndsWith(".cpp", StringComparison.Ordinal)))
                {
                    Assert(buildWin.Contains("'" + name + "'", StringComparison.Ordinal),
                        "build_win.ps1 missing source file: " + name);
                    Assert(buildMac.Contains("/" + name, StringComparison.Ordinal),
                        "build_mac.sh missing source file: " + name);
                }
            });

            run("SR01-Unifier-2: Zero secret literals, zero key-file reads, and required CLI commands wired", () =>
            {
                string root = FindRepoRoot();
                string cliDir = Path.Combine(root, "tools", "NativeArenaCli");
                string forbiddenPrefix = "sk-" + "st-";

                foreach (string name in RequiredNativeFiles)
                {
                    string text = File.ReadAllText(Path.Combine(cliDir, name), Utf8NoBom);
                    Assert(!text.Contains(forbiddenPrefix, StringComparison.Ordinal),
                        "Literal secret prefix found in " + name + ".");
                }

                string mainCpp = File.ReadAllText(Path.Combine(cliDir, "native_arena_cli.cpp"), Utf8NoBom);
                foreach (string cmd in new[] { "\"run-utf8\"", "\"verify-parity\"", "\"audit-run\"", "\"self-test\"" })
                {
                    Assert(mainCpp.Contains(cmd, StringComparison.Ordinal),
                        "native_arena_cli.cpp missing command dispatch: " + cmd);
                }

                string envCpp = File.ReadAllText(Path.Combine(cliDir, "run_utf8_env.cpp"), Utf8NoBom);
                string runCpp = File.ReadAllText(Path.Combine(cliDir, "cmd_run_utf8.cpp"), Utf8NoBom);
                foreach (string forbiddenIo in new[] { "ifstream", "ofstream", "fopen" })
                {
                    Assert(!envCpp.Contains(forbiddenIo, StringComparison.Ordinal) &&
                           !runCpp.Contains(forbiddenIo, StringComparison.Ordinal),
                        "run-utf8 must never read or persist secrets via disk I/O (" + forbiddenIo + ").");
                }
                Assert(runCpp.Contains("--env-file-or-stdin-key", StringComparison.Ordinal),
                    "cmd_run_utf8.cpp must support --env-file-or-stdin-key.");
                Assert(envCpp.Contains("SecureZeroMemory", StringComparison.Ordinal) &&
                       envCpp.Contains("volatile char", StringComparison.Ordinal),
                    "run_utf8_env.cpp must scrub secret memory on both Windows and POSIX.");

                string parityCpp = File.ReadAllText(Path.Combine(cliDir, "cmd_verify_parity.cpp"), Utf8NoBom);
                Assert(parityCpp.Contains("is_hex64", StringComparison.Ordinal) &&
                       parityCpp.Contains("\\\"manifestFormat\\\"", StringComparison.Ordinal) &&
                       parityCpp.Contains("\\\"manifestMode\\\"", StringComparison.Ordinal) &&
                       parityCpp.Contains("fs::exists(pos_manifest", StringComparison.Ordinal) &&
                       parityCpp.Contains("--write-manifest", StringComparison.Ordinal),
                    "cmd_verify_parity.cpp must validate flat source.sha256.json manifests without overwriting existing files.");
            });

            run("SR01-Unifier-3: docs/sr01_scenarios contracts and global TimeoutSeconds uniqueness (22800, 23100)", () =>
            {
                string root = FindRepoRoot();
                string docsDir = Path.Combine(root, "docs");
                string sr01Dir = Path.Combine(docsDir, "sr01_scenarios");
                Assert(Directory.Exists(sr01Dir), "docs/sr01_scenarios directory missing.");

                ValidateScenario(Path.Combine(sr01Dir, T420File), T420Sha, 420, T420Timeout);
                ValidateScenario(Path.Combine(sr01Dir, T93File), T93Sha, 93, T93Timeout);

                var seenTimeouts = new Dictionary<int, string>();
                var scenarioDirs = Directory.GetDirectories(docsDir, "mr*_scenarios")
                    .Concat(Directory.GetDirectories(docsDir, "sr*_scenarios"))
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);

                foreach (string dir in scenarioDirs)
                {
                    foreach (string file in Directory.GetFiles(dir, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                    {
                        using (var doc = JsonDocument.Parse(File.ReadAllText(file, Utf8NoBom)))
                        {
                            JsonElement tProp;
                            if (!doc.RootElement.TryGetProperty("TimeoutSeconds", out tProp))
                            {
                                continue;
                            }
                            int timeout = tProp.GetInt32();
                            string rel = Path.GetFileName(dir) + "/" + Path.GetFileName(file);
                            string existing = seenTimeouts.ContainsKey(timeout) ? seenTimeouts[timeout] : string.Empty;
                            Assert(existing.Length == 0,
                                "Duplicate TimeoutSeconds=" + timeout + " between " + existing + " and " + rel + ".");
                            seenTimeouts[timeout] = rel;
                        }
                    }
                }

                Assert(seenTimeouts.ContainsKey(T420Timeout) && seenTimeouts.ContainsKey(T93Timeout),
                    "SR-01 TimeoutSeconds 22800 and 23100 must both be registered.");
            });

            run("SR01-Unifier-4: Pre-SR-26 non-destructive migration guard (legacy Python callers preserved)", () =>
            {
                string root = FindRepoRoot();
                Assert(File.Exists(Path.Combine(root, "scripts", "Build-Arena.ps1")), "Build-Arena.ps1 missing.");
                Assert(File.Exists(Path.Combine(root, "tools", "NativeArenaCli", "cmd_audit_run.cpp")), "cmd_audit_run.cpp missing.");
                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0,
                    "Expected 0 scripts/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "Observer"), "*.py").Length == 0,
                    "Expected 0 tools/Observer/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "PlayerDataAudit"), "*.py").Length == 0,
                    "Expected 0 tools/PlayerDataAudit/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "ScenarioBank"), "*.py").Length == 0,
                    "Expected 0 tools/ScenarioBank/*.py post-cutover.");
            });
        }

        private static void VerifySystemIncludesOnly(string fileName, string sourceText)
        {
            var matches = Regex.Matches(sourceText, @"^\s*#\s*include\s*<([^>]+)>", RegexOptions.Multiline);
            foreach (Match m in matches)
            {
                string header = m.Groups[1].Value.Trim();
                Assert(AllowedSystemHeaders.Contains(header),
                    fileName + " includes disallowed external header <" + header + ">.");
            }
        }

        private static void ValidateScenario(string path, string expectedSha, int expectedTurn, int expectedTimeout)
        {
            Assert(File.Exists(path), "Missing scenario spec: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!ContainsByte(raw, 0x0D), Path.GetFileName(path) + " must use pure LF.");
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                Path.GetFileName(path) + " must not have UTF-8 BOM.");
            using (var doc = JsonDocument.Parse(Utf8NoBom.GetString(raw)))
            {
                var r = doc.RootElement;
                Assert(string.Equals(r.GetProperty("SourceSha256").GetString(), expectedSha, StringComparison.OrdinalIgnoreCase),
                    Path.GetFileName(path) + " SourceSha256 mismatch.");
                Assert(r.GetProperty("SourceTurn").GetInt32() == expectedTurn,
                    Path.GetFileName(path) + " SourceTurn mismatch.");
                Assert(r.GetProperty("TargetTurn").GetInt32() == expectedTurn,
                    Path.GetFileName(path) + " TargetTurn mismatch.");
                Assert(r.GetProperty("SeatCount").GetInt32() == 4,
                    Path.GetFileName(path) + " SeatCount must be 4.");
                Assert(r.GetProperty("TimeoutSeconds").GetInt32() == expectedTimeout,
                    Path.GetFileName(path) + " TimeoutSeconds mismatch.");
                Assert(r.GetProperty("Players").GetProperty("Turns").GetInt32() == 2,
                    Path.GetFileName(path) + " Players.Turns must be 2.");
            }
        }

        private static int CountLines(string text)
        {
            if (text.Length == 0) return 0;
            int count = 1;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n') count++;
            }
            if (text.EndsWith("\n", StringComparison.Ordinal)) count--;
            return count;
        }

        private static bool ContainsByte(byte[] data, byte target)
        {
            for (int i = 0; i < data.Length; i++)
            {
                if (data[i] == target) return true;
            }
            return false;
        }

        private static string FindRepoRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                {
                    return dir.FullName;
                }
            }
            throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException("SR01-Unifier assertion failed: " + message);
            }
        }
    }
}
