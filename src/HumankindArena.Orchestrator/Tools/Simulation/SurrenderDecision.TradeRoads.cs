using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// Keep only the known seller indices whose trade road was active when this
// response was requested. The decision is discarded with the response.
internal sealed partial class SurrenderDecision
{
    internal const string TradeRoadReviewRequired="TradeRoadReviewRequired";
    private readonly HashSet<int> activeTradeRoads=[];

    private static TradePartnerStateDto? VisibleSeller(EmpireCompleteHumanView v,int seller)
    {
        if (!TradeBinding.TryGetKnownTradePartner(v,seller,out var link,out bool minor) ||
            link?.Offers is not {Count:>0} offers || offers.Any(x=>x==null))return null;
        if (minor)
        {
            if (v.Diplomacy.KnownMinorFactions.Any(x=>x?.MinorEmpireIndex==seller && x.Status=="NotVisible") ||
                v.Diplomacy.MajorRelations?.Any(x=>x?.OtherEmpireIndex==seller)==true)return null;
        }
        else
        {
            if (v.Meta.KnownFameStandings?.Count(x=>x?.EmpireIndex==seller)!=1 ||
                v.Diplomacy.KnownMinorFactions?.Any(x=>x?.MinorEmpireIndex==seller)==true ||
                v.Diplomacy.MajorRelations?.Where(x=>x?.OtherEmpireIndex==seller).Take(2).ToArray() is not [var peer] ||
                peer.ViewerAccess is {} access &&
                (access.ViewerEmpireIndex!=v.Meta.EmpireIndex || access.PartnerEmpireIndex!=seller))return null;
        }
        return link;
    }

    private void CaptureTradeRoads(EmpireCompleteHumanView v)
    {
        if (v.Meta.BridgeVersion!="0.6.20" || v.Meta.IsReady==true)return;
        foreach (var row in v.Diplomacy.MajorRelations)
            if (row?.ExternalTrade?.RoadStatus=="Active" && VisibleSeller(v,row.OtherEmpireIndex)!=null)
                activeTradeRoads.Add(row.OtherEmpireIndex);
        if (v.Diplomacy.KnownMinorFactions is not {} minors)return;
        foreach (var row in minors)
            if (row?.ExternalTrade?.RoadStatus=="Active" && VisibleSeller(v,row.MinorEmpireIndex)!=null)
                activeTradeRoads.Add(row.MinorEmpireIndex);
    }

    // Run after translation and ordinary preflight. The shared Bridge quote remains
    // unchanged. A category can include both purchases and mandatory reductions.
    private ToolProcessOutcome? CheckTradeRoad(GameActionCommandDto cmd,EmpireCompleteHumanView v)
    {
        if (activeTradeRoads.Count==0 || cmd.Parameters is not {} p ||
            !int.TryParse(p.GetValueOrDefault("otherEmpireIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int seller) ||
            !activeTradeRoads.Contains(seller) || atRequest==null || Stamp.Read(v) is not {} now ||
            !atRequest.Covers(now) || v.Meta.IsReady==true ||
            VisibleSeller(v,seller) is not {RoadStatus:"Destroyed"} link)return null;
        var selected=TradeBinding.Rows(link,p);
        bool increase=p.ContainsKey("buyAllCategory")
            ? selected.Any(x=>x.AvailableCount>x.PurchasedCount)
            : selected is [var item] && int.TryParse(p.GetValueOrDefault("count"),NumberStyles.None,
                CultureInfo.InvariantCulture,out int total) && total>item.PurchasedCount;
        if (!increase)return null;
        return new(false,$"ERROR [{TradeRoadReviewRequired}] No order sent. This seller's road changed from Active to Destroyed. "+
            $"Review delivery and costs in view_panel(tab=\"trade\",targetId=\"{seller}\") before buying.",
            [],v,TradeRoadReviewRequired);
    }
}
