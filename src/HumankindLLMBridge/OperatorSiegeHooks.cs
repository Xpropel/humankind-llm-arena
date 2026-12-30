using System;
using System.Collections;
using System.Reflection;
using System.Threading;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.PlayerScope;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class BattleVerdictNotice
    {
        // Only wrappers appended to the actor's actual inbox during this one
        // native order can be used. Never search by city, position or treaty.
        internal static bool DeliveredLoss(MatchSnapshotLifetime scope,int actor,ulong battle,
            IList notes,int from,out int notice)
        {
            notice=-1;
            int count=notes.Count;
            if (from<0 || from>=count)return false;
            for (int i=from;i<count;i++)
            {
                if (!(notes[i] is Notification n) || !Delivered.TryGetValue(n,out var row) ||
                    row.Scope!=scope || row.Seat!=actor || row.Battle!=battle)continue;
                if (notice>=0 || Volatile.Read(ref row.Ambiguous)!=0 ||
                    n.NotificationId<0 || n.NotificationId!=row.Id)return false;
                var data=n.GetType().GetField("Data",BindingFlags.Instance|BindingFlags.Public)?.GetValue(n);
                if (!(data is BattleLostNotificationData own) || !own.IsSiege || !own.IsRetreat || own.IsAmbush)
                    return false;
                notice=n.NotificationId;
            }
            return notice>=0 && notes.Count==count;
        }
    }

    // This optional operator observer must not participate in startup PatchAll.
    // Resolve every exact target before touching any method. Use a separate
    // owner so a partial install cannot remove the player's normal hooks.
    internal static class OperatorSiegeHooks
    {
        private static Harmony owner;
        private static volatile bool ready;
        internal static bool Ready => ready;

        private static MethodInfo Exact(Type type,string name,bool isStatic,Type result,params Type[] args)
        {
            if (type==null)return null;
            var flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly|BindingFlags.ExactBinding|
                (isStatic?BindingFlags.Static:BindingFlags.Instance);
            var method=type.GetMethod(name,flags,null,args,null);
            if (method==null || method.DeclaringType!=type || method.IsStatic!=isStatic || method.IsAbstract ||
                method.IsGenericMethod || method.ReturnType!=result)return null;
            var parameters=method.GetParameters();
            if (parameters.Length!=args.Length)return null;
            for (int i=0;i<args.Length;i++)if (parameters[i].ParameterType!=args[i])return null;
            return method;
        }

        // Also used by the isolated Framework reflection check. No detours here.
        internal static MethodInfo[] ResolveTargets()
        {
            var battle=typeof(OrderBattleSurrender).Assembly.GetType("Amplitude.Mercury.Simulation.Battle");
            var post=Exact(typeof(OrderExecutor),"PostAndWaitOrder",true,typeof(GameActionResultDto),
                typeof(int),typeof(string),typeof(string),typeof(Order),typeof(int),typeof(Func<bool>));
            var surrender=Exact(battle,"Amplitude.Mercury.Simulation.IBattleOrderProcessor.ProcessOrderBattleSurrender",
                false,typeof(void),typeof(OrderBattleSurrender));
            var abandon=Exact(battle,"Amplitude.Mercury.Simulation.IBattleOrderProcessor.ProcessOrderBattleAbandonSiege",
                false,typeof(void),typeof(OrderBattleAbandonSiege));
            return post==null || surrender==null || abandon==null ? null : new[]{post,surrender,abandon};
        }

        // Install and remove on the Unity lifecycle thread only. No order can
        // acquire a witness while installation is incomplete or disabled.
        internal static bool Install()
        {
            if (owner!=null)return ready;
            try
            {
                var targets=ResolveTargets();
                if (targets==null)return false;
                owner=new Harmony(Plugin.PluginGuid+".operator-siege");
                if (owner.Patch(targets[1],prefix:new HarmonyMethod(typeof(OperatorSiegeSurrender),"Prefix"),
                        postfix:new HarmonyMethod(typeof(OperatorSiegeSurrender),"Postfix"))==null ||
                    owner.Patch(targets[2],prefix:new HarmonyMethod(typeof(OperatorSiegeAbandon),"Prefix"),
                        postfix:new HarmonyMethod(typeof(OperatorSiegeAbandon),"Postfix"))==null ||
                    owner.Patch(targets[0],prefix:new HarmonyMethod(typeof(RegisterOperatorSiege),"Prefix"))==null)
                {
                    Uninstall();
                    return false;
                }
                ready=true;
                return true;
            }
            catch (Exception) { Uninstall();return false; }
        }

        internal static void Uninstall()
        {
            ready=false;
            try { owner?.UnpatchSelf();owner=null; }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* Keep disabled, retry cleanup on shutdown. */ }
        }
    }

    // A thread-local invitation is present only inside the authenticated
    // private experiment. No player command, response or order is rewritten.
    internal static class RegisterOperatorSiege
    {
        private static void Prefix(int __0,string __1,string __2,object __3) =>
            OperatorSiegeWitness.Register(__0,__1,__2,__3);
    }

    internal static class OperatorSiegeSurrender
    {
        private static void Prefix(object __instance,OrderBattleSurrender __0,out OperatorSiegeWitness __state) =>
            __state=OperatorSiegeWitness.Start(__instance,__0);
        private static void Postfix(object __instance,OrderBattleSurrender __0,OperatorSiegeWitness __state) =>
            __state?.Finish(__instance,__0);
    }

    internal static class OperatorSiegeAbandon
    {
        private static void Prefix(object __instance,OrderBattleAbandonSiege __0,out OperatorSiegeWitness __state) =>
            __state=OperatorSiegeWitness.Start(__instance,__0);
        private static void Postfix(object __instance,OrderBattleAbandonSiege __0,OperatorSiegeWitness __state) =>
            __state?.Finish(__instance,__0);
    }
}
