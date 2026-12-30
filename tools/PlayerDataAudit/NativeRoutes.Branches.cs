using Mono.Cecil;
using Mono.Cecil.Cil;

// Offline provenance. This never changes the list of callable player orders.
internal static partial class NativeRoutes
{
    private static HashSet<Instruction> ExclusiveGodBranches(MethodDefinition method)
    {
        var code=method.Body.Instructions;
        bool Getter(Instruction? i) => i?.OpCode.Code==Code.Call && i.Operand is MethodReference f &&
            !f.HasThis && f.Parameters.Count==0 && f.Name=="get_Enabled" &&
            f.DeclaringType.FullName==Prefix+"Presentation.GodMode" && f.ReturnType.MetadataType==MetadataType.Boolean;
        if (code.Count==0 || !code.Any(Getter))return new();

        // Only prove an immediately consumed getter. An indirect condition,
        // custom check or unrecognised caller remains unclassified.
        var targets=new HashSet<Instruction>();
        foreach (var ins in code)
        {
            if (ins.Operand is Instruction to)targets.Add(to);
            if (ins.Operand is Instruction[] many)targets.UnionWith(many);
        }
        foreach (var e in method.Body.ExceptionHandlers)
        {
            if(e.HandlerStart!=null)targets.Add(e.HandlerStart);
            if(e.FilterStart!=null)targets.Add(e.FilterStart);
        }
        HashSet<Instruction> Reach(bool enabled)
        {
            var pending=new Stack<Instruction>();
            var reached=new HashSet<Instruction>();
            void Add(Instruction? i) { if (i!=null && reached.Add(i))pending.Push(i); }
            Add(code[0]);
            // An exception can enter a handler by a path outside ordinary CFG edges.
            // Treat each handler as reachable in both passes.
            foreach (var h in method.Body.ExceptionHandlers){Add(h.HandlerStart); Add(h.FilterStart);}
            while (pending.Count>0)
            {
                var ins=pending.Pop();
                var op=ins.OpCode.Code;
                if (op is Code.Brtrue or Code.Brtrue_S or Code.Brfalse or Code.Brfalse_S &&
                    !targets.Contains(ins) && Getter(ins.Previous) && ins.Operand is Instruction branch)
                {
                    bool whenTrue=op is Code.Brtrue or Code.Brtrue_S;
                    Add(enabled==whenTrue ? branch : ins.Next);
                    continue;
                }
                if (ins.Operand is Instruction to)Add(to);
                if (ins.Operand is Instruction[] many)foreach(var dest in many)Add(dest);
                if (ins.OpCode.FlowControl is not (FlowControl.Branch or FlowControl.Return or FlowControl.Throw) &&
                    op!=Code.Jmp)Add(ins.Next);
            }
            return reached;
        }
        var result=Reach(true);
        result.ExceptWith(Reach(false));
        return result;
    }
}
