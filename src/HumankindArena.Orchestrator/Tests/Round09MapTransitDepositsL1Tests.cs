using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class Round09MapTransitDepositsL1Tests
{
    private const string FirstpassDllPath = @".local\HUMANKIND\Humankind_Data\Managed\Amplitude.Mercury.Firstpass.dll";

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(Round09MapTransitDepositsL1Tests).Assembly.Location) ?? string.Empty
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

    private static string ReadCode(string root, string rel) =>
        StripCSharpComments(File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar))));

    private static Dictionary<string, (HashSet<string> Fields, HashSet<string> Methods)> ReadPeTypeMembers(
        string dllPath, params string[] fullNames)
    {
        var targets = new HashSet<string>(fullNames, StringComparer.Ordinal);
        var result = new Dictionary<string, (HashSet<string>, HashSet<string>)>(StringComparer.Ordinal);
        using var stream = File.OpenRead(dllPath);
        using var pe = new PEReader(stream);
        MetadataReader reader = pe.GetMetadataReader();
        foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
        {
            TypeDefinition td = reader.GetTypeDefinition(handle);
            string ns = reader.GetString(td.Namespace);
            string name = reader.GetString(td.Name);
            string full = string.IsNullOrEmpty(ns) ? name : ns + "." + name;
            if (!targets.Contains(full)) continue;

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

    public static void RunAll(Action<string, Action> Run, Action<bool, string> Assert)
    {
        Run("R9A-1: Map TerritoryInfo, Collectibles, Mercenaries/ArmyInfo, and ObservedDepositState read synchronous L1 Sandbox pools primary with PE metadata parity and guarded UI fallback", () =>
        {
            string root = FindRepoRoot();
            string pools = ReadCode(root, "src/HumankindLLMBridge/Extractors/WorldL1Pools.cs");
            string map = ReadCode(root, "src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs");
            string helpers = ReadCode(root, "src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs");
            string deposits = ReadCode(root, "src/HumankindLLMBridge/Extractors/ObservedDepositState.cs");

            // 1) WorldL1Pools exposes synchronous L1 pools for CollectibleInfo, ResourceDepositInfo, ArmyInfo, MercenaryInfoAllocator, TerritoryInfo, DistrictInfo.
            Assert(pools.Contains("Field(WorldSimType, \"TerritoryInfo\")", StringComparison.Ordinal) &&
                   pools.Contains("Field(WorldSimType, \"CollectibleInfo\")", StringComparison.Ordinal) &&
                   pools.Contains("Field(WorldSimType, \"ResourceDepositInfo\")", StringComparison.Ordinal) &&
                   pools.Contains("Field(WorldSimType, \"ArmyInfo\")", StringComparison.Ordinal) &&
                   pools.Contains("Field(SandboxType, \"MercenaryController\")", StringComparison.Ordinal) &&
                   pools.Contains("Field(MercenaryCtrlType, \"MercenaryInfoAllocator\")", StringComparison.Ordinal) &&
                   pools.Contains("TryGetCollectibleInfoPool(out PoolAllocator<CollectibleInfo> pool, out int capacity)", StringComparison.Ordinal) &&
                   pools.Contains("TryGetResourceDepositInfoPool(out PoolAllocator<ResourceDepositInfo> pool, out int capacity)", StringComparison.Ordinal) &&
                   pools.Contains("TryGetArmyInfoPool(out PoolAllocator<ArmyInfo> pool, out int capacity)", StringComparison.Ordinal) &&
                   pools.Contains("TryGetMercenaryInfoPool(out PoolAllocator<MercenaryInfo> pool, out int capacity)", StringComparison.Ordinal),
                "WorldL1Pools.cs must bind synchronous L1 World.CollectibleInfo, World.ResourceDepositInfo, World.ArmyInfo, and MercenaryController.MercenaryInfoAllocator pools.");

            // 2) MapAndSettlementExtractor.BuildTerritoryDto uses L1 WorldL1Pools.TryGetTerritoryInfo primary before TryGetUiTerritoryInfo fallback.
            int terrL1Idx = map.IndexOf("WorldL1Pools.TryGetTerritoryInfo(terrIdx, out var l1Terr, out bool l1TerrReady)", StringComparison.Ordinal);
            int terrUiIdx = map.IndexOf("l1TerrReady ? null : TryGetUiTerritoryInfo(UISnapshots.GameSnapshot?.PresentationData, terrIdx)", StringComparison.Ordinal);
            Assert(terrL1Idx > 0 && terrUiIdx > terrL1Idx &&
                   map.Contains("IsPositionExploredFor(adminTile, viewerIndex)", StringComparison.Ordinal) &&
                   map.Contains("IsPositionVisibleFor(adminTile, viewerIndex)", StringComparison.Ordinal) &&
                   map.Contains("bool exposeTerritoryAdminState = godView || ownTerritory || adminTileVisible;", StringComparison.Ordinal) &&
                   map.Contains("bool exposeTerritoryPatrolState = knowFacilities;", StringComparison.Ordinal),
                "MapAndSettlementExtractor.BuildTerritoryDto must use L1 TryGetTerritoryInfo primary with guarded UI fallback and preserve admin/patrol FoW gates.");

            // 3) MapAndSettlementLiveDataHelpers uses L1 primary for Collectibles (both surfaces), ArmyInfo, and MercenaryInfo while preserving FoW/seat/slot guards.
            int colStart = helpers.IndexOf("private static void ExtractVisibleCollectiblesFromUiSnapshot(", StringComparison.Ordinal);
            int mapStart = helpers.IndexOf("private static Dictionary<int, int> BuildCollectibleIndexByTile(", StringComparison.Ordinal);
            int mercStart = helpers.IndexOf("private static void ExtractViewerMercenaryFacts(", StringComparison.Ordinal);
            int mercEnd = helpers.IndexOf("private static readonly Type CultureSandbox", StringComparison.Ordinal);
            Assert(colStart > 0 && mapStart > colStart && mercStart > mapStart && mercEnd > mercStart,
                "Expected helper method boundaries in MapAndSettlementLiveDataHelpers.cs.");

            string colBody = helpers.Substring(colStart, mapStart - colStart);
            string mapBody = helpers.Substring(mapStart, mercStart - mapStart);
            string mercBody = helpers.Substring(mercStart, mercEnd - mercStart);

            int colL1 = colBody.IndexOf("WorldL1Pools.TryGetCollectibleInfoPool(out var l1Pool, out int l1Cap)", StringComparison.Ordinal);
            int colUi = colBody.IndexOf("UISnapshots.GameSnapshot?.PresentationData", StringComparison.Ordinal);
            Assert(colL1 > 0 && colUi > colL1 &&
                   colBody.Contains("if (!gameSnap.IsPositionExploredFor(col.TileIndex, viewerIndex)) continue;", StringComparison.Ordinal) &&
                   colBody.Contains("if (col.PoolAllocationIndex != i) continue;", StringComparison.Ordinal),
                "ExtractVisibleCollectiblesFromUiSnapshot must read L1 CollectibleInfo primary with FoW and PoolAllocationIndex == i guards.");

            int tileColL1 = mapBody.IndexOf("WorldL1Pools.TryGetCollectibleInfoPool(out var l1Pool, out int l1Cap)", StringComparison.Ordinal);
            int tileColUi = mapBody.IndexOf("uiData.CollectibleInfo", StringComparison.Ordinal);
            Assert(tileColL1 > 0 && tileColUi > tileColL1 &&
                   !mapBody.Contains("if (uiData == null ||", StringComparison.Ordinal) &&
                   mapBody.Contains("if (col.PoolAllocationIndex != i) continue;", StringComparison.Ordinal) &&
                   mapBody.Contains("if (!gameSnap.IsPositionExploredFor(col.TileIndex, viewerIndex)) continue;", StringComparison.Ordinal),
                "BuildCollectibleIndexByTile must read L1 CollectibleInfo even when uiData is null and enforce PoolAllocationIndex == i and FoW.");

            int mercArmyL1 = mercBody.IndexOf("WorldL1Pools.TryGetArmyInfoPool(out var l1ArmyPool, out int l1ArmyCap)", StringComparison.Ordinal);
            int mercPoolL1 = mercBody.IndexOf("WorldL1Pools.TryGetMercenaryInfoPool(out var l1MercPool, out int l1MercCap)", StringComparison.Ordinal);
            int mercUi = mercBody.IndexOf("UISnapshots.GameSnapshot?.PresentationData", StringComparison.Ordinal);
            Assert(mercArmyL1 > 0 && mercPoolL1 > mercArmyL1 && mercUi > mercPoolL1 &&
                   mercBody.Contains("armyInfo.PoolAllocationIndex != i", StringComparison.Ordinal) &&
                   mercBody.Contains("merc.PoolAllocationIndex != i", StringComparison.Ordinal) &&
                   mercBody.Contains("OriginalLenderEmpireIndex == viewerIndex", StringComparison.Ordinal) &&
                   mercBody.Contains("MercenaryScope.Party(dto,viewerIndex)", StringComparison.Ordinal),
                "ExtractViewerMercenaryFacts must read L1 ArmyInfo and MercenaryInfoAllocator primary and enforce viewer-party seat isolation.");

            // 4) ObservedDepositState reads L1 World.DistrictInfoMap/DistrictInfo and World.ResourceDepositInfo primary with frame and slot guards.
            int extStart = deposits.IndexOf("internal static bool? ReadVisibleExtractor(", StringComparison.Ordinal);
            int depStart = deposits.IndexOf("private static void ReadObservedDepositState(", StringComparison.Ordinal);
            Assert(extStart > 0 && depStart > extStart, "Expected ReadVisibleExtractor and ReadObservedDepositState in ObservedDepositState.cs.");
            string extBody = deposits.Substring(extStart, depStart - extStart);
            string depBody = deposits.Substring(depStart);

            int extL1 = extBody.IndexOf("WorldL1Pools.TryGetDistrictInfoMapAndPool(out var l1Map, out var l1Pool, out int l1Cap)", StringComparison.Ordinal);
            int extUi = extBody.IndexOf("UISnapshots.GameSnapshot?.PresentationData", StringComparison.Ordinal);
            Assert(extL1 > 0 && extUi > extL1 &&
                   extBody.Contains("l1Pool.Frame", StringComparison.Ordinal) &&
                   extBody.Contains("l1Mapped == -1", StringComparison.Ordinal) &&
                   extBody.Contains("l1Row.PoolAllocationIndex != l1Mapped", StringComparison.Ordinal),
                "ReadVisibleExtractor must read L1 DistrictInfoMap + DistrictInfo primary with frame-tear and slot checks.");

            int depL1 = depBody.IndexOf("WorldL1Pools.TryGetResourceDepositInfoPool(out var l1Pool, out int l1Cap)", StringComparison.Ordinal);
            int depUi = depBody.IndexOf("UISnapshots.WorldSnapshot?.PresentationData", StringComparison.Ordinal);
            Assert(depL1 > 0 && depUi > depL1 &&
                   depBody.Contains("l1Pool.Frame", StringComparison.Ordinal) &&
                   depBody.Contains("l1Pool[slot].PoolAllocationIndex == slot", StringComparison.Ordinal) &&
                   depBody.Contains("entries[slot].PoolAllocationIndex == slot", StringComparison.Ordinal),
                "ReadObservedDepositState must read L1 ResourceDepositInfo primary with frame-tear and PoolAllocationIndex == slot checks.");

            // 5) PE metadata verification against Amplitude.Mercury.Firstpass.dll when installed.
            if (File.Exists(FirstpassDllPath))
            {
                var meta = ReadPeTypeMembers(
                    FirstpassDllPath,
                    "Amplitude.Mercury.Sandbox.Sandbox",
                    "Amplitude.Mercury.Simulation.World",
                    "Amplitude.Mercury.Simulation.MercenaryController",
                    "Amplitude.Mercury.Simulation.ScenarioController",
                    "Amplitude.Mercury.Simulation.MajorEmpire",
                    "Amplitude.Mercury.Simulation.DepartmentOfDevelopment",
                    "Amplitude.Mercury.Simulation.DepartmentOfScience");

                Assert(meta.TryGetValue("Amplitude.Mercury.Sandbox.Sandbox", out var sb) &&
                       sb.Fields.Contains("World") &&
                       sb.Fields.Contains("MercenaryController") &&
                       sb.Fields.Contains("ScenarioController"),
                    "Sandbox.World / MercenaryController / ScenarioController missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(meta.TryGetValue("Amplitude.Mercury.Simulation.World", out var world) &&
                       world.Fields.Contains("TerritoryInfo") &&
                       world.Fields.Contains("CollectibleInfo") &&
                       world.Fields.Contains("ResourceDepositInfo") &&
                       world.Fields.Contains("ArmyInfo") &&
                       world.Fields.Contains("DistrictInfoMap") &&
                       world.Fields.Contains("DistrictInfo"),
                    "World L1 pool fields missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(meta.TryGetValue("Amplitude.Mercury.Simulation.MercenaryController", out var mc) &&
                       mc.Fields.Contains("MercenaryInfoAllocator"),
                    "MercenaryController.MercenaryInfoAllocator missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(meta.TryGetValue("Amplitude.Mercury.Simulation.ScenarioController", out var sc) &&
                       sc.Fields.Contains("ScenarioDefinition"),
                    "ScenarioController.ScenarioDefinition missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(meta.TryGetValue("Amplitude.Mercury.Simulation.MajorEmpire", out var me) &&
                       me.Fields.Contains("NumberOfCulturallyControlledTerritory") &&
                       me.Fields.Contains("EmpireStabilityDefinition") &&
                       me.Fields.Contains("MiscFlags") &&
                       me.Fields.Contains("DepartmentOfDevelopment") &&
                       me.Fields.Contains("DepartmentOfScience"),
                    "MajorEmpire society/science L1 fields missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(meta.TryGetValue("Amplitude.Mercury.Simulation.DepartmentOfDevelopment", out var dd) &&
                       dd.Fields.Contains("areIdeologicalAxesUnlocked") &&
                       dd.Fields.Contains("majorEmpire"),
                    "DepartmentOfDevelopment.areIdeologicalAxesUnlocked / majorEmpire missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(meta.TryGetValue("Amplitude.Mercury.Simulation.DepartmentOfScience", out var ds) &&
                       ds.Methods.Contains("ComputeTechnologiesCountByTechnologyState") &&
                       ds.Fields.Contains("majorEmpire"),
                    "DepartmentOfScience.ComputeTechnologiesCountByTechnologyState / majorEmpire missing in Amplitude.Mercury.Firstpass.dll.");
            }
        });

        Run("R9A-2: SocietyBannerFacts & ScienceCensusFacts read synchronous L1 Simulation entities primary while keeping strict seat-isolation, unlock, and triple-bind invariants", () =>
        {
            string root = FindRepoRoot();
            string society = ReadCode(root, "src/HumankindLLMBridge/Extractors/SocietyBannerFacts.cs");
            string science = ReadCode(root, "src/HumankindLLMBridge/Extractors/ScienceCensusFacts.cs");

            // SocietyBannerFacts: L1 ScenarioController.ScenarioDefinition + MajorEmpire primary before PresentationData fallback.
            int scenL1 = society.IndexOf("ScenarioCtrl", StringComparison.Ordinal);
            int scenUi = society.IndexOf("ScenarioUtils", StringComparison.Ordinal);
            int socL1 = society.IndexOf("TryReadL1CulturalInfluenceCount(meta,game,out int? l1Count,out bool l1Ready)", StringComparison.Ordinal);
            int socUi = society.IndexOf("Snapshots.GameSnapshot?.PresentationData", StringComparison.Ordinal);
            Assert(scenL1 > 0 && scenUi > scenL1 && socL1 > 0 && socUi > socL1 &&
                   society.Contains("if (l1Ready) return l1Count;", StringComparison.Ordinal) &&
                   society.Contains("NumberOfCulturallyControlledTerritory", StringComparison.Ordinal) &&
                   society.Contains("EmpireStabilityDefinition", StringComparison.Ordinal) &&
                   society.Contains("areIdeologicalAxesUnlocked", StringComparison.Ordinal) &&
                   society.Contains("ReferenceEquals(SocietyL1Access.DeptDevMajor.GetValue(deptDev),simMajor)", StringComparison.Ordinal),
                "SocietyBannerFacts.cs must read synchronous L1 ScenarioController and MajorEmpire fields primary with full seat/agency binding and PresentationData fallback only when !l1Ready.");

            // ScienceCensusFacts: L1 DepartmentOfScience.ComputeTechnologiesCountByTechnologyState primary before PresentationData fallback.
            int sciL1 = science.IndexOf("TryReadL1TechnologyCounts(m,out int l1Available,out int l1Researched,out bool l1Ready)", StringComparison.Ordinal);
            int sciUi = science.IndexOf("Snapshots.GameSnapshot?.PresentationData", StringComparison.Ordinal);
            Assert(sciL1 > 0 && sciUi > sciL1 &&
                   science.Contains("if(l1Ready)", StringComparison.Ordinal) &&
                   science.Contains("ComputeTechnologiesCountByTechnologyState", StringComparison.Ordinal) &&
                   science.Contains("TechnologyStates.Available", StringComparison.Ordinal) &&
                   science.Contains("TechnologyStates.Completed", StringComparison.Ordinal) &&
                   science.Contains("t.AllTechnologies.Count(n=>n.State==\"Completed\")!=l1Researched", StringComparison.Ordinal) &&
                   science.Contains("t.AllTechnologies.Count(n=>n.State==\"Available\")!=l1Available", StringComparison.Ordinal) &&
                   science.Contains("ui.ResearchedTechnologiesCount!=t.CompletedCount", StringComparison.Ordinal) &&
                   science.Contains("t.AllTechnologies.Count(n=>n.State==\"Completed\")!=ui.ResearchedTechnologiesCount", StringComparison.Ordinal),
                "ScienceCensusFacts.cs must compute live counts via L1 ComputeTechnologiesCountByTechnologyState primary with strict triple-binding and guarded EmpireInfo fallback.");
        });

        Run("R9A-3: UnwrittenNativeMember fields TurnNumberAtFirstActivation and StealTerritoryCost are sealed in extractors, contracts, and PlayerDataAudit exposure_limits.py", () =>
        {
            string root = FindRepoRoot();
            string transitExt = ReadCode(root, "src/HumankindLLMBridge/Extractors/LateSocietyEconomyExtractor.cs");
            string mapExt = ReadCode(root, "src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs");
            string limitsCs = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "ExposureLimitsPort.Rules.cs"));

            Assert(!transitExt.Contains("TurnNumberAtFirstActivation", StringComparison.Ordinal),
                "LateSocietyEconomyExtractor.cs must not read or assign unwritten native member TurnNumberAtFirstActivation.");
            Assert(!mapExt.Contains("StealTerritoryCost", StringComparison.Ordinal),
                "MapAndSettlementExtractor.cs must not assign unwritten native member StealTerritoryCost.");

            Assert(new TransitLineDto().TurnNumberAtFirstActivation == null &&
                   new TerritoryCompleteState().StealTerritoryCost == null,
                "DTO defaults for unwritten native members must remain null.");

            Assert(limitsCs.Contains("new ExposureRule(\"UnwrittenNativeMember\", \"TerritoryCompleteState\", \"StealTerritoryCost\"", StringComparison.Ordinal) &&
                   limitsCs.Contains("new ExposureRule(\"UnwrittenNativeMember\", \"TransitLineDto\", \"TurnNumberAtFirstActivation\"", StringComparison.Ordinal),
                "tools/PlayerDataAudit/ExposureLimitsPort.Rules.cs must seal TerritoryCompleteState.StealTerritoryCost and TransitLineDto.TurnNumberAtFirstActivation as UnwrittenNativeMember.");
        });

        Run("R9A-4: Owned Round 9 Track A files satisfy strict line caps (<=970), C# 7.3 / net472 hygiene, and zero LocalEmpire/EffectMapper/DefinitionInspector", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int MaxLines, bool RequireCSharp73, bool CheckForbidden)[] owned =
            {
                ("src/HumankindLLMBridge/Extractors/WorldL1Pools.cs", 300, true, true),
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs", 960, true, true),
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs", 970, true, true),
                ("src/HumankindLLMBridge/Extractors/ObservedDepositState.cs", 970, true, true),
                ("src/HumankindLLMBridge/Extractors/LateSocietyEconomyExtractor.cs", 800, true, true),
                ("src/HumankindLLMBridge/Extractors/SocietyBannerFacts.cs", 970, true, true),
                ("src/HumankindLLMBridge/Extractors/ScienceCensusFacts.cs", 970, true, true),
                ("src/HumankindArena.Orchestrator/Tests/Round09MapTransitDepositsL1Tests.cs", 970, false, false)
            };

            string[] forbiddenTokens =
            {
                "LocalEmpire",
                "EffectMapper",
                "DefinitionInspector",
                "DefinitionEffectCache",
                "inspect_definition"
            };

            foreach (var (rel, maxLines, requireCSharp73, checkForbidden) in owned)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Owned Round 9 Track A file missing: {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= maxLines && lines <= 970,
                    $"{rel} has {lines} lines (cap <= {maxLines} and <= 970).");

                string code = StripCSharpComments(File.ReadAllText(full));
                if (requireCSharp73)
                {
                    Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                           !Regex.IsMatch(code, @"\bnew\(\)") &&
                           !Regex.IsMatch(code, @"\bswitch\s*\{") &&
                           !code.Contains("^1", StringComparison.Ordinal) &&
                           !Regex.IsMatch(code, @"^\s*namespace\s+[A-Za-z0-9_.]+\s*;", RegexOptions.Multiline),
                        $"{rel} must stay C# 7.3 / net472 compatible.");
                }

                if (checkForbidden)
                {
                    foreach (string forbidden in forbiddenTokens)
                        Assert(!code.Contains(forbidden, StringComparison.Ordinal),
                            $"{rel} must never reference `{forbidden}`.");
                }
            }
        });
    }
}
