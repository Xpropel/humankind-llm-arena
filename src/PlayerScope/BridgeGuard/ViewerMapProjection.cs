#nullable disable
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>Rules for turning a current world tile into an individual player's observation.</summary>
    public static class ViewerMapProjection
    {
        // The exploration set comes from the whole seat map, never a cropped display window.
        // Physical river flow survives fog. Unexplored neighbors only have geometry.
        public static bool SafeTerrainEdges(EmpireCompleteHumanView view, System.Collections.Generic.ISet<int> explored,
            bool rejectDebug)
        {
            if (view?.Map?.ExploredHexTiles == null || view.Meta == null || view.Meta.WorldWidth <= 0 ||
                explored == null) return false;
            var live=new System.Collections.Generic.HashSet<int>();
            foreach (var cell in view.Map.ExploredHexTiles)
                if (cell?.VisibilityState=="LiveVisible")live.Add(cell.TileIndex);
            int width = view.Meta.WorldWidth;
            foreach (var source in view.Map.ExploredHexTiles)
            {
                if (source?.Neighbors == null) return false;
                bool downstream = false;
                foreach (var edge in source.Neighbors)
                {
                    if (edge == null || edge.TileIndex < 0 || edge.TileIndex >= view.Map.TotalWorldTiles ||
                        edge.TileIndex == source.TileIndex || edge.Column != edge.TileIndex % width ||
                        edge.Row != edge.TileIndex / width) return false;
                    if (edge.VisibleRoadTypes!=null && (source.VisibilityState!="LiveVisible" ||
                        !live.Contains(edge.TileIndex) || !explored.Contains(edge.TileIndex) ||
                        string.IsNullOrWhiteSpace(edge.Direction) ||
                        System.Array.Exists(edge.VisibleRoadTypes,string.IsNullOrWhiteSpace)))return false;
                    if (edge.CrossesRiver.HasValue || edge.RiverDownstreamMask.HasValue ||
                        (rejectDebug && edge.IsExploitable.HasValue)) return false;
                    if (!explored.Contains(edge.TileIndex) && (edge.HasRidge.HasValue ||
                        edge.FlowsToNeighbour.HasValue || edge.IsExploitable.HasValue)) return false;
                    if (edge.FlowsToNeighbour.HasValue && (!source.HasRiver ||
                        string.IsNullOrWhiteSpace(edge.Direction))) return false;
                    if (edge.FlowsToNeighbour != true) continue;
                    if (downstream) return false;
                    downstream = true;
                }
            }
            return true;
        }

        public static bool CanSeeImprovements(int viewerIndex, int? ownerIndex, bool liveVisible)
        {
            return viewerIndex >= 0 && (liveVisible || BridgeViewerSafetyRules.IsEntityOwnedByViewer(viewerIndex, ownerIndex));
        }

        // The border colour and claim are independent observations. The empire index
        // on a global territory row is only a lookup key until this seat knows the owner.
        /// <summary>@native-sentinel Returns -1 strictly for positively unclaimed territories; null means unknown/unidentified (verified by MapIdentity17Tests).</summary>
        [NativeSentinel("Returns -1 strictly for positively unclaimed territories; null means unknown/unidentified.")]
        public static int? ObservedOwner(bool? claimed, int? index, bool identified)
        {
            if (claimed == false) return -1;
            if (claimed != true || !identified || !(index is int id) || id < 0 || id == byte.MaxValue)
                return null;
            return id;
        }

        public static bool KnowsOwner(EmpireCompleteHumanView view, int id)
        {
            if (id < 0 || id == byte.MaxValue || view?.Meta == null) return false;
            return DiplomaticViewerRules.KnowsMajor(view.Meta, id) ||
                (id >= view.Meta.NumberOfMajorEmpires &&
                 view.Diplomacy?.KnownMinorFactions?.Exists(row => row != null && row.MinorEmpireIndex == id) == true);
        }

        // The global culture table can resolve an identity through land the viewer has never
        // explored. A public border tint does not identify a different, unmet cultural influencer.
        public static void RestrictTerritoryContacts(TurnMetaAndVictoryState viewer, TerritoryCompleteState territory)
        {
            if (!DiplomaticViewerRules.KnowsMajor(viewer, territory.DominantCultureEmpireIndex))
            {
                territory.DominantCultureEmpireIndex = -1;
                territory.DominantCultureBeliefIndex = -1;
            }
            territory.DemilitarizedByEmpireIndex = DiplomaticViewerRules.KnownMajorOrUnknown(
                viewer, territory.DemilitarizedByEmpireIndex);
            // Retain the independently visible patrol flag. Suppress the whole identity mask if
            // even one participant is unknown, avoiding a false census of the parties involved.
            if (!(territory.PatrolledByEmpireBits is int mask)) return;
            uint bits = unchecked((uint)mask);
            for (int i = 0; bits != 0; i++, bits >>= 1)
            {
                if ((bits & 1) == 0 || DiplomaticViewerRules.KnowsMajor(viewer, i)) continue;
                territory.PatrolledByEmpireBits = null;
                break;
            }
        }

        /// <summary>
        /// Decide once for the whole observation, independently of the presence
        /// of a river or an unrevealed resource at any particular position.
        /// </summary>
        public static bool CanProjectTileYields(int terrainCount, int terrainGains, int poiCount, int poiGains, bool hasRiverTable)
        {
            return terrainCount>0 && terrainGains>=terrainCount && poiCount>0 && poiGains>=poiCount && hasRiverTable;
        }

        /// <summary>
        /// Public battle information and visible units are separate from each participant's
        /// own legal orders. A bystander cannot inspect either main army by a global ID.
        /// </summary>
        public static void LimitBattleActions(BattleCompleteState battle, int viewerIndex)
        {
            bool attacker = BridgeViewerSafetyRules.IsEntityOwnedByViewer(viewerIndex, battle.AttackerEmpireIndex);
            bool defender = BridgeViewerSafetyRules.IsEntityOwnedByViewer(viewerIndex, battle.DefenderEmpireIndex);
            if (!attacker) battle.AttackerRetreatFailures = string.Empty;
            if (!defender) battle.DefenderRetreatFailures = string.Empty;
            if (attacker || defender) return;

            battle.AttackerMainArmyGuid = 0;
            battle.DefenderMainArmyGuid = 0;
            battle.AttackerConfirmationReady = null;
            battle.DefenderConfirmationReady = null;
            battle.CanHumanInstantResolve = null;
        }

        /// <summary>
        /// An explored tile still has known terrain. The live AI snapshot, however, updates both
        /// MovingOnRoad and MovementCost whenever a district is built under fog. Suppress the cost
        /// for every fogged tile, including those without a road. Zero is a real cost.
        /// </summary>
        public static void HideUnobservedImprovements(HexTileCompleteState tile, string terrainFlags)
        {
            tile.DistrictName = string.Empty;
            tile.BorderDistance = -1;
            tile.MovementCost = null;
            // The Bridge passes the native enum with improvement bits removed.
            // Never parse localized, composite or numeric flag strings here.
            tile.NodeFlags = terrainFlags;
        }
    }
}
