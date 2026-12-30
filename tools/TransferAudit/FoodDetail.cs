using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // Reconstruct the one additional line only from the bound player readings.
    // The original payment, jobs, quote and multi-city shift checks still run.
    static bool CompleteFoodReceipt(ActionWitness w,CashPurchase c)
    {
        var lines=w.Body.Split('\n');
        if(w.Delivery!=null || lines.Length is not (5 or 6) || !FoodAsset(w,c) ||
            ReadFood(w.Before,c.First) is not {} x || ReadFood(w.After,c.Last) is not {} y ||
            c.Last.List("ActiveStatuses").ToArray() is not [var status])return false;
        var scale=w.Before.P("Economy").I("FixedPointScale");
        bool Valid(decimal n)=>scale>0 && n>int.MinValue/(decimal)scale && n<int.MaxValue/(decimal)scale &&
            decimal.Truncate(n*scale)==n*scale;
        if(!Valid(x.Meal) || !Valid(y.Meal) || !Valid(x.Growth) || !Valid(y.Growth) || !Valid(x.Stock) || !Valid(y.Stock))return false;
        var retained=c.First.List("ConstructionQueue").Skip(1).ToArray();
        var tail=c.Last.List("ConstructionQueue").ToArray();
        if(retained.Length!=tail.Length || !tail.Select((row,i)=>SameQueueItem(retained[i],row,false) &&
            row.S("Category")==retained[i].S("Category") && row.I("TargetColumn")==retained[i].I("TargetColumn") &&
            row.I("TargetRow")==retained[i].I("TargetRow")).All(ok=>ok))return false;
        string label=tail.Length==0?"Queue now empty":"Current [0] constructionId="+tail[0].P("ConstructionId").Value()+
            (tail[0].S("Category")=="EmpireWideConstructionParticipation"?" (shared project)":"");
        string expected=$"City {c.City} F{w.Before.P("Meta").I("SandboxFrame")} -> F{w.Frame} | "+
            $"Bought [0] {c.Item} (constructionId={c.Construction}) | {label} | "+
            $"Food output {Number(x.Meal)} -> {Number(y.Meal)} | Net growth {Number(x.Growth)} -> {Number(y.Growth)}/t | "+
            $"Growth stock {Number(x.Stock)} -> {Number(y.Stock)}. At F{w.Frame} {status.S("DefinitionName")} is running "+
            $"(applied T{status.I("TurnWhenApplied")}, {status.I("RemainingTurns")} of {status.I("InitialDuration")} turns left). "+
            "Other events may affect these readings.";
        return lines[2]==expected && FoodReceipt(w with{Body=string.Join('\n',lines.Where((_,i)=>i!=2))},c);
    }
}
