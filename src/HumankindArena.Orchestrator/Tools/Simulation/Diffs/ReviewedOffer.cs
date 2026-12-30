using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Only publish the proposal from this seat. A proposed Bribe and a
    // visible net change are not independent evidence of any payment.
    internal static string? ReviewedOffer(int seat,int peer,GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var m=before.Meta;var n=after.Meta;
        if(!BoundNativeChange(cmd,ticket,"OrderDiplomaticAction",before,after) || !ConsistentNativeResult(ticket) ||
           !IdentifiedObservation(before) || !IdentifiedObservation(after) || cmd.ActionType!="diplomatic_action" ||
           cmd.Parameters is not {} p || p.GetValueOrDefault("action") is not string op ||
           op is not ("IgnoreTreaty" or "IgnoreAgreement" or "ProposeMilitaryAgreement") ||
           p.GetValueOrDefault("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) ||
           m.BridgeVersion!="0.6.20" || !m.IsAlive || !n.IsAlive || m.WorldSeed.HasValue || n.WorldSeed.HasValue ||
           m.EmpireIndex!=seat || m.EmpireGuid==0 || m.EmpireGuid!=n.EmpireGuid || m.NumberOfMajorEmpires!=n.NumberOfMajorEmpires ||
           m.Turn<1 || m.WorldWidth<=0 || m.WorldHeight<=0 || peer<0 || seat<0 || peer==seat ||
           Math.Max(seat,peer)>=m.NumberOfMajorEmpires || m.SeatObservationSequence is not >0 ||
           n.SeatObservationSequence is not >0 || n.SeatObservationSequence<=m.SeatObservationSequence ||
           m.CapturedAtUtc==default || n.CapturedAtUtc<=m.CapturedAtUtc ||
           SignedLevelReceipt.Read(before,peer) is not {} a || SignedLevelReceipt.Read(after,peer) is not {} b ||
           a.DiplomaticState!="Peace" || b.DiplomaticState!="Peace" || a.IsAtWar!=false || b.IsAtWar!=false ||
           a.TurnWhenStateBegun is not >=0 || a.TurnWhenStateBegun>m.Turn || a.TurnWhenStateBegun!=b.TurnWhenStateBegun ||
           a.AvailableActions?.Where(x=>x?.Action==op).Take(2).ToArray() is not
              [{IsAvailable:true,CanAfford:true,FailureFlags:"None",MoneyCost:null,MoneyCostExact:null} button] ||
           b.AvailableActions?.Where(x=>x?.Action==op).Take(2).ToArray() is not [{IsAvailable:false} spent])return null;
        bool proposing=op=="ProposeMilitaryAgreement";
        if(p.Count!=(proposing?2:3) || !proposing && (spent.FailureFlags!="WrongTreatyStatus" ||
           p.GetValueOrDefault("review") is not {Length:64} review || review!=BilateralOrderRules.Reply(seat,a,op)))return null;

        static bool Balances(EmpireCompleteHumanView v)=>v.Economy is {FixedPointScale:1000,MoneyStockRaw:not null,
            MoneyStockExact:not null,InfluenceStockRaw:not null,InfluenceStockExact:not null} e &&
            BalanceReading.Consistent(e.MoneyStock,e.MoneyStockExact,e.MoneyStockRaw,1000) &&
            BalanceReading.Consistent(e.InfluenceStock,e.InfluenceStockExact,e.InfluenceStockRaw,1000);
        if(!Balances(before) || !Balances(after) || before.Economy.MoneyStockExact is not decimal money ||
           after.Economy.MoneyStockExact!=money || before.Economy.InfluenceStockExact is not decimal start ||
           after.Economy.InfluenceStockExact is not decimal end ||
           button.InfluenceCostExact is not decimal cost || !BalanceReading.Consistent(button.InfluenceCost,cost) ||
           (proposing ? cost<=0 || start-end!=cost : cost!=0 || start!=end))return null;

        var x=a.Conflict!;var y=b.Conflict!;
        int from=proposing?seat:peer,signer=proposing?peer:seat;
        string head=$"Confirmed {op} with E{peer}. State Peace -> Peace.";
        string detail;
        var term=op=="IgnoreTreaty"?x.Treaty:proposing?y.Agreement:x.Agreement;
        if(term is not {Status:"Proposed",TurnProposed:>0,TurnRefused:null,BribeExact:decimal amount} ||
           term.InitiatorEmpireIndex!=from || term.SignerEmpireIndex!=signer ||
           term.TurnProposed<a.TurnWhenStateBegun || term.TurnProposed>m.Turn ||
           amount<=0 || amount>=int.MaxValue/1000m || decimal.Truncate(amount*1000)!=amount*1000 ||
           !BalanceReading.Consistent(term.Bribe,amount))return null;
        bool Refused(DiplomaticPropositionDto? z)=>z is {Status:"Refused",TurnRefused:null} &&
            z.Category==term.Category && z.InitiatorEmpireIndex==peer && z.SignerEmpireIndex==seat &&
            z.TurnProposed==term.TurnProposed && z.Bribe==term.Bribe && z.BribeExact==amount;

        if(op=="IgnoreTreaty"){
            if(term.Category!="Alliance" || !Refused(y.Treaty) || b.PendingTreatyPropositions is not {Count:0} ||
               a.PendingTreatyPropositions is not [{TreatyType:"Alliance",PropositionStatus:"Proposed"} old] ||
               old.InitiatorEmpireIndex!=peer || old.SignerEmpireIndex!=seat || old.TurnProposed!=term.TurnProposed ||
               old.Bribe!=term.Bribe || old.BribeExact!=amount)return null;
            detail=$" Your embassy shows the T{term.TurnProposed} Alliance treaty as Refused. Peace continues.";
        }else if(!proposing){
            if(term.Category!="Military" || !Refused(y.Agreement) || b.PendingAgreementProposition!=null ||
               PendingAgreementLevel.Read(before,a) is not {Category:"Military",Status:"Proposed"} preview ||
               preview.OfferId!=p["review"] || b.CurrentLevels?.Level("Military")!=preview.Current ||
               b.NextLevels?.Level("Military")!=preview.Offered || a.CurrentLevels==null || b.CurrentLevels==null ||
               new[]{"Military","Economical","Cultural","Information"}.Any(k=>a.CurrentLevels.Level(k)!=b.CurrentLevels.Level(k)))return null;
            detail=$" Your embassy shows the T{term.TurnProposed} Military proposal for {preview.Offered} as Refused. The active level remains {preview.Current}.";
        }else{
            if(term.Category!="Military" || term.TurnProposed!=m.Turn ||
               PendingAgreementLevel.SentTerms(before,after,peer,op) is not {Length:>0} terms)return null;
            detail=" Your proposal is awaiting their reply."+terms+
                FormattableString.Invariant($" Influence quote {cost:G29}. Observed Influence {start:G29} → {end:G29} (net -{cost:G29}, including concurrent changes).");
        }
        return head+detail+FormattableString.Invariant($" Offer Bribe field {amount:G29}. Observed Money {money:G29} → {money:G29}. No net Money debit observed.");
    }
}
