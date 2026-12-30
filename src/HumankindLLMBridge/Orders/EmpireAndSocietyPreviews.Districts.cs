using System;
using System.Reflection;
using System.Threading;
using Math = System.Math;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using BaseSimulationEntity = Amplitude.Framework.Simulation.BaseSimulationEntity;
using SimulationEntityGUID = Amplitude.Mercury.Simulation.SimulationEntityGUID;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static readonly Type SettlementSimTypeLocal = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
        private static readonly Type DistrictSimTypeLocal = AccessTools.TypeByName("Amplitude.Mercury.Simulation.District");
        private static readonly FieldInfo FiDistPropDef = DistrictSimTypeLocal != null ? AccessTools.Field(DistrictSimTypeLocal, "DistrictDefinition") : null;
        private static readonly FieldInfo FiDistPropStatus = DistrictSimTypeLocal != null ? AccessTools.Field(DistrictSimTypeLocal, "DistrictStatus") : null;
        private static readonly FieldInfo FiDistPropInactiveFlags = DistrictSimTypeLocal != null ? AccessTools.Field(DistrictSimTypeLocal, "InactiveFlags") : null;
        private static readonly FieldInfo FiDistPropWorldPos = DistrictSimTypeLocal != null ? AccessTools.Field(DistrictSimTypeLocal, "WorldPosition") : null;
        private static readonly FieldInfo FiDistPropSettlement = DistrictSimTypeLocal != null ? AccessTools.Field(DistrictSimTypeLocal, "Settlement") : null;
        private static readonly PropertyInfo PiDistPropSettlementEntity = FiDistPropSettlement != null ? AccessTools.Property(FiDistPropSettlement.FieldType, "Entity") : null;

        private static readonly MethodInfo DistrictAtForPreview=SettlementSimTypeLocal==null?null:
            AccessTools.Method(SettlementSimTypeLocal,"GetDistrictAt",new[]{typeof(int)});

        private static bool LiveOwnsDistrict(int viewer,ulong settlementGuid,ulong districtGuid,int turn,string loadId) =>
            LiveOwnsDistrict(viewer,settlementGuid,districtGuid,turn,loadId,out _,out _);

        // Run while holding CityRead. Never search arbitrary district slots when a
        // selected settlement did not report an exact member. The native property
        // and fortification requests do not perform their own player-scope checks.
        private static bool LiveOwnsDistrict(int viewer,ulong settlementGuid,ulong districtGuid,int turn,string loadId,
            out BaseSimulationEntity city,out BaseSimulationEntity district)
        {
            city=null;
            district=null;
            if(settlementGuid==0 || districtGuid==0 || !LiveInScope(viewer,turn,loadId,out var me) ||
                me.Settlements==null || DistrictAtForPreview==null || DistrictSimTypeLocal==null)return false;
            int tile=-1;
            bool selected=false;
            foreach(var s in me.Settlements)
            {
                if(s==null)continue;
                bool own=(ulong)s.SimulationEntityGUID==settlementGuid;
                if(own)
                {
                    if(selected || s.Empire?.EmpireIndex!=viewer || s.Districts==null)return false;
                    selected=true;
                }
                if(s.Districts==null)continue;
                foreach(var d in s.Districts)
                {
                    if((ulong)d.SimulationEntityGUID!=districtGuid)continue;
                    if(!own || tile>=0 || d.TileIndex<0)return false;
                    tile=d.TileIndex;
                }
            }
            if(!selected || tile<0 ||
                !CompleteHumanStateExtractor.IsVisibleCityPlacement(AISnapshots.Game,AISnapshots.World,
                    viewer,settlementGuid,tile,out _))return false;
            var settlement=SandboxAccess.TryGetSimulationEntity(settlementGuid);
            if(!SettlementSimTypeLocal.IsInstanceOfType(settlement) ||
                !CompleteHumanStateExtractor.OwnsLiveSettlement(settlement,SandboxAccess.TryGetSimMajorEmpire(viewer)))
                return false;
            var entity=SandboxAccess.TryGetSimulationEntity(districtGuid);
            if(!DistrictSimTypeLocal.IsInstanceOfType(entity) ||
                !(FiDistPropWorldPos?.GetValue(entity) is WorldPosition position) ||
                !position.IsWorldPositionValid() || position.ToTileIndex()!=tile ||
                !ReferenceEquals(DistrictAtForPreview.Invoke(settlement,new object[]{tile}),entity))return false;
            var reference=FiDistPropSettlement?.GetValue(entity);
            if(reference==null || !ReferenceEquals(settlement,
                (PiDistPropSettlementEntity ?? AccessTools.Property(reference.GetType(),"Entity"))?.GetValue(reference,null)))
                return false;
            city=settlement;
            district=entity;
            return true;
        }


        private static decimal? TryReadDistrictExactProperty(BaseSimulationEntity entity, string propertyName)
        {
            if (entity == null || string.IsNullOrEmpty(propertyName)) return null;
            try
            {
                return entity.TryGetPropertyValue(propertyName, out FixedPoint fp)
                    ? NativeValue.Exact(fp)
                    : null;
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        private static bool TryReadOwnDistrictPropertiesInScope(
            int viewer,
            ulong settlementGuid,
            ulong districtGuid,
            int turn,
            string loadId,
            decimal? evaluatedDetectionExact,
            out DistrictPropertiesPreviewDto payload,
            out string failureStatus)
        {
            payload = null;
            failureStatus = null;

            DistrictPropertiesPreviewDto captured = null;
            bool ok = false;
            bool mutexBusy = false;

            for (int attempt = 0; attempt <= TransientDispatchRetryCount; attempt++)
            {
                bool ran = false;
                ok = false;
                mutexBusy = false;
                captured = null;

                if (!MainThreadWork.TryRun(() =>
                {
                    ok = CityRead.Locked(() =>
                    {
                        if (!LiveOwnsDistrict(viewer,settlementGuid,districtGuid,turn,loadId,out _,out var distObj))
                            return false;
                        var distEntity=distObj;

                        string defName = null;
                        if (FiDistPropDef?.GetValue(distObj) is DistrictDefinition dDef)
                            defName = StaticStringOrNull(dDef.Name);

                        string statusStr = FiDistPropStatus != null
                            ? NativeFlags.Describe(FiDistPropStatus.GetValue(distObj))
                            : null;
                        string inactiveStr = FiDistPropInactiveFlags != null
                            ? NativeFlags.Describe(FiDistPropInactiveFlags.GetValue(distObj))
                            : null;

                        int? tileIndex = null;
                        int? col = null;
                        int? row = null;
                        if (FiDistPropWorldPos?.GetValue(distObj) is WorldPosition wp && wp.IsWorldPositionValid())
                        {
                            int tIdx = wp.ToTileIndex();
                            if (tIdx >= 0)
                            {
                                tileIndex = (int?)tIdx;
                                col = (int?)wp.Column;
                                row = (int?)wp.Row;
                            }
                        }

                        decimal? liveDetection = TryReadDistrictExactProperty(distEntity, "StealthDetection");
                        if (liveDetection.HasValue && evaluatedDetectionExact.HasValue &&
                            liveDetection!=evaluatedDetectionExact)return false;
                        captured = new DistrictPropertiesPreviewDto
                        {
                            SettlementGuid = settlementGuid,
                            DistrictGuid = districtGuid,
                            DistrictDefinitionName = defName,
                            DistrictStatus = statusStr,
                            InactiveFlags = inactiveStr,
                            TileIndex = tileIndex,
                            Column = col,
                            Row = row,
                            FoodNetExact = TryReadDistrictExactProperty(distEntity, "FoodNet"),
                            IndustryNetExact = TryReadDistrictExactProperty(distEntity, "IndustryNet"),
                            MoneyNetExact = TryReadDistrictExactProperty(distEntity, "MoneyNet"),
                            ScienceNetExact = TryReadDistrictExactProperty(distEntity, "ScienceNet"),
                            InfluenceNetExact = TryReadDistrictExactProperty(distEntity, "InfluenceNet"),
                            FaithNetExact = TryReadDistrictExactProperty(distEntity, "FaithNet"),
                            PublicOrderNetExact = TryReadDistrictExactProperty(distEntity, "PublicOrderNet"),
                            PollutionNetExact = TryReadDistrictExactProperty(distEntity, "PollutionNet"),
                            PollutionHealingNetExact = TryReadDistrictExactProperty(distEntity, "PollutionHealingNet"),
                            FortificationBonusExact = TryReadDistrictExactProperty(distEntity, "FortificationBonus"),
                            FortificationHealthRatioExact = TryReadDistrictExactProperty(distEntity, "FortificationHealthRatio"),
                            StealthDetectionExact = evaluatedDetectionExact ?? liveDetection
                        };
                        return true;
                    }, out mutexBusy);
                    ran = true;
                }, MainThreadWork.DefaultTimeoutMs, out _) || !ran)
                {
                    failureStatus = "DispatchUnavailable";
                    return false;
                }

                if (ok || !mutexBusy || attempt == TransientDispatchRetryCount)
                    break;
                Thread.Sleep(TransientDispatchRetryDelayMs);
            }

            if (!ok || captured == null)
            {
                failureStatus = mutexBusy ? "DispatchUnavailable" : "OutOfScope";
                return false;
            }

            payload = captured;
            return true;
        }

        // =========================================================================
        // 20. district_properties -> RequestDistrictPropertiesEvaluation + live District properties
        // =========================================================================
        private static NativeEmpireQueryResponse InspectDistrictProperties(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            ulong settlementGuid = q.SettlementGuid.Value;
            ulong districtGuid = q.DistrictGuid.Value;

            bool Current() => CityRead.Locked(() =>
                LiveOwnsDistrict(viewer, settlementGuid, districtGuid, q.Turn, q.LoadId));
            if (!Current())
                return FailEmpirePreview(q, "OutOfScope");

            // Pre-allocate DistrictPropertiesEvaluation before dispatching RequestDistrictPropertiesEvaluation
            // (SimulationEvaluator.Evaluate writes District.StealthDetection into DistrictProperties.Detection).
            var evalProps = new DistrictPropertiesEvaluation();
            var req = new RequestDistrictPropertiesEvaluation
            {
                DistrictGuid = new SimulationEntityGUID(districtGuid),
                DistrictProperties = evalProps
            };
            if (!ReadWithTransientRetry(req, q.Turn, q.LoadId, Current, out string status))
                return FailEmpirePreview(q, status);

            decimal? evalDetection = NativeValue.Exact(evalProps.Detection);
            if (!TryReadOwnDistrictPropertiesInScope(
                    viewer, settlementGuid, districtGuid, q.Turn, q.LoadId, evalDetection,
                    out DistrictPropertiesPreviewDto payload, out string readFailStatus))
                return FailEmpirePreview(q, readFailStatus ?? "OutOfScope");

            return FinalizeResponse(before, viewer, q, new NativeEmpireQueryResponse
            {
                Selection = q,
                DistrictProperties = payload
            });
        }
    }
}
