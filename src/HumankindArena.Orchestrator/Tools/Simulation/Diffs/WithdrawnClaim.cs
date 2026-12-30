using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Every outgoing term is dismissed, including invalid ones. Incoming
    // terms belong to another owner and may keep a crisis open.
    internal static bool WithdrawalClosed(int viewer,int other,MajorDiplomaticRelationDto prior,
        MajorDiplomaticRelationDto current,List<DemandDto> outgoing,List<DemandDto> remaining)
    {
        if(viewer<0 || other<0 || viewer==other || prior.OtherEmpireIndex!=other || current.OtherEmpireIndex!=other ||
            prior.IsAtWar!=false || current.IsAtWar!=false || prior.Conflict?.DemandSourcesRead!=true ||
            prior.Conflict.CrisisStatus is not ("OnGoing" or "DemandRefused") ||
            current.Conflict is not {DemandSourcesRead:true,HasStalled:false,LastRefuserEmpireIndex:null,
                MustAnswerEnforcedDemand:false} state ||
            prior.AvailableActions is not {} choices || choices.Any(x=>x==null) ||
            choices.Where(x=>x.Action=="WithdrawDemands").Take(2).ToArray() is not [var selected] ||
            !selected.IsAvailable || selected.FailureFlags is not ("" or "None") ||
            outgoing is not {Count:>0} || outgoing.Any(x=>x==null || x.Index<0 || x.InitiatorEmpireIndex!=viewer ||
                x.TargetEmpireIndex!=other || x.Status is not ("Valid" or "Invalid") || x.IncomingReference!=null) ||
            outgoing.GroupBy(x=>x.Index).Any(g=>g.Count()!=1) || remaining==null ||
            remaining.Any(x=>x==null || x.InitiatorEmpireIndex==viewer && x.TargetEmpireIndex==other))return false;
        var incoming=remaining.Where(x=>x.InitiatorEmpireIndex==other && x.TargetEmpireIndex==viewer).ToList();
        return !incoming.Any(x=>x.Index<0 || x.Status is not ("Valid" or "Invalid")) &&
            !incoming.GroupBy(x=>x.Index).Any(g=>g.Count()!=1) && state.CrisisStatus==(incoming.Count==0?"None":"OnGoing");
    }
}