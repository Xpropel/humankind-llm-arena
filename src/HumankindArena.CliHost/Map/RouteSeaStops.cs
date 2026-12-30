#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

internal static class RouteSeaStops
{
    // Called only for a complete, currently visible native path. Keep step lines intact for RouteReading.
    internal static string Format(EmpireCompleteHumanView v, ArmyCompleteState army, RoutePreviewResponseDto path)
    {
        if (v?.Meta is not { IsAlive:true, WorldSeed:null, SeatObservationSequence:>0, EmpireIndex:>=0, Turn:>0,
                WorldWidth:>0, WorldHeight:>0, SandboxFrame:>=0 } m || m.CapturedAtUtc==default ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections is not { Count:0 } || army==null || !ReferenceEquals(FieldIdentity.Army(v,army.ArmyGuid),army) ||
            path is not { Succeeded:true, TerrainOnly:false, TruncatedByUnexplored:false, RequestStatus:"Completed",
                PathResultStatus:"Success", AStarResultStatus:"Success", UnexploredBoundaryTileIndex:<0,
                EffectiveOptions:{ MaxTurns:>0, ForcedPenultimateTile:null }, Steps:{ Count:>0 }, TurnsRequired:>0 } ||
            path.ViewerEmpireIndex!=m.EmpireIndex || path.ArmyGuid!=army.ArmyGuid || path.LoadId!=m.LoadId || path.Turn!=m.Turn ||
            path.OriginTileIndex!=army.TileIndex || path.TargetTileIndex==army.TileIndex ||
            path.TotalSteps!=path.Steps.Count || path.StepTileIndices?.Count!=path.TotalSteps ||
            path.StepTileIndices[^1]!=path.TargetTileIndex || path.Steps[^1]?.TurnIndex!=path.TurnsRequired ||
            (long)m.Turn+path.TurnsRequired-1>int.MaxValue || !RouteDisclosure.CurrentCell(v,army.TileIndex) ||
            army.Column!=army.TileIndex%m.WorldWidth || army.Row!=army.TileIndex/m.WorldWidth) return "";

        var origin=FieldIdentity.Visible(v,army.TileIndex);
        if (origin?.VisibleArmyGuid!=army.ArmyGuid) return "";
        var seen=new HashSet<int>{army.TileIndex};
        bool sea=Depth(origin)=="DeepWater", incomplete=false, gap=false;
        int previous=0, transit=0;
        var ends=new List<string>();
        for(int i=0;i<path.Steps.Count;i++)
        {
            var s=path.Steps[i];
            if (!RouteDisclosure.PublicStep(s) || s.StepIndex!=i || path.StepTileIndices[i]!=s.TileIndex ||
                !seen.Add(s.TileIndex) || !RouteDisclosure.CurrentCell(v,s.TileIndex) ||
                s.Column!=s.TileIndex%m.WorldWidth || s.Row!=s.TileIndex/m.WorldWidth ||
                s.TurnIndex<1 || s.TurnIndex<previous) return "";
            if ((long)s.TurnIndex>previous+1L) gap=true;
            previous=s.TurnIndex;

            var h=FieldIdentity.Visible(v,s.TileIndex);
            string depth=Depth(h);
            bool deep=depth=="DeepWater";
            bool? flag=s.DestinationFlags?.Split('|').Contains("DeepSea",StringComparer.Ordinal);
            sea |= deep || flag==true || h.TerrainType=="TerrainType_Ocean" || h.MovementType=="DeepWater";
            incomplete |= depth.Length==0 || (flag.HasValue && flag.Value!=deep);

            bool final=i==path.Steps.Count-1;
            if (!final && path.Steps[i+1]?.TurnIndex==s.TurnIndex)
            {
                if (deep) transit++;
                continue;
            }
            ends.Add($"T{s.TurnIndex} ({s.Column},{s.Row}) {depth}"+(final?" (destination)":""));
        }
        if (!sea) return "";
        if (incomplete) return "Sea route breakdown incomplete. Visible depth data are missing or inconsistent.";
        return "Visible terrain at the last projected step of each path turn · "+string.Join(" | ",ends)+
            (transit==0?".":transit==1?". One earlier step crosses deep water.":$". {transit} earlier steps cross deep water.")+
            (gap?" Missing step indices leave some turns without a projected position.":"")+
            (army.CanLostAtSea?" Lost-at-sea risk depends on actual turn-end position and unit status.":"")+
            " Check actual stops after moving.";
    }

    private static string Depth(HexTileCompleteState h) => (h.IsWater,h.MovementType,h.TerrainType) switch
    {
        (true,"DeepWater","TerrainType_Ocean")=>"DeepWater",
        (true,"ShallowWater","TerrainType_CoastalWater" or "TerrainType_Lake")=>"ShallowWater",
        (false,"Ground",not (null or "" or "TerrainType_Ocean" or "TerrainType_CoastalWater" or "TerrainType_Lake"))=>"land",
        _=>""
    };
}
