using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// A tactical response can complete the last same-turn obligation. Preserve
// a bounded record of the observed transition for that player's next input.
internal sealed record SignedLevelReceipt(string Id,string Game,string Load,string Version,int Seat,int Peer,
    int Turn,int Frame,long Sequence,string Category,string From,string To)
{
    internal DateTimeOffset RecordedAt {get;init;}

    private bool Alliance {get;init;}

    internal string HistoricalLine=>Alliance?
        $"[Earlier agreement result T{Turn} E{Seat} F{Frame}] SignTreaty with E{Peer} confirmed. "+
        "State Peace -> Alliance. Historical only. Check the current relationship before acting.":
        $"[Earlier agreement result T{Turn} E{Seat} F{Frame}] SignAgreement with E{Peer} confirmed. "+
        $"{Category} level {From} -> {To}. Historical only. Check the current agreement before acting.";

    internal static PendingAgreementLevel? Confirmed(EmpireCompleteHumanView input,MajorDiplomaticRelationDto old,
        MajorDiplomaticRelationDto now,string? review,int turn)
    {
        if(PendingAgreementLevel.Read(input,old) is not {} preview ||
            review!=preview.OfferId ||
            old.PendingAgreementProposition is not {} offer || old.Conflict?.Agreement is not {} original ||
            !OutgoingAgreement.Matches(offer,original) || original.TurnRefused!=offer.TurnRefused ||
            now.PendingAgreementProposition!=null || now.Conflict?.Agreement!=null ||
            old.IsAtWar!=false || now.IsAtWar!=false || old.TurnWhenStateBegun is not >=0 ||
            old.TurnWhenStateBegun>turn || now.TurnWhenStateBegun!=old.TurnWhenStateBegun ||
            old.DiplomaticState!=now.DiplomaticState || !preview.Observed(old,now))return null;
        return preview;
    }

    internal static MajorDiplomaticRelationDto? Read(EmpireCompleteHumanView view,int peer)
    {
        if(view.Diplomacy?.MajorRelations is not {Count:>0} rows || rows.Any(x=>x==null) ||
            rows.Where(x=>x.OtherEmpireIndex==peer).Take(2).ToArray() is not [var r] ||
            r.IsFullyKnown!=true || r.OtherIsAlive!=true || DiplomaticViewerRules.PartialContact(r) ||
            r.Conflict==null || r.Conflict.EffectiveState!=r.DiplomaticState ||
            !DiplomaticViewerRules.ConflictVisible(view.Meta,r) || !DiplomaticViewerRules.KnowsMajor(view.Meta,peer) ||
            view.Meta.KnownFameStandings.Count(x=>x!=null && x.EmpireIndex==peer)!=1)return null;
        return r;
    }

    internal static SignedLevelReceipt? Capture(string? receipt,int seat,int turn,EmpireCompleteHumanView? input,
        ToolProcessOutcome outcome)
    {
        if(receipt==null || !Guid.TryParseExact(receipt,"N",out var id) || id==Guid.Empty ||
            input?.Meta is not {IsAlive:true,SeatObservationSequence:>0} m ||
            m.Turn!=turn || m.EmpireIndex!=seat || turn<=0 || seat<0 || !outcome.Succeeded ||
            !string.IsNullOrEmpty(outcome.ErrorCode) || outcome.AuditedActions is not [var pair] ||
            outcome.UpdatedView is not {Meta:{IsAlive:true,SeatObservationSequence:>0} n} view ||
            !PlayerViewBoundary.SameFrameScope(input,view) || n.BridgeVersion!=m.BridgeVersion ||
            n.NumberOfMajorEmpires!=m.NumberOfMajorEmpires || n.SandboxFrame<=m.SandboxFrame ||
            m.CapturedAtUtc==default || n.CapturedAtUtc<=m.CapturedAtUtc ||
            m.WorldSeed!=null || n.WorldSeed!=null || string.IsNullOrWhiteSpace(m.GameId) ||
            string.IsNullOrWhiteSpace(m.LoadId) || input.UnavailableSections?.Count!=0 ||
            n.SeatObservationSequence<=m.SeatObservationSequence || view.UnavailableSections?.Count!=0 ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))return null;
        var (cmd,res)=pair;
        if(cmd?.ActionType!="diplomatic_action" || string.IsNullOrWhiteSpace(cmd.ActionId) ||
            cmd.Parameters is not {Count:3} p || p.GetValueOrDefault("action") is not ("SignAgreement" or "SignTreaty") ||
            !int.TryParse(p.GetValueOrDefault("otherEmpireIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int peer) ||
            peer<0 || peer==seat || p["otherEmpireIndex"]!=peer.ToString(CultureInfo.InvariantCulture) ||
            res==null || res.ActionType!=cmd.ActionType || res.ActionId!=cmd.ActionId || res.OrderType!="OrderDiplomaticAction" ||
            !res.Succeeded || res.IsTimeout || OrderAudit.Kind(res)!=OrderAudit.Applied ||
            res.PostOrderResponseValue!=1 || res.PostOrderResponse!="Valid" || res.OrderResponse!="Valid" ||
            res.EngineFailureFlags is {Count:>0} || !string.IsNullOrEmpty(res.FailureCode) ||
            Read(input,peer) is not {} old || Read(view,peer) is not {} now)return null;
        if(p["action"]=="SignTreaty"){
            // A concluded alliance is distinct from a proposed treaty and
            // from signing one level of the existing agreement.
            if(old.PendingTreatyPropositions is not [{PropositionStatus:"Proposed",TurnProposed:>0}] ||
                old.Conflict?.Treaty is not {Status:"Proposed"} ||
                old.AvailableActions?.Where(a=>a?.Action=="SignTreaty").Take(2).ToArray()
                    is not [{IsAvailable:true,CanAfford:true,DestinationState:"Alliance",FailureFlags:"None" or ""}] ||
                SimulationOrderToolHandler.AllianceReadback(seat,peer,cmd,res,input,view,old,now)==null)return null;
            return new(receipt,m.GameId,m.LoadId,m.BridgeVersion,seat,peer,turn,n.SandboxFrame,n.SeatObservationSequence.Value,
                "Treaty","Peace","Alliance"){RecordedAt=n.CapturedAtUtc,Alliance=true};
        }
        if(Confirmed(input,old,now,p.GetValueOrDefault("review"),turn) is not {} preview)return null;
        return new(receipt,m.GameId,m.LoadId,m.BridgeVersion,seat,peer,turn,n.SandboxFrame,n.SeatObservationSequence.Value,
            preview.Category,preview.Current,preview.Offered){RecordedAt=n.CapturedAtUtc};
    }

    internal bool Applies(EmpireCompleteHumanView view,int seat,int turn)
    {
        if(seat!=Seat || turn<Turn || turn-(long)Turn>1 || view?.Meta is not {IsAlive:true} m || m.Turn!=turn ||
            m.EmpireIndex!=seat || m.BridgeVersion!=Version || m.GameId!=Game || m.LoadId!=Load ||
            m.SandboxFrame<Frame || m.SeatObservationSequence is not long seq || seq<Sequence ||
            view.UnavailableSections?.Count!=0 || !DiplomaticViewerRules.KnowsMajor(m,Peer) ||
            m.NumberOfMajorEmpires<=Seat || m.NumberOfMajorEmpires<=Peer)return false;
        // A continuation may use the exact same observation. Crossing a
        // turn requires a later published frame and a fresh capture.
        if(RecordedAt==default || m.WorldSeed.HasValue || m.CapturedAtUtc<RecordedAt ||
            turn>Turn && m.SandboxFrame<=Frame)return false;
        if(seq==Sequence || m.CapturedAtUtc==RecordedAt){
            if(turn!=Turn || m.SandboxFrame!=Frame || seq!=Sequence || m.CapturedAtUtc!=RecordedAt)return false;
        }
        return Read(view,Peer)!=null;
    }
}

internal sealed class SignedLevelHistory
{
    private readonly Dictionary<int,List<SignedLevelReceipt>> pending=[];
    internal ReturnedCounterHistory Returned {get;}=new();
    internal void Keep(IEnumerable<SignedLevelReceipt> records)
    {
        lock(pending)foreach(var item in records)
        {
            if(!pending.TryGetValue(item.Seat,out var list))pending[item.Seat]=list=[];
            if(list.Any(x=>x.Id==item.Id))continue;
            if(list.Count>0 && (list[^1].Game!=item.Game || list[^1].Load!=item.Load))list.Clear();
            if(list.Count>0 && (list[^1].Turn>item.Turn || list[^1].Frame>=item.Frame || list[^1].Sequence>=item.Sequence ||
                list[^1].RecordedAt>=item.RecordedAt))continue;
            if(list.Count>=12)list.RemoveAt(0);
            list.Add(item);
        }
    }
    internal SignedLevelReceipt[] For(EmpireCompleteHumanView view,int seat,int turn)
    {
        lock(pending)return pending.TryGetValue(seat,out var list)?list.Where(x=>x.Applies(view,seat,turn)).ToArray():[];
    }
    internal void Delivered(IEnumerable<SignedLevelReceipt> consumed)
    {
        lock(pending)foreach(var item in consumed)
            if(pending.TryGetValue(item.Seat,out var list))list.RemoveAll(x=>ReferenceEquals(x,item));
    }
    internal static string[]? ValidateIds(string[]? keys)=>
        keys is {Length:>0 and <=12} && keys.All(x=>Guid.TryParseExact(x,"N",out var k) && k!=Guid.Empty) &&
        keys.Distinct(StringComparer.Ordinal).Count()==keys.Length ? keys.ToArray():null;
    internal static string[]? SourceIds(SignedLevelReceipt[]? items) => ValidateIds(items?.Select(x=>x.Id).ToArray());
}

public sealed partial class MatchTelemetryRecorder
{
    internal SignedLevelHistory SignedLevels {get;}=new();
}
