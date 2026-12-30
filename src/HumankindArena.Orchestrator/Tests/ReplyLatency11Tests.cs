using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Exercise the actual coordinator via its private entry point, both before
    // and after the change. The fixture has no socket, provider or recorder.
    private sealed class ReplyScanReplay(string variant="clean") : HttpMessageHandler
    {
        internal int Captures,Compact,FreshPlayers,Posts,Active,Peak,Overviews,Full,FullSeat=-1,Waves;
        internal CancellationTokenSource Cancel=new();
        private readonly object sync=new();
        private TaskCompletionSource together=new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal GameOverviewDto Frame(int n)
        {
            var game=LifeGame(true);
            game.SandboxFrame=variant=="rollback" && n>1?9:10;
            game.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(variant=="reuse"?1:n);
            if (variant=="loading" && n>1)game.LoadId="new";
            if (variant=="advance" && n>1 || variant=="during")game.Turn=variant=="during" && n<=1?3:4;
            if (variant=="jump" && n>1)game.Turn=5;
            game.NumberOfMajorEmpires=4;game.WorldWrap=false;
            game.MajorEmpires=Enumerable.Range(0,4).Select(i=>new EmpireSummaryDto{EmpireIndex=i,
                IsAlive=!(i==1 && (variant=="death" && n>1 || variant=="absentlife"))}).ToList();
            return game;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            static HttpResponseMessage Json(object data)=>new(){Content=new StringContent(JsonSerializer.Serialize(data))};
            if (request.Method!=HttpMethod.Get)
            {
                Interlocked.Increment(ref Posts);
                throw new InvalidDataException("Unexpected dispatch.");
            }
            Assert(request.Headers.GetValues("X-Arena-Game").Single()=="fixture" &&
                request.Headers.GetValues("X-Arena-Session").Single()=="active","Unpinned scan.");
            var path=request.RequestUri!;
            bool fresh=path.Query.EndsWith("fresh=true");
            if(fresh)
            {
                Interlocked.Increment(ref Captures);
                if(variant=="clock")await Task.Delay(24,ct);
            }
            int n=Captures;
            var game=Frame(n);
            if(path.AbsolutePath=="/api/v1/game/overview")
            {
                Interlocked.Increment(ref Overviews);
                return Json(game);
            }
            int seat=int.Parse(path.AbsolutePath.Split('/')[4]);
            Assert(path.AbsolutePath==$"/api/v1/empires/{seat}/human-view","Unexpected player request.");
            bool full=path.Query.Contains("includeHexes=true");
            if (full){ FullSeat=seat;Interlocked.Increment(ref Full); }
            if (fresh)Interlocked.Increment(ref FreshPlayers);
            else Interlocked.Increment(ref Compact);
            lock(sync){Active++;Peak=Math.Max(Peak,Active);}
            try
            {
                // Exercise overlapping dispatch deterministically. Timings are
                // diagnostic only and never decide pass/fail.
                if (!fresh && variant=="clock")
                {
                    Task joined;
                    lock(sync)
                    {
                        joined=together.Task;
                        if(Active==4)
                        {
                            together.SetResult();
                            together=new(TaskCreationOptions.RunContinuationsAsynchronously);
                        }
                    }
                    await joined.WaitAsync(TimeSpan.FromSeconds(5),ct);
                }
                if(!fresh) await Task.Delay(8-seat,ct);
                if(variant=="cancel" && seat==2) { Cancel.Cancel();ct.ThrowIfCancellationRequested(); }
                if(seat==3)
                {
                    if(variant=="conflict")return new(HttpStatusCode.Conflict);
                    if(variant=="fault")return new(HttpStatusCode.InternalServerError);
                    if(variant=="gateway")return new(HttpStatusCode.BadGateway);
                    if(variant=="busy" && n==1 || variant=="busyall")return new(HttpStatusCode.ServiceUnavailable);
                }
                var view=LifeView();
                view.Map.HexTilesIncluded=full;
                var m=view.Meta;
                m.EmpireIndex=seat;m.NumberOfMajorEmpires=4;m.IsAlive=game.MajorEmpires[seat].IsAlive;
                m.Turn=game.Turn!.Value;m.SandboxFrame=game.ReadFrame();m.CapturedAtUtc=game.CapturedAtUtc;
                if (seat==1)
                {
                    if (variant=="mixed" && n==1 || variant=="mixedall")m.CapturedAtUtc=m.CapturedAtUtc.AddTicks(1);
                    if (variant=="during" && n==1)m.Turn=4;
                    if (variant=="spurious" && n==1)m.Turn=2;
                    if (variant=="cross-retry" && n==1)m.Turn=4;
                    if (variant=="partial")view.UnavailableSections.Add("Domain9.Military");
                    if (variant=="impersonation")m.EmpireIndex=2;
                    if (variant=="foreign")m.LoadId="foreign";
                    if (variant=="deadclaim")m.IsAlive=false;
                    if (variant=="absentlife")
                        return new(){Content=new StringContent(JsonSerializer.Serialize(view).Replace("\"IsAlive\":false,",""))};
                    if (variant=="latelock" && n>1 || variant=="death" && n>1)
                        m.MandatoryTurnBlockers.Add(new(){Category="fixture"});
                    if (variant=="latechoice" && n>=2 && !full)
                    {
                        view.EraAndCulture.NextFactionChoice=new(){IsChosen=true,IsConfirmed=false,
                            CanConfirm=true,CanCancel=true,NextFactionName="Culture_Era3_A"};
                        view.EraAndCulture.HasChosenNextFaction=true;
                        view.EraAndCulture.IsNextFactionConfirmed=false;
                    }
                    if (variant=="latechoice" && full)m.IsAlive=false;
                }
                return Json(view);
            }
            finally{lock(sync){Active--;}}
        }

        internal bool Run(bool released=false,int[]? roster=null)
        {
            const BindingFlags member=BindingFlags.Instance|BindingFlags.NonPublic;
            using var bridge=new BridgeApiClient(new HttpClient(this,false){BaseAddress=new Uri("http://offline.invalid/")});
            bridge.BindLiveMatch(Frame(0));bridge.BindPlayerTurn(3);
            var runner=new ArenaMatchRunner(new(){EmpireCount=4,MaxSubPhasesPerTurn=3,MaxSameTurnWakeUpWaves=2},bridge,null!,null!);
            var method=typeof(ArenaMatchRunner).GetMethod("RunSameTurnMandatoryWakeUpWavesAsync",member)!;
            var input=Activator.CreateInstance(method.GetParameters()[3].ParameterType,true)!;
            var seats=(roster??[0,1,2,3]).Select(i=>new EmpireSummaryDto{EmpireIndex=i,IsAlive=true}).ToList();
            try
            {
                var run=(Task<bool>)method.Invoke(runner,[3,seats,null,input,null,Cancel.Token,released])!;
                return run.GetAwaiter().GetResult();
            }
            finally
            {
                Waves=(int)input.GetType().GetField("Waves",member)!.GetValue(input)!;
                Assert(Active==0 && Posts==0,"Reply scan posted an order or abandoned a read.");
            }
        }
        protected override void Dispose(bool disposing){if(disposing)Cancel.Dispose();base.Dispose(disposing);}
    }

    private static void RunReplyLatency11Tests(Action<string,Action> run)
    {
        RunWakeDispatch289Tests(run);
        static void Reject(ReplyScanReplay script,bool after=false,int[]? seats=null)
        {
            try { script.Run(after,seats); }
            catch(InvalidDataException){return;}
            catch(Exception ex) when(ex.GetType().Name=="PlayerInputRequiredException"){return;}
            throw new InvalidOperationException("Incomplete evidence passed the reply gate.");
        }

        run("Latency11 two independent publications serve four filtered players without issuing orders",()=>
        {
            using var s=new ReplyScanReplay("clock");
            var watch=Stopwatch.StartNew();bool moved=s.Run();watch.Stop();
            Console.WriteLine($"[Offline reply timing] fresh={s.Captures} cached={s.Compact} peak={s.Peak} elapsedMs={watch.Elapsed.TotalMilliseconds:0.00}");
            Assert(!moved && s.Overviews==2 && s.Captures==2 && s.Compact==8 && s.FreshPlayers==0 &&
                s.Peak==4 && s.Waves==0,"Release did not use exactly two separate compact scans.");
        });
        run("Latency11 a busy reader or mixed timestamp discards all four results without consuming a wave",()=>
        {
            foreach(var fault in new[]{"busy","mixed"})
            {
                using var s=new ReplyScanReplay(fault);
                Assert(!s.Run() && s.Captures==3 && s.Compact==12 && s.Waves==0,"Partial publication accepted.");
            }
        });
        run("Latency11 persistent contention, lost decisions or contradictory life evidence hold the turn",()=>
        {
            foreach(var fault in new[]{"busyall","mixedall","partial","deadclaim"})
            {
                using var s=new ReplyScanReplay(fault); Reject(s);
                Assert(s.Captures==5 && s.Compact==20 && s.Waves==0,"Retry budget or occupancy changed.");
            }
        });
        run("Latency11 conflicts and hard 5xx do not retry the group or wake another seat",()=>
        {
            foreach(var fault in new[]{"conflict","fault","gateway"})
            {
                using var s=new ReplyScanReplay(fault); Reject(s);
                Assert(s.Captures==1 && s.Waves==0 && s.Full==0,"Non-busy failure retried.");
            }
        });
        run("Latency11 crossed loads, clock rollback, replay, missing life and wrong seat all fail closed",()=>
        {
            foreach(var fault in new[]{"foreign","loading","rollback","absentlife","impersonation","spurious","cross-retry"})
            {
                using var s=new ReplyScanReplay(fault);Reject(s);
                Assert(s.Captures<=2 && s.Waves==0,"Invalid authority retried or consumed input.");
            }
            // Equal (SandboxFrame, CapturedAtUtc) retries within the 5-attempt loop before failing closed (Windows 15.625ms tick resilience).
            using (var reuse=new ReplyScanReplay("reuse"))
            {
                Reject(reuse);
                Assert(reuse.Captures==6 && reuse.Waves==0,"Persistent equal-clock replay must fail closed after 5 retries without consuming a wave.");
            }
            using var dupe=new ReplyScanReplay();Reject(dupe,false,[1,1]);Assert(dupe.Captures==0,"Duplicate seat reached dispatch.");
        });
        run("Latency11 a released boundary needs exactly the verified next turn, never a mixed reader",()=>
        {
            foreach(var fault in new[]{"advance","during"})
            {
                using var held=new ReplyScanReplay(fault);Reject(held);
                using var late=new ReplyScanReplay(fault);
                Assert(late.Run(true) && late.Captures==2 && late.Compact==4 && late.Waves==0,"Unconfirmed boundary accepted.");
            }
            using var leap=new ReplyScanReplay("jump");Reject(leap,true);
        });
        run("Latency11 late blockers stop release and an eliminated seat cannot trigger a wake",()=>
        {
            using var lockOnly=new ReplyScanReplay("latelock");Reject(lockOnly);
            using var death=new ReplyScanReplay("death");
            Assert(lockOnly.Captures==2 && !death.Run() && death.Captures==2 && death.Compact==8 &&
                death.Waves==0 && death.Full==0,"Final validation lost a lock or called a dead player.");
        });
        run("Latency11 a late mandatory choice still rechecks the exact seat and never delegates",()=>
        {
            using var s=new ReplyScanReplay("latechoice");Reject(s);
            Assert(s.Waves==1 && s.Full==1 && s.FullSeat==1 && s.FreshPlayers==1,
                "Missing or repeated seat-specific late wake.");
        });
        run("Latency11 cancellation joins outstanding reads without releasing, retrying or spending a wave",()=>
        {
            using var s=new ReplyScanReplay("cancel");
            try { s.Run(); throw new Exception("Cancellation lost."); }
            catch(OperationCanceledException) when(s.Cancel.IsCancellationRequested) {}
            Assert(s.Captures==1 && s.Active==0 && s.Waves==0,"Cancelled read abandoned a peer.");
        });
    }
}
