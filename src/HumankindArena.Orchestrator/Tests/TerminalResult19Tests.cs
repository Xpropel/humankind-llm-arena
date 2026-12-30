using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void TerminalResult19Tests(Action<string,Action> Run)
    {
        TerminalFrameClockTests(Run);
        static GameOverviewDto Frame(string status="EndGame")=>new()
        {
            GameId="session",LoadId="instance",Turn=80,SandboxFrame=704,IsInGame=true,
            EndGameStatus=status,PluginVersion=ArenaRelease.Current,NumberOfMajorEmpires=3,
            MajorEmpires=[new(){EmpireIndex=0,Fame=123},new(){EmpireIndex=1,Fame=30},new(){EmpireIndex=2,Fame=30}],
            FinalScoreboard=new() { EndGameStatus="EndGame",DefinitionName="sample",
                RankedEmpireIndexes=[2,1,0], FinalFamePerEmpireIndex=[0,12.345m,12.345m] }
        };
        Run("19 terminal journey validates the same operator, load, official rank and disabled player controls",()=>
        {
            var dir=Directory.CreateTempSubdirectory("terminal-");
            try
            {
                var plan=new ScenarioPlan{SeatCount=3,TargetTurn=300,NewGame=new(){SlotCount=3,EnableAllAi=true}};
                Assert(NativeJourney.CanObserveFinish(plan),"An explicit native-only plan was rejected.");
                plan.Stocks.Add(new(){Seat=1,Money=100});
                Assert(!NativeJourney.CanObserveFinish(plan),"Operator balance change in an observation-only run.");
                plan.Stocks.Clear();plan.Players=new(){Seats=[0,1,2],Turns=1};
                Assert(!NativeJourney.CanObserveFinish(plan),"Player calls in native-finish mode.");
                var final=Frame();
                var result=NativeMatchOutcome.Read(final)!;
                var id=Guid.NewGuid().ToString("N");
                var proof=JsonSerializer.SerializeToElement(new { PreparationId=id, GameId=final.GameId,
                    final.LoadId,LastTurn=final.Turn, ReachedBarrier=false,GameResult=result });
                void Save(int modelCalls)=>File.WriteAllText(Path.Combine(dir.FullName,"game_result.json"),
                    JsonSerializer.Serialize(new { Schema=1,Mode="NativeGameEnd",PreparationId=id,ModelCalls=modelCalls,
                        final.NumberOfMajorEmpires,final.EndGameStatus,final.FinalScoreboard,GameResult=result }));
                Save(0);
                Assert(NativeJourney.EndWitness(dir.FullName,proof,3,300) &&
                    !NativeJourney.EndWitness(dir.FullName,proof,3,79),"Turn bounds.");
                Save(1);
                Assert(!NativeJourney.EndWitness(dir.FullName,proof,3,300),"Mixed player controls.");
                final.FinalScoreboard.RankedEmpireIndexes=[1,2,0];
                Save(0);
                Assert(!NativeJourney.EndWitness(dir.FullName,proof,3,300),"Reordered tied players.");
            }
            finally{dir.Delete(true);}
        });

        Run("19 native podium only after EndGame, engine order even for tied fame and real zero",()=>
        {
            foreach(var state in new[]{"LastTurn","NotEnded","Unknown",""})
                Assert(NativeMatchOutcome.Read(Frame(state))==null,"Premature result.");
            var view=Frame();
            var result=NativeMatchOutcome.Read(view);
            Assert(result?.FirstPlaceEmpireIndex==2 && result.Standings.Select(x=>x.EmpireIndex).SequenceEqual([2,1,0]) &&
                result.Standings[0].FinalFame==12.345m && result.Standings[2].FinalFame==0,"Wrong score, ties or ranking order.");
            foreach(int[] seats in new int[][] { [1,0],[1,0,0],[1,2,-1],[1,0,3] })
            {
                view=Frame(); view.FinalScoreboard.RankedEmpireIndexes=seats;
                Assert(NativeMatchOutcome.Read(view)==null,"Bad scoreboard permutation.");
            }
            view=Frame();view.FinalScoreboard.FinalFamePerEmpireIndex[1]=null;
            Assert(NativeMatchOutcome.Read(view)==null,"Missing fame became zero.");
            view=Frame();view.FinalScoreboard.EndGameStatus="LastTurn";
            Assert(NativeMatchOutcome.Read(view)==null,"Wrong phase.");
            view=Frame();view.MajorEmpires[1].EmpireIndex=0;
            Assert(NativeMatchOutcome.Read(view)==null,"Non-bijective player roster.");
        });
        Run("19 a trial stop or empty final snapshot cannot declare a winner",()=>
        {
            var dir=Directory.CreateTempSubdirectory("result19-");
            try
            {
                var cfg=new ArenaMatchConfig{RunsOutputDirectory=dir.FullName};
                MatchTelemetryRecorder Start()
                {
                    var log=new MatchTelemetryRecorder(cfg);
                    var initial=Frame("LastTurn"); initial.FinalScoreboard=null;
                    log.UpdateGameMetadata(initial);
                    log.RecordTurnMetrics(80,0,initial,0,0,0,played:false);
                    return log;
                }
                MatchManifestRecord Read(MatchTelemetryRecorder t)=>JsonSerializer.Deserialize<MatchManifestRecord>(
                    File.ReadAllText(Path.Combine(t.RunDirectory,"match_manifest.json")))!;
                var run=Start();
                run.FinalizeRun("Completed","Reached configured MaxTurns");
                Assert(Read(run).LatestStandings.Count==3 && Read(run).FinalStandings.Count==0 &&
                    !Read(run).ConfirmedGameEnd && Read(run).GameResult==null &&
                    !File.Exists(Path.Combine(run.RunDirectory,"native_scoreboard.json")) &&
                    !File.Exists(Path.Combine(run.RunDirectory,"game_result.json")),"Capped trial masqueraded as a victory.");
                run=Start();
                var missing=Frame("LastTurn");missing.CurrentSandboxState="SandboxState_GameOver";
                Assert(run.RecordGameEnd(missing)==null && Read(run).ConfirmedGameEnd && Read(run).GameResult==null,
                    "Missing final scores were synthesized.");
                var wrong=Frame();wrong.LoadId="changed";
                bool denied=false;
                try{run.RecordGameEnd(wrong);}catch(InvalidDataException){denied=true;}
                Assert(denied,"Another load replaced the match result.");
                run=Start();var complete=Frame();
                run.RecordGameEnd(complete);
                run.FinalizeRun("Completed","EndGame");
                using var raw=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(run.RunDirectory,"native_scoreboard.json")));
                var source=raw.RootElement;
                Assert(source.GetProperty("GameId").GetString()==complete.GameId &&
                    source.GetProperty("LoadId").GetString()==complete.LoadId &&
                    source.GetProperty("RunId").GetString()==run.RunId &&
                    JsonSerializer.Serialize(source.GetProperty("FinalScoreboard"))==JsonSerializer.Serialize(complete.FinalScoreboard),
                    "The original scoreboard cannot be independently checked.");
                var done=Read(run);
                Assert(done.ConfirmedGameEnd && done.GameResult?.FirstPlaceEmpireIndex==2 &&
                    done.FinalStandings.Select(r=>r.EmpireIndex).SequenceEqual([2,1,0]) &&
                    done.FinalStandings[0].FameExact==12.345m && complete.MajorEmpires[0].Fame==123 &&
                    File.Exists(Path.Combine(run.RunDirectory,"game_result.json")),"Final record mutated or misread the source.");
            }
            finally{dir.Delete(true);}
        });
    }
}
