using System.Diagnostics;

namespace HumankindArena.Orchestrator.Llm;

// Operator-only observations. No identifiers, input, event text, models, token
// quantities or retry permission. All times use the current client's stopwatch.
// -1 = not observed. The last stage is not a claim about what caused a delay.
internal enum CodexDeadlineStage
{
    Setup=0, Image=1, Launch=2, Initialize=3, StartThread=4, WriteTurn=5,
    WaitTurn=6, WaitEvents=7, CloseInput=8, DrainOutput=9, WaitExit=10,
    DrainError=11, VerifyExit=12, Return=13
}

internal sealed record CodexDeadlineData(int Schema,CodexDeadlineStage Stage,
    bool OuterTimerObserved,bool CloseOnlyObserved,bool LocalExitObserved,
    long ElapsedMs,long StageMs,long StartedMs,long TurnWriteMs,long TurnFlushedMs,
    long TurnBoundMs,long InputEchoMs,long FirstAnswerMs,long AnswerClosedMs,long UsageEventMs,
    long TerminalMs,int AcceptedEvents,int RetryNotices,long LastEventMs);

internal sealed class CodexDeadlineProbe(Stopwatch clock)
{
    CodexDeadlineStage stage;
    bool closingOnly,exited;
    long step,started=-1,writing=-1,flushed=-1,bound=-1,input=-1,first=-1,answer=-1,usage=-1,terminal=-1,last=-1;
    int events,notices;
    internal void At(CodexDeadlineStage point){
        stage=point;step=clock.ElapsedMilliseconds;
        if(point==CodexDeadlineStage.Initialize)started=step;
        if(point==CodexDeadlineStage.WriteTurn)writing=step;
        if(point==CodexDeadlineStage.WaitTurn)flushed=step;
    }
    // Call only after Receive returned normally, never from cancellation
    // callbacks or the asynchronous trailing stdout drain.
    internal void Accepted(bool turn,bool echoed,bool began,bool replied,bool reported,bool ended,int retries){
        events++;notices=retries;last=clock.ElapsedMilliseconds;
        if(turn && bound<0)bound=last;
        if(echoed && input<0)input=last;
        if(began && first<0)first=last;
        if(replied && answer<0)answer=last;
        if(reported && usage<0)usage=last;
        if(ended && terminal<0)terminal=last;
    }
    internal void CloseOnly()=>closingOnly=true;
    internal void Exited()=>exited=true;
    internal CodexDeadlineData Observe(bool outer)=>new(1,stage,outer,closingOnly,exited,clock.ElapsedMilliseconds,
        step,started,writing,flushed,bound,input,first,answer,usage,terminal,events,notices,last);
}

internal static partial class CodexSeat
{
    internal sealed partial class Exchange
    {
        // The parser owns all validation. Seeing a usage event is weaker than
        // Finish verifying the receipt and the response passing client checks.
        internal void ObserveDeadline(CodexDeadlineProbe probe)=>
            probe.Accepted(state>=3 && started==1,inputs==1,first>0 || answers==1,answers==1,reports==1,state==4,retries);
    }
}
