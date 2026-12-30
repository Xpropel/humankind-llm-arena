using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mono.Cecil;

/// <summary>
/// Exports a read-only 5-column evidence ledger and F11 diversity metrics from one or more sealed run directories.
/// Keeps frozen denominators (Fixed2795, Candidate2444) strictly separated from SameVersionLiveObserved.
/// Never emits secrets, raw prompts, reasoning text, or operator-private payloads.
/// </summary>
public static partial class FiveColumnEvidenceExporter
{
    public const string SchemaId = "PlayerDataAudit-FiveColumnEvidence-v1";
    public const int ExpectedBaselineAllOriginal = 3011;
    public const int ExpectedFixed2795 = 2795;
    public const int ExpectedRestricted193 = 193;
    public const int ExpectedInactiveDlc158 = 158;
    public const int ExpectedCandidate2444 = 2444;

    private const string RootContractType = "HumankindArena.Contracts.EmpireCompleteHumanView";
    private const string GenesisHash = "0000000000000000000000000000000000000000000000000000000000000000";
    private const long MaxCompressedViewBytes = 128L * 1024 * 1024;
    private const long MaxDecompressedViewBytes = 256L * 1024 * 1024;
    private const long MaxRequestJsonBytes = 64L * 1024 * 1024;
    private const int MinUniquePromptFieldLen = 6;
    private const int MaxUniquePromptFieldLen = 96;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly UTF8Encoding Utf8StrictNoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly JsonSerializerOptions WriteOpts = new() { WriteIndented = true };

    private static readonly HashSet<string> Systems13 = new(CoverageGatePort.Systems, StringComparer.Ordinal);
    private static readonly HashSet<string> ReceiptLinkedModels = new(StringComparer.Ordinal)
    {
        "OwnBuyoutCompletionDto", "OwnDisbandReceiptDto", "OwnLicenseChangeDto",
        "BattleCellRequest", "ObservedDeploymentEnd", "ObservedBattleDeath",
        "ObservedBattleImpact", "ObservedAirMission"
    };

    public static int Run(IReadOnlyList<string> runDirs, string? outJsonPath)
    {
        if (runDirs == null || runDirs.Count == 0)
        {
            Console.Error.WriteLine("FiveColumnEvidenceExporter: supply at least one sealed run directory.");
            return 2;
        }
        try
        {
            var report = BuildReport(runDirs, repoRoot: null);
            string json = SerializePureLf(report);
            if (!string.IsNullOrWhiteSpace(outJsonPath))
            {
                string fullOut = Path.GetFullPath(outJsonPath);
                string? parent = Path.GetDirectoryName(fullOut);
                if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                    Directory.CreateDirectory(parent);
                WriteFileAtomicLf(fullOut, json);
            }
            else
            {
                Console.Out.Write(json);
            }
            return 0;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or
                                   InvalidDataException or JsonException or FormatException or OverflowException or
                                   DecoderFallbackException)
        {
            Console.Error.WriteLine("FiveColumnEvidenceExporter failed: " + ex.Message);
            return 2;
        }
    }

    public static FiveColumnLedgerReport BuildReport(IReadOnlyList<string> runDirs, string? repoRoot = null)
    {
        if (runDirs == null || runDirs.Count == 0)
            throw new ArgumentException("At least one run directory is required.", nameof(runDirs));

        var resolvedDirs = new List<string>(runDirs.Count);
        var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string rawDir in runDirs)
        {
            if (string.IsNullOrWhiteSpace(rawDir))
                throw new ArgumentException("Run directory path must not be empty.", nameof(runDirs));
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rawDir));
            if (!Directory.Exists(full))
                throw new DirectoryNotFoundException("Run directory does not exist: " + full);
            if (ReceiptJson.IsLink(full))
                throw new InvalidDataException("Reparse-point run directory rejected: " + full);
            if (seenDirs.Add(full))
                resolvedDirs.Add(full);
        }

        string? resolvedRepo = ResolveRepoRoot(repoRoot, resolvedDirs);
        string expectedRelease = ResolveExpectedRelease(resolvedRepo);
        var warnings = new List<string>();
        var baselineState = LoadDenominators(resolvedRepo, warnings);
        var col1State = ScanCol1AndSchema(resolvedRepo, warnings);

        var runEntries = new List<RunParsedState>(resolvedDirs.Count);
        foreach (string dir in resolvedDirs.OrderBy(d => d, StringComparer.Ordinal))
            runEntries.Add(ParseRunHeader(dir, expectedRelease, warnings));

        if (runEntries.Select(x=>x.RunKey).Distinct(StringComparer.Ordinal).Count()!=runEntries.Count)
            throw new InvalidDataException("Duplicate run ID across directories.");
        var localBuild = TryReadLocalBuildKey(resolvedRepo);
        var cohorts = DetermineSameVersionCohort(runEntries, expectedRelease, localBuild, warnings, out string targetVersionKey, out bool mixedCohorts, out bool cohortAmbiguous);

        var decisionKey=ResolveDecisionKey(runEntries.Where(x=>cohorts.Contains(x.RunKey)),warnings);
        var fieldAcc = BuildFieldAccumulators(baselineState, col1State);
        var toolAcc = new Dictionary<string, ToolAccumulator>(StringComparer.Ordinal);
        var orderAcc = new Dictionary<string, OrderAccumulator>(StringComparer.Ordinal);
        var promptUniqueFieldToKey = BuildUniquePromptFieldIndex(baselineState);
        var seenFrames = new HashSet<string>(StringComparer.Ordinal);
        var runSummaries = new List<RunScanSummary>(runEntries.Count);

        var eraCalls = new long[7];
        var eraSeatTurns = Enumerable.Range(0, 7).Select(_ => new HashSet<(string Run, int Seat, int Turn)>()).ToArray();
        var eraRuns = Enumerable.Range(0, 7).Select(_ => new HashSet<string>(StringComparer.Ordinal)).ToArray();
        var allSeatTurns = new HashSet<(string Run, int Seat, int Turn)>();
        var outOfRangeEraSeatTurns = new HashSet<(string Run, int Seat, int Turn)>();
        long outOfRangeEraCalls = 0;

        var allGameIds = new SortedSet<string>(StringComparer.Ordinal);
        var allLoadIds = new SortedSet<string>(StringComparer.Ordinal);
        var callGameIds = new SortedSet<string>(StringComparer.Ordinal);
        var callLoadIds = new SortedSet<string>(StringComparer.Ordinal);
        var allFingerprints = new SortedSet<string>(StringComparer.Ordinal);
        var patternMap = new Dictionary<string, PatternAccumulator>(StringComparer.Ordinal);
        var seatModelMap = new Dictionary<(string Model, int Seat), SeatModelAccumulator>();
        var startTurns = new SortedDictionary<int, int>();
        var modes = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var cohortMap = new Dictionary<string, CohortAccumulator>(StringComparer.Ordinal);

        int sameVersionRunCount = 0;
        long sameVersionFramesScanned = 0;
        int sameVersionDistinctFrames = 0;
        int crossCohortRunCount = 0;
        var crossCohortRunIds = new List<string>();
        long toolResultMessagesDeliveredSameVer = 0;
        long unjoinedToolCallIdsSameVer = 0;
        long missingToolCallIdsSameVer = 0;
        long orderRowsMismatchesSameVer = 0;
        long alignedAppliedOrdersSameVer = 0;
        long pendingOrdersSameVer = 0;
        long rejectedOrdersSameVer = 0;
        long turnControlOrdersSameVer = 0;
        long metaOrdersSameVer = 0;
        long wireRequestsScannedSameVer = 0;
        long promptSectionsObservedRuns = 0;

        foreach (var entry in runEntries)
        {
            bool inSameVer = cohorts.Contains(entry.RunKey);
            if (!cohortMap.TryGetValue(entry.VersionKey, out var cohortAcc))
                cohortMap[entry.VersionKey] = cohortAcc = new CohortAccumulator(entry.VersionKey, entry.PluginVersion, inSameVer);
            cohortAcc.RunCount++;
            cohortAcc.RunIds.Add(entry.RunKey);

            if (!string.IsNullOrWhiteSpace(entry.GameId)) allGameIds.Add(entry.GameId);
            if (!string.IsNullOrWhiteSpace(entry.LoadId)) allLoadIds.Add(entry.LoadId);
            if (!string.IsNullOrWhiteSpace(entry.ScenarioFingerprint)) allFingerprints.Add(entry.ScenarioFingerprint);
            if (entry.StartTurn.HasValue)
                startTurns[entry.StartTurn.Value] = startTurns.TryGetValue(entry.StartTurn.Value, out int stc) ? stc + 1 : 1;
            modes[entry.ModeLabel] = modes.TryGetValue(entry.ModeLabel, out int mc) ? mc + 1 : 1;

            if (inSameVer) sameVersionRunCount++;
            else { crossCohortRunCount++; crossCohortRunIds.Add(entry.RunKey); }

            var summary = new RunScanSummary
            {
                RunId = entry.RunKey,
                PluginVersion = entry.PluginVersion,
                VersionKey = entry.VersionKey,
                DecisionVersionKey = entry.DecisionVersionKey,
                IncludedInModelEvidence = inSameVer && decisionKey.Length>0 && entry.DecisionVersionKey==decisionKey,
                IncludedInSameVersionLiveObserved = inSameVer,
                GameId = entry.GameId,
                LoadId = entry.LoadId,
                Status = entry.Status,
                Mode = entry.ModeLabel,
                ConfirmedGameEnd = entry.ConfirmedGameEnd,
                StartTurn = entry.StartTurn,
                LastTurn = entry.LastTurn,
                NumberOfMajorEmpires = entry.NumberOfMajorEmpires
            };

            // 1) Scan turns/ human_view.json.gz for Col2
            ScanHumanViews(entry, inSameVer, col1State, fieldAcc, seenFrames, cohortAcc, summary, warnings);
            if (inSameVer)
            {
                sameVersionFramesScanned += summary.HumanViewsScanned;
                sameVersionDistinctFrames += summary.HumanViewsAccepted;
            }

            // View coverage uses the acquisition build. Model exposures and receipts also
            // require matching renderer, host, instructions, catalog and decision settings.
            inSameVer=summary.IncludedInModelEvidence;
            // 2) Scan llm_calls.jsonl for F11 + Col3/Col4 metadata
            var seatModelsInRun = new Dictionary<int, SortedSet<string>>();
            var callSeqToMeta = new Dictionary<long, (int Turn, int Seat)>();
            var promptSectionsSeen = new HashSet<string>(StringComparer.Ordinal);
            ScanLlmCalls(entry, inSameVer, toolAcc, seatModelsInRun, callSeqToMeta, promptSectionsSeen,
                eraCalls, eraSeatTurns, eraRuns, allSeatTurns, outOfRangeEraSeatTurns, ref outOfRangeEraCalls,
                summary, warnings);
            if (summary.LlmCalls > 0)
            {
                if (!string.IsNullOrWhiteSpace(entry.GameId)) callGameIds.Add(entry.GameId);
                if (!string.IsNullOrWhiteSpace(entry.LoadId)) callLoadIds.Add(entry.LoadId);
                if (inSameVer && promptSectionsSeen.Count > 0) promptSectionsObservedRuns++;
            }

            foreach (var sm in seatModelsInRun)
            {
                foreach (string modelName in sm.Value)
                {
                    var key = (modelName, sm.Key);
                    if (!seatModelMap.TryGetValue(key, out var sma))
                        seatModelMap[key] = sma = new SeatModelAccumulator(modelName, sm.Key);
                    sma.RunKeys.Add(entry.RunKey);
                }
            }
            foreach (var kv in summary.PerSeatModelCalls)
            {
                var key = (kv.Model, kv.Seat);
                if (!seatModelMap.TryGetValue(key, out var sma))
                    seatModelMap[key] = sma = new SeatModelAccumulator(kv.Model, kv.Seat);
                sma.Calls += kv.Calls;
                sma.Succeeded += kv.Succeeded;
                sma.TotalTokens += kv.TotalTokens;
            }

            var (compactPattern, fullPattern) = BuildSeatModelPattern(entry.NumberOfMajorEmpires, seatModelsInRun);
            summary.SeatModelPattern = compactPattern;
            summary.FullSeatModelPattern = fullPattern;
            if (!patternMap.TryGetValue(compactPattern, out var patAcc))
                patternMap[compactPattern] = patAcc = new PatternAccumulator(compactPattern);
            patAcc.Runs++;
            patAcc.RunIds.Add(entry.RunKey);
            if (!string.IsNullOrWhiteSpace(entry.GameId)) patAcc.GameIds.Add(entry.GameId);
            if (!string.IsNullOrWhiteSpace(entry.LoadId)) patAcc.LoadIds.Add(entry.LoadId);
            patAcc.Calls += summary.LlmCalls;
            patAcc.SeatTurns += summary.DistinctSeatTurns;
            patAcc.FullPatterns[fullPattern] = patAcc.FullPatterns.TryGetValue(fullPattern, out int fpc) ? fpc + 1 : 1;

            // 3) Scan tool_calls.jsonl for Col4 invocation & join index for Col3/Col5
            var toolIndex = ScanToolCalls(entry, inSameVer, callSeqToMeta, toolAcc, summary, warnings);

            // 4) Scan turns/ call_*_request.json for wire-verified Col3 & Col4
            ScanWireRequests(entry, inSameVer, promptUniqueFieldToKey, fieldAcc, toolAcc, toolIndex, summary, warnings);
            if (inSameVer)
            {
                toolResultMessagesDeliveredSameVer += summary.ToolResultMessagesDelivered;
                wireRequestsScannedSameVer += summary.WireRequestFilesVerified;
            }

            // 5) Scan action_audit.jsonl for Col5 + hash chain verification
            ScanActionAudit(entry, inSameVer, toolIndex, toolAcc, orderAcc, fieldAcc, summary, warnings);
            if (inSameVer)
            {
                unjoinedToolCallIdsSameVer += summary.UnjoinedToolCallIds;
                missingToolCallIdsSameVer += summary.MissingToolCallIds;
                orderRowsMismatchesSameVer += summary.OrderRowsMismatches;
                alignedAppliedOrdersSameVer += summary.AlignedAppliedOrders;
                pendingOrdersSameVer += summary.PendingOrders;
                rejectedOrdersSameVer += summary.RejectedOrders;
                turnControlOrdersSameVer += summary.TurnControlOrders;
                metaOrdersSameVer += summary.MetaOrders;
            }

            runSummaries.Add(summary);
        }

        // Compute per-field ledger rows & strict separated summary counts
        var fieldRows = BuildFieldRows(fieldAcc, col1State);
        var fixedRows = fieldRows.Where(r => r.DenominatorBucket != "OutOf2795").ToList();
        var candRows = fieldRows.Where(r => r.DenominatorBucket == "Candidate2444").ToList();
        var extraRows = fieldRows.Where(r => r.DenominatorBucket == "OutOf2795").ToList();

        var toolRows = toolAcc.Values.OrderBy(t => t.ToolName, StringComparer.Ordinal).Select(t => t.ToRow()).ToList();
        var orderRows = orderAcc.Values.OrderBy(o => o.OrderType, StringComparer.Ordinal).Select(o => o.ToRow()).ToList();

        var seatTurnsByEra = new Dictionary<string, int>(7, StringComparer.Ordinal);
        var callsByEra = new Dictionary<string, long>(7, StringComparer.Ordinal);
        var runsByEra = new Dictionary<string, int>(7, StringComparer.Ordinal);
        for (int era = 0; era <= 6; era++)
        {
            string ek = era.ToString(CultureInfo.InvariantCulture);
            seatTurnsByEra[ek] = eraSeatTurns[era].Count;
            callsByEra[ek] = eraCalls[era];
            runsByEra[ek] = eraRuns[era].Count;
        }

        int crossCand = candRows.Count(r => r.Col2CrossCohortFrames > 0);
        int crossFixed = fixedRows.Count(r => r.Col2CrossCohortFrames > 0);

        return new FiveColumnLedgerReport
        {
            Schema = SchemaId,
            GeneratedAtUtc = DateTimeOffset.UtcNow,
            ExpectedReleaseVersion = expectedRelease,
            TargetVersionKey = targetVersionKey,
            TargetDecisionVersionKey = decisionKey,
            ModelEvidenceRunCount = runSummaries.Count(r=>r.IncludedInModelEvidence),
            RepoRootFound = resolvedRepo != null,
            DenominatorLoadedFromBaseline = baselineState.Loaded,
            SchemaSource = col1State.SchemaSource,
            Col1Source = col1State.Col1Source,
            MixedBuildCohorts = mixedCohorts,
            SameVersionCohortAmbiguous = cohortAmbiguous,
            Warnings = warnings,
            Denominators = new DenominatorBlock
            {
                BaselineAllOriginal3011 = baselineState.AllOriginalCount,
                Fixed2795 = ExpectedFixed2795,
                RestrictedByPolicy193 = baselineState.RestrictedCount,
                InactiveDlc158 = baselineState.InactiveDlcCount,
                Candidate2444 = ExpectedCandidate2444,
                NativeOrders313 = col1State.NativeOrdersCount,
                NativeRequests98 = col1State.NativeRequestsCount,
                OutOf2795ObservedExtra = extraRows.Count(r => r.Col2_SameVersionViewPopulated)
            },
            SameVersionLiveObserved = new FiveColumnSummaryBlock
            {
                CohortVersionKey = cohortAmbiguous ? string.Empty : targetVersionKey,
                RunCount = sameVersionRunCount,
                FramesScanned = sameVersionFramesScanned,
                DistinctFrames = sameVersionDistinctFrames,
                Col1_NativeSourceExists = new ColumnCountPair
                {
                    Candidate2444 = candRows.Count(r => r.Col1_NativeSourceExists),
                    Fixed2795 = fixedRows.Count(r => r.Col1_NativeSourceExists),
                    Candidate2444Denom = ExpectedCandidate2444,
                    Fixed2795Denom = ExpectedFixed2795,
                    Available = col1State.Col1Available
                },
                Col2_SameVersionViewPopulated = new ColumnCountPair
                {
                    Candidate2444 = candRows.Count(r => r.Col2_SameVersionViewPopulated),
                    Fixed2795 = fixedRows.Count(r => r.Col2_SameVersionViewPopulated),
                    Candidate2444Denom = ExpectedCandidate2444,
                    Fixed2795Denom = ExpectedFixed2795,
                    Available = !cohortAmbiguous && sameVersionDistinctFrames > 0
                },
                Col3_ModelReceivedInPromptOrTool = new ColumnCountPair
                {
                    Candidate2444 = candRows.Count(r => r.Col3_ModelReceivedInPromptOrTool),
                    Fixed2795 = fixedRows.Count(r => r.Col3_ModelReceivedInPromptOrTool),
                    Candidate2444Denom = ExpectedCandidate2444,
                    Fixed2795Denom = ExpectedFixed2795,
                    Available = !cohortAmbiguous && wireRequestsScannedSameVer > 0
                },
                Col4_ToolSelectable = new ToolAndFieldCount
                {
                    ToolsSelectable = toolRows.Count(t => t.Col4_ToolSelectable),
                    ToolsTotalObserved = toolRows.Count,
                    FieldBoundCandidate2444 = candRows.Count(r => r.Col4_ToolSelectable),
                    FieldBoundNote = "A verified request offered the named tool. A menu entry alone does not prove target eligibility or selection."
                },
                Col5_OrderAndResultAligned = new OrderAndFieldCount
                {
                    AlignedOrderTypes = orderRows.Count(o => o.Col5_OrderAndResultAligned),
                    OrderTypesObserved = orderRows.Count,
                    AlignedToolNames = toolRows.Count(t => t.Col5_OrderAndResultAligned),
                    FieldBoundCandidate2444 = candRows.Count(r => r.Col5_OrderAndResultAligned),
                    AlignedAppliedOrders = alignedAppliedOrdersSameVer,
                    PendingOrders = pendingOrdersSameVer,
                    RejectedOrders = rejectedOrdersSameVer,
                    TurnControlOrders = turnControlOrdersSameVer,
                    MetaOrders = metaOrdersSameVer,
                    UnjoinedToolCallIds = unjoinedToolCallIdsSameVer,
                    MissingToolCallIds = missingToolCallIdsSameVer,
                    OrderRowsMismatches = orderRowsMismatchesSameVer
                },
                Candidate2444OnlyZeroFalseOrEmpty = candRows.Count(r => r.Col2_SameVersionViewPopulated && r.Col2FramesNonDefault == 0),
                Candidate2444NullOnly = candRows.Count(r => !r.Col2_SameVersionViewPopulated && r.Col2NullFrames > 0),
                WireRequestsScanned = wireRequestsScannedSameVer,
                ToolResultMessagesDelivered = toolResultMessagesDeliveredSameVer,
                PromptSectionsObservedRuns = promptSectionsObservedRuns
            },
            CrossCohortHistoricalObserved = new CrossCohortBlock
            {
                RunCount = crossCohortRunCount,
                RunIds = crossCohortRunIds,
                Candidate2444ViewPopulated = crossCand,
                Fixed2795ViewPopulated = crossFixed,
                Note = "Strictly separated from SameVersionLiveObserved and never added to current-version coverage."
            },
            ByBuildCohort = cohortMap.Values.OrderBy(c => c.VersionKey, StringComparer.Ordinal)
                .ToDictionary(c => c.VersionKey, c => new CohortSummary
                {
                    PluginVersion = c.PluginVersion,
                    RunCount = c.RunCount,
                    IncludedInSameVersionLiveObserved = c.Included,
                    DistinctFrames = c.DistinctFrames,
                    RunIds = c.RunIds
                }, StringComparer.Ordinal),
            DiversityF11 = new DiversityMetrics
            {
                DistinctGameIds = allGameIds.Count,
                DistinctLoadIds = allLoadIds.Count,
                DistinctScenarioFingerprints = allFingerprints.Count,
                DistinctGameIdsWithLlmCalls = callGameIds.Count,
                DistinctLoadIdsWithLlmCalls = callLoadIds.Count,
                TotalRuns = runSummaries.Count,
                TotalDistinctSeatTurns = allSeatTurns.Count,
                SeatTurnsByEraIndex = seatTurnsByEra,
                CallsByEraIndex = callsByEra,
                DistinctRunsByEraIndex = runsByEra,
                OutOfRangeEraCalls = outOfRangeEraCalls,
                OutOfRangeEraSeatTurns = outOfRangeEraSeatTurns.Count,
                BySeatModelPattern = patternMap.Values.OrderBy(p => p.Pattern, StringComparer.Ordinal)
                    .ToDictionary(p => p.Pattern, p => new SeatModelPatternEntry
                    {
                        Pattern = p.Pattern,
                        Runs = p.Runs,
                        DistinctGameIds = p.GameIds.Count,
                        DistinctLoadIds = p.LoadIds.Count,
                        SeatTurns = p.SeatTurns,
                        Calls = p.Calls,
                        FullPatterns = p.FullPatterns.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal),
                        RunIds = p.RunIds
                    }, StringComparer.Ordinal),
                BySeatModel = seatModelMap.Values.OrderBy(s => s.Model, StringComparer.Ordinal).ThenBy(s => s.Seat)
                    .Select(s => new SeatModelStat
                    {
                        Model = s.Model,
                        Seat = s.Seat,
                        Runs = s.RunKeys.Count,
                        Calls = s.Calls,
                        Succeeded = s.Succeeded,
                        TotalTokens = s.TotalTokens
                    }).ToList(),
                StartTurnDistribution = startTurns.ToDictionary(kv => kv.Key.ToString(CultureInfo.InvariantCulture), kv => kv.Value, StringComparer.Ordinal),
                ModeDistribution = new Dictionary<string, int>(modes, StringComparer.Ordinal),
                GameIds = allGameIds.ToList(),
                LoadIds = allLoadIds.ToList()
            },
            Runs = runSummaries,
            ToolLedger = toolRows,
            OrderLedger = orderRows,
            FieldLedger = fieldRows
        };
    }

    public static int RunSelfTest()
    {
        string? repo = ResolveRepoRoot(null, Array.Empty<string>());
        if (repo == null)
        {
            Console.Error.WriteLine("FiveColumnEvidenceExporter.RunSelfTest: could not locate repo root containing tools/PlayerDataAudit/baseline-0618.csv.");
            return 1;
        }
        return RunSelfTest(repo);
    }

    public static int RunSelfTest(string repoRoot)
    {
        string fullRepo = Path.GetFullPath(repoRoot);
        string tmp = Path.Combine(Path.GetTempPath(), "five_col_evidence_selftest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        static void Need(bool ok, string msg)
        {
            if (!ok) throw new InvalidOperationException("FiveColumnEvidenceExporter self-test failed: " + msg);
        }

        try
        {
            string rel = ResolveExpectedRelease(fullRepo);
            string sameBridge = new string('a', 32);
            string sameContracts = new string('b', 32);
            string sameSim = new string('c', 32);
            string otherBridge = new string('d', 32);
            const string secretSentinel = "SECRET_SENTINEL_DO_NOT_LEAK_9f8e7d";

            string runA = CreateSyntheticRun(tmp, "run_a_dqdq", "g-alpha", "load-a1", rel, sameBridge, sameContracts, sameSim,
                new[] { "deepseek-v4.1-flash-1214", "qwen4-max", "deepseek-v4.1-flash-1214", "qwen4-max" },
                eras: new[] { (0, 1, 0), (1, 1, 1), (2, 1, 0), (3, 1, 1) },
                includeSecret: secretSentinel, includeBrokenHash: false, includeUnjoinedAction: false, includeOrderRowsMismatch: false,
                includeExtraFieldPopulated: false, includeZeroFalseNullView: true);

            string runB = CreateSyntheticRun(tmp, "run_b_qdqd", "g-beta", "load-b1", rel, sameBridge, sameContracts, sameSim,
                new[] { "qwen4-max", "deepseek-v4.1-flash-1214", "qwen4-max", "deepseek-v4.1-flash-1214" },
                eras: new[] { (0, 2, 2), (1, 2, 6), (2, 2, 2), (3, 2, 6) },
                includeSecret: "", includeBrokenHash: true, includeUnjoinedAction: true, includeOrderRowsMismatch: true,
                includeExtraFieldPopulated: false, includeZeroFalseNullView: false);

            string runC = CreateSyntheticRun(tmp, "run_c_old_build", "g-gamma", "load-c1", "0.6.19", otherBridge, sameContracts, sameSim,
                new[] { "deepseek-v4.1-flash-1214", "deepseek-v4.1-flash-1214", "deepseek-v4.1-flash-1214", "deepseek-v4.1-flash-1214" },
                eras: new[] { (0, 5, 4), (1, 5, 4), (2, 5, 4), (3, 5, 4) },
                includeSecret: "", includeBrokenHash: false, includeUnjoinedAction: false, includeOrderRowsMismatch: false,
                includeExtraFieldPopulated: true, includeZeroFalseNullView: false);

            string runD = CreateSyntheticRun(tmp, "run_d_reload_a", "g-alpha", "load-a2", rel, sameBridge, sameContracts, sameSim,
                new[] { "deepseek-v4.1-flash-1214", "qwen4-max", "deepseek-v4.1-flash-1214", "qwen4-max" },
                eras: new[] { (0, 1, 0), (1, 1, 0), (2, 1, 0), (3, 1, 0) },
                includeSecret: "", includeBrokenHash: false, includeUnjoinedAction: false, includeOrderRowsMismatch: false,
                includeExtraFieldPopulated: false, includeZeroFalseNullView: false);

            CheckDecisionKeys();
            OpeningEvidence.CheckCenterReads();
            CheckPilotBindings(tmp, fullRepo, rel);
            // 1) Export with mixed cohort (A + B + C + D)
            string outJson = Path.Combine(tmp, "ledger.json");
            var report = BuildReport(new[] { runA, runB, runC, runD }, fullRepo);
            WriteFileAtomicLf(outJson, SerializePureLf(report));

            byte[] rawBytes = File.ReadAllBytes(outJson);
            Need(!(rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF), "Output JSON must have 0 BOM.");
            string rawText = Utf8StrictNoBom.GetString(rawBytes);
            Need(!rawText.Contains('\r'), "Output JSON must be pure LF.");
            Need(!rawText.Contains(secretSentinel, StringComparison.Ordinal), "Secret sentinel leaked into exported JSON.");

            var sentinelField = report.FieldLedger.Single(f=>f.Model=="ReligionCompleteState" && f.Field=="AnimismReligionIndex");
            Need(!sentinelField.Col3_ModelReceivedInPromptOrTool && !sentinelField.Col5_OrderAndResultAligned,
                $"Unbound key/confirmedFields promoted into proof: Col3={sentinelField.Col3_ModelReceivedInPromptOrTool}, Col5={sentinelField.Col5_OrderAndResultAligned}.");
            // 2) Frozen denominators strictly separated
            Need(report.DenominatorLoadedFromBaseline, "Baseline must load from repoRoot.");
            Need(report.Denominators.Fixed2795 == 2795, "Fixed2795 mismatch: " + report.Denominators.Fixed2795);
            Need(report.Denominators.RestrictedByPolicy193 == 193, "Restricted193 mismatch: " + report.Denominators.RestrictedByPolicy193);
            Need(report.Denominators.InactiveDlc158 == 158, "InactiveDlc158 mismatch: " + report.Denominators.InactiveDlc158);
            Need(report.Denominators.Candidate2444 == 2444, "Candidate2444 mismatch: " + report.Denominators.Candidate2444);
            Need(report.FieldLedger.Count(r => r.DenominatorBucket != "OutOf2795") == 2795, "FieldLedger fixed rows must equal 2795.");
            Need(report.MixedBuildCohorts, "MixedBuildCohorts must be true when runC has 0.6.19.");
            Need(!report.SameVersionCohortAmbiguous, "Only one build cohort matches current release.");
            Need(report.SameVersionLiveObserved.RunCount == 3, "SameVersionLiveObserved RunCount must exclude runC.");
            Need(report.CrossCohortHistoricalObserved.RunCount == 1, "CrossCohortHistoricalObserved RunCount must be 1.");

            // 3) F11 diversity metrics
            var f11 = report.DiversityF11;
            Need(f11.DistinctGameIds == 3, "DistinctGameIds expected 3 (g-alpha, g-beta, g-gamma), got " + f11.DistinctGameIds);
            Need(f11.DistinctLoadIds == 4, "DistinctLoadIds expected 4, got " + f11.DistinctLoadIds);
            for (int era = 0; era <= 6; era++)
                Need(f11.SeatTurnsByEraIndex.ContainsKey(era.ToString(CultureInfo.InvariantCulture)), "Missing era key " + era);
            Need(f11.SeatTurnsByEraIndex["0"] == 6, "Era 0 seat-turns expected 6, got " + f11.SeatTurnsByEraIndex["0"]);
            Need(f11.SeatTurnsByEraIndex["1"] == 2, "Era 1 seat-turns expected 2, got " + f11.SeatTurnsByEraIndex["1"]);
            Need(f11.SeatTurnsByEraIndex["2"] == 2, "Era 2 seat-turns expected 2, got " + f11.SeatTurnsByEraIndex["2"]);
            Need(f11.SeatTurnsByEraIndex["3"] == 0, "Era 3 seat-turns expected 0.");
            Need(f11.SeatTurnsByEraIndex["4"] == 4, "Era 4 seat-turns expected 4, got " + f11.SeatTurnsByEraIndex["4"]);
            Need(f11.SeatTurnsByEraIndex["5"] == 0, "Era 5 seat-turns expected 0.");
            Need(f11.SeatTurnsByEraIndex["6"] == 2, "Era 6 seat-turns expected 2.");
            Need(f11.BySeatModelPattern.ContainsKey("DQDQ") && f11.BySeatModelPattern["DQDQ"].Runs == 2, "DQDQ pattern count mismatch.");
            Need(f11.BySeatModelPattern.ContainsKey("QDQD") && f11.BySeatModelPattern["QDQD"].Runs == 1, "QDQD pattern count mismatch.");
            Need(f11.BySeatModelPattern.ContainsKey("DDDD") && f11.BySeatModelPattern["DDDD"].Runs == 1, "DDDD pattern count mismatch.");

            // 4) 5-column evidence integrity
            Need(report.ToolLedger.Any(t=>t.ToolName=="metadata_only" && !t.Col4_ToolSelectable),"ActiveTools alone cannot establish wire availability.");
            Need(report.SameVersionLiveObserved.ToolResultMessagesDelivered >= 3, "Tool result messages delivered must count role=tool wire messages.");
            Need(report.ToolLedger.Any(t => t.ToolName == "move_army" && t.Col4_ToolSelectable && t.Col3_ToolResultDelivered && t.Col5_OrderAndResultAligned),
                "move_army must be Col4 selectable, Col3 delivered, Col5 aligned.");
            Need(report.ToolLedger.Any(t => t.ToolName == "unused_tool" && t.Col4_ToolSelectable && t.InvokedCount == 0 && !t.Col5_OrderAndResultAligned),
                "unused_tool must be Col4 selectable without fake Col5.");
            Need(report.SameVersionLiveObserved.Col5_OrderAndResultAligned.UnjoinedToolCallIds == 1, "Must detect 1 unjoined ToolCallId in runB.");
            Need(report.SameVersionLiveObserved.Col5_OrderAndResultAligned.OrderRowsMismatches == 1, "Must detect 1 OrderRows mismatch in runB.");
            Need(report.SameVersionLiveObserved.Col5_OrderAndResultAligned.PendingOrders == 3, "Must count PendingOrUnverified across A/B/D.");
            Need(report.Runs.Single(r => r.RunId == "run_a_dqdq").HashChainStatus == "Valid", "runA hash chain must validate.");
            Need(report.Runs.Single(r => r.RunId == "run_b_qdqd").HashChainStatus == "Invalid", "runB tampered hash chain must fail.");
            Need(report.OrderLedger.Any(o => o.OrderType == "OrderGoTo" && o.Col5_OrderAndResultAligned), "OrderGoTo must align.");
            Need(report.OrderLedger.Any(o => o.OrderType == "OrderEmpireReady" && !o.Col5_OrderAndResultAligned && o.TurnControlCount > 0), "OrderEmpireReady is TurnControl, not Applied.");
            if (report.SchemaSource == "ContractsDllExact")
            {
                Need(report.FieldLedger.Any(f => f.Model == "ReligionCompleteState" && f.Field == "AnimismReligionIndex" && f.Col2ZeroFrames > 0 && f.Col2FramesNonDefault == 0),
                    "Real zero must be preserved separately from non-default values.");
                Need(report.FieldLedger.Any(f => f.Model == "TurnMetaAndVictoryState" && f.Field == "IsAlive" && f.Col2FalseFrames > 0),
                    "Real false must be preserved separately.");
                Need(report.CrossCohortHistoricalObserved.Candidate2444ViewPopulated >= 1,
                    "Cross-cohort runC Candidate2444 field must be counted in CrossCohortHistoricalObserved.");
                Need(report.FieldLedger.Any(f => f.Model == "ReligionCompleteState" && f.Field == "EmpireDioceseCount" && !f.Col2_SameVersionViewPopulated && f.Col2CrossCohortFrames > 0),
                    "Cross-cohort runC field must never leak into SameVersionLiveObserved.");
                Need(report.FieldLedger.Any(f => f.Model == "ReligionCompleteState" && f.Field == "AnimismReligionIndex" && f.Col3KeyOnlyHints>0 && !f.Col3_ModelReceivedInPromptOrTool),
                    "An exact JSON key on the wire is a hint without a bound opening observation.");
            }

            // 5) Fail-closed checks for Run()
            Need(Run(Array.Empty<string>(), Path.Combine(tmp, "empty.json")) == 2, "Empty runDirs must return exit 2.");
            Need(Run(new[] { Path.Combine(tmp, "does_not_exist") }, Path.Combine(tmp, "missing.json")) == 2, "Missing runDir must return exit 2.");

            // 6) Verify exact Run(IReadOnlyList<string>, string?) invocation
            string viaRun = Path.Combine(tmp, "via_run.json");
            Need(Run(new[] { runA, runB }, viaRun) == 0 && File.Exists(viaRun), "Run() should return 0 and write output JSON.");

            Console.WriteLine($"FiveColumnEvidenceExporter self-test OK (Fixed={report.Denominators.Fixed2795}, Cand={report.Denominators.Candidate2444}, Games={f11.DistinctGameIds}, Loads={f11.DistinctLoadIds}, SameVerRuns={report.SameVersionLiveObserved.RunCount}, CrossVerRuns={report.CrossCohortHistoricalObserved.RunCount})");
            return 0;
        }
        finally
        {
            if (Directory.Exists(tmp))
                Directory.Delete(tmp, recursive: true);
        }
    }

    private static void ScanHumanViews(
        RunParsedState entry,
        bool inSameVer,
        Col1SchemaState col1,
        Dictionary<(string Model, string Field), FieldAccumulator> fieldAcc,
        HashSet<string> seenFrames,
        CohortAccumulator cohortAcc,
        RunScanSummary summary,
        List<string> warnings)
    {
        string turnsDir = Path.Combine(entry.RunDir, "turns");
        if (!Directory.Exists(turnsDir))
        {
            warnings.Add($"{entry.RunKey}: missing turns/ directory.");
            return;
        }
        var viewPaths = EnumerateSafeFiles(turnsDir, "human_view.json.gz");
        foreach (string path in viewPaths)
        {
            string rel = NormalizeRelPath(Path.GetRelativePath(entry.RunDir, path));
            summary.HumanViewsScanned++;
            byte[] gzBytes = File.ReadAllBytes(path);
            if (gzBytes.Length == 0 || gzBytes.Length > MaxCompressedViewBytes)
                throw new InvalidDataException($"{entry.RunKey}: invalid compressed view size at {rel}");
            byte[] raw = DecompressBounded(gzBytes, MaxDecompressedViewBytes, rel);
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{entry.RunKey}: human_view root must be an object at {rel}");

            if (!doc.RootElement.TryGetProperty("Meta", out var meta) || meta.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{entry.RunKey}: human_view missing Meta object at {rel}");
            int turn = ReadRequiredInt(meta, "Turn", rel);
            int seat = ReadRequiredInt(meta, "EmpireIndex", rel);
            int frame = ReadRequiredInt(meta, "SandboxFrame", rel);
            string loadId = ReadOptString(meta, "LoadId");
            string gameId = ReadOptString(meta, "GameId");
            string bridgeVer = ReadOptString(meta, "BridgeVersion");

            string empFolder = Path.GetFileName(Path.GetDirectoryName(path) ?? string.Empty);
            string turnFolder = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(path) ?? string.Empty) ?? string.Empty);
            if (!string.Equals(empFolder, "empire_" + seat.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) ||
                !string.Equals(turnFolder, "turn_" + turn.ToString("D4", CultureInfo.InvariantCulture), StringComparison.Ordinal))
                throw new InvalidDataException($"{entry.RunKey}: folder/meta mismatch at {rel}");

            string dedupKey = $"{entry.VersionKey}|{gameId}|{loadId}|{turn}|{frame}|{seat}";
            if (!seenFrames.Add(dedupKey))
            {
                summary.DuplicateFramesSkipped++;
                continue;
            }
            if (inSameVer && !string.IsNullOrEmpty(entry.GameId) && !string.IsNullOrEmpty(gameId) && entry.GameId != gameId)
                warnings.Add($"{entry.RunKey}: Meta.GameId differs from manifest at {rel}");
            if (inSameVer && !string.IsNullOrEmpty(entry.LoadId) && !string.IsNullOrEmpty(loadId) && entry.LoadId != loadId)
                warnings.Add($"{entry.RunKey}: Meta.LoadId differs from manifest at {rel}");
            if (inSameVer && !string.IsNullOrEmpty(entry.PluginVersion) && !string.IsNullOrEmpty(bridgeVer) && entry.PluginVersion != bridgeVer)
                warnings.Add($"{entry.RunKey}: Meta.BridgeVersion '{bridgeVer}' differs from manifest '{entry.PluginVersion}' at {rel}");

            if (summary.IncludedInModelEvidence && gameId==entry.GameId && loadId==entry.LoadId &&
                gameId!="" && loadId!="" && bridgeVer==entry.PluginVersion)
                entry.Trace.AddOpening(entry,doc.RootElement,raw,turn,seat,frame);
            summary.HumanViewsAccepted++;
            cohortAcc.DistinctFrames++;
            var witness = new EvidenceWitness(entry.RunKey, turn, seat, frame, null, rel);
            ObserveJsonNode(doc.RootElement, "EmpireCompleteHumanView", col1, fieldAcc, inSameVer, witness, dedupKey);
        }
    }

    private static void ObserveJsonNode(
        JsonElement node,
        string modelShortName,
        Col1SchemaState col1,
        Dictionary<(string Model, string Field), FieldAccumulator> fieldAcc,
        bool inSameVer,
        EvidenceWitness witness,
        string frameToken)
    {
        if (node.ValueKind != JsonValueKind.Object) return;
        foreach (var prop in node.EnumerateObject())
        {
            var key = (modelShortName, prop.Name);
            if (!fieldAcc.TryGetValue(key, out var acc))
            {
                acc = new FieldAccumulator(DomainOfFallback(col1, modelShortName, prop.Name), modelShortName, prop.Name, "OutOf2795");
                fieldAcc[key] = acc;
            }
            JsonElement val = prop.Value;
            bool isNull = val.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined;
            bool isZero = false, isMinusOne = false, isTrue = false, isFalse = false, isEmptyArr = false, isNonDefault = false;
            switch (val.ValueKind)
            {
                case JsonValueKind.False: isFalse = true; break;
                case JsonValueKind.True: isTrue = true; isNonDefault = true; break;
                case JsonValueKind.Array:
                    if (val.GetArrayLength() == 0) isEmptyArr = true;
                    else isNonDefault = true;
                    break;
                case JsonValueKind.Object:
                    if (val.EnumerateObject().Any()) isNonDefault = true;
                    break;
                case JsonValueKind.String:
                    if (!string.IsNullOrWhiteSpace(val.GetString())) isNonDefault = true;
                    break;
                case JsonValueKind.Number:
                    if (val.TryGetDouble(out double d))
                    {
                        if (d == 0.0) isZero = true;
                        else if (d == -1.0) isMinusOne = true;
                        else isNonDefault = true;
                    }
                    else
                    {
                        isNonDefault = true;
                    }
                    break;
            }

            if (inSameVer)
            {
                acc.RecordSameVersionView(frameToken, isNull, isZero, isMinusOne, isTrue, isFalse, isEmptyArr, isNonDefault, witness);
            }
            else if (!isNull)
            {
                acc.CrossCohortFrames++;
            }

            if (col1.ChildModels.TryGetValue(key, out var childInfo))
            {
                if (childInfo.Repeated && val.ValueKind == JsonValueKind.Array)
                {
                    foreach (var elem in val.EnumerateArray())
                        ObserveJsonNode(elem, childInfo.ChildShortName, col1, fieldAcc, inSameVer, witness, frameToken);
                }
                else if (val.ValueKind == JsonValueKind.Object)
                {
                    ObserveJsonNode(val, childInfo.ChildShortName, col1, fieldAcc, inSameVer, witness, frameToken);
                }
            }
        }
    }

    private static void ScanLlmCalls(
        RunParsedState entry,
        bool inSameVer,
        Dictionary<string, ToolAccumulator> toolAcc,
        Dictionary<int, SortedSet<string>> seatModelsInRun,
        Dictionary<long, (int Turn, int Seat)> callSeqToMeta,
        HashSet<string> promptSectionsSeen,
        long[] eraCalls,
        HashSet<(string Run, int Seat, int Turn)>[] eraSeatTurns,
        HashSet<string>[] eraRuns,
        HashSet<(string Run, int Seat, int Turn)> allSeatTurns,
        HashSet<(string Run, int Seat, int Turn)> outOfRangeEraSeatTurns,
        ref long outOfRangeEraCalls,
        RunScanSummary summary,
        List<string> warnings)
    {
        string path = Path.Combine(entry.RunDir, "llm_calls.jsonl");
        if (!File.Exists(path))
        {
            warnings.Add($"{entry.RunKey}: missing llm_calls.jsonl.");
            return;
        }
        var runSeatTurns = new HashSet<(int Seat, int Turn)>();
        var perSeatModel = new Dictionary<(string Model, int Seat), (long Calls, long Succeeded, long Tokens)>();

        foreach (string line in ReadJsonLinesStreaming(path))
        {
            using var doc = JsonDocument.Parse(line);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{entry.RunKey}: llm_calls.jsonl row must be an object.");

            long seq = ReadOptLong(r, "CallSequence") ?? 0;
            int turn = ReadOptInt(r, "Turn") ?? -1;
            int seat = ReadOptInt(r, "EmpireIndex") ?? -1;
            int era = ReadOptInt(r, "EraIndex") ?? -1;
            bool ok = ReadOptBool(r, "Succeeded") == true;
            bool parsed = ReadOptBool(r, "ParseSucceeded") == true;
            long totalTokens = ReadOptLong(r, "TotalTokens") ?? 0;
            string reqModel = ReadOptString(r, "RequestedModel");
            string servedModel = ReadOptString(r, "ServedModel");
            string modelLabel = !string.IsNullOrWhiteSpace(reqModel) ? reqModel : servedModel;

            if (inSameVer) entry.Trace.Call(r,turn,seat,seq);
            summary.LlmCalls++;
            if (ok) summary.LlmCallsSucceeded++;
            if (parsed) summary.LlmCallsParsed++;
            summary.TotalTokens += totalTokens;
            if (ReadOptBool(r, "StreamRequested") == true) summary.StreamRequestedTrue++;
            if (ReadOptBool(r, "ParallelToolCallsWireSent") == true) summary.ParallelToolCallsWireSentTrue++;
            if (seq > 0 && !callSeqToMeta.TryAdd(seq,(turn,seat))) summary.UnboundToolCallSequences++;

            if (seat >= 0)
            {
                if (!string.IsNullOrWhiteSpace(modelLabel))
                {
                    if (!seatModelsInRun.TryGetValue(seat, out var ms))
                        seatModelsInRun[seat] = ms = new SortedSet<string>(StringComparer.Ordinal);
                    ms.Add(modelLabel);
                    var smKey = (modelLabel, seat);
                    var cur = perSeatModel.TryGetValue(smKey, out var prev) ? prev : (Calls: 0L, Succeeded: 0L, Tokens: 0L);
                    perSeatModel[smKey] = (cur.Calls + 1, cur.Succeeded + (ok ? 1 : 0), cur.Tokens + totalTokens);
                }
                if (turn >= 0)
                {
                    runSeatTurns.Add((seat, turn));
                    allSeatTurns.Add((entry.RunKey, seat, turn));
                }
            }

            if (era is >= 0 and <= 6)
            {
                eraCalls[era]++;
                eraRuns[era].Add(entry.RunKey);
                if (seat >= 0 && turn >= 0)
                    eraSeatTurns[era].Add((entry.RunKey, seat, turn));
            }
            else
            {
                outOfRangeEraCalls++;
                if (seat >= 0 && turn >= 0)
                    outOfRangeEraSeatTurns.Add((entry.RunKey, seat, turn));
            }

            if (r.TryGetProperty("PromptSectionChars", out var psc) && psc.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in psc.EnumerateObject())
                {
                    if (p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt64(out long c) && c > 0)
                        promptSectionsSeen.Add(p.Name);
                }
            }

            if (inSameVer && r.TryGetProperty("ActiveTools", out var active) && active.ValueKind == JsonValueKind.Array)
            {
                var witness = new EvidenceWitness(entry.RunKey, turn, seat, null, seq > 0 ? seq : null, "llm_calls.jsonl");
                foreach (var t in active.EnumerateArray())
                {
                    if (t.ValueKind != JsonValueKind.String) continue;
                    string? tName = t.GetString();
                    if (string.IsNullOrWhiteSpace(tName)) continue;
                    var ta = GetOrAddTool(toolAcc, tName!);
                    ta.CallsOffered++;
                    ta.SeatsOffered.Add(seat);
                    if (turn >= 0) ta.TurnsOffered.Add((entry.RunKey, turn));
                    if (ta.FirstWitness == null) ta.FirstWitness = witness;
                }
            }

            if (inSameVer && r.TryGetProperty("ExcludedTools", out var excl) && excl.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in excl.EnumerateObject())
                {
                    if (string.IsNullOrWhiteSpace(p.Name)) continue;
                    var ta = GetOrAddTool(toolAcc, p.Name);
                    string reason = p.Value.ValueKind == JsonValueKind.String ? (p.Value.GetString() ?? "Unspecified") : "Unspecified";
                    ta.ExcludedReasons[reason] = ta.ExcludedReasons.TryGetValue(reason, out int rc) ? rc + 1 : 1;
                }
            }
        }

        summary.DistinctSeatTurns = runSeatTurns.Count;
        summary.PerSeatModelCalls = perSeatModel.OrderBy(kv => kv.Key.Seat).ThenBy(kv => kv.Key.Model, StringComparer.Ordinal)
            .Select(kv => new PerSeatModelCallRow(kv.Key.Model, kv.Key.Seat, kv.Value.Calls, kv.Value.Succeeded, kv.Value.Tokens)).ToList();
    }

    private static Dictionary<(int Turn, int Seat, string ToolCallId, string Receipt), ToolCallIndexEntry> ScanToolCalls(
        RunParsedState entry,
        bool inSameVer,
        Dictionary<long, (int Turn, int Seat)> callSeqToMeta,
        Dictionary<string, ToolAccumulator> toolAcc,
        RunScanSummary summary,
        List<string> warnings)
    {
        var index = new Dictionary<(int Turn, int Seat, string ToolCallId, string Receipt), ToolCallIndexEntry>();
        string path = Path.Combine(entry.RunDir, "tool_calls.jsonl");
        if (!File.Exists(path))
        {
            warnings.Add($"{entry.RunKey}: missing tool_calls.jsonl.");
            return index;
        }
        foreach (string line in ReadJsonLinesStreaming(path))
        {
            using var doc = JsonDocument.Parse(line);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{entry.RunKey}: tool_calls.jsonl row must be an object.");

            int turn = ReadOptInt(r, "Turn") ?? -1;
            int seat = ReadOptInt(r, "EmpireIndex") ?? -1;
            long? providerSeq = ReadOptLong(r, "ProviderCallSequence");
            if (providerSeq.HasValue && (!callSeqToMeta.TryGetValue(providerSeq.Value, out var cs) || cs.Turn != turn || cs.Seat != seat))
                summary.UnboundToolCallSequences++;
            string toolName = ReadOptString(r, "ToolName");
            string toolCallId = ReadOptString(r, "ToolCallId");
            bool ok = ReadOptBool(r, "Succeeded") == true;
            string errCode = ReadOptString(r, "ErrorCode");
            int? orderRows = ReadOptInt(r, "OrderRows");

            summary.ToolCalls++;
            if (ok) summary.ToolCallsSucceeded++;
            else summary.ToolCallsRejected++;

            if (!string.IsNullOrEmpty(toolCallId))
            {
                string receipt = ReadOptString(r,"ReceiptId");
                var k = (turn, seat, toolCallId, receipt.Length>0 ? receipt : "no-receipt:"+providerSeq);
                if (index.ContainsKey(k)) { summary.UnboundToolCallSequences++; index[k]=new ToolCallIndexEntry("",null,false); }
                else index[k] = entry.Trace.Tool(r,toolName,orderRows,ok,providerSeq,toolCallId);
            }

            if (inSameVer && !string.IsNullOrWhiteSpace(toolName))
            {
                var ta = GetOrAddTool(toolAcc, toolName);
                ta.InvokedCount++;
                if (ok) ta.InvokedSucceededCount++;
                else ta.InvokedRejectedCount++;
                if (!string.IsNullOrEmpty(errCode))
                    ta.ErrorCodes[errCode] = ta.ErrorCodes.TryGetValue(errCode, out int ec) ? ec + 1 : 1;
            }
        }
        return index;
    }

    private static void ScanWireRequests(
        RunParsedState entry,
        bool inSameVer,
        Dictionary<string, (string Model, string Field)> uniqueFieldToKey,
        Dictionary<(string Model, string Field), FieldAccumulator> fieldAcc,
        Dictionary<string, ToolAccumulator> toolAcc,
        Dictionary<(int Turn, int Seat, string ToolCallId, string Receipt), ToolCallIndexEntry> toolIndex,
        RunScanSummary summary,
        List<string> warnings)
    {
        string turnsDir = Path.Combine(entry.RunDir, "turns");
        if (!Directory.Exists(turnsDir)) return;

        var reqPaths = EnumerateSafeFiles(turnsDir, "*_request.json");
        var promptPaths = EnumerateSafeFiles(turnsDir, "*_prompt.md");
        summary.PromptFilesVerified = promptPaths.Count;

        foreach (string reqPath in reqPaths)
        {
            string rel = NormalizeRelPath(Path.GetRelativePath(entry.RunDir, reqPath));
            var info = new FileInfo(reqPath);
            if (info.Length == 0 || info.Length > MaxRequestJsonBytes)
            {
                summary.SkippedOversizeRequestFiles++;
                warnings.Add($"{entry.RunKey}: skipped request file (size={info.Length}) at {rel}");
                continue;
            }
            var (turn, seat) = ParseTurnSeatFromRelativePath(rel);
            using var stream = File.OpenRead(reqPath);
            using var doc = JsonDocument.Parse(stream);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) continue;
            if(!inSameVer || entry.Trace.Request(entry.RunKey,turn,seat,rel,doc.RootElement,stream,fieldAcc) is not long sequence) continue;
            summary.WireRequestFilesVerified++;

            if (inSameVer && doc.RootElement.TryGetProperty("tools", out var toolsEl) && toolsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var t in toolsEl.EnumerateArray())
                {
                    if (t.ValueKind != JsonValueKind.Object) continue;
                    if (t.TryGetProperty("function", out var fn) && fn.ValueKind == JsonValueKind.Object)
                    {
                        string fnName = ReadOptString(fn, "name");
                        if (!string.IsNullOrWhiteSpace(fnName))
                            GetOrAddTool(toolAcc, fnName).WireToolsDeclaredCount++;
                    }
                }
            }

            if (!doc.RootElement.TryGetProperty("messages", out var msgs) || msgs.ValueKind != JsonValueKind.Array)
                continue;
            var witness = new EvidenceWitness(entry.RunKey, turn, seat, null, sequence, rel);

            foreach (var msg in msgs.EnumerateArray())
            {
                if (msg.ValueKind != JsonValueKind.Object) continue;
                string role = ReadOptString(msg, "role");
                // Only messages delivered INTO the model count as Col3 reception.
                if (role is not ("system" or "user" or "tool")) continue;

                if (role is "user" or "tool" && msg.TryGetProperty("content", out var content))
                {
                    if (content.ValueKind == JsonValueKind.String)
                    {
                        string? text = content.GetString();
                        if (!string.IsNullOrEmpty(text))
                            ScanContentForExactJsonKeys(text, uniqueFieldToKey, fieldAcc, witness);
                    }
                    else if (content.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var part in content.EnumerateArray())
                        {
                            if (part.ValueKind == JsonValueKind.Object && part.TryGetProperty("text", out var txt) && txt.ValueKind == JsonValueKind.String)
                            {
                                string? text = txt.GetString();
                                if (!string.IsNullOrEmpty(text))
                                    ScanContentForExactJsonKeys(text, uniqueFieldToKey, fieldAcc, witness);
                            }
                        }
                    }
                }
            }
        }
        if(inSameVer)entry.Trace.CountDeliveries(toolIndex,toolAcc,summary,fieldAcc);
    }

    private static void ScanContentForExactJsonKeys(
        string content,
        Dictionary<string, (string Model, string Field)> uniqueFieldToKey,
        Dictionary<(string Model, string Field), FieldAccumulator> fieldAcc,
        EvidenceWitness witness)
    {
        if (uniqueFieldToKey.Count == 0) return;
        int n = content.Length;
        int i = 0;
        while (i < n)
        {
            int q1 = content.IndexOf('"', i);
            if (q1 < 0) break;
            int q2 = q1 + 1;
            bool validIdent = true;
            while (q2 < n && content[q2] != '"')
            {
                char ch = content[q2];
                if (!((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_'))
                {
                    validIdent = false;
                    break;
                }
                q2++;
                if (q2 - q1 - 1 > MaxUniquePromptFieldLen)
                {
                    validIdent = false;
                    break;
                }
            }
            if (!validIdent || q2 >= n || content[q2] != '"')
            {
                i = q1 + 1;
                continue;
            }
            int len = q2 - q1 - 1;
            int after = q2 + 1;
            while (after < n && (content[after] == ' ' || content[after] == '\t')) after++;
            if (len >= MinUniquePromptFieldLen && after < n && content[after] == ':')
            {
                string key = content.Substring(q1 + 1, len);
                if (uniqueFieldToKey.TryGetValue(key, out var target) && fieldAcc.TryGetValue(target, out var acc))
                {
                    acc.KeyOnlyHints++;
                }
            }
            i = q2 + 1;
        }
    }

    private static void ScanActionAudit(
        RunParsedState entry,
        bool inSameVer,
        Dictionary<(int Turn, int Seat, string ToolCallId, string Receipt), ToolCallIndexEntry> toolIndex,
        Dictionary<string, ToolAccumulator> toolAcc,
        Dictionary<string, OrderAccumulator> orderAcc,
        Dictionary<(string Model, string Field), FieldAccumulator> fieldAcc,
        RunScanSummary summary,
        List<string> warnings)
    {
        string path = Path.Combine(entry.RunDir, "action_audit.jsonl");
        if (!File.Exists(path))
        {
            warnings.Add($"{entry.RunKey}: missing action_audit.jsonl.");
            return;
        }
        var actualRowsPerToolCall = new Dictionary<(int Turn, int Seat, string ToolCallId, string Receipt), int>();
        string expectedPrev = GenesisHash;
        bool sawAnyHash = false;
        bool sawMissingHash = false;
        int hashRowsChecked = 0;
        int hashFailures = 0;

        foreach (string line in ReadJsonLinesStreaming(path))
        {
            using var doc = JsonDocument.Parse(line);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{entry.RunKey}: action_audit.jsonl row must be an object.");

            summary.ActionAuditRows++;
            string prevHash = ReadOptString(r, "PrevHash");
            string rowHash = ReadOptString(r, "Hash");
            if (!string.IsNullOrEmpty(rowHash) || !string.IsNullOrEmpty(prevHash))
            {
                sawAnyHash = true;
                if (!IsHex64(rowHash) || !IsHex64(prevHash) ||
                    !string.Equals(prevHash.ToLowerInvariant(), expectedPrev, StringComparison.Ordinal))
                {
                    hashFailures++;
                }
                else
                {
                    string computed = ComputeCanonicalHashExcluding(r, "Hash");
                    if (!string.Equals(computed, rowHash.ToLowerInvariant(), StringComparison.Ordinal))
                        hashFailures++;
                    else
                        hashRowsChecked++;
                    expectedPrev = rowHash.ToLowerInvariant();
                }
            }
            else
            {
                sawMissingHash = true;
            }

            int turn = ReadOptInt(r, "Turn") ?? -1;
            int seat = ReadOptInt(r, "EmpireIndex") ?? -1;
            int? valFrame = ReadOptInt(r, "ValidationFrame");
            string phaseKind = ReadOptString(r, "PhaseKind");
            string orderType = ReadOptString(r, "OrderType");
            string actionType = ReadOptString(r, "ActionType");
            string outcome = ReadOptString(r, "Outcome");
            string orderResp = ReadOptString(r, "OrderResponse");
            string toolCallId = ReadOptString(r, "ToolCallId");
            bool succeeded = ReadOptBool(r, "Succeeded") == true;
            bool isTimeout = ReadOptBool(r, "IsTimeout") == true;

            bool isMeta = outcome == "NotGameOrder" || orderResp == "NotGameOrder" || orderType == "EmpireMemoryScratchpad";
            bool isReady = outcome == "TurnControl" || orderType == "OrderEmpireReady" || actionType == "end_turn";
            bool isPending = !isMeta && !isReady && (outcome == "PendingOrUnverified" ||
                orderResp is "PendingUnverified" or "TimeoutPendingVerification" || (isTimeout && outcome != "Applied"));
            bool isRejected = !isMeta && !isReady && !isPending && (outcome == "Rejected" || !succeeded);
            bool isApplied = !isMeta && !isReady && !isPending && !isRejected && outcome is "Applied" or "VerifiedQueueMember";
            bool isBarrier = phaseKind is "BarrierRelease" or "BarrierRetry" or "LockFallback";

            bool joined = false;
            string linkedToolName = string.Empty;
            if (!string.IsNullOrEmpty(toolCallId))
            {
                var tk = (turn, seat, toolCallId, ReadOptString(r,"ReceiptId"));
                actualRowsPerToolCall[tk] = actualRowsPerToolCall.TryGetValue(tk, out int cnt) ? cnt + 1 : 1;
                if (toolIndex.TryGetValue(tk, out var ti))
                {
                    joined = true;
                    linkedToolName = ti.ToolName;
                    if(inSameVer && isApplied && !isBarrier)entry.Trace.Applied(entry,r,turn,seat,ti);
                }
                else if (!isBarrier)
                {
                    summary.UnjoinedToolCallIds++;
                }
            }
            else if (!isBarrier && !isMeta && !isReady)
            {
                summary.MissingToolCallIds++;
            }

            if (isMeta) summary.MetaOrders++;
            else if (isReady) summary.TurnControlOrders++;
            else if (isPending) summary.PendingOrders++;
            else if (isRejected) summary.RejectedOrders++;

            if (!inSameVer) continue;

            var witness = new EvidenceWitness(entry.RunKey, turn, seat, valFrame, null, "action_audit.jsonl");
            if (!string.IsNullOrWhiteSpace(orderType))
            {
                if (!orderAcc.TryGetValue(orderType, out var oa))
                    orderAcc[orderType] = oa = new OrderAccumulator(orderType);
                oa.TotalRows++;
                if (isMeta) oa.MetaCount++;
                else if (isReady) oa.TurnControlCount++;
                else if (isPending) oa.PendingCount++;
                else if (isRejected) oa.RejectedCount++;
                else if (isApplied)
                {
                    if (isBarrier) oa.BarrierAppliedCount++;
                    else if (!joined) oa.UnjoinedAppliedCount++;
                }
                if (!string.IsNullOrEmpty(toolCallId) && !joined && !isBarrier) oa.UnjoinedToolCallIdCount++;
                if (!string.IsNullOrWhiteSpace(linkedToolName)) oa.LinkedToolNames.Add(linkedToolName);
                if (!string.IsNullOrWhiteSpace(actionType)) oa.LinkedActionTypes.Add(actionType);
                if (oa.FirstWitness == null) oa.FirstWitness = witness;
            }

            if (!string.IsNullOrWhiteSpace(linkedToolName))
            {
                var ta = GetOrAddTool(toolAcc, linkedToolName);
                if (!string.IsNullOrWhiteSpace(orderType)) ta.LinkedOrderTypes.Add(orderType);
                if (!string.IsNullOrWhiteSpace(actionType)) ta.LinkedActionTypes.Add(actionType);
                if (isPending) ta.PendingOrders++;
                else if (isRejected) ta.RejectedOrders++;
            }

        }

        // Cross-check tool_calls.jsonl OrderRows vs actual joined action_audit.jsonl rows
        foreach (var kv in toolIndex)
        {
            if (!kv.Value.OrderRows.HasValue) continue;
            int actual = actualRowsPerToolCall.TryGetValue(kv.Key, out int a) ? a : 0;
            if (actual != kv.Value.OrderRows.Value)
                summary.OrderRowsMismatches++;
        }

        summary.HashChainRowsVerified = hashRowsChecked;
        summary.HashChainFailures = hashFailures;
        summary.HashChainStatus = !sawAnyHash ? "Absent" :
            (hashFailures > 0 || sawMissingHash ? "Invalid" : "Valid");
        if (inSameVer && summary.HashChainStatus=="Valid" && summary.OrderRowsMismatches==0 &&
            summary.UnboundToolCallSequences==0 && summary.UnjoinedToolCallIds==0 && summary.MissingToolCallIds==0)
            entry.Trace.Commit(fieldAcc,toolAcc,orderAcc,summary);
    }

    private static string ComputeCanonicalHashExcluding(JsonElement root, string excludeKey)
    {
        var sb = new StringBuilder();
        WriteCanonicalElement(root, sb, excludeKey);
        return Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(sb.ToString()))).ToLowerInvariant();
    }

    private static void WriteCanonicalElement(JsonElement el, StringBuilder sb, string excludeRootKey)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.Null: sb.Append("null"); break;
            case JsonValueKind.True: sb.Append("true"); break;
            case JsonValueKind.False: sb.Append("false"); break;
            case JsonValueKind.Number:
                string raw = el.GetRawText();
                if (raw.IndexOfAny(new[] { 'e', 'E' }) >= 0) sb.Append(raw.ToLowerInvariant());
                else
                {
                    int dot = raw.IndexOf('.');
                    if (dot < 0) sb.Append(raw);
                    else
                    {
                        int end = raw.Length;
                        while (end > dot + 2 && raw[end - 1] == '0') end--;
                        sb.Append(end == raw.Length ? raw : raw.Substring(0, end));
                    }
                }
                break;
            case JsonValueKind.String:
                ReceiptJson.AppendQuoted(sb, el.GetString() ?? string.Empty);
                break;
            case JsonValueKind.Array:
                sb.Append('[');
                int idx = 0;
                foreach (var item in el.EnumerateArray())
                {
                    if (idx++ > 0) sb.Append(',');
                    WriteCanonicalElement(item, sb, string.Empty);
                }
                sb.Append(']');
                break;
            case JsonValueKind.Object:
                sb.Append('{');
                bool first = true;
                foreach (var prop in el.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    if (!string.IsNullOrEmpty(excludeRootKey) && string.Equals(prop.Name, excludeRootKey, StringComparison.Ordinal))
                        continue;
                    if (!first) sb.Append(',');
                    first = false;
                    ReceiptJson.AppendQuoted(sb, prop.Name);
                    sb.Append(':');
                    WriteCanonicalElement(prop.Value, sb, string.Empty);
                }
                sb.Append('}');
                break;
            default:
                throw new InvalidDataException("Unsupported JSON value in action_audit hash chain.");
        }
    }

    private static DenominatorState LoadDenominators(string? repoRoot, List<string> warnings)
    {
        if (repoRoot == null)
        {
            warnings.Add("Repository root not located; Fixed2795/Candidate2444 counts exported as constants without FieldLedger rows.");
            return new DenominatorState(false, ExpectedBaselineAllOriginal, ExpectedRestricted193, ExpectedInactiveDlc158,
                new Dictionary<(string, string), string>(), new HashSet<(string, string)>(), new HashSet<(string, string)>());
        }
        var baseMap = CoverageGatePort.LoadBaseline(repoRoot);
        var restrictions = ExposureLimitsPort.BuildReasons(baseMap);
        var fixedMap = new Dictionary<(string, string), string>();
        var restrictedSet = new HashSet<(string, string)>();
        var dlcSet = new HashSet<(string, string)>();

        foreach (var kv in baseMap)
        {
            if (!Systems13.Contains(kv.Value.Domain)) continue;
            fixedMap[kv.Key] = kv.Value.Domain;
            if (restrictions.ContainsKey(kv.Key)) restrictedSet.Add(kv.Key);
            else if (CoverageGatePort.IsDlcExpansionField(kv.Key.Model, kv.Key.Field)) dlcSet.Add(kv.Key);
        }

        int cand = fixedMap.Count - restrictedSet.Count - dlcSet.Count;
        if (baseMap.Count != ExpectedBaselineAllOriginal || fixedMap.Count != ExpectedFixed2795 ||
            restrictedSet.Count != ExpectedRestricted193 || dlcSet.Count != ExpectedInactiveDlc158 ||
            cand != ExpectedCandidate2444)
        {
            throw new InvalidDataException($"Frozen denominator mismatch: all={baseMap.Count} fixed={fixedMap.Count} restricted={restrictedSet.Count} dlc={dlcSet.Count} cand={cand}");
        }
        return new DenominatorState(true, baseMap.Count, restrictedSet.Count, dlcSet.Count, fixedMap, restrictedSet, dlcSet);
    }

    private static Col1SchemaState ScanCol1AndSchema(string? repoRoot, List<string> warnings)
    {
        var state = new Col1SchemaState();
        if (repoRoot == null) return state;

        string routesJson = Path.Combine(repoRoot, "tools", "PlayerDataAudit", "native_route_sources.json");
        if (File.Exists(routesJson))
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(routesJson));
            if (doc.RootElement.TryGetProperty("Denominators", out var d) && d.ValueKind == JsonValueKind.Object)
            {
                state.NativeOrdersCount = ReadOptInt(d, "Order");
                state.NativeRequestsCount = ReadOptInt(d, "Request");
            }
        }

        string hostDir = Path.Combine(repoRoot, "src", "HumankindArena.Orchestrator", "bin", "Release", "net8.0");
        string bridgeDir = Path.Combine(repoRoot, "src", "HumankindLLMBridge", "bin", "Release", "net472");
        if (!File.Exists(Path.Combine(bridgeDir, "HumankindLLMBridge.dll")))
        {
            string? stageDir = Directory.EnumerateDirectories(repoRoot, "deploy_stage_v*")
                .OrderByDescending(p => Version.TryParse(Path.GetFileName(p).Substring("deploy_stage_v".Length), out var v) ? v : null)
                .FirstOrDefault(p => File.Exists(Path.Combine(p, "HumankindLLMBridge.dll")));
            if (stageDir != null) bridgeDir = stageDir;
        }

        string hostContracts = Path.Combine(hostDir, "HumankindArena.Contracts.dll");
        string bridgeContracts = Path.Combine(bridgeDir, "HumankindArena.Contracts.dll");
        string bridgeDll = Path.Combine(bridgeDir, "HumankindLLMBridge.dll");
        if (!File.Exists(hostContracts))
        {
            warnings.Add("Compiled HumankindArena.Contracts.dll not found; using baseline root/unique fallback for Col2 schema mapping and Col1=Unavailable.");
            return state;
        }
        bool hasBridge = File.Exists(bridgeDll);
        if (hasBridge && File.Exists(bridgeContracts))
        {
            if (!File.ReadAllBytes(hostContracts).AsSpan().SequenceEqual(File.ReadAllBytes(bridgeContracts)))
            {
                state.Col1Source = "UnavailableContractsMismatch";
                warnings.Add("Host and Bridge Contracts.dll differ; skipping Col1 Bridge IL scan.");
                hasBridge = false;
            }
        }

        using var dto = ModuleDefinition.ReadModule(hostContracts);
        var models = dto.Types.Where(t => t.IsClass && t.IsPublic && t.Namespace == "HumankindArena.Contracts")
            .ToDictionary(t => t.FullName, StringComparer.Ordinal);
        if (!models.TryGetValue(RootContractType, out var rootType))
        {
            warnings.Add("Root DTO EmpireCompleteHumanView not found in Contracts.dll.");
            return state;
        }

        var byFullType = new Dictionary<string, Dictionary<string, PropMeta>>(StringComparer.Ordinal);
        void Visit(TypeDefinition type, string domain)
        {
            if (byFullType.ContainsKey(type.FullName)) return;
            var map = byFullType[type.FullName] = new Dictionary<string, PropMeta>(StringComparer.Ordinal);
            foreach (var p in type.Properties.Where(pr => pr.GetMethod is { IsPublic: true, IsStatic: false }))
            {
                TypeReference item = p.PropertyType;
                bool repeated = item is ArrayType || item is GenericInstanceType { ElementType.Name: "List`1" };
                if (item is ArrayType arr) item = arr.ElementType;
                else if (item is GenericInstanceType g && repeated) item = g.GenericArguments[0];
                string grp = domain.Length == 0 ? p.Name : domain;
                bool hasChild = models.TryGetValue(item.FullName, out var child);
                bool isCollection = repeated || item.Name.StartsWith("Dictionary", StringComparison.Ordinal);
                var meta = new PropMeta(type.Name, p.Name, grp, hasChild ? child!.Name : null, repeated, isCollection);
                map[p.Name] = meta;
                state.Domains[(type.Name, p.Name)] = grp;
                if (hasChild && child != null)
                {
                    state.ChildModels[(type.Name, p.Name)] = new ChildModelInfo(child.Name, repeated);
                    Visit(child, grp);
                }
            }
        }
        Visit(rootType, string.Empty);
        state.SchemaSource = "ContractsDllExact";

        if (!hasBridge)
        {
            state.Col1Source = "UnavailableNoBridgeDll";
            return state;
        }

        using var bridgeMod = ModuleDefinition.ReadModule(bridgeDll);
        foreach (var type in bridgeMod.GetTypes())
        {
            string label = type.FullName.Split('/')[0].Split('.').Last();
            if (label.Contains("Test", StringComparison.Ordinal) ||
                label is "PlayerViewReplay" or "PlayerChangesReplay" or "LivePlayerAudit" or "Program" ||
                label.StartsWith("Cli", StringComparison.Ordinal))
                continue;
            foreach (var method in type.Methods.Where(m => m.HasBody))
            {
                foreach (var instr in method.Body.Instructions)
                {
                    if (instr.Operand is not MethodReference called ||
                        !byFullType.TryGetValue(called.DeclaringType.FullName, out var props) ||
                        called.Name.Length <= 4 ||
                        !props.TryGetValue(called.Name.Substring(4), out var pm))
                        continue;
                    bool isSet = called.Name.StartsWith("set_", StringComparison.Ordinal);
                    bool isGet = !isSet && called.Name.StartsWith("get_", StringComparison.Ordinal);
                    if (!isSet && !isGet) continue;
                    string via = label + "." + method.Name.Split('>').First().TrimStart('<');
                    var fk = (pm.Model, pm.Field);
                    if (isSet)
                        AddSite(state.BridgeDirectSets, fk, via);
                    else if (pm.IsCollection || pm.ChildShortName != null)
                        AddSite(state.BridgeReads, fk, via);
                }
            }
        }
        state.Col1Available = true;
        state.Col1Source = "BridgeIlScan";
        return state;
    }

    private static Dictionary<(string Model, string Field), FieldAccumulator> BuildFieldAccumulators(DenominatorState baseline, Col1SchemaState col1)
    {
        var map = new Dictionary<(string Model, string Field), FieldAccumulator>(baseline.Fixed2795.Count + 64);
        foreach (var kv in baseline.Fixed2795)
        {
            string bucket = baseline.Restricted.Contains(kv.Key) ? "RestrictedByPolicy193" :
                baseline.InactiveDlc.Contains(kv.Key) ? "InactiveDlc158" : "Candidate2444";
            map[kv.Key] = new FieldAccumulator(kv.Value, kv.Key.Model, kv.Key.Field, bucket);
        }
        foreach (var kv in col1.BridgeDirectSets)
        {
            if (!map.ContainsKey(kv.Key))
                map[kv.Key] = new FieldAccumulator(DomainOfFallback(col1, kv.Key.Model, kv.Key.Field), kv.Key.Model, kv.Key.Field, "OutOf2795");
        }
        return map;
    }

    private static Dictionary<string, (string Model, string Field)> BuildUniquePromptFieldIndex(DenominatorState baseline)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var target = new Dictionary<string, (string Model, string Field)>(StringComparer.Ordinal);
        foreach (var k in baseline.Fixed2795.Keys)
        {
            if (k.Field.Length < MinUniquePromptFieldLen || k.Field.Length > MaxUniquePromptFieldLen) continue;
            counts[k.Field] = counts.TryGetValue(k.Field, out int c) ? c + 1 : 1;
            target[k.Field] = k;
        }
        var unique = new Dictionary<string, (string Model, string Field)>(StringComparer.Ordinal);
        foreach (var kv in counts)
            if (kv.Value == 1) unique[kv.Key] = target[kv.Key];
        return unique;
    }

    private static List<FieldEvidenceRow> BuildFieldRows(
        Dictionary<(string Model, string Field), FieldAccumulator> accs,
        Col1SchemaState col1)
    {
        var rows = new List<FieldEvidenceRow>(accs.Count);
        foreach (var acc in accs.Values.OrderBy(a => a.Domain, StringComparer.Ordinal)
                     .ThenBy(a => a.Model, StringComparer.Ordinal)
                     .ThenBy(a => a.Field, StringComparer.Ordinal))
        {
            var fk = (acc.Model, acc.Field);
            bool hasDirectSet = col1.BridgeDirectSets.TryGetValue(fk, out var setSites) && setSites.Count > 0;
            bool hasRead = col1.BridgeReads.TryGetValue(fk, out var readSites) && readSites.Count > 0;
            bool col1Exists = col1.Col1Available && (hasDirectSet || hasRead);
            string col1Src = !col1.Col1Available ? col1.Col1Source :
                hasDirectSet ? "BridgeDirectSet" :
                hasRead ? "BridgeContainerAccess" : "NoBridgeWriteFound";
            var sites = new List<string>();
            if (hasDirectSet && setSites != null) sites.AddRange(setSites.Take(3));
            else if (hasRead && readSites != null) sites.AddRange(readSites.Take(3));

            rows.Add(new FieldEvidenceRow
            {
                Domain = acc.Domain,
                Model = acc.Model,
                Field = acc.Field,
                DenominatorBucket = acc.Bucket,
                Col1_NativeSourceExists = col1Exists,
                Col1Source = col1Src,
                Col1Sites = sites,
                Col2_SameVersionViewPopulated = acc.SameVerNonNullFrames.Count > 0,
                Col2FramesSeen = acc.SameVerSeenFrames.Count,
                Col2FramesNonNull = acc.SameVerNonNullFrames.Count,
                Col2FramesNonDefault = acc.SameVerNonDefaultFrames.Count,
                Col2ZeroFrames = acc.ZeroFrames.Count,
                Col2MinusOneFrames = acc.MinusOneFrames.Count,
                Col2TrueFrames = acc.TrueFrames.Count,
                Col2FalseFrames = acc.FalseFrames.Count,
                Col2NullFrames = acc.NullFrames.Count,
                Col2EmptyListFrames = acc.EmptyListFrames.Count,
                Col2CrossCohortFrames = acc.CrossCohortFrames,
                Col2FirstWitness = acc.FirstViewWitness,
                Col3_ModelReceivedInPromptOrTool = acc.RenderingHits > 0,
                Col3Confidence = acc.RenderingHits>0?"SeatOpeningAndWireDigest":acc.KeyOnlyHints > 0 ? "KeyOnlyNotProof" : "UnobservedOrAmbiguousKey",
                Col3WireHits = acc.RenderingHits, Col3KeyOnlyHints = acc.KeyOnlyHints,
                Col3FirstWitness = acc.FirstPromptWitness,
                Col4_ToolSelectable = acc.OfferedTools.Count>0,
                Col4Note = acc.OfferedTools.Count>0 ? "SameRequestMenuOnly:"+string.Join(",",acc.OfferedTools) : "NoVerifiedBinding",
                Col5_OrderAndResultAligned = acc.ReceiptHits > 0,
                Col5ReceiptHits = acc.ReceiptHits, Col5FirstWitness = acc.FirstReceiptWitness,
                ReadOnlyDeliveryCount=acc.ReadSources.Count, FirstReadOnlyDelivery=acc.FirstReadWitness,
                Col5Note = acc.Model=="OccupiedCityObservationDto" && acc.Field=="IsCaptured"
                    ? "ObservationOnlyNotAnOrder" : acc.ReceiptHits > 0 ? "BoundAppliedReceipt" :
                    (ReceiptLinkedModels.Contains(acc.Model) ? "NoVerifiedTypedReceipt" : "NoFieldLevelOrderReceiptLink")
            });
        }
        return rows;
    }

    private static RunParsedState ParseRunHeader(string runDir, string expectedRelease, List<string> warnings)
    {
        string runKey = Path.GetFileName(runDir);
        string manifestPath = Path.Combine(runDir, "match_manifest.json");
        string refPath = Path.Combine(runDir, "scenario_reference.json");

        string pluginVersion = string.Empty;
        string gameId = string.Empty;
        string loadId = string.Empty;
        string status = "Unknown";
        string bridgeMvid = string.Empty;
        string contractsMvid = string.Empty;
        string simMvid = string.Empty;
        string fingerprint = string.Empty;
        bool confirmedEnd = false;
        int? startTurn = null;
        int? lastTurn = null;
        int? seatCount = null;
        bool? manualBattles = null;
        bool? tacticalBattles = null;
        string decisionStamp="";

        if (File.Exists(manifestPath) && !ReceiptJson.IsLink(manifestPath))
        {
            using var doc = JsonDocument.Parse(ReadUtf8StripBom(manifestPath));
            var m = doc.RootElement;
            if (m.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{runKey}: match_manifest.json must be an object.");
            decisionStamp=DecisionStamp(m);
            string mRunId = ReadOptString(m, "RunId");
            if (!string.IsNullOrWhiteSpace(mRunId)) runKey = mRunId;
            pluginVersion = ReadOptString(m, "PluginVersion");
            gameId = ReadOptString(m, "GameId");
            loadId = ReadOptString(m, "LastLoadId");
            status = ReadOptString(m, "Status");
            confirmedEnd = ReadOptBool(m, "ConfirmedGameEnd") == true;
            startTurn = ReadOptInt(m, "FirstRecordedTurn");
            lastTurn = ReadOptInt(m, "LastRecordedTurn");
            seatCount = ReadOptInt(m, "NumberOfMajorEmpires");

            if (m.TryGetProperty("Build", out var b) && b.ValueKind == JsonValueKind.Object &&
                b.TryGetProperty("Game", out var g) && g.ValueKind == JsonValueKind.Object)
            {
                bridgeMvid = ReadOptString(g, "Bridge").ToLowerInvariant();
                contractsMvid = ReadOptString(g, "Contracts").ToLowerInvariant();
                simMvid = ReadOptString(g, "Simulation").ToLowerInvariant();
            }
            if (m.TryGetProperty("RedactedConfig", out var cfg) && cfg.ValueKind == JsonValueKind.Object)
            {
                // Allowlist strictly non-secret boolean flags. Never copy raw RedactedConfig!
                manualBattles = ReadOptBool(cfg, "RequireManualBattles");
                tacticalBattles = ReadOptBool(cfg, "EnableTacticalBattles");
            }
        }
        else
        {
            warnings.Add($"{runKey}: missing match_manifest.json.");
        }

        if (File.Exists(refPath) && !ReceiptJson.IsLink(refPath))
        {
            using var doc = JsonDocument.Parse(ReadUtf8StripBom(refPath));
            var r = doc.RootElement;
            if (r.ValueKind == JsonValueKind.Object)
            {
                string rg = ReadOptString(r, "GameId");
                string rl = ReadOptString(r, "LoadId");
                if (string.IsNullOrEmpty(gameId)) gameId = rg;
                else if (!string.IsNullOrEmpty(rg) && rg != gameId)
                    warnings.Add($"{runKey}: scenario_reference.GameId differs from match_manifest.GameId.");
                if (string.IsNullOrEmpty(loadId)) loadId = rl;
                else if (!string.IsNullOrEmpty(rl) && rl != loadId)
                    warnings.Add($"{runKey}: scenario_reference.LoadId differs from match_manifest.LoadId.");
                fingerprint = ReadOptString(r, "Fingerprint");
                if (!startTurn.HasValue) startTurn = ReadOptInt(r, "Turn");
                if (!manualBattles.HasValue) manualBattles = ReadOptBool(r, "RequireManualBattles");
                if (string.IsNullOrEmpty(bridgeMvid) && r.TryGetProperty("Build", out var rb) && rb.ValueKind == JsonValueKind.Object &&
                    rb.TryGetProperty("Game", out var rbg) && rbg.ValueKind == JsonValueKind.Object)
                {
                    bridgeMvid = ReadOptString(rbg, "Bridge").ToLowerInvariant();
                    contractsMvid = ReadOptString(rbg, "Contracts").ToLowerInvariant();
                    simMvid = ReadOptString(rbg, "Simulation").ToLowerInvariant();
                }
            }
        }

        if (string.IsNullOrEmpty(pluginVersion))
            pluginVersion = InferPluginVersionFromView(runDir);
        string verKey = string.IsNullOrEmpty(bridgeMvid) && string.IsNullOrEmpty(contractsMvid) && string.IsNullOrEmpty(simMvid)
            ? $"{(string.IsNullOrEmpty(pluginVersion) ? "unknown" : pluginVersion)}|no-build-stamp"
            : $"{(string.IsNullOrEmpty(pluginVersion) ? "unknown" : pluginVersion)}|{bridgeMvid}|{contractsMvid}|{simMvid}";
        string modeLabel = manualBattles == true ? "ManualAll" :
            manualBattles == false ? (tacticalBattles == true ? "TacticalMixed" : "AutoOrNonManual") : "Unknown";

        return new RunParsedState(runDir, runKey, pluginVersion, verKey, decisionStamp.Length==0?"":verKey+"|"+decisionStamp, gameId, loadId, fingerprint,
            status, modeLabel, confirmedEnd, startTurn, lastTurn, seatCount);
    }

    private static HashSet<string> DetermineSameVersionCohort(
        List<RunParsedState> entries,
        string expectedRelease,
        (string Version, string Bridge, string Contracts)? localBuild,
        List<string> warnings,
        out string targetVersionKey,
        out bool mixedCohorts,
        out bool cohortAmbiguous)
    {
        var distinctKeys = entries.Select(e => e.VersionKey).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToList();
        mixedCohorts = distinctKeys.Count > 1;
        cohortAmbiguous = false;

        if (localBuild.HasValue)
        {
            string prefix = $"{localBuild.Value.Version}|{localBuild.Value.Bridge}|{localBuild.Value.Contracts}|";
            var matchedKeys = distinctKeys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList();
            if (matchedKeys.Count == 1)
            {
                targetVersionKey = matchedKeys[0];
                if (mixedCohorts)
                    warnings.Add($"Mixed build cohorts detected; non-matching runs isolated from SameVersionLiveObserved (target={targetVersionKey}).");
                return entries.Where(e => e.VersionKey == matchedKeys[0]).Select(e => e.RunKey).ToHashSet(StringComparer.Ordinal);
            }
        }

        var releaseMatchingKeys = entries.Where(e => e.PluginVersion == expectedRelease)
            .Select(e => e.VersionKey).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (releaseMatchingKeys.Count == 1)
        {
            targetVersionKey = releaseMatchingKeys[0];
            if (mixedCohorts)
                warnings.Add($"Mixed build cohorts detected; non-matching runs isolated from SameVersionLiveObserved (target={targetVersionKey}).");
            return entries.Where(e => e.VersionKey == releaseMatchingKeys[0]).Select(e => e.RunKey).ToHashSet(StringComparer.Ordinal);
        }

        if (releaseMatchingKeys.Count > 1)
        {
            cohortAmbiguous = true;
            targetVersionKey = string.Empty;
            warnings.Add("Multiple distinct Build MVID cohorts share PluginVersion " + expectedRelease + "; SameVersionLiveObserved left empty to prevent cross-build mixing.");
            return new HashSet<string>(StringComparer.Ordinal);
        }

        targetVersionKey = string.Empty;
        warnings.Add("No runs matched expected PluginVersion " + expectedRelease + "; all runs isolated in CrossCohortHistoricalObserved.");
        return new HashSet<string>(StringComparer.Ordinal);
    }

    private static (string Version, string Bridge, string Contracts)? TryReadLocalBuildKey(string? repoRoot)
    {
        if (repoRoot == null) return null;
        string hostContracts = Path.Combine(repoRoot, "src", "HumankindArena.Orchestrator", "bin", "Release", "net8.0", "HumankindArena.Contracts.dll");
        string bridgeDll = Path.Combine(repoRoot, "src", "HumankindLLMBridge", "bin", "Release", "net472", "HumankindLLMBridge.dll");
        if (!File.Exists(hostContracts) || !File.Exists(bridgeDll)) return null;
        try
        {
            using var cMod = ModuleDefinition.ReadModule(hostContracts);
            using var bMod = ModuleDefinition.ReadModule(bridgeDll);
            string ver = ResolveExpectedRelease(repoRoot);
            return (ver, bMod.Mvid.ToString("N").ToLowerInvariant(), cMod.Mvid.ToString("N").ToLowerInvariant());
        }
        catch (Exception ex) when (ex is IOException or BadImageFormatException or InvalidDataException)
        {
            return null;
        }
    }

    private static (string Compact, string Full) BuildSeatModelPattern(int? seatCount, Dictionary<int, SortedSet<string>> seatModels)
    {
        int maxSeat = seatModels.Count > 0 ? seatModels.Keys.Max() : -1;
        int n = Math.Max(seatCount ?? 0, maxSeat + 1);
        if (n <= 0) return ("none", "none");
        var compact = new StringBuilder();
        var fullParts = new List<string>(n);
        for (int s = 0; s < n; s++)
        {
            if (!seatModels.TryGetValue(s, out var models) || models.Count == 0)
            {
                compact.Append('-');
                fullParts.Add($"{s}:-");
            }
            else if (models.Count == 1)
            {
                string m = models.First();
                compact.Append(char.ToUpperInvariant(m[0]));
                fullParts.Add($"{s}:{m}");
            }
            else
            {
                compact.Append('(').Append(string.Join("+", models.Select(m => char.ToUpperInvariant(m[0]).ToString(CultureInfo.InvariantCulture)))).Append(')');
                fullParts.Add($"{s}:{string.Join("+", models)}");
            }
        }
        return (compact.ToString(), string.Join("|", fullParts));
    }

    private static string InferPluginVersionFromView(string runDir)
    {
        string turnsDir = Path.Combine(runDir, "turns");
        if (!Directory.Exists(turnsDir)) return string.Empty;
        string? first = EnumerateSafeFiles(turnsDir, "human_view.json.gz").FirstOrDefault();
        if (first == null) return string.Empty;
        byte[] gz = File.ReadAllBytes(first);
        if (gz.Length == 0 || gz.Length > MaxCompressedViewBytes) return string.Empty;
        byte[] raw = DecompressBounded(gz, MaxDecompressedViewBytes, first);
        using var doc = JsonDocument.Parse(raw);
        if (doc.RootElement.ValueKind == JsonValueKind.Object &&
            doc.RootElement.TryGetProperty("Meta", out var m) && m.ValueKind == JsonValueKind.Object)
            return ReadOptString(m, "BridgeVersion");
        return string.Empty;
    }

    private static string? ResolveRepoRoot(string? explicitRoot, IReadOnlyList<string> runDirs)
    {
        var starts = new List<string>();
        if (!string.IsNullOrWhiteSpace(explicitRoot)) starts.Add(Path.GetFullPath(explicitRoot));
        starts.Add(Directory.GetCurrentDirectory());
        starts.Add(AppContext.BaseDirectory);
        foreach (string d in runDirs) starts.Add(d);

        foreach (string start in starts)
        {
            string? cur = Path.GetFullPath(start);
            for (int depth = 0; depth < 8 && !string.IsNullOrEmpty(cur); depth++)
            {
                if (File.Exists(Path.Combine(cur, "tools", "PlayerDataAudit", "baseline-0618.csv")))
                    return cur;
                cur = Path.GetDirectoryName(cur);
            }
        }
        return null;
    }

    private static string ResolveExpectedRelease(string? repoRoot)
    {
        if (repoRoot != null)
        {
            string props = Path.Combine(repoRoot, "Directory.Build.props");
            if (File.Exists(props)) return CoverageGatePort.ReadReleaseVersion(repoRoot);
        }
        return ArenaRelease.Current;
    }

    private static List<string> EnumerateSafeFiles(string root, string pattern)
    {
        var result = new List<string>();
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            if (ReceiptJson.IsLink(dir)) continue;
            foreach (string sub in Directory.EnumerateDirectories(dir).OrderBy(d => d, StringComparer.Ordinal))
                if (!ReceiptJson.IsLink(sub)) stack.Push(sub);
            foreach (string f in Directory.EnumerateFiles(dir, pattern))
                if (!ReceiptJson.IsLink(f)) result.Add(f);
        }
        result.Sort(StringComparer.Ordinal);
        return result;
    }

    private static IEnumerable<string> ReadJsonLinesStreaming(string path)
    {
        if (ReceiptJson.IsLink(path))
            throw new InvalidDataException("Reparse-point JSONL rejected: " + path);
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = new StreamReader(fs, Utf8StrictNoBom, detectEncodingFromByteOrderMarks: true);
        int lineNo = 0;
        while (reader.ReadLine() is { } raw)
        {
            lineNo++;
            string line = lineNo == 1 && raw.Length > 0 && raw[0] == '\uFEFF' ? raw.Substring(1) : raw;
            if (string.IsNullOrWhiteSpace(line)) continue;
            yield return line;
        }
    }

    private static string ReadUtf8StripBom(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        int off = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        return Utf8StrictNoBom.GetString(bytes, off, bytes.Length - off);
    }

    private static byte[] DecompressBounded(byte[] gzBytes, long maxBytes, string label)
    {
        using var input = new MemoryStream(gzBytes);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        byte[] buf = new byte[65536];
        long total = 0;
        int read;
        while ((read = gzip.Read(buf, 0, buf.Length)) > 0)
        {
            total += read;
            if (total > maxBytes)
                throw new InvalidDataException($"Decompressed human_view exceeded cap ({maxBytes}) at {label}");
            output.Write(buf, 0, read);
        }
        return output.ToArray();
    }

    private static (int Turn, int Seat) ParseTurnSeatFromRelativePath(string rel)
    {
        int turn = -1, seat = -1;
        foreach (string part in rel.Split('/'))
        {
            if (part.StartsWith("turn_", StringComparison.Ordinal) && int.TryParse(part.Substring(5), NumberStyles.None, CultureInfo.InvariantCulture, out int t))
                turn = t;
            else if (part.StartsWith("empire_", StringComparison.Ordinal) && int.TryParse(part.Substring(7), NumberStyles.None, CultureInfo.InvariantCulture, out int s))
                seat = s;
        }
        return (turn, seat);
    }

    private static string NormalizeRelPath(string rel) => rel.Replace('\\', '/');
    private static string DomainOfFallback(Col1SchemaState col1, string model, string field) =>
        col1.Domains.TryGetValue((model, field), out var d) ? d : "OutOf2795";
    private static void AddSite(Dictionary<(string, string), SortedSet<string>> map, (string, string) key, string site)
    {
        if (!map.TryGetValue(key, out var set)) map[key] = set = new SortedSet<string>(StringComparer.Ordinal);
        set.Add(site);
    }
    private static ToolAccumulator GetOrAddTool(Dictionary<string, ToolAccumulator> map, string name)
    {
        if (!map.TryGetValue(name, out var ta)) map[name] = ta = new ToolAccumulator(name);
        return ta;
    }
    private static bool IsHex64(string s)
    {
        if (s.Length != 64) return false;
        foreach (char c in s)
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                return false;
        return true;
    }

    private static string ReadOptString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String ? (el.GetString() ?? string.Empty) : string.Empty;
    private static int? ReadOptInt(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int v) ? v : null;
    private static long? ReadOptLong(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out long v) ? v : null;
    private static bool? ReadOptBool(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind is JsonValueKind.True or JsonValueKind.False ? el.GetBoolean() : null;
    private static int ReadRequiredInt(JsonElement obj, string prop, string ctx)
    {
        int? val = ReadOptInt(obj, prop);
        if (!val.HasValue) throw new InvalidDataException($"Missing integer '{prop}' at {ctx}");
        return val.Value;
    }

    private static string SerializePureLf(object obj) =>
        JsonSerializer.Serialize(obj, WriteOpts).Replace("\r\n", "\n").Replace("\r", "\n") + "\n";

    private static void WriteFileAtomicLf(string path, string content)
    {
        string tmpPath = path + ".tmp." + Guid.NewGuid().ToString("N");
        File.WriteAllText(tmpPath, content, Utf8NoBom);
        File.Move(tmpPath, path, overwrite: true);
    }

    private static string CreateSyntheticRun(
        string parent, string runName, string gameId, string loadId, string pluginVer,
        string bridgeMvid, string contractsMvid, string simMvid, string[] models,
        (int Seat, int Turn, int Era)[] eras, string includeSecret,
        bool includeBrokenHash, bool includeUnjoinedAction, bool includeOrderRowsMismatch,
        bool includeExtraFieldPopulated, bool includeZeroFalseNullView)
    {
        string dir = Path.Combine(parent, runName);
        Directory.CreateDirectory(dir);
        string manifest = SerializePureLf(new
        {
            RunId = runName,
            Status = "Completed",
            GameId = gameId,
            LastLoadId = loadId,
            PluginVersion = pluginVer,
            ConfirmedGameEnd = false,
            FirstRecordedTurn = eras.Min(x => x.Turn),
            LastRecordedTurn = eras.Max(x => x.Turn),
            NumberOfMajorEmpires = models.Length,
            ApiKey = string.IsNullOrEmpty(includeSecret) ? null : includeSecret,
            Build = new { Game = new { Bridge = bridgeMvid, Contracts = contractsMvid, Simulation = simMvid }, Contracts = contractsMvid, Host = new string('e', 32), Client = new string('f', 32), ManualsSha256=new string('3',64) },
            SystemPromptSha256=new string('4',64), ToolCatalogSha256=new string('5',64),
            RedactedConfig = new { RequireManualBattles = true, EnableTacticalBattles = true }
        });
        WriteFileAtomicLf(Path.Combine(dir, "match_manifest.json"), manifest);

        const string moveArgs = """{"armyId":"44","x":3,"y":2}""";
        const string receipt = "89998999899989998999899989998999";
        var first = eras[0];
        string tcId = $"tc_{runName}_{first.Seat}_{first.Turn}";
        var llmLines = new List<string>();
        for(int i=0;i<=eras.Length;i++)
        {
            bool followup=i==eras.Length;
            var (seat,turn,era) = followup ? first : eras[i];
            long seq=i+1;
            var messages=new List<object> { new { role="system",content="Player rules." },
                new { role="user",content="{\"AnimismReligionIndex\":0}" } };
            if (followup)
            {
                messages.Add(new { role="assistant",content=includeSecret,
                    tool_calls=new[]{new{id=tcId,type="function",function=new{name="move_army",arguments=moveArgs}}}});
                messages.Add(new { role="tool",tool_call_id=tcId,content="{\"ok\":true}" });
            }
            string payload=SerializePureLf(new
            {
                model=models[seat],stream=false,
                tools=new[]{new{type="function",function=new{name="move_army"}},
                    new{type="function",function=new{name="unused_tool"}}}, messages
            });
            string reqFull=Path.Combine(dir,"turns",$"turn_{turn:D4}",$"empire_{seat}",$"call_{seq:D2}_request.json");
            Directory.CreateDirectory(Path.GetDirectoryName(reqFull)!);
            WriteFileAtomicLf(reqFull,payload);
            llmLines.Add(JsonSerializer.Serialize(new
            {
                CallSequence=seq,Turn=turn,EmpireIndex=seat,EraIndex=era,Round=followup?2:1,SubPhaseIndex=1,PhaseKind="Interactive",
                Succeeded=true,ParseSucceeded=true,WireMatches=true,HttpStatusCode=200,SseChunkCount=0,
                RequestSha256=Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(payload))),
                ReturnedToolDigests=i==0?new[]{ToolDigest(tcId,"move_army",moveArgs)}:Array.Empty<string>(),
                RequestedModel=models[seat],ServedModel=models[seat],TotalTokens=1000+i*50,StreamRequested=false,
                ParallelToolCallsWireSent=false,PromptSectionChars=new Dictionary<string,int>{{"Religion",120}},
                ActiveTools=new[]{"move_army","unused_tool","metadata_only"},
                ExcludedTools=new Dictionary<string,string>{{"steal_trade","NoEligibleTarget"}}
            }));
        }
        WriteFileAtomicLf(Path.Combine(dir,"llm_calls.jsonl"),string.Join("\n",llmLines)+"\n");
        WriteFileAtomicLf(Path.Combine(dir,"tool_calls.jsonl"),
            JsonSerializer.Serialize(new
            {
                Turn=first.Turn,EmpireIndex=first.Seat,ToolCallId=tcId,ToolName="move_army",Succeeded=true,
                ReceiptId=receipt,Round=1,ProviderCallSequence=1,ArgumentsJson=moveArgs,PendingVerification=false,VerifiedActions=1,
                OrderRows=includeOrderRowsMismatch?3:(includeUnjoinedAction?1:2)
            })+"\n");
        string prev = GenesisHash;
        var actionLines = new List<string>();
        void AddAction(object row, bool tamperHash)
        {
            string raw = JsonSerializer.Serialize(row);
            using var d = JsonDocument.Parse(raw);
            string digest = ComputeCanonicalHashExcluding(d.RootElement, "Hash");
            var obj = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var p in d.RootElement.EnumerateObject())
                obj[p.Name] = JsonSerializer.Deserialize<object>(p.Value.GetRawText());
            obj["Hash"] = tamperHash ? new string('9', 64) : digest;
            actionLines.Add(JsonSerializer.Serialize(obj));
            prev = digest;
        }
        AddAction(new { Turn = first.Turn, EmpireIndex = first.Seat, ToolCallId = tcId, ActionId=tcId, ReceiptId=receipt, Round=1, SubPhaseIndex=1, Parameters=new{armyGuid="44",tileIndex="23"}, PostOrderResponse="Valid", PostOrderResponseValue=1, ValidationFrame=201, ActionType = "move_army", OrderType = "OrderGoTo", confirmedFields = new[]{"ReligionCompleteState.AnimismReligionIndex"}, Outcome = "Applied", Succeeded = true, IsTimeout = false, OrderResponse = "Valid", PhaseKind = "Interactive", PrevHash = prev }, includeBrokenHash);
        AddAction(new { Turn = first.Turn, EmpireIndex = first.Seat, ToolCallId = includeUnjoinedAction ? "tc_missing_id" : tcId, ReceiptId=receipt, ActionType = "move_army", OrderType = "OrderGoTo", Outcome = "PendingOrUnverified", Succeeded = false, IsTimeout = true, OrderResponse = "PendingUnverified", PhaseKind = "Interactive", PrevHash = prev }, false);
        AddAction(new { Turn = first.Turn, EmpireIndex = first.Seat, ToolCallId = "", ActionType = "end_turn", OrderType = "OrderEmpireReady", Outcome = "TurnControl", Succeeded = true, IsTimeout = false, OrderResponse = "Valid", PhaseKind = "BarrierRelease", PrevHash = prev }, false);
        WriteFileAtomicLf(Path.Combine(dir, "action_audit.jsonl"), string.Join("\n", actionLines) + "\n");

        // Write a minimal human_view.json.gz for Col2 test
        string viewDir = Path.Combine(dir, "turns", $"turn_{first.Turn:D4}", $"empire_{first.Seat}");
        Directory.CreateDirectory(viewDir);
        string viewJson = includeZeroFalseNullView
            ? JsonSerializer.Serialize(new
            {
                Meta = new { GameId = gameId, LoadId = loadId, Turn = first.Turn, EmpireIndex = first.Seat, SandboxFrame = 100, BridgeVersion = pluginVer, IsAlive = false },
                Religion = new { AnimismReligionIndex = 0, AtheistReligionIndex = 1, AvailableReligionAffinityNames = Array.Empty<string>() }
            })
            : JsonSerializer.Serialize(new
            {
                Meta = new { GameId = gameId, LoadId = loadId, Turn = first.Turn, EmpireIndex = first.Seat, SandboxFrame = 200, BridgeVersion = pluginVer, IsAlive = true },
                Religion = includeExtraFieldPopulated ? (object)new { EmpireDioceseCount = 7 } : null
            });
        byte[] viewRaw = Utf8NoBom.GetBytes(viewJson);
        using var gzStream = File.Create(Path.Combine(viewDir, "human_view.json.gz"));
        using (var gz = new GZipStream(gzStream, CompressionLevel.Fastest))
            gz.Write(viewRaw, 0, viewRaw.Length);

        return dir;
    }

    private sealed record DenominatorState(
        bool Loaded, int AllOriginalCount, int RestrictedCount, int InactiveDlcCount,
        Dictionary<(string Model, string Field), string> Fixed2795,
        HashSet<(string Model, string Field)> Restricted,
        HashSet<(string Model, string Field)> InactiveDlc);

    private sealed record PropMeta(string Model, string Field, string Domain, string? ChildShortName, bool Repeated, bool IsCollection);
    private sealed record ChildModelInfo(string ChildShortName, bool Repeated);

    public sealed record PerSeatModelCallRow(string Model, int Seat, long Calls, long Succeeded, long TotalTokens);
    private sealed record RunParsedState(
        string RunDir, string RunKey, string PluginVersion, string VersionKey, string DecisionVersionKey,
        string GameId, string LoadId, string ScenarioFingerprint, string Status,
        string ModeLabel, bool ConfirmedGameEnd, int? StartTurn, int? LastTurn, int? NumberOfMajorEmpires)
    {
        public OpeningEvidence Trace {get;}=new();
    }

    private sealed class Col1SchemaState
    {
        public bool Col1Available;
        public string Col1Source = "UnavailableNoBridgeDll";
        public string SchemaSource = "UnavailableNoContractsDll";
        public int? NativeOrdersCount;
        public int? NativeRequestsCount;
        public Dictionary<(string Model, string Field), string> Domains = new();
        public Dictionary<(string Model, string Field), ChildModelInfo> ChildModels = new();
        public Dictionary<(string Model, string Field), SortedSet<string>> BridgeDirectSets = new();
        public Dictionary<(string Model, string Field), SortedSet<string>> BridgeReads = new();
    }

    private sealed class FieldAccumulator
    {
        public readonly string Domain, Model, Field, Bucket;
        public readonly HashSet<string> SameVerSeenFrames = new(StringComparer.Ordinal);
        public readonly HashSet<string> SameVerNonNullFrames = new(StringComparer.Ordinal);
        public readonly HashSet<string> SameVerNonDefaultFrames = new(StringComparer.Ordinal);
        public readonly HashSet<string> ZeroFrames = new(StringComparer.Ordinal);
        public readonly HashSet<string> MinusOneFrames = new(StringComparer.Ordinal);
        public readonly HashSet<string> TrueFrames = new(StringComparer.Ordinal);
        public readonly HashSet<string> FalseFrames = new(StringComparer.Ordinal);
        public readonly HashSet<string> NullFrames = new(StringComparer.Ordinal);
        public readonly HashSet<string> EmptyListFrames = new(StringComparer.Ordinal);
        public int CrossCohortFrames;
        public int PromptKeyHits;
        public int RenderingHits, KeyOnlyHints;
        public SortedSet<string> OfferedTools {get;}=new(StringComparer.Ordinal);
        public int ReceiptHits;
        public HashSet<(string Run,long Source,string Id)> ReadSources {get;}=new();
        public EvidenceWitness? FirstReadWitness;
        public EvidenceWitness? FirstViewWitness;
        public EvidenceWitness? FirstPromptWitness, FirstReceiptWitness;

        public FieldAccumulator(string domain, string model, string field, string bucket)
        {
            Domain = domain; Model = model; Field = field; Bucket = bucket;
        }

        public void RecordSameVersionView(string frameToken, bool isNull, bool isZero, bool isMinusOne, bool isTrue, bool isFalse, bool isEmptyArr, bool isNonDefault, EvidenceWitness witness)
        {
            SameVerSeenFrames.Add(frameToken);
            if (isNull) NullFrames.Add(frameToken);
            else
            {
                SameVerNonNullFrames.Add(frameToken);
                if (FirstViewWitness == null) FirstViewWitness = witness;
            }
            if (isZero) ZeroFrames.Add(frameToken);
            if (isMinusOne) MinusOneFrames.Add(frameToken);
            if (isTrue) TrueFrames.Add(frameToken);
            if (isFalse) FalseFrames.Add(frameToken);
            if (isEmptyArr) EmptyListFrames.Add(frameToken);
            if (isNonDefault) SameVerNonDefaultFrames.Add(frameToken);
        }

        public void RecordPromptKeyHit(EvidenceWitness witness)
        {
            PromptKeyHits++;
            if (FirstPromptWitness == null) FirstPromptWitness = witness;
        }

        public void RecordReceiptHit(EvidenceWitness witness)
        {
            ReceiptHits++;
            FirstReceiptWitness ??= witness;
        }
    }

    private sealed class ToolAccumulator
    {
        public readonly string ToolName;
        public long CallsOffered;
        public long WireToolsDeclaredCount;
        public long ToolResultDeliveredCount;
        public long InvokedCount;
        public long InvokedSucceededCount;
        public long InvokedRejectedCount;
        public long AlignedAppliedOrders;
        public long PendingOrders;
        public long RejectedOrders;
        public readonly HashSet<int> SeatsOffered = new();
        public readonly HashSet<(string Run, int Turn)> TurnsOffered = new();
        public readonly SortedDictionary<string, int> ExcludedReasons = new(StringComparer.Ordinal);
        public readonly SortedDictionary<string, int> ErrorCodes = new(StringComparer.Ordinal);
        public readonly SortedSet<string> LinkedOrderTypes = new(StringComparer.Ordinal);
        public readonly SortedSet<string> LinkedActionTypes = new(StringComparer.Ordinal);
        public EvidenceWitness? FirstWitness;

        public ToolAccumulator(string toolName) { ToolName = toolName; }

        public ToolEvidenceRow ToRow() => new()
        {
            ToolName = ToolName,
            Col4_ToolSelectable = WireToolsDeclaredCount > 0,
            Col3_ToolResultDelivered = ToolResultDeliveredCount > 0,
            Col5_OrderAndResultAligned = AlignedAppliedOrders > 0,
            CallsOffered = CallsOffered,
            WireToolsDeclaredCount = WireToolsDeclaredCount,
            ToolResultDeliveredCount = ToolResultDeliveredCount,
            InvokedCount = InvokedCount,
            InvokedSucceededCount = InvokedSucceededCount,
            InvokedRejectedCount = InvokedRejectedCount,
            AlignedAppliedOrders = AlignedAppliedOrders,
            PendingOrders = PendingOrders,
            RejectedOrders = RejectedOrders,
            DistinctSeatsOffered = SeatsOffered.Count,
            DistinctTurnsOffered = TurnsOffered.Count,
            ExcludedReasons = new Dictionary<string, int>(ExcludedReasons, StringComparer.Ordinal),
            ErrorCodes = new Dictionary<string, int>(ErrorCodes, StringComparer.Ordinal),
            LinkedOrderTypes = LinkedOrderTypes.ToList(),
            LinkedActionTypes = LinkedActionTypes.ToList(),
            FirstWitness = FirstWitness
        };
    }

    private sealed class OrderAccumulator
    {
        public readonly string OrderType;
        public long TotalRows;
        public long AlignedAppliedCount;
        public long BarrierAppliedCount;
        public long UnjoinedAppliedCount;
        public long PendingCount;
        public long RejectedCount;
        public long TurnControlCount;
        public long MetaCount;
        public long UnjoinedToolCallIdCount;
        public readonly SortedSet<string> LinkedToolNames = new(StringComparer.Ordinal);
        public readonly SortedSet<string> LinkedActionTypes = new(StringComparer.Ordinal);
        public EvidenceWitness? FirstWitness;

        public OrderAccumulator(string orderType) { OrderType = orderType; }

        public OrderEvidenceRow ToRow()
        {
            string status = AlignedAppliedCount > 0 ? (PendingCount > 0 || UnjoinedToolCallIdCount > 0 ? "AlignedWithPendingOrUnjoined" : "Aligned") :
                PendingCount > 0 ? "PendingOnly" :
                RejectedCount > 0 ? "RejectedOnly" :
                TurnControlCount > 0 ? "TurnControlOnly" :
                MetaCount > 0 ? "MetaOnly" :
                BarrierAppliedCount > 0 ? "BarrierOnly" :
                UnjoinedAppliedCount > 0 ? "UnjoinedOnly" : "Unobserved";
            return new OrderEvidenceRow
            {
                OrderType = OrderType,
                Col5_OrderAndResultAligned = AlignedAppliedCount > 0,
                AlignmentStatus = status,
                TotalRows = TotalRows,
                AlignedAppliedCount = AlignedAppliedCount,
                BarrierAppliedCount = BarrierAppliedCount,
                UnjoinedAppliedCount = UnjoinedAppliedCount,
                PendingCount = PendingCount,
                RejectedCount = RejectedCount,
                TurnControlCount = TurnControlCount,
                MetaCount = MetaCount,
                UnjoinedToolCallIdCount = UnjoinedToolCallIdCount,
                LinkedToolNames = LinkedToolNames.ToList(),
                LinkedActionTypes = LinkedActionTypes.ToList(),
                FirstWitness = FirstWitness
            };
        }
    }

    private sealed class CohortAccumulator
    {
        public readonly string VersionKey, PluginVersion;
        public readonly bool Included;
        public int RunCount;
        public int DistinctFrames;
        public readonly List<string> RunIds = new();
        public CohortAccumulator(string versionKey, string pluginVersion, bool included)
        {
            VersionKey = versionKey; PluginVersion = pluginVersion; Included = included;
        }
    }

    private sealed class PatternAccumulator
    {
        public readonly string Pattern;
        public int Runs;
        public long Calls;
        public int SeatTurns;
        public readonly HashSet<string> GameIds = new(StringComparer.Ordinal);
        public readonly HashSet<string> LoadIds = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> FullPatterns = new(StringComparer.Ordinal);
        public readonly List<string> RunIds = new();
        public PatternAccumulator(string pattern) { Pattern = pattern; }
    }

    private sealed class SeatModelAccumulator
    {
        public readonly string Model;
        public readonly int Seat;
        public readonly HashSet<string> RunKeys = new(StringComparer.Ordinal);
        public long Calls, Succeeded, TotalTokens;
        public SeatModelAccumulator(string model, int seat) { Model = model; Seat = seat; }
    }

    public sealed record EvidenceWitness(string RunId, int Turn, int EmpireIndex, int? SandboxFrame, long? CallSequence, string SourcePath);

    public sealed class FiveColumnLedgerReport
    {
        public string Schema { get; set; } = SchemaId;
        public DateTimeOffset GeneratedAtUtc { get; set; }
        public string ExpectedReleaseVersion { get; set; } = string.Empty;
        public string TargetVersionKey { get; set; } = string.Empty;
        public string TargetDecisionVersionKey { get; set; } = string.Empty;
        public int ModelEvidenceRunCount { get; set; }
        public bool RepoRootFound { get; set; }
        public bool DenominatorLoadedFromBaseline { get; set; }
        public string SchemaSource { get; set; } = string.Empty;
        public string Col1Source { get; set; } = string.Empty;
        public bool MixedBuildCohorts { get; set; }
        public bool SameVersionCohortAmbiguous { get; set; }
        public List<string> Warnings { get; set; } = new();
        public DenominatorBlock Denominators { get; set; } = new();
        public FiveColumnSummaryBlock SameVersionLiveObserved { get; set; } = new();
        public CrossCohortBlock CrossCohortHistoricalObserved { get; set; } = new();
        public Dictionary<string, CohortSummary> ByBuildCohort { get; set; } = new(StringComparer.Ordinal);
        public DiversityMetrics DiversityF11 { get; set; } = new();
        public List<RunScanSummary> Runs { get; set; } = new();
        public List<ToolEvidenceRow> ToolLedger { get; set; } = new();
        public List<OrderEvidenceRow> OrderLedger { get; set; } = new();
        public List<FieldEvidenceRow> FieldLedger { get; set; } = new();
    }

    public sealed class DenominatorBlock
    {
        public int BaselineAllOriginal3011 { get; set; }
        public int Fixed2795 { get; set; }
        public int RestrictedByPolicy193 { get; set; }
        public int InactiveDlc158 { get; set; }
        public int Candidate2444 { get; set; }
        public int? NativeOrders313 { get; set; }
        public int? NativeRequests98 { get; set; }
        public int OutOf2795ObservedExtra { get; set; }
    }

    public sealed class ColumnCountPair
    {
        public int Candidate2444 { get; set; }
        public int Fixed2795 { get; set; }
        public int Candidate2444Denom { get; set; }
        public int Fixed2795Denom { get; set; }
        public bool Available { get; set; }
    }

    public sealed class ToolAndFieldCount
    {
        public int ToolsSelectable { get; set; }
        public int ToolsTotalObserved { get; set; }
        public int FieldBoundCandidate2444 { get; set; }
        public string FieldBoundNote { get; set; } = string.Empty;
    }

    public sealed class OrderAndFieldCount
    {
        public int AlignedOrderTypes { get; set; }
        public int OrderTypesObserved { get; set; }
        public int AlignedToolNames { get; set; }
        public int FieldBoundCandidate2444 { get; set; }
        public long AlignedAppliedOrders { get; set; }
        public long PendingOrders { get; set; }
        public long RejectedOrders { get; set; }
        public long TurnControlOrders { get; set; }
        public long MetaOrders { get; set; }
        public long UnjoinedToolCallIds { get; set; }
        public long MissingToolCallIds { get; set; }
        public long OrderRowsMismatches { get; set; }
    }

    public sealed class FiveColumnSummaryBlock
    {
        public string CohortVersionKey { get; set; } = string.Empty;
        public int RunCount { get; set; }
        public long FramesScanned { get; set; }
        public int DistinctFrames { get; set; }
        public ColumnCountPair Col1_NativeSourceExists { get; set; } = new();
        public ColumnCountPair Col2_SameVersionViewPopulated { get; set; } = new();
        public ColumnCountPair Col3_ModelReceivedInPromptOrTool { get; set; } = new();
        public ToolAndFieldCount Col4_ToolSelectable { get; set; } = new();
        public OrderAndFieldCount Col5_OrderAndResultAligned { get; set; } = new();
        public int Candidate2444OnlyZeroFalseOrEmpty { get; set; }
        public int Candidate2444NullOnly { get; set; }
        public long WireRequestsScanned { get; set; }
        public long ToolResultMessagesDelivered { get; set; }
        public long PromptSectionsObservedRuns { get; set; }
    }

    public sealed class CrossCohortBlock
    {
        public int RunCount { get; set; }
        public List<string> RunIds { get; set; } = new();
        public int Candidate2444ViewPopulated { get; set; }
        public int Fixed2795ViewPopulated { get; set; }
        public string Note { get; set; } = string.Empty;
    }

    public sealed class CohortSummary
    {
        public string PluginVersion { get; set; } = string.Empty;
        public int RunCount { get; set; }
        public bool IncludedInSameVersionLiveObserved { get; set; }
        public int DistinctFrames { get; set; }
        public List<string> RunIds { get; set; } = new();
    }

    public sealed class DiversityMetrics
    {
        public int DistinctGameIds { get; set; }
        public int DistinctLoadIds { get; set; }
        public int DistinctScenarioFingerprints { get; set; }
        public int DistinctGameIdsWithLlmCalls { get; set; }
        public int DistinctLoadIdsWithLlmCalls { get; set; }
        public int TotalRuns { get; set; }
        public int TotalDistinctSeatTurns { get; set; }
        public Dictionary<string, int> SeatTurnsByEraIndex { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, long> CallsByEraIndex { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, int> DistinctRunsByEraIndex { get; set; } = new(StringComparer.Ordinal);
        public long OutOfRangeEraCalls { get; set; }
        public int OutOfRangeEraSeatTurns { get; set; }
        public Dictionary<string, SeatModelPatternEntry> BySeatModelPattern { get; set; } = new(StringComparer.Ordinal);
        public List<SeatModelStat> BySeatModel { get; set; } = new();
        public Dictionary<string, int> StartTurnDistribution { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, int> ModeDistribution { get; set; } = new(StringComparer.Ordinal);
        public List<string> GameIds { get; set; } = new();
        public List<string> LoadIds { get; set; } = new();
    }

    public sealed class SeatModelPatternEntry
    {
        public string Pattern { get; set; } = string.Empty;
        public int Runs { get; set; }
        public int DistinctGameIds { get; set; }
        public int DistinctLoadIds { get; set; }
        public int SeatTurns { get; set; }
        public long Calls { get; set; }
        public Dictionary<string, int> FullPatterns { get; set; } = new(StringComparer.Ordinal);
        public List<string> RunIds { get; set; } = new();
    }

    public sealed class SeatModelStat
    {
        public string Model { get; set; } = string.Empty;
        public int Seat { get; set; }
        public int Runs { get; set; }
        public long Calls { get; set; }
        public long Succeeded { get; set; }
        public long TotalTokens { get; set; }
    }

    public sealed class RunScanSummary
    {
        public string RunId { get; set; } = string.Empty;
        public string PluginVersion { get; set; } = string.Empty;
        public string VersionKey { get; set; } = string.Empty;
        public string DecisionVersionKey { get; set; } = string.Empty;
        public bool IncludedInModelEvidence { get; set; }
        public bool IncludedInSameVersionLiveObserved { get; set; }
        public string GameId { get; set; } = string.Empty;
        public string LoadId { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string Mode { get; set; } = string.Empty;
        public bool ConfirmedGameEnd { get; set; }
        public int? StartTurn { get; set; }
        public int? LastTurn { get; set; }
        public int? NumberOfMajorEmpires { get; set; }
        public string SeatModelPattern { get; set; } = string.Empty;
        public string FullSeatModelPattern { get; set; } = string.Empty;
        public int HumanViewsScanned { get; set; }
        public int HumanViewsAccepted { get; set; }
        public int DuplicateFramesSkipped { get; set; }
        public long LlmCalls { get; set; }
        public long LlmCallsSucceeded { get; set; }
        public long LlmCallsParsed { get; set; }
        public int DistinctSeatTurns { get; set; }
        public long TotalTokens { get; set; }
        public long StreamRequestedTrue { get; set; }
        public long ParallelToolCallsWireSentTrue { get; set; }
        public int PromptFilesVerified { get; set; }
        public long WireRequestFilesVerified { get; set; }
        public int SkippedOversizeRequestFiles { get; set; }
        public long ToolResultMessagesDelivered { get; set; }
        public long ToolCalls { get; set; }
        public long ToolCallsSucceeded { get; set; }
        public long ToolCallsRejected { get; set; }
        public long UnboundToolCallSequences { get; set; }
        public long ActionAuditRows { get; set; }
        public long AlignedAppliedOrders { get; set; }
        public long PendingOrders { get; set; }
        public long RejectedOrders { get; set; }
        public long TurnControlOrders { get; set; }
        public long MetaOrders { get; set; }
        public long UnjoinedToolCallIds { get; set; }
        public long MissingToolCallIds { get; set; }
        public long OrderRowsMismatches { get; set; }
        public int HashChainRowsVerified { get; set; }
        public int HashChainFailures { get; set; }
        public string HashChainStatus { get; set; } = "Absent";
        [JsonIgnore]
        internal List<PerSeatModelCallRow> PerSeatModelCalls { get; set; } = new();
    }

    public sealed class ToolEvidenceRow
    {
        public string ToolName { get; set; } = string.Empty;
        public bool Col4_ToolSelectable { get; set; }
        public bool Col3_ToolResultDelivered { get; set; }
        public bool Col5_OrderAndResultAligned { get; set; }
        public long CallsOffered { get; set; }
        public long WireToolsDeclaredCount { get; set; }
        public long ToolResultDeliveredCount { get; set; }
        public long InvokedCount { get; set; }
        public long InvokedSucceededCount { get; set; }
        public long InvokedRejectedCount { get; set; }
        public long AlignedAppliedOrders { get; set; }
        public long PendingOrders { get; set; }
        public long RejectedOrders { get; set; }
        public int DistinctSeatsOffered { get; set; }
        public int DistinctTurnsOffered { get; set; }
        public Dictionary<string, int> ExcludedReasons { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, int> ErrorCodes { get; set; } = new(StringComparer.Ordinal);
        public List<string> LinkedOrderTypes { get; set; } = new();
        public List<string> LinkedActionTypes { get; set; } = new();
        public EvidenceWitness? FirstWitness { get; set; }
    }

    public sealed class OrderEvidenceRow
    {
        public string OrderType { get; set; } = string.Empty;
        public bool Col5_OrderAndResultAligned { get; set; }
        public string AlignmentStatus { get; set; } = string.Empty;
        public long TotalRows { get; set; }
        public long AlignedAppliedCount { get; set; }
        public long BarrierAppliedCount { get; set; }
        public long UnjoinedAppliedCount { get; set; }
        public long PendingCount { get; set; }
        public long RejectedCount { get; set; }
        public long TurnControlCount { get; set; }
        public long MetaCount { get; set; }
        public long UnjoinedToolCallIdCount { get; set; }
        public List<string> LinkedToolNames { get; set; } = new();
        public List<string> LinkedActionTypes { get; set; } = new();
        public EvidenceWitness? FirstWitness { get; set; }
    }

    public sealed class FieldEvidenceRow
    {
        public string Domain { get; set; } = string.Empty;
        public string Model { get; set; } = string.Empty;
        public string Field { get; set; } = string.Empty;
        public string DenominatorBucket { get; set; } = string.Empty;
        public bool Col1_NativeSourceExists { get; set; }
        public string Col1Source { get; set; } = string.Empty;
        public List<string> Col1Sites { get; set; } = new();
        public bool Col2_SameVersionViewPopulated { get; set; }
        public int Col2FramesSeen { get; set; }
        public int Col2FramesNonNull { get; set; }
        public int Col2FramesNonDefault { get; set; }
        public int Col2ZeroFrames { get; set; }
        public int Col2MinusOneFrames { get; set; }
        public int Col2TrueFrames { get; set; }
        public int Col2FalseFrames { get; set; }
        public int Col2NullFrames { get; set; }
        public int Col2EmptyListFrames { get; set; }
        public int Col2CrossCohortFrames { get; set; }
        public EvidenceWitness? Col2FirstWitness { get; set; }
        public bool Col3_ModelReceivedInPromptOrTool { get; set; }
        public string Col3Confidence { get; set; } = string.Empty;
        public int Col3WireHits { get; set; }
        public int Col3KeyOnlyHints { get; set; }
        public EvidenceWitness? Col3FirstWitness { get; set; }
        public bool Col4_ToolSelectable { get; set; }
        public string Col4Note { get; set; } = string.Empty;
        public bool Col5_OrderAndResultAligned { get; set; }
        public int Col5ReceiptHits { get; set; }
        public int ReadOnlyDeliveryCount { get; set; }
        public EvidenceWitness? FirstReadOnlyDelivery { get; set; }
        public EvidenceWitness? Col5FirstWitness { get; set; }
        public string Col5Note { get; set; } = string.Empty;
    }
}
