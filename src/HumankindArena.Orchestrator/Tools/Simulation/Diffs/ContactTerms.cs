using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    internal static string ContactTerms(GameActionCommandDto command,GameActionResultDto reply,
        EmpireCompleteHumanView a,EmpireCompleteHumanView b,int peer)
    {
        if(!BoundNativeChange(command,reply,"OrderDiplomaticAction",a,b) || !ConsistentNativeResult(reply) ||
            command.ActionType!="diplomatic_action" || command.Parameters.Count!=2 ||
            command.Parameters.GetValueOrDefault("action")!="IntroduceYourself" ||
            command.Parameters.GetValueOrDefault("otherEmpireIndex")!=peer.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
            !IdentifiedObservation(a) || !IdentifiedObservation(b) || !a.Meta.IsAlive || !b.Meta.IsAlive ||
            a.Meta.SeatObservationSequence<=0 || b.Meta.SeatObservationSequence<=a.Meta.SeatObservationSequence ||
            peer<0 || peer==a.Meta.EmpireIndex || peer>=a.Meta.NumberOfMajorEmpires ||
            a.Meta.NumberOfMajorEmpires!=b.Meta.NumberOfMajorEmpires ||
            !DiplomaticViewerRules.KnowsMajor(a.Meta,peer) || a.Meta.KnownFameStandings.Count(k=>k?.EmpireIndex==peer)!=1 ||
            a.Diplomacy?.MajorRelations?.Where(r=>r?.OtherEmpireIndex==peer).Take(2).ToArray() is not [var from] ||
            b.Diplomacy?.MajorRelations?.Where(r=>r?.OtherEmpireIndex==peer).Take(2).ToArray() is not [var to] ||
            from.IsFullyKnown!=false || from.OtherIsAlive!=true || from.DiplomaticState!="PartialyKnown" ||
            from.Conflict?.EffectiveState!="PartialyKnown" || !DiplomaticViewerRules.ConflictVisible(a.Meta,from) ||
            from.CurrentLevels!=null || !string.IsNullOrEmpty(from.ActiveAgreements) || from.IsAtWar!=false || to.IsAtWar!=false ||
            to.DiplomaticState!="Peace" || to.Conflict?.EffectiveState!="Peace" || to.TurnWhenStateBegun!=b.Meta.Turn ||
            from.AvailableActions?.Where(x=>x?.Action=="IntroduceYourself").Take(2).ToArray() is not
                [{IsAvailable:true,CanAfford:true,FailureFlags:"None",DestinationState:"Peace"}] ||
            to.AvailableActions?.Where(x=>x?.Action=="IntroduceYourself").Take(2).ToArray() is not
                [{IsAvailable:false,FailureFlags:"WrongDiplomaticAction",DestinationState:"Peace"}] ||
            PendingAgreementLevel.ActiveReferences(b,to).Length==0)return "";
        var terms=to.CurrentLevels;
        return $" Full contact with E{peer} confirmed. Active agreements [{terms.Military}, {terms.Economical}, "+
            $"{terms.Cultural}, {terms.Information}]. Read view_panel(tab=\"diplomacy\",targetId=\"{peer}\") for their lookup names.";
    }
}
