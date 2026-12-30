using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Each forecast describes one other queue head against the same ending
    // stock. None of those independent quotes belong in the settled payment.
    static string? DirectMoneyUpdates(ActionWitness w,string city,decimal money)
    {
        if(!PositiveId(city) || money<0 || PlayerCash(w.After)!=money ||
           PlayerCash(w.Before) is not decimal opening || opening<=money ||
           !HasRows(w.Before,"Settlements") || !HasRows(w.After,"Settlements"))return null;
        foreach(var v in new[]{w.Before,w.After}){
            var towns=v.List("Settlements").ToArray();
            if(towns.Any(t=>t.ValueKind!=JsonValueKind.Object || !PositiveId(t.P("SettlementGuid").Value())) ||
               towns.Select(t=>t.P("SettlementGuid").Value()).Distinct(StringComparer.Ordinal).Count()!=towns.Length ||
               towns.Where(t=>t.P("SettlementGuid").Value()==city).ToArray() is not [var c] || c.S("Status")!="City")return null;
        }
        var a=w.Before.P("Economy");var b=w.After.P("Economy");
        if(a.I("FixedPointScale")<=0 || a.I("FixedPointScale")!=b.I("FixedPointScale") ||
           a.P("MoneyNetExact").D() is not decimal former || b.P("MoneyNetExact").D() is not decimal current ||
           FoodForecast(w,money) is not {} forecast)return null;
        List<string> lines=["- **Updated this turn** Money="+Number(money)];
        if(forecast!="")lines.Add(forecast);
        // Reconstruct the entire signed notice, including other affected
        // cities. No part of it can be inferred from the displayed header.
        return EconomicUpdateLines(w,lines,former,current,true) is {} text?"\n"+text:null;
    }
}
