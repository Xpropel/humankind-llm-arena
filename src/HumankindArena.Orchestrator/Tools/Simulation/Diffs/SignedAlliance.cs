using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The offer carries a potential counterproposal price. Signing an
    // ordinary proposal does not by itself establish any payment.
    internal static string? AllianceReadback(int seat,int peer,GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,MajorDiplomaticRelationDto prior,MajorDiplomaticRelationDto now)
    {
        var m=before.Meta;var n=after.Meta;var p=cmd.Parameters;
        if(!BoundNativeChange(cmd,ticket,"OrderDiplomaticAction",before,after) || !ConsistentNativeResult(ticket) ||
            !IdentifiedObservation(before) || !IdentifiedObservation(after) || seat<0 || peer<0 || seat==peer ||
            !m.IsAlive || !n.IsAlive || m.WorldSeed.HasValue || n.WorldSeed.HasValue ||
            m.EmpireIndex!=seat || n.EmpireIndex!=seat || m.Turn<=0 || m.Turn!=n.Turn ||
            m.SeatObservationSequence is not >0 || n.SeatObservationSequence is not >0 || m.SeatObservationSequence>=n.SeatObservationSequence ||
            m.CapturedAtUtc==default || m.CapturedAtUtc>=n.CapturedAtUtc ||
            p.Count!=3 || p.GetValueOrDefault("action")!="SignTreaty" ||
            p.GetValueOrDefault("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) ||
            prior.OtherEmpireIndex!=peer || now.OtherEmpireIndex!=peer || prior.IsFullyKnown!=true || now.IsFullyKnown!=true ||
            prior.OtherIsAlive!=true || now.OtherIsAlive!=true || prior.IsAtWar!=false || now.IsAtWar!=false ||
            prior.DiplomaticState!="Peace" || now.DiplomaticState!="Alliance" || now.TurnWhenStateBegun!=n.Turn ||
            prior.PendingTreatyPropositions is not [{TreatyType:"Alliance"} term] || now.PendingTreatyPropositions is not {Count:0} ||
            term.TurnProposed<0 || term.TurnProposed>m.Turn || term.SignerEmpireIndex!=seat || term.InitiatorEmpireIndex!=peer ||
            prior.Conflict?.Treaty is not {} source || prior.Conflict.ViewerEmpireIndex!=seat || prior.Conflict.PartnerEmpireIndex!=peer ||
            now.Conflict==null || now.Conflict.ViewerEmpireIndex!=seat || now.Conflict.PartnerEmpireIndex!=peer ||
            term.BribeExact<0 || source.BribeExact!=term.BribeExact ||
            p.GetValueOrDefault("review") is not {Length:64} reviewed || reviewed!=BilateralOrderRules.Reply(seat,prior,"SignTreaty") ||
            reviewed!=BilateralOrderRules.Offer(seat,peer,source.Category,source.Status,source.InitiatorEmpireIndex,
                source.SignerEmpireIndex,source.TurnProposed,source.Bribe,source.BribeExact))return null;
        if(now.Conflict.Treaty is {} retained &&
            (retained.Status!="Signed" || retained.Category!="Alliance" || retained.InitiatorEmpireIndex!=peer ||
             retained.SignerEmpireIndex!=seat || retained.TurnProposed!=term.TurnProposed))return null;
        bool Safe(string? value)=>value is {Length:>0 and <=64} && value is not ("Unknown" or "None") &&
            value.All(c=>c=='_' || char.IsAsciiLetterOrDigit(c));
        string detail=$" Alliance active since T{n.Turn} (F{m.SandboxFrame} -> F{n.SandboxFrame}).";
        var levels=new List<string>();
        foreach(string topic in new[]{"Military","Economical","Cultural","Information"}){
            var a=prior.CurrentLevels?.Level(topic);var b=now.CurrentLevels?.Level(topic);
            if(Safe(a) && Safe(b) && a!=b)levels.Add($"{topic} {a} -> {b}");
        }
        if(levels.Count>0)detail+=" Agreement changes | "+string.Join(" | ",levels)+".";
        int? Active(EmpireCompleteHumanView v){
            var board=v.Diplomacy;
            if(board.GrievanceViewerEmpireIndex!=seat || !DiplomaticViewerRules.CanReadGrievancePartner(v,peer) ||
                board.Grievances is not {} rows || rows.Any(x=>x==null || x.AggrievedEmpireIndex!=seat || x.Index<0 ||
                    x.TurnCreated<0 || x.TurnCreated>v.Meta.Turn || x.OffenderEmpireIndex<0 || x.OffenderEmpireIndex==seat) ||
                rows.DistinctBy(x=>x.Index).Count()!=rows.Count)return null;
            var relevant=rows.Where(x=>x.OffenderEmpireIndex==peer).ToArray();
            if(relevant.Any(x=>x.Status is not ("Active" or "Renounced" or "Superseded") ||
                x.Status=="Active" && (x.Renounced==true || x.OverridedByDemand==true)))return null;
            return relevant.Count(x=>x.Status=="Active");
        }
        if(Active(before) is int count && count>0 && Active(after)==0)
            detail+=$" Your active grievances against E{peer} went from {count} to 0. Signing clears prior grievances between the two empires.";
        return detail;
    }
}