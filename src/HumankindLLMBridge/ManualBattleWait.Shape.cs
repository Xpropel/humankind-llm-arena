using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace HumankindLLMBridge
{
    internal static partial class ManualBattleWait
    {
        // Validate all original predicates, the native continuation and the
        // exact loop tail. Never infer the target from the branch distance.
        private static string ShapeIssue(IReadOnlyList<CodeInstruction> code,MethodInfo check,out int h)
        {
            bool Getter(CodeInstruction c,string name) => c.opcode==OpCodes.Callvirt && c.operand is MethodInfo m &&
                m.Name==name && m.DeclaringType==Empire && !m.IsStatic && m.ReturnType==typeof(bool) && m.GetParameters().Length==0;
            bool Skip(CodeInstruction c)=>c.opcode==OpCodes.Brfalse || c.opcode==OpCodes.Brfalse_S;
            bool Clock(CodeInstruction c,string name)=>c.opcode==OpCodes.Call && c.operand is MethodInfo m &&
                m.Name==name && m.DeclaringType?.FullName=="Amplitude.Stopwatch" && !m.IsStatic &&
                m.ReturnType==typeof(void) && m.GetParameters().Length==0;
            h=-1;
            if (Empire==null || Index?.FieldType!=typeof(int) || Alive?.FieldType!=typeof(bool) ||
                Human?.PropertyType!=typeof(bool) || Ready?.PropertyType!=typeof(bool) ||
                check==null || !check.IsStatic || check.ReturnType!=typeof(bool))return "control or dispatch metadata";
            var hits=code.Select((c,i)=>new { c,i }).Where(x=>Getter(x.c,"get_IsControlledByHuman")).ToArray();
            if (hits.Length!=1)return "human getter count="+hits.Length;
            h=hits[0].i;
            if (h<4 || h+13>=code.Count)return $"truncated body h={h} count={code.Count}";
            if (code[h-4].opcode!=OpCodes.Ldloc_2 || code[h-1].opcode!=OpCodes.Ldloc_2 ||
                code[h+2].opcode!=OpCodes.Ldloc_2)return "different local empire loads";
            if (code[h-3].opcode!=OpCodes.Ldfld || !(code[h-3].operand is FieldInfo f) || f.IsStatic ||
                f.DeclaringType!=Empire || f.Name!=Alive.Name || f.FieldType!=typeof(bool))return "alive field";
            if (!Getter(code[h+3],"get_IsLockedByMandatories"))return "mandatory getter";
            if (!Skip(code[h-2]) || !Skip(code[h+1]) || !Skip(code[h+4]))return "predicate branch opcode";
            string issue=ManualWaitLabels.SkipIssue(code,c=>c.labels,h+13,
                code[h-2].operand,code[h+1].operand,code[h+4].operand);
            if (issue!=null)return issue;
            if (code[h+13].opcode!=OpCodes.Ldloc_1)return "native next-seat increment";
            if (code[h+5].opcode!=OpCodes.Ldarg_1 || !Clock(code[h+6],"Stop") ||
                code[h+7].opcode!=OpCodes.Ldarg_1 || !Clock(code[h+8],"Start") ||
                ((MethodInfo)code[h+6].operand).DeclaringType!=((MethodInfo)code[h+8].operand).DeclaringType)
                return "original stopwatch argument or Stop/Start";
            if (code[h+9].opcode!=OpCodes.Ldarg_0 || code[h+10].opcode!=OpCodes.Ldc_I4_0 ||
                code[h+11].opcode!=OpCodes.Stfld || !(code[h+11].operand is FieldInfo reset) || reset.IsStatic ||
                reset.Name!="hostSandboxImpatience" || reset.DeclaringType?.FullName!="Amplitude.Mercury.Sandbox.SandboxState_TurnFinish" ||
                reset.FieldType.FullName!="Amplitude.Mercury.Sandbox.SandboxImpatience" || code[h+12].opcode!=OpCodes.Ret)
                return "original host reset or return";
            for(int i=h-4;i<=h+12;i++)
            {
                if (code[i].blocks.Count!=0)return "protected region at "+i;
                if (i>h-4 && code[i].labels.Count!=0)return "unexpected branch into native test at "+i;
            }
            return null;
        }
    }
}
