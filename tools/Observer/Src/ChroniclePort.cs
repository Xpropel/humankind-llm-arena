using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.Observer;

/// <summary>
/// C# port of tools/Observer/chronicle.py (opening identity validation, grid checks,
/// and per-seat timeline metric extraction).
/// </summary>
internal static class ChroniclePort
{
    private static readonly Regex SafeCultureRegex = new(@"^[a-zA-Z0-9_. -]{1,96}\z", RegexOptions.Compiled);
    private static readonly HashSet<string> DraftStatuses = new(StringComparer.Ordinal)
    {
        "None", "Draft", "Filling", "WaitingToBeFilled"
    };

    internal static JsonObject Identity(JsonObject rec)
    {
        JsonObject p = ObserverJson.GetObj(rec, "Plan") ?? throw new InvalidDataException("Expected Plan object");
        ObserverJson.Require(ObserverJson.IsExactInt(rec["Schema"], out long schema) && schema == 2, "Expected Schema=2");
        ObserverJson.Require(ObserverJson.GetBoolOrFalse(rec, "ConditionsMet"), "Expected ConditionsMet=true");
        ObserverJson.Require(
            rec.TryGetPropertyValue("Failures", out JsonNode? failuresNode) &&
            failuresNode is JsonArray failures &&
            failures.Count == 0,
            "Expected empty Failures");
        string? gameId = ObserverJson.GetStrOrNull(rec, "GameId");
        string? loadId = ObserverJson.GetStrOrNull(rec, "LoadId");
        ObserverJson.Require(!string.IsNullOrEmpty(gameId) && !string.IsNullOrEmpty(loadId), "Missing GameId/LoadId");
        ObserverJson.Require(
            ObserverJson.IsExactInt(rec["Turn"], out long turn) &&
            ObserverJson.IsExactInt(p["SourceTurn"], out long srcTurn) &&
            ObserverJson.IsExactInt(p["TargetTurn"], out long tgtTurn) &&
            turn == srcTurn && turn == tgtTurn,
            "Turn mismatch in opening identity");
        ObserverJson.Require(
            ObserverJson.IsExactInt(p["SeatCount"], out long seatCount) && seatCount >= 2 && seatCount <= 10,
            "SeatCount must be in 2..10");
        foreach (string k in new[] { "BeforeHandoff", "AtHandoff", "Stocks", "Players", "NewGame", "CheckpointTitle" })
        {
            if (p.TryGetPropertyValue(k, out JsonNode? v) && IsTruthy(v))
                throw new InvalidDataException("Expected unmodified opening without " + k);
        }
        string? srcSha = ObserverJson.GetStrOrNull(p, "SourceSha256");
        string? fp = ObserverJson.GetStrOrNull(rec, "Fingerprint");
        ObserverJson.Require(ObserverJson.IsHex64(srcSha) && ObserverJson.IsHex64(fp), "Invalid SHA/Fingerprint");
        JsonObject res = ObserverJson.Pick(rec, "GameId", "LoadId", "Turn", "FingerprintVersion", "Fingerprint");
        res["NumberOfMajorEmpires"] = seatCount;
        res["SourceSha256"] = srcSha!.ToLowerInvariant();
        return res;
    }

    internal static void ValidateGridIndices(JsonArray tiles)
    {
        ObserverJson.Require(tiles.Count > 0, "Empty world grid");
        var seen = new HashSet<long>();
        long min = long.MaxValue;
        long max = long.MinValue;
        foreach (JsonNode? n in tiles)
        {
            long tileIdx = 0;
            ObserverJson.Require(n is JsonObject obj && ObserverJson.IsExactInt(obj["TileIndex"], out tileIdx), "Invalid tile entry");
            ObserverJson.Require(seen.Add(tileIdx), "Duplicate TileIndex");
            if (tileIdx < min) min = tileIdx;
            if (tileIdx > max) max = tileIdx;
        }
        ObserverJson.Require(min == 0 && max == seen.Count - 1, "Invalid world grid");
    }

    internal static JsonObject Metric(JsonObject view)
    {
        JsonObject meta = ObserverJson.GetObj(view, "Meta") ?? throw new InvalidDataException("Missing Meta");
        JsonObject econ = ObserverJson.GetObj(view, "Economy") ?? throw new InvalidDataException("Missing Economy");
        JsonObject era = ObserverJson.GetObj(view, "EraAndCulture") ?? throw new InvalidDataException("Missing EraAndCulture");
        JsonObject? army = ObserverJson.GetObj(view, "Military");
        JsonObject? dip = ObserverJson.GetObj(view, "Diplomacy");
        JsonObject? counts = ObserverJson.GetObj(econ, "CityCounts");
        ObserverJson.Require(ObserverJson.IsExactInt(meta["EmpireIndex"], out long owner), "Missing Meta.EmpireIndex");

        string culture = ObserverJson.GetStrOrNull(era, "CurrentFactionName") ?? string.Empty;
        string forbidden = "sk" + "-";
        ObserverJson.Require(culture.Length == 0 || (SafeCultureRegex.IsMatch(culture) &&
            !culture.ToLowerInvariant().Contains(forbidden, StringComparison.Ordinal)),
            "Unexpected culture identifier");

        JsonArray? settlements = ObserverJson.GetArr(view, "Settlements");
        long? cities = settlements == null ? (long?)null : settlements.Count(x => x is JsonObject o && ObserverJson.GetStrOrNull(o, "Status") == "City");

        long? warCounter = null;
        if (dip != null && dip.TryGetPropertyValue("NumberOfWars", out JsonNode? wcNode) &&
            ObserverJson.IsExactInt(wcNode, out long wc) && wc >= 0 && wc <= int.MaxValue)
        {
            warCounter = wc;
        }
        long? wars = null;
        JsonArray? rels = ObserverJson.GetArr(dip, "MajorRelations");
        if (rels != null && rels.All(r => r is JsonObject ro && ObserverJson.IsBool(ro["IsAtWar"], out _)))
        {
            wars = rels.Count(r => ObserverJson.GetBoolOrFalse((JsonObject)r!, "IsAtWar"));
        }

        JsonArray? battles = ObserverJson.GetArr(army, "ActiveBattles");
        long? engaged = battles == null ? (long?)null : battles.Count(b => b is JsonObject bo && IsOnSide(bo, owner));
        JsonArray? sieges = ObserverJson.GetArr(army, "ActiveSieges");
        long? activeSieges = sieges == null ? (long?)null : sieges.Count(q => q is JsonObject qo && IsBesieging(qo, owner));
        JsonArray? demands = ObserverJson.GetArr(dip, "Demands");
        JsonArray? offers = ObserverJson.GetArr(dip, "SurrenderPropositions");
        long? drafts = offers == null ? (long?)null : offers.Count(q => q is JsonObject qo &&
            ObserverJson.IsExactInt(qo["EmpireToFill"], out long ed) && ed == owner &&
            ObserverJson.GetStrOrNull(qo, "Status") is string st && DraftStatuses.Contains(st));

        long? shortfall = ComputeLicenseShortfall(ObserverJson.GetArr(econ, "Resources"));
        JsonObject? tech = ObserverJson.GetObj(view, "Technology");

        var res = new JsonObject
        {
            ["Turn"] = CloneOrNull(meta["Turn"]),
            ["LoadId"] = CloneOrNull(meta["LoadId"]),
            ["Frame"] = CloneOrNull(meta["SandboxFrame"]),
            ["EmpireIndex"] = owner,
            ["Era"] = CloneOrNull(era["CurrentEraIndex"]),
            ["Culture"] = culture,
            ["Fame"] = BalanceNode(meta, "OwnFame"),
            ["Money"] = BalanceNode(econ, "MoneyStock"),
            ["Income"] = BalanceNode(econ, "MoneyNet"),
            ["Population"] = CloneOrNull(econ["TotalCitiesPopulation"]),
            ["Influence"] = BalanceNode(econ, "InfluenceStock"),
            ["Research"] = BalanceNode(econ, "ResearchNet"),
            ["Armies"] = ObserverJson.GetArr(army, "OwnArmies")?.Count,
            ["Cities"] = cities,
            ["WarCounter"] = warCounter,
            ["Wars"] = wars,
            ["Engaged"] = engaged,
            ["Sieges"] = activeSieges,
            ["Captured"] = WholeOrNull(counts?["CapturedCityCount"]),
            ["Occupied"] = WholeOrNull(counts?["OccupiedCityCount"]),
            ["Technologies"] = WholeOrNull(tech?["CompletedCount"]),
            ["Shortfall"] = shortfall,
            ["Demands"] = demands?.Count,
            ["Drafts"] = drafts
        };
        return res;
    }

    private static bool IsOnSide(JsonObject b, long owner)
    {
        JsonObject? own = ObserverJson.GetObj(b, "ViewerTurn");
        if (b.TryGetPropertyValue("IsFinished", out JsonNode? fin) && (!ObserverJson.IsBool(fin, out bool fb) || fb))
            return false;
        if (!b.ContainsKey("IsFinished")) return false;
        if (!ObserverJson.IsExactInt(own?["EmpireIndex"], out long oEmp) || oEmp != owner) return false;
        if ((own?["BattleState"]?.ToJsonString() ?? "null") != (b["BattleState"]?.ToJsonString() ?? "null")) return false;
        if (ObserverJson.GetStrOrNull(own, "ViewerRole") == "Reinforcement")
        {
            if (ObserverJson.GetBoolOrFalse(own, "OwnContenderVerified")) return true;
            JsonArray? units = ObserverJson.GetArr(ObserverJson.GetObj(b, "Report"), "Units");
            return units != null && units.Any(u => u is JsonObject uo &&
                ObserverJson.IsExactInt(uo["EmpireIndex"], out long ue) && ue == owner &&
                ObserverJson.GetBoolOrFalse(uo, "IsVisibleToViewer"));
        }
        bool hasAtk = b.ContainsKey("AttackerEmpireIndex");
        bool hasDef = b.ContainsKey("DefenderEmpireIndex");
        if (!hasAtk && !hasDef) return true;
        return (ObserverJson.IsExactInt(b["AttackerEmpireIndex"], out long atk) && atk == owner) ||
               (ObserverJson.IsExactInt(b["DefenderEmpireIndex"], out long def) && def == owner);
    }

    private static bool IsBesieging(JsonObject q, long owner)
    {
        if (!ObserverJson.GetBoolOrFalse(q, "IsVisibleToViewer")) return false;
        string? role = ObserverJson.GetStrOrNull(q, "ViewerRole");
        return (role == "Besieger" && ObserverJson.IsExactInt(q["BesiegerEmpireIndex"], out long b) && b == owner) ||
               (role == "Defender" && ObserverJson.IsExactInt(q["DefenderEmpireIndex"], out long d) && d == owner);
    }

    private static long? ComputeLicenseShortfall(JsonArray? resources)
    {
        if (resources == null) return null;
        var licensed = resources.OfType<JsonObject>()
            .Where(r => r.TryGetPropertyValue("ObservedLicenses", out JsonNode? l) && IsTruthy(l))
            .ToList();
        if (licensed.Count == 0) return null;
        long shortfall = 0;
        foreach (JsonObject r in licensed)
        {
            long? delivery = WholeOrNull(r["ObservedDelivery"]);
            long? licenses = WholeOrNull(r["ObservedLicenses"]);
            if (!delivery.HasValue || !licenses.HasValue) return null;
            if (delivery.Value < licenses.Value) shortfall++;
        }
        return shortfall;
    }

    private static JsonNode? BalanceNode(JsonObject obj, string key)
    {
        if (obj.TryGetPropertyValue(key + "Exact", out JsonNode? ex) && ex != null)
            return ex.DeepClone();
        return obj.TryGetPropertyValue(key, out JsonNode? val) ? CloneOrNull(val) : null;
    }

    private static long? WholeOrNull(JsonNode? node) =>
        ObserverJson.IsExactInt(node, out long iv) && iv >= 0 && iv <= int.MaxValue ? iv : (long?)null;

    private static JsonNode? CloneOrNull(JsonNode? n) => n == null ? (JsonNode?)null : n.DeepClone();

    private static bool IsTruthy(JsonNode? node)
    {
        if (node == null) return false;
        if (ObserverJson.IsBool(node, out bool b)) return b;
        if (ObserverJson.IsExactInt(node, out long i)) return i != 0;
        if (ObserverJson.IsNumber(node, out _, out double dbl)) return dbl != 0d;
        if (ObserverJson.IsStr(node, out string s)) return s.Length > 0;
        if (node is JsonArray a) return a.Count > 0;
        if (node is JsonObject o) return o.Count > 0;
        return false;
    }

    internal static int RunCli(string[] args)
    {
        if (args.Length == 2 && args[0] == "--identity")
        {
            JsonObject rec = ObserverJson.ReadObject(Path.GetFullPath(args[1]));
            Console.WriteLine(Identity(rec).ToJsonString());
            return 0;
        }
        if (args.Length == 2 && args[0] == "--metric")
        {
            JsonObject view = ObserverJson.ReadObject(Path.GetFullPath(args[1]));
            Console.WriteLine(Metric(view).ToJsonString());
            return 0;
        }
        Console.Error.WriteLine("Usage: chronicle (--identity <rec.json> | --metric <view.json>)");
        return 2;
    }
}
