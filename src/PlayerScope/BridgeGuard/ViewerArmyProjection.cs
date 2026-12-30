#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>
    /// Run once on a fresh per-seat extraction after diplomacy. Only the already filtered and
    /// sanitized military roster can supply targets. A map tile cannot reveal an additional army.
    /// </summary>
    public static class ViewerArmyProjection
    {
        // A report may anchor the same battle at a different visible cell for each participant.
        // Never substitute a hidden center, the opposite army's tile or a candidate join destination.
        public static void ReadMarkerDistances(EmpireCompleteHumanView view, Func<int,int,int> nativeDistance)
        {
            var m=view?.Meta;
            var military=view?.Military;
            if (m==null || m.EmpireIndex<0 || military?.ActiveBattles==null)return;
            foreach (var b in military.ActiveBattles)
            {
                if (b?.Reinforcements==null || b.Reinforcements.Count==0)continue;
                var site=FieldIdentity.Visible(view,b.BattleTileIndex);
                var actor=b.ViewerTurn;
                foreach (var r in b.Reinforcements)
                {
                    if (r==null)continue;
                    r.DistanceToBattle=null;
                    if (nativeDistance==null || site==null || site.Column!=b.BattleColumn || site.Row!=b.BattleRow ||
                        b.IsFinished || b.BattleGuid==0 || actor?.EmpireIndex!=m.EmpireIndex ||
                        actor.OwnContenderVerified!=true || actor.BattleState!=b.BattleState ||
                        !r.OwnCandidate || !r.IsVisibleToViewer || r.EmpireIndex!=m.EmpireIndex)continue;
                    var own=FieldIdentity.Army(view,r.ArmyGuid);
                    var from=FieldIdentity.Visible(view,r.TileIndex);
                    if (own==null || from==null || own.TileIndex!=from.TileIndex || own.Column!=from.Column ||
                        own.Row!=from.Row)continue;
                    try
                    {
                        int distance=nativeDistance(from.TileIndex,site.TileIndex);
                        if (distance>=0 && distance!=int.MaxValue)r.DistanceToBattle=distance;
                    }
                    catch (Exception ex)
                    {
                        // Unavailable geometry must not erase a verified join verdict.
                        System.Diagnostics.Trace.TraceWarning("ViewerArmyProjection.ReadMarkerDistances unavailable: " + ex.GetType().Name);
                    }
                }
            }
        }

        public static void Refresh(EmpireCompleteHumanView view, int viewer)
        {
            var military = view?.Military;
            var foreign = military?.VisibleForeignArmies;
            if (foreign == null) return;
            var meta = view.Meta;
            bool validViewer = viewer >= 0 && meta != null && meta.EmpireIndex == viewer;

            // A compact refresh intentionally omits hexes. Its roster was checked by the Bridge
            // against the current viewer's line of sight and stealth detection in this frame.
            HashSet<int> visible = null;
            if ((foreign.Count > 0 || military.VisibleForeignSquadrons.Count > 0) && view.Map?.HexTilesIncluded == true)
            {
                visible = new HashSet<int>();
                if (view.Map.ExploredHexTiles != null)
                    foreach (var h in view.Map.ExploredHexTiles)
                        if (h != null && (h.VisibilityState == "LiveVisible" || h.VisibilityState == "Visible"))
                            visible.Add(h.TileIndex);
            }

            bool Located(ArmyCompleteState army) =>
                army != null && army.ArmyGuid != 0 && army.TileIndex >= 0 &&
                army.Column >= 0 && army.Column < meta.WorldWidth && army.Row >= 0 && army.Row < meta.WorldHeight &&
                (long)army.Row * meta.WorldWidth + army.Column == army.TileIndex;

            int beforeForeignCount = foreign.Count;
            foreign.RemoveAll(a => !validViewer || !Located(a) || a.OwnerEmpireIndex < 0 ||
                a.OwnerEmpireIndex == viewer || (visible != null && !visible.Contains(a.TileIndex)));
            bool removedAnyForeign = foreign.Count < beforeForeignCount;
            bool LocatedAir(SquadronCompleteState air) =>
                air != null && air.SquadronGuid != 0 && air.TileIndex >= 0 &&
                air.Column >= 0 && air.Column < meta.WorldWidth && air.Row >= 0 && air.Row < meta.WorldHeight &&
                (long)air.Row * meta.WorldWidth + air.Column == air.TileIndex;
            military.VisibleForeignSquadrons.RemoveAll(a => !validViewer || !LocatedAir(a) || a.OwnerEmpireIndex < 0 ||
                a.OwnerEmpireIndex == viewer || (visible != null && !visible.Contains(a.TileIndex)));
            bool upstreamArmiesUnknown = !removedAnyForeign && foreign.Count == 0 &&
                (military.VisibleForeignArmiesTotalCount < 0 || military.VisibleForeignArmyCount < 0);
            bool upstreamUnitsUnknown = !removedAnyForeign && foreign.Count == 0 &&
                (military.ForeignArmyUnitsTotalCount < 0 || upstreamArmiesUnknown);
            military.VisibleForeignArmyCount = military.VisibleForeignArmiesTotalCount = upstreamArmiesUnknown ? -1 : foreign.Count;
            int foreignUnitTotal = 0;
            bool foreignUnitCountComplete = !upstreamUnitsUnknown;
            for (int i = 0; i < foreign.Count; i++)
            {
                var army = foreign[i];
                if (army == null || army.Units == null ||
                    (army.UnitsTotalCount < 0 && army.Units.Count == 0) ||
                    (army.UnitsTotalCount == 0 && army.Units.Count == 0))
                {
                    foreignUnitCountComplete = false;
                    break;
                }
                foreignUnitTotal += army.UnitsTotalCount > 0 ? army.UnitsTotalCount : army.Units.Count;
            }
            military.ForeignArmyUnitsTotalCount = foreignUnitCountComplete ? foreignUnitTotal : -1;

            // Every secondary map handle must resolve to this exact, filtered
            // roster at the same tile. A stale map index cannot add a contact.
            if (view.Map != null)
            {
                var armies = new HashSet<(ulong, int)>();
                var air = new HashSet<(ulong, int)>();
                var byTerritory = new HashSet<(ulong, int)>();
                var ownTiles = new HashSet<int>();
                var foreignByTile = new Dictionary<int, ulong>();
                if (validViewer)
                {
                    foreach (var row in military.OwnArmies.Where(r => r?.OwnerEmpireIndex == viewer))
                    {
                        if (!Located(row)) continue;
                        armies.Add((row.ArmyGuid, row.TileIndex));
                        byTerritory.Add((row.ArmyGuid, row.TerritoryIndex));
                        ownTiles.Add(row.TileIndex);
                    }
                    foreach (var row in foreign)
                    {
                        if (!Located(row)) continue;
                        armies.Add((row.ArmyGuid, row.TileIndex));
                        byTerritory.Add((row.ArmyGuid, row.TerritoryIndex));
                        foreignByTile[row.TileIndex] = foreignByTile.ContainsKey(row.TileIndex) ? 0UL : row.ArmyGuid;
                    }
                    foreach (var row in military.OwnSquadrons.Where(r => r?.OwnerEmpireIndex == viewer)
                        .Concat(military.VisibleForeignSquadrons))
                        if (LocatedAir(row))
                            air.Add((row.SquadronGuid, row.TileIndex));
                }
                if (view.Map.ExploredHexTiles != null)
                    foreach (var hex in view.Map.ExploredHexTiles)
                    {
                        if (hex == null) continue;
                        bool live = hex.VisibilityState == "LiveVisible" || hex.VisibilityState == "Visible";
                        if (!live || !armies.Contains((hex.VisibleArmyGuid, hex.TileIndex))) hex.VisibleArmyGuid = 0;
                        if (live && hex.VisibleArmyGuid == 0 && !ownTiles.Contains(hex.TileIndex) &&
                            foreignByTile.TryGetValue(hex.TileIndex, out ulong uniqueForeignId) && uniqueForeignId != 0UL)
                            hex.VisibleArmyGuid = uniqueForeignId;
                        if (!live || !air.Contains((hex.VisibleSquadronGuid, hex.TileIndex))) hex.VisibleSquadronGuid = 0;
                    }
                if (view.Map.ExploredTerritories != null)
                    foreach (var territory in view.Map.ExploredTerritories)
                        territory?.VisibleArmyGuids?.RemoveAll(id => !byTerritory.Contains((id, territory.TerritoryIndex)));
            }
        }
    }
}
