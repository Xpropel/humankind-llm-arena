using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// Both lengths are UTF-16 code units. Preserve the original tool body, with
// a separate binding to the server's simultaneous-turn notification.
public sealed record RouteReadAlert(int Schema,string ToolDigest,ReadAlertBoundary Leading,ReadAlertBoundary Answer);

public sealed partial record ToolDeliveryProof
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public RouteReadAlert? RouteAlert {get;init;}

    internal static bool RouteNoticeOnly(string note)=>
        NoticePart(note,true) &&
        !new[]{"## Army ","No confirmable ","Route withheld ","Player path status","Projected arrival ",
               "arrival turn index","Search horizon ","Read-only check for visible stops","No order sent.",
               "No route requested.","[Panel input T","[Map E","GoToOrderValid","[Rechecked."}
            .Any(k=>note.Contains(k,StringComparison.OrdinalIgnoreCase)) &&
        !Regex.IsMatch(note,@"(?:^|\n) *(?:- )?T[+-]?[0-9]+ *\(|\b(?:Steps|Travel time) +[0-9]",
            RegexOptions.CultureInvariant|RegexOptions.IgnoreCase|RegexOptions.NonBacktracking);

    internal ToolDeliveryProof WithRouteAlert(LlmToolCall call,ToolProcessOutcome result,
        EmpireCompleteHumanView? input,int seat,int turn,string delivered)
    {
        ToolDeliveryProof None()=>RouteAlert==null?this:this with {RouteAlert=null};
        if(call.Name!="map_route" || result.ReadAlert is not {Chars:>=4 and <=8192} lead ||
           result.TurnAlert!=null || !result.Succeeded || result.AuditedActions is not {Count:0} ||
           !string.IsNullOrEmpty(result.ErrorCode) || !ReferenceEquals(input,result.UpdatedView) ||
           !ReferenceEquals(result.Route,Route) || result.March!=null || result.Range!=null ||
           input?.Meta is not {IsAlive:true,WorldSeed:null,SandboxFrame:>=0,SeatObservationSequence:>0} m ||
           input.UnavailableSections is not {Count:0} || m.CapturedAtUtc==default ||
           seat<0 || turn<1 || m.EmpireIndex!=seat || m.Turn!=turn ||
           string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
           string.IsNullOrWhiteSpace(call.Id) || string.IsNullOrWhiteSpace(call.ArgumentsJson) ||
           Schema!=1 || InputFrame!=m.SandboxFrame || ReturnedFrame!=InputFrame ||
           InputObservation!=m.SeatObservationSequence || ReturnedObservation!=InputObservation ||
           InputCapturedAtUtc!=m.CapturedAtUtc || ReturnedCapturedAtUtc!=InputCapturedAtUtc ||
           Route!=null && !Route.SameInput(call.Name,call.ArgumentsJson,seat,turn,InputFrame,input))return None();
        string text=delivered.TrimEnd();
        if(lead.Chars>=text.Length || lead.Chars>=BodyChars || BodyChars!=text.Length ||
           Hash(text)!=BodySha256 || text!=result.Feedback.TrimEnd())return None();
        string prefix=text[..lead.Chars],reply=text[lead.Chars..];
        if(ReadAlertBoundary.From(prefix)!=lead || !RouteNoticeOnly(prefix) ||
            reply.Contains("[Superseded T",StringComparison.OrdinalIgnoreCase) ||
            reply.Contains("[Player view T",StringComparison.OrdinalIgnoreCase) ||
            !RouteAnswerHeader(reply,Route?.State))return None();
        return this with {RouteAlert=new(1,Hash(Hash(call.Id)+Hash(call.Name)+Hash(call.ArgumentsJson)),
            lead,ReadAlertBoundary.From(reply))};
    }

    private static bool RouteAnswerHeader(string answer,string? state)=>state switch{
        "NoDisclosedPath"=>answer.StartsWith("No confirmable LiveVisible route for Army ",StringComparison.Ordinal),
        "Confirmed" or "Fail"=>answer.StartsWith("## Army ",StringComparison.Ordinal),
        null=>answer.StartsWith("Route withheld outside live sight. ",StringComparison.Ordinal) ||
              answer.StartsWith("Army ",StringComparison.Ordinal) &&
              answer.EndsWith("). No route requested.",StringComparison.Ordinal),
        _=>false
    };
}
