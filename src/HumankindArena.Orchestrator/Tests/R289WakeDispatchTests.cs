using System.Reflection;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Exercise the original coordinator, not a copy of its admission rules.
    // A is the compact menu. B is the same player's full view after queuing.
    private sealed class WakeDispatchBridge289(string scan,string full,string mode) : HttpMessageHandler
    {
        internal int Frame=10,Overviews,FullReads,AuthorityReads,Posts;

        internal GameOverviewDto Game()
        {
            var g=LifeGame(true);
            if(Overviews>=2 && mode is ("pre-expired" or "barrier-expired"))g.Turn=4;
            g.WorldWrap=false;
            g.SandboxFrame=Frame;
            g.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(Frame);
            return g;
        }

        internal EmpireCompleteHumanView Page(string kind,bool complete)
        {
            var v=LifeView();
            var m=v.Meta;
            m.SandboxFrame=Frame;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(Frame);
            m.SeatObservationSequence=Frame;
            m.IsReady=false;
            m.EmpireName="Fixture";
            v.EraAndCulture.CurrentFactionName="Fixture";
            v.Map.HexTilesIncluded=complete;
            if(kind=="choice")
            {
                v.EraAndCulture.NextFactionChoice=new(){IsChosen=true,IsConfirmed=false,
                    CanConfirm=true,CanCancel=true,NextFactionName="Culture_Era3_A"};
                v.EraAndCulture.HasChosenNextFaction=true;
                v.EraAndCulture.IsNextFactionConfirmed=false;
            }
            if(kind=="battle" || kind=="other-battle")
            {
                ulong id=kind=="battle"?99UL:100UL;
                m.KnownFameStandings=[new(){EmpireIndex=1,IsSelf=true},new(){EmpireIndex=0}];
                m.MandatoryTurnBlockers=[new(){Category="ActiveBattle",ReferenceId=id.ToString()}];
                v.Military.ActiveBattles=[new(){BattleGuid=id,BattleType="Normal",BattleState="Confirmation",
                    ViewerBattleSlot=0,BattleTileIndex=-1,BattleColumn=-1,BattleRow=-1,CurrentRound=-1,
                    AttackerEmpireIndex=1,DefenderEmpireIndex=0,EmpirePlayingIndex=-1,AttackerConfirmationReady=false,
                    ViewerTurn=new(){EmpireIndex=1,ViewerRole="Attacker",OwnGroupRole="Attacker",
                        BattleState="Confirmation",OwnContenderVerified=true,RequireManualBattles=true,
                        PlayerControlEnabled=true,ForceAIControl=false,OwnConfirmationReady=false,CanConfirmNow=true}}];
            }
            return v;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            static Task<HttpResponseMessage> Json(object x)=>Task.FromResult(new HttpResponseMessage
                {Content=new StringContent(JsonSerializer.Serialize(x))});
            ct.ThrowIfCancellationRequested();
            if(request.Method!=HttpMethod.Get){Posts++;throw new InvalidDataException("Unexpected command");}
            var uri=request.RequestUri!;
            if(uri.Query.EndsWith("fresh=true",StringComparison.Ordinal))Frame++;
            if(uri.AbsolutePath=="/api/v1/game/overview")
            {
                if(++Overviews>5)throw new InvalidOperationException("Empty wake loop");
                return Json(Game());
            }
            if(uri.AbsolutePath=="/api/v1/turn-barrier/status")
            {
                AuthorityReads++;
                var authority=LifeState(true);authority.SandboxFrame=Frame;
                if(mode=="barrier-expired"){authority.Turn=4;authority.SandboxFrame=Frame+1;}
                if(mode=="lost-control")authority.Empires[1].IsLlmControlled=false;
                return Json(authority);
            }
            Assert(uri.AbsolutePath=="/api/v1/empires/1/human-view","A wake read another seat.");
            bool complete=uri.Query.Contains("includeHexes=true",StringComparison.Ordinal);
            if(complete)FullReads++;
            var page=Page(complete ? full : Overviews==1 ? scan : mode=="replace" ? "clear" : full,complete);
            if(complete)switch(mode)
            {
                case "old-frame":page.Meta.SandboxFrame-=2;break;
                case "old-time":page.Meta.CapturedAtUtc=page.Meta.CapturedAtUtc.AddSeconds(-2);break;
                case "incomplete":page.UnavailableSections.Add("Domain9.Military");break;
                case "wrong-turn":page.Meta.Turn--;break;
                case "pre-expired":case "expired-mismatch":page.Meta.Turn++;break;
                case "ready-pending":
                case "ready-closing":page.Meta.IsReady=true;break;
            }
            return Json(page);
        }
    }

    // A local handler either stops at the provider boundary or returns
    // one synthetic text reply. It cannot reach a socket or run an order.
    private sealed class WakeDispatchStop289 : Exception { }
    private sealed class WakeDispatchSink289(bool respond) : HttpMessageHandler
    {
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            if(!respond || Calls!=1)throw new WakeDispatchStop289();
            var reply=new{id="synthetic",model="fixture",
                choices=new[]{new{index=0,message=new{role="assistant",content="fixture"},finish_reason="stop"}},
                usage=new{prompt_tokens=21,completion_tokens=9,prompt_tokens_details=new{cached_tokens=0}}};
            return Task.FromResult(new HttpResponseMessage{Content=new StringContent(JsonSerializer.Serialize(reply))});
        }
    }

    private static void RunWakeDispatch289Tests(Action<string,Action> run)
    {
        static void Check(string scan,string full,int regular,int tactical,bool repeated,bool allowed,string mode="")
        {
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            bool delivered=mode is "retry" or "replace";
            bool pending=mode is "pending" or "ready-closing" or "ready-pending";
            bool advanced=mode is "pre-expired" or "barrier-expired";
            bool late=advanced || mode=="expired-mismatch";
            bool invalid=mode is "old-frame" or "old-time" or "incomplete" or "wrong-turn" or "expired-mismatch" or "lost-control";
            using var game=new WakeDispatchBridge289(scan,full,mode);
            using var bridge=new BridgeApiClient(new HttpClient(game,false){BaseAddress=new Uri("http://offline.invalid/")});
            bridge.BindLiveMatch(game.Game());bridge.BindPlayerTurn(3);
            using var model=new WakeDispatchSink289(delivered);
            using var provider=new OpenAiStreamingClient(model);
            var fresh=game.Page(full,true);
            PlayerViewBoundary.Check(fresh,1,"fixture",3);
            var signal=ReplyFrame.Describe(fresh)!;
            Assert(full=="clear" ? signal.Categories.Length==0 :
                full=="choice" ? signal.HasNonBattleMandatory :
                signal.HasActionableBattlePhase && !signal.HasNonBattleMandatory,"Unusable synthetic wake page.");
            var tmp=Directory.CreateTempSubdirectory("wake-dispatch-");
            try
            {
                var cfg=new ArenaMatchConfig{EmpireCount=2,PlayerSeats=[0,1],EnableTacticalBattles=true,
                    RequireManualBattles=true,RequireModelDecisions=true,MaxParallelLlmCalls=1,
                    MaxSubPhasesPerTurn=3,MaxSameTurnWakeUpWaves=2,MaxTacticalWakeUpWaves=repeated?3:2,
                    TacticalWakeUpRounds=1,PlayerRoundsPerTurn=12,AllowClosingReplyAtLimit=true,
                    AllowClosingReviewAfterRejection=true,
                    RunsOutputDirectory=tmp.FullName,MapDiskSyncMode="Disabled",DefaultModelProfile=new()
                    {BaseUrl="https://offline.invalid/v1",Model="fixture",MaxRetries=1,Stream=false}};
                var rec=new MatchTelemetryRecorder(cfg);rec.UpdateGameMetadata(game.Game());
                var runner=new ArenaMatchRunner(cfg,bridge,provider,new ManualRepository());
                var kind=typeof(ArenaMatchRunner);
                ((Dictionary<int,IncomingDemandProjector>)kind.GetField("_proposalHistory",flags)!.GetValue(runner)!)[1]=new();
                var method=kind.GetMethod("RunSameTurnMandatoryWakeUpWavesAsync",flags)!;
                var state=Activator.CreateInstance(method.GetParameters()[3].ParameterType,true)!;
                FieldInfo Field(string name)=>state.GetType().GetField(name,flags)!;
                T Get<T>(string name)=>(T)Field(name).GetValue(state)!;
                int spent=regular+tactical;
                Field("Waves").SetValue(state,spent);
                Field("RegularWaves").SetValue(state,regular);
                Field("TacticalWaves").SetValue(state,tactical);
                var seats=Get<Dictionary<int,int>>("SeatRegularWaves");
                if(regular!=0)seats.Add(1,regular);
                var history=Get<Dictionary<int,string>>("Last");
                var retries=Get<Dictionary<int,string>>("TacticalRetrySignature");
                var mustEnd=Get<HashSet<int>>("PendingEnd");
                string expected=(pending?"waiting-end|":"")+signal.Signature;
                if(mode=="ready-closing")
                {
                    var final=new EmpireTurnSessionResult{EmpireIndex=1,TotalRounds=12,PromptTokens=80,
                        ClosingReplyAtLimit=true,ClosingReviewRequired=true,FailedToolAttempts=1};
                    state.GetType().GetMethod("AddPending",flags)!.Invoke(state,[cfg,fresh.Meta,final]);
                    Assert(Get<Dictionary<int,ClosingReview>>("Closing").ContainsKey(1),"No closing review prepared.");
                }
                else if(pending)mustEnd.Add(1);
                if(repeated)
                {
                    history.Add(1,mode=="replace"?ReplyFrame.Describe(game.Page(scan,false))!.Signature:expected);
                    if(!delivered && signal.HasActionableBattlePhase)retries.Add(1,expected);
                }
                List<EmpireSummaryDto> roster=[new(){EmpireIndex=1,IsAlive=true}];
                bool held=false,stopped=false,rejected=false;
                int received=0,emptySessions=0;
                try
                {
                    Action<int,int,int> sum=(prompt,output,reasoning)=>{
                        // Only expiry at the barrier returns a session before round one.
                        // Its zero usage reaches the accumulator without a provider call.
                        if(mode=="barrier-expired")
                        {
                            Assert(prompt==0 && output==0 && reasoning==0 && model.Calls==0,
                                "Pre-call expiry reported usage or reached the provider.");
                            emptySessions++;
                            return;
                        }
                        Assert(delivered && prompt==21 && output==9,"Unexpected response accounting.");
                        received++;
                    };
                    var task=(Task<bool>)method.Invoke(runner,[3,roster,rec,state,sum,CancellationToken.None,late])!;
                    Assert(task.GetAwaiter().GetResult()==advanced,"Unexpected turn advance.");
                }
                catch(WakeDispatchStop289){stopped=true;}
                catch(Exception ex) when(ex.GetType().Name=="PlayerInputRequiredException"){held=true;}
                catch(InvalidDataException ex) when(invalid && ex.Message is
                    "Fresh reply selection lost its scope, clock or decision data." or
                    "Unexpected turn in fresh reply selection." or
                    "Seat authority unavailable. No model call." or
                    "Late reply did not match the confirmed turn transition."){rejected=true;}
                bool hold=mode=="retry" || !invalid && !late && !allowed && (full!="clear" || pending);
                if(late)Assert(game.Overviews==2 && game.AuthorityReads==(mode=="barrier-expired"?1:0),
                    "Turn advance was neither detected at the right gate nor rechecked.");
                if(mode=="lost-control")Assert(game.AuthorityReads==1,"First-round control was not checked.");
                Assert(emptySessions==(mode=="barrier-expired"?1:0),"Unexpected count of empty wake sessions.");
                Assert(game.FullReads==1 && game.Posts==0 && model.Calls==(allowed?1:0) && stopped==(allowed && !delivered) &&
                    received==(delivered?1:0) && rejected==invalid && held==hold && mustEnd.Contains(1)==pending,
                    "A stale eligibility reached the provider or lost a live obligation.");
                int r=regular+(allowed && full=="choice"?1:0),t=tactical+(allowed && full=="battle"?1:0);
                Assert(Get<int>("RegularWaves")==r && Get<int>("TacticalWaves")==t &&
                    seats.GetValueOrDefault(1)==r && seats.Keys.All(k=>k==1) && Get<int>("Waves")==spent+(allowed?1:0),
                    "Charged the earlier signal, a skipped player, or an extra wave.");
                if(!allowed)
                    Assert(Get<int>("Waves")==spent && history.ContainsKey(1)==repeated &&
                        (!repeated || history[1]==expected),"A declined live signal spent a wave or replaced prior history.");
                if(delivered)
                    Assert(Get<int>("Waves")==spent+1 && history[1]==expected &&
                        (mode=="retry" ? retries[1]==expected : !retries.ContainsKey(1)),
                        "The consumed retry or turn signature came from the compact scan.");
            }
            finally
            {
                if(tmp.Parent?.FullName!=Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())) ||
                    !tmp.Name.StartsWith("wake-dispatch-",StringComparison.Ordinal) || tmp.LinkTarget!=null)
                    throw new InvalidDataException("Unexpected test directory");
                tmp.Delete(true);
            }
        }

        run("R289 wake dispatch refuses a new battle after tactical exhaustion",()=>Check("choice","battle",0,2,false,false));
        run("R289 wake dispatch refuses a new ordinary choice after ordinary exhaustion",()=>Check("battle","choice",2,0,false,false));
        run("R289 wake dispatch rechecks a used tactical retry on the fresh signature",()=>Check("choice","battle",0,2,true,false));
        run("R289 wake dispatch rechecks a repeated ordinary signature",()=>Check("battle","choice",1,0,true,false));
        run("R289 wake dispatch charges a newly actionable battle on provider failure",()=>Check("choice","battle",0,0,false,true));
        run("R289 wake dispatch charges a new ordinary choice on provider failure",()=>Check("battle","choice",0,0,false,true));
        run("R289 wake dispatch retains unchanged valid and vanished controls",()=>{
            Check("choice","choice",0,0,false,true);
            Check("battle","battle",0,0,false,true);
            Check("choice","clear",0,0,false,false);
        });
        run("R289 wake dispatch binds the existing tactical retry to the full page",()=>
            Check("choice","battle",0,1,true,true,"retry"));
        run("R289 wake dispatch cannot consume a former battle retry for its replacement",()=>
            Check("other-battle","battle",0,1,true,true,"replace"));
        run("R289 wake dispatch retains pending end and rejects a closing review on a ready seat",()=>{
            Check("choice","battle",0,2,true,false,"pending");
            Check("clear","clear",0,0,false,false,"ready-closing");
            Check("choice","clear",0,0,false,false,"ready-pending");
        });
        run("R289 wake dispatch spends no wave on pre-call expiry and still checks the next turn",()=>{
            foreach(string mode in new[]{"pre-expired","barrier-expired","expired-mismatch"})
                Check("choice","battle",0,0,false,false,mode);
        });
        run("R289 wake dispatch rejects stale or partial selections without charging either class",()=>{
            foreach(string fault in new[]{"old-frame","old-time","wrong-turn","incomplete","lost-control"})
                Check("choice","battle",0,0,false,false,fault);
        });
    }
}
