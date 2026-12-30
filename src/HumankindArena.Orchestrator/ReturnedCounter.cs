using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// A single, immutable historical notice. No replay after a skipped opening,
// a failed provider, a reload, an ambiguous batch or another pending history.
internal sealed record ReturnedCounter(string Id,string Game,string Load,ulong Empire,string Version,int Count,
    int Seat,int Peer,int Turn,int Frame,long Sequence,DateTimeOffset At,string Category,string Level)
{
    internal string HistoricalLine=>
        $"[Earlier agreement result T{Turn} E{Seat} F{Frame}] IgnoreAgreement with E{Peer} confirmed. "+
        $"The returned {Category} counteroffer was Refused. The active level remained {Level}. "+
        "Historical only. Check the current agreement before acting.";

    internal static ReturnedCounter? Capture(string? receipt,string? callId,int seat,int turn,
        EmpireCompleteHumanView? input,ToolProcessOutcome outcome)
    {
        if(!Guid.TryParseExact(receipt,"N",out var id) || id==Guid.Empty || string.IsNullOrWhiteSpace(callId) ||
           input?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,EmpireGuid:>0,SeatObservationSequence:>0} m ||
           seat<0 || turn<1 || m.EmpireIndex!=seat || m.Turn!=turn || m.SandboxFrame<0 ||
           outcome is not {Succeeded:true,AuditedActions:[{Cmd:{} cmd,Res:{} result}],UpdatedView:{Meta:{} n} final} ||
           !string.IsNullOrEmpty(outcome.ErrorCode) || outcome.ReadAlert!=null || outcome.TurnAlert!=null ||
           cmd.ActionId!=callId || result.ActionId!=callId || cmd.ActionType!="diplomatic_action" ||
           result.ActionType!=cmd.ActionType || result.OrderType!="OrderDiplomaticAction" ||
           !result.Succeeded || result.IsTimeout || OrderAudit.Kind(result)!=OrderAudit.Applied ||
           result.OrderResponse!="Valid" || result.PostOrderResponse!="Valid" || result.PostOrderResponseValue!=1 ||
           !string.IsNullOrEmpty(result.FailureCode) || result.EngineFailureFlags is {Count:>0} ||
           cmd.Parameters is not {Count:3} p || p.GetValueOrDefault("action")!="IgnoreAgreement" ||
           !int.TryParse(p.GetValueOrDefault("otherEmpireIndex"),out int peer) || peer<0 || peer==seat ||
           p["otherEmpireIndex"]!=peer.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
           p.GetValueOrDefault("review") is not {Length:64} review || !PlayerViewBoundary.SameFrameScope(input,final) ||
           input.UnavailableSections?.Count!=0 || final.UnavailableSections?.Count!=0 ||
           n.SeatObservationSequence is not long seq || seq<=m.SeatObservationSequence || n.SandboxFrame<=m.SandboxFrame ||
           n.CapturedAtUtc<=m.CapturedAtUtc || m.CapturedAtUtc==default || !n.IsAlive || n.EmpireGuid!=m.EmpireGuid ||
           n.NumberOfMajorEmpires!=m.NumberOfMajorEmpires || n.WorldSeed.HasValue || m.WorldSeed.HasValue ||
           SignedLevelReceipt.Read(input,peer) is not {} old || SignedLevelReceipt.Read(final,peer) is not {} current ||
           m.WorldWidth<1 || m.WorldHeight<1 || m.NumberOfMajorEmpires<=Math.Max(seat,peer) ||
           old.PendingAgreementProposition is not {Status:"Countered",TurnRefused:null} counter ||
           old.DiplomaticState!="Alliance" || current.DiplomaticState!="Alliance" || old.IsAtWar!=false || current.IsAtWar!=false ||
           counter.Category!="Cultural" || counter.InitiatorEmpireIndex!=seat || counter.SignerEmpireIndex!=seat ||
           old.TurnWhenStateBegun is not >=0 || old.TurnWhenStateBegun!=current.TurnWhenStateBegun ||
           old.TurnWhenStateBegun>counter.TurnProposed ||
           SimulationOrderToolHandler.ReturnedRefusalDetail(seat,peer,review,old,current,input,final) is not {Length:>0} note ||
           result.VerificationMessage!=$"Confirmed IgnoreAgreement with E{peer}. State Alliance -> Alliance."+note ||
           outcome.Feedback!="SUCCESS: "+result.VerificationMessage ||
           old.CurrentLevels?.Level(counter.Category) is not string level || level!="EnterCity")return null;
        return new(receipt!,m.GameId,m.LoadId,m.EmpireGuid,m.BridgeVersion,m.NumberOfMajorEmpires,
            seat,peer,turn,n.SandboxFrame,seq,n.CapturedAtUtc,counter.Category,level);
    }

    internal bool Next(EmpireCompleteHumanView v,int seat,int turn)=>
        seat==Seat && turn==(long)Turn+1 && v?.Meta is {IsAlive:true,WorldSeed:null,IsReady:false} m &&
        m.GameId==Game && m.LoadId==Load && m.EmpireGuid==Empire && m.BridgeVersion==Version &&
        m.EmpireIndex==Seat && m.NumberOfMajorEmpires==Count && m.Turn==turn &&
        m.SandboxFrame>Frame && m.SeatObservationSequence>Sequence && m.CapturedAtUtc>At &&
        v.UnavailableSections is {Count:0} && SignedLevelReceipt.Read(v,Peer)!=null;
}

internal sealed class ReturnedCounterHistory
{
    private readonly Dictionary<int,(ReturnedCounter Item,bool Pending)> entries=[];

    internal void Keep(ReturnedCounter item)
    {
        lock(entries){
            if(entries.TryGetValue(item.Seat,out var prior)){
                if(item.Turn<prior.Item.Turn)return;
                if(item.Turn==prior.Item.Turn){
                    if(item!=prior.Item)entries[item.Seat]=(prior.Item,false);
                    return;
                }
            }
            entries[item.Seat]=(item,true);
        }
    }

    internal ReturnedCounter? Take(EmpireCompleteHumanView v,int seat,int turn)
    {
        lock(entries){
            if(!entries.TryGetValue(seat,out var slot) || !slot.Pending || turn<=slot.Item.Turn)return null;
            // One chance to render on the next opening. This is not a delivery acknowledgement.
            entries[seat]=(slot.Item,false);
            return slot.Item.Next(v,seat,turn)?slot.Item:null;
        }
    }
}
