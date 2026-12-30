using System;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Publish the last observed turn, frame and capture time together.
    // A preview can advance simulation without publishing a player view.
    // Health therefore describes a publication, never a preview result.
    public static class PublishedClock
    {
        public static void CopyTo(BridgeHealthDto target,bool published,int turn,int frame,DateTimeOffset captured,
            int cacheTurn,int cacheFrame,int seats)
        {
            if (target==null)throw new ArgumentNullException(nameof(target));
            bool known=published && turn>=0 && frame>=0 && captured!=DateTimeOffset.MinValue;
            target.IsInGame=published;
            target.Turn=known?(int?)turn:null;
            target.SandboxFrame=known?(int?)frame:null;
            target.LastSnapshotUtc=known?(DateTimeOffset?)captured:null;
            target.CachedEmpireCount=known && cacheTurn==turn && cacheFrame==frame && seats>0 ? seats : 0;
        }
    }
}
