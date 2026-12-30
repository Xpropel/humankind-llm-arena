using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The JSONL audit row is a projection of a single item. The execution
    // sidecar also contains the original command and its native result.
    readonly Dictionary<(int,int),ILookup<string,(J row,string digest)>> evidenceBySeat=new();
    readonly List<object> executionPairs=new();
    int executionRequired,executionVerified;
    static bool OrderedPairs(J a,J b)
    {
        if(a.ValueKind!=JsonValueKind.Object || b.ValueKind!=JsonValueKind.Object || !UniqueKeys(a) || !UniqueKeys(b))return false;
        var x=a.EnumerateObject().OrderBy(p=>p.Name,StringComparer.Ordinal).ToArray();
        var y=b.EnumerateObject().OrderBy(p=>p.Name,StringComparer.Ordinal).ToArray();
        return x.Length==y.Length && x.Zip(y).All(p=>p.First.Name==p.Second.Name &&
            p.First.Value.ValueKind==JsonValueKind.String && p.Second.Value.ValueKind==JsonValueKind.String &&
            p.First.Value.GetString()==p.Second.Value.GetString());
    }
    static bool SameData(J x,J y)=>!x.Known()?!y.Known():y.Known() && JsonNode.DeepEquals(JsonNode.Parse(x.GetRawText()),JsonNode.Parse(y.GetRawText()));
    static bool AlignExecution(J a,J report,int position,int count,out J result)
    {
        result=default;
        if(!UniqueKeys(report) || a.S("ReceiptId").Length==0 || a.S("ToolCallId").Length==0 ||
           a.S("ActionId").Length==0 || a.S("ActionType").Length==0 || position<0 || position>=count ||
           report.S("ReceiptId")!=a.S("ReceiptId") || report.S("ToolCallId")!=a.S("ToolCallId") ||
           report.I("SubPhaseIndex")!=a.I("SubPhaseIndex") || report.I("SubPhase")!=a.I("SubPhase") ||
           report.S("PhaseKind")!=a.S("PhaseKind") || report.I("Round")!=a.I("Round") ||
           report.I("Turn")!=a.I("Turn") || report.I("EmpireIndex")!=a.I("EmpireIndex"))return false;
        var request=report.P("Request");var response=report.P("Response");
        var sent=request.List("Commands").ToArray();var all=response.List("Results").ToArray();
        if(request.I("ExpectedTurn")!=a.I("Turn") || response.I("Turn")!=a.I("Turn") ||
           response.I("EmpireIndex")!=a.I("EmpireIndex") || count!=sent.Length || count!=all.Length ||
           response.I("TotalCommands")!=count ||
           sent.Count(x=>x.S("ActionId")==a.S("ActionId"))!=1 || all.Count(x=>x.S("ActionId")==a.S("ActionId"))!=1)return false;
        var cmd=sent[position];var output=all[position];
        if(cmd.S("ActionId")!=a.S("ActionId") || cmd.S("ActionType")!=a.S("ActionType") ||
           !OrderedPairs(cmd.P("Parameters"),a.P("Parameters")))return false;
        string[] common={"ActionId","ActionType","Succeeded","IsTimeout","OrderType","OrderResponse","PostOrderResponse",
            "PostOrderResponseValue","EngineFailureFlags","FailureCode","ValidationFrame","ValidationStatus",
            "VerificationMessage","ObservedTargetDeath","ObservedTargetImpact","ObservedEndRound","ObservedEndDeployment","PathResultStatus",
            "ObservedBuyout","ObservedDisband","EngagementReceipt","ObservedLicenseChange","ObservedAirReport","ObservedPingAcknowledgement"};
        if(common.Any(k=>!SameData(a.P(k),output.P(k))))return false;
        foreach(var field in new[]{"ObservedBattleMove","ObservedWallBreach"})
            if(a.P(field).Known() && !SameData(a.P(field),output.P(field)))return false;
        int status=a.S("Outcome") switch{"Applied"=>1,"Rejected"=>0,"PendingOrUnverified"=>2,_=>-1};
        if(status<0 || output.I("OutcomeKind")!=status || status==1 && !SuccessfulOrder(output))return false;
        result=output;
        return true;
    }
    (J row,string digest)[] SidecarsFor(J a)
    {
        int t=a.I("Turn"),e=a.I("EmpireIndex");
        if(!evidenceBySeat.TryGetValue((t,e),out var sidecars)){
            string folder=$"turns/turn_{t:D4}/empire_{e}/";
            var data=new List<(J row,string digest)>();
            foreach(string file in Directory.EnumerateFiles(Child(folder),"execution_subphase_*.json")){
                byte[] bytes=ReadPublishedBytes(Child(folder+Path.GetFileName(file)));
                J doc=Parse(bytes);
                Require(UniqueKeys(doc),"Duplicate execution fields");
                data.Add((doc,Digest(bytes)));
            }
            sidecars=data.ToLookup(x=>x.row.S("ReceiptId"),StringComparer.Ordinal);
            evidenceBySeat.Add((t,e),sidecars);
        }
        return sidecars[a.S("ReceiptId")].ToArray();
    }

    J NativeReceipt(J a,int position,int count,int frame,J tool)
    {
        int t=a.I("Turn"),e=a.I("EmpireIndex"),r=a.I("Round");
        executionRequired++;
        var hits=SidecarsFor(a);J raw=default;
        bool agreed=hits.Length==1 && AlignExecution(a,hits[0].row,position,count,out raw);
        if(agreed)executionVerified++;
        string label=hits.Length==0?"Missing":hits.Length>1?"Ambiguous":agreed?"Match":"Mismatch";
        CheckValue("ExecutionPair",t,e,r,frame,a.S("ActionType"),"1",agreed?"1":"0",label);
        var clock=LocateOrderClocks(a.S("Outcome"),frame,tool.At("Delivery.InputFrame").ValueKind==JsonValueKind.Number?
            tool.P("Delivery").I("InputFrame"):-1,agreed,raw);
        executionPairs.Add(new{Turn=t,Seat=e,Round=r,Frame=frame,Ordinal=position,Count=count,Action=a.S("ActionType"),Disposition=a.S("Outcome"),
            FrameBasis=clock.Basis,NativeValidationFrame=clock.Validation,ToolInputFrame=clock.Batch,ActionResultFrame=clock.Result,
            SubPhaseIndex=a.I("SubPhaseIndex"),Sequence=tool.I("ProviderCallSequence"),
            ActionDigest=agreed?Digest(a.S("ActionId")):null,
            Outcome=label,NativeMove=raw.P("ObservedBattleMove").Known(),NativeBreach=raw.P("ObservedWallBreach").Known(),
            SHA256=hits.Length==1?hits[0].digest:null});
        return agreed?raw:default;
    }
}
