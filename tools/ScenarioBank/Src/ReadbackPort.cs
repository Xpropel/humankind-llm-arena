using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/readback.py.
/// Offline scoring and expectation engine for private single-seat player readback trials.
/// </summary>
public static partial class ReadbackPort
{
    public const string QwenModel = "qwen4-max";
    private static readonly Regex DefRx = new(@"\A[A-Za-z][A-Za-z0-9_]+\z", RegexOptions.Compiled);
    private static readonly Regex ResRx = new(@"\A[A-Za-z][A-Za-z0-9_]{0,95}\z", RegexOptions.Compiled);
    private static readonly Regex TechRx = new(@"\ATechnology_[A-Za-z0-9_]+\z", RegexOptions.Compiled);
    private static readonly Regex Hex32 = new(@"\A[0-9a-fA-F]{32}\z", RegexOptions.Compiled);
    private static readonly Regex Hex64 = new(@"\A[0-9a-fA-F]{64}\z", RegexOptions.Compiled);
    private static readonly HashSet<string> AllowedTools = new(StringComparer.Ordinal) { "view_panel", "read_manual", "map_atlas", "map_city", "map_hex", "end_turn" };
    private static readonly HashSet<string> IdKeys = new(StringComparer.Ordinal)
    {
        "seat", "turn", "other", "winner", "loser", "editor", "submittedTurn", "sender", "cityId",
        "warOpponents", "visibleOccupiedCenterTiles", "eraIndex", "productionTimer", "eliminationCountdown"
    };

    public static (string Task, string[] Panels) Question(string topic, string? resource = null, int? other = null, string? tech = null, int protocol = 5, string? project = null, int? city = null)
    {
        string b = "Read only your own current game panels. Use end_turn with exactly one JSON object encoded as its summary string. Never guess. Use null for missing readings, preserve true zeros, and do not add prose. ";
        Require(protocol >= 1 && protocol <= 5, "Unknown question revision");
        if (protocol >= 2) b += "Use integer indexes for seat and other (drop the E prefix) and an integer turn. Use JSON booleans and numbers, never numeric strings. ";
        if (topic is "control" or "peace") Require(protocol >= 2, "This topic requires the current question revision");
        switch (topic)
        {
            case "price":
                Require(protocol == 5 && project != null && DefRx.IsMatch(project) && city is > 0, "Select one displayed item and city");
                return (b + $"Read view_panel(tab='cities',targetId='{city}:buyout:item:{project}'). Return only seat, turn, cityId (integer), moneyQuote (direct money total), catalogAffordable (the game's money check, boolean or null if unknown), and requiresHex (boolean or null). Use the direct card for this city, not the queue head or another city. This is a read-only question.", new[] { "cities" });
            case "project":
                Require(protocol >= 2 && project != null && DefRx.IsMatch(project) && city is > 0, "Use a visible project definition and your city");
                return (b + $"Read view_panel(tab='wonders',targetId='project_cost:{project}:{city}'). Use precisely that selector. Return seat, turn, cityId (integer), ownProjectCost, invested, productionPerTurn, productionTimer " + (protocol >= 5 ? "(displayed finite integer only, null for frozen, no finite ETA or unknown), " : "(raw integer), ") + "frozen, participating (whether that city contributes), and isAvailable (the city's participation button). Preserve every unknown as null. A placement city is not automatically a contributor. Do not derive readings from percentages.", new[] { "wonders" });
            case "control":
                return (b + "Inspect empire and cities. Return only seat, turn, eliminationCountdown (the displayed integer, including an inactive negative value), controlledSettlements, controlledCities, ownArmies, occupiedCityCount (your cities under occupation), capturedCityCount (foreign cities captured by you), and visibleOccupiedCenterTiles (array of the displayed integer center tile IDs for occupied home cities). Use empire counters, not roster lengths or city-cap usage. Preserve an explicitly empty list as [] and an unavailable list as null. Do not infer locations from totals.", new[] { "empire", "cities" });
            case "peace":
                Require(other is >= 0, "Supply a visible negotiation partner");
                return (b + $"Inspect diplomacy with E{other}. For the active surrender terms between you, return only seat, turn, other, status (exact displayed string), winner, loser, editor (EmpireToFill), direction, sender, submittedTurn, forced, mustIncludeDemands, winnerWarScore and demandCost. Use integer empire indexes. Report direction as the displayed editing operation (propose or force) for a private draft, or incoming or outgoing for submitted terms as seen by you. Use the submission sender, turn and forced flag only if displayed for submitted terms. Use the explicit MustIncludeDemands indicator, never a calculation. Copy WinnerWarScore and DemandCost as numbers. Include every key, with null for unknown or inapplicable fields.", new[] { "diplomacy" });
            case "war":
                return (b + "Read military, diplomacy and cities. Return seat, " + (protocol >= 3 ? "turn, " : "") + "eraIndex, wars (number of wars), warOpponents (list of known opposing empire indexes currently at war with you), activeBattles " + (protocol >= 4 ? "(active battles involving you, including phase transitions and verified reinforcements, excluding observer markers), " : "(number of active battles in which you participate), ") + "ownArmies (exclude air squadrons), and support (array of objects with integer other and numeric ours and theirs for current war support, one per current war opponent only).", new[] { "military", "diplomacy", "cities" });
            case "ledger":
                Require(resource != null && ResRx.IsMatch(resource) && other is >= 0 and < 10, "Supply a visible resource identifier and trading partner");
                return (b + $"Inspect economy and trade for {resource}, including trade with E{other}. Return seat, turn, cityCount (cities counted against the cap), cityCap, totalAccess (all sources), ownExtracted (extracted access units in owned territories), purchased (licenses bought from this partner only), received (actual deliveries from this partner only). " + (protocol >= 2 ? "Also return produced (production after modifiers) and territoryAccessUnits (owned access units before checking extraction). Read OwnExtracted, Produced and TotalAccess separately. " : "") + "Do not substitute the total number of deposits, buyable units or all foreign purchases for this bilateral delivery.", new[] { "economy", "trade" });
            case "research":
                Require(tech != null && TechRx.IsMatch(tech), "Supply a visible technology ID");
                return (b + $"Inspect the research panel for {tech} and its immediate predecessors. Return seat, turn, state (exact engine technology state), isQueued" + (protocol >= 5 ? " (current listing, null if queue status unavailable)" : "") + ", prerequisiteSatisfied (boolean from the native game prerequisite check only), parents (list of all immediate predecessor IDs), completedParents (list of their completed IDs). Do not confuse available with already researched.", new[] { "research" });
            default: throw new InvalidDataException("Unknown topic");
        }
    }

    public static Dictionary<string, string> Targets(string topic, string? project, int? city) => topic switch
    {
        "price" => new() { ["cities"] = $"{city}:buyout:item:{project}" },
        "project" => new() { ["wonders"] = $"project_cost:{project}:{city}" },
        _ => new()
    };

    public static int? Received(JsonObject offer)
    {
        bool hasValid = offer.TryGetPropertyValue("ValidAccesses", out var vn) && vn != null;
        bool hasFrozen = offer.TryGetPropertyValue("FrozenAccesses", out var fn) && fn != null;
        if (!hasValid && !hasFrozen) return OptNonNegInt(offer, "ReceivedCount");
        if (vn is not JsonArray va || fn is not JsonArray fa || va.Count + fa.Count != 1) return null;
        if ((va.Count > 0 ? va[0] : fa[0]) is not JsonObject row) return null;
        if (!TryNonNegInt(offer["PurchasedCount"], out int p) || !TryNonNegInt(offer["SharedCount"], out int sh) ||
            !TryNonNegInt(row["Value"], out int val) || !TryNonNegInt(row["ShortSupply"], out int ss) || !TryNonNegInt(row["LeechedResources"], out int lr)) return null;
        if (val != p || p == 0 || sh != 0 || (long)ss + lr > val) return null;
        return fa.Count > 0 ? 0 : val - ss - lr;
    }

    public static JsonObject Expected(JsonObject v, string topic, string release, string? resource = null, int? other = null, string? tech = null, int? protocol = null, string? project = null, int? city = null)
    {
        var meta = v["Meta"]!.AsObject();
        int proto = protocol ?? (meta["BridgeVersion"]?.GetValue<string>() == release ? 5 : 4);
        Require(proto >= 1 && proto <= 5, "Unknown question revision");
        int seat = ReqNonNegInt(meta, "EmpireIndex"), turn = ReqNonNegInt(meta, "Turn");
        if (proto >= 5)
        {
            Require(meta["BridgeVersion"]?.GetValue<string>() == release && ReqBool(meta, "IsAlive") &&
                TryNonNegInt(meta["SandboxFrame"], out _) && OutcomesPort.SeedHidden(meta) && NoUnavailable(v), "Current live seat required");
            if (topic is "war" or "ledger" or "peace")
            {
                var dv = v["Diplomacy"]!["GrievanceViewerEmpireIndex"];
                Require(dv == null || (TryNonNegInt(dv, out int dvi) && dvi == seat), "Wrong diplomacy viewer");
            }
        }
        return topic switch
        {
            "control" => EvalControl(v, proto),
            "peace" => EvalPeace(v, other ?? throw new InvalidDataException("Missing partner"), proto),
            "price" => EvalPrice(v, city ?? throw new InvalidDataException("Missing city"), project ?? "", proto),
            "project" => EvalProject(v, project ?? "", city ?? throw new InvalidDataException("Missing city"), proto),
            "war" => EvalWar(v, proto),
            "ledger" => EvalLedger(v, resource ?? "", other ?? throw new InvalidDataException("Missing partner"), proto),
            "research" => EvalResearch(v, tech ?? "", proto),
            _ => throw new InvalidDataException("Unknown topic")
        };
    }

    private static JsonObject EvalControl(JsonObject v, int proto)
    {
        var meta = v["Meta"]!.AsObject();
        Require(proto >= 2 && ReqBool(meta, "IsAlive") && TryNonNegInt(meta["SandboxFrame"], out _) && NoUnavailable(v), "Invalid control frame");
        var counts = v["Economy"]!["CityCounts"] as JsonObject ?? new JsonObject();
        string[] idKeys = { "ViewerEmpireIndex", "Turn", "SandboxFrame" }, metaKeys = { "EmpireIndex", "Turn", "SandboxFrame" };
        if (idKeys.Any(k => counts.TryGetPropertyValue(k, out var cv) && cv != null))
            for (int i = 0; i < 3; i++) Require(OptNonNegInt(counts, idKeys[i]) == OptNonNegInt(meta, metaKeys[i]), "Control counters belong to another player or frame");
        else Require(counts["ArmyCount"] == null && v["Map"]!["VisibleOccupiedCities"] == null, "Unbound control counters");
        int? timer = meta.TryGetPropertyValue("EliminationCountdown", out var tn) && tn != null ? ReqStrictInt(meta, "EliminationCountdown") : null;
        return new JsonObject
        {
            ["seat"] = ReqNonNegInt(meta, "EmpireIndex"), ["turn"] = ReqNonNegInt(meta, "Turn"), ["eliminationCountdown"] = ToIntNode(timer),
            ["controlledSettlements"] = OptNonNegNum(counts, "SettlementCount"), ["controlledCities"] = OptNonNegNum(counts, "CityCount"),
            ["ownArmies"] = OptNonNegNum(counts, "ArmyCount"), ["occupiedCityCount"] = OptNonNegNum(counts, "OccupiedCityCount"),
            ["capturedCityCount"] = OptNonNegNum(counts, "CapturedCityCount"), ["visibleOccupiedCenterTiles"] = EvalOccupiedCenters(v, counts)
        };
    }

    private static JsonNode? EvalOccupiedCenters(JsonObject v, JsonObject counts)
    {
        if (!v["Map"]!.AsObject().TryGetPropertyValue("VisibleOccupiedCities", out var rn) || rn == null) return null;
        var rows = rn as JsonArray ?? throw new InvalidDataException("Invalid VisibleOccupiedCities");
        var meta = v["Meta"]!.AsObject(); var map = v["Map"]!.AsObject();
        double? cnt = OptNonNegNumVal(counts["OccupiedCityCount"]);
        Require(ReqBool(map, "HexTilesIncluded") && cnt.HasValue && rows.Count <= cnt.Value, "Incomplete occupied-city observations");
        int me = ReqNonNegInt(meta, "EmpireIndex"), w = ReqNonNegInt(meta, "WorldWidth"), h = ReqNonNegInt(meta, "WorldHeight");
        var ids = new HashSet<int>(); var tiles = new SortedSet<int>();
        var ownCities = (v["Settlements"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();
        var hexes = (map["ExploredHexTiles"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();
        var areas = (map["ExploredTerritories"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();
        foreach (var node in rows)
        {
            var r = node!.AsObject();
            int city = ReqNonNegInt(r, "SettlementGuid"), tile = ReqNonNegInt(r, "CenterTileIndex"), region = ReqNonNegInt(r, "TerritoryIndex"), owner = ReqNonNegInt(r, "ControllerEmpireIndex");
            Require(city > 0 && ids.Add(city) && tiles.Add(tile) && tile < w * h && ReqBool(r, "IsCaptured") &&
                OptNonNegInt(r, "OriginalEmpireIndex") == me && Known(meta, owner) &&
                !ownCities.Any(x => OptNonNegInt(x, "SettlementGuid") == city || OptNonNegInt(x, "TileIndex") == tile), "City outside viewer occupation records");
            var cell = One(hexes.Where(x => OptNonNegInt(x, "TileIndex") == tile).ToList());
            var area = One(areas.Where(x => OptNonNegInt(x, "TerritoryIndex") == region).ToList());
            Require(cell["VisibilityState"]?.GetValue<string>() == "LiveVisible" && OptNonNegInt(cell, "TerritoryIndex") == region &&
                OptNonNegInt(cell, "Row") == tile / w && OptNonNegInt(cell, "Column") == tile % w &&
                ReqBool(area, "Claimed") && ReqBool(area, "IsOwnedByCity") && area["SettlementStatus"]?.GetValue<string>() == "City" &&
                OptNonNegInt(area, "SettlementGuid") == city && OptNonNegInt(area, "OwnerEmpireIndex") == owner &&
                OptNonNegInt(area, "SettlementCenterTileIndex") == tile, "Unconfirmed occupied-city center");
        }
        return new JsonArray(tiles.Select(t => (JsonNode)JsonValue.Create(t)!).ToArray());
    }

    private static JsonObject EvalPeace(JsonObject v, int other, int proto)
    {
        var meta = v["Meta"]!.AsObject(); var d = v["Diplomacy"]!.AsObject();
        int me = ReqNonNegInt(meta, "EmpireIndex"), turn = ReqNonNegInt(meta, "Turn");
        var gv = d["GrievanceViewerEmpireIndex"];
        Require(proto >= 2 && Known(meta, other) && (gv == null || (TryStrictInt(gv, out int gvi) && (gvi == me || gvi < 0 && gvi == 0 - 1))), "Unknown negotiation partner or viewer");
        var rel = One(d["MajorRelations"]!.AsArray().OfType<JsonObject>().Where(x => OptNonNegInt(x, "OtherEmpireIndex") == other).ToList());
        var conflict = rel["Conflict"] as JsonObject;
        Require((!rel.TryGetPropertyValue("OtherIsAlive", out var oan) || (oan != null && IsExactBool(oan, true))) &&
            (!rel.TryGetPropertyValue("IsFullyKnown", out var ifkn) || (ifkn != null && IsExactBool(ifkn, true))) &&
            (!rel.TryGetPropertyValue("DiplomaticState", out var dsn) || (dsn != null && ScenarioJson.IsStr(dsn, out string ds) && ds != "PartialyKnown")) &&
            (conflict == null || (OptNonNegInt(conflict, "ViewerEmpireIndex") == me && OptNonNegInt(conflict, "PartnerEmpireIndex") == other && ReqBool(conflict, "SurrenderSlotsRead"))),
            "Unconfirmed negotiation source");
        var visible = new List<(JsonObject P, string? Op)>();
        foreach (var p in d["SurrenderPropositions"]!.AsArray().OfType<JsonObject>())
        {
            int w = ReqNonNegInt(p, "WinnerEmpireIndex"), l = ReqNonNegInt(p, "LoserEmpireIndex");
            int? ed = OptStrictInt(p, "EmpireToFill");
            Require(w != l && (me == w || me == l), "Foreign negotiation in player view");
            int peer = w == me ? l : w;
            Require(Known(meta, peer) && (!ed.HasValue || ed.Value == 0 - 1 || ed.Value == w || ed.Value == l), "Unbound negotiation parties");
            string status = p.TryGetPropertyValue("Status", out var stN) && ScenarioJson.IsStr(stN, out string stS) ? stS : throw new InvalidDataException("Unknown negotiation stage");
            string? slot = !p.TryGetPropertyValue("EditorSlot", out var slN) || slN == null ? null : (ScenarioJson.IsStr(slN, out string slS) ? slS : throw new InvalidDataException("Unknown negotiation stage"));
            string? op = null;
            if (status is "None" or "Draft")
            {
                op = slot switch { "CurrentSurrenderToOtherProposition" => "propose", "ForcedOtherToSurrenderProposition" => "force", _ => null };
                Require(ed == me && op != null && ((op == "force") == (w == me)), "Unconfirmed or private editor");
                if (!ReqBool(p, "ReceivesEdits")) continue;
            }
            else
            {
                Require(slot == null && status is "Proposed" or "Countered" or "WaitingForValidation", "Unknown negotiation stage");
                if (status == "WaitingForValidation") continue;
            }
            if (peer == other) visible.Add((p, op));
        }
        var (prop, dirOp) = One(visible);
        int pw = ReqNonNegInt(prop, "WinnerEmpireIndex"), pl = ReqNonNegInt(prop, "LoserEmpireIndex");
        int? ped = OptNonNegInt(prop, "EmpireToFill");
        int? sender = null, submitted = null; bool? forced = null, must = null; string? dir = dirOp;
        if (dirOp != null)
        {
            if (prop["DemandTerms"] is JsonArray dt && dt.Count > 0 && prop.TryGetPropertyValue("MustIncludeDemands", out var mn) && mn != null)
                must = ReqBoolVal(mn);
        }
        else if (prop.TryGetPropertyValue("IsForced", out var fn) && fn != null)
        {
            forced = ReqBoolVal(fn); sender = forced.Value ? pw : pl; dir = sender == me ? "outgoing" : "incoming";
            int? st = OptNonNegInt(prop, "ProposedAtTurn"); if (st.HasValue && st.Value <= turn) submitted = st;
        }
        double? cost = OutcomesPort.Reading(prop, "OverallDemandCost");
        return new JsonObject
        {
            ["seat"] = me, ["turn"] = turn, ["other"] = other, ["status"] = OptStr(prop, "Status"),
            ["winner"] = pw, ["loser"] = pl, ["editor"] = ToIntNode(ped), ["direction"] = dir, ["sender"] = ToIntNode(sender),
            ["submittedTurn"] = ToIntNode(submitted), ["forced"] = forced.HasValue ? JsonValue.Create(forced.Value) : null,
            ["mustIncludeDemands"] = must.HasValue ? JsonValue.Create(must.Value) : null,
            ["winnerWarScore"] = ToDblNode(OutcomesPort.Reading(prop, "WinnerWarScore")), ["demandCost"] = ToDblNode(cost is >= 0 ? cost : null)
        };
    }

    private static JsonObject EvalPrice(JsonObject v, int city, string project, int proto)
    {
        Require(proto == 5 && city > 0 && DefRx.IsMatch(project), "Select one real catalog entry");
        var own = One(v["Settlements"]!.AsArray().OfType<JsonObject>().Where(s => OptNonNegInt(s, "SettlementGuid") == city).ToList());
        var item = One(own["AvailableConstructions"]!.AsArray().OfType<JsonObject>().Where(r => r["DefinitionName"]?.GetValue<string>() == project).ToList());
        var card = item["BuyoutInputs"] as JsonObject ?? new JsonObject();
        double? price = OptNonNegNumVal((item["UiBuyoutPrices"] as JsonObject)?["TotalBuyoutWithMoneyCost"]);
        Require(own["Status"]?.GetValue<string>() == "City" && card["SettlementStatus"]?.GetValue<string>() == "City" &&
            !ReqBool(card, "Captured") && ReqBool(item, "IsAvailable") && item["FailureFlags"]?.GetValue<string>() == "None" &&
            item["FullFailureFlags"]?.GetValue<string>() == "None" && !ReqBool(item, "IsSharedParticipation") &&
            OptStrictInt(item, "ProviderEmpireIndex") == 0 - 1 && ReqBool(card, "DefinitionAllowsBuyout") &&
            ReqBool(card, "BuyoutWithMoney") && !ReqBool(card, "InfluenceOnly") && !ReqBool(card, "MoneyOnly") && price.HasValue,
            "Missing visible catalog quote");
        double priceVal = price ?? throw new InvalidDataException("Missing visible catalog quote");
        bool? aff = item["CanAffordMoneyBuyout"] == null ? null : ReqBoolVal(item["CanAffordMoneyBuyout"]);
        return new JsonObject
        {
            ["seat"] = ReqNonNegInt(v["Meta"]!.AsObject(), "EmpireIndex"), ["turn"] = ReqNonNegInt(v["Meta"]!.AsObject(), "Turn"),
            ["cityId"] = city, ["moneyQuote"] = priceVal,
            ["catalogAffordable"] = aff.HasValue ? JsonValue.Create(aff.Value) : null, ["requiresHex"] = ReqBool(item, "IsPositionable")
        };
    }

    public static bool Equal(JsonNode? a, JsonNode? b, string? key = null)
    {
        if (a == null || b == null) return a == null && b == null;
        if (a is JsonObject ao) return b is JsonObject bo && ao.Count == bo.Count && ao.All(kv => bo.ContainsKey(kv.Key) && Equal(kv.Value, bo[kv.Key], kv.Key));
        if (a is JsonArray aa)
        {
            if (b is not JsonArray ba || aa.Count != ba.Count) return false;
            var unused = ba.ToList();
            foreach (var v in aa)
            {
                int idx = unused.FindIndex(x => Equal(v, x, key));
                if (idx < 0) return false;
                unused.RemoveAt(idx);
            }
            return true;
        }
        if (a is JsonValue aj && b is JsonValue bj)
        {
            if (key != null && IdKeys.Contains(key) && (aj.GetValueKind() == JsonValueKind.Number || bj.GetValueKind() == JsonValueKind.Number))
                return ScenarioJson.IsExactInt(aj, out long ia) && ScenarioJson.IsExactInt(bj, out long ib) && ia == ib;
            if (ScenarioJson.IsNumber(aj, out double da) && ScenarioJson.IsNumber(bj, out double db))
                return ExactSameNumber(aj, bj, da, db);
            return aj.GetValueKind() == bj.GetValueKind() && aj.ToJsonString() == bj.ToJsonString();
        }
        return false;
    }

    public static JsonObject Score(JsonObject truth, JsonObject answer)
    {
        var fields = new JsonObject(); int correct = 0;
        foreach (var kv in truth) { bool hit = answer.ContainsKey(kv.Key) && Equal(kv.Value, answer[kv.Key], kv.Key); fields[kv.Key] = hit; if (hit) correct++; }
        int unexpected = answer.Count(kv => !truth.ContainsKey(kv.Key));
        return new JsonObject { ["Fields"] = fields, ["Correct"] = correct, ["Count"] = truth.Count, ["UnexpectedFields"] = unexpected, ["Exact"] = correct == truth.Count && unexpected == 0 };
    }

    public static bool Panel(JsonObject row, string tab, string? target = null) =>
        row["Tool"]?.GetValue<string>() == "view_panel" && row["Succeeded"] is JsonValue sv && sv.GetValueKind() == JsonValueKind.True &&
        string.Equals((row["Tab"]?.GetValue<string>() ?? "").Trim(), tab, StringComparison.OrdinalIgnoreCase) &&
        (target == null || (row["Target"]?.GetValue<string>() ?? "").Trim() == target);

    public static int RunSelfTest(string repoRoot)
    {
        string props = Path.Combine(Path.GetFullPath(repoRoot), "Directory.Build.props");
        string release = XDocument.Load(props).Root?.Element("PropertyGroup")?.Element("ArenaReleaseVersion")?.Value ?? "";
        Require(release.Length > 0 && AllowedTools.Contains("end_turn") && Hex32.IsMatch(new string('a', 32)) && Hex64.IsMatch(new string('a', 64)), "Constants invalid");
        Require(!DefRx.IsMatch("Def_A\n") && !ResRx.IsMatch("Ore\n") && !TechRx.IsMatch("Technology_A\n") && !Hex64.IsMatch(new string('a', 64) + "\n"), "Regex trailing newline rejected");

        var (qTask, qPanels) = Question("price", project: "Extension_Test", city: 42);
        Require(qPanels.SequenceEqual(new[] { "cities" }) && qTask.Contains("42:buyout:item:Extension_Test", StringComparison.Ordinal) && Targets("price", "Extension_Test", 42)["cities"] == "42:buyout:item:Extension_Test", "price question");
        // Received trade math: 14 - 1 - 2 == 11
        Require(Received(new JsonObject { ["PurchasedCount"] = 14, ["SharedCount"] = 0, ["ValidAccesses"] = new JsonArray(new JsonObject { ["Value"] = 14, ["ShortSupply"] = 1, ["LeechedResources"] = 2 }), ["FrozenAccesses"] = new JsonArray() }) == 11, "Received ValidAccesses");
        Require(Received(new JsonObject { ["PurchasedCount"] = 14, ["SharedCount"] = 0, ["ValidAccesses"] = new JsonArray(), ["FrozenAccesses"] = new JsonArray(new JsonObject { ["Value"] = 14, ["ShortSupply"] = 0, ["LeechedResources"] = 0 }) }) == 0, "Received FrozenAccesses");
        // Score & multiplicity-sensitive Equal + full int64 precision
        var truth = new JsonObject { ["warOpponents"] = new JsonArray(0, 2), ["moneyQuote"] = 12.0 };
        Require(IsExactBool(Score(truth, new JsonObject { ["warOpponents"] = new JsonArray(2, 0), ["moneyQuote"] = 12 })["Exact"], true), "Exact unordered list + int/float");
        Require(!IsExactBool(Score(truth, new JsonObject { ["warOpponents"] = new JsonArray(0, 0), ["moneyQuote"] = 12 })["Exact"], true), "Multiplicity check");
        Require(ScenarioJson.IsExactInt(Score(truth, new JsonObject { ["warOpponents"] = new JsonArray(0, 2), ["moneyQuote"] = 12, ["extra"] = 1 })["UnexpectedFields"], out long ufc) && ufc == 1, "UnexpectedFields count");
        Require(!Equal(JsonValue.Create(9007199254740992L), JsonValue.Create(9007199254740993L), "amount"), "int64 precision in Equal");
        // Project v5 timer masking
        var projView = new JsonObject
        {
            ["Meta"] = new JsonObject { ["EmpireIndex"] = 1, ["Turn"] = 252, ["SandboxFrame"] = 79, ["IsAlive"] = true, ["BridgeVersion"] = release, ["WorldSeed"] = null },
            ["UnavailableSections"] = new JsonArray(),
            ["WondersAndProjects"] = new JsonObject { ["EmpireWideConstructions"] = new JsonArray(new JsonObject { ["EmpireIndex"] = 1, ["DefinitionName"] = "Project_One", ["Status"] = "InConstruction", ["IsAllocated"] = true, ["VisibleSiteOnly"] = false, ["CostExact"] = 0, ["InvestedExact"] = 17.125, ["RawProductionTimer"] = int.MaxValue, ["IsFrozen"] = false, ["ParticipantsObserved"] = true, ["ParticipatingSettlementGuids"] = new JsonArray(), ["ParticipationDefinitionName"] = "Build_This" }) },
            ["Settlements"] = new JsonArray(new JsonObject { ["SettlementGuid"] = 849, ["Status"] = "City", ["AvailableConstructions"] = new JsonArray(new JsonObject { ["DefinitionName"] = "Build_This", ["IsAvailable"] = false }) })
        };
        var projAns = Expected(projView, "project", release, project: "Project_One", city: 849);
        Require(projAns["productionTimer"] == null && ScenarioJson.IsNumber(projAns["ownProjectCost"], out double opc) && opc == 0d && IsExactBool(projAns["participating"], false), "Project v5 timer mask");
        VerifySr23Parity(release);
        Console.WriteLine($"ReadbackPort self-test passed (5/5 suites, {CrossoverPort.DeepModel}/{QwenModel} ready).");
        return 0;
    }

    private static bool NoUnavailable(JsonObject v) => v.TryGetPropertyValue("UnavailableSections", out var u) && u is JsonArray a && a.Count == 0;
    private static bool Known(JsonObject meta, int other) { int? cnt = OptNonNegInt(meta, "NumberOfMajorEmpires"); return other >= 0 && other != ReqNonNegInt(meta, "EmpireIndex") && (!cnt.HasValue || other < cnt.Value) && (meta["KnownFameStandings"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Count(r => OptNonNegInt(r, "EmpireIndex") == other && r.TryGetPropertyValue("IsSelf", out var isn) && IsExactBool(isn, false)) == 1; }
    private static T One<T>(List<T> rows) => rows.Count == 1 ? rows[0] : throw new InvalidDataException("Select a unique player-visible entry");
    private static bool TryStrictInt(JsonNode? n, out int v) { if (ScenarioJson.IsExactInt(n, out long lv) && lv >= int.MinValue && lv <= int.MaxValue) { v = (int)lv; return true; } v = 0; return false; }
    private static bool TryNonNegInt(JsonNode? n, out int v) { if (TryStrictInt(n, out v) && v >= 0) return true; v = 0; return false; }
    private static int ReqStrictInt(JsonObject o, string k) => o.TryGetPropertyValue(k, out var n) && TryStrictInt(n, out int v) ? v : throw new InvalidDataException("Expected int: " + k);
    private static int ReqNonNegInt(JsonObject o, string k) => o.TryGetPropertyValue(k, out var n) && TryNonNegInt(n, out int v) ? v : throw new InvalidDataException("Expected non-neg int: " + k);
    private static int ReqNonNegIntVal(JsonNode? n) => TryNonNegInt(n, out int v) ? v : throw new InvalidDataException("Expected non-neg int");
    private static int? OptStrictInt(JsonObject o, string k) => o.TryGetPropertyValue(k, out var n) && TryStrictInt(n, out int v) ? v : null;
    private static int? OptNonNegInt(JsonObject? o, string k) => o != null && o.TryGetPropertyValue(k, out var n) && TryNonNegInt(n, out int v) ? v : null;
    private static double? OptNum(JsonObject o, string k) => o.TryGetPropertyValue(k, out var n) && n != null ? (ScenarioJson.IsNumber(n, out double d) ? d : throw new InvalidDataException("Invalid number")) : null;
    private static double? OptNonNegNum(JsonObject o, string k) => o.TryGetPropertyValue(k, out var n) ? OptNonNegNumVal(n) : null;
    private static double? OptNonNegNumVal(JsonNode? n) => n == null ? null : (ScenarioJson.IsNumber(n, out double d) && d >= 0 ? d : throw new InvalidDataException("Invalid counter"));
    private static bool ReqBool(JsonObject o, string k) => o.TryGetPropertyValue(k, out var n) ? ReqBoolVal(n) : throw new InvalidDataException("Expected bool: " + k);
    private static bool ReqBoolVal(JsonNode? n) => ScenarioJson.IsBool(n, out bool b) ? b : throw new InvalidDataException("Expected bool");
    private static JsonNode? ToIntNode(int? v) => v.HasValue ? JsonValue.Create(v.Value) : null;
    private static JsonNode? ToDblNode(double? v) => v.HasValue ? JsonValue.Create(v.Value) : null;
    private static bool Require(bool ok, string msg) { if (!ok) throw new InvalidDataException(msg); return true; }
}
