using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The ordinary metric compares against the next Valid call in this session.
    // No failure payload, tool ID, message, or proposed order is read here.
    sealed record ReceiptWindow(int Turn,int Seat,int Phase,int Sender,int Round,int? FirstCall,
        int? FirstAttempts,int? ComparedCall,int? ComparedAttempts,string Kind,int ProviderDigests,
        int ToolRows,int ToolRowsWithOrders,bool SourceInventoryBound,int LegacyMessages,int LegacyBodies,
        bool AmbiguousPostSend,bool PriorUsageFlaggedUnknown);
    readonly List<ReceiptWindow> receiptWindows=[];

    static string? ReceiptBoundaryKind(J source,J first,J compared)
    {
        if(!first.Known())return null;
        if(!compared.Known())return "NoLaterValidCall";
        if(first.I("CallSequence")!=compared.I("CallSequence"))
            return first.I("HttpStatusCode")==200 && first.B("Succeeded") &&
                first.P("ParseSucceeded").ValueKind==System.Text.Json.JsonValueKind.False
                ? "SkippedRejectedReply" : "SkippedCall";
        if(source.I("Round")<1 || source.I("CallIndexWithinTurn")<1 ||
           first.I("Round")!=source.I("Round")+1 ||
           first.I("CallIndexWithinTurn")!=source.I("CallIndexWithinTurn")+1 ||
           first.S("PhaseKind")!=source.S("PhaseKind"))return "NonconsecutiveIndex";
        return first.I("Attempts")>1?"SeveralAttemptsOneCall":null;
    }

    void NoteReceiptWindow(J sender,J[] stream,J compared,J[] issued,int digests,bool bound,int offset)
    {
        if(issued.Length==0 && digests==0)return;
        int seq=sender.I("CallSequence");
        var first=stream.FirstOrDefault(c=>c.I("CallSequence")>seq);
        var kind=ReceiptBoundaryKind(sender,first,compared);
        if(kind==null && bound)return;
        var facts=checks.Skip(offset).Where(c=>c.Status=="Match").ToArray();
        receiptWindows.Add(new(sender.I("Turn"),sender.I("EmpireIndex"),sender.I("SubPhaseIndex"),
            seq,sender.I("Round"),first.Known()?first.I("CallSequence"):null,
            first.I("Attempts")>=0?first.I("Attempts"):null,compared.Known()?compared.I("CallSequence"):null,
            compared.I("Attempts")>=0?compared.I("Attempts"):null,kind??"UnboundSourceBatch",digests,
            issued.Length,issued.Count(t=>t.I("OrderRows")>0),bound,
            facts.Count(c=>c.Stage=="FeedbackInRequest"),facts.Count(c=>c.Stage=="WholeFeedbackBody"),
            first.S("FinalTransportStage")=="AmbiguousPostSend",
            first.List("PriorRetries").Any(k=>k.B("UpstreamUsageUnknown"))));
    }
}
