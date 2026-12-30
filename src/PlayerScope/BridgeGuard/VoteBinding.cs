#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static partial class VoteBinding
    {
        // Public sway totals can include unmet voters. Their identities cannot be
        // present in either the ballot list or the per-choice list in a player reply.
        public static bool ScopedIdentities(TurnMetaAndVictoryState meta, InternationalVoteStateDto congress)
        {
            if (meta == null || congress == null || congress.ViewerEmpireIndex != meta.EmpireIndex ||
                congress.ActiveCrisisVotes == null) return false;
            bool Readable(List<CongressBallotTallyDto> totals, List<CongressKnownBallotDto> ballots,
                int ownChoice, Func<int,bool> choice)
            {
                if (totals == null || ballots == null) return false;
                var choices = new HashSet<int>();
                var voters = new Dictionary<int,int>();
                foreach (var tally in totals)
                {
                    if (tally?.KnownVoterEmpireIndices == null || !choice(tally.ChoiceIndex) ||
                        !choices.Add(tally.ChoiceIndex) || tally.VoterCount < tally.KnownVoterEmpireIndices.Count ||
                        (meta.NumberOfMajorEmpires > 0 && tally.VoterCount > meta.NumberOfMajorEmpires)) return false;
                    foreach (var voter in tally.KnownVoterEmpireIndices)
                    {
                        if (!DiplomaticViewerRules.KnowsMajor(meta, voter) || voters.ContainsKey(voter)) return false;
                        voters.Add(voter, tally.ChoiceIndex);
                    }
                }
                foreach (var ballot in ballots)
                {
                    if (ballot == null || !voters.TryGetValue(ballot.EmpireIndex, out int id) ||
                        ballot.ChoiceIndex != id || (ballot.EmpireIndex == meta.EmpireIndex && id != ownChoice)) return false;
                    voters.Remove(ballot.EmpireIndex);
                }
                return voters.Count == 0;
            }
            var civic = congress.ActiveCivicVote;
            if (civic != null && !Readable(civic.ChoiceTallies, civic.KnownBallots, civic.MyChoiceIndex, x => x >= 0))
                return false;
            foreach (var crisis in congress.ActiveCrisisVotes)
            {
                if (crisis == null) return false;
                bool Side(int id) => id == crisis.DeclaratorEmpireIndex || id == crisis.TargetedEmpireIndex;
                if (!Readable(crisis.SideTallies, crisis.KnownBallots, crisis.MySidedEmpireIndex, Side)) return false;
                if (crisis.WinnerEmpireIndex.HasValue || crisis.LoserEmpireIndex.HasValue)
                {
                    if (crisis.State == "Active" || !(crisis.WinnerEmpireIndex is int winner) ||
                        !(crisis.LoserEmpireIndex is int loser) || winner == loser || !Side(winner) || !Side(loser)) return false;
                }
            }
            return true;
        }

        public static CongressOptionDto Select(TurnMetaAndVictoryState m,InternationalVoteStateDto x,string order,
            Dictionary<string,string> p,out string review)
        {
            review="";
            if (p==null || m==null || m.EmpireIndex<0 || x==null || x.ViewerEmpireIndex!=m.EmpireIndex ||
                !x.SnapshotKnown || x.Options==null || x.ActiveCrisisVotes==null || x.IdeologicalConsensuses==null)return null;
            string Read(string name)=>p.TryGetValue(name,out var s)?s:"";
            int Num(string name)=>int.TryParse(Read(name),NumberStyles.None,CultureInfo.InvariantCulture,out int n)?n:-1;
            string action=order=="vote_congress"? Read("action"):order;
            // NativeOrders17.md:9 — start_crisis_vote (OrderStartCrisisVote) is blocked; players initiate crises via DeclareInternationalCrisis.
            if ((order!="vote_congress" && order!="start_civic_vote") ||
                (order=="vote_congress" && (action=="start_civic_vote" || action=="start_crisis_vote")))return null;
            bool current=Current(m);
            if (current && (!ExactKeys(action,p) || !PublicSelections(m,x)))return null;
            CongressOptionDto found=null;
            foreach (var a in x.Options)
            {
                if (a==null || a.Action!=action || a.ViewerEmpireIndex!=m.EmpireIndex ||
                    (a.EmpireIndex>=0 && (a.EmpireIndex==m.EmpireIndex || !DiplomaticViewerRules.KnowsMajor(m,a.EmpireIndex))))continue;
                if (action=="start_civic_vote" && a.Definition!=Read("civicName"))continue;
                if (a.EmpireIndex>=0 && a.EmpireIndex!=Num("targetedEmpireIndex"))continue;
                if (CrisisAction(action) && (current ? Selector(m,a)!=Read("crisisSelection") :
                    !(a.CrisisId>=0) || a.CrisisId!=Num("crisisVoteIndex")))continue;
                if (a.Choice>=0 && a.Choice!=Num(action=="VoteForCivicChoiceIndex"?"civicChoiceIndex":"ideologicalConsensusIndex"))continue;
                if ((action=="BribeForCivicVote" || action=="BribeForCrisisVote") && Num("bribeCount")<1)continue;
                if (found!=null)return null;
                found=a;
            }
            if (found==null)return null;
            var crisis=CrisisAction(action) ? x.ActiveCrisisVotes.Find(y=>Matches(m,y,found)):null;
            if (CrisisAction(action) && (crisis==null || crisis.DeclaratorEmpireIndex==crisis.TargetedEmpireIndex ||
                !DiplomaticViewerRules.KnowsMajor(m,crisis.DeclaratorEmpireIndex) ||
                !DiplomaticViewerRules.KnowsMajor(m,crisis.TargetedEmpireIndex) ||
                x.ActiveCrisisVotes.FindAll(y=>Matches(m,y,found)).Count!=1))return null;
            var axis=action=="ContributeToIdeologicalConsensus"?
                x.IdeologicalConsensuses.Find(y=>y.ConsensusIndex==found.Choice):null;
            bool civic=action=="start_civic_vote" || action=="VoteForCivicChoiceIndex" || action=="BribeForCivicVote";
            var cv=civic?x.ActiveCivicVote:null;
            var label=FormattableString.Invariant(
                $"{m.EmpireIndex}|{m.Turn}|{action}|{found.Definition}|{found.Choice}|{found.ChoiceName}|{found.CrisisId}|{found.EmpireIndex}|{found.Purchased}|{ReviewNumber.Price(found.PurchasedSwayExact)}|{ReviewNumber.Bits(found.PurchasedSway)}|{ReviewNumber.Bits(found.LeveragePerAction)}|{ReviewNumber.Bits(found.Influence)}|{ReviewNumber.Price(found.LeveragePerActionExact)}|{ReviewNumber.Price(found.InfluenceExact)}|{Num("bribeCount")}|{(civic?(int?)x.ActiveCivicVoteIndex:null)}|{cv?.CivicName}|{cv?.TurnBegin}|{cv?.TurnEnd}|{cv?.SessionLeaderEmpireIndex}|{cv?.MyChoiceIndex}|{crisis?.TurnBegin}|{crisis?.TurnEnd}|{crisis?.State}|{crisis?.MyBallotKnown}|{crisis?.DeclaratorEmpireIndex}|{crisis?.TargetedEmpireIndex}|{crisis?.MySidedEmpireIndex}|{ReviewNumber.Price(crisis?.MySwayContributionExact)}|{axis?.MyContributionCount}|{found.Flags}|{found.DeclarationFlags}|{found.DeclarationAffordable}");
            if (current)
                label=FormattableString.Invariant($"{m.GameId}|{m.LoadId}|{label}|{found.CrisisSelection}|{found.CanBuy}|{cv?.State}|{cv?.MyBallotKnown}");
            using (var sha=SHA256.Create())
                review=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(label))).Replace("-","");
            return found;
        }
    }
}
