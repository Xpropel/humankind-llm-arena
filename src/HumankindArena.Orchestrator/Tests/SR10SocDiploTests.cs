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
    /// SR-10 R11 route-matrix layering verification suite:
    /// - SR10-SocDiplo-1: PlayerDataAudit --build-411-matrix --layered-json proves 221 CSV + 5 ZeroRenderBattleAckShim = 226 live constructors with 0 missing / 0 unexpected, leaving default matrix SHA-256 untouched.
    /// - SR10-SocDiplo-2: All 411 routes separate 5 orthogonal layers; 5 presentation-sync orders and 67 EditorOrder* (incl. 16 with UI entry) are never player buttons; OrderBattleResultAcknowledge (137) remains player-wired-direct.
    /// - SR10-SocDiplo-3: Black-box drift and comment/string-stripping tests prove missing/unexpected constructors produce explicit diff arrays and fail --strict-layered.
    /// - SR10-SocDiplo-4: Line-cap, pure-LF, no-BOM, secret-free, and strict-gate purity hygiene checks on SR-10 owned files.
    /// </summary>
    public static class SR10SocDiploTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        private const string MatrixJsonSha = "92c23eb4456f0e3a8a11dd633143aef89f62393bb1378bfd4bd9d7f023057c5d";
        private const string MatrixMdSha = "dd913d4aa4ed01636fece0aff84bac568f8797b0a852fdbb287515fa9ca82fe1";

        private static readonly string[] ExpectedPresentationSyncLive =
        {
            "OrderBattleDeploymentAcknowledge",
            "OrderBattleEndUnstack",
            "OrderBattleRoundAcknowledge",
            "OrderBattleUnitActionClientAcknowledge",
            "OrderBattleUnstackAcknowledge"
        };

        private static readonly string[] RequiredLayers =
        {
            "assemblyRef",
            "playerPermission",
            "seatAvailability",
            "liveRequestOrOrder",
            "stateEvidence"
        };

        public static void Register(Action<string, Action> run)
        {
            run("SR10-SocDiplo-1: R11 layered report reconciles 221 CSV + 5 shim sync = 226 live constructors without touching default matrix", () =>
            {
                string root = FindRepoRoot();
                string dll = ResolvePlayerDataAuditDll(root);
                string defaultJson = Path.Combine(root, "docs", "Native411RouteAnd13SystemMatrix.json");
                string defaultMd = Path.Combine(root, "docs", "Native411RouteAnd13SystemMatrix.md");
                Assert(Sha256Lower(File.ReadAllBytes(defaultJson)) == MatrixJsonSha, "Default matrix JSON SHA drifted before run.");
                Assert(Sha256Lower(File.ReadAllBytes(defaultMd)) == MatrixMdSha, "Default matrix MD SHA drifted before run.");

                string tmpDir = CreateTempDir("sr10_r11_live_");
                try
                {
                    string outLayered = Path.Combine(tmpDir, "layered.json");
                    var (code, stdout, stderr) = RunPda(dll, root, "--build-411-matrix", "--layered-json", outLayered, "--strict-layered");
                    Assert(code == 0, "Expected exit 0 for --layered-json --strict-layered, got " + code + ": " + stdout + stderr);
                    Assert(File.Exists(outLayered), "Layered JSON output was not written.");
                    Assert(Sha256Lower(File.ReadAllBytes(defaultJson)) == MatrixJsonSha, "--layered-json must not alter default matrix JSON.");
                    Assert(Sha256Lower(File.ReadAllBytes(defaultMd)) == MatrixMdSha, "--layered-json must not alter default matrix MD.");

                    var (chkCode, chkOut, chkErr) = RunPda(dll, root, "--build-411-matrix", "--layered-json", outLayered, "--check", "--strict-layered");
                    Assert(chkCode == 0 && chkOut.Contains("layeredMatch=True", StringComparison.Ordinal) && chkOut.Contains("drift=False", StringComparison.Ordinal),
                        "Expected --check layeredMatch=True drift=False, got exit " + chkCode + ": " + chkOut + chkErr);

                    using (var doc = JsonDocument.Parse(File.ReadAllText(outLayered, Utf8NoBom)))
                    {
                        var el = doc.RootElement;
                        Assert(el.GetProperty("schemaVersion").GetString() == "v1.0-R11-layered", "Unexpected schemaVersion.");
                        var totals = el.GetProperty("totals");
                        Assert(totals.GetProperty("totalRoutes").GetInt32() == 411, "totalRoutes must be 411.");
                        Assert(totals.GetProperty("orders").GetInt32() == 313, "orders must be 313.");
                        Assert(totals.GetProperty("requests").GetInt32() == 98, "requests must be 98.");
                        Assert(totals.GetProperty("editorOrders").GetInt32() == 67, "editorOrders must be 67.");
                        Assert(totals.GetProperty("csvBridgeDirect").GetInt32() == 221, "csvBridgeDirect must be 221.");
                        Assert(totals.GetProperty("csvBridgeDirectOrders").GetInt32() == 148, "csvBridgeDirectOrders must be 148.");
                        Assert(totals.GetProperty("csvBridgeDirectRequests").GetInt32() == 73, "csvBridgeDirectRequests must be 73.");
                        Assert(totals.GetProperty("liveBridgeConstructors").GetInt32() == 226, "liveBridgeConstructors must be 226.");
                        Assert(totals.GetProperty("liveBridgeConstructorOrders").GetInt32() == 153, "liveBridgeConstructorOrders must be 153.");
                        Assert(totals.GetProperty("liveBridgeConstructorRequests").GetInt32() == 73, "liveBridgeConstructorRequests must be 73.");
                        Assert(totals.GetProperty("internalPresentationSyncTotal").GetInt32() == 11, "internalPresentationSyncTotal must be 11.");
                        Assert(totals.GetProperty("internalPresentationSyncConstructed").GetInt32() == 5, "internalPresentationSyncConstructed must be 5.");
                        Assert(totals.GetProperty("playerButtonEligibleCount").GetInt32() == 221, "playerButtonEligibleCount must be 221.");
                        Assert(totals.GetProperty("dlc6GatedPlayerWiredCount").GetInt32() == 9, "dlc6GatedPlayerWiredCount must be 9.");
                        Assert(totals.GetProperty("nonDlc6PlayerWiredCount").GetInt32() == 212, "nonDlc6PlayerWiredCount must be 212.");
                        Assert(totals.GetProperty("isDlc6Total").GetInt32() == 15, "isDlc6Total must be 15.");
                        Assert(totals.GetProperty("runtimeDlc6CodeGatedTotal").GetInt32() == 13, "runtimeDlc6CodeGatedTotal must be 13.");
                        Assert(totals.GetProperty("receiptVerifierPresentCount").GetInt32() == 222, "receiptVerifierPresentCount must be 222.");
                        Assert(totals.GetProperty("missingInLiveCount").GetInt32() == 0, "missingInLiveCount must be 0.");
                        Assert(totals.GetProperty("extraInLiveCount").GetInt32() == 5, "extraInLiveCount must be 5.");
                        Assert(totals.GetProperty("unexpectedExtraInLiveCount").GetInt32() == 0, "unexpectedExtraInLiveCount must be 0.");

                        var diff = el.GetProperty("diff");
                        Assert(ReadStringArray(diff.GetProperty("csvOnlyMissingLive")).Count == 0, "csvOnlyMissingLive must be empty.");
                        Assert(ReadStringArray(diff.GetProperty("unexpectedLiveOnlyClasses")).Count == 0, "unexpectedLiveOnlyClasses must be empty.");
                        var syncLive = ReadStringArray(diff.GetProperty("liveOnlyPresentationSync"));
                        Assert(syncLive.SequenceEqual(ExpectedPresentationSyncLive, StringComparer.Ordinal),
                            "Unexpected liveOnlyPresentationSync list: " + string.Join(", ", syncLive));
                    }
                }
                finally
                {
                    TryDeleteDir(tmpDir);
                }
            });

            run("SR10-SocDiplo-2: R11 enforces 5 orthogonal layers, isolates shim/editor orders, and preserves OrderBattleResultAcknowledge", () =>
            {
                string root = FindRepoRoot();
                string dll = ResolvePlayerDataAuditDll(root);
                string tmpDir = CreateTempDir("sr10_r11_layers_");
                try
                {
                    string outLayered = Path.Combine(tmpDir, "layered.json");
                    var (code, stdout, stderr) = RunPda(dll, root, "--build-411-matrix", "--layered-json", outLayered, "--strict-layered");
                    Assert(code == 0, "PlayerDataAudit layered run failed: " + stdout + stderr);

                    using (var doc = JsonDocument.Parse(File.ReadAllText(outLayered, Utf8NoBom)))
                    {
                        var routes = doc.RootElement.GetProperty("routes");
                        Assert(routes.GetArrayLength() == 411, "Expected 411 route entries.");
                        int editorWithUi = 0;
                        int sawSyncLive = 0;
                        bool sawResultAck = false;

                        foreach (var r in routes.EnumerateArray())
                        {
                            foreach (string layerName in RequiredLayers)
                            {
                                Assert(r.TryGetProperty(layerName, out var layerEl) && layerEl.ValueKind == JsonValueKind.Object,
                                    "Missing orthogonal layer '" + layerName + "' on a route entry.");
                            }

                            var asm = r.GetProperty("assemblyRef");
                            var perm = r.GetProperty("playerPermission");
                            var live = r.GetProperty("liveRequestOrOrder");
                            var state = r.GetProperty("stateEvidence");

                            string nc = asm.GetProperty("nativeClass").GetString() ?? string.Empty;
                            string origCls = perm.GetProperty("originalClassification").GetString() ?? string.Empty;
                            bool isEligible = perm.GetProperty("isPlayerButtonEligible").GetBoolean();
                            bool isSync = perm.GetProperty("isInternalPresentationSync").GetBoolean();
                            bool isEditor = perm.GetProperty("isEditorOrder").GetBoolean();
                            bool hasUi = perm.GetProperty("hasPlayerOrCursorEntry").GetBoolean();
                            string liveLayer = live.GetProperty("liveConstructorLayer").GetString() ?? string.Empty;
                            var sites = ReadStringArray(live.GetProperty("liveConstructorSites"));

                            Assert(state.GetProperty("liveSubmissionStatus").GetString() == "not-evaluated-by-static-audit",
                                "Static audit must not fabricate liveSubmissionStatus for " + nc);

                            if (isEditor)
                            {
                                Assert(!isEligible, "EditorOrder must never be player-button eligible: " + nc);
                                if (hasUi) editorWithUi++;
                            }
                            if (origCls == "NoUiInternalOrAi" || origCls == "PresentationAck")
                            {
                                Assert(!isEligible, origCls + " must never be player-button eligible: " + nc);
                            }
                            if (ExpectedPresentationSyncLive.Contains(nc, StringComparer.Ordinal))
                            {
                                sawSyncLive++;
                                Assert(isSync && !isEligible, "Shim sync order misclassified: " + nc);
                                Assert(liveLayer == "internal-presentation-sync", "Shim sync layer mismatch for " + nc);
                                Assert(sites.Count == 1 && sites[0] == "src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs",
                                    "Shim sync sites mismatch for " + nc + ": " + string.Join(", ", sites));
                            }
                            if (nc == "OrderBattleResultAcknowledge")
                            {
                                sawResultAck = true;
                                Assert(isEligible && !isSync, "OrderBattleResultAcknowledge (137) must stay player-button eligible.");
                                Assert(liveLayer == "player-wired-direct", "OrderBattleResultAcknowledge must stay player-wired-direct.");
                                Assert(state.GetProperty("hasReceiptVerifier").GetBoolean(), "OrderBattleResultAcknowledge must retain receipt verifier.");
                                Assert(sites.Any(s => s.EndsWith("/PlayerBattleOrders.cs", StringComparison.Ordinal)),
                                    "OrderBattleResultAcknowledge must retain PlayerBattleOrders.cs site.");
                            }
                        }

                        Assert(editorWithUi == 16, "Expected 16 EditorOrder* rows with HasPlayerOrCursorEntry=True, got " + editorWithUi);
                        Assert(sawSyncLive == 5, "Expected all 5 shim presentation-sync routes.");
                        Assert(sawResultAck, "OrderBattleResultAcknowledge missing from layered JSON.");
                    }
                }
                finally
                {
                    TryDeleteDir(tmpDir);
                }
            });

            run("SR10-SocDiplo-3: R11 scanner strips comments/strings and reports explicit diff arrays on drift", () =>
            {
                string root = FindRepoRoot();
                string dll = ResolvePlayerDataAuditDll(root);
                string tmpDir = CreateTempDir("sr10_r11_drift_");
                try
                {
                    string docsDir = Path.Combine(tmpDir, "docs");
                    string bridgeDir = Path.Combine(tmpDir, "src", "HumankindLLMBridge");
                    Directory.CreateDirectory(docsDir);
                    Directory.CreateDirectory(bridgeDir);
                    File.Copy(Path.Combine(root, "docs", "RouteProofMatrix-411.csv"), Path.Combine(docsDir, "RouteProofMatrix-411.csv"));
                    File.Copy(Path.Combine(root, "docs", "NativeRoutes-v0.6.17.csv"), Path.Combine(docsDir, "NativeRoutes-v0.6.17.csv"));

                    string fixtureCs = Path.Combine(bridgeDir, "FixtureOrders.cs");
                    File.WriteAllText(fixtureCs,
                        "// new OrderAcknowledgeNarratorSentence()\n" +
                        "/* new EditorOrderActivateCivic() */\n" +
                        "class Fixture { string a = \"new OrderChangeNotificationFlags()\";\n" +
                        "string b = \"x \\\"new OrderBattleUnitActionAcknowledge()\\\"\";\n" +
                        "string c = @\"y \"\"new EditorOrderAddOrRemovePopulation()\"\"\";\n" +
                        "char q = '\\''; object x = new OrderBattleEndUnstack(); }\n",
                        Utf8NoBom);

                    string outA = Path.Combine(tmpDir, "a.json");
                    var (codeA, outTextA, errTextA) = RunPda(dll, tmpDir, "--build-411-matrix", "--layered-json", outA, "--strict-layered");
                    Assert(codeA == 1, "Expected exit 1 on missing BridgeDirect constructors, got " + codeA + ": " + outTextA + errTextA);
                    using (var docA = JsonDocument.Parse(File.ReadAllText(outA, Utf8NoBom)))
                    {
                        var totals = docA.RootElement.GetProperty("totals");
                        var diff = docA.RootElement.GetProperty("diff");
                        Assert(totals.GetProperty("liveBridgeConstructors").GetInt32() == 1, "Comments/strings leaked into live constructor count.");
                        Assert(totals.GetProperty("internalPresentationSyncConstructed").GetInt32() == 1, "Expected only OrderBattleEndUnstack sync hit.");
                        Assert(totals.GetProperty("missingInLiveCount").GetInt32() == 221, "Expected all 221 CSV BridgeDirect missing in minimal fixture.");
                        Assert(totals.GetProperty("unexpectedExtraInLiveCount").GetInt32() == 0, "Expected 0 unexpected extras in Case A.");
                        Assert(ReadStringArray(diff.GetProperty("csvOnlyMissingLive")).Count == 221, "csvOnlyMissingLive diff array must list all 221.");
                    }

                    File.AppendAllText(fixtureCs, "class Drift { object e = new EditorOrderActivateCivic(); }\n", Utf8NoBom);
                    string outB = Path.Combine(tmpDir, "b.json");
                    var (codeB, _, _) = RunPda(dll, tmpDir, "--build-411-matrix", "--layered-json", outB, "--strict-layered");
                    Assert(codeB == 1, "Expected exit 1 on unexpected EditorOrder constructor drift.");
                    using (var docB = JsonDocument.Parse(File.ReadAllText(outB, Utf8NoBom)))
                    {
                        var diff = docB.RootElement.GetProperty("diff");
                        var unexpected = ReadStringArray(diff.GetProperty("unexpectedLiveOnlyClasses"));
                        Assert(unexpected.Count == 1 && unexpected[0] == "EditorOrderActivateCivic",
                            "Expected exact unexpectedLiveOnlyClasses=[EditorOrderActivateCivic], got: " + string.Join(", ", unexpected));
                    }
                }
                finally
                {
                    TryDeleteDir(tmpDir);
                }
            });

            run("SR10-SocDiplo-4: SR-10 owned files satisfy line-cap, pure-LF, no-BOM, secret-free, and strict-gate purity", () =>
            {
                string root = FindRepoRoot();
                string[] owned =
                {
                    Path.Combine(root, "tools", "PlayerDataAudit", "Native411MatrixBuilder.cs"),
                    Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR10SocDiploTests.cs")
                };
                string[] forbiddenTokens =
                {
                    "?? " + "0",
                    "= " + "-1",
                    "?? " + "int.MaxValue",
                    ".GetValueOrDefault" + "()",
                    "sk-" + "st-"
                };
                var silentCatch = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.Compiled);

                foreach (string path in owned)
                {
                    Assert(File.Exists(path), "Missing owned file: " + path);
                    byte[] raw = File.ReadAllBytes(path);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), path + " must not have UTF-8 BOM.");
                    Assert(Array.IndexOf(raw, (byte)0x0D) < 0, path + " must use pure LF.");
                    string text = Utf8NoBom.GetString(raw);
                    int lines = text.Length == 0 ? 0 : text.Count(c => c == '\n') + (text.EndsWith("\n", StringComparison.Ordinal) ? 0 : 1);
                    Assert(lines <= 1000, path + " exceeds 1,000 lines (" + lines + ").");
                    foreach (string tok in forbiddenTokens)
                    {
                        Assert(!text.Contains(tok, StringComparison.Ordinal), path + " contains forbidden token.");
                    }
                    Assert(!silentCatch.IsMatch(text), path + " contains silent empty catch block.");
                }
            });
        }

        private static string ResolvePlayerDataAuditDll(string root)
        {
            string pdaDir = Path.Combine(root, "tools", "PlayerDataAudit");
            string rel = Path.Combine(pdaDir, "bin", "Release", "net8.0", "PlayerDataAudit.dll");
            string dbg = Path.Combine(pdaDir, "bin", "Debug", "net8.0", "PlayerDataAudit.dll");
            string dll = File.Exists(rel) ? rel : dbg;
            Assert(File.Exists(dll), "PlayerDataAudit.dll not found under Release or Debug.");
            return dll;
        }

        private static (int ExitCode, string Stdout, string Stderr) RunPda(string dll, params string[] args)
        {
            var psi = new ProcessStartInfo
            {
                FileName = "dotnet",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add(dll);
            foreach (string a in args) psi.ArgumentList.Add(a);
            using (var proc = Process.Start(psi))
            {
                Assert(proc != null, "Failed to start dotnet PlayerDataAudit.");
                string stdout = proc!.StandardOutput.ReadToEnd();
                string stderr = proc.StandardError.ReadToEnd();
                Assert(proc.WaitForExit(60000), "PlayerDataAudit timed out.");
                return (proc.ExitCode, stdout, stderr);
            }
        }

        private static List<string> ReadStringArray(JsonElement arr)
        {
            var result = new List<string>();
            foreach (var item in arr.EnumerateArray()) result.Add(item.GetString() ?? string.Empty);
            return result;
        }

        private static string CreateTempDir(string prefix)
        {
            string path = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static void TryDeleteDir(string path)
        {
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort temp cleanup.
            }
            catch (UnauthorizedAccessException)
            {
                // Best-effort temp cleanup.
            }
        }

        private static string Sha256Lower(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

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
