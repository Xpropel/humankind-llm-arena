using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static (OrderOutcomeKind Outcome,string Feedback)? CongressEvidence(int me,GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if (cmd.ActionType is not ("start_civic_vote" or "vote_congress"))return null;
        var pending=(OrderOutcomeKind.PendingOrUnverified,"The requested change is not visible on this ballot. Inspect the current Congress before retrying.");
        string expected=cmd.ActionType switch {
            "start_civic_vote"=>"OrderStartCivicVote",_=>"OrderInternationalAction"};
        var x=before.Diplomacy.InternationalCongress;
        var y=after.Diplomacy.InternationalCongress;
        var p=cmd.Parameters;
        var a=CongressRules.Select(before.Meta,x,cmd.ActionType,p,out string quote);
        if (a==null || quote!=p.GetValueOrDefault("review") || !ticket.Succeeded || IsTimeoutResult(ticket) || ticket.OrderType!=expected ||
            after.Meta.SandboxFrame<=before.Meta.SandboxFrame || before.UnavailableSections.Count!=0 ||
            after.UnavailableSections.Count!=0 || !CongressRules.Scoped(after.Meta,y))return pending;
        var cv=y.ActiveCivicVote;
        if (VoteBinding.Current(before.Meta)!=VoteBinding.Current(after.Meta) ||
            before.Meta.EmpireIndex!=me || after.Meta.EmpireIndex!=me || before.Meta.Turn!=after.Meta.Turn ||
            before.Meta.GameId!=after.Meta.GameId || before.Meta.LoadId!=after.Meta.LoadId)return pending;
        bool sameCivic=(VoteBinding.Current(before.Meta) || x.ActiveCivicVoteIndex==y.ActiveCivicVoteIndex) &&
            x.ActiveCivicVote is { } prev && cv is {MyBallotKnown:true} &&
            cv.CivicName==prev.CivicName && cv.SessionLeaderEmpireIndex==prev.SessionLeaderEmpireIndex &&
            cv.TurnBegin==prev.TurnBegin && cv.TurnEnd==prev.TurnEnd;
        var old=x.ActiveCrisisVotes.Find(c=>VoteBinding.Matches(before.Meta,c,a));
        var cr=old==null?null:y.ActiveCrisisVotes.Find(c=>VoteBinding.Matches(after.Meta,c,a) &&
            c.DeclaratorEmpireIndex==old.DeclaratorEmpireIndex && c.TargetedEmpireIndex==old.TargetedEmpireIndex &&
            c.TurnBegin==old.TurnBegin && c.TurnEnd==old.TurnEnd && c.MyBallotKnown);
        bool Bought()=>int.TryParse(p.GetValueOrDefault("bribeCount"),out int count) && count>0 &&
            a.Purchased>=0 && y.Options.Count(b=>b.Action==a.Action && b.EmpireIndex==a.EmpireIndex &&
                VoteBinding.Selector(after.Meta,b)==VoteBinding.Selector(before.Meta,a) && b.Definition==a.Definition)==1 &&
            y.Options.Any(b=>b.Action==a.Action && b.EmpireIndex==a.EmpireIndex && VoteBinding.Selector(after.Meta,b)==VoteBinding.Selector(before.Meta,a) &&
                b.Definition==a.Definition && b.Purchased>=0 && (long?)b.Purchased-a.Purchased==count);

        bool Axis(IdeologicalConsensusDto c)=>c.ConsensusIndex==a.Choice && c.DefinitionName==a.Definition;
        bool seen=a.Action switch {
            "VoteForCivicChoiceIndex"=>sameCivic && cv!.MyChoiceIndex==a.Choice,
            "BribeForCivicVote"=>sameCivic && Bought(),
            "SideWithCrisisDeclarator"=>cr!=null && cr.MySidedEmpireIndex==cr.DeclaratorEmpireIndex,
            "SideWithCrisisTargeted"=>cr!=null && cr.MySidedEmpireIndex==cr.TargetedEmpireIndex,
            "BribeForCrisisVote"=>cr!=null && Bought(),
            "start_civic_vote"=>x.ActiveCivicVote==null && cv!=null && cv.CivicName==a.Definition &&
                cv.SessionLeaderEmpireIndex==me && cv.TurnBegin==before.Meta.Turn,
            "ContributeToIdeologicalConsensus"=>y.IdeologicalConsensuses.Find(Axis)?.MyContributionCount -
                x.IdeologicalConsensuses.Find(Axis)?.MyContributionCount==1,
            _=>false
        };
        return seen?(OrderOutcomeKind.Applied,$"Verified {a.Action} for E{me} in the current Congress."):pending;
    }
}
