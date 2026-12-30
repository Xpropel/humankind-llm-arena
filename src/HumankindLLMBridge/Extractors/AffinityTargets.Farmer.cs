using System;
using System.Reflection;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // AffinityPanelSnapshot selects the desktop player. Call just the
        // selected city's calculation on a fresh value for this explicit seat.
        // FarmerAffinityInfo.Synchronize allocates two local buffers and calls
        // the five-parameter ComputePopulationToStealForSettlement overload.
        // The one-parameter overload instead uses shared department buffers.
        private static class FarmerTooltip
        {
            private static readonly Type Owner=AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
            private static readonly Type City=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
            internal static readonly MethodInfo Fill=Owner==null || City==null ? null :
                AccessTools.Method(typeof(FarmerAffinityInfo),"Synchronize",new[]{Owner,City});
        }

        private static int? ReadFarmerGain(EmpireCompleteHumanView view,SettlementCompleteState city,AffinityChoice quote)
        {
            if (FarmerTooltip.Fill==null || !AffinityGuard.HasMigrationTooltip(quote) ||
                city.Status!="City" || quote.TargetId!=city.SettlementGuid || city.TileIndex<0)return null;
            try
            {
                int seat=view.Meta.EmpireIndex;
                var game=AISnapshots.Game;
                var owner=SandboxAccess.TryGetSimMajorEmpire(seat);
                var target=SandboxAccess.TryGetSimulationEntity(quote.TargetId);
                if (game==null || owner==null || target==null)return null;
                bool Bound()
                {
                    if (!ReferenceEquals(game,AISnapshots.Game) || game.Turn!=view.Meta.Turn ||
                        game.SandboxFrame!=view.Meta.SandboxFrame || !ReferenceEquals(owner,SandboxAccess.TryGetSimMajorEmpire(seat)) ||
                        !ReferenceEquals(target,SandboxAccess.TryGetSimulationEntity(quote.TargetId)) ||
                        !OwnsLiveSettlement(target,owner) || TryGetUnitGuid(target)!=quote.TargetId ||
                        !ReadControlledCityIdentity(target,city.TileIndex,out var flags,out _) || flags!=city.CityFlags)
                        return false;
                    if (WorldL1Pools.TryGetSettlementInfo(target,quote.TargetId,seat,city.TileIndex,SettlementStatuses.City,out _,out bool l1Ready))
                        return true;
                    if (l1Ready)return false;
                    return WorldL1Pools.TryReadSettlementStatus(target,out var status) && status==SettlementStatuses.City;
                }
                if (!Bound())return null;
                object local=new FarmerAffinityInfo();
                FarmerTooltip.Fill.Invoke(local,new object[]{owner,target});
                var result=(FarmerAffinityInfo)local;
                if (!result.IsCurrentlyActive || result.StealPopulation.FailureFlags.ToString()!=quote.FailureFlags ||
                    NativeValue.FiniteTurns(result.FarmerAffinityCooldown)!=quote.CooldownTurns ||
                    NativeValue.ExactPrice(result.FarmerAffinityInfluenceCost)!=quote.InfluenceCost ||
                    result.TotalPopulationGain<0 || result.TotalPopulationGain==int.MaxValue || !Bound())return null;
                // Only this aggregate is shown in both tooltip branches. Do not
                // export source IDs, amounts, or the number of neighboring cities.
                return result.TotalPopulationGain;
            }
            catch (Exception) { SocietyRead.Unavailable(); return null; }
        }
    }
}
