using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static GameActionResultDto PostBuyout(int seat,int turn,string id,string type,Order order,Func<bool> stillCurrent,ulong expectedId=0)
        {
            using var watch=SandboxOrderDiagnostics.OwnBuyoutObserver.Observe(order,seat,turn,activeCommand?.Load,id,type,expectedId);
            var ticket=PostAndWaitOrder(seat,id,type,order,stillCurrent:stillCurrent);
            watch?.Complete(ticket);
            return ticket;
        }
    }

    internal static partial class SandboxOrderDiagnostics
    {
        // A construction can be added, purchased, completed and removed between
        // two snapshots. Observe only the exact order registered by this caller.
        internal static partial class OwnBuyoutObserver
        {
            private sealed class ByReference : IEqualityComparer<Order>
            {
                public bool Equals(Order x,Order y)=>ReferenceEquals(x,y);
                public int GetHashCode(Order order)=>RuntimeHelpers.GetHashCode(order);
            }
            private static readonly ConcurrentDictionary<Order,Watch> Pending=new ConcurrentDictionary<Order,Watch>(new ByReference());
            [ThreadStatic] private static Watch active;
            private static volatile bool enabled;

            private static class Fields
            {
                internal static readonly Type Industry=AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfIndustry");
                internal static readonly FieldInfo Actor=Field(Industry,"majorEmpire");
                internal static readonly FieldInfo Bought=Field(ConstructionType,"HasBeenBoughtOut");
                internal static readonly FieldInfo Currency=Field(ConstructionType,"HasBeenBuyWith");
                internal static readonly FieldInfo Done=Field(ConstructionType,"Completed");
                internal static readonly FieldInfo Flags=Field(ConstructionType,"FailureFlags");
            }

            // Install separately from PatchAll. An unsupported version leaves the
            // observation unavailable without disabling game input or other patches.
            internal static bool Install(Harmony harmony)
            {
                try
                {
                    var industry=Fields.Industry;
                    var completed=AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEvent_ConstructionCompleted");
                    if(industry==null || completed==null || ConstructionType==null || ConstructionQueueType==null ||
                        Fields.Actor==null || Fields.Bought==null || Fields.Currency==null || Fields.Done==null ||
                        Fields.Flags==null || QueueBindings.RowIdentity==null || EditFields.Definition==null ||
                        EditFields.Position==null)return false;
                    var raised=AccessTools.Method(completed,"Raise",new[]{typeof(object),ConstructionQueueType,ConstructionType});
                    var methods=industry.GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance);
                    var processors=methods.Where(m=>m.Name.StartsWith("ProcessOrderBuyout",StringComparison.Ordinal) &&
                        m.ReturnType==typeof(void) && m.GetParameters().Length==1 &&
                        typeof(Order).IsAssignableFrom(m.GetParameters()[0].ParameterType)).ToArray();
                    var mark=methods.Where(m=>m.Name=="BuyoutConstruction" && m.ReturnType==typeof(void) &&
                        (m.GetParameters().Length==4 || m.GetParameters().Length==6) &&
                        m.GetParameters()[0].ParameterType==ConstructionQueueType && m.GetParameters()[1].ParameterType==typeof(int) &&
                        m.GetParameters()[2].ParameterType==Fields.Currency.FieldType).ToArray();
                    if(raised==null || !raised.IsStatic || mark.Length==0 || processors.Length==0)return false;
                    HarmonyMethod Hook(string name)=>new HarmonyMethod(typeof(OwnBuyoutObserver),name);
                    harmony.Patch(raised,postfix:Hook(nameof(Completed)));
                    foreach(var method in mark)harmony.Patch(method,postfix:Hook(nameof(Marked)));
                    foreach(var method in processors)
                        harmony.Patch(method,prefix:Hook(nameof(Begin)),finalizer:Hook(nameof(End)));
                    enabled=true;
                    InstallPayments(harmony);
                    InstallProjectReceipt(harmony);
                    return true;
                }
                catch(Exception){ CaptureDiagnostics.Unavailable(); return false; }
            }

            internal static Watch Observe(Order order,int seat,int turn,string load,string id,string action,ulong expectedId)
            {
                try
                {
                    if(!enabled || order==null || seat<0 || turn<0 || string.IsNullOrEmpty(id) ||
                        string.IsNullOrEmpty(load) || string.IsNullOrEmpty(SandboxAccess.GameId))return null;
                    var w=new Watch{Order=order,Action=action,ExpectedId=expectedId,Receipt=new OwnBuyoutCompletionDto{
                        ActionId=id,OrderType=order.GetType().Name,ViewerEmpireIndex=seat,Turn=turn,
                        GameId=SandboxAccess.GameId,LoadId=load}};
                    return Pending.TryAdd(order,w)?w:null;
                }
                catch(Exception){ CaptureDiagnostics.Unavailable(); return null; }
            }

            internal sealed class Watch : IDisposable
            {
                internal Order Order;
                internal string Action;
                internal ulong ExpectedId;
                internal OwnBuyoutCompletionDto Receipt;
                internal object Department,Queue,Owner,City;
                internal int Started,Marks,Events;
                internal bool Invalid;
                internal decimal? MoneyPaid,InfluencePaid;
                internal int? PopulationPaid;
                internal bool PaymentConflict;
                internal decimal? CompletionMoneyPaid,CompletionPopulationPaid;
                internal bool CompletionPaymentConflict;
                internal string Parent;
                internal decimal? ProjectPayment;
                internal volatile bool Finished;

                internal void Complete(GameActionResultDto ticket)
                {
                    // Take no lock on the simulation thread. The worker alone checks
                    // the load token after receiving the native ticket. Late observations
                    // cannot amend the reply or be reused by a later order.
                    try
                    {
                        if(!Finished || Invalid || Volatile.Read(ref Started)!=1 || Marks!=1 || Events!=1 ||
                            ticket?.ActionId!=Receipt.ActionId || ticket.ActionType!=Action || !ticket.Succeeded ||
                            ticket.IsTimeout || ticket.OrderType!=Receipt.OrderType || ticket.OrderResponse!="Valid" ||
                            ticket.PostOrderResponse!="Valid" || Receipt.GameId!=SandboxAccess.GameId ||
                            AISnapshots.Game?.Turn!=Receipt.Turn || !SnapshotSyncHook.MatchesLoad(Receipt.LoadId))return;
                        string mode=Receipt.Project?.BuyOutType??Receipt.HasBeenBuyWith;
                        bool paid=!PaymentConflict && BuyoutPaymentGuard.Matches(Receipt.OrderType,mode,
                            MoneyPaid,InfluencePaid,PopulationPaid);
                        if (Parent!=null && (Receipt.Project==null || !paid ||
                            Receipt.Project.PopulationBoughtOutPaidExact!=PopulationPaid))return;
                        if (paid)
                        {
                            Receipt.MoneyPaidExact=MoneyPaid;
                            Receipt.InfluencePaidExact=InfluencePaid;
                            Receipt.PopulationInvested=PopulationPaid;
                            if (Parent==null && !CompletionPaymentConflict)
                            {
                                Receipt.CompletionMoneyPaidExact=CompletionMoneyPaid;
                                Receipt.CompletionPopulationInvestedExact=CompletionPopulationPaid;
                            }
                        }
                        ticket.ObservedBuyout=Receipt;
                    }
                    catch(Exception){ CaptureDiagnostics.Unavailable(); }
                }
                public void Dispose()=>Pending.TryRemove(Order,out _);
            }

            private struct Context
            {
                internal Watch Previous,Current;
            }

            // Suppress the outer scope even when the nested order is unrelated.
            private static void Begin(object __instance,Order __0,out Context __state)
            {
                __state=new Context{Previous=active};
                active=null;
                try
                {
                    if(!enabled || __0==null || !Pending.TryGetValue(__0,out var watch) ||
                        !ReferenceEquals(watch.Order,__0) || Interlocked.Increment(ref watch.Started)!=1)return;
                    var row=watch.Receipt;
                    // Order itself has no common seat field. Bind the processor's
                    // actual empire to the selected city owner and the requested seat.
                    if(row.Turn!=AISnapshots.Game?.Turn || row.GameId!=SandboxAccess.GameId)return;
                    switch(__0)
                    {
                        case OrderBuyoutAvailableConstruction available:
                            row.SettlementGuid=available.SettlementGUID;
                            row.OrderCurrencyType=available.CurrencyType.ToString();
                            row.DefinitionName=available.ConstructibleName.ToString();
                            row.TileIndex=Site(available.WorldPosition);
                            break;
                        case OrderBuyoutAvailableConstructionWithPopulation pop:
                            row.SettlementGuid=pop.SettlementGUID;
                            row.DefinitionName=pop.ConstructibleName.ToString();
                            row.TileIndex=Site(pop.WorldPosition);
                            break;
                        case OrderBuyoutConstructionAt queued when queued.ConstructionIndex==0:
                            row.SettlementGuid=queued.SettlementGUID;
                            row.OrderCurrencyType=queued.CurrencyType.ToString();
                            row.ConstructionId=watch.ExpectedId;
                            break;
                        case OrderBuyoutConstructionWithPopulationAt byPopulation when byPopulation.ConstructionIndex==0:
                            row.SettlementGuid=byPopulation.SettlementGUID;
                            row.ConstructionId=watch.ExpectedId;
                            break;
                        default:return;
                    }
                    if(row.SettlementGuid==0 || (row.ConstructionId==0)==string.IsNullOrEmpty(row.DefinitionName))return;
                    watch.Department=__instance;
                    watch.Owner=Fields.Actor.GetValue(__instance);
                    watch.City=OwnedCity(row.ViewerEmpireIndex.Value,row.SettlementGuid);
                    if(watch.City==null || watch.Owner==null ||
                        !ReferenceEquals(watch.Owner,SandboxAccess.TryGetSimMajorEmpire(row.ViewerEmpireIndex.Value)))return;
                    watch.Queue=ReadReferenceEntity(FiSettlementConstructionQueue?.GetValue(watch.City));
                    if(watch.Queue==null || !SameCity(watch))return;
                    __state.Current=watch;
                    active=watch;
                }
                catch(Exception){ active=null; }
            }

            private static int? Site(WorldPosition p)=>p.IsWorldPositionValid()?(int?)p.ToTileIndex():null;
            private static bool SameCity(Watch w)=>
                ReferenceEquals(w.Owner,Fields.Actor.GetValue(w.Department)) &&
                ReferenceEquals(w.Owner,ReadReferenceEntity(QueueBindings.QueueCityOwner.GetValue(w.City))) &&
                ReferenceEquals(w.Queue,ReadReferenceEntity(FiSettlementConstructionQueue.GetValue(w.City)));

            // Capture the GUID actually marked by the native purchase. A second
            // completed row in the same queue cannot stand in for this selection.
            private static void Marked(object __instance,object __0,int __1)
            {
                var w=active;
                if(w==null || w.Invalid)return;
                try
                {
                    if(++w.Marks!=1 || !ReferenceEquals(__instance,w.Department) || !ReferenceEquals(__0,w.Queue) ||
                        !SameCity(w) || __1!=0)
                    { w.Invalid=true;return; }
                    var list=FiConstructionQueueConstructions?.GetValue(__0);
                    if(list==null || !(FiListOfStructLength?.GetValue(list) is int count) ||
                        !(FiListOfStructData?.GetValue(list) is Array data) || count>data.Length || __1>=count ||
                        !MatchRow(w,data.GetValue(__1),false))w.Invalid=true;
                }
                catch(Exception){w.Invalid=true;}
            }

            private static bool MatchRow(Watch w,object raw,bool completed)
            {
                var r=w.Receipt;
                if(raw==null || !ConstructionType.IsInstanceOfType(raw) ||
                    !(QueueBindings.RowIdentity.GetValue(raw) is ConstructionGUID guid) || (ulong)guid==0 ||
                    !(EditFields.Definition.GetValue(raw) is ConstructibleDefinition def) ||
                    !(EditFields.Position.GetValue(raw) is WorldPosition pos) ||
                    !(Fields.Done.GetValue(raw) is bool done) || done!=completed ||
                    !(Fields.Bought.GetValue(raw) is bool bought) || !bought ||
                    !(Fields.Flags.GetValue(raw) is ConstructionFailureFlags flags) || flags!=ConstructionFailureFlags.None ||
                    !(Fields.Currency.GetValue(raw) is Enum mode) || mode==null)return false;
                string observedCurrency=r.OrderCurrencyType;
                if (string.IsNullOrEmpty(observedCurrency) &&
                    (r.OrderType=="OrderBuyoutAvailableConstructionWithPopulation" ||
                     r.OrderType=="OrderBuyoutConstructionWithPopulationAt"))
                    observedCurrency="Population";
                if (string.IsNullOrEmpty(observedCurrency) || mode.ToString()!=observedCurrency)return false;
                string name=def.Name.ToString();
                int? tile=Site(pos);
                if(string.IsNullOrEmpty(name) || r.ConstructionId!=0 && r.ConstructionId!=(ulong)guid ||
                    r.DefinitionName!=null && (r.DefinitionName!=name || r.TileIndex!=tile))return false;
                r.ConstructionId=(ulong)guid;
                r.DefinitionName=name;
                r.TileIndex=tile;
                r.HasBeenBuyWith=mode.ToString();
                r.HasBeenBoughtOut=bought;
                r.Completed=done;
                r.FailureFlags=flags.ToString();
                return true;
            }

            // Inspect only the arguments supplied to this invocation. The game
            // reuses a global event object; that object must never be read here.
            private static void Completed(object[] __args)
            {
                var w=active;
                if(w==null || w.Invalid || w.Marks!=1)return;
                try
                {
                    if(__args==null || __args.Length!=3 || !ReferenceEquals(__args[0],w.Department) ||
                        !ReferenceEquals(__args[1],w.Queue))return;
                    object row=__args[2];
                    if(row==null || !(QueueBindings.RowIdentity.GetValue(row) is ConstructionGUID guid) ||
                        (ulong)guid!=w.Receipt.ConstructionId)return;
                    if(++w.Events!=1 || !SameCity(w) || !MatchRow(w,row,true))w.Invalid=true;
                }
                catch(Exception){w.Invalid=true;}
            }

            private static void End(Exception __exception,Context __state)
            {
                active=__state.Previous;
                var w=__state.Current;
                if(w==null || __exception!=null || w.Invalid || w.Marks!=1 || w.Events!=1)return;
                w.Finished=true;
            }
        }
    }
}
