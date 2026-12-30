using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    // Public formula keys and star IDs occupy different namespaces. Resolve
    // only a unique, active reference in this game's actual public rule rows.
    private static bool SameFormulaName(string? a,string b)=>
        string.Equals(a,b,StringComparison.OrdinalIgnoreCase);

    private static bool MentionsFormula(EraStarRuleDto rule,string name)=>
        SameFormulaName(rule.BaseRpnName,name) ||
        rule.Levels?.Any(x=>x!=null && SameFormulaName(x.DeltaRpnName,name))==true;

    private static bool HasFormulaKey(MatchRulesSnapshotDto rules,string name)=>
        rules.Formulas?.Any(x=>SameFormulaName(x.Key,name) || SameFormulaName(x.Value?.Key,name))==true;

    private sealed record ObjectiveFormula(EraStarRuleDto Owner,string Kind,string Expression,string Scope);

    private static ObjectiveFormula? ReadObjective(EmpireCompleteHumanView view,DefinitionInspectionRequestDto q,
        MatchRulesSnapshotDto? rules)
    {
        if(!IsEraStarLookup(q) || rules?.TimelineAndEras?.EraStars is not {Count:>0} rows ||
            !IsOfflineMatchRulesPinned(view,rules) || rules.Formulas is not {Count:>0} formulas)return null;
        string key=q.DefinitionName;
        if(rows.Any(s=>s==null || SameFormulaName(s.DefinitionName,key)) ||
            rules.TimelineAndEras.Eras?.Any(e=>e!=null && SameFormulaName(e.DefinitionName,key))==true ||
            rows.Where(s=>MentionsFormula(s,key)).Take(2).ToArray() is not [var owner] ||
            !RuleName(owner.DefinitionName,"Fame_EraStar_") || owner.Levels==null ||
            owner.Levels.Any(x=>x==null) ||
            formulas.Where(p=>SameFormulaName(p.Key,key) || SameFormulaName(p.Value?.Key,key)).Take(2).ToArray()
                is not [var match] || match.Key!=key || match.Value?.Key!=key || match.Value.TargetType!="MajorEmpire" ||
            CurrentRulesPanel.IsDeprecatedFormulaKey(key) ||
            match.Value.InfixFormula is not {Length:>0 and <=768} expression ||
            string.IsNullOrWhiteSpace(expression) ||
            expression.Any(c=>!char.IsAsciiLetterOrDigit(c) && !" _()+-*/.,^".Contains(c)))return null;
        var levels=owner.Levels.Where(x=>SameFormulaName(x.DeltaRpnName,key)).Take(2).ToArray();
        string kind;
        if(SameFormulaName(owner.BaseRpnName,key)){
            if(owner.BaseRpnName!=key || levels.Length!=0)return null;
            kind="threshold base";
        }else{
            if(levels is not [var tier] || tier.UseCustomDelta!=false || tier.DeltaRpnName!=key)return null;
            kind=$"L{tier.LevelIndex} threshold increment";
        }
        string scope=CurrentRulesPanel.IsTogetherWeRuleExpansionFormulaKey(key)
            ?view.Diplomacy?.ExpansionActive switch{
                true=>" Together We Rule is active.",false=>" Together We Rule is inactive in this match.",
                _=>" Together We Rule activation is unknown."}
            :"";
        return new(owner,kind,expression,scope);
    }

    internal static string? ExplainStarFormula(EmpireCompleteHumanView view,int seat,int turn,DefinitionInspectionRequestDto q,
        MatchRulesSnapshotDto? rules)
    {
        if(ReadObjective(view,q,rules) is not {} resolved)return null;
        string key=q.DefinitionName;
        var (owner,kind,expression,scope)=resolved;
        var parent=new DefinitionInspectionRequestDto{DefinitionType=q.DefinitionType,DefinitionName=owner.DefinitionName};
        string? detail=ExplainEraStar(view,seat,turn,parent,rules);
        if(detail==null)return null;
        return $"Public objective formula {key} | {kind} for {owner.DefinitionName}\n"+
            $"Expression (unevaluated) {expression}\n"+
            "This formula describes the objective. Use the player's observed goals for actual thresholds and Fame for awards."+
            scope+"\n"+detail;
    }

    // Group equal expressions only within the selected star and only when
    // the game has an unambiguous expression for every referenced tier.
    internal static string? ExplainStarSelection(EmpireCompleteHumanView view,int seat,int turn,
        DefinitionInspectionRequestDto q,MatchRulesSnapshotDto? rules)
    {
        var card=ExplainEraStar(view,seat,turn,q,rules);
        if(card==null)return ExplainStarFormula(view,seat,turn,q,rules);
        if(rules?.TimelineAndEras?.EraStars?.SingleOrDefault(x=>x.DefinitionName==q.DefinitionName) is not {} star ||
            star.Levels is not {Count:>0} tiers || tiers.Any(x=>x.UseCustomDelta!=false) ||
            string.IsNullOrWhiteSpace(star.BaseRpnName))return card;
        ObjectiveFormula? Resolve(string key)=>ReadObjective(view,new(){DefinitionName=key,DefinitionType=q.DefinitionType},rules);
        var basis=Resolve(star.BaseRpnName);
        if(basis==null || !ReferenceEquals(basis.Owner,star))return card;
        var additions=new List<(int Level,string Expression,string Scope)>();
        foreach(var row in tiers){
            var resolved=Resolve(row.DeltaRpnName);
            if(resolved==null || !ReferenceEquals(resolved.Owner,star))return card;
            additions.Add((row.LevelIndex,resolved.Expression,resolved.Scope));
        }
        var lines=new List<string>{
            "Public objective formulas (unevaluated). Use player goals for actual thresholds. These expressions do not award Fame.",
            "Base = "+basis.Expression+basis.Scope};
        foreach(var group in additions.GroupBy(x=>(x.Expression,x.Scope))){
            string labels=string.Join(", ",group.Select(x=>"L"+x.Level));
            lines.Add($"{labels} increment = {group.Key.Expression}{group.Key.Scope}");
        }
        var combined=card+"\n"+string.Join("\n",lines);
        return combined.Length+96<=DefinitionInspectionCodes.MaxFormattedChars?combined:card;
    }
}