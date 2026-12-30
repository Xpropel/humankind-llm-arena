internal sealed partial class Trial
{
    // A wake uses a separate receipt. Turn release and end of a turn do not
    // promise an ordinary next request. A missing response still counts.
    static bool OrdinaryReply(Check line)=>line.Stage=="FeedbackInRequest" &&
        line.Status is not ("TurnClosed" or "LastBatch" or "WakeBoundary");
    static bool ComparableReply(Check line)=>OrdinaryReply(line) && line.Status!="Pending";
    static bool ZeroExclusions(Observation? a,Observation? b)=>a is {Excluded:0} && b is {Excluded:0};
    void ReplyCoverageTests(Action<bool,string> check)
    {
        Check Item(string status)=>new("FeedbackInRequest",9,0,1,72,"map_hex",status,"","");
        foreach(string status in new[]{"TurnClosed","LastBatch","WakeBoundary"})
            check(!OrdinaryReply(Item(status)) && !ComparableReply(Item(status)),"161.boundary-"+status);
        foreach(string status in new[]{"Match","NoFollowingRequest","Missing","Mismatch","UnboundBody","Unknown",""})
            check(OrdinaryReply(Item(status)) && ComparableReply(Item(status)),"161.eligible-"+status);
        check(OrdinaryReply(Item("Pending")) && !ComparableReply(Item("Pending")),"161.in-flight");
        foreach(string status in new[]{"WakeReceipt","WholeFeedbackBody","FeedbackFacts"})
            check(!ComparableReply(Item("Match") with { Stage=status }),"161.wrong-stage-"+status);
        var sample=new[]{Item("TurnClosed"),Item("Pending"),Item("Match"),Item("WakeBoundary"),Item("Missing"),Item("LastBatch")};
        check(sample.Count(OrdinaryReply)==3 && sample.Count(ComparableReply)==2 &&
            sample.Count(c=>ComparableReply(c) && c.Status=="Match")==1,"161.mixed");
        var left=new Observation(9,0,72,"AsOf",true,0,0,0,0);var right=left with { Frame=75 };
        check(ZeroExclusions(left,right),"161.complete");
        check(!ZeroExclusions(null,right) && !ZeroExclusions(left,null),"161.missing");
        check(!ZeroExclusions(left with {Excluded=1},right) && !ZeroExclusions(left,right with{Excluded=1}),"161.outside");
        ReceiptGapControls(check);
    }
}
