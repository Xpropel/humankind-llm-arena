using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial record ToolDeliveryProof
{
    // A notification carries no evidence about a treaty. Only frame the
    // order if this exact viewer reviewed the offer and the result agrees
    // with the supported transition on the same two player views.
    internal static bool ExactSignedOrder(LlmToolCall call,GameActionCommandDto command,GameActionResultDto result,
        EmpireCompleteHumanView source,EmpireCompleteHumanView after,string leading,string trailing)
    {
        var m=source.Meta;
        var n=after.Meta;
        if(command.Parameters is not {Count:3} p || p.GetValueOrDefault("action")!="SignAgreement" ||
            result.PostOrderResponseValue!=1 || !string.IsNullOrEmpty(result.FailureCode) ||
            result.EngineFailureFlags is {Count:>0} || string.IsNullOrWhiteSpace(call.ArgumentsJson) ||
            m.BridgeVersion!=n.BridgeVersion || m.NumberOfMajorEmpires!=n.NumberOfMajorEmpires ||
            m.CapturedAtUtc==default || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            source.UnavailableSections is not {Count:0} || after.UnavailableSections is not {Count:0} ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(source,0,6,20) ||
            new[]{"SignAgreement","agreement ","State ","Confirmed ","Earlier agreement result"}
                .Any(x=>leading.Contains(x,StringComparison.OrdinalIgnoreCase) ||
                    trailing.Contains(x,StringComparison.OrdinalIgnoreCase)))return false;

        int peer;
        try{
            using var args=JsonDocument.Parse(call.ArgumentsJson);
            var a=args.RootElement;
            if(a.ValueKind!=JsonValueKind.Object || a.EnumerateObject().Count()!=2 ||
                !a.TryGetProperty("empireId",out var target) || target.ValueKind!=JsonValueKind.Number ||
                !target.TryGetInt32(out peer) || peer<0 || peer>=m.NumberOfMajorEmpires || peer==m.EmpireIndex ||
                target.GetRawText()!=peer.ToString(CultureInfo.InvariantCulture) ||
                p.GetValueOrDefault("otherEmpireIndex")!=target.GetRawText() ||
                !a.TryGetProperty("action",out var action) || action.ValueKind!=JsonValueKind.String ||
                !action.ValueEquals("SignAgreement"))return false;
        }catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException){
            // This is supplemental feedback evidence. Never echo the input or retry an order.
            System.Diagnostics.Trace.TraceWarning("Agreement receipt could not be framed. Invalid arguments ({0}).",e.GetType().Name);
            return false;
        }

        if(SignedLevelReceipt.Read(source,peer) is not {} old ||
            SignedLevelReceipt.Read(after,peer) is not {} now ||
            SignedLevelReceipt.Confirmed(source,old,now,p.GetValueOrDefault("review"),m.Turn) is not {} level)
            return false;
        string expected=$"Confirmed SignAgreement with E{peer}. State {old.DiplomaticState} -> {now.DiplomaticState}. "+
            $"{level.Category} agreement {level.Current} -> {level.Offered}.";
        return result.VerificationMessage==expected;
    }
}
