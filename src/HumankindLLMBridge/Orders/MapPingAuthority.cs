using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using HarmonyLib;

namespace HumankindLLMBridge
{
    // One local physical order object survives the offline authority's queue.
    // Do not key by ticket number, seat or field equality. Native desktop orders
    // have no entry and retain the unmodified validator.
    internal static class MapPingAuthority
    {
        private const string Department="Amplitude.Mercury.Simulation.DepartmentOfCommunication, Amplitude.Mercury.Firstpass";
        private const string World="Amplitude.Mercury.Simulation.World, Amplitude.Mercury.Firstpass";
        private static readonly object PendingTableLock = new object();
        private static readonly object GenerationsTableLock = new object();
        private static readonly ConditionalWeakTable<Order,MapPingSelection> Pending=
            new ConditionalWeakTable<Order,MapPingSelection>();
        private static readonly ConditionalWeakTable<object,Dictionary<int,string>> Generations=
            new ConditionalWeakTable<object,Dictionary<int,string>>();
        private static readonly MethodInfo Target=typeof(Order).GetMethod(
            "Amplitude.Mercury.Sandbox.IBillet.get_TargetEmpireIndex",BindingFlags.NonPublic|BindingFlags.Instance);
        private static volatile bool broken;
        private static readonly Lazy<bool> Installed=new Lazy<bool>(CheckBinding);

        private static bool CheckBinding()
        {
            bool Hook(string type,string method,Type patch,bool post=false)
            {
                var original=AccessTools.Method(Type.GetType(type),method);
                if (original==null)return false;
                var info=Harmony.GetPatchInfo(original);
                return info!=null && (post?info.Postfixes:info.Prefixes)
                    .Any(p=>p.owner==Plugin.PluginGuid && p.PatchMethod.DeclaringType==patch);
            }
            try
            {
                return Target?.ReturnType==typeof(int) &&
                    Hook(World,"AllocatePingAt",typeof(Allocation),true) &&
                    Hook(Department,"ValidateOrderCreatePingAt",typeof(Create)) &&
                    Hook(Department,"ValidateOrderAcknowledgePing",typeof(Acknowledge)) &&
                    Hook(Department,"ValidateOrderDestroyPing",typeof(Destroy));
            }
            catch(Exception){ CaptureDiagnostics.Unavailable(); return false; }
        }

        internal static bool Ready=>!broken && Installed.Value;
        internal static void Bind(Order order,MapPingSelection selection)
        {
            lock (PendingTableLock) Pending.Add(order,selection);
        }

        // PingInfo has no unique creation ID or creation frame. An already
        // loaded live slot is tagged on first observation. EVERY allocation
        // changes that tag, including same-turn, same-slot identical recreation.
        internal static string Incarnation(PoolAllocator<PingInfo> pool,int slot)
        {
            if (!Ready || pool==null || slot<0 || slot>=pool.Capacity)return null;
            Dictionary<int,string> tags;
            lock (GenerationsTableLock) tags=Generations.GetOrCreateValue(pool);
            lock(tags)
            {
                if (!tags.TryGetValue(slot,out string tag))
                    tags.Add(slot,tag=Guid.NewGuid().ToString("N"));
                return tag;
            }
        }

        [HarmonyPatch(World,"AllocatePingAt")]
        internal static class Allocation
        {
            internal static void Postfix(object __instance,int __result)
            {
                try
                {
                    var pool=SandboxAccess.PingFacts.Pool(__instance);
                    if (pool==null || __result<0 || __result>=pool.Capacity){broken=true;return;}
                    Dictionary<int,string> tags;
                    lock (GenerationsTableLock) tags=Generations.GetOrCreateValue(pool);
                    lock(tags)tags[__result]=Guid.NewGuid().ToString("N");
                }
                catch(Exception){broken=true;}
            }
        }

        private static bool Review(object agency,Order order,ref bool result)
        {
            if (order==null)return true;
            MapPingSelection selection;
            bool found;
            lock (PendingTableLock) found=Pending.TryGetValue(order,out selection);
            if (!found)return true;
            try
            {
                if (Ready && agency!=null && Target.Invoke(order,null) is int seat &&
                    selection.Viewer==seat && selection.Current(order,agency,false))
                {
                    selection.Reviewed=true;
                    return true;
                }
            }
            catch(Exception){ CaptureDiagnostics.Unavailable(); /* Never approve an unverifiable queued selection. */ }
            selection.Expired=true;
            result=false;
            return false;
        }

        [HarmonyPatch(Department,"ValidateOrderCreatePingAt")]
        internal static class Create
        {
            internal static bool Prefix(object __instance,OrderCreatePingAt __0,ref bool __result) =>
                Review(__instance,__0,ref __result);
        }

        [HarmonyPatch(Department,"ValidateOrderAcknowledgePing")]
        internal static class Acknowledge
        {
            internal static bool Prefix(object __instance,OrderAcknowledgePing __0,ref bool __result) =>
                Review(__instance,__0,ref __result);
        }

        [HarmonyPatch(Department,"ValidateOrderDestroyPing")]
        internal static class Destroy
        {
            internal static bool Prefix(object __instance,OrderDestroyPing __0,ref bool __result) =>
                Review(__instance,__0,ref __result);
        }
    }
}
