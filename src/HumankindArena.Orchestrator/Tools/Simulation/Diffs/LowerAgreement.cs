using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A changed level can also be an upgrade from another simultaneous interaction.
    // Require the reverse upgrade link and the same visible pair of participants.
    private static bool ConfirmLowerAgreement(int me,int peer,string action,string category,
        MajorDiplomaticRelationDto left,MajorDiplomaticRelationDto right,
        GameActionCommandDto command,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var m=before.Meta;var n=after.Meta;
        if(!BoundNativeChange(command,ticket,"OrderDiplomaticAction",before,after) ||
            ticket.PostOrderResponseValue!=1 || HasEngineFailureFlags(ticket) || !string.IsNullOrEmpty(ticket.FailureCode) ||
            command.Parameters.Count!=2 || command.Parameters.GetValueOrDefault("action")!="Break"+category+"Agreement" ||
            command.Parameters.GetValueOrDefault("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) ||
            m.EmpireIndex!=me || m.NumberOfMajorEmpires!=n.NumberOfMajorEmpires || peer<0 || peer>=m.NumberOfMajorEmpires ||
            !m.IsAlive || !n.IsAlive || m.WorldSeed.HasValue || n.WorldSeed.HasValue ||
            m.SeatObservationSequence is not >0 || n.SeatObservationSequence is not >0 ||
            n.SeatObservationSequence<=m.SeatObservationSequence || m.CapturedAtUtc==default ||
            m.CapturedAtUtc>=n.CapturedAtUtc || string.IsNullOrWhiteSpace(m.LoadId) || string.IsNullOrWhiteSpace(m.GameId) ||
            left.DiplomaticState is not ("Peace" or "Alliance") || left.DiplomaticState!=right.DiplomaticState ||
            left.TurnWhenStateBegun!=right.TurnWhenStateBegun || left.TurnWhenStateBegun>m.Turn ||
            left.AvailableActions?.Where(a=>a?.Action==action).Take(2).ToArray() is not
                [{IsAvailable:true,CanAfford:true,FailureFlags:null or "" or "None"}])return false;
        foreach(var rel in new[]{left,right}){
            if(rel.OtherEmpireIndex!=peer || rel.OtherIsAlive!=true || rel.IsFullyKnown!=true || rel.IsAtWar!=false ||
                rel.PendingAgreementProposition!=null || rel.Conflict is not {} c || c.ViewerEmpireIndex!=me ||
                c.PartnerEmpireIndex!=peer || c.Agreement!=null || c.EffectiveState!=rel.DiplomaticState)return false;
        }
        foreach(var key in new[]{"Military","Cultural","Information","Economical"}){
            var first=left.CurrentLevels?.Level(key);var last=right.CurrentLevels?.Level(key);
            if(string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(last) ||
               first is "Unknown" or "Count" || last is "Unknown" or "Count")return false;
            if(key==category){
                if(first==last || left.NextLevels?.Level(key)==last || right.NextLevels?.Level(key)!=first)return false;
            }else if(first!=last)return false;
        }
        return true;
    }
}
