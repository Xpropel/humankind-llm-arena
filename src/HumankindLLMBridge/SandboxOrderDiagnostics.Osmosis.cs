using System;
using System.Reflection;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using HumankindArena.PlayerScope;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class SandboxOrderDiagnostics
    {
        // Names identify what the player was offered. Private IDs and payment
        // terms stay inside a one-load keyed token, including an unmet proposer.
        internal static string PopupToken(int seat,int turn,CulturalOsmosisEventInfo row)
        {
            string load=SnapshotSyncHook.CacheKey;
            if (string.IsNullOrEmpty(load) || seat!=row.ReceivingEmpireIndex || AISnapshots.Game?.Turn!=turn)return "";
            string terms=FormattableString.Invariant($"{row.AcceptMoneyCost.Raw}|{row.DiscardInfluenceCost.Raw}|{row.DiscardScienceBoost.Raw}|{row.DiscardTriggeringGrievanceType}|{row.SpyingOsmosis}|{row.OsmosisEffectsDefinitionName}");
            return PlayerEventIdentity.Offer(seat,turn,row.PoolAllocationIndex,row.ProposingEmpireIndex,
                row.SettlementSimulationEntityGUID,row.EventType.ToString(),row.ItemName.ToString(),row.CivicChoiceName.ToString(),load,terms);
        }

        // ValidateOrderPurchase/DiscardCulturalOsmosisEvent only read the
        // allocation, settlement owner and own balances. No order is posted here.
        internal static bool ReadPopupChecks(int seat,int turn,int index,string token,out bool? buy,out bool? discard)
        {
            buy=discard=null;
            if (index<0 || !PlayerEventIdentity.Opaque(token))return false;
            try
            {
                var actor=SandboxAccess.TryGetSimMajorEmpire(seat);
                var dept=OwnAgencySocProg(actor,FiDeptCultureSocProg,FiDeptCultureMajorSocProg);
                var source=FiSandboxCultureMgrSocProg?.GetValue(null);
                if (dept==null || source==null ||
                    !(FiCultureOsmosisPoolSocProg?.GetValue(source) is PoolAllocator<CulturalOsmosisEventInfo> pool) ||
                    index>=pool.Capacity)return false;
                int frame=pool.Frame;
                var row=pool[index];
                if (row.PoolAllocationIndex!=index || !row.IsAChoice() || PopupToken(seat,turn,row)!=token ||
                    OwnsSettlementSocProg(actor,row.SettlementSimulationEntityGUID)==null)return false;
                bool? Check(MethodInfo method,object order)
                {
                    try {return method?.Invoke(dept,new[]{order}) as bool?;}
                    catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
                }
                var accept=Check(MiValidatePurchaseOsmosisSocProg,
                    new OrderPurchaseCulturalOsmosisEvent{CulturalOsmosisEventIndex=index});
                var decline=Check(MiValidateDiscardOsmosisSocProg,
                    new OrderDiscardCulturalOsmosisEvent{CulturalOsmosisEventIndex=index});
                if (!ReferenceEquals(actor,SandboxAccess.TryGetSimMajorEmpire(seat)) ||
                    !ReferenceEquals(pool,FiCultureOsmosisPoolSocProg.GetValue(source)) ||
                    frame!=pool.Frame || PopupToken(seat,turn,pool[index])!=token)return false;
                buy=accept;
                discard=decline;
                return true;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
        }
    }
}
