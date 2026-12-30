using HumankindArena.Contracts;
using System.Text.Json;

namespace HumankindArena.Orchestrator;

internal sealed partial class NativeJourney
{
    internal static bool CanObserveFinish(ScenarioPlan plan) =>
        plan.TargetTurn>Math.Max(1,plan.SourceTurn) && plan.Players==null &&
        (plan.NewGame?.EnableAllAi==true || plan.SourceFile!=null && plan.SourceSha256!=null) &&
        plan.CheckpointTitle==null && plan.ExpectedFingerprint==null && plan.Require.Count==0 &&
        plan.AtHandoff.Count==0 && plan.BeforeHandoff.Count==0 && plan.Stocks.Count==0;

    internal async Task PublishNativeEndAsync(GameOverviewDto current,BridgeApiClient bridge,string report,CancellationToken ct)
    {
        // Only a genuine engine terminal phase can finish a native recording early.
        // No LLM, order, restore or seat swap is available on this path.
        var signal=current;
        for (int sample=0;sample<12;sample++)
        {
            if (current.GameId!=game || current.LoadId!=load || current.Session?.PreparationId!=preparation ||
                current.Spectator?.AllAiAutoPlay!=true || current.NumberOfMajorEmpires!=indices.Length ||
                current.Turn!=signal.Turn || current.Turn<last || current.Turn>goal ||
                current.SandboxFrame<lastFrame || frames.Count==0 || recordingBuild==null ||
                !TrialBuild.SameGame(recordingBuild.Game,current.Modules) ||
                current.PluginVersion!=ArenaRelease.Current ||
                current.EndGameStatus!="EndGame" && current.CurrentSandboxState!="SandboxState_GameOver")
                throw new InvalidDataException("Terminal observation outside the native recording.");
            var outcome=NativeMatchOutcome.Read(current);
            if (outcome!=null)
            {
                var data=JsonSerializer.SerializeToUtf8Bytes(new
                {
                    Schema=1,Mode="NativeGameEnd",PreparationId=preparation,ModelCalls=0,StartSha256=startHash,
                    current.Modules,Build=recordingBuild,current.PluginVersion,current.NumberOfMajorEmpires,
                    current.EndGameStatus,current.CurrentSandboxState,current.FinalScoreboard,GameResult=outcome
                },ScenarioPlan.Options);
                using(var raw=new FileStream(Path.Combine(root,"game_result.json"),FileMode.CreateNew))raw.Write(data);
                using(var file=new FileStream(report,FileMode.CreateNew))file.Write(data);
                last=outcome.Turn;
                Finish(false,outcome);
                return;
            }
            await Task.Delay(350,ct);
            current=await bridge.GetOverviewAsync(true,ct);
        }
        throw new InvalidDataException("Terminal phase observed without a complete published scoreboard.");
    }

    internal static bool EndWitness(string root,JsonElement run,int count,int end)
    {
        if (!run.TryGetProperty("GameResult",out var nested) || nested.ValueKind!=JsonValueKind.Object)return false;
        using var raw=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"game_result.json")));
        var o=raw.RootElement;
        if (o.GetProperty("Schema").GetInt32()!=1 || o.GetProperty("Mode").GetString()!="NativeGameEnd" ||
            o.GetProperty("PreparationId").GetString()!=run.GetProperty("PreparationId").GetString() ||
            o.GetProperty("NumberOfMajorEmpires").GetInt32()!=count || o.GetProperty("ModelCalls").GetInt32()!=0 ||
            o.GetProperty("EndGameStatus").GetString()!="EndGame" || run.GetProperty("ReachedBarrier").GetBoolean())return false;
        var board=o.GetProperty("FinalScoreboard").Deserialize<FinalScoreboardDto>();
        var result=o.GetProperty("GameResult").Deserialize<NativeMatchOutcome>();
        return board!=null && result!=null && ScoreboardScope.Complete("EndGame",board,count) &&
            result.GameId==run.GetProperty("GameId").GetString() && result.LoadId==run.GetProperty("LoadId").GetString() &&
            result.Turn==run.GetProperty("LastTurn").GetInt32() && result.Turn<=end && result.SandboxFrame>=0 &&
            result.FirstPlaceEmpireIndex==board.RankedEmpireIndexes[0] && result.Standings.Count==count &&
            result.DefinitionName==board.DefinitionName && result.TriggeredConditionType==board.TriggeredConditionType &&
            result.Standings.Select((r,i)=>r.Rank==i+1 && r.EmpireIndex==board.RankedEmpireIndexes[i] &&
                r.FinalFame==board.FinalFamePerEmpireIndex[r.EmpireIndex]).All(x=>x) &&
            JsonSerializer.Serialize(result)==JsonSerializer.Serialize(nested.Deserialize<NativeMatchOutcome>());
    }
}
