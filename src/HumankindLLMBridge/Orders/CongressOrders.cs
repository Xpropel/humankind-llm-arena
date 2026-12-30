using System.Collections.Generic;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static GameActionResultDto DispatchCongress(int seat,int turn,string id,string type,string key,Dictionary<string,string> p)
        {
            if (ConsulateFacts.Expansion() != true)
                return Fail(id, type, "DiplomacyExpansionInactive: Congress requires DiplomacyExpansionPack (DLC6).");
            var v=SnapshotSyncHook.GetEmpireHumanView(seat,true,true);
            if (v?.Meta==null || !VoteBinding.Current(v.Meta) || v.Meta.Turn!=turn || v.Meta.EmpireIndex!=seat ||
                !p.TryGetValue("review",out string shown) ||
                VoteBinding.Select(v.Meta,v.Diplomacy.InternationalCongress,key,p,out string quote)==null || quote!=shown)
                return Fail(id,type,"Congress choice unavailable or changed. Inspect the current diplomacy panel.");
            OrderInternationalAction order=null;
            bool Current()=>SnapshotSyncHook.TryExecuteOnSandboxSyncThread(()=>
            {
                if (ConsulateFacts.Expansion() != true)return false;
                if (Amplitude.Mercury.Interop.AI.Snapshots.Game?.Turn!=turn)return false;
                var actor=FindMajorEmpire(seat);
                if (actor==null || !SnapshotSyncHook.MatchesLoad(v.Meta.LoadId) || !actor.IsAlive)return false;
                var latest=CongressFacts.Read(v.Meta,actor);
                var selected=VoteBinding.Select(v.Meta,latest,key,p,out string review);
                return selected!=null && review==shown &&
                    CongressFacts.BindCurrentBallot(v.Meta,actor,latest,selected,order);
            }, out bool ok) && ok;
            if (key=="start_civic_vote")
                return PostAndWaitOrder(seat,id,type,new OrderStartCivicVote{
                    CivicName=new StaticString(RequireString(p,"civicName"))},stillCurrent:Current);

            var op=ParseEnumRequired<InternationalAction>(RequireString(p,"action"));
            if (!IsAllowedHumanInternationalAction(op))return Fail(id,type,"Unsupported Congress choice.");
            order=new OrderInternationalAction{InternationalAction=op};
            if (op==InternationalAction.VoteForCivicChoiceIndex)order.CivicChoiceIndex=RequireInt(p,"civicChoiceIndex");
            if (op==InternationalAction.ContributeToIdeologicalConsensus)
                order.IdeologicalConsensusIndex=RequireInt(p,"ideologicalConsensusIndex");
            if (op==InternationalAction.BribeForCrisisVote || op==InternationalAction.BribeForCivicVote)
            {
                order.TargetedEmpireIndex=RequireInt(p,"targetedEmpireIndex");
                order.NumberOfBribeActions=RequireInt(p,"bribeCount");
            }
            return PostAndWaitOrder(seat,id,type,order,stillCurrent:Current);
        }
    }
}
