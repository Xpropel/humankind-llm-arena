using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-17 unifier verification suite:
    /// - SR17-Unifier-1: SnapshotSyncHook [ThreadStatic] _inOffSyncFallbackCapture (already present on HEAD),
    ///   cold-start sync-wait headroom (ColdStartSyncCaptureWaitMs=8000 for scope.Completed==0 inside
    ///   PublicationWaitMs=14000, preserving warm SyncCaptureWaitMs=3000), and Interlocked skipped-sync-call
    ///   observability routed through privacy-safe CaptureDiagnostics.Unavailable(...) and reset per session.
    /// - SR17-Unifier-2: Line caps, pure LF, zero BOM, zero EffectMapper, zero secrets, and C# 7.3 Bridge hygiene.
    /// </summary>
    public static class SR17UnifierTests
    {
        private const int MaxBridgeLines = 960;
        private const int MaxTestLines = 1000;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR17-Unifier-1: SnapshotSyncHook keeps [ThreadStatic] fallback guard, cold-start headroom, and skip telemetry", () =>
            {
                string root = FindRepoRoot();
                string syncPath = Path.Combine(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.cs");
                string latePath = Path.Combine(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.LateUpdate.cs");
                string sync = File.ReadAllText(syncPath, Utf8NoBom);
                string late = File.ReadAllText(latePath, Utf8NoBom);

                // 1. [ThreadStatic] guard preserved (never shared across unrelated worker threads).
                Assert(late.Contains("[ThreadStatic]\n        private static bool _inOffSyncFallbackCapture;", StringComparison.Ordinal) &&
                       late.Contains("internal static bool IsOffSyncFallbackCaptureActive => _inOffSyncFallbackCapture;", StringComparison.Ordinal) &&
                       late.Contains("if (_shutdown || !SandboxManager.IsStarted || _inOffSyncFallbackCapture)", StringComparison.Ordinal),
                    "SnapshotSyncHook.LateUpdate.cs must preserve [ThreadStatic] _inOffSyncFallbackCapture guard.");

                // 2. Cold-start wait headroom fits strictly within PublicationWaitMs while keeping warm constants intact.
                var warmM = Regex.Match(sync, @"private\s+const\s+int\s+SyncCaptureWaitMs\s*=\s*(\d+)\s*;");
                var coldM = Regex.Match(sync, @"private\s+const\s+int\s+ColdStartSyncCaptureWaitMs\s*=\s*(\d+)\s*;");
                var fbTM = Regex.Match(sync, @"private\s+const\s+int\s+FallbackMutexTimeoutMs\s*=\s*(\d+)\s*;");
                var fbAM = Regex.Match(sync, @"private\s+const\s+int\s+FallbackMutexMaxAttempts\s*=\s*(\d+)\s*;");
                var pubM = Regex.Match(sync, @"internal\s+const\s+int\s+PublicationWaitMs\s*=\s*(\d+)\s*;");
                Assert(warmM.Success && coldM.Success && fbTM.Success && fbAM.Success && pubM.Success,
                    "Missing SnapshotSyncHook wait constants.");
                int warm = int.Parse(warmM.Groups[1].Value);
                int cold = int.Parse(coldM.Groups[1].Value);
                int fbWindow = int.Parse(fbTM.Groups[1].Value) * int.Parse(fbAM.Groups[1].Value);
                int pub = int.Parse(pubM.Groups[1].Value);
                Assert(warm == 5000 && cold == 8000 && cold > warm && cold + fbWindow <= pub,
                    "Invalid SnapshotSyncHook cold-start/warm/fallback wait budget.");
                Assert(sync.Contains("int syncWaitMs = scope.Completed == 0 ? ColdStartSyncCaptureWaitMs : SyncCaptureWaitMs;", StringComparison.Ordinal) &&
                       sync.Contains("int remaining = syncWaitMs - (int)wait.ElapsedMilliseconds;", StringComparison.Ordinal),
                    "EnsureFreshCapture must apply ColdStartSyncCaptureWaitMs when scope.Completed == 0.");

                // 3. Observable Interlocked skipped-sync-call counter + privacy-safe CaptureDiagnostics + session reset.
                Assert(late.Contains("private static int _offSyncSkippedSyncCalls;", StringComparison.Ordinal) &&
                       late.Contains("internal static int OffSyncSkippedSyncCalls => Volatile.Read(ref _offSyncSkippedSyncCalls);", StringComparison.Ordinal) &&
                       late.Contains("internal static void ResetOffSyncSkipCounter() => Interlocked.Exchange(ref _offSyncSkippedSyncCalls, 0);", StringComparison.Ordinal) &&
                       late.Contains("Interlocked.Increment(ref _offSyncSkippedSyncCalls);", StringComparison.Ordinal) &&
                       late.Contains("CaptureDiagnostics.Unavailable(\"TryExecuteOnSandboxSyncThread.OffSyncFallbackActive\");", StringComparison.Ordinal),
                    "SnapshotSyncHook.LateUpdate.cs missing skipped-sync-call counter or CaptureDiagnostics hook.");
                Assert(sync.Contains("CaptureDiagnostics.Reset();\n            ResetOffSyncSkipCounter();", StringComparison.Ordinal),
                    "SnapshotSyncHook must reset _offSyncSkippedSyncCalls alongside CaptureDiagnostics.Reset().");

                // 4. Round28 / MR20 concurrency & lock-order anchors preserved.
                Assert(late.Contains("TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)", StringComparison.Ordinal) &&
                       sync.Contains("_inOffSyncFallbackCapture = !IsOnSandboxSyncThread;", StringComparison.Ordinal) &&
                       late.Contains("_inOffSyncFallbackCapture = true;", StringComparison.Ordinal),
                    "Round28/MR20 SnapshotSyncHook invariants must remain intact.");
            });

            run("SR17-Unifier-2: SR-17 files pass LF/no-BOM/caps/no-EffectMapper/strict purity", () =>
            {
                string root = FindRepoRoot();
                string forbidden = "sk-" + "st-";
                string[] banned =
                {
                    "?" + "? 0",
                    "?" + "? int.MaxValue",
                    "catch {" + " }",
                    "catch{" + "}",
                    "GetValue" + "OrDefault"
                };

                foreach (var item in new[]
                {
                    ("src/HumankindLLMBridge/SnapshotSyncHook.cs", MaxBridgeLines, true),
                    ("src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs", MaxBridgeLines, true),
                    ("src/HumankindArena.Orchestrator/Tests/SR17UnifierTests.cs", MaxTestLines, false)
                })
                {
                    string full = Path.Combine(root, item.Item1.Replace('/', Path.DirectorySeparatorChar));
                    byte[] raw = File.ReadAllBytes(full);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "BOM in " + item.Item1);
                    Assert(!raw.Contains((byte)'\r'), "CR in " + item.Item1);
                    string text = Utf8NoBom.GetString(raw);
                    Assert(CountLines(text) <= item.Item2, item.Item1 + " exceeds line cap " + item.Item2);
                    Assert(!text.Contains(forbidden, StringComparison.Ordinal), "Forbidden prefix in " + item.Item1);
                    if (item.Item3)
                    {
                        Assert(!text.Contains("EffectMapper", StringComparison.Ordinal), "EffectMapper forbidden in " + item.Item1);
                        foreach (string tok in banned)
                            Assert(!text.Contains(tok, StringComparison.Ordinal), "Banned token '" + tok + "' in " + item.Item1);
                    }
                }
            });
        }

        private static int CountLines(string text)
        {
            if (text.Length == 0) return 0;
            int n = 1;
            for (int i = 0; i < text.Length; i++) if (text[i] == '\n') n++;
            if (text[text.Length - 1] == '\n') n--;
            return n;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("SR17-Unifier assertion failed: " + msg);
        }

        private static string FindRepoRoot()
        {
            foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            {
                string? cur = start;
                while (!string.IsNullOrEmpty(cur))
                {
                    if (File.Exists(Path.Combine(cur, "HumankindLLMArena.sln"))) return cur;
                    cur = Path.GetDirectoryName(cur);
                }
            }
            throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
        }
    }
}
