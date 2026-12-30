using System.Reflection;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // In-memory game and model responses. No sockets, user data or real game orders.
    private sealed class ClosingGame11(string fault):HttpMessageHandler
    {
        internal int Posts,Notes,Frame=10,FullReads;
        internal GameOverviewDto Overview()
        {
            var g=LifeGame(true);g.WorldWrap=false;g.SandboxFrame=Frame;
            g.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(Frame);
            return g;
        }
        internal EmpireCompleteHumanView Human()
        {
            var v=LifeView();v.Meta.SandboxFrame=Frame;v.Meta.IsReady=false;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(Frame);
            v.Meta.EmpireName="Fixture";v.EraAndCulture.CurrentFactionName="Fixture";
            return v;
        }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            static HttpResponseMessage Json(object value)=>new(){Content=new StringContent(JsonSerializer.Serialize(value))};
            var u=request.RequestUri!;
            if (request.Method==HttpMethod.Get)
            {
                if(u.Query.Contains("fresh=true"))Frame++;
                switch(u.AbsolutePath)
                {
                    case "/api/v1/game/overview":return Json(Overview());
                    case "/api/v1/turn-barrier/status":
                        var b=LifeState(true);b.SandboxFrame=Frame;return Json(b);
                    case "/api/v1/empires/1/human-view":
                        var v=Human();
                        v.Map.HexTilesIncluded=u.Query.Contains("includeHexes=true");
                        if(v.Map.HexTilesIncluded)FullReads++;
                        if(fault=="lock" && Notes>0)v.Meta.MandatoryTurnBlockers.Add(new(){Category="fixture"});
                        if(fault=="ready" && Notes>0 && v.Map.HexTilesIncluded)v.Meta.IsReady=true;
                        return Json(v);
                    default: return new(System.Net.HttpStatusCode.NotFound);
                }
            }
            Posts++;
            var input=JsonSerializer.Deserialize<GameActionBatchRequest>(await request.Content!.ReadAsStringAsync(ct))!;
            var c=input.Commands.Single();
            Assert(u.AbsolutePath=="/api/v1/empires/1/actions" && input.ExpectedTurn==3 &&
                c.ActionType=="update_strategic_scratchpad","Unexpected dispatch during review.");
            Notes++;
            return Json(new GameActionBatchResponse{EmpireIndex=1,Turn=3,TotalCommands=1,SucceededCount=1,
                Results=[new(){ActionId=c.ActionId,ActionType=c.ActionType,Succeeded=true,
                    OrderType=fault=="wrong-note"?"OtherMirror":"EmpireMemoryScratchpad",OrderResponse="NotGameOrder"}]});
        }
    }
    private sealed class ClosingModel11(string fault):HttpMessageHandler
    {
        internal int Calls;internal readonly List<string[]> Tools=new();
        internal readonly List<bool> LastNotice=new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            using var spec=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var input=spec.RootElement;
            var declarations=input.GetProperty("tools").EnumerateArray()
                .Select(t=>t.GetProperty("function").GetProperty("name").GetString()!).ToArray();
            Tools.Add(declarations);
            LastNotice.Add(input.GetProperty("messages")[1].GetProperty("content").GetString()!
                .Contains("last ordinary reply wave"));
            if (fault=="summary")
            {
                string banner=input.GetProperty("messages")[1].GetProperty("content").GetString()!;
                Assert(banner.Contains("city_queue [QueueChanged] ×1 (no matched result)") &&
                    !banner.Contains("NEVER_FORWARD"),"The actual review prompt dropped the category or included raw content.");
            }
            Assert(input.GetProperty("stream").ValueKind==JsonValueKind.False,"Unexpected stream.");
            if (LastNotice.Last() && Calls==7)
                Assert(input.GetProperty("messages").EnumerateArray().Last().GetProperty("content").GetString()!
                    .Contains("No ordinary review responses remain"),"Missing final response notice.");
            int n=++Calls;
            if(fault=="outage" && n==3)return new(System.Net.HttpStatusCode.Unauthorized);
            object Tool(int j,string name,string json)=>new{id=$"c{n}-{j}",type="function",function=new{name,arguments=json}};
            object Read(int j)=>Tool(j,"view_panel","{\"tab\":\"military\"}");
            object[] items=n switch {
                2 when fault=="failed"=>[Tool(1,"move_army","{}")],
                2 when fault=="empty"=>[],
                <=3 when fault=="quota"=>[Tool(1,"read_manual","{\"topic\":\"00_core_rules_charter\"}"),
                    Tool(2,"read_manual","{\"topic\":\"00_core_rules_charter\"}")],
                4 when fault!="reads"=>[Tool(1,"save_notes","{\"note\":\"fixture\"}")],
                2 when fault=="malformed"=>[Tool(1,"end_turn","{}")],
                <=4=>Enumerable.Range(1,3).Select(Read).ToArray(),
                _ when fault=="hold"=>[Read(1)],
                _ when fault=="forbidden"=>[Tool(1,n%2==0?"move_army":"save_notes","{\"note\":\"no\"}")],
                _ when fault=="three" && n<9=>[Read(1)],
                _=>[Tool(1,"end_turn","{\"summary\":\"fixture end\"}")]};
            var value=new {id="fixture",model="fixture",choices=new[]{new{index=0,message=new{role="assistant",tool_calls=items},
                finish_reason=items.Length==0?"stop":"tool_calls"}},
                usage=new{prompt_tokens=21,completion_tokens=9,prompt_tokens_details=new{cached_tokens=0}}};
            return new(){Content=new StringContent(JsonSerializer.Serialize(value))};
        }
    }
    private sealed record ClosingStats11(int Waves,int Calls,int Notes,int Prompt,bool Held,string? Marker,string[][] Tools,bool[] Notices);
    private static ClosingStats11 ClosingReplay11(string fault="",int cap=2,bool work=true,bool review=true)
    {
        var tmp=Directory.CreateTempSubdirectory("closing-test-");
        try
        {
            const BindingFlags privateInstance=BindingFlags.Instance|BindingFlags.NonPublic;
            var cfg=new ArenaMatchConfig {EmpireCount=2,PlayerSeats=[0,1],RequireManualBattles=true,
                AllowClosingReplyAtLimit=work,AllowClosingReviewAfterRejection=review,RequireModelDecisions=true,
                MaxSameTurnWakeUpWaves=cap,MaxSubPhasesPerTurn=cap+1,MaxTacticalWakeUpWaves=30,
                PlayerRoundsPerTurn=12,RunsOutputDirectory=tmp.FullName,MapDiskSyncMode="Disabled",
                DefaultModelProfile=new(){BaseUrl="https://offline.invalid/v1",Model="fixture",MaxRetries=1,Stream=false}};
            using var game=new ClosingGame11(fault);
            using var bridge=new BridgeApiClient(new HttpClient(game,false){BaseAddress=new Uri("http://offline.invalid/")});
            bridge.BindLiveMatch(game.Overview());bridge.BindPlayerTurn(3);
            using var model=new ClosingModel11(fault);
            using var provider=new OpenAiStreamingClient(model);
            var log=new MatchTelemetryRecorder(cfg);log.UpdateGameMetadata(game.Overview());
            var runner=new ArenaMatchRunner(cfg,bridge,provider,new ManualRepository());
            var kind=typeof(ArenaMatchRunner);
            ((Dictionary<int,IncomingDemandProjector>)kind.GetField("_proposalHistory",privateInstance)!.GetValue(runner)!)[1]=new();
            var method=kind.GetMethod("RunSameTurnMandatoryWakeUpWavesAsync",privateInstance)!;
            var state=Activator.CreateInstance(method.GetParameters()[3].ParameterType,true)!;
            var result=new EmpireTurnSessionResult { EmpireIndex=1,TotalRounds=12,PromptTokens=80,
                ClosingReplyAtLimit=fault!="other-source",ClosingReviewRequired=fault!="other-source",OpenDraftAtLimit=fault=="other-source",
                FailedToolAttempts=1,VerifiedSucceededActions=1 };
            if (fault=="summary")
            {
                var actor=game.Human();
                result.FinalFacts.Observe(1,"city_queue",actor,new(false,"NEVER_FORWARD",new(),actor,"QueueChanged"));
            }
            if(state.GetType().GetMethod("AddPending",privateInstance) is {} setup)
                setup.Invoke(state,[cfg,game.Human().Meta,result]);
            else foreach(var key in new[]{"PendingEnd","NoEnd","Review"})
                ((HashSet<int>)state.GetType().GetField(key,privateInstance)!.GetValue(state)!).Add(1);
            int prompt=0;
            Action<int,int,int> sum=(p,o,r)=>prompt+=p;
            bool held=false;
            try
            {
                List<EmpireSummaryDto> seats=[new(){EmpireIndex=1,IsAlive=true}];
                var task=(Task<bool>)method.Invoke(runner,[3,seats,log,state,sum,default(CancellationToken),false])!;
                Assert(!task.GetAwaiter().GetResult(),"Advanced without a real barrier transition.");
            }
            catch(Exception ex) when(ex.GetType().Name=="PlayerInputRequiredException"){held=true;}
            int waves=(int)state.GetType().GetField("Waves",privateInstance)!.GetValue(state)!;
            var saved=ArenaMatchRunner.EndTurnDecision.Read(log.RunDirectory,game.Overview(),1);
            Assert(game.Notes==game.Posts && ArenaMatchRunner.EndTurnDecision.Read(log.RunDirectory,game.Overview(),0)==null,
                "Extra game order or another seat was closed.");
            return new(waves,model.Calls,game.Notes,prompt,held,saved?.CallId,model.Tools.ToArray(),model.LastNotice.ToArray());
        }
        finally{tmp.Delete(true);}
    }
    private static void Closing11Tests(Action<string,Action> run)
    {
        ClosingFacts41Tests(run);
        run("Closing11 nine reads and a successful note can consume the next ordinary wave only by explicit end_turn",()=>
        {
            var s=ClosingReplay11();
            Assert(!s.Held && s.Waves==2 && s.Calls==5 && s.Notes==1 && s.Marker=="c5-1" && s.Prompt==105,
                $"held={s.Held} waves={s.Waves} calls={s.Calls} notes={s.Notes} marker={s.Marker} prompt={s.Prompt}.");
            Assert(!s.Notices[0] && s.Notices[4] && s.Tools[4].Contains("end_turn") &&
                s.Tools[4].All(n=>n=="end_turn" || EmpireTurnToolSession.ParallelSafeReadOnlyTools.Contains(n)),
                "The continuation was not a closing-only palette or its final notice was missing.");
        });
        run("Closing11 read-only waves share the ordinary ceiling and never consume the tactical reserve",()=>
        {
            var s=ClosingReplay11("three",3);
            Assert(!s.Held && s.Calls==9 && s.Waves==3 && s.Marker=="c9-1" && s.Prompt==189 &&
                s.Notices.Take(8).All(x=>!x) && s.Notices[8],"Wrong wave or renewed budget.");
            s=ClosingReplay11("hold");
            Assert(s.Held && s.Waves==2 && s.Calls==8 && s.Marker==null && s.Notes==1 && s.Prompt==168,
                "A series of reads was taken as consent or renewed ordinary responses.");
            s=ClosingReplay11("reads");
            Assert(!s.Held && s.Waves==2 && s.Notes==0 && s.Marker=="c5-1","Read-only previous wave was refused.");
        });
        run("Closing11 extension carries existing manual quotas and denies hidden write attempts",()=>
        {
            var s=ClosingReplay11("quota");
            Assert(!s.Held && s.Waves==2 && s.Tools[0].Contains("read_manual") &&
                !s.Tools[4].Contains("read_manual") && s.Marker=="c5-1","Manual budget was replenished.");
            s=ClosingReplay11("forbidden",3);
            Assert(s.Held && s.Waves==2 && s.Marker==null && s.Calls==8 && s.Notes==1,
                "An unadvertised strategic or note call was honored, or a failed wave repeated.");
        });
        run("Closing11 failed, malformed, unconfirmed or missing responses never earn an inspection repeat",()=>
        {
            foreach(string fault in new[]{"outage","empty","failed","wrong-note","malformed"})
            {
                var s=ClosingReplay11(fault);
                Assert(s.Held && s.Waves==1 && s.Marker==null && s.Calls<=4 && s.Notes<=1,
                    $"Failure {fault} authorized another wave.");
            }
        });
        run("Closing11 rechecks live blockers, owner readiness, opt-in and ordinary origin",()=>
        {
            foreach(var s in new[]{ClosingReplay11("lock"),ClosingReplay11("ready"),ClosingReplay11("other-source"),
                ClosingReplay11(cap:1),ClosingReplay11(work:false),ClosingReplay11(review:false)})
                Assert(s.Held && s.Marker==null && s.Calls==4 && s.Notes==1,
                    "A hard lock, ready seat, draft or disabled limit was converted into a repeat.");
        });
    }
}
