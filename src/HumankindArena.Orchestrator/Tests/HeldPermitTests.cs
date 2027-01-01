namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void HeldPermitTests(Action<string,Action> run)
    {
        var failed=new DateTimeOffset(2026,1,5,4,3,2,TimeSpan.Zero);
        var view=new DecisionViewStamp(1,2,3,12,87,failed.AddSeconds(2));
        string oldHash=new('A',64),newHash=new('F',64);
        bool Accept(DecisionViewStamp point,string? hash=null)=>HeldDecisionPermit.Shifted(
            oldHash,hash??newHash,point,2,3,12,86,failed);
        var profile=new LlmEndpointProfile {Model="offline",ReasoningEffort="max",MaxOutputTokens=1024};
        LlmCallAuditRecord Sample()=>new()
        {
            CallSequence=7,EmpireIndex=3,Turn=2,Round=4,CallIndexWithinTurn=4,PhaseKind="Interactive",
            SubPhase=1,SubPhaseIndex=1,Attempts=1,TimestampUtc=failed,ErrorMessage="No headers",
            WireMatches=false,StreamRequested=false,FinalTransportStage="AmbiguousPostSend",
            PriorHttpStatuses=[],PriorRetries=[],ReturnedToolDigests=[],TotalElapsedMs=3250,
            PriorConnectionFailures=new(){{1,"PostSendTransportReset [ResponseEnded]"}},
            RequestSha256=oldHash,TransportTraceVersion=1,RequestedModel=profile.Model,
            ReasoningEffort=profile.ReasoningEffort,MaxOutputTokens=1024,
            BudgetCheck=new("EqualBudgetResearch",8000,1024,12000,4096,null,600,null)
        };
        void Case(string msg,Func<bool> check)=>run("Held permit "+msg,()=>Assert(check(),msg));
        byte[] review = [ 0x7B, 0x7D ];
        string digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(review));
        Case("exact review",()=>HeldDecisionPermit.CertificateMatches(review,digest));
        Case("replaced review",()=>!HeldDecisionPermit.CertificateMatches([0x7B,0x20,0x7D],digest));
        Case("empty review",()=>!HeldDecisionPermit.CertificateMatches([],digest));
        Case("oversized review",()=>!HeldDecisionPermit.CertificateMatches(new byte[32768],digest));
        Case("interleaved success",()=>HeldDecisionPermit.TerminalBound(6,5,7) &&
            HeldDecisionPermit.TerminalBound(5,6,7) && HeldDecisionPermit.TerminalBound(7,7,7));
        Case("overwritten tail",()=>!HeldDecisionPermit.TerminalBound(6,7,7));
        Case("premature loss",()=>!HeldDecisionPermit.TerminalBound(7,6,7));
        Case("unknown key",()=>!HeldDecisionPermit.TerminalBound(0,1,7));
        Case("extra row",()=>!HeldDecisionPermit.TerminalBound(8,8,7));
        Case("register rechecked before one claim", () => {
            int sequence = 0;
            MatchTelemetryRecorder.ClaimAfterRecheckAsync(
                _ => { sequence = 1; return Task.CompletedTask; },
                _ => sequence = sequence == 1 ? 2 : -1, default).GetAwaiter().GetResult();
            return sequence == 2;
        });
        Case("cancel during late probe preserves unused claim", () => {
            using var stop = new CancellationTokenSource();
            bool invoked = false;
            try
            {
                MatchTelemetryRecorder.ClaimAfterRecheckAsync(
                    _ => { stop.Cancel(); return Task.CompletedTask; },
                    _ => invoked = true, stop.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException) { return !invoked; }
            return false;
        });
        Case("lost register during page check preserves unused claim", () => {
            bool invoked = false;
            try
            {
                MatchTelemetryRecorder.ClaimAfterRecheckAsync(
                    _ => Task.FromException(new InvalidDataException()),
                    _ => invoked = true, default).GetAwaiter().GetResult();
            }
            catch (InvalidDataException) { return !invoked; }
            return false;
        });
        Case("claim targets must be absent even when occupied by a directory", () => {
            var folder = Directory.CreateTempSubdirectory("held-targets-");
            try
            {
                if (!HeldDecisionPermit.FreeDestinations(folder.FullName)) return false;
                foreach (string name in new[] { "held_decision_claim.json", "held_decision_send.json", "trial_continuations.jsonl" })
                {
                    var item = Directory.CreateDirectory(Path.Combine(folder.FullName, name));
                    bool blocked = !HeldDecisionPermit.FreeDestinations(folder.FullName);
                    item.Delete();
                    if (!blocked) return false;
                }
                return true;
            }
            finally { folder.Delete(); }
        });
        Case("new observation on unchanged frame",()=>Accept(view));
        Case("same content",()=>!Accept(view,oldHash.ToLowerInvariant()));
        Case("wrong seat",()=>!Accept(view with {Seat=1}));
        Case("wrong turn",()=>!Accept(view with {Turn=4}));
        Case("stale time",()=>!Accept(view with {CapturedAtUtc=failed}));
        Case("stale sequence",()=>!Accept(view with {SeatObservation=86}));
        Case("stale frame",()=>!Accept(view with {Frame=11}));
        Case("unknown schema",()=>!Accept(view with {Schema=2}));
        Case("no direct replay",()=>!TrialReplies.Recoverable(Sample(),8,profile) && HeldDecisionPermit.PlainLoss(Sample(),8,profile));
        Case("exhausted",()=>!HeldDecisionPermit.PlainLoss(Sample(),4,profile));
        void Reject(string msg,Action<LlmCallAuditRecord> change)=>Case(msg,()=>{
            var row=Sample();change(row);return !HeldDecisionPermit.PlainLoss(row,8,profile);});
        Reject("model reply",r=>r.ResponseChars=10);
        Reject("unknown reset",r=>r.PriorConnectionFailures[1]="Other");
        Reject("usage claim",r=>r.PromptTokens=1);
        Reject("registered action",r=>r.CommandCount=1);
        Reject("different provider profile",r=>r.RequestedModel="other");
        Reject("additional transmission",r=>r.Attempts=2);
        Reject("tool digest",r=>r.ReturnedToolDigests=[oldHash]);
        Reject("future cooldown",r=>r.RetryNotBeforeUtc=failed.AddMinutes(30));
        Reject("completed",r=>r.Succeeded=true);
    }
}
