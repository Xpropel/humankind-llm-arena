using HumankindArena.Contracts;
using Grievance=HumankindLLMBridge.GrievanceIdentity;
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
