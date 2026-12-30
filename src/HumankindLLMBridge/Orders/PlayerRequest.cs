using System;
using System.Diagnostics;
using System.Threading;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    // Dispatch may finish after its HTTP caller has timed out. Close exactly once,
    // including when a late publisher finds that the caller already left.
    internal sealed class TicketLease<T> : IDisposable where T:class
    {
        private readonly object gate=new object();
        private readonly Action<T> close;
        private T held;
        private bool finished;

        internal TicketLease(Action<T> closeTicket) => close=closeTicket;
        internal void Publish(T item)
        {
            if (item==null)return;
            lock (gate)
            {
                if (!finished && held==null) { held=item;return; }
            }
            Close(item);
        }
        private void Close(T item)
        {
            if (item!=null)try { close(item); } catch { CaptureDiagnostics.Unavailable(); }
        }
        public void Dispose()
        {
            T previous;
            lock (gate)
            {
                finished=true;
                previous=held;
                held=null;
            }
            Close(previous);
        }
    }

    internal static class PlayerRequest
    {
        [ThreadStatic] private static bool dispatchBusyOnCurrentThread;

        internal static void NotifyDispatchBusy() => dispatchBusyOnCurrentThread = true;

        internal static bool Read(Request request,int turn,string load,Func<bool> stillCurrent,
            int timeout=MainThreadWork.DefaultTimeoutMs) =>
            Read(request,turn,load,stillCurrent,out _,out _,timeout);

        internal static bool Read(Request request,int turn,string load,Func<bool> stillCurrent,out string status,
            int timeout=MainThreadWork.DefaultTimeoutMs) =>
            Read(request,turn,load,stillCurrent,out status,out _,timeout);

        internal static bool Read(Request request,int turn,string load,Func<bool> stillCurrent,out string status,
            out bool dispatchBusy,int timeout=MainThreadWork.DefaultTimeoutMs)
        {
            status="Unavailable";
            dispatchBusy=false;
            if (request==null || turn<0 || string.IsNullOrEmpty(load) || MainThreadWork.IsInsideDispatchedWork)
                return false;
            PostRequestTicket ticket=null;
            using var lease=new TicketLease<PostRequestTicket>(t=>t.Close());
            var clock=Stopwatch.StartNew();
            bool InScope()=>SandboxManager.IsStarted && AISnapshots.Game?.Turn==turn && SnapshotSyncHook.MatchesLoad(load);
            bool ran=false;
            bool inScope=false;
            bool busy=false;
            if (!MainThreadWork.TryRun(() =>
            {
                dispatchBusyOnCurrentThread=false;
                try
                {
                    ran=true;
                    if (clock.ElapsedMilliseconds>=timeout)return;
                    inScope=InScope();
                    if (!inScope || !stillCurrent())return;
                    ticket=SandboxManager.PostAndTrackRequest(request);
                    lease.Publish(ticket);
                    SandboxManager.RaiseTicketsFromCallingThread(false);
                }
                finally
                {
                    busy=dispatchBusyOnCurrentThread;
                    dispatchBusyOnCurrentThread=false;
                }
            },timeout,out _) || ticket==null)
            {
                dispatchBusy=busy;
                if (clock.ElapsedMilliseconds>=timeout) status="Timeout";
                else if (ran && !inScope) status="Stale";
                else status="DispatchUnavailable";
                return false;
            }
            while (!ticket.IsDone && clock.ElapsedMilliseconds<timeout)
            {
                MainThreadWork.RequestTicketPump();
                if (!ticket.IsDone)Thread.Sleep(7);
            }
            if (!ticket.IsDone) { status="Timeout";return false; }
            if (!ticket.IsSuccessful) { status="RequestFailed";return false; }
            // Ticket completion is observed off the simulation thread. A change
            // of game, turn or snapshot owner invalidates the response.
            object mutex=SandboxAccess.GetAiApiMutex();
            bool taken=false;
            if (mutex==null) { status="Stale";return false; }
            try
            {
                int remaining=(int)Math.Max(0L,(long)timeout-clock.ElapsedMilliseconds);
                Monitor.TryEnter(mutex,remaining,ref taken);
                if (!taken) { status="Timeout";return false; }
                if (!ReferenceEquals(mutex,SandboxAccess.GetAiApiMutex()) || !InScope())
                { status="Stale";return false; }
            }
            finally { if (taken)Monitor.Exit(mutex); }
            status="Completed";
            return true;
        }
    }
}
