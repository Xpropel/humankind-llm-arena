using Mono.Cecil;

namespace BindingVerifier;

internal static partial class Program
{
    private static string ManagedDir = string.Empty;
    private static string ResolveGameDir(string[] args)
    {
        if (args.Length > 1 && !string.IsNullOrWhiteSpace(args[1]))
            return Path.GetFullPath(args[1]);
        string? envDir = Environment.GetEnvironmentVariable("HUMANKIND_INSTALL_DIR");
        if (string.IsNullOrWhiteSpace(envDir))
            envDir = Environment.GetEnvironmentVariable("HUMANKIND_GAME_DIR");
        return Path.GetFullPath(!string.IsNullOrWhiteSpace(envDir) ? envDir.Trim() : @".local\HUMANKIND");
    }

    private static int Main(string[] args)
    {
        var gameDir = ResolveGameDir(args);
        ManagedDir=Path.Combine(gameDir,"Humankind_Data","Managed");
        var pluginPath=args.Length>0 ? args[0] : Path.Combine(gameDir,"BepInEx","plugins","HumankindLLMBridge","HumankindLLMBridge.dll");
        if (!File.Exists(pluginPath))
        {
            Console.Error.WriteLine($"[FAIL] Plugin DLL not found: {pluginPath}");
            return 1;
        }

        var resolver = new DefaultAssemblyResolver();
        var binaryFolder=Path.GetDirectoryName(Path.GetFullPath(pluginPath))!;
        if (!File.Exists(Path.Combine(binaryFolder,"HumankindArena.Contracts.dll")))
        {
            Console.Error.WriteLine("Missing the Contracts assembly beside the selected plugin.");
            return 1;
        }
        resolver.AddSearchDirectory(binaryFolder);
        resolver.AddSearchDirectory(Path.Combine(gameDir,"BepInEx","core"));
        resolver.AddSearchDirectory(ManagedDir);

        var readerParams = new ReaderParameters { AssemblyResolver = resolver };
        using var pluginMod = ModuleDefinition.ReadModule(pluginPath, readerParams);

        Console.WriteLine($"Inspecting {pluginPath}...");

        int memberErrors = 0;
        int checkedMembers = 0;

        // 1. Verify every external MemberReference (methods and fields) resolves cleanly in game/BepInEx assemblies
        foreach (var mr in pluginMod.GetMemberReferences())
        {
            checkedMembers++;
            var declAsm = mr.DeclaringType?.Scope?.Name ?? "";
            // Skip core BCL types that map to Mono mscorlib/netstandard facades differently on net8 resolver
            if (declAsm is "mscorlib" or "System" or "System.Core" or "netstandard")
                continue;

            try
            {
                if (mr is MethodReference mref)
                {
                    var resolved = mref.Resolve();
                    if (resolved == null)
                    {
                        Console.Error.WriteLine($"[UNRESOLVED METHOD] {mref.FullName} (in {declAsm})");
                        memberErrors++;
                    }
                }
                else if (mr is FieldReference fref)
                {
                    var resolved = fref.Resolve();
                    if (resolved == null)
                    {
                        Console.Error.WriteLine($"[UNRESOLVED FIELD] {fref.FullName} (in {declAsm})");
                        memberErrors++;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[RESOLVE EXCEPTION] {mr.FullName}: {ex.Message}");
                memberErrors++;
            }
        }

        // 2. Verify every [HarmonyPatch] target class, method, parameter types, and injected ___fieldName parameters!
        int patchCount = 0;
        int patchErrors = 0;
        foreach (var type in EnumerateAllTypes(pluginMod))
        {
            var patchAttrs = type.CustomAttributes
                .Where(a => a.AttributeType.FullName == "HarmonyLib.HarmonyPatch")
                .ToList();
            if (patchAttrs.Count == 0) continue;

            patchCount++;
            foreach (var attr in patchAttrs)
            {
                if (attr.ConstructorArguments.Count < 2)
                {
                    if (attr.ConstructorArguments.Count==0 && VerifyDynamic(type,readerParams))
                        Console.WriteLine($"[DYNAMIC OK] {type.FullName}");
                    else
                    {
                        Console.Error.WriteLine($"[PATCH FAIL] unverified dynamic target {type.FullName}");
                        patchErrors++;
                    }
                    continue;
                }

                var targetTypeRef = attr.ConstructorArguments[0].Value as TypeReference;
                var targetTypeNameStr = attr.ConstructorArguments[0].Value as string;
                var methodName = attr.ConstructorArguments[1].Value as string;
                TypeReference[]? argTypes = null;
                if (attr.ConstructorArguments.Count >= 3 && attr.ConstructorArguments[2].Value is CustomAttributeArgument[] arr)
                {
                    argTypes = arr.Select(x => (TypeReference)x.Value).ToArray();
                }

                TypeDefinition? targetTypeDef = null;
                if (targetTypeRef != null)
                {
                    targetTypeDef = targetTypeRef.Resolve();
                }
                else if (!string.IsNullOrEmpty(targetTypeNameStr))
                {
                    // Harmony 2.9 Type.GetType() requires an assembly-qualified name ("Namespace.Type, AssemblyName")!
                    if (!targetTypeNameStr.Contains(','))
                    {
                        Console.Error.WriteLine($"[PATCH FAIL] {type.FullName}: string HarmonyPatch type '{targetTypeNameStr}' MUST include assembly name (e.g. 'Type, Assembly') for Harmony 2.9 Type.GetType()!");
                        patchErrors++;
                        continue;
                    }
                    var typeOnly = targetTypeNameStr.Split(',')[0].Trim();
                    targetTypeDef = FindTypeInManagedAssemblies(typeOnly, readerParams);
                }

                if (targetTypeDef == null || string.IsNullOrEmpty(methodName))
                {
                    Console.Error.WriteLine($"[PATCH FAIL] {type.FullName}: cannot resolve target type {targetTypeRef?.FullName ?? targetTypeNameStr} or method {methodName}");
                    patchErrors++;
                    continue;
                }

                var candidates = targetTypeDef.Methods.Where(m => m.Name == methodName).ToList();
                if (argTypes != null)
                {
                    candidates = candidates.Where(m =>
                        m.Parameters.Count == argTypes.Length &&
                        m.Parameters.Select((p, idx) => p.ParameterType.FullName == argTypes[idx].FullName).All(ok => ok))
                        .ToList();
                }

                if (candidates.Count == 0)
                {
                    Console.Error.WriteLine($"[PATCH FAIL] {type.FullName}: method {targetTypeDef.FullName}.{methodName} not found!");
                    patchErrors++;
                    continue;
                }

                if (type.FullName=="HumankindLLMBridge.ManualBattleWait" && !VerifyManualBattleWait(candidates))
                {
                    patchErrors++;
                    continue;
                }

                Console.WriteLine($"[PATCH OK] {type.Name} -> {targetTypeDef.FullName}.{methodName} (matched {candidates.Count} overload(s))");

                // Verify Harmony ___fieldName injections on Prefix/Postfix methods
                foreach (var hookMethod in type.Methods.Where(m => m.Name is "Prefix" or "Postfix"))
                {
                    foreach (var p in hookMethod.Parameters)
                    {
                        if (!p.Name.StartsWith("___", StringComparison.Ordinal)) continue;
                        var fieldName = p.Name[3..];
                        var fieldDef = FindFieldInHierarchy(targetTypeDef, fieldName);
                        if (fieldDef == null)
                        {
                            Console.Error.WriteLine($"[PATCH FIELD FAIL] {type.FullName}.{hookMethod.Name} injects ___{fieldName}, which does not exist on {targetTypeDef.FullName}!");
                            patchErrors++;
                        }
                        else
                        {
                            Console.WriteLine($"  [FIELD OK] ___{fieldName} -> {fieldDef.FieldType.Name} {fieldDef.DeclaringType.Name}.{fieldDef.Name}");
                        }
                    }
                }
            }
        }

        // 3. Verify ReShade / BepInEx coexistence files in game directory
        if (VerifyOperatorSiege(pluginMod,readerParams))patchCount+=3;
        else
        {
            Console.Error.WriteLine("[PATCH FAIL] Operator siege binding drift. Check the observer, callbacks and native signatures.");
            patchErrors++;
        }
        if (!VerifyReflectedBindings(readerParams))
        {
            patchErrors++;
        }

        bool hasWinhttp = File.Exists(Path.Combine(gameDir, "winhttp.dll"));
        bool hasOpengl = File.Exists(Path.Combine(gameDir, "opengl32.dll"));
        bool hasContracts = File.Exists(Path.Combine(binaryFolder, "HumankindArena.Contracts.dll"));

        Console.WriteLine($"Checked {checkedMembers} member references -> {memberErrors} unresolved references");
        Console.WriteLine($"Verified {patchCount} Harmony patch classes -> {patchErrors} patch errors");
        Console.WriteLine($"Deployment checks -> winhttp.dll={hasWinhttp}, opengl32.dll(ReShade)={hasOpengl}, Contracts.dll={hasContracts}");

        if (memberErrors == 0 && patchErrors == 0 && patchCount > 0 && hasWinhttp && hasContracts)
        {
            Console.WriteLine("SUCCESS: static members and Harmony target bindings passed. Runtime installation is checked separately.");
            return 0;
        }

        Console.Error.WriteLine("FAILURE: Binding verification detected errors.");
        return 2;
    }

    private static IEnumerable<TypeDefinition> EnumerateAllTypes(ModuleDefinition mod)
    {
        foreach (var t in mod.Types)
        {
            yield return t;
            foreach (var n in EnumerateNested(t))
                yield return n;
        }
    }

    private static IEnumerable<TypeDefinition> EnumerateNested(TypeDefinition td)
    {
        foreach (var n in td.NestedTypes)
        {
            yield return n;
            foreach (var sub in EnumerateNested(n))
                yield return sub;
        }
    }

    private static FieldDefinition? FindFieldInHierarchy(TypeDefinition? td, string fieldName)
    {
        while (td != null)
        {
            var f = td.Fields.FirstOrDefault(x => x.Name == fieldName);
            if (f != null) return f;
            td = td.BaseType?.Resolve();
        }
        return null;
    }

    private static TypeDefinition? FindTypeInManagedAssemblies(string fullTypeName, ReaderParameters readerParams)
    {
        foreach (var dll in new[] { "Amplitude.Mercury.Firstpass.dll", "Assembly-CSharp.dll", "Amplitude.Mercury.AI.Brain.dll", "Amplitude.Mercury.Data.dll", "Amplitude.Mercury.Terrain.dll", "Amplitude.Framework.dll" })
        {
            var p = Path.Combine(ManagedDir, dll);
            if (!File.Exists(p)) continue;
            var mod = ModuleDefinition.ReadModule(p, readerParams);
            var td = EnumerateAllTypes(mod).FirstOrDefault(t => t.FullName == fullTypeName);
            if (td != null) return td;
        }
        return null;
    }
}
