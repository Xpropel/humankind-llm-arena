using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Invalid describes the requested gain. An acceptance can still settle
    // in Money. A button, a removed row or an isolated cash change is insufficient.
    private static (OrderOutcomeKind Outcome,string Feedback) VerifyConversionAcceptance(
        int seat,int peer,GameActionCommandDto command,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        MajorDiplomaticRelationDto old,MajorDiplomaticRelationDto now)
    {
        static string N(decimal d)=>d.ToString("G29",CultureInfo.InvariantCulture);
        (OrderOutcomeKind,string) Unknown(string reason)=>(
            OrderOutcomeKind.PendingOrUnverified,
            $"PENDING [Unverified]: AcceptDemands with Empire #{peer}. {reason} "+
            "Invalid terms can convert to Money. Recheck treasury and diplomacy before any further order.");

        var a=before.Meta;var b=after.Meta;
        if(!BoundNativeChange(command,ticket,"OrderDiplomaticAction",before,after) ||
           !ConsistentNativeResult(ticket) || !IdentifiedObservation(before) || !IdentifiedObservation(after) ||
           command.ActionType!="diplomatic_action" || command.Parameters is not {Count:3} args ||
           args.GetValueOrDefault("action")!="AcceptDemands" ||
           args.GetValueOrDefault("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) ||
           !DemandIdentity.ActiveList(a) || a.BridgeVersion!=b.BridgeVersion ||
           a.EmpireIndex!=seat || b.EmpireIndex!=seat || a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid ||
           a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires || a.WorldSeed.HasValue || b.WorldSeed.HasValue ||
           !a.IsAlive || !b.IsAlive || seat<0 || peer<0 || seat==peer || seat>=a.NumberOfMajorEmpires ||
           peer>=a.NumberOfMajorEmpires || a.Turn<1 || a.Turn!=b.Turn || a.CapturedAtUtc==default ||
           b.CapturedAtUtc<=a.CapturedAtUtc || a.SeatObservationSequence is not >0 ||
           !(b.SeatObservationSequence>a.SeatObservationSequence) ||
           args.GetValueOrDefault("review") is not {Length:64} seal ||
           seal!=DemandBundle.Review(a,before.Diplomacy.Demands,peer,"AcceptDemands") ||
           before.Diplomacy.GrievanceViewerEmpireIndex!=seat || after.Diplomacy.GrievanceViewerEmpireIndex!=seat)
            return Unknown("The ticket or the reviewed terms could not be matched.");

        bool Quiet(MajorDiplomaticRelationDto r)=>r.OtherEmpireIndex==peer &&
            r is {IsFullyKnown:true,OtherIsAlive:true,IsAtWar:false,DiplomaticState:"Peace",TurnWhenStateBegun:>=0,
                Conflict:{DemandSourcesRead:true,MustAnswerEnforcedDemand:false,LastRefuserEmpireIndex:null}} &&
            r.Conflict.ViewerEmpireIndex==seat && r.Conflict.PartnerEmpireIndex==peer;
        if(!Quiet(old) || !Quiet(now) || old.TurnWhenStateBegun!=now.TurnWhenStateBegun ||
           old.Conflict!.CrisisStatus!="OnGoing" || now.Conflict!.CrisisStatus!="None" || now.Conflict.HasStalled!=false ||
           before.Diplomacy.Demands is not {Count:>0} rows || after.Diplomacy.Demands is not {Count:0} ||
           rows.Any(d=>d==null || d.InitiatorEmpireIndex!=peer || d.TargetEmpireIndex!=seat ||
               d.IncomingReference is not {Length:64} || d.TurnCreated<old.TurnWhenStateBegun ||
               d.TurnCreated>a.Turn || d.Status!="Invalid" || d.TargetGainType!="DiplomaticAction" ||
               d.TargetTerritoryIndex!= -1 || d.MoneyValue.HasValue || d.MoneyValueExact.HasValue) ||
           old.AvailableActions?.Where(x=>x?.Action=="AcceptDemands").Take(2).ToArray() is not
              [{IsAvailable:true,FailureFlags:"None",CanAfford:true,DestinationState:"Peace"} offer] ||
           now.AvailableActions?.Where(x=>x?.Action=="AcceptDemands").Take(2).ToArray() is not
              [{IsAvailable:false,FailureFlags:"OtherHasNoDemand"}])
            return Unknown("The crisis or its terms did not show an unambiguous close.");

        if(EnginePanelInspector.AcceptanceEstimate(before,peer) is not {} price || price.Terms!=rows.Count ||
           price.OtherTerms || price.Money!=0 || price.Conversion<=0 ||
           after.Economy is not {MoneyStockExact:decimal end,MoneyStockRaw:not null,MoneyStock:not null,FixedPointScale:>0} funds ||
           funds.FixedPointScale!=before.Economy.FixedPointScale ||
           !BalanceReading.Consistent(funds.MoneyStock,funds.MoneyStockExact,funds.MoneyStockRaw,funds.FixedPointScale))
            return Unknown("The demand list cleared. The conversion quote or the cash reading is incomplete.");

        string amounts=FormattableString.Invariant($"Observed F{a.SandboxFrame} -> F{b.SandboxFrame} | treasury {N(price.Treasury)} -> {N(end)} Money. Conversion quote {N(price.Conversion)} Money.");
        if(price.Projected!=end)
            return Unknown("The demand list cleared. "+amounts+" The net change differs from the quote.");
        string morale=offer.MyWarSupportGainExact is >0 and <=100 &&
            offer.MyWarSupportGain==(float)offer.MyWarSupportGainExact.Value &&
            old.MyWarSupport is >=0 and <=100 && old.MyWarSupport==now.MyWarSupport ?
            $" War support was unchanged in these readings (preview +{N(offer.MyWarSupportGainExact.Value)}).":"";
        string settled=rows.Count==1?"The reviewed Invalid term cleared.":
            FormattableString.Invariant($"All {rows.Count} reviewed Invalid terms cleared.");
        return (OrderOutcomeKind.Applied,
            $"Diplomatic action `AcceptDemands` with Empire #{peer}. {settled} Native crisis OnGoing → None. "+
            amounts+" Net decrease matches the quote. Concurrent changes are included."+morale);
    }
}
