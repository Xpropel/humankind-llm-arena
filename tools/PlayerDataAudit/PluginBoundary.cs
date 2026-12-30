using Mono.Cecil;
using Mono.Cecil.Cil;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Check the emitted types, including nested ones. A shared partial may deliberately
// have members on both sides, but a rule-file implementation must stay in the client.
internal static class PluginBoundary
{
    private const string Scope = "HumankindArena.PlayerScope";
    private sealed record Declaration(string Key, HashSet<string> Members);
    private static string Key(BaseTypeDeclarationSyntax type)
    {
        static string Part(BaseTypeDeclarationSyntax t) => t.Identifier.ValueText +
            (t is TypeDeclarationSyntax { Arity: > 0 } g ? "`" + g.Arity : "");
        string ns = string.Join(".",type.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n=>n.Name.ToString()));
        return ns + "." + string.Join("/",type.AncestorsAndSelf().OfType<BaseTypeDeclarationSyntax>().Reverse().Select(Part));
    }

    private static IEnumerable<string> Names(MemberDeclarationSyntax m)
    {
        if (m is MethodDeclarationSyntax method) yield return method.Identifier.ValueText;
        if (m is PropertyDeclarationSyntax prop) yield return prop.Identifier.ValueText;
        if (m is EventDeclarationSyntax evt) yield return evt.Identifier.ValueText;
        if (m is BaseFieldDeclarationSyntax fields)
            foreach(var v in fields.Declaration.Variables)yield return v.Identifier.ValueText;
    }
    private static IEnumerable<Declaration> Declarations(IEnumerable<string> files)
    {
        foreach(string f in files)
        {
            var tree=CSharpSyntaxTree.ParseText(File.ReadAllText(f),path:f);
            if (tree.GetDiagnostics().Any(d=>d.Severity==DiagnosticSeverity.Error))
                throw new InvalidDataException("Could not inspect " + f);
            foreach(var node in tree.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
                yield return new Declaration(Key(node),node is TypeDeclarationSyntax t
                    ? t.Members.SelectMany(Names).ToHashSet() : new());
        }
    }
    private static HashSet<string> Members(TypeDefinition t) =>
        t.Methods.Select(m=>m.Name).Concat(t.Fields.Select(m=>m.Name))
            .Concat(t.Properties.Select(m=>m.Name)).Concat(t.Events.Select(m=>m.Name)).ToHashSet();
    private static IEnumerable<string> Check(Declaration rule,
        Dictionary<string,TypeDefinition> actual,Dictionary<string,TypeDefinition> shipped,
        Dictionary<string,HashSet<string>> guard)
    {
        if (!shipped.TryGetValue(rule.Key,out var cli))yield return "Missing client type " + rule.Key;
        if (!guard.TryGetValue(rule.Key,out var common))
        {
            if (actual.ContainsKey(rule.Key))yield return "Client type compiled into plugin " + rule.Key;
            yield break;
        }
        if (!actual.TryGetValue(rule.Key,out var plug))
        {
            yield return "Shared guard missing " + rule.Key;
            yield break;
        }
        var inBridge=Members(plug);
        var inClient=cli==null ? new HashSet<string>() : Members(cli);
        foreach(string name in rule.Members.Except(common))
        {
            if (inBridge.Contains(name))yield return "Client member in plugin " + rule.Key+"."+name;
            if (!inClient.Contains(name))yield return "Missing client member " + rule.Key+"."+name;
        }
    }

    // Negative controls exercise the same metadata reader without touching any assemblies on disk.
    private static void TestNestedScope()
    {
        using var sample=ModuleDefinition.CreateModule("ScopeSample",ModuleKind.Dll);
        var outer=new TypeDefinition(Scope,"Outer",TypeAttributes.Public);
        var child=new TypeDefinition("","Child",TypeAttributes.NestedPublic);
        sample.Types.Add(outer);outer.NestedTypes.Add(child);
        var client=sample.GetTypes().ToDictionary(t=>t.FullName);
        var plugin=new Dictionary<string,TypeDefinition>();
        var common=new Dictionary<string,HashSet<string>>();
        var parsed=CSharpSyntaxTree.ParseText("namespace "+Scope+"; class Outer { public sealed class Child {} }");
        var key=Key(parsed.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Last());
        var decl=new Declaration(key,new());
        if(Check(decl,plugin,client,common).Any() || !Check(decl,client,client,common).Any() ||
            !Check(decl,plugin,plugin,common).Any())throw new InvalidDataException("Nested type controls failed.");
    }

    private static readonly (string Type, string Method)[] PreviewRoots =
    {
        ("HumankindLLMBridge.OrderExecutor", "InspectBattleCell"),
        ("HumankindLLMBridge.OrderExecutor", "InspectBattleCellsBatch"),
        ("HumankindLLMBridge.OrderExecutor", "InspectBattleTargets"),
        ("HumankindLLMBridge.OrderExecutor", "TryExecuteForecastRequest"),
        ("HumankindLLMBridge.OrderExecutor", "TryReadForecast"),
        ("HumankindLLMBridge.OrderExecutor", "PreviewDistrictPlacement"),
        ("HumankindLLMBridge.OrderExecutor", "TryReadPlacementBreakdown"),
        ("HumankindLLMBridge.WonderPlacementPreviewOrders", "PreviewWonderPlacement"),
        ("HumankindLLMBridge.OrderExecutor", "InspectDistrictFailures"),
        ("HumankindLLMBridge.OrderExecutor", "InspectDistrictProperties"),
        ("HumankindLLMBridge.BattlePreviewOrders", "PreviewBattle")
    };

    private static readonly HashSet<string> PreviewSnapshotBoundaries = new(StringComparer.Ordinal)
    {
        "HumankindLLMBridge.SnapshotSyncHook",
        "HumankindLLMBridge.BattleReportL1Reader"
    };

    private static IEnumerable<MethodDefinition> ResolveBridgeTargets(
        MethodReference target,
        Dictionary<string, TypeDefinition> bridgeTypes,
        Dictionary<string, MethodDefinition> methodsByFullName)
    {
        if (target is MethodDefinition direct) { yield return direct; yield break; }
        if (target is GenericInstanceMethod generic) target = generic.ElementMethod;
        if (target is MethodDefinition element) { yield return element; yield break; }
        if (methodsByFullName.TryGetValue(target.FullName, out var exact)) { yield return exact; yield break; }
        if (!bridgeTypes.TryGetValue(target.DeclaringType.GetElementType().FullName, out var owner)) yield break;
        foreach (var candidate in owner.Methods)
            if (candidate.Name == target.Name && candidate.Parameters.Count == target.Parameters.Count)
                yield return candidate;
    }

    private static bool IsAllowedPreviewOrderCtor(
        string rootType, string rootMethod, MethodDefinition caller, MethodReference target)
    {
        if (rootType != "HumankindLLMBridge.BattlePreviewOrders" || rootMethod != "PreviewBattle" ||
            target.DeclaringType.FullName != "Amplitude.Mercury.Interop.OrderCreateBattle")
            return false;
        string decl = caller.DeclaringType.FullName;
        return decl == "HumankindLLMBridge.BattlePreviewOrders" ||
            decl.StartsWith("HumankindLLMBridge.BattlePreviewOrders/", StringComparison.Ordinal) ||
            (decl == "HumankindLLMBridge.OwnBattleEligibility" && caller.Name == "Direct");
    }

    private static IEnumerable<string> CheckPreviewPurity(
        ModuleDefinition bridge,
        IReadOnlyList<(string Type, string Method)> roots)
    {
        var bridgeTypes = bridge.GetTypes().ToDictionary(t => t.FullName, StringComparer.Ordinal);
        var methodsByFullName = new Dictionary<string, MethodDefinition>(StringComparer.Ordinal);
        foreach (var type in bridgeTypes.Values)
            foreach (var method in type.Methods)
                methodsByFullName[method.FullName] = method;

        foreach (var (rootType, rootMethod) in roots)
        {
            string rootLabel = rootType + "." + rootMethod;
            if (!bridgeTypes.TryGetValue(rootType, out var owner))
            {
                yield return "Missing preview type " + rootType;
                continue;
            }
            var entryPoints = owner.Methods.Where(m => m.Name == rootMethod).ToList();
            if (entryPoints.Count == 0)
            {
                yield return "Missing preview method " + rootLabel;
                continue;
            }

            // Pass 1: Full transitive call graph inside HumankindLLMBridge (zero exclusions).
            // Never dispatch orders or read implicit LocalEmpire anywhere in the call graph.
            var fullVisited = new HashSet<string>(StringComparer.Ordinal);
            var fullQueue = new Queue<MethodDefinition>();
            foreach (var entry in entryPoints)
                if (fullVisited.Add(entry.FullName)) fullQueue.Enqueue(entry);
            while (fullQueue.Count > 0)
            {
                var current = fullQueue.Dequeue();
                if (!current.HasBody) continue;
                foreach (var instruction in current.Body.Instructions)
                {
                    if (instruction.Operand is not MethodReference target) continue;
                    if (target.Name is "PostOrder" or "PostAndWaitOrder" or "PostAndTrackOrder" or "ExecuteBatch")
                        yield return $"Preview {rootLabel} reaches order dispatch {target.DeclaringType.FullName}.{target.Name} via {current.DeclaringType.FullName}.{current.Name}";
                    if (target.Name is "get_LocalEmpireIndex" or "get_LocalEmpire")
                        yield return $"Preview {rootLabel} reads {target.DeclaringType.FullName}.{target.Name} via {current.DeclaringType.FullName}.{current.Name}";
                    foreach (var next in ResolveBridgeTargets(target, bridgeTypes, methodsByFullName))
                        if (next.Module == bridge && fullVisited.Add(next.FullName)) fullQueue.Enqueue(next);
                }
            }

            // Pass 2: Preview-layer call graph (stopping only at read-only snapshot extractors
            // whose own button-eligibility validators instantiate local Order argument structs
            // without dispatching them, already proved dispatch-free by Pass 1).
            var previewVisited = new HashSet<string>(StringComparer.Ordinal);
            var previewQueue = new Queue<MethodDefinition>();
            foreach (var entry in entryPoints)
                if (previewVisited.Add(entry.FullName)) previewQueue.Enqueue(entry);
            while (previewQueue.Count > 0)
            {
                var current = previewQueue.Dequeue();
                if (!current.HasBody) continue;
                foreach (var instruction in current.Body.Instructions)
                {
                    if (instruction.Operand is not MethodReference target) continue;
                    if (target.Name == ".ctor" &&
                        target.DeclaringType.FullName.StartsWith("Amplitude.Mercury.Interop.Order", StringComparison.Ordinal) &&
                        !IsAllowedPreviewOrderCtor(rootType, rootMethod, current, target))
                        yield return $"Preview {rootLabel} instantiates {target.DeclaringType.FullName} via {current.DeclaringType.FullName}.{current.Name}";
                    foreach (var next in ResolveBridgeTargets(target, bridgeTypes, methodsByFullName))
                    {
                        if (next.Module != bridge || PreviewSnapshotBoundaries.Contains(next.DeclaringType.FullName))
                            continue;
                        if (previewVisited.Add(next.FullName)) previewQueue.Enqueue(next);
                    }
                }
            }
        }
    }

    private static void TestPreviewPurity()
    {
        using var sample = ModuleDefinition.CreateModule("PreviewSample", ModuleKind.Dll);
        var voidType = sample.ImportReference(typeof(void));
        var intType = sample.ImportReference(typeof(int));
        var objType = sample.ImportReference(typeof(object));
        var engineRef = new AssemblyNameReference("Amplitude.Mercury.Firstpass", new Version(0, 0, 0, 0));
        sample.AssemblyReferences.Add(engineRef);

        MethodReference ExternalMethod(string ns, string type, string name, TypeReference ret, bool hasThis = false) =>
            new(name, ret, new TypeReference(ns, type, sample, engineRef)) { HasThis = hasThis };

        var postOrder = ExternalMethod("Amplitude.Mercury.Sandbox", "SandboxManager", "PostOrder", voidType);
        var postAndTrackOrder = ExternalMethod("Amplitude.Mercury.Sandbox", "SandboxManager", "PostAndTrackOrder", voidType);
        var getLocalIdx = ExternalMethod("Amplitude.Mercury.Sandbox", "Sandbox", "get_LocalEmpireIndex", intType, hasThis: true);
        var getLocalEmp = ExternalMethod("Amplitude.Mercury.Sandbox", "Sandbox", "get_LocalEmpire", objType, hasThis: true);
        var orderAttackCtor = ExternalMethod("Amplitude.Mercury.Interop", "OrderBattleAttack", ".ctor", voidType, hasThis: true);
        var orderCreateCtor = ExternalMethod("Amplitude.Mercury.Interop", "OrderCreateBattle", ".ctor", voidType, hasThis: true);

        MethodDefinition AddMethod(TypeDefinition owner, string name, Action<ILProcessor> emit)
        {
            var m = new MethodDefinition(name, MethodAttributes.Public | MethodAttributes.Static, voidType);
            emit(m.Body.GetILProcessor());
            owner.Methods.Add(m);
            return m;
        }

        var executor = new TypeDefinition("HumankindLLMBridge", "OrderExecutor", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var closure = new TypeDefinition("", "<>c", TypeAttributes.NestedPrivate);
        executor.NestedTypes.Add(closure);
        var battlePreview = new TypeDefinition("HumankindLLMBridge", "BattlePreviewOrders", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var battleClosure = new TypeDefinition("", "<>c__DisplayClass0_0", TypeAttributes.NestedPrivate);
        battlePreview.NestedTypes.Add(battleClosure);
        var eligibility = new TypeDefinition("HumankindLLMBridge", "OwnBattleEligibility", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var snapshotHook = new TypeDefinition("HumankindLLMBridge", "SnapshotSyncHook", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        sample.Types.Add(executor);
        sample.Types.Add(battlePreview);
        sample.Types.Add(eligibility);
        sample.Types.Add(snapshotHook);

        var postAndWait = AddMethod(executor, "PostAndWaitOrder", il => il.Emit(OpCodes.Ret));
        var pureHelper = AddMethod(executor, "PureHelper", il => il.Emit(OpCodes.Ret));
        var lambdaDispatch = AddMethod(closure, "<IndirectDispatch>b__0", il => { il.Emit(OpCodes.Call, postAndWait); il.Emit(OpCodes.Ret); });
        var localEmpHelper = AddMethod(executor, "ReadLocalEmpire", il => { il.Emit(OpCodes.Ldnull); il.Emit(OpCodes.Callvirt, getLocalEmp); il.Emit(OpCodes.Pop); il.Emit(OpCodes.Ret); });
        var directEligibility = AddMethod(eligibility, "Direct", il => { il.Emit(OpCodes.Newobj, orderCreateCtor); il.Emit(OpCodes.Pop); il.Emit(OpCodes.Ret); });
        var snapValidator = AddMethod(snapshotHook, "PlayerBattle", il => { il.Emit(OpCodes.Newobj, orderAttackCtor); il.Emit(OpCodes.Pop); il.Emit(OpCodes.Ret); });
        var snapBadDispatch = AddMethod(snapshotHook, "BadSnapshotDispatch", il => { il.Emit(OpCodes.Call, postOrder); il.Emit(OpCodes.Ret); });
        var snapBadLocal = AddMethod(snapshotHook, "BadSnapshotLocal", il => { il.Emit(OpCodes.Ldnull); il.Emit(OpCodes.Callvirt, getLocalIdx); il.Emit(OpCodes.Pop); il.Emit(OpCodes.Ret); });

        AddMethod(executor, "CleanPreview", il => { il.Emit(OpCodes.Call, pureHelper); il.Emit(OpCodes.Call, snapValidator); il.Emit(OpCodes.Ret); });
        AddMethod(executor, "DirectPostOrder", il => { il.Emit(OpCodes.Call, postOrder); il.Emit(OpCodes.Ret); });
        AddMethod(executor, "DirectPostAndTrackOrder", il => { il.Emit(OpCodes.Call, postAndTrackOrder); il.Emit(OpCodes.Ret); });
        AddMethod(executor, "IndirectDispatch", il => { il.Emit(OpCodes.Ldftn, lambdaDispatch); il.Emit(OpCodes.Pop); il.Emit(OpCodes.Ret); });
        AddMethod(executor, "DirectLocalIndex", il => { il.Emit(OpCodes.Ldnull); il.Emit(OpCodes.Callvirt, getLocalIdx); il.Emit(OpCodes.Pop); il.Emit(OpCodes.Ret); });
        AddMethod(executor, "IndirectLocalEmpire", il => { il.Emit(OpCodes.Call, localEmpHelper); il.Emit(OpCodes.Ret); });
        AddMethod(executor, "BadOrderAttack", il => { il.Emit(OpCodes.Newobj, orderAttackCtor); il.Emit(OpCodes.Pop); il.Emit(OpCodes.Ret); });
        AddMethod(executor, "BadOrderCreateOutsideBattlePreview", il => { il.Emit(OpCodes.Newobj, orderCreateCtor); il.Emit(OpCodes.Pop); il.Emit(OpCodes.Ret); });
        AddMethod(executor, "SnapshotLeaksDispatch", il => { il.Emit(OpCodes.Call, snapBadDispatch); il.Emit(OpCodes.Ret); });
        AddMethod(executor, "SnapshotLeaksLocal", il => { il.Emit(OpCodes.Call, snapBadLocal); il.Emit(OpCodes.Ret); });

        var projectClosure = AddMethod(battleClosure, "<PreviewBattle>g__Project|0", il => { il.Emit(OpCodes.Newobj, orderCreateCtor); il.Emit(OpCodes.Pop); il.Emit(OpCodes.Ret); });
        AddMethod(battlePreview, "PreviewBattle", il => { il.Emit(OpCodes.Ldftn, projectClosure); il.Emit(OpCodes.Pop); il.Emit(OpCodes.Call, directEligibility); il.Emit(OpCodes.Ret); });
        AddMethod(battlePreview, "BadBattlePreview", il => { il.Emit(OpCodes.Newobj, orderAttackCtor); il.Emit(OpCodes.Pop); il.Emit(OpCodes.Ret); });

        bool HasError(string type, string method) => CheckPreviewPurity(sample, new[] { (type, method) }).Any();
        if (HasError("HumankindLLMBridge.OrderExecutor", "CleanPreview") ||
            HasError("HumankindLLMBridge.BattlePreviewOrders", "PreviewBattle") ||
            !HasError("HumankindLLMBridge.OrderExecutor", "MissingPreview") ||
            !HasError("HumankindLLMBridge.OrderExecutor", "DirectPostOrder") ||
            !HasError("HumankindLLMBridge.OrderExecutor", "DirectPostAndTrackOrder") ||
            !HasError("HumankindLLMBridge.OrderExecutor", "IndirectDispatch") ||
            !HasError("HumankindLLMBridge.OrderExecutor", "DirectLocalIndex") ||
            !HasError("HumankindLLMBridge.OrderExecutor", "IndirectLocalEmpire") ||
            !HasError("HumankindLLMBridge.OrderExecutor", "BadOrderAttack") ||
            !HasError("HumankindLLMBridge.OrderExecutor", "BadOrderCreateOutsideBattlePreview") ||
            !HasError("HumankindLLMBridge.OrderExecutor", "SnapshotLeaksDispatch") ||
            !HasError("HumankindLLMBridge.OrderExecutor", "SnapshotLeaksLocal") ||
            !HasError("HumankindLLMBridge.BattlePreviewOrders", "BadBattlePreview"))
            throw new InvalidDataException("Preview purity controls failed.");
    }

    internal static int Verify(string root)
    {
        TestNestedScope();
        TestPreviewPurity();
        var src=Path.Combine(root,"src");
        var bridgePath=Path.Combine(src,"HumankindLLMBridge","bin","Release","net472","HumankindLLMBridge.dll");
        using var bridge=ModuleDefinition.ReadModule(bridgePath);
        using var host=ModuleDefinition.ReadModule(Path.Combine(src,"HumankindArena.CliHost","bin","Release","net8.0","HumankindArena.CliHost.dll"));
        using var dto=ModuleDefinition.ReadModule(Path.Combine(src,"HumankindArena.Orchestrator","bin","Release","net8.0","HumankindArena.Contracts.dll"));
        var contract=Path.Combine(Path.GetDirectoryName(bridgePath)!,"HumankindArena.Contracts.dll");
        if (!File.ReadAllBytes(contract).AsSpan().SequenceEqual(File.ReadAllBytes(dto.FileName)))
            throw new InvalidDataException("Plugin and host contracts differ.");
        var actual=bridge.GetTypes().ToDictionary(t=>t.FullName);
        var shipped=host.GetTypes().ToDictionary(t=>t.FullName);
        string[] Files(string name)=>Directory.GetFiles(Path.Combine(src,"PlayerScope",name),"*.cs",SearchOption.AllDirectories);
        var ruleFiles=Files("PlayerRules");
        var rules=Declarations(ruleFiles).ToArray();
        var guards=Declarations(Files("BridgeGuard")).GroupBy(d=>d.Key)
            .ToDictionary(g=>g.Key,g=>g.SelectMany(d=>d.Members).ToHashSet());
        var conflicts=rules.SelectMany(rule=>Check(rule,actual,shipped,guards)).ToList();
        // Explicit observer targets are not player actions. Reject attribute
        // discovery, a leaked observer type or an order-producing implementation.
        foreach(string type in new[]{"OperatorSiegeHooks","RegisterOperatorSiege","OperatorSiegeSurrender",
                 "OperatorSiegeAbandon","OperatorSiegeWitness"})
        {
            string name="HumankindLLMBridge."+type;
            if (!actual.TryGetValue(name,out var observer) || shipped.ContainsKey(name) || dto.GetType(name)!=null ||
                observer.CustomAttributes.Any(a=>a.AttributeType.FullName=="HarmonyLib.HarmonyPatch") ||
                observer.Methods.Where(m=>m.HasBody).SelectMany(m=>m.Body.Instructions).Any(i=>
                    i.Operand is MethodReference target &&
                    (target.Name is "PostAndWaitOrder" or "PostOrder" or "ExecuteBatch" ||
                     target.Name==".ctor" && target.DeclaringType.FullName.StartsWith("Amplitude.Mercury.Interop.Order",StringComparison.Ordinal))))
                conflicts.Add("Unexpected siege observer scope "+name);
        }
        foreach(var banned in new[]{"HumankindArena.CliHost","HumankindArena.Orchestrator"})
            if(bridge.AssemblyReferences.Any(a=>a.Name==banned))conflicts.Add(banned);
        conflicts.AddRange(dto.GetTypes().Where(t=>t.FullName.StartsWith(Scope+".",StringComparison.Ordinal) ||
            t.Methods.Any(m=>m.Name=="ShallowCopy")).Select(t=>t.FullName));
        conflicts.AddRange(CheckPreviewPurity(bridge, PreviewRoots));
        if(conflicts.Count>0 || rules.Length==0 || !actual.ContainsKey(Scope+".FieldIdentity") || !actual.ContainsKey(Scope+".TacticalGuard"))
            throw new InvalidDataException("Unexpected plugin scope or missing client code. "+string.Join(", ",conflicts));
        Console.WriteLine($"PASS · {rules.Length} declarations in {ruleFiles.Length} client files · {rules.Count(r=>guards.ContainsKey(r.Key))} split declarations · {PreviewRoots.Length} read-only previews pure · nested & purity controls passed · shared contracts identical");
        return 0;
    }
}
