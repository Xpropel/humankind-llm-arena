using System.Text.Json;

namespace HumankindArena.Orchestrator;

// Extra consistency checks for a live, interrupted provider session. These never
// establish recoverability, replace a gate, or authorize replaying an order.
internal sealed class TrialPauseBindings(int turn,string game,string load)
{
    private readonly HashSet<long> sequences=[];
    private bool canonical=true;
    private long priorMax;
    private readonly HashSet<long> oldFailed=[];
    private readonly HashSet<(int Turn,int Seat,int Round)> oldNoDispatch=[];
    private readonly Dictionary<(int,int),LlmCallAuditRecord> calls=[];
    private readonly HashSet<(long,string)> toolKeys=[];
    private readonly Dictionary<int,ToolCallAuditLine> ends=[];
    private readonly HashSet<Guid> decisions=[];
    private readonly HashSet<Guid> receipts=[];
    private readonly Dictionary<Guid,(ToolCallAuditLine Tool,int Seen)> orders=[];
    private readonly HashSet<int> legacyReplies=[];
    private readonly HashSet<(Guid,string)> actionKeys=[];
    private WakeReplayProof? replay;
    private bool explicitClocks=true;

    private static void Require(bool ok)
    {
        if(!ok)throw new InvalidDataException("Inconsistent provider pause, tool or decision evidence. No orders submitted.");
    }

    private static bool Unique(JsonElement x)
    {
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var field in x.EnumerateObject())
        {
            var name=field.Name.Trim();
            if(!names.Add(name) || name.Equals("ProviderCallSequence",StringComparison.OrdinalIgnoreCase)
                && field.Name!="ProviderCallSequence")return false;
        }
        return true;
    }

    // Physical appends by different seats may interleave. Never equate line
    // number with CallSequence. Delay enforcement until we know the pause kind.
    internal void Observe(JsonElement x)
    {
        if(!x.TryGetProperty("CallSequence",out var seq) || seq.ValueKind!=JsonValueKind.Number ||
            !seq.TryGetInt64(out var n) || n<=0 || !sequences.Add(n) || !Unique(x))
        {canonical=false;return;}
        int at=x.GetProperty("Turn").GetInt32();
        if(at>turn)canonical=false;
        if(at>=turn)
        {
            if(at==turn && x.TryGetProperty("Succeeded",out var succeeded) && succeeded.ValueKind==JsonValueKind.True)
                explicitClocks &= x.TryGetProperty("EmpireIndex",out _) && x.TryGetProperty("DecisionView",out var clock) &&
                    Unique(clock) && clock.TryGetProperty("Seat",out _) && clock.TryGetProperty("Frame",out _);
            return;
        }
        priorMax=Math.Max(priorMax,n);
        if(!ReadInt("EmpireIndex",out var seat) || !ReadInt("Round",out var round) ||
            !ReadInt("SubPhaseIndex",out var phase) || !ReadInt("CallIndexWithinTurn",out var index) ||
            round<=0 || phase<=0 || (phase==1?index!=round:index<=round) ||
            !x.TryGetProperty("Succeeded",out var ok) || ok.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {canonical=false;return;}
        if(!ok.GetBoolean())
        {
            oldFailed.Add(n);
            if(phase==1)oldNoDispatch.Add((at,seat,round));
        }

        bool ReadInt(string key,out int value)
        {
            value=0;
            return x.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.Number && v.TryGetInt32(out value);
        }
    }

    internal void Bind(long count,IReadOnlyList<LlmCallAuditRecord> earlier,WakeReplayProof? held=null)
    {
        replay=held;
        Require((held==null || explicitClocks) && canonical && sequences.Count==count && sequences.All(i=>i<=count) &&
            priorMax==count-earlier.Count);
        var previous=new Dictionary<int,long>();
        foreach(var r in earlier)
        {
            if(replay!=null && r.PhaseKind=="WakeUp")continue;
            Require(r.Turn==turn && r.PhaseKind=="Interactive" && r.SubPhase==1 && r.SubPhaseIndex==1 &&
                r.Round>0 && r.CallIndexWithinTurn==r.Round && r.CallSequence>priorMax &&
                r.CallSequence>previous.GetValueOrDefault(r.EmpireIndex) &&
                calls.TryAdd((r.EmpireIndex,r.Round),r));
            previous[r.EmpireIndex]=r.CallSequence;
        }
    }

    private static Guid Receipt(string? key)
    {
        if(!Guid.TryParseExact(key,"N",out var id) || id==Guid.Empty)
            throw new InvalidDataException("Missing provider-to-order receipt.");
        return id;
    }

    internal ToolCallAuditLine Tool(string line)
    {
        using var doc=JsonDocument.Parse(line);
        var root=doc.RootElement;
        var row=root.Deserialize<ToolCallAuditLine>()??throw new InvalidDataException();
        Require(Unique(root) && (!root.TryGetProperty("Observation",out var observation) ||
            observation.ValueKind==JsonValueKind.Null || Unique(observation)));
        if(row.Turn!=turn)
        {
            Require(row.Turn<turn && (row.ProviderCallSequence is not long n ||
                n>0 && n<=priorMax && !oldFailed.Contains(n)));
            if(row.ReceiptId!=null)Require(receipts.Add(Receipt(row.ReceiptId)));
            return row;
        }
        var call=replay!=null ? replay.Tool(row,root) : calls.GetValueOrDefault((row.EmpireIndex,row.Round));
        if(call==null)throw new InvalidDataException("Tool outside provider pause.");
        Require(call.Succeeded && call.ParseSucceeded && call.HttpStatusCode==200 &&
            (call.PhaseKind=="WakeUp" ? replay!=null && ends.ContainsKey(row.EmpireIndex) && !row.IsEndTurnGate
                : !ends.ContainsKey(row.EmpireIndex)) &&
            !string.IsNullOrWhiteSpace(row.ToolCallId) && !string.IsNullOrWhiteSpace(row.ToolName) &&
            toolKeys.Add((call.CallSequence,row.ToolCallId)));
        bool hasOrders=row.OrderRows is >0;
        bool completed=row.IsEndTurnGate && row.Succeeded;
        if(row.ProviderCallSequence!=null)Require(row.ProviderCallSequence==call.CallSequence);
        else Require(!hasOrders && !completed);
        if(call.ReturnedToolDigests is {Length:>0} digests)
        {
            var expected=ProviderToolReceipt.Digests(new LlmStreamCallResult
                {ToolCalls=[new(){Id=row.ToolCallId,Name=row.ToolName,ArgumentsJson=row.ArgumentsJson}]})[0];
            Require(row.ProviderCallSequence!=null && digests.Count(d=>d==expected)==1);
        }
        else
        {
            // Old closing/tactical evidence has its own mandatory gate. Never
            // use a sparse record to reopen a session or close a live seat.
            Require(!completed && call.RequestSha256==null && row.Delivery==null);
            legacyReplies.Add(row.EmpireIndex);
        }
        if(hasOrders)
        {
            var id=Receipt(row.ReceiptId);
            Require(!row.IsEndTurnGate && row.VerifiedActions>=0 && row.VerifiedActions<=row.OrderRows &&
                receipts.Add(id) && orders.TryAdd(id,(row,0)));
            if(row.Observation is {} o)
                Require(o.EmpireIndex==row.EmpireIndex && o.Turn==turn && o.GameId==game && o.LoadId==load &&
                    o.ActionIds!=null && o.ActionIds.Length==row.OrderRows);
        }
        else Require(row.OrderRows is null or 0 && row.ReceiptId==null && row.Observation==null && row.VerifiedActions==0);
        if(completed)
            Require(row.ToolName=="end_turn" && !row.PendingVerification && row.VerifiedActions==0 &&
                ends.TryAdd(row.EmpireIndex,row));
        return row;
    }

    internal ActionAuditLine Order(string line)
    {
        using var doc=JsonDocument.Parse(line);
        var x=doc.RootElement;
        Require(Unique(x));
        var row=x.Deserialize<ActionAuditLine>()??throw new InvalidDataException();
        replay?.Chain(row,line);
        if(row.Turn!=turn)
        {
            Require(row.Turn<turn && !(row.ReceiptId!=null && Guid.TryParseExact(row.ReceiptId,"N",out var old) && orders.ContainsKey(old)));
            if(row.PhaseKind=="Interactive" && row.SubPhaseIndex==1)
                Require(!oldNoDispatch.Contains((row.Turn,row.EmpireIndex,row.Round)));
            if(x.TryGetProperty("ProviderCallSequence",out var p))
                Require(p.GetInt64()>0 && p.GetInt64()<=priorMax && !oldFailed.Contains(p.GetInt64()));
            return row;
        }
        var id=Receipt(row.ReceiptId);
        if(!orders.TryGetValue(id,out var source))throw new InvalidDataException("Order without unique successful provider tool.");
        var t=source.Tool;
        if(replay!=null)replay.Order(row,t,x);
        else Require(row.PhaseKind=="Interactive" && row.SubPhaseIndex==1 && row.SubPhase==row.Round);
        Require(row.ToolCallId==t.ToolCallId && row.ReceiptId==t.ReceiptId && row.EmpireIndex==t.EmpireIndex &&
            row.Round==t.Round &&
            source.Seen<t.OrderRows && !string.IsNullOrWhiteSpace(row.ActionId) && actionKeys.Add((id,row.ActionId)) &&
            (t.Observation==null || t.Observation.ActionIds[source.Seen]==row.ActionId));
        // The current order DTO has no direct provider sequence. If present,
        // such an extra claim must not contradict the receipt link.
        if(x.TryGetProperty("ProviderCallSequence",out var seq))
            Require(seq.GetInt64()==t.ProviderCallSequence);
        orders[id]=(t,source.Seen+1);
        return row;
    }

    internal static void Marker(string folder,ArenaMatchRunner.EndTurnDecision expected)
    {
        using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder,"session_complete.marker")));
        Require(Unique(doc.RootElement) && doc.RootElement.Deserialize<ArenaMatchRunner.EndTurnDecision>()==expected);
    }

    internal void Decision(int seat,ArenaMatchRunner.EndTurnDecision? decision)
    {
        if(decision==null){Require(!ends.ContainsKey(seat));return;}
        Require(decision.Seat==seat && decision.GameId==game && decision.LoadId==load && decision.Turn==turn &&
            decision.Id!=Guid.Empty && decisions.Add(decision.Id) && ends.TryGetValue(seat,out var final) &&
            final.ToolCallId==decision.CallId);
    }

    internal void Finish(IReadOnlyCollection<int> pending)
    {
        Require(orders.Values.All(x=>x.Seen==x.Tool.OrderRows) && legacyReplies.All(pending.Contains));
    }
}
