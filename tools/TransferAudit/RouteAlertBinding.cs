using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Never discover the answer by searching for a plausible heading. Only a
    // boundary written by the read handler can partition the signed wire body.
    static string? RouteReadCore(J tool,string body)
    {
        var d=tool.P("Delivery");var stamp=d.P("RouteAlert");
        if(stamp.ValueKind==JsonValueKind.Undefined)return body;
        string id=tool.S("ToolCallId"),json=tool.S("ArgumentsJson");
        if(!UniqueKeys(tool) || !WholeObject(stamp,4) || stamp.I("Schema")!=1 || d.I("Schema")!=1 ||
           tool.S("ToolName")!="map_route" || tool.P("Succeeded").ValueKind!=JsonValueKind.True ||
           tool.I("OrderRows")!=0 || tool.I("VerifiedActions")!=0 || tool.S("ErrorCode")!="" ||
           tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
           tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
           tool.I("Turn")<1 || tool.I("EmpireIndex")<0 || tool.I("Round")<1 ||
           string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(json) ||
           stamp.S("ToolDigest")!=ToolDigest(id,"map_route",json) ||
           d.I("InputFrame")<0 || d.I("InputFrame")!=d.I("ReturnedFrame") ||
           d.P("InputObservation").ValueKind!=JsonValueKind.Number || !d.P("InputObservation").TryGetInt64(out long count) || count<1 ||
           d.P("ReturnedObservation").ValueKind!=JsonValueKind.Number || !d.P("ReturnedObservation").TryGetInt64(out long returned) || count!=returned ||
           Stamp(d,"InputCapturedAtUtc") is not {} received || received==default ||
           Stamp(d,"ReturnedCapturedAtUtc")!=received ||
           !UpperDigest(d.S("BodySha256")) || VerifiedBody(d,body)!=body ||
           new[]{"OrderText","March","MovementAlert","SeaForecast","MapPage","PanelAlert","Range","ArmyPanel",
               "ClosedBattle"}.Any(key=>d.P(key).Known()))return null;

        var lead=stamp.P("Leading");var reply=stamp.P("Answer");
        int n=lead.I("Chars");
        if(n is <4 or >8192 || n>=body.Length || reply.I("Chars")!=body.Length-n ||
           !WholeObject(lead,2) || !WholeObject(reply,2))return null;
        string prefix=body[..n],answer=body[n..];
        if(Digest(prefix)!=lead.S("Sha256") || Digest(answer)!=reply.S("Sha256") ||
           !EnvelopeNotice(prefix,true) ||
           new[]{"## Army ","No confirmable ","Route withheld ","Player path status","Projected arrival ",
                "arrival turn index","Search horizon ","Read-only check for visible stops","No order sent.",
                "No route requested.","[Panel input T","[Map E","GoToOrderValid","[Rechecked."}
               .Any(k=>prefix.Contains(k,StringComparison.OrdinalIgnoreCase)) ||
           Regex.IsMatch(prefix,@"(?:^|\n) *(?:- )?T[+-]?[0-9]+ *\(|\b(?:Steps|Travel time) +[0-9]",
                 RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking) ||
           answer.Contains("[Superseded T",StringComparison.OrdinalIgnoreCase) ||
           answer.Contains("[Player view T",StringComparison.OrdinalIgnoreCase))return null;
        var route=d.P("Route");
        bool header=route.Known()?route.S("State") switch{
            "Confirmed" or "Fail"=>answer.StartsWith("## Army ",StringComparison.Ordinal),
            "NoDisclosedPath"=>answer.StartsWith("No confirmable LiveVisible route for Army ",StringComparison.Ordinal),
            _=>false
        }:answer.StartsWith("Route withheld outside live sight. ",StringComparison.Ordinal) ||
           answer.StartsWith("Army ",StringComparison.Ordinal) && answer.EndsWith("). No route requested.",StringComparison.Ordinal);
        return header?answer:null;
    }
}
