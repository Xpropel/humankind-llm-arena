#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class DeedVisibility
    {
        // Same allocation of rows as CompetitiveDeedsPanel.RefreshItems and
        // RefreshSimilarItems. Never place the collapsed target count on the wire.
        public static IEnumerable<CompetitiveDeedDto> PanelRows(IList<CompetitiveDeedDto> group)
        {
            if(group==null || group.Count==0)yield break;
            var first=group.FirstOrDefault(d=>d.IsActive==true || d.WinningEmpireIndices?.Count>0);
            if(first==null)yield break;
            if(first.DeedType=="Common"){yield return first;yield break;}
            if(first.GroupedUntilWon!=false && group.Any(d=>d.CanBeWonByViewer==true))
                yield return new CompetitiveDeedDto{ViewerEmpireIndex=first.ViewerEmpireIndex,
                    DefinitionName=first.DefinitionName,LocalizedName=first.LocalizedName,Description=first.Description,
                    GroupedUntilWon=first.GroupedUntilWon,IsSpecified=false,CanBeWonByViewer=true,
                    FameReward=first.FameReward,FameRewardExact=first.FameRewardExact,
                    ViewerFameRewardExact=first.ViewerFameRewardExact};
            foreach(var d in group.SkipWhile(row=>!ReferenceEquals(row,first)))
            {
                if(d.GroupedUntilWon!=false && d.CanBeWonByViewer==true)continue;
                yield return d;
            }
        }

        public static List<int?> ProjectWinners(TurnMetaAndVictoryState meta,int seat,int count,int[] native)
        {
            if(meta==null || seat<0 || seat!=meta.EmpireIndex || seat>=meta.NumberOfMajorEmpires ||
                count<0 || count>meta.NumberOfMajorEmpires || (count!=0 && (native==null || native.Length<count)))return null;
            var results=new List<int?>(count);
            var seen=new HashSet<int>();
            for(int i=0;i<count;i++)
            {
                int id=native[i];
                if(id<0 || id>=meta.NumberOfMajorEmpires || !seen.Add(id))return null;
                results.Add(DiplomaticViewerRules.KnowsMajor(meta,id)?id:(int?)null);
            }
            return results;
        }

        public static bool NoticeAllowed(CompetitiveDeedDto deed,int viewer,string category) =>
            deed?.ViewerEmpireIndex==viewer && deed.IsSpecified==true &&
            ((category=="CompetitiveDeedWonByYou" && deed.WonByViewer==true) ||
             (category=="CompetitiveDeedLocked" && deed.IsActive==false && deed.WonByViewer==false &&
                deed.WinningEmpireIndices?.Count>0));

        public static CompetitiveDeedDto Notice(EmpireCompleteHumanView view,TurnNotificationDto n) =>
            MatchNotice(view,n,true);

        private static CompetitiveDeedDto MatchNotice(EmpireCompleteHumanView view,TurnNotificationDto n,bool unique)
        {
            if(n?.Fields==null || view?.WondersAndProjects?.CompetitiveDeeds==null ||
                !n.Fields.TryGetValue("CompetitiveDeedDefinitionName",out string name))return null;
            n.Fields.TryGetValue("CompetitiveDeedElementName",out string element);
            n.Fields.TryGetValue("CompetitiveDeedMapTarget",out string target);
            n.Fields.TryGetValue("CompetitiveDeedWinningTurn",out string turn);
            var matches=view.WondersAndProjects.CompetitiveDeeds.Where(d=>NoticeAllowed(d,view.Meta.EmpireIndex,n.Category) &&
                d.DefinitionName==name && d.ElementName==element && d.MapTargetName==target &&
                d.ViewerWinningTurn?.ToString(System.Globalization.CultureInfo.InvariantCulture)==turn).Take(2).ToArray();
            return matches.Length==1 || (!unique && matches.Length>0)?matches[0]:null;
        }

        private static bool SafeNotice(EmpireCompleteHumanView v,TurnNotificationDto n)
        {
            if(n?.Category is not ("CompetitiveDeedLocked" or "CompetitiveDeedWonByYou"))return true;
            if(n.Fields==null || n.Payload==null)return false;
            bool bound=false;
            foreach(string key in n.Fields.Keys.Concat(n.Payload.Keys).Distinct(StringComparer.Ordinal))
            {
                if(key is "Focus" or "WorldPosition" or "FocusMode")continue;
                if(key is not ("CompetitiveDeedDefinitionName" or "CompetitiveDeedElementName" or
                    "CompetitiveDeedMapTarget" or "CompetitiveDeedWinningTurn"))return false;
                if(!n.Fields.TryGetValue(key,out string field) || !n.Payload.TryGetValue(key,out object payload) ||
                    string.IsNullOrEmpty(field) || Convert.ToString(payload,System.Globalization.CultureInfo.InvariantCulture)!=field)
                    return false;
                bound=true;
            }
            // Distinct hidden targets can have identical safe fields. Do not infer
            // one such instance, or reject its player-safe shared label.
            return !bound || MatchNotice(v,n,false)!=null;
        }

        private static bool SafeRow(EmpireCompleteHumanView v,CompetitiveDeedDto d)
        {
            var meta=v.Meta;
            if(d==null || string.IsNullOrWhiteSpace(d.DefinitionName))return false;
            if(d.ViewerEmpireIndex==null)
                return v.WondersAndProjects.CompetitiveDeedsObserved==null && d.IsSpecified==null &&
                    d.WinningEmpireIndices==null && d.ViewerWinningTurn==null && d.ElementName==null &&
                    d.MapTargetName==null && (!d.WinnerEmpireIndex.HasValue || d.WinnerEmpireIndex==-1 ||
                        DiplomaticViewerRules.KnowsMajor(meta,d.WinnerEmpireIndex.Value));
            if(d.ViewerEmpireIndex!=meta.EmpireIndex || d.InstanceIndex!=null || d.WinnerEmpireIndex!=null ||
                d.IsCompleted!=null || !d.IsSpecified.HasValue)return false;
            if(!d.IsSpecified.Value)
                return d.GroupedUntilWon!=false && d.CanBeWonByViewer==true && d.DeedType==null &&
                    d.IsActive==null && d.WonByViewer==null && d.ViewerWinningTurn==null &&
                    d.ElementName==null && d.MapTargetName==null && d.WinningEmpireIndices==null;
            var winners=d.WinningEmpireIndices;
            if(winners==null || winners.Count>meta.NumberOfMajorEmpires ||
                winners.Count(i=>!i.HasValue)>Enumerable.Range(0,meta.NumberOfMajorEmpires)
                    .Count(i=>!DiplomaticViewerRules.KnowsMajor(meta,i)) ||
                winners.Where(i=>i.HasValue).GroupBy(i=>i.Value).Any(g=>g.Count()!=1 || !DiplomaticViewerRules.KnowsMajor(meta,g.Key)) ||
                d.WonByViewer!=winners.Contains(meta.EmpireIndex) || !d.IsActive.HasValue ||
                d.CanBeWonByViewer!=(d.IsActive.Value && d.WonByViewer==false) ||
                (d.DeedType!="Common" && d.CanBeWonByViewer==true && d.GroupedUntilWon!=false) ||
                (d.ViewerWinningTurn.HasValue && (d.WonByViewer!=true || d.ViewerWinningTurn<0 || d.ViewerWinningTurn>meta.Turn)))
                return false;
            if(d.MapTargetName!=null)
            {
                if(d.ElementName!=null || string.IsNullOrWhiteSpace(d.MapTargetName))return false;
                if(d.DeedType=="PerContinent")
                {
                    if(v.Map?.DeedContinentNames!=null)return v.Map.DeedContinentNames.Contains(d.MapTargetName);
                    // Older archives recorded the association on the explored territory itself.
                    return v.Map?.ExploredTerritories?.Any(t=>t!=null && t.ContinentName==d.MapTargetName)==true;
                }
                return d.DeedType=="PerNaturalWonder" && v.Map?.ExploredHexTiles?.Any(h=>h!=null &&
                    h.NaturalWonderName==d.MapTargetName && h.VisibilityState is "LiveVisible" or "ExploredFogged" or "Detected")==true;
            }
            if(d.ElementName==null)return true;
            if(string.IsNullOrWhiteSpace(d.ElementName) || d.GroupedUntilWon==null)return false;
            if(d.DeedType=="PerTechnology")
                return v.Technology?.AllTechnologies?.Count(n=>n?.DefinitionName==d.ElementName)==1;
            return d.DeedType is "PerNationalProject" or "PerRepeatable" or "PerSettlementImprovement";
        }

        public static bool Scoped(EmpireCompleteHumanView v)
        {
            var state=v?.WondersAndProjects;
            var rows=state?.CompetitiveDeeds;
            if(rows==null || v.Meta==null || v.Meta.NumberOfMajorEmpires<0 ||
                (rows.Count>0 && (state.CompetitiveDeedsEnabled==false ||
                state.CompetitiveDeedsObserved==false)) || rows.Any(d=>!SafeRow(v,d)))return false;
            var labels=v.Map?.DeedContinentNames;
            if(labels!=null && (state.CompetitiveDeedsEnabled!=true || state.CompetitiveDeedsObserved!=true ||
                v.Map.ExploredTerritories==null || labels.Count!=0 && v.Map.ExploredTerritories.Count==0 ||
                v.Map.ExploredTerritories.Any(t=>t==null || t.ContinentIndex.HasValue || !string.IsNullOrEmpty(t.ContinentName)) ||
                labels.Any(x=>string.IsNullOrWhiteSpace(x) || x.TrimStart().StartsWith("%",StringComparison.Ordinal) ||
                    x.Any(char.IsControl)) ||
                !labels.SequenceEqual(rows.Where(d=>d.IsSpecified==true && d.ViewerEmpireIndex==v.Meta.EmpireIndex &&
                    d.DeedType=="PerContinent" && d.MapTargetName!=null).Select(d=>d.MapTargetName)
                    .Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal))))return false;
            if(state.CompetitiveDeedsObserved.HasValue &&
                v.EventsAndNotifications?.RecentNotifications?.Any(n=>!SafeNotice(v,n))==true)return false;
            foreach(var g in rows.Where(d=>d.ViewerEmpireIndex.HasValue).GroupBy(d=>d.DefinitionName,StringComparer.Ordinal))
                if(g.Count(d=>d.IsSpecified==false)>1 || g.Select(d=>d.GroupedUntilWon).Distinct().Count()>1 ||
                    (g.Any(d=>d.DeedType=="Common") && g.Count()!=1))return false;
            return true;
        }
    }
}
