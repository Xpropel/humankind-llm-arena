#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class PlacementIdentity
    {

        public static PlacementScope For(TurnMetaAndVictoryState meta,SettlementCompleteState city) =>
            new PlacementScope
            {
                Game=meta.GameId,Load=meta.LoadId,Seat=meta.EmpireIndex,Turn=meta.Turn,Frame=meta.SandboxFrame,
                Queue=city.ConstructionQueue.Select(q=>q.ConstructionId).ToArray(),
                QueueSites=city.ConstructionQueue.Select(q=>q.TargetTileIndex).ToArray()
            };

        public static bool Valid(this PlacementScope source, int seat) => seat>=0 && source.Seat==seat && source.Turn>=0 && source.Frame>=0 &&
            !string.IsNullOrWhiteSpace(source.Game) && !string.IsNullOrWhiteSpace(source.Load) &&
            source.Queue!=null && source.QueueSites!=null && source.Queue.Length==source.QueueSites.Length &&
            !source.Queue.Contains(0UL) && source.Queue.Distinct().Count()==source.Queue.Length;

        public static bool Same(this PlacementScope source, PlacementScope other) => other!=null && source.Valid(source.Seat) && other.Valid(source.Seat) &&
            source.Seat==other.Seat && source.Turn==other.Turn && source.Frame==other.Frame && source.Load==other.Load && source.Game==other.Game &&
            source.Queue.SequenceEqual(other.Queue) && source.QueueSites.SequenceEqual(other.QueueSites);
    }

    public static class BoroughLayoutExtensions
    {
        // A definition might have no borough rule or not be part of this preview.
        // Do not treat an absent entry as permission.
        public static bool? Needs(this BoroughLayout source, string name) => source.NeedsExtension.Contains(name)?true:
            source.Unrestricted.Contains(name)?(bool?)false:null;
    }
}
