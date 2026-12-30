using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Memory-only fixtures. No socket, provider or game.
    private sealed class LifeReplay : HttpMessageHandler
    {
        internal GameOverviewDto Game=LifeGame(false);
        internal TurnBarrierStatusDto Register=LifeState(false);
        internal EmpireCompleteHumanView Self=LifeView();
        internal int Reads,Busy,Missing,SelfReads,Posts;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            static HttpResponseMessage Send(object data)=>new(){Content=new StringContent(JsonSerializer.Serialize(data))};
            if (request.Method==HttpMethod.Get)
            {
                switch(request.RequestUri!.AbsolutePath)
                {
                    case "/api/v1/game/overview":return Send(Game);
                    case "/api/v1/turn-barrier/status":
                        Reads++;
                        if(Busy-->0)return new(System.Net.HttpStatusCode.ServiceUnavailable);
                        if(Missing-->0)return Send(new TurnBarrierStatusDto());
                        return Send(Register);
                    case "/api/v1/empires/1/human-view":SelfReads++;return Send(Self);
                }
            }
            Posts++;
            Assert(request.Method==HttpMethod.Post && request.RequestUri!.AbsolutePath=="/api/v1/empires/0/actions",
                "Unexpected route or eliminated seat submitted an order.");
            var input=JsonSerializer.Deserialize<GameActionBatchRequest>(await request.Content!.ReadAsStringAsync(ct))!;
            var cmd=input.Commands.Single();
            Assert(cmd.ActionType=="end_turn" && cmd.ActionId=="real" && input.ExpectedTurn==3,"Changed model decision.");
            return Send(new GameActionBatchResponse{EmpireIndex=0,Turn=3,TotalCommands=1,SucceededCount=1,
                EmpireMarkedReady=true,Results=[new(){ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                Succeeded=true,OrderType="OrderEmpireReady",OrderResponse="Valid",PostOrderResponse="Valid"}]});
        }
    }

    private static GameOverviewDto LifeGame(bool alive)=>new()
    {
        GameId="fixture",LoadId="active",Turn=3,SandboxFrame=alive?10:12,NumberOfMajorEmpires=2,
        IsInGame=true,PluginVersion=ArenaRelease.Current,WorldWidth=4,WorldHeight=4,
        EndGameStatus="LastTurn",CurrentSandboxState="SandboxState_TurnMain",
        MajorEmpires=[new(){EmpireIndex=0,IsAlive=true},new(){EmpireIndex=1,IsAlive=alive}]
    };
    private static TurnBarrierStatusDto LifeState(bool alive)=>new()
    {
        GameId="fixture",LoadId="active",Turn=3,SandboxFrame=13,BarrierEnabled=true,
        Config=new(){Enabled=true,EnableTacticalBattles=true,RequireManualBattles=true,HoldTurnUntilLlmReady=true,
            SuppressNativeAiBrainOnLlmEmpires=true,LlmControlledEmpireIndices=[0,1]},
        Empires=[new(){EmpireIndex=0,IsAlive=true,IsLlmControlled=true,IsEngineReady=false},
            new(){EmpireIndex=1,IsAlive=alive,IsLlmControlled=true,IsEngineReady=false}],
        ManualBattleWait=new(){HookBound=true,Enabled=true}
    };
    private static EmpireCompleteHumanView LifeView()=>new()
    {
        Meta=new(){GameId="fixture",LoadId="active",EmpireIndex=1,IsAlive=true,Turn=3,SandboxFrame=10,
            WorldWidth=4,WorldHeight=4,NumberOfMajorEmpires=2,BridgeVersion=ArenaRelease.Current},
        Map=new(){HexTilesIncluded=true}
    };

    private static void RunEliminationGuardTests(Action<string,Action> run)
    {
        ControllerCoverage292Tests(run);
        SeatWindow293Tests(run);
        static ArenaMatchConfig Config()=>new(){EmpireCount=2,PlayerSeats=[0,1],RequireManualBattles=true,MapDiskSyncMode="Disabled"};
        static BridgeApiClient Client(LifeReplay data)
        {
            var client=new BridgeApiClient(new HttpClient(data){BaseAddress=new Uri("http://replay.invalid/")});
            client.BindLiveMatch(LifeGame(true));client.BindPlayerTurn(3);
            return client;
        }
        static void Blocked(Action f)
        {
            try { f(); }
            catch(InvalidDataException){ return; }
            catch(Exception ex) when(ex.GetType().Name=="PlayerInputRequiredException"){return;}
            throw new Exception("Expected the seat to remain blocked.");
        }
        run("Lifecycle10 absence, null, duplicates and strings cannot become an elimination reading",()=>
        {
            void Read(string row)=>LifeObservation.RequireExplicit("{\"Empires\":["+row+"]}","Empires");
            Read("""{"EmpireIndex":0,"IsAlive":false}""");
            foreach(string row in new[]{"""{"EmpireIndex":0}""","""{"IsAlive":false}""",
                """{"EmpireIndex":0,"IsAlive":null}""","""{"EmpireIndex":0,"IsAlive":"false"}""",
                """{"EmpireIndex":0,"IsAlive":true,"IsAlive":false}""",
                """{"EmpireIndex":0,"IsAlive":true},{"EmpireIndex":0,"IsAlive":false}"""})
                Blocked(()=>Read(row));
        });
        run("Lifecycle10 keeps normal turns free of extra reads and checks only exposed seats",()=>
        {
            var v=LifeView();
            Assert(!EmpireTurnToolSession.SeatAtRisk(v,false),"Routine seat invited a register read.");
            Assert(EmpireTurnToolSession.SeatAtRisk(v,true),"Late response did not recheck.");
            v.Meta.IsEliminationCountdownActive=true;
            Assert(EmpireTurnToolSession.SeatAtRisk(v,false),"Countdown ignored.");
            v.Meta.IsEliminationCountdownActive=false;v.Meta.IsInBattle=true;
            Assert(EmpireTurnToolSession.SeatAtRisk(v,false),"Identified participant ignored.");
        });
        run("Lifecycle10 transient status loss recovers, including an own-view-only fallback",()=>
        {
            var feed=new LifeReplay{Register=LifeState(true),Busy=1,Missing=1};
            using var bridge=Client(feed);
            var runner=new ArenaMatchRunner(Config(),bridge,null!,null!);
            InputStatus Read()=>runner.CheckSeatBeforeCallAsync(LifeView().Meta,false,default).GetAwaiter().GetResult();
            Assert(Read()==new InputStatus(null,false) && feed.Reads==3 && feed.SelfReads==0,"Transient status lost a seat.");
            feed.Missing=3;feed.Self.Meta.SandboxFrame=12;
            Assert(Read()==new InputStatus(null,false) && feed.SelfReads==1,"Fallback lost a survivor.");
            feed.Missing=3;feed.Self.Meta.IsAlive=false;
            Assert(Read()==new InputStatus(12,false) && feed.SelfReads==2 && feed.Posts==0,"Unexpected fallback write.");
            feed.Register.GameId="crossed";
            Blocked(()=>Read());
        });
        run("Lifecycle10 a late transition expires only a released reply",()=>
        {
            var state=LifeState(true);
            InputStatus Read(bool released)=>ArenaMatchRunner.CheckSeatBeforeCall(LifeView().Meta,state,Config(),released);
            state.Turn=4;
            Assert(Read(true)==new InputStatus(null,true),"Late input taken to next round.");
            Blocked(()=>Read(false));
            state.Turn=5;Blocked(()=>Read(true));
            state.Turn=3;state.Empires[1].IsAlive=false;
            Assert(Read(false)==new InputStatus(13,false),"Dead player still authorized.");
            state.LoadId="old";Blocked(()=>Read(false));
            state.LoadId="active";state.SandboxFrame=9;Blocked(()=>Read(false));
            state.SandboxFrame=13;state.Empires.Add(state.Empires[1]);Blocked(()=>Read(false));
        });
        run("Lifecycle10 provider outage, incomplete survivor and cross-load notes never become elimination",()=>
        {
            var feed=new LifeReplay();
            using var bridge=Client(feed);
            var runner=new ArenaMatchRunner(Config(),bridge,null!,null!);
            var opening=LifeGame(true);
            var r=new EmpireTurnSessionResult{EmpireIndex=1,TotalRounds=2,PromptTokens=10,VerifiedSucceededActions=1};
            HashSet<int> Check()=>runner.ResolveMissingEndsAsync(opening,[r],[0,1],default).GetAwaiter().GetResult();
            Assert(Check().SetEquals([1]) && r.VerifiedSucceededActions==1 && !r.CalledEndTurnCleanly,
                "An old action changed or an end_turn appeared.");
            r.ProviderFailed=true;Blocked(()=>Check());r.ProviderFailed=false;
            r.ReplyExpired=true;Blocked(()=>Check());r.ReplyExpired=false;
            r.InactiveFrame=20;Blocked(()=>Check());r.InactiveFrame=12;
            feed.Register.Empires[1].IsAlive=true;Blocked(()=>Check());
            feed.Game.MajorEmpires[1].IsAlive=true;Blocked(()=>Check());
            feed.Game=LifeGame(false);feed.Register=LifeState(false);opening.LoadId="other";Blocked(()=>Check());
            opening=LifeGame(true);feed.Game.SandboxFrame=10;Blocked(()=>Check());
            Assert(feed.Posts==0,"Incomplete input led to an order.");
            var stopped=new EmpireTurnSessionResult{InactiveFrame=11};
            Assert(!ArenaMatchRunner.ProviderWaitRequired(stopped),"No provider attempt labelled failed.");
            stopped.ProviderFailed=true;Assert(ArenaMatchRunner.ProviderWaitRequired(stopped),"Provider outage erased.");
            stopped.ProviderFailed=false;stopped.TotalRounds=1;
            Assert(ArenaMatchRunner.ProviderWaitRequired(stopped),"Empty provider attempt erased.");
        });
        run("Lifecycle10 death blocks further model calls and orders without merging a dead view",()=>
        {
            var feed=new LifeReplay();
            using var bridge=Client(feed);
            var cfg=Config();
            var runner=new ArenaMatchRunner(cfg,bridge,null!,null!);
            var session=new EmpireTurnToolSession(3,1,cfg,bridge,null!,null!,null!){InspectInput=runner.CheckSeatBeforeCallAsync};
            var r=new EmpireTurnSessionResult{EmpireIndex=1,TotalRounds=1,PromptTokens=80};
            var v=LifeView();v.Meta.IsInBattle=true;
            Assert(session.StopBeforeCallAsync(v,r,default).GetAwaiter().GetResult() &&
                r.InactiveFrame==13 && !r.ProviderFailed && !r.ReplyExpired && !r.CalledEndTurnCleanly,
                "A late player request survived elimination.");
            feed.Self.Meta.IsAlive=false;feed.Self.Meta.SandboxFrame=12;
            var ctx=new ToolSessionContext(3,1,cfg,bridge,null!,null!);
            var same=ctx.RefreshViewAfterMutationAsync(v,true,true,default,0).GetAwaiter().GetResult();
            Assert(ReferenceEquals(same,v) && v.Meta.IsAlive && ctx.InputClosed && ctx.InactiveFrame==12 &&
                !ctx.TurnAdvanced && ctx.LastRefreshFailed,"Death replaced evidence or advanced time.");
            var reply=ctx.DispatchSingleBridgeCommandAsync(new(){ActionId="old",ActionType="end_turn"},default).GetAwaiter().GetResult();
            Assert(!reply.Succeeded && reply.OrderResponse=="SeatNoLongerActive" && feed.Posts==0,"Late action escaped.");
        });
        run("Lifecycle10 actual readiness pass requires a current double witness and the survivor's own decision",()=>
        {
            var tmp=Directory.CreateTempSubdirectory("elimination-test-");
            try
            {
                var cfg=Config();cfg.RunsOutputDirectory=tmp.FullName;
                var log=new MatchTelemetryRecorder(cfg);
                var opening=LifeGame(true);log.UpdateGameMetadata(opening);
                var feed=new LifeReplay();using var bridge=Client(feed);
                var runner=new ArenaMatchRunner(cfg,bridge,null!,null!);
                var withdrawn=new HashSet<int>{1};
                GameOverviewDto Send()=>runner.SubmitPlayerEndsAsync(opening,[0,1],log,default,withdrawn).GetAwaiter().GetResult();
                Blocked(()=>Send());
                Assert(feed.Posts==0,"Missing survivor decision bypassed.");
                ArenaMatchRunner.EndTurnDecision.Save(log.RunDirectory,
                    new(){Turn=3,GameId="fixture",LoadId="active",EmpireIndex=0},
                    new(){EmpireIndex=0,CalledEndTurnCleanly=true,EndTurnCallId="real"});
                feed.Register.Empires[1].IsAlive=true;
                Blocked(()=>Send());
                Assert(feed.Posts==0,"A surviving seat was dropped on stale proof.");
                feed.Register.Empires[1].IsAlive=false;
                var actual=Send();
                Assert(actual.SandboxFrame==12 && !actual.MajorEmpires[1].IsAlive && opening.MajorEmpires[1].IsAlive &&
                    feed.Posts==1 && ArenaMatchRunner.EndTurnDecision.Read(log.RunDirectory,actual,1)==null,
                    "Incorrect release evidence or dead player marker.");
                var raw=File.ReadAllLines(Path.Combine(log.RunDirectory,"operator_eliminations.jsonl")).Single();
                using var doc=JsonDocument.Parse(raw);
                Assert(doc.RootElement.GetProperty("BarrierFrame").GetInt32()==13 &&
                    !doc.RootElement.GetProperty("Seats")[0].GetProperty("ControlAlive").GetBoolean(),"Missing native witness.");
            }
            finally{tmp.Delete(true);}
        });
    }
}
