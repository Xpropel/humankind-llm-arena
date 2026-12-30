using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.IO;
using System.Collections;

// Validate Harmony's runtime instruction representation in a separate process.
// This does not install a patch, start Unity, or invoke any game methods.
// Use syntax understood by the Framework compiler used by Windows PowerShell.
internal static class HarmonyWindow
{
    static string[] roots;
    static string Member(object op) {
        if(op==null)return "-";
        var mi=op as MemberInfo;
        if(mi!=null)return mi.DeclaringType+"::"+mi.Name;
        if(op is Label)return "label#"+op.GetHashCode();
        return op.GetType().Name+" "+op.ToString();
    }
    // Resolve all three optional targets through the exact code in the staged
    // plugin. This checks reflection only, without installing a detour.
    static bool CheckSiege(Assembly plugin,Assembly simulation) {
        var installer=plugin.GetType("HumankindLLMBridge.OperatorSiegeHooks",true);
        var resolve=installer.GetMethod("ResolveTargets",BindingFlags.NonPublic|BindingFlags.Static);
        var targets=(MethodInfo[])resolve.Invoke(null,null);
        if(targets==null || targets.Length!=3 || targets.Any(t=>t==null))return false;
        var battle=simulation.GetType("Amplitude.Mercury.Simulation.Battle",true);
        const string prefix="Amplitude.Mercury.Simulation.IBattleOrderProcessor.ProcessOrderBattle";
        if(targets[0].DeclaringType!=plugin.GetType("HumankindLLMBridge.OrderExecutor",true) ||
            targets[0].Name!="PostAndWaitOrder" || targets[1].DeclaringType!=battle || targets[2].DeclaringType!=battle ||
            targets[1].Name!=prefix+"Surrender" || targets[2].Name!=prefix+"AbandonSiege")return false;
        Console.WriteLine("Optional siege observer resolved 3/3 exact targets, no detours installed.");
        return true;
    }
    static int Main(string[] args) {
        if(args.Length!=3)return 1;
        roots=args.Take(3).Select(Path.GetFullPath).ToArray();
        AppDomain.CurrentDomain.AssemblyResolve+=delegate(object sender,ResolveEventArgs e) {
            string f=new AssemblyName(e.Name).Name+".dll";
            foreach(string root in roots)if(File.Exists(Path.Combine(root,f)))return Assembly.LoadFrom(Path.Combine(root,f));
            return null;
        };
        try {
            Assembly h=Assembly.LoadFrom(Path.Combine(roots[0],"0Harmony.dll"));
            Console.WriteLine(h.FullName);
            Type p=h.GetType("HarmonyLib.PatchProcessor",true);
            var methods=p.GetMethods(BindingFlags.Public|BindingFlags.Static|BindingFlags.NonPublic)
                .Where(m=>m.Name.Contains("Instructions")).ToArray();

            var method=methods.SingleOrDefault(m=>m.Name=="GetOriginalInstructions" &&
                m.GetParameters().Select(x=>x.ParameterType).SequenceEqual(new[]{typeof(MethodBase),typeof(ILGenerator)}));
            if(method==null)return 2;
            Assembly sim=Assembly.LoadFrom(Path.Combine(roots[1],"Amplitude.Mercury.Firstpass.dll"));
            Type sandbox=sim.GetType("Amplitude.Mercury.Sandbox.SandboxState_TurnFinish",true);
            var original=sandbox.GetMethod("RefreshSandboxImpatience",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public);
            var impl=new DynamicMethod("Check",typeof(void),new Type[0]);
            var generator=impl.GetILGenerator();
            object[] parameters=method.GetParameters().Select(x=>x.ParameterType==typeof(ILGenerator)?(object)generator:
                x.ParameterType==typeof(MethodBase)?original:null).ToArray();
            object list=method.Invoke(null,parameters);
            var items=((IEnumerable)list).Cast<object>().ToArray();
            Assembly plugin=Assembly.LoadFrom(Path.Combine(roots[2],"HumankindLLMBridge.dll"));
            if(!CheckSiege(plugin,sim))return 11;
            var patch=plugin.GetType("HumankindLLMBridge.ManualBattleWait",true);
            var binding=patch.GetField("bound",BindingFlags.NonPublic|BindingFlags.Static);
            var transpile=patch.GetMethod("Transpiler",BindingFlags.Static|BindingFlags.NonPublic);
            Console.WriteLine("module "+plugin.ManifestModule.ModuleVersionId+" input "+items.Length);
            var test=items[0].GetType();
            Func<object[],object[]> transform=delegate(object[] values){
                Array typed=Array.CreateInstance(test,values.Length);
                Array.Copy(values,typed,values.Length);
                var result=transpile.Invoke(null,new object[]{typed,generator});
                return ((IEnumerable)result).Cast<object>().ToArray();
            };
            var op=test.GetField("operand");var opcode=test.GetField("opcode");var labels=test.GetField("labels");
            var iHuman=Array.FindIndex(items,z=>Member(op.GetValue(z)).EndsWith("::get_IsControlledByHuman"));
            if(iHuman<4)return 3;
            // Pick a different, valid branch destination from the same method.
            var wrong=items.First(x=>opcode.GetValue(x).Equals(OpCodes.Br) || opcode.GetValue(x).Equals(OpCodes.Br_S));
            object decoy=op.GetValue(wrong);
            int bad=Array.FindIndex(items,x=>((IEnumerable)labels.GetValue(x)).Cast<object>().Contains(decoy));
            foreach(int offset in new int[]{-2,1,4}) {
                var inst=items[iHuman+offset];
                object dest=op.GetValue(inst);
                var where=Array.FindIndex(items,x=>((IEnumerable)labels.GetValue(x)).Cast<object>().Contains(dest));
                Console.WriteLine("branch "+Member(dest)+" -> "+where);
                if(bad<0||where<0||bad==where)return 4;
                op.SetValue(inst,decoy);
                var rejected=transform(items);
                op.SetValue(inst,dest);
                if((bool)binding.GetValue(null)||!rejected.SequenceEqual(items)){Console.WriteLine("unexpected bind");return 4;}
            }
            Console.WriteLine("rejected three wrong targets");
            var output=transform(items);
            Console.WriteLine("bound="+binding.GetValue(null)+" output "+output.Length);
            if(!(bool)binding.GetValue(null)||output.Length!=items.Length+3)return 5;
            int at=Array.FindIndex(output,z=>Member(op.GetValue(z)).EndsWith("::AwaitingDecision"));
            if(at<1||!opcode.GetValue(output[at+1]).Equals(OpCodes.Brtrue))return 6;
            object wait=op.GetValue(output[at+1]);
            int actual=Array.FindIndex(output,z=>((IEnumerable)labels.GetValue(z)).Cast<object>().Contains(wait));
            if(actual<0 || actual!=iHuman+5+3||!Member(op.GetValue(output[actual+1])).EndsWith("::Stop") ||
                !Member(op.GetValue(output[actual+3])).EndsWith("::Start"))return 7;
            var restored=output.Take(at-1).Concat(output.Skip(at+2)).ToArray();
            if(!restored.SequenceEqual(items))return 8;
            Console.WriteLine("original instruction order preserved, true branch -> native wait at "+actual);
            return 0;
        } catch(Exception ex) {
            while(ex!=null){Console.WriteLine(ex.GetType().Name+" "+ex.Message);ex=ex.InnerException;}
            return 1;
        }
    }
}
