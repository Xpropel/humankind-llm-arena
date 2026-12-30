using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Presence of this notice must be established from the bound receipt itself.
    // Never infer delivery from the next request's state or from another time.
    static string ReportedInvestorNotice(ActionWitness w,InvestorChange c,J row,J tool)
    {
        int seq=tool.I("ProviderCallSequence");
        if (w.Phase!=1 || w.Delivery!=null || seq<=0 || w.ExactReceiver<=seq ||
            tool.S("ToolName") is not ("develop_deposit" or "use_affinity") || !QueueReceiptKey(tool.S("ReceiptId")) ||
            !CampListingPosted(w,row,tool) || !UniqueKeys(tool) ||
            new[]{"OrderText","ReadAlert","PanelAlert","MovementAlert"}.Any(k=>tool.P("Delivery").P(k).Known()) ||
            c.Before.Home.S("Status")!="City" || c.After.Home.S("Status")!="City" ||
            InvestorReadingsText(w,c) is not {Length:>0} details || c.Before.Influence-c.After.Influence!=c.Before.Price ||
            c.Before.Money!=c.After.Money || c.After.Produced<=c.Before.Produced ||
            c.After.Access-c.Before.Access!=c.After.Produced-c.Before.Produced)return "";
        var a=w.Before.At("EraAndCulture.PowerInvestor");var b=w.After.At("EraAndCulture.PowerInvestor");
        int scale=w.Before.P("Economy").I("FixedPointScale");
        if (a.S("FailureFlags")!="None" || !a.List("Deposits").Any() || b.S("FailureFlags")!="ActionNotReady" ||
            !HasRows(b,"Deposits") || b.List("Deposits").Any() || a.I("CompletedInvestments")<0 ||
            (long)a.I("CompletedInvestments")+1!=b.I("CompletedInvestments") ||
            !Price39(a,"Stock",out var stock) || !Price39(a,"Threshold",out var limit) ||
            !Price39(b,"Stock",out var used) || !Price39(b,"Threshold",out var limit2) ||
            stock<=0 || stock!=limit || limit!=limit2 || used!=0 || scale<=0 || limit>=int.MaxValue/(decimal)scale ||
            limit*scale!=decimal.Truncate(limit*scale))return "";
        string note=FormattableString.Invariant($" F{w.Frame} Power Investor meter 0/{limit:G29} (ActionNotReady). No tile is ready. Recheck before investing again.");
        return w.Primary.S("VerificationMessage").Split('\n',2)[0]==InvestorBuildLine(c)+details+note ? note : "";
    }
}
