using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AIGameSnapshot=Amplitude.Mercury.Interop.AI.GameSnapshot;
using AIWorldSnapshot=Amplitude.Mercury.Interop.AI.WorldSnapshot;
using UIGameData=Amplitude.Mercury.Interop.GameSnapshot.Data;

namespace HumankindLLMBridge
{
    internal static partial class LateWarTelemetryExtractor
    {
        private static readonly Type DistrictTooltipFormatter=AccessTools.TypeByName("Amplitude.Mercury.FixedPointExtension");
        private static readonly MethodInfo FormatDistrictTooltip=DistrictTooltipFormatter==null?null:
            AccessTools.Method(DistrictTooltipFormatter,"Format",new[]{typeof(FixedPoint)});
        private static readonly Type ForeignDistrictSimType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.District");
        private static readonly FieldInfo FiDistrictDefinition=ForeignDistrictSimType!=null?AccessTools.Field(ForeignDistrictSimType,"DistrictDefinition"):null;

        private static HashSet<int> BuildFullyLiveVisibleTerritories(
            int viewerIndex, AIGameSnapshot gameSnap, AIWorldSnapshot worldSnap, int worldSize, LateMapVisibility scope)
        {
            var fullyLive = new HashSet<int>();
            if (gameSnap == null || worldSnap?.TileInfo == null || worldSize <= 0 ||
                gameSnap.ExplorationMap == null || gameSnap.VisibilityMap == null)
                return fullyLive;
            int len = System.Math.Min(worldSize,
                System.Math.Min(worldSnap.TileInfo.Length,
                    System.Math.Min(gameSnap.ExplorationMap.Length, gameSnap.VisibilityMap.Length)));
            var seen = new HashSet<int>();
            var blocked = new HashSet<int>();
            for (int tile = 0; tile < len; tile++)
            {
                int tid = worldSnap.TileInfo[tile].TerritoryIndex;
                if (tid < 0) continue;
                seen.Add(tid);
                if (blocked.Contains(tid)) continue;
                if (!gameSnap.IsPositionExploredFor(tile, viewerIndex) ||
                    !gameSnap.IsPositionVisibleFor(tile, viewerIndex) ||
                    (scope != null && !scope.Live(tile)))
                    blocked.Add(tid);
            }
            foreach (int tid in seen)
                if (!blocked.Contains(tid)) fullyLive.Add(tid);
            return fullyLive;
        }

        private static bool IsAirportDefinitionName(StaticString defName)
        {
            if(StaticString.IsNullOrEmpty(defName))return false;
            try
            {
                var db=Databases.GetDatabase<ConstructibleDefinition>(false);
                return db!=null && db.TryGetValue(defName,out var def) && def is AirportDefinition;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        private static bool? ReadDistrictHasAirport(object verifiedSimDist, StaticString defName)
        {
            if(verifiedSimDist!=null && FiDistrictDefinition!=null)
            {
                try
                {
                    object def=FiDistrictDefinition.GetValue(verifiedSimDist);
                    if(def!=null)return def is AirportDefinition;
                }
                catch { CaptureDiagnostics.Unavailable(); }
            }
            if(StaticString.IsNullOrEmpty(defName))return null;
            try
            {
                var db=Databases.GetDatabase<ConstructibleDefinition>(false);
                if(db!=null && db.TryGetValue(defName,out var def) && def!=null)
                    return def is AirportDefinition;
            }
            catch { CaptureDiagnostics.Unavailable(); }
            return null;
        }

        // Only the ordinary terrain tooltip and capabilities of the identified, visible
        // definition. Never use non-public district properties even to select these rows.
        // Validates tile->slot binding against synchronous L1 World.DistrictInfoMap/DistrictInfo
        // primary, falling back to PresentationData only when the L1 pool is unavailable.
        private static DistrictCombatDetailDto ForeignDistrictCard(
            bool hasL1Dist, int[] l1DistMap, PoolAllocator<DistrictInfo> l1DistPool, int l1DistCap,
            UIGameData frame, DistrictInfo di, LateMapVisibility scope, ulong? city)
        {
            int tile=di.TileIndex,slot=di.PoolAllocationIndex;
            if(hasL1Dist)
            {
                if(l1DistMap==null || tile<0 || tile>=l1DistMap.Length ||
                    l1DistPool==null || slot<0 || slot>=l1DistCap || l1DistMap[tile]!=slot)
                    return null;
                var bound=l1DistPool[slot];
                if(bound.PoolAllocationIndex!=slot || bound.SimulationEntityGUID!=di.SimulationEntityGUID ||
                    bound.TileIndex!=tile)
                    return null;
            }
            else if(frame?.DistrictInfoIndexMap==null || tile<0 || tile>=frame.DistrictInfoIndexMap.Length ||
                frame.DistrictInfo.Data==null || frame.DistrictInfo.Length>frame.DistrictInfo.Data.Length ||
                slot<0 || slot>=frame.DistrictInfo.Length || frame.DistrictInfoIndexMap[tile]!=slot ||
                frame.GetDistrictIndexAt(tile)!=slot)
            {
                return null;
            }
            if(scope==null ||
                !scope.ForeignDefinition(tile,di.SimulationEntityGUID,di.EmpireIndex,di.DistrictDefinitionName.ToString()))
                return null;
            var row=new DistrictCombatDetailDto
            {
                TileIndex=tile,SettlementGuid=city,DistrictGuid=di.SimulationEntityGUID,IsOwnedByViewer=false
            };
            // District.OnBeforeSynchronization copies ProvidesRail and AllowShipping
            // directly from this extension's terrain-visible definition; AirportDefinition
            // is likewise a public property of the visible district definition.
            if(di.TrainStation)row.HasTrainStation=di.TrainStation;
            if(di.AllowShipping)row.AllowsShipping=di.AllowShipping;
            if(IsAirportDefinitionName(di.DistrictDefinitionName))row.HasAirport=true;
            if(di.DistrictStatus==DistrictStatus.Inactive)
                row.DistrictStatus=NativeFlags.Describe(di.DistrictStatus);
            // TerrainEffectTooltipBrick.BindRequestedData displays only a positive
            // fortified bonus. Preserve its native text, including any rounding.
            if(di.IsFortified && NativeValue.Present(di.FortificationBonus) && di.FortificationBonus>FixedPoint.Zero &&
                FormatDistrictTooltip?.IsStatic==true && FormatDistrictTooltip.ReturnType==typeof(string))
            {
                try
                {
                    if(FormatDistrictTooltip.Invoke(null,new object[]{di.FortificationBonus}) is string displayed)
                    {
                        row.FortificationBonusDisplay=displayed;
                        row.FortificationBonusDisplaySource=DistrictTooltipFormatter.Name+"."+FormatDistrictTooltip.Name;
                        if(!LateMapVisibility.PublicDistrictCard(row))
                        {
                            row.FortificationBonusDisplay=null;
                            row.FortificationBonusDisplaySource=null;
                        }
                    }
                }
                catch(Exception) { CaptureDiagnostics.Unavailable(); }
            }
            return LateMapVisibility.PublicDistrictCard(row)?row:null;
        }
    }
}
