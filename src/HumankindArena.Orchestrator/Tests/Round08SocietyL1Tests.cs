using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class Round08SocietyL1Tests
{
    private const string FirstpassDllPath = @".local\HUMANKIND\Humankind_Data\Managed\Amplitude.Mercury.Firstpass.dll";

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(Round08SocietyL1Tests).Assembly.Location) ?? string.Empty
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string StripCSharpComments(string src)
    {
        var sb = new StringBuilder(src.Length);
        bool inLine = false, inBlock = false, inString = false, inVerbatim = false, inChar = false;
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            char next = i + 1 < src.Length ? src[i + 1] : '\0';
            if (inLine)
            {
                if (c == '\n') { inLine = false; sb.Append(c); }
                continue;
            }
            if (inBlock)
            {
                if (c == '*' && next == '/') { inBlock = false; i++; }
                else if (c == '\n') sb.Append(c);
                continue;
            }
            if (inVerbatim)
            {
                sb.Append(c);
                if (c == '"' && next == '"') { sb.Append(next); i++; }
                else if (c == '"') inVerbatim = false;
                continue;
            }
            if (inString)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < src.Length) { sb.Append(next); i++; }
                else if (c == '"') inString = false;
                continue;
            }
            if (inChar)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < src.Length) { sb.Append(next); i++; }
                else if (c == '\'') inChar = false;
                continue;
            }
            if (c == '/' && next == '/') { inLine = true; i++; continue; }
            if (c == '/' && next == '*') { inBlock = true; i++; continue; }
            if (c == '@' && next == '"') { inVerbatim = true; sb.Append(c); sb.Append(next); i++; continue; }
            if (c == '"') { inString = true; sb.Append(c); continue; }
            if (c == '\'') { inChar = true; sb.Append(c); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static string GetFullTypeName(MetadataReader reader, TypeDefinitionHandle handle)
    {
        TypeDefinition td = reader.GetTypeDefinition(handle);
        string name = reader.GetString(td.Name);
        TypeDefinitionHandle declaring = td.GetDeclaringType();
        if (!declaring.IsNil)
            return GetFullTypeName(reader, declaring) + "+" + name;
        string ns = reader.GetString(td.Namespace);
        return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
    }

    private static Dictionary<string, (HashSet<string> Fields, HashSet<string> Methods)> ReadPeTypeMembers(
        string dllPath,
        params string[] fullNames)
    {
        var targets = new HashSet<string>(fullNames, StringComparer.Ordinal);
        var result = new Dictionary<string, (HashSet<string>, HashSet<string>)>(StringComparer.Ordinal);
        using var stream = File.OpenRead(dllPath);
        using var pe = new PEReader(stream);
        MetadataReader reader = pe.GetMetadataReader();
        foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
        {
            string full = GetFullTypeName(reader, handle);
            if (!targets.Contains(full)) continue;

            TypeDefinition td = reader.GetTypeDefinition(handle);
            var fields = new HashSet<string>(StringComparer.Ordinal);
            foreach (FieldDefinitionHandle fh in td.GetFields())
                fields.Add(reader.GetString(reader.GetFieldDefinition(fh).Name));

            var methods = new HashSet<string>(StringComparer.Ordinal);
            foreach (MethodDefinitionHandle mh in td.GetMethods())
                methods.Add(reader.GetString(reader.GetMethodDefinition(mh).Name));

            result[full] = (fields, methods);
        }
        return result;
    }

    private static string ExtractMethodSlice(string code, string startMarker, string endMarker, Action<bool, string> Assert)
    {
        int start = code.IndexOf(startMarker, StringComparison.Ordinal);
        int end = start >= 0 ? code.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal) : -1;
        Assert(start >= 0 && end > start, $"Expected method slice `{startMarker}` .. `{endMarker}` not found.");
        return code.Substring(start, end - start);
    }

    public static void RunAll(Action<string, Action> Run, Action<bool, string> Assert)
    {
        Run("R8A-1 (R8-B1): ExtractDomain6CultureAndCivics reads synchronous L1 civic costs & native affordability without UI overwrite or heuristic balance math", () =>
        {
            string root = FindRepoRoot();
            string extCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SocietyWondersEventsExtractor.cs")));
            string l1Code = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SocietyL1Facts.cs")));

            string domain6 = ExtractMethodSlice(
                extCode,
                "private static void ExtractDomain6CultureAndCivics(",
                "private static void ExtractDomain7Religion(",
                Assert);

            Assert(domain6.Contains("SocietyL1Facts.TryReadCivicCostsAndAffordability(", StringComparison.Ordinal),
                "ExtractDomain6CultureAndCivics must call SocietyL1Facts.TryReadCivicCostsAndAffordability as primary source.");
            Assert(!domain6.Contains("uiInfo.Value.EnactCivicInfluenceCost", StringComparison.Ordinal) &&
                   !domain6.Contains("uiInfo.Value.CancelCivicInfluenceCost", StringComparison.Ordinal),
                "ExtractDomain6CultureAndCivics must never overwrite live civic influence costs with lagging uiInfo.");

            int l1CallIdx = domain6.IndexOf("SocietyL1Facts.TryReadCivicCostsAndAffordability(", StringComparison.Ordinal);
            int elseIdx = domain6.IndexOf("else", l1CallIdx, StringComparison.Ordinal);
            int uiAffordIdx = domain6.IndexOf("uiInfo.Value.CanAffordEnactCivic", StringComparison.Ordinal);
            int uiGuardIdx = domain6.IndexOf("SocietyL1Facts.IsCurrentTurnUiInfo(uiInfo, me, expectedTurn)", l1CallIdx, StringComparison.Ordinal);
            Assert(elseIdx > l1CallIdx && uiGuardIdx > elseIdx && uiAffordIdx > uiGuardIdx,
                "uiInfo.Value.CanAfford* fallback must only run inside the L1-failure else branch and be strictly guarded by IsCurrentTurnUiInfo.");

            Assert(domain6.Contains("enact = me.EnactCivicInfluenceCost;", StringComparison.Ordinal) &&
                   domain6.Contains("cancel = me.CancelCivicInfluenceCost;", StringComparison.Ordinal),
                "When L1 fails, civic costs must fall back cleanly to synchronous AI snapshot me.EnactCivicInfluenceCost / CancelCivicInfluenceCost.");

            // Zero heuristic affordability fabrication (balance >= cost) in either file.
            foreach (var (name, code) in new[] { ("SocietyWondersEventsExtractor.cs", domain6), ("SocietyL1Facts.cs", l1Code) })
            {
                Assert(!code.Contains("InfluenceStock >=", StringComparison.Ordinal) &&
                       !code.Contains("InfluenceStock>=", StringComparison.Ordinal) &&
                       !code.Contains(">= enact", StringComparison.Ordinal) &&
                       !code.Contains(">= cancel", StringComparison.Ordinal),
                    $"{name} must never fabricate civic affordability via balance >= cost heuristics.");
            }

            // Verify exact IL-verified L1 bindings and GUID + Index + agency ownership checks in SocietyL1Facts.cs.
            Assert(l1Code.Contains("SandboxAccess.TryGetSimMajorEmpire(me.EmpireIndex)", StringComparison.Ordinal) &&
                   l1Code.Contains("AccessTools.Field(SimEntityType, \"GUID\")", StringComparison.Ordinal) &&
                   l1Code.Contains("AccessTools.Field(SimEmpireType, \"Index\")", StringComparison.Ordinal) &&
                   l1Code.Contains("(ulong)simGuid != expectedGuid", StringComparison.Ordinal) &&
                   l1Code.Contains("simIndex != expectedIndex", StringComparison.Ordinal) &&
                   l1Code.Contains("AccessTools.Field(SimMajorEmpireType, \"DepartmentOfDevelopment\")", StringComparison.Ordinal) &&
                   l1Code.Contains("AccessTools.Field(SimMajorEmpireType, \"DepartmentOfCulture\")", StringComparison.Ordinal) &&
                   l1Code.Contains("AccessTools.Method(DeptDevType, \"GetEnactCivicInfluenceCost\", Type.EmptyTypes)", StringComparison.Ordinal) &&
                   l1Code.Contains("AccessTools.Method(DeptDevType, \"GetCancelCivicInfluenceCost\", Type.EmptyTypes)", StringComparison.Ordinal) &&
                   l1Code.Contains("AccessTools.Method(DeptCultureType, \"CanAffordWithInfluence\", new[] { typeof(FixedPoint) })", StringComparison.Ordinal) &&
                   l1Code.Contains("IsBoundAgency(deptDev, FiDeptDevMajor, simMajor)", StringComparison.Ordinal) &&
                   l1Code.Contains("IsBoundAgency(deptCulture, FiDeptCultureMajor, simMajor)", StringComparison.Ordinal) &&
                   l1Code.Contains("ReferenceEquals(simMajor, SandboxAccess.TryGetSimMajorEmpire(me.EmpireIndex))", StringComparison.Ordinal),
                "SocietyL1Facts.cs must bind verified L1 Simulation.MajorEmpire/DepartmentOfDevelopment/DepartmentOfCulture members with GUID, Index, ownership, and post-read atomicity checks.");
        });

        Run("R8A-2 (R8-B3): ExtractDomain7Religion reads synchronous L1 StateReligionHolySiteCount & EmpireDioceseCount with guarded uiInfo fallback only on L1 failure", () =>
        {
            string root = FindRepoRoot();
            string extCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SocietyWondersEventsExtractor.cs")));
            string l1Code = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SocietyL1Facts.cs")));

            string domain7 = ExtractMethodSlice(
                extCode,
                "private static void ExtractDomain7Religion(",
                "internal static bool PlayerNarrativeMenu(",
                Assert);

            int l1CallIdx = domain7.IndexOf("SocietyL1Facts.TryReadReligionCounts(me, out l1HolySiteCount, out l1DioceseCount);", StringComparison.Ordinal);
            int l1HolyIdx = domain7.IndexOf("if (l1HolySiteCount.HasValue)", StringComparison.Ordinal);
            int uiHolyIdx = domain7.IndexOf("uiInfo.Value.StateReligionHolySiteCount", StringComparison.Ordinal);
            int l1DioIdx = domain7.IndexOf("if (l1DioceseCount.HasValue)", StringComparison.Ordinal);
            int uiDioIdx = domain7.IndexOf("uiInfo.Value.EmpireDioceseCount", StringComparison.Ordinal);

            Assert(l1CallIdx > 0 && l1HolyIdx > l1CallIdx && uiHolyIdx > l1HolyIdx &&
                   l1DioIdx > uiHolyIdx && uiDioIdx > l1DioIdx,
                "ExtractDomain7Religion must evaluate L1 TryReadReligionCounts first and only touch uiInfo in else-if fallback branches.");
            Assert(domain7.Contains("else if (SocietyL1Facts.IsCurrentTurnUiInfo(uiInfo, me, expectedTurn) &&", StringComparison.Ordinal),
                "Religion uiInfo fallback must require current-turn, matching-GUID uiInfo.");

            Assert(l1Code.Contains("AccessTools.Field(SimMajorEmpireType, \"StateReligionHolySiteCount\")", StringComparison.Ordinal) &&
                   l1Code.Contains("AccessTools.Field(SimEmpireType, \"EmpireDioceses\")", StringComparison.Ordinal) &&
                   l1Code.Contains("is EditableProperty holySiteProp", StringComparison.Ordinal) &&
                   l1Code.Contains("FixedPoint fp = holySiteProp.Value;", StringComparison.Ordinal) &&
                   l1Code.Contains("NativeValue.Present(fp)", StringComparison.Ordinal) &&
                   l1Code.Contains("int count = (int)fp;", StringComparison.Ordinal) &&
                   l1Code.Contains("is BaseReference dioceseCollection", StringComparison.Ordinal) &&
                   l1Code.Contains("int count = dioceseCollection.Count;", StringComparison.Ordinal),
                "SocietyL1Facts.TryReadReligionCounts must mirror GameSnapshot.SynchronizeEmpireInfo IL: EditableProperty StateReligionHolySiteCount -> (int)Value and BaseReference EmpireDioceses.Count.");
        });

        Run("R8A-3: Native PE metadata contract matches verified IL members and DTOs preserve real 0/false distinct from null", () =>
        {
            if (File.Exists(FirstpassDllPath))
            {
                var types = ReadPeTypeMembers(
                    FirstpassDllPath,
                    "Amplitude.Mercury.Simulation.SimulationEntity",
                    "Amplitude.Mercury.Simulation.Empire",
                    "Amplitude.Mercury.Simulation.MajorEmpire",
                    "Amplitude.Mercury.Simulation.Agency",
                    "Amplitude.Mercury.Simulation.DepartmentOfDevelopment",
                    "Amplitude.Mercury.Simulation.DepartmentOfCulture",
                    "Amplitude.Mercury.Interop.EmpireInfo");

                Assert(types.ContainsKey("Amplitude.Mercury.Simulation.SimulationEntity") &&
                       types["Amplitude.Mercury.Simulation.SimulationEntity"].Fields.Contains("GUID"),
                    "SimulationEntity.GUID missing in Firstpass PE metadata.");
                Assert(types.ContainsKey("Amplitude.Mercury.Simulation.Empire") &&
                       types["Amplitude.Mercury.Simulation.Empire"].Fields.Contains("Index") &&
                       types["Amplitude.Mercury.Simulation.Empire"].Fields.Contains("EmpireDioceses"),
                    "Empire.Index or Empire.EmpireDioceses missing in Firstpass PE metadata.");
                Assert(types.ContainsKey("Amplitude.Mercury.Simulation.MajorEmpire") &&
                       types["Amplitude.Mercury.Simulation.MajorEmpire"].Fields.Contains("DepartmentOfDevelopment") &&
                       types["Amplitude.Mercury.Simulation.MajorEmpire"].Fields.Contains("DepartmentOfCulture") &&
                       types["Amplitude.Mercury.Simulation.MajorEmpire"].Fields.Contains("StateReligionHolySiteCount"),
                    "MajorEmpire civic/religion L1 fields missing in Firstpass PE metadata.");
                Assert(types.ContainsKey("Amplitude.Mercury.Simulation.Agency") &&
                       types["Amplitude.Mercury.Simulation.Agency"].Fields.Contains("Empire") &&
                       types["Amplitude.Mercury.Simulation.Agency"].Fields.Contains("disposed"),
                    "Agency.Empire or Agency.disposed missing in Firstpass PE metadata.");
                Assert(types.ContainsKey("Amplitude.Mercury.Simulation.DepartmentOfDevelopment") &&
                       types["Amplitude.Mercury.Simulation.DepartmentOfDevelopment"].Fields.Contains("majorEmpire") &&
                       types["Amplitude.Mercury.Simulation.DepartmentOfDevelopment"].Methods.Contains("GetEnactCivicInfluenceCost") &&
                       types["Amplitude.Mercury.Simulation.DepartmentOfDevelopment"].Methods.Contains("GetCancelCivicInfluenceCost"),
                    "DepartmentOfDevelopment civic cost methods or majorEmpire field missing in Firstpass PE metadata.");
                Assert(types.ContainsKey("Amplitude.Mercury.Simulation.DepartmentOfCulture") &&
                       types["Amplitude.Mercury.Simulation.DepartmentOfCulture"].Fields.Contains("majorEmpire") &&
                       types["Amplitude.Mercury.Simulation.DepartmentOfCulture"].Methods.Contains("CanAffordWithInfluence"),
                    "DepartmentOfCulture.CanAffordWithInfluence or majorEmpire field missing in Firstpass PE metadata.");
                Assert(types.ContainsKey("Amplitude.Mercury.Interop.EmpireInfo") &&
                       types["Amplitude.Mercury.Interop.EmpireInfo"].Fields.Contains("EnactCivicInfluenceCost") &&
                       types["Amplitude.Mercury.Interop.EmpireInfo"].Fields.Contains("CancelCivicInfluenceCost") &&
                       types["Amplitude.Mercury.Interop.EmpireInfo"].Fields.Contains("CanAffordEnactCivic") &&
                       types["Amplitude.Mercury.Interop.EmpireInfo"].Fields.Contains("CanAffordCancelCivic") &&
                       types["Amplitude.Mercury.Interop.EmpireInfo"].Fields.Contains("StateReligionHolySiteCount") &&
                       types["Amplitude.Mercury.Interop.EmpireInfo"].Fields.Contains("EmpireDioceseCount") &&
                       types["Amplitude.Mercury.Interop.EmpireInfo"].Fields.Contains("SimulationEntityGuid"),
                    "EmpireInfo expected fallback fields missing in Firstpass PE metadata.");
            }

            // Preserve real 0 / false vs null (unknown) on contracts DTOs.
            var unknownCivics = new CultureAndCivicsState();
            Assert(unknownCivics.EnactCivicInfluenceCost == null &&
                   unknownCivics.EnactCivicInfluenceCostExact == null &&
                   unknownCivics.CanAffordEnactCivic == null &&
                   unknownCivics.CanAffordCancelCivic == null,
                "Unobserved civic costs/affordability must default to null (unknown).");

            var liveZeroAndFalseCivics = new CultureAndCivicsState
            {
                EnactCivicInfluenceCost = 0f,
                EnactCivicInfluenceCostExact = 0m,
                CancelCivicInfluenceCost = 0f,
                CancelCivicInfluenceCostExact = 0m,
                CanAffordEnactCivic = false,
                CanAffordCancelCivic = false
            };
            Assert(liveZeroAndFalseCivics.EnactCivicInfluenceCostExact == 0m &&
                   liveZeroAndFalseCivics.CanAffordEnactCivic == false &&
                   liveZeroAndFalseCivics.CanAffordCancelCivic == false,
                "Real 0 civic costs and false affordability must be preserved distinct from null.");

            var unknownReligion = new ReligionCompleteState();
            Assert(unknownReligion.StateReligionHolySiteCount == null &&
                   unknownReligion.EmpireDioceseCount == null,
                "Unobserved religion counts must default to null (unknown).");

            var liveZeroReligion = new ReligionCompleteState
            {
                StateReligionHolySiteCount = 0,
                EmpireDioceseCount = 0
            };
            Assert(liveZeroReligion.StateReligionHolySiteCount == 0 &&
                   liveZeroReligion.EmpireDioceseCount == 0,
                "Real 0 holy-site and diocese counts must be preserved distinct from null.");
        });

        Run("R8A-4: Bridge extractor hygiene (<=970 lines, C# 7.3 compatible, zero LocalEmpire/EffectMapper/DefinitionInspector, zero UISnapshots in SocietyWondersEventsExtractor)", () =>
        {
            string root = FindRepoRoot();
            string[] bridgeFiles =
            {
                "src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs",
                "src/HumankindLLMBridge/Extractors/SocietyL1Facts.cs"
            };
            string[] forbiddenInExtractors =
            {
                "LocalEmpire",
                "EffectMapper",
                "DefinitionInspector",
                "DefinitionEffectCache",
                "inspect_definition",
                "AllSettlementsWindowSnapshot",
                "ReligionUISnapshot",
                "DiplomaticSnapshot",
                "SettlementCursorSnapshot",
                "ArmyCursorSnapshot",
                "DiplomaticCursorSnapshot",
                "MinorPatronageSnapshot",
                "TechnologyScreenSnapshot",
                "CivilizationEvolutionsScreenSnapshot",
                "ArtificialWondersSnapshot"
            };

            foreach (string rel in bridgeFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Expected Round 8 Track A bridge file missing: {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= 970, $"{rel} has {lines} lines (strict cap <= 970).");

                string code = StripCSharpComments(File.ReadAllText(full));
                foreach (string forbidden in forbiddenInExtractors)
                {
                    Assert(!code.Contains(forbidden, StringComparison.Ordinal),
                        $"{rel} must never reference `{forbidden}`.");
                }

                // Strict C# 7.3 compatibility for net472 Bridge files.
                Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\bnew\(\)") &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{") &&
                       !code.Contains("^1", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\busing\s+var\b") &&
                       !Regex.IsMatch(code, @"^\s*namespace\s+[A-Za-z0-9_.]+\s*;", RegexOptions.Multiline),
                    $"{rel} must stay strictly C# 7.3 compatible (block-scoped namespace, no C# 8+ syntax).");
            }

            string extCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SocietyWondersEventsExtractor.cs")));
            Assert(!extCode.Contains("UISnapshots", StringComparison.Ordinal),
                "SocietyWondersEventsExtractor.cs must have zero direct UISnapshots references.");

            string testPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "Round08SocietyL1Tests.cs");
            int testLines = File.ReadAllLines(testPath).Length;
            Assert(testLines > 0 && testLines <= 970, $"Round08SocietyL1Tests.cs has {testLines} lines (must stay <= 970).");
        });
    }
}
