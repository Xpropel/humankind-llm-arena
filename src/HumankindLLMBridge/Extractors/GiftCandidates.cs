using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class DiplomacyL1Access
    {
        // Redacted stale entities must never be recoverable from a public review token.
        private static readonly byte[] GiftNonce = NewGiftSecret();
        private static byte[] NewGiftSecret()
        {
            var bytes=new byte[32];
            using (var entropy=RandomNumberGenerator.Create())entropy.GetBytes(bytes);
            return bytes;
        }

        private static string GiftSeal(string scope,int viewer,GiftProposition gift,bool published,List<ulong> ids)
        {
            var body=FormattableString.Invariant($"{scope}|{viewer}|{published}|{gift.PoolAllocationIndex}|{gift.InitiatorEmpireIndex}|{gift.OtherEmpireIndex}|{gift.ProposedAtTurn}|{gift.CurrentPropositionStatus}|{gift.Money.Raw}|{gift.Influence.Raw}|{gift.EntityToGive==null}|{string.Join(",",ids)}");
            using (var mac=new HMACSHA256(GiftNonce))
                return BitConverter.ToString(mac.ComputeHash(Encoding.UTF8.GetBytes(body))).Replace("-","");
        }

        // GiftSnapshot.CopyProposedProposition and the two reply branches of
        // DiplomaticRelationHelper.ExecuteAction use only this relation's slot.
        // A private editor lives on the sender embassy and never qualifies here.
        internal static bool ReadPostedGift(object relation,int viewer,int peer,int turn,string scope,
            out GiftPropositionDto proposal)
        {
            proposal=null;
            if (viewer<0 || peer<0 || viewer==peer || turn<0 || relation==null || string.IsNullOrEmpty(scope))return false;
            try
            {
                if (!(GiftLeft?.GetValue(relation) is int left) || !(GiftRight?.GetValue(relation) is int right) ||
                    !((viewer==left && peer==right) || (viewer==right && peer==left)) ||
                    !(SubmittedGiftSlot?.GetValue(relation) is int slot))return false;
                if (slot<0)return true;
                var ancillary=FiSandboxDiplomaticAncillary?.GetValue(null);
                var pool=FiGiftAllocator?.GetValue(ancillary) as Amplitude.Mercury.PoolAllocator<GiftProposition>;
                if (pool==null || slot>=pool.Capacity)return false;
                var gift=pool[slot];
                string status=gift.CurrentPropositionStatus.ToString();
                if (!GiftBinding.PublishedSlot(viewer,peer,slot,gift.PoolAllocationIndex,gift.InitiatorEmpireIndex,
                    gift.OtherEmpireIndex,status,gift.ProposedAtTurn,turn) || gift.EntityToGive==null ||
                    !NativeValue.Cost(gift.Money) || !NativeValue.Cost(gift.Influence))return false;
                var ids=gift.EntityToGive.OrderBy(id=>id).ToList();
                // Native CheckGiftPropositionAgainstEntityChanges can empty EntityToGive while keeping
                // ProposedGiftPoolIndex occupied (allowing RefuseGift and blocking AcceptGift).
                if (ids.Any(id=>id==0))return false;
                // Published MaxValue is the non-editable marker for both parties.
                // The editable limits belong to FillCurrentProposition only.
                proposal=new GiftPropositionDto
                {
                    Review=GiftSeal(scope,viewer,gift,true,ids),
                    InitiatorEmpireIndex=gift.InitiatorEmpireIndex,OtherEmpireIndex=gift.OtherEmpireIndex,
                    IsInitiator=gift.InitiatorEmpireIndex==viewer,Status=status,ProposedAtTurn=gift.ProposedAtTurn,
                    MoneyExact=NativeValue.ExactPrice(gift.Money),InfluenceExact=NativeValue.ExactPrice(gift.Influence),
                    MoneyCurrent=(float)gift.Money,InfluenceCurrent=(float)gift.Influence,
                    AvailableEntities=ids.Select(id=>new GiftEntityOptionDto{EntityGuid=id,IsIncluded=true}).ToList()
                };
                return true;
            }
            catch (SnapshotSyncHook.SnapshotUnavailableException) { throw; }
            catch { SocietyRead.Unavailable(); return false; }
        }

        internal static OwnGiftDraftDto OwnDraft(GiftProposition draft,string scope)
        {
            if (string.IsNullOrEmpty(scope) || draft.PoolAllocationIndex<0 || draft.InitiatorEmpireIndex<0 ||
                draft.OtherEmpireIndex<0 || draft.OtherEmpireIndex==draft.InitiatorEmpireIndex ||
                draft.CurrentPropositionStatus!=TreatyStatus.None)return null;
            decimal? money=NativeValue.ExactPrice(draft.Money);
            decimal? influence=NativeValue.ExactPrice(draft.Influence);
            var ids=draft.EntityToGive?.OrderBy(i=>i).ToList() ?? new List<ulong>();
            bool invalid=draft.EntityToGive==null || !money.HasValue || !influence.HasValue;
            return new OwnGiftDraftDto { Sender=draft.InitiatorEmpireIndex,Recipient=draft.OtherEmpireIndex,
                Money=money,Influence=influence,CancelOnly=invalid,Entities=invalid?new List<ulong>():ids,
                Review=GiftSeal(scope,draft.InitiatorEmpireIndex,draft,false,ids) };
        }
    }

    internal static partial class CompleteHumanStateExtractor
    {
        private static bool IsEliminatedGiftState(string state) =>
            state == "PartialyEliminated" || state == "BothEliminated" || state == "Eliminated";

        private static void FillCurrentGift(EmpireCompleteHumanView view,MajorDiplomaticRelationDto relation,
            object nativeRelation)
        {
            int peer=relation.OtherEmpireIndex;
            if (relation.OtherIsAlive!=true || IsEliminatedGiftState(relation.DiplomaticState) ||
                !DiplomaticViewerRules.KnowsMajor(view.Meta,peer))return;
            if (!DiplomacyL1Access.ReadPostedGift(nativeRelation,view.Meta.EmpireIndex,peer,view.Meta.Turn,
                SnapshotSyncHook.CacheKey,out var posted))
            {
                SocietyRead.Unavailable();
                if (relation.AvailableActions.Any(a=>a.IsAvailable && (a.Action=="AcceptGift" || a.Action=="RefuseGift")) &&
                    !view.UnavailableSections.Contains("Domain10.Diplomacy"))
                    view.UnavailableSections.Add("Domain10.Diplomacy");
                return;
            }
            if (posted==null)return;
            for (int i=0;i<posted.AvailableEntities.Count;i++)
                posted.AvailableEntities[i]=DiplomacyRelationFacts.BuildGiftEntityOption(posted.AvailableEntities[i].EntityGuid,
                    posted.InitiatorEmpireIndex,posted.OtherEmpireIndex,view.DiagnosticsWarnings);
            if (GiftBinding.Posted(view.Meta,posted))view.Diplomacy.PendingGifts.Add(posted);
        }

        private static void FillGiftCandidates(EmpireCompleteHumanView view, MajorDiplomaticRelationDto relation)
        {
            if (!DiplomaticViewerRules.KnowsMajor(view.Meta,relation.OtherEmpireIndex))return;
            if (DiplomacyL1Access.TryGetOwnGiftDraft(view.Meta.EmpireIndex,relation.OtherEmpireIndex,out var draft))
            {
                relation.GiftDraft=DiplomacyL1Access.OwnDraft(draft,SnapshotSyncHook.CacheKey);
                if (relation.GiftDraft!=null && !GiftBinding.CanReview(view,relation))
                {
                    relation.GiftDraft.CancelOnly=true;
                    relation.GiftDraft.Entities.Clear();
                    if (!GiftBinding.CanReview(view,relation))relation.GiftDraft=null;
                    return;
                }
            }
            if (relation.OtherIsAlive!=true || IsEliminatedGiftState(relation.DiplomaticState))return;
            if (view.Settlements != null)
            {
                foreach (var s in view.Settlements)
                    if (s != null)
                    {
                        string expected = string.Equals(s.Status, "City", StringComparison.OrdinalIgnoreCase) ? "City"
                            : (string.Equals(s.Status, "Camp", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(s.Status, "Evolving", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(s.Status, "Relocating", StringComparison.OrdinalIgnoreCase)) ? "Camp"
                            : null;
                        if (expected != null) AddGiftCandidate(view, relation, s.SettlementGuid, expected);
                    }
            }
            if (view.Military?.OwnArmies != null)
            {
                foreach (var a in view.Military.OwnArmies)
                    if (a != null && a.OwnerEmpireIndex == view.Meta.EmpireIndex)
                        AddGiftCandidate(view, relation, a.ArmyGuid, "Army");
            }
        }

        private static void AddGiftCandidate(EmpireCompleteHumanView view, MajorDiplomaticRelationDto relation,
            ulong id, string expectedType)
        {
            if (id == 0 || !DiplomacyL1Access.TryGetGiftEntityInfo(id, view.Meta.EmpireIndex,
                    relation.OtherEmpireIndex, out var name, out var type, out var flags) ||
                type != expectedType) return;
            relation.GiftCandidates.Add(new GiftEntityOptionDto
            {
                EntityGuid = id, EntityName = name, GiftType = type, IsIncluded = relation.GiftDraft?.Entities.Contains(id)==true, FailureFlags = flags
            });
        }
    }
}
