using System;
using System.Collections.Generic;
using System.Linq;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    // These are ordinary map structures, not hidden spawn locations. Never use
    // SpawnPointMap or search a square that has no independent current sight.
    internal static class VisibleStrikeSites
    {
        private static IEnumerable<(VisibleStrikeSite Site,ulong Entity)> Read(EmpireCompleteHumanView v)
        {
            int me=v.Meta.EmpireIndex;
            var game=AISnapshots.Game;
            var map=AISnapshots.World;
            var trade=AISnapshots.Trade;
            if (me<0 || me>=sizeof(int)*8 || v.Map?.HexTilesIncluded!=true || map?.Tiles==null || game?.Turn!=v.Meta.Turn ||
                game.ExplorationMap==null || game.VisibilityMap==null)yield break;
            bool Visible(int tile)=>tile>=0 && tile<map.Tiles.Length && tile<game.ExplorationMap.Length &&
                tile<game.VisibilityMap.Length && game.IsPositionExploredFor(tile,me) &&
                game.IsPositionVisibleFor(tile,me) && FieldIdentity.Visible(v,tile)!=null;
            if (trade!=null && AccessTools.Field(trade.GetType(),"RoundHouses")?.GetValue(trade) is ArrayWithFrame<RoundHouseInfo> houses &&
                houses.Data!=null && houses.Length<=houses.Data.Length)
            {
                foreach (var area in v.Map.ExploredTerritories)
                {
                    // The map extractor has already withheld facilities in
                    // partially observed foreign territories.
                    int index=area.RoundHouseIndex;
                    if (index<0 || index>=houses.Length)continue;
                    var row=houses.Data[index];
                    if (!row.IsAllocated || row.PoolAllocationIndex!=index || row.GUID==0 ||
                        row.TerritoryIndex!=area.TerritoryIndex || !Visible(row.TileIndex) ||
                        FieldIdentity.Visible(v,row.TileIndex).TerritoryIndex!=area.TerritoryIndex)continue;
                    yield return (new VisibleStrikeSite {Kind="Roundhouse",TileIndex=row.TileIndex},row.GUID);
                }
            }
            if (game.MinorEmpires==null || !(AccessTools.Field(map.GetType(),"SpawnPointInfo")?.GetValue(map)
                is ArrayWithFrame<SpawnPointInfo> points) || points.Data==null || points.Length>points.Data.Length)yield break;
            foreach (var minor in game.MinorEmpires)
            {
                if (minor==null || !minor.IsAlive || (unchecked((uint)minor.MajorEmpireMet)&(1u<<me))==0 ||
                    v.Diplomacy.KnownMinorFactions.Count(m=>m.MinorEmpireIndex==minor.EmpireIndex)!=1)continue;
                int index=minor.SpawnPointIndex;
                if (index<0 || index>=points.Length)continue;
                var row=points.Data[index];
                if (!row.IsAllocated || row.PoolAllocationIndex!=index || row.GUID==0 ||
                    row.EmpireIndex!=minor.EmpireIndex || !Visible(row.TileIndex))continue;
                yield return (new VisibleStrikeSite {Kind="MinorSpawnPoint",TileIndex=row.TileIndex,
                    MinorEmpireIndex=minor.EmpireIndex},row.GUID);
            }
        }

        internal static void Capture(EmpireCompleteHumanView v)
        {
            foreach (var group in Read(v).GroupBy(pair=>pair.Site.TileIndex).OrderBy(g=>g.Key))
            {
                if (group.Count()!=1)continue;
                var row=group.First();
                PlayerObservation.Remember(row.Site,row.Entity);
                v.Military.VisibleStrikeSites.Add(row.Site);
            }
        }

        internal static bool Current(PlayerObservation observation,VisibleStrikeSite site)
        {
            if (site==null || !observation.TryRead(site,out var id))return false;
            return Read(observation.View).Count(x=>x.Entity==id && x.Site.TileIndex==site.TileIndex &&
                x.Site.Kind==site.Kind && x.Site.MinorEmpireIndex==site.MinorEmpireIndex)==1;
        }
    }
}
