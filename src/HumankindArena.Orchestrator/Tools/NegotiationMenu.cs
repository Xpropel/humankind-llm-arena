using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

internal static class NegotiationMenu
{
    private const string Tool="surrender_terms";
    private static readonly string[] Ops=["propose","force","accept","refuse","cancel","allow_ally"];

    internal static Dictionary<int,List<string>> Available(EmpireCompleteHumanView v,bool replies)
    {
        var rows=new Dictionary<int,List<string>>();
        foreach (var rel in v.Diplomacy.MajorRelations)
        {
            int peer=rel.OtherEmpireIndex;
            foreach (var op in Ops)
            {
                var s=new SurrenderSelection{Other=peer,Op=op};
                if (s.Check(v)!=null)continue;
                if (replies && (s.Current(v)==null || !TurnToolCatalog.TryGetSpec(Tool,out var spec) ||
                    !PlayerReplyScope.Allows(spec,new(){{"op",op},{"empireId",peer.ToString()}},v)))continue;
                if (!rows.TryGetValue(peer,out var choices))rows[peer]=choices=new();
                choices.Add(op);
            }
        }
        return rows;
    }

    internal static string Describe(EmpireCompleteHumanView v,SurrenderPropositionDto d,int peer)
    {
        string op=SurrenderSelection.ForceSlot(d)?"force":"propose";
        string ids=string.Join(", ",d.TerritoryTerms.Where(t=>t.Included && SocietyVisibility.Explored(v,t.TerritoryIndex)).Select(t=>t.TerritoryIndex));
        string demands=string.Join(", ",d.DemandTerms.Where(t=>t.Included).Select(t=>DemandIdentity.Label(t)));
        return $"E{peer} · {op} draft open. Score {DiplomacyNumbers.Amount(d.WinnerWarScoreExact,d.WinnerWarScore,true)}, territory IDs [{ids}], demand IDs [{demands}], "+
            $"reparations included={d.MoneyRetributionIncluded} ({d.MoneyRetributionCount?.ToString() ?? "unknown"} × {DiplomacyNumbers.Amount(d.MoneyRetributionGainPerExact,d.MoneyRetributionGainPer)} Money), "+
            $"vassalize={d.SubmissionIncluded}. "+SurrenderSelection.VassalizationReading(d)+" "+
            SurrenderBalance.DraftStatus(v,d)+" "+
            SurrenderBalance.Explain(d,v.Meta.EmpireIndex,v.Economy.MoneyStock,v.Economy.MoneyStockExact);
    }

    internal static void Apply(DynamicToolPaletteSnapshot menu,EmpireCompleteHumanView v,bool replies)
    {
        int i=menu.ActiveToolNames.IndexOf(Tool);
        if (i<0 || !PlayerViewBoundary.SupportsLiveOrders(v.Meta.BridgeVersion))return;
        var options=Available(v,replies);
        if (options.Count==0)
        {
            menu.ActiveToolNames.RemoveAt(i);
            menu.OpenAiTools.RemoveAt(i);
            menu.ExcludedToolsWithReason[Tool]="NoOwnSurrenderAction";
            return;
        }
        var doc=JsonSerializer.SerializeToNode(menu.OpenAiTools[i])!;
        var fields=doc["function"]!["parameters"]!["properties"]!;
        fields["empireId"]!["enum"]=JsonSerializer.SerializeToNode(options.Keys.Order().ToArray());
        fields["op"]!["enum"]=JsonSerializer.SerializeToNode(options.Values.SelectMany(x=>x).Distinct().ToArray());
        var labels=new List<string>();
        foreach (var pair in options)
        {
            string label=$"E{pair.Key} permits {string.Join("/",pair.Value)}.";
            var s=new SurrenderSelection {Other=pair.Key,Op=pair.Value[0]};
            var d=s.Current(v);
            if (d!=null && SurrenderSelection.IsDraft(d) && d.EmpireToFill==v.Meta.EmpireIndex)label+=" "+Describe(v,d,pair.Key);
            else if (pair.Value.Contains("allow_ally"))label+=" allow_ally delegates terms to the other side. No personal draft or changes.";
            else if (d==null)label+=" No current draft. Open before editing.";
            labels.Add(label);
        }
        fields["op"]!["description"]=string.Join(" ",labels);
        menu.OpenAiTools[i]=doc;
    }
}
