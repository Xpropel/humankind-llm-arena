using System.Runtime.CompilerServices;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// Information crossing a turn is restricted to the player's scope, times and three digests.
// There is no disk replay and no slot for an opening interrupted by another session.
internal sealed class NoteWindowHistory
{
    internal sealed record Owner(object Profile,string Model,string Game,string Load,int Seat,ulong Empire,
        int Majors,int Width,int Height,bool Wrap);
    internal sealed record At(int Frame,long Sequence,DateTimeOffset Time)
    {
        internal bool Follows(At prior)=>Frame>=prior.Frame && Sequence>prior.Sequence && Time>prior.Time;
    }
    private sealed record Closed(Owner Who,int Turn,At View,DateTimeOffset End,string First,string Last,string Summary);
    private readonly ConditionalWeakTable<LlmEndpointProfile,object> profiles=new();
    private readonly Dictionary<int,(object Token,Closed? Prior)> slots=[];

    private static At? Stamp(Owner id,int turn,EmpireCompleteHumanView? v)=>
        v?.Meta is {IsAlive:true,WorldSeed:null,BridgeVersion:"0.6.20",EmpireGuid:>0,SandboxFrame:>=0,
            SeatObservationSequence:>0 and long sequence,WorldWidth:>0,WorldHeight:>0} m &&
        turn>0 && m.Turn==turn && id.Seat>=0 && id.Seat<id.Majors && m.EmpireIndex==id.Seat &&
        m.EmpireGuid==id.Empire && m.NumberOfMajorEmpires==id.Majors && m.WorldWrap==id.Wrap &&
        m.WorldWidth==id.Width && m.WorldHeight==id.Height && (long)id.Width*id.Height<=int.MaxValue &&
        m.GameId==id.Game && m.LoadId==id.Load &&
        !string.IsNullOrWhiteSpace(m.GameId) && !string.IsNullOrWhiteSpace(m.LoadId) &&
        v.UnavailableSections is {Count:0} && v.Map?.HexTilesIncluded==true &&
        m.CapturedAtUtc!=default && m.CapturedAtUtc.Offset==TimeSpan.Zero
            ?new(m.SandboxFrame,sequence,m.CapturedAtUtc):null;

    internal Pass? Begin(bool normal,int seat,int turn,LlmEndpointProfile profile,EmpireCompleteHumanView view)
    {
        var token=new object();
        Closed? old;
        lock(slots){
            old=slots.TryGetValue(seat,out var s)?s.Prior:null;
            slots[seat]=(token,null);
        }
        if(!normal || !profile.IsXsRelay() || profile.IsLocalCli() || !profile.DeepSeekTools() ||
           profile.Stream || !profile.RequireServedModelMatch || !profile.ParallelToolCalls ||
           string.IsNullOrWhiteSpace(profile.Model) || view?.Meta is not {IsReady:false} m)return null;
        var owner=new Owner(profiles.GetValue(profile,static _=>new object()),profile.Model,m.GameId,m.LoadId,
            seat,m.EmpireGuid,m.NumberOfMajorEmpires,m.WorldWidth,m.WorldHeight,m.WorldWrap);
        if(Stamp(owner,turn,view) is not {} at)return null;
        ThreeFragmentOpening? offer=old!=null && old.Who==owner && (long)old.Turn+1==turn &&
            at.Follows(old.View) && at.Frame>old.View.Frame && at.Time>old.End
                ?new(old.First,old.Last,old.Summary):null;
        return new(this,token,owner,turn,at,offer);
    }

    internal sealed class Pass(NoteWindowHistory cache,object token,Owner author,int turn,At start,ThreeFragmentOpening? offer)
    {
        internal ThreeFragmentOpening? Offer {get;private set;}=offer;
        private string? pending,gate,first,second;
        private string? receipt;
        private long sequence;
        private int round;
        private readonly At opening=start;
        private At prior=start;
        private DateTimeOffset time=start.Time;
        private bool invalid;
        internal bool Fresh(EmpireCompleteHumanView v)
        {
            lock(cache.slots)return cache.slots[author.Seat].Token==token && Stamp(author,turn,v)==opening;
        }
        internal void Discard()=>Offer=null;

        // Update only the source side. Read-only and unrelated order batches are not evidence.
        internal void Bind(LlmCallAuditRecord a,LlmStreamCallResult result)
        {
            if(invalid)return;
            try{
                if(pending!=null || gate!=null){invalid=true;return;}
                var calls=result.ToolCalls;
                if(calls==null || !calls.Any(x=>x.Name is "save_notes" or "end_turn"))return;
                invalid=true;
                if(a is not {Succeeded:true,ParseSucceeded:true,WireMatches:true,HttpStatusCode:200,StreamRequested:false,
                    FinishReason:"tool_calls",PhaseKind:"Interactive",SubPhase:1,SubPhaseIndex:1,Attempts:1,
                    RequestSha256:{Length:64},BudgetCheck:{Enforced:true,PreflightViolation:null},ReturnedToolDigests:{} hashes} ||
                    a.RequestSha256.Any(c=>!char.IsAsciiHexDigitUpper(c)) || a.Turn!=turn || a.EmpireIndex!=author.Seat ||
                    a.RequestedModel!=author.Model || a.ServedModel!=author.Model || a.CallSequence<=sequence ||
                    a.Round<=round || a.CallIndexWithinTurn!=a.Round || a.TimestampUtc<=time || a.TimestampUtc.Offset!=TimeSpan.Zero ||
                    !result.Succeeded || calls.Any(x=>string.IsNullOrWhiteSpace(x.Id) || a.ActiveTools?.Count(n=>n==x.Name)!=1) ||
                    calls.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=calls.Count ||
                    !ProviderToolReceipt.Digests(result).SequenceEqual(hashes,StringComparer.Ordinal) ||
                    calls.Count(x=>x.Name=="save_notes")!=1)return;
                if(first==null){
                    if(calls.Any(x=>x.Name=="end_turn"))return;
                }else{
                    if(calls is not [{Name:"save_notes"},{Name:"end_turn"}])return;
                    gate=hashes[1];
                }
                sequence=a.CallSequence;round=a.Round;time=a.TimestampUtc;
                pending=hashes[calls.FindIndex(x=>x.Name=="save_notes")];
                invalid=false;
            }catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException)){invalid=true;}
        }

        private bool Row(ToolCallAuditLine t,EmpireCompleteHumanView? v,string? pin)
        {
            if(pin==null || t is not {Succeeded:true,PendingVerification:false,VerifiedActions:0,
                Delivery:{Schema:1,BodyChars:>0,BodySha256:{Length:64}} d} || !string.IsNullOrEmpty(t.ErrorCode) ||
                t.ProviderCallSequence!=sequence || t.Round!=round || t.Turn!=turn || t.EmpireIndex!=author.Seat ||
                t.TimestampUtc.Offset!=TimeSpan.Zero || t.TimestampUtc<=time ||
                Stamp(author,turn,v) is not {} now || now!=prior && !now.Follows(prior) || t.TimestampUtc<now.Time ||
                d.InputFrame!=now.Frame || d.ReturnedFrame!=now.Frame ||
                d.InputObservation!=now.Sequence || d.ReturnedObservation!=now.Sequence ||
                d.InputCapturedAtUtc!=now.Time || d.ReturnedCapturedAtUtc!=now.Time)return false;
            var call=new LlmToolCall{Id=t.ToolCallId,Name=t.ToolName,ArgumentsJson=t.ArgumentsJson};
            if(ProviderToolReceipt.Digests(new(){ToolCalls=[call]})[0]!=pin)return false;
            prior=now;time=t.TimestampUtc;return true;
        }

        internal void Save(ToolCallAuditLine t,EmpireCompleteHumanView? v,ToolProcessOutcome result)
        {
            if(invalid || t.ToolName!="save_notes")return;
            invalid=true;
            try{
                if(!result.Succeeded || !Row(t,v,pending) || t is not {OrderRows:1,IsEndTurnGate:false,
                    Observation:{ActionIds:[string action]} o} || action!=t.ToolCallId ||
                    o.EmpireIndex!=author.Seat || o.Turn!=turn || o.GameId!=author.Game || o.LoadId!=author.Load ||
                    o.InputFrame!=prior.Frame || o.ReturnedFrame is int frame && frame!=prior.Frame ||
                    !Guid.TryParseExact(t.ReceiptId,"N",out var id) || id==Guid.Empty || receipt==t.ReceiptId ||
                    result.AuditedActions is not [var mirror] || mirror.Cmd.ActionId!=action ||
                    mirror.Cmd.ActionType!="update_strategic_scratchpad" ||
                    mirror.Res is not {Succeeded:true,OrderType:"EmpireMemoryScratchpad",OrderResponse:"NotGameOrder"} ||
                    mirror.Res.ActionId!=action || mirror.Res.ActionType!=mirror.Cmd.ActionType ||
                    !mirror.Cmd.Parameters.TryGetValue("turnNote",out string? text) || string.IsNullOrWhiteSpace(text))return;
                using var doc=JsonDocument.Parse(t.ArgumentsJson);
                var entry=doc.RootElement.EnumerateObject().Single(x=>x.Name.Equals("note",StringComparison.OrdinalIgnoreCase));
                if(entry.Name!="note" || entry.Value.GetString()!=text ||
                    ThreeFragmentOpening.FragmentPin(turn,text) is not string key || key==first)return;
                if(first==null)first=key;
                else second=key;
                pending=null;receipt=t.ReceiptId;invalid=false;
            }catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException)){
                invalid=true;
                System.Diagnostics.Trace.TraceWarning("Discarded the note window because the saved note could not be verified ({0}).",ex.GetType().Name);
            }
        }

        internal void Close(ToolCallAuditLine t,EmpireCompleteHumanView v,string summary)
        {
            if(invalid || first==null || second==null || pending!=null)return;
            invalid=true;
            try{
                if(Stamp(author,turn,v) is not {} released || !released.Follows(prior) || released.Time<=time ||
                   !Row(t,v,gate) || t is not {ToolName:"end_turn",IsEndTurnGate:true,OrderRows:null,
                    DegradedSoftGatePass:false,ReceiptId:null,Observation:null,GateBlockingCategories:{Count:0},
                    GateDecision:{Schema:1,Session:"Interactive",Allowed:true,Blockers:0}} ||
                    ThreeFragmentOpening.FragmentPin(turn,summary) is not string last || last==first || last==second)return;
                using var doc=JsonDocument.Parse(t.ArgumentsJson);
                var arg=doc.RootElement.EnumerateObject().Single();
                if(arg.Name!="summary" || arg.Value.GetString()!=summary)return;
                lock(cache.slots)if(cache.slots[author.Seat].Token==token)
                    cache.slots[author.Seat]=(token,new Closed(author,turn,prior,time,first,second,last));
            }catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException)){
                invalid=true;
                System.Diagnostics.Trace.TraceWarning("Skipped the note handoff because the turn summary could not be verified ({0}).",ex.GetType().Name);
            }
        }
    }
}
