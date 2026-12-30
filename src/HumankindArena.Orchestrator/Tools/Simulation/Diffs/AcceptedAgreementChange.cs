using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Describe only changes on this recipient's own visible treaty panel.
    // A refused agreement may not disclose the subject of the original request.
    private static string AcceptedAgreementChange(int seat,int peer,GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        MajorDiplomaticRelationDto old,MajorDiplomaticRelationDto now)
    {
        var a=before.Meta;var b=after.Meta;
        if(!BoundNativeChange(cmd,ticket,"OrderDiplomaticAction",before,after) || !ConsistentNativeResult(ticket) ||
           !IdentifiedObservation(before) || !IdentifiedObservation(after) ||
           cmd.ActionType!="diplomatic_action" || cmd.Parameters is not {Count:3} p ||
           p.GetValueOrDefault("action")!="AcceptDemands" ||
           p.GetValueOrDefault("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) ||
           a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid || a.BridgeVersion!="0.6.20" ||
           a.EmpireIndex!=seat || b.EmpireIndex!=seat || a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires ||
           seat<0 || peer<0 || seat==peer || peer>=a.NumberOfMajorEmpires || seat>=a.NumberOfMajorEmpires ||
           !a.IsAlive || !b.IsAlive || a.WorldSeed.HasValue || b.WorldSeed.HasValue || a.Turn<=0 || b.Turn!=a.Turn ||
           a.CapturedAtUtc==default || a.CapturedAtUtc>=b.CapturedAtUtc || a.SeatObservationSequence is not >0 ||
           b.SeatObservationSequence is not >0 || b.SeatObservationSequence<=a.SeatObservationSequence ||
           before.Diplomacy.GrievanceViewerEmpireIndex!=seat || after.Diplomacy.GrievanceViewerEmpireIndex!=seat ||
           before.Diplomacy.Demands is not [{InitiatorEmpireIndex:var from,TargetEmpireIndex:var to,Index:>=0,
               GrievanceType:"RefusedMyAgreement",GrievanceCount:1,Status:"Valid",TargetGainType:"DiplomaticAction",
               TargetTerritoryIndex:-1,TargetGainParamName:"",MoneyValue:null,MoneyValueExact:null,
               ConversionGain:null,ConversionGainExact:null,WarScoreCost:null,WarScoreCostExact:null,
               IncomingReference:{Length:64} reference} claim] || !reference.All(char.IsAsciiHexDigit) ||
           after.Diplomacy.Demands is not {Count:0} || from!=peer || to!=seat || claim.TurnCreated<0 ||
           claim.TurnCreated>a.Turn || p.GetValueOrDefault("review") is not {Length:64} review ||
           review!=DemandBundle.Review(a,before.Diplomacy.Demands,peer,"AcceptDemands"))return "";

        bool Quiet(MajorDiplomaticRelationDto r)=>r is {
            IsFullyKnown:true,OtherIsAlive:true,IsAtWar:false,DiplomaticState:"Peace",TurnWhenStateBegun:>=0,
            PendingTreatyPropositions:{Count:0},PendingAgreementProposition:null,CurrentLevels:not null,
            TheirWarSupportKnown:true,MyWarSupport:>=0 and <=100,TheirWarSupport:>=0 and <=100,
            Conflict:{DemandSourcesRead:true,HasStalled:false,MustAnswerEnforcedDemand:false,
                LastRefuserEmpireIndex:null,Treaty:null},AvailableActions:not null} &&
            r.OtherEmpireIndex==peer && r.Conflict.ViewerEmpireIndex==seat && r.Conflict.PartnerEmpireIndex==peer;
        if(!Quiet(old) || !Quiet(now) || old.TurnWhenStateBegun!=now.TurnWhenStateBegun ||
           old.TurnWhenStateBegun>claim.TurnCreated || old.Conflict?.CrisisStatus!="OnGoing" ||
           now.Conflict?.CrisisStatus!="None" || old.ExternalTrade?.TradeFailureFlags!="OnGoingCrisis" ||
           now.ExternalTrade?.TradeFailureFlags!="None" || old.MyWarSupport!=now.MyWarSupport ||
           old.TheirWarSupport!=now.TheirWarSupport ||
           old.AvailableActions.Where(x=>x?.Action=="AcceptDemands").Take(2).ToArray() is not
             [{IsAvailable:true,CanAfford:true,FailureFlags:"None",DestinationState:"Peace",MyWarSupportGainExact:decimal offer} option] ||
           now.AvailableActions.Where(x=>x?.Action=="AcceptDemands").Take(2).ToArray() is not
             [{IsAvailable:false,FailureFlags:"OtherHasNoDemand"}] ||
           offer is <=0 or >100 || option.MyWarSupportGain!=(float)offer)return "";

        static bool Visible(string? value)=>value is {Length:>0 and <=64} && value is not ("Unknown" or "None")
            && value.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_');
        string? change=null;
        foreach(string category in new[]{"Military","Economical","Cultural","Information"}){
            var fromLevel=old.CurrentLevels.Level(category);var toLevel=now.CurrentLevels.Level(category);
            if(!Visible(fromLevel) || !Visible(toLevel))return "";
            if(fromLevel==toLevel)continue;
            if(change!=null)return "";
            change=$"{category} {fromLevel} -> {toLevel}";
        }
        if(change==null)return "";
        return FormattableString.Invariant($" Observed F{a.SandboxFrame} -> F{b.SandboxFrame} | {change}. Peace continues. The other three agreement levels did not change. Your war support preview was +{offer:G29}. No increase was visible in this interval.");
    }
}
