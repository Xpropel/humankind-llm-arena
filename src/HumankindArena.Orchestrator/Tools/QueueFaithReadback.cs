using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

// The claim covers only the input and final city of a verified, non-spatial
// append batch. Never promote a queue confirmation into a completion receipt.
internal static class QueueFaithReadback
{
    internal static string? AfterAppend(TurnEconomicChanges.Completed batch,EmpireCompleteHumanView after,int seat,int turn)
    {
        if(batch is not {Call:{Name:"city_queue"} call,Input:{Meta:{} a} before,
              Result:{Succeeded:true,ReadAlert:null,TurnAlert:null,Feedback:{Length:>0 and <8192} text,
                      AuditedActions:{Count:>=2 and <=8} steps} result} ||
           string.IsNullOrWhiteSpace(call.Id) || !string.IsNullOrEmpty(result.ErrorCode) ||
           !ReferenceEquals(result.UpdatedView,after) || after?.Meta is not {} b ||
           a.EmpireIndex!=seat || a.Turn!=turn || a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid ||
           !ulong.TryParse(result.TargetKey,NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
           id==0 || id.ToString(CultureInfo.InvariantCulture)!=result.TargetKey ||
           !EditableQueueToolHandler.ConstructionLocations(before,after,id) ||
           !RepeatedQueueRows.CanIndex(before,id) || !RepeatedQueueRows.CanIndex(after,id))return null;
        int count=steps.Count,previous=a.SandboxFrame;
        var lines=text.Split('\n',count+2);
        if(lines.Length!=count+2 || !lines[^1].StartsWith("- **",StringComparison.Ordinal) ||
           lines[0]!=$"SUCCESS Queue edits confirmed. Attempted {count}/{count}. Matched replies {count}.")return null;
        for(int i=0;i<count;i++)
        {
            var (cmd,res)=steps[i];
            if(cmd is not {ActionType:"enqueue_construction",Parameters:{Count:3} p} ||
               cmd.ActionId!=FormattableString.Invariant($"{call.Id}_{i}") ||
               p.GetValueOrDefault("settlementGuid")!=result.TargetKey || p.GetValueOrDefault("atTop")!="false" ||
               string.IsNullOrEmpty(p.GetValueOrDefault("constructibleName")) ||
               res is not {Succeeded:true,IsTimeout:false,OrderType:"OrderEnqueueConstructible",
                  OrderResponse:"Valid",PostOrderResponse:"Valid",PostOrderResponseValue:1,
                  OutcomeKind:OrderOutcomeKind.Applied,ObservedBuyout:null,VerificationMessage:{Length:>0} confirmed} ||
               res.ActionId!=cmd.ActionId || res.ActionType!=cmd.ActionType ||
               !string.IsNullOrEmpty(res.FailureCode) || res.EngineFailureFlags is {Count:>0})return null;
            const string start="Confirmed enqueue_construction in frame ",split=". Observations=";
            int middle=confirmed.IndexOf(split,StringComparison.Ordinal);
            if(confirmed!=lines[i+1] || !confirmed.StartsWith(start,StringComparison.Ordinal) ||
               middle<=start.Length || middle+split.Length>=confirmed.Length-1 ||
               !int.TryParse(confirmed.AsSpan(start.Length,middle-start.Length),NumberStyles.None,CultureInfo.InvariantCulture,out int frame) ||
               !int.TryParse(confirmed.AsSpan(middle+split.Length,confirmed.Length-middle-split.Length-1),
                   NumberStyles.None,CultureInfo.InvariantCulture,out int reads) ||
               frame<=previous || reads<1 || confirmed!=$"{start}{frame}{split}{reads}.")return null;
            previous=frame;
        }
        if(previous!=b.SandboxFrame)return null;
        var fact=LastQueueChanges.From(new(turn,seat,b.SandboxFrame,"city_queue",count),steps,before,after);
        if(fact.CityId!=id || fact.QueueLength is not int length || fact.QueueChanges is not {} changes ||
           changes.Length!=count || length<count || changes.Where((x,i)=>x.Slot!=length-count+i ||
               x.Column!=null || x.Row!=null).Any() ||
           EnginePanelInspector.QueueFaithAgreement(before,after,id) is not {} latest)return null;
        string note=FormattableString.Invariant($"- City {id} F{a.SandboxFrame} -> F{b.SandboxFrame} | [{length-count}]-[{length-1}] queued only. {latest} Cause unconfirmed.");
        return note.Length<=180 && text.Length+1+note.Length<=8192 ? note:null;
    }
}
