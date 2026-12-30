#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static partial class VoteBinding
    {
        public static bool Current(TurnMetaAndVictoryState meta) =>
            Version.TryParse(meta?.BridgeVersion,out var version) && version >= new Version(0,6,19);

        public static bool CrisisAction(string action) => action=="SideWithCrisisDeclarator" ||
            action=="SideWithCrisisTargeted" || action=="BribeForCrisisVote";

        // Only public fields enter the label. Another hidden crisis opening, closing,
        // or recycling a native index cannot alter this player's existing selection.
        public static string CrisisKey(TurnMetaAndVictoryState m,int from,int to,int start,int end)
        {
            if (m==null || m.EmpireIndex<0 || start<0 || start>m.Turn || end<start || from==to ||
                !DiplomaticViewerRules.KnowsMajor(m,from) || !DiplomaticViewerRules.KnowsMajor(m,to))return null;
            return FormattableString.Invariant($"E{m.EmpireIndex}-E{from}-E{to}-T{start}-T{end}");
        }

        public static string Selector(TurnMetaAndVictoryState m,InternationalCrisisVoteDto row)
        {
            if (row==null)return null;
            if (!Current(m))return row.PoolAllocationIndex>=0 ?
                row.PoolAllocationIndex.Value.ToString(CultureInfo.InvariantCulture):null;
            return row.PoolAllocationIndex.HasValue ? null :
                CrisisKey(m,row.DeclaratorEmpireIndex,row.TargetedEmpireIndex,row.TurnBegin,row.TurnEnd);
        }

        public static string Selector(TurnMetaAndVictoryState m,CongressOptionDto option)
        {
            if (option==null || !CrisisAction(option.Action) || option.ViewerEmpireIndex!=m?.EmpireIndex)return null;
            if (!Current(m))return option.CrisisId>=0 ? option.CrisisId.Value.ToString(CultureInfo.InvariantCulture):null;
            return option.CrisisId.HasValue ? null : option.CrisisSelection;
        }

        public static bool Matches(TurnMetaAndVictoryState m,InternationalCrisisVoteDto row,CongressOptionDto option)
        {
            var key=Selector(m,row);
            return key!=null && key==Selector(m,option);
        }

        public static bool PublicSelections(TurnMetaAndVictoryState m,InternationalVoteStateDto x)
        {
            if (m==null || x==null || x.ActiveCrisisVotes==null || x.Options==null || x.ViewerEmpireIndex!=m.EmpireIndex)
                return false;
            if (!Current(m))return true;
            // Old captures of a locked Congress can contain -1. An active native
            // index is never an acceptable current selector.
            if (x.ActiveCivicVoteIndex.HasValue && (x.AnyActiveCivicVote || x.ActiveCivicVoteIndex!=-1) ||
                x.AnyActiveCivicVote!=(x.ActiveCivicVote!=null) ||
                x.ActiveCrisisVotesCount!=x.ActiveCrisisVotes.Count)return false;
            var visible=new Dictionary<string,InternationalCrisisVoteDto>(StringComparer.Ordinal);
            foreach (var crisis in x.ActiveCrisisVotes)
            {
                var key=Selector(m,crisis);
                if (key==null || visible.ContainsKey(key) || !x.IsCrisisVoteUnlocked)return false;
                visible.Add(key,crisis);
            }
            foreach (var a in x.Options)
            {
                if (a==null || a.CrisisId.HasValue || a.ViewerEmpireIndex!=m.EmpireIndex)return false;
                if (!CrisisAction(a.Action))
                {
                    if (a.CrisisSelection!=null)return false;
                    continue;
                }
                if (a.CrisisSelection==null || !visible.TryGetValue(a.CrisisSelection,out var c) ||
                    c.State!="Active" || !c.MyBallotKnown)return false;
            }
            return true;
        }

        private static bool ExactKeys(string action,Dictionary<string,string> p)
        {
            bool Shape(params string[] keys)
            {
                if (p.Count!=keys.Length+(p.ContainsKey("review")?1:0))return false;
                foreach (var key in keys)
                    if (!p.TryGetValue(key,out var raw) || string.IsNullOrWhiteSpace(raw))return false;
                return true;
            }
            switch (action)
            {
                case "start_civic_vote":return Shape("civicName");
                case "VoteForCivicChoiceIndex":return Shape("action","civicChoiceIndex");
                case "BribeForCivicVote":return Shape("action","targetedEmpireIndex","bribeCount");
                case "ContributeToIdeologicalConsensus":return Shape("action","ideologicalConsensusIndex");
                case "SideWithCrisisDeclarator":
                case "SideWithCrisisTargeted":return Shape("action","crisisSelection");
                case "BribeForCrisisVote":return Shape("action","crisisSelection","targetedEmpireIndex","bribeCount");
                default:return false;
            }
        }
    }
}
