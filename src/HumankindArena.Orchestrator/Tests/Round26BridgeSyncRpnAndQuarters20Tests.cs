using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 26 Track 1 (Bridge Torn-Snapshot Sync Gating, SyncWork Epoch Cancellation,
/// 18 Off-Sync Native RPN/Scratch-Buffer Closures, Static EmblematicQuarterEffects &amp; Nuclear targetArgs[2])
/// deterministic offline unit test suite.
/// Covers A-P0-1, A-P1-1 (R25 NOTE-2), A-P0-2 (11 Group A + 7 Group B + Camp Influence Buyout companion check),
/// A-P1-2, A-P2-1, and strict C# 7.3 / line-cap / isolation invariants.
/// </summary>
public static class Round26BridgeSyncRpnAndQuarters20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
        }
        throw new DirectoryNotFoundException("Repository root not found.");
    }

    private static string StripComments(string text) => Regex.Replace(
        text,
        @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|(/\*[\s\S]*?\*/|//[^\r\n]*)",
        m => m.Groups[1].Success ? m.Groups[1].Value : string.Empty);

    private static string ReadCode(string root, params string[] relParts)
    {
        string path = Path.Combine(new[] { root }.Concat(relParts).ToArray());
        Assert(File.Exists(path), $"Expected file not found: {path}");
        return StripComments(File.ReadAllText(path));
    }

    private static bool EvaluateSnapshotsSyncedGate(bool hasGameSnap, int snapFrame, int liveFrame, int lastSyncFrame) =>
        hasGameSnap && (liveFrame < 0 || (snapFrame >= (liveFrame > 0 ? liveFrame - 1 : 0) && (lastSyncFrame < 0 || lastSyncFrame >= liveFrame)));

    public static void Run(Action<string, Action> run)
    {
        run("R26-1 (A-P0-1): Eliminate deterministic torn-snapshot capture via AISynchronizationController.SandboxFrameOfLastSynchronization", () =>
        {
            string root = FindRepoRoot();
            string lateUpdate = ReadCode(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.LateUpdate.cs");

            Assert(lateUpdate.Contains("AccessTools.TypeByName(\"Amplitude.Mercury.AI.AISynchronizationController\")", StringComparison.Ordinal) &&
                   lateUpdate.Contains("AccessTools.Field(AiSyncControllerTypeLate, \"SandboxFrameOfLastSynchronization\")", StringComparison.Ordinal) &&
                   lateUpdate.Contains("private static int? ReadLastAiSyncFrame()", StringComparison.Ordinal) &&
                   lateUpdate.Contains("internal static bool AreSnapshotsSyncedForLiveFrame(int gameSnapFrame, int? liveFrame, int? lastSyncFrame)", StringComparison.Ordinal) &&
                   lateUpdate.Contains("int expectedSnapFrame = liveFrame.Value > 0 ? liveFrame.Value - 1 : 0;", StringComparison.Ordinal),
                "A-P0-1: SnapshotSyncHook.LateUpdate.cs must bind AISynchronizationController.SandboxFrameOfLastSynchronization via AccessTools.Field and implement IL-accurate AreSnapshotsSyncedForLiveFrame (GameSnapshot.SandboxFrame = Sandbox.Frame - 1).");

            int dispatchIdx = lateUpdate.IndexOf("private static void RunLateUpdateSyncDispatch(", StringComparison.Ordinal);
            int prefixIdx = lateUpdate.IndexOf("private static void RunLateUpdateCallerHeldSyncWork(", StringComparison.Ordinal);
            Assert(dispatchIdx > 0 && prefixIdx > dispatchIdx, "RunLateUpdateSyncDispatch bounds not found.");
            string dispatchBody = lateUpdate.Substring(dispatchIdx, prefixIdx - dispatchIdx);

            Assert(dispatchBody.Contains("int? liveFrame = ReadLiveSandboxFrameInternal();", StringComparison.Ordinal) &&
                   dispatchBody.Contains("int? lastSyncFrame = ReadLastAiSyncFrame();", StringComparison.Ordinal) &&
                   dispatchBody.Contains("TryCompleteFullAiSync(aiController);", StringComparison.Ordinal) &&
                   dispatchBody.Contains("AreSnapshotsSyncedForLiveFrame(gameSnap.SandboxFrame, liveFrame, lastSyncFrame)", StringComparison.Ordinal) &&
                   dispatchBody.Contains("needCaptures = false;", StringComparison.Ordinal) &&
                   lateUpdate.Contains("_inOffSyncFallbackCapture", StringComparison.Ordinal),
                "A-P0-1: RunLateUpdateSyncDispatch must trigger native full AI sync (-1L) when lagging, gate needCaptures via AreSnapshotsSyncedForLiveFrame, and short-circuit TryExecuteOnSandboxSyncThread during off-sync fallback capture.");

            int gateIdx = dispatchBody.IndexOf("needCaptures = false;", StringComparison.Ordinal);
            int captureIdx = dispatchBody.IndexOf("CaptureAllInsideSafeBoundary(", StringComparison.Ordinal);
            int drainIdx = dispatchBody.LastIndexOf("DrainSyncWorkItemsOnSandboxThread(true);", StringComparison.Ordinal);
            Assert(gateIdx > 0 && captureIdx > gateIdx && drainIdx > captureIdx,
                "A-P0-1: Capture gate must precede CaptureAllInsideSafeBoundary and NEVER gate post-capture DrainSyncWorkItemsOnSandboxThread(true).");

            // Behavioral verification of IL-accurate torn-snapshot frame gate (GameSnapshot.Synchronize sets SandboxFrame = Sandbox.Frame - 1)
            Assert(!EvaluateSnapshotsSyncedGate(hasGameSnap: true, snapFrame: 99, liveFrame: 101, lastSyncFrame: 100),
                "Tick 1 torn state (snap=99, live=101, lastSync=100) must defer capture.");
            Assert(!EvaluateSnapshotsSyncedGate(hasGameSnap: true, snapFrame: 100, liveFrame: 101, lastSyncFrame: 100),
                "Lagging SandboxFrameOfLastSynchronization (lastSync=100 < live=101) must defer capture.");
            Assert(!EvaluateSnapshotsSyncedGate(hasGameSnap: true, snapFrame: 99, liveFrame: 101, lastSyncFrame: 101),
                "Lagging AISnapshots.Game.SandboxFrame (snap=99 < live-1=100) must defer capture.");
            Assert(EvaluateSnapshotsSyncedGate(hasGameSnap: true, snapFrame: 100, liveFrame: 101, lastSyncFrame: 101),
                "Tick 2 natively converged state (snap=100 == live-1, live=101, lastSync=101) must allow capture.");
            Assert(EvaluateSnapshotsSyncedGate(hasGameSnap: true, snapFrame: 0, liveFrame: 0, lastSyncFrame: 0),
                "Frame 0 converged state (snap=0, live=0, lastSync=0) must allow capture.");
            Assert(EvaluateSnapshotsSyncedGate(hasGameSnap: true, snapFrame: 100, liveFrame: 101, lastSyncFrame: -1),
                "Unreadable lastSyncFrame (-1) must fall back cleanly to snapFrame >= liveFrame - 1.");
            Assert(!EvaluateSnapshotsSyncedGate(hasGameSnap: true, snapFrame: 99, liveFrame: 101, lastSyncFrame: -1),
                "Unreadable lastSyncFrame (-1) must still defer when snapFrame < liveFrame - 1.");
            Assert(EvaluateSnapshotsSyncedGate(hasGameSnap: true, snapFrame: 50, liveFrame: -1, lastSyncFrame: -1),
                "Unreadable liveFrame (-1) must allow capture when gameSnap is present.");
            Assert(!EvaluateSnapshotsSyncedGate(hasGameSnap: false, snapFrame: 100, liveFrame: 101, lastSyncFrame: 101),
                "Null AISnapshots.Game must always defer capture.");
        });

        run("R26-2 (A-P1-1 / R25 NOTE-2): Epoch-guard DrainSyncWorkItemsOnSandboxThread across _shutdown and same-session save/load", () =>
        {
            string root = FindRepoRoot();
            string lateUpdate = ReadCode(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.LateUpdate.cs");

            Assert(lateUpdate.Contains("internal long Epoch;", StringComparison.Ordinal) &&
                   lateUpdate.Contains("private static long _syncWorkEpoch;", StringComparison.Ordinal) &&
                   lateUpdate.Contains("item.Epoch = Volatile.Read(ref _syncWorkEpoch);", StringComparison.Ordinal),
                "A-P1-1: SandboxSyncWorkItem must carry Epoch stamped from _syncWorkEpoch under SyncWorkGate on enqueue.");

            int abortIdx = lateUpdate.IndexOf("private static void AbortPendingSyncWork()", StringComparison.Ordinal);
            int readyIdx = lateUpdate.IndexOf("private static bool IsSandboxReadyForSyncDispatch(", StringComparison.Ordinal);
            Assert(abortIdx > 0 && readyIdx > abortIdx, "AbortPendingSyncWork bounds not found.");
            string abortBody = lateUpdate.Substring(abortIdx, readyIdx - abortIdx);

            int incIdx = abortBody.IndexOf("Interlocked.Increment(ref _syncWorkEpoch);", StringComparison.Ordinal);
            int emptyIdx = abortBody.IndexOf("if (_pendingSyncWork.Count == 0)", StringComparison.Ordinal);
            Assert(incIdx > 0 && emptyIdx > incIdx,
                "A-P1-1: AbortPendingSyncWork must increment _syncWorkEpoch BEFORE the _pendingSyncWork.Count == 0 early return so in-flight dequeued closures cannot survive save/load.");

            int drainIdx = lateUpdate.IndexOf("private static void DrainSyncWorkItemsOnSandboxThread(", StringComparison.Ordinal);
            int dispatchIdx = lateUpdate.IndexOf("private static void RunLateUpdateSyncDispatch(", StringComparison.Ordinal);
            Assert(drainIdx > 0 && dispatchIdx > drainIdx, "DrainSyncWorkItemsOnSandboxThread bounds not found.");
            string drainBody = lateUpdate.Substring(drainIdx, dispatchIdx - drainIdx);

            Assert(drainBody.Contains("_shutdown || !SandboxManager.IsStarted || item.Epoch != currentEpoch", StringComparison.Ordinal) &&
                   drainBody.Contains("_shutdown || !SandboxManager.IsStarted || item.Epoch != Volatile.Read(ref _syncWorkEpoch)", StringComparison.Ordinal) &&
                   drainBody.Contains("_shutdown || !SandboxManager.IsStarted || deferred.Epoch != requeueEpoch", StringComparison.Ordinal) &&
                   drainBody.Contains("CancelSyncWorkItem(", StringComparison.Ordinal),
                "A-P1-1: DrainSyncWorkItemsOnSandboxThread must cancel stale/shutdown items on dequeue, before execution, and before requeue instead of executing or re-enqueueing.");

            Assert(lateUpdate.Contains("SandboxSyncWorkItem.StateCancelled", StringComparison.Ordinal) &&
                   lateUpdate.Contains("item.Done?.TrySetResult(true);", StringComparison.Ordinal),
                "A-P1-1: CancelSyncWorkItem must transition StatePending -> StateCancelled via CAS and wake Done safely via TaskCompletionSource.TrySetResult.");
        });

        run("R26-3 (A-P0-2 Group A): All 11 hot Unity Main Thread / preview / diagnostics off-sync native RPN callers route through TryExecuteOnSandboxSyncThread", () =>
        {
            string root = FindRepoRoot();

            // 1. Extractors/OwnQueuePresentation.cs (OwnBuyoutButtonReady -> FillConstructionInfoFor)
            string ownQueue = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "OwnQueuePresentation.cs");
            int readyStart = ownQueue.IndexOf("internal static bool OwnBuyoutButtonReady(", StringComparison.Ordinal);
            int readyEnd = ownQueue.IndexOf("internal static bool SameQueueHeadProgress(", readyStart, StringComparison.Ordinal);
            Assert(readyStart > 0 && readyEnd > readyStart &&
                   ownQueue.Substring(readyStart, readyEnd - readyStart).Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                "A-P0-2 #1: OwnBuyoutButtonReady must execute FillConstructionInfoFor via TryExecuteOnSandboxSyncThread.");

            // 2. Extractors/NationalProjectFacts.cs (EvaluateNationalProjectExclusionRadiusL1 -> ExecuteRpnDefintion)
            string natFacts = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "NationalProjectFacts.cs");
            int evalRadStart = natFacts.IndexOf("internal static int? EvaluateNationalProjectExclusionRadiusL1(", StringComparison.Ordinal);
            int evalRadEnd = natFacts.IndexOf("private static void ReadNationalProjectDefinitions(", evalRadStart, StringComparison.Ordinal);
            Assert(evalRadStart > 0 && evalRadEnd > evalRadStart &&
                   natFacts.Substring(evalRadStart, evalRadEnd - evalRadStart).Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                "A-P0-2 #2: EvaluateNationalProjectExclusionRadiusL1 must route ExecuteRpnDefintion via TryExecuteOnSandboxSyncThread.");

            // 3. Orders/EmpireAndSocietyPreviews.DistrictFailures.cs (ComputeNationalProjectExclusionRadius)
            string distFail = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "EmpireAndSocietyPreviews.DistrictFailures.cs");
            int compRadStart = distFail.IndexOf("private static int? ComputeNationalProjectExclusionRadius(", StringComparison.Ordinal);
            int compRadEnd = distFail.IndexOf("private static DistrictPlacementFailureFlags StripUnrevealedDepositPoiFlags(", compRadStart, StringComparison.Ordinal);
            Assert(compRadStart > 0 && compRadEnd > compRadStart &&
                   distFail.Substring(compRadStart, compRadEnd - compRadStart).Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                "A-P0-2 #3: ComputeNationalProjectExclusionRadius must route ComputeEmpireWideConstructionRadius via TryExecuteOnSandboxSyncThread.");

            // 4. DefinitionInspector.Projects.cs (ReadNationalProjectRadius - both ProjectRadius and ExecuteRpnDefintion)
            string defProj = ReadCode(root, "src", "HumankindLLMBridge", "DefinitionInspector.Projects.cs");
            int readRadStart = defProj.IndexOf("private static int? ReadNationalProjectRadius(", StringComparison.Ordinal);
            int readRadEnd = defProj.IndexOf("private static NationalProjectFamilyDefinition FindNationalProjectFamily(", readRadStart, StringComparison.Ordinal);
            Assert(readRadStart > 0 && readRadEnd > readRadStart, "ReadNationalProjectRadius bounds not found.");
            string readRadBody = defProj.Substring(readRadStart, readRadEnd - readRadStart);
            Assert(Regex.Matches(readRadBody, @"SnapshotSyncHook\.TryExecuteOnSandboxSyncThread\(").Count >= 2,
                "A-P0-2 #4: ReadNationalProjectRadius must route both ProjectRadius.Invoke and ExecuteRpnDefintion via TryExecuteOnSandboxSyncThread.");

            // 5. Extractors/CongressFacts.cs (Start.Quote -> GetStartCivicVoteFailureFlags)
            string congress = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "CongressFacts.cs");
            int startClassIdx = congress.IndexOf("private static class Start", StringComparison.Ordinal);
            Assert(startClassIdx > 0 &&
                   congress.Substring(startClassIdx).Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                "A-P0-2 #5: CongressFacts.Start.Quote must route GetStartCivicVoteFailureFlags via TryExecuteOnSandboxSyncThread.");

            // 6. Orders/CityActionSites.cs (ActionSiteReader.Read -> EvaluateUpgradeAdminCenterVisualAffinityPlacement)
            string sites = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "CityActionSites.cs");
            int renovIdx = sites.IndexOf("ConstructibleActionTypes.UpgradeAdminCenterVisualAffinity", StringComparison.Ordinal);
            Assert(renovIdx > 0 &&
                   sites.Substring(renovIdx, Math.Min(450, sites.Length - renovIdx)).Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                "A-P0-2 #6: CityActionSites must route EvaluateUpgradeAdminCenterVisualAffinityPlacement via TryExecuteOnSandboxSyncThread.");

            // 7. SandboxOrderDiagnostics.cs (shared InvokeSync + Validate) & SandboxOrderDiagnostics.Field.cs (NativeVerdict) & SandboxAccess.cs (Farmer + Cultural)
            string diagRoot = ReadCode(root, "src", "HumankindLLMBridge", "SandboxOrderDiagnostics.cs");
            string diagField = ReadCode(root, "src", "HumankindLLMBridge", "SandboxOrderDiagnostics.Field.cs");
            string sandboxAccess = ReadCode(root, "src", "HumankindLLMBridge", "SandboxAccess.cs");
            Assert(diagRoot.Contains("internal static bool TryInvokeSync(", StringComparison.Ordinal) &&
                   diagRoot.Contains("internal static object InvokeSync(", StringComparison.Ordinal) &&
                   diagRoot.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   diagRoot.Contains("InvokeSync(method,department,new object[]{order})", StringComparison.Ordinal) &&
                   diagField.Contains("InvokeSync(predicate,owner,new object[]{order})", StringComparison.Ordinal),
                "A-P0-2 #7a: SandboxOrderDiagnostics must share TryInvokeSync/InvokeSync and route Validate & NativeVerdict through it.");

            int farmerIdx = sandboxAccess.IndexOf("TryGetFarmerStealPopDiagnostics(", StringComparison.Ordinal);
            int milIdx = sandboxAccess.IndexOf("TryGetMilitaristRaiseMilitiaDiagnostics(", StringComparison.Ordinal);
            int cultIdx = sandboxAccess.IndexOf("TryGetCulturalAffinityDiagnostics(", StringComparison.Ordinal);
            int expIdx = sandboxAccess.IndexOf("TryGetExpansionistAnnexDiagnostics(", StringComparison.Ordinal);
            Assert(farmerIdx > 0 && milIdx > farmerIdx &&
                   sandboxAccess.Substring(farmerIdx, milIdx - farmerIdx).Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   cultIdx > 0 && expIdx > cultIdx &&
                   sandboxAccess.Substring(cultIdx, expIdx - cultIdx).Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                "A-P0-2 #7b: SandboxAccess.TryGetFarmerStealPopDiagnostics and TryGetCulturalAffinityDiagnostics must execute via TryExecuteOnSandboxSyncThread.");

            // 8. SandboxOrderDiagnostics.Diplomacy.cs (GetDemilitarizeTerritoryActionInfos)
            string diagDiplo = ReadCode(root, "src", "HumankindLLMBridge", "SandboxOrderDiagnostics.Diplomacy.cs");
            Assert(diagDiplo.Contains("TryInvokeSync(global,null,args,out _)", StringComparison.Ordinal) &&
                   diagDiplo.Contains("InvokeSync(at,null,new object[]{me,site.TerritoryIndex})", StringComparison.Ordinal),
                "A-P0-2 #8: SandboxOrderDiagnostics.Diplomacy must route GetDemilitarizeTerritoryActionInfos via TryInvokeSync.");

            // 9. SandboxOrderDiagnostics.CityAndEconomy.cs & SocietyAndProgression.cs (GetCityModeFailureFlags)
            string diagCity = ReadCode(root, "src", "HumankindLLMBridge", "SandboxOrderDiagnostics.CityAndEconomy.cs");
            string diagSoc = ReadCode(root, "src", "HumankindLLMBridge", "SandboxOrderDiagnostics.SocietyAndProgression.cs");
            Assert(Regex.Matches(diagCity, @"InvokeSyncCityEcon\(MiGetCityModeFailureFlagsCityEcon\b").Count == 2 &&
                   diagSoc.Contains("InvokeSync(MiGetCityModeFailureFlagsSocProg,", StringComparison.Ordinal) &&
                   diagSoc.Contains("InvokeSync(method, agency, new[] { order })", StringComparison.Ordinal),
                "A-P0-2 #9: Both CityAndEconomy and SocietyAndProgression must route GetCityModeFailureFlags (and InvokeVerdictSocProg) through sync helpers.");

            // 10. SandboxOrderDiagnostics.DiplomacyExpanded.cs (5 mutators + InvokeValidateDiploExp)
            string diagDiploExp = ReadCode(root, "src", "HumankindLLMBridge", "SandboxOrderDiagnostics.DiplomacyExpanded.cs");
            Assert(diagDiploExp.Contains("InvokeSync(method, agency, new object[] { order })", StringComparison.Ordinal) &&
                   diagDiploExp.Contains("InvokeSync(MiCheckGrievanceSingleDiploExp,", StringComparison.Ordinal) &&
                   diagDiploExp.Contains("TryInvokeSync(MiCheckGrievanceBatchDiploExp, state, args, out _)", StringComparison.Ordinal) &&
                   diagDiploExp.Contains("TryInvokeSync(MiFillEnactMinorTreatyFailuresDiploExp, null, args, out _)", StringComparison.Ordinal) &&
                   diagDiploExp.Contains("TryInvokeSync(MiFillRentArmyFailuresDiploExp, null, args, out _)", StringComparison.Ordinal) &&
                   diagDiploExp.Contains("InvokeSync(MiGetStartCivicVoteFailureFlagsDiploExp,", StringComparison.Ordinal),
                "A-P0-2 #10: DiplomacyExpanded must route all 5 off-sync RPN/scratch calls and InvokeValidateDiploExp through InvokeSync/TryInvokeSync.");

            // 11. SandboxOrderDiagnostics.MilitaryAndBattle.cs (ValidateBattleCreation)
            string diagMil = ReadCode(root, "src", "HumankindLLMBridge", "SandboxOrderDiagnostics.MilitaryAndBattle.cs");
            Assert(diagMil.Contains("TryInvokeSync(MiGoToValidateBattleCreationMilBat, transport, args, out object createdObj)", StringComparison.Ordinal),
                "A-P0-2 #11: MilitaryAndBattle must route ValidateBattleCreation via shared TryInvokeSync.");
        });

        run("R26-4 (A-P0-2 Group B + B-P1-1 Companion): All 7 HTTP fallback off-sync guards, Civic/Minor SandboxCostCache & queued Camp Influence buyout parity", () =>
        {
            string root = FindRepoRoot();

            // 12. Extractors/MinorQuotes.cs (partial-guard bug closed: BOTH FillEnactMinorEmpireTreatyFailures and MinorActionPrice run strictly on Sandbox sync thread, with TryExecuteOnSandboxSyncThread for HTTP order callers)
            string minorQuotes = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "MinorQuotes.cs");
            int evalIdx = minorQuotes.IndexOf("private static bool EvalTreatyQuoteOnSyncThread(", StringComparison.Ordinal);
            int quoteIdx = minorQuotes.IndexOf("internal static bool TreatyQuote(object patron,object partner,MinorTreaty treaty,out string flags,out decimal? price,\n", StringComparison.Ordinal);
            if (quoteIdx < 0) quoteIdx = minorQuotes.IndexOf("internal static bool TreatyQuote(object patron,object partner,MinorTreaty treaty,out string flags,out decimal? price,\r\n", StringComparison.Ordinal);
            Assert(evalIdx > 0 && quoteIdx > evalIdx, "MinorQuotes.EvalTreatyQuoteOnSyncThread / TreatyQuote bounds not found.");
            string evalBody = minorQuotes.Substring(evalIdx, quoteIdx - evalIdx);
            string quoteBody = minorQuotes.Substring(quoteIdx);
            Assert(evalBody.Contains("MinorActionFailures.Invoke(", StringComparison.Ordinal) &&
                   evalBody.Contains("MinorActionPrice.Invoke(", StringComparison.Ordinal) &&
                   !quoteBody.Contains("MinorActionFailures.Invoke(", StringComparison.Ordinal) &&
                   !quoteBody.Contains("MinorActionPrice.Invoke(", StringComparison.Ordinal) &&
                   quoteBody.Contains("if (MetaEraL1Facts.IsOnSandboxSyncThreadSafe())", StringComparison.Ordinal) &&
                   quoteBody.Contains("SandboxCostCache.TryGetMinorTreatyCost(", StringComparison.Ordinal) &&
                   quoteBody.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                "A-P0-2 #12: MinorQuotes.TreatyQuote must invoke BOTH MinorActionFailures and MinorActionPrice solely via EvalTreatyQuoteOnSyncThread on the Sandbox sync thread (direct when on-sync, SandboxCostCache or TryExecuteOnSandboxSyncThread when off-sync).");

            // 13. Extractors/OwnQueuePresentation.cs (ReadQueuePresentation gated on IsOnSandboxSyncThread)
            string ownQueue = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "OwnQueuePresentation.cs");
            int readQStart = ownQueue.IndexOf("internal static void ReadQueuePresentation(", StringComparison.Ordinal);
            Assert(readQStart > 0, "ReadQueuePresentation not found.");
            string readQBody = ownQueue.Substring(readQStart);
            int readQGuard = readQBody.IndexOf("if (!SnapshotSyncHook.IsOnSandboxSyncThread)return;", StringComparison.Ordinal);
            int readQInvoke = readQBody.IndexOf("QueueBindings.FillOwnQueue.Invoke(", StringComparison.Ordinal);
            Assert(readQGuard > 0 && readQInvoke > readQGuard,
                "A-P0-2 #13: ReadQueuePresentation must gate FillConstructionInfoFor on SnapshotSyncHook.IsOnSandboxSyncThread.");

            // 14. Extractors/SocietyL1Facts.cs & SandboxCostCache.cs (TryReadCivicCostsAndAffordability gated + cached)
            string socL1 = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "SocietyL1Facts.cs");
            string costCache = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "SandboxCostCache.cs");
            int civicStart = socL1.IndexOf("TryReadCivicCostsAndAffordability(", StringComparison.Ordinal);
            int relStart = socL1.IndexOf("TryReadReligionCounts(", StringComparison.Ordinal);
            Assert(civicStart > 0 && relStart > civicStart, "TryReadCivicCostsAndAffordability bounds not found.");
            string civicBody = socL1.Substring(civicStart, relStart - civicStart);
            int civicGuard = civicBody.IndexOf("if (!SnapshotSyncHook.IsOnSandboxSyncThread)", StringComparison.Ordinal);
            int civicInvoke = civicBody.IndexOf("MiGetEnactCivicInfluenceCost.Invoke(", StringComparison.Ordinal);
            Assert(civicGuard > 0 && civicInvoke > civicGuard &&
                   civicBody.Contains("SandboxCostCache.TryGetCivicCosts(", StringComparison.Ordinal) &&
                   civicBody.Contains("SandboxCostCache.StoreCivicCosts(", StringComparison.Ordinal) &&
                   costCache.Contains("internal struct CivicCostEntry", StringComparison.Ordinal) &&
                   costCache.Contains("CivicCosts.Clear();", StringComparison.Ordinal),
                "A-P0-2 #14: SocietyL1Facts.TryReadCivicCostsAndAffordability must gate on SnapshotSyncHook.IsOnSandboxSyncThread and use SandboxCostCache.");

            // 15. Extractors/SettlementBuyoutFacts.cs (ReadNativePublicOrderGain gated on IsOnSandboxSyncThread)
            string buyoutFacts = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "SettlementBuyoutFacts.cs");
            int poGuard = buyoutFacts.IndexOf("!SnapshotSyncHook.IsOnSandboxSyncThread", StringComparison.Ordinal);
            int poInvoke = buyoutFacts.IndexOf("NativePublicOrderGain.Invoke(", StringComparison.Ordinal);
            Assert(poGuard > 0 && poInvoke > poGuard,
                "A-P0-2 #15: SettlementBuyoutFacts.ReadNativePublicOrderGain must gate on SnapshotSyncHook.IsOnSandboxSyncThread.");

            // 16. Extractors/ConsulateFacts.cs (Zones gated) + Orders/ConsulateOrders.cs (dispatches on-sync)
            string consulateFacts = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "ConsulateFacts.cs");
            string consulateOrders = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "ConsulateOrders.cs");
            int zonesStart = consulateFacts.IndexOf("internal static DemilitarizationState Zones(", StringComparison.Ordinal);
            Assert(zonesStart > 0, "ConsulateFacts.Zones not found.");
            string zonesBody = consulateFacts.Substring(zonesStart);
            int zonesGuard = zonesBody.IndexOf("!SnapshotSyncHook.IsOnSandboxSyncThread", StringComparison.Ordinal);
            int zonesInvoke = zonesBody.IndexOf("Cursor.Global.Invoke(", StringComparison.Ordinal);
            Assert(zonesGuard > 0 && zonesInvoke > zonesGuard &&
                   consulateOrders.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   consulateOrders.Contains("ConsulateFacts.Zones(current,actor)", StringComparison.Ordinal),
                "A-P0-2 #16: ConsulateFacts.Zones must gate on SnapshotSyncHook.IsOnSandboxSyncThread and ConsulateOrders must dispatch Zones via TryExecuteOnSandboxSyncThread.");

            // 17. Extractors/DiplomacyAndMinorL1Access.cs (GetDiplomaticActionLeverageGainWith & TryFillRentArmyFailures)
            string diploL1 = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyAndMinorL1Access.cs");
            int actPrevStart = diploL1.IndexOf("internal static void ReadActionPreview(", StringComparison.Ordinal);
            int actPrevEnd = diploL1.IndexOf("FiMajorRelations =", StringComparison.Ordinal);
            Assert(actPrevStart > 0 && actPrevEnd > actPrevStart, "ReadActionPreview bounds not found.");
            string actPrevBody = diploL1.Substring(actPrevStart, actPrevEnd - actPrevStart);
            int gainGuard = actPrevBody.IndexOf("SnapshotSyncHook.IsOnSandboxSyncThread", StringComparison.Ordinal);
            int gainInvoke = actPrevBody.IndexOf("ActionPreview.Gain.Invoke(", StringComparison.Ordinal);
            Assert(gainGuard > 0 && gainInvoke > gainGuard,
                "A-P0-2 #17a: ReadActionPreview must gate GetDiplomaticActionLeverageGainWith on SnapshotSyncHook.IsOnSandboxSyncThread.");

            int rentStart = diploL1.IndexOf("public static bool TryFillRentArmyFailures(", StringComparison.Ordinal);
            int rentEnd = diploL1.IndexOf("TryCanLaunchNuclearStrikeAgainst(", StringComparison.Ordinal);
            Assert(rentStart > 0 && rentEnd > rentStart, "TryFillRentArmyFailures bounds not found.");
            string rentBody = diploL1.Substring(rentStart, rentEnd - rentStart);
            int rentGuard = rentBody.IndexOf("!SnapshotSyncHook.IsOnSandboxSyncThread", StringComparison.Ordinal);
            int rentInvoke = rentBody.IndexOf("MiFillRentArmyFailures.Invoke(", StringComparison.Ordinal);
            Assert(rentGuard > 0 && rentInvoke > rentGuard,
                "A-P0-2 #17b: TryFillRentArmyFailures must gate on SnapshotSyncHook.IsOnSandboxSyncThread.");

            // 18. CivicChoiceNativeEffects.Extra.cs (SimulationEventEffect.Localize gated on IsOnSandboxSyncThread)
            string civicExtra = ReadCode(root, "src", "HumankindLLMBridge", "CivicChoiceNativeEffects.Extra.cs");
            int locStart = civicExtra.IndexOf("TryNativeLocalizeSimulationEventEffect(", StringComparison.Ordinal);
            int locEnd = civicExtra.IndexOf("private static void AddExtraLine(", StringComparison.Ordinal);
            Assert(locStart > 0 && locEnd > locStart, "TryNativeLocalizeSimulationEventEffect bounds not found.");
            string locBody = civicExtra.Substring(locStart, locEnd - locStart);
            int locGuard = locBody.IndexOf("!SnapshotSyncHook.IsOnSandboxSyncThread", StringComparison.Ordinal);
            int locInvoke = locBody.IndexOf("MiNativeSimEventEffectLocalize.Invoke(", StringComparison.Ordinal);
            Assert(locGuard > 0 && locInvoke > locGuard,
                "A-P0-2 #18: TryNativeLocalizeSimulationEventEffect must gate SimulationEventEffect.Localize on SnapshotSyncHook.IsOnSandboxSyncThread.");

            // Companion B-P1-1 check: Bridge OwnedCity / OwnBuyoutButtonReady / OwnBuyoutObserver / OwnQueueIndexMatches
            // must NOT reject owned Camp settlements for queued Influence buyouts.
            string engineAccess = ReadCode(root, "src", "HumankindLLMBridge", "SandboxOrderDiagnostics.EngineAccess.cs");
            int ownedCityStart = engineAccess.IndexOf("private static object OwnedCity(", StringComparison.Ordinal);
            int ownArmyStart = engineAccess.IndexOf("private static bool OwnArmy(", StringComparison.Ordinal);
            Assert(ownedCityStart > 0 && ownArmyStart > ownedCityStart, "OwnedCity bounds not found.");
            string ownedCityBody = engineAccess.Substring(ownedCityStart, ownArmyStart - ownedCityStart);
            Assert(!ownedCityBody.Contains("SettlementStatus", StringComparison.Ordinal) &&
                   !ownedCityBody.Contains("SettlementStatuses.City", StringComparison.Ordinal),
                "B-P1-1 Companion: OwnedCity must accept any owned Settlement (including Camp), not restrict to SettlementStatuses.City.");

            string buyoutObserver = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "OwnBuyoutObserver.cs");
            Assert(buyoutObserver.Contains("watch.City=OwnedCity(row.ViewerEmpireIndex.Value,row.SettlementGuid);", StringComparison.Ordinal) &&
                   !buyoutObserver.Contains("SettlementStatuses.City", StringComparison.Ordinal),
                "B-P1-1 Companion: OwnBuyoutObserver must accept owned Camp settlements for queued Influence buyouts.");

            Assert(BuyoutPaymentGuard.Matches("OrderBuyoutConstructionAt", "Influence", null, 120m, null),
                "B-P1-1 Companion: BuyoutPaymentGuard must accept queued Influence buyout payment receipts.");
            var campCmd = new GameActionCommandDto
            {
                ActionId = "camp-inf-1",
                ActionType = "buyout_construction",
                Parameters = new Dictionary<string, string>
                {
                    ["settlementGuid"] = "9001",
                    ["constructionIndex"] = "0",
                    ["constructionId"] = "44",
                    ["currency"] = "Influence"
                }
            };
            var campReceipt = new OwnBuyoutCompletionDto
            {
                ActionId = "camp-inf-1",
                OrderType = "OrderBuyoutConstructionAt",
                OrderCurrencyType = "Influence",
                HasBeenBuyWith = "Influence",
                InfluencePaidExact = 120m,
                SettlementGuid = 9001UL,
                ConstructionId = 44UL
            };
            Assert(BuyoutPaymentGuard.Bound(campCmd, campReceipt),
                "B-P1-1 Companion: BuyoutPaymentGuard.Bound must validate queued Influence buyout receipts cleanly.");
        });

        run("R26-5 (A-P1-2): MetaEraEconomyExtractor populates EmblematicQuarterEffects with static gameplay effects via NativeDescriptorEffectFormatter (not lore)", () =>
        {
            string root = FindRepoRoot();
            string metaEra = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraEconomyExtractor.cs");
            string formatter = ReadCode(root, "src", "HumankindLLMBridge", "NativeDescriptorEffectFormatter.cs");

            int qStart = metaEra.IndexOf("var quarters=faction.EmblematicExtensionDefinitions;", StringComparison.Ordinal);
            int uStart = metaEra.IndexOf("var units=faction.EmblematicUnitDefinitions;", StringComparison.Ordinal);
            Assert(qStart > 0 && uStart > qStart, "EmblematicExtensionDefinitions block not found in MetaEraEconomyExtractor.cs.");
            string qBlock = metaEra.Substring(qStart, uStart - qStart);

            Assert(!qBlock.Contains("option.EmblematicQuarterEffects.Add(card.StaticDescription)", StringComparison.Ordinal) &&
                   qBlock.Contains("option.EmblematicQuarters.Add(card);", StringComparison.Ordinal) &&
                   qBlock.Contains("NativeDescriptorEffectFormatter.PopulateEmblematicQuarterEffects(option.EmblematicQuarterEffects,quarter);", StringComparison.Ordinal),
                "A-P1-2: MetaEraEconomyExtractor must keep lore on card.StaticDescription and populate option.EmblematicQuarterEffects via NativeDescriptorEffectFormatter.PopulateEmblematicQuarterEffects.");

            Assert(formatter.Contains("EmblematicQuarterCache", StringComparison.Ordinal) &&
                   formatter.Contains("PopulateEmblematicQuarterEffects(List<string> target, ExtensionDistrictDefinition quarter)", StringComparison.Ordinal) &&
                   formatter.Contains("GetOrResolveEmblematicQuarterEffects(ExtensionDistrictDefinition quarter)", StringComparison.Ordinal) &&
                   formatter.Contains("quarter.AllDescriptors", StringComparison.Ordinal) &&
                   formatter.Contains("quarter.OwnDescriptorReferences", StringComparison.Ordinal) &&
                   formatter.Contains("quarter.ExploitationRuleDefinition", StringComparison.Ordinal) &&
                   formatter.Contains("CivicChoiceNativeEffects.AddUnique(target, lines[i]);", StringComparison.Ordinal) &&
                   !Regex.IsMatch(formatter, @"\bEffectMapper\b"),
                "A-P1-2: NativeDescriptorEffectFormatter must resolve static ExtensionDistrictDefinition descriptor/exploitation/ability/placement gameplay effects using pure static DB lookups and zero EffectMapper.");

            // Verify Reset() and EnsureCacheScopeLocked() both clear EmblematicQuarterCache
            Assert(Regex.Matches(formatter, @"EmblematicQuarterCache\.Clear\(\);").Count >= 2,
                "A-P1-2: EmblematicQuarterCache must be cleared in both Reset() and EnsureCacheScopeLocked().");
        });

        run("R26-6 (A-P2-1): CombatAndAirPreviews.Nuclear passes targetArgs[2] directly to TryEvaluateNuclearDistrictFlags with DistrictMap[tile] fallback", () =>
        {
            string root = FindRepoRoot();
            string nukeCode = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.Nuclear.cs");

            Assert(nukeCode.Contains("TryEvaluateNuclearDistrictFlags(object simSq, ulong districtGuid, out SquadronActionFailureFlags flags)", StringComparison.Ordinal) &&
                   nukeCode.Contains("TryEvaluateNuclearDistrictFlags(object simSq, int tile, out SquadronActionFailureFlags flags)", StringComparison.Ordinal) &&
                   nukeCode.Contains("targetArgs[2] is SimulationEntityGUID g ? (ulong)g : 0UL", StringComparison.Ordinal) &&
                   nukeCode.Contains("TryEvaluateNuclearDistrictFlags(simSq, targetGuid, out parsedTargetFlags)", StringComparison.Ordinal) &&
                   nukeCode.Contains("TryEvaluateNuclearDistrictFlags(simSq, tile, out parsedTargetFlags)", StringComparison.Ordinal),
                "A-P2-1: CombatAndAirPreviews.Nuclear must pass targetArgs[2] (SimulationEntityGUID) directly to TryEvaluateNuclearDistrictFlags and keep DistrictMap[tile] only as invalid/0 fallback.");

            // Direct GUID call must precede DistrictMap[tile] fallback and targetGuid must never be exported to DTO
            int directIdx = nukeCode.IndexOf("TryEvaluateNuclearDistrictFlags(simSq, targetGuid, out parsedTargetFlags)", StringComparison.Ordinal);
            int fallbackIdx = nukeCode.IndexOf("TryEvaluateNuclearDistrictFlags(simSq, tile, out parsedTargetFlags)", StringComparison.Ordinal);
            Assert(directIdx > 0 && fallbackIdx > directIdx,
                "A-P2-1: Direct targetArgs[2] GUID resolution must be attempted before DistrictMap[tile] fallback.");

            int dtoIdx = nukeCode.IndexOf("new NuclearReadinessPreviewDto", StringComparison.Ordinal);
            Assert(dtoIdx > 0 && !nukeCode.Substring(dtoIdx).Contains("targetGuid", StringComparison.Ordinal),
                "A-P2-1: Foreign targetGuid from targetArgs[2] must never be exported onto NuclearReadinessPreviewDto.");
        });

        run("R26-7 (Hygiene): Strict C# 7.3, line caps, zero LocalEmpire / EffectMapper / sk- secrets across all R26 Track 1 files", () =>
        {
            string root = FindRepoRoot();
            var checkedFiles = new (string Rel, int Cap, bool StrictCs73)[]
            {
                ("src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs", 960, true),
                ("src/HumankindLLMBridge/Extractors/OwnQueuePresentation.cs", 960, true),
                ("src/HumankindLLMBridge/Extractors/NationalProjectFacts.cs", 960, true),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.DistrictFailures.cs", 960, true),
                ("src/HumankindLLMBridge/DefinitionInspector.Projects.cs", 960, true),
                ("src/HumankindLLMBridge/Extractors/CongressFacts.cs", 960, true),
                ("src/HumankindLLMBridge/Orders/CityActionSites.cs", 960, true),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.cs", 960, true),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.Field.cs", 960, true),
                ("src/HumankindLLMBridge/SandboxAccess.cs", 960, true),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.Diplomacy.cs", 960, false),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.CityAndEconomy.cs", 960, true),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.SocietyAndProgression.cs", 960, true),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.DiplomacyExpanded.cs", 960, true),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.MilitaryAndBattle.cs", 950, true),
                ("src/HumankindLLMBridge/Extractors/SandboxCostCache.cs", 960, true),
                ("src/HumankindLLMBridge/Extractors/MinorQuotes.cs", 960, true),
                ("src/HumankindLLMBridge/Extractors/SocietyL1Facts.cs", 960, true),
                ("src/HumankindLLMBridge/Extractors/SettlementBuyoutFacts.cs", 960, true),
                ("src/HumankindLLMBridge/Extractors/ConsulateFacts.cs", 960, true),
                ("src/HumankindLLMBridge/Orders/ConsulateOrders.cs", 960, true),
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorL1Access.cs", 955, false),
                ("src/HumankindLLMBridge/CivicChoiceNativeEffects.Extra.cs", 960, true),
                ("src/HumankindLLMBridge/NativeDescriptorEffectFormatter.cs", 960, true),
                ("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs", 960, true),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Nuclear.cs", 960, true),
                ("src/HumankindLLMBridge/ManualBattleWait.cs", 960, true),
                ("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs", 960, true),
                ("src/HumankindLLMBridge/Orders/CongressOrders.cs", 960, true),
                ("src/HumankindLLMBridge/Orders/DepositOrders.cs", 960, true),
                ("src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs", 960, true),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs", 960, true),
                ("src/HumankindLLMBridge/Orders/GrievanceBatchOrders.cs", 960, false)
            };

            string testSelfPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "Round26BridgeSyncRpnAndQuarters20Tests.cs");
            Assert(File.Exists(testSelfPath), "R26 test file missing.");
            string testSelfRaw = File.ReadAllText(testSelfPath);
            int testSelfLines = testSelfRaw.Split('\n').Length;
            Assert(testSelfLines <= 980, $"Round26BridgeSyncRpnAndQuarters20Tests.cs has {testSelfLines} lines (cap 980).");
            Assert(!Regex.IsMatch(testSelfRaw, @"sk-[A-Za-z0-9]{10,}"), "Round26BridgeSyncRpnAndQuarters20Tests.cs must not contain synthetic sk- secrets.");

            foreach (var (rel, cap, strictCs73) in checkedFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"R26 file missing: {rel}");
                string raw = File.ReadAllText(full);
                int lineCount = raw.Split('\n').Length;
                Assert(lineCount <= cap, $"{rel} has {lineCount} lines (cap {cap}).");

                string code = StripComments(raw);
                Assert(!Regex.IsMatch(code, @"\bLocalEmpire\b"), $"{rel} must not reference LocalEmpire.");
                Assert(!Regex.IsMatch(code, @"\bEffectMapper\b"), $"{rel} must not reference EffectMapper.");
                Assert(!Regex.IsMatch(raw, @"sk-[A-Za-z0-9]{10,}"), $"{rel} must not contain synthetic sk- secrets.");

                if (strictCs73)
                {
                    Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                           !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[^\s;{]+\s*;") &&
                           !Regex.IsMatch(code, @"\bnew\s*\(\s*\)") &&
                           !Regex.IsMatch(code, @"\[\s*\^\d+\s*\]") &&
                           !Regex.IsMatch(code, @"\bswitch\s*\{"),
                        $"Bridge file {rel} must obey strict C# 7.3 syntax.");
                }
            }
        });

        run("R26-8 (Cross-Review BLOCKER-1 + NOTE-1): Zero apiMutex -> TryExecuteOnSandboxSyncThread AB-BA deadlock nesting across all 12 Bridge sites", () =>
        {
            string root = FindRepoRoot();

            string settleOrders = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "SettlementAndEconomyOrders.cs");
            int ownQIdx = settleOrders.IndexOf("private static bool OwnQueueIndexMatches(", StringComparison.Ordinal);
            int insideIdx = settleOrders.IndexOf("private static readonly Type LiberateSettlementSimType", ownQIdx, StringComparison.Ordinal);
            Assert(ownQIdx > 0 && insideIdx > ownQIdx, "OwnQueueIndexMatches bounds not found.");
            string ownQBody = settleOrders.Substring(ownQIdx, insideIdx - ownQIdx);
            Assert(ownQBody.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   !ownQBody.Contains("CityRead.Locked(", StringComparison.Ordinal),
                "OwnQueueIndexMatches must execute via TryExecuteOnSandboxSyncThread (not CityRead.Locked).");

            int attachIdx = settleOrders.IndexOf("case \"attach_territory_to_city\":", StringComparison.Ordinal);
            int detachIdx = settleOrders.IndexOf("case \"detach_territory_from_city\":", attachIdx, StringComparison.Ordinal);
            int ewcIdx = settleOrders.IndexOf("case \"start_empire_wide_construction\":", detachIdx, StringComparison.Ordinal);
            Assert(attachIdx > 0 && detachIdx > attachIdx && ewcIdx > detachIdx, "attach/detach bounds not found.");
            string attachBody = settleOrders.Substring(attachIdx, detachIdx - attachIdx);
            string detachBody = settleOrders.Substring(detachIdx, ewcIdx - detachIdx);
            Assert(!attachBody.Contains("CityRead.Locked(", StringComparison.Ordinal) &&
                   attachBody.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   !detachBody.Contains("CityRead.Locked(", StringComparison.Ordinal) &&
                   detachBody.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                "attach_territory_to_city and detach_territory_from_city must execute via TryExecuteOnSandboxSyncThread (zero apiMutex nesting).");

            string consulateOrders = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "ConsulateOrders.cs");
            Assert(!consulateOrders.Contains("CityRead.Locked(", StringComparison.Ordinal) &&
                   consulateOrders.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                "ConsulateOrders.Live must execute via TryExecuteOnSandboxSyncThread (zero CityRead.Locked nesting).");

            string congressOrders = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "CongressOrders.cs");
            Assert(!congressOrders.Contains("SocietyCurrent(", StringComparison.Ordinal) &&
                   congressOrders.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                "CongressOrders.Current must execute via TryExecuteOnSandboxSyncThread (zero SocietyCurrent nesting).");

            string defProj = ReadCode(root, "src", "HumankindLLMBridge", "DefinitionInspector.Projects.cs");
            int projRadStart = defProj.IndexOf("private static int? ReadNationalProjectRadius(", StringComparison.Ordinal);
            int projFamStart = defProj.IndexOf("private static NationalProjectFamilyDefinition FindNationalProjectFamily(", projRadStart, StringComparison.Ordinal);
            Assert(projRadStart > 0 && projFamStart > projRadStart, "ReadNationalProjectRadius bounds not found.");
            string projRadBody = defProj.Substring(projRadStart, projFamStart - projRadStart);
            Assert(!projRadBody.Contains("CityRead.Locked(", StringComparison.Ordinal) &&
                   projRadBody.Contains("bool valid=SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                "DefinitionInspector.Projects.ReadNationalProjectRadius must execute via TryExecuteOnSandboxSyncThread (zero CityRead.Locked nesting).");

            string citySites = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "CityActionSites.cs");
            int prevSitesIdx = citySites.IndexOf("internal static CityActionSitesAnswer PreviewCityActionSites(", StringComparison.Ordinal);
            Assert(prevSitesIdx > 0, "PreviewCityActionSites not found.");
            string prevSitesBody = citySites.Substring(prevSitesIdx);
            Assert(!prevSitesBody.Contains("TryMainThreadLocked(", StringComparison.Ordinal) &&
                   prevSitesBody.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                "PreviewCityActionSites must execute ActionSiteReader.Read via TryExecuteOnSandboxSyncThread (zero TryMainThreadLocked nesting).");

            string empExt = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "EmpireAndSocietyPreviews.Extended.cs");
            int natRadIdx = empExt.IndexOf("int? natRadius = ComputeNationalProjectExclusionRadius(natDef, viewer);", StringComparison.Ordinal);
            int distProjIdx = empExt.IndexOf("bool projected = PreviewLockRetry.TryMainThreadLocked(", StringComparison.Ordinal);
            Assert(natRadIdx > 0 && distProjIdx > natRadIdx,
                "EmpireAndSocietyPreviews.Extended must compute natRadius BEFORE PreviewLockRetry.TryMainThreadLocked.");

            string depOrders = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "DepositOrders.cs");
            int invStart = depOrders.IndexOf("private static GameActionResultDto InvestInDeposit(", StringComparison.Ordinal);
            int buyAvailStart = depOrders.IndexOf("private static GameActionResultDto BuyAvailableConstruction(", invStart, StringComparison.Ordinal);
            Assert(invStart > 0 && buyAvailStart > invStart, "InvestInDeposit bounds not found.");
            string invBody = depOrders.Substring(invStart, buyAvailStart - invStart);
            Assert(!invBody.Contains("CityRead.Locked(", StringComparison.Ordinal) &&
                   invBody.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                "DepositOrders.InvestInDeposit must execute via TryExecuteOnSandboxSyncThread (zero CityRead.Locked nesting).");

            string battlePrev = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "BattlePreviewOrders.cs");
            int projCallIdx = battlePrev.IndexOf("bool projOk = SnapshotSyncHook.TryExecuteOnSandboxSyncThread(Project, out projected);", StringComparison.Ordinal);
            Assert(projCallIdx > 0,
                "BattlePreviewOrders must run Project() via TryExecuteOnSandboxSyncThread (zero TryMainThreadLocked -> OwnBattleEligibility nesting).");

            string grievOrders = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "GrievanceBatchOrders.cs");
            Assert(!grievOrders.Contains("SocietyCurrent(", StringComparison.Ordinal) &&
                   grievOrders.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                "GrievanceBatchOrders.Current must execute via TryExecuteOnSandboxSyncThread.");

            string diploExp = ReadCode(root, "src", "HumankindLLMBridge", "SandboxOrderDiagnostics.DiplomacyExpanded.cs");
            int civicVoteIdx = diploExp.IndexOf("private static void ReadStartCivicVoteOrderDiploExp(", StringComparison.Ordinal);
            int allowedIntlIdx = diploExp.IndexOf("private static bool IsAllowedHumanInternationalActionDiploExp(", civicVoteIdx, StringComparison.Ordinal);
            Assert(civicVoteIdx > 0 && allowedIntlIdx > civicVoteIdx, "ReadStartCivicVoteOrderDiploExp bounds not found.");
            string civicVoteBody = diploExp.Substring(civicVoteIdx, allowedIntlIdx - civicVoteIdx);
            Assert(!civicVoteBody.Contains("CityRead.Locked(", StringComparison.Ordinal) &&
                   civicVoteBody.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.DiplomacyExpanded.ReadStartCivicVoteOrderDiploExp must execute via TryExecuteOnSandboxSyncThread.");

            string manualWait = ReadCode(root, "src", "HumankindLLMBridge", "ManualBattleWait.cs");
            Assert(manualWait.Contains("private static readonly object JournalsLock = new object();", StringComparison.Ordinal) &&
                   manualWait.Contains("lock (JournalsLock)", StringComparison.Ordinal),
                "ManualBattleWait.Journals ConditionalWeakTable must be serialized under JournalsLock to prevent Mono concurrent InvalidCastException.");
        });
    }
}
