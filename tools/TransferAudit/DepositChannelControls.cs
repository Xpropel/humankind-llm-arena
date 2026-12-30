using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void DepositChannelControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        var a=JsonSerializer.SerializeToElement(new{ActionType="buyout_available_construction",ActionId="site",OrderType="",
            OrderResponse="BridgeRejected",Succeeded=false,IsTimeout=false,
            Message="Direct Money buyout is not allowed by native settlement UI rules (ChannelDenied(flags=None, status=Camp, captured=False)).",
            PostOrderResponse=(string?)null,PostOrderResponseValue=(int?)null,FailureCode=(string?)null,
            EngineFailureFlags=(string[]?)null,ValidationFrame=(int?)null,ValidationStatus=(string?)null,
            ValidationReadings=(string?)null,PathResultStatus=(string?)null,ObservedBuyout=(string?)null});
        bool Test(J x)=>ChannelNoPost(x,"Money","Camp");
        check(Test(a),"40.bound-channel-decline");
        foreach(string field in new[]{"ActionType","ActionId","OrderType","OrderResponse","Succeeded","IsTimeout","Message",
            "PostOrderResponse","PostOrderResponseValue","FailureCode","EngineFailureFlags","ValidationFrame",
            "ValidationStatus","ValidationReadings","PathResultStatus","ObservedBuyout"}){
            check(!Test(edit(a,n=>n.AsObject().Remove(field))),"40.missing."+field);
            check(!Test(edit(a,n=>n[field]=field=="ActionId"?"":"changed")),"40.wrong."+field);
        }
        check(!ChannelNoPost(a,"Influence","Camp") && !ChannelNoPost(a,"Money","City") &&
            !ChannelNoPost(a,"Money","BeingSettled") && !ChannelNoPost(a,"Population","Camp"),"40.wrong-selector");
    }
}
