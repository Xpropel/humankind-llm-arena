using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmpire=Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    internal static partial class CongressFacts
    {
        private static readonly Type SandboxType=AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly FieldInfo InternationalField=SandboxType==null?null:AccessTools.Field(SandboxType,"InternationalAncillary");
        private static readonly FieldInfo NativeCrises=InternationalField==null?null:AccessTools.Field(InternationalField.FieldType,"CrisisVoteInfos");
        private static readonly FieldInfo NativeCivics=InternationalField==null?null:AccessTools.Field(InternationalField.FieldType,"CivicVoteInfos");

        private static bool UniqueActiveCivic(ArrayWithFrame<InternationalCivicVoteInfo> entries,int row)
        {
            if (row<0 || entries.Data==null || row>=entries.Length || entries.Length>entries.Data.Length ||
                !entries[row].IsActive())return false;
            for (int i=0;i<entries.Length;i++)
                if (i!=row && entries[i].IsActive())return false;
            return true;
        }

        // Neither the native slot nor its ordering crosses the player boundary.
        // Each ambiguous public label is entirely excluded from selectable rows.
        private static SortedDictionary<string,int> VisibleSlots(TurnMetaAndVictoryState m,
            ArrayWithFrame<InternationalCrisisVoteInfo> source,out bool complete)
        {
            var result=new SortedDictionary<string,int>(StringComparer.Ordinal);
            var ambiguous=new HashSet<string>(StringComparer.Ordinal);
            complete=source.Length>=0 && source.Length<=(source.Data?.Length??0);
            for (int i=0;i<source.Length && i<(source.Data?.Length??0);i++)
            {
                var c=source[i];
                if (c.PoolAllocationIndex!=i || (!c.IsActive() && !c.IsWaitingForResult()) ||
                    !DiplomaticViewerRules.KnowsMajor(m,c.DeclaratorEmpireIndex) ||
                    !DiplomaticViewerRules.KnowsMajor(m,c.TargetedEmpireIndex))continue;
                var key=VoteBinding.CrisisKey(m,c.DeclaratorEmpireIndex,c.TargetedEmpireIndex,c.TurnBegin,c.TurnEnd);
                if (key==null){complete=false;continue;}
                if (ambiguous.Contains(key))continue;
                if (result.ContainsKey(key))
                {
                    result.Remove(key);
                    ambiguous.Add(key);
                    complete=false;
                    continue;
                }
                result.Add(key,i);
            }
            return result;
        }

        // Called immediately before posting, on the game thread under SocietyCurrent.
        // The selected response must still point to the same unique, active native
        // ballot. A stale simulation/snapshot pair fails without guessing an index.
        internal static bool BindCurrentBallot(TurnMetaAndVictoryState m,AIEmpire actor,InternationalVoteStateDto latest,
            CongressOptionDto option,OrderInternationalAction order)
        {
            var intl=AISnapshots.International;
            if (intl==null || actor==null || actor.EmpireIndex!=m.EmpireIndex ||
                !VoteBinding.Current(m) || option==null || option.ViewerEmpireIndex!=m.EmpireIndex)return false;
            if (option.Action=="ContributeToIdeologicalConsensus")return true;
            try
            {
                var native=InternationalField?.GetValue(null);
                if (native==null)return false;
                if (!VoteBinding.CrisisAction(option.Action))
                {
                    if (!(NativeCivics?.GetValue(native) is ArrayWithFrame<InternationalCivicVoteInfo> votes) ||
                        votes.Frame!=intl.CivicVoteInfos.Frame || votes.Length>(votes.Data?.Length??0))return false;
                    if (option.Action=="start_civic_vote")
                    {
                        for (int i=0;i<votes.Length;i++)if (votes[i].IsActive())return false;
                        return latest.ActiveCivicVote==null && !intl.AnyActiveCivicVote;
                    }
                    int index=intl.ActiveCivicVoteIndex;
                    if (!UniqueActiveCivic(votes,index) || latest.ActiveCivicVote==null)return false;
                    var c=votes[index];
                    var card=latest.ActiveCivicVote;
                    return c.CivicName.ToString()==card.CivicName && c.TurnBegin==card.TurnBegin && c.TurnEnd==card.TurnEnd &&
                        DiplomaticViewerRules.KnownMajorOrUnknown(m,c.SessionLeaderEmpireIndex)==card.SessionLeaderEmpireIndex &&
                        In(c.MajorEmpireBallots,m.EmpireIndex) && !c.MajorEmpireBallots[m.EmpireIndex].HasVoted();
                }
                if (order==null || option.CrisisSelection==null ||
                    !(NativeCrises?.GetValue(native) is Amplitude.Mercury.PoolAllocator<InternationalCrisisVoteInfo> pool) ||
                    pool.Frame!=intl.CrisisVoteInfos.Frame)return false;
                var slots=VisibleSlots(m,intl.CrisisVoteInfos,out var complete);
                if (!complete || !slots.TryGetValue(option.CrisisSelection,out int slot) ||
                    slot<0 || slot>=pool.Capacity)return false;
                var crisis=pool[slot];
                if (crisis.PoolAllocationIndex!=slot || !crisis.IsActive() ||
                    VoteBinding.CrisisKey(m,crisis.DeclaratorEmpireIndex,crisis.TargetedEmpireIndex,
                        crisis.TurnBegin,crisis.TurnEnd)!=option.CrisisSelection ||
                    !In(crisis.MajorEmpireBallots,m.EmpireIndex) || crisis.MajorEmpireBallots[m.EmpireIndex].HasVoted())return false;
                order.CrisisVoteIndex=slot;
                return true;
            }
            catch (SnapshotSyncHook.SnapshotUnavailableException) { throw; }
            catch { SocietyRead.Unavailable(); return false; }
        }
    }
}
