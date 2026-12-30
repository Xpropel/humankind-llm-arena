using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The order token records the viewing seat's dependency constraints.
    // Compare the resulting science list with the game department itself.
    // A constrained result and the requested slot are separate conclusions.
    static TargetAssessment ScienceEditTarget(ActionWitness w,J start,J end,int scale)
    {
        if(CheckSelection(w)==null || !HasRows(start,"Rows") || !HasRows(end,"Rows") || scale<=0)return Unread("UnboundScienceEdit");
        var old=start.List("Rows").ToArray();var left=end.List("Rows").ToArray();
        bool Maps(J[] source,J display){
            var view=display.P("Technology").List("Queue").ToArray();
            if(view.Length!=source.Length || source.Select(v=>v.I("Index")).Distinct().Count()!=source.Length)return false;
            for(int i=0;i<source.Length;i++){
                var x=source[i];var row=view[i];
                if(x.I("Index")<0 || x.S("Definition")!=row.S("DefinitionName") || x.I("EraIndex")<0 || x.I("EraIndex")!=row.I("EraIndex") ||
                    NativeDecimal(x.P("Invested"),scale) is not decimal paid || paid<0 || paid!=row.P("InvestedScienceExact").D() ||
                    NativeDecimal(x.P("Cost"),scale) is not decimal total || total<0 || total!=row.P("CostExact").D())return false;
            }
            return true;
        }
        if(!Maps(old,w.Before) || !Maps(left,w.After))return Observed(false,"ScienceListOrAmounts");
        static (int,string,int) Key(J row)=>(row.I("Index"),row.S("Definition"),row.I("EraIndex"));
        var prior=old.Select(Key).ToList();var after=left.Select(Key).ToArray();
        bool remove=w.Kind=="remove_technology_at";
        int from=w.Args.I(remove?"index":"from");
        if(from<0 || from>=prior.Count || after.Except(prior).Any())return Observed(false,"TechnologyIdentityChanged");
        var selected=prior[from];
        if(remove){
            return Observed(!after.Contains(selected) && prior.Where(after.Contains).SequenceEqual(after),"ExactResearchRemoval");
        }
        int target=w.Args.I("to");
        if(after.Length!=prior.Count || target<0 || target>=after.Length)return Observed(false,"ResearchReorderSize");
        int effective=Array.IndexOf(after,selected);
        return effective==target?Observed(true,"ExactResearchPosition"):
            new("Constrained",effective==from?"NoEffectiveResearchMove":"ResearchPositionAdjusted");
    }
}
