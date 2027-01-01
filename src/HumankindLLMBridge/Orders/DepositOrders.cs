using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Stopwatch = System.Diagnostics.Stopwatch;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.World;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static GameActionResultDto InvestInDeposit(int seat,int turn,string id,string type,Dictionary<string,string> p)
        {
            var v=SnapshotSyncHook.GetEmpireHumanView(seat,true,true);
            if (v?.Meta?.EmpireIndex!=seat || v.Meta.Turn!=turn)
                return Fail(id,type,"Refresh the current player view.");
            StrictInput.Only(p,"tileIndex","depositIndex","buyout","review");
            bool build=RequireBool(p,"buyout");
            string review=RequireString(p,"review");
            var q=InvestorGuard.Match(v,p);
            var d=q!=null?InvestorGuard.Deposit(v,q.TileIndex):null;
            if (d==null)return Fail(id,type,"Choose a current observed Power Investor option.");
            bool Current()
            {
                if (!SnapshotSyncHook.MatchesLoad(v.Meta.LoadId))return false;
                return SnapshotSyncHook.TryExecuteOnSandboxSyncThread(()=>
                {
                    var me=FindMajorEmpire(seat);
                    if (!SandboxAccess.InvestorMeter(me,turn,out var meter,out var department) ||
                        meter==null || meter.FailureFlags!="None")return false;
                    var latest=SandboxAccess.InvestorQuote(me,department,d);
                    if (latest==null || latest.FailureFlags!="None" || latest.AffinityFlags!="None")return false;
                    // A matching review binds the quote, not the branch of the native order.
                    // Never switch order type or guess a new native outcome.
                    switch (latest.Outcome)
                    {
                        case "BuildExtractorForMe":
                        case "BuildExtractorForOtherMajor":
                        case "BuildExtractorForMinorFaction":
                            if (!build)return false;
                            break;
                        case "InvestInMyExtractor":
                        case "InvestInOtherMajorExtractor":
                        case "InvestInMinorExtractor":
                            if (build)return false;
                            break;
                        default: return false;
                    }
                    return InvestorGuard.Review(meter,latest,build)==review;
                }, out bool ok) && ok;
            }
            Order order=build?
                (Order)new OrderResourceDepositInvestmentBuyout{ DepositIndex=q.DepositIndex }:
                new OrderResourceDepositInvestment{ DepositIndex=q.DepositIndex };
            return PostAndWaitOrder(seat,id,type,order,stillCurrent:Current);
        }

        private static GameActionResultDto BuyAvailableConstruction(int seat,int turn,string id,string type,Dictionary<string,string> p)
        {
            StrictInput.Only(p,"settlementGuid","constructibleName","tileIndex","column","row","currency","review");
            ulong settlement=ResolveSettlementGuid(p);
            var name=RequireString(p,"constructibleName");
            string review=p.ContainsKey("review") ? RequireString(p,"review") : null;
            int? optTile=review==null ? ResolveOptionalTileIndex(p) : (int?)ResolveRequiredTileIndex(p);
            int tile=optTile.HasValue ? optTile.Value : -1;
            var currency=RequireString(p,"currency");
            if (currency!="Money" && currency!="Influence" && currency!="Population")
                throw new PlayerInputError("Select Money, Influence or Population.");
            long tQuoteStart=Stopwatch.GetTimestamp();
            long? tQueueStart=null,tQueueEnd=null,tReviewStart=null,tReviewEnd=null,tDispatchStart=null,tDispatchEnd=null;
            bool CheckBuyoutAllowed(out string reason)
            {
                reason=null;
                if (AISnapshots.Game?.Turn!=turn || tile>=0 && !OwnSite(seat,settlement,tile))
                {
                    reason="DepositTurnOrOwnerMismatch: settlement or tile is no longer owned on the current turn; refresh your settlement panel.";
                    return false;
                }
                var city=FindOwnSettlementForSpawn(seat,settlement);
                if (city?.Empire?.EmpireIndex!=seat)
                {
                    reason="BuyoutSettlementMissing: owned settlement not found for current empire; refresh your settlement panel.";
                    return false;
                }
                // A reviewed extractor is a separate seat quote and need not appear
                // in the ordinary construction menu. All other requests must be
                // bound by a unique native definition and its position requirement.
                if (review==null)
                {
                    if (city.AvailableConstructions==null)
                    {
                        reason="BuyoutCatalogMissing: settlement available constructions are unavailable; refresh your settlement panel.";
                        return false;
                    }
                    ConstructibleDefinition match=null;
                    string matchFlags=string.Empty;
                    foreach(var entry in city.AvailableConstructions)
                    {
                        var definition=entry.ConstructibleDefinition;
                        if(definition==null || definition.Name.ToString()!=name)continue;
                        if(match!=null)
                        {
                            reason="BuyoutDuplicateCatalogEntry: multiple catalog entries matched "+name+".";
                            return false;
                        }
                        match=definition;
                        matchFlags=NativeFlags.Describe(entry.FailureFlags);
                    }
                    if (match==null || match.IsPositionable!=(tile>=0))
                    {
                        reason="BuyoutDefinitionMismatch: "+name+" is missing or does not match the site position requirement.";
                        return false;
                    }
                    if (!SandboxLegalityAccess.IsDirectBuyoutChannelAllowedOnLiveSettlement(
                        seat,settlement,match,matchFlags,currency,out string catalogBlockDetail))
                    {
                        reason="Direct "+currency+" buyout is not allowed by native settlement UI rules ("+catalogBlockDetail+").";
                        return false;
                    }
                    return true;
                }
                var copy=new SettlementCompleteState{SettlementGuid=settlement};
                CompleteHumanStateExtractor.PopulateDepositDevelopmentOptions(copy,city,FindMajorEmpire(seat),AISnapshots.World);
                var option=copy.DepositDevelopmentOptions.Find(t=>t.TileIndex==tile && t.ExtractorDefinitionName==name);
                if (option==null)
                {
                    reason="DepositOptionNotFound: revealed extractor quote for "+name+" at tile "+tile+" is missing in settlement "+settlement+"; refresh map_city/settlement panel.";
                    return false;
                }
                tReviewStart=Stopwatch.GetTimestamp();
                string liveReview=OutpostPurchase.Review(seat,turn,settlement,option,currency);
                tReviewEnd=Stopwatch.GetTimestamp();
                if (liveReview!=review)
                {
                    reason="DepositReviewChanged: live deposit quote for "+name+" ("+currency+") at tile "+tile+" changed since snapshot; refresh map_city/settlement panel.";
                    return false;
                }
                ConstructibleDefinition extractorDef=null;
                string extractorFlags=string.Empty;
                if (city.AvailableConstructions!=null)
                {
                    foreach(var entry in city.AvailableConstructions)
                    {
                        var definition=entry.ConstructibleDefinition;
                        if(definition==null || definition.Name.ToString()!=name)continue;
                        if(extractorDef!=null)
                        {
                            reason="BuyoutDuplicateCatalogEntry: multiple catalog entries matched "+name+".";
                            return false;
                        }
                        extractorDef=definition;
                        extractorFlags=NativeFlags.Describe(entry.FailureFlags);
                    }
                }
                if (extractorDef==null)
                {
                    var db=Amplitude.Framework.Databases.GetDatabase<ConstructibleDefinition>(false);
                    if (db!=null && db.TryGetValue(new StaticString(name),out var found))
                        extractorDef=found;
                }
                if (extractorDef==null || extractorDef.IsPositionable!=(tile>=0))
                {
                    reason="BuyoutDefinitionMismatch: "+name+" is missing or does not match the site position requirement.";
                    return false;
                }
                if (!SandboxLegalityAccess.IsDirectBuyoutChannelAllowedOnLiveSettlement(
                    seat,settlement,extractorDef,extractorFlags,currency,out string reviewBlockDetail))
                {
                    reason="Direct "+currency+" buyout is not allowed by native settlement UI rules ("+reviewBlockDetail+").";
                    return false;
                }
                return true;
            }
            // Reviewed deposit quotes hash fields populated only on the Sandbox sync thread
            // (SandboxLegalityAccess.ReadDepositPurchaseDetails). Run reviewed checks there so
            // OutpostPurchase.Review evaluates the exact live sync-thread quote without nesting CityRead.Locked.
            bool RunBuyoutCheck(out string failureReason,Func<bool> life=null)
            {
                tQueueStart=Stopwatch.GetTimestamp();
                if (review==null)
                {
                    string localReason=null;
                    bool allowed=CityRead.Locked(()=>CheckBuyoutAllowed(out localReason) && (life==null || life()));
                    tQueueEnd=Stopwatch.GetTimestamp();
                    failureReason=allowed ? null : localReason;
                    return allowed;
                }
                string syncReason;
                bool dispatched=SnapshotSyncHook.TryExecuteOnSandboxSyncThread(
                    ()=>CheckBuyoutAllowed(out string r) ? null : r, out syncReason);
                tQueueEnd=Stopwatch.GetTimestamp();
                if (!dispatched)
                {
                    failureReason="DepositSyncDispatchUnavailable: could not verify live deposit quote on the Sandbox sync thread; refresh and retry.";
                    return false;
                }
                failureReason=syncReason;
                return syncReason==null;
            }
            string FormatTimingTag(bool timeoutOrUnavailable,bool enteredPost)
            {
                string Ms(long? a,long? b)=>a.HasValue && b.HasValue
                    ? (((b.Value-a.Value)*1000.0)/Stopwatch.Frequency).ToString("0.#",CultureInfo.InvariantCulture)
                    : "n/a";
                long nowTicks=Stopwatch.GetTimestamp();
                string sub=timeoutOrUnavailable ? (enteredPost ? "unknown/verify" : "false") : (enteredPost ? "true" : "false");
                return " [R15Timing: quoteMs="+Ms(tQuoteStart,tQueueEnd)+
                       ", queueMs="+Ms(tQueueStart,tQueueEnd)+
                       ", reviewMs="+Ms(tReviewStart,tReviewEnd)+
                       ", dispatchMs="+Ms(tDispatchStart,tDispatchEnd ?? nowTicks)+
                       ", totalMs="+Ms(tQuoteStart,nowTicks)+
                       ", budgetMs="+DefaultOrderTimeoutMs+
                       ", submitted="+sub+"]";
            }
            string upfrontChannelError;
            bool upfrontOk=RunBuyoutCheck(out upfrontChannelError);
            if (!upfrontOk && upfrontChannelError!=null)
            {
                bool isSyncUnavail=upfrontChannelError.StartsWith("DepositSyncDispatchUnavailable:",StringComparison.Ordinal);
                return Fail(id,type,isSyncUnavail ? upfrontChannelError+FormatTimingTag(true,false) : upfrontChannelError);
            }
            var lifeAtDispatch=activeCommand?.ExtendedCityLife;
            bool Current()
            {
                if (RunBuyoutCheck(out string reason,lifeAtDispatch))return true;
                if (insideOrderCheck && reason!=null)checkIssue=reason;
                return false;
            }
            var position=tile>=0 ? new WorldPosition(tile) : WorldPosition.Invalid;
            Order purchase=currency=="Population"
                ? (Order)new OrderBuyoutAvailableConstructionWithPopulation
                {
                    SettlementGUID=new SimulationEntityGUID(settlement),ConstructibleName=new StaticString(name),
                    WorldPosition=position
                }
                : new OrderBuyoutAvailableConstruction
                {
                    SettlementGUID=new SimulationEntityGUID(settlement),ConstructibleName=new StaticString(name),
                    WorldPosition=position,CurrencyType=ParseEnumRequired<OrderBuyoutAvailableConstruction.CurrencyTypes>(currency)
                };
            tDispatchStart=Stopwatch.GetTimestamp();
            var result=PostBuyout(seat,turn,id,type,purchase,Current);
            tDispatchEnd=Stopwatch.GetTimestamp();
            if (result!=null && (result.IsTimeout || string.Equals(result.OrderResponse,"Timeout",StringComparison.OrdinalIgnoreCase)))
            {
                bool enteredPost=activeCommand!=null && activeCommand.EnteredPost;
                result.Message=(result.Message??string.Empty)+FormatTimingTag(true,enteredPost);
            }
            return result;
        }
    }
}
