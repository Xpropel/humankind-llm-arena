using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // This is an input observation, never an amount earned by the order.
    // Reuse the same pure receipt and own-roster checks as the action verifier.
    internal static bool ExactRemovalWithFame(LlmToolCall call,GameActionCommandDto command,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,string prefix)
    {
        var m=before.Meta;var n=after.Meta;
        if(m.BridgeVersion!="0.6.20" || n.BridgeVersion!=m.BridgeVersion || m.CapturedAtUtc==default ||
           before.UnavailableSections is not {Count:0} || after.UnavailableSections is not {Count:0} ||
           m.OwnFameExact is not decimal fame || fame<0 || n.OwnFameExact!=fame ||
           !BalanceReading.Consistent(m.OwnFame,fame) || !BalanceReading.Consistent(n.OwnFame,fame) ||
           prefix!="- **Updated this turn** Fame="+fame.ToString("G29",CultureInfo.InvariantCulture)+"\n\n" ||
           ticket.PostOrderResponseValue!=1 || !string.IsNullOrEmpty(ticket.FailureCode) || ticket.EngineFailureFlags is {Count:>0} ||
           ticket.ObservedDisband is not {ArmyGuid:>0,UnitsBefore:1,RemovedUnitGuids:[var member]} eventRow ||
           member==eventRow.ArmyGuid || command.Parameters is not {Count:2} p || command.ActionType!="disband_units" ||
           string.IsNullOrWhiteSpace(call.ArgumentsJson) || !PlayerViewBoundary.MatchesDisband(m.EmpireIndex,m.Turn,command,ticket))
            return false;
        string source=eventRow.ArmyGuid.ToString(CultureInfo.InvariantCulture),unit=member.ToString(CultureInfo.InvariantCulture);
        if(p.GetValueOrDefault("entityGuid")!=source || p.GetValueOrDefault("unitGuids")!=unit)return false;
        try{
            using var doc=JsonDocument.Parse(call.ArgumentsJson);
            var x=doc.RootElement;
            bool Same(string key,string value)=>x.TryGetProperty(key,out var cell) &&
                cell.ValueKind==JsonValueKind.String && cell.ValueEquals(value);
            if(x.ValueKind!=JsonValueKind.Object || x.EnumerateObject().Count()!=3 ||
               !Same("op","disband") || !Same("armyId",source) || !Same("units",unit))return false;
        }catch(JsonException){
            Console.Error.WriteLine("[SingleDisbandReceipt] Malformed arguments. Fame notice could not be matched to the order.");
            return false;
        }
        return RosterEvidence(m.EmpireIndex,command,ticket,before,after) is { } proof &&
            proof.Item1==OrderOutcomeKind.Applied && ticket.VerificationMessage==proof.Item2 &&
            proof.Item2.StartsWith($"Verified removal of 1 unit(s). Army {source} was disbanded. Unit {unit} had upkeep ",StringComparison.Ordinal);
    }
}
