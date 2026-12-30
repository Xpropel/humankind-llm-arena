using System;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static int? ReadTurnCount(int n) => n >= 0 && n != int.MaxValue ? (int?)n : null;

        private static bool TryReadArmyPosition(AIWorldSnapshot world, int tile, out WorldPosition position)
        {
            position = default;
            if (world?.Tiles == null || tile < 0 || tile >= world.Tiles.Length) return false;
            position = world.Tiles[tile].WorldPosition;
            return position.IsWorldPositionValid() && position.ToTileIndex() == tile;
        }

        private static string ReadFormationName(EntityNameInfo name)
        {
            try
            {
                string full = name.GetFullName();
                if (!string.IsNullOrWhiteSpace(full)) return full;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* Localization may be unavailable during loading. */ }
            try { return name.GetValidUserDefinedNameOrNull(); }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        // The roster is already reduced to this player's visible targets. A distance
        // and empire-level authorization say nothing about the legality of a given move.
        private static void ReadVisibleArmyRelations(EmpireCompleteHumanView view)
        {
            ViewerArmyProjection.ReadMarkerDistances(view,WorldPosition.GetTileIndexDistance);
            foreach (var target in view.Military.VisibleForeignArmies)
            {
                var relation = view.Diplomacy?.MajorRelations?.Find(row => row.OtherEmpireIndex == target.OwnerEmpireIndex);
                if (relation != null) target.IsAtWarWithViewer = relation.IsAtWar;
                int? nearest = null;
                bool adjacent = false;
                try
                {
                    foreach (var own in view.Military.OwnArmies)
                    {
                        if (own == null || own.OwnerEmpireIndex != view.Meta.EmpireIndex || own.TileIndex < 0) continue;
                        int distance = WorldPosition.GetTileIndexDistance(own.TileIndex, target.TileIndex);
                        if (distance < 0 || distance == int.MaxValue) continue;
                        if (!nearest.HasValue || distance < nearest.Value) nearest = distance;
                        if (distance == 1) adjacent = true;
                    }
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); continue; }
                if (!nearest.HasValue) continue;
                target.MinDistanceToOwnArmy = nearest;
                target.IsAdjacentToViewerArmy = adjacent;
            }
        }
    }
}
