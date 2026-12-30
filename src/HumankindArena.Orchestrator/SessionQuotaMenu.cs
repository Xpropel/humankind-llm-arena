using System.Text.Json;

namespace HumankindArena.Orchestrator;

// Only these three tools reserve an extra count in TryReserveNonTerminalToolDispatch.
// The end-turn gate is separate. An inspection limit never changes game-action eligibility.
internal static class SessionQuotaMenu
{
    internal static DynamicToolPaletteSnapshot Show(DynamicToolPaletteSnapshot source,
        IReadOnlyDictionary<string,int> counts)
    {
        if(source.ActiveToolNames.Count!=source.OpenAiTools.Count)
            throw new InvalidDataException("Unpaired tool names and definitions.");
        var result=new DynamicToolPaletteSnapshot {
            ExcludedToolsWithReason=new(source.ExcludedToolsWithReason,source.ExcludedToolsWithReason.Comparer)
        };
        for(int i=0;i<source.ActiveToolNames.Count;i++){
            string name=source.ActiveToolNames[i];
            object definition=source.OpenAiTools[i];
            if(name is "read_manual" or "save_notes" or "send_feedback"){
                if(!TurnToolCatalog.TryGetSpec(name,out var spec) || !spec.UsesExtraQuota || spec.MaxCallsPerTurn<=0)
                    throw new InvalidDataException("Missing tool limit.");
                int used=counts.GetValueOrDefault(spec.Name);
                if(used<0)throw new InvalidDataException("Negative call count.");
                if(spec.QuotaReached(used)){
                    result.ExcludedToolsWithReason[spec.Name]="CallLimitReached";
                    continue;
                }
                int remaining=spec.MaxCallsPerTurn-used;
                var copy=JsonSerializer.SerializeToNode(definition);
                var fn=copy?["function"];
                if(fn==null || fn["name"]?.GetValue<string>()!=spec.Name ||
                    fn["description"]?.GetValue<string>() is not string text)
                    throw new InvalidDataException("Inconsistent tool selection.");
                string cost=name=="read_manual"?" Each chapter page is one call.":"";
                fn["description"]=$"Remaining calls in this session: {remaining}/{spec.MaxCallsPerTurn}. Count all uses across this batch.{cost} "+text;
                definition=copy!;
            }
            result.ActiveToolNames.Add(name);result.OpenAiTools.Add(definition);
        }
        return result;
    }
}
