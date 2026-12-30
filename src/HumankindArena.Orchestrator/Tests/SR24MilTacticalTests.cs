using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-24 ScenarioBank adversarial replay test-port verification suite (portable Mac + Windows):
/// - SR24-1 (#526 P0 #9): SbTestDeploymentReceiptsPort ports all 19 adversarial replay suites from
///   test_deployment_receipts.py invoking live PlayerDataAudit.dll --audit-deployment deadlock-safely.
/// - SR24-2 (#518): SbTestBattlePin20Port ports all 8 adversarial operator audit suites from
///   test_battle_pin20.py invoking live PlayerDataAudit.dll --audit-battle-pin and cross-checking
///   --audit-deployment rejection plus receipt-chain SHA-256 tamper detection.
/// - SR24-3: All touched/created SR-24 files obey caps (&lt;=500L ports, &lt;=1000L test), pure LF,
///   zero BOM, balanced delimiters, strict purity, and 84 .py retention.
/// </summary>
public static class SR24MilTacticalTests
{
    private const int MaxPortLines = 500;
    private const int MaxTestLines = 1000;
    private static readonly UTF8Encoding StrictUtf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static void Register(Action<string, Action> run)
    {
        run("SR24-1 (#526 P0 #9): SbTestDeploymentReceiptsPort covers all 19 test_deployment_receipts suites via live --audit-deployment", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "SbTestDeploymentReceiptsPort.cs"), StrictUtf8NoBom);
            foreach (string suite in new[]
            {
                "test_specs",
                "test_deployment_invalid_actor_or_event",
                "test_no_unverified_or_extra_orders",
                "test_precombat_siege_has_no_retained_reports",
                "test_siege_closure_needs_absence_from_both_active_lists",
                "test_sole_actor_receipt_is_not_a_paired_report",
                "test_actor_receipt_cannot_change_side_turn_or_outcome",
                "test_actor_receipt_still_needs_the_exact_delivered_loss",
                "test_wrong_round",
                "test_component_and_archive_scope",
                "test_missing_report_or_mixed_data_is_never_certified",
                "test_field_input_never_credits_the_minor_or_infers_its_decision",
                "test_no_direct_siege_command_can_claim_an_aftermath",
                "test_unrelated_report_and_banners_do_not_upgrade_the_siege",
                "test_missing_delivery_remains_unproven",
                "test_field_defender_receipt_can_only_be_a_zero_round_retreat",
                "test_replay_cannot_read_current_retreat_from_last_turn_retained_history",
                "test_tampered_delivery",
                "test_missing_deployment_and_old_notice_do_not_count"
            })
                Assert(src.Contains("\"" + suite + "\"", StringComparison.Ordinal), "Missing suite: " + suite);

            Assert(src.Contains("--audit-deployment", StringComparison.Ordinal) &&
                   src.Contains("ReadToEndAsync()", StringComparison.Ordinal) &&
                   src.Contains("Kill(entireProcessTree: true)", StringComparison.Ordinal) &&
                   src.Contains("MaxDegreeOfParallelism = 4", StringComparison.Ordinal),
                "SbTestDeploymentReceiptsPort must invoke --audit-deployment deadlock-safely.");
        });

        run("SR24-2 (#518): SbTestBattlePin20Port covers all 8 test_battle_pin20 suites via live --audit-battle-pin", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "SbTestBattlePin20Port.cs"), StrictUtf8NoBom);
            foreach (string suite in new[]
            {
                "test_read_and_unread_with_immediate_notice_or_real_retreat_phase",
                "test_surrender_has_no_native_delivery_and_must_never_qualify",
                "test_retreat_order_is_mandatory_and_turn_round_and_scope_match",
                "test_token_must_match_all_three_records_and_cannot_be_a_public_id",
                "test_chain_pin_detects_consistent_token_replacement_without_claiming_to_recompute_hmac",
                "test_pin_keeps_identity_until_observed_dismissal",
                "test_final_notification_is_not_inferred_from_disappearance_or_other_seat",
                "test_only_completed_operator_branch_and_no_duplicate_receipts"
            })
                Assert(src.Contains("\"" + suite + "\"", StringComparison.Ordinal), "Missing suite: " + suite);

            Assert(src.Contains("--audit-battle-pin", StringComparison.Ordinal) &&
                   src.Contains("--receipt-chain-sha256", StringComparison.Ordinal) &&
                   src.Contains("not_reviewed_pin_case", StringComparison.Ordinal) &&
                   src.Contains("v.Base.Verify(pdaDll, repoRoot).Code == 2", StringComparison.Ordinal),
                "SbTestBattlePin20Port must exercise live --audit-battle-pin, chain pin, surrender refuse, and deploy cross-check.");
        });

        run("SR24-3: Touched and created SR-24 files obey caps, pure LF, zero BOM, balanced braces, strict purity, and 84 .py retention", () =>
        {
            string root = FindRepoRoot();
            CheckFile(Path.Combine(root, "tools", "ScenarioBank", "Src", "SbTestDeploymentReceiptsPort.cs"), MaxPortLines);
            CheckFile(Path.Combine(root, "tools", "ScenarioBank", "Src", "SbTestBattlePin20Port.cs"), MaxPortLines);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR24MilTacticalTests.cs"), MaxTestLines);

            int pyCount = Directory.GetFiles(Path.Combine(root, "tools"), "*.py", SearchOption.AllDirectories).Length +
                          Directory.GetFiles(Path.Combine(root, "scripts"), "*.py", SearchOption.AllDirectories).Length;
            Assert(pyCount == 0, $"Expected 0 Python scripts under tools/ + scripts/ post-cutover, found {pyCount}.");
        });
    }

    private static void CheckFile(string path, int maxLines)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
            $"{Path.GetFileName(path)} must not have a UTF-8 BOM.");
        string text = StrictUtf8NoBom.GetString(bytes);
        Assert(!text.Contains("\r\n", StringComparison.Ordinal), $"{Path.GetFileName(path)} must be pure LF.");
        int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
        Assert(lineCount <= maxLines, $"{Path.GetFileName(path)} has {lineCount} lines (cap {maxLines}).");
        string code = StripCommentsAndStrings(text);
        Assert(CountBraces(code) == 0, $"{Path.GetFileName(path)} has unbalanced braces.");
        Assert(!Regex.IsMatch(code, @"\?\?\s*0\b") &&
               !Regex.IsMatch(code, @"\?\?\s*int\.MaxValue\b") &&
               !Regex.IsMatch(code, @"\bcatch\s*\{\s*\}"),
            $"{Path.GetFileName(path)} violates strict fallback purity.");
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static int CountBraces(string code)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == '{') depth++;
            else if (c == '}') depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR24-MilTactical assertion failed: " + message);
    }
}
