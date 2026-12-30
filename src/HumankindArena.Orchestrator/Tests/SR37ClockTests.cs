using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSR37ClockTests(Action<string,Action> run)
    {
        DateTimeOffset start=new(2026,12,26,13,45,0,TimeSpan.Zero);
        run("SR37-03 a later single-seat read replaces the old overview clock without adding cached players",()=>
        {
            var health=new BridgeHealthDto();
            PublishedClock.CopyTo(health,true,94,23,start,94,23,4);
            Assert(health.CachedEmpireCount==4 && health.SandboxFrame==23,"opening");
            foreach(int frame in new[]{35,36,36,37,37,39,39,40})
            {
                var at=start.AddSeconds(frame);
                PublishedClock.CopyTo(health,true,94,frame,at,94,frame,1);
                Assert(health.IsInGame && health.SandboxFrame==frame && health.Turn==94 &&
                    health.LastSnapshotUtc==at && health.CachedEmpireCount==1,"Clock regressed to cached overview.");
            }
            PublishedClock.CopyTo(health,true,95,2,start.AddMinutes(1),94,40,4);
            Assert(health.Turn==95 && health.SandboxFrame==2 && health.CachedEmpireCount==0,
                "Mixed a new turn with a prior cache.");
        });
        run("SR37-03 a reset or missing stamp cannot borrow a frame from another session",()=>
        {
            var h=new BridgeHealthDto();
            PublishedClock.CopyTo(h,true,94,40,start,94,40,2);
            void Unknown(bool active)
            {
                Assert(h.IsInGame==active && h.Turn==null && h.SandboxFrame==null &&
                    !h.LastSnapshotUtc.HasValue && h.CachedEmpireCount==0,"Stale time or partial publication.");
            }
            PublishedClock.CopyTo(h,false,94,40,start,94,40,2);Unknown(false);
            PublishedClock.CopyTo(h,true,-1,50,start,94,50,4);Unknown(true);
            PublishedClock.CopyTo(h,true,94,-1,start,94,40,4);Unknown(true);
            PublishedClock.CopyTo(h,true,94,40,DateTimeOffset.MinValue,94,40,4);Unknown(true);
            PublishedClock.CopyTo(h,true,0,0,start,0,0,1);
            Assert(h.Turn==0 && h.SandboxFrame==0 && h.LastSnapshotUtc==start && h.CachedEmpireCount==1,"Valid zeroes dropped.");
            PublishedClock.CopyTo(h,true,94,40,start,94,23,4);
            Assert(h.SandboxFrame==40 && h.CachedEmpireCount==0,"Cached seat count belongs to another frame.");
        });
        run("SR37-03 HTTP health reads the published clock once while holding the snapshot gate",()=>
        {
            string? root=null;
            foreach(string basePath in new[]{Environment.CurrentDirectory,AppContext.BaseDirectory}){
                for(var dir=new DirectoryInfo(basePath);dir!=null;dir=dir.Parent)
                    if(File.Exists(Path.Combine(dir.FullName,"HumankindLLMArena.sln"))){root=dir.FullName;break;}
                if(root!=null)break;
            }
            if(root==null)throw new InvalidOperationException("Source tree required for bridge clock checks.");
            static string ReadRepo(string dir,string name)=>File.ReadAllText(Path.Combine(dir,name));
            string server=ReadRepo(root,"src/HumankindLLMBridge/BridgeHttpServer.cs");
            string sync=ReadRepo(root,"src/HumankindLLMBridge/SnapshotSyncHook.cs");
            var begin=server.IndexOf("new BridgeHealthDto",StringComparison.Ordinal);
            var stop=server.IndexOf("return (200, \"OK\", health);",begin,StringComparison.Ordinal);
            string section=server[begin..stop];
            Assert(section.Split("SnapshotSyncHook.CopyPublicationTo(health);").Length==2 &&
                !section.Contains("SnapshotSyncHook.LastFrame") && !section.Contains("SnapshotSyncHook.LastTurn") &&
                !section.Contains("SnapshotSyncHook.LastSnapshotUtc"),"Clock queried separately.");
            begin=sync.IndexOf("static void CopyPublicationTo(",StringComparison.Ordinal);
            stop=sync.IndexOf("public static int LastTurn",begin,StringComparison.Ordinal);
            section=sync[begin..stop];
            Assert(section.Contains("lock (RefreshGate)") && section.Contains("_lastKnownTurn, _lastKnownFrame, _lastSnapshotUtc") &&
                !section.Contains("_cachedOverview") && !sync.Contains("_cachedOverview?.SandboxFrame ?? _lastKnownFrame") &&
                !sync.Contains("_cachedOverview?.Turn ?? _lastKnownTurn"),"Stale overview priority.");
        });
    }
}
