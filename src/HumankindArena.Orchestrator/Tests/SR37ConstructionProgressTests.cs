using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunConstructionProgressChecks(Action<string,Action> run)
    {
        run("SR37 construction progress distinguishes first work from a finished Camp",()=>{
            var site=new SettlementCompleteState{SettlementGuid=1025,Status="BeingSettled",
                MainTerritoryIndex=28,Column=4,Row=32,TileIndex=2436,FoundationTurn=8};
            var reply=SimulationOrderToolHandler.NewSiteReadback(site);
            Assert(reply.StartsWith("Started outpost construction settlementId=1025 at (4,32) in territory 28. Status BeingSettled.") &&
                reply.Contains("still in progress") && !reply.Contains("Founded") && !reply.Contains("next turn"),"unearned completion");
            foreach(var status in new[]{"Camp","City"}){
                site.Status=status;
                var completed=SimulationOrderToolHandler.NewSiteReadback(site);
                Assert(completed==$"Founded {status} settlementId=1025 at (4,32) in territory 28. Status {status}.",
                    "altered finished receipt");
            }
        });
    }
}
