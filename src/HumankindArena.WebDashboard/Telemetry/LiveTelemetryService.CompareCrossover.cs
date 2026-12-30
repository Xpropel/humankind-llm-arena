using System.Globalization;

namespace HumankindArena.WebDashboard;

public sealed partial class LiveTelemetryService
{
    internal sealed record CompareSeatEntry(
        int EmpireIndex,
        string Model,
        bool IsLlmControlled,
        double? Fame,
        int? Rank,
        bool Winner);

    internal sealed record CompareRunCrossoverInput(
        string RunId,
        string GameId,
        string LoadId,
        int? FirstTurn,
        int? LastTurn,
        int TurnCount,
        int? EmpireCount,
        string? BuildFingerprint,
        int[] LlmSeats,
        List<CompareSeatEntry> Seats);

    /// <summary>
    /// R29 (P1-5): Auto-detects 2..K crossover / seat-swap experiment arms (same map/GameId,
    /// distinct LoadIds, matching turn span/build/seats, rotating models across seats) and computes
    /// seat-adjusted / paired model deltas to eliminate spawn and map bias.
    /// </summary>
    internal static object BuildCrossoverAnalysis(IReadOnlyList<CompareRunCrossoverInput> runs, bool? sameBuild)
    {
        var warnings = new List<string>();
        if (runs.Count < 2)
        {
            warnings.Add("Select at least 2 runs to evaluate crossover / seat-swap comparability.");
            return new
            {
                detected = false,
                mode = "none",
                strictComparable = false,
                checks = new
                {
                    runCount = runs.Count,
                    sameGameId = false,
                    distinctLoadIds = false,
                    sameTurnSpan = false,
                    sameEmpireCount = false,
                    samePlayerSeats = false,
                    sameBuild = sameBuild == true,
                    sameModelSet = false,
                    modelsRotatedAcrossSeats = false,
                    balancedRotation = false
                },
                warnings,
                seatMatrix = Array.Empty<object>(),
                pairedModelSummary = Array.Empty<object>()
            };
        }

        bool sameGameId = runs.All(r => !string.IsNullOrEmpty(r.GameId)) &&
                          runs.Select(r => r.GameId).Distinct(StringComparer.Ordinal).Count() == 1;
        bool allHaveLoadId = runs.All(r => !string.IsNullOrEmpty(r.LoadId));
        bool distinctLoadIds = allHaveLoadId &&
                               runs.Select(r => r.LoadId).Distinct(StringComparer.Ordinal).Count() == runs.Count;
        bool sameTurnSpan = runs.All(r => r.TurnCount > 0 && r.FirstTurn.HasValue && r.LastTurn.HasValue) &&
                            runs.Select(r => (r.FirstTurn, r.LastTurn, r.TurnCount)).Distinct().Count() == 1;
        int EffectiveEmpireCount(CompareRunCrossoverInput r) => r.EmpireCount is > 0 ? r.EmpireCount.Value : r.Seats.Count;
        bool sameEmpireCount = runs.Select(EffectiveEmpireCount).Distinct().Count() == 1;

        var firstLlmSeats = runs[0].LlmSeats;
        bool samePlayerSeats = firstLlmSeats.Length >= 2 &&
                               runs.All(r => r.LlmSeats.SequenceEqual(firstLlmSeats));

        var llmSeatSet = new HashSet<int>(firstLlmSeats);
        var perRunSeatModel = new List<Dictionary<int, string>>(runs.Count);
        var perRunModelMultiSet = new List<string>(runs.Count);
        var unionModels = new SortedSet<string>(StringComparer.Ordinal);
        bool allLlmSeatsNamed = samePlayerSeats;

        foreach (var r in runs)
        {
            var map = new Dictionary<int, string>();
            foreach (var s in r.Seats)
            {
                if (llmSeatSet.Contains(s.EmpireIndex) && !string.IsNullOrEmpty(s.Model))
                {
                    map[s.EmpireIndex] = s.Model;
                    unionModels.Add(s.Model);
                }
            }
            if (samePlayerSeats && map.Count != firstLlmSeats.Length)
                allLlmSeatsNamed = false;
            perRunSeatModel.Add(map);
            var sortedModels = map.Values.OrderBy(m => m, StringComparer.Ordinal).ToArray();
            perRunModelMultiSet.Add(string.Join("|", sortedModels));
        }

        bool sameModelSet = allLlmSeatsNamed &&
                            unionModels.Count >= 2 &&
                            perRunModelMultiSet.Distinct(StringComparer.Ordinal).Count() == 1;

        var assignmentVectors = perRunSeatModel
            .Select(m => string.Join(",", firstLlmSeats.Select(s => $"{s}={(m.TryGetValue(s, out var v) ? v : "")}")))
            .ToList();
        bool distinctAssignments = assignmentVectors.Distinct(StringComparer.Ordinal).Count() == runs.Count;
        bool anySeatRotated = samePlayerSeats && firstLlmSeats.Any(s =>
            perRunSeatModel.Select(m => m.TryGetValue(s, out var v) ? v : string.Empty)
                .Where(v => !string.IsNullOrEmpty(v))
                .Distinct(StringComparer.Ordinal)
                .Count() >= 2);
        bool modelsRotatedAcrossSeats = sameModelSet && distinctAssignments && anySeatRotated;

        bool balancedRotation = false;
        if (modelsRotatedAcrossSeats && unionModels.Count > 0)
        {
            var pairCounts = new List<int>();
            foreach (int seat in firstLlmSeats)
            {
                foreach (string model in unionModels)
                {
                    int c = perRunSeatModel.Count(m => m.TryGetValue(seat, out var v) && string.Equals(v, model, StringComparison.Ordinal));
                    pairCounts.Add(c);
                }
            }
            balancedRotation = pairCounts.Count > 0 && pairCounts.All(c => c > 0 && c == pairCounts[0]);
        }

        bool detected = sameGameId && samePlayerSeats && sameModelSet && modelsRotatedAcrossSeats;
        string mode = !detected
            ? "none"
            : (runs.Count == 2 && balancedRotation ? "two_arm_seat_swap"
                : (balancedRotation ? "balanced_k_way_crossover" : "partial_seat_rotation"));
        bool strictComparable = detected && distinctLoadIds && sameTurnSpan && sameEmpireCount && sameBuild == true && balancedRotation;

        if (!sameGameId) warnings.Add("Runs do not share a single non-empty GameId (different map/spawn).");
        if (!distinctLoadIds) warnings.Add(allHaveLoadId ? "Duplicate LoadId detected across runs." : "One or more runs are missing LoadId.");
        if (!sameTurnSpan) warnings.Add("Turn spans differ across compared runs.");
        if (!sameEmpireCount) warnings.Add("Major empire counts differ across runs.");
        if (!samePlayerSeats) warnings.Add("LLM-controlled seat indices differ or fewer than 2 LLM seats.");
        if (sameBuild != true) warnings.Add("Build fingerprints differ or are unavailable.");
        if (sameGameId && samePlayerSeats && !modelsRotatedAcrossSeats)
            warnings.Add("Models are not rotated across distinct seats.");
        else if (detected && !balancedRotation)
            warnings.Add("Seat-model rotation is incomplete (unbalanced seat exposure).");

        // Build seatMatrix and pairedModelSummary when we have comparable seats
        var matrixSeats = samePlayerSeats
            ? firstLlmSeats
            : runs.SelectMany(r => r.Seats.Where(s => s.IsLlmControlled).Select(s => s.EmpireIndex)).Distinct().OrderBy(x => x).ToArray();

        var seatMeanFameMap = new Dictionary<int, double>();
        var seatRunFameBySeat = new Dictionary<int, List<(string Model, double Fame)>>();
        var seatMatrix = new List<object>(matrixSeats.Length);

        foreach (int seatIdx in matrixSeats)
        {
            var assignments = new List<object>(runs.Count);
            var fames = new List<double>();
            var pairs = new List<(string Model, double Fame)>();
            foreach (var r in runs)
            {
                var entry = r.Seats.FirstOrDefault(s => s.EmpireIndex == seatIdx);
                if (entry == null) continue;
                assignments.Add(new
                {
                    runId = r.RunId,
                    model = entry.Model,
                    fame = entry.Fame.HasValue ? Math.Round(entry.Fame.Value, 1) : (double?)null,
                    rank = entry.Rank,
                    winner = entry.Winner
                });
                if (entry.Fame.HasValue)
                {
                    fames.Add(entry.Fame.Value);
                    if (!string.IsNullOrEmpty(entry.Model))
                        pairs.Add((entry.Model, entry.Fame.Value));
                }
            }
            double? seatMean = fames.Count > 0 ? fames.Average() : null;
            if (seatMean.HasValue) seatMeanFameMap[seatIdx] = seatMean.Value;
            seatRunFameBySeat[seatIdx] = pairs;
            seatMatrix.Add(new
            {
                empireIndex = seatIdx,
                seatMeanFame = seatMean.HasValue ? Math.Round(seatMean.Value, 2) : (double?)null,
                assignments
            });
        }

        var pairedModelSummary = new List<object>();
        if (detected)
        {
            var accum = new Dictionary<string, (List<int> Seats, List<double> Fames, List<double> SeatAdjDeltas, List<double> PeerDeltas, List<int> Ranks, int Wins)>(StringComparer.Ordinal);
            foreach (var r in runs)
            {
                foreach (var s in r.Seats)
                {
                    if (!llmSeatSet.Contains(s.EmpireIndex) || string.IsNullOrEmpty(s.Model)) continue;
                    if (!accum.TryGetValue(s.Model, out var a))
                        a = (new List<int>(), new List<double>(), new List<double>(), new List<double>(), new List<int>(), 0);
                    a.Seats.Add(s.EmpireIndex);
                    if (s.Fame.HasValue)
                    {
                        a.Fames.Add(s.Fame.Value);
                        if (seatMeanFameMap.TryGetValue(s.EmpireIndex, out double sMean))
                            a.SeatAdjDeltas.Add(s.Fame.Value - sMean);
                        if (seatRunFameBySeat.TryGetValue(s.EmpireIndex, out var seatObs))
                        {
                            var peerFames = seatObs
                                .Where(p => !string.Equals(p.Model, s.Model, StringComparison.Ordinal))
                                .Select(p => p.Fame)
                                .ToList();
                            if (peerFames.Count > 0)
                                a.PeerDeltas.Add(s.Fame.Value - peerFames.Average());
                        }
                    }
                    if (s.Rank.HasValue) a.Ranks.Add(s.Rank.Value);
                    if (s.Winner) a.Wins++;
                    accum[s.Model] = a;
                }
            }

            pairedModelSummary = accum
                .OrderByDescending(kv => kv.Value.SeatAdjDeltas.Count > 0 ? kv.Value.SeatAdjDeltas.Average() : double.NegativeInfinity)
                .ThenByDescending(kv => kv.Value.Wins)
                .ThenByDescending(kv => kv.Value.Fames.Count > 0 ? kv.Value.Fames.Average() : double.NegativeInfinity)
                .ThenBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => (object)new
                {
                    model = kv.Key,
                    appearances = kv.Value.Seats.Count,
                    seatsPlayed = kv.Value.Seats.Distinct().OrderBy(x => x).ToArray(),
                    totalFame = kv.Value.Fames.Count > 0 ? Math.Round(kv.Value.Fames.Sum(), 1) : (double?)null,
                    avgFame = kv.Value.Fames.Count > 0 ? Math.Round(kv.Value.Fames.Average(), 2) : (double?)null,
                    meanSeatAdjustedDelta = kv.Value.SeatAdjDeltas.Count > 0 ? Math.Round(kv.Value.SeatAdjDeltas.Average(), 2) : (double?)null,
                    pairedVsPeerMeanDelta = kv.Value.PeerDeltas.Count > 0 ? Math.Round(kv.Value.PeerDeltas.Average(), 2) : (double?)null,
                    wins = kv.Value.Wins,
                    avgRank = kv.Value.Ranks.Count > 0 ? Math.Round(kv.Value.Ranks.Average(), 2) : (double?)null
                })
                .ToList();
        }

        return new
        {
            detected,
            mode,
            strictComparable,
            checks = new
            {
                runCount = runs.Count,
                sameGameId,
                distinctLoadIds,
                sameTurnSpan,
                sameEmpireCount,
                samePlayerSeats,
                sameBuild = sameBuild == true,
                sameModelSet,
                modelsRotatedAcrossSeats,
                balancedRotation
            },
            warnings,
            seatMatrix,
            pairedModelSummary
        };
    }
}
