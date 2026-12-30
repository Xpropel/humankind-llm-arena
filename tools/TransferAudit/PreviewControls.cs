using System.Text.Json;
using static Source;
internal sealed partial class Trial
{
    static void PreviewControls(Action<bool,string> check)
    {
        var row=JsonSerializer.SerializeToElement(new{ToolName="battle_preview",ArgumentsJson="{\"maxTurns\":2}",Succeeded=true,
            OrderRows=0,Delivery=new{InputFrame=23}});
        string text="- Direct attack order = UNVERIFIED. No order sent.\n- Origin tile=318 PathResultStatus=Success frame=28\n"+
            "[DirectEngagementPreview] Status=NotChecked at the army's current position. No order sent.\n"+
            "[ApproachRoutePreview] Status=Confirmed maxTurns=2 — EntireRouteVisible preserved; no fog path revealed. "+
            "Matchup=Confirmed at approach tile 318. Pathfinding did not validate a movement attack order.\n"+
            "[BattleCreationEligibility] Visible=true@F28 | Previewable=true | DirectOrderValid=unverified@F28 | GoToOrderValid=unverified | PublicReason=none";
        check(RoutedPreviewAudit(row,text)=="Separated","preview.separated");
        foreach(var k in new[]{"=unverified |","@F28","tile 318.","Status=NotChecked","frame=28","Direct attack order = UNVERIFIED",
            "maxTurns=2","PathResultStatus=Success","did not validate","DirectOrderValid=unverified"})
            check(RoutedPreviewAudit(row,text.Replace(k,"x"))!="Separated","preview.no-"+k);
        check(RoutedPreviewAudit(row,text.Replace("GoToOrderValid=unverified","GoToOrderValid=true"))=="UnvalidatedOrderClaim" &&
            RoutedPreviewAudit(row,text.Replace("frame=28","frame=19"))!="Separated" &&
            RoutedPreviewAudit(row,text+"\nGoToOrderValid=true")=="UnvalidatedOrderClaim","preview.claims");
        var refusal=JsonSerializer.SerializeToElement(new{ToolName="battle_preview",ArgumentsJson="{\"maxTurns\":2}",Succeeded=false,
            ErrorCode="BattlePreviewUnavailable",OrderRows=0,Delivery=new{InputFrame=23}});
        string none="UnavailableReason=`ApproachUnavailable`. No combat verdict was returned. NO order was dispatched.\n"+
            "[ApproachRoutePreview] Status=Unavailable\nGoToOrderValid=unknown";
        check(RoutedPreviewAudit(refusal,none)=="Withheld","preview.withheld");
        foreach(string k in new[]{"maxTurns=2","forcedPenultimateTile","PathResultStatus=Fail","acceptHostileAtDestination","Matchup=Confirmed"})
            check(RoutedPreviewAudit(refusal,none+k)=="ContradictoryRefusal","preview.reject-"+k);
    }
}