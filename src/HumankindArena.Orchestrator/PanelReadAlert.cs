using System.Text.Json.Serialization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Lengths use the same UTF-16 units as BodyChars. The full tool body is never
// changed by this metadata and the notice cannot stand in for the answer.
public sealed record PanelReadAlert(int Schema,string ToolDigest,int HeaderChars,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] Tools.ReadAlertBoundary? Leading,
    Tools.ReadAlertBoundary Answer,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] Tools.ReadAlertBoundary? Following=null);

public sealed partial record ToolDeliveryProof
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public PanelReadAlert? PanelAlert {get;init;}

    // Only the two session-generated suffixes are allowed. This does not
    // interpret a retry count as a successful tool call.
    internal static bool ReadSuffix(string part,bool success,string tool,int frame)
    {
        if(part.Length is <10 or >250)return false;
        if(!success){
            var m=System.Text.RegularExpressions.Regex.Match(part,
                @"\A\nThis exact read has failed ([1-9][0-9]{0,8}) times in this player session\. Check the named input or refresh the relevant panel before repeating it\. No order was sent by this read\.\z",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(250));
            return m.Success && int.TryParse(m.Groups[1].Value,out int count) && count>=2;
        }
        if(tool!="view_panel")return false;
        var found=System.Text.RegularExpressions.Regex.Match(part,
            @"\A\n\[Rechecked\. Same displayed values as response ([1-9][0-9]{0,8}), F(0|[1-9][0-9]{0,9})\.\]\z",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(250));
        return found.Success && int.TryParse(found.Groups[2].Value,out int prior) && prior<=frame;
    }

    internal ToolDeliveryProof WithPanelAlert(LlmToolCall call,Tools.ToolProcessOutcome result,
        EmpireCompleteHumanView? input,int seat,int turn,string delivered)
    {
        ToolDeliveryProof None()=>PanelAlert==null?this:this with{PanelAlert=null};
        var leading=result.ReadAlert;
        if(call.Name is not ("view_panel" or "battle_preview") ||
           result.TurnAlert!=null || result.AuditedActions is not {Count:0} || !ReferenceEquals(input,result.UpdatedView) ||
           input?.Meta is not {IsAlive:true,WorldSeed:null,SandboxFrame:>=0,SeatObservationSequence:>0} m ||
           input.UnavailableSections is not {Count:0} || m.CapturedAtUtc==default ||
           string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
           seat<0 || m.EmpireIndex!=seat || turn<1 || m.Turn!=turn || string.IsNullOrWhiteSpace(call.Id) ||
           string.IsNullOrWhiteSpace(call.ArgumentsJson) || Schema!=1 ||
           InputFrame!=m.SandboxFrame || ReturnedFrame!=InputFrame ||
           InputObservation!=m.SeatObservationSequence || ReturnedObservation!=InputObservation ||
           InputCapturedAtUtc!=m.CapturedAtUtc || ReturnedCapturedAtUtc!=InputCapturedAtUtc)return None();

        string text=delivered.TrimEnd();
        string feedback=result.Feedback.TrimEnd();
        int n=leading is {} left?left.Chars:0;
        if(leading!=null && n is <4 or >8192 || n>=feedback.Length || text.Length!=BodyChars || Hash(text)!=BodySha256)
            return None();
        string original=EmpireTurnToolSession.FramePlayerPanel(call,input,feedback);
        if(!text.StartsWith(original,StringComparison.Ordinal))return None();
        string tail=text[original.Length..];
        if(tail.Length==0 && leading==null || tail.Length>0 && !ReadSuffix(tail,result.Succeeded,call.Name,m.SandboxFrame))
            return None();
        string lead=feedback[..n],reply=feedback[n..];
        if(leading!=null && (!NoticePart(lead,true) || Tools.ReadAlertBoundary.From(lead)!=leading) ||
           lead.Contains("[Panel input",StringComparison.OrdinalIgnoreCase) ||
           lead.Contains("Own-army observation",StringComparison.OrdinalIgnoreCase) ||
           call.Name=="battle_preview" && lead.Contains(" | Own army ",StringComparison.OrdinalIgnoreCase) ||
           lead.Contains("GoToOrderValid",StringComparison.OrdinalIgnoreCase) ||
           string.IsNullOrWhiteSpace(reply) || reply.StartsWith("- ",StringComparison.Ordinal) ||
           reply.Contains("[Panel input T",StringComparison.Ordinal) ||
           reply.Contains("[Player view T",StringComparison.Ordinal) ||
           reply.Contains("[Superseded T",StringComparison.Ordinal))return None();
        int heading=original.Length-feedback.Length;
        if(heading is <0 or >96)return None();
        return this with {PanelAlert=new(tail.Length==0?1:2,Hash(Hash(call.Id)+Hash(call.Name)+Hash(call.ArgumentsJson)),
            heading,leading,Tools.ReadAlertBoundary.From(reply),tail.Length==0?null:Tools.ReadAlertBoundary.From(tail))};
    }
}
