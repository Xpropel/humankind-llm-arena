using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

public static partial class SeatOptionsPort
{
    public static JsonArray DepositOptions(JsonObject v)
    {
        JsonObject meta = ScenarioJson.GetObj(v, "Meta") ?? throw new InvalidDataException("Missing Meta");
        JsonObject eco = ScenarioJson.GetObj(v, "Economy") ?? throw new InvalidDataException("Missing Economy");
        JsonObject era = ScenarioJson.GetObj(v, "EraAndCulture") ?? throw new InvalidDataException("Missing EraAndCulture");
        JsonObject map = ScenarioJson.GetObj(v, "Map") ?? throw new InvalidDataException("Missing Map");
        if (!ScenarioJson.IsExactInt(meta["EmpireIndex"], out long me) ||
            !ScenarioJson.IsExactInt(meta["WorldWidth"], out long width) || width <= 0 ||
            !ScenarioJson.IsExactInt(meta["WorldHeight"], out long height) || height <= 0 ||
            !ScenarioJson.IsExactInt(meta["NumberOfMajorEmpires"], out long majorCount))
            throw new InvalidDataException("Invalid Meta dimensions for deposit options");

        var offers = new JsonArray();
        var live = new Dictionary<long, JsonNode?>();
        foreach (JsonObject h in (ScenarioJson.GetArr(map, "ExploredHexTiles") ?? new JsonArray()).OfType<JsonObject>())
        {
            if (ScenarioJson.GetStrOrNull(h, "VisibilityState") != "LiveVisible") continue;
            if (!ScenarioJson.IsExactInt(h["TileIndex"], out long ti) ||
                !ScenarioJson.IsExactInt(h["Column"], out long col) ||
                !ScenarioJson.IsExactInt(h["Row"], out long row))
                continue;
            if (col == ti % width && row == ti / width)
                live[ti] = ScenarioJson.Prop(h, "ResourceDepositIndex");
        }

        var settlements = (ScenarioJson.GetArr(v, "Settlements") ?? new JsonArray()).OfType<JsonObject>().ToList();
        var cityCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (JsonObject c in settlements)
        {
            string gid = GuidKey(c["SettlementGuid"]);
            if (gid.Length > 0) cityCounts[gid] = cityCounts.TryGetValue(gid, out int cnt) ? cnt + 1 : 1;
        }
        foreach (JsonObject city in settlements)
        {
            string guid = GuidKey(city["SettlementGuid"]);
            if (guid.Length == 0 || !cityCounts.TryGetValue(guid, out int cc) || cc != 1) continue;
            var rows = (ScenarioJson.GetArr(city, "DepositDevelopmentOptions") ?? new JsonArray()).OfType<JsonObject>().ToList();
            var seen = new Dictionary<long, int>();
            foreach (JsonObject q in rows)
                if (ScenarioJson.IsExactInt(q["TileIndex"], out long qti))
                    seen[qti] = seen.TryGetValue(qti, out int sc) ? sc + 1 : 1;
            foreach (JsonObject q in rows)
            {
                if (ScenarioJson.IsBool(q["AlreadyExtracted"], out bool ext) && ext) continue;
                if (!ScenarioJson.IsBool(q["AlreadyExtracted"], out _)) continue;
                string? defName = ScenarioJson.GetStrOrNull(q, "ExtractorDefinitionName");
                if (string.IsNullOrEmpty(defName)) continue;
                if (!ScenarioJson.IsExactInt(q["TileIndex"], out long tile) || tile < 0 || tile >= width * height) continue;
                if (!seen.TryGetValue(tile, out int sCnt) || sCnt != 1) continue;
                if (!ScenarioJson.IsExactInt(q["DepositIndex"], out long depIdx) || depIdx < 0) continue;
                if (!live.TryGetValue(tile, out JsonNode? liveDep) || !ScenarioJson.IsExactInt(liveDep, out long ldi) || ldi != depIdx) continue;
                if (!ScenarioJson.IsExactInt(q["Column"], out long qCol) || qCol != tile % width ||
                    !ScenarioJson.IsExactInt(q["Row"], out long qRow) || qRow != tile / width) continue;
                foreach (string currency in new[] { "Money", "Influence", "Population" })
                {
                    if (!ScenarioJson.GetBoolOrFalse(q, "CanBuyWith" + currency)) continue;
                    double? price = currency == "Population"
                        ? Reading(q, "PopulationCost")
                        : Reading(q, currency + "TotalCost", currency + "TotalExact");
                    if (price.HasValue && price.Value < 0d) continue;
                    var argsObj = new JsonObject
                    {
                        ["op"] = "buyout", ["x"] = qCol, ["y"] = qRow,
                        ["cityId"] = guid, ["item"] = defName, ["currency"] = currency
                    };
                    string? resId = ScenarioJson.GetStrOrNull(q, "NormalizedResourceId") ?? ScenarioJson.GetStrOrNull(q, "ResourceName");
                    offers.Add(new JsonArray("develop_deposit", argsObj,
                        new JsonArray(resId, me, "buyout", NumNode(price), null, null)));
                }
            }
        }

        if (ScenarioJson.GetStrOrNull(era, "AffinityOrientation") != "Merchant") return offers;
        JsonObject? meter = ScenarioJson.GetObj(era, "PowerInvestor");
        if (meter == null) return offers;
        if (!ScenarioJson.IsExactInt(meter["ViewerEmpireIndex"], out long mv) || mv != me ||
            !ScenarioJson.SameJson(meter["Turn"], meta["Turn"]))
            throw new InvalidDataException("investment quote from another player or turn");
        double? balance = Stock(eco, "Influence");
        if (ScenarioJson.GetStrOrNull(meter, "FailureFlags") != "None" || !balance.HasValue ||
            !ScenarioJson.IsExactInt(meter["CompletedInvestments"], out long compInv) || compInv < 0)
            return offers;

        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonObject r in (ScenarioJson.GetArr(eco, "Resources") ?? new JsonArray()).OfType<JsonObject>())
        {
            string? mapRes = ScenarioJson.GetStrOrNull(r, "MapResourceName");
            string? rName = ScenarioJson.GetStrOrNull(r, "Name");
            if (!string.IsNullOrEmpty(mapRes) && !string.IsNullOrEmpty(rName) && ScenarioJson.GetBoolOrFalse(r, "HasAppeared"))
                names[mapRes] = rName;
        }
        var deposits = new Dictionary<long, JsonObject>();
        foreach (JsonObject t in (ScenarioJson.GetArr(map, "ExploredTerritories") ?? new JsonArray()).OfType<JsonObject>())
        {
            foreach (JsonObject d in (ScenarioJson.GetArr(t, "ExploredResourceDeposits") ?? new JsonArray()).OfType<JsonObject>())
            {
                if (!ScenarioJson.GetBoolOrFalse(d, "ExtractorStateKnown") ||
                    !ScenarioJson.IsExactInt(t["OwnerEmpireIndex"], out long tOwner) ||
                    !ScenarioJson.IsExactInt(d["OwnerEmpireIndex"], out long dOwner) || tOwner != dOwner ||
                    !ScenarioJson.IsExactInt(t["TerritoryIndex"], out long tTerr) ||
                    !ScenarioJson.IsExactInt(d["TerritoryIndex"], out long dTerr) || tTerr != dTerr)
                    continue;
                if (!ScenarioJson.IsExactInt(d["TileIndex"], out long dt)) continue;
                if (deposits.ContainsKey(dt)) throw new InvalidDataException("ambiguous investment site");
                deposits[dt] = d;
            }
        }
        var quotes = new HashSet<long>();
        var quoteIds = new HashSet<long>();
        foreach (JsonObject q in (ScenarioJson.GetArr(meter, "Deposits") ?? new JsonArray()).OfType<JsonObject>())
        {
            string? qRes = ScenarioJson.GetStrOrNull(q, "Resource");
            if (!ScenarioJson.IsExactInt(q["TileIndex"], out long tile) || !deposits.TryGetValue(tile, out JsonObject? d) ||
                quotes.Contains(tile) || !ScenarioJson.IsExactInt(q["DepositIndex"], out long qDep) ||
                quoteIds.Contains(qDep) || tile < 0 || tile >= width * height ||
                !ScenarioJson.IsExactInt(d["Column"], out long dc) || dc != tile % width ||
                !ScenarioJson.IsExactInt(d["Row"], out long dr) || dr != tile / width ||
                !ScenarioJson.IsExactInt(q["ViewerEmpireIndex"], out long qv) || qv != me ||
                qRes == null || !names.TryGetValue(qRes, out string? normName) ||
                ScenarioJson.GetStrOrNull(d, "ResourceName") != qRes ||
                !ScenarioJson.IsExactInt(q["OwnerEmpireIndex"], out long owner) || owner < 0 ||
                !ScenarioJson.IsExactInt(d["OwnerEmpireIndex"], out long depOwner) || depOwner != owner ||
                !ScenarioJson.IsExactInt(d["DepositIndex"], out long ddIdx) || ddIdx != qDep || qDep < 0 ||
                (owner != me && (!live.TryGetValue(tile, out JsonNode? lv) || !ScenarioJson.IsExactInt(lv, out long lvInt) || lvInt != qDep)))
                throw new InvalidDataException("investment not confirmed in player view");
            quotes.Add(tile);
            quoteIds.Add(qDep);
            bool precise = ScenarioJson.Prop(q, "InfluenceCostExact") != null;
            if (precise != (ScenarioJson.Prop(meter, "InfluenceCostExact") != null) ||
                (precise && ScenarioJson.Prop(eco, "InfluenceStockExact") == null))
                continue;
            double? cost = Reading(q, "InfluenceCost");
            double? meterCost = Reading(meter, "InfluenceCost");
            if (ScenarioJson.GetStrOrNull(q, "FailureFlags") != "None" ||
                ScenarioJson.GetStrOrNull(q, "AffinityFlags") != "None" ||
                !cost.HasValue || cost.Value < 0d || !meterCost.HasValue || cost.Value != meterCost.Value ||
                cost.Value > balance.Value ||
                !ScenarioJson.IsBool(d["IsRansacked"], out bool ransacked) || ransacked ||
                !ScenarioJson.IsBool(d["HasExtractor"], out bool hasExt))
                continue;
            bool mine = owner == me;
            bool minor = owner >= majorCount;
            string mode = hasExt ? "invest" : "build";
            string expected = hasExt
                ? (mine ? "InvestInMyExtractor" : minor ? "InvestInMinorExtractor" : "InvestInOtherMajorExtractor")
                : (mine ? "BuildExtractorForMe" : minor ? "BuildExtractorForMinorFaction" : "BuildExtractorForOtherMajor");
            if (ScenarioJson.GetStrOrNull(q, "Outcome") != expected) continue;
            offers.Add(new JsonArray("develop_deposit",
                new JsonObject { ["op"] = "invest", ["x"] = dc, ["y"] = dr },
                new JsonArray(normName, owner, mode, NumNode(cost), NumNode(Reading(q, "MoneyGain")), NumNode(Reading(q, "OwnerMoneyGain")))));
        }
        return offers;
    }

    public static JsonArray DebtDecisions(JsonObject v)
    {
        var rows = new JsonArray();
        JsonObject meta = ScenarioJson.GetObj(v, "Meta") ?? throw new InvalidDataException("Missing Meta");
        JsonObject eco = ScenarioJson.GetObj(v, "Economy") ?? throw new InvalidDataException("Missing Economy");
        JsonObject dip = ScenarioJson.GetObj(v, "Diplomacy") ?? throw new InvalidDataException("Missing Diplomacy");
        if (!ScenarioJson.IsExactInt(meta["EmpireIndex"], out long me)) return rows;
        double? money = Stock(eco, "Money");
        if (!money.HasValue || !TryToDecimal(money.Value, out decimal moneyDec)) return rows;
        long? scale = null;
        if (ScenarioJson.Prop(eco, "FixedPointScale") != null)
        {
            if (!ScenarioJson.IsExactInt(eco["FixedPointScale"], out long sc) || sc <= 0) return rows;
            scale = sc;
        }
        bool hasTurnKey = meta.ContainsKey("Turn");
        bool hasTurn = ScenarioJson.IsExactInt(meta["Turn"], out long turnVal);
        if (hasTurnKey && !hasTurn) return rows;
        foreach (JsonObject r in (ScenarioJson.GetArr(dip, "MajorRelations") ?? new JsonArray()).OfType<JsonObject>())
        {
            if (!ScenarioJson.IsBool(r["IsAtWar"], out bool atWar) || atWar ||
                ScenarioJson.GetStrOrNull(r, "DiplomaticState") == "War") continue;
            bool canAccept = (ScenarioJson.GetArr(r, "AvailableActions") ?? new JsonArray()).OfType<JsonObject>()
                .Any(x => ScenarioJson.GetStrOrNull(x, "Action") == "AcceptDemands" &&
                          ScenarioJson.GetBoolOrFalse(x, "IsAvailable") &&
                          ScenarioJson.GetBoolOrFalse(x, "CanAfford") &&
                          (ScenarioJson.GetStrOrNull(x, "FailureFlags") is "" or "None"));
            if (!canAccept || !ScenarioJson.IsExactInt(r["OtherEmpireIndex"], out long peer) || peer == me) continue;
            var demands = (ScenarioJson.GetArr(dip, "Demands") ?? new JsonArray()).OfType<JsonObject>()
                .Where(d => ScenarioJson.IsExactInt(d["TargetEmpireIndex"], out long dt) && dt == me &&
                            ScenarioJson.IsExactInt(d["InitiatorEmpireIndex"], out long di) && di == peer &&
                            ScenarioJson.GetStrOrNull(d, "Status") is "Valid" or "Active" or "Enforced" or "Pending")
                .ToList();
            if (hasTurn)
            {
                demands = demands.Where(d => ScenarioJson.IsExactInt(d["TurnCreated"], out long tc) && tc <= turnVal &&
                                             ScenarioJson.IsExactInt(d["Index"], out long idx) && idx >= 0).ToList();
                if (demands.Select(d => ScenarioJson.IsExactInt(d["Index"], out long idx) ? idx : NoneIndex).Distinct().Count() != demands.Count)
                    continue;
            }
            var costs = new List<(long Val, long Count)>();
            bool valid = true;
            foreach (JsonObject d in demands)
            {
                if (ScenarioJson.GetStrOrNull(d, "TargetGainType") != "Money") continue;
                double? mv = Reading(d, "MoneyValue");
                if (!mv.HasValue || mv.Value < 0d || mv.Value > (double)MaxInt32Dec || Math.Floor(mv.Value) != mv.Value ||
                    !ScenarioJson.IsExactInt(d["GrievanceCount"], out long gc) || gc < 1)
                {
                    valid = false;
                    break;
                }
                costs.Add(((long)mv.Value, gc));
            }
            if (!valid || costs.Count == 0 || costs.Sum(c => c.Count) > (long)MaxInt32Dec) continue;
            decimal amount = costs.Sum(c => (decimal)c.Val * c.Count);
            decimal balance = moneyDec - amount;
            if (scale.HasValue)
            {
                decimal raw = balance * scale.Value;
                if (!(raw > MinInt32NegDec && raw < MaxInt32Dec) || decimal.Truncate(raw) != raw) continue;
            }
            if (amount > 0m && balance < 0m)
                rows.Add(new JsonArray(peer, (long)amount, (double)balance));
        }
        return rows;
    }

}
