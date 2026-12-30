using System;
using System.Reflection;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using Badge = Amplitude.Mercury.Data.Simulation.DiplomaticBadge;

namespace HumankindLLMBridge
{
    internal static partial class SandboxAccess
    {
        private static class ReputationPanel
        {
            internal static readonly MethodInfo Refresh=AccessTools.Method(typeof(DiplomaticEmpireSummary),"SynchronizeBadges");
        }

        // RefreshMyGroup reads both level and timeout, RefreshTheirGroup reads only the
        // level. Never copy the currently focused Unity cursor into a different seat.
        private static int[] OwnBadgeTimeouts(TurnMetaAndVictoryState me,int[] levels)
        {
            try
            {
                object self=TryGetSimMajorEmpire(me.EmpireIndex);
                object diplomacy=self==null?null:FiMajorDeptForeignAffairs?.GetValue(self);
                if (diplomacy==null || ReputationPanel.Refresh==null)return null;
                object local=new DiplomaticEmpireSummary { OwnerEmpireIndex=me.EmpireIndex,Turn=me.Turn };
                ReputationPanel.Refresh.Invoke(local,new object[]{diplomacy});
                var row=(DiplomaticEmpireSummary)local;
                if (row.Turn!=me.Turn || row.OwnerEmpireIndex!=me.EmpireIndex || row.Badges==null ||
                    row.BadgesTimeOut==null || row.BadgesTimeOut.Length!=levels.Length || row.Badges.Length!=levels.Length)
                    return null;
                for (int i=0;i<levels.Length;i++)if (levels[i]!=row.Badges[i])return null;
                return row.BadgesTimeOut;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        internal static DiplomaticReputation Reputation(TurnMetaAndVictoryState me,MajorDiplomaticRelationDto peer,
            int[] levels,string displayed)
        {
            if (me==null || me.EmpireIndex<0 || levels==null || levels.Length!=(int)Badge.Count)return null;
            var result=new DiplomaticReputation {Viewer=me.EmpireIndex, Owner=peer?.OtherEmpireIndex??me.EmpireIndex,
                Turn=me.Turn, DisplayState=displayed};
            if(!result.Scoped(me,peer))return null;
            int[] clocks=peer==null && Array.Exists(levels,n=>n>0) ? OwnBadgeTimeouts(me,levels) : null;
            for (int i=0;i<levels.Length;i++)
            {
                if (levels[i]<=0 || !Enum.IsDefined(typeof(Badge),(Badge)i))continue;
                result.Badges.Add(new ReputationBadge { Name=((Badge)i).ToString(),Level=levels[i],
                    RemainingTurns=clocks!=null && clocks[i]>=0 ? (int?)clocks[i] : null });
            }
            return result.Scoped(me,peer)?result:null;
        }
    }
}
