using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.WebDashboard;

internal sealed partial class RunAnalyticsIndexer
{
    private static bool IsTradeBuyCancel(string op, string argsJson) =>
        op.Equals("cancel", StringComparison.OrdinalIgnoreCase) ||
        (op.Equals("reduce", StringComparison.OrdinalIgnoreCase) && ExtractJsonInt(argsJson, "count", -1) == 0);

    // ==================== CORE SYNTHESIS ====================
    private string BuildAndSerializeAnalyticsLocked(bool indexing)
    {
        var snaps = _turnSnapshots.Values.ToList();
        if (snaps.Count == 0)
        {
            return JsonSerializer.Serialize(new
            {
                runId = _runId,
                indexing,
                readyCount = 0,
                totalCount = _totalTurnDirsFound
            });
        }

        var latest = snaps[^1];
        var empireIds = latest.Empires.Keys.OrderBy(x => x).ToList();

        // Index tool calls by (turn, empire) + aggregate cross-border trade flow & grievances!
        var toolsByTurnEmp = new Dictionary<(int Turn, int Emp), List<CausalToolAction>>();
        var tradeFlows = new Dictionary<(int Buyer, int Seller), (int BuyCount, int CancelCount, HashSet<string> Resources)>();
        var grievanceCounts = new Dictionary<(int From, int To), int>();

        foreach (var act in _cachedToolActions)
        {
            var key = (act.Turn, act.EmpireIndex);
            if (!toolsByTurnEmp.TryGetValue(key, out var bucket))
            {
                bucket = new List<CausalToolAction>();
                toolsByTurnEmp[key] = bucket;
            }
            bucket.Add(act);

            if (act.ToolName.Equals("trade_buy", StringComparison.OrdinalIgnoreCase))
            {
                int partner = ExtractJsonInt(act.ArgsJson, "empireId", -1);
                if (partner >= 0 && partner != act.EmpireIndex)
                {
                    string op = ExtractJsonField(act.ArgsJson, "op");
                    string res = FormatResource(ExtractJsonField(act.ArgsJson, "resource"));
                    var fk = (act.EmpireIndex, partner);
                    if (!tradeFlows.TryGetValue(fk, out var tf)) tf = (0, 0, new HashSet<string>());
                    if (IsTradeBuyCancel(op, act.ArgsJson)) tf.CancelCount++;
                    else { tf.BuyCount++; if (!string.IsNullOrEmpty(res)) tf.Resources.Add(res); }
                    tradeFlows[fk] = tf;
                }
            }
            else if (act.ToolName.Equals("grievance", StringComparison.OrdinalIgnoreCase))
            {
                int partner = ExtractJsonInt(act.ArgsJson, "empireId", -1);
                if (partner >= 0 && partner != act.EmpireIndex)
                {
                    var gk = (act.EmpireIndex, partner);
                    grievanceCounts[gk] = grievanceCounts.TryGetValue(gk, out int c) ? c + 1 : 1;
                }
            }
        }

        var series = new List<object>(snaps.Count);
        var causalByTurnEmp = new Dictionary<(int Turn, int Emp), List<CausalBadge>>();
        var eraLineage = new Dictionary<int, List<EraStepRecord>>();
        var civicFirstTurn = new Dictionary<(int Emp, string CivicDef), (int Turn, string ChoiceRaw, string Shift)>();
        var religionFollowersHistory = new Dictionary<int, List<int[]>>();
        var religionHistoricalFounder = new Dictionary<int, int>(); // Preserves founder even if dissolved later (e.g. Ming Rel#6 -> State Atheism!)
        var religionTenetTurns = new Dictionary<(int RelIdx, string Tenet), int>();
        var religionAnnotations = new List<object>();
        var bilateralSpans = new Dictionary<string, List<DiploSpanRecord>>();
        var bilateralMilestones = new Dictionary<string, List<BilateralEventRecord>>();

        foreach (int id in empireIds)
            eraLineage[id] = new List<EraStepRecord>();

        void AddCausal(int turn, int emp, string kind, string label, string detail, string[] metrics)
        {
            var k = (turn, emp);
            if (!causalByTurnEmp.TryGetValue(k, out var list))
            {
                list = new List<CausalBadge>();
                causalByTurnEmp[k] = list;
            }
            if (list.Count < 8 && !list.Any(x => x.Label == label))
                list.Add(new CausalBadge(kind, label, detail, metrics));
        }

        TurnAnalyticsSnapshot? prev = null;
        var seenReligions = new HashSet<int>();
        var seenTenets = new HashSet<(int RelIdx, string Tenet)>();
        var seenWondersClaimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenWondersBuilt = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var prevDiploPairState = new Dictionary<string, (string NormState, HashSet<string> MajorAgrs)>();

        for (int si = 0; si < snaps.Count; si++)
        {
            var cur = snaps[si];
            int t = cur.Turn;

            // 1. Multi-empire numeric time series
            var empMetrics = new Dictionary<int, object>();
            foreach (var kv in cur.Empires)
            {
                var e = kv.Value;
                _toolErrorsByTurnEmp.TryGetValue((t, kv.Key), out var errStats);
                empMetrics[kv.Key] = new
                {
                    fame = ObservedValue.Rounded(e.Fame, 1),
                    moneyStock = ObservedValue.Rounded(e.MoneyStock, 0),
                    moneyNet = ObservedValue.Rounded(e.MoneyNet, 1),
                    influenceStock = ObservedValue.Rounded(e.InfluenceStock, 0),
                    influenceNet = ObservedValue.Rounded(e.InfluenceNet, 1),
                    scienceNet = ObservedValue.Rounded(e.ResearchNet, 1),
                    stability = ObservedValue.Rounded(e.Stability, 0),
                    faith = ObservedValue.Rounded(e.FaithTotal, 0),
                    combatStrength = ObservedValue.Rounded(e.CombatStrength, 0),
                    techCount = e.CompletedTechs,
                    districtCount = e.UrbanDistrictCount,
                    cityCount = e.CityCount,
                    toolErrorCount = errStats.ToolErrorCount,
                    timeoutCount = errStats.TimeoutCount
                };
            }
            series.Add(new { t, e = empMetrics });

            // 2. Era lineage initial capture + transitions
            foreach (var kv in cur.Empires)
            {
                int emp = kv.Key;
                var ce = kv.Value;
                if (ce.EraIndex is not int era) continue;
                if (!eraLineage.TryGetValue(emp, out var lin)) continue;
                if (lin.Count == 0)
                {
                    lin.Add(new EraStepRecord(t, era, string.IsNullOrWhiteSpace(ce.FactionName) ? "Nomadic tribe" : ce.FactionName, ce.Affinity));
                }
                else
                {
                    var last = lin[^1];
                    if (ce.EraIndex > last.Era || (!string.IsNullOrWhiteSpace(ce.FactionName) && ce.FactionName != last.FactionName && ce.EraIndex >= last.Era))
                    {
                        lin.Add(new EraStepRecord(t, era, ce.FactionName, ce.Affinity));
                        AddCausal(t, emp, "era", $"Era {ce.EraIndex} · {ce.FactionName}", $"{last.FactionName} advanced to {ce.FactionName} in Era {ce.EraIndex}", new[] { "fame", "moneyNet", "scienceNet", "influenceNet", "combatStrength" });
                    }
                }
            }

            // 3. Complete T1..Now Religion tracking (INCLUDING #0 Animism AND preserving historical founders!)
            foreach (var rel in cur.Religions.Values)
            {
                if (rel.ReligionIndex == 2) continue; // skip minor-faction noise
                if (rel.FounderEmpireIndex >= 0 && !religionHistoricalFounder.ContainsKey(rel.ReligionIndex))
                    religionHistoricalFounder[rel.ReligionIndex] = rel.FounderEmpireIndex;

                bool active = rel.FollowersCount > 0 || rel.HolySitesCount > 0 || rel.FounderEmpireIndex >= 0 || rel.ReligionIndex == 0 || rel.ReligionIndex == 1;
                if (!active) continue;

                if (!religionFollowersHistory.TryGetValue(rel.ReligionIndex, out var rHist))
                {
                    rHist = new List<int[]>();
                    religionFollowersHistory[rel.ReligionIndex] = rHist;
                }
                if (si == 0 || si == snaps.Count - 1 || rHist.Count == 0 ||
                    rHist[^1][1] != rel.FollowersCount || rHist[^1][2] != rel.HolySitesCount || si % 6 == 0)
                {
                    rHist.Add(new[] { t, rel.FollowersCount, rel.HolySitesCount });
                }

                if (rel.FounderEmpireIndex >= 0 && seenReligions.Add(rel.ReligionIndex) && prev != null)
                {
                    string fName = FormatEmpShort(cur.Empires, rel.FounderEmpireIndex);
                    religionAnnotations.Add(new { t, emp = rel.FounderEmpireIndex, label = $"Founded the {fName} faith" });
                    AddCausal(t, rel.FounderEmpireIndex, "religion", $"Founded the {fName} faith", $"An independent religion was established", new[] { "faith", "stability", "fame" });
                }

                foreach (var tn in rel.AdoptedTenets)
                {
                    if (string.IsNullOrEmpty(tn)) continue;
                    var tk = (rel.ReligionIndex, tn);
                    if (seenTenets.Add(tk))
                    {
                        religionTenetTurns[tk] = t;
                        if (prev != null && rel.FounderEmpireIndex >= 0 && !tn.Contains("Animist", StringComparison.OrdinalIgnoreCase) && !tn.Contains("Atheist", StringComparison.OrdinalIgnoreCase))
                        {
                            string tenet = FormatTenet(tn);
                            AddCausal(t, rel.FounderEmpireIndex, "religion", $"Adopted {tenet}", $"New tenet unlocked", new[] { "faith", "stability", "scienceNet", "moneyNet" });
                        }
                    }
                }
            }

            // 4. Wonders claimed and built
            foreach (var w in cur.Wonders)
            {
                if (w.ClaimedByEmpireIndex < 0) continue;
                string wonder = FormatWonder(string.IsNullOrWhiteSpace(w.LocalizedName) ? w.DefinitionName : w.LocalizedName);
                if (seenWondersClaimed.Add(w.DefinitionName) && prev != null)
                {
                    AddCausal(t, w.ClaimedByEmpireIndex, "wonder", $"Claimed {wonder}", $"Spent Influence to claim a wonder", new[] { "influenceStock", "fame" });
                }
                if (string.Equals(w.Status, "Built", StringComparison.OrdinalIgnoreCase) && seenWondersBuilt.Add(w.DefinitionName) && prev != null)
                {
                    AddCausal(t, w.ClaimedByEmpireIndex, "wonder", $"Built {wonder}", $"Wonder completed (+{w.FameReward} Fame and city bonuses)", new[] { "fame", "stability", "moneyNet", "scienceNet", "influenceNet" });
                }
            }

            // 5. Per-empire structural diffs vs previous turn
            if (prev != null)
            {
                foreach (var kv in cur.Empires)
                {
                    int emp = kv.Key;
                    var ce = kv.Value;
                    if (!prev.Empires.TryGetValue(emp, out var pe)) continue;

                    // 5a. Civics
                    foreach (var ck in ce.EnactedCivics)
                    {
                        if (!pe.EnactedCivics.TryGetValue(ck.Key, out var oldChoice) || oldChoice.ChoiceName != ck.Value.ChoiceName)
                        {
                            civicFirstTurn[(emp, ck.Key)] = (t, ck.Value.ChoiceName, ck.Value.IdeologicalShift);
                            string choice = FormatCivicChoice(ck.Value.ChoiceName, ck.Value.CivicName);
                            string topic = FormatCivicTitle(ck.Key, ck.Value.CivicName);
                            AddCausal(t, emp, "civic", $"Enacted {choice}", $"{topic} · {choice}", new[] { "influenceStock", "stability", "moneyNet", "scienceNet" });
                        }
                    }

                    // 5b. State Religion conversion (e.g. Ming State Atheism!)
                    if (ce.StateReligionIndex != pe.StateReligionIndex && ce.StateReligionIndex >= 0)
                    {
                        string relLabel = FormatReligionDisplayName(ce.StateReligionIndex, cur.Religions, religionHistoricalFounder, latest.Empires);
                        if (ce.StateReligionIndex == 1)
                        {
                            religionAnnotations.Add(new { t, emp, label = $"{FormatEmpShort(latest.Empires, emp)} adopted State Atheism" });
                        }
                        AddCausal(t, emp, "religion", $"Adopted {relLabel}", $"New state religion. Check Faith and Science.", new[] { "faith", "stability", "scienceNet" });
                    }

                    // 5c. Tech completion
                    if (ce.CompletedTechs > pe.CompletedTechs)
                    {
                        int deltaTech = ce.CompletedTechs - pe.CompletedTechs;
                        string techName = !string.IsNullOrWhiteSpace(pe.ActiveTechName) ? pe.ActiveTechName : $"{deltaTech} technologies";
                        AddCausal(t, emp, "tech", $"Researched {Shorten(techName, 14)}", $"Technologies {pe.CompletedTechs} → {ce.CompletedTechs}", new[] { "scienceNet", "moneyNet", "combatStrength", "fame" });
                    }

                    // 5d. Completed Urban Districts
                    if (ce.UrbanDistrictCount > pe.UrbanDistrictCount)
                    {
                        var newTypes = new Dictionary<string, int>(StringComparer.Ordinal);
                        foreach (var dt in ce.DistrictTypeCounts)
                        {
                            pe.DistrictTypeCounts.TryGetValue(dt.Key, out int oldCnt);
                            if (dt.Value > oldCnt) newTypes[dt.Key] = dt.Value - oldCnt;
                        }
                        if (newTypes.Count > 0)
                        {
                            var topParts = newTypes.OrderByDescending(x => x.Value).Take(2)
                                .Select(x => x.Value > 1 ? $"{x.Key}×{x.Value}" : x.Key);
                            string summary = string.Join(", ", topParts);
                            var mList = new List<string> { "fame", "stability" };
                            if (newTypes.Keys.Any(k => k is "Market Quarter" or "Harbor" or "Wonder" or "Resource district")) mList.Add("moneyNet");
                            if (newTypes.Keys.Any(k => k is "Research Quarter" or "Emblematic district" or "Wonder")) mList.Add("scienceNet");
                            if (newTypes.Keys.Any(k => k is "Makers Quarter" or "Farmers Quarter" or "Commons Quarter")) { mList.Add("moneyNet"); mList.Add("influenceNet"); }
                            if (newTypes.ContainsKey("Holy Site")) mList.Add("faith");
                            AddCausal(t, emp, "build", $"Built {summary}", $"Net district change +{ce.UrbanDistrictCount - pe.UrbanDistrictCount}", mList.ToArray());
                        }
                    }

                    // 5e. City count / cap
                    if (ce.CityCount.HasValue && pe.CityCount.HasValue && ce.CityCount != pe.CityCount)
                    {
                        string verb = ce.CityCount > pe.CityCount ? "City founded or expanded" : "City merged or changed";
                        string extra = ce.CityCap == null ? " (city cap unknown)" : ce.CityCount > ce.CityCap ? $" (over cap, {ce.CityCount}/{ce.CityCap})" : $" ({ce.CityCount}/{ce.CityCap})";
                        AddCausal(t, emp, "city", $"{verb} ({pe.CityCount} → {ce.CityCount})", $"City count{extra}", new[] { "influenceNet", "moneyNet", "scienceNet", "stability", "fame" });
                    }

                    // 5f. Luxury resources increase
                    if (ce.ExtractedLuxuries > pe.ExtractedLuxuries)
                    {
                        int dLux = ce.ExtractedLuxuries - pe.ExtractedLuxuries;
                        AddCausal(t, emp, "resource", $"Luxuries +{dLux}", $"Domestic luxury production rose to {ce.ExtractedLuxuries} (Stability bonus)", new[] { "stability", "moneyNet" });
                    }
                }
            }

            // 6. Bilateral Diplomatic Gantt Spans & Clean Major Milestones (ZERO noisy internal flags!)
            for (int i = 0; i < empireIds.Count; i++)
            {
                for (int j = i + 1; j < empireIds.Count; j++)
                {
                    int a = empireIds[i], b = empireIds[j];
                    string pk = $"{a}-{b}";
                    var relA = cur.Empires.GetValueOrDefault(a)?.Relations.FirstOrDefault(r => r.OtherEmpireIndex == b);
                    string rawSt = relA?.DiplomaticState ?? "Unknown";
                    string normSt = NormalizeDiploState(rawSt);
                    var majorAgrs = relA != null ? ParseMajorAgreements(relA.ActiveAgreements) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    if (!bilateralSpans.TryGetValue(pk, out var spans))
                    {
                        spans = new List<DiploSpanRecord>();
                        bilateralSpans[pk] = spans;
                    }
                    if (spans.Count == 0 || spans[^1].State != normSt)
                        spans.Add(new DiploSpanRecord(normSt, FormatDiploState(normSt), t, t));
                    else
                        spans[^1] = spans[^1] with { EndTurn = t };

                    if (!bilateralMilestones.TryGetValue(pk, out var mList))
                    {
                        mList = new List<BilateralEventRecord>();
                        bilateralMilestones[pk] = mList;
                    }

                    // Observation gaps cannot establish a peace treaty, declaration or agreement.
                    if (normSt == "Unknown" || prev?.Turn != t - 1)
                    {
                        prevDiploPairState[pk] = (normSt, majorAgrs);
                        continue;
                    }
                    if (!prevDiploPairState.TryGetValue(pk, out var prevPair) || prevPair.NormState == "Unknown")
                    {
                        mList.Add(new BilateralEventRecord(t, "state", $"Observed {FormatDiploState(normSt)}"));
                        prevDiploPairState[pk] = (normSt, majorAgrs);
                    }
                    else
                    {
                        if (normSt != prevPair.NormState)
                        {
                            string kind = normSt == "War" ? "war" : (normSt == "Alliance" ? "alliance" : "state");
                            string lbl = normSt == "War" ? "War began"
                                : (prevPair.NormState == "War" ? "War ended"
                                : (normSt == "Alliance" ? "Alliance formed"
                                : $"{FormatDiploState(prevPair.NormState)}→{FormatDiploState(normSt)}"));
                            mList.Add(new BilateralEventRecord(t, kind, lbl));
                            AddCausal(t, a, "diplomacy", $"{FormatEmpShort(latest.Empires, b)} · {lbl}", $"Diplomatic status changed", new[] { "moneyNet", "scienceNet", "stability", "combatStrength" });
                            AddCausal(t, b, "diplomacy", $"{FormatEmpShort(latest.Empires, a)} · {lbl}", $"Diplomatic status changed", new[] { "moneyNet", "scienceNet", "stability", "combatStrength" });
                        }
                        var addedMajor = majorAgrs.Except(prevPair.MajorAgrs).ToList();
                        if (addedMajor.Count > 0 && mList.Count < 14)
                        {
                            string agrStr = string.Join(", ", addedMajor.Take(2).Select(FormatAgreement));
                            mList.Add(new BilateralEventRecord(t, "agreement", $"Signed {agrStr}"));
                        }
                        prevDiploPairState[pk] = (normSt, majorAgrs);
                    }
                }
            }

            // 7. Exact Tool-Call Economic Receipts on Turn t (NO duplicate t+1 spam!)
            foreach (int emp in empireIds)
            {
                if (!toolsByTurnEmp.TryGetValue((t, emp), out var acts)) continue;

                double buyoutGoldTotal = 0;
                int buyoutCount = 0;
                var buyoutItems = new List<string>();
                double tradeGoldSpent = 0;
                var boughtRes = new List<string>();
                var cancelledRes = new List<string>();
                int eventCount = 0;

                foreach (var act in acts)
                {
                    switch (act.ToolName.ToLowerInvariant())
                    {
                        case "city_buyout":
                        {
                            buyoutCount++;
                            // Parse exact Paid=`4114.0` Money and exact item name in `... (`Farmers Quarter (`Extension_Base_Food`)`)`!
                            var mPaid = Regex.Match(act.DiffSummary, @"Paid=`?([\d.]+)`?\s*Money", RegexOptions.IgnoreCase);
                            if (mPaid.Success && double.TryParse(mPaid.Groups[1].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double paid))
                                buyoutGoldTotal += paid;

                            string itemLabel = ParseBuyoutItem(act.DiffSummary);
                            if (!string.IsNullOrEmpty(itemLabel) && !buyoutItems.Contains(itemLabel))
                                buyoutItems.Add(itemLabel);
                            break;
                        }
                        case "trade_buy":
                        {
                            string op = ExtractJsonField(act.ArgsJson, "op");
                            string rz = FormatResource(ExtractJsonField(act.ArgsJson, "resource"));
                            if (IsTradeBuyCancel(op, act.ArgsJson))
                            {
                                if (!string.IsNullOrEmpty(rz) && !cancelledRes.Contains(rz)) cancelledRes.Add(rz);
                            }
                            else
                            {
                                var mTr = Regex.Match(act.DiffSummary, @"Treasury=`?([\d.]+)\s*->\s*([\d.]+)`?", RegexOptions.IgnoreCase);
                                if (mTr.Success &&
                                    double.TryParse(mTr.Groups[1].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double tBefore) &&
                                    double.TryParse(mTr.Groups[2].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double tAfter))
                                {
                                    tradeGoldSpent += Math.Max(0, tBefore - tAfter);
                                }
                                if (!string.IsNullOrEmpty(rz) && !boughtRes.Contains(rz)) boughtRes.Add(rz);
                            }
                            break;
                        }
                        case "use_affinity":
                        {
                            string ab = ExtractJsonField(act.ArgsJson, "ability");
                            string abLabel = FormatAffinityAbility(ab);
                            AddCausal(t, emp, "affinity", abLabel, CleanDiff(act.DiffSummary), new[] { "scienceNet", "moneyNet", "moneyStock", "influenceStock", "stability" });
                            break;
                        }
                        case "city_admin":
                        {
                            string op = ExtractJsonField(act.ArgsJson, "op");
                            string cityAction = op switch
                            {
                                "procession" => "Procession (Faith and Stability)",
                                "attach" => "Attached territory",
                                "upgrade" => "Outpost upgraded to a city",
                                "absorb" => "Merged cities",
                                _ => $"City action · {op}"
                            };
                            AddCausal(t, emp, "city", cityAction, CleanDiff(act.DiffSummary), new[] { "influenceStock", "moneyStock", "stability", "influenceNet" });
                            break;
                        }
                        case "found_outpost":
                            AddCausal(t, emp, "city", "Founded an outpost", "Spent Influence to claim neutral land", new[] { "influenceStock", "fame" });
                            break;
                        case "resolve_event":
                            eventCount++;
                            break;
                    }
                }

                if (buyoutCount > 0)
                {
                    string costTag = buyoutGoldTotal >= 10 ? $"{Math.Round(buyoutGoldTotal):N0} Money" : "Money";
                    string whatTag = buyoutItems.Count > 0 ? string.Join(", ", buyoutItems.Take(2)) + (buyoutCount > 2 ? $" ({buyoutCount} total)" : "") : $"{buyoutCount} projects";
                    AddCausal(t, emp, "spend", $"Buyout · {whatTag} · {costTag}", $"Paid to complete construction ({buyoutCount} purchases)", new[] { "moneyStock", "moneyNet", "scienceNet", "combatStrength" });
                }
                if (boughtRes.Count > 0)
                {
                    string costTag = tradeGoldSpent >= 10 ? $"{Math.Round(tradeGoldSpent):N0} Money" : "Foreign trade";
                    AddCausal(t, emp, "trade", $"{costTag} · Imported {string.Join(", ", boughtRes.Take(3))}", $"Resource imports affect Stability and trade income", new[] { "moneyStock", "moneyNet", "stability" });
                }
                if (cancelledRes.Count > 0)
                {
                    AddCausal(t, emp, "trade", $"Stopped buying {string.Join(", ", cancelledRes.Take(2))}", $"Canceled trade reduces upkeep", new[] { "moneyNet", "stability" });
                }
                if (eventCount > 0)
                {
                    AddCausal(t, emp, "event", eventCount > 1 ? $"Event choice×{eventCount}" : "Event choice", "Narrative event with a one-time effect or ideology shift", new[] { "moneyStock", "influenceStock", "stability", "fame" });
                }
            }

            prev = cur;
        }

        // 8. Ranked Top Causal Inflection Nodes per Metric & per Empire (with deduplicated causal lookup across t and t-1!)
        string[] trackedMetrics = { "fame", "moneyStock", "moneyNet", "scienceNet", "influenceStock", "influenceNet", "stability", "faith", "combatStrength" };
        var inflectionsByMetric = new Dictionary<string, List<object>>();

        double? GetMetricVal(EmpireAnalyticsSnap e, string metric) => metric switch
        {
            "fame" => e.Fame,
            "moneyStock" => e.MoneyStock,
            "moneyNet" => e.MoneyNet,
            "scienceNet" => e.ResearchNet,
            "influenceStock" => e.InfluenceStock,
            "influenceNet" => e.InfluenceNet,
            "stability" => e.Stability,
            "faith" => e.FaithTotal,
            "combatStrength" => e.CombatStrength,
            _ => 0
        };

        List<CausalBadge> GatherCausesForTurn(int turn, int prevTurn, int emp, string metric)
        {
            var found = new List<CausalBadge>();
            void Pull(int srcTurn, bool metricStrict)
            {
                if (!causalByTurnEmp.TryGetValue((srcTurn, emp), out var list)) return;
                foreach (var b in list)
                {
                    if (metricStrict && !b.Metrics.Contains(metric)) continue;
                    if (!found.Any(x => x.Label == b.Label)) found.Add(b);
                }
            }
            // Priority: metric-matched on exact turn t, then metric-matched on action turn t-1 (where buyout/civic resolved into turn t's snapshot!)
            Pull(turn, true);
            if (prevTurn > 0 && found.Count < 3) Pull(prevTurn, true);
            if (found.Count == 0) Pull(turn, false);
            if (found.Count == 0 && prevTurn > 0) Pull(prevTurn, false);
            return found.Take(3).ToList();
        }

        foreach (string metric in trackedMetrics)
        {
            var candidates = new List<(double Score, int Turn, int Emp, double PrevVal, double CurVal, double Delta, List<CausalBadge> Causes)>();

            for (int si = 1; si < snaps.Count; si++)
            {
                var pSnap = snaps[si - 1];
                var cSnap = snaps[si];
                foreach (int emp in empireIds)
                {
                    if (!pSnap.Empires.TryGetValue(emp, out var pe) || !cSnap.Empires.TryGetValue(emp, out var ce)) continue;
                    if (cSnap.Turn != pSnap.Turn + 1 || GetMetricVal(pe, metric) is not double pv ||
                        GetMetricVal(ce, metric) is not double cv) continue;
                    double delta = cv - pv;
                    double absDelta = Math.Abs(delta);
                    if (absDelta < 1e-3) continue;

                    bool meaningful = metric switch
                    {
                        "stability" => absDelta >= 4,
                        "moneyStock" => absDelta >= 150,
                        "influenceStock" => absDelta >= 150,
                        "moneyNet" => absDelta >= 18,
                        "scienceNet" => absDelta >= 14,
                        "influenceNet" => absDelta >= 12,
                        "fame" => absDelta >= 120,
                        "faith" => absDelta >= 15,
                        "combatStrength" => absDelta >= 25,
                        _ => absDelta >= 10
                    };
                    if (!meaningful) continue;

                    var causes = GatherCausesForTurn(cSnap.Turn, pSnap.Turn, emp, metric);
                    double boost = causes.Count > 0 ? 1.55 : 0.65;
                    if ((metric == "moneyStock" || metric == "influenceStock") && delta < 0) boost *= 1.35;
                    if (metric == "stability" && delta < 0) boost *= 1.25;

                    candidates.Add((absDelta * boost, cSnap.Turn, emp, pv, cv, delta, causes));
                }
            }

            var selected = new List<object>();
            foreach (int emp in empireIds)
            {
                var empCands = candidates.Where(x => x.Emp == emp).OrderByDescending(x => x.Score).ToList();
                var chosenTurns = new List<int>();
                foreach (var c in empCands)
                {
                    if (chosenTurns.Count >= 8) break;
                    if (chosenTurns.Any(ct => Math.Abs(ct - c.Turn) <= 6)) continue;
                    chosenTurns.Add(c.Turn);
                    selected.Add(new
                    {
                        t = c.Turn,
                        emp = c.Emp,
                        prev = Math.Round(c.PrevVal, 1),
                        val = Math.Round(c.CurVal, 1),
                        delta = Math.Round(c.Delta, 1),
                        causes = c.Causes.Select(b => new { kind = b.Kind, label = b.Label, detail = b.Detail }).ToList()
                    });
                }
            }
            inflectionsByMetric[metric] = selected;
        }

        // 9. Turn causal dictionary ("turn:emp" -> badges[])
        var turnCausalMap = new Dictionary<string, object>();
        foreach (var kv in causalByTurnEmp)
        {
            if (kv.Value.Count == 0) continue;
            turnCausalMap[$"{kv.Key.Turn}:{kv.Key.Emp}"] = kv.Value.Take(4).Select(b => new
            {
                kind = b.Kind,
                label = b.Label,
                detail = b.Detail
            }).ToList();
        }

        // 10. Civics by empire
        var allEnactedDefs = latest.Empires.Values
            .SelectMany(e => e.EnactedCivics.Keys)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var civicsMatrixOut = allEnactedDefs.Select(def =>
        {
            string rawTopic = latest.Empires.Values
                .Select(e => e.EnactedCivics.TryGetValue(def, out var c) ? c.CivicName : "")
                .FirstOrDefault(s => !string.IsNullOrEmpty(s)) ?? def;

            var byEmp = new Dictionary<int, object?>();
            int earliestTurn = int.MaxValue;
            foreach (int id in empireIds)
            {
                if (latest.Empires[id].EnactedCivics.TryGetValue(def, out var c))
                {
                    civicFirstTurn.TryGetValue((id, def), out var firstInfo);
                    int enT = firstInfo.Turn;
                    if (enT > 0 && enT < earliestTurn) earliestTurn = enT;
                    byEmp[id] = new
                    {
                        choice = FormatCivicChoice(c.ChoiceName, c.CivicName),
                        t = enT,
                        shift = c.IdeologicalShift
                    };
                }
                else
                {
                    byEmp[id] = null;
                }
            }

            return new
            {
                def,
                topic = FormatCivicTitle(def, rawTopic),
                firstTurn = earliestTurn == int.MaxValue ? 9999 : earliestTurn,
                choices = byEmp
            };
        }).OrderBy(r => r.firstTurn).ThenBy(r => r.def).ToList();

        // Compact 4-axis summary per empire
        var ideologySummaryOut = empireIds.Select(emp =>
        {
            var e = latest.Empires[emp];
            return new
            {
                empireIndex = emp,
                enactedCount = e.EnactedCivics.Count,
                axes = e.IdeologyAxes.Select(a => new
                {
                    name = a.AxisName,
                    orientation = FormatOrientation(a.OrientationName, a.AxisName, a.Value),
                    value = Math.Round(a.Value, 0)
                }).ToList()
            };
        }).ToList();

        // 11. Complete T1..Now Religion History (including #0 Animism & preserved founders!)
        var allRelIndices = religionFollowersHistory.Keys
            .Union(latest.Religions.Values.Where(r => r.ReligionIndex != 2 && (r.FollowersCount > 0 || r.HolySitesCount > 0 || r.FounderEmpireIndex >= 0 || r.ReligionIndex == 1)).Select(r => r.ReligionIndex))
            .Distinct()
            .ToList();

        var activeReligionsOut = allRelIndices
            .Select(rIdx =>
            {
                latest.Religions.TryGetValue(rIdx, out var r);
                religionFollowersHistory.TryGetValue(rIdx, out var fHist);
                int? peakFollowers = fHist != null && fHist.Count > 0 ? fHist.Max(x => x[1]) : r?.FollowersCount;
                int? histFounder = religionHistoricalFounder.TryGetValue(rIdx, out int hf)
                    ? hf
                    : (r != null && r.FounderEmpireIndex >= 0 ? r.FounderEmpireIndex : null);
                var adopters = empireIds.Where(id => latest.Empires[id].StateReligionIndex == rIdx).ToList();
                bool isAnimist = rIdx == 0;
                bool isAtheism = rIdx == 1 || (r?.AdoptedTenets != null && r.AdoptedTenets.Any(x => x.Contains("Atheist", StringComparison.OrdinalIgnoreCase)));
                bool dissolved = !isAnimist && !isAtheism && r != null && r.FollowersCount is 0 && peakFollowers is > 0 && adopters.Count == 0;

                var tenets = (r?.AdoptedTenets ?? new List<string>()).Select(tn =>
                {
                    religionTenetTurns.TryGetValue((rIdx, tn), out int uTurn);
                    return new { raw = tn, label = FormatTenet(tn), turn = uTurn };
                }).ToList();

                return new
                {
                    religionIndex = rIdx,
                    name = FormatReligionDisplayName(rIdx, latest.Religions, religionHistoricalFounder, latest.Empires) + (dissolved ? " (dissolved)" : ""),
                    isAnimist,
                    isAtheism,
                    dissolved,
                    founderEmpireIndex = histFounder,
                    followers = r?.FollowersCount,
                    peakFollowers,
                    holySites = r?.HolySitesCount,
                    tier = r?.Tier,
                    adopters,
                    tenets,
                    history = fHist ?? new List<int[]>()
                };
            })
            .Where(x => x.peakFollowers is > 0 || x.holySites is > 0 || x.followers is > 0)
            .OrderByDescending(x => x.followers.HasValue ? 1 : 0)
            .ThenByDescending(x => x.followers)
            .ThenByDescending(x => x.peakFollowers)
            .ToList();

        // 12. Bilateral Diplomacy Gantt Spans, Major Events & Cross-Border Trade Matrix
        var diploPairsOut = new List<object>();
        for (int i = 0; i < empireIds.Count; i++)
        {
            for (int j = i + 1; j < empireIds.Count; j++)
            {
                int a = empireIds[i], b = empireIds[j];
                string pk = $"{a}-{b}";
                var relA = latest.Empires[a].Relations.FirstOrDefault(r => r.OtherEmpireIndex == b);
                string normSt = NormalizeDiploState(relA?.DiplomaticState ?? "Unknown");
                var agrs = relA != null ? ParseMajorAgreements(relA.ActiveAgreements).Select(FormatAgreement).ToList() : new List<string>();
                bilateralSpans.TryGetValue(pk, out var sp);
                bilateralMilestones.TryGetValue(pk, out var evts);

                tradeFlows.TryGetValue((a, b), out var tfAB);
                tradeFlows.TryGetValue((b, a), out var tfBA);
                grievanceCounts.TryGetValue((a, b), out int gAB);
                grievanceCounts.TryGetValue((b, a), out int gBA);

                diploPairsOut.Add(new
                {
                    pairKey = pk,
                    empireA = a,
                    empireB = b,
                    state = normSt,
                    stateZh = FormatDiploState(normSt), // Retain the existing JSON field for older dashboard clients.
                    sinceTurn = relA?.TurnWhenStateBegun,
                    agreements = agrs,
                    warSupportA = ObservedValue.Rounded(relA?.MyWarSupport, 2),
                    warSupportB = ObservedValue.Rounded(relA?.TheirWarSupport, 2),
                    tradesAtoB = tfAB.BuyCount,
                    tradesBtoA = tfBA.BuyCount,
                    tradeRes = (tfAB.Resources ?? new HashSet<string>()).Union(tfBA.Resources ?? new HashSet<string>()).Take(5).ToList(),
                    grievances = gAB + gBA,
                    spans = (sp ?? new List<DiploSpanRecord>()).Select(s => new { state = s.State, label = s.Label, s = s.StartTurn, e = s.EndTurn }).ToList(),
                    events = (evts ?? new List<BilateralEventRecord>()).Select(ev => new { t = ev.Turn, kind = ev.Kind, label = ev.Label }).ToList()
                });
            }
        }

        // 13. Era Lineage & Wonders
        var eraLineageOut = empireIds.Select(emp => new
        {
            empireIndex = emp,
            steps = eraLineage[emp].Select(st => new { t = st.Turn, era = st.Era, name = st.FactionName, affinity = st.Affinity }).ToList()
        }).ToList();

        var wondersOut = latest.Wonders
            .Where(w => w.ClaimedByEmpireIndex >= 0 || string.Equals(w.Status, "Built", StringComparison.OrdinalIgnoreCase))
            .OrderBy(w => w.EraIndex)
            .ThenBy(w => w.ClaimedByEmpireIndex)
            .Select(w => new
            {
                def = w.DefinitionName,
                name = FormatWonder(string.IsNullOrWhiteSpace(w.LocalizedName) ? w.DefinitionName : w.LocalizedName),
                era = w.EraIndex + 1,
                status = w.Status,
                empireIndex = w.ClaimedByEmpireIndex,
                fame = w.FameReward
            }).ToList();

        var toolErrorSummaryOut = empireIds.ToDictionary(
            emp => emp,
            emp =>
            {
                int totalErrors = 0;
                int totalTimeouts = 0;
                foreach (var kv in _toolErrorsByTurnEmp)
                {
                    if (kv.Key.EmpireIndex != emp) continue;
                    totalErrors += kv.Value.ToolErrorCount;
                    totalTimeouts += kv.Value.TimeoutCount;
                }
                return new { toolErrorCount = totalErrors, timeoutCount = totalTimeouts };
            });

        return JsonSerializer.Serialize(new
        {
            runId = _runId,
            indexing,
            readyCount = snaps.Count,
            totalCount = Math.Max(_totalTurnDirsFound, snaps.Count),
            minTurn = snaps[0].Turn,
            maxTurn = latest.Turn,
            series,
            inflections = inflectionsByMetric,
            turnCausal = turnCausalMap,
            civicsMatrix = civicsMatrixOut,
            ideologySummary = ideologySummaryOut,
            religions = activeReligionsOut,
            religionAnnotations,
            diplomacyPairs = diploPairsOut,
            eraLineage = eraLineageOut,
            wonders = wondersOut,
            toolErrorSummary = toolErrorSummaryOut
        });
    }
}
