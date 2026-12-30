using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // This embassy does not disclose the third party on a DiplomaticAction demand.
    // Keep the submitted row, the answer, and any changes in other relations separate.
    internal static string EnemyActionNotice(int viewer,int peer,GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,bool accept)
    {
        var a=before.Meta;var b=after.Meta;
        string action=accept?"AcceptDemands":"CreateDemand";
        if(!BoundNativeChange(cmd,ticket,accept?"OrderDiplomaticAction":"OrderExecuteGrievanceAction",before,after) ||
            !ConsistentNativeResult(ticket) || !IdentifiedObservation(before) || !IdentifiedObservation(after) ||
            cmd.ActionType!=(accept?"diplomatic_action":"grievance_action") || cmd.Parameters is not {Count:3} p ||
            p.GetValueOrDefault("action")!=action || p.GetValueOrDefault("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) ||
            a.WorldWidth<1 || a.WorldHeight<1 || a.IsReady!=false || b.IsReady!=false ||
            a.BridgeVersion!="0.6.20" || a.WorldSeed.HasValue || b.WorldSeed.HasValue || !a.IsAlive || !b.IsAlive ||
            a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid || a.EmpireIndex!=viewer || b.EmpireIndex!=viewer ||
            a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires || viewer<0 || viewer>=a.NumberOfMajorEmpires ||
            peer<0 || peer>=a.NumberOfMajorEmpires || peer==viewer || a.Turn<=0 || a.Turn!=b.Turn ||
            a.CapturedAtUtc==default || a.CapturedAtUtc>=b.CapturedAtUtc || a.SeatObservationSequence is not >0 ||
            b.SeatObservationSequence is not >0 || b.SeatObservationSequence<=a.SeatObservationSequence ||
            (accept?after:before).Diplomacy?.Demands is not {Count:0} ||
            (accept?before:after).Diplomacy?.Demands is not [{Index:>=0,GrievanceType:"AlliedWithMyEnemy",
                TargetGainType:"DiplomaticAction",Status:"Valid",GrievanceCount:1,TargetGainParamName:"",
                TargetTerritoryIndex:-1,MoneyValue:null,MoneyValueExact:null,ConversionGain:null,ConversionGainExact:null,
                WarScoreCost:null,WarScoreCostExact:null} term] || term.InitiatorEmpireIndex!=(accept?peer:viewer) ||
            term.TargetEmpireIndex!=(accept?viewer:peer) || term.TurnCreated<0 || term.TurnCreated>a.Turn ||
            !DemandIdentity.Valid(a,term))return "";
        MajorDiplomaticRelationDto? Visible(EmpireCompleteHumanView v,bool hasDemand)=>
            v.Diplomacy?.GrievanceViewerEmpireIndex==viewer &&
            v.Diplomacy.MajorRelations?.Where(x=>x?.OtherEmpireIndex==peer).Take(2).ToArray() is
              [{OtherIsAlive:true,IsFullyKnown:true,IsAtWar:false,DiplomaticState:"Peace",TurnWhenStateBegun:>=0,
                Conflict:{DemandSourcesRead:true,HasStalled:false,MustAnswerEnforcedDemand:false,LastRefuserEmpireIndex:null}} rel] &&
            rel.Conflict.CrisisStatus==(hasDemand?"OnGoing":"None") &&
            rel.Conflict.ViewerEmpireIndex==viewer && rel.Conflict.PartnerEmpireIndex==peer?rel:null;
        if(Visible(before,accept) is not {} prior || Visible(after,!accept) is not {} current ||
            prior.TurnWhenStateBegun!=current.TurnWhenStateBegun || prior.TurnWhenStateBegun>term.TurnCreated)return "";
        if(!accept)
        {
            if(term.TurnCreated!=a.Turn || term.IncomingReference!=null ||
               !ClaimOrderScope(viewer,peer,cmd,ticket,before,after,true) ||
               !int.TryParse(p.GetValueOrDefault("grievanceIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int id) ||
               before.Diplomacy.Grievances?.Where(x=>x?.Index==id).Take(2).ToArray() is not [var start] ||
               after.Diplomacy.Grievances?.Where(x=>x?.Index==id || x?.AggrievedEmpireIndex==viewer &&
                   x.LinkedDemandIndex==term.Index).Take(2).ToArray() is not [var linked] ||
               !ClaimSelected(start,linked,prior) || start.TurnCreated!=linked.TurnCreated ||
               start.MaxDuration is not >0 || (long)a.Turn-start.TurnCreated>=start.MaxDuration ||
               linked.LinkedDemandIndex!=term.Index || new[]{start,linked}.Any(x=>
                  x.AggrievedEmpireIndex!=viewer || x.OffenderEmpireIndex!=peer || x.Status!="Active" ||
                  x.TurnCreated<0 || x.TurnCreated>a.Turn || x.TargetEntityGuid!=null || x.IsCurrentlyValid!=true ||
                  x.GrievanceType!=term.GrievanceType || x.TargetGainType!=term.TargetGainType ||
                  x.TargetTerritoryIndex!=-1 || x.TargetGainParamName!="" || x.MoneyValue!=null || x.MoneyValueExact!=null))return "";
            return " Your embassy lists this DiplomaticAction request as Valid. Acceptance and any alliance change remain unconfirmed.";
        }
        if(term.IncomingReference is not {Length:64} || p.GetValueOrDefault("review") is not {Length:64} review ||
            review!=DemandBundle.Review(a,before.Diplomacy.Demands,peer,action) ||
            prior.AvailableActions?.Where(x=>x?.Action==action).Take(2).ToArray() is not
                [{IsAvailable:true,CanAfford:true,FailureFlags:"None",DestinationState:"Peace",MyWarSupportGainExact:decimal preview} offered] ||
            current.AvailableActions?.Where(x=>x?.Action==action).Take(2).ToArray() is not
                [{IsAvailable:false,FailureFlags:"OtherHasNoDemand",MyWarSupportGainExact:0,MyWarSupportGain:0}] ||
            preview is <=0 or >100 || offered.MyWarSupportGain!=(float)preview ||
            prior.MyWarSupport is not (>=0 and <=100) || current.MyWarSupport!=prior.MyWarSupport ||
            before.Economy?.MoneyStockExact is not decimal opening || after.Economy?.MoneyStockExact!=opening ||
            before.Economy.FixedPointScale!=1000 || after.Economy.FixedPointScale!=1000 ||
            before.Economy.MoneyStockRaw is not {} raw || after.Economy.MoneyStockRaw!=raw ||
            raw/1000m!=opening || before.Economy.MoneyStock!=(float)opening || after.Economy.MoneyStock!=(float)opening)return "";
        return " The reviewed DiplomaticAction demand is no longer listed by your embassy. No alliance change is confirmed."+
            FormattableString.Invariant($" Observed treasury {opening:G29} → {opening:G29}. The +{preview:G29} war support preview did not appear as an immediate increase.");
    }
}
