using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Disjoint Era 5/6 empire buyout forecast helper. Keeps FoodForecast (<=3 strict)
    // and EnumeratedQueueForecast (empty-queue strict for EmptyQueueDirectControls) intact.
    static string? LateCityQueueForecast(J view,int turn,int seat,int frame,decimal funds,bool allowEmptyResult)
        =>LateCityQueueForecast(view,turn,seat,frame,funds,allowEmptyResult,out _);

    static string? LateCityQueueForecast(J view,int turn,int seat,int frame,decimal funds,bool allowEmptyResult,out int buyoutCount)
    {
        buyoutCount=0;
        if(!HasRows(view,"Settlements"))return null;
        var ids=new HashSet<ulong>();
        var rows=new List<string>();
        int total=0,within=0;
        foreach(var city in view.List("Settlements")){
            if(!UniqueKeys(city) || city.P("SettlementGuid").ValueKind!=JsonValueKind.Number ||
               !city.P("SettlementGuid").TryGetUInt64(out var guid) || guid==0 || !ids.Add(guid) ||
               city.P("OwnerEmpireIndex").Known() && city.I("OwnerEmpireIndex")!=seat ||
               string.IsNullOrWhiteSpace(city.S("Status")))return null;
            if(city.S("Status")!="City")continue;
            var able=city.P("IsAbleToProduce");
            if(able.ValueKind==JsonValueKind.False)continue;
            if(able.ValueKind!=JsonValueKind.True)return null;
            string id=guid.ToString(CultureInfo.InvariantCulture);
            if(OrderedState(view,turn,seat,id) is not {} state ||
               state.Rows.Any(line=>!UniqueKeys(line)))return null;
            if(state.Rows.Length==0)continue;
            var q=state.Rows[0];var ui=q.P("Presentation");
            if(q.P("ConstructionId").ValueKind!=JsonValueKind.Number ||
               q.P("QueueIndex").ValueKind!=JsonValueKind.Number ||
               string.IsNullOrWhiteSpace(q.S("Category")) || !UniqueKeys(ui))return null;
            if(q.S("Category")=="EmpireWideConstructionParticipation"){
                if(ui.P("MoneyAllowed").ValueKind!=JsonValueKind.False ||
                   q.P("BuyoutMoneyExact").ValueKind!=JsonValueKind.Null ||
                   q.P("BuyoutMoneyCost").ValueKind!=JsonValueKind.Null)return null;
                continue;
            }
            if(ui.P("MoneyAllowed").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
               ui.P("Frozen").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
            if(!ui.B("MoneyAllowed") || ui.B("Frozen") || ui.S("FailureFlags")!="None" || q.S("FailureFlags")!="None")continue;
            if(q.P("BuyoutMoneyExact").ValueKind!=JsonValueKind.Number ||
               q.P("BuyoutMoneyCost").ValueKind!=JsonValueKind.Number ||
               q.P("BuyoutMoneyExact").D() is not decimal cost || cost<0 || cost>=int.MaxValue ||
               q.P("BuyoutMoneyCost").D()!=cost ||
               ui.P("MoneyAffordable").ValueKind!=(funds>=cost?JsonValueKind.True:JsonValueKind.False))return null;
            if(++total>8){if(cost<=funds)within++;continue;}
            string delta=funds>=cost?Number(funds-cost)+" left":"short "+Number(cost-funds);
            rows.Add($"cityId={id} constructionId={q.P("ConstructionId").Value()} cost {Number(cost)}, {delta}");
        }
        buyoutCount=total;
        if(total==0)return allowEmptyResult?"":null;
        string prefix=FormattableString.Invariant($"- Buyout estimates F{frame}, each from {Number(funds)} Money | ");
        if(total<=3)return prefix+string.Join(" | ",rows);
        string full=prefix+string.Join(" | ",rows)+FormattableString.Invariant($" | {rows.Count}/{total} estimates shown.");
        if(total>rows.Count)full+=FormattableString.Invariant($" {total-rows.Count} omitted ({within} within funds).");
        return full;
    }

    // Allows 4..24 stable cities plus unchanged Camp/BeingSettled settlements across Before/After.
    static bool StableLateSettlements(ActionWitness w,out int cityCount,out int otherCount)
    {
        cityCount=0;otherCount=0;
        (Dictionary<ulong,(int,string)>,Dictionary<ulong,(string,int,string)>)? Read(J view){
            var m=view.P("Meta");
            var cities=new Dictionary<ulong,(int,string)>();
            var others=new Dictionary<ulong,(string,int,string)>();
            var used=new HashSet<int>();var labels=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if(!HasRows(view,"Settlements") || view.At("Economy.ResearchNetExact").ValueKind!=JsonValueKind.Number)return null;
            foreach(var s in view.List("Settlements")){
                int tile=s.I("TileIndex");
                string st=s.S("Status");
                if(!UniqueKeys(s) || string.IsNullOrWhiteSpace(st) ||
                   s.P("OwnerEmpireIndex").Known() && s.I("OwnerEmpireIndex")!=w.Seat ||
                   s.P("SettlementGuid").ValueKind!=JsonValueKind.Number || !s.P("SettlementGuid").TryGetUInt64(out var id) || id==0 ||
                   s.P("TileIndex").ValueKind!=JsonValueKind.Number || tile<0 || tile>=(long)m.I("WorldWidth")*m.I("WorldHeight") ||
                   !used.Add(tile))return null;
                if(st!="City"){
                    if(st is not ("Camp" or "BeingSettled") || !others.TryAdd(id,(st,tile,s.S("Name"))))return null;
                    continue;
                }
                var live=s.P("LiveMeasures");
                if(ShiftCityName(s.S("Name")) is not {} label || !labels.Add(label) ||
                   !cities.TryAdd(id,(tile,s.S("Name"))) || live.ValueKind!=JsonValueKind.Object ||
                   !UniqueKeys(live) || !UniqueKeys(live.P("ExactYields")) || !UniqueKeys(live.P("Growth")) ||
                   new[]{"ExactYields.Population","Growth.Net","ExactYields.Industry","ExactYields.StabilityTarget"}.Any(k=>
                       live.At(k).ValueKind!=JsonValueKind.Number || live.At(k).D() is not decimal value ||
                       decimal.Round(value,3)!=value))return null;
            }
            return cities.Count is >=4 and <=24?(cities,others):null;
        }
        if(Read(w.Before) is not var (ca,oa) || Read(w.After) is not var (cb,ob) ||
           ca.Count!=cb.Count || oa.Count!=ob.Count ||
           !ca.All(k=>cb.TryGetValue(k.Key,out var row) && k.Value==row) ||
           !oa.All(k=>ob.TryGetValue(k.Key,out var row) && k.Value==row))return false;
        cityCount=ca.Count;otherCount=oa.Count;
        return true;
    }

    static bool LateStrategicReport(ActionWitness w,J tool,IncreasedPurchase inc,string line)
    {
        var receipt=tool.P("Delivery");
        var money=inc.Terms;
        if(w.ExactReceiver<=tool.I("ProviderCallSequence") || tool.I("ProviderCallSequence")<=0 || w.Delivery!=null || !money.Strategic ||
           (inc.Target<2 && !(inc.Previous==0 && inc.Target==1 && w.Body.StartsWith("SUCCESS: ",StringComparison.Ordinal))) ||
           inc.Previous<0 || inc.Previous>=inc.Target || money.Quote<=0 ||
           money.Cash-money.CashAfter!=(inc.Target-inc.Previous)*money.Quote ||
           tool.S("ToolCallId")!=w.Primary.S("ActionId") || tool.S("ErrorCode")!="" ||
           tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
           tool.P("SubPhaseIndex").Known() && tool.I("SubPhaseIndex")!=w.Phase ||
           (inc.Previous==0 ? inc.Target!=1 || FirstImport(w)!=inc.Terms : ReadIncrease(w)!=inc) ||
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
        if(!StableLateSettlements(w,out int cityCount,out int otherCount) ||
           LateCityQueueForecast(w.After,w.T,w.Seat,w.Frame,money.CashAfter,true,out int buyoutCount) is not {} prices ||
           otherCount==0 && cityCount<=8 && buyoutCount is >=1 and <=8)return false;
        var baseLines=new List<string>{line+changes,"- **Updated this turn** Money="+Number(money.CashAfter)};
        if(prices.Length>0)baseLines.Add(prices);
        return EconomicUpdateLines(w,baseLines,money.Net,money.NetAfter,true) is {} exact && w.Body==lead+exact;
    }

    static bool AttachmentSciencePreLead(J view,string line)
    {
        if(!line.StartsWith("- **Updated this turn** ScienceStock=",StringComparison.Ordinal))return false;
        var tech=view.P("Technology");
        if(tech.ValueKind!=JsonValueKind.Object ||
           tech.P("ResearchStockExact").D() is not decimal stock || stock<0 ||
           !HasRows(tech,"Queue"))return false;
        var head=tech.List("Queue").FirstOrDefault();
        if(!head.Known() || head.I("QueueIndex")!=0 || !MemoryName(head.S("DefinitionName")))return false;
        return line==FormattableString.Invariant($"- **Updated this turn** ScienceStock={Number(stock)}, Research={head.S("DefinitionName")}");
    }

    static bool ExtractorBattleAlertPrefix(ActionWitness w,string body,out string core)
    {
        core=body;
        if(body.StartsWith("SUCCESS: ",StringComparison.Ordinal))return true;
        if(!body.StartsWith("- **[LIVE SIMULTANEOUS-TURN ACTIVE BATTLE ALERT]**: ",StringComparison.Ordinal))return false;
        int split=body.IndexOf("\n\nSUCCESS: ",StringComparison.Ordinal);
        if(split is <=0 or >8190)return false;
        string lead=body[..(split+2)];
        core=body[(split+2)..];
        if(!EnvelopeNotice(lead,true) ||
           new[]{"Native completion","Native payment","produced access","total access","Empire balances",
               "districtId=","Later cityId=","Own cityId=","Treasury","Money","Influence",
               "Updated this turn","Buyout"}
               .Any(k=>lead.Contains(k,StringComparison.OrdinalIgnoreCase)))return false;
        var lines=lead.Split('\n');
        if(lines.Length!=4 || lines[2]!="" || lines[3]!="" ||
           !lines[0].StartsWith("- **[LIVE SIMULTANEOUS-TURN ACTIVE BATTLE ALERT]**: ",StringComparison.Ordinal) ||
           !lines[1].StartsWith("  - Telemetry: `battleId=\"",StringComparison.Ordinal))return false;
        const string marker="  - Telemetry: `battleId=\"";
        int endQuote=lines[1].IndexOf('"',marker.Length);
        if(endQuote<=marker.Length)return false;
        string bid=lines[1][marker.Length..endQuote];
        if(!PositiveId(bid))return false;
        foreach(var key in new[]{"battleId=\"","battle:"}){
            int cursor=0;
            while((cursor=lead.IndexOf(key,cursor,StringComparison.Ordinal))>=0){
                cursor+=key.Length;
                int finish=cursor;
                while(finish<lead.Length && char.IsAsciiDigit(lead[finish]))finish++;
                if(finish==cursor || lead[cursor..finish]!=bid)return false;
                cursor=finish;
            }
        }
        foreach(var view in new[]{w.Before,w.After}){
            var meta=view.P("Meta");
            int width=meta.I("WorldWidth"),height=meta.I("WorldHeight");
            var battles=view.P("Military").List("ActiveBattles")
                .Where(b=>b.P("BattleGuid").Value()==bid).Take(2).ToArray();
            if(battles is not [var b] || b.P("IsFinished").ValueKind!=JsonValueKind.False ||
               b.S("BattleState")=="" || b.At("ViewerTurn.OwnContenderVerified").ValueKind!=JsonValueKind.True ||
               b.P("ViewerTurn").I("EmpireIndex")!=w.Seat ||
               b.At("ViewerTurn.BattleState").Value()!=b.S("BattleState") ||
               b.I("AttackerEmpireIndex")!=w.Seat && b.I("DefenderEmpireIndex")!=w.Seat ||
               width<=0 || height<=0)return false;
            int col=b.I("BattleColumn"),row=b.I("BattleRow");
            if(col<0 || col>=width || row<0 || row>=height ||
               !lines[0].Contains($"@ ({col},{row})",StringComparison.Ordinal) ||
               !lines[1].Contains($"@ ({col},{row})",StringComparison.Ordinal) ||
               !lines[0].Contains($"State=`{b.S("BattleState")}`",StringComparison.Ordinal) ||
               !lines[1].Contains($"State=`{b.S("BattleState")}`",StringComparison.Ordinal))return false;
        }
        return true;
    }
}
