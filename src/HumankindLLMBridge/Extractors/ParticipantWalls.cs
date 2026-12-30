using System;
using System.Reflection;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    // Match a participant's current tactical sight with a visible district on that
    // player's strategic map. Do not publish an internal identifier or order lock.
    internal static class ParticipantWalls
    {
        private static readonly Type BattleType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Battle");
        private static readonly Type DistrictType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleDistrict");
        private static readonly FieldInfo Arena=AccessTools.Field(BattleType,"Arena");
        private static readonly MethodInfo FindTile=AccessTools.Method(Arena?.FieldType,"GetTileAtPosition",new[]{typeof(int)});
        private static readonly FieldInfo Top=AccessTools.Field(FindTile?.ReturnType,"DistrictOnTop");
        private static readonly PropertyInfo Owner=AccessTools.Property(DistrictType,"EmpireIndex");
        private static readonly FieldInfo District=AccessTools.Field(DistrictType,"SimulationEntity");
        private static readonly FieldInfo Fortified=AccessTools.Field(District?.FieldType,"IsFortified");
        private static readonly MethodInfo Fill=AccessTools.Method(DistrictType,"FillBattleReportInfo",
            new[]{typeof(BattleReportDistrictInfo).MakeByRefType()});

        private static readonly Type Department=AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfBattles");
        private static readonly MethodInfo Detected=Department==null || FindTile==null ? null :
            AccessTools.Method(Department,"GetDetectedAndAliveBattleUnitAt",new[]{BattleType,typeof(int),FindTile.ReturnType,typeof(int)});
        private static readonly FieldInfo UnitId=Detected==null?null:AccessTools.Field(Detected.ReturnType,"GUID");

        internal static bool IsDetected(object battle,int viewer,BattleReportL1UnitRow row)
        {
            if (Detected==null || UnitId==null || row==null || viewer<0 || row.BattleUnitGuid==0 ||
                row.TileIndex<0 || row.EmpireIndex==viewer) return false;
            try
            {
                var cell=FindTile.Invoke(Arena.GetValue(battle),new object[]{row.TileIndex});
                if (cell==null)return false;
                // The current (non-preview) battle layer. Also require the independent
                // viewer bits in SeatBattleSight, even if spectator options changed.
                var current=Detected.Invoke(null,new object[]{battle,viewer,cell,0});
                return current!=null && UnitId.GetValue(current) is Amplitude.Mercury.Simulation.SimulationEntityGUID id &&
                    (ulong)id==row.BattleUnitGuid;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        internal static VisibleFortification Read(object battle,int tile) => Read(battle, tile, out _);

        // The private handle binds a damage forecast to this exact district.
        // It never leaves the game or becomes a player-selectable identifier.
        internal static VisibleFortification Read(object battle,int tile,out ulong districtGuid)
        {
            districtGuid = 0;
            if (battle==null || tile<0 || FindTile==null || Top==null || Owner==null ||
                District==null || Fortified==null || Fill==null)return null;
            try
            {
                var arena=Arena.GetValue(battle);
                var cell=FindTile.Invoke(arena,new object[]{tile});
                var wall=cell==null?null:Top.GetValue(cell);
                if (wall==null || !(Fortified.GetValue(District.GetValue(wall)) is true)) return null;
                int owner=(int)Owner.GetValue(wall);
                object[] args={default(BattleReportDistrictInfo)};
                Fill.Invoke(wall,args);
                var row=(BattleReportDistrictInfo)args[0];
                if (owner<0 || !row.WorldPosition.IsWorldPositionValid() || row.WorldPosition.ToTileIndex()!=tile ||
                    !(row.FortificationHealth>=0 && row.FortificationHealth<=1))return null;
                districtGuid = row.SimulationEntityGUID;
                return new VisibleFortification {TileIndex=tile,EmpireIndex=owner,HealthRatio=row.FortificationHealth};
            }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }

        internal static void FillVisible(object live,EmpireCompleteHumanView v,BattleCompleteState b,SeatBattleSight sight)
        {
            var turn=b.ViewerTurn;
            if (turn.OwnContenderVerified!=true || v.Map?.HexTilesIncluded!=true)return;
            foreach (int tile in turn.VisibleArenaTiles)
            {
                if (!sight.Visible.Contains(tile) || !v.Map.ExploredHexTiles.Exists(h=>h.TileIndex==tile &&
                    h.VisibilityState=="LiveVisible" && !string.IsNullOrWhiteSpace(h.DistrictName)))continue;
                var row=Read(live,tile,out var id);
                if (row!=null)row.VisibleGroupRole=BattleReportL1Reader.ObservedGroup(live,row.EmpireIndex);
                if (row!=null && row.Visible(v,b) && id!=0)
                {
                    BattleObservation.Remember(row,id);
                    turn.VisibleFortifications.Add(row);
                }
            }
        }
    }
}
