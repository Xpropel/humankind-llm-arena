#nullable disable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    // A synchronization pass can replace the battle data without advancing the frame.
    internal readonly struct ObserverClock
    {
        private readonly object game, world, battle;
        private readonly int? turn, frame, live;
        private readonly long pass, epoch;
        internal ObserverClock(object game, object world, object battle, int? turn, int? frame, long pass, long epoch, int? live)
        {
            this.live=live; this.game=game; this.world=world; this.battle=battle;
            this.turn=turn; this.frame=frame; this.pass=pass; this.epoch=epoch;
        }
        internal bool SameSample(ObserverClock now) =>
            game!=null && world!=null && turn>=0 && frame>=0 && turn==now.turn && frame==now.frame &&
            live==now.live && pass==now.pass && epoch==now.epoch && ReferenceEquals(game,now.game) &&
            ReferenceEquals(world,now.world) && ReferenceEquals(battle,now.battle);

        internal bool Covers(GameOverviewDto header, Dictionary<int,EmpireCompleteHumanView> seats)
        {
            if (header?.MajorEmpires==null || !header.IsInGame || seats==null || seats.Count==0 || header.Turn!=turn ||
                header.CapturedAtUtc==default || header.SandboxFrame!=frame || header.MajorEmpires.Count!=seats.Count) return false;
            var seen = new HashSet<int>();
            foreach (var row in header.MajorEmpires)
                if (row==null || !seen.Add(row.EmpireIndex) || !seats.TryGetValue(row.EmpireIndex,out var view) || view?.Meta==null ||
                    view.Meta.EmpireIndex!=row.EmpireIndex || view.Meta.GameId!=header.GameId ||
                    view.Meta.LoadId!=header.LoadId || view.Meta.Turn!=turn || view.Meta.SandboxFrame!=frame ||
                    view.Meta.CapturedAtUtc!=header.CapturedAtUtc) return false;
            return true;
        }
        internal static SpectatorGodViewDto Cached(bool hexes, SpectatorGodViewDto latest, SpectatorGodViewDto full) =>
            hexes && latest?.HexTilesIncluded==false && full?.HexTilesIncluded==true && !string.IsNullOrEmpty(latest.Overview?.LoadId) &&
            latest.Overview.LoadId==full.Overview?.LoadId && latest.Overview.GameId==full.Overview.GameId ? full : latest;
    }
    // Immutable references from the last accepted capture, for the simulation
    // thread's participant recheck only. No request or API can read this index.
    // An order invalidates the HTTP cache before a new capture is available.
    // Keep the candidate during that gap, never its authority to wait.
    internal sealed class BattleWaitPublication
    {
        private readonly struct SeatEntry
        {
            internal readonly int Frame;
            internal readonly EmpireCompleteHumanView View;
            internal SeatEntry(int frame,EmpireCompleteHumanView view)
            {
                Frame=frame;
                View=view;
            }
        }
        private readonly HumankindArena.PlayerScope.MatchSnapshotLifetime owner;
        private readonly Dictionary<int,SeatEntry> seats;
        private readonly int turn;

        internal BattleWaitPublication(HumankindArena.PlayerScope.MatchSnapshotLifetime scope,
            int turn,int frame,Dictionary<int,EmpireCompleteHumanView> accepted)
        {
            owner=scope;
            this.turn=turn;
            seats=new Dictionary<int,SeatEntry>(accepted != null ? accepted.Count : 0);
            if (accepted != null)
            {
                foreach (var kv in accepted)
                    seats[kv.Key]=new SeatEntry(frame,kv.Value);
            }
        }
        private BattleWaitPublication(HumankindArena.PlayerScope.MatchSnapshotLifetime scope,
            int turn,Dictionary<int,SeatEntry> copiedSeats)
        {
            owner=scope;
            this.turn=turn;
            seats=copiedSeats;
        }

        internal BattleWaitPublication WithSeat(HumankindArena.PlayerScope.MatchSnapshotLifetime scope,
            int turn,int frame,int seat,EmpireCompleteHumanView view)
        {
            if (scope==null || scope.Closed || seat<0 || view?.Meta==null) return this;
            var m=view.Meta;
            if (m.EmpireIndex!=seat || m.Turn!=turn || m.SandboxFrame!=frame ||
                m.GameId!=scope.GameId || m.LoadId!=scope.LoadId) return this;

            Dictionary<int,SeatEntry> next;
            if (owner==scope && this.turn==turn)
            {
                if (seats.TryGetValue(seat,out var existing) && frame<existing.Frame)
                    return this;
                next=new Dictionary<int,SeatEntry>(seats);
            }
            else
            {
                next=new Dictionary<int,SeatEntry>(1);
            }
            next[seat]=new SeatEntry(frame,view);
            return new BattleWaitPublication(scope,turn,next);
        }

        internal EmpireCompleteHumanView Candidate(HumankindArena.PlayerScope.MatchSnapshotLifetime scope,int seat)
        {
            if (scope==null || scope!=owner || scope.Closed || seat<0 ||
                !seats.TryGetValue(seat,out var entry) || entry.View?.Meta==null)return null;
            var m=entry.View.Meta;
            return m.EmpireIndex==seat && m.Turn==turn && m.SandboxFrame==entry.Frame && m.GameId==scope.GameId &&
                m.LoadId==scope.LoadId && !scope.Closed ? entry.View : null;
        }
    }

    // A player snapshot and its private comparisons have the same lifetime. A caller can
    // retain this envelope across a later publication. Only View can go on the wire.
    internal sealed class PlayerObservation
    {
        private sealed class Identity : IEqualityComparer<object>
        {
            public new bool Equals(object a,object b) => ReferenceEquals(a,b);
            public int GetHashCode(object row) => RuntimeHelpers.GetHashCode(row);
        }

        [ThreadStatic] private static PlayerObservation writing;
        private readonly Dictionary<object,ulong> identities = new Dictionary<object,ulong>(new Identity());
        private readonly Dictionary<object,Tuple<ulong,int,string>> grievanceTerms =
            new Dictionary<object,Tuple<ulong,int,string>>(new Identity());
        internal static void RememberGrievanceTerms(GrievanceDto row,ulong guid,int param,string name)
        {
            if(writing==null || row==null)throw new InvalidOperationException("No active player capture.");
            writing.grievanceTerms.Add(row,Tuple.Create(guid,param,name));
        }
        internal bool MatchesGrievanceTerms(GrievanceDto row,ulong guid,int param,string name)=>
            row!=null && grievanceTerms.TryGetValue(row,out var target) &&
            target.Item1==guid && target.Item2==param && target.Item3==name;

        private static long _nextCaptureSequence;
        internal static long NextSequence() => Interlocked.Increment(ref _nextCaptureSequence);

        private static readonly object SeatSeqLock = new object();
        private static readonly Dictionary<string, long> SeatCaptureSequences = new Dictionary<string, long>(StringComparer.Ordinal);
        internal static long NextSeatSequence(string gameId, string loadId, int empireIndex)
        {
            if (string.IsNullOrEmpty(gameId) || string.IsNullOrEmpty(loadId) || empireIndex < 0)
                return 0;
            string key = gameId + "\0" + loadId + "\0" + empireIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
            lock (SeatSeqLock)
            {
                long next = SeatCaptureSequences.TryGetValue(key, out long prev) ? prev + 1 : 1;
                SeatCaptureSequences[key] = next;
                return next;
            }
        }

        internal EmpireCompleteHumanView View { get; private set; }
        internal long CaptureSequence { get; private set; }

        private PlayerObservation() { }

        internal static PlayerObservation Capture(Func<EmpireCompleteHumanView> read)
        {
            var previous=writing;
            var current=new PlayerObservation();
            current.CaptureSequence=NextSequence();
            try
            {
                writing=current;
                current.View=read();
                if (current.View != null && current.View.Meta != null)
                {
                    if (!current.View.Meta.ObservationSequence.HasValue)
                        current.View.Meta.ObservationSequence = current.CaptureSequence;
                    if (!current.View.Meta.SeatObservationSequence.HasValue)
                    {
                        long seatSeq = NextSeatSequence(current.View.Meta.GameId, current.View.Meta.LoadId, current.View.Meta.EmpireIndex);
                        if (seatSeq > 0)
                            current.View.Meta.SeatObservationSequence = seatSeq;
                    }
                }
                return current;
            }
            finally { writing=previous; }
        }

        // A duplicate object cannot represent two entities in one observation.
        internal static void Remember(object row,ulong id)
        {
            if (writing==null || row==null) throw new InvalidOperationException("No active player capture.");
            writing.identities.Add(row,id);
        }

        internal bool TryRead(object row,out ulong entity)
        {
            entity=0;
            return row!=null && identities.TryGetValue(row,out entity);
        }
    }
}
