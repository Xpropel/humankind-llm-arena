using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The archived verdict is not proof of delivery. This run is deliberately
    // outside the live scorecard and never reads private provider text.
    internal int ReplayAttacks(bool allManual=false)
    {
        Require(!live && !Directory.Exists(output),"Closed archive and fresh destination required");
        bool Selected(J a)=>allManual
            ?a.S("ActionType") is "battle_tactical" or "confirm_battle" or "retreat_battle" or "manage_siege"
            :a.S("ActionType")=="battle_tactical" && a.At("Parameters.operation").Value() is "attack_unit" or "move_attack";
        var sample=orders.Where(a=>a.S("Outcome")=="Applied" && Selected(a)).ToArray();
        Require(sample.Length>0,"No manual attacks");
        perturbAttacks=true;
        foreach(var a in sample){
            var t=a.I("Turn");var seat=a.I("EmpireIndex");var r=a.I("Round");var proofId=a.S("ReceiptId");
            var bound=tools.Where(x=>x.S("ToolName") is ("battle_command" or "siege_command") && x.S("ReceiptId")==proofId && proofId.Length>0 &&
                x.I("Turn")==t && x.I("EmpireIndex")==seat && x.I("Round")==r &&
                x.S("ToolCallId")==a.S("ToolCallId") && x.S("ToolCallId")!="").ToArray();
            Require(bound.Length==1 && bound[0].I("OrderRows")==1,"Ambiguous action binding");
            CompareActions(t,seat,a.I("SubPhaseIndex"),r,bound[0],a.S("VerificationMessage"),null);
        }
        Require(outcomes.Count==sample.Length,"Incomplete battle replay");
        Directory.CreateDirectory(output);
        var stats=new {Source=id,Scope="Archived response only. No live input, transmission or provider claim.",
            Total=sample.Length,Exact=outcomes.Count(x=>x.State=="Match" && x.Returned=="Match" && x.Acknowledged=="Match"),
            Unknown=checks.Count(c=>c.Stage=="UnmappedOrder"),Conflicts=checks.Count(c=>c.Status=="Mismatch"),
            MissingEvent=checks.Count(c=>c.Key.EndsWith(".SingleReceipt") && c.Status!="Match"),Checks=checks,Outcomes=outcomes,Controls=attackControls,FailedControls=missedAttacks.ToArray(),Executions=executionPairs};
        File.WriteAllText(Path.Combine(output,allManual?"historical-battles.json":"historical-attacks.json"),JsonSerializer.Serialize(stats));
        Console.WriteLine($"Archived {stats.Total} exact {stats.Exact} unmapped {stats.Unknown} differences {stats.Conflicts} missing or multiple events {stats.MissingEvent}");
        Console.WriteLine($"Controls {attackControls} missed {missedAttacks.Count}");
        return stats.Conflicts!=0 || stats.Unknown!=0 || missedAttacks.Count>0 ?1:0;
    }
}
