using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.Observer;

/// <summary>
/// C# port of tools/Observer/record_watch.py core projection helpers
/// (delivery accounting, scalar picking, siege/battle FoW sanitization, trade theft counts).
/// </summary>
internal static class RecordWatchCore
{
    private const long Int32Max = int.MaxValue;
    private const long NoneIndex = 0L - 1L;

    internal const string CommonKeys = "GameId LoadId CapturedAtUtc SandboxFrame Turn WorldWidth WorldHeight WorldWrap NumberOfMajorEmpires";
    internal const string IndexKeys = "TileIndex Column Row";
    internal const string HexKeys = IndexKeys + " VisibilityState TerritoryIndex TerrainType Elevation IsWater HasRiver DistrictName ResourceDepositName VisibleArmyGuid VisibleSquadronGuid";
    internal const string ZoneKeys = "TerritoryIndex OwnerEmpireIndex SettlementCenterTileIndex SettlementStatus SettlementName";
    internal const string BannerKeys = "EmpireIndex EmpireName CurrentFactionName EraIndex Fame FameExact Rank IsAlive IsSelf";
    internal const string BattleKeys = "BattleGuid BattleTileIndex BattleColumn BattleRow IsFinished AttackerEmpireIndex DefenderEmpireIndex EmpirePlayingIndex BattleState CurrentRound MaximumRoundCount";
    internal const string UnitKeys = IndexKeys + " EmpireIndex IsVisibleToViewer BattleSightOnly VisibleGroupRole IsDead IsUndeployed BattleUnitState State DefinitionName HealthRatio CombatHealthRatio";
    internal const string ProductionKeys = "QueueIndex DefinitionName LocalizedName TurnsRemainingEstimate";

    private static readonly HashSet<string> ArenaConfigKinds = new(StringComparer.Ordinal)
    {
        "Ambush", "NavalHighRange", "NavalLowRange", "Ground"
    };

    private static readonly Regex BattleTokenRegex = new(@"^[A-Za-z][A-Za-z0-9_]{0,63}\z", RegexOptions.Compiled);

    internal static JsonNode? Received(JsonObject offer)
    {
        JsonNode? valid = offer.ContainsKey("ValidAccesses") ? offer["ValidAccesses"] : null;
        JsonNode? frozen = offer.ContainsKey("FrozenAccesses") ? offer["FrozenAccesses"] : null;
        if (valid == null && frozen == null)
            return offer.TryGetPropertyValue("ReceivedCount", out JsonNode? rc) && rc != null ? rc.DeepClone() : (JsonNode?)null;
        if (valid is not JsonArray va || frozen is not JsonArray fa || va.Count + fa.Count != 1)
            return null;
        JsonNode? first = va.Count > 0 ? va[0] : fa[0];
        if (first is not JsonObject row) return null;
        if (!ObserverJson.IsExactInt(offer["PurchasedCount"], out long purchased) || purchased < 0 || purchased > Int32Max ||
            !ObserverJson.IsExactInt(offer["SharedCount"], out long shared) || shared < 0 || shared > Int32Max ||
            !ObserverJson.IsExactInt(row["Value"], out long val) || val < 0 || val > Int32Max ||
            !ObserverJson.IsExactInt(row["ShortSupply"], out long shortSup) || shortSup < 0 || shortSup > Int32Max ||
            !ObserverJson.IsExactInt(row["LeechedResources"], out long leeched) || leeched < 0 || leeched > Int32Max)
        {
            return null;
        }
        if (val != purchased || purchased == 0 || shared != 0 || shortSup + leeched > val)
            return null;
        return JsonValue.Create(fa.Count > 0 ? 0L : val - shortSup - leeched);
    }

    internal static JsonObject Pick(JsonNode? node, string names)
    {
        var result = new JsonObject();
        if (node is not JsonObject row) return result;
        foreach (string key in names.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!row.TryGetPropertyValue(key, out JsonNode? val)) continue;
            if (val == null || val is JsonValue)
                result[key] = val == null ? (JsonNode?)null : val.DeepClone();
        }
        return result;
    }

    internal static List<JsonNode?> Rows(JsonNode? node, string name) =>
        node is JsonObject obj && ObserverJson.GetArr(obj, name) is JsonArray arr
            ? arr.Select(x => x).ToList()
            : new List<JsonNode?>();

    internal static JsonArray Strip(JsonNode? node, string key, string names)
    {
        var arr = new JsonArray();
        foreach (JsonNode? item in Rows(node, key))
        {
            if (item is JsonObject obj) arr.Add(Pick(obj, names));
        }
        return arr;
    }

    internal static JsonObject Siege(JsonObject row, long viewer)
    {
        JsonObject result = Pick(row, IndexKeys + " BattleGuid");
        string? role = ObserverJson.GetStrOrNull(row, "ViewerRole");
        bool visible = ObserverJson.GetBoolOrFalse(row, "IsVisibleToViewer");
        if (role == "ThirdPartyVisible" && visible)
        {
            result = Pick(row, IndexKeys + " IsVisibleToViewer ViewerRole BesiegerEmpireIndex DefenderEmpireIndex ViewerBattleSlot BattleIndex");
            result["BattleGuid"] = 0L;
            return result;
        }
        bool isBesieger = role == "Besieger" && ObserverJson.IsExactInt(row["BesiegerEmpireIndex"], out long b) && b == viewer;
        bool isDefender = role == "Defender" && ObserverJson.IsExactInt(row["DefenderEmpireIndex"], out long d) && d == viewer;
        if (!visible || (!isBesieger && !isDefender)) return result;

        MergeInto(result, Pick(row,
            "IsVisibleToViewer ViewerRole SiegeState SiegeDataSource SiegeDataStale " +
            "BesiegerEmpireIndex DefenderEmpireIndex SettlementFortification BesiegersCombatStrength DefendersCombatStrength " +
            "SettlementFortificationExact BesiegersCombatStrengthExact DefendersCombatStrengthExact " +
            "CurrentMilitiaCount MilitiaMaximumSize MilitiaFatigueStock MilitiaFatigueMax MilitiaFatigueNet " +
            "SiegeEnginesCount SiegeWorksStock SiegeWorksMax SiegeWorksNet WaitingForBesiegerFirstAction"));
        MergeInto(result, Pick(row, isBesieger ? "CanLaunchAssault" : "CanLaunchSortie"));
        return result;
    }

    internal static JsonObject Battle(JsonObject row, long? viewer = null)
    {
        JsonObject dto = Pick(row, BattleKeys);
        JsonNode? bgNode = row.ContainsKey("BattleGuid") ? row["BattleGuid"] : null;
        bool bgIsExactZero = ObserverJson.IsExactInt(bgNode, out long bg) && bg == 0;
        bool bgIsZeroLike = bgIsExactZero ||
                            (ObserverJson.IsBool(bgNode, out bool bgb) && !bgb) ||
                            (ObserverJson.IsNumber(bgNode, out _, out double bgd) && bgd == 0d);
        bool isPublicPin = viewer.HasValue && bgIsZeroLike;
        if (isPublicPin)
        {
            bool slotOk = ObserverJson.IsExactInt(row["ViewerBattleSlot"], out long vbs) && vbs >= 0;
            bool unitsEmpty = ObserverJson.GetArr(row, "BattleUnits") is JsonArray bu && bu.Count == 0;
            bool reportNull = !row.ContainsKey("Report") || row["Report"] == null;
            bool turnNull = !row.ContainsKey("ViewerTurn") || row["ViewerTurn"] == null;
            bool notFinished = ObserverJson.IsBool(row["IsFinished"], out bool fin) && !fin;
            bool sentinelsOk =
                ObserverJson.IsExactInt(row["AttackerEmpireIndex"], out long ae) && ae == NoneIndex &&
                ObserverJson.IsExactInt(row["DefenderEmpireIndex"], out long de) && de == NoneIndex &&
                ObserverJson.IsExactInt(row["EmpirePlayingIndex"], out long ep) && ep == NoneIndex;
            if (!bgIsExactZero || !slotOk || !unitsEmpty || !reportNull || !turnNull || !notFinished || !sentinelsOk)
                return new JsonObject();
        }
        dto["BattleUnits"] = Strip(row, "BattleUnits", UnitKeys);
        JsonNode? rawMax = row.ContainsKey("MaximumRoundCount") ? row["MaximumRoundCount"] : null;
        string? rawKind = ObserverJson.GetStrOrNull(row, "BattleArenaConfigKind");
        string? rawVic = ObserverJson.GetStrOrNull(row, "VictoryType");
        if (!viewer.HasValue)
        {
            dto["MaximumRoundCount"] = ObserverJson.IsExactInt(rawMax, out long rm) && rm >= 0 ? JsonValue.Create(rm) : (JsonNode?)null;
            dto["BattleArenaConfigKind"] = rawKind != null && ArenaConfigKinds.Contains(rawKind) ? JsonValue.Create(rawKind) : (JsonNode?)null;
            dto["VictoryType"] = rawVic != null && BattleTokenRegex.IsMatch(rawVic) ? JsonValue.Create(rawVic) : (JsonNode?)null;
            return dto;
        }
        MergeInto(dto, Pick(row, "ViewerBattleSlot BattleIndex BattleType"));
        JsonObject? owner = ObserverJson.GetObj(row, "ViewerTurn");
        bool sameParticipant = owner != null &&
                               ObserverJson.IsExactInt(owner["EmpireIndex"], out long oe) && oe == viewer.Value &&
                               SameJson(owner.ContainsKey("BattleState") ? owner["BattleState"] : null,
                                        row.ContainsKey("BattleState") ? row["BattleState"] : null);
        bool isFinishedTrue = ObserverJson.IsBool(row["IsFinished"], out bool fb) && fb;
        if (sameParticipant && !isFinishedTrue && owner != null)
        {
            JsonObject temp = Pick(owner,
                "EmpireIndex BattleState ViewerRole OwnGroupRole OwnContenderVerified DeploymentReady " +
                "HasAcknowledgedPhase OwnRetreatInProgress CanRetreatNow CanSurrenderNow CanContinueSiegeNow CanAbandonSiegeNow WantsToContinueSiege");
            var caps = new JsonArray();
            foreach (JsonNode? pn in Rows(owner, "VisibleCapturePoints"))
            {
                if (pn is JsonObject po && ObserverJson.GetBoolOrFalse(po, "IsVisibleToViewer"))
                    caps.Add(Pick(po, IndexKeys + " OwnerEmpireIndex OwnerGroup IsVisibleToViewer"));
            }
            temp["VisibleCapturePoints"] = caps;
            var arena = new JsonArray();
            foreach (JsonNode? tn in Rows(owner, "VisibleArenaTiles"))
            {
                if (ObserverJson.IsExactInt(tn, out long ti) && ti >= 0) arena.Add(ti);
            }
            temp["VisibleArenaTiles"] = arena;
            var reserves = new JsonArray();
            foreach (JsonNode? qn in Rows(owner, "OwnReserves"))
            {
                if (qn is not JsonObject qo) continue;
                JsonObject resItem = Pick(qo, "EntryAvailable");
                long? obs = null;
                if (ObserverJson.GetArr(qo, "Units") is JsonArray uArr) obs = uArr.Count;
                else if (ObserverJson.IsExactInt(qo["ObservedUnits"], out long ou) && ou >= 0) obs = ou;
                resItem["ObservedUnits"] = obs.HasValue ? JsonValue.Create(obs.Value) : (JsonNode?)null;
                reserves.Add(resItem);
            }
            temp["OwnReserves"] = reserves;
            temp["VisibleFortifications"] = Strip(owner, "VisibleFortifications", "TileIndex EmpireIndex HealthRatio");
            var sight = new JsonArray();
            foreach (JsonNode? sn in Rows(owner, "BattleSightOnly"))
            {
                if (ObserverJson.IsExactInt(sn, out long si)) sight.Add(si);
            }
            temp["BattleSightOnly"] = sight;
            dto["ViewerTurn"] = temp;

            JsonObject? report = ObserverJson.GetObj(row, "Report");
            if (report != null)
            {
                JsonArray items = Strip(report, "Units", UnitKeys + " UnitGuid ArmyGuid BattleUnitGuid");
                foreach (JsonObject u in items.OfType<JsonObject>())
                {
                    foreach (string k in new[] { "UnitGuid", "ArmyGuid", "BattleUnitGuid" })
                        u[k] = IsTruthy(u.ContainsKey(k) ? u[k] : null) ? 1L : 0L;
                }
                JsonObject repOut = Pick(report, "Available SimulationBattleState");
                repOut["Units"] = items;
                dto["Report"] = repOut;
            }
        }
        if (!isPublicPin && sameParticipant)
        {
            dto["MaximumRoundCount"] = ObserverJson.IsExactInt(rawMax, out long rm) && rm >= 0 ? JsonValue.Create(rm) : (JsonNode?)null;
            dto["BattleArenaConfigKind"] = rawKind != null && ArenaConfigKinds.Contains(rawKind) ? JsonValue.Create(rawKind) : (JsonNode?)null;
            dto["VictoryType"] = rawVic != null && BattleTokenRegex.IsMatch(rawVic) ? JsonValue.Create(rawVic) : (JsonNode?)null;
        }
        else
        {
            dto["MaximumRoundCount"] = null;
            dto["BattleArenaConfigKind"] = null;
            dto["VictoryType"] = null;
        }
        return dto;
    }

    internal static long? OwnActiveTradeTheftCount(JsonObject? army, long viewer)
    {
        if (viewer < 0 || army == null) return null;
        if (ObserverJson.GetArr(army, "ActiveTradeThefts") is JsonArray thefts)
        {
            long count = 0;
            foreach (JsonNode? rn in thefts)
            {
                if (rn is not JsonObject r) continue;
                bool stealerOk = ObserverJson.IsExactInt(r["StealerEmpireIndex"], out long st) && st == viewer;
                bool tileOk = ObserverJson.IsExactInt(r["TileIndex"], out long ti) && ti >= 0;
                bool verified = ObserverJson.GetBoolOrFalse(r, "AllocationVerified");
                bool active = ObserverJson.GetBoolOrFalse(r, "IsStealing") ||
                              (ObserverJson.IsExactInt(r["SetupRemainingTurns"], out long sr) && sr > 0);
                if (stealerOk && tileOk && verified && active) count++;
            }
            return count;
        }
        if (ObserverJson.IsExactInt(army["OwnActiveTradeTheftCount"], out long prior) && prior >= 0)
            return prior;
        return null;
    }

    internal static void MergeInto(JsonObject dst, JsonObject src)
    {
        foreach (var kv in src)
            dst[kv.Key] = kv.Value == null ? (JsonNode?)null : kv.Value.DeepClone();
    }

    internal static bool SameJson(JsonNode? a, JsonNode? b)
    {
        if (a == null && b == null) return true;
        if (a == null || b == null) return false;
        if (a is JsonObject ao && b is JsonObject bo)
        {
            if (ao.Count != bo.Count) return false;
            foreach (var kv in ao)
            {
                if (!bo.TryGetPropertyValue(kv.Key, out JsonNode? bv) || !SameJson(kv.Value, bv))
                    return false;
            }
            return true;
        }
        if (a is JsonArray aa && b is JsonArray ba)
        {
            if (aa.Count != ba.Count) return false;
            for (int i = 0; i < aa.Count; i++)
            {
                if (!SameJson(aa[i], ba[i])) return false;
            }
            return true;
        }
        if (a is JsonValue && b is JsonValue)
            return a.ToJsonString(ExportWatchValidators.CompactJson) == b.ToJsonString(ExportWatchValidators.CompactJson);
        return false;
    }

    internal static bool IsTruthy(JsonNode? node)
    {
        if (node == null) return false;
        if (ObserverJson.IsBool(node, out bool b)) return b;
        if (ObserverJson.IsExactInt(node, out long l)) return l != 0;
        if (node is JsonValue jv && jv.TryGetValue<ulong>(out ulong ul)) return ul != 0UL;
        if (node is JsonValue jvu && jvu.TryGetValue<uint>(out uint ui)) return ui != 0U;
        if (ObserverJson.IsNumber(node, out _, out double dbl)) return dbl != 0d;
        if (ObserverJson.IsStr(node, out string s)) return s.Length > 0;
        if (node is JsonArray a) return a.Count > 0;
        if (node is JsonObject o) return o.Count > 0;
        return false;
    }
}
