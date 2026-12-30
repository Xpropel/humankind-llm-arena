using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A monetary claim is an outgoing term in the player's embassy, not
    // treasury income. The slot can be reused and is local to its owner.
    internal static bool ClaimOrderScope(int viewer,int other,GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,bool creating)
    {
        string order=creating?"OrderExecuteGrievanceAction":"OrderDiplomaticAction";
        var p=cmd.Parameters;
        if(!BoundNativeChange(cmd,ticket,order,before,after) || !ConsistentNativeResult(ticket) ||
            !IdentifiedObservation(before) || before.Meta.EmpireIndex!=viewer || viewer<0 || other<0 || viewer==other ||
            before.Meta.SeatObservationSequence is not >0 || after.Meta.SeatObservationSequence is not >0 ||
            before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence || before.Meta.Turn<=0 ||
            cmd.ActionType!=(creating?"grievance_action":"diplomatic_action") ||
            p is not {Count:3} || p.GetValueOrDefault("action")!=(creating?"CreateDemand":"WithdrawDemands") ||
            p.GetValueOrDefault("otherEmpireIndex")!=other.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
            (creating?!p.ContainsKey("grievanceIndex"):p.GetValueOrDefault("review")?.Length!=64))return false;
        foreach(var v in new[]{before,after}){
            if(v.Diplomacy is not {MajorRelations:{} links,Demands:{} demands} d ||
                d.GrievanceViewerEmpireIndex!=viewer || links.Any(x=>x==null) ||
                !DiplomaticViewerRules.CanReadGrievancePartner(v,other) ||
                links.Where(x=>x.OtherEmpireIndex==other).Take(2).ToArray() is not [var peer] ||
                !DiplomaticViewerRules.ConflictVisible(v.Meta,peer) || peer.Conflict?.DemandSourcesRead!=true ||
                demands.Any(x=>x==null) || demands.Where(x=>x.InitiatorEmpireIndex==viewer)
                    .GroupBy(x=>x.Index).Any(g=>g.Key<0 || g.Count()!=1) ||
                creating && (d.Grievances==null || d.Grievances.Any(x=>x==null)))return false;
        }
        return true;
    }

    internal static bool ClaimSelected(GrievanceDto prior,GrievanceDto current,MajorDiplomaticRelationDto peer)
    {
        if(prior.Renounced!=false || prior.OverridedByDemand!=false || prior.LinkedDemandIndex!=-1 ||
            current.Renounced!=false || current.OverridedByDemand!=false || current.LinkedDemandIndex<0 ||
            prior.MaxDuration!=current.MaxDuration || prior.TurnCreated<0 || prior.OffenderEmpireIndex!=peer.OtherEmpireIndex ||
            prior.Index!=current.Index || string.IsNullOrWhiteSpace(prior.GrievanceType) ||
            peer.GrievanceOpportunities is not {} choices || choices.Any(x=>x==null) ||
            choices.Where(x=>x.Action=="CreateDemand" && x.GrievanceIndex==prior.Index).Take(2).ToArray() is not [var action] ||
            !action.IsAvailable || action.TurnObserved!=prior.TurnCreated || action.GrievanceType!=prior.GrievanceType ||
            action.FailureFlags is not ("" or "None"))return false;
        return true;
    }

    // The outgoing slot may still exist after the original demand ceases
    // to be enforceable. Its conversion value is not a treasury payment.
    internal static string RemovedTerritoryTerm(EmpireCompleteHumanView before,EmpireCompleteHumanView after,DemandDto? d)
    {
        if(d is not {Index:>=0,InitiatorEmpireIndex:>=0,TargetEmpireIndex:>=0,TurnCreated:>=0,Status:"Invalid",
            TargetGainType:"Territory",TargetTerritoryIndex:>=0,GrievanceCount:1,IncomingReference:null,
            MoneyValue:null,MoneyValueExact:null,ConversionGainExact:>=0,ConversionGain:float preview} ||
            !float.IsFinite(preview) || preview!=(float)d.ConversionGainExact.Value || !string.IsNullOrEmpty(d.TargetGainParamName) ||
            d.GrievanceType is not {Length:>0 and <=100} key || key.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_') ||
            d.InitiatorEmpireIndex!=before.Meta.EmpireIndex || d.TargetEmpireIndex==d.InitiatorEmpireIndex ||
            before.Meta.EmpireIndex!=after.Meta.EmpireIndex || before.Meta.Turn<=0 || before.Meta.Turn!=after.Meta.Turn ||
            d.TurnCreated>before.Meta.Turn || !before.Meta.IsAlive || !after.Meta.IsAlive ||
            before.Meta.WorldSeed.HasValue || after.Meta.WorldSeed.HasValue ||
            before.Meta.CapturedAtUtc==default || before.Meta.CapturedAtUtc>=after.Meta.CapturedAtUtc ||
            before.Diplomacy.Demands is not [var selected] || !ReferenceEquals(selected,d) ||
            after.Diplomacy.Demands is not {Count:0} || after.Diplomacy.Grievances is not {Count:0} ||
            before.Diplomacy.Grievances is not [{Index:>=0,TurnCreated:>=0,MaxDuration:>0,Status:"Active",
                Renounced:false,OverridedByDemand:false,IsCurrentlyValid:false,TargetGainType:"Territory",
                MoneyValue:null,MoneyValueExact:null} g] || !string.IsNullOrEmpty(g.TargetGainParamName) ||
            g.LinkedDemandIndex!=d.Index || g.TurnCreated>d.TurnCreated || g.GrievanceType!=d.GrievanceType ||
            g.OffenderEmpireIndex!=d.TargetEmpireIndex || g.AggrievedEmpireIndex!=d.InitiatorEmpireIndex ||
            g.TargetTerritoryIndex!=d.TargetTerritoryIndex)return "";
        return FormattableString.Invariant($" Withdrew the claim to territory {d.TargetTerritoryIndex} (grievance #{g.Index}, T{g.TurnCreated}). This does not establish a land transfer.");
    }

    internal static string OutboundMoneyFact(DemandDto? row,bool withdrawn)
    {
        if(row is not {Index:>=0,Status:"Valid",TargetGainType:"Money",TargetTerritoryIndex:-1,
            GrievanceCount:>0,IncomingReference:null,MoneyValueExact:decimal unit,MoneyValue:float display} ||
            !string.IsNullOrEmpty(row.TargetGainParamName) || row.ConversionGain!=null || row.ConversionGainExact!=null ||
            !float.IsFinite(display) || display!=(float)unit || DemandBundle.Amount(row) is not decimal amount)return "";
        string fact=FormattableString.Invariant($" Demand#{row.Index} Money requested={amount:G29} ({row.GrievanceCount} x {unit:G29}).");
        return fact+(withdrawn?" Withdrawn. No payment is implied.":" A request does not confirm payment.");
    }

    // Restrict the added detail to the exact live grievance/term pair. A
    // request to participate in a war need not name the third party.
    internal static string FiledRequestDetail(GrievanceDto? grievance,DemandDto? demand,EmpireCompleteHumanView a,EmpireCompleteHumanView b)
    {
        if(grievance is not {Status:"Active",IsCurrentlyValid:true,OverridedByDemand:false,Renounced:false,Index:>=0,
                LinkedDemandIndex:>=0,TargetEntityGuid:null,MoneyValueExact:null,MoneyValue:null,TargetGainParamName:""} g ||
            demand is not {Index:>=0,InitiatorEmpireIndex:>=0,TargetEmpireIndex:>=0,Status:"Valid",GrievanceCount:1,IncomingReference:null,
                MoneyValueExact:null,MoneyValue:null,ConversionGain:null,ConversionGainExact:null,TargetGainParamName:""} d ||
            a.Meta.CapturedAtUtc==default || b.Meta.CapturedAtUtc<=a.Meta.CapturedAtUtc ||
            a.Meta.SandboxFrame>=b.Meta.SandboxFrame || a.Meta.BridgeVersion!="0.6.20" || b.Meta.BridgeVersion!=a.Meta.BridgeVersion ||
            !a.Meta.IsAlive || !b.Meta.IsAlive || a.Meta.WorldSeed.HasValue || b.Meta.WorldSeed.HasValue ||
            !PlayerViewBoundary.SameFrameScope(a,b) || a.Meta.SeatObservationSequence is not >0 ||
            b.Meta.SeatObservationSequence is not >0 || a.Meta.SeatObservationSequence>=b.Meta.SeatObservationSequence ||
            a.UnavailableSections is not {Count:0} || b.UnavailableSections is not {Count:0} ||
            d.InitiatorEmpireIndex==d.TargetEmpireIndex || b.Meta.EmpireIndex!=d.InitiatorEmpireIndex ||
            g.AggrievedEmpireIndex!=d.InitiatorEmpireIndex || g.OffenderEmpireIndex!=d.TargetEmpireIndex ||
            g.TurnCreated<0 || g.TurnCreated>d.TurnCreated || d.TurnCreated!=b.Meta.Turn || g.LinkedDemandIndex!=d.Index ||
            g.TargetTerritoryIndex!=d.TargetTerritoryIndex || g.TargetGainType!=d.TargetGainType ||
            g.GrievanceType!=d.GrievanceType || a.Diplomacy?.Demands==null || b.Diplomacy?.Demands==null ||
            a.Diplomacy.GrievanceViewerEmpireIndex!=a.Meta.EmpireIndex || b.Diplomacy.GrievanceViewerEmpireIndex!=b.Meta.EmpireIndex ||
            a.Diplomacy.Demands.Any(x=>x==null || x.InitiatorEmpireIndex==d.InitiatorEmpireIndex && x.Index==d.Index) ||
            b.Diplomacy.Demands.Where(x=>x?.InitiatorEmpireIndex==d.InitiatorEmpireIndex && x.Index==d.Index).Take(2).ToArray()
                is not [var slot] || !ReferenceEquals(slot,d) ||
            b.Diplomacy.Grievances?.Where(x=>x?.AggrievedEmpireIndex==d.InitiatorEmpireIndex &&
                (x.Index==g.Index || x.LinkedDemandIndex==d.Index)).Take(2).ToArray() is not [var selected] || !ReferenceEquals(selected,g))
            return "";
        return (d.GrievanceType,d.TargetGainType,d.TargetTerritoryIndex) switch{
            ("UnderMyInfluence","Territory",>=0)=>FormattableString.Invariant($" Requested territory {d.TargetTerritoryIndex}. No transfer or acceptance is confirmed."),
            ("RefusedMyAgreement","DiplomaticAction",-1) when FiledRefusalVisible(a,b,g,d)=>
                " Your embassy lists this DiplomaticAction demand as Valid. Acceptance and any agreement change remain unconfirmed.",
            ("NotJoiningWar","DiplomaticAction",-1)=>" Requested diplomatic action for NotJoiningWar. Acceptance and participation remain unconfirmed.",
            _=>""
        };
    }

    private static bool FiledRefusalVisible(EmpireCompleteHumanView a,EmpireCompleteHumanView b,GrievanceDto g,DemandDto d)
    {
        // One claimant, one new outgoing term. The Valid flag belongs to this seat's published view.
        if(string.IsNullOrWhiteSpace(a.Meta.GameId) || string.IsNullOrWhiteSpace(a.Meta.LoadId) ||
            a.Diplomacy.Demands is not {Count:0} || b.Diplomacy.Demands is not [var only] || !ReferenceEquals(d,only) ||
            a.Diplomacy.Grievances is not [{Status:"Active",IsCurrentlyValid:true,TargetEntityGuid:null,
                TargetGainParamName:"",MoneyValue:null,MoneyValueExact:null,MaxDuration:>0} prior] ||
            b.Diplomacy.Grievances is not [var selected] || !ReferenceEquals(g,selected) ||
            prior.AggrievedEmpireIndex!=g.AggrievedEmpireIndex || prior.OffenderEmpireIndex!=g.OffenderEmpireIndex ||
            prior.GrievanceType!=g.GrievanceType || prior.TurnCreated!=g.TurnCreated || prior.TargetTerritoryIndex!=-1 ||
            prior.TargetGainType!="DiplomaticAction" || b.Meta.Turn<1 ||
            (long)b.Meta.Turn-prior.TurnCreated>=prior.MaxDuration.Value)return false;
        int peer=d.TargetEmpireIndex;
        MajorDiplomaticRelationDto? Single(EmpireCompleteHumanView v)=>
            v.Diplomacy.MajorRelations?.Where(x=>x?.OtherEmpireIndex==peer).Take(2).ToArray() is
            [{OtherIsAlive:true,IsFullyKnown:true,IsAtWar:false,DiplomaticState:"Peace",Conflict:{DemandSourcesRead:true}} live] &&
            live.Conflict.ViewerEmpireIndex==d.InitiatorEmpireIndex && live.Conflict.PartnerEmpireIndex==peer?live:null;
        return Single(a) is {} old && Single(b) is {GrievanceOpportunities.Count:0} now &&
            old.TurnWhenStateBegun is >=0 && old.TurnWhenStateBegun==now.TurnWhenStateBegun &&
            old.TurnWhenStateBegun<=b.Meta.Turn && ClaimSelected(prior,g,old);
    }

    internal static string ClaimChange(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        MajorDiplomaticRelationDto oldPeer,MajorDiplomaticRelationDto newPeer)
    {
        string result="";
        if(oldPeer.Conflict?.CrisisStatus is {Length:>0} a && newPeer.Conflict?.CrisisStatus is {Length:>0} b)
            result+=$" Native crisis {a} → {b}.";
        if(oldPeer.ExternalTrade?.TradeFailureFlags is {Length:>0} first &&
            newPeer.ExternalTrade?.TradeFailureFlags is {Length:>0} last)
            result+=$" Trade flags {first} → {last}.";
        if(before.Economy?.MoneyStockExact is decimal initial && after.Economy?.MoneyStockExact is decimal final)
            result+=FormattableString.Invariant($" Observed treasury {initial:G29} → {final:G29}.");
        return result;
    }
}