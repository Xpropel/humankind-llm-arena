using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Amplitude;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // A zero-supply item can leave the buyer's market as soon as the
        // final licence is removed. Follow that exact submitted order only.
        internal static class OwnLicenseObserver
        {
            private static readonly object TableLock = new object();
            private static readonly ConditionalWeakTable<OrderSetTradeResourceAccessCount,Watch> Pending=
                new ConditionalWeakTable<OrderSetTradeResourceAccessCount,Watch>();
            private static FieldInfo actor;
            private static MethodInfo relation,exchange;
            private static volatile bool enabled;

            internal static bool Install(Harmony harmony)
            {
                try
                {
                    var department=AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfResources");
                    if (department==null || TradeRouteReflection.TTradeController==null ||
                        TradeRouteReflection.TExternalTradeRelation==null)return false;
                    var handler=AccessTools.Method(department,"ProcessOrderSetTradeResourceAccessCount",
                        new[]{typeof(OrderSetTradeResourceAccessCount)});
                    actor=AccessTools.Field(department,"Empire");
                    relation=AccessTools.Method(TradeRouteReflection.TTradeController,"GetExternalTradeRelation",
                        new[]{typeof(int),typeof(int)});
                    exchange=AccessTools.Method(TradeRouteReflection.TExternalTradeRelation,"GetExternalTradeExchange",
                        new[]{typeof(int)});
                    if (handler==null || handler.ReturnType!=typeof(void) || handler.IsStatic || actor==null ||
                        relation==null || exchange==null || TradeRouteReflection.FiTradeController==null ||
                        TradeRouteReflection.FiLeftEmpireIndex==null || TradeRouteReflection.FiRightEmpireIndex==null ||
                        TradeRouteReflection.FiExBuyerEmpire==null || TradeRouteReflection.FiExSellerEmpire==null ||
                        TradeRouteReflection.PiRefEmpireEntity==null || TradeRouteReflection.MiExGetBoughtAccess==null)
                        return false;
                    harmony.Patch(handler,prefix:new HarmonyMethod(typeof(OwnLicenseObserver),nameof(Begin)),
                        postfix:new HarmonyMethod(typeof(OwnLicenseObserver),nameof(End)));
                    enabled=true;
                    return true;
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
            }

            internal sealed class Watch : IDisposable
            {
                internal OrderSetTradeResourceAccessCount Order;
                internal OwnLicenseChangeDto Receipt;
                internal object Department,Exchange;
                internal int Expected,Calls,Returns;
                internal volatile bool Finished;
                internal void Complete(GameActionResultDto ticket)
                {
                    try
                    {
                        if (!Finished || Volatile.Read(ref Calls)!=1 || Volatile.Read(ref Returns)!=1 ||
                            ticket?.Succeeded!=true || ticket.IsTimeout || ticket.ActionId!=Receipt.ActionId ||
                            ticket.ActionType!="trade_resource" || ticket.OrderType!=nameof(OrderSetTradeResourceAccessCount) ||
                            ticket.PostOrderResponse!="Valid" || ticket.OrderResponse!="Valid" ||
                            SandboxAccess.GameId!=Receipt.GameId || AISnapshots.Game?.Turn!=Receipt.Turn ||
                            !SnapshotSyncHook.MatchesLoad(Receipt.LoadId))return;
                        ticket.ObservedLicenseChange=Receipt;
                    }
                    catch (Exception) { CaptureDiagnostics.Unavailable(); }
                }
                public void Dispose() { lock (TableLock) Pending.Remove(Order); }
            }

            internal static Watch Observe(OrderSetTradeResourceAccessCount order,EmpireCompleteHumanView view,
                string id,TradedResourceOfferDto row,string quote)
            {
                try
                {
                    var meta=view?.Meta;
                    if (!enabled || order==null || order.Value!=0 || row==null || row.PurchasedCount<=0 ||
                        meta==null || meta.Turn<0 || meta.EmpireIndex<0 || order.OtherEmpireIndex<0 ||
                        order.OtherEmpireIndex==meta.EmpireIndex || !DiplomaticViewerRules.KnowsTradePartner(view,order.OtherEmpireIndex) ||
                        row.ResourceType!=order.ResourceType.ToString() || string.IsNullOrWhiteSpace(row.ResourceName) ||
                        string.IsNullOrEmpty(meta.LoadId) || string.IsNullOrEmpty(meta.GameId) || meta.GameId!=SandboxAccess.GameId ||
                        string.IsNullOrEmpty(id) || quote?.Length!=64)return null;
                    var r=new OwnLicenseChangeDto{GameId=meta.GameId,LoadId=meta.LoadId,ActionId=id,Turn=meta.Turn,
                        ViewerEmpireIndex=meta.EmpireIndex,OtherEmpireIndex=order.OtherEmpireIndex,
                        ResourceType=row.ResourceType,ResourceName=row.ResourceName,ReviewedQuote=quote};
                    var w=new Watch{Order=order,Receipt=r,Expected=row.PurchasedCount};
                    lock (TableLock) Pending.Add(order,w);
                    return w;
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
            }

            // No snapshot lock on the simulation thread. Read the same
            // buyer-side property that the original method reads and writes.
            private static int? Read(object owner,Watch w,out object entry)
            {
                entry=null;
                var r=w.Receipt;
                var order=w.Order;
                int viewer=r.ViewerEmpireIndex.Value,other=r.OtherEmpireIndex.Value;
                if (SandboxAccess.GameId!=r.GameId || AISnapshots.Game?.Turn!=r.Turn ||
                    order.Value!=0 || order.ResourceType.ToString()!=r.ResourceType || order.OtherEmpireIndex!=other)return null;
                object buyer=actor.GetValue(owner);
                if (buyer==null || !ReferenceEquals(buyer,SandboxAccess.TryGetSimMajorEmpire(viewer)))return null;
                object seller=SandboxAccess.TryGetSimEmpire(other);
                if (seller==null || ReferenceEquals(buyer,seller))return null;
                var pair=relation.Invoke(TradeRouteReflection.FiTradeController.GetValue(null),new object[]{viewer,other});
                if (pair==null || !(TradeRouteReflection.FiLeftEmpireIndex.GetValue(pair) is int left) ||
                    !(TradeRouteReflection.FiRightEmpireIndex.GetValue(pair) is int right) ||
                    !(left==viewer && right==other || right==viewer && left==other))return null;
                entry=exchange.Invoke(pair,new object[]{viewer});
                if (entry==null ||
                    !ReferenceEquals(buyer,TradeRouteReflection.PiRefEmpireEntity.GetValue(TradeRouteReflection.FiExBuyerEmpire.GetValue(entry))) ||
                    !ReferenceEquals(seller,TradeRouteReflection.PiRefEmpireEntity.GetValue(TradeRouteReflection.FiExSellerEmpire.GetValue(entry))))return null;
                if (!(TradeRouteReflection.MiExGetBoughtAccess.Invoke(entry,new object[]{order.ResourceType}) is FixedPoint count))return null;
                return TradeBinding.LicenseCount(NativeValue.Exact(count));
            }

            private static void Begin(object __instance,OrderSetTradeResourceAccessCount __0)
            {
                try
                {
                    if (!enabled || __0==null)return;
                    Watch w;
                    bool found;
                    lock (TableLock) found=Pending.TryGetValue(__0,out w);
                    if (!found || Interlocked.Increment(ref w.Calls)!=1)return;
                    var amount=Read(__instance,w,out var entry);
                    if (amount!=w.Expected)return;
                    w.Department=__instance;
                    w.Exchange=entry;
                    w.Receipt.PreviousPurchasedCount=amount;
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); }
            }

            private static void End(object __instance,OrderSetTradeResourceAccessCount __0)
            {
                try
                {
                    if (!enabled || __0==null)return;
                    Watch w;
                    bool found;
                    lock (TableLock) found=Pending.TryGetValue(__0,out w);
                    if (!found || Interlocked.Increment(ref w.Returns)!=1 || Volatile.Read(ref w.Calls)!=1 ||
                        !ReferenceEquals(w.Department,__instance) || w.Receipt.PreviousPurchasedCount!=w.Expected)return;
                    var amount=Read(__instance,w,out var entry);
                    if (amount!=0 || !ReferenceEquals(w.Exchange,entry))return;
                    w.Receipt.PurchasedCount=amount;
                    w.Finished=true;
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); }
            }
        }
    }
}
