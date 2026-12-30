using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// An adjacent CounterAgreement and move_attack can be the last two results of
// one wake. Never infer a signature, reply or payment from the counter price.
internal sealed record OwnWakeCounter(Guid Receipt,string Call,long CallSequence,int Seat,int Peer,ulong Empire,
    string Game,string Load,int Count,int Turn,int Frame,long Observation,DateTimeOffset Time,
    int Width,int Height,bool Wrap,int Since,decimal Quote,decimal Cash)
{
    internal const string Header="[Earlier own counter T";

    private static bool Funds(EmpireCompleteHumanView v,decimal cash)=>
        v.Economy is {FixedPointScale:1000,MoneyStockRaw:not null} e && e.MoneyStockExact==cash &&
        BalanceReading.Consistent(e.MoneyStock,cash,e.MoneyStockRaw,1000);

    private static bool Offer(MajorDiplomaticRelationDto r,int initiator,int signer,int turn,string status,decimal price)=>
        r is {DiplomaticState:"Alliance",IsAtWar:false,PendingAgreementProposition:
                {Category:"Cultural",TurnRefused:null} p,Conflict.Agreement:{TurnRefused:null} original} &&
        r.CurrentLevels?.Level("Cultural")=="EnterCity" && OutgoingAgreement.Matches(p,original) &&
        p.Status==status && p.SignerEmpireIndex==signer && p.InitiatorEmpireIndex==initiator &&
        p.TurnProposed==turn && p.BribeExact==price && BalanceReading.Consistent(p.Bribe,price);

    internal static OwnWakeCounter? Capture(string? receipt,string? call,long sequence,int seat,int turn,
        EmpireCompleteHumanView? input,ToolProcessOutcome result)
    {
        if(sequence<=0 || string.IsNullOrWhiteSpace(call) || !Guid.TryParseExact(receipt,"N",out var key) ||
           key==Guid.Empty || seat<0 || turn<1 || turn==int.MaxValue ||
           input?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,WorldSeed:null,EmpireGuid:>0,SandboxFrame:>=0,
               WorldWidth:>0,WorldHeight:>0,SeatObservationSequence:>0} m ||
           m.EmpireIndex!=seat || m.Turn!=turn || m.CapturedAtUtc==default ||
           (long)m.WorldWidth*m.WorldHeight>int.MaxValue || string.IsNullOrWhiteSpace(m.GameId) ||
           string.IsNullOrWhiteSpace(m.LoadId) || input.UnavailableSections?.Count!=0 ||
           result is not {Succeeded:true,ReadAlert:null,TurnAlert:null,AuditedActions:[{Cmd:{} cmd,Res:{} t}],
               UpdatedView:{Meta:{IsAlive:true,WorldSeed:null,SeatObservationSequence:long obs} n} end} ||
           !string.IsNullOrEmpty(result.ErrorCode) || end.UnavailableSections?.Count!=0 ||
           !PlayerViewBoundary.SameFrameScope(input,end) || m.EmpireGuid!=n.EmpireGuid ||
           m.NumberOfMajorEmpires!=n.NumberOfMajorEmpires || m.BridgeVersion!=n.BridgeVersion ||
           n.SandboxFrame<=m.SandboxFrame || obs<=m.SeatObservationSequence || n.CapturedAtUtc<=m.CapturedAtUtc ||
           cmd.ActionType!="diplomatic_action" || t.ActionType!=cmd.ActionType || cmd.ActionId!=call || t.ActionId!=call ||
           !t.Succeeded || t.IsTimeout || OrderAudit.Kind(t)!=OrderAudit.Applied ||
           t.OrderType!="OrderDiplomaticAction" || t.PostOrderResponseValue!=1 || t.PostOrderResponse!="Valid" ||
           t.OrderResponse!="Valid" || !string.IsNullOrEmpty(t.FailureCode) || t.EngineFailureFlags is {Count:>0} ||
           cmd.Parameters is not {Count:3} p || p.GetValueOrDefault("action")!="CounterAgreement" ||
           !int.TryParse(p.GetValueOrDefault("otherEmpireIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int peer) ||
           peer<0 || peer==seat || Math.Max(seat,peer)>=m.NumberOfMajorEmpires ||
           p["otherEmpireIndex"]!=peer.ToString(CultureInfo.InvariantCulture) ||
           p.GetValueOrDefault("review") is not {Length:64} reviewed ||
           SignedLevelReceipt.Read(input,peer) is not {} a || SignedLevelReceipt.Read(end,peer) is not {} b ||
           a.AvailableActions?.Where(x=>x?.Action=="CounterAgreement").Take(2).ToArray() is not
               [{IsAvailable:true,CanAfford:true,FailureFlags:"None",MoneyCostExact:null,InfluenceCostExact:0}] ||
           a.TurnWhenStateBegun is not int since || since<0 || since>turn || b.TurnWhenStateBegun!=since ||
           a.PendingAgreementProposition?.BribeExact is not decimal price || price<=0 || price>int.MaxValue ||
           price*1000>=int.MaxValue || decimal.Round(price,3)!=price ||
           !Offer(a,peer,seat,turn,"Proposed",price) || !Offer(b,peer,peer,turn,"Countered",price) ||
           BilateralOrderRules.Reply(seat,a,"CounterAgreement")!=reviewed ||
           input.Economy?.MoneyStockExact is not decimal cash || !Funds(input,cash) || !Funds(end,cash) ||
           t.VerificationMessage!=FormattableString.Invariant($"Confirmed CounterAgreement with E{peer}. State Alliance -> Alliance. Cultural offer Countered. Awaiting E{peer}. Counter price {price:G29}. Current agreement remains EnterCity.") ||
           result.Feedback!="SUCCESS: "+t.VerificationMessage)return null;
        return new(key,call,sequence,seat,peer,m.EmpireGuid,m.GameId,m.LoadId,m.NumberOfMajorEmpires,turn,
            n.SandboxFrame,obs,n.CapturedAtUtc,m.WorldWidth,m.WorldHeight,m.WorldWrap,since,price,cash);
    }

    // The second call must start on the exact published result of the first.
    // Keep only the historical counter price and public partner in the move cache.
    internal CounterAtMove? Pair(OwnWakeMove move,string? call,EmpireCompleteHumanView? start)
    {
        if(string.IsNullOrWhiteSpace(call) || call==Call || move.Receipt==Receipt || move.Sequence!=CallSequence ||
           move.Start!=Frame || move.Game!=Game || move.Load!=Load || move.Version!="0.6.20" ||
           move.Seat!=Seat || move.Turn!=Turn || move.Empire!=Empire || move.Majors!=Count ||
           move.Width!=Width || move.Height!=Height || move.Wrap!=Wrap ||
           move.End<=Frame || move.Observation<=Observation || move.Captured<=Time ||
           start?.Meta is not {IsAlive:true,WorldSeed:null,SeatObservationSequence:long o} m || o!=Observation ||
           m.GameId!=Game || m.LoadId!=Load || m.EmpireIndex!=Seat || m.EmpireGuid!=Empire || m.Turn!=Turn ||
           m.WorldWidth!=Width || m.WorldHeight!=Height || m.WorldWrap!=Wrap || m.NumberOfMajorEmpires!=Count ||
           m.BridgeVersion!="0.6.20" || start.UnavailableSections?.Count!=0 ||
           m.SandboxFrame!=Frame || m.CapturedAtUtc!=Time || !Funds(start,Cash) ||
           SignedLevelReceipt.Read(start,Peer) is not {} r || r.TurnWhenStateBegun!=Since ||
           !Offer(r,Peer,Peer,Turn,"Countered",Quote))return null;
        return new(Peer,Quote);
    }
}

internal sealed record CounterAtMove(int Peer,decimal Quote)
{
    internal string Line(OwnWakeMove m)=>FormattableString.Invariant(
        $"{OwnWakeCounter.Header}{m.Turn} E{m.Seat} F{m.Start}] You countered E{Peer}'s Cultural offer. Quote {Quote:G29}. EnterCity remained active then. Historical only. No signature or payment confirmed.");
}
