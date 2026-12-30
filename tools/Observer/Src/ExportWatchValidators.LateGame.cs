using System.Globalization;
using System.Text.Json.Nodes;

namespace HumankindArena.Observer;

internal static partial class ExportWatchValidators
{
    private static readonly HashSet<string> LateGameKeys = new(StringComparer.Ordinal)
    {
        "nuclearStrikes", "congress", "stealth", "airAndMissiles"
    };

    private static readonly HashSet<string> StrikeKeys = new(StringComparer.Ordinal)
    {
        "instigator", "target", "at", "radius", "turnLaunched",
        "turnToTrigger", "canceled", "isCanceled", "turnsUntilDetonation"
    };

    private static readonly HashSet<string> CongressKeys = new(StringComparer.Ordinal)
    {
        "snapshotKnown", "civicVoteUnlocked", "anyActiveCivicVote",
        "activeCivicName", "activeCivicState", "civicBallotCount",
        "crisisVoteUnlocked", "activeCrisisCount",
        "consensusUnlocked", "consensusCount"
    };

    private static readonly HashSet<string> AirKeys = new(StringComparer.Ordinal)
    {
        "ownSquadrons", "visibleForeignSquadrons", "visibleAirports", "visibleMissileSilos"
    };

    private static readonly HashSet<string> StealthKeys = new(StringComparer.Ordinal)
    {
        "ownStealthArmies", "ownStealthDetails", "anonymousStealthSightings",
        "ownAgentHardCap", "ownAgentCount", "ownStealthDetectionBonus"
    };

    internal static void ValidateLateGame(JsonNode? lateGameNode, string scope, JsonObject frame,
        long? count = null, HashSet<long>? live = null)
    {
        if (lateGameNode is not JsonObject lateGame || !KeySetSubset(lateGame, LateGameKeys))
            throw new InvalidDataException("Invalid lateGame object or unknown fields");
        ObserverJson.Require(scope == "god" || ScopeSeatRegex.IsMatch(scope), "Invalid scope for lateGame");
        long width = RequireInt(frame, "width", "Invalid map dimensions for lateGame");
        long height = RequireInt(frame, "height", "Invalid map dimensions for lateGame");
        long frameTurn = RequireInt(frame, "turn", "Invalid turn for lateGame");
        ObserverJson.Require(width > 0 && height > 0 && width * height > 0 && width * height <= MaxMapSize && frameTurn >= 0,
            "Invalid map size or turn for lateGame");
        long size = width * height;
        long seatCount = count ?? RequireArr(frame, "seats", "Invalid seat list for lateGame").Count;
        ObserverJson.Require(seatCount > 0 && seatCount <= MaxSeatCount, "Invalid seat count for lateGame");
        if (scope != "god")
        {
            long me = long.Parse(scope.AsSpan(1), CultureInfo.InvariantCulture);
            ObserverJson.Require(me >= 0 && me < seatCount, "Scope seat out of range for lateGame");
        }

        if (lateGame.TryGetPropertyValue("nuclearStrikes", out JsonNode? stNode) && stNode != null)
            ValidateNuclearStrikes(stNode, scope, frame, size, seatCount, frameTurn, live);
        if (lateGame.TryGetPropertyValue("congress", out JsonNode? cgNode) && cgNode != null)
            ValidateCongress(cgNode);
        if (lateGame.TryGetPropertyValue("airAndMissiles", out JsonNode? airNode) && airNode != null)
            ValidateAir(airNode);
        if (lateGame.TryGetPropertyValue("stealth", out JsonNode? stlNode) && stlNode != null)
        {
            ObserverJson.Require(scope != "god", "lateGame.stealth is forbidden in god view");
            ValidateStealth(stlNode);
        }
    }

    private static void ValidateNuclearStrikes(JsonNode stNode, string scope, JsonObject frame,
        long size, long seatCount, long frameTurn, HashSet<long>? live)
    {
        if (stNode is not JsonArray strikes) throw new InvalidDataException("Invalid lateGame.nuclearStrikes");
        HashSet<long>? effectiveLive = live;
        if (scope != "god" && effectiveLive == null &&
            strikes.OfType<JsonObject>().Any(s => s.TryGetPropertyValue("at", out JsonNode? at) && at != null))
        {
            effectiveLive = new HashSet<long>();
            foreach (JsonNode? tn in RequireArr(frame, "tiles", "Invalid tiles for lateGame FoW check"))
            {
                if (tn is not JsonArray t || t.Count != 8 ||
                    !ObserverJson.IsExactInt(t[0], out long idx) || !ObserverJson.IsExactInt(t[4], out long flags))
                    throw new InvalidDataException("Invalid tile row for lateGame FoW check");
                if ((flags & 4) == 0) effectiveLive.Add(idx);
            }
        }
        foreach (JsonNode? item in strikes)
        {
            if (item is not JsonObject st || !KeySetSubset(st, StrikeKeys))
                throw new InvalidDataException("Invalid lateGame nuclear strike or unknown fields");
            ObserverJson.Require(
                OptInt(st, "instigator", 0, seatCount - 1) && OptInt(st, "target", 0, seatCount - 1) &&
                OptInt(st, "at", 0, size - 1) && OptInt(st, "radius", 0, Int32Max) &&
                OptInt(st, "turnLaunched", 0, Int32Max) && OptInt(st, "turnToTrigger", 0, Int32Max) &&
                OptInt(st, "turnsUntilDetonation", -frameTurn, Int32Max) &&
                OptBool(st, "canceled") && OptBool(st, "isCanceled"),
                "Invalid lateGame nuclear strike field value");
            if (st.ContainsKey("canceled") && st.ContainsKey("isCanceled"))
            {
                string c1 = st["canceled"]?.ToJsonString() ?? "null";
                string c2 = st["isCanceled"]?.ToJsonString() ?? "null";
                ObserverJson.Require(c1 == c2, "Conflicting lateGame nuclear strike canceled and isCanceled flags");
            }
            JsonNode? turnsUntil = st.ContainsKey("turnsUntilDetonation") ? st["turnsUntilDetonation"] : null;
            if (st.TryGetPropertyValue("turnToTrigger", out JsonNode? trigNode))
            {
                if (trigNode == null)
                    ObserverJson.Require(turnsUntil == null, "lateGame turnsUntilDetonation must be null when turnToTrigger is null");
                else if (turnsUntil != null)
                    ObserverJson.Require(ReadLong(turnsUntil) == ReadLong(trigNode) - frameTurn,
                        "lateGame turnsUntilDetonation does not match turnToTrigger - turn");
            }
            if (scope != "god" && st.TryGetPropertyValue("at", out JsonNode? atNode) && atNode != null)
                ObserverJson.Require(effectiveLive != null && effectiveLive.Contains(ReadLong(atNode)),
                    "Fogged nuclear strike target tile in non-god view");
        }
    }

    private static void ValidateCongress(JsonNode cgNode)
    {
        if (cgNode is not JsonObject cg || !KeySetSubset(cg, CongressKeys))
            throw new InvalidDataException("Invalid lateGame.congress object or unknown fields");
        ObserverJson.Require(
            OptBool(cg, "snapshotKnown") && OptBool(cg, "civicVoteUnlocked") && OptBool(cg, "anyActiveCivicVote") &&
            OptStr(cg, "activeCivicName") && OptStr(cg, "activeCivicState") && OptInt(cg, "civicBallotCount", 0, Int32Max) &&
            OptBool(cg, "crisisVoteUnlocked") && OptInt(cg, "activeCrisisCount", 0, Int32Max) &&
            OptBool(cg, "consensusUnlocked") && OptInt(cg, "consensusCount", 0, Int32Max),
            "Invalid lateGame.congress field value");
    }

    private static void ValidateAir(JsonNode airNode)
    {
        if (airNode is not JsonObject air || !KeySetSubset(air, AirKeys))
            throw new InvalidDataException("Invalid lateGame.airAndMissiles object or unknown fields");
        ObserverJson.Require(
            OptInt(air, "ownSquadrons", 0, Int32Max) && OptInt(air, "visibleForeignSquadrons", 0, Int32Max) &&
            OptInt(air, "visibleAirports", 0, Int32Max) && OptInt(air, "visibleMissileSilos", 0, Int32Max),
            "Invalid lateGame.airAndMissiles field value");
    }

    private static void ValidateStealth(JsonNode stlNode)
    {
        if (stlNode is not JsonObject stl || !KeySetSubset(stl, StealthKeys))
            throw new InvalidDataException("Invalid lateGame.stealth object or unknown fields");
        ObserverJson.Require(
            OptInt(stl, "ownStealthArmies", 0, Int32Max) && OptInt(stl, "ownStealthDetails", 0, Int32Max) &&
            OptInt(stl, "anonymousStealthSightings", 0, Int32Max) &&
            OptNum(stl, "ownAgentHardCap") && OptNum(stl, "ownAgentCount") && OptNum(stl, "ownStealthDetectionBonus"),
            "Invalid lateGame.stealth field value");
    }

    private static bool OptInt(JsonObject o, string key, long lo, long hi)
    {
        if (!o.TryGetPropertyValue(key, out JsonNode? v) || v == null) return true;
        return ObserverJson.IsExactInt(v, out long n) && n >= lo && n <= hi;
    }

    private static bool OptBool(JsonObject o, string key) =>
        !o.TryGetPropertyValue(key, out JsonNode? v) || v == null || ObserverJson.IsBool(v, out _);

    private static bool OptNum(JsonObject o, string key) =>
        !o.TryGetPropertyValue(key, out JsonNode? v) || v == null ||
        (ObserverJson.IsNumber(v, out _, out double d) && double.IsFinite(d));

    private static bool OptStr(JsonObject o, string key, int maxLen = 128)
    {
        if (!o.TryGetPropertyValue(key, out JsonNode? v) || v == null) return true;
        if (!ObserverJson.IsStr(v, out string s) || s.Length > maxLen) return false;
        foreach (char c in s)
            if (c < 32 || c == 127) return false;
        return true;
    }
}
