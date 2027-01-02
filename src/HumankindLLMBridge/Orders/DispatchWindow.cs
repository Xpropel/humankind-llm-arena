#nullable disable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;

namespace HumankindLLMBridge
{
    // This is only the read lock before dispatch. No order, ticket or player page
    // is created here. The caller owns the finally block even on a late acquisition.
    internal static class CityOwnershipWait
    {
        internal const int BudgetMs=5000, SliceMs=100;
        private const int MaxSlices=(BudgetMs-1200)/SliceMs;
        internal delegate void Acquire(object mutex,int timeout,ref bool taken);

        // Match the ordinary host forms. Reviewed deposits, aliases and other
        // operations keep their existing wait and their own validation paths.
        internal static bool Candidate(string action,IDictionary<string,string> args)
        {
            if (action=="adjust_workplace_population")return WorkerTransfer(args);
            bool buy=action=="buyout_available_construction";
            if ((!buy && action!="enqueue_construction") || args==null ||
                (args.Count!=3 && args.Count!=4))return false;
            string option=buy ? "currency" : "atTop";
            foreach (string field in args.Keys)
                if (field!="settlementGuid" && field!="constructibleName" && field!="tileIndex" && field!=option)
                    return false;
            if (!args.TryGetValue("settlementGuid",out var text) ||
                !ulong.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
                id==0 || id.ToString(CultureInfo.InvariantCulture)!=text ||
                !args.TryGetValue("constructibleName",out var item) || string.IsNullOrWhiteSpace(item) ||
                !args.TryGetValue(option,out var value))return false;
            if (args.Count==4 && (!args.TryGetValue("tileIndex",out var raw) ||
                !int.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out int tile) ||
                tile.ToString(CultureInfo.InvariantCulture)!=raw))return false;
            return buy ? value=="Money" || value=="Population" || value=="Influence" :
                value=="true" || value=="false";
        }

        // The wire dictionary ignores case. Inspect the original keys as well as the
        // values so only the four fields produced by the worker translator qualify.
        private static bool WorkerTransfer(IDictionary<string,string> args)
        {
            if (args==null || args.Count!=4)return false;
            foreach (string key in args.Keys)
                if (key!="settlementGuid" && key!="workplace" && key!="toWorkplace" && key!="delta")return false;
            bool Job(string name)=>name=="Food" || name=="Industry" || name=="Money" || name=="Science";
            var inv=CultureInfo.InvariantCulture;
            return args.TryGetValue("settlementGuid",out var text) &&
                ulong.TryParse(text,NumberStyles.None,inv,out var id) && id>0 && id.ToString(inv)==text &&
                args.TryGetValue("delta",out var raw) && int.TryParse(raw,NumberStyles.None,inv,out var delta) &&
                delta>0 && delta.ToString(inv)==raw &&
                args.TryGetValue("workplace",out var from) && args.TryGetValue("toWorkplace",out var to) &&
                from!=to && Job(from) && Job(to);
        }

        // Under the caller's city lock, match the selected GUID before testing
        // the owner and status. A stale duplicate must invalidate the selection.
        internal static bool UniqueWorkerCity<T>(T[] rows,int seat,ulong selected,
            Func<T,ulong> guid,Func<T,int?> owner,Func<T,bool> isCity) where T:class
        {
            if (rows==null || seat<0 || selected==0)return false;
            bool matched=false;
            foreach (var row in rows)
            {
                if (row==null || guid(row)!=selected)continue;
                if (matched || owner(row)!=seat || !isCity(row))return false;
                matched=true;
            }
            return matched;
        }

        // Only after the original 1200 ms attempt reported contention. Charge
        // elapsed queue time and that attempt against the same monotonic deadline.
        internal static bool Extend(object mutex,Func<object> currentMutex,Func<bool> current,
            Func<long> milliseconds,Acquire enter,ref bool taken)
        {
            if (taken || mutex==null || Monitor.IsEntered(mutex) || currentMutex==null ||
                current==null || milliseconds==null || enter==null)return false;
            long previous=0;
            for (int n=0;n<MaxSlices;n++)
            {
                if (!current() || !ReferenceEquals(mutex,currentMutex()))return false;
                long now=milliseconds();
                if (now<previous || now>=BudgetMs)return false;
                previous=now;
                enter(mutex,Math.Min(SliceMs,BudgetMs-(int)now),ref taken);
                if (!taken)continue;
                if (!Monitor.IsEntered(mutex) || !current() || !ReferenceEquals(mutex,currentMutex()))return false;
                long end=milliseconds();
                return end>=now && end<BudgetMs;
            }
            return false;
        }
    }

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

    // Immutable values for the two destination-less army orders. This is
    // local to one dispatch window. No snapshot reference crosses the lock.
    internal sealed class RouteDispatchSelection
    {
        internal sealed class Army
        {
            internal readonly int Origin, Destination;
            private readonly HashSet<ulong> units;
            internal int Count => units.Count;

            internal Army(int origin, int destination, ulong[] members)
            {
                Origin=origin;
                Destination=destination;
                units=new HashSet<ulong>(members);
            }

            internal bool Matches(Army other) => other!=null && Origin==other.Origin &&
                Destination==other.Destination && units.SetEquals(other.units);
            internal bool HasRoster(ICollection<ulong> live) => live!=null && live.Count==Count && units.SetEquals(live);
        }

        private readonly Dictionary<ulong,Army> armies=new Dictionary<ulong,Army>();
        private readonly int seat, turn, frame, tiles;
        private readonly ulong empire;
        private readonly bool group;

        private RouteDispatchSelection(int viewer,int when,ulong owner,int stamp,int size,bool resume)
        {
            seat=viewer; turn=when; empire=owner; frame=stamp; tiles=size; group=resume;
        }

        // A cancellation selects one army, even if a different army can continue.
        // Continuation selects the entire eligible group and supplies each origin.
        internal static RouteDispatchSelection Capture(int viewer,int when,ulong owner,int stamp,int size,
            ulong[] requested,int[] origins,
            IEnumerable<(int Seat,ulong Id,int At,int Goal,ulong[] Units)> rows)
        {
            if(viewer<0 || when<0 || owner==0 || stamp<0 || size<=0 || rows==null ||
                requested==null || requested.Length==0 ||
                (origins==null ? requested.Length!=1 : origins.Length!=requested.Length))return null;
            var result=new RouteDispatchSelection(viewer,when,owner,stamp,size,origins!=null);
            var indices=new Dictionary<ulong,int>();
            for(int i=0;i<requested.Length;i++)
            {
                if(requested[i]==0 || indices.ContainsKey(requested[i]))return null;
                indices.Add(requested[i],i);
            }
            var units=new HashSet<ulong>();
            foreach(var row in rows)
            {
                if(row.Seat!=viewer || !indices.TryGetValue(row.Id,out int i) || result.armies.ContainsKey(row.Id) ||
                    row.At<0 || row.At>=size || row.Goal<0 || row.Goal>=size || row.Units==null || row.Units.Length==0 ||
                    (origins!=null && origins[i]!=row.At))return null;
                foreach(ulong member in row.Units)
                    if(member==0 || !units.Add(member))return null;
                result.armies.Add(row.Id,new Army(row.At,row.Goal,row.Units));
            }
            return result.armies.Count==requested.Length ? result : null;
        }

        internal bool Matches(RouteDispatchSelection other)
        {
            if(other==null || other.seat!=seat || other.empire!=empire || other.turn!=turn ||
                other.frame<frame || other.tiles!=tiles || other.group!=group || other.armies.Count!=armies.Count)return false;
            foreach(var row in armies)
                if(!other.armies.TryGetValue(row.Key,out var now) || !row.Value.Matches(now))return false;
            return true;
        }

        // One pass over allocated player rows, with a new set on every attempt.
        // Cancellation requires an active route, not the ability to continue it.
        internal bool Observe(HashSet<ulong> seen,ulong id,int origin,int count,bool active,bool further)
        {
            if(!armies.TryGetValue(id,out var army))return !group || !active || !further;
            return active && (!group || further) && origin==army.Origin && count==army.Count && seen.Add(id);
        }

        internal bool Complete(HashSet<ulong> seen) => seen.Count==armies.Count && seen.SetEquals(armies.Keys);

        internal bool HasRoster(ulong id,int origin,ICollection<ulong> live) =>
            armies.TryGetValue(id,out var army) && army.Origin==origin && army.HasRoster(live);
    }

    // Only the authenticated end_turn path uses this decision. Ordinary native
    // orders and the already posted ticket have separate identity checks.
    internal enum ReadyLifeMode { Unbound, Ordinary, Manual, Busy }

    internal static class ManualReadyCheck
    {
        internal static ReadyLifeMode Mode(bool manualSeat,bool reserved,int turn,int? tracked,
            string key,string heldLoad,string tacticalLoad)
        {
            if (!manualSeat)return ReadyLifeMode.Ordinary;
            return reserved && turn>=0 && tracked==turn && !string.IsNullOrEmpty(key) &&
                heldLoad==key && tacticalLoad==key ? ReadyLifeMode.Manual : ReadyLifeMode.Unbound;
        }

        internal static string Gate(ReadyLifeMode request,ReadyLifeMode now)
        {
            if (request!=ReadyLifeMode.Manual && request!=ReadyLifeMode.Ordinary)return "SnapshotUnavailable";
            if (now==ReadyLifeMode.Busy)return "SnapshotBusy";
            return request==now ? null : "SnapshotUnavailable";
        }

        // Roster order is not seat identity. Missing and ambiguous observations
        // must not be mistaken for either a live seat or a proven elimination.
        internal static string Life<T>(T[] rows,int seat,Func<T,int> index,Func<T,bool?> alive) where T:class
        {
            if (rows==null || seat<0 || seat>=rows.Length)return "SnapshotUnavailable";
            T selected=null;
            foreach (var row in rows)
            {
                if (row==null || index(row)!=seat)continue;
                if (selected!=null)return "SnapshotUnavailable";
                selected=row;
            }
            if (selected==null)return "SnapshotUnavailable";
            bool? living=alive(selected);
            if (!living.HasValue)return "SnapshotUnavailable";
            return living.Value ? null : "PlayerTurnUnavailable";
        }
    }
}
