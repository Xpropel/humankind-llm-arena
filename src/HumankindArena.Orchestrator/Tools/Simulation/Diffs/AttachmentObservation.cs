using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Multi-frame attachment can publish the roster, district and region in
    // different refreshes. Every retry reads state, never resends the order.
    internal static bool AttachedSiteReady(GameActionCommandDto cmd,EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,ulong city,ulong camp,out string observation)
    {
        observation="";
        if(cmd?.ActionType!="attach_territory_to_city" || cmd.Parameters is not {} p ||
            !p.TryGetValue("territoryIndex",out var token) ||
            !int.TryParse(token,NumberStyles.None,CultureInfo.InvariantCulture,out int area) || area<0 ||
            city==0 || camp==0 || city==camp ||
            !p.TryGetValue("citySettlementGuid",out var cityId) || cityId!=city.ToString(CultureInfo.InvariantCulture) ||
            ResolveAttachCampSettlementGuid(p)!=camp ||
            before?.Meta is not {} a || after?.Meta is not {} b || string.IsNullOrWhiteSpace(a.GameId) ||
            string.IsNullOrWhiteSpace(a.LoadId) || a.GameId!=b.GameId || a.LoadId!=b.LoadId ||
            a.EmpireIndex<0 || a.EmpireIndex!=b.EmpireIndex || a.Turn<1 || a.Turn!=b.Turn ||
            a.BridgeVersion!=b.BridgeVersion || a.SandboxFrame<0 || b.SandboxFrame<=a.SandboxFrame ||
            before.UnavailableSections is not {Count:0} || after.UnavailableSections is not {Count:0} ||
            before.Settlements==null || after.Settlements==null || before.Settlements.Any(s=>s==null) ||
            after.Settlements.Any(s=>s==null || s.SettlementGuid==camp) ||
            before.Settlements.Where(s=>s.SettlementGuid==camp).Take(2).ToArray() is not [var site] ||
            before.Settlements.Where(s=>s.SettlementGuid==city).Take(2).ToArray() is not [var left] ||
            after.Settlements.Where(s=>s.SettlementGuid==city).Take(2).ToArray() is not [var right] ||
            left.Status!="City" || right.Status!="City" || site.Status!="Camp" || site.MainTerritoryIndex!=area ||
            left.MainTerritoryIndex<0 || left.MainTerritoryIndex==area || left.MainTerritoryIndex!=right.MainTerritoryIndex ||
            left.AttachedTerritoryIndices is not {} first || right.AttachedTerritoryIndices is not {} last ||
            first.Contains(area) || last.Count(n=>n==area)!=1)return false;
        // Unpriced historic receipts retain the old list-level confirmation.
        // The live translator includes both currency and cost on this action.
        if(!p.ContainsKey("currency") && !p.ContainsKey("cost") &&
            left.AttachableTerritories is not {Count:>0} && before.Map?.ExploredTerritories is not {Count:>0})return true;
        if(a.WorldWidth!=b.WorldWidth || a.WorldHeight!=b.WorldHeight || left.TileIndex!=right.TileIndex ||
            !SiteObservation(before,left) || !SiteObservation(before,site) || !SiteObservation(after,right) ||
            after.Settlements.Any(s=>s.TileIndex==site.TileIndex || s.SettlementGuid!=city &&
                (s.MainTerritoryIndex==area || s.AttachedTerritoryIndices?.Contains(area)==true)) ||
            site.AttachedTerritoryIndices is not [var single] || single!=area ||
            first.Any(n=>n<0) || first.Distinct().Count()!=first.Count || !first.Contains(left.MainTerritoryIndex) ||
            first.Count+1!=last.Count || !first.Append(area).ToHashSet().SetEquals(last) ||
            !p.TryGetValue("currency",out string? currency) || currency is not ("Influence" or "Money") ||
            !p.TryGetValue("cost",out var value) || left.AttachableTerritories==null ||
            left.AttachableTerritories.Any(row=>row==null) ||
            left.AttachableTerritories.Where(row=>row.CampSettlementGuid==camp || row.TerritoryIndex==area)
                .Take(2).ToArray() is not [var link] || link.TerritoryIndex!=area ||
            link.CampSettlementGuid!=camp || link.AttachCurrency!=currency || link.CanAttachNow!=true ||
            !string.IsNullOrEmpty(link.FailureFlags) && link.FailureFlags!="None" ||
            link.AttachCostExact is not decimal price || price<0 || price.ToString("G29",CultureInfo.InvariantCulture)!=value ||
            !BalanceReading.Consistent(link.AttachCost,price) || !ExpansionQuote.CanAttach(before,link))return false;

        bool Region(EmpireCompleteHumanView view,int id,SettlementCompleteState holder,int admin,bool ownedByCity)
        {
            var rows=view.Map?.ExploredTerritories;
            return rows!=null && rows.Where(t=>t!=null && t.TerritoryIndex==id).Take(2).ToArray() is [var region] &&
                region.OwnerEmpireIndex==a.EmpireIndex && region.SettlementGuid==holder.SettlementGuid &&
                region.SettlementCenterTileIndex==holder.TileIndex && region.SettlementStatus==holder.Status &&
                region.IsOwnedByCity==ownedByCity && region.AdminCenterTileIndex==admin;
        }
        if(!Region(before,left.MainTerritoryIndex,left,left.TileIndex,true) ||
            !Region(after,right.MainTerritoryIndex,right,right.TileIndex,true) ||
            !Region(before,area,site,site.TileIndex,false) || !Region(after,area,right,site.TileIndex,true) ||
            after.Map.ExploredHexTiles.Where(h=>h!=null && h.TileIndex==site.TileIndex).Take(2).ToArray()
                is not [var cell] || cell.TerritoryIndex!=area || cell.Column!=site.Column ||
            cell.Row!=site.Row || cell.VisibilityState!="LiveVisible")return false;
        observation=$" Attachment quote F{a.SandboxFrame} was {value} {currency}. "+
            $"At F{b.SandboxFrame} the administrative center is ({site.Column},{site.Row}), city center ({right.Column},{right.Row}).";
        return true;
    }
}
