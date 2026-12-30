using System.Globalization;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The delivery proves the label and its binding. It cannot independently
    // attest to movement points, lock state, or the cause of a refusal.
    const string InputNoteHeading="Own-army observation from the input snapshot";
    static string PreviewInputLabel(J tool,string body)
    {
        var d=tool.P("Delivery");
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),f=d.I("InputFrame");
        if(tool.S("ToolName")!="battle_preview" || !UniqueKeys(tool) ||
           tool.P("Succeeded").ValueKind!=System.Text.Json.JsonValueKind.False ||
           tool.S("ErrorCode")!="BattlePreviewUnavailable" || tool.I("OrderRows")!=0 ||
           t<1 || e<0 || tool.I("Round")<1 || f<0 || d.I("ReturnedFrame")!=f ||
           d.I("InputObservation")<1 || d.I("ReturnedObservation")!=d.I("InputObservation") ||
           Stamp(d,"InputCapturedAtUtc")==null || Stamp(d,"InputCapturedAtUtc")!=Stamp(d,"ReturnedCapturedAtUtc") ||
           VerifiedBody(d,body)!=body || string.IsNullOrWhiteSpace(tool.S("ArgumentsJson")))return "Unbound";
        var a=Parse(tool.S("ArgumentsJson"));
        if(!UniqueKeys(a) || !ulong.TryParse(a.S("armyId"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
            id==0 || a.S("armyId")!=id.ToString(CultureInfo.InvariantCulture))return "Unbound";
        string status=PanelAnswer(tool,body,out var reply);
        if(status is "InvalidPanelProof" or "UnseparatedNotice")return status;
        string normalized=reply.Replace("\r\n","\n");
        // In an active battle the host frames a read-only preview at the
        // input seat's clock. The digest above always covers the full body.
        string header=FormattableString.Invariant($"[Player view T{t} E{e} F{f}]\n");
        if(normalized.StartsWith(header,StringComparison.Ordinal))normalized=normalized[header.Length..];
        if(normalized.Contains("[Player view",StringComparison.OrdinalIgnoreCase) ||
           normalized.Contains("[Panel input",StringComparison.OrdinalIgnoreCase) ||
           normalized.Contains("[Superseded",StringComparison.OrdinalIgnoreCase))return "Unbound";
        const string verdict="ERROR [BattlePreviewUnavailable] RequestBattlePreview returned IsValid=false and IsFinished=false.";
        const string eligibility="[BattleCreationEligibility] Visible=true@F";
        if(!normalized.StartsWith(verdict,StringComparison.Ordinal) || normalized.Contains('\r') ||
            normalized.Contains("Your observations at frame") ||
            normalized.Split("Own-army observation").Length!=2 || normalized.Split("IsLocked=").Length!=2 ||
            normalized.Split("MP=").Length!=2 || normalized.Split("armyId=").Length!=2 ||
            normalized.Split("[BattleCreationEligibility]").Length!=2)return "Unbound";
        var lines=normalized.Split('\n');
        if(lines.Length<3 || !lines[1].StartsWith(InputNoteHeading,StringComparison.Ordinal))return "Unbound";
        var state=lines.SingleOrDefault(s=>s.StartsWith(eligibility,StringComparison.Ordinal));
        if(state==null)return "Unbound";
        string frame=Match(state,@"^\[BattleCreationEligibility\] Visible=true@F([0-9]{1,10}) \| Previewable=false \| ");
        if(!int.TryParse(frame,NumberStyles.None,CultureInfo.InvariantCulture,out var n) ||
            n.ToString(CultureInfo.InvariantCulture)!=frame ||
            !new[]{"unverified","omitted","unknown"}.Any(value=>state==$"{eligibility}{frame} | Previewable=false | DirectOrderValid=unverified@F{frame} | GoToOrderValid={value} | PublicReason=none (boolean-only refusal; engine supplied no reason)"))return "Unbound";
        string prefix=FormattableString.Invariant($"{InputNoteHeading} T{t} E{e} F{f} (preview F{n}). armyId={id} has IsLocked=");
        if(!lines[1].StartsWith(prefix,StringComparison.Ordinal))return "Unbound";
        const string mp=@"(?:unknown|0\.0|\x60[0-9]+\.[0-9]/[0-9]+\.[0-9]\x60 \(\x60[0-9]+(?:\.[0-9]+)?(?:E[+-][0-9]+)?%\x60\)|\x60<0\.1/[0-9]+\.[0-9]\x60 \(\x60>0%\x60, [0-9]+(?:\.[0-9]+)?(?:E[+-][0-9]+)? MP\. Check map_route to see whether there is 1 final step left this turn\.\))";
        string tail=n>=f?@" Refresh the military panel for current player observations\.":"";
        return Regex.IsMatch(lines[1][prefix.Length..],@"\A(?:True|False|unknown), MP="+mp+@"\. Input frame only\."+tail+@"\z",
            RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1))?"InputLabelOnly":"Unbound";
    }

    void CheckPreviewInputScope(J tool,string text,string? state)
    {
        if(state!=null || !text.Contains(InputNoteHeading,StringComparison.Ordinal))return;
        string result=PreviewInputLabel(tool,text);
        var d=tool.P("Delivery");
        if(result=="Unbound" && VerifiedBody(d,text)==text && !d.P("PanelAlert").Known() &&
           (!d.P("InputObservation").Known() || !d.P("ReturnedObservation").Known() ||
            !d.P("InputCapturedAtUtc").Known() || !d.P("ReturnedCapturedAtUtc").Known()))result="MissingClock";
        CheckValue("PreviewInputScope",tool.I("Turn"),tool.I("EmpireIndex"),tool.I("Round"),d.I("InputFrame"),
            result,"InputLabelOnly",result,result is "InputLabelOnly" or "MissingClock" or "UnseparatedNotice"?result:null);
    }
}
