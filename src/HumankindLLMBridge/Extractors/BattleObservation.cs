using System.Linq;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    // Equal templates can occupy the same square in successive cursor snapshots.
    // Keep the association on the exact observation object. It is never a DTO field,
    // request parameter, log entry or reusable token in a player's response.
    internal static class BattleObservation
    {
        // Private, bounded operator diagnostics. None of these category counters, requests,
        // entity identifiers or rejection paths are exposed through a player tool.
        private static readonly System.Collections.Generic.Dictionary<string,long> Rejections =
            new System.Collections.Generic.Dictionary<string,long>();

        internal static bool Rejected(string stage)
        {
            long n;
            lock (Rejections)
            {
                Rejections.TryGetValue(stage,out n);
                Rejections[stage]=++n;
            }
            if ((n & (n-1)) == 0) Plugin.Log?.LogInfo($"[Battle cursor] {stage} count={n}");
            return false;
        }

        internal static void Remember(object row, ulong entity)
        {
            if (row != null && entity != 0) PlayerObservation.Remember(row, entity);
        }

        internal static bool Matches(PlayerObservation observation,BattleCellRequest q,ulong entity)
        {
            var view=observation?.View;
            if (view?.Meta?.EmpireIndex!=q.Viewer || view.Meta.Turn!=q.Turn || view.Meta.GameId!=q.GameId ||
                view.Meta.LoadId!=q.LoadId)return false;
            var battle=TacticalGuard.Find(view,q.BattleGuid);
            if (battle?.ViewerTurn?.CurrentTurn!=q.BattleTurn || battle.CurrentRound!=q.Round ||
                battle.BattleState!=q.Phase)return false;
            if (q.To<0 || q.Target=="open")return entity==0;
            if (entity==0)return false;
            object selected;
            if (q.Target.StartsWith("fort:",System.StringComparison.Ordinal))
            {
                var walls=battle.ViewerTurn.VisibleFortifications.Where(w=>w.TileIndex==q.To &&
                    w.HealthRatio>0 && w.Visible(view,battle)).Take(2).ToArray();
                if (walls.Length!=1)return false;
                selected=walls[0];
            }
            else
            {
                var row=TacticalGuard.UnitAt(battle,q.To);
                if (row==null || !row.IsVisibleToViewer)return false;
                if (row.EmpireIndex==q.Viewer)return row.BattleUnitGuid==entity;
                selected=row;
            }
            if (!observation.TryRead(selected,out var contact)) return Rejected("observation.unbound");
            return contact==entity || Rejected("observation.changed");
        }
    }
}
