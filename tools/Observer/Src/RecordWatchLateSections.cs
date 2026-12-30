using System.Text.Json.Nodes;

namespace HumankindArena.Observer;

/// <summary>
/// Late-game projection helpers for RecordWatchHuman (InternationalCongress,
/// ActiveNuclearStrikes FoW filtering, and anonymous StealthSummary counts).
/// </summary>
internal static class RecordWatchLateSections
{
    internal static void AttachCongress(JsonObject dip, JsonObject dOut, long n, HashSet<long> peers)
    {
        JsonObject? cong = ObserverJson.GetObj(dip, "InternationalCongress");
        if (cong == null) return;
        JsonObject cOut = RecordWatchCore.Pick(cong,
            "SnapshotKnown IsCivicVoteUnlocked AnyActiveCivicVote NumberOfProposableCivics " +
            "IsCrisisVoteUnlocked ActiveCrisisVotesCount IsIdeologicalConsensusUnlocked");
        if (ObserverJson.GetObj(cong, "ActiveCivicVote") is JsonObject civic)
        {
            JsonObject cv = RecordWatchCore.Pick(civic, "CivicName State TurnBegin TurnEnd MyBallotKnown MyChoiceIndex TotalSwayEquilibriumExact");
            if (ObserverJson.GetArr(civic, "ChoiceTallies") != null)
                cv["ChoiceTallies"] = RecordWatchCore.Strip(civic, "ChoiceTallies", "ChoiceIndex TotalSwayExact VoterCount");
            cOut["ActiveCivicVote"] = cv;
        }
        if (ObserverJson.GetArr(cong, "ActiveCrisisVotes") != null)
        {
            var parties = new HashSet<long>(peers) { n };
            var crises = new JsonArray();
            foreach (JsonObject cr in RecordWatchCore.Rows(cong, "ActiveCrisisVotes").OfType<JsonObject>())
            {
                JsonObject item = RecordWatchCore.Pick(cr, "State TurnBegin TurnEnd IsWaitingForResult TotalSwayEquilibriumExact");
                foreach (string pk in new[] { "DeclaratorEmpireIndex", "TargetedEmpireIndex", "WinnerEmpireIndex", "LoserEmpireIndex" })
                {
                    if (ObserverJson.IsExactInt(cr[pk], out long val) && parties.Contains(val)) item[pk] = val;
                }
                if (ObserverJson.GetArr(cr, "SideTallies") != null)
                    item["SideTallies"] = RecordWatchCore.Strip(cr, "SideTallies", "ChoiceIndex TotalSwayExact VoterCount");
                crises.Add(item);
            }
            cOut["ActiveCrisisVotes"] = crises;
        }
        if (ObserverJson.GetArr(cong, "IdeologicalConsensuses") != null)
            cOut["IdeologicalConsensuses"] = RecordWatchCore.Strip(cong, "IdeologicalConsensuses", "ActiveGlobalConsensusExact ActiveSectionIndex UnlockTurn");
        dOut["InternationalCongress"] = cOut;
    }

    internal static void AttachNuclearAndStealth(JsonObject row, JsonObject army, JsonObject mil, long n, HashSet<long> peers, HashSet<long> liveTiles)
    {
        if (ObserverJson.GetArr(army, "ActiveNuclearStrikes") != null)
        {
            var parties = new HashSet<long>(peers) { n };
            var strikes = new JsonArray();
            foreach (JsonObject st in RecordWatchCore.Rows(army, "ActiveNuclearStrikes").OfType<JsonObject>())
            {
                bool hasInst = ObserverJson.IsExactInt(st["InstigatorEmpireIndex"], out long inst);
                bool hasTgt = ObserverJson.IsExactInt(st["TargetEmpireIndex"], out long tgt);
                bool hasTile = ObserverJson.IsExactInt(st["TargetTileIndex"], out long tIdx);
                bool isOwn = hasInst && inst == n;
                bool isTgt = hasTgt && tgt == n;
                bool isVis = hasTile && liveTiles.Contains(tIdx);
                if (!isOwn && !isTgt && !isVis) continue;
                JsonObject sOut = RecordWatchCore.Pick(st, "TargetTileIndex TargetColumn TargetRow Radius TurnLaunched TurnToTrigger IsFirst IsFirstCapital IsCanceled");
                if (hasInst && parties.Contains(inst)) sOut["InstigatorEmpireIndex"] = inst;
                if (hasTgt && parties.Contains(tgt)) sOut["TargetEmpireIndex"] = tgt;
                if (isOwn && st.ContainsKey("OwnLauncherUnitGuid"))
                    RecordWatchCore.MergeInto(sOut, RecordWatchCore.Pick(st, "OwnLauncherUnitGuid"));
                strikes.Add(sOut);
            }
            mil["ActiveNuclearStrikes"] = strikes;
        }

        JsonObject? late = ObserverJson.GetObj(row, "LateWarTelemetry");
        JsonObject? prior = ObserverJson.GetObj(army, "StealthSummary");
        JsonObject stealth = new();
        const string capFields = "AgentHardCap AgentCountingTowardHardCap OverallQueuedAgent StealthDetectionGlobalBonusExact";
        if (late != null)
        {
            if (ObserverJson.GetArr(army, "OwnArmies") != null)
                stealth["OwnStealthArmyCount"] = RecordWatchCore.Rows(army, "OwnArmies").OfType<JsonObject>().LongCount(a => ObserverJson.GetBoolOrFalse(a, "IsInvisible"));
            if (ObserverJson.GetArr(late, "OwnArmyStealthDetails") is JsonArray det) stealth["OwnStealthDetailCount"] = det.Count;
            if (ObserverJson.GetArr(late, "OwnStealthIntelSightings") is JsonArray sight) stealth["StealthIntelSightingCount"] = sight.Count;
            if (ObserverJson.GetObj(late, "OwnAgentCap") is JsonObject cap) stealth["OwnAgentCap"] = RecordWatchCore.Pick(cap, capFields);
        }
        else if (prior != null)
        {
            stealth = RecordWatchCore.Pick(prior, "OwnStealthArmyCount OwnStealthDetailCount StealthIntelSightingCount");
            if (ObserverJson.GetObj(prior, "OwnAgentCap") is JsonObject cap) stealth["OwnAgentCap"] = RecordWatchCore.Pick(cap, capFields);
        }
        else if (ObserverJson.GetArr(army, "OwnArmies") != null)
        {
            long invis = RecordWatchCore.Rows(army, "OwnArmies").OfType<JsonObject>().LongCount(a => ObserverJson.GetBoolOrFalse(a, "IsInvisible"));
            if (invis > 0) stealth["OwnStealthArmyCount"] = invis;
        }
        if (stealth.Count > 0) mil["StealthSummary"] = stealth;
    }
}
