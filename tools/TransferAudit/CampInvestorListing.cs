using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // This is a new listing in the observed roster. The district list can be
    // capped. Neither an empty slot nor its identifier dates a GUID allocation.
    static bool CampFirstListing(InvestorChange c)=>c.Before.Home.S("Status")=="Camp" &&
        !c.Before.Home.List("Districts").Any(x=>x.I("TileIndex")==c.Before.Tile ||
            x.P("DistrictGuid").Value()==c.After.District || x.I("Column")==c.Before.X && x.I("Row")==c.Before.Y);

    static bool CampListingPair(ActionWitness w,InvestorSite prior,InvestorSite current)
    {
        if(InvestorTool(w)!="develop_deposit" || prior.Home.I("TileIndex")==prior.Tile ||
           prior.Item!="Extension_Base_"+prior.Ledger || prior.Item!=current.Item ||
           prior.Place!=current.Place || prior.Home.S("Status")!="Camp" || current.Home.S("Status")!="Camp" ||
           !PositiveId(current.District) || !HasRows(prior.Home,"Districts") || !HasRows(current.Home,"Districts") ||
           w.Before.List("Settlements").SelectMany(t=>t.List("Districts")).Any(x=>
               x.P("DistrictGuid").Value()==current.District || x.I("TileIndex")==prior.Tile ||
               x.I("Column")==prior.X && x.I("Row")==prior.Y))return false;
        var l=prior.Home.List("Districts").ToArray();var r=current.Home.List("Districts").ToArray();
        if(r.Length!=l.Length+1 || prior.Home.I("ExtensionDistrictsCount") is not (>0 and <int.MaxValue) ||
           current.Home.I("ExtensionDistrictsCount")!=prior.Home.I("ExtensionDistrictsCount")+1)return false;
        var m=w.Before.P("Meta");
        foreach(var rows in new[]{l,r}){
            var ids=new HashSet<ulong>();var tiles=new HashSet<int>();
            foreach(var row in rows)
                if(row.P("DistrictGuid").ValueKind!=JsonValueKind.Number || !row.P("DistrictGuid").TryGetUInt64(out var id) ||
                   id==0 || !ids.Add(id) || !tiles.Add(row.I("TileIndex")) || !MemoryName(row.S("DefinitionName")) ||
                   !ExactSite(row,row,m.I("WorldWidth"),m.I("WorldHeight")))return false;
        }
        foreach(var existing in l)
            if(r.Where(x=>x.P("DistrictGuid").Value()==existing.P("DistrictGuid").Value()).ToArray() is not [var same] ||
               existing.I("TileIndex")!=same.I("TileIndex") || existing.S("DefinitionName")!=same.S("DefinitionName") ||
               !SameData(existing.P("ExtractResource"),same.P("ExtractResource")))return false;
        return true;
    }

    static string SeparateCampCount(ActionWitness w,InvestorChange c){
        if(!CampFirstListing(c))return "";
        J Row(J v)=>v.P("Economy").List("Resources").Single(r=>r.S("Name")==c.Before.Ledger);
        var a=Row(w.Before);var b=Row(w.After);int old=a.I("ExtractedInOwnTerritories"),units=a.I("DepositsInOwnTerritories");
        return old>=0 && old==c.Before.Produced && old<c.After.Produced &&
            c.After.Produced<=units && units<int.MaxValue && b.I("ExtractedInOwnTerritories")==old &&
            b.I("DepositsInOwnTerritories")==units
            ?FormattableString.Invariant($" Separate AI territory reading {old}/{units} access units."):"";
    }

    static bool CampListingPosted(ActionWitness w,J row,J tool)=>
        SuccessfulOrder(row) && w.Primary.S("ActionId")==tool.S("ToolCallId") &&
        row.S("VerificationMessage")==w.Primary.S("VerificationMessage") && tool.S("ErrorCode")=="" &&
        tool.P("IsEndTurnGate").ValueKind==JsonValueKind.False && DraftCancellationClock(tool,w.Before,w.After);

    // Rebuild only the counters that the user could see at both ends. Keep
    // concurrent city changes separate from the effect of this specific order.
    static string? CampListingNotice(ActionWitness w,InvestorChange c)
    {
        if(InvestorNotices(w,c) is not {} head || w.Before.At("Economy.MoneyNetExact").D() is not decimal net)return null;
        var left=w.Before.List("Settlements").ToArray();var right=w.After.List("Settlements").ToArray();
        if(left.Length!=right.Length || left.Length==0)return null;
        var m=w.Before.P("Meta");
        var ids=new HashSet<string>();
        foreach(var current in right){
            string id=current.P("SettlementGuid").Value();
            if(!PositiveId(id) || !ids.Add(id) || left.Where(x=>x.P("SettlementGuid").Value()==id)
                .Take(2).ToArray() is not [var prior] || current.S("Status")!=prior.S("Status") ||
                !ExactSite(prior,current,m.I("WorldWidth"),m.I("WorldHeight")) ||
                new[]{prior,current}.Any(x=>x.P("OwnerEmpireIndex").Known() && x.I("OwnerEmpireIndex")!=w.Seat))return null;
            if(current.S("Status")!="City")continue;
            if(prior.S("Name")!=current.S("Name") || ShiftCityName(current.S("Name"))==null)return null;
            foreach(var row in new[]{prior,current}){
                var measures=row.P("LiveMeasures");
                if(measures.At("ExactYields.Population").D() is not decimal count || count<0 || decimal.Truncate(count)!=count ||
                   measures.At("ExactYields.StabilityTarget").D() is not (>=0 and <=100) ||
                   measures.At("ExactYields.Industry").D() is not >=0 || measures.At("Growth.Net").D()==null)return null;
            }
        }
        return EconomicUpdateLines(w,[head],net,net,false);
    }
}
