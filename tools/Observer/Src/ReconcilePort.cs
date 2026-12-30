using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.Observer;

/// <summary>
/// C# port of tools/Observer/reconcile.py (binary32 float comparison, B1 order audit,
/// and FameScoreEmpireSorter read-only tie-break verifier).
/// </summary>
internal static class ReconcilePort
{
    internal const string B1BuyAllOrder = "OrderBuyAllTradeResourceAccesses";

    private static readonly HashSet<string> Singles = new(StringComparer.Ordinal)
    {
        "Economy.MoneyStock", "Economy.InfluenceStock", "Economy.MoneyNet", "Economy.InfluenceNet",
        "Economy.ResearchNet", "Economy.Stability", "Economy.EmpirePollutionStock",
        "Technology.Queue[].InvestedScience", "Technology.Queue[].Cost",
        "Technology.Queue[].TurnsRemainingEstimate", "Settlements[].Population",
        "Settlements[].ConstructionQueue[].InvestedProduction", "Settlements[].ConstructionQueue[].ProductionCost",
        "Settlements[].ConstructionQueue[].TurnsRemainingEstimate", "Meta.OwnFame", "Meta.KnownFameStandings[].Fame",
        "Military.OwnArmies[].CombatStrength", "Military.VisibleForeignArmies[].CombatStrength",
        "Military.ActiveBattles[].BattleUnits[].HealthRatio", "Military.ActiveBattles[].BattleUnits[].CombatHealthRatio",
        "Military.ActiveBattles[].Report.Units[].HealthRatio", "Military.ActiveBattles[].Report.Units[].CombatHealthRatio",
        "Military.ActiveBattles[].ViewerTurn.VisibleFortifications[].HealthRatio",
        "Military.ActiveSieges[].BesiegersCombatStrength", "Military.ActiveSieges[].DefendersCombatStrength",
        "Military.ActiveSieges[].SettlementFortification", "Military.ActiveSieges[].MilitiaFatigueStock",
        "Military.ActiveSieges[].MilitiaFatigueMax", "Military.ActiveSieges[].MilitiaFatigueNet",
        "Military.ActiveSieges[].SiegeWorksStock", "Military.ActiveSieges[].SiegeWorksMax", "Military.ActiveSieges[].SiegeWorksNet",
        "Diplomacy.MajorRelations[].MyWarSupport", "Diplomacy.MajorRelations[].TheirWarSupport",
        "Diplomacy.MajorRelations[].WarSupportMaximum", "Diplomacy.Demands[].MoneyValue",
        "WondersAndProjects.EmpireWideConstructions[].Invested", "WondersAndProjects.EmpireWideConstructions[].Cost"
    };

    private static readonly HashSet<string> SensitiveAuditKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "prompt", "prompts", "decision", "decisions", "reasoning", "reasoning_content",
        "credential", "credentials", "api_key", "apikey", "token", "authorization",
        "subject", "body"
    };

    private static readonly string[] OrderTypeKeys = { "OrderType", "orderType", "order_type" };

    internal static (int SameBinary32Spelling, List<string> DifferingFields) Changes(JsonNode? left, JsonNode? right)
    {
        var differing = new SortedSet<string>(StringComparer.Ordinal);
        int spelling = 0;

        void Walk(JsonNode? a, JsonNode? b, string key)
        {
            if (key == "Meta.SandboxFrame" || key == "Meta.CapturedAtUtc")
                return;
            if (a is JsonObject ao && b is JsonObject bo)
            {
                var keys = new HashSet<string>(ao.Select(kv => kv.Key), StringComparer.Ordinal);
                foreach (var kv in bo) keys.Add(kv.Key);
                foreach (string name in keys)
                {
                    string path = key.Length == 0 ? name : key + "." + name;
                    if (!ao.ContainsKey(name) || !bo.ContainsKey(name))
                        differing.Add(path);
                    else
                        Walk(ao[name], bo[name], path);
                }
                return;
            }
            if (a is JsonArray aa && b is JsonArray ba)
            {
                if (aa.Count != ba.Count)
                {
                    differing.Add(key);
                    return;
                }
                for (int i = 0; i < aa.Count; i++)
                    Walk(aa[i], ba[i], key + "[]");
                return;
            }
            if (ObserverJson.IsNumberExact(a, out _, out double fa) &&
                ObserverJson.IsNumberExact(b, out _, out double fb))
            {
                ObserverJson.Require(double.IsFinite(fa) && double.IsFinite(fb), "Nonfinite observer value");
                bool aInt = ObserverJson.IsExactInt(a, out long la);
                bool bInt = ObserverJson.IsExactInt(b, out long lb);
                if (aInt && bInt ? la == lb : fa == fb) return;
                if (Singles.Contains(key) && BitConverter.SingleToInt32Bits((float)fa) == BitConverter.SingleToInt32Bits((float)fb))
                    spelling++;
                else
                    differing.Add(key);
                return;
            }
            string sa = a?.ToJsonString() ?? "null";
            string sb = b?.ToJsonString() ?? "null";
            if (sa != sb)
                differing.Add(key);
        }

        Walk(left, right, string.Empty);
        return (spelling, differing.ToList());
    }

    internal static (int Count, List<string> Warnings) AuditB1BuyAllTradeRecords(IEnumerable<JsonNode?> records)
    {
        var warnings = new List<string>();
        int count = 0;

        void Scan(JsonNode? node, string turn, string seat, string path)
        {
            if (node is JsonObject obj)
            {
                string curTurn = ReadScalarLabel(obj, "Turn", "turn") ?? turn;
                string curSeat = ReadScalarLabel(obj, "Seat", "seat", "EmpireIndex") ?? seat;
                bool matchedHere = false;
                foreach (string k in OrderTypeKeys)
                {
                    if (obj.TryGetPropertyValue(k, out JsonNode? v) && ObserverJson.IsStr(v, out string s) &&
                        s.Trim() == B1BuyAllOrder && !matchedHere)
                    {
                        matchedHere = true;
                        count++;
                        warnings.Add($"B1 audit warning: {B1BuyAllOrder} at {(path.Length == 0 ? "root" : path)} (turn={curTurn}, seat={curSeat}) — verify seller/liege balances and never map DiplomaticParameter == 65 to a resource enum.");
                    }
                }
                foreach (var kv in obj)
                {
                    if (SensitiveAuditKeys.Contains(kv.Key) || Array.IndexOf(OrderTypeKeys, kv.Key) >= 0)
                        continue;
                    if (kv.Value is JsonObject || kv.Value is JsonArray)
                    {
                        string next = path.Length == 0 ? kv.Key : path + "." + kv.Key;
                        Scan(kv.Value, curTurn, curSeat, next);
                    }
                }
            }
            else if (node is JsonArray arr)
            {
                for (int i = 0; i < arr.Count; i++)
                    Scan(arr[i], turn, seat, $"{path}[{i}]");
            }
        }

        int idx = 0;
        foreach (JsonNode? rec in records)
        {
            Scan(rec, "None", "None", $"records[{idx}]");
            idx++;
        }
        return (count, warnings);
    }

    internal static bool VerifyNativeScoreboardOrder(JsonArray standings)
    {
        ObserverJson.Require(standings.Count > 0, "standings must be a non-empty array");
        var observed = new List<(long Seat, long TruncFame)>(standings.Count);
        var seenSeats = new HashSet<long>();
        foreach (JsonNode? item in standings)
        {
            ObserverJson.Require(item is JsonObject, "each standing must be an object");
            var row = (JsonObject)item!;
            bool hasShort = row.ContainsKey("seat") && row.ContainsKey("fame") && !row.ContainsKey("EmpireIndex") && !row.ContainsKey("FinalFame");
            bool hasLong = row.ContainsKey("EmpireIndex") && row.ContainsKey("FinalFame") && !row.ContainsKey("seat") && !row.ContainsKey("fame");
            ObserverJson.Require(hasShort != hasLong, "standing must contain ('seat','fame') or ('EmpireIndex','FinalFame')");
            JsonNode? seatNode = hasShort ? row["seat"] : row["EmpireIndex"];
            JsonNode? fameNode = hasShort ? row["fame"] : row["FinalFame"];
            ObserverJson.Require(ObserverJson.IsExactInt(seatNode, out long seat) && seat >= 0 && seenSeats.Add(seat),
                "invalid or duplicate standing seat");
            long truncFame = ParseTruncatedFame(fameNode);
            observed.Add((seat, truncFame));
        }
        var expected = observed.OrderByDescending(p => p.TruncFame).ThenByDescending(p => p.Seat).ToList();
        return observed.SequenceEqual(expected);
    }

    private static readonly Regex FameDecimalRegex = new(
        @"\A[+-]?\d(?:_?\d)*(?:\.\d(?:_?\d)*)?(?:[eE][+-]?\d(?:_?\d)*)?\z",
        RegexOptions.Compiled);

    private static long ParseTruncatedFame(JsonNode? node)
    {
        if (ObserverJson.IsNumberExact(node, out decimal? d, out double dbl))
        {
            ObserverJson.Require(double.IsFinite(dbl) && d.HasValue, "invalid or out-of-range fame value");
            decimal trunc = decimal.Truncate(d!.Value);
            ObserverJson.Require(trunc >= long.MinValue && trunc <= long.MaxValue, "fame value out of Int64 range");
            return (long)trunc;
        }
        if (ObserverJson.IsStr(node, out string s))
        {
            string trimmed = s.Trim();
            if (FameDecimalRegex.IsMatch(trimmed) &&
                decimal.TryParse(trimmed.Replace("_", string.Empty, StringComparison.Ordinal),
                    NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                    CultureInfo.InvariantCulture, out decimal sd))
            {
                decimal trunc = decimal.Truncate(sd);
                ObserverJson.Require(trunc >= long.MinValue && trunc <= long.MaxValue, "fame value out of Int64 range");
                return (long)trunc;
            }
        }
        throw new InvalidDataException("invalid or non-finite fame value");
    }

    internal static string ClassifyBattlePolicyStratum(JsonObject? manifest, IEnumerable<JsonNode?>? actionRows = null, IEnumerable<JsonNode?>? battleViewerTurns = null)
    {
        if (manifest == null) return "Unknown";
        JsonObject? cfg = manifest.TryGetPropertyValue("RedactedConfig", out JsonNode? cfgNode) ? cfgNode as JsonObject : null;
        if (cfg == null || !cfg.TryGetPropertyValue("RequireManualBattles", out JsonNode? manNode) ||
            manNode is not JsonValue mv || !mv.TryGetValue<bool>(out bool requireManual))
            return "Unknown";
        if (!requireManual) return "MixedAutoOrInstant";
        if (actionRows != null)
        {
            foreach (JsonNode? row in actionRows)
            {
                if (row is not JsonObject obj) continue;
                foreach (string k in OrderTypeKeys)
                {
                    if (obj.TryGetPropertyValue(k, out JsonNode? ov) && ObserverJson.IsStr(ov, out string ot))
                    {
                        string low = ot.Trim().ToLowerInvariant();
                        if (low == "ordertoggleautoresolvebattle" || low == "orderbattleinstantresolve" ||
                            low == "orderresolvebattleinstant" || low.Contains("autoresolve", StringComparison.Ordinal))
                            return "MixedAutoOrInstant";
                    }
                }
            }
        }
        if (battleViewerTurns != null)
        {
            foreach (JsonNode? bt in battleViewerTurns)
            {
                if (bt is not JsonObject obj) return "Unknown";
                if (obj.TryGetPropertyValue("ForceAIControl", out JsonNode? fc) && fc is JsonValue fv && fv.TryGetValue<bool>(out bool forced) && forced)
                    return "MixedAutoOrInstant";
                if (!obj.TryGetPropertyValue("RequireManualBattles", out JsonNode? bm) || bm is not JsonValue bmv || !bmv.TryGetValue<bool>(out bool bMan))
                    return "Unknown";
                if (!bMan) return "MixedAutoOrInstant";
            }
        }
        return "ManualAll";
    }

    private static string? ReadScalarLabel(JsonObject obj, params string[] keys)
    {
        foreach (string key in keys)
        {
            if (obj.TryGetPropertyValue(key, out JsonNode? n) && n != null)
            {
                if (ObserverJson.IsExactInt(n, out long iv)) return iv.ToString(CultureInfo.InvariantCulture);
                if (ObserverJson.IsStr(n, out string sv)) return sv;
            }
        }
        return null;
    }
}
