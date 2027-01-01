using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Additional evidence only. Retain all old purchase, delivery and native gates.
    // A separate battle notice cannot supply a quantity, a price or any part of the reply.
    static bool FullStrategicReport(ActionWitness w,J tool,IncreasedPurchase inc,string line)
    {
        var receipt=tool.P("Delivery");
        var money=inc.Terms;
        if(w.ExactReceiver<=tool.I("ProviderCallSequence") || tool.I("ProviderCallSequence")<=0 || w.Delivery!=null || !money.Strategic ||
            (inc.Target<2 && !(inc.Previous==0 && inc.Target==1 && w.Body.StartsWith("SUCCESS: ",StringComparison.Ordinal))) ||
            inc.Previous<0 || inc.Previous>=inc.Target || money.Quote<=0 ||
            money.Cash-money.CashAfter!=(inc.Target-inc.Previous)*money.Quote ||
            tool.S("ToolCallId")!=w.Primary.S("ActionId") || tool.S("ErrorCode")!="" ||
            !DraftCancellationClock(tool,w.Before,w.After) || VerifiedBody(receipt,w.Body)!=w.Body ||
            !UpperDigest(receipt.S("BodySha256")) || !UniqueKeys(receipt) ||
            new[]{"OrderText","MovementAlert","ReadAlert","PanelAlert","March"}.Any(k=>receipt.P(k).Known()) ||
            !SuccessfulOrder(w.Primary) || !UniqueKeys(w.Primary) || !UniqueKeys(tool) ||
            w.Kind!="trade_resource" || w.Order!="OrderSetTradeResourceAccessCount" ||
            w.Body.Any(c=>c!='\n' && (char.IsControl(c)||c is '\u2028' or '\u2029')) ||
            w.Body.Split("SUCCESS: ",StringSplitOptions.None).Length!=2 ||
            !HasRows(w.Before.P("Economy"),"MoneyBreakdown") || !HasRows(w.After.P("Economy"),"MoneyBreakdown") ||
            BatchMoneyShifts(w.Before,w.After) is not {} changes ||
            line+changes!="SUCCESS: "+w.Primary.S("VerificationMessage"))return false;
        string lead="";
        if(!w.Body.StartsWith("SUCCESS: ",StringComparison.Ordinal)){
            int end=w.Body.IndexOf("\n\n",StringComparison.Ordinal);
            if(inc.Previous!=0 || end<1 || end>8190)return false;
            lead=w.Body[..(end+2)];
            if(!EnvelopeNotice(lead,true) || !BuyoutMinorNotice(w,lead) ||
               new[]{"Money","Treasury","Trade license","Bought","Received from","Own total access","Added ",
                   "quote","PartnerLinkUpkeep","TradeUpkeep","purchase","Updated this turn","Buyout",
                   "Affected City","Empire Macro","SciNet","FoodNet","cityId=","constructionId="}
                   .Any(k=>lead.Contains(k,StringComparison.OrdinalIgnoreCase)))return false;
        }
        var body=w.Body[lead.Length..].Split('\n');
        if(body.Length is <3 or >5 || body[0]!=line+changes ||
            body[1]!="- **Updated this turn** Money="+Number(money.CashAfter) ||
            !StableTradeCities(w) || DetailedTradeForecast(w,money.CashAfter,body[2],true) is not {} prices ||
            EconomicUpdateLines(w,[line+changes,body[1],prices],money.Net,money.NetAfter,true) is not {} exact)return false;
        return w.Body==lead+exact;
    }

    // Only a complete group of distinct city queues. Do not infer a missing value or
    // attribute concurrent shifts to this purchase. Two displayed endpoints can be non-adjacent.
    static bool StableTradeCities(ActionWitness w)
    {
        Dictionary<ulong,(int,string)>? Cities(J view){
            var m=view.P("Meta");
            var cities=new Dictionary<ulong,(int,string)>();
            var used=new HashSet<int>();var labels=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if(!HasRows(view,"Settlements") || view.At("Economy.ResearchNetExact").ValueKind!=JsonValueKind.Number)return null;
            foreach(var city in view.List("Settlements")){
                var live=city.P("LiveMeasures");
                int tile=city.I("TileIndex");
                if(!UniqueKeys(city) || city.S("Status")!="City" ||
                   city.P("OwnerEmpireIndex").Known() && city.I("OwnerEmpireIndex")!=w.Seat ||
                   city.P("SettlementGuid").ValueKind!=JsonValueKind.Number || !city.P("SettlementGuid").TryGetUInt64(out var id) || id==0 ||
                   city.P("TileIndex").ValueKind!=JsonValueKind.Number || tile<0 || tile>=(long)m.I("WorldWidth")*m.I("WorldHeight") ||
                   !used.Add(tile) || ShiftCityName(city.S("Name")) is not {} label || !labels.Add(label) ||
                   !cities.TryAdd(id,(tile,city.S("Name"))) || live.ValueKind!=JsonValueKind.Object || !UniqueKeys(live) || !UniqueKeys(live.P("ExactYields")) ||
                   !UniqueKeys(live.P("Growth")) ||
                   new[]{"ExactYields.Population","Growth.Net","ExactYields.Industry","ExactYields.StabilityTarget"}.Any(k=>
                       live.At(k).ValueKind!=JsonValueKind.Number || live.At(k).D() is not decimal value ||
                       decimal.Round(value,3)!=value))return null;
            }
            return cities.Count is >=4 and <=8?cities:null;
        }
        return Cities(w.Before) is {} a && Cities(w.After) is {} b && a.Count==b.Count &&
               a.All(k=>b.TryGetValue(k.Key,out var row) && k.Value==row);
    }
}
