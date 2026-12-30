using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Inspect a complete, immediately acknowledged first result. An alert
    // without a signed boundary remains diagnostic, even with a matching suffix.
    bool TenetCashNotice(ActionWitness w,J tool,Promotion result)
    {
        if(tool.ValueKind!=JsonValueKind.Object || w.Phase!=1 || w.Delivery!=null || !UniqueKeys(tool) ||
           tool.I("ProviderCallSequence")<=0 || w.ExactReceiver<=tool.I("ProviderCallSequence") ||
           tool.S("ToolName")!="pick_tenet" || tool.S("ToolCallId")!=w.Primary.S("ActionId") ||
           tool.S("ToolCallId")=="" || tool.S("ReceiptId")=="" || !tool.B("Succeeded") || tool.S("ErrorCode")!="" ||
           tool.P("PendingVerification").ValueKind!=JsonValueKind.False || tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
           tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 || tool.I("Round")!=w.Round ||
           tool.I("Turn")!=w.T || tool.I("EmpireIndex")!=w.Seat || tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() ||
           tool.P("SubPhaseIndex").ValueKind!=JsonValueKind.Undefined && tool.I("SubPhaseIndex")!=w.Phase ||
           !SameData(tools.FirstOrDefault(t=>t.I("ProviderCallSequence")==tool.I("ProviderCallSequence")),tool) ||
           !DraftCancellationClock(tool,w.Before,w.After) || !MemoryName(result.Choice) ||
           !UniqueKeys(w.Primary) || w.Primary.I("OutcomeKind")!=1)return false;
        var d=tool.P("Delivery");var tag=d.P("OrderText");
        var a=w.Before;var b=w.After;var e=a.P("Economy");var f=b.P("Economy");var m=a.P("Meta");
        string main="SUCCESS: "+w.Primary.S("VerificationMessage");
        if(!UniqueKeys(d) || !UpperDigest(d.S("BodySha256")) || VerifiedBody(d,w.Body)!=w.Body ||
           new[]{"MovementAlert","ReadAlert","PanelAlert","March"}.Any(k=>d.P(k).Known()) ||
           w.Body.Any(c=>c!='\n' && (char.IsControl(c) || c is '\u2028' or '\u2029')) ||
           w.Body.Split("SUCCESS: ",StringSplitOptions.None).Length!=2 || PromotionText(main,result)!=true ||
           !Price39(e,"MoneyStock",out var cash) || PlayerCash(a)!=cash || PlayerCash(b)!=cash ||
           !Price39(f,"MoneyStock",out var later) || later!=cash || !Price39(e,"MoneyNet",out var net) ||
           !Price39(f,"MoneyNet",out var afterNet) || afterNet!=net ||
           !Price39(e,"ResearchNet",out var science) || !Price39(f,"ResearchNet",out var next) || next!=science)return false;

        bool framed=tag.Known();
        var lines=w.Body.Split('\n');
        int offset=framed?1:0;
        if(lines.Length!=offset+5 || lines[^1]!=main || lines[^2]!="" ||
           lines[offset]!="- **Updated this turn** Money="+Number(cash) ||
           DetailedTradeForecast(w with{After=a,Frame=result.Start},cash,lines[offset+1],true)==null ||
           !TenetMacro(lines[offset+2],net))return false;
        if(framed){
            string label=FormattableString.Invariant($"- Before pick_tenet at F{result.Start} O{m.I("SeatObservationSequence")}, your treasury was {cash:G29} Money. The following changes were already visible before this order.");
            if(lines[0]!=label || !tag.P("Leading").Known() || tag.P("Trailing").Known() ||
               FramedBody(d,w.Body,w.Kind,w.Primary.S("VerificationMessage"))!=main)return false;
        }else if(tag.ValueKind!=JsonValueKind.Undefined)return false;

        void Note(string field,string scope)=>CheckValue("TenetNotice",w.T,w.Seat,w.Round,w.Frame,field,"",scope,"DiagnosticOnly");
        Note("SignedPrimary",framed?"FramedChoiceTierAndFollowers":"ExactSuffixNoRecordedBoundary");
        Note("CurrentTreasuryAndPrices","ObservedBeforeSubmission");
        Note("PriorMoneyNet","ReportedOnlyNoPriorViewBinding");
        if(!TenetSites(result))Note("HolySites","AbsentNoUsableCountAndCapPair");
        return framed;
    }

    static bool TenetSites(Promotion r)=>r.Past.Count>=0 && r.Now.Count>=0 &&
        r.Past.Cap>=r.Past.Count && r.Now.Cap>=r.Now.Count;

    // The first rate is the historical text, not an independently witnessed
    // prior observation. Confirm the current rate without dating the earlier one.
    static bool TenetMacro(string line,decimal net)
    {
        static string Rate(decimal n)=>n.ToString("+0.0###########################;-0.0###########################;0.0",CultureInfo.InvariantCulture);
        const string lead="  - *Empire Macro Shift vs previous observation `[L2.3]`*: MoneyNet `";
        string end="->"+Rate(net)+"/t`";
        if(line.Length<=lead.Length+end.Length || line.Length>lead.Length+end.Length+36 ||
           !line.StartsWith(lead,StringComparison.Ordinal) || !line.EndsWith(end,StringComparison.Ordinal))return false;
        string before=line[lead.Length..^end.Length];
        return decimal.TryParse(before,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,
               CultureInfo.InvariantCulture,out var earlier) && earlier!=net && before==Rate(earlier);
    }
}
