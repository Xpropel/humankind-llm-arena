using Mono.Cecil;
using Mono.Cecil.Cil;

namespace BindingVerifier;

internal static partial class Program
{
    // The wait uses the original continuation after the native alive/human/mandatory
    // tests. A matching method name alone is insufficient proof of that branch.
    private static bool VerifyManualBattleWait(IReadOnlyList<MethodDefinition> candidates)
    {
        bool Fail(string why)
        {
            Console.Error.WriteLine("[PATCH FAIL] Manual battle wait: "+why);
            return false;
        }
        if (candidates.Count!=1 || !candidates[0].HasBody || candidates[0].IsStatic ||
            candidates[0].Name!="RefreshSandboxImpatience" || candidates[0].ReturnType.FullName!="System.Void" ||
            candidates[0].Parameters.Count!=1 || candidates[0].Parameters[0].ParameterType.FullName!="Amplitude.Stopwatch&")
            return Fail("Expected the native instance method with one stopwatch by reference.");
        const string sim="Amplitude.Mercury.Simulation.";
        const string empire=sim+"Empire";
        const string sandbox="Amplitude.Mercury.Sandbox.";
        var code=candidates[0].Body.Instructions;
        static bool Getter(Instruction op,string name) => op.OpCode==OpCodes.Callvirt && op.Operand is MethodReference m &&
            m.DeclaringType.FullName==empire && m.Name=="get_"+name && m.Parameters.Count==0 && m.ReturnType.FullName=="System.Boolean";
        static bool Skip(Instruction op)=>op.OpCode==OpCodes.Brfalse || op.OpCode==OpCodes.Brfalse_S;
        static bool Clock(Instruction op,string name)=>op.OpCode==OpCodes.Call && op.Operand is MethodReference m &&
            m.DeclaringType.FullName=="Amplitude.Stopwatch" && m.Name==name && m.Parameters.Count==0;
        var hits=code.Select((op,index)=>(op,index)).Where(x=>Getter(x.op,"IsControlledByHuman")).ToArray();
        if (hits.Length!=1)return Fail("Expected one native human-control check.");
        int h=hits[0].index;
        if (h<4 || h+13>=code.Count || code[h-4].OpCode!=OpCodes.Ldloc_2 ||
            code[h-3].OpCode!=OpCodes.Ldfld || code[h-3].Operand is not FieldReference alive ||
            alive.DeclaringType.FullName!=empire || alive.Name!="IsAlive" || alive.FieldType.FullName!="System.Boolean" ||
            !Skip(code[h-2]) || code[h-1].OpCode!=OpCodes.Ldloc_2 || !Skip(code[h+1]) ||
            code[h+2].OpCode!=OpCodes.Ldloc_2 || !Getter(code[h+3],"IsLockedByMandatories") || !Skip(code[h+4]) ||
            !ReferenceEquals(code[h-2].Operand,code[h+13]) || !ReferenceEquals(code[h+1].Operand,code[h+13]) ||
            !ReferenceEquals(code[h+4].Operand,code[h+13]) || code[h+13].OpCode!=OpCodes.Ldloc_1 ||
            code[h+5].OpCode!=OpCodes.Ldarg_1 || !Clock(code[h+6],"Stop") ||
            code[h+7].OpCode!=OpCodes.Ldarg_1 || !Clock(code[h+8],"Start") ||
            code[h+9].OpCode!=OpCodes.Ldarg_0 || code[h+10].OpCode!=OpCodes.Ldc_I4_0 ||
            code[h+11].OpCode!=OpCodes.Stfld || code[h+11].Operand is not FieldReference reset ||
            reset.Name!="hostSandboxImpatience" || reset.DeclaringType.FullName!=sandbox+"SandboxState_TurnFinish" ||
            reset.FieldType.FullName!=sandbox+"SandboxImpatience" || code[h+12].OpCode!=OpCodes.Ret ||
            code.Any(c=>c.Operand is Instruction target && code.IndexOf(target)>h-4 && code.IndexOf(target)<=h+12))
            return Fail("The native alive check, shared skip branch, or mandatory wait block changed.");
        var module=candidates[0].DeclaringType.Module;
        bool Field(string type,string name,string fieldType)=>
            module.GetType(type)?.Fields.Any(f=>f.Name==name && f.FieldType.FullName==fieldType)==true;
        bool Method(string type,string name,string result,params string[] parameters) =>
            module.GetType(type)?.Methods.Count(m=>m.Name==name && !m.IsStatic && m.ReturnType.FullName==result &&
                parameters.SequenceEqual(m.Parameters.Select(p=>p.ParameterType.FullName)))==1;
        if (!Field(empire,"Index","System.Int32") || !Method(empire,"get_IsReady","System.Boolean") ||
            !Method(sandbox+"Sandbox","get_Turn","System.Int32") || !Method(sandbox+"Sandbox","get_CurrentStateName","System.String") ||
            !Field(sim+"Battle","IsFinished","System.Boolean") || !Field(sim+"Battle","CurrentRound","System.Int32") ||
            !Field(sim+"Battle","CurrentTurn","System.Int32") ||
            !Field(sim+"Battle","BattleState","Amplitude.Mercury.Interop.BattleState") ||
            !Field(sim+"Battle","ConfirmationReadyByEmpire","System.Collections.Generic.Dictionary`2<System.Int32,System.Boolean>") ||
            !Field(sim+"Battle","DeploymentReadyByEmpire","System.Collections.Generic.Dictionary`2<System.Int32,System.Boolean>") ||
            !Field(sim+"BattleRepository","Battles","System.Collections.Generic.List`1<Amplitude.Mercury.Simulation.Battle>") ||
            !Field(sim+"BattleContender","ForceAIControl","System.Boolean") ||
            !Field(sim+"BattleContender","EmpireIndex","System.Int32") ||
            !Method(sim+"BattleRepository","GetBattle",sim+"Battle","System.UInt64") ||
            !Method(sim+"Battle","get_EmpirePlaying",empire) ||
            !Method(sim+"Battle","HasEmpireAcknowledge","System.Boolean","System.Int32") ||
            !Method(sim+"Battle","TryGetContender","System.Boolean","System.Int32",sim+"BattleContender&"))
            return Fail("Missing or changed live turn, battle or contender binding.");
        foreach(string operation in new[]{"Confirmation","EndDeployment","EndRound","ResultAcknowledge"})
            if (!Method(sim+"DepartmentOfBattles","ValidateOrderBattle"+operation,"System.Boolean",
                    "Amplitude.Mercury.Interop.OrderBattle"+operation))
                return Fail("Missing native input validator for "+operation+".");
        Console.WriteLine($"[WAIT OK] Native pending-input branch IL_{code[h+5].Offset:x4}, live battle repository and four validators.");
        return true;
    }
}
