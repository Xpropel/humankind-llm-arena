using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Report observed prices of other camps without claiming the entire
    // change was caused by this one order or predicting the next price.
    internal static string OtherCampPrices(EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong city)
    {
        if(city==0 || before?.Meta is not {} m || after?.Meta is not {} n ||
            m.GameId!=n.GameId || m.LoadId!=n.LoadId || m.Turn!=n.Turn || m.EmpireIndex!=n.EmpireIndex ||
            n.SandboxFrame<=m.SandboxFrame || m.WorldWidth!=n.WorldWidth || m.WorldHeight!=n.WorldHeight ||
            !PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion) || m.BridgeVersion!=n.BridgeVersion ||
            before.Settlements==null || after.Settlements==null ||
            before.Settlements.Where(s=>s?.SettlementGuid==city).Take(2).ToArray() is not [var oldCity] ||
            after.Settlements.Where(s=>s?.SettlementGuid==city).Take(2).ToArray() is not [var newCity] ||
            oldCity.Status!="Camp" || newCity.Status!="City" || oldCity.TileIndex!=newCity.TileIndex ||
            oldCity.MainTerritoryIndex!=newCity.MainTerritoryIndex ||
            !SiteObservation(before,oldCity) || !SiteObservation(after,newCity))return "";
        var changes=new List<string>();
        foreach(var camp in before.Settlements.Where(s=>s?.Status=="Camp" && s.SettlementGuid!=city).OrderBy(s=>s.SettlementGuid)){
            if(CampUpgradeQuote.Read(before,camp) is not {} left || !SiteObservation(before,camp) ||
                after.Settlements.Where(s=>s?.SettlementGuid==camp.SettlementGuid).Take(2).ToArray() is not [var later] ||
                camp.MainTerritoryIndex!=later.MainTerritoryIndex || camp.TileIndex!=later.TileIndex ||
                camp.MainTerritoryIndex==oldCity.MainTerritoryIndex || !SiteObservation(after,later) ||
                CampUpgradeQuote.Read(after,later) is not {} right ||
                CampUpgradeQuote.Change(left,right) is not {} line)continue;
            changes.Add(line);
            if(changes.Count==5)break;
        }
        if(changes.Count==0)return "";
        return "\n"+string.Join("\n",changes.Take(4))+
            (changes.Count>4?"\nMore quotes changed.":"")+" Recheck cities before another upgrade.";
    }
}
