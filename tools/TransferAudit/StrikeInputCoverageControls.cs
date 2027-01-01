using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // These synthetic declarations deliberately lack valid pages. They must
    // count as declarations without ever granting a verified observation.
    private static void StrikeInputCoverageControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> edit)
    {
        static J Data(object value)=>JsonSerializer.SerializeToElement(value);
        (J Order,J Tool) Refusal(int n,int round,string action,bool declare)
        {
            string key=n.ToString("D32",System.Globalization.CultureInfo.InvariantCulture);
            string id="synthetic-strike-"+n;
            var order=Data(new{ReceiptId=key,Turn=8,EmpireIndex=1,Round=round,SubPhase=round,
                SubPhaseIndex=1,PhaseKind="Interactive",ToolCallId=id,ActionId=id,ActionType=action,
                OrderType="PreFlightValidation",Outcome="Rejected",OrderResponse="OperationUnavailable",
                Succeeded=false,IsTimeout=false});
            var tool=Data(new{ReceiptId=key,Turn=8,EmpireIndex=1,Round=round,ProviderCallSequence=round,
                ToolCallId=id,ToolName="air_command",ErrorCode="OperationUnavailable",OrderRows=1,
                Succeeded=false,VerifiedActions=0,PendingVerification=false,IsEndTurnGate=false,
                ArgumentsJson=JsonSerializer.Serialize(new{op=action,squadronId="7",units="8",x=2,y=0})});
            if(declare)tool=edit(tool,x=>x["PreflightInput"]=new JsonObject{["Schema"]=1});
            return (order,tool);
        }

        var a=Refusal(1,1,"air_strike",true);
        var b=Refusal(2,1,"missile_strike",false);
        var c=Refusal(3,2,"nuclear_strike",false);
        var manifest=Data(new{GameId="synthetic",LastLoadId="example",Status="Paused"});
        var old=new{DiagnosticOnly=true,DeliveryCredit=0,Rows=Array.Empty<object>()};
        J[] Calls(J[] batch)=>batch.GroupBy(t=>t.I("ProviderCallSequence")).Select(g=>Data(new{
            CallSequence=g.Key,Turn=8,Round=g.Key,EmpireIndex=1,SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",
            CallIndexWithinTurn=g.Key,ReturnedToolDigests=g.Select(t=>ToolDigest(t.S("ToolCallId"),
                t.S("ToolName"),t.S("ArgumentsJson"))).ToArray()})).ToArray();
        void Case(string name,J[] orders,J[] tools,int total,int linked,int missing,int unresolved,int other,J[]? calls=null)
        {
            var trial=new Trial(new TransitControl(orders,tools),calls??Calls(tools),manifest);
            var report=Data(trial.WithPreflightInputs(old)).P("PreflightInputs");
            var counts=report.P("Coverage");
            verify(counts.I("RecordedRefusalRows")==total && counts.I("WithDeclaration")==linked &&
                counts.I("WithoutDeclaration")==missing && counts.I("UnresolvedRows")==unresolved &&
                counts.I("OtherDeclarations")==other && linked+missing+unresolved==total &&
                report.I("Declared")==linked+other && report.I("Matched")==0 && report.I("Unbound")==linked+other &&
                report.I("ExecutionCredit")==0 && report.I("DeliveryCredit")==0 && report.I("ScoreCredit")==0 &&
                trial.checks.Count==0 && trial.executionRequired==0 && trial.decisionImages.Count==0 &&
                !counts.GetRawText().Contains("synthetic-strike-",StringComparison.Ordinal),
                "317.preflight-coverage."+name);
        }
        var legacy=new Trial(new TransitControl([b.Order],[b.Tool]),Calls([b.Tool]),manifest);
        verify(ReferenceEquals(legacy.WithPreflightInputs(old),old),"317.preflight-coverage.no-declarations");
        Case("same-batch",[a.Order,b.Order],[a.Tool,b.Tool],2,1,1,0,0);
        Case("unmarked-round",[a.Order,c.Order],[a.Tool,c.Tool],2,1,1,0,0);
        Case("before-declaration",[b.Order,a.Order],[b.Tool,a.Tool],2,1,1,0,0);
        Case("null-page",[a.Order,c.Order],[a.Tool,edit(c.Tool,x=>x["PreflightInput"]=null)],2,1,1,0,0);
        Case("all-three",[a.Order,b.Order,c.Order],[a.Tool,b.Tool,c.Tool],3,1,2,0,0);
        Case("missing-tool",[a.Order,c.Order],[a.Tool],2,1,0,1,0);
        Case("wrong-seat",[a.Order,c.Order],[a.Tool,edit(c.Tool,x=>x["EmpireIndex"]=2)],2,1,0,1,0);
        Case("wrong-action",[a.Order,edit(c.Order,x=>x["ActionType"]="air_strike")],[a.Tool,c.Tool],2,1,0,1,0);
        Case("malformed",[a.Order,c.Order],[a.Tool,edit(c.Tool,x=>x["ArgumentsJson"]="{")],2,1,0,1,0);
        Case("duplicate-order",[a.Order,a.Order,c.Order],[a.Tool,c.Tool],3,0,1,2,1);
        Case("duplicate-tool",[a.Order,c.Order],[a.Tool,a.Tool,c.Tool],2,0,1,1,2);
        Case("missing-call",[a.Order,c.Order],[a.Tool,c.Tool],2,1,0,1,0,Calls([a.Tool]));
        Case("swapped-slots",[a.Order,b.Order],[a.Tool,b.Tool],2,0,0,2,1,Calls([b.Tool,a.Tool]));
        Case("wake",[edit(a.Order,x=>x["PhaseKind"]="WakeUp"),c.Order],[a.Tool,c.Tool],1,0,1,0,1);
        Case("native",[edit(a.Order,x=>x["OrderType"]="OrderAirStrike")],[a.Tool],0,0,0,0,1);
        Case("other-code",[edit(a.Order,x=>x["OrderResponse"]="SelectUnit")],[a.Tool],0,0,0,0,1);
    }
}
