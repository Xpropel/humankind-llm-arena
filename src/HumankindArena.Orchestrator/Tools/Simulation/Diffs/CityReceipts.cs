using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static bool BoundNativeTicket(GameActionCommandDto command,GameActionResultDto ticket,string order) =>
        ticket.Succeeded && !IsTimeoutResult(ticket) && command.ActionType==ticket.ActionType &&
        !string.IsNullOrWhiteSpace(command.ActionId) && command.ActionId==ticket.ActionId &&
        ticket.OrderType==order && ticket.OrderResponse=="Valid" && ticket.PostOrderResponse=="Valid";

    private static bool BoundNativeChange(GameActionCommandDto command,GameActionResultDto ticket,string order,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after) =>
        BoundNativeTicket(command,ticket,order) &&
        before.Meta.BridgeVersion==after.Meta.BridgeVersion && before.Meta.SandboxFrame>=0 &&
        after.Meta.SandboxFrame>before.Meta.SandboxFrame && PlayerViewBoundary.SameFrameScope(before,after) &&
        before.UnavailableSections?.Count==0 && after.UnavailableSections?.Count==0;

    private static (OrderOutcomeKind Outcome,string Feedback)? CityReceipt(
        GameActionCommandDto cmd,GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var order=cmd.ActionType switch
        {
            "merge_city"=>"OrderMergeCityIntoCity",
            "buy_neighbour_territory"=>"OrderBuyNeighbourTerritoryWithMoney",
            "liberate_settlement"=>"OrderLiberateSettlement",
            "change_capital"=>"OrderChangeCapital",
            _=>null
        };
        if(order==null)return null;
        var pending=(OrderOutcomeKind.PendingOrUnverified,
            $"No conclusive change for `{cmd.ActionType}` yet. Inspect the selected cities and territory before another order.");
        if (!BoundNativeChange(cmd,ticket,order,before,after))return pending;
        var p=cmd.Parameters;
        int viewer=before.Meta.EmpireIndex;
        static SettlementCompleteState? Unique(EmpireCompleteHumanView v,ulong id)
        {
            var rows=v.Settlements.Where(c=>c.SettlementGuid==id).Take(2).ToArray();
            return id!=0 && rows.Length==1 ? rows[0] : null;
        }
        static TerritoryCompleteState? Territory(EmpireCompleteHumanView v,int territory)
        {
            var rows=v.Map?.ExploredTerritories?.Where(t=>t.TerritoryIndex==territory).Take(2).ToArray();
            return territory>=0 && rows?.Length==1 ? rows[0] : null;
        }
        static bool Attached(SettlementCompleteState city,int t)=>
            city.AttachedTerritoryIndices?.Count(i=>i==t)==1;
        if(!ulong.TryParse(p.GetValueOrDefault(cmd.ActionType=="merge_city"?"targetCityGuid":"settlementGuid"),
            NumberStyles.None,CultureInfo.InvariantCulture,out var id) || Unique(before,id) is not {} old)return pending;
        var current=Unique(after,id);
        if(cmd.ActionType=="liberate_settlement")
        {
            if(!bool.TryParse(p.GetValueOrDefault("detachAllTerritories"),out bool detach) ||
                after.Settlements.Any(s=>s.SettlementGuid==id) ||
                Territory(before,old.MainTerritoryIndex)?.OwnerEmpireIndex!=viewer ||
                Territory(after,old.MainTerritoryIndex)?.OwnerEmpireIndex is not int peer || peer<0 || peer==viewer)
                return pending;
            if(detach && old.AttachedTerritoryIndices.Any(t=>t!=old.MainTerritoryIndex &&
                (Territory(after,t) is not {} area || area.SettlementGuid==id)))return pending;
            return (OrderOutcomeKind.Applied,$"Liberated settlement `{id}`. Its center territory {old.MainTerritoryIndex} changed owner.");
        }
        if(current==null || old.MainTerritoryIndex!=current.MainTerritoryIndex)return pending;
        if(cmd.ActionType=="change_capital")
        {
            if(old.IsCapital || !current.IsCapital || after.Settlements.Count(s=>s.IsCapital)!=1)return pending;
            return (OrderOutcomeKind.Applied,$"Relocated capital to city `{id}`.");
        }
        static string FormatOwnDelta(string currency, decimal? beforeVal, decimal? afterVal)
        {
            if (!beforeVal.HasValue || !afterVal.HasValue) return string.Empty;
            decimal delta = afterVal.Value - beforeVal.Value;
            return $"{currency} {beforeVal.Value.ToString("0.###", CultureInfo.InvariantCulture)}->{afterVal.Value.ToString("0.###", CultureInfo.InvariantCulture)} ({delta.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture)})";
        }
        if(cmd.ActionType=="merge_city")
        {
            if(!ulong.TryParse(p.GetValueOrDefault("cityToMergeGuid"),NumberStyles.None,CultureInfo.InvariantCulture,
                out var source) || source==id || Unique(before,source) is not {} secondary ||
                after.Settlements.Any(c=>c.SettlementGuid==source))return pending;
            int center=secondary.MainTerritoryIndex;
            if(center<0 || center==old.MainTerritoryIndex || old.AttachedTerritoryIndices.Contains(center) ||
                !Attached(current,center))return pending;
            var territory=Territory(after,center);
            if(territory!=null && (territory.OwnerEmpireIndex!=viewer ||
                territory.SettlementGuid!=0 && territory.SettlementGuid!=id))return pending;
            var balanceParts=new List<string>(2);
            if(before.Economy!=null && after.Economy!=null)
            {
                string mDelta=FormatOwnDelta("Money",BalanceReading.Money(before.Economy),BalanceReading.Money(after.Economy));
                string iDelta=FormatOwnDelta("Influence",BalanceReading.Influence(before.Economy),BalanceReading.Influence(after.Economy));
                if(mDelta.Length>0)balanceParts.Add(mDelta);
                if(iDelta.Length>0)balanceParts.Add(iDelta);
            }
            string balanceNote=balanceParts.Count>0?$" Own balance: {string.Join(", ",balanceParts)}.":string.Empty;
            return (OrderOutcomeKind.Applied,$"Merged City `{source}` into `{id}`. The former center {center} is attached to the target.{balanceNote}");
        }
        if(!int.TryParse(p.GetValueOrDefault("territoryIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out var t) ||
            Territory(before,t) is not {} prev || prev.OwnerEmpireIndex is not int previous || previous<0 || previous==viewer ||
            Territory(after,t) is not {} areaNow || areaNow.OwnerEmpireIndex!=viewer)return pending;
        // DepartmentOfTheInterior merges detached city territory into the receiving city;
        // a standalone outpost instead changes owner with the same settlement identity.
        // A foreign center behind fog has no identity in the old player view. Verify
        // the newly owned camp against the same territory and the player's own list.
        // A disclosed but conflicting identity must never take this path.
        bool hidden=prev.SettlementGuid==0 && string.IsNullOrEmpty(prev.SettlementStatus) &&
            prev.SettlementCenterTileIndex<0 && string.IsNullOrEmpty(prev.SettlementName);
        bool known=prev.SettlementStatus=="Camp" && prev.SettlementGuid!=0 &&
            prev.SettlementGuid==areaNow.SettlementGuid;
        bool transfer=(known || hidden) && prev.IsOwnedByCity!=true && areaNow.IsOwnedByCity!=true &&
            areaNow.SettlementStatus=="Camp" && areaNow.SettlementGuid!=id &&
            Unique(after,areaNow.SettlementGuid) is {Status:"Camp"} camp && camp.MainTerritoryIndex==t &&
            (areaNow.SettlementCenterTileIndex<0 || areaNow.SettlementCenterTileIndex==camp.TileIndex) &&
            (prev.SettlementCenterTileIndex<0 || prev.SettlementCenterTileIndex==camp.TileIndex) &&
            !before.Settlements.Any(c=>c.SettlementGuid==camp.SettlementGuid || c.MainTerritoryIndex==t ||
                c.AttachedTerritoryIndices.Contains(t)) &&
            !after.Settlements.Any(c=>c!=camp && (c.MainTerritoryIndex==t || c.AttachedTerritoryIndices.Contains(t)));
        if(!transfer && (old.AttachedTerritoryIndices.Contains(t) || !Attached(current,t) ||
            areaNow.SettlementGuid!=0 && areaNow.SettlementGuid!=id))return pending;
        string moneyNote=string.Empty;
        if(before.Economy!=null && after.Economy!=null &&
            BalanceReading.Money(before.Economy) is decimal bMoney && BalanceReading.Money(after.Economy) is decimal aMoney)
        {
            decimal debit=bMoney-aMoney;
            string bStr=bMoney.ToString("0.###",CultureInfo.InvariantCulture);
            string aStr=aMoney.ToString("0.###",CultureInfo.InvariantCulture);
            moneyNote=debit>=0m
                ? $" Buyer Money {bStr}->{aStr} (debit {debit.ToString("0.###",CultureInfo.InvariantCulture)})."
                : $" Buyer Money {bStr}->{aStr} (delta {(-debit).ToString("+0.###;-0.###;0",CultureInfo.InvariantCulture)}, concurrent changes).";
        }
        return (OrderOutcomeKind.Applied,(transfer ? $"Purchased the outpost on territory {t}." :
            $"Purchased territory {t}. The selected city `{id}` now holds it.")+moneyNote);
    }
}
