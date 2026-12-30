using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Extra diagnostic only, never an ordinary tool reply or evidence of current queue state.
    static bool MovedQueueOrigin(J call,J[] batch,J tool,J order,int input,int frame,string game,string load)
    {
        if(order.S("ActionType")!="reorder_construction" || order.S("OrderType")!="OrderMoveConstructionInConstructionQueue" ||
           !SuccessfulOrder(order) || order.S("ActionId")!=tool.S("ToolCallId")+"_0" ||
           order.S("PhaseKind")!="Interactive" || order.I("SubPhase")!=tool.I("Round") ||
           batch.Length<2 || batch.Length>16 || !batch[0].Equals(tool) ||
           batch[1..^1].Any(x=>x.S("ToolName") is not ("save_notes" or "send_feedback")) ||
           !QueueWakeScope(call,batch,tool,order,input,frame,game,load,true))return false;
        var d=tool.P("Delivery");var gate=batch[^1].P("Delivery");
        if(CivicPanelClock(d,"Input") is not {} begin || CivicPanelClock(d,"Returned") is not {} end ||
           CivicPanelClock(gate,"Input") is not {} accepted || CivicPanelClock(gate,"Returned")!=accepted ||
           begin.Time>=end.Time || end.Time>=accepted.Time ||
           !UpperDigest(d.S("BodySha256")) || d.I("BodyChars")<1 ||
           batch.Any(x=>x.S("ErrorCode")!="" || x.P("PendingVerification").ValueKind!=JsonValueKind.False) ||
           batch[1..^1].Any(x=>CivicPanelClock(x.P("Delivery"),"Input")!=end ||
                                  CivicPanelClock(x.P("Delivery"),"Returned")!=end))return false;
        J arg;try{arg=Parse(tool.S("ArgumentsJson"));}catch(JsonException){return false;}
        var p=order.P("Parameters");
        bool Slot(string key)=>arg.P(key).ValueKind==JsonValueKind.Number && arg.P(key).TryGetInt32(out int value) &&
           value>=0 && value.ToString(System.Globalization.CultureInfo.InvariantCulture)==p.S(key+"Index");
        return UniqueKeys(arg) && WholeObject(arg,4) && arg.S("op")=="move" && UniqueKeys(p) &&
           PositiveId(p.S("settlementGuid")) && p.S("settlementGuid")==arg.P("cityId").Value() &&
           p.S("expectedQueue")!="" && Slot("from") && Slot("to") && arg.I("from")!=arg.I("to");
    }

    static bool MovedQueueDetail(J order,string edit)
    {
        var p=order.P("Parameters");
        string label=$" cityId={p.S("settlementGuid")} moved from=[{p.S("fromIndex")}] to=[{p.S("toIndex")}]=";
        return edit.StartsWith(label,StringComparison.Ordinal) && edit.Length<=560 &&
           edit.Split(" queueSize=").Length==2 && edit.IndexOfAny(['\r','\n'])<0;
    }

    static bool MovedQueueDestination(J[] batch,J receiver,J[] following,J request,string expected)
    {
        if(!QueueWakeReceiver(batch[0],receiver) || !Valid(receiver) ||
           !CivicPanelMenu(receiver,request,out var menu) ||
           request.List("messages").ToArray() is not [var sys,var user] || sys.S("role")!="system" ||
           user.S("role")!="user" || user.S("content").Split(QueueMarker,StringSplitOptions.None).Length!=2 ||
           user.S("content").Split(expected,StringSplitOptions.None).Length!=2 ||
           following.Length==0 || CivicPanelClock(batch[^1].P("Delivery"),"Returned") is not {} gate ||
           CivicPanelClock(following[0].P("Delivery"),"Input") is not {} heard ||
           heard.Frame<gate.Frame || heard.Observation<=gate.Observation || heard.Time<=gate.Time)return false;
        var ids=receiver.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        return OneToOne(following,ids) && following.Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),
                 x.S("ArgumentsJson"))).SequenceEqual(ids,StringComparer.OrdinalIgnoreCase) &&
           following.All(x=>x.I("ProviderCallSequence")==receiver.I("CallSequence") &&
              Binds(x,receiver.I("Turn"),receiver.I("EmpireIndex"),1,ids,menu)) &&
           QueueWakeDelivery(batch[0],receiver,request,expected)=="Match";
    }
}
