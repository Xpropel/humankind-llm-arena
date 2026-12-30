using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.Observer;

/// <summary>
/// C# port of tools/Observer/record_watch.py human() and reduce_frame() projections.
/// </summary>
internal static class RecordWatchHuman
{
    private const long Int32Max = int.MaxValue;
    private const long NoneIndex = 0L - 1L;
    private static readonly Regex SemverRegex = new(@"^[0-9]+\.[0-9]+\.[0-9]+\z", RegexOptions.Compiled);

    internal static JsonObject Human(JsonObject row, JsonObject overview, long n)
    {
        JsonObject m = ObserverJson.GetObj(row, "Meta") ?? throw new InvalidDataException("Missing Meta");
        JsonObject map = ObserverJson.GetObj(row, "Map") ?? throw new InvalidDataException("Missing Map");
        bool bridgePresent = m.TryGetPropertyValue("BridgeVersion", out JsonNode? bvNode) && bvNode != null;
        string? legacy = bridgePresent && ObserverJson.IsStr(bvNode, out string bvs) ? bvs : null;
        bool allowZero = !bridgePresent || (legacy != null && SemverRegex.IsMatch(legacy) && CompareSemver(legacy, 0, 6, 17) < 0);
        bool redacted = m.ContainsKey("WorldSeed") &&
                        (m["WorldSeed"] == null || (allowZero && ObserverJson.IsExactInt(m["WorldSeed"], out long ws) && ws == 0));
        bool commonMatch = true;
        foreach (string k in RecordWatchCore.CommonKeys.Split(' '))
        {
            if (k == "CapturedAtUtc") continue;
            if (!RecordWatchCore.SameJson(m.ContainsKey(k) ? m[k] : null, overview.ContainsKey(k) ? overview[k] : null))
                commonMatch = false;
        }
        bool unavailEmpty = !row.TryGetPropertyValue("UnavailableSections", out JsonNode? unavailNode) ||
                            unavailNode == null ||
                            (unavailNode is JsonArray ua && ua.Count == 0);
        ObserverJson.Require(
            ObserverJson.IsExactInt(m["EmpireIndex"], out long empIdx) && empIdx == n &&
            redacted && commonMatch && ObserverJson.GetBoolOrFalse(map, "HexTilesIncluded") &&
            unavailEmpty && !row.ContainsKey("Overview"),
            "Missing or mismatched seat, no fallback allowed");

        long majorCount = ExportWatchValidators.ReadLong(overview["NumberOfMajorEmpires"]);
        JsonObject meta = RecordWatchCore.Pick(m, RecordWatchCore.CommonKeys + " WorldSeed BridgeVersion EmpireIndex PrimaryColor EmpireName OwnFame OwnFameExact OwnFameRank FameLeaderboardEnabled IsReady IsAlive SandboxStateName GlobalEndGameStatus");
        JsonArray standings = RecordWatchCore.Strip(m, "KnownFameStandings", RecordWatchCore.BannerKeys);
        bool enabledBool = false;
        bool hasEnabledBool = m.TryGetPropertyValue("FameLeaderboardEnabled", out JsonNode? enNode) &&
                              ObserverJson.IsBool(enNode, out enabledBool);
        meta["FameLeaderboardEnabled"] = hasEnabledBool ? JsonValue.Create(enabledBool) : (JsonNode?)null;
        bool showRanks = hasEnabledBool && enabledBool;
        if (!showRanks) meta.Remove("OwnFameRank");

        var seen = new HashSet<long>();
        var standingItems = new List<(long Id, JsonObject Obj)>();
        foreach (JsonObject item in standings.OfType<JsonObject>())
        {
            ObserverJson.Require(ObserverJson.IsExactInt(item["EmpireIndex"], out long idx) && idx >= 0 && idx < majorCount && seen.Add(idx),
                "Inconsistent contact identity");
            long itemId = ExportWatchValidators.ReadLong(item["EmpireIndex"]);
            if (item.TryGetPropertyValue("IsSelf", out JsonNode? selfNode))
                ObserverJson.Require(ObserverJson.IsBool(selfNode, out bool isSelf) && isSelf == (itemId == n),
                    "Inconsistent contact identity");
            if (!showRanks)
            {
                item.Remove("Rank");
                if (itemId != n) { item.Remove("Fame"); item.Remove("FameExact"); }
            }
            standingItems.Add((itemId, item));
        }
        if (!showRanks)
            meta["KnownFameStandings"] = new JsonArray(standingItems.OrderBy(p => p.Id).Select(p => (JsonNode)p.Obj.DeepClone()).ToArray());
        else
            meta["KnownFameStandings"] = standings;

        meta["MandatoryTurnBlockers"] = RecordWatchCore.Strip(m, "MandatoryTurnBlockers", "Category");
        JsonObject? empInfoRaw = ObserverJson.GetObj(m, "EmpireInfo");
        JsonObject empInfo = RecordWatchCore.Pick(empInfoRaw, "PopulationTotal");
        empInfo["CurrentTechnologyInfo"] = RecordWatchCore.Pick(ObserverJson.GetObj(empInfoRaw, "CurrentTechnologyInfo"),
            "TechnologyDefinitionName IndexInQueue NumberOfRemainingResearchTurn");
        meta["EmpireInfo"] = empInfo;

        JsonArray tiles = RecordWatchCore.Strip(map, "ExploredHexTiles", RecordWatchCore.HexKeys);
        var liveTiles = new HashSet<long>();
        foreach (JsonObject h in tiles.OfType<JsonObject>())
        {
            string? vis = ObserverJson.GetStrOrNull(h, "VisibilityState");
            ObserverJson.Require(vis == "LiveVisible" || vis == "ExploredFogged" || vis == "Detected", "Invalid player sight");
            if (vis != "LiveVisible")
            {
                foreach (string k in new[] { "ResourceDepositName", "DistrictName", "VisibleArmyGuid", "VisibleSquadronGuid" })
                    h.Remove(k);
            }
            else if (ObserverJson.IsExactInt(h["TileIndex"], out long ti))
            {
                liveTiles.Add(ti);
            }
        }

        var v = new JsonObject
        {
            ["Meta"] = meta,
            ["Map"] = new JsonObject
            {
                ["HexTilesIncluded"] = true,
                ["ExploredHexTiles"] = tiles,
                ["ExploredTerritories"] = RecordWatchCore.Strip(map, "ExploredTerritories", RecordWatchCore.ZoneKeys)
            },
            ["UnavailableSections"] = new JsonArray()
        };

        JsonObject header = ObserverJson.GetObj(row, "EraAndCulture") ?? new JsonObject();
        JsonObject eraOut = RecordWatchCore.Pick(header, "CurrentFactionName CurrentEraIndex EraStarsEarned EraStarsRequired HasChosenNextFaction");
        if (ObserverJson.GetBoolOrFalse(header, "HasChosenNextFaction"))
            RecordWatchCore.MergeInto(eraOut, RecordWatchCore.Pick(header, "NextFactionName IsNextFactionConfirmed"));
        v["EraAndCulture"] = eraOut;

        JsonObject eco = ObserverJson.GetObj(row, "Economy") ?? new JsonObject();
        JsonObject dip = ObserverJson.GetObj(row, "Diplomacy") ?? new JsonObject();
        v["Economy"] = BuildEconomy(eco, dip, allowZero);
        v["Settlements"] = BuildSettlements(row, n, majorCount, standingItems.Select(p => p.Id).ToHashSet());
        v["Diplomacy"] = BuildDiplomacy(dip, m, n, majorCount, out HashSet<long> peers);
        v["Military"] = BuildMilitary(row, n, peers, liveTiles);
        v["Religion"] = RecordWatchCore.Pick(ObserverJson.GetObj(row, "Religion"), "StateReligionName FollowersCount");
        JsonObject tech = ObserverJson.GetObj(row, "Technology") ?? new JsonObject();
        JsonObject techOut = RecordWatchCore.Pick(tech, "CompletedCount");
        techOut["Queue"] = RecordWatchCore.Strip(tech, "Queue", RecordWatchCore.ProductionKeys + " InvestedScience Cost InvestedScienceExact CostExact");
        v["Technology"] = techOut;

        JsonObject wonder = ObserverJson.GetObj(row, "WondersAndProjects") ?? new JsonObject();
        var ewcs = new JsonArray();
        foreach (JsonNode? pn in RecordWatchCore.Rows(wonder, "EmpireWideConstructions"))
        {
            if (pn is not JsonObject p || !ObserverJson.IsExactInt(p["EmpireIndex"], out long pe) || pe != n) continue;
            if (ObserverJson.GetBoolOrFalse(p, "VisibleSiteOnly")) continue;
            if (p.TryGetPropertyValue("IsAllocated", out JsonNode? al) && ObserverJson.IsBool(al, out bool alb) && !alb) continue;
            ewcs.Add(RecordWatchCore.Pick(p,
                "EmpireIndex Status TileIndex DefinitionName LocalizedName Invested Cost InvestedExact CostExact " +
                "RemainingTurns NumberOfRemainingProductionTurns IsFrozen ProductionGainPerTurnExact RawProductionTimer"));
        }
        v["WondersAndProjects"] = new JsonObject { ["EmpireWideConstructions"] = ewcs };
        v["EventsAndNotifications"] = new JsonObject
        {
            ["RecentNotifications"] = RecordWatchCore.Strip(ObserverJson.GetObj(row, "EventsAndNotifications"),
                "RecentNotifications", "FirstSeenTurn IsNewThisTurn Category ViewerEmpireIndex ObservedAtTurn")
        };

        if (ObserverJson.GetArr(row, "Settlements") == null) v.Remove("Settlements");
        JsonObject dObj = v["Diplomacy"]!.AsObject();
        foreach (string k in new[] { "MajorRelations", "Demands", "SurrenderPropositions" })
            if (ObserverJson.GetArr(dip, k) == null) dObj.Remove(k);
        JsonObject army = ObserverJson.GetObj(row, "Military") ?? new JsonObject();
        JsonObject mObj = v["Military"]!.AsObject();
        foreach (string k in new[] { "ActiveBattles", "ActiveSieges" })
            if (ObserverJson.GetArr(army, k) == null) mObj.Remove(k);
        return v;
    }

    internal static (JsonObject Observer, Dictionary<long, JsonObject> Saved) ReduceFrame(
        JsonObject world, JsonObject? expected = null, Dictionary<long, JsonObject>? seatFiles = null)
    {
        JsonObject raw = ObserverJson.GetObj(world, "Overview") ?? throw new InvalidDataException("Missing Overview");
        JsonObject meta = RecordWatchCore.Pick(raw, RecordWatchCore.CommonKeys + " IsInGame CurrentSandboxState EndGameStatus");
        long count = 0;
        ObserverJson.Require(
            ObserverJson.GetBoolOrFalse(meta, "IsInGame") &&
            !string.IsNullOrEmpty(ObserverJson.GetStrOrNull(meta, "GameId")) &&
            !string.IsNullOrEmpty(ObserverJson.GetStrOrNull(meta, "LoadId")) &&
            ObserverJson.IsExactInt(meta["NumberOfMajorEmpires"], out count) && count >= 1 && count <= 10 &&
            ObserverJson.IsExactInt(meta["SandboxFrame"], out long sf) && sf >= 0 &&
            ObserverJson.IsExactInt(meta["Turn"], out long tr) && tr >= 0,
            "Inactive or unattributed sample");
        if (expected != null)
        {
            foreach (string k in new[] { "GameId", "LoadId", "NumberOfMajorEmpires" })
            {
                ObserverJson.Require(
                    RecordWatchCore.SameJson(expected.ContainsKey(k) ? expected[k] : null, meta.ContainsKey(k) ? meta[k] : null),
                    "Recording stopped on game or load change");
            }
        }
        meta["MajorEmpires"] = RecordWatchCore.Strip(raw, "MajorEmpires",
            RecordWatchCore.BannerKeys + " FameRank IsReady MoneyStock MoneyStockExact MoneyNet MoneyNetExact InfluenceStock InfluenceStockExact ResearchNet ResearchNetExact CityCount ArmyCount SquadronCount EraStarsCount EraStarsRequired");

        var participants = RecordWatchCore.Rows(world, "MajorEmpireViews").OfType<JsonObject>()
            .OrderBy(r => ExportWatchValidators.ReadLong(r["Meta"]!["EmpireIndex"])).ToList();
        ObserverJson.Require(participants.Count == meta["MajorEmpires"]!.AsArray().Count && participants.Count == count, "Missing seats");
        var own = new List<JsonObject>(participants.Count);
        for (int i = 0; i < participants.Count; i++) own.Add(Human(participants[i], meta, i));

        JsonArray h = RecordWatchCore.Strip(world, "AllGodHexTiles", RecordWatchCore.HexKeys);
        long w = ExportWatchValidators.ReadLong(meta["WorldWidth"]);
        long ht = ExportWatchValidators.ReadLong(meta["WorldHeight"]);
        ObserverJson.Require(h.Count == w * ht && h.Count > 0, "Missing full map");

        var battles = new JsonArray();
        foreach (JsonNode? bn in RecordWatchCore.Rows(world, "AllActiveBattles"))
            if (bn is JsonObject bo) battles.Add(RecordWatchCore.Battle(bo));
        var observer = new JsonObject
        {
            ["Overview"] = meta,
            ["AllGodHexTiles"] = h,
            ["AllTerritories"] = RecordWatchCore.Strip(world, "AllTerritories", RecordWatchCore.ZoneKeys),
            ["AllActiveBattles"] = battles,
            ["MajorEmpireViews"] = new JsonArray(own.Select(o => (JsonNode)o.DeepClone()).ToArray())
        };

        var saved = new Dictionary<long, JsonObject>();
        if (seatFiles != null)
        {
            long expectedTurn = ExportWatchValidators.ReadLong(meta["Turn"]);
            foreach (var kv in seatFiles)
            {
                ObserverJson.Require(kv.Key >= 0 && kv.Key < count, "Unknown seat");
                JsonObject sm = ObserverJson.GetObj(kv.Value, "Meta") ?? throw new InvalidDataException("Missing seat Meta");
                ObserverJson.Require(ObserverJson.IsExactInt(sm["Turn"], out long st) && st == expectedTurn, "Different archive turn");
                var seatOv = (JsonObject)meta.DeepClone();
                seatOv["SandboxFrame"] = sm["SandboxFrame"]?.DeepClone();
                saved[kv.Key] = Human(kv.Value, seatOv, kv.Key);
            }
        }
        else
        {
            for (int i = 0; i < own.Count; i++) saved[i] = own[i];
        }
        return (observer, saved);
    }

    private static JsonObject BuildEconomy(JsonObject eco, JsonObject dip, bool allowZero)
    {
        JsonObject outEco = RecordWatchCore.Pick(eco,
            "MoneyStockExact MoneyStock MoneyNet MoneyNetExact InfluenceStockExact InfluenceStock ResearchNet ResearchNetExact " +
            "TotalCitiesPopulation Stability InfluenceNet InfluenceNetExact EmpirePollutionNetExact EmpirePollutionStockExact " +
            "EmpirePollutionStock EmpirePollutionNet AllOutWarStabilityPenalty AllOutWarStabilityPenaltyExact");
        outEco["CityCounts"] = RecordWatchCore.Pick(ObserverJson.GetObj(eco, "CityCounts"), "CityCount CapturedCityCount OccupiedCityCount");

        var purchased = new Dictionary<string, long>(StringComparer.Ordinal);
        var delivered = new Dictionary<string, long>(StringComparer.Ordinal);
        var shared = new Dictionary<string, long>(StringComparer.Ordinal);
        var missing = new HashSet<string>(StringComparer.Ordinal);
        bool offersPresent = false;
        foreach (JsonObject peer in RecordWatchCore.Rows(dip, "MajorRelations").OfType<JsonObject>())
        {
            JsonObject? ext = ObserverJson.GetObj(peer, "ExternalTrade");
            if (peer.ContainsKey("ExternalTrade")) offersPresent = true;
            foreach (JsonObject offer in RecordWatchCore.Rows(ext, "Offers").OfType<JsonObject>())
            {
                string? key = ObserverJson.GetStrOrNull(offer, "ResourceName");
                if (string.IsNullOrEmpty(key)) continue;
                if (ObserverJson.IsExactInt(offer["SharedCount"], out long grant) && grant > 0)
                    shared[key] = (shared.TryGetValue(key, out long sh) ? sh : 0) + grant;
                if (ObserverJson.IsExactInt(offer["PurchasedCount"], out long count) && count > 0)
                {
                    purchased[key] = (purchased.TryGetValue(key, out long pc) ? pc : 0) + count;
                    JsonNode? gotNode = RecordWatchCore.Received(offer);
                    if (ObserverJson.IsExactInt(gotNode, out long got) && got >= 0 && got <= count)
                        delivered[key] = (delivered.TryGetValue(key, out long dl) ? dl : 0) + got;
                    else
                        missing.Add(key);
                }
            }
        }

        var resArr = new JsonArray();
        foreach (JsonObject src in RecordWatchCore.Rows(eco, "Resources").OfType<JsonObject>())
        {
            bool discovered = ObserverJson.GetBoolOrFalse(src, "IsDiscovered");
            bool appearedOk = ObserverJson.GetBoolOrFalse(src, "HasAppeared") || (allowZero && !src.ContainsKey("HasAppeared"));
            bool godAccess = ObserverJson.GetBoolOrFalse(src, "HaveGodAccess");
            if (!discovered || !appearedOk || godAccess) continue;

            JsonObject item = RecordWatchCore.Pick(src, "Name LocalizedName MapResourceName IsStrategic IsDiscovered HasAppeared HaveGodAccess TotalAccessCount");
            JsonObject receipt = RecordWatchCore.Pick(ObserverJson.GetObj(src, "Receipt"), "Cities Outposts Foreign Spy Leech");
            bool receiptOk = receipt.Count == 5 && receipt.All(kv => ObserverJson.IsExactInt(kv.Value, out long rv) && rv >= 0 && rv < Int32Max);
            bool totalOk = ObserverJson.IsNumber(src["TotalAccessCount"], out _, out double tac) && tac >= 0;
            if (receiptOk && totalOk)
            {
                item["Receipt"] = receipt;
                string? key = ObserverJson.GetStrOrNull(item, "Name");
                long foreign = ExportWatchValidators.ReadLong(receipt["Foreign"]);
                if (!offersPresent)
                {
                    if (ObserverJson.IsExactInt(src["ObservedLicenses"], out long val) && val > 0 && val <= Int32Max)
                    {
                        item["ObservedLicenses"] = val;
                        if (ObserverJson.IsExactInt(src["ObservedDelivery"], out long got) && got >= 0 && got <= Math.Min(val, foreign))
                            item["ObservedDelivery"] = got;
                    }
                    if (ObserverJson.IsExactInt(src["ObservedShared"], out long gs) && gs > 0 && gs <= Int32Max)
                        item["ObservedShared"] = gs;
                }
                if (key != null && purchased.TryGetValue(key, out long k) && k > 0 && k <= Int32Max)
                {
                    item["ObservedLicenses"] = k;
                    if (!missing.Contains(key) && delivered.TryGetValue(key, out long dl) && dl <= foreign)
                        item["ObservedDelivery"] = dl;
                }
                if (key != null && shared.TryGetValue(key, out long shv) && shv > 0 && shv <= Int32Max)
                    item["ObservedShared"] = shv;
            }
            resArr.Add(item);
        }
        outEco["Resources"] = resArr;
        return outEco;
    }

    private static JsonArray BuildSettlements(JsonObject row, long n, long majorCount, HashSet<long> knownContacts)
    {
        var list = new JsonArray();
        foreach (JsonObject city in RecordWatchCore.Rows(row, "Settlements").OfType<JsonObject>())
        {
            JsonObject c = RecordWatchCore.Pick(city, RecordWatchCore.IndexKeys + " Name IsCapital Status Population CityFlags IsAbleToProduce");
            if (ObserverJson.IsExactInt(city["OriginalEmpireIndex"], out long orig) && orig >= 0 && orig < majorCount &&
                (orig == n || knownContacts.Contains(orig)))
            {
                c["OriginalEmpireIndex"] = orig;
            }
            var qArr = new JsonArray();
            foreach (JsonObject q in RecordWatchCore.Rows(city, "ConstructionQueue").OfType<JsonObject>())
            {
                if (!ObserverJson.IsExactInt(q["QueueIndex"], out long qi) || qi != 0) continue;
                JsonObject item = RecordWatchCore.Pick(q, RecordWatchCore.ProductionKeys + " InvestedProduction ProductionCost InvestedProductionExact ProductionCostExact CurrentUiRemainingTurns FailureFlags");
                item["Presentation"] = RecordWatchCore.Pick(ObserverJson.GetObj(q, "Presentation"), "Frozen RemainingProductionTurns ProductionCostExact ProductionInvestedExact");
                qArr.Add(item);
            }
            c["ConstructionQueue"] = qArr;
            list.Add(c);
        }
        return list;
    }

    private static JsonObject BuildDiplomacy(JsonObject dip, JsonObject m, long n, long majorCount, out HashSet<long> peers)
    {
        var relations = RecordWatchCore.Rows(dip, "MajorRelations").OfType<JsonObject>().ToList();
        peers = relations
            .Select(r => ObserverJson.IsExactInt(r["OtherEmpireIndex"], out long o) ? o : NoneIndex)
            .Where(o => o >= 0 && o < majorCount && o != n).ToHashSet();
        var peerSet = peers;
        bool Bilateral(JsonNode? x, JsonNode? y) =>
            ObserverJson.IsExactInt(x, out long lx) && ObserverJson.IsExactInt(y, out long ly) &&
            ((lx == n && peerSet.Contains(ly)) || (ly == n && peerSet.Contains(lx)));

        var d = new JsonObject
        {
            ["MajorRelations"] = new JsonArray(),
            ["KnownMinorFactions"] = RecordWatchCore.Strip(dip, "KnownMinorFactions", "MinorEmpireIndex Name")
        };
        if (dip.TryGetPropertyValue("NumberOfWars", out JsonNode? nw))
        {
            ObserverJson.Require(nw == null || (ObserverJson.IsExactInt(nw, out long nwv) && nwv >= 0 && nwv < majorCount),
                "Invalid native diplomatic counter");
            d["NumberOfWars"] = nw == null ? (JsonNode?)null : nw.DeepClone();
        }
        if (ObserverJson.IsExactInt(dip["LiegeEmpireIndex"], out long liege) && peerSet.Contains(liege)) d["LiegeEmpireIndex"] = liege;
        d["VassalEmpireIndices"] = new JsonArray(RecordWatchCore.Rows(dip, "VassalEmpireIndices")
            .Where(x => ObserverJson.IsExactInt(x, out long xi) && peerSet.Contains(xi))
            .Select(x => (JsonNode)JsonValue.Create(ExportWatchValidators.ReadLong(x))).ToArray());

        JsonArray majorArr = d["MajorRelations"]!.AsArray();
        foreach (JsonObject rel in relations)
        {
            if (!ObserverJson.IsExactInt(rel["OtherEmpireIndex"], out long other) || !peerSet.Contains(other)) continue;
            JsonObject link = RecordWatchCore.Pick(rel,
                "OtherEmpireIndex DiplomaticState IsAtWar WarStartingTurn MyWarSupport TheirWarSupportKnown TheirWarSupport WarScoreStatus WarSupportMaximum TurnWhenStateBegun CurrentInstantMoraleDelta");
            if (ObserverJson.GetStrOrNull(rel, "WarScoreStatus") == "Direct" && ObserverJson.GetBoolOrFalse(rel, "IsAtWar"))
                RecordWatchCore.MergeInto(link, RecordWatchCore.Pick(rel, "MyCurrentWarScoreExact TheirCurrentWarScoreExact"));
            if (!ObserverJson.GetBoolOrFalse(rel, "TheirWarSupportKnown")) link.Remove("TheirWarSupport");
            bool CanShow(JsonObject item, string statusKey)
            {
                string? st = ObserverJson.GetStrOrNull(item, statusKey);
                return (st == "Proposed" || st == "Countered") &&
                       ObserverJson.IsExactInt(item["InitiatorEmpireIndex"], out long ini) && (ini == n || ini == other) &&
                       ObserverJson.IsExactInt(item["SignerEmpireIndex"], out long sig) && (sig == n || sig == other);
            }
            if (ObserverJson.GetObj(rel, "PendingAgreementProposition") is JsonObject prop && CanShow(prop, "Status"))
                link["PendingAgreementProposition"] = RecordWatchCore.Pick(prop, "Status InitiatorEmpireIndex SignerEmpireIndex");
            link["PendingTreatyPropositions"] = new JsonArray(RecordWatchCore.Rows(rel, "PendingTreatyPropositions")
                .OfType<JsonObject>().Where(p => CanShow(p, "PropositionStatus"))
                .Select(p => (JsonNode)RecordWatchCore.Pick(p, "PropositionStatus InitiatorEmpireIndex SignerEmpireIndex")).ToArray());
            majorArr.Add(link);
        }
        d["Demands"] = new JsonArray(RecordWatchCore.Rows(dip, "Demands").OfType<JsonObject>()
            .Where(q => ObserverJson.GetStrOrNull(q, "Status") == "Valid" && Bilateral(q["InitiatorEmpireIndex"], q["TargetEmpireIndex"]))
            .Select(q => (JsonNode)RecordWatchCore.Pick(q, "InitiatorEmpireIndex TargetEmpireIndex Status TurnCreated TargetGainType MoneyValue MoneyValueExact")).ToArray());
        var surr = new JsonArray();
        foreach (JsonObject p in RecordWatchCore.Rows(dip, "SurrenderPropositions").OfType<JsonObject>())
        {
            if (!Bilateral(p["WinnerEmpireIndex"], p["LoserEmpireIndex"])) continue;
            long a = ExportWatchValidators.ReadLong(p["WinnerEmpireIndex"]);
            long b = ExportWatchValidators.ReadLong(p["LoserEmpireIndex"]);
            if (p.ContainsKey("EmpireToFill") && (!ObserverJson.IsExactInt(p["EmpireToFill"], out long etf) || (etf != NoneIndex && etf != a && etf != b))) continue;
            string? st = ObserverJson.GetStrOrNull(p, "Status");
            bool isDraft = (st == "None" || st == "Draft" || st == "Filling" || st == "WaitingToBeFilled") &&
                           ObserverJson.IsExactInt(p["EmpireToFill"], out long ef) && ef == n;
            if (isDraft || st == "Proposed" || st == "Countered" || st == "WaitingForValidation")
            {
                JsonObject offer = RecordWatchCore.Pick(p, "WinnerEmpireIndex LoserEmpireIndex EmpireToFill Status IsForced ProposedAtTurn");
                if (isDraft) { offer["IsForced"] = null; offer["ProposedAtTurn"] = null; }
                surr.Add(offer);
            }
        }
        d["SurrenderPropositions"] = surr;
        RecordWatchLateSections.AttachCongress(dip, d, n, peerSet);
        if (ObserverJson.GetObj(dip, "OwnReputation") is JsonObject badges &&
            ObserverJson.IsExactInt(badges["Viewer"], out long bv) && bv == n &&
            ObserverJson.IsExactInt(badges["Owner"], out long bo) && bo == n &&
            RecordWatchCore.SameJson(badges["Turn"], m["Turn"]) &&
            ObserverJson.GetStrOrNull(badges, "DisplayState") == "Self" &&
            ObserverJson.GetArr(badges, "Badges") != null)
        {
            JsonObject rep = RecordWatchCore.Pick(badges, "Viewer Owner Turn DisplayState");
            rep["Badges"] = RecordWatchCore.Strip(badges, "Badges", "Name Level RemainingTurns");
            d["OwnReputation"] = rep;
        }
        return d;
    }

    private static JsonObject BuildMilitary(JsonObject row, long n, HashSet<long> peers, HashSet<long> liveTiles)
    {
        JsonObject army = ObserverJson.GetObj(row, "Military") ?? new JsonObject();
        var mil = new JsonObject();
        const string milFields = RecordWatchCore.IndexKeys + " OwnerEmpireIndex ArmyGuid SquadronGuid IsInvisible UnitsTotalCount UnitCount CombatStrength CombatStrengthExact";
        foreach (string key in new[] { "OwnArmies", "OwnSquadrons", "VisibleForeignArmies", "VisibleForeignSquadrons" })
            if (ObserverJson.GetArr(army, key) != null) mil[key] = RecordWatchCore.Strip(army, key, milFields);
        if (mil["OwnArmies"] is JsonArray ownArmies)
        {
            var rawOwn = RecordWatchCore.Rows(army, "OwnArmies").OfType<JsonObject>().ToList();
            for (int i = 0; i < Math.Min(ownArmies.Count, rawOwn.Count); i++)
            {
                if (ownArmies[i] is JsonObject o && ObserverJson.IsExactInt(o["OwnerEmpireIndex"], out long oe) && oe == n)
                    RecordWatchCore.MergeInto(o, RecordWatchCore.Pick(rawOwn[i], "State OvertimeRemainingTurns"));
            }
        }
        if (mil["OwnSquadrons"] is JsonArray osq) mil["OwnSquadronCount"] = osq.Count;
        if (mil["VisibleForeignSquadrons"] is JsonArray vsq) mil["VisibleForeignSquadronCount"] = vsq.Count;
        long? thefts = RecordWatchCore.OwnActiveTradeTheftCount(army, n);
        mil["OwnActiveTradeTheftCount"] = thefts.HasValue ? JsonValue.Create(thefts.Value) : (JsonNode?)null;
        foreach (var (siteKey, countKey) in new[] { ("AirportTileIndices", "VisibleAirportCount"), ("MissileSiloTileIndices", "VisibleMissileSiloCount") })
        {
            if (ObserverJson.GetArr(army, siteKey) == null) continue;
            var filtered = RecordWatchCore.Rows(army, siteKey)
                .Where(x => ObserverJson.IsExactInt(x, out long xi) && liveTiles.Contains(xi))
                .Select(x => (JsonNode)JsonValue.Create(ExportWatchValidators.ReadLong(x))).ToArray();
            mil[siteKey] = new JsonArray(filtered);
            mil[countKey] = filtered.Length;
        }
        RecordWatchLateSections.AttachNuclearAndStealth(row, army, mil, n, peers, liveTiles);
        var battles = new JsonArray();
        foreach (JsonObject b in RecordWatchCore.Rows(army, "ActiveBattles").OfType<JsonObject>()) battles.Add(RecordWatchCore.Battle(b, n));
        mil["ActiveBattles"] = battles;
        var sieges = new JsonArray();
        foreach (JsonObject q in RecordWatchCore.Rows(army, "ActiveSieges").OfType<JsonObject>()) sieges.Add(RecordWatchCore.Siege(q, n));
        mil["ActiveSieges"] = sieges;
        return mil;
    }

    private static int CompareSemver(string s, int maj, int min, int pat)
    {
        string[] parts = s.Split('.');
        int a = int.Parse(parts[0]), b = int.Parse(parts[1]), c = int.Parse(parts[2]);
        if (a != maj) return a.CompareTo(maj);
        if (b != min) return b.CompareTo(min);
        return c.CompareTo(pat);
    }
}
