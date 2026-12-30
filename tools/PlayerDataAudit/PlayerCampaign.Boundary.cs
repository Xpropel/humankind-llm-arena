using System.Text.Json;
using HumankindArena.Audit;
using System.Text.Json.Nodes;

internal sealed partial class PlayerCampaign
{
    private (int Frame,string[] Hashes) Boundary(bool opening,int expectedFrame)
    {
        int turn=opening?start:stop;
        var note=Read(FormattableString.Invariant($"scenario/turns/turn_{turn:D4}/observation.json"));
        Identity(note,turn);
        Build(note.GetProperty("Build"));
        int frame=Number(note,"SandboxFrame");
        string fingerprint=Text(reference,"Fingerprint");
        var hashes=note.GetProperty("ArchiveSeatSha256").EnumerateArray().Select(x=>x.GetString()!).ToArray();
        Need(Text(note,"Mode")== (opening?"PlayerOpening":"PlayerResult") &&
             Text(note,"PreparationId")==preparation &&
             Number(note,"StartTurn")==start && Number(note,"StopTurn")==stop &&
             Text(note,"CurrentSandboxState")=="SandboxState_TurnMain" && Flag(note,"AllSeatsHeld") &&
             Number(note,"FingerprintVersion")==signature && Text(note,"OpeningDigest")==fingerprint &&
             Digest(Text(note,"ObservedDigest")) && frame>=0 &&
             (opening ? frame==expectedFrame && Text(note,"ObservedDigest")==fingerprint : frame>=expectedFrame) &&
             hashes.Length==size && hashes.All(x=>x!=null && Digest(x)) && hashes.Distinct().Count()==size,
             "Invalid held boundary or mismatched opening identity.");
        return (frame,hashes);
    }

    private int Finish(int observed,int followingFrame,TerminalPublicationClock? publication)
    {
        int groups=Directory.EnumerateDirectories(PathFor("scenario/turns",true)).Count();
        var outcome=manifest.GetProperty("GameResult");
        if (!terminal)
        {
            // Do not count the held, all-seat closing group as another played
            // turn or infer a winner from current fame or a trial turn limit.
            Need(observed==stop && last==stop-1 && groups==2 &&
                 outcome.ValueKind==JsonValueKind.Null && manifest.GetProperty("FinalStandings").GetArrayLength()==0 &&
                 !Path.Exists(Path.Combine(root,"game_result.json")) && !Path.Exists(Path.Combine(root,"native_scoreboard.json")),
                 "A short test requires a held closing record and no result data.");
            return Boundary(false,followingFrame).Frame;
        }
        Need(groups==1 && (observed==last+1 || observed==last),"Unexpected boundary for a finished game.");
        var original=Read("native_scoreboard.json");
        var official=Read("game_result.json");
        Identity(original,observed);
        int time=Number(original,"SandboxFrame");
        var board=original.GetProperty("FinalScoreboard");
        var order=board.GetProperty("RankedEmpireIndexes").EnumerateArray().Select(x=>x.GetInt32()).ToArray();
        var scores=board.GetProperty("FinalFamePerEmpireIndex").EnumerateArray().Select(x=>x.GetDecimal()).ToArray();
        var ranks=official.GetProperty("Standings").EnumerateArray().ToArray();
        var final=manifest.GetProperty("FinalStandings").EnumerateArray().ToArray();
        Need(Text(original,"Mode")=="NativeScoreboard" && Text(original,"RunId")==runId &&
             Text(original,"EndGameStatus")=="EndGame" && Text(board,"EndGameStatus")=="EndGame" &&
             time>=followingFrame && Number(official,"SandboxFrame")==time && Number(official,"Turn")==observed &&
             Text(official,"GameId")==game && Text(official,"LoadId")==load &&
             JsonNode.DeepEquals(JsonNode.Parse(official.GetRawText()),JsonNode.Parse(outcome.GetRawText())) &&
             official.GetProperty("DefinitionName").GetString()==board.GetProperty("DefinitionName").GetString() &&
             official.GetProperty("TriggeredConditionType").GetString()==board.GetProperty("TriggeredConditionType").GetString() &&
             order.Order().SequenceEqual(Enumerable.Range(0,size)) && scores.Length==size && ranks.Length==size &&
             final.Length==size && Number(official,"FirstPlaceEmpireIndex")==order[0],
             "Missing or inconsistent official native result.");
        // Older standalone results may predate signal capture. The live terminal
        // publication writes its frame to Following and must include the signal.
        bool synchronized=publication!=null && time==followingFrame;
        if (synchronized)
            Need(Text(original,"CurrentSandboxState")=="SandboxState_GameOver",
                "The published scoreboard is not bound to GameOver.");
        if (original.TryGetProperty("InitialEndSignal", out var ies))
        {
            Need(ies.ValueKind==JsonValueKind.Object, "InitialEndSignal must be an object.");
            int it=Number(ies,"Turn");
            int isf=Number(ies,"SandboxFrame");
            Need(it>=start && it<=observed && isf>=0 && (it!=observed || isf<=time),
                 "InitialEndSignal Turn/SandboxFrame contradicts final board.");
            if (publication!=null && isf<followingFrame)
            {
                Need(synchronized && publication.Matches(JsonObject.Create(original)!,JsonObject.Create(official)!),
                     "The earlier end signal does not match the played window and final standings.");
            }
            else
            {
                if (synchronized)
                    Need(it==observed && ies.TryGetProperty("EndGameStatus",out _) &&
                         ies.TryGetProperty("CurrentSandboxState",out _), "Incomplete terminal witness.");
                if (ies.TryGetProperty("EndGameStatus", out var iesSt))
                    Need(iesSt.ValueKind==JsonValueKind.String && iesSt.GetString()=="EndGame", "InitialEndSignal.EndGameStatus must be EndGame.");
                if (ies.TryGetProperty("CurrentSandboxState", out var iesSb))
                    Need(iesSb.ValueKind==JsonValueKind.String && iesSb.GetString()=="SandboxState_GameOver", "InitialEndSignal.CurrentSandboxState must be SandboxState_GameOver.");
            }
        }
        else Need(!synchronized, "Missing first signal at terminal publication.");
        Need(!string.IsNullOrWhiteSpace(official.GetProperty("DefinitionName").GetString()) &&
             !string.IsNullOrWhiteSpace(official.GetProperty("TriggeredConditionType").GetString()),
             "Missing DefinitionName or TriggeredConditionType.");
        var expectedTieOrder=order.OrderByDescending(s=>decimal.Truncate(scores[s])).ThenByDescending(s=>s).ToArray();
        Need(order.SequenceEqual(expectedTieOrder), "Scoreboard violates FameScoreEmpireSorter tie-break rule.");
        if (original.TryGetProperty("NativeTieBreakRuleMatched", out var wit))
            Need(wit.ValueKind==JsonValueKind.True, "NativeTieBreakRuleMatched must be true.");
        for(int i=0;i<size;i++)
        {
            int seat=order[i];
            Need(Number(ranks[i],"Rank")==i+1 && Number(ranks[i],"EmpireIndex")==seat &&
                 ranks[i].GetProperty("FinalFame").GetDecimal()==scores[seat] &&
                 Number(final[i],"FameRank")==i+1 && Number(final[i],"EmpireIndex")==seat &&
                 final[i].GetProperty("FameExact").GetDecimal()==scores[seat],
                 "Rank order or exact score disagrees with the original scoreboard.");
        }
        return time;
    }
}
