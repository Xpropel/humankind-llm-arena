using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    // In-memory operator transport only. The played path enters with the seats
    // already ready. This tests boundary publication, not a player campaign.
    private enum PodiumClock { Late, Early, Immediate, NeverGameOver, OlderFrame, MissingFrame, WrongCount, ChangedLoad }
    private sealed class TerminalReplay(bool played,bool crossing,PodiumClock clock) : HttpMessageHandler
    {
        internal int EndReads,OrderRequests,BeforeEndViews;
        private bool released=!played;
        private DateTimeOffset publication=DateTimeOffset.UnixEpoch;
        private readonly BridgeModulesDto modules=new(){Contracts=typeof(GameOverviewDto).Assembly.ManifestModule.ModuleVersionId.ToString("N"),
            Simulation="simulation",Bridge="bridge"};

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        {
            static Task<HttpResponseMessage> Ok(object value)=>Task.FromResult(new HttpResponseMessage()
                {Content=new StringContent(JsonSerializer.Serialize(value))});
            string path=req.RequestUri!.AbsolutePath;
            if(path=="/api/v1/health")return Ok(new BridgeHealthDto{IsInGame=true,PluginVersion=ArenaRelease.Current,Modules=modules});
            if(path=="/api/v1/game/overview")
            {
                if(req.RequestUri.Query.Contains("fresh=true"))publication=publication.AddMilliseconds(1);
                bool ended=released;
                if(ended)EndReads++;
                bool later=ended && (clock==PodiumClock.Immediate || EndReads>(played?1:2));
                bool early=clock is not (PodiumClock.Late or PodiumClock.Immediate);
                bool podium=ended && (early || later);
                bool gameOver=ended && (!early || later && clock!=PodiumClock.NeverGameOver);
                int? frame=!ended?195:!later?203:clock switch
                {
                    PodiumClock.OlderFrame=>202,
                    PodiumClock.MissingFrame=>null,
                    _=>205
                };
                return Ok(new GameOverviewDto
                {
                    GameId="trial",LoadId=later && clock==PodiumClock.ChangedLoad?"other":"instance",
                    PluginVersion=ArenaRelease.Current,Modules=modules,IsInGame=true,
                    CapturedAtUtc=publication,NumberOfMajorEmpires=later && clock==PodiumClock.WrongCount?3:2,
                    WorldWidth=8,WorldHeight=8,WorldWrap=false,
                    Turn=ended?(crossing && later ? 77:76):75,SandboxFrame=frame,
                    EndGameStatus=podium?"EndGame":"LastTurn",
                    CurrentSandboxState=gameOver?"SandboxState_GameOver":ended?"SandboxState_TurnFinish":"SandboxState_TurnMain",
                    MajorEmpires=[new(){EmpireIndex=0,IsAlive=true,IsReady=true},new(){EmpireIndex=1,IsAlive=true,IsReady=true}],
                    FinalScoreboard=podium ? new(){EndGameStatus="EndGame",DefinitionName="native",TriggeredConditionType="TurnLimit",
                        RankedEmpireIndexes=gameOver ? new[] {1,0} : new[] {0,1},
                        FinalFamePerEmpireIndex=gameOver ? new decimal?[] {1,2} : new decimal?[] {3,2}}:null
                });
            }
            if(path is "/api/v1/turn-barrier/config" or "/api/v1/turn-barrier/status")
                return Ok(new TurnBarrierStatusDto{GameId="trial",LoadId="instance",Turn=75,SandboxFrame=195,BarrierEnabled=true,
                    Config=new(){Enabled=true,EnableTacticalBattles=true,HoldTurnUntilLlmReady=true,
                        SuppressNativeAiBrainOnLlmEmpires=true,LlmControlledEmpireIndices=[0,1]},
                    Empires=[new(){EmpireIndex=0,IsAlive=true,IsEngineReady=true,IsLlmControlled=true},
                        new(){EmpireIndex=1,IsAlive=true,IsEngineReady=true,IsLlmControlled=true}]});
            if(path=="/api/v1/spectator/god-view")return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
            if(path=="/api/v1/diplomacy/telegrams")
            {
                released=true;
                return Ok(new TelegramFeedDto{Turn=75,TotalCount=0,GameId="trial",LoadId="instance",Audience="Observer",SinceTurn=74,NumberOfMajorEmpires=2});
            }
            if(path.EndsWith("/human-view") && !released)
            {
                BeforeEndViews++;
                return Ok(new EmpireCompleteHumanView{Meta=new(){EmpireIndex=path.Contains("/0/")?0:1,
                    GameId="trial",LoadId="instance",BridgeVersion=ArenaRelease.Current,NumberOfMajorEmpires=2,
                    CapturedAtUtc=publication,Turn=75,SandboxFrame=195,WorldWidth=8,WorldHeight=8,IsAlive=true,IsReady=true,GlobalEndGameStatus="LastTurn"},
                    Map=new(){HexTilesIncluded=req.RequestUri.Query.Contains("includeHexes=true")}});
            }
            OrderRequests++;
            throw new InvalidOperationException("Unexpected request in a terminal replay.");
        }
    }

    private static void TerminalFrameClockTests(Action<string,Action> run)
    {
        ResumeControllerSelectionTests(run);
        static void Replay(bool played,bool crossed=false,PodiumClock clock=PodiumClock.Late)
        {
            var tmp=Directory.CreateTempSubdirectory("terminal-observation-");
            try
            {
                var config=new ArenaMatchConfig{PlayerSeats=[0,1],EmpireCount=2,RenderMode="",MaxTurns=90,
                    AutoSaveEveryNTurns=0,RunsOutputDirectory=tmp.FullName,RequireModelDecisions=false};
                var replay=new TerminalReplay(played,crossed,clock);
                using var bridge=new BridgeApiClient(new HttpClient(replay){BaseAddress=new Uri("http://fixture.invalid/")});
                // No provider instance exists. The caller must not seek model input.
                var runner=new ArenaMatchRunner(config,bridge,null!,new ManualRepository());
                var path=runner.RunMatchAsync(1,true,default).GetAwaiter().GetResult();
                var saved=JsonSerializer.Deserialize<MatchManifestRecord>(File.ReadAllBytes(Path.Combine(path,"match_manifest.json")))!;
                if(clock==PodiumClock.ChangedLoad)
                {
                    Assert(saved.Status=="Failed" && !saved.ConfirmedGameEnd && saved.GameResult==null &&
                        saved.TotalLlmCalls==0 && saved.TotalCommandsExecuted==0 && replay.OrderRequests==0 &&
                        replay.EndReads==3 && !File.Exists(Path.Combine(path,"native_scoreboard.json")) &&
                        !File.Exists(Path.Combine(path,"game_result.json")),"A new load supplied a terminal result.");
                    return;
                }
                Assert(saved.ConfirmedGameEnd && saved.TotalLlmCalls==0 && saved.TotalCommandsExecuted==0 &&
                    saved.TotalTurnsCompleted==(played?1:0) && replay.OrderRequests==0 && (replay.BeforeEndViews>0)==played,
                    "Unexpected terminal dispatch or player activity: "+saved.CompletionReason);
                var row=JsonSerializer.Deserialize<TurnMetricLine>(File.ReadAllLines(Path.Combine(path,"turn_metrics.jsonl")).Single())!;
                bool immediate=clock==PodiumClock.Immediate;
                bool early=clock!=PodiumClock.Late && !immediate;
                int expected=(played?1:2)+(clock==PodiumClock.NeverGameOver?10:immediate?0:1);
                Assert(replay.EndReads==expected,"Unexpected terminal poll count.");
                if(crossed || clock is not (PodiumClock.Late or PodiumClock.Early or PodiumClock.Immediate))
                {
                    Assert(saved.Status=="EndedWithoutScoreboard" && saved.GameResult==null && saved.FinalStandings.Count==0 &&
                        !File.Exists(Path.Combine(path,"game_result.json")) &&
                        !File.Exists(Path.Combine(path,"native_scoreboard.json")),"Published an unbound or early podium.");
                    return;
                }
                Assert(saved.Status=="Completed" && saved.GameResult is {FirstPlaceEmpireIndex:1,Turn:76,SandboxFrame:205} &&
                    row.Played==played,"Missing or reordered native result.");
                var status=played?row.Following!.Status:row.EndGameStatus;
                var frame=played?row.Following!.Frame:row.OpeningFrame;
                Assert(status=="EndGame" && frame==saved.GameResult!.SandboxFrame &&
                    saved.StandingsObservedFrame==frame && (!played || row.EndGameStatus=="LastTurn" && row.Turn==75),
                    $"Metric {status}/{frame} disagrees with the native EndGame/205.");
                using var witness=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(path,"native_scoreboard.json")));
                var signal=witness.RootElement.GetProperty("InitialEndSignal");
                Assert(signal.GetProperty("SandboxFrame").GetInt32()==(immediate?205:203) &&
                    signal.GetProperty("EndGameStatus").GetString()==(early || immediate?"EndGame":"LastTurn") &&
                    signal.GetProperty("CurrentSandboxState").GetString()==(early?"SandboxState_TurnFinish":"SandboxState_GameOver"),
                    "Lost initial signal.");
                Assert(witness.RootElement.GetProperty("CurrentSandboxState").GetString()=="SandboxState_GameOver" &&
                    witness.RootElement.GetProperty("FinalScoreboard").GetProperty("RankedEmpireIndexes")[0].GetInt32()==1 &&
                    saved.GameResult!.Standings[1].FinalFame==1,"Combined an early score with a later sandbox state.");
            }
            finally {tmp.Delete(true);}
        }
        run("Lifecycle10 terminal publication after LastTurn and GameOver agrees with the played boundary",()=>Replay(true));
        run("Lifecycle10 unplayed terminal publication preserves the raw signal and final frame",()=>Replay(false));
        run("Lifecycle10 a podium at another turn cannot replace delayed native evidence",()=>Replay(false,true));
        run("R291 survival a played early podium waits for the same turn's final observation",()=>Replay(true,false,PodiumClock.Early));
        run("R291 survival a terminal attach records the late GameOver frame and native scores",()=>Replay(false,false,PodiumClock.Early));
        run("R291 survival an early podium cannot cross the turn boundary",()=>Replay(false,true,PodiumClock.Early));
        run("R291 survival ten overview polls without GameOver publish no winner",()=>Replay(false,false,PodiumClock.NeverGameOver));
        run("R291 survival a regressing GameOver frame cannot confirm an early podium",()=>Replay(false,false,PodiumClock.OlderFrame));
        run("R291 survival a missing GameOver frame cannot confirm an early podium",()=>Replay(false,false,PodiumClock.MissingFrame));
        run("R291 survival a new seat count cannot confirm an early podium",()=>Replay(false,false,PodiumClock.WrongCount));
        run("R291 survival a changed load cannot finish the earlier match",()=>Replay(false,false,PodiumClock.ChangedLoad));
        run("R291 survival an already complete terminal observation needs no extra poll",()=>Replay(false,false,PodiumClock.Immediate));
    }
}
