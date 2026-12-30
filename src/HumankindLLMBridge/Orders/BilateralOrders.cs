using System;
using System.Collections.Generic;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Interop.AI;
using HumankindArena.Contracts;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        // Called on the game thread immediately before dispatch. Re-read this
        // viewer's embassy. The same button can refer to a new counteroffer.
        private static bool CurrentEmbassy(int me,int peer,int turn,string scope,DiplomaticAction choice,
            Dictionary<string,string> parameters,EmpireCompleteHumanView demandViewer=null) =>
            SocietyCurrent(me,turn,_=>CurrentEmbassyLocked(me,peer,turn,scope,choice,parameters,demandViewer));

        private static bool CurrentEmbassyLocked(int me,int peer,int turn,string scope,DiplomaticAction choice,
            Dictionary<string,string> parameters,EmpireCompleteHumanView demandViewer=null)
        {
            if (peer<0 || me==peer || AISnapshots.Game?.Turn!=turn ||
                string.IsNullOrWhiteSpace(scope) || SnapshotSyncHook.CacheKey!=scope)return false;
            var actor=FindMajorEmpire(me);
            if (actor?.EmbassiesByEmpireIndex==null || peer>=actor.EmbassiesByEmpireIndex.Length)return false;
            var embassy=actor.EmbassiesByEmpireIndex[peer];
            if (embassy==null || !embassy.IsKnown || embassy.OwnerEmpireIndex!=me ||
                embassy.OtherEmpireIndex!=peer || embassy.AvailableDiplomaticActions==null)return false;
            bool actionable=false;
            foreach (var row in embassy.AvailableDiplomaticActions)
                if (row.Action==choice)
                    actionable=true;
            if (!actionable)return false;
            string action=choice.ToString();
            if (DemandBinding.IsResponse(action))
            {
                if (demandViewer?.Meta?.EmpireIndex!=me || demandViewer.Meta.Turn!=turn ||
                    !parameters.TryGetValue("review",out string quote) || string.IsNullOrWhiteSpace(quote))return false;
                var rows=new List<DemandDto>();
                var claimant=choice==DiplomaticAction.WithdrawDemands?actor:FindMajorEmpire(peer);
                if (claimant==null || !claimant.IsAlive)return false;
                // R7-B2: DemandBinding.Review resolves territory gains via synchronous L1
                // World.TerritoryInfo (WorldL1Pools) / AISnapshots.World.Territories without requiring PresentationData.
                var ui=CompleteHumanStateExtractor.HasSynchronousTerritoryLookup()
                    ? null
                    : Amplitude.Mercury.Interop.Snapshots.GameSnapshot?.PresentationData;
                if (!CompleteHumanStateExtractor.AppendMajorDemandsForViewer(rows,claimant,
                    choice==DiplomaticAction.WithdrawDemands?peer:me,demandViewer,ui,loadScope:scope) ||
                    choice==DiplomaticAction.AcceptDemands && !CompleteHumanStateExtractor.AppendMajorDemandsForViewer(rows,actor,peer,demandViewer,ui,loadScope:scope))
                    return false;
                return DemandBinding.Review(demandViewer.Meta,rows,peer,action)==quote;
            }
            bool gift=choice==DiplomaticAction.AcceptGift || choice==DiplomaticAction.RefuseGift;
            if (!gift && !EmbassyBinding.IsReply(action))return true;
            if (!parameters.TryGetValue("review",out var expected) || string.IsNullOrWhiteSpace(expected))return false;
            if (gift)
            {
                return DiplomacyL1Access.TryGetRelationContext(me,peer,out var relation,out _) &&
                    DiplomacyL1Access.ReadPostedGift(relation,me,peer,turn,scope,out var offer) &&
                    offer!=null && (choice!=DiplomaticAction.AcceptGift || GiftBinding.HasContents(offer)) &&
                    expected==GiftBinding.Receipt(me,peer,offer);
            }
            var rel=embassy.Relation;
            if (rel==null)return false;
            bool agreement=IsAgreementReplyAction(choice);
            var p=agreement ? rel.Agreement.PropositionInfo : rel.Treaty.PropositionInfo;
            string category=agreement ? rel.Agreement.PropositionCategory.ToString() : rel.Treaty.TreatyType.ToString();
            return expected==EmbassyBinding.Offer(me,peer,category,p.Status.ToString(),
                p.EmpireIndexWhoInitiated,p.EmpireIndexWhoNeedToSign,p.TurnWhenProposed,NativeValue.Price(p.Bribe),NativeValue.ExactPrice(p.Bribe));
        }

        private static bool IsAgreementReplyAction(DiplomaticAction choice)
        {
            switch (choice)
            {
                case DiplomaticAction.SignAgreement:
                case DiplomaticAction.CounterAgreement:
                case DiplomaticAction.IgnoreAgreement:
                case DiplomaticAction.InsultAgreement:
                    return true;
                default:
                    return false;
            }
        }
    }
}
