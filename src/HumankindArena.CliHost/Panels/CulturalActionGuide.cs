using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

// Public English text from the installed game. Generic action rules explain
// the mechanic. Only a verified live target row can supply a numerical quote.
public static class CulturalActionGuide
{
    private static AffinityChoiceSet? Targets(EmpireCompleteHumanView v)
    {
        if(v?.Meta is not {Turn:>0,EmpireIndex:>=0,SandboxFrame:>=0} m ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections is not {Count:0} || v.EraAndCulture?.AffinityTargets is not {} set ||
            set.Ability!=AffinityChoices.Cultural || !AffinityChoices.Scoped(v))return null;
        return set;
    }

    private static string? Text(string key)
    {
        var value=OfficialEnglishLocalization.TryResolveExactEnKey(key);
        if(value is not {Length:>0 and <=900} || value.Any(c=>char.IsControl(c) || c is '{' or '}' or '<' or '>' or '`'))return null;
        return value;
    }

    public static string Rules(EmpireCompleteHumanView v)
    {
        if(Targets(v)==null)return "";
        string? title=Text("%AffinityActionTypeInfluenceBombTitle");
        string? effect=Text("%ActionTypeUseInfluenceBombDescription");
        string? limit=Text("%AffinityActionTypeInfluenceBombDescription");
        if(title==null || effect==null)return "";
        return " "+title+" (game description). "+effect+(limit==null?"":" "+limit);
    }

    public static decimal? Estimate(EmpireCompleteHumanView v,AffinityChoice q)
    {
        if(q?.CulturalPreview is not {} p || Targets(v) is not {} menu || !menu.Targets.Contains(q) ||
            q.TargetId>int.MaxValue || q.MoneyCost is not decimal cost || cost<0 || cost!=p.QuotedMoney ||
            !AffinityChoices.Ready(q) || q.CooldownTurns!=0 || q.CityOrderValid!=null ||
            q.Annexing!=null || q.ToggledOn!=null || q.PopulationGain!=null ||
            p.Viewer!=menu.ViewerEmpireIndex || p.Turn!=menu.Turn || p.Frame!=menu.SandboxFrame ||
            p.GameId!=v.Meta.GameId || p.LoadId!=v.Meta.LoadId || p.Territory!=(int)q.TargetId ||
            !AffinityGuard.CulturalSite(v,menu.ViewerEmpireIndex,(int)q.TargetId,out var settlement) ||
            p.Settlement!=settlement || v.Economy is not {} economy ||
            p.RawGain is not int raw || raw<0 || raw==int.MaxValue || p.Scale is not int scale ||
            scale<=0 || economy.FixedPointScale!=scale || p.InfluenceGain!=raw/(decimal)scale ||
            !BalanceReading.Consistent(economy.MoneyStock,economy.MoneyStockExact,economy.MoneyStockRaw,scale) ||
            economy.MoneyStockExact is not decimal funds || funds<cost)return null;
        return p.InfluenceGain;
    }

    public static string Tooltip(EmpireCompleteHumanView v,AffinityChoice q)=>
        Estimate(v,q) is decimal gain?FormattableString.Invariant($"cursor estimate +{gain:G29} Influence"):"";

    public static string Readiness(EmpireCompleteHumanView v)
    {
        var set=Targets(v);
        if(set==null || set.Targets.Count==0)return "";
        var clocks=set.Targets.Select(t=>t.CooldownTurns).Distinct().Take(2).ToArray();
        return clocks is [int turns] && turns>=0 && turns<int.MaxValue
            ?$" | shared cooldown remaining {turns}t":" | shared cooldown unknown";
    }

    public static string Observation(EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong region)
    {
        if(Targets(before) is not {} old || Targets(after) is not {} now || old.ViewerEmpireIndex!=now.ViewerEmpireIndex ||
            old.Turn!=now.Turn || old.SandboxFrame>=now.SandboxFrame ||
            before.Meta.GameId!=after.Meta.GameId || before.Meta.LoadId!=after.Meta.LoadId ||
            region>int.MaxValue || old.Targets.Count(t=>t.TargetId==region)!=1 || now.Targets.Count(t=>t.TargetId==region)!=1)return "";
        var a=before.Map.ExploredTerritories.Single(t=>t?.TerritoryIndex==(int)region);
        var b=after.Map.ExploredTerritories.Single(t=>t?.TerritoryIndex==(int)region);
        if(a.SettlementGuid==0 || a.SettlementGuid!=b.SettlementGuid || b.DominantCultureEmpireIndex!=now.ViewerEmpireIndex)return "";
        string initial=a.DominantCultureEmpireIndex==old.ViewerEmpireIndex?"yours":
            a.DominantCultureEmpireIndex>=0 && DiplomaticViewerRules.KnowsMajor(before.Meta,a.DominantCultureEmpireIndex)
                ?"another known empire":"unreported";
        return $" | Territory {region} dominant culture F{old.SandboxFrame} {initial} -> F{now.SandboxFrame} yours. "+
            "Influence and Money show the observed net changes.";
    }
}
