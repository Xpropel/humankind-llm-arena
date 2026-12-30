using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Audit;

namespace HumankindArena.ScenarioBank;

public static partial class AuditPort
{
    private static readonly HashSet<string> ToolPhaseKinds = new(StringComparer.Ordinal) { "Interactive", "WakeUp", "Operator" };

    private static JsonObject ReconcileReceipts(JsonObject manifest, List<JsonObject> tools, List<JsonObject> orders)
    {
        var issues = new SortedDictionary<string, long>(StringComparer.Ordinal);
        void Check(bool ok, string reason)
        {
            if (!ok) issues[reason] = issues.TryGetValue(reason, out long c) ? c + 1 : 1;
        }
        static bool Same(JsonObject a, JsonObject b) =>
            ScenarioJson.SameJson(a["ToolCallId"], b["ToolCallId"]) &&
            ScenarioJson.SameJson(a["Turn"], b["Turn"]) &&
            ScenarioJson.SameJson(a["Round"], b["Round"]) &&
            ScenarioJson.SameJson(a["EmpireIndex"], b["EmpireIndex"]);

        var outcomeCounts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (JsonObject o in orders)
        {
            string k = ScenarioJson.GetStrOrNull(o, "Outcome") ?? string.Empty;
            outcomeCounts[k] = outcomeCounts.TryGetValue(k, out long c) ? c + 1 : 1;
        }
        (string Key, long Val)[] manifestChecks =
        {
            ("TotalToolCalls", tools.Count), ("TotalCommandsExecuted", orders.Count),
            ("AppliedOrders", outcomeCounts.TryGetValue("Applied", out long ap) ? ap : 0L),
            ("VerifiedQueueMembers", outcomeCounts.TryGetValue("VerifiedQueueMember", out long qm) ? qm : 0L),
            ("RejectedOrders", outcomeCounts.TryGetValue("Rejected", out long rj) ? rj : 0L),
            ("PendingOrders", outcomeCounts.TryGetValue("PendingOrUnverified", out long pd) ? pd : 0L),
            ("TurnControlRows", outcomeCounts.TryGetValue("TurnControl", out long tc) ? tc : 0L),
            ("NonGameRows", outcomeCounts.TryGetValue("NotGameOrder", out long ng) ? ng : 0L)
        };
        foreach (var (key, n) in manifestChecks)
            if (manifest.ContainsKey(key))
                Check(ScenarioJson.IsExactInt(manifest[key], out long mv) && mv == n, "ManifestMismatch." + key);

        bool linked = tools.Any(r => ScenarioJson.Prop(r, "OrderRows") != null) ||
                      orders.Any(r => !string.IsNullOrEmpty(ScenarioJson.GetStrOrNull(r, "ReceiptId")));
        long expected = tools.Sum(t => ReadLong(t["VerifiedActions"]));
        var groups = new Dictionary<string, List<JsonObject>>(StringComparer.Ordinal);
        var legacy = new Dictionary<string, List<JsonObject>>(StringComparer.Ordinal);
        long unverifiable = 0;
        foreach (JsonObject order in orders)
        {
            string msg = (ScenarioJson.GetStrOrNull(order, "VerificationMessage") ?? string.Empty).ToLowerInvariant();
            string outcome = ScenarioJson.GetStrOrNull(order, "Outcome") ?? string.Empty;
            if (outcome == "Applied" && msg.Contains("target outcome is unverified", StringComparison.Ordinal))
            {
                unverifiable++;
                Check(false, "TargetUnverifiedButApplied");
            }
            if (outcome == "Applied" && (!IsEngineFailureFlagsCleanForSuccess(order) ||
                !IsResponseValueConsistent(order, "OrderResponse", "OrderResponseValue") ||
                !IsResponseValueConsistent(order, "PostOrderResponse", "PostOrderResponseValue")))
                Check(false, "InvalidAppliedEvidence");
            if (!IsOrderActionTypeCompatible(order))
                Check(false, "OrderActionTypeMismatch");
            string? phase = ScenarioJson.GetStrOrNull(order, "PhaseKind");
            if (phase == null || !ToolPhaseKinds.Contains(phase))
            {
                bool readyOk = ScenarioJson.GetBoolOrFalse(order, "Succeeded");
                if (readyOk && (!IsEngineFailureFlagsCleanForSuccess(order) ||
                    !IsResponseValueConsistent(order, "PostOrderResponse", "PostOrderResponseValue")))
                    Check(false, "InvalidReadyEvidence");
                Check(string.IsNullOrEmpty(ScenarioJson.GetStrOrNull(order, "ReceiptId")), "UnexpectedReceiptOutsideTool");
                continue;
            }
            if (linked)
            {
                string? rid = ScenarioJson.GetStrOrNull(order, "ReceiptId");
                Check(ScenarioJson.IsHexLower(rid, 32), "MissingOrderReceipt");
                string key = rid ?? string.Empty;
                if (!groups.TryGetValue(key, out List<JsonObject>? list)) { list = new List<JsonObject>(); groups[key] = list; }
                list.Add(order);
            }
            else
            {
                string lk = $"{ReadLong(order["Turn"])}:{ReadLong(order["EmpireIndex"])}:{ReadLong(order["SubPhaseIndex"])}:{ReadLong(order["Round"])}";
                if (!legacy.TryGetValue(lk, out List<JsonObject>? list)) { list = new List<JsonObject>(); legacy[lk] = list; }
                list.Add(order);
            }
        }
        static long Verified(List<JsonObject> batch) =>
            batch.LongCount(o => ScenarioJson.GetStrOrNull(o, "Outcome") == "Applied") +
            (batch.Any(o => ScenarioJson.GetStrOrNull(o, "Outcome") == "VerifiedQueueMember") ? 1L : 0L);

        long observed = (linked ? groups.Values : legacy.Values).Sum(Verified);
        if (linked)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonObject row in tools)
            {
                string? key = ScenarioJson.GetStrOrNull(row, "ReceiptId");
                bool hasN = ScenarioJson.IsExactInt(row["OrderRows"], out long n);
                if (ScenarioJson.GetBoolOrFalse(row, "IsEndTurnGate"))
                {
                    Check(string.IsNullOrEmpty(key) && (!hasN || n == 0) && ReadLong(row["VerifiedActions"]) == 0, "EndGateClaimedOrder");
                    continue;
                }
                if (hasN && n == 0 && string.IsNullOrEmpty(key))
                {
                    Check(ReadLong(row["VerifiedActions"]) == 0, "ActionWithoutOrder");
                    continue;
                }
                if (string.IsNullOrEmpty(key) || !used.Add(key) || !hasN || n < 1)
                {
                    Check(false, "MissingOrReusedToolReceipt");
                    continue;
                }
                List<JsonObject> batch = groups.TryGetValue(key, out List<JsonObject>? b) ? b : new List<JsonObject>();
                Check(n == batch.Count, "ReceiptSizeMismatch");
                Check(batch.All(r => Same(row, r)), "ReceiptCrossedSeatTurnOrCall");
                Check(batch.Select(r => ScenarioJson.GetStrOrNull(r, "ActionId") ?? string.Empty).Distinct(StringComparer.Ordinal).Count() == batch.Count, "RepeatedAction");
                Check(Verified(batch) == ReadLong(row["VerifiedActions"]), "VerificationMismatch");
                Check(batch.Any(r => ScenarioJson.GetStrOrNull(r, "Outcome") == "PendingOrUnverified") == ScenarioJson.GetBoolOrFalse(row, "PendingVerification"), "PendingMismatch");
            }
            Check(used.SetEquals(groups.Keys), "UnmatchedReceipts");
        }
        Check(observed == expected, "VerifiedActionCountMismatch");
        var disc = new JsonObject();
        foreach (var kv in issues) disc[kv.Key] = kv.Value;
        return new JsonObject
        {
            ["Mode"] = linked ? "Linked" : "LegacyCountsOnly",
            ["Balanced"] = issues.Count == 0,
            ["ToolRows"] = tools.Count, ["OrderRows"] = orders.Count, ["Receipts"] = groups.Count,
            ["VerifiedByTool"] = expected, ["VerifiedByOrder"] = observed,
            ["UnverifiedTargetsMarkedApplied"] = unverifiable, ["Discrepancies"] = disc
        };
    }

    internal static bool? NativeResult(string runDir)
    {
        JsonObject m = SharedManifestPort.ReadManifest(Path.Combine(runDir, "match_manifest.json"), rejectDuplicateKeys: true, exactDecimals: true);
        string sbPath = Path.Combine(runDir, "native_scoreboard.json");
        string grPath = Path.Combine(runDir, "game_result.json");
        if (!ScenarioJson.IsBool(m["ConfirmedGameEnd"], out bool ended) || !ended || ScenarioJson.GetObj(m, "GameResult") == null)
        {
            if (File.Exists(sbPath) || File.Exists(grPath))
                throw new InvalidDataException("unexpected final result before native conclusion");
            return false;
        }
        JsonObject refDoc = ScenarioJson.ReadStrictObject(Path.Combine(runDir, "scenario_reference.json"), exactDecimals: true);
        if (!File.Exists(sbPath))
        {
            if (ReadLong(refDoc["FingerprintVersion"]) < 13) return null;
            throw new InvalidDataException("original native scoreboard missing");
        }
        JsonObject r = ScenarioJson.ReadStrictObject(grPath, exactDecimals: true);
        JsonObject witness = ScenarioJson.ReadStrictObject(sbPath, exactDecimals: true);
        JsonObject board = ScenarioJson.GetObj(witness, "FinalScoreboard") ?? throw new InvalidDataException("Missing FinalScoreboard");
        long n = ReadLong(m["NumberOfMajorEmpires"]);
        JsonArray order = ScenarioJson.GetArr(board, "RankedEmpireIndexes") ?? throw new InvalidDataException("Missing RankedEmpireIndexes");
        JsonArray scores = ScenarioJson.GetArr(board, "FinalFamePerEmpireIndex") ?? throw new InvalidDataException("Missing FinalFamePerEmpireIndex");
        var orderInts = order.Select(x => ScenarioJson.IsExactInt(x, out long i) ? i : (0L - 1L)).ToList();
        var expectedStandings = new JsonArray();
        for (int k = 0; k < orderInts.Count; k++)
        {
            long ei = orderInts[k];
            if (ei < 0 || ei >= scores.Count) throw new InvalidDataException("game result does not match the original score provider");
            expectedStandings.Add(new JsonObject { ["Rank"] = k + 1, ["EmpireIndex"] = ei, ["FinalFame"] = ScenarioJson.CloneOrNull(scores[(int)ei]) });
        }
        long refStart = ReadLong(refDoc["Turn"]);
        long done = ReadLong(m["TotalTurnsCompleted"]);
        long rTurn = ReadLong(r["Turn"]);
        bool ok = ScenarioJson.GetStrOrNull(m, "Status") == "Completed" &&
                  ScenarioJson.SameJson(m["GameResult"], r) && n >= 2 &&
                  ReadLong(witness["Schema"]) == 1 && ScenarioJson.GetStrOrNull(witness, "Mode") == "NativeScoreboard" &&
                  ScenarioJson.SameJson(witness["RunId"], m["RunId"]) && ReadLong(witness["NumberOfMajorEmpires"]) == n &&
                  ScenarioJson.SameJson(witness["Modules"], ScenarioJson.GetObj(refDoc, "Build")?["Game"]) &&
                  ScenarioJson.SameJson(witness["GameId"], r["GameId"]) && ScenarioJson.SameJson(r["GameId"], m["GameId"]) &&
                  ScenarioJson.SameJson(m["GameId"], refDoc["GameId"]) &&
                  ScenarioJson.SameJson(witness["LoadId"], r["LoadId"]) && ScenarioJson.SameJson(r["LoadId"], m["LastLoadId"]) &&
                  ScenarioJson.SameJson(m["LastLoadId"], refDoc["LoadId"]) &&
                  ScenarioJson.SameJson(witness["SandboxFrame"], r["SandboxFrame"]) && ScenarioJson.SameJson(witness["Turn"], r["Turn"]) &&
                  (rTurn == refStart + done - 1 || rTurn == refStart + done) &&
                  ScenarioJson.GetStrOrNull(witness, "EndGameStatus") == "EndGame" &&
                  ScenarioJson.GetStrOrNull(board, "EndGameStatus") == "EndGame" &&
                  (!refDoc.ContainsKey("Verified") || ScenarioJson.GetBoolOrFalse(refDoc, "Verified")) &&
                  ScenarioJson.SameJson(r["DefinitionName"], board["DefinitionName"]) &&
                  ScenarioJson.SameJson(r["TriggeredConditionType"], board["TriggeredConditionType"]) &&
                  !string.IsNullOrWhiteSpace(ScenarioJson.GetStrOrNull(r, "DefinitionName")) &&
                  !string.IsNullOrWhiteSpace(ScenarioJson.GetStrOrNull(r, "TriggeredConditionType")) &&
                  orderInts.Count == n && orderInts.OrderBy(x => x).SequenceEqual(Enumerable.Range(0, (int)n).Select(x => (long)x)) &&
                  scores.Count == n && scores.All(v => ScenarioJson.IsNumber(v, out _)) &&
                  ReadLong(r["FirstPlaceEmpireIndex"]) == orderInts[0] &&
                  ScenarioJson.SameJson(r["Standings"], expectedStandings) &&
                  VerifyTerminalExtras(m, witness, orderInts, scores, refStart, rTurn, runDir, ReadLong(refDoc["FingerprintVersion"]), refDoc, r);
        if (!ok) throw new InvalidDataException("game result does not match the original score provider");
        return true;
    }

    private static bool SameExactDecimalNode(JsonNode? a, JsonNode? b) =>
        a != null && b != null &&
        decimal.TryParse(a.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out decimal da) &&
        decimal.TryParse(b.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out decimal db) &&
        da == db;

    internal static bool VerifyTerminalExtrasJson(System.Text.Json.JsonElement m, System.Text.Json.JsonElement w,
        IReadOnlyList<long> orderInts, System.Text.Json.JsonElement scoresEl, long refStart, long rTurn, string runDir = "", long fpv = 0,
        JsonElement reference = default, JsonElement result = default)
    {
        var mj = JsonNode.Parse(m.GetRawText()) as JsonObject;
        var wj = JsonNode.Parse(w.GetRawText()) as JsonObject;
        var sj = JsonNode.Parse(scoresEl.GetRawText()) as JsonArray;
        return mj != null && wj != null && sj != null && VerifyTerminalExtras(mj, wj, orderInts, sj, refStart, rTurn, runDir, fpv,
            reference.ValueKind == JsonValueKind.Object ? JsonObject.Create(reference) : null,
            result.ValueKind == JsonValueKind.Object ? JsonObject.Create(result) : null);
    }

    private static bool TryReadTurnMetricsFloor(string runDir, TerminalPublicationClock? clock, out bool hasMetrics, out long lastPlayed, out bool hasMinFrame, out long minFrame)
    {
        hasMetrics = false; lastPlayed = 0; hasMinFrame = false; minFrame = 0;
        if (string.IsNullOrEmpty(runDir)) return true;
        string p = Path.Combine(runDir, "turn_metrics.jsonl");
        if (!File.Exists(p)) return true;
        List<JsonObject> rows = ReadEvents(p, exactDecimals: clock != null);
        foreach (JsonObject row in rows)
        {
            clock?.Observe(row);
            bool played = !row.TryGetPropertyValue("Played", out JsonNode? pn) || (ScenarioJson.IsBool(pn, out bool pb) && pb);
            if (played && ScenarioJson.IsExactInt(row["Turn"], out long tv) && (!hasMetrics || tv > lastPlayed)) { hasMetrics = true; lastPlayed = tv; }
            if (ScenarioJson.IsExactInt(row["OpeningFrame"], out long ofv) && ofv > 0 && (!hasMinFrame || ofv > minFrame)) { hasMinFrame = true; minFrame = ofv; }
            JsonObject? fol = ScenarioJson.GetObj(row, "Following");
            if (fol != null && ScenarioJson.IsExactInt(fol["Frame"], out long ffv) && ffv > 0 && (!hasMinFrame || ffv > minFrame)) { hasMinFrame = true; minFrame = ffv; }
        }
        return true;
    }

    internal static bool VerifyTerminalExtras(JsonObject m, JsonObject witness,
        IReadOnlyList<long> orderInts, JsonArray scores, long refStart, long rTurn, string runDir = "", long fpv = 0,
        JsonObject? reference = null, JsonObject? official = null)
    {
        if (witness.TryGetPropertyValue("SandboxFrame", out JsonNode? sfNode) &&
            (!ScenarioJson.IsExactInt(sfNode, out long wsf) || wsf < 0))
            return false;
        if (m.ContainsKey("PluginVersion") || witness.ContainsKey("PluginVersion"))
        {
            string? mpv = ScenarioJson.GetStrOrNull(m, "PluginVersion");
            string? wpv = ScenarioJson.GetStrOrNull(witness, "PluginVersion");
            if (string.IsNullOrWhiteSpace(mpv) || string.IsNullOrWhiteSpace(wpv) || mpv != wpv) return false;
        }
        // D03: FameScoreEmpireSorter exact tie-break (truncated int desc, higher EmpireIndex desc) + witness bool parity.
        var observed = new List<(long Seat, decimal TruncFame)>(orderInts.Count);
        foreach (long emp in orderInts)
        {
            if (emp < 0 || emp >= scores.Count ||
                !decimal.TryParse(scores[(int)emp]?.ToJsonString() ?? "", System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out decimal rawScore))
                return false;
            observed.Add((emp, decimal.Truncate(rawScore)));
        }
        var expected = observed.OrderByDescending(p => p.TruncFame).ThenByDescending(p => p.Seat).ToList();
        bool orderOk = observed.SequenceEqual(expected);
        if (witness.TryGetPropertyValue("NativeTieBreakRuleMatched", out JsonNode? witNode) &&
            (!ScenarioJson.IsBool(witNode, out bool witVal) || witVal != orderOk))
            return false;
        if (!orderOk) return false;
        JsonObject? fsb = ScenarioJson.GetObj(witness, "FinalScoreboard");
        if (fsb != null && (string.IsNullOrWhiteSpace(ScenarioJson.GetStrOrNull(fsb, "DefinitionName")) ||
            string.IsNullOrWhiteSpace(ScenarioJson.GetStrOrNull(fsb, "TriggeredConditionType"))))
            return false;
        bool strictV14 = fpv >= 14;
        if (strictV14 && !witness.ContainsKey("InitialEndSignal")) return false;
        if (witness.TryGetPropertyValue("InitialEndSignal", out JsonNode? iesNode))
        {
            if (strictV14 && reference == null && !string.IsNullOrEmpty(runDir))
            {
                string refPath = Path.Combine(runDir, "scenario_reference.json");
                if (File.Exists(refPath)) reference = ScenarioJson.ReadStrictObject(refPath, exactDecimals: true);
            }
            var clock = fpv == 14 && reference != null && official != null ? new TerminalPublicationClock(m, reference) : null;
            TryReadTurnMetricsFloor(runDir, clock, out bool hasMetrics, out long lastPlayed, out bool hasMinFrame, out long minFrame);
            if (strictV14 && !hasMetrics) return false;
            long minTurn = hasMetrics ? lastPlayed : refStart;
            long frameFloor = hasMinFrame ? minFrame : 0L;
            if (iesNode is not JsonObject ies ||
                !ScenarioJson.IsExactInt(ies["Turn"], out long it) || it < minTurn || it > rTurn ||
                !ScenarioJson.IsExactInt(ies["SandboxFrame"], out long isf) || isf < 0 ||
                (it == rTurn && ScenarioJson.IsExactInt(witness["SandboxFrame"], out long fFrame) && isf > fFrame))
                return false;
            if (!VerifyStrictBuildAndSignal(m, reference, witness, fpv, clock, official, out bool split)) return false;
            if (split)
            {
                if (!hasMinFrame || !ScenarioJson.IsExactInt(witness["SandboxFrame"], out long published) ||
                    published != minFrame) return false;
            }
            else if (isf < frameFloor ||
                (ies.ContainsKey("EndGameStatus") && ScenarioJson.GetStrOrNull(ies, "EndGameStatus") != "EndGame") ||
                (ies.ContainsKey("CurrentSandboxState") && ScenarioJson.GetStrOrNull(ies, "CurrentSandboxState") != "SandboxState_GameOver"))
                return false;
        }
        if (strictV14 && !m.ContainsKey("FinalStandings")) return false;
        if (m.TryGetPropertyValue("FinalStandings", out JsonNode? fsNode))
        {
            if (fsNode is not JsonArray fs || fs.Count != orderInts.Count) return false;
            for (int k = 0; k < orderInts.Count; k++)
            {
                long emp = orderInts[k];
                if (fs[k] is not JsonObject row ||
                    !ScenarioJson.IsExactInt(row["FameRank"], out long rk) || rk != k + 1 ||
                    !ScenarioJson.IsExactInt(row["EmpireIndex"], out long ei) || ei != emp ||
                    emp < 0 || emp >= scores.Count || !SameExactDecimalNode(row["FameExact"], scores[(int)emp]))
                    return false;
            }
        }
        return true;
    }

    private static JsonObject ControlEvidence(string runDir, JsonObject manifest, JsonObject refDoc,
        List<JsonObject> metrics, List<JsonObject> calls, List<JsonObject> tools, List<JsonObject> orders)
    {
        string ctrlDir = Path.Combine(runDir, "operator_control");
        string mode = Directory.Exists(ctrlDir) ? "Bound" : "Historical";
        var played = metrics.Where(m => ScenarioJson.IsBool(m["Played"], out bool p) && p).ToList();
        var problems = new SortedDictionary<string, long>(StringComparer.Ordinal);
        void AddProb(string k) => problems[k] = problems.TryGetValue(k, out long c) ? c + 1 : 1;
        long startTurn = ReadLong(refDoc["Turn"]);
        if (played.Count == 0 || played.Count != ReadLong(manifest["TotalTurnsCompleted"]) ||
            !played.Select(m => ReadLong(m["Turn"])).SequenceEqual(Enumerable.Range(0, played.Count).Select(i => startTurn + i)))
            AddProb("MissingTurnBoundary");
        bool? callLinks = null;
        if (ReadLong(refDoc["FingerprintVersion"]) >= 13)
        {
            callLinks = CheckCalls(calls, tools);
            if (!callLinks.Value) AddProb("ProviderToolMismatch");
        }
        if (mode == "Historical" && ReadLong(refDoc["FingerprintVersion"]) >= 12) AddProb("NoControllerJournal");

        var players = new HashSet<long>((ScenarioJson.GetArr(refDoc, "Players") ?? new JsonArray())
            .Where(x => ScenarioJson.IsExactInt(x, out _)).Select(ReadLong));
        var required = new HashSet<(long, long)>();
        long proofCount = 0, decisions = 0, views = 0;
        var callsBy = GroupByTurnSeat(calls);
        var toolsBy = GroupByTurnSeat(tools);
        var ordersBy = GroupByTurnSeat(orders);

        foreach (JsonObject row in played)
        {
            long turn = ReadLong(row["Turn"]);
            if (ReadLong(row["RoundCapAutoFinalizedSessions"]) != 0 ||
                (ScenarioJson.GetArr(row, "RoundCapAutoFinalizedEmpires") is JsonArray autoArr && autoArr.Count > 0))
                AddProb("AutomaticEnd");
            JsonObject? fol = ScenarioJson.GetObj(row, "Following");
            bool nextOk = ScenarioJson.IsExactInt(fol?["Turn"], out long ft) &&
                          (ft == turn + 1 || (ScenarioJson.GetStrOrNull(fol, "Status") == "EndGame" && ft == turn));
            if (!nextOk) AddProb("UnconfirmedTransition");
            var hashes = new Dictionary<long, string>();
            if (mode == "Bound")
            {
                JsonObject proof = ScenarioJson.ReadStrictObject(Path.Combine(ctrlDir, $"turn_{turn:D4}.json"));
                foreach (JsonObject entry in (ScenarioJson.GetArr(proof, "ArchiveSeatSha256") ?? new JsonArray()).OfType<JsonObject>())
                    if (ScenarioJson.IsExactInt(entry["Seat"], out long s) && ScenarioJson.GetStrOrNull(entry, "Sha256") is string sh)
                        hashes[s] = sh;
                proofCount++;
            }
            foreach (JsonObject e in (ScenarioJson.GetArr(row, "Empires") ?? new JsonArray()).OfType<JsonObject>())
            {
                if (!ScenarioJson.GetBoolOrFalse(e, "IsAlive") || !ScenarioJson.IsExactInt(e["EmpireIndex"], out long si) || !players.Contains(si))
                    continue;
                var key = (turn, si);
                required.Add(key);
                string seatDir = Path.Combine(runDir, "turns", $"turn_{turn:D4}", $"empire_{si}");
                if (hashes.TryGetValue(si, out string? expectedSha))
                {
                    byte[] raw = ScenarioJson.DecompressGzipNoSymlink(Path.Combine(seatDir, "human_view.json.gz"));
                    JsonObject meta = ScenarioJson.GetObj(ScenarioJson.ReadStrictObjectFromBytes(raw), "Meta") ?? new JsonObject();
                    if (ScenarioJson.Sha256HexUpper(raw) != expectedSha || ReadLong(meta["EmpireIndex"]) != si ||
                        ReadLong(meta["Turn"]) != turn || ScenarioJson.Prop(meta, "WorldSeed") != null ||
                        !ScenarioJson.SameJson(meta["GameId"], refDoc["GameId"]) || !ScenarioJson.SameJson(meta["LoadId"], refDoc["LoadId"]) ||
                        !ScenarioJson.SameJson(meta["SandboxFrame"], row["OpeningFrame"]))
                        AddProb("OpeningMismatch");
                    else views++;
                }
                List<JsonObject> cc = callsBy.TryGetValue(key, out List<JsonObject>? cl) ? cl : new List<JsonObject>();
                if (cc.Count == 0 || cc.Any(c => ReadLong(c["HttpStatusCode"]) != 200 || !ScenarioJson.GetBoolOrFalse(c, "Succeeded") ||
                                                 string.IsNullOrEmpty(ScenarioJson.GetStrOrNull(c, "RequestedModel")) ||
                                                 !ScenarioJson.SameJson(c["ServedModel"], c["RequestedModel"])))
                    AddProb("NoCleanProviderChain");
                List<JsonObject> tt = toolsBy.TryGetValue(key, out List<JsonObject>? tl) ? tl : new List<JsonObject>();
                List<JsonObject> aa = ordersBy.TryGetValue(key, out List<JsonObject>? al) ? al : new List<JsonObject>();
                if (VerifyDecision(seatDir, refDoc, turn, si, tt, aa)) decisions++;
                else AddProb("NoLinkedPlayerRelease");
            }
        }
        if (callsBy.Keys.Concat(toolsBy.Keys).Concat(ordersBy.Keys).Any(k => !required.Contains(k))) AddProb("UnexpectedTurnOrSeat");
        if (mode == "Bound" && Directory.EnumerateFiles(ctrlDir, "turn_*.json").Count() != played.Count) AddProb("ExtraControlRecords");
        var disc = new JsonObject();
        foreach (var kv in problems) disc[kv.Key] = kv.Value;
        long majorCount = ReadLong(manifest["NumberOfMajorEmpires"]);
        return new JsonObject
        {
            ["Mode"] = mode, ["ControlledOpenings"] = proofCount, ["VerifiedSeatViews"] = views,
            ["RequiredSeatTurns"] = required.Count, ["ExplicitReadyOrders"] = decisions,
            ["AllMajorSeatsSelected"] = players.SetEquals(Enumerable.Range(0, (int)majorCount).Select(i => (long)i)),
            ["ProviderToolsLinked"] = callLinks.HasValue ? (JsonNode?)JsonValue.Create(callLinks.Value) : null,
            ["Discrepancies"] = disc,
            ["ControlEvidenceComplete"] = problems.Count == 0 && mode == "Bound" && required.Count > 0 &&
                                          ScenarioJson.GetStrOrNull(manifest, "Status") == "Completed"
        };
    }

    private static bool CheckCalls(List<JsonObject> calls, List<JsonObject> tools)
    {
        var bySeq = new Dictionary<long, (JsonObject Call, Dictionary<string, int> Counts)>();
        foreach (JsonObject c in calls)
        {
            if (!ScenarioJson.IsExactInt(c["CallSequence"], out long seq) || seq <= 0 || bySeq.ContainsKey(seq)) return false;
            JsonArray? rows = ScenarioJson.GetArr(c, "ReturnedToolDigests");
            if (rows == null) return false;
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (JsonNode? dn in rows)
            {
                if (!ScenarioJson.IsStr(dn, out string d) || !ScenarioJson.IsHex64(d, upperOnly: true)) return false;
                counts[d] = counts.TryGetValue(d, out int prev) ? prev + 1 : 1;
            }
            bySeq[seq] = (c, counts);
        }
        if (!bySeq.Keys.OrderBy(x => x).SequenceEqual(Enumerable.Range(1, calls.Count).Select(i => (long)i))) return false;
        foreach (JsonObject t in tools)
        {
            if (!ScenarioJson.IsExactInt(t["ProviderCallSequence"], out long seq) || !bySeq.TryGetValue(seq, out var entry)) return false;
            if (!ScenarioJson.GetBoolOrFalse(entry.Call, "Succeeded") ||
                !ScenarioJson.SameJson(t["Turn"], entry.Call["Turn"]) ||
                !ScenarioJson.SameJson(t["EmpireIndex"], entry.Call["EmpireIndex"]) ||
                !ScenarioJson.SameJson(t["Round"], entry.Call["Round"]) ||
                (ScenarioJson.GetBoolOrFalse(t, "Succeeded") && !ScenarioJson.GetBoolOrFalse(entry.Call, "ParseSucceeded")))
                return false;
            string dig = ScenarioJson.Sha256Utf8Upper(
                ScenarioJson.Sha256Utf8Upper(ScenarioJson.GetStrOrNull(t, "ToolCallId") ?? string.Empty) +
                ScenarioJson.Sha256Utf8Upper(ScenarioJson.GetStrOrNull(t, "ToolName") ?? string.Empty) +
                ScenarioJson.Sha256Utf8Upper(ScenarioJson.GetStrOrNull(t, "ArgumentsJson") ?? string.Empty));
            if (!entry.Counts.TryGetValue(dig, out int rem) || rem < 1) return false;
            entry.Counts[dig] = rem - 1;
        }
        return bySeq.Values.All(x => x.Counts.Values.All(v => v == 0));
    }

    private static bool VerifyDecision(string seatDir, JsonObject refDoc, long turn, long seat, List<JsonObject> tools, List<JsonObject> orders)
    {
        string marker = Path.Combine(seatDir, "session_complete.marker");
        if (!File.Exists(marker)) return false;
        ScenarioJson.NoSymlink(marker);
        JsonObject rec = ScenarioJson.ReadStrictObject(marker);
        if (!Guid.TryParse(ScenarioJson.GetStrOrNull(rec, "Id"), out Guid tok) || tok == Guid.Empty) return false;
        string attempt = Path.Combine(seatDir, "session_complete.marker." + tok.ToString("N") + ".attempt");
        string? callId = ScenarioJson.GetStrOrNull(rec, "CallId");
        if (string.IsNullOrEmpty(callId) || !File.Exists(attempt)) return false;
        ScenarioJson.NoSymlink(attempt);
        if (!ScenarioJson.SameJson(ScenarioJson.ReadStrictObject(attempt), rec) ||
            !ScenarioJson.SameJson(rec["GameId"], refDoc["GameId"]) || !ScenarioJson.SameJson(rec["LoadId"], refDoc["LoadId"]) ||
            ReadLong(rec["Turn"]) != turn || ReadLong(rec["Seat"]) != seat) return false;
        var gates = tools.Where(t => ScenarioJson.GetStrOrNull(t, "ToolName") == "end_turn" &&
                                     ScenarioJson.GetStrOrNull(t, "ToolCallId") == callId &&
                                     ScenarioJson.GetBoolOrFalse(t, "Succeeded") && ScenarioJson.GetBoolOrFalse(t, "IsEndTurnGate")).ToList();
        var readies = orders.Where(o => ScenarioJson.GetStrOrNull(o, "ActionType") == "end_turn" &&
                                        ScenarioJson.GetStrOrNull(o, "ActionId") == callId).ToList();
        if (gates.Count != 1 || readies.Count != 1) return false;
        JsonObject r = readies[0];
        return ScenarioJson.GetStrOrNull(r, "OrderType") == "OrderEmpireReady" &&
               ScenarioJson.GetStrOrNull(r, "PhaseKind") == "BarrierRelease" &&
               ScenarioJson.GetStrOrNull(r, "Outcome") == "TurnControl" &&
               ScenarioJson.GetBoolOrFalse(r, "Succeeded") &&
               ScenarioJson.IsBool(r["IsTimeout"], out bool to) && !to &&
               ScenarioJson.GetStrOrNull(r, "OrderResponse") == "Valid" &&
               ScenarioJson.GetStrOrNull(r, "PostOrderResponse") == "Valid";
    }

    private static Dictionary<(long, long), List<JsonObject>> GroupByTurnSeat(List<JsonObject> rows)
    {
        var map = new Dictionary<(long, long), List<JsonObject>>();
        foreach (JsonObject r in rows)
        {
            var key = (ReadLong(r["Turn"]), ReadLong(r["EmpireIndex"]));
            if (!map.TryGetValue(key, out List<JsonObject>? list)) { list = new List<JsonObject>(); map[key] = list; }
            list.Add(r);
        }
        return map;
    }
}
