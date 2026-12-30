#nullable disable
using System;
using System.Collections;
using System.Diagnostics;
using System.Threading;

namespace HumankindLLMBridge
{
    // One HTTP command owns one main-thread iterator. The snapshot lock belongs
    // to the game. A busy reader can yield a frame before any native call.
    internal sealed class DispatchWindow
    {
        internal enum Result { Finished, NotSent, InFlight }
        private readonly int timeout;
        private readonly int busyReviewLimit;
        private long deadline;
        private readonly Stopwatch watch=Stopwatch.StartNew();
        private readonly object gate=new object();
        private bool cancelled, entered, done, busy;
        internal string Refusal { get; private set; }
        // Evidence is frozen by the cancellation winner. "ReviewOpen" means
        // admitted for review, with no result recorded when the deadline won.
        private long reviewAt=-1;
        internal string ExpiryPhase { get; private set; }
        internal string ExpiryDetail => ExpiryPhase==null ? null :
            reviewAt<0 ? FormattableString.Invariant($"DispatchStage={ExpiryPhase}, limitMs={timeout}.") :
            FormattableString.Invariant($"DispatchStage={ExpiryPhase}, reviewAdmissionMs={reviewAt}, limitMs={timeout}.");
        internal Exception Error { get; private set; }

        internal DispatchWindow(int timeoutMs,int? snapshotWaitMs=null)
        {
            deadline=timeout=timeoutMs;
            busyReviewLimit=Math.Max(timeout,snapshotWaitMs??timeout);
        }

        internal IEnumerator Run(Func<string> review,Action post)
        {
            while (CheckAndPost(review,post)) yield return null;
        }

        // The two short critical sections only arbitrate cancellation. Neither
        // a game read nor a call into the game runs while the gate is held.
        private bool CheckAndPost(Func<string> review,Action post)
        {
            lock(gate)
            {
                if (done || cancelled || entered) return false;
                long now=watch.ElapsedMilliseconds;
                if (now>=deadline) return Expire();
                if (reviewAt<0)reviewAt=now;
            }
            string issue;
            try { issue=review(); }
            catch(Exception error) { Finish(error);return false; }
            lock(gate)
            {
                if (done || cancelled || entered) return false;
                if (issue=="SnapshotBusy")
                {
                    if (watch.ElapsedMilliseconds>=deadline)return Expire(true);
                    if (!busy)
                    {
                        // The snapshot producer may still be exporting a four-seat world.
                        // Extend the pre-post review once, never an order or its native ticket.
                        busy=true;
                        deadline=busyReviewLimit;
                        Monitor.PulseAll(gate);
                    }
                    return true;
                }
                if (issue!=null)
                {
                    Refusal=issue;
                    done=true;
                    Monitor.PulseAll(gate);
                    return false;
                }
                if (watch.ElapsedMilliseconds>=deadline) return Expire(true);
                entered=true;
                deadline=Math.Min(deadline,watch.ElapsedMilliseconds+timeout);
                Monitor.PulseAll(gate);
            }
            try { post(); Finish(null); }
            catch(Exception error) { Finish(error); }
            return false;
        }

        private bool Expire(bool returned=false)
        {
            cancelled=true;
            Refusal=busy ? "SnapshotBusy" : "DispatchExpired";
            if (!busy)ExpiryPhase=returned ? "ReviewReturned" : reviewAt<0 ? "BeforeReview" : "ReviewOpen";
            Monitor.PulseAll(gate);
            return false;
        }

        private void Finish(Exception error)
        {
            lock(gate)
            {
                if (cancelled) return;
                Error=error;
                done=true;
                Monitor.PulseAll(gate);
            }
        }

        // Called only by the HTTP worker. Cancellation wins until the instant
        // the final review succeeds. Once the post starts, timeout is ambiguous.
        internal Result Wait()
        {
            lock(gate)
            {
                while (!done && !cancelled)
                {
                    long remaining=deadline-watch.ElapsedMilliseconds;
                    if (remaining<=0)
                    {
                        if (entered) return Result.InFlight;
                        Expire();
                        break;
                    }
                    Monitor.Wait(gate,(int)remaining);
                }
                return done ? Result.Finished : Result.NotSent;
            }
        }
    }
}
