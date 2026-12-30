using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal static class SettlementAndExpansionL1Tests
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
            Path.GetDirectoryName(typeof(SettlementAndExpansionL1Tests).Assembly.Location) ?? string.Empty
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

    private static EmpireCompleteHumanView BuildAttachView(
        ulong cityGuid,
        string cityName,
        List<int> attachedTerritories,
        float influenceStock,
        ulong? campGuid = null,
        int campTerrIdx = 29)
    {
        var settlements = new List<SettlementCompleteState>
        {
            new()
            {
                SettlementGuid = cityGuid,
                Name = cityName,
                Status = "City",
                MainTerritoryIndex = attachedTerritories[0],
                AttachedTerritoryIndices = new List<int>(attachedTerritories),
                StabilityCurrent = 75f,
                StabilityTarget = 75f
            }
        };
        if (campGuid.HasValue)
        {
            settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = campGuid.Value,
                Name = "Sheliak",
                Status = "Camp",
                MainTerritoryIndex = campTerrIdx,
                AttachedTerritoryIndices = new List<int> { campTerrIdx }
            });
        }
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                Turn = 24,
                SandboxFrame = 100,
                EmpireIndex = 0,
                IsAlive = true
            },
            Economy = new EconomyAndResourcesState
            {
                InfluenceStock = influenceStock,
                InfluenceStockExact = (decimal)influenceStock
            },
            Settlements = settlements
        };
    }

    internal static void Run(Action<string, Action> run)
    {
        run("R6B-1: Amplitude.Mercury.Firstpass.dll PE metadata verifies all L1 pool, district map, crisis allocator, and settlement/region adjacency reflection targets", () =>
        {
            if (!File.Exists(FirstpassDllPath)) return;

            var pe = ReadPeTypeMembers(
                FirstpassDllPath,
                "Amplitude.Mercury.Sandbox.Sandbox",
                "Amplitude.Mercury.Simulation.World",
                "Amplitude.Mercury.Simulation.MinorFactionManager",
                "Amplitude.Mercury.Simulation.SimulationEntity",
                "Amplitude.Mercury.Simulation.Settlement",
                "Amplitude.Mercury.Simulation.Region",
                "Amplitude.Mercury.Simulation.Region+SurroundingTerritoryCollection",
                "Amplitude.Mercury.PoolAllocator`1",
                "Amplitude.Mercury.Interop.SettlementInfo",
                "Amplitude.Mercury.Interop.DistrictInfo",
                "Amplitude.Mercury.Interop.SettlementCrisisInfo",
                "Amplitude.Mercury.Interop.TerritoryInfo");

            Assert(pe.TryGetValue("Amplitude.Mercury.Sandbox.Sandbox", out var sandbox) &&
                   sandbox.Fields.Contains("World") &&
                   sandbox.Fields.Contains("MinorFactionManager"),
                "Sandbox.World or Sandbox.MinorFactionManager missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Simulation.World", out var world) &&
                   world.Fields.Contains("SettlementInfo") &&
                   world.Fields.Contains("DistrictInfoMap") &&
                   world.Fields.Contains("DistrictInfo") &&
                   world.Fields.Contains("TerritoryInfo"),
                "World.SettlementInfo / DistrictInfoMap / DistrictInfo / TerritoryInfo missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Simulation.MinorFactionManager", out var minorMgr) &&
                   minorMgr.Fields.Contains("SettlementCrisisAllocator"),
                "MinorFactionManager.SettlementCrisisAllocator missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Simulation.SimulationEntity", out var simEntity) &&
                   simEntity.Fields.Contains("GUID"),
                "SimulationEntity.GUID missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Simulation.Settlement", out var sett) &&
                   sett.Fields.Contains("PoolAllocationIndex") &&
                   sett.Fields.Contains("SettlementStatus") &&
                   sett.Fields.Contains("EntityName") &&
                   sett.Fields.Contains("Region") &&
                   sett.Fields.Contains("AdjacentSettlements"),
                "Settlement L1 fields (PoolAllocationIndex/SettlementStatus/EntityName/Region/AdjacentSettlements) missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Simulation.Region", out var region) &&
                   region.Fields.Contains("SurroundingTerritories") &&
                   region.Fields.Contains("TerritoryIndices"),
                "Region.SurroundingTerritories or Region.TerritoryIndices missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Simulation.Region+SurroundingTerritoryCollection", out var surr) &&
                   surr.Fields.Contains("TerritoryIndexes") &&
                   surr.Fields.Contains("Count"),
                "Region+SurroundingTerritoryCollection.TerritoryIndexes or Count missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.PoolAllocator`1", out var pool) &&
                   pool.Methods.Contains("get_Capacity") &&
                   pool.Methods.Contains("get_Frame") &&
                   pool.Methods.Contains("get_Item"),
                "PoolAllocator<T> Capacity/Frame/Item accessors missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Interop.SettlementInfo", out var settInfo) &&
                   settInfo.Fields.Contains("PoolAllocationIndex") &&
                   settInfo.Fields.Contains("SimulationEntityGUID") &&
                   settInfo.Fields.Contains("EmpireIndex") &&
                   settInfo.Fields.Contains("TileIndex") &&
                   settInfo.Fields.Contains("SettlementStatus") &&
                   settInfo.Fields.Contains("AssignedPopulation") &&
                   settInfo.Fields.Contains("IsInCrisis") &&
                   settInfo.Fields.Contains("CrisisInfoIndex") &&
                   settInfo.Fields.Contains("IsManipulated"),
                "SettlementInfo fields missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Interop.DistrictInfo", out var distInfo) &&
                   distInfo.Fields.Contains("PoolAllocationIndex") &&
                   distInfo.Fields.Contains("SimulationEntityGUID") &&
                   distInfo.Fields.Contains("SettlementSimulationEntityGUID") &&
                   distInfo.Fields.Contains("EmpireIndex") &&
                   distInfo.Fields.Contains("TileIndex") &&
                   distInfo.Fields.Contains("DistrictDefinitionName") &&
                   distInfo.Fields.Contains("FortificationLevel"),
                "DistrictInfo fields missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Interop.SettlementCrisisInfo", out var crisisInfo) &&
                   crisisInfo.Fields.Contains("PoolAllocationIndex") &&
                   crisisInfo.Fields.Contains("SettlementGUID") &&
                   crisisInfo.Fields.Contains("MinorEmpireIndex") &&
                   crisisInfo.Fields.Contains("NumberOfTurnBeforeNextMigration") &&
                   crisisInfo.Fields.Contains("IsActive"),
                "SettlementCrisisInfo fields missing in Firstpass.dll.");

            Assert(pe.TryGetValue("Amplitude.Mercury.Interop.TerritoryInfo", out var terrInfo) &&
                   terrInfo.Fields.Contains("TerritoryIndex") &&
                   terrInfo.Fields.Contains("Claimed") &&
                   terrInfo.Fields.Contains("EmpireIndex") &&
                   terrInfo.Fields.Contains("SettlementGUID") &&
                   terrInfo.Fields.Contains("ExploredByEmpires"),
                "TerritoryInfo fields missing in Firstpass.dll.");
        });

        run("R6B-2: L1 World.SettlementInfo, DistrictInfoMap/DistrictInfo, SettlementCrisisAllocator, AdjacentSettlements & SurroundingTerritories wired with strict fallback guards", () =>
        {
            string root = FindRepoRoot();
            string ReadCode(string rel) => StripCSharpComments(File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar))));

            string poolsCode = ReadCode("src/HumankindLLMBridge/Extractors/WorldL1Pools.cs");
            string mapCode = ReadCode("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs");
            string expCode = ReadCode("src/HumankindLLMBridge/Extractors/SettlementExpansion.cs");
            string dipCode = ReadCode("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.Diplomacy.cs");

            // WorldL1Pools.cs reflection bindings and index/identity guards
            Assert(poolsCode.Contains("Field(WorldSimType, \"SettlementInfo\")", StringComparison.Ordinal) &&
                   poolsCode.Contains("Field(WorldSimType, \"DistrictInfo\")", StringComparison.Ordinal) &&
                   poolsCode.Contains("Field(WorldSimType, \"DistrictInfoMap\")", StringComparison.Ordinal) &&
                   poolsCode.Contains("Field(WorldSimType, \"TerritoryInfo\")", StringComparison.Ordinal) &&
                   poolsCode.Contains("Field(MinorFactionMgrType, \"SettlementCrisisAllocator\")", StringComparison.Ordinal) &&
                   poolsCode.Contains("Field(SettlementSimType, \"PoolAllocationIndex\")", StringComparison.Ordinal) &&
                   poolsCode.Contains("Field(SettlementSimType, \"AdjacentSettlements\")", StringComparison.Ordinal) &&
                   poolsCode.Contains("Field(RegionSimType, \"SurroundingTerritories\")", StringComparison.Ordinal) &&
                   poolsCode.Contains("Field(RegionSimType, \"TerritoryIndices\")", StringComparison.Ordinal) &&
                   poolsCode.Contains("candidate.PoolAllocationIndex != slot", StringComparison.Ordinal) &&
                   poolsCode.Contains("candidate.SimulationEntityGUID != expectedGuid", StringComparison.Ordinal) &&
                   poolsCode.Contains("candidate.EmpireIndex != expectedEmpire", StringComparison.Ordinal) &&
                   poolsCode.Contains("candidate.TileIndex != expectedTile", StringComparison.Ordinal) &&
                   poolsCode.Contains("candidate.SettlementStatus != expectedStatus", StringComparison.Ordinal),
                "WorldL1Pools.cs must bind all synchronous L1 pools/adjacencies and enforce full slot/identity verification.");

            // MapAndSettlementExtractor.cs: R6-B1 (World.SettlementInfo), R6-B2 (DistrictInfoMap + DistrictInfo), R6-B3 (SupplementCityAdjacencies)
            Assert(mapCode.Contains("WorldL1Pools.TryGetSettlementInfo(liveCity, dto.SettlementGuid, me.EmpireIndex, dto.TileIndex, s.SettlementStatus, out var l1Sett, out bool l1SettReady)", StringComparison.Ordinal) &&
                   mapCode.Contains("else if (!l1SettReady && uiData != null && uiData.SettlementInfo.Data != null)", StringComparison.Ordinal) &&
                   mapCode.Contains("WorldL1Pools.TryGetOwnDistrictInfo(me.EmpireIndex, dto.SettlementGuid, dist.SimulationEntityGUID, dist.TileIndex, out bool l1DistReady)", StringComparison.Ordinal) &&
                   mapCode.Contains("l1DistReady ? null : OwnDistrictInfo(", StringComparison.Ordinal) &&
                   mapCode.Contains("WorldL1Pools.TryGetDistrictInfoAtTile(tile, out var l1Row, out bool l1Ready)", StringComparison.Ordinal) &&
                   mapCode.Contains("if (l1Ready) return null;", StringComparison.Ordinal) &&
                   mapCode.Contains("SettlementExpansion.SupplementCityAdjacencies(view, me, s, liveCity, owner, dto, seenMergeCities, seenBuyTerrs);", StringComparison.Ordinal),
                "MapAndSettlementExtractor.cs must read synchronous L1 SettlementInfo/DistrictInfo/DistrictInfoMap primary with PresentationData fallback only when L1 is unavailable.");

            // SettlementExpansion.cs: R6-B3 attachable camps, absorbable own cities, and purchasable foreign territories
            Assert(expCode.Contains("WorldL1Pools.ReadAdjacentSettlements(simCity)", StringComparison.Ordinal) &&
                   expCode.Contains("WorldL1Pools.TryReadCampTerritoryIndex(adjCamp, me.EmpireIndex, campGuid, out int campTerr)", StringComparison.Ordinal) &&
                   expCode.Contains("SandboxAccess.TryAttachment(me.EmpireIndex, dto.SettlementGuid, campGuid, out var price, out var error)", StringComparison.Ordinal) &&
                   expCode.Contains("WorldL1Pools.ReadAdjacentSettlements(liveCity)", StringComparison.Ordinal) &&
                   expCode.Contains("WorldL1Pools.ReadSurroundingTerritoryIndices(liveCity)", StringComparison.Ordinal) &&
                   expCode.Contains("WorldL1Pools.TryGetTerritoryInfo(terrIdx, out var terrInfo, out _)", StringComparison.Ordinal) &&
                   expCode.Contains("(terrInfo.ExploredByEmpires & me.EmpireBits) == 0", StringComparison.Ordinal) &&
                   expCode.Contains("DiplomaticViewerRules.KnowsMajor(view.Meta, targetEmp)", StringComparison.Ordinal) &&
                   expCode.Contains("SandboxAccess.TryCheckMergeCity(me.EmpireIndex, settlement.SimulationEntityGUID, adjGuid", StringComparison.Ordinal) &&
                   expCode.Contains("SandboxAccess.TryCheckBuyNeighbourTerritory(me.EmpireIndex, terrIdx, settlement.SimulationEntityGUID", StringComparison.Ordinal),
                "SettlementExpansion.cs must supplement camps, absorbable cities, and purchasable territories from L1 while preserving ownership, FoW, contact, and legality checks.");

            // LateWarTelemetryExtractor.Diplomacy.cs: R6-B1 L1 World.SettlementInfo + MinorFactionManager.SettlementCrisisAllocator
            Assert(dipCode.Contains("WorldL1Pools.TryGetSettlementInfoPool(out var l1SettPool, out int l1SettCap)", StringComparison.Ordinal) &&
                   dipCode.Contains("WorldL1Pools.TryGetSettlementCrisisPool(out var l1CrisisPool, out int l1CrisisCap)", StringComparison.Ordinal) &&
                   dipCode.Contains("if (!hasL1SettPool && uiSettPool.Data == null) return null;", StringComparison.Ordinal) &&
                   dipCode.Contains("VerifyOwnSettlementSlot(simSett, si.SimulationEntityGUID, i, viewerIndex)", StringComparison.Ordinal) &&
                   dipCode.Contains("ci.PoolAllocationIndex == si.CrisisInfoIndex", StringComparison.Ordinal),
                "LateWarTelemetryExtractor.Diplomacy.cs must read synchronous L1 SettlementInfo and SettlementCrisisAllocator directly, falling back to uiGameData only when L1 is unavailable.");
        });

        run("R6B-3: SettlementDiffVerifier accepts campSettlementGuid (primary) and legacy outpostSettlementGuid (fallback) for attach_territory_to_city", () =>
        {
            string root = FindRepoRoot();
            string verifierCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "SettlementDiffVerifier.cs")));
            Assert(verifierCode.Contains("\"campSettlementGuid\"", StringComparison.Ordinal) &&
                   verifierCode.Contains("\"outpostSettlementGuid\"", StringComparison.Ordinal),
                "SettlementDiffVerifier.cs must accept campSettlementGuid with outpostSettlementGuid fallback.");

            var ticket = new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" };

            // (a) Primary campSettlementGuid verifies merged outpost even when AttachedTerritoryIndices lags 1 frame
            var beforeCamp = BuildAttachView(3544UL, "Iol", new List<int> { 27, 21 }, 3292f, campGuid: 3797UL);
            var afterCamp = BuildAttachView(3544UL, "Iol", new List<int> { 27, 21 }, 2873f);
            var (okCamp, msgCamp) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                0,
                new GameActionCommandDto
                {
                    ActionId = "r6b5-camp",
                    ActionType = "attach_territory_to_city",
                    Parameters = new Dictionary<string, string>
                    {
                        ["citySettlementGuid"] = "3544",
                        ["campSettlementGuid"] = "3797"
                    }
                },
                ticket,
                beforeCamp,
                afterCamp);
            Assert(okCamp && msgCamp.Contains("Attached territory to Iol", StringComparison.Ordinal),
                $"campSettlementGuid must verify merged outpost attachment. Got: ok={okCamp}, msg={msgCamp}");

            // (b) Legacy outpostSettlementGuid remains accepted for older archives
            var (okLegacy, msgLegacy) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                0,
                new GameActionCommandDto
                {
                    ActionId = "r6b5-legacy",
                    ActionType = "attach_territory_to_city",
                    Parameters = new Dictionary<string, string>
                    {
                        ["citySettlementGuid"] = "3544",
                        ["outpostSettlementGuid"] = "3797"
                    }
                },
                ticket,
                beforeCamp,
                afterCamp);
            Assert(okLegacy && msgLegacy.Contains("Attached territory to Iol", StringComparison.Ordinal),
                $"Legacy outpostSettlementGuid must still verify merged outpost attachment. Got: ok={okLegacy}, msg={msgLegacy}");

            // (c) campSettlementGuid takes precedence when both keys are present
            var (okPrecedence, msgPrecedence) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                0,
                new GameActionCommandDto
                {
                    ActionId = "r6b5-prec",
                    ActionType = "attach_territory_to_city",
                    Parameters = new Dictionary<string, string>
                    {
                        ["citySettlementGuid"] = "3544",
                        ["campSettlementGuid"] = "3797",
                        ["outpostSettlementGuid"] = "9999"
                    }
                },
                ticket,
                beforeCamp,
                afterCamp);
            Assert(okPrecedence && msgPrecedence.Contains("Attached territory to Iol", StringComparison.Ordinal),
                $"campSettlementGuid must take precedence over legacy outpostSettlementGuid. Got: ok={okPrecedence}, msg={msgPrecedence}");

            // (d) Negative guard: camp still present and attached count unchanged -> rejected
            var afterUnchanged = BuildAttachView(3544UL, "Iol", new List<int> { 27, 21 }, 3292f, campGuid: 3797UL);
            var (okFail, _) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                0,
                new GameActionCommandDto
                {
                    ActionId = "r6b5-fail",
                    ActionType = "attach_territory_to_city",
                    Parameters = new Dictionary<string, string>
                    {
                        ["citySettlementGuid"] = "3544",
                        ["campSettlementGuid"] = "3797"
                    }
                },
                ticket,
                beforeCamp,
                afterUnchanged);
            Assert(!okFail, "Unchanged city + still-present camp must fail attach_territory_to_city diff verification.");
        });

        run("R6B-4: Bridge/Extractor line ceilings (<=970), C# 7.3 / net472 hygiene, and zero LocalEmpire/EffectMapper/DefinitionInspector", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int MaxLines)[] bridgeFiles =
            {
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs", 960),
                ("src/HumankindLLMBridge/Extractors/SettlementExpansion.cs", 970),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.Diplomacy.cs", 800),
                ("src/HumankindLLMBridge/Extractors/WorldL1Pools.cs", 300)
            };

            foreach (var (rel, maxLines) in bridgeFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Owned Bridge file missing: {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= maxLines && lines <= 970,
                    $"{rel} has {lines} lines (cap <= {maxLines} and <= 970).");

                string code = StripCSharpComments(File.ReadAllText(full));
                foreach (string forbidden in new[]
                {
                    "LocalEmpire",
                    "EffectMapper",
                    "DefinitionInspector",
                    "DefinitionEffectCache",
                    "inspect_definition"
                })
                {
                    Assert(!code.Contains(forbidden, StringComparison.Ordinal),
                        $"{rel} must never reference `{forbidden}`.");
                }

                Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\bnew\(\)") &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{") &&
                       !code.Contains("^1", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\busing\s+var\b") &&
                       !Regex.IsMatch(code, @"^\s*namespace\s+[A-Za-z0-9_.]+\s*;", RegexOptions.Multiline),
                    $"{rel} must remain strictly C# 7.3 / net472 compatible.");
            }
        });
    }
}
