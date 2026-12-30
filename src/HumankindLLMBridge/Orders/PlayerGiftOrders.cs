using System;
using System.Collections.Generic;
using System.Globalization;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        // OrderUpdateGiftFimsInfo (Id=194) packs FixedPoint through IEEE-754 Single (Raw / 1000f -> ReadSingle * 1000f).
        // MaxExactSingleWireGiftAmount = 2^24 / 1000 = 16,777.216 is the hard upper bound, NOT contiguous milli-unit precision:
        // Single ULP exceeds 0.001 above 8,192 / 16,384 (e.g., 16,777.214 packs to 16,777.21484375f -> 16,777.215).
        // The runtime check (wireUnpacked != value.Raw) below rejects any non-exact value inside this cap.
        internal const decimal MaxExactSingleWireGiftAmount = 16_777.216m;

        private static FixedPoint ReadGiftAmount(Dictionary<string,string> p)
        {
            string raw=RequireString(p,"amount");
            int scale=FixedPoint.One.Raw;
            if (scale<=0 || !decimal.TryParse(raw,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var amount)
                || amount<0 || amount>=int.MaxValue/(decimal)scale ||
                decimal.Truncate(amount*scale)!=amount*scale)
                throw new PlayerInputError("Use an exact nonnegative amount representable by the game.");
            if (amount>MaxExactSingleWireGiftAmount)
                throw new PlayerInputError(
                    $"Gift amount {raw} exceeds the exact IEEE-754 Single wire limit (<= {MaxExactSingleWireGiftAmount:0.###}) for OrderUpdateGiftFimsInfo (Id=194).");
            int whole=decimal.ToInt32(amount);
            int fraction=decimal.ToInt32((amount-whole)*scale);
            var value=(FixedPoint)whole+FixedPoint.Epsilon*fraction;
            if (value.Raw!=amount*scale)throw new PlayerInputError("Amount did not round-trip exactly.");
            float wirePacked=(float)((float)value.Raw/(float)scale);
            float wireScaled=(float)(wirePacked*(float)scale);
            int wireUnpacked=(int)Math.Round((double)wireScaled,MidpointRounding.AwayFromZero);
            if (float.IsNaN(wirePacked) || float.IsInfinity(wirePacked) || wireUnpacked!=value.Raw)
                throw new PlayerInputError(
                    $"Gift amount {raw} does not round-trip exactly through IEEE-754 Single wire packing for OrderUpdateGiftFimsInfo (Id=194).");
            return value;
        }

        private static GameActionResultDto SubmitPlayerGift(int sender,int peer,int turn,string id,string type,
            string op,Dictionary<string,string> p)
        {
            string scope=SnapshotSyncHook.CacheKey;
            GameActionResultDto Stale()=>Fail(id,type,"Check the current gift editor for this recipient.");
            if (peer<0 || peer==sender || string.IsNullOrEmpty(scope))return Stale();
            if (op=="open")
            {
                StrictInput.Only(p,"op","otherEmpireIndex");
                var start=DiplomaticAction.StartToFillGiftProposition;
                return PostAndWaitOrder(sender,id,type,new OrderDiplomaticAction
                {
                    OtherEmpireIndex=peer,DiplomaticAction=start
                },stillCurrent:()=>CurrentEmbassy(sender,peer,turn,scope,start,p) &&
                    CityRead.Locked(()=>!DiplomacyL1Access.TryGetOwnGiftDraft(sender,peer,out _)));
            }

            // Resolve the slot from the sender's own bilateral draft. Never accept a pool index from a client.
            string review=RequireString(p,"review");
            int slot=-1;
            bool Own(GiftProposition draft)=>DiplomacyL1Access.OwnDraft(draft,scope)?.Review==review;
            if (!MainThreadWork.TryRun(()=>
            {
                if (SnapshotSyncHook.CacheKey==scope && DiplomacyL1Access.TryGetOwnGiftDraft(sender,peer,out var draft)
                    && Own(draft))slot=draft.PoolAllocationIndex;
            },DefaultOrderTimeoutMs,out _) || slot<0)return Stale();
            bool Current()
            {
                if (scope!=SnapshotSyncHook.CacheKey)return false;
                return CityRead.Locked(()=>
                {
                    if (Amplitude.Mercury.Interop.AI.Snapshots.Game?.Turn!=turn || !DiplomacyL1Access.TryGetOwnGiftDraft(sender,peer,out var live)
                        || live.PoolAllocationIndex!=slot || !Own(live))return false;
                    if (op=="cancel")return true;
                    if (live.EntityToGive==null || DiplomacyL1Access.OwnDraft(live,scope)?.CancelOnly!=false)return false;
                    foreach (ulong item in live.EntityToGive)
                        if (!IsOwnSettlementGuid(sender,item) && FindOwnArmy(sender,item)==null)return false;
                    return true;
                });
            }

            switch (op)
            {
                case "amount":
                    StrictInput.Only(p,"op","otherEmpireIndex","review","currency","amount");
                    var currency=ParseEnumRequired<GiftFimsInfo.CurrencyTypes>(RequireString(p,"currency"));
                    if (currency!=GiftFimsInfo.CurrencyTypes.Money && currency!=GiftFimsInfo.CurrencyTypes.Influence)throw new PlayerInputError("Choose a gift currency.");
                    return PostAndWaitOrder(sender,id,type,new OrderUpdateGiftFimsInfo
                    {
                        GiftPropositionIndex=slot,Currency=currency,Amount=ReadGiftAmount(p)
                    },stillCurrent:Current);
                case "entity":
                    StrictInput.Only(p,"op","otherEmpireIndex","review","entityGuid","include");
                    ulong entity=RequireUlong(p,"entityGuid");
                    bool include=RequireBool(p,"include");
                    bool AssetCurrent()
                    {
                        if (scope!=SnapshotSyncHook.CacheKey)return false;
                        return CityRead.Locked(()=>
                        {
                            if (!Current() || (!IsOwnSettlementGuid(sender,entity) && FindOwnArmy(sender,entity)==null))return false;
                            if (!DiplomacyL1Access.TryGetOwnGiftDraft(sender,peer,out var live) ||
                                live.EntityToGive==null || live.EntityToGive.Contains(entity)==include)return false;
                            // The actor owns the asset and this draft. Let the native order report eligibility.
                            return true;
                        });
                    }
                    return PostAndWaitOrder(sender,id,type,new OrderUpdateGiftInfo
                    {
                        GiftPropositionIndex=slot,EntityGuid=new SimulationEntityGUID(entity),Include=include
                    },stillCurrent:AssetCurrent);
                case "cancel":
                case "propose":
                    StrictInput.Only(p,"op","otherEmpireIndex","review");
                    return PostAndWaitOrder(sender,id,type,new OrderDiplomaticAction
                    {
                        OtherEmpireIndex=peer,
                        DiplomaticAction=op=="cancel" ? DiplomaticAction.CancelGiftProposition : DiplomaticAction.ProposeGift
                    },stillCurrent:()=>Current() && (op=="cancel" ||
                        CurrentEmbassy(sender,peer,turn,scope,DiplomaticAction.ProposeGift,p)));
                default:return Stale();
            }
        }
    }
}
