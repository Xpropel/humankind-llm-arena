using Mono.Cecil;
using Mono.Cecil.Cil;

namespace BindingVerifier;

internal static partial class Program
{
    // Runtime installation is optional. Ordinary release acceptance still
    // requires the same three exact observer targets and callback signatures.
    private static bool VerifyOperatorSiege(ModuleDefinition plugin,ReaderParameters parameters)
    {
        const string root="HumankindLLMBridge.", interop="Amplitude.Mercury.Interop.";
        const string witness=root+"OperatorSiegeWitness",battle="Amplitude.Mercury.Simulation.Battle";
        const string processor="Amplitude.Mercury.Simulation.IBattleOrderProcessor.ProcessOrderBattle";
        var hooks=plugin.GetType(root+"OperatorSiegeHooks");
        var resolve=hooks?.Methods.SingleOrDefault(m=>m.Name=="ResolveTargets" && m.IsStatic && m.HasBody);
        var install=hooks?.Methods.SingleOrDefault(m=>m.Name=="Install" && m.IsStatic && m.HasBody);
        if (resolve==null || install==null)return false;
        var names=resolve.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ldstr).Select(i=>(string)i.Operand).ToHashSet();
        var callbacks=install.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ldtoken && i.Operand is TypeReference)
            .Select(i=>((TypeReference)i.Operand).FullName).ToHashSet();
        if (!names.Contains(battle) || install.Body.Instructions.Count(i=>i.Operand is MethodReference m &&
            m.DeclaringType.FullName=="HarmonyLib.Harmony" && m.Name=="Patch")!=3)return false;
        static bool Exact(TypeDefinition? type,string name,bool stat,string result,params string[] args) =>
            type!=null && type.Methods.Count(m=>m.Name==name && m.IsStatic==stat && m.HasBody &&
                !m.HasGenericParameters && m.ReturnType.FullName==result &&
                m.Parameters.Select(p=>p.ParameterType.FullName).SequenceEqual(args))==1;
        bool Hook(string key,string? order)
        {
            var t=plugin.GetType(root+key);
            if (t==null || !callbacks.Contains(t.FullName) ||
                t.CustomAttributes.Any(a=>a.AttributeType.FullName=="HarmonyLib.HarmonyPatch"))return false;
            if (order==null)return Exact(t,"Prefix",true,"System.Void","System.Int32","System.String","System.String","System.Object");
            return Exact(t,"Prefix",true,"System.Void","System.Object",order,witness+"&") &&
                Exact(t,"Postfix",true,"System.Void","System.Object",order,witness);
        }
        var owner=FindTypeInManagedAssemblies(battle,parameters);
        if (owner?.Module.Assembly.Name.Name!="Amplitude.Mercury.Firstpass" || !names.Contains("PostAndWaitOrder") ||
            !Exact(plugin.GetType(root+"OrderExecutor"),"PostAndWaitOrder",true,
                "HumankindArena.Contracts.GameActionResultDto","System.Int32","System.String","System.String",
                interop+"Order","System.Int32","System.Func`1<System.Boolean>") ||
            !Hook("RegisterOperatorSiege",null))return false;
        foreach (string action in new[]{"Surrender","AbandonSiege"})
        {
            string kind=interop+"OrderBattle"+action;
            if (!names.Contains(processor+action) || !Exact(owner,processor+action,false,"System.Void",kind) ||
                !Hook(action=="Surrender"?"OperatorSiegeSurrender":"OperatorSiegeAbandon",kind))return false;
        }
        Console.WriteLine("[OPTIONAL OK] RegisterOperatorSiege -> PostAndWaitOrder");
        Console.WriteLine("[OPTIONAL OK] OperatorSiegeSurrender -> ProcessOrderBattleSurrender");
        Console.WriteLine("[OPTIONAL OK] OperatorSiegeAbandon -> ProcessOrderBattleAbandonSiege");
        return true;
    }
}
