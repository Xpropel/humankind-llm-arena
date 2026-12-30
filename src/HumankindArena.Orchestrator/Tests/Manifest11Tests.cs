using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void Manifest11Tests(Action<string,Action> run)
    {
        MapArchive294Tests(run);
        RunParityObservation294Tests(run);
        static void WithFiles(Action<string,string> f)
        {
            var root=Directory.CreateTempSubdirectory("manifest-test-");
            try
            {
                var path=Path.Combine(root.FullName,"match_manifest.json");
                var tmp=Path.Combine(root.FullName,".draft.tmp");
                File.WriteAllText(path,"{\"step\":1}");File.WriteAllText(tmp,"{\"step\":2}");
                f(path,tmp);
            }
            finally{root.Delete(true);}
        }

        run("Manifest11 retries only the same completed draft on Windows sharing, locking and replace denial",()=>WithFiles((path,tmp)=>
        {
            int moves=0;
            var waits=new List<int>();
            var old=File.ReadAllBytes(path);var next=File.ReadAllBytes(tmp);
            ManifestFile.Publish(tmp,path,true,()=>
            {
                Assert(old.SequenceEqual(File.ReadAllBytes(path)) && next.SequenceEqual(File.ReadAllBytes(tmp)),
                    "Writer changed the old manifest or rewrote the draft.");
                switch(++moves)
                {
                    case 1:throw new UnauthorizedAccessException();
                    case 2:throw new IOException("busy",unchecked((int)0x80070020));
                    case 3:throw new IOException("locked",unchecked((int)0x80070021));
                    case 4:throw new IOException("denied",unchecked((int)0x80070005));
                    default:File.Move(tmp,path,true);break;
                }
            },waits.Add);
            Assert(moves==5 && waits.SequenceEqual(new[]{10,20,40,80}) && !File.Exists(tmp) &&
                next.SequenceEqual(File.ReadAllBytes(path)),"Incomplete or duplicated publication.");
        }));

        run("Manifest11 permanent permission failure leaves the previous checkpoint and reports the original error",()=>WithFiles((path,tmp)=>
        {
            var blocked=new UnauthorizedAccessException();
            int moves=0,waited=0;
            try { ManifestFile.Publish(tmp,path,true,()=>{moves++;throw blocked;},d=>waited+=d); }
            catch(UnauthorizedAccessException e) when(ReferenceEquals(e,blocked))
            {
                Assert(moves==9 && waited==2550 && ManifestFile.ReadText(path)=="{\"step\":1}" &&
                    File.Exists(tmp),"Missing checkpoint or unbounded retry.");
                return;
            }
            throw new InvalidOperationException("Suppressed persistent denial.");
        }));

        run("Manifest11 readonly, missing, directory, wrong HRESULT, non-Windows and non-manifest denials fail immediately",()=>WithFiles((path,tmp)=>
        {
            void Once(Exception error,string location,bool windows=true)
            {
                int attempts=0;
                try { ManifestFile.Publish(tmp,location,windows,()=>{attempts++;throw error;},_=>throw new Exception("Unexpected retry.")); }
                catch(Exception e) when(ReferenceEquals(e,error) && attempts==1){return;}
                throw new Exception("Hard failure disappeared.");
            }
            var denied=new UnauthorizedAccessException();
            Once(denied,path,false);
            Once(new IOException("other facility",unchecked((int)0x80130020)),path);
            Once(new IOException("disk full",unchecked((int)0x80070070)),path);
            Once(denied,tmp);
            File.SetAttributes(path,FileAttributes.ReadOnly);
            try { Once(denied,path); } finally { File.SetAttributes(path,FileAttributes.Normal); }
            File.Delete(path);Once(denied,path);Directory.CreateDirectory(path);Once(denied,path);
        }));

        run("Manifest11 a competing reader cannot duplicate a completed action or its tool receipt",()=>
        {
            var root=Directory.CreateTempSubdirectory("manifest-race-");
            try
            {
                var log=new MatchTelemetryRecorder(new(){RunsOutputDirectory=root.FullName});
                string FileAt(string k)=>Path.Combine(log.RunDirectory,k);
                string manifest=FileAt("match_manifest.json"),actions=FileAt("action_audit.jsonl"),tools=FileAt("tool_calls.jsonl");
                var cmd=new GameActionCommandDto{ActionId="one",ActionType="move_army"};
                var done=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                    Succeeded=true,OutcomeKind=OrderOutcomeKind.Applied,OrderResponse="Valid"};
                log.CommitTool(new(){Turn=26,Round=1,EmpireIndex=2,ToolName="move_army",ToolCallId="one"},[(cmd,done)],1,"Interactive");
                var audit=File.ReadAllBytes(actions);
                var tool=File.ReadAllBytes(tools);
                using var held=new FileStream(manifest,FileMode.Open,FileAccess.Read,FileShare.Read);
                var writer=Task.Run(()=>log.CommitTool(new(){Turn=26,Round=2,EmpireIndex=2,
                    ToolName="view_panel",ToolCallId="two"},[],1,"Interactive"));
                try
                {
                    Assert(SpinWait.SpinUntil(()=>writer.IsCompleted ||
                        Directory.EnumerateFiles(log.RunDirectory,"*.tmp").Any(),TimeSpan.FromSeconds(10)),
                        "No publication attempt.");
                    if (OperatingSystem.IsWindows())Thread.Sleep(410);
                    using var old=JsonDocument.Parse(held);
                    Assert(old.RootElement.GetProperty("TotalToolCalls").GetInt32()==1,"In-place mutation changed an open checkpoint.");
                }
                finally { held.Dispose();writer.GetAwaiter().GetResult(); }
                var saved=JsonSerializer.Deserialize<MatchManifestRecord>(ManifestFile.ReadText(manifest))!;
                Assert(saved.TotalToolCalls==2 && saved.TotalCommandsExecuted==1 &&
                    audit.SequenceEqual(File.ReadAllBytes(actions)) && File.ReadAllBytes(tools).AsSpan().StartsWith(tool) &&
                    File.ReadLines(tools).Count()==2 && Directory.EnumerateFiles(log.RunDirectory,
                        "execution_subphase_*.json",SearchOption.AllDirectories).Count()==1 &&
                    !Directory.EnumerateFiles(log.RunDirectory,"*.tmp").Any(),"A tool, execution detail or order was replayed.");
            }
            finally{root.Delete(true);}
        });

        run("Manifest11 readers observe only complete manifests while four seats publish",()=>
        {
            var root=Directory.CreateTempSubdirectory("manifest-shared-");
            try
            {
                var log=new MatchTelemetryRecorder(new(){RunsOutputDirectory=root.FullName});
                string path=Path.Combine(log.RunDirectory,"match_manifest.json");
                using var start=new ManualResetEventSlim();
                var checkpoints=Task.Run(()=>
                {
                    using(var reader=ManifestFile.Open(path))
                    {
                        start.Set();
                        using var first=JsonDocument.Parse(reader);
                        Assert(first.RootElement.GetProperty("TotalToolCalls").GetInt32()==0,"Opening changed.");
                    }
                    for(int i=0;i<80;i++)
                    {
                        var row=JsonSerializer.Deserialize<MatchManifestRecord>(ManifestFile.ReadText(path))!;
                        Assert(row.RunId==log.RunId && row.TotalToolCalls>=0 && row.TotalToolCalls<=32,"Partial row.");
                        Thread.Yield();
                    }
                });
                Assert(start.Wait(TimeSpan.FromSeconds(10)),"Reader unavailable.");
                Parallel.For(0,4,seat=>
                {
                    for(int i=0;i<8;i++)log.CommitTool(new(){Turn=26,EmpireIndex=seat,Round=i+1,
                        ToolName="view_panel",ToolCallId=$"seat-{seat}-{i}"},[],1,"Interactive");
                });
                checkpoints.GetAwaiter().GetResult();
                Assert(JsonSerializer.Deserialize<MatchManifestRecord>(ManifestFile.ReadText(path))!.TotalToolCalls==32 &&
                    File.ReadLines(Path.Combine(log.RunDirectory,"tool_calls.jsonl")).Count()==32,"Stale checkpoint.");
            }
            finally{root.Delete(true);}
        });

        run("Manifest11 resume normalizes the original directory and never creates a missing run",()=>
        {
            var root=Directory.CreateTempSubdirectory("manifest-resume-");
            try
            {
                var cfg=new ArenaMatchConfig{RunsOutputDirectory=root.FullName};
                var fresh=new MatchTelemetryRecorder(cfg);
                fresh.CommitTool(new(){Turn=1,Round=2,EmpireIndex=0,ToolCallId="done",ToolName="view_panel"},[],1,"Interactive");
                var resumed=new MatchTelemetryRecorder(cfg,resumeRunDirectory:fresh.RunDirectory+Path.DirectorySeparatorChar);
                Assert(resumed.RunId==fresh.RunId && resumed.RunDirectory==fresh.RunDirectory &&
                    JsonSerializer.Deserialize<MatchManifestRecord>(ManifestFile.ReadText(
                        Path.Combine(resumed.RunDirectory,"match_manifest.json")))!.TotalToolCalls==1,"Resume replaced the checkpoint.");
                try { _=new MatchTelemetryRecorder(cfg,resumeRunDirectory:Path.Combine(root.FullName,"gone")); }
                catch(DirectoryNotFoundException)
                {
                    Assert(Directory.EnumerateDirectories(root.FullName).Count()==1,"A missing checkpoint became a second run.");
                    return;
                }
                throw new Exception("Missing checkpoint was accepted.");
            }
            finally{root.Delete(true);}
        });

        run("Manifest11 resumption never replaces a missing, corrupt, null or foreign manifest",()=>WithFiles((path,tmp)=>
        {
            File.Delete(path);
            foreach(string? data in new string?[]{null,"{","null","{}","{\"RunId\":\"unrelated\"}"})
            {
                if(data!=null)File.WriteAllText(path,data);
                try { _=new MatchTelemetryRecorder(new(),resumeRunDirectory:Path.GetDirectoryName(path)); }
                catch(Exception e) when(e is IOException or JsonException or InvalidDataException)
                {
                    Assert(data==null?!File.Exists(path):ManifestFile.ReadText(path)==data,"Original checkpoint changed.");
                    continue;
                }
                throw new Exception("A missing identity started a fresh writer.");
            }
        }));
    }
}
