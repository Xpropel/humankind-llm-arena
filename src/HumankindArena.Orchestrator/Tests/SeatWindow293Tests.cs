using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // No network, player session or provider. Every read is an independent serialization.
    private sealed class SeatFeed293 : HttpMessageHandler
    {
        internal static readonly int[] All=[0,1,2,3];
        internal HashSet<int> Dead=[],Ready=[],Submitted=[];
        internal List<int> Posts=[];
        internal int Overviews,Registers,FullViews;
        internal int Frame=10;
        internal Action<SeatFeed293>? AtOverview,AfterPost;
        internal Action<int,TurnBarrierStatusDto>? AtRegister;
        internal Action<GameOverviewDto>? EditFrame;
        internal bool TimeoutFirst;
        private GameOverviewDto? publication;

        internal GameOverviewDto Sample()
        {
            var g=LifeGame(true);
            g.SandboxFrame=Frame;
            g.NumberOfMajorEmpires=4;
            g.CapturedAtUtc=DateTimeOffset.UtcNow;
            g.WorldWrap=false;
            g.Spectator=new(){AllAiAutoPlay=true};
            g.MajorEmpires=All.Select(i=>new EmpireSummaryDto
                {EmpireIndex=i,IsAlive=!Dead.Contains(i),IsReady=Ready.Contains(i)}).ToList();
            return g;
        }

        internal static void Busy(TurnBarrierStatusDto s)
        {
            s.SnapshotReadable=false;s.SnapshotUnavailableReason="AiApiMutexBusy";
            s.GameId=null!;s.LoadId=null!;s.SandboxFrame=null;s.Turn=null;
            s.ManualBattleWait=null!;s.Empires.Clear();
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        {
            static HttpResponseMessage Ok(object value)=>new(){Content=new StringContent(JsonSerializer.Serialize(value))};
            string path=req.RequestUri!.AbsolutePath;
            Assert(req.Headers.GetValues("X-Arena-Game").Single()=="fixture" &&
                req.Headers.GetValues("X-Arena-Session").Single()=="active","Missing operator scope.");
            if (req.Method==HttpMethod.Get && path=="/api/v1/game/overview")
            {
                ++Overviews;++Frame;AtOverview?.Invoke(this);
                publication=Sample();EditFrame?.Invoke(publication);
                return Ok(publication);
            }
            if (req.Method==HttpMethod.Get && path=="/api/v1/turn-barrier/status")
            {
                var state=LifeState(true);
                state.SnapshotReadable=true;state.SandboxFrame=Frame;
                state.Config.LlmControlledEmpireIndices=All.ToList();
                state.Empires=All.Select(i=>new TurnBarrierEmpireStateDto
                {
                    EmpireIndex=i,IsAlive=!Dead.Contains(i),IsLlmControlled=true,IsEngineReady=Ready.Contains(i),
                    HasSubmittedEndTurnForCurrentTurn=Submitted.Contains(i)
                }).ToList();
                ++Registers;AtRegister?.Invoke(Registers,state);
                return Ok(state);
            }
            int seat=All.Single(i=>path.StartsWith($"/api/v1/empires/{i}/",StringComparison.Ordinal));
            if (req.Method==HttpMethod.Get && path.EndsWith("/human-view",StringComparison.Ordinal))
            {
                bool full=req.RequestUri.Query.Contains("includeHexes=true");
                if (full)FullViews++;
                var view=LifeView();
                if (publication is null) throw new InvalidDataException("Expected a seat publication before the view.");
                view.Meta.SandboxFrame=publication.ReadFrame();
                view.Meta.CapturedAtUtc=publication.CapturedAtUtc;
                view.Meta.EmpireIndex=seat;view.Meta.NumberOfMajorEmpires=4;
                view.Meta.IsAlive=publication.MajorEmpires.Single(e=>e.EmpireIndex==seat).IsAlive;
                view.Meta.IsReady=false;
                view.Map.HexTilesIncluded=full;
                return Ok(view);
            }
            Assert(req.Method==HttpMethod.Post && path.EndsWith("/actions",StringComparison.Ordinal),"Unexpected request.");
            var input=JsonSerializer.Deserialize<GameActionBatchRequest>(await req.Content!.ReadAsStringAsync(ct))!;
            var cmd=input.Commands.Single();
            Assert(cmd.ActionType=="end_turn" && cmd.ActionId==$"choice-{seat}" && input.ExpectedTurn==3 &&
                cmd.Parameters.Count==0,"Wrong decision identity.");
            Posts.Add(seat);Frame++;AfterPost?.Invoke(this);
            bool timeout=TimeoutFirst && Posts.Count==1;
            return Ok(new GameActionBatchResponse
            {
                EmpireIndex=seat,Turn=3,TotalCommands=1,SucceededCount=timeout?0:1,FailedCount=timeout?1:0,
                EmpireMarkedReady=!timeout,Results=[new()
                {
                    ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderType="OrderEmpireReady",Succeeded=!timeout,
                    OrderResponse=timeout?"Timeout":"Valid",PostOrderResponse=timeout?null:"Valid",
                    PostOrderResponseValue=timeout?null:(byte)1,IsTimeout=timeout,
                    OutcomeKind=OrderOutcomeKind.PendingOrUnverified
                }]
            });
        }
    }

    private sealed class SettlingTerminal293(TerminalReplay engine) : DelegatingHandler(engine)
    {
        internal int Reads;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        {
            var reply=await base.SendAsync(req,ct);
            if (req.RequestUri!.AbsolutePath!="/api/v1/game/overview" || ++Reads<3)return reply;
            using var body=reply.Content;
            var g=JsonSerializer.Deserialize<GameOverviewDto>(await body.ReadAsStringAsync(ct))!;
            g.EndGameStatus="EndGame";
            g.SandboxFrame=Reads==3 ? 196 : 197;
            g.CurrentSandboxState=Reads==3?"SandboxState_TurnFinish":"SandboxState_GameOver";
            g.FinalScoreboard=new(){EndGameStatus="EndGame",DefinitionName="fixture",TriggeredConditionType="TurnLimit",
                RankedEmpireIndexes=Reads==3 ? new[]{0,1} : new[]{1,0},FinalFamePerEmpireIndex=new decimal?[]{1,2}};
            reply.Content=new StringContent(JsonSerializer.Serialize(g));
            return reply;
        }
    }

    private static void SeatWindow293Tests(Action<string,Action> run)
    {
        static ArenaMatchConfig Policy()=>new(){EmpireCount=4,PlayerSeats=[0,1,2,3],
            RequireManualBattles=true,EnableTacticalBattles=true,RequireModelDecisions=true,MapDiskSyncMode="Disabled"};
        static BridgeApiClient Client(SeatFeed293 feed,GameOverviewDto frame)
        {
            var bridge=new BridgeApiClient(new HttpClient(feed){BaseAddress=new Uri("http://replay.invalid/")});
            bridge.BindLiveMatch(frame);bridge.BindPlayerTurn(frame.ReadTurn());return bridge;
        }
        static void Blocked(Action call,string? field=null)
        {
            try { call(); }
            catch(Exception ex) when (ex is InvalidDataException || ex.GetType().Name=="PlayerInputRequiredException")
            {
                Assert((field==null || ex.Message.Contains(field,StringComparison.Ordinal)) &&
                    !ex.Message.Contains("private-sentinel",StringComparison.Ordinal),
                    "Missing comparison field or unexpected disclosure.");
                return;
            }
            throw new Exception("Unexpected authority to dispatch.");
        }
        static ArenaMatchRunner.SeatOpening Open(SeatFeed293 feed,bool handoff=false,bool restoring=false)
        {
            var basis=feed.Sample();using var bridge=Client(feed,basis);
            var runner=new ArenaMatchRunner(Policy(),bridge,null!,null!);
            return runner.CaptureSeatOpeningAsync(basis,[0,1,2,3],SeatFeed293.All,handoff,restoring,default)
                .GetAwaiter().GetResult();
        }
        run("R293 seats an ordinary opening uses one complete group and one register",()=>
        {
            var feed=new SeatFeed293();var opened=Open(feed);
            Assert(feed.Overviews==2 && feed.Registers==1 && feed.FullViews==4 && opened.Living.Count==4 &&
                opened.Views.Values.All(v=>v.Meta.SandboxFrame==opened.Game.SandboxFrame),"Unexpected stable opening cost.");
            PlayerControlAudit.Validate(opened.Game,opened.Authority!,opened.Views,SeatFeed293.All,Policy());
        });
        run("R293 seats 4 to 3 to 2 to 1 keeps the sole survivor and the fixed assignments",()=>
        {
            var feed=new SeatFeed293();
            feed.AtOverview=f=>{if(f.Overviews>1)f.Dead.Add(5-f.Overviews);};
            feed.AtRegister=(n,s)=>{if(n<3)s.Empires[3-n].IsAlive=false;};
            var opened=Open(feed);
            Assert(feed.Registers==3 && feed.FullViews==6 && opened.Living.Single().EmpireIndex==0 &&
                opened.Views.Single().Key==0 && opened.Authority!.Config.LlmControlledEmpireIndices.Count==4 &&
                !feed.Posts.Any() && ArenaMatchRunner.IsMatchOngoing(opened.Game.EndGameStatus),
                "Mixed opening generation, changed controller or inferred winner.");
            PlayerControlAudit.Validate(opened.Game,opened.Authority!,opened.Views,SeatFeed293.All,Policy());
        });
        run("R293 seats a busy empty register may only trigger bounded same-load resampling",()=>
        {
            var feed=new SeatFeed293{AtRegister=(n,s)=>{if(n<=2)SeatFeed293.Busy(s);}};
            var opened=Open(feed);
            Assert(feed.Registers==3 && feed.Overviews==4 && feed.FullViews==12 &&
                opened.Game.ReadFrame()==14 && opened.Authority!.SandboxFrame==14 && !feed.Posts.Any(),
                "Busy response authorized a call or combined generations.");
            PlayerControlAudit.Validate(opened.Game,opened.Authority!,opened.Views,SeatFeed293.All,Policy());
            var exhausted=new SeatFeed293{AtRegister=(_,s)=>SeatFeed293.Busy(s)};
            Blocked(()=>Open(exhausted),"SnapshotReadable");
            Assert(exhausted.Registers==3 && exhausted.FullViews==12 && !exhausted.Posts.Any(),"Unbounded busy reads.");
        });
        run("R293 seats busy with a wrong policy or a partial identity is not a retry",()=>
        {
            foreach (var (field,edit) in new (string,Action<TurnBarrierStatusDto>)[]
            {
                ("HoldTurnUntilLlmReady",s=>s.Config.HoldTurnUntilLlmReady=false),
                ("LlmControlledEmpireIndices",s=>s.Config.LlmControlledEmpireIndices=[0,1,1,3]),
                ("RequireManualBattles",s=>s.Config.RequireManualBattles=false),
                ("GameId",s=>s.GameId="private-sentinel"),
                ("Turn",s=>s.Turn=4),
                ("LoadId",s=>s.LoadId="private-sentinel"),
                ("Empires",s=>s.Empires.Add(new(){EmpireIndex=2,IsAlive=false})),
                ("SnapshotUnavailableReason",s=>s.SnapshotUnavailableReason="private-sentinel")
            })
            {
                var feed=new SeatFeed293{AtRegister=(_,s)=>{SeatFeed293.Busy(s);edit(s);}};
                Blocked(()=>Open(feed),field);
                Assert(feed.Registers==1 && !feed.Posts.Any(),"Malformed status retried.");
            }
        });
        run("R293 seats refreshed authority cannot change scope or promote an unverifiable loss",()=>
        {
            foreach(var (field,edit) in new (string,Action<TurnBarrierStatusDto>)[]
            {
                ("LoadId",s=>s.LoadId="private-sentinel"),("GameId",s=>s.GameId="private-sentinel"),
                ("Turn",s=>s.Turn=4),("SandboxFrame",s=>s.SandboxFrame=1),
                ("Empires.EmpireIndex",s=>s.Empires[3].EmpireIndex=2),
                ("Empires.IsLlmControlled",s=>s.Empires[0].IsLlmControlled=false),
                ("ManualBattleWait",s=>s.ManualBattleWait.Enabled=false)
            })
            {
                var feed=new SeatFeed293{AtRegister=(n,s)=>{if(n==1)SeatFeed293.Busy(s);else edit(s);}};
                Blocked(()=>Open(feed),field);
                Assert(feed.Registers==2 && !feed.Posts.Any(),"Changed authority retried.");
            }
            var one=new SeatFeed293{AtRegister=(_,s)=>s.Empires[1].IsAlive=false};
            Blocked(()=>Open(one),"IsAlive");
            Assert(one.Registers==3 && !one.Posts.Any(),"Single-source loss authorized.");
        });
        run("R293 seats a handoff or recovery cannot silently lose a controller",()=>
        {
            foreach(bool handoff in new[]{true,false})
            {
                var feed=new SeatFeed293{AtOverview=f=>f.Dead.Add(3)};
                Blocked(()=>Open(feed,handoff,!handoff),"pinned");
                Assert(feed.Registers==0 && feed.FullViews==0 && !feed.Posts.Any(),"Relaxed a pinned roster.");
            }
        });
        run("R293 seats a terminal signal in the movement window authorizes no player read",()=>
        {
            var feed=new SeatFeed293{EditFrame=g=>g.CurrentSandboxState="SandboxState_GameOver"};
            var stop=Open(feed);
            Assert(stop.Views.Count==0 && stop.Authority==null && feed.Overviews==1 && feed.Registers==0 &&
                !ArenaMatchRunner.IsMatchOngoing(stop.Game.EndGameStatus,stop.Game.CurrentSandboxState) &&
                NativeMatchOutcome.Published(stop.Game)==null,"An empty podium became an opening or a winner.");
        });

        run("R293 seats the runner preserves an unplayed terminal and its later official ranking",()=>
        {
            var tmp=Directory.CreateTempSubdirectory("seat-terminal-");
            try
            {
                var engine=new TerminalReplay(true,false,PodiumClock.Immediate);
                var feed=new SettlingTerminal293(engine);
                using var bridge=new BridgeApiClient(new HttpClient(feed){BaseAddress=new Uri("http://fixture.invalid/")});
                var cfg=new ArenaMatchConfig{PlayerSeats=[0,1],EmpireCount=2,RenderMode="",MaxTurns=90,
                    AutoSaveEveryNTurns=0,RunsOutputDirectory=tmp.FullName,RequireModelDecisions=false};
                var runner=new ArenaMatchRunner(cfg,bridge,null!,new ManualRepository());
                string path=runner.RunMatchAsync(1,true,default).GetAwaiter().GetResult();
                var saved=JsonSerializer.Deserialize<MatchManifestRecord>(
                    File.ReadAllBytes(Path.Combine(path,"match_manifest.json")))!;
                var row=JsonSerializer.Deserialize<TurnMetricLine>(
                    File.ReadAllLines(Path.Combine(path,"turn_metrics.jsonl")).Single())!;
                Assert(saved.ConfirmedGameEnd && saved.GameResult is {FirstPlaceEmpireIndex:1,SandboxFrame:197} &&
                    row.Played==false && row.OpeningFrame==197 && saved.TotalTurnsCompleted==0 &&
                    feed.Reads==4 && engine.OrderRequests==0 && engine.BeforeEndViews==0 && saved.TotalLlmCalls==0,
                    "Movement poll lost the terminal clock or advanced an unplayed player round.");
            }
            finally {tmp.Delete(true);}
        });

        static void Release(SeatFeed293 feed,Action<MatchTelemetryRecorder,GameOverviewDto,ArenaMatchRunner> exercise,
            bool lastMissing=false)
        {
            var tmp=Directory.CreateTempSubdirectory("seat-window-");
            try
            {
                var basis=feed.Sample();
                var cfg=Policy();cfg.RunsOutputDirectory=tmp.FullName;
                using var bridge=Client(feed,basis);
                var runner=new ArenaMatchRunner(cfg,bridge,null!,null!);
                var rec=new MatchTelemetryRecorder(cfg);rec.UpdateGameMetadata(basis);
                foreach(int i in SeatFeed293.All)
                {
                    if (i==3 && lastMissing)continue;
                    ArenaMatchRunner.EndTurnDecision.Save(rec.RunDirectory,
                        new(){Turn=3,GameId="fixture",LoadId="active",EmpireIndex=i},
                        new(){EmpireIndex=i,CalledEndTurnCleanly=true,EndTurnCallId=$"choice-{i}"});
                }
                exercise(rec,basis,runner);
            }
            finally{tmp.Delete(true);}
        }
        static (GameOverviewDto Before,GameOverviewDto? Boundary) Send(MatchTelemetryRecorder rec,
            GameOverviewDto basis,ArenaMatchRunner runner) =>
            runner.ReleaseWithChecksAsync(basis,SeatFeed293.All,rec,default,null,SeatFeed293.All)
                .GetAwaiter().GetResult();
        static bool Claimed(MatchTelemetryRecorder rec,GameOverviewDto g,int seat) =>
            ArenaMatchRunner.EndTurnDecision.Read(rec.RunDirectory,g,seat)!.Attempted(rec.RunDirectory);
        static string LossFile(MatchTelemetryRecorder rec)=>Path.Combine(rec.RunDirectory,"operator_release_losses.jsonl");

        run("R293 seats all survivors post once, including after an ambiguous ticket",()=>
        {
            foreach(bool pending in new[]{false,true})
            {
                var feed=new SeatFeed293{TimeoutFirst=pending};
                Release(feed,(rec,g,runner)=>
                {
                    var result=Send(rec,g,runner);
                    Assert(result.Before==g && result.Boundary==null && feed.Posts.SequenceEqual(SeatFeed293.All) &&
                        feed.Registers==5 && feed.Overviews==0 && SeatFeed293.All.All(i=>Claimed(rec,g,i)),
                        "Stable seats were missed or required an extra full capture.");
                    Blocked(()=>Send(rec,g,runner));
                    Assert(feed.Posts.Count==4 && !File.Exists(LossFile(rec)),"Claimed a previous marker twice.");
                });
            }
        });
        run("R293 seats the whole pending set is verified before the first claim",()=>
        {
            var feed=new SeatFeed293();
            Release(feed,(rec,g,runner)=>
            {
                Blocked(()=>Send(rec,g,runner));
                Assert(feed.Posts.Count==0 && !Claimed(rec,g,0),"Missing final decision allowed the first post.");
            },lastMissing:true);
            Release(feed,(rec,g,runner)=>
            {
                Blocked(()=>runner.ReleaseWithChecksAsync(g,[0,1,1,3],rec,default,null,SeatFeed293.All)
                    .GetAwaiter().GetResult(),"ReleaseSeats");
                Assert(feed.Posts.Count==0 && !Claimed(rec,g,1),"Duplicate pending seat reached dispatch.");
            });
        });
        run("R293 seats a ready transition, consumed decision or replaced marker prevents the next claim",()=>
        {
            foreach(bool submitted in new[]{true,false})
            {
                var feed=new SeatFeed293{AfterPost=f=>{if(f.Posts.Count==1)(submitted?f.Submitted:f.Ready).Add(1);}};
                Release(feed,(rec,g,runner)=>
                {
                    Send(rec,g,runner);
                    Assert(feed.Posts.SequenceEqual(new[]{0,2,3}) && !Claimed(rec,g,1) && !File.Exists(LossFile(rec)),
                        "An already closed seat was posted or mislabelled dead.");
                });
            }
            foreach(bool replacement in new[]{true,false})
            {
                var feed=new SeatFeed293();
                Release(feed,(rec,g,runner)=>
                {
                    feed.AfterPost=f=>
                    {
                        if (replacement)
                            ArenaMatchRunner.EndTurnDecision.Save(rec.RunDirectory,
                                new(){Turn=3,GameId="fixture",LoadId="active",EmpireIndex=1},
                                new(){EmpireIndex=1,CalledEndTurnCleanly=true,EndTurnCallId="new-choice"});
                        else ArenaMatchRunner.EndTurnDecision.Read(rec.RunDirectory,g,1)!.Claim(rec.RunDirectory);
                    };
                    Blocked(()=>Send(rec,g,runner));
                    Assert(feed.Posts.SequenceEqual(new[]{0}) && Claimed(rec,g,1)!=replacement &&
                        !Claimed(rec,g,2),"A competing claim or marker was reused.");
                });
            }
        });
        run("R293 seats a temporarily closed pending player cannot be reopened by a late tick",()=>
        {
            var feed=new SeatFeed293{AtRegister=(n,s)=>{if(n==2)s.Empires[1].IsEngineReady=true;}};
            Release(feed,(rec,g,runner)=>
            {
                Blocked(()=>Send(rec,g,runner),"EarlierReady");
                Assert(feed.Posts.SequenceEqual(new[]{0}) && !Claimed(rec,g,1),"A closed choice was consumed.");
            });
        });
        run("R293 seats death before the first actual claim uses only the original evidence format",()=>
        {
            var feed=new SeatFeed293();
            feed.AtRegister=(n,s)=>{if(n==2){feed.Dead.Add(0);s.Empires[0].IsAlive=false;}};
            Release(feed,(rec,g,runner)=>
            {
                var result=Send(rec,g,runner);
                Assert(!result.Before.MajorEmpires[0].IsAlive && feed.Posts.SequenceEqual(new[]{1,2,3}) &&
                    !Claimed(rec,g,0) && File.ReadAllLines(Path.Combine(rec.RunDirectory,"operator_eliminations.jsonl")).Length==1 &&
                    !File.Exists(LossFile(rec)),"Changed the pre-release clock or claimed the eliminated seat.");
            });
        });
        run("R293 seats late losses are bound to the preceding real post without changing BeforeRelease",()=>
        {
            var feed=new SeatFeed293{AfterPost=f=>{if(f.Posts.Count==1)f.Dead.UnionWith([1,2]);}};
            Release(feed,(rec,g,runner)=>
            {
                var result=Send(rec,g,runner);
                Assert(ReferenceEquals(result.Before,g) && g.MajorEmpires.All(e=>e.IsAlive) &&
                    feed.Posts.SequenceEqual(new[]{0,3}) && !Claimed(rec,g,1) && !Claimed(rec,g,2) &&
                    !File.Exists(Path.Combine(rec.RunDirectory,"operator_eliminations.jsonl")),
                    "Late withdrawal was backdated or posted.");
                var rows=File.ReadAllLines(LossFile(rec));
                var ticket=File.ReadAllLines(Path.Combine(rec.RunDirectory,"action_audit.jsonl"));
                Assert(rows.Length==2 && ticket.Length==2,"Expected two real orders and two separate observations.");
                var first=JsonSerializer.Deserialize<ActionAuditLine>(ticket[0])!;
                foreach(int seat in new[]{1,2})
                {
                    using var doc=JsonDocument.Parse(rows[seat-1]);var o=doc.RootElement;
                    int Index(string name)=>o.GetProperty(name).GetInt32();
                    Assert(Index("Schema")==1 && o.GetProperty("Mode").GetString()=="EliminatedDuringRelease" &&
                        o.GetProperty("RunId").GetString()==rec.RunId && Index("Turn")==3 && Index("Seat")==seat &&
                        o.GetProperty("DecisionId").GetGuid()==ArenaMatchRunner.EndTurnDecision.Read(rec.RunDirectory,g,seat)!.Id &&
                        Index("PreviousSeat")==0 && o.GetProperty("PreviousActionHash").GetString()==first.Hash &&
                        o.EnumerateObject().Count()==28 && o.GetProperty("FirstAlive").GetBoolean() &&
                        o.GetProperty("FirstControlled").GetBoolean() && !o.GetProperty("FirstSubmitted").GetBoolean() &&
                        !o.GetProperty("FirstEngineReady").GetBoolean() && !o.GetProperty("RecheckAlive").GetBoolean() &&
                        o.GetProperty("RecheckControlled").GetBoolean() && !o.GetProperty("RecheckSubmitted").GetBoolean() &&
                        Index("BeforeReleaseFrame")==10 && Index("BeforeReadyBarrierFrame")==10 &&
                        Index("RecheckFrame")>=11 && Index("OverviewFrame")>=Index("RecheckFrame") &&
                        Index("BarrierFrame")>=Index("OverviewFrame") && !o.GetProperty("OverviewAlive").GetBoolean() &&
                        !o.GetProperty("ControlAlive").GetBoolean() && o.GetProperty("Controlled").GetBoolean() &&
                        !o.GetProperty("HasSubmittedEndTurnForCurrentTurn").GetBoolean() &&
                        o.GetProperty("CapturedAtUtc").GetDateTimeOffset()<=o.GetProperty("RecordedAtUtc").GetDateTimeOffset(),
                        "Missing proof of release ordering or identity.");
                }
            });
        });
        run("R293 seats conflicting life, load, policy and clocks cannot waive another order",()=>
        {
            foreach(Action<SeatFeed293> change in new Action<SeatFeed293>[]
            {
                f=>f.EditFrame=g=>g.MajorEmpires[1].IsAlive=true,
                f=>f.EditFrame=g=>g.LoadId="private-sentinel",
                f=>f.EditFrame=g=>g.SandboxFrame=10,
                f=>f.AtRegister=(n,s)=>{if(n>=3)s.Config.HoldTurnUntilLlmReady=false;},
                f=>f.AtRegister=(n,s)=>{if(n>=3)s.LoadId="private-sentinel";},
                f=>f.AtRegister=(n,s)=>{if(n>=3)s.Turn=4;},
                f=>f.AtRegister=(n,s)=>{if(n>=4)s.Empires[1].IsAlive=true;},
                f=>f.AtRegister=(n,s)=>{if(n>=4)s.Empires[1].HasSubmittedEndTurnForCurrentTurn=true;},
                f=>f.AtRegister=(n,s)=>{if(n>=4)s.SandboxFrame=10;}
            })
            {
                var feed=new SeatFeed293{AfterPost=f=>f.Dead.Add(1)};
                change(feed);
                Release(feed,(rec,g,runner)=>
                {
                    Blocked(()=>Send(rec,g,runner));
                    Assert(feed.Posts.SequenceEqual(new[]{0}) && Claimed(rec,g,0) && !Claimed(rec,g,1) &&
                        !File.Exists(LossFile(rec)),"Unconfirmed loss wrote a claim or a waiver.");
                });
            }
        });
        run("R293 seats a terminal observation during withdrawal is returned intact",()=>
        {
            var feed=new SeatFeed293{AfterPost=f=>f.Dead.Add(1),
                EditFrame=g=>g.CurrentSandboxState="SandboxState_GameOver"};
            Release(feed,(rec,g,runner)=>
            {
                var result=Send(rec,g,runner);
                Assert(result.Before==g && result.Boundary?.CurrentSandboxState=="SandboxState_GameOver" &&
                    feed.Posts.SequenceEqual(new[]{0}) && !Claimed(rec,g,1) && !File.Exists(LossFile(rec)),
                    "Terminal signal was lost or counted as an elimination.");
            });
        });
        run("R293 seats only a living current-turn participant may extend the battle wait",()=>
        {
            var v=TacticalView();var watch=new BattleProgressWatch(30,90,160);
            v.Meta.IsAlive=false;
            Assert(!watch.ObserveLiving(10,v,127) && !watch.CanWait(30),"Dead battle opened an extended wait.");
            v.Meta.IsAlive=true;
            Assert(!watch.ObserveLiving(10,v,128) && !watch.ObserveLiving(10,null,127) &&
                watch.ObserveLiving(10,v,127) && watch.CanWait(99),"Living wait lost or crossed turns.");
            v.Meta.IsAlive=false;v.Military.ActiveBattles.Single().CurrentRound++;
            Assert(!watch.ObserveLiving(60,v,127) && !watch.CanWait(101),"Eliminated seat renewed the battle clock.");
        });
    }
}
