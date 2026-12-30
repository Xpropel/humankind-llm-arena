using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record OrderClocks(string Basis,int? Validation,int? Batch,int? Result);
    static OrderClocks LocateOrderClocks(string disposition,int frame,int input,bool paired,J receipt)
    {
        int? displayed=disposition=="Applied" && frame>=0?frame:null;
        int? validation=paired && receipt.I("ValidationFrame")>=0?receipt.I("ValidationFrame"):null;
        int? origin=input>=0?input:null;
        // Frame is kept for callers that depend on the historical grouping.
        // A batch input frame must not become a rejection or validation time.
        string basis=displayed.HasValue?"ActionResultView":
            disposition is "Rejected" or "PendingOrUnverified" && origin==frame?"ToolInput":"Unknown";
        return new(basis,validation,origin,displayed);
    }
    static void CheckOrderClockControls(Action<bool,string> check)
    {
        J Data(object x)=>System.Text.Json.JsonSerializer.SerializeToElement(x);
        J ok=Data(new{ValidationFrame=773});
        check(LocateOrderClocks("Rejected",766,766,true,ok)==new OrderClocks("ToolInput",773,766,null),"169.later-order");
        check(LocateOrderClocks("Applied",779,766,true,ok)==new OrderClocks("ActionResultView",773,766,779),"169.result");
        check(LocateOrderClocks("Applied",779,766,false,ok)==new OrderClocks("ActionResultView",null,766,779),"169.unbound");
        check(LocateOrderClocks("PendingOrUnverified",766,766,true,ok)==new OrderClocks("ToolInput",773,766,null),"169.pending");
        check(LocateOrderClocks("Rejected",773,766,true,ok).Basis=="Unknown","169.mixed");
        check(LocateOrderClocks("Rejected",-1,-1,true,ok)==new OrderClocks("Unknown",773,null,null),"169.no-input");
        check(LocateOrderClocks("Other",766,766,true,ok).Basis=="Unknown","169.no-disposition");
        check(LocateOrderClocks("Applied",0,0,true,Data(new{ValidationFrame=0}))==new OrderClocks("ActionResultView",0,0,0),"169.zero");
        int n=0;
        foreach(var invalid in new[]{Data(new{}),Data(new{ValidationFrame=-1}),Data(new{ValidationFrame=(int?)null}),
            Data(new{ValidationFrame="773"}),Data(new{ValidationFrame=7.73}),Data(new{ValidationFrame=long.MaxValue})})
            check(LocateOrderClocks("Rejected",766,766,true,invalid).Validation==null,"169.unknown-"+(++n));
    }
}
