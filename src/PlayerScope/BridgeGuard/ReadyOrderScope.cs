#nullable disable
using System.Collections.Generic;

namespace HumankindArena.PlayerScope
{
    // Only the actual in-flight object can carry the bridge's one-command exception.
    // A matching action class, value or seat is not sufficient.
    public static class ReadyOrderScope
    {
        public static bool Blocks<TReady>(object candidate,object inFlight,int target,int? livingSeat,
            ISet<int> controllers,bool enabled,bool hold,bool automated,MatchSnapshotLifetime scope,
            string reservation,string currentGame) where TReady:class =>
            candidate is TReady && !ReferenceEquals(candidate,inFlight) && target>=0 && livingSeat==target &&
            enabled && hold && automated && controllers!=null && controllers.Contains(target) &&
            scope!=null && scope.Matches(currentGame) && scope.CacheKey==reservation;
    }
}
