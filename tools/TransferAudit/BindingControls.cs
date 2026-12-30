using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    void ExerciseBinding(Action<bool,string> verify)
    {
        var a=orders.First(x=>x.S("Outcome")=="Applied" && x.S("ActionType")=="move_army");
        int t=a.I("Turn"),e=a.I("EmpireIndex");
        string root=$"turns/turn_{t:D4}/empire_{e}/";
        var doc=Directory.EnumerateFiles(Child(root),"execution_subphase_*.json")
            .Select(p=>Parse(File.ReadAllBytes(Child(root+Path.GetFileName(p)))))
            .Single(row=>row.S("ReceiptId")==a.S("ReceiptId"));
        verify(AlignExecution(a,doc,0,1,out var ticket) && SuccessfulOrder(ticket),"08.exact-execution");
        verify(!AlignExecution(a,doc,1,1,out _) && !AlignExecution(a,doc,0,2,out _),"08.ordinal");
        void Control(string name,Action<JsonNode> change){
            var copy=JsonNode.Parse(doc.GetRawText())!;change(copy);
            verify(!AlignExecution(a,JsonSerializer.SerializeToElement(copy),0,1,out _),"08."+name);
        }
        Control("receipt",n=>n["ReceiptId"]="other");
        Control("tool",n=>n["ToolCallId"]="other");
        Control("phase",n=>n["SubPhaseIndex"]=33);
        Control("round",n=>n["Round"]=-1);
        Control("seat",n=>n["EmpireIndex"]=17);
        Control("turn",n=>n["Request"]!["ExpectedTurn"]=0);
        Control("owner",n=>n["Response"]!["EmpireIndex"]=17);
        Control("actor",n=>n["Request"]!["Commands"]![0]!["Parameters"]!["armyGuid"]="0");
        Control("tile",n=>n["Request"]!["Commands"]![0]!["Parameters"]!["tileIndex"]="-2");
        Control("total",n=>n["Response"]!["TotalCommands"]=3);
        Control("phase-type",n=>n["PhaseKind"]="Barrier");
        Control("different-id",n=>n["Response"]!["Results"]![0]!["ActionId"]="other");
        Control("another-order",n=>n["Response"]!["Results"]![0]!["OrderType"]="OrderBattleMove");
        Control("classification",n=>n["Response"]!["Results"]![0]!["OutcomeKind"]=0);
        Control("message",n=>n["Response"]!["Results"]![0]!["VerificationMessage"]="not the receipt");
        Control("flag",n=>n["Response"]!["Results"]![0]!["EngineFailureFlags"]=new JsonArray("Invalid"));
        Control("post-value",n=>n["Response"]!["Results"]![0]!["PostOrderResponseValue"]=0);
    }
}
