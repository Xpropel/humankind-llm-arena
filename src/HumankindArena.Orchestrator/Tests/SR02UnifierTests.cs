using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-02 C#/C++ unification verification suite:
    /// - SR02-Unifier-1: C# port of Build-Native411Matrix.py in tools/PlayerDataAudit (--build-411-matrix)
    ///   matches docs/Native411RouteAnd13SystemMatrix.{json,md} byte-for-byte (exact SHA-256).
    /// - SR02-Unifier-2: C++17 audit_extras.{hpp,cpp} &amp; audit_scoreboard_manifest.{hpp,cpp} parity
    ///   modules (&lt;= 600L, zero external deps, zero secret literal, wired into Win/Mac build scripts).
    /// - SR02-Unifier-3: docs/sr02_scenarios contracts (T202 1561.ctr, T296 1655.ctr) and global
    ///   TimeoutSeconds uniqueness (23400, 23700) across all mr*_scenarios and sr*_scenarios.
    /// - SR02-Unifier-4: Pre-SR-26 non-destructive guard (all 10 scripts/*.py retained).
    /// </summary>
    public static class SR02UnifierTests
    {
        private const string MatrixJsonSha = "92c23eb4456f0e3a8a11dd633143aef89f62393bb1378bfd4bd9d7f023057c5d";
        private const string MatrixMdSha = "dd913d4aa4ed01636fece0aff84bac568f8797b0a852fdbb287515fa9ca82fe1";
        private const string T202File = "sr02_t202_mid_era5_transition_2turns.json";
        private const string T296File = "sr02_t296_era5_transition_2turns.json";
        private const string T202Sha = "25875d78dc24d67608f6fee3349eaad4f1d2ffc5c198e271e7365791689024c7";
        private const string T296Sha = "b6f0cab1a15af162bc9b8a87208fffc459729a7249c6a3de9087dad352b366a1";
        private const int T202Timeout = 23400;
        private const int T296Timeout = 23700;
        private const int MaxCppModuleLines = 600;
        private const int MaxCsLines = 1000;

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private static readonly string[] NewNativeModules =
        {
            "audit_extras.hpp",
            "audit_extras.cpp",
            "audit_scoreboard_manifest.hpp",
            "audit_scoreboard_manifest.cpp"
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
            run("SR02-Unifier-1: PlayerDataAudit --build-411-matrix C# port matches Native411RouteAnd13SystemMatrix byte-for-byte", () =>
            {
                string root = FindRepoRoot();
                string pdaDir = Path.Combine(root, "tools", "PlayerDataAudit");
                string forbiddenPrefix = "sk-" + "st-";

                foreach (string file in new[] { "Native411MatrixData.cs", "Native411MatrixBuilder.cs", "Program.cs" })
                {
                    string path = Path.Combine(pdaDir, file);
                    Assert(File.Exists(path), "Missing PlayerDataAudit file: " + file);
                    byte[] raw = File.ReadAllBytes(path);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                        file + " must not contain UTF-8 BOM.");
                    Assert(!ContainsByte(raw, 0x0D), file + " must use pure LF.");
                    string text = Utf8NoBom.GetString(raw);
                    Assert(CountLines(text) <= MaxCsLines, file + " exceeds 1,000 lines.");
                    Assert(!text.Contains(forbiddenPrefix, StringComparison.Ordinal), file + " contains secret prefix.");
                }

                string programCs = File.ReadAllText(Path.Combine(pdaDir, "Program.cs"), Utf8NoBom);
                Assert(programCs.Contains("--build-411-matrix", StringComparison.Ordinal) &&
                       programCs.Contains("Native411MatrixBuilder.RunCli", StringComparison.Ordinal),
                    "Program.cs must wire --build-411-matrix to Native411MatrixBuilder.RunCli.");

                string jsonPath = Path.Combine(root, "docs", "Native411RouteAnd13SystemMatrix.json");
                string mdPath = Path.Combine(root, "docs", "Native411RouteAnd13SystemMatrix.md");
                Assert(Sha256Lower(File.ReadAllBytes(jsonPath)) == MatrixJsonSha,
                    "docs/Native411RouteAnd13SystemMatrix.json SHA-256 mismatch.");
                Assert(Sha256Lower(File.ReadAllBytes(mdPath)) == MatrixMdSha,
                    "docs/Native411RouteAnd13SystemMatrix.md SHA-256 mismatch.");

                string relDll = Path.Combine(pdaDir, "bin", "Release", "net8.0", "PlayerDataAudit.dll");
                string dbgDll = Path.Combine(pdaDir, "bin", "Debug", "net8.0", "PlayerDataAudit.dll");
                string dllPath = File.Exists(relDll) ? relDll : dbgDll;
                Assert(File.Exists(dllPath), "PlayerDataAudit.dll not found under Release or Debug.");

                var psi = new ProcessStartInfo
                {
                    FileName = "dotnet",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                psi.ArgumentList.Add(dllPath);
                psi.ArgumentList.Add(root);
                psi.ArgumentList.Add("--build-411-matrix");
                psi.ArgumentList.Add("--check");
                using (var proc = Process.Start(psi))
                {
                    Assert(proc != null, "Failed to start dotnet PlayerDataAudit --build-411-matrix --check.");
                    var outTask = proc!.StandardOutput.ReadToEndAsync();
                    var errTask = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(60000))
                    {
                        proc.Kill(entireProcessTree: true);
                        throw new InvalidOperationException("ASSERT FAILED: PlayerDataAudit --build-411-matrix --check timed out.");
                    }
                    string stdout = outTask.GetAwaiter().GetResult();
                    string stderr = errTask.GetAwaiter().GetResult();
                    Assert(proc.ExitCode == 0 &&
                           stdout.Contains("jsonMatch=True", StringComparison.Ordinal) &&
                           stdout.Contains("mdMatch=True", StringComparison.Ordinal) &&
                           stdout.Contains(MatrixJsonSha, StringComparison.Ordinal) &&
                           stdout.Contains(MatrixMdSha, StringComparison.Ordinal),
                        "C# --build-411-matrix --check failed (exit " + proc.ExitCode + "): " + stdout + stderr);
                }
            });

            run("SR02-Unifier-2: NativeArenaCli C++17 audit parity modules wired and <=600L with zero external deps", () =>
            {
                string root = FindRepoRoot();
                string cliDir = Path.Combine(root, "tools", "NativeArenaCli");
                string forbiddenPrefix = "sk-" + "st-";

                foreach (string name in NewNativeModules)
                {
                    string path = Path.Combine(cliDir, name);
                    Assert(File.Exists(path), "Missing NativeArenaCli module: " + name);
                    byte[] raw = File.ReadAllBytes(path);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                        name + " must not contain UTF-8 BOM.");
                    Assert(!ContainsByte(raw, 0x0D), name + " must use pure LF.");
                    string text = Utf8NoBom.GetString(raw);
                    Assert(CountLines(text) <= MaxCppModuleLines, name + " exceeds 600 lines.");
                    Assert(!text.Contains(forbiddenPrefix, StringComparison.Ordinal), name + " contains secret prefix.");
                    foreach (Match m in Regex.Matches(text, @"^\s*#\s*include\s*<([^>]+)>", RegexOptions.Multiline))
                    {
                        string hdr = m.Groups[1].Value.Trim();
                        Assert(AllowedSystemHeaders.Contains(hdr), name + " includes disallowed header <" + hdr + ">.");
                    }
                }

                string buildWin = File.ReadAllText(Path.Combine(cliDir, "build_win.ps1"), Utf8NoBom);
                string buildMac = File.ReadAllText(Path.Combine(cliDir, "build_mac.sh"), Utf8NoBom);
                foreach (string cpp in NewNativeModules.Where(f => f.EndsWith(".cpp", StringComparison.Ordinal)))
                {
                    Assert(buildWin.Contains("'" + cpp + "'", StringComparison.Ordinal),
                        "build_win.ps1 missing " + cpp);
                    Assert(buildMac.Contains("/" + cpp, StringComparison.Ordinal),
                        "build_mac.sh missing " + cpp);
                }

                string cmdAudit = File.ReadAllText(Path.Combine(cliDir, "cmd_audit_run.cpp"), Utf8NoBom);
                Assert(CountLines(cmdAudit) <= MaxCppModuleLines, "cmd_audit_run.cpp exceeds 600 lines.");
                foreach (string token in new[]
                {
                    "audit_session_complete_markers",
                    "audit_action_audit_rows",
                    "audit_native_scoreboard",
                    "audit_match_manifest",
                    "--require-scoreboard",
                    "--require-action-audit"
                })
                {
                    Assert(cmdAudit.Contains(token, StringComparison.Ordinal),
                        "cmd_audit_run.cpp missing parity hook: " + token);
                }
            });

            run("SR02-Unifier-3: docs/sr02_scenarios contracts and global TimeoutSeconds uniqueness (23400, 23700)", () =>
            {
                string root = FindRepoRoot();
                string docsDir = Path.Combine(root, "docs");
                string sr02Dir = Path.Combine(docsDir, "sr02_scenarios");
                Assert(Directory.Exists(sr02Dir), "docs/sr02_scenarios missing.");

                ValidateScenario(Path.Combine(sr02Dir, T202File), T202Sha, 202, T202Timeout);
                ValidateScenario(Path.Combine(sr02Dir, T296File), T296Sha, 296, T296Timeout);

                var seenTimeouts = new Dictionary<int, string>();
                var dirs = Directory.GetDirectories(docsDir, "mr*_scenarios")
                    .Concat(Directory.GetDirectories(docsDir, "sr*_scenarios"))
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);

                foreach (string dir in dirs)
                {
                    foreach (string file in Directory.GetFiles(dir, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                    {
                        using (var doc = JsonDocument.Parse(File.ReadAllText(file, Utf8NoBom)))
                        {
                            JsonElement tProp;
                            if (!doc.RootElement.TryGetProperty("TimeoutSeconds", out tProp)) continue;
                            int timeout = tProp.GetInt32();
                            string rel = Path.GetFileName(dir) + "/" + Path.GetFileName(file);
                            string existing = seenTimeouts.ContainsKey(timeout) ? seenTimeouts[timeout] : string.Empty;
                            Assert(existing.Length == 0,
                                "Duplicate TimeoutSeconds=" + timeout + " between " + existing + " and " + rel + ".");
                            seenTimeouts[timeout] = rel;
                        }
                    }
                }
                Assert(seenTimeouts.ContainsKey(T202Timeout) && seenTimeouts.ContainsKey(T296Timeout),
                    "SR-02 TimeoutSeconds 23400 and 23700 must be registered.");
            });

            run("SR02-Unifier-4: Post-cutover zero scripts/*.py guard (Native411MatrixBuilder.cs active)", () =>
            {
                string root = FindRepoRoot();
                Assert(File.Exists(Path.Combine(root, "tools", "PlayerDataAudit", "Native411MatrixBuilder.cs")),
                    "tools/PlayerDataAudit/Native411MatrixBuilder.cs missing.");
                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0,
                    "Expected 0 scripts/*.py post-cutover.");
            });
        }

        private static void ValidateScenario(string path, string expectedSha, int expectedTurn, int expectedTimeout)
        {
            Assert(File.Exists(path), "Missing scenario spec: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!ContainsByte(raw, 0x0D), Path.GetFileName(path) + " must use pure LF.");
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                Path.GetFileName(path) + " must not contain UTF-8 BOM.");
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

        private static string Sha256Lower(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty).ToLowerInvariant();
            }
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
                throw new InvalidOperationException("SR02-Unifier assertion failed: " + message);
            }
        }
    }
}
