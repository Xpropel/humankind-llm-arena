using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-19 unifier suite covering:
    /// - SR19-U-1: Crossover RequestFields alignment (xover_arm{A,B}.json + xover_manifest_1214_qwen4.json),
    ///   sanitized InvalidDataException stderr reason in ScenarioCliDispatch.cs, and bijective Demand#D
    ///   canonicalization inside CrossoverPort.OpeningRequest (preserving CacheKey HMAC &amp; strict RequestFields).
    /// - SR19-U-2: DynamicBindings Army.GrowthStock/GrowthLimit, OrderGoToAndSettle-only audit_in_transit.cpp,
    ///   #721 4-way terminal alignment (audit_consistency.cpp + PlayerCampaign.Boundary.cs), and cmd_audit_run split.
    /// - SR19-U-3: Hygiene (pure LF, 0 BOM, line caps, lexical brace balance, 0 &lt;tuple&gt;, 0 secrets, 0 *.py).
    /// </summary>
    public static class SR19UnifierTests
    {
        private const int MaxCppLines = 600;
        private const int MaxSplitCmdAuditLines = 560;
        private const int MaxPortLines = 500;
        private const int MaxTestLines = 1000;
        private static readonly UTF8Encoding StrictUtf8NoBom =
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR19-U-1: Crossover RequestFields parity, sanitized stderr reason, and bijective Demand#D canonicalization", () =>
            {
                string root = FindRepoRoot();
                string legacyTail = "10" + "17";
                string deepModel = "deepseek-v4.1-flash-1214";
                string qwenModel = "qwen4-max";
                string secretToken = "sk-" + "st-";

                string[] jsonPaths =
                {
                    Path.Combine(root, "docs", "sr12_scenarios", "profiles", "xover_armA.json"),
                    Path.Combine(root, "docs", "sr12_scenarios", "profiles", "xover_armB.json"),
                    Path.Combine(root, "docs", "sr18_manifests", "xover_manifest_1214_qwen4.json")
                };
                foreach (string jp in jsonPaths)
                {
                    string raw = ReadClean(jp, MaxPortLines);
                    Assert(!raw.Contains(legacyTail, StringComparison.Ordinal), $"{Path.GetFileName(jp)} must not reference legacy {legacyTail}.");
                    Assert(!raw.Contains(secretToken, StringComparison.Ordinal), $"{Path.GetFileName(jp)} must not contain secret tokens.");
                    using var doc = JsonDocument.Parse(raw);
                    AssertExpectedModelRequestFields(doc.RootElement, Path.GetFileName(jp), deepModel, qwenModel);
                }

                string dispatch = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliDispatch.cs"), MaxPortLines);
                Assert(dispatch.Contains("SanitizeCrossoverReason(ex.Message)", StringComparison.Ordinal) &&
                       dispatch.Contains("private static string SanitizeCrossoverReason(string? msg)", StringComparison.Ordinal) &&
                       dispatch.Contains("trimmed.Contains(\":\\\\\", StringComparison.Ordinal)", StringComparison.Ordinal) &&
                       dispatch.Contains("bearer", StringComparison.Ordinal) &&
                       dispatch.Contains("api_key", StringComparison.Ordinal) &&
                       dispatch.Contains("Pair could not be verified. ", StringComparison.Ordinal),
                    "ScenarioCliDispatch.cs must sanitize crossover InvalidDataException reasons without leaking paths or secrets.");

                string crossover = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "CrossoverPort.cs"), MaxPortLines);
                string xSelf = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "CrossoverPort.SelfTest.cs"), MaxPortLines);
                Assert(crossover.Contains("internal static JsonArray CanonicalizeDemandTokens(JsonArray msgs)", StringComparison.Ordinal) &&
                       crossover.Contains("Demand#D(?:(<)|([0-9]+)(?![A-Za-z0-9_]))", StringComparison.Ordinal) &&
                       crossover.Contains("return \"Demand#D<<\";", StringComparison.Ordinal) &&
                       crossover.Contains("Demand#D<ord_{map.Count}>", StringComparison.Ordinal) &&
                       crossover.Contains("Signature(CanonicalizeDemandTokens(msgs!))", StringComparison.Ordinal) &&
                       crossover.Contains("actualKeys.SetEquals(required)", StringComparison.Ordinal),
                    "CrossoverPort.cs must bijectively canonicalize Demand#D tokens in TextSig without weakening key/RequestFields checks.");
                Assert(xSelf.Contains("bijective Demand#D HMAC parity", StringComparison.Ordinal) &&
                       xSelf.Contains("bijective Demand#D rejects merged tokens", StringComparison.Ordinal) &&
                       xSelf.Contains("bijective Demand#D rejects swapped back-reference", StringComparison.Ordinal) &&
                       xSelf.Contains("bijective Demand#D rejects literal <ord_0> spoof", StringComparison.Ordinal) &&
                       xSelf.Contains("own raw Demand#slot stays uncanonicalized", StringComparison.Ordinal),
                    "CrossoverPort.SelfTest.cs must verify positive, negative, spoof, and own-slot Demand#D cases.");

                string demandId = ReadClean(Path.Combine(root, "src", "PlayerScope", "BridgeGuard", "DemandIdentity.cs"), MaxPortLines);
                Assert(demandId.Contains("HMACSHA256", StringComparison.Ordinal),
                    "DemandIdentity.cs must retain HMACSHA256 CacheKey protection.");
            });

            run("SR19-U-2: DynamicBindings, audit_in_transit OrderGoToAndSettle-only, 4-way terminal checks, and cmd_audit_run split", () =>
            {
                string root = FindRepoRoot();
                string dyn = ReadClean(Path.Combine(root, "tools", "BindingVerifier", "DynamicBindings.cs"), MaxPortLines);
                Assert(dyn.Contains("\"Amplitude.Mercury.Simulation.Army\"", StringComparison.Ordinal) &&
                       dyn.Contains("FindFieldInHierarchy(simArmy, \"GrowthStock\") == null", StringComparison.Ordinal) &&
                       dyn.Contains("FindFieldInHierarchy(simArmy, \"GrowthLimit\") == null", StringComparison.Ordinal),
                    "DynamicBindings.cs must pin Simulation.Army.GrowthStock and GrowthLimit.");

                string cli = Path.Combine(root, "tools", "NativeArenaCli");
                string inTransit = ReadClean(Path.Combine(cli, "audit_in_transit.cpp"), MaxCppLines);
                string[] settleLines = inTransit.Split('\n').Where(l => l.Contains("OrderArmySettle", StringComparison.Ordinal)).ToArray();
                Assert(inTransit.Contains("ot->str_val != \"OrderGoToAndSettle\") return false;", StringComparison.Ordinal) &&
                       settleLines.Length == 3 &&
                       settleLines[0].Contains("ots == \"OrderJoinBattle\" || ots == \"OrderArmySettle\"", StringComparison.Ordinal) &&
                       settleLines[1].Contains("ot->str_val != \"OrderArmySettle\") continue;", StringComparison.Ordinal) &&
                       settleLines[2].Contains("ot->str_val != \"OrderArmySettle\") return false;", StringComparison.Ordinal) &&
                       inTransit.Contains("SettledObserved", StringComparison.Ordinal) &&
                       inTransit.Contains("SettlementGuid", StringComparison.Ordinal),
                    "audit_in_transit.cpp must restrict OrderArmySettle strictly to has_later_intervening_action and D15 SettledObserved verification.");

                string consistency = ReadClean(Path.Combine(cli, "audit_consistency.cpp"), MaxCppLines);
                Assert(consistency.Contains("bool manifest_confirmed_end", StringComparison.Ordinal) &&
                       consistency.Contains("|| manifest_confirmed_end;", StringComparison.Ordinal) &&
                       consistency.Contains("bt->int_val > last_t + 1", StringComparison.Ordinal) &&
                       consistency.Contains("SCOREBOARD_MODULES_MISMATCH", StringComparison.Ordinal) &&
                       consistency.Contains("SCOREBOARD_INITIAL_END_SIGNAL_INVALID", StringComparison.Ordinal),
                    "audit_consistency.cpp must align #721 4-way terminal checks.");

                string boundary = ReadClean(Path.Combine(root, "tools", "PlayerDataAudit", "PlayerCampaign.Boundary.cs"), MaxPortLines);
                Assert(boundary.Contains("TryGetProperty(\"InitialEndSignal\", out var ies)", StringComparison.Ordinal) &&
                       boundary.Contains("it>=start && it<=observed && isf>=0 && (it!=observed || isf<=time)", StringComparison.Ordinal) &&
                       boundary.Contains("observed==last+1 || observed==last", StringComparison.Ordinal),
                    "PlayerCampaign.Boundary.cs must validate InitialEndSignal Turn/SandboxFrame bounds.");

                string cmdAudit = ReadClean(Path.Combine(cli, "cmd_audit_run.cpp"), MaxSplitCmdAuditLines);
                string helperHpp = ReadClean(Path.Combine(cli, "audit_run_helpers.hpp"), MaxCppLines);
                string helperCpp = ReadClean(Path.Combine(cli, "audit_run_helpers.cpp"), MaxCppLines);
                string buildMac = ReadClean(Path.Combine(cli, "build_mac.sh"), MaxCppLines);
                string buildWin = ReadClean(Path.Combine(cli, "build_win.ps1"), MaxCppLines);
                Assert(cmdAudit.Contains("#include \"audit_run_helpers.hpp\"", StringComparison.Ordinal) &&
                       cmdAudit.Contains("write_audit_json_tail(", StringComparison.Ordinal) &&
                       helperHpp.Contains("parse_expected_models_spec", StringComparison.Ordinal) &&
                       helperCpp.Contains("write_audit_json_tail(", StringComparison.Ordinal) &&
                       buildMac.Contains("/audit_run_helpers.cpp", StringComparison.Ordinal) &&
                       buildWin.Contains("'audit_run_helpers.cpp'", StringComparison.Ordinal),
                    "audit_run_helpers.{hpp,cpp} must be extracted from cmd_audit_run.cpp and wired into both build scripts.");
            });

            run("SR19-U-3: Hygiene, line caps, lexical brace balance, zero <tuple>/secrets, and zero *.py repo-wide", () =>
            {
                string root = FindRepoRoot();
                var checks = new (string Rel, int Cap, bool IsCpp)[]
                {
                    ("docs/sr12_scenarios/profiles/xover_armA.json", MaxPortLines, false),
                    ("docs/sr12_scenarios/profiles/xover_armB.json", MaxPortLines, false),
                    ("docs/sr18_manifests/xover_manifest_1214_qwen4.json", MaxPortLines, false),
                    ("tools/ScenarioBank/Src/ScenarioCliDispatch.cs", MaxPortLines, false),
                    ("tools/ScenarioBank/Src/CrossoverPort.cs", MaxPortLines, false),
                    ("tools/ScenarioBank/Src/CrossoverPort.SelfTest.cs", MaxPortLines, false),
                    ("tools/BindingVerifier/DynamicBindings.cs", MaxPortLines, false),
                    ("tools/PlayerDataAudit/PlayerCampaign.Boundary.cs", MaxPortLines, false),
                    ("tools/NativeArenaCli/audit_consistency.cpp", MaxCppLines, true),
                    ("tools/NativeArenaCli/audit_run_helpers.hpp", MaxCppLines, true),
                    ("tools/NativeArenaCli/audit_run_helpers.cpp", MaxCppLines, true),
                    ("tools/NativeArenaCli/cmd_audit_run.cpp", MaxSplitCmdAuditLines, true),
                    ("tools/NativeArenaCli/build_mac.sh", MaxCppLines, false),
                    ("tools/NativeArenaCli/build_win.ps1", MaxCppLines, false),
                    ("src/HumankindArena.Orchestrator/Tests/SR19UnifierTests.cs", MaxTestLines, false)
                };
                string secretPrefix = "sk-" + "st-";
                foreach (var (rel, cap, isCpp) in checks)
                {
                    string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                    string text = ReadClean(full, cap);
                    Assert(!text.Contains(secretPrefix, StringComparison.Ordinal), $"{rel} contains disallowed secret literal.");
                    Assert(HasBalancedLexicalBraces(text), $"{rel} has unbalanced braces.");
                    if (isCpp)
                    {
                        Assert(!text.Contains("<tuple>", StringComparison.Ordinal), $"{rel} must not include <tuple>.");
                        Assert(!text.Contains("= -1", StringComparison.Ordinal), $"{rel} must not assign unary minus-one.");
                    }
                }
                string[] pyFiles = Directory.GetFiles(root, "*.py", SearchOption.AllDirectories)
                    .Where(p => !p.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    .ToArray();
                Assert(pyFiles.Length == 0, $"Expected 0 *.py files repo-wide, found {pyFiles.Length}.");
            });

            run("SR19-U-4: SR19-P1-1 PlayerInputRequiredException distinguishes round-cap/pending pauses from HTTP=0 provider pauses", () =>
            {
                string genericMsg = ArenaMatchRunner.FormatPlayerPauseMessage(148, 3);
                string capMsg = ArenaMatchRunner.FormatPlayerPauseMessage(148, 3, "Pending end_turn confirmation remained unresolved after wake-up budget.");
                string battleMsg = ArenaMatchRunner.FormatPlayerPauseMessage(148, 3, "Mandatory decision remained unresolved after wake-up budget (ActiveBattle).");
                string providerMsg = ArenaMatchRunner.FormatPlayerPauseMessage(148, 3,
                    "Automatic same-player resume blocked on ambiguous post-send HTTP=0 pauses; resume only after verifying recoverable pre-connect/retryable failure.");

                Assert(genericMsg.Contains("T148 E3", StringComparison.Ordinal) && !genericMsg.Contains("HTTP=0", StringComparison.Ordinal),
                    "Generic pause message must not falsely claim HTTP=0 pauses: " + genericMsg);
                Assert(capMsg.Contains("wake-up budget", StringComparison.Ordinal) && !capMsg.Contains("HTTP=0", StringComparison.Ordinal),
                    "Pending end_turn pause must not claim HTTP=0: " + capMsg);
                Assert(battleMsg.Contains("ActiveBattle", StringComparison.Ordinal) && !battleMsg.Contains("HTTP=0", StringComparison.Ordinal),
                    "Mandatory battle pause must report category without HTTP=0: " + battleMsg);
                Assert(providerMsg.Contains("HTTP=0", StringComparison.Ordinal),
                    "Provider pause must preserve HTTP=0 guidance.");
                string http499Detail = ArenaMatchRunner.FormatProviderPauseDetail(new EmpireTurnSessionResult
                {
                    ProviderFailed = true, ProviderFailureHttpStatus = 499, ProviderFailureAttempts = 1, ProviderFailureStage = "HttpStatus"
                });
                Assert(http499Detail.Contains("HTTP=499", StringComparison.Ordinal) && !http499Detail.Contains("HTTP=0", StringComparison.Ordinal),
                    "Non-zero HTTP failure must not be mislabeled as HTTP=0: " + http499Detail);

                string root = FindRepoRoot();
                string helpers = ReadClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "ArenaMatchRunner.Helpers.cs"), MaxTestLines);
                string elim = ReadClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "SeatElimination.cs"), MaxTestLines);
                Assert(helpers.Contains("if (wakeRes.ProviderFailed)\n                            throw new PlayerInputRequiredException(turn, target.Emp.EmpireIndex, FormatProviderPauseDetail(wakeRes));", StringComparison.Ordinal) &&
                       elim.Contains("r.ProviderFailed ? FormatProviderPauseDetail(r)", StringComparison.Ordinal),
                    "FormatProviderPauseDetail must be attached strictly on ProviderFailed branches.");
            });
        }

        private static void AssertExpectedModelRequestFields(JsonElement root, string name, string deepModel, string qwenModel)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            void CheckProfile(JsonElement obj, string ctx)
            {
                if (!obj.TryGetProperty("Model", out var mProp) || mProp.ValueKind != JsonValueKind.String) return;
                string model = mProp.GetString() ?? string.Empty;
                Assert(obj.TryGetProperty("RequestFields", out var rf) && rf.ValueKind == JsonValueKind.Object,
                    $"{name} {ctx} ({model}) missing RequestFields object.");
                if (model == deepModel)
                {
                    Assert(rf.TryGetProperty("thinking", out var th) && th.ValueKind == JsonValueKind.Object &&
                           th.TryGetProperty("type", out var tp) && tp.GetString() == "enabled",
                        $"{name} {ctx} deep model RequestFields mismatch.");
                    seen.Add(deepModel);
                }
                else if (model == qwenModel)
                {
                    Assert(rf.TryGetProperty("enable_thinking", out var et) && et.ValueKind == JsonValueKind.True &&
                           rf.TryGetProperty("thinking_budget", out var tb) && tb.ValueKind == JsonValueKind.Number && tb.GetInt64() == 262144,
                        $"{name} {ctx} qwen model RequestFields mismatch.");
                    seen.Add(qwenModel);
                }
            }

            if (root.TryGetProperty("DefaultModelProfile", out var def)) CheckProfile(def, "DefaultModelProfile");
            if (root.TryGetProperty("EmpireModelOverrides", out var ovr) && ovr.ValueKind == JsonValueKind.Object)
                foreach (var prop in ovr.EnumerateObject()) CheckProfile(prop.Value, "EmpireModelOverrides." + prop.Name);
            if (root.TryGetProperty("Models", out var models) && models.ValueKind == JsonValueKind.Array)
                foreach (var item in models.EnumerateArray()) CheckProfile(item, "Models[]");
            Assert(seen.Contains(deepModel) && seen.Contains(qwenModel),
                $"{name} must declare RequestFields for both {deepModel} and {qwenModel}.");
        }

        private static string ReadClean(string path, int maxLines)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] bytes = File.ReadAllBytes(path);
            bool hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            Assert(!hasBom, "Unexpected UTF-8 BOM: " + path);
            string text = StrictUtf8NoBom.GetString(bytes);
            Assert(!text.Contains('\r'), "Expected pure LF endings: " + path);
            int lines = text.Length == 0 ? 0 : text.TrimEnd('\n').Split('\n').Length;
            Assert(lines <= maxLines, $"{path} has {lines} lines (cap {maxLines}).");
            return text;
        }

        private static bool HasBalancedLexicalBraces(string text)
        {
            int depth = 0;
            bool inStr = false, inChar = false, inLine = false, inBlock = false, escaped = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                char next = i + 1 < text.Length ? text[i + 1] : '\0';
                if (inLine) { if (c == '\n') inLine = false; continue; }
                if (inBlock) { if (c == '*' && next == '/') { inBlock = false; i++; } continue; }
                if (inStr) { if (escaped) escaped = false; else if (c == '\\') escaped = true; else if (c == '"') inStr = false; continue; }
                if (inChar) { if (escaped) escaped = false; else if (c == '\\') escaped = true; else if (c == '\'') inChar = false; continue; }
                if (c == '/' && next == '/') { inLine = true; i++; continue; }
                if (c == '/' && next == '*') { inBlock = true; i++; continue; }
                if (c == '"') { inStr = true; continue; }
                if (c == '\'') { inChar = true; continue; }
                if (c == '{') depth++;
                else if (c == '}') { depth--; if (depth < 0) return false; }
            }
            return depth == 0 && !inStr && !inChar && !inBlock;
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            dir = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("SR19UnifierTests failed: " + message);
        }
    }
}
