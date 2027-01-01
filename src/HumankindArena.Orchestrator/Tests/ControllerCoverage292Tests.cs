using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Use the existing terminal fixture. All seats start ready so the real runner
    // reaches its controller decisions without a model, an order or a socket.
    private sealed class ControllerReplay292(TerminalReplay engine):DelegatingHandler(engine)
    {
        internal int Overviews,Registrations,Checks;
        internal int[] Controllers=[0,1];
        internal int Survivor=-1;
        internal Action<JsonObject>? Opening,Current,Barrier;
        internal bool Pause;
        internal string Root="";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            string path=request.RequestUri!.AbsolutePath;
            var response=await base.SendAsync(request,ct);
            if (path is not ("/api/v1/game/overview" or "/api/v1/turn-barrier/config" or "/api/v1/turn-barrier/status"))
                return response;
            using var body=response.Content;
            var data=JsonNode.Parse(await body.ReadAsStringAsync(ct))!.AsObject();
            if (path=="/api/v1/game/overview")
            {
                if (++Overviews==1)
                {
                    data["SandboxFrame"]=194;
                    Opening?.Invoke(data);
                }
                else
                {
                    foreach(var row in data["MajorEmpires"]!.AsArray())
                        row!["IsAlive"]=row!["EmpireIndex"]!.GetValue<int>()==Survivor;
                    if (Pause && data["Turn"]!.GetValue<int>()==76)
                    {
                        data["EndGameStatus"]="NotEnded";
                        data["CurrentSandboxState"]="SandboxState_TurnMain";
                        data["FinalScoreboard"]=null;
                        File.WriteAllText(Path.Combine(Directory.GetDirectories(Root).Single(),"pause_after_turn.flag"),"");
                    }
                    Current?.Invoke(data);
                }
            }
            else
            {
                bool check=path.EndsWith("/status",StringComparison.Ordinal);
                data["Config"]!["LlmControlledEmpireIndices"]=JsonSerializer.SerializeToNode(Controllers);
                foreach (var row in data["Empires"]!.AsArray())
                {
                    int seat=row!["EmpireIndex"]!.GetValue<int>();
                    row!["IsLlmControlled"]=Controllers.Contains(seat);
                    if (check)row!["IsAlive"]=seat==Survivor;
                }
                if (check){Checks++;Barrier?.Invoke(data);}
                else Registrations++;
            }
            response.Content=new StringContent(data.ToJsonString());
            return response;
        }
    }

    private static void ControllerCoverage292Tests(Action<string,Action> run)
    {
        SurvivorBoundary312Tests(run);
        TrialReentry314Tests(run);
        static void Replay(string expected,Action<ControllerReplay292>? setup=null,
            int[]? requested=null,int limit=2,bool ended=false,int last=90)
        {
            var temp=Directory.CreateTempSubdirectory("seat-coverage-");
            try
            {
                var engine=new TerminalReplay(true,false,PodiumClock.Immediate);
                var feed=new ControllerReplay292(engine){Root=temp.FullName};
                setup?.Invoke(feed);
                var config=new ArenaMatchConfig{PlayerSeats=requested,EmpireCount=limit,RenderMode="",MaxTurns=last,
                    AutoSaveEveryNTurns=0,RunsOutputDirectory=temp.FullName,RequireModelDecisions=false};
                using var bridge=new BridgeApiClient(new HttpClient(feed){BaseAddress=new Uri("http://fixture.invalid/")});
                var runner=new ArenaMatchRunner(config,bridge,null!,new ManualRepository()){TurnAdvancePollIntervalMs=0};
                string path;
                try { path=runner.RunMatchAsync(1,true,default).GetAwaiter().GetResult(); }
                catch (InvalidDataException) when(expected=="Preflight")
                {
                    Assert(feed.Registrations==0 && engine.OrderRequests==0 && !temp.EnumerateFileSystemInfos().Any(),
                        "Incomplete selection reached the recorder or the barrier.");
                    return;
                }
                var saved=JsonSerializer.Deserialize<MatchManifestRecord>(File.ReadAllBytes(Path.Combine(path,"match_manifest.json")))!;
                Assert(saved.Status==expected && saved.ConfirmedGameEnd==ended && (saved.GameResult!=null)==ended &&
                    saved.TotalLlmCalls==0 && saved.TotalCommandsExecuted==0 && engine.OrderRequests==0,
                    "Unexpected roster outcome: "+saved.Status+" "+saved.CompletionReason);
                if (ended)Assert(saved.GameResult!.FirstPlaceEmpireIndex==1,"Seat life changed the native ranking.");
                if (feed.Survivor==0 && (ended || feed.Pause))
                    Assert(saved.TotalTurnsCompleted==1 && engine.BeforeEndViews>0,"The sole remaining controller was skipped.");
                else Assert(engine.BeforeEndViews==0 && saved.TotalTurnsCompleted==0,"Unexpected player access or turn credit.");
                if (expected=="Completed" && !ended && last>=75)
                    Assert(feed.Checks==1 && saved.CompletionReason=="No alive LLM-controlled empires remaining.",
                        "Controller exhaustion lacked a current barrier check.");
                if ((ended && feed.Survivor<0) || last<75)
                    Assert(feed.Checks==0,"A terminal or capped observation requested a loss check.");
                if (expected=="Failed")
                    Assert(feed.Barrier!=null ? feed.Checks>0 : feed.Checks==0,
                        "Wrong order between roster validation and loss verification.");
            }
            finally { temp.Delete(true); }
        }

        run("R292 coverage incomplete opening cannot shrink the selected controller list",()=>
        {
            foreach (Action<JsonObject> edit in new Action<JsonObject>[]
            {
                o=>o["MajorEmpires"]!.AsArray().RemoveAt(1),o=>o["MajorEmpires"]=null,
                o=>o["MajorEmpires"]![1]!.AsObject().Remove("IsAlive"),
                o=>o["MajorEmpires"]![0]!.AsObject().Remove("EmpireIndex"),
                o=>o["MajorEmpires"]![0]!["EmpireIndex"]=1,
                o=>o["NumberOfMajorEmpires"]=3,
                o=>o["numberofmajorempires"]=2,
                o=>o.Remove("NumberOfMajorEmpires")
            })Replay("Preflight",f=>f.Opening=edit);
        });
        run("R292 coverage incomplete or redefined seats never mean every player died",()=>
        {
            foreach (Action<JsonObject> edit in new Action<JsonObject>[]
            {
                o=>o.Remove("MajorEmpires"),o=>o["MajorEmpires"]!.AsArray().Clear(),
                o=>o["MajorEmpires"]!.AsArray().RemoveAt(0),o=>o["MajorEmpires"]![1]=null,
                o=>o["MajorEmpires"]![1]!["EmpireIndex"]=0,o=>o["MajorEmpires"]![1]!["EmpireIndex"]=2,
                o=>o["MajorEmpires"]![1]!["EmpireIndex"]=-1,o=>o["MajorEmpires"]![1]!.AsObject().Remove("IsAlive"),
                o=>o["SandboxFrame"]=null,o=>o["NumberOfMajorEmpires"]=null,o=>o["NumberOfMajorEmpires"]=0,
                o=>{o["MajorEmpires"]!.AsArray().RemoveAt(1);o["NumberOfMajorEmpires"]=1;},
                o=>o["numberofmajorempires"]=2
            })Replay("Failed",f=>f.Current=edit);
            Replay("Failed",f=>{f.Survivor=0;f.Current=o=>o["MajorEmpires"]!.AsArray().RemoveAt(1);});
        });
        run("R292 coverage a lost controller needs a complete current barrier and matching authority",()=>
        {
            foreach (Action<JsonObject> edit in new Action<JsonObject>[]
            {
                o=>o["Empires"]!.AsArray().RemoveAt(1),o=>o["Empires"]![1]!["EmpireIndex"]=0,
                o=>o["Empires"]![1]!["IsAlive"]=true,o=>o["Empires"]![1]!["IsLlmControlled"]=false,
                o=>o["Empires"]![1]!.AsObject().Remove("IsLlmControlled"),
                o=>o["Config"]!["LlmControlledEmpireIndices"]=new JsonArray(0,2),
                o=>o["Config"]!["LlmControlledEmpireIndices"]=new JsonArray(0,0),
                o=>o["Config"]!["LlmControlledEmpireIndices"]=new JsonArray(0),
                o=>o["Config"]!["HoldTurnUntilLlmReady"]=false,o=>o["SnapshotReadable"]=false,
                o=>o["SnapshotUnavailableReason"]="Unavailable",o=>o["SandboxFrame"]=194,
                o=>o["Turn"]=76,o=>o["GameId"]="different",o=>o["LoadId"]="different"
            })Replay("Failed",f=>f.Barrier=edit);
            Replay("Failed",f=>{f.Controllers=[0];f.Survivor=1;f.Barrier=o=>o["Empires"]![1]!["IsLlmControlled"]=true;},[0]);
            Replay("Failed",f=>{f.Controllers=[0];f.Survivor=1;f.Barrier=o=>o["Empires"]![1]!["IsAlive"]=false;},[0]);
        });
        run("R292 coverage complete loss is orderly without a podium or a synthetic turn",()=>
        {
            Replay("Completed");
            Replay("Completed",f=>f.Barrier=o=>
            {
                o.Remove("SnapshotReadable");
                var rows=o["Empires"]!.AsArray();
                var first=rows[0];rows.RemoveAt(0);rows.Add(first);
            });
        });
        run("R292 coverage fixed and limited controllers do not recruit native survivors",()=>
        {
            static void Lost(ControllerReplay292 f){f.Controllers=[0];f.Survivor=1;}
            Replay("Completed",Lost,[0]);
            Replay("Completed",Lost,limit:1);
            Replay("Completed",f=>{f.Controllers=[0];f.Opening=o=>o["MajorEmpires"]![1]!["IsAlive"]=false;},[1,0]);
            Replay("Failed",f=>{Lost(f);f.Opening=o=>o["MajorEmpires"]![1]!["IsAlive"]=false;f.Barrier=_=>{};},[1,0]);
        });
        run("R292 coverage one survivor still plays and the requested boundary pause still wins",()=>
        {
            Replay("Completed",f=>f.Survivor=0,ended:true);
            Replay("Paused",f=>{f.Survivor=0;f.Pause=true;});
        });
        run("R292 coverage the official terminal and configured cap precede exhaustion",()=>
        {
            Replay("Completed",f=>f.Current=o=>
            {
                o["EndGameStatus"]="EndGame";o["CurrentSandboxState"]="SandboxState_GameOver";
                o["FinalScoreboard"]=JsonSerializer.SerializeToNode(new {EndGameStatus="EndGame",DefinitionName="fixture",
                    TriggeredConditionType="TurnLimit",RankedEmpireIndexes=new[]{1,0},FinalFamePerEmpireIndex=new[]{0,1}});
            },ended:true);
            Replay("Completed",last:74);
        });
    }
}
