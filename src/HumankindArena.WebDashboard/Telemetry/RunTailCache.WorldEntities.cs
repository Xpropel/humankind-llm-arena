using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.WebDashboard;

public sealed partial class LiveTelemetryService
{
    private sealed partial class RunTailCache
    {
        private static object BuildWorldEntities(
            JsonNode? godNode,
            out Dictionary<string, (int Col, int Row, int Empire)> settlementCoords,
            out Dictionary<string, (int Col, int Row, int Empire)> armyCoords,
            out Dictionary<int, (int Col, int Row)> capitalCoords,
            out Dictionary<int, string> empirePrimaryColors,
            out int? endGameEraLimit)
        {
            settlementCoords = new Dictionary<string, (int, int, int)>(StringComparer.OrdinalIgnoreCase);
            armyCoords = new Dictionary<string, (int, int, int)>(StringComparer.OrdinalIgnoreCase);
            capitalCoords = new Dictionary<int, (int, int)>();
            empirePrimaryColors = new Dictionary<int, string>();
            endGameEraLimit = null;

            var settlements = new List<object>();
            var armies = new List<object>();
            var districts = new List<object>();
            var constructions = new List<object>();
            var treaties = new List<object>();
            var empireDetails = new Dictionary<int, object>();
            var resourceNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var territoryOwners = new Dictionary<int, int>();
            var territoryCityFlags = new Dictionary<int, bool>();
            var seenTreatyPairs = new HashSet<string>();

            // Live mid-turn territory ownership & City-vs-Outpost status directly from god-view.AllTerritories
            var allTerrs = godNode?["AllTerritories"] as JsonArray ?? godNode?["allTerritories"] as JsonArray;
            if (allTerrs != null)
            {
                foreach (var t in allTerrs)
                {
                    if (t == null) continue;
                    int tIdx = GetInt(t, "TerritoryIndex", "territoryIndex", -1);
                    int tOwner = GetInt(t, "OwnerEmpireIndex", "ownerEmpireIndex", -1);
                    string sStat = GetStr(t, "SettlementStatus", "settlementStatus", "");
                    bool ownedByCity = GetBool(t, "IsOwnedByCity", "isOwnedByCity", false);
                    if (tIdx >= 0)
                    {
                        territoryOwners[tIdx] = tOwner;
                        territoryCityFlags[tIdx] = tOwner >= 0 &&
                            (string.Equals(sStat, "City", StringComparison.OrdinalIgnoreCase) || ownedByCity);
                    }
                }
            }

            var views = godNode?["MajorEmpireViews"] as JsonArray ?? godNode?["majorEmpireViews"] as JsonArray;
            if (views != null)
            {
                foreach (var v in views)
                {
                    if (v == null) continue;
                    var meta = v["Meta"] ?? v["meta"];
                    if (meta == null || ObservedValue.Count(meta, "EmpireIndex") is not int empIdx) continue;
                    if (meta != null)
                    {
                        string pCol = GetStr(meta, "PrimaryColor", "primaryColor", "").Trim().TrimStart('#');
                        if (pCol.Length == 6)
                            empirePrimaryColors[empIdx] = "#" + pCol.ToUpperInvariant();
                        if (ObservedValue.Count(meta,"EndGameEraLimit") is int eraLim)
                            endGameEraLimit = eraLim;
                    }

                    // Harvest localized resource names (Resource01 / Strategic01 / Luxury13 -> official Chinese title)
                    var eco = v["Economy"] ?? v["economy"];
                    var resArr = eco?["Resources"] as JsonArray ?? eco?["resources"] as JsonArray;
                    if (resArr != null)
                    {
                        foreach (var r in resArr)
                        {
                            if (r == null) continue;
                            string rId = GetStr(r, "Name", "name", "");
                            string rLoc = GetStr(r, "LocalizedName", "localizedName", "");
                            if (!string.IsNullOrWhiteSpace(rId) && !string.IsNullOrWhiteSpace(rLoc))
                            {
                                resourceNames[rId] = rLoc;
                                if (rId.StartsWith("Resource", StringComparison.OrdinalIgnoreCase) && rId.Length == 10 && int.TryParse(rId.AsSpan(8), out int rNum))
                                {
                                    if (rNum is >= 1 and <= 8) resourceNames[$"Strategic{rNum:00}"] = rLoc;
                                    else if (rNum >= 11) resourceNames[$"Luxury{rNum:00}"] = rLoc;
                                }
                            }
                        }
                    }

                    var empSettlementsDetail = new List<object>();
                    var sArr = v["Settlements"] as JsonArray ?? v["settlements"] as JsonArray;
                    if (sArr != null)
                    {
                        foreach (var s in sArr)
                        {
                            if (s == null) continue;
                            string guid = GetLong(s, "SettlementGuid", "settlementGuid", 0).ToString();
                            int col = GetInt(s, "Column", "column", -1);
                            int row = GetInt(s, "Row", "row", -1);
                            bool isCap = GetBool(s, "IsCapital", "isCapital", false);
                            string status = GetStr(s, "Status", "status", "City");
                            string name = GetStr(s, "Name", "name", $"Settlement {guid}");
                            double pop = GetDouble(s, "Population", "population", 0);
                            double popLim = GetDouble(s, "PopulationLimit", "populationLimit", 0);
                            double growthNet = GetDouble(s, "GrowthNet", "growthNet", 0);
                            double? stab = ObservedValue.Number(s, "StabilityCurrent");
                            int terr = GetInt(s, "MainTerritoryIndex", "mainTerritoryIndex", -1);
                            bool sciMode = GetBool(s, "ScienceModeActive", "scienceModeActive", false);
                            bool indMode = GetBool(s, "IndustryModeActive", "industryModeActive", false);

                            var yNode = s["Yields"] ?? s["yields"];
                            double yFood = yNode != null ? GetDouble(yNode, "Food", "food", 0) : 0;
                            double yInd = yNode != null ? GetDouble(yNode, "Industry", "industry", 0) : 0;
                            double yMon = yNode != null ? GetDouble(yNode, "Money", "money", 0) : 0;
                            double ySci = yNode != null ? GetDouble(yNode, "Science", "science", 0) : 0;
                            double yFai = yNode != null ? GetDouble(yNode, "Faith", "faith", 0) : 0;

                            if (col >= 0 && row >= 0)
                            {
                                settlementCoords[guid] = (col, row, empIdx);
                                if (isCap || !capitalCoords.ContainsKey(empIdx))
                                    capitalCoords[empIdx] = (col, row);
                            }
                            if (terr >= 0 && string.Equals(status, "City", StringComparison.OrdinalIgnoreCase))
                            {
                                territoryCityFlags[terr] = true;
                            }

                            var queueItems = new List<object>();
                            string currentBuild = "";
                            double currentBuildPct = 0;
                            double currentBuildTurns = 0;
                            int currentBuildCol = -1;
                            int currentBuildRow = -1;

                            var qArr = s["ConstructionQueue"] as JsonArray ?? s["constructionQueue"] as JsonArray;
                            if (qArr != null)
                            {
                                foreach (var q in qArr)
                                {
                                    if (q == null) continue;
                                    int qi = GetInt(q, "QueueIndex", "queueIndex", queueItems.Count);
                                    string qDef = GetStr(q, "DefinitionName", "definitionName", "");
                                    string qLoc = GetStr(q, "LocalizedName", "localizedName", qDef);
                                    string qCat = GetStr(q, "Category", "category", "");
                                    double qCost = GetDouble(q, "ProductionCost", "productionCost", 0);
                                    double qInv = GetDouble(q, "InvestedProduction", "investedProduction", 0);
                                    double qTurns = GetDouble(q, "TurnsRemainingEstimate", "turnsRemainingEstimate", 0);
                                    int tCol = GetInt(q, "TargetColumn", "targetColumn", -1);
                                    int tRow = GetInt(q, "TargetRow", "targetRow", -1);
                                    double pct = qCost > 0 ? Math.Min(100, Math.Round((qInv / qCost) * 100.0, 0)) : 0;

                                    if (qi == 0)
                                    {
                                        currentBuild = qLoc;
                                        currentBuildPct = pct;
                                        currentBuildTurns = qTurns;
                                        currentBuildCol = tCol;
                                        currentBuildRow = tRow;
                                    }

                                    var qObj = new
                                    {
                                        empireIndex = empIdx,
                                        cityGuid = guid,
                                        cityName = name,
                                        cityCol = col,
                                        cityRow = row,
                                        queueIndex = qi,
                                        definitionName = qDef,
                                        name = qLoc,
                                        category = qCat,
                                        cost = Math.Round(qCost, 0),
                                        invested = Math.Round(qInv, 0),
                                        pct,
                                        turns = Math.Round(qTurns, 0),
                                        targetCol = tCol,
                                        targetRow = tRow
                                    };
                                    queueItems.Add(qObj);
                                    if (tCol >= 0 && tRow >= 0)
                                        constructions.Add(qObj);
                                }
                            }

                            var workplaces = new List<object>();
                            var wpArr = s["Workplaces"] as JsonArray ?? s["workplaces"] as JsonArray;
                            if (wpArr != null)
                            {
                                foreach (var wp in wpArr)
                                {
                                    if (wp == null) continue;
                                    workplaces.Add(new
                                    {
                                        type = GetStr(wp, "WorkplaceType", "workplaceType", ""),
                                        assigned = GetInt(wp, "AssignedPopulation", "assignedPopulation", 0),
                                        max = GetInt(wp, "MaxSlots", "maxSlots", 0)
                                    });
                                }
                            }

                            settlements.Add(new
                            {
                                guid,
                                empireIndex = empIdx,
                                name,
                                status,
                                isCapital = isCap,
                                col,
                                row,
                                territoryIndex = terr,
                                population = pop,
                                populationLimit = popLim,
                                growthNet = Math.Round(growthNet, 1),
                                stability = stab,
                                industryNet = Math.Round(yInd, 1),
                                currentBuild,
                                currentBuildPct,
                                currentBuildTurns,
                                currentBuildCol,
                                currentBuildRow
                            });

                            empSettlementsDetail.Add(new
                            {
                                guid,
                                name,
                                status,
                                isCapital = isCap,
                                col,
                                row,
                                population = pop,
                                populationLimit = popLim,
                                growthNet = Math.Round(growthNet, 1),
                                foodProduced = Math.Round(yFood, 1),
                                industryNet = Math.Round(yInd, 1),
                                moneyNet = Math.Round(yMon, 1),
                                scienceNet = Math.Round(ySci, 1),
                                faithNet = Math.Round(yFai, 1),
                                stability = ObservedValue.Rounded(stab),
                                scienceMode = sciMode,
                                industryMode = indMode,
                                workplaces,
                                queue = queueItems
                            });

                            var dArr = s["Districts"] as JsonArray ?? s["districts"] as JsonArray;
                            if (dArr != null)
                            {
                                foreach (var d in dArr)
                                {
                                    if (d == null) continue;
                                    string dType = GetStr(d, "DistrictType", "districtType", "");
                                    string dDef = GetStr(d, "DefinitionName", "definitionName", "");
                                    string dLoc = GetStr(d, "LocalizedName", "localizedName", dDef);
                                    bool isExp = string.Equals(dType, "Exploitation", StringComparison.OrdinalIgnoreCase) ||
                                                 string.Equals(dDef, "Exploitation", StringComparison.OrdinalIgnoreCase);
                                    int dc = GetInt(d, "Column", "column", -1);
                                    int dr = GetInt(d, "Row", "row", -1);
                                    if (dc < 0 || dr < 0) continue;

                                    var dy = d["Yields"] ?? d["yields"];
                                    districts.Add(new
                                    {
                                        empireIndex = empIdx,
                                        settlementName = name,
                                        col = dc,
                                        row = dr,
                                        type = dType,
                                        definitionName = dDef,
                                        name = dLoc,
                                        isExploitation = isExp,
                                        isMainBorough = GetBool(d, "IsMainBorough", "isMainBorough", false),
                                        isAdministrative = GetBool(d, "IsAdministrative", "isAdministrative", false),
                                        food = dy != null ? Math.Round(GetDouble(dy, "Food", "food", 0), 1) : 0,
                                        industry = dy != null ? Math.Round(GetDouble(dy, "Industry", "industry", 0), 1) : 0,
                                        money = dy != null ? Math.Round(GetDouble(dy, "Money", "money", 0), 1) : 0,
                                        science = dy != null ? Math.Round(GetDouble(dy, "Science", "science", 0), 1) : 0,
                                        influence = dy != null ? Math.Round(GetDouble(dy, "Influence", "influence", 0), 1) : 0,
                                        faith = dy != null ? Math.Round(GetDouble(dy, "Faith", "faith", 0), 1) : 0
                                    });
                                }
                            }
                        }
                    }

                    // Extract Technology Queue & Era Stars for rich visual progress cards
                    var techQueue = new List<object>();
                    var techNode = v["Technology"] ?? v["technology"];
                    var tqArr = techNode?["Queue"] as JsonArray ?? techNode?["queue"] as JsonArray;
                    if (tqArr != null)
                    {
                        foreach (var tq in tqArr)
                        {
                            if (tq == null) continue;
                            double? cost=ObservedValue.Number(tq,"CostExact")??ObservedValue.Number(tq,"Cost");
                            double? inv=ObservedValue.Number(tq,"InvestedScienceExact")??ObservedValue.Number(tq,"InvestedScience");
                            techQueue.Add(new
                            {
                                queueIndex = ObservedValue.Count(tq,"QueueIndex"),
                                definitionName = GetStr(tq, "DefinitionName", "definitionName", ""),
                                name = GetStr(tq, "LocalizedName", "localizedName", ""),
                                cost, invested=inv,
                                pct = cost>0 && inv>=0 ? (double?)Math.Round(inv.Value/cost.Value*100.0,2) : null,
                                turns = ObservedValue.Count(tq,"TurnsRemainingEstimate") is int t && t<int.MaxValue ? (int?)t : null
                            });
                        }
                    }

                    var eraStars = new List<object>();
                    var ecNode = v["EraAndCulture"] ?? v["eraAndCulture"];
                    var esArr = ecNode?["EraStars"] as JsonArray ?? ecNode?["eraStars"] as JsonArray;
                    if (esArr != null)
                    {
                        foreach (var es in esArr)
                        {
                            if (es == null) continue;
                            var score = ObservedValue.Number(es, "CurrentScoreExact")??ObservedValue.Number(es, "CurrentScore");
                            var threshold = ObservedValue.Number(es, "NextThresholdExact")??ObservedValue.Number(es, "NextThreshold");
                            var level = ObservedValue.Count(es, "UnlockedLevel");
                            var maxLevel = ObservedValue.Count(es, "MaxLevel");
                            bool maxed = maxLevel > 0 && level >= maxLevel;
                            var reward = GetBool(es, "FameRewardKnown", "fameRewardKnown", false)
                                ? ObservedValue.Number(es, "FameRewardExact")??ObservedValue.Number(es, "FameReward") : null;
                            eraStars.Add(new
                            {
                                orientation = GetStr(es, "Orientation", "orientation", ""),
                                name = GetStr(es, "LocalizedName", "localizedName", ""),
                                level, maxLevel, maxed, score, threshold,
                                pct = maxed ? 100d : threshold > 0 && score.HasValue
                                    ? (double?)Math.Clamp(Math.Round(score.Value / threshold.Value * 100), 0, 100) : null,
                                fameReward = reward
                            });
                        }
                    }

                    empireDetails[empIdx] = new
                    {
                        completedTechs = techNode != null ? ObservedValue.Count(techNode,"CompletedCount") : null,
                        settlements = empSettlementsDetail,
                        techQueue,
                        eraStars
                    };

                    var mil = v["Military"] ?? v["military"];
                    var aArr = mil?["OwnArmies"] as JsonArray ?? mil?["ownArmies"] as JsonArray;
                    if (aArr != null)
                    {
                        foreach (var a in aArr)
                        {
                            if (a == null) continue;
                            string aGuid = GetLong(a, "ArmyGuid", "armyGuid", 0).ToString();
                            int col = GetInt(a, "Column", "column", -1);
                            int row = GetInt(a, "Row", "row", -1);
                            double str = GetDouble(a, "CombatStrength", "combatStrength", 0);
                            bool auto = GetBool(a, "IsAutoExplore", "isAutoExplore", false);
                            var uArr = a["Units"] as JsonArray ?? a["units"] as JsonArray;
                            int? uCount = uArr?.Count;

                            if (col >= 0 && row >= 0)
                                armyCoords[aGuid] = (col, row, empIdx);

                            armies.Add(new
                            {
                                guid = aGuid,
                                empireIndex = empIdx,
                                col,
                                row,
                                strength = Math.Round(str, 0),
                                unitCount = uCount,
                                isAutoExplore = auto
                            });
                        }
                    }

                    var dip = v["Diplomacy"] ?? v["diplomacy"];
                    var rels = dip?["MajorRelations"] as JsonArray ?? dip?["majorRelations"] as JsonArray;
                    if (rels != null)
                    {
                        foreach (var r in rels)
                        {
                            if (r == null) continue;
                            int other = GetInt(r, "OtherEmpireIndex", "otherEmpireIndex", -1);
                            if (other < 0) continue;
                            string pairKey = empIdx < other ? $"{empIdx}-{other}" : $"{other}-{empIdx}";
                            if (!seenTreatyPairs.Add(pairKey)) continue;
                            treaties.Add(new
                            {
                                empireA = Math.Min(empIdx, other),
                                empireB = Math.Max(empIdx, other),
                                state = GetStr(r, "DiplomaticState", "diplomaticState", ""),
                                agreements = GetStr(r, "ActiveAgreements", "activeAgreements", "")
                            });
                        }
                    }
                }
            }

            return new
            {
                settlements,
                districts,
                constructions,
                armies,
                treaties,
                empireDetails,
                resourceNames,
                territoryOwners,
                territoryCityFlags
            };
        }

        private object EnrichToolCallWithCoordinates(
            ToolCallRecord tc,
            Dictionary<string, (int Col, int Row, int Empire)> settlementCoords,
            Dictionary<string, (int Col, int Row, int Empire)> armyCoords,
            Dictionary<int, (int Col, int Row)> capitalCoords)
        {
            int mapX = -1, mapY = -1;
            int fromX = -1, fromY = -1;
            int targetEmp = -1;
            int linkX = -1, linkY = -1;
            string anchorKind = "capital";

            try
            {
                if (!string.IsNullOrWhiteSpace(tc.RawArgsJson) && tc.RawArgsJson.StartsWith('{'))
                {
                    var arg = JsonNode.Parse(tc.RawArgsJson);
                    if (arg != null)
                    {
                        // 1. Army origin if armyId specified
                        string armyId = GetStr(arg, "armyId", "ArmyId", "");
                        if (!string.IsNullOrEmpty(armyId) && armyCoords.TryGetValue(armyId, out var aPos))
                        {
                            fromX = aPos.Col;
                            fromY = aPos.Row;
                            mapX = aPos.Col;
                            mapY = aPos.Row;
                            anchorKind = "army";
                        }

                        // 2. City anchor if cityId / outpostId specified
                        string cityId = GetStr(arg, "cityId", "outpostId", "");
                        if (!string.IsNullOrEmpty(cityId) && settlementCoords.TryGetValue(cityId, out var sPos))
                        {
                            mapX = sPos.Col;
                            mapY = sPos.Row;
                            anchorKind = "city";
                        }

                        // 3. Explicit x, y coordinates (or items[0].x, items[0].y)
                        if (arg["x"] != null && arg["y"] != null)
                        {
                            mapX = GetInt(arg, "x", "X", mapX);
                            mapY = GetInt(arg, "y", "Y", mapY);
                            anchorKind = "hex";
                        }
                        else if (arg["items"] is JsonArray itemsArr && itemsArr.Count > 0 && itemsArr[0] != null)
                        {
                            var first = itemsArr[0]!;
                            if (first["x"] != null && first["y"] != null)
                            {
                                mapX = GetInt(first, "x", "X", mapX);
                                mapY = GetInt(first, "y", "Y", mapY);
                                anchorKind = "hex";
                            }
                        }

                        // 4. Diplomatic target empire link
                        if (arg["empireId"] != null)
                        {
                            targetEmp = GetInt(arg, "empireId", "EmpireId", -1);
                            if (targetEmp >= 0 && capitalCoords.TryGetValue(targetEmp, out var dstCap))
                            {
                                linkX = dstCap.Col;
                                linkY = dstCap.Row;
                                anchorKind = "diplomacy";
                            }
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException)
            {
                RecordTailError("toolCoords", ex);
            }

            // 5. Fallback: check StateDiffSummary for "(col,row)" if still unresolved
            if (mapX < 0 || mapY < 0)
            {
                var m = CoordRegex.Match(tc.CompactDiff);
                if (m.Success && int.TryParse(m.Groups[1].Value, out int cx) && int.TryParse(m.Groups[2].Value, out int cy) && cx < 120 && cy < 90)
                {
                    mapX = cx;
                    mapY = cy;
                    anchorKind = "hex";
                }
            }

            // 6. Fallback to Empire's Capital
            if ((mapX < 0 || mapY < 0) && capitalCoords.TryGetValue(tc.EmpireIndex, out var cap))
            {
                mapX = cap.Col;
                mapY = cap.Row;
                anchorKind = "capital";
            }

            return new
            {
                seq = tc.Seq,
                timestampUtc = tc.TimestampUtc,
                turn = tc.Turn,
                round = tc.Round,
                empireIndex = tc.EmpireIndex,
                toolName = tc.ToolName,
                succeeded = tc.Succeeded,
                errorCode = tc.ErrorCode,
                isEndTurnGate = tc.IsEndTurnGate,
                durationMs = tc.DurationMs,
                argumentsJson = tc.CompactArgs,
                stateDiffSummary = tc.CompactDiff,
                mapX,
                mapY,
                fromX,
                fromY,
                targetEmpireIndex = targetEmp,
                linkX,
                linkY,
                anchorKind
            };
        }
    }
}
