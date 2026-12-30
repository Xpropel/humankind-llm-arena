using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-23 ScenarioBank port-parity suite (bank.py, shared_manifest.py, seat_options.py):
    /// - SR23-SocDiplo-1: BankPort ZIP CRC verification, \z SemverRegex, Wars=[true] --no-war guard, and SharedManifestPort JsonException handling.
    /// - SR23-SocDiplo-2: SeatOptionsPort Population overflow check, IncomingSurrenders malformed winner/loser fail-closed, GuidKey bool/array/non-positive rejection, DepositOptions strict TerritoryIndex, and DebtDecisions Meta.Turn=null fail-closed.
    /// - SR23-SocDiplo-3: Optional live ScenarioBank CLI smoke checks (when DLL is built) verifying corrupted AI.bin CRC fails bank-info and malformed/array/NaN JSON fails read-manifest cleanly with exit 2.
    /// - SR23-SocDiplo-4: Line-cap (&lt;=500L ports, &lt;=1000L test), pure-LF, zero-BOM, secret-free, and strict purity across SR-23 owned files.
    /// </summary>
    public static class SR23SocDiploTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR23-SocDiplo-1: BankPort CRC/semver/no-war and SharedManifestPort JsonException parity pins", () =>
            {
                string repo = FindRepoRoot();
                string bank = ReadRel(repo, "tools/ScenarioBank/Src/BankPort.cs");
                string manifest = ReadRel(repo, "tools/ScenarioBank/Src/SharedManifestPort.cs");

                Assert(bank.Contains(@"^[0-9]+\.[0-9]+\.[0-9]+\z", StringComparison.Ordinal),
                    "BankPort SemverRegex must anchor with \\z.");
                Assert(bank.Contains("foreach (ZipArchiveEntry entry in zip.Entries)", StringComparison.Ordinal) &&
                       bank.Contains("verifyStream.Read(crcBuf", StringComparison.Ordinal),
                    "BankPort.ArchiveInfo must read all zip entries to validate CRC-32.");
                Assert(bank.Contains("if (opt.NoWar && rawWars.Count > 0) return false;", StringComparison.Ordinal),
                    "BankPort.MatchesSeat must reject non-empty Wars (even non-int entries like true) under --no-war.");
                Assert(manifest.Contains("System.Text.Json.JsonException", StringComparison.Ordinal) &&
                       manifest.Contains("DecoderFallbackException", StringComparison.Ordinal) &&
                       manifest.Contains("throw new InvalidDataException", StringComparison.Ordinal),
                    "SharedManifestPort.ReadManifest must convert JsonException/DecoderFallbackException to InvalidDataException.");
            });

            run("SR23-SocDiplo-2: SeatOptionsPort overflow, IncomingSurrenders, GuidKey, TerritoryIndex, and DebtDecisions Meta.Turn=null guards", () =>
            {
                string repo = FindRepoRoot();
                string seat = ReadRel(repo, "tools/ScenarioBank/Src/SeatOptionsPort.cs");
                string deposits = ReadRel(repo, "tools/ScenarioBank/Src/SeatOptionsPort.Deposits.cs");

                Assert(seat.Contains("checked(total + dec)", StringComparison.Ordinal) &&
                       seat.Contains("catch (OverflowException) { return null; }", StringComparison.Ordinal),
                    "SeatOptionsPort.Population must guard cumulative decimal overflow.");
                Assert(seat.Contains("ScenarioJson.Prop(row, \"WinnerEmpireIndex\") != null && !hasW", StringComparison.Ordinal) &&
                       seat.Contains("ScenarioJson.Prop(row, \"LoserEmpireIndex\") != null && !hasL", StringComparison.Ordinal),
                    "SeatOptionsPort.IncomingSurrenders must fail closed on non-int WinnerEmpireIndex/LoserEmpireIndex.");
                Assert(seat.Contains("ScenarioJson.IsBool(node, out _) || node is JsonArray or JsonObject", StringComparison.Ordinal) &&
                       seat.Contains("return id > 0 ?", StringComparison.Ordinal),
                    "SeatOptionsPort.GuidKey must reject bool, array, object, and non-positive integer IDs.");
                Assert(deposits.Contains("ScenarioJson.IsExactInt(t[\"TerritoryIndex\"], out long tTerr)", StringComparison.Ordinal) &&
                       deposits.Contains("ScenarioJson.IsExactInt(d[\"TerritoryIndex\"], out long dTerr)", StringComparison.Ordinal) &&
                       deposits.Contains("tTerr != dTerr", StringComparison.Ordinal),
                    "SeatOptionsPort.DepositOptions must require exact integer TerritoryIndex match (avoiding 1 vs 1.0 ambiguity).");
                Assert(deposits.Contains("bool hasTurnKey = meta.ContainsKey(\"Turn\");", StringComparison.Ordinal) &&
                       deposits.Contains("if (hasTurnKey && !hasTurn) return rows;", StringComparison.Ordinal),
                    "SeatOptionsPort.DebtDecisions must fail closed when Meta.Turn is present but null/non-int.");
            });

            run("SR23-SocDiplo-3: ScenarioBank live CLI smoke check rejects corrupt ZIP CRC and malformed match_manifest.json with exit 2", () =>
            {
                string repo = FindRepoRoot();
                string dll = Path.Combine(repo, "tools", "ScenarioBank", "bin", "Release", "net8.0", "HumankindArena.ScenarioBank.dll");
                if (!File.Exists(dll)) return;

                string tmp = Path.Combine(Path.GetTempPath(), "sr23_sb_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tmp);
                try
                {
                    // Build valid save zip, then corrupt one compressed payload byte of AI.bin
                    string savePath = Path.Combine(tmp, "sr23-test.ctr");
                    using (var fs = new FileStream(savePath, FileMode.Create))
                    using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                    {
                        WriteZipEntry(zip, "AI.bin", "0123456789ABCDEF0123456789ABCDEF");
                        WriteZipEntry(zip, "Sandbox.bin", "sandbox");
                        WriteZipEntry(zip, "SaveDescriptor.bin", "desc");
                        WriteZipEntry(zip, "Meta.xml",
                            "<Meta><Key>K::Title</Key><Value>sr23-test</Value><Key>K::IsSoloSave</Key><Value>True</Value><Key>K::Turn</Key><Value>5</Value></Meta>");
                    }
                    var (validCode, _) = RunDotnet(dll, "bank-info", savePath);
                    Assert(validCode == 0, $"Valid synthetic save should pass bank-info, got exit {validCode}.");

                    byte[] rawZip = File.ReadAllBytes(savePath);
                    // Flip a byte inside the AI.bin payload near header offset 30 + len("AI.bin")
                    int flipIdx = 30 + 6 + 2;
                    if (flipIdx < rawZip.Length) rawZip[flipIdx] ^= 0xFF;
                    File.WriteAllBytes(savePath, rawZip);
                    var (badZipCode, badZipErr) = RunDotnet(dll, "bank-info", savePath);
                    Assert(badZipCode == 2, $"Corrupted AI.bin CRC must exit 2, got {badZipCode}: {badZipErr}");

                    string manifestPath = Path.Combine(tmp, "match_manifest.json");
                    foreach (string badJson in new[] { "{broken", "[1,2,3]", "{\"x\":NaN}" })
                    {
                        File.WriteAllText(manifestPath, badJson, Utf8NoBom);
                        var (mCode, mErr) = RunDotnet(dll, "read-manifest", manifestPath);
                        Assert(mCode == 2 && !mErr.Contains("Unhandled exception", StringComparison.OrdinalIgnoreCase),
                            $"Invalid manifest {badJson} must cleanly exit 2, got {mCode}: {mErr}");
                    }
                }
                finally
                {
                    if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
                }
            });

            run("SR23-SocDiplo-4: Owned SR-23 files obey line caps, pure LF, zero BOM, secret-free, and strict purity", () =>
            {
                string repo = FindRepoRoot();
                var files = new (string Rel, int MaxLines)[]
                {
                    ("tools/ScenarioBank/Src/BankPort.cs", 500),
                    ("tools/ScenarioBank/Src/SharedManifestPort.cs", 500),
                    ("tools/ScenarioBank/Src/SeatOptionsPort.cs", 500),
                    ("tools/ScenarioBank/Src/SeatOptionsPort.Deposits.cs", 500),
                    ("src/HumankindArena.Orchestrator/Tests/SR23SocDiploTests.cs", 1000)
                };

                var banned = new[]
                {
                    (Name: "null-coalesce-zero", Rx: new Regex(@"\?\?\s*0\b")),
                    (Name: "null-coalesce-max", Rx: new Regex(@"\?\?\s*int\.MaxValue\b")),
                    (Name: "empty-catch", Rx: new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}")),
                    (Name: "zero-arg-gvod", Rx: new Regex(@"\.GetValueOrDefault\(\s*\)")),
                    (Name: "unsafe-getvalue", Rx: new Regex(@"\.GetValue<\s*(?:long|double|decimal|JsonElement)\s*>\(")),
                    (Name: "secret-prefix", Rx: new Regex(@"sk-" + "st-"))
                };

                foreach (var (rel, maxLines) in files)
                {
                    string full = Path.Combine(repo, rel.Replace('/', Path.DirectorySeparatorChar));
                    Assert(File.Exists(full), $"Missing file: {rel}");
                    byte[] bytes = File.ReadAllBytes(full);
                    Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                        $"{rel} must have zero UTF-8 BOM.");
                    string text = Utf8NoBom.GetString(bytes);
                    Assert(!text.Contains('\r'), $"{rel} must use pure LF line endings.");
                    string[] lines = text.Split('\n');
                    int lineCount = text.EndsWith("\n", StringComparison.Ordinal) ? lines.Length - 1 : lines.Length;
                    Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines (cap {maxLines}).");

                    foreach (var (name, rx) in banned)
                        Assert(!rx.IsMatch(text), $"{rel} violated strict gate ({name}).");

                    string negAssign = "= " + "-1";
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (lines[i].Contains(negAssign, StringComparison.Ordinal) &&
                            !lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal))
                        {
                            Assert(false, $"{rel}:{i + 1} introduced forbidden literal assignment token.");
                        }
                    }
                }
            });
        }

        private static void WriteZipEntry(ZipArchive zip, string name, string content)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
            using var s = entry.Open();
            byte[] data = Utf8NoBom.GetBytes(content);
            s.Write(data, 0, data.Length);
        }

        private static (int Code, string StdErr) RunDotnet(string dll, string verb, string arg)
        {
            var psi = new ProcessStartInfo("dotnet")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            psi.ArgumentList.Add(dll);
            psi.ArgumentList.Add(verb);
            psi.ArgumentList.Add(arg);
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet.");
            var outTask = proc.StandardOutput.ReadToEndAsync();
            var errTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(15000))
            {
                proc.Kill(entireProcessTree: true);
                throw new TimeoutException($"ScenarioBank {verb} timed out.");
            }
            outTask.Wait(2000);
            errTask.Wait(2000);
            return (proc.ExitCode, errTask.Result);
        }

        private static string ReadRel(string repo, string rel) =>
            File.ReadAllText(Path.Combine(repo, rel.Replace('/', Path.DirectorySeparatorChar)), Utf8NoBom);

        private static string FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "docs", "RouteProofMatrix-411.csv"))) return dir;
                dir = Path.GetDirectoryName(dir) ?? string.Empty;
            }
            throw new DirectoryNotFoundException("Could not locate repo root containing docs/RouteProofMatrix-411.csv.");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
