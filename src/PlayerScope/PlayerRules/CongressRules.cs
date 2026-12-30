#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{

    public static class CongressRules
    {
        public static bool Scoped(TurnMetaAndVictoryState m,InternationalVoteStateDto x)
        {
            if (m==null || x==null || !x.SnapshotKnown || x.ViewerEmpireIndex!=m.EmpireIndex || m.EmpireIndex<0 ||
                x.Options==null || x.IdeologicalConsensuses==null || x.ActiveCrisisVotes==null ||
                x.ActiveCrisisVotesCount!=x.ActiveCrisisVotes.Count ||
                x.AnyActiveCivicVote!=(x.ActiveCivicVote!=null) || !VoteBinding.PublicSelections(m,x) ||
                !VoteBinding.Current(m) && x.AnyActiveCivicVote!=(x.ActiveCivicVoteIndex>=0))
                return false;
            bool Known(int peer)=>DiplomaticViewerRules.KnowsMajor(m,peer);
            if ((x.NextSessionLeaderEmpireIndex!=-1 && !Known(x.NextSessionLeaderEmpireIndex)) ||
                (x.NumberOfProposableCivics>0 && x.NextSessionLeaderEmpireIndex!=m.EmpireIndex))return false;
            var v=x.ActiveCivicVote;
            if (v!=null && (!x.IsCivicVoteUnlocked || v.State!="Active" || v.TurnBegin>m.Turn ||
                (v.SessionLeaderEmpireIndex!=-1 && !Known(v.SessionLeaderEmpireIndex)) ||
                (!v.MyBallotKnown && v.MyChoiceIndex!=-1)))return false;
            foreach (var c in x.ActiveCrisisVotes)
                if (!x.IsCrisisVoteUnlocked || c==null || VoteBinding.Selector(m,c)==null ||
                    (c.State!="Active" && !(c.IsWaitingForResult==true && (c.State=="EndedByAllEmpireVotes" || c.State=="EndedByForce" || c.State=="EndedByTimeout"))) ||
                    !Known(c.DeclaratorEmpireIndex) || !Known(c.TargetedEmpireIndex) ||
                    c.DeclaratorEmpireIndex==c.TargetedEmpireIndex || c.TurnBegin>m.Turn ||
                    x.ActiveCrisisVotes.FindAll(row=>VoteBinding.Selector(m,row)==VoteBinding.Selector(m,c)).Count!=1 ||
                    (c.MySwayContributionExact.HasValue && (!c.MyBallotKnown || c.MySidedEmpireIndex<0)) ||
                    (c.MySidedEmpireIndex!=-1 && (!c.MyBallotKnown ||
                       c.MySidedEmpireIndex!=c.DeclaratorEmpireIndex && c.MySidedEmpireIndex!=c.TargetedEmpireIndex)))return false;
            foreach (var a in x.Options)
                if (a==null || a.ViewerEmpireIndex!=m.EmpireIndex ||
                    (a.EmpireIndex!=-1 && (!Known(a.EmpireIndex) || a.EmpireIndex==m.EmpireIndex)))return false;
            return true;
        }

        public static bool Available(TurnMetaAndVictoryState m,InternationalVoteStateDto x,CongressOptionDto a)
        {
            if (!Scoped(m,x) || a==null || !x.Options.Contains(a) || a.Flags!="None")return false;
            var v=x.ActiveCivicVote;
            bool civic=v!=null && v.MyBallotKnown && v.CivicName==a.Definition && !string.IsNullOrEmpty(a.Definition);
            bool canBuy=a.EmpireIndex>=0 && a.CanBuy>0 && a.Purchased>=0 && a.LeveragePerAction>=0;
            switch (a.Action)
            {
                case "start_civic_vote":
                    return x.IsCivicVoteUnlocked && v==null && x.NextSessionLeaderEmpireIndex==m.EmpireIndex &&
                        x.NextSessionTurnBegin>=0 && x.NextSessionTurnBegin<=m.Turn && !string.IsNullOrEmpty(a.Definition);
                case "VoteForCivicChoiceIndex":
                    return civic && a.Choice>=0 && v.MyChoiceIndex<0 && !string.IsNullOrEmpty(a.ChoiceName);
                case "BribeForCivicVote":
                    return civic && v.MyChoiceIndex<0 && canBuy;
                case "ContributeToIdeologicalConsensus":
                    return x.IsIdeologicalConsensusUnlocked && a.Choice>=0 && a.Influence>=0 &&
                        x.IdeologicalConsensuses.Exists(y=>y!=null && y.ConsensusIndex==a.Choice &&
                            y.DefinitionName==a.Definition && y.MyContributionCount>=0);
                case "BribeForCrisisVote":
                case "SideWithCrisisDeclarator":
                case "SideWithCrisisTargeted":
                    var c=x.ActiveCrisisVotes.Find(y=>VoteBinding.Matches(m,y,a));
                    if (c==null || c.State!="Active" || !c.MyBallotKnown)return false;
                    return a.Action=="BribeForCrisisVote" ? c.MySidedEmpireIndex<0 && canBuy : c.MySidedEmpireIndex<0;
                default:return false;
            }
        }

        // Match a complete selection, then bind the ticket to the displayed vote/price and
        // purchase count. The native pool can reuse a slot before the next turn.
        public static CongressOptionDto Select(TurnMetaAndVictoryState m,InternationalVoteStateDto x,string order,
            Dictionary<string,string> p,out string review)
        {
            var selected=VoteBinding.Select(m,x,order,p,out review);
            if (Available(m,x,selected) && (selected.Action!="BribeForCrisisVote" && selected.Action!="BribeForCivicVote" ||
                p.TryGetValue("bribeCount",out var text) && int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out var count)
                    && count>=1 && count<=selected.CanBuy))return selected;
            review="";
            return null;
        }

    }
}
