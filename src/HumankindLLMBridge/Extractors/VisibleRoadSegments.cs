using System;
using System.Collections.Generic;
using HarmonyLib;
using HumankindArena.Contracts;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using Game=Amplitude.Mercury.Interop.AI.GameSnapshot;
using Snapshots=Amplitude.Mercury.Interop.AI.Snapshots;
using NativeRoad=Amplitude.Mercury.Terrain.RoadData;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // ForwardVisiblityToEmpireTileTransit copies a global table. A seat
        // index alone does NOT scope its values. Project each native direction
        // only after BOTH endpoint cells have passed this viewer's live gate.
        private static void ReadVisibleRoads(EmpireCompleteHumanView v,Game game,int seat)
        {
            if (v?.Map?.HexTilesIncluded!=true || seat<0 || v.Meta?.EmpireIndex!=seat || game==null)return;
            var pending=new List<(HexNeighborEdgeDto Edge,string[] Types)>();
            try
            {
                var owner=SandboxAccess.TryGetSimMajorEmpire(seat);
                if (owner==null || LateWarTelemetryExtractor.ReadEmpireIndex(owner)!=seat)return;
                var field=AccessTools.Field(owner.GetType(),"TransitTileInfo");
                if (!(field?.GetValue(owner) is ArrayWithFrame<TransitTileInfo> table) ||
                    table.Data==null || table.Length!=v.Map.TotalWorldTiles || table.Data.Length<table.Length)return;
                bool Current()=>ReferenceEquals(Snapshots.Game,game) && game.SandboxFrame==v.Meta.SandboxFrame &&
                    game.Turn==v.Meta.Turn && ReferenceEquals(owner,SandboxAccess.TryGetSimMajorEmpire(seat)) &&
                    LateWarTelemetryExtractor.ReadEmpireIndex(owner)==seat &&
                    field.GetValue(owner) is ArrayWithFrame<TransitTileInfo> again && again.Frame==table.Frame &&
                    again.Length==table.Length && ReferenceEquals(again.Data,table.Data);
                if (!Current())return;
                var visible=new HashSet<int>();
                foreach (var cell in v.Map.ExploredHexTiles)
                    if (cell?.VisibilityState=="LiveVisible" && cell.TileIndex>=0 && cell.TileIndex<table.Length &&
                        game.IsPositionVisibleFor(cell.TileIndex,seat))visible.Add(cell.TileIndex);
                var kinds=(NativeRoad.RoadTypeEnum[])Enum.GetValues(typeof(NativeRoad.RoadTypeEnum));
                foreach (var cell in v.Map.ExploredHexTiles)
                {
                    if (cell?.Neighbors==null || !visible.Contains(cell.TileIndex))continue;
                    int packed=table.Data[cell.TileIndex].RoadData;
                    if (packed<0)continue;
                    foreach (var edge in cell.Neighbors)
                    {
                        if (edge==null || string.IsNullOrEmpty(edge.Direction) || !visible.Contains(edge.TileIndex))continue;
                        var direction=WorldPosition.GetDirectionToTileIndex(cell.TileIndex,edge.TileIndex);
                        if ((uint)direction>=sizeof(int)*8 || direction.ToString()!=edge.Direction ||
                            WorldPosition.GetTileIndexNeighbour(cell.TileIndex,direction)!=edge.TileIndex)continue;
                        int bit=1<<(int)direction;
                        List<string> names=null;
                        foreach (var kind in kinds)
                        {
                            if (kind==NativeRoad.RoadTypeEnum.InitialRoad || (NativeRoad.GetRoadMask(packed,kind)&bit)==0)continue;
                            (names??(names=new List<string>())).Add(kind.ToString());
                        }
                        pending.Add((edge,names?.ToArray()??Array.Empty<string>()));
                    }
                }
                if (!Current())return;
                foreach (var entry in pending)entry.Edge.VisibleRoadTypes=entry.Types;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* Optional overlay absent, never infer a road from movement cost. */ }
        }
    }
}
