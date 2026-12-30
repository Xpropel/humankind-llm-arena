using System;
using System.Reflection;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using IBillet=Amplitude.Mercury.Sandbox.IBillet;
using PostOrderTicket=Amplitude.Mercury.Sandbox.PostOrderTicket;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    // Observe the exact direct command only. Never search the map or infer
    // a settlement from the defender, the siege leader, or a hidden cell.
    internal static class OwnDistrictEngagement
    {
        private static readonly object Gate=new object();
        // An in-flight order is retained only inside the caller's using block.
        // Match by reference even if the engine recycles an id or overrides Equals.
        private sealed class ReferenceOrder : IEqualityComparer<OrderCreateBattle>
        {
            public bool Equals(OrderCreateBattle x,OrderCreateBattle y)=>ReferenceEquals(x,y);
            public int GetHashCode(OrderCreateBattle key)=>RuntimeHelpers.GetHashCode(key);
        }
        private static readonly Dictionary<OrderCreateBattle,Watch> Pending=
            new Dictionary<OrderCreateBattle,Watch>(new ReferenceOrder());
        [ThreadStatic] private static Watch active;
        private static volatile bool enabled;
        internal static bool Enabled=>enabled;
        private static volatile string state="NotInstalled";
        // Count only observer faults. Never expose native object content or exception text.
        internal enum Fault { Reporting, Registration, Observation, Opening, Opened, Confirmation, Ticket, Begin, Finish }
        private static readonly int[] Faults=new int[(int)Fault.Finish+1];
        internal static int FailureCount(Fault fault)=>System.Threading.Volatile.Read(ref Faults[(int)fault]);
        private static void Failed(Fault fault)=>System.Threading.Interlocked.Increment(ref Faults[(int)fault]);
        private static Type armyType,districtType,battleType;
        private static FieldInfo entityId,battleId;
        private static PropertyInfo armySeat;
        private const BindingFlags Instance=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;

        internal static void InstallAndReport(Harmony harmony,Action<string> report)
        {
            try{Install(harmony);}
            catch(Exception){enabled=false;state="Unavailable";Failed(Fault.Registration);}
            try{report?.Invoke(nameof(OwnDistrictEngagement)+" "+state);}
            catch(Exception){Failed(Fault.Reporting);}
        }

        internal static void Disable()
        {
            enabled=false;
            state="Disabled";
        }

        private static bool Registered(Harmony owner,MethodBase native,string prefix,string postfix,string finalizer)
        {
            var table=Harmony.GetPatchInfo(native);
            if(table==null || string.IsNullOrEmpty(owner.Id))return false;
            bool Matches(HarmonyLib.Patch patch,string name)=>patch.owner==owner.Id &&
                patch.PatchMethod?.DeclaringType==typeof(OwnDistrictEngagement) && patch.PatchMethod.Name==name;
            return table.Prefixes.Count(p=>Matches(p,prefix))==1 &&
                (postfix==null || table.Postfixes.Count(p=>Matches(p,postfix))==1) &&
                (finalizer==null || table.Finalizers.Count(p=>Matches(p,finalizer))==1);
        }

        internal static bool Install(Harmony harmony)
        {
            state="Unsupported";
            bool installed=enabled;
            enabled=false;
            try
            {
                Type Native(string name)=>typeof(OrderCreateBattle).Assembly.GetType("Amplitude.Mercury.Simulation."+name);
                var target=Native("ISimulationTargetToBattle");
                var department=Native("DepartmentOfBattles");
                var entity=Native("SimulationEntity");
                armyType=Native("Army");districtType=Native("District");battleType=Native("Battle");
                if(target==null || department==null || entity==null || armyType==null || districtType==null ||
                    battleType==null || !entity.IsAssignableFrom(armyType) || !entity.IsAssignableFrom(districtType) ||
                    !target.IsAssignableFrom(armyType) || !target.IsAssignableFrom(districtType))return false;
                entityId=entity.GetField("GUID",Instance);
                battleId=battleType.GetField("GUID",Instance);
                armySeat=armyType.GetProperty("EmpireIndex",Instance);
                var processor=department.GetMethod("ProcessOrderCreateBattle",Instance|BindingFlags.DeclaredOnly,
                    null,new[]{typeof(OrderCreateBattle)},null);
                var init=battleType.GetMethod("Initialize",Instance|BindingFlags.DeclaredOnly,
                    null,new[]{target,target,typeof(bool)},null);
                if(entityId?.FieldType!=typeof(SimulationEntityGUID) || battleId?.FieldType!=typeof(SimulationEntityGUID) ||
                    armySeat?.PropertyType!=typeof(int) || !armySeat.CanRead ||
                    processor?.ReturnType!=typeof(void) || init?.ReturnType!=typeof(void))return false;
                HarmonyMethod Hook(string name)=>new HarmonyMethod(typeof(OwnDistrictEngagement),name);
                state="RegistrationFailed";
                if(!installed && (harmony.Patch(init,prefix:Hook(nameof(Opening)),postfix:Hook(nameof(Opened)))==null ||
                    harmony.Patch(processor,prefix:Hook(nameof(Begin)),finalizer:Hook(nameof(End)))==null))return false;
                state="RegistrationUnverified";
                if(!Registered(harmony,init,nameof(Opening),nameof(Opened),null) ||
                    !Registered(harmony,processor,nameof(Begin),null,nameof(End)))return false;
                state="Enabled";
                enabled=true;
                return true;
            }
            catch(Exception){enabled=false;state="RegistrationException";Failed(Fault.Registration);return false;}
        }

        internal sealed class Watch:IDisposable
        {
            internal OrderCreateBattle Order;
            internal int Seat,Turn,Tile,Starts,Openings,Completions;
            internal MatchSnapshotLifetime Scope;
            internal object Instance,ActorInstance,TargetInstance;
            internal ulong Actor,Target,Battle;
            internal string Key,Action,Type;
            internal bool Invalid,Finished,Closed,TicketBound;
            internal uint TicketNumber,Serial;

            internal bool Routed()=>Order is IBillet b && b.TargetEmpireIndex==Seat &&
                TicketNumber!=0 && b.TicketNumber==TicketNumber && b.Serial==Serial;

            internal bool Current()=>!Closed && !Invalid && enabled && ReferenceEquals(Scope,SnapshotSyncHook.ObservedBattleScope) &&
                !SnapshotSyncHook.Closing && Scope!=null && !Scope.Closed && Scope.CacheKey==Key &&
                AISnapshots.Game?.Turn==Turn && !Order.UseInstantResolve &&
                (ulong)Order.AttackerArmyGUID==Actor && (ulong)Order.TargetGUID==Target;

            internal ulong Confirm(GameActionResultDto result,int seat,int turn,string key,ulong actor,ulong target,string kind)
            {
                lock(Gate)
                {
                    try
                    {
                        if(!Finished || !Current() || !TicketBound || !Routed() || Starts!=1 || Openings!=1 || Completions!=1 || Battle==0 ||
                            Seat!=seat || Turn!=turn || Key!=key || Actor!=actor || Target!=target || kind!="MainBorough" ||
                            result==null || !result.Succeeded || result.IsTimeout || result.ActionId!=Action ||
                            result.ActionType!=Type || result.OrderType!="OrderCreateBattle" ||
                            result.OrderResponse!="Valid" || result.PostOrderResponse!="Valid" || result.PostOrderResponseValue!=1 ||
                            !string.IsNullOrEmpty(result.EngagementReceipt) || result.SubmittedTargetTile!=Tile || result.SubmittedTargetKind!=kind ||
                            !Pending.TryGetValue(Order,out var watch) || !ReferenceEquals(watch,this))return 0;
                        Closed=true;
                        Pending.Remove(Order);
                        return Battle;
                    }
                    catch(Exception){Invalid=true;Failed(Fault.Confirmation);return 0;}
                }
            }

            public void Dispose()
            {
                lock(Gate)
                {
                    Closed=true;
                    if(Pending.TryGetValue(Order,out var watch) && ReferenceEquals(watch,this))Pending.Remove(Order);
                }
            }
        }

        internal static Watch Observe(Order order,int seat,int turn,string key,string id,string action,
            ulong actor,ulong target,int tile,string kind)
        {
            try
            {
                if(!enabled || kind!="MainBorough" || order?.GetType()!=typeof(OrderCreateBattle) ||
                    actor==0 || target==0 || actor==target || seat<0 || turn<1 || tile<0 ||
                    string.IsNullOrEmpty(key) || string.IsNullOrEmpty(id) || string.IsNullOrEmpty(action))return null;
                var direct=(OrderCreateBattle)order;
                var watch=new Watch{Order=direct,Scope=SnapshotSyncHook.ObservedBattleScope,Key=key,
                    Seat=seat,Turn=turn,Action=id,Type=action,Actor=actor,Target=target,Tile=tile};
                lock(Gate)
                {
                    if(watch.Scope==null || !watch.Current())return null;
                    if(Pending.TryGetValue(direct,out var existing)){existing.Invalid=true;return null;}
                    if(Pending.Count>=64){Failed(Fault.Observation);return null;}
                    Pending.Add(direct,watch);
                }
                return watch;
            }
            catch(Exception){Failed(Fault.Observation);return null;}
        }

        // Called only after the normal ticket path reports success. There is no wait or retry here.
        internal static void Accepted(OrderCreateBattle order,int seat,PostOrderTicket ticket)
        {
            Watch w=null;
            try
            {
                if(!enabled || order==null)return;
                lock(Gate)
                {
                    if(!Pending.TryGetValue(order,out w))return;
                }
                bool accepted=ticket!=null && ticket.IsDone && ReferenceEquals(order,ticket.Billet) &&
                    ticket.Result.ToString()=="Valid";
                lock(Gate)
                {
                    if(!accepted || !Pending.TryGetValue(order,out var current) || !ReferenceEquals(w,current) ||
                        seat!=w.Seat || !w.Finished || !w.Current() || !w.Routed() ||
                        w.TicketBound || !ReferenceEquals(w.Order,order)){w.Invalid=true;return;}
                    w.TicketBound=true;
                }
            }
            catch(Exception){if(w!=null)w.Invalid=true;Failed(Fault.Ticket);}
        }

        private struct Context { internal Watch Previous,Current; }

        private static void Begin(OrderCreateBattle __0,out Context __state)
        {
            __state=new Context{Previous=active};
            active=null;
            try
            {
                if(!enabled)return;
                lock(Gate)
                {
                    if(__state.Previous!=null)__state.Previous.Invalid=true;
                    if(__0==null || !Pending.TryGetValue(__0,out var watch))return;
                    __state.Current=watch;
                    if(__state.Previous!=null || !ReferenceEquals(__0,watch.Order) || ++watch.Starts!=1 ||
                        !watch.Current()){watch.Invalid=true;return;}
                    var billet=(IBillet)__0;
                    watch.TicketNumber=billet.TicketNumber;
                    watch.Serial=billet.Serial;
                    if(!watch.Routed()){watch.Invalid=true;return;}
                    active=watch;
                }
            }
            catch(Exception){if(__state.Current!=null)__state.Current.Invalid=true;Failed(Fault.Begin);}
        }

        private static bool Exact(Watch w,object battle,object attacker,object target)=>
            w.Current() && w.Routed() && battle?.GetType()==battleType && attacker?.GetType()==armyType &&
            target?.GetType()==districtType && (ulong)(SimulationEntityGUID)entityId.GetValue(attacker)==w.Actor &&
            (int)armySeat.GetValue(attacker,null)==w.Seat &&
            (ulong)(SimulationEntityGUID)entityId.GetValue(target)==w.Target;

        private static void Opening(object __instance,object __0,object __1)
        {
            var w=active;
            if(w==null)return;
            // Never invoke an engine property getter while holding the observer lock.
            bool exact=false;
            try{exact=Exact(w,__instance,__0,__1);}
            catch(Exception){lock(Gate){w.Invalid=true;}Failed(Fault.Opening);return;}
            lock(Gate)
            {
                try
                {
                    if(++w.Openings!=1 || !exact || !w.Current() || !w.Routed()){w.Invalid=true;return;}
                    w.Instance=__instance;
                    w.ActorInstance=__0;
                    w.TargetInstance=__1;
                }
                catch(Exception){w.Invalid=true;Failed(Fault.Opening);}
            }
        }

        private static void Opened(object __instance,object __0,object __1)
        {
            var w=active;
            if(w==null)return;
            ulong id=0;
            try{if(Exact(w,__instance,__0,__1))id=(ulong)(SimulationEntityGUID)battleId.GetValue(__instance);}
            catch(Exception){lock(Gate){w.Invalid=true;}Failed(Fault.Opened);return;}
            lock(Gate)
            {
                try
                {
                    if(++w.Completions!=1 || w.Openings!=1 || !ReferenceEquals(w.Instance,__instance) ||
                        !ReferenceEquals(w.ActorInstance,__0) || !ReferenceEquals(w.TargetInstance,__1) ||
                        !w.Current() || !w.Routed()){w.Invalid=true;return;}
                    if(id==0 || id==w.Actor || id==w.Target){w.Invalid=true;return;}
                    w.Battle=id;
                }
                catch(Exception){w.Invalid=true;Failed(Fault.Opened);}
            }
        }

        private static void End(Exception __exception,Context __state)
        {
            var w=__state.Current;
            try
            {
                if(w==null)return;
                bool exact=__exception==null && ReferenceEquals(active,w) && w.Battle!=0 &&
                    Exact(w,w.Instance,w.ActorInstance,w.TargetInstance) &&
                    (ulong)(SimulationEntityGUID)battleId.GetValue(w.Instance)==w.Battle;
                lock(Gate)
                {
                    if(!exact || w.Finished || !w.Current() || !w.Routed() ||
                        w.Openings!=1 || w.Completions!=1 || w.Battle==0)w.Invalid=true;
                    w.Finished=true;
                    w.Instance=w.ActorInstance=w.TargetInstance=null;
                }
            }
            catch(Exception){if(w!=null)w.Invalid=true;Failed(Fault.Finish);}
            finally{active=__state.Previous;}
        }
    }
}
