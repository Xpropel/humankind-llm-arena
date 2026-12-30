using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using Math = System.Math;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;
using GameSnapshot=Amplitude.Mercury.Interop.AI.GameSnapshot;
using CityFlags=Amplitude.Mercury.Simulation.CityFlags;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static readonly Type ElimSandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly FieldInfo FiElimGameSpeedController = ElimSandboxType != null ? AccessTools.Field(ElimSandboxType, "GameSpeedController") : null;
        private static readonly FieldInfo FiElimScenarioController = ElimSandboxType != null ? AccessTools.Field(ElimSandboxType, "ScenarioController") : null;
        private static readonly Type ElimGameSpeedControllerType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.GameSpeedController");
        private static readonly FieldInfo FiElimCurrentGameSpeedDef = ElimGameSpeedControllerType != null ? AccessTools.Field(ElimGameSpeedControllerType, "CurrentGameSpeedDefinition") : null;
        private static readonly Type ElimScenarioControllerType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ScenarioController");
        private static readonly MethodInfo MiElimCountdownAllowed = ElimScenarioControllerType != null ? AccessTools.Method(ElimScenarioControllerType, "IsEliminationCountdownAllowed") : null;
        private static readonly Type ElimDeptForeignAffairsType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfForeignAffairs");
        private static readonly MethodInfo MiElimIsAtAllOutWar = ElimDeptForeignAffairsType != null ? AccessTools.Method(ElimDeptForeignAffairsType, "IsAtAllOutWar") : null;
        private static readonly Type ElimMajorEmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly PropertyInfo PiElimCountdownActive = ElimMajorEmpireType != null ? AccessTools.Property(ElimMajorEmpireType, "IsEliminationCountdownActive") : null;
        private static readonly FieldInfo FiElimMajorMiscFlags = ElimMajorEmpireType != null ? AccessTools.Field(ElimMajorEmpireType, "MiscFlags") : null;

        private static int? TryReadEliminationCountdownDuration()
        {
            try
            {
                var controller = FiElimGameSpeedController?.GetValue(null);
                var def = controller != null ? FiElimCurrentGameSpeedDef?.GetValue(controller) as GameSpeedDefinition : null;
                return def?.EliminationCountdownDuration;
            }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static bool? TryReadEliminationCountdownAllowed(object majorEmpire)
        {
            try
            {
                var controller = FiElimScenarioController?.GetValue(null);
                if (controller == null || MiElimCountdownAllowed == null || majorEmpire == null) return null;
                return MiElimCountdownAllowed.Invoke(controller, new[] { majorEmpire }) is bool allowed ? (bool?)allowed : null;
            }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static bool? TryReadIsAtAllOutWar(object majorEmpire)
        {
            try
            {
                if (MiElimIsAtAllOutWar == null || majorEmpire == null) return null;
                return MiElimIsAtAllOutWar.Invoke(null, new[] { majorEmpire }) is bool war ? (bool?)war : null;
            }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }

        // These are the inputs of GameSnapshot.SynchronizeEmpireInfo. Read
        // only this major's counters, never the contents of OccupiedCities.
        private static void ReadOwnCityControl(EmpireCompleteHumanView v,GameSnapshot game)
        {
            var m=v.Meta;
            if (m.EmpireIndex<0 || m.EmpireGuid==0 || game==null)return;
            try
            {
                var me=SandboxAccess.TryGetSimMajorEmpire(m.EmpireIndex);
                bool Bound()=>me!=null && TryGetUnitGuid(me)==m.EmpireGuid &&
                    ReferenceEquals(me,SandboxAccess.TryGetSimMajorEmpire(m.EmpireIndex)) &&
                    AccessTools.Field(me.GetType(),"IsAlive")?.GetValue(me) is bool alive && alive==m.IsAlive &&
                    ReferenceEquals(game,AISnapshots.Game) && game.Turn==m.Turn && game.SandboxFrame==m.SandboxFrame;
                if (!Bound())return;
                object Source(string name)=>AccessTools.Field(me.GetType(),name)?.GetValue(me);
                int? Count(string name)
                {
                    var source=Source(name);
                    return source!=null && AccessTools.Property(source.GetType(),"Count")?.GetValue(source) is int n && n>=0
                        ? (int?)n : null;
                }
                decimal? Amount(string name)=>Source(name) is EditableProperty n ? NativeValue.ExactPrice(n.Value) : null;
                var counts=new EmpireCityCountsDto
                {
                    ViewerEmpireIndex=m.EmpireIndex,Turn=m.Turn,SandboxFrame=m.SandboxFrame,
                    SettlementCount=Count("Settlements"),CityCount=Count("Cities"),ArmyCount=Count("Armies"),
                    CityInConstructionCount=Amount("CityInConstructionCount"),
                    OccupiedCityCount=Amount("OccupiedCityCount"),CapturedCityCount=Amount("CapturedCityCount")
                };
                int? timer=Source("EliminationCountdown") as int?;
                bool? countdownActive=null;
                try { countdownActive=PiElimCountdownActive?.GetValue(me) as bool?; } catch { CaptureDiagnostics.Unavailable(); }
                int? countdownDuration=TryReadEliminationCountdownDuration();
                bool? hasFoundedCity=null;
                try
                {
                    if (FiElimMajorMiscFlags?.GetValue(me) is EmpireMiscFlags miscFlags)
                        hasFoundedCity=(miscFlags & EmpireMiscFlags.HasAlreadyFoundACity)!=0;
                }
                catch { CaptureDiagnostics.Unavailable(); }
                bool? isAtAllOutWar=TryReadIsAtAllOutWar(me);
                bool? countdownAllowed=TryReadEliminationCountdownAllowed(me);
                if (!Bound())return;
                m.EliminationCountdown=timer;
                m.IsEliminationCountdownActive=countdownActive;
                m.EliminationCountdownDuration=countdownDuration;
                m.HasAlreadyFoundACity=hasFoundedCity;
                m.IsAtAllOutWar=isAtAllOutWar;
                m.IsEliminationCountdownAllowed=countdownAllowed;
                v.Economy.CityCounts=counts;
            }
            catch (Exception) { v.DiagnosticsWarnings.Add("Empire control counters unavailable."); }
        }

        // Occupation never admits the foreign city to the player's settlement
        // roster or authorizes reading its contents. Verify directly against L1
        // Settlement fields so ZeroRender UI snapshot lag cannot drop live rows.
        private static void ReadVisibleOccupations(EmpireCompleteHumanView v,int viewer,GameSnapshot game)
        {
            var counts=v.Economy?.CityCounts;
            if (counts==null || !(counts.OccupiedCityCount>=0) || !CityControlVisibility.Bound(v) ||
                v.Map?.HexTilesIncluded!=true || viewer<0 || viewer!=v.Meta.EmpireIndex ||
                game?.ExplorationMap==null || game.VisibilityMap==null)return;
            var rows=new List<OccupiedCityObservationDto>();
            if (counts.OccupiedCityCount==0) { v.Map.VisibleOccupiedCities=rows; return; }
            try
            {
                var me=SandboxAccess.TryGetSimMajorEmpire(viewer);
                if (me==null || TryGetUnitGuid(me)!=v.Meta.EmpireGuid)return;
                foreach (var t in v.Map.ExploredTerritories)
                {
                    int tile=t.SettlementCenterTileIndex;
                    if (t.SettlementGuid==0 || t.SettlementStatus!="City" || t.Claimed!=true || t.IsOwnedByCity!=true ||
                        !(t.OwnerEmpireIndex is int holder) || holder==viewer ||
                        !DiplomaticViewerRules.KnowsMajor(v.Meta,holder) || t.TerritoryIndex<0 ||
                        tile<0 || tile>=game.ExplorationMap.Length ||
                        tile>=game.VisibilityMap.Length || !game.IsPositionExploredFor(tile,viewer) ||
                        !game.IsPositionVisibleFor(tile,viewer) ||
                        !v.Map.ExploredHexTiles.Exists(h=>h.TileIndex==tile && h.TerritoryIndex==t.TerritoryIndex &&
                            h.VisibilityState=="LiveVisible") ||
                        !CurrentOccupation(t.SettlementGuid,me,holder,tile))continue;
                    var row=new OccupiedCityObservationDto
                    {
                        TerritoryIndex=t.TerritoryIndex,CenterTileIndex=tile,SettlementGuid=t.SettlementGuid,
                        IsCaptured=true,OriginalEmpireIndex=viewer,ControllerEmpireIndex=holder
                    };
                    if (CityControlVisibility.Center(v,row)==t)rows.Add(row);
                }
                if (!ReferenceEquals(game,AISnapshots.Game) || game.SandboxFrame!=v.Meta.SandboxFrame ||
                    game.Turn!=v.Meta.Turn || !ReferenceEquals(me,SandboxAccess.TryGetSimMajorEmpire(viewer)) ||
                    TryGetUnitGuid(me)!=v.Meta.EmpireGuid ||
                    !(AccessTools.Field(me.GetType(),"IsAlive")?.GetValue(me) is bool alive) || alive!=v.Meta.IsAlive ||
                    !(AccessTools.Field(me.GetType(),"OccupiedCityCount")?.GetValue(me) is EditableProperty occProp) ||
                    NativeValue.ExactPrice(occProp.Value)!=counts.OccupiedCityCount)return;
                v.Map.VisibleOccupiedCities=rows;
                if (!CityControlVisibility.Safe(v))v.Map.VisibleOccupiedCities=null;
            }
            catch (Exception) { v.Map.VisibleOccupiedCities=null; }
        }

        // Recheck live L1 public ownership facts, never an occupant's economy or queue.
        private static bool CurrentOccupation(ulong id,object viewer,int controller,int tile)
        {
            var city=SandboxAccess.TryGetSimulationEntity(id);
            if (city==null || city.GetType().FullName!="Amplitude.Mercury.Simulation.Settlement" ||
                TryGetUnitGuid(city)!=id ||
                !(AccessTools.Field(city.GetType(),"SettlementStatus")?.GetValue(city) is SettlementStatuses status) ||
                status!=SettlementStatuses.City ||
                !(AccessTools.Field(city.GetType(),"WorldPosition")?.GetValue(city) is WorldPosition pos) ||
                !pos.IsWorldPositionValid() || pos.ToTileIndex()!=tile ||
                !(AccessTools.Field(city.GetType(),"PoolAllocationIndex")?.GetValue(city) is int index) || index<0 ||
                !(AccessTools.Field(city.GetType(),"CityFlags")?.GetValue(city) is CityFlags flags) ||
                (flags&CityFlags.Captured)==0)return false;
            object Empire(string field)
            {
                var reference=AccessTools.Field(city.GetType(),field)?.GetValue(city);
                return reference==null ? null : AccessTools.Property(reference.GetType(),"Entity")?.GetValue(reference);
            }
            var owner=Empire("Empire");
            return ReferenceEquals(Empire("OriginalEmpire"),viewer) && owner!=null &&
                ArmySightMembers.Index?.GetValue(owner) is int current && current==controller &&
                ReferenceEquals(city,SandboxAccess.TryGetSimulationEntity(id));
        }
    }
}
