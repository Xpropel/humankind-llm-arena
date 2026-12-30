using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace HumankindLLMBridge
{
    // In a solo spectator match a normal confirmation otherwise ignores the player's choice:
    // the native game both skips storing it and later treats it as a vote to resolve immediately.
    // Extend only the battle input tests. No simulation Empire field, turn readiness, timer,
    // authorization, fog rule or tactical order validator changes. Native and delegated players
    // retain their normal behavior outside of the controlled seats.
    [HarmonyPatch]
    internal static class PlayerBattleInput
    {
        private static readonly FieldInfo Seat=AccessTools.Field(
            AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire"),"Index");
        private static readonly string[] Names={
            "SetAndReportInstantResolve","IsAIOnlyBattle","GetOrCreateContender",
            "Amplitude.Mercury.Simulation.IBattleStateMachine.CheckTransition"
        };
        private static readonly object BoundGate=new object();
        private static readonly HashSet<string> Bound=new HashSet<string>();
        private static volatile bool _ready;
        internal static bool Ready => _ready;

        private static IEnumerable<MethodBase> TargetMethods()
        {
            var t=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Battle");
            return t.GetMethods(BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)
                .Where(m=>Names.Contains(m.Name));
        }

        private static bool ForThisPlayer(object empire,bool human)
        {
            if (human || !Ready || empire==null) return human;
            int index=(int)Seat.GetValue(empire);
            return index>=0 && LlmTurnBarrierController.HasBattleInput(index);
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,MethodBase original)
        {
            var code=instructions.ToList();
            bool Control(CodeInstruction c)=>c.opcode==OpCodes.Callvirt && c.operand is MethodInfo m &&
                m.Name=="get_IsControlledByHuman" && m.ReturnType==typeof(bool) && m.GetParameters().Length==0 &&
                m.DeclaringType?.FullName=="Amplitude.Mercury.Simulation.Empire";
            if (code.Count(Control)!=(original.Name=="IsAIOnlyBattle"?2:1) || Seat?.FieldType!=typeof(int))
            {
                Plugin.Log?.LogWarning("Unsupported battle control binding for "+original.Name+". Tactical play disabled.");
                return code;
            }
            var route=AccessTools.Method(typeof(PlayerBattleInput),nameof(ForThisPlayer));
            for (int j=code.Count-1;j>=0;--j)
            {
                var instruction=code[j];
                if (!Control(instruction)) continue;
                // Keep branch labels at the first instruction and invoke the native getter once.
                object getter=instruction.operand;
                instruction.opcode=OpCodes.Dup;
                instruction.operand=null;
                code.Insert(j+1,new CodeInstruction(OpCodes.Callvirt,getter));
                code.Insert(j+2,new CodeInstruction(OpCodes.Call,route));
            }
            lock (BoundGate)
            {
                Bound.Add(original.Name);
                if (Seat!=null && Bound.Count==Names.Length) _ready=true;
            }
            return code;
        }
    }
}
