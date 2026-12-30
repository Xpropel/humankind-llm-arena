using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Hash exactly the tool result before the remaining-round notice and menu changes are appended.
// No raw feedback, retrieved notes or correspondence goes in this receipt.
public sealed partial record ToolDeliveryProof(int Schema,int BodyChars,string BodySha256,int? InputFrame,int? ReturnedFrame)
{
    // A frame is shared by independent reads. Preserve the snapshot's own
    // capture time and observation sequence, never a tool completion timestamp.
    public DateTimeOffset? InputCapturedAtUtc {get;init;}
    public DateTimeOffset? ReturnedCapturedAtUtc {get;init;}
    public long? InputObservation {get;init;}
    public long? ReturnedObservation {get;init;}
    public ClosedBattleReading? ClosedBattle {get;init;}
    public ArmyPanelReading? ArmyPanel {get;init;}
    public MapPageReading? MapPage {get;init;}
    public RouteReading? Route {get;init;}
    public RangeReading? Range {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MarchReading? March {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? MovePairVersion {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SeaRouteForecast? SeaForecast {get;init;}
    internal ToolDeliveryProof WithSeaForecast(SeaRouteForecast? forecast,EmpireCompleteHumanView? after,string? text)
    {
        if(forecast!=null && after!=null && text!=null && March is {} march && HasFullBody(text) &&
            forecast.Matches(march,text[..BodyChars],after))return this with {SeaForecast=forecast};
        return SeaForecast==null?this:this with {SeaForecast=null};
    }
    internal static ToolDeliveryProof? Capture(string? text,int viewer,int turn,EmpireCompleteHumanView? input,
        EmpireCompleteHumanView? result,string? tool=null,string? arguments=null,RouteReading? route=null,RangeReading? range=null,
        MarchReading? march=null,string? action=null)
    {
        string? body=text?.TrimEnd();
        if(string.IsNullOrEmpty(body))return null;
        int? Frame(EmpireCompleteHumanView? v)=>v?.Meta is { } m &&
            m.EmpireIndex==viewer && m.Turn==turn && viewer>=0 && turn>0 && m.SandboxFrame>=0 &&
            !string.IsNullOrWhiteSpace(m.GameId) && !string.IsNullOrWhiteSpace(m.LoadId) &&
            v.UnavailableSections is { Count:0 } ? m.SandboxFrame:null;
        int? start=Frame(input),end=Frame(result);
        if(input!=null && result!=null && (start==null || end==null || start>end ||
            input.Meta.GameId!=result.Meta.GameId || input.Meta.LoadId!=result.Meta.LoadId))start=end=null;
        static DateTimeOffset? Stamp(int? frame,EmpireCompleteHumanView? view)=>
            frame!=null && view?.Meta.CapturedAtUtc is {} time && time!=default ? time.ToUniversalTime():null;
        static long? Sequence(int? frame,EmpireCompleteHumanView? view)=>
            frame!=null && view?.Meta.SeatObservationSequence is >0 and var value? value:null;
        return new(1,body.Length,Hash(body),start,end)
        {
            InputCapturedAtUtc=Stamp(start,input),ReturnedCapturedAtUtc=Stamp(end,result),
            InputObservation=Sequence(start,input),ReturnedObservation=Sequence(end,result),
            MovePairVersion=tool=="move_army" ? 1 : null,
            March=start!=null && end!=null && end>start &&
                march?.Delivered(tool,arguments,action,body,viewer,turn,input,result)==true?march:null,
            Range=start!=null && start==end && ReferenceEquals(input,result) &&
                range?.Matches(tool,arguments,viewer,turn,start,input)==true?range:null,
            Route=start!=null && start==end && ReferenceEquals(input,result) &&
                route?.SameInput(tool,arguments,viewer,turn,start,input)==true?route:null,
            ClosedBattle=start is int b && start==end?ClosedBattleReading.Capture(tool,arguments,body,input,viewer,turn,b):null,
            ArmyPanel=start is int f && start==end?ArmyPanelReading.Capture(tool,arguments,body,input,viewer,turn,f):null,
            MapPage=start!=null && start==end ? MapPageReading.Capture(tool,body,input,viewer,turn,start):null
        };
    }
    // A leading simultaneous-turn alert is not part of the order response.
    // Only the original formatter can identify that boundary. Keep the full
    // delivered text and both clocks intact for independent verification.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Tools.ReadAlertBoundary? MovementAlert {get;init;}

    internal ToolDeliveryProof WithMovementAlert(LlmToolCall call,Tools.ToolProcessOutcome outcome,
        EmpireCompleteHumanView? source,int viewer,int turn,string delivered)
    {
        if(call.Name!="move_army" || outcome.ReadAlert is not {} prefix)return this;
        ToolDeliveryProof Without()=>this with {MovementAlert=null,March=null,SeaForecast=null};
        var after=outcome.UpdatedView;
        if(!outcome.Succeeded || outcome.AuditedActions is not [{Cmd:{} cmd,Res:{} result}] ||
            result.ActionType!="move_army" || !result.Succeeded || result.OrderType!="OrderGoTo" || result.IsTimeout ||
            result.OrderResponse!="Valid" || result.PostOrderResponse!="Valid" || OrderAudit.Kind(result)!=OrderAudit.Applied ||
            result.ActionId!=call.Id || cmd.ActionId!=call.Id || string.IsNullOrEmpty(call.Id) || cmd.ActionType!="move_army" ||
            source?.Meta is not {} a || after?.Meta is not {} b || !PlayerViewBoundary.SameFrameScope(source,after) ||
            a.WorldSeed.HasValue || b.WorldSeed.HasValue || a.EmpireIndex!=viewer || a.Turn!=turn || !a.IsAlive || !b.IsAlive ||
            InputFrame!=a.SandboxFrame || ReturnedFrame!=b.SandboxFrame || InputFrame>=ReturnedFrame ||
            InputObservation is not >0 || InputObservation!=a.SeatObservationSequence || ReturnedObservation!=b.SeatObservationSequence ||
            !(ReturnedObservation>InputObservation) || InputCapturedAtUtc!=a.CapturedAtUtc || ReturnedCapturedAtUtc!=b.CapturedAtUtc ||
            !(InputCapturedAtUtc<ReturnedCapturedAtUtc) || !HasFullBody(delivered) || prefix.Chars is <5 or >8192 ||
            prefix.Chars>=BodyChars || !delivered.StartsWith(outcome.Feedback.TrimEnd(),StringComparison.Ordinal) ||
            outcome.Feedback.Length<=prefix.Chars)return Without();
        string lead=delivered[..prefix.Chars],answer=delivered[prefix.Chars..BodyChars];
        // A battle reminder may contain subitems. Bind these to a single complete
        // order with matching boundaries, not just the text before SUCCESS.
        if(!NoticePart(lead,true) || Tools.ReadAlertBoundary.From(lead)!=prefix ||
           (lead.Contains("\n  - ",StringComparison.Ordinal) &&
              (outcome.TurnAlert!=null ||
               WithFramedOrder(call,outcome,source,viewer,turn,delivered).OrderText?.Leading!=prefix)) ||
           !answer.StartsWith("SUCCESS: ",StringComparison.Ordinal) || answer.Split("SUCCESS: ").Length!=2 ||
           string.IsNullOrWhiteSpace(result.VerificationMessage) ||
           !answer.StartsWith("SUCCESS: "+result.VerificationMessage.TrimEnd(),StringComparison.Ordinal))return Without();
        if(outcome.March is not {} march)
            return answer.Contains("Observed army ",StringComparison.Ordinal)?Without():this with {MovementAlert=prefix,March=null};
        if(!MarchReading.Selected(call.ArgumentsJson,cmd.Parameters,march.Army,march.Target,march.Width,march.Height) ||
           !march.Delivered(call.Name,call.ArgumentsJson,call.Id,answer,viewer,turn,source,after))return Without();
        return this with {March=march,MovementAlert=prefix};
    }
    internal ToolDeliveryProof WithAlertPage(string? tool,Tools.ToolProcessOutcome outcome,
        EmpireCompleteHumanView? source,int viewer,int turn,string? delivered)
    {
        if(outcome.ReadAlert is not {} prefix || tool is not ("map_hex" or "map_pins" or "map_atlas"))return this;
        ToolDeliveryProof Without()=>this with {MapPage=null};
        if(!outcome.Succeeded || outcome.AuditedActions is not {Count:0} || source==null ||
            !ReferenceEquals(source,outcome.UpdatedView) || source.Meta.GameId=="" || source.Meta.LoadId=="" ||
            source.Meta.WorldSeed.HasValue || source.UnavailableSections is not {Count:0} ||
            InputFrame is not int frame || ReturnedFrame!=frame || source.Meta.SandboxFrame!=frame ||
            InputObservation is not >0 || InputObservation!=ReturnedObservation ||
            source.Meta.SeatObservationSequence!=InputObservation || InputCapturedAtUtc==null ||
            InputCapturedAtUtc!=ReturnedCapturedAtUtc || source.Meta.CapturedAtUtc!=InputCapturedAtUtc ||
            delivered==null || !HasFullBody(delivered) || prefix.Chars<5 || prefix.Chars>=BodyChars)return Without();
        string alert=delivered[..prefix.Chars];
        string page=delivered[prefix.Chars..BodyChars];
        if(!alert.EndsWith("\n\n",StringComparison.Ordinal) || !MapPageReading.NoticeOnly(alert) ||
            Tools.ReadAlertBoundary.From(alert)!=prefix || !outcome.Feedback.StartsWith(alert,StringComparison.Ordinal) ||
            !delivered.StartsWith(outcome.Feedback.TrimEnd(),StringComparison.Ordinal) ||
            !page.StartsWith($"[Map E{viewer} T{turn} frame {frame} page ",StringComparison.Ordinal) ||
            MapPageReading.Capture(tool,page,source,viewer,turn,frame) is not {} capture)return Without();
        return this with {MapPage=capture with {Alert=prefix}};
    }
    private static string Hash(string text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    public bool HasFullBody(string? delivered)=>Schema==1 && BodyChars>0 && delivered!=null && delivered.Length>=BodyChars &&
        (delivered.Length==BodyChars || char.IsWhiteSpace(delivered[BodyChars])) &&
        string.Equals(Hash(delivered[..BodyChars]),BodySha256,StringComparison.Ordinal);
}
