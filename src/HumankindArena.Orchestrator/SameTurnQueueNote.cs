using HumankindArena.CliHost;
using HumankindArena.Contracts;
using System.Text.Json;

namespace HumankindArena.Orchestrator;

// An optional note for a real, later wake session. This object has no disk reader,
// never updates the notebook, and cannot create a wake or request on its own.
internal sealed record SameTurnQueueNote(string Receipt,long Sequence,string Game,string Load,string Bridge,
    int Seat,ulong Empire,int Turn,int Frame,long Observation,ulong City,int Size,int Slot,
    ulong Construction,string Definition,int Tile,int Width,int Height)
{
    // Operator identifiers, request sequence, construction instance and game/load keys stay out of this line.
    // Preserve the position and exact ordered membership privately, never the raw command.
    private int? From {get;init;}
    private DateTimeOffset? Taken {get;init;}
    private string? Ordered {get;init;}
    private string Verb=>From is int i ? FormattableString.Invariant($"moved from=[{i}] to"):"queued";
    private string Target=>Tile<0?"":FormattableString.Invariant($"@({Tile%Width},{Tile/Width})");
    internal string Line => FormattableString.Invariant(
        $"[Earlier queue result T{Turn} E{Seat} F{Frame}] cityId={City} {Verb}=[{Slot}]={Definition}{Target} queueSize={Size}. Historical only. No action requested.");

    static bool Complete(EmpireCompleteHumanView? v) =>
        v?.Meta is {IsAlive:true,EmpireIndex:>=0,EmpireGuid:>0,Turn:>0,SandboxFrame:>=0,
            SeatObservationSequence:>0,WorldWidth:>0,WorldHeight:>0} m &&
        !string.IsNullOrWhiteSpace(m.GameId) && !string.IsNullOrWhiteSpace(m.LoadId) &&
        !string.IsNullOrWhiteSpace(m.BridgeVersion) && v.UnavailableSections?.Count==0;

    static QueuedConstructionDto? Row(EmpireCompleteHumanView v,ulong city,int size,int slot)
    {
        if(size<1 || slot<0 || slot>=size || v.Settlements?.Where(s=>s?.SettlementGuid==city).Take(2).ToArray()
            is not [var s] || s.ConstructionQueue is not {} q || q.Count!=size ||
            s.ObservedConstructionQueueLength!=size)return null;
        var ids=new HashSet<ulong>();
        for(int i=0;i<size;i++){
            if(q[i] is not {ConstructionId:>0} r || r.QueueIndex!=i || !ids.Add(r.ConstructionId) ||
                !PriorQueueRow.Identifier(r.DefinitionName))return null;
        }
        var entry=q[slot];
        if(entry.TargetTileIndex<0){
            if(entry.TargetTileIndex!= -1 || entry.TargetColumn!= -1 || entry.TargetRow!= -1)return null;
        }else if(entry.TargetColumn<0 || entry.TargetColumn>=v.Meta.WorldWidth ||
            entry.TargetRow<0 || entry.TargetRow>=v.Meta.WorldHeight ||
            entry.TargetTileIndex!=(long)entry.TargetRow*v.Meta.WorldWidth+entry.TargetColumn)return null;
        return entry;
    }

    internal static SameTurnQueueNote? Capture(string? receipt,long sequence,int phase,
        EmpireCompleteHumanView? after,FinalToolObservation[] facts,EmpireCompleteHumanView? input=null)
    {
        var note=Snapshot(receipt,sequence,phase,after,facts);
        if(note?.From is not int prior)return note;
        if(!Complete(input) || input!.Meta.WorldSeed.HasValue)return null;
        var m=input!.Meta;
        if(m.GameId!=note.Game || m.LoadId!=note.Load || m.BridgeVersion!=note.Bridge ||
            m.EmpireIndex!=note.Seat || m.EmpireGuid!=note.Empire || m.Turn!=note.Turn ||
            m.WorldWidth!=note.Width || m.WorldHeight!=note.Height || m.SandboxFrame>=note.Frame ||
            m.SeatObservationSequence>=note.Observation || m.CapturedAtUtc==default ||
            m.CapturedAtUtc>=after!.Meta.CapturedAtUtc ||
            Row(input,note.City,note.Size,prior)?.ConstructionId!=note.Construction)return null;
        var old=input.Settlements.Single(x=>x?.SettlementGuid==note.City);
        var now=after!.Settlements.Single(x=>x?.SettlementGuid==note.City);
        if(old.Status!="City" || old.TileIndex!=now.TileIndex || old.Column!=now.Column || old.Row!=now.Row)return null;
        var items=old.ConstructionQueue.ToList();
        var moved=items[prior];items.RemoveAt(prior);items.Insert(note.Slot,moved);
        static (ulong,string,int,int,int) Key(QueuedConstructionDto x)=>
            (x.ConstructionId,x.DefinitionName,x.TargetTileIndex,x.TargetColumn,x.TargetRow);
        return items.Select(Key).SequenceEqual(now.ConstructionQueue.Select(Key)) ? note:null;
    }

    private static string? MoveOrder(EmpireCompleteHumanView view,ulong city)
    {
        if(view.Meta.WorldSeed.HasValue || view.Settlements?.Where(x=>x?.SettlementGuid==city).Take(2).ToArray() is not [{ Status:"City" } s] ||
            s.Column<0 || s.Column>=view.Meta.WorldWidth || s.Row<0 || s.Row>=view.Meta.WorldHeight ||
            s.TileIndex!=(long)s.Row*view.Meta.WorldWidth+s.Column ||
            QueueIdentity.For(view,city) is not {Length:>0} key)return null;
        return FormattableString.Invariant($"{s.TileIndex}|{key}");
    }

    internal bool Rechecked(EmpireCompleteHumanView gate,FinalToolObservation[] facts)=>
        (Taken==null || gate.Meta.CapturedAtUtc>Taken) && Snapshot(Receipt,Sequence,1,gate,facts)==
            (this with {Observation=gate.Meta.SeatObservationSequence!.Value,Taken=From==null?null:gate.Meta.CapturedAtUtc});

    internal bool AfterGate(EmpireCompleteHumanView v,DateTimeOffset gate)=>From==null || v.Meta.CapturedAtUtc>gate;

    private static SameTurnQueueNote? Snapshot(string? receipt,long sequence,int phase,
        EmpireCompleteHumanView? after,FinalToolObservation[] facts)
    {
        if(phase!=1 || sequence<=0 || !Guid.TryParseExact(receipt,"N",out var id) || id==Guid.Empty ||
            !Complete(after) || facts is not [var x] || x is not { Tool:"city_queue", Verified:1,
                CityId:>0,QueueLength:>0,QueueStop:null,NotSubmitted:null,RemovedFromQueue:false,
                RequestedSlot:null } || x.QueueChanges is not [var change] || change==null)return null;
        var m=after!.Meta;
        if(x.Turn!=m.Turn || x.Seat!=m.EmpireIndex || x.Frame!=m.SandboxFrame)return null;
        var entry=Row(after,x.CityId.Value,x.QueueLength.Value,change.Slot);
        if(entry==null || change.Name!=entry.DefinitionName ||
            change.Column!=(entry.TargetTileIndex<0?(int?)null:entry.TargetColumn) ||
            change.Row!=(entry.TargetTileIndex<0?(int?)null:entry.TargetRow))return null;
        string? ordered=null;
        if(x.OriginalSlot is int prior && (prior<0 || prior>=x.QueueLength || prior==change.Slot ||
            (ordered=MoveOrder(after,x.CityId.Value))==null))return null;
        return new(receipt!,sequence,m.GameId,m.LoadId,m.BridgeVersion,m.EmpireIndex,m.EmpireGuid,m.Turn,
            m.SandboxFrame,m.SeatObservationSequence!.Value,x.CityId.Value,x.QueueLength.Value,change.Slot,
            entry.ConstructionId,entry.DefinitionName,entry.TargetTileIndex,m.WorldWidth,m.WorldHeight){From=x.OriginalSlot,Ordered=ordered,Taken=ordered==null?null:m.CapturedAtUtc};
    }

    internal bool Visible(EmpireCompleteHumanView? v)
    {
        if(!Complete(v))return false;
        var m=v!.Meta;
        if(m.GameId!=Game || m.LoadId!=Load || m.BridgeVersion!=Bridge || m.EmpireIndex!=Seat ||
            m.EmpireGuid!=Empire || m.Turn!=Turn || m.WorldWidth!=Width || m.WorldHeight!=Height ||
            m.SandboxFrame<Frame || m.SeatObservationSequence<Observation)return false;
        var entry=Row(v,City,Size,Slot);
        return entry!=null && entry.ConstructionId==Construction && entry.DefinitionName==Definition &&
            entry.TargetTileIndex==Tile && (From==null || Ordered!=null && MoveOrder(v,City)==Ordered);
    }
}

internal sealed class SameTurnQueueHistory
{
    private sealed class Entry(SameTurnQueueNote note,long gate,DateTimeOffset time)
    {
        internal readonly SameTurnQueueNote Note=note;
        internal readonly long Gate=gate;
        internal readonly DateTimeOffset Time=time;
        internal bool Reserved,Closed;
    }
    private readonly Dictionary<int,Entry> notes=[];

    // Called only after an explicit successful end_turn has been recorded.
    internal void Keep(SameTurnQueueNote? note,long sequence,EmpireCompleteHumanView gate,FinalToolObservation[] facts)
    {
        if(note==null || note.Sequence!=sequence || !note.Visible(gate) || gate.Meta.SandboxFrame!=note.Frame ||
            gate.Meta.SeatObservationSequence is not long gateObservation || gateObservation<=note.Observation ||
            !note.Rechecked(gate,facts))return;
        lock(notes){
            if(notes.TryGetValue(note.Seat,out var prev) && prev.Note.Sequence>=sequence)return;
            notes[note.Seat]=new(note,gateObservation,gate.Meta.CapturedAtUtc);
        }
    }

    internal Ticket? For(EmpireCompleteHumanView v,int seat,int turn,int phase)
    {
        if(seat<0 || turn<1 || phase<=1)return null;
        lock(notes){
            if(!notes.TryGetValue(seat,out var item) || item.Reserved || item.Closed ||
                item.Note.Turn!=turn || !item.Note.Visible(v) || !item.Note.AfterGate(v,item.Time) || v.Meta.SeatObservationSequence<=item.Gate)return null;
            item.Reserved=true;
            return new Ticket(item.Note,closed=>{lock(notes){item.Reserved=false;item.Closed=closed;}});
        }
    }

    internal sealed class Ticket(SameTurnQueueNote note,Action<bool> release):IDisposable
    {
        private Action<bool>? pending=release;
        internal string Line=>note.Line;

        // Receiving a successful provider response retires a lease before any fallible
        // post-processing or logging. Receipt evidence is a separate, stricter decision.
        internal string? CloseAfterResponse(LlmStreamCallResult result)
        {
            if(!result.Succeeded || Interlocked.Exchange(ref pending,null) is not {} finish)return null;
            finish(true);
            if(result.HttpStatusCode!=200 || result.StreamRequested!=false || result.SseChunkCount!=0 ||
                result.WireMatches!=true || string.IsNullOrEmpty(result.RequestedModel) ||
                result.RequestedModel!=result.ServedModel || string.IsNullOrEmpty(result.RequestPayloadJson))return null;
            try{
                using var doc=JsonDocument.Parse(result.RequestPayloadJson);
                var root=doc.RootElement;
                if(root.ValueKind!=JsonValueKind.Object || !root.TryGetProperty("messages",out var list) ||
                   list.ValueKind!=JsonValueKind.Array)return null;
                int users=0;
                foreach(var msg in list.EnumerateArray()){
                    if(msg.ValueKind!=JsonValueKind.Object || !msg.TryGetProperty("role",out var role) ||
                        role.ValueKind!=JsonValueKind.String || role.GetString()!="user")continue;
                    if(++users!=1 || !msg.TryGetProperty("content",out var body) ||
                        body.ValueKind!=JsonValueKind.String || body.GetString() is not string text ||
                        text.Contains(note.Receipt,StringComparison.Ordinal) ||
                        text.Split('\n').Select(s=>s.TrimEnd('\r')).Where(s=>s.StartsWith("[Earlier queue result ",StringComparison.Ordinal))
                            .ToArray() is not [var row] || row!=note.Line)return null;
                }
                return users==1?note.Receipt:null;
            }catch(JsonException){
                // A malformed envelope must not yield a queue receipt. Never log the payload or exception text.
                System.Diagnostics.Trace.TraceWarning("Queue reminder receipt withheld because the request envelope was invalid JSON.");
                return null;
            }
        }
        public void Dispose()=>Interlocked.Exchange(ref pending,null)?.Invoke(false);
    }
}

