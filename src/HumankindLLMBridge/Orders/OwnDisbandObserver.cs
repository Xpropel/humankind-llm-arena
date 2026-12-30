using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static GameActionResultDto PostDisband(int seat,int turn,string id,string type,int tile,Order order,
            Func<bool> stillCurrent,FormationSelection air=null)
        {
            using var watch=CompleteHumanStateExtractor.OwnDisbandObserver.Observe(order,seat,turn,activeCommand?.Load,id,type,tile,air);
            if (air!=null && watch==null)return Fail(id,type,"Cannot verify this squadron selection.");
            var ticket=PostAndWaitOrder(seat,id,type,order,stillCurrent:stillCurrent);
            watch?.Complete(ticket);
            return ticket;
        }
    }

    internal static partial class CompleteHumanStateExtractor
    {
        // Keep no history. The handler must receive the exact submitted object
        // and remove these members from this empire during this invocation.
        internal static partial class OwnDisbandObserver
        {
            private sealed class Identity : IEqualityComparer<Order>
            {
                public bool Equals(Order x,Order y)=>ReferenceEquals(x,y);
                public int GetHashCode(Order value)=>RuntimeHelpers.GetHashCode(value);
            }

            private static readonly ConcurrentDictionary<Order,Watch> Pending=new ConcurrentDictionary<Order,Watch>(new Identity());
            [ThreadStatic] private static Watch active;
            private static volatile bool enabled;
            private static FieldInfo actor,armies,units;

            internal static bool Install(Harmony harmony)
            {
                try
                {
                    var department=AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfDefense");
                    var releases=AccessTools.TypeByName("Amplitude.Mercury.Simulation.ArmyReleaseController");
                    var type=AccessTools.TypeByName("Amplitude.Mercury.Interop.ReleaseType");
                    if (department==null || releases==null || type==null || ArmySimType==null || EmpireSimType==null ||
                        FiUnitCollectionUnits==null || FiUnitCollectionWorldPos==null || PiArmyEmpireIndex==null ||
                        FiSimEntityGuidField==null)return false;
                    actor=AccessTools.Field(department,"Empire");
                    armies=AccessTools.Field(EmpireSimType,"Armies");
                    units=AccessTools.Field(EmpireSimType,"Units");
                    var u=AccessTools.Method(department,"ProcessOrderDisbandUnits",new[]{typeof(OrderDisbandUnits)});
                    var release=AccessTools.Method(releases,"AddArmyToReleasePool",new[]{ArmySimType,type});
                    if (actor==null || armies==null || units==null || u==null || release==null ||
                        u.IsStatic || u.ReturnType!=typeof(void))return false;
                    HarmonyMethod Hook(string name)=>new HarmonyMethod(typeof(OwnDisbandObserver),name);
                    harmony.Patch(release,postfix:Hook(nameof(Released)));
                    harmony.Patch(u,prefix:Hook(nameof(Begin)),finalizer:Hook(nameof(End)));
                    enabled=true;
                    airEnabled=InstallAir(harmony);
                    return true;
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
            }

            internal sealed class Watch : IDisposable
            {
                internal Order Order;
                internal string Action;
                internal OwnDisbandReceiptDto Receipt;
                internal ulong[] Selected;
                internal object Owner,Collection,Department;
                internal FormationSelection Air;
                internal int AirEvents;
                internal Dictionary<ulong,object> Source;
                internal int Calls,Releases;
                internal volatile bool Finished;

                internal void Complete(GameActionResultDto ticket)
                {
                    // Only the worker checks the load token. No API mutex or
                    // snapshot lock is acquired by the simulation callbacks.
                    try
                    {
                        if (!Finished || Volatile.Read(ref Calls)!=1 || ticket?.Succeeded!=true || ticket.IsTimeout ||
                            ticket.ActionId!=Receipt.ActionId || ticket.ActionType!=Action || ticket.OrderType!=Receipt.OrderType ||
                            ticket.OrderResponse!="Valid" || ticket.PostOrderResponse!="Valid" ||
                            Receipt.GameId!=SandboxAccess.GameId || AISnapshots.Game?.Turn!=Receipt.Turn ||
                            !SnapshotSyncHook.MatchesLoad(Receipt.LoadId))return;
                        ticket.ObservedDisband=Receipt;
                    }
                    catch (Exception) { CaptureDiagnostics.Unavailable(); }
                }
                public void Dispose()=>Pending.TryRemove(Order,out _);
            }

            internal static Watch Observe(Order order,int seat,int turn,string load,string id,string action,int tile,FormationSelection air)
            {
                try
                {
                    if (!enabled || order==null || seat<0 || turn<0 || tile<0 || string.IsNullOrEmpty(id) ||
                        string.IsNullOrEmpty(load) || string.IsNullOrEmpty(SandboxAccess.GameId))return null;
                    var r=new OwnDisbandReceiptDto{ActionId=id,GameId=SandboxAccess.GameId,LoadId=load,Turn=turn,
                        ViewerEmpireIndex=seat,TileIndex=tile,OrderType=order.GetType().Name};
                    if (!(order is OrderDisbandUnits u))return null;
                    var w=new Watch{Order=order,Action=action,Receipt=r,Air=air};
                    ulong source=u.UnitCollectionSimulationEntityGUID;
                    w.Selected=u.UnitGUIDsToDisband.Select(g=>(ulong)g).ToArray();
                    if (source==0 || w.Selected.Length==0 || w.Selected.Contains(0UL) ||
                        w.Selected.Distinct().Count()!=w.Selected.Length)return null;
                    if (air!=null)
                    {
                        if (!airEnabled || action!="disband_air_units" || !air.Air || air.Viewer!=seat ||
                            air.Formation!=source || air.Tile!=tile || air.Turn!=turn || air.GameId!=r.GameId ||
                            air.LoadId!=load || !w.Selected.All(x=>air.Units.Contains(x)))return null;
                        r.SquadronGuid=source;
                    }
                    else if (action=="disband_units")r.ArmyGuid=source;
                    else return null;
                    return Pending.TryAdd(order,w)?w:null;
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
            }

            private static Dictionary<ulong,object> Roster(object collection)
            {
                if (collection==null || !(AccessTools.Property(collection.GetType(),"Count")?.GetValue(collection) is int n) ||
                    n<0)return null;
                var result=new Dictionary<ulong,object>();
                foreach (var item in SandboxAccess.ReadReferenceCollection(collection))
                {
                    ulong id=TryGetUnitGuid(item);
                    if (id==0 || result.ContainsKey(id))return null;
                    result.Add(id,item);
                }
                return result.Count==n ? result : null;
            }

            private struct Context { internal Watch Previous,Current; }

            private static void Begin(object __instance,Order __0,out Context __state)
            {
                __state=new Context{Previous=active};
                active=null;
                try
                {
                    if (!enabled || __0==null || !Pending.TryGetValue(__0,out var w) ||
                        !ReferenceEquals(w.Order,__0) || Interlocked.Increment(ref w.Calls)!=1)return;
                    var r=w.Receipt;
                    ulong id=r.SquadronGuid??r.ArmyGuid;
                    if (AISnapshots.Game?.Turn!=r.Turn || SandboxAccess.GameId!=r.GameId ||
                        !(__0 is OrderDisbandUnits u) || (ulong)u.UnitCollectionSimulationEntityGUID!=id ||
                        !w.Selected.SequenceEqual(u.UnitGUIDsToDisband.Select(x=>(ulong)x)))return;
                    w.Department=__instance;
                    w.Owner=actor.GetValue(__instance);
                    if (w.Owner==null || !ReferenceEquals(w.Owner,SandboxAccess.TryGetSimMajorEmpire(r.ViewerEmpireIndex.Value)))return;
                    var own=Roster((w.Air!=null?squadrons:armies).GetValue(w.Owner));
                    if (own==null || !own.TryGetValue(id,out w.Collection))return;
                    if (w.Air!=null)
                    {
                        if (!MatchesAir(w.Air,w.Owner,w.Collection))return;
                    }
                    else if (!ArmySimType.IsInstanceOfType(w.Collection) ||
                        !(PiArmyEmpireIndex.GetValue(w.Collection) is int seat) || seat!=r.ViewerEmpireIndex ||
                        !(FiUnitCollectionWorldPos.GetValue(w.Collection) is WorldPosition pos) ||
                        !pos.IsWorldPositionValid() || pos.ToTileIndex()!=r.TileIndex)return;
                    w.Source=Roster(FiUnitCollectionUnits.GetValue(w.Collection));
                    var all=Roster(units.GetValue(w.Owner));
                    if (w.Source==null || w.Source.Count==0 || all==null ||
                        w.Source.Any(p=>!all.TryGetValue(p.Key,out var row) || !ReferenceEquals(row,p.Value)))return;
                    if (w.Selected.Any(member=>!w.Source.ContainsKey(member)))return;
                    r.UnitsBefore=w.Source.Count;
                    __state.Current=w;
                    active=w;
                }
                catch (Exception) { active=null; }
            }

            // Capture the argument of a release for this exact own army. Never
            // inspect the shared release pool or another formation's reason.
            private static void Released(object[] __args)
            {
                var w=active;
                if (w==null || w.Air!=null)return;
                try
                {
                    if (__args==null || __args.Length!=2 || !ReferenceEquals(w.Collection,__args[0]))return;
                    if (++w.Releases==1 && __args[1] is Enum reason)w.Receipt.ReleaseType=reason.ToString();
                }
                catch (Exception) { w.Releases=-1; }
            }

            private static void End(object __instance,Exception __exception,Context __state)
            {
                active=__state.Previous;
                var w=__state.Current;
                if (__exception!=null || w==null)return;
                try
                {
                    var r=w.Receipt;
                    if (!ReferenceEquals(actor.GetValue(__instance),w.Owner) ||
                        !ReferenceEquals(w.Owner,SandboxAccess.TryGetSimMajorEmpire(r.ViewerEmpireIndex.Value)) ||
                        SandboxAccess.GameId!=r.GameId || AISnapshots.Game?.Turn!=r.Turn)return;
                    var all=Roster(units.GetValue(w.Owner));
                    var own=Roster((w.Air!=null?squadrons:armies).GetValue(w.Owner));
                    if (all==null || own==null || w.Selected.Any(all.ContainsKey))return;
                    bool cleared=w.Source.Count==w.Selected.Length;
                    ulong id=r.SquadronGuid??r.ArmyGuid;
                    if (w.Air!=null && (w.AirEvents!=1 ||
                        r.SquadronEvent!=(cleared?Destroying:SizeChanged)))return;
                    if (cleared)
                    {
                        if (own.ContainsKey(id) || w.Air==null && (w.Releases!=1 || r.ReleaseType!="Disbanded"))return;
                    }
                    else
                    {
                        if (w.Releases!=0 || !own.TryGetValue(id,out var collection) || !ReferenceEquals(collection,w.Collection))return;
                        if (w.Air!=null && !AirIdentity(w.Air,w.Owner,collection))return;
                        var next=Roster(FiUnitCollectionUnits.GetValue(collection));
                        if (next==null || next.Count!=w.Source.Count-w.Selected.Length ||
                            next.Any(p=>!w.Source.TryGetValue(p.Key,out var old) || !ReferenceEquals(p.Value,old) ||
                                !all.TryGetValue(p.Key,out var row) || !ReferenceEquals(row,old) ||
                                w.Air!=null && !BelongsTo(p.Value,collection)))return;
                        r.UnitsRemaining=next.Count;
                    }
                    r.RemovedUnitGuids=w.Selected;
                    w.Finished=true;
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); }
            }
        }
    }
}
