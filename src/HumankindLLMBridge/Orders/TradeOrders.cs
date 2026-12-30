using System;
using System.Collections.Generic;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Interop.AI;
using Amplitude.Mercury.Simulation;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Data.World;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static GameActionResultDto PostReviewedTrade(int viewer,int turn,string actionId,string actionType,
            Dictionary<string,string> args)
        {
            GameActionResultDto Decline()=>Fail(actionId,actionType,"Review current visible trade offers. No licenses were changed.");
            int other=RequireInt(args,"otherEmpireIndex");
            var v=SnapshotSyncHook.GetEmpireHumanView(viewer,true,true);
            if (v==null || v.Meta.EmpireIndex!=viewer || v.Meta.Turn!=turn || viewer==other || other<0)return Decline();
            if (!TradeBinding.TryGetKnownTradePartner(v,other,out var peer,out _) || peer==null ||
                !args.TryGetValue("quote",out var quote) || string.IsNullOrWhiteSpace(quote) ||
                TradeBinding.ReviewedOrder(peer,args,v.Economy?.MoneyStockExact)!=quote)return Decline();
            var rows=TradeBinding.Rows(peer,args);
            if (rows.Count==0)return Decline();
            bool category=args.ContainsKey("buyAllCategory");
            bool hasCount=args.ContainsKey("count");
            int total=hasCount ? RequireInt(args,"count") : 0;
            if (category==hasCount || !category && (rows.Count!=1 || total<0 || rows[0].PurchasedCount<0 ||
                total==rows[0].PurchasedCount || total<rows[0].PurchasedCount &&
                !string.Equals(rows[0].DecreaseTradeFailures,"None",StringComparison.OrdinalIgnoreCase)))return Decline();
            var chosen=new HashSet<int>();
            foreach (var row in rows)
            {
                if (!Enum.TryParse(row.ResourceType,true,out ResourceType id) || (int)id<0 ||
                    !string.Equals(row.ResourceType,id.ToString(),StringComparison.OrdinalIgnoreCase) ||
                    !chosen.Add((int)id))return Decline();
            }
            bool CurrentTrade()=>SocietyCurrent(viewer,turn,me=>
            {
                if (!SnapshotSyncHook.MatchesLoad(v.Meta.LoadId))return false;
                var data=AISnapshots.Trade?.TradePerMajorEmpire;
                if (!me.IsAlive || me.EmbassiesByEmpireIndex==null ||
                    data==null || viewer<0 || viewer>=data.Length)return CheckUnavailable();
                if (other < me.EmbassiesByEmpireIndex.Length)
                {
                    var embassy=me.EmbassiesByEmpireIndex[other];
                    if (embassy==null || !DiplomaticViewerRules.BoundContact(viewer,other,embassy.OwnerEmpireIndex,
                            embassy.OtherEmpireIndex,embassy.IsKnown))return false;
                }
                else
                {
                    var minors=AISnapshots.Game?.MinorEmpires;
                    if (minors==null)return CheckUnavailable();
                    Amplitude.Mercury.Interop.AI.Entities.MinorEmpire minor=null;
                    for (int m=0;m<minors.Length;m++)
                    {
                        var candidate=minors[m];
                        if (candidate!=null && candidate.EmpireIndex==other){minor=candidate;break;}
                    }
                    if (minor==null || !minor.IsAlive || (minor.MajorEmpireMet & me.EmpireBits)==0 ||
                        minor.RelationPerMajorEmpire==null || viewer>=minor.RelationPerMajorEmpire.Length)return false;
                }
                if (!TradeBinding.TryPartner(data[viewer].ExternalPerEmpire,viewer,other,
                    row=>row.OtherEmpireIndex,out var trade) || trade.ResourceInfos==null)return CheckUnavailable();
                var live=CompleteHumanStateExtractor.ReadVisibleTrade(me,trade,false);
                if(live!=null && TradeBinding.ReviewedOrder(live,args,NativeValue.Exact(me.MoneyStock))==quote)return true;
                if(insideOrderCheck)checkIssue="TradeReviewChanged";
                return false;
            });
            // B1 (engine payout quirk): OrderBuyAllTradeResourceAccesses under-pays or mis-routes
            // payouts when >= 2 unpurchased rows exist or the seller is a vassal (VassalToLiege /
            // VassalToExternal). TradeOrders intentionally keeps buyAllCategory forwarding intact
            // and defers strict per-resource blocking to opt-in policy while CliHost, TradeValidator,
            // and Observer surface and audit the quirk.
            // B2 (lock verified): OrderClearBoughtResourceAccesses stays completely absent from
            // non-test src/ (0 constructors); reductions go through OrderSetTradeResourceAccessCount
            // (and carry zero refund per B12).
            if (category)
                return PostAndWaitOrder(viewer,actionId,actionType,new OrderBuyAllTradeResourceAccesses{
                    OtherEmpireIndex=other,ResourceCategory=ParseEnumRequired<ResourceCategory>(args["buyAllCategory"])},stillCurrent:CurrentTrade);
            var order=new OrderSetTradeResourceAccessCount{
                OtherEmpireIndex=other,ResourceType=ParseEnumRequired<ResourceType>(rows[0].ResourceType),Value=total};
            using (var watch=CompleteHumanStateExtractor.OwnLicenseObserver.Observe(order,v,actionId,rows[0],quote))
            {
                var ticket=PostAndWaitOrder(viewer,actionId,actionType,order,stillCurrent:CurrentTrade);
                watch?.Complete(ticket);
                return ticket;
            }
        }
    }
}
