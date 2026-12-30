using System.Text.Json;
using System.Text.Json.Nodes;

internal static class JourneyEnd
{
    // A terminal native game has no player handoff. Verify its own scoreboard,
    // run identity and ordered roster before accepting any observations.
    public static bool CheckResult(string root,JsonElement run,int seats,BuildStamp? expected)
    {
        using var file=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"game_result.json")));
        var record=file.RootElement;
        if(expected==null || BuildStamp.Read(record)!=expected || seats<2 || seats>10 ||
            record.GetProperty("Schema").GetInt32()!=1 || record.GetProperty("Mode").GetString()!="NativeGameEnd" ||
            record.GetProperty("PluginVersion").GetString()!=ArenaRelease.Current ||
            record.GetProperty("ModelCalls").GetInt32()!=0 ||
            record.GetProperty("NumberOfMajorEmpires").GetInt32()!=seats ||
            record.GetProperty("EndGameStatus").GetString()!="EndGame" ||
            record.GetProperty("PreparationId").GetString()!=run.GetProperty("PreparationId").GetString())
            return false;
        if (run.TryGetProperty("StartSha256",out var hash) &&
            hash.GetString()!=record.GetProperty("StartSha256").GetString())return false;
        var board=record.GetProperty("FinalScoreboard");
        var result=record.GetProperty("GameResult");
        if (!JsonNode.DeepEquals(JsonNode.Parse(result.GetRawText()),JsonNode.Parse(run.GetProperty("GameResult").GetRawText())) ||
            board.GetProperty("EndGameStatus").GetString()!="EndGame" ||
            result.GetProperty("GameId").GetString()!=run.GetProperty("GameId").GetString() ||
            result.GetProperty("LoadId").GetString()!=run.GetProperty("LoadId").GetString() ||
            result.GetProperty("Turn").GetInt32()!=run.GetProperty("LastTurn").GetInt32() ||
            result.GetProperty("DefinitionName").GetString()!=board.GetProperty("DefinitionName").GetString() ||
            result.GetProperty("TriggeredConditionType").GetString()!=board.GetProperty("TriggeredConditionType").GetString() ||
            run.GetProperty("Frames").EnumerateObject().Any(p=>p.Value.GetInt32()>result.GetProperty("SandboxFrame").GetInt32()))
            return false;
        int[] ids=board.GetProperty("RankedEmpireIndexes").EnumerateArray().Select(x=>x.GetInt32()).ToArray();
        decimal[] points=board.GetProperty("FinalFamePerEmpireIndex").EnumerateArray().Select(x=>x.GetDecimal()).ToArray();
        var ranks=result.GetProperty("Standings").EnumerateArray().ToArray();
        return ids.Order().SequenceEqual(Enumerable.Range(0,seats)) && ranks.Length==seats && points.Length==seats &&
            result.GetProperty("FirstPlaceEmpireIndex").GetInt32()==ids[0] &&
            ranks.Select((row,i)=>row.GetProperty("Rank").GetInt32()==i+1 &&
                row.GetProperty("EmpireIndex").GetInt32()==ids[i] &&
                row.GetProperty("FinalFame").GetDecimal()==points[ids[i]]).All(x=>x);
    }
}
