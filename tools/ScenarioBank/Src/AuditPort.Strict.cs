using System;
using HumankindArena.Audit;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

public static partial class AuditPort
{
    private static readonly HashSet<string> BattlePhaseOrders = new(StringComparer.Ordinal)
    {
        "OrderBattleEndDeployment", "OrderBattleEndRound", "OrderBattleEndUnitRound",
        "OrderBattleUnitConfirmDeployment", "OrderBattleMove", "OrderBattleAttack",
        "OrderBattleChangeReserveUnitOrder", "OrderBattleRetreat", "OrderBattleConfirmation",
        "OrderBattleResultAcknowledge", "OrderBattleSurrender"
    };

    /// <summary>
    /// E03: type-strict EngineFailureFlags check on Applied and successful ready rows.
    /// Permits absent/null, empty string, "None", or empty array []; rejects non-empty
    /// arrays, objects, numbers, bools, and non-"None" strings.
    /// </summary>
    internal static bool IsEngineFailureFlagsCleanForSuccess(JsonObject row)
    {
        if (!row.TryGetPropertyValue("EngineFailureFlags", out JsonNode? ff) || ff == null)
            return true;
        if (ff is JsonValue jv)
        {
            if (jv.TryGetValue(out string? s))
                return string.IsNullOrEmpty(s) || s == "None";
            return false;
        }
        if (ff is JsonArray arr)
            return arr.Count == 0;
        return false;
    }

    /// <summary>
    /// E03: cross-checks numeric response enum fields (Valid==1, Invalid==2) against string labels.
    /// </summary>
    internal static bool IsResponseValueConsistent(JsonObject row, string strKey, string valKey)
    {
        if (!row.TryGetPropertyValue(valKey, out JsonNode? vn) || vn == null)
            return true;
        if (!ScenarioJson.IsExactInt(vn, out long code))
            return false;
        string label = ScenarioJson.GetStrOrNull(row, strKey) ?? string.Empty;
        if (label == "Valid") return code == 1;
        if (label == "Invalid") return code == 2;
        return true;
    }

    /// <summary>
    /// E03: rejects battle-phase orders submitted under move_army.
    /// </summary>
    internal static bool IsOrderActionTypeCompatible(JsonObject row)
    {
        string ot = ScenarioJson.GetStrOrNull(row, "OrderType") ?? string.Empty;
        string at = ScenarioJson.GetStrOrNull(row, "ActionType") ?? string.Empty;
        if (BattlePhaseOrders.Contains(ot) && at == "move_army")
            return false;
        return true;
    }

    /// <summary>
    /// E09: under strict v14 full-admission schema, requires manifest.Build.Game,
    /// scenario_reference.Build.Game, matching sibling Build keys (e.g. Client),
    /// and InitialEndSignal.{EndGameStatus,CurrentSandboxState}.
    /// </summary>
    private static bool VerifyStrictBuildAndSignal(JsonObject manifest, JsonObject? refDoc, JsonObject witness, long fpv,
        TerminalPublicationClock? clock, JsonObject? official, out bool split)
    {
        split = false;
        if (fpv < 14) return true;
        JsonObject? mBuild = ScenarioJson.GetObj(manifest, "Build");
        JsonObject? mGame = mBuild != null ? ScenarioJson.GetObj(mBuild, "Game") : null;
        if (mBuild != null && mGame == null) return false;
        if (refDoc != null)
        {
            JsonObject? rBuild = ScenarioJson.GetObj(refDoc, "Build");
            JsonObject? rGame = rBuild != null ? ScenarioJson.GetObj(rBuild, "Game") : null;
            if (rBuild == null || rGame == null) return false;
            if (mBuild != null)
            {
                if (mGame == null || !ScenarioJson.SameJson(mGame, rGame)) return false;
                var siblings = new HashSet<string>(StringComparer.Ordinal);
                foreach (var kv in mBuild) if (kv.Key != "Game") siblings.Add(kv.Key);
                foreach (var kv in rBuild) if (kv.Key != "Game") siblings.Add(kv.Key);
                foreach (string key in siblings)
                {
                    if (!mBuild.ContainsKey(key) || !rBuild.ContainsKey(key) ||
                        !ScenarioJson.SameJson(mBuild[key], rBuild[key]))
                        return false;
                }
            }
            if (witness.TryGetPropertyValue("Modules", out JsonNode? wMod) && !ScenarioJson.SameJson(wMod, rGame))
                return false;
        }
        if (witness.TryGetPropertyValue("InitialEndSignal", out JsonNode? iesNode) && iesNode is JsonObject ies)
        {
            // Only the paired metric and result readers may authorize a delayed publication.
            if (clock != null && official != null && clock.Matches(witness, official))
            {
                split = true;
                return true;
            }
            if (ScenarioJson.GetStrOrNull(ies, "EndGameStatus") != "EndGame") return false;
            if (ScenarioJson.GetStrOrNull(ies, "CurrentSandboxState") != "SandboxState_GameOver") return false;
        }
        else
        {
            return false;
        }
        return true;
    }
}
