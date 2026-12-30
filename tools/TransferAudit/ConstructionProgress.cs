using System.Text.RegularExpressions;

internal sealed partial class Trial
{
    static string NewSiteStatus(string body)
    {
        string header=body.Split('\n')[0];
        const string first="Started outpost construction";
        if(!header.Contains(first,StringComparison.Ordinal))
            return Match(header,@"Founded (Camp|City|BeingSettled) settlementId=");
        string status=Match(header,@"Started outpost construction settlementId=\d+ at \(\d+,\d+\) in territory \d+\. Status (BeingSettled)\. Construction is still in progress\.");
        if(status!="BeingSettled" || header.Contains("Founded ",StringComparison.Ordinal) ||
            header.IndexOf(first,StringComparison.Ordinal)!=header.LastIndexOf(first,StringComparison.Ordinal))return "";
        return status;
    }

    static void ConstructionStatusControls(Action<bool,string> check)
    {
        const string h="SUCCESS: Started outpost construction settlementId=1025 at (4,32) in territory 28. Status BeingSettled. Construction is still in progress.";
        check(NewSiteStatus(h)=="BeingSettled","41.in-progress");
        foreach(var status in new[]{"BeingSettled","Camp","City"})
            check(NewSiteStatus("SUCCESS: Founded "+status+" settlementId=1025 at (4,32) in territory 28.")==status,"41.legacy."+status);
        check(NewSiteStatus(h.Replace("BeingSettled","Camp"))=="","41.wrong-status");
        check(NewSiteStatus(h.Replace(" Construction is still in progress.",""))=="","41.missing-progress");
        check(NewSiteStatus(h+" Founded Camp settlementId=1025")=="","41.mixed-completion");
        check(NewSiteStatus(h+h)=="","41.duplicate-progress");
        check(NewSiteStatus(h.Replace("(4,32)","(4,)"))=="","41.missing-coordinate");
    }
}
