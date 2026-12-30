using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static class DiplomacyAndMinorL1Tests
{
    private const string FirstpassDllPath = @".local\HUMANKIND\Humankind_Data\Managed\Amplitude.Mercury.Firstpass.dll";

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(DiplomacyAndMinorL1Tests).Assembly.Location) ?? string.Empty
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

    private static string StripCSharpComments(string source)
    {
        string noBlock = Regex.Replace(source, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        return Regex.Replace(noBlock, @"//[^\r\n]*", string.Empty);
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

    private static Dictionary<string, (HashSet<string> Fields, HashSet<string> Props, HashSet<string> Methods)> ReadPeTypeMembers(
        string dllPath,
        params string[] fullNames)
    {
        var targets = new HashSet<string>(fullNames, StringComparer.Ordinal);
        var result = new Dictionary<string, (HashSet<string>, HashSet<string>, HashSet<string>)>(StringComparer.Ordinal);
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

            var props = new HashSet<string>(StringComparer.Ordinal);
            foreach (PropertyDefinitionHandle ph in td.GetProperties())
                props.Add(reader.GetString(reader.GetPropertyDefinition(ph).Name));

            var methods = new HashSet<string>(StringComparer.Ordinal);
            foreach (MethodDefinitionHandle mh in td.GetMethods())
                methods.Add(reader.GetString(reader.GetMethodDefinition(mh).Name));

            result[full] = (fields, props, methods);
        }
        return result;
    }

    internal static void Run(Action<string, Action> run)
    {
        run("R7B-1: Amplitude.Mercury.Firstpass.dll PE metadata verifies MinorEmpire, World Territory/Settlement pools, TerritoryInfo.GUID, and SettlementInfo targets", () =>
        {
            if (!File.Exists(FirstpassDllPath)) return;

            var pe = ReadPeTypeMembers(
                FirstpassDllPath,
                "Amplitude.Mercury.Sandbox.Sandbox",
                "Amplitude.Mercury.Simulation.MinorEmpire",
                "Amplitude.Mercury.Simulation.MinorFactionStatuses",
                "Amplitude.Mercury.Simulation.World",
                "Amplitude.Mercury.Interop.ArrayWithFrame`1",
                "Amplitude.Mercury.PoolAllocator`1",
                "Amplitude.Mercury.Interop.TerritoryInfo",
                "Amplitude.Mercury.Interop.SettlementInfo",
                "Amplitude.Mercury.Interop.EmpireInfo",
                "Amplitude.Mercury.Interop.GameSnapshot+Data",
                "Amplitude.Mercury.Interop.AI.AIEntity",
                "Amplitude.Mercury.Interop.AI.Entities.Territory");

            Assert(pe.TryGetValue("Amplitude.Mercury.Sandbox.Sandbox", out var sandbox) &&
                   sandbox.Fields.Contains("World") &&
                   sandbox.Fields.Contains("MinorEmpires"),
                "Sandbox.World or Sandbox.MinorEmpires missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Simulation.MinorEmpire", out var minor) &&
                   minor.Fields.Contains("IsPeaceful") &&
                   minor.Fields.Contains("RemainingLifeTime") &&
                   minor.Fields.Contains("MinorFactionStatus"),
                "MinorEmpire.IsPeaceful / RemainingLifeTime / MinorFactionStatus missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Simulation.MinorFactionStatuses", out var minorStatus) &&
                   minorStatus.Fields.Contains("Inactive") &&
                   minorStatus.Fields.Contains("Young") &&
                   minorStatus.Fields.Contains("Zenith") &&
                   minorStatus.Fields.Contains("InDecline") &&
                   minorStatus.Fields.Contains("Dying"),
                "MinorFactionStatuses enum values missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Simulation.World", out var world) &&
                   world.Fields.Contains("TerritoryInfo") &&
                   world.Fields.Contains("SettlementInfo"),
                "World.TerritoryInfo or World.SettlementInfo missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Interop.ArrayWithFrame`1", out var arrFrame) &&
                   arrFrame.Fields.Contains("Data") &&
                   arrFrame.Fields.Contains("Frame") &&
                   arrFrame.Methods.Contains("get_Length") &&
                   arrFrame.Methods.Contains("get_Item"),
                "ArrayWithFrame<T> Data/Frame/Length/Item members missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.PoolAllocator`1", out var pool) &&
                   pool.Methods.Contains("get_Capacity") &&
                   pool.Methods.Contains("get_Frame") &&
                   pool.Methods.Contains("get_Item"),
                "PoolAllocator<T> Capacity/Frame/Item members missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Interop.TerritoryInfo", out var terrInfo) &&
                   terrInfo.Fields.Contains("GUID") &&
                   terrInfo.Fields.Contains("TerritoryIndex") &&
                   terrInfo.Fields.Contains("Claimed") &&
                   terrInfo.Fields.Contains("IsOwnedByCity") &&
                   terrInfo.Fields.Contains("SettlementIndex") &&
                   terrInfo.Fields.Contains("SettlementGUID") &&
                   terrInfo.Fields.Contains("AdministrativeDistrictTileIndex") &&
                   terrInfo.Fields.Contains("EmpireIndex"),
                "TerritoryInfo fields (GUID/TerritoryIndex/Claimed/IsOwnedByCity/SettlementIndex/SettlementGUID/AdministrativeDistrictTileIndex/EmpireIndex) missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Interop.SettlementInfo", out var settInfo) &&
                   settInfo.Fields.Contains("PoolAllocationIndex") &&
                   settInfo.Fields.Contains("SimulationEntityGUID") &&
                   settInfo.Fields.Contains("SettlementStatus") &&
                   settInfo.Fields.Contains("OriginalEmpireIndex") &&
                   settInfo.Fields.Contains("EmpireIndex") &&
                   settInfo.Fields.Contains("TileIndex") &&
                   (settInfo.Props.Contains("IsCaptured") || settInfo.Methods.Contains("get_IsCaptured")),
                "SettlementInfo fields/properties (PoolAllocationIndex/SimulationEntityGUID/SettlementStatus/IsCaptured/OriginalEmpireIndex/EmpireIndex/TileIndex) missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Interop.EmpireInfo", out var empInfo) &&
                   empInfo.Fields.Contains("IsPeaceful") &&
                   empInfo.Fields.Contains("RemainingLifeTimeInTurns") &&
                   empInfo.Fields.Contains("MinorFactionStatus"),
                "EmpireInfo fallback fields missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Interop.GameSnapshot+Data", out var snapData) &&
                   snapData.Methods.Contains("GetTerritoryIndexFor") &&
                   snapData.Fields.Contains("TerritoryInfo") &&
                   snapData.Fields.Contains("SettlementInfo"),
                "GameSnapshot.Data GetTerritoryIndexFor/TerritoryInfo/SettlementInfo missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Interop.AI.AIEntity", out var aiEntity) &&
                   aiEntity.Fields.Contains("SimulationEntityGUID") &&
                   pe.TryGetValue("Amplitude.Mercury.Interop.AI.Entities.Territory", out var aiTerr) &&
                   aiTerr.Fields.Contains("TerritoryIndex") &&
                   aiTerr.Fields.Contains("Info"),
                "AI Territory SimulationEntityGUID / TerritoryIndex / Info missing in Firstpass.dll.");
        });

        run("R7B-2: ResolveDemandGainTerritoryIndex, BilateralOrders, and FillKnownPartnerTerritoryTerms use synchronous L1 World pools without requiring PresentationData", () =>
        {
            string root = FindRepoRoot();
            string ReadCode(string rel) => StripCSharpComments(File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar))));

            string dipCode = ReadCode("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs");
            string bilateralCode = ReadCode("src/HumankindLLMBridge/Orders/BilateralOrders.cs");
            string costFactsCode = ReadCode("src/HumankindLLMBridge/Extractors/DiplomacyActionCostFacts.cs");

            // 1) ResolveDemandGainTerritoryIndex: L1 WorldL1Pools primary -> AISnapshots.World.Territories secondary -> uiGameData fallback ONLY if unavailable.
            int fnIdx = dipCode.IndexOf("internal static int? ResolveDemandGainTerritoryIndex(", StringComparison.Ordinal);
            int nextFnIdx = dipCode.IndexOf("internal static bool AppendMajorDemandsForViewer(", StringComparison.Ordinal);
            Assert(fnIdx > 0 && nextFnIdx > fnIdx, "ResolveDemandGainTerritoryIndex method bounds not found.");
            string resolveBody = dipCode.Substring(fnIdx, nextFnIdx - fnIdx);

            Assert(!resolveBody.Contains("if (uiGameData == null || gainGuid == 0UL)", StringComparison.Ordinal),
                "ResolveDemandGainTerritoryIndex must NOT short-circuit when uiGameData == null.");

            int l1Idx = resolveBody.IndexOf("WorldL1Pools.TryGetTerritoryInfo(", StringComparison.Ordinal);
            int l1GuidIdx = resolveBody.IndexOf("l1Row.GUID == gainGuid", StringComparison.Ordinal);
            int aiIdx = resolveBody.IndexOf("AISnapshots.World?.Territories", StringComparison.Ordinal);
            int aiGuidIdx = resolveBody.IndexOf("t.SimulationEntityGUID == gainGuid", StringComparison.Ordinal);
            int uiNullIdx = resolveBody.IndexOf("if (uiGameData == null) return null;", StringComparison.Ordinal);
            int uiGetIdx = resolveBody.IndexOf("uiGameData.GetTerritoryIndexFor(gainGuid)", StringComparison.Ordinal);
            Assert(l1Idx > 0 && l1GuidIdx > l1Idx && aiIdx > l1GuidIdx && aiGuidIdx > aiIdx &&
                   uiNullIdx > aiGuidIdx && uiGetIdx > uiNullIdx &&
                   resolveBody.Contains("if (anyL1Read) return null;", StringComparison.Ordinal) &&
                   resolveBody.Contains("SocietyVisibility.Explored(view,", StringComparison.Ordinal),
                "ResolveDemandGainTerritoryIndex must query synchronous L1 World.TerritoryInfo first, AI territories second, and uiGameData fallback last, while preserving SocietyVisibility.Explored.");

            Assert(dipCode.Contains("internal static bool HasSynchronousTerritoryLookup()", StringComparison.Ordinal),
                "CompleteHumanStateExtractor must expose HasSynchronousTerritoryLookup() for BilateralOrders.");

            // 2) BilateralOrders.cs: DemandBinding.Review works without requiring PresentationData when L1/AI territories are live.
            Assert(bilateralCode.Contains("CompleteHumanStateExtractor.HasSynchronousTerritoryLookup()", StringComparison.Ordinal) &&
                   bilateralCode.Contains("? null", StringComparison.Ordinal) &&
                   bilateralCode.Contains("DemandBinding.Review(demandViewer.Meta,rows,peer,action)==quote", StringComparison.Ordinal),
                "BilateralOrders.cs must bypass PresentationData when synchronous L1 territory lookup is available and still validate DemandBinding.Review.");

            // Behavioral proof: resolving territory index from L1 (vs -1 when PresentationData is null) unlocks AcceptDemands and stabilizes RefuseDemands/WithdrawDemands quotes.
            var meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 0,
                Turn = 42,
                BridgeVersion = "0.6.20",
                NumberOfMajorEmpires = 2,
                KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = 1, IsAlive = true } }
            };
            var resolvedDemand = new DemandDto
            {
                InitiatorEmpireIndex = 1,
                TargetEmpireIndex = 0,
                GrievanceType = "OppressingPeople",
                Status = "Valid",
                TargetGainType = "Territory",
                TargetTerritoryIndex = 14,
                TargetGainParamName = "Ashur",
                TurnCreated = 40,
                GrievanceCount = 1
            };
            var unresolvedDemand = new DemandDto
            {
                InitiatorEmpireIndex = 1,
                TargetEmpireIndex = 0,
                GrievanceType = "OppressingPeople",
                Status = "Valid",
                TargetGainType = "Territory",
                TargetTerritoryIndex = -1,
                TargetGainParamName = string.Empty,
                TurnCreated = 40,
                GrievanceCount = 1
            };
            Assert(DemandIdentity.Bind(meta, resolvedDemand, 0, "r7b2-scope") &&
                   DemandIdentity.Bind(meta, unresolvedDemand, 0, "r7b2-scope"),
                "Test territory demands must bind cleanly.");

            string acceptResolved = DemandBinding.Review(meta, new[] { resolvedDemand }, 1, "AcceptDemands");
            string acceptUnresolved = DemandBinding.Review(meta, new[] { unresolvedDemand }, 1, "AcceptDemands");
            string refuseResolved = DemandBinding.Review(meta, new[] { resolvedDemand }, 1, "RefuseDemands");
            string refuseUnresolved = DemandBinding.Review(meta, new[] { unresolvedDemand }, 1, "RefuseDemands");
            Assert(acceptResolved.Length == 64 && acceptUnresolved == string.Empty &&
                   refuseResolved.Length == 64 && refuseUnresolved.Length == 64 && refuseResolved != refuseUnresolved,
                "Resolved L1 territory index must produce a valid 64-char AcceptDemands seal and distinct RefuseDemands seal vs unresolved -1.");

            // 3) DiplomacyActionCostFacts.FillKnownPartnerTerritoryTerms: synchronous L1 World.TerritoryInfo + World.SettlementInfo primary.
            int fillIdx = costFactsCode.IndexOf("internal static void FillKnownPartnerTerritoryTerms(", StringComparison.Ordinal);
            int nameIdx = costFactsCode.IndexOf("private static string TryResolveVisibleSettlementName(", StringComparison.Ordinal);
            Assert(fillIdx > 0 && nameIdx > fillIdx, "FillKnownPartnerTerritoryTerms bounds not found.");
            string fillBody = costFactsCode.Substring(fillIdx, nameIdx - fillIdx);

            Assert(fillBody.Contains("WorldL1Pools.TryGetSettlementInfoPool(out var l1SettPool, out int l1SettCap)", StringComparison.Ordinal) &&
                   fillBody.Contains("WorldL1Pools.TryGetTerritoryInfo(0, out _, out _)", StringComparison.Ordinal) &&
                   fillBody.Contains("WorldL1Pools.TryGetTerritoryInfo(t.TerritoryIndex, out ti, out _)", StringComparison.Ordinal) &&
                   fillBody.Contains("bool hasUiPools = !hasL1TerrPool && uiGameData != null", StringComparison.Ordinal) &&
                   fillBody.Contains("uiGameData.TerritoryInfo.Frame >= 0", StringComparison.Ordinal) &&
                   fillBody.Contains("uiGameData.SettlementInfo.Frame >= 0", StringComparison.Ordinal) &&
                   fillBody.Contains("hasL1TerrPool ? l1SettPool[ti.SettlementIndex] : uiGameData.SettlementInfo[ti.SettlementIndex]", StringComparison.Ordinal) &&
                   fillBody.Contains("ti.TerritoryIndex != t.TerritoryIndex", StringComparison.Ordinal) &&
                   fillBody.Contains("si.PoolAllocationIndex != ti.SettlementIndex", StringComparison.Ordinal) &&
                   fillBody.Contains("si.SimulationEntityGUID != ti.SettlementGUID", StringComparison.Ordinal) &&
                   fillBody.Contains("si.SettlementStatus != SettlementStatuses.City", StringComparison.Ordinal) &&
                   fillBody.Contains("!si.IsCaptured", StringComparison.Ordinal) &&
                   fillBody.Contains("si.OriginalEmpireIndex != peer", StringComparison.Ordinal),
                "FillKnownPartnerTerritoryTerms must read synchronous L1 World.TerritoryInfo and World.SettlementInfo via WorldL1Pools primary with strict identity/frame validation and PresentationData fallback only when L1 pools are unavailable.");
        });

        run("R7B-3: DiplomacyAndMinorExtractor reads L1 simMinor IsPeaceful and RemainingLifeTime primary (preserving -1/null when Inactive) with uiMinor fallback", () =>
        {
            string root = FindRepoRoot();
            string dipCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyAndMinorExtractor.cs")));

            Assert(dipCode.Contains("MinorLifecycleL1.TryRead(minor.EmpireIndex, me.EmpireIndex, out bool simPeaceful, out FixedPoint simLifeTurns)", StringComparison.Ordinal) &&
                   dipCode.Contains("var uiMinor = hasL1Minor ? (EmpireInfo?)null : TryGetEmpireInfo(uiGameData, minor.EmpireIndex);", StringComparison.Ordinal) &&
                   dipCode.Contains("IsPeaceful = hasL1Minor ? (bool?)simPeaceful : uiMinor?.IsPeaceful", StringComparison.Ordinal) &&
                   dipCode.Contains("RemainingLifeTurns = lifeTurns.HasValue ? NativeValue.Price(lifeTurns.Value) : null", StringComparison.Ordinal) &&
                   dipCode.Contains("RemainingLifeTurnsExact = lifeTurns.HasValue ? NativeValue.ExactPrice(lifeTurns.Value) : null", StringComparison.Ordinal),
                "DiplomacyAndMinorExtractor must read minor IsPeaceful and RemainingLifeTurns from live L1 simMinor primary and fall back to uiMinor only when L1 is unavailable.");

            Assert(dipCode.Contains("DiplomacyL1Access.SimMinorEmpireType", StringComparison.Ordinal) &&
                   dipCode.Contains("HarmonyLib.AccessTools.Field(MinorType, \"IsPeaceful\")", StringComparison.Ordinal) &&
                   dipCode.Contains("HarmonyLib.AccessTools.Field(MinorType, \"RemainingLifeTime\")", StringComparison.Ordinal) &&
                   dipCode.Contains("HarmonyLib.AccessTools.Field(MinorType, \"MinorFactionStatus\")", StringComparison.Ordinal) &&
                   dipCode.Contains("DiplomacyL1Access.TryGetSimMinorAndViewerRelation(minorEmpireIndex, viewerEmpireIndex, out var simMinor, out _)", StringComparison.Ordinal) &&
                   dipCode.Contains("status != MinorFactionStatuses.Inactive ? remaining : (FixedPoint)(-1)", StringComparison.Ordinal),
                "MinorLifecycleL1 must mirror GameSnapshot.SynchronizeEmpireInfo (IL_1448..150b): RemainingLifeTime when MinorFactionStatus != Inactive (0), else -1 (mapped to null via NativeValue.Price/ExactPrice).");
        });

        run("R7B-4: Owned Bridge/Order files enforce <=970 line caps, C# 7.3 / net472 hygiene, zero LocalEmpire, and zero EffectMapper/DefinitionInspector in Extractors", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int MaxLines, bool IsExtractor)[] ownedFiles =
            {
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs", 970, true),
                ("src/HumankindLLMBridge/Extractors/DiplomacyActionCostFacts.cs", 970, true),
                ("src/HumankindLLMBridge/Orders/BilateralOrders.cs", 970, false),
                ("src/HumankindArena.Orchestrator/Tests/DiplomacyAndMinorL1Tests.cs", 970, false)
            };

            foreach (var (rel, maxLines, isExtractor) in ownedFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Owned file missing: {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= maxLines,
                    $"{rel} has {lines} lines (cap <= {maxLines}).");

                if (rel.StartsWith("src/HumankindArena.Orchestrator/", StringComparison.Ordinal))
                    continue;

                string code = StripCSharpComments(File.ReadAllText(full));
                Assert(!code.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                    $"{rel} must never reference LocalEmpire.");

                if (isExtractor)
                {
                    foreach (string forbidden in new[]
                    {
                        "EffectMapper",
                        "DefinitionInspector",
                        "DefinitionEffectCache",
                        "inspect_definition"
                    })
                    {
                        Assert(!code.Contains(forbidden, StringComparison.Ordinal),
                            $"{rel} must never reference `{forbidden}`.");
                    }
                }

                Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\bnew\(\)") &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{") &&
                       !code.Contains("^1", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\busing\s+var\b") &&
                       !Regex.IsMatch(code, @"^\s*namespace\s+[A-Za-z0-9_.]+\s*;", RegexOptions.Multiline) &&
                       !Regex.IsMatch(code, @"\.Contains\([^,\r\n]+,\s*StringComparison\."),
                    $"{rel} must remain strictly C# 7.3 / net472 compatible.");
            }
        });
    }
}
