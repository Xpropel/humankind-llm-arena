using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // A signed delivery does not by itself bind the order or validate later suggestions.
    // This guard is only for ID-bearing, unprefixed, queued district cash receipts.
    static bool CashPacket(ActionWitness w,J row,J tool,int slot,int count,CashPurchase c,
        int start,string? suffix,out string supplement)
    {
        supplement="NotBound";
        var receipt=tool.P("Delivery");
        var result=w.Primary;
        string proof=result.S("VerificationMessage");
        if(w.Delivery!=null || !c.Queued || c.Tile is not int tile || suffix==null ||
           w.Kind!="buyout_construction" || w.Order!="OrderBuyoutConstructionAt" ||
           !OwnSingleActionBound(w,row,tool,slot,count,"city_buyout") ||
           !BoundOrderScope(w,tool) || !DraftCancellationClock(tool,w.Before,w.After) ||
           !SuccessfulOrder(result) || result.I("OutcomeKind")!=1 ||
           !UniqueKeys(row) || !UniqueKeys(result) || row.S("VerificationMessage")!=proof ||
           !UpperDigest(receipt.S("BodySha256")) || VerifiedBody(receipt,w.Body)!=w.Body ||
           new[]{"OrderText","MovementAlert","PanelAlert","ReadAlert","March"}.Any(k=>receipt.P(k).Known()) ||
           string.IsNullOrWhiteSpace(proof) || w.Body.IndexOf("SUCCESS:",StringComparison.OrdinalIgnoreCase)!=0 ||
           w.Body.IndexOf("SUCCESS:",8,StringComparison.OrdinalIgnoreCase)>=0 ||
           w.Body.Any(x=>x!='\n' && (char.IsControl(x)||x is '\u2028' or '\u2029')))return false;
        string exact="SUCCESS: "+proof.TrimEnd();
        if(!w.Body.StartsWith(exact,StringComparison.Ordinal) ||
           w.Body.Length>exact.Length && w.Body[exact.Length]!='\n' ||
           exact.Contains("Updated this turn",StringComparison.OrdinalIgnoreCase) ||
           exact.Contains("Buyout estimates",StringComparison.OrdinalIgnoreCase) ||
           BuyoutDetail(exact,c,start,w.Frame,suffix)!=true ||
           c.Last.List("Districts").Where(d=>d.I("TileIndex")==tile).ToArray() is not [var d])return false;
        string guid=d.P("DistrictGuid").Value();
        // The city itself is selected by (seat, settlement, construction).
        // District identity and position must not also point into another own city.
        foreach(var v in new[]{w.Before,w.After}){
            if(!HasRows(v.P("Map"),"ExploredHexTiles") || v.List("Settlements").Any(s=>s.P("SettlementGuid").Value()!=c.City &&
                s.List("Districts").Any(q=>q.I("TileIndex")==tile || q.P("DistrictGuid").Value()==guid)) ||
               v.P("Map").List("ExploredHexTiles").Any(q=>q.I("TileIndex")!=tile &&
                    q.P("VisibleDistrictGuid").Value()==guid))return false;
        }
        supplement=CashNotices(w,c,w.Body[exact.Length..]);
        return true;
    }

    // A missing reading, unsupported section or a previous session counter
    // cannot contradict an independently verified payment. Only an explicit
    // inconsistent field is a conflict. Do not infer causality from a shift.
    static string CashNoticeEndpoints(ActionWitness w,CashPurchase c,string tail)
    {
        if(tail.Length==0)return "Absent";
        const string updated="- **Updated this turn** Money=",prices="- Buyout estimates ";
        var rows=tail.Split('\n');
        if(rows.Length<2 || rows[0]!="" || !rows[1].StartsWith(updated,StringComparison.Ordinal))return "Unverified";
        string money=updated+Number(c.After);
        if(rows.Count(s=>s.StartsWith(updated,StringComparison.Ordinal))!=1 ||
           !rows[1].Split(", ",StringSplitOptions.None)[0].Equals(money,StringComparison.Ordinal))return "Conflict";
        bool amounts=rows[1]==money;
        var era=w.After.P("EraAndCulture");var meta=w.After.P("Meta");
        if(!amounts && meta.P("OwnFameExact").D() is decimal fame && fame>=0 && meta.P("OwnFame").D()==fame &&
           era.I("CurrentEraIndex")>=0 && era.I("EraStarsEarned")>=0 && era.I("EraStarsRequired")>0){
            // Known ending counters only. The alert's previous observation may predate this order.
            var parts=rows[1].Split(", ",StringSplitOptions.None);
            string famePart="Fame="+Number(fame),eraPart="Era="+era.I("CurrentEraIndex");
            string starsPart="Stars="+era.I("EraStarsEarned")+"/"+era.I("EraStarsRequired");
            foreach(string token in new[]{famePart,eraPart,starsPart}){
                string key=token[..(token.IndexOf('=')+1)];
                var found=parts.Where(t=>t.StartsWith(key,StringComparison.Ordinal)).ToArray();
                if(found.Length>1 || found.Length==1 && found[0]!=token)return "Conflict";
            }
            amounts=rows[1]==string.Join(", ",money,famePart,eraPart,starsPart);
        }
        string[] quotes=rows.Where(s=>s.StartsWith(prices,StringComparison.Ordinal)).ToArray();
        if(quotes.Length>1)return "Conflict";
        if(quotes is [var shown]){
            if(!shown.StartsWith($"- Buyout estimates F{w.Frame}, each from {Number(c.After)} Money | ",StringComparison.Ordinal))return "Conflict";
            string? forecast=OwnQueueForecast(w.After,w.T,w.Seat,w.Frame,c.After);
            // Four to eight complete, uniquely matched city queues. A truncated
            // receipt or incomplete source cannot establish the missing estimates.
            if(forecast==null && shown.EndsWith(" estimates shown.",StringComparison.Ordinal) && StableTradeCities(w))
                forecast=EnumeratedQueueForecast(w,c.After,true,out _);
            if(string.IsNullOrEmpty(forecast))return "Unverified";
            if(forecast!=shown)return "Conflict";
        }
        if(!amounts || w.Before.At("Economy.MoneyNetExact").D() is not decimal a ||
           w.After.At("Economy.MoneyNetExact").D() is not decimal b)return "Unverified";
        List<string> start=[rows[1]];
        start.AddRange(quotes);
        return EconomicUpdateLines(w,start,a,b,true) is {} expected && tail=="\n"+expected?
            "EndpointsReproduced":"Unverified";
    }
}
