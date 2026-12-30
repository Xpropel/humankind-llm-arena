using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // A read notice may follow the clock line, but is never part of the answer.
    // The original full body must be intact before any slice is examined.
    static bool ConfirmPanelTail(J tool,string tail,int frame)
    {
        if(tail.Length is <10 or >250)return false;
        if(tool.P("Succeeded").ValueKind==JsonValueKind.False){
            const string first="\nThis exact read has failed ",last=" times in this player session. Check the named input or refresh the relevant panel before repeating it. No order was sent by this read.";
            if(!tail.StartsWith(first,StringComparison.Ordinal) || !tail.EndsWith(last,StringComparison.Ordinal) ||
               tail.Length<=first.Length+last.Length)return false;
            string amount=tail[first.Length..^last.Length];
            return amount.Length<=9 && amount.All(char.IsAsciiDigit) && amount[0]!='0' && int.TryParse(amount,out int n) && n>=2;
        }
        if(!tool.B("Succeeded") || tool.S("ToolName")!="view_panel")return false;
        const string prefix="\n[Rechecked. Same displayed values as response ";
        if(!tail.StartsWith(prefix,StringComparison.Ordinal) || !tail.EndsWith(".]",StringComparison.Ordinal))return false;
        var parts=tail[prefix.Length..^2].Split(", F");
        return parts is [var r,var f] && r.Length is >0 and <=9 && f.Length is >0 and <=10 &&
           r.All(char.IsAsciiDigit) && f.All(char.IsAsciiDigit) && r[0]!='0' && (f=="0" || f[0]!='0') &&
           int.TryParse(r,out int round) && round<tool.I("Round") && int.TryParse(f,out int prior) && prior<=frame;
    }

    static string PanelAnswer(J tool,string body,out string text)
    {
        text=body;
        var d=tool.P("Delivery");var tag=d.P("PanelAlert");
        int turn=tool.I("Turn"),seat=tool.I("EmpireIndex"),frame=d.I("InputFrame");
        string name=tool.S("ToolName");
        int start=0;
        if(body.StartsWith("[Panel input ",StringComparison.Ordinal) || body.StartsWith("[Player view ",StringComparison.Ordinal)){
            int cut=body.IndexOf('\n');
            if(cut is >0 and <96)start=cut+1;
        }
        if(!tag.Known()){
            // Legacy alerts are not recovered by searching for a plausible answer.
            if(body.AsSpan(start).TrimStart().StartsWith("- ",StringComparison.Ordinal))
                return VerifiedBody(d,body)==body && FirstAlertLine(body[start..])==tool.S("StateDiffSummary")?
                    "UnseparatedNotice":"InvalidPanelProof";
            return "AsRecorded";
        }
        const string invalid="InvalidPanelProof";
        int version=tag.I("Schema");
        bool hasLeading=tag.P("Leading").Known(),hasTail=tag.P("Following").Known();
        if(!UniqueKeys(tool) || !IsReadyFlag(tool,"Succeeded") ||
           !WholeObject(tag,4+(hasLeading?1:0)+(hasTail?1:0)) ||
           (version==1 ? !hasLeading || hasTail : version!=2 || !hasTail) || tag.I("HeaderChars")!=start ||
           name is not ("view_panel" or "battle_preview") || tool.I("OrderRows")!=0 ||
           string.IsNullOrWhiteSpace(tool.S("ToolCallId")) || string.IsNullOrWhiteSpace(tool.S("ArgumentsJson")) ||
           tag.S("ToolDigest")!=ToolDigest(tool.S("ToolCallId"),name,tool.S("ArgumentsJson")) ||
           turn<1 || seat<0 || frame<0 || tool.I("Round")<1 || d.I("ReturnedFrame")!=frame ||
           d.I("InputObservation")<1 || d.I("InputObservation")!=d.I("ReturnedObservation") ||
           Stamp(d,"InputCapturedAtUtc") is not {} at || Stamp(d,"ReturnedCapturedAtUtc")!=at ||
           VerifiedBody(d,body)!=body || d.P("OrderText").Known() || d.P("MovementAlert").Known())return invalid;
        var args=Parse(tool.S("ArgumentsJson"));
        if(!UniqueKeys(args))return invalid;
        string tab=args.S("tab").ToLowerInvariant();
        string head=body[..start];
        string label=FormattableString.Invariant($"T{turn} E{seat} F{frame}]\n");
        bool tactical=head=="[Player view "+label;
        bool panel=head=="[Panel input "+label;
        bool framed=tab is "military" or "empire" or "cities" or "territories" or "cultures" or "technology" or
            "research" or "economy" or "resources" or "treasury" or "diplomacy" or "religion" or "trade" or
            "civics" or "notifications" or "events" or "wonders";
        if(name=="battle_preview" ? start!=0 && !tactical :
            framed ? !panel && !(tab=="military" && tactical) : start!=0 || tab.Length==0)return invalid;
        var lead=tag.P("Leading");var rest=tag.P("Answer");
        var tail=tag.P("Following");
        int n=hasLeading?lead.I("Chars"):0,k=hasTail?tail.I("Chars"):0;
        if(hasLeading && (!WholeObject(lead,2) || n is <4 or >8192) ||
           hasTail && (!WholeObject(tail,2) || k is <10 or >250) ||
           start+n+k>=body.Length || !WholeObject(rest,2) || rest.I("Chars")!=body.Length-start-n-k)return invalid;
        string note=body.Substring(start,n),answer=body[(start+n)..(body.Length-k)],suffix=body[(body.Length-k)..];
        if(hasTail && (!ConfirmPanelTail(tool,suffix,frame) || Digest(suffix)!=tail.S("Sha256")))return invalid;
        if(hasLeading && (!EnvelopeNotice(note,true) || Digest(note)!=lead.S("Sha256")) ||
           Digest(answer)!=rest.S("Sha256") ||
           FirstAlertLine(hasLeading?note:answer)!=tool.S("StateDiffSummary") || string.IsNullOrWhiteSpace(answer) ||
           answer.StartsWith("- ",StringComparison.Ordinal) ||
           note.Contains("[Panel input",StringComparison.OrdinalIgnoreCase) ||
           note.Contains("Own-army observation",StringComparison.OrdinalIgnoreCase) ||
           name=="battle_preview" && note.Contains(" | Own army ",StringComparison.OrdinalIgnoreCase) ||
           note.Contains("GoToOrderValid",StringComparison.OrdinalIgnoreCase) ||
           answer.Contains("[Panel input T",StringComparison.Ordinal) || answer.Contains("[Player view T",StringComparison.Ordinal) ||
           answer.Contains("[Superseded T",StringComparison.Ordinal))return invalid;
        text=head+answer;
        return "Separated";
    }

    void CheckPanelAlert(J tool,string body,string? state)
    {
        var d=tool.P("Delivery");
        if(state!=null || !d.P("PanelAlert").Known())return;
        string grade=PanelAnswer(tool,body,out _);
        CheckValue("PanelAlert",tool.I("Turn"),tool.I("EmpireIndex"),tool.I("Round"),d.I("InputFrame"),
            "ReadOnly","Separated",grade);
    }
}
