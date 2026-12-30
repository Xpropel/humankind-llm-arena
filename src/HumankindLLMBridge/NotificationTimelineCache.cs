using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    // The load key changes even when the same saved GameId is reloaded at the same turn.
    internal static class NotificationTimelineCache
    {
        private static readonly ViewerNotificationTimeline Timeline = new ViewerNotificationTimeline();
        private static readonly object Gate = new object();
        private static string current;
        private static readonly HashSet<(int Viewer,ulong Id,int Tile)> OwnedCities =
            new HashSet<(int,ulong,int)>();

        internal static void ObserveCities(string load,EmpireCompleteHumanView view)
        {
            if (string.IsNullOrEmpty(load) || view.Meta.EmpireIndex<0)return;
            lock (Gate)
            {
                if (current!=load)
                {
                    OwnedCities.Clear();
                    Timeline.ResetGame(load);
                    current=load;
                }
                if (view.Settlements==null)return;
                foreach (var s in view.Settlements)
                    if (s!=null && s.SettlementGuid!=0 && s.TileIndex>=0)
                        OwnedCities.Add((view.Meta.EmpireIndex,s.SettlementGuid,s.TileIndex));
            }
        }

        internal static bool WasOwnCity(string load,int viewer,ulong id,int tile)
        {
            lock(Gate)return current==load && OwnedCities.Contains((viewer,id,tile));
        }

        internal static int? GetFirstSeenTurn(string load,int viewer,int id,int turn)
        {
            if (string.IsNullOrEmpty(load) || viewer<0 || id<0 || turn<0)return null;
            lock(Gate)return current==load ? (int?)Timeline.GetFirstSeenTurn(load,viewer,id,turn) : null;
        }
    }
}
