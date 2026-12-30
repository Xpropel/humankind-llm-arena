using HumankindArena.Contracts;
using System.Globalization;

namespace HumankindArena.CliHost;

public static partial class CurrentRulesPanel
{
    public const string StarBasisHelp =
        "MaxFame is the basis for each award. The game scales it by era progress, already earned levels and any matching orientation adjustment, rounds, then applies the Fame bonus. Future payouts may change. Levels and BaseRpn describe objectives.";

    private static string CatchUpHint(EmpireCompleteHumanView view,MatchRulesSnapshotDto rules,string? key)
    {
        if(!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))return "";
        const string label=" | Read-only Catch-Up labels (including ThresholdRpn). Skip inspect_definition for this row.";
        var m=view.Meta;
        if(m.Turn<=0 || m.SandboxFrame<0 || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
           rules.GameId!=m.GameId || rules.LoadId!=m.LoadId || rules.ExtractedTurn!=m.Turn ||
           !(rules.SandboxFrame>=m.SandboxFrame) || view.UnavailableSections is not {Count:0} ||
           !PriorQueueRow.Identifier(key) || IsDeprecatedFormulaKey(key) ||
           rules.Formulas is not {Count:>0} rows || rows.Any(p=>p.Value==null) ||
           rows.Where(p=>string.Equals(p.Key,key,StringComparison.OrdinalIgnoreCase) ||
               string.Equals(p.Value.Key,key,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray() is not [var match] ||
           match.Key!=key || match.Value.Key!=key || match.Value.InfixFormula is not {} text ||
           string.IsNullOrWhiteSpace(text) || text.Any(char.IsControl) || text.Contains("unknown",StringComparison.OrdinalIgnoreCase) ||
           text.Contains("...") || text.Contains('…') || text.Contains('?'))return label+" Exact formula unconfirmed.";
        return label+$" Search view_panel(tab=\"rules\",targetId=\"formulas:{key}\"). Check the full key before using a result.";
    }

    private static void AppendStarRule(System.Text.StringBuilder sb,EmpireCompleteHumanView view,
        MatchRulesSnapshotDto rules,EraStarRuleDto star,string lvText)
    {
        // An exact localized display label is useful even in a legacy rulebook without
        // a clock. A player reward requires an independently bound, current reading.
        var title=view.EraAndCulture?.EraStars?.Where(s=>s!=null &&
            !string.IsNullOrWhiteSpace(star.DefinitionName) &&
            string.Equals(s.DefinitionName,star.DefinitionName,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        string orientLabel=title is [var named] && named.DefinitionName==star.DefinitionName &&
            named.Orientation==star.GameplayOrientation && !string.IsNullOrWhiteSpace(named.LocalizedOrientation) &&
            !named.LocalizedOrientation.Any(char.IsControl)
            ? named.LocalizedOrientation.Trim() : star.GameplayOrientation??"unknown";
        sb.AppendLine($"- {star.DefinitionName ?? "unknown"} ({orientLabel}) | OrientationBonus={BoolState(star.EnableGameplayOrientationBonus)} (factor={FloatValue(star.GameplayOrientationFactor)}) | MaxFame={DecValue(star.MaxFameRewardExact)} | BaseRpn={star.BaseRpnName ?? "none"} | Levels({IntValue(star.LevelsCount)}): {lvText}");
        if(!string.IsNullOrWhiteSpace(rules.GameId) && rules.GameId==view.Meta.GameId &&
            !string.IsNullOrWhiteSpace(rules.LoadId) && rules.LoadId==view.Meta.LoadId &&
            rules.ExtractedTurn==view.Meta.Turn && rules.SandboxFrame>=view.Meta.SandboxFrame &&
            rules.TimelineAndEras.EraStars.Count(x=>x!=null &&
                string.Equals(x.DefinitionName,star.DefinitionName,StringComparison.OrdinalIgnoreCase))==1 &&
            ExactPlayerStar(view,star) is {} current)
            sb.AppendLine($"  E{view.Meta.EmpireIndex} F{view.Meta.SandboxFrame} | {StarObservations(current,view.Meta.Turn)}");
    }

    public static EraStarDto? ExactPlayerStar(EmpireCompleteHumanView view,EraStarRuleDto rule)
    {
        if(rule?.LevelsCount is not int total || total is <1 or >32 || string.IsNullOrWhiteSpace(rule.DefinitionName) ||
            view?.Meta is not {Turn:>0,EmpireIndex:>=0,SandboxFrame:>=0} || view.UnavailableSections is not {Count:0} ||
            view.EraAndCulture?.EraStars is not {Count:>0} stars ||
            stars.Any(s=>s==null || string.IsNullOrWhiteSpace(s.DefinitionName)) ||
            stars.Where(s=>string.Equals(s.DefinitionName,rule.DefinitionName,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray()
                is not [var found] || found.DefinitionName!=rule.DefinitionName ||
            found.UnlockedLevel<0 || found.UnlockedLevel>total || found.MaxLevel!=total ||
            (!string.IsNullOrWhiteSpace(found.Orientation) && !string.IsNullOrWhiteSpace(rule.GameplayOrientation) &&
             found.Orientation!=rule.GameplayOrientation))return null;
        return found;
    }

    // Current observations belong to this seat only, even when public rules are identical.
    // A goal, a next reward and an unlocked award are three independent readings.
    public static string StarObservations(EraStarDto star,int turn)
    {
        static string Number(decimal? n)=>n?.ToString("G29",CultureInfo.InvariantCulture)??"unknown";
        static string Payout(decimal? n)=>n is >=0 ? Number(n):"unknown";
        if(star.MaxLevel is <1 or >32 || star.UnlockedLevel<0 || star.UnlockedLevel>star.MaxLevel || turn<=0)
            return "Star observations unavailable";
        int level=star.UnlockedLevel;
        var parts=new List<string>{$"Exact star level {level}/{star.MaxLevel}",$"Score {Number(star.CurrentScoreExact)}"};
        bool complete=level==star.MaxLevel;
        string target=complete?"complete":Payout(star.NextThresholdExact);
        parts.Add($"Next {target}");
        if(star.AllThresholdsExact?.Count==star.MaxLevel && star.AllThresholdsExact.Any(x=>x>=0) &&
            (complete || !star.NextThresholdExact.HasValue || !star.AllThresholdsExact[level].HasValue ||
             star.AllThresholdsExact[level]==star.NextThresholdExact))
            parts.Add("Goals "+string.Join(", ",star.AllThresholdsExact.Select((v,i)=>$"L{i+1} {Payout(v)}")));
        if(level>0){
            var earned=star.EarnedTiers;
            if(earned!=null && earned.All(e=>e!=null && e.Level>0 && e.Level<=level && e.UnlockTurn is not <0 &&
               !(e.UnlockTurn>turn)) && earned.Select(e=>e.Level).Distinct().Count()==earned.Count){
                for(int i=1;i<=level;i++){
                    var entry=earned.SingleOrDefault(e=>e.Level==i);
                    string when=entry?.UnlockTurn is int t?$" T{t}":"";
                    parts.Add($"Earned L{i}{when} Fame {Payout(entry?.UnlockedRewardExact)}");
                }
            }else parts.Add("Earned Fame unknown");
        }
        if(!complete)
            parts.Add($"Current L{level+1} Fame {(star.FameRewardKnown==true?Payout(star.FameRewardExact):"unknown")}");
        return string.Join(" | ",parts);
    }
}
