using Mono.Cecil;
using Mono.Cecil.Cil;

namespace BindingVerifier;

internal static partial class Program
{
    // Resolve both native forwarding calls. Only the controller overload below
    // receives the actual target argument for an untracked one-argument UI post.
    private static bool VerifyResolvedReadyBinding(TypeDefinition patch,TypeDefinition? controller)
    {
        const string order="Amplitude.Mercury.Interop.Order";
        const string ready="Amplitude.Mercury.Interop.OrderEmpireReady";
        const string seat="System.Int32";
        static bool Fail(string why)
        {
            Console.Error.WriteLine("[PATCH FAIL] Resolved ready order: "+why);
            return false;
        }
        if(controller?.Module.Assembly.Name.Name!="Amplitude.Mercury.Firstpass")
            return Fail("Native order controller unavailable.");
        var manager=controller.Module.GetType("Amplitude.Mercury.Sandbox.SandboxManager");
        static MethodDefinition? Endpoint(TypeDefinition? owner,string name,bool isStatic,params string[] args)
        {
            var hits=owner?.Methods.Where(m=>m.Name==name && m.HasBody && m.IsStatic==isStatic &&
                !m.HasGenericParameters && m.ReturnType.MetadataType==MetadataType.Void &&
                m.Parameters.Select(p=>p.ParameterType.FullName).SequenceEqual(args)).ToArray();
            return hits is [var hit] ? hit:null;
        }
        var entry=Endpoint(manager,"PostOrder",true,order);
        var local=Endpoint(controller,"PostOrder",false,order);
        var resolved=Endpoint(controller,"PostOrder",false,order,seat);
        var enqueue=Endpoint(controller,"PostOrderInternal",false,order,seat);
        if(entry==null || local==null || resolved==null || enqueue==null ||
            controller.Module.GetType(ready)?.BaseType?.FullName!=order)
            return Fail("Changed manager, controller, queue or ready-order signature.");
        static bool Calls(Instruction op,MethodDefinition target)=>
            (op.OpCode==OpCodes.Call || op.OpCode==OpCodes.Callvirt) &&
            op.Operand is MethodReference method && method.FullName==target.FullName;
        var a=entry.Body.Instructions;
        var b=local.Body.Instructions;
        var c=resolved.Body.Instructions;
        var d=enqueue.Body.Instructions;
        if(a.Count<3 || a[^3].OpCode!=OpCodes.Ldarg_0 || !Calls(a[^2],local) || a[^1].OpCode!=OpCodes.Ret)
            return Fail("The single-argument manager no longer forwards its original order.");
        if(b.Count!=7 || b[0].OpCode!=OpCodes.Ldarg_0 || b[1].OpCode!=OpCodes.Ldarg_1 ||
            b[2].OpCode!=OpCodes.Ldarg_0 || b[3].OpCode!=OpCodes.Volatile || b[4].OpCode!=OpCodes.Ldfld ||
            b[4].Operand is not FieldReference target || target.Name!="localEmpireIndex" ||
            target.DeclaringType.FullName!=controller.FullName || target.FieldType.GetElementType().FullName!=seat ||
            !Calls(b[5],resolved) || b[6].OpCode!=OpCodes.Ret)
            return Fail("The native seat is no longer resolved into the second parameter.");
        if(c.Count<5 || c[^5].OpCode!=OpCodes.Ldarg_0 || c[^4].OpCode!=OpCodes.Ldarg_1 ||
            c[^3].OpCode!=OpCodes.Ldarg_2 || !Calls(c[^2],enqueue) || c[^1].OpCode!=OpCodes.Ret ||
            d.Count<3 || d[0].OpCode!=OpCodes.Ldarg_1 || d[1].OpCode!=OpCodes.Ldarg_2 ||
            d[2].Operand is not MethodReference set || set.Name!="set_TargetEmpireIndex" ||
            set.DeclaringType.FullName!="Amplitude.Mercury.Sandbox.IBillet" ||
            set.Parameters.Count!=1 || set.Parameters[0].ParameterType.FullName!=seat ||
            !d.Skip(3).Any(op=>op.OpCode==OpCodes.Callvirt && op.Operand is MethodReference m && m.Name=="Enqueue"))
            return Fail("Target assignment or enqueue route changed.");
        var prefix=patch.Methods.SingleOrDefault(m=>m.Name=="Prefix");
        if(prefix==null || !prefix.IsStatic || !prefix.HasBody || prefix.ReturnType.MetadataType!=MetadataType.Boolean ||
            !prefix.Parameters.Select(p=>(p.Name,p.ParameterType.FullName)).SequenceEqual(new[]{("__0",order),("__1",seat)}) ||
            !prefix.Body.Instructions.Any(i=>i.Operand is GenericInstanceMethod m && m.Name=="Blocks" &&
                m.DeclaringType.FullName=="HumankindArena.PlayerScope.ReadyOrderScope" &&
                m.GenericArguments.Count==1 && m.GenericArguments[0].FullName==ready))
            return Fail("The prefix did not bind the actual order and target.");
        Console.WriteLine($"[READY OK] Native single-argument post → resolved seat IL_{b[5].Offset:x4} → assigned target IL_{d[2].Offset:x4}.");
        return true;
    }
}
