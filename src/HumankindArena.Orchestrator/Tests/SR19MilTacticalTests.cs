using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-19 Military &amp; Tactical tests (ScopeReview / BattleActionPolicy):
/// - Ensures contender_not_verified (OwnContenderVerified != true) removes confirm and instant
///   (leaving AllowedBattleCommands empty on Confirmation even when CanConfirmNow == true).
/// - Preserves PureRunner17Tests:143-151 advisory-only button behavior for verified unknown_confirmation
///   and verifies already-confirmed / validator-no / verified-unconfirmed / hygiene invariants.
/// </summary>
public static class SR19MilTacticalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR19-1 (ScopeReview L8): contender_not_verified removes confirm, instant, ai, and auto_deploy even when CanConfirmNow=true", () =>
        {
            var battle = MakeConfirmationBattle(ownVerified: false, ownConfirmReady: false, canConfirmNow: true);
            var decision = BattleActionPolicy.Evaluate(battle, viewerEmpireIndex: 2, siegeCommandAvailable: false);
            Assert(decision.AllowedBattleCommands.Count == 0 &&
                   !decision.AllowedBattleCommands.Contains(BattleActionPolicy.BattleCommandConfirm) &&
                   !decision.AllowedBattleCommands.Contains(BattleActionPolicy.BattleCommandInstant) &&
                   !decision.AllowedBattleCommands.Contains(BattleActionPolicy.BattleCommandAi) &&
                   !decision.AllowedBattleCommands.Contains(BattleActionPolicy.BattleCommandAutoDeploy),
                $"contender_not_verified must expose zero battle commands, got [{string.Join(",", decision.AllowedBattleCommands)}].");
            Assert(decision.DisallowedBattleCommandReasons.GetValueOrDefault(BattleActionPolicy.BattleCommandConfirm) == "ConfirmationUnavailable",
                "contender_not_verified must record ConfirmationUnavailable for confirm.");
        });

        run("SR19-2 (PureRunner17 compat): verified Confirmation states honor CanConfirmNow and OwnConfirmationReady cleanly", () =>
        {
            // Verified + unconfirmed + CanConfirmNow=true -> offers confirm.
            var unconfirmed = MakeConfirmationBattle(ownVerified: true, ownConfirmReady: false, canConfirmNow: true);
            var d1 = BattleActionPolicy.Evaluate(unconfirmed, viewerEmpireIndex: 2, siegeCommandAvailable: false);
            Assert(d1.AllowedBattleCommands.Contains(BattleActionPolicy.BattleCommandConfirm) &&
                   d1.AllowedBattleCommands.Contains(BattleActionPolicy.BattleCommandAi) &&
                   d1.AllowedBattleCommands.Contains(BattleActionPolicy.BattleCommandAutoDeploy),
                $"Verified unconfirmed battle must retain confirm/ai/auto_deploy, got [{string.Join(",", d1.AllowedBattleCommands)}].");

            // Verified + already confirmed -> drops confirm.
            var confirmed = MakeConfirmationBattle(ownVerified: true, ownConfirmReady: true, canConfirmNow: true);
            var d2 = BattleActionPolicy.Evaluate(confirmed, viewerEmpireIndex: 2, siegeCommandAvailable: false);
            Assert(!d2.AllowedBattleCommands.Contains(BattleActionPolicy.BattleCommandConfirm),
                "Already-confirmed battle must drop confirm.");

            // Verified + validator no -> drops confirm.
            var validatorNo = MakeConfirmationBattle(ownVerified: true, ownConfirmReady: false, canConfirmNow: false);
            var d3 = BattleActionPolicy.Evaluate(validatorNo, viewerEmpireIndex: 2, siegeCommandAvailable: false);
            Assert(!d3.AllowedBattleCommands.Contains(BattleActionPolicy.BattleCommandConfirm),
                "CanConfirmNow=false must drop confirm.");

            // Verified + OwnConfirmationReady=null + CanConfirmNow=true -> preserved per PureRunner17Tests:143-151.
            var unknownReady = MakeConfirmationBattle(ownVerified: true, ownConfirmReady: null, canConfirmNow: true);
            var d4 = BattleActionPolicy.Evaluate(unknownReady, viewerEmpireIndex: 2, siegeCommandAvailable: false);
            Assert(d4.AllowedBattleCommands.Contains(BattleActionPolicy.BattleCommandConfirm),
                "PureRunner17Tests:143-151 contract preserves confirm button for verified unknown_confirmation when CanConfirmNow=true.");
        });

        run("SR19-3: Touched files obey line caps, pure LF, zero BOM, balanced braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            CheckFile(Path.Combine(root, "src", "HumankindArena.CliHost", "Rules", "BattleActionPolicy.cs"), 970);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR19MilTacticalTests.cs"), 1000);
        });
    }

    private static BattleCompleteState MakeConfirmationBattle(bool ownVerified, bool? ownConfirmReady, bool canConfirmNow) => new()
    {
        BattleGuid = 5580UL,
        BattleState = "Confirmation",
        AttackerEmpireIndex = 0,
        DefenderEmpireIndex = 2,
        IsFinished = false,
        IsAmbush = false,
        CanHumanInstantResolve = true,
        ViewerTurn = new BattleViewerTurnDto
        {
            EmpireIndex = 2,
            CurrentTurn = 94,
            BattleState = "Confirmation",
            ViewerRole = "Defender",
            PlayerControlEnabled = true,
            OwnContenderVerified = ownVerified,
            OwnConfirmationReady = ownConfirmReady,
            CanConfirmNow = canConfirmNow,
            CanRequestInstantResolveNow = true,
            CanSetAiControlNow = true,
            CanSetAutoDeployNow = true,
            ForceAIControl = true
        }
    };

    private static void CheckFile(string path, int maxLines)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
            $"{Path.GetFileName(path)} must not have a UTF-8 BOM.");
        string text = Encoding.UTF8.GetString(bytes);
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
            throw new InvalidOperationException("SR19-MilTactical assertion failed: " + message);
    }
}
