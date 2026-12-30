using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.WebDashboard;

public sealed partial class LiveTelemetryService
{
    private const int MaxCompareRuns = 12;
    private static readonly Regex SecretPattern = new(@"(?i)(?:sk-[a-z0-9_-]{6,}|://|api[_-]?key|authorization|bearer\s+)", RegexOptions.Compiled);
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    internal static string SanitizePublicText(string? value, int maxLen = 128)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        string trimmed = value.Trim();
        if (trimmed.Length > maxLen) trimmed = trimmed[..maxLen];
        if (trimmed.Any(char.IsControl) || SecretPattern.IsMatch(trimmed)) return string.Empty;
        return trimmed;
    }

    private static bool IsSpreadsheetFormulaStart(string clean)
    {
        if (string.IsNullOrEmpty(clean)) return false;
        if (clean[0] == '\t') return true;
        int i = 0;
        while (i < clean.Length && char.IsWhiteSpace(clean[i])) i++;
        if (i >= clean.Length) return false;
        char lead = clean[i];
        if (lead is not ('=' or '+' or '-' or '@')) return false;
        // Preserve legitimate pure finite numeric literals like "-12.5" or "+3",
        // while neutralizing formula prefixes such as "=HYPERLINK(...)", "@SUM(A1)", "+cmd|...", "-2+3".
        if (lead is '+' or '-' &&
            double.TryParse(clean.AsSpan(i), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out double num) &&
            double.IsFinite(num))
            return false;
        return true;
    }

    internal static string CsvEscape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        string clean = value.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
        if (IsSpreadsheetFormulaStart(clean))
            clean = "'" + clean;
        if (clean.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0)
            return "\"" + clean.Replace("\"", "\"\"") + "\"";
        return clean;
    }

    private static string Fmt(double? value) =>
        value.HasValue && double.IsFinite(value.Value)
            ? value.Value.ToString("G17", CultureInfo.InvariantCulture)
            : string.Empty;

    private static string Fmt(int value) =>
        value.ToString(CultureInfo.InvariantCulture);

    private static string Fmt(int? value) =>
        value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;

    private static string Fmt(long value) =>
        value.ToString(CultureInfo.InvariantCulture);

    internal static void ExtractSeatModelsSummary(
        JsonNode? manifestNode,
        out Dictionary<string, object> overridesSummary,
        out Dictionary<string, string> seatModels)
    {
        overridesSummary = new Dictionary<string, object>(StringComparer.Ordinal);
        seatModels = new Dictionary<string, string>(StringComparer.Ordinal);
        var cfg = manifestNode?["RedactedConfig"];
        var defaultProf = cfg?["DefaultModelProfile"];
        string defaultModel = SanitizePublicText(defaultProf?["Model"]?.GetValue<string>(), 96);

        if (cfg?["EmpireModelOverrides"] is JsonObject overridesObj)
        {
            foreach (var kv in overridesObj.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (!int.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seatIdx) ||
                    seatIdx is < 0 or >= 10 || kv.Value == null)
                    continue;
                string seatKey = seatIdx.ToString(CultureInfo.InvariantCulture);
                string model = SanitizePublicText(kv.Value["Model"]?.GetValue<string>(), 96);
                string provider = SanitizePublicText(kv.Value["ProviderName"]?.GetValue<string>(), 64);
                string effort = SanitizePublicText(kv.Value["ReasoningEffort"]?.GetValue<string>(), 32);
                overridesSummary[seatKey] = new
                {
                    model,
                    provider,
                    reasoningEffort = effort
                };
                if (!string.IsNullOrEmpty(model))
                    seatModels[seatKey] = model;
            }
        }

        var candidateSeats = new SortedSet<int>();
        if (cfg?["PlayerSeats"] is JsonArray seatArr)
        {
            foreach (var s in seatArr)
            {
                if (s != null && int.TryParse(s.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) &&
                    idx is >= 0 and < 10)
                    candidateSeats.Add(idx);
            }
        }
        int? majorCount = GetJsonIntNullable(manifestNode?["NumberOfMajorEmpires"]);
        if (candidateSeats.Count == 0 && majorCount is > 0 and <= 10)
        {
            for (int i = 0; i < majorCount.Value; i++)
                candidateSeats.Add(i);
        }
        foreach (int idx in candidateSeats)
        {
            string key = idx.ToString(CultureInfo.InvariantCulture);
            if (!seatModels.ContainsKey(key) && !string.IsNullOrEmpty(defaultModel))
                seatModels[key] = defaultModel;
        }
    }

    private static HashSet<int> ExtractLlmControlledSeats(JsonNode? manifestNode, Dictionary<string, string> seatModels)
    {
        var seats = new HashSet<int>();
        var cfg = manifestNode?["RedactedConfig"];
        void ReadArray(JsonNode? arrNode)
        {
            if (arrNode is not JsonArray arr) return;
            foreach (var item in arr)
            {
                if (item != null && int.TryParse(item.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) &&
                    idx is >= 0 and < 10)
                    seats.Add(idx);
            }
        }
        ReadArray(cfg?["PlayerSeats"]);
        if (seats.Count == 0) ReadArray(cfg?["LlmControlledEmpireIndices"]);
        if (seats.Count == 0)
        {
            foreach (var key in seatModels.Keys)
            {
                if (int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) && idx is >= 0 and < 10)
                    seats.Add(idx);
            }
        }
        return seats;
    }

    private static string? ComputeBuildFingerprint(JsonNode? manifest)
    {
        string pluginVersion = SanitizePublicText(manifest?["PluginVersion"]?.GetValue<string>(), 32);
        string promptSha = SanitizePublicText(manifest?["SystemPromptSha256"]?.GetValue<string>(), 64);
        string catalogSha = SanitizePublicText(manifest?["ToolCatalogSha256"]?.GetValue<string>(), 64);
        var buildNode = manifest?["Build"];
        string contractsMvid = SanitizePublicText(buildNode?["Contracts"]?.GetValue<string>(), 32).ToLowerInvariant();
        string hostMvid = SanitizePublicText(buildNode?["Host"]?.GetValue<string>(), 32).ToLowerInvariant();
        string clientMvid = SanitizePublicText(buildNode?["Client"]?.GetValue<string>(), 32).ToLowerInvariant();
        string manualsSha = SanitizePublicText(buildNode?["ManualsSha256"]?.GetValue<string>(), 64).ToLowerInvariant();
        var gameBuild = buildNode?["Game"];
        string bridgeMvid = SanitizePublicText(gameBuild?["Bridge"]?.GetValue<string>(), 32).ToLowerInvariant();
        string gameContractsMvid = SanitizePublicText(gameBuild?["Contracts"]?.GetValue<string>(), 32).ToLowerInvariant();
        string simMvid = SanitizePublicText(gameBuild?["Simulation"]?.GetValue<string>(), 32).ToLowerInvariant();
        return !string.IsNullOrEmpty(contractsMvid) || !string.IsNullOrEmpty(bridgeMvid)
            ? string.Join("|", pluginVersion, bridgeMvid, gameContractsMvid, simMvid, contractsMvid, hostMvid, clientMvid, manualsSha, promptSha.ToLowerInvariant(), catalogSha.ToLowerInvariant())
            : null;
    }

    private JsonNode? TryReadManifest(string safeRunId)
    {
        string manifestPath = Path.Combine(_runsRoot, safeRunId, "match_manifest.json");
        if (!IsSafeRegularFile(manifestPath)) return null;
        try { return JsonNode.Parse(ReadAllTextShared(manifestPath)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            RecordServiceError("tryReadManifest", ex);
            return null;
        }
    }

    public bool TryBuildRunsComparison(string? runsCsv, out object? payload, out string? error, out int statusCode)
    {
        payload = null;
        error = null;
        statusCode = 200;

        if (string.IsNullOrWhiteSpace(runsCsv))
        {
            error = "Provide comma-separated run IDs via ?runs=A,B.";
            statusCode = 400;
            return false;
        }

        string[] rawIds = runsCsv
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (rawIds.Length == 0 || rawIds.Length > MaxCompareRuns)
        {
            error = $"Specify between 1 and {MaxCompareRuns} run IDs.";
            statusCode = 400;
            return false;
        }

        var resolvedIds = new List<string>(rawIds.Length);
        foreach (string rawId in rawIds)
        {
            if (!IsSafeRunIdSegment(rawId))
            {
                error = "Invalid run identifier.";
                statusCode = 400;
                return false;
            }
            string? resolved = ResolveStrictRunId(rawId);
            if (resolved == null)
            {
                error = $"Run not found: {rawId}";
                statusCode = 404;
                return false;
            }
            resolvedIds.Add(resolved);
        }

        var runSummaries = new List<object>(resolvedIds.Count);
        var buildFingerprints = new List<string?>();
        var crossoverInputs = new List<CompareRunCrossoverInput>(resolvedIds.Count);
        foreach (string runId in resolvedIds)
        {
            string runDir = Path.Combine(_runsRoot, runId);
            var (summary, buildFingerprint, crossoverInput) = SummarizeRunForComparison(runId, runDir);
            runSummaries.Add(summary);
            buildFingerprints.Add(buildFingerprint);
            crossoverInputs.Add(crossoverInput);
        }

        bool? sameBuild = null;
        if (buildFingerprints.Count >= 2 && buildFingerprints.All(fp => !string.IsNullOrEmpty(fp)))
            sameBuild = buildFingerprints.Distinct(StringComparer.Ordinal).Count() == 1;

        var crossover = BuildCrossoverAnalysis(crossoverInputs, sameBuild);

        payload = new
        {
            generatedAtUtc = DateTimeOffset.UtcNow.ToString("O"),
            runCount = runSummaries.Count,
            sameBuild,
            crossover,
            runs = runSummaries
        };
        return true;
    }

    private (object Summary, string? BuildFingerprint, CompareRunCrossoverInput CrossoverInput) SummarizeRunForComparison(string runId, string runDir)
    {
        JsonNode? manifest = null;
        string manifestPath = Path.Combine(runDir, "match_manifest.json");
        if (IsSafeRegularFile(manifestPath))
        {
            try { manifest = JsonNode.Parse(ReadAllTextShared(manifestPath)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                RecordServiceError("compareManifest", ex);
            }
        }

        string status = manifest?["Status"]?.GetValue<string>() ?? "Unknown";
        int? firstTurn = GetJsonIntNullable(manifest?["FirstRecordedTurn"]);
        int? lastTurn = GetJsonIntNullable(manifest?["LastRecordedTurn"]);
        int maxTurns = ResolveEffectiveMaxTurns(manifest, null, lastTurn is int lt ? lt : 0, status);
        int? empireCount = GetJsonIntNullable(manifest?["NumberOfMajorEmpires"]);
        ExtractSeatModelsSummary(manifest, out var overridesSummary, out var seatModels);

        var defaultProf = manifest?["RedactedConfig"]?["DefaultModelProfile"];
        var defaultModel = new
        {
            model = SanitizePublicText(defaultProf?["Model"]?.GetValue<string>(), 96),
            provider = SanitizePublicText(defaultProf?["ProviderName"]?.GetValue<string>(), 64),
            reasoningEffort = SanitizePublicText(defaultProf?["ReasoningEffort"]?.GetValue<string>(), 32)
        };

        // 1) Turn metrics (and capture latest-turn per-seat fame/standings for /api/compare)
        var observedTurns = new HashSet<int>();
        double totalTurnElapsedMs = 0;
        int latestMetricsTurn = -1;
        var latestSeatRows = new Dictionary<int, (string EmpireName, string FactionName, double? Fame, int? Rank, int? EraIndex)>();
        ForEachJsonlLine(Path.Combine(runDir, "turn_metrics.jsonl"), node =>
        {
            int t = GetInt(node, "Turn", "turn", -1);
            if (t >= 0) observedTurns.Add(t);
            totalTurnElapsedMs += GetDouble(node, "TurnElapsedMs", "turnElapsedMs", 0);
            if (t >= latestMetricsTurn && node["Empires"] is JsonArray empires && empires.Count > 0)
            {
                latestMetricsTurn = t;
                latestSeatRows.Clear();
                foreach (var emp in empires)
                {
                    if (emp == null || ObservedValue.Count(emp, "EmpireIndex") is not int empIdx || empIdx is < 0 or >= 10)
                        continue;
                    string eName = SanitizePublicText(GetStr(emp, "EmpireName", "empireName", ""), 96);
                    string fName = SanitizePublicText(GetStr(emp, "CurrentFactionLocalizedName", "CurrentFactionName", ""), 96);
                    double? fame = ObservedValue.Number(emp, "Fame");
                    int? rawRank = ObservedValue.Count(emp, "FameRank");
                    int? eraIdx = ObservedValue.Count(emp, "EraIndex");
                    latestSeatRows[empIdx] = (eName, fName, fame, rawRank, eraIdx);
                }
            }
        });
        int turnCount = observedTurns.Count > 0
            ? observedTurns.Count
            : (GetJsonIntNullable(manifest?["TotalTurnsCompleted"]) ?? (lastTurn is int ltv && firstTurn is int ftv && ltv >= ftv && ltv > 0 ? ltv - ftv + 1 : 0));

        var llmSeats = ExtractLlmControlledSeats(manifest, seatModels);
        var seatIndexSet = new SortedSet<int>(latestSeatRows.Keys);
        foreach (string sk in seatModels.Keys)
            if (int.TryParse(sk, NumberStyles.Integer, CultureInfo.InvariantCulture, out int si) && si is >= 0 and < 10)
                seatIndexSet.Add(si);

        const double FameTieEpsilon = 1e-6;
        var fameOrdered = latestSeatRows
            .Where(kv => kv.Value.Fame.HasValue)
            .OrderByDescending(kv => kv.Value.Fame!.Value)
            .ThenBy(kv => kv.Key)
            .ToList();
        var computedRanks = new Dictionary<int, int>(fameOrdered.Count);
        int currentRank = 0;
        int topRankCount = 0;
        double? rankAnchorFame = null;
        for (int ri = 0; ri < fameOrdered.Count; ri++)
        {
            double fameVal = fameOrdered[ri].Value.Fame!.Value;
            if (!rankAnchorFame.HasValue || Math.Abs(fameVal - rankAnchorFame.Value) > FameTieEpsilon)
            {
                currentRank = ri + 1;
                rankAnchorFame = fameVal;
            }
            computedRanks[fameOrdered[ri].Key] = currentRank;
            if (currentRank == 1) topRankCount++;
        }

        var seatSummaries = new List<object>(seatIndexSet.Count);
        var crossoverSeats = new List<CompareSeatEntry>(seatIndexSet.Count);
        var modelAccum = new Dictionary<string, (List<int> Seats, List<double> Fames, int BestRank, int Wins)>(StringComparer.Ordinal);
        object? winnerSummary = null;
        foreach (int seatIdx in seatIndexSet)
        {
            string sKey = seatIdx.ToString(CultureInfo.InvariantCulture);
            string seatModel = seatModels.TryGetValue(sKey, out var sm) ? sm : string.Empty;
            bool isLlm = llmSeats.Contains(seatIdx);
            latestSeatRows.TryGetValue(seatIdx, out var row);
            int? rank = computedRanks.TryGetValue(seatIdx, out int cr)
                ? cr
                : (row.Rank is int rr && rr >= 0 ? rr + 1 : null);
            bool isWinner = rank == 1 && topRankCount == 1 && row.Fame.HasValue;
            double? roundedFame = row.Fame.HasValue ? Math.Round(row.Fame.Value, 1) : null;
            crossoverSeats.Add(new CompareSeatEntry(seatIdx, seatModel, isLlm, row.Fame, rank, isWinner));
            seatSummaries.Add(new
            {
                empireIndex = seatIdx,
                model = seatModel,
                isLlmControlled = isLlm,
                empireName = row.EmpireName ?? string.Empty,
                factionName = row.FactionName ?? string.Empty,
                eraIndex = row.EraIndex,
                fame = roundedFame,
                rank,
                winner = isWinner
            });
            if (isWinner && winnerSummary == null)
            {
                winnerSummary = new
                {
                    empireIndex = seatIdx,
                    model = seatModel,
                    empireName = row.EmpireName ?? string.Empty,
                    fame = roundedFame
                };
            }
            if (!string.IsNullOrEmpty(seatModel))
            {
                if (!modelAccum.TryGetValue(seatModel, out var acc))
                    acc = (new List<int>(), new List<double>(), int.MaxValue, 0);
                acc.Seats.Add(seatIdx);
                if (row.Fame.HasValue) acc.Fames.Add(row.Fame.Value);
                if (rank.HasValue && rank.Value < acc.BestRank) acc.BestRank = rank.Value;
                if (isWinner) acc.Wins++;
                modelAccum[seatModel] = acc;
            }
        }

        var modelSummaries = modelAccum
            .OrderByDescending(kv => kv.Value.Wins)
            .ThenByDescending(kv => kv.Value.Fames.Count > 0 ? kv.Value.Fames.Average() : double.NegativeInfinity)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new
            {
                model = kv.Key,
                seats = kv.Value.Seats,
                avgFame = kv.Value.Fames.Count > 0 ? Math.Round(kv.Value.Fames.Average(), 1) : (double?)null,
                maxFame = kv.Value.Fames.Count > 0 ? Math.Round(kv.Value.Fames.Max(), 1) : (double?)null,
                bestRank = kv.Value.BestRank == int.MaxValue ? (int?)null : kv.Value.BestRank,
                wins = kv.Value.Wins
            })
            .ToList();

        // 2) LLM calls (tokens, reasoning, cache, retries, HTTP errors)
        long llmCalls = 0, llmSucceeded = 0, llmFailed = 0, retries = 0;
        long promptTokens = 0, cachedTokens = 0, completionTokens = 0, reasoningTokens = 0, totalTokens = 0;
        double llmTotalElapsedMs = 0;
        var httpErrorStatuses = new Dictionary<string, int>(StringComparer.Ordinal);
        ForEachJsonlLine(Path.Combine(runDir, "llm_calls.jsonl"), node =>
        {
            llmCalls++;
            bool ok = GetBool(node, "Succeeded", "succeeded", false);
            if (ok) llmSucceeded++; else llmFailed++;
            int attempts = GetInt(node, "Attempts", "attempts", 1);
            if (attempts > 1) retries += attempts - 1;
            int statusCode = GetInt(node, "HttpStatusCode", "httpStatusCode", 0);
            if (!ok || (statusCode > 0 && statusCode != 200))
            {
                string codeKey = statusCode > 0 ? statusCode.ToString(CultureInfo.InvariantCulture) : "TransportError";
                httpErrorStatuses[codeKey] = httpErrorStatuses.GetValueOrDefault(codeKey) + 1;
            }
            if (node["PriorHttpStatuses"] is JsonArray priorArr)
            {
                foreach (var item in priorArr)
                {
                    if (item != null && int.TryParse(item.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pCode))
                    {
                        string pKey = pCode.ToString(CultureInfo.InvariantCulture);
                        httpErrorStatuses[pKey] = httpErrorStatuses.GetValueOrDefault(pKey) + 1;
                    }
                }
            }
            long pTok = GetLong(node, "PromptTokens", "promptTokens", 0);
            long cTok = GetLong(node, "CompletionTokens", "completionTokens", 0);
            long rTok = GetLong(node, "ReasoningTokens", "reasoningTokens", 0);
            long cacheTok = GetLong(node, "CachedTokens", "cachedTokens", 0);
            long tTok = GetLong(node, "TotalTokens", "totalTokens", pTok + cTok);
            promptTokens += pTok;
            cachedTokens += cacheTok;
            completionTokens += cTok;
            reasoningTokens += rTok;
            totalTokens += tTok;
            llmTotalElapsedMs += GetDouble(node, "TotalElapsedMs", "totalElapsedMs", 0);
        });

        // 3) Tool calls (breakdown & error counts)
        long toolCalls = 0, toolSucceeded = 0, toolFailed = 0, gateRejections = 0;
        var toolBreakdown = new Dictionary<string, (int Calls, int Succeeded, int Failed)>(StringComparer.Ordinal);
        var errorBreakdown = new Dictionary<string, int>(StringComparer.Ordinal);
        ForEachJsonlLine(Path.Combine(runDir, "tool_calls.jsonl"), node =>
        {
            toolCalls++;
            string toolName = SanitizePublicText(GetStr(node, "ToolName", "toolName", "unknown"), 64);
            if (string.IsNullOrEmpty(toolName)) toolName = "unknown";
            bool ok = GetBool(node, "Succeeded", "succeeded", false);
            bool isGate = GetBool(node, "IsEndTurnGate", "isEndTurnGate", false);
            string errCode = SanitizePublicText(GetStr(node, "ErrorCode", "errorCode", ""), 64);

            var prev = toolBreakdown.GetValueOrDefault(toolName);
            toolBreakdown[toolName] = (prev.Calls + 1, prev.Succeeded + (ok ? 1 : 0), prev.Failed + (ok ? 0 : 1));
            if (ok) toolSucceeded++;
            else
            {
                toolFailed++;
                if (isGate) gateRejections++;
                string errKey = string.IsNullOrEmpty(errCode) ? "UnspecifiedError" : errCode;
                errorBreakdown[errKey] = errorBreakdown.GetValueOrDefault(errKey) + 1;
            }
        });

        // 4) Action audit (order outcome breakdown)
        long auditTotal = 0, auditApplied = 0, auditPending = 0, auditRejected = 0, auditTurnControl = 0, auditTimeouts = 0;
        ForEachJsonlLine(Path.Combine(runDir, "action_audit.jsonl"), node =>
        {
            auditTotal++;
            string outcome = GetStr(node, "Outcome", "outcome", "");
            if (string.Equals(outcome, "Applied", StringComparison.OrdinalIgnoreCase)) auditApplied++;
            else if (string.Equals(outcome, "PendingOrUnverified", StringComparison.OrdinalIgnoreCase)) auditPending++;
            else if (string.Equals(outcome, "Rejected", StringComparison.OrdinalIgnoreCase)) auditRejected++;
            else if (string.Equals(outcome, "TurnControl", StringComparison.OrdinalIgnoreCase)) auditTurnControl++;
            if (GetBool(node, "IsTimeout", "isTimeout", false)) auditTimeouts++;
        });

        // 5) Build provenance (MVIDs + Manuals/Prompt/Catalog SHA-256)
        string pluginVersion = SanitizePublicText(manifest?["PluginVersion"]?.GetValue<string>(), 32);
        string promptSha = SanitizePublicText(manifest?["SystemPromptSha256"]?.GetValue<string>(), 64);
        string catalogSha = SanitizePublicText(manifest?["ToolCatalogSha256"]?.GetValue<string>(), 64);
        var buildNode = manifest?["Build"];
        string contractsMvid = SanitizePublicText(buildNode?["Contracts"]?.GetValue<string>(), 32).ToLowerInvariant();
        string hostMvid = SanitizePublicText(buildNode?["Host"]?.GetValue<string>(), 32).ToLowerInvariant();
        string clientMvid = SanitizePublicText(buildNode?["Client"]?.GetValue<string>(), 32).ToLowerInvariant();
        string manualsSha = SanitizePublicText(buildNode?["ManualsSha256"]?.GetValue<string>(), 64).ToLowerInvariant();
        var gameBuild = buildNode?["Game"];
        string bridgeMvid = SanitizePublicText(gameBuild?["Bridge"]?.GetValue<string>(), 32).ToLowerInvariant();
        string gameContractsMvid = SanitizePublicText(gameBuild?["Contracts"]?.GetValue<string>(), 32).ToLowerInvariant();
        string simMvid = SanitizePublicText(gameBuild?["Simulation"]?.GetValue<string>(), 32).ToLowerInvariant();

        string? buildFingerprint = !string.IsNullOrEmpty(contractsMvid) || !string.IsNullOrEmpty(bridgeMvid)
            ? string.Join("|", pluginVersion, bridgeMvid, gameContractsMvid, simMvid, contractsMvid, hostMvid, clientMvid, manualsSha, promptSha.ToLowerInvariant(), catalogSha.ToLowerInvariant())
            : null;

        double cacheHitRatePct = promptTokens > 0 ? Math.Round(cachedTokens * 100.0 / promptTokens, 2) : 0.0;
        double avgLlmLatencyMs = llmCalls > 0 ? Math.Round(llmTotalElapsedMs / llmCalls, 1) : 0.0;

        var summary = new
        {
            runId,
            runName = SanitizePublicText(manifest?["RedactedConfig"]?["RunName"]?.GetValue<string>(), 96),
            status,
            startedAtUtc = manifest?["StartedAtUtc"]?.GetValue<string>() ?? "",
            endedAtUtc = manifest?["EndedAtUtc"]?.GetValue<string>() ?? "",
            completionReason = SanitizePublicText(manifest?["CompletionReason"]?.GetValue<string>(), 128),
            turnCount,
            firstTurn,
            lastTurn,
            maxTurns,
            empireCount,
            avgTurnSec = turnCount > 0 ? Math.Round(totalTurnElapsedMs / (turnCount * 1000.0), 2) : 0.0,
            tokens = new
            {
                promptTokens,
                cachedTokens,
                completionTokens,
                reasoningTokens,
                totalTokens,
                cacheHitRatePct,
                llmCalls,
                llmSucceededCalls = llmSucceeded,
                llmFailedCalls = llmFailed,
                retries,
                avgLlmLatencyMs
            },
            orders = new
            {
                toolCalls,
                toolSucceeded,
                toolFailed,
                gateRejections,
                toolBreakdown = toolBreakdown
                    .OrderByDescending(kv => kv.Value.Calls)
                    .ThenBy(kv => kv.Key, StringComparer.Ordinal)
                    .ToDictionary(kv => kv.Key, kv => new
                    {
                        calls = kv.Value.Calls,
                        succeeded = kv.Value.Succeeded,
                        failed = kv.Value.Failed
                    }),
                actionAudit = new
                {
                    total = auditTotal,
                    applied = auditApplied,
                    pending = auditPending,
                    rejected = auditRejected,
                    turnControl = auditTurnControl,
                    timeouts = auditTimeouts
                }
            },
            errors = new
            {
                llmErrors = llmFailed,
                toolErrors = toolFailed,
                retries,
                errorBreakdown = errorBreakdown.OrderByDescending(kv => kv.Value).ToDictionary(kv => kv.Key, kv => kv.Value),
                httpErrorStatusBreakdown = httpErrorStatuses.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => kv.Value)
            },
            buildProvenance = new
            {
                pluginVersion,
                systemPromptSha256 = promptSha,
                toolCatalogSha256 = catalogSha,
                build = new
                {
                    contracts = contractsMvid,
                    host = hostMvid,
                    client = clientMvid,
                    manualsSha256 = manualsSha,
                    game = new
                    {
                        bridge = bridgeMvid,
                        contracts = gameContractsMvid,
                        simulation = simMvid
                    }
                }
            },
            defaultModel,
            empireModelOverrides = overridesSummary,
            seatModels,
            winner = winnerSummary,
            seats = seatSummaries,
            models = modelSummaries
        };
        var crossoverInput = new CompareRunCrossoverInput(
            runId,
            SanitizePublicText(manifest?["GameId"]?.GetValue<string>(), 64),
            SanitizePublicText(manifest?["LoadId"]?.GetValue<string>(), 64),
            firstTurn,
            lastTurn,
            turnCount,
            empireCount,
            buildFingerprint,
            llmSeats.OrderBy(x => x).ToArray(),
            crossoverSeats);
        return (summary, buildFingerprint, crossoverInput);
    }

    public bool TryResolveExportRun(string? requestedRunId, string jsonlFileName, out string? safeRunId, out string? filePath, out string? error, out int statusCode)
    {
        safeRunId = null;
        filePath = null;
        error = null;
        statusCode = 200;

        if (!IsSafeRunIdSegment(requestedRunId))
        {
            error = "Missing or unsafe run identifier.";
            statusCode = 400;
            return false;
        }

        string? resolved = ResolveStrictRunId(requestedRunId);
        if (resolved == null)
        {
            error = "Run not found.";
            statusCode = 404;
            return false;
        }

        string rootFull = Path.GetFullPath(_runsRoot);
        string candidate = Path.GetFullPath(Path.Combine(rootFull, resolved, jsonlFileName));
        string prefix = rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            error = "Invalid export path.";
            statusCode = 400;
            return false;
        }

        if (File.Exists(candidate))
        {
            if ((File.GetAttributes(candidate) & FileAttributes.ReparsePoint) != 0)
            {
                error = "Refusing to follow symlinked telemetry file.";
                statusCode = 400;
                return false;
            }
            filePath = candidate;
        }

        safeRunId = resolved;
        return true;
    }

    public async Task StreamTurnsCsvAsync(string safeRunId, string? jsonlPath, Stream output, CancellationToken ct)
    {
        var manifest = TryReadManifest(safeRunId);
        ExtractSeatModelsSummary(manifest, out _, out var seatModels);
        var llmSeats = ExtractLlmControlledSeats(manifest, seatModels);
        string gameId = SanitizePublicText(manifest?["GameId"]?.GetValue<string>(), 64);
        string buildFingerprint = ComputeBuildFingerprint(manifest) ?? string.Empty;

        await using var writer = new StreamWriter(output, Utf8NoBom, bufferSize: 16384, leaveOpen: true);
        await writer.WriteLineAsync(
            "run_id,turn,timestamp_utc,turn_elapsed_ms,turn_prompt_tokens,turn_completion_tokens,turn_reasoning_tokens," +
            "empire_index,empire_name,faction_name,era_index,era_stars,fame,city_count,territory_count,army_count," +
            "combat_strength,money_stock,money_net,influence_stock,influence_net,science_net,stability,explored_tiles," +
            "model,is_llm_controlled,game_id,build_fingerprint");

        if (jsonlPath != null)
        {
            await StreamJsonlAsync(jsonlPath, async line =>
            {
                JsonNode? node;
                try { node = JsonNode.Parse(line); }
                catch (System.Text.Json.JsonException ex) { RecordServiceError("csvTurnsLine", ex); return; }
                if (node == null) return;
                int turn = GetInt(node, "Turn", "turn", -1);
                if (turn < 0) return;
                string ts = SanitizePublicText(GetStr(node, "TimestampUtc", "timestampUtc", ""), 64);
                double elapsedMs = GetDouble(node, "TurnElapsedMs", "turnElapsedMs", 0);
                long pTok = GetLong(node, "TurnPromptTokens", "turnPromptTokens", 0);
                long cTok = GetLong(node, "TurnCompletionTokens", "turnCompletionTokens", 0);
                long rTok = GetLong(node, "TurnReasoningTokens", "turnReasoningTokens", 0);

                if (node["Empires"] is JsonArray empires && empires.Count > 0)
                {
                    foreach (var emp in empires)
                    {
                        if (emp == null || ObservedValue.Count(emp, "EmpireIndex") is not int empIdx) continue;
                        string seatKey = empIdx.ToString(CultureInfo.InvariantCulture);
                        string seatModel = seatModels.TryGetValue(seatKey, out var sm) ? sm : string.Empty;
                        string isLlm = llmSeats.Count > 0 ? (llmSeats.Contains(empIdx) ? "true" : "false") : string.Empty;
                        await writer.WriteLineAsync(string.Join(',',
                            CsvEscape(safeRunId),
                            Fmt(turn),
                            CsvEscape(ts),
                            Fmt(elapsedMs),
                            Fmt(pTok),
                            Fmt(cTok),
                            Fmt(rTok),
                            Fmt(empIdx),
                            CsvEscape(SanitizePublicText(GetStr(emp, "EmpireName", "empireName", ""), 96)),
                            CsvEscape(SanitizePublicText(GetStr(emp, "CurrentFactionLocalizedName", "CurrentFactionName", ""), 96)),
                            Fmt(ObservedValue.Count(emp, "EraIndex")),
                            Fmt(ObservedValue.Count(emp, "EraStarsCount")),
                            Fmt(ObservedValue.Number(emp, "Fame")),
                            Fmt(ObservedValue.Count(emp, "CityCount")),
                            Fmt(GetInt(emp, "TerritoryCount", "territoryCount", 0)),
                            Fmt(GetInt(emp, "ArmyCount", "armyCount", 0)),
                            Fmt(ObservedValue.Number(emp, "CombatStrength")),
                            Fmt(ObservedValue.Number(emp, "MoneyStock")),
                            Fmt(ObservedValue.Number(emp, "MoneyNet")),
                            Fmt(ObservedValue.Number(emp, "InfluenceStock")),
                            Fmt(ObservedValue.Number(emp, "InfluenceNet")),
                            Fmt(ObservedValue.Number(emp, "ResearchNet")),
                            Fmt(ObservedValue.Number(emp, "Stability")),
                            Fmt(GetInt(emp, "ExploredTileCount", "exploredTileCount", 0)),
                            CsvEscape(seatModel),
                            isLlm,
                            CsvEscape(gameId),
                            CsvEscape(buildFingerprint)));
                    }
                }
                else
                {
                    await writer.WriteLineAsync(string.Join(',',
                        CsvEscape(safeRunId), Fmt(turn), CsvEscape(ts), Fmt(elapsedMs), Fmt(pTok), Fmt(cTok), Fmt(rTok),
                        "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "",
                        "", "", CsvEscape(gameId), CsvEscape(buildFingerprint)));
                }
            }, ct);
        }
        await writer.FlushAsync(ct);
    }

    public async Task StreamLlmCallsCsvAsync(string safeRunId, string? jsonlPath, Stream output, CancellationToken ct)
    {
        await using var writer = new StreamWriter(output, Utf8NoBom, bufferSize: 16384, leaveOpen: true);
        await writer.WriteLineAsync(
            "run_id,call_sequence,timestamp_utc,turn,sub_phase_index,round,call_index_within_turn,phase_kind," +
            "empire_index,faction_name,era_index,requested_model,served_model,reasoning_effort,max_output_tokens," +
            "succeeded,http_status_code,attempts,retries,finish_reason,parse_succeeded,usage_reported," +
            "prompt_tokens,cached_tokens,completion_tokens,reasoning_tokens,total_tokens,total_elapsed_ms,ttft_ms," +
            "active_tool_count,command_count,guard_level,prompt_chars,continuation_chars");

        long seqFallback = 0;
        if (jsonlPath != null)
        {
            await StreamJsonlAsync(jsonlPath, async line =>
            {
                JsonNode? node;
                try { node = JsonNode.Parse(line); }
                catch (System.Text.Json.JsonException ex) { RecordServiceError("csvLlmLine", ex); return; }
                if (node == null) return;
                seqFallback++;
                long seq = GetLong(node, "CallSequence", "callSequence", seqFallback);
                int attempts = GetInt(node, "Attempts", "attempts", 1);
                int retries = Math.Max(0, attempts - 1);
                long pTok = GetLong(node, "PromptTokens", "promptTokens", 0);
                long cTok = GetLong(node, "CompletionTokens", "completionTokens", 0);
                long rTok = GetLong(node, "ReasoningTokens", "reasoningTokens", 0);
                long cacheTok = GetLong(node, "CachedTokens", "cachedTokens", 0);
                long totalTok = GetLong(node, "TotalTokens", "totalTokens", pTok + cTok);
                double? ttft = ObservedValue.Number(node, "TtftMs");

                await writer.WriteLineAsync(string.Join(',',
                    CsvEscape(safeRunId),
                    Fmt(seq),
                    CsvEscape(SanitizePublicText(GetStr(node, "TimestampUtc", "timestampUtc", ""), 64)),
                    Fmt(GetInt(node, "Turn", "turn", 0)),
                    Fmt(GetInt(node, "SubPhaseIndex", "subPhaseIndex", 0)),
                    Fmt(GetInt(node, "Round", "round", 0)),
                    Fmt(GetInt(node, "CallIndexWithinTurn", "callIndexWithinTurn", 0)),
                    CsvEscape(SanitizePublicText(GetStr(node, "PhaseKind", "phaseKind", ""), 32)),
                    Fmt(GetInt(node, "EmpireIndex", "empireIndex", -1)),
                    CsvEscape(SanitizePublicText(GetStr(node, "FactionName", "factionName", ""), 96)),
                    Fmt(GetInt(node, "EraIndex", "eraIndex", 0)),
                    CsvEscape(SanitizePublicText(GetStr(node, "RequestedModel", "requestedModel", ""), 96)),
                    CsvEscape(SanitizePublicText(GetStr(node, "ServedModel", "servedModel", ""), 96)),
                    CsvEscape(SanitizePublicText(GetStr(node, "ReasoningEffort", "reasoningEffort", ""), 32)),
                    Fmt(GetInt(node, "MaxOutputTokens", "maxOutputTokens", 0)),
                    GetBool(node, "Succeeded", "succeeded", false) ? "true" : "false",
                    Fmt(GetInt(node, "HttpStatusCode", "httpStatusCode", 0)),
                    Fmt(attempts),
                    Fmt(retries),
                    CsvEscape(SanitizePublicText(GetStr(node, "FinishReason", "finishReason", ""), 32)),
                    GetBool(node, "ParseSucceeded", "parseSucceeded", false) ? "true" : "false",
                    GetBool(node, "UsageReported", "usageReported", false) ? "true" : "false",
                    Fmt(pTok),
                    Fmt(cacheTok),
                    Fmt(cTok),
                    Fmt(rTok),
                    Fmt(totalTok),
                    Fmt(GetDouble(node, "TotalElapsedMs", "totalElapsedMs", 0)),
                    Fmt(ttft),
                    Fmt(GetInt(node, "ActiveToolCount", "activeToolCount", 0)),
                    Fmt(GetInt(node, "CommandCount", "commandCount", 0)),
                    Fmt(GetInt(node, "GuardLevel", "guardLevel", 0)),
                    Fmt(GetInt(node, "PromptChars", "promptChars", 0)),
                    Fmt(GetInt(node, "ContinuationChars", "continuationChars", 0))));
            }, ct);
        }
        await writer.FlushAsync(ct);
    }

    public async Task StreamToolCallsCsvAsync(string safeRunId, string? jsonlPath, Stream output, CancellationToken ct)
    {
        await using var writer = new StreamWriter(output, Utf8NoBom, bufferSize: 16384, leaveOpen: true);
        await writer.WriteLineAsync(
            "run_id,seq,timestamp_utc,turn,round,empire_index,tool_name,succeeded,error_code," +
            "is_end_turn_gate,pending_verification,duration_ms,order_rows,provider_call_sequence");

        long seq = 0;
        if (jsonlPath != null)
        {
            await StreamJsonlAsync(jsonlPath, async line =>
            {
                JsonNode? node;
                try { node = JsonNode.Parse(line); }
                catch (System.Text.Json.JsonException ex) { RecordServiceError("csvToolLine", ex); return; }
                if (node == null) return;
                seq++;
                await writer.WriteLineAsync(string.Join(',',
                    CsvEscape(safeRunId),
                    Fmt(seq),
                    CsvEscape(SanitizePublicText(GetStr(node, "TimestampUtc", "timestampUtc", ""), 64)),
                    Fmt(GetInt(node, "Turn", "turn", 0)),
                    Fmt(GetInt(node, "Round", "round", 0)),
                    Fmt(GetInt(node, "EmpireIndex", "empireIndex", -1)),
                    CsvEscape(SanitizePublicText(GetStr(node, "ToolName", "toolName", "unknown"), 64)),
                    GetBool(node, "Succeeded", "succeeded", false) ? "true" : "false",
                    CsvEscape(SanitizePublicText(GetStr(node, "ErrorCode", "errorCode", ""), 64)),
                    GetBool(node, "IsEndTurnGate", "isEndTurnGate", false) ? "true" : "false",
                    GetBool(node, "PendingVerification", "pendingVerification", false) ? "true" : "false",
                    Fmt(GetDouble(node, "DurationMs", "durationMs", 0)),
                    Fmt(GetInt(node, "OrderRows", "orderRows", 0)),
                    Fmt(GetLong(node, "ProviderCallSequence", "providerCallSequence", 0))));
            }, ct);
        }
        await writer.FlushAsync(ct);
    }

    private static bool IsSafeRegularFile(string path) =>
        File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;

    private void ForEachJsonlLine(string path, Action<JsonNode> onRecord)
    {
        if (!IsSafeRegularFile(path)) return;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan);
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    var node = JsonNode.Parse(line);
                    if (node != null) onRecord(node);
                }
                catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
                {
                    RecordServiceError("jsonlCallback", ex);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RecordServiceError("jsonlRead", ex);
        }
    }

    private static async Task StreamJsonlAsync(string path, Func<string, Task> onLine, CancellationToken ct)
    {
        if (!IsSafeRegularFile(path)) return;
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan | FileOptions.Asynchronous);
        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string? line;
        while ((line = await reader.ReadLineAsync(ct)) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            await onLine(line);
        }
    }
}
