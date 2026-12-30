using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-29b regression suite for MR29-P0-1 (AB-BA sync-thread deadlock during
/// BattleReportL1Reader.TryRead -> OwnBattleEligibility.ReadButtons inside CityRead.Locked):
/// - MR29b-1: Optional includeEligibilityButtons parameter on TryRead/ReadViewerTurn preserves
///            snapshot extractor defaults and NativeResultPresentationActive when skipped.
/// - MR29b-2: OwnBattleEligibility inline fast-path gates strictly on the 7 Cecil-verified pure
///            validators, callerHoldsApiMutex, MainThreadWork.IsOnMainThread, and !IsOnSandboxSyncThread;
///            PopulateSingleDispatchButton covers instant_resolve_battle, acknowledge_battle_result,
///            and needsContinueSiege.
/// - MR29b-3: Main-thread CityRead.Locked callers pass false while PlayerBattleOrders assault/sortie
///            retains the exact Takeover34 pin, and Patch_AIController_SynchronizeData Prefix drains
///            caller-held sync work without skipping native SynchronizeData.
/// - MR29b-4: Line caps, pure LF, no BOM, balanced braces, and strict-gate purity checks.
/// </summary>
public static class MR29bBattleDispatchNoSyncDeadlockTests
{
    private static readonly string[] ExpectedPureValidators =
    {
        "ValidateOrderBattleSetForcedAIControl",
        "ValidateOrderBattleSetAutoDeploy",
        "ValidateOrderBattleConfirmation",
        "ValidateOrderBattleSetInstantResolve",
        "ValidateOrderBattleResultAcknowledge",
        "ValidateOrderBattleContinueSiege",
        "ValidateOrderBattleAbandonSiege"
    };

    private static readonly string[] NonPureValidators =
    {
        "ValidateOrderCreateBattle",
        "ValidateOrderBattleRetreat",
        "ValidateOrderBattleSurrender",
        "ValidateOrderJoinBattle",
        "ValidateOrderBattleEndDeployment",
        "ValidateOrderBattleEndRound"
    };

    public static void Register(Action<string, Action> run)
    {
        run("MR29b-1: TryRead/ReadViewerTurn add optional includeEligibilityButtons defaulting to true and preserve NativeResultPresentationActive", () =>
        {
            string root = FindRepoRoot();
            string reportFacts = StripComments(ReadRepo(root, "src/HumankindLLMBridge/Extractors/BattleReportFacts.cs"));
            string scopeExtract = StripComments(ReadRepo(root, "src/HumankindLLMBridge/Extractors/BattleScopeExtraction.cs"));
            string turnFacts = StripComments(ReadRepo(root, "src/HumankindLLMBridge/Extractors/BattleTurnFacts.cs"));

            // Assertion 1: TryRead signature and forwarding.
            Assert(reportFacts.Contains("public static bool TryRead(ulong battleGuid, int viewerEmpireIndex, out BattleReportL1Snapshot snapshot, bool includeEligibilityButtons = true)", StringComparison.Ordinal) &&
                   reportFacts.Contains("result.ViewerTurn = ReadViewerTurn(battleObject, viewerEmpireIndex, includeEligibilityButtons);", StringComparison.Ordinal),
                "BattleReportL1Reader.TryRead must declare optional bool includeEligibilityButtons = true and forward it to ReadViewerTurn.");

            // Assertion 2: Snapshot extractors keep default true (3-arg call).
            Assert(reportFacts.Contains("BattleReportL1Reader.TryRead(battleDto.BattleGuid, me.EmpireIndex, out l1Snapshot)", StringComparison.Ordinal) &&
                   scopeExtract.Contains("BattleReportL1Reader.TryRead(battleDto.BattleGuid, me.EmpireIndex, out l1Snapshot)", StringComparison.Ordinal),
                "BattleReportFacts and BattleScopeExtraction snapshot callers must keep default includeEligibilityButtons = true.");

            // Assertion 3: ReadViewerTurn skips ReadButtons when false while still setting NativeResultPresentationActive.
            string readTurn = SliceMethod(turnFacts, "private static BattleViewerTurnDto ReadViewerTurn(", "private static bool? ReadOwnAutoDeploy(");
            Assert(readTurn.Contains("bool includeEligibilityButtons = true", StringComparison.Ordinal) &&
                   readTurn.Contains("if (includeEligibilityButtons)", StringComparison.Ordinal) &&
                   readTurn.Contains("OwnBattleEligibility.ReadButtons(viewer, ReadUlong(battle, _fiBattleGuid), turn);", StringComparison.Ordinal) &&
                   readTurn.Contains("BattleState.Result.ToString()", StringComparison.Ordinal) &&
                   readTurn.Contains("BattleState.ResultAcknowledge.ToString()", StringComparison.Ordinal) &&
                   readTurn.Contains("turn.NativeResultPresentationActive = RenderModeController.NativeBattleResultPresentation();", StringComparison.Ordinal),
                "ReadViewerTurn must skip ReadButtons when includeEligibilityButtons is false while still setting NativeResultPresentationActive on Result/ResultAcknowledge.");
        });

        run("MR29b-2: OwnBattleEligibility inline fast-path matches exactly 7 pure validators and PopulateSingleDispatchButton refreshes single action", () =>
        {
            string root = FindRepoRoot();
            string elig = StripComments(ReadRepo(root, "src/HumankindLLMBridge/Extractors/OwnBattleEligibility.cs"));

            // Assertion 4: Exact 7 pure read-only battle-state validators (and zero extra validators).
            string pureFn = SliceMethod(elig, "private static bool IsPureReadOnlyBattleStateValidator(", "private static bool? InvokeDepartmentValidator(");
            var matchedCases = Regex.Matches(pureFn, @"case\s+""(ValidateOrder[^""]+)""\s*:")
                .Cast<Match>()
                .Select(m => m.Groups[1].Value)
                .ToList();
            Assert(matchedCases.Count == ExpectedPureValidators.Length &&
                   matchedCases.Distinct(StringComparer.Ordinal).Count() == ExpectedPureValidators.Length &&
                   ExpectedPureValidators.All(v => matchedCases.Contains(v, StringComparer.Ordinal)),
                "IsPureReadOnlyBattleStateValidator must match exactly the 7 Cecil-verified validators.");
            Assert(NonPureValidators.All(v => !pureFn.Contains(v, StringComparison.Ordinal)),
                "IsPureReadOnlyBattleStateValidator must reject non-pure validators such as ValidateOrderCreateBattle or ValidateOrderBattleRetreat.");

            // Assertion 5: Validate inline branch conditions and fallback retention.
            string validateFn = SliceMethod(elig, "private static bool? Validate(", "\n        }\n    }");
            int inlineIdx = validateFn.IndexOf("return InvokeDepartmentValidator(me, method, input);", StringComparison.Ordinal);
            int fallbackIdx = validateFn.IndexOf("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal);
            Assert(validateFn.Contains("object apiMutex = SandboxAccess.GetAiApiMutex();", StringComparison.Ordinal) &&
                   validateFn.Contains("bool callerHoldsApiMutex = apiMutex != null && System.Threading.Monitor.IsEntered(apiMutex);", StringComparison.Ordinal) &&
                   validateFn.Contains("!SnapshotSyncHook.IsOnSandboxSyncThread && callerHoldsApiMutex &&", StringComparison.Ordinal) &&
                   validateFn.Contains("MainThreadWork.IsOnMainThread && IsPureReadOnlyBattleStateValidator(method)", StringComparison.Ordinal) &&
                   inlineIdx > 0 && fallbackIdx > inlineIdx &&
                   validateFn.Contains("() => InvokeDepartmentValidator(me, method, input)", StringComparison.Ordinal),
                "Validate must execute InvokeDepartmentValidator inline only under callerHoldsApiMutex + MainThreadWork.IsOnMainThread + !IsOnSandboxSyncThread + pure validator, while retaining TryExecuteOnSandboxSyncThread.");

            // Assertion 6: PopulateSingleDispatchButton handles the 3 dispatch actions under strict own-contender guard.
            string singleFn = SliceMethod(elig, "internal static void PopulateSingleDispatchButton(", "internal static bool? Direct(");
            Assert(singleFn.Contains("if (turn == null || turn.OwnContenderVerified != true || me < 0 || battle == 0 || turn.EmpireIndex != me) return;", StringComparison.Ordinal) &&
                   singleFn.Contains("actionKey == \"instant_resolve_battle\"", StringComparison.Ordinal) &&
                   singleFn.Contains("ValidateOrderBattleSetInstantResolve", StringComparison.Ordinal) &&
                   singleFn.Contains("actionKey == \"acknowledge_battle_result\"", StringComparison.Ordinal) &&
                   singleFn.Contains("ValidateOrderBattleResultAcknowledge", StringComparison.Ordinal) &&
                   singleFn.Contains("if (needsContinueSiege)", StringComparison.Ordinal) &&
                   singleFn.Contains("ValidateOrderBattleContinueSiege", StringComparison.Ordinal),
                "PopulateSingleDispatchButton must guard own-contender identity and refresh instant_resolve_battle, acknowledge_battle_result, and needsContinueSiege.");
        });

        run("MR29b-3: Main-thread CityRead.Locked callers pass false, Takeover34 pin stays intact, and SynchronizeData Prefix drains caller-held work", () =>
        {
            string root = FindRepoRoot();
            string pb = StripComments(ReadRepo(root, "src/HumankindLLMBridge/Orders/PlayerBattleOrders.cs"));
            string tac = StripComments(ReadRepo(root, "src/HumankindLLMBridge/Orders/TacticalOrders.cs"));
            string forecast = StripComments(ReadRepo(root, "src/HumankindLLMBridge/Orders/BattleForecast.cs"));
            string report = StripComments(ReadRepo(root, "src/HumankindLLMBridge/Orders/PlayerReportOrders.cs"));
            string diag = StripComments(ReadRepo(root, "src/HumankindLLMBridge/SandboxOrderDiagnostics.MilitaryAndBattle.cs"));
            string late = StripComments(ReadRepo(root, "src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs"));

            // Assertion 7: PlayerBattleOrders.Current passes false and populates single button before ack/instant/continue checks.
            string currentFn = SliceMethod(pb, "bool Current()", "GameActionResultDto Send(");
            int tryReadFalseIdx = currentFn.IndexOf("!BattleReportL1Reader.TryRead(guid, viewer, out var facts, false)", StringComparison.Ordinal);
            int populateIdx = currentFn.IndexOf("OwnBattleEligibility.PopulateSingleDispatchButton(viewer, guid, key, continuation != null, facts.ViewerTurn);", StringComparison.Ordinal);
            int ackIdx = currentFn.IndexOf("if (acknowledgement &&", StringComparison.Ordinal);
            int instantIdx = currentFn.IndexOf("if (instant &&", StringComparison.Ordinal);
            int contIdx = currentFn.IndexOf("if (continuation!=null &&", StringComparison.Ordinal);
            Assert(tryReadFalseIdx > 0 && populateIdx > tryReadFalseIdx &&
                   ackIdx > populateIdx && instantIdx > populateIdx && contIdx > populateIdx,
                "PlayerBattleOrders.Current must pass false to TryRead and call PopulateSingleDispatchButton before acknowledgement, instant, and continuation checks.");

            // Assertion 8: Takeover34RouteGapTests pin remains verbatim on assault/sortie launch path.
            Assert(pb.Contains("BattleReportL1Reader.TryRead(guid, viewer, out var live)", StringComparison.Ordinal),
                "PlayerBattleOrders assault/sortie path must retain exact BattleReportL1Reader.TryRead(guid, viewer, out var live).");

            // Assertion 9: All other main-thread CityRead.Locked call sites pass false.
            Assert(tac.Contains("BattleReportL1Reader.TryRead(q.BattleGuid, q.Viewer, out var live, false)", StringComparison.Ordinal) &&
                   forecast.Contains("BattleReportL1Reader.TryRead(q.BattleGuid, q.Viewer, out var live, false)", StringComparison.Ordinal) &&
                   report.Contains("BattleReportL1Reader.TryRead(b.SimulationEntityGUID, seat, out var live, false)", StringComparison.Ordinal) &&
                   diag.Contains("!BattleReportL1Reader.TryRead(battleGuid, seat, out var live, false)", StringComparison.Ordinal) &&
                   diag.Contains("BattleReportL1Reader.TryRead(battleGuid, seat, out var live, false) && ReferenceEquals(live.LiveBattle, battle)", StringComparison.Ordinal),
                "TacticalOrders, BattleForecast, PlayerReportOrders, and both SandboxOrderDiagnostics.MilitaryAndBattle sites must pass false.");

            // Assertion 10: Defense-in-depth Patch_AIController_SynchronizeData Prefix never skips native method.
            int latePatchIdx = late.IndexOf("internal static class Patch_AIController_LateUpdate", StringComparison.Ordinal);
            int syncPatchIdx = late.IndexOf("[HarmonyPatch(\"Amplitude.Mercury.AI.AIController, Amplitude.Mercury.Firstpass\", \"SynchronizeData\")]", StringComparison.Ordinal);
            Assert(latePatchIdx > 0 && syncPatchIdx > latePatchIdx,
                "Patch_AIController_SynchronizeData must sit next to Patch_AIController_LateUpdate.");
            string syncPatch = late.Substring(syncPatchIdx);
            Assert(syncPatch.Contains("internal static class Patch_AIController_SynchronizeData", StringComparison.Ordinal) &&
                   syncPatch.Contains("static void Prefix(object __instance)", StringComparison.Ordinal) &&
                   syncPatch.Contains("RunLateUpdateCallerHeldSyncWork(__instance);", StringComparison.Ordinal) &&
                   !syncPatch.Contains("static bool Prefix(", StringComparison.Ordinal),
                "Patch_AIController_SynchronizeData must define a void Prefix calling RunLateUpdateCallerHeldSyncWork without skipping native SynchronizeData.");
        });

        run("MR29b-4: Modified production files and MR29b test suite satisfy line caps, LF/no-BOM, brace balance, and strict-gate purity", () =>
        {
            string root = FindRepoRoot();
            var caps = new (string Rel, int MaxLines)[]
            {
                ("src/HumankindLLMBridge/Extractors/BattleReportFacts.cs", 950),
                ("src/HumankindLLMBridge/Extractors/BattleTurnFacts.cs", 960),
                ("src/HumankindLLMBridge/Extractors/OwnBattleEligibility.cs", 980),
                ("src/HumankindLLMBridge/Orders/PlayerBattleOrders.cs", 960),
                ("src/HumankindLLMBridge/Orders/TacticalOrders.cs", 960),
                ("src/HumankindLLMBridge/Orders/BattleForecast.cs", 980),
                ("src/HumankindLLMBridge/Orders/PlayerReportOrders.cs", 980),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.MilitaryAndBattle.cs", 950),
                ("src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs", 960),
                ("src/HumankindArena.Orchestrator/Tests/MR29bBattleDispatchNoSyncDeadlockTests.cs", 1000)
            };

            string emptyCatchPattern = @"catch\s*\{\s*\}";
            string nullCoalesceZeroPattern = @"\?\?\s*0\b";
            string nullCoalesceMaxPattern = @"\?\?\s*int\.MaxValue\b";
            string assignNegOnePattern = @"=\s*-1\b";

            // Assertion 11 & 12: Caps, encodings, brace balance, strict purity, and diagnostics forbidden tokens.
            foreach (var (rel, maxLines) in caps)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    rel + " must not contain a UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF line endings.");
                string raw = System.Text.Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} has {lines} lines (cap {maxLines}).");

                string stripped = StripCommentsAndStrings(raw);
                Assert(CountBraces(stripped) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(stripped, emptyCatchPattern), rel + " must not contain empty catch blocks.");
                Assert(!Regex.IsMatch(stripped, nullCoalesceZeroPattern) &&
                       !Regex.IsMatch(stripped, nullCoalesceMaxPattern),
                    rel + " must not introduce null-coalesce 0 or int.MaxValue.");
            }

            string eligCode = StripCommentsAndStrings(ReadRepo(root, "src/HumankindLLMBridge/Extractors/OwnBattleEligibility.cs"));
            string lateCode = StripCommentsAndStrings(ReadRepo(root, "src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs"));
            string selfCode = StripCommentsAndStrings(ReadRepo(root, "src/HumankindArena.Orchestrator/Tests/MR29bBattleDispatchNoSyncDeadlockTests.cs"));
            Assert(!Regex.IsMatch(eligCode, assignNegOnePattern) &&
                   !Regex.IsMatch(selfCode, assignNegOnePattern),
                "OwnBattleEligibility.cs and MR29b test suite must not introduce -1 sentinel assignments.");
            Assert(lateCode.Contains("Patch_AIController_SynchronizeData", StringComparison.Ordinal),
                "SnapshotSyncHook.LateUpdate.cs must keep Patch_AIController_SynchronizeData.");

            string diagCode = StripComments(ReadRepo(root, "src/HumankindLLMBridge/SandboxOrderDiagnostics.MilitaryAndBattle.cs"));
            Assert(!diagCode.Contains("LocalEmpire", StringComparison.Ordinal) &&
                   !diagCode.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !diagCode.Contains("DefinitionInspector", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.MilitaryAndBattle.cs must keep zero LocalEmpire/EffectMapper/DefinitionInspector tokens.");
        });
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

    private static string SliceMethod(string source, string startToken, string endToken)
    {
        int start = source.IndexOf(startToken, StringComparison.Ordinal);
        Assert(start >= 0, "Start token not found: " + startToken);
        int end = source.IndexOf(endToken, start + startToken.Length, StringComparison.Ordinal);
        Assert(end > start, "End token not found after " + startToken + ": " + endToken);
        return source.Substring(start, end - start);
    }

    private static string StripComments(string source) =>
        Regex.Replace(source, @"//[^\r\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

    private static int CountBraces(string code)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}') depth--;
        }
        return depth;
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

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("MR29b assertion failed: " + message);
    }
}
