using System;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class SandboxAccess
    {
        // Same aggregate as CulturalAffinityCursorSnapshot.Synchronize.
        // Only the valid branch in InfluenceBombClient.Refresh displays it.
        // The action helper's scratch slot is shared with the simulation.
        // Do not call it outside the native synchronized capture.
        private static class CulturalCursorApi
        {
            // Delay reflection until the outer type has initialized its simulation types.
            static CulturalCursorApi() { }
            internal static readonly MethodInfo Gain=AffinityActionHelperType!=null && MajorEmpireSimType!=null
                ? AccessTools.Method(AffinityActionHelperType,"GetCulturalAffinityInfluenceGain",new[]{MajorEmpireSimType,typeof(int)})
                : null;
            internal static readonly FieldInfo Scratch=AffinityActionHelperType==null?null:
                AccessTools.Field(AffinityActionHelperType,"CulturalActionParameters");
        }

        public static bool TryGetCulturalAffinityDiagnostics(int empireIndex,int territoryIndex,
            out string failureFlags,out int? cooldown,out decimal? moneyCost) =>
            TryGetCulturalAffinityDiagnostics(empireIndex,territoryIndex,out failureFlags,out cooldown,out moneyCost,null,out _);

        private static CulturalInfluencePreview ReadCulturalPreview(EmpireCompleteHumanView view,int viewer,int index,
            object empire,decimal price)
        {
            try
            {
                if(!SnapshotSyncHook.IsOnSandboxSyncThread || SnapshotSyncHook.Closing || price<0 ||
                    !AffinityGuard.CulturalSite(view,viewer,index,out var settlement) ||
                    CulturalCursorApi.Gain==null || !CulturalCursorApi.Gain.IsStatic || CulturalCursorApi.Gain.ReturnType!=typeof(FixedPoint) ||
                    CulturalCursorApi.Scratch==null || !CulturalCursorApi.Scratch.IsStatic ||
                    !(CulturalCursorApi.Scratch.GetValue(null) is FixedPoint[] slots) || slots.Length!=1)return null;
                var scope=SnapshotSyncHook.ObservedScope;
                var game=Amplitude.Mercury.Interop.AI.Snapshots.Game;
                int? live=SnapshotSyncHook.ReadLiveSandboxFrameInternal();
                var m=view.Meta;
                bool Bound()
                {
                    if(scope==null || scope.Closed || !ReferenceEquals(scope,SnapshotSyncHook.ObservedScope) ||
                        scope.GameId!=m.GameId || scope.GameId!=GameId || string.IsNullOrWhiteSpace(scope.LoadId) ||
                        (!string.IsNullOrEmpty(m.LoadId) && m.LoadId!=scope.LoadId) ||
                        !SnapshotSyncHook.IsOnSandboxSyncThread || SnapshotSyncHook.Closing ||
                        game==null || !ReferenceEquals(game,Amplitude.Mercury.Interop.AI.Snapshots.Game) ||
                        game.Turn!=m.Turn || game.SandboxFrame!=m.SandboxFrame || !live.HasValue ||
                        live!=SnapshotSyncHook.ReadLiveSandboxFrameInternal() ||
                        !(live==m.SandboxFrame || (long)m.SandboxFrame+1==live) ||
                        !ReferenceEquals(empire,TryGetSimMajorEmpire(viewer)))return false;
                    var world=FiWorld?.GetValue(null);
                    if(world==null || !(CulturalTerritories?.GetValue(world) is ArrayWithFrame<TerritoryInfo> territories) ||
                        territories.Data==null || index>=territories.Length || index>=territories.Data.Length)return false;
                    var row=territories.Data[index];
                    return row.Claimed && row.EmpireIndex==viewer && row.TerritoryIndex==index && row.SettlementGUID==settlement;
                }
                if(!Bound())return null;
                FixedPoint saved=slots[0];
                object result;
                try{result=CulturalCursorApi.Gain.Invoke(null,new[]{empire,(object)index});}
                finally{slots[0]=saved;}
                if(!(result is FixedPoint native) || !(NativeValue.ExactPrice(native) is decimal gain) ||
                    !ReferenceEquals(slots,CulturalCursorApi.Scratch.GetValue(null)) ||
                    slots[0].Raw!=saved.Raw || !Bound())return null;
                return new CulturalInfluencePreview{GameId=m.GameId,LoadId=scope.LoadId,Viewer=viewer,Turn=m.Turn,Frame=m.SandboxFrame,
                    Territory=index,Settlement=settlement,QuotedMoney=price,RawGain=native.Raw,Scale=FixedPoint.One.Raw,InfluenceGain=gain};
            }
            catch(Exception){CaptureDiagnostics.Unavailable();return null;}
        }
    }
}
