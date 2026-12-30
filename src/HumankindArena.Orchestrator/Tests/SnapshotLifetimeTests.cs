using HumankindArena.Contracts;
using Grievance=HumankindLLMBridge.GrievanceIdentity;
using ObserverClock = HumankindLLMBridge.ObserverClock;
using Projection294 = HumankindLLMBridge.ObserverProjection;
using Capture=HumankindLLMBridge.PlayerObservation;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSnapshotLifetimeTests(Action<string, Action> Run)
    {
        RunOperatorSessionWindowCases(Run);
        RunOperatorSessionWiringCases(Run);
        Run("A native grievance follows the exact captured object without sending the hidden entity to its seat",()=>
        {
            Capture Sample(ulong entity,bool known=false)=>Capture.Capture(()=>
            {
                var v=TacticalView();
                if (known)v.Military.OwnArmies.Add(new(){ArmyGuid=entity,OwnerEmpireIndex=1});
                v.Diplomacy.Grievances.Add(Grievance.Bind(v,new GrievanceDto{
                    Index=7,AggrievedEmpireIndex=1,OffenderEmpireIndex=2},entity));
                return v;
            });
            var a=Sample(8765123);
            var row=a.View.Diplomacy.Grievances.Single();
            Assert(row.TargetEntityGuid==null && !System.Text.Json.JsonSerializer.Serialize(row).Contains("8765123") &&
                Grievance.TryTarget(a,1,2,row,out var native) && native==8765123,
                "The private target leaked or was replaced before dispatch.");
            var b=Sample(0);
            var empty=b.View.Diplomacy.Grievances.Single();
            Assert(Grievance.TryTarget(b,1,2,empty,out var actualEmpty) && actualEmpty==0 &&
                !Grievance.TryTarget(b,1,2,row,out _) && !Grievance.TryTarget(a,2,1,row,out _) &&
                !Grievance.TryTarget(a,1,3,row,out _),"The empty native reference was guessed or not scoped.");
            var known=Sample(123456,true).View.Diplomacy.Grievances.Single();
            Assert(known.TargetEntityGuid==123456,"The known target was removed.");
            a.View.Diplomacy.Grievances.Add(known);
            Assert(!Grievance.TryTarget(a,1,2,row,out _),"Ambiguous pool identity was accepted.");
        });
        Run("Host quit is allowed only from a stable idle menu outside active experiments", () =>
        {
            var status = new SessionStatusDto { RuntimeState = "RuntimeState_OutGame", LastSessionAction = "None" };
            Assert(MenuExitPolicy.Allows(status, false) && !MenuExitPolicy.Allows(status, true), "Idle menu / active barrier");
            foreach (var action in new[] { "QuitGameRequested", "NewGameRequested", "LoadSaveRequested",
                                          "OpeningNewGameLobby", "NewGameLaunching", "LeaveGameRequested", "" })
            {
                status.LastSessionAction = action;
                Assert(!MenuExitPolicy.Allows(status, false), "Pending or ambiguous action");
            }
            status.LastSessionAction = "LeavingToOutGame";
            Assert(MenuExitPolicy.Allows(status, false), "Completed return to menu");
            status.SandboxStarted = true;
            Assert(!MenuExitPolicy.Allows(status, false), "Sandbox alive");
            status.SandboxStarted = false;
            status.LoadingScreenVisible = true;
            Assert(!MenuExitPolicy.Allows(status, false), "Loading");
            status.LoadingScreenVisible = false;
            status.RuntimeState = "RuntimeState_InGame";
            Assert(!MenuExitPolicy.Allows(status, false) && !MenuExitPolicy.Allows(null!, false), "Active or absent state");
        });

        Run("A fresh sandbox snapshot cannot establish a responsive Unity main thread or repeat a pending leave", () =>
        {
            Assert(!MenuExitPolicy.Responsive(null) && !MenuExitPolicy.Responsive(-1) &&
                MenuExitPolicy.Responsive(0) && MenuExitPolicy.Responsive(9999) &&
                !MenuExitPolicy.Responsive(10000) && !MenuExitPolicy.Responsive(long.MaxValue),"Unity tick age");
            var s = new SessionStatusDto{LastSessionAction="LeavingToOutGame",SandboxStarted=true};
            Assert(MenuExitPolicy.LeaveInProgress(s),"An exit is still outstanding.");
            s.LastSessionAction="LeaveGameRequested";
            Assert(MenuExitPolicy.LeaveInProgress(s),"A second leave would be queued.");
            s.SandboxStarted=false;
            Assert(!MenuExitPolicy.LeaveInProgress(s),"Completed exit");
        });

        static GameOverviewDto Header(string id) => new()
            { GameId = id, IsInGame = true, Turn = 7, SandboxFrame = 53 };
        static Dictionary<int, EmpireCompleteHumanView> Players(string id)
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 1;
            view.Meta.GameId = id;
            view.Meta.Turn = 7;
            view.Meta.SandboxFrame = 53;
            return new() { [1] = view };
        }

        static SpectatorGodViewDto Grid294(params int[] order)
        {
            var header = Header("synthetic");
            header.WorldWidth = 2;
            header.WorldHeight = 2;
            header.CapturedAtUtc = DateTimeOffset.UnixEpoch;
            var data = new SpectatorGodViewDto { Overview = header };
            foreach (int i in order)
                data.AllGodHexTiles.Add(new() { TileIndex = i, Column = i % 2, Row = i / 2, VisibilityState = "GodOmniscient" });
            return data;
        }

        Run("CompleteMap294 accepts a complete native grid before load assignment and a valid permutation", () =>
        {
            foreach (var trace in new[] { Grid294(0, 1, 2, 3), Grid294(0, 3, 2, 1) })
            {
                var header = trace.Overview;
                trace.DiagnosticsWarnings.Add("GodView.AllActiveBattles: synthetic");
                Assert(!trace.HexTilesIncluded && header.LoadId.Length == 0 &&
                    Projection294.Check(header, trace, true) == trace && trace.HexTilesIncluded,
                    "Map construction depended on a post-publication load or unrelated battle data.");
                header.LoadId = "loaded";
                Assert(Projection294.CanServe(trace, true) && Projection294.CanServe(trace, false) &&
                    HumankindArena.CliHost.LiveMapDatabase.CompleteGodViewGrid(trace, 7),
                    "The full projection and the host archive disagree.");
            }
        });

        Run("CompleteMap294 rejects partial, corrupt and wrongly labeled grid readings", () =>
        {
            Action<SpectatorGodViewDto>[] damage =
            [
                g => g.AllGodHexTiles.Clear(), g => g.AllGodHexTiles.RemoveAt(3),
                g => g.AllGodHexTiles.Add(g.AllGodHexTiles[0]), g => g.AllGodHexTiles = null!,
                g => g.AllGodHexTiles[3] = g.AllGodHexTiles[0], g => g.AllGodHexTiles[0] = g.AllGodHexTiles[3],
                g => g.AllGodHexTiles[2].TileIndex = -1, g => g.AllGodHexTiles[3].TileIndex = 4,
                g => g.AllGodHexTiles[1].Column = 0, g => g.AllGodHexTiles[2].Row = 0,
                g => g.AllGodHexTiles[0].VisibilityState = "LiveVisible", g => g.AllGodHexTiles[2] = null!,
                g => g.Overview.WorldWidth = null, g => g.Overview.WorldHeight = 0,
                g => { g.Overview.WorldWidth = 4; g.Overview.WorldHeight = 1; },
                g => { g.Overview.WorldWidth = int.MaxValue; g.Overview.WorldHeight = int.MaxValue; },
                g => g.DiagnosticsWarnings.Add("GodView.AllTerritories: synthetic"),
                g => g.AllTerritories.Add(null!), g => g.AllCuriosities = null!,
                g => g.AllTerritories.Add(new() { ExploredResourceDeposits = [null!] })
            ];
            foreach (var mutate in damage)
            {
                var broken = Grid294(0, 1, 2, 3);
                mutate(broken);
                Assert(Projection294.Check(broken.Overview, broken, true) == null && !broken.HexTilesIncluded,
                    "An incomplete map became publishable.");
            }
            var marked = Grid294(0, 1, 2);
            marked.HexTilesIncluded = true;
            Assert(Projection294.Check(marked.Overview, marked, true) == null && !Projection294.CanServe(marked, true),
                "A preexisting flag substituted for a complete grid.");
            var valid = Grid294(0, 1, 2, 3);
            Assert(Projection294.Check(Grid294().Overview, valid, true) == null &&
                Projection294.Check(valid.Overview, null!, true) == null, "Different header or absent observation accepted.");
        });

        Run("CompleteMap294 a summary cannot supply a full response or displace the last complete map", () =>
        {
            var prior = Grid294(0, 1, 2, 3);
            var summary = Grid294();
            var broken = Grid294(0, 1, 2);
            prior.Overview.LoadId = summary.Overview.LoadId = broken.Overview.LoadId = "loaded";
            summary.Overview.CapturedAtUtc = prior.Overview.CapturedAtUtc.AddSeconds(1);
            Assert(Projection294.Check(prior.Overview, prior, true) == prior &&
                Projection294.Check(summary.Overview, summary, false) == summary &&
                Projection294.Check(broken.Overview, broken, false) == null &&
                Projection294.Check(broken.Overview, broken, true) == null, "Partial rows escaped in a summary.");
            var fallback = ObserverClock.Cached(true, summary, prior);
            Assert(fallback == prior && Projection294.CanServe(fallback, true) &&
                fallback.Overview.CapturedAtUtc < summary.Overview.CapturedAtUtc &&
                Projection294.CanServe(summary, false) && !Projection294.CanServe(ObserverClock.Cached(true, summary, null!), true),
                "A summary was returned as a full map or the retained clock advanced.");
            summary.Overview.LoadId = "different";
            Assert(!Projection294.CanServe(ObserverClock.Cached(true, summary, prior), true), "A different load supplied a map.");
        });

        Run("CompleteMap294 both builders check before publication and both read paths check the requested shape", () =>
        {
            var single = V065Code("src/HumankindLLMBridge/SnapshotSyncHook.SingleSeat.cs");
            var eager = V065Code("src/HumankindLLMBridge/SnapshotSyncHook.Observer.cs");
            var active = V065Code("src/HumankindLLMBridge/SnapshotSyncHook.cs");
            Assert(single.Contains("return ObserverProjection.Check(overview, built, includeHexes);") &&
                single.Contains("built = BuildObserverProjection(source.Header, source.Seats, includeHexes)") &&
                eager.Contains("BuildObserverProjection(source.Header, source.Seats, includeHexes)") &&
                single.Contains("if (!ObserverProjection.CanServe(current, includeHexes)) return null;") &&
                single.Contains("return ProjectGodView(current, includeHexes,") &&
                active.Contains("ProjectGodView(current, includeHexes,") &&
                !single.Contains("built.AllGodHexTiles.Count > 0"), "A projection bypassed the complete-grid guard.");
        });

        static void CheckObserverClock()
        {
            object game = new(), world = new(), battle = new string('a', 3);
            ObserverClock At(int? turn = 7, int? frame = 53, long pass = 2, long epoch = 11, int? live = 54) =>
                new(game, world, battle, turn, frame, pass, epoch, live);
            var captured = At();
            Assert(captured.SameSample(At()) && At(live:null).SameSample(At(live:null)) &&
                !captured.SameSample(At(turn:8)) && !captured.SameSample(At(frame:54)) &&
                !captured.SameSample(At(pass:3)) && !captured.SameSample(At(epoch:12)) &&
                !captured.SameSample(At(live:55)) && !captured.SameSample(At(live:null)) &&
                !At(turn:null).SameSample(At(turn:null)) && !At(frame:-1).SameSample(At(frame:-1)) &&
                !default(ObserverClock).SameSample(default), "A changed or unreadable clock was reused.");
            Assert(!captured.SameSample(new(new object(), world, battle, 7, 53, 2, 11, 54)) &&
                !captured.SameSample(new(game, new object(), battle, 7, 53, 2, 11, 54)) &&
                !captured.SameSample(new(game, world, new string('a', 3), 7, 53, 2, 11, 54)) &&
                !captured.SameSample(new(game, world, null!, 7, 53, 2, 11, 54)),
                "A replaced game, world or equal-valued battle object escaped detection.");
            var empty = new ObserverClock(game, world, null!, 7, 53, 2, 11, 54);
            Assert(empty.SameSample(empty) && !empty.SameSample(captured),
                "A stable empty battle source was rejected or its replacement went unnoticed.");

            var scope = new MatchSnapshotLifetime("observer");
            var start = DateTimeOffset.UnixEpoch.AddDays(1);
            var header = Header(scope.GameId);
            header.CapturedAtUtc = start;
            header.MajorEmpires.Add(new() { EmpireIndex = 0, IsAlive = false });
            header.MajorEmpires.Add(new() { EmpireIndex = 1, IsAlive = true });
            EmpireCompleteHumanView Seat(int seat, int delta) => new()
            {
                Meta = new()
                {
                    EmpireIndex = seat, IsAlive = seat == 1, GameId = scope.GameId, LoadId = scope.LoadId,
                    Turn = 7, SandboxFrame = 53, CapturedAtUtc = start.AddTicks(delta)
                }
            };
            var all = new Dictionary<int, EmpireCompleteHumanView> { [0] = Seat(0, 1), [1] = Seat(1, 2) };
            Assert(scope.TryComplete(scope.BeginCapture(), scope.Request(), scope.GameId, 7, 53, header, all) &&
                captured.Covers(header, all), "A complete publication including an eliminated seat must remain usable.");

            var rolling = new Dictionary<int, EmpireCompleteHumanView>(all);
            for (int i = 1; i <= 64; i++)
            {
                rolling[1] = Seat(1, i);
                Assert(!captured.Covers(header, rolling) && captured.Covers(header, all),
                    "A same-frame seat refresh crossed into the observer input or invalidated the complete batch.");
            }
            rolling.Clear();
            Assert(!captured.Covers(header, rolling) && captured.Covers(header, all), "Seat eviction mutated the batch.");
            rolling.Add(1, all[1]);
            Assert(!captured.Covers(header, rolling), "A missing seat was silently omitted.");
            header.MajorEmpires[0].EmpireIndex = 1;
            Assert(!captured.Covers(header, all), "A duplicate summary was counted as two seats.");
            header.MajorEmpires[0].EmpireIndex = 0;
            foreach (var mutate in new Action<TurnMetaAndVictoryState>[]
            {
                m => m.EmpireIndex = 0, m => m.GameId = "other", m => m.LoadId = "other",
                m => m.Turn++, m => m.SandboxFrame++, m => m.CapturedAtUtc = default
            })
            {
                var replacement = Seat(1, 0);
                mutate(replacement.Meta);
                rolling[0] = all[0];
                rolling[1] = replacement;
                Assert(!captured.Covers(header, rolling), "A mismatched player record entered a full projection.");
            }
            var retained = new SpectatorGodViewDto { Overview = header, HexTilesIncluded = true };
            var newer = Header(scope.GameId);
            newer.CapturedAtUtc = start.AddTicks(100);
            newer.MajorEmpires.AddRange(header.MajorEmpires);
            var next = new Dictionary<int, EmpireCompleteHumanView> { [0] = Seat(0, 99), [1] = Seat(1, 99) };
            Assert(scope.TryComplete(scope.BeginCapture(), scope.Request(), scope.GameId, 7, 53, newer, next) &&
                captured.Covers(newer, next) && !captured.Covers(newer, all) && !captured.Covers(header, next),
                "Two all-seat publications within the same frame were interchangeable.");
            var summary = new SpectatorGodViewDto { Overview = newer };
            Assert(ObserverClock.Cached(false, summary, retained) == summary &&
                ObserverClock.Cached(true, summary, retained) == retained && retained.Overview.CapturedAtUtc == start &&
                ObserverClock.Cached(true, summary, null!) == summary && ObserverClock.Cached(true, null!, null!) == null,
                "A summary displaced the full observer cache or changed its original timestamp.");
            var complete = new SpectatorGodViewDto { Overview = newer, HexTilesIncluded = true };
            Assert(ObserverClock.Cached(true, complete, retained) == complete, "A new complete observation lost priority.");
            newer.LoadId = new MatchSnapshotLifetime(scope.GameId).LoadId;
            Assert(ObserverClock.Cached(true, summary, retained) == summary, "An old load supplied its full map.");
            newer.LoadId = scope.LoadId;
            newer.GameId = "another";
            Assert(ObserverClock.Cached(true, summary, retained) == summary, "An old game supplied its full map.");
        }

        static void CheckObserverWiring()
        {
            var root = "src/HumankindLLMBridge/";
            var sync = V065Code(root + "SnapshotSyncHook.cs");
            var single = V065Code(root + "SnapshotSyncHook.SingleSeat.cs");
            var observer = V065Code(root + "SnapshotSyncHook.Observer.cs");
            var late = V065Code(root + "SnapshotSyncHook.LateUpdate.cs");
            var lazy = single[single.IndexOf("private static SpectatorGodViewDto BuildGodViewOnDemand(", StringComparison.Ordinal)..
                single.IndexOf("private static SpectatorGodViewDto ProjectGodView(", StringComparison.Ordinal)];
            var build = lazy.IndexOf("BuildObserverProjection(source.Header, source.Seats", StringComparison.Ordinal);
            var commit = lazy.IndexOf("return PublishGodViewLocked(", StringComparison.Ordinal);
            const string bound = "CurrentObserverLocked(scope, source)";
            var acquire = lazy.IndexOf("Monitor.TryEnter", StringComparison.Ordinal);
            Assert(acquire > 0 && build > acquire && commit > build &&
                !lazy.Contains("_cachedFullViews") && !lazy.Contains("_lastObserverFullViews") &&
                !lazy.Contains("return built;") && lazy[acquire..build].Contains(bound) && lazy[build..commit].Contains(bound) &&
                lazy[build..commit].Contains("ReferenceEquals(mutex, SandboxAccess.GetAiApiMutex())") &&
                lazy[commit..].Contains("Monitor.Exit(mutex)") && lazy[commit..].Contains("FlushDeferredSessionResetsIfUnlocked"),
                "The lazy builder must validate both sides of the engine read and release the mutex before cleanup.");
            Assert(sync.Contains("new ObserverSource(overview, views, observerClock)") &&
                sync.Contains("if (observerHexes.HasValue) source = PrepareObserver(") &&
                sync.IndexOf("scope.TryComplete(", StringComparison.Ordinal) <
                    sync.IndexOf("PublishObserverSourceLocked(scope, source, prepared)", StringComparison.Ordinal) &&
                sync.Contains("_lastFullObserverGodView = null;") &&
                single.Split("if (_cachedOverviewStale) DropObserverSourceLocked();").Length == 3 &&
                observer.Contains("ReferenceEquals(source, _observerSource)") &&
                observer.Contains("ReferenceEquals(source.Header, _cachedOverview)") &&
                observer.Contains("_cachedOverviewSeq > Volatile.Read(ref _invalidationEpoch)") &&
                late.Contains("Interlocked.Increment(ref _observerResyncs)"),
                "The watcher lost its complete source, scope, invalidation or resynchronization boundary.");
            Assert(observer.Contains("request.Generation > generation") && observer.Contains("!Monitor.IsEntered(mutex)") &&
                observer.Contains("finally { lock (RefreshGate) ObserverRequests.Remove(request); }") &&
                observer.Contains("request.Generation <= scope.Completed") &&
                observer.Contains("if (source != null && prepared != null && source.Clock.Covers(") &&
                observer.Contains("AreSnapshotsSyncedForLiveFrame(game.SandboxFrame, live,") &&
                !observer.Contains("Monitor.TryEnter") && !observer.Contains("Monitor.Wait") &&
                !observer.Contains("ExtractEmpireHumanView") && !observer.Contains("PlayerObservation.NextSequence"),
                "A passive observer introduced an engine wait, a player read or an unbounded request.");
        }

        Run("Native and local battle indices remain distinct under the default and archive serializers", () =>
        {
            var battle = new BattleCompleteState { ViewerBattleSlot=0 };
            var army = new ArmyCompleteState { ViewerBattleSlot=0 };
            var siege = new SiegeSummaryDto { ViewerBattleSlot=0 };
            string text=System.Text.Json.JsonSerializer.Serialize(new {battle,army,siege},PlayerArchiveJson.Write);
            Assert(!text.Contains("\"BattleIndex\":") && text.Split("\"ViewerBattleSlot\":0").Length==4 &&
                text.Split("\"NativeBattleIndex\":null").Length==4, "Archive exposed an alias or lost a true zero.");
            var old=System.Text.Json.JsonSerializer.Deserialize<BattleCompleteState>("{\"BattleIndex\":2}");
            Assert(old!=null && old.ViewerBattleSlot==null && old.NativeBattleIndex==null,
                "A legacy alias silently promoted an unscoped slot.");
            static void RoundTrip<T>(T value) where T:class
            {
                var plain=System.Text.Json.JsonSerializer.Serialize(value);
                Assert(!plain.Contains("\"BattleIndex\":"),"A computed index alias was serialized.");
                var copy=System.Text.Json.JsonSerializer.Deserialize<T>(plain);
                Assert(copy!=null && System.Text.Json.JsonSerializer.Serialize(copy)==plain,"A native slot mutated the viewer slot.");
                foreach(var raw in new[] { "{\"BattleIndex\":3,\"ViewerBattleSlot\":null,\"NativeBattleIndex\":3}",
                    "{\"ViewerBattleSlot\":null,\"NativeBattleIndex\":3,\"BattleIndex\":3}" })
                {
                    var item=System.Text.Json.JsonSerializer.Deserialize<T>(raw);
                    var json=System.Text.Json.JsonSerializer.Serialize(item);
                    Assert(json.Contains("\"ViewerBattleSlot\":null") && json.Contains("\"NativeBattleIndex\":3"),
                        "Property order changed the identity scope.");
                }
            }
            RoundTrip(new BattleCompleteState{NativeBattleIndex=3});
            RoundTrip(new SiegeSummaryDto{NativeBattleIndex=3});
            RoundTrip(new ArmyCompleteState{NativeBattleIndex=3});
        });

        Run("Unity battle observations keep exact identities across GC and concurrent publications without exposing them", () =>
        {
            const ulong privateId=7359273816UL;
            var shared=new BattleReportUnitDto{EmpireIndex=7,TileIndex=12,DefinitionName="unit"};
            var sibling=new BattleReportUnitDto{EmpireIndex=7,TileIndex=12,DefinitionName="unit"};
            Capture? nested=null;
            var initial=Capture.Capture(() =>
            {
                Capture.Remember(shared,privateId);
                nested=Capture.Capture(() => {Capture.Remember(sibling,privateId+1); return new();});
                var view=new EmpireCompleteHumanView();
                view.Military.ActiveBattles.Add(new(){Report=new(){Units={shared}}});
                return view;
            });
            Parallel.For(0,32,i=>
            {
                var id=(ulong)i+1;
                var newer=Capture.Capture(() => { Capture.Remember(shared,id); return new(); });
                Assert(newer.TryRead(shared,out var current) && current==id && !newer.TryRead(sibling,out _),
                    "Other seat or generation accepted.");
            });
            GC.Collect();
            Assert(initial.TryRead(shared,out var old) && old==privateId && !initial.TryRead(sibling,out _) &&
                nested!.TryRead(sibling,out var current) && current==privateId+1 && !nested.TryRead(shared,out _),
                "Identity lost or moved to the wrong view.");
            Assert(!System.Text.Json.JsonSerializer.Serialize(initial.View).Contains(privateId.ToString()) &&
                System.Text.Json.JsonSerializer.Serialize(initial)=="{}", "Private contact leaked into serialization.");
            try { Capture.Capture(()=>throw new IOException()); } catch (IOException) { }
            bool outside=false;
            try { Capture.Remember(shared,999); } catch (InvalidOperationException) { outside=true; }
            Assert(outside,"Failed extraction retained a binding context.");
        });

        Run("T356 invalidating HTTP views never interrupts the battle candidate or revives an old load", () =>
        {
            var scope=new MatchSnapshotLifetime("A");
            var views=Players("A");var expected=views[1];
            Assert(scope.TryComplete(scope.BeginCapture(),scope.Request(),"A",7,53,Header("A"),views),
                "Test setup did not publish.");
            var candidates=new HumankindLLMBridge.BattleWaitPublication(scope,7,53,views);
            views.Clear();
            Parallel.For(0,2000,i=>
            {
                if (candidates.Candidate(scope,1)!=expected || candidates.Candidate(scope,0)!=null)
                    throw new InvalidOperationException("Cache invalidation or wrong seat.");
            });
            var reloaded=new MatchSnapshotLifetime("A");
            Assert(candidates.Candidate(reloaded,1)==null && candidates.Candidate(scope,-1)==null,
                "Same save or wrong seat received a candidate.");
            expected.Meta.SandboxFrame++;
            Assert(candidates.Candidate(scope,1)==null,"Mixed frame accepted.");
            expected.Meta.SandboxFrame--;expected.Meta.Turn++;
            Assert(candidates.Candidate(scope,1)==null,"Mixed turn accepted.");
            expected.Meta.Turn--;expected.Meta.EmpireIndex=0;
            Assert(candidates.Candidate(scope,1)==null,"Wrong viewer was retained.");
            expected.Meta.EmpireIndex=1;expected.Meta.LoadId=reloaded.LoadId;
            Assert(candidates.Candidate(scope,1)==null,"Crossed sessions.");
            expected.Meta.LoadId=scope.LoadId;
            scope.Close();
            Assert(candidates.Candidate(scope,1)==null,"Closed scope supplied a decision.");
        });

        Run("Simulation thread obtains only published battle candidates, never a cached wait decision",()=>
        {
            CheckObserverWiring();
            var src=V065Code("src/HumankindLLMBridge/SnapshotSyncHook.cs");
            var helper=src[src.IndexOf("internal static EmpireCompleteHumanView PublishedForBattleWait",StringComparison.Ordinal)..
                src.IndexOf("internal static PlayerObservation Player(",StringComparison.Ordinal)];
            var guards=V065Code("src/HumankindLLMBridge/ManualBattleWait.cs");
            Assert(helper.Contains("_battleWaitPublication?.Candidate") && !helper.Contains("RefreshGate") &&
                !helper.Contains("_cachedFullViews") && src.Contains("volatile BattleWaitPublication") &&
                src.IndexOf("scope.TryComplete(",StringComparison.Ordinal)<src.IndexOf("new BattleWaitPublication(",StringComparison.Ordinal) &&
                guards.Contains("BattleReportL1Reader.WaitingForLiveParticipant") &&
                guards.Contains("LlmTurnBarrierController.ReservedTacticalWait") &&
                guards.Contains("failed=true;"),"Snapshot publication, native eligibility or failure evidence lost.");
        });

        Run("Snapshot lifecycle / shutdown and same-turn reload invalidate in-flight work and private histories", () =>
        {
            var old = new MatchSnapshotLifetime("save-A");
            long wait = old.Request();
            long serial = old.BeginCapture();
            var timeline = new ViewerNotificationTimeline();
            timeline.GetFirstSeenTurn(old.CacheKey, 1, 108, 2);
            old.Close();
            var loaded = new MatchSnapshotLifetime("save-A");
            Assert(!old.Matches("save-A") && loaded.Matches("save-A") && !loaded.Matches("save-B") &&
                   old.CacheKey != loaded.CacheKey && old.GameId == loaded.GameId,
                   "The engine save id is stable, the in-memory cache lifetime is not.");
            Assert(!old.TryComplete(serial, wait, "save-A", 7, 53, Header("save-A"), Players("save-A")) &&
                   loaded.Completed == 0, "Late work cannot satisfy a request after a reload.");
            Assert(timeline.GetFirstSeenTurn(loaded.CacheKey, 1, 108, 7) == 7,
                   "The same save, seat and notification id must start a new first-seen history.");
        });

        Run("Snapshot lifecycle / mixed games, empires and frames cannot publish", () =>
        {
            CheckObserverClock();
            var scope = new MatchSnapshotLifetime("A");
            long request = scope.Request();
            long serial = scope.BeginCapture();
            var players = Players("A");
            bool Accept(string id) => scope.TryComplete(serial, request, id, 7, 53, Header("A"), players);
            Assert(!Accept("B") && !Accept(""), "Changed and missing match identity must fail closed.");
            players[1].Meta.GameId = "B";
            Assert(!Accept("A"), "Wrong player game id.");
            players[1].Meta.GameId = "A";
            players[1].Meta.EmpireIndex = 2;
            Assert(!Accept("A"), "Wrong seat.");
            players[1].Meta.EmpireIndex = 1;
            players[1].Meta.SandboxFrame++;
            Assert(!Accept("A") && scope.Completed == 0, "Mixed frames must keep the request pending.");
            players[1].Meta.SandboxFrame--;
            Assert(Accept("A") && scope.Completed == request, "A coherent retry should publish.");
        });

        Run("Snapshot lifecycle / later requests and out-of-order fallback captures", () =>
        {
            var scope = new MatchSnapshotLifetime("A");
            long before = scope.Request();
            long first = scope.BeginCapture();
            long after = scope.Request();
            bool Publish(long serial, long generation) =>
                scope.TryComplete(serial, generation, "A", 7, 53, Header("A"), Players("A"));
            Assert(Publish(first, before) && scope.Completed < after,
                "Earlier work cannot satisfy a request made during the capture.");
            long fallback = scope.BeginCapture();
            long sync = scope.BeginCapture();
            Assert(Publish(sync, after) && !Publish(fallback, after) && scope.Completed == after,
                "A late mutex fallback cannot overwrite a newer synchronization pass.");
        });
    }
}
