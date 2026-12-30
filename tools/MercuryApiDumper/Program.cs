using System.Text;
using Mono.Cecil;

namespace MercuryApiDumper;

internal static class Program
{
    private static string ResolveGameDir(string[] args)
    {
        if (args.Length > 0 && !string.IsNullOrWhiteSpace(args[0]))
            return Path.GetFullPath(args[0]);
        string? envDir = Environment.GetEnvironmentVariable("HUMANKIND_INSTALL_DIR");
        if (string.IsNullOrWhiteSpace(envDir))
            envDir = Environment.GetEnvironmentVariable("HUMANKIND_GAME_DIR");
        return Path.GetFullPath(!string.IsNullOrWhiteSpace(envDir) ? envDir.Trim() : @".local\HUMANKIND");
    }

    private static string ResolveOutputPath(string[] args)
    {
        if (args.Length > 1 && !string.IsNullOrWhiteSpace(args[1]))
            return Path.GetFullPath(args[1]);
        string? envOut = Environment.GetEnvironmentVariable("HK_ARENA_SCHEMA_OUTPUT");
        if (!string.IsNullOrWhiteSpace(envOut))
            return Path.GetFullPath(envOut.Trim());
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return Path.Combine(dir.FullName, "docs", "mercury_schema_reference.md");
        }
        return @".local\mercury_schema_reference.md";
    }

    private static readonly string[] TargetAssemblies =
    [
        "Amplitude.Mercury.Firstpass.dll",
        "Amplitude.Mercury.Data.dll",
        "Amplitude.Mercury.Terrain.dll",
        "Amplitude.Mercury.AI.Brain.dll",
        "Amplitude.Framework.dll",
        "Amplitude.dll",
        "Assembly-CSharp.dll"
    ];

    private static readonly string[] ExactTypes =
    [
        // Sandbox & AI Sync
        "Amplitude.Mercury.Sandbox.Sandbox",
        "Amplitude.Mercury.Sandbox.SandboxManager",
        "Amplitude.Mercury.Sandbox.OrderPolicyController",
        "Amplitude.Mercury.AI.AIController",
        "Amplitude.Mercury.AI.AISynchronizationController",
        "Amplitude.Mercury.AI.Preferences",
        "Amplitude.Mercury.AI.ControlledByHumanBinding",
        "Amplitude.Mercury.AI.EmpireReadyOrderPolicy",
        "Amplitude.Mercury.Presentation.PresentationVisibilityController",
        "Amplitude.Mercury.Presentation.Presentation",

        // Simulation Entities
        "Amplitude.Mercury.Simulation.Empire",
        "Amplitude.Mercury.Simulation.MajorEmpire",
        "Amplitude.Mercury.Simulation.MinorEmpire",
        "Amplitude.Mercury.Simulation.Settlement",
        "Amplitude.Mercury.Simulation.District",
        "Amplitude.Mercury.Simulation.ConstructionQueue",
        "Amplitude.Mercury.Simulation.Construction",
        "Amplitude.Mercury.Simulation.TechnologyQueue",
        "Amplitude.Mercury.Simulation.Army",
        "Amplitude.Mercury.Simulation.Unit",
        "Amplitude.Mercury.Simulation.UnitCollection",
        "Amplitude.Mercury.Simulation.World",
        "Amplitude.Mercury.Simulation.Territory",
        "Amplitude.Mercury.Simulation.Region",
        "Amplitude.Mercury.Simulation.TileInfo",
        "Amplitude.Mercury.Simulation.WorldPosition",
        "Amplitude.Mercury.Simulation.VisibilityController",
        "Amplitude.Mercury.Simulation.DiplomaticRelation",
        "Amplitude.Mercury.Simulation.DiplomaticEmbassy",
        "Amplitude.Mercury.Simulation.Battle",
        "Amplitude.Mercury.Simulation.BattleGroup",
        "Amplitude.Mercury.Simulation.BattleUnit",
        "Amplitude.Mercury.Simulation.BattleArena",
        "Amplitude.Mercury.Simulation.MajorEmpireTerritory",
        "Amplitude.Mercury.Simulation.MajorEmpireDistrictInfo",
        "Amplitude.Mercury.Simulation.MajorEmpireConstructionInfo",
        "Amplitude.Mercury.Simulation.MajorEmpireTileInfo",
        "Amplitude.Mercury.Simulation.ResourceDeposit",
        "Amplitude.Mercury.Simulation.NaturalWonder",
        "Amplitude.Mercury.Simulation.Curiosity",
        "Amplitude.Mercury.Simulation.Religion",
        "Amplitude.Mercury.Simulation.TradeNode",

        // Departments
        "Amplitude.Mercury.Simulation.DepartmentOfDevelopment",
        "Amplitude.Mercury.Simulation.DepartmentOfTheTreasury",
        "Amplitude.Mercury.Simulation.DepartmentOfScience",
        "Amplitude.Mercury.Simulation.DepartmentOfCulture",
        "Amplitude.Mercury.Simulation.DepartmentOfForeignAffairs",
        "Amplitude.Mercury.Simulation.DepartmentOfCommerce",
        "Amplitude.Mercury.Simulation.DepartmentOfReligion",
        "Amplitude.Mercury.Simulation.DepartmentOfHistory",
        "Amplitude.Mercury.Simulation.DepartmentOfTheInterior",
        "Amplitude.Mercury.Simulation.DepartmentOfDefense",
        "Amplitude.Mercury.Simulation.DepartmentOfResources",
        "Amplitude.Mercury.Simulation.DepartmentOfIndustry",
        "Amplitude.Mercury.Simulation.DepartmentOfLabour",
        "Amplitude.Mercury.Simulation.DepartmentOfTransportation",
        "Amplitude.Mercury.Simulation.DepartmentOfBattles",
        "Amplitude.Mercury.Simulation.DepartmentOfAutomation",
        "Amplitude.Mercury.Simulation.DepartmentOfCommunication",

        // Ancillaries & Global Managers
        "Amplitude.Mercury.Simulation.NarrativeEventManager",
        "Amplitude.Mercury.Simulation.NarrativeEvent",
        "Amplitude.Mercury.Simulation.ArtificialWonderManager",
        "Amplitude.Mercury.Simulation.CompetitiveDeedsManager",
        "Amplitude.Mercury.Simulation.PollutionManager",
        "Amplitude.Mercury.Simulation.TradeController",
        "Amplitude.Mercury.Simulation.CultureManager",
        "Amplitude.Mercury.Simulation.ReligionManager",
        "Amplitude.Mercury.Simulation.MinorFactionManager",
        "Amplitude.Mercury.Simulation.CuriosityManager",
        "Amplitude.Mercury.Simulation.FameRankingController",
        "Amplitude.Mercury.Simulation.DiplomaticAncillary",
        "Amplitude.Mercury.Simulation.BattleRepository",
        "Amplitude.Mercury.Simulation.ConstructionController",
        "Amplitude.Mercury.Simulation.EraStarInfo",
        "Amplitude.Mercury.Simulation.NextFactionInfo",
        "Amplitude.Mercury.Simulation.CivicInfo",
        "Amplitude.Mercury.Simulation.IdeologicalAxisInfo",
        "Amplitude.Mercury.Simulation.Grievance",
        "Amplitude.Mercury.Simulation.DiplomaticDemand",
        "Amplitude.Mercury.Simulation.Timeline",

        // Interop.AI Snapshots & Entities & Data
        "Amplitude.Mercury.Interop.AI.Snapshots",
        "Amplitude.Mercury.Interop.AI.WorldSnapshot",
        "Amplitude.Mercury.Interop.AI.GameSnapshot",
        "Amplitude.Mercury.Interop.AI.DataSnapshot",
        "Amplitude.Mercury.Interop.AI.InternationalSnapshot",
        "Amplitude.Mercury.Interop.AI.CultureSnapshot",
        "Amplitude.Mercury.Interop.AI.ReligionSnapshot",
        "Amplitude.Mercury.Interop.AI.TradeSnapshot",
        "Amplitude.Mercury.Interop.AI.NarrativeEventsSnapshot",
        "Amplitude.Mercury.Interop.AI.SurrenderSnapshot",
        "Amplitude.Mercury.Interop.AI.DistrictPlacementSnapshot",
        "Amplitude.Mercury.Interop.AI.PollutionSnapshot",
        "Amplitude.Mercury.Interop.AI.AffinitySnapshot",
        "Amplitude.Mercury.Interop.AI.BattleSnapshot",
        "Amplitude.Mercury.Interop.AI.LocalizationHelpers",
        "Amplitude.Mercury.Interop.AI.AIEntityRepository",

        // Interop (Human UI Snapshots & Key Info Types)
        "Amplitude.Mercury.Interop.Snapshots",
        "Amplitude.Mercury.Interop.GameSnapshot",
        "Amplitude.Mercury.Interop.WorldSnapshot",
        "Amplitude.Mercury.Interop.EmpireInfo",
        "Amplitude.Mercury.Interop.LocalEmpireInfo",
        "Amplitude.Mercury.Interop.VisibilityInfo",
        "Amplitude.Mercury.Interop.DiplomaticActionInfo",
        "Amplitude.Mercury.Interop.NotificationBannerSnapshot",
        "Amplitude.Mercury.Interop.FameSnapshot",

        // Core Value Types
        "Amplitude.Mercury.WorldPosition",
        "Amplitude.FixedPoint",
        "Amplitude.StaticString",
        "Amplitude.Framework.Simulation.SimulationProperty",
        "Amplitude.Framework.Simulation.Property",
        "Amplitude.Framework.Localization.ILocalizationService"
    ];

    private static readonly string[] NamespacePrefixes =
    [
        "Amplitude.Mercury.Interop.AI.Entities",
        "Amplitude.Mercury.Interop.AI.Data"
    ];

    private static int Main(string[] args)
    {
        string managedDir = Path.Combine(ResolveGameDir(args), "Humankind_Data", "Managed");
        string outputPath = ResolveOutputPath(args);
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(managedDir);
        var readerParams = new ReaderParameters { AssemblyResolver = resolver };

        var modules = new Dictionary<string, ModuleDefinition>(StringComparer.OrdinalIgnoreCase);
        var allTypes = new Dictionary<string, TypeDefinition>(StringComparer.Ordinal);

        try
        {
            foreach (var asmName in TargetAssemblies)
            {
                var path = Path.Combine(managedDir, asmName);
                if (!File.Exists(path))
                {
                    Console.WriteLine($"[WARN] Missing assembly: {path}");
                    continue;
                }

                var mod = ModuleDefinition.ReadModule(path, readerParams);
                modules[asmName] = mod;
                foreach (var t in mod.Types)
                {
                    RegisterRecursive(t, allTypes);
                }
            }

            var sb = new StringBuilder(1024 * 512);
            sb.AppendLine("# Humankind Mercury Engine Schema Reference (Build 1.31.4857)");
            sb.AppendLine();
            sb.AppendLine($"Generated automatically from `{managedDir}` using `MercuryApiDumper` (C# + Mono.Cecil).");
            sb.AppendLine();

            var dumped = new HashSet<string>(StringComparer.Ordinal);

            sb.AppendLine("## 1. Exact Core Engine Types");
            sb.AppendLine();
            foreach (var name in ExactTypes)
            {
                if (allTypes.TryGetValue(name, out var td))
                {
                    DumpType(sb, td);
                    dumped.Add(td.FullName);
                }
                else
                {
                    // Try partial match on short name if namespace differs
                    var candidates = allTypes.Values
                        .Where(t => t.Name.Equals(name.Split('.').Last(), StringComparison.Ordinal) &&
                                    t.Namespace.StartsWith("Amplitude", StringComparison.Ordinal))
                        .Take(3)
                        .ToList();
                    if (candidates.Count > 0)
                    {
                        foreach (var c in candidates)
                        {
                            if (dumped.Add(c.FullName))
                                DumpType(sb, c);
                        }
                    }
                    else
                    {
                        sb.AppendLine($"### [NOT FOUND] `{name}`");
                        sb.AppendLine();
                    }
                }
            }

            sb.AppendLine("## 2. Interop.AI Entities & Data Types");
            sb.AppendLine();
            foreach (var td in allTypes.Values
                .Where(t => NamespacePrefixes.Any(p => t.Namespace == p) && !t.Name.StartsWith("<"))
                .OrderBy(t => t.FullName, StringComparer.Ordinal))
            {
                if (dumped.Add(td.FullName))
                    DumpType(sb, td);
            }

            sb.AppendLine("## 3. Key Nested Snapshot Data Types & Localization / UI Helpers");
            sb.AppendLine();
            foreach (var td in allTypes.Values
                .Where(t =>
                    (t.FullName.StartsWith("Amplitude.Mercury.Interop.GameSnapshot/", StringComparison.Ordinal) ||
                     t.FullName.StartsWith("Amplitude.Mercury.Interop.WorldSnapshot/", StringComparison.Ordinal) ||
                     t.FullName.StartsWith("Amplitude.Mercury.Interop.FameSnapshot/", StringComparison.Ordinal) ||
                     t.FullName.StartsWith("Amplitude.Mercury.Interop.NotificationBannerSnapshot/", StringComparison.Ordinal) ||
                     t.Name.Contains("Localization", StringComparison.Ordinal) && t.Namespace.StartsWith("Amplitude", StringComparison.Ordinal) ||
                     t.Name.Contains("EraStar", StringComparison.Ordinal) && t.Namespace.StartsWith("Amplitude.Mercury", StringComparison.Ordinal) ||
                     t.Name.Contains("Grievance", StringComparison.Ordinal) && t.Namespace.StartsWith("Amplitude.Mercury.Simulation", StringComparison.Ordinal) ||
                     t.Name.Contains("Demand", StringComparison.Ordinal) && t.Namespace.StartsWith("Amplitude.Mercury.Simulation", StringComparison.Ordinal) ||
                     t.Name.Contains("Civic", StringComparison.Ordinal) && t.Namespace.StartsWith("Amplitude.Mercury.Simulation", StringComparison.Ordinal) ||
                     t.Name.Contains("Ideolog", StringComparison.Ordinal) && t.Namespace.StartsWith("Amplitude.Mercury.Simulation", StringComparison.Ordinal) ||
                     t.Name.Contains("Wonder", StringComparison.Ordinal) && t.Namespace.StartsWith("Amplitude.Mercury.Simulation", StringComparison.Ordinal) ||
                     t.Name.Contains("NarrativeEvent", StringComparison.Ordinal) && t.Namespace.StartsWith("Amplitude.Mercury", StringComparison.Ordinal)) &&
                    !t.Name.StartsWith("<"))
                .OrderBy(t => t.FullName, StringComparer.Ordinal))
            {
                if (dumped.Add(td.FullName))
                    DumpType(sb, td);
            }

            File.WriteAllText(outputPath, sb.ToString(), Encoding.UTF8);
            Console.WriteLine($"Dumped {dumped.Count} types ({sb.Length:N0} chars) to {outputPath}");
            return 0;
        }
        finally
        {
            foreach (var mod in modules.Values)
                mod.Dispose();
        }
    }

    private static void RegisterRecursive(TypeDefinition td, Dictionary<string, TypeDefinition> map)
    {
        if (!map.ContainsKey(td.FullName))
            map[td.FullName] = td;
        foreach (var nested in td.NestedTypes)
            RegisterRecursive(nested, map);
    }

    private static void DumpType(StringBuilder sb, TypeDefinition td)
    {
        var kind = td.IsEnum ? "enum" : td.IsInterface ? "interface" : td.IsValueType ? "struct" : "class";
        var baseName = td.BaseType != null ? $" : {FormatType(td.BaseType)}" : "";
        sb.AppendLine($"### `{td.FullName}` ({kind}{baseName}) [{td.Module.Name}]");
        sb.AppendLine();

        if (td.IsEnum)
        {
            sb.AppendLine("Values: " + string.Join(", ",
                td.Fields.Where(f => f.IsStatic).Select(f => $"{f.Name}={f.Constant}")));
            sb.AppendLine();
            return;
        }

        var fields = td.Fields.Where(f => !f.Name.Contains("k__BackingField")).ToList();
        if (fields.Count > 0)
        {
            sb.AppendLine("**Fields:**");
            foreach (var f in fields)
            {
                var access = f.IsPublic ? "pub" : f.IsFamily ? "prot" : "priv";
                var stat = f.IsStatic ? " static" : "";
                sb.AppendLine($"- `{access}{stat} {FormatType(f.FieldType)} {f.Name}`");
            }
            sb.AppendLine();
        }

        if (td.Properties.Count > 0)
        {
            sb.AppendLine("**Properties:**");
            foreach (var p in td.Properties)
            {
                var getAcc = p.GetMethod != null ? (p.GetMethod.IsPublic ? "pub get" : "priv get") : "";
                var setAcc = p.SetMethod != null ? (p.SetMethod.IsPublic ? "pub set" : "priv set") : "";
                var stat = (p.GetMethod?.IsStatic == true || p.SetMethod?.IsStatic == true) ? "static " : "";
                sb.AppendLine($"- `{stat}{FormatType(p.PropertyType)} {p.Name} {{ {getAcc}; {setAcc}; }}`");
            }
            sb.AppendLine();
        }

        var methods = td.Methods
            .Where(m => !m.IsSpecialName && !m.Name.StartsWith("<") && (m.IsPublic || m.Name.Contains("Get") || m.Name.Contains("Try") || m.Name.Contains("Refresh") || m.Name.Contains("Set") || m.Name.Contains("Sync") || m.Name.Contains("Localize") || m.Name.Contains("Run")))
            .Take(40)
            .ToList();
        if (methods.Count > 0)
        {
            sb.AppendLine("**Methods:**");
            foreach (var m in methods)
            {
                var access = m.IsPublic ? "pub" : "priv";
                var stat = m.IsStatic ? " static" : "";
                var parms = string.Join(", ", m.Parameters.Select(p => $"{FormatType(p.ParameterType)} {p.Name}"));
                sb.AppendLine($"- `{access}{stat} {FormatType(m.ReturnType)} {m.Name}({parms})`");
            }
            sb.AppendLine();
        }
    }

    private static string FormatType(TypeReference tr)
    {
        if (tr is GenericInstanceType git)
        {
            var baseName = git.ElementType.Name;
            var tick = baseName.IndexOf('`');
            if (tick >= 0) baseName = baseName[..tick];
            return $"{baseName}<{string.Join(", ", git.GenericArguments.Select(FormatType))}>";
        }
        return tr.Name;
    }
}
