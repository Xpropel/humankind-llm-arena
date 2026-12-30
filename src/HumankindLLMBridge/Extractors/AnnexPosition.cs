using System;
using System.Reflection;
using Amplitude.Mercury.Interop;
using HarmonyLib;

namespace HumankindLLMBridge
{
    internal static partial class SandboxAccess
    {
        private static class AnnexMethods
        {
            internal static readonly FieldInfo State=ArmySimType==null?null:AccessTools.Field(ArmySimType,"State");
            internal static readonly MethodInfo Position=AffinityActionHelperType!=null &&
                MajorEmpireSimType!=null && ArmySimType!=null ? AccessTools.Method(AffinityActionHelperType,
                "GetStealTerritoryFailureFlags",new[]{MajorEmpireSimType,ArmySimType,typeof(int)}) : null;
            internal static readonly MethodInfo Turns=AffinityActionHelperType==null?null:
                AccessTools.Method(AffinityActionHelperType,"GetNumberOfTurnToStealTerritory",new[]{typeof(int)});
        }

        internal static bool SameAnnexArmy(int seat,ulong armyGuid,int tile,string state)
        {
            if (string.IsNullOrWhiteSpace(state) ||
                !CompleteHumanStateExtractor.TryOwnCollection(seat,armyGuid,tile,false,out _))return false;
            var army=TryGetSimulationEntity(armyGuid);
            return army!=null && ArmySimType?.IsInstanceOfType(army)==true && AnnexMethods.State?.GetValue(army)?.ToString()==state;
        }

        // The only caller passes the current tile of an observed, owned formation.
        // No player-provided coordinate enters this simulation query.
        internal static bool CurrentAnnexPosition(int empire,ulong armyGuid,int tile,out string flags,out int? turns)
        {
            flags=null;turns=null;
            try
            {
                if(tile<0 || armyGuid==0 || AnnexMethods.Position==null ||
                    Amplitude.Mercury.Interop.AI.Snapshots.Game?.IsPositionVisibleFor(tile,empire)!=true)return false;
                var major=TryGetSimMajorEmpire(empire);
                var army=TryGetSimulationEntity(armyGuid);
                if(major==null || army==null || !ArmySimType.IsInstanceOfType(army))return false;
                var value=(AffinityActionFailureFlags)AnnexMethods.Position.Invoke(null,new object[]{major,army,tile});
                flags=value.ToString();
                if(value==AffinityActionFailureFlags.None &&
                    AnnexMethods.Turns?.Invoke(null,new object[]{tile}) is int n)turns=NativeValue.FiniteTurns(n);
                return true;
            }
            catch(Exception){ CaptureDiagnostics.Unavailable(); return false; }
        }
    }
}
