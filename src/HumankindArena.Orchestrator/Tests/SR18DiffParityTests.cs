using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-18 84-script Python -> ISO C++17 / C# differential parity manifest and invariant guard.
    /// Locks in 84/84 module completeness, strict non-bool integer/uint64 parsing (B10 class),
    /// exact-decimal ToEven rounding vs IEEE-754 double, canonical SHA-256 anchors (411 matrix,
    /// RuleHash, ManifestHash, BattlePin PinnedPlan, ensure_ascii vs raw UTF-8), and CLI entrypoints.
    /// Companion audit: audits/SR18_84_script_differential_parity.{md,json}.
    /// </summary>
    public static class SR18DiffParityTests
    {
        private const int MaxTestLines = 1000;
        private const string MatrixJsonSha = "92c23eb4456f0e3a8a11dd633143aef89f62393bb1378bfd4bd9d7f023057c5d";
        private const string MatrixMdSha = "dd913d4aa4ed01636fece0aff84bac568f8797b0a852fdbb287515fa9ca82fe1";
        private const string ExpectedRuleHash = "14393281959fe4d8e4abe26e9b24dcd747fc22379029f225b7e02bc6ad0dcc90";
        private const string LegacyPythonRuleHash = "2b7a89447e943a5bf5b70dccf30ae4f20879b24c70ea591da704a207c6090da4";
        private const string ExpectedManifestHash = "058a5a57914f6e9e932c8e2d79fe63eb22cdf2c802ed5063564e117e86afddcf";
        private const string ExpectedBattlePinPlanHash = "d964ec1ec948211e9a041b0dfd2f89191e01babef093eb62323559582051f6b6";

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private static readonly string[] CanonicalPythonManifest84 =
        {
            "scripts/Audit-4SeatMatchRun.py", "scripts/Audit-BattlePin20.py",
            "scripts/Audit-BuyoutReceipts.py", "scripts/Audit-DeploymentReceipts.py",
            "scripts/Audit-ResearchArchive.py", "scripts/Audit-Settlement20.py",
            "scripts/Build-Native411Matrix.py", "scripts/Run-Surrender20.py",
            "scripts/test_buyout20.py", "scripts/test_settlement20.py",
            "tools/Observer/case_recording.py", "tools/Observer/chronicle.py",
            "tools/Observer/export_watch.py", "tools/Observer/reconcile.py",
            "tools/Observer/record_watch.py", "tools/Observer/test_case_recording.py",
            "tools/Observer/test_live.py", "tools/Observer/test_observer.py",
            "tools/Observer/test_projection.py", "tools/Observer/test_r24_export_watch.py",
            "tools/Observer/test_r28_observer_hardening.py", "tools/Observer/test_r29_export_watch.py",
            "tools/Observer/test_telegrams.py", "tools/PlayerDataAudit/campaign_path.py",
            "tools/PlayerDataAudit/coverage_gate.py", "tools/PlayerDataAudit/exposure_limits.py",
            "tools/PlayerDataAudit/native_route_rules.py", "tools/PlayerDataAudit/order_check.py",
            "tools/PlayerDataAudit/review_fields.py", "tools/PlayerDataAudit/review_native_routes.py",
            "tools/PlayerDataAudit/test_campaign_path.py", "tools/PlayerDataAudit/test_coverage_gate.py",
            "tools/PlayerDataAudit/test_exposure_limits.py", "tools/PlayerDataAudit/test_order_check.py",
            "tools/PlayerDataAudit/test_player_campaign.py", "tools/PlayerDataAudit/test_release_integrity.py",
            "tools/PlayerDataAudit/test_review_native_routes.py", "tools/PlayerDataAudit/verify_player_campaign.py",
            "tools/PlayerDataAudit/verify_preview_target.py", "tools/PlayerDataAudit/verify_recording.py",
            "tools/PlayerDataAudit/verify_telegram_contact.py", "tools/PlayerDataAudit/war_history.py",
            "tools/ScenarioBank/audit.py", "tools/ScenarioBank/bank.py",
            "tools/ScenarioBank/calibrate.py", "tools/ScenarioBank/compare.py",
            "tools/ScenarioBank/console.py", "tools/ScenarioBank/control_audit.py",
            "tools/ScenarioBank/crossover.py", "tools/ScenarioBank/map_difference.py",
            "tools/ScenarioBank/offer_audit.py", "tools/ScenarioBank/outcomes.py",
            "tools/ScenarioBank/pair.py", "tools/ScenarioBank/readback.py",
            "tools/ScenarioBank/receipt_check.py", "tools/ScenarioBank/repeats.py",
            "tools/ScenarioBank/results.py", "tools/ScenarioBank/review_pair.py",
            "tools/ScenarioBank/run_pair.py", "tools/ScenarioBank/seat_options.py",
            "tools/ScenarioBank/shared_manifest.py", "tools/ScenarioBank/studio.py",
            "tools/ScenarioBank/sweep.py", "tools/ScenarioBank/test_bank_diplomacy_filters.py",
            "tools/ScenarioBank/test_battle_pin20.py", "tools/ScenarioBank/test_console.py",
            "tools/ScenarioBank/test_control_audit.py", "tools/ScenarioBank/test_crossover.py",
            "tools/ScenarioBank/test_crossover20.py", "tools/ScenarioBank/test_crossover_multi_model.py",
            "tools/ScenarioBank/test_deployment_receipts.py", "tools/ScenarioBank/test_forwarding.py",
            "tools/ScenarioBank/test_lab.py", "tools/ScenarioBank/test_offer_audit.py",
            "tools/ScenarioBank/test_r24_crossover_results.py", "tools/ScenarioBank/test_r28_results_hardening.py",
            "tools/ScenarioBank/test_readback.py", "tools/ScenarioBank/test_readback20.py",
            "tools/ScenarioBank/test_receipt_check.py", "tools/ScenarioBank/test_repeats.py",
            "tools/ScenarioBank/test_results.py", "tools/ScenarioBank/test_shared_manifest.py",
            "tools/ScenarioBank/test_sweep.py", "tools/ScenarioBank/test_treasury.py"
        };

        public static void Register(Action<string, Action> run)
        {
            run("SR18-DP-1: 84/84 Python module manifest completeness (10+13+19+42), zero untracked .py, and CLI target presence", () =>
            {
                string root = FindRepoRoot();
                Assert(CanonicalPythonManifest84.Length == 84,
                    "Expected 84 canonical Python modules, got " + CanonicalPythonManifest84.Length);
                var expected = new HashSet<string>(CanonicalPythonManifest84, StringComparer.Ordinal);
                Assert(expected.Count == 84, "CanonicalPythonManifest84 contains duplicate entries.");

                Assert(expected.Count(p => p.StartsWith("scripts/", StringComparison.Ordinal)) == 10, "scripts/ block must be 10.");
                Assert(expected.Count(p => p.StartsWith("tools/Observer/", StringComparison.Ordinal)) == 13, "Observer block must be 13.");
                Assert(expected.Count(p => p.StartsWith("tools/PlayerDataAudit/", StringComparison.Ordinal)) == 19, "PlayerDataAudit block must be 19.");
                Assert(expected.Count(p => p.StartsWith("tools/ScenarioBank/", StringComparison.Ordinal)) == 42, "ScenarioBank block must be 42.");

                var found = new List<string>();
                foreach (string relDir in new[] { "scripts", "tools" })
                {
                    string absDir = Path.Combine(root, relDir);
                    if (!Directory.Exists(absDir)) continue;
                    foreach (string file in Directory.EnumerateFiles(absDir, "*.py", SearchOption.AllDirectories))
                    {
                        string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                        found.Add(rel);
                    }
                }
                var actual = new HashSet<string>(found, StringComparer.Ordinal);
                // Pre-SR-26: every .py on disk must match the 84-module manifest. Post-SR-26: 0 .py remain.
                if (actual.Count > 0)
                {
                    var extra = actual.Except(expected, StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();
                    var missing = expected.Except(actual, StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();
                    Assert(extra.Count == 0 && missing.Count == 0,
                        "Python manifest drift: extra=[" + string.Join(",", extra) + "] missing=[" + string.Join(",", missing) + "]");
                }

                foreach (string target in new[]
                {
                    "tools/NativeArenaCli/cmd_audit_run.cpp",
                    "tools/Observer/Src/Program.cs",
                    "tools/PlayerDataAudit/Program.cs",
                    "tools/ScenarioBank/Src/Program.cs"
                })
                {
                    Assert(File.Exists(Path.Combine(root, target)), "Missing target CLI source: " + target);
                }
            });

            run("SR18-DP-2: Strict non-bool integer and uint64 guards across native_arena_cli, CoverageGatePort (B10), ReceiptJsonHelpers, and ScenarioJson", () =>
            {
                string root = FindRepoRoot();

                string covModels = ReadUtf8(root, "tools/PlayerDataAudit/CoverageGatePort.Models.cs");
                Assert(covModels.Contains("ReadStrictInt", StringComparison.Ordinal) &&
                       covModels.Contains("JsonValueKind.Number", StringComparison.Ordinal) &&
                       covModels.Contains("TryGetInt32", StringComparison.Ordinal) &&
                       covModels.Contains("non-integer campaign identity", StringComparison.Ordinal),
                    "CoverageGatePort.Models.cs must preserve B10 strict non-bool integer guard.");

                string receiptHelpers = ReadUtf8(root, "tools/PlayerDataAudit/ReceiptJsonHelpers.cs");
                Assert(receiptHelpers.Contains("IsPositiveUInt64", StringComparison.Ordinal) &&
                       receiptHelpers.Contains("v.IntVal < TwoPow64", StringComparison.Ordinal) &&
                       receiptHelpers.Contains("ExactInt(", StringComparison.Ordinal) &&
                       receiptHelpers.Contains("DigestHex(", StringComparison.Ordinal),
                    "ReceiptJsonHelpers.cs must preserve strict uint64/ExactInt/DigestHex guards.");

                string scenarioJson = ReadUtf8(root, "tools/ScenarioBank/Src/ScenarioJson.cs");
                Assert(scenarioJson.Contains("IsExactInt(", StringComparison.Ordinal) &&
                       scenarioJson.Contains("if (jv.TryGetValue<bool>(out _)) return false;", StringComparison.Ordinal) &&
                       scenarioJson.Contains("IsNumber(", StringComparison.Ordinal),
                    "ScenarioJson.cs must reject JSON booleans in IsExactInt and IsNumber.");

                string cppAudit = ReadUtf8(root, "tools/NativeArenaCli/cmd_audit_run.cpp");
                Assert(cppAudit.Contains("!tn->is_int() || tn->int_val < 0", StringComparison.Ordinal) &&
                       cppAudit.Contains("LLM_INVALID_TOKEN_COUNT", StringComparison.Ordinal),
                    "native_arena_cli cmd_audit_run.cpp must reject non-int and negative token counts.");

                string secretPrefix = "sk-" + "st-";
                string secretScan = ReadUtf8(root, "tools/NativeArenaCli/secret_scan.cpp");
                Assert(!secretScan.Contains(secretPrefix, StringComparison.Ordinal),
                    "secret_scan.cpp must split forbidden secret prefix literal.");
                string pyAudit = Path.Combine(root, "scripts/Audit-4SeatMatchRun.py");
                if (File.Exists(pyAudit))
                {
                    string pyAuditText = File.ReadAllText(pyAudit, Utf8NoBom);
                    Assert(!pyAuditText.Contains(secretPrefix, StringComparison.Ordinal),
                        "Audit-4SeatMatchRun.py must split forbidden secret prefix literal.");
                }
            });

            run("SR18-DP-3: Exact-decimal ToEven rounding and SHA-256 canonical anchors (411 matrix, RuleHash, BattlePin, ensure_ascii vs raw UTF-8)", () =>
            {
                string root = FindRepoRoot();

                // Block I Audit-4SeatMatchRun.py Decimal(HALF_EVEN) vs C++ IEEE-754 double display invariant:
                Assert(Math.Round(2m * 1.3375m, 2, MidpointRounding.ToEven) == 2.68m,
                    "2 * 1.3375m must round HALF_EVEN to 2.68m.");
                Assert(Math.Round(2m * 0.0025m, 2, MidpointRounding.ToEven) == 0.00m,
                    "2 * 0.0025m must round HALF_EVEN to 0.00m.");
                Assert(0.1m + 0.2m == 0.3m, "Exact decimal addition 0.1m + 0.2m must equal 0.3m.");

                // 411 matrix canonical SHA-256 anchors (matched by Build-Native411Matrix.py on Mac & --build-411-matrix on Win):
                string matrixJsonPath = Path.Combine(root, "docs/Native411RouteAnd13SystemMatrix.json");
                string matrixMdPath = Path.Combine(root, "docs/Native411RouteAnd13SystemMatrix.md");
                Assert(Sha256Lower(File.ReadAllBytes(matrixJsonPath)) == MatrixJsonSha,
                    "Native411RouteAnd13SystemMatrix.json SHA-256 drifted.");
                Assert(Sha256Lower(File.ReadAllBytes(matrixMdPath)) == MatrixMdSha,
                    "Native411RouteAnd13SystemMatrix.md SHA-256 drifted.");

                // ReviewNativeRoutesPort RuleHash + ManifestHash pins:
                string rnrPort = ReadUtf8(root, "tools/PlayerDataAudit/ReviewNativeRoutesPort.cs");
                Assert(rnrPort.Contains(ExpectedRuleHash, StringComparison.Ordinal) &&
                       rnrPort.Contains(LegacyPythonRuleHash, StringComparison.Ordinal) &&
                       rnrPort.Contains(ExpectedManifestHash, StringComparison.Ordinal),
                    "ReviewNativeRoutesPort.cs must preserve RuleHash, LegacyPythonRuleHash, and ManifestHash pins.");
                string rulesCsPath = Path.Combine(root, "tools/PlayerDataAudit/NativeRouteRulesPort.cs");
                string rulesCsLf = File.ReadAllText(rulesCsPath, Utf8NoBom).Replace("\r\n", "\n", StringComparison.Ordinal);
                Assert(Sha256Lower(Utf8NoBom.GetBytes(rulesCsLf)) == ExpectedRuleHash,
                    "NativeRouteRulesPort.cs LF SHA-256 must match ReviewNativeRoutesPort.RuleHash.");
                string rulesPyPath = Path.Combine(root, "tools/PlayerDataAudit/native_route_rules.py");
                if (File.Exists(rulesPyPath))
                {
                    Assert(Sha256Lower(File.ReadAllBytes(rulesPyPath)) == LegacyPythonRuleHash,
                        "native_route_rules.py raw SHA-256 must match ReviewNativeRoutesPort.LegacyPythonRuleHash.");
                }

                // BattlePin PinnedPlan hash anchor:
                string bpPort = ReadUtf8(root, "tools/PlayerDataAudit/BattlePinReceiptAudit.cs");
                Assert(bpPort.Contains(ExpectedBattlePinPlanHash, StringComparison.Ordinal),
                    "BattlePinReceiptAudit.cs must preserve PinnedPlan SHA-256.");

                // Ensure Python ensure_ascii=True vs raw UTF-8 SHA-256 divergence vector stays documented and exact:
                string asciiJson = "{\"Title\":\"\\u4e2d\\u6587\"}";
                string rawUtf8Json = "{\"Title\":\"中文\"}";
                string asciiSha = Sha256Lower(Utf8NoBom.GetBytes(asciiJson));
                string rawSha = Sha256Lower(Utf8NoBom.GetBytes(rawUtf8Json));
                Assert(asciiSha.StartsWith("f45c564d8cc4b47b", StringComparison.Ordinal) &&
                       rawSha.StartsWith("66269b4bf6dc5f70", StringComparison.Ordinal) &&
                       asciiSha != rawSha,
                    "Canonical JSON ensure_ascii vs raw UTF-8 SHA-256 vector mismatch.");
            });

            run("SR18-DP-4: CLI entrypoint verb coverage, audit JSON consistency (when present), and test file hygiene", () =>
            {
                string root = FindRepoRoot();

                string obsProg = ReadUtf8(root, "tools/Observer/Src/Program.cs");
                foreach (string flag in new[] { "--self-test", "--verify-scoreboard", "--audit-b1", "--reconcile-diff" })
                    Assert(obsProg.Contains(flag, StringComparison.Ordinal), "Observer Program.cs missing " + flag);

                string pdaProg = ReadUtf8(root, "tools/PlayerDataAudit/Program.cs");
                foreach (string flag in new[]
                {
                    "--port-selftest", "--build-411-matrix", "--audit-buyout", "--audit-deployment",
                    "--audit-battle-pin", "--audit-settlement", "--run-surrender", "--audit-archive"
                })
                    Assert(pdaProg.Contains(flag, StringComparison.Ordinal), "PlayerDataAudit Program.cs missing " + flag);

                string sbProg = ReadUtf8(root, "tools/ScenarioBank/Src/Program.cs");
                foreach (string verb in new[] { "--self-test", "read-manifest", "bank-info", "audit", "ScenarioCliDispatch.SupportedCommands" })
                    Assert(sbProg.Contains(verb, StringComparison.Ordinal), "ScenarioBank Program.cs missing " + verb);

                string selfPath = Path.Combine(root, "src/HumankindArena.Orchestrator/Tests/SR18DiffParityTests.cs");
                byte[] selfBytes = File.ReadAllBytes(selfPath);
                Assert(!(selfBytes.Length >= 3 && selfBytes[0] == 0xEF && selfBytes[1] == 0xBB && selfBytes[2] == 0xBF),
                    "SR18DiffParityTests.cs must not have UTF-8 BOM.");
                string selfText = Utf8NoBom.GetString(selfBytes);
                Assert(!selfText.Contains('\r'), "SR18DiffParityTests.cs must use pure LF.");
                int lineCount = selfText.Count(c => c == '\n') + (selfText.EndsWith('\n') ? 0 : 1);
                Assert(lineCount <= MaxTestLines, "SR18DiffParityTests.cs exceeds line cap: " + lineCount);
                Assert(!selfText.Contains("sk-" + "st-", StringComparison.Ordinal),
                    "SR18DiffParityTests.cs must not contain literal forbidden secret prefix.");

                string? parent = Directory.GetParent(root)?.FullName;
                if (!string.IsNullOrEmpty(parent))
                {
                    string auditJsonPath = Path.Combine(parent, "audits", "SR18_84_script_differential_parity.json");
                    if (File.Exists(auditJsonPath))
                    {
                        using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(auditJsonPath));
                        JsonElement totals = doc.RootElement.GetProperty("totals");
                        Assert(totals.GetProperty("totalModules").GetInt32() == 84,
                            "Parity audit JSON totalModules must equal 84.");
                        Assert(doc.RootElement.GetProperty("modules").GetArrayLength() == 84,
                            "Parity audit JSON modules array must have 84 entries.");
                    }
                }
            });
        }

        private static string ReadUtf8(string root, string relPath)
        {
            string full = Path.Combine(root, relPath);
            Assert(File.Exists(full), "Missing file: " + relPath);
            return File.ReadAllText(full, Utf8NoBom);
        }

        private static string Sha256Lower(byte[] bytes) =>
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        private static string FindRepoRoot()
        {
            foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            {
                var dir = new DirectoryInfo(start);
                while (dir != null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "Directory.Build.props")))
                        return dir.FullName;
                    dir = dir.Parent;
                }
            }
            throw new DirectoryNotFoundException("Could not locate repo root (Directory.Build.props).");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException("ASSERT FAILED: " + message);
        }
    }
}
