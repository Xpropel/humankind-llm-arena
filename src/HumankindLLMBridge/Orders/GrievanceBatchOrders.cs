using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal static partial class DiplomacyL1Access
    {
        private static class BatchMethods
        {
            internal static readonly FieldInfo Available=SimAmbassyType==null?null:
                AccessTools.Field(SimAmbassyType,"AvailableGrievances");
            internal static readonly MethodInfo Check=BaseDiplomaticStateType==null?null:
                AccessTools.Method(BaseDiplomaticStateType,"CheckPrerequisitesFor",new[]{
                    typeof(DiplomaticGrievanceAction),typeof(int),
                    typeof(DiplomaticGrievanceActionFailureFlags).MakeByRefType(),
                    typeof(DiplomaticGrievanceActionFailureFlags[]).MakeByRefType()});
        }

        // The UI's four-parameter read writes to a fresh local array. The
        // processor uses the same embassy slots and skips entries with failures.
        internal static bool TryBatchSlots(object relation,object own,int viewer,int peer,
            DiplomaticGrievanceAction action,out List<int> ids)
        {
            ids=null;
            try
            {
                if(viewer<0 || peer<0 || viewer==peer || relation==null || own==null ||
                    ActionPreview.Left?.GetValue(relation) is not int left ||
                    ActionPreview.Right?.GetValue(relation) is not int right ||
                    !(left==viewer && right==peer || left==peer && right==viewer) ||
                    !ReferenceEquals(own,MiGetEmpireEmbassy?.Invoke(relation,new object[]{viewer})) ||
                    !(BatchMethods.Available?.GetValue(own) is AvailableGrievanceCollection available) ||
                    available.Count<=0)return false;
                var state=FiRelationDiplomaticState?.GetValue(relation);
                if(state==null || BatchMethods.Check==null)return false;
                var all=new HashSet<int>();
                for(int i=0;i<available.Count;i++)if(available[i]<0 || !all.Add(available[i]))return false;
                object[] args={action,viewer,DiplomaticGrievanceActionFailureFlags.None,null};
                if(!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() => BatchMethods.Check.Invoke(state,args), out object checkResult) ||
                    !(checkResult is int usable) || usable<=0 ||
                    !(args[2] is DiplomaticGrievanceActionFailureFlags global) ||
                    global!=DiplomaticGrievanceActionFailureFlags.None ||
                    !(args[3] is DiplomaticGrievanceActionFailureFlags[] flags) || flags.Length!=available.Count)return false;
                var result=new List<int>();
                for(int slot=0;slot<available.Count;slot++)
                    if(flags[slot]==DiplomaticGrievanceActionFailureFlags.None)result.Add(available[slot]);
                if(usable!=result.Count)return false;
                ids=result;
                return true;
            }
            catch(Exception){ CaptureDiagnostics.Unavailable(); return false; }
        }

        // Snapshot only the local allocator, as the local half of
        // DiplomaticRelationDetailInfo.SynchronizeGrievancesAndDemands does.
        internal static bool TryOwnBatchPool(int viewer,out DiplomaticGrievanceInfo[] entries)
        {
            entries=null;
            try
            {
                var me=SandboxAccess.TryGetSimMajorEmpire(viewer);
                if(me==null)return false;
                var dept=AccessTools.Field(me.GetType(),"DepartmentOfForeignAffairs")?.GetValue(me);
                if(dept==null)return false;
                var pool=AccessTools.Field(dept.GetType(),"GrievanceAllocator")?.GetValue(dept);
                if(pool==null)return false;
                var copy=AccessTools.Method(pool.GetType(),"CopyTo",new[]{
                    typeof(ArrayWithFrame<DiplomaticGrievanceInfo>).MakeByRefType(),typeof(int)});
                if(copy==null)return false;
                object[] args={default(ArrayWithFrame<DiplomaticGrievanceInfo>),0};
                copy.Invoke(pool,args);
                entries=((ArrayWithFrame<DiplomaticGrievanceInfo>)args[0]).Data;
                return entries!=null;
            }
            catch(Exception){ CaptureDiagnostics.Unavailable(); return false; }
        }
    }

    internal static partial class OrderExecutor
    {
        private static GameActionResultDto PostGrievanceBatch(int viewer,int turn,string id,string type,
            Dictionary<string,string> p)
        {
            GameActionResultDto Reject()=>Fail(id,type,"Review the complete current list of your grievances with this empire.");
            var observation=SnapshotSyncHook.Player(viewer,true,true);
            var view=observation?.View;
            if(view?.Meta==null || view.Meta.EmpireIndex!=viewer || view.Meta.Turn!=turn)return Reject();
            var batch=GrievanceBatch.Checked(view,p);
            if(batch==null)return Reject();
            int peer=batch.Other;
            var action=batch.Action==GrievanceBatch.Demand?DiplomaticGrievanceAction.CreateDemand:
                DiplomaticGrievanceAction.RenounceGrievance;
            bool Current()=>SnapshotSyncHook.TryExecuteOnSandboxSyncThread(()=>
            {
                if(Amplitude.Mercury.Interop.AI.Snapshots.Game?.Turn!=turn)return false;
                var me=FindMajorEmpire(viewer);
                if(me==null || !SnapshotSyncHook.MatchesLoad(view.Meta.LoadId) || !me.IsAlive || me.EmbassiesByEmpireIndex==null ||
                    peer<0 || peer>=me.EmbassiesByEmpireIndex.Length || me.DiplomaticGrievances.Data==null ||
                    me.DiplomaticGrievances.Length>me.DiplomaticGrievances.Data.Length)return false;
                var embassy=me.EmbassiesByEmpireIndex[peer];
                if(embassy==null || embassy.OtherEmpire==null || embassy.OtherEmpire.EmpireIndex!=peer ||
                    !embassy.OtherEmpire.IsAlive ||
                    !DiplomaticViewerRules.BoundContact(viewer,peer,embassy.OwnerEmpireIndex,
                    embassy.OtherEmpireIndex,embassy.IsKnown) ||
                    !DiplomacyL1Access.TryGetRelationContext(viewer,peer,out var relation,out var own) ||
                    !DiplomacyL1Access.TryBatchSlots(relation,own,viewer,peer,action,out var ids) ||
                    ids.Count!=batch.Rows.Count || !DiplomacyL1Access.TryOwnBatchPool(viewer,out var pool))return false;
                for(int i=0;i<ids.Count;i++)
                {
                    int slot=ids[i];
                    var captured=batch.Rows[i];
                    if(slot!=captured.Index || slot<0 || slot>=pool.Length || slot>=me.DiplomaticGrievances.Length ||
                        !GrievanceIdentity.TryTarget(observation,viewer,peer,captured,out ulong entity))return false;
                    bool Matches(DiplomaticGrievanceInfo g)=>g.IsAllocated && g.PoolAllocationIndex==slot &&
                        g.MyEmpireIndex==viewer && g.OtherEmpireIndex==peer && !g.Renounced &&
                        !g.OverridedByDemand && g.DemandIndex<0 && g.TurnWhenObserved==captured.TurnCreated &&
                        g.MaxDuration==captured.MaxDuration && g.GrievanceType.ToString()==captured.GrievanceType &&
                        (ulong)g.EntityGUID==entity && g.DemandGainType.ToString()==captured.TargetGainType &&
                        observation.MatchesGrievanceTerms(captured,g.DemandGain.GainGuid,g.DemandGain.GainParam,
                            StaticString.IsNullOrEmpty(g.DemandGain.GainParamName)?"":g.DemandGain.GainParamName.ToString());
                    if(!Matches(pool[slot]) || !Matches(me.DiplomaticGrievances[slot]))return false;
                }
                return true;
            }, out bool ok) && ok;
            if(!Current())return Reject();
            return PostAndWaitOrder(viewer,id,type,new OrderExecuteGrievanceActionBatch
                { OtherEmpireIndex=peer,GrievanceAction=action },stillCurrent:Current);
        }
    }
}
